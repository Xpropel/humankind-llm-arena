using System.Globalization;
using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator.Tools;

public sealed partial class SimulationOrderToolHandler
{
    private static (bool VerifiedOk, string Feedback)? TryVerifyMilitaryMaintenanceOrDisbandDiff(
        int empireIndex,
        GameActionResultDto bridgeRes,
        EmpireCompleteHumanView before,
        EmpireCompleteHumanView after,
        Dictionary<string, string> p,
        string act)
    {
        switch (act)
        {
            case "manage_siege":
            {
                if (!ulong.TryParse(p.GetValueOrDefault("battleGuid"), out ulong bGuid) || bGuid == 0 ||
                    !bridgeRes.Succeeded || IsTimeoutResult(bridgeRes) ||
                    before.Military?.ActiveBattles == null || after.Military?.ActiveBattles == null)
                    return null;
                string dec = (p.GetValueOrDefault("decision") ?? "").ToLowerInvariant();
                var bBattle = before.Military.ActiveBattles.FirstOrDefault(b => b != null && b.BattleGuid == bGuid);
                var aBattle = after.Military.ActiveBattles.FirstOrDefault(b => b != null && b.BattleGuid == bGuid);
                var bSiege = before.Military.ActiveSieges?.FirstOrDefault(s => s != null && s.BattleGuid == bGuid);
                var aSiege = after.Military.ActiveSieges?.FirstOrDefault(s => s != null && s.BattleGuid == bGuid);
                if (bBattle == null && bSiege == null)
                    return null;
                if (aBattle == null || aBattle.IsFinished)
                {
                    string bGuidStr = bGuid.ToString(CultureInfo.InvariantCulture);
                    bool hasRetainedResult = after.Military.RetainedBattleResults?.Any(r =>
                        r != null && r.BattleGuid == bGuid && r.ViewerEmpireIndex == empireIndex) == true;
                    bool hasAftermath = after.EventsAndNotifications?.RecentNotifications?.Any(n =>
                        n != null &&
                        (n.Category.Contains("BattleAftermath", StringComparison.OrdinalIgnoreCase) ||
                         n.DataType.Contains("BattleAftermath", StringComparison.OrdinalIgnoreCase)) &&
                        n.Fields.TryGetValue("BattleGUID", out string? nbg) &&
                        string.Equals(nbg, bGuidStr, StringComparison.OrdinalIgnoreCase)) == true;
                    if (!hasRetainedResult && !hasAftermath)
                        return null;
                    return (true, $"Siege `{bGuid}` (`{dec}`) closed with recorded battle outcome. Check the military panel for the report.");
                }
                bool stateChanged = bBattle != null &&
                    !string.Equals(aBattle.BattleState, bBattle.BattleState, StringComparison.OrdinalIgnoreCase);
                bool siegeStateChanged = bSiege != null && aSiege != null &&
                    !string.Equals(aSiege.SiegeState, bSiege.SiegeState, StringComparison.OrdinalIgnoreCase);
                bool continueConfirmed = dec == "continue" &&
                    ((bSiege?.WaitingForBesiegerFirstAction == true && aSiege?.WaitingForBesiegerFirstAction == false) ||
                     (bBattle?.ViewerTurn?.WantsToContinueSiege != true && aBattle.ViewerTurn?.WantsToContinueSiege == true) ||
                     siegeStateChanged);
                bool assaultOrSortieTransition = dec is "assault" or "sortie" && (stateChanged || siegeStateChanged);
                if (continueConfirmed || assaultOrSortieTransition || stateChanged)
                {
                    return (true, $"Siege `{bGuid}` (`{dec}`) transitioned to `State={aBattle.BattleState}`. " +
                        EnginePanelInspector.FormatBattleCommandRoutingHint(aBattle, after));
                }
                return null;
            }

            case "cancel_army_action":
            {
                ulong.TryParse(p.GetValueOrDefault("armyGuid"), out ulong aGuid);
                var aArmy = after.Military.OwnArmies.FirstOrDefault(a => a.ArmyGuid == aGuid);
                bool stillBusy = aArmy != null && EnginePanelInspector.IsArmyBusyWithActiveOvertimeAction(aArmy, after);
                if (!stillBusy)
                {
                    string mpRem=aArmy==null?"Unknown":EnginePanelInspector.FormatArmyMpDisplay(EnginePanelInspector.RemainingMovement(aArmy),aArmy.MovementSpeed);
                    return (true, $"Canceled overtime action on Army `{aGuid}` (live State=`{aArmy?.State ?? "Unknown"}`, MP={mpRem}).");
                }
                return (false, $"Overtime action on Army `{aGuid}` is still active (`State={aArmy?.State}`, Remaining=`{aArmy?.OvertimeRemainingTurns}t`).");
            }

            case "toggle_auto_explore":
            {
                ulong.TryParse(p.GetValueOrDefault("armyGuid"), out ulong aGuid);
                if (!bool.TryParse(p.GetValueOrDefault("enabled"), out bool requestedEnabled))
                    return (false, $"Missing or invalid `enabled` boolean for `toggle_auto_explore` on Army `{aGuid}`.");
                var bArmy = before.Military.OwnArmies.FirstOrDefault(a => a.ArmyGuid == aGuid);
                var aArmy = after.Military.OwnArmies.FirstOrDefault(a => a.ArmyGuid == aGuid);
                if (aArmy == null)
                    return (false, $"AutoExplore update could not be verified: Army `{aGuid}` was not found in the fresh snapshot.");
                if (PlayerViewBoundary.SupportsLiveOrders(before.Meta.BridgeVersion))
                {
                    if (bArmy == null)
                        return (false, $"AutoExplore update could not be verified: Army `{aGuid}` was not found in the pre-order snapshot.");
                    if (after.Meta.SandboxFrame <= before.Meta.SandboxFrame || after.UnavailableSections.Count != 0)
                        return (false, $"Fresh simulation frame not yet observed for `toggle_auto_explore` on Army `{aGuid}`.");
                }
                if (aArmy.IsAutoExplore != requestedEnabled)
                    return (false, $"AutoExplore on Army `{aGuid}` remained `{aArmy.IsAutoExplore?.ToString() ?? "Unknown"}` (requested `{requestedEnabled}`).");

                string frontierWarn = string.Empty;
                if (aArmy.IsAutoExplore==true && after.Map.ExploredHexTiles != null && after.Map.ExploredHexTiles.Count > 0)
                {
                    var (landF, coastalF, deepF) = LiveMapDatabase.CountExploredFrontiersByTerrain(after, aArmy);
                    if (landF == 0 && (coastalF + deepF) == 0)
                    {
                        frontierWarn = " Note: Your explored map currently has `0` remaining unexplored frontier gateways.";
                    }
                    else if (landF == 0 && aArmy.CanLostAtSea)
                    {
                        frontierWarn = $" **WARNING [ZeroLandFrontiers_CanLostAtSea]**: Your explored map currently has `0` walkable Land frontiers (remaining explored frontier gateways: `CoastalWater={coastalF}`, `DeepWaterOcean={deepF}`). Army `{aGuid}` has `CanLostAtSea=True` (check current hull or transport in the military panel) — auto-explore may embark onto water and risk `LostAtSea` DeepWater attrition if routed across ocean; call `auto_explore(armyId=\"{aGuid}\", enabled=false)` to disable.";
                    }
                }
                string transition="";
                if(ActionAvailabilityEvaluator.SupportsBridgeVersion(before,0,6,20) &&
                    bArmy?.IsAutoExplore is bool oldSetting && aArmy.IsAutoExplore is bool newSetting && oldSetting!=newSetting)
                {
                    string position=bArmy.TileIndex==aArmy.TileIndex
                        ?"No displacement observed between these readings."
                        :$"Previously at ({bArmy.Column},{bArmy.Row}).";
                    transition=$" Setting {oldSetting} -> {newSetting} (F{before.Meta.SandboxFrame} -> F{after.Meta.SandboxFrame}). "+
                        position+" This confirms the setting only. Check movement separately.";
                }
                return (true, $"Army `{aGuid}` AutoExplore=`{aArmy.IsAutoExplore}` @ `({aArmy.Column},{aArmy.Row})` Terr#{aArmy.TerritoryIndex}.{transition}{frontierWarn}");
            }


            case "upgrade_units":
            {
                ulong.TryParse(p.GetValueOrDefault("entityGuid"), out ulong aGuid);
                var bArmy = before.Military.OwnArmies.FirstOrDefault(a => a.ArmyGuid == aGuid);
                var aArmy = after.Military.OwnArmies.FirstOrDefault(a => a.ArmyGuid == aGuid);
                if (bArmy == null && aArmy == null)
                {
                    var bSq = before.Military.OwnSquadrons.FirstOrDefault(s => s.SquadronGuid == aGuid && s.OwnerEmpireIndex == before.Meta.EmpireIndex);
                    var aSq = after.Military.OwnSquadrons.FirstOrDefault(s => s.SquadronGuid == aGuid && s.OwnerEmpireIndex == after.Meta.EmpireIndex);
                    if (bSq != null || aSq != null)
                    {
                        bool sqSelectionValid = !p.TryGetValue("unitGuids", out string? sqUnitCsv) || string.IsNullOrWhiteSpace(sqUnitCsv) ||
                            (bSq != null && aSq != null && FieldOperationRules.TryUnits(sqUnitCsv, out var sqIds) &&
                             sqIds.All(uid => bSq.Units.Count(u => u?.UnitGuid == uid) == 1 && aSq.Units.Count(u => u?.UnitGuid == uid) == 1));
                        bool sqDefChanged = bSq != null && aSq != null && bSq.Units != null && aSq.Units != null &&
                            bSq.Units.Any(bu => bu?.UnitGuid is ulong uid && uid > 0 &&
                                aSq.Units.FirstOrDefault(au => au?.UnitGuid == uid) is { } au &&
                                !string.IsNullOrEmpty(bu.DefinitionName) && !string.IsNullOrEmpty(au.DefinitionName) &&
                                !string.Equals(bu.DefinitionName, au.DefinitionName, StringComparison.OrdinalIgnoreCase));
                        if (sqSelectionValid && sqDefChanged)
                        {
                            string sqSummary = aSq?.Units != null
                                ? string.Join(", ", aSq.Units.Select(u => $"{u.UnitGuid}:{u.DefinitionName}(Str={ViewerUnitFacts.Measure(u.CombatStrengthExact,u.CombatStrength)})"))
                                : "";
                            return (true, $"Upgraded unit(s) in Squadron `{aGuid}`! Treasury=`{before.Economy.MoneyStock:F1} -> {after.Economy.MoneyStock:F1}`, Units=[{sqSummary}].");
                        }
                        string sqFlags = aSq?.Units != null
                            ? string.Join(", ", aSq.Units.Select(u => $"{u.UnitGuid}:{u.DefinitionName}[CanUpgradeNow={u.CanUpgradeNow},Cost={ViewerUnitFacts.Measure(u.UpgradeCostExact,u.UpgradeCost)}]"))
                            : "";
                        return (false, $"Unit upgrade on Squadron `{aGuid}` was rejected by Sandbox (`Treasury={after.Economy.MoneyStock:F1}`, `Units=[{sqFlags}]` — verify own squadron is unlocked, inside friendly upgrade-right jurisdiction, has `CanUpgradeNow=True`, sufficient Money, and required Strategic Resources).");
                    }
                }
                bool armySelectionValid = !p.TryGetValue("unitGuids", out string? armyUnitCsv) || string.IsNullOrWhiteSpace(armyUnitCsv) ||
                    (bArmy != null && aArmy != null && FieldOperationRules.TryUnits(armyUnitCsv, out var armyIds) &&
                     armyIds.All(uid => bArmy.Units.Count(u => u?.UnitGuid == uid) == 1 && aArmy.Units.Count(u => u?.UnitGuid == uid) == 1));
                bool unitDefChanged = bArmy != null && aArmy != null &&
                    bArmy.OwnerEmpireIndex == empireIndex && aArmy.OwnerEmpireIndex == empireIndex &&
                    bArmy.Units != null && aArmy.Units != null &&
                    bArmy.Units.Any(bu => bu?.UnitGuid is ulong uid && uid > 0 &&
                        aArmy.Units.FirstOrDefault(au => au?.UnitGuid == uid) is { } au &&
                        !string.IsNullOrEmpty(bu.DefinitionName) && !string.IsNullOrEmpty(au.DefinitionName) &&
                        !string.Equals(bu.DefinitionName, au.DefinitionName, StringComparison.OrdinalIgnoreCase));
                if (armySelectionValid && unitDefChanged)
                {
                    string uSummary = aArmy?.Units != null
                        ? string.Join(", ", aArmy.Units.Select(u =>
                            u.IsEmbarked && u.LandCombatStrength > 0.1f
                                ? $"{u.UnitGuid}:{u.DefinitionName}(Str={ViewerUnitFacts.Measure(u.CombatStrengthExact,u.CombatStrength)}[EMBARKED Transport; LandStr={ViewerUnitFacts.Measure(u.LandCombatStrengthExact,u.LandCombatStrength)}, LandMP={ViewerUnitFacts.Number(u.LandSpeed)}, SeaMP={ViewerUnitFacts.Number(u.NavalSpeed)}])"
                                : $"{u.UnitGuid}:{u.DefinitionName}(Str={ViewerUnitFacts.Measure(u.CombatStrengthExact,u.CombatStrength)})"))
                        : "";
                    string embarkedNote = string.Empty;
                    if (aArmy?.Units != null && aArmy.Units.Any(u => u.IsEmbarked))
                    {
                        var bLandStr=ViewerUnitFacts.LandStrength(bArmy);
                        var aLandStr=ViewerUnitFacts.LandStrength(aArmy);
                        var bUpkeep=ViewerUnitFacts.Measure(bArmy?.UpkeepExact,bArmy?.Upkeep);
                        embarkedNote = $" [EMBARKED at sea: LandStr=`{bLandStr} -> {aLandStr}`, Upkeep=`{bUpkeep} -> {ViewerUnitFacts.Measure(aArmy.UpkeepExact,aArmy.Upkeep)}/t`; active at-sea Str=`{ViewerUnitFacts.Measure(aArmy.CombatStrengthExact,aArmy.CombatStrength)}` & SeaMP=`{ViewerUnitFacts.Number(aArmy.MovementSpeed)}` reflect the Naval Transport until disembarking onto Land]";
                    }
                    return (true, $"Upgraded unit(s) in Army `{aGuid}`! Treasury=`{before.Economy.MoneyStock:F1} -> {after.Economy.MoneyStock:F1}`, Units=[{uSummary}].{embarkedNote}");
                }
                var armyTerr = aArmy != null
                    ? after.Map.ExploredTerritories.FirstOrDefault(t => t.TerritoryIndex == aArmy.TerritoryIndex)
                    : null;
                string terrStat = armyTerr != null
                    ? $"Terr#{armyTerr.TerritoryIndex}(Owner={MapIdentity.Owner(armyTerr, compact:true)}, Status={MapIdentity.Status(armyTerr)}, OwnedByCity={armyTerr.IsOwnedByCity?.ToString() ?? "Unknown"})"
                    : $"Terr#{aArmy?.TerritoryIndex}";
                string unitFlags = aArmy?.Units != null
                    ? string.Join(", ", aArmy.Units.Select(u => $"{u.UnitGuid}:{u.DefinitionName}[CanUpgradeNow={u.CanUpgradeNow},Cost={ViewerUnitFacts.Measure(u.UpgradeCostExact,u.UpgradeCost)}]"))
                    : "";
                return (false, $"Unit upgrade on Army `{aGuid}` was rejected by Sandbox (`Location={terrStat}`, `Treasury={after.Economy.MoneyStock:F1}`, `Units=[{unitFlags}]` — note: in HUMANKIND, unit upgrades require standing inside your own **City** jurisdiction [`Status=City` or attached territory, NOT an unattached standalone Outpost `Camp`], `CanUpgradeNow=True`, sufficient Money, and required Strategic Resource access).");
            }

            case "heal_units":
            {
                ulong.TryParse(p.GetValueOrDefault("entityGuid"), out ulong aGuid);
                var bArmy = before.Military.OwnArmies.FirstOrDefault(a => a.ArmyGuid == aGuid);
                var aArmy = after.Military.OwnArmies.FirstOrDefault(a => a.ArmyGuid == aGuid);
                if (bArmy == null && aArmy == null)
                {
                    var bSq = before.Military.OwnSquadrons.FirstOrDefault(s => s.SquadronGuid == aGuid && s.OwnerEmpireIndex == before.Meta.EmpireIndex);
                    var aSq = after.Military.OwnSquadrons.FirstOrDefault(s => s.SquadronGuid == aGuid && s.OwnerEmpireIndex == after.Meta.EmpireIndex);
                    if (bSq != null || aSq != null)
                    {
                        bool sqSelectionValid = !p.TryGetValue("unitGuids", out string? sqUnitCsv) || string.IsNullOrWhiteSpace(sqUnitCsv) ||
                            (bSq != null && aSq != null && FieldOperationRules.TryUnits(sqUnitCsv, out var sqIds) &&
                             sqIds.All(uid => bSq.Units.Count(u => u?.UnitGuid == uid) == 1 && aSq.Units.Count(u => u?.UnitGuid == uid) == 1));
                        bool sqUnitHealed = bSq != null && aSq != null &&
                            bSq.Units.Any(bu => bu?.UnitGuid is ulong uid && uid > 0 &&
                                bu.HealthRatio.HasValue &&
                                aSq.Units.FirstOrDefault(au => au?.UnitGuid == uid) is { } au &&
                                au.HealthRatio.HasValue &&
                                au.HealthRatio.Value > bu.HealthRatio.Value);
                        bool sqHealed = sqSelectionValid && bSq != null && aSq != null &&
                            bSq.OwnerEmpireIndex == empireIndex && aSq.OwnerEmpireIndex == empireIndex &&
                            (sqUnitHealed || (bSq.HealthRatio.HasValue && aSq.HealthRatio.HasValue && aSq.HealthRatio.Value > bSq.HealthRatio.Value));
                        if (sqHealed)
                        {
                            return (true, $"Healed Squadron `{aGuid}`! HP=`{ViewerUnitFacts.Number(bSq?.HealthRatio*100f)}% -> {ViewerUnitFacts.Number(aSq?.HealthRatio*100f)}%`, Treasury=`{before.Economy.MoneyStock:F1} -> {after.Economy.MoneyStock:F1}`.");
                        }
                        return (false, $"Healing Squadron `{aGuid}` was rejected by Sandbox (Squadron must be unlocked, stationed inside friendly heal-right territory, have `< 100%` HP, and have sufficient Money).");
                    }
                }
                bool armySelectionValid = !p.TryGetValue("unitGuids", out string? armyUnitCsv) || string.IsNullOrWhiteSpace(armyUnitCsv) ||
                    (bArmy != null && aArmy != null && FieldOperationRules.TryUnits(armyUnitCsv, out var armyIds) &&
                     armyIds.All(uid => bArmy.Units.Count(u => u?.UnitGuid == uid) == 1 && aArmy.Units.Count(u => u?.UnitGuid == uid) == 1));
                bool armyUnitHealed = bArmy != null && aArmy != null &&
                    bArmy.Units.Any(bu => bu?.UnitGuid is ulong uid && uid > 0 &&
                        bu.HealthRatio.HasValue &&
                        aArmy.Units.FirstOrDefault(au => au?.UnitGuid == uid) is { } au &&
                        au.HealthRatio.HasValue &&
                        au.HealthRatio.Value > bu.HealthRatio.Value);
                bool healed = armySelectionValid && bArmy != null && aArmy != null &&
                    bArmy.OwnerEmpireIndex == empireIndex && aArmy.OwnerEmpireIndex == empireIndex &&
                    (armyUnitHealed || (bArmy.HealthRatio.HasValue && aArmy.HealthRatio.HasValue && aArmy.HealthRatio.Value > bArmy.HealthRatio.Value));
                if (healed)
                {
                    return (true, $"Healed Army `{aGuid}`! HP=`{ViewerUnitFacts.Number(bArmy?.HealthRatio*100f)}% -> {ViewerUnitFacts.Number(aArmy?.HealthRatio*100f)}%`, Treasury=`{before.Economy.MoneyStock:F1} -> {after.Economy.MoneyStock:F1}`.");
                }
                return (false, $"Healing Army `{aGuid}` was rejected by Sandbox (Army must stand inside friendly territory, have `< 100%` HP, and have sufficient Money).");
            }


            case "disband_units":
            {
                if (!ulong.TryParse(p.GetValueOrDefault("entityGuid"), out ulong aGuid) || aGuid == 0 ||
                    !bridgeRes.Succeeded || IsTimeoutResult(bridgeRes))
                    return null;
                var bArmy = before.Military?.OwnArmies?.FirstOrDefault(a => a != null && a.ArmyGuid == aGuid && a.OwnerEmpireIndex == empireIndex);
                var aArmy = after.Military?.OwnArmies?.FirstOrDefault(a => a != null && a.ArmyGuid == aGuid && a.OwnerEmpireIndex == empireIndex);
                if (bArmy == null || bArmy.Units == null || bArmy.Units.Count == 0 || after.Military?.OwnArmies == null)
                    return null;
                if (before.Meta.SandboxFrame > 0 && after.Meta.SandboxFrame <= before.Meta.SandboxFrame)
                    return null;
                bool hasSelection = p.TryGetValue("unitGuids", out string? unitCsv) && !string.IsNullOrWhiteSpace(unitCsv);
                ulong[]? selectedIds = null;
                if (hasSelection)
                {
                    if (!FieldOperationRules.TryUnits(unitCsv!, out var parsedIds) || parsedIds.Length == 0 ||
                        !parsedIds.All(uid => bArmy.Units.Count(u => u?.UnitGuid == uid) == 1))
                        return (false, $"Unit disband on Army `{aGuid}` could not match valid unitGuids in Army `{aGuid}`.");
                    selectedIds = parsedIds;
                }
                var allAfterUnitIds = new HashSet<ulong>();
                foreach (var army in after.Military.OwnArmies)
                {
                    if (army == null || army.OwnerEmpireIndex != empireIndex || army.Units == null)
                        continue;
                    foreach (var u in army.Units)
                    {
                        if (u != null && u.UnitGuid is ulong afterUid && afterUid > 0UL)
                            allAfterUnitIds.Add(afterUid);
                    }
                }
                if (aArmy != null)
                {
                    if (aArmy.Units == null || aArmy.Units.Count >= bArmy.Units.Count)
                        return (false, $"Unit disband on Army `{aGuid}` was rejected by Sandbox (verify unitGuids belong to unlocked Army `{aGuid}`).");
                    var removedIds = new List<ulong>();
                    foreach (var bu in bArmy.Units)
                    {
                        if (bu != null && bu.UnitGuid is ulong bUid && bUid > 0UL &&
                            aArmy.Units.All(au => au == null || au.UnitGuid != bUid))
                        {
                            removedIds.Add(bUid);
                        }
                    }
                    if (removedIds.Count == 0 || removedIds.Any(allAfterUnitIds.Contains))
                        return null;
                    if (selectedIds != null && !selectedIds.All(uid => removedIds.Contains(uid)))
                        return (false, $"Unit disband on Army `{aGuid}` did not remove all selected unitGuids from Army `{aGuid}`.");
                    return (true, $"Disbanded selected unit(s) from Army `{aGuid}`! RemainingUnits=`{aArmy.Units.Count}`, ArmyUpkeep=`{after.Economy.UnitCollectionUpkeep:0.0}/t`, Treasury=`{after.Economy.MoneyStock:F1}`.");
                }
                // Full-army disappearance requires positive absence across OwnArmies and no competing combat explanation.
                if (selectedIds != null && selectedIds.Length != bArmy.Units.Count)
                    return null;
                var beforeUnitIds = new List<ulong>(bArmy.Units.Count);
                foreach (var u in bArmy.Units)
                {
                    if (u != null && u.UnitGuid is ulong bUid && bUid > 0UL)
                        beforeUnitIds.Add(bUid);
                }
                if (beforeUnitIds.Count != bArmy.Units.Count || beforeUnitIds.Any(allAfterUnitIds.Contains))
                    return null;
                bool inActiveBattle = after.Military.ActiveBattles?.Any(b =>
                    b != null && !b.IsFinished && (b.AttackerMainArmyGuid == aGuid || b.DefenderMainArmyGuid == aGuid)) == true;
                var beforeResultKeys = (before.Military?.RetainedBattleResults ?? new List<RetainedBattleResult>())
                    .Where(r => r != null)
                    .Select(r => (r.BattleGuid, r.NotificationId))
                    .ToHashSet();
                bool inNewBattleResult = after.Military.RetainedBattleResults?.Any(r =>
                    r != null && r.ViewerEmpireIndex == empireIndex &&
                    !beforeResultKeys.Contains((r.BattleGuid, r.NotificationId)) &&
                    r.OwnUnits?.Any(u => u?.UnitGuid is ulong uid && beforeUnitIds.Contains(uid)) == true) == true;
                if (inActiveBattle || inNewBattleResult)
                    return null;
                return (true, $"Disbanded Army `{aGuid}` (all {beforeUnitIds.Count} unit(s) removed from OwnArmies)! RemainingUnits=`0`, ArmyUpkeep=`{after.Economy.UnitCollectionUpkeep:0.0}/t`, Treasury=`{after.Economy.MoneyStock:F1}`.");
            }

            default:
                return null;
        }
    }

