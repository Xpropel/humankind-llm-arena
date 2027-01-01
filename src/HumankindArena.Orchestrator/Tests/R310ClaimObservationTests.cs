using System.Text.Json;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    // Two independently constructed player observations. The test uses no recorded actions.
    private sealed class ClaimWindow310
    {
        private const int Viewer = 1, Partner = 0, Turn = 41, Observed = 39, Selection = 8, Quote = 1750;
        private const string Kind = "UnprovokedAttack";
        public readonly EmpireCompleteHumanView Before = Page(false);
        public readonly EmpireCompleteHumanView After = Page(true);
        public readonly GameActionCommandDto Command = new()
        {
            ActionId = "synthetic-claim", ActionType = "grievance_action",
            Parameters = new(StringComparer.Ordinal)
            {
                ["action"] = "CreateDemand", ["otherEmpireIndex"] = "0", ["grievanceIndex"] = "8"
            }
        };
        public readonly GameActionResultDto Ticket = new()
        {
            ActionId = "synthetic-claim", ActionType = "grievance_action", Succeeded = true,
            OrderType = "OrderExecuteGrievanceAction", OrderResponse = "Valid",
            PostOrderResponse = "Valid", PostOrderResponseValue = 1,
            OutcomeKind = OrderOutcomeKind.PendingOrUnverified
        };

        public GrievanceDto Prior => Before.Diplomacy.Grievances[0];
        public GrievanceDto Current => After.Diplomacy.Grievances[0];
        public MajorDiplomaticRelationDto Start => Before.Diplomacy.MajorRelations[0];
        public MajorDiplomaticRelationDto End => After.Diplomacy.MajorRelations[0];
        public GrievanceOpportunityDto Offer => Start.GrievanceOpportunities[0];
        public DemandDto Added => After.Diplomacy.Demands[^1];
        public (OrderOutcomeKind Outcome, string Feedback) Read() =>
            SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(Viewer, Command, Ticket, Before, After);

        public static GrievanceDto Card(int index, int slot, int observed, int amount) => new()
        {
            Index = index, LinkedDemandIndex = slot, AggrievedEmpireIndex = Viewer, OffenderEmpireIndex = Partner,
            GrievanceType = Kind, Status = "Active", IsCurrentlyValid = true, Renounced = false,
            OverridedByDemand = false, TurnCreated = observed, MaxDuration = 10, TargetTerritoryIndex = -1,
            TargetGainType = "Money", TargetGainParamName = "", MoneyValue = amount, MoneyValueExact = amount,
            ObsoleteGainExact = 75, OriginalOffenderEmpireIndex = Partner, OriginalVictimEmpireIndex = Viewer
        };

        public static DemandDto Term(int slot, int created, int amount) => new()
        {
            Index = slot, InitiatorEmpireIndex = Viewer, TargetEmpireIndex = Partner, TurnCreated = created,
            GrievanceType = Kind, GrievanceCount = 1, Status = "Valid", TargetGainType = "Money",
            TargetGainParamName = "", TargetTerritoryIndex = -1, MoneyValue = amount, MoneyValueExact = amount
        };

        private static EmpireCompleteHumanView Page(bool after)
        {
            var view = Batch2BaseView(Viewer);
            var m = view.Meta;
            m.Turn = Turn;
            m.EmpireGuid = 910;
            m.GameId = "claim-game";
            m.LoadId = "claim-load";
            m.BridgeVersion = "0.6.20";
            m.WorldSeed = null;
            m.WorldWidth = 24;
            m.WorldHeight = 16;
            m.WorldWrap = true;
            m.IsAlive = true;
            m.IsReady = false;
            m.SandboxFrame = after ? 66 : 61;
            m.SeatObservationSequence = after ? 25 : 23;
            m.CapturedAtUtc = DateTimeOffset.UnixEpoch.AddSeconds(m.SandboxFrame);
            m.KnownFameStandings =
            [
                new() { EmpireIndex = Viewer, IsAlive = true, IsSelf = true },
                new() { EmpireIndex = Partner, IsAlive = true }
            ];
            view.UnavailableSections.Clear();
            var peer = new MajorDiplomaticRelationDto
            {
                OtherEmpireIndex = Partner, IsFullyKnown = true, OtherIsAlive = true, IsAtWar = false,
                DiplomaticState = "Peace", TurnWhenStateBegun = 20, GrievanceOpportunities = [],
                MyWarSupport = 51, TheirWarSupport = 65, TheirWarSupportKnown = true,
                Conflict = new()
                {
                    ViewerEmpireIndex = Viewer, PartnerEmpireIndex = Partner, CrisisStatus = "OnGoing",
                    DemandSourcesRead = true, HasStalled = false, MustAnswerEnforcedDemand = false
                }
            };
            view.Diplomacy = new()
            {
                GrievanceViewerEmpireIndex = Viewer, MajorRelations = [peer], Demands = [],
                Grievances = [Card(Selection, after ? 0 : -1, after ? Turn : Observed, Quote)]
            };
            // Keep older slots and their sources. One older term deliberately has the same price.
            for (int slot = 1; slot <= 12; ++slot)
            {
                int amount = slot == 5 ? Quote : 200 + 25 * slot;
                view.Diplomacy.Demands.Add(Term(slot, Turn - 1, amount));
                view.Diplomacy.Grievances.Add(Card(20 + slot, slot, Turn - 1, amount));
            }
            if (after) view.Diplomacy.Demands.Add(Term(0, Turn, Quote));
            else peer.GrievanceOpportunities.Add(new()
            {
                GrievanceIndex = Selection, Action = "CreateDemand", GrievanceType = Kind,
                TurnObserved = Observed, MaxDuration = 10, IsAvailable = true, FailureFlags = "None",
                NumberOfUsableGrievances = 1
            });
            return view;
        }
    }

    private static void RunClaimObservation310Tests(Action<string, Action> run)
    {
        const string prefix = "PENDING [Unverified]: `CreateDemand` with Empire #0 is not confirmed.";
        const string fresh = "A new outgoing demand is visible";
        const string changed = "grievance observation turn changed";
        const string review = " Check `view_panel(tab=\"diplomacy\", targetId=\"0\")` before issuing another order.";
        const string notice = prefix + " " + fresh + ", but the " + changed + "." + review;

        static void Mutations(params (string Name, Action<ClaimWindow310> Change)[] cases)
        {
            foreach (var (name, change) in cases)
            {
                var example = new ClaimWindow310();
                change(example);
                var result = example.Read();
                Assert(result.Outcome == OrderOutcomeKind.PendingOrUnverified &&
                    !result.Feedback.Contains(fresh, StringComparison.Ordinal) &&
                    !result.Feedback.Contains(changed, StringComparison.Ordinal),
                    "Unexpected claim attribution for " + name);
            }
        }

        run("R310 claim observation reports a new term without confirming the selected grievance", () =>
        {
            var x = new ClaimWindow310();
            Assert(x.Before.Diplomacy.Demands.Count == 12 && x.After.Diplomacy.Demands.Count == 13 &&
                x.Prior.LinkedDemandIndex == -1 && x.Current.LinkedDemandIndex == 0 &&
                x.Prior.TurnCreated < x.Current.TurnCreated && x.Current.TurnCreated == x.Added.TurnCreated,
                "The positive case lost its observed transition.");
            string Evidence() => JsonSerializer.Serialize(new { x.Command, x.Ticket, x.Before.Diplomacy, End = x.After.Diplomacy });
            string original = Evidence();
            var observed = x.Read();
            Assert(observed.Outcome == OrderOutcomeKind.PendingOrUnverified && observed.Feedback == notice &&
                original == Evidence(), "The pending receipt changed evidence or inferred acceptance.");

            x.Current.LinkedDemandIndex = x.Added.Index = 19;
            x.After.Diplomacy.Demands.Reverse();
            var reordered = x.Read();
            Assert(reordered.Outcome == OrderOutcomeKind.PendingOrUnverified && reordered.Feedback == notice,
                "A valid unrelated ordering or nonzero slot hid the pending observation.");

            x = new();
            x.Prior.TileIndex = x.Current.TileIndex = 50;
            x.Prior.Column = x.Current.Column = 2;
            x.Prior.Row = x.Current.Row = 2;
            x.Before.Diplomacy.Demands.Clear();
            x.After.Diplomacy.Demands.RemoveRange(0, 12);
            x.Before.Diplomacy.Grievances.RemoveRange(1, 12);
            x.After.Diplomacy.Grievances.RemoveRange(1, 12);
            x.Start.Conflict.CrisisStatus = "None";
            var first = x.Read();
            Assert(first.Outcome == OrderOutcomeKind.PendingOrUnverified && first.Feedback == notice,
                "A first claim with a complete incident location should still be unconfirmed.");
        });

        run("R310 claim observation preserves applied, rejected, timed out and legacy dispositions", () =>
        {
            var x = new ClaimWindow310();
            x.Current.TurnCreated = x.Prior.TurnCreated;
            var applied = x.Read();
            Assert(applied.Outcome == OrderOutcomeKind.Applied &&
                applied.Feedback.Contains("linked demand `-1 -> 0`", StringComparison.Ordinal) &&
                applied.Feedback.Contains("Demand#0 created, validity=Valid", StringComparison.Ordinal) &&
                !applied.Feedback.Contains(fresh, StringComparison.Ordinal), "The original confirmed path regressed.");
            x = new();
            x.Ticket.Succeeded = false;
            x.Ticket.OrderResponse = x.Ticket.PostOrderResponse = "Invalid";
            x.Ticket.PostOrderResponseValue = 0;
            x.Ticket.OutcomeKind = OrderOutcomeKind.Failed;
            var rejected = x.Read();
            Assert(rejected.Outcome == OrderOutcomeKind.Failed && !rejected.Feedback.Contains(fresh, StringComparison.Ordinal),
                "A declined native order acquired a claim observation.");
            x = new();
            x.Ticket.Succeeded = false;
            x.Ticket.IsTimeout = true;
            x.Ticket.OrderResponse = "Timeout";
            x.Ticket.PostOrderResponse = null!;
            x.Ticket.PostOrderResponseValue = null;
            var timeout = x.Read();
            Assert(timeout.Outcome == OrderOutcomeKind.PendingOrUnverified &&
                !timeout.Feedback.Contains(fresh, StringComparison.Ordinal), "An expired ticket gained evidence.");
            x = new();
            x.Before.Meta.BridgeVersion = x.After.Meta.BridgeVersion = "0.6.19";
            var legacy = x.Read();
            Assert(legacy.Outcome == OrderOutcomeKind.PendingOrUnverified && legacy.Feedback == prefix + review,
                "A historical receipt changed.");
        });

        run("R310 claim observation requires a complete matching native ticket and selection", () => Mutations(
            ("absent ticket ID", x => x.Ticket.ActionId = ""),
            ("different ticket", x => x.Ticket.ActionId = "another-command"),
            ("missing order", x => x.Ticket.OrderType = ""),
            ("wrong order type", x => x.Ticket.OrderType = "OrderDiplomaticAction"),
            ("action type", x => x.Ticket.ActionType = "grievance_action_batch"),
            ("missing verdict", x => x.Ticket.OrderResponse = ""),
            ("missing post", x => x.Ticket.PostOrderResponse = null!),
            ("absent native receipt", x =>
            {
                x.Ticket.OrderType = "";
                x.Ticket.PostOrderResponse = null!;
                x.Ticket.PostOrderResponseValue = null;
            }),
            ("wrong post", x => x.Ticket.PostOrderResponse = "Invalid"),
            ("missing code", x => x.Ticket.PostOrderResponseValue = null),
            ("wrong code", x => x.Ticket.PostOrderResponseValue = 0),
            ("engine refusal", x => x.Ticket.EngineFailureFlags = ["Invalid"]),
            ("failure code", x => x.Ticket.FailureCode = "Unavailable"),
            ("missing selection", x => x.Command.Parameters.Remove("grievanceIndex")),
            ("wrong selection", x => x.Command.Parameters["grievanceIndex"] = "77"),
            ("noncanonical selection", x => x.Command.Parameters["grievanceIndex"] = "08"),
            ("aliased key", x =>
            {
                x.Command.Parameters = new(x.Command.Parameters, StringComparer.OrdinalIgnoreCase);
                x.Command.Parameters.Remove("grievanceIndex");
                x.Command.Parameters["GrievanceIndex"] = "8";
            }),
            ("other embassy", x => x.Command.Parameters["otherEmpireIndex"] = "3"),
            ("extra parameter", x => x.Command.Parameters["other"] = "1")));

        run("R310 claim observation rejects incomplete clocks, stale scopes and missing contact", () => Mutations(
            ("game", x => x.After.Meta.GameId = "other"),
            ("load", x => x.After.Meta.LoadId = "other"),
            ("turn", x => x.After.Meta.Turn++),
            ("empire", x => x.After.Meta.EmpireIndex = 2),
            ("changed owner", x => x.After.Meta.EmpireGuid++),
            ("unset owner", x => x.Before.Meta.EmpireGuid = x.After.Meta.EmpireGuid = 0),
            ("dead viewer", x => x.After.Meta.IsAlive = false),
            ("world", x => x.After.Meta.WorldWidth++),
            ("seed", x => x.Before.Meta.WorldSeed = 4),
            ("protocol", x => x.After.Meta.BridgeVersion = "0.6.19"),
            ("same frame", x => x.After.Meta.SandboxFrame = x.Before.Meta.SandboxFrame),
            ("no observation", x => x.Before.Meta.SeatObservationSequence = null),
            ("same observation", x => x.After.Meta.SeatObservationSequence = x.Before.Meta.SeatObservationSequence),
            ("reversed observation", x => x.After.Meta.SeatObservationSequence = x.Before.Meta.SeatObservationSequence - 1),
            ("missing time", x => x.Before.Meta.CapturedAtUtc = default),
            ("non-UTC", x => x.After.Meta.CapturedAtUtc = x.After.Meta.CapturedAtUtc.ToOffset(TimeSpan.FromHours(1))),
            ("same time", x => x.After.Meta.CapturedAtUtc = x.Before.Meta.CapturedAtUtc),
            ("time reversed", x => x.After.Meta.CapturedAtUtc = x.Before.Meta.CapturedAtUtc.AddTicks(-1)),
            ("missing input section", x => x.Before.UnavailableSections.Add("Diplomacy")),
            ("missing output section", x => x.After.UnavailableSections.Add("Diplomacy")),
            ("wrong holder", x => x.After.Diplomacy.GrievanceViewerEmpireIndex = 2),
            ("missing contact", x => x.Before.Meta.KnownFameStandings.RemoveAt(1)),
            ("ambiguous contact", x => x.After.Meta.KnownFameStandings.Add(x.After.Meta.KnownFameStandings[1])),
            ("dead partner", x => x.After.Meta.KnownFameStandings[1].IsAlive = false),
            ("partial embassy", x => x.Start.IsFullyKnown = false),
            ("ambiguous embassy", x => x.After.Diplomacy.MajorRelations.Add(x.End)),
            ("wrong embassy", x => x.Start.Conflict.PartnerEmpireIndex = 2),
            ("missing sources", x => x.Start.Conflict.DemandSourcesRead = null),
            ("incomplete sources", x => x.End.Conflict.DemandSourcesRead = false)));

        run("R310 claim observation binds both dates to the available pre-order opportunity", () => Mutations(
            ("older post", x => x.Current.TurnCreated--),
            ("future post", x => x.Current.TurnCreated++),
            ("future pre", x => x.Prior.TurnCreated = x.Offer.TurnObserved = x.Before.Meta.Turn + 1),
            ("expired", x => x.Prior.TurnCreated = x.Offer.TurnObserved = x.Before.Meta.Turn - 10),
            ("duration missing", x => x.Prior.MaxDuration = x.Current.MaxDuration = x.Offer.MaxDuration = null),
            ("duration changed", x => x.Current.MaxDuration++),
            ("wrong link", x => x.Current.LinkedDemandIndex = 77),
            ("already linked", x => x.Prior.LinkedDemandIndex = 4),
            ("missing prior", x => x.Before.Diplomacy.Grievances.RemoveAt(0)),
            ("missing post", x => x.After.Diplomacy.Grievances.RemoveAt(0)),
            ("duplicate source", x => x.After.Diplomacy.Grievances.Add(x.Current)),
            ("prior invalid", x => x.Prior.IsCurrentlyValid = false),
            ("post unknown", x => x.Current.IsCurrentlyValid = null),
            ("overridden", x => x.Current.OverridedByDemand = true),
            ("renounced", x => x.Prior.Renounced = true),
            ("not active", x => x.Current.Status = "Superseded"),
            ("opportunity lost", x => x.Start.GrievanceOpportunities.Clear()),
            ("opportunity repeated", x => x.Start.GrievanceOpportunities.Add(x.Offer)),
            ("opportunity retained", x => x.End.GrievanceOpportunities.Add(x.Offer)),
            ("opportunity unavailable", x => x.Offer.IsAvailable = false),
            ("opportunity flags", x => x.Offer.FailureFlags = "OwnerHasDemand"),
            ("opportunity date", x => x.Offer.TurnObserved++),
            ("opportunity duration", x => x.Offer.MaxDuration++),
            ("opportunity kind", x => x.Offer.GrievanceType = "Trespassing")));

        run("R310 claim observation rejects changed grievance targets and unverifiable prices", () => Mutations(
            ("wrong victim", x => x.Current.AggrievedEmpireIndex = 2),
            ("wrong offender", x => x.Prior.OffenderEmpireIndex = 3),
            ("original victim", x => x.Current.OriginalVictimEmpireIndex = null),
            ("original offender", x => x.Prior.OriginalOffenderEmpireIndex = null),
            ("obsolescence", x => x.Current.ObsoleteGainExact++),
            ("incident tile", x => x.Current.TileIndex = 12),
            ("incident column", x => x.Prior.Column = 4),
            ("incident row", x => x.Current.Row = 2),
            ("incomplete coordinates", x => x.Prior.TileIndex = x.Current.TileIndex = 3),
            ("inconsistent coordinates", x =>
            {
                x.Prior.TileIndex = x.Current.TileIndex = 50;
                x.Prior.Column = x.Current.Column = 2;
                x.Prior.Row = x.Current.Row = 3;
            }),
            ("entity", x => x.Current.TargetEntityGuid = 11),
            ("matching nonempty entities", x => x.Prior.TargetEntityGuid = x.Current.TargetEntityGuid = 11),
            ("region", x => x.Current.TargetTerritoryIndex = 4),
            ("named gain", x => x.Prior.TargetGainParamName = "unexpected"),
            ("legacy duration", x => x.Current.RemainingTurns = 8),
            ("changed category", x => x.Prior.GrievanceType = "Trespassing"),
            ("lost gain", x => x.Current.TargetGainType = ""),
            ("no exact quote", x => x.Prior.MoneyValueExact = null),
            ("lost display", x => x.Current.MoneyValue = null),
            ("price drift", x => x.Current.MoneyValueExact++),
            ("consistent zero", x => SetQuote(x, 0)),
            ("consistent fraction", x => SetQuote(x, 1750.5m)),
            ("out of range", x => SetQuote(x, 2147483648m)),
            ("wrong float", x => x.Added.MoneyValue = 1751),
            ("wrong exact value", x => x.Added.MoneyValueExact = 1751)));

        run("R310 claim observation needs one new single-source term and every prior term", () => Mutations(
            ("missing term", x => x.After.Diplomacy.Demands.Remove(x.Added)),
            ("term existed", x => x.Before.Diplomacy.Demands.Add(ClaimWindow310.Term(0, 40, 1750))),
            ("same slot against another peer", x =>
            {
                x.Before.Meta.KnownFameStandings.Add(new() { EmpireIndex = 3, IsAlive = true });
                x.Before.Diplomacy.Demands[0].Index = 0;
                x.Before.Diplomacy.Demands[0].TargetEmpireIndex = 3;
            }),
            ("duplicate term", x => x.After.Diplomacy.Demands.Add(x.Added)),
            ("another new term", x => x.After.Diplomacy.Demands.Add(ClaimWindow310.Term(70, 41, 325))),
            ("missing old term", x => x.After.Diplomacy.Demands.RemoveAt(3)),
            ("old price changed", x => x.After.Diplomacy.Demands[1].MoneyValueExact++),
            ("old quote changed", x => x.After.Diplomacy.Demands[1].WarScoreCostExact = 0),
            ("old validity changed", x => x.After.Diplomacy.Demands[1].Status = "Invalid"),
            ("replaced old slot", x => x.After.Diplomacy.Demands[1].Index = 88),
            ("wrong issuer", x => x.Added.InitiatorEmpireIndex = 3),
            ("wrong partner", x => x.Added.TargetEmpireIndex = 3),
            ("wrong slot", x => x.Added.Index = 16),
            ("older term", x => x.Added.TurnCreated--),
            ("wrong kind", x => x.Added.GrievanceType = "Trespassing"),
            ("wrong gain", x => x.Added.TargetGainType = "Territory"),
            ("named term", x => x.Added.TargetGainParamName = "unexpected"),
            ("territorial term", x => x.Added.TargetTerritoryIndex = 10),
            ("unknown status", x => x.Added.Status = ""),
            ("invalid term", x => x.Added.Status = "Invalid"),
            ("mixed sources", x => x.Added.GrievanceCount = 2),
            ("no source", x => x.Added.GrievanceCount = 0),
            ("incoming reference", x => x.Added.IncomingReference = "other"),
            ("conversion", x => x.Added.ConversionGainExact = 0),
            ("display conversion", x => x.Added.ConversionGain = 0),
            ("second matching source", x => x.After.Diplomacy.Grievances.Add(ClaimWindow310.Card(77, 0, 41, 1750)))));

        static void SetQuote(ClaimWindow310 x, decimal amount)
        {
            x.Prior.MoneyValueExact = x.Current.MoneyValueExact = x.Added.MoneyValueExact = amount;
            x.Prior.MoneyValue = x.Current.MoneyValue = x.Added.MoneyValue = (float)amount;
        }
    }
}
