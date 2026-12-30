using System.IO.Compression;
using System.Text.Json.Nodes;

namespace HumankindArena.ScenarioBank;

/// <summary>
/// C# port of tools/ScenarioBank/test_sweep.py.
/// Retargeted directly onto production SweepPort (ResolveGameExe, CheckHealthSnapshot,
/// ValidateRecording, PlanJobs) and CalibratePort.Verify for existing-dir verification.
/// </summary>
public static class SbTestSweepPort
{
    public sealed record GameInstance(int Pid, long StartTicks);
    public sealed record HealthSnapshot(bool CanQuitFromMenu, string RenderMode, bool WindowMinimized, int? MainThreadAgeMs);

    private sealed class SweepSpecHarness
    {
        public required Func<GameInstance?> Desktop { get; init; }
        public required Action<string, string[]> Script { get; init; }
        public required Action Idle { get; init; }
        public required Func<HealthSnapshot> LocalApi { get; init; }
        public required Func<JsonObject, JsonObject> One { get; init; }

        public void CheckHealth(GameInstance? game)
        {
            GameInstance? current = Desktop();
            if (game == null || current == null || game != current)
                throw new InvalidOperationException("Game process changed. No more operations.");
            Idle();
            HealthSnapshot h = LocalApi();
            var healthObj = new JsonObject
            {
                ["CanQuitFromMenu"] = h.CanQuitFromMenu,
                ["Render"] = new JsonObject { ["Mode"] = h.RenderMode, ["WindowMinimized"] = h.WindowMinimized },
                ["MainThreadAgeMs"] = h.MainThreadAgeMs.HasValue ? JsonValue.Create(h.MainThreadAgeMs.Value) : null
            };
            SweepPort.CheckHealthSnapshot(healthObj);
        }

        public int Run(IReadOnlyList<JsonObject> jobs, int batchSize, string targetDir)
        {
            if (batchSize <= 0) throw new ArgumentOutOfRangeException(nameof(batchSize), "Use a positive batch size");
            string stopPath = Path.Combine(targetDir, "STOP");
            if (jobs.Count == 0 || File.Exists(stopPath)) return 0;
            if (Desktop() != null)
                throw new InvalidOperationException("A game is already active. No changes.");
            Directory.CreateDirectory(Path.Combine(targetDir, "attempts"));
            int done = 0;
            for (int index = 0; index < jobs.Count; index += batchSize)
            {
                if (File.Exists(stopPath)) break;
                if (Desktop() != null)
                    throw new InvalidOperationException("A game was opened outside this check.");
                Script("Start-Background.ps1", new[] { "-RequireClosed", "-IdleMenu" });
                GameInstance? game = Desktop();
                CheckHealth(game);
                int end = Math.Min(jobs.Count, index + batchSize);
                for (int j = index; j < end; j++)
                {
                    if (File.Exists(stopPath)) break;
                    CheckHealth(game);
                    _ = One(jobs[j]);
                    done++;
                }
                // A failed return-to-menu is never retried or promoted to a force-close.
                CheckHealth(game);
                Script("Stop-Arena.ps1", new[] { "-ForUpdate" });
                if (Desktop() != null)
                    throw new InvalidOperationException("Game stop could not be confirmed");
            }
            return done;
        }
    }

    public static int RunSelfTest(string repoRoot)
    {
        _ = repoRoot;
        int passed = 0;

        TestNormalBatches();
        passed++;
        TestUnownedAndReusedPid();
        passed++;
        TestFailureNeverClosesAnUnconfirmedMenu();
        passed++;
        TestStopAtNextBoundary();
        passed++;
        TestHealthAndResolveGameExeAndRecordingValidation();
        passed++;
        TestPlanJobsResumeAndConflictGuards();
        passed++;

        Console.WriteLine($"SbTestSweepPort self-test: {passed}/6 passed");
        return 0;
    }

    private static List<JsonObject> DefaultJobs() =>
        Enumerable.Range(3, 5).Select(t => new JsonObject { ["TargetTurn"] = t }).ToList();

