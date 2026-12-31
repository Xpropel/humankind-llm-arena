using System.Globalization;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;

internal sealed partial class ExpiredPanelReads
{
    private const string CounterMarker="[Past counter T";
    private const string CounterAction="CounterAgreement";
    private const string IgnoreAction="IgnoreAgreement";

    // Only fixed stage labels may reach diagnostics. A broken trace listener
    // must not block a normal decision or prevent the one-shot cleanup.
    private volatile bool counterTraceUnavailable;
    private void WarnCounterOmitted(string stage)
    {
        if(counterTraceUnavailable)return;
        try{
            System.Diagnostics.Trace.TraceWarning("[WakeMilitaryCounter] Skipped optional history during {0}.",stage);
        }catch(Exception ex) when(ex is not (OperationCanceledException or OutOfMemoryException)){
            counterTraceUnavailable=true;
        }
    }

    // The review belongs to the decision window only. No command, ticket,
    // message, wallet, peer view or receipt identifier crosses into the opening.
    private sealed record OfferWindow(Clock Decision,int Phase,int Round,int Peer,int Since,string Review);
    private abstract record WakeOffer(Clock End,int Start,int Peer,int Since,DateTimeOffset Logged,string Model);
    private sealed record MilitaryCounter(Clock End,int Start,int Peer,int Since,decimal Quote,
        DateTimeOffset Logged,string Model) : WakeOffer(End,Start,Peer,Since,Logged,Model);
    private sealed record CulturalRefusal(Clock End,int Start,int Peer,int Since,
        DateTimeOffset Logged,string Model) : WakeOffer(End,Start,Peer,Since,Logged,Model);

    private static MajorDiplomaticRelationDto? CounterOffer(EmpireCompleteHumanView view,int peer,bool returned)
    {
        int turn=view.Meta.Turn,seat=view.Meta.EmpireIndex;
        if(peer<0 || peer==seat || !OwnEmbassy(view,peer) ||
           SignedLevelReceipt.Read(view,peer) is not {DiplomaticState:"Peace",IsAtWar:false,
               TurnWhenStateBegun:>=0,Conflict:{RelationState:"Peace",Agreement:{TurnRefused:null} copy},
               CurrentLevels.Military:"Skirmish",NextLevels.Military:"NonAggression",
               MaximumLevels.Military:"NonAggression",PendingAgreementProposition:
               {Category:"Military",TurnRefused:null,BribeExact:decimal price} offer} r ||
           r.TurnWhenStateBegun>turn || offer.TurnProposed!=turn || offer.InitiatorEmpireIndex!=peer ||
           offer.SignerEmpireIndex!=(returned?peer:seat) || offer.Status!=(returned?"Countered":"Proposed") ||
           !OutgoingAgreement.Matches(offer,copy) || !BalanceReading.Consistent(offer.Bribe,price) ||
           price<=0 || price>=int.MaxValue/1000m || decimal.Round(price,3)!=price ||
           r.AvailableActions==null || r.AvailableActions.Any(x=>x==null) ||
           r.AvailableActions.Where(x=>x.Action==CounterAction).Take(2).ToArray() is not [var button] ||
           button is not {CanAfford:true,MoneyCost:null,MoneyCostExact:null,InfluenceCost:0,InfluenceCostExact:0} ||
           button.IsAvailable==returned || button.FailureFlags!=(returned?"WrongEmpire, AlreadyCountered":"None"))
            return null;
        return r;
    }

    // A simultaneous proposal from this seat to a different embassy is not an incoming choice.
    // Ignore it only if both current copies identify the same outgoing offer and its signer.
    private static bool OwnOutgoingMilitary(EmpireCompleteHumanView view,MajorDiplomaticRelationDto row,int turn,int seat)
    {
        int peer=row.OtherEmpireIndex;
        return peer>=0 && peer!=seat && view.Meta.EmpireIndex==seat && view.Meta.Turn==turn &&
            row.PendingAgreementProposition is {TurnRefused:null} p && p.InitiatorEmpireIndex==seat &&
            p.SignerEmpireIndex==peer && row.Conflict?.Agreement is {TurnRefused:null} &&
            OwnEmbassy(view,peer) && ReferenceEquals(SignedLevelReceipt.Read(view,peer),row) &&
            OutgoingAgreement.Status(view.Meta,row,"ProposeMilitaryAgreement",turn)=="Proposed";
    }

