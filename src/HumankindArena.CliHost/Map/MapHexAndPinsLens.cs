using System.Globalization;
using System.Text;
using System.Text.Json;
using HumankindArena.Contracts;

namespace HumankindArena.CliHost;

public static partial class LiveMapDatabase
{
    // map_hex shows cell attributes, the six neighbors and the fog frontier.
    public static string ExecuteMapHex(EmpireCompleteHumanView view, int? x, int? y,
        ulong? armyId, int? territoryId, int? radius = null)
    {
        var m = view.Meta;
        var hexMap = BuildHexLookup(view);
        bool? investorScope = null;
        var issue = SelectHexWindow(view, hexMap, x, y, armyId, territoryId, radius,
            out var selectedHexes, out var headerFocus);
        if (issue != null) return "ERROR: " + issue;
        var appearedSet = BuildAppearedResourceSet(view);

        var curiosityByTile = GetActionableVisibleCuriosities(view)
            .GroupBy(c => c.TileIndex)
            .ToDictionary(g => g.Key, g => g.First());
        bool current = ActionAvailabilityEvaluator.SupportsBridgeVersion(view, 0, 6, 19);
        var ownSites=view.Military.OwnArmies.Where(x=>x!=null).Select(x=>x.TileIndex).ToHashSet();
        var districtSelectors=CurrentDistrictSelectors(view);
        var ownArmyByTile = view.Military.OwnArmies.Where(a => !current || SameObservedArmy(view,hexMap,a,true))
            .GroupBy(a => a.TileIndex).Where(g => g.Count() == 1).ToDictionary(g => g.Key, g => g.Single());
        var foreignArmyByTile = view.Military.VisibleForeignArmies.Where(a => !current || SameObservedArmy(view,hexMap,a,false))
            .GroupBy(a => a.TileIndex).Where(g => g.Count() == 1).ToDictionary(g => g.Key, g => g.Single());
        // Batch 2 (P0-B): viewer-FoW-filtered ActiveSieges (Bridge already drops unseen sieges entirely).
        var siegeByTile = GetSafeActiveSieges(view)
            .Where(s => s != null && s.TileIndex >= 0)
            .GroupBy(s => s.TileIndex)
            .ToDictionary(g => g.Key, g => g.First());
        var ownBuiltDistrictByTile = view.Settlements
            .SelectMany(s => s.Districts)
            .Where(d => string.Equals(d.DistrictType, "Extension", StringComparison.OrdinalIgnoreCase))
            .GroupBy(d => d.TileIndex)
            .ToDictionary(g => g.Key, g => g.First());
        var terrByIdx = new Dictionary<int,TerritoryCompleteState>();
        foreach (var territory in view.Map.ExploredTerritories)
            if (territory == null || !terrByIdx.TryAdd(territory.TerritoryIndex,territory))
                return "ERROR: Refresh the map before inspecting an ambiguous territory.";
        // Preserve the legacy subtotal only for recorded old versions and unversioned
        // offline fixtures. An invalid version on a live load cannot opt into estimation.
        bool versioned=Version.TryParse(m.BridgeVersion,out var bridge) && bridge.Build>=0;
        bool offlineLegacy=string.IsNullOrEmpty(m.BridgeVersion) &&
            string.IsNullOrEmpty(m.GameId) && string.IsNullOrEmpty(m.LoadId);
        bool legacySubtotal=offlineLegacy || versioned && bridge<new Version(0,6,17);
        bool projected=!legacySubtotal || bridge!=null && bridge>=new Version(0,6,14);
        bool rawFiltered=view.Map.RawTileYieldsFilteredInBridge==true || projected;
        var blankSciBaselines = rawFiltered ? null : BuildBlankTerrainScienceBaselines(hexMap, terrByIdx, appearedSet, ownBuiltDistrictByTile);

        var sb = new StringBuilder(12288);
        if (x is int col && y is int row && (radius is null or 0) && armyId==null && territoryId==null &&
            selectedHexes is [var focus] && focus.Column==col && focus.Row==row)
        {
            // The shared sanitizer and pager run on this complete response. A continuation
            // page can never repeat the first page's confirmation for another selection.
            if (focus.VisibilityState=="LiveVisible")
                foreach (var home in OccupiedCenterReadout.ForPlayer(view,m.EmpireIndex,m.Turn))
                    if (home.Tile==focus.TileIndex && home.X==col && home.Y==row)
                        sb.Append(home.Fact).Append('\n').Append($"Visible city center ({col},{row}). Observation only.\n");
            AppendSelectedDeposit(sb,view,focus);
        }

        sb.AppendLine($"## Hex Cell Inspection — {headerFocus} (World `{m.WorldWidth}x{m.WorldHeight}`, East↔West Wrap=`{m.WorldWrap}`)");
        if (!legacySubtotal)
            sb.AppendLine("- [RIDGE] is the reported edge bit. [DOWNSTREAM] flows to the neighbor. [UPSTREAM] flows from it. [CLOUD] means unexplored. Sight alone cannot confirm passage. Flow alone cannot confirm a crossing. Check map_route steps for EnteringRiver.");
        else sb.AppendLine("- [RIDGE] is the native directional edge bit. For route estimates, [!CLIFF] blocks the shared edge between that hex and the listed neighbor, always symmetric on both endpoints when both hexes are explored. [RIVER] is an intentionally directional crossing. [CLOUD] means unexplored.");
        sb.AppendLine("- `Move=N` is base terrain movement cost. Scouts/Nomads can pay less. See `map_route(armyId, x, y, maxTurns)` for a per-army preview. Fog preserves terrain and revealed deposits. Current foreign improvements and occupancy require live sight.");
        AppendHexGuidance(sb, view, current, selectedHexes, armyId, ownArmyByTile);
        if (legacySubtotal)
            sb.AppendLine("- `7HexOutpostSum` is a local subtotal over explored, verifiably exploitable land. Cloud neighbors are omitted.");
        else
            sb.AppendLine("- Base is one tile's raw terrain, river and revealed POI yield, excluding empire and city effects. Outpost placement yield is unknown. Check the founded settlement's own production separately.");
        sb.AppendLine("- `Unclaimed` is a border-status label only. Check `view_panel(tab=\"military\", targetId=\"actions:army:<armyId>\")` for the selected army's current tile only. A route checks movement. CreateCamp `unavailable` leaves placement unknown. See `TerritoryAlreadyClaimed`, unit rule `ArmySettleCampInstantUnitCost` via `view_panel(tab=\"rules\", targetId=\"camp_unit_cost\")`.");

        if (selectedHexes.Count == 0)
        {
            sb.AppendLine("- All cells in this window are currently under Unexplored Cloud (`UNEXPLORED`).");
            return sb.ToString().TrimEnd();
        }

        foreach (var hx in selectedHexes)
        {
            string terrOwner = terrByIdx.TryGetValue(hx.TerritoryIndex, out var tr)
                ? (MapIdentity.Unclaimed(tr)
                    ? "Unclaimed(suitability unknown)"
                    : !(tr.OwnerEmpireIndex >= 0) ? $"Owner={MapIdentity.Owner(tr)}"
                    : $"Owner=E{tr.OwnerEmpireIndex}({MapIdentity.Status(tr)}{((tr.SettlementGuid > 0UL && (tr.OwnerEmpireIndex == m.EmpireIndex || ForeignCenterObserved(view,tr,hexMap))) ? $",{(tr.IsOwnedByCity == true || string.Equals(tr.SettlementStatus, "City", StringComparison.OrdinalIgnoreCase) ? "cityId" : "settlementId")}={tr.SettlementGuid}" : "")}{(KnownCulture(view,tr.DominantCultureEmpireIndex) ? $",CultureDom=E{tr.DominantCultureEmpireIndex}" : "")})")
                : "Owner=Unknown";
            // v0.6.5 follow-up (P1-6 / SRC-054): public TerritoryInfo status bits (claimed / patrolled /
            // admin center / demilitarized / round-house). Conditional; legacy snapshots keep the exact old text.
            if (tr != null)
                terrOwner += V065FollowupRenderFacts.FormatTerritoryStatusTag(tr, m.WorldWidth);
            string terrain = StripPrefix(hx.TerrainType, "TerrainType_");
            var flags = new List<string> { terrain, $"Elev={hx.Elevation}" };
            foreach (var pin in view.Military.ActiveBattles)
                if (pin.BattleTileIndex==hx.TileIndex && PublicBattleMarker.IsCurrent(view,pin))
                    flags.Add($"Visible battle slot {pin.ViewerBattleSlot} endpoint ({pin.BattleState}, observer only)");
            // Batch 1 (P0-A) T5: real biome title (previously always empty) — additive, only when present.
            if (!string.IsNullOrWhiteSpace(hx.Biome))
                flags.Add($"Biome:{OfficialEnglishLocalization.FormatBiomeLabel(hx.Biome)}");
            if (NormalizeHasRiver(hx)) flags.Add("River");
            if (hx.HigherThanNeighbours == true) flags.Add("Highground");
            if (hx.IsChokePoint == true) flags.Add("ChokePoint");
            if (hx.IsWater) flags.Add(hx.MovementType);
            bool stoppable = hx.NodeFlags != null && hx.NodeFlags.Contains("Stoppable", StringComparison.OrdinalIgnoreCase);
            if (!stoppable) flags.Add(legacySubtotal ? "IMPASSABLE" : "Stop unconfirmed");

            var safeBaseFims = rawFiltered ? hx.BaseFims :
                SanitizeBaseFimsForHumanParity(hx, terrByIdx, appearedSet, ownBuiltDistrictByTile, blankSciBaselines);
            string baseFims = FormatFimsCompact(safeBaseFims);
            var neighbors = GetOrComputeNeighbors(hx, hexMap, m.WorldWidth, m.WorldHeight, m.WorldWrap);
            string ringSum = !legacySubtotal ? string.Empty : FormatSafeExplored7HexOutpostSumTag(hx, stoppable, neighbors, hexMap, terrByIdx, rawFiltered ? null : appearedSet, ownBuiltDistrictByTile, blankSciBaselines);

            string resPart = "";
            if (TryGetRevealedHexDeposit(hx, appearedSet, out string rId, out string rTitle, out int depIdx))
            {
                string depIdTag = ActionAvailabilityEvaluator.LegacyDepositLabels(view) && depIdx >= 0 ? $",depId={depIdx}" : string.Empty;
                var deposit = tr?.ExploredResourceDeposits?.FirstOrDefault(d => d.TileIndex == hx.TileIndex &&
                    RevealedResourceId(d.ResourceName,appearedSet)==rId);
                resPart = $" | Deposit:{rTitle}({rId}{depIdTag},NoOutpostCenter{DepositStateTag(view, deposit, hexMap, ref investorScope)})";
            }
            if (curiosityByTile.TryGetValue(hx.TileIndex, out var cur))
            {
                bool isFogCur = IsRememberedFogCuriosity(cur, hx);
                resPart += $" | Curiosity:{OfficialEnglishLocalization.FormatDefinitionLabel(null, cur.CollectibleType)} (id={cur.CollectibleIndex}){(cur.DetectedThroughFog ? "[FOG_PIN]" : "")}{(isFogCur ? "[RememberedFogMayBeCollected]" : "")}{V065FollowupRenderFacts.FormatCollectibleStatusTag(cur)}";
            }
            // Batch 1 (P0-A) T5/T7 + Patrol #96 Anti-Cheat FoW Plug: `PoiName` is only emitted as `NaturalSite:`
            // for true non-deposit POIs (`POI_NaturalModifier*`, etc.). `POI_ResourceDeposit*` is strictly handled
            // above through `TryGetRevealedHexDeposit` (`HasAppeared == true`) so unrevealed future-era Strategic
            // deposits (Iron/Coal/Oil/Aluminium/Uranium) NEVER leak through `NaturalSite:`!
            string poiName = !string.IsNullOrWhiteSpace(hx.PoiName)
                ? hx.PoiName
                : (hx.LandmarkName != null && hx.LandmarkName.StartsWith("POI_", StringComparison.OrdinalIgnoreCase) ? hx.LandmarkName : string.Empty);
            if (!string.IsNullOrWhiteSpace(poiName) &&
                !poiName.StartsWith("POI_ResourceDeposit", StringComparison.OrdinalIgnoreCase))
            {
                resPart += $" | NaturalSite:{OfficialEnglishLocalization.FormatDefinitionLabel(null, poiName)}";
                if (IsNaturalModifier(poiName))
                    resPart += " [map_hex only]";
            }
            if (!string.IsNullOrWhiteSpace(hx.LandmarkName) &&
                !hx.LandmarkName.StartsWith("POI_", StringComparison.OrdinalIgnoreCase))
                resPart += $" | Landmark:{OfficialEnglishLocalization.FormatDefinitionLabel(null, hx.LandmarkName)}";
            if (!string.IsNullOrWhiteSpace(hx.NaturalWonderName))
                resPart += $" | NaturalWonder:{ExploredWonderName.Label(hx.NaturalWonderName)}";

            ownBuiltDistrictByTile.TryGetValue(hx.TileIndex, out var ownDist);
            string resolvedDistName = CanSeeImprovements(view, tr?.OwnerEmpireIndex, hx) && !string.IsNullOrEmpty(hx.DistrictName)
                ? hx.DistrictName
                : (ownDist != null ? ownDist.DefinitionName : string.Empty);
            string distStateExtra = string.Empty;
            if (ownDist != null)
            {
                var distParts = new List<string>();
                bool abnormalStatus = !string.IsNullOrWhiteSpace(ownDist.Status) &&
                                      !ownDist.Status.Equals("None", StringComparison.OrdinalIgnoreCase) &&
                                      !ownDist.Status.Equals("Active", StringComparison.OrdinalIgnoreCase);
                if (abnormalStatus || ownDist.RansackHealthRatio < 0.99f)
                {
                    distParts.Add($"Status={ownDist.Status}");
                    if (ownDist.RansackHealthRatio.HasValue) distParts.Add($"RansackResistance={ownDist.RansackHealthRatio*100f:0.###}%");
                }
                // Batch 1 (P0-A) T5/T7: live district health / fortification / inactive flags (own city => human-visible).
                if (ownDist.HealthRatio >= 0f && ownDist.HealthRatio < 0.999f)
                    distParts.Add($"HealthRatio={ownDist.HealthRatio * 100f:F0}%");
                if (ownDist.FortificationLevel > 0.5f)
                    distParts.Add($"FortificationLevel={ownDist.FortificationLevel:F0}");
                if (!string.IsNullOrWhiteSpace(ownDist.InactiveFlags) &&
                    !ownDist.InactiveFlags.Equals("None", StringComparison.OrdinalIgnoreCase))
                    distParts.Add($"InactiveFlags={ownDist.InactiveFlags}");
                if (distParts.Count > 0)
                    distStateExtra = $"({string.Join(",", distParts)})";
            }
            bool isForeignBuiltCityDistrict = !string.IsNullOrEmpty(resolvedDistName) &&
                                              tr != null && tr.OwnerEmpireIndex >= 0 && tr.OwnerEmpireIndex != m.EmpireIndex &&
                                              !string.Equals(tr.SettlementStatus, "Camp", StringComparison.OrdinalIgnoreCase) &&
                                              !string.Equals(tr.SettlementStatus, "BeingSettled", StringComparison.OrdinalIgnoreCase) &&
                                              !resolvedDistName.Contains("CampCenter", StringComparison.OrdinalIgnoreCase);
            string foreignDistMoveTag = !isForeignBuiltCityDistrict ? string.Empty :
                ActionAvailabilityEvaluator.SupportsBridgeVersion(view,0,6,17)
                ? " [ForeignDistrict:check map_route]" : " [ForeignDistrict:no-move_army]";
            DistrictCompleteState? matchedOwnDist = ownDist != null && string.Equals(ownDist.DefinitionName, resolvedDistName, StringComparison.OrdinalIgnoreCase) ? ownDist : null;
            string? ownDistLoc = matchedOwnDist?.LocalizedName;
            string devPart = !string.IsNullOrEmpty(resolvedDistName)
                ? $" | Built:{FormatHexDistrictLabel(ownDistLoc, resolvedDistName, isForeignBuiltCityDistrict && versioned && bridge < new Version(0, 6, 17), matchedOwnDist)}{distStateExtra}{foreignDistMoveTag}"
                : !CanSeeImprovements(view, tr?.OwnerEmpireIndex, hx) ? " | Improvements=Unknown" : "";

            if(isForeignBuiltCityDistrict && ownDist==null && districtSelectors.TryGetValue(hx.TileIndex,out var selectedDistrict))
                devPart+=FormattableString.Invariant($" targetDistrictId={selectedDistrict}");

            string normVis = NormalizeHexVisibilityState(hx.VisibilityState);
            string unitPart = "";
            if (ownArmyByTile.TryGetValue(hx.TileIndex, out var oa))
            {
                normVis = "LiveVisible";
                float? oaMpRatio = EnginePanelInspector.RemainingMovement(oa);
                float? oaMp = oaMpRatio * oa.MovementSpeed;
                string oaMpStr = oaMp==null?"Unknown":(oaMp > 0f && oaMp < 0.05f) ? $"<0.1/{oa.MovementSpeed:0.0}" : $"{oaMp:0.0}/{oa.MovementSpeed:0.0}";
                unitPart = $" | OwnArmy:{oa.ArmyGuid}(Str={ViewerUnitFacts.Measure(oa.CombatStrengthExact,oa.CombatStrength)},MP={oaMpStr})";
            }
            else if (foreignArmyByTile.TryGetValue(hx.TileIndex, out var fa))
            {
                // The filtered contact can supply the location even without a separate tile marker.
                normVis = "LiveVisible";
                string ownerTag = FormatForeignArmyOwnerTag(view, fa.OwnerEmpireIndex);
                unitPart = $" | ForeignArmy:{fa.ArmyGuid}({ownerTag},Str={ViewerUnitFacts.Measure(fa.CombatStrengthExact,fa.CombatStrength)})";
                if (current && hx.VisibleArmyGuid==0) unitPart += " [roster location only, no matching tile marker]";
            }
            else if (current && hx.VisibleArmyGuid==0 && ownSites.Contains(hx.TileIndex) && OwnMarkerGap(view,null,hx.TileIndex) is {} gap)
                unitPart=" | "+gap;

            // Batch 2 (P0-B): active siege on this hex (besieger/defender get full viewer-safe fields;
            // a visible third party only sees the public siege state + participants).
            string siegePart = string.Empty;
            if (siegeByTile.TryGetValue(hx.TileIndex, out var siegeRow))
                siegePart = $" | {FormatActiveSiegeTag(siegeRow, m.EmpireIndex)}";

            string nbStr = string.Join(", ", neighbors.Select(nb =>
            {
                bool explored = hexMap.TryGetValue(nb.TileIndex, out var other);
                string edge = !explored ? "CLOUD" : (legacySubtotal && IsExploredEdgeBlockedByCliffOrRidge(hx, other!, nb.HasRidge) ? "!CLIFF" : "");
                string ridge = explored && nb.HasRidge == true ? "[RIDGE]" : "";
                string riverTag = explored && hx.HasRiver && nb.FlowsToNeighbour==true ? "[DOWNSTREAM]" :
                    explored && other!.HasRiver && other.Neighbors?.Any(back => back?.TileIndex == hx.TileIndex &&
                        back.FlowsToNeighbour == true && !string.IsNullOrWhiteSpace(back.Direction)) == true ? "[UPSTREAM]" :
                    legacySubtotal && nb.CrossesRiver==true && explored ? "[RIVER]" : string.Empty;
                string road=nb.VisibleRoadTypes is {Length:>0} ? $"[TRANSIT={string.Join("+",nb.VisibleRoadTypes)}]" : "";
                return $"{nb.Direction}:({nb.Column},{nb.Row}){riverTag}{(string.IsNullOrEmpty(edge) ? "" : $"[{edge}]")}{ridge}{road}";
            }));

            string move = !CanSeeImprovements(view, tr?.OwnerEmpireIndex, hx) && hx.MovementCost >= 0
                ? "Unknown" : MovementCostText(hx);
            string terrTag = EnginePanelInspector.FormatExploredTerritoryTag(tr, hx.TerritoryIndex);
            sb.AppendLine($"- **({hx.Column},{hx.Row})** [{terrTag} {terrOwner}, `{normVis}`, Move={move}] [{string.Join(",", flags)}] | Base:[{baseFims}]{ringSum}{resPart}{devPart}{unitPart}{siegePart} | Adj: {{{nbStr}}}");
        }

        return sb.ToString().TrimEnd();
    }

