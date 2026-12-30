using System.Runtime.CompilerServices;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public sealed partial class MatchTelemetryRecorder
{
    internal ClosingCash PriorCash {get;}=new();
}

public sealed partial class EmpireTurnToolSession
{
    private ClosingCash.Pass? _cashPass;
    private string CashOpening(string text,List<LlmChatMessage> messages,EmpireCompleteHumanView current,int round,
        int phase,LlmEndpointProfile profile,SessionBudgetResolution budget,DynamicToolPaletteSnapshot palette,int offset)
    {
        bool normal=!_replyOnly && phase==1 && _spentRounds==0 && _interruption==null && _closing==null &&
            !_ctx.InputClosed && !_ctx.LastRefreshFailed && !_ctx.NeedsFreshViewBeforeNextMutation &&
            _config.ContextBudget?.EqualBudgetResearchMode==true;
        return _recorder.PriorCash.Begin(out _cashPass,normal,profile,_turn,_empireIndex,round,current,text,messages,
            budget,_config.ContextBudget?.ContextWindowTokens,palette.OpenAiTools,offset);
    }
}

// One in-memory opportunity per seat. Preserve the notebook, old receipt text and scoring contract.
internal sealed class ClosingCash
{
    internal const string Header="[Prior buyout T";
    internal sealed record Scope(object Session,string Model,string Run,int Seat,ulong Empire,int Width,int Height,bool Wrap,int Majors);
    private sealed record Entry(Scope Author,int Turn,ClosingPurchase? Facts,ClosingProcession? Procession,ReadAlertBoundary Batch,
        int Frame,long Observation,DateTimeOffset Time);
    private readonly ConditionalWeakTable<LlmEndpointProfile,object> sessions=new();
    private readonly Dictionary<int,(object Token,Entry? Value)> last=[];

    private static bool Same(Scope id,EmpireCompleteHumanView v,int turn)
    {
        return v?.Meta is {IsAlive:true,WorldSeed:null,BridgeVersion:"0.6.20",SeatObservationSequence:>0,
            SandboxFrame:>=0,EmpireGuid:>0,WorldWidth:>0,WorldHeight:>0} m && turn>0 && m.Turn==turn &&
            m.EmpireIndex==id.Seat && id.Seat>=0 && id.Seat<id.Majors && m.EmpireGuid==id.Empire &&
            m.WorldWidth==id.Width && m.WorldHeight==id.Height && (long)id.Width*id.Height<=int.MaxValue &&
            m.WorldWrap==id.Wrap && m.NumberOfMajorEmpires==id.Majors && m.CapturedAtUtc!=default &&
            m.CapturedAtUtc.Offset==TimeSpan.Zero && !string.IsNullOrWhiteSpace(m.GameId) &&
            !string.IsNullOrWhiteSpace(m.LoadId) && MarchReading.ScopeOf(m)==id.Run &&
            v.Map?.HexTilesIncluded==true && v.UnavailableSections is {Count:0};
    }

    // Never copy the stored narrative or infer issuance from a line found in player notes.
    private static int? HeaderOffset(string prompt,Entry prior)
    {
        const string layer="<!-- LAYER 4: PERSISTENT CROSS-TURN STRATEGIC MEMORY NOTEBOOK -->";
        const string title="## [L4] Persistent Cross-Turn Strategic Memory Notebook";
        string heading=title+$" (\u0060save_notes\u0060 — Last Updated Turn \u0060{prior.Turn}\u0060)";
        int at=prompt.IndexOf(layer,StringComparison.Ordinal);
        if(at<0 || at>0 && prompt[at-1]!='\n' || prompt.Contains(Header,StringComparison.OrdinalIgnoreCase))return null;
        foreach(string part in new[]{layer,title,"- [Final batch "})
            if(prompt.IndexOf(part,StringComparison.OrdinalIgnoreCase)!=prompt.LastIndexOf(part,StringComparison.OrdinalIgnoreCase))return null;
        foreach(string nl in new[]{"\r\n","\n"}){
            string prefix=layer+nl+heading+nl;
            int begin=at+prefix.Length;
            if(!prompt.AsSpan(at).StartsWith(prefix,StringComparison.Ordinal) ||
               prompt.Length-begin<prior.Batch.Chars ||
               ReadAlertBoundary.From(prompt.Substring(begin,prior.Batch.Chars))!=prior.Batch ||
               !prompt.AsSpan(begin+prior.Batch.Chars).StartsWith(nl+"- _Soft target:",StringComparison.Ordinal))continue;
            return at;
        }
        return null;
    }