    private static SweepSpecHarness BuildHarness(
        Func<GameInstance?> getGame,
        Action<GameInstance?> setGame,
        List<string> events,
        ref int liveCounter,
        Func<JsonObject, JsonObject>? overrideOne = null,
        Func<HealthSnapshot>? overrideHealth = null)
    {
        int live = liveCounter;
        return new SweepSpecHarness
        {
            Desktop = getGame,
            Script = (name, args) =>
            {
                events.Add(name);
                if (name == "Start-Background.ps1")
                {
                    ScenarioJson.Check(args.Contains("-RequireClosed", StringComparer.Ordinal), "Start must pass -RequireClosed");
                    ScenarioJson.Check(getGame() == null, "Start must run only when desktop is closed");
                    live++;
                    setGame(new GameInstance(5000, live));
                }
                else
                {
                    ScenarioJson.Check(name == "Stop-Arena.ps1", "unexpected script name");
                    ScenarioJson.Check(args.SequenceEqual(new[] { "-ForUpdate" }, StringComparer.Ordinal), "Stop must pass -ForUpdate only");
                    setGame(null);
                }
            },
            Idle = () => { },
            LocalApi = overrideHealth ?? (() => new HealthSnapshot(true, "ZeroRender", true, 8)),
            One = overrideOne ?? (job =>
            {
                events.Add(job["TargetTurn"]!.ToString());
                return new JsonObject { ["EndFrame"] = 2 };
            })
        };
    }

    private static void TestNormalBatches()
    {
        string tmp = NewTempDir("norm");
        try
        {
            GameInstance? game = null;
            var events = new List<string>();
            int live = 1;
            var harness = BuildHarness(() => game, g => game = g, events, ref live);
            int completed = harness.Run(DefaultJobs(), 2, tmp);
            ScenarioJson.Check(completed == 5, "normal batch run must complete all 5 jobs");
            string[] expected =
            {
                "Start-Background.ps1", "3", "4", "Stop-Arena.ps1",
                "Start-Background.ps1", "5", "6", "Stop-Arena.ps1",
                "Start-Background.ps1", "7", "Stop-Arena.ps1"
            };
            ScenarioJson.Check(events.SequenceEqual(expected, StringComparer.Ordinal), "batch lifecycle sequence mismatch");
        }
        finally { Cleanup(tmp); }
    }

    private static void TestUnownedAndReusedPid()
    {
        string tmp = NewTempDir("pid");
        try
        {
            GameInstance? game = new(1000, 1);
            var events = new List<string>();
            int live = 1;
            var harness = BuildHarness(() => game, g => game = g, events, ref live);
            bool activeRejected = false;
            try { harness.Run(DefaultJobs(), 2, tmp); }
            catch (InvalidOperationException) { activeRejected = true; }
            ScenarioJson.Check(activeRejected && events.Count == 0, "unowned active game must abort before any script");

            game = null;
            var replaceHarness = BuildHarness(() => game, g => game = g, events, ref live, overrideOne: job =>
            {
                events.Add(job["TargetTurn"]!.ToString());
                game = new GameInstance(5000, 100);
                return new JsonObject { ["EndFrame"] = 2 };
            });
            bool reusedRejected = false;
            try { replaceHarness.Run(DefaultJobs(), 2, tmp); }
            catch (InvalidOperationException) { reusedRejected = true; }
            ScenarioJson.Check(reusedRejected, "reused/replaced PID must abort");
            ScenarioJson.Check(events.SequenceEqual(new[] { "Start-Background.ps1", "3" }, StringComparer.Ordinal),
                "reused PID must stop before issuing Stop-Arena.ps1");
        }
        finally { Cleanup(tmp); }
    }

    private static void TestFailureNeverClosesAnUnconfirmedMenu()
    {
        string tmp = NewTempDir("fail");
        try
        {
            GameInstance? game = null;
            var events = new List<string>();
            int live = 1;
            var harness = BuildHarness(() => game, g => game = g, events, ref live,
                overrideOne: _ => throw new InvalidDataException("interrupted"));
            bool failed = false;
            try { harness.Run(DefaultJobs(), 2, tmp); }
            catch (InvalidDataException) { failed = true; }
            ScenarioJson.Check(failed, "job failure must propagate");
            ScenarioJson.Check(events.SequenceEqual(new[] { "Start-Background.ps1" }, StringComparer.Ordinal),
                "failure must never close an unconfirmed menu");
        }
        finally { Cleanup(tmp); }
    }

