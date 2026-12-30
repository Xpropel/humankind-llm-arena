using System.Globalization;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;

public sealed partial class EmpireTurnToolSession
{
    private ExpiredPanelReads.PeaceLink? OpenPeace(bool ordinary,int round,EmpireCompleteHumanView initial,
        EmpireCompleteHumanView current,LlmEndpointProfile profile,SessionBudgetResolution budget,
        DynamicToolPaletteSnapshot menu,List<LlmChatMessage> messages,ref string prompt,int offset)=>
        ordinary && round==1 && _closing==null && ReferenceEquals(current,initial) && _strikeRound is {} token
            ? _recorder.ExpiredPanels.AddPeace(token,current,_empireIndex,_turn,profile,budget,
                _config.ContextBudget?.ContextWindowTokens,menu.OpenAiTools,messages,ref prompt,offset) : null;
}

// Same recorder, last wake request, next ordinary opening only. Never persist
// a command, report, chat fragment, receipt text, profile or third-party view.
internal sealed partial class ExpiredPanelReads
{
    private sealed record SignedPeace(Clock End,int Peer,string Model,DateTimeOffset Committed,string Id);
    internal sealed record PeaceLink(string Id,ReadAlertBoundary Payload)
    {
        // The operator may link the old transaction to this new historical line
        // only if this exact two-message request actually returned successfully.
        internal string[]? Source(LlmStreamCallResult call,LlmEndpointProfile profile,bool accepted)=>
            accepted && call is {Succeeded:true,HttpStatusCode:200,Attempts:1,FinishReason:"tool_calls",RequestPayloadJson:{Length:>0} body,
                BudgetCheck:{Enforced:true,PreflightViolation:null}} &&
            MatchTelemetryRecorder.ComputeAuditWireMatches(call,profile)==true &&
            ReadAlertBoundary.From(body)==Payload ? [Id] : null;
    }

    private static bool OwnEmbassy(EmpireCompleteHumanView view,int peer)=>
        view.Diplomacy?.GrievanceViewerEmpireIndex==view.Meta.EmpireIndex &&
        PlayerViewBoundary.LeaderboardScope(view.Meta) &&
        view.Meta.KnownFameStandings.Any(x=>x.IsAlive && x.IsSelf) &&
        view.Meta.KnownFameStandings.Any(x=>x.EmpireIndex==peer && x.IsAlive && !x.IsSelf);

    private static bool PeaceShown(EmpireCompleteHumanView view,int peer,int since) =>
        OwnEmbassy(view,peer) && SignedLevelReceipt.Read(view,peer) is {DiplomaticState:"Peace",IsAtWar:false,
            WarStartingTurn:-1,WarInitiatorEmpireIndex:-1,Conflict:{RelationState:"Peace",Treaty:null},
            PendingTreatyPropositions:{Count:0},AvailableActions:{} actions} r &&
        r.TurnWhenStateBegun==since && !actions.Any(x=>x==null || x.Action=="SignTreaty" && x.IsAvailable);

    private static bool SignedText(ToolProcessOutcome outcome,string body,string verified)
    {
        var lead=outcome.ReadAlert;
        var tail=outcome.TurnAlert;
        int a=lead?.Chars??0,b=tail?.Chars??0;
        if(a is <0 or >8192 || b is <0 or >8192 || a+b>=body.Length || body!=outcome.Feedback.TrimEnd() ||
            body[a..(body.Length-b)]!="SUCCESS: "+verified.TrimEnd())return false;
        bool Notice(string part,bool leading,ReadAlertBoundary stamp)=>
            ReadAlertBoundary.From(part)==stamp && ToolDeliveryProof.NoticePart(part,leading) &&
            !part.Contains("Confirmed SignTreaty",StringComparison.OrdinalIgnoreCase) &&
            !part.Contains("[Earlier agreement result",StringComparison.OrdinalIgnoreCase);
        return (lead==null || Notice(body[..a],true,lead)) &&
            (tail==null || Notice(body[(body.Length-b)..],false,tail));
    }