    private OfferWindow? CounterDecision(EmpireCompleteHumanView view,LlmEndpointProfile profile,
        int turn,int seat,int phase,int round)
    {
        try{
            if(view.Diplomacy?.MajorRelations?.Where(r=>r?.PendingAgreementProposition is
                   {Category:"Military",Status:"Proposed"} && !OwnOutgoingMilitary(view,r,turn,seat))
                   .Take(2).ToArray() is not [var selected] ||
               Read(view,profile) is not {} basis || basis.Turn!=turn || basis.Scope.Seat!=seat ||
               CounterOffer(view,selected.OtherEmpireIndex,false) is not {TurnWhenStateBegun:int since} prior ||
               BilateralOrderRules.Reply(seat,prior,CounterAction) is not {Length:64} review)return null;
            return new(basis,phase,round,selected.OtherEmpireIndex,since,review);
        }catch(Exception ex) when(ex is not (OperationCanceledException or OutOfMemoryException)){
            WarnCounterOmitted("decision capture");
            return null;
        }
    }

    // A peer proposed a Cultural upgrade during peace. A returned counteroffer
    // has different participants and never enters this history.
    private static bool CulturalLevel(MajorDiplomaticRelationDto r)=>r is
        {CurrentLevels.Cultural:"ClosedBorder",NextLevels.Cultural:"OpenBorder",MaximumLevels.Cultural:"OpenBorder"};

    private static MajorDiplomaticRelationDto? CulturalOffer(EmpireCompleteHumanView view,int peer,bool refused)
    {
        int seat=view.Meta.EmpireIndex,turn=view.Meta.Turn;
        if(peer<0 || peer==seat || !OwnEmbassy(view,peer) ||
           SignedLevelReceipt.Read(view,peer) is not {DiplomaticState:"Peace",IsAtWar:false,
               TurnWhenStateBegun:>=0,Conflict:{RelationState:"Peace",Agreement:
               {Category:"Cultural",TurnRefused:null,BribeExact:decimal price} copy}} r ||
           !CulturalLevel(r) || r.TurnWhenStateBegun>turn || copy.TurnProposed!=turn ||
           copy.Status!=(refused?"Refused":"Proposed") || copy.InitiatorEmpireIndex!=peer ||
           copy.SignerEmpireIndex!=seat || price<=0 || price>=int.MaxValue/1000m ||
           decimal.Round(price,3)!=price || !BalanceReading.Consistent(copy.Bribe,price) ||
           r.AvailableActions==null || r.AvailableActions.Any(x=>x==null) ||
           r.AvailableActions.Where(x=>x.Action==IgnoreAction).Take(2).ToArray() is not [var button] ||
           !button.CanAfford || button.IsAvailable==refused || button.FailureFlags!=(refused?"WrongTreatyStatus":"None"))
            return null;
        if(refused)return r.PendingAgreementProposition==null?r:null;
        return r.PendingAgreementProposition is {TurnRefused:null} pending && OutgoingAgreement.Matches(pending,copy)?r:null;
    }

    private OfferWindow? IgnoreDecision(EmpireCompleteHumanView view,LlmEndpointProfile profile,
        int turn,int seat,int phase,int round)
    {
        try{
            if(view.Diplomacy?.MajorRelations?.Where(r=>r?.PendingAgreementProposition is
                   {Category:"Cultural",Status:"Proposed"} p && p.SignerEmpireIndex==seat).Take(2).ToArray() is not [var selected] ||
               Read(view,profile) is not {} basis || basis.Turn!=turn || basis.Scope.Seat!=seat ||
               CulturalOffer(view,selected.OtherEmpireIndex,false) is not {TurnWhenStateBegun:int since} prior ||
               BilateralOrderRules.Reply(seat,prior,IgnoreAction) is not {Length:64} review)return null;
            return new(basis,phase,round,selected.OtherEmpireIndex,since,review);
        }catch(Exception ex) when(ex is not (OperationCanceledException or OutOfMemoryException)){
            WarnCounterOmitted("cultural decision capture");
            return null;
        }
    }

