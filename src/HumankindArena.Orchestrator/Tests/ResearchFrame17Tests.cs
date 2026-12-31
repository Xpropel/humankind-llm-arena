using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;
using Editor=HumankindArena.Orchestrator.Tools.EditableQueueToolHandler;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunResearchFrame17Tests(Action<string,Action> Run)
    {
        RunResearchMove20Tests(Run);
        RunResearchRefresh273(Run);
        RunResearchParent299Tests(Run);
        RunQueueAccess300Tests(Run);
        Run("Research275 deferred gate distinguishes pending receipts from pure refusal",DeferredNotice275);
        // T92 order names, seat and queue shape. Intermediate frames are synthetic.
        const string first="Technology_Era3_05",second="Technology_Era3_06",third="Technology_Era3_07";
        static EmpireCompleteHumanView At(int frame,params string[] order)
        {
            var v=ExplicitQueueView(frame);
            v.Meta.Turn=92;v.Meta.EmpireIndex=2;
            v.Technology.ResearchStockExact=0;
            v.Technology.ResearchNet=251.284f;
            v.Technology.Queue=order.Select((item,i)=>new QueuedTechnologyDto{QueueIndex=i,DefinitionName=item}).ToList();
            v.Technology.AllTechnologies=new[]{first,second,third,"Other"}.Select(item=>
                new TechnologyNodeDto{DefinitionName=item,State="Available",IsInQueue=order.Contains(item)}).ToList();
            v.Technology.QueueConstraints=[];
            return v;
        }
        static ToolProcessOutcome Read(EmpireCompleteHumanView before,string name,string op,bool valid,
            params EmpireCompleteHumanView[] observations)
        {
            var plan=Editor.MakeQueuePlan(before,"research",new(){["op"]=op,["tech"]=name},true);
            int sent=0,received=0;
            var outcome=Editor.ExecuteSteps(before,plan,(_,_)=>Task.CompletedTask,cmd=>
            {
                sent++;
                return Task.FromResult(new GameActionResultDto{ActionId=cmd.ActionId,ActionType=cmd.ActionType,
                    Succeeded=true,OrderResponse="Valid",PostOrderResponse="Valid",OrderType="OrderEnqueueTechnology"});
            },_=>Task.FromResult<EmpireCompleteHumanView?>(observations[received++]),default).GetAwaiter().GetResult();
            Assert(outcome.Succeeded==valid && sent==1 && received==observations.Length &&
                outcome.AuditedActions.Count==1 && !string.IsNullOrWhiteSpace(outcome.AuditedActions[0].Res.VerificationMessage) &&
                (valid || outcome.ErrorCode=="PendingOrUnverified"),"Unverified sequence or repeated command. "+outcome.Feedback);
            return outcome;
        }
        Run("ResearchFrame17. Two T92 additions can be published before the frame advances without resending",()=>
        {
            var a=Read(At(10,first),second,"add",true,At(10,first,second),At(11,first,second));
            var b=Read(a.UpdatedView,third,"add",true,At(11,first,second),At(11,first,second,third),At(12,first,second,third));
            Assert(b.UpdatedView.Technology.Queue.Select(q=>q.DefinitionName).SequenceEqual(new[]{first,second,third}) &&
                b.AuditedActions.Single().Res.VerificationMessage.Contains("Observations=3"),"Dropped the head or invented a later queue.");
        });
        Run("ResearchFrame17. Same-frame observations alone never complete a research order",()=>
        {
            Read(At(10,first),second,"add",false,At(10,first,second),At(10,first,second),At(10,first,second));
            Read(At(10,first),second,"add",false,At(10,second,first));
            Read(At(10,first),second,"top",true,At(10,second,first),At(11,second,first));
        });
        Run("ResearchFrame17. A changing or rolled-back observation terminates verification immediately",()=>
        {
            Read(At(10,first),second,"add",false,At(10,first,second),At(11,first));
            Read(At(10,first),second,"add",false,At(10,first,second),At(11,first,second,"Other"));
            Read(At(10,first),second,"add",false,At(12,first),At(11,first,second));
            foreach(Action<EmpireCompleteHumanView> alter in new Action<EmpireCompleteHumanView>[]{
                v=>v.Meta.EmpireIndex=1,v=>v.Meta.LoadId+="b",v=>v.Meta.GameId+="b",v=>v.Meta.Turn++,
                v=>v.UnavailableSections.Add("Domain5.Technology")})
            {
                var observed=At(11,first,second);alter(observed);
                Read(At(10,first),second,"add",false,At(10,first,second),observed);
            }
        });
        Run("ResearchFrame17. A native prerequisite chain must still be proved again on the later frame",()=>
        {
            static EmpireCompleteHumanView Chain(int frame,bool queued)
            {
                var v=queued?At(frame,first,second,third):At(frame,first);
                var child=v.Technology.AllTechnologies.Single(x=>x.DefinitionName==third);
                child.State="LockedByTechnology";child.Prerequisites=[second];
                if(queued)v.Technology.QueueConstraints=[new(){Parent=second,Child=third}];
                return v;
            }
            var incomplete=Chain(11,true);incomplete.Technology.QueueConstraints=null;
            Read(Chain(10,false),third,"add",false,Chain(10,true),incomplete);
            Read(Chain(10,false),third,"add",true,Chain(10,true),Chain(11,true));
        });
        Run("ResearchFrame17. Science stock and a completed technology do not authenticate this order",()=>
        {
            var before=At(10,first);
            before.Technology.ResearchStockExact=4096;
            var completed=At(11,first);
            completed.Technology.AllTechnologies.Single(x=>x.DefinitionName==second).State="Completed";
            Read(before,second,"add",false,completed,completed,completed);
        });
    }

    private static void RunResearchMove20Tests(Action<string,Action> run)
    {
        // The T65 queue positions and selection are recorded. Status and link
        // agreement on the last returned frame are controlled test variables.
        const string parent="Technology_Era4_01",child="Technology_Era4_05",other="Technology_Era3_08";
        static EmpireCompleteHumanView At(int frame,string[]? order=null)
        {
            var v=ExplicitQueueView(frame);
            v.Meta.BridgeVersion=ArenaRelease.Current;v.Meta.EmpireIndex=2;v.Meta.Turn=65;
            v.Meta.SeatObservationSequence=frame;v.Meta.CapturedAtUtc=DateTimeOffset.UnixEpoch.AddMilliseconds(frame);
            v.Meta.NumberOfMajorEmpires=4;v.Meta.IsAlive=true;
            order??=["Technology_Era4_04",other,"Technology_Era3_06",parent,child,"Technology_Era4_02"];
            v.Technology=new(){QueueObserved=true,QueueViewerEmpireIndex=2,QueueSource=ResearchVisibility.Department,
                QueueConstraints=[new(){Parent=parent,Child=child}],
                Queue=order.Select((id,i)=>new QueuedTechnologyDto{QueueIndex=i,DefinitionName=id}).ToList(),
                AllTechnologies=order.Select(id=>new TechnologyNodeDto{DefinitionName=id,IsInQueue=true,
                    State=id==child?"LockedByTechnology":"Available",PrerequisiteSatisfied=id!=child,
                    Prerequisites=id==child?[other,parent]:[]}).ToList()};
            return v;
        }
        static Editor.QueuePlan Plan(EmpireCompleteHumanView from,int i=4,int j=3) =>
            Editor.MakeQueuePlan(from,"research",new(){{"op","move"},{"from",i.ToString()},{"to",j.ToString()}},true);
        static ToolProcessOutcome Apply(EmpireCompleteHumanView from,EmpireCompleteHumanView to,
            int i=4,int j=3,Action<GameActionResultDto>? edit=null)
        {
            int sent=0;
            var result=Editor.ExecuteSteps(from,Plan(from,i,j),(_,_)=>Task.CompletedTask,cmd=>
            {
                sent++;
                var ticket=new GameActionResultDto{ActionId=cmd.ActionId,ActionType=cmd.ActionType,Succeeded=true,
                    OrderType="OrderMoveTechnologyInQueue",OrderResponse="Valid",PostOrderResponse="Valid",PostOrderResponseValue=1};
                edit?.Invoke(ticket);
                return Task.FromResult(ticket);
            },_=>Task.FromResult<EmpireCompleteHumanView?>(to),default).GetAwaiter().GetResult();
            Assert(sent==1 && result.AuditedActions.Count==1,"The legal selection was blocked or submitted again.");
            return result;
        }
        static bool Pending(ToolProcessOutcome result)=>!result.Succeeded && result.ErrorCode=="PendingOrUnverified" &&
            result.AuditedActions[0].Res.OutcomeKind==OrderOutcomeKind.PendingOrUnverified;

        run("SR37 queue timeline checks the latest sample even when the first edit is provisional",()=>{
            foreach(int mode in new[]{0,1,2,3,4}){
                var a=At(9977);var intermediate=At(9978);intermediate.Meta.SandboxFrame=9977;
                var b=At(9980);
                if(mode==1)b.Meta.SeatObservationSequence=intermediate.Meta.SeatObservationSequence;
                if(mode==2)b.Meta.CapturedAtUtc=intermediate.Meta.CapturedAtUtc;
                if(mode==3)intermediate=a;
                if(mode==4)b.Meta.SeatObservationSequence=0;
                int reads=0,sends=0;
                var result=Editor.ExecuteSteps(a,Plan(a),(_,_)=>Task.CompletedTask,cmd=>{
                    sends++;
                    return Task.FromResult(new GameActionResultDto{ActionId=cmd.ActionId,ActionType=cmd.ActionType,Succeeded=true,
                        OrderType="OrderMoveTechnologyInQueue",OrderResponse="Valid",PostOrderResponse="Valid",PostOrderResponseValue=1});
                },_=>Task.FromResult<EmpireCompleteHumanView?>(++reads==1?intermediate:b),default).GetAwaiter().GetResult();
                Assert(sends==1 && reads==2 && (mode is 0 or 3?result.Succeeded:Pending(result)),"clock "+mode);
            }
        });
        run("SR37 queue timeline ignores a conflicting replay and preserves the most recent proven positions",()=>{
            var a=At(9977);var valid=At(9980);var stale=At(9980,["Technology_Era4_04",other,parent,child,"Technology_Era3_06","Technology_Era4_02"]);
            int reads=0;int sent=0;
            var outcome=Editor.ExecuteSteps(a,Plan(a,4,2),(_,_)=>Task.CompletedTask,cmd=>{
                sent++;
                return Task.FromResult(new GameActionResultDto{ActionId=cmd.ActionId,ActionType=cmd.ActionType,Succeeded=true,
                    OrderType="OrderMoveTechnologyInQueue",OrderResponse="Valid",PostOrderResponse="Valid",PostOrderResponseValue=1});
            },_=>Task.FromResult<EmpireCompleteHumanView?>(++reads==1?valid:stale),default).GetAwaiter().GetResult();
            Assert(sent==1 && reads>1 && Pending(outcome) && ReferenceEquals(outcome.UpdatedView,valid) &&
                outcome.Feedback.Contains("F9977 [4] and F9980 [4]") && !outcome.Feedback.Contains("Confirmed move_technology"),
                "A duplicate publication changed the proven queue");
        });
        run("SR37 queue timeline withholds the command or stops the batch on unbound time",()=>{
            foreach(int mode in new[]{0,1,2,3,4,5}){
                var a=At(9977);var z=At(9980);var plan=Plan(a);int sent=0;
                if(mode==0)a.Meta.CapturedAtUtc=default;
                if(mode==1)a.Meta.SeatObservationSequence=null;
                if(mode==2)z.Meta.CapturedAtUtc=default;
                if(mode==3)z.Meta.SeatObservationSequence=null;
                if(mode==4)z.Meta.CapturedAtUtc=a.Meta.CapturedAtUtc.AddTicks(-1);
                if(mode==5)z.Meta.SeatObservationSequence=a.Meta.SeatObservationSequence-1;
                var result=Editor.ExecuteSteps(a,plan,(_,_)=>Task.CompletedTask,cmd=>{
                    sent++;
                    return Task.FromResult(new GameActionResultDto{ActionId=cmd.ActionId,ActionType=cmd.ActionType,Succeeded=true,
                        OrderType="OrderMoveTechnologyInQueue",OrderResponse="Valid",PostOrderResponse="Valid",PostOrderResponseValue=1});
                },_=>Task.FromResult<EmpireCompleteHumanView?>(z),default).GetAwaiter().GetResult();
                Assert(!result.Succeeded && (mode<2?sent==0 && result.AuditedActions.Count==0:
                    sent==1 && Pending(result)) && !result.Feedback.Contains("Both reads link"),"missing stamp "+mode);
            }
        });
        run("SR37 linked research receipts distinguish an adjusted slot from unchanged order",()=>{
            const string next="Technology_Era5_08";
            EmpireCompleteHumanView Linked(int frame,string[] order){
                var v=At(frame,order);v.Meta.EmpireGuid=200;
                var node=v.Technology.AllTechnologies.Single(x=>x.DefinitionName==next);
                node.State="LockedByTechnology";node.PrerequisiteSatisfied=false;node.Prerequisites=[child];
                v.Technology.QueueConstraints.Add(new(){Parent=child,Child=next});
                return v;
            }
            string[] Names(int n,int start){
                var names=Enumerable.Range(1,n).Select(i=>"Technology_Test_"+i).ToArray();
                names[start]=parent;names[start+1]=child;names[start+2]=next;names[^1]=other;
                return names;
            }
            var prior=Names(18,8);
            string[] changed=[..prior[..2],parent,child,..prior[2..8],..prior[10..]];
            var moved=Apply(Linked(75,prior),Linked(78,changed),9,2);
            var same=Names(17,1);
            var stayed=Apply(Linked(200,same),Linked(203,same),2,1);
            void Exact(ToolProcessOutcome result,string summary,string reading){
                string ticket=result.AuditedActions.Single().Res.VerificationMessage!;
                Assert(result.Succeeded && result.AuditedActions.Single().Res.OutcomeKind==OrderOutcomeKind.Applied &&
                    result.Feedback.StartsWith("SUCCESS Research order accepted. "+summary+
                        " Attempted 1/1. Matched replies 1.\n"+ticket+"\n",StringComparison.Ordinal) &&
                    ticket.Contains(reading,StringComparison.Ordinal) && ticket.Contains("Both reads link",StringComparison.Ordinal) &&
                    result.Feedback.Contains("Live Research Queue",StringComparison.Ordinal) &&
                    !result.Feedback.Contains("Queue edits confirmed.",StringComparison.Ordinal),"constrained heading or receipt drift");
            }
            Exact(moved,"Queue order changed. Requested slot [2], actual [3].",
                "Requested "+child+" [9] to [2]. Observed at F75 [9] and F78 [3].");
            Exact(stayed,"Queue order unchanged. Requested slot [1], actual [2].",
                "Requested "+child+" [2] to [1]. Observed at F200 [2] and F203 [2].");
            Assert(stayed.Feedback.Contains("OK (no-op: dependency constraint",StringComparison.Ordinal),"lost no-op proof");
        });
        run("SR37 research receipts do not infer a constrained result from a request alone",()=>{
            const string cue="Research order accepted.";
            EmpireCompleteHumanView Read(int frame,string[]? order=null){
                var v=At(frame,order);v.Meta.EmpireGuid=200;return v;
            }
            var normal=Apply(Read(21),Read(23,[other,"Technology_Era4_04","Technology_Era3_06",parent,child,"Technology_Era4_02"]),0,1);
            Assert(normal.Succeeded && normal.Feedback.StartsWith("SUCCESS Queue edits confirmed.",StringComparison.Ordinal) &&
                !normal.Feedback.Contains(cue,StringComparison.Ordinal),"exact move changed");
            foreach(Action<EmpireCompleteHumanView> alter in new Action<EmpireCompleteHumanView>[]{
                v=>v.Meta.LoadId="other",v=>v.Meta.EmpireIndex=3,v=>v.Meta.EmpireGuid=201,
                v=>v.Meta.SeatObservationSequence=21,v=>v.Meta.CapturedAtUtc=DateTimeOffset.UnixEpoch,
                v=>v.Technology.QueueSource=ResearchVisibility.Ai,v=>v.Technology.QueueViewerEmpireIndex=3,
                v=>v.Technology.QueueConstraints.Clear(),v=>v.Technology.QueueConstraints.Add(v.Technology.QueueConstraints[0]),
                v=>v.Technology.AllTechnologies.Single(n=>n.DefinitionName==child).PrerequisiteSatisfied=true}){
                var after=Read(23);alter(after);
                Assert(!Apply(Read(21),after).Feedback.Contains(cue,StringComparison.Ordinal),"unbound constrained claim");
            }
            var wrong=Apply(Read(21),Read(23),4,2);
            var bad=Apply(Read(21),Read(23),edit:x=>x.PostOrderResponseValue=0);
            Assert(Pending(wrong) && Pending(bad) && !wrong.Feedback.Contains(cue,StringComparison.Ordinal) &&
                !bad.Feedback.Contains(cue,StringComparison.Ordinal),"predicted move or invalid receipt became accepted");
        });
        run("Research275 conflicting owner cannot establish exact, adjusted or unchanged order",()=>{
            const string a="Technology_Era4_04",b="Technology_Era3_06",d="Technology_Era4_02";
            const string x="Technology_Era4_07",y="Technology_Era4_08",z="Technology_Era4_09";
            void Pair(int i,int j,string[]? start,string[]? finish){
                var from=At(66,start);from.Meta.EmpireGuid=200;
                var own=At(69,finish);own.Meta.EmpireGuid=200;
                var otherView=At(69,finish);otherView.Meta.EmpireGuid=201;
                var good=Apply(from,own,i,j);
                var cmd=good.AuditedActions.Single().Cmd;
                Assert(good.Succeeded && Editor.MatchesQueueEdit(from,own,[cmd],true) &&
                    Editor.ObservedResearchMove(from,own,cmd)!=null,"Control move missing");
                var o=Apply(from,otherView,i,j);
                var ticket=o.AuditedActions.Single().Res;
                Assert(Pending(o) && ReferenceEquals(o.UpdatedView,from) &&
                    ticket is {Succeeded:true,IsTimeout:false,OrderType:"OrderMoveTechnologyInQueue",OrderResponse:"Valid",
                        PostOrderResponse:"Valid",PostOrderResponseValue:1} &&
                    OrderAudit.Kind(ticket)==OrderAudit.Pending && OrderAudit.VerifiedActions([ticket])==0 &&
                    !Editor.MatchesQueueEdit(from,otherView,[cmd],true) && Editor.ObservedResearchMove(from,otherView,cmd)==null,
                    "Conflicting owner verified an edit or destroyed its valid ticket");
                Assert(o.Feedback.Contains("Do not resubmit.") && !o.Feedback.Contains("verify before retrying") &&
                    !o.Feedback.Contains("Confirmed move_technology") && !o.Feedback.Contains("Both reads link") &&
                    !o.Feedback.Contains("Live Research Queue") && !o.Feedback.Contains("OK (no-op") &&
                    !o.Feedback.Contains("Observed at F") && !o.Feedback.Contains("No order was posted"),
                    "Unbound positions, no-op or retry instruction disclosed");
                Assert(PlayerOrderObservation.Capture(2,65,from,o) is {Returned:null,ReturnedFrame:null} &&
                    PlayerOrderObservation.Capture(2,65,from,good with{UpdatedView=otherView})==null,
                    "A different owner's queue entered the operator journal");
            }
            Pair(6,2,[a,other,b,parent,child,d,x,y,z],[a,other,x,b,parent,child,d,y,z]);
            Pair(0,1,null,[other,a,b,parent,child,d]);
            Pair(4,2,null,[a,other,parent,child,b,d]);
            Pair(4,3,null,null);
        });
        run("Research275 owner mismatch stops at first conflict on cached, provisional and uncertain reads",()=>{
            foreach(int mode in new[]{0,1,2,3,4}){
                var from=At(66);from.Meta.EmpireGuid=200;
                var mid=At(mode>=2?69:mode==0?66:67);if(mode<2)mid.Meta.SandboxFrame=66;
                mid.Meta.EmpireGuid=mode==1?200UL:201UL;
                var last=At(69);last.Meta.EmpireGuid=mode==1?201UL:200UL;
                int reads=0,sends=0;
                var stages=new List<string>();
                var result=Editor.ExecuteSteps(from,Plan(from),(_,_)=>Task.CompletedTask,cmd=>{
                    sends++;
                    if(mode==2)throw new System.IO.IOException("Synthetic uncertainty");
                    return Task.FromResult(new GameActionResultDto{ActionId=mode==3?"wrong":cmd.ActionId,ActionType=cmd.ActionType,
                        Succeeded=mode!=4,IsTimeout=mode==4,OrderType="OrderMoveTechnologyInQueue",OrderResponse="Valid",
                        PostOrderResponse="Valid",PostOrderResponseValue=1});
                },(_,_)=>Task.FromResult<EmpireCompleteHumanView?>(++reads==1?mid:last),default,
                    recordView:(stage,_,v,_)=>stages.Add(ReferenceEquals(v,from)?stage:"foreign")).GetAwaiter().GetResult();
                Assert(sends==1 && reads==(mode==1?2:1) && Pending(result) && ReferenceEquals(from,result.UpdatedView) &&
                    stages.SequenceEqual(new[]{"pre_action","post_pending"}),"Cached or uncertain owner conflict "+mode);
            }
        });
        run("Research275 zero IDs, legacy protocols and turn transitions preserve prior scope",()=>{
            foreach(var (a,b) in new[]{(0UL,0UL),(0UL,201UL),(200UL,0UL),(200UL,200UL)}){
                var before=At(66);before.Meta.EmpireGuid=a;
                var after=At(69);after.Meta.EmpireGuid=b;
                var result=Apply(before,after);
                Assert(result.Succeeded && ReferenceEquals(result.UpdatedView,after) &&
                    result.Feedback.Contains("Research order accepted.")==(a==200 && b==200),"Unknown owner compatibility");
            }
            var prior=At(66);var next=At(69);
            prior.Meta.EmpireGuid=9007199254740992UL;next.Meta.EmpireGuid=9007199254740993UL;
            foreach(string version in new[]{"0.6.16","0.6.17","0.6.19","0.6.20"}){
                prior.Meta.BridgeVersion=next.Meta.BridgeVersion=version;
                Assert(PlayerViewBoundary.SameFrameScope(prior,next)==(version=="0.6.16"),"Version or ulong identity");
            }
            next.Meta.Turn++;
            Assert(PlayerViewBoundary.NextTurnAfterReady(prior,next,2,65,true) && !PlayerViewBoundary.SameFrameScope(prior,next),
                "A clean next turn was reclassified");
            next.Meta.Turn--;next.Meta.IsAlive=false;
            Assert(PlayerViewBoundary.SameFrameScope(prior,next),"Control loss was reclassified");
            next.Meta.IsAlive=true;next.Meta.LoadId="other";
            Assert(!PlayerViewBoundary.SameFrameScope(prior,next),"Another load was accepted");
        });
        run("Research275 session rejects the same mismatch twice without merging or replaying the order",()=>{
            // Local HttpMessageHandler only. Use the first supported live protocol.
            EmpireCompleteHumanView Shot(int f,ulong owner){
                var v=TacticalView(2);v.Military.ActiveBattles.Clear();
                v.Meta.SandboxFrame=f;v.Meta.EmpireGuid=owner;v.Meta.IsAlive=true;
                v.Meta.SeatObservationSequence=f;v.Meta.CapturedAtUtc=DateTimeOffset.UnixEpoch.AddSeconds(f);
                v.Technology=At(f).Technology;
                v.Technology.ResearchStockSource=ResearchVisibility.Department+".CurrentResourceStock";
                PlayerViewBoundary.Check(v,2,v.Meta.GameId,v.Meta.Turn);
                return v;
            }
            var input=Shot(66,200);var wire=new ScriptedObservations();
            wire.Add(new GameActionBatchResponse{EmpireIndex=2,Turn=input.Meta.Turn,TotalCommands=1,SucceededCount=1,
                Results=[new GameActionResultDto{ActionId="scope_0",ActionType="move_technology",Succeeded=true,
                    OrderType="OrderMoveTechnologyInQueue",OrderResponse="Valid",PostOrderResponse="Valid",PostOrderResponseValue=1}]});
            wire.Add(Shot(69,201));wire.Add(Shot(70,201));wire.Add(Shot(71,200));
            using var bridge=new BridgeApiClient(new HttpClient(wire){BaseAddress=new Uri("http://test.invalid")});
            bridge.BindLiveMatch(new(){IsInGame=true,PluginVersion=input.Meta.BridgeVersion,GameId=input.Meta.GameId,LoadId=input.Meta.LoadId});
            bridge.BindPlayerTurn(input.Meta.Turn);
            var marker=new Dictionary<int,(int,int)>{{2,(1,7)}};
            var ctx=new ToolSessionContext(input.Meta.Turn,2,new ArenaMatchConfig(),bridge,null!,null!,marker);
            var outcome=new Editor().ExecuteAsync(ctx,new(){Id="scope",Name="research_queue"},TurnToolCatalog.AllSpecs["research_queue"],
                new(){{"op","move"},{"from","4"},{"to","3"}},input,default).GetAwaiter().GetResult();
            bool fresh=true;
            var (finished,retained,changed)=EmpireTurnToolSession.FinalizeSequentialToolView(ctx,false,input,outcome,ref fresh);
            Assert(Pending(finished) && !changed && !fresh && ctx.LastRefreshFailed && ctx.NeedsFreshViewBeforeNextMutation &&
                ReferenceEquals(retained,input) && ReferenceEquals(ctx.PublicFameEraStars,marker) &&
                finished.AuditedActions.Single().Res is {Succeeded:true,PostOrderResponseValue:1} &&
                finished.Feedback.Contains("Do not resubmit.") && wire.Requests.Count==2,"Conflict merged or ticket lost");
            EmpireCompleteHumanView Read()=>ctx.RefreshViewAfterMutationAsync(retained,true,false,default,0).GetAwaiter().GetResult();
            Assert(ReferenceEquals(Read(),input) && ctx.LastRefreshFailed && ctx.NeedsFreshViewBeforeNextMutation &&
                ReferenceEquals(ctx.PublicFameEraStars,marker),"Next group adopted the same conflict");
            var recovered=Read();
            Assert(recovered.Meta.SandboxFrame==71 && recovered.Meta.EmpireGuid==200 && !ctx.LastRefreshFailed &&
                !ctx.NeedsFreshViewBeforeNextMutation && wire.Requests.Count==4 && wire.Requests.Count(x=>x.StartsWith("POST "))==1 &&
                wire.Requests.Count(x=>x.StartsWith("GET "))==3 && Pending(finished),"Read recovery repeated or credited an old edit");
        });
        run("Research275 live scope also guards ordinary movement evidence",()=>{
            var start=FieldView();var finish=FieldView();finish.Meta.SandboxFrame++;
            start.Meta.IsAlive=finish.Meta.IsAlive=true;start.Meta.EmpireGuid=finish.Meta.EmpireGuid=200;
            var cmd=new GameActionCommandDto{ActionId="owner",ActionType="move_army",Parameters=new(){{"armyGuid","33"},{"tileIndex","2"}}};
            var ticket=new GameActionResultDto{ActionId=cmd.ActionId,ActionType=cmd.ActionType,Succeeded=true,
                OrderType="OrderGoTo",OrderResponse="Valid",PostOrderResponse="Valid",PostOrderResponseValue=1};
            var army=finish.Military.OwnArmies.Single(x=>x.ArmyGuid==33);
            army.TileIndex=2;army.Column=2;army.Row=0;
            OrderOutcomeKind Verify()=>SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1,cmd,ticket,start,finish).Outcome;
            Assert(Verify()==OrderOutcomeKind.Applied,"Control move missing");
            finish.Meta.EmpireGuid=201;
            Assert(Verify()==OrderOutcomeKind.PendingOrUnverified,"Another owner's position satisfied a move");
        });
        run("Research20 dependency-constrained unchanged queue verifies as no-op in 1 observation with two real positions and one observed constraint",()=>
        {
            var a=At(9977);var z=At(9980);
            string key=QueueIdentity.For(a,null);
            var outcome=Apply(a,z);
            Assert(outcome.Succeeded && outcome.AuditedActions[0].Res.OutcomeKind==OrderOutcomeKind.Applied &&
                outcome.UpdatedView==z && outcome.Feedback.Contains("OK (no-op: dependency constraint kept "+parent+" ahead of "+child+")") &&
                outcome.Feedback.Contains("Observations=1") && outcome.Feedback.Contains(child+" [4] to [3]") &&
                outcome.Feedback.Contains("F9977 [4] and F9980 [4]") &&
                outcome.Feedback.Contains("parent "+parent+" [3] to [3]") &&
                outcome.Feedback.Contains("child "+child+" [4] to [4]") &&
                !outcome.Feedback.Contains("Mismatched slot") && !outcome.Feedback.Contains(key) &&
                !outcome.Feedback.Contains(QueueIdentity.Field),"Dependency pull-back no-op was not cleanly verified.");
            var back=Apply(a,z,3,4);
            Assert(back.Succeeded && back.AuditedActions[0].Res.OutcomeKind==OrderOutcomeKind.Applied &&
                back.Feedback.Contains("OK (no-op: dependency constraint kept "+parent+" ahead of "+child+")") &&
                back.Feedback.Contains("Observations=1") && back.Feedback.Contains("parent "+parent) &&
                back.Feedback.Contains("F9977 [3] and F9980 [3]"),"Parent crossing a child no-op has no verified receipt.");
            var journal=PlayerOrderObservation.Capture(2,65,a,outcome)!;
            Assert(journal.InputFrame==9977 && journal.ReturnedFrame==9980,"Unbound observation frame.");
            foreach (var state in new[]{journal.Input,journal.Returned!.Value})
            {
                var row=state.GetProperty("Selections")[0];
                var link=row.GetProperty("QueueConstraints")[0];
                Assert(link.GetProperty("Child").GetString()==child && link.GetProperty("Parent").GetString()==parent &&
                    row.GetProperty("QueueObserved").GetBoolean() && row.GetProperty("QueueViewerEmpireIndex").GetInt32()==2 &&
                    row.GetProperty("Queue").GetArrayLength()==6 &&
                    !row.GetRawText().Contains(QueueIdentity.Field) && !row.GetRawText().Contains("Links|"),
                    "The operator lost the native edge or received an opaque request binding.");
            }
        });
        run("Research20 native linked movement reports the actual position after a grouped advance",()=>
        {
            var a=At(9971);
            var z=At(9974,["Technology_Era4_04",other,parent,child,"Technology_Era3_06","Technology_Era4_02"]);
            var outcome=Apply(a,z,4,2);
            Assert(outcome.Succeeded && outcome.AuditedActions[0].Res.OutcomeKind==OrderOutcomeKind.Applied &&
                outcome.Feedback.Contains(child+" [4] to [2]") && outcome.Feedback.Contains("F9971 [4] and F9974 [3]") &&
                outcome.Feedback.Contains("parent "+parent+" [3] to [2]") &&
                outcome.Feedback.Contains("child "+child+" [4] to [3]"),"Reported destination substituted for actual slot.");
            foreach(Action<GameActionResultDto> edit in new Action<GameActionResultDto>[]{
                x=>x.PostOrderResponseValue=0,x=>x.FailureCode="Rejected",x=>x.EngineFailureFlags=["Failed"],
                x=>x.OrderType="OrderEnqueueTechnology",x=>x.IsTimeout=true})
            {
                var failed=Apply(a,z,4,2,edit);
                Assert(Pending(failed) && !failed.Feedback.Contains("Both reads link"),"Contradictory ticket authorized evidence.");
            }
        });
        run("Research20 queue identity, same load, newer frame and observed links are mandatory",()=>
        {
            var a=At(9977);var cmd=Plan(a).Orders.Single();
            foreach(Action<EmpireCompleteHumanView> alter in new Action<EmpireCompleteHumanView>[]{
                z=>z.Meta.SandboxFrame=9977,z=>z.Meta.LoadId="other",z=>z.Meta.GameId="other",z=>z.Meta.Turn++,
                z=>z.Meta.EmpireIndex=1,z=>z.Meta.BridgeVersion="0.6.17",z=>z.Meta.WorldSeed=1,z=>z.Meta.IsAlive=false,
                z=>z.UnavailableSections.Add("Domain5.Technology"),z=>z.Technology.QueueViewerEmpireIndex=1,
                z=>z.Technology.QueueObserved=false,z=>z.Technology.QueueSource=ResearchVisibility.Ai,
                z=>z.Technology.QueueConstraints=null,z=>z.Technology.QueueConstraints.Clear(),
                z=>z.Technology.QueueConstraints.Add(new(){Parent=parent,Child=child}),
                z=>z.Technology.QueueConstraints.Add(new(){Parent=other,Child=child}),
                z=>z.Technology.QueueConstraints[0].Parent=child,z=>z.Technology.QueueConstraints[0].Parent=other,
                z=>z.Technology.Queue[4].QueueIndex=3,z=>z.Technology.Queue[3].DefinitionName=child,
                z=>z.Technology.AllTechnologies.Add(new(){DefinitionName=parent,IsInQueue=true}),
                z=>z.Technology.AllTechnologies.Add(new(){DefinitionName="stale",IsInQueue=true}),
                z=>z.Technology.AllTechnologies[3].State="Completed",z=>z.Technology.AllTechnologies[4].IsInQueue=false})
            {
                var bad=At(9980);alter(bad);
                var outcome=Apply(a,bad);
                Assert(Pending(outcome) && !outcome.Feedback.Contains("Both reads link") &&
                    Editor.ObservedResearchMove(a,bad,cmd)==null,"Invalid frame or changed link became a confirmation.");
            }
            cmd.Parameters[QueueIdentity.Field]="different";
            Assert(Editor.ObservedResearchMove(a,At(9980),cmd)==null,"Stale private selection.");
            var otherLoad=At(9980);otherLoad.Meta.LoadId="other";
            var actual=Apply(a,At(9980));
            Assert(PlayerOrderObservation.Capture(2,65,a,actual with{UpdatedView=otherLoad})==null,
                "A different load was recorded as this order's return.");
        });
        run("Research20 private selection bindings are absent from rejection feedback and pending queues",()=>
        {
            var a=At(9977);var z=At(9980);string id=QueueIdentity.For(a,null);
            var status=Apply(a,z,edit:x=>{x.Succeeded=false;x.OrderResponse="Invalid";x.Message="input "+id;});
            Assert(!status.Succeeded && !status.Feedback.Contains(id) && !status.Feedback.Contains(QueueIdentity.Field),
                "An engine error echoed the private authorization.");
            status=Apply(a,z,edit:x=>{x.Succeeded=false;x.OrderResponse="Invalid";x.Message="external rejection";});
            Assert(!status.Succeeded && status.Feedback.Contains("external rejection") &&
                !status.Feedback.Contains("Uncompleted prerequisite"),"Lost native feedback or invented a failure cause.");
            var ok=Apply(a,z);
            z.Technology.QueueConstraints.Add(new(){Parent=parent,Child=child});
            var j=PlayerOrderObservation.Capture(2,65,a,ok)!;
            Assert(j.Returned!.Value.GetProperty("Selections")[0].ValueKind==System.Text.Json.JsonValueKind.Null,
                "Conflicting constraints were copied to an operator observation.");
        });
        run("Research20 stays factual when links are absent, ambiguous or contradicted by the tree",()=>
        {
            foreach(Action<EmpireCompleteHumanView> change in new Action<EmpireCompleteHumanView>[]{
                x=>x.Technology.QueueConstraints.Clear(),
                x=>x.Technology.AllTechnologies[4].State="Available",
                x=>x.Technology.AllTechnologies[4].PrerequisiteSatisfied=true,
                x=>x.Technology.AllTechnologies[4].PrerequisiteSatisfied=null,
                x=>x.Technology.AllTechnologies[4].Prerequisites=[other]})
            {
                var a=At(9977);var z=At(9980);change(a);change(z);
                var result=Apply(a,z);
                Assert(Pending(result) && !result.Feedback.Contains("Both reads link") &&
                    result.Feedback.Contains("F9977 [4] and F9980 [4]"),"Unsupported cause filled from the technology tree.");
            }
            var x=At(9977);var y=At(9980);
            foreach(var v in new[]{x,y})v.Technology.QueueConstraints.Add(new(){Parent=parent,Child="Technology_Era4_02"});
            var ambiguous=Apply(x,y,3,5);
            Assert(Pending(ambiguous) && !ambiguous.Feedback.Contains("Both reads link"),
                "One of several crossed links was silently selected.");
        });
    }
}
