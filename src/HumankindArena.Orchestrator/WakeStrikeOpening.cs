using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public sealed partial class EmpireTurnToolSession
{
    private object? _strikeRound;
    private string WakeOpening(string prompt,List<LlmChatMessage> messages,EmpireCompleteHumanView current,int round,
        int phase,LlmEndpointProfile profile,SessionBudgetResolution budget,DynamicToolPaletteSnapshot palette,int receiptOffset)
    {
        string initial=PanelOpening(prompt,messages,current,round,phase,profile,budget,palette,receiptOffset);
        bool ordinary=!_replyOnly && round==1 && phase==1 && _spentRounds==0 && _interruption==null &&
            !_ctx.InputClosed && !_ctx.LastRefreshFailed && !_ctx.NeedsFreshViewBeforeNextMutation &&
            _config.RequireManualBattles && _config.ContextBudget?.EqualBudgetResearchMode==true;
        bool eligible=_replyOnly && phase>1 && _spentRounds==0 && _interruption==null && _closing==null &&
            !_ctx.InputClosed && !_ctx.LastRefreshFailed && !_ctx.NeedsFreshViewBeforeNextMutation &&
            _config.RequireManualBattles && _config.ContextBudget?.EqualBudgetResearchMode==true;
        _strikeRound=eligible && palette.ActiveToolNames.Contains("battle_command")
            ? new ExpiredPanelReads.TacticalRequest(_recorder.ExpiredPanels,_empireIndex,_turn,phase,round) : new object();
        bool reply=eligible && palette.ActiveToolNames.Contains("diplomacy");
        return _recorder.ExpiredPanels.NewRequest(_strikeRound,ordinary,initial,messages,current,_turn,
            _empireIndex,profile,budget,_config.ContextBudget?.ContextWindowTokens,palette.OpenAiTools,receiptOffset,
            reply?phase:0,reply?round:0);
    }

    private ToolCallAuditLine? ObserveWake(WakeToolReceipts receipts,LlmToolCall tc,ToolCallAuditLine row,
        EmpireCompleteHumanView? input,ToolProcessOutcome result,LlmCallAuditRecord source,LlmStreamCallResult batch,
        LlmEndpointProfile profile,int round,int phase,ToolCallAuditLine? inspected,
        IReadOnlyDictionary<string,string> committed)
    {
        receipts.Observe(tc.Name,row.ReceiptId,input,result,_config.RequireManualBattles,tc.Id,source.CallSequence);
        if(_replyOnly && phase>1 && _spentRounds==0 && _interruption==null && _closing==null &&
           !_ctx.InputClosed && !_ctx.LastRefreshFailed && !_ctx.NeedsFreshViewBeforeNextMutation &&
           _config.RequireManualBattles && _strikeRound is {} giftToken && input!=null && tc.Name=="diplomacy" &&
           result.AuditedActions is [{Cmd.ActionType:"configure_gift"}] && committed.Count==1 &&
           committed.TryGetValue(tc.Id,out var giftBody))
            _recorder.ExpiredPanels.StageGift(giftToken,_empireIndex,_turn,phase,round,profile,source,batch,
                row,input,result,giftBody);
        if(_replyOnly && phase>1 && _spentRounds==0 && _interruption==null && _closing==null &&
           !_ctx.InputClosed && !_ctx.LastRefreshFailed && _config.RequireManualBattles &&
           _strikeRound is {} wake && input!=null && tc.Name=="diplomacy" && committed.Count==1 &&
           result.AuditedActions is [{Cmd:{} order}] && order.Parameters?.GetValueOrDefault("action") is string action &&
           row.EmpireIndex==_empireIndex && row.Turn==_turn && source.Round==round && source.SubPhaseIndex==phase &&
           committed.TryGetValue(tc.Id,out var text)){
            if(action=="SignTreaty")_recorder.ExpiredPanels.StagePeace(wake,profile,source,batch,row,input,result,text.TrimEnd());
            else if(action is "CounterAgreement" or "IgnoreAgreement")
                _recorder.ExpiredPanels.StageWakeOffer(wake,_empireIndex,profile,source,batch,row,input,result,text,action);
        }
        if(_replyOnly && phase>1 && _spentRounds==0 && _interruption==null && _closing==null &&
           !_ctx.InputClosed && !_ctx.LastRefreshFailed && _config.RequireManualBattles &&
           _strikeRound is {} request && input!=null && tc.Name=="battle_command" &&
           row.EmpireIndex==_empireIndex && row.Turn==_turn && source.Round==round && source.SubPhaseIndex==phase)
        {
            string? body=inspected?.ToolCallId is {Length:>0} id && committed.TryGetValue(id,out var rendered)
                ? rendered.TrimEnd() : null;
            _recorder.ExpiredPanels.StageStrike(request,profile,source,batch,row,input,result,inspected,body);
            if(request is ExpiredPanelReads.TacticalRequest tactic && !_ctx.NeedsFreshViewBeforeNextMutation)
                tactic.Observe(profile,source,batch,row,input,result,committed);
        }
        return tc.Name=="view_panel" && committed.Count==1 ? row : null;
    }

    private void FinishWake(WakeToolReceipts receipts,bool allowMove)
    {
        receipts.KeepUndelivered(allowMove);
        if(allowMove && _strikeRound is {} request)
            _recorder.ExpiredPanels.CloseStrike(_empireIndex,request);
    }
}

