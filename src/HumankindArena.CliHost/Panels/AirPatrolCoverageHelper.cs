using System.Text;
using HumankindArena.Contracts;

namespace HumankindArena.CliHost;

/// <summary>
/// Single shared air-patrol coverage calculator used by both <c>military:air</c>
/// (<see cref="AirProduction"/>) and <c>military:patrols</c> (<see cref="LateWarTelemetryPanels"/>),
/// ensuring own-covered, foreign-only CAP, and uncovered own/contested territory counts always match 100%.
/// </summary>
internal static class AirPatrolCoverageHelper
{
    internal sealed class CoverageResult
    {
        public int PatrolledCount { get; init; }
        public int OwnCoveredCount { get; init; }
        public int TotalTrackedCount { get; init; }
        public int UncoveredOwnCount { get; init; }
        public int UncoveredContestedCount { get; init; }
        public int UncoveredTotalCount => UncoveredOwnCount + UncoveredContestedCount;
        public List<(int Priority, int TerrIdx, string Label)> UncoveredItems { get; init; } = new();
    }

    internal static CoverageResult Compute(
        EmpireCompleteHumanView? view,
        List<TerritoryAirPatrolDto>? prefilteredValidPatrols = null,
        HashSet<int>? precomputedOwnCoveredTerrs = null)
    {
        if (view?.Meta == null || view.Meta.EmpireIndex < 0)
            return new CoverageResult();

        int seat = view.Meta.EmpireIndex;
        var validPatrols = prefilteredValidPatrols;
        if (validPatrols == null)
        {
            var late = view.LateWarTelemetry;
            bool lateOk = late != null &&
                (!late.ViewerEmpireIndex.HasValue || late.ViewerEmpireIndex.Value == seat) &&
                (!ActionAvailabilityEvaluator.SupportsBridgeVersion(view, 0, 6, 19) ||
                 (late.Turn == view.Meta.Turn && late.SandboxFrame == view.Meta.SandboxFrame));
            validPatrols = lateOk && late!.TerritoryAirPatrols is { Count: > 0 }
                ? late.TerritoryAirPatrols.Where(p => p != null).ToList()
                : new List<TerritoryAirPatrolDto>();
        }

        var ownCoveredTerrs = precomputedOwnCoveredTerrs;
        if (ownCoveredTerrs == null)
        {
            ownCoveredTerrs = new HashSet<int>();
            var ownInactive = BuildOwnExplicitlyInactiveUnitGuids(view, seat);
            foreach (var p in validPatrols)
            {
                if (p.TerritoryIndex is int ti && ti >= 0 &&
                    p.OwnPatrollingUnitGuids != null &&
                    p.OwnPatrollingUnitGuids.Any(g => g != 0UL && !ownInactive.Contains(g)))
                    ownCoveredTerrs.Add(ti);
            }
        }

        int patrolledCount;
        if (validPatrols.Count > 0)
        {
            var patrolledSet = new HashSet<int>();
            int untagged = 0;
            foreach (var p in validPatrols)
            {
                if (p.TerritoryIndex is int ti && ti >= 0) patrolledSet.Add(ti);
                else untagged++;
            }
            patrolledCount = patrolledSet.Count + untagged;
        }
        else
        {
            var mapPatrolled = new HashSet<int>();
            foreach (var t in view.Map?.ExploredTerritories ?? Enumerable.Empty<TerritoryCompleteState>())
            {
                if (t != null && t.TerritoryIndex >= 0 && t.Patrolled == true)
                    mapPatrolled.Add(t.TerritoryIndex);
            }
            patrolledCount = mapPatrolled.Count;
        }

        var ownArmyTerrs = new HashSet<int>();
        foreach (var a in view.Military?.OwnArmies ?? Enumerable.Empty<ArmyCompleteState>())
            if (a != null && a.OwnerEmpireIndex == seat && a.TerritoryIndex >= 0) ownArmyTerrs.Add(a.TerritoryIndex);

        var visibleAtWarForeignTerrs = new HashSet<int>();
        foreach (var fa in view.Military?.VisibleForeignArmies ?? Enumerable.Empty<ArmyCompleteState>())
            if (fa != null && fa.IsAtWarWithViewer == true && fa.TerritoryIndex >= 0) visibleAtWarForeignTerrs.Add(fa.TerritoryIndex);

        var foreignCapByTerr = new Dictionary<int, int>();
        foreach (var p in validPatrols)
            if (p.TerritoryIndex is int tid && tid >= 0 && p.ForeignPatrollingUnitCount is > 0)
                foreignCapByTerr[tid] = p.ForeignPatrollingUnitCount.Value;

        var ownSettlementTerrNames = new Dictionary<int, string>();
        foreach (var s in view.Settlements ?? Enumerable.Empty<SettlementCompleteState>())
        {
            if (s == null) continue;
            string sName = !string.IsNullOrWhiteSpace(s.Name) ? CleanSettlementName(s.Name) : string.Empty;
            if (s.MainTerritoryIndex >= 0 && !ownSettlementTerrNames.ContainsKey(s.MainTerritoryIndex))
                ownSettlementTerrNames[s.MainTerritoryIndex] = sName;
            foreach (int att in s.AttachedTerritoryIndices ?? Enumerable.Empty<int>())
                if (att >= 0 && !ownSettlementTerrNames.ContainsKey(att))
                    ownSettlementTerrNames[att] = sName;
        }

        var territoryRows = new Dictionary<int, (bool IsOwn, string Name)>();
        foreach (var t in view.Map?.ExploredTerritories ?? Enumerable.Empty<TerritoryCompleteState>())
        {
            if (t == null || t.TerritoryIndex < 0) continue;
            bool isOwn = t.OwnerEmpireIndex == seat || ownSettlementTerrNames.ContainsKey(t.TerritoryIndex);
            bool isContestedVisible = ownArmyTerrs.Contains(t.TerritoryIndex) ||
                                      visibleAtWarForeignTerrs.Contains(t.TerritoryIndex) ||
                                      foreignCapByTerr.ContainsKey(t.TerritoryIndex);
            if (!isOwn && !isContestedVisible) continue;
            string name = string.Empty;
            if (isOwn)
            {
                if (!string.IsNullOrWhiteSpace(t.SettlementName)) name = CleanSettlementName(t.SettlementName);
                else if (ownSettlementTerrNames.TryGetValue(t.TerritoryIndex, out string? sn)) name = sn;
            }
            territoryRows[t.TerritoryIndex] = (isOwn, name);
        }
        foreach (var kv in ownSettlementTerrNames)
            if (kv.Key >= 0 && !territoryRows.ContainsKey(kv.Key))
                territoryRows[kv.Key] = (true, kv.Value);

        var uncovered = new List<(int Priority, int TerrIdx, string Label)>();
        int uncoveredOwn = 0, uncoveredContested = 0;
        foreach (var kv in territoryRows)
        {
            int tid = kv.Key;
            if (ownCoveredTerrs.Contains(tid)) continue;
            bool isOwn = kv.Value.IsOwn;
            bool hasForeignCap = foreignCapByTerr.TryGetValue(tid, out int fCap);
            bool hasHostileArmy = visibleAtWarForeignTerrs.Contains(tid);
            bool hasOwnArmy = ownArmyTerrs.Contains(tid);
            if (isOwn)
            {
                uncoveredOwn++;
                string ownTag = kv.Value.Name.Length > 0 ? $"Own: {kv.Value.Name}" : "Own";
                var tags = new List<string>(3) { ownTag };
                if (hasForeignCap) tags.Add($"ForeignCAP={fCap}");
                if (hasHostileArmy) tags.Add("HostileArmy");
                int priority = (hasForeignCap || hasHostileArmy) ? 0 : 1;
                uncovered.Add((priority, tid, $"Terr#{tid} ({string.Join(", ", tags)})"));
            }
            else
            {
                uncoveredContested++;
                var tags = new List<string>(3) { "Contested" };
                if (hasForeignCap) tags.Add($"ForeignCAP={fCap}");
                if (hasOwnArmy) tags.Add("OwnArmy");
                if (hasHostileArmy) tags.Add("HostileArmy");
                uncovered.Add((2, tid, $"Terr#{tid} ({string.Join(", ", tags)})"));
            }
        }

        uncovered.Sort((a, b) => a.Priority != b.Priority ? a.Priority.CompareTo(b.Priority) : a.TerrIdx.CompareTo(b.TerrIdx));
        return new CoverageResult
        {
            PatrolledCount = patrolledCount,
            OwnCoveredCount = ownCoveredTerrs.Count,
            TotalTrackedCount = territoryRows.Count,
            UncoveredOwnCount = uncoveredOwn,
            UncoveredContestedCount = uncoveredContested,
            UncoveredItems = uncovered
        };
    }

