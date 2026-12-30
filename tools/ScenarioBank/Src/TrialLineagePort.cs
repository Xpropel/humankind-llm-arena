using System.Text.Json;
using System.Text.Json.Nodes;

namespace HumankindArena.ScenarioBank;

/// <summary>
/// Read-only trial lineage ledger (SR-32 F08): scans runs_archive/ and failed_attempts/
/// under a study directory and emits deterministic JSON accounting for every archived
/// and quarantined attempt without mutating any directory or manifest.
/// </summary>
public static class TrialLineagePort
{
    public sealed record LineageRunEntry(
        string RunId,
        string Location,
        string StopStage,
        string SeatModelPattern,
        string GameId,
        string LoadId,
        string PreparationId,
        string FirstTurn,
        int? LastTurn,
        string? ParentRunId);

    public sealed record LineageChain(
        string GameId,
        string LoadId,
        string PreparationId,
        IReadOnlyList<LineageRunEntry> Runs);

    public sealed record LineageSummary(
        string Schema,
        string StudyDir,
        int TotalArchived,
        int TotalQuarantined,
        SortedDictionary<string, int> ByStopStage,
        SortedDictionary<string, int> BySeatModelPattern,
        SortedDictionary<string, int> ByGameId,
        SortedDictionary<string, int> ByFirstTurn,
        IReadOnlyList<LineageChain> ParentChildChains,
        IReadOnlyList<LineageRunEntry> Runs);

    private static readonly HashSet<string> SkippedSubdirs = new(StringComparer.OrdinalIgnoreCase)
    {
        "failed_attempts", "operator_reports", "extra_autosaves", "bepinex_logs", "tmp"
    };

    public static int RunCli(string[] args)
    {
        if (args.Length != 1 || string.IsNullOrWhiteSpace(args[0]))
            throw new InvalidDataException("Usage: trial-lineage <studyDir>");
        LineageSummary summary = BuildLineage(Path.GetFullPath(args[0]));
        Console.WriteLine(JsonSerializer.Serialize(summary, ScenarioJson.IndentedJson));
        return 0;
    }

    public static LineageSummary BuildLineage(string studyDir)
    {
        string full = Path.GetFullPath(studyDir);
        if (!Directory.Exists(full))
            throw new InvalidDataException("NotDirectory: " + full);

        var seenDirs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var entries = new List<LineageRunEntry>();

        string archiveDir = Path.Combine(full, "runs_archive");
        ScanParent(archiveDir, "archived", skipMetaDirs: true, seenDirs, entries);
        ScanParent(Path.Combine(archiveDir, "failed_attempts"), "quarantined", skipMetaDirs: false, seenDirs, entries);
        ScanParent(Path.Combine(full, "failed_attempts"), "quarantined", skipMetaDirs: false, seenDirs, entries);

        entries.Sort((a, b) =>
        {
            int c = string.Compare(a.RunId, b.RunId, StringComparison.Ordinal);
            return c != 0 ? c : string.Compare(a.Location, b.Location, StringComparison.Ordinal);
        });

        var byStopStage = new SortedDictionary<string, int>(StringComparer.Ordinal);
        var byPattern = new SortedDictionary<string, int>(StringComparer.Ordinal);
        var byGameId = new SortedDictionary<string, int>(StringComparer.Ordinal);
        var byFirstTurn = new SortedDictionary<string, int>(StringComparer.Ordinal);
        int archived = 0, quarantined = 0;

        foreach (var e in entries)
        {
            if (e.Location == "archived") archived++;
            else quarantined++;
            Bump(byStopStage, e.StopStage);
            Bump(byPattern, e.SeatModelPattern);
            Bump(byGameId, e.GameId);
            Bump(byFirstTurn, e.FirstTurn);
        }

        var chains = entries
            .Where(e => e.GameId != "unknown" || !string.IsNullOrEmpty(e.ParentRunId))
            .GroupBy(e => (e.GameId, e.LoadId, e.PreparationId))
            .Where(g => g.Count() > 1 || g.Any(x => !string.IsNullOrEmpty(x.ParentRunId)))
            .OrderBy(g => g.Key.GameId, StringComparer.Ordinal)
            .ThenBy(g => g.Key.LoadId, StringComparer.Ordinal)
            .ThenBy(g => g.Key.PreparationId, StringComparer.Ordinal)
            .Select(g => new LineageChain(
                g.Key.GameId, g.Key.LoadId, g.Key.PreparationId,
                g.OrderBy(x => int.TryParse(x.FirstTurn, out int ft) ? ft : int.MaxValue)
                 .ThenBy(x => x.RunId, StringComparer.Ordinal).ToList()))
            .ToList();

        return new LineageSummary(
            "ScenarioBank-TrialLineage-v1", full, archived, quarantined,
            byStopStage, byPattern, byGameId, byFirstTurn, chains, entries);
    }