    /// <summary>
    /// Patrol #95 (FB#4): Computes a deterministic, 100% FoW-safe 7-hex Outpost BaseFIMS sum directly from
    /// explored neighbors in <paramref name="hexMap"/> instead of reading Amplitude's vanilla
    /// <c>AISnapshots.World.Tiles[t].AdjacentExploitableTilesFims</c>, which accumulates without zeroing inside
    /// <c>Territory.ComputeTerritoryAdjacency()</c> once a territory is claimed (producing 32x+ bogus yields)
    /// and otherwise leaks unexplored cloud neighbors. Returns empty for water or impassable hexes where an
    /// Outpost cannot be founded.
    /// </summary>
    internal static string FormatSafeExplored7HexOutpostSumTag(
        HexTileCompleteState hx,
        bool stoppable,
        IReadOnlyList<HexNeighborEdgeDto> neighbors,
        IReadOnlyDictionary<int, HexTileCompleteState> hexMap,
        IReadOnlyDictionary<int, TerritoryCompleteState> terrByIdx,
        HashSet<string>? appearedSet = null,
        IReadOnlyDictionary<int, DistrictCompleteState>? ownBuiltDistrictByTile = null,
        BlankTerrainScienceBaselines? blankSciBaselines = null)
    {
        if (hx == null || hx.IsWater || !stoppable || hx.BaseFims == null)
            return string.Empty;

        var safeCenter = appearedSet != null
            ? SanitizeBaseFimsForHumanParity(hx, terrByIdx, appearedSet, ownBuiltDistrictByTile, blankSciBaselines) ?? hx.BaseFims
            : hx.BaseFims;

        var sum = new FimsDto
        {
            Food = safeCenter.Food,
            Industry = safeCenter.Industry,
            Money = safeCenter.Money,
            Science = safeCenter.Science,
            Influence = safeCenter.Influence,
            Faith = safeCenter.Faith
        };

        ulong centerSettlementGuid = terrByIdx.TryGetValue(hx.TerritoryIndex, out var centerTerr)
            ? centerTerr.SettlementGuid
            : 0UL;

        int cloudAdj = 0, unknownEligibility = 0;
        foreach (var nb in neighbors)
        {
            if (nb.TileIndex < 0) continue;
            if (!hexMap.TryGetValue(nb.TileIndex, out var nbHex))
            {
                cloudAdj++;
                continue;
            }
            if (nb.IsExploitable == false) continue;

            bool sameTerritory = nbHex.TerritoryIndex == hx.TerritoryIndex;
            bool sameSettlement = !sameTerritory && centerSettlementGuid != 0UL &&
                                  terrByIdx.TryGetValue(nbHex.TerritoryIndex, out var nbTerr) &&
                                  nbTerr.SettlementGuid == centerSettlementGuid;
            if (!sameTerritory && !sameSettlement) continue;

            bool isExploitableLand = string.Equals(nbHex.MovementType, "Ground", StringComparison.OrdinalIgnoreCase) ||
                                     string.Equals(nbHex.MovementType, "Mountain", StringComparison.OrdinalIgnoreCase) ||
                                     (string.IsNullOrWhiteSpace(nbHex.MovementType) && !nbHex.IsWater);
            if (!isExploitableLand) continue;
            if (!nb.IsExploitable.HasValue) { unknownEligibility++; continue; }
            if (nbHex.BaseFims == null) return " | 7HexOutpostSum:[Unknown]";

            var safeNb = appearedSet != null
                ? SanitizeBaseFimsForHumanParity(nbHex, terrByIdx, appearedSet, ownBuiltDistrictByTile, blankSciBaselines) ?? nbHex.BaseFims
                : nbHex.BaseFims;

            sum.Food += safeNb.Food;
            sum.Industry += safeNb.Industry;
            sum.Money += safeNb.Money;
            sum.Science += safeNb.Science;
            sum.Influence += safeNb.Influence;
            sum.Faith += safeNb.Faith;
        }

        string cloudTag = cloudAdj > 0 ? $", +{cloudAdj} cloud" : string.Empty;
        if (unknownEligibility > 0) cloudTag += $", {unknownEligibility} unverified";
        return $" | 7HexOutpostSum:[{FormatFimsCompact(sum)}{cloudTag}] (local explored subtotal)";
    }