    internal string Begin(out Pass? pass,bool normal,LlmEndpointProfile profile,int turn,int seat,int round,
        EmpireCompleteHumanView current,string prompt,List<LlmChatMessage> messages,
        EmpireTurnToolSession.SessionBudgetResolution budget,int? window,IReadOnlyList<object> tools,int offset)
    {
        pass=null;object ticket=new();Entry? old;
        lock(last){
            old=last.TryGetValue(seat,out var prior)?prior.Value:null;
            last[seat]=(ticket,null);
        }
        try{
            if(!normal || !profile.IsXsRelay() || profile.IsLocalCli() || !profile.DeepSeekTools() || profile.Stream ||
               !profile.RequireServedModelMatch || !profile.ParallelToolCalls || string.IsNullOrWhiteSpace(profile.Model) ||
               budget.BudgetMode!="EqualBudgetResearch" || current?.Meta is not {} m ||
               string.IsNullOrWhiteSpace(m.GameId) || string.IsNullOrWhiteSpace(m.LoadId))return prompt;
            var author=new Scope(sessions.GetValue(profile,static _=>new object()),profile.Model,MarchReading.ScopeOf(m),
                seat,m.EmpireGuid,m.WorldWidth,m.WorldHeight,m.WorldWrap,m.NumberOfMajorEmpires);
            if(!Same(author,current,turn))return prompt;
            pass=new(this,ticket,author,turn,round);
            if(old==null || old.Author!=author || round!=1 || (long)old.Turn+1!=turn || m.IsReady!=false ||
               m.SandboxFrame<=old.Frame || !(m.SeatObservationSequence>old.Observation) || m.CapturedAtUtc<=old.Time ||
               messages is not [{Role:"system",Content:{} sys},{Role:"user",Content:{} user}] || user!=prompt ||
               sys.Contains(Header,StringComparison.OrdinalIgnoreCase) || tools is not {Count:>0} || offset!=prompt.Length ||
               old.Procession!=null && (sys.Contains(ClosingProcession.Header,StringComparison.OrdinalIgnoreCase) ||
                   prompt.Contains(ClosingProcession.Header,StringComparison.OrdinalIgnoreCase)) ||
               (old.Facts?.Opening(current,turn,seat) ?? old.Procession?.Opening(current,turn,seat)) is not {Length:>0 and <=256} line)return prompt;
            if(HeaderOffset(prompt,old) is not int at || (long)prompt.Length+line.Length+1>budget.Policy.TargetUserPromptChars)return prompt;
            string next=prompt.Insert(at,line+"\n");
            string payload=OpenAiStreamingClient.BuildChatCompletionsPayloadJson(profile,
                [messages[0],new LlmChatMessage{Role="user",Content=next}],false,tools,"auto",true);
            if(RequestBudgetCheck.Measure(budget,window,profile,payload) is not {Enforced:true,PreflightViolation:null})return prompt;
            messages[1].Content=next;
            return next;
        }catch(Exception e) when(e is not (OutOfMemoryException or OperationCanceledException)){return prompt;}
    }

