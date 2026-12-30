using System.Globalization;
using System.Text;
using System.Text.Json;
using HumankindArena.Contracts;

namespace HumankindArena.CliHost;

public static partial class LiveMapDatabase
{
    // =========================================================================
    // 8. Sub-Tool 5: map_route (Engine Pathfinder or Local Explored Hex Route Preview)
    // =========================================================================
    private const string RouteScope = "REACHABLE describes path geometry. The game checks movement, stopping and attack eligibility separately when processing orders.";

    public const int DefaultRouteDeepWaterSampleLimit = 8;
    public const int DefaultGoToDeepWaterSampleLimit = 5;

    private static string FormatDeepWaterSample(IReadOnlyList<string> coords, int defaultLimit, int? explicitLimit, bool highCapacity)
    {
        int? effectiveLimit = (explicitLimit is int limit && limit > 0)
            ? limit
            : (highCapacity ? (int?)null : defaultLimit);
        IEnumerable<string> shown = effectiveLimit is int cap ? coords.Take(cap) : coords;
        string suffix = effectiveLimit is int shownCap && coords.Count > shownCap ? ", ..." : string.Empty;
        return string.Join(", ", shown) + suffix;
    }

    public static string FormatRoutePreview(
        EmpireCompleteHumanView view,
        ArmyCompleteState army,
        int targetX,
        int targetY,
        RoutePreviewResponseDto? enginePreview) =>
        FormatRoutePreview(view, army, targetX, targetY, enginePreview, maxDeepWaterCoords: DefaultRouteDeepWaterSampleLimit, highCapacity: false);

    public static string FormatRoutePreview(
        EmpireCompleteHumanView view,
        ArmyCompleteState army,
        int targetX,
        int targetY,
        RoutePreviewResponseDto? enginePreview,
        int? maxDeepWaterCoords,
        bool highCapacity = false) =>
        FormatRouteRead(view, army, targetX, targetY, enginePreview, false, maxDeepWaterCoords, highCapacity);

