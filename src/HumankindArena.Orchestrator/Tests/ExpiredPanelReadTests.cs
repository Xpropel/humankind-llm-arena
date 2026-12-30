using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    // Synthetic only. No provider, file, recorder, HTTP client or game instance.
    private static void RunSkippedPanelCases(Action<string,Action> run)
    {
        const string original="Current opening";
        const string expected="\n[Expired panel reads] T50 ended before your last panel batch could run (3 skipped). This opening is T51 E1 F702 O301. Check current data only if needed.\n";
        static LlmEndpointProfile Profile()=>new(){ProviderName="XS",Model="deepseek-v4.1-flash-1214",ReasoningEffort="max",
            RequireServedModelMatch=true,MaxOutputTokens=393216,Stream=false,ParallelToolCalls=true};
        static EmpireCompleteHumanView Read(int point)
        {
            var v=FieldView();v.UnavailableSections.Clear();v.Map.HexTilesIncluded=true;var m=v.Meta;
            m.GameId="synthetic-match";m.LoadId="synthetic-load";m.BridgeVersion="0.6.20";m.WorldSeed=null;
            m.WorldWidth=10;m.WorldHeight=9;m.WorldWrap=false;m.EmpireIndex=1;m.NumberOfMajorEmpires=4;
            m.EmpireGuid=82;m.IsAlive=true;m.IsReady=point==0;m.Turn=point==0?50:51;
            m.SandboxFrame=point==0?685:point==1?699:702;
            m.SeatObservationSequence=point==0?295:point==1?300:301;
            m.CapturedAtUtc=DateTimeOffset.UnixEpoch.AddSeconds(point==0?1:point==1?4:5);
            return v;
        }
        static LlmStreamCallResult Batch()=>new(){Succeeded=true,ToolCalls=[
            new(){Name="view_panel",Id="synthetic-A",ArgumentsJson="{\"tab\":\"military\"}"},
            new(){Name="view_panel",Id="synthetic-B",ArgumentsJson="{\"tab\":\"empire\"}"},
            new(){Name="view_panel",Id="synthetic-C",ArgumentsJson="{\"tab\":\"cities\"}"}]};
        static LlmCallAuditRecord Source(LlmStreamCallResult calls)=>new(){Succeeded=true,ParseSucceeded=true,WireMatches=true,
            StreamRequested=false,HttpStatusCode=200,FinishReason="tool_calls",CommandCount=0,CallSequence=9,
            Turn=50,EmpireIndex=1,Round=1,SubPhase=3,SubPhaseIndex=3,PhaseKind="WakeUp",ActiveTools=["view_panel"],
            RequestSha256=new string('A',64),ReturnedToolDigests=ProviderToolReceipt.Digests(calls),
            RequestedModel=Profile().Model,ServedModel=Profile().Model,TimestampUtc=DateTimeOffset.UnixEpoch.AddSeconds(2),
            BudgetCheck=new("EqualBudgetResearch",570000,393216,1000000,250,null,100,null)};
        static string Open(ExpiredPanelReads db,LlmEndpointProfile p,EmpireCompleteHumanView v,string prompt=original,
            int? seat=null,int? turn=null,int? offset=null,int max=420000,int tokens=570000,string? actual=null,
            int window=1000000,string mode="EqualBudgetResearch")
        {
            var messages=new List<LlmChatMessage>{new(){Role="system",Content="Synthetic only"},new(){Role="user",Content=actual??prompt}};
            var budget=new EmpireTurnToolSession.SessionBudgetResolution(
                PromptBudgetPolicy.HighCapacity1M70 with{TargetUserPromptChars=max},p.MaxOutputTokens,tokens,mode);
            var candidate=db.Opening(prompt,messages,v,turn??v.Meta.Turn,seat??v.Meta.EmpireIndex,p,budget,window,
                [new{type="function",function=new{name="view_panel"}}],offset??prompt.Length);
            Assert(messages.Count==2 && messages[0].Content=="Synthetic only" &&
                messages[1].Content==(actual??candidate),"Inconsistent local opening");
            return candidate;
        }
        static void Commit(ExpiredPanelReads db,LlmEndpointProfile p,Action<LlmCallAuditRecord>? mutate=null,
            Action<LlmStreamCallResult>? change=null,Action<EmpireCompleteHumanView>? changeNext=null,
            Action<EmpireCompleteHumanView>? changeSource=null,Action<LlmStreamCallResult>? mutateAfter=null,
            int completed=0,int group=3,int deliveries=1,bool successfulRead=false,bool partial=false)
        {
            var a=Read(0);var next=Read(1);var calls=Batch();
            change?.Invoke(calls);var row=Source(calls);mutate?.Invoke(row);
            var probe=ExpiredPanelReads.Probe.Start(db,a,p,50,1,3,1,row,calls);
            if(probe==null)return;
            var crossing=probe.WhenFresh(group,completed,p);
            changeNext?.Invoke(next);
            for(int i=0;i<deliveries;i++)crossing?.Invoke(next);
            changeSource?.Invoke(a);mutateAfter?.Invoke(calls);
            var local=calls.ToolCalls.ToDictionary(x=>x.Id,
                x=>EmpireTurnToolSession.FramePlayerPanel(x,null,ToolSessionContext.OldTurn),StringComparer.Ordinal);
            if(successfulRead)local["synthetic-A"]="completed";
            if(partial)local.Remove("synthetic-C");
            probe.Keep(a,p,calls,row,local);
        }
        run("ChronicleGuard277. Preserve the one-shot skipped-read count",()=>{
            foreach(string marker in new[]{"[Expired panel reads]","[Own moves T"}){
                var v=Read(2);var p=Profile();
                var r=ChronicleReceipt277(v,"note",new string('s',330)+marker+new string('s',400));
                var old=new ExpiredPanelReads();Commit(old,p);
                Assert(Open(old,p,v,r.Full)==r.Full && Open(old,p,v,r.Ordinary)==r.Ordinary,
                    "Old panel veto or consumption changed.");
                var db=new ExpiredPanelReads();Commit(db,p);
                Assert(r.Next==r.Ordinary && Open(db,p,v,r.Next)==r.Next+expected &&
                    Open(db,p,v,r.Next)==r.Next,"Lost or repeated the skipped-read count.");
            }
        });
        run("Expired panels only report the count at the next ordinary same-seat opening",()=>{
            var p=Profile();var db=new ExpiredPanelReads();var a=Read(0);var b=Read(1);
            Assert(PlayerViewBoundary.NextTurnAfterReady(a,b,1,50,true) &&
                !PlayerViewBoundary.NextTurnAfterReady(a,b,1,50,false),"Wrong barrier");
            var stamp=ToolDeliveryProof.Capture(ToolSessionContext.OldTurn,1,50,null,a,"view_panel");
            Assert(stamp is {BodyChars:84,InputFrame:null,InputObservation:null,ReturnedFrame:685,ReturnedObservation:295},
                "A skipped read must not acquire a dispatch clock");
            Commit(db,p);
            Assert(Open(db,p,Read(2),seat:0)==original,"Other seat");
            Assert(Open(db,p,a)==original,"Same turn");
            Assert(Open(new ExpiredPanelReads(),p,Read(2))==original,"Recorder boundary");
            Assert(Open(db,p,Read(2))==original+expected,"Anonymous notice");
            Assert(Open(db,p,Read(2))==original,"Repeated opening");
            Commit(db,p);
            Assert(Open(db,p,Read(2))==original,"Repeated source");
        });
        run("A completed panel, order, missing digest or partial dispatch cannot trigger a skipped batch",()=>{
            void Reject(Action<ExpiredPanelReads,LlmEndpointProfile> arrange){
                var db=new ExpiredPanelReads();var p=Profile();arrange(db,p);
                Assert(Open(db,p,Read(2))==original,"Unbound source");
            }
            Reject((d,p)=>Commit(d,p,successfulRead:true));
            Reject((d,p)=>Commit(d,p,partial:true));
            Reject((d,p)=>Commit(d,p,completed:1));
            Reject((d,p)=>Commit(d,p,group:2));
            Reject((d,p)=>Commit(d,p,deliveries:0));
            Reject((d,p)=>Commit(d,p,deliveries:2));
            Reject((d,p)=>{Commit(d,p);Commit(d,p);});
            foreach(var name in new[]{"battle_command","save_notes","end_turn","read_manual","map_hex"})
                Reject((d,p)=>Commit(d,p,change:b=>b.ToolCalls[1].Name=name));
            Reject((d,p)=>Commit(d,p,change:b=>b.ToolCalls[2].Id=b.ToolCalls[0].Id));
            Reject((d,p)=>Commit(d,p,mutateAfter:b=>b.ToolCalls[1].ArgumentsJson="{}"));
            Reject((d,p)=>Commit(d,p,changeSource:v=>v.Meta.SandboxFrame++));
            Reject((d,p)=>Commit(d,p,r=>r.SubPhase=1));
            Reject((d,p)=>Commit(d,p,r=>r.PhaseKind="Interactive"));
            Reject((d,p)=>Commit(d,p,r=>r.WireMatches=false));
            Reject((d,p)=>Commit(d,p,r=>r.CommandCount=1));
            Reject((d,p)=>Commit(d,p,r=>r.ReturnedToolDigests![0]=new string('C',64)));
            Reject((d,p)=>Commit(d,p,r=>r.RequestSha256=null));
            Reject((d,p)=>Commit(d,p,r=>r.ParseSucceeded=false));
            Reject((d,p)=>Commit(d,p,r=>r.EmpireIndex=2));
            Reject((d,p)=>Commit(d,p,r=>r.TimestampUtc=Read(0).Meta.CapturedAtUtc));
            Reject((d,p)=>Commit(d,p,r=>r.TimestampUtc=Read(1).Meta.CapturedAtUtc));
        });
        run("Only a later complete view of the same player and recording lifecycle may show the note",()=>{
            void Never(Action<EmpireCompleteHumanView> change){
                var db=new ExpiredPanelReads();var p=Profile();
                Commit(db,p,changeNext:change);
                Assert(Open(db,p,Read(2))==original,"Wrong crossing");
                db=new ExpiredPanelReads();Commit(db,p);
                var v=Read(2);change(v);
                Assert(Open(db,p,v,seat:1,turn:51)==original,"Wrong opening");
            }
            Never(v=>v.Meta.GameId="another");
            Never(v=>v.Meta.LoadId="reloaded");
            Never(v=>v.Meta.EmpireGuid++);
            Never(v=>v.Meta.EmpireIndex=2);
            Never(v=>v.Meta.BridgeVersion="0.6.19");
            Never(v=>v.Meta.Turn=52);
            Never(v=>v.Meta.WorldSeed=1);
            Never(v=>v.Meta.IsAlive=false);
            Never(v=>v.Meta.WorldWrap=!v.Meta.WorldWrap);
            Never(v=>v.Meta.WorldHeight++);
            Never(v=>v.Meta.NumberOfMajorEmpires=3);
            Never(v=>v.Meta.SandboxFrame=685);
            Never(v=>v.Meta.SeatObservationSequence=295);
            Never(v=>v.Meta.CapturedAtUtc=Read(0).Meta.CapturedAtUtc);
            Never(v=>v.UnavailableSections.Add("missing"));
            Never(v=>v.Map.HexTilesIncluded=false);
            void OpeningOnly(Action<EmpireCompleteHumanView> change){
                var db=new ExpiredPanelReads();var p=Profile();Commit(db,p);
                var v=Read(2);change(v);Assert(Open(db,p,v)==original,"Not a fresh observation");
            }
            OpeningOnly(v=>v.Meta.SeatObservationSequence=300);
            OpeningOnly(v=>v.Meta.CapturedAtUtc=Read(1).Meta.CapturedAtUtc);
            OpeningOnly(v=>v.Meta.SandboxFrame=698);
            OpeningOnly(v=>v.Meta.IsReady=true);
            var fresh=new ExpiredPanelReads();var profile=Profile();Commit(fresh,profile);
            Assert(Open(fresh,Profile(),Read(2))==original && Open(fresh,profile,Read(2))==original,
                "Profile instance changed");
            var aged=new ExpiredPanelReads();Commit(aged,profile);
            Assert(Open(aged,profile,Read(2),turn:52)==original && Open(aged,profile,Read(2))==original,"Stale slot");
        });
        run("Skipped duplicate panels preserve the exact failure and one count-only opening",()=>{
            string Cross(bool old,bool earlierFailure)
            {
                var view=Read(0);var db=new ExpiredPanelReads();var profile=Profile();
                var batch=Batch();var calls=batch.ToolCalls;
                calls[1].ArgumentsJson=calls[0].ArgumentsJson;
                Assert(calls[0].Id!=calls[1].Id &&
                    EmpireTurnToolSession.ValidateOfferedCalls(calls,["view_panel"],out _,out _)==null &&
                    EmpireTurnToolSession.PartitionNonTerminalCallsIntoExecutionGroups(calls).Count==1,
                    "Different call IDs with the same panel are allowed in one read group");
                var receipt=Source(batch);
                var guard=ExpiredPanelReads.Probe.Start(db,view,profile,50,1,3,1,receipt,batch)
                    ?? throw new InvalidOperationException("Missing panel probe");
                guard.WhenFresh(calls.Count,0,profile)?.Invoke(Read(1));
                var history=new PlayerReadFeedback();
                if(earlierFailure)history.Observe(calls[0],false);
                var result=new ToolProcessOutcome(false,ToolSessionContext.OldTurn,new(),view,"TurnAdvancedBeforeDispatch");
                var texts=new Dictionary<string,string>(StringComparer.Ordinal);
                foreach(var call in calls){
                    string suffix=old?history.Observe(call,false):history.ObserveCommitted(call,result,null,true);
                    string body=EmpireTurnToolSession.FramePlayerPanel(call,null,result.Feedback)+suffix+
                        history.Recheck(call,false,result.Feedback,1,1,50,null,view);
                    texts.Add(call.Id,body);
                    if(!old)Assert(body==ToolSessionContext.OldTurn &&
                        ToolDeliveryProof.Capture(body,1,50,null,view,"view_panel") is
                        {BodyChars:84,InputFrame:null,InputObservation:null,ReturnedFrame:685,ReturnedObservation:295},
                        "Skipped panel received dispatch data or an artificial failure suffix");
                }
                if(old)Assert(texts[calls[1].Id].Contains("This exact read has failed",StringComparison.Ordinal),"Legacy path missing");
                else Assert((history.Observe(calls[0],false).Length>0)==earlierFailure,"Skipped read changed the ordinary failure count");
                guard.Keep(view,profile,batch,receipt,texts);
                string first=Open(db,profile,Read(2));
                Assert(Open(db,profile,Read(2))==original,"Duplicate opening");
                return first;
            }
            foreach(bool failed in new[]{false,true})
                Assert(Cross(true,failed)==original && Cross(false,failed)==original+expected,"Wrong handling of a skipped repetition");
        });
        run("Ordinary failed reads and altered expiry claims retain their failure counts",()=>{
            var view=Read(0);var panel=Batch().ToolCalls[0];
            var skipped=new ToolProcessOutcome(false,ToolSessionContext.OldTurn,new(),view,"TurnAdvancedBeforeDispatch");
            void Attempts(LlmToolCall read,ToolProcessOutcome result,bool expired,EmpireCompleteHumanView? input=null){
                var local=new PlayerReadFeedback();
                Assert(local.ObserveCommitted(read,result,input,expired)=="" &&
                    local.ObserveCommitted(read,result,input,expired).Contains("failed 2 times",StringComparison.Ordinal),
                    "Other read failure lost retry diagnostics");
            }
            Attempts(panel,skipped,false);
            Attempts(panel,skipped,true,view);
            Attempts(panel,skipped with{ErrorCode="SnapshotUnavailable"},true);
            Attempts(panel,skipped with{Feedback=ToolSessionContext.OldTurn+"!"},true);
            Attempts(new LlmToolCall{Name="map_hex",Id="hex",ArgumentsJson="{}"},skipped,true);
            var real=skipped with{ErrorCode="InvalidArguments",Feedback="invalid"};
            var recent=new PlayerReadFeedback();
            recent.ObserveCommitted(panel,real,view,false);
            recent.ObserveCommitted(panel,real with{Succeeded=true,ErrorCode=""},view,false);
            Assert(recent.ObserveCommitted(panel,real,view,false)=="","Real success did not reset the preceding failure");
        });
        run("One anonymous notice respects the final payload, prompt limit and earlier host suffixes",()=>{
            var p=Profile();
            ExpiredPanelReads Prepare(){
                var db=new ExpiredPanelReads();Commit(db,p);return db;
            }
            var v=Read(2);int limit=original.Length+expected.Length;
            Assert(Open(Prepare(),p,v,max:limit)==original+expected,"Exact character budget");
            var db=Prepare();
            Assert(Open(db,p,v,max:limit-1)==original && Open(db,p,v)==original,"No retry after budget refusal");
            Assert(Open(Prepare(),p,v,tokens:1)==original,"Input token limit");
            Assert(Open(Prepare(),p,v,window:p.MaxOutputTokens)==original,"Context limit");
            Assert(Open(Prepare(),p,v,mode:"HighContextFullDetail")==original,"No wire proof");
            Assert(Open(Prepare(),p,v,offset:original.Length-1)==original,"Existing receipt");
            Assert(Open(Prepare(),p,v,actual:"Cap notice")==original,"Previous host change");
            string copied=original+expected.ToUpperInvariant();
            Assert(Open(Prepare(),p,v,prompt:copied)==copied,"No duplicate or self-authentication");
            string movement=original+"\n[Own moves T50, checked at T51]";
            Assert(Open(Prepare(),p,v,prompt:movement)==movement,"Move evidence unchanged");
            p.MaxOutputTokens=4096;
            Assert(Open(Prepare(),p,v,window:65536,tokens:32768)==original+expected,"Bounded opening");
        });
    }
}
