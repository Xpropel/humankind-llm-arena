using System.Runtime.CompilerServices;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public sealed partial class EmpireTurnToolSession
{
    private ExpiredPanelReads.Probe? PanelProbe(EmpireCompleteHumanView current,LlmEndpointProfile profile,
        int round,int phase,LlmCallAuditRecord row,LlmStreamCallResult batch)=>
        _replyOnly && _ctx.AfterReady && !_ctx.InputClosed && _spentRounds==0 && _interruption==null
            ? ExpiredPanelReads.Probe.Start(_recorder.ExpiredPanels,current,profile,_turn,_empireIndex,phase,round,row,batch)
            : null;

    private string PanelOpening(string prompt,List<LlmChatMessage> messages,EmpireCompleteHumanView current,int round,
        int phase,LlmEndpointProfile profile,SessionBudgetResolution budget,DynamicToolPaletteSnapshot palette,int receiptOffset)=>
        !_replyOnly && round==1 && phase==1 && _spentRounds==0 && _interruption==null &&
        !_ctx.InputClosed && !_ctx.LastRefreshFailed && !_ctx.NeedsFreshViewBeforeNextMutation &&
        _config.ContextBudget is {EqualBudgetResearchMode:true} policy && palette.ActiveToolNames.Contains("view_panel")
            ? _recorder.ExpiredPanels.Opening(prompt,messages,current,_turn,_empireIndex,profile,budget,
                policy.ContextWindowTokens,palette.OpenAiTools,receiptOffset)
            : prompt;
}

public sealed partial class MatchTelemetryRecorder
{
    internal ExpiredPanelReads ExpiredPanels {get;}=new();
}

// One recorder and one ordinary opening. Only a count crosses the boundary.
// Never restore a query, panel, target, recipient ID or tool result from storage.
internal sealed partial class ExpiredPanelReads
{
    internal const string Header="[Expired panel reads]";
    private sealed record Scope(object Session,string Run,string Version,int Seat,ulong Empire,
        int Width,int Height,bool Wrap,int Majors);
    private sealed record Clock(Scope Scope,int Turn,int Frame,long Observation,DateTimeOffset At);
    private sealed record Notice(Clock Crossing,int Count);
    private readonly Dictionary<int,Notice> pending=[];
    private readonly ConditionalWeakTable<LlmEndpointProfile,object> sessions=new();

    private Clock? Read(EmpireCompleteHumanView? view,LlmEndpointProfile profile)
    {
        if(view?.Meta is not {IsAlive:true,WorldSeed:null,EmpireGuid:>0,SeatObservationSequence:long n,
           WorldWidth:>0,WorldHeight:>0,SandboxFrame:>=0,Turn:>0,EmpireIndex:>=0,BridgeVersion:"0.6.20"} m ||
           n<1 || m.CapturedAtUtc==default || m.CapturedAtUtc.Offset!=TimeSpan.Zero ||
           string.IsNullOrWhiteSpace(m.GameId) || string.IsNullOrWhiteSpace(m.LoadId) ||
           m.EmpireIndex>=m.NumberOfMajorEmpires || (long)m.WorldWidth*m.WorldHeight>int.MaxValue ||
           view.UnavailableSections is not {Count:0} || view.Map?.HexTilesIncluded!=true ||
           !profile.IsXsRelay() || profile.IsLocalCli() || !profile.DeepSeekTools() ||
           profile.Stream || !profile.ParallelToolCalls || !profile.RequireServedModelMatch)return null;
        var scope=new Scope(sessions.GetValue(profile,static _=>new object()),MarchReading.ScopeOf(m),m.BridgeVersion,
            m.EmpireIndex,m.EmpireGuid,m.WorldWidth,m.WorldHeight,m.WorldWrap,m.NumberOfMajorEmpires);
        return new(scope,m.Turn,m.SandboxFrame,n,m.CapturedAtUtc);
    }

    // Freeze before the awaited read. Only NextTurnAfterReady invokes Crossed.
    // This transient object is never placed in the recorder or a ledger.
    internal sealed class Probe
    {
        private readonly ExpiredPanelReads history;
        private readonly Clock first;
        private readonly int phase,round;
        private readonly long sequence;
        private readonly DateTimeOffset issued;
        private readonly string[] digests;
        private Clock? boundary;
        private int crossings;
        private Probe(ExpiredPanelReads owner,Clock start,LlmCallAuditRecord row){
            history=owner;first=start;sequence=row.CallSequence;issued=row.TimestampUtc;
            phase=row.SubPhaseIndex;round=row.Round;digests=row.ReturnedToolDigests!.ToArray();
        }

