using System;
using System.Collections.Generic;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

// In-memory panels, selection checks and preflight only. No tool execution or transport.
public static class R279BuyoutClarityTests
{
    private const string Part="Example_Participation";
    private const string Kind="EmpireWideConstructionParticipation";

    public static int Run(bool patched)
    {
        int n=0;
        void Check(bool ok,string label)
        {
            if(!ok)throw new InvalidOperationException("R279.buyout."+label);
            ++n;
        }

        var city=new SettlementCompleteState{SettlementGuid=301,Status="City",Name="Twin",IsAbleToProduce=true,
            CityFlags="None",Population=16,MainTerritoryIndex=1,TileIndex=1,Column=1,Row=0,Yields=new(){Industry=100},
            CurrentProductionInvested=0m,ObservedConstructionQueueLength=null,ConstructionQueue=[]};
        var v=new EmpireCompleteHumanView{
            Meta=new(){BridgeVersion="0.6.20",IsAlive=true,EmpireGuid=70,EmpireIndex=0,NumberOfMajorEmpires=4,
                WorldWidth=10,WorldHeight=10,Turn=60,SandboxFrame=90,SeatObservationSequence=40,
                GameId="synthetic",LoadId="test",CapturedAtUtc=DateTimeOffset.UnixEpoch.AddSeconds(10)},
            Economy=new(){FixedPointScale=1000,MoneyStock=120,MoneyStockExact=120m,MoneyStockRaw=120000},
            Settlements=[city],
            Map=new(){HexTilesIncluded=true,TotalWorldTiles=100,VisibleTileCount=2,ExploredTileCount=2,
                ExploredTerritories=[new(){TerritoryIndex=1,OwnerEmpireIndex=0,SettlementGuid=301,Claimed=true,
                    IsOwnedByCity=true,SettlementCenterTileIndex=1,SettlementName="Twin",SettlementStatus="City"}],
                ExploredHexTiles=[new(){Column=1,Row=0,TileIndex=1,TerritoryIndex=1,VisibilityState="LiveVisible",
                    TerrainType="TerrainType_Prairie",MovementType="Ground"},
                    new(){Column=2,Row=0,TileIndex=2,TerritoryIndex=1,VisibilityState="LiveVisible",
                    TerrainType="TerrainType_Prairie",MovementType="Ground"}]}};
        string Ledger()=>EnginePanelInspector.InspectPanel(v,"cities","301:buyout");
        string Queue()=>EnginePanelInspector.InspectPanel(v,"cities","301:queue");
        string Receipt()=>EditableQueueToolHandler.FormatLiveCityQueueTimeline(city,v);
        string Stocks()=>ConstructionQueueTiming.ProductionStocks(city,v);
        const string Empty="- Empty queue.";
        const string Unknown="- Queue unavailable. Recheck the city queue before a queued buyout.";
        const string Old="Money 40 (balance after 80)";
        const string NoQuote="Money unconfirmed (no current city quote)";
        Check(Ledger().Contains(Empty)!=patched && Ledger().Contains(Unknown)==patched,"unknown-empty");
        Check(EnginePanelInspector.SettlementIndex(v).Contains("Queue unavailable") &&
            Queue().Contains("Construction Queue** unavailable") && Receipt().EndsWith("unavailable",StringComparison.Ordinal),
            "existing-unknown-displays");
        Check(Stocks().Contains("QueueHeadInvested=`0`") && !ConstructionQueueTiming.Empty(city,v),"zero-is-not-count");
        city.CurrentProductionInvested=null;
        Check(Ledger().Contains(Unknown)==patched && !Ledger().Contains("index=0"),"no-snapshot");
        city.ObservedConstructionQueueLength=1;
        Check(Ledger().Contains(Unknown)==patched,"rows-missing");
        city.ObservedConstructionQueueLength=0;
        Check(Ledger().Contains(Empty) && !Ledger().Contains(Unknown),"witnessed-empty");
        city.ObservedConstructionQueueLength=null;
        v.Meta.BridgeVersion="0.6.18";
        Check(Ledger().Contains(Empty),"archived-empty");
        v.Meta.BridgeVersion="0.6.20";

        var other=new AvailableConstructionDto{Category="Repeatable",IsAvailable=true,IsPositionable=false,
            DefinitionName="Example_Direct",LocalizedName="Direct",ProductionCostExact=500m,
            BuyoutMoneyExact=13m,MoneyInstantExact=0m,CanAffordMoneyBuyout=true,
            BuyoutInputs=new(){SettlementStatus="City",Captured=false,DefinitionAllowsBuyout=true,
                BuyoutWithMoney=true,MoneyOnly=false,InfluenceOnly=false},
            UiBuyoutPrices=new(){TotalBuyoutWithMoneyCost=13m,MoneyCost=0m},FailureFlags="None",FullFailureFlags="None"};
        city.AvailableConstructions.Add(other);
        string direct=Ledger();
        Check(direct.Contains("Money=13") && direct.Contains("Example_Direct") &&
            direct.Contains(Unknown)==patched,"independent-catalog");
        Check(!EnginePanelInspector.InspectPanel(v,"cities","777:buyout").Contains("Example_Direct"),"wrong-city");

        var ordinary=new QueuedConstructionDto{DefinitionName="Example_Ordinary",Category="SettlementImprovement",
            QueueIndex=0,ConstructionId=700,TargetTileIndex=-1,TargetColumn=-1,TargetRow=-1,FailureFlags="None",
            InvestedProductionExact=0,InvestedProduction=0,ProductionCostExact=100,ProductionCost=100,
            BuyoutMoneyExact=40m,BuyoutMoneyCost=40f};
        city.ConstructionQueue=[ordinary];
        city.ObservedConstructionQueueLength=1;
        city.CurrentProductionStock=0;
        city.CurrentProductionInvested=0m;
        var spec=TurnToolCatalog.AllSpecs["city_buyout"];
        static Dictionary<string,string> Request()=>new(){{"cityId","301"},{"index","0"},{"mode","money"}};
        var captured=EditableQueueToolHandler.DecisionQueues.Capture(v);
        var cmd=SimulationOrderToolHandler.TranslateToBridgeCommand("read",spec.Name,Request(),v).Cmd;
        Check(cmd?.Parameters["constructionId"]=="700" &&
            captured.CheckBuyout("read",spec,Request(),v)==null,"selection-alone");
        Check(SimulationOrderToolHandler.ValidateAgainstLiveState(cmd!,v)?.Contains("MoneyBuyoutUnavailable")==true,
            "preflight-no-quote");
        Check(BuyoutLedger.HasMoneyPrice(ordinary) && !BuyoutLedger.HasMoneyPrice(ordinary,v) &&
            BuyoutLedger.Price(ordinary,120m)=="40 (balance after 80)","legacy-helper-unchanged");
        Check(Ledger().Contains(Old)!=patched && Ledger().Contains(NoQuote)==patched &&
            Ledger().Contains("Money=13") && !Ledger().Contains(Unknown),"projection-only");
        Check(!Queue().Contains("MoneyBuyout=") && !Receipt().Contains("Buyout=`40"),"no-quote-elsewhere");
        city.ObservedConstructionQueueLength=null;
        Check(Ledger().Contains(NoQuote)==patched && !Ledger().Contains(Empty) &&
            captured.CheckBuyout("read",spec,Request(),v)?.ErrorCode=="BuyoutRowChanged","unknown-length");
        city.ObservedConstructionQueueLength=1;
        v.Meta.BridgeVersion="0.6.18";Check(Ledger().Contains(Old),"archived-price");
        v.Meta.BridgeVersion="0.6.19";Check(Ledger().Contains(NoQuote)==patched,"existing-version-boundary");
        v.Meta.BridgeVersion="0.6.20";
        ordinary.Presentation=new(){ConstructionQueueFrame=80,MoneyAllowed=true,MoneyAffordable=true,
            Started=true,InitialPopulationAffordable=true,FailureFlags="None",ProductionInvestedExact=0m};
        Check(Ledger().Contains(Old) && !Ledger().Contains(NoQuote),"current-quote");
        ordinary.Presentation.Frozen=true;
        Check(Ledger().Contains("Money 40 (paused)") && !Ledger().Contains(Old),"frozen");
        ordinary.Presentation.Frozen=false;ordinary.Presentation.MoneyAffordable=false;
        Check(Ledger().Contains("Money 40 (game reports unaffordable)") && !Ledger().Contains(Old),"button-false");
        ordinary.Presentation.MoneyAffordable=true;ordinary.Presentation.MoneyAllowed=false;
        Check(Ledger().Contains("Money unavailable") && !Ledger().Contains(NoQuote),"button-absent");
        ordinary.Presentation.MoneyAllowed=true;
        ordinary.BuyoutMoneyExact=0m;ordinary.BuyoutMoneyCost=0f;
        Check(Ledger().Contains("Money 0 (balance after 120)"),"actual-zero");
        ordinary.BuyoutMoneyExact=40m;ordinary.BuyoutMoneyCost=40f;
        city.AvailableConstructions.Clear();
        var p=new EmpireWideConstructionDto{EmpireIndex=0,DefinitionName="Example_Parent",
            ParticipationDefinitionName=Part,Status="InConstruction",IsAllocated=true,IsFrozen=false,
            VisibleSiteOnly=false,ParticipantsObserved=true,ParticipatingSettlementGuids=[301UL],TileIndex=2,
            CostExact=2400m,Cost=2400,InvestedExact=1527.2m,Invested=1527.2f,InvestedResource=1527.2f};
        v.WondersAndProjects.EmpireWideConstructions.Add(p);
        var shared=new QueuedConstructionDto{DefinitionName=Part,Category=Kind,ConstructionId=701,QueueIndex=1,
            TargetTileIndex=-1,TargetColumn=-1,TargetRow=-1,FailureFlags="None",
            ProductionCost=2400f,ProductionCostExact=2400m,InvestedProduction=1527.2f,InvestedProductionExact=1527.2m,
            Presentation=new(){ConstructionQueueFrame=80,ProductionInvestedExact=0m,ProductionCostExact=null,
                Frozen=false,FailureFlags="None",InitialPopulationAffordable=true}};
        city.ConstructionQueue.Add(shared);city.ObservedConstructionQueueLength=2;
        const string Total="shared project total 1527.2/2400 Ind";
        const string Local="local participation UI 0/? Ind";
        Check(Stocks().Contains("QueueHeadInvested=`0`") && Queue().Contains(Total) && Queue().Contains(Local),
            "zero-ordinary-head-pool-at-tail");
        Check(!Ledger().Contains("1527.2") && Ledger().Contains(Old) && Receipt().Contains(Total),"ledger-head-only");
        var selection=EditableQueueToolHandler.DecisionQueues.Capture(v);
        city.ConstructionQueue.RemoveAt(0);shared.QueueIndex=0;city.ObservedConstructionQueueLength=1;
        city.CurrentProductionInvested=1527.2m;
        shared.Presentation.PopulationAllowed=true;shared.Presentation.PopulationButtonVisible=true;
        shared.Presentation.PopulationAffordable=true;shared.BuyoutPopulationExact=7m;shared.BuyoutPopulationCost=7f;
        v.Meta.SandboxFrame++;v.Meta.SeatObservationSequence++;v.Meta.CapturedAtUtc=v.Meta.CapturedAtUtc.AddSeconds(1);
        Check(selection.CheckBuyout("changed",spec,Request(),v) is {ErrorCode:"BuyoutRowChanged",Succeeded:false} refused &&
            refused.AuditedActions.Count==0 && refused.Feedback.Contains("301:queue"),"do-not-retarget");
        Check(Stocks().Contains("QueueHeadInvested=`1527.2` (current shared project total)"),"bound-head");
        foreach(string text in new[]{Queue(),Ledger(),Receipt(),LiveMapDatabase.ExecuteMapCity(v,"301",Part,true)})
            Check(text.Contains(Total) && text.Contains(Local),"separate-scopes");
        Check(Ledger().Contains("Money unavailable") && Ledger().Contains("Pop 7 (remaining 9)") &&
            !Ledger().Contains(Old),"separate-population-quote");
        var current=SimulationOrderToolHandler.TranslateToBridgeCommand("read",spec.Name,Request(),v).Cmd;
        Check(current?.Parameters["constructionId"]=="701" &&
            SimulationOrderToolHandler.ValidateAgainstLiveState(current!,v)?.Contains("MoneyBuyoutNotAvailableForSharedProject")==true,
            "shared-money-still-rejected");
        void Unbound(string label)=>Check(Stocks().Contains("QueueHeadInvested=`Unknown`") &&
            Ledger().Contains("Shared project link unverified") && !Ledger().Contains(Local),label);
        city.CurrentProductionInvested=0m;Unbound("contradictory-head");city.CurrentProductionInvested=1527.2m;
        shared.ConstructionId=0;Unbound("missing-id");shared.ConstructionId=701;
        p.EmpireIndex=1;Unbound("foreign-parent");p.EmpireIndex=0;
        v.WondersAndProjects.EmpireWideConstructions.Add(p);Unbound("ambiguous-parent");
        v.WondersAndProjects.EmpireWideConstructions.Clear();Unbound("missing-parent");
        v.WondersAndProjects.EmpireWideConstructions.Add(p);
        city.ConstructionQueue.Clear();city.ObservedConstructionQueueLength=null;
        city.CurrentProductionStock=null;city.CurrentProductionInvested=0m;
        Check(Stocks().Contains("QueueHeadInvested=`0`") && Ledger().Contains(Unknown)==patched &&
            !Ledger().Contains("1527.2") && !Ledger().Contains("index=0"),"no-parent-backfill");
        Check(shared.Presentation.ProductionInvestedExact==0m && shared.InvestedProductionExact==1527.2m &&
            city.CurrentProductionInvested==0m && p.InvestedExact==1527.2m && ordinary.BuyoutMoneyExact==40m,"read-only");
        return n;
    }
}
