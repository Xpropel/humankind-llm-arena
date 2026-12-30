using System.Globalization;
using System.Text;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;

namespace HumankindArena.CliHost;

public static partial class EnginePanelInspector
{
    internal static string FormatMilitaryNativePreviewsOverviewLine() =>
        "- *Native Previews*: `view_panel(tab=\"military\", targetId=\"army_actions:<armyId>\" (live bridge) | \"previews\"|\"actions:army:<armyId>|squadron:<sqId>\"|\"range:<armyId>:<maxTurns>\"|\"ransack_trade:<tile>\"|\"nuclear:<sqId>[:x,y]\"|\"infiltrate_fx:active:<armyId>|<armyId>[:<unitId>]:<type>:<tile>\"|\"steal_target:<armyId>:<terr>\"|\"leech:<armyId>:<terr>\"|\"stealing_trade:army:<armyId>|<infoIdx>\"|\"manipulated:<cityId>\"|\"stealth_detection:<terr>\"|\"<cityId>:fortification:<districtGuid>\" (own cities only) | \"unit_props:<strategicUnitId>\" (live bridge) | \"veterancy:<strategicUnitId>\" (live bridge; strategic OwnArmies ID, not tactical [bu=<id>]) | \"unit_def:<defName>[:<cityId>]\")`.";

