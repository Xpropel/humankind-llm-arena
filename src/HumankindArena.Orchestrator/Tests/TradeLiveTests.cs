using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunTradeLiveTests(Action<string, Action> Run)
    {
        Run("Trade upkeep separates the observed total from a known-link subtotal, and conceals unappeared resource names", () =>
        {
            var view = Batch2BaseView(2);
            view.Meta.KnownFameStandings = new() { new() { EmpireIndex = 1 } };
            view.Diplomacy.MajorRelations = new()
            {
                new() { OtherEmpireIndex = 1, OtherEmpireName = "Partner", ExternalTrade = new() { CurrentUpkeep = 12,
                    Offers = { new() { ResourceName = "FutureSecret", LocalizedName = "FutureSecret", ResourceType = "FutureSecret", PurchasedCount = 1 } } } },
                new() { OtherEmpireIndex = 3, OtherEmpireName = "UnmetSecret", ExternalTrade = new() { CurrentUpkeep = 29 } }
            };
            view.Economy.TradeUpkeep = -1;
            var ledger = new System.Text.StringBuilder();
            EnginePanelInspector.AppendEmpireMoneyReconciliation(ledger, view);
            Assert(EnginePanelInspector.KnownTradeSubtotal(view) == 12 && EnginePanelInspector.ExactTotalTradeUpkeep(view)==null &&
                   EnginePanelInspector.PartnerTradeUpkeep(view, 3) < 0 &&
                   !ledger.ToString().Contains("FutureSecret") && !ledger.ToString().Contains("UnmetSecret"),
                   "Hidden links or unappeared resource types reached the reconciliation.");
            view.Economy.TradeUpkeep = 0;
            string panel = EnginePanelInspector.InspectPanel(view, "economy", null);
            Assert(EnginePanelInspector.ComputeTotalForeignTradeUpkeep(view) == 0 &&
                   panel.Contains("ForeignTradeUpkeep=`0/t`") && !panel.Contains("ForeignTradeLicenseUpkeep=`-12"),
                   "A real zero was replaced by a stale partner quote.");
            view.Economy.TradeUpkeep = 0.02f;
            Assert(EnginePanelInspector.ComputeTotalForeignTradeUpkeep(view) == 0.02f, "A low valid rate triggered the fallback.");
            view.Meta.KnownFameStandings.Clear();
            view.Economy.TradeUpkeep = -1;
            Assert(EnginePanelInspector.ComputeTotalForeignTradeUpkeep(view) < 0, "Absent costs are not a known zero.");
        });

        Run("Demand cost follows this player's matching surrender quote, excluding stale and unrelated pool slots", () =>
        {
            var view = Batch2BaseView(2);
            view.Meta.KnownFameStandings = new() { new() { EmpireIndex = 1 } };
            var demand = new DemandDto { InitiatorEmpireIndex = 2, TargetEmpireIndex = 1, Index = 4, GrievanceCount = 3,
                Status = "Valid", GrievanceType = "Trespassing", TargetGainType = "Money", TurnCreated = view.Meta.Turn - 1 };
            var term = new SurrenderDemandTermDto { DemandIndex = 4, DemandGainType = "Money",
                NumberOfGrievances = 3, WarCostPerGrievance = 12 };
            var offer = new SurrenderPropositionDto { PoolAllocationIndex = 2, WinnerEmpireIndex = 2, LoserEmpireIndex = 1,
                Status = "Proposed", ProposedAtTurn = view.Meta.Turn, DemandTerms = { term } };
            var terms = view.Diplomacy.SurrenderPropositions;
            float Price() => DiplomaticViewerRules.DemandWarScoreCost(view.Meta, demand, terms);
            Assert(Price() == -1 && EnginePanelInspector.FormatActiveDemandSummaryLine(view, demand, true)
                .Contains("WarScoreCost=`unknown`"), "Missing terms were presented as a fixed charge.");
            terms.Add(offer);
            Assert(Price() == 36, "Engine unit price lost.");
            int created=term.ClaimCreated;
            var savedVersion=view.Meta.BridgeVersion;
            view.Meta.BridgeVersion=ArenaRelease.Current;
            demand.WarScoreCostExact=30;
            string Display()=>EnginePanelInspector.FormatActiveDemandSummaryLine(view,demand,true);
            Assert(Price()==-1 && Display().Contains("WarScoreCost=`unknown`"),"Unverified live demand quote.");
            term.CurrentValidity=true;term.ClaimCreated=demand.TurnCreated;term.GrievanceType=demand.GrievanceType;
            Assert(Price()==36 && Display().Contains("WarScoreCost=`36`"),"Missing verified per-grievance quote.");
            term.ClaimCreated++;Assert(Price()==-1,"Reused slot crossed claims.");
            view.Meta.BridgeVersion=savedVersion;term.CurrentValidity=null;term.ClaimCreated=created;
            demand.WarScoreCostExact=null;
            term.WarCostPerGrievance = 0;
            Assert(Price() == 0, "A genuine zero price was dropped.");
            term.WarCostPerGrievance = 7;
            demand.WarScoreCost = Price();
            Assert(EnginePanelInspector.FormatActiveDemandSummaryLine(view, demand, false).Contains("WarScoreCost=`21`"),
                "Updated surrender quote not rendered.");
            term.NumberOfGrievances++;
            Assert(Price() == -1, "Reused or mismatched pool index accepted.");
            term.NumberOfGrievances--;
            term.IsObsolete = true;
            Assert(Price() == -1, "Obsolete demand priced.");
            term.IsObsolete = false;
            offer.ProposedAtTurn = view.Meta.Turn - 3;
            Assert(Price() == -1, "Pre-existing proposal used for a new demand.");
            offer.ProposedAtTurn = view.Meta.Turn;
            offer.LoserEmpireIndex = 0;
            Assert(Price() == -1, "Another player's quote leaked.");
            offer.LoserEmpireIndex = 1;
            view.Meta.KnownFameStandings.Clear();
            Assert(Price() == -1, "Unknown party priced.");
        });

        Run("Independent people treaty lists distinguish missing influence quotes, missing flags and actual free treaties", () =>
        {
            var minor = new MinorFactionRelationDto
            {
                EnactTreatyFailures = { "OpenContact=None", "Puppet=Unknown", "Assimilate=NotEnoughInfluence" },
                EnactTreatyCosts = { 0f, 27f }
            };
            string Details() => EnginePanelInspector.FormatMinorPatronagePanelDetail(minor);
            Assert(Details().Contains("OpenContact(cost=`0` Inf)") &&
                Details().Contains("Puppet(cost=`27` Inf, flags=`Unknown`)") &&
                Details().Contains("Assimilate(cost=unknown, flags=`NotEnoughInfluence`)") &&
                !EnginePanelInspector.FormatMinorPatronageCompactTag(minor).Contains("Puppet"),
                "A partial treaty row was presented as a free or blocked treaty.");
            minor.EnactTreatyCosts.Add(81);
            Assert(Details().Contains("Assimilate(cost=`81` Inf"), "Newly available quote was ignored.");
        });
    }
}
