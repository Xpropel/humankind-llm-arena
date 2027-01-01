using System.Globalization;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;

// A final reply-only action has no ordinary tool recipient in that session.
// Keep one numeric fact on the last request. No view, wire, review token or alert survives.
internal sealed partial class ExpiredPanelReads
{
    private sealed record GiftFact(Clock End,DateTimeOffset Logged,string Model,int From,decimal Amount,long Sequence,string Receipt);
    private sealed record GiftQuote(int From,int Proposed,decimal Cash,string ReviewDigest);
    private sealed record GiftDecision(Clock Start,int Phase,int Round,GiftQuote[] Quotes);

    private static decimal? OwnMoney(EmpireCompleteHumanView v)
    {
        if(v.Economy is not {FixedPointScale:1000,MoneyStockRaw:int raw,MoneyStockExact:decimal exact,
            MoneyStock:float shown} || !BalanceReading.Consistent(shown,exact,raw,1000))return null;
        return exact;
    }

    private static GiftQuote? OwnGift(EmpireCompleteHumanView view,int peer)
    {
        if(view.Diplomacy?.MajorRelations?.Where(r=>r.OtherEmpireIndex==peer).Take(2).ToArray() is not
               [{IsFullyKnown:true,OtherIsAlive:true,AvailableActions:{} actions}] ||
           actions.Count(x=>x.Action=="AcceptGift")!=1 || !EnginePanelInspector.GiftReplyOffered(view,peer,"AcceptGift") ||
           BilateralOrderRules.Incoming(view,peer) is not {MoneyExact:decimal cash,InfluenceExact:0,AvailableEntities:{Count:0}} gift ||
           cash<=0m || decimal.Round(cash,3)!=cash || gift.ProposedAtTurn<1 || gift.ProposedAtTurn>view.Meta.Turn ||
           BilateralOrderRules.Gift(view.Meta.EmpireIndex,peer,gift) is not {Length:64} review)return null;
        return new(peer,gift.ProposedAtTurn,cash,MarchReading.Digest(review));
    }
    private GiftDecision? GiftWindow(bool reply,EmpireCompleteHumanView view,LlmEndpointProfile profile,
        int turn,int seat,int phase,int round)
    {
        if(!reply)return null;
        try{
            if(Read(view,profile) is not {} at || at.Turn!=turn || at.Scope.Seat!=seat ||
               view.Diplomacy?.PendingGifts is not {Count:>0} gifts)return null;
            var quotes=gifts.Where(x=>x.OtherEmpireIndex==seat && !x.IsInitiator)
                .Select(x=>OwnGift(view,x.InitiatorEmpireIndex)).OfType<GiftQuote>().ToArray();
            return quotes.Length==0?null:new GiftDecision(at,phase,round,quotes);
        }
        catch(Exception ex) when(ex is not (OperationCanceledException or OutOfMemoryException)){
            WarnCounterOmitted("gift decision");
            return null;
        }
    }
    private const string GiftHeader="[Past incoming gift T";

    internal void StageGift(object token,int seat,int turn,int phase,int round,LlmEndpointProfile profile,
        LlmCallAuditRecord source,LlmStreamCallResult batch,ToolCallAuditLine row,
        EmpireCompleteHumanView input,ToolProcessOutcome outcome,string committed)
    {
        GiftDecision window;
        lock(strikes){
            if(!strikes.TryGetValue(seat,out var previous) || previous.Closed ||
               !ReferenceEquals(previous.Token,token) || previous.GiftWindow is not {} valid)return;
            window=valid;
        }
        GiftFact? fact=null;
        try{
            if(source.EmpireIndex==seat && source.Turn==turn && source.SubPhaseIndex==phase && source.Round==round &&
               phase==window.Phase && round==window.Round && source.DecisionView is {} start &&
               start.Frame==window.Start.Frame && start.SeatObservation==window.Start.Observation &&
               start.CapturedAtUtc==window.Start.At && Read(input,profile)?.Scope==window.Start.Scope)
                fact=ReadGift(profile,source,batch,row,input,outcome,committed,window);
        }
        catch(Exception ex) when(ex is not (OperationCanceledException or OutOfMemoryException)){
            WarnCounterOmitted("gift capture");
        }
        lock(strikes){
            if(!strikes.TryGetValue(seat,out var current) || current.Closed ||
                !ReferenceEquals(current.Token,token) || !ReferenceEquals(current.GiftWindow,window))return;
            strikes[seat]=current with{Gift=current.GiftSeen?null:fact,GiftSeen=true};
        }
    }