        internal static Probe? Start(ExpiredPanelReads owner,EmpireCompleteHumanView current,LlmEndpointProfile profile,
            int turn,int seat,int phase,int round,LlmCallAuditRecord row,LlmStreamCallResult batch)
        {
            if(phase<=1 || round<=0 || turn<=0 || turn==int.MaxValue ||
               row is not {Succeeded:true,ParseSucceeded:true,WireMatches:true,HttpStatusCode:200,StreamRequested:false,
                   FinishReason:"tool_calls",CommandCount:0,CallSequence:>0,PhaseKind:"WakeUp",RequestSha256:{Length:64},
                   BudgetCheck:{Enforced:true,PreflightViolation:null},ReturnedToolDigests:{Length:>0 and <=64}} ||
               row.SubPhase!=phase || row.SubPhaseIndex!=phase || row.Round!=round || row.Turn!=turn || row.EmpireIndex!=seat ||
               row.RequestSha256.Any(x=>!char.IsAsciiHexDigitUpper(x)) || row.ActiveTools?.Count(x=>x=="view_panel")!=1 ||
               row.ServedModel!=profile.Model || row.RequestedModel!=profile.Model || row.TimestampUtc.Offset!=TimeSpan.Zero ||
               !Valid(batch,row.ReturnedToolDigests) || owner.Read(current,profile) is not {} first ||
               first.Scope.Seat!=seat || first.Turn!=turn || first.At>=row.TimestampUtc)return null;
            return new(owner,first,row);
        }

        private static bool Valid(LlmStreamCallResult batch,string[] hashes)=>
            batch.Succeeded && batch.ToolCalls is {Count:>0} calls && calls.Count==hashes.Length &&
            calls.All(x=>x is {Name:"view_panel"} && !string.IsNullOrWhiteSpace(x.Id)) &&
            calls.Select(x=>x.Id).Distinct(StringComparer.Ordinal).Count()==calls.Count &&
            ProviderToolReceipt.Digests(batch).SequenceEqual(hashes,StringComparer.Ordinal);

        internal Action<EmpireCompleteHumanView>? WhenFresh(int groupSize,int completed,LlmEndpointProfile profile)=>
            completed==0 && groupSize==digests.Length ? next=>Crossed(next,profile) : null;

        private void Crossed(EmpireCompleteHumanView next,LlmEndpointProfile profile)
        {
            crossings++;
            if(history.Read(next,profile) is {} c && c.Scope==first.Scope && c.Turn==(long)first.Turn+1 &&
                c.Frame>first.Frame && c.Observation>first.Observation && c.At>issued)boundary=c;
        }

        internal void Keep(EmpireCompleteHumanView current,LlmEndpointProfile profile,LlmStreamCallResult batch,
            LlmCallAuditRecord row,IReadOnlyDictionary<string,string> recorded)
        {
            // Called only after all skipped tool rows have been committed successfully.
            if(crossings!=1 || boundary is not {} next ||
               Start(history,current,profile,first.Turn,first.Scope.Seat,phase,round,row,batch) is not {} check ||
               first!=check.first || check.sequence!=sequence || check.issued!=issued ||
               !check.digests.SequenceEqual(digests,StringComparer.Ordinal) ||
               recorded.Count!=digests.Length || batch.ToolCalls.Any(x=>!recorded.TryGetValue(x.Id,out var text) ||
               text!=ToolSessionContext.OldTurn))return;
            lock(history.pending){
                int seat=first.Scope.Seat;
                if(history.pending.TryGetValue(seat,out var prior) && prior.Crossing.Turn>=next.Turn){
                    if(prior.Crossing.Turn==next.Turn)history.pending[seat]=prior with{Count=0};
                    return;
                }
                history.pending[seat]=new(next,digests.Length);
            }
        }
    }

    // Consume at the first ordinary opening only. A suppressed hint confers no
    // retry right. Do not modify clocks, other host suffixes or budget decisions.
    internal string Opening(string prompt,List<LlmChatMessage> messages,EmpireCompleteHumanView current,int turn,int seat,
        LlmEndpointProfile profile,EmpireTurnToolSession.SessionBudgetResolution budget,int? window,
        IReadOnlyList<object> tools,int receiptOffset)
    {
        Notice note;
        lock(pending){
            if(!pending.TryGetValue(seat,out var item) || item.Count<=0 || item.Crossing.Turn>turn)return prompt;
            note=item;pending[seat]=item with{Count=0};
        }
        var at=note.Crossing;
        if(at.Turn!=turn || at.Scope.Seat!=seat || Read(current,profile) is not {} clock ||
           clock.Turn!=turn || current.Meta.IsReady!=false || clock.Scope!=at.Scope || clock.Frame<at.Frame ||
           clock.Observation<=at.Observation || clock.At<=at.At || receiptOffset!=prompt.Length ||
           string.IsNullOrWhiteSpace(prompt) || prompt.Contains(Header,StringComparison.OrdinalIgnoreCase) ||
           prompt.Contains("[Own moves T",StringComparison.OrdinalIgnoreCase) || budget.BudgetMode!="EqualBudgetResearch" ||
           messages is not [{Role:"system"},{Role:"user",Content:{} original}] || original!=prompt ||
           tools is not {Count:>0})return prompt;
        string line=FormattableString.Invariant($"\n{Header} T{turn-1} ended before your last panel batch could run ({note.Count} skipped). This opening is T{turn} E{seat} F{clock.Frame} O{clock.Observation}. Check current data only if needed.\n");
        if(line.Length>224 || (long)prompt.Length+line.Length>budget.Policy.TargetUserPromptChars)return prompt;
        var candidate=prompt+line;
        var payload=OpenAiStreamingClient.BuildChatCompletionsPayloadJson(profile,
            [messages[0],new LlmChatMessage{Role="user",Content=candidate}],false,tools,"auto",true);
        if(RequestBudgetCheck.Measure(budget,window,profile,payload) is not {Enforced:true,PreflightViolation:null})return prompt;
        messages[1].Content=candidate;
        return candidate;
    }
}
