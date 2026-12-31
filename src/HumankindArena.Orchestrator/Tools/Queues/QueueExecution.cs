using System.Diagnostics;
using System.Globalization;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator.Tools;

public sealed partial class EditableQueueToolHandler
{
    private static async Task<ToolProcessOutcome> ExecutePlan(ToolSessionContext ctx, EmpireCompleteHumanView view,
        QueuePlan plan, CancellationToken ct)
    {
        async Task Check(EmpireCompleteHumanView current, GameActionCommandDto cmd)
        {
            if (ctx.TurnAdvanced || current.Meta.Turn != ctx.Turn || current.Meta.EmpireIndex != ctx.EmpireIndex ||
                !PlayerViewBoundary.SameFrameScope(view,current))
                throw new QueueInputException("TurnAdvanced",ToolSessionContext.OldTurn);
            if (!plan.Research)
            {
                if (cmd.ActionType == "enqueue_construction" &&
                    cmd.Parameters.GetValueOrDefault("constructibleName") == "ConstructibleAction_RazeDistrict")
                {
                    if (ctx.Bridge == null ||
                        !int.TryParse(cmd.Parameters.GetValueOrDefault("tileIndex"), NumberStyles.None, CultureInfo.InvariantCulture, out int razeTile))
                        throw new QueueInputException("ActionSiteEvaluationRequired",
                            $"ConstructibleAction_RazeDistrict requires a live CityActionSites check via map_city(cityId=\"{plan.City}\", previewItem=\"ConstructibleAction_RazeDistrict\").");
                    var razeCity = current.Settlements.Where(c => c.SettlementGuid == plan.City).Take(2).ToArray();
                    var razeRow = razeCity.Length == 1
                        ? razeCity[0].AvailableConstructions.Where(a => a.DefinitionName == "ConstructibleAction_RazeDistrict").Take(2).ToArray()
                        : Array.Empty<AvailableConstructionDto>();
                    var razeQuery = razeCity.Length == 1 && razeRow.Length == 1
                        ? CityActionSitesGuard.Select(current, razeCity[0], razeRow[0]) : null;
                    var answer = razeQuery == null ? null : await ctx.Bridge.TryCityActionSitesAsync(razeQuery, current, ct);
                    if (razeQuery == null || answer == null || !answer.InScope(razeQuery, current) ||
                        answer.ActionType != "RazeDistrict" || !answer.Sites.Any(s => s.TileIndex == razeTile))
                        throw new QueueInputException("ActionSiteEvaluationRequired",
                            $"CityActionSites did not confirm ConstructibleAction_RazeDistrict on tileIndex={razeTile} for cityId=\"{plan.City}\". Re-check map_city(cityId=\"{plan.City}\", previewItem=\"ConstructibleAction_RazeDistrict\").");
                    ct.ThrowIfCancellationRequested();
                    return;
                }
                if (cmd.ActionType == "enqueue_construction" && plan.Orders.Count > 1)
                {
                    var input = new Dictionary<string,string>
                    {
                        ["cityId"] = cmd.Parameters["settlementGuid"], ["op"] = plan.Operation,
                        ["item"] = cmd.Parameters["constructibleName"]
                    };
                    if (cmd.Parameters.TryGetValue("tileIndex", out string? raw))
                    {
                        int tile = Number(raw,"tileIndex");
                        input["x"] = (tile % current.Meta.WorldWidth).ToString(CultureInfo.InvariantCulture);
                        input["y"] = (tile / current.Meta.WorldWidth).ToString(CultureInfo.InvariantCulture);
                    }
                    MakeQueuePlan(current,cmd.ActionId,input,false);
                }
                await CheckCityOrder(ctx,current,plan,cmd,ct);
            }
            else if (cmd.ActionType == "enqueue_technology")
            {
                // Recheck the original item. A prior order may already have queued this prerequisite.
                ValidateResearchAddStep(current, cmd.Parameters["technologyName"]);
            }
            ct.ThrowIfCancellationRequested();
        }

        async Task<EmpireCompleteHumanView?> Refresh(EmpireCompleteHumanView previous, int settleDelayMs)
        {
            if (ctx.Bridge == null)
            {
                ctx.MarkRefreshFailed();
                return null;
            }
            try
            {
                var after = await ctx.RefreshViewAfterMutationAsync(previous, true, !plan.Research, ct, settleDelayMs: settleDelayMs);
                return ctx.LastRefreshFailed || ctx.TurnAdvanced ? null : after;
            }
            catch (Exception ex) when (ToolSessionContext.UnresolvedTransport(ex, ct))
            {
                ctx.MarkRefreshFailed();
                return null;
            }
        }

        string toolLabel = plan.Research ? "research_queue" : "city_queue";
        void RecordView(string stage, GameActionCommandDto cmd, EmpireCompleteHumanView? snap, ActionViewBatchMeta meta) =>
            ctx.Recorder?.RecordActionView(ctx.Turn, ctx.EmpireIndex, toolLabel, cmd.ActionType, stage, snap, cmd.ActionId, meta);
        var outcome = await ExecuteSteps(view, plan, Check, cmd => ctx.DispatchSingleBridgeCommandAsync(cmd, ct), Refresh, ct,
            maxObservations: 3, maxWaitMs: 4000, maxBoundUnverifiedFrames: 3, recordView: RecordView);
        if (!outcome.Succeeded ||
            ReferenceEquals(outcome.UpdatedView, view) ||
            outcome.UpdatedView.Meta.SandboxFrame <= view.Meta.SandboxFrame ||
            ctx.LastRefreshFailed)
        {
            ctx.NeedsFreshViewBeforeNextMutation = true;
        }
        return outcome;
    }

