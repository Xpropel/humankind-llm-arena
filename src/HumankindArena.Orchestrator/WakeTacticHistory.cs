using System.Text.Json.Serialization;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public sealed partial class LlmStreamCallResult
{
    [JsonIgnore] internal ExpiredPanelReads.TacticalRequest? TacticCandidate;
}

public sealed partial class EmpireTurnToolSession
{
    // Use the final player decision and menu. Existing messages, notices and
    // earlier round receipts always have priority over this optional history.
    private ExpiredPanelReads.TacticalRequest? OfferTactic(MatchTelemetryRecorder.DecisionPoint? point,
        EmpireCompleteHumanView initial,EmpireCompleteHumanView current,LlmEndpointProfile profile,
        SessionBudgetResolution budget,DynamicToolPaletteSnapshot palette,List<LlmChatMessage> messages,
        WakeToolReceipts receipts,int offset,ref string prompt)
    {
        if(point==null || !ReferenceEquals(initial,current) ||
           _strikeRound is not ExpiredPanelReads.TacticalRequest request || receipts.AgreementIds!=null ||
           _ctx.InputClosed || _ctx.LastRefreshFailed || _ctx.NeedsFreshViewBeforeNextMutation)return null;
        return request.Offer(current,profile,budget,_config.ContextBudget?.ContextWindowTokens,
            palette,messages,receipts.BattleId,offset,ref prompt);
    }
}

internal sealed partial class ExpiredPanelReads
{
    // Each request already has a per-seat token. A fresh one replaces it even
    // when the first request fails. There is no disk restore or extra wake.
    internal sealed class TacticalRequest(ExpiredPanelReads history,int seat,int turn,int phase,int round)
    {
        private sealed record Lead(long Sequence,Clock End,DateTimeOffset Logged,RoundExitReceipt Exit,
            string FirstHash,WeakReference<EmpireCompleteHumanView> Page,
            EmpireTurnToolSession.BattleCommandBatchTracker Tracker);
        private sealed record Notice(Clock End,int Phase,long Sequence,DateTimeOffset Logged,string Model,
            OwnTactic Actor,string Receipt,string? RoundReceipt,string Tail);
        private sealed record Wire(string Digest,DecisionViewStamp Read,Notice Note);
        private const string Tag="[Earlier own tactic T";
        private Lead? first;
        private Notice? pending,offered;
        private Wire? wire;
        private int observed;
        private bool closed;

        // Called under the same gate as the existing one-request notices.
        internal void Receive(TacticalRequest previous)
        {
            if(ReferenceEquals(this,previous) || round!=1 || phase<=1 || closed)return;
            if(previous is {closed:true,pending:{} note} && note.Phase<phase &&
               note.End.Scope.Seat==seat && note.End.Turn==turn)offered=note;
        }

        internal void Seal()
        {
            closed=true;
            first=null;
            offered=null;
            wire=null;
        }

        private bool Current() => !closed && history.strikes.TryGetValue(seat,out var entry) &&
            !entry.Closed && ReferenceEquals(entry.Token,this);

        private bool Envelope(LlmEndpointProfile profile,LlmCallAuditRecord source,LlmStreamCallResult batch)
        {
            if(phase<=1 || round<=0 || source is not {PhaseKind:"WakeUp",CallSequence:>0,
                HttpStatusCode:200,Attempts:1,StreamRequested:false,Succeeded:true,ParseSucceeded:true,
                WireMatches:true,FinishReason:"tool_calls",DecisionView:{Schema:1} d,
                BudgetCheck:{Enforced:true,PreflightViolation:null,PostflightViolation:null},
                ReturnedToolDigests:{Length:1 or 2} digests} ||
               source.OutputCapExceeded==true || source.Turn!=turn || source.EmpireIndex!=seat ||
               source.SubPhaseIndex!=phase || source.SubPhase!=phase || source.Round!=round ||
               source.TimestampUtc.Offset!=TimeSpan.Zero || d.Turn!=turn || d.Seat!=seat || d.Frame<0 ||
               d.SeatObservation<=0 || d.CapturedAtUtc==default || d.CapturedAtUtc.Offset!=TimeSpan.Zero ||
               d.CapturedAtUtc>=source.TimestampUtc || source.CommandCount!=digests.Length ||
               source.ActiveTools.Count!=source.ActiveToolCount || source.ActiveTools.Count(x=>x=="battle_command")!=1 ||
               !string.IsNullOrEmpty(source.ErrorMessage) || !string.IsNullOrEmpty(source.ParseError) ||
               source.RequestedModel!=profile.Model || source.ServedModel!=profile.Model ||
               batch is not {Succeeded:true,HttpStatusCode:200,Attempts:1,FinishReason:"tool_calls",
                    RequestPayloadJson:{Length:>0} payload,ToolCalls:{Count:1 or 2} calls} ||
               calls.Count!=digests.Length || calls.Any(x=>x.Name!="battle_command" || string.IsNullOrWhiteSpace(x.Id)) ||
               !string.IsNullOrEmpty(batch.ErrorMessage) || batch.OutputCapExceeded==true ||
               source.BudgetCheck!=batch.BudgetCheck || !EmpireTurnToolSession.HasCompleteCallEnvelope(batch) ||
               MatchTelemetryRecorder.ComputeAuditWireMatches(batch,profile)!=true ||
               !ProviderToolReceipt.Digests(batch).SequenceEqual(digests,StringComparer.Ordinal))return false;
            return source.RequestSha256==MarchReading.Digest(payload);
        }

