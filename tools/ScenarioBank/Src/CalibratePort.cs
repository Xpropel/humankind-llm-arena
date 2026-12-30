using System.Collections;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace HumankindArena.ScenarioBank;

/// <summary>
/// C# port of tools/ScenarioBank/calibrate.py (offline turn-range parsing, save inventory,
/// credential-stripped env helper, opening verification, held-state check, and aborted-start
/// retry guard). Live game launch stays strictly opt-in on Windows Release builds.
/// </summary>
public static class CalibratePort
{
    private const long NoneIndex = 0L - 1L;
    private static readonly Regex TurnPieceRegex = new(@"\A[0-9]+(?:-[0-9]+)?\z", RegexOptions.Compiled);
    private static readonly Regex Hex32Lower = new(@"\A[a-f0-9]{32}\z", RegexOptions.Compiled);
    private static readonly Regex Hex64 = new(@"\A[a-fA-F0-9]{64}\z", RegexOptions.Compiled);
    private static readonly HashSet<string> StrippedSecretKeys = new(StringComparer.Ordinal)
    {
        "DEEPSEEK_API_KEY", "OPENAI_API_KEY", "HUMANKIND_ARENA_API_KEY", "ARENA_XS_API_KEY"
    };

    public static SortedSet<int> ParseTurns(string text)
    {
        var requested = new SortedSet<int>();
        foreach (string piece in text.Split(','))
        {
            if (!TurnPieceRegex.IsMatch(piece))
                throw new InvalidDataException("Supply turns like 25,110,200-220.");
            string[] parts = piece.Split('-');
            if (!int.TryParse(parts[0], out int a))
                throw new InvalidDataException("Invalid turn range.");
            int b = parts.Length == 2
                ? (int.TryParse(parts[1], out int parsedB) ? parsedB : throw new InvalidDataException("Invalid turn range."))
                : a;
            if (a < 1 || b < a || b - a > 100000)
                throw new InvalidDataException("Invalid turn range.");
            for (long t = a; t <= b; t++) requested.Add((int)t);
        }
        return requested;
    }

    public static Dictionary<string, string> PrivateEnv(IDictionary? source = null)
    {
        IDictionary src = source ?? Environment.GetEnvironmentVariables();
        var env = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (DictionaryEntry entry in src)
        {
            if (entry.Key is string key && !StrippedSecretKeys.Contains(key.ToUpperInvariant()))
                env[key] = entry.Value?.ToString() ?? string.Empty;
        }
        return env;
    }

    public static SortedDictionary<int, (string Path, string Title, string Sha256Lower)> Inventory(
        string sourceDir, string prefix, ISet<int>? wanted = null)
    {
        var found = new SortedDictionary<int, (string, string, string)>();
        foreach (string path in Directory.EnumerateFiles(sourceDir, "*.ctr").OrderBy(p => p, StringComparer.Ordinal))
        {
            string name = Path.GetFileName(path);
            string stem = Path.GetFileNameWithoutExtension(path);
            if (!name.StartsWith(prefix, StringComparison.Ordinal) ||
                stem.Equals("quick-save", StringComparison.OrdinalIgnoreCase) ||
                IsSymlink(path))
                continue;
            var (turn, title, digest) = BankPort.ArchiveInfo(path);
            if (wanted != null && !wanted.Contains(turn)) continue;
            if (found.ContainsKey(turn))
                throw new InvalidDataException($"More than one source for T{turn}. Set --prefix or use an isolated folder.");
            found[turn] = (Path.GetFullPath(path), title, digest);
        }
        if (found.Count == 0 || (wanted != null && wanted.Any(t => !found.ContainsKey(t))))
            throw new InvalidDataException("Requested turn unavailable. Check --saves, --prefix and --turns.");
        return found;
    }