// Share the recorder's session identity and frozen, scoped clocks with the expired-panel guard.
// No strike can populate or read the pending panel count. Only own historical figures survive.
internal sealed partial class ExpiredPanelReads
{
    internal const string StrikeHeader="[Past own attack T";
    private sealed record Strike(Clock At,int Start,decimal Prior,decimal Later,string Model,DateTimeOffset Recorded,string? LostActor);
    private sealed record LastCall(object Token,Strike? Item=null,bool Closed=false,
        SignedPeace? Peace=null,bool PeaceSeen=false,SignedPeace? OfferedPeace=null,
        OfferWindow? Window=null,OfferWindow? IgnoreWindow=null,WakeOffer? Reply=null,WakeOffer? OfferedReply=null,
        GiftDecision? GiftWindow=null,GiftFact? Gift=null,bool GiftSeen=false,GiftWire? GiftWire=null);
    private readonly Dictionary<int,LastCall> strikes=[];

    internal void StageStrike(object request,LlmEndpointProfile profile,LlmCallAuditRecord source,
        LlmStreamCallResult batch,ToolCallAuditLine row,EmpireCompleteHumanView input,ToolProcessOutcome result,
        ToolCallAuditLine? inspected=null,string? panelText=null)
    {
        try
        {
            if(source is not {Succeeded:true,ParseSucceeded:true,WireMatches:true,HttpStatusCode:200,
                   StreamRequested:false,FinishReason:"tool_calls",CommandCount:1,CallSequence:>0,PhaseKind:"WakeUp",
                   SubPhaseIndex:>1,Round:>0,BudgetCheck:{Enforced:true,PreflightViolation:null},
                   RequestSha256:{Length:64},ReturnedToolDigests:{Length:1 or 2}} ||
               source.Turn!=row.Turn || source.EmpireIndex!=row.EmpireIndex || source.Round!=row.Round ||
               source.SubPhase!=source.SubPhaseIndex || source.CallSequence!=row.ProviderCallSequence ||
               source.RequestSha256.Any(ch=>!char.IsAsciiHexDigitUpper(ch)) ||
               source.ActiveTools?.Count(t=>t=="battle_command")!=1 || source.RequestedModel!=profile.Model ||
               source.ServedModel!=profile.Model || string.IsNullOrWhiteSpace(profile.Model) ||
               !batch.Succeeded || batch.ToolCalls is not {Count:1 or 2} calls ||
               calls.Count!=source.ReturnedToolDigests.Length || calls[^1].Id!=row.ToolCallId ||
               calls[^1].Name!=row.ToolName || calls[^1].ArgumentsJson!=row.ArgumentsJson ||
               !ProviderToolReceipt.Digests(batch).SequenceEqual(source.ReturnedToolDigests,StringComparer.Ordinal) ||
               Read(input,profile) is not {} pre || Read(result.UpdatedView,profile) is not {} post ||
               pre.Scope!=post.Scope || pre.Scope.Seat!=row.EmpireIndex || pre.Turn!=post.Turn || pre.Turn!=row.Turn ||
               source.TimestampUtc==default || source.TimestampUtc.Offset!=TimeSpan.Zero || source.TimestampUtc>=pre.At ||
               row.TimestampUtc.Offset!=TimeSpan.Zero || row.TimestampUtc<post.At)return;
            var loss=SimulationOrderToolHandler.StationaryLossRead(row,input,result);
            string? actor=null;
            if(loss.HasValue)
            {
                if(result.AuditedActions is not [(_,var ticket)] ||
                   ticket.ObservedTargetImpact?.Selection is not {Unit:>0,BattleGuid:>0} q ||
                   loss.Value.Before is <=0 or >1 || loss.Value.After!=0)return;
                actor=q.Unit.ToString(System.Globalization.CultureInfo.InvariantCulture);
                if(calls.Count==2 && !SameBattleInspection(source,calls[0],inspected,panelText,input,row,
                    q.BattleGuid.ToString(System.Globalization.CultureInfo.InvariantCulture),post.At))return;
            }
            if(calls.Count==1 ? inspected!=null || panelText!=null : !loss.HasValue)return;
            if((loss ?? SimulationOrderToolHandler.StationaryRead(row,input,result)) is not {} hp)return;
            var note=new Strike(post,pre.Frame,hp.Before,hp.After,profile.Model,row.TimestampUtc,actor);
            lock(strikes)
                if(strikes.TryGetValue(row.EmpireIndex,out var slot) && ReferenceEquals(slot.Token,request) && !slot.Closed)
                    strikes[row.EmpireIndex]=slot.Item==null ? slot with{Item=note} : slot with{Item=null,Closed=true};
        }
        // A supplementary notice cannot fail or repeat a committed order.
        catch(Exception e) when(e is not (OutOfMemoryException or OperationCanceledException))
        {
            // A failed read cannot leave its own previous draft eligible for release.
            lock(strikes)
                foreach(var pair in strikes)
                    if(ReferenceEquals(pair.Value.Token,request)){
                        strikes.Remove(pair.Key);
                        break;
                    }
        }
    }