    private static void TestStopAtNextBoundary()
    {
        string tmp = NewTempDir("stop");
        try
        {
            GameInstance? game = null;
            var events = new List<string>();
            int live = 1;
            var harness = BuildHarness(() => game, g => game = g, events, ref live, overrideOne: job =>
            {
                File.WriteAllText(Path.Combine(tmp, "STOP"), string.Empty, ScenarioJson.Utf8NoBom);
                events.Add(job["TargetTurn"]!.ToString());
                return new JsonObject { ["EndFrame"] = 2 };
            });
            int first = harness.Run(DefaultJobs(), 2, tmp);
            ScenarioJson.Check(first == 1, "STOP written during first turn must stop at next boundary");
            ScenarioJson.Check(events.SequenceEqual(new[] { "Start-Background.ps1", "3", "Stop-Arena.ps1" }, StringComparer.Ordinal),
                "STOP path must cleanly stop the game after the active turn");

            events.Clear();
            int second = harness.Run(DefaultJobs(), 2, tmp);
            ScenarioJson.Check(second == 0 && events.Count == 0, "pre-existing STOP file must run zero jobs and scripts");
        }
        finally { Cleanup(tmp); }
    }

    private static void TestHealthAndResolveGameExeAndRecordingValidation()
    {
        string tmp = NewTempDir("rec");
        try
        {
            // SweepPort.ResolveGameExe precedence matches sweep.py
            ScenarioJson.Check(SweepPort.ResolveGameExe(new Dictionary<string, string?> { ["HUMANKIND_INSTALL_DIR"] = "C:\\G1", ["HUMANKIND_GAME_DIR"] = "C:\\G2" }) == Path.Combine("C:\\G1", "Humankind.exe"), "HUMANKIND_INSTALL_DIR priority");
            ScenarioJson.Check(SweepPort.ResolveGameExe(new Dictionary<string, string?> { ["HUMANKIND_INSTALL_DIR"] = "  ", ["HUMANKIND_GAME_DIR"] = "C:\\G2" }) == Path.Combine("C:\\G2", "Humankind.exe"), "HUMANKIND_GAME_DIR fallback");
            ScenarioJson.Check(SweepPort.ResolveGameExe(new Dictionary<string, string?>()) == Path.Combine(".local\\HUMANKIND", "Humankind.exe"), "default install dir");

            // SweepPort.CheckHealthSnapshot rejects stale MainThreadAgeMs, non-ZeroRender, unminimized, or unquittable menu
            GameInstance? game = new(42, 7);
            var badHealths = new[]
            {
                new HealthSnapshot(false, "ZeroRender", true, 8),
                new HealthSnapshot(true, "Normal", true, 8),
                new HealthSnapshot(true, "ZeroRender", false, 8),
                new HealthSnapshot(true, "ZeroRender", true, 10000),
                new HealthSnapshot(true, "ZeroRender", true, null)
            };
            foreach (HealthSnapshot bh in badHealths)
            {
                var events = new List<string>();
                int live = 1;
                var h = BuildHarness(() => game, g => game = g, events, ref live, overrideHealth: () => bh);
                bool rejected = false;
                try { h.CheckHealth(game); }
                catch (InvalidOperationException) { rejected = true; }
                ScenarioJson.Check(rejected, "unhealthy game menu must be rejected");
            }

            // SweepPort.ValidateRecording positive & negative temp-dir fixture
            string sha = new('a', 64);
            var rec = new JsonObject
            {
                ["GameId"] = "g1", ["LoadId"] = "l1", ["Turn"] = 10,
                ["Fingerprint"] = new string('F', 64), ["FingerprintVersion"] = BankPort.FingerprintVersion,
                ["EndFrame"] = 50,
                ["Plan"] = new JsonObject { ["SeatCount"] = 2, ["SourceSha256"] = sha.ToUpperInvariant() }
            };
            string recDir = Path.Combine(tmp, "turn_0010");
            Directory.CreateDirectory(recDir);
            var opening = new JsonObject
            {
                ["GameId"] = "g1", ["LoadId"] = "l1", ["Turn"] = 10,
                ["Fingerprint"] = new string('F', 64), ["FingerprintVersion"] = BankPort.FingerprintVersion,
                ["SandboxFrame"] = 50, ["NumberOfMajorEmpires"] = 2, ["SourceSha256"] = sha
            };
            File.WriteAllText(Path.Combine(recDir, "opening.json"), opening.ToJsonString(), ScenarioJson.Utf8NoBom);
            WriteGzip(Path.Combine(recDir, "god_view_full_hexes.json.gz"), "{}");
            for (int i = 0; i < 2; i++)
            {
                Directory.CreateDirectory(Path.Combine(recDir, $"empire_{i}"));
                WriteGzip(Path.Combine(recDir, $"empire_{i}", "human_view.json.gz"), "{}");
            }
            SweepPort.ValidateRecording(recDir, rec);

            opening["SandboxFrame"] = 49;
            File.WriteAllText(Path.Combine(recDir, "opening.json"), opening.ToJsonString(), ScenarioJson.Utf8NoBom);
            bool staleFrame = false;
            try { SweepPort.ValidateRecording(recDir, rec); }
            catch (InvalidOperationException) { staleFrame = true; }
            ScenarioJson.Check(staleFrame, "SandboxFrame < EndFrame must be rejected");

            opening["SandboxFrame"] = 50;
            File.WriteAllText(Path.Combine(recDir, "opening.json"), opening.ToJsonString(), ScenarioJson.Utf8NoBom);
            File.Delete(Path.Combine(recDir, "empire_1", "human_view.json.gz"));
            bool missingSeat = false;
            try { SweepPort.ValidateRecording(recDir, rec); }
            catch (InvalidOperationException) { missingSeat = true; }
            ScenarioJson.Check(missingSeat, "missing empire_1 human_view.json.gz must be rejected");
        }
        finally { Cleanup(tmp); }
    }