    private static (bool VerifiedOk, string Feedback)? TryVerifyDisappearedMoveArmyEvidence(
        int empireIndex,
        ulong aGuid,
        int dx,
        int dy,
        ArmyCompleteState? bArmy,
        GameActionResultDto bridgeRes,
        EmpireCompleteHumanView before,
        EmpireCompleteHumanView after)
    {
        if (empireIndex < 0 || aGuid == 0 || bArmy == null || bArmy.OwnerEmpireIndex != empireIndex)
            return null;
        if (!bridgeRes.Succeeded || IsTimeoutResult(bridgeRes) || after.UnavailableSections.Count > 0)
            return null;
        if (before.Meta.SandboxFrame > 0 && after.Meta.SandboxFrame <= before.Meta.SandboxFrame)
            return null;

        // 1. Active battle created/joined involving this exact army and seat.
        var beforeBattles = before.Military?.ActiveBattles ?? new List<BattleCompleteState>();
        var newBattle = after.Military?.ActiveBattles?.FirstOrDefault(b =>
            b != null && !b.IsFinished && b.BattleGuid != 0 &&
            (b.AttackerMainArmyGuid == aGuid || b.DefenderMainArmyGuid == aGuid) &&
            (b.AttackerEmpireIndex == empireIndex || b.DefenderEmpireIndex == empireIndex || b.ViewerTurn?.EmpireIndex == empireIndex) &&
            !beforeBattles.Any(bb => bb != null && bb.BattleGuid == b.BattleGuid &&
                (bb.AttackerMainArmyGuid == aGuid || bb.DefenderMainArmyGuid == aGuid)));
        if (newBattle != null)
            return (true, $"Army `{aGuid}` entered active battle `battleId={newBattle.BattleGuid}` (`State={newBattle.BattleState}`) while moving toward `({dx},{dy})`.");

        static List<ulong>? VerifiedNonEmptyUnitIds(ArmyCompleteState army)
        {
            if (army.Units == null || army.Units.Count == 0)
                return null;
            if (army.UnitsTotalCount >= 0 && army.UnitsTotalCount != army.Units.Count)
                return null;
            var ids = new List<ulong>(army.Units.Count);
            var seen = new HashSet<ulong>();
            foreach (var u in army.Units)
            {
                if (u?.UnitGuid is not ulong uid || uid == 0 || !seen.Add(uid))
                    return null;
                ids.Add(uid);
            }
            return ids;
        }

        var beforeUnitIds = VerifiedNonEmptyUnitIds(bArmy);
        if (beforeUnitIds == null)
            return null;

        var afterUnitOwners = new Dictionary<ulong, ulong>();
        bool afterTableValid = after.Military?.OwnArmies != null;
        if (afterTableValid)
        {
            var seenArmies = new HashSet<ulong>();
            foreach (var army in after.Military!.OwnArmies)
            {
                if (army == null || army.OwnerEmpireIndex != empireIndex || army.ArmyGuid == 0 ||
                    army.ArmyGuid == aGuid || !seenArmies.Add(army.ArmyGuid) || army.Units == null ||
                    (army.UnitsTotalCount >= 0 && army.UnitsTotalCount != army.Units.Count))
                {
                    afterTableValid = false;
                    break;
                }
                foreach (var u in army.Units)
                {
                    if (u?.UnitGuid is not ulong uid || uid == 0 || !afterUnitOwners.TryAdd(uid, army.ArmyGuid))
                    {
                        afterTableValid = false;
                        break;
                    }
                }
                if (!afterTableValid)
                    break;
            }
        }

        // 2. Verified merge/transfer: every unit from bArmy is now uniquely accounted for in verified OwnArmies.
        if (afterTableValid && beforeUnitIds.All(uid => afterUnitOwners.ContainsKey(uid)))
        {
            var dstIds = beforeUnitIds.Select(uid => afterUnitOwners[uid]).Distinct().Order().ToList();
            string dstLabel = string.Join(", ", dstIds.Select(id => $"`{id}`"));
            return (true, $"Army `{aGuid}` merged/transferred all {beforeUnitIds.Count} unit(s) into own army(ies) [{dstLabel}] while moving toward `({dx},{dy})`.");
        }

        // 3. Verified destruction in battle: new RetainedBattleResults entry bound to this seat accounts for every unit.
        var beforeResultKeys = (before.Military?.RetainedBattleResults ?? new List<RetainedBattleResult>())
            .Where(r => r != null)
            .Select(r => (r.BattleGuid, r.NotificationId))
            .ToHashSet();
        foreach (var result in after.Military?.RetainedBattleResults ?? new List<RetainedBattleResult>())
        {
            if (result == null || result.BattleGuid == 0 || result.ViewerEmpireIndex != empireIndex ||
                beforeResultKeys.Contains((result.BattleGuid, result.NotificationId)) ||
                (!string.IsNullOrEmpty(after.Meta.GameId) && !string.Equals(result.GameId, after.Meta.GameId, StringComparison.Ordinal)) ||
                (!string.IsNullOrEmpty(after.Meta.LoadId) && !string.Equals(result.LoadId, after.Meta.LoadId, StringComparison.Ordinal)) ||
                result.OwnUnits == null || result.OwnUnits.Count == 0)
            {
                continue;
            }
            int deadCount = 0;
            bool allAccounted = true;
            foreach (ulong uid in beforeUnitIds)
            {
                var matches = result.OwnUnits.Where(u => u != null && u.UnitGuid == uid && u.EmpireIndex == empireIndex).Take(2).ToArray();
                if (matches.Length != 1)
                {
                    allAccounted = false;
                    break;
                }
                if (matches[0].IsDead == true)
                {
                    deadCount++;
                }
                else if (matches[0].IsDead == false && afterTableValid && afterUnitOwners.ContainsKey(uid))
                {
                    continue;
                }
                else
                {
                    allAccounted = false;
                    break;
                }
            }
            if (allAccounted && deadCount > 0)
            {
                return (true, $"Army `{aGuid}` resolved battle `battleId={result.BattleGuid}` (`Result={result.GroupResult ?? "Unknown"}`, {deadCount}/{beforeUnitIds.Count} unit(s) destroyed) while moving toward `({dx},{dy})`.");
            }
        }

        // Unexplained disappearance: never return fake Applied (returning null maps to PendingOrUnverified).
        return null;
    }