    public static JsonObject Verify(string path, JsonObject plan, JsonObject expectedBuild)
    {
        JsonObject obj = ScenarioJson.ReadStrictObject(Path.Combine(path, "operator.json"), rejectDuplicateKeys: true);
        JsonObject origin = ScenarioJson.GetObj(obj, "Plan") ?? throw new InvalidDataException("Missing Plan");
        JsonObject actualBuild = PairPort.BuildIdentity(obj);
        if (!ScenarioJson.SameJson(actualBuild, expectedBuild) || ScenarioJson.Prop(origin, "Players") != null)
            throw new InvalidDataException("Use a fresh current-build baseline folder, without handoff players.");

        string? prepId = ScenarioJson.GetStrOrNull(obj, "PreparationId");
        string? fp = ScenarioJson.GetStrOrNull(obj, "Fingerprint");
        string? origSha = ScenarioJson.GetStrOrNull(origin, "SourceSha256");
        string? planSha = ScenarioJson.GetStrOrNull(plan, "SourceSha256");
        bool badOrigin = new[] { "AtHandoff", "BeforeHandoff", "Stocks", "NewGame", "CheckpointTitle" }
            .Any(k => IsTruthy(ScenarioJson.Prop(origin, k)));
        bool hasFailures = IsTruthy(ScenarioJson.Prop(obj, "Failures"));
        bool keysMatch = new[] { "SeatCount", "SourceTitle", "SourceTurn", "TargetTurn" }
            .All(k => ScenarioJson.SameJson(ScenarioJson.Prop(origin, k), ScenarioJson.Prop(plan, k)));
        if (!ScenarioJson.IsExactInt(obj["Schema"], out long schema) || schema != 2 ||
            !ScenarioJson.IsExactInt(obj["FingerprintVersion"], out long fpv) || fpv != BankPort.FingerprintVersion ||
            !ScenarioJson.GetBoolOrFalse(obj, "ConditionsMet") ||
            hasFailures ||
            prepId == null || !Hex32Lower.IsMatch(prepId) ||
            fp == null || !Hex64.IsMatch(fp) ||
            origSha == null || planSha == null ||
            !string.Equals(origSha, planSha, StringComparison.OrdinalIgnoreCase) ||
            !keysMatch || badOrigin)
            throw new InvalidDataException($"Different source or incomplete report at {path}. Use a separate capture folder.");

        long expectedSeats = ScenarioJson.IsExactInt(plan["SeatCount"], out long sc) ? sc : 0L;
        long expectedTurn = ScenarioJson.IsExactInt(plan["SourceTurn"], out long st) ? st : 0L;
        JsonArray? hashes = ScenarioJson.GetArr(obj, "ArchiveSeatSha256");
        JsonArray? seatsArr = ScenarioJson.GetArr(obj, "Seats");
        if (hashes == null || seatsArr == null || hashes.Count != expectedSeats || seatsArr.Count != expectedSeats)
            throw new InvalidDataException("Archived player group differs from the operator report.");

        string[] gzFiles = Directory.EnumerateDirectories(path, "empire_*")
            .OrderBy(d => d, StringComparer.Ordinal)
            .Select(d => Path.Combine(d, "human_view.json.gz"))
            .Where(File.Exists).ToArray();
        if (gzFiles.Length != expectedSeats)
            throw new InvalidDataException("Archived player group differs from the operator report.");

        var seen = new HashSet<long>();
        foreach (string gzPath in gzFiles)
        {
            byte[] raw = ScenarioJson.DecompressGzipNoSymlink(gzPath);
            JsonObject view = ScenarioJson.ReadStrictObjectFromBytes(raw, rejectDuplicateKeys: true);
            JsonObject meta = ScenarioJson.GetObj(view, "Meta") ?? throw new InvalidDataException("Missing Meta");
            if (!ScenarioJson.IsExactInt(meta["EmpireIndex"], out long seat) ||
                !BankPort.SeedHidden(meta) ||
                !ScenarioJson.SameJson(meta["GameId"], obj["GameId"]) ||
                !ScenarioJson.SameJson(meta["LoadId"], obj["LoadId"]) ||
                !ScenarioJson.IsExactInt(meta["Turn"], out long mt) || mt != expectedTurn ||
                !ScenarioJson.SameJson(meta["SandboxFrame"], obj["EndFrame"]) ||
                (ScenarioJson.GetArr(view, "UnavailableSections") is JsonArray ua && ua.Count > 0) ||
                Path.GetFileName(Path.GetDirectoryName(gzPath)) != $"empire_{seat}" ||
                !seen.Add(seat))
                throw new InvalidDataException("Archived player group differs from the operator report.");
            BankPort.CheckPayload(raw, obj, seat);
        }
        return obj;
    }

