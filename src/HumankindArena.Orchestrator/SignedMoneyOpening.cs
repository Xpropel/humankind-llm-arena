using System.Runtime.CompilerServices;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public sealed partial class EmpireTurnToolSession
{
    private void RememberSignedMoney(WakeToolReceipts receipts,ToolCallAuditLine row,EmpireCompleteHumanView? input,
        ToolProcessOutcome outcome,LlmCallAuditRecord source,LlmStreamCallResult batch,LlmEndpointProfile profile,
        int round,int phase,IReadOnlyDictionary<string,string> committed)
    {
        if(!_replyOnly || phase<=1 || _spentRounds!=0 || _interruption!=null || _closing!=null ||
           _ctx.InputClosed || _ctx.LastRefreshFailed || _strikeRound is not {} token || input==null ||
           row.EmpireIndex!=_empireIndex || row.Turn!=_turn || source.Round!=round || source.SubPhaseIndex!=phase ||
           committed.Count!=1 || !committed.TryGetValue(row.ToolCallId,out var text) ||
           receipts.OnlyWakeSignature is not {Category:"Military" or "Cultural"} signed)return;
        _recorder.ExpiredPanels.StageSignedMoney(token,signed,profile,source,batch,row,input,outcome,text);
    }

    private void ShowSignedMoney(WakeToolReceipts receipts,EmpireCompleteHumanView initial,
        EmpireCompleteHumanView current,LlmEndpointProfile profile,SessionBudgetResolution budget,
        DynamicToolPaletteSnapshot menu,List<LlmChatMessage> messages,ref string prompt,int offset,
        string assembled,PromptSectionReport report)
    {
        if(_replyOnly || _spentRounds!=0 || _closing!=null || _interruption!=null || _ctx.InputClosed ||
           _ctx.LastRefreshFailed || _ctx.NeedsFreshViewBeforeNextMutation || !ReferenceEquals(initial,current) ||
           _strikeRound is not {} token || _config.ContextBudget?.EqualBudgetResearchMode!=true)return;
        _recorder.ExpiredPanels.AddSignedMoney(receipts,token,current,_empireIndex,_turn,profile,budget,
            _config.ContextBudget.ContextWindowTokens,menu.OpenAiTools,messages,ref prompt,offset,assembled,report);
    }
}

// This is a pair of readings by the signer. Neither the price nor the net change is a transfer receipt.
internal sealed partial class ExpiredPanelReads
{
    private const string WalletHeader="[Past own balance T";
    private sealed record WalletFact(SignedLevelReceipt Signature,Clock End,int Start,string Model,
        DateTimeOffset Committed,decimal Price,decimal Before,decimal After);
    private sealed record WalletSlot(WalletFact? Fact);

    // Key by existing request objects, then by the single receiving session. No persisted identifiers,
    // views, prompts or notification text. A later same-seat request replaces the source token.
    private readonly ConditionalWeakTable<object,WalletSlot> wallets=new();

    private static decimal? WalletAmount(EmpireCompleteHumanView view)
    {
        if(view.Economy is not {FixedPointScale:1000,MoneyStockRaw:int raw,MoneyStockExact:decimal amount} e ||
           raw<0 || !BalanceReading.Consistent(e.MoneyStock,amount,raw,1000))return null;
        return amount;
    }

