using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator.Tools;

/// <summary>
/// Live-state refresh on definitive order rejections. Specialized branches emit live battle/siege/affinity/
/// diplomacy/queue/transfer diagnostics; all remaining definitively-failed simulation orders also attempt one
/// fresh live-view refresh (falling back to flagging <see cref="ToolSessionContext.NeedsFreshViewBeforeNextMutation"/>
/// if unavailable) so simultaneous-turn state changes never leave the session cached view stale.
/// </summary>
public sealed partial class SimulationOrderToolHandler
{
    internal sealed record LiveFailureRefresh(
        EmpireCompleteHumanView View,
        string? EarlyError,
        string? ErrorCode,
        string? EchoSuffix);

    private static bool IsBattleCommandOrder(string actionType) =>
        actionType is "set_battle_ai_control" or "set_battle_auto_deploy" or "confirm_battle" or "instant_resolve_battle"
            or "acknowledge_battle_result" or "retreat_battle" or "battle_surrender" or "manage_siege";

    /// <summary>
    /// Refreshes the live view for a definitively-failed action and returns either a replacement early error
    /// (the fresh state proves the action impossible/closed) or an echo suffix describing the live state.
    /// Returns null for actions that do not refresh (Batch 1 semantics preserved).
    /// </summary>
    internal static async Task<LiveFailureRefresh?> TryRefreshFailureStateAsync(
        ToolSessionContext ctx,
        GameActionCommandDto cmd,
        EmpireCompleteHumanView view,
        CancellationToken ct,
        string? primaryOrderResponse = null,
        string? primaryMessage = null)
    {
        try
        {
            return await TryRefreshFailureStateCoreAsync(ctx, cmd, view, ct, primaryOrderResponse, primaryMessage);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch
        {
            // v0.6.8 (V67-M7): a transient HTTP/bridge hiccup during post-failure diagnostics refresh must never
            // crash the turn tool loop; fall back cleanly to the existing error formatting on the prior view.
            ctx.NeedsFreshViewBeforeNextMutation = true;
            return null;
        }
    }

    private static async Task<LiveFailureRefresh?> TryRefreshFailureStateCoreAsync(
        ToolSessionContext ctx,
        GameActionCommandDto cmd,
        EmpireCompleteHumanView view,
        CancellationToken ct,
        string? primaryOrderResponse = null,
        string? primaryMessage = null)
    {
        if (ctx.Bridge == null)
        {
            ctx.NeedsFreshViewBeforeNextMutation = true;
            return null;
        }

        string act = cmd.ActionType ?? string.Empty;

        // Patrol #112 (FB#94/#95): Whenever ANY army order fails with NotOwned / destroyed-army error in
        // simultaneous-turn play, immediately refresh live state so view_panel(military), map_hex, and army_upkeep
        // never continue rendering a ghost destroyed own army from the turn-start snapshot!
        bool isNotOwnedFailure =
            string.Equals(primaryOrderResponse, "NotOwned", StringComparison.OrdinalIgnoreCase) ||
            (primaryMessage?.Contains("does not belong to your empire", StringComparison.OrdinalIgnoreCase) ?? false) ||
            (primaryMessage?.Contains("not found for empire", StringComparison.OrdinalIgnoreCase) ?? false) ||
            (primaryMessage?.Contains("not owned by Empire", StringComparison.OrdinalIgnoreCase) ?? false);
        if (isNotOwnedFailure && ctx.Bridge != null)
        {
            var fresh = await ctx.RefreshViewAfterMutationAsync(view, includeHexes: true, isSpatialMutation: true, ct, settleDelayMs: 60);
            string rawArmyId = cmd.Parameters.GetValueOrDefault("armyGuid")
                               ?? cmd.Parameters.GetValueOrDefault("attackerArmyGuid")
                               ?? cmd.Parameters.GetValueOrDefault("entityGuid")
                               ?? cmd.Parameters.GetValueOrDefault("sourceArmyGuid")
                               ?? string.Empty;
            if (ulong.TryParse(rawArmyId, out ulong lostGuid) && lostGuid > 0UL)
            {
                var beforeArmy = view.Military.OwnArmies.FirstOrDefault(a => a.ArmyGuid == lostGuid);
                bool nowGone = fresh.Military.OwnArmies.All(a => a.ArmyGuid != lostGuid);
                if (beforeArmy != null && nowGone)
                {
                    string liveStr = ViewerUnitFacts.TotalStrength(fresh.Military.OwnArmies);
                    string lostErr = $"ERROR [ArmyDestroyedSinceTurnStart]: Own Army `{lostGuid}` @ ({beforeArmy.Column},{beforeArmy.Row}) [Str=`{ViewerUnitFacts.Measure(beforeArmy.CombatStrengthExact,beforeArmy.CombatStrength)}`] no longer exists in the live Sandbox — it was **destroyed/removed mid-turn** during simultaneous play! Live `OwnArmies={fresh.Military.OwnArmies.Count}` (`TotalStrength={liveStr}`, `UnitUpkeep={TreasuryReading.Stock(TreasuryReading.Upkeep(fresh.Economy))}/t`). All HUD panels and map tools have been refreshed to live state.";
                    return new LiveFailureRefresh(fresh, lostErr, "ArmyDestroyedSinceTurnStart", null);
                }
            }
            return new LiveFailureRefresh(fresh, null, null, $" [LiveRosterRefreshed: OwnArmies={fresh.Military.OwnArmies.Count}]");
        }

        if (IsBattleCommandOrder(act))
        {
            var fresh = await ctx.RefreshViewAfterMutationAsync(view, includeHexes: false, isSpatialMutation: false, ct, settleDelayMs: 60);
            if (act.Equals("manage_siege", StringComparison.OrdinalIgnoreCase))
            {
                ulong.TryParse(cmd.Parameters.GetValueOrDefault("battleGuid"), out ulong siegeBattleGuid);
                var siege = fresh.Military.ActiveSieges?.FirstOrDefault(s =>
                    (siegeBattleGuid != 0 && s.BattleGuid == siegeBattleGuid) || (siegeBattleGuid != 0 && s.SiegeGuid == siegeBattleGuid));
                if (siege == null)
                {
                    bool stillBattle = fresh.Military.ActiveBattles.Any(b => b.BattleGuid == siegeBattleGuid);
                    if (!stillBattle)
                    {
                        string closed = $"ERROR [BattleClosed]: Siege `battleId={siegeBattleGuid}` is absent from your current view. Check the military panel for any remaining decisions.";
                        return new LiveFailureRefresh(fresh, closed, "BattleClosed", null);
                    }
                }
                else
                {
                    string siegeEcho = $" [LiveSiege `battleId={siegeBattleGuid}`] {EnginePanelInspector.FormatCurrentSiegeOptions(siege, fresh)}";
                    string? siegePreflight = ValidateAgainstLiveState(cmd, fresh);
                    if (!string.IsNullOrEmpty(siegePreflight))
                        return new LiveFailureRefresh(fresh, siegePreflight, "LiveSiegeStateChanged", null);
                    return new LiveFailureRefresh(fresh, null, null, siegeEcho);
                }
            }
            else
            {
                ulong.TryParse(cmd.Parameters.GetValueOrDefault("battleGuid"), out ulong battleGuid);
                var liveBattle = fresh.Military.ActiveBattles.FirstOrDefault(b => b.BattleGuid == battleGuid);
                if (liveBattle == null)
                {
                    var liveSiege = fresh.Military.ActiveSieges?.FirstOrDefault(s => s.BattleGuid == battleGuid);
                    bool knownSiege = liveSiege != null;
                    string closed;
                    if (liveSiege != null)
                    {
                        closed = $"ERROR [SiegeUsesSiegeCommand] `battleId={battleGuid}`. {EnginePanelInspector.FormatCurrentSiegeOptions(liveSiege, fresh)}";
                    }
                    else
                    {
                        closed = FormatBattleClosedMessage(view, fresh, battleGuid);
                    }
                    return new LiveFailureRefresh(fresh, closed, knownSiege ? "SiegeUsesSiegeCommand" : "BattleClosed", null);
                }

                string? freshPreflight = ValidateAgainstLiveState(cmd, fresh);
                if (!string.IsNullOrEmpty(freshPreflight))
                    return new LiveFailureRefresh(fresh, freshPreflight, "LiveBattleStateChanged", null);

                var decision = EnginePanelInspector.EvaluateLiveBattleDecision(liveBattle, ctx.EmpireIndex, siegeCommandAvailable: true);
                string echo = " [LiveBattle: " + BattleActionPolicy.FormatEcho(decision, liveBattle);
                if (decision.RecommendedAction.Length > 0)
                    echo += $", NextStep=battle_command(battleId={battleGuid}, action=\"{decision.RecommendedAction}\")";
                echo += "]";
                if (act.Equals("confirm_battle", StringComparison.OrdinalIgnoreCase) &&
                    string.Equals(liveBattle.BattleState, BattleActionPolicy.StateConfirmation, StringComparison.OrdinalIgnoreCase))
                {
                    echo += " (Confirmation is a one-time player choice. If your side has confirmed, wait for the next phase.)";
                }
                return new LiveFailureRefresh(fresh, null, null, echo);
            }
            return new LiveFailureRefresh(fresh, null, null, null);
        }

        if (act.Equals("use_affinity_ability", StringComparison.OrdinalIgnoreCase) ||
            act.Equals("invest_resource_deposit", StringComparison.OrdinalIgnoreCase))
        {
            var fresh = await ctx.RefreshViewAfterMutationAsync(view, includeHexes: false, isSpatialMutation: false, ct, settleDelayMs: 60);
            string? freshPreflight = ValidateAgainstLiveState(cmd, fresh);
            if (!string.IsNullOrEmpty(freshPreflight))
                return new LiveFailureRefresh(fresh, freshPreflight, "LiveAffinityStateChanged", null);
            string affinityEcho = FormatAffinityStateEcho(cmd, fresh, ctx);
            if (affinityEcho.Length > 0)
                affinityEcho += " NextStep=read the active City/mode above and either toggle it OFF first (same ability on that cityId), wait for the cooldown, or pick the ability's required target parameter.";
            return new LiveFailureRefresh(fresh, null, null, affinityEcho);
        }

        if (act.Equals("diplomatic_action", StringComparison.OrdinalIgnoreCase) ||
            act.Equals("configure_gift", StringComparison.OrdinalIgnoreCase))
        {
            var fresh = await ctx.RefreshViewAfterMutationAsync(view, includeHexes: false, isSpatialMutation: false, ct, settleDelayMs: 60);
            string? freshPreflight = ValidateAgainstLiveState(cmd, fresh);
            string midTurnDeltaNote = FormatSimultaneousDiplomaticChangeNote(cmd, view, fresh);
            if (!string.IsNullOrEmpty(freshPreflight))
            {
                string combined = string.IsNullOrEmpty(midTurnDeltaNote)
                    ? freshPreflight
                    : $"{freshPreflight}{midTurnDeltaNote}";
                return new LiveFailureRefresh(fresh, combined, "LiveDiplomaticStateChanged", null);
            }
            string diploEcho = FormatDiplomaticActionFailureEcho(cmd, fresh);
            if (!string.IsNullOrEmpty(midTurnDeltaNote))
                diploEcho = string.IsNullOrEmpty(diploEcho) ? midTurnDeltaNote : $"{diploEcho}{midTurnDeltaNote}";
            return new LiveFailureRefresh(fresh, null, null, diploEcho);
        }

        if (act.Equals("split_army", StringComparison.OrdinalIgnoreCase) ||
            act.Equals("cancel_army_movement", StringComparison.OrdinalIgnoreCase))
        {
            // Patrol #95 (FB#2): an in-flight OrderGoTo can finish walking onto its destination between the
            // cached turn/post-move view and OrderSplitArmy/OrderCancelArmyMovement; refresh live state so
            // preflight & diagnostics inspect the REAL live army position, MP, and active GoTo path!
            var fresh = await ctx.RefreshViewAfterMutationAsync(view, includeHexes: true, isSpatialMutation: false, ct, settleDelayMs: 80);
            string? freshPreflight = ValidateAgainstLiveState(cmd, fresh);
            if (!string.IsNullOrEmpty(freshPreflight))
                return new LiveFailureRefresh(fresh, freshPreflight, "LiveArmyStateChanged", null);
            string armyEcho = FormatArmyTransferFailureEcho(act, cmd.Parameters, fresh);
            return new LiveFailureRefresh(fresh, null, null, armyEcho);
        }

        // v0.6.5 (P0-5): queue/buyout/participation & transfer failures are frequently caused by a MID-TURN queue/index
        // or army-state change in simultaneous play; refresh once and echo the live queue/army state (no extra calls
        // for other action types, Batch 1 semantics preserved).
        if (IsQueueFailureRefreshAction(act))
        {
            // v0.6.8 (V67-M7): failed buyout_construction / participate_shared_project need neither a full explored-hex
            // dump nor a spatial map write (and no failed queue order should flag SpatialStateMutatedThisTurn).
            bool needsHexes = act.Equals("enqueue_construction", StringComparison.OrdinalIgnoreCase) ||
                              act.Equals("buyout_available_construction", StringComparison.OrdinalIgnoreCase);
            var fresh = await ctx.RefreshViewAfterMutationAsync(view, includeHexes: needsHexes, isSpatialMutation: false, ct, settleDelayMs: 80);
            string? freshPreflight = ValidateAgainstLiveState(cmd, fresh);
            if (!string.IsNullOrEmpty(freshPreflight))
                return new LiveFailureRefresh(fresh, freshPreflight, "LiveQueueStateChanged", null);
            // The live queue echo itself is appended by AppendEngineDiagnostics (fresh errView) so it appears exactly once.
            return new LiveFailureRefresh(fresh, null, null, null);
        }

        if (IsTransferFailureRefreshAction(act))
        {
            var fresh = await ctx.RefreshViewAfterMutationAsync(view, includeHexes: false, isSpatialMutation: false, ct, settleDelayMs: 60);
            string? freshPreflight = ValidateAgainstLiveState(cmd, fresh);
            if (!string.IsNullOrEmpty(freshPreflight))
                return new LiveFailureRefresh(fresh, freshPreflight, "LiveArmyStateChanged", null);
            string armyEcho = FormatArmyTransferFailureEcho(act, cmd.Parameters, fresh);
            return new LiveFailureRefresh(fresh, null, null, armyEcho);
        }

        var fallbackFresh = await ctx.RefreshViewAfterMutationAsync(view, includeHexes: false, isSpatialMutation: false, ct, settleDelayMs: 60);
        if (!ctx.LastRefreshFailed && !ReferenceEquals(fallbackFresh, view))
            return new LiveFailureRefresh(fallbackFresh, null, null, null);

        ctx.NeedsFreshViewBeforeNextMutation = true;
        return null;
    }

    /// <summary>
    /// Match 6 Patrol #24 (FB#24): Formats an actionable, human-parity <c>BattleClosed</c> message when a
    /// simultaneous-turn battle resolved/retreated concurrently before this empire's <c>battle_command</c> arrived.
    /// Summarizes ONLY own/viewer-safe post-battle army outcomes (survived/retreated position & HP vs destroyed,
    /// live roster totals, remaining active battles) — strictly zero FoW leaks.
    /// </summary>
    internal static string FormatBattleClosedMessage(
        EmpireCompleteHumanView beforeView,
        EmpireCompleteHumanView freshView,
        ulong battleGuid)
    {
        int? me = freshView.Meta?.EmpireIndex ?? beforeView.Meta?.EmpireIndex;
        var priorBattle = beforeView.Military?.ActiveBattles?.FirstOrDefault(b => b != null && b.BattleGuid == battleGuid);
        var beforeOwn = beforeView.Military?.OwnArmies ?? new List<ArmyCompleteState>();
        var freshOwn = freshView.Military?.OwnArmies ?? new List<ArmyCompleteState>();
        var freshOwnByGuid = freshOwn.ToDictionary(a => a.ArmyGuid, a => a);

        var involvedOwnGuids = new HashSet<ulong>();
        if (priorBattle != null && me is int selfIdx && selfIdx >= 0)
        {
            if (priorBattle.AttackerEmpireIndex == selfIdx && priorBattle.AttackerMainArmyGuid > 0UL)
                involvedOwnGuids.Add(priorBattle.AttackerMainArmyGuid);
            if (priorBattle.DefenderEmpireIndex == selfIdx && priorBattle.DefenderMainArmyGuid > 0UL)
                involvedOwnGuids.Add(priorBattle.DefenderMainArmyGuid);
        }
        // Also capture any previously locked own army from beforeView that changed/disappeared
        foreach (var ba in beforeOwn)
        {
            if (ba == null) continue;
            if (!freshOwnByGuid.ContainsKey(ba.ArmyGuid) ||
                (priorBattle != null && ba.ViewerBattleSlot >= 0 && ba.ViewerBattleSlot == priorBattle.ViewerBattleSlot))
            {
                involvedOwnGuids.Add(ba.ArmyGuid);
            }
        }

        var outcomeParts = new List<string>(4);
        foreach (ulong aGuid in involvedOwnGuids.OrderBy(g => g))
        {
            var beforeA = beforeOwn.FirstOrDefault(a => a.ArmyGuid == aGuid);
            if (freshOwnByGuid.TryGetValue(aGuid, out var afterA))
            {
                string posNote = beforeA != null && (beforeA.Column != afterA.Column || beforeA.Row != afterA.Row)
                    ? $"moved/retreated ({beforeA.Column},{beforeA.Row})->({afterA.Column},{afterA.Row})"
                    : $"@({afterA.Column},{afterA.Row})";
                string afterUnitsText = afterA.Units != null ? $"{afterA.Units.Count}" : "unknown";
                outcomeParts.Add($"Army `{aGuid}` SURVIVED {posNote} [Str=`{ViewerUnitFacts.Measure(afterA.CombatStrengthExact,afterA.CombatStrength)}`, HP=`{ViewerUnitFacts.Number(afterA.HealthRatio * 100f)}%`, Units=`{afterUnitsText}`, Locked=`{afterA.IsLocked}`]");
            }
            else if (beforeA != null)
            {
                string beforeUnitsText = beforeA.Units != null ? $"{beforeA.Units.Count}" : "unknown";
                outcomeParts.Add($"Army `{aGuid}` DESTROYED (was @({beforeA.Column},{beforeA.Row}), Str=`{ViewerUnitFacts.Measure(beforeA.CombatStrengthExact,beforeA.CombatStrength)}`, Units=`{beforeUnitsText}`)");
            }
            else
            {
                outcomeParts.Add($"Army `{aGuid}` DESTROYED/removed");
            }
        }

        string oppNote = string.Empty;
        if (priorBattle != null && me is int oppSelfIdx && oppSelfIdx >= 0)
        {
            int oppIdx = priorBattle.AttackerEmpireIndex == oppSelfIdx ? priorBattle.DefenderEmpireIndex : priorBattle.AttackerEmpireIndex;
            if (oppIdx >= 0)
            {
                var labelView = freshView.Meta != null ? freshView : beforeView;
                oppNote = labelView.Meta != null
                    ? $" against {OfficialEnglishLocalization.FormatEmpireActorLabel(labelView, oppIdx)}"
                    : $" against E{oppIdx}";
            }
        }

        string liveTotalStr = ViewerUnitFacts.TotalStrength(freshOwn);
        int? remainingBattles = freshView.Military?.ActiveBattles?.Count(b => b != null && !b.IsFinished);
        string remainingBattlesText = remainingBattles.HasValue ? $"{remainingBattles.Value}" : "unknown";
        string outcomeSummary = outcomeParts.Count > 0
            ? $" PostBattleOwnOutcome=[{string.Join("; ", outcomeParts)}]."
            : string.Empty;

        return $"ERROR [BattleClosed]: `battleId={battleGuid}`{oppNote} is no longer active in the fresh live state — " +
               "in simultaneous-turn play, the opposing empire or engine resolved/retreated this battle concurrently before your `battle_command` arrived (this is NOT a broken tool; the `[L2.1]` hard lock for this battle is now cleared and no further `battle_command` is needed for it)." +
               outcomeSummary +
               $" LiveRoster: `OwnArmies={freshOwn.Count}` (`TotalStrength={liveTotalStr}`), `RemainingActiveBattles={remainingBattlesText}` — all HUD panels and map tools have been refreshed to live post-battle state.";
    }

    /// <summary>
    /// Match 6 Patrol #27 (FB#30): Detects when a diplomatic action was genuinely <c>IsAvailable=True</c> in the
    /// turn-start/cached HUD snapshot (<paramref name="beforeView"/>) but became blocked mid-turn by a rival's
    /// concurrent simultaneous-turn action (especially a newly pressed incoming Demand causing <c>OtherHasDemand</c>
    /// or <c>PendingDemand</c>, or a concurrent War/Proposal), so the player immediately sees why the HUD changed.
    /// </summary>
    internal static string FormatSimultaneousDiplomaticChangeNote(
        GameActionCommandDto cmd,
        EmpireCompleteHumanView beforeView,
        EmpireCompleteHumanView freshView)
    {
        if (cmd?.Parameters == null || beforeView?.Diplomacy == null || freshView?.Diplomacy == null)
            return string.Empty;
        if (!PlayerViewBoundary.SameFrameScope(beforeView, freshView))
            return string.Empty;
        if (!int.TryParse(cmd.Parameters.GetValueOrDefault("otherEmpireIndex"), out int otherIdx))
            return string.Empty;
        string dAct = cmd.Parameters.GetValueOrDefault("action") ?? string.Empty;
        if (string.IsNullOrWhiteSpace(dAct))
            return string.Empty;

        var beforeRel = beforeView.Diplomacy.MajorRelations?.FirstOrDefault(r => r.OtherEmpireIndex == otherIdx);
        var freshRel = freshView.Diplomacy.MajorRelations?.FirstOrDefault(r => r.OtherEmpireIndex == otherIdx);
        var beforeAct = beforeRel?.AvailableActions?.FirstOrDefault(a => string.Equals(a.Action, dAct, StringComparison.OrdinalIgnoreCase));
        var freshAct = freshRel?.AvailableActions?.FirstOrDefault(a => string.Equals(a.Action, dAct, StringComparison.OrdinalIgnoreCase));
        if (beforeRel == null || beforeAct == null || freshAct == null ||
            !ActionAvailabilityEvaluator.IsHumanActionableDiplomaticOption(beforeView, beforeRel, beforeAct) ||
            freshAct.IsAvailable)
            return string.Empty;

        int me = freshView.Meta.EmpireIndex;
        string flags = freshAct.FailureFlags ?? string.Empty;
        if (flags.Contains("OtherHasDemand", StringComparison.OrdinalIgnoreCase) ||
            flags.Contains("PendingDemand", StringComparison.OrdinalIgnoreCase))
        {
            static (int, int, string) Identity(DemandDto d) => (d.Index, d.TurnCreated, d.GrievanceType);
            var previous = EnginePanelInspector.ViewerDemandRows(beforeView, otherIdx)
                .Where(d => d.TargetEmpireIndex == me && EnginePanelInspector.IsLiveDemandTerm(d))
                .Select(Identity).ToHashSet();
            var newRows = EnginePanelInspector.ViewerDemandRows(freshView, otherIdx)
                .Where(d => d.TargetEmpireIndex == me && EnginePanelInspector.IsLiveDemandTerm(d) &&
                            !previous.Contains(Identity(d))).ToList();
            if (newRows.Count > 0)
            {
                string details = string.Join("; ", newRows.Select(d =>
                    $"Demand#{DemandIdentity.Label(d)} (`{d.GrievanceType}`, {EnginePanelInspector.FormatGrievanceOrDemandGainSummary(d.TargetGainType, d.TargetGainParamName, d.TargetTerritoryIndex, d.MoneyValue, freshView, d.GrievanceType, moneyValueExact: d.MoneyValueExact)}, Created=T{d.TurnCreated})"));
                return $" [Simultaneous-Turn Mid-Turn Change: `{dAct}` WAS available at turn-start HUD capture. Newly visible terms from Empire #{otherIdx}: {details}. Current flags: `{flags}`.]";
            }
        }

        return $" [Simultaneous-Turn Mid-Turn Change: `{dAct}` WAS available at turn-start HUD capture, but bilateral state with Empire #{otherIdx} changed concurrently mid-turn (now `{flags}`, State=`{freshRel?.DiplomaticState ?? "Unknown"}`) — live diplomacy panels have been refreshed.]";
    }
}
