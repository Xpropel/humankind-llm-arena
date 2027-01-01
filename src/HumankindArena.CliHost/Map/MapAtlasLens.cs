using System.Globalization;
using System.Text;
using System.Text.Json;
using HumankindArena.Contracts;

namespace HumankindArena.CliHost;

public static partial class LiveMapDatabase
{
    // Use the seat's strategic map counts in every summary. Neither current
    // sight nor stealth detection can fill in a missing exploration count.
    internal static bool TryWorldHexCoverage(EmpireCompleteHumanView view, out string total, out string percent)
    {
        total=percent="unknown";
        var m=view.Meta;
        var map=view.Map;
        int explored=map.ExploredTileCount;
        if (m.WorldWidth<=0 || m.WorldHeight<=0 || (long)m.WorldWidth*m.WorldHeight!=map.TotalWorldTiles ||
            map.VisibleTileCount<0 || explored<map.VisibleTileCount || explored>map.TotalWorldTiles ||
            map.HexTilesIncluded && map.ExploredHexTiles?.Count!=explored)return false;
        total=map.TotalWorldTiles.ToString(CultureInfo.InvariantCulture);
        decimal pct=100m*explored/map.TotalWorldTiles;
        percent=pct is >0 and <0.05m ? "<0.1%" : pct is >=99.95m and <100 ? ">99.9%" :
            FormattableString.Invariant($"{pct:F1}%");
        return true;
    }

    // =========================================================================
    // 3. Compact 10-Line Spatial Position Index for Base Turn Prompt
    // =========================================================================
    private static bool KnownCulture(EmpireCompleteHumanView view,int empire) =>
        empire>=0 && (!ActionAvailabilityEvaluator.SupportsBridgeVersion(view,0,6,17) ||
            DiplomaticViewerRules.KnowsMajor(view.Meta,empire));

