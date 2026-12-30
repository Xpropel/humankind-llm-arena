using System.Text.Json.Nodes;

namespace HumankindArena.ScenarioBank;

/// <summary>
/// C# port of tools/ScenarioBank/sweep.py (offline game-exe resolution, minimized ZeroRender
/// menu health gate, recording receipt validation, and batch job planning).
/// </summary>
public static class SweepPort
{
    private const long NoneIndex = 0L - 1L;
    private const string DefaultGameDir = @".local\HUMANKIND";

    public static string ResolveGameExe(IDictionary<string, string?>? env = null)
    {
        string? install = GetVar(env, "HUMANKIND_INSTALL_DIR");
        string? game = GetVar(env, "HUMANKIND_GAME_DIR");
        string dir = !string.IsNullOrWhiteSpace(install)
            ? install.Trim()
            : (!string.IsNullOrWhiteSpace(game) ? game.Trim() : DefaultGameDir);
        return Path.Combine(dir, "Humankind.exe");
    }

    public static void CheckHealthSnapshot(JsonObject health)
    {
        JsonObject render = ScenarioJson.GetObj(health, "Render") ?? new JsonObject();
        bool ok = ScenarioJson.GetBoolOrFalse(health, "CanQuitFromMenu") &&
                  ScenarioJson.GetStrOrNull(render, "Mode") == "ZeroRender" &&
                  ScenarioJson.GetBoolOrFalse(render, "WindowMinimized") &&
                  ScenarioJson.IsExactInt(health["MainThreadAgeMs"], out long age) && age >= 0 && age < 10000;
        if (!ok) throw new InvalidOperationException("Minimized, responsive menu required");
    }

    public static void ValidateRecording(string folder, JsonObject rec)
    {
        string note = Path.Combine(folder, "opening.json");
        if (!File.Exists(note))
            throw new InvalidOperationException("Missing sample receipt. Reopen this turn in a separate pair of folders.");
        JsonObject data = ScenarioJson.ReadStrictObject(note, rejectDuplicateKeys: true);
        JsonObject plan = ScenarioJson.GetObj(rec, "Plan") ?? new JsonObject();
        bool keysOk = new[] { "GameId", "LoadId", "Turn", "Fingerprint", "FingerprintVersion" }
            .All(k => ScenarioJson.SameJson(ScenarioJson.Prop(data, k), ScenarioJson.Prop(rec, k)));
        long endFrame = ScenarioJson.IsExactInt(rec["EndFrame"], out long ef) ? ef : 0L;
        long sampleFrame = ScenarioJson.IsExactInt(data["SandboxFrame"], out long sf) ? sf : NoneIndex;
        long seats = ScenarioJson.IsExactInt(data["NumberOfMajorEmpires"], out long n) ? n : 0L;
        long planSeats = ScenarioJson.IsExactInt(plan["SeatCount"], out long ps) ? ps : NoneIndex;
        string? dataSha = ScenarioJson.GetStrOrNull(data, "SourceSha256");
        string? planSha = ScenarioJson.GetStrOrNull(plan, "SourceSha256");
        bool seatsPresent = seats >= 0 && Enumerable.Range(0, (int)seats)
            .All(i => File.Exists(Path.Combine(folder, $"empire_{i}", "human_view.json.gz")));
        if (!keysOk || sampleFrame < endFrame || seats != planSeats ||
            dataSha == null || planSha == null || !string.Equals(dataSha, planSha, StringComparison.OrdinalIgnoreCase) ||
            !File.Exists(Path.Combine(folder, "god_view_full_hexes.json.gz")) || !seatsPresent)
            throw new InvalidOperationException("Incomplete or unrelated observation. Preserve this attempt and choose a new destination.");
    }

    public static List<JsonObject> PlanJobs(
        IDictionary<int, (string Path, string Title, string Sha256Lower)> found,
        string target, string? samples, int seatCount, JsonObject? currentBuild = null)
    {
        var jobs = new List<JsonObject>();
        foreach (var kv in found.OrderBy(p => p.Key))
        {
            int t = kv.Key;
            var (source, title, sha) = kv.Value;
            var plan = new JsonObject
            {
                ["SourceTitle"] = title, ["SourceFile"] = source, ["SourceSha256"] = sha,
                ["SourceTurn"] = t, ["TargetTurn"] = t, ["SeatCount"] = seatCount, ["TimeoutSeconds"] = 480
            };
            string key = $"turn_{t:D4}";
            string dst = Path.Combine(target, "turns", key);
            if (File.Exists(dst))
                throw new IOException($"Expected directory at existing turn path: {dst}");
            if (Directory.Exists(dst))
            {
                ScenarioJson.NoSymlink(dst);
                if (currentBuild == null)
                    throw new InvalidOperationException("currentBuild is required to verify existing opening at " + dst);
                JsonObject record = CalibratePort.Verify(dst, plan, currentBuild);
                if (!string.IsNullOrEmpty(samples))
                    ValidateRecording(Path.Combine(samples, key), record);
            }
            else
            {
                if (!string.IsNullOrEmpty(samples) && Directory.Exists(Path.Combine(samples, key)))
                    throw new InvalidOperationException("Already recorded without a matching opening");
                jobs.Add(plan);
            }
        }
        return jobs;
    }