    private SignedPeace? ReadPeace(LlmEndpointProfile profile,LlmCallAuditRecord source,LlmStreamCallResult batch,
        ToolCallAuditLine row,EmpireCompleteHumanView input,ToolProcessOutcome result,string body)
    {
        int seat=row.EmpireIndex,turn=row.Turn;
        if(source is not {PhaseKind:"WakeUp",SubPhaseIndex:>1,Round:>0,CallSequence:>0,CommandCount:1,
                ParseSucceeded:true,WireMatches:true,Succeeded:true,HttpStatusCode:200,StreamRequested:false,
                Attempts:1,FinishReason:"tool_calls",RequestSha256:{Length:64},ReturnedToolDigests:{Length:1},
                BudgetCheck:{Enforced:true,PreflightViolation:null}} ||
            source.SubPhase!=source.SubPhaseIndex || source.Turn!=turn || source.EmpireIndex!=seat ||
            source.Round!=row.Round || source.CallSequence!=row.ProviderCallSequence ||
            source.ActiveTools?.Count(x=>x=="diplomacy")!=1 || string.IsNullOrWhiteSpace(profile.Model) ||
            source.RequestedModel!=profile.Model || source.ServedModel!=profile.Model ||
            batch is not {Succeeded:true,HttpStatusCode:200,Attempts:1,FinishReason:"tool_calls",RequestPayloadJson:{Length:>0} payload,
                ToolCalls:[{Name:"diplomacy"} call]} || source.RequestSha256!=MarchReading.Digest(payload) ||
            MatchTelemetryRecorder.ComputeAuditWireMatches(batch,profile)!=true ||
            !ProviderToolReceipt.Digests(batch).SequenceEqual(source.ReturnedToolDigests,StringComparer.Ordinal) ||
            row is not {Succeeded:true,ToolName:"diplomacy",VerifiedActions:1,OrderRows:1,PendingVerification:false,
                IsEndTurnGate:false,DegradedSoftGatePass:false,Delivery:{Schema:1} proof,
                Observation:{ActionIds:[var id]} obs,ReceiptId:{Length:32} receipt} ||
            !Guid.TryParseExact(receipt,"N",out var key) || key==Guid.Empty || !string.IsNullOrEmpty(row.ErrorCode) ||
            string.IsNullOrWhiteSpace(id) || call.Id!=id || id!=row.ToolCallId || call.ArgumentsJson!=row.ArgumentsJson ||
            result is not {Succeeded:true,AuditedActions:[{Cmd:{} cmd,Res:{} ticket}],UpdatedView:{} final} ||
            !string.IsNullOrEmpty(result.ErrorCode) || row.TargetKey!=result.TargetKey || cmd.ActionId!=id || ticket.ActionId!=id ||
            cmd.ActionType!="diplomatic_action" || ticket.ActionType!=cmd.ActionType || ticket.OrderType!="OrderDiplomaticAction" ||
            ticket.IsTimeout || OrderAudit.Kind(ticket)!=OrderAudit.Applied || ticket.OrderResponse!="Valid" ||
            ticket.PostOrderResponse!="Valid" || ticket.PostOrderResponseValue!=1 || !string.IsNullOrEmpty(ticket.FailureCode) ||
            ticket.ValidationReadings is {Count:>0} || ticket.ValidationFrame.HasValue || !string.IsNullOrEmpty(ticket.ValidationStatus) ||
            ticket.EngineFailureFlags is {Count:>0} || cmd.Parameters is not {Count:3} p ||
            p.Keys.Any(k=>k is not ("action" or "otherEmpireIndex" or "review")) ||
            p.GetValueOrDefault("action")!="SignTreaty" || p.GetValueOrDefault("review") is not {Length:64} review ||
            !int.TryParse(p.GetValueOrDefault("otherEmpireIndex"),NumberStyles.None,CultureInfo.InvariantCulture,out int peer) ||
            peer==seat || peer<0 || peer>=input.Meta.NumberOfMajorEmpires ||
            p["otherEmpireIndex"]!=peer.ToString(CultureInfo.InvariantCulture) ||
            !ToolDeliveryProof.MatchesOfferSelection(call.ArgumentsJson,"SignTreaty",peer))return null;

        if(Read(input,profile) is not {} pre || Read(final,profile) is not {} post ||
            pre.Scope!=post.Scope || pre.Scope.Seat!=seat || pre.Turn!=turn || post.Turn!=turn ||
            pre.Frame>=post.Frame || pre.Observation>=post.Observation || pre.At>=post.At ||
            source.TimestampUtc==default || source.TimestampUtc.Offset!=TimeSpan.Zero || source.TimestampUtc>=pre.At ||
            row.TimestampUtc.Offset!=TimeSpan.Zero || row.TimestampUtc<post.At ||
            obs.Turn!=turn || obs.EmpireIndex!=seat || obs.GameId!=input.Meta.GameId || obs.LoadId!=input.Meta.LoadId ||
            obs.InputFrame!=pre.Frame || obs.ReturnedFrame!=post.Frame ||
            PlayerOrderObservation.Capture(seat,turn,input,result) is not {Returned:{} right} recorded ||
            obs.Returned is not {} observed || observed.GetRawText()!=right.GetRawText() ||
            obs.Input.GetRawText()!=recorded.Input.GetRawText() ||
            proof.BodyChars!=body.Length || !proof.HasFullBody(body) ||
            proof!=ToolDeliveryProof.Capture(body,seat,turn,input,final,call.Name,call.ArgumentsJson,action:id) ||
            !OwnEmbassy(input,peer) ||
            SignedLevelReceipt.Read(input,peer) is not {DiplomaticState:"War",IsAtWar:true,WarStartingTurn:>=0,
                Conflict:{RelationState:"War",Treaty:{Category:"EndWar",Status:"Proposed",TurnRefused:null} fact},
                PendingTreatyPropositions:[{TreatyType:"EndWar",PropositionStatus:"Proposed"} term]} old ||
            old.TurnWhenStateBegun!=old.WarStartingTurn || old.WarStartingTurn>turn ||
            old.WarInitiatorEmpireIndex!=seat && old.WarInitiatorEmpireIndex!=peer ||
            old.AvailableActions?.Where(x=>x?.Action=="SignTreaty").Take(2).ToArray() is not
                [{IsAvailable:true,CanAfford:true,FailureFlags:"None",DestinationState:"Peace"}] ||
            term.InitiatorEmpireIndex!=peer || term.SignerEmpireIndex!=seat || term.TurnProposed!=turn ||
            fact.InitiatorEmpireIndex!=peer || fact.SignerEmpireIndex!=seat || fact.TurnProposed!=turn ||
            term.BribeExact!=fact.BribeExact || term.Bribe!=fact.Bribe || term.BribeExact<0 || term.Bribe<0 ||
            !BalanceReading.Consistent(term.Bribe,term.BribeExact) || review!=BilateralOrderRules.Reply(seat,old,"SignTreaty") ||
            !PeaceShown(final,peer,turn))return null;
        // Recompute the complete host verification, never mine the alert or the prompt for a result.
        var check=SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(seat,cmd,ticket,input,final);
        if(check.Outcome!=OrderOutcomeKind.Applied || check.Feedback!=ticket.VerificationMessage ||
            !check.Feedback.StartsWith($"Confirmed SignTreaty with E{peer}. State War -> Peace.",StringComparison.Ordinal) ||
            !SignedText(result,body,check.Feedback))return null;
        return new(post,peer,profile.Model,row.TimestampUtc,receipt);
    }