    internal static string? NativeQueueOrder(string action) => action switch
    {
        "start_empire_wide_construction" => "OrderStartEmpireWideConstruction",
        "leave_shared_project" => "OrderRemoveConstructionsByName",
        "participate_shared_project" => "OrderParticipateToEmpireWideConstruction",
        "enqueue_construction" => "OrderEnqueueConstructible",
        "remove_construction" => "OrderRemoveConstructionAt",
        "reorder_construction" => "OrderMoveConstructionInConstructionQueue",
        "enqueue_technology" => "OrderEnqueueTechnology",
        "remove_technology_at" => "OrderRemoveTechnologyAt",
        "remove_technology" => "OrderRemoveTechnologyByName",
        "move_technology" => "OrderMoveTechnologyInQueue",
        _ => null
    };

    // Exactly one dispatch per explicit row. Only a verified step admits the next
    // one. A rejected or uncertain operation is never replayed or compensated.
    internal static Task<ToolProcessOutcome> ExecuteSteps(EmpireCompleteHumanView current, QueuePlan plan,
        Func<EmpireCompleteHumanView, GameActionCommandDto, Task> check,
        Func<GameActionCommandDto, Task<GameActionResultDto>> submit,
        Func<EmpireCompleteHumanView, Task<EmpireCompleteHumanView?>> refresh, CancellationToken ct) =>
        ExecuteSteps(current, plan, check, submit, (previous, _) => refresh(previous), ct,
            maxObservations: 3, maxWaitMs: 4000, maxBoundUnverifiedFrames: 3);