    private static bool MatchesSignBody(LlmToolCall call,ToolCallAuditLine row,ToolProcessOutcome outcome,
        EmpireCompleteHumanView input,SignedLevelReceipt signed,string committed)
    {
        var final=outcome.UpdatedView;
        if(row.Delivery is not {Schema:1} proof || outcome.ReadAlert!=null ||
           outcome.AuditedActions is not [{Cmd:{} cmd,Res:{} result}] ||
           cmd.ActionId!=call.Id || result.ActionId!=call.Id ||
           cmd.Parameters?.Keys.Any(k=>k is not ("action" or "otherEmpireIndex" or "review"))!=false ||
           result.ValidationReadings is {Count:>0} || result.ValidationFrame.HasValue || !string.IsNullOrEmpty(result.ValidationStatus) ||
           !ToolDeliveryProof.MatchesOfferSelection(call.ArgumentsJson,"SignAgreement",signed.Peer) ||
           !ToolDeliveryProof.ExactSignedOrder(call,cmd,result,input,final,"",""))return false;
        string reply="SUCCESS: "+result.VerificationMessage;
        string body=committed.TrimEnd();
        if(row.StateDiffSummary!=reply || proof.BodyChars!=body.Length || !proof.HasFullBody(body) ||
           body!=outcome.Feedback.TrimEnd() || !body.StartsWith(reply,StringComparison.Ordinal) ||
           ToolDeliveryProof.Capture(body,signed.Seat,signed.Turn,input,final,call.Name,call.ArgumentsJson,action:call.Id)
               ?.WithFramedOrder(call,outcome,input,signed.Seat,signed.Turn,body)!=proof)return false;
        if(outcome.TurnAlert==null)return proof.OrderText==null && body==reply;
        // Only use the existing host boundary. Never parse money or acceptance out of a notice.
        return proof.OrderText is {Schema:1,Action:"diplomatic_action",Leading:null,Trailing:{} tail} parts &&
            parts.Reply==ReadAlertBoundary.From(reply) && tail==outcome.TurnAlert &&
            tail.Chars==body.Length-reply.Length && ReadAlertBoundary.From(body[reply.Length..])==tail;
    }

    private WalletFact? ReadSignedMoney(SignedLevelReceipt signed,LlmEndpointProfile profile,
        LlmCallAuditRecord source,LlmStreamCallResult batch,ToolCallAuditLine row,EmpireCompleteHumanView input,
        ToolProcessOutcome outcome,string text)
    {
        int seat=signed.Seat,turn=signed.Turn,peer=signed.Peer;
        if(signed is not ({Category:"Military",From:"Skirmish",To:"NonAggression"} or
            {Category:"Cultural",From:"ClosedBorder",To:"OpenBorder"}) ||
           source is not {PhaseKind:"WakeUp",SubPhaseIndex:>1,Round:>0,CallSequence:>0,CommandCount:1,
               Succeeded:true,ParseSucceeded:true,WireMatches:true,Attempts:1,StreamRequested:false,HttpStatusCode:200,
               FinishReason:"tool_calls",RequestSha256:{Length:64},ReturnedToolDigests:{Length:1},
               BudgetCheck:{Enforced:true,PreflightViolation:null}} ||
           source.Turn!=turn || source.EmpireIndex!=seat || source.SubPhase!=source.SubPhaseIndex ||
           source.ActiveTools?.Count(x=>x=="diplomacy")!=1 || string.IsNullOrWhiteSpace(profile.Model) ||
           source.RequestedModel!=profile.Model || source.ServedModel!=profile.Model ||
           batch is not {Succeeded:true,HttpStatusCode:200,Attempts:1,FinishReason:"tool_calls",
               RequestPayloadJson:{Length:>0} payload,ToolCalls:[{Name:"diplomacy"} call]} ||
           MatchTelemetryRecorder.ComputeAuditWireMatches(batch,profile)!=true || source.OutputCapExceeded==true ||
           source.BudgetCheck!=batch.BudgetCheck ||
           MarchReading.Digest(payload)!=source.RequestSha256 ||
           !ProviderToolReceipt.Digests(batch).SequenceEqual(source.ReturnedToolDigests,StringComparer.Ordinal) ||
           row is not {ToolName:"diplomacy",Succeeded:true,VerifiedActions:1,OrderRows:1,PendingVerification:false,
               IsEndTurnGate:false,DegradedSoftGatePass:false,Observation:{ActionIds:[var id],Returned:{} last} observation} ||
           row.ReceiptId!=signed.Id || row.EmpireIndex!=seat || row.Turn!=turn || row.Round!=source.Round ||
           row.ProviderCallSequence!=source.CallSequence || !string.IsNullOrEmpty(row.ErrorCode) ||
           string.IsNullOrWhiteSpace(id) || call.Id!=id || row.ToolCallId!=id || row.ArgumentsJson!=call.ArgumentsJson ||
           row.TargetKey!=outcome.TargetKey || outcome.UpdatedView is not {} final ||
           SignedLevelReceipt.Capture(row.ReceiptId,seat,turn,input,outcome)!=signed ||
           !MatchesSignBody(call,row,outcome,input,signed,text))return null;

        if(Read(input,profile) is not {} a || Read(final,profile) is not {} b || a.Scope!=b.Scope ||
           !OwnEmbassy(input,peer) || !OwnEmbassy(final,peer) ||
           a.Frame>=b.Frame || a.Observation>=b.Observation || a.At>=b.At ||
           source.TimestampUtc==default || source.TimestampUtc.Offset!=TimeSpan.Zero || source.TimestampUtc>=a.At ||
           row.TimestampUtc.Offset!=TimeSpan.Zero || row.TimestampUtc<b.At ||
           PlayerOrderObservation.Capture(seat,turn,input,outcome) is not {Returned:{} captured} expected ||
           observation.GameId!=expected.GameId || observation.LoadId!=expected.LoadId ||
           observation.EmpireIndex!=seat || observation.Turn!=turn || observation.InputFrame!=a.Frame ||
           observation.ReturnedFrame!=b.Frame || observation.Input.GetRawText()!=expected.Input.GetRawText() ||
           last.GetRawText()!=captured.GetRawText())return null;

        if(SignedLevelReceipt.Read(input,peer) is not {DiplomaticState:"Peace",PendingAgreementProposition:
               {Status:"Countered",TurnRefused:null,BribeExact:decimal price} offer} old ||
           offer.Category!=signed.Category ||
           offer.InitiatorEmpireIndex!=seat || offer.SignerEmpireIndex!=seat || offer.TurnProposed!=turn ||
           price<=0 || price>=int.MaxValue || price*1000>=int.MaxValue || decimal.Round(price,3)!=price ||
           !BalanceReading.Consistent(offer.Bribe,price) || EmbassyBinding.SigningTransfer(input.Meta,old,"SignAgreement")!=price ||
           old.AvailableActions.Where(x=>string.Equals(x.Action?.Trim(),"SignAgreement",StringComparison.OrdinalIgnoreCase))
               .Take(2).ToArray() is not [{Action:"SignAgreement",InfluenceCostExact:0} button] ||
           button.MoneyCostExact!=price || !BalanceReading.Consistent(button.MoneyCost,price) ||
           !BalanceReading.Consistent(button.InfluenceCost,0m) ||
           WalletAmount(input) is not decimal before || WalletAmount(final) is not decimal after || before-after!=price)
            return null;
        return new(signed,b,a.Frame,profile.Model,row.TimestampUtc,price,before,after);
    }

