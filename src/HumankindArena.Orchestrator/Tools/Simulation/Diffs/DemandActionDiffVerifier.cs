using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator.Tools;

public sealed partial class SimulationOrderToolHandler
{
    // A war, a change of income, or another player's demand can arrive in the same simulation frame.
    // Reconcile only the requested bilateral bundle or the exact grievance in this viewer's snapshots.
    private static (OrderOutcomeKind Outcome, string Feedback) VerifyDemandOrder(
        int viewer, GameActionCommandDto cmd, GameActionResultDto ticket,
        EmpireCompleteHumanView before, EmpireCompleteHumanView after)
    {
        var args = cmd.Parameters;
        string operation = args.GetValueOrDefault("action") ?? "";
        bool timedOut = IsTimeoutResult(ticket);
        if (!timedOut && !ticket.Succeeded)
            return (OrderOutcomeKind.Failed, $"Diplomatic action `{operation}` was rejected (`OrderResponse={ticket.OrderResponse}`).");
        if (!int.TryParse(args.GetValueOrDefault("otherEmpireIndex"), out int other) || other < 0 || other == viewer)
            return (OrderOutcomeKind.PendingOrUnverified, "Cannot identify the counterparty for this diplomatic action.");

        (OrderOutcomeKind, string) Pending(string? reason = null, bool changedObservation = false) =>
            (OrderOutcomeKind.PendingOrUnverified,
             $"PENDING [{(timedOut ? "Timeout" : "Unverified")}]: `{operation}` with Empire #{other} is not confirmed" +
             (string.IsNullOrEmpty(reason) ? "." : $" ({reason}).") +
              (changedObservation ? " A new outgoing demand is visible, but the grievance observation turn changed." : "") +
             $" Check `view_panel(tab=\"diplomacy\", targetId=\"{other}\")` before issuing another order.");

        bool strictClaim=cmd.ActionType.Equals("grievance_action",StringComparison.OrdinalIgnoreCase) && operation.Equals("CreateDemand",StringComparison.OrdinalIgnoreCase) &&
            DemandIdentity.ActiveList(before.Meta);
        bool strictWithdrawal=operation.Equals("WithdrawDemands",StringComparison.OrdinalIgnoreCase) &&
            DemandIdentity.ActiveList(before.Meta);
        if(strictWithdrawal && !ClaimOrderScope(viewer,other,cmd,ticket,before,after,false))
            return Pending("current withdrawal or receipt is unbound");
        if(strictClaim && !ClaimOrderScope(viewer,other,cmd,ticket,before,after,true))
            return Pending("current claim or receipt is unbound");
        if ((before.Diplomacy.GrievanceViewerEmpireIndex >= 0 && !DiplomaticViewerRules.CanReadGrievancePartner(before, other)) ||
            (after.Diplomacy.GrievanceViewerEmpireIndex >= 0 && !DiplomaticViewerRules.CanReadGrievancePartner(after, other)))
            return Pending();
        var oldRelation = before.Diplomacy.MajorRelations.FirstOrDefault(r => r.OtherEmpireIndex == other);
        var newRelation = after.Diplomacy.MajorRelations.FirstOrDefault(r => r.OtherEmpireIndex == other);
        string support = oldRelation != null && newRelation != null
            ? $" | WarSupport(E{other}): Mine=`{DiplomacyNumbers.Support(oldRelation.MyWarSupport)} -> {DiplomacyNumbers.Support(newRelation.MyWarSupport)}`, Theirs=`{EnginePanelInspector.OtherSupport(oldRelation)} -> {EnginePanelInspector.OtherSupport(newRelation)}`"
            : "";

        if (cmd.ActionType.Equals("grievance_action", StringComparison.OrdinalIgnoreCase))
        {
            if (!int.TryParse(args.GetValueOrDefault("grievanceIndex"), out int index) || index < 0)
                return Pending();
            bool create = operation.Equals("CreateDemand", StringComparison.OrdinalIgnoreCase);
            if (!create && !operation.Equals("RenounceGrievance", StringComparison.OrdinalIgnoreCase))
                return Pending();

            if (before.Diplomacy?.Grievances == null || after.Diplomacy?.Grievances == null)
                return Pending();
            var priorMatches = before.Diplomacy.Grievances.Where(g => g != null && g.Index == index).Take(2).ToArray();
            var currentMatches = after.Diplomacy.Grievances.Where(g => g != null && g.Index == index).Take(2).ToArray();
            if (priorMatches.Length != 1 ||
                priorMatches[0].AggrievedEmpireIndex != viewer ||
                priorMatches[0].OffenderEmpireIndex != other)
                return Pending("prior grievance missing, ambiguous, or wrong holder/offender");
            if (currentMatches.Length > 1)
                return Pending("ambiguous duplicate grievance index in post-order snapshot");
            var prior = priorMatches[0];
            var current = currentMatches.Length == 1 ? currentMatches[0] : null;
            if (current != null && (current.AggrievedEmpireIndex != viewer || current.OffenderEmpireIndex != other))
                return Pending($"grievance target/holder changed: expected E{viewer}->E{other}, got E{current.AggrievedEmpireIndex}->E{current.OffenderEmpireIndex}");
            string expected = create ? "Demanded" : "Renounced";
            if (!string.Equals(prior.Status, "Active", StringComparison.OrdinalIgnoreCase))
                return Pending();
            static bool SameGrievanceIdentity(GrievanceDto a, GrievanceDto b) =>
                a.Index == b.Index &&
                a.AggrievedEmpireIndex == b.AggrievedEmpireIndex &&
                a.OffenderEmpireIndex == b.OffenderEmpireIndex &&
                a.TurnCreated == b.TurnCreated &&
                a.GrievanceType == b.GrievanceType &&
                a.MaxDuration == b.MaxDuration &&
                a.TargetEntityGuid == b.TargetEntityGuid &&
                a.TargetGainType == b.TargetGainType &&
                a.TargetGainParamName == b.TargetGainParamName &&
                a.TargetTerritoryIndex == b.TargetTerritoryIndex &&
                a.MoneyValueExact == b.MoneyValueExact &&
                a.MoneyValue == b.MoneyValue;
            bool changed = current != null && prior.TurnCreated == current.TurnCreated &&
                           prior.GrievanceType == current.GrievanceType &&
                           (string.Equals(current.Status, expected, StringComparison.OrdinalIgnoreCase) ||
                            create && current.Status=="Active" && current.LinkedDemandIndex>=0);
            int demandId=-1;
            DemandDto? created=null;
            bool liveOrders = PlayerViewBoundary.SupportsLiveOrders(before.Meta.BridgeVersion);
            bool current0620 = ActionAvailabilityEvaluator.SupportsBridgeVersion(before, 0, 6, 20);
            if (create && liveOrders)
            {
                if (!changed)
                    return Pending(changedObservation: strictClaim && current!=null && oldRelation!=null && newRelation!=null &&
                        VisibleClaimAtNewObservation(cmd,before,after,prior,current,oldRelation,newRelation));
                if (current==null || current.LinkedDemandIndex<0 || prior.LinkedDemandIndex>=0 ||
                    before.Meta.SandboxFrame>=after.Meta.SandboxFrame ||
                    current.TargetEntityGuid!=prior.TargetEntityGuid || current.TargetGainType!=prior.TargetGainType ||
                    current.TargetTerritoryIndex!=prior.TargetTerritoryIndex || current.TargetGainParamName!=prior.TargetGainParamName ||
                    current.MoneyValueExact!=prior.MoneyValueExact || current.MoneyValue!=prior.MoneyValue ||
                    current.OverridedByDemand==true || current.Renounced==true ||
                    (created=CreatedTerm(before,after,current))==null)return Pending();
                if (current0620 && (ticket.IsTimeout ||
                    ticket.OrderType!="OrderExecuteGrievanceAction" || ticket.OrderResponse!="Valid" ||
                    ticket.PostOrderResponse!="Valid" || ticket.ActionId!=cmd.ActionId ||
                    ticket.ActionType!=cmd.ActionType || string.IsNullOrWhiteSpace(cmd.ActionId) ||
                    !PlayerViewBoundary.SameFrameScope(before,after) || after.UnavailableSections?.Count!=0))
                    return Pending();
                if(strictClaim && (oldRelation==null || !SameGrievanceIdentity(prior,current) ||
                    !ClaimSelected(prior,current,oldRelation)))return Pending("grievance selection is unconfirmed");
                demandId=current.LinkedDemandIndex;
            }
            else if (!create && liveOrders)
            {
                // R04: Align RenounceGrievance strictly with GrievanceBatchEvidence — same load,
                // advancing frame, complete sections, identical target identity, and explicit native
                // Renounced terminal state. Disappearance / natural expiry without Renounced stays Pending.
                if (prior.Renounced == true || prior.OverridedByDemand == true || prior.LinkedDemandIndex >= 0)
                    return Pending($"prior grievance not renounceable: Renounced={prior.Renounced}, OverridedByDemand={prior.OverridedByDemand}, LinkedDemand={prior.LinkedDemandIndex}");
                if (current == null)
                    return Pending("grievance disappeared without Renounced state");
                if (!PlayerViewBoundary.SameFrameScope(before, after))
                    return Pending("frame scope mismatch");
                if (after.Meta.SandboxFrame <= before.Meta.SandboxFrame)
                    return Pending($"sandbox frame did not advance: {before.Meta.SandboxFrame} -> {after.Meta.SandboxFrame}");
                if (before.UnavailableSections?.Count != 0 || after.UnavailableSections?.Count != 0)
                    return Pending($"unavailable sections: before={before.UnavailableSections?.Count}, after={after.UnavailableSections?.Count}");
                if (after.Diplomacy.GrievanceViewerEmpireIndex != viewer ||
                    after.Diplomacy.MajorRelations == null ||
                    after.Diplomacy.MajorRelations.Count(r => r != null && r.OtherEmpireIndex == other) != 1)
                    return Pending("viewer relation mismatch");
                if (!SameGrievanceIdentity(prior, current))
                    return Pending("grievance identity changed");
                if (current.OverridedByDemand != false ||
                    current.Renounced != true ||
                    !string.Equals(current.Status, "Renounced", StringComparison.Ordinal) ||
                    current.LinkedDemandIndex >= 0)
                    return Pending($"unexpected grievance state: Status={current.Status}, Renounced={current.Renounced}, LinkedDemand={current.LinkedDemandIndex}");
                if (timedOut || !ticket.Succeeded || ticket.OrderResponse != "Valid")
                    return Pending($"ticket Succeeded={ticket.Succeeded}, OrderResponse={ticket.OrderResponse}, TimedOut={timedOut}");
                if (current0620 && (ticket.OrderType != "OrderExecuteGrievanceAction" ||
                    ticket.PostOrderResponse != "Valid" ||
                    string.IsNullOrWhiteSpace(cmd.ActionId) ||
                    ticket.ActionId != cmd.ActionId ||
                    ticket.ActionType != cmd.ActionType))
                    return Pending($"ticket mismatch: OrderType={ticket.OrderType}, PostOrderResponse={ticket.PostOrderResponse}");
            }
            if (!changed && (current != null || timedOut || oldRelation == null || newRelation == null ||
                             !string.Equals(oldRelation.DiplomaticState, newRelation.DiplomaticState, StringComparison.OrdinalIgnoreCase)))
                return Pending();

            int active = after.Diplomacy.Grievances.Count(g => g.AggrievedEmpireIndex == viewer && g.LinkedDemandIndex<0 &&
                string.Equals(g.Status, "Active", StringComparison.OrdinalIgnoreCase));
            int linked=after.Diplomacy.Grievances.Count(g=>g.AggrievedEmpireIndex==viewer && g.LinkedDemandIndex>=0);
            int inactive=after.Diplomacy.Grievances.Count-active-linked;
            string state=demandId>=0
                ? $"current status `{current!.Status}`, linked demand `{prior.LinkedDemandIndex} -> {demandId}`"
                : $"Active -> {current?.Status ?? "removed"}";
            string result = $"Grievance `{index}` (`{operation}`, Type=`{prior.GrievanceType}`, Created=T{prior.TurnCreated}, Gain=`{prior.TargetGainType}`) against Empire #{other}. {state}. " +
                $"ActiveOwnGrievances=`{active}` ({linked} linked, {inactive} renounced/inactive or non-own records).";
            if (active == 0) result += " The `grievance` tool unmounts dynamically until a new active grievance arises.";
            if (create)
            {
                int Count(EmpireCompleteHumanView v) => EnginePanelInspector.ViewerDemandRows(v, other).Count(d =>
                    d.InitiatorEmpireIndex == viewer && EnginePanelInspector.IsLiveDemandTerm(d));
                if (created!=null)result+=" Linked outgoing "+TermReceipt(created)+".";
                if(strictClaim && created?.GrievanceType=="AlliedWithMyEnemy")
                    result+=EnemyActionNotice(viewer,other,cmd,ticket,before,after,false);
                if(strictClaim)result+=FiledRequestDetail(current,created,before,after)+
                    OutboundMoneyFact(created,false)+ClaimChange(before,after,oldRelation!,newRelation!);
                if(strictClaim && created?.Status=="Invalid")
                {
                    int Total(EmpireCompleteHumanView v)=>EnginePanelInspector.ViewerDemandRows(v,other)
                        .Count(d=>d.InitiatorEmpireIndex==viewer && d.TargetEmpireIndex==other);
                    result += $" Outbound demand rows vs E{other}=`{Total(before)} -> {Total(after)}`. Live terms=`{Count(before)} -> {Count(after)}`."+
                        " An Invalid term can convert to Money at acceptance. No payment confirmed.";
                }
                else result += $" Outbound demand rows vs E{other}=`{Count(before)} -> {Count(after)}`.";
                if (newRelation?.AvailableActions.Any(a => a.Action?.StartsWith("Propose", StringComparison.OrdinalIgnoreCase) == true &&
                    !a.IsAvailable && a.FailureFlags?.Contains("OwnerHasDemand", StringComparison.OrdinalIgnoreCase) == true) == true)
                    result += " The viewer's embassy reports an `OwnerHasDemand` proposal lock.";
            }
            else
            {
                if (before.Economy?.MoneyStockExact is decimal mBefore && after.Economy?.MoneyStockExact is decimal mAfter)
                {
                    decimal delta = mAfter - mBefore;
                    result += $" Treasury Money `{mBefore:G29}` -> `{mAfter:G29}` (observed delta `{delta:+0.############################;-0.############################;0}`).";
                }
                if (prior.ObsoleteGainExact is decimal obs)
                    result += $" Prior `ObsoleteGain={obs:G29}` Money is the expiry/obsolescence figure (distinct from active renounce payout).";
            }
            return (OrderOutcomeKind.Applied, result + support);
        }

        if (oldRelation == null || newRelation == null) return Pending();
        bool observed=oldRelation.Conflict!=null || newRelation.Conflict!=null;
        if (observed)
        {
            if (!DiplomaticViewerRules.ConflictVisible(before.Meta, oldRelation) ||
                !DiplomaticViewerRules.ConflictVisible(after.Meta, newRelation))
                return Pending("conflict not visible");
            if (oldRelation.Conflict?.DemandSourcesRead != true || newRelation.Conflict?.DemandSourcesRead != true)
                return Pending("demand sources incomplete");
            if (after.Meta.SandboxFrame <= before.Meta.SandboxFrame)
                return Pending($"sandbox frame did not advance: {before.Meta.SandboxFrame} -> {after.Meta.SandboxFrame}");
            if (ticket.OrderType != "OrderDiplomaticAction" || !ticket.Succeeded || timedOut)
                return Pending($"ticket OrderType={ticket.OrderType}, Succeeded={ticket.Succeeded}, TimedOut={timedOut}");
            if (before.UnavailableSections.Count != 0 || after.UnavailableSections.Count != 0)
                return Pending($"unavailable sections: before={before.UnavailableSections.Count}, after={after.UnavailableSections.Count}");
            if (before.Diplomacy.MajorRelations.Count(r => r.OtherEmpireIndex == other) != 1 ||
                after.Diplomacy.MajorRelations.Count(r => r.OtherEmpireIndex == other) != 1)
                return Pending("ambiguous peer relation");
            if (!args.TryGetValue("review", out string? review) || string.IsNullOrWhiteSpace(review))
                return Pending("missing review token");
        }
        bool withdraw = operation.Equals("WithdrawDemands", StringComparison.OrdinalIgnoreCase);
        int initiator = withdraw ? viewer : other;
        List<DemandDto> Bundle(EmpireCompleteHumanView view) => EnginePanelInspector.ViewerDemandRows(view, other)
            .Where(d => d.InitiatorEmpireIndex == initiator && EnginePanelInspector.IsLiveDemandTerm(d))
            .OrderBy(d => d.Index).ToList();
        var priorRows = Bundle(before);
        var currentRows = Bundle(after);
        // T356. DismissOngoingDemandsWith clears every slot in the initiating
        // embassy, including Invalid claims. A withdrawal does not accept those terms.
        // Require the entire reviewed outbound bundle, completed native ticket,
        // both demand sources and the exact resulting crisis state.
        if(strictWithdrawal)
        {
            var outgoing=before.Diplomacy.Demands.Where(d=>d.InitiatorEmpireIndex==viewer && d.TargetEmpireIndex==other)
                .OrderBy(d=>d.Index).ToList();
            if(!WithdrawalClosed(viewer,other,oldRelation,newRelation,outgoing,after.Diplomacy.Demands))
                return Pending("withdrawal, active terms or crisis state do not agree");
            priorRows=outgoing;
        }
        else if (withdraw && observed && DemandIdentity.Current(before.Meta))
        {
            var outgoing=EnginePanelInspector.ViewerDemandRows(before,other)
                .Where(d=>d.InitiatorEmpireIndex==viewer).OrderBy(d=>d.Index).ToList();
            if (outgoing.Count!=priorRows.Count)
            {
                var remaining=newRelation.Conflict!;
                bool fromPeer=after.Diplomacy.Demands.Any(d=>d.InitiatorEmpireIndex==other && d.TargetEmpireIndex==viewer);
                if (outgoing.Any(d=>!EnginePanelInspector.IsLiveDemandTerm(d) && d.Status!="Invalid") ||
                    string.IsNullOrWhiteSpace(before.Meta.GameId) || string.IsNullOrWhiteSpace(before.Meta.LoadId) ||
                    string.IsNullOrWhiteSpace(cmd.ActionId) || ticket.ActionId!=cmd.ActionId || ticket.ActionType!=cmd.ActionType ||
                    ticket.PostOrderResponse!="Valid" || ticket.OrderResponse!="Valid" ||
                    oldRelation.IsAtWar!=false || newRelation.IsAtWar!=false ||
                    oldRelation.Conflict?.CrisisStatus is not ("OnGoing" or "DemandRefused") ||
                    remaining.CrisisStatus!=(fromPeer?"OnGoing":"None") || remaining.HasStalled!=false ||
                    remaining.LastRefuserEmpireIndex.HasValue || remaining.MustAnswerEnforcedDemand!=false)
                    return Pending();
                priorRows=outgoing;
            }
        }
        static bool SameDemand(DemandDto a, DemandDto b) => a.Index == b.Index && a.TurnCreated == b.TurnCreated &&
            a.GrievanceType == b.GrievanceType && a.TargetGainType == b.TargetGainType &&
            a.TargetTerritoryIndex == b.TargetTerritoryIndex && a.TargetGainParamName == b.TargetGainParamName &&
            a.MoneyValueExact==b.MoneyValueExact && a.MoneyValue == b.MoneyValue && a.GrievanceCount==b.GrievanceCount &&
            a.Status==b.Status && a.ConversionGainExact==b.ConversionGainExact && a.ConversionGain==b.ConversionGain;
        string statusLabel=strictWithdrawal?"PublishedStatus":"RawStatus";
        string Describe(IEnumerable<DemandDto> rows) =>
            string.Join("; ", rows.Select(d => $"Demand#{DemandIdentity.Label(d)}({d.GrievanceType}, Created=T{d.TurnCreated}, {statusLabel}={d.Status})"));
        string summary;
        if (args.TryGetValue("review",out string? reviewed) &&
            reviewed!=DemandBundle.Review(before.Meta,before.Diplomacy.Demands,other,operation))return Pending();
        if(observed && operation=="AcceptDemands" && DemandIdentity.ActiveList(before.Meta) &&
           EnginePanelInspector.IncludesIncomingConversion(before,other))
            return VerifyConversionAcceptance(viewer,other,cmd,ticket,before,after,oldRelation,newRelation);
        if (withdraw || operation.Equals("AcceptDemands", StringComparison.OrdinalIgnoreCase))
        {
            // Disappearance alone cannot distinguish acceptance from a concurrent withdrawal after a timeout.
            if (timedOut || priorRows.Count == 0 || EnginePanelInspector.IsIncomingDemandLockedByWar(newRelation) ||
                priorRows.Any(p => currentRows.Any(c => SameDemand(p, c))))
                return Pending();
            if (observed)
            {
                bool Remains(DemandDto d)=>d.InitiatorEmpireIndex==initiator && d.TargetEmpireIndex==(withdraw?other:viewer) ||
                    !withdraw && d.InitiatorEmpireIndex==viewer && d.TargetEmpireIndex==other;
                if (after.Diplomacy.Demands.Any(Remains) || newRelation.Conflict!.MustAnswerEnforcedDemand==true ||
                    (withdraw ? newRelation.Conflict.CrisisStatus is not ("None" or "OnGoing") :
                                newRelation.Conflict.CrisisStatus!="None"))return Pending();
            }
            string remaining = currentRows.Count == 0 ? "0" : $"[{Describe(currentRows)}]";
            summary = observed ? $"{operation} confirmed for [{Describe(priorRows)}]." : withdraw
                ? $"DemandsWithdrawn({priorRows.Count})=[{Describe(priorRows)}] | CrisisStatus: `Valid -> Withdrawn`, RemainingOutbound={remaining}"
                : $"DemandsAccepted({priorRows.Count})=[{Describe(priorRows)}] | CrisisStatus: `Valid -> Accepted/Conceded`, Remaining={remaining}";
        }
        else
        {
            bool refuse = operation.Equals("RefuseDemands", StringComparison.OrdinalIgnoreCase);
            // IL-verified (DiplomaticRelation.HasDemandsAgainstMe): engine checks OnGoingDemands.DemandIndexesCount > 0,
            // including Status="Invalid" claims, and DemandBinding.Review hashes every incoming row. Accept unchanged
            // Invalid-only or mixed Valid+Invalid bundles cleanly while rejecting unrecognized statuses or mutations.
            if (observed && DemandIdentity.Current(before.Meta))
            {
                var incomingBefore = EnginePanelInspector.ViewerDemandRows(before, other)
                    .Where(d => d.InitiatorEmpireIndex == other).OrderBy(d => d.Index).ToList();
                var incomingAfter = EnginePanelInspector.ViewerDemandRows(after, other)
                    .Where(d => d.InitiatorEmpireIndex == other).OrderBy(d => d.Index).ToList();
                if (incomingBefore.Count != priorRows.Count || incomingAfter.Count != currentRows.Count)
                {
                    if (incomingBefore.Count == 0 || incomingBefore.Count != incomingAfter.Count ||
                        incomingBefore.Any(d => !EnginePanelInspector.IsLiveDemandTerm(d) && d.Status != "Invalid") ||
                        incomingAfter.Any(d => !EnginePanelInspector.IsLiveDemandTerm(d) && d.Status != "Invalid") ||
                        oldRelation.IsAtWar != false || newRelation.IsAtWar != false)
                        return Pending("invalid/mixed incoming demand bundle mismatch");
                    priorRows = incomingBefore;
                    currentRows = incomingAfter;
                }
            }
            if (observed)
            {
                if (DemandIdentity.Current(before.Meta) &&
                    (!DemandIdentity.Current(after.Meta) || !args.TryGetValue("review",out var selectedReview) ||
                     string.IsNullOrEmpty(selectedReview) ||
                     selectedReview!=DemandBundle.Review(after.Meta,after.Diplomacy.Demands,other,operation)))
                    return Pending("retained demand review no longer matches");
                if (priorRows.Count == 0)
                    return Pending("no incoming demand rows");
                if (priorRows.Count != currentRows.Count || priorRows.Any(old => currentRows.Count(now => SameDemand(old, now)) != 1))
                    return Pending("demand bundle changed during response");
                if (refuse)
                {
                    if (newRelation.Conflict!.CrisisStatus != "DemandRefused")
                        return Pending($"crisis status is {newRelation.Conflict.CrisisStatus}");
                    if (newRelation.Conflict.LastRefuserEmpireIndex != viewer)
                        return Pending($"last refuser is {newRelation.Conflict.LastRefuserEmpireIndex?.ToString() ?? "null"}");
                }
                else if (oldRelation.Conflict!.HasStalled != false || newRelation.Conflict!.HasStalled != true)
                {
                    return Pending($"HasStalled {oldRelation.Conflict?.HasStalled} -> {newRelation.Conflict?.HasStalled}");
                }
            }
            bool transitioned = refuse
                ? !EnginePanelInspector.InspectIncomingDemandResponseState(oldRelation).IsAlreadyRefused &&
                  EnginePanelInspector.InspectIncomingDemandResponseState(newRelation).IsAlreadyRefused
                : !EnginePanelInspector.IsIncomingDemandAlreadyStalled(oldRelation) &&
                  EnginePanelInspector.IsIncomingDemandAlreadyStalled(newRelation);
            if (!transitioned)
                return Pending(refuse ? "refusal transition not observed" : "stall transition not observed");
            if (EnginePanelInspector.IsIncomingDemandLockedByWar(newRelation))
                return Pending("incoming demand locked by war");
            // A new demand can reuse a prior pool index. Do not call a different term refused or stalled.
            if (currentRows.Any(c => !priorRows.Any(p => SameDemand(p, c))) ||
                (timedOut && (priorRows.Count == 0 || currentRows.Count != priorRows.Count)))
                return Pending("demand bundle changed or timed out");
            string observation=observed && !refuse && operation=="StallForTime"
                ? RetainedTerritoryClaim.Notice(viewer,other,cmd,ticket,before,after) : "";
            if(observation.Length>0)statusLabel="PublishedStatus";
            string terms = priorRows.Count == 0 ? "terms unavailable" : Describe(priorRows);
            summary = observed ? $"{operation} confirmed for [{terms}]." : refuse
                ? $"DemandsRefused({priorRows.Count})=[{terms}] | CrisisStatus: `Available -> DemandRefused`"
                : $"DemandsStalled({priorRows.Count})=[{terms}] | Embassy flag `AlreadyStalling`.";
            if (currentRows.Count != 0)
                summary += " Retained rows: " + string.Join(", ", currentRows.Select(d => $"Demand#{DemandIdentity.Label(d)} `Status={d.Status}`")) + ".";
            if(observation.Length>0)summary+=observation;
            string choices = EnginePanelInspector.FormatDemandResponseActions(newRelation,view:after);
            if (choices.Length > 0) summary += $" Current responses: [{choices}].";
            if (newRelation.AvailableActions.Any(a => !a.IsAvailable && a.Action?.StartsWith("Propose", StringComparison.OrdinalIgnoreCase) == true &&
                a.FailureFlags?.Contains("OtherHasDemand", StringComparison.OrdinalIgnoreCase) == true))
                summary += $" Normal proposals remain locked (`OtherHasDemand`). Only Empire #{other} can use `WithdrawDemands` on its own claim.";
        }
        if(strictWithdrawal)
        {
            foreach(var term in priorRows)summary+=OutboundMoneyFact(term,true);
            if(priorRows.Count==1)summary+=RemovedTerritoryTerm(before,after,priorRows[0]);
            if(before.Economy?.MoneyStockExact is decimal initial && after.Economy?.MoneyStockExact is decimal final)
                summary+=FormattableString.Invariant($" Observed treasury {initial:G29} → {final:G29}.");
        }
        if (observed)summary+=$" Native crisis {oldRelation.Conflict!.CrisisStatus} → {newRelation.Conflict!.CrisisStatus}.";
        if (operation=="AcceptDemands" && DemandBundle.Payment(before,other) is {} bill)
            summary+=$" Selected Money terms {bill.MoneyDueOnAcceptance:G29}. Observed treasury {TreasuryReading.Stock(BalanceReading.Money(before.Economy))} → {TreasuryReading.Stock(BalanceReading.Money(after.Economy))} including concurrent changes.";
        string levels=observed && operation=="AcceptDemands"
            ? AcceptedAgreementChange(viewer,other,cmd,ticket,before,after,oldRelation,newRelation) : "";
        if (observed && operation=="AcceptDemands" && levels.Length==0 &&
            priorRows is [{GrievanceType:"AlliedWithMyEnemy"}])
            levels=EnemyActionNotice(viewer,other,cmd,ticket,before,after,true);
        if (levels.Length==0 && (operation.Equals("AcceptDemands", StringComparison.OrdinalIgnoreCase) ||
             operation.Equals("WithdrawDemands", StringComparison.OrdinalIgnoreCase)) &&
            oldRelation.MyWarSupport == newRelation.MyWarSupport)
        {
            bool isAccept = operation.Equals("AcceptDemands", StringComparison.OrdinalIgnoreCase);
            var opt = oldRelation.AvailableActions?.FirstOrDefault(a => string.Equals(a?.Action, operation, StringComparison.OrdinalIgnoreCase));
            if (opt != null && DiplomacyNumbers.Read(opt.MyWarSupportGainExact, opt.MyWarSupportGain, signed: true) is decimal wsPrev && wsPrev != 0m)
            {
                string wsFmt = wsPrev.ToString("+0.###;-0.###;0", System.Globalization.CultureInfo.InvariantCulture);
                support += isAccept
                    ? $" [Note: preview MyWS={wsFmt} is registered via DiplomaticMoralHelper.Register (may apply as instant/next-turn delta or be cleared when CrisisStatus resets moral; not guaranteed immediate in-frame)]"
                    : $" [Note: preview MyWS={wsFmt} did not apply immediately in-frame; CrisisStatus reset or over-time modifiers can defer or alter the net next-turn delta (not guaranteed 1:1 next turn — recheck WarSupport after turn roll)]";
            }
        }
        if (newRelation.ExternalTrade is {} link && !string.IsNullOrWhiteSpace(link.TradeFailureFlags))
            summary+=" Current trade flags "+link.TradeFailureFlags+".";
        if (observed && operation=="RefuseDemands")
            support+=RefusedDemandNotice.Quote(viewer,other,cmd,ticket,before,after);
        return (OrderOutcomeKind.Applied, $"Diplomatic action `{operation}` with Empire #{other}. {summary}{levels}{support}");
    }
}