    public static string FormatRouteRead(EmpireCompleteHumanView view, ArmyCompleteState army, int targetX, int targetY,
        RoutePreviewResponseDto? enginePreview, bool replyOnly,
        int? maxDeepWaterCoords = DefaultRouteDeepWaterSampleLimit, bool highCapacity = false)
    {
        var m = view.Meta;
        if (Version.TryParse(m.BridgeVersion,out var protocol) && protocol>=new Version(0,6,17))
            return replyOnly ? RenderNativePath(view,army,targetX,targetY,enginePreview,true)
                             : FormatNativePath(view,army,targetX,targetY,enginePreview);
        if (army.Column == targetX && army.Row == targetY)
        {
            string mpLeft = EnginePanelInspector.FormatArmyMpDisplay(EnginePanelInspector.RemainingMovement(army),army.MovementSpeed);
            string goToTag = army.GoToDestinationTileIndex >= 0 && m.WorldWidth > 0
                ? $"({army.GoToDestinationTileIndex % m.WorldWidth},{army.GoToDestinationTileIndex / m.WorldWidth})"
                : "None";
            return $"## Route Preview for Army `{army.ArmyGuid}` ({army.Column},{army.Row}) -> ({targetX},{targetY}): **ALREADY AT DESTINATION (`Reachable=True`, 0 steps)**\n" +
                   $"- Army `{army.ArmyGuid}` is already standing on `({targetX},{targetY})` in Terr#{army.TerritoryIndex} (MP={mpLeft}, MultiTurnGoTo=`{goToTag}`). No additional movement or `cancel_move` is needed for this hex.";
        }

        int targetTile = targetY * m.WorldWidth + targetX;
        var hexMap = BuildHexLookup(view);

        // 100% FoW-Safe: Check ONLY armies already visible in view.Military.VisibleForeignArmies and own armies!
        var occForeignArmy = view.Military.VisibleForeignArmies.FirstOrDefault(fa => fa.TileIndex == targetTile);
        if (occForeignArmy != null)
        {
            string fActor = OfficialEnglishLocalization.FormatEmpireActorLabel(view, occForeignArmy.OwnerEmpireIndex);
            string posture = ClassifyForeignArmyRoutePosture(view, occForeignArmy);
            return $"## Route Preview for Army `{army.ArmyGuid}` ({army.Column},{army.Row}) -> ({targetX},{targetY}): **OCCUPIED BY VISIBLE FOREIGN ARMY (`Reachable=False` for `move_army`)**\n" +
                   $"- **Blocking Rule**: Destination `({targetX},{targetY})` is currently occupied by visible {fActor} Army `{occForeignArmy.ArmyGuid}` (`{posture}`, Str=`{ViewerUnitFacts.Measure(occForeignArmy.CombatStrengthExact,occForeignArmy.CombatStrength)}`, Units=`{occForeignArmy.Units.Count}`). In HUMANKIND, `OrderGoTo` (`move_army`) cannot end on a hex occupied by a foreign army — target an adjacent empty hex instead, wait for them to move, or use `attack` if hostile/at war.";
        }

        var occOwnArmy = view.Military.OwnArmies.FirstOrDefault(oa => oa.ArmyGuid != army.ArmyGuid && oa.TileIndex == targetTile);
        if (occOwnArmy != null)
        {
            return $"## Route Preview for Army `{army.ArmyGuid}` ({army.Column},{army.Row}) -> ({targetX},{targetY}): **OCCUPIED BY OWN ARMY (`Reachable=False` for `move_army`)**\n" +
                   $"- **Blocking Rule**: Destination `({targetX},{targetY})` is currently occupied by your own Army `{occOwnArmy.ArmyGuid}` (`{occOwnArmy.Units.Count}/{view.Military.ArmyMaximumSize?.ToString("F0")??"unknown"}` units). Two separate armies cannot stop on the same hex via `move_army`; step onto an adjacent hex and call `army_transfer(op=\"merge\")` (if total units <= `{view.Military.ArmyMaximumSize?.ToString("F0")??"unknown"}`), or move Army `{occOwnArmy.ArmyGuid}` off `({targetX},{targetY})` first.";
        }

        if (enginePreview != null && !RouteIdentityMatches(enginePreview, m.EmpireIndex, army, targetTile))
            return "Route unavailable. Refresh this army and request a new route.";
        bool terrainOnly = enginePreview != null && RouteNeedsTerrainOnly(enginePreview, hexMap);
        if (!terrainOnly && enginePreview != null)
        {
            if (!enginePreview.Succeeded)
            {
                string diagnostic = enginePreview.Message ?? string.Empty;
                if (enginePreview.ViewerEmpireIndex >= 0)
                {
                    if (!diagnostic.StartsWith("Pathfinding failed", StringComparison.Ordinal) &&
                        !diagnostic.StartsWith("ERROR [Unexplored", StringComparison.Ordinal))
                        return "Route unavailable. Refresh the army and request a new preview.";
                    diagnostic = PublicRouteFailure(diagnostic);
                }
                bool targetUnderFog = !hexMap.ContainsKey(targetTile) || diagnostic.Contains("UnexploredTarget", StringComparison.OrdinalIgnoreCase) ||
                                      diagnostic.Contains("UnexploredRoute", StringComparison.OrdinalIgnoreCase);
                if (targetUnderFog)
                {
                    return $"## Route Preview for Army `{army.ArmyGuid}` ({army.Column},{army.Row}) -> ({targetX},{targetY}): **TARGET UNDER FOG — PREVIEW WITHHELD**\n" +
                           "- Fog-of-war fairness: **target under fog — preview withheld** (no route steps, no unexplored-tile coordinates and no turn count are disclosed). Explore toward the destination first (move to an explored frontier hex or use `auto_explore`), then call `map_route` again.\n" +
                           "- Engine Diagnostic: UnexploredTarget or UnexploredRoute.";
                }
                hexMap.TryGetValue(targetTile, out var blockedDestHex);
                var blockedDestTerr = blockedDestHex != null
                    ? view.Map.ExploredTerritories.FirstOrDefault(t => t.TerritoryIndex == blockedDestHex.TerritoryIndex)
                    : null;
                var (sanitizedDiag, extraBlockNote) = DiagnoseForeignBlockedDestination(
                    view, army, blockedDestHex, blockedDestTerr, targetX, targetY, diagnostic, forMoveOrder: false);
                if (string.IsNullOrEmpty(extraBlockNote) &&
                    blockedDestHex != null &&
                    IsDeepWaterHex(blockedDestHex) &&
                    (army.CanLostAtSea || (army.AvailableUnitTags?.Any(t => t.Contains("CoastalVessel", StringComparison.OrdinalIgnoreCase)) ?? false)))
                {
                    extraBlockNote = $"\n- **Coastal Hull / DeepWater Blocker**: Destination `({targetX},{targetY})` (Terr#{blockedDestHex.TerritoryIndex}) is `DeepWater` Ocean and Army `{army.ArmyGuid}` reports `CoastalVessel` / `CanLostAtSea=True` — route via `CoastalWater`/`ShallowWater` hexes, or inspect ocean-hull naval upgrades in `view_panel(tab=\"research\")`.";
                }
                return $"## Route Preview for Army `{army.ArmyGuid}` ({army.Column},{army.Row}) -> ({targetX},{targetY}): **BLOCKED**\n- Engine Diagnostic: {sanitizedDiag}{extraBlockNote}";
            }

            // Batch 1 (P0-A) T6 bridge contract: a successful preview always carries the EXPLORED PREFIX in
            // `Steps` (TruncatedByUnexplored marks a fog-stopped route). Render only that prefix — never a
            // fog-of-war coordinate, and never a total step/turn count beyond the frontier.
            if (enginePreview.Steps != null && enginePreview.Steps.Count > 0)
                return FormatExploredRoutePreview(view, army, targetX, targetY, targetTile, hexMap, enginePreview, maxDeepWaterCoords, highCapacity);

            // Legacy fallback: pre-T6 bridge responses (and offline DTO fixtures) only carry StepTileIndices.
            // Older builds included the entire path. Stop at the first unknown cell.
            if (enginePreview.StepTileIndices == null || enginePreview.StepTileIndices.Count == 0)
                return "Route preview unavailable. No explored steps were returned.";
            int expWaterSteps = 0;
            int expDeepWaterSteps = 0;
            int expRiverSteps = 0;
            bool truncated = enginePreview.TruncatedByUnexplored || enginePreview.StepTileIndices[^1] != targetTile;
            var deepWaterCoords = new List<string>();
            var visibleForeignOnPath = new List<string>();
            var ownArmiesOnPath = new List<string>();
            bool anyHostileForeignOnPath = false;
            var visibleForeignByTile = view.Military.VisibleForeignArmies
                .GroupBy(fa => fa.TileIndex)
                .ToDictionary(g => g.Key, g => g.First());
            var ownArmyByTile = view.Military.OwnArmies
                .Where(oa => oa.ArmyGuid != army.ArmyGuid)
                .GroupBy(oa => oa.TileIndex)
                .ToDictionary(g => g.Key, g => g.First());
            var annotatedSteps = new List<string>(enginePreview.StepTileIndices.Count);
            foreach (int ti in enginePreview.StepTileIndices)
            {
                if (!hexMap.TryGetValue(ti, out var sh))
                {
                    truncated = true;
                    break;
                }
                string coord = $"({ti % m.WorldWidth},{ti / m.WorldWidth})";
                string occStepTag = string.Empty;
                if (visibleForeignByTile.TryGetValue(ti, out var stepFa))
                {
                    bool hostile = AtWarWithFormationOwner(view, stepFa);
                    if (hostile) anyHostileForeignOnPath = true;
                    occStepTag += FormatVisibleForeignArmyStepTag(view, stepFa, hostile, ti == targetTile);
                    visibleForeignOnPath.Add(FormatVisibleForeignArmySummaryItem(view, coord, stepFa, ti == targetTile));
                }
                if (ownArmyByTile.TryGetValue(ti, out var stepOa))
                {
                    occStepTag += FormatOwnArmyStepTag(stepOa, ti == targetTile);
                    ownArmiesOnPath.Add($"{coord}: Own Army `{stepOa.ArmyGuid}` (Str=`{ViewerUnitFacts.Measure(stepOa.CombatStrengthExact,stepOa.CombatStrength)}`, Units=`{stepOa.Units.Count}`)");
                }
                if (sh.IsWater)
                {
                    expWaterSteps++;
                    if (IsDeepWaterHex(sh))
                    {
                        expDeepWaterSteps++;
                        deepWaterCoords.Add(coord);
                        annotatedSteps.Add($"{coord}[DeepWater]{occStepTag}");
                    }
                    else
                    {
                        annotatedSteps.Add($"{coord}[Coast]{occStepTag}");
                    }
                }
                else if (NormalizeHasRiver(sh))
                {
                    expRiverSteps++;
                    annotatedSteps.Add($"{coord}[River]{occStepTag}");
                }
                else
                {
                    annotatedSteps.Add($"{coord}{occStepTag}");
                }
            }

            hexMap.TryGetValue(targetTile, out var legacyDestTileObj);
            bool foreignUrbanBlocked = TryDescribeForeignUrbanDestinationBlock(
                view, army, legacyDestTileObj, targetX, targetY, out string foreignUrbanWarn);
            bool lethalDeepWater = expDeepWaterSteps > 0 && army.CanLostAtSea;
            string statusHeader = foreignUrbanBlocked
                ? "**BLOCKED FOR `move_army` — FOREIGN CITY / BUILT DISTRICT DESTINATION**"
                : (lethalDeepWater
                    ? "**REACHABLE — DEEP WATER / LOST-AT-SEA HAZARD (`CanLostAtSea=True`)**"
                    : (visibleForeignOnPath.Count > 0
                        ? "**REACHABLE (INTERSECTS VISIBLE FOREIGN ARMY ON ROUTE)**"
                        : "**REACHABLE**"));
            if (truncated)
                statusHeader = "**ROUTE TRUNCATED AT UNEXPLORED FRONTIER**" +
                    (lethalDeepWater ? " **DEEP WATER / LOST-AT-SEA HAZARD**" : "");

            var routeSb = new StringBuilder(512);
            routeSb.AppendLine($"## Route Preview for Army `{army.ArmyGuid}` ({army.Column},{army.Row}) -> ({targetX},{targetY}): {statusHeader}");
            routeSb.AppendLine(truncated
                ? $"- Explored prefix: `{annotatedSteps.Count}` step(s). Destination reachability, remaining steps and ETA are unknown."
                : $"- **Total Steps**: `{annotatedSteps.Count}` hexes | **Engine Turns Required**: `{enginePreview.TurnsRequired}` turn(s) | ExploredWater=`{expWaterSteps}` (DeepWater=`{expDeepWaterSteps}`), ExploredRiver=`{expRiverSteps}`");
            if (!truncated && !foreignUrbanBlocked)
            {
                routeSb.AppendLine(RouteScope);
                string note=CurrentForeignSite(view,legacyDestTileObj);
                if(note.Length>0)routeSb.AppendLine(note);
            }
            if (foreignUrbanBlocked)
            {
                routeSb.AppendLine(foreignUrbanWarn);
            }
            if (visibleForeignOnPath.Count > 0)
            {
                routeSb.AppendLine(FormatVisibleForeignArmyRouteWarning(visibleForeignOnPath, anyHostileForeignOnPath));
            }
            if (ownArmiesOnPath.Count > 0)
            {
                routeSb.AppendLine(FormatOwnArmyOnPathWarning(ownArmiesOnPath, view.Military.ArmyMaximumSize));
            }
            if (legacyDestTileObj != null &&
                string.Equals(legacyDestTileObj.VisibilityState, "ExploredFogged", StringComparison.OrdinalIgnoreCase))
            {
                routeSb.AppendLine($"- **[EXPLORED FOG NOTICE]**: Destination `({targetX},{targetY})` is currently `ExploredFogged` (outside active unit sight) — unseen foreign armies/wildlife under Fog of War cannot be previewed until scouted.");
            }
            if (lethalDeepWater)
            {
                string sampleDeep = FormatDeepWaterSample(deepWaterCoords, DefaultRouteDeepWaterSampleLimit, maxDeepWaterCoords, highCapacity);
                string cureNote = EnginePanelInspector.CurrentSeaRisk(army);
                routeSb.AppendLine($"- **[DEEP WATER / LOST-AT-SEA WARNING]**: Route enters `{expDeepWaterSteps}` explored `DeepWater` Ocean hex(es) `[{sampleDeep}]` while Army `{army.ArmyGuid}` has `CanLostAtSea={army.CanLostAtSea}` ({cureNote}). Following this route risks `ArmyLostAtSea` attrition and unit destruction!");
            }
            routeSb.Append($"- **Path**: {string.Join(" -> ", annotatedSteps)}");
            return routeSb.ToString();
        }

        // Local explored-hex BFS pathfinder fallback (100% FoW-safe: uses only view.Map.ExploredHexTiles!)
        if (hexMap.TryGetValue(targetTile, out var destHex))
        {
            if (destHex.IsWater && !army.CanMoveOnWater)
            {
                string embarkHint = ActionAvailabilityEvaluator.SupportsBridgeVersion(view, 0, 6, 17)
                    ? "Check land-army embarkation unlocks in `view_panel(tab=\"research\")`."
                    : "Check land-army embarkation unlocks in `view_panel(tab=\"research\")` (standard ruleset: `Trade Expeditions`).";
                return $"## Route Preview for Army `{army.ArmyGuid}` ({army.Column},{army.Row}) -> ({targetX},{targetY}): **BLOCKED (`Reachable=False`)**\n- **Blocking Rule**: Destination is water (`{destHex.MovementType}`) and Army `{army.ArmyGuid}` has `CanMoveOnWater=False`. {embarkHint}";
            }
            if (destHex.NodeFlags == null || !destHex.NodeFlags.Contains("Stoppable", StringComparison.OrdinalIgnoreCase))
                return $"## Route Preview for Army `{army.ArmyGuid}` ({army.Column},{army.Row}) -> ({targetX},{targetY}): **BLOCKED (`Reachable=False`)**\n- **Blocking Rule**: Destination hex is impassable (`{StripPrefix(destHex.TerrainType, "TerrainType_")}`).";
        }

        bool isPureNaval = string.Equals(army.SpawnType, "Naval", StringComparison.OrdinalIgnoreCase) ||
                           string.Equals(army.SpawnType, "Maritime", StringComparison.OrdinalIgnoreCase) ||
                           (army.IsOnWater && army.Units.Count > 0 && army.Units.All(u => u.LandSpeed <= 0.01f && !u.IsEmbarked));
        int approxDist = EstimateWrappedHexDistance(army.Column, army.Row, targetX, targetY, m.WorldWidth, m.WorldWrap);
        var (bfsPath, touchedCloud, touchedWaterBarrier) = TryFindExploredHexPath(
            army.TileIndex, targetTile, army.CanMoveOnWater, isPureNaval, terrainOnly, hexMap, m.WorldWidth, m.WorldHeight, m.WorldWrap);

        if (bfsPath != null && bfsPath.Count > 0)
        {
            int steps = bfsPath.Count - 1;
            int waterSteps = 0;
            int deepWaterSteps = 0;
            int riverSteps = 0;
            for (int si = 1; si < bfsPath.Count; si++)
            {
                if (hexMap.TryGetValue(bfsPath[si], out var sh))
                {
                    if (sh.IsWater)
                    {
                        waterSteps++;
                        if ((sh.MovementType?.Contains("DeepWater", StringComparison.OrdinalIgnoreCase) ?? false) ||
                            (sh.TerrainType?.Contains("Ocean", StringComparison.OrdinalIgnoreCase) ?? false))
                        {
                            deepWaterSteps++;
                        }
                    }
                    else if (NormalizeHasRiver(sh)) riverSteps++;
                }
            }
            bool deepSeaDanger = deepWaterSteps > 0 && army.CanLostAtSea;
            string deepWarn = deepSeaDanger
                ? $" | **[DEEP WATER WARNING: `{deepWaterSteps}` DeepWater hex(es) on path — this army has `CanLostAtSea=True`. Check current damage and the deep-water timer in the military panel]**"
                : "";
            string terrainNote = isPureNaval
                ? (waterSteps > 0 ? $" (Naval WaterHexes=`{waterSteps}`, DeepWaterHexes=`{deepWaterSteps}`){deepWarn}" : "")
                : ((waterSteps > 0 || riverSteps > 0)
                    ? $" (WaterHexes=`{waterSteps}`, DeepWaterHexes=`{deepWaterSteps}`, RiverHexes=`{riverSteps}` — embarking Land->Water without a Harbor or entering a roadless River hex consumes remaining turn MP){deepWarn}"
                    : "");
            var bfsForeignByTile = view.Military.VisibleForeignArmies
                .GroupBy(fa => fa.TileIndex)
                .ToDictionary(g => g.Key, g => g.First());
            var bfsOwnByTile = view.Military.OwnArmies
                .Where(oa => oa.ArmyGuid != army.ArmyGuid)
                .GroupBy(oa => oa.TileIndex)
                .ToDictionary(g => g.Key, g => g.First());
            var bfsForeignOnPath = new List<string>();
            var bfsOwnOnPath = new List<string>();
            bool bfsAnyHostileForeign = false;
            var bfsStepLabels = new List<string>(bfsPath.Count);
            for (int bi = 0; bi < bfsPath.Count; bi++)
            {
                int ti = bfsPath[bi];
                string coord = $"({ti % m.WorldWidth},{ti / m.WorldWidth})";
                string occTag = string.Empty;
                if (bi > 0)
                {
                    if (bfsForeignByTile.TryGetValue(ti, out var bFa))
                    {
                        bool hostile = AtWarWithFormationOwner(view, bFa);
                        if (hostile) bfsAnyHostileForeign = true;
                        occTag += FormatVisibleForeignArmyStepTag(view, bFa, hostile, ti == targetTile);
                        bfsForeignOnPath.Add(FormatVisibleForeignArmySummaryItem(view, coord, bFa, ti == targetTile));
                    }
                    if (bfsOwnByTile.TryGetValue(ti, out var bOa))
                    {
                        occTag += FormatOwnArmyStepTag(bOa, ti == targetTile);
                        bfsOwnOnPath.Add($"{coord}: Own Army `{bOa.ArmyGuid}` (Str=`{ViewerUnitFacts.Measure(bOa.CombatStrengthExact,bOa.CombatStrength)}`, Units=`{bOa.Units.Count}`)");
                    }
                }
                bfsStepLabels.Add($"{coord}{occTag}");
            }
            string pathStr = string.Join(" -> ", bfsStepLabels);
            string bfsArmyWarn = (bfsForeignOnPath.Count > 0
                ? $"\n{FormatVisibleForeignArmyRouteWarning(bfsForeignOnPath, bfsAnyHostileForeign)}"
                : string.Empty) +
                (bfsOwnOnPath.Count > 0
                    ? $"\n{FormatOwnArmyOnPathWarning(bfsOwnOnPath, view.Military.ArmyMaximumSize)}"
                    : string.Empty);
            var terrLookup = view.Map.ExploredTerritories.ToDictionary(t => t.TerritoryIndex, t => t);
            var foreignTerrsOnPath = bfsPath.Skip(1)
                .Select(ti => hexMap.TryGetValue(ti, out var ph) ? ph.TerritoryIndex : -1)
                .Distinct()
                .Where(tIdx => tIdx >= 0 && terrLookup.TryGetValue(tIdx, out var ft) && ft.OwnerEmpireIndex >= 0 && ft.OwnerEmpireIndex != m.EmpireIndex)
                .Select(tIdx =>
                {
                    var ft = terrLookup[tIdx];
                    string borderState = ClassifyForeignBorderStatus(view, ft.OwnerEmpireIndex!.Value);
                    return (Label: $"Terr#{ft.TerritoryIndex}(Owner=E{ft.OwnerEmpireIndex}, {borderState}, Status={MapIdentity.Status(ft)})", BorderState: borderState);
                })
                .ToList();
            string borderWarn = string.Empty;
            if (foreignTerrsOnPath.Count > 0 && ActionAvailabilityEvaluator.SupportsBridgeVersion(view,0,6,16))
            {
                borderWarn = "\n- The terrain path crosses another empire's territory. Movement rights, occupied tiles and stopping permission are checked by the game.";
            }
            else if (foreignTerrsOnPath.Count > 0)
            {
                string list = string.Join(", ", foreignTerrsOnPath.Select(x => x.Label));
                bool anyClosed = foreignTerrsOnPath.Any(x => x.BorderState == "ClosedBorders");
                bool allAtWar = foreignTerrsOnPath.All(x => x.BorderState == "AtWar");
                bool allMinorOpen = foreignTerrsOnPath.All(x => x.BorderState == "MinorOpenLand");
                borderWarn = allAtWar
                    ? $"\n- **Wartime Territory Notice**: Path traverses enemy territory `[{list}]` (at War — borders are NOT closed, so open hexes are enterable, while enemy built districts/fortified City hexes block `move_army`; step onto an adjacent open hex and use `attack` to siege/assault)."
                    : (allMinorOpen
                        ? $"\n- **Independent People Territory Notice**: Path traverses Independent People territory `[{list}]` — open non-district land IS traversable, while built Independent People City/District tiles block `move_army` (route around built districts on open land)."
                        : (!anyClosed
                            ? $"\n- **Foreign Territory Notice**: Path traverses foreign territory `[{list}]` (`OpenBorders`/War/Independent People — borders are NOT closed on open land, while foreign built City/District hexes block `move_army`)."
                            : $"\n- **Border / Fortification Notice**: Path traverses closed-border territory `[{list}]` — closed borders or built foreign City/District hexes will reject `move_army` in Sandbox (step to an adjacent border hex, sign `OpenBorders`, or use `attack` only for hostile combat/siege)."));
            }
            hexMap.TryGetValue(targetTile, out var bfsDestHex);
            bool bfsUrbanBlocked = TryDescribeForeignUrbanDestinationBlock(view, army, bfsDestHex, targetX, targetY, out string bfsUrbanWarn);
            var pathTerrIds = bfsPath.Skip(1)
                .Select(ti => hexMap.TryGetValue(ti, out var ph) ? ph.TerritoryIndex : -1)
                .Where(tIdx => tIdx >= 0)
                .ToHashSet();
            var activeBattleOnPath = FindActiveBattleInTerritories(view, pathTerrIds, hexMap);
            string siegeWarn = activeBattleOnPath != null
                ? $"\n- **Active Battle / Siege Arena Notice**: Path enters territory with Active Battle/Siege `battleId={activeBattleOnPath.BattleGuid}` (`State={activeBattleOnPath.BattleState}`) — HUMANKIND locks multi-hex battlefield/siege arena tiles against normal `move_army` traversal until the battle or siege resolves!"
                : string.Empty;
            string bfsHeader = bfsUrbanBlocked
                ? "**BLOCKED FOR `move_army` — FOREIGN CITY / BUILT DISTRICT DESTINATION**"
                : (bfsForeignOnPath.Count > 0
                    ? "**REACHABLE (INTERSECTS VISIBLE FOREIGN ARMY ON ROUTE)**"
                    : "**REACHABLE (`Reachable=True`)**");
            if (!terrainOnly && ActionAvailabilityEvaluator.SupportsBridgeVersion(view,0,6,16))
                bfsHeader="**TERRAIN PATH ONLY — engine movement unverified**";
            if (terrainOnly && !bfsUrbanBlocked) bfsHeader = "**KNOWN TERRAIN ONLY — movement unverified outside live vision**";
            string bfsUrbanLine = bfsUrbanBlocked ? $"\n{bfsUrbanWarn}" : string.Empty;
            return $"## Route Preview for Army `{army.ArmyGuid}` ({army.Column},{army.Row}) -> ({targetX},{targetY}): {bfsHeader}\n" +
                   (terrainOnly ? "- Shortest known terrain path by hex count. Roads, occupancy and travel time under fog are unknown.\n" : $"- **Local terrain search** (engine preview unavailable). {RouteScope}\n") +
                   $"- **Explored Walkable Path**: `{steps}` hex step(s){terrainNote} | Army Current MP=`{ViewerUnitFacts.Number(EnginePanelInspector.RemainingMovement(army)*army.MovementSpeed)}/{ViewerUnitFacts.Number(army.MovementSpeed)}`{bfsUrbanLine}{bfsArmyWarn}\n" +
                   $"- **Path**: {pathStr}{borderWarn}{siegeWarn}";
        }

        if (terrainOnly)
            return "KNOWN TERRAIN ONLY — no continuous explored path found for this army. Movement and travel time remain unverified.";
        if (!touchedCloud)
        {
            string embarkNote = ActionAvailabilityEvaluator.SupportsBridgeVersion(view, 0, 6, 17)
                ? "check embarkation unlocks in `view_panel(tab=\"research\")`"
                : "check embarkation unlocks in `view_panel(tab=\"research\")` (standard ruleset: `Trade Expeditions`)";
            string whyBlocked = (!army.CanMoveOnWater && touchedWaterBarrier)
                ? $"Water-separated landmass / coastal barrier while Army `{army.ArmyGuid}` has `CanMoveOnWater=False` ({embarkNote})."
                : "Enclosed by impassable cliffs (`!CLIFF`), mountains, or non-traversable terrain across all explored directions.";
            return $"## Route Preview for Army `{army.ArmyGuid}` ({army.Column},{army.Row}) -> ({targetX},{targetY}): **BLOCKED (`Reachable=False`)**\n" +
                   $"- **Straight Hex Distance**: `{approxDist}` hexes | **Blocking Rule**: {whyBlocked}";
        }

        string visNote = hexMap.TryGetValue(targetTile, out var dh)
            ? $"Explored ({StripPrefix(dh.TerrainType, "TerrainType_")}, Elev={dh.Elevation}{(NormalizeHasRiver(dh) ? ", River [entering a River hex without roads consumes all remaining MP for the turn]" : "")}, Terr#{dh.TerritoryIndex}, MoveCost={MovementCostText(dh)})"
            : "Unexplored Cloud (engine A* will route dynamically if passable)";
        string waterWarn = (!army.CanMoveOnWater && touchedWaterBarrier)
            ? $"\n- **Embarkation Notice**: No fully-explored land bridge connects `({army.Column},{army.Row})` to `({targetX},{targetY})` yet (coastal water borders encountered while `CanMoveOnWater=False`; check embarkation unlocks in `view_panel(tab=\"research\")`)."
            : string.Empty;
        return $"## Route Preview for Army `{army.ArmyGuid}` ({army.Column},{army.Row}) -> ({targetX},{targetY}): **UNCONFIRMED THROUGH CLOUD (`Reachable=UnexploredFrontier`)**\n" +
               $"- **Straight Hex Distance**: `{approxDist}` steps | **Target Status**: {visNote}{waterWarn}";
    }

