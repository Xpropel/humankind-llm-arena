using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;
using Editor=HumankindArena.Orchestrator.Tools.EditableQueueToolHandler;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunQueueReceipts272(Action<string,Action> run)
    {
        const string unit="LandUnit_Era2_Persia_Immortals";
        bool patched=true;
        EmpireCompleteHumanView Snapshot(int n,params ulong[] ids)
        {
            var v=new EmpireCompleteHumanView{Meta=new(){EmpireIndex=1,Turn=17,IsAlive=true,
                WorldWidth=16,WorldHeight=12,GameId="fixture",LoadId="active",BridgeVersion="0.6.20",
                SandboxFrame=400+n*3,SeatObservationSequence=51+n,CapturedAtUtc=DateTimeOffset.UnixEpoch.AddSeconds(51+n)}};
            var c=new SettlementCompleteState{SettlementGuid=701,Status="City",Name="Test",IsAbleToProduce=true,
                MainTerritoryIndex=8,TileIndex=18,Column=2,Row=1,ObservedConstructionQueueLength=ids.Length,
                AvailableConstructions=[new(){DefinitionName=unit,Category="Unit",IsPositionable=false,IsAvailable=true}]};
            foreach(var id in ids)c.ConstructionQueue.Add(new(){ConstructionId=id,QueueIndex=c.ConstructionQueue.Count,
                DefinitionName=unit,Category="Unit",TargetTileIndex=-1,TargetColumn=-1,TargetRow=-1,FailureFlags="None",
                BuyoutMoneyExact=207m,BuyoutMoneyCost=207f,Presentation=new(){MoneyAllowed=true,MoneyAffordable=true}});
            v.Settlements=[c,new(){SettlementGuid=702,Status="City",Name="Other",IsAbleToProduce=true,
                MainTerritoryIndex=7,TileIndex=22,Column=6,Row=1,ObservedConstructionQueueLength=0}];
            return v;
        }
        Editor.QueuePlan Choose(EmpireCompleteHumanView v,string op)
        {
            var p=new Dictionary<string,string>{{"cityId","701"},{"op",op}};
            if(op=="remove")p.Add("index","0");
            else if(op=="move"){p.Add("from","0");p.Add("to","1");}
            else if(op=="add")p.Add("items","[{\"item\":\""+unit+"\"},{\"item\":\""+unit+"\"}]");
            else p.Add("item",unit);
            return Editor.MakeQueuePlan(v,"local",p,false);
        }
        ToolProcessOutcome Replay(EmpireCompleteHumanView start,Editor.QueuePlan plan,string? refused,
            int expectedDispatches,params EmpireCompleteHumanView[] snapshots)
        {
            int sent=0,reads=0;
            Task<GameActionResultDto> Dispatch(GameActionCommandDto cmd)
            {
                Assert(sent<plan.Orders.Count && ReferenceEquals(cmd,plan.Orders[sent]),"Queue was replayed or redirected");
                sent++;
                var reply=new GameActionResultDto{ActionId=cmd.ActionId,ActionType=cmd.ActionType};
                if(refused==null){
                    reply.Succeeded=true;reply.OrderType=Editor.NativeQueueOrder(cmd.ActionType)!;
                    reply.PostOrderResponse=reply.OrderResponse="Valid";reply.PostOrderResponseValue=1;
                }else{
                    reply.OrderResponse=refused;reply.OrderType="";
                    reply.Message=refused+". No order sent. Refresh the relevant player panel before deciding.";
                }
                return Task.FromResult(reply);
            }
            Task<EmpireCompleteHumanView?> Read(EmpireCompleteHumanView _){
                Assert(reads<snapshots.Length,"Unexpected refresh");
                return Task.FromResult<EmpireCompleteHumanView?>(snapshots[reads++]);
            }
            var outcome=Editor.ExecuteSteps(start,plan,(_,_)=>Task.CompletedTask,Dispatch,Read,default).GetAwaiter().GetResult();
            Assert(sent==expectedDispatches && reads==snapshots.Length && sent==outcome.AuditedActions.Count,
                "A requested step was lost or an unconfirmed step allowed another dispatch");
            return outcome;
        }

        run("Queue272 removal needs an observed zero when the last row vanishes",()=>{
            foreach(int? reported in new int?[]{null,0,1,-1}){
                var a=Snapshot(0,70101);var b=Snapshot(1);var plan=Choose(a,"remove");
                b.Settlements[0].ObservedConstructionQueueLength=reported;
                if(reported==null)b.Settlements[0].CurrentProductionInvested=32m;
                bool ok=!patched || reported==0;
                Assert(Editor.MatchesQueueEdit(a,b,plan.Orders,false)==ok,"Missing or inconsistent length certified removal");
                var outcome=Replay(a,plan,null,1,b);
                Assert(outcome.Succeeded==ok && outcome.AuditedActions.Single().Res.OutcomeKind==
                    (ok?OrderOutcomeKind.Applied:OrderOutcomeKind.PendingOrUnverified),"Unexpected final removal verdict");
                if(!ok)Assert(outcome.ErrorCode=="PendingOrUnverified" && outcome.Feedback.Contains("length unavailable or inconsistent") &&
                    !outcome.Feedback.Contains("Confirmed remove_construction"),"Unverified removal appeared confirmed");
                if(reported==null && !patched)Assert(outcome.Feedback.Contains("Live Queue** unavailable") &&
                    outcome.Feedback.Contains("Confirmed remove_construction"),"The pre-fix discrepancy was not reproduced");
                if(reported==0)Assert(outcome.Feedback.Contains("removed from [0]") && outcome.Feedback.Contains("[EMPTY]"),
                    "Known empty queue or removed row lost");
            }
        });

        run("Queue272 ambiguous first insertion cannot authorize another identically named unit",()=>{
            foreach(string test in new[]{"empty","hidden","contradiction","unknown-nonempty","other-city","delay"}){
                var a=Snapshot(0);var b=Snapshot(1,801);var c=Snapshot(2,801,802);
                if(test=="hidden"){a.Settlements[0].ObservedConstructionQueueLength=null;a.Settlements[0].CurrentProductionInvested=32m;}
                if(test=="contradiction")b.Settlements[0].ObservedConstructionQueueLength=0;
                if(test=="unknown-nonempty")b.Settlements[0].ObservedConstructionQueueLength=null;
                if(test=="other-city"){
                    b.Settlements[1].ConstructionQueue.Add(new(){ConstructionId=905,QueueIndex=0,DefinitionName=unit,
                        TargetColumn=-1,TargetRow=-1,TargetTileIndex=-1});
                    b.Settlements[1].ObservedConstructionQueueLength=1;
                }
                var plan=Choose(a,"add");
                Assert(plan.Orders.Count==2,"Fixture must remain a real two-item city_queue batch");
                bool stop=patched && test is ("hidden" or "contradiction");
                var delayed=Snapshot(0);delayed.Meta.SandboxFrame=a.Meta.SandboxFrame+1;
                delayed.Meta.SeatObservationSequence=52;delayed.Meta.CapturedAtUtc=a.Meta.CapturedAtUtc.AddMilliseconds(500);
                delayed.Settlements[0].ObservedConstructionQueueLength=null;
                if(test=="delay"){b.Meta.SeatObservationSequence=53;c.Meta.SeatObservationSequence=54;}
                EmpireCompleteHumanView[] frames=stop ? [b] : test=="delay" ? [delayed,b,c] : [b,c];
                var output=Replay(a,plan,null,stop?1:2,frames);
                Assert(output.Succeeded!=stop && (stop
                    ? output.ErrorCode=="PendingOrUnverified" && output.AuditedActions.Single().Res.OutcomeKind==OrderOutcomeKind.PendingOrUnverified
                    : output.AuditedActions.All(x=>x.Res.OutcomeKind==OrderOutcomeKind.Applied)),test);
                if(stop)Assert(output.Feedback.Contains("Unsubmitted remaining") && output.Feedback.Contains("1/2"),test);
            }
        });

        run("Queue272 same-name positions, IDs, frames and loads stay bound",()=>{
            foreach(string test in new[]{"ok","wrong-end","duplicate","moved-old","foreign","load","frame","other-only","length","legacy"}){
                var a=Snapshot(0,90);var b=Snapshot(1,91,90);
                var p=Choose(a,"top");var town=b.Settlements[0];var rows=town.ConstructionQueue;
                switch(test){
                    case "wrong-end":rows[0].ConstructionId=90;rows[1].ConstructionId=91;break;
                    case "duplicate":rows[0].ConstructionId=90;break;
                    case "moved-old":rows[1].ConstructionId=92;break;
                    case "foreign":b.Meta.EmpireIndex++;break;
                    case "load":b.Meta.LoadId="other";break;
                    case "frame":b.Meta.SandboxFrame=a.Meta.SandboxFrame;break;
                    case "other-only":b.Settlements[0].SettlementGuid=702;break;
                    case "length":town.ObservedConstructionQueueLength=1;break;
                    case "legacy":a.Meta.BridgeVersion=b.Meta.BridgeVersion="0.6.19";town.ObservedConstructionQueueLength=null;break;
                }
                Assert(Editor.MatchesQueueEdit(a,b,p.Orders,false)==(test is "ok" or "legacy" || test=="length" && !patched),test);
            }
            var old=Snapshot(0,80,81);var plan=Choose(old,"remove");
            var wrong=Snapshot(1,80);var right=Snapshot(1,81);
            Assert(!Editor.MatchesQueueEdit(old,wrong,plan.Orders,false) && Editor.MatchesQueueEdit(old,right,plan.Orders,false),
                "Same-price units interchanged during removal");
            var age=Snapshot(1);age.Meta.BridgeVersion="0.6.19";age.Settlements[0].ObservedConstructionQueueLength=null;
            var first=Snapshot(0,80);first.Meta.BridgeVersion="0.6.19";
            Assert(Editor.MatchesQueueEdit(first,age,Choose(first,"remove").Orders,false),"Legacy result changed");
        });

        run("Queue272 a refused queue check never republishes old row IDs or a live price",()=>{
            foreach(string reason in new[]{"SelectionUnconfirmed","SnapshotBusy","SnapshotUnavailable","PlayerTurnUnavailable",
                "DispatchExpired","DispatchCheckFailed"})
            foreach(string op in new[]{"move","remove"}){
                var v=Snapshot(0,74,75);var output=Replay(v,Choose(v,op),reason,1);
                string f=output.Feedback;
                Assert(!output.Succeeded && output.ErrorCode==reason && output.AuditedActions.Single().Res.OutcomeKind==OrderOutcomeKind.Failed &&
                    f.Contains("No order sent.") && !f.Contains("expectedQueue"),"Refusal or private token escaped");
                Assert(f.Contains("Live Construction Queue")== !patched && f.Contains("Buyout=")== !patched &&
                    f.Contains("RowId=74")== !patched && f.Contains("701:queue")==patched,"Stale queue or price after "+reason);
            }
            var initial=Snapshot(0,74,75);var plan=Choose(initial,"move");var stale=Snapshot(1,75,74);
            var refusal=Replay(stale,plan,null,0);
            Assert(!refusal.Succeeded && refusal.ErrorCode=="QueueChanged" &&
                refusal.Feedback.Contains("Live Construction Queue")== !patched,"Old queue was rebound after a preflight change");
            var ok=Replay(initial,plan,null,1,stale);
            Assert(ok.Succeeded && ok.Feedback.Contains("Live Construction Queue") && ok.Feedback.Contains("RowId=75") &&
                ok.Feedback.Contains("Buyout="),"A signed successful move lost the new queue");
        });
    }
}