    private GiftFact? ReadGift(LlmEndpointProfile profile,LlmCallAuditRecord source,LlmStreamCallResult batch,
        ToolCallAuditLine row,EmpireCompleteHumanView input,ToolProcessOutcome outcome,string committed,GiftDecision window)
    {
        int seat=source.EmpireIndex,turn=source.Turn;
        if(source is not {PhaseKind:"WakeUp",SubPhaseIndex:>1,Round:>0,CallSequence:>0,CommandCount:1,
               Succeeded:true,ParseSucceeded:true,WireMatches:true,Attempts:1,StreamRequested:false,HttpStatusCode:200,
               FinishReason:"tool_calls",RequestSha256:{Length:64},ReturnedToolDigests:{Length:1},
               DecisionView:{Schema:1} decision,BudgetCheck:{Enforced:true,PreflightViolation:null}} ||
           source.SubPhase!=source.SubPhaseIndex || source.ActiveTools?.Count(x=>x=="diplomacy")!=1 ||
           string.IsNullOrWhiteSpace(profile.Model) || source.RequestedModel!=profile.Model ||
           source.ServedModel!=profile.Model || source.OutputCapExceeded==true ||
           batch is not {Succeeded:true,HttpStatusCode:200,Attempts:1,FinishReason:"tool_calls",
               RequestPayloadJson:{Length:>0} payload,ToolCalls:[{Name:"diplomacy"} call]} ||
           MatchTelemetryRecorder.ComputeAuditWireMatches(batch,profile)!=true || source.BudgetCheck!=batch.BudgetCheck ||
           MarchReading.Digest(payload)!=source.RequestSha256 ||
           !ProviderToolReceipt.Digests(batch).SequenceEqual(source.ReturnedToolDigests,StringComparer.Ordinal) ||
           row is not {ToolName:"diplomacy",Succeeded:true,VerifiedActions:1,OrderRows:1,PendingVerification:false,
               IsEndTurnGate:false,DegradedSoftGatePass:false,Delivery:{Schema:1} delivery,
               Observation:{ActionIds:[var id],Returned:{} last} observation} ||
           row.EmpireIndex!=seat || row.Turn!=turn || row.Round!=source.Round || row.ReceiptId is not {Length:32} rid ||
           !rid.All(char.IsAsciiHexDigitLower) ||
           row.ProviderCallSequence!=source.CallSequence || !string.IsNullOrEmpty(row.ErrorCode) ||
           string.IsNullOrWhiteSpace(id) || call.Id!=id || row.ToolCallId!=id || row.ArgumentsJson!=call.ArgumentsJson ||
           row.TargetKey!=outcome.TargetKey || outcome.ReadAlert!=null || !outcome.Succeeded ||
           outcome.UpdatedView is not {} final || outcome.AuditedActions is not [var action] ||
           action.Cmd is not {ActionType:"configure_gift",Parameters:{Count:3} p} cmd || cmd.ActionId!=id ||
           p.GetValueOrDefault("op")!="accept" ||
           !int.TryParse(p.GetValueOrDefault("otherEmpireIndex"),NumberStyles.None,CultureInfo.InvariantCulture,out int peer) ||
           row.TargetKey!=peer.ToString(CultureInfo.InvariantCulture) ||
           !ToolDeliveryProof.MatchesOfferSelection(call.ArgumentsJson,"AcceptGift",peer) ||
           action.Res is not {ActionType:"configure_gift",Succeeded:true,IsTimeout:false,OrderType:"OrderDiplomaticAction",
             OrderResponse:"Valid",PostOrderResponse:"Valid",PostOrderResponseValue:1,OutcomeKind:OrderOutcomeKind.Applied} ticket ||
           ticket.ActionId!=id || !string.IsNullOrEmpty(ticket.FailureCode) || ticket.EngineFailureFlags is {Count:>0} ||
           ticket.ValidationReadings is {Count:>0} || ticket.ValidationFrame.HasValue || !string.IsNullOrEmpty(ticket.ValidationStatus))
            return null;

        if(Read(input,profile) is not {} a || Read(final,profile) is not {} b || a.Scope!=b.Scope || a.Scope.Seat!=seat ||
           a.Turn!=turn || b.Turn!=turn || a.Frame>=b.Frame || a.Observation>=b.Observation || a.At>=b.At ||
           decision.Seat!=seat || decision.Turn!=turn || decision.Frame<0 || decision.Frame>a.Frame ||
           decision.SeatObservation<=0 || decision.SeatObservation>=a.Observation ||
           decision.CapturedAtUtc==default || decision.CapturedAtUtc.Offset!=TimeSpan.Zero ||
           decision.CapturedAtUtc>=source.TimestampUtc || source.TimestampUtc.Offset!=TimeSpan.Zero ||
           source.TimestampUtc>=a.At || row.TimestampUtc.Offset!=TimeSpan.Zero || row.TimestampUtc<b.At ||
           PlayerOrderObservation.Capture(seat,turn,input,outcome) is not {Returned:{} captured} expected ||
           observation.GameId!=expected.GameId || observation.LoadId!=expected.LoadId ||
           observation.EmpireIndex!=seat || observation.Turn!=turn || observation.InputFrame!=a.Frame ||
           observation.ReturnedFrame!=b.Frame || observation.Input.GetRawText()!=expected.Input.GetRawText() ||
           last.GetRawText()!=captured.GetRawText())return null;

        // The existing verifier can accept concurrent income. A historical amount here requires exact credit.
        if(OwnGift(input,peer) is not {} quote || window.Quotes.Count(q=>q==quote)!=1 ||
           p.GetValueOrDefault("review") is not {Length:64} review || MarchReading.Digest(review)!=quote.ReviewDigest ||
           OwnMoney(input) is not decimal before || OwnMoney(final) is not decimal after ||
           after-before!=quote.Cash || BalanceReading.Influence(input.Economy) is not decimal influence ||
           BalanceReading.Influence(final.Economy)!=influence)return null;
        var verified=SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(seat,cmd,ticket,input,final);
        if(verified.Outcome!=OrderOutcomeKind.Applied || verified.Feedback!=ticket.VerificationMessage)return null;
        string reply="SUCCESS: "+verified.Feedback;
        string body=committed.TrimEnd();
        if(row.StateDiffSummary!=reply || !delivery.HasFullBody(body) || body!=outcome.Feedback.TrimEnd() ||
           !body.StartsWith(reply,StringComparison.Ordinal) ||
           ToolDeliveryProof.Capture(body,seat,turn,input,final,call.Name,call.ArgumentsJson,action:id)
               ?.WithFramedOrder(call,outcome,input,seat,turn,body)!=delivery)return null;
        if(outcome.TurnAlert==null ? body!=reply :
           body.Length<=reply.Length || body[reply.Length]!='\n' ||
           ReadAlertBoundary.From(body[reply.Length..])!=outcome.TurnAlert)return null;
        return new GiftFact(b,row.TimestampUtc,profile.Model,peer,quote.Cash,source.CallSequence,rid);
    }