    private static void ScanParent(string parentDir, string location, bool skipMetaDirs, HashSet<string> seenDirs, List<LineageRunEntry> entries)
    {
        if (!Directory.Exists(parentDir)) return;
        foreach (string sub in Directory.EnumerateDirectories(parentDir).OrderBy(p => p, StringComparer.Ordinal))
        {
            string name = Path.GetFileName(sub);
            if (skipMetaDirs && SkippedSubdirs.Contains(name)) continue;
            string manPath = Path.Combine(sub, "match_manifest.json");
            if (!File.Exists(manPath)) continue;
            string canonical = Path.GetFullPath(sub);
            if (!seenDirs.Add(canonical)) continue;
            entries.Add(ReadEntry(canonical, name, location, manPath));
        }
    }

    private static LineageRunEntry ReadEntry(string runDir, string dirName, string location, string manPath)
    {
        try
        {
            JsonObject man = ScenarioJson.ReadStrictObject(manPath, rejectDuplicateKeys: true);
            string refPath = Path.Combine(runDir, "scenario_reference.json");
            JsonObject? refDoc = File.Exists(refPath) ? ScenarioJson.ReadStrictObject(refPath, rejectDuplicateKeys: true) : null;

            string runId = NonEmptyOr(ScenarioJson.GetStrOrNull(man, "RunId"), dirName);
            string stopStage = NonEmptyOr(ScenarioJson.GetStrOrNull(man, "Status"), "Unknown");
            string gameId = NonEmptyOr(ScenarioJson.GetStrOrNull(man, "GameId"), NonEmptyOr(refDoc != null ? ScenarioJson.GetStrOrNull(refDoc, "GameId") : null, "unknown"));
            string loadId = NonEmptyOr(ScenarioJson.GetStrOrNull(man, "LastLoadId"), NonEmptyOr(refDoc != null ? ScenarioJson.GetStrOrNull(refDoc, "LoadId") : null, "unknown"));
            string prepId = NonEmptyOr(
                refDoc != null ? ScenarioJson.GetStrOrNull(refDoc, "PreparationId") : null,
                NonEmptyOr(refDoc != null ? ScenarioJson.GetStrOrNull(refDoc, "Id") : null,
                    NonEmptyOr(ScenarioJson.GetStrOrNull(man, "PreparationId"), "none")));
            string firstTurn = ScenarioJson.IsExactInt(man["FirstRecordedTurn"], out long ft) && ft >= 0 ? ft.ToString(System.Globalization.CultureInfo.InvariantCulture) : "unknown";
            int? lastTurn = ScenarioJson.IsExactInt(man["LastRecordedTurn"], out long lt) && lt >= 0 ? (int)lt : null;
            string? parentId = ScenarioJson.GetStrOrNull(man, "ParentRunId") ?? ScenarioJson.GetStrOrNull(man, "ResumedFromRunId");
            string pattern = ExtractPattern(man, refDoc);
            return new LineageRunEntry(runId, location, stopStage, pattern, gameId, loadId, prepId, firstTurn, lastTurn, parentId);
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or JsonException or UnauthorizedAccessException)
        {
            return new LineageRunEntry(dirName, location, "CorruptManifest", "unknown", "unknown", "unknown", "none", "unknown", null, null);
        }
    }

    private static string ExtractPattern(JsonObject man, JsonObject? refDoc)
    {
        var seats = new SortedSet<int>();
        string defaultModel = string.Empty;
        var overrides = new Dictionary<int, string>();
        if (man["RedactedConfig"] is JsonObject cfg)
        {
            if (cfg["DefaultModelProfile"] is JsonObject dp)
                defaultModel = ScenarioJson.GetStrOrNull(dp, "Model") ?? string.Empty;
            if (cfg["EmpireModelOverrides"] is JsonObject ov)
            {
                foreach (var kv in ov)
                    if (int.TryParse(kv.Key, out int seat) && kv.Value is JsonObject op)
                        overrides[seat] = ScenarioJson.GetStrOrNull(op, "Model") ?? string.Empty;
            }
            if (cfg["PlayerSeats"] is JsonArray ps)
                foreach (JsonNode? n in ps)
                    if (ScenarioJson.IsExactInt(n, out long s) && s >= 0) seats.Add((int)s);
        }
        if (seats.Count == 0 && refDoc?["Players"] is JsonArray rp)
            foreach (JsonNode? n in rp)
                if (ScenarioJson.IsExactInt(n, out long s) && s >= 0) seats.Add((int)s);
        if (seats.Count == 0) return "unknown";
        var chars = new List<char>(seats.Count);
        foreach (int s in seats)
        {
            string m = overrides.TryGetValue(s, out string? om) && !string.IsNullOrWhiteSpace(om) ? om : defaultModel;
            string low = m.ToLowerInvariant();
            chars.Add(low.Contains("deepseek", StringComparison.Ordinal) ? 'D' :
                      low.Contains("qwen", StringComparison.Ordinal) ? 'Q' :
                      low.Contains("glm", StringComparison.Ordinal) ? 'G' :
                      string.IsNullOrWhiteSpace(m) ? '?' : char.ToUpperInvariant(m[0]));
        }
        return new string(chars.ToArray());
    }