    public static string BuildCompactPromptSpatialIndex(EmpireCompleteHumanView view)
    {
        var m = view.Meta;
        TryWorldHexCoverage(view, out string total, out string pct);
        var sb = new StringBuilder(1024);

        string detectedStr = view.Map.DetectedTileCount is int det && det >= 0 ? $" | StealthDetected `{det}` explored tiles with detection coverage (may overlap live vision)" : string.Empty;
        sb.AppendLine($"### Spatial Orientation Index (Map `{m.WorldWidth}x{m.WorldHeight}`, x:`0..{m.WorldWidth - 1}` East↔West Wrap=`{m.WorldWrap}`, y:`0..{m.WorldHeight - 1}` South..North | Explored `{view.Map.ExploredTileCount}/{total}` `{pct}`, LiveVisible `{view.Map.VisibleTileCount}`{detectedStr})");
        sb.AppendLine("- _This index omits cells. Check a coordinate with `map_hex`. Other map lenses: `map_atlas`, `map_city`, `map_pins`, `map_route`._");

        if (view.Settlements.Count == 0)
        {
            sb.AppendLine("- **Your Settlements**: None yet (nomadic stage).");
        }
        else
        {
            var cellsByArea=BuildHexLookup(view).Values.ToLookup(h=>h.TerritoryIndex);
            foreach (var s in view.Settlements)
            {
                string sName = MapIdentity.Name(s.Name, $"Settlement_{s.SettlementGuid}");
                int builtQuarters = s.Districts.Count(d => string.Equals(d.DistrictType, "Extension", StringComparison.OrdinalIgnoreCase));
                int haloHexes = s.Districts.Count(d => string.Equals(d.DistrictType, "Exploitation", StringComparison.OrdinalIgnoreCase));
                var terrSet = GetSettlementTerritorySet(s);
                int observed=terrSet.Sum(id=>cellsByArea[id].Count());
                sb.AppendLine($"- **Your {s.Status}** `{sName}` (`cityId={s.SettlementGuid}`{(s.IsCapital ? ", CAPITAL" : "")}) @ **({s.Column}, {s.Row})** in Terr#{s.MainTerritoryIndex} | Span: `{terrSet.Count}` Terrs (`[{string.Join(",", terrSet)}]`, `{observed}` observed hexes), UrbanQuarters=`{builtQuarters}`, ExploitedHalo=`{haloHexes}`, QueuedSites=`{s.ConstructionQueue.Count(q => q.TargetTileIndex >= 0)}`");
            }
        }

        foreach (var a in view.Military.OwnArmies)
        {
            float? mpRatio = EnginePanelInspector.RemainingMovement(a);
            string goToStr = a.GoToDestinationTileIndex >= 0 && m.WorldWidth > 0
                ? $"GoTo=({a.GoToDestinationTileIndex % m.WorldWidth},{a.GoToDestinationTileIndex / m.WorldWidth})"
                : "GoTo=None";
            sb.AppendLine($"- **Your Army** `armyId={a.ArmyGuid}` @ **({a.Column}, {a.Row})** in Terr#{a.TerritoryIndex} | MP={EnginePanelInspector.FormatArmyMpDisplay(mpRatio, a.MovementSpeed)}, Str=`{ViewerUnitFacts.Measure(a.CombatStrengthExact,a.CombatStrength)}`, HP=`{ViewerUnitFacts.Number(a.HealthRatio * 100f)}%`, CanWater=`{a.CanMoveOnWater}`, AutoExplore=`{a.IsAutoExplore}`, {goToStr}");
        }

        var actionableCuriosities = GetActionableVisibleCuriosities(view);
        var landTerrs = MapIdentity.ExploredLand(view);
        int unclaimedCnt = landTerrs.Count(MapIdentity.Unclaimed);
        int preClaimedCnt = landTerrs.Count(t => string.Equals(t.SettlementStatus, "BeingSettled", StringComparison.OrdinalIgnoreCase));
        int foreignClaimedCnt = landTerrs.Count(t => t.OwnerEmpireIndex >= 0 && t.OwnerEmpireIndex != m.EmpireIndex);
        var foreignArmies = view.Military?.VisibleForeignArmies;
        bool foreignUnknown = view.Military != null &&
            (view.Military.VisibleForeignArmiesTotalCount < 0 || view.Military.VisibleForeignArmyCount < 0) &&
            (foreignArmies == null || foreignArmies.Count == 0);
        string foreignArmiesText = foreignUnknown || foreignArmies == null
            ? "unknown"
            : foreignArmies.Count.ToString(CultureInfo.InvariantCulture);
        sb.AppendLine($"- **Known Map Summary**: Explored Land Territories=`{landTerrs.Count}` (Unclaimed=`{unclaimedCnt}`, PreClaimed/Settling=`{preClaimedCnt}`, Foreign/Minor=`{foreignClaimedCnt}`, Owner unknown=`{landTerrs.Count(t => !(t.OwnerEmpireIndex >= 0) && !MapIdentity.Unclaimed(t))}`) | Fog/Visible Curiosities=`{actionableCuriosities.Count}` | Visible Foreign Armies=`{foreignArmiesText}`");

        return sb.ToString().TrimEnd();
    }