    public static void CheckHeld(JsonObject game, JsonObject rec, int turn, bool result = false)
    {
        JsonObject session = ScenarioJson.GetObj(game, "Session") ?? new JsonObject();
        JsonObject spectator = ScenarioJson.GetObj(game, "Spectator") ?? new JsonObject();
        long expectedStop = result ? turn : NoneIndex;
        if (!ScenarioJson.SameJson(game["Modules"], rec["Modules"]) ||
            !ScenarioJson.GetBoolOrFalse(game, "IsInGame") ||
            !ScenarioJson.IsExactInt(game["Turn"], out long gt) || gt != turn ||
            !ScenarioJson.SameJson(game["GameId"], rec["GameId"]) ||
            !ScenarioJson.SameJson(game["LoadId"], rec["LoadId"]) ||
            !ScenarioJson.SameJson(session["PreparationId"], rec["PreparationId"]) ||
            ScenarioJson.GetStrOrNull(session, "PreparationState") != "Held" ||
            !ScenarioJson.IsBool(session["PreparationResultHeld"], out bool prh) || prh != result ||
            !ScenarioJson.IsExactInt(session["PreparationStopTurn"], out long stop) || stop != expectedStop ||
            !ScenarioJson.GetBoolOrFalse(spectator, "AllAiAutoPlay"))
            throw new InvalidOperationException("A different session or turn is active. No automatic discard.");
    }

    public static bool SameFailedStart(JsonObject report, JsonObject health, JsonObject plan, string release)
    {
        JsonObject s = ScenarioJson.GetObj(health, "Session") ?? new JsonObject();
        JsonObject barrier = ScenarioJson.GetObj(health, "TurnBarrier") ?? new JsonObject();
        JsonObject rPlan = ScenarioJson.GetObj(report, "Plan") ?? new JsonObject();
        string? key = ScenarioJson.GetStrOrNull(report, "PreparationId");
        JsonArray? failures = ScenarioJson.GetArr(report, "Failures");
        bool singleAbort = failures != null && failures.Count == 1 && ScenarioJson.IsStr(failures[0], out string f0) && f0 == "NativeStartAborted";
        bool noSeats = !IsTruthy(ScenarioJson.Prop(report, "Seats"));
        bool planMatch = new[] { "SourceTitle", "SourceSha256", "SourceTurn", "TargetTurn", "SeatCount" }
            .All(k => ScenarioJson.SameJson(ScenarioJson.Prop(plan, k), ScenarioJson.Prop(rPlan, k)));
        bool cleanPlan = !new[] { "Stocks", "BeforeHandoff", "AtHandoff", "NewGame", "Players", "CheckpointTitle" }
            .Any(k => IsTruthy(ScenarioJson.Prop(plan, k)));
        return ScenarioJson.IsExactInt(report["Schema"], out long sc) && sc == 2 &&
               ScenarioJson.IsBool(report["ConditionsMet"], out bool cm) && !cm &&
               ScenarioJson.IsExactInt(report["ModelCalls"], out long mc) && mc == 0 &&
               ScenarioJson.GetStrOrNull(report, "FailedStage") == "NativeOrBeforeHandoff" &&
               noSeats && singleAbort && key != null && Hex32Lower.IsMatch(key) &&
               planMatch && cleanPlan &&
               ScenarioJson.SameJson(plan["TargetTurn"], plan["SourceTurn"]) &&
               ScenarioJson.GetStrOrNull(health, "PluginVersion") == release &&
               ScenarioJson.IsBool(health["IsInGame"], out bool inGame) && !inGame &&
               ScenarioJson.GetBoolOrFalse(health, "CanQuitFromMenu") &&
               ScenarioJson.IsBool(barrier["BarrierEnabled"], out bool be) && !be &&
               ScenarioJson.GetStrOrNull(s, "AbortedPreparationId") == key &&
               !IsTruthy(ScenarioJson.Prop(s, "PreparationId")) &&
               ScenarioJson.GetStrOrNull(s, "PreparationState") == "Shutdown" &&
               ScenarioJson.GetStrOrNull(s, "LastSessionAction") == "LoadSaveFailed" &&
               ScenarioJson.GetStrOrNull(s, "RuntimeState") == "RuntimeState_OutGame" &&
               ScenarioJson.IsBool(s["LoadingScreenVisible"], out bool lsv) && !lsv &&
               ScenarioJson.IsBool(s["SandboxStarted"], out bool ss) && !ss;
    }

    private static bool IsSymlink(string path)
    {
        var fi = new FileInfo(path);
        return fi.Attributes.HasFlag(FileAttributes.ReparsePoint) || fi.LinkTarget != null;
    }

    private static bool IsTruthy(JsonNode? node)
    {
        if (node == null) return false;
        if (ScenarioJson.IsBool(node, out bool b)) return b;
        if (ScenarioJson.IsExactInt(node, out long l)) return l != 0;
        if (ScenarioJson.IsNumber(node, out double d)) return d != 0d;
        if (ScenarioJson.IsStr(node, out string s)) return s.Length > 0;
        if (node is JsonArray a) return a.Count > 0;
        if (node is JsonObject o) return o.Count > 0;
        return false;
    }