    /// <summary>
    /// Patrol #145 (FB#8): Explains why an army with remaining partial MP (&gt; 0) queued <c>MultiTurnGoTo</c>
    /// for next turn with <c>0</c> hexes moved this turn (most commonly non-Harbor Land&lt;-&gt;Water embarkation /
    /// disembarkation requiring full-turn MP, or a next step whose terrain/River cost exceeds remaining MP).
    /// </summary>
    private static string FormatPartialMpQueuedGoToReason(
        EmpireCompleteHumanView after,
        ArmyCompleteState army,
        int destTile,
        float? afterMpRatio)
    {
        if (afterMpRatio is not >0f || army.MovementSpeed is not >0f)
            return string.Empty;

        float remainingMp = afterMpRatio.Value * army.MovementSpeed.Value;
        if (PlayerViewBoundary.SupportsLiveOrders(after.Meta.BridgeVersion))
            return $" [Current movement {remainingMp:0.###}. The route is queued. No first step has been observed. Review map_route for the selected destination.]";
        var curHex = after.Map?.ExploredHexTiles?.FirstOrDefault(h => h.TileIndex == army.TileIndex);
        var destHex = destTile >= 0 ? after.Map?.ExploredHexTiles?.FirstOrDefault(h => h.TileIndex == destTile) : null;
        static bool HasHarbor(HexTileCompleteState? h) =>
            h != null && !string.IsNullOrWhiteSpace(h.DistrictName) &&
            h.DistrictName.Contains("Harbor", StringComparison.OrdinalIgnoreCase);

        if (destHex != null && army.IsOnWater != destHex.IsWater && !HasHarbor(curHex) && !HasHarbor(destHex))
        {
            string transition = army.IsOnWater ? "Water->Land disembarkation" : "Land->Water embarkation";
            string domain = army.IsOnWater ? "water" : "land";
            return $" [Why 0 hexes moved despite `{remainingMp:0.0}/{army.MovementSpeed:0.0}` MP: non-Harbor {transition} requires full-turn MP and cannot execute mid-turn on partial MP — the engine scheduled `[Embark]` for next turn (not a `cancel_move` bug); your remaining `{remainingMp:0.0}` MP is still spendable on same-domain {domain} hexes this turn if you redirect.]";
        }
        if (destHex != null && (LiveMapDatabase.NormalizeHasRiver(destHex) || destHex.MovementCost > remainingMp + 0.05f))
        {
            return $" [Why 0 hexes moved despite `{remainingMp:0.0}/{army.MovementSpeed:0.0}` MP: next-step terrain/River entry cost exceeds remaining partial MP, so the engine queued the step for next turn's MP refresh (remaining `{remainingMp:0.0}` MP is still spendable on cheaper adjacent steps if redirected).]";
        }
        return $" [Why 0 hexes moved despite `{remainingMp:0.0}/{army.MovementSpeed:0.0}` MP: the first step's engine movement requirement (e.g., non-Harbor Land<->Water embarkation, River crossing, or terrain entry cost) exceeds remaining partial MP, so the engine queued the route for next turn (not a `cancel_move` bug; remaining `{remainingMp:0.0}` MP stays spendable on cheaper adjacent hexes if redirected).]";
    }
}