    // =========================================================================
    // 4. Sub-Tool 1: map_atlas (Macro Political, Through-Fog Color & Border Atlas)
    // =========================================================================
    public static string ExecuteMapAtlas(EmpireCompleteHumanView view, string? scope, int? filterEmpireId)
    {
        var m = view.Meta;
        bool coverage=TryWorldHexCoverage(view, out string total, out string ratio);
        string normScope = (scope ?? "all").Trim().ToLowerInvariant();
        if (normScope is not ("all" or "unclaimed" or "frontiers" or "empire" or "oceans"))
            return "ERROR: Choose scope=all, unclaimed, frontiers, empire or oceans.";
        if (filterEmpireId is int owner)
        {
            if (!ViewerMapProjection.KnowsOwner(view, owner))
                return "ERROR: Choose your own empire or one identified in your diplomacy panel.";
            if (normScope == "unclaimed")
                return "ERROR: Do not combine scope=unclaimed with an empireId.";
        }
        var appearedSet = BuildAppearedResourceSet(view);
        var hexMap = BuildHexLookup(view);
        bool? investorScope = null;

        // Identify which territories belong to multi-territory cities
        var attachedToCityMap = new Dictionary<int, SettlementCompleteState>();
        foreach (var s in view.Settlements)
        {
            foreach (int tIdx in s.AttachedTerritoryIndices)
            {
                if (tIdx != s.MainTerritoryIndex)
                    attachedToCityMap[tIdx] = s;
            }
        }

        var myTerrSet = view.Map.ExploredTerritories
            .Where(t => t.OwnerEmpireIndex == m.EmpireIndex)
            .Select(t => t.TerritoryIndex)
            .ToHashSet();
        var ownBuiltExtTiles = view.Settlements
            .SelectMany(s => s.Districts)
            .Where(d => string.Equals(d.DistrictType, "Extension", StringComparison.OrdinalIgnoreCase))
            .Select(d => d.TileIndex)
            .ToHashSet();

        var sb = new StringBuilder(8192);
        sb.AppendLine($"## Map Political & Color-Tint Atlas (Turn {m.Turn} — World `{m.WorldWidth}x{m.WorldHeight}`, East↔West Wrap=`{m.WorldWrap}`)");
        string detectedCoverage = view.Map.DetectedTileCount is int detCov && detCov >= 0 ? $" | StealthDetected `{detCov}` explored tiles with detection coverage (may overlap live vision)" : string.Empty;
        string fog=view.Map.VisibleTileCount>=0 && view.Map.ExploredTileCount>=view.Map.VisibleTileCount
            ? (view.Map.ExploredTileCount-view.Map.VisibleTileCount).ToString(CultureInfo.InvariantCulture) : "unknown";
        string cloud=coverage ? (view.Map.TotalWorldTiles-view.Map.ExploredTileCount).ToString(CultureInfo.InvariantCulture) : "unknown";
        sb.AppendLine($"- **Coverage**: Explored `{view.Map.ExploredTileCount}/{total}` hexes | Live Visible `{view.Map.VisibleTileCount}` | Grey Fog `{fog}` | Unexplored Cloud `{cloud}`{detectedCoverage}");
        if (coverage)
            sb.AppendLine($"- World hex coverage {ratio}. Grey fog counts as explored. A discovered territory can still contain unexplored hexes.");
        sb.AppendLine("- **Through-Fog Color Rule**. A known border can persist without live sight. An unidentified border may still be claimed. Current foreign settlement names and stages require sight of the center.");

        if (ActionAvailabilityEvaluator.SupportsBridgeVersion(view,0,6,19))
            sb.AppendLine("- Unclaimed is a border status. Inspect the current camp site with view_panel(tab=\"military\",targetId=\"actions:army:<armyId>\").");
        var observed=hexMap.Values.ToLookup(h=>h.TerritoryIndex);
        var filtered = view.Map.ExploredTerritories
            .Where(t =>
            {
                if (filterEmpireId.HasValue && t.OwnerEmpireIndex != filterEmpireId.Value) return false;
                return normScope switch
                {
                    "oceans" => observed[t.TerritoryIndex].Any(h=>h.IsWater),
                    "unclaimed" => observed[t.TerritoryIndex].Any(h=>!h.IsWater) &&
                        (MapIdentity.Unclaimed(t) || string.Equals(t.SettlementStatus, "BeingSettled", StringComparison.OrdinalIgnoreCase)),
                    "frontiers" =>
                        t.OwnerEmpireIndex != m.EmpireIndex &&
                        t.Adjacencies.Any(a => myTerrSet.Contains(a.AdjacentTerritoryIndex)),
                    "empire" => t.OwnerEmpireIndex == (filterEmpireId ?? m.EmpireIndex),
                    _ => true
                };
            })
            .OrderBy(t => t.TerritoryIndex)
            .ToList();

        int excludedWaterOnlyUnclaimed = 0;
        int excludedNoHexUnclaimed = 0;
        if (normScope is "unclaimed")
        {
            foreach (var ut in view.Map.ExploredTerritories)
            {
                if (filterEmpireId.HasValue && ut.OwnerEmpireIndex != filterEmpireId.Value) continue;
                bool isUnclaimedOrSettling = MapIdentity.Unclaimed(ut) ||
                    string.Equals(ut.SettlementStatus, "BeingSettled", StringComparison.OrdinalIgnoreCase);
                if (!isUnclaimedOrSettling) continue;
                var cells = observed[ut.TerritoryIndex];
                if (cells.Any(h => !h.IsWater)) continue;
                if (cells.Any(h => h.IsWater)) excludedWaterOnlyUnclaimed++;
                else excludedNoHexUnclaimed++;
            }
        }
        string unclaimedExclNote = (excludedWaterOnlyUnclaimed > 0 || excludedNoHexUnclaimed > 0)
            ? $" ({excludedWaterOnlyUnclaimed} water-only observed and {excludedNoHexUnclaimed} border-only unclaimed territory/territories excluded; use scope=\"oceans\" or scope=\"all\" to inspect)"
            : string.Empty;
        if (normScope is "frontiers")
            sb.AppendLine($"- **Filter Scope (`{normScope}`)**: Showing `{filtered.Count}` non-owned territory/territories directly bordering your own territories (`AdjacentToOwn=[...]`). Use `scope=\"unclaimed\"` for unclaimed areas with observed land.");
        else if (normScope is "unclaimed")
            sb.AppendLine($"- Observed land with an unclaimed border or a pending settlement ({filtered.Count}). scope=\"unclaimed\" lists only territories with observed land hexes{unclaimedExclNote}. Check the selected army's current site in the action menu.");
        else if (normScope is "oceans")
            sb.AppendLine($"- Territories with observed water cells ({filtered.Count}). Unseen terrain is unknown.");

        if (filtered.Count == 0)
        {
            sb.AppendLine(normScope is "unclaimed"
                ? $"- No unclaimed territory with observed land hexes matched this filter{unclaimedExclNote}. Use scope=all to inspect known borders."
                : "- No observed territories matched this filter. Use scope=all to inspect known borders.");
            return sb.ToString().TrimEnd();
        }

        foreach (var t in filtered)
        {
            string tName = MapIdentity.Name(t.Name, $"Territory_{t.TerritoryIndex}");
            string colorState = ClassifyTerritoryColorAndClaimState(t, view, attachedToCityMap, hexMap);
            int walkableTile = FindKnownWalkableTileInTerritory(t, hexMap, appearedSet, view, out int wx, out int wy);
            string coordHint = walkableTile >= 0 ? $"EntryCoord=({wx},{wy})"
                : hexMap.TryGetValue(t.VisualCenterTileIndex, out var center) && center.TerritoryIndex == t.TerritoryIndex
                    ? $"Center=({center.Column},{center.Row})" : "EntryCoord=Unknown";
            string settleStr = MapIdentity.Unclaimed(t) ? " | Check site eligibility and price with the selected army" : string.Empty;
            string sphereStr = (KnownCulture(view,t.DominantCultureEmpireIndex) ? $" | CultureDom=E{t.DominantCultureEmpireIndex}" : "") +
                               (SocietyVisibility.KnownReligion(view,t.DominantReligionIndex) ? $", RelDom=Rel#{t.DominantReligionIndex}" : "");

            var adjOwnTerrs = t.OwnerEmpireIndex != m.EmpireIndex
                ? t.Adjacencies
                    .Where(a => myTerrSet.Contains(a.AdjacentTerritoryIndex))
                    .Select(a => $"Terr#{a.AdjacentTerritoryIndex}")
                    .Distinct()
                    .ToList()
                : new List<string>();
            string bordersOwnStr = adjOwnTerrs.Count > 0
                ? $" | **AdjacentToOwn=[{string.Join(", ", adjOwnTerrs)}]**"
                : string.Empty;

            var visibleDeps = CollectRevealedTerritoryDeposits(view, t, appearedSet, hexMap)
                .Select(d =>
                {
                    string rId = RevealedResourceId(d.ResourceName, appearedSet);
                    string rTitle = OfficialEnglishLocalization.ResolveOfficialTitle(rId, d.LocalizedResourceName) ?? rId;
                    string state = ExtractorStatus(view, d, hexMap, ownBuiltExtTiles.Contains(d.TileIndex));
                    if (state == "BUILT") state = "Built";
                    string depIdPart = ActionAvailabilityEvaluator.LegacyDepositLabels(view) && d.DepositIndex >= 0 ? $",depId={d.DepositIndex}" : string.Empty;
                    return $"{rTitle}({rId})@({d.Column},{d.Row})[{state}{depIdPart}{DepositStateTag(view, d, hexMap, ref investorScope)}]";
                })
                .ToList();
            string depStr = visibleDeps.Count > 0 ? string.Join(", ", visibleDeps) : "None discovered";

            var knownBorders = t.Adjacencies
                .Where(a => view.Map.ExploredTerritories.Any(other => other.TerritoryIndex == a.AdjacentTerritoryIndex))
                .Select(a => $"Terr#{a.AdjacentTerritoryIndex}").ToList();
            string borders = knownBorders.Count > 0 ? string.Join(", ", knownBorders) : "None observed";

            var exploredCenters = hexMap.Values
                .Where(h => h.TerritoryIndex == t.TerritoryIndex &&
                            CanSeeImprovements(view, t.OwnerEmpireIndex, h) &&
                            !string.IsNullOrWhiteSpace(h.DistrictName) &&
                            (h.DistrictName.Equals("Extension_Base_CityCenter", StringComparison.OrdinalIgnoreCase) ||
                             h.DistrictName.Equals("Extension_Base_AdministrativeCenter", StringComparison.OrdinalIgnoreCase)))
                .ToList();
            string centerKindTag = string.Empty;
            var mainPlazaHex = exploredCenters.FirstOrDefault(h => h.DistrictName.Equals("Extension_Base_CityCenter", StringComparison.OrdinalIgnoreCase));
            var adminHex = mainPlazaHex == null
                ? exploredCenters.FirstOrDefault(h => h.DistrictName.Equals("Extension_Base_AdministrativeCenter", StringComparison.OrdinalIgnoreCase))
                : null;
            if (mainPlazaHex != null)
                centerKindTag = $" | Center=`MainPlaza@({mainPlazaHex.Column},{mainPlazaHex.Row})` [City Main Territory]";
            else if (adminHex != null)
                centerKindTag = $" | Center=`AttachedAdmin@({adminHex.Column},{adminHex.Row})` [Attached Territory]";

            string obsKindTag = MapIdentity.Unclaimed(t)
                ? (observed[t.TerritoryIndex].Any(h => !h.IsWater) ? " [LandObserved]"
                    : (observed[t.TerritoryIndex].Any(h => h.IsWater) ? " [WaterOnlyObserved]" : " [NoHexesObserved]"))
                : string.Empty;
            sb.AppendLine($"- **Terr#{t.TerritoryIndex} `{tName}`** | **Color/Claim**: `{colorState}`{obsKindTag}{centerKindTag}{bordersOwnStr} | Observed cells=`{observed[t.TerritoryIndex].Count()}` | {coordHint}{settleStr}{sphereStr}{V065FollowupRenderFacts.FormatTerritoryStatusTag(t, m.WorldWidth)}");
            sb.AppendLine($"  - Discovered Deposits: {depStr} | Borders: [{borders}]");
        }

        return sb.ToString().TrimEnd();
    }