    internal const int LegacyMaxUncovered = 24;

    internal static void AppendUncoveredPatrolTerritories(
        StringBuilder sb,
        EmpireCompleteHumanView? view,
        List<TerritoryAirPatrolDto> validPatrols,
        HashSet<int> ownCoveredTerrs,
        PromptBudgetPolicy? policy = null)
    {
        var cov = Compute(view, validPatrols, ownCoveredTerrs);
        if (cov.TotalTrackedCount == 0) return;

        if (cov.UncoveredTotalCount == 0)
        {
            sb.AppendLine($"  - **Uncovered Own/Contested Territories (0 own CAP)**: none (all {cov.TotalTrackedCount} own/contested territories covered)");
            return;
        }

        int maxUncovered = policy?.IsHighCapacity == true ? int.MaxValue : LegacyMaxUncovered;
        int showCount = maxUncovered == int.MaxValue || cov.UncoveredItems.Count <= maxUncovered + 1 ? cov.UncoveredItems.Count : maxUncovered;
        string listed = string.Join(", ", cov.UncoveredItems.Take(showCount).Select(u => u.Label));
        string more = cov.UncoveredItems.Count > showCount ? $" (+{cov.UncoveredItems.Count - showCount} more)" : string.Empty;
        sb.AppendLine($"  - **Uncovered Own/Contested Territories (0 own CAP)**: {listed}{more}");
    }

