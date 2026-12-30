using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunFirstTradeTests(Action<string,Action> run)
    {
        EmpireCompleteHumanView View(bool later)
        {
            var v=FieldView(2);var m=v.Meta;m.GameId="g";m.LoadId="l";m.Turn=10;m.EmpireIndex=2;m.NumberOfMajorEmpires=4;
            m.BridgeVersion=ArenaRelease.Current;m.SandboxFrame=later?361:358;m.SeatObservationSequence=later?85:84;
            v.UnavailableSections.Clear();
            v.Diplomacy.TradeNetwork=new(){ViewerEmpireIndex=2,ActiveTradeRoutes=[]};
            if(later)v.Diplomacy.TradeNetwork.ActiveTradeRoutes.Add(new(){
                OriginEmpireIndex=3,DestinationEmpireIndex=2,ResourceType="Resource16",ResourceName="Luxury16",
                TradeRoadStatus="Active",SetupCostExact=10,IsShortSupplied=false,IsSharedResource=false,IsLeeched=false,
                IsPathIntercepted=false,TradedAccessCount=1,DeliveredAccessCount=1});
            return v;
        }
        TradedResourceOfferDto Offer(bool later)=>new(){ResourceType="Resource16",ResourceName="Luxury16",
            PurchasedCount=later?1:0,SharedCount=0,IsSharedExchange=false,AvailableCount=1,MoneyCost=10,MoneyCostExact=10,
            NativeDeliveredAccessCount=later?1:0,ExchangeRoadStatus=later?"Active":"None",IncreaseTradeFailures="None",
            ValidAccesses=later?[new(){Value=1,ShortSupply=0,LeechedResources=0}]:[],FrozenAccesses=[]};
        run("SR37 first import distinguishes native zero delivery from an unpriced missing license",()=>{
            var a=View(false);var b=View(true);var old=Offer(false);var after=Offer(true);
            Assert(old.Received()==null && after.Received()==1 &&
                FirstTradeDelivery.VerifiedQuote(a,b,3,old,after)==10,"first import evidence");
            var row=b.Diplomacy.TradeNetwork.ActiveTradeRoutes[0];
            b.Diplomacy.TradeNetwork.ActiveTradeRoutes.Add(new(){OriginEmpireIndex=3,DestinationEmpireIndex=2,
                ResourceType="Resource27",ResourceName="Luxury27",TradeRoadStatus="Active"});
            Assert(FirstTradeDelivery.VerifiedQuote(a,b,3,old,after)==10,"distinct partner goods");
            old.ExchangeRoadStatus="Active";
            Assert(FirstTradeDelivery.VerifiedQuote(a,b,3,old,after)==null,"unexplained active link");
            a.Diplomacy.TradeNetwork.ActiveTradeRoutes.Add(b.Diplomacy.TradeNetwork.ActiveTradeRoutes[1]);
            Assert(FirstTradeDelivery.VerifiedQuote(a,b,3,old,after)==10,"known active link, new resource");
            old.ExchangeRoadStatus="None";
            Assert(FirstTradeDelivery.VerifiedQuote(a,b,3,old,after)==null,"active link conflicts with None");
            old.ExchangeRoadStatus="Active";
            a.Diplomacy.TradeNetwork.ActiveTradeRoutes.Add(row);
            Assert(FirstTradeDelivery.VerifiedQuote(a,b,3,old,after)==null,"previous route already present");
        });
        run("SR37 a first inbound license can use an active road carrying only reciprocal exports",()=>{
            TradeRouteDetailDto Export(string code)=>new(){
                OriginEmpireIndex=2,DestinationEmpireIndex=3,ResourceName="Luxury"+code,ResourceType="Resource"+code,
                TradedAccessCount=1,DeliveredAccessCount=1m,TradeRoadStatus="Active",IsSharedResource=false,
                IsPathIntercepted=false,IsShortSupplied=false,IsLeeched=false};
            for(int i=0;i<29;i++){
                var a=View(false);var b=View(true);var old=Offer(false);var fresh=Offer(true);
                a.Meta.IsAlive=b.Meta.IsAlive=true;a.Meta.WorldSeed=b.Meta.WorldSeed=null;
                a.Meta.CapturedAtUtc=DateTimeOffset.UnixEpoch;b.Meta.CapturedAtUtc=a.Meta.CapturedAtUtc.AddSeconds(1);
                var prior=a.Diplomacy.TradeNetwork.ActiveTradeRoutes;var current=b.Diplomacy.TradeNetwork.ActiveTradeRoutes;
                old.ExchangeRoadStatus="Active";prior.Add(Export("27"));prior.Add(Export("18"));
                current.Add(Export("18"));current.Add(Export("27"));
                var x=prior[0];var y=current[2];
                switch(i){
                    case 1:prior.RemoveAt(1);current.RemoveAt(1);break;
                    case 2:old.ExchangeRoadStatus="None";break;
                    case 3:b.Meta.CapturedAtUtc=a.Meta.CapturedAtUtc;break;
                    case 4:b.Meta.IsAlive=false;break;
                    case 5:a.Meta.WorldSeed=1;break;
                    case 6:b.Meta.NumberOfMajorEmpires=6;break;
                    case 7:x.OriginEmpireIndex=0;break;
                    case 8:y.DestinationEmpireIndex=0;break;
                    case 9:x.OriginEmpireIndex=-1;break;
                    case 10:x.TradeRoadStatus="Suspended";break;
                    case 11:y.TradeRoadStatus="None";break;
                    case 12:x.TradedAccessCount=0;break;
                    case 13:y.DeliveredAccessCount=null;break;
                    case 14:y.DeliveredAccessCount=2;y.TradedAccessCount=2;break;
                    case 15:prior.Add(Export("27"));current.Add(Export("27"));break;
                    case 16:y.ResourceType="Resource99";break;
                    case 17:current.Remove(y);break;
                    case 18:x.IsLeeched=true;break;
                    case 19:y.IsPathIntercepted=true;break;
                    case 20:x.IsSharedResource=true;break;
                    case 21:y.IsShortSupplied=true;break;
                    case 22:x.ResourceName=y.ResourceName="Luxury16";break;
                    case 23:old.NativeDeliveredAccessCount=null;break;
                    case 24:old.ValidAccesses=null!;break;
                    case 25:fresh.NativeDeliveredAccessCount=null;break;
                    case 26:current[0].SetupCostExact=11;break;
                    case 27:current[0].DeliveredAccessCount=0;break;
                    case 28:prior.Add(new(){OriginEmpireIndex=3,DestinationEmpireIndex=2,TradeRoadStatus="None"});break;
                }
                Assert(FirstTradeDelivery.VerifiedQuote(a,b,3,old,fresh)==(i<=1?(decimal?)10:null),"reciprocal license "+i);
            }
        });
        run("SR37 first import withholds zero for shared, incomplete, suspended or contradictory rows",()=>{
            for(int n=0;n<24;n++){
                var a=View(false);var b=View(true);var old=Offer(false);var after=Offer(true);
                var path=b.Diplomacy.TradeNetwork.ActiveTradeRoutes[0];
                switch(n){
                    case 0:old.SharedCount=1;break;
                    case 1:old.IsSharedExchange=null;break;
                    case 2:old.NativeDeliveredAccessCount=null;break;
                    case 3:old.ValidAccesses=null!;break;
                    case 4:old.FrozenAccesses=null!;break;
                    case 5:old.ValidAccesses.Add(new(){Value=1});break;
                    case 6:old.ReceivedCount=0;break;
                    case 7:old.ExchangeRoadStatus="Suspended";break;
                    case 8:after.NativeDeliveredAccessCount=0;break;
                    case 9:path.OriginEmpireIndex=1;break;
                    case 10:path.DestinationEmpireIndex=3;break;
                    case 11:path.ResourceType="Resource27";break;
                    case 12:path.IsSharedResource=true;break;
                    case 13:path.IsShortSupplied=true;break;
                    case 14:path.SetupCostExact=11;break;
                    case 15:path.IsPathIntercepted=true;break;
                    case 16:path.IsLeeched=true;break;
                    case 17:path.DeliveredAccessCount=null;break;
                    case 18:b.Diplomacy.TradeNetwork.ActiveTradeRoutes.Add(path);break;
                    case 19:b.Meta.LoadId="other";break;
                    case 20:b.Meta.SeatObservationSequence=a.Meta.SeatObservationSequence;break;
                    case 21:a.Diplomacy.TradeNetwork.ViewerEmpireIndex=0;break;
                    case 22:old.MoneyCost=12;break;
                    case 23:after.ValidAccesses[0].ShortSupply=1;break;
                }
                Assert(FirstTradeDelivery.VerifiedQuote(a,b,3,old,after)==null,"unsupported import "+n);
            }
        });
    }
}
