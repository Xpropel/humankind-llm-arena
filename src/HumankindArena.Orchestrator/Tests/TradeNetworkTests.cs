using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunTradeNetworkTests(Action<string, Action> Run)
    {
        Run("Diplomatic badges show own current timeout but only public levels for fully known contacts",()=>
        {
            var v=FieldView(0);
            v.Meta.NumberOfMajorEmpires=4;
            v.Meta.KnownFameStandings=[new(){EmpireIndex=0,IsSelf=true},new(){EmpireIndex=1}];
            var self=new DiplomaticReputation {Viewer=0,Owner=0,Turn=v.Meta.Turn,DisplayState="Self",
                Badges=[new(){Name="Hero",Level=1,RemainingTurns=0}]};
            var other=new DiplomaticReputation {Viewer=0,Owner=1,Turn=v.Meta.Turn,DisplayState="War",
                Badges=[new(){Name="Merchant",Level=3}]};
            var peer=new MajorDiplomaticRelationDto{OtherEmpireIndex=1,OtherIsAlive=true,DiplomaticState="War",PublicReputation=other};
            v.Diplomacy.MajorRelations=[peer];v.Diplomacy.OwnReputation=self;
            string Read()=>EnginePanelInspector.ReputationLine(v,peer);
            Assert(EnginePanelInspector.ReputationLine(v).Contains("Hero Lv1 (0 turns left)") &&
                Read().Contains("Merchant Lv3") && !Read().Contains("turns left") &&
                !DiplomaticViewerRules.HasPrivateDiplomacyRows(v),"Known public badge lost or stale clock.");
            other.Badges[0].RemainingTurns=0;
            Assert(Read()=="" && DiplomaticViewerRules.HasPrivateDiplomacyRows(v),"A peer's private zero timeout was disclosed.");
            other.Badges[0].RemainingTurns=null;
            peer.DiplomaticState="PartialyKnown";Assert(Read()=="","Partial contact granted badges.");
            peer.DiplomaticState="VassalToExternal";Assert(Read().Length>0,"Known vassal substate discarded.");
            other.DisplayState="Unknown";Assert(Read()=="","Undisclosed vassal substate granted badges.");
            other.DisplayState="War";other.Turn--;Assert(Read()=="","Stale badge list.");
            other.Turn++;other.Viewer=3;Assert(Read()=="","Foreign badge view.");
            other.Viewer=0;v.Meta.KnownFameStandings.Clear();Assert(Read()=="","Lost contact retained.");
            self.Badges.Add(new(){Name="Monster",Level=2});
            Assert(EnginePanelInspector.ReputationLine(v).Contains("Monster"),"Distinct native badges suppressed.");
            self.Badges.Add(new(){Name="Hero",Level=2});
            Assert(EnginePanelInspector.ReputationLine(v)=="","Conflicting levels.");
            self.Badges.Clear();Assert(EnginePanelInspector.ReputationLine(v).Contains("none active"),"No badges confused with unavailable.");
        });
        static EmpireCompleteHumanView TradeFrame()
        {
            var v=BuildBaseEra1View();
            v.Meta.BridgeVersion=ArenaRelease.Current;
            v.Meta.EmpireIndex=1;v.Meta.NumberOfMajorEmpires=4;
            v.Meta.KnownFameStandings=[new(){EmpireIndex=1,IsSelf=true},new(){EmpireIndex=2}];
            v.Economy.Resources=[new(){Name="Luxury12",MapResourceName="Resource12",HasAppeared=true,
                IsDiscovered=true,HaveGodAccess=false,TotalAccessCount=2,TotalAccessCountExact=2}];
            v.Diplomacy.MajorRelations=[new(){OtherEmpireIndex=2,OtherEmpireName="Peer",
                OtherIsAlive=true,DiplomaticState="Peace",ExternalTrade=new(){
                RoadStatus="Suspended",TradeFailureFlags="TradeLinkSuspended",CurrentUpkeepExact=0,
                Offers=[new(){ResourceName="Luxury12",ResourceType="Resource12",PurchasedCount=2,
                    AvailableCount=0,AffordableCount=-2,MoneyCostExact=40,
                    ValidAccesses=[],FrozenAccesses=[new(){Value=2}],
                    IncreaseTradeFailures="TradeLinkSuspended",DecreaseTradeFailures="TradeLinkSuspended"}]}}];
            return v;
        }
        Run("Trade20 | frozen, short and leeched copies stay distinct from a negative market quote",()=>
        {
            var v=TradeFrame();var link=v.Diplomacy.MajorRelations.Single().ExternalTrade!;
            var o=link.Offers.Single();
            string Panel(string tab)=>EnginePanelInspector.InspectPanel(v,tab,tab=="economy"?null:"2");
            foreach (string tab in new[]{"trade","diplomacy","economy"})
            {
                string p=Panel(tab);
                Assert(p.Contains("[FROZEN]") && p.Contains("0/2") && !p.Contains("[SHORT SUPPLY]") &&
                    !p.Contains("SHORT-SUPPLIED") && !p.Contains("short-supplied deficit") &&
                    !p.Contains("dead/excess"),"Frozen access became an active shortage in "+tab);
            }
            Assert(Panel("trade").Contains("Affordable=-2") && Panel("trade").Contains("Current=0/t") &&
                Panel("diplomacy").Contains("CurrentUpkeep=`0/t`"),"A real zero or a signed quote was hidden.");
            link.RoadStatus="Active";link.TradeFailureFlags="None";
            o.ValidAccesses=[new(){Value=2,ShortSupply=1,LeechedResources=1}];o.FrozenAccesses=[];
            Assert(Panel("trade").Contains("[SHORT SUPPLY] [LEECHED]") &&
                !Panel("trade").Contains("[FROZEN]"),"Active source components were conflated.");
            o.ValidAccesses[0].ShortSupply=0;
            Assert(Panel("trade").Contains("[LEECHED]") && !Panel("trade").Contains("[SHORT SUPPLY]"),
                "A diverted copy became a supplier shortage.");
            o.ValidAccesses=null;o.FrozenAccesses=null;link.CurrentUpkeepExact=null;link.CurrentUpkeep=null;
            Assert(Panel("trade").Contains("received copies unknown") && Panel("trade").Contains("Current=unknown") &&
                !Panel("trade").Contains("[SHORT SUPPLY]"),"No receipt became a delivery, a zero cost or a shortage.");
            o.ValidAccesses=[];o.FrozenAccesses=[new(){Value=2}];o.SharedCount=1;
            Assert(Panel("trade").Contains("received copies unknown") && !Panel("trade").Contains("[FROZEN]"),
                "A shared source was assigned to the purchased copies.");
        });

        Run("Trade20 | route counts distinguish resource rows from the buyer's single partner total",()=>
        {
            var v=TradeFrame();
            var link=v.Diplomacy.MajorRelations.Single().ExternalTrade!;
            link.RoadStatus="Active";link.TradeFailureFlags="None";
            link.CurrentUpkeepExact=13.125m;link.CurrentUpkeep=13.125f;
            link.Offers.Clear();v.Economy.Resources.Clear();
            var net=new ViewerTradeNetworkDto{ViewerEmpireIndex=1};
            v.Diplomacy.TradeNetwork=net;
            foreach(string suffix in new[]{"12","13","14"})
            {
                bool import=suffix!="14";
                string name="Luxury"+suffix, key="Resource"+suffix;
                v.Economy.Resources.Add(new(){Name=name,MapResourceName=key,HaveGodAccess=false,
                    HasAppeared=true,IsDiscovered=true});
                link.Offers.Add(new(){ResourceType=key,ResourceName=name,AvailableCount=1,
                    PurchasedCount=import?1:0,OtherPurchasedCount=import?0:1,MoneyCostExact=17m});
                net.ActiveTradeRoutes.Add(new(){OriginEmpireIndex=import?2:1,DestinationEmpireIndex=import?1:2,
                    ResourceName=name,ResourceType=key,TradeRoadStatus="Active",TradedAccessCount=1,
                    DeliveredAccessCount=1,SetupCostExact=import?17m:null,
                    LinkUpkeepExact=import?13.125m:null,PartnerLinkUpkeepExact=import?13.125m:null});
            }
            string Page()=>EnginePanelInspector.InspectPanel(v,"trade","2");
            const string scope="Route counts refer to resource rows. Count import upkeep once per partner.";
            string page=Page();
            Assert(page.Contains(scope) && page.Contains("#### Imports <- E2 (2 route(s))") &&
                page.Contains("#### Exports -> E2 (1 route(s))") && page.Contains("Price=17 ") &&
                page.Contains("- Link upkeep | Current=13.125/t | Base=") && page.Split("13.125/t").Length==2 &&
                !page.Contains("LinkUpkeep=") && !page.Contains("26.25/t"),
                "Import rows share one buyer-side total. A reverse export must not add a second charge.");
            link.CurrentUpkeepExact=null;link.CurrentUpkeep=null;
            string missing=Page();
            Assert(missing.Contains("Current=unknown") && !missing.Contains("13.125/t"),
                "Route aliases cannot replace a missing market reading.");
            link.CurrentUpkeepExact=0;
            Assert(Page().Contains("Current=0/t"),"An explicit zero must stay visible.");
            Assert(!EnginePanelInspector.InspectPanel(v,"trade","internal").Contains(scope),
                "Partner guidance appeared on the domestic page.");
            net.ViewerEmpireIndex=2;
            Assert(!Page().Contains(scope),"A foreign network triggered a route heading.");
            net.ViewerEmpireIndex=1;v.Meta.BridgeVersion="0.6.18";
            string legacy=Page();
            Assert(!legacy.Contains(scope) && legacy.Contains("LinkUpkeep=13.125/t"),
                "The historical route format changed.");
        });

        Run("Trade20 | exchange warnings are distinct from individual receipts",()=>
        {
            var v=TradeFrame();var link=v.Diplomacy.MajorRelations.Single().ExternalTrade!;
            var o=link.Offers.Single();
            link.RoadStatus="Active";link.TradeFailureFlags="None";
            o.ValidAccesses=[new(){Value=2}];o.FrozenAccesses=[];o.AvailableCount=2;o.AffordableCount=0;
            o.IncreaseTradeFailures="None";o.DecreaseTradeFailures="None";
            v.Diplomacy.TradeNetwork=new(){ViewerEmpireIndex=1,ActiveTradeRoutes=[
                new(){OriginEmpireIndex=2,DestinationEmpireIndex=1,ResourceName="Luxury12",ResourceType="Resource12",
                    TradeRoadStatus="Active",TradedAccessCount=2,DeliveredAccessCount=2,IsShortSupplied=true,IsLeeched=true}]};
            string p=EnginePanelInspector.InspectPanel(v,"trade","2");
            Assert(p.Contains("[EXCHANGE SHORT SUPPLY]") && p.Contains("[LINK LEECHED]") &&
                !p.Contains("[SHORT SUPPLY]") && !p.Contains("[LEECHED]") && p.Contains("delivering `2/2`"),
                "A whole exchange warning was assigned to a fully received license.");
            v.Meta.KnownFameStandings.RemoveAll(x=>x.EmpireIndex==2);
            Assert(!EnginePanelInspector.InspectPanel(v,"trade","2").Contains("Resource12"),"Former peer details disclosed.");
        });

        Run("Trade20 | crisis errors report the operation and leave delivery and billing open",()=>
        {
            var v=TradeFrame();var link=v.Diplomacy.MajorRelations.Single().ExternalTrade!;
            var o=link.Offers.Single();
            string Explanation()=>EnginePanelInspector.FormatTradeCrisisRuleLine(2,link);
            o.AvailableCount=4;o.AffordableCount=2;
            link.TradeFailureFlags=o.IncreaseTradeFailures=o.DecreaseTradeFailures="OnGoingCrisis";
            foreach(string status in new[]{"None","Active","Suspended"})
            {
                link.RoadStatus=status;
                string p=EnginePanelInspector.InspectPanel(v,"diplomacy","2");
                Assert(p.Contains("Road=`"+status+"`") && p.Contains("The link reports a crisis lock") &&
                    !p.Contains("continue delivering") && !p.Contains("charging") && !p.Contains("pending Demand"),
                    "A crisis was treated as a future receipt or a specific pending demand.");
            }
            foreach (string count in new[]{"0","3"})
            {
                var command=new GameActionCommandDto{ActionType="trade_resource",
                    Parameters=new(){{"otherEmpireIndex","2"},{"resourceType","Resource12"},{"count",count}}};
                string error=SimulationOrderToolHandler.ValidateAgainstLiveState(command,v)??"";
                Assert(error.Contains(count=="0"?"TradeCancelBlocked":"TradeOfferBlocked") &&
                    error.Contains("OnGoingCrisis") && !error.Contains("continue delivering") && !error.Contains("charging"),
                    "An operation lost its native denial or promised future billing.");
            }
            var same=new GameActionCommandDto{ActionType="trade_resource",
                Parameters=new(){{"otherEmpireIndex","2"},{"resourceType","Resource12"},{"count","2"}}};
            string advice=SimulationOrderToolHandler.ValidateAgainstLiveState(same,v)??"";
            Assert(advice.Contains("TradeCountEqualsCurrent") && !advice.Contains("count=3"),
                "The unchanged-total hint offered a blocked increase.");
            link.TradeFailureFlags="None";o.IncreaseTradeFailures="None";
            o.DecreaseTradeFailures="InvalidAmountSelected, OnGoingCrisis";
            Assert(Explanation().Contains("An offer reports") && !Explanation().Contains("both"),"One flag locked both directions.");
            o.DecreaseTradeFailures="NotOnGoingCrisis";Assert(Explanation()=="","Crisis matched a substring.");
        });

        Run("Trade20 | a retained native notice cannot assign cause to today's frozen market",()=>
        {
            var v=TradeFrame();v.Meta.Turn=14;
            var notice=new TurnNotificationDto{NotificationId=3,ViewerEmpireIndex=1,
                ObservedAtTurn=14,FirstSeenTurn=12,IsNewThisTurn=false,
                Category="TradeRelationShortSuppliedStillOnGoing",Status="None",Channel="Native",
                DataType="TradeRelationShortSuppliedStillOnGoingNotificationData"};
            v.EventsAndNotifications.RecentNotifications=[notice];
            string Read()=>EnginePanelInspector.InspectPanel(v,"notifications",null);
            string line=Read();
            Assert(line.Contains("Check current supplier receipts") && !line.Contains("Resource12") &&
                !line.Contains("Short-Supplied Imports"),"A retained notice was attached to an unrelated license.");
            notice.ViewerEmpireIndex=2;
            Assert(!Read().Contains("Check current supplier receipts"),"An unbound notice entered the player's inbox.");
        });

        Run("Trade20 | compact and full prompt retain raw flags, affordability and receipt differences",()=>
        {
            var v=TradeFrame();var link=v.Diplomacy.MajorRelations.Single().ExternalTrade!;
            var o=link.Offers.Single();
            var manuals=new ManualRepository(Path.Combine(TestProjectRoot,"manuals"));
            o.IncreaseTradeFailures="None";
            foreach(int count in new[]{1,13})
            {
                while(link.Offers.Count<count)link.Offers.Add(new(){ResourceName="Luxury"+link.Offers.Count,
                    ResourceType="Resource"+link.Offers.Count,AvailableCount=2,AffordableCount=0,IncreaseTradeFailures="None"});
                var (prompt,_)=TurnPromptAssembler.Assemble(v,manuals,matchMaxTurns:600);
                Assert(prompt.Contains("BuyFlags=None, Affordable=-2") && prompt.Contains("CancelFlags=TradeLinkSuspended") &&
                    prompt.Contains("Received=0 [FROZEN]") && !prompt.Contains("[Buyable]"),
                    "An empty increase failure became buying power or the receipt lost its status.");
            }
        });

        Run("Trade | known partner, each direction, shared licenses and suspended status", () =>
        {
            var view = BuildBaseEra1View();
            view.Meta.EmpireIndex = 3;
            view.Meta.NumberOfMajorEmpires = 4;
            view.Meta.KnownFameStandings.Clear();
            view.Meta.KnownFameStandings.Add(new FameStandingDto { EmpireIndex = 0 });
            view.Economy.Resources.Clear();
            view.Economy.Resources.Add(new EmpireResourceStateDto { Name = "Luxury15", HasAppeared = true });
            view.Diplomacy.MajorRelations.Clear();
            var et = new TradePartnerStateDto { RoadStatus = "Suspended", TradeFailureFlags = "TradeLinkSuspended" };
            et.Offers.Add(new TradedResourceOfferDto { ResourceName = "Luxury15", ResourceType = "Resource15",
                PurchasedCount = 0, OtherPurchasedCount = 1, SharedCount = 2, MoneyCost = 95 });
            et.Offers.Add(new TradedResourceOfferDto { ResourceName = "Strategic08", ResourceType = "HiddenFuture" });
            view.Diplomacy.MajorRelations.Add(new MajorDiplomaticRelationDto { OtherEmpireIndex = 0, ExternalTrade = et });
            view.Diplomacy.MajorRelations.Add(new MajorDiplomaticRelationDto { OtherEmpireIndex = 1, ExternalTrade = et });
            string partner = EnginePanelInspector.InspectPanel(view, "trade", "0");
            Assert(partner.Contains("Bought=0 Sold=1 Shared=2") && partner.Contains("Road=Suspended") &&
                   !partner.Contains("HiddenFuture"), "A suspended export is a license, not a delivered import.");
            Assert(!EnginePanelInspector.InspectPanel(view, "trade", "1").Contains("Sold=1"),
                "Unknown partners have no bilateral rows.");
        });

        Run("Trade | own territory network, unrevealed resource and stale empire filtering", () =>
        {
            var view = BuildBaseEra1View();
            view.Meta.EmpireIndex = 2;
            view.Economy.Resources.Clear();
            view.Economy.Resources.Add(new EmpireResourceStateDto { Name = "Luxury15", HasAppeared = true });
            view.Map.ExploredTerritories.Clear();
            view.Map.ExploredTerritories.Add(new TerritoryCompleteState { TerritoryIndex = 0, OwnerEmpireIndex = 2 });
            view.Map.ExploredTerritories.Add(new TerritoryCompleteState { TerritoryIndex = 6, OwnerEmpireIndex = 1 });
            var network = new ViewerTradeNetworkDto { ViewerEmpireIndex = 2 };
            view.Diplomacy.TradeNetwork = network;
            var row = new TradeTerritoryDto { TerritoryIndex = 0, InternalRoadStatus = "Active",
                HasAccessLedger = true, Imports = 4, Exports = 2 };
            row.Resources.Add(new InternalResourceAccessDto { ResourceName = "Luxury15", Accesses = 2 });
            row.Resources.Add(new InternalResourceAccessDto { ResourceName = "FutureResource", Accesses = 1 });
            network.OwnTerritories.Add(row);
            network.OwnTerritories.Add(new TradeTerritoryDto { TerritoryIndex = 6, Imports = 999 });
            string Panel() => EnginePanelInspector.InspectPanel(view, "trade", "internal");
            string actual = Panel();
            Assert(actual.Contains("Terr#0") && actual.Contains("Luxury15 x2") && actual.Contains("Imports=4 | Exports=2") &&
                !actual.Contains("FutureResource") && !actual.Contains("999"), "Only own rows and appeared resources.");
            view.Meta.BridgeVersion="0.6.17";
            Assert(!Panel().Contains("Luxury15 x2"), "Undiscovered resource in internal network.");
            view.Economy.Resources[0].IsDiscovered=true;
            Assert(Panel().Contains("Luxury15 x2"), "Known internal resource was lost.");
            network.ViewerEmpireIndex = 3;
            Assert(!Panel().Contains("Terr#0"), "A foreign network was rendered.");
            view.Diplomacy.TradeNetwork = null!;
            Assert(!Panel().Contains("Imports=0"), "Legacy unknown is not zero.");
        });

        Run("Patronage | exact price and gain at the same currency and tier", () =>
        {
            var minor = new MinorFactionRelationDto { HighMoneyPatronageCost = 36, SameReligion = true, InInfluenceZone = false, EnactedTreatiesCount = 2 };
            Assert(!EnginePanelInspector.FormatMinorPatronagePanelDetail(minor).Contains("Money/High"),
                "Legacy snapshots must not fabricate a gain.");
            minor.InvestmentTiers.Add(new MinorInvestmentTierDto { Currency = "Money", Tier = "High",
                Cost = 36, PatronageGain = 7 });
            minor.InvestmentTiers.Add(new MinorInvestmentTierDto { Currency = "Influence", Tier = "Low",
                Cost = 6, PatronageGain = 1 });
            string result = EnginePanelInspector.FormatMinorPatronagePanelDetail(minor);
            Assert(result.Contains("SameReligion=True, InInfluenceZone=False, EnactedTreaties=2"),
                "Minor relationship modifiers and treaty count are needed beside the investment tiers.");
            Assert(result.Contains("Money/High 36 => 7") && result.Contains("Influence/Low 6 => 1"),
                "Money and Influence tiers should stay separated.");
        });
    }
}
