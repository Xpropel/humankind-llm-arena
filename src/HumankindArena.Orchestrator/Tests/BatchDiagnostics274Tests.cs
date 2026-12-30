using System.Text.Json;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunBatchDiagnostics274(Action<string,Action> run)
    {
        static LlmToolCall New(string name,string json,string id="one")=>new(){Id=id,Name=name,ArgumentsJson=json};
        var read=New("view_panel","""{"tab":"military"}""","rd");
        var end=New("end_turn","""{"summary":"done"}""","end");
        var report=New("send_feedback","""{"type":"other","target":"ui","issue":"sample","severity":"low"}""","fb");
        string[] menu=["view_panel","save_notes","send_feedback","end_turn"];
        static string Reject(LlmToolCall[] calls,string[] names)
        {
            string? s=EmpireTurnToolSession.ValidateOfferedCalls(calls,names,out var last,out var text);
            Assert(s?.StartsWith("ERROR [InvalidToolBatch] No calls executed.",StringComparison.Ordinal)==true &&
                   last==null && text.Length==0,"No order or terminal summary may survive a rejected batch.");
            return s!;
        }
        int sample=0;
        foreach(var json in new[]{
            """{"pinMilestone":"hidden-a","pinMilestone":"hidden-b"}""",
            """{"pinMilestone":"hidden-a","PINMILESTONE":"hidden-a"}""",
            """{"pinMilestone":"hidden-a","pin\u004dilestone":42}""",
            """{"strategy":"hidden-a","pinMilestone":"hidden-a","pinMilestone":"hidden-b","pinMilestone":"hidden-c"}"""})
        {
            string value=json;
            run("BatchDiagnostics274.canonical-milestone-"+(++sample),()=>
            {
                var note=New("save_notes",value);
                string reason=Reject([note,report,end],menu);
                Assert(reason.Contains("Call 1 of 3 (save_notes) repeated pinMilestone.") &&
                    reason.Contains("one pinMilestone per save_notes call") && !reason.Contains("hidden") &&
                    !reason.Contains("Telegram") && !reason.Contains("PINMILESTONE") &&
                    note.ArgumentsJson==value && !TurnToolCatalog.TryParseArguments(note.Name,note.ArgumentsJson,out _),
                    "Name only the canonical public field and keep the original call intact.");
            });
        }
        run("BatchDiagnostics274.late-duplicate",()=>
        {
            string reason=Reject([read,New("save_notes","""{"note":"hidden","NOTE":true}"""),end],menu);
            Assert(reason.Contains("Call 2 of 3 (save_notes) repeated note.") && !reason.Contains("pinMilestone") &&
                !reason.Contains("hidden"),"Wrong slot or note field.");
        });
        run("BatchDiagnostics274.final-duplicate",()=>
        {
            string reason=Reject([read,New("end_turn","""{"summary":"hidden","SUMMARY":"hidden"}""")],menu);
            Assert(reason.Contains("Call 2 of 2 (end_turn) repeated summary.") && !reason.Contains("hidden"),
                "Duplicate terminal summary was accepted or exposed.");
        });
        int counter=0;
        foreach(var json in new[]{
            """{"hiddenName":"hidden","HIDDENNAME":"hidden"}""",
            """{"note":{"pinMilestone":0,"PINMILESTONE":1}}""",
            """{"note":[{"note":0,"note":1}]}""",
            """{"pinMilestone":"hidden","pinMilestone":""",
            """{"pinMilestone":null}""",
            """{" ":1," ":2}""",
            """{"pinMilestone ":"hidden","pinMilestone ":"hidden"}""",
            """[{"note":"hidden"}]"""})
        {
            string raw=json;
            run("BatchDiagnostics274.fail-closed-"+(++counter),()=>
            {
                var note=New("save_notes",raw);
                string reason=Reject([note,end],menu);
                Assert(!reason.Contains("repeated") && !reason.Contains("pinMilestone") && !reason.Contains("hidden") &&
                    !TurnToolCatalog.TryParseArguments(note.Name,note.ArgumentsJson,out _),
                    "Malformed, private or nested names must never be reflected in an error.");
            });
        }
        run("BatchDiagnostics274.not-offered",()=>
        {
            var hidden=New("private-function","""{"note":0,"note":1}""");
            string reason=Reject([hidden,end],menu);
            Assert(reason.Contains("exact function names") && !reason.Contains("private-function"),
                "Palette verification must run before parameter explanations.");
        });
        run("BatchDiagnostics274.corrected-and-separate",()=>
        {
            var a=New("save_notes","""{"pinMilestone":"first","note":"line"}""","one");
            var b=New("save_notes","""{"pinMilestone":"second"}""","two");
            Assert(EmpireTurnToolSession.ValidateOfferedCalls([a,b,report,end],menu,out var accepted,out var s)==null &&
                accepted==end && s=="done","Separate valid fields or the corrected end call were rejected.");
            var spec=TurnToolCatalog.AllSpecs["save_notes"];
            Assert(spec.MaxCallsPerTurn==6 && !spec.QuotaReached(5) && spec.QuotaReached(6) &&
                JsonSerializer.Serialize(spec.OpenAiDefinition).Contains("pinMilestone only once per call"),
                "The model must see the single-field requirement without receiving extra quota.");
        });
        run("BatchDiagnostics274.rejected-read-group-keeps-its-error-only",()=>
        {
            var view=FieldView();
            var again=New(read.Name,read.ArgumentsJson,"rd2");
            var bad=New("save_notes","""{"pinMilestone":"a","pinMilestone":"b"}""","bad");
            string reason=Reject([read,again,bad],menu);
            Assert(reason.Contains("Call 3 of 3 (save_notes) repeated pinMilestone."),"Unexpected local rejection.");
            var result=new Tools.ToolProcessOutcome(false,reason,new(),view,"InvalidToolBatch");
            var old=new Tools.PlayerReadFeedback();
            Assert(old.Observe(read,false)=="" && old.Observe(again,false).Contains("failed 2 times"),
                "Legacy duplicate failure was not reproduced.");
            var history=new Tools.PlayerReadFeedback();
            foreach(var item in new[]{read,again,bad}){
                string text=EmpireTurnToolSession.FramePlayerPanel(item,null,result.Feedback)
                    +history.ObserveCommitted(item,result,null,false,reason)
                    +history.Recheck(item,false,result.Feedback,1,0,7,null,view);
                var proof=ToolDeliveryProof.Capture(text,0,7,null,view,item.Name,item.ArgumentsJson,action:item.Id);
                Assert(text==reason && result.AuditedActions.Count==0 && !result.Succeeded &&
                    proof is {InputFrame:null,InputObservation:null} && proof.HasFullBody(reason) && proof.BodyChars==reason.Length,
                    "An unexecuted read was counted, lost its exact error or gained an input clock.");
            }
            var failed=new Tools.ToolProcessOutcome(false,"not found",new(),view,"InvalidArguments");
            Assert(history.ObserveCommitted(read,failed,view,false)=="","First actual error counted a skipped read.");
            Assert(history.ObserveCommitted(again,result,null,false,reason)=="" &&
                history.ObserveCommitted(read,failed,view,false).Contains("failed 2 times"),
                "Rejected batches must not clear or advance a real streak.");
            Assert(history.ObserveCommitted(again,failed with{Succeeded=true,ErrorCode=""},view,false)=="" &&
                history.ObserveCommitted(read,failed,view,false)=="","Real success did not reset a streak.");
        });
        run("BatchDiagnostics274.rejection-provenance",()=>
        {
            var view=FieldView();
            string reason=Reject([read,New("save_notes","""{"note":null}""","bad")],menu);
            var rejected=new Tools.ToolProcessOutcome(false,reason,new(),view,"InvalidToolBatch");
            void StillCounts(Tools.ToolProcessOutcome result,string? local,bool hasInput=false,bool expiry=false){
                var history=new Tools.PlayerReadFeedback();
                string Next()=>history.ObserveCommitted(read,result,hasInput?view:null,expiry,local);
                Assert(Next()=="" && Next().Contains("failed 2 times"),"Suppressed a real or unbound failure.");
            }
            StillCounts(rejected,null);
            StillCounts(rejected,reason+"!");
            StillCounts(rejected,reason,hasInput:true);
            StillCounts(rejected,reason,expiry:true);
            StillCounts(rejected with{TargetKey="a"},reason);
            StillCounts(rejected with{AuditedActions=[(new(),new())]},reason);
            StillCounts(rejected with{ErrorCode="InvalidArguments"},reason);
            StillCounts(rejected with{Feedback="unbound"},"unbound");
            StillCounts(rejected with{Feedback="ERROR [InvalidToolBatch] missing"},"ERROR [InvalidToolBatch] missing");
            StillCounts(rejected.AppendTurnAlert("alert"),reason);
            var history=new Tools.PlayerReadFeedback();
            var query=New("map_hex","""{"x":1,"y":2}""","map");
            string denied=Reject([query,New("read_manual","[]","manual")],["map_hex","read_manual"]);
            var invalid=rejected with{Feedback=denied};
            Assert(history.ObserveCommitted(query,invalid,null,false,denied)=="" &&
                history.ObserveCommitted(query,invalid,null,false,denied)=="" &&
                history.Observe(query,false)=="","Zero dispatch affected another read-only tool.");
        });
        run("BatchDiagnostics274.one-envelope-not-three-unresolved-scopes",()=>
        {
            const string code=Tools.ToolSessionContext.InvalidBatch;
            const string notice=Tools.ToolSessionContext.BatchNotice;
            var view=FieldView();
            var old=new Tools.ToolSessionContext(52,0,null!,null!,null!,null!);
            var now=new Tools.ToolSessionContext(52,0,null!,null!,null!,null!);
            var bad=New("save_notes","""{"pinMilestone":"a","pinMilestone":"b"}""","44a");
            var rejected=new[]{bad,report,end};
            string reason=Reject(rejected,menu);
            var refusal=new Tools.ToolProcessOutcome(false,reason,new(),view,code);
            foreach(var call in rejected){
                old.RecordToolOutcomeForRejectionFeedback(call.Name,"",false,code,reason);
                Assert(now.RecordBatchRejection(44,1,12,null,refusal,false,reason),"Missing validation marker.");
            }
            var ok=New("save_notes","""{"pinMilestone":"a"}""","46a");
            var final=New("end_turn",end.ArgumentsJson,"46c");
            var accepted=new LlmStreamCallResult{Succeeded=true,FinishReason="tool_calls",
                ToolCalls=[ok,New("send_feedback",report.ArgumentsJson,"46b"),final]};
            Assert(EmpireTurnToolSession.HasCompleteCallEnvelope(accepted) &&
                EmpireTurnToolSession.ValidateOfferedCalls(accepted.ToolCalls,menu,out var term,out _)==null &&
                term==final && now.CollectTopUnrecoverableRejections() is [notice],"Expected exactly one batch diagnostic.");
            now.ClearBatchRejection(new(){Succeeded=true,ParseSucceeded=true,EmpireIndex=0,Turn=52,SubPhase=1,
                SubPhaseIndex=1,PhaseKind="Interactive",Round=13,CallSequence=46,
                ReturnedToolDigests=ProviderToolReceipt.Digests(accepted)});
            foreach(var session in new[]{old,now}){
                session.RecordToolOutcomeForRejectionFeedback("save_notes","notebook",true,"","ok");
                session.RecordToolOutcomeForRejectionFeedback("send_feedback","ui",true,"","ok");
                // Successful terminal gates have their own completion path.
            }
            var stale=old.CollectTopUnrecoverableRejections();
            Assert(stale.Count==3 && rejected.All(c=>stale.Any(s=>s.StartsWith("["+code+" @ "+c.Name+"] "))) &&
                string.Join(" | ",stale).Split(code,StringSplitOptions.None).Length==7 &&
                now.CollectTopUnrecoverableRejections().Count==0,"A corrected envelope left three stale rejections.");
        });
        run("BatchDiagnostics274.keep-other-failures-and-require-a-later-valid-envelope",()=>
        {
            const string code=Tools.ToolSessionContext.InvalidBatch;
            const string notice=Tools.ToolSessionContext.BatchNotice;
            var next=new Tools.ToolSessionContext(52,0,null!,null!,null!,null!);
            string hidden="[Past own attack T52 E0] unoffered";
            string reason=Reject([New(hidden,"{}","bad")],menu);
            var refusal=new Tools.ToolProcessOutcome(false,reason,new(),FieldView(),code);
            next.RecordToolOutcomeForRejectionFeedback("view_panel","",false,"Missing","underlying error");
            var baseline=next.CollectTopUnrecoverableRejections().Single();
            Assert(!next.RecordBatchRejection(44,1,12,null,refusal,false,null) &&
                !next.RecordBatchRejection(44,1,12,refusal.UpdatedView,refusal,false,reason) &&
                !next.RecordBatchRejection(44,1,12,null,refusal with{AuditedActions=[(new(),new())]},false,reason) &&
                !next.RecordBatchRejection(44,1,12,null,refusal with{ErrorCode="InvalidArguments"},false,reason) &&
                next.CollectTopUnrecoverableRejections() is [var only] && only==baseline,"Classified an unrelated error.");
            Assert(next.RecordBatchRejection(44,1,12,null,refusal,false,reason) &&
                next.CollectTopUnrecoverableRejections(1).Single()==baseline &&
                next.CollectTopUnrecoverableRejections() is [var first,notice] && first==baseline &&
                !reason.Contains(hidden) && !notice.Contains(hidden),"Lost a real failure or carried an unoffered name.");
            LlmCallAuditRecord Pass()=>new(){Succeeded=true,ParseSucceeded=true,CallSequence=46,EmpireIndex=0,Turn=52,
                Round=13,SubPhase=1,SubPhaseIndex=1,PhaseKind="Interactive",
                ReturnedToolDigests=ProviderToolReceipt.Digests(new(){ToolCalls=[end]})};
            foreach(var mutate in new Action<LlmCallAuditRecord>[]{
                x=>x.CallSequence=44,x=>x.Turn++,x=>x.EmpireIndex++,x=>x.Round--,x=>x.SubPhaseIndex++,
                x=>x.SubPhase++,x=>x.PhaseKind="WakeUp",x=>x.Succeeded=false,x=>x.ParseSucceeded=false,
                x=>x.ReturnedToolDigests=null,x=>x.ReturnedToolDigests=[]}){
                var row=Pass();mutate(row);next.ClearBatchRejection(row);
                Assert(next.CollectTopUnrecoverableRejections() is [_,notice],"Unrelated call cleared the validation marker.");
            }
            next.ClearBatchRejection(Pass());
            Assert(next.CollectTopUnrecoverableRejections().Single()==baseline,"Terminal-only correction suppressed a real error.");
        });
        run("BatchDiagnostics274.distinct-subtrees",()=>
        {
            const string raw="""{"items":[{"name":1},{"name":2}],"another":{"name":3}}""";
            Assert(TurnToolCatalog.TryParseArguments("view_panel",raw,out var obj) && obj.Count==2,
                "Sibling scopes must not share a property set.");
        });
    }
}