    private static void TestPlanJobsResumeAndConflictGuards()
    {
        string tmp = NewTempDir("plan");
        try
        {
            string entry = Path.Combine(tmp, "entry");
            string samples = Path.Combine(tmp, "samples");
            string t3Dir = Path.Combine(entry, "turns", "turn_0003");
            Directory.CreateDirectory(t3Dir);
            string sha3 = new('1', 64), sha4 = new('2', 64);
            var mods = new JsonObject
            {
                ["Bridge"] = new string('b', 32), ["Contracts"] = new string('c', 32), ["Simulation"] = new string('d', 32)
            };
            var build = new JsonObject
            {
                ["Game"] = mods.DeepClone(), ["Contracts"] = new string('c', 32),
                ["Host"] = new string('e', 32), ["Client"] = new string('f', 32), ["ManualsSha256"] = new string('0', 64)
            };
            var seatHashes = new JsonArray();
            for (int i = 0; i < 2; i++)
            {
                var view = new JsonObject
                {
                    ["Meta"] = new JsonObject { ["EmpireIndex"] = i, ["WorldSeed"] = null, ["GameId"] = "g3", ["LoadId"] = "l3", ["Turn"] = 3, ["SandboxFrame"] = 50 },
                    ["UnavailableSections"] = new JsonArray()
                };
                byte[] viewBytes = ScenarioJson.Utf8NoBom.GetBytes(view.ToJsonString(ScenarioJson.CompactJson));
                seatHashes.Add(ScenarioJson.Sha256HexUpper(viewBytes));
                Directory.CreateDirectory(Path.Combine(t3Dir, $"empire_{i}"));
                WriteGzip(Path.Combine(t3Dir, $"empire_{i}", "human_view.json.gz"), ScenarioJson.Utf8NoBom.GetString(viewBytes));
            }
            var opDoc = new JsonObject
            {
                ["Schema"] = 2, ["FingerprintVersion"] = BankPort.FingerprintVersion, ["ConditionsMet"] = true,
                ["Failures"] = new JsonArray(), ["PreparationId"] = new string('a', 32), ["Fingerprint"] = new string('B', 64),
                ["GameId"] = "g3", ["LoadId"] = "l3", ["Turn"] = 3, ["EndFrame"] = 50,
                ["Modules"] = mods.DeepClone(), ["Build"] = build.DeepClone(),
                ["ArchiveSeatSha256"] = seatHashes,
                ["Seats"] = new JsonArray(new JsonObject { ["Seat"] = 0 }, new JsonObject { ["Seat"] = 1 }),
                ["Plan"] = new JsonObject
                {
                    ["SourceTitle"] = "auto-save 3", ["SourceFile"] = "auto-save 3.ctr", ["SourceSha256"] = sha3,
                    ["SourceTurn"] = 3, ["TargetTurn"] = 3, ["SeatCount"] = 2
                }
            };
            File.WriteAllText(Path.Combine(t3Dir, "operator.json"), opDoc.ToJsonString(ScenarioJson.CompactJson), ScenarioJson.Utf8NoBom);
            string s3Dir = Path.Combine(samples, "turn_0003");
            Directory.CreateDirectory(s3Dir);
            var s3Opening = new JsonObject
            {
                ["GameId"] = "g3", ["LoadId"] = "l3", ["Turn"] = 3, ["SandboxFrame"] = 50,
                ["Fingerprint"] = new string('B', 64), ["FingerprintVersion"] = BankPort.FingerprintVersion,
                ["NumberOfMajorEmpires"] = 2, ["SourceSha256"] = sha3
            };
            File.WriteAllText(Path.Combine(s3Dir, "opening.json"), s3Opening.ToJsonString(ScenarioJson.CompactJson), ScenarioJson.Utf8NoBom);
            WriteGzip(Path.Combine(s3Dir, "god_view_full_hexes.json.gz"), "{}");
            for (int i = 0; i < 2; i++)
            {
                Directory.CreateDirectory(Path.Combine(s3Dir, $"empire_{i}"));
                WriteGzip(Path.Combine(s3Dir, $"empire_{i}", "human_view.json.gz"), "{}");
            }
            var currentBuild = PairPort.BuildIdentity(opDoc);

            var found = new Dictionary<int, (string Path, string Title, string Sha256Lower)>
            {
                [3] = ("auto-save 3.ctr", "auto-save 3", sha3),
                [4] = ("auto-save 4.ctr", "auto-save 4", sha4)
            };
            var jobs = SweepPort.PlanJobs(found, entry, samples, 2, currentBuild);
            ScenarioJson.Check(jobs.Count == 1 && ScenarioJson.IsExactInt(jobs[0]["TargetTurn"], out long jt) && jt == 4,
                "existing verified turn_0003 must be skipped");

            bool nullBuildRejected = false;
            try { SweepPort.PlanJobs(found, entry, samples, 2, null); }
            catch (InvalidOperationException) { nullBuildRejected = true; }
            ScenarioJson.Check(nullBuildRejected, "null currentBuild must fail closed for existing turn_0003");

            var wrongBuild = (JsonObject)currentBuild.DeepClone();
            wrongBuild["Host"] = new string('9', 32);
            bool badBuildRejected = false;
            try { SweepPort.PlanJobs(found, entry, samples, 2, wrongBuild); }
            catch (InvalidDataException) { badBuildRejected = true; }
            ScenarioJson.Check(badBuildRejected, "mismatched currentBuild must reject existing turn_0003");

            Directory.CreateDirectory(Path.Combine(samples, "turn_0004"));
            bool orphanSample = false;
            try { SweepPort.PlanJobs(found, entry, samples, 2, currentBuild); }
            catch (InvalidOperationException) { orphanSample = true; }
            ScenarioJson.Check(orphanSample, "orphan sample without matching opening must be rejected");
            Directory.Delete(Path.Combine(samples, "turn_0004"), recursive: true);

            File.WriteAllText(Path.Combine(entry, "turns", "turn_0004"), "not-a-dir", ScenarioJson.Utf8NoBom);
            bool fileAtTurnRejected = false;
            try { SweepPort.PlanJobs(found, entry, samples, 2, currentBuild); }
            catch (IOException) { fileAtTurnRejected = true; }
            ScenarioJson.Check(fileAtTurnRejected, "regular file at turn_0004 must throw IOException");
        }
        finally { Cleanup(tmp); }
    }

    private static void WriteGzip(string path, string text)
    {
        byte[] bytes = ScenarioJson.Utf8NoBom.GetBytes(text);
        using var fs = File.Create(path);
        using var gz = new GZipStream(fs, CompressionMode.Compress);
        gz.Write(bytes, 0, bytes.Length);
    }

    private static string NewTempDir(string tag)
    {
        string dir = ScenarioJson.CreatePhysicalTempDir($"sb_test_sweep_{tag}_");
        Directory.CreateDirectory(dir);
        return dir;
    }

    private static void Cleanup(string dir)
    {
        if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
    }
}
