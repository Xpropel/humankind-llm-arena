using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;
using HumankindArena.PlayerScope;
using Editor=HumankindArena.Orchestrator.Tools.EditableQueueToolHandler;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunResearchRefresh273(Action<string,Action> run)
    {
        const string cue="Research queue not refreshed. Recheck view_panel(tab=\"research\") for current zero-based indices before editing.";
        const string selection="SelectionUnconfirmed";
        const string left="Technology_Era4_01",right="Technology_Era4_02",extra="Technology_Era4_03";
        string[] ops=["move","remove"];
        var reasons=new[]{"SnapshotBusy","SnapshotUnavailable","PlayerTurnUnavailable","DispatchExpired","DispatchCheckFailed"};
        EmpireCompleteHumanView Snapshot(int f,params string[] order)
        {
            var v=ExplicitQueueView(f);
            v.Meta.BridgeVersion="0.6.20";v.Meta.EmpireIndex=1;v.Meta.EmpireGuid=111;
            v.Meta.Turn=51;v.Meta.NumberOfMajorEmpires=4;v.Meta.IsAlive=true;v.Meta.WorldSeed=null;
            v.Meta.SeatObservationSequence=f;v.Meta.CapturedAtUtc=DateTimeOffset.UnixEpoch.AddSeconds(f);
            v.Technology=new(){QueueObserved=true,QueueViewerEmpireIndex=1,QueueSource=ResearchVisibility.Department,
                QueueConstraints=[],Queue=order.Select((id,i)=>new QueuedTechnologyDto{QueueIndex=i,DefinitionName=id,
                    CostExact=100m,InvestedScienceExact=0m}).ToList(),
                AllTechnologies=new[]{left,right,extra}.Select(id=>new TechnologyNodeDto{DefinitionName=id,
                    IsInQueue=order.Contains(id),State="Available",PrerequisiteSatisfied=true}).ToList()};
            return v;
        }
        ToolProcessOutcome Replay(EmpireCompleteHumanView start,string op,string? refusal,string stage,
            EmpireCompleteHumanView? after=null,Action<GameActionResultDto>? mutate=null)
        {
            var args=new Dictionary<string,string>{{"op",op}};
            if(op=="move"){args.Add("from","0");args.Add("to","1");}
            else if(op=="remove")args.Add("index","0");
            else args.Add("tech",extra);
            var plan=Editor.MakeQueuePlan(start,"refresh",args,true);
            var cmd=plan.Orders.Single();
            int checks=0,sends=0,reads=0;
            var stages=new List<string>();
            var ticket=new GameActionResultDto{ActionId=cmd.ActionId,ActionType=cmd.ActionType};
            if(refusal==null){
                ticket.Succeeded=true;ticket.OrderType=Editor.NativeQueueOrder(cmd.ActionType)!;
                ticket.PostOrderResponse=ticket.OrderResponse="Valid";ticket.PostOrderResponseValue=1;
            }else{
                ticket.OrderResponse=refusal;
                ticket.Message=refusal+". No order sent. Refresh the relevant player panel before deciding.";
                if(refusal=="DispatchExpired")ticket.Message+=" DispatchStage=ReviewReturned, reviewAdmissionMs=3, limitMs=2500.";
            }
            mutate?.Invoke(ticket);
            var result=Editor.ExecuteSteps(start,plan,(_,_)=>{checks++;return Task.CompletedTask;},
                c=>{sends++;Assert(ReferenceEquals(cmd,c),"Selection changed");return Task.FromResult(ticket);},
                (_,_)=>{reads++;return Task.FromResult(after);},default,
                recordView:(s,_,_,_)=>stages.Add(s)).GetAwaiter().GetResult();
            Assert(checks==1 && sends==1 && reads==(after==null?0:1) && ReferenceEquals(result.UpdatedView,after??start) &&
                stages.SequenceEqual(new[]{"pre_action",stage}) && result.AuditedActions.Count==1 &&
                ReferenceEquals(result.AuditedActions.Single().Cmd,cmd) && cmd.ActionId=="refresh_0",
                "An edit changed order, dispatch, receipt or observation counts");
            Assert(!result.Feedback.Contains(QueueIdentity.Field) && !result.Feedback.Contains(QueueIdentity.For(start,null)!),
                "Selection binding exposed");
            return result;
        }

        run("Receipt278 foreign action ID or type cannot count as a reply even if the next list agrees",()=>{
            foreach(string op in ops)foreach(bool wrongId in new[]{false,true}){
                var a=Snapshot(70,left,right);
                var b=op=="move"?Snapshot(73,right,left):Snapshot(73,right);
                var o=Replay(a,op,null,"post_pending",b,r=>{
                    if(wrongId)r.ActionId="foreign-marker";else r.ActionType="enqueue_technology";
                    r.Message="foreign-marker";
                });
                var (cmd,ticket)=o.AuditedActions.Single();
                Assert(Editor.MatchesQueueEdit(a,b,[cmd],true) && !o.Succeeded && o.ErrorCode==OrderAudit.Pending &&
                    ticket.ActionId==cmd.ActionId && ticket.ActionType==cmd.ActionType &&
                    ticket.OrderResponse=="MismatchedResponse" && OrderAudit.Kind(ticket)==OrderAudit.Pending &&
                    OrderAudit.VerifiedActions([ticket])==0 && !o.Feedback.Contains("foreign-marker") &&
                    o.Feedback.Contains("Attempted 1/1. Matched replies 0.") && o.Feedback.Contains("(attempted)") &&
                    !o.Feedback.Contains("(submitted)") && !o.Feedback.Contains("verify before retrying") &&
                    !o.Feedback.Contains("No order was posted"),"A placeholder or a coincidental edit became a receipt");
            }
        });
        run("Receipt278 matching refusals, timeouts, unverified native replies and successes still count once",()=>{
            var denied=Replay(Snapshot(70,left,right),"move",selection,"post_reject");
            var timeout=Replay(Snapshot(70,left,right),"move","Timeout","post_pending",Snapshot(73,right,left),r=>r.IsTimeout=true);
            var uncertain=Replay(Snapshot(70,left,right),"move",null,"post_pending",mutate:r=>r.PostOrderResponseValue=0);
            var applied=Replay(Snapshot(70,left,right),"move",null,"post_accept",Snapshot(73,right,left));
            foreach(var o in new[]{denied,timeout,uncertain,applied})
                Assert(o.Feedback.Contains("Attempted 1/1. Matched replies 1.") && !o.Feedback.Contains("no matching reply"),
                    "A matched reply was lost");
            string Kind(ToolProcessOutcome o)=>OrderAudit.Kind(o.AuditedActions.Single().Res);
            Assert(Kind(denied)==OrderAudit.Rejected && denied.Feedback.Contains("(not posted)") &&
                Kind(timeout)==OrderAudit.Pending && Kind(uncertain)==OrderAudit.Pending &&
                Kind(applied)==OrderAudit.Applied && applied.Succeeded,"Reply count overrode ticket status");
        });
        run("Receipt278 one confirmed, one missing, one untouched, with no replay or final-batch credit",()=>{
            foreach(Exception loss in new Exception[]{new System.IO.InvalidDataException("private-marker"),
                new System.Net.Http.HttpRequestException("private-marker"),new OperationCanceledException("private-marker")}){
                var start=Snapshot(70);
                string techs=System.Text.Json.JsonSerializer.Serialize(new[]{left,right,extra});
                var plan=Editor.MakeQueuePlan(start,"batch",new(){{"op","add"},{"techs",techs}},true);
                int attempts=0,reads=0;
                var stages=new List<string>();
                var o=Editor.ExecuteSteps(start,plan,(v,c)=>{
                    Editor.ValidateResearchAddStep(v,c.Parameters["technologyName"]);return Task.CompletedTask;
                },cmd=>{
                    if(++attempts>1)return Task.FromException<GameActionResultDto>(loss);
                    return Task.FromResult(new GameActionResultDto{ActionId=cmd.ActionId,ActionType=cmd.ActionType,
                        OrderType="OrderEnqueueTechnology",Succeeded=true,OrderResponse="Valid",
                        PostOrderResponse="Valid",PostOrderResponseValue=1});
                },(_,_)=>Task.FromResult<EmpireCompleteHumanView?>(++reads==1?Snapshot(73,left):Snapshot(76,left,right)),
                    default,recordView:(s,_,_,_)=>stages.Add(s)).GetAwaiter().GetResult();
                var rows=o.AuditedActions;
                Assert(attempts==2 && reads==2 && stages.SequenceEqual(new[]{"pre_action","post_accept","pre_action","post_pending"}) &&
                    !o.Succeeded && o.ErrorCode==OrderAudit.Pending && rows.Count==2 &&
                    OrderAudit.Kind(rows[0].Res)==OrderAudit.Applied && OrderAudit.Kind(rows[1].Res)==OrderAudit.Pending &&
                    rows[1].Res.OrderResponse=="NoResponse" && rows[1].Res.ActionId==plan.Orders[1].ActionId &&
                    rows[1].Res.VerificationMessage=="No bound reply for the latest submission. Do not retry automatically." &&
                    OrderAudit.VerifiedActions(rows.Select(x=>x.Res))==1,"Missing reply lost the earlier action or replayed an order");
                string body=o.Feedback;
                const string warn="Item 2/3 has no matching reply. Game acceptance is unknown. Do not resubmit.";
                Assert(body.StartsWith("WARNING [PendingOrUnverified] "+warn,StringComparison.Ordinal) &&
                    body.Contains("Attempted 2/3. Matched replies 1.") && body.Contains("Confirmed item 1 (1/3).") &&
                    body.Contains($"Stopped at item 2/3 {right} (attempted)") && body.Contains("Item 3 not submitted.") &&
                    body.Contains($"[Applied]=[{left}]") && body.Contains($"[Pending/unverified]=[{right}]") &&
                    body.Contains($"[Unsubmitted remaining]=[{extra}]") && !body.Contains("private-marker") &&
                    !body.Contains("submitted item(s)") && !body.Contains("verify before retrying"),"Incorrect partial receipt");
                var carry=new FinalBatchObservations();
                carry.Observe(1,1,51,"research_queue",start,o);
                Assert(carry.For(1,o.UpdatedView).Length==0,"Unverified batch entered the next turn");
                var ctx=new ToolSessionContext(51,1,null!,null!,null!,null!);
                ctx.RecordToolOutcomeForRejectionFeedback("research_queue",o.TargetKey,false,o.ErrorCode,body);
                Assert(ctx.CollectTopUnrecoverableRejections().Single().Contains(warn),"Short summary lost the warning");
            }
        });
        run("Receipt278 continuation compacts a neighbouring read and preserves the warning and tool id",()=>{
            var start=Snapshot(70,left,right);
            var o=Replay(start,"move",null,"post_pending",Snapshot(73,right,left),r=>r.ActionId="unrelated")
                .PrependReadAlert("Concurrent change.").AppendTurnAlert("Later view.");
            const string tool="research_queue",id="refresh";
            const string args="""{"op":"move","from":0,"to":1}""";
            var proof=ToolDeliveryProof.Capture(o.Feedback,1,51,start,o.UpdatedView,tool,args,action:id);
            var messages=new List<LlmChatMessage>{new(){Role="system",Content="fixture"},new(){Role="user",Content="fixture"}};
            void Pair(string key,string name,string input,string output){
                messages.Add(new(){Role="assistant",Content=null,ToolCalls=[new(){Id=key,Name=name,ArgumentsJson=input}]});
                messages.Add(new(){Role="tool",Name=name,ToolCallId=key,Content=output});
            }
            Pair("first","view_panel","""{"tab":"research"}""",new string('A',70000));
            Pair(id,tool,args,o.Feedback);
            for(int i=0;i<4;i++)Pair("read"+i,"view_panel","""{"tab":"research"}""","short");
            var metrics=Llm.ToolOutputContinuationCompactor.ApplyToolOutputsOnly(messages);
            var raw=OpenAiStreamingClient.BuildChatCompletionsPayloadJson(new(){Model="plain-chat"},messages,false,null,null,false);
            using var doc=System.Text.Json.JsonDocument.Parse(raw);
            var sent=doc.RootElement.GetProperty("messages")[5];
            string body=sent.GetProperty("content").GetString()??"";
            Assert(metrics.CompactedEntries>0 && Llm.ToolOutputContinuationCompactor.IsProtectedToolOutput(o.Feedback,tool) &&
                sent.GetProperty("role").GetString()=="tool" && sent.GetProperty("tool_call_id").GetString()==id &&
                body==o.Feedback && body.Contains("Attempted 1/1. Matched replies 0.") &&
                proof!=null && proof.HasFullBody(body) && !proof.HasFullBody(body.Replace("replies 0.","replies 1.")) &&
                !proof.HasFullBody(body[..Math.Min(100,body.Length)]),"Changed, truncated or mispaired warning");
        });
        run("Receipt278 caller cancellation propagates without another check or dispatch",()=>{
            using var caller=new CancellationTokenSource();
            var start=Snapshot(70,left,right);
            var plan=Editor.MakeQueuePlan(start,"cancel",new(){{"op","move"},{"from","0"},{"to","1"}},true);
            int attempts=0,refreshes=0;
            try{
                Editor.ExecuteSteps(start,plan,(_,_)=>Task.CompletedTask,c=>{
                    attempts++;caller.Cancel();return Task.FromCanceled<GameActionResultDto>(caller.Token);
                },v=>{refreshes++;return Task.FromResult<EmpireCompleteHumanView?>(v);},caller.Token).GetAwaiter().GetResult();
                Assert(false,"Caller cancellation was swallowed");
            }catch(OperationCanceledException e)when(e.CancellationToken==caller.Token){
                Assert(attempts==1 && refreshes==0,"Caller cancellation triggered work");
            }
        });

        run("Research273 stale read failures suppress the old timeline and keep the bridge refusal",()=>{
            foreach(string reason in reasons)foreach(string op in ops){
                var start=Snapshot(70,left,right);
                Assert(Editor.FormatLiveResearchQueueTimeline(start).Contains(right),"Missing old position fixture");
                var outcome=Replay(start,op,reason,"post_reject");
                var r=outcome.AuditedActions.Single().Res;
                string f=outcome.Feedback;
                Assert(!outcome.Succeeded && outcome.ErrorCode==reason && r.OrderResponse==reason &&
                    r.OutcomeKind==OrderOutcomeKind.Failed && r.VerificationMessage=="Rejected. No further orders sent." &&
                    f.Contains(r.Message) && f.EndsWith("\n"+cue,StringComparison.Ordinal) &&
                    !f.Contains("Live Research Queue") && !f.Contains("Last player queue") && !f.Contains(right) &&
                    !f.Contains("Observed at F"),"Wrong stale queue disposition for "+reason+" "+op);
            }
        });
        run("Research273 exact selection refusals still label the previous observation",()=>{
            foreach(string op in ops){
                var start=Snapshot(70,left,right);
                var f=Replay(start,op,selection,"post_reject").Feedback;
                Assert(f.Contains("(not posted)") && f.Contains("Last player queue F70 before the check") &&
                    f.Contains(right) && !f.Contains("Live Research Queue") && !f.Contains(cue),"Selection refusal changed");
                var near=Replay(start,op,selection,"post_reject",mutate:r=>r.Message+="?").Feedback;
                Assert(!near.Contains("(not posted)") && !near.Contains("Last player queue") && !near.Contains(cue),
                    "A near-match received a stronger disposition");
            }
        });
        run("Research273 unresolved or foreign tickets preserve the pending path",()=>{
            foreach(string op in ops)foreach(var change in new Action<GameActionResultDto>[]{
                r=>r.IsTimeout=true,r=>r.OutcomeKind=OrderOutcomeKind.PendingOrUnverified,
                r=>r.ActionId+="x",r=>r.ActionType="enqueue_technology"}){
                var o=Replay(Snapshot(70,left,right),op,"SnapshotBusy","post_pending",Snapshot(73,right,left),change);
                Assert(!o.Succeeded && o.ErrorCode=="PendingOrUnverified" &&
                    o.AuditedActions.Single().Res.OutcomeKind==OrderOutcomeKind.PendingOrUnverified &&
                    o.Feedback.Contains(op=="move"?"Edit unconfirmed.":"Current queue unconfirmed.") &&
                    !o.Feedback.Contains("Live Research Queue") && !o.Feedback.Contains(cue),"Pending ticket reclassified");
            }
        });
        run("Research273 real queue evidence remains visible following accepted edits",()=>{
            foreach(string op in ops){
                var after=op=="move"?Snapshot(73,right,left):Snapshot(73,right);
                var o=Replay(Snapshot(70,left,right),op,null,"post_accept",after);
                Assert(o.Succeeded && o.AuditedActions.Single().Res.OutcomeKind==OrderOutcomeKind.Applied &&
                    o.Feedback.Contains(op=="move"?"Observed at F70 [0] and F73 [1].":"Removed from the observed queue: "+left+".") &&
                    o.Feedback.EndsWith(Editor.FormatLiveResearchQueueTimeline(after),StringComparison.Ordinal) &&
                    !o.Feedback.Contains(cue),"Confirmed research result changed");
            }
        });
        run("Research273 a preflight exception is not an attempted bridge refusal",()=>{
            var v=Snapshot(70,left,right);
            var plan=Editor.MakeQueuePlan(v,"pre",new(){{"op","move"},{"from","0"},{"to","1"}},true);
            int calls=0;
            var o=Editor.ExecuteSteps(v,plan,(_,_)=>throw new Editor.QueueInputException("SnapshotBusy","Local check."),
                _=>{calls++;return Task.FromResult(new GameActionResultDto());},
                _=>{calls++;return Task.FromResult<EmpireCompleteHumanView?>(v);},default).GetAwaiter().GetResult();
            Assert(calls==0 && !o.Succeeded && o.ErrorCode=="SnapshotBusy" && o.AuditedActions.Count==0 &&
                !o.Feedback.Contains(cue) && o.Feedback.Contains("No order was posted for this request."),
                "An unrelated local check was relabeled");
        });
        run("Research273 enqueue, legacy, unrelated and native replies are outside this correction",()=>{
            void Unchanged(EmpireCompleteHumanView start,string op,string reason,Action<GameActionResultDto>? mutate=null){
                var o=Replay(start,op,reason,"post_reject",mutate:mutate);
                Assert(!o.Succeeded && o.ErrorCode==reason && !o.Feedback.Contains(cue) &&
                    o.Feedback.EndsWith(Editor.FormatLiveResearchQueueTimeline(start),StringComparison.Ordinal),"Scope changed");
            }
            foreach(string op in new[]{"add","top"})Unchanged(Snapshot(70,left,right),op,"SnapshotBusy");
            foreach(string op in ops){
                var v=Snapshot(70,left,right);
                Unchanged(v,op,"SnapshotBusyExtra");
                Unchanged(v,op,"Invalid",r=>{r.OrderType=Editor.NativeQueueOrder(r.ActionType)!;r.PostOrderResponse="Invalid";});
                Unchanged(v,op,"DispatchCheckFailed",r=>r.OrderType=Editor.NativeQueueOrder(r.ActionType)!);
                Unchanged(v,op,"SnapshotUnavailable",r=>r.PostOrderResponse="Valid");
                Unchanged(v,op,"PlayerTurnUnavailable",r=>r.PostOrderResponseValue=0);
                v.Meta.BridgeVersion="0.6.19";Unchanged(v,op,"SnapshotBusy");
            }
        });
    }
}