    // A territory fraction cannot authenticate a city. Resolve the live center for this viewer.
    public static bool ShouldExposeForeignTerritorySettlementGuid(EmpireCompleteHumanView view,TerritoryCompleteState? t) =>
        view!=null && t!=null && ForeignCenterObserved(view,t,BuildHexLookup(view));

    private static bool ForeignCenterObserved(EmpireCompleteHumanView view,TerritoryCompleteState row,
        IReadOnlyDictionary<int, HexTileCompleteState> hexes)
    {
        if (row==null || row.SettlementGuid==0 || row.OwnerEmpireIndex is not int owner || owner<0 ||
            owner==view.Meta.EmpireIndex || row.Claimed==false ||
            string.IsNullOrWhiteSpace(row.SettlementName) && row.AdminCenterTileIndex<0 ||
            !view.Map.ExploredTerritories.Contains(row) ||
            view.Map.ExploredTerritories.Count(t=>t?.TerritoryIndex==row.TerritoryIndex)!=1 ||
            !hexes.Values.Any(h=>h.TerritoryIndex==row.TerritoryIndex))return false;
        if (!ActionAvailabilityEvaluator.SupportsBridgeVersion(view,0,6,17))
            return hexes.Values.Any(h=>h.TerritoryIndex==row.TerritoryIndex && IsLiveHexState(h.VisibilityState) &&
                (h.TileIndex==row.SettlementCenterTileIndex || h.TileIndex==row.AdminCenterTileIndex &&
                 string.Equals(h.DistrictName,"Extension_Base_CityCenter",StringComparison.OrdinalIgnoreCase)));
        return ViewerMapProjection.KnowsOwner(view,owner) &&
            hexes.TryGetValue(row.SettlementCenterTileIndex,out var center) && center.VisibilityState=="LiveVisible" &&
            view.Map.ExploredTerritories.Count(t=>t!=null && t.TerritoryIndex==center.TerritoryIndex &&
                t.OwnerEmpireIndex==owner && t.SettlementGuid==row.SettlementGuid &&
                t.SettlementCenterTileIndex==center.TileIndex)==1;
    }