    internal void StagePeace(object token,LlmEndpointProfile profile,LlmCallAuditRecord source,LlmStreamCallResult batch,
        ToolCallAuditLine row,EmpireCompleteHumanView input,ToolProcessOutcome result,string body)
    {
        SignedPeace? fact=null;
        try{fact=ReadPeace(profile,source,batch,row,input,result,body);}
        catch(Exception e) when(e is not (OperationCanceledException or OutOfMemoryException))
        {
            Console.Error.WriteLine($"[WakePeace] Dropped unverified signature ({e.GetType().Name}).");
            fact=null;
        }
        lock(strikes)
            if(strikes.TryGetValue(row.EmpireIndex,out var slot) && !slot.Closed && ReferenceEquals(slot.Token,token))
                strikes[row.EmpireIndex]=slot with{Peace=slot.PeaceSeen?null:fact,PeaceSeen=true};
    }

    internal PeaceLink? AddPeace(object token,EmpireCompleteHumanView current,int seat,int turn,LlmEndpointProfile profile,
        EmpireTurnToolSession.SessionBudgetResolution budget,int? window,IReadOnlyList<object> tools,
        List<LlmChatMessage> messages,ref string prompt,int offset)
    {
        SignedPeace note;
        lock(strikes){
            if(!strikes.TryGetValue(seat,out var slot) || !ReferenceEquals(slot.Token,token) ||
                slot.Closed || slot.OfferedPeace is not {} valid)return null;
            note=valid;
            strikes[seat]=slot with{OfferedPeace=null};
        }
        try{
            const string marker="[Earlier agreement result";
            var at=note.End;
            if((long)at.Turn+1!=turn || at.Scope.Seat!=seat || note.Model!=profile.Model ||
                Read(current,profile) is not {} now || now.Turn!=turn || now.Scope!=at.Scope ||
                current.Meta.IsReady!=false || now.Frame<=at.Frame || now.Observation<=at.Observation ||
                now.At<=note.Committed || !PeaceShown(current,note.Peer,at.Turn) ||
                messages is not [{Role:"system",Content:{Length:>0} sys},{Role:"user",Content:{} text}] ||
                text!=prompt || offset!=prompt.Length || string.IsNullOrWhiteSpace(text) ||
                sys.Contains(marker,StringComparison.OrdinalIgnoreCase) || ReminderConflict(text,current,budget.Policy.IsHighCapacity,marker) ||
                text.Contains(note.Id,StringComparison.OrdinalIgnoreCase) || tools is not {Count:>0} ||
                budget.BudgetMode!="EqualBudgetResearch" || !budget.Policy.IsHighCapacity)return null;
            string line=FormattableString.Invariant($"\n{marker} T{at.Turn} E{seat} F{at.Frame}] You signed E{note.Peer}'s EndWar proposal (SignTreaty). War -> Peace. The offer left your pending list. T{turn} F{now.Frame} still shows Peace. Do not repeat this signature.\n");
            string candidate=prompt+line;
            if(line.Length>224 || candidate.Length>Math.Min(budget.Policy.SoftBudgetChars,budget.Policy.TargetUserPromptChars) ||
                candidate.Length>Math.Min(budget.Policy.ContinuationTriggerChars,budget.Policy.ContinuationHardBudgetChars))return null;
            var wire=OpenAiStreamingClient.BuildChatCompletionsPayloadJson(profile,
                [messages[0],new LlmChatMessage{Role="user",Content=candidate}],false,tools,"auto",true);
            if(RequestBudgetCheck.Measure(budget,window,profile,wire) is not {Enforced:true,PreflightViolation:null})return null;
            var link=new PeaceLink(note.Id,ReadAlertBoundary.From(wire));
            messages[1].Content=prompt=candidate;
            return link;
        }
        catch(Exception e) when(e is not (OperationCanceledException or OutOfMemoryException))
        {
            Console.Error.WriteLine($"[WakePeace] Suppressed opening reminder ({e.GetType().Name}).");
            return null;
        }
    }
}
