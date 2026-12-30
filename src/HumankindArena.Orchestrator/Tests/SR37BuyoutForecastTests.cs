using HumankindArena.Contracts;
using HumankindArena.CliHost;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunBuyoutForecastTests(Action<string,Action> run)
    {
        EmpireCompleteHumanView Frame(int f,int cash,int price=14,ulong id=42)
        {
            var v=FieldView(0);var m=v.Meta;m.GameId="g";m.LoadId="l";m.EmpireIndex=0;m.Turn=9;
            m.BridgeVersion=ArenaRelease.Current;m.WorldSeed=null;m.SandboxFrame=f;m.SeatObservationSequence=f+2;
            m.CapturedAtUtc=DateTimeOffset.UnixEpoch.AddSeconds(f);
            v.UnavailableSections.Clear();
            var e=v.Economy;e.FixedPointScale=1000;e.MoneyStockRaw=cash*1000;e.MoneyStockExact=cash;e.MoneyStock=cash;
            v.Settlements=[new(){SettlementGuid=746,TileIndex=2501,Status="City",IsAbleToProduce=true,
                ObservedConstructionQueueLength=1,ConstructionQueue=[new(){ConstructionId=id,QueueIndex=0,
                    DefinitionName="Extension_Base_Luxury",TargetColumn=71,TargetRow=33,TargetTileIndex=2579,
                    BuyoutMoneyCost=price,BuyoutMoneyExact=price,FailureFlags="None",
                    Presentation=new(){MoneyAllowed=true,MoneyAffordable=cash>=price,Frozen=false,FailureFlags="None"}}]}];
            return v;
        }
        run("SR37 queue price separates head affordability from later price references",()=>{
            var v=Frame(351,29,46,69);var city=v.Settlements[0];
            var r=city.ConstructionQueue;
            r.Add(new(){DefinitionName="Extension_Base_Strategic01",ConstructionId=72,QueueIndex=1,
                BuyoutMoneyExact=53,BuyoutMoneyCost=53,FailureFlags="None",
                Presentation=new(){MoneyAllowed=true,MoneyAffordable=false,Frozen=false,FailureFlags="None"}});
            city.ObservedConstructionQueueLength=r.Count;
            string Price(int index)=>BuyoutAsOf.QueueAvailability(v,city,r[index]);
            Assert(Price(0)==" [F351 constructionId=69, stock 29 Money, short 17 Money]" &&
                Price(1).Contains("quote only. Buyout requires index 0") && !Price(1).Contains("short"),"price/permission conflation");
            string board=EditableQueueToolHandler.FormatLiveCityQueueTimeline(city,v);
            Assert(board.Contains(Price(0)) && board.Contains(Price(1)),"queue omitted quote validity");
            v.Economy.MoneyStock=75;v.Economy.MoneyStockExact=75;v.Economy.MoneyStockRaw=75000;
            Assert(Price(0)=="" && Price(1).Contains("quote only"),"stale UI affordability");
            r[0].Presentation!.MoneyAffordable=true;r[1].Presentation!.MoneyAffordable=true;
            Assert(Price(0).Contains("29 Money left if paid now") && !Price(1).Contains("paid now"),"later row cannot be bought");
            r[1].ConstructionId=69;
            Assert(Price(0)=="" && Price(1)=="","duplicate identity");
            r[1].ConstructionId=72;r[0].Presentation!.Frozen=true;
            Assert(Price(0)=="","frozen head");
            r[0].Presentation!.Frozen=false;v.Economy.MoneyStockRaw=null;
            Assert(Price(0)=="","missing funds");
            city.ObservedConstructionQueueLength=7;
            Assert(Price(1)=="","unknown queue order");
        });
        run("SR37 buyout forecast updates a changing balance once per frame and distinguishes successive heads",()=>{
            var old=Frame(60,44);var now=Frame(63,34);var watch=new BuyoutForecast();
            var own=old.Settlements[0];var head=own.ConstructionQueue[0];
            Assert(BuyoutAsOf.Stamp(old,own,head)==" [quote F60, constructionId=42, funds not reserved]","quote frame");
            Assert(BuyoutAsOf.Stamp(now,own,head)=="","foreign references");
            watch.Seed(old,0,9);old.Economy.MoneyStockExact=34;
            List<string> log=[];
            watch.Observe(now,0,9,log);watch.Observe(now,0,9,log);
            watch.Observe(Frame(60,44),0,9,log);watch.Observe(Frame(66,34),0,9,log);
            watch.Observe(Frame(69,20,88,43),0,9,log);
            Assert(log.SequenceEqual(["- Buyout estimates F63, each from 34 Money | cityId=746 constructionId=42 cost 14, 20 left",
                "- Buyout estimates F69, each from 20 Money | cityId=746 constructionId=43 cost 88, short 68"]),"stale balance or duplicate");
            var cents=Frame(66,34);var q=cents.Settlements[0].ConstructionQueue[0];
            q.BuyoutMoneyExact=13.999m;q.BuyoutMoneyCost=13.999f;
            Assert(BuyoutAsOf.Changed(cents,34).Contains("13.999, 20.001 left"),"lost fraction");
        });
        run("SR37 stale or empty timestamps cannot create an affordability event or suppress a valid one",()=>{
            for(int i=0;i<6;i++){
                var a=Frame(60,44);var b=Frame(63,34);var p=new BuyoutForecast();List<string> log=[];
                switch(i){
                    case 0:b.Meta.CapturedAtUtc=default;break;
                    case 1:b.Meta.CapturedAtUtc=a.Meta.CapturedAtUtc;break;
                    case 2:b.Meta.CapturedAtUtc=a.Meta.CapturedAtUtc.AddTicks(-1);break;
                    case 3:b.Meta.SeatObservationSequence=null;break;
                    case 4:b.Meta.SeatObservationSequence=0;break;
                    case 5:b.Meta.CapturedAtUtc=a.Meta.CapturedAtUtc.ToOffset(TimeSpan.FromHours(8));break;
                }
                p.Seed(a,0,9);p.Observe(b,0,9,log);
                Assert(log.Count==0,"misdated funds "+i);
                p.Observe(Frame(63,34),0,9,log);
                Assert(log.Count==1 && log[0].Contains("each from 34 Money"),"stale frame displaced the current reading "+i);
            }
            var bad=Frame(60,44);bad.Meta.CapturedAtUtc=default;
            var forecast=new BuyoutForecast();List<string> lines=[];
            forecast.Seed(bad,0,9);forecast.Observe(Frame(63,34),0,9,lines);
            Assert(lines.Count==0,"missing origin");
        });
        run("SR37 buyout forecast withholds mismatched scope, incomplete funds and blocked queues",()=>{
            for(int i=0;i<23;i++){
                var source=Frame(60,44);var v=Frame(63,34);var city=v.Settlements[0];var q=city.ConstructionQueue[0];
                switch(i){
                    case 0: v.Meta.EmpireIndex=2;break;
                    case 1: v.Meta.Turn=10;break;
                    case 2: v.Meta.GameId="b";break;
                    case 3: v.Meta.LoadId="b";break;
                    case 4: v.Meta.SandboxFrame=60;break;
                    case 5: v.Meta.SeatObservationSequence=62;break;
                    case 6: v.Economy.MoneyStockExact=35;break;
                    case 7: v.Economy.MoneyStockRaw=1;break;
                    case 8: v.UnavailableSections.Add("Settlements");break;
                    case 9: city.ConstructionQueue.Add(q);break;
                    case 10: q.Presentation!.MoneyAllowed=false;break;
                    case 11: q.Presentation!.MoneyAffordable=false;break;
                    case 12: q.Presentation!.Frozen=true;break;
                    case 13: q.Presentation!.FailureFlags="Missing";break;
                    case 14: q.FailureFlags="SettlementBesieged";break;
                    case 15: v.Settlements.Add(city);break;
                    case 16: city.ObservedConstructionQueueLength=null;break;
                    case 17: q.BuyoutMoneyExact=null;break;
                    case 18: q.ConstructionId=0;break;
                    case 19: q.QueueIndex=1;break;
                    case 20: v.Meta.SeatObservationSequence=null;break;
                    case 21: q.BuyoutMoneyCost=10;break;
                    case 22: city.IsAbleToProduce=false;break;
                }
                var watch=new BuyoutForecast();List<string> lines=[];
                watch.Seed(source,0,9);watch.Observe(v,0,9,lines);
                Assert(lines.Count==0,"misleading forecast "+i);
            }
        });
    }
}
