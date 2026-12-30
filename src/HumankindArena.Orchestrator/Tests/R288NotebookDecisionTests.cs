using System.Text.Json;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;
using Point=HumankindArena.Orchestrator.MatchTelemetryRecorder.DecisionPoint;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunNotebookDecision288Tests(Action<string,Action> run)
    {
        const int seat=1,turn=17,limit=80;
        const string model="fixture",id="save-1",body="SUCCESS: Updated [L4] Strategic Notebook (Turn=17, Pinned=1, Chronicle=1; omitted sections preserved).";
        var at=DateTimeOffset.UnixEpoch.AddMinutes(50);
        static void InRecorder(Action<MatchTelemetryRecorder,ArenaMatchConfig> checks)
        {
            var root=Directory.CreateTempSubdirectory("clock288-");
            try
            {
                var cfg=new ArenaMatchConfig{RunsOutputDirectory=root.FullName,RunName="synthetic",EmpireCount=4,
                    DefaultModelProfile=new(){ProviderName="fixture",Model=model}};
                var rec=new MatchTelemetryRecorder(cfg);
                rec.UpdateGameMetadata(new(){PluginVersion="0.6.20",GameId="game",LoadId="load",Turn=turn,
                    NumberOfMajorEmpires=4,WorldWidth=10,WorldHeight=8,WorldWrap=true,IsInGame=true});
                checks(rec,cfg);
            }
            finally
            {
                if(root.Parent?.FullName!=Path.TrimEndingDirectorySeparator(Path.GetFullPath(Path.GetTempPath())) ||
                    !root.Name.StartsWith("clock288-",StringComparison.Ordinal) || root.LinkTarget!=null)
                    throw new InvalidDataException("Unexpected recording fixture directory.");
                root.Delete(true);
            }
        }
        EmpireCompleteHumanView Page(int n)=>new(){
            Meta=new(){BridgeVersion="0.6.20",GameId="game",LoadId="load",Turn=turn,EmpireIndex=seat,IsAlive=true,
                NumberOfMajorEmpires=4,EmpireGuid=41,WorldWidth=10,WorldHeight=8,WorldWrap=true,
                SandboxFrame=n==1?45:48,SeatObservationSequence=3000000000L+n,CapturedAtUtc=at.AddSeconds(n),
                KnownFameStandings=[new(){EmpireIndex=seat,IsSelf=true,IsAlive=true}]},
            Map=new(){HexTilesIncluded=true,TotalWorldTiles=80}};
        static LlmStreamCallResult Reply(string wire,LlmToolCall call)=>new(){
            RequestPayloadJson=wire,RequestedModel=model,ServedModel=model,StreamRequested=false,Succeeded=true,
            Attempts=1,WireMatches=true,HttpStatusCode=200,FinishReason="tool_calls",ToolCalls=[call],TotalElapsedMs=5};
        LlmCallAuditRecord Row(LlmStreamCallResult call,int round)=>new(){
            Turn=turn,EmpireIndex=seat,Round=round,CallSequence=round*3,CallIndexWithinTurn=round,
            SubPhase=1,SubPhaseIndex=1,PhaseKind="Interactive",TimestampUtc=at.AddSeconds(round*2),
            RequestedModel=model,ServedModel=model,Succeeded=true,ParseSucceeded=true,HttpStatusCode=200,
            WireMatches=true,StreamRequested=false,Attempts=1,FinishReason="tool_calls",CommandCount=1,
            RequestSha256=MarchReading.Digest(call.RequestPayloadJson),ReturnedToolDigests=ProviderToolReceipt.Digests(call),
            ActiveTools=["save_notes","end_turn"],ActiveToolCount=2,BudgetCheck=new("EqualBudgetResearch",10000,1000,12000,200,null,150,null),
            TotalElapsedMs=5};
        static string Wire(LlmChatMessage[] messages)=>OpenAiStreamingClient.BuildChatCompletionsPayloadJson(
            new(){ProviderName="fixture",Model=model},messages,false,null,"auto",true);

        void Probe(MatchTelemetryRecorder recorder,ArenaMatchConfig cfg,string variant,bool expect)
        {
            var ctx=new ToolSessionContext(turn,seat,cfg,null!,null!,recorder){CurrentRoundIndex=1};
            var opening=Page(1);var view=Page(3);
            if(variant=="same-frame")view.Meta.SandboxFrame=45;
            var clock=new Point.NotebookClock(variant!="not-ordinary");
            var tc=new LlmToolCall{Id=id,Name="save_notes",ArgumentsJson=JsonSerializer.Serialize(new{
                strategy=" A ",cityPlan="B",techAndSociety="C",diplomacy="D",pinMilestone="P",note="N"})};
            if(variant=="incomplete")tc.ArgumentsJson="""{"strategy":"A"}""";
            var first=Reply(Wire([new(){Role="system",Content="system"},new(){Role="user",Content="turn"}]),tc);
            if(variant=="mixed")first.ToolCalls.Add(new(){Name="view_panel",Id="read"});
            var issued=Row(first,1);
            issued.DecisionView=Point.Capture(ctx,opening,opening,1,false)!.Finish(recorder,issued,first);
            Assert(issued.DecisionView!=null,"Source response did not get an ordinary clock");
            var cmd=new GameActionCommandDto{ActionId=id,ActionType="update_strategic_scratchpad",
                Parameters=new(){{"strategicGoals","[STRATEGY] A\n\n[CITIES] B\n\n[TECH/SOCIETY] C"},
                    {"grudgeAndPromiseLedger","D"},{"turnNote","N"}}};
            var ticket=new GameActionResultDto{ActionId=id,ActionType=cmd.ActionType,Succeeded=true,
                OrderType="EmpireMemoryScratchpad",OrderResponse="NotGameOrder"};
            var result=new ToolProcessOutcome(true,body,[(cmd,ticket)],view,TargetKey:"notebook");
            var line=new ToolCallAuditLine{ProviderCallSequence=issued.CallSequence,Turn=turn,EmpireIndex=seat,Round=1,
                ReceiptId=new string('A',32),ToolCallId=id,ToolName=tc.Name,ArgumentsJson=tc.ArgumentsJson,Succeeded=true,
                OrderRows=1,TargetKey=result.TargetKey,StateDiffSummary=body,TimestampUtc=at.AddSeconds(3.1),
                Delivery=ToolDeliveryProof.Capture(body,seat,turn,view,view,tc.Name,tc.ArgumentsJson),
                Observation=PlayerOrderObservation.Capture(seat,turn,view,result)};
            bool observed=true;
            var actual=EmpireTurnToolSession.FinalizeSequentialToolView(ctx,false,view,result,ref observed);
            Assert(ctx.NeedsFreshViewBeforeNextMutation && !observed && ReferenceEquals(view,actual.NextView) &&
                Point.Capture(ctx,opening,view,1,false)==null,"Existing mandatory refresh must survive a mirror");

            switch(variant)
            {
                case "source-unmarked":issued.DecisionView=null;break;
                case "wrong-turn":issued.Turn++;break;
                case "wrong-seat":issued.EmpireIndex++;break;
                case "wrong-source":line.ProviderCallSequence++;break;
                case "source-hash":issued.RequestSha256=new string('A',64);break;
                case "source-stale":issued.TimestampUtc=view.Meta.CapturedAtUtc;break;
                case "source-retry":issued.Attempts++;break;
                case "source-phase":issued.SubPhase=2;break;
                case "wrong-scope":line.Observation=line.Observation! with {LoadId="b"};break;
                case "missing-receipt":line.ReceiptId=null;break;
                case "failed":ticket.Succeeded=false;break;
                case "pending":ticket.OutcomeKind=OrderOutcomeKind.PendingOrUnverified;break;
                case "timeout":ticket.IsTimeout=true;break;
                case "other-order":ticket.OrderType="OrderDiplomaticAction";break;
                case "not-meta":ticket.OrderResponse="Valid";break;
                case "wrong-id":ticket.ActionId+="other";break;
                case "wrong-goals":cmd.Parameters["strategicGoals"]+="!";break;
                case "wrong-ledger":cmd.Parameters["grudgeAndPromiseLedger"]="d";break;
                case "wrong-note":cmd.Parameters["turnNote"]="n";break;
                case "extra-order":result.AuditedActions.Add((cmd,ticket));break;
                case "observation":line.Delivery=line.Delivery! with {ReturnedObservation=4};break;
                case "moved-view":result=result with {UpdatedView=Page(3)};break;
                case "wrong-body":line.Delivery=line.Delivery! with {BodySha256=new string('0',64)};break;
                case "alert":result=result with {Feedback=body+"\nNotice"};break;
                case "earlier-tool":line.TimestampUtc=issued.TimestampUtc;break;
            }
            clock.Observe(ctx,issued,first,line,view,result);
            ctx.CurrentRoundIndex=2;
            var messages=new List<LlmChatMessage>{
                new(){Role="system",Content="system"},new(){Role="user",Content="turn"},
                new(){Role="assistant",ToolCalls=[tc]},new(){Role="tool",Name=tc.Name,ToolCallId=id,Content=body}};
            EmpireTurnToolSession.ReportRemainingResponses(messages,view,seat,turn,2,limit,false);
            var last=messages[^1];
            switch(variant)
            {
                case "later":ctx.CurrentRoundIndex++;break;
                case "owner":view.Meta.EmpireGuid++;break;
                case "reload":view.Meta.LoadId+="!";break;
                case "new-page":view=Page(3);break;
                case "frame":view.Meta.SandboxFrame++;break;
                case "time":view.Meta.CapturedAtUtc=at;break;
                case "sequence":view.Meta.SeatObservationSequence++;break;
                case "failed-refresh":ctx.MarkRefreshFailed();break;
                case "gaps":view.UnavailableSections.Add("Domain8.Map");break;
                case "enforced":view.Meta.MandatoryTurnBlockers.Add(new(){Category="EnforcedDemand",ReferenceId="2"});break;
                case "wake-mode":ctx.ReplyOnlyGuidance=true;break;
                case "no-clock":last.HostClock=null;break;
                case "extra-hint":last.Content+=" advice";break;
                case "changed-note":tc.ArgumentsJson+=" ";break;
                case "prefix":last.Content="header"+last.Content;break;
                case "different-id":last.ToolCallId+="other";break;
                case "normal":ctx.NeedsFreshViewBeforeNextMutation=false;view=Page(4);break;
                case "intervening":clock.Capture(ctx,opening,view,2,true,messages,limit);break;
            }
            int phase=variant=="wake"?2:1;
            var candidate=clock.Capture(ctx,opening,view,phase,phase==2,messages,limit);
            if(variant=="normal")
            {
                Assert(candidate!=null && candidate.Finish(recorder,Row(first,2),first)?.SeatObservation==3000000004L,
                    "A normal decision must keep its own fresher observation");
                return;
            }
            Assert(ctx.NeedsFreshViewBeforeNextMutation &&
                clock.Capture(ctx,opening,view,1,false,messages,limit)==null,"A notebook bypass escaped the next call");
            if(variant=="wire-tail")last.Content+=" changed";
            if(variant=="wire-id")last.ToolCallId="foreign";
            if(variant=="wire-args")tc.ArgumentsJson+=" ";
            if(variant is "older-assistant" or "older-tool" or "older-pair" or "other-id")
            {
                Assert(candidate!=null,"The final notebook pair must first qualify for a decision clock");
                // Keep the last two messages intact. Serialize the whole window and
                // recompute its real request digest below, including these older IDs.
                var prior=new LlmToolCall{Id=variant=="other-id"?id+"0":id,Name=tc.Name,ArgumentsJson=tc.ArgumentsJson};
                var earlier=new LlmChatMessage{Role="assistant",ToolCalls=[prior]};
                var reply=new LlmChatMessage{Role="tool",Name=prior.Name,ToolCallId=prior.Id,Content=body};
                if(variant=="older-assistant")
                {
                    earlier.ToolCalls=[new(){Id="read",Name="view_panel",ArgumentsJson="{}"},
                        new(){Id=id,Name="map_hex",ArgumentsJson="{}"}];
                    messages.Insert(2,earlier);
                }
                else if(variant=="older-tool")messages.Insert(2,reply);
                else
                {
                    if(variant=="other-id")reply.Content+=" Mention of "+id;
                    messages.InsertRange(2,[earlier,reply]);
                }
            }
            var next=new LlmToolCall{Id="done",Name="end_turn",ArgumentsJson="""{"summary":"Complete"}"""};
            if(variant=="action")next.Name="diplomacy";
            if(variant=="fake-end")next.ArgumentsJson="{}";
            var receiver=Reply(Wire(messages.ToArray()),next);
            if(variant=="extra-call")receiver.ToolCalls.Add(new(){Name="save_notes",Id="extra"});
            if(variant=="reused-id")next.Id=tc.Id;
            var row=Row(receiver,2);
            if(variant=="wrong-hash")row.RequestSha256=new string('F',64);
            if(variant=="late-source")row.TimestampUtc=line.TimestampUtc;
            if(variant=="invalid-wire")row.WireMatches=false;
            if(variant=="old-sequence")row.CallSequence=issued.CallSequence;
            if(variant=="retry")row.Attempts=2;
            var marker=candidate?.Finish(recorder,row,receiver);
            Assert((marker!=null)==expect,"Incorrect notebook decision clock: "+variant);
            if(variant is "older-assistant" or "older-tool" or "older-pair" or "other-id")
                Assert(row.Succeeded && row.WireMatches==true && receiver.Succeeded &&
                    receiver.ToolCalls is [{Name:"end_turn",Id:"done"}] && ctx.NeedsFreshViewBeforeNextMutation &&
                    candidate!.Finish(recorder,row,receiver)==null,"A diagnostic altered the call or reused a clock.");
            if(expect)
                Assert(marker==new DecisionViewStamp(1,turn,seat,view.Meta.SandboxFrame,3000000003L,at.AddSeconds(3)) &&
                    candidate!.Finish(recorder,row,receiver)==null && ctx.NeedsFreshViewBeforeNextMutation,
                    "Wrong stamp, repeated issuance, or weakened order refresh");
        }

        run("R288 notebook clock: same observation, ordinary or same-frame end, one use",()=>InRecorder((rec,cfg)=>{
            foreach(var item in new[]{"valid","same-frame","normal"})Probe(rec,cfg,item,true);
        }));
        run("R288 notebook clock: the saved ID must occur once per role in the entire submitted window",()=>InRecorder((rec,cfg)=>{
            foreach(var item in new[]{"older-assistant","older-tool","older-pair"})Probe(rec,cfg,item,false);
            Probe(rec,cfg,"other-id",true);
        }));
        run("R288 notebook clock: receipt, authority, clock and wire mutations stay unmarked",()=>InRecorder((rec,cfg)=>{
            foreach(var item in new[]{"not-ordinary","incomplete","mixed","source-unmarked","wrong-turn","wrong-seat",
                "wrong-source","source-hash","source-stale","source-retry","source-phase","wrong-scope","missing-receipt",
                "failed","pending","timeout","other-order","not-meta","wrong-id","wrong-goals","wrong-ledger","wrong-note",
                "extra-order","observation","moved-view","wrong-body","alert","earlier-tool","later","owner","reload",
                "new-page","frame","time","sequence","failed-refresh","gaps","enforced","wake-mode","no-clock","extra-hint",
                "changed-note","prefix","different-id","intervening","wake","wire-tail","wire-id","wire-args","action",
                "fake-end","extra-call","wrong-hash","late-source","invalid-wire","old-sequence","retry","reused-id"})
                Probe(rec,cfg,item,false);
        }));
    }
}
