using System.Diagnostics;
using System.Globalization;
using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator.Tools;

public sealed partial class SimulationOrderToolHandler
{
    /// <summary>
    /// Batch 1 (P0-A) three-state verification entry point. Returns <see cref="OrderOutcomeKind"/> so callers can
    /// distinguish "state change confirmed" (Applied) from "dispatched but unverified / Timeout" (PendingOrUnverified)
    /// and from a definitive engine rejection (Failed). A Timeout or an action with no domain state-diff rule must
    /// NEVER be reported as a plain success: it is PendingOrUnverified at best.
    /// </summary>
    internal static (OrderOutcomeKind Outcome, string Feedback) VerifySimulationStateDiffOutcome(
        int empireIndex,
        GameActionCommandDto cmd,
        GameActionResultDto bridgeRes,
        EmpireCompleteHumanView before,
        EmpireCompleteHumanView after) =>
        VerifyDuringReadback(empireIndex,cmd,bridgeRes,before,after,null);

    internal static (OrderOutcomeKind Outcome,string Feedback) VerifyDuringReadback(
        int empireIndex,GameActionCommandDto cmd,GameActionResultDto bridgeRes,
        EmpireCompleteHumanView before,EmpireCompleteHumanView after,HashSet<DisputedEngagement>? disputes)
    {
        // Reject a misrouted response before even ancillary battle or era notifications can be appended.
        if (!PlayerViewBoundary.SameFrameScope(before, after) || before.Meta.EmpireIndex != empireIndex)
            return TryBoundaryEndRound(empireIndex,cmd,bridgeRes,before,after) ??
                (OrderOutcomeKind.PendingOrUnverified,
                "The player, match or turn changed. No order result could be verified. Recheck the current view before retrying.");
        if (cmd.ActionType.StartsWith("ack_",StringComparison.Ordinal))
        {
            if (!bridgeRes.Succeeded && !IsTimeoutResult(bridgeRes))return (OrderOutcomeKind.Failed,FormatHardFailure(cmd,bridgeRes));
            string? native=cmd.ActionType switch
            {
                BattlePin.Action => "OrderChangeNotificationStatus",
                "ack_bombardment" => "OrderAcknowledgeBombardmentAftermath",
                "ack_air_strike_start" => "OrderAirStrikeStartAcknowledge",
                "ack_air_strike_result" => "OrderAirStrikeResultAcknowledge",
                "ack_artillery_strike_start" => "OrderArtilleryStrikeStartAcknowledge",
                "ack_artillery_strike_result" => "OrderArtilleryStrikeResultAcknowledge",
                _ => null
            };
            if (native!=null && MatchingAcknowledgement(cmd,bridgeRes,native) &&
                cmd.Parameters.Count==1 && cmd.Parameters.TryGetValue("reportId",out var token) &&
                (cmd.ActionType!=BattlePin.Action || BattlePin.Dismissed(before,after,token)) &&
                before.Meta.BridgeVersion==after.Meta.BridgeVersion &&
                before.UnavailableSections?.Count==0 && after.UnavailableSections?.Count==0 &&
                after.Meta.SandboxFrame>before.Meta.SandboxFrame &&
                before.Military?.ReportAcknowledgements?.Count(q=>q?.ReportId==token)==1 &&
                PlayerMissionReports.Pending(before).Any(q=>q.ReportId==token && q.Action==cmd.ActionType) &&
                after.Military?.ReportAcknowledgements?.All(q=>q?.ReportId!=token && FieldOperationRules.CurrentAck(after,q))==true)
                return (OrderOutcomeKind.Applied,cmd.ActionType==BattlePin.Action ?
                    "The same battle notification is now Dismissed. No battle orders were issued. [Stage=PinDismissed; DistinctFrom=OrderBattleResultAcknowledge,TurnRelease]" :
                    "The selected acknowledgement is no longer pending in your reports.");
            return (OrderOutcomeKind.PendingOrUnverified,
                "Refresh your reports to check this acknowledgement. Do not resubmit automatically.");
        }
        return CompareSimulationStateDiff(empireIndex, cmd, bridgeRes, before, after, disputes);
    }

    private static bool MatchingAcknowledgement(GameActionCommandDto cmd,GameActionResultDto result,string native) =>
        !string.IsNullOrWhiteSpace(cmd.ActionId) && result.ActionId==cmd.ActionId &&
        result.ActionType==cmd.ActionType && result.OrderType==native && result.Succeeded &&
        !IsTimeoutResult(result) && result.OrderResponse=="Valid" && result.PostOrderResponse=="Valid";

    private static (OrderOutcomeKind Outcome, string Feedback) CompareSimulationStateDiff(
        int empireIndex, GameActionCommandDto cmd, GameActionResultDto bridgeRes,
        EmpireCompleteHumanView before, EmpireCompleteHumanView after, HashSet<DisputedEngagement>? disputes=null)
    {
        var (outcome, feedback) = ClassifyStateDiffOutcome(empireIndex, cmd, bridgeRes, before, after, disputes);
        if (outcome == OrderOutcomeKind.Applied)
        {
            feedback+=ObservedCityState(cmd,before,after);
            feedback+=ObservedPurchase(cmd,bridgeRes,before,after);
            feedback+=ObservedTacticalChange(cmd, before, after);
            string? eraProgress = FormatMidTurnEraStarProgressDelta(before, after);
            if (!string.IsNullOrEmpty(eraProgress))
                feedback += eraProgress;
            string? eraBanner = FormatMidTurnEraMilestoneBanner(before, after);
            if (!string.IsNullOrEmpty(eraBanner))
                feedback += eraBanner;
        }
        string? newBattleAlert = FormatNewlySpawnedActiveBattlesAlert(before, after, cmd?.ActionType ?? string.Empty);
        if (!string.IsNullOrEmpty(newBattleAlert))
            feedback += newBattleAlert;
        return (outcome, feedback);
    }