    // Share only the single-call envelope. Each action verifies its own transitions and exact signed text.
    private WakeOffer? ReadWakeOffer(OfferWindow window,string action,LlmEndpointProfile profile,
        LlmCallAuditRecord source,LlmStreamCallResult batch,ToolCallAuditLine row,
        EmpireCompleteHumanView input,ToolProcessOutcome outcome,string text)
    {
        var begin=window.Decision;
        int seat=begin.Scope.Seat,turn=begin.Turn,peer=window.Peer;
        string partner=peer.ToString(CultureInfo.InvariantCulture);
        if(source is not {PhaseKind:"WakeUp",SubPhaseIndex:>1,Round:>0,CallSequence:>0,CommandCount:1,
                Succeeded:true,Attempts:1,HttpStatusCode:200,StreamRequested:false,WireMatches:true,
                ParseSucceeded:true,FinishReason:"tool_calls",ReturnedToolDigests:{Length:1},
                BudgetCheck:{Enforced:true,PreflightViolation:null},RequestSha256:{Length:64}} ||
           action is not (CounterAction or IgnoreAction) || action==IgnoreAction && source.DecisionView==null ||
           source.OutputCapExceeded==true || !string.IsNullOrEmpty(source.ErrorMessage) ||
           !string.IsNullOrEmpty(source.ParseError) || source.SubPhase!=window.Phase ||
           source.SubPhaseIndex!=window.Phase || source.Round!=window.Round || source.EmpireIndex!=seat ||
           source.Turn!=turn || source.ActiveTools.Count!=source.ActiveToolCount ||
           source.ActiveTools.Count(k=>k=="diplomacy")!=1 || string.IsNullOrWhiteSpace(profile.Model) ||
           source.RequestedModel!=profile.Model || source.ServedModel!=profile.Model ||
           source.TimestampUtc.Offset!=TimeSpan.Zero || source.TimestampUtc<=begin.At ||
           source.DecisionView is {} mark && (mark.CapturedAtUtc.Offset!=TimeSpan.Zero ||
               mark!=new DecisionViewStamp(1,turn,seat,begin.Frame,begin.Observation,begin.At)) ||
           batch is not {Succeeded:true,HttpStatusCode:200,Attempts:1,FinishReason:"tool_calls",
               ToolCalls:[{Name:"diplomacy"} call],RequestPayloadJson:{Length:>0} payload} ||
           !string.IsNullOrEmpty(batch.ErrorMessage) || batch.OutputCapExceeded==true ||
           source.BudgetCheck!=batch.BudgetCheck || source.RequestSha256!=MarchReading.Digest(payload) ||
           MatchTelemetryRecorder.ComputeAuditWireMatches(batch,profile)!=true ||
           !ProviderToolReceipt.Digests(batch).SequenceEqual(source.ReturnedToolDigests,StringComparer.Ordinal) ||
           !ToolDeliveryProof.MatchesOfferSelection(call.ArgumentsJson,action,peer))return null;

        if(row is not {Succeeded:true,ToolName:"diplomacy",OrderRows:1,VerifiedActions:1,
               IsEndTurnGate:false,DegradedSoftGatePass:false,PendingVerification:false,
               Delivery:{Schema:1} proof,ReceiptId:{Length:32} receipt,Observation:{ActionIds:[var id]} obs} ||
           !Guid.TryParseExact(receipt,"N",out var key) || key==Guid.Empty || !string.IsNullOrEmpty(row.ErrorCode) ||
           row.EmpireIndex!=seat || row.Turn!=turn || row.Round!=source.Round || row.ProviderCallSequence!=source.CallSequence ||
           string.IsNullOrWhiteSpace(id) || id!=call.Id || id!=row.ToolCallId || row.ArgumentsJson!=call.ArgumentsJson ||
           row.TargetKey!=partner || row.StateDiffSummary!=text || proof.BodyChars!=text.Length || !proof.HasFullBody(text) ||
           outcome is not {Succeeded:true,UpdatedView:{} after,ReadAlert:null,TurnAlert:null,
               AuditedActions:[{Cmd:{} cmd,Res:{} ticket}]} || !string.IsNullOrEmpty(outcome.ErrorCode) ||
           outcome.TargetKey!=partner || outcome.Feedback!=text || cmd.ActionId!=id || ticket.ActionId!=id ||
           cmd.ActionType!="diplomatic_action" || ticket.ActionType!=cmd.ActionType || ticket.OrderType!="OrderDiplomaticAction" ||
           cmd.Parameters is not {Count:3} p || p.Keys.Any(k=>k is not ("action" or "otherEmpireIndex" or "review")) ||
           p["action"]!=action || p["otherEmpireIndex"]!=partner || p["review"]!=window.Review ||
           !ticket.Succeeded || ticket.IsTimeout || OrderAudit.Kind(ticket)!=OrderAudit.Applied ||
           ticket.OrderResponse!="Valid" || ticket.PostOrderResponse!="Valid" || ticket.PostOrderResponseValue!=1 ||
           !string.IsNullOrEmpty(ticket.FailureCode) || ticket.EngineFailureFlags is {Count:>0} ||
           ticket.ValidationFrame.HasValue || !string.IsNullOrEmpty(ticket.ValidationStatus) ||
           ticket.ValidationReadings is {Count:>0})return null;

        if(Read(input,profile) is not {} pre || Read(after,profile) is not {} post ||
           begin.Scope!=pre.Scope || pre.Scope!=post.Scope || pre.Turn!=turn || post.Turn!=turn ||
           pre.Frame<begin.Frame || pre.Observation<=begin.Observation || pre.At<=source.TimestampUtc ||
           post.Frame<=pre.Frame || post.Observation<=pre.Observation || post.At<=pre.At ||
           row.TimestampUtc.Offset!=TimeSpan.Zero || row.TimestampUtc<post.At ||
           obs.EmpireIndex!=seat || obs.Turn!=turn || obs.GameId!=input.Meta.GameId || obs.LoadId!=input.Meta.LoadId ||
           obs.InputFrame!=pre.Frame || obs.ReturnedFrame!=post.Frame ||
           PlayerOrderObservation.Capture(seat,turn,input,outcome) is not {Returned:{} end} recorded ||
           obs.Returned is not {} actual || actual.GetRawText()!=end.GetRawText() ||
           obs.Input.GetRawText()!=recorded.Input.GetRawText() ||
           proof.InputCapturedAtUtc?.Offset!=TimeSpan.Zero || proof.ReturnedCapturedAtUtc?.Offset!=TimeSpan.Zero ||
           proof!=ToolDeliveryProof.Capture(text,seat,turn,input,after,call.Name,call.ArgumentsJson,action:id))return null;

        if(action==IgnoreAction){
            if(CulturalOffer(input,peer,false) is not {} prior || CulturalOffer(after,peer,true) is not {} refused ||
               prior.TurnWhenStateBegun!=window.Since || refused.TurnWhenStateBegun!=window.Since ||
               BilateralOrderRules.Reply(seat,prior,IgnoreAction)!=window.Review ||
               prior.PendingAgreementProposition.BribeExact!=refused.Conflict.Agreement.BribeExact)return null;
            string reply=FormattableString.Invariant($"Confirmed IgnoreAgreement with E{peer}. State Peace -> Peace.");
            var verified=SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(seat,cmd,ticket,input,after);
            return verified.Outcome==OrderOutcomeKind.Applied && verified.Feedback==reply &&
                ticket.VerificationMessage==reply && text=="SUCCESS: "+reply
                ? new CulturalRefusal(post,pre.Frame,peer,window.Since,row.TimestampUtc,profile.Model) : null;
        }
        if(CounterOffer(input,peer,false) is not {} a || CounterOffer(after,peer,true) is not {} b ||
           a.TurnWhenStateBegun!=window.Since || b.TurnWhenStateBegun!=window.Since ||
           BilateralOrderRules.Reply(seat,a,CounterAction)!=window.Review ||
           a.PendingAgreementProposition.BribeExact is not decimal quote || b.PendingAgreementProposition.BribeExact!=quote ||
           input.Economy is not {FixedPointScale:1000,MoneyStockRaw:int raw,MoneyStockExact:decimal cash} first ||
           after.Economy is not {FixedPointScale:1000} last || last.MoneyStockRaw!=raw || last.MoneyStockExact!=cash ||
           !BalanceReading.Consistent(first.MoneyStock,cash,raw,1000) ||
           !BalanceReading.Consistent(last.MoneyStock,cash,raw,1000))return null;

        var check=SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(seat,cmd,ticket,input,after);
        string expected=FormattableString.Invariant($"Confirmed CounterAgreement with E{peer}. State Peace -> Peace. Military offer Countered. Awaiting E{peer}. Counter price {quote:G29}. Current agreement remains Skirmish.");
        return check.Outcome==OrderOutcomeKind.Applied && check.Feedback==expected &&
            ticket.VerificationMessage==expected && text=="SUCCESS: "+expected
            ? new MilitaryCounter(post,pre.Frame,peer,window.Since,quote,row.TimestampUtc,profile.Model) : null;
    }

