using System.Reflection;
using System.Text.Json;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;
using HumankindArena.PlayerScope;
using Sim = HumankindArena.Orchestrator.Tools.SimulationOrderToolHandler;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    internal static void RegisterTrade307(Action<string,Action> run)
    {
        const string buy = """{"op":"buy","empireId":2,"resource":"Resource01","count":2}""";
        const string basket = """{"op":"buy","empireId":2,"category":"Luxury"}""";
        const string reduce = """{"op":"reduce","empireId":2,"resource":"Resource01","count":0}""";

        static void Require(bool ok,string message)
        {
            if (!ok) throw new InvalidOperationException(message);
        }

        static TradePartnerStateDto Link(EmpireCompleteHumanView v) =>
            v.Diplomacy.MajorRelations.Single(r=>r.OtherEmpireIndex==2).ExternalTrade!;

        static EmpireCompleteHumanView Page(int frame,string road,int bought=0)
        {
            var v=new EmpireCompleteHumanView();
            var m=v.Meta;
            m.EmpireIndex=1;m.FameLeaderboardEnabled=true;m.ObservationSequence=frame+100;
            m.GameId="market-test";m.LoadId="load-a";m.BridgeVersion="0.6.20";
            m.EmpireGuid=31;m.NumberOfMajorEmpires=4;m.IsAlive=true;m.IsReady=false;
            m.Turn=8;m.SandboxFrame=frame;m.SeatObservationSequence=frame+1;
            m.CapturedAtUtc=DateTimeOffset.UnixEpoch.AddSeconds(frame);
            m.WorldWidth=12;m.WorldHeight=8;m.WorldSeed=null;
            m.KnownFameStandings=[new(){EmpireIndex=1,IsSelf=true,IsAlive=true},
                new(){EmpireIndex=2,IsAlive=true},new(){EmpireIndex=3,IsAlive=true}];
            v.Map=new(){HexTilesIncluded=true,TotalWorldTiles=m.WorldWidth*m.WorldHeight,
                ExploredTileCount=1,VisibleTileCount=1,ExploredHexTiles=[new(){TileIndex=0,Column=0,Row=0,
                    VisibilityState="LiveVisible",TerrainType="Plain",BattleUnitIndex=-1,BorderDistance=-1}]};
            v.Economy=new(){FixedPointScale=1000,MoneyStockRaw=120000,MoneyStock=120,MoneyStockExact=120,
                MoneyNet=8,MoneyNetExact=8,TradeUpkeep=0,TradeUpkeepExact=0,Resources=[]};
            v.Diplomacy=new(){GrievanceViewerEmpireIndex=1,KnownMinorFactions=[],MajorRelations=[new(){OtherEmpireIndex=2,
                OtherEmpireName="Seller",OtherIsAlive=true,IsFullyKnown=true,DiplomaticState="Peace",
                ViewerAccess=new(){ViewerEmpireIndex=1,PartnerEmpireIndex=2},
                ExternalTrade=new(){RoadStatus=road,TradeFailureFlags="None",IsLuxuryTradeAllowed=true,
                    LuxuryCatalogVisible=true,CurrentUpkeep=0,CurrentUpkeepExact=0,BaseUpkeep=0,
                    BaseUpkeepExact=0,HasSharedResourcesDescriptor=false,Offers=[]}}]};
            Add(v,"01",bought,2);
            return v;
        }

        static TradedResourceOfferDto Add(EmpireCompleteHumanView v,string suffix,int bought,int supply)
        {
            var seller=Link(v);
            var row=new TradedResourceOfferDto{ResourceType="Resource"+suffix,ResourceName="Luxury"+suffix,
                PurchasedCount=bought,AvailableCount=supply,AffordableCount=supply-bought,MoneyCost=4,MoneyCostExact=4,
                IncreaseTradeFailures="None",DecreaseTradeFailures=bought==0?"InvalidAmountSelected":"None",
                IsSharedExchange=false,ExchangeRoadStatus=seller.RoadStatus,NativeDeliveredAccessCount=0,
                ValidAccesses=[],FrozenAccesses=[]};
            seller.Offers.Add(row);
            v.Economy.Resources.Add(new(){Name=row.ResourceName,MapResourceName=row.ResourceType,
                IsDiscovered=true,HasAppeared=true,HaveGodAccess=false,TotalAccessCount=0,TotalAccessCountExact=0,
                Receipt=new(){Foreign=0}});
            return row;
        }

        static void Freeze(TradedResourceOfferDto row,string cancel="TradeLinkSuspended")
        {
            row.ExchangeRoadStatus="Suspended";row.NativeDeliveredAccessCount=0;
            row.ValidAccesses=[];row.FrozenAccesses=[new(){Value=row.PurchasedCount}];
            row.DecreaseTradeFailures=cancel;
        }

        static GameActionCommandDto Select(EmpireCompleteHumanView v,string json)
        {
            var args=TurnToolCatalog.ParseArgumentsToStringMap("trade_buy",json);
            var (error,cmd)=Sim.TranslateToBridgeCommand("purchase","trade_buy",args,v);
            return cmd ?? throw new InvalidOperationException("Invalid synthetic selection: "+error);
        }

        static string Verified(EmpireCompleteHumanView first,EmpireCompleteHumanView last,string json)
        {
            var cmd=Select(first,json);
            Require(Sim.ValidateAgainstLiveState(cmd,first)==null,"The synthetic selection must pass preflight.");
            var ticket=new GameActionResultDto{ActionId=cmd.ActionId,ActionType=cmd.ActionType,
                OrderType=cmd.Parameters.ContainsKey("buyAllCategory")
                    ?"OrderBuyAllTradeResourceAccesses":"OrderSetTradeResourceAccessCount",
                Succeeded=true,OrderResponse="Valid",PostOrderResponse="Valid",PostOrderResponseValue=1};
            var result=Sim.VerifySimulationStateDiffOutcome(1,cmd,ticket,first,last);
            Require(result.Outcome==OrderOutcomeKind.Applied,"Lost the verified license count.");
            return result.Feedback;
        }

        run("R307 trade unchanged frozen license cannot explain another purchase",()=>{
            var a=Page(10,"Destroyed");var b=Page(11,"Suspended",2);
            Add(a,"02",1,1);
            Freeze(Add(b,"02",1,1));
            var row=Link(b).Offers[0];
            row.NativeDeliveredAccessCount=null;
            string text=Verified(a,b,basket);
            Require(text.Contains("Bought=0->2") && text.Contains("Received from this seller=unknown -> unknown") &&
                !text.Contains("frozen at 0") && !text.Contains("Cancel blocked") &&
                !text.Contains("cannot be reduced"),"An unchanged offer supplied a purchase receipt.");
        });

        run("R307 trade basket binds freeze and cancellation to the affected line only",()=>{
            var a=Page(10,"Destroyed");var b=Page(11,"Suspended",2);
            Add(a,"02",0,1);
            Freeze(Add(b,"02",1,1));
            string text=Verified(a,b,basket);
            int row=text.IndexOf("Luxury02 (Resource02)",StringComparison.Ordinal);
            Require(row>0 && !text[..row].Contains("frozen") && !text[..row].Contains("Cancel blocked") &&
                text[row..].Contains("frozen at 0 delivered access") && text[row..].Contains("Cancel blocked (TradeLinkSuspended)") &&
                text.Contains("WARNING [TradeB1BuyAllPayoutQuirk]"),"The basket lost row scope or its existing warning.");
        });

        run("R307 trade zero price and upkeep do not imply fees or a cancellation lock",()=>{
            var a=Page(10,"Destroyed");var b=Page(11,"Suspended",2);
            foreach(var v in new[]{a,b})
            {
                var x=Link(v).Offers[0];
                x.MoneyCost=0;x.MoneyCostExact=0;x.AffordableCount=0;
            }
            Freeze(Link(b).Offers[0],"None");
            var text=Verified(a,b,buy);
            Require(text.Contains("frozen at 0 delivered access") && text.Contains("PartnerLinkUpkeep") &&
                !text.Contains("incurring") && !text.Contains("cannot be reduced") && !text.Contains("Cancel blocked"),
                "A frozen component supplied cost or cancellation evidence.");
        });

        run("R307 trade zero delivery and a cancel flag alone do not prove a frozen license",()=>{
            var a=Page(10,"Destroyed");var b=Page(11,"Destroyed",2);
            var row=Link(b).Offers[0];
            row.DecreaseTradeFailures="TradeLinkSuspended";
            string text=Verified(a,b,buy);
            Require(row.Received()==0 && text.Contains("Cancel blocked (TradeLinkSuspended)") &&
                !text.Contains("frozen at 0"),"A destroyed road and zero delivery were called a frozen component.");
            row.DecreaseTradeFailures="NotTradeLinkSuspended";
            text=Verified(a,b,buy);
            Require(!text.Contains("Cancel blocked") && !text.Contains("frozen at 0"),"A substring matched a failure flag.");
        });

        run("R307 trade recovered roads and shared or missing receipts cannot certify a paid freeze",()=>{
            var a=Page(10,"Destroyed");var b=Page(11,"Active",2);
            var row=Link(b).Offers[0];
            row.ValidAccesses=[new(){Value=2,ShortSupply=2}];
            row.DecreaseTradeFailures="TradeLinkSuspended";
            Require(row.Received()==0 && !Verified(a,b,buy).Contains("Note: Partner road is"),
                "The old status described a recovered road.");
            Link(b).RoadStatus="Suspended";Freeze(row);
            row.IsSharedExchange=true;Link(b).HasSharedResourcesDescriptor=true;
            Require(!Verified(a,b,buy).Contains("frozen at 0"),"Shared access was assigned to paid licenses.");
            row.IsSharedExchange=false;Link(b).HasSharedResourcesDescriptor=false;row.NativeDeliveredAccessCount=null;
            Require(!Verified(a,b,buy).Contains("frozen at 0"),"Missing native delivery was treated as a measured zero.");
        });

        run("R307 trade mixed buy-all preserves the reduction and identifies the frozen increase",()=>{
            var a=Page(10,"Destroyed");var b=Page(11,"Suspended",2);
            Freeze(Link(b).Offers[0]);
            Add(a,"02",2,1);Add(b,"02",1,1);
            string text=Verified(a,b,basket);
            Require(text.Contains("Bought=2->1") && text.Contains("0% refund (B12)") &&
                text.Contains("frozen at 0 delivered access"),"A reduction suppressed a separate increase.");
        });

        run("R307 trade panel distinguishes possible charges from measured delivery and cancellation",()=>{
            var v=Page(10,"Destroyed");
            string panel=EnginePanelInspector.InspectPanel(v,"trade","2");
            Require(panel.Contains("Road caution") && panel.Contains("TradeLinkSuspended") &&
                panel.Contains("delivery may be zero") && !panel.Contains("still incurs") &&
                !panel.Contains("immediately incur"),"Market headings assumed a charge or lock.");
        });

        run("R307 trade unchanged total does not suggest a blocked cancellation",()=>{
            var v=Page(10,"Suspended",2);
            var row=Link(v).Offers[0];Freeze(row);
            string Advice()=>Sim.ValidateAgainstLiveState(Select(v,buy),v)??"";
            string locked=Advice();
            Require(locked.Contains("TradeCountEqualsCurrent") && !locked.Contains("op=\"reduce\"") &&
                locked.Contains("0% refund (B12)"),"A blocked cancellation was recommended.");
            row.DecreaseTradeFailures="None";
            Require(Advice().Contains("op=\"reduce\""),"The legal cancellation hint disappeared.");
        });

        run("R307 trade unchanged total replaces the buy example on destroyed and suspended roads",()=>{
            const string same="""{"op":"buy","empireId":2,"resource":"Resource01","count":1}""";
            foreach(string road in new[]{"Active","Destroyed","Suspended"})
            {
                var v=Page(10,road,1);
                var row=Link(v).Offers.Single();
                if(road=="Suspended")Freeze(row);
                if(road=="Active")
                {
                    row.ValidAccesses=[new(){Value=1}];row.NativeDeliveredAccessCount=1;
                    var resource=v.Economy.Resources.Single();
                    resource.Receipt.Foreign=1;resource.TotalAccessCount=1;resource.TotalAccessCountExact=1;
                }
                PlayerViewBoundary.Check(v,1,"market-test",8);
                Require(TradeSelection.CanAdjust(row,2),"The example must have an affordable additional copy.");
                string advice=Sim.ValidateAgainstLiveState(Select(v,same),v)??"";
                Require(advice.Contains("TradeCountEqualsCurrent") && advice.Contains("PurchasedCount=1") &&
                    advice.Contains("new **TOTAL**") && advice.Contains("0% refund (B12)"),"Lost the total or refund rule.");
                if(road=="Active")
                    Require(advice.Contains("count=2") && advice.Contains("op=\"buy\"") &&
                        !advice.Contains("delivery may be zero"),"An active seller lost its valid example.");
                else
                    Require(!advice.Contains("count=2") && !advice.Contains("op=\"buy\"") &&
                        advice.Contains("Road="+road) && advice.Contains("delivery may be zero") &&
                        advice.Contains("costs"),"A broken road prompted a direct increase.");
            }
        });

        // The in-memory handler intercepts the actual serialized command before a response
        // or a second read is possible. No provider, game or disk is used by these controls.
        static void Dispatch(EmpireCompleteHumanView a,EmpireCompleteHumanView b,string json,
            string expected="",bool reuse=false,bool reviewedAgain=false)
        {
            var queues=EditableQueueToolHandler.DecisionQueues.Capture(a);
            var terms=SurrenderDecision.Capture(a,1,8);
            if(reuse)
            {
                var link=Link(a);
                link.RoadStatus=Link(b).RoadStatus;
                link.Offers[0].ExchangeRoadStatus=link.RoadStatus;
                a.Meta.SandboxFrame=b.Meta.SandboxFrame;
                a.Meta.ObservationSequence=b.Meta.ObservationSequence;
                a.Meta.SeatObservationSequence=b.Meta.SeatObservationSequence;
                a.Meta.CapturedAtUtc=b.Meta.CapturedAtUtc;
                b=a;
            }
            if(reviewedAgain)terms=SurrenderDecision.Capture(b,1,8);
            var chosen=Select(b,json);
            var failure=Sim.ValidateAgainstLiveState(chosen,b);
            Require(expected=="TradeCountExceedsAvailable" ? failure?.Contains(expected)==true : failure==null,
                "The refreshed-page control did not reach its intended preflight.");
            var posted=new List<GameActionBatchRequest>();
            var game=new ScriptedObservations();
            using var bridge=new BridgeApiClient(new HttpClient(new SurrenderWire286(game,(path,body)=>{
                Require(path=="/api/v1/empires/1/actions","Unexpected POST.");
                posted.Add(JsonSerializer.Deserialize<GameActionBatchRequest>(body)!);
                throw new SurrenderPost286();
            })){BaseAddress=new Uri("https://bridge.invalid/"),Timeout=System.Threading.Timeout.InfiniteTimeSpan});
            bridge.BindLiveMatch(new(){GameId=a.Meta.GameId,LoadId=a.Meta.LoadId,Turn=8,IsInGame=true,
                PluginVersion=a.Meta.BridgeVersion,NumberOfMajorEmpires=4});
            bridge.BindPlayerTurn(8);
            var session=new EmpireTurnToolSession(8,1,new(){MapDiskSyncMode="Disabled",RequireManualBattles=true},
                bridge,null!,null!,null!);
            var call=new LlmToolCall{Id="purchase",Name="trade_buy",ArgumentsJson=json};
            var dispatch=typeof(EmpireTurnToolSession).GetMethod("DispatchNonTerminalToolAsync",
                BindingFlags.NonPublic|BindingFlags.Instance)!;
            ToolProcessOutcome? result=null;
            try
            {
                var task=(Task<ToolProcessOutcome>)dispatch.Invoke(session,[call,b,queues,terms,CancellationToken.None])!;
                result=task.GetAwaiter().GetResult();
            }
            catch(SurrenderPost286) {}
            Require(game.Requests.Count==0 && call.ArgumentsJson==json,"An extra read or a selection rewrite occurred.");
            if(expected=="")
            {
                Require(result==null && posted is [{ExpectedTurn:8,Commands:[var sent]}] &&
                    sent.ActionId==call.Id && sent.ActionType=="trade_resource" &&
                    sent.Parameters.Count==chosen.Parameters.Count &&
                    chosen.Parameters.All(p=>sent.Parameters.GetValueOrDefault(p.Key)==p.Value),
                    "A permitted trade was dropped, repeated or changed.");
                return;
            }
            Require(posted.Count==0 && result is {Succeeded:false} && result.ErrorCode==expected &&
                ReferenceEquals(result.UpdatedView,b),"Unexpected dispatch or refusal.");
            if(expected=="TradeRoadReviewRequired")
            {
                string scope=ToolSessionContext.BuildTargetScopeKey(TurnToolCatalog.AllSpecs["trade_buy"],
                    TurnToolCatalog.ParseArgumentsToStringMap("trade_buy",json));
                Require(result is {AuditedActions.Count:0} && result.TargetKey==scope &&
                    result.Feedback.Contains("No order sent.") && result.Feedback.Contains("Destroyed") &&
                    result.Feedback.Contains("view_panel") && !result.Feedback.Contains("charged"),
                    "The review notice lost its scope or asserted a payment.");
            }
            else Require(result?.AuditedActions.Count==1,"A normal preflight rejection lost its audit row.");
        }

        run("R307 trade decision rejects an unchanged quote after the active seller road is destroyed",()=>{
            var a=Page(10,"Active");var b=Page(11,"Destroyed");
            PlayerViewBoundary.Check(a,1,"market-test",8);
            PlayerViewBoundary.Check(b,1,"market-test",8);
            Require(Select(a,buy).Parameters["quote"]==Select(b,buy).Parameters["quote"],
                "The control must exercise the existing wire quote.");
            Dispatch(a,b,buy,"TradeRoadReviewRequired");
            Dispatch(a,b,basket,"TradeRoadReviewRequired");
            Dispatch(a,b,"""{"op":"buy","empireId":2,"resource":"Resource01","buyAllAffordable":true}""",
                "TradeRoadReviewRequired");
        });

        run("R307 trade native zero delivery still requires a matching resource receipt",()=>{
            var v=Page(11,"Destroyed");
            PlayerViewBoundary.Check(v,1,"market-test",8);
            v.Economy.Resources.Single().Receipt=null!;
            try { PlayerViewBoundary.Check(v,1,"market-test",8); }
            catch(InvalidDataException) { return; }
            throw new InvalidOperationException("Native trade data crossed the player boundary without a receipt.");
        });

        run("R307 trade decision survives in-place refresh and greater observation at the same frame",()=>{
            var b=Page(11,"Destroyed");b.Meta.SandboxFrame=10;
            Dispatch(Page(10,"Active"),b,buy,"TradeRoadReviewRequired",reuse:true);
        });

        run("R307 trade same response retains the decision after another tool",()=>{
            var a=Page(10,"Active");var b=Page(11,"Destroyed");
            var terms=SurrenderDecision.Capture(a,1,8);
            var call=new LlmToolCall{Id="other",Name="view_panel",ArgumentsJson="""{"tab":"trade"}"""};
            terms.Observe(call,new(true,"Read only.",[],b));
            Require(terms.Check(Select(b,buy),b)?.ErrorCode=="TradeRoadReviewRequired" &&
                terms.Check(Select(b,basket),b)?.ErrorCode=="TradeRoadReviewRequired",
                "A prior tool or a refused trade silently approved the changed road.");
        });

        run("R307 trade already reviewed destroyed roads and ordinary active purchases still post once",()=>{
            Dispatch(Page(10,"Destroyed"),Page(11,"Destroyed"),buy);
            Dispatch(Page(10,"Active"),Page(11,"Destroyed"),basket,reviewedAgain:true);
            Dispatch(Page(10,"Active"),Page(11,"Active"),buy);
        });

        run("R307 trade independent partners and a legal reduction remain independent",()=>{
            var a=Page(10,"Active");var b=Page(11,"Active");
            foreach(var v in new[]{a,b})
                v.Diplomacy.MajorRelations.Add(new(){OtherEmpireIndex=3,OtherIsAlive=true,IsFullyKnown=true,
                    ExternalTrade=Link(Page(10,v==a?"Active":"Destroyed"))});
            Dispatch(a,b,buy);
            Dispatch(Page(10,"Active",1),Page(11,"Destroyed",1),reduce);
        });

        run("R307 trade seller identity also covers a known minor faction",()=>{
            var a=Page(10,"Active");var b=Page(11,"Destroyed");
            foreach(var v in new[]{a,b})
                v.Diplomacy.KnownMinorFactions.Add(new(){MinorEmpireIndex=6,Status="Independent",
                    ExternalTrade=Link(Page(10,v==a?"Active":"Destroyed"))});
            Dispatch(a,b,"""{"op":"buy","empireId":6,"resource":"Resource01","count":2}""",
                "TradeRoadReviewRequired");
        });

        run("R307 trade prior page never supplies another load or turn with a stale road claim",()=>{
            var a=Page(10,"Active");var b=Page(11,"Destroyed");
            var terms=SurrenderDecision.Capture(a,1,8);
            var cmd=Select(b,buy);
            b.Meta.LoadId="other";
            Require(terms.Check(cmd,b)==null,"A different load supplied the decision.");
            b.Meta.LoadId=a.Meta.LoadId;b.Meta.Turn++;
            Require(terms.Check(cmd,b)==null,"A different turn supplied the decision.");
            b.Meta.Turn=a.Meta.Turn;b.Meta.EmpireGuid++;
            Require(terms.Check(cmd,b)==null,"A different owner supplied the decision.");
            b.Meta.EmpireGuid=a.Meta.EmpireGuid;b.Meta.SeatObservationSequence=3;
            Require(terms.Check(cmd,b)==null,"A regressed observation supplied a change.");
        });

        run("R307 trade ordinary validation keeps priority and older bridges use the original path",()=>{
            Dispatch(Page(10,"Active"),Page(11,"Destroyed"),
                """{"op":"buy","empireId":2,"resource":"Resource01","count":6}""","TradeCountExceedsAvailable");
            var a=Page(10,"Active");var b=Page(11,"Destroyed");
            a.Meta.BridgeVersion=b.Meta.BridgeVersion="0.6.19";
            Dispatch(a,b,buy);
        });
    }
}