    public static int RunSelfTest(string repoRoot)
    {
        string rel = BankPort.ReadReleaseVersion(repoRoot);
        var set = ParseTurns("3,7-9,8");
        ScenarioJson.Check(set.SequenceEqual(new[] { 3, 7, 8, 9 }), "ParseTurns range");
        ScenarioJson.Check(ParseTurns("2147483647").SequenceEqual(new[] { int.MaxValue }), "ParseTurns int32.MaxValue terminates");
        bool badRange = false;
        try { ParseTurns("0-2"); } catch (InvalidDataException) { badRange = true; }
        ScenarioJson.Check(badRange, "ParseTurns rejects 0");

        var env = PrivateEnv(new Dictionary<string, string> { ["PATH"] = "/bin", ["foo"] = "1", ["FOO"] = "2", ["ARENA_XS_API_KEY"] = "redacted", ["deepseek_api_key"] = "redacted" });
        ScenarioJson.Check(env.ContainsKey("PATH") && env["foo"] == "1" && env["FOO"] == "2" && !env.ContainsKey("ARENA_XS_API_KEY") && !env.ContainsKey("deepseek_api_key"), "PrivateEnv strips keys preserving case");

        string prep = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";
        var plan = new JsonObject { ["SourceTitle"] = "auto-save 10", ["SourceSha256"] = new string('a', 64), ["SourceTurn"] = 10, ["TargetTurn"] = 10, ["SeatCount"] = 2 };
        var report = new JsonObject
        {
            ["Schema"] = 2, ["ConditionsMet"] = false, ["ModelCalls"] = 0, ["FailedStage"] = "NativeOrBeforeHandoff",
            ["Seats"] = new JsonArray(), ["Failures"] = new JsonArray("NativeStartAborted"), ["PreparationId"] = prep,
            ["Plan"] = plan.DeepClone()
        };
        var health = new JsonObject
        {
            ["PluginVersion"] = rel, ["IsInGame"] = false, ["CanQuitFromMenu"] = true,
            ["TurnBarrier"] = new JsonObject { ["BarrierEnabled"] = false },
            ["Session"] = new JsonObject { ["AbortedPreparationId"] = prep, ["PreparationId"] = "", ["PreparationState"] = "Shutdown", ["LastSessionAction"] = "LoadSaveFailed", ["RuntimeState"] = "RuntimeState_OutGame", ["LoadingScreenVisible"] = false, ["SandboxStarted"] = false }
        };
        ScenarioJson.Check(SameFailedStart(report, health, plan, rel), "SameFailedStart valid");
        report["Seats"] = true;
        ScenarioJson.Check(!SameFailedStart(report, health, plan, rel), "SameFailedStart rejects truthy non-array Seats");
        report["Seats"] = new JsonArray();
        health["Session"]!["PreparationId"] = new JsonArray("active-prep");
        ScenarioJson.Check(!SameFailedStart(report, health, plan, rel), "SameFailedStart rejects non-empty array PreparationId");
        health["Session"]!["PreparationId"] = "";
        health["IsInGame"] = true;
        ScenarioJson.Check(!SameFailedStart(report, health, plan, rel), "SameFailedStart rejects active game");

        var game = new JsonObject
        {
            ["Modules"] = new JsonObject { ["Bridge"] = "1" }, ["IsInGame"] = true, ["Turn"] = 10, ["GameId"] = "g", ["LoadId"] = "l",
            ["Session"] = new JsonObject { ["PreparationId"] = prep, ["PreparationState"] = "Held", ["PreparationResultHeld"] = false, ["PreparationStopTurn"] = NoneIndex },
            ["Spectator"] = new JsonObject { ["AllAiAutoPlay"] = true }
        };
        var rec = new JsonObject { ["Modules"] = new JsonObject { ["Bridge"] = "1" }, ["GameId"] = "g", ["LoadId"] = "l", ["PreparationId"] = prep };
        CheckHeld(game, rec, 10, false);

        string tmp = ScenarioJson.CreatePhysicalTempDir("sb_cal_");
        Directory.CreateDirectory(tmp);
        try
        {
            string save = Path.Combine(tmp, "auto-save 10.ctr");
            PairPort.WriteSyntheticSave(save, 10, "auto-save 10");
            var inv = Inventory(tmp, "auto-save ", new HashSet<int> { 10 });
            ScenarioJson.Check(inv.Count == 1 && inv[10].Title == "auto-save 10", "Inventory finds requested turn");
            Console.WriteLine("CalibratePort self-test: 6/6 passed");
            return 0;
        }
        finally { if (Directory.Exists(tmp)) Directory.Delete(tmp, recursive: true); }
    }
}