    private static string? GetVar(IDictionary<string, string?>? env, string key)
    {
        if (env != null) return env.TryGetValue(key, out string? v) ? v : null;
        return Environment.GetEnvironmentVariable(key);
    }

    public static int RunSelfTest(string repoRoot)
    {
        string exe1 = ResolveGameExe(new Dictionary<string, string?> { ["HUMANKIND_INSTALL_DIR"] = "/opt/hk" });
        string exe2 = ResolveGameExe(new Dictionary<string, string?> { ["HUMANKIND_GAME_DIR"] = "/srv/hk" });
        string exe3 = ResolveGameExe(new Dictionary<string, string?>());
        ScenarioJson.Check(exe1.EndsWith("Humankind.exe", StringComparison.Ordinal) && exe1.Contains("/opt/hk", StringComparison.Ordinal), "install dir override");
        ScenarioJson.Check(exe2.Contains("/srv/hk", StringComparison.Ordinal), "game dir override");
        ScenarioJson.Check(exe3.Contains(DefaultGameDir, StringComparison.Ordinal), "default game dir fallback");

        var okHealth = new JsonObject { ["CanQuitFromMenu"] = true, ["MainThreadAgeMs"] = 250, ["Render"] = new JsonObject { ["Mode"] = "ZeroRender", ["WindowMinimized"] = true } };
        CheckHealthSnapshot(okHealth);
        okHealth["MainThreadAgeMs"] = 12000;
        bool staleRejected = false;
        try { CheckHealthSnapshot(okHealth); } catch (InvalidOperationException) { staleRejected = true; }
        ScenarioJson.Check(staleRejected, "stale main thread rejected");

        string tmp = ScenarioJson.CreatePhysicalTempDir("sb_sweep_");
        Directory.CreateDirectory(tmp);
        try
        {
            string sha = new string('a', 64);
            var rec = new JsonObject
            {
                ["GameId"] = "g1", ["LoadId"] = "l1", ["Turn"] = 15, ["EndFrame"] = 10,
                ["Fingerprint"] = new string('B', 64), ["FingerprintVersion"] = BankPort.FingerprintVersion,
                ["Plan"] = new JsonObject { ["SeatCount"] = 2, ["SourceSha256"] = sha }
            };
            string sampleDir = Path.Combine(tmp, "turn_0015");
            Directory.CreateDirectory(Path.Combine(sampleDir, "empire_0"));
            Directory.CreateDirectory(Path.Combine(sampleDir, "empire_1"));
            File.WriteAllText(Path.Combine(sampleDir, "god_view_full_hexes.json.gz"), "x");
            File.WriteAllText(Path.Combine(sampleDir, "empire_0", "human_view.json.gz"), "x");
            File.WriteAllText(Path.Combine(sampleDir, "empire_1", "human_view.json.gz"), "x");
            var note = new JsonObject
            {
                ["GameId"] = "g1", ["LoadId"] = "l1", ["Turn"] = 15, ["SandboxFrame"] = 12,
                ["Fingerprint"] = new string('B', 64), ["FingerprintVersion"] = BankPort.FingerprintVersion,
                ["NumberOfMajorEmpires"] = 2, ["SourceSha256"] = sha
            };
            ScenarioJson.WriteJsonNew(Path.Combine(sampleDir, "opening.json"), note);
            ValidateRecording(sampleDir, rec);

            bool orphanRejected = false;
            var found = new Dictionary<int, (string, string, string)> { [15] = ("auto-save 15.ctr", "auto-save 15", sha) };
            try { PlanJobs(found, Path.Combine(tmp, "entry"), tmp, 2); } catch (InvalidOperationException) { orphanRejected = true; }
            ScenarioJson.Check(orphanRejected, "orphan recording rejected");
            var jobs = PlanJobs(found, Path.Combine(tmp, "entry"), Path.Combine(tmp, "empty_samples"), 2);
            ScenarioJson.Check(jobs.Count == 1, "new job queued");
            Console.WriteLine("SweepPort self-test: 6/6 passed");
            return 0;
        }
        finally { if (Directory.Exists(tmp)) Directory.Delete(tmp, recursive: true); }
    }
}
