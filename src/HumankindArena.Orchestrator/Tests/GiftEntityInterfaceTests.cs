using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunGiftEntityInterfaceTests(Action<string, Action> Run)
    {
        static EmpireCompleteHumanView View()
        {
            var v = BuildBaseEra1View();
            v.Meta.GameId = "gift-interface";
            v.Meta.Turn = 58;
            v.Meta.EmpireIndex = 1;
            v.Meta.NumberOfMajorEmpires = 4;
            v.Meta.KnownFameStandings = new() { new() { EmpireIndex = 1, IsSelf = true }, new() { EmpireIndex = 2 } };
            v.Diplomacy.MajorRelations = new()
            {
                new()
                {
                    OtherEmpireIndex = 2, OtherIsAlive = true, DiplomaticState = "Peace",
                    AvailableActions = new()
                    {
                        new() { Action = "StartToFillGiftProposition", IsAvailable = true, CanAfford = true, FailureFlags = "None" },
                        new() { Action = "ProposeGift", IsAvailable = false, CanAfford = true, FailureFlags = "WrongDiplomaticAction" }
                    },
                    GiftCandidates = new()
                    {
                        new() { EntityGuid = 505, GiftType = "Army", FailureFlags = "None" },
                        new() { EntityGuid = 506, GiftType = "Camp", FailureFlags = "None" },
                        new() { EntityGuid = 507, GiftType = "City", FailureFlags = "Capital" }
                    }
                }
            };
            v.Military.OwnArmies = new() { new() { ArmyGuid = 505, OwnerEmpireIndex = 1 } };
            v.Settlements = new()
            {
                new() { SettlementGuid = 506, Status = "Camp" },
                new() { SettlementGuid = 507, Status = "City", IsCapital = true }
            };
            return v;
        }

        static GameActionCommandDto? Translate(EmpireCompleteHumanView v, string asset, string action = "ProposeGift") =>
            SimulationOrderToolHandler.TranslateToBridgeCommand("test", "diplomacy", new()
            {
                ["action"] = action, ["empireId"] = "2", ["giftEntityId"] = asset
            }, v).Cmd;

        Run("Gift menu exposes only this sender's engine-eligible assets for this recipient", () =>
        {
            var v = View();
            Assert(TurnToolCatalog.AllSpecs["diplomacy"].ParameterNames.Contains("giftEntityId") &&
                ActionAvailabilityEvaluator.EvaluateToolAvailability("diplomacy", v).IsAvailable,
                "A valid first gift step must mount diplomacy even before a proposal exists.");
            var panel = EnginePanelInspector.InspectPanel(v, "diplomacy", "2");
            Assert(panel.Contains("giftEntityId=505") && panel.Contains("giftEntityId=506") &&
                !panel.Contains("giftEntityId=507") && !panel.Contains("StartToFillGiftProposition"),
                "Present actionable assets, no locked cities or internal operations.");
            var command = Translate(v, "505");
            Assert(command?.ActionType == "configure_gift" && command.Parameters["op"] == "propose" &&
                command.Parameters["entityGuid"] == "505" && command.Parameters["otherEmpireIndex"] == "2",
                "The same selected asset and target must reach the gift order.");
        });
        Run("Gift preflight rejects wrong ownership, hidden recipients, stale assets and unrelated actions", () =>
        {
            var v = View();
            Assert(Translate(v, "507") == null && Translate(v, "0") == null && Translate(v, "9999") == null &&
                Translate(v, "505", "AcceptGift") == null && Translate(v, "505", "DeclareFormalWar") == null,
                "Invalid gift entity requests must not dispatch.");
            v.Military.OwnArmies[0].OwnerEmpireIndex = 2;
            Assert(Translate(v, "505") == null, "Wrong-seat asset.");
            var rel = v.Diplomacy.MajorRelations[0];
            rel.GiftCandidates[1].FailureFlags = "";
            Assert(Translate(v, "506") == null, "Unknown engine eligibility is not a positive answer.");
            rel.GiftCandidates[1].FailureFlags = "None";
            v.Meta.KnownFameStandings.Clear();
            Assert(Translate(v, "506") == null, "Cannot send to an unknown recipient.");
        });
        Run("An asset offer requires a matching new bilateral proposal, independent of generic order success", () =>
        {
            var before = View();
            var after = View();
            var cmd = Translate(before, "506")!;
            var accepted = new GameActionResultDto { Succeeded = true, OrderResponse = "Valid" };
            OrderOutcomeKind Outcome() => SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(
                1, cmd, accepted, before, after).Outcome;
            after.Economy.MoneyStock += 42;
            var gift = new GiftPropositionDto
            {
                GiftPropositionIndex = 0, IsInitiator = true, InitiatorEmpireIndex = 1,
                OtherEmpireIndex = 3, Status = "Proposed", ProposedAtTurn = 58,
                AvailableEntities = new() { new() { EntityGuid = 506, IsIncluded = true } }
            };
            after.Diplomacy.PendingGifts.Add(gift);
            Assert(Outcome() == OrderOutcomeKind.PendingOrUnverified, "Different recipient.");
            gift.OtherEmpireIndex = 2;
            gift.AvailableEntities[0].EntityGuid = 505;
            Assert(Outcome() == OrderOutcomeKind.PendingOrUnverified, "Different asset.");
            gift.AvailableEntities[0].EntityGuid = 506;
            Assert(Outcome()==OrderOutcomeKind.PendingOrUnverified,"Missing prices are unknown.");
            gift.MoneyCurrent=0;
            gift.InfluenceCurrent=0;
            // R50 IL resolution: GiftProposition holds explicit Money and Influence;
            // omitted request amounts must never match native zero or unknown readings.
            Assert(Outcome() == OrderOutcomeKind.PendingOrUnverified, "Absent request amounts must remain PendingOrUnverified even when native values are explicit zero.");
            cmd.Parameters["money"] = "0";
            Assert(Outcome() == OrderOutcomeKind.PendingOrUnverified, "Omitting influence must remain PendingOrUnverified even when money is explicit and native influence is zero.");
            cmd.Parameters["influence"] = "0";
            Assert(Outcome() == OrderOutcomeKind.Applied, "Exact matching offer.");
            before.Diplomacy.PendingGifts.Add(gift);
            Assert(Outcome() == OrderOutcomeKind.PendingOrUnverified, "Pre-existing offer.");
        });
    }
}
