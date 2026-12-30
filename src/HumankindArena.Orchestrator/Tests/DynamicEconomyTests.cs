using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunDynamicEconomyTests(Action<string, Action> Run)
    {
        Run("Player resource tooltip separates deposits, deliveries, licenses, diversions and unassigned totals",()=>
        {
            var v=FieldView();
            var r=new EmpireResourceStateDto{Name="Strategic02",LocalizedName="Copper",HasAppeared=true,
                IsDiscovered=true,IsStrategic=true,TotalAccessCount=20,ExtractedInOwnTerritories=3};
            var offer=new TradedResourceOfferDto{ResourceName=r.Name,ResourceType="Resource02",PurchasedCount=6,AvailableCount=5};
            string Detail()=>EnginePanelInspector.ResourceReceiptText(v,r,compact:false);
            string Delivery()=>EnginePanelInspector.DeliveryText(v,offer);
            Assert(Detail().Contains("unavailable") && Delivery().Contains("unknown"), "Missing receipt invented.");
            r.Receipt=new(){Cities=8,Outposts=2,Spy=1,Leech=1,Foreign=3};
            offer.ReceivedCount=3;
            v.Economy.Resources=[r];
            v.Diplomacy.MajorRelations=[new(){OtherEmpireIndex=2,ExternalTrade=new(){Offers=[offer]}}];
            var panel=EnginePanelInspector.InspectPanel(v,"economy",null);
            Assert(Delivery().Contains("3/6") && !Delivery().Contains("5/6") &&
                Detail().Contains("Unattributed=`5`") && Detail().Contains("Foreign=`3`") &&
                !panel.Contains("Infra/EmpireBonus") && panel.Contains("BoughtFromForeign=`6`") && panel.Contains(Detail()),
                "Stale license count or supply replaced a measured receipt.");
            r.Receipt.Foreign=0;offer.ReceivedCount=0;
            Assert(Delivery().Contains("0/6") && Detail().Contains("Foreign=`0`"),"Zero delivery unavailable.");
            r.Receipt.Cities=int.MaxValue;
            Assert(Detail().Contains("unavailable"),"Receipt overflow.");
            r.Receipt.Cities=8;r.HaveGodAccess=true;
            Assert(Detail().Contains("unavailable"),"Observer-only resource source crossed into the ledger.");
            r.HaveGodAccess=false;r.IsDiscovered=false;
            Assert(Detail().Contains("unavailable"),"Tooltip for unrevealed resource admitted.");
        });
        Run("Received licenses stay with their viewer, known supplier and discovered resource",()=>
        {
            var v=FieldView(0);
            foreach (var tile in v.Map.ExploredHexTiles.Where(x => x.VisibilityState != "LiveVisible"))
                tile.MovementCost = null;
            v.Meta.BridgeVersion="0.6.17";
            v.Meta.NumberOfMajorEmpires=4;
            v.Meta.KnownFameStandings=[new(){EmpireIndex=0,IsSelf=true},new(){EmpireIndex=1}];
            var item=new EmpireResourceStateDto{Name="Strategic02",HasAppeared=true,IsDiscovered=true,
                TotalAccessCount=6,Receipt=new(){Cities=3,Foreign=3}};
            v.Economy.Resources=[item];
            var row=new TradedResourceOfferDto{ResourceName="Strategic02",PurchasedCount=5,ReceivedCount=3,AvailableCount=4,SharedCount=0};
            var link=new TradePartnerStateDto{RoadStatus="Active",Offers=[row]};
            var relation=new MajorDiplomaticRelationDto{OtherEmpireIndex=1,ExternalTrade=link};
            v.Diplomacy.MajorRelations=[relation];
            bool Allowed()
            {
                try{PlayerViewBoundary.Check(v,0,v.Meta.GameId,v.Meta.Turn);return true;}
                catch(InvalidDataException){return false;}
            }
            Assert(Allowed(),"Valid shortage discarded.");
            row.ReceivedCount=4;Assert(!Allowed(),"Bilateral receipts exceed measured receipts.");
            row.ReceivedCount=3;relation.OtherEmpireIndex=2;Assert(!Allowed(),"Unknown contact accepted.");
            relation.OtherEmpireIndex=1;link.RoadStatus="Suspended";Assert(!Allowed(),"Suspended link still delivering.");
            row.ReceivedCount=0;Assert(Allowed(),"Known zero on frozen route discarded.");
            row.ReceivedCount=null;
            item.MapResourceName=row.ResourceType="Resource02";
            row.ValidAccesses=[];row.FrozenAccesses=[new(){Value=5}];
            Assert(Allowed(),"Valid frozen components discarded.");
            relation.OtherEmpireIndex=2;Assert(!Allowed(),"Raw rows of an unknown supplier accepted.");
            relation.OtherEmpireIndex=1;item.WondrousOwnerEmpireIndex=2;
            Assert(!Allowed(),"Wondrous owner leaked before contact.");
            item.WondrousOwnerEmpireIndex=null;
            item.Receipt.AccessesFromCities=[new(){SettlementGuid=ulong.MaxValue}];
            Assert(!Allowed(),"Foreign settlement leaked through resource sources.");
            item.Receipt.AccessesFromCities=null!;
            item.IsDiscovered=false;Assert(!Allowed(),"Unrevealed receipt accepted.");
        });
        Run("The queue, build cards and city panel follow actual affinity-adjusted yields including zero", () =>
        {
            var view = Batch2BaseView();
            var city = view.Settlements[0];
            city.ScienceModeActive = true;
            city.LiveMeasures = new() { ProductionNetAfterAffinityBonuses = 15, ScienceNetAfterAffinityBonuses = 22.125f };
            var item = new AvailableConstructionDto { ProductionCost = 60, ExactTurnsToBuild = 50 };
            var row = city.ConstructionQueue[0];
            string Panel() => EnginePanelInspector.InspectPanel(view, "cities", "791");
            Assert(ConstructionQueueTiming.For(row, city, view).Turns == 4 &&
                ConstructionQueueTiming.BuildLabel(item, ConstructionQueueTiming.CityRate(city)) == "4" &&
                Panel().Contains("Sci=`+22.125/t`"), "Affinity totals were replaced by base values or an old estimate.");
            city.LiveMeasures.ProductionNetAfterAffinityBonuses = 0;
            city.LiveMeasures.ScienceNetAfterAffinityBonuses = 0;
            Assert(ConstructionQueueTiming.For(row, city, view).Turns == null && Panel().Contains("Sci=`0.0/t`"),
                "A measured zero must supersede previous production.");
        });
        Run("Growth constraints and fractional public order thresholds change with the city", () =>
        {
            var view = Batch2BaseView();
            view.Meta.BridgeVersion = "0.6.15";
            var city = view.Settlements[0];
            city.LiveMeasures = new() { GrowthGainOrLoss = 10 };
            city.MaxPopulationGainedPerTurn = 0;
            string Panel() => EnginePanelInspector.InspectPanel(view, "cities", "791");
            Assert(Panel().Contains("population gain capped at 0") && !Panel().Contains("t to +1 Pop"), "Zero growth cap lost.");
            city.MaxPopulationGainedPerTurn = 1;
            Assert(Panel().Contains("~`6`t to +1 Pop"), "Changed cap was ignored.");
            city.LiveMeasures.GrowthGainOrLoss = null;
            Assert(!Panel().Contains("t to +1 Pop"), "Missing stock change replaced with raw food.");
            view.Economy.PublicOrderCrisisThreshold = 38.25f;
            view.Economy.PublicOrderEcstaticThreshold = 78.25f;
            Assert(EnginePanelInspector.ResolvePublicOrderBand(38.25f, view) == "Unrest" &&
                EnginePanelInspector.ResolvePublicOrderBand(38.251f, view) == "Contentment" &&
                EnginePanelInspector.ResolvePublicOrderBand(78.251f, view) == "Jubilation", "Rounded threshold changed eligibility.");
            view.Economy.PublicOrderEcstaticThreshold = 0;
            Assert(EnginePanelInspector.ResolvePublicOrderBand(15, view) == "Unknown", "Guessed a threshold with no observation.");
        });
        Run("The viewer's own luxury production and measured supremacy ratio are independent of extraction and imports", () =>
        {
            var v = Batch2BaseView();
            v.Meta.BridgeVersion = "0.6.15";
            var luxury = new EmpireResourceStateDto { Name = "Luxury21", LocalizedName = "Incense", HasAppeared = true,
                MapResourceName = "Resource21", WondrousDefinitionName = "Extension_Wondrous_Resource21",
                ProducedAccessCount = 0, ExtractedInOwnTerritories = 4, TotalAccessCount = 8, SupremacyRequiredCount = 3,
                WorldTotalDepositsCount = 8, ResourceDepositSupremacyRatio = .375f, WondrousTechnologyResearched = true };
            v.Economy.Resources.Add(luxury);
            string Note() => EnginePanelInspector.FormatWondrousSupremacyLockNote("Extension_Wondrous_Resource21", v);
            Assert(Note().Contains("OwnProduced=`0`") && Note().Contains(">=37.5%") &&
                EnginePanelInspector.InspectPanel(v, "economy", null).Contains("Supremacy=`0/3`"), "Wrong threshold or real zero lost.");
            luxury.ResourceDepositSupremacyRatio = null;
            Assert(Note().Contains("unknown share") && !Note().Contains(">=50%"), "Guessed a base threshold.");
        });
        Run("Research timing and cost use the matching head only, including zero and stale estimates", () =>
        {
            var view = Batch2BaseView();
            var row = view.Technology.Queue[0];
            view.Meta.EmpireInfo = new() { CurrentTechnologyInfo = new()
                { TechnologyDefinitionName = row.DefinitionName, IndexInQueue = 0, ResearchCost = 78.125f, NumberOfRemainingResearchTurn = 0 } };
            Assert(ResearchQueueTiming.Progress(view, row) == "25/78.125" && ResearchQueueTiming.Turns(view, row) == 0,
                "Live research progress should use current cost and zero turns.");
            view.Meta.EmpireInfo.CurrentTechnologyInfo.IndexInQueue = 1;
            Assert(ResearchQueueTiming.Progress(view, row) == "25/100" && ResearchQueueTiming.Turns(view, row) == 3 &&
                ResearchQueueTiming.Value(-1) == "?", "A stale sibling or an unknown stock replaced the live values.");
        });
        Run("Multi-worker validation checks the full request against current source, destination and available citizens", () =>
        {
            var view = Batch2BaseView();
            var city = view.Settlements[0];
            city.Workplaces = new()
            {
                new() { WorkplaceType = "Food", AssignedPopulation = 3, MaxSlots = 4 },
                new() { WorkplaceType = "Industry", AssignedPopulation = 1, MaxSlots = 2 },
                new() { WorkplaceType = "Science", AssignedPopulation=0, MaxSlots = 4 }, new() { WorkplaceType = "Money", AssignedPopulation=0, MaxSlots = 2 }
            };
            string? Check(string from, string to, string delta) => SimulationOrderToolHandler.ValidateAgainstLiveState(
                new() { ActionType = "adjust_workplace_population", Parameters = new()
                { ["settlementGuid"] = "791", ["workplace"] = from, ["toWorkplace"] = to, ["delta"] = delta } }, view);
            Assert(Check("Food", "Industry", "2")?.Contains("DestinationWorkplaceShort") == true &&
                Check("Industry", "Science", "2")?.Contains("SourceWorkplaceShort") == true &&
                Check("Science", "", "2")?.Contains("InvalidWorkplace") == true &&
                Check("Food", "Industry", "0")?.Contains("ZeroDelta") == true, "Invalid count accepted.");
            city.Workplaces[1].MaxSlots = 3;
            Assert(Check("Food", "Industry", "2") == null, "An updated vacancy count did not re-enable an eligible move.");
            city.Workplaces[3].AssignedPopulation=null;
            Assert(Check("Science","","1")?.Contains("WorkforceUnavailable")==true,
                "A missing specialist count created an idle worker.");
        });
    }
}
