using System.Diagnostics;
using System.Globalization;
using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator.Tools;

/// <summary>
/// Validates player commands, submits eligible orders and checks the observed state changes.
/// </summary>
public sealed partial class SimulationOrderToolHandler : ITurnToolHandler
{
    public IReadOnlyList<string> HandledTools { get; } = new[]
    {
        "advance_era", "resolve_event", "claim_wonder", "use_affinity",
        "city_buyout", "city_workers", "city_admin", "rename_entity", "change_unit_spawn_position",
        "found_outpost", "upgrade_outpost", "attach_outpost", "detach_territory", "develop_deposit",
        "enact_civic", "repeal_civic", "pick_tenet", "adopt_religion",
        "move_army", "army_cursor_order", "auto_explore", "attack", "army_transfer", "army_upkeep", "army_action",
        "air_command", "agent_action", "acknowledge_report",
        "battle_command", "siege_command",
        "diplomacy", "grievance", "trade_buy", "minor_action", "send_message", "map_ping",
        "surrender_terms", "consulate_action", "congress_action",
        "culture_transition"
    };

    public Task<ToolProcessOutcome> ExecuteAsync(ToolSessionContext ctx,LlmToolCall call,ToolSpec spec,
        Dictionary<string,string> args,EmpireCompleteHumanView view,CancellationToken ct) =>
        ExecuteDecisionAsync(ctx,call,spec,args,view,null,ct);

