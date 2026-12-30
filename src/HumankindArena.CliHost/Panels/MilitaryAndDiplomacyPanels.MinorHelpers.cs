using System.Text;
using HumankindArena.Contracts;

namespace HumankindArena.CliHost;

public static partial class EnginePanelInspector
{
    private static bool OwnSiegeRole(SiegeSummaryDto siege, EmpireCompleteHumanView? view)
    {
        if (view?.Meta == null || view.Meta.EmpireIndex < 0) return false;
        int viewer = view.Meta.EmpireIndex;
        return siege.BesiegerEmpireIndex!=siege.DefenderEmpireIndex &&
            (siege.ViewerRole==BattleActionPolicy.ViewerRoleBesieger && siege.BesiegerEmpireIndex==viewer ||
             siege.ViewerRole==BattleActionPolicy.ViewerRoleDefender && siege.DefenderEmpireIndex==viewer);
    }

    public static string FormatCurrentSiegeOptions(SiegeSummaryDto siege, EmpireCompleteHumanView? view)
    {
        if (!OwnSiegeRole(siege,view) || siege.BattleGuid==0) return "No own siege command identified.";
        var battle = view!.Military.ActiveBattles.FirstOrDefault(b=>b?.BattleGuid==siege.BattleGuid);
        if (battle?.BattleState == BattleActionPolicy.StateSiegeContinued)
            return "SiegeContinued. No further siege input in this phase.";
        var decision=EvaluateLiveSiegeDecision(siege,view);
        var actions=decision.AllowedSiegeCommands;
        string wait=string.Empty;
        if (decision.ViewerIsParticipant && battle?.BattleState==BattlePhase.StateSiege &&
            ActionAvailabilityEvaluator.SupportsBridgeVersion(view,0,6,20))
        {
            if (battle.ViewerTurn.WantsToContinueSiege==true)
                wait="Your continuation is recorded. No further order is needed to wait.";
            else if (siege.WaitingForBesiegerFirstAction==false)
                wait="The first siege action window is closed. Waiting requires no order.";
            else if (!actions.Contains(BattleActionPolicy.SiegeCommandContinue))
                wait="No continuation order is confirmed. Waiting here requires no order.";
        }
        if (actions.Count>0)
            return $"Options via `siege_command(battleId=\"{siege.BattleGuid}\", action=<{string.Join("|",actions)}>)`."+
                (wait.Length>0?" "+wait:"");
        if (wait.Length>0)return wait;
        if (battle!=null && !battle.IsFinished && battle.BattleState!=BattleActionPolicy.StateSiege)
            return $"Battle phase `{battle.BattleState}`. Check `view_panel(tab=\"military\", targetId=\"battle:{battle.BattleGuid}\")`.";
        if (battle?.BattleState==BattleActionPolicy.StateSiege &&
            siege.ViewerRole==BattleActionPolicy.ViewerRoleDefender && siege.WaitingForBesiegerFirstAction==true)
            return "Waiting for the besieger's first action. No current siege input.";
        return "No siege action confirmed for your seat. Check the military panel.";
    }

    // SR-23r2 (E28): Separate optional siege commands, required decisions, and tactical unit input
    // without fabricating hard locks or disclosing participant flags to third-party viewers.
    public static string FormatSiegeControlBreakdown(SiegeSummaryDto siege, BattleCompleteState? battle, EmpireCompleteHumanView? view)
    {
        if (!OwnSiegeRole(siege, view) || siege.BattleGuid == 0 || siege.SiegeDataStale)
            return string.Empty;
        var decision = EvaluateLiveSiegeDecision(siege, view!);
        var actions = decision.AllowedSiegeCommands;
        string optionalLine = actions.Count > 0
            ? $"- Optional siege action: `siege_command(battleId=\"{siege.BattleGuid}\", action=<{string.Join("|", actions)}>)`"
            : "- Optional siege action: none available (check siege state/validators).";
        string phase = battle != null ? BattleActionPolicy.NormalizeStateName(battle.BattleState) : (siege.SiegeState ?? BattleActionPolicy.StateSiege);
        string requiredLine;
        if (battle?.BattleState == BattleActionPolicy.StateSiegeContinued)
            requiredLine = "- Required decision: none (SiegeContinued; no further siege input in this phase).";
        else if (battle?.ViewerTurn?.WantsToContinueSiege == true)
            requiredLine = "- Required decision: none (continuation recorded; waiting requires no order).";
        else if (siege.WaitingForBesiegerFirstAction == false)
            requiredLine = "- Required decision: none (first siege action window is closed; waiting requires no order).";
        else if (siege.ViewerRole == BattleActionPolicy.ViewerRoleDefender && siege.WaitingForBesiegerFirstAction == true)
            requiredLine = "- Required decision: none (waiting for besieger's first action).";
        else if (actions.Count > 0)
            requiredLine = "- Required decision: choose one allowed `siege_command` only if you want to act now; otherwise check `end_turn` blockers.";
        else
            requiredLine = "- Required decision: unknown (refresh military panel).";
        string unitInputLine = battle != null && TacticalRules.IsOurPhase(battle, view!.Meta.EmpireIndex)
            ? "- Tactical unit input: active (use `battle_command`)."
            : $"- Tactical unit input: inactive (phase={phase}; tactical unit orders unlock only after Assault/Sortie enters Deployment/ContenderRound).";
        return string.Join("\n", optionalLine, requiredLine, unitInputLine);
    }