    internal static void AppendAirPanelPatrolCoverageSummary(StringBuilder sb, EmpireCompleteHumanView view)
    {
        var cov = Compute(view);
        bool hasExploredTerrs = view.Map?.ExploredTerritories is { Count: > 0 };
        if (cov.PatrolledCount == 0 && (!hasExploredTerrs || cov.TotalTrackedCount == 0))
            return;
        string ownCovNote = cov.OwnCoveredCount != cov.PatrolledCount
            ? $" ({cov.OwnCoveredCount} own-covered)"
            : string.Empty;
        string splitNote = cov.UncoveredContestedCount > 0
            ? $" ({cov.UncoveredOwnCount} own, {cov.UncoveredContestedCount} contested)"
            : string.Empty;
        string uncoveredPart = cov.TotalTrackedCount == 0 && !hasExploredTerrs
            ? "uncovered own/contested unknown (no explored territories)"
            : $"{cov.UncoveredTotalCount} uncovered own/contested{splitNote}";
        sb.AppendLine(
            $"Air patrol coverage: {cov.PatrolledCount} patrolled territories{ownCovNote}; " +
            $"{uncoveredPart} — view_panel(tab=\"military\", targetId=\"patrols\")");
    }

    internal static HashSet<ulong> BuildOwnExplicitlyInactiveUnitGuids(EmpireCompleteHumanView view, int seat)
    {
        var inactive = new HashSet<ulong>();
        foreach (var sq in view.Military?.OwnSquadrons ?? Enumerable.Empty<SquadronCompleteState>())
        {
            if (sq == null || sq.OwnerEmpireIndex != seat || sq.Units == null) continue;
            foreach (var u in sq.Units)
            {
                if (u?.UnitGuid is ulong ug && ug != 0UL &&
                    u.IsPatrolling == false &&
                    !string.Equals(u.Operations?.FlightState, "Patrolling", StringComparison.OrdinalIgnoreCase))
                {
                    inactive.Add(ug);
                }
            }
        }
        return inactive;
    }

    private static string CleanSettlementName(string raw)
    {
        string sanitized = V065RenderFacts.SanitizeRenderedText(raw, out _).Trim();
        if (sanitized.Length == 0 || string.Equals(sanitized, "unknown", StringComparison.OrdinalIgnoreCase))
            return string.Empty;
        return sanitized.Replace('\r', ' ').Replace('\n', ' ').Replace('\t', ' ').Trim();
    }
}
