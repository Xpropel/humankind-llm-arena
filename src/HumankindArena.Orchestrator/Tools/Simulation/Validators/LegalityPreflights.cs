using System.Globalization;
using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator.Tools;

/// <summary>
/// Batch 2 (P0-B): legality pre-flights for the own-army tools (<c>heal</c>/<c>upgrade</c>/<c>disband</c>/
/// <c>split</c>/<c>transfer</c>) and the static <c>battle_command</c> allowed-action policy.
/// Everything is derived from viewer-safe Batch 2 DTO fields
/// (<see cref="ArmyCompleteState.UpgradeFailureFlags"/>, <see cref="ArmyCompleteState.HealFailureFlags"/>,
/// per-unit <see cref="UnitCompleteState.UpgradeFailureFlags"/>) and the shared
/// <see cref="BattleActionPolicy"/>; missing data degrades to "let the engine decide" instead of guessing.
/// </summary>
public sealed partial class SimulationOrderToolHandler
{
    // =========================================================================================
    // Army upkeep: heal / upgrade / disband
    // =========================================================================================

    internal static string? ValidateHealUnitsPreflight(EmpireCompleteHumanView view, Dictionary<string, string> p)
    {
        if (!ulong.TryParse(p.GetValueOrDefault("entityGuid") ?? p.GetValueOrDefault("armyGuid"), out ulong hGuid))
            return "ERROR [MissingArmyId]: Valid `armyId` is required for `army_upkeep(op=\"heal\")`.";
        var hArmy = view.Military.OwnArmies.FirstOrDefault(a => a.ArmyGuid == hGuid);
        if (hArmy == null)
        {
            var hSq = FieldOperationRules.Squadron(view, hGuid) ??
                view.Military.OwnSquadrons.FirstOrDefault(s => s.SquadronGuid == hGuid && s.OwnerEmpireIndex == view.Meta.EmpireIndex);
            if (hSq == null)
                return $"ERROR [InvalidArmy]: Own army or squadron `{hGuid}` not found.";
            if (PlayerViewBoundary.SupportsLiveOrders(view.Meta.BridgeVersion))
                return CheckSquadronUnitSelection(view, hSq, p, "heal_units");
            if (view.EraAndCulture.CurrentEraIndex == 0)
                return "ERROR [HealUnavailable]: Paid instant heal (`OrderHealUnits`) unlocks in Era 1 (currently Era 0).";
            if (hSq.IsLockedByBattle == true)
                return $"ERROR [SquadronLocked]: Squadron `{hGuid}` is locked by battle and cannot instant-heal right now.";
            if (hSq.Units.Count == 0 || hSq.Units.All(u => u.HealthRatio == 1f))
                return $"ERROR [FullLifeUnitCantBeHealed]: All units in Squadron `{hGuid}` are already at `100%` HP.";
            return null;
        }
        if (PlayerViewBoundary.SupportsLiveOrders(view.Meta.BridgeVersion))
            return CheckUnitSelection(view,hArmy,p,"heal_units");
        string flags = NormalizeFlagsEcho(hArmy.HealFailureFlags);
        string flagTag = string.IsNullOrEmpty(flags) ? string.Empty : $" `EngineFailureFlags={flags}`";
        if (view.EraAndCulture.CurrentEraIndex == 0)
            return $"ERROR [HealUnavailable]: Paid instant heal (`OrderHealUnits`) unlocks in Era 1 (currently Era 0).{flagTag}";
        if (hArmy.IsLocked == true)
            return $"ERROR [ArmyLocked]: Army `{hGuid}` is locked (battle or overtime action) and cannot instant-heal right now.{flagTag}";
        if (hArmy.Units.Count == 0 || hArmy.Units.All(u => u.HealthRatio == 1f))
            return $"ERROR [FullLifeUnitCantBeHealed]: All units in Army `{hGuid}` are already at `100%` HP.{flagTag} (Full-life units are not charged; only damaged units can be healed instantly.)";
        // Patrol #112 (FB#90) + Patrol #132 (FB#34): Bridge v0.6.3 bogus NoUnits AND Bridge v0.6.4 bogus
        // FullLifeUnitCantBeHealed (SandboxAccess EditableProperty.Value reflection bug) on visibly damaged armies.
        // v0.6.8 (V67-M7): also fail-open on HealStateInconsistent for damaged armies in friendly/allied territory so
        // live OrderHealUnits is adjudicated by Sandbox (still blocking cleanly in unclaimed/hostile territory!).
        bool isHealStateInconsistent = !string.IsNullOrWhiteSpace(hArmy.HealFailureReason) &&
            hArmy.HealFailureReason.TrimStart().StartsWith("HealStateInconsistent", StringComparison.OrdinalIgnoreCase);
        bool isBridgeBrokenHealInFriendlyTerr =
            (EnginePanelInspector.IsBridgeBrokenHealDiag(hArmy) || isHealStateInconsistent) &&
            EnginePanelInspector.IsArmyInOwnOrAlliedHealTerritory(hArmy, view);
        if (!isBridgeBrokenHealInFriendlyTerr)
        {
            if (hArmy.CanHealNow != true && !string.IsNullOrWhiteSpace(hArmy.HealFailureReason))
            {
                string humanizedReason = EnginePanelInspector.FormatHumanizedHealFailureReason(hArmy, view, hArmy.HealFailureReason);
                string cleanFlagTag = EnginePanelInspector.IsBridgeBrokenHealDiag(hArmy) ? string.Empty : flagTag;
                return $"ERROR [HealUnavailable]: Army `{hGuid}` cannot instant-heal now — {humanizedReason}.{cleanFlagTag}";
            }
            if (hArmy.CanHealNow != true && !string.IsNullOrEmpty(flags))
            {
                string humanizedFlags = EnginePanelInspector.FormatHumanizedHealFailureReason(hArmy, view, flags);
                return $"ERROR [HealUnavailable]: Army `{hGuid}` cannot instant-heal now — `EngineFailureFlags={humanizedFlags}` (HealCost=`{hArmy.HealCost:F0}` Money, Treasury=`{view.Economy.MoneyStock:F1}`; instant heal requires a heal-right position [own/allied territory], Money and strategic resources — free passive HP regeneration happens at turn end in friendly territory).";
            }
        }
        if (hArmy.HealCost > 0f && view.Economy.MoneyStock < hArmy.HealCost)
            return $"ERROR [InsufficientMoney]: Instant-healing Army `{hGuid}` costs `{hArmy.HealCost:0.###}` Money, but Treasury is `{view.Economy.MoneyStock:0.###}` Money{flagTag} (free passive HP regeneration occurs at turn end inside friendly territory).";
        var standingTerr = view.Map.ExploredTerritories.FirstOrDefault(t => t.TerritoryIndex == hArmy.TerritoryIndex);
        if (standingTerr != null && MapIdentity.Unclaimed(standingTerr) && hArmy.CanHealNow != true)
            return $"ERROR [PositionNotValid]: Army `{hGuid}` stands in unclaimed Terr#{hArmy.TerritoryIndex} — paid instant heal (`OrderHealUnits`) requires standing in your own territory (including `BeingSettled` Outposts, `Camp`s, or `City` territories) or allied territory with `HealUnit` access, plus sufficient Money (`MoneyStock={view.Economy.MoneyStock:F1}`).{flagTag}";
        return null;
    }