    internal void StageSignedMoney(object request,SignedLevelReceipt signed,LlmEndpointProfile profile,
        LlmCallAuditRecord source,LlmStreamCallResult batch,ToolCallAuditLine row,EmpireCompleteHumanView input,
        ToolProcessOutcome outcome,string body)
    {
        WalletFact? fact=null;
        try{fact=ReadSignedMoney(signed,profile,source,batch,row,input,outcome,body);}
        catch(Exception e) when(e is not (OperationCanceledException or OutOfMemoryException))
        {
            WarnCounterOmitted("signing balance capture");
        }
        lock(strikes){
            if(!strikes.TryGetValue(signed.Seat,out var slot) || slot.Closed || !ReferenceEquals(slot.Token,request))return;
            if(wallets.Remove(request))fact=null;
            wallets.Add(request,new(fact));
        }
    }

    // Called after the existing history chose its receipts and before NewRequest retires the last token.
    internal void TakeSignedMoney(int seat,WakeToolReceipts receiving)
    {
        lock(strikes){
            if(!strikes.TryGetValue(seat,out var prior) || !wallets.TryGetValue(prior.Token,out var item))return;
            wallets.Remove(prior.Token);
            if(wallets.Remove(receiving) || !prior.Closed || prior.Item!=null || prior.Peace!=null ||
               item.Fact is not {} fact || !ReferenceEquals(receiving.OnlyOpeningSignature,fact.Signature))return;
            wallets.Add(receiving,item);
        }
    }

