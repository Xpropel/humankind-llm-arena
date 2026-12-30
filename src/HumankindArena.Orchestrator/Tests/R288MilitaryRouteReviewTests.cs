using System.Reflection;
using System.Text.Json;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;
using Sim=HumankindArena.Orchestrator.Tools.SimulationOrderToolHandler;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunR288MilitaryRouteReview(Action<string,Action> run)
    {
        const string resume="""{"op":"continue_routes","armyIds":"42,41"}""";
        const string cancel="""{"op":"cancel_move","armyId":"41"}""";
        static EmpireCompleteHumanView View(int tick)
        {
            var v=Batch2BaseView(1);var m=v.Meta;
            m.GameId="review";m.LoadId="first";m.BridgeVersion="0.6.20";m.EmpireGuid=77;
            m.IsAlive=true;m.IsReady=false;m.WorldSeed=null;m.Turn=8;m.WorldWidth=10;m.WorldHeight=6;
            m.SandboxFrame=tick;m.SeatObservationSequence=tick+1;m.CapturedAtUtc=DateTimeOffset.UnixEpoch.AddSeconds(tick);
            var s=v.Military;
            s.OwnArmies=[];s.OwnSquadrons=[];s.ActiveBattles=[];s.VisibleForeignArmies=[];
            s.OwnArmiesTotalCount=s.OwnArmyCount=2;
            v.Map.HexTilesIncluded=true;v.Map.ExploredHexTiles=[];v.UnavailableSections=[];
            for(int i=0;i<2;i++){
                ulong actor=(ulong)(41+i),member=(ulong)(51+2*i);
                s.OwnArmies.Add(new(){ArmyGuid=actor,OwnerEmpireIndex=1,TileIndex=21+i,Column=1+i,Row=2,
                    TerritoryIndex=4,State="Idle",MovementSpeed=4,IsLocked=false,IsAutoExplore=false,
                    GoToDestinationTileIndex=27,GoToDestinationTurn=2,UnitsTotalCount=2,
                    OwnCondition=new(){OwnRosterVerified=true,AwakeState="Awake",IsLockedByBattle=false,
                        HasGoToAction=true,CanFurtherGoToAction=true},
                    Units=[new(){UnitGuid=member,DefinitionName="Probe",MovementRatioExact=1,MovementRatio=1},
                           new(){UnitGuid=member+1,DefinitionName="Guard",MovementRatioExact=1,MovementRatio=1}]});
                v.Map.ExploredHexTiles.Add(new(){TileIndex=21+i,Column=1+i,Row=2,TerritoryIndex=4,
                    VisibilityState="LiveVisible",VisibleArmyGuid=actor});
            }
            // Destination is an own order field. Neither endpoint grants sight of that tile.
            return v;
        }

        // Reuse the session's real reservation, translation, preflight and serialization.
        // An in-memory handler stops before any I/O or successful client response.
        static void Probe(string label,string json,Action<EmpireCompleteHumanView> edit,
            string verdict="RouteReviewRequired",Action<EmpireCompleteHumanView>? initial=null,
            string tool="army_upkeep",bool inPlace=false,bool reviewedAgain=false,
            Action<EmpireTurnToolSession,EmpireCompleteHumanView,LlmToolCall>? prior=null)
        {
            var shown=View(20);initial?.Invoke(shown);
            var calls=new List<GameActionBatchRequest>();var game=new ScriptedObservations();
            using var bridge=new BridgeApiClient(new HttpClient(new SurrenderWire286(game,(_,body)=>{
                calls.Add(JsonSerializer.Deserialize<GameActionBatchRequest>(body)!);
                throw new SurrenderPost286();
            })){BaseAddress=new Uri("https://bridge.invalid/"),Timeout=System.Threading.Timeout.InfiniteTimeSpan});
            bridge.BindLiveMatch(new(){GameId=shown.Meta.GameId,LoadId=shown.Meta.LoadId,Turn=8,IsInGame=true,
                PluginVersion=shown.Meta.BridgeVersion,NumberOfMajorEmpires=4});
            bridge.BindPlayerTurn(8);
            var session=new EmpireTurnToolSession(8,1,new(){MapDiskSyncMode="Disabled",RequireManualBattles=true},
                bridge,null!,null!,null!);
            const BindingFlags instance=BindingFlags.Instance|BindingFlags.NonPublic;
            var type=typeof(EmpireTurnToolSession);
            var dispatch=type.GetMethod("DispatchNonTerminalToolAsync",instance)!;
            // Before the new capture hook exists, the red controls reach the original dispatch.
            var review=type.GetMethod("ReviewArmyRoutes",instance);
            review?.Invoke(session,[shown]);
            var current=inPlace?shown:View(23);
            edit(current);
            if(reviewedAgain)review?.Invoke(session,[current]);
            var call=new LlmToolCall{Id="sample-call",Name=tool,ArgumentsJson=json};
            prior?.Invoke(session,current,call);
            var queues=EditableQueueToolHandler.DecisionQueues.Capture(shown);
            var terms=SurrenderDecision.Capture(shown,1,8);
            var args=TurnToolCatalog.ParseArgumentsToStringMap(tool,json);
            var raw=Sim.TranslateToBridgeCommand(call.Id,tool,args,current).Cmd;
            if(verdict=="RouteReviewRequired")
                Assert(raw!=null && Sim.ValidateAgainstLiveState(raw,current)==null,
                    label+" must be dispatchable from the refreshed page alone");
            var task=(Task<ToolProcessOutcome>)dispatch.Invoke(session,[call,current,queues,terms,CancellationToken.None])!;
            ToolProcessOutcome? result=null;
            try{result=task.GetAwaiter().GetResult();}
            catch(SurrenderPost286){}
            Assert(game.Requests.Count==0 && call.ArgumentsJson==json,label+" secondary request or rewritten selection");
            if(verdict=="post"){
                Assert(result==null && calls is [{ExpectedTurn:8,Commands:[var sent]}] && raw!=null &&
                    sent.ActionId==call.Id && sent.ActionType==raw.ActionType && sent.Parameters.Count==raw.Parameters.Count &&
                    raw.Parameters.All(p=>sent.Parameters.GetValueOrDefault(p.Key)==p.Value),
                    label+" expected the unchanged single command");
                return;
            }
            Assert(calls.Count==0 && result is {Succeeded:false} && result.ErrorCode==verdict &&
                ReferenceEquals(result.UpdatedView,current),label+" stale dispatch or wrong refusal");
            if(verdict=="RouteReviewRequired")
                Assert(result!.AuditedActions.Count==0 && result.Feedback.Contains("No order sent.") &&
                    result.Feedback.Contains("military") && !result.Feedback.Contains("27") &&
                    !result.Feedback.Contains("28") && !result.Feedback.Contains("(7,2)") &&
                    !result.Feedback.Contains("(8,2)"),label+" unverified route disclosed");
        }

        run("R288 military same armies and same origins do not authorize a new continuation destination",()=>{
            Probe("second goal",resume,v=>v.Military.OwnArmies[1].GoToDestinationTileIndex=28);
            Probe("in-place field update",resume,v=>v.Military.OwnArmies[0].GoToDestinationTileIndex=28,inPlace:true);
            Probe("newly eligible",resume,_=>{},initial:v=>v.Military.OwnArmies[1].OwnCondition.CanFurtherGoToAction=false);
        });
        run("R288 military cancellation cannot transfer from a reviewed route to a new one",()=>{
            Probe("new cancel target",cancel,v=>v.Military.OwnArmies[0].GoToDestinationTileIndex=28);
            Probe("new route",cancel,_=>{},initial:v=>v.Military.OwnArmies[0].OwnCondition.HasGoToAction=false);
            Probe("legacy alias",cancel,v=>v.Military.OwnArmies[0].GoToDestinationTileIndex=28,tool:"army_action");
        });
        run("R288 military an identical army ID is insufficient after a member changes",()=>{
            foreach(var selection in new[]{resume,cancel}){
                Probe("different member",selection,v=>v.Military.OwnArmies[0].Units[0].UnitGuid=85);
                Probe("cross-listed member",selection,v=>v.Military.OwnArmies[1].Units[0].UnitGuid=51);
                Probe("unverified membership",selection,v=>v.Military.OwnArmies[0].OwnCondition.OwnRosterVerified=false);
            }
        });
        run("R288 military stale implicit selections cannot cross a load or player clock",()=>{
            Probe("new load",cancel,v=>v.Meta.LoadId="second");
            Probe("foreign game",resume,v=>v.Meta.GameId="elsewhere");
            Probe("army owner identity",cancel,v=>v.Meta.EmpireGuid=83);
            Probe("stale observation",resume,v=>v.Meta.SeatObservationSequence=20);
            Probe("same observation with later clock",cancel,v=>v.Meta.SeatObservationSequence=21);
            Probe("stale capture",resume,v=>v.Meta.CapturedAtUtc=DateTimeOffset.UnixEpoch.AddSeconds(17));
        });
        run("R288 military fresh same-goal progress, reordered lists and a new decision remain legal",()=>{
            Probe("unchanged",resume,_=>{},"post");
            Probe("same page",resume,_=>{},"post",inPlace:true);
            Probe("same frame refresh",cancel,v=>v.Meta.SandboxFrame=20,"post");
            Probe("non-route changes",resume,v=>{
                v.Military.OwnArmies.Reverse();
                foreach(var army in v.Military.OwnArmies) {army.Units.Reverse();army.GoToDestinationTurn=1;}
                var a=v.Military.OwnArmies[0];a.TileIndex=23;a.Column=3;
                var tile=v.Map.ExploredHexTiles.Single(h=>h.VisibleArmyGuid==a.ArmyGuid);
                tile.TileIndex=23;tile.Column=3;
            },"post");
            Probe("other army",cancel,v=>v.Military.OwnArmies[1].GoToDestinationTileIndex=28,"post");
            Probe("not furtherable",cancel,v=>v.Military.OwnArmies[0].OwnCondition.CanFurtherGoToAction=false,"post");
            Probe("new decision",resume,v=>v.Military.OwnArmies[0].GoToDestinationTileIndex=28,"post",reviewedAgain:true);
        });
        run("R288 military explicit orders, old protocols and prior rejection diagnostics survive",()=>{
            Probe("explicit destination","""{"armyId":"41","x":7,"y":3,"maxTurns":3}""",
                v=>v.Military.OwnArmies[0].GoToDestinationTileIndex=28,"post",tool:"move_army");
            Probe("legacy",cancel,v=>{v.Meta.BridgeVersion="0.6.19";v.Military.OwnArmies[0].GoToDestinationTileIndex=28;},
                "post",initial:v=>v.Meta.BridgeVersion="0.6.19");
            Probe("advanced turn",resume,v=>v.Meta.Turn=9,"SnapshotUnavailable");
            Probe("different seat",cancel,v=>{
                v.Meta.EmpireIndex=2;
                foreach(var army in v.Military.OwnArmies)army.OwnerEmpireIndex=2;
            },"SnapshotUnavailable");
            Probe("lost member of group",resume,v=>v.Military.OwnArmies[1].OwnCondition.CanFurtherGoToAction=false,
                "RouteSelection");
            Probe("already off",cancel,v=>v.Military.OwnArmies[0].OwnCondition.HasGoToAction=false,
                "NoActiveMoveToCancel");
        });

        // Use the real cancellation projection, verification and delivery proof. Stop the
        // following call in the in-memory POST handler, before a bridge can execute it.
        const string one="""{"op":"continue_routes","armyIds":"42"}""";
        static void Pair(string scenario,string expected="RouteReviewRequired",string csv=one)
        {
            void SetGoals(EmpireCompleteHumanView v)
            {
                if(scenario=="different goals")v.Military.OwnArmies[1].GoToDestinationTileIndex=28;
                if(scenario=="on destination")v.Military.OwnArmies[0].GoToDestinationTileIndex=21;
            }
            Probe(scenario,csv,v=>{
                SetGoals(v);
                var a=v.Military.OwnArmies[0];
                a.OwnCondition.HasGoToAction=a.OwnCondition.CanFurtherGoToAction=false;
                a.GoToDestinationTileIndex=a.GoToDestinationTurn=null;
            },expected,initial:SetGoals,prior:(session,after,next)=>{
                var first=View(21);SetGoals(first);
                var call=new LlmToolCall{Id="cancel-test",Name="army_upkeep",ArgumentsJson=cancel};
                var args=TurnToolCatalog.ParseArgumentsToStringMap(call.Name,cancel);
                var command=Sim.TranslateToBridgeCommand(call.Id,call.Name,args,first).Cmd!;
                var ticket=new GameActionResultDto{ActionType=command.ActionType,ActionId=command.ActionId,
                    OrderType="OrderCancelArmyMovement",OrderResponse="Valid",PostOrderResponse="Valid",
                    PostOrderResponseValue=1,Succeeded=true};
                var verified=Sim.VerifySimulationStateDiffOutcome(1,command,ticket,first,after);
                Assert(verified.Outcome==OrderOutcomeKind.Applied && !string.IsNullOrWhiteSpace(verified.Feedback),
                    "synthetic cancellation was not confirmed");
                ticket.OutcomeKind=verified.Outcome;
                ticket.VerificationMessage=verified.Feedback;
                var a=after.Military.OwnArmies[0];var b=after.Military.OwnArmies[1];
                var reply=new LlmStreamCallResult{Succeeded=true,ToolCalls=[call,next]};
                switch(scenario){
                    case "wrong cancel":command.Parameters["armyGuid"]="42";break;
                    case "rejected":ticket.Succeeded=false;ticket.OutcomeKind=OrderOutcomeKind.Failed;break;
                    case "pending":ticket.OutcomeKind=OrderOutcomeKind.PendingOrUnverified;break;
                    case "timeout":ticket.IsTimeout=true;break;
                    case "post":ticket.PostOrderResponseValue=0;break;
                    case "rebound":ticket.ActionId=next.Id;break;
                    case "old goal":first.Military.OwnArmies[0].GoToDestinationTileIndex=29;break;
                    case "foreign":first.Military.OwnArmies[0].OwnerEmpireIndex=2;break;
                    case "duplicate contact":after.Military.VisibleForeignArmies.Add(new(){ArmyGuid=42,OwnerEmpireIndex=2});break;
                    case "battle lock":a.OwnCondition.IsLockedByBattle=true;break;
                    case "no roster":a.OwnCondition.OwnRosterVerified=false;break;
                    case "moved":a.TileIndex=20;a.Column=0;break;
                    case "not cleared":a.OwnCondition.HasGoToAction=true;break;
                    case "still listed":a.GoToDestinationTileIndex=27;break;
                    case "duration":a.GoToDestinationTurn=2;break;
                    case "same frame":after.Meta.SandboxFrame=first.Meta.SandboxFrame;break;
                    case "alias":a.Units[0].UnitGuid=94;break;
                    case "changed member":b.Units[0].UnitGuid=95;break;
                    case "changed target":b.GoToDestinationTileIndex=28;break;
                    case "changed then restored":first.Military.OwnArmies[1].GoToDestinationTileIndex=28;break;
                    case "already gone":first.Military.OwnArmies[0].OwnCondition.CanFurtherGoToAction=false;break;
                    case "new army":
                        var other=View(23).Military.OwnArmies[0];other.ArmyGuid=43;other.TileIndex=23;other.Column=3;
                        other.Units[0].UnitGuid=55;other.Units[1].UnitGuid=56;
                        after.Military.OwnArmies.Add(other);
                        after.Military.OwnArmyCount=after.Military.OwnArmiesTotalCount=3;
                        break;
                    case "another call":
                        reply.ToolCalls[1]=new(){Id=next.Id,Name=next.Name,ArgumentsJson=next.ArgumentsJson};
                        break;
                    case "repeated id":reply.ToolCalls.Add(new(){Id=call.Id,Name="view_panel"});break;
                    case "intervening":reply.ToolCalls.Insert(1,new(){Id="read",Name="view_panel"});break;
                }
                var outcome=new ToolProcessOutcome(true,"SUCCESS: "+verified.Feedback,[(command,ticket)],after);
                var line=new ToolCallAuditLine{Turn=8,EmpireIndex=1,Round=2,ProviderCallSequence=4,
                    ReceiptId="e134ceffe134ceffe134ceffe134ceff",OrderRows=1,VerifiedActions=1,
                    ToolCallId=call.Id,ToolName=call.Name,ArgumentsJson=call.ArgumentsJson,Succeeded=true,
                    Observation=PlayerOrderObservation.Capture(1,8,first,outcome),
                    Delivery=ToolDeliveryProof.Capture(outcome.Feedback,1,8,first,after,call.Name,cancel,action:call.Id)};
                var audit=new LlmCallAuditRecord{Turn=8,EmpireIndex=1,Round=2,CallSequence=4,
                    CallIndexWithinTurn=2,PhaseKind="Interactive",SubPhase=1,SubPhaseIndex=1,
                    ParseSucceeded=true,Succeeded=true,ReturnedToolDigests=ProviderToolReceipt.Digests(reply)};
                switch(scenario){
                    case "no receipt":line.ReceiptId=null;break;
                    case "prior batch":line.ProviderCallSequence=3;break;
                    case "other seat":line.EmpireIndex=2;break;
                    case "wrong id":line.ToolCallId=next.Id;break;
                    case "unverified":line.VerifiedActions=0;break;
                    case "unresolved":line.PendingVerification=true;break;
                    case "missing post":line.Observation=line.Observation! with{Returned=null};break;
                    case "body":line.Delivery=line.Delivery! with{BodyChars=1};break;
                    case "changed arguments":audit.ReturnedToolDigests![1]=new string('A',64);break;
                }
                const BindingFlags flags=BindingFlags.Instance|BindingFlags.NonPublic;
                var type=typeof(EmpireTurnToolSession);
                if(scenario!="natural")
                    type.GetMethod("ObserveArmyCancellation",flags)?.Invoke(session,[call,line,first,outcome,audit,reply]);
                if(scenario=="later batch")type.GetMethod("ReviewArmyRoutes",flags)!.Invoke(session,[View(20)]);
                if(scenario=="changed after")b.GoToDestinationTileIndex=28;
            });
        }

        run("R288 military a confirmed same-response cancellation permits only the exact remaining selection",()=>{
            Pair("confirmed","post");
            Pair("different goals","post");
            Pair("do not prune original","RouteSelection",resume);
            Pair("natural");
            Pair("already gone");
            Pair("new army",csv:"""{"op":"continue_routes","armyIds":"42,43"}""");
        });
        run("R288 military rejected or unbound cancellations never authorize the smaller group",()=>{
            foreach(var fault in new[]{"wrong cancel","rejected","pending","timeout","post","rebound",
                "no receipt","prior batch","other seat","wrong id","unverified","unresolved","missing post","body",
                "changed arguments","later batch","another call","repeated id","intervening"})Pair(fault);
        });
        run("R288 military a cancellation cannot stand in for changed goals, membership or an incomplete clear",()=>{
            foreach(var fault in new[]{"old goal","on destination","foreign","duplicate contact","battle lock","no roster",
                "moved","not cleared","still listed","duration","same frame",
                "alias","changed member","changed target","changed then restored","changed after"})Pair(fault);
        });
    }
}
