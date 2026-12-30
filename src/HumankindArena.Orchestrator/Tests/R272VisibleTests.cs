#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;

// Validate the current player readouts and legacy compatibility.
internal static class R272VisibleTests
{
    private const string Extra=" (0 setup, max +2)";
    private const string AnyExtra=" (0 setup, max +";

    private static EmpireCompleteHumanView Sample(int seller=2)
    {
        var offer=new TradedResourceOfferDto {
            ResourceType="Resource12",ResourceName="Luxury12",LocalizedName="Resource A",IsStrategic=false,
            MoneyCostExact=0m,MoneyCost=0f,AvailableCount=3,PurchasedCount=1,AffordableCount=0,
            SharedCount=0,OtherPurchasedCount=0,IncreaseTradeFailures="None",DecreaseTradeFailures="None",
            IsSharedExchange=false,ExchangeRoadStatus="Active",NativeDeliveredAccessCount=1m,
            ValidAccesses=[new(){Value=1}],FrozenAccesses=[]
        };
        var vendor=new TradePartnerStateDto {
            TradeFailureFlags="None",RoadStatus="Active",IsLuxuryTradeAllowed=true,IsStrategicTradeAllowed=false,
            LuxuryCatalogVisible=true,StrategicCatalogVisible=true,CurrentUpkeep=6.5f,CurrentUpkeepExact=6.5m,
            HasSharedResourcesDescriptor=false,Offers=[offer]
        };
        var view=new EmpireCompleteHumanView {
            Meta=new() {
                BridgeVersion="0.6.20",GameId="synthetic",LoadId="fixture",EmpireIndex=0,EmpireGuid=1900,
                SandboxFrame=401,SeatObservationSequence=40,CapturedAtUtc=DateTimeOffset.UnixEpoch.AddSeconds(200),
                Turn=40,WorldWidth=76,WorldHeight=43,WorldWrap=true,NumberOfMajorEmpires=4,
                IsAlive=true,FameLeaderboardEnabled=true,EmpireName="Buyer",
                KnownFameStandings=[
                    new(){EmpireIndex=0,IsSelf=true,EmpireName="Buyer",IsAlive=true,EraIndex=1},
                    new(){EmpireIndex=2,IsSelf=false,EmpireName="Seller",IsAlive=true,EraIndex=1}]
            },
            Economy=new() {
                FixedPointScale=1000,MoneyStock=0,MoneyStockExact=0m,MoneyStockRaw=0,
                MoneyNet=13.5f,MoneyNetExact=13.5m,
                InfluenceStock=100f,InfluenceStockExact=100m,InfluenceStockRaw=100000,
                TradeUpkeep=6.5f,TradeUpkeepExact=6.5m,
                Resources=[new(){
                    Name="Luxury12",MapResourceName="Resource12",LocalizedName="Resource A",
                    IsDiscovered=true,IsStrategic=false,HasAppeared=true,HaveGodAccess=false,
                    TotalAccessCount=1f,TotalAccessCountExact=1m,Receipt=new(){Foreign=1}}]
            },
            EraAndCulture=new(){CurrentEraIndex=1,CurrentFactionName="Fixture",CurrentFactionLocalizedName="Test"},
            Diplomacy=new() {
                GrievanceViewerEmpireIndex=0,
                MajorRelations=[new(){
                    OtherEmpireIndex=2,OtherEmpireName="Seller",OtherIsAlive=true,IsFullyKnown=true,
                    DiplomaticState="Peace",ExternalTrade=vendor}],
                KnownMinorFactions=[],TradeNetwork=new(){ViewerEmpireIndex=0,ActiveTradeRoutes=[]}
            },
            UnavailableSections=[]
        };
        if (seller==4)
        {
            view.Diplomacy.MajorRelations.Single().ExternalTrade=new TradePartnerStateDto {
                RoadStatus="Active",TradeFailureFlags="None",IsLuxuryTradeAllowed=true,IsStrategicTradeAllowed=true,
                LuxuryCatalogVisible=true,StrategicCatalogVisible=true,CurrentUpkeep=10f,CurrentUpkeepExact=10m,
                Offers=[]};
            view.Diplomacy.KnownMinorFactions.Add(new MinorFactionRelationDto {
                MinorEmpireIndex=4,Name="Minor",Status="Zenith",EraIndex=1,
                CurrentPermission="AllowInvestment, TradeResources",ExternalTrade=vendor});
            view.Diplomacy.TradeNetwork!.ActiveTradeRoutes.Add(new TradeRouteDetailDto {
                OriginEmpireIndex=4,DestinationEmpireIndex=0,DepositOwnerIndex=4,ResourceType="Resource12",
                ResourceName="Luxury12",TradedAccessCount=1,DeliveredAccessCount=1m,LinkUpkeepExact=6.5m,
                PartnerLinkUpkeepExact=6.5m,TradeRoadStatus="Active"});
            view.Economy.TradeUpkeep=16.5f;
            view.Economy.TradeUpkeepExact=16.5m;
        }
        return view;
    }