    public static bool IsSiegeWaitingBattleState(string? battleState)
    {
        return string.Equals(battleState, BattleActionPolicy.StateSiege, StringComparison.OrdinalIgnoreCase) ||
               string.Equals(battleState, BattleActionPolicy.StateSiegeContinued, StringComparison.OrdinalIgnoreCase);
    }

    public static bool IsRelationAtWar(MajorDiplomaticRelationDto? r) =>
        r != null && (r.IsAtWar==true || string.Equals(r.DiplomaticState, "War", StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// Patrol #120 (FB#127): In HUMANKIND 1.31 IL (<c>DiplomaticCrisisPanel_CrisisGroup.RefreshActions</c> &amp;
    /// <c>DiplomaticRelationHelper.ExecuteAction</c>), winner-side Forced Surrender uses
    /// <c>AllowToForceOtherToSurrender</c> (enum 37) + <c>DeclareSurrender</c> (enum 3), whereas
    /// <c>StartToFillSurrenderProposition</c> (30) + <c>ProposeToSurrender</c> (32) is LOSER-side voluntary surrender
    /// (<c>initiatorIsWinner=false</c>). Bridge v0.6.3 still blacklists <c>AllowToForceOtherToSurrender</c> until v0.6.4;
    /// surface this factually when the engine has already unlocked Force Surrender (<c>TheirWarSupport==0</c>) so the
    /// winning empire neither misreads white peace (<c>ProposeEndWarTreaty</c>) nor accidentally self-surrenders.
    /// </summary>
    public static string FormatBridgeV063ForceSurrenderStatusLine(
        EmpireCompleteHumanView? view,
        MajorDiplomaticRelationDto? r,
        string prefix = "- ")
    {
        if (view == null || r == null || !IsRelationAtWar(r) || IsLinkedConflict(r)) return string.Empty;
        if (LiveSocietyReadout.Current(view) && new SurrenderSelection{Op="force",Other=r.OtherEmpireIndex}.Check(view)!=null)return "";
        bool engineUnlocked = r.AvailableActions.Any(a =>
            a.IsAvailable && a.Action.Equals("AllowToForceOtherToSurrender", StringComparison.OrdinalIgnoreCase));
        if (!engineUnlocked) return string.Empty;
        int selfIdx = view.Meta.EmpireIndex;
        if (view.Diplomacy?.SurrenderPropositions == null) return string.Empty;
        bool hasActiveProp = view.Diplomacy.SurrenderPropositions.Any(sp =>
            ActionAvailabilityEvaluator.IsAllocatedSurrenderProposition(sp) &&
            ((sp.WinnerEmpireIndex == selfIdx && sp.LoserEmpireIndex == r.OtherEmpireIndex) ||
             (sp.LoserEmpireIndex == selfIdx && sp.WinnerEmpireIndex == r.OtherEmpireIndex)));
        if (hasActiveProp) return string.Empty;
        if (ActionAvailabilityEvaluator.SupportsBridgeVersion(view, 0, 6, 4))
        {
            if (ActionAvailabilityEvaluator.SupportsBridgeVersion(view,0,6,16))
            {
                string vassalCost = r.SubmissionCostExact is decimal sc ? $", VassalizeCost=`{sc.ToString("G29", System.Globalization.CultureInfo.InvariantCulture)}`" : string.Empty;
                return $"{prefix}**[FORCE SURRENDER READY (Winner-Side)]** E{r.OtherEmpireIndex}, War Support=`{OtherSupport(r)}`, MyWarScore=`{OwnScore(r)}`{vassalCost}. "+
                    $"Terms are bounded by current WarScore (0/no eligible terms yields white peace only). Open a private draft via `surrender_terms(empireId={r.OtherEmpireIndex},op=\"force\",submit=false)`. Review the terms in diplomacy before editing or submitting.";
            }
            return $"{prefix}**[FORCE SURRENDER READY (Winner-Side)]** E{r.OtherEmpireIndex}, War Support=`{OtherSupport(r)}`, MyWarScore=`{OwnScore(r)}`. Review `surrender_terms(op=\"force\")` and the visible terms in diplomacy.";
        }
        return $"{prefix}**[Force Surrender Engine-Unlocked — Bridge v0.6.3 Limitation]**: Empire #{r.OtherEmpireIndex}'s War Support is `{r.TheirWarSupport}` (`MyWarScore={r.MyWarScore}`), unlocking HUMANKIND's winner-side Force Surrender (`AllowToForceOtherToSurrender` + `DeclareSurrender`), which is currently blocked in Bridge `v0.6.3` (queued for `v0.6.4`). On `v0.6.3`: (1) `ProposeEndWarTreaty` is WHITE PEACE ONLY (liberates occupied cities back to Empire #{r.OtherEmpireIndex}); (2) `surrender_terms(op=\"propose\")` is LOSER-SIDE voluntary surrender only (`StartToFillSurrenderProposition` — do NOT call as winner); (3) total military elimination (capturing all remaining cities + armies) or accepting a voluntary surrender offer submitted by Empire #{r.OtherEmpireIndex} are the available war-resolution paths.";
    }

    /// <summary>
    /// Patrol #119 (FB#125): True when <paramref name="viewerEmpireIndex"/> is a participant of
    /// <paramref name="battle"/> and the engine already recorded <c>Battle.ConfirmationReadyByEmpire[viewer] == true</c>
    /// (either from an earlier <c>confirm</c> or because Bridge v0.6.3 <c>manage_siege(assault/sortie)</c> auto-confirmed).
    /// </summary>
    public static bool IsViewerBattleConfirmationReady(BattleCompleteState? battle, int viewerEmpireIndex)
    {
        if (battle == null || viewerEmpireIndex < 0) return false;
        return TacticalGuard.Confirmation(battle,viewerEmpireIndex)==true;
    }

    /// <summary>
    /// Patrol #119 (FB#125): Canonical bridge-safe battle decision evaluator wrapping <see cref="BattleActionPolicy.Evaluate"/>.
    /// Per HUMANKIND IL (<c>DepartmentOfBattles.ValidateOrderBattleConfirmation</c>), <c>OrderBattleConfirmation</c>
    /// returns <c>Invalid</c> whenever <c>ConfirmationReadyByEmpire[viewer]</c> is already <c>true</c> (including
    /// immediately after <c>siege_command(action="assault"|"sortie")</c>, where Bridge v0.6.3 auto-confirms the launcher).
    /// Current snapshots never recommend a second preference after the viewer has confirmed.
    /// </summary>
    public static BattleActionDecision EvaluateLiveBattleDecision(
        BattleCompleteState? battle,
        int viewerEmpireIndex,
        bool siegeCommandAvailable)
    {
        var decision = BattleActionPolicy.Evaluate(battle!, viewerEmpireIndex, siegeCommandAvailable);
        if (battle != null &&
            !decision.IsFinished &&
            string.Equals(decision.BattleState, BattleActionPolicy.StateConfirmation, StringComparison.Ordinal) &&
            IsViewerBattleConfirmationReady(battle, viewerEmpireIndex))
        {
            decision.AllowedBattleCommands.RemoveAll(a =>
                string.Equals(a, BattleActionPolicy.BattleCommandConfirm, StringComparison.OrdinalIgnoreCase));
            decision.DisallowedBattleCommandReasons[BattleActionPolicy.BattleCommandConfirm] = "AlreadyConfirmed";
            decision.ReasonTag = "ViewerAlreadyConfirmed";
            decision.RecommendedAction = battle.ViewerTurn != null ? "" : decision.AllowedBattleCommands.Any(a =>
                    string.Equals(a, BattleActionPolicy.BattleCommandInstant, StringComparison.OrdinalIgnoreCase))
                ? BattleActionPolicy.BattleCommandInstant
                : (decision.AllowedBattleCommands.Count > 0 ? decision.AllowedBattleCommands[0] : string.Empty);
        }
        return decision;
    }

    /// <summary>
    /// Patrol #117 (FB#115/#116): True ONLY when <paramref name="army"/> is genuinely executing a non-Idle overtime
    /// action (e.g. <c>State=="Ransacking"</c> or present in <c>ActiveRansacks</c>). Bridge v0.6.3 reads stale residual
    /// <c>ActionOverTimeInfo.RemainingTurns</c> even after an army returns to <c>State=="Idle"</c> — never treat an
    /// <c>Idle</c> army with stale overtime counts as busy!
    /// </summary>
    public static bool IsArmyBusyWithActiveOvertimeAction(ArmyCompleteState? army, EmpireCompleteHumanView? view)
    {
        if (army == null) return false;
        string st = (army.State ?? string.Empty).Trim();
        if (st.Equals("Idle", StringComparison.OrdinalIgnoreCase) || st.Equals("None", StringComparison.OrdinalIgnoreCase))
            return false;
        if (st.Length > 0)
            return true;
        return view?.Military?.ActiveRansacks?.Any(r => r != null && r.ArmyGuid == army.ArmyGuid && r.RemainingTurns > 0) == true;
    }

    /// <summary>
    /// Patrol #117 (FB#118): Concise IL-verified explanation (<c>ConstructibleHelper.CheckPrerequisitesFor</c>) when
    /// a City's queue rows carry <c>ConstructionInsideBattle</c> because its Main Plaza or target hex overlaps an
    /// active Battle/Siege Arena (even when a neighboring City is the besieged settlement).
    /// </summary>
    public static string FormatQueueConstructionInsideBattleBanner(SettlementCompleteState? city, EmpireCompleteHumanView? view)
    {
        if (city?.ConstructionQueue == null || city.ConstructionQueue.Count == 0) return string.Empty;
        bool hasInsideBattle = city.ConstructionQueue.Any(q =>
            q != null && !string.IsNullOrWhiteSpace(q.FailureFlags) &&
            q.FailureFlags.Contains("ConstructionInsideBattle", StringComparison.OrdinalIgnoreCase));
        if (!hasInsideBattle) return string.Empty;

        var blockedTiles = city.ConstructionQueue
            .Where(q => q != null && !string.IsNullOrWhiteSpace(q.FailureFlags) &&
                        q.FailureFlags.Contains("ConstructionInsideBattle", StringComparison.OrdinalIgnoreCase) &&
                        q.TargetTileIndex >= 0)
            .Select(q => q.TargetTileIndex)
            .ToHashSet();
        var liveBattles = view?.Military?.ActiveBattles?.Where(b => b != null && !b.IsFinished && b.BattleGuid != 0UL)
            .OrderBy(b => b.BattleGuid).ToList()
            ?? new List<BattleCompleteState>();
        var matchedBattles = liveBattles
            .Where(b => b.ViewerTurn?.VisibleArenaTiles != null &&
                        b.ViewerTurn.VisibleArenaTiles.Any(t => t == city.TileIndex || blockedTiles.Contains(t)))
            .ToList();
        string FormatBattle(BattleCompleteState b)
        {
            string arenaTag = b.ArenaSize >= 0 ? $", ArenaSize={b.ArenaSize}" : string.Empty;
            return $"`battleId={b.BattleGuid}` ({(string.IsNullOrWhiteSpace(b.BattleType) ? "Unknown" : b.BattleType)} @ ({b.BattleColumn},{b.BattleRow}){arenaTag})";
        }
        bool selfBesieged = city.ActiveSiege != null && !IsBridgeV063ZombieSiege(city.ActiveSiege, view);
        string scopeNote = selfBesieged
            ? "this settlement is under active Siege (`SettlementBesieged` + `ConstructionInsideBattle`)"
            : matchedBattles.Count > 0
                ? $"this City is NOT directly besieged, but its Main Plaza or queued tile lies inside overlapping {string.Join("; ", matchedBattles.Take(2).Select(FormatBattle))}"
                : "this City reports native queue flag ConstructionInsideBattle (no visible battle arena overlap confirmed in your current view)";
        string staleNote = liveBattles.Count == 0 && !selfBesieged
            ? " Note: no active battle remains in your live military roster; refresh the city view after the current frame updates."
            : string.Empty;
        return $"- **[Queue Paused — `ConstructionInsideBattle`]**: Per HUMANKIND engine rules (`ConstructibleHelper.CheckPrerequisitesFor`), {scopeNote} — Industry accrual and buyouts on blocked rows pause until that battle/siege clears (`InvestedProduction` is preserved; displayed per-row ETAs and Buyout prices reflect normal unblocked rates once combat ends).{staleNote}";
    }

    /// <summary>
    /// Mutually exclusive, FoW-safe counts of own coastal/water armies using only viewer-explored tiles,
    /// <c>ArmyCompleteState.IsOnWater</c>, and <c>UnitCompleteState.IsEmbarked</c> (no hidden
    /// <c>TerritoryCompleteState.IsCoastal</c>):
    /// (1) any army with &gt;=1 embarked unit -> <see cref="EmbarkedCount"/>;
    /// (2) else any army with <c>IsOnWater</c> (or on an explored coastal-water tile) -> <see cref="NavalVesselCount"/>;
    /// (3) else any land army adjacent to an explored water tile -> <see cref="CoastalLandCount"/>.
    /// </summary>
    internal readonly struct CoastalWaterArmyCounts
    {
        public CoastalWaterArmyCounts(int embarkedCount, int navalVesselCount, int coastalLandCount)
        {
            EmbarkedCount = embarkedCount;
            NavalVesselCount = navalVesselCount;
            CoastalLandCount = coastalLandCount;
        }

        public int EmbarkedCount { get; }
        public int NavalVesselCount { get; }
        public int CoastalLandCount { get; }
        public int Total => EmbarkedCount + NavalVesselCount + CoastalLandCount;
    }

    private static CoastalWaterArmyCounts CountCoastalOrWaterArmies(List<ArmyCompleteState>? ownArmies, List<HexTileCompleteState>? explored)
    {
        if (ownArmies == null || ownArmies.Count == 0) return default;
        var tiles = new Dictionary<int, HexTileCompleteState>();
        var water = new HashSet<int>();
        if (explored != null)
            foreach (var h in explored)
                if (h != null) { tiles[h.TileIndex] = h; if (h.IsWater) water.Add(h.TileIndex); }
        int embarked = 0, naval = 0, coastalLand = 0;
        foreach (var a in ownArmies)
        {
            if (a == null) continue;
            if (a.Units?.Any(u => u != null && u.IsEmbarked) == true)
                embarked++;
            else if (a.IsOnWater ||
                     (tiles.TryGetValue(a.TileIndex, out var waterTile) && waterTile.IsWater &&
                      (waterTile.MovementType == "ShallowWater" || waterTile.TerrainType == "TerrainType_CoastalWater")))
                naval++;
            else if (tiles.TryGetValue(a.TileIndex, out var landTile) &&
                     landTile.Neighbors?.Any(n => n != null && water.Contains(n.TileIndex)) == true)
                coastalLand++;
        }
        return new CoastalWaterArmyCounts(embarked, naval, coastalLand);
    }

    private static string FormatGrievanceExtendedTags(GrievanceDto g)
    {
        var tags = new List<string>(5);
        tags.Add($"GainValid=`{g.IsCurrentlyValid?.ToString() ?? "unknown"}`");
        if (g.ObsoleteGainExact is decimal obs) tags.Add($"ObsoleteGain=`{obs.ToString("G29", System.Globalization.CultureInfo.InvariantCulture)}` Money (expiry/obsolescence figure; distinct from active renounce payout)");
        if (g.OriginalOffenderEmpireIndex is int oOff && oOff != g.OffenderEmpireIndex) tags.Add($"OrigOffender=E{oOff}");
        if (g.OriginalVictimEmpireIndex is int oVic && oVic != g.AggrievedEmpireIndex) tags.Add($"OrigVictim=E{oVic}");
        if (g.Column is int col && g.Row is int row) tags.Add($"Loc=({col},{row})");
        return tags.Count > 0 ? ", " + string.Join(", ", tags) : string.Empty;
    }
}