    /// <summary>
    /// Batch 1 (P0-A) T6/T7: renders the EXPLORED PREFIX of an engine route preview
    /// (<see cref="RoutePreviewResponseDto.Steps"/>). Guarantees:
    ///  - only explored steps are printed (the bridge never emits an unexplored step);
    ///  - when <see cref="RoutePreviewResponseDto.TruncatedByUnexplored"/> is set, the preview stops at the
    ///    frontier and the hidden remainder (unexplored coordinates / hazards / true total turns) is withheld;
    ///  - per-step engine TurnIndex / IsEmbarkation / CrossesRiver are surfaced, while the movement-point
    ///    values are explicitly labelled Estimated (the engine exposes no per-step remaining MP).
    /// </summary>
    private static string FormatExploredRoutePreview(
        EmpireCompleteHumanView view,
        ArmyCompleteState army,
        int targetX,
        int targetY,
        int targetTile,
        Dictionary<int, HexTileCompleteState> hexMap,
        RoutePreviewResponseDto preview,
        int? maxDeepWaterCoords = null,
        bool highCapacity = false)
    {
        var m = view.Meta;
        // Recheck all fields against this player's map even if the Bridge claims success.
        // Use only the contiguous prefix. A later explored cell must never resume the route.
        var steps = preview.Steps.TakeWhile(step => step != null && step.IsExplored &&
            hexMap.TryGetValue(step.TileIndex, out var cell) &&
            cell.Column == step.Column && cell.Row == step.Row).ToList();
        if (steps.Count == 0)
            return "Route preview withheld at unexplored frontier. No explored prefix is available.";
        var visibleForeignByTile = view.Military.VisibleForeignArmies
            .GroupBy(fa => fa.TileIndex)
            .ToDictionary(g => g.Key, g => g.First());
        var ownArmyByTile = view.Military.OwnArmies
            .Where(oa => oa.ArmyGuid != army.ArmyGuid)
            .GroupBy(oa => oa.TileIndex)
            .ToDictionary(g => g.Key, g => g.First());

        int waterSteps = 0;
        int deepWaterSteps = 0;
        int riverCrossSteps = 0;
        int embarkSteps = 0;
        var deepWaterCoords = new List<string>();
        var visibleForeignOnPath = new List<string>();
        var ownArmiesOnPath = new List<string>();
        bool anyHostileForeignOnPath = false;
        var turnSegments = new List<string>();
        var currentSegment = new StringBuilder(160);
        int currentTurn = int.MinValue;
        foreach (var step in steps)
        {
            string coord = $"({step.Column},{step.Row})";
            string tags = string.Empty;
            if (step.CrossesRiver==true)
            {
                riverCrossSteps++;
                tags += "[CrossesRiver]";
            }
            if (step.IsEmbarkation)
            {
                embarkSteps++;
                tags += step.ConsumesRemainingMovement.HasValue ? "[Embark/disembark]" : "[Embark:FullTurnMP]";
            }
            if (step.ConsumesRemainingMovement==true)tags+="[Consumes remaining movement]";
            if (step.RequiresFullMovement==true)tags+="[Full movement required]";
            if (visibleForeignByTile.TryGetValue(step.TileIndex, out var stepFa))
            {
                bool hostile = AtWarWithFormationOwner(view, stepFa);
                if (hostile) anyHostileForeignOnPath = true;
                tags += FormatVisibleForeignArmyStepTag(view, stepFa, hostile, step.TileIndex == targetTile);
                visibleForeignOnPath.Add(FormatVisibleForeignArmySummaryItem(view, coord, stepFa, step.TileIndex == targetTile));
            }
            if (ownArmyByTile.TryGetValue(step.TileIndex, out var stepOa))
            {
                tags += FormatOwnArmyStepTag(stepOa, step.TileIndex == targetTile);
                ownArmiesOnPath.Add($"{coord}: Own Army `{stepOa.ArmyGuid}` (Str=`{ViewerUnitFacts.Measure(stepOa.CombatStrengthExact,stepOa.CombatStrength)}`, Units=`{stepOa.Units.Count}`)");
            }
            if (hexMap.TryGetValue(step.TileIndex, out var sh))
            {
                if (sh.IsWater)
                {
                    waterSteps++;
                    if (IsDeepWaterHex(sh) && !deepWaterCoords.Contains(coord))
                    {
                        deepWaterSteps++;
                        deepWaterCoords.Add(coord);
                    }
                }
            }
            if (step.TurnIndex != currentTurn)
            {
                if (currentSegment.Length > 0)
                    turnSegments.Add(currentSegment.ToString());
                currentSegment.Clear();
                currentTurn = step.TurnIndex;
                currentSegment.Append($"T{step.TurnIndex}: ");
            }
            else
            {
                currentSegment.Append(" -> ");
            }
            currentSegment.Append($"{coord} EnterCostMp~`{step.EnterCostMp:0.#}`, RemainingMpAfter~`{step.RemainingMpAfter:0.#}`{tags}");
        }
        if (currentSegment.Length > 0)
            turnSegments.Add(currentSegment.ToString());

        hexMap.TryGetValue(targetTile, out var destTileObj);
        bool foreignUrbanBlocked = TryDescribeForeignUrbanDestinationBlock(
            view, army, destTileObj, targetX, targetY, out string foreignUrbanWarn);
        bool lethalDeepWater = deepWaterSteps > 0 && army.CanLostAtSea;
        bool truncated = preview.TruncatedByUnexplored || steps.Count != preview.Steps.Count ||
                         steps[^1].TileIndex != targetTile;
        string statusHeader = foreignUrbanBlocked
            ? "**BLOCKED FOR `move_army` — FOREIGN CITY / BUILT DISTRICT DESTINATION**"
            : (lethalDeepWater
                ? "**REACHABLE — DEEP WATER / LOST-AT-SEA HAZARD (`CanLostAtSea=True`)**"
                : (visibleForeignOnPath.Count > 0
                    ? "**REACHABLE (INTERSECTS VISIBLE FOREIGN ARMY ON ROUTE)**"
                    : "**REACHABLE**"));
        if (truncated) statusHeader = "**ROUTE TRUNCATED AT UNEXPLORED FRONTIER**";

        var routeSb = new StringBuilder(1024);
        routeSb.AppendLine($"## Route Preview for Army `{army.ArmyGuid}` ({army.Column},{army.Row}) -> ({targetX},{targetY}): {statusHeader}");
        string truncatedTag = truncated ? " | **TRUNCATED AT UNEXPLORED FRONTIER**" : string.Empty;
        if (!truncated && !foreignUrbanBlocked)
        {
            routeSb.AppendLine(RouteScope);
            string note=CurrentForeignSite(view,destTileObj);
            if(note.Length>0)routeSb.AppendLine(note);
        }
        routeSb.AppendLine($"- **Explored Route Segment**: `{steps.Count}` explored step(s), EngineTurns(explored prefix)=`{steps.Max(step => step.TurnIndex)}` turn(s) | ExploredWater=`{waterSteps}` (DeepWater=`{deepWaterSteps}`), RiverCrossings=`{riverCrossSteps}`, Embarkations=`{embarkSteps}`{truncatedTag}");
        if (foreignUrbanBlocked)
        {
            routeSb.AppendLine(foreignUrbanWarn);
        }
        if (truncated)
        {
            string boundaryPart = $" at last explored frontier hex `({steps[^1].Column},{steps[^1].Row})`";
            routeSb.AppendLine($"- **[ROUTE TRUNCATED AT UNEXPLORED FRONTIER]**: route truncated at unexplored frontier — the preview stops{boundaryPart}; the remaining route stays under unexplored fog (its coordinates, terrain hazards and the true total turn count are withheld for fog-of-war fairness). The engine may still execute a legal `move_army` order toward an explored destination.");
        }
        if (visibleForeignOnPath.Count > 0)
        {
            routeSb.AppendLine(FormatVisibleForeignArmyRouteWarning(visibleForeignOnPath, anyHostileForeignOnPath));
        }
        if (ownArmiesOnPath.Count > 0)
        {
            routeSb.AppendLine(FormatOwnArmyOnPathWarning(ownArmiesOnPath, view.Military.ArmyMaximumSize));
        }
        if (destTileObj != null &&
            string.Equals(destTileObj.VisibilityState, "ExploredFogged", StringComparison.OrdinalIgnoreCase))
        {
            routeSb.AppendLine($"- **[EXPLORED FOG NOTICE]**: Destination `({targetX},{targetY})` is currently `ExploredFogged` (outside active unit sight) — unseen foreign armies/wildlife under Fog of War cannot be previewed until scouted.");
        }
        if (lethalDeepWater)
        {
            string sampleDeep = FormatDeepWaterSample(deepWaterCoords, DefaultRouteDeepWaterSampleLimit, maxDeepWaterCoords, highCapacity);
            string cureNote = EnginePanelInspector.CurrentSeaRisk(army);
            routeSb.AppendLine($"- **[DEEP WATER / LOST-AT-SEA WARNING]**: Explored prefix enters `{deepWaterSteps}` explored `DeepWater` Ocean hex(es) `[{sampleDeep}]` while Army `{army.ArmyGuid}` has `CanLostAtSea={army.CanLostAtSea}` ({cureNote}). Following this route risks `ArmyLostAtSea` attrition and unit destruction!");
        }
        string embarkNote = embarkSteps > 0 && steps.All(s=>!s.ConsumesRemainingMovement.HasValue)
            ? " Non-Harbor `[Embark:FullTurnMP]` Land<->Water transitions require full-turn MP and consume remaining turn MP (cannot execute mid-turn on partial MP; engine schedules them on the next turn if MP is already partially spent)."
            : string.Empty;
        routeSb.AppendLine($"- **Estimation Note**: `TurnIndex`/`IsEmbarkation`/`CrossesRiver` are engine pathfinder values; `EnterCostMp` and `RemainingMpAfter` are **Estimated** (the engine exposes no per-step remaining MP, and a clamped overspend under-reports the entry cost).{embarkNote}");
        routeSb.Append($"- **Path (per-turn MP segments)**: {string.Join(" | ", turnSegments)}");
        return routeSb.ToString();
    }