    internal void StageWakeOffer(object token,int seat,LlmEndpointProfile profile,LlmCallAuditRecord source,
        LlmStreamCallResult batch,ToolCallAuditLine row,EmpireCompleteHumanView input,ToolProcessOutcome outcome,string text,string action)
    {
        LastCall owner;
        lock(strikes){
            if(!strikes.TryGetValue(seat,out var slot) || !ReferenceEquals(slot.Token,token))return;
            owner=slot;
        }
        var basis=action==IgnoreAction?owner.IgnoreWindow:owner.Window;
        WakeOffer? fact=null;
        try{
            if(basis!=null)fact=ReadWakeOffer(basis,action,profile,source,batch,row,input,outcome,text);
        }catch(Exception ex) when(ex is not (OperationCanceledException or OutOfMemoryException)){
            fact=null;
            WarnCounterOmitted("receipt verification");
        }
        // Consume both windows even when the observation is incomplete. A second
        // attempt on the same token cannot replace or resurrect a prior fact.
        lock(strikes){
            if(strikes.TryGetValue(seat,out var slot) && ReferenceEquals(slot.Token,token))
                strikes[seat]=slot with{Window=null,IgnoreWindow=null,Reply=!slot.Closed && ReferenceEquals(slot,owner)?fact:null};
        }
    }

