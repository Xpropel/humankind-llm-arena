using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunDemandVisibilityTests(Action<string, Action> Run)
    {
        static EmpireCompleteHumanView Seat(int me, int other, string version = "0.6.9")
        {
            var v = BuildBaseEra1View();
            v.Meta.GameId = "demand-test";
            v.Meta.EmpireIndex = me;
            v.Meta.BridgeVersion = version;
            v.Meta.Turn = 90;
            v.Diplomacy.MajorRelations = new()
            {
                new()
                {
                    OtherEmpireIndex = other, DiplomaticState = "Peace",
                    AvailableActions = new()
                    {
                        new() { Action = "AcceptDemands", IsAvailable = true, CanAfford = false, FailureFlags = "None" },
                        new() { Action = "RefuseDemands", IsAvailable = true, CanAfford = true, FailureFlags = "None" },
                        new() { Action = "StallForTime", IsAvailable = false, CanAfford = true, FailureFlags = "WrongTreatyStatus" }
                    }
                }
            };
            return v;
        }

        static DemandDto Terms(int sender, int recipient, string label = "BorderFriction") => new()
        {
            InitiatorEmpireIndex = sender, TargetEmpireIndex = recipient, Index = 3, GrievanceType = label,
            TurnCreated = 90, Status = "Valid", TargetGainType = "Money", MoneyValue = 140
        };

        static GameActionCommandDto Command(string action) => new()
        {
            ActionType = "diplomatic_action",
            Parameters = new() { ["otherEmpireIndex"] = "2", ["action"] = action }
        };

        Run("Diplomacy — private proposal ledger and recipient-native snapshots stay seat and game scoped", () =>
        {
            for (int i = 0; i < 4; i++)
            {
                int other = (i + 1) % 4;
                var projector = new IncomingDemandProjector();
                var claimant = Seat(i, other);
                var recipient = Seat(other, i);
                claimant.Diplomacy.Demands.Add(Terms(i, other));
                projector.RecordOutgoingProposal(i, other, "ProposeAllianceTreaty", 90, claimant);
                Assert(projector.FormatViewerOutgoingProposalsSection(i, claimant).Contains("ProposeAllianceTreaty"),
                    "An owner must retain its own proposal history.");
                Assert(projector.FormatViewerOutgoingProposalsSection(i, recipient).Length == 0, "Mismatched viewer read a proposal.");
                var otherGame = Seat(i, other);
                otherGame.Meta.GameId = "other-game";
                Assert(projector.FormatViewerOutgoingProposalsSection(i, otherGame).Length == 0, "Proposal crossed game boundary.");
                projector.UpdateFromOutboundView(i, claimant);
                Assert(projector.InjectIncomingDemands(other, recipient) == 0 && recipient.Diplomacy.Demands.Count == 0,
                    "A current recipient snapshot was overridden by a sender's stale terms.");
            }
        });

        Run("Diplomacy — proposal status requires the matching track and identifies counteroffers for the sender", () =>
        {
            var v = Seat(1, 2);
            var ledger = new IncomingDemandProjector();
            var relation = v.Diplomacy.MajorRelations[0];
            relation.ActiveAgreements = "ClosedBorder, LuxuryTrade";
            ledger.RecordOutgoingProposal(1, 2, "ProposeEconomicalAgreement", 90, v);
            relation.ActiveAgreements = "OpenBorder, LuxuryTrade";
            relation.PendingAgreementProposition = new()
            {
                Category = "Cultural", Status = "Accepted", InitiatorEmpireIndex = 1, SignerEmpireIndex = 2, TurnProposed = 90
            };
            Assert(ledger.FormatViewerOutgoingProposalsSection(1, v).Contains("UNKNOWN"),
                "Unrelated cultural changes were attributed to an economic agreement.");
            relation.PendingAgreementProposition.Category = "Economical";
            relation.PendingAgreementProposition.Status = "Countered";
            relation.PendingAgreementProposition.SignerEmpireIndex = 1;
            string status = ledger.FormatViewerOutgoingProposalsSection(1, v);
            Assert(status.Contains("Countered") && status.Contains("awaiting YOUR"),
                "A counteroffer must identify the actual signer.");
        });

        Run("Diplomacy — v0.6.3 projection requires verified delivery to this seat on the same turn", () =>
        {
            var projector = new IncomingDemandProjector();
            var source = Seat(2, 1, "0.6.3");
            source.Diplomacy.Demands.Add(Terms(2, 1));
            projector.UpdateFromOutboundView(2, source);
            foreach (string reason in new[] { "version", "missing", "sender", "turn", "game", "war", "viewer", "native" })
            {
                var v = Seat(1, 2, "0.6.3");
                switch (reason)
                {
                    case "version": v.Meta.BridgeVersion = "0.6.9"; break;
                    case "missing": v.Meta.BridgeVersion = ""; break;
                    case "sender": v.Diplomacy.MajorRelations.Clear(); break;
                    case "turn": v.Meta.Turn++; break;
                    case "game": v.Meta.GameId = "different"; break;
                    case "war": v.Diplomacy.MajorRelations[0].IsAtWar = true; break;
                    case "viewer": v.Meta.EmpireIndex = 3; break;
                    case "native": v.Diplomacy.Demands.Add(Terms(2, 1, "Different")); break;
                }
                projector.UpdateFromOutboundView(2, source);
                Assert(projector.InjectIncomingDemands(1, v) == 0, $"Legacy demand incorrectly projected for {reason}.");
            }
            var eligible = Seat(1, 2, "0.6.3");
            Assert(projector.InjectIncomingDemands(1, eligible) == 1, "Positive legacy projection failed.");
            eligible.Diplomacy.Demands[0].MoneyValue = 1;
            Assert(source.Diplomacy.Demands[0].MoneyValue == 140, "Sender and recipient share mutable demand objects.");
        });

        Run("Diplomacy — partial replies agree across prompts, mid-turn alerts, preflight and panels", () =>
        {
            var view = Seat(1, 2);
            var ctx = new ToolSessionContext(90, 1, new ArenaMatchConfig(), null!, null!, null!);
            ctx.SeedMidTurnAlertBaseline(view);
            view.Diplomacy.Demands.Add(Terms(2, 1));
            view.Diplomacy.Demands.Add(Terms(3, 0, "ThirdPartyCanary"));
            view.Diplomacy.Demands.Add(Terms(3, 1, "UnmetCanary"));
            view.EventsAndNotifications.RecentNotifications.Add(new TurnNotificationDto
            {
                Category = "DemandsReceived", Turn = 90, IsNewThisTurn = true,
                Fields = new() { ["OtherEmpireIndex"] = "2" }
            });
            var alert = ctx.BuildSimultaneousMidTurnAlertIfChanged(view);
            var (prompt, _) = TurnPromptAssembler.Assemble(view, new ManualRepository(Path.Combine(TestProjectRoot, "manuals")));
            var panel = EnginePanelInspector.InspectPanel(view, "diplomacy", "2");
            foreach (var surface in new[] { prompt, panel, alert })
                Assert(!surface.Contains("ThirdPartyCanary") && !surface.Contains("UnmetCanary") &&
                       !surface.Contains("action=\"AcceptDemands\"") && surface.Contains("RefuseDemands"),
                    $"Only the verified refusal should be offered to the recipient. {surface[..Math.Min(500, surface.Length)]}");
            Assert(!alert.Contains("OtherHasDemand") && panel.Contains("Accept=CanAfford=False") &&
                   panel.Contains("Stall=WrongTreatyStatus"), "Failure flags and live proposal lock disagree.");
            Assert(SimulationOrderToolHandler.ValidateAgainstLiveState(Command("RefuseDemands"), view) == null,
                "A live affordable reply should pass.");
            view.Diplomacy.MajorRelations[0].IsAtWar = true;
            Assert(!ActionAvailabilityEvaluator.EvaluateToolAvailability("diplomacy", view).IsAvailable &&
                   SimulationOrderToolHandler.ValidateAgainstLiveState(Command("RefuseDemands"), view) != null,
                "A stale affirmative flag bypassed the wartime freeze.");
            view.Diplomacy.MajorRelations[0].IsAtWar = false;
            view.Diplomacy.MajorRelations[0].AvailableActions.Clear();
            Assert(SimulationOrderToolHandler.ValidateAgainstLiveState(Command("AcceptDemands"), view) != null &&
                   !MandatoryDecisionService.EvaluateMultiTurnDeferrableNotices(view).Any(n => n.Contains("action=\"")),
                "Missing action rows must not fabricate replies.");
        });

        Run("Diplomacy — unrelated mandatory locks do not authorize automatic refusal", () =>
        {
            var v = Seat(1, 2);
            v.Meta.IsLockedByMandatories = true;
            v.Diplomacy.Demands.Add(Terms(2, 1));
            var relation = v.Diplomacy.MajorRelations[0];
            relation.AvailableActions.Add(new() { Action = "AcceptSurrender", IsAvailable = true, CanAfford = true });
            Assert(!MandatoryDecisionService.EvaluateSameTurnWakeUpItems(v)
                .Any(x=>x.Category is "EnforcedDemand" or "ForcedSurrender" or "SurrenderProposal"),
                "An unrelated lock must never answer optional demands or accept surrender.");
            relation.PendingAgreementProposition = new()
            {
                Category = "Economical", Status = "Proposed", InitiatorEmpireIndex = 2, SignerEmpireIndex = 1
            };
            relation.AvailableActions.Add(new() { Action = "ForceSignCulturalAgreement", IsAvailable = true, CanAfford = true });
            relation.AvailableActions.Add(new() { Action = "ProposeEconomicalAgreement", IsAvailable = true, CanAfford = true });
            Assert(MandatoryDecisionService.EvaluateSameTurnWakeUpItems(v)
                .Any(x=>x.Category=="DiplomaticProposal" && !x.ShortPromptLine.Contains("ForceSignCulturalAgreement") &&
                     !x.ShortPromptLine.Contains("ProposeEconomicalAgreement")),
                "A missing reply cannot be replaced by a proactive or internal choice.");
        });
    }
}