    private static bool AtWarWithFormationOwner(EmpireCompleteHumanView view,ArmyCompleteState fa) =>
        fa!=null && view.Diplomacy?.MajorRelations?.Any(r=>r!=null && r.OtherEmpireIndex==fa.OwnerEmpireIndex &&
            r.IsAtWar==true)==true;

    private static string ClassifyForeignArmyRoutePosture(EmpireCompleteHumanView view, ArmyCompleteState fa)
    {
        if (fa == null) return "Unknown";
        var major = view.Diplomacy?.MajorRelations?.FirstOrDefault(r => r.OtherEmpireIndex == fa.OwnerEmpireIndex);
        if (major != null)
        {
            if (major.IsAtWar==true || string.Equals(major.DiplomaticState, "War", StringComparison.OrdinalIgnoreCase))
                return "AtWar";
            return string.IsNullOrWhiteSpace(major.DiplomaticState) ? "Unknown" : major.DiplomaticState;
        }
        var minor = view.Diplomacy?.KnownMinorFactions?.FirstOrDefault(m => m.MinorEmpireIndex == fa.OwnerEmpireIndex);
        if (minor != null)
            return minor.IsPeaceful==true ? "PeacefulMinor" : minor.IsPeaceful==false ? "Minor, Peaceful=False" : "Unknown";
        if (OfficialEnglishLocalization.IsWildlifeArmy(fa))
            return "Wildlife";
        return "Unknown";
    }