    internal void CloseStrike(int seat,object request)
    {
        lock(strikes)
            if(strikes.TryGetValue(seat,out var slot) && ReferenceEquals(slot.Token,request))
            {
                if(!slot.Closed && request is TacticalRequest tactic)tactic.Seal();
                strikes[seat]=slot with{Closed=true,Window=null,IgnoreWindow=null,Reply=slot.Closed?null:slot.Reply,
                    GiftWindow=null,Gift=slot.Closed?null:slot.Gift};
            }
    }

    // A quoted mailbox label is not a host notice. Exempt only an exact replay
    // of this viewer's already rendered L3. No inexact or truncated reconstruction.
    private static bool StrikeConflict(string prompt,EmpireCompleteHumanView view,bool high)=>
        ReminderConflict(prompt,view,high,null);

    private static bool ReminderConflict(string prompt,EmpireCompleteHumanView view,bool high,string? agreementMarker)
    {
        bool Marker(ReadOnlySpan<char> s)=>agreementMarker!=null
            ? s.Contains(agreementMarker,StringComparison.OrdinalIgnoreCase)
            : s.Contains(StrikeHeader,StringComparison.OrdinalIgnoreCase) ||
              s.Contains("[Own moves T",StringComparison.OrdinalIgnoreCase) || s.Contains(Header,StringComparison.OrdinalIgnoreCase);
        if(!Marker(prompt))return false;
        const string mail="<!-- LAYER 3: DIPLOMATIC MESSAGES -->\n";
        string nl=Environment.NewLine,edge=nl+nl+"---"+nl+nl;
        string end=edge+"<!-- LAYER 4: PERSISTENT CROSS-TURN STRATEGIC MEMORY NOTEBOOK -->";
        int a=prompt.IndexOf(mail,StringComparison.Ordinal),b=prompt.IndexOf(end,StringComparison.Ordinal);
        if(a<edge.Length || b<=a+mail.Length || a!=prompt.LastIndexOf(mail,StringComparison.Ordinal) ||
           b!=prompt.LastIndexOf(end,StringComparison.Ordinal) || !prompt.AsSpan(0,a).EndsWith(edge,StringComparison.Ordinal) ||
           Marker(prompt.AsSpan(0,a)) || Marker(prompt.AsSpan(b)))return true;
        var body=prompt.AsSpan(a+mail.Length,b-a-mail.Length);
        // Render strips one final newline. If the exact excerpt will not replay, keep the original veto.
        var replay=HumankindArena.CliHost.DiplomaticMailbox.Render(view,null,prompt:true,reportPages:null,
            promptChars:checked(body.Length+nl.Length),pageSize:null,highCapacity:high);
        return !body.SequenceEqual(replay.AsSpan());
    }