    // =========================================================================
    // 7. Sub-Tool 4: map_pins (Through-Fog Curiosities, Deposits, Wonders & Frontiers)
    // =========================================================================
    public static string ExecuteMapPins(
        EmpireCompleteHumanView view,
        string? typeFilter,
        ulong? refArmyId,
        int? limit = null,
        int? offset = null,
        string? terrainClass = null,
        int? territoryId = null)
    {
        var m = view.Meta;
        string cat = (typeFilter ?? "all").Trim().ToLowerInvariant();
        if (cat is not ("all" or "curiosities" or "strategics" or "luxuries" or "deposits" or "wonders" or
            "sieges" or "military" or "frontiers"))
            return "ERROR: Select a supported map_pins type.";
        if (cat!="frontiers" && (territoryId.HasValue || terrainClass!=null))
            return "ERROR: territoryId and terrainClass require type=frontiers.";
        if (cat is not ("frontiers" or "curiosities") && (limit.HasValue || offset.HasValue))
            return PinPageHint(cat,refArmyId);
        if (limit<=0 || offset<0)
            return "ERROR: Use a positive limit and a non-negative offset.";
        // Both pin windows start at the first row unless the player supplies a position.
        int start = offset is int o ? o : 0;
        string tcFilter = (terrainClass ?? "all").Trim().ToLowerInvariant();
        if (tcFilter is not ("all" or "land" or "coastal" or "deep_water"))
            return "ERROR: Choose terrainClass=all, land, coastal or deep_water.";
        var appearedSet = BuildAppearedResourceSet(view);
        var hexMap = BuildHexLookup(view);
        bool? investorScope = null;
        if (territoryId is int id && !KnownTerritory(view, hexMap, id))
            return "ERROR: Select one known territoryId from map_atlas.";

        var refArmy = refArmyId.HasValue ? SelectMapArmy(view, hexMap, refArmyId.Value, true, out _) : null;
        if (refArmyId.HasValue && refArmy == null)
            return MissingPinArmy(view,refArmyId.Value,cat,tcFilter,territoryId,limit);

        string DistTag(int col, int row)
        {
            if (refArmy == null) return "";
            int d = EstimateWrappedHexDistance(refArmy.Column, refArmy.Row, col, row, m.WorldWidth, m.WorldWrap);
            return $" (~{d} steps from Army {refArmy.ArmyGuid})";
        }

        var sb = new StringBuilder(6144);
        sb.AppendLine($"## Map Pins, Discovered Deposits & Fog Markers (Filter=`{cat}`)");

        if (cat is "all" or "curiosities")
        {
            var actionableCuriosities = GetActionableVisibleCuriosities(view);
            // v0.6.5 follow-up (P1-6 / SRC-060) + v0.6.8 (V67-M6): visible collectibles that are not collectible
            // right now (era gate / engine availability) must still render even when actionableCuriosities.Count == 0.
            string nonActionableCuriosities = V065FollowupRenderFacts.FormatNonActionableCuriositiesLine(view, actionableCuriosities);
            sb.AppendLine($"### Visible & Fog-Detected Curiosities ({actionableCuriosities.Count})");
            // Slice only the viewer's verified collectible rows. Inactive markers are a separate warning.
            if (cat=="curiosities" && (limit.HasValue || offset.HasValue))
            {
                int first=start,total=actionableCuriosities.Count;
                if (first>0 && first>=total)
                    return $"ERROR: Curiosity offset {first} is outside the {total} collectible rows. Retry with offset=0.";
                int count=Math.Min(total-first,limit??total);
                string more=first+count<total?$" Next offset={first+count}.":"";
                sb.AppendLine($"- Collectible rows {count} of {total}, offset={first} in current map order.{more} Inactive markers are separate.");
                actionableCuriosities=actionableCuriosities.GetRange(first,count);
            }
            if (actionableCuriosities.Count == 0)
            {
                sb.AppendLine(nonActionableCuriosities.Length > 0
                    ? "- None currently collectible right now (non-collectible visible pins listed below)."
                    : "- None currently visible or detected.");
            }
            else
            {
                sb.AppendLine("- *Human-UI Curiosity Rule: Pre-collection tooltips show only the pin icon/category — exact rewards are rolled from a hidden LootTable only upon stepping onto the hex (NOT inspectable via `inspect_definition`). Any army able to enter the hex collects normal curiosities at normal hex MP cost (Water/Ocean hexes require embarked/naval units; Intel curiosities require a Spy/Diplomat Agent). `id=N` distinguishes a newly spawned curiosity on a previously visited hex; `RememberedFogMayBeCollected` pins are fog-detected/remembered only — re-verify live sight before looping if absent.*");
                foreach (var c in actionableCuriosities)
                {
                    bool hasHex = hexMap.TryGetValue(c.TileIndex, out var chx);
                    bool isFogCur = IsRememberedFogCuriosity(c, hasHex ? chx : null);
                    string fogTag = c.DetectedThroughFog ? " **[GLOWING_THROUGH_FOG]**" : (isFogCur ? " [RememberedFogMayBeCollected]" : " [Visible]");
                    string rememberedTag = c.DetectedThroughFog && isFogCur ? " [RememberedFogMayBeCollected]" : string.Empty;
                    string terrainTag = string.Empty;
                    if (hasHex && chx != null)
                    {
                        string tLabel = StripPrefix(chx.TerrainType, "TerrainType_");
                        terrainTag = chx.IsWater
                            ? (string.IsNullOrWhiteSpace(tLabel) ? ", Water" : $", Water: {tLabel}")
                            : ", Land";
                    }
                    string goToTag = CuriosityRouteTag(view, c);
                    sb.AppendLine($"- **({c.Column},{c.Row})** [Terr#{c.TerritoryIndex}{terrainTag}]{fogTag}: {OfficialEnglishLocalization.FormatDefinitionLabel(null, c.CollectibleType)} (id={c.CollectibleIndex}){rememberedTag}{V065FollowupRenderFacts.FormatCollectibleStatusTag(c)}{DistTag(c.Column, c.Row)}{goToTag}");
                }
            }
            if (nonActionableCuriosities.Length > 0)
                sb.AppendLine(nonActionableCuriosities);
        }

        if (cat is "all" or "military" && view.Military?.ActiveBattles is { } pins)
            foreach (var pin in pins)
                if (PublicBattleMarker.IsCurrent(view,pin))
                    sb.AppendLine("- "+EnginePanelInspector.FormatBattleTelemetryLine(pin,view));

        if (cat is "all" or "sieges" or "military")
        {
            // Batch 2 (P0-B): the Bridge already dropped every siege on an unseen tile and trimmed
            // third-party rows to visible fields; the renderer stays read-only and FoW-safe.
            var activePinSieges = GetSafeActiveSieges(view)
                .Where(s => s != null && s.TileIndex >= 0)
                .OrderBy(s => s.TileIndex)
                .ToList();
            sb.AppendLine($"### Active Sieges ({activePinSieges.Count}) — FoW-safe (besieger/defender rows carry full fields; third-party rows only on a currently visible tile; unseen sieges are omitted entirely)");
            if (activePinSieges.Count == 0)
            {
                sb.AppendLine("- None currently visible.");
            }
            foreach (var s in activePinSieges)
            {
                int col = s.Column >= 0 ? s.Column : (m.WorldWidth > 0 ? s.TileIndex % m.WorldWidth : 0);
                int row = s.Row >= 0 ? s.Row : (m.WorldWidth > 0 ? s.TileIndex / m.WorldWidth : 0);
                string settlementLbl = !string.IsNullOrWhiteSpace(s.SettlementName)
                    ? MapIdentity.Name(s.SettlementName)
                    : $"SettlementGuid={s.SettlementGuid}";
                string terrLbl = hexMap.TryGetValue(s.TileIndex, out var shx) ? $"Terr#{shx.TerritoryIndex}, " : string.Empty;
                sb.AppendLine($"- **({col},{row})** [{terrLbl}{settlementLbl}]: {FormatActiveSiegeTag(s, m.EmpireIndex)}{DistTag(col, row)}");
            }
        }

        if (cat is "all" or "strategics" or "luxuries" or "deposits")
        {
            var allDeps = CollectAllRevealedDeposits(view, appearedSet, hexMap)
                .Where(d =>
                {
                    bool isStrat = (appearedSet as PlayerResourceKeys)?.Resolve(d.ResourceName)?.IsStrategic ??
                        (d.IsStrategic || RevealedResourceId(d.ResourceName,appearedSet).StartsWith("Strategic",StringComparison.OrdinalIgnoreCase));
                    if (cat == "strategics") return isStrat;
                    if (cat == "luxuries") return !isStrat;
                    return true;
                })
                .OrderBy(d => d.TerritoryIndex).ThenBy(d => d.TileIndex)
                .ToList();

            var terrByIdx = view.Map.ExploredTerritories.ToDictionary(t => t.TerritoryIndex);
            var ownBuiltPinExtByTile = view.Settlements
                .SelectMany(s => s.Districts)
                .Where(d => string.Equals(d.DistrictType, "Extension", StringComparison.OrdinalIgnoreCase))
                .GroupBy(d => d.TileIndex)
                .ToDictionary(g => g.Key, g => g.First());
            sb.AppendLine($"### Discovered Resource Deposits ({allDeps.Count})");
            foreach (var d in allDeps)
            {
                string rId = RevealedResourceId(d.ResourceName,appearedSet);
                string rTitle = OfficialEnglishLocalization.ResolveOfficialTitle(rId, d.LocalizedResourceName) ?? rId;
                string owner = terrByIdx.TryGetValue(d.TerritoryIndex, out var area) && area.OwnerEmpireIndex == d.OwnerEmpireIndex
                    ? (d.OwnerEmpireIndex == m.EmpireIndex ? "YOURS" : MapIdentity.Owner(area)) : "Unknown";
                string extractor = ExtractorStatus(view, d, hexMap, ownBuiltPinExtByTile.ContainsKey(d.TileIndex));
                string depositTag = ActionAvailabilityEvaluator.LegacyDepositLabels(view) && d.DepositIndex >= 0 ? $", depId={d.DepositIndex}" : string.Empty;
                sb.AppendLine($"- **({d.Column},{d.Row})** [Terr#{d.TerritoryIndex}, {owner}{depositTag}{DepositStateTag(view, d, hexMap, ref investorScope)}]: **{rTitle}** (`{rId}`) | Extractor=`{extractor}`{DistTag(d.Column, d.Row)}");
            }
        }

        if (cat is "all" or "wonders")
        {
            var activePinEwcs = view.WondersAndProjects.EmpireWideConstructions
                .Where(ew => IsMapConstruction(view,ew,hexMap))
                .ToList();
            sb.AppendLine($"### Active Shared / Wonder Sites ({activePinEwcs.Count})");
            if (activePinEwcs.Count == 0)
            {
                sb.AppendLine("- None currently under active map construction.");
            }
            foreach (var ew in activePinEwcs)
            {
                int col = ew.TileIndex % m.WorldWidth;
                int row = ew.TileIndex / m.WorldWidth;
                string status = ew.EmpireIndex == m.EmpireIndex ? ew.Status ?? "state unreported" : "visible site";
                string progressPart = ew.EmpireIndex == m.EmpireIndex
                    ? (ConstructionDuration.ProjectInvestment(ew).HasValue && ConstructionDuration.ProjectCost(ew).HasValue
                        ? $"`{ConstructionDuration.ProjectProgress(ew)}` Ind, "
                        : "Progress=Unknown, ")
                    : "Progress=Unknown (foreign, FoW), ";
                sb.AppendLine($"- **({col},{row})** [Owner=E{ew.EmpireIndex}]: {OfficialEnglishLocalization.FormatDefinitionLabel(ew.LocalizedName, ew.DefinitionName)} ({progressPart}`{status}`)");
            }

            // #416 (100% FoW-Safe): Surface explored Natural Wonder territories & hexes (NEVER reveal undiscovered/cloud Natural Wonders!)
            var nwHexesByTerr = hexMap.Values
                .Where(h => !string.IsNullOrWhiteSpace(h.NaturalWonderName))
                .GroupBy(h => h.TerritoryIndex)
                .ToDictionary(g => g.Key, g => g.OrderBy(h => h.TileIndex).ToList());
            // A partially explored territory's world-wide count is not evidence of a discovery.
            var nwTerrs = view.Map.ExploredTerritories
                .Where(t => nwHexesByTerr.ContainsKey(t.TerritoryIndex))
                .OrderBy(t => t.TerritoryIndex)
                .ToList();
            sb.AppendLine($"### Explored Natural Wonders ({nwTerrs.Count} discovered territory/territories — FoW-safe; undiscovered cloud wonders remain hidden)");
            if (nwTerrs.Count == 0 && nwHexesByTerr.Count == 0)
            {
                sb.AppendLine("- None currently discovered on your explored map.");
            }
            else
            {
                foreach (var nt in nwTerrs)
                {
                    string ownerLbl = nt.OwnerEmpireIndex == m.EmpireIndex ? $"YOURS (E{nt.OwnerEmpireIndex})" : MapIdentity.Owner(nt);
                    string settPart = (nt.OwnerEmpireIndex == m.EmpireIndex || ForeignCenterObserved(view,nt,hexMap)) && !string.IsNullOrWhiteSpace(nt.SettlementName)
                        ? $" [{MapIdentity.Name(nt.SettlementName)}]"
                        : string.Empty;
                    string sightings = string.Empty;
                    if (nwHexesByTerr.TryGetValue(nt.TerritoryIndex, out var hs))
                    {
                        sightings = " | NamedHex: " + string.Join(", ", hs.Select(h =>
                            {
                                string name = ExploredWonderName.Label(h.NaturalWonderName);
                                return $"**{name}** @ `({h.Column},{h.Row})`{DistTag(h.Column, h.Row)}";
                            }));
                    }
                    sb.AppendLine($"- **Terr#{nt.TerritoryIndex} `{MapIdentity.Name(nt.Name)}`** (Observed wonder cells=`{nwHexesByTerr[nt.TerritoryIndex].Count}`, Owner=`{ownerLbl}`{settPart}){sightings}");
                }
            }

            // Batch 2 (P0-B): claimed/built Artificial Wonder markers. FoW-safe: the Bridge sets
            // BuiltTileIndex/Column/Row to -1 for a foreign wonder on an unexplored tile; in addition this
            // renderer only prints a coordinate when that hex is explored (own wonders always are).
            var wonderMarkers = (view.WondersAndProjects.ArtificialWonders ?? new List<ArtificialWonderDto>())
                .Where(w => w != null &&
                            !string.IsNullOrWhiteSpace(w.DefinitionName) &&
                            !w.DefinitionName.Equals("Unknown", StringComparison.OrdinalIgnoreCase))
                .ToList();
            var markerRows = new List<(ArtificialWonderDto W, int Tile, bool Own)>();
            foreach (var w in wonderMarkers)
            {
                bool requireCurrentSite = ActionAvailabilityEvaluator.SupportsBridgeVersion(view,0,6,19);
                int? owner = w.CurrentEmpireIndex is not >=0 && !w.IsBuilt ? w.ClaimerEmpireIndex : w.CurrentEmpireIndex;
                bool own = owner == m.EmpireIndex || !requireCurrentSite &&
                    (w.IsClaimedByViewer || w.ClaimedByEmpireIndex == m.EmpireIndex || w.ClaimerEmpireIndex == m.EmpireIndex);
                int tile = -1;
                if (w.BuiltTileIndex >= 0)
                {
                    tile = w.BuiltTileIndex;
                }
                else if (w.Column >= 0 && w.Row >= 0 && m.WorldWidth > 0)
                {
                    tile = w.Row * m.WorldWidth + w.Column;
                }
                if (tile < 0 && own && !w.IsBuilt && !requireCurrentSite)
                {
                    // Batch 2 (P0-B): an own in-construction wonder carries its map tile on the linked
                    // EmpireWideConstruction row (wonder DTO only exposes BuiltTileIndex for built status).
                    var linked = activePinEwcs.Where(ew => ew.EmpireIndex == m.EmpireIndex &&
                        (string.Equals(ew.DefinitionName,w.DefinitionName,StringComparison.Ordinal) ||
                         !string.IsNullOrWhiteSpace(w.ParticipationDefinitionName) &&
                         string.Equals(ew.ParticipationDefinitionName,w.ParticipationDefinitionName,StringComparison.Ordinal))).ToList();
                    if (linked.Count == 1) tile = linked[0].TileIndex;
                }
                if (tile >= (long)m.WorldWidth * m.WorldHeight) tile = -1;
                bool hasVisibleTile = tile >= 0 && hexMap.ContainsKey(tile);
                if (!own && (!hasVisibleTile || requireCurrentSite && !ProjectViewerRules.VisibleSite(m,owner,tile,
                    i => hexMap.TryGetValue(i,out var site) && site.VisibilityState=="LiveVisible"))) continue;
                markerRows.Add((w, hasVisibleTile ? tile : (own ? tile : -1), own));
            }
            int onMapWonderCount = markerRows.Count(r => r.Tile >= 0);
            sb.AppendLine($"### Wonder Markers — Claimed / Built / In Construction ({markerRows.Count} known, {onMapWonderCount} with explored map tile)");
            if (markerRows.Count == 0)
            {
                sb.AppendLine("- None currently claimed/built on your explored map.");
            }
            foreach (var (w, tile, own) in markerRows
                .OrderByDescending(r => r.Own)
                .ThenByDescending(r => r.Tile >= 0)
                .ThenBy(r => r.Tile)
                .ThenBy(r => r.W.DefinitionName, StringComparer.OrdinalIgnoreCase))
            {
                var markerParts = new List<string>(8);
                string status = string.IsNullOrWhiteSpace(w.Status) ? "Unknown" : w.Status;
                markerParts.Add($"Status=`{status}`");
                if (w.IsBuilt) markerParts.Add("IsBuilt=`true`");
                else if (w.IsInConstruction) markerParts.Add("InConstruction=`true`");
                int? claimer = w.ClaimerEmpireIndex >= 0 ? w.ClaimerEmpireIndex : w.ClaimedByEmpireIndex;
                if (claimer >= 0) markerParts.Add($"Claimer=`E{claimer}`");
                if (w.CurrentEmpireIndex >= 0 && w.CurrentEmpireIndex != claimer) markerParts.Add($"CurrentOwner=`E{w.CurrentEmpireIndex}`");
                if (w.EraAtWhichItWasClaimed >= 0) markerParts.Add($"EraAtClaim=`{w.EraAtWhichItWasClaimed}`");
                if (own && !EnginePanelInspector.IsWonderCompletedOrDestroyed(w))
                {
                    if (w.PlacementSettlementName.Length > 0) markerParts.Add($"PlacementCity=`{MapIdentity.Name(w.PlacementSettlementName)}`");
                    if (w.ProgressLabel() is string progress) markerParts.Add(progress);
                    if (w.TimerState()=="NoFiniteEstimate" || w.RemainingTurns==int.MaxValue) markerParts.Add("RemainingTurns=`no finite ETA`");
                    else if (w.TimerState()=="Frozen" || w.RemainingTurns == -2) markerParts.Add("RemainingTurns=`FROZEN`");
                    else if (w.RemainingTurns >= 0) markerParts.Add($"RemainingTurns=`{w.RemainingTurns}`");
                    if (w.IsFrozen==true) markerParts.Add("IsFrozen=`true`");
                    if (!string.IsNullOrWhiteSpace(w.EwcFailureFlags) && !w.EwcFailureFlags.Equals("None", StringComparison.OrdinalIgnoreCase))
                        markerParts.Add($"Flags=`{w.EwcFailureFlags}`");
                    if (w.CanUnclaimNow) markerParts.Add("CanUnclaim=`true`");
                    else if (!string.IsNullOrWhiteSpace(w.UnclaimFailureFlags) && !w.UnclaimFailureFlags.Equals("None", StringComparison.OrdinalIgnoreCase))
                        markerParts.Add($"UnclaimBlocked=`{w.UnclaimFailureFlags}`");
                    markerParts.Add(ActionAvailabilityEvaluator.FormatWonderPlacementPreviewTag(w, view));
                }
                string coordTag = tile >= 0
                    ? $"**({(m.WorldWidth > 0 ? tile % m.WorldWidth : 0)},{(m.WorldWidth > 0 ? tile / m.WorldWidth : 0)})**{(hexMap.TryGetValue(tile, out var whx) ? $" [Terr#{whx.TerritoryIndex}]" : string.Empty)}"
                    : "**[tile not visible/not placed]**";
                sb.AppendLine($"- {coordTag} **{OfficialEnglishLocalization.FormatDefinitionLabel(w.LocalizedName, w.DefinitionName)}** (`{w.DefinitionName}`) | {string.Join(" | ", markerParts)}");
            }
        }

        if (cat is "all" or "frontiers")
        {
            // Patrol #107 (FB#63): Find stoppable explored frontier hexes adjacent to Unexplored Cloud,
            // sort strictly by ascending hex distance (nearest first from specified armyId, or nearest own
            // army / settlement when armyId is omitted), and support optional terrainClass, territoryId, limit & offset.
            var ownArmies = view.Military?.OwnArmies ?? new List<ArmyCompleteState>();
            // With no selected unit, list known coasts and deep water as terrain.
            // They carry no implication that any particular army can enter them.
            var (landFrontiers, shallowWaterFrontiers, deepWaterFrontiers) = CollectExploredFrontiersByTerrain(
                view, hexMap, refArmy, terrainOnly: refArmy == null);
            int totalFrontiers = landFrontiers.Count + shallowWaterFrontiers.Count + deepWaterFrontiers.Count;
            bool includeLand = tcFilter is "all" or "land";
            bool includeCoastal = tcFilter is "all" or "coastal";
            bool includeDeep = tcFilter is "all" or "deep_water";

            var candidates = new List<(HexTileCompleteState Hex, int TierRank)>(totalFrontiers);
            if (includeLand)
                foreach (var h in landFrontiers) candidates.Add((h, 0));
            if (includeCoastal)
                foreach (var h in shallowWaterFrontiers) candidates.Add((h, 1));
            if (includeDeep)
                foreach (var h in deepWaterFrontiers) candidates.Add((h, 2));

            if (territoryId.HasValue && territoryId.Value >= 0)
                candidates = candidates.Where(c => c.Hex.TerritoryIndex == territoryId.Value).ToList();

            var origins = ownArmies.Where(a => a.Column >= 0 && a.Row >= 0 && a.Column < m.WorldWidth && a.Row < m.WorldHeight)
                .Select(a => (a.Column, a.Row, Label: $"Army {a.ArmyGuid}"))
                .Concat(view.Settlements.Where(s => s.Column >= 0 && s.Row >= 0 && s.Column < m.WorldWidth && s.Row < m.WorldHeight)
                    .Select(s => (s.Column, s.Row, Label: MapIdentity.Name(s.Name, $"Settlement_{s.SettlementGuid}"))))
                .OrderBy(o => o.Label, StringComparer.Ordinal).ToList();

            (int? Dist, string SourceLabel) ComputeFrontierDistance(HexTileCompleteState h)
            {
                if (refArmy != null)
                {
                    int d = EstimateWrappedHexDistance(refArmy.Column, refArmy.Row, h.Column, h.Row, m.WorldWidth, m.WorldWrap);
                    return (d, $"Army {refArmy.ArmyGuid}");
                }
                int? best = null;
                string source = string.Empty;
                foreach (var origin in origins)
                {
                    int d = EstimateWrappedHexDistance(origin.Column, origin.Row, h.Column, h.Row, m.WorldWidth, m.WorldWrap);
                    if (best != null && d >= best) continue;
                    best = d;
                    source = origin.Label;
                }
                return (best, source);
            }

            var ranked = candidates
                .Select(c =>
                {
                    var (dist, src) = ComputeFrontierDistance(c.Hex);
                    return (c.Hex, c.TierRank, Dist: dist, SourceLabel: src);
                })
                .OrderBy(x => x.Dist)
                .ThenBy(x => x.TierRank)
                .ThenBy(x => x.Hex.TileIndex)
                .ToList();

            int matchedCount = ranked.Count;
            if (start != 0 && start >= matchedCount)
                return $"ERROR: This filter has {matchedCount} frontier rows. Use an offset within the result.";
            var window = ranked.Skip(start);
            var orderedFrontiers = (limit is int size ? window.Take(size) : window).ToList();
            int end = start + orderedFrontiers.Count;
            string continuation = end < matchedCount ? $", next offset={end}" : "";
            string order = refArmy != null ? $"sorted nearest-first from Army {refArmy.ArmyGuid}" :
                origins.Count > 0 ? "sorted nearest-first from your armies and settlements" : "sorted by terrain and tile";
            var filterParts = new List<string>();
            if (tcFilter != "all") filterParts.Add($"terrainClass=`{tcFilter}`");
            if (territoryId.HasValue) filterParts.Add($"territoryId=`{territoryId.Value}`");
            string filterSuffix = filterParts.Count > 0 ? $", Filters=[{string.Join(", ", filterParts)}]" : string.Empty;
            string showing = $"{orderedFrontiers.Count} of {matchedCount} matched, offset={start}{continuation}";

            sb.AppendLine($"### Exploration Frontier Gateways Bordering Unexplored Cloud (Total=`{totalFrontiers}`: Land=`{landFrontiers.Count}`, CoastalWater=`{shallowWaterFrontiers.Count}`, DeepWaterOcean=`{deepWaterFrontiers.Count}` — Showing `{showing}`, {order}{filterSuffix})");
            sb.AppendLine("- Distance is geometric. Use map_route to check current movement for a specific army.");
            if (landFrontiers.Count == 0 && totalFrontiers > 0)
            {
                sb.AppendLine("- *Note*: `0` walkable Land frontiers remain on the explored map (all remaining frontier gateways are Water).");
            }
            string oceanLabel = !refArmyId.HasValue || refArmy == null ? "DeepWater Ocean — supply armyId to check risk" :
                !refArmy.CanLostAtSea ? "DeepWater Ocean" :
                string.IsNullOrWhiteSpace(m.BridgeVersion) ? "DeepWater Ocean — LostAtSea hazard until Era 4 Three-Masted Ship" :
                $"DeepWater Ocean — LostAtSea hazard for armyId={refArmy.ArmyGuid}";
            foreach (var entry in orderedFrontiers)
            {
                var fh = entry.Hex;
                string classTag = !fh.IsWater
                    ? "Land"
                    : (IsDeepWaterHex(fh)
                        ? oceanLabel
                        : "CoastalWater / ShallowWater");
                string fDistTag = !string.IsNullOrEmpty(entry.SourceLabel) ? $" (~{entry.Dist} steps from {entry.SourceLabel})" : string.Empty;
                sb.AppendLine($"- **({fh.Column},{fh.Row})** [Terr#{fh.TerritoryIndex}, {StripPrefix(fh.TerrainType, "TerrainType_")}, {classTag}]{fDistTag}");
            }
        }

        return sb.ToString().TrimEnd();
    }

    internal static bool IsRememberedFogCuriosity(CuriosityDto? c, HexTileCompleteState? hx) =>
        c != null && (c.DetectedThroughFog || (hx != null && !IsLiveHexState(hx.VisibilityState)));

    internal static bool TryVerifyViewerCuriosity(
        EmpireCompleteHumanView? view,
        CuriosityDto? c,
        IReadOnlyDictionary<int, HexTileCompleteState>? hexByTile,
        bool hexTilesIncluded)
    {
        if (view?.Meta == null || c == null || c.IsCollected || c.CollectibleIndex < 0 || c.TileIndex < 0)
            return false;
        int w = view.Meta.WorldWidth, h = view.Meta.WorldHeight;
        if (w > 0 && h > 0 && (c.TileIndex >= (long)w * h || c.Column < 0 || c.Column >= w || c.Row < 0 || c.Row >= h))
            return false;
        if (hexTilesIncluded)
        {
            if (w <= 0 || h <= 0 || (long)c.Row * w + c.Column != c.TileIndex)
                return false;
            if (hexByTile == null || !hexByTile.TryGetValue(c.TileIndex, out var hx) || hx == null)
                return false;
            if (!IsPlayerHexState(hx.VisibilityState) || hx.Column != c.Column || hx.Row != c.Row || hx.TerritoryIndex != c.TerritoryIndex)
                return false;
            if (IsLiveHexState(hx.VisibilityState))
                return c.IsVisible && hx.CollectibleIndex == c.CollectibleIndex;
            return c.DetectedThroughFog;
        }
        if (hexByTile != null && hexByTile.TryGetValue(c.TileIndex, out var partialHx) && partialHx != null)
        {
            if (!IsPlayerHexState(partialHx.VisibilityState) || partialHx.Column != c.Column || partialHx.Row != c.Row || partialHx.TerritoryIndex != c.TerritoryIndex)
                return false;
            return IsLiveHexState(partialHx.VisibilityState) ? partialHx.CollectibleIndex == c.CollectibleIndex : c.DetectedThroughFog;
        }
        return true;
    }

    public static List<CuriosityDto> GetActionableVisibleCuriosities(EmpireCompleteHumanView view)
    {
        int era = view.EraAndCulture.CurrentEraIndex;
        bool hexTilesIncluded = view.Map.HexTilesIncluded;
        var hexByTile = view.Map.ExploredHexTiles != null && view.Map.ExploredHexTiles.Count > 0
            ? BuildHexLookup(view)
            : null;

        return view.Map.VisibleCollectibles
            .Where(c => c != null && c.IsAvailableToCollect == true &&
                        IsCuriosityCollectibleInEra(c.CollectibleType, era) &&
                        TryVerifyViewerCuriosity(view, c, hexByTile, hexTilesIncluded))
            .ToList();
    }

    public static bool IsCuriosityCollectibleInEra(string? collectibleType, int currentEraIndex)
    {
        if (string.IsNullOrWhiteSpace(collectibleType))
            return true;
        const string prefix = "Curiosity_Era";
        if (collectibleType.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) &&
            collectibleType.Length > prefix.Length &&
            char.IsDigit(collectibleType[prefix.Length]))
        {
            int curiosityEra = collectibleType[prefix.Length] - '0';
            return curiosityEra == currentEraIndex;
        }
        return true;
    }