    private static string FormatVisibleForeignArmyStepTag(
        EmpireCompleteHumanView view,
        ArmyCompleteState fa,
        bool hostile,
        bool isDestination)
    {
        string fActor = OfficialEnglishLocalization.FormatEmpireActorLabel(view, fa.OwnerEmpireIndex);
        string posture = ClassifyForeignArmyRoutePosture(view, fa);
        string role = isDestination ? "dest" : "intermediate";
        string rule = hostile ? "at war" : "check movement and attack permissions separately";
        return $"[VisibleForeignArmy:{fa.ArmyGuid}({fActor},{posture},Str={ViewerUnitFacts.Measure(fa.CombatStrengthExact,fa.CombatStrength)};{role}—{rule})]";
    }

    private static string FormatVisibleForeignArmySummaryItem(
        EmpireCompleteHumanView view,
        string coord,
        ArmyCompleteState fa,
        bool isDestination)
    {
        string fActor = OfficialEnglishLocalization.FormatEmpireActorLabel(view, fa.OwnerEmpireIndex);
        string posture = ClassifyForeignArmyRoutePosture(view, fa);
        string posKind = isDestination ? "destination" : "intermediate";
        return $"{coord} ({posKind}): {fActor} Army `{fa.ArmyGuid}` ({posture}, Str=`{ViewerUnitFacts.Measure(fa.CombatStrengthExact,fa.CombatStrength)}`)";
    }