        internal void Observe(LlmEndpointProfile profile,LlmCallAuditRecord source,LlmStreamCallResult batch,
            ToolCallAuditLine row,EmpireCompleteHumanView input,ToolProcessOutcome outcome,
            IReadOnlyDictionary<string,string> committed)
        {
            // A second slot may follow only the original first order in this
            // exact batch. Rejected, partial or duplicated groups yield nothing.
            var head=first;
            first=null;
            pending=null;
            int ordinal=++observed;
            try
            {
                if(closed || !Envelope(profile,source,batch) || committed.Count!=ordinal ||
                   ordinal>batch.ToolCalls.Count || row.ProviderCallSequence!=source.CallSequence ||
                   row.EmpireIndex!=seat || row.Turn!=turn || row.Round!=round ||
                   row.TimestampUtc.Offset!=TimeSpan.Zero || !committed.TryGetValue(row.ToolCallId,out var text) ||
                   history.Read(input,profile) is not {} a || history.Read(outcome.UpdatedView,profile) is not {} b ||
                   a.Scope!=b.Scope || a.Scope.Seat!=seat || a.Turn!=turn || b.Turn!=turn ||
                   a.Frame>=b.Frame || a.Observation>=b.Observation || a.At>=b.At || row.TimestampUtc<b.At ||
                   source.TimestampUtc>=a.At || source.DecisionView!.Frame>a.Frame ||
                   source.DecisionView.SeatObservation>=a.Observation)return;
                var calls=batch.ToolCalls;
                if(ordinal==2 && (head==null || head.Sequence!=source.CallSequence || head.End!=a ||
                   !head.Page.TryGetTarget(out var page) || !ReferenceEquals(page,input) ||
                   row.TimestampUtc<=head.Logged || head.Logged>=b.At ||
                   !committed.TryGetValue(calls[0].Id,out var firstText) || head.FirstHash!=MarchReading.Digest(firstText) ||
                   head.Exit.SourceReceipt==row.ReceiptId))return;
                bool pairStart=calls.Count==2 && ordinal==1;
                var tracker=head?.Tracker ?? EmpireTurnToolSession.BattleCommandBatchTracker.Create(calls);
                if(!SimulationOrderToolHandler.TacticEvidence(row,calls[ordinal-1],input,outcome,text,tracker,pairStart,
                    out var exit,out var fact))return;
                if(pairStart && exit!=null)
                {
                    first=new(source.CallSequence,b,row.TimestampUtc,exit,MarchReading.Digest(text),
                        new WeakReference<EmpireCompleteHumanView>(outcome.UpdatedView),tracker);
                    return;
                }
                if(fact==null || head!=null && (fact.Action!="attack_unit" || head.Exit.Battle==fact.Battle))return;
                string tail=head==null ? "" : "\n"+head.Exit.HistoricalLine+"\n";
                pending=new(b,phase,source.CallSequence,row.TimestampUtc,profile.Model,fact,row.ReceiptId!,
                    head?.Exit.SourceReceipt,tail);
            }
            catch(Exception ex) when(ex is not (OperationCanceledException or OutOfMemoryException))
            {
                // A failed optional comparison cannot invalidate an already committed order.
                history.WarnCounterOmitted("tactical evidence");
                first=null;
                pending=null;
            }
        }

        private static string Line(Notice note)
        {
            var a=note.Actor;
            var at=note.End;
            return FormattableString.Invariant(
                $"\n{Tag}{at.Turn} E{at.Scope.Seat} F{at.Frame}] Battle {a.Battle} recorded your {a.Action} with battleUnitId={a.Unit} in battleTurn={a.BattleTurn} round={a.Round}. Historical only. Check current controls.\n");
        }

