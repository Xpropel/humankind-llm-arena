using System.Globalization;
using System.Text.Json;

namespace HumankindArena.WebDashboard;

public sealed partial class LiveTelemetryService
{
    private const double ParityFloatTolerance = 0.05;

    /// <summary>
    /// R29 (P1-4): Strictly read-only scientific parity inspector comparing archived God-View
    /// snapshots against every per-seat <c>human_view.json.gz</c> for frame alignment, fame/yield
    /// reconciliation, and Fog-of-War / seat-isolation invariants. Never exposes WorldSeed,
    /// prompts, telegram bodies, or secret tokens.
    /// </summary>
    public bool TryBuildParityReport(
        string? requestedRunId,
        int? turnFilter,
        int? seatFilter,
        int? limit,
        out object? payload,
        out string? error,
        out int statusCode)
    {
        payload = null;
        error = null;
        statusCode = 200;

        if (!IsSafeRunIdSegment(requestedRunId))
        {
            error = "Invalid run identifier.";
            statusCode = 400;
            return false;
        }
        if (turnFilter.HasValue && turnFilter.Value < 0)
        {
            error = "Turn filter must be non-negative.";
            statusCode = 400;
            return false;
        }
        if (seatFilter.HasValue && seatFilter.Value is < 0 or >= 10)
        {
            error = "Seat filter must be between 0 and 9.";
            statusCode = 400;
            return false;
        }

        string? safeRunId = ResolveStrictRunId(requestedRunId);
        if (safeRunId == null)
        {
            error = $"Run not found: {requestedRunId}";
            statusCode = 404;
            return false;
        }

        string runDir = Path.Combine(_runsRoot, safeRunId);
        if (!IsSafeDirectory(runDir))
        {
            error = "Run directory is unavailable.";
            statusCode = 404;
            return false;
        }

        int maxTurns = Math.Clamp(limit ?? 50, 1, 500);
        string turnsDir = Path.Combine(runDir, "turns");
        if (!IsSafeDirectory(turnsDir))
        {
            payload = new
            {
                runId = safeRunId,
                turnsInspected = 0,
                turnsWithGodView = 0,
                turnsWithoutGodView = 0,
                seatsInspected = 0,
                overallPassed = true,
                frameMismatchCount = 0,
                yieldMismatchCount = 0,
                fowViolationCount = 0,
                turns = Array.Empty<object>()
            };
            return true;
        }

        var turnDirs = new DirectoryInfo(turnsDir)
            .GetDirectories("turn_*")
            .Where(d => (d.Attributes & FileAttributes.ReparsePoint) == 0 && ParseTurnDirNumber(d.Name) >= 0)
            .OrderBy(d => ParseTurnDirNumber(d.Name))
            .ThenBy(d => d.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (turnFilter.HasValue)
            turnDirs = turnDirs.Where(d => ParseTurnDirNumber(d.Name) == turnFilter.Value).ToList();
        else if (turnDirs.Count > maxTurns)
            turnDirs = turnDirs.Skip(turnDirs.Count - maxTurns).ToList();

        int totalFrameMismatches = 0;
        int totalYieldMismatches = 0;
        int totalFowViolations = 0;
        int turnsWithGodView = 0;
        int turnsWithoutGodView = 0;
        int totalSeatsInspected = 0;
        var turnResults = new List<object>(turnDirs.Count);

        foreach (var td in turnDirs)
        {
            int dirTurn = ParseTurnDirNumber(td.Name);
            var turnReport = InspectTurnParity(td, dirTurn, seatFilter,
                out int tFrameErr, out int tYieldErr, out int tFowErr,
                out bool hasGodView, out int turnSeatsInspected);
            totalFrameMismatches += tFrameErr;
            totalYieldMismatches += tYieldErr;
            totalFowViolations += tFowErr;
            if (hasGodView) turnsWithGodView++; else turnsWithoutGodView++;
            totalSeatsInspected += turnSeatsInspected;
            turnResults.Add(turnReport);
        }

        payload = new
        {
            runId = safeRunId,
            turnsInspected = turnResults.Count,
            turnsWithGodView,
            turnsWithoutGodView,
            seatsInspected = totalSeatsInspected,
            overallPassed = totalFrameMismatches == 0 && totalYieldMismatches == 0 && totalFowViolations == 0,
            frameMismatchCount = totalFrameMismatches,
            yieldMismatchCount = totalYieldMismatches,
            fowViolationCount = totalFowViolations,
            turns = turnResults
        };
        return true;
    }

    private sealed record GodEmpireMetrics(
        double? Fame, double? MoneyStock, double? MoneyNet,
        double? InfluenceStock, double? InfluenceNet, double? ResearchNet,
        double? Stability, int? EraIndex, int? CityCount, int? ArmyCount);

    private static object InspectTurnParity(
        DirectoryInfo turnDir,
        int dirTurn,
        int? seatFilter,
        out int frameMismatches,
        out int yieldMismatches,
        out int fowViolations,
        out bool hasGodView,
        out int seatsInspected)
    {
        frameMismatches = 0;
        yieldMismatches = 0;
        fowViolations = 0;
        hasGodView = false;
        seatsInspected = 0;

        string summaryPath = Path.Combine(turnDir.FullName, "god_view_summary.json.gz");
        string fullHexPath = Path.Combine(turnDir.FullName, "god_view_full_hexes.json.gz");
        string? godPath = IsSafeRegularFile(summaryPath) ? summaryPath
            : (IsSafeRegularFile(fullHexPath) ? fullHexPath : null);
        string? godSource = godPath != null ? Path.GetFileName(godPath) : null;

        string godGameId = string.Empty;
        string godLoadId = string.Empty;
        int? godTurn = null;
        int? godSandboxFrame = null;
        int? godMajorCount = null;
        var godEmpires = new Dictionary<int, GodEmpireMetrics>();
        var turnIssues = new List<string>();

        if (godPath != null)
        {
            try
            {
                int cap = string.Equals(godSource, "god_view_summary.json.gz", StringComparison.OrdinalIgnoreCase)
                    ? MaxGzipSummaryBytes
                    : MaxGzipFullViewBytes;
                byte[] bytes = ReadGzipFileBytesBounded(godPath, cap);
                using var doc = JsonDocument.Parse(bytes);
                if (TryGetObj(doc.RootElement, "Overview", "overview", out var ov))
                {
                    hasGodView = true;
                    godGameId = ReadJsonString(ov, "GameId", "gameId");
                    godLoadId = ReadJsonString(ov, "LoadId", "loadId");
                    godTurn = ReadJsonInt(ov, "Turn", "turn");
                    godSandboxFrame = ReadJsonInt(ov, "SandboxFrame", "sandboxFrame");
                    godMajorCount = ReadJsonInt(ov, "NumberOfMajorEmpires", "numberOfMajorEmpires");
                    if (TryGetArr(ov, "MajorEmpires", "majorEmpires", out var majors))
                    {
                        foreach (var emp in majors.EnumerateArray())
                        {
                            if (emp.ValueKind != JsonValueKind.Object) continue;
                            int? idx = ReadJsonInt(emp, "EmpireIndex", "empireIndex");
                            if (!idx.HasValue || idx.Value is < 0 or >= 10) continue;
                            godEmpires[idx.Value] = new GodEmpireMetrics(
                                ReadJsonNumberPreferExact(emp, "FameExact", "Fame"),
                                ReadJsonNumberPreferExact(emp, "MoneyStockExact", "MoneyStock"),
                                ReadJsonNumberPreferExact(emp, "MoneyNetExact", "MoneyNet"),
                                ReadJsonNumberPreferExact(emp, "InfluenceStockExact", "InfluenceStock"),
                                ReadJsonNumberPreferExact(emp, "InfluenceNetExact", "InfluenceNet"),
                                ReadJsonNumberPreferExact(emp, "ResearchNetExact", "ResearchNet"),
                                ReadJsonNumber(emp, "Stability", "stability"),
                                ReadJsonInt(emp, "EraIndex", "eraIndex"),
                                ReadJsonInt(emp, "CityCount", "cityCount"),
                                ReadJsonInt(emp, "ArmyCount", "armyCount"));
                        }
                    }
                }
                else
                {
                    turnIssues.Add($"God view {godSource} missing Overview object.");
                    frameMismatches++;
                }
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or JsonException or UnauthorizedAccessException)
            {
                turnIssues.Add($"Failed to decode {godSource}: {ex.GetType().Name}.");
                frameMismatches++;
            }
        }

        var seatDirs = turnDir.GetDirectories("empire_*")
            .Where(d => (d.Attributes & FileAttributes.ReparsePoint) == 0)
            .Select(d => (Dir: d, Seat: ParseEmpireDirNumber(d.Name)))
            .Where(x => x.Seat is >= 0 and < 10 && (!seatFilter.HasValue || x.Seat == seatFilter.Value))
            .OrderBy(x => x.Seat)
            .ToList();

        var seatReports = new List<object>(seatDirs.Count);
        foreach (var (sDir, seatIdx) in seatDirs)
        {
            string hvPath = Path.Combine(sDir.FullName, "human_view.json.gz");
            if (!IsSafeRegularFile(hvPath)) continue;

            var sFrameIssues = new List<string>();
            var sYieldIssues = new List<object>();
            var sFowIssues = new List<string>();
            int? seatFrame = null;
            int? frameDelta = null;

            try
            {
                byte[] bytes = ReadGzipFileBytesBounded(hvPath, MaxGzipFullViewBytes);
                using var doc = JsonDocument.Parse(bytes);
                var root = doc.RootElement;

                // 1) Identity & Frame alignment
                if (!TryGetObj(root, "Meta", "meta", out var meta))
                {
                    sFrameIssues.Add("Missing Meta section.");
                }
                else
                {
                    int? metaSeat = ReadJsonInt(meta, "EmpireIndex", "empireIndex");
                    if (metaSeat != seatIdx)
                        sFrameIssues.Add($"Meta.EmpireIndex mismatch: expected E{seatIdx}, got E{metaSeat?.ToString(CultureInfo.InvariantCulture) ?? "null"}.");
                    string seatGame = ReadJsonString(meta, "GameId", "gameId");
                    if (!string.IsNullOrEmpty(godGameId) && !string.Equals(seatGame, godGameId, StringComparison.Ordinal))
                        sFrameIssues.Add("GameId mismatch vs GodView.");
                    string seatLoad = ReadJsonString(meta, "LoadId", "loadId");
                    if (!string.IsNullOrEmpty(godLoadId) && !string.Equals(seatLoad, godLoadId, StringComparison.Ordinal))
                        sFrameIssues.Add("LoadId mismatch vs GodView.");
                    int? seatTurn = ReadJsonInt(meta, "Turn", "turn");
                    int expectedTurn = godTurn ?? dirTurn;
                    if (seatTurn != expectedTurn)
                        sFrameIssues.Add($"Turn mismatch: expected T{expectedTurn}, got T{seatTurn?.ToString(CultureInfo.InvariantCulture) ?? "null"}.");
                    int? seatMajors = ReadJsonInt(meta, "NumberOfMajorEmpires", "numberOfMajorEmpires");
                    if (godMajorCount.HasValue && seatMajors != godMajorCount.Value)
                        sFrameIssues.Add($"NumberOfMajorEmpires mismatch: god={godMajorCount.Value}, seat={seatMajors?.ToString(CultureInfo.InvariantCulture) ?? "null"}.");
                    seatFrame = ReadJsonInt(meta, "SandboxFrame", "sandboxFrame");
                    if (godSandboxFrame.HasValue && seatFrame.HasValue)
                    {
                        frameDelta = seatFrame.Value - godSandboxFrame.Value;
                        if (frameDelta.Value != 0)
                            sFrameIssues.Add($"SandboxFrame drift: god={godSandboxFrame.Value}, seat={seatFrame.Value}, delta={frameDelta.Value}.");
                    }
                }

                // 2) Fame & Yield reconciliation
                if (godEmpires.TryGetValue(seatIdx, out var ge))
                {
                    TryGetObj(root, "Meta", "meta", out var mObj);
                    TryGetObj(root, "Economy", "economy", out var eco);
                    TryGetObj(root, "EraAndCulture", "eraAndCulture", out var era);
                    TryGetObj(root, "Military", "military", out var mil);

                    CompareFloatMetric("Fame", ge.Fame, ReadJsonNumberPreferExact(mObj, "OwnFameExact", "OwnFame"), sYieldIssues);
                    CompareFloatMetric("MoneyStock", ge.MoneyStock, ReadJsonNumberPreferExact(eco, "MoneyStockExact", "MoneyStock"), sYieldIssues);
                    CompareFloatMetric("MoneyNet", ge.MoneyNet, ReadJsonNumberPreferExact(eco, "MoneyNetExact", "MoneyNet"), sYieldIssues);
                    CompareFloatMetric("InfluenceStock", ge.InfluenceStock, ReadJsonNumberPreferExact(eco, "InfluenceStockExact", "InfluenceStock"), sYieldIssues);
                    CompareFloatMetric("InfluenceNet", ge.InfluenceNet, ReadJsonNumberPreferExact(eco, "InfluenceNetExact", "InfluenceNet"), sYieldIssues);
                    CompareFloatMetric("ResearchNet", ge.ResearchNet, ReadJsonNumberPreferExact(eco, "ResearchNetExact", "ResearchNet"), sYieldIssues);
                    CompareFloatMetric("Stability", ge.Stability, ReadJsonNumber(eco, "Stability", "stability"), sYieldIssues);
                    CompareIntMetric("EraIndex", ge.EraIndex, ReadJsonInt(era, "CurrentEraIndex", "currentEraIndex"), sYieldIssues);

                    int? seatCityCount = null;
                    if (TryGetArr(root, "Settlements", "settlements", out var settlements))
                    {
                        int c = 0;
                        foreach (var st in settlements.EnumerateArray())
                            if (st.ValueKind == JsonValueKind.Object &&
                                string.Equals(ReadJsonString(st, "Status", "status"), "City", StringComparison.OrdinalIgnoreCase))
                                c++;
                        seatCityCount = c;
                    }
                    else if (TryGetObj(eco, "CityCounts", "cityCounts", out var cc))
                        seatCityCount = ReadJsonInt(cc, "CityCount", "cityCount");
                    else
                        seatCityCount = ReadJsonInt(eco, "CityCountingTowardCap", "cityCountingTowardCap");
                    CompareIntMetric("CityCount", ge.CityCount, seatCityCount, sYieldIssues);

                    int? seatArmyCount = TryGetArr(mil, "OwnArmies", "ownArmies", out var ownArmiesArr)
                        ? ownArmiesArr.GetArrayLength()
                        : ReadJsonInt(mil, "OwnArmyCount", "ownArmyCount");
                    CompareIntMetric("ArmyCount", ge.ArmyCount, seatArmyCount, sYieldIssues);
                }

                // 3) FoW & Seat-Isolation checks
                InspectSeatIsolation(root, seatIdx, sFowIssues);
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or JsonException or UnauthorizedAccessException)
            {
                sFrameIssues.Add($"Failed to decode human_view.json.gz: {ex.GetType().Name}.");
            }

            frameMismatches += sFrameIssues.Count;
            yieldMismatches += sYieldIssues.Count;
            fowViolations += sFowIssues.Count;

            seatReports.Add(new
            {
                empireIndex = seatIdx,
                seatSandboxFrame = seatFrame,
                frameDelta,
                passed = sFrameIssues.Count == 0 && sYieldIssues.Count == 0 && sFowIssues.Count == 0,
                frameIssues = sFrameIssues,
                yieldMismatches = sYieldIssues,
                fowViolations = sFowIssues
            });
        }

        seatsInspected = seatReports.Count;

        return new
        {
            turn = godTurn ?? dirTurn,
            turnDir = turnDir.Name,
            godSource,
            godSandboxFrame,
            passed = frameMismatches == 0 && yieldMismatches == 0 && fowViolations == 0,
            frameMismatchCount = frameMismatches,
            yieldMismatchCount = yieldMismatches,
            fowViolationCount = fowViolations,
            turnIssues,
            seats = seatReports
        };
    }

    private static void InspectSeatIsolation(JsonElement root, int seatIdx, List<string> violations)
    {
        bool hexTilesIncluded = false;
        HashSet<int>? liveVisibleTiles = null;
        if (TryGetObj(root, "Map", "map", out var map))
        {
            hexTilesIncluded = ReadJsonBool(map, "HexTilesIncluded", "hexTilesIncluded") == true;
            if (TryGetArr(map, "ExploredHexTiles", "exploredHexTiles", out var hexes))
            {
                if (hexTilesIncluded) liveVisibleTiles = new HashSet<int>();
                int unexploredCount = 0;
                foreach (var h in hexes.EnumerateArray())
                {
                    if (h.ValueKind != JsonValueKind.Object) continue;
                    string vis = ReadJsonString(h, "VisibilityState", "visibilityState");
                    if (string.Equals(vis, "Unexplored", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(vis, "GodOmniscient", StringComparison.OrdinalIgnoreCase))
                    {
                        unexploredCount++;
                    }
                    else if (liveVisibleTiles != null && string.Equals(vis, "LiveVisible", StringComparison.OrdinalIgnoreCase))
                    {
                        int? tile = ReadJsonInt(h, "TileIndex", "tileIndex");
                        if (tile.HasValue) liveVisibleTiles.Add(tile.Value);
                    }
                }
                if (unexploredCount > 0)
                    violations.Add($"ExploredHexTiles contains {unexploredCount} Unexplored/GodOmniscient tile(s).");
            }
        }

        if (TryGetObj(root, "Military", "military", out var mil))
        {
            if (TryGetArr(mil, "OwnArmies", "ownArmies", out var ownArmies))
            {
                foreach (var a in ownArmies.EnumerateArray())
                {
                    if (a.ValueKind != JsonValueKind.Object) continue;
                    int? owner = ReadJsonInt(a, "OwnerEmpireIndex", "ownerEmpireIndex");
                    if (owner != seatIdx)
                        violations.Add($"OwnArmies contains foreign owner E{owner?.ToString(CultureInfo.InvariantCulture) ?? "null"} (expected E{seatIdx}).");
                }
            }
            if (TryGetArr(mil, "OwnSquadrons", "ownSquadrons", out var ownSquadrons))
            {
                foreach (var s in ownSquadrons.EnumerateArray())
                {
                    if (s.ValueKind != JsonValueKind.Object) continue;
                    int? owner = ReadJsonInt(s, "OwnerEmpireIndex", "ownerEmpireIndex");
                    if (owner != seatIdx)
                        violations.Add($"OwnSquadrons contains foreign owner E{owner?.ToString(CultureInfo.InvariantCulture) ?? "null"} (expected E{seatIdx}).");
                }
            }
            if (TryGetArr(mil, "VisibleForeignArmies", "visibleForeignArmies", out var foreignArmies))
            {
                foreach (var fa in foreignArmies.EnumerateArray())
                {
                    if (fa.ValueKind != JsonValueKind.Object) continue;
                    int? owner = ReadJsonInt(fa, "OwnerEmpireIndex", "ownerEmpireIndex");
                    if (owner == seatIdx)
                        violations.Add($"VisibleForeignArmies contains own seat E{seatIdx}.");
                    if (TryGetProp(fa, "OwnCondition", "ownCondition", out var ownCond) &&
                        ownCond.ValueKind != JsonValueKind.Null && ownCond.ValueKind != JsonValueKind.Undefined)
                        violations.Add("VisibleForeignArmies leaked non-null OwnCondition.");
                    if (hexTilesIncluded && liveVisibleTiles != null)
                    {
                        int? tile = ReadJsonInt(fa, "TileIndex", "tileIndex");
                        if (!tile.HasValue || !liveVisibleTiles.Contains(tile.Value))
                            violations.Add($"VisibleForeignArmies army at tile #{tile?.ToString(CultureInfo.InvariantCulture) ?? "null"} is not LiveVisible.");
                    }
                }
            }
            if (TryGetArr(mil, "VisibleForeignSquadrons", "visibleForeignSquadrons", out var foreignSquadrons))
            {
                foreach (var fs in foreignSquadrons.EnumerateArray())
                {
                    if (fs.ValueKind != JsonValueKind.Object) continue;
                    int? owner = ReadJsonInt(fs, "OwnerEmpireIndex", "ownerEmpireIndex");
                    if (owner == seatIdx)
                        violations.Add($"VisibleForeignSquadrons contains own seat E{seatIdx}.");
                    if (TryGetProp(fs, "OwnCondition", "ownCondition", out var ownCond) &&
                        ownCond.ValueKind != JsonValueKind.Null && ownCond.ValueKind != JsonValueKind.Undefined)
                        violations.Add("VisibleForeignSquadrons leaked non-null OwnCondition.");
                    if (hexTilesIncluded && liveVisibleTiles != null)
                    {
                        int? tile = ReadJsonInt(fs, "TileIndex", "tileIndex");
                        if (!tile.HasValue || !liveVisibleTiles.Contains(tile.Value))
                            violations.Add($"VisibleForeignSquadrons squadron at tile #{tile?.ToString(CultureInfo.InvariantCulture) ?? "null"} is not LiveVisible.");
                    }
                }
            }
        }

        if (TryGetArr(root, "Settlements", "settlements", out var settlements))
        {
            foreach (var st in settlements.EnumerateArray())
            {
                if (st.ValueKind != JsonValueKind.Object) continue;
                int? owner = ReadJsonInt(st, "OwnerEmpireIndex", "ownerEmpireIndex");
                if (owner.HasValue && owner.Value != seatIdx)
                    violations.Add($"SettlementOwnership: Settlements contains foreign owner E{owner.Value} (expected E{seatIdx}).");
            }
        }

        if (TryGetArr(root, "IncomingTelegrams", "incomingTelegrams", out var telegrams))
        {
            foreach (var tg in telegrams.EnumerateArray())
            {
                if (tg.ValueKind != JsonValueKind.Object) continue;
                bool isBroadcast = ReadJsonBool(tg, "IsPublicBroadcast", "isPublicBroadcast") == true;
                int? sender = ReadJsonInt(tg, "SenderEmpireIndex", "senderEmpireIndex");
                int? recipient = ReadJsonInt(tg, "RecipientEmpireIndex", "recipientEmpireIndex");
                if (!isBroadcast && sender != seatIdx && recipient != seatIdx)
                    violations.Add($"IncomingTelegrams leaked private telegram (sender=E{sender?.ToString(CultureInfo.InvariantCulture) ?? "?"}, recipient=E{recipient?.ToString(CultureInfo.InvariantCulture) ?? "?"}).");
            }
        }

        if (TryGetObj(root, "EventsAndNotifications", "eventsAndNotifications", out var evNotif) &&
            TryGetArr(evNotif, "RecentNotifications", "recentNotifications", out var notifs))
        {
            foreach (var n in notifs.EnumerateArray())
            {
                if (n.ValueKind != JsonValueKind.Object) continue;
                int? viewer = ReadJsonInt(n, "ViewerEmpireIndex", "viewerEmpireIndex");
                if (viewer.HasValue && viewer.Value != seatIdx)
                    violations.Add($"RecentNotifications leaked ViewerEmpireIndex=E{viewer.Value} (expected E{seatIdx}).");
            }
        }

        if (TryGetObj(root, "Diplomacy", "diplomacy", out var dip))
        {
            int? gViewer = ReadJsonInt(dip, "GrievanceViewerEmpireIndex", "grievanceViewerEmpireIndex");
            if (gViewer.HasValue && gViewer.Value >= 0 && gViewer.Value != seatIdx)
                violations.Add($"Diplomacy.GrievanceViewerEmpireIndex=E{gViewer.Value} (expected E{seatIdx}).");
        }
    }

    private static void CompareFloatMetric(string metric, double? godVal, double? seatVal, List<object> mismatches)
    {
        if (!godVal.HasValue || !seatVal.HasValue) return;
        double delta = Math.Abs(seatVal.Value - godVal.Value);
        if (delta > ParityFloatTolerance)
            mismatches.Add(new { metric, godValue = Math.Round(godVal.Value, 4), seatValue = Math.Round(seatVal.Value, 4), delta = Math.Round(seatVal.Value - godVal.Value, 4) });
    }

    private static void CompareIntMetric(string metric, int? godVal, int? seatVal, List<object> mismatches)
    {
        if (!godVal.HasValue || !seatVal.HasValue) return;
        if (godVal.Value != seatVal.Value)
            mismatches.Add(new { metric, godValue = godVal.Value, seatValue = seatVal.Value, delta = seatVal.Value - godVal.Value });
    }

    private static int ParseEmpireDirNumber(string name) =>
        name.StartsWith("empire_", StringComparison.OrdinalIgnoreCase) &&
        int.TryParse(name.AsSpan("empire_".Length), NumberStyles.None, CultureInfo.InvariantCulture, out int n)
            ? n : -1;

    private static bool TryGetProp(JsonElement elem, string pascal, string camel, out JsonElement value)
    {
        if (elem.ValueKind == JsonValueKind.Object)
        {
            if (elem.TryGetProperty(pascal, out value)) return true;
            if (elem.TryGetProperty(camel, out value)) return true;
        }
        value = default;
        return false;
    }

    private static bool TryGetObj(JsonElement elem, string pascal, string camel, out JsonElement obj)
    {
        if (TryGetProp(elem, pascal, camel, out obj) && obj.ValueKind == JsonValueKind.Object)
            return true;
        obj = default;
        return false;
    }

    private static bool TryGetArr(JsonElement elem, string pascal, string camel, out JsonElement arr)
    {
        if (TryGetProp(elem, pascal, camel, out arr) && arr.ValueKind == JsonValueKind.Array)
            return true;
        arr = default;
        return false;
    }

    private static string ReadJsonString(JsonElement elem, string pascal, string camel) =>
        TryGetProp(elem, pascal, camel, out var v) && v.ValueKind == JsonValueKind.String
            ? (v.GetString() ?? string.Empty).Trim()
            : string.Empty;

    private static int? ReadJsonInt(JsonElement elem, string pascal, string camel)
    {
        if (!TryGetProp(elem, pascal, camel, out var v) || v.ValueKind != JsonValueKind.Number)
            return null;
        if (v.TryGetInt32(out int i)) return i;
        if (v.TryGetDouble(out double d) && double.IsFinite(d)) return (int)Math.Round(d);
        return null;
    }

    private static bool? ReadJsonBool(JsonElement elem, string pascal, string camel)
    {
        if (!TryGetProp(elem, pascal, camel, out var v)) return null;
        if (v.ValueKind == JsonValueKind.True) return true;
        if (v.ValueKind == JsonValueKind.False) return false;
        return null;
    }

    private static double? ReadJsonNumber(JsonElement elem, string pascal, string camel)
    {
        if (!TryGetProp(elem, pascal, camel, out var v) || v.ValueKind != JsonValueKind.Number)
            return null;
        return v.TryGetDouble(out double d) && double.IsFinite(d) ? d : null;
    }

    private static double? ReadJsonNumberPreferExact(JsonElement elem, string exactPascal, string basePascal)
    {
        string exactCamel = char.ToLowerInvariant(exactPascal[0]) + exactPascal[1..];
        string baseCamel = char.ToLowerInvariant(basePascal[0]) + basePascal[1..];
        return ReadJsonNumber(elem, exactPascal, exactCamel) ?? ReadJsonNumber(elem, basePascal, baseCamel);
    }
}