    // Retire the previous opportunity before any new same-seat request, including
    // another wake or a failed attempt. Only a clean first ordinary opening can display it.
    internal string NewRequest(object request,bool ordinary,string prompt,List<LlmChatMessage> messages,
        EmpireCompleteHumanView current,int turn,int seat,LlmEndpointProfile profile,
        EmpireTurnToolSession.SessionBudgetResolution budget,int? window,IReadOnlyList<object> tools,int offset,
        int wakePhase=0,int wakeRound=0)
    {
        Strike? note;
        GiftFact? gift;
        bool reply=!ordinary && wakePhase>1 && wakeRound>0;
        var giftWindow=GiftWindow(reply,current,profile,turn,seat,wakePhase,wakeRound);
        var source=reply ? CounterDecision(current,profile,turn,seat,wakePhase,wakeRound) : null;
        var ignore=reply ? IgnoreDecision(current,profile,turn,seat,wakePhase,wakeRound) : null;
        lock(strikes)
        {
            strikes.TryGetValue(seat,out var prior);
            if(request is TacticalRequest next && prior is {Closed:true,Token:TacticalRequest previous})
                next.Receive(previous);
            strikes[seat]=new(request,GiftWindow:giftWindow,OfferedPeace:ordinary && prior is {Closed:true,Item:null} &&
                !ReferenceEquals(request,prior.Token) ? prior.Peace : null,Window:source,IgnoreWindow:ignore,
                OfferedReply:ordinary && prior is {Closed:true,Item:null,PeaceSeen:false} &&
                    !ReferenceEquals(request,prior.Token) ? prior.Reply : null);
            if(!ordinary || prior is not {Closed:true} || ReferenceEquals(request,prior.Token))return prompt;
            note=prior.Item;
            gift=prior is {Item:null,Peace:null,PeaceSeen:false,Reply:null}?prior.Gift:null;
        }
        if(note==null)return gift==null?prompt:
            OfferGift(gift,request,prompt,messages,current,turn,seat,profile,budget,window,tools,offset);
        try
        {
            var at=note.At;
            if((long)at.Turn+1!=turn || at.Scope.Seat!=seat || note.Model!=profile.Model ||
               Read(current,profile) is not {} next || next.Turn!=turn || next.Scope!=at.Scope ||
               current.Meta.IsReady!=false || next.Frame<=at.Frame || next.Observation<=at.Observation ||
               next.At<=note.Recorded || offset!=prompt.Length || string.IsNullOrWhiteSpace(prompt) ||
               StrikeConflict(prompt,current,budget.Policy.IsHighCapacity) || budget.BudgetMode!="EqualBudgetResearch" ||
               messages is not [{Role:"system"},{Role:"user",Content:{} original}] || original!=prompt ||
               tools is not {Count:>0})return prompt;
            string line=note.LostActor is {} unit ? FormattableString.Invariant(
                $"\n{StrikeHeader}{at.Turn} E{seat}] After attack_unit, your report marked battleUnitId={unit} Dead. HP was {note.Prior*100:G29}% at F{note.Start} and 0% at F{at.Frame}. Battle outcome unconfirmed. Check current controls.\n")
                : FormattableString.Invariant(
                $"\n{StrikeHeader}{at.Turn} E{seat}] Your attack_unit was recorded. Your unit had {note.Prior*100:G29}% HP at F{note.Start} and {note.Later*100:G29}% at F{at.Frame}. Past readings only. They do not establish the battle result. Check current controls before new orders.\n");
            if(line.Length>224 || (long)prompt.Length+line.Length>budget.Policy.TargetUserPromptChars)return prompt;
            string candidate=prompt+line;
            string body=OpenAiStreamingClient.BuildChatCompletionsPayloadJson(profile,
                [messages[0],new LlmChatMessage{Role="user",Content=candidate}],false,tools,"auto",true);
            if(RequestBudgetCheck.Measure(budget,window,profile,body) is not {Enforced:true,PreflightViolation:null})return prompt;
            messages[1].Content=candidate;
            return candidate;
        }
        catch(Exception e) when(e is not (OutOfMemoryException or OperationCanceledException)){return prompt;}
    }
}