    private static string FormatOwnArmyStepTag(ArmyCompleteState oa, bool isDestination)
    {
        string role = isDestination ? "dest—cannot stop" : "intermediate—pass-through only, cannot stack/stop";
        return $"[OCCUPIED:OwnArmy:{oa.ArmyGuid}(Str={ViewerUnitFacts.Measure(oa.CombatStrengthExact,oa.CombatStrength)},Units={oa.Units.Count};{role})]";
    }

    private static string FormatOwnArmyOnPathWarning(IReadOnlyList<string> ownArmiesOnPath, float? maxStackSize)
    {
        string list = string.Join("; ", ownArmiesOnPath);
        return $"- **[OWN ARMY ON PATH]**: Route passes through your own army tile(s) `[{list}]` — two own armies cannot stack/stop on the same hex (pass-through requires enough MP to exit the hex on the same turn; otherwise movement stops before it, or step adjacent and call `army_transfer(op=\"merge\")` if total units <= `{maxStackSize?.ToString("F0")??"unknown"}`).";
    }

    private static string FormatVisibleForeignArmyRouteWarning(IReadOnlyList<string> visibleForeignOnPath, bool anyHostileForeignOnPath)
    {
        string list = string.Join("; ", visibleForeignOnPath);
        string alert=anyHostileForeignOnPath ? " At least one owner is at war with you." : "";
        return $"- **[VISIBLE FOREIGN ARMY ON PATH]** Visible foreign army tiles `[{list}]`.{alert} Refresh the route and check the target before choosing an order.";
    }

    public static string ClassifyForeignBorderStatus(EmpireCompleteHumanView view, int ownerEmpireIndex)
    {
        var rel = view.Diplomacy?.MajorRelations?.FirstOrDefault(r => r.OtherEmpireIndex == ownerEmpireIndex);
        if (rel != null)
        {
            if (rel.IsAtWar==true || string.Equals(rel.DiplomaticState, "War", StringComparison.OrdinalIgnoreCase))
                return "AtWar";
            var access = DiplomaticViewerRules.ReadViewerAccess(view.Meta, rel);
            if (access != null) return access.CanCrossTerritory ? "OpenBorders" : "ClosedBorders";
            if (string.Equals(rel.DiplomaticState, "Alliance", StringComparison.OrdinalIgnoreCase) ||
                (rel.ActiveAgreements?.Contains("OpenBorder", StringComparison.OrdinalIgnoreCase) ?? false))
                return "OpenBorders";
            return "ClosedBorders";
        }
        var minor = view.Diplomacy?.KnownMinorFactions?.FirstOrDefault(mf => mf.MinorEmpireIndex == ownerEmpireIndex);
        if (minor != null)
            return "MinorOpenLand";
        return "ClosedBorders";
    }