    private string OfferGift(GiftFact note,object token,string prompt,List<LlmChatMessage> messages,
        EmpireCompleteHumanView view,int turn,int seat,LlmEndpointProfile profile,
        EmpireTurnToolSession.SessionBudgetResolution budget,int? window,IReadOnlyList<object> tools,int offset)
    {
        try{
            var at=note.End;
            if((long)at.Turn+1!=turn || at.Scope.Seat!=seat || profile.Model!=note.Model ||
               Read(view,profile) is not {} now || now.Scope!=at.Scope || now.Turn!=turn ||
               now.Frame<=at.Frame || now.Observation<=at.Observation || now.At<=note.Logged ||
               view.Meta.IsReady!=false || offset!=prompt.Length || string.IsNullOrWhiteSpace(prompt) ||
               prompt.Contains(GiftHeader,StringComparison.OrdinalIgnoreCase) ||
               prompt.Contains("[Earlier ",StringComparison.OrdinalIgnoreCase) ||
               budget.BudgetMode!="EqualBudgetResearch" || tools is not {Count:>0} ||
               messages is not [{Role:"system",Content:{} system} root,{Role:"user",Content:{} original} target] ||
               original!=prompt || system.Contains(GiftHeader,StringComparison.OrdinalIgnoreCase) ||
               StrikeConflict(prompt,view,budget.Policy.IsHighCapacity) ||
               prompt.Contains(OwnWakeMove.Header,StringComparison.OrdinalIgnoreCase) ||
               prompt.Contains(OwnWakeCounter.Header,StringComparison.OrdinalIgnoreCase) ||
               prompt.Contains(note.Receipt,StringComparison.OrdinalIgnoreCase) ||
               system.Contains(note.Receipt,StringComparison.OrdinalIgnoreCase))return prompt;
            string line=FormattableString.Invariant(
                $"\n{GiftHeader}{at.Turn} E{seat} F{at.Frame}] You accepted a gift from E{note.From}. Your Money rose by {note.Amount:G29} then. Check current funds before spending.\n");
            if(line.Length>190 || (long)prompt.Length+line.Length>budget.Policy.TargetUserPromptChars)return prompt;
            string candidate=prompt+line;
            string payload=OpenAiStreamingClient.BuildChatCompletionsPayloadJson(profile,
                [new LlmChatMessage{Role="system",Content=system},new LlmChatMessage{Role="user",Content=candidate}],
                false,tools,"auto",true);
            if(RequestBudgetCheck.Measure(budget,window,profile,payload) is not {Enforced:true,PreflightViolation:null})return prompt;
            static bool Same(LlmChatMessage actual,LlmChatMessage saved,string role,string content)=>
                ReferenceEquals(actual,saved) && saved.Role==role && ReferenceEquals(saved.Content,content) &&
                saved.ToolCalls==null && saved.ToolCallId==null && saved.Name==null && saved.ReasoningContent==null;
            lock(strikes){
                if(!strikes.TryGetValue(seat,out var slot) || !ReferenceEquals(slot.Token,token) || slot.Closed ||
                   messages.Count!=2 || !Same(messages[0],root,"system",system) || !Same(messages[1],target,"user",original))
                    return prompt;
                var attestation=new GiftOpeningStamp(1,note.Receipt,prompt.Length,MarchReading.Digest(prompt));
                var clock=new DecisionViewStamp(1,turn,seat,now.Frame,now.Observation,now.At);
                strikes[seat]=slot with{GiftWire=new(MarchReading.Digest(payload),clock,note.Sequence,note.Model,attestation)};
                target.Content=candidate;
                return candidate;
            }
        }
        catch(Exception ex) when(ex is not (OperationCanceledException or OutOfMemoryException)){
            WarnCounterOmitted("gift opening");
            return prompt;
        }
    }
}