    internal async Task<ToolProcessOutcome> ExecuteDecisionAsync(ToolSessionContext ctx,LlmToolCall call,
        ToolSpec spec,Dictionary<string,string> args,EmpireCompleteHumanView view,SurrenderDecision? decision,CancellationToken ct)
    {
        var audited = new List<(GameActionCommandDto Cmd, GameActionResultDto Res)>();
        string lower = (call.Name ?? spec.Name).Trim().ToLowerInvariant();
        string targetScopeKey = ToolSessionContext.BuildTargetScopeKey(spec, args);

        if (WrongArmyScope(lower,view,ctx))
            return lower is "army_upkeep" or "army_action" ? new(false,ToolSessionContext.NoLiveView,audited,view,"SnapshotUnavailable",targetScopeKey)
                : new(false,"ERROR [CursorSelection] Refresh your current turn. No order sent.",audited,view,"CursorSelection",targetScopeKey);
        if (lower=="trade_buy" && !PlayerViewBoundary.SupportsLiveOrders(view.Meta.BridgeVersion))
            return new ToolProcessOutcome(false,"ERROR [TradeReadOnly] This archive has no live order reviews. Reconnect to a current bridge.",
                audited,view,"TradeReadOnly",targetScopeKey);
        var (mapErr, mappedCmd) = TranslateToBridgeCommand(call.Id, lower, args, view);
        if (mapErr != null || mappedCmd == null)
        {
            string code = ToolSessionContext.ExtractErrorCode(mapErr ?? "", "InvalidArguments");
            string hint=DecisionReadback(lower,view);
            if (lower=="trade_buy" && mappedCmd==null &&
                mapErr=="ERROR [TradeSelection] Select one current seller resource by its exact ID.")
                hint+=SellerResourceReadback(ctx,args,view);
            if (hint.Length>0 && code is "StaleEvent" or "EventListIncomplete" or "EventChoiceUnavailable")
                ctx.NeedsFreshViewBeforeNextMutation=true;
            return new ToolProcessOutcome(false,(mapErr ?? "ERROR [InvalidArguments]: Could not build command.")+hint,
                audited,view,code,targetScopeKey);
        }
        if(lower=="auto_explore" && BeforeExplore(ctx,mappedCmd,view,targetScopeKey) is {} readout)return readout;
        if (mappedCmd.ActionType=="configure_surrender_terms" && PlayerViewBoundary.SupportsLiveOrders(view.Meta.BridgeVersion) &&
            SurrenderSelection.Parse(mappedCmd.Parameters) is { Configuring:true, Submit:false } terms &&
            terms.Current(view) is { } shown && terms.OwnDraft(view.Meta.EmpireIndex,shown) && terms.Check(view)==null &&
            (!terms.Edits || terms.TermsMatch(shown)))
            return new ToolProcessOutcome(true,"Read only. "+NegotiationMenu.Describe(view,shown,terms.Other)+" "+
                $"Review view_panel(tab=\"diplomacy\",targetId=\"{terms.Other}\"). No order sent.",
                audited,view,TargetKey:targetScopeKey);
        var (sanitizedList, preNotes) = CommandPreFlightSanitizer.SanitizeBatch(view, new List<GameActionCommandDto> { mappedCmd });
        if (sanitizedList.Count == 0)
        {
            string dropReason = preNotes.FirstOrDefault() ?? "Operation is redundant or blocked by current game state.";
            return new ToolProcessOutcome(false, $"ERROR [PreFlightRejected]: {dropReason}", audited, view, "PreFlightRejected", targetScopeKey);
        }
        var cmd = sanitizedList[0];
        string? validationError = ValidateAgainstLiveState(cmd, view);
        if (validationError==null && lower=="city_buyout" && cmd.ActionType=="buyout_available_construction")
            validationError = view.Meta.EmpireIndex!=ctx.EmpireIndex || view.Meta.Turn!=ctx.Turn
                ? ToolSessionContext.NoLiveView : ValidateDirectSiegePurchase(cmd,view,ctx.EmpireIndex,ctx.Turn)
                    ?? DirectRepeatableConflict(cmd,view,ctx.EmpireIndex,ctx.Turn);
        if (validationError != null)
        {
            string vCode = ToolSessionContext.ExtractErrorCode(validationError, "PreFlightRejected");
            if (vCode == "DiplomacyUnavailable")
                validationError = DiplomacyAgreementOptions.Preflight(ctx, cmd, view, validationError);
            if (vCode is "DiplomacyUnavailable" or "InvalidTerms")
                validationError = DiplomacyAgreementOptions.RecheckWar(ctx, cmd, view, vCode, validationError);
            audited.Add((cmd, new GameActionResultDto
            {
                ActionId = cmd.ActionId, ActionType = cmd.ActionType,
                Succeeded = false, OrderType = "PreFlightValidation",
                OrderResponse = vCode, Message = validationError
            }));
            string annex=lower=="use_affinity" && vCode=="AffinityAbilityUnavailable"
                ? AnnexConflictReadback(ctx.EmpireIndex,ctx.Turn,call,cmd,view,validationError) : "";
            string sight=lower=="air_command" && vCode=="OperationUnavailable"
                ? StrikeSightNote(ctx,call,args,cmd,view,validationError) : "";
            return new ToolProcessOutcome(false,validationError+DecisionReadback(lower,view)+annex+
                WorkerStopNote(lower,vCode,ctx,call.Id,cmd,view)+sight,audited,view,vCode,targetScopeKey);
        }
        if (decision?.Check(cmd,view) is {} rejectedTerms) return rejectedTerms;
        string b1Suffix = FormatB1BuyAllWarningForCommand(cmd, view) is string b1W ? " " + b1W : string.Empty;
        ctx.Recorder?.RecordActionView(ctx.Turn, ctx.EmpireIndex, lower, cmd.ActionType, "pre_action", view, cmd.ActionId);
        var plainMove=lower=="move_army" ? PlainMoveRead.Capture(ctx,view,call.Id,cmd) : null;
        var split=lower=="army_transfer" ? SplitEdgeRead.Capture(ctx,view,call.Id,cmd) : null;
        GameActionResultDto primaryRes;
        try { primaryRes=await ctx.DispatchSingleBridgeCommandAsync(cmd,ct); }
        catch (Exception e) when (ToolSessionContext.UnresolvedTransport(e,ct))
        {
            // This is a local audit marker. Never copy a different order's response.
            primaryRes=new GameActionResultDto
            {
                ActionId=cmd.ActionId, ActionType=cmd.ActionType, Succeeded=false,
                OrderResponse="NoResponse", OutcomeKind=OrderOutcomeKind.PendingOrUnverified
            };
        }
        audited.Add((cmd,primaryRes));
        if (!IsTimeoutResult(primaryRes) &&
            (primaryRes.OrderResponse is "NoResponse" or "NullTicket" or "Exception" ||
            !primaryRes.Succeeded && primaryRes.OutcomeKind==OrderOutcomeKind.PendingOrUnverified))
        {
            const string message="Order outcome unverified. Do not resubmit. Check the current player panel.";
            primaryRes.OutcomeKind=OrderOutcomeKind.PendingOrUnverified;
            primaryRes.VerificationMessage=message;
            ctx.MarkCardinalitySuccess(spec,targetScopeKey,cmd.ActionType);
            var observed=await ctx.ObserveUncertainSubmissionAsync(view,ct);
            ctx.NeedsFreshViewBeforeNextMutation = true;
            ctx.Recorder?.RecordActionView(ctx.Turn, ctx.EmpireIndex, lower, cmd.ActionType, "post_pending", observed, cmd.ActionId);
            return new ToolProcessOutcome(false,AppendUnique("WARNING [PendingOrUnverified] "+message,b1Suffix),
                audited,observed,"PendingOrUnverified",targetScopeKey);
        }
        if (!primaryRes.Succeeded && !IsTimeoutResult(primaryRes))
        {
            // Present only the original result. A later observation can never turn a rejected order into a success.
            if (IsMapPing(cmd.ActionType) && primaryRes.FailureCode=="PingSelectionExpired")
            {
                ctx.NeedsFreshViewBeforeNextMutation=true;
                return new ToolProcessOutcome(false,
                    "ERROR [PingSelectionExpired] The bridge could no longer verify the selected message or audience. "+
                    "Refresh "+MapPingPanel.Selector+". No automatic retry.",audited,view,"PingSelectionExpired",targetScopeKey);
            }
            bool contactBusy=cmd.ActionType=="send_diplomatic_telegram" && primaryRes.ActionId==cmd.ActionId &&
                primaryRes.ActionType==cmd.ActionType && primaryRes.OrderType=="DiplomaticTelegram" &&
                primaryRes.OrderResponse=="NotGameOrder" && primaryRes.PostOrderResponse==null &&
                primaryRes.FailureCode=="ContactReadBusy";
            string code=ResolveFailureCode(primaryRes,contactBusy);
            string? site=SiteRejection(cmd,primaryRes,view);
            string flags=site==null && primaryRes.EngineFailureFlags is {Count:>0} ?
                $" Engine validation [{string.Join(", ",primaryRes.EngineFailureFlags)}]." : "";
            string validationDiag=site==null ? FormatValidationDiagnostics(primaryRes) : "";
            string route=site==null ? PathFailureDetail(cmd,primaryRes,view)+DirectCheckDetail(primaryRes) : "";
            if(site==null && plainMove!=null)route+=plainMove.Hint(ctx,view,call.Id,cmd,primaryRes);
            var observed=await TryRefreshFailureStateAsync(ctx,cmd,view,ct,primaryRes.OrderResponse,primaryRes.Message);
            var nextView = observed?.View ?? view;
            if (ReferenceEquals(nextView, view) || nextView.Meta.SandboxFrame <= view.Meta.SandboxFrame || ctx.LastRefreshFailed)
                ctx.NeedsFreshViewBeforeNextMutation = true;
            string purchase=PurchaseReadback(cmd,primaryRes,view,observed?.View,ctx.LastRefreshFailed);
            if(site!=null)site+=CampRejectionDetail(cmd,primaryRes,view,observed?.View,ctx.LastRefreshFailed);
            string readback=lower=="surrender_terms"?DiplomacyAgreementOptions.RejectedSurrender(ctx,call,cmd,primaryRes,view,observed?.View):DecisionReadback(lower,view,nextView,ctx.LastRefreshFailed);
            if(lower=="air_command")readback+=FlightRecheckDetail(ctx,call.Id,cmd,primaryRes,view,nextView);
            if(split!=null && observed is {EarlyError:null,ErrorCode:null})readback+=split.Hint(ctx,view,call.Id,cmd,primaryRes,nextView);
            if(lower=="battle_command")readback+=BattleCommandRejection(code,cmd,primaryRes,view,ctx,call,observed);
            if(lower=="grievance")readback+=GrievanceRecheck(cmd,primaryRes,view,ctx,call,observed);
            ctx.Recorder?.RecordActionView(ctx.Turn, ctx.EmpireIndex, lower, cmd.ActionType, "post_reject", nextView, cmd.ActionId);
            return new ToolProcessOutcome(false,AppendUnique($"ERROR [{code}]{purchase} {site??primaryRes.Message}{flags}{validationDiag}{route}{readback}",b1Suffix),
                audited,nextView,code,targetScopeKey);
        }
        if (IsMetaOrderSuccess(primaryRes, cmd.ActionType))
        {
            primaryRes.OutcomeKind = primaryRes.Succeeded ? OrderOutcomeKind.Applied : primaryRes.OutcomeKind;
            ctx.MarkCardinalitySuccess(spec, targetScopeKey, cmd.ActionType);
            var refreshedView = view;
            if (ctx.Bridge != null)
            {
                try
                {
                    var live = await ctx.RefreshViewAfterMutationAsync(view, includeHexes: false, isSpatialMutation: false, ct, settleDelayMs: 0);
                    if (!ctx.LastRefreshFailed && !ReferenceEquals(live, view))
                        refreshedView = live;
                    else
                        ctx.NeedsFreshViewBeforeNextMutation = true;
                }
                catch (Exception e) when (ToolSessionContext.UnresolvedTransport(e, ct))
                {
                    ctx.NeedsFreshViewBeforeNextMutation = true;
                }
            }
            else
            {
                ctx.NeedsFreshViewBeforeNextMutation = true;
            }
            if (ReferenceEquals(refreshedView, view) || refreshedView.Meta.SandboxFrame <= view.Meta.SandboxFrame || ctx.LastRefreshFailed)
                ctx.NeedsFreshViewBeforeNextMutation = true;
            ctx.Recorder?.RecordActionView(ctx.Turn, ctx.EmpireIndex, lower, cmd.ActionType, "post_accept", refreshedView, cmd.ActionId);
            return new ToolProcessOutcome(true, $"SUCCESS: {primaryRes.Message}", audited, refreshedView, TargetKey: targetScopeKey);
        }

        bool spatialChanged = IsMapPing(cmd.ActionType) || cmd.ActionType is "army_cursor_order" or "change_army_awake_state" or "further_actions" || cmd.Parameters.ContainsKey("reportId") || FieldOperationRules.Covered(cmd.ActionType) || cmd.ActionType is "configure_surrender_terms" or "attack_target" or "create_battle" or "goto_and_create_battle" or "reinforce_battle" or "join_battle" or "goto_and_join_battle" or "battle_tactical" or "found_outpost" or "goto_and_settle" or "goto_and_cut_forest" or "goto_and_use_settler_ability" or "move_army" or "evolve_outpost_to_city"
            or "attach_territory_to_city" or "detach_territory_from_city" or "invest_resource_deposit" or "use_affinity_ability" or "cancel_army_action"
            or "buyout_available_construction"
            or "evolve_culture" or "transcend_culture" or "buyout_construction" or "split_army" or "transfer_units" or "ransack_tile"
            or "use_settler_ability" or "use_airport" or "cut_forest" or "merge_city" or "buy_neighbour_territory"
            or "liberate_settlement" or "cancel_camp" or "fly_squadron" or "air_strike" or "missile_strike"
            or "nuclear_strike" or "artillery_strike" or "disband_units" or "disband_air_units"
            or "rent_mercenary_army" or "give_camp_to_minor"
            or "retreat_battle" or "instant_resolve_battle" or "manage_siege" or "battle_surrender"
            or "demilitarize_territory";

        bool isBattleOrder = cmd.ActionType is "battle_tactical" or "set_battle_ai_control" or "set_battle_auto_deploy" or "confirm_battle" or "instant_resolve_battle"
            or "acknowledge_battle_result" or "retreat_battle" or "battle_surrender" or "manage_siege" or "attack_target" or "create_battle" or "goto_and_create_battle" or "join_battle" or "goto_and_join_battle"
            or "air_strike" or "artillery_strike" or "missile_strike" or "nuclear_strike";
        bool isNextFrameOrder = IsNextFrameOrder(cmd.ActionType, primaryRes);
        int settleMs = isBattleOrder ? 650 : (cmd.ActionType.Equals("move_army", StringComparison.OrdinalIgnoreCase) ? 200 : (isNextFrameOrder ? 220 : 140));
        (OrderOutcomeKind Outcome,string Feedback)? boundaryReceipt=null;
        Action<EmpireCompleteHumanView>? boundaryCheck=null;
        if (ctx.AfterReady && primaryRes.Succeeded && !IsTimeoutResult(primaryRes) &&
            (cmd.ActionType is "confirm_battle" or "retreat_battle" or "instant_resolve_battle"
                 or "acknowledge_battle_result" or "battle_surrender" ||
             (cmd.ActionType == "manage_siege" &&
              (cmd.Parameters.GetValueOrDefault("decision") ?? cmd.Parameters.GetValueOrDefault("operation")) is "abandon" or "continue" or "surrender" or "assault") ||
             (cmd.ActionType == "battle_tactical" && cmd.Parameters.GetValueOrDefault("operation") is
                 TacticalRules.EndRound or TacticalRules.Attack or TacticalRules.MoveAttack or
                 TacticalRules.Move or TacticalRules.Breach or TacticalRules.MoveBreach or
                 TacticalRules.EndPlacement or TacticalRules.EndUnit)))
            boundaryCheck=fresh=>boundaryReceipt=TryBoundaryEndRound(ctx.EmpireIndex,cmd,primaryRes,view,fresh);
        var afterView = await ctx.RefreshViewAfterMutationAsync(view, includeHexes: spatialChanged, isSpatialMutation: spatialChanged,
            ct, settleDelayMs: settleMs, observeBoundary:boundaryCheck);
        if (IsTimeoutResult(primaryRes))
        {
            // Batch 1 (P0-A) timeout light re-check: the order may still be landing on the main thread. Give the
            // Sandbox one extra frame window and re-read a fresh view ONCE (read-only) before classifying the diff.
            await Task.Delay(200, ct);
            afterView = await ctx.RefreshViewAfterMutationAsync(view, includeHexes: spatialChanged, isSpatialMutation: spatialChanged, ct, settleDelayMs: 120);
        }
        HashSet<DisputedEngagement>? disputes=(primaryRes.SubmittedTargetKind=="Army" || primaryRes.SubmittedVisibleSettlement is >0) &&
            cmd.ActionType is "attack_target" or "create_battle" or "goto_and_create_battle" ? new() : null;
        MarchWindow? positions=null;
        bool waitForArrival=PlayerViewBoundary.SupportsLiveOrders(view.Meta.BridgeVersion) &&
            ArrivalOrder(cmd.ActionType)!=null;
        bool directPlacement=cmd.ActionType=="found_outpost" && PlayerViewBoundary.SupportsLiveOrders(view.Meta.BridgeVersion);
        if (waitForArrival)
        {
            afterView=await ReadArrivalAsync(cmd,primaryRes,view,afterView,
                (v,token)=>ctx.RefreshViewAfterMutationAsync(v,true,true,token,settleDelayMs:240),
                ()=>ctx.InputClosed,ct);
        }
        else if (cmd.ActionType.Equals("move_army", StringComparison.OrdinalIgnoreCase) &&
            primaryRes.Succeeded &&
            ulong.TryParse(cmd.Parameters.GetValueOrDefault("armyGuid"), out ulong movedGuid))
        {
            int destTile = int.TryParse(cmd.Parameters.GetValueOrDefault("tileIndex"), out int dt) ? dt : -1;
            var bA = view.Military.OwnArmies.FirstOrDefault(a => a.ArmyGuid == movedGuid);
            int? prevTile = bA != null && bA.TileIndex >= 0 ? (int?)bA.TileIndex : null;
            float? prevMp = HumankindArena.CliHost.EnginePanelInspector.RemainingMovement(bA);

            // Patrol #95 (FB#2 / FB#3): Multi-hex OrderGoTo steps asynchronously (~200-350ms/hex in 15-FPS ZeroRender,
            // plus curiosity pickup / vision-refresh pauses). Wait patiently while the army still has remaining MP
            // and an active same-turn GoTo toward destTile so stale mid-walk snapshots (e.g. MP=2/4 at intermediate hex)
            // are never returned prematurely (exits immediately as soon as arrived, exhaustedMp, or locked in combat).
            int consecutiveUnchanged = 0;
            int sampled=view.Meta.SandboxFrame;
            positions=MarchWindow.Open(view,cmd,primaryRes);
            var march=Stopwatch.StartNew();
            for (int settleAttempt=0; march.Elapsed<TimeSpan.FromSeconds(45); settleAttempt++)
            {
                // Re-reading a frame does not establish a stationary army. In ZeroRender a
                // valid GoTo may still be waiting for the next published simulation frame.
                if (ctx.InputClosed || !PlayerViewBoundary.SameFrameScope(view,afterView)) break;
                if (afterView.Meta.SandboxFrame<=sampled && PlayerViewBoundary.SupportsLiveOrders(view.Meta.BridgeVersion))
                {
                    if (march.Elapsed>=TimeSpan.FromSeconds(8))break;
                    afterView=await ctx.RefreshViewAfterMutationAsync(afterView,true,true,ct,settleDelayMs:220);
                    continue;
                }
                sampled=afterView.Meta.SandboxFrame;
                positions?.Add(afterView);
                var aA = afterView.Military.OwnArmies.FirstOrDefault(a => a.ArmyGuid == movedGuid);
                if (!ShouldContinueMoveArmySettlePoll(aA, destTile, afterView.Meta.Turn, prevTile, prevMp, settleAttempt, ref consecutiveUnchanged, string.Equals(primaryRes.OrderType, "OrderGoTo", StringComparison.Ordinal) && string.Equals(primaryRes.OrderResponse, "Valid", StringComparison.OrdinalIgnoreCase) && string.Equals(primaryRes.PostOrderResponse, "Valid", StringComparison.OrdinalIgnoreCase)))
                    break;

                prevTile = aA!.TileIndex;
                prevMp = HumankindArena.CliHost.EnginePanelInspector.RemainingMovement(aA);
                afterView = await ctx.RefreshViewAfterMutationAsync(afterView, includeHexes: true, isSpatialMutation: true, ct, settleDelayMs: 240);
            }
            afterView=await RefreshArrivalRoster(ctx,cmd,primaryRes,view,afterView,positions,call,march.Elapsed,ct);
        }
        else if (cmd.ActionType.Equals("further_actions", StringComparison.OrdinalIgnoreCase) &&
                 primaryRes.Succeeded && !IsTimeoutResult(primaryRes) &&
                 ArmyReadinessOptions.Continuing(view) is { Length: > 0 } resumedRoutes)
        {
            var tracker = resumedRoutes.ToDictionary(a => a.ArmyGuid, a => (a.TileIndex, HumankindArena.CliHost.EnginePanelInspector.RemainingMovement(a), 0));
            int sampled = view.Meta.SandboxFrame;
            var march = Stopwatch.StartNew();
            while (march.Elapsed < TimeSpan.FromSeconds(45))
            {
                if (ctx.InputClosed || !PlayerViewBoundary.SameFrameScope(view, afterView)) break;
                if (afterView.Meta.SandboxFrame <= sampled && PlayerViewBoundary.SupportsLiveOrders(view.Meta.BridgeVersion))
                {
                    if (march.Elapsed >= TimeSpan.FromSeconds(8)) break;
                    afterView = await ctx.RefreshViewAfterMutationAsync(afterView, true, true, ct, settleDelayMs: 220);
                    continue;
                }
                sampled = afterView.Meta.SandboxFrame;
                if (!ShouldContinueFurtherActionsSettlePoll(resumedRoutes, view, afterView, tracker))
                    break;
                afterView = await ctx.RefreshViewAfterMutationAsync(afterView, includeHexes: true, isSpatialMutation: true, ct, settleDelayMs: 240);
            }
        }
        else if(directPlacement)
        {
            afterView=await ReadDirectPlacementAsync(ctx.EmpireIndex,cmd,primaryRes,view,afterView,
                (v,token)=>ctx.RefreshViewAfterMutationAsync(v,true,true,token,settleDelayMs:250),
                ()=>ctx.InputClosed || ctx.LastRefreshFailed,ct);
        }
        else if (cmd.ActionType.Equals("found_outpost", StringComparison.OrdinalIgnoreCase) && primaryRes.Succeeded)
        {
            int? territory = PlacementTerritory(view, cmd);
            for (int retry = 0; retry < 4; retry++)
            {
                if (afterView.Settlements.Count > view.Settlements.Count ||
                    BalanceReading.Influence(afterView.Economy) < BalanceReading.Influence(view.Economy) ||
                    OwnsPlacementTerritory(afterView, territory, ctx.EmpireIndex)) break;
                afterView = await ctx.RefreshViewAfterMutationAsync(view, true, true, ct, settleDelayMs: 180);
            }
        }
        else if (cmd.ActionType.Equals("attach_territory_to_city", StringComparison.OrdinalIgnoreCase) && primaryRes.Succeeded)
        {
            // OrderAttachTerritoryToCity may take 250-550ms across 15-FPS ZeroRender frames to merge the outpost into AttachedTerritoryIndices.
            ulong.TryParse(cmd.Parameters.GetValueOrDefault("citySettlementGuid"), out ulong cGuid);
            ulong oGuid = ResolveAttachCampSettlementGuid(cmd.Parameters);
            for (int retry = 0; retry < 4; retry++)
            {
                if(AttachedSiteReady(cmd,view,afterView,cGuid,oGuid,out _))break;
                afterView = await ctx.RefreshViewAfterMutationAsync(view, includeHexes: true, isSpatialMutation: true, ct, settleDelayMs: 180);
            }
        }
        else if (cmd.ActionType.Equals("evolve_outpost_to_city", StringComparison.OrdinalIgnoreCase) && primaryRes.Succeeded)
        {
            ulong.TryParse(cmd.Parameters.GetValueOrDefault("settlementGuid"), out ulong sGuid);
            for (int retry = 0; retry < 4; retry++)
            {
                var aSett = afterView.Settlements?.FirstOrDefault(s => s?.SettlementGuid == sGuid);
                if (string.Equals(aSett?.Status, "City", StringComparison.OrdinalIgnoreCase)) break;
                afterView = await ctx.RefreshViewAfterMutationAsync(view, includeHexes: true, isSpatialMutation: true, ct, settleDelayMs: 180);
            }
        }
        else if (cmd.ActionType.Equals("detach_territory_from_city", StringComparison.OrdinalIgnoreCase) && primaryRes.Succeeded)
        {
            ulong.TryParse(cmd.Parameters.GetValueOrDefault("citySettlementGuid"), out ulong cGuid);
            var bCity = view.Settlements.FirstOrDefault(s => s.SettlementGuid == cGuid);
            int? beforeCount = bCity?.AttachedTerritoryIndices?.Count;
            for (int retry = 0; retry < 4; retry++)
            {
                var aCity = afterView.Settlements.FirstOrDefault(s => s.SettlementGuid == cGuid);
                if ((aCity != null && beforeCount.HasValue && aCity.AttachedTerritoryIndices != null && aCity.AttachedTerritoryIndices.Count < beforeCount.Value) || afterView.Settlements.Count > view.Settlements.Count) break;
                afterView = await ctx.RefreshViewAfterMutationAsync(view, includeHexes: true, isSpatialMutation: true, ct, settleDelayMs: 180);
            }
        }
        else if (cmd.ActionType.Equals("split_army", StringComparison.OrdinalIgnoreCase) && primaryRes.Succeeded &&
                 !PlayerViewBoundary.SupportsLiveOrders(view.Meta.BridgeVersion))
        {
            // The new split army can appear one frame after the source shrinks.
            for (int retry = 0; retry < 3; retry++)
            {
                bool hasNewArmy = afterView.Military.OwnArmies.Any(a => view.Military.OwnArmies.All(ba => ba.ArmyGuid != a.ArmyGuid));
                if (hasNewArmy) break;
                afterView = await ctx.RefreshViewAfterMutationAsync(view, includeHexes: true, isSpatialMutation: true, ct, settleDelayMs: 220);
            }
        }
        else if ((cmd.ActionType is "attack_target" or "create_battle" or "goto_and_create_battle") &&
                 primaryRes.Succeeded &&
                 ulong.TryParse(cmd.Parameters.GetValueOrDefault("attackerArmyGuid"), out ulong atkSettleGuid))
        {
            // Patrol #111 (FB#78): Siege/Battle creation can lock the attacking army 1 frame before ActiveSieges/ActiveBattles updates.
            var bAtkSettle = view.Military.OwnArmies.FirstOrDefault(a => a.ArmyGuid == atkSettleGuid);
            var aAtkSettle = afterView.Military.OwnArmies.FirstOrDefault(a => a.ArmyGuid == atkSettleGuid);
            bool lockedWithoutNewBattleOrSiege = bAtkSettle != null && bAtkSettle.IsLocked==false &&
                                                 aAtkSettle != null && aAtkSettle.IsLocked==true &&
                                                 afterView.Military.ActiveBattles.Count == view.Military.ActiveBattles.Count &&
                                                 afterView.Military.ActiveSieges.Count == view.Military.ActiveSieges.Count;
            if (lockedWithoutNewBattleOrSiege)
            {
                if(disputes!=null && afterView.Military.ActiveBattles.Count>0) _=VerifyDuringReadback(ctx.EmpireIndex,cmd,primaryRes,view,afterView,disputes);
                afterView = await ctx.RefreshViewAfterMutationAsync(view, includeHexes: false, isSpatialMutation: false, ct, settleDelayMs: 250);
            }
        }
        bool liveOrders = PlayerViewBoundary.SupportsLiveOrders(view.Meta.BridgeVersion);
        bool isLiveStrikeMission = liveOrders && primaryRes.Succeeded && !IsTimeoutResult(primaryRes) &&
            cmd.ActionType is "air_strike" or "missile_strike" or "artillery_strike" or "nuclear_strike";
        bool isFastFieldOrAck = liveOrders && primaryRes.Succeeded && !IsTimeoutResult(primaryRes) &&
            !waitForArrival && IsFastFieldOrAckNextFrameOrder(cmd.ActionType);
        if (!waitForArrival && !directPlacement && !isLiveStrikeMission && !isFastFieldOrAck &&
            primaryRes.Succeeded && !IsTimeoutResult(primaryRes) &&
            (isNextFrameOrder || cmd.ActionType is "attack_target" or "create_battle" or "goto_and_create_battle"))
        {
            afterView = await PollNextFrameOrderAsync(ctx.EmpireIndex, cmd, primaryRes, view, afterView,
                (v, token) => ctx.RefreshViewAfterMutationAsync(v,
                    includeHexes: spatialChanged, isSpatialMutation: spatialChanged, token, settleDelayMs: 250, observeBoundary: boundaryCheck),
                () => ctx.InputClosed || boundaryReceipt != null || ctx.LastRefreshFailed, ct, disputes:disputes);
        }
        if(liveOrders && cmd.ActionType=="buyout_available_construction")
            afterView=await RefreshRecruitmentOnce(cmd,primaryRes,view,afterView,
                (v,token)=>ctx.RefreshViewAfterMutationAsync(v,true,true,token,settleDelayMs:1800),
                ()=>ctx.InputClosed || ctx.LastRefreshFailed || ctx.AfterReady,ct);
        // Watch for the same participant's receipt. This loop sends no orders.
        bool waitForEvidence=cmd.ActionType is "army_cursor_order" or "change_army_awake_state" or "further_actions" or "move_army" or "split_army" or "transfer_units" or "create_battle" or "goto_and_create_battle" or
                "battle_surrender" or "set_battle_ai_control" or "set_battle_auto_deploy" or "confirm_battle" or "manage_siege" or "acknowledge_battle_result" or
                "instant_resolve_battle" or "retreat_battle" or "reinforce_battle" or "join_battle" or "goto_and_join_battle" ||
            IsCultureEdit(cmd.ActionType) ||
            (cmd.ActionType is "disband_units" or "disband_air_units" && primaryRes.ObservedDisband!=null) ||
            AwaitTacticalReceipt(cmd,primaryRes,view,afterView) ||
            cmd.ActionType=="diplomatic_action" && cmd.Parameters.GetValueOrDefault("action") is string act &&
                (act=="RefuseDemands" || act.StartsWith("Propose",StringComparison.Ordinal));
        if (primaryRes.Succeeded && !IsTimeoutResult(primaryRes) && waitForEvidence && liveOrders)
        {
            var wait=Stopwatch.StartNew();
            while (!ctx.InputClosed && boundaryReceipt == null && wait.Elapsed<TimeSpan.FromSeconds(12) &&
                (cmd.ActionType!="battle_tactical" || AwaitTacticalReceipt(cmd,primaryRes,view,afterView)) &&
                VerifyDuringReadback(ctx.EmpireIndex,cmd,primaryRes,view,afterView,disputes).Outcome==OrderOutcomeKind.PendingOrUnverified)
            {
                var pendingView=afterView;
                afterView=await ctx.RefreshViewAfterMutationAsync(afterView,true,true,ct,settleDelayMs:250,observeBoundary:boundaryCheck);
                positions?.ObservePendingRoute(pendingView,afterView,cmd,primaryRes,call,
                    !ctx.InputClosed && !ctx.LastRefreshFailed && boundaryReceipt==null);
            }
        }
        else if (isFastFieldOrAck && !waitForEvidence)
        {
            afterView = await PollFastNextFrameEvidenceAsync(ctx.EmpireIndex, cmd, primaryRes, view, afterView,
                (v, token) => ctx.RefreshViewAfterMutationAsync(v, includeHexes: spatialChanged, isSpatialMutation: spatialChanged,
                    token, settleDelayMs: 180, observeBoundary: boundaryCheck),
                () => ctx.InputClosed || ctx.LastRefreshFailed, ct);
        }

        var (outcomeKind, stateFeedback) = boundaryReceipt ??
            VerifyDuringReadback(ctx.EmpireIndex, cmd, primaryRes, view, afterView,disputes);
        bool verifiedOk = outcomeKind == OrderOutcomeKind.Applied;
        if (isLiveStrikeMission)
        {
            Task<EmpireCompleteHumanView> ReadFlight(EmpireCompleteHumanView v,CancellationToken token)=>
                ctx.RefreshViewAfterMutationAsync(v,true,true,token,settleDelayMs:220);
            bool StopPolling() => ctx.InputClosed || ctx.LastRefreshFailed;
            if (cmd.ActionType=="air_strike" && ulong.TryParse(cmd.Parameters.GetValueOrDefault("squadronGuid"),out ulong flown))
            {
                var (returned, reportConflict) = await PollAirMissionAsync(view,afterView,cmd,primaryRes,flown,ReadFlight,StopPolling,ct);
                afterView=returned;
                if (!reportConflict && primaryRes.ObservedAirReport is {} receipt && MatchesAirReceipt(view,afterView,cmd,primaryRes,receipt))
                {
                    outcomeKind=OrderOutcomeKind.Applied;
                    stateFeedback=AirReceiptFeedback(receipt);
                    verifiedOk=true;
                }
                else if (reportConflict)
                {
                    outcomeKind=OrderOutcomeKind.PendingOrUnverified;
                    stateFeedback="No single published result matched the selected mission. Do not resubmit automatically.";
                    verifiedOk=false;
                }
                else
                {
                    var recheck=VerifySimulationStateDiffOutcome(ctx.EmpireIndex,cmd,primaryRes,view,afterView);
                    (outcomeKind,stateFeedback)=recheck;
                    verifiedOk=outcomeKind==OrderOutcomeKind.Applied;
                }
                if (verifiedOk)stateFeedback+=MissionReturnText(afterView,flown);
            }
            else if (cmd.ActionType=="missile_strike" && ulong.TryParse(cmd.Parameters.GetValueOrDefault("squadronGuid"),out ulong missileSq))
            {
                var returned=await PollStrikeMissionAsync(ctx.EmpireIndex,cmd,primaryRes,view,afterView,
                    v=>ResolvingMission(v,missileSq),ReadFlight,StopPolling,ct);
                if (!ReferenceEquals(returned,afterView))
                {
                    afterView=returned;
                    var recheck=VerifySimulationStateDiffOutcome(ctx.EmpireIndex,cmd,primaryRes,view,afterView);
                    (outcomeKind,stateFeedback)=recheck;
                    verifiedOk=outcomeKind==OrderOutcomeKind.Applied;
                }
                if (verifiedOk)stateFeedback+=MissionReturnText(afterView,missileSq);
            }
            else if (cmd.ActionType=="artillery_strike" && ulong.TryParse(cmd.Parameters.GetValueOrDefault("armyGuid"),out ulong batteryGuid))
            {
                var returned=await PollStrikeMissionAsync(ctx.EmpireIndex,cmd,primaryRes,view,afterView,
                    v=>ResolvingArtilleryMission(v,batteryGuid),ReadFlight,StopPolling,ct);
                if (!ReferenceEquals(returned,afterView))
                {
                    afterView=returned;
                    var recheck=VerifySimulationStateDiffOutcome(ctx.EmpireIndex,cmd,primaryRes,view,afterView);
                    (outcomeKind,stateFeedback)=recheck;
                    verifiedOk=outcomeKind==OrderOutcomeKind.Applied;
                }
            }
            else if (cmd.ActionType=="nuclear_strike" && ulong.TryParse(cmd.Parameters.GetValueOrDefault("squadronGuid"),out ulong nukeSq))
            {
                var returned=await PollStrikeMissionAsync(ctx.EmpireIndex,cmd,primaryRes,view,afterView,
                    v=>ResolvingMission(v,nukeSq),ReadFlight,StopPolling,ct);
                if (!ReferenceEquals(returned,afterView))
                {
                    afterView=returned;
                    var recheck=VerifySimulationStateDiffOutcome(ctx.EmpireIndex,cmd,primaryRes,view,afterView);
                    (outcomeKind,stateFeedback)=recheck;
                    verifiedOk=outcomeKind==OrderOutcomeKind.Applied;
                }
                if (verifiedOk)stateFeedback+=MissionReturnText(afterView,nukeSq);
            }
        }
        MarchReading? movement=null;
        if(verifiedOk && !ctx.InputClosed && !ctx.LastRefreshFailed && positions!=null)
            (movement,stateFeedback)=positions.DescribeArrival(stateFeedback,afterView,cmd,primaryRes,call);
        SeaRouteForecast? forecast=null;
        if(verifiedOk && cmd.ActionType=="move_army")
        {
            var returned=await MarchHazardAsync(ctx,afterView,cmd,call.ArgumentsJson,ct);
            stateFeedback=WithMarchDetails(stateFeedback,movement,returned.Notice);
            if(!ctx.InputClosed && !ctx.LastRefreshFailed)
                stateFeedback=WithMovePair(stateFeedback,cmd,primaryRes,view,afterView);
            forecast=returned.Forecast;
        }

        primaryRes.OutcomeKind=outcomeKind;
        primaryRes.VerificationMessage=stateFeedback;
        string avStage = cmd.ActionType == "configure_surrender_terms" && args.TryGetValue("op", out string? avOp) && avOp == "cancel"
            ? "post_cancel"
            : (outcomeKind == OrderOutcomeKind.Applied ? "post_settle" : "post_verify");
        ctx.Recorder?.RecordActionView(ctx.Turn, ctx.EmpireIndex, lower, cmd.ActionType, avStage, afterView, cmd.ActionId);
        if (outcomeKind==OrderOutcomeKind.PendingOrUnverified)
        {
            ctx.MarkCardinalitySuccess(spec,targetScopeKey,cmd.ActionType);
            ctx.NeedsFreshViewBeforeNextMutation = true;
            return new ToolProcessOutcome(false,AppendUnique($"WARNING [PendingOrUnverified] {stateFeedback}",b1Suffix),
                audited,afterView,"PendingOrUnverified",targetScopeKey);
        }
        verifiedOk=outcomeKind==OrderOutcomeKind.Applied;
        if (verifiedOk)
        {
            if (cmd.ActionType.Equals("diplomatic_action", StringComparison.OrdinalIgnoreCase) &&
                int.TryParse(cmd.Parameters.GetValueOrDefault("otherEmpireIndex"), out int propTargetIdx) &&
                cmd.Parameters.TryGetValue("action", out string? propActName) &&
                propActName.StartsWith("Propose", StringComparison.OrdinalIgnoreCase))
            {
                ctx.DemandProjector?.RecordOutgoingProposal(ctx.EmpireIndex, propTargetIdx, propActName, ctx.Turn, view);
            }
            ctx.MarkCardinalitySuccess(spec, targetScopeKey, cmd.ActionType);
            if (cmd.ActionType=="unclaim_wonder" && !ctx.LastRefreshFailed)
                RecheckWonderClaim(ctx.SucceededOnceGlobal,ctx.EmpireIndex,cmd,primaryRes,view,afterView);
            if (ReferenceEquals(afterView, view) || afterView.Meta.SandboxFrame <= view.Meta.SandboxFrame || ctx.LastRefreshFailed)
                ctx.NeedsFreshViewBeforeNextMutation = true;
            return new ToolProcessOutcome(true, AppendUnique($"SUCCESS: {stateFeedback}", b1Suffix), audited, afterView, TargetKey: targetScopeKey){March=movement,SeaForecast=forecast};
        }

        if (ReferenceEquals(afterView, view) || afterView.Meta.SandboxFrame <= view.Meta.SandboxFrame || ctx.LastRefreshFailed)
            ctx.NeedsFreshViewBeforeNextMutation = true;
        return new ToolProcessOutcome(false,AppendUnique($"ERROR [VerificationFailed] {stateFeedback}",b1Suffix),audited,afterView,"VerificationFailed",targetScopeKey);
    }