    /// <summary>
    /// Shared single-source foreign-destination failure diagnostic for BOTH <c>map_route</c> and <c>move_army</c>
    /// (Patrol #111 FB#79 + Match 6 Patrol #17 FB#15): replaces misleading Bridge `(closed borders block entry)`
    /// text when War, OpenBorders, Independent People open-land traversal, or already-inside-territory movement
    /// applies, and surfaces the exact built foreign district (`Extension_Base_CityCenter`, etc.) or occupying army.
    /// </summary>
    public static (string SanitizedDiagnostic, string ExtraNote) DiagnoseForeignBlockedDestination(
        EmpireCompleteHumanView view,
        ArmyCompleteState? army,
        HexTileCompleteState? destHex,
        TerritoryCompleteState? dstTerr,
        int targetX,
        int targetY,
        string diagnostic,
        bool forMoveOrder)
    {
        dstTerr ??= destHex != null
            ? view.Map.ExploredTerritories.FirstOrDefault(t => t.TerritoryIndex == destHex.TerritoryIndex)
            : null;
        if (dstTerr?.OwnerEmpireIndex is not int ownerIdx || ownerIdx < 0 || ownerIdx == view.Meta.EmpireIndex)
            return (diagnostic, string.Empty);

        if (ActionAvailabilityEvaluator.SupportsBridgeVersion(view,0,6,16))
        {
            if (destHex==null || !IsLiveHexState(destHex.VisibilityState))return (diagnostic,string.Empty);
            string note=CurrentForeignSite(view,destHex);
            return (diagnostic,note.Length>0?" "+note:string.Empty);
        }
        string borderState = ClassifyForeignBorderStatus(view, ownerIdx);
        var occupyingForeign = destHex != null
            ? view.Military?.VisibleForeignArmies?.FirstOrDefault(fa => fa.TileIndex == destHex.TileIndex)
            : null;
        bool isDistrictOrCity = destHex != null && IsLiveHexState(destHex.VisibilityState) &&
                                (!string.IsNullOrWhiteSpace(destHex.DistrictName) ||
                                 (destHex.TerrainType?.Contains("City", StringComparison.OrdinalIgnoreCase) ?? false));
        string dLabel = isDistrictOrCity
            ? (!string.IsNullOrWhiteSpace(destHex!.DistrictName)
                ? OfficialEnglishLocalization.FormatDefinitionLabel(null, destHex.DistrictName)
                : (destHex.TerrainType ?? "CityTerrain"))
            : string.Empty;
        string blockerLabel = isDistrictOrCity
            ? $"built district {dLabel}"
            : (occupyingForeign != null ? $"occupying Foreign Army `{occupyingForeign.ArmyGuid}`" : "enemy City/fortification/army or terrain");
        bool armyAlreadyInside = army != null && army.TerritoryIndex == dstTerr.TerritoryIndex;

        if (borderState == "AtWar")
        {
            string fixedDiag = diagnostic.Replace(
                "(closed borders block entry)",
                $"(at War — borders are NOT closed; blocked by {blockerLabel})",
                StringComparison.OrdinalIgnoreCase);
            string note = forMoveOrder
                ? $" [Wartime Target Note: You are AT WAR with Empire #{ownerIdx} (borders are NOT closed) — `move_army` cannot stop on {blockerLabel} at `({targetX},{targetY})`; move onto an adjacent open hex and use `attack` to initiate siege/assault.] "
                : $"\n- **Wartime Blocker**: You are **AT WAR** with Empire #{ownerIdx} (borders are NOT closed; open hexes in Terr#{dstTerr.TerritoryIndex} are enterable). Destination `({targetX},{targetY})` is blocked for `move_army` by {blockerLabel} — move onto an adjacent open hex and call `attack` to initiate siege/assault.";
            return (fixedDiag, note);
        }

        if (borderState == "OpenBorders")
        {
            string fixedDiag = diagnostic.Replace(
                "(closed borders block entry)",
                $"(OpenBorders active — borders are NOT closed; blocked by {blockerLabel})",
                StringComparison.OrdinalIgnoreCase);
            string note;
            if (!forMoveOrder)
            {
                note = $"\n- **OpenBorders Blocker**: `OpenBorder`/`Alliance` is active with Empire #{ownerIdx} (borders are NOT closed on open land), but foreign built City/District tiles cannot be entered at Peace — route onto an adjacent open hex instead.";
            }
            else if (isDistrictOrCity)
            {
                note = $" [Foreign District/City Tile Note: `OpenBorder`/`Alliance` IS active with Empire #{ownerIdx} (borders are NOT closed), so Terr#{dstTerr.TerritoryIndex} is enterable on open land — however destination `({targetX},{targetY})` carries built foreign district {dLabel}, and HUMANKIND forbids entering peaceful foreign City/District tiles at Peace (route around built districts, or declare War to attack/ransack).] ";
            }
            else if (occupyingForeign != null)
            {
                note = $" [Occupied Hex Note: `OpenBorder`/`Alliance` IS active with Empire #{ownerIdx} (borders are NOT closed), but Foreign Army `{occupyingForeign.ArmyGuid}` occupies `({targetX},{targetY})` — pick an adjacent unoccupied hex.] ";
            }
            else
            {
                note = $" [OpenBorders Movement Note: `OpenBorder`/`Alliance` IS active with Empire #{ownerIdx} (borders are NOT closed), so Terr#{dstTerr.TerritoryIndex} is enterable on open land — destination `({targetX},{targetY})` is blocked by a foreign City/District tile along the route, Zone of Control, cliff, or water (inspect `map_hex`/`map_route`).] ";
            }
            return (fixedDiag, note);
        }

        if (borderState == "MinorOpenLand")
        {
            var minor = view.Diplomacy?.KnownMinorFactions?.FirstOrDefault(mf => mf.MinorEmpireIndex == ownerIdx);
            string mName = !string.IsNullOrWhiteSpace(minor?.Name) ? minor!.Name : $"Independent People #{ownerIdx}";
            string perm = !string.IsNullOrWhiteSpace(minor?.CurrentPermission) ? minor!.CurrentPermission : "None";
            bool hasNonAgg = perm.Contains("NonAggression", StringComparison.OrdinalIgnoreCase);
            string fixedDiag = diagnostic.Replace(
                "(closed borders block entry)",
                isDistrictOrCity
                    ? $"(Independent People {mName} — borders are NOT closed on open land; blocked by built district {dLabel})"
                    : $"(Independent People {mName} — borders are NOT closed on open land; blocked by built City/District tile, occupying army, ZoC, or terrain)",
                StringComparison.OrdinalIgnoreCase);
            string combatClause = hasNonAgg
                ? $"`NonAggression` is active with {mName} (route around built districts via open non-district hexes; `map_hex` marks blocked tiles `[ForeignDistrict:no-move_army]`)"
                : "route around built districts via open non-district hexes, or step onto an adjacent open hex and use `attack` for City siege/assault";
            string note = isDistrictOrCity
                ? (forMoveOrder
                    ? $" [Independent People Built-District Note: `{mName}` (Minor #{ownerIdx}, `Status={dstTerr.SettlementStatus}`, Permission=`{perm}`) does NOT enforce closed borders on open land — open non-district hexes in Terr#{dstTerr.TerritoryIndex} ARE traversable, but destination `({targetX},{targetY})` carries built Minor district {dLabel}, which HUMANKIND (`ValidateOrderGoTo_ValidateDestination`) forbids entering via `move_army` ({combatClause}).] "
                    : $"\n- **Independent People Built-District Blocker**: `{mName}` (Minor #{ownerIdx}, `Status={dstTerr.SettlementStatus}`, Permission=`{perm}`) does NOT enforce closed borders on open land — open non-district hexes in Terr#{dstTerr.TerritoryIndex} ARE traversable, but destination `({targetX},{targetY})` carries built Minor district {dLabel}, which blocks `move_army` ({combatClause}).")
                : (forMoveOrder
                    ? $" [Independent People Interior Note: `{mName}` (Minor #{ownerIdx}, Permission=`{perm}`) does NOT enforce closed borders on open land — destination `({targetX},{targetY})` is blocked by a built City/District tile, occupying army, Zone of Control, or impassable terrain (inspect `map_hex`/`map_route` for open non-district hexes).] "
                    : $"\n- **Independent People Interior Blocker**: `{mName}` (Minor #{ownerIdx}, Permission=`{perm}`) does NOT enforce closed borders on open land — destination `({targetX},{targetY})` is blocked by a built City/District tile, occupying army, Zone of Control, or impassable terrain.");
            return (fixedDiag, note);
        }

        if (armyAlreadyInside)
        {
            string fixedDiag = diagnostic.Replace(
                "(closed borders block entry)",
                isDistrictOrCity
                    ? $"(Army `{army!.ArmyGuid}` is ALREADY inside closed-border Terr#{dstTerr.TerritoryIndex}; blocked by built foreign district {dLabel} and closed-border interior restriction)"
                    : $"(Army `{army!.ArmyGuid}` is ALREADY inside closed-border Terr#{dstTerr.TerritoryIndex}; closed borders restrict interior movement/stopping — move toward an exit hex outside Terr#{dstTerr.TerritoryIndex})",
                StringComparison.OrdinalIgnoreCase);
            string districtClause = isDistrictOrCity
                ? $"Destination `({targetX},{targetY})` carries built foreign district {dLabel} (foreign City/District tiles cannot be entered via `move_army`), AND "
                : string.Empty;
            string note = forMoveOrder
                ? $" [Interior Closed-Border Note: Army `{army!.ArmyGuid}` is ALREADY inside closed-border Terr#{dstTerr.TerritoryIndex} owned by Empire #{ownerIdx} (`Status={dstTerr.SettlementStatus}`) — this is interior movement denial, NOT external border entry. {districtClause}closed borders restrict further interior movement/stopping inside Terr#{dstTerr.TerritoryIndex}; exit toward an adjacent own/unclaimed/open-border hex, sign `OpenBorders`, or declare War.] "
                : $"\n- **Interior Closed-Border Blocker**: Army `{army!.ArmyGuid}` is ALREADY inside closed-border Terr#{dstTerr.TerritoryIndex} owned by Empire #{ownerIdx} (`Status={dstTerr.SettlementStatus}`) — {districtClause}closed borders restrict interior movement/stopping (exit toward an outside border hex, sign `OpenBorders`, or declare War).";
            return (fixedDiag, note);
        }

        string extDistrictClause = isDistrictOrCity ? $" (which also carries built foreign district {dLabel})" : string.Empty;
        string extNote = forMoveOrder
            ? $" [Border/Fortification Note: Destination `({targetX},{targetY})`{extDistrictClause} lies inside Terr#{dstTerr.TerritoryIndex} owned by Empire #{ownerIdx} (`Status={dstTerr.SettlementStatus}`) — closed borders block entry for `move_army` (step to an adjacent border hex, sign `OpenBorders`, or use `attack` only for hostile combat/siege).] "
            : (isDistrictOrCity
                ? $"\n- **Closed-Border / Foreign-District Blocker**: Destination `({targetX},{targetY})` carries built foreign district {dLabel} inside closed-border Terr#{dstTerr.TerritoryIndex} owned by Empire #{ownerIdx} — step to an adjacent border hex, sign `OpenBorders`, or declare War."
                : string.Empty);
        return (diagnostic, extNote);
    }