    // A foreign city's ID can appear on multiple attached territories. Prefer the observed
    // main settlement, but keep explicit Terr# queries scoped to the requested territory.
    private static bool HasVisibleSettlementCenter(TerritoryCompleteState territory,
        IReadOnlyDictionary<int, HexTileCompleteState> hexes)
    {
        if (territory.SettlementCenterTileIndex >= 0)
            return hexes.TryGetValue(territory.SettlementCenterTileIndex, out var center) &&
                   center.TerritoryIndex == territory.TerritoryIndex && IsLiveHexState(center.VisibilityState);
        return hexes.Values.Any(h => h.TerritoryIndex == territory.TerritoryIndex && IsLiveHexState(h.VisibilityState) &&
            string.Equals(h.DistrictName, "Extension_Base_CityCenter", StringComparison.OrdinalIgnoreCase));
    }

    private static string ClassifyTerritoryColorAndClaimState(
        TerritoryCompleteState t,
        EmpireCompleteHumanView view,
        Dictionary<int, SettlementCompleteState> ownAttachedCityByTerr,
        IReadOnlyDictionary<int, HexTileCompleteState> hexes)
    {
        if (MapIdentity.Unclaimed(t))
            return "Unclaimed_Neutral (White Dotted Frontier)";
        if (!(t.OwnerEmpireIndex >= 0))
            return $"Owner={MapIdentity.Owner(t)} | OwnedByCity={t.IsOwnedByCity?.ToString() ?? "Unknown"}";

        bool isSelf = t.OwnerEmpireIndex == view.Meta.EmpireIndex;
        bool isMinor = !isSelf && (view.Diplomacy.KnownMinorFactions.Any(mf => mf.MinorEmpireIndex == t.OwnerEmpireIndex) ||
                       (view.Meta.NumberOfMajorEmpires > 0 && t.OwnerEmpireIndex >= view.Meta.NumberOfMajorEmpires));
        string ownerColorTag = isSelf
            ? $"YOUR_COLOR (Empire #{t.OwnerEmpireIndex})"
            : (isMinor ? $"MinorFaction #{t.OwnerEmpireIndex} Color" : $"Empire #{t.OwnerEmpireIndex} Color");

        if (t.IsBeingTakenAway==true)
            return $"Contested_Occupied_Or_Annexing [{ownerColorTag}]";

        string st = MapIdentity.Status(t);
        bool canShowId = (isSelf && t.SettlementGuid > 0UL) || ForeignCenterObserved(view,t,hexes);
        bool isCityLike = t.IsOwnedByCity == true || st.Equals("City", StringComparison.OrdinalIgnoreCase);

        if (isMinor)
        {
            string mName = canShowId && !string.IsNullOrWhiteSpace(t.SettlementName)
                ? $", City={MapIdentity.Name(t.SettlementName)}"
                : string.Empty;
            string mId = canShowId ? $", {(isCityLike ? "cityId" : "settlementId")}={t.SettlementGuid}" : string.Empty;
            return $"Independent_People_Territory [{ownerColorTag}, Status={st}{mName}{mId}]";
        }

        string settleIdSuffix = canShowId ? $", settlementId={t.SettlementGuid}" : string.Empty;
        if (st.Equals("BeingSettled", StringComparison.OrdinalIgnoreCase))
            return $"PreClaimed_SettlingOutpost [{ownerColorTag} — Outpost Camp Under Construction{settleIdSuffix}]";
        if (st.Equals("Evolving", StringComparison.OrdinalIgnoreCase))
            return $"Evolving_To_City [{ownerColorTag}{settleIdSuffix}]";
        if (st.Equals("Camp", StringComparison.OrdinalIgnoreCase))
            return $"Claimed_Outpost [{ownerColorTag}{settleIdSuffix}]";

        if (isSelf && ownAttachedCityByTerr.TryGetValue(t.TerritoryIndex, out var parentCity))
            return $"City_Attached_Territory [{ownerColorTag}, Attached to {MapIdentity.Name(parentCity.Name)} (cityId={parentCity.SettlementGuid})]";

        if (isCityLike)
        {
            string sName = canShowId && !string.IsNullOrWhiteSpace(t.SettlementName)
                ? $", City={MapIdentity.Name(t.SettlementName)}"
                : "";
            string cityIdPart = canShowId ? $", cityId={t.SettlementGuid}" : "";
            return $"City_Core_Or_Jurisdiction [{ownerColorTag}{sName}{cityIdPart}]";
        }

        return $"Claimed [{ownerColorTag}, Status={st}{settleIdSuffix}]";
    }
}