    // Link only a unique final queue purchase, optionally preceded by one move
    // and followed by save_notes. No movement or private-note content enters the notice.
    internal sealed class Pass(ClosingCash owner,object token,Scope author,int turn,int round)
    {
        private long sequence;
        private string? purchase,terminal;
        private bool move;
        private ClosingPurchase? paid;
        private ClosingProcession? procession;
        private string? notes;
        private bool saved;
        private DateTimeOffset issued,finished;
        private long observation;
        private bool started,closed;
        private bool SameRow(ToolCallAuditLine row,string? key)
        {
            if(row.ProviderCallSequence!=sequence || row.Turn!=turn || row.EmpireIndex!=author.Seat || row.Round!=round ||
               row.TimestampUtc.Offset!=TimeSpan.Zero || row.TimestampUtc<=issued || !row.Succeeded || row.PendingVerification ||
               string.IsNullOrEmpty(key) || !string.IsNullOrEmpty(row.ErrorCode))return false;
            var call=new LlmToolCall{Id=row.ToolCallId,Name=row.ToolName,ArgumentsJson=row.ArgumentsJson};
            return ProviderToolReceipt.Digests(new(){ToolCalls=[call]})[0]==key;
        }
        internal void Bind(LlmCallAuditRecord a,LlmStreamCallResult batch,int currentRound)
        {
            if(started){closed=true;return;}
            started=true;
            if(currentRound!=round || round<=0 || a.Round!=round || a.EmpireIndex!=author.Seat || a.Turn!=turn ||
               a is not {Succeeded:true,ParseSucceeded:true,HttpStatusCode:200,WireMatches:true,StreamRequested:false,
                   FinishReason:"tool_calls",PhaseKind:"Interactive",SubPhase:1,SubPhaseIndex:1,CallSequence:>0,
                   RequestSha256:{Length:64},BudgetCheck:{Enforced:true,PreflightViolation:null},ReturnedToolDigests:{} hashes} ||
               a.RequestSha256.Any(c=>!char.IsAsciiHexDigitUpper(c)) || a.TimestampUtc==default ||
               a.TimestampUtc.Offset!=TimeSpan.Zero || a.RequestedModel!=author.Model || a.ServedModel!=author.Model ||
               !batch.Succeeded || batch.ToolCalls is not {Count:>=2 and <=4} calls ||
               calls.Any(t=>t==null || string.IsNullOrWhiteSpace(t.Id) || a.ActiveTools?.Count(n=>n==t.Name)!=1) ||
               calls.Select(t=>t.Id).Distinct(StringComparer.Ordinal).Count()!=calls.Count ||
               !ProviderToolReceipt.Digests(batch).SequenceEqual(hashes,StringComparer.Ordinal))return;
            if(calls is [{Name:"city_admin"},{Name:"save_notes"},{Name:"end_turn"}]){
                sequence=a.CallSequence;purchase=hashes[0];notes=hashes[1];terminal=hashes[2];issued=a.TimestampUtc;
                return;
            }
            move=calls[0].Name=="move_army";
            int pos=move?1:0;
            if(calls[pos].Name!="city_buyout" || calls[^1].Name!="end_turn" ||
               !(calls.Count==pos+2 || calls.Count==pos+3 && calls[^2].Name=="save_notes"))return;
            sequence=a.CallSequence;purchase=hashes[pos];terminal=hashes[^1];issued=a.TimestampUtc;
        }

        internal void Observe(ToolCallAuditLine row,EmpireCompleteHumanView? before,ToolProcessOutcome result)
        {
            if(closed || purchase==null)return;
            try{
                if(notes!=null && row.ToolName=="save_notes"){
                    if(saved || procession==null || !SameRow(row,notes) || row.TimestampUtc<finished ||
                       row is not {OrderRows:1,VerifiedActions:0,IsEndTurnGate:false,Delivery:{Schema:1} stamp} ||
                       stamp.InputObservation!=observation || stamp.ReturnedObservation!=observation ||
                       stamp.InputFrame!=procession.At || stamp.ReturnedFrame!=procession.At ||
                       stamp.InputCapturedAtUtc!=procession.Captured || stamp.ReturnedCapturedAtUtc!=procession.Captured){
                        closed=true;return;
                    }
                    saved=true;finished=row.TimestampUtc;
                    return;
                }
                if(row.ToolName!=(notes==null?"city_buyout":"city_admin"))return;
                if(paid!=null || procession!=null || !SameRow(row,purchase) || before==null || !Same(author,before,turn) ||
                   !Same(author,result.UpdatedView,turn) || before.Meta.CapturedAtUtc<=issued ||
                   result.UpdatedView.Meta.CapturedAtUtc<=before.Meta.CapturedAtUtc ||
                   result.UpdatedView.Meta.SeatObservationSequence is not long seen ||
                   before.Meta.SeatObservationSequence is not long source || seen<=source ||
                   result.UpdatedView.Meta.CapturedAtUtc>row.TimestampUtc){closed=true;return;}
                if(notes==null)paid=ClosingPurchase.Read(row,before,result);
                else procession=ClosingProcession.Read(row,before,result);
                if(paid==null && procession==null){closed=true;return;}
                observation=seen;finished=row.TimestampUtc;
            }catch(Exception e) when(e is not (OutOfMemoryException or OperationCanceledException)){closed=true;}
        }