    public static bool IsMilitaryNativePreviewsSelector(string? targetId) =>
        string.Equals(targetId?.Trim(), "previews", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Renders a read-only, seat-isolated discovery catalog of all player-safe native military,
    /// combat, air, siege, stealth, fortification, and war-score preview routes wired in this build.
    /// Zero orders are dispatched and no hidden foreign or fogged entities are disclosed.
    /// </summary>
    public static string FormatMilitaryNativeBreakdownsOverview(EmpireCompleteHumanView view)
    {
        if (view?.Meta == null || view.Meta.EmpireIndex < 0)
            return "Native military preview catalog unavailable: missing viewer identity.";

        int seat = view.Meta.EmpireIndex;
        int turn = view.Meta.Turn;
        var mil = view.Military;
        var sb = new StringBuilder(2048);

        sb.AppendLine($"## Native Military, Combat, Air, Siege & Stealth Previews | E{seat} T{turn}");
        sb.AppendLine("Read only. Every route below forwards to a player-safe native evaluation or public UI pin tooltip; no order is sent.");

        sb.AppendLine("### Army, Movement & Formation Actions (`tab=\"military\"`)");
        sb.AppendLine("- `actions:army:<armyId>` / `actions:squadron:<squadronId>` — native `RequestArmyAction` button legality (live bridge).");
        sb.AppendLine("- `army_actions:<armyId>[:<x>,<y>|<tileIndex>]` — native `RequestArmyUnitsAction` mixed-army per-unit legality (live bridge).");
        sb.AppendLine("- `range:<armyId>:<maxTurns>` — native `RequestReachableTiles` movement reachability (live bridge).");
        sb.AppendLine("- `cut_forest:<armyId>` — native `RequestAvailableCutForest` tile yields and failure flags.");
        sb.AppendLine("- `status_fx:<ownEntityGuid>` — active status effects on an own army, squadron, unit, or settlement.");
        sb.AppendLine("- `unit_props:<strategicUnitId>` / `unit_def:<defName>[:<cityId>]` — native `RequestUnitPropertiesEvaluation` (live bridge; strategic `OwnArmies` ID, not tactical `[bu=<id>]`).");
        sb.AppendLine("- `veterancy:<strategicUnitId>` — native `RequestVeterancyEvaluation` (live bridge; offline XP/Veterancy snapshot on `unit:<id>`).");
        sb.AppendLine("- Tool `map_route(armyId, x, y, maxTurns, ...)` — native `RequestPathfindAsync` route preview.");

        sb.AppendLine("### Battle, Siege & Fortification Previews");
        sb.AppendLine("- Tool `battle_preview(armyId, targetArmyId | targetCityId | targetX+targetY)` — native `RequestBattlePreview` + seat-safe `RequestBattleArea` arena/deployment counts.");
        sb.AppendLine("- `battle:<battleGuid>:roster|retreat|instant[:assault|:sortie]` — battle roster, `RequestCanRetreatBattle`, or (when allowed) instant-resolve preview.");
        sb.AppendLine("- `battle:<battleGuid>:join:<armyId>:<tile|x,y>` — native `RequestJoinBattleAvailability`.");
        sb.AppendLine("- `<cityId>:fortification:<districtGuid>` (on `tab=\"military\"` or `tab=\"cities\"`) — native `RequestDistrictFortificationBreakdownEvaluation` (own city districts only).");

        sb.AppendLine("### Air, Strategic Strikes & Anti-Air Previews (`tab=\"military\"`)");
        sb.AppendLine("- `patrol:<squadronId>` — native `RequestSquadronPatrolFailures` per-aircraft patrol legality.");
        sb.AppendLine("- `airport:<armyId>:<depTile|x,y>:<arrTile|x,y>` — native `RequestUseAirportFailures` airlift legality.");
        sb.AppendLine("- `anti_air:<terrIdx>[:<empireIdx>]` — native `RequestAntiAirStrengthBreakdown` (omit owner for own territory; foreign pin requires full live sight).");
        sb.AppendLine("- `nuclear:<squadronId>[:<tile|x,y>]` — per-unit nuclear readiness and live-visible target tile flags.");
        sb.AppendLine("- `bombard:<air_strike|artillery_strike|missile_strike>:<formationId>:<units>:<x>:<y>` — native `RequestBombardPreview`.");

        sb.AppendLine("### Ransack, Infiltration, Trade Theft & Stealth Previews");
        sb.AppendLine("- `ransack` / `ransack:<armyId>:<terrIdx>` — active ransacks and native `RequestRansackTargetsOnTerritory` rewards/flags.");
        sb.AppendLine("- `ransack_trade:<tile|x,y>` — native `RequestRansackTradeNodePreview` on a live-visible tile.");
        sb.AppendLine("- `infiltrate:<armyId>:<terrIdx>` — native `RequestInfiltrationActionsCandidates` for an explored territory.");
        sb.AppendLine("- `infiltrate_fx:active:<armyId|infoIdx>` / `infiltrate_fx:<armyId>[:<unitId>]:<type>:<tile|x,y>` — native `RequestInfiltrationEffects`.");
        sb.AppendLine("- `steal_target:<armyId>:<terrIdx>` — native `RequestStealTargetOnTerritory`.");
        sb.AppendLine("- `leech:<armyId>:<terrIdx>` — native `RequestLeechTargetsOnTerritory`.");
        sb.AppendLine("- `stealing_trade:army:<armyId>` / `stealing_trade:<infoIdx>` — native `RequestStealingTradeBreakdown`.");
        sb.AppendLine("- `manipulated:<settlementGuid>` — native `RequestManipulatedStatusEffects` (own city or city actively targeted by own `ManipulateCity`).");
        sb.AppendLine("- `stealth:<armyId>` / `stealth:squadron:<squadronId>` — native `RequestStealthRegenNet` (own formation only).");
        sb.AppendLine("- `stealth_detection:<terrIdx>` (also `tab=\"territories\", targetId=\"stealth:<terrIdx>\"`) — public UI pin `StealthTerritoryDetectionDetailsRequest` tooltip.");
        sb.AppendLine("- *Unwired (FoW-safety)*: raw `RequestTerritoryStealthDetection` is intentionally NOT exposed (`UseBestDetectionAgainstObserver=true` scans all major empires via `StealthAncillary.GetBestStealthDetection`; current bridge builds lack `IStealthDetectionTerritoryProvider` and full `Evaluate` IL proof).");

        sb.AppendLine("### War Score & Shared Units (`tab=\"diplomacy\"`)");
        sb.AppendLine("- `<peerEmpireIdx>:warscore` — native `RequestWarScoreBreakdown` (direct bilateral war only).");
        sb.AppendLine("- `<peerEmpireIdx>:shared_units` — native `RequestSharedUnitsInfo` (Diplomacy Expansion active + confirmed full contact).");

        AppendLiveMilitaryPreviewSuggestions(sb, view, seat, mil);
        return SanitizePlayerText(sb.ToString().TrimEnd());
    }

    private static void AppendLiveMilitaryPreviewSuggestions(
        StringBuilder sb,
        EmpireCompleteHumanView view,
        int seat,
        MilitaryCompleteState? mil)
    {
        var items = new List<string>(8);

        var ownArmy = SelectPreferredPreviewArmy(mil, seat);
        if (ownArmy != null)
        {
            string aId = ownArmy.ArmyGuid.ToString(CultureInfo.InvariantCulture);
            items.Add($"army_actions:{aId}");
            items.Add($"actions:army:{aId}");
            items.Add($"cut_forest:{aId}");
            items.Add($"stealth:{aId}");
            var firstUnit = ownArmy.Units?.FirstOrDefault(u => u?.UnitGuid is ulong ug && ug > 0UL);
            if (firstUnit?.UnitGuid is ulong ug)
            {
                items.Add($"unit_props:{ug.ToString(CultureInfo.InvariantCulture)}");
                items.Add($"veterancy:{ug.ToString(CultureInfo.InvariantCulture)}");
            }
        }

        var ownSq = mil?.OwnSquadrons?.FirstOrDefault(s => s != null && s.OwnerEmpireIndex == seat && s.SquadronGuid > 0UL);
        if (ownSq != null)
        {
            string sqId = ownSq.SquadronGuid.ToString(CultureInfo.InvariantCulture);
            items.Add($"patrol:{sqId}");
            items.Add($"stealth:squadron:{sqId}");
        }

        var ownCityWithDistrict = view.Settlements?.FirstOrDefault(s =>
            s != null && s.SettlementGuid > 0UL &&
            s.Districts != null && s.Districts.Any(d =>
                d != null && d.DistrictGuid > 0UL &&
                EmpirePreviewChecks.CanInspectFortification(view, s.SettlementGuid, d.DistrictGuid)));
        if (ownCityWithDistrict != null)
        {
            ulong distId = ownCityWithDistrict.Districts.First(d =>
                d != null && d.DistrictGuid > 0UL &&
                EmpirePreviewChecks.CanInspectFortification(view, ownCityWithDistrict.SettlementGuid, d.DistrictGuid)).DistrictGuid;
            items.Add($"{ownCityWithDistrict.SettlementGuid}:fortification:{distId}");
        }

        var ownActiveBattle = mil?.ActiveBattles?.FirstOrDefault(b =>
            b != null && b.BattleGuid > 0UL && !b.IsFinished && TacticalGuard.Participant(b, seat));
        if (ownActiveBattle != null)
            items.Add($"battle:{ownActiveBattle.BattleGuid}:roster");

        var ownActiveInf = mil?.ActiveInfiltrations?.FirstOrDefault(inf =>
            inf != null && inf.ArmyEmpireIndex == seat && inf.ArmyGuid > 0UL &&
            ActionAvailabilityEvaluator.IsAllocatedInfiltration(inf));
        if (ownActiveInf != null)
            items.Add($"infiltrate_fx:active:{ownActiveInf.ArmyGuid}");

        var ownActiveTheftArmy = mil?.OwnArmies?.FirstOrDefault(a =>
            a != null && a.OwnerEmpireIndex == seat && a.ArmyGuid > 0UL &&
            CombatPreviewChecks.HasActiveTradeTheftForArmy(view, a.ArmyGuid));
        if (ownActiveTheftArmy != null)
            items.Add($"stealing_trade:army:{ownActiveTheftArmy.ArmyGuid}");

        if (items.Count > 0)
        {
            sb.AppendLine("### Ready-to-Call Examples for This Seat");
            sb.AppendLine("- " + string.Join(", ", items.Select(x => $"`{x}`")));
        }
    }

    private static ArmyCompleteState? SelectPreferredPreviewArmy(MilitaryCompleteState? mil, int seat)
    {
        if (mil?.OwnArmies == null || mil.OwnArmies.Count == 0)
            return null;

        var activeBattles = mil.ActiveBattles ?? new List<BattleCompleteState>();
        var activeSiegeBattleGuids = new HashSet<ulong>();
        var siegeTiles = new HashSet<int>();
        if (mil.ActiveSieges != null)
        {
            foreach (var sg in mil.ActiveSieges)
            {
                if (sg == null || (sg.BesiegerEmpireIndex != seat && sg.DefenderEmpireIndex != seat))
                    continue;
                if (sg.BattleGuid > 0UL)
                    activeSiegeBattleGuids.Add(sg.BattleGuid);
                if (sg.TileIndex >= 0)
                    siegeTiles.Add(sg.TileIndex);
            }
        }

        var siegeArmyGuids = new HashSet<ulong>();
        var engagedArmyGuids = new HashSet<ulong>();
        foreach (var b in activeBattles)
        {
            if (b == null || b.BattleGuid == 0UL || b.IsFinished || !TacticalGuard.Participant(b, seat))
                continue;
            bool isSiege = activeSiegeBattleGuids.Contains(b.BattleGuid) ||
                (b.BattleType?.Contains("Siege", StringComparison.OrdinalIgnoreCase) ?? false);
            if (b.AttackerMainArmyGuid > 0UL)
            {
                engagedArmyGuids.Add(b.AttackerMainArmyGuid);
                if (isSiege) siegeArmyGuids.Add(b.AttackerMainArmyGuid);
            }
            if (b.DefenderMainArmyGuid > 0UL)
            {
                engagedArmyGuids.Add(b.DefenderMainArmyGuid);
                if (isSiege) siegeArmyGuids.Add(b.DefenderMainArmyGuid);
            }
        }

        ArmyCompleteState? best = null;
        int bestRank = int.MaxValue;
        foreach (var a in mil.OwnArmies)
        {
            if (a == null || a.OwnerEmpireIndex != seat || a.ArmyGuid == 0UL)
                continue;
            int rank = 3;
            bool slotIsSiege = false;
            bool slotIsBattle = false;
            if (a.ViewerBattleSlot is int slot && slot >= 0 && slot < activeBattles.Count &&
                activeBattles[slot] is { IsFinished: false } sb && TacticalGuard.Participant(sb, seat))
            {
                slotIsBattle = true;
                slotIsSiege = activeSiegeBattleGuids.Contains(sb.BattleGuid) ||
                    (sb.BattleType?.Contains("Siege", StringComparison.OrdinalIgnoreCase) ?? false);
            }
            if (siegeArmyGuids.Contains(a.ArmyGuid) || slotIsSiege || (a.TileIndex >= 0 && siegeTiles.Contains(a.TileIndex)))
                rank = 0;
            else if (engagedArmyGuids.Contains(a.ArmyGuid) || slotIsBattle || a.OwnCondition?.IsLockedByBattle == true)
                rank = 1;
            else if (a.IsLocked == true || (!string.IsNullOrWhiteSpace(a.State) &&
                     !string.Equals(a.State, "Idle", StringComparison.OrdinalIgnoreCase) &&
                     !string.Equals(a.State, "None", StringComparison.OrdinalIgnoreCase)))
                rank = 2;

            if (rank < bestRank)
            {
                best = a;
                bestRank = rank;
                if (bestRank == 0)
                    break;
            }
        }
        return best;
    }

    public static string FormatAirInfrastructureCounts(EmpireCompleteHumanView? view)
    {
        if (view?.Military == null || view.Military.AirportTileIndices == null)
            return "Aerodromes=`unknown`, AirportSpawnSites=`unknown`";

        int? width = view.Meta != null && view.Meta.WorldWidth > 0 ? (int?)view.Meta.WorldWidth : null;
        int? height = view.Meta != null && view.Meta.WorldHeight > 0 ? (int?)view.Meta.WorldHeight : null;
        long worldSize = width is int w && height is int h ? (long)w * h : 0L;

        bool settlementsObserved = view.Settlements != null;
        var defByTile = new Dictionary<int, string>();
        if (view.Settlements != null)
        {
            foreach (var s in view.Settlements)
            {
                if (s?.Districts == null) continue;
                foreach (var d in s.Districts)
                {
                    if (d == null || d.TileIndex < 0 || (worldSize > 0L && d.TileIndex >= worldSize)) continue;
                    if (!string.IsNullOrWhiteSpace(d.DefinitionName) && !defByTile.ContainsKey(d.TileIndex))
                        defByTile[d.TileIndex] = d.DefinitionName.Trim();
                }
            }
        }

        int aerodromes = 0, cityAirports = 0, unclassified = 0;
        var nativeSet = new HashSet<int>();
        foreach (int t in view.Military.AirportTileIndices)
        {
            if (t < 0 || (worldSize > 0L && t >= worldSize) || !nativeSet.Add(t))
                continue;
            defByTile.TryGetValue(t, out string? def);
            if (string.Equals(def, "Extension_Base_Airfield", StringComparison.OrdinalIgnoreCase))
                aerodromes++;
            else if (string.Equals(def, "Extension_Base_Airport", StringComparison.OrdinalIgnoreCase))
                cityAirports++;
            else
                unclassified++;
        }

        int extraAero = 0, extraPort = 0;
        var seenExtraAero = new HashSet<int>();
        var seenExtraPort = new HashSet<int>();
        if (view.Settlements != null)
        {
            foreach (var s in view.Settlements)
            {
                if (s?.Districts == null) continue;
                foreach (var d in s.Districts)
                {
                    if (d == null || d.TileIndex < 0 || (worldSize > 0L && d.TileIndex >= worldSize)) continue;
                    if (string.Equals(d.Status?.Trim(), "Ruined", StringComparison.OrdinalIgnoreCase)) continue;
                    if (nativeSet.Contains(d.TileIndex)) continue;
                    if (string.Equals(d.DefinitionName?.Trim(), "Extension_Base_Airfield", StringComparison.OrdinalIgnoreCase) && seenExtraAero.Add(d.TileIndex))
                        extraAero++;
                    else if (string.Equals(d.DefinitionName?.Trim(), "Extension_Base_Airport", StringComparison.OrdinalIgnoreCase) && seenExtraPort.Add(d.TileIndex))
                        extraPort++;
                }
            }
        }

        if (settlementsObserved && view.Military.AirportTileIndices.Count == 0 &&
            aerodromes == 0 && cityAirports == 0 && unclassified == 0 && extraAero == 0 && extraPort == 0)
        {
            if (view.Military.MissileSiloTileIndices != null &&
                view.Military.MissileSiloTileIndices.Count == 0 &&
                IsPreIndustrialAirEra(view))
                return "Aerodromes=`0` (pre-air era / none built), AirportSpawnSites=`0` (pre-air era / none built)";
            return "Aerodromes=`0` (none built), AirportSpawnSites=`0` (none built)";
        }

        var parts = new List<string>(5)
        {
            $"Aerodromes=`{aerodromes}`",
            $"AirportSpawnSites=`{cityAirports}`"
        };
        if (unclassified > 0) parts.Add($"UnclassifiedAirFields=`{unclassified}`");
        if (extraAero > 0) parts.Add($"ExtraAerodromes=`{extraAero}`");
        if (extraPort > 0) parts.Add($"ExtraBuiltCityAirports=`{extraPort}`");
        return string.Join(", ", parts);
    }

    private static bool IsPreIndustrialAirEra(EmpireCompleteHumanView view)
    {
        var ec = view.EraAndCulture;
        if (ec == null || ec.CurrentEraIndex < 0 || ec.CurrentEraIndex >= 5)
            return false;
        // CurrentEraIndex is non-nullable and defaults to 0 on unpopulated DTOs.
        if (ec.CurrentEraIndex == 0 && string.IsNullOrWhiteSpace(ec.CurrentEraName))
            return false;
        if (view.Technology?.AllTechnologies != null)
        {
            foreach (var t in view.Technology.AllTechnologies)
            {
                if (t == null || !IsTechNodeCompleted(t) || t.UnlockedConstructibles == null)
                    continue;
                if (t.UnlockedConstructibles.Any(u =>
                    string.Equals(u, "Extension_Base_Airfield", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(u, "Extension_Base_Airport", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(u, "Extension_Base_MissileSilo", StringComparison.OrdinalIgnoreCase)))
                    return false;
            }
        }
        return true;
    }

    private static string FormatExtraBuiltDistrictDetails(
        AirSpawnSiteIndex index,
        List<int> tiles,
        Func<int, string> xy)
    {
        if (tiles.Count == 0)
            return string.Empty;
        var details = new List<string>(tiles.Count);
        foreach (int t in tiles)
        {
            index.DefinitionNameByTile.TryGetValue(t, out string? defName);
            index.DistrictGuidByTile.TryGetValue(t, out ulong distGuid);
            string defPart = string.IsNullOrWhiteSpace(defName) ? "Unknown" : $"`{defName}`";
            string guidPart = distGuid > 0UL
                ? $", districtGuid={distGuid.ToString(CultureInfo.InvariantCulture)}"
                : string.Empty;
            details.Add($"{xy(t)}: {defPart}{guidPart}");
        }
        return $" | Districts: [{string.Join("; ", details)}]";
    }

    private static (List<int> Aerodromes, List<int> Airports, List<int> Unclassified) ClassifyNativeAirfieldTiles(
        AirSpawnSiteIndex index)
    {
        var aerodromes = new List<int>();
        var airports = new List<int>();
        var unclassified = new List<int>();
        foreach (int t in index.ValidAirportTiles)
        {
            index.DefinitionNameByTile.TryGetValue(t, out string? def);
            if (string.Equals(def, "Extension_Base_Airfield", StringComparison.OrdinalIgnoreCase))
                aerodromes.Add(t);
            else if (string.Equals(def, "Extension_Base_Airport", StringComparison.OrdinalIgnoreCase))
                airports.Add(t);
            else
                unclassified.Add(t);
        }
        return (aerodromes, airports, unclassified);
    }

    private static string FormatClassifiedAirfieldGroups(
        AirSpawnSiteIndex index,
        List<int> aerodromes,
        List<int> airports,
        List<int> unclassified,
        Func<int, string> xy)
    {
        var groups = new List<string>(3)
        {
            aerodromes.Count > 0
                ? $"Aerodromes ({aerodromes.Count}): {string.Join(", ", aerodromes.Select(t => FormatEmpireSpawnSiteEntry(index, t, xy)))}"
                : "Aerodromes (0)",
            airports.Count > 0
                ? $"AirportSpawnSites ({airports.Count}): {string.Join(", ", airports.Select(t => FormatEmpireSpawnSiteEntry(index, t, xy)))}"
                : "AirportSpawnSites (0)"
        };
        if (unclassified.Count > 0)
        {
            groups.Add($"Unclassified ({unclassified.Count}): {string.Join(", ", unclassified.Select(t => FormatEmpireSpawnSiteEntry(index, t, xy)))}");
        }
        return string.Join(" | ", groups);
    }

    private static void AppendEmpireAirfieldHeaderLines(
        StringBuilder text,
        AirSpawnSiteIndex index,
        Func<int, string> xy)
    {
        bool hasExtras = index.ExtraBuiltAerodromeTiles.Count > 0 || index.ExtraBuiltAirportTiles.Count > 0;
        if (index.ValidAirportTiles.Count == 0)
        {
            text.AppendLine(hasExtras
                ? "- Airfields/Airports (0): none in native AirFields list"
                : "- Airfields/Airports (0): none built | Aerodromes (0) | AirportSpawnSites (0)");
        }
        else
        {
            var (aerodromes, airports, unclassified) = ClassifyNativeAirfieldTiles(index);
            string groups = FormatClassifiedAirfieldGroups(index, aerodromes, airports, unclassified, xy);
            text.AppendLine($"- Airfields/Airports ({index.ValidAirportTiles.Count}): {groups} [native AirFields]");
        }

        if (index.ExtraBuiltAerodromeTiles.Count > 0)
        {
            text.AppendLine($"- Built Aerodromes outside native AirFields ({index.ExtraBuiltAerodromeTiles.Count}): " +
                $"{string.Join(", ", index.ExtraBuiltAerodromeTiles.Select(t => FormatEmpireSpawnSiteEntry(index, t, xy)))} (district present; verify per-city air spawn slot below)" +
                FormatExtraBuiltDistrictDetails(index, index.ExtraBuiltAerodromeTiles, xy));
        }
        if (index.ExtraBuiltAirportTiles.Count > 0)
        {
            text.AppendLine($"- Built City Airports outside native AirFields ({index.ExtraBuiltAirportTiles.Count}): " +
                $"{string.Join(", ", index.ExtraBuiltAirportTiles.Select(t => FormatEmpireSpawnSiteEntry(index, t, xy)))} (district present; verify per-city air spawn slot below)" +
                FormatExtraBuiltDistrictDetails(index, index.ExtraBuiltAirportTiles, xy));
        }
        int totalSlots = index.ValidAirportTiles.Count + index.ValidSiloTiles.Count +
                         index.ExtraBuiltAerodromeTiles.Count + index.ExtraBuiltAirportTiles.Count;
        bool showSlotLegend = totalSlots >= 2;
        if (hasExtras)
        {
            string legendSuffix = showSlotLegend
                ? " [active]=selected spawn slot, [inactive]=built secondary slot (both Air & Missile slots)."
                : string.Empty;
            text.AppendLine("  Note: `AirportSpawnSites` = native `AirFields` spawn-slot registrations only; built `Extension_Base_Airport` is separate." + legendSuffix);
        }
        else if (showSlotLegend)
        {
            text.AppendLine("  Legend: [active]=selected spawn slot, [inactive]=built secondary slot (both Air & Missile slots).");
        }
        text.AppendLine("  Airfield BuildableSites!=MissileSilo (separate per-city check; occupied MissileSilo!=Airfield).");
    }

    private static string FormatInlineAirfieldHeader(AirSpawnSiteIndex index, Func<int, string> xy)
    {
        bool hasExtras = index.ExtraBuiltAerodromeTiles.Count > 0 || index.ExtraBuiltAirportTiles.Count > 0;
        int totalSlots = index.ValidAirportTiles.Count + index.ValidSiloTiles.Count +
                         index.ExtraBuiltAerodromeTiles.Count + index.ExtraBuiltAirportTiles.Count;
        bool showSlotLegend = totalSlots >= 2;
        var sb = new StringBuilder(128);
        if (index.ValidAirportTiles.Count == 0)
        {
            sb.Append(hasExtras
                ? "Airfields/Airports (0): AirportSpawnSites (0) [native AirFields] | Aerodromes (0)"
                : "Airfields/Airports (0): AirportSpawnSites (0) (none built) [native AirFields] | Aerodromes (0) | Note: if pre-air era, airfields/airports unlock in later eras; 'Airport requirement unknown' means oil-access prerequisite telemetry is unavailable (see Air & facility research below)");
        }
        else
        {
            var (aerodromes, airports, unclassified) = ClassifyNativeAirfieldTiles(index);
            sb.Append($"Airfields/Airports ({index.ValidAirportTiles.Count}): ");
            sb.Append(FormatClassifiedAirfieldGroups(index, aerodromes, airports, unclassified, xy));
            sb.Append(" [native AirFields slots]");
        }

        if (index.ExtraBuiltAerodromeTiles.Count > 0)
            sb.Append($" | Built Aerodromes outside native AirFields ({index.ExtraBuiltAerodromeTiles.Count}): {string.Join(", ", index.ExtraBuiltAerodromeTiles.Select(t => FormatEmpireSpawnSiteEntry(index, t, xy)))}{FormatExtraBuiltDistrictDetails(index, index.ExtraBuiltAerodromeTiles, xy)}");
        if (index.ExtraBuiltAirportTiles.Count > 0)
            sb.Append($" | Built City Airports outside native AirFields ({index.ExtraBuiltAirportTiles.Count}): {string.Join(", ", index.ExtraBuiltAirportTiles.Select(t => FormatEmpireSpawnSiteEntry(index, t, xy)))}{FormatExtraBuiltDistrictDetails(index, index.ExtraBuiltAirportTiles, xy)}");
        if (hasExtras)
        {
            string legendSuffix = showSlotLegend
                ? " | [active]=selected spawn slot, [inactive]=built secondary slot (both Air & Missile slots)"
                : string.Empty;
            sb.Append(" | Note: AirportSpawnSites counts native AirFields spawn-slot registrations only, separate from built Extension_Base_Airport districts." + legendSuffix);
        }
        else if (showSlotLegend)
            sb.Append(" | [active]=selected spawn slot, [inactive]=built secondary slot (both Air & Missile slots)");
        if (index.ValidAirportTiles.Count > 0 || index.ValidSiloTiles.Count > 0 || hasExtras)
            sb.Append(" | Note: Airfield BuildableSites and MissileSilo '0 valid placement tiles' are separate per-city checks (occupied MissileSilo tiles are not empty Airfield build sites)");
        return sb.ToString();
    }
}