    private static string Panel(EmpireCompleteHumanView v,string label,string selector) =>
        EnginePanelInspector.InspectPanel(v,label,selector);

    // Invoke the production compact formatter in memory without a manual directory.
    private static string Compact(EmpireCompleteHumanView v,TradePartnerStateDto link,bool trade)
    {
        var method=typeof(TurnPromptAssembler).GetMethod("BuildCompactTradeOffersSummary",
            BindingFlags.Static|BindingFlags.NonPublic) ?? throw new InvalidOperationException("Compact method");
        object[] args=trade?new object[]{v,2,link,false,6,4}:new object[]{link,false,6,4};
        return (string)method.Invoke(null,args)!;
    }

    // Translation and validation only. The synthetic order is never submitted.
    private static bool Can(EmpireCompleteHumanView v,int seller,int? requested,int expected)
    {
        var args=new Dictionary<string,string>{{"empireId",seller.ToString(CultureInfo.InvariantCulture)},
            {"resource","Resource12"},{"op","buy"}};
        if(requested is int count)args.Add("count",count.ToString(CultureInfo.InvariantCulture));
        else args.Add("buyAllAffordable","true");
        var result=SimulationOrderToolHandler.TranslateToBridgeCommand("fixture","trade_buy",args,v);
        return result.Cmd is {} cmd && cmd.ActionType=="trade_resource" &&
            cmd.Parameters["count"]==expected.ToString(CultureInfo.InvariantCulture) &&
            cmd.Parameters["resourceType"]=="Resource12" &&
            cmd.Parameters["otherEmpireIndex"]==seller.ToString(CultureInfo.InvariantCulture) &&
            SimulationOrderToolHandler.ValidateAgainstLiveState(cmd,v)==null;
    }