        internal void Release(ToolCallAuditLine gate,EmpireCompleteHumanView view,FinalToolObservation[] rows)
        {
            if(closed || paid==null && (procession==null || !saved))return;
            closed=true;
            try{
                int at=paid?.At ?? procession!.At;
                string operation=paid!=null?"city_buyout":"city_admin";
                if(!SameRow(gate,terminal) || !Same(author,view,turn) ||
                   gate is not {ToolName:"end_turn",IsEndTurnGate:true,DegradedSoftGatePass:false,
                       GateDecision:{Schema:1,Session:"Interactive",Allowed:true,Blockers:0},OrderRows:null,VerifiedActions:0,
                       ReceiptId:null,Observation:null,Delivery:{Schema:1} d} ||
                   view.Meta.SandboxFrame<at || view.Meta.SeatObservationSequence is not long released || released<=observation ||
                   view.Meta.CapturedAtUtc<=finished || gate.TimestampUtc<view.Meta.CapturedAtUtc ||
                   d.InputFrame!=view.Meta.SandboxFrame || d.ReturnedFrame!=d.InputFrame ||
                   d.InputObservation!=view.Meta.SeatObservationSequence || d.ReturnedObservation!=d.InputObservation ||
                   d.InputCapturedAtUtc!=view.Meta.CapturedAtUtc || d.ReturnedCapturedAtUtc!=d.InputCapturedAtUtc ||
                   rows.Length!=(move?2:1) || rows.Any(f=>f.Seat!=author.Seat || f.Turn!=turn || f.Verified!=1) ||
                   rows[^1].Tool!=operation || rows[^1].Frame!=at ||
                   procession!=null && (move || rows[^1]!=new FinalToolObservation(turn,author.Seat,at,"city_admin",1) ||
                       !procession.StillCurrent(view,turn)))return;
                string movement="";
                if(move){
                    var m=rows[0];
                    if(m.Tool!="move_army" || m.Frame<0 || m.Frame>=at || m.ArmyId is not >0 ||
                       m.ObservedX is not >=0 || m.ObservedY is not >=0 || m.TargetX is not >=0 || m.TargetY is not >=0 ||
                       m.ObservedX>=author.Width || m.ObservedY>=author.Height || m.TargetX>=author.Width || m.TargetY>=author.Height ||
                       m.ObservedX==m.TargetX && m.ObservedY==m.TargetY)return;
                    movement=FormattableString.Invariant($"move_army armyId={m.ArmyId} observed=({m.ObservedX},{m.ObservedY}) target=({m.TargetX},{m.TargetY}) in-transit verified=1 F{m.Frame} | ");
                }
                string line=FormattableString.Invariant($"- [Final batch T{turn} E{author.Seat}] {movement}{operation} verified=1 F{at}. Prior observations only. Check the current state for arrival and completion.");
                var note=new Entry(author,turn,paid,procession,ReadAlertBoundary.From(line),view.Meta.SandboxFrame,
                    released,gate.TimestampUtc);
                lock(owner.last)
                    if(owner.last.TryGetValue(author.Seat,out var live) && ReferenceEquals(live.Token,token))
                        owner.last[author.Seat]=(token,note);
            }catch(Exception e) when(e is not (OutOfMemoryException or OperationCanceledException)){
                // Retire only this opportunity. A newer same-seat request owns its own receipt.
                paid=null;
                lock(owner.last)
                    if(owner.last.TryGetValue(author.Seat,out var slot) && ReferenceEquals(slot.Token,token))
                        owner.last.Remove(author.Seat);
            }
        }
    }
}