    internal static async Task<ToolProcessOutcome> ExecuteSteps(EmpireCompleteHumanView current, QueuePlan plan,
        Func<EmpireCompleteHumanView, GameActionCommandDto, Task> check,
        Func<GameActionCommandDto, Task<GameActionResultDto>> submit,
        Func<EmpireCompleteHumanView, int, Task<EmpireCompleteHumanView?>> refresh, CancellationToken ct,
        int maxObservations = 8, int maxWaitMs = 4000, int maxBoundUnverifiedFrames = 2,
        Action<string, GameActionCommandDto, EmpireCompleteHumanView?, ActionViewBatchMeta>? recordView = null)
    {
        var audited = new List<(GameActionCommandDto Cmd, GameActionResultDto Res)>();
        var feedback = new List<string>();
        var appliedItems = new List<string>();
        var autoPrereqs = new List<string>();
        bool departmentBatch = plan is { Research: true, Operation: "add", Orders.Count: > 1 };
        bool unpostedEdit=false;
        string? researchResult=null;
        int attempts = 0, step = 0, matchedReplies = 0;
        string batchId = plan.Orders.Count > 0 ? plan.Orders[0].ActionId : string.Empty;
        void EmitView(string stage, GameActionCommandDto cmd, EmpireCompleteHumanView? snap, string disposition, string[]? prereqs = null) =>
            recordView?.Invoke(stage, cmd, snap, new ActionViewBatchMeta(
                batchId, step, plan.Orders.Count, NativeQueueOrder(cmd.ActionType) ?? string.Empty, disposition, prereqs));
        GameActionCommandDto? selected=null;
        string target = plan.Research ? "research" : plan.City.ToString(CultureInfo.InvariantCulture);
        ToolProcessOutcome Finish(bool ok, string code, string message, bool skipQueued = false)
        {
            var timeline = code=="PendingOrUnverified"
                ? selected?.ActionType=="move_technology" ? "Edit unconfirmed. Check the research panel before editing again." :
                    "Current queue unconfirmed. Read the player panel before editing again."
                : !ok && !plan.Research && CityQueueRefresh(plan.City,code) is {} refreshCue ? refreshCue
                : plan.Research && (code=="QueueUnverified" || !ReadQueue(current,0,true,out _))
                    ? "Research queue unconfirmed. Recheck view_panel(tab=\"research\") before editing."
                : !ok && plan.Research && UnrefreshedResearchEdit(current,code,audited) is {} researchCue ? researchCue
                : unpostedEdit ? PreviousResearchQueue(current) : plan.Research ? FormatLiveResearchQueueTimeline(current) :
                current.Settlements.Where(c => c.SettlementGuid == plan.City).Take(2).ToArray() is [var city]
                    ? FormatLiveCityQueueTimeline(city,current) : "City no longer available.";
            string header = ok ? "SUCCESS" : code == "PendingOrUnverified" ? $"WARNING [{code}]" : $"ERROR [{code}]";
            bool unbound = matchedReplies < audited.Count;
            if (unbound) header += $" Item {step}/{plan.Orders.Count} has no matching reply. Game acceptance is unknown. Do not resubmit.";
            string bodyMessage = message;
            if (!ok && !plan.Research && selected!=null)
            {
                // Carry the failed selection through the short next-turn summary.
                // Never include the opaque queue token or native allocation counter.
                var p=selected.Parameters;
                string label=p.TryGetValue("constructibleName",out string? name) ? " "+name : "";
                if (int.TryParse(p.GetValueOrDefault("tileIndex"),NumberStyles.None,CultureInfo.InvariantCulture,out int tile) &&
                    current.Meta.WorldWidth is >0 && tile/current.Meta.WorldWidth<current.Meta.WorldHeight)
                    label+=$" ({tile%current.Meta.WorldWidth},{tile/current.Meta.WorldWidth})";
                int done=audited.Count(a=>a.Res.OutcomeKind==OrderOutcomeKind.Applied);
                header+=$" cityId={plan.City} {plan.Operation} request {step}/{plan.Orders.Count} ({done} confirmed){label}.";
            }
            else if (!ok && plan.Research && selected != null)
            {
                int total = plan.Orders.Count;
                int done = audited.Count(a => a.Res.OutcomeKind == OrderOutcomeKind.Applied);
                int pendingCount = audited.Count(a => a.Res.OutcomeKind == OrderOutcomeKind.PendingOrUnverified);
                string techLabel = selected.Parameters.TryGetValue("technologyName", out string? techName) &&
                    !string.IsNullOrEmpty(techName) ? " " + techName : "";
                string pendingTag = pendingCount > 0 ? $"; {pendingCount} pending/unverified" : "";
                header += $" research {plan.Operation} request {step}/{total} ({done} confirmed{pendingTag}){techLabel}.";
                if (attempts == 0 && done == 0 && pendingCount == 0)
                {
                    bodyMessage = $"No order was posted for this request. Stopped at item {step}/{total}{techLabel}: {message}";
                }
                else
                {
                    string confirmedPart = done == 0 ? "Confirmed 0 items."
                        : (done == 1
                            ? $"Confirmed item 1 (1/{total})."
                            : $"Confirmed items 1-{done} ({done}/{total}).");
                    string pendingPart = !unbound && pendingCount > 0
                        ? selected.ActionType=="move_technology" && PlayerViewBoundary.SupportsLiveOrders(current.Meta.BridgeVersion) &&
                          audited[^1].Res is {Succeeded:true,OrderResponse:"Valid",PostOrderResponse:"Valid",PostOrderResponseValue:1}
                            ? $" {pendingCount} submitted item(s) pending/unverified. Do not resubmit."
                            : $" {pendingCount} submitted item(s) pending/unverified (verify before retrying)."
                        : "";
                    string stepStatus = unbound ? "attempted" : unpostedEdit ? "not posted" : attempts >= step ? "submitted" : "not submitted";
                    string tailPart = step >= total
                        ? ""
                        : (step + 1 == total
                            ? $" Item {total} not submitted."
                            : $" Items {step + 1}-{total} not submitted.");
                    bodyMessage = $"{confirmedPart}{pendingPart} Stopped at item {step}/{total}{techLabel} ({stepStatus}): {message}{tailPart} Review the latest research queue before deciding next steps.";
                }
            }
            if ((!ok && plan.Orders.Count > 1) || autoPrereqs.Count > 0)
            {
                int unsubStart = ok ? plan.Orders.Count : (attempts >= step ? step : Math.Max(0, step - 1));
                var pendingItems = audited.Where(a => a.Res.OutcomeKind == OrderOutcomeKind.PendingOrUnverified).Select(a => OrderItemLabel(a.Cmd, current)).ToList();
                var unsubItems = plan.Orders.Skip(unsubStart).Select(o => OrderItemLabel(o, current)).ToList();
                string appliedStr = appliedItems.Count > 0 ? string.Join(", ", appliedItems) : "none";
                string prereqStr = autoPrereqs.Count > 0 ? string.Join(", ", autoPrereqs) : "none";
                string pendingPart = pendingItems.Count > 0 ? $" | [Pending/unverified]=[{string.Join(", ", pendingItems)}]" : "";
                string unsubStr = unsubItems.Count > 0 ? string.Join(", ", unsubItems) : "none";
                string stopReason = ok ? "none" : $"{code}: {(selected != null ? OrderItemLabel(selected, current) : "unknown")} — {message}";
                feedback.Add($"BatchBreakdown: [Applied]=[{appliedStr}] | [Auto-enqueued prerequisites]=[{prereqStr}]{pendingPart} | [Unsubmitted remaining]=[{unsubStr}] | [Stop reason]={stopReason} ({BatchReplayAdvice(skipQueued)})");
            }
            return new(ok, $"{header} {bodyMessage} Attempted {attempts}/{plan.Orders.Count}. Matched replies {matchedReplies}.\n" +
                string.Join("\n",feedback.Append(timeline)), audited,current,code,target){
                    UnsubmittedSites=ok?null:MissingSites(plan,current,code,step,attempts,appliedItems.Count)
                };
        }
        foreach (var cmd in plan.Orders)
        {
            ct.ThrowIfCancellationRequested();
            selected=cmd;step++;
            bool strictReceipt=ActionAvailabilityEvaluator.SupportsBridgeVersion(current,0,6,20);
            if (strictReceipt && !QueueObservationClock.Ready(current,cmd) ||
                plan.Research && !ReadQueue(current,0,true,out _))
                return Finish(false,"QueueUnverified","The selected item or current player state is unbound. No further orders sent.");
            bool department = plan.Research && current.Technology.QueueSource == ResearchVisibility.Department;
            departmentBatch = departmentBatch && strictReceipt && department;
            EmitView("pre_action", cmd, current, "pre_action");
            try { await check(current,cmd); }
            catch (QueueInputException ex)
            {
                EmitView("post_unsubmitted", cmd, current, ex.Code == "QueueChanged" ? "stale_view_unsubmitted" : "not_submitted");
                string? parent = departmentBatch && ex.Code == "AlreadyQueued" ? QueuedParentNotice(current,cmd,autoPrereqs) : null;
                return Finish(false,ex.Code,parent ?? ex.Message,skipQueued:parent != null);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                EmitView("post_unsubmitted", cmd, current, "not_submitted");
                return Finish(false,"QueueCheckUnavailable","The player state could not be confirmed. No further orders sent.");
            }
            // The selection belongs to the original queue. Never rebind an edit to a
            // refreshed sequence. Append/top operations keep their per-item checks.
            if (plan.Operation is "move" or "remove" or "leave_shared" &&
                PlayerViewBoundary.SupportsLiveOrders(current.Meta.BridgeVersion) &&
                (!plan.Research && plan.Operation is ("move" or "remove") && !RepeatedQueueRows.CanIndex(current,plan.City) ||
                 !cmd.Parameters.TryGetValue(QueueIdentity.Field,out var expected) || string.IsNullOrEmpty(expected) ||
                 expected!=QueueIdentity.For(current,plan.Research ? null : plan.City)))
            {
                EmitView("post_unsubmitted", cmd, current, "stale_view_unsubmitted");
                return Finish(false,"QueueChanged",QueueChangedNotice(plan));
            }
            GameActionResultDto result;
            attempts++;
            try { result = await submit(cmd); }
            catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
            {
                var pendingResult = new GameActionResultDto
                {
                    ActionId = cmd.ActionId,
                    ActionType = cmd.ActionType,
                    Succeeded = false,
                    OrderResponse = "NoResponse",
                    OutcomeKind = OrderOutcomeKind.PendingOrUnverified,
                    VerificationMessage = "No bound reply for the latest submission. Do not retry automatically."
                };
                audited.Add((cmd, pendingResult));
                current = await TryRefreshAfterUncertainQueueStepAsync(current, refresh, ct, plan.Research);
                EmitView("post_pending", cmd, current, "submitted_unverified");
                return Finish(false,"PendingOrUnverified","Check the queue before further edits.");
            }
            if (result.ActionId != cmd.ActionId || result.ActionType != cmd.ActionType)
            {
                var pendingResult = new GameActionResultDto
                {
                    ActionId = cmd.ActionId,
                    ActionType = cmd.ActionType,
                    Succeeded = false,
                    OrderResponse = "MismatchedResponse",
                    OutcomeKind = OrderOutcomeKind.PendingOrUnverified,
                    VerificationMessage = "Mismatched order response. Check the queue before any further edits."
                };
                audited.Add((cmd, pendingResult));
                current = await TryRefreshAfterUncertainQueueStepAsync(current, refresh, ct, plan.Research);
                EmitView("post_pending", cmd, current, "submitted_unverified");
                return Finish(false,"PendingOrUnverified","Mismatched order response. Check the queue before any further edits.");
            }
            audited.Add((cmd,result)); matchedReplies++;
            if (!result.Succeeded || result.IsTimeout)
            {
                bool pending = result.IsTimeout || result.OutcomeKind == OrderOutcomeKind.PendingOrUnverified ||
                    result.OrderResponse is "Timeout" or "NoResponse";
                unpostedEdit = plan.Research && !pending && ResearchEditStoppedBeforePost(current,cmd,result);
                result.OutcomeKind = pending ? OrderOutcomeKind.PendingOrUnverified : OrderOutcomeKind.Failed;
                result.VerificationMessage = pending ? "Unconfirmed. No further orders sent." : "Rejected. No further orders sent.";
                string code = pending ? "PendingOrUnverified" : !string.IsNullOrEmpty(result.OrderResponse) ? result.OrderResponse : "QueueRejected";
                string flags = result.EngineFailureFlags is { Count: > 0 } ? $" EngineFailureFlags={string.Join("|",result.EngineFailureFlags)}." : "";
                string validationDiag = pending ? "" : SimulationOrderToolHandler.FormatValidationDiagnostics(result);
                if (cmd.ActionType=="move_technology" && !ActionAvailabilityEvaluator.SupportsBridgeVersion(current,0,6,19) &&
                    ReadQueue(current,0,true,out var rows) && rows.ElementAtOrDefault(Number(cmd.Parameters["fromIndex"],"fromIndex")) is {} tech)
                {
                    string detail = FormatTechPrerequisiteDiagnostics(current,tech.Definition,Number(cmd.Parameters["toIndex"],"toIndex"));
                    if (!string.IsNullOrEmpty(detail)) feedback.Add(detail);
                }
                if (pending) current = await TryRefreshAfterUncertainQueueStepAsync(current, refresh, ct, plan.Research);
                else if (SimulationOrderToolHandler.PlacementBattleNotice(current,plan,cmd,result) is {} clue) feedback.Add(clue);
                EmitView(pending ? "post_pending" : "post_reject", cmd, current, pending ? "submitted_unverified" : "rejected");
                string response=$"{cmd.ActionType} returned {result.OrderResponse}.{flags} {result.Message}{validationDiag} {result.VerificationMessage}";
                if (cmd.ActionType=="move_technology" && cmd.Parameters.TryGetValue(QueueIdentity.Field,out var binding) &&
                    !string.IsNullOrEmpty(binding))
                {
                    bool Private(string value)=>value.Contains(binding,StringComparison.Ordinal) ||
                        value.Contains(QueueIdentity.Field,StringComparison.OrdinalIgnoreCase);
                    if (Private(response)) response="Research move. "+result.VerificationMessage;
                    if (Private(code)) code="QueueRejected";
                }
                return Finish(false,code,response);
            }

            if (QueueTicketMismatch(current,cmd,result,strictReceipt))
            {
                result.OutcomeKind = OrderOutcomeKind.PendingOrUnverified;
                result.VerificationMessage = "The ticket does not confirm acceptance of the selected queue order. No further orders sent.";
                EmitView("post_pending", cmd, current, "submitted_unverified");
                return Finish(false,"PendingOrUnverified",result.VerificationMessage);
            }
            EmpireCompleteHumanView? after=null;
            bool bound=false,matched=false;
            int observations=0;
            string issue="No verified change in the requested queue.";
            // A completed ticket can precede publication of the new frame number.
            // The requested research edit may be visible on the old frame. Preserve
            // its exact sequence for a later read, never as proof of completion.
            int observedFrame=current.Meta.SandboxFrame;
            var clock=strictReceipt?new QueueObservationClock(current):null;
            EmpireCompleteHumanView? lastReadable=null;
            bool departmentMove=department && cmd.ActionType=="move_technology";
            List<Slot>? provisional=null;
            string? verifiedNoOpReason=null,siteReceipt=null,completedResearch=null;
            int effectiveMaxObs = Math.Max(1, maxObservations);
            int effectiveMaxWaitMs = Math.Max(0, maxWaitMs);
            int effectiveMaxBound = Math.Max(1, maxBoundUnverifiedFrames);
            int newerUnverifiedFrames = 0;
            var pollClock = Stopwatch.StartNew();
            for (int observation = 1; observation <= effectiveMaxObs; observation++)
            {
                if (observation > 1 && effectiveMaxWaitMs > 0 && pollClock.ElapsedMilliseconds >= effectiveMaxWaitMs)
                    break;
                ct.ThrowIfCancellationRequested();
                observations = observation;
                int settleDelayMs = observation == 1 ? 140 : 250;
                try { after = await refresh(current, settleDelayMs); }
                catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
                { after = null; }
                bound = false;
                if (after == null || !PlayerViewBoundary.SameFrameScope(current, after) ||
                    current.Meta.BridgeVersion!=after.Meta.BridgeVersion ||
                    after.Meta.SandboxFrame < observedFrame || after.UnavailableSections?.Count != 0)
                { issue = "A complete frame from this turn was unavailable."; break; }
                var timing=clock?.Check(after,observedFrame);
                if(timing==QueueRead.OutOfOrder)
                { issue="Player observation sequence or capture time did not advance."; break; }
                if(timing==QueueRead.Cached)
                {
                    // An earlier independent snapshot can still describe pending positions.
                    if(lastReadable!=null){after=lastReadable;bound=true;}
                    else issue="Waiting for a fresh player observation.";
                    continue;
                }
                observedFrame = after.Meta.SandboxFrame;
                if (departmentMove && !ResearchMoveScope(current, after, cmd))
                { issue = "The research queue identity or its native links could not be confirmed."; break; }
                if (strictReceipt && !plan.Research && cmd.ActionType=="enqueue_construction" &&
                    !ConstructionLocations(current,after,plan.City))
                { issue="The city or construction coordinates disagree. Inspect the queue and map before editing again."; break; }
                if (!ReadQueue(current, plan.City, plan.Research, out var initial) ||
                    !ReadQueue(after, plan.City, plan.Research, out var observed, current))
                { issue = "Queue rows were incomplete or ambiguous."; break; }
                bound = observedFrame > current.Meta.SandboxFrame;
                if (provisional != null && !provisional.SequenceEqual(observed))
                { issue = "The research sequence changed again before confirmation."; break; }
                if (bound && strictReceipt && plan.Research && provisional==null &&
                    cmd.ActionType=="enqueue_technology" && initial.Count==0 && observed.Count==0 &&
                    ImmediateResearch(current,after,cmd,result) is {} completed)
                {
                    completedResearch=completed;
                    matched=true;
                    break;
                }
                if (bound && MatchesQueueEdit(current, after, [cmd], plan.Research))
                {
                    if(strictReceipt && !plan.Research && cmd.ActionType is ("start_empire_wide_construction" or "participate_shared_project")){
                        siteReceipt=SharedSiteReceipt(current,after,cmd,plan.City);
                        if(siteReceipt==null){
                            issue="Placement or participation evidence is incomplete. Check the active project and the city's queue together.";
                            break;
                        }
                    }
                    if (departmentMove && initial.SequenceEqual(observed))
                        IsVerifiedResearchMoveNoOp(current, after, initial, observed, cmd, out verifiedNoOpReason);
                    matched = true;
                    break;
                }
                if (!initial.SequenceEqual(observed))
                {
                    if (!bound && plan.Research && ProvisionalResearch(current, after, initial, observed, cmd))
                    {
                        provisional = observed;
                        issue = $"The requested research sequence was visible only on the original frame {observedFrame}.";
                        continue;
                    }
                    issue = !bound ? "Queue changed without a later frame." :
                        !plan.Research && !CityEditCounts(current,after,cmd,plan.City) ? "City queue length unavailable or inconsistent." :
                        $"A different edit was observed in frame {after.Meta.SandboxFrame}.";
                    break;
                }
                issue = bound && departmentMove ? $"Queue order unchanged at frame {after.Meta.SandboxFrame}." :
                    bound ? $"Queue still unchanged at frame {after.Meta.SandboxFrame}." :
                    $"Still reading frame {current.Meta.SandboxFrame}.";
                if (bound)
                {
                    lastReadable=after;
                    newerUnverifiedFrames++;
                    if (newerUnverifiedFrames >= effectiveMaxBound)
                        break;
                }
            }
            string? researchRead=bound && departmentMove && (matched || provisional==null)
                ? ResearchMoveReading(current,after!,cmd,out researchResult) : null;
            if (!matched)
            {
                if (bound) current = after!;
                result.OutcomeKind = OrderOutcomeKind.PendingOrUnverified;
                result.VerificationMessage = $"Accepted. {issue} Observations={observations}."+
                    (researchRead==null ? "" : " "+researchRead);
                EmitView("post_pending", cmd, current, "submitted_unverified");
                return Finish(false,"PendingOrUnverified",result.VerificationMessage + " Check the latest queue. No further orders sent.");
            }
            result.OutcomeKind = OrderOutcomeKind.Applied;
            appliedItems.Add(OrderItemLabel(cmd, after!));
            result.VerificationMessage = !string.IsNullOrEmpty(verifiedNoOpReason)
                ? $"{verifiedNoOpReason} Confirmed {cmd.ActionType} in frame {after!.Meta.SandboxFrame}. Observations={observations}."
                : $"Confirmed {cmd.ActionType} in frame {after!.Meta.SandboxFrame}. Observations={observations}.";
            if (researchRead!=null)result.VerificationMessage+=" "+researchRead;
            if (completedResearch!=null)result.VerificationMessage+=" "+completedResearch;
            if(siteReceipt!=null)result.VerificationMessage+="\n"+siteReceipt;
            if(!plan.Research && ObservedCityEdit(current,after!,cmd) is {} editCue)
                result.VerificationMessage+="\n"+editCue;
            if(strictReceipt && !plan.Research && cmd.ActionType=="reorder_construction" &&
                ProjectFundingAfterMove(current,after!,cmd,plan.City) is {} funding)
                result.VerificationMessage+="\n"+funding;
            feedback.Add(result.VerificationMessage);
            string[]? autoInserted = null;
            if (plan.Research && cmd.ActionType=="enqueue_technology" &&
                current.Technology.AllTechnologies.Any(x=>x.DefinitionName==cmd.Parameters["technologyName"] &&
                    x.State=="LockedByTechnology"))
            {
                var previous=current.Technology.Queue.Select(x=>x.DefinitionName).ToHashSet(StringComparer.Ordinal);
                var inserted=after.Technology.Queue.Where(x=>!previous.Contains(x.DefinitionName) &&
                    x.DefinitionName!=cmd.Parameters["technologyName"]).Select(x=>x.DefinitionName).ToArray();
                if(inserted.Length>0){autoInserted=inserted;autoPrereqs.AddRange(inserted);feedback.Add("The native order also queued "+string.Join(", ",inserted)+".");}
            }
            EmitView("post_accept", cmd, after, "confirmed", autoInserted);
            if (plan.Research && cmd.ActionType is "remove_technology" or "remove_technology_at")
            {
                var remaining=after.Technology.Queue.Select(x=>x.DefinitionName).ToHashSet(StringComparer.Ordinal);
                var removed=current.Technology.Queue.Where(x=>!remaining.Contains(x.DefinitionName)).Select(x=>x.DefinitionName);
                feedback.Add("Removed from the observed queue: "+string.Join(", ",removed)+".");
            }
            if (!plan.Research)
            {
                var previous = current.Settlements.Single(s=>s.SettlementGuid==plan.City);
                var updated = after.Settlements.Single(s=>s.SettlementGuid==plan.City);
                if (plan.Operation == "move")
                    feedback.Add(FormatMoveInvestedIndustryEcho(previous.ConstructionQueue.Single(q => q.QueueIndex ==
                        Number(cmd.Parameters["fromIndex"],"fromIndex")),updated,Number(cmd.Parameters["toIndex"],"toIndex")));
                else if (plan.Operation == "remove")
                {
                    feedback.Add(FormatQueueBankedIndustryDeltaEcho(previous,updated));
                    if (FormatDroppedSharedParticipationWarning(previous,updated,after) is string lost)
                        feedback.Add(lost);
                }
                else if (plan.Operation == "start_shared" &&
                    FormatNewlyPlacedSharedWonderNotice(true,previous,updated) is string added)
                    feedback.Add(added);
                else if (plan.Operation == "shared" &&
                    FormatSharedParticipationHeadShiftNotice(previous,updated) is string displaced)
                    feedback.Add(displaced);
            }
            current = after;
        }
        return Finish(true,"",plan is {Research:true,Operation:"move",Orders.Count:1} && researchResult!=null ? researchResult : "Queue edits confirmed.");
    }
}
