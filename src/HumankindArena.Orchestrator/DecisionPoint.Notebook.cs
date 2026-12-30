using System.Text.Json;
using System.Text.RegularExpressions;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public sealed partial class MatchTelemetryRecorder
{
    internal sealed partial class DecisionPoint
    {
        // A successful notebook mirror returns its unchanged input. The session still
        // requires another read before mutation. This one-shot proof affects only the
        // operator clock on a subsequent end request, never authority or readiness.
        private sealed record EndProof(long Sequence,DateTimeOffset Saved,string SourceTool,string LastText,string Model);
        private EndProof? afterNote;
        private int usedNote;

        private static bool Single(LlmCallAuditRecord a,LlmStreamCallResult r,string tool)=>
            a is {CallSequence:>0,Round:>0,SubPhase:1,SubPhaseIndex:1,PhaseKind:"Interactive",CommandCount:1,
                Succeeded:true,ParseSucceeded:true,WireMatches:true,HttpStatusCode:200,StreamRequested:false,
                Attempts:1,FinishReason:"tool_calls",BudgetCheck:{Enforced:true,PreflightViolation:null,PostflightViolation:null},
                ReturnedToolDigests:[var digest],RequestedModel:{Length:>0}} &&
            a.RequestedModel==a.ServedModel && a.Round==a.CallIndexWithinTurn && a.OutputCapExceeded!=true &&
            a.TimestampUtc.Offset==TimeSpan.Zero && a.ActiveTools?.Count(x=>x==tool)==1 &&
            r is {Succeeded:true,Attempts:1,FinishReason:"tool_calls",HttpStatusCode:200,StreamRequested:false,
                RequestPayloadJson:{Length:>0 and <=4194304} payload,ToolCalls:[var c]} &&
            r.RequestedModel==a.RequestedModel && r.ServedModel==a.ServedModel &&
            c!=null && c.Name==tool && !string.IsNullOrWhiteSpace(c.Id) && c.Id.Length<=512 &&
            digest==ProviderToolReceipt.Digests(r)[0] && MarchReading.Digest(payload)==a.RequestSha256 &&
            EmpireTurnToolSession.HasCompleteCallEnvelope(r);

        private static bool Unique(JsonElement x)=>x.ValueKind==JsonValueKind.Object &&
            x.EnumerateObject().Select(p=>p.Name.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).Count()==x.EnumerateObject().Count();

        private bool ConfirmEnd(LlmCallAuditRecord a,LlmStreamCallResult r,EndProof proof)
        {
            if(!Single(a,r,"end_turn") || a.CallSequence<=proof.Sequence ||
                a.RequestedModel!=proof.Model || !double.IsFinite(a.TotalElapsedMs) || a.TotalElapsedMs<=0 ||
                (a.TimestampUtc-proof.Saved).TotalMilliseconds<a.TotalElapsedMs+0.005 ||
                EmpireTurnToolSession.ValidateOfferedCalls(r.ToolCalls,a.ActiveTools,out var end,out _)!=null ||
                end==null)return false;
            // No note material, call IDs or body text are retained. Check the last
            // serialized pair as well as the host clock before publishing the stamp.
            using var doc=JsonDocument.Parse(r.RequestPayloadJson!);
            var top=doc.RootElement;
            if(!Unique(top) || !top.TryGetProperty("messages",out var messages) || messages.ValueKind!=JsonValueKind.Array ||
                messages.GetArrayLength()<4)return false;
            int n=messages.GetArrayLength();
            var assistant=messages[n-2];var last=messages[n-1];
            if(!Unique(assistant) || !Unique(last) || assistant.GetProperty("role").GetString()!="assistant" ||
                last.GetProperty("role").GetString()!="tool" || last.EnumerateObject().Count()!=3 ||
                last.GetProperty("content").GetString() is not {} text || MarchReading.Digest(text)!=proof.LastText ||
                assistant.GetProperty("tool_calls").EnumerateArray().ToArray() is not [var tc] || !Unique(tc) ||
                tc.GetProperty("index").GetInt32()!=0 || tc.GetProperty("type").GetString()!="function" ||
                tc.GetProperty("id").GetString() is not {} id || id==end.Id ||
                last.GetProperty("tool_call_id").GetString()!=id)return false;
            var fn=tc.GetProperty("function");
            return Unique(fn) && fn.GetProperty("name").GetString()=="save_notes" &&
                fn.GetProperty("arguments").GetString() is {} raw &&
                DigestOf(new(){Id=id,Name="save_notes",ArgumentsJson=raw})==proof.SourceTool &&
                UniqueNotebookPair(messages,id);
        }

        // Check the actual serialized window, including every slot in earlier batches.
        // The last pair is already bound. Text mentions and unrelated IDs do not count.
        private static bool UniqueNotebookPair(JsonElement messages,string id)
        {
            int requests=0,replies=0;
            foreach(var row in messages.EnumerateArray())
            {
                if(!Unique(row) || !row.TryGetProperty("role",out var role) || role.ValueKind!=JsonValueKind.String)return false;
                string? name=role.GetString();
                if(string.Equals(name,"assistant",StringComparison.OrdinalIgnoreCase) &&
                    row.TryGetProperty("tool_calls",out var calls))
                {
                    if(calls.ValueKind!=JsonValueKind.Array)return false;
                    foreach(var call in calls.EnumerateArray())
                    {
                        if(!Unique(call) || !call.TryGetProperty("id",out var key) || key.ValueKind!=JsonValueKind.String)return false;
                        if(key.ValueEquals(id) && ++requests>1)return false;
                    }
                }
                else if(string.Equals(name,"tool",StringComparison.OrdinalIgnoreCase))
                {
                    if(!row.TryGetProperty("tool_call_id",out var key) || key.ValueKind!=JsonValueKind.String)return false;
                    if(key.ValueEquals(id) && ++replies>1)return false;
                }
            }
            return requests==1 && replies==1;
        }

        private static string DigestOf(LlmToolCall c)=>ProviderToolReceipt.Digests(new(){ToolCalls=[c]})[0];

        internal sealed class NotebookClock(bool ordinary)
        {
            private sealed record Saved(WeakReference<ToolSessionContext> Owner,WeakReference<EmpireCompleteHumanView> Page,
                DecisionViewStamp At,ulong Empire,string Game,string Load,int Round,long Sequence,DateTimeOffset Logged,
                string Digest,int Chars,string Body,string Model);
            private Saved? pending;

            private static bool Mirror(LlmToolCall call,GameActionCommandDto cmd,GameActionResultDto ticket)
            {
                // Only the full, unambiguous six-field shape. A partial write can
                // preserve prior sections whose contents this clock cannot attest.
                if(call.ArgumentsJson is not {Length:>0 and <=49152} raw || cmd.ActionId!=call.Id ||
                    cmd.ActionType!="update_strategic_scratchpad" || cmd.Parameters is not {Count:3} p ||
                    p.Keys.Any(k=>k is not ("strategicGoals" or "grudgeAndPromiseLedger" or "turnNote")) ||
                    ticket is not {Succeeded:true,IsTimeout:false,OrderType:"EmpireMemoryScratchpad",
                        OrderResponse:"NotGameOrder",PostOrderResponse:null,PostOrderResponseValue:null} ||
                    ticket.ActionId!=call.Id || ticket.ActionType!=cmd.ActionType ||
                    // The bridge's non-order receipt leaves OutcomeKind at the DTO default.
                    ticket.OutcomeKind is not (OrderOutcomeKind.Failed or OrderOutcomeKind.Applied) ||
                    !string.IsNullOrEmpty(ticket.FailureCode) ||
                    ticket.EngineFailureFlags is {Count:>0} || ticket.ValidationReadings is {Count:>0} ||
                    ticket.ValidationFrame!=null || !string.IsNullOrEmpty(ticket.ValidationStatus))return false;
                using var doc=JsonDocument.Parse(raw);
                var fields=doc.RootElement;
                if(!Unique(fields) || fields.EnumerateObject().Count()!=6 || fields.EnumerateObject().Any(x=>
                        x.Value.ValueKind!=JsonValueKind.String || string.IsNullOrWhiteSpace(x.Value.GetString())))return false;
                string Read(string key)=>fields.GetProperty(key).GetString()!;
                return fields.TryGetProperty("pinMilestone",out _) && p.GetValueOrDefault("turnNote")==Read("note") &&
                    p.GetValueOrDefault("grudgeAndPromiseLedger")==Read("diplomacy").Trim() &&
                    p.GetValueOrDefault("strategicGoals")=="[STRATEGY] "+Read("strategy").Trim()+
                        "\n\n[CITIES] "+Read("cityPlan").Trim()+"\n\n[TECH/SOCIETY] "+Read("techAndSociety").Trim();
            }

            private static bool Clean(ToolSessionContext c)=>c is {InputClosed:false,AfterReady:false,
                ReplyOnlyGuidance:false,InFlight:null,LastRefreshFailed:false,NeedsFreshViewBeforeNextMutation:true};

            internal void Observe(ToolSessionContext ctx,LlmCallAuditRecord a,LlmStreamCallResult r,
                ToolCallAuditLine t,EmpireCompleteHumanView? input,ToolProcessOutcome result)
            {
                pending=null;
                if(!ordinary || t.ToolName!="save_notes" || !Clean(ctx))return;
                try
                {
                    if(a.DecisionView is not {Schema:1,Frame:>=0,SeatObservation:>0} prior || !Single(a,r,"save_notes") ||
                        prior.CapturedAtUtc==default || prior.CapturedAtUtc.Offset!=TimeSpan.Zero ||
                        a.Round!=ctx.CurrentRoundIndex || a.EmpireIndex!=ctx.EmpireIndex || a.Turn!=ctx.Turn ||
                        prior.Seat!=a.EmpireIndex || prior.Turn!=a.Turn || prior.CapturedAtUtc>=a.TimestampUtc ||
                        t is not {Succeeded:true,IsEndTurnGate:false,TargetKey:"notebook",PendingVerification:false,
                            VerifiedActions:0,OrderRows:1,Delivery:{Schema:1} d,Observation:{ActionIds:[var id],
                            ReturnedFrame:null,Returned:null} obs} || t.ProviderCallSequence!=a.CallSequence ||
                        t.Round!=a.Round || t.EmpireIndex!=a.EmpireIndex || t.Turn!=a.Turn ||
                        t.TimestampUtc.Offset!=TimeSpan.Zero || !string.IsNullOrEmpty(t.ErrorCode) ||
                        !Guid.TryParseExact(t.ReceiptId,"N",out var receipt) || receipt==Guid.Empty ||
                        input?.Meta is not {IsAlive:true,EmpireGuid:>0,SeatObservationSequence:>0} m ||
                        m.Turn!=a.Turn || m.EmpireIndex!=a.EmpireIndex || m.SandboxFrame<prior.Frame ||
                        m.SeatObservationSequence<=prior.SeatObservation || m.CapturedAtUtc.Offset!=TimeSpan.Zero ||
                        m.CapturedAtUtc<=a.TimestampUtc || t.TimestampUtc<=m.CapturedAtUtc || t.TimestampUtc>DateTimeOffset.UtcNow ||
                        d.InputCapturedAtUtc?.Offset!=TimeSpan.Zero || d.ReturnedCapturedAtUtc?.Offset!=TimeSpan.Zero ||
                        obs.GameId!=m.GameId || obs.LoadId!=m.LoadId || obs.EmpireIndex!=m.EmpireIndex ||
                        obs.Turn!=m.Turn || obs.InputFrame!=m.SandboxFrame || id!=t.ToolCallId ||
                        !ReferenceEquals(input,result.UpdatedView) || !result.Succeeded || !string.IsNullOrEmpty(result.ErrorCode) ||
                        result.TargetKey!="notebook" || result.ReadAlert!=null || result.TurnAlert!=null ||
                        result.AuditedActions is not [var pair])return;
                    var call=r.ToolCalls[0];
                    string body=result.Feedback;
                    if(t.ArgumentsJson!=call.ArgumentsJson || call.Id!=id || !Mirror(call,pair.Cmd,pair.Res) ||
                        body is not {Length:>0 and <=180} || body!=t.StateDiffSummary ||
                        !Regex.IsMatch(body,@"\ASUCCESS: Updated \[L4\] Strategic Notebook \(Turn="+m.Turn+
                            @", Pinned=[1-9][0-9]*, Chronicle=[1-9][0-9]*; omitted sections preserved\)\.\z",
                            RegexOptions.CultureInvariant,TimeSpan.FromMilliseconds(100)) ||
                        d!=ToolDeliveryProof.Capture(body,m.EmpireIndex,m.Turn,input,input))return;
                    pending=new(new(ctx),new(input),new(1,m.Turn,m.EmpireIndex,m.SandboxFrame,
                        m.SeatObservationSequence.Value,m.CapturedAtUtc),m.EmpireGuid,m.GameId,m.LoadId,a.Round,
                        a.CallSequence,t.TimestampUtc,DigestOf(call),d.BodyChars,d.BodySha256,a.RequestedModel);
                }
                catch(Exception ex) when(ex is not (OperationCanceledException or OutOfMemoryException))
                {
                    System.Diagnostics.Trace.TraceWarning("[DecisionPoint] Notebook receipt could not be verified.");
                    pending=null;
                }
            }

            internal DecisionPoint? Capture(ToolSessionContext ctx,EmpireCompleteHumanView opening,
                EmpireCompleteHumanView view,int phase,bool wake,List<LlmChatMessage> messages,int limit)
            {
                var prior=Interlocked.Exchange(ref pending,null);
                var normal=DecisionPoint.Capture(ctx,opening,view,phase,wake);
                if(normal!=null || prior==null || !ordinary || phase!=1 || wake || !Clean(ctx))return normal;
                try
                {
                    int round=ctx.CurrentRoundIndex;
                    if(round!=prior.Round+1 || round>limit-2 || !prior.Owner.TryGetTarget(out var owner) ||
                        !ReferenceEquals(owner,ctx) || !prior.Page.TryGetTarget(out var page) || !ReferenceEquals(page,view) ||
                        view.Meta is not {MandatoryTurnBlockers.Count:0} m || m.GameId!=prior.Game || m.LoadId!=prior.Load ||
                        m.EmpireGuid!=prior.Empire || m.Turn!=prior.At.Turn || m.EmpireIndex!=prior.At.Seat ||
                        m.SandboxFrame!=prior.At.Frame || m.SeatObservationSequence!=prior.At.SeatObservation ||
                        m.CapturedAtUtc!=prior.At.CapturedAtUtc || MandatoryDecisionService.EvaluateSameTurnWakeUpItems(view).Count!=0 ||
                        messages.Count<4 || messages[^2] is not {Role:"assistant",ToolCalls:[var save]} ||
                        messages[^1] is not {Role:"tool",Name:"save_notes",HostClock:{} clock,HostLimit:null,Content:{} text} tool ||
                        tool.ToolCallId!=save.Id || DigestOf(save)!=prior.Digest || clock.At!=prior.Chars+2)return null;
                    string tag=$"[T{m.Turn} E{m.EmpireIndex} turn response {round}/{limit}] {limit-round+1} response(s) left including this one.";
                    if(clock.Line!=tag || text.Length!=clock.At+tag.Length || !text.AsSpan(prior.Chars).SequenceEqual("\n\n"+tag) ||
                        MarchReading.Digest(text[..prior.Chars])!=prior.Body)return null;
                    var proof=new EndProof(prior.Sequence,prior.Logged,prior.Digest,MarchReading.Digest(text),prior.Model);
                    return CaptureCore(ctx,opening,view,phase,wake,proof);
                }
                catch(Exception ex) when(ex is not (OperationCanceledException or OutOfMemoryException))
                {
                    System.Diagnostics.Trace.TraceWarning("[DecisionPoint] Notebook clock could not be verified.");
                    return null;
                }
            }
        }
    }
}