    internal bool AddSignedMoney(WakeToolReceipts receiving,object request,EmpireCompleteHumanView view,
        int seat,int turn,LlmEndpointProfile profile,EmpireTurnToolSession.SessionBudgetResolution budget,int? window,
        IReadOnlyList<object> tools,List<LlmChatMessage> messages,ref string prompt,int offset,
        string assembled,PromptSectionReport report)
    {
        WalletFact note;
        LastCall owner;
        lock(strikes){
            if(!wallets.TryGetValue(receiving,out var slot))return false;
            wallets.Remove(receiving);
            if(slot.Fact is not {} item || !strikes.TryGetValue(seat,out var now) ||
               now.Closed || !ReferenceEquals(now.Token,request))return false;
            owner=now;
            note=item;
        }
        try{
            var signature=note.Signature;
            string original=prompt;
            if(!ReferenceEquals(signature,receiving.OnlyOpeningSignature) || receiving.AgreementIds is not [var id] ||
               id!=signature.Id || (long)signature.Turn+1!=turn || profile.Model!=note.Model ||
               Read(view,profile) is not {} opened || opened.Scope!=note.End.Scope || !signature.Applies(view,seat,turn) ||
               view.Meta.IsReady!=false || opened.At<=note.Committed || !OwnEmbassy(view,signature.Peer) ||
               SignedLevelReceipt.Read(view,signature.Peer) is not {DiplomaticState:"Peace",IsAtWar:false,
                   PendingAgreementProposition:null,Conflict.Agreement:null} relation ||
               relation.CurrentLevels?.Level(signature.Category)!=signature.To ||
               messages is not [{Role:"system",Content:{Length:>0} system} root,{Role:"user",Content:{} user} target] ||
               user!=original || offset<assembled.Length || offset>=original.Length || string.IsNullOrWhiteSpace(assembled) ||
               !original.StartsWith(assembled,StringComparison.Ordinal) || report.TotalChars!=assembled.Length ||
               report.GuardLevel!=0 || report.GuardDemotions.Count!=0 || !report.WithinSoftBudget || !report.WithinTarget ||
               budget.BudgetMode!="EqualBudgetResearch" || !budget.Policy.IsHighCapacity || window is not >0 ||
               tools is not {Count:>0} || original[offset..]!="\n"+signature.HistoricalLine+"\n")return false;
            string prefix=original[..offset];
            foreach(string marker in new[]{id,WalletHeader,"[Earlier agreement result","[Earlier battle result","[Earlier queue result"})
                if(prefix.Contains(marker,StringComparison.OrdinalIgnoreCase) || system.Contains(marker,StringComparison.OrdinalIgnoreCase))
                    return false;
            string line=FormattableString.Invariant(
                $"\n{WalletHeader}{signature.Turn} E{seat} F{note.Start}-F{signature.Frame}] {signature.Category} counteroffer with E{signature.Peer} quoted {note.Price:G29} Money. Your Money then changed from {note.Before:G29} to {note.After:G29}. Cause unverified.");
            long length=(long)original.Length+line.Length;
            if(line.Length>210 || length>Math.Min(budget.Policy.TargetUserPromptChars,budget.Policy.SoftBudgetChars) ||
               length>Math.Min(report.EffectiveSoftBudgetChars,report.EffectiveTargetUserPromptChars) ||
               length>Math.Min(budget.Policy.ContinuationTriggerChars,budget.Policy.ContinuationHardBudgetChars))return false;
            string next=original.Insert(offset,line);
            string wire=OpenAiStreamingClient.BuildChatCompletionsPayloadJson(profile,
                [new LlmChatMessage{Role="system",Content=system},new LlmChatMessage{Role="user",Content=next}],false,tools,"auto",true);
            if(RequestBudgetCheck.Measure(budget,window,profile,wire) is not {Enforced:true,PreflightViolation:null})return false;
            // Serialization can outlive a request. Commit only to the exact, unchanged opening.
            static bool Same(LlmChatMessage actual,LlmChatMessage saved,string role,string content)=>
                ReferenceEquals(actual,saved) && saved.Role==role && ReferenceEquals(saved.Content,content) &&
                saved.ToolCalls==null && saved.ToolCallId==null && saved.Name==null && saved.ReasoningContent==null;
            lock(strikes){
                if(!strikes.TryGetValue(seat,out var current) || current.Closed ||
                   !ReferenceEquals(current,owner) || !ReferenceEquals(current.Token,request) ||
                   !ReferenceEquals(receiving.OnlyOpeningSignature,signature) || !ReferenceEquals(prompt,original) ||
                   messages.Count!=2 || !Same(messages[0],root,"system",system) || !Same(messages[1],target,"user",user))
                    return false;
                target.Content=prompt=next;
                return true;
            }
        }
        catch(Exception e) when(e is not (OperationCanceledException or OutOfMemoryException))
        {
            WarnCounterOmitted("signing balance opening");
            return false;
        }
    }
}