    internal static string? ValidateUpgradeUnitsPreflight(EmpireCompleteHumanView view, Dictionary<string, string> p)
    {
        string entity = p.GetValueOrDefault("entityGuid") ?? p.GetValueOrDefault("armyGuid") ?? string.Empty;
        if (!ulong.TryParse(entity, out ulong armyGuid))
            return "ERROR [MissingArmyId]: Valid `armyId` is required for `army_upkeep(op=\"upgrade\")`.";
        var army = view.Military.OwnArmies.FirstOrDefault(a => a.ArmyGuid == armyGuid);
        if (army == null)
        {
            var sq = FieldOperationRules.Squadron(view, armyGuid) ??
                view.Military.OwnSquadrons.FirstOrDefault(s => s.SquadronGuid == armyGuid && s.OwnerEmpireIndex == view.Meta.EmpireIndex);
            if (sq == null)
                return $"ERROR [InvalidArmy]: Own army or squadron `{armyGuid}` not found.";
            if (PlayerViewBoundary.SupportsLiveOrders(view.Meta.BridgeVersion))
                return CheckSquadronUnitSelection(view, sq, p, "upgrade_units");
            if (sq.IsLockedByBattle == true)
                return $"ERROR [SquadronLocked]: Squadron `{armyGuid}` is locked by battle and cannot upgrade right now.";
            if (sq.Units.Count == 0)
                return $"ERROR [NoMilitaryUnits]: Squadron `{armyGuid}` has no units.";
            if (p.TryGetValue("unitGuids", out string? sqUnitCsv) && !string.IsNullOrWhiteSpace(sqUnitCsv))
            {
                float sqSelectedCost = 0f;
                int sqMatched = 0;
                foreach (string token in sqUnitCsv.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                {
                    if (!ulong.TryParse(token, out ulong unitGuid)) continue;
                    var unit = sq.Units.FirstOrDefault(u => u.UnitGuid == unitGuid);
                    if (unit == null) continue;
                    sqMatched++;
                    if (unit.UpgradeCost > 0f) sqSelectedCost += unit.UpgradeCost.Value;
                }
                if (sqMatched == 0)
                    return $"ERROR [InvalidUnitIds]: None of the requested `units` belong to Squadron `{armyGuid}`.";
                if (sqSelectedCost > 0f && view.Economy.MoneyStock < sqSelectedCost)
                    return $"ERROR [InsufficientMoney]: Upgrading the selected `{sqMatched}` unit(s) of Squadron `{armyGuid}` costs `{sqSelectedCost:F0}` Money, but Treasury has `{view.Economy.MoneyStock:F1}` Money.";
            }
            return null;
        }
        if (PlayerViewBoundary.SupportsLiveOrders(view.Meta.BridgeVersion))
            return CheckUnitSelection(view,army,p,"upgrade_units");
        string flags = NormalizeFlagsEcho(army.UpgradeFailureFlags);
        string flagTag = string.IsNullOrEmpty(flags) ? string.Empty : $" `EngineFailureFlags={flags}`";
        // Batch 2 extractor availability: a default-initialized DTO (older Bridge / no diagnostics) must never
        // produce a false rejection — gates below only fire on extracted engine facts.
        bool upgradeDiagnosticsAvailable = army.UpgradeReadyUnitCount >= 0
                                           || army.UpgradeCandidateUnitCount >= 0
                                           || army.UpgradeTotalCost >= 0f
                                           || !string.IsNullOrEmpty(flags);
        if (army.IsLocked == true || ContainsFlagToken(flags, "ArmyLocked"))
            return $"ERROR [ArmyLocked]: Army `{armyGuid}` is locked (battle or overtime action) and cannot upgrade right now.{flagTag}";
        if (army.IsMercenary || ContainsFlagToken(flags, "IsRented"))
            return $"ERROR [ArmyIsRented]: Army `{armyGuid}` is a rented mercenary army and cannot be upgraded.{flagTag}";
        if (army.Units.Count == 0)
            return $"ERROR [NoMilitaryUnits]: Army `{armyGuid}` has no units.{flagTag}";
        if (upgradeDiagnosticsAvailable &&
            (army.HasUpgradeRightHere == false || ContainsFlagToken(flags, "UpgradeUnavailableAtPosition")))
        {
            return $"ERROR [UpgradeUnavailableAtPosition]: Army `{armyGuid}` is NOT standing where upgrade rights apply (`HasUpgradeRightHere=False`) — move it into your own territory, an allied territory with `AllowHealingAndUpgrade`, or a captured city with the upgrade right before upgrading.{flagTag}";
        }

        bool hasCandidates = army.Units.Any(u => u.HasUpgrade == true || !string.IsNullOrWhiteSpace(u.UpgradeDefinitionName));
        // Patrol #103 (FB#48): Bridge v0.6.3 SettlementLegalityFacts casts ReferenceCollection<Unit> as IList (null),
        // reporting Ready=0, Candidates=0, UpgradeFailureFlags=NoMilitaryUnits on EVERY non-empty army!
        // When that artifact is present, NEVER block on bogus NoMilitaryUnits — fall back to per-unit AISnapshots
        // upgrade data + live HasUpgradeRightHere + Treasury check, letting legal OrderUpgradeUnits reach the engine!
        bool isBridgeBrokenNoUnitsDiag = EnginePanelInspector.IsBridgeV063BrokenNoMilitaryUnitsUpgradeDiag(army);
        if (isBridgeBrokenNoUnitsDiag)
        {
            if (!hasCandidates)
                return $"ERROR [NoUpgradeAvailable]: No unit of Army `{armyGuid}` has an available upgrade right now.";
            // Fall through to selected-unit / money check below so live OrderUpgradeUnits can execute in engine!
        }
        else if (upgradeDiagnosticsAvailable && army.CanUpgradeAnyNow == false)
        {
            if (ContainsFlagToken(flags, "NotEnoughMoney"))
                return $"ERROR [InsufficientMoney]: Cannot upgrade Army `{armyGuid}` — upgrade cost exceeds your Treasury (`UpgradeTotalCost={army.UpgradeTotalCost:F0}`, `MoneyStock={view.Economy.MoneyStock:F1}`).{flagTag}";
            if (ContainsFlagToken(flags, "NotEnoughStrategicResources"))
                return $"ERROR [NotEnoughStrategicResources]: Cannot upgrade Army `{armyGuid}` — required strategic-resource access is missing (`UpgradeFailureFlags={flags}`).{flagTag}";
            if (!hasCandidates || ContainsFlagToken(flags, "NoUpgradeAvailable"))
                return $"ERROR [NoUpgradeAvailable]: No unit of Army `{armyGuid}` has an available upgrade right now (`Candidates={army.UpgradeCandidateUnitCount}`, per-unit flags: {FormatUnitUpgradeBlocks(army)}).{flagTag}";
            if (!string.IsNullOrEmpty(flags))
                return $"ERROR [UpgradeUnavailable]: Army `{armyGuid}` cannot upgrade any unit right now — `EngineFailureFlags={flags}` (`ReadyUnits={army.UpgradeReadyUnitCount}`, `Candidates={army.UpgradeCandidateUnitCount}`, `UpgradeTotalCost={army.UpgradeTotalCost:F0}` Money, Treasury=`{view.Economy.MoneyStock:F1}`; per-unit: {FormatUnitUpgradeBlocks(army)}).";
            // Flags unavailable (older Bridge): the translator already selects only engine-ready units.
            return null;
        }

        // Legacy frames without complete upgrade paths.
        if (p.TryGetValue("unitGuids", out string? unitCsv) && !string.IsNullOrWhiteSpace(unitCsv))
        {
            float selectedCost = 0f;
            int matched = 0;
            foreach (string token in unitCsv.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                if (!ulong.TryParse(token, out ulong unitGuid)) continue;
                var unit = army.Units.FirstOrDefault(u => u.UnitGuid == unitGuid);
                if (unit == null) continue;
                matched++;
                if (unit.UpgradeCost > 0f) selectedCost += unit.UpgradeCost.Value;
            }
            if (matched == 0)
                return $"ERROR [InvalidUnitIds]: None of the requested `units` belong to Army `{armyGuid}`.";
            if (selectedCost > 0f && view.Economy.MoneyStock < selectedCost)
                return $"ERROR [InsufficientMoney]: Upgrading the selected `{matched}` unit(s) of Army `{armyGuid}` costs `{selectedCost:F0}` Money, but Treasury has `{view.Economy.MoneyStock:F1}` Money.{flagTag}";
        }
        return null;
    }

    internal static string? ValidateDisbandPreflight(EmpireCompleteHumanView view, Dictionary<string, string> p, string act)
    {
        string entity = p.GetValueOrDefault("armyGuid") ?? p.GetValueOrDefault("entityGuid") ?? string.Empty;
        if (!ulong.TryParse(entity, out ulong armyGuid))
            return "ERROR [MissingArmyId]: Valid `armyId` is required for `army_upkeep(op=\"disband\")`.";
        var army = view.Military.OwnArmies.FirstOrDefault(a => a.ArmyGuid == armyGuid);
        if (army == null)
            return $"ERROR [InvalidArmy]: Own army `{armyGuid}` not found.";
        if (army.IsLocked == true)
            return $"ERROR [ArmyLocked]: Army `{armyGuid}` is locked (battle or overtime action) and cannot disband right now.";
        if (army.IsMercenary && (act=="disband_units" || !PlayerViewBoundary.SupportsLiveOrders(view.Meta.BridgeVersion)))
            return $"ERROR [ArmyIsRented] The selected mercenary units in army {armyGuid} cannot be disbanded individually.";
        if (army.Units.Count == 0)
            return $"ERROR [NoMilitaryUnits]: Army `{armyGuid}` has no units to disband.";

        if (PlayerViewBoundary.SupportsLiveOrders(view.Meta.BridgeVersion))
        {
            if (act=="disband_units")return CheckUnitSelection(view,army,p,act);
            return "ERROR [DisbandSelection] Choose explicit army unit IDs.";
        }
        if (act == "disband_units")
        {
            string csv = p.GetValueOrDefault("unitGuids") ?? string.Empty;
            var requested = csv.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Where(t => ulong.TryParse(t, out _))
                .ToList();
            if (requested.Count == 0)
                return "ERROR [MissingUnits]: `disband` with a unit subset requires comma-separated `units` (unitGuids).";
            var ownUnitIds = army.Units.Where(u => u.UnitGuid > 0).Select(u => u.UnitGuid!.Value.ToString(CultureInfo.InvariantCulture)).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var unknown = requested.Where(id => !ownUnitIds.Contains(id)).ToList();
            if (unknown.Count > 0)
                return $"ERROR [InvalidUnitGuid]: `units` contains unitGuid(s) not in Army `{armyGuid}` (`[{string.Join(", ", unknown)}]`). Valid unitGuids: `[{string.Join(", ", ownUnitIds)}]`.";
        }
        return null;
    }

    internal static string? ValidateRansackTilePreflight(EmpireCompleteHumanView view, Dictionary<string, string> p)
    {
        if (!ulong.TryParse(p.GetValueOrDefault("armyGuid"), out ulong rGuid))
            return "ERROR [MissingArmyId]: Valid `armyId` is required for `army_upkeep(op=\"ransack\")`.";
        var army = view.Military.OwnArmies.FirstOrDefault(a => a.ArmyGuid == rGuid);
        if (army == null)
            return $"ERROR [InvalidArmy]: Own army `{rGuid}` not found.";
        if (ActionAvailabilityEvaluator.SupportsBridgeVersion(view, 0, 6, 19))
        {
            if (FieldIdentity.Army(view, rGuid) != army || !int.TryParse(p.GetValueOrDefault("tileIndex"), out int selected) ||
                selected != army.TileIndex || FieldIdentity.Visible(view, selected) == null ||
                !bool.TryParse(p.GetValueOrDefault("stop"), out bool stop))
                return "ERROR [RansackSelection] Select the current visible tile of one own army and supply stop=true or false. (army_upkeep op=\"ransack\" only starts/stops ransacking the army's current tile; for a remote trade-node preview use view_panel(tab=\"military\", targetId=\"ransack_trade:<tile|x,y>\").)";
            if (stop)
            {
                var active = view.Military.ActiveRansacks.Where(r => r.ArmyGuid == rGuid).Take(2).ToArray();
                return army.State == "Ransacking" && active.Length == 1 && active[0].ArmyEmpireIndex == view.Meta.EmpireIndex &&
                    active[0].TileIndex == selected && ActionAvailabilityEvaluator.IsAllocatedRansack(active[0])
                    ? null : "ERROR [NoActiveRansack] No matching ongoing ransack for this army and tile.";
            }
            // On Bridge >= 0.6.19 defer start-ransack legality (own-territory ransack, all 4 native
            // IRansackableEntity kinds, lock/overtime flags) to GetRansackFailureFlags / Army.RansackQuote.
            return null;
        }
        if (army.IsLocked == true)
            return $"ERROR [ArmyLocked]: Army `{rGuid}` is locked in combat and cannot start a ransack.";
        if (EnginePanelInspector.IsArmyBusyWithActiveOvertimeAction(army, view))
        {
            string otStr = !string.IsNullOrWhiteSpace(army.ActiveOvertimeAction) ? army.ActiveOvertimeAction : $"{army.OvertimeRemainingTurns}t";
            return $"ERROR [ArmyAlreadyRansacking]: Army `{rGuid}` @ ({army.Column},{army.Row}) is ALREADY executing an active overtime action (`State={army.State}`, `{otStr}`, `{army.OvertimeRemainingTurns}`t remaining) — no duplicate ransack order is needed.";
        }
        int targetTile = int.TryParse(p.GetValueOrDefault("tileIndex"), out int tti) && tti >= 0 ? tti : army.TileIndex;
        int worldW = Math.Max(1, view.Meta.WorldWidth);
        if (targetTile != army.TileIndex)
        {
            int tx = targetTile % worldW;
            int ty = targetTile / worldW;
            return $"ERROR [MustStandOnTargetToRansack]: Army `{rGuid}` is at `({army.Column},{army.Row})`, NOT standing on target hex `({tx},{ty})` — HUMANKIND's `OrderRansack` strictly requires `army.Position == targetTile`! Move ONTO `({tx},{ty})` via `move_army(armyId=\"{rGuid}\", x={tx}, y={ty})` first, then call `army_upkeep(op=\"ransack\", armyId=\"{rGuid}\")`.";
        }
        var hex = view.Map.ExploredHexTiles?.FirstOrDefault(h => h.TileIndex == targetTile);
        if (hex != null)
        {
            // Exempt all non-district native IRansackableEntity kinds in RansackController::GetRansackTargetAt
            // (Roundhouse, Jetty, MinorSpawnPoint); own-territory districts/outposts are also natively ransackable.
            if (StrikePreviewRules.ObservedSite(view, targetTile)?.Kind is "Roundhouse" or "Jetty" or "MinorSpawnPoint" ||
                (string.Equals(hex.VisibilityState, "LiveVisible", StringComparison.OrdinalIgnoreCase) &&
                 view.Military?.VisibleStrikeSites?.Any(s =>
                     s != null && s.TileIndex == targetTile &&
                     s.Kind is "Roundhouse" or "Jetty" or "MinorSpawnPoint") == true))
                return null;
            var terr = view.Map.ExploredTerritories?.FirstOrDefault(t => t.TerritoryIndex == hex.TerritoryIndex);
            if (terr != null &&
                string.IsNullOrWhiteSpace(hex.DistrictName) &&
                string.IsNullOrWhiteSpace(hex.PoiName))
            {
                // 100% FoW-safe: check if an adjacent LiveVisible hostile district / CampCenter sits 1 hex away
                var adjRansack = view.Map.ExploredHexTiles?.FirstOrDefault(nh =>
                    string.Equals(nh.VisibilityState, "LiveVisible", StringComparison.OrdinalIgnoreCase) &&
                    !string.IsNullOrWhiteSpace(nh.DistrictName) &&
                    nh.TileIndex != hex.TileIndex &&
                    LiveMapDatabase.EstimateWrappedHexDistance(army.Column, army.Row, nh.Column, nh.Row, worldW, view.Meta.WorldWrap) == 1 &&
                    view.Map.ExploredTerritories != null &&
                    view.Map.ExploredTerritories.Any(nt => nt.TerritoryIndex == nh.TerritoryIndex && nt.OwnerEmpireIndex >= 0 && nt.OwnerEmpireIndex != view.Meta.EmpireIndex));
                if (adjRansack != null)
                {
                    string adjLabel = OfficialEnglishLocalization.FormatDefinitionLabel(null, adjRansack.DistrictName);
                    return $"ERROR [MustStandOnTargetToRansack]: Current hex `({hex.Column},{hex.Row})` has no built district/camp on it — adjacent hostile target {adjLabel} sits at `({adjRansack.Column},{adjRansack.Row})`. `OrderRansack` requires standing ON the target hex: call `move_army(armyId=\"{rGuid}\", x={adjRansack.Column}, y={adjRansack.Row})` first, then `army_upkeep(op=\"ransack\", armyId=\"{rGuid}\")`.";
                }
                if (string.Equals(terr.SettlementStatus, "City", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(terr.SettlementStatus, "Camp", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(terr.SettlementStatus, "BeingSettled", StringComparison.OrdinalIgnoreCase))
                {
                    return $"ERROR [NoRansackableTargetOnTile]: Hex `({hex.Column},{hex.Row})` in Terr#{hex.TerritoryIndex} has no built district or outpost camp center on it (already destroyed into Ruins or empty terrain) — nothing to ransack here.";
                }
            }
        }
        return null;
    }

    // Live movement validates the player's selection only. The player pathfinder
    // decides occupancy, terrain and movement costs. The simulation validates
    // split and transfer orders against the actual formations at dispatch.
    private static string? CheckMovementSelection(EmpireCompleteHumanView view, Dictionary<string,string> p, string action)
    {
        int width=view.Meta.WorldWidth,height=view.Meta.WorldHeight;
        bool OnMap(int tile)=>width>0 && height>0 && tile>=0 && tile<(long)width*height;
        ArmyCompleteState? SelectedArmy(string key)
        {
            if (!ulong.TryParse(p.GetValueOrDefault(key),NumberStyles.None,CultureInfo.InvariantCulture,out ulong id))
                return null;
            var army=FieldOperationRules.Army(view,id);
            return army!=null && OnMap(army.TileIndex) && army.Column==army.TileIndex%width &&
                army.Row==army.TileIndex/width ? army : null;
        }

        bool transfer=action=="transfer_units";
        var source=SelectedArmy(transfer?"sourceArmyGuid":"armyGuid");
        if (source==null)
            return "ERROR [InvalidArmy] Select one current army from your own military panel.";
        if (transfer)
        {
            var target=SelectedArmy("targetArmyGuid");
            if (target==null || target==source)
                return "ERROR [InvalidArmy] Choose a different current army of your own to receive the selected units.";
        }
        else
        {
            if (!int.TryParse(p.GetValueOrDefault("tileIndex"),NumberStyles.None,CultureInfo.InvariantCulture,out int tile) ||
                !OnMap(tile))return "ERROR [InvalidDestination] Select a tile on this map.";
            if (action=="move_army")
            {
                // A destination may be unexplored. The bridge only requests a player
                // path and conceals its results outside sight. A forced waypoint
                // must be visible, just as in QueryPlayerPath.
                if (!PlayerRouteInput.Parse(p,out var options,out var error))return error;
                if (options?.ForcedPenultimateTile is int via && !RouteDisclosure.CurrentCell(view,via))
                    return "ERROR [WaypointNotVisible] Choose a currently visible penultimate tile.";
                if (RouteDisclosure.EndpointOptions(options) && !RouteDisclosure.CurrentCell(view,tile))
                    return "ERROR [EndpointNotVisible] Optional route conditions require a current visible destination. " +
                        "For ordinary exploration you may choose a whole-army move with only armyId, x, y and maxTurns. No order sent.";
                return null;
            }
            // A split is an immediate placement, with no fog-aware path request.
            if (FieldOperationRules.Visible(view,tile)==null)
                return "ERROR [DestinationNotVisible] Choose a currently visible split tile.";
        }
        if (!FieldOperationRules.TryUnits(p.GetValueOrDefault("unitGuids"),out var ids) ||
            ids.Any(id=>!ViewerUnitFacts.TryLocate(view,id,out var owner,out _) || owner!=source))
            return "ERROR [InvalidUnitIds] Select distinct current members of the chosen source army.";
        return null;
    }

    // Archived split and transfer diagnostics are never run for a live order.

    internal static string? ValidateSplitArmyPreflight(EmpireCompleteHumanView view, Dictionary<string, string> p)
    {
        if (PlayerViewBoundary.SupportsLiveOrders(view.Meta.BridgeVersion))
            return CheckMovementSelection(view,p,"split_army");
        if (!ulong.TryParse(p.GetValueOrDefault("armyGuid"), out ulong aGuid))
            return "ERROR [MissingArmyId]: `armyId` is required for `split`.";
        var army = view.Military.OwnArmies.FirstOrDefault(a => a.ArmyGuid == aGuid);
        if (army == null)
            return $"ERROR [InvalidArmy]: Own army `{aGuid}` not found.";
        if (army.IsLocked == true)
            return $"ERROR [ArmyLockedInBattle]: Army `{aGuid}` is currently locked in an active battle and cannot split.";
        if (army.IsMercenary)
            return $"ERROR [ArmyIsRented]: Rented mercenary Army `{aGuid}` cannot be split (mercenary contracts are per-army).";
        if (army.Units.Count < 2)
            return $"ERROR [SingleUnitArmy]: Army `{aGuid}` only has `{army.Units.Count}` unit and cannot be split.";

        // Strict-subset + per-split-unit MP legality (DepartmentOfDefense.ValidateOrderSplitArmy ->
        // DepartmentOfTransportation.IsTransitionValidFor checks the selected split units' MP, not stayed-behind units).
        List<UnitCompleteState> selectedUnits = new();
        if (p.TryGetValue("unitGuids", out string? unitCsv) && !string.IsNullOrWhiteSpace(unitCsv))
        {
            var requestedIds = unitCsv.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Where(t => ulong.TryParse(t, out _))
                .ToList();
            if (requestedIds.Count > 0)
            {
                var ownIds = army.Units.Where(u => u.UnitGuid > 0).Select(u => u.UnitGuid!.Value.ToString(CultureInfo.InvariantCulture)).ToHashSet(StringComparer.OrdinalIgnoreCase);
                var unknown = requestedIds.Where(id => !ownIds.Contains(id)).ToList();
                if (unknown.Count > 0)
                    return $"ERROR [InvalidUnitGuid]: `units` contains unitGuid(s) not in Army `{aGuid}` (`[{string.Join(", ", unknown)}]`). Valid unitGuids: `[{string.Join(", ", ownIds)}]`.";
                if (requestedIds.Count >= army.Units.Count)
                    return $"ERROR [SplitAllUnits]: `units` selects ALL `{army.Units.Count}` unit(s) of Army `{aGuid}` — a split must keep at least one unit in the source army. Select a strict subset or use `army_upkeep(op=\"disband\")` to remove the whole army.";
                var reqSet = requestedIds.ToHashSet(StringComparer.OrdinalIgnoreCase);
                selectedUnits = army.Units.Where(u => u.UnitGuid is ulong id && id != 0 && reqSet.Contains(id.ToString(CultureInfo.InvariantCulture))).ToList();
            }
        }

        var mpCheckedUnits = selectedUnits.Count > 0 ? selectedUnits : army.Units;
        if (mpCheckedUnits.Any(u => u.MovementRatio <= 0.0001f))
        {
            string unitMpSummary = string.Join(", ", army.Units.Select(u =>
                $"{u.UnitGuid}:{EnginePanelInspector.FormatUnitMovement(army, u)}MP"));
            return $"ERROR [ZeroMovementPoints]: Splitting Army `{aGuid}` @ `({army.Column},{army.Row})` onto an adjacent hex requires Movement Points on every split unit, but selected unit(s) have `0%` MP remaining this turn (live per-unit MP: `[{unitMpSummary}]`).";
        }

        if (int.TryParse(p.GetValueOrDefault("tileIndex"), out int destTile) && destTile >= 0)
        {
            int worldW = Math.Max(1, view.Meta.WorldWidth);
            int destCol = destTile % worldW;
            int destRow = destTile / worldW;
            var hex = view.Map.ExploredHexTiles?.FirstOrDefault(h => h.TileIndex == destTile);
            if (hex != null)
            {
                destCol = hex.Column;
                destRow = hex.Row;
            }
            int dist = LiveMapDatabase.EstimateWrappedHexDistance(army.Column, army.Row, destCol, destRow, worldW, view.Meta.WorldWrap);
            if (dist != 1)
            {
                string goToHint = army.GoToDestinationTileIndex >= 0
                    ? $", ActiveMultiTurnGoTo=({army.GoToDestinationTileIndex % worldW},{army.GoToDestinationTileIndex / worldW})"
                    : string.Empty;
                return $"ERROR [DestinationNotAdjacent]: Split destination `({destCol},{destRow})` is distance `{dist}` from Army `{aGuid}`'s live position `({army.Column},{army.Row})`{goToHint} — `split` requires an **adjacent** (distance `1`) walkable empty hex (call `map_hex(armyId=\"{aGuid}\", radius=1)`).";
            }
            if (hex == null)
                return $"ERROR [DestinationNotExplored]: Split destination `({destCol},{destRow})` (`tileIndex={destTile}`) is not an explored hex — Scout it first (`map_hex`/`auto_explore`).";
            bool stoppable = string.IsNullOrWhiteSpace(hex.NodeFlags) ||
                             hex.NodeFlags.Contains("Stoppable", StringComparison.OrdinalIgnoreCase);
            if (!stoppable)
                return $"ERROR [DestinationImpassable]: Split destination `({hex.Column},{hex.Row})` is impassable (`NodeFlags={hex.NodeFlags}`, `{hex.TerrainType}`) — pick an adjacent walkable hex.";
            if (hex.IsWater && !army.CanMoveOnWater)
                return $"ERROR [CannotEmbarkWater]: Split destination `({hex.Column},{hex.Row})` is water (`{hex.MovementType}`) and Army `{aGuid}` has `CanMoveOnWater=False`.";
            var srcHex = view.Map.ExploredHexTiles?.FirstOrDefault(h => h.TileIndex == army.TileIndex);
            bool cliffBlocked = srcHex != null && LiveMapDatabase.IsExploredEdgeBlockedByCliffOrRidge(srcHex, hex);
            if (cliffBlocked)
                return $"ERROR [EdgeBlockedByCliff]: Split edge `({army.Column},{army.Row}) -> ({hex.Column},{hex.Row})` is blocked by an impassable `!CLIFF`/ridge — pick a non-cliff adjacent hex.";
            var ownOccupant = view.Military.OwnArmies.FirstOrDefault(a => a.ArmyGuid != aGuid && a.TileIndex == destTile);
            if (ownOccupant != null)
                return $"ERROR [DestinationOccupiedByOwnArmy]: Split destination `({hex.Column},{hex.Row})` is already occupied by your own Army `{ownOccupant.ArmyGuid}` — pick an adjacent empty hex.";
            var foreignOccupant = view.Military.VisibleForeignArmies.FirstOrDefault(fa => fa.TileIndex == destTile);
            if (foreignOccupant != null)
                return $"ERROR [DestinationOccupiedByForeignArmy]: Split destination `({hex.Column},{hex.Row})` is occupied by a visible foreign Army `{foreignOccupant.ArmyGuid}` (`Str={ViewerUnitFacts.Measure(foreignOccupant.CombatStrengthExact,foreignOccupant.CombatStrength)}`) — pick an adjacent empty hex or attack first.";
        }
        return null;
    }

    internal static string? ValidateTransferUnitsPreflight(EmpireCompleteHumanView view, Dictionary<string, string> p)
    {
        if (PlayerViewBoundary.SupportsLiveOrders(view.Meta.BridgeVersion))
            return CheckMovementSelection(view,p,"transfer_units");
        if (!ulong.TryParse(p.GetValueOrDefault("sourceArmyGuid"), out ulong srcGuid) ||
            !ulong.TryParse(p.GetValueOrDefault("targetArmyGuid"), out ulong dstGuid))
            return "ERROR [MissingArmyIds]: `merge` requires both `armyId` and `targetArmyId`.";
        var src = view.Military.OwnArmies.FirstOrDefault(a => a.ArmyGuid == srcGuid);
        var dst = view.Military.OwnArmies.FirstOrDefault(a => a.ArmyGuid == dstGuid);
        if (src == null || dst == null)
            return "ERROR [InvalidArmy]: Both `armyId` and `targetArmyId` must be valid own armies.";
        if (srcGuid == dstGuid)
            return "ERROR [SameArmyTransfer]: `armyId` and `targetArmyId` are the same army — pass the adjacent receiving army.";
        if (src.IsLocked == true || dst.IsLocked == true)
            return "ERROR [ArmyLockedInBattle]: Cannot transfer units while an army is locked in battle.";
        if (src.IsMercenary || dst.IsMercenary)
            return "ERROR [ArmyIsRented]: Units cannot be transferred from/to a rented mercenary army.";
        if (src.Units.Count == 0)
            return $"ERROR [NoMilitaryUnits]: Source Army `{srcGuid}` has no units.";

        int worldW = Math.Max(1, view.Meta.WorldWidth);
        int distance = LiveMapDatabase.EstimateWrappedHexDistance(src.Column, src.Row, dst.Column, dst.Row, worldW, view.Meta.WorldWrap);
        if (distance > 1)
            return $"ERROR [ArmiesNotAdjacent]: Army `{srcGuid}` is at `({src.Column},{src.Row})` and Army `{dstGuid}` is at `({dst.Column},{dst.Row})` (distance={distance}) — unit transfers/merges require the two armies to be adjacent (move them next to each other first).";
        if (src.IsOnWater != dst.IsOnWater)
        {
            string srcDom = src.IsOnWater ? "Water (embarked)" : "Land";
            string dstDom = dst.IsOnWater ? "Water (embarked)" : "Land";
            return $"ERROR [WaterLandTransferBlocked]: Cannot merge/transfer units directly between `{srcDom}` Army `{srcGuid}` @ ({src.Column},{src.Row}) and `{dstDom}` Army `{dstGuid}` @ ({dst.Column},{dst.Row}) across a coast boundary — disembark/embark so both armies share Land or Water first, then call `army_transfer(op=\"merge\")`.";
        }

        string csv = p.GetValueOrDefault("unitGuids") ?? string.Empty;
        var requested = csv.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(t => ulong.TryParse(t, out _))
            .ToList();
        if (requested.Count == 0)
            return "ERROR [MissingUnits]: `army_transfer(op=\"merge\")` requires comma-separated `units` (unitGuids from the source army).";
        var srcIds = src.Units.Where(u => u.UnitGuid > 0).Select(u => u.UnitGuid!.Value.ToString(CultureInfo.InvariantCulture)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var unknown = requested.Where(id => !srcIds.Contains(id)).ToList();
        if (unknown.Count > 0)
            return $"ERROR [InvalidUnitGuid]: `units` contains unitGuid(s) not in source Army `{srcGuid}` (`[{string.Join(", ", unknown)}]`). Valid unitGuids: `[{string.Join(", ", srcIds)}]`.";
        if (requested.Count > src.Units.Count)
            return $"ERROR [InvalidUnitSelection]: More unitGuids requested (`{requested.Count}`) than the source army has (`{src.Units.Count}`).";
        if (view.Military.ArmyMaximumSize is not float limit || !float.IsFinite(limit) || limit>=int.MaxValue)return null;
        int maxStack = (int)Math.Floor(limit);
        if (maxStack > 0 && dst.Units.Count + requested.Count > maxStack)
        {
            int freeSlots = Math.Max(0, maxStack - dst.Units.Count);
            return $"ERROR [TargetArmyStackCapExceeded]: Merging `{requested.Count}` unit(s) into Army `{dstGuid}` (`{dst.Units.Count}/{maxStack}` units, free slots=`{freeSlots}`) would exceed `ArmyMaximumSize={maxStack}` — split/move units out of Army `{dstGuid}` first, or transfer at most `{freeSlots}` unit(s).";
        }
        return null;
    }

    // =========================================================================================
    // battle_command / siege_command static allowed-action pre-flight (shared BattleActionPolicy)
    // =========================================================================================

    internal static string? ValidateBattleActionPreflight(
        EmpireCompleteHumanView view,
        Dictionary<string, string> p,
        string act)
    {
        if (!ulong.TryParse(p.GetValueOrDefault("battleGuid"), out ulong bGuid))
            return "ERROR [MissingBattleId]: `battleId` is required (numeric battleId from `[L2.1]` / `view_panel(tab=\"military\")`).";

        if (act == "manage_siege")
            return ValidateSiegeCommandPreflight(view, p, bGuid);

        var battle = view.Military.ActiveBattles.FirstOrDefault(x => x.BattleGuid == bGuid);
        if (battle == null)
        {
            var knownSiege = LiveMapDatabase.GetSafeActiveSieges(view).FirstOrDefault(s => s.BattleGuid==bGuid);
            if (knownSiege!=null)
                return $"ERROR [SiegeUsesSiegeCommand] `battleId={bGuid}`. {EnginePanelInspector.FormatCurrentSiegeOptions(knownSiege,view)}";
            if (ParticipantAftermath.Recent(view).FirstOrDefault(x=>x.Id==bGuid) is { } closed)
                return $"ERROR [BattleAlreadyClosed]: {closed.Summary} No further decision is required for this battle.";
            return $"ERROR [UnknownBattle]: Active `battleId={bGuid}` not found (it may have already resolved and closed). Re-check `[L2.1]`; if the battle summary is gone no action is needed.";
        }

        if (act=="instant_resolve_battle" && ActionAvailabilityEvaluator.SupportsBridgeVersion(view,0,6,19) &&
            (!BattleViewerProjection.InstantPreferenceVisible(TacticalGuard.Find(view,bGuid),view.Meta.EmpireIndex) ||
             !view.Meta.IsControlledByHuman && battle.ViewerTurn.PlayerControlEnabled!=true))
            return "ERROR [BattleActionNotAllowed] Instant preference is unavailable for this participant. Check the current battle buttons.";

        if (act is "set_battle_ai_control" or "set_battle_auto_deploy" or "battle_surrender")
        {
            int viewer = view.Meta.EmpireIndex;
            var turn = battle.ViewerTurn;
            if (viewer < 0 || bGuid == 0 || turn?.EmpireIndex != viewer || turn.BattleState != battle.BattleState ||
                battle.IsFinished || !TacticalGuard.Participant(battle,viewer))
                return "ERROR [NotBattleParticipant]: Refresh the current battle and check your role.";
            if (act=="set_battle_ai_control" && BattlePhase.NativeResultTransition(battle.BattleState,turn))
                return "ERROR [NativeResultAcknowledgement] Combat delegation is closed. "+BattleActionPolicy.NativeResultText;
            if (act == "battle_surrender")
                return battle.DefenderEmpireIndex == viewer && battle.BattleState == "Siege" ? null :
                    "ERROR [BattleActionNotAllowed]: Only the current defender may surrender during Siege.";
            if (!bool.TryParse(p.GetValueOrDefault("enabled"), out bool enabled))
                return "ERROR [BattleToggleRequired]: Select enabled=true or enabled=false.";
            return enabled && turn.RequireManualBattles
                ? "ERROR [ManualBattleExperiment]: This seat may only disable automatic control." : null;
        }

        string actionKey = act switch
        {
            "confirm_battle" => BattleActionPolicy.BattleCommandConfirm,
            "instant_resolve_battle" => BattleActionPolicy.BattleCommandInstant,
            "acknowledge_battle_result" => BattleActionPolicy.BattleCommandAck,
            "retreat_battle" => BattleActionPolicy.BattleCommandRetreat,
            _ => string.Empty
        };
        if (string.IsNullOrEmpty(actionKey)) return null;

        var decision = EnginePanelInspector.EvaluateLiveBattleDecision(battle, view.Meta.EmpireIndex, siegeCommandAvailable: true);
        if (!decision.ViewerIsParticipant)
            return $"ERROR [NotBattleParticipant]: Your empire is not a participant of `battleId={bGuid}` (Attacker=E#{battle.AttackerEmpireIndex}, Defender=E#{battle.DefenderEmpireIndex}) — no battle_command can be issued. {BattleActionPolicy.FormatEcho(decision, battle)}";

        if (actionKey==BattleActionPolicy.BattleCommandAck &&
            BattlePhase.NativeResultTransition(battle.BattleState,battle.ViewerTurn))
            return "ERROR [NativeResultAcknowledgement] "+BattleActionPolicy.NativeResultText;
        bool paused = BattleTurnPause.Current(view,battle);
        if (actionKey == BattleActionPolicy.BattleCommandAck &&
            !battle.IsFinished &&
            !battle.BattleState.Contains("Result", StringComparison.OrdinalIgnoreCase))
        {
            if (paused)return $"ERROR [BattleNotFinished]: T{view.Meta.Turn} battle {bGuid}. No ack required. {BattleTurnPause.Notice}";
            return $"ERROR [BattleNotFinished]: `action=\"ack\"` requires an explicitly available result action. Your `battleId={bGuid}` is still active (`State={battle.BattleState}`, `Finished=False`). Check the available actions for your current phase. {BattleActionPolicy.FormatEcho(decision, battle)}";
        }
        bool knownState = BattleActionPolicy.IsKnownBattleState(decision.BattleState);
        if (knownState && !BattleActionPolicy.IsBattleCommandAllowed(decision, actionKey))
        {
            if (paused)return $"ERROR [BattleActionNotAllowed]: T{view.Meta.Turn} battle {bGuid}. AllowedBattle=[]. {BattleTurnPause.Notice}";
            string reason = BattleActionPolicy.GetBattleCommandDisallowReason(decision, actionKey);
            string allowed = decision.AllowedBattleCommands.Count == 0
                ? "none (do not issue battle_command in this state)"
                : string.Join("/", decision.AllowedBattleCommands);
            string next = decision.RecommendedAction.Length > 0
                ? $" NextStep: `battle_command(battleId={bGuid}, action=\"{decision.RecommendedAction}\")`."
                : " NextStep: obey the battle screen / wait for the current transition.";
            string siegeHint = MandatoryDecisionService.IsSiegeFamilyBattleState(battle.BattleState)
                ? " " + EnginePanelInspector.FormatBattleCommandRoutingHint(battle,view) : string.Empty;
            return $"ERROR [BattleActionNotAllowed]: `battle_command(action=\"{actionKey}\")` is not allowed for `battleId={bGuid}` right now — Reason={reason}. AllowedBattle=[{allowed}]. {BattleActionPolicy.FormatEcho(decision, battle)}.{siegeHint}{next}";
        }

        if (actionKey == BattleActionPolicy.BattleCommandRetreat && !decision.CanRetreat)
            return $"ERROR [RetreatUnavailable]: Cannot retreat from `battleId={bGuid}` — EngineRetreatFailures=`{decision.RetreatLockFailure}` (`RetreatedStatus` means your army already retreated once and cannot disengage again). Check the available actions for your current phase. {BattleActionPolicy.FormatEcho(decision, battle)}";
        return null;
    }

    private static string? ValidateSiegeCommandPreflight(
        EmpireCompleteHumanView view,
        Dictionary<string, string> p,
        ulong battleGuid)
    {
        var siege = LiveMapDatabase.GetSafeActiveSieges(view).FirstOrDefault(s => battleGuid!=0 && s.BattleGuid==battleGuid);
        string decision = (p.GetValueOrDefault("decision") ?? "").Trim().ToLowerInvariant();
        if (decision.Length == 0) return "ERROR [MissingSiegeAction] Choose one current siege action.";

        if (siege == null)
        {
            var battle = view.Military.ActiveBattles.FirstOrDefault(b => b.BattleGuid == battleGuid);
            if (battle == null)
            {
                if (ParticipantAftermath.Recent(view).FirstOrDefault(x=>x.Id==battleGuid && x.Siege) is { } closed)
                    return $"ERROR [BattleAlreadyClosed]: {closed.Summary} No further decision is required for this siege.";
                return $"ERROR [UnknownBattle]: Active siege `battleId={battleGuid}` not found (it may have already resolved and closed).";
            }
            if (string.Equals(battle.BattleType, "Siege", StringComparison.OrdinalIgnoreCase))
                return $"ERROR [SiegeActionNotAllowed] {EnginePanelInspector.FormatBattleCommandRoutingHint(battle,view)}";
            return $"ERROR [NotASiege]: `battleId={battleGuid}` is a field battle (`Type={battle.BattleType}`) — use `battle_command`, not `siege_command`.";
        }

        var siegeDecision = EnginePanelInspector.EvaluateLiveSiegeDecision(siege, view);
        if (!BattleActionPolicy.IsSiegeCommandAllowed(siegeDecision, decision))
        {
            var matchingBattle = view.Military.ActiveBattles.FirstOrDefault(b => b.BattleGuid == battleGuid && !b.IsFinished);
            string code = "SiegeActionNotAllowed";
            if (matchingBattle!=null && !EnginePanelInspector.IsSiegeWaitingBattleState(matchingBattle.BattleState))
                code = "SiegeInActiveAssault";
            else if (matchingBattle==null && siege.SiegeState=="Assault" &&
                     !ActionAvailabilityEvaluator.SupportsBridgeVersion(view,0,6,16))
                code = "SiegeAssaultAlreadyClosed";
            return $"ERROR [{code}]: `battleId={battleGuid}`. AllowedSiege=[{string.Join("|", siegeDecision.AllowedSiegeCommands)}]. " +
                EnginePanelInspector.FormatCurrentSiegeOptions(siege,view);
        }
        return null;
    }

    // =========================================================================================
    // Helpers
    // =========================================================================================

    internal static string NormalizeFlagsEcho(string flags) =>
        string.IsNullOrWhiteSpace(flags) || flags.Equals("None", StringComparison.OrdinalIgnoreCase) ? string.Empty : flags.Trim();

    internal static bool ContainsFlagToken(string flags, string token) =>
        !string.IsNullOrEmpty(flags) && !string.IsNullOrEmpty(token) &&
        flags.IndexOf(token, StringComparison.OrdinalIgnoreCase) >= 0;

    internal static string FormatUnitUpgradeBlocks(ArmyCompleteState army)
    {
        if (army?.Units == null || army.Units.Count == 0) return "none";
        var parts = army.Units
            .Where(u => u.CanUpgradeNow != true || !string.IsNullOrWhiteSpace(u.UpgradeBlockedReason) || !string.IsNullOrWhiteSpace(u.UpgradeFailureFlags))
            .Take(6)
            .Select(u =>
            {
                string reason = !string.IsNullOrWhiteSpace(u.UpgradeBlockedReason)
                    ? u.UpgradeBlockedReason
                    : (NormalizeFlagsEcho(u.UpgradeFailureFlags) is string f && f.Length > 0 ? f : "LOCKED");
                return $"{u.UnitGuid}:{reason}";
            })
            .ToList();
        return parts.Count == 0
            ? (army.CanUpgradeAnyNow == true ? "all units READY" : "no per-unit failure flags extracted (verify Strategic resource access & Treasury)")
            : string.Join("; ", parts);
    }
}