    /// <summary>
    /// Patrol #111 (FB#80): Bridge v0.6.3's <c>map_route</c> preview sets <c>AcceptEnemyCityAtDestination=true</c>
    /// while <c>move_army</c> sets <c>AcceptEnemyCityAtDestination=false</c>. Flag foreign built urban/district
    /// destinations explicitly as blocked for <c>move_army</c> while preserving the explored approach path so
    /// armies can step onto the adjacent open hex cleanly and call <c>attack</c> (at war) or route around (at peace).
    /// </summary>
    private static bool TryDescribeForeignUrbanDestinationBlock(
        EmpireCompleteHumanView view,
        ArmyCompleteState army,
        HexTileCompleteState? destHex,
        int targetX,
        int targetY,
        out string warningLine)
    {
        warningLine = string.Empty;
        // 0.6.16 uses the same path request for preview and movement. An
        // administrative center can be a legal destination even in another
        // empire. Only old recordings used a distinct hostile preview path.
        if (ActionAvailabilityEvaluator.SupportsBridgeVersion(view,0,6,16))return false;
        if (destHex == null || !IsLiveHexState(destHex.VisibilityState)) return false;
        bool isDistrictOrCity = !string.IsNullOrWhiteSpace(destHex.DistrictName) ||
                                (destHex.TerrainType?.Contains("City", StringComparison.OrdinalIgnoreCase) ?? false);
        if (!isDistrictOrCity) return false;

        var dstTerr = view.Map.ExploredTerritories.FirstOrDefault(t => t.TerritoryIndex == destHex.TerritoryIndex);
        if (dstTerr?.OwnerEmpireIndex is not int ownerIdx || ownerIdx < 0 || ownerIdx == view.Meta.EmpireIndex)
            return false;

        // Patrol #113 (FB#101): Unwalled Outpost Camps (SettlementStatus == Camp | BeingSettled, e.g. Extension_Camp_CampCenter)
        // are NOT walled urban City tiles — armies CAN step onto them via move_army (at War/Skirmish/Minor) to ransack them!
        bool isOutpostCamp = string.Equals(dstTerr.SettlementStatus, "Camp", StringComparison.OrdinalIgnoreCase) ||
                             string.Equals(dstTerr.SettlementStatus, "BeingSettled", StringComparison.OrdinalIgnoreCase) ||
                             (destHex.DistrictName?.Contains("CampCenter", StringComparison.OrdinalIgnoreCase) ?? false);
        if (isOutpostCamp)
            return false;

        string borderState = ClassifyForeignBorderStatus(view, ownerIdx);
        string dLabel = !string.IsNullOrWhiteSpace(destHex.DistrictName)
            ? OfficialEnglishLocalization.FormatDefinitionLabel(null, destHex.DistrictName)
            : (destHex.TerrainType ?? "CityTerrain");

        if (borderState == "AtWar")
        {
            warningLine = $"- **[ENEMY CITY / BUILT DISTRICT BLOCKS `move_army`]**: Destination `({targetX},{targetY})` carries built enemy district {dLabel} in Empire #{ownerIdx}'s Terr#{dstTerr.TerritoryIndex} (at War — borders are NOT closed, but `move_army` [`OrderGoTo`] rejects stopping on enemy City/urban district tiles). Inspect `battle_preview(armyId=\"{army.ArmyGuid}\", targetX={targetX}, targetY={targetY})`. For `attack` choose the exact visible targetId and either mode=direct with useInstantResolve or mode=move with maxTurns.";
            return true;
        }
        if (borderState == "OpenBorders")
        {
            warningLine = $"- **[FOREIGN BUILT DISTRICT BLOCKS `move_army`]**: Destination `({targetX},{targetY})` carries built foreign district {dLabel} in Empire #{ownerIdx}'s Terr#{dstTerr.TerritoryIndex} (`OpenBorder`/`Alliance` active — borders are NOT closed on open land, but HUMANKIND forbids entering peaceful foreign City/District tiles at Peace). Route onto an adjacent open hex instead.";
            return true;
        }
        if (borderState == "MinorOpenLand")
        {
            warningLine = $"- **[INDEPENDENT PEOPLE BUILT DISTRICT BLOCKS `move_army`]**: Destination `({targetX},{targetY})` carries built Independent People district {dLabel} in Minor #{ownerIdx}'s Terr#{dstTerr.TerritoryIndex} (open non-district land IS traversable, but HUMANKIND forbids entering built Independent People City/District tiles via `move_army`). Route onto an adjacent open hex instead (or use `attack` from an adjacent open hex if hostile).";
            return true;
        }
        warningLine = $"- **[FOREIGN BUILT DISTRICT / CLOSED BORDERS BLOCK `move_army`]**: Destination `({targetX},{targetY})` carries built foreign district {dLabel} in Empire #{ownerIdx}'s Terr#{dstTerr.TerritoryIndex} — `move_army` cannot stop on foreign built districts or enter closed-border territory.";
        return true;
    }
}