    // =========================================================================
    // Batch 2 (P0-B): ActiveSieges rendering helpers (viewer-FoW filtered DTO only)
    // =========================================================================

    /// <summary>Null-safe projection of <see cref="MilitaryCompleteState.ActiveSieges"/> (empty on old JSON; filters Bridge v0.6.3 zombie pool-tail slots).</summary>
    public static List<SiegeSummaryDto> GetSafeActiveSieges(EmpireCompleteHumanView? view)
    {
        var military = view?.Military;
        var sieges = military?.ActiveSieges;
        if (sieges == null || sieges.Count == 0)
            return new List<SiegeSummaryDto>();
        // Filter before counting. An explored location alone does not reveal a new siege.
        int viewer = view!.Meta.EmpireIndex;
        return sieges.Where(s => s != null && (s.IsVisibleToViewer || IsSiegeParticipantRow(s, viewer)) &&
            !EnginePanelInspector.IsBridgeV063ZombieSiege(s, view)).ToList();
    }

    /// <summary>
    /// True when the viewer empire is one of the two siege parties (besieger/defender), i.e. it may see
    /// the full siege field set. Third parties only get the public state/participants block.
    /// </summary>
    public static bool IsSiegeParticipantRow(SiegeSummaryDto? s, int viewerEmpireIndex)
    {
        if (s == null)
            return false;
        if (viewerEmpireIndex >= 0)
            return s.BesiegerEmpireIndex == viewerEmpireIndex || s.DefenderEmpireIndex == viewerEmpireIndex;
        return string.Equals(s.ViewerRole, "Besieger", StringComparison.OrdinalIgnoreCase) ||
               string.Equals(s.ViewerRole, "Defender", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// One-line compact siege tag sharing the same canonical vocabulary as the military panel / turn prompt
    /// (v0.6.5 P0-1/RND-004/RND-013): public state/participants for everyone; works/militia/strength are
    /// public engine fields (a visible third-party siege keeps them); assault/sortie/engine flags/army refs
    /// stay participant-only. Militia uses <see cref="SiegeSummaryDto.MilitiaMaximumSize"/> (not the fatigue
    /// cap) and the fortification improvement is localized.
    /// </summary>
    public static string FormatActiveSiegeTag(SiegeSummaryDto? s, int viewerEmpireIndex = -1)
    {
        if (s == null)
            return string.Empty;
        bool participant = IsSiegeParticipantRow(s, viewerEmpireIndex);
        var parts = new List<string>(14);
        parts.Add($"Siege:`{(string.IsNullOrWhiteSpace(s.SiegeState) ? "Active" : s.SiegeState)}`");
        if (!string.IsNullOrWhiteSpace(s.ViewerRole))
            parts.Add($"role=`{s.ViewerRole}`");
        if (s.BesiegerEmpireIndex >= 0)
            parts.Add($"Besieger=`E{s.BesiegerEmpireIndex}`");
        if (s.DefenderEmpireIndex >= 0)
            parts.Add($"Defender=`E{s.DefenderEmpireIndex}`");
        if (!string.IsNullOrWhiteSpace(s.SettlementName))
            parts.Add($"City=`{MapIdentity.Name(s.SettlementName)}`");
        if (s.BattleGuid > 0UL)
            parts.Add($"battleId=`{s.BattleGuid}`");

        // Public summary (visible third-party sieges included; no participant-only action input is exposed).
        if (s.SiegeWorksStock >= 0f || s.SiegeWorksMax >= 0f || s.SiegeWorksNet >= 0f)
        {
            if (s.SiegeWorksStock == 0f && s.SiegeWorksMax == 0f)
            {
                parts.Add(V065RenderFacts.FormatZeroSiegeWorksTag(s, participant));
            }
            else
            {
                string stock = s.SiegeWorksStock >= 0f ? V065RenderFacts.FormatEngineNumber(s.SiegeWorksStock, "F0") : "?";
                string max = s.SiegeWorksMax >= 0f ? V065RenderFacts.FormatEngineNumber(s.SiegeWorksMax, "F0") : "?";
                string net = V065RenderFacts.IsEngineSentinel(s.SiegeWorksNet)
                    ? "?"
                    : V065RenderFacts.FormatEngineNumber(s.SiegeWorksNet, "+0.#;-0.#");
                parts.Add($"Works=`{stock}/{max}`(net {net})");
            }
        }
        string militiaTag = V065RenderFacts.FormatSiegeMilitiaTag(s);
        if (militiaTag.Length > 0)
            parts.Add(militiaTag);
        if (s.BesiegersCombatStrength >= 0f || s.DefendersCombatStrength >= 0f)
        {
            string att = s.BesiegersCombatStrength >= 0f ? ViewerUnitFacts.Measure(participant?s.BesiegersCombatStrengthExact:null,s.BesiegersCombatStrength) : "?";
            string def = s.DefendersCombatStrength >= 0f ? ViewerUnitFacts.Measure(participant?s.DefendersCombatStrengthExact:null,s.DefendersCombatStrength) : "?";
            parts.Add($"Str=`{att} vs {def}`");
        }
        if (participant && (s.SettlementFortification == null || s.SettlementFortification >= 0f))
            parts.Add($"Fortification=`{ViewerUnitFacts.Measure(participant?s.SettlementFortificationExact:null,s.SettlementFortification)}`");
        string fortificationNameTag = V065RenderFacts.FormatSiegeFortificationNameTag(s);
        if (fortificationNameTag.Length > 0)
            parts.Add(fortificationNameTag);
        string provenanceTag = V065RenderFacts.FormatSiegeProvenanceTag(s);
        if (provenanceTag.Length > 0)
            parts.Add(provenanceTag);

        if (participant)
        {
            if (s.CanLaunchAssault == true) parts.Add("CanAssault=`true`");
            if (s.CanLaunchSortie == true) parts.Add("CanSortie=`true`");
            if (s.WaitingForBesiegerFirstAction == true) parts.Add("WaitingForBesiegerFirstAction=`true`");
            string fatigueTag = V065RenderFacts.FormatSiegeFatigueTag(s);
            if (fatigueTag.Length > 0)
                parts.Add(fatigueTag);
            // v0.6.7 (C-M4): canonical engine siege-engines count (0 is meaningful; never hidden for the
            // participant; a negative engine value renders as Unknown, never -1).
            string enginesTag = V065RenderFacts.FormatSiegeEnginesTag(s);
            if (enginesTag.Length > 0)
                parts.Add(enginesTag);
            if (!string.IsNullOrWhiteSpace(s.SiegeEngineFailureFlags) &&
                !s.SiegeEngineFailureFlags.Equals("None", StringComparison.OrdinalIgnoreCase))
                parts.Add($"EngineFailureFlags=`{s.SiegeEngineFailureFlags}`");
        }
        else
        {
            parts.Add("participant-only action inputs withheld");
        }
        return string.Join(", ", parts);
    }

    public static string FormatForeignArmyOwnerTag(EmpireCompleteHumanView? view, int ownerEmpireIndex)
    {
        if (ownerEmpireIndex < 0) return $"E{ownerEmpireIndex}";
        var knownMinor = view?.Diplomacy?.KnownMinorFactions?.FirstOrDefault(
            mf => mf != null && mf.MinorEmpireIndex == ownerEmpireIndex);
        bool isMinor = knownMinor != null ||
            (view?.Meta?.NumberOfMajorEmpires > 0 && ownerEmpireIndex >= view.Meta.NumberOfMajorEmpires);
        if (!isMinor)
            return $"E{ownerEmpireIndex}";
        if (knownMinor != null && !string.IsNullOrWhiteSpace(knownMinor.Name))
        {
            string minorName = EnginePanelInspector.FormatMinorNameTrimmed(knownMinor);
            if (!string.IsNullOrWhiteSpace(minorName) &&
                !minorName.Equals($"Minor_{ownerEmpireIndex}", StringComparison.OrdinalIgnoreCase))
                return $"Minor#{ownerEmpireIndex} {minorName}";
        }
        return $"Minor#{ownerEmpireIndex}";
    }

    public static string FormatHexDistrictLabel(string? ownLocalized, string defName, bool legacyForeign = false, DistrictCompleteState? district = null)
    {
        string def = defName?.Trim() ?? string.Empty;
        if (legacyForeign || def.Length == 0) return OfficialEnglishLocalization.FormatDefinitionLabel(null, def);
        string? title = null;
        if (district != null && district.ExtractResource == true)
        {
            if (!string.IsNullOrWhiteSpace(ownLocalized))
                title = ownLocalized;
            else if (!string.IsNullOrWhiteSpace(district.ExtractorResourceName))
            {
                string rawRes = district.ExtractorResourceName.Trim();
                string normRes = OfficialEnglishLocalization.NormalizeInternalResourceId(rawRes);
                title = OfficialEnglishLocalization.TryResolveExactEnKey(
                    $"%ConstructibleExtractor{normRes}Title",
                    $"%ConstructibleExtractor{rawRes}Title",
                    $"%Constructible{def}Title",
                    "%ConstructibleExtractorTitle");
            }
            else if (district.IsWondrous != true)
            {
                title = OfficialEnglishLocalization.TryResolveExactEnKey(
                    $"%Constructible{def}Title",
                    "%ConstructibleExtractorTitle");
            }
        }
        title ??= def.StartsWith("Extension_Base_", StringComparison.OrdinalIgnoreCase) && def.Length > 15
            ? (def.Equals("Extension_Base_Luxury", StringComparison.OrdinalIgnoreCase)
                ? OfficialEnglishLocalization.TryResolveExactEnKey("%ConstructibleExtractorTitle")
                : OfficialEnglishLocalization.TryResolveExactEnKey($"%ConstructibleExtension{def[15..]}Title", $"%ConstructibleExtension_{def[15..]}Title", $"%ConstructibleExtractor{def[15..]}Title"))
            : (def.LastIndexOf("_Level", StringComparison.OrdinalIgnoreCase) is int li && li > 0 && li + 6 < def.Length
                ? OfficialEnglishLocalization.TryResolveExactEnKey($"%Constructible{def[..li]}Title{def[li..]}", $"%{def[..li]}Title{def[li..]}")
                : null);
        return OfficialEnglishLocalization.FormatDefinitionLabel(title ?? ownLocalized, def);
    }
}
