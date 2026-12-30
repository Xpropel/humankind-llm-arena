using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunDiplomacyParityTests(Action<string, Action> Run)
    {
        static EmpireCompleteHumanView View(int seat = 1)
        {
            var v = BuildBaseEra1View();
            v.Meta.EmpireIndex = seat;
            v.Meta.GameId = "diplomatic-test";
            v.Diplomacy.MajorRelations.Add(new MajorDiplomaticRelationDto
            {
                OtherEmpireIndex = 2, DiplomaticState = "Peace",
                AvailableActions = new()
                {
                    new() { Action = "RefuseDemands", IsAvailable = true, CanAfford = true, FailureFlags = "None" },
                    new() { Action = "AcceptDemands", IsAvailable = true, CanAfford = false, FailureFlags = "None" }
                }
            });
            v.Diplomacy.Demands.Add(new DemandDto
            {
                Index = 0, InitiatorEmpireIndex = 2, TargetEmpireIndex = seat,
                Status = "Valid", TurnCreated = 10, GrievanceType = "BorderFriction"
            });
            v.Diplomacy.Grievances.Add(new GrievanceDto
            {
                Index = 1, AggrievedEmpireIndex = seat, OffenderEmpireIndex = 2, TurnCreated = 11,
                GrievanceType = "Trespassing", Status = "Active"
            });
            return v;
        }

        static GameActionCommandDto Cmd(string action) => new()
        {
            ActionType = action is "CreateDemand" or "RenounceGrievance" ? "grievance_action" : "diplomatic_action",
            Parameters = new() { ["otherEmpireIndex"] = "2", ["action"] = action, ["grievanceIndex"] = "1" }
        };
        var accepted = new GameActionResultDto { Succeeded = true, OrderResponse = "Valid" };
        var timeout = new GameActionResultDto { IsTimeout = true, OrderResponse = "Timeout" };

        Run("Diplomacy — simultaneous third-party changes cannot confirm a demand or grievance", () =>
        {
            var before = View();
            var after = View();
            after.Economy.MoneyStock -= 50;
            after.Diplomacy.NumberOfWars++;
            after.Diplomacy.MajorRelations[0].MyWarSupport += 10;
            after.Diplomacy.Demands.Add(new DemandDto
            {
                Index = 4, InitiatorEmpireIndex = 3, TargetEmpireIndex = 1,
                Status = "Valid", GrievanceType = "UnrelatedClaim"
            });
            foreach (var action in new[] { "AcceptDemands", "RefuseDemands", "StallForTime", "WithdrawDemands", "CreateDemand", "RenounceGrievance" })
            foreach (var ticket in new[] { accepted, timeout })
            {
                var result = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, Cmd(action), ticket, before, after);
                Assert(result.Outcome == OrderOutcomeKind.PendingOrUnverified && !result.Feedback.Contains("UnrelatedClaim"),
                    $"Unrelated concurrent state incorrectly verified {action}. {result.Feedback}");
            }

            after.Diplomacy.Grievances[0].Status = "Demanded";
            var created = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, Cmd("CreateDemand"), timeout, before, after);
            Assert(created.Outcome == OrderOutcomeKind.Applied && !created.Feedback.Contains("OwnerHasDemand"),
                "A specific Active -> Demanded transition should confirm the order without inventing a treaty lock.");
            var opposite = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, Cmd("RenounceGrievance"), timeout, before, after);
            Assert(opposite.Outcome == OrderOutcomeKind.PendingOrUnverified, "Renunciation and creation require different evidence.");
        });

        Run("Diplomacy — demand verification respects viewer, game, bundle identity, remaining options and expiry", () =>
        {
            var before = View();
            var after = View();
            var actions = after.Diplomacy.MajorRelations[0].AvailableActions;
            actions[0].IsAvailable = false;
            actions[0].FailureFlags = "DemandRefused";
            actions[1].CanAfford = true;
            before.Diplomacy.Demands.Add(new DemandDto
            {
                Index = 1, InitiatorEmpireIndex = 2, TargetEmpireIndex = 1,
                Status = "Invalid", GrievanceType = "OldTerm"
            });
            var result = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, Cmd("RefuseDemands"), timeout, before, after);
            Assert(result.Outcome == OrderOutcomeKind.Applied && result.Feedback.Contains("DemandsRefused(1)") &&
                   result.Feedback.Contains("AcceptDemands") && !result.Feedback.Contains("OldTerm") && !result.Feedback.Contains("OtherHasDemand"),
                $"Refusal must name only active terms and current available replies. {result.Feedback}");
            after.Diplomacy.Demands[0].TurnCreated++;
            var replaced = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, Cmd("RefuseDemands"), timeout, before, after);
            Assert(replaced.Outcome == OrderOutcomeKind.PendingOrUnverified, "Reusing a demand index must not establish success.");
            after.Diplomacy.Demands.Clear();
            var vanished = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, Cmd("AcceptDemands"), timeout, before, after);
            Assert(vanished.Outcome == OrderOutcomeKind.PendingOrUnverified, "Withdrawal and acceptance are ambiguous after timeout.");
            after.Meta.GameId = "other";
            var mismatch = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, Cmd("AcceptDemands"), accepted, before, after);
            Assert(mismatch.Outcome != OrderOutcomeKind.Applied, "A snapshot from another game cannot verify a response.");
            after.Meta.GameId = before.Meta.GameId;
            after.Meta.EmpireIndex = 3;
            after.Military.ActiveBattles.Add(new BattleCompleteState
            {
                BattleGuid = 875431UL, AttackerEmpireIndex = 3, DefenderEmpireIndex = 2, BattleState = "Confirmation"
            });
            mismatch = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, Cmd("AcceptDemands"), accepted, before, after);
            Assert(mismatch.Outcome != OrderOutcomeKind.Applied && !mismatch.Feedback.Contains("875431"),
                "Another viewer's response or ancillary battle alert was exposed.");
        });

        Run("Diplomacy — invalid history does not become active at war or cause a simultaneous-demand alert", () =>
        {
            var before = View();
            var now = View();
            var relation = now.Diplomacy.MajorRelations[0];
            var row = now.Diplomacy.Demands[0];
            row.Status = "Invalid";
            relation.IsAtWar = true;
            string panel = string.Join("\n", EnginePanelInspector.FormatPerEmpireDemandsLines(now, relation));
            string summary = EnginePanelInspector.FormatActiveDemandSummaryLine(now, row, panelFormat: false);
            Assert(panel.Contains("Invalid") && !panel.Contains("FROZEN AT WAR") && !summary.Contains("FrozenAtWar"),
                "Expired terms must remain distinguishable from a live wartime demand.");

            relation.IsAtWar = false;
            var command = Cmd("ProposeMilitaryAgreement");
            before.Diplomacy.MajorRelations[0].AvailableActions.Add(new()
            {
                Action = "ProposeMilitaryAgreement", IsAvailable = true, CanAfford = true, FailureFlags = "None"
            });
            relation.AvailableActions.Add(new()
            {
                Action = "ProposeMilitaryAgreement", IsAvailable = false, CanAfford = true, FailureFlags = "PendingDemand"
            });
            string Change() => SimulationOrderToolHandler.FormatSimultaneousDiplomaticChangeNote(command, before, now);
            string note = Change();
            Assert(note.Contains("PendingDemand") && !note.Contains("OtherHasDemand") && !note.Contains("Demand#0"),
                "A generic proposal lock does not prove who pressed a demand.");
            row.Status = "Valid";
            row.TurnCreated++;
            Assert(Change().Contains("Demand#0"), "A new demand can reuse a previous index.");
            now.Meta.EmpireIndex = 3;
            Assert(Change().Length == 0, "Mid-turn notes must not compare two viewers.");
        });

        Run("Diplomacy — proposals are scoped by agreement, proposer, turn and counteroffer signer", () =>
        {
            var v = View();
            var r = v.Diplomacy.MajorRelations[0];
            r.ActiveAgreements = "Skirmish, LuxuryTrade, ClosedBorder, ShareMaps";
            var projector = new IncomingDemandProjector();
            projector.RecordOutgoingProposal(1, 2, "ProposeMilitaryAgreement", v.Meta.Turn, v);
            string Ledger() => projector.FormatViewerOutgoingProposalsSection(1, v, 2);
            r.ActiveAgreements = "Skirmish, AllResourceTrade, ClosedBorder, ShareMaps";
            Assert(Ledger().Contains("`UNKNOWN`"), "Trade changes cannot confirm a military agreement.");
            r.PendingAgreementProposition = new DiplomaticPropositionDto
            {
                Category = "Economical", InitiatorEmpireIndex = 1, SignerEmpireIndex = 2,
                Status = "Proposed", TurnProposed = v.Meta.Turn
            };
            Assert(!Ledger().Contains("`PENDING`"), "A different proposal shadowed the requested agreement.");
            var prop = r.PendingAgreementProposition;
            prop.Category = "Military";
            prop.Status = "Countered";
            prop.SignerEmpireIndex = 1;
            Assert(Ledger().Contains("awaiting YOUR response"), "Counteroffer was assigned to the wrong signer.");
            prop.TurnProposed--;
            Assert(!Ledger().Contains("`PENDING`"), "An earlier proposal was confused with this one.");
            prop.TurnProposed++;
            prop.InitiatorEmpireIndex = 2;
            Assert(!Ledger().Contains("`PENDING`"), "A proposal from the other player was assigned to the viewer.");
        });

        Run("Diplomacy — failure echoes restrict options and gifts to callable bilateral actions", () =>
        {
            var v = View();
            var actions = v.Diplomacy.MajorRelations[0].AvailableActions;
            actions.Add(new() { Action = "ForceWhitePeace", IsAvailable = true, CanAfford = true });
            actions.Add(new() { Action = "ProposeAllianceTreaty", IsAvailable = false, CanAfford = true });
            string echo = SimulationOrderToolHandler.FormatDiplomaticActionFailureEcho(Cmd("UnknownAction"), v);
            Assert(echo.Contains("RefuseDemands") && !echo.Contains("ForceWhitePeace") &&
                   !echo.Contains("AcceptDemands") && !echo.Contains("ProposeAllianceTreaty"),
                "Failure choices must follow the player's actual menu.");
            echo = SimulationOrderToolHandler.FormatDiplomaticActionFailureEcho(Cmd("AcceptDemands"), v);
            Assert(echo.Contains("CanDoNow=False") && echo.Contains("CanAfford=False"), "Unaffordable action appeared callable.");
            v.Diplomacy.PendingGifts.Add(new GiftPropositionDto
            {
                GiftPropositionIndex = 1, InitiatorEmpireIndex = 2, OtherEmpireIndex = 3, Status = "Proposed", MoneyCurrent = 4512
            });
            var gift = Cmd("ProposeGift");
            gift.ActionType = "configure_gift";
            echo = SimulationOrderToolHandler.FormatDiplomaticActionFailureEcho(gift, v);
            Assert(!echo.Contains("4512"), "A third-party gift was exposed in the failure message.");
        });
    }
}