    internal void AppendWakeOffer(object token,EmpireCompleteHumanView current,int seat,int turn,
        LlmEndpointProfile profile,EmpireTurnToolSession.SessionBudgetResolution budget,int? window,
        IReadOnlyList<object> tools,List<LlmChatMessage> messages,ref string prompt,int offset,
        string assembled,PromptSectionReport report)
    {
        WakeOffer note;
        LastCall owner;
        lock(strikes){
            if(!strikes.TryGetValue(seat,out var slot) || !ReferenceEquals(slot.Token,token) ||
               slot.Closed || slot.OfferedReply is not {} prior)return;
            owner=strikes[seat]=slot with{OfferedReply=null};
            note=prior;
        }
        try{
            var old=note.End;
            string original=prompt;
            // Read the new relationship only to prevent conflicting history.
            // Neither a later agreement nor a balance can establish payment.
            if(turn!=(long)old.Turn+1 || seat!=old.Scope.Seat || note.Model!=profile.Model ||
               Read(current,profile) is not {} now || now.Scope!=old.Scope || now.Turn!=turn ||
               now.Frame<=old.Frame || now.Observation<=old.Observation || now.At<=note.Logged ||
               current.Meta.IsReady!=false || !OwnEmbassy(current,note.Peer) ||
               SignedLevelReceipt.Read(current,note.Peer) is not {DiplomaticState:"Peace",IsAtWar:false,
                   PendingAgreementProposition:null,Conflict:{RelationState:"Peace",Agreement:null}} peer ||
               peer.TurnWhenStateBegun!=note.Since || offset!=original.Length || !original.StartsWith(assembled,StringComparison.Ordinal) ||
               string.IsNullOrWhiteSpace(assembled) || report.TotalChars!=assembled.Length ||
               report.GuardLevel!=0 || report.GuardDemotions.Count!=0 || tools.Count==0 ||
               budget.BudgetMode!="EqualBudgetResearch" || !budget.Policy.IsHighCapacity || window is not >0 ||
               messages is not [{Role:"system",Content:{Length:>0} system} root,{Role:"user",Content:{} user} target] || user!=original ||
               messages.Any(m=>m.ToolCalls!=null || m.ToolCallId!=null || m.Name!=null || m.ReasoningContent!=null) ||
               system.Contains(CounterMarker,StringComparison.OrdinalIgnoreCase) ||
               new[]{CounterMarker,OwnWakeCounter.Header,OwnWakeMove.Header,StrikeHeader,Header,"[Own moves T","[Prior buyout T",
                   "[Earlier agreement result","[Earlier battle result","[Earlier queue result"}
                   .Any(k=>user.Contains(k,StringComparison.OrdinalIgnoreCase)))return;
            string line;
            if(note is CulturalRefusal){
                if(!CulturalLevel(peer) || new[]{"[Past ","[Earlier ","[Prior ","[Previous ","[Final batch "}
                    .Any(k=>user.Contains(k,StringComparison.OrdinalIgnoreCase) || system.Contains(k,StringComparison.OrdinalIgnoreCase)))return;
                line=FormattableString.Invariant($"\n[Past refusal T{old.Turn} E{seat} F{note.Start}-F{old.Frame}] You declined E{note.Peer}'s Cultural proposal (IgnoreAgreement). Your embassy showed Refused. Peace and ClosedBorder held then. Payment unverified.\n");
            }else if(note is MilitaryCounter counter && peer.CurrentLevels?.Military is "Skirmish" or "NonAggression"){
                line=FormattableString.Invariant($"\n{CounterMarker}{old.Turn} E{seat} F{note.Start}-F{old.Frame}] You countered E{note.Peer}'s Military offer. Quote {counter.Quote:G29} Money. Your balance matched at both readings. These readings do not confirm acceptance or payment.\n");
            }else return;
            long size=(long)original.Length+line.Length;
            if(line.Length>208 || size>Math.Min(report.EffectiveSoftBudgetChars,report.EffectiveTargetUserPromptChars) ||
               size>Math.Min(budget.Policy.SoftBudgetChars,budget.Policy.TargetUserPromptChars) ||
               size>Math.Min(budget.Policy.ContinuationTriggerChars,budget.Policy.ContinuationHardBudgetChars))return;
            string candidate=original+line;
            string wire=OpenAiStreamingClient.BuildChatCompletionsPayloadJson(profile,
                [new LlmChatMessage{Role="system",Content=system},new LlmChatMessage{Role="user",Content=candidate}],false,tools,"auto",true);
            if(RequestBudgetCheck.Measure(budget,window,profile,wire) is not {Enforced:true,PreflightViolation:null})return;
            lock(strikes){
                if(strikes.TryGetValue(seat,out var currentCall) && ReferenceEquals(currentCall,owner) &&
                   !currentCall.Closed && ReferenceEquals(currentCall.Token,token) && ReferenceEquals(prompt,original) &&
                   messages.Count==2 && ReferenceEquals(messages[0],root) && ReferenceEquals(messages[1],target) &&
                   root is {Role:"system",ToolCalls:null,ToolCallId:null,Name:null,ReasoningContent:null} &&
                   target is {Role:"user",ToolCalls:null,ToolCallId:null,Name:null,ReasoningContent:null} && ReferenceEquals(root.Content,system) &&
                   ReferenceEquals(target.Content,user))target.Content=prompt=candidate;
            }
        }catch(Exception ex) when(ex is not (OperationCanceledException or OutOfMemoryException)){
            WarnCounterOmitted("opening preparation");
        }
    }
}