        internal TacticalRequest? Offer(EmpireCompleteHumanView current,LlmEndpointProfile profile,
            EmpireTurnToolSession.SessionBudgetResolution budget,int? window,DynamicToolPaletteSnapshot palette,
            List<LlmChatMessage> messages,string? companion,int offset,ref string prompt)
        {
            Notice note;
            lock(history.strikes)
            {
                if(!Current() || offered is not {} prior)return null;
                note=prior;
                offered=null;
            }
            try
            {
                if(round!=1 || phase<=note.Phase || note.Model!=profile.Model ||
                   history.Read(current,profile) is not {} m || m.Scope!=note.End.Scope ||
                   m.Scope.Seat!=seat || m.Turn!=turn || m.Turn!=note.End.Turn ||
                   m.Frame<=note.End.Frame || m.Observation<=note.End.Observation || m.At<=note.Logged ||
                   !note.Actor.Compatible(current) || note.RoundReceipt!=companion ||
                   budget.BudgetMode!="EqualBudgetResearch" || !budget.Policy.IsHighCapacity ||
                   palette.ActiveToolNames.Count!=palette.OpenAiTools.Count ||
                   palette.ActiveToolNames.Count(name=>name=="battle_command")!=1 ||
                   messages is not [{Role:"system",Content:{Length:>0} system} root,
                       {Role:"user",Content:{} original} user] || original!=prompt || offset<=0 ||
                   offset>original.Length || original[offset..]!=note.Tail ||
                   messages.Any(x=>x.ToolCalls!=null || x.ToolCallId!=null || x.Name!=null || x.ReasoningContent!=null))
                    return null;
                foreach(var marker in new[]{Tag,"[Earlier battle result","[Earlier queue result",
                    "[Earlier agreement result",note.Receipt,note.RoundReceipt})
                    if(marker!=null && (system.Contains(marker,StringComparison.OrdinalIgnoreCase) ||
                        original.AsSpan(0,offset).Contains(marker,StringComparison.OrdinalIgnoreCase)))return null;
                string candidate=original.Insert(offset,Line(note));
                if(candidate.Length>budget.Policy.TargetUserPromptChars)return null;
                string payload=OpenAiStreamingClient.BuildChatCompletionsPayloadJson(profile,
                    [root,new LlmChatMessage{Role="user",Content=candidate}],false,palette.OpenAiTools,"auto",true);
                if(RequestBudgetCheck.Measure(budget,window,profile,payload) is not
                    {Enforced:true,PreflightViolation:null})return null;
                var proof=new Wire(MarchReading.Digest(payload),new(1,turn,seat,m.Frame,m.Observation,m.At),note);
                lock(history.strikes)
                {
                    if(!Current() || messages is not [var s,var u] || !ReferenceEquals(root,s) || !ReferenceEquals(user,u) ||
                       root.Content!=system || user.Content!=original || prompt!=original)return null;
                    wire=proof;
                    user.Content=prompt=candidate;
                    return this;
                }
            }
            catch(Exception ex) when(ex is not (OperationCanceledException or OutOfMemoryException))
            {
                history.WarnCounterOmitted("tactical history");
                return null;
            }
        }

        // Only the exact final wire envelope earns a private receipt reference.
        // The historical line never stands in for a tool reply or a game result.
        internal string? Finish(ExpiredPanelReads owner,LlmCallAuditRecord row)
        {
            lock(history.strikes)
            {
                var proof=wire;
                wire=null;
                if(!ReferenceEquals(owner,history) || proof==null || !Current())return null;
                var note=proof.Note;
                return row is {Succeeded:true,ParseSucceeded:true,WireMatches:true,StreamRequested:false,
                    Attempts:1,HttpStatusCode:200,PhaseKind:"WakeUp",Round:1,PreviousQueueReceiptId:null,
                    PreviousAgreementReceiptIds:null,BudgetCheck:{Enforced:true,PreflightViolation:null,PostflightViolation:null}} &&
                    row.DecisionView==proof.Read && row.RequestSha256==proof.Digest && row.EmpireIndex==seat &&
                    row.Turn==turn && row.SubPhase==phase && row.SubPhaseIndex==phase && row.CallSequence>note.Sequence &&
                    row.PreviousRoundReceiptId==note.RoundReceipt && row.TimestampUtc.Offset==TimeSpan.Zero &&
                    row.TimestampUtc>=proof.Read.CapturedAtUtc && row.RequestedModel==note.Model &&
                    row.ServedModel==note.Model && row.OutputCapExceeded!=true &&
                    row.ActiveTools?.Count(x=>x=="battle_command")==1 ? note.Receipt:null;
            }
        }
    }
}