    public static int Run(bool trade=true,bool bonus=true)
    {
        int count=0;
        void Check(bool ok,int id)
        {
            count++;
            if(!ok)throw new InvalidOperationException("R272VisibleTests "+id.ToString(CultureInfo.InvariantCulture));
        }
        foreach(int peer in new[]{2,4})
        {
            var v=Sample(peer);
            PlayerViewBoundary.Check(v,0,"synthetic",40);
            var link=peer==2?v.Diplomacy.MajorRelations.Single().ExternalTrade!:v.Diplomacy.KnownMinorFactions.Single().ExternalTrade!;
            var offer=link.Offers.Single();
            Check(TradeSelection.EffectiveAffordableCount(offer)==2 && offer.AffordableCount==0,1);
            Check(Can(v,peer,2,2)&&Can(v,peer,3,3)&&Can(v,peer,null,3),2);
            Check(!Can(v,peer,4,4)&&!Can(v,peer,1,1),3);
            string market=Panel(v,"trade",peer.ToString(CultureInfo.InvariantCulture));
            string partner=peer==2?Panel(v,"diplomacy","2"):Panel(v,"minors","");
            string detail=Panel(v,"economy","resource:Luxury12");
            Check(market.Contains("Affordable=0")&&market.Contains("Bought=1")&&market.Contains("Avail=3"),4);
            Check(detail.Contains("Native AffordableCount=`0`"),5);
            Check(market.Contains(Extra)==trade && partner.Contains(Extra)==trade && detail.Contains(Extra)==trade,6);
            Check(!Panel(v,"trade","1").Contains(Extra),7);
            Check(offer.AffordableCount==0 && offer.Received()==1 && link.CurrentUpkeepExact==6.5m,8);
            if(peer==2)
            {
                string fold=Compact(v,link,trade);
                Check(fold.Contains("Affordable=0") && fold.Contains(Extra)==trade,9);
                Check(fold.Split(AnyExtra).Length==(trade?2:1),10);
                Check(partner.Contains("Affordable=`0`"),11);
                // The compact label must fit without changing the number of rows.
                string control=fold.Replace(Extra,"",StringComparison.Ordinal);
                Check(fold.Length-control.Length==(trade?Extra.Length:0),12);
            }
        }

        // Terminology and seller checks. Invalid views below exercise only the display guard.
        if(trade)
        {
            var show=typeof(EnginePanelInspector).GetMethod("ZeroSetupNote",BindingFlags.Static|BindingFlags.NonPublic)
                ?? throw new InvalidOperationException("Missing note");
            string Note(EmpireCompleteHumanView v,TradePartnerStateDto link,TradedResourceOfferDto row,int peer=2) =>
                (string)show.Invoke(null,new object[]{v,peer,link,row})!;
            void No(int id,Action<EmpireCompleteHumanView,TradePartnerStateDto,TradedResourceOfferDto> edit)
            {
                var v=Sample();var l=v.Diplomacy.MajorRelations.Single().ExternalTrade!;var o=l.Offers.Single();
                edit(v,l,o);Check(Note(v,l,o)=="",id);
            }
            No(20,(v,l,o)=>o.MoneyCostExact=null);
            No(21,(v,l,o)=>o.MoneyCost=null);
            No(22,(v,l,o)=>o.MoneyCostExact=.001m);
            No(23,(v,l,o)=>o.MoneyCost=1f);
            No(24,(v,l,o)=>o.AffordableCount=-1);
            No(25,(v,l,o)=>o.AffordableCount=1);
            No(26,(v,l,o)=>o.AvailableCount=1);
            No(27,(v,l,o)=>o.PurchasedCount=-1);
            No(28,(v,l,o)=>o.IncreaseTradeFailures="NoPath");
            No(29,(v,l,o)=>l.TradeFailureFlags="ForbidNewTrade");
            No(30,(v,l,o)=>l.IsLuxuryTradeAllowed=false);
            No(31,(v,l,o)=>o.SharedCount=1);
            No(32,(v,l,o)=>o.IsSharedExchange=true);
            No(33,(v,l,o)=>l.HasSharedResourcesDescriptor=true);
            No(34,(v,l,o)=>l.RoadStatus="Suspended");
            No(35,(v,l,o)=>o.ExchangeRoadStatus="Destroyed");
            No(36,(v,l,o)=>o.FrozenAccesses=[new(){Value=1}]);
            No(37,(v,l,o)=>v.Meta.KnownFameStandings.RemoveAt(1));
            No(38,(v,l,o)=>v.Meta.IsAlive=false);
            No(39,(v,l,o)=>v.UnavailableSections.Add("Domain10.Diplomacy"));
            No(40,(v,l,o)=>v.Meta.BridgeVersion="0.6.19");
            No(41,(v,l,o)=>v.Diplomacy.MajorRelations.Single().OtherIsAlive=false);
            No(42,(v,l,o)=>v.Diplomacy.MajorRelations.Add(v.Diplomacy.MajorRelations.Single()));
            No(43,(v,l,o)=>v.Economy.Resources[0].IsDiscovered=false);
            No(44,(v,l,o)=>v.Economy.Resources[0].HaveGodAccess=true);
            No(45,(v,l,o)=>v.Economy.Resources[0].HasAppeared=false);
            No(46,(v,l,o)=>v.Economy.Resources[0].IsStrategic=true);
            No(47,(v,l,o)=>v.Economy.Resources[0].MapResourceName="Resource13");
            No(48,(v,l,o)=>v.Economy.Resources.Add(v.Economy.Resources[0]));
            No(49,(v,l,o)=>l.Offers.Add(o));
            No(50,(v,l,o)=>l.Offers.Add(new(){ResourceType="resource12",ResourceName="Other"}));
            No(51,(v,l,o)=>l.Offers.Add(new(){ResourceType="Resource13",ResourceName="luxury12"}));
            No(52,(v,l,o)=>o.AvailableCount=int.MaxValue);
            var current=Sample();var primary=current.Diplomacy.MajorRelations.Single().ExternalTrade!;
            var row=primary.Offers.Single();var alt=Sample().Diplomacy.MajorRelations.Single().ExternalTrade!;
            Check(Note(current,primary,row)==Extra && Note(current,alt,alt.Offers.Single())=="",53);
            Check(Note(current,primary,alt.Offers.Single())=="" && Note(current,primary,row,0)=="",54);
            row.AvailableCount=int.MaxValue-1;
            Check(Note(current,primary,row)==" (0 setup, max +2147483645)" && Note(current,primary,row).Length==27,55);
            row.AvailableCount=3;row.PurchasedCount=0;
            row.NativeDeliveredAccessCount=0m;row.ValidAccesses=[];
            Check(Note(current,primary,row)==" (0 setup, max +3)",56);
        }

        var test=Sample();var old=test.Diplomacy.MajorRelations.Single().ExternalTrade!.Offers.Single();
        old.MoneyCostExact=7.5m;old.MoneyCost=7.5f;
        Check(!Can(test,2,2,2)&&!Can(test,2,null,3),57);
        Check(!Panel(test,"trade","2").Contains(AnyExtra) && !Compact(test,test.Diplomacy.MajorRelations.Single().ExternalTrade!,trade).Contains(AnyExtra),58);
        old.MoneyCostExact=0;old.MoneyCost=0;old.IncreaseTradeFailures="NoPath";
        Check(!Can(test,2,2,2)&&!Can(test,2,null,3),59);

        // Eight visible, nonempty resources force the compact economy renderer.
        var wrap=Sample();
        for(int i=1;i<=7;i++)
            wrap.Economy.Resources.Add(new(){Name="Luxury0"+i,MapResourceName="Resource0"+i,HasAppeared=true,
                IsDiscovered=true,HaveGodAccess=false,TotalAccessCount=2,TotalAccessCountExact=2,
                Receipt=new(){Cities=2,UnlockedBonusAccess=0m,GameDifficultyAccess=0m}});
        var resource=wrap.Economy.Resources[1];
        resource.Receipt=new(){Spy=2};
        PlayerViewBoundary.Check(wrap,0,"synthetic",40);
        string Receipt(bool omit=true) => EnginePanelInspector.ResourceReceiptText(wrap,resource,false,omit);
        string receipt=Receipt();
        Check(Panel(wrap,"economy","").Contains(receipt) && receipt.Contains("Spy=`2`"),60);
        Check(receipt.Contains("Received(0,")!=bonus && receipt.Contains("Bonuses unknown")==bonus,61);
        Check(Receipt(false).Contains("Bonuses unknown")==bonus,62);
        Check(EnginePanelInspector.ResourceReceiptText(wrap,resource,true)==", ReceivedForeign=`0`",63);
        resource.Receipt=new(){UnlockedBonusAccess=2,GameDifficultyAccess=0};
        Check(Receipt().Contains("UnlockedBonus=`2`") && !Receipt().Contains("unknown") && !Receipt().Contains("Unattributed"),64);
        Check(Receipt().Contains("Received(0,")!=bonus,65);
        resource.Receipt=new(){UnlockedBonusAccess=2};
        Check(Receipt().Contains("GameDifficulty unknown")==bonus,66);
        resource.Receipt=new(){GameDifficultyAccess=2};
        Check(Receipt().Contains("UnlockedBonus unknown")==bonus,67);
        resource.Receipt=new(){Leech=2,UnlockedBonusAccess=0,GameDifficultyAccess=0};
        Check(Receipt().Contains("Leech=`2`") && Receipt().Contains("Received(0,")!=bonus,68);
        resource.Receipt=new(){UnlockedBonusAccess=0,GameDifficultyAccess=0};
        Check(Receipt().Contains("Unattributed=`2`") && Receipt().Contains("Received(0,")!=bonus,69);
        resource.TotalAccessCount=0;resource.TotalAccessCountExact=0;
        Check(Receipt()==" | Received(0)",70);
        resource.Receipt=new();
        Check(Receipt()==(bonus?" | Received(Bonuses unknown)":" | Received(0)"),71);
        resource.Receipt=new(){GameDifficultyAccess=-1};
        Check(Receipt().Contains("unavailable"),72);
        resource.Receipt=null;
        Check(Receipt().Contains("unavailable"),73);
        resource.Receipt=new(){Cities=2,UnlockedBonusAccess=0,GameDifficultyAccess=0};
        resource.TotalAccessCount=2;resource.TotalAccessCountExact=2;
        Check(Receipt()==" | Received(Cities=`2`)",74);
        resource.HaveGodAccess=true;
        Check(Receipt().Contains("unavailable"),75);
        resource.HaveGodAccess=false;resource.IsDiscovered=false;
        Check(Receipt().Contains("unavailable"),76);
        resource.IsDiscovered=true;
        wrap.Meta.BridgeVersion="0.6.19";
        resource.Receipt=new(){Spy=2};
        Check(Receipt()==" | Received(0, Spy=`2`)",77);
        return count;
    }
}