    internal static bool IsTimeoutResult(GameActionResultDto bridgeRes)
    {
        return bridgeRes != null &&
               (bridgeRes.IsTimeout ||
                string.Equals(bridgeRes.OrderResponse, "Timeout", StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// Patrol #99 (FB#31): Surfaces any newly spawned active battle involving the viewer immediately
    /// after any mid-turn action (e.g., a second wildlife/hostile army immediately ambushing the surviving
    /// army right after an earlier battle closes — matching HUMANKIND's instant Confirmation popup so the
    /// player immediately sees why their army is re-locked and move_army stays unmounted).
    /// </summary>
    internal static string? FormatNewlySpawnedActiveBattlesAlert(
        EmpireCompleteHumanView? before,
        EmpireCompleteHumanView? after,
        string actionType)
    {
        if (after?.Military?.ActiveBattles == null || after.Military.ActiveBattles.Count == 0)
            return null;
        if (string.Equals(actionType, "attack_target", StringComparison.OrdinalIgnoreCase))
            return null;

        if (after.Meta?.EmpireIndex is not int selfIdx || selfIdx < 0)
            return null;
        var beforeBattles = before?.Military?.ActiveBattles;
        var beforeGuids = beforeBattles != null
            ? beforeBattles.Where(b => b != null).Select(b => b.BattleGuid).ToHashSet()
            : new HashSet<ulong>();

        var newlySpawned = after.Military.ActiveBattles
            .Where(b => b != null &&
                        !b.IsFinished &&
                        !beforeGuids.Contains(b.BattleGuid) &&
                        (b.AttackerEmpireIndex == selfIdx || b.DefenderEmpireIndex == selfIdx))
            .ToList();
        if (newlySpawned.Count == 0)
            return null;

        var lines = new List<string>(newlySpawned.Count);
        foreach (var nb in newlySpawned)
        {
            string coordTag = EnginePanelInspector.FormatBattleCoordTag(nb, after);
            string atkLabel = OfficialEnglishLocalization.FormatEmpireActorLabel(after, nb.AttackerEmpireIndex);
            string defLabel = OfficialEnglishLocalization.FormatEmpireActorLabel(after, nb.DefenderEmpireIndex);
            string hint=EnginePanelInspector.FormatBattleCommandRoutingHint(nb,after);
            lines.Add($"\n- **[NEW ACTIVE BATTLE ALERT]** `battleId=\"{nb.BattleGuid}\"`{coordTag} (State=`{nb.BattleState}`, Attacker={atkLabel} vs Defender={defLabel}). {hint}");
        }
        return string.Join(string.Empty, lines);
    }

    internal static string? FormatMidTurnEraMilestoneBanner(
        EmpireCompleteHumanView before,
        EmpireCompleteHumanView after)
    {
        var bEc = before.EraAndCulture;
        var aEc = after.EraAndCulture;
        bool newlyUnlockedNextEra = !ActionAvailabilityEvaluator.EvaluateToolAvailability("advance_era", before).IsAvailable &&
            ActionAvailabilityEvaluator.EvaluateToolAvailability("advance_era", after).IsAvailable;
        bool earnedNewStar = aEc.EraStarsEarned > bEc.EraStarsEarned;
        if (!newlyUnlockedNextEra && !earnedNewStar)
            return null;

        var oldFame=TreasuryReading.Amount(before.Meta.OwnFame,before.Meta.OwnFameExact);
        var newFame=TreasuryReading.Amount(after.Meta.OwnFame,after.Meta.OwnFameExact);
        string fameDelta = newFame.HasValue && oldFame.HasValue && oldFame!=newFame
            ? $", Fame `{CityReadings.Text(oldFame)} -> {CityReadings.Text(newFame)}`"
            : string.Empty;
        if (newlyUnlockedNextEra && LiveEraReadout.Current(after))
            return $"\n- CurrentEra={aEc.CurrentEraIndex} | IsNextEraUnlocked={aEc.IsNextEraUnlocked} | "+
                $"Stars={EraDisplay.StarProgress(aEc.EraStarsEarned,aEc.EraStarsRequired)}{fameDelta}. Inspect the cultures panel for current options.";
        if (newlyUnlockedNextEra)
        {
            return $"\n- **[ERA EVOLUTION UNLOCKED]**: Era Stars reached `{HumankindArena.CliHost.EraDisplay.StarProgress(aEc.EraStarsEarned,aEc.EraStarsRequired)}`{fameDelta} — `advance_era` is now dynamically mounted in your tool palette! Call `view_panel(tab=\"cultures\")` to inspect available Era {aEc.CurrentEraIndex + 1} cultures.";
        }
        return $"\n- **[ERA STAR EARNED]**: Era Stars `{bEc.EraStarsEarned} -> {HumankindArena.CliHost.EraDisplay.StarProgress(aEc.EraStarsEarned,aEc.EraStarsRequired)}`{fameDelta}.";
    }

    /// <summary>
    /// Patrol #95 (FB#1): Surfaces partial mid-turn Era Star category counter progress (matching HUMANKIND's
    /// live top-bar star badge updating immediately on curiosity pickup, unit spawn, hunt kill, build, or
    /// research) so the player does not have to guess whether an Era Star threshold was crossed mid-turn.
    /// </summary>
    internal static string? FormatMidTurnEraStarProgressDelta(
        EmpireCompleteHumanView before,
        EmpireCompleteHumanView after)
    {
        var bStars = before?.EraAndCulture?.EraStars;
        var aStars = after?.EraAndCulture?.EraStars;
        if (bStars == null || aStars == null || aStars.Count == 0)
            return null;

        var deltas = new List<string>(4);
        if (before!.EraAndCulture.CurrentEraIndex != after!.EraAndCulture.CurrentEraIndex) return null;
        // Pool order can change between the full UI table and the compact AI table.
        foreach (var a in aStars)
        {
            if (a == null || a.MaxLevel <= 0) continue;
            var b = bStars.FirstOrDefault(row => row != null && (!string.IsNullOrWhiteSpace(a.DefinitionName)
                ? string.Equals(row.DefinitionName, a.DefinitionName, StringComparison.OrdinalIgnoreCase)
                : !string.IsNullOrWhiteSpace(a.Orientation) && string.Equals(row.Orientation, a.Orientation, StringComparison.OrdinalIgnoreCase)));
            if (b == null) continue;
            bool scoreChanged = CityReadings.Changed(EraProgress.Score(a), EraProgress.Score(b));
            bool levelChanged = a.UnlockedLevel != b.UnlockedLevel;
            if (!scoreChanged && !levelChanged)
                continue;

            string label = !string.IsNullOrWhiteSpace(a.LocalizedName)
                ? a.LocalizedName.Trim()
                : (!string.IsNullOrWhiteSpace(a.DefinitionName) ? a.DefinitionName.Trim() : a.Orientation);
            string orientTag = !string.IsNullOrWhiteSpace(a.Orientation) &&
                               !label.Contains(a.Orientation, StringComparison.OrdinalIgnoreCase)
                ? $" ({a.Orientation})"
                : string.Empty;
            string progressPart;
            if (a.UnlockedLevel >= a.MaxLevel)
            {
                progressPart = $"`{EraProgress.ScoreText(b)} -> {EraProgress.ScoreText(a)}` [MAXED L{a.UnlockedLevel}/{a.MaxLevel}]";
            }
            else if (EraProgress.Target(a) is decimal target && EraProgress.Score(a) is decimal score)
            {
                decimal need = Math.Max(0m, target - score);
                string lvlTag = levelChanged ? $" L{b.UnlockedLevel}->L{a.UnlockedLevel}/{a.MaxLevel}" : $" L{a.UnlockedLevel}/{a.MaxLevel}";
                progressPart = $"`{EraProgress.ScoreText(b)} -> {EraProgress.ScoreText(a)}/{target:0.###}` (need `+{need:0.###}`{lvlTag})";
            }
            else
            {
                progressPart = $"`{EraProgress.ScoreText(b)} -> {EraProgress.ScoreText(a)}` (L{a.UnlockedLevel}/{a.MaxLevel})";
            }
            deltas.Add($"{label}{orientTag} {progressPart}");
        }

        if (deltas.Count == 0)
            return null;
        var aEc = after!.EraAndCulture;
        return $"\n- **[ERA STAR PROGRESS]**: {string.Join("; ", deltas)} | EraStars=`{HumankindArena.CliHost.EraDisplay.StarProgress(aEc.EraStarsEarned,aEc.EraStarsRequired)}` (live anytime via `view_panel(tab=\"cultures\")`).";
    }

    private static (OrderOutcomeKind Outcome, string Feedback) ClassifyStateDiffOutcome(
        int empireIndex,
        GameActionCommandDto cmd,
        GameActionResultDto bridgeRes,
        EmpireCompleteHumanView before,
        EmpireCompleteHumanView after,HashSet<DisputedEngagement>? disputes)
    {
        var p = cmd.Parameters;
        string act = (cmd.ActionType ?? string.Empty).ToLowerInvariant();
        if (PlayerViewBoundary.SupportsLiveOrders(before.Meta.BridgeVersion))
        {
            // An unrelated simultaneous change does not rescue a declined or uncertain native ticket.
            if (IsTimeoutResult(bridgeRes)) return (OrderOutcomeKind.PendingOrUnverified,FormatTimeoutPending(cmd,bridgeRes));
            if (!bridgeRes.Succeeded)
            {
                if (act == "configure_surrender_terms" && SurrenderEvidence(empireIndex, cmd, bridgeRes, before, after) is {} rejectedSurrender)
                    return rejectedSurrender;
                return (OrderOutcomeKind.Failed,FormatHardFailure(cmd,bridgeRes));
            }
            if (act=="adjust_workplace_population" && ActionAvailabilityEvaluator.SupportsBridgeVersion(before,0,6,19))
                return WorkerEvidence(cmd,bridgeRes,before,after);
            if (IsMapPing(act))return PingReceipt(empireIndex,cmd,bridgeRes,before,after);
            if(CityReceipt(cmd,bridgeRes,before,after) is {} cityReceipt)return cityReceipt;
            if (act=="ransack_tile" && ActionAvailabilityEvaluator.SupportsBridgeVersion(before,0,6,20))
                return RansackReceipt(cmd,bridgeRes,before,after);
            if(ArmyWorkReceipt(cmd,bridgeRes,before,after) is {} workReceipt)return workReceipt;
            if (act==EntityRename.Action)return RenameReceipt(cmd,bridgeRes,before,after);
            if (act=="remove_settlement_improvement")return ImprovementReceipt(cmd,bridgeRes,before,after);
            if (act=="toggle_auto_explore" && ActionAvailabilityEvaluator.SupportsBridgeVersion(before,0,6,20) &&
                CheckExploreReceipt(cmd,bridgeRes,before,after) is {} explore)return explore;
            if (act is "change_army_awake_state" or "further_actions")return ArmyReadinessEvidence(cmd,bridgeRes,before,after);
            if (act=="army_cursor_order")return CursorEvidence(cmd,bridgeRes,before,after);
            if (IsCultureEdit(act))return CultureEvidence(cmd,bridgeRes,before,after);
            if (act is "split_army" or "transfer_units")
                return TransferEvidence(cmd,bridgeRes,before,after);
            var policyCivicOrSpawn = PolicyCivicAndSpawnEvidence(empireIndex, cmd, bridgeRes, before, after);
            if (policyCivicOrSpawn.HasValue) return policyCivicOrSpawn.Value;
        }
        if (act=="cancel_army_action" && PlayerViewBoundary.SupportsLiveOrders(before.Meta.BridgeVersion))
            return StopOperationEvidence(cmd,bridgeRes,before,after);
        if (act=="use_affinity_ability" && PlayerViewBoundary.SupportsLiveOrders(before.Meta.BridgeVersion))
            return AffinityEvidence(cmd,bridgeRes,before,after);
        if (act is "choose_religious_tenet" or "change_state_religion" or "claim_wonder" &&
            PlayerViewBoundary.SupportsLiveOrders(before.Meta.BridgeVersion) &&
            !SocietySelectionConfirmed(cmd,bridgeRes,before,after))
        {
            string panel=act=="claim_wonder"?"wonders":"religion";
            return (OrderOutcomeKind.PendingOrUnverified,$"The specific selection is unconfirmed. Check the {panel} panel before resubmitting.");
        }
        if (act=="move_army" && PlayerViewBoundary.SupportsLiveOrders(before.Meta.BridgeVersion))
        {
            if (!ulong.TryParse(p.GetValueOrDefault("armyGuid"),out ulong selected) ||
                !int.TryParse(p.GetValueOrDefault("tileIndex"),out int cell) || cell<0)
                return (OrderOutcomeKind.PendingOrUnverified,
                    "No matching position and roster are available (invalid armyGuid/tileIndex). The outcome is unknown. Refresh before any further orders.");
            if (after.Meta.SandboxFrame<=before.Meta.SandboxFrame)
                return (OrderOutcomeKind.PendingOrUnverified,
                    $"No matching position and roster are available (stale SandboxFrame {before.Meta.SandboxFrame} -> {after.Meta.SandboxFrame}). The outcome is unknown. Refresh before any further orders.");
            if (after.UnavailableSections.Count>0)
                return (OrderOutcomeKind.PendingOrUnverified,
                    $"No matching position and roster are available (incomplete snapshot: UnavailableSections={after.UnavailableSections.Count}). The outcome is unknown. Refresh before any further orders.");
            if (FieldOperationRules.Army(before,selected) is not {} old)
                return (OrderOutcomeKind.PendingOrUnverified,
                    $"No matching position and roster for army {selected} in the pre-order view. The outcome is unknown. Refresh before any further orders.");
            if (FieldOperationRules.Army(after,selected) is not {} moved)
                return (OrderOutcomeKind.PendingOrUnverified,
                    $"No matching position and roster for army {selected} in the post-order view (frame {before.Meta.SandboxFrame} -> {after.Meta.SandboxFrame}; missing/ambiguous — destroyed, merged, or retreated mid-turn?). The outcome is unknown. Refresh before any further orders.");
            if (!BoundNativeTicket(cmd,bridgeRes,"OrderGoTo"))
                return (OrderOutcomeKind.PendingOrUnverified,
                    "Movement outcome unknown, order binding to OrderGoTo Valid/Valid unconfirmed. Inspect the army before issuing another order.");
            if (!ConsistentNativeResult(bridgeRes))
                return (OrderOutcomeKind.PendingOrUnverified,
                    "The native movement result is missing or inconsistent. Refresh the army and avoid duplicate orders.");
            if (!IdentifiedObservation(before) || before.Meta.BridgeVersion!=after.Meta.BridgeVersion ||
                before.UnavailableSections?.Count!=0)
                return (OrderOutcomeKind.PendingOrUnverified,
                    "The movement observations do not share a complete scope. Refresh the army to verify its route.");
            if (!MovementCellsMatch(before.Meta,after.Meta,old,moved,cell))
                return (OrderOutcomeKind.PendingOrUnverified,
                    "Movement coordinates are inconsistent with the map. Recheck the selected army and destination.");
            bool arrived=moved.TileIndex==cell && old.TileIndex!=cell;
            bool queued=moved.GoToDestinationTileIndex==cell && (old.GoToDestinationTileIndex!=cell || old.TileIndex!=moved.TileIndex);
            if (!arrived && moved.GoToDestinationTileIndex==cell &&
                (moved.OwnCondition?.HasGoToAction==false || queued && moved.OwnCondition?.HasGoToAction!=true))
                return UnconfirmedRouteState(cmd,bridgeRes,before,after,old,moved,cell);
            if (!arrived && !queued)
            {
                int w = Math.Max(1, after.Meta.WorldWidth > 0 ? after.Meta.WorldWidth : before.Meta.WorldWidth);
                int targetCol = cell % w;
                int targetRow = cell / w;
                bool movedTile = moved.TileIndex != old.TileIndex && moved.TileIndex != cell;
                bool mpSpent = HasLowerMovement(old, moved);
                bool ownNewBattle=false, battleContextOnly=false;
                if (after.Military?.ActiveBattles is {Count:>0} observedBattles &&
                    before.Military?.ActiveBattles is {} priorBattles)
                {
                    bool modern=ActionAvailabilityEvaluator.SupportsBridgeVersion(before,0,6,20);
                    foreach (var b in observedBattles)
                    {
                        if (b==null || b.BattleGuid==0 || priorBattles.Any(o=>o?.BattleGuid==b.BattleGuid))continue;
                        bool member=b.AttackerEmpireIndex==empireIndex && b.AttackerMainArmyGuid==selected ||
                            b.DefenderEmpireIndex==empireIndex && b.DefenderMainArmyGuid==selected ||
                            b.Report?.Units?.Any(u=>u!=null && u.EmpireIndex==empireIndex && u.ArmyGuid==selected)==true ||
                            b.ViewerBattleSlot>=0 && moved.ViewerBattleSlot==b.ViewerBattleSlot && moved.OwnCondition?.IsLockedByBattle==true;
                        bool sameCell=b.AttackerMainArmyGuid==0 && b.DefenderMainArmyGuid==0 && b.BattleTileIndex>=0 && b.BattleTileIndex==moved.TileIndex &&
                            (b.AttackerEmpireIndex==empireIndex || b.DefenderEmpireIndex==empireIndex);
                        if (!member && !sameCell)continue;
                        // A fallback battle tile can come from any visible unit. A completed
                        // battle can also stay in ActiveBattles while awaiting acknowledgement.
                        if (!modern || member && !b.IsFinished && b.BattleState is not
                            (BattlePhase.StateResult or BattlePhase.StateResultAcknowledge or
                             BattlePhase.StateFinished or BattlePhase.StateCancelled or BattlePhase.StateNone))
                        {
                            ownNewBattle=true;
                            break;
                        }
                        battleContextOnly=true;
                    }
                }
                bool ownBattleLock = moved.OwnCondition?.IsLockedByBattle == true && old.OwnCondition?.IsLockedByBattle != true;
                bool ownGenericLock = moved.IsLocked == true && old.IsLocked != true;
                bool boundOrder = BoundNativeChange(cmd, bridgeRes, "OrderGoTo", before, after);
                if (boundOrder && movedTile && (mpSpent || ownNewBattle || ownBattleLock))
                {
                    if (!ownNewBattle && !ownBattleLock &&
                        PartialMoveConflict(before, after, old, moved, cell) is string conflict)
                        return (OrderOutcomeKind.PendingOrUnverified, conflict);
                    string destBlockerNote = string.Empty;
                    if (!ownNewBattle && !ownBattleLock && after.Map?.HexTilesIncluded == true)
                    {
                        var destMatch = after.Map.ExploredHexTiles?.Where(h =>
                            h != null && h.TileIndex == cell && h.Column == targetCol && h.Row == targetRow &&
                            h.VisibilityState == "LiveVisible").Take(2).ToArray();
                        if (destMatch is { Length: 1 })
                        {
                            var obs = CollectLiveVisiblePathObservations(after, moved, destMatch[0], out _)
                                .Where(n => n.StartsWith("[Destination] ", StringComparison.Ordinal) ||
                                            n.Contains("CanCrossCity=False", StringComparison.Ordinal) ||
                                            n.Contains("CanCrossTerritory=False", StringComparison.Ordinal) ||
                                            n.Contains("occupied by ", StringComparison.Ordinal) ||
                                            n.Contains("Occupancy is unconfirmed.", StringComparison.Ordinal) ||
                                            n.Contains("visible battle arena", StringComparison.Ordinal))
                                .ToList();
                            if (destMatch[0].NodeFlags != null &&
                                !destMatch[0].NodeFlags.Contains("Stoppable", StringComparison.OrdinalIgnoreCase))
                                obs.Add("destination terrain is non-stoppable/impassable");
                            if (obs.Count > 0)
                                destBlockerNote = $" | Visible destination observations for ({targetCol},{targetRow}): {string.Join("; ", obs)}";
                        }
                    }
                    string cause = ownNewBattle
                        ? "this army joined a new active battle"
                        : ownBattleLock
                            ? "IsLockedByBattle became true; specific battle unconfirmed"
                            : destBlockerNote.Length > 0
                                ? "movement spent; see visible destination observations below"
                                : "movement spent; interruption cause unconfirmed";
                    string goToMismatchNote = moved.GoToDestinationTileIndex is int activeGoTo && activeGoTo >= 0 && activeGoTo != cell
                        ? moved.OwnCondition?.HasGoToAction == true
                            ? $"; active GoTo=({activeGoTo % w},{activeGoTo / w}) differs from requested ({targetCol},{targetRow})"
                            : $"; listed destination ({activeGoTo % w},{activeGoTo / w}) differs from requested ({targetCol},{targetRow}). " +
                              (moved.OwnCondition?.HasGoToAction == false ? "GoTo off" : "GoTo status unknown")
                        : string.Empty;
                    string inspectHint = (ownNewBattle || ownBattleLock)
                        ? $"Inspect `map_hex(armyId=\"{selected}\")` or active battles before issuing the next order."
                        : $"Inspect `map_hex(armyId=\"{selected}\")` before issuing the next order.";
                    return (OrderOutcomeKind.Applied,
                        $"Army `{selected}` moved from `({old.Column},{old.Row})` to `({moved.Column},{moved.Row})` and stopped short of `({targetCol},{targetRow})` ({cause}{goToMismatchNote}). {inspectHint}{destBlockerNote}"+
                        (mpSpent && !ownNewBattle && !ownBattleLock ? FoundingMovement.Stopped(before,after,selected,cell):"")+
                        MarchExploreTransition(cmd,bridgeRes,before,after));
                }
                if (boundOrder && movedTile && battleContextOnly)
                    return (OrderOutcomeKind.PendingOrUnverified,
                        $"{PendingMoveVerdict} Army {selected} at " +
                        $"({moved.Column},{moved.Row}), requested ({targetCol},{targetRow}). No new active battle verified " +
                        "for this army. Check view_panel(tab=\"military\").");
                return (OrderOutcomeKind.PendingOrUnverified, StationaryMoveDetail(cmd,bridgeRes,before,after,old,moved,cell) ??
                    FormatMoveArmyPendingDetail(selected, old, moved, cell, targetCol, targetRow, w,
                        before.Meta.SandboxFrame, after.Meta.SandboxFrame, movedTile, ownGenericLock, boundOrder));
            }
        }
        if (act is "choose_narrative_event" or "resolve_osmosis_event" && PlayerViewBoundary.SupportsLiveOrders(before.Meta.BridgeVersion))
        {
            if (IsTimeoutResult(bridgeRes))return (OrderOutcomeKind.PendingOrUnverified,FormatTimeoutPending(cmd,bridgeRes));
            if (!bridgeRes.Succeeded)return (OrderOutcomeKind.Failed,FormatHardFailure(cmd,bridgeRes));
            if (!EventCleared(cmd,bridgeRes,before,after))return (OrderOutcomeKind.PendingOrUnverified,
                "The selected event has not been confirmed. Review current decisions before resubmitting.");
        }
        if (act is "rent_mercenary_army" or "give_camp_to_minor" && PlayerViewBoundary.SupportsLiveOrders(before.Meta.BridgeVersion))
        {
            var evidence=VerifyMinorArmyOrder(before,after,p,act=="give_camp_to_minor");
            if (evidence.HasValue && evidence.Value.VerifiedOk && bridgeRes.OrderType==
                (act=="give_camp_to_minor"?"OrderGiveCampToMinorFaction":"OrderRentArmy"))
                return (OrderOutcomeKind.Applied,evidence.Value.Feedback);
            return (OrderOutcomeKind.PendingOrUnverified,act=="give_camp_to_minor" ?
                "Check the receiving people's border and treaty. Transfer not yet confirmed. Do not repeat the order." :
                "Waiting for the selected army and its matching hire contract. Check your roster before another hire.");
        }
        if (act is "upgrade_units" or "heal_units" && PlayerViewBoundary.SupportsLiveOrders(before.Meta.BridgeVersion))
            return MaintenanceEvidence(cmd,bridgeRes,before,after);
        if (act is "unclaim_wonder" or "cancel_empire_wide_construction")
            return VerifyProjectRelease(empireIndex,cmd,bridgeRes,before,after);
        if (act is "buyout_construction" or "buyout_available_construction" && PlayerViewBoundary.SupportsLiveOrders(before.Meta.BridgeVersion))
            return BuyoutEvidence(cmd,bridgeRes,before,after);
        if (act.StartsWith("settlement_",StringComparison.Ordinal) && CityActionQuote.Timed(act["settlement_".Length..]))
            return TimedCityEvidence(act["settlement_".Length..],cmd,bridgeRes,before,after);
        if (act=="invest_resource_deposit" && PlayerViewBoundary.SupportsLiveOrders(before.Meta.BridgeVersion))
            return DepositEvidence(cmd,bridgeRes,before,after);
        if (ConsulateChoice.Covers(act) && PlayerViewBoundary.SupportsLiveOrders(before.Meta.BridgeVersion))
            return ConsulateEvidence(empireIndex,cmd,bridgeRes,before,after);
        var congress=CongressEvidence(empireIndex,cmd,bridgeRes,before,after);
        if (congress.HasValue)return congress.Value;
        var bilateral=BilateralEvidence(empireIndex,cmd,bridgeRes,before,after);
        if (bilateral.HasValue)return bilateral.Value;
        var territory=TerritoryEvidence(act,cmd,bridgeRes,before,after);
        if (territory.HasValue)return territory.Value;
        var terms=SurrenderEvidence(empireIndex,cmd,bridgeRes,before,after);
        if (terms.HasValue) return terms.Value;
        var roster=RosterEvidence(empireIndex,cmd,bridgeRes,before,after);
        if (roster.HasValue) return roster.Value;
        var engagement=disputes==null ? EngagementEvidence(empireIndex,cmd,bridgeRes,before,after)
            : EngagementOnRead(empireIndex,cmd,bridgeRes,before,after,disputes);
        if (engagement.HasValue) return engagement.Value;
        var agentStandalone = AgentStandaloneEvidence(empireIndex, cmd, bridgeRes, before, after);
        if (agentStandalone.HasValue) return agentStandalone.Value;
        var field = FieldOperationEvidence(empireIndex,cmd,bridgeRes,before,after);
        if (field.HasValue) return field.Value;
        var battleResult = BattleOrderEvidence(empireIndex, cmd, bridgeRes, before, after);
        if (battleResult.HasValue) return battleResult.Value;
        if (act=="grievance_action_batch")
            return VerifyGrievanceBatch(empireIndex,cmd,bridgeRes,before,after);
        if (act == "grievance_action" || (act == "diplomatic_action" &&
            EnginePanelInspector.IsDemandAction(p.GetValueOrDefault("action"))))
            return VerifyDemandOrder(empireIndex, cmd, bridgeRes, before, after);
        if (act is "set_assignment_policy" or "activate_civic" or "cancel_civic" or
            "toggle_auto_explore" or "ransack_tile" or "change_unit_spawn_position" &&
            bridgeRes.Succeeded &&
            string.Equals(bridgeRes.OrderResponse, "Valid", StringComparison.OrdinalIgnoreCase) &&
            (after.UnavailableSections.Count != 0 ||
             (after.Meta.SandboxFrame <= before.Meta.SandboxFrame &&
              (PlayerViewBoundary.SupportsLiveOrders(before.Meta.BridgeVersion) || before.Meta.SandboxFrame > 0) &&
              (act != "toggle_auto_explore" ||
               !string.IsNullOrWhiteSpace(bridgeRes.OrderType) ||
               !ActionAvailabilityEvaluator.SupportsBridgeVersion(before, 0, 6, 17)))))
        {
            string reason = after.UnavailableSections.Count != 0
                ? $"snapshot sections were incomplete (`UnavailableSections={after.UnavailableSections.Count}`)"
                : $"a newer simulation frame has not been observed yet (`SandboxFrame {before.Meta.SandboxFrame} -> {after.Meta.SandboxFrame}`)";
            return (OrderOutcomeKind.PendingOrUnverified,
                $"PENDING [UnverifiedFrame]: `{cmd.ActionType}` was accepted (`OrderResponse=Valid`), but {reason}. Refresh and verify before retrying.");
        }
        int worldW = Math.Max(1, after.Meta.WorldWidth);
        var domainResult =
            TryVerifySettlementDiff(empireIndex, cmd, bridgeRes, before, after, p, act, worldW) ??
            TryVerifyMilitaryDiff(empireIndex, cmd, bridgeRes, before, after, p, act, worldW) ??
            TryVerifySocietyAndDiplomacyDiff(empireIndex, cmd, bridgeRes, before, after, p, act, worldW) ??
            TryVerifySpawnAndCultureDiff(empireIndex, cmd, bridgeRes, before, after, p, act, worldW);

        bool isTimeout = IsTimeoutResult(bridgeRes);
        if (domainResult.HasValue)
        {
            if (domainResult.Value.VerifiedOk)
            {
                var feedback=domainResult.Value.Feedback;
                if(act=="toggle_auto_explore")
                    feedback+=ExistingExploreRoute(empireIndex,cmd,bridgeRes,before,after,feedback);
                return (OrderOutcomeKind.Applied,feedback);
            }
            // A covered action was actively state-diffed and did not mutate as expected: that is a definitive
            // in-turn failure — UNLESS the bridge timed out, in which case the order may still land later.
            if (isTimeout)
                return (OrderOutcomeKind.PendingOrUnverified, FormatTimeoutPending(cmd, bridgeRes));
            return (OrderOutcomeKind.Failed, domainResult.Value.Feedback);
        }

        // No domain rule covers this action: the bridge response is the only evidence we have.
        var classified = BridgeViewerSafetyRules.ClassifyOrderOutcome(bridgeRes.OrderResponse, bridgeRes.Succeeded, stateDiffConfirmed: false);
        if (classified == OrderOutcomeKind.Applied)
            classified = OrderOutcomeKind.PendingOrUnverified; // never claim Applied without a confirmed state diff
        if (classified == OrderOutcomeKind.PendingOrUnverified)
        {
            return (classified, isTimeout
                ? FormatTimeoutPending(cmd, bridgeRes)
                : FormatUnverifiedPending(cmd, bridgeRes));
        }
        return (OrderOutcomeKind.Failed, FormatHardFailure(cmd, bridgeRes));
    }

    private static string FormatTimeoutPending(GameActionCommandDto cmd, GameActionResultDto bridgeRes)
    {
        string detail = (bridgeRes.Message ?? string.Empty).Trim();
        if (detail.Length > 180) detail = detail[..177] + "...";
        return $"PENDING [Timeout]: `{cmd.ActionType}` dispatch/completion timed out" +
               (string.IsNullOrEmpty(detail) ? string.Empty : $" ({detail})") +
               " — the order MAY already have been applied. A fresh view was re-read but the expected state change was not confirmed; " +
               "treat it as unverified, check the relevant panel next turn, and do NOT blindly re-issue the same order (duplicate submission).";
    }

    private static string FormatUnverifiedPending(GameActionCommandDto cmd, GameActionResultDto bridgeRes)
    {
        string detail = (bridgeRes.Message ?? string.Empty).Trim();
        if (detail.Length > 180) detail = detail[..177] + "...";
        return $"PENDING [Unverified]: `{cmd.ActionType}` was dispatched to the Sandbox (`OrderResponse={bridgeRes.OrderResponse}`)" +
               (string.IsNullOrEmpty(detail) ? string.Empty : $": {detail}") +
               " — the expected state-diff was not yet observed on a fresh complete frame (or no state-diff rule confirmed this action), so its effect is NOT confirmed yet. Verify via the relevant panel before issuing another order.";
    }

    private static string FormatMoveArmyPendingDetail(
        ulong selected, ArmyCompleteState oldArmy, ArmyCompleteState movedArmy,
        int cell, int targetCol, int targetRow, int worldWidth,
        int beforeFrame, int afterFrame, bool movedTile,
        bool ownGenericLock = false, bool boundOrder = true)
    {
        string prefix = $"Army {selected} is at ({movedArmy.Column},{movedArmy.Row}) [tile {movedArmy.TileIndex}]. Arrival or an active order to your requested destination is unconfirmed. ";
        if (oldArmy.TileIndex == movedArmy.TileIndex &&
            oldArmy.GoToDestinationTileIndex == cell &&
            movedArmy.GoToDestinationTileIndex == cell)
        {
            if (oldArmy.OwnCondition?.HasGoToAction != true || movedArmy.OwnCondition?.HasGoToAction != true)
            {
                static string Flag(ArmyCompleteState a) => a.OwnCondition?.HasGoToAction switch
                { true => "on", false => "off", _ => "unknown" };
                return prefix + $"GoTo before: {Flag(oldArmy)}. Now: {Flag(movedArmy)}. " +
                    $"Destination ({targetCol},{targetRow}) is listed in both views. Position unchanged (F{beforeFrame} -> F{afterFrame}). " +
                    "Check view_panel(tab=\"military\") before another order.";
            }
            return prefix + $"Destination ({targetCol},{targetRow}) was already queued before this order (no new step or route change observed; frame {beforeFrame} -> {afterFrame}). Do NOT blindly re-send `move_army` while an active `OrderGoTo` is already queued/in-flight; inspect the army first.";
        }
        string goToText = movedArmy.GoToDestinationTileIndex is int goTo && goTo >= 0
            ? $"({goTo % worldWidth},{goTo / worldWidth})"
            : "None";
        string goToTurnText = movedArmy.GoToDestinationTurn is int goToTurn
            ? goToTurn.ToString(CultureInfo.InvariantCulture)
            : "None";
        string hasGoToText = movedArmy.OwnCondition?.HasGoToAction is bool hasGoTo ? hasGoTo.ToString() : "unknown";
        string canFurtherText = movedArmy.OwnCondition?.CanFurtherGoToAction is bool canFurther ? canFurther.ToString() : "unknown";
        string stateText = !string.IsNullOrWhiteSpace(movedArmy.State) ? movedArmy.State : "unknown";
        string condDiag = $"HasGoToAction={hasGoToText}, CanFurtherGoToAction={canFurtherText}, GoToTurn={goToTurnText}, State={stateText}";
        if(movedArmy.GoToDestinationTurn is >=0)condDiag+=" (GoToTurn is a raw path estimate. Verify arrival by position.)";
        string mpText = EnginePanelInspector.FormatArmyMpDisplay(
            EnginePanelInspector.RemainingMovement(movedArmy), movedArmy.MovementSpeed);
        string lockedText = movedArmy.IsLocked.HasValue ? movedArmy.IsLocked.Value.ToString() : "unknown";
        if (movedTile)
        {
            string partialCause = !boundOrder
                ? "order binding to OrderGoTo Valid/Valid unconfirmed"
                : ownGenericLock
                    ? "army reports IsLocked=True; interruption cause unconfirmed"
                    : "unexplained partial move";
            return prefix + $"Army moved from ({oldArmy.Column},{oldArmy.Row}) to ({movedArmy.Column},{movedArmy.Row}) short of ({targetCol},{targetRow}), but GoTo={goToText}, MP={mpText}, IsLocked={lockedText}, newBattle=False, {condDiag} ({partialCause}; frame {beforeFrame} -> {afterFrame}). Inspect the army before retrying.";
        }
        string retryGuidance = movedArmy.GoToDestinationTileIndex is int activeGoTo && activeGoTo >= 0
            ? movedArmy.OwnCondition?.HasGoToAction switch
            {
                true => "Do NOT blindly re-send `move_army` while an active `OrderGoTo` is already queued/in-flight; inspect the army first.",
                false => "GoTo off. Check view_panel(tab=\"military\") before another order.",
                _ => "GoTo status unknown. Check view_panel(tab=\"military\") before another order."
            }
            : "Inspect the army before retrying.";
        return prefix + $"OrderGoTo returned Valid/Valid, but army did not move and GoTo={goToText} (target=({targetCol},{targetRow}), MP={mpText}, IsLocked={lockedText}, {condDiag}, frame {beforeFrame} -> {afterFrame}; async ArmyGoToAction may still be pending or canceled via OrderCancelAction). {retryGuidance}";
    }

    private static bool HasLowerMovement(ArmyCompleteState oldArmy, ArmyCompleteState movedArmy)
    {
        if (oldArmy.Units?.Count > 0 && movedArmy.Units?.Count > 0 &&
            oldArmy.Units.All(u => u?.MovementRatioExact is >= 0m and <= 1m) &&
            movedArmy.Units.All(u => u?.MovementRatioExact is >= 0m and <= 1m))
        {
            return movedArmy.Units.Min(u => u.MovementRatioExact!.Value) <
                   oldArmy.Units.Min(u => u.MovementRatioExact!.Value);
        }
        float? oldMp = EnginePanelInspector.RemainingMovement(oldArmy);
        float? movedMp = EnginePanelInspector.RemainingMovement(movedArmy);
        return oldMp.HasValue && movedMp.HasValue && movedMp.Value < oldMp.Value;
    }

    /// <summary>
    /// Formats structured <see cref="GameActionResultDto.ValidationReadings"/> diagnostics:
    /// (1) per-unit failure attribution (<c>unit=&lt;OwnUnitId&gt;: &lt;Flags&gt;</c>) whenever any reading carries
    /// <see cref="OrderValidationReading.OwnUnitId"/> with failure masks/conditions or <c>Accepted=false</c>;
    /// (2) structured source verdicts (<c>&lt;Source&gt;: Accepted=false</c> plus any masks/conditions) whenever
    /// <see cref="GameActionResultDto.EngineFailureFlags"/> has no non-whitespace entries and any reading reports
    /// <c>Accepted == false</c> (or non-zero masks without populated flag names).
    /// Returns empty string when there are no additional structured diagnostics to surface, preserving all
    /// standard <c>EngineFailureFlags</c> output verbatim.
    /// </summary>
    internal static string FormatValidationDiagnostics(GameActionResultDto? bridgeRes)
    {
        var readings = bridgeRes?.ValidationReadings;
        if (readings == null || readings.Count == 0)
            return string.Empty;

        static List<string> ExtractFlagTokens(EngineFlags? mask)
        {
            var tokens = new List<string>();
            if (mask == null) return tokens;
            if (mask.Names != null)
            {
                foreach (var name in mask.Names)
                {
                    if (string.IsNullOrWhiteSpace(name)) continue;
                    string trimmed = name.Trim();
                    if (string.Equals(trimmed, "None", StringComparison.OrdinalIgnoreCase)) continue;
                    if (!tokens.Contains(trimmed, StringComparer.Ordinal))
                        tokens.Add(trimmed);
                }
            }
            if (tokens.Count == 0 && !string.IsNullOrWhiteSpace(mask.MaskHex))
            {
                string hex = mask.MaskHex.Trim();
                if (!string.Equals(hex, "0x0", StringComparison.OrdinalIgnoreCase) &&
                    !string.Equals(hex, "0", StringComparison.OrdinalIgnoreCase))
                {
                    string labeled = string.IsNullOrWhiteSpace(mask.EnumType) ? hex : $"{mask.EnumType.Trim()}={hex}";
                    tokens.Add(labeled);
                }
            }
            return tokens;
        }

        static List<string> ExtractReadingMasks(OrderValidationReading r)
        {
            var tokens = new List<string>();
            if (r.Masks != null)
            {
                foreach (var m in r.Masks)
                {
                    foreach (var t in ExtractFlagTokens(m))
                    {
                        if (!tokens.Contains(t, StringComparer.Ordinal))
                            tokens.Add(t);
                    }
                }
            }
            return tokens;
        }

        bool hasEngineFlags = bridgeRes!.EngineFailureFlags != null &&
                              bridgeRes.EngineFailureFlags.Any(f => !string.IsNullOrWhiteSpace(f));

        var unitParts = new List<string>();
        var verdictParts = new List<string>();

        foreach (var r in readings)
        {
            if (r == null) continue;
            var maskTokens = ExtractReadingMasks(r);
            var condTokens = ExtractFlagTokens(r.Conditions);

            if (r.OwnUnitId.HasValue)
            {
                if (maskTokens.Count > 0 || condTokens.Count > 0 || r.Accepted == false)
                {
                    string flagText = maskTokens.Count > 0
                        ? string.Join("|", maskTokens)
                        : (r.Accepted == false ? "Accepted=false" : string.Empty);
                    if (condTokens.Count > 0)
                    {
                        string condText = $"conditions={string.Join("|", condTokens)}";
                        flagText = string.IsNullOrEmpty(flagText) ? condText : $"{flagText} ({condText})";
                    }
                    string entry = $"unit={r.OwnUnitId.Value}: {flagText}";
                    if (!unitParts.Contains(entry, StringComparer.Ordinal))
                        unitParts.Add(entry);
                }
                continue;
            }

            if (!hasEngineFlags && r.Accepted == false)
            {
                string source = !string.IsNullOrWhiteSpace(r.Source) ? r.Source.Trim() : "Validation";
                string entry = $"{source}: Accepted=false";
                if (maskTokens.Count > 0)
                    entry += $" ({string.Join("|", maskTokens)})";
                if (condTokens.Count > 0)
                    entry += $" [conditions={string.Join("|", condTokens)}]";
                if (!verdictParts.Contains(entry, StringComparer.Ordinal))
                    verdictParts.Add(entry);
            }
        }

        if (!hasEngineFlags && verdictParts.Count == 0 && unitParts.Count == 0)
        {
            foreach (var r in readings)
            {
                if (r == null || r.OwnUnitId.HasValue) continue;
                var maskTokens = ExtractReadingMasks(r);
                if (maskTokens.Count == 0) continue;
                string source = !string.IsNullOrWhiteSpace(r.Source) ? r.Source.Trim() : "Validation";
                string entry = $"{source}: {string.Join("|", maskTokens)}";
                if (!verdictParts.Contains(entry, StringComparer.Ordinal))
                    verdictParts.Add(entry);
            }
        }

        string result = string.Empty;
        if (unitParts.Count > 0)
            result += $" Per-unit validation [{string.Join("; ", unitParts)}].";
        if (verdictParts.Count > 0)
            result += $" Validation verdict [{string.Join("; ", verdictParts)}].";
        return result;
    }

    internal static string FormatHardFailure(GameActionCommandDto cmd, GameActionResultDto bridgeRes)
    {
        string detail = (bridgeRes.Message ?? string.Empty).Trim();
        if (detail.Length > 220) detail = detail[..217] + "...";
        string flags = bridgeRes.EngineFailureFlags is { Count: > 0 } &&
                       bridgeRes.EngineFailureFlags.Any(f => !string.IsNullOrWhiteSpace(f))
            ? $" Engine validation [{string.Join(", ", bridgeRes.EngineFailureFlags.Where(f => !string.IsNullOrWhiteSpace(f)))}]."
            : string.Empty;
        string validationDiag = FormatValidationDiagnostics(bridgeRes);
        return $"`{cmd.ActionType}` failed (`OrderResponse={bridgeRes.OrderResponse}`)" +
               (string.IsNullOrEmpty(detail) ? "." : $": {detail}") +
               flags + validationDiag;
    }
}