    private static string NonEmptyOr(string? value, string fallback) => string.IsNullOrWhiteSpace(value) ? fallback : value;

    private static void Bump(SortedDictionary<string, int> map, string key) =>
        map[key] = map.TryGetValue(key, out int prev) ? prev + 1 : 1;

    public static int RunSelfTest(string repoRoot)
    {
        string tmp = ScenarioJson.CreatePhysicalTempDir("sb_lineage_");
        try
        {
            string arch = Path.Combine(tmp, "runs_archive");
            string fail = Path.Combine(arch, "failed_attempts");
            Directory.CreateDirectory(Path.Combine(arch, "r1"));
            Directory.CreateDirectory(Path.Combine(arch, "r2"));
            Directory.CreateDirectory(Path.Combine(arch, "operator_reports"));
            Directory.CreateDirectory(Path.Combine(fail, "q1"));
            string man1 = "{\"RunId\":\"r1\",\"Status\":\"PausedProviderOutage\",\"GameId\":\"g1\",\"LastLoadId\":\"l1\",\"FirstRecordedTurn\":72,\"LastRecordedTurn\":73,\"RedactedConfig\":{\"PlayerSeats\":[0,1,2,3],\"DefaultModelProfile\":{\"Model\":\"deepseek-v4.1-flash-1214\"},\"EmpireModelOverrides\":{\"1\":{\"Model\":\"qwen4-max\"},\"3\":{\"Model\":\"qwen4-max\"}}}}\n";
            string man2 = "{\"RunId\":\"r2\",\"Status\":\"Completed\",\"GameId\":\"g1\",\"LastLoadId\":\"l1\",\"FirstRecordedTurn\":72,\"LastRecordedTurn\":76,\"ParentRunId\":\"r1\",\"RedactedConfig\":{\"PlayerSeats\":[0,1,2,3],\"DefaultModelProfile\":{\"Model\":\"deepseek-v4.1-flash-1214\"},\"EmpireModelOverrides\":{\"1\":{\"Model\":\"qwen4-max\"},\"3\":{\"Model\":\"qwen4-max\"}}}}\n";
            string man3 = "{\"RunId\":\"q1\",\"Status\":\"Running\",\"GameId\":\"g2\",\"LastLoadId\":\"l2\",\"FirstRecordedTurn\":10,\"LastRecordedTurn\":10,\"RedactedConfig\":{\"PlayerSeats\":[0,1],\"DefaultModelProfile\":{\"Model\":\"glm-5.4\"}}}\n";
            File.WriteAllText(Path.Combine(arch, "r1", "match_manifest.json"), man1, ScenarioJson.Utf8NoBom);
            File.WriteAllText(Path.Combine(arch, "r2", "match_manifest.json"), man2, ScenarioJson.Utf8NoBom);
            File.WriteAllText(Path.Combine(fail, "q1", "match_manifest.json"), man3, ScenarioJson.Utf8NoBom);
            LineageSummary s = BuildLineage(tmp);
            ScenarioJson.Check(s.TotalArchived == 2 && s.TotalQuarantined == 1, "counts mismatch");
            ScenarioJson.Check(s.ByStopStage["Completed"] == 1 && s.ByStopStage["PausedProviderOutage"] == 1 && s.ByStopStage["Running"] == 1, "stopStage mismatch");
            ScenarioJson.Check(s.BySeatModelPattern["DQDQ"] == 2 && s.BySeatModelPattern["GG"] == 1, "pattern mismatch");
            ScenarioJson.Check(s.ByGameId["g1"] == 2 && s.ByGameId["g2"] == 1, "gameId mismatch");
            ScenarioJson.Check(s.ByFirstTurn["72"] == 2 && s.ByFirstTurn["10"] == 1, "firstTurn mismatch");
            ScenarioJson.Check(s.ParentChildChains.Count == 1 && s.ParentChildChains[0].Runs.Count == 2 && s.ParentChildChains[0].Runs[0].RunId == "r1", "chain mismatch");
            Console.WriteLine("TrialLineagePort self-test: 6/6 passed");
            return 0;
        }
        finally { if (Directory.Exists(tmp)) Directory.Delete(tmp, recursive: true); }
    }
}