    public static bool IsForbiddenCheatDiplomaticAction(string? rawAction)
    {
        if (string.IsNullOrWhiteSpace(rawAction)) return false;
        string act = rawAction.Trim();
        return act.Equals("FirstMeet", StringComparison.OrdinalIgnoreCase) ||
               act.Equals("ForceWhitePeace", StringComparison.OrdinalIgnoreCase) ||
               act.Equals("DeclareForcedWar", StringComparison.OrdinalIgnoreCase) ||
               act.StartsWith("ForceSign", StringComparison.OrdinalIgnoreCase) ||
               act.StartsWith("AllowToForce", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Batch 2 (P0-B): unified failure echo. Keeps the Batch 1 action-specific hints, then appends the
    /// engine's own failure flags (viewer-empire <c>BlockedEmpireActions</c> + Batch 2 DTO legality fields).
    /// The 3-argument overload is kept for the existing patrol tests.
    /// </summary>
    internal static string EnhanceBridgeError(GameActionCommandDto cmd, string rawMsg, EmpireCompleteHumanView view) =>
        EnhanceBridgeError(cmd, rawMsg, view, null);

    internal static string EnhanceBridgeError(
        GameActionCommandDto cmd,
        string rawMsg,
        EmpireCompleteHumanView view,
        ToolSessionContext? ctx,
        GameActionResultDto? bridgeResult = null)
    {
        string core = EnhanceBridgeErrorCore(cmd, rawMsg, view, ctx);
        return AppendEngineDiagnostics(cmd, core, view, ctx, bridgeResult);
    }

    private static string EnhanceBridgeErrorCore(
        GameActionCommandDto cmd,
        string rawMsg,
        EmpireCompleteHumanView view,
        ToolSessionContext? ctx)
    {
        if (cmd.ActionType.Equals("move_army", StringComparison.OrdinalIgnoreCase) &&
            rawMsg.Contains("Pathfinding failed", StringComparison.OrdinalIgnoreCase))
        {
            ulong.TryParse(cmd.Parameters.GetValueOrDefault("armyGuid"), out ulong aGuid);
            int.TryParse(cmd.Parameters.GetValueOrDefault("tileIndex"), out int destTile);
            int worldW = Math.Max(1, view.Meta.WorldWidth);
            var army = view.Military.OwnArmies.FirstOrDefault(a => a.ArmyGuid == aGuid);

            string terrainDiag = string.Empty;
            if (army != null && destTile >= 0 && view.Map.ExploredHexTiles != null && view.Map.ExploredHexTiles.Count > 0)
            {
                var curHex = view.Map.ExploredHexTiles.FirstOrDefault(h => h.TileIndex == army.TileIndex);
                var dstHex = view.Map.ExploredHexTiles.FirstOrDefault(h => h.TileIndex == destTile);
                var dstTerr = dstHex != null ? view.Map.ExploredTerritories.FirstOrDefault(t => t.TerritoryIndex == dstHex.TerritoryIndex) : null;
                int approxDist = dstHex != null
                    ? LiveMapDatabase.EstimateWrappedHexDistance(army.Column, army.Row, dstHex.Column, dstHex.Row, worldW, view.Meta.WorldWrap)
                    : 999;
                double? maxLocalStep = army.MovementSpeed is float speed && float.IsFinite(speed) && speed>=0
                    ? Math.Max(2,Math.Ceiling(speed)+1) : null;
                var activeBattleInTerr = dstHex != null
                    ? LiveMapDatabase.FindActiveBattleInTerritories(view, new HashSet<int> { dstHex.TerritoryIndex }, LiveMapDatabase.BuildHexLookup(view))
                    : null;
                if (dstHex != null && activeBattleInTerr != null)
                {
                    terrainDiag = $" [Active Battle/Siege Arena Note: Destination `({dstHex.Column},{dstHex.Row})` lies in/near Active Battle or Siege `battleId={activeBattleInTerr.BattleGuid}` (`State={activeBattleInTerr.BattleState}`) — HUMANKIND locks battlefield arena tiles against normal `move_army` traversal until the battle/siege finishes (step onto a non-arena hex outside the siege zone or resolve `battle_command`/`siege_command`).] ";
                }
                else if (dstHex != null && dstTerr != null && dstTerr.OwnerEmpireIndex >= 0 && dstTerr.OwnerEmpireIndex != view.Meta.EmpireIndex)
                {
                    var (sanitizedMsg, foreignNote) = LiveMapDatabase.DiagnoseForeignBlockedDestination(
                        view, army, dstHex, dstTerr, dstHex.Column, dstHex.Row, rawMsg, forMoveOrder: true);
                    rawMsg = sanitizedMsg;
                    terrainDiag = foreignNote;
                }
                else if (curHex!=null && dstHex!=null &&
                    ((curHex.Neighbors?.Any(n=>n.TileIndex==dstHex.TileIndex && n.HasRidge==true)??false) ||
                     (dstHex.Neighbors?.Any(n=>n.TileIndex==curHex.TileIndex && n.HasRidge==true)??false)))
                {
                    terrainDiag=$" [The game marks a ridge between ({curHex.Column},{curHex.Row}) and ({dstHex.Column},{dstHex.Row}).]";
                }
                else if (dstHex != null && LiveMapDatabase.NormalizeHasRiver(dstHex) && approxDist <= maxLocalStep)
                {
                    float? mpLeft = HumankindArena.CliHost.EnginePanelInspector.RemainingMovement(army) * army.MovementSpeed;
                    terrainDiag = $" [Terrain Note: Destination `({dstHex.Column},{dstHex.Row})` is a `River` hex and Army `{aGuid}` only has `{mpLeft:0.0}/{army.MovementSpeed:0.0}` MP left — entering a River hex without roads requires higher entry MP and consumes remaining MP for the turn.]";
                }
                else if (dstHex != null && LiveMapDatabase.IsDeepWaterHex(dstHex) &&
                         (army.CanLostAtSea || (army.AvailableUnitTags?.Any(t => t.Contains("CoastalVessel", StringComparison.OrdinalIgnoreCase)) ?? false)))
                {
                    terrainDiag = $" [Coastal Hull / DeepWater Note: Destination `({dstHex.Column},{dstHex.Row})` (Terr#{dstHex.TerritoryIndex}) is `DeepWater` Ocean and Army `{aGuid}` reports `CoastalVessel` / `CanLostAtSea=True` — route via `CoastalWater`/`ShallowWater` hexes, or inspect naval hull upgrades in `view_panel(tab=\"research\")`.]";
                }
                else if (!army.CanMoveOnWater && dstHex != null && dstHex.TerritoryIndex != army.TerritoryIndex)
                {
                    terrainDiag = $" [Embarkation Note: Army `{aGuid}` has `CanMoveOnWater=False` — if `({dstHex.Column},{dstHex.Row})` lies across water on another landmass, check land-army embarkation unlocks in `view_panel(tab=\"research\")`.]";
                }
            }
            string destCoordTag = destTile >= 0 && worldW > 0
                ? $", Dest=`({destTile % worldW},{destTile / worldW})`"
                : string.Empty;
            return $"{rawMsg} (Army `{aGuid}` is at `({army?.Column},{army?.Row})` Terr#{army?.TerritoryIndex}{destCoordTag}).{terrainDiag} Call `map_hex(armyId=\"{aGuid}\", radius=2)` to pick an unobstructed neighbor hex, or enable `auto_explore`.";
        }
        if ((cmd.ActionType is "attack_target" or "create_battle" or "goto_and_create_battle") &&
            rawMsg.Contains("(closed borders block entry)", StringComparison.OrdinalIgnoreCase))
        {
            bool atWarWithTarget = false;
            if (int.TryParse(cmd.Parameters.GetValueOrDefault("targetTileIndex"), out int atkDestTile) && atkDestTile >= 0)
            {
                var atkHex = view.Map.ExploredHexTiles?.FirstOrDefault(h => h.TileIndex == atkDestTile);
                var atkTerr = atkHex != null ? view.Map.ExploredTerritories.FirstOrDefault(t => t.TerritoryIndex == atkHex.TerritoryIndex) : null;
                if (atkTerr != null && atkTerr.OwnerEmpireIndex >= 0 && atkTerr.OwnerEmpireIndex != view.Meta.EmpireIndex)
                {
                    var rel = view.Diplomacy?.MajorRelations?.FirstOrDefault(r => r.OtherEmpireIndex == atkTerr.OwnerEmpireIndex);
                    atWarWithTarget = rel != null && (rel.IsAtWar==true || string.Equals(rel.DiplomaticState, "War", StringComparison.OrdinalIgnoreCase));
                }
            }
            if (!atWarWithTarget && ulong.TryParse(cmd.Parameters.GetValueOrDefault("targetGuid"), out ulong atkTgtGuid))
            {
                int tgtOwner = -1;
                var foe = view.Military.VisibleForeignArmies.FirstOrDefault(a => a.ArmyGuid == atkTgtGuid);
                if (foe != null)
                    tgtOwner = foe.OwnerEmpireIndex;
                else
                {
                    var fTerr = view.Map.ExploredTerritories.FirstOrDefault(t =>
                        t.OwnerEmpireIndex >= 0 && t.OwnerEmpireIndex != view.Meta.EmpireIndex && t.SettlementGuid == atkTgtGuid);
                    if (fTerr?.OwnerEmpireIndex is int owner) tgtOwner = owner;
                }
                if (tgtOwner >= 0)
                {
                    var rel = view.Diplomacy?.MajorRelations?.FirstOrDefault(r => r.OtherEmpireIndex == tgtOwner);
                    atWarWithTarget = rel != null && (rel.IsAtWar==true || string.Equals(rel.DiplomaticState, "War", StringComparison.OrdinalIgnoreCase));
                }
            }
            if (atWarWithTarget)
            {
                rawMsg = rawMsg.Replace(
                    "(closed borders block entry)",
                    "(at War — borders are NOT closed; enemy City/urban district hexes block pathing — move onto an adjacent open hex and attack the adjacent enemy city/district directly via `targetId` or adjacent city district `(x,y)`)",
                    StringComparison.OrdinalIgnoreCase);
            }
        }
        if (cmd.ActionType.Equals("use_affinity_ability", StringComparison.OrdinalIgnoreCase))
        {
            string? abilityRaw = cmd.Parameters.GetValueOrDefault("ability");
            if (string.IsNullOrWhiteSpace(abilityRaw))
                return $"{rawMsg} [AffinityState: unknown]";
            string ability = abilityRaw.Trim();
            if (LiveSocietyReadout.Current(view))
            {
                var target = AffinityChoices.Selected(view,ability,cmd.Parameters);
                return target == null ? rawMsg : $"{rawMsg} [AffinityState: {AffinityChoicePanel.Describe(view,target)}]";
            }
            bool alreadyHasAffState = rawMsg.Contains("EngineDiagnostics:", StringComparison.OrdinalIgnoreCase) ||
                                      rawMsg.Contains("[AffinityState:", StringComparison.OrdinalIgnoreCase);
            string affTag = alreadyHasAffState ? string.Empty : FormatAffinityStateEcho(cmd, view, ctx);
            string Duration(string key) =>
                view.EraAndCulture.AffinityStatus?.TryGetValue(key, out var raw) == true &&
                int.TryParse(raw, out int turns) && turns >= 0 ? $"{turns}t" : "unknown";
            string liveCdStr = Duration("CooldownDuration");
            string hint = ability.Equals("agrarian_steal_pop", StringComparison.OrdinalIgnoreCase)
                ? " Exact HUMANKIND `AffinityActionHelper.GetStealPopulationFailureFlags` check order for `agrarian_steal_pop`: own City (`SettlementIsNotYours` / `NoCitySelected`) -> cooldown (`ActionNotReady`) -> Influence affordability (`NotEnoughWonderCulturalStock` = Amplitude's internal enum name for **insufficient Influence**, NOT a Cultural Wonder requirement) -> adjacent foreign/Minor territory with >1 stealable pop (`NoPopulationToSteal`) (failed attempts do NOT lock retrying on another city)."
                : (ability.Equals("builder_industry_mode", StringComparison.OrdinalIgnoreCase) || ability.Equals("scientist_science_mode", StringComparison.OrdinalIgnoreCase))
                    ? $" In HUMANKIND (`DepartmentOfTheInterior.GetCityModeFailureFlags`), Land Raiser / Collective Minds applies ONLY to completed **Cities** (not Outpost Camps), has **at most 1 City active empire-wide**, a `MinActiveLockDuration` (duration={Duration("MinActiveLockDuration")}, remaining={Duration("MinActiveLockTurns")}) before toggling off, automatic expiry after `ActiveDurationMaximum` (duration={Duration("ActiveDurationMax")}, remaining={Duration("ActiveTurnsRemaining")}), and a **{liveCdStr} post-deactivation empire-wide cooldown** starting AFTER ending/toggling off during which every City returns `Invalid`/`ActionNotReady` (inspect `PostDeactivationCooldown` / `CooldownRemaining` / `CityEligibility` in `[L2.3]`). Re-invoking the same mode on its ACTIVE city toggles it OFF (mode state is echoed above)."
                    : " Inspect `[L2.3]` Culture Affinity status/cooldown and target requirements (failed attempts do NOT lock retrying on another valid target).";
            return $"{rawMsg}{affTag}{hint}";
        }
        if (cmd.ActionType.Equals("found_outpost", StringComparison.OrdinalIgnoreCase))
        {
            return FormatFoundOutpostFailureDiagnostics(cmd, rawMsg, view);
        }
        if (cmd.ActionType.Equals("cancel_army_movement", StringComparison.OrdinalIgnoreCase))
        {
            ulong.TryParse(cmd.Parameters.GetValueOrDefault("armyGuid"), out ulong aGuid);
            var army = view.Military.OwnArmies.FirstOrDefault(a => a.ArmyGuid == aGuid);
            if (army != null)
            {
                int wW = Math.Max(1, view.Meta.WorldWidth);
                string goToStr = army.GoToDestinationTileIndex >= 0
                    ? $"({army.GoToDestinationTileIndex % wW},{army.GoToDestinationTileIndex / wW})"
                    : "None";
                return $"{rawMsg} [Live Army `{aGuid}`: Pos=`({army.Column},{army.Row})`, Terr#{army.TerritoryIndex}, ActiveMultiTurnGoTo=`{goToStr}` — `OrderCancelArmyMovement` returns `Invalid` when the army has no active `MultiTurnGoTo` movement remaining.]";
            }
        }
        if (cmd.ActionType.Equals("buy_neighbour_territory", StringComparison.OrdinalIgnoreCase) &&
            !rawMsg.Contains("EngineDiagnostics:", StringComparison.OrdinalIgnoreCase))
        {
            int.TryParse(cmd.Parameters.GetValueOrDefault("territoryIndex"), out int tIdx);
            var terr = view.Map.ExploredTerritories.FirstOrDefault(t => t.TerritoryIndex == tIdx);
            string terrNote = terr != null
                ? $" Terr#{tIdx} `{MapIdentity.Name(terr.Name)}` (Owner={MapIdentity.Owner(terr, compact:true)}, Status=`{MapIdentity.Status(terr)}`, OwnedByCity=`{terr.IsOwnedByCity?.ToString() ?? "Unknown"}`)."
                : string.Empty;
            string actionLockedNote = rawMsg.Contains("ActionLocked", StringComparison.OrdinalIgnoreCase)
                ? " (`ActionLocked` means the `BuyNeighbourSettlementWithMoney` empire action is not unlocked for your empire — NOT a Money/Influence price shortfall.)"
                : string.Empty;
            return $"{rawMsg}{terrNote}{actionLockedNote} Treasury=`{view.Economy.MoneyStock:F1}` Money. Note: `buy_territory` only applies to eligible adjacent foreign non-main territories listed under `Adjacent Foreign Territories Eligible to Buy` in `view_panel(tab=\"cities\")` (cannot buy unclaimed land [use `found_outpost`] or a foreign City's main territory [`TerritoryHoldMainDistrict`]).";
        }
        return rawMsg;
    }

    /// <summary>
    /// Patrol #95 (FB#2 / FB#3): Pure poll-continuation predicate for multi-hex asynchronous <c>OrderGoTo</c>
    /// settling. Exits immediately once the army arrives at <paramref name="destTile"/>, exhausts MP, or
    /// enters combat (<c>IsLocked</c>). Give a route to the selected destination five unchanged readings
    /// to settle. A missing or different destination on a valid order waits for two. The engine path counter
    /// cannot be compared to the calendar turn. Keep currentTurn for callers of the existing signature.
    /// </summary>
    internal static bool ShouldContinueMoveArmySettlePoll(
        ArmyCompleteState? army,
        int destTile,
        int currentTurn,
        int? prevTile,
        float? prevMp,
        int settleAttempt,
        ref int consecutiveUnchanged,
        bool orderGoToValid = false)
    {
        if (army == null || army.IsLocked==true)
            return false;

        float? aMp = HumankindArena.CliHost.EnginePanelInspector.RemainingMovement(army);
        bool arrived = destTile >= 0 && army.TileIndex == destTile;
        bool hasActiveGoTo = army.GoToDestinationTileIndex >= 0;
        // A nonzero fixed-point sliver can still carry the last step of a march.
        bool exhaustedMp = aMp <= 0f;
        if (arrived || (exhaustedMp && !(orderGoToValid && !hasActiveGoTo && consecutiveUnchanged < 2)))
            return false;

        if (settleAttempt > 0)
        {
            bool changedSincePrev = army.TileIndex != prevTile || aMp != prevMp;
            if (changedSincePrev) consecutiveUnchanged = 0;
            else consecutiveUnchanged++;

            bool matchingPath = (hasActiveGoTo && (destTile < 0 || army.GoToDestinationTileIndex == destTile) &&
                                 army.OwnCondition?.HasGoToAction != false) ||
                                (orderGoToValid && !hasActiveGoTo && army.OwnCondition?.HasGoToAction == true);
            int requiredStablePolls = matchingPath ? 5 : (hasActiveGoTo || orderGoToValid ? 2 : 1);
            if (consecutiveUnchanged >= requiredStablePolls)
                return false;
        }
        return true;
    }

    internal static ulong ResolveAttachCampSettlementGuid(IReadOnlyDictionary<string, string>? parameters)
    {
        if (parameters == null) return 0UL;
        string? campParam = parameters.GetValueOrDefault("campSettlementGuid");
        if (string.IsNullOrWhiteSpace(campParam))
            campParam = parameters.GetValueOrDefault("outpostSettlementGuid");
        return ulong.TryParse(campParam, out ulong guid) ? guid : 0UL;
    }

    internal static string FormatOutpostCampNotBattleTargetHint(
        EmpireCompleteHumanView view,
        ulong attackerGuid,
        int targetTileIndex,
        ulong targetGuid = 0UL)
    {
        if (view?.Map == null) return string.Empty;
        HexTileCompleteState? hex = targetTileIndex >= 0
            ? view.Map.ExploredHexTiles?.FirstOrDefault(h => h.TileIndex == targetTileIndex)
            : null;
        TerritoryCompleteState? terr = hex != null
            ? view.Map.ExploredTerritories?.FirstOrDefault(t => t.TerritoryIndex == hex.TerritoryIndex)
            : (targetGuid > 0UL ? view.Map.ExploredTerritories?.FirstOrDefault(t => t.SettlementGuid == targetGuid) : null);
        bool isCamp = (hex?.DistrictName?.Contains("CampCenter", StringComparison.OrdinalIgnoreCase) == true) ||
                      (terr != null &&
                       (string.Equals(terr.SettlementStatus, "Camp", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(terr.SettlementStatus, "BeingSettled", StringComparison.OrdinalIgnoreCase)));
        if (!isCamp) return string.Empty;
        string coordTag = hex != null ? $" `({hex.Column},{hex.Row})`" : string.Empty;
        string moveHint = hex != null
            ? $"`move_army(armyId=\"{attackerGuid}\", x={hex.Column}, y={hex.Row})`"
            : "`move_army` onto the camp hex";
        string ownerTag = terr != null ? $"Terr#{terr.TerritoryIndex} (Owner={MapIdentity.Owner(terr, compact:true)}, Status=`{MapIdentity.Status(terr)}`)" : "Outpost Camp";
        return $" [Outpost Camp Rule: {ownerTag}{coordTag} is an unwalled **Outpost Camp** (`SettlementStatus != City`), NOT a walled City — HUMANKIND's `CheckBattleCombinations` forbids `OrderCreateBattle`/`attack`/`battle_preview` against unoccupied Outpost Camps (Major or Independent Peoples). To destroy it, move ONTO the camp hex via {moveHint} first, then call `army_upkeep(op=\"ransack\", armyId=\"{attackerGuid}\")`!]";
    }

    internal static bool IsNextFrameOrder(string actionType, GameActionResultDto? primaryRes = null) =>
        IsMapPing(actionType) || actionType is "cancel_army_movement" or "cut_forest" or "use_settler_ability" or
            "merge_city" or "buy_neighbour_territory" or "liberate_settlement" or "change_capital" or "ransack_tile" ||
        actionType.StartsWith("ack_", StringComparison.Ordinal) ||
        (FieldOperationRules.Covered(actionType) && (actionType != "disband_air_units" || primaryRes?.ObservedDisband == null)) ||
        actionType == EntityRename.Action || ConsulateChoice.Covers(actionType) || actionType is "diplomatic_action" or
            "grievance_action" or "grievance_action_batch" or "configure_gift" or "found_outpost" or "goto_and_settle" or
            "goto_and_cut_forest" or "goto_and_use_settler_ability" or "evolve_outpost_to_city" or "attach_territory_to_city" or
            "detach_territory_from_city" or "rent_mercenary_army" or "give_camp_to_minor" or "minor_treaty" or
            "patronize_minor" or "set_patronage_levels" or "trade_resource" or "clear_bought_trade" or "configure_surrender_terms" or
            "battle_tactical" or "change_unit_spawn_position" or "adopt_culture" or "confirm_culture_change" or
            "cancel_culture_change" or "choose_narrative_event" or "resolve_osmosis_event" or "upgrade_units" or "heal_units" or
            "buyout_construction" or "buyout_available_construction" or "settlement_procession" or "settlement_inquisition" or
            "settlement_banish" or "settlement_sacrifice" or "remove_settlement_improvement" or "choose_religious_tenet" or
            "change_state_religion" or "claim_wonder" or "unclaim_wonder" or "use_affinity_ability" or "cancel_army_action" or
            "set_assignment_policy" or "activate_civic" or "cancel_civic" or "adjust_workplace_population" or
            "invest_resource_deposit" or "toggle_auto_explore" or "start_civic_vote" or "vote_congress" or
            "evolve_culture" or "transcend_culture";

    internal static bool IsFastFieldOrAckNextFrameOrder(string actionType) =>
        actionType is "cut_forest" or "ransack_tile" or "use_settler_ability" or
            "cancel_army_movement" or "cancel_army_action" ||
        actionType.StartsWith("ack_", StringComparison.Ordinal) ||
        (FieldOperationRules.Covered(actionType) &&
         actionType is not ("air_strike" or "missile_strike" or "artillery_strike" or "nuclear_strike" or "disband_air_units"));

    internal static bool ResolvingArtilleryMission(EmpireCompleteHumanView view, ulong armyGuid) =>
        FieldOperationRules.Army(view, armyGuid) is { } army && army.State == "Bombarding";

    internal static async Task<EmpireCompleteHumanView> PollFastNextFrameEvidenceAsync(
        int empireIndex, GameActionCommandDto cmd, GameActionResultDto ticket,
        EmpireCompleteHumanView before, EmpireCompleteHumanView initial,
        Func<EmpireCompleteHumanView, CancellationToken, Task<EmpireCompleteHumanView>> read,
        Func<bool> stopPolling, CancellationToken ct)
    {
        var current = initial;
        int lastFrame = before.Meta.SandboxFrame;
        int newerUnverifiedFrames = 0;
        if (current.Meta.SandboxFrame > lastFrame)
        {
            lastFrame = current.Meta.SandboxFrame;
            if (VerifySimulationStateDiffOutcome(empireIndex, cmd, ticket, before, current).Outcome == OrderOutcomeKind.PendingOrUnverified)
                newerUnverifiedFrames = 1;
        }
        int sameFramePolls = 0;
        var clock = Stopwatch.StartNew();
        while (!stopPolling() && clock.Elapsed < TimeSpan.FromSeconds(8))
        {
            if (VerifySimulationStateDiffOutcome(empireIndex, cmd, ticket, before, current).Outcome != OrderOutcomeKind.PendingOrUnverified ||
                ReadAgentTarget(empireIndex,cmd,ticket,before,current)==AgentTargetRead.LostContact) break;
            bool frameNotAdvanced = current.Meta.SandboxFrame <= before.Meta.SandboxFrame;
            if ((!frameNotAdvanced && newerUnverifiedFrames >= 2) || sameFramePolls >= 16)
                break;
            ct.ThrowIfCancellationRequested();
            var newer = await read(current, ct);
            if (!PlayerViewBoundary.SameFrameScope(before, newer) || newer.Meta.BridgeVersion != before.Meta.BridgeVersion ||
                newer.Meta.SandboxFrame < current.Meta.SandboxFrame || newer.UnavailableSections.Count != 0)
                break;
            if (newer.Meta.SandboxFrame <= current.Meta.SandboxFrame) sameFramePolls++;
            else sameFramePolls = 0;
            current = newer;
            if (current.Meta.SandboxFrame > lastFrame)
            {
                lastFrame = current.Meta.SandboxFrame;
                if (VerifySimulationStateDiffOutcome(empireIndex, cmd, ticket, before, current).Outcome == OrderOutcomeKind.PendingOrUnverified)
                    newerUnverifiedFrames++;
            }
        }
        return current;
    }

    internal static async Task<EmpireCompleteHumanView> PollStrikeMissionAsync(
        int empireIndex, GameActionCommandDto cmd, GameActionResultDto ticket,
        EmpireCompleteHumanView before, EmpireCompleteHumanView initial,
        Func<EmpireCompleteHumanView, bool> isResolving,
        Func<EmpireCompleteHumanView, CancellationToken, Task<EmpireCompleteHumanView>> read,
        Func<bool> stopPolling, CancellationToken ct)
    {
        var current = initial;
        int lastFrame = before.Meta.SandboxFrame;
        int unverifiedNewerFrames = 0;
        if (current.Meta.SandboxFrame > lastFrame)
        {
            lastFrame = current.Meta.SandboxFrame;
            if (!isResolving(current) &&
                VerifySimulationStateDiffOutcome(empireIndex, cmd, ticket, before, current).Outcome == OrderOutcomeKind.PendingOrUnverified)
                unverifiedNewerFrames = 1;
        }
        int sameFramePolls = 0;
        var clock = Stopwatch.StartNew();
        while (!stopPolling() && clock.Elapsed < TimeSpan.FromSeconds(12))
        {
            bool resolving = isResolving(current);
            var outcome = VerifySimulationStateDiffOutcome(empireIndex, cmd, ticket, before, current).Outcome;
            bool stillSameFrame = current.Meta.SandboxFrame <= before.Meta.SandboxFrame;
            bool needEvidence = outcome == OrderOutcomeKind.PendingOrUnverified &&
                ((stillSameFrame && sameFramePolls < 16) || (!stillSameFrame && unverifiedNewerFrames < 2 && sameFramePolls < 16));
            if (!resolving && !needEvidence) break;
            if (resolving && sameFramePolls >= 48) break;
            ct.ThrowIfCancellationRequested();
            var newer = await read(current, ct);
            if (!PlayerViewBoundary.SameFrameScope(before, newer) || newer.Meta.BridgeVersion != before.Meta.BridgeVersion ||
                newer.Meta.SandboxFrame < current.Meta.SandboxFrame)
                throw new InvalidDataException("Selection changed during the mission refresh. No further order sent.");
            if (newer.UnavailableSections.Count != 0 || !newer.Map.HexTilesIncluded) break;
            if (newer.Meta.SandboxFrame <= current.Meta.SandboxFrame) sameFramePolls++;
            else sameFramePolls = 0;
            current = newer;
            if (current.Meta.SandboxFrame > lastFrame)
            {
                lastFrame = current.Meta.SandboxFrame;
                if (!isResolving(current) &&
                    VerifySimulationStateDiffOutcome(empireIndex, cmd, ticket, before, current).Outcome == OrderOutcomeKind.PendingOrUnverified)
                    unverifiedNewerFrames++;
                else
                    unverifiedNewerFrames = 0;
            }
        }
        return current;
    }
}
