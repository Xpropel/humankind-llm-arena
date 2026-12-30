using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunR50GiftProtocolIlResolutionTests(Action<string, Action> run)
    {
        static EmpireCompleteHumanView BuildLegacyGiftView(int turn = 58)
        {
            var v = BuildBaseEra1View();
            v.Meta.GameId = "r50-gift-il";
            v.Meta.Turn = turn;
            v.Meta.EmpireIndex = 1;
            v.Meta.NumberOfMajorEmpires = 4;
            v.Meta.BridgeVersion = "0.6.14";
            v.Meta.KnownFameStandings = new()
            {
                new() { EmpireIndex = 1, IsSelf = true },
                new() { EmpireIndex = 2 }
            };
            v.Diplomacy.MajorRelations = new()
            {
                new()
                {
                    OtherEmpireIndex = 2,
                    OtherIsAlive = true,
                    DiplomaticState = "Peace"
                }
            };
            v.Settlements = new()
            {
                new() { SettlementGuid = 506, Status = "Camp" }
            };
            return v;
        }

        static GameActionCommandDto EntityGiftCmd(string? money, string? influence, string entityGuid = "506")
        {
            var p = new Dictionary<string, string>
            {
                ["op"] = "propose",
                ["otherEmpireIndex"] = "2",
                ["entityGuid"] = entityGuid
            };
            if (money != null) p["money"] = money;
            if (influence != null) p["influence"] = influence;
            return new GameActionCommandDto { ActionType = "configure_gift", Parameters = p };
        }

        static GiftPropositionDto Offer(
            decimal? moneyExact, float? moneyCurrent,
            decimal? infExact, float? infCurrent,
            ulong entityGuid = 506) => new()
        {
            GiftPropositionIndex = 0,
            IsInitiator = true,
            InitiatorEmpireIndex = 1,
            OtherEmpireIndex = 2,
            Status = "Proposed",
            ProposedAtTurn = 58,
            MoneyExact = moneyExact,
            MoneyCurrent = moneyCurrent,
            InfluenceExact = infExact,
            InfluenceCurrent = infCurrent,
            AvailableEntities = new() { new() { EntityGuid = entityGuid, IsIncluded = true } }
        };

        var validTicket = new GameActionResultDto { Succeeded = true, OrderResponse = "Valid" };

        run("R50-1: Legacy entity gift requires explicit money and influence and never matches omitted or unknown readings", () =>
        {
            var before = BuildLegacyGiftView();

            var zeroOffer = Offer(0m, 0f, 0m, 0f);
            var afterZero = BuildLegacyGiftView();
            afterZero.Diplomacy.PendingGifts.Add(zeroOffer);

            Assert(SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, EntityGiftCmd(null, null), validTicket, before, afterZero).Outcome == OrderOutcomeKind.PendingOrUnverified,
                "Both omitted must fail closed even against explicit native zero.");
            Assert(SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, EntityGiftCmd("0", null), validTicket, before, afterZero).Outcome == OrderOutcomeKind.PendingOrUnverified,
                "Omitted influence must fail closed.");
            Assert(SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, EntityGiftCmd(null, "0"), validTicket, before, afterZero).Outcome == OrderOutcomeKind.PendingOrUnverified,
                "Omitted money must fail closed.");
            Assert(SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, EntityGiftCmd("0", "0"), validTicket, before, afterZero).Outcome == OrderOutcomeKind.Applied,
                "Explicit 0/0 matching explicit native 0/0 must verify Applied.");

            var nullOffer = Offer(null, null, null, null);
            var afterNull = BuildLegacyGiftView();
            afterNull.Diplomacy.PendingGifts.Add(nullOffer);

            Assert(SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, EntityGiftCmd(null, null), validTicket, before, afterNull).Outcome == OrderOutcomeKind.PendingOrUnverified,
                "Omitted request must never match unknown native null.");
            Assert(SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, EntityGiftCmd("0", "0"), validTicket, before, afterNull).Outcome == OrderOutcomeKind.PendingOrUnverified,
                "Explicit 0/0 must never match unknown native null.");
        });

        run("R50-2: GiftAmountMatches enforces exact decimal when Exact is present and IEEE-754 ReadSingle round-trip only for Single-only legacy snapshots", () =>
        {
            var before = BuildLegacyGiftView();

            // OrderUpdateGiftFimsInfo (#194) packs Amount via FixedPoint.op_Explicit -> float (ReadSingle).
            const string requestMoney = "123456.789";
            float wireFloat = (float)123456.789m;
            Assert(wireFloat != 123456.789d, "Fixture sanity: decimal must round when packed to Single.");

            var floatOnly = BuildLegacyGiftView();
            floatOnly.Diplomacy.PendingGifts.Add(Offer(null, wireFloat, null, 0f));
            Assert(SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, EntityGiftCmd(requestMoney, "0"), validTicket, before, floatOnly).Outcome == OrderOutcomeKind.Applied,
                "Single-only legacy reading matching (float)expected must verify Applied.");

            var floatMismatch = BuildLegacyGiftView();
            floatMismatch.Diplomacy.PendingGifts.Add(Offer(null, wireFloat + 1f, null, 0f));
            Assert(SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, EntityGiftCmd(requestMoney, "0"), validTicket, before, floatMismatch).Outcome == OrderOutcomeKind.PendingOrUnverified,
                "Single-only legacy reading with different float value must remain PendingOrUnverified.");

            var exactMismatch = BuildLegacyGiftView();
            exactMismatch.Diplomacy.PendingGifts.Add(Offer((decimal)wireFloat, wireFloat, 0m, 0f));
            Assert(SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, EntityGiftCmd(requestMoney, "0"), validTicket, before, exactMismatch).Outcome == OrderOutcomeKind.PendingOrUnverified,
                "Exact native reading must require exact decimal equality without float tolerance.");

            var negativeInput = BuildLegacyGiftView();
            negativeInput.Diplomacy.PendingGifts.Add(Offer(0m, 0f, 0m, 0f));
            Assert(SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, EntityGiftCmd("-1", "0"), validTicket, before, negativeInput).Outcome == OrderOutcomeKind.PendingOrUnverified,
                "Negative gift amount must be rejected.");
            Assert(SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, EntityGiftCmd("1e2", "0"), validTicket, before, negativeInput).Outcome == OrderOutcomeKind.PendingOrUnverified,
                "Scientific notation must be rejected by AllowDecimalPoint.");

            var nonFiniteFloat = BuildLegacyGiftView();
            nonFiniteFloat.Diplomacy.PendingGifts.Add(Offer(null, float.NaN, null, 0f));
            Assert(SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, EntityGiftCmd("0", "0"), validTicket, before, nonFiniteFloat).Outcome == OrderOutcomeKind.PendingOrUnverified,
                "NaN float reading must fail closed.");
        });

        run("R50-3: Legacy configure_gift never returns Applied on bridgeRes.Succeeded alone without a confirmed state diff", () =>
        {
            var before = BuildLegacyGiftView();
            var unchanged = BuildLegacyGiftView();
            var cmd = new GameActionCommandDto
            {
                ActionType = "configure_gift",
                Parameters = new Dictionary<string, string>
                {
                    ["op"] = "propose",
                    ["otherEmpireIndex"] = "2",
                    ["money"] = "50"
                }
            };

            var noDiff = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, cmd, validTicket, before, unchanged);
            Assert(noDiff.Outcome != OrderOutcomeKind.Applied,
                $"Succeeded ticket with no money/influence/pending-gift delta must not return Applied; got {noDiff.Outcome}: {noDiff.Feedback}");

            var withMoneyDelta = BuildLegacyGiftView();
            withMoneyDelta.Economy.MoneyStock = before.Economy.MoneyStock - 50f;
            withMoneyDelta.Economy.MoneyStockExact = null;
            var drift = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, cmd, validTicket, before, withMoneyDelta);
            Assert(drift.Outcome == OrderOutcomeKind.PendingOrUnverified,
                $"Unrelated money drift without bound PendingGifts change must stay PendingOrUnverified; got {drift.Outcome}: {drift.Feedback}");

            var withBoundGift = BuildLegacyGiftView();
            withBoundGift.Diplomacy.PendingGifts.Add(new GiftPropositionDto
            {
                GiftPropositionIndex = 0,
                IsInitiator = true,
                InitiatorEmpireIndex = 1,
                OtherEmpireIndex = 2,
                Status = "Proposed",
                ProposedAtTurn = 58,
                MoneyExact = 50m,
                MoneyCurrent = 50f
            });
            var changed = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, cmd, validTicket, before, withBoundGift);
            Assert(changed.Outcome == OrderOutcomeKind.Applied,
                $"Bound gOther=2 PendingGifts change matching requested money must verify Applied; got {changed.Outcome}: {changed.Feedback}");
        });
    }
}
