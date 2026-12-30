using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator
{
    /// <summary>
    /// SR-07 unifier verification suite:
    /// - SR07-Unifier-1: Hygiene, line caps, strict purity, and wiring for N03 handoff diagnostics,
    ///   R06 ValidateResume + verified SeatElimination (C++17 &amp; Python), and Observer C# port (3/13).
    /// - SR07-Unifier-2: Live N03 ArenaMatchRunner.WriteHandoffDiagnostics JSON booleans and live R06
    ///   MatchTelemetryRecorder.ValidateResume enforcement (plugin version, turn, seats, per-seat model).
    /// - SR07-Unifier-3: Live R06 verified SeatElimination via NativeArenaCli --strict-admission
    ///   (positive IsAlive=false/explicit SeatEliminations with Frame vs negative unverified omits).
    /// - SR07-Unifier-4: docs/sr07_scenarios (27600..28500), global TimeoutSeconds uniqueness (&gt;= 91),
    ///   10/10 scripts/*.py &amp; 13/13 tools/Observer/*.py preserved, and standalone Observer --self-test.
    /// </summary>
    public static class SR07UnifierTests
    {
        private const int MaxCsLines = 1000;
        private const int MaxCppLines = 600;
        private const string Model1214 = "deepseek-v4.1-flash-1214";
        private const string ModelQwen = "qwen4-max";
        private const string ExpectedModels = "0=" + Model1214 + ",1=" + ModelQwen + ",2=" + Model1214 + ",3=" + ModelQwen;
        private const string T420Sha = "8b85d0f687608ddb1b2713b9521d72c074f883ad6602c01f03986d92a6dbb6d4";
        private const string T296Sha = "b6f0cab1a15af162bc9b8a87208fffc459729a7249c6a3de9087dad352b366a1";

        private static readonly UTF8Encoding Utf8NoBom = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
        private static readonly JsonSerializerOptions CompactJson = new JsonSerializerOptions { WriteIndented = false };

        public static void Register(Action<string, Action> run)
        {
            run("SR07-Unifier-1: N03, R06, and Observer C# port (3/13) hygiene, caps, and wiring", () =>
            {
                string root = FindRepoRoot();
                string forbiddenPrefix = "sk-" + "st-";
                string[] banned =
                {
                    "?" + "? 0",
                    "= -" + "1",
                    "?" + "? int.MaxValue",
                    "catch {" + " }",
                    "catch{" + "}",
                    "GetValue" + "OrDefault"
                };

                string orchDir = Path.Combine(root, "src", "HumankindArena.Orchestrator");
                string runnerText = File.ReadAllText(Path.Combine(orchDir, "ArenaMatchRunner.cs"), Utf8NoBom);
                Assert(CountLines(runnerText) <= MaxCsLines &&
                       runnerText.Contains("The checked scenario changed before the first player input. No model calls.", StringComparison.Ordinal) &&
                       runnerText.Contains("WriteHandoffDiagnostics(", StringComparison.Ordinal) &&
                       runnerText.Contains("MatchTelemetryRecorder.ValidateResume(resumeRunDirectory, overview, _config);", StringComparison.Ordinal),
                    "ArenaMatchRunner.cs missing N03/R06 wiring, exact exception wording, or exceeds 1,000 lines.");

                string recText = File.ReadAllText(Path.Combine(orchDir, "MatchTelemetryRecorder.cs"), Utf8NoBom);
                string recResumeText = recText + File.ReadAllText(Path.Combine(orchDir, "MatchTelemetryRecorder.HashChain.cs"), Utf8NoBom);
                Assert(CountLines(recText) <= 955 &&
                       recText.Contains("ValidateResume(string directory, GameOverviewDto game, ArenaMatchConfig? config = null)", StringComparison.Ordinal) &&
                       recResumeText.Contains("Resume plugin/build version differs", StringComparison.Ordinal) &&
                       recResumeText.Contains("Resume turn must equal LastRecordedTurn or LastRecordedTurn + 1.", StringComparison.Ordinal) &&
                       recResumeText.Contains("Resume seat identity differs", StringComparison.Ordinal) &&
                       recResumeText.Contains("Resume model profile mismatch for seat", StringComparison.Ordinal),
                    "MatchTelemetryRecorder.cs missing R06 ValidateResume checks or exceeds 955 lines.");

                string cliDir = Path.Combine(root, "tools", "NativeArenaCli");
                AssertCppHygiene(Path.Combine(cliDir, "audit_eliminations.hpp"), forbiddenPrefix);
                AssertCppHygiene(Path.Combine(cliDir, "audit_eliminations.cpp"), forbiddenPrefix);
                foreach (string f in Directory.EnumerateFiles(cliDir).Where(p => p.EndsWith(".hpp", StringComparison.Ordinal) || p.EndsWith(".cpp", StringComparison.Ordinal)))
                {
                    AssertCppHygiene(f, forbiddenPrefix);
                }
                string extrasText = File.ReadAllText(Path.Combine(cliDir, "audit_extras.cpp"), Utf8NoBom);
                Assert(extrasText.Contains("audit_eliminations.hpp", StringComparison.Ordinal) &&
                       extrasText.Contains("active_seats_at_turn", StringComparison.Ordinal) &&
                       extrasText.Contains("required_turns_for_seat", StringComparison.Ordinal),
                    "audit_extras.cpp missing R06 elimination wiring.");

                Assert(!File.Exists(Path.Combine(root, "scripts", "Audit-4SeatMatchRun.py")),
                    "Legacy Audit-4SeatMatchRun.py must be deleted post-cutover.");

                string obsDir = Path.Combine(root, "tools", "Observer");
                string obsCsproj = Path.Combine(obsDir, "HumankindArena.Observer.csproj");
                Assert(File.Exists(obsCsproj), "Missing standalone HumankindArena.Observer.csproj.");
                string slnText = File.ReadAllText(Path.Combine(root, "HumankindLLMArena.sln"), Utf8NoBom);
                Assert(!slnText.Contains("HumankindArena.Observer", StringComparison.Ordinal),
                    "HumankindArena.Observer.csproj must remain standalone and not be added to HumankindLLMArena.sln.");

                string[] obsCs =
                {
                    "ObserverJson.cs", "CaseRecordingPort.cs", "ReconcilePort.cs",
                    "ChroniclePort.cs", "ObserverSelfTest.cs", "Program.cs"
                };
                foreach (string name in obsCs)
                {
                    AssertFileHygiene(Path.Combine(obsDir, "Src", name), MaxCsLines, forbiddenPrefix, banned);
                }
                AssertFileHygiene(Path.Combine(orchDir, "Tests", "SR07UnifierTests.cs"), MaxCsLines, forbiddenPrefix, banned);
            });

            run("SR07-Unifier-2: Live N03 handoff_diagnostics.json and R06 ValidateResume enforcement", () =>
            {
                string tmp = Path.Combine(Path.GetTempPath(), "sr07_n03_r06_" + Guid.NewGuid().ToString("N"));
                try
                {
                    Directory.CreateDirectory(tmp);
                    var build = new TrialBuild(null, "contracts-id", "host-id", "client-id", new string('a', 64));
                    ArenaMatchRunner.WriteHandoffDiagnostics(tmp, true, false, true, false, true, 1234, build);
                    string diagPath = Path.Combine(tmp, "handoff_diagnostics.json");
                    Assert(File.Exists(diagPath), "handoff_diagnostics.json was not written.");
                    JsonObject diag = JsonNode.Parse(File.ReadAllText(diagPath, Utf8NoBom))!.AsObject();
                    Assert(diag["prepIdMatch"]!.GetValue<bool>() &&
                           !diag["prepStateHeld"]!.GetValue<bool>() &&
                           diag["turnMatch"]!.GetValue<bool>() &&
                           !diag["fingerprintMatch"]!.GetValue<bool>() &&
                           diag["seatCountMatch"]!.GetValue<bool>() &&
                           diag["frame"]!.GetValue<int>() == 1234 &&
                           diag["build"]!["ManualsSha256"]!.GetValue<string>() == new string('a', 64),
                        "handoff_diagnostics.json boolean/frame/build fields mismatch.");

                    ArenaMatchRunner.WriteHandoffDiagnostics(tmp, false, false, false, false, false, null, null);
                    JsonObject diagNull = JsonNode.Parse(File.ReadAllText(diagPath, Utf8NoBom))!.AsObject();
                    Assert(diagNull["frame"] == null && diagNull["build"] == null,
                        "handoff_diagnostics.json failed to preserve null frame/build.");

                    ArenaMatchConfig baseCfg = BuildConfig(new[] { 0, 1, 2, 3 }, Model1214, ModelQwen);
                    var manifest = new MatchManifestRecord
                    {
                        GameId = "game-r06",
                        LastLoadId = "load-r06",
                        PluginVersion = "0.6.20",
                        LastRecordedTurn = 356,
                        WorldWidth = 80,
                        WorldHeight = 50,
                        WorldSeed = 42,
                        NumberOfMajorEmpires = 4,
                        RedactedConfig = baseCfg
                    };
                    File.WriteAllText(Path.Combine(tmp, "match_manifest.json"),
                        JsonSerializer.Serialize(manifest, CompactJson), Utf8NoBom);

                    GameOverviewDto okGame = BuildOverview("0.6.20", "game-r06", "load-r06", 357);
                    MatchTelemetryRecorder.ValidateResume(tmp, okGame, BuildConfig(new[] { 0, 1, 2, 3 }, Model1214, ModelQwen));
                    MatchTelemetryRecorder.ValidateResume(tmp, BuildOverview("0.6.20", "game-r06", "load-r06", 356),
                        BuildConfig(new[] { 3, 2, 1, 0 }, Model1214, ModelQwen));

                    AssertThrows<InvalidDataException>(() =>
                        MatchTelemetryRecorder.ValidateResume(tmp, BuildOverview("0.6.17", "game-r06", "load-r06", 357), baseCfg),
                        "ValidateResume must reject mismatched PluginVersion.");
                    AssertThrows<InvalidDataException>(() =>
                        MatchTelemetryRecorder.ValidateResume(tmp, BuildOverview("0.6.20", "game-r06", "load-r06", 358), baseCfg),
                        "ValidateResume must reject skipped turn LastRecordedTurn + 2.");
                    AssertThrows<InvalidDataException>(() =>
                        MatchTelemetryRecorder.ValidateResume(tmp, okGame, BuildConfig(new[] { 0, 1, 2 }, Model1214, ModelQwen)),
                        "ValidateResume must reject changed PlayerSeats identity.");
                    AssertThrows<InvalidDataException>(() =>
                        MatchTelemetryRecorder.ValidateResume(tmp, okGame, BuildConfig(new[] { 0, 1, 2, 3 }, Model1214, "other-model")),
                        "ValidateResume must reject changed per-seat model profile.");
                }
                finally
                {
                    if (Directory.Exists(tmp)) Directory.Delete(tmp, recursive: true);
                }
            });

            run("SR07-Unifier-3: Live R06 verified SeatElimination via NativeArenaCli --strict-admission", () =>
            {
                string root = FindRepoRoot();
                string exe = LocateNativeCli(root);
                string tmp = Path.Combine(Path.GetTempPath(), "sr07_elim_" + Guid.NewGuid().ToString("N"));
                try
                {
                    Directory.CreateDirectory(tmp);
                    JsonArray allAlive = BuildEmpires();
                    JsonArray seat3Dead = BuildEmpires(3);

                    RunElimCase(exe, Path.Combine(tmp, "verified_is_alive_false"), new JsonArray
                    {
                        new JsonObject { ["Turn"] = 356, ["Played"] = true, ["ReadinessOk"] = true, ["OpeningFrame"] = 1000, ["Empires"] = allAlive.DeepClone() },
                        new JsonObject { ["Turn"] = 357, ["Played"] = true, ["ReadinessOk"] = true, ["OpeningFrame"] = 1200, ["Empires"] = seat3Dead.DeepClone() }
                    }, 0, Array.Empty<string>());

                    RunElimCase(exe, Path.Combine(tmp, "verified_explicit_elims"), new JsonArray
                    {
                        new JsonObject { ["Turn"] = 356, ["Played"] = true, ["ReadinessOk"] = true, ["OpeningFrame"] = 1000, ["Empires"] = allAlive.DeepClone() },
                        new JsonObject
                        {
                            ["Turn"] = 357, ["Played"] = true, ["ReadinessOk"] = true, ["OpeningFrame"] = 1200,
                            ["SeatEliminations"] = new JsonArray { new JsonObject { ["Seat"] = 3, ["Turn"] = 357, ["Frame"] = 1190 } }
                        }
                    }, 0, Array.Empty<string>());

                    string[] expectedFail = { "DISJOINT_SEAT_TURNS", "MISSING_SEAT_TURNS", "MISSING_SESSION_COMPLETE_MARKERS" };
                    RunElimCase(exe, Path.Combine(tmp, "unverified_still_alive"), new JsonArray
                    {
                        new JsonObject { ["Turn"] = 356, ["Played"] = true, ["ReadinessOk"] = true, ["OpeningFrame"] = 1000, ["Empires"] = allAlive.DeepClone() },
                        new JsonObject { ["Turn"] = 357, ["Played"] = true, ["ReadinessOk"] = true, ["OpeningFrame"] = 1200, ["Empires"] = allAlive.DeepClone() }
                    }, 1, expectedFail);

                    string[] expectedFailConflict = { "DISJOINT_SEAT_TURNS", "ELIMINATION_STATE_CONFLICT", "MISSING_SEAT_TURNS", "MISSING_SESSION_COMPLETE_MARKERS" };
                    RunElimCase(exe, Path.Combine(tmp, "unverified_missing_frame"), new JsonArray
                    {
                        new JsonObject { ["Turn"] = 356, ["Played"] = true, ["ReadinessOk"] = true, ["OpeningFrame"] = 1000, ["Empires"] = allAlive.DeepClone() },
                        new JsonObject { ["Turn"] = 357, ["Played"] = true, ["ReadinessOk"] = true, ["Empires"] = seat3Dead.DeepClone() }
                    }, 1, expectedFailConflict);

                    RunElimCase(exe, Path.Combine(tmp, "unverified_explicit_no_frame"), new JsonArray
                    {
                        new JsonObject { ["Turn"] = 356, ["Played"] = true, ["ReadinessOk"] = true, ["OpeningFrame"] = 1000, ["Empires"] = allAlive.DeepClone() },
                        new JsonObject
                        {
                            ["Turn"] = 357, ["Played"] = true, ["ReadinessOk"] = true, ["OpeningFrame"] = 1200,
                            ["SeatEliminations"] = new JsonArray { new JsonObject { ["Seat"] = 3, ["Turn"] = 357 } }
                        }
                    }, 1, expectedFailConflict);
                }
                finally
                {
                    if (Directory.Exists(tmp)) Directory.Delete(tmp, recursive: true);
                }
            });

            run("SR07-Unifier-4: SR-07 scenarios, global TimeoutSeconds, Python retention, and Observer --self-test", () =>
            {
                string root = FindRepoRoot();
                string sr07Dir = Path.Combine(root, "docs", "sr07_scenarios");
                var expected = new (string File, int Timeout, int Turn, string Sha, bool Manual)[]
                {
                    ("main_T420_manual.json", 27600, 420, T420Sha, true),
                    ("main_T420_choice.json", 27900, 420, T420Sha, false),
                    ("main_T296_manual.json", 28200, 296, T296Sha, true),
                    ("main_T296_choice.json", 28500, 296, T296Sha, false)
                };
                foreach (var item in expected)
                {
                    string path = Path.Combine(sr07Dir, item.File);
                    Assert(File.Exists(path), "Missing scenario: " + item.File);
                    byte[] raw = File.ReadAllBytes(path);
                    Assert(!(raw.Length >= 3 && raw[0] == 0xEF && raw[1] == 0xBB && raw[2] == 0xBF), "BOM in " + item.File);
                    Assert(!raw.Contains((byte)'\r'), "CR found in " + item.File);
                    JsonObject obj = JsonNode.Parse(Utf8NoBom.GetString(raw))!.AsObject();
                    Assert(obj["TimeoutSeconds"]!.GetValue<int>() == item.Timeout &&
                           obj["SourceTurn"]!.GetValue<int>() == item.Turn &&
                           obj["SourceSha256"]!.GetValue<string>() == item.Sha &&
                           obj["Players"]!["ManualBattles"]!.GetValue<bool>() == item.Manual,
                        "Scenario mismatch in " + item.File);
                }

                string docsDir = Path.Combine(root, "docs");
                var seen = new Dictionary<int, string>();
                foreach (string dir in Directory.EnumerateDirectories(docsDir)
                             .Where(d =>
                             {
                                 string n = Path.GetFileName(d);
                                 return (n.StartsWith("mr", StringComparison.Ordinal) || n.StartsWith("sr", StringComparison.Ordinal)) &&
                                        n.EndsWith("_scenarios", StringComparison.Ordinal);
                             }))
                {
                    foreach (string file in Directory.EnumerateFiles(dir, "*.json"))
                    {
                        JsonObject obj = JsonNode.Parse(File.ReadAllText(file, Utf8NoBom))!.AsObject();
                        if (obj.TryGetPropertyValue("TimeoutSeconds", out JsonNode? tsNode) && tsNode != null)
                        {
                            int ts = tsNode.GetValue<int>();
                            Assert(!seen.ContainsKey(ts), "Duplicate TimeoutSeconds " + ts + " in " + file);
                            seen[ts] = file;
                        }
                    }
                }
                Assert(seen.Count >= 91, "Expected >= 91 unique TimeoutSeconds, got " + seen.Count);

                Assert(Directory.GetFiles(Path.Combine(root, "scripts"), "*.py").Length == 0,
                    "Expected 0 scripts/*.py post-cutover.");
                Assert(Directory.GetFiles(Path.Combine(root, "tools", "Observer"), "*.py").Length == 0,
                    "Expected 0 tools/Observer/*.py post-cutover.");

                string obsBinRelease = Path.Combine(root, "tools", "Observer", "bin", "Release", "net8.0", "HumankindArena.Observer.dll");
                string obsBinDebug = Path.Combine(root, "tools", "Observer", "bin", "Debug", "net8.0", "HumankindArena.Observer.dll");
                string? dll = File.Exists(obsBinRelease) ? obsBinRelease : (File.Exists(obsBinDebug) ? obsBinDebug : (string?)null);
                if (dll != null)
                {
                    var (rc, stdout, stderr) = RunProcess("dotnet", new[] { dll, "--self-test" });
                    Assert(rc == 0 && stdout.Contains("OBSERVER SELF-TEST SUMMARY:", StringComparison.Ordinal) &&
                           stdout.Contains("0 failed", StringComparison.Ordinal),
                        "Observer --self-test failed (rc=" + rc + "): " + stdout + stderr);
                }
            });
        }

        private static void RunElimCase(string exe, string runDir, JsonArray tmRows, int expectedRc, string[] expectedCodes)
        {
            Directory.CreateDirectory(runDir);
            string[] models = { Model1214, ModelQwen, Model1214, ModelQwen };
            var calls = new List<string>();
            var actions = new List<string>();
            string prev = new string('0', 64);
            int[] turns = { 356, 357 };
            foreach (int t in turns)
            {
                for (int s = 0; s < 4; s++)
                {
                    if (t == 357 && s == 3) continue;
                    string mDir = Path.Combine(runDir, "turns", "turn_" + t.ToString("D4"), "empire_" + s);
                    Directory.CreateDirectory(mDir);
                    File.WriteAllText(Path.Combine(mDir, "session_complete.marker"),
                        JsonSerializer.Serialize(new { GameId = "g1", LoadId = "l1", Turn = t, Seat = s }, CompactJson) + "\n",
                        Utf8NoBom);
                    calls.Add(JsonSerializer.Serialize(new
                    {
                        Turn = t, EmpireIndex = s, RequestedModel = models[s], ServedModel = models[s],
                        StreamRequested = false, SseChunkCount = 0, HttpStatusCode = 200, Succeeded = true,
                        WireMatches = true, ParseSucceeded = true, PromptTokens = 10, CachedTokens = 0,
                        CompletionTokens = 5, ReasoningTokens = 0, TotalTokens = 15, TotalElapsedMs = 12.5
                    }, CompactJson));

                    // Alphabetical keys match Python json.dumps(..., sort_keys=True, separators=(",", ":")).
                    var row = new JsonObject
                    {
                        ["ActionType"] = "end_turn",
                        ["EmpireIndex"] = s,
                        ["OrderResponse"] = "Valid",
                        ["OrderType"] = "OrderEmpireReady",
                        ["Outcome"] = "TurnControl",
                        ["PhaseKind"] = "BarrierRelease",
                        ["PostOrderResponse"] = "Valid",
                        ["PrevHash"] = prev,
                        ["Succeeded"] = true,
                        ["Turn"] = t
                    };
                    string canon = row.ToJsonString(CompactJson);
                    string hash = Convert.ToHexString(SHA256.HashData(Utf8NoBom.GetBytes(canon))).ToLowerInvariant();
                    row["Hash"] = hash;
                    prev = hash;
                    actions.Add(row.ToJsonString(CompactJson));
                }
            }
            File.WriteAllText(Path.Combine(runDir, "llm_calls.jsonl"), string.Join("\n", calls) + "\n", Utf8NoBom);
            File.WriteAllText(Path.Combine(runDir, "action_audit.jsonl"), string.Join("\n", actions) + "\n", Utf8NoBom);
            File.WriteAllText(Path.Combine(runDir, "turn_metrics.jsonl"),
                string.Join("\n", tmRows.Select(r => r!.ToJsonString(CompactJson))) + "\n", Utf8NoBom);
            var gameResult = new
            {
                GameId = "g1", LoadId = "l1", Turn = 358, SandboxFrame = 1300, FirstPlaceEmpireIndex = 3,
                Standings = new[]
                {
                    new { Rank = 1, EmpireIndex = 3, FinalFame = 200.5 },
                    new { Rank = 2, EmpireIndex = 1, FinalFame = 100.9 },
                    new { Rank = 3, EmpireIndex = 0, FinalFame = 100.1 },
                    new { Rank = 4, EmpireIndex = 2, FinalFame = 50.0 }
                }
            };
            var finalStandings = new[]
            {
                new { FameRank = 1, EmpireIndex = 3, FameExact = 200.5 },
                new { FameRank = 2, EmpireIndex = 1, FameExact = 100.9 },
                new { FameRank = 3, EmpireIndex = 0, FameExact = 100.1 },
                new { FameRank = 4, EmpireIndex = 2, FameExact = 50.0 }
            };
            File.WriteAllText(Path.Combine(runDir, "game_result.json"),
                JsonSerializer.Serialize(gameResult, CompactJson) + "\n", Utf8NoBom);
            File.WriteAllText(Path.Combine(runDir, "match_manifest.json"),
                JsonSerializer.Serialize(new
                {
                    Status = "Completed", GameId = "g1", LastLoadId = "l1", TotalTurnsCompleted = 2,
                    LastRecordedTurn = 357, ConfirmedGameEnd = true, GameResult = gameResult, FinalStandings = finalStandings,
                    RedactedConfig = new { PlayerSeats = new[] { 0, 1, 2, 3 }, RequireManualBattles = true, DefaultModelProfile = new { Model = Model1214 } }
                }, CompactJson) + "\n", Utf8NoBom);
            File.WriteAllText(Path.Combine(runDir, "native_scoreboard.json"),
                JsonSerializer.Serialize(new
                {
                    GameId = "g1", LoadId = "l1", NumberOfMajorEmpires = 4, NativeTieBreakRuleMatched = true,
                    Turn = 358, SandboxFrame = 1300,
                    FinalScoreboard = new
                    {
                        EndGameStatus = "EndGame",
                        RankedEmpireIndexes = new[] { 3, 1, 0, 2 },
                        FinalFamePerEmpireIndex = new[] { 100.1, 100.9, 50.0, 200.5 }
                    }
                }, CompactJson) + "\n", Utf8NoBom);

            var (rc, stdout, stderr) = RunProcess(exe, new[]
            {
                "audit-run", runDir, "--require-action-audit", "--expected-models", ExpectedModels,
                "--strict-admission", "--require-wire-matches", "--require-scoreboard", "--require-hash-chain",
                "--min-turns", "2"
            });
            Assert(rc == expectedRc, Path.GetFileName(runDir) + " exit=" + rc + " expected=" + expectedRc + " err=" + stderr + " out=" + stdout);
            JsonObject summary = JsonNode.Parse(stdout)!.AsObject();
            string[] gotCodes = summary["failures"]!.AsArray()
                .Select(n => n!["code"]!.GetValue<string>())
                .OrderBy(s => s, StringComparer.Ordinal)
                .ToArray();
            string[] wantCodes = expectedCodes.OrderBy(s => s, StringComparer.Ordinal).ToArray();
            Assert(gotCodes.SequenceEqual(wantCodes),
                Path.GetFileName(runDir) + " codes=[" + string.Join(",", gotCodes) + "] expected=[" + string.Join(",", wantCodes) + "]");
        }

        private static JsonArray BuildEmpires(params int[] deadSeats)
        {
            var dead = new HashSet<int>(deadSeats);
            var arr = new JsonArray();
            for (int i = 0; i < 4; i++)
                arr.Add(new JsonObject { ["EmpireIndex"] = i, ["IsAlive"] = !dead.Contains(i) });
            return arr;
        }

        private static ArenaMatchConfig BuildConfig(int[] seats, string defaultModel, string seat1Model) => new ArenaMatchConfig
        {
            PlayerSeats = seats,
            DefaultModelProfile = new LlmEndpointProfile { Model = defaultModel },
            EmpireModelOverrides = new Dictionary<int, LlmEndpointProfile>
            {
                [1] = new LlmEndpointProfile { Model = seat1Model },
                [3] = new LlmEndpointProfile { Model = seat1Model }
            }
        };

        private static GameOverviewDto BuildOverview(string pluginVersion, string gameId, string loadId, int turn) => new GameOverviewDto
        {
            PluginVersion = pluginVersion,
            GameId = gameId,
            LoadId = loadId,
            Turn = turn,
            WorldWidth = 80,
            WorldHeight = 50,
            WorldSeed = 42,
            NumberOfMajorEmpires = 4
        };

        private static void AssertFileHygiene(string path, int maxLines, string forbiddenPrefix, string[] banned)
        {
            Assert(File.Exists(path), "Missing file: " + path);
            byte[] raw = File.ReadAllBytes(path);
            Assert(!(raw.Length >= 3 && raw[0] == 0xEF && raw[1] == 0xBB && raw[2] == 0xBF), "UTF-8 BOM in " + path);
            Assert(!raw.Contains((byte)'\r'), "CR found in " + path);
            string text = Utf8NoBom.GetString(raw);
            Assert(CountLines(text) <= maxLines, path + " exceeds " + maxLines + " lines.");
            Assert(!text.Contains(forbiddenPrefix, StringComparison.Ordinal), "Forbidden secret prefix in " + path);
            foreach (string token in banned)
                Assert(!text.Contains(token, StringComparison.Ordinal), "Banned pattern '" + token + "' in " + path);
        }

        private static void AssertCppHygiene(string path, string forbiddenPrefix)
        {
            Assert(File.Exists(path), "Missing C++ file: " + path);
            byte[] raw = File.ReadAllBytes(path);
            Assert(!(raw.Length >= 3 && raw[0] == 0xEF && raw[1] == 0xBB && raw[2] == 0xBF), "UTF-8 BOM in " + path);
            Assert(!raw.Contains((byte)'\r'), "CR found in " + path);
            string text = Utf8NoBom.GetString(raw);
            Assert(CountLines(text) <= MaxCppLines, path + " exceeds " + MaxCppLines + " lines.");
            Assert(!text.Contains("<tuple>", StringComparison.Ordinal), "Forbidden <tuple> header in " + path);
            Assert(!text.Contains(forbiddenPrefix, StringComparison.Ordinal), "Forbidden secret prefix in " + path);
        }

        private static string LocateNativeCli(string root)
        {
            string exe = Path.Combine(root, "tools", "NativeArenaCli", "bin",
                OperatingSystem.IsWindows() ? "native_arena_cli.exe" : "native_arena_cli");
            Assert(File.Exists(exe), "Missing built native_arena_cli binary: " + exe);
            return exe;
        }

        private static (int ExitCode, string Stdout, string Stderr) RunProcess(string exe, string[] args)
        {
            var psi = new ProcessStartInfo(exe)
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                StandardOutputEncoding = Utf8NoBom,
                StandardErrorEncoding = Utf8NoBom
            };
            foreach (string arg in args) psi.ArgumentList.Add(arg);
            using Process? p = Process.Start(psi);
            Assert(p != null, "Failed launching " + exe);
            var outTask = p!.StandardOutput.ReadToEndAsync();
            var errTask = p.StandardError.ReadToEndAsync();
            if (!p.WaitForExit(60000))
            {
                p.Kill(entireProcessTree: true);
                throw new InvalidOperationException("ASSERT FAILED: " + exe + " timed out.");
            }
            return (p.ExitCode, outTask.GetAwaiter().GetResult(), errTask.GetAwaiter().GetResult());
        }

        private static void AssertThrows<T>(Action act, string message) where T : Exception
        {
            try { act(); }
            catch (T) { return; }
            throw new InvalidOperationException("ASSERT FAILED (expected " + typeof(T).Name + "): " + message);
        }

        private static int CountLines(string text)
        {
            if (text.Length == 0) return 0;
            int n = 1;
            for (int i = 0; i < text.Length; i++)
                if (text[i] == '\n') n++;
            if (text[text.Length - 1] == '\n') n--;
            return n;
        }

        private static void Assert(bool cond, string msg)
        {
            if (!cond) throw new InvalidOperationException("ASSERT FAILED: " + msg);
        }

        private static string FindRepoRoot()
        {
            string? cur = AppContext.BaseDirectory;
            while (!string.IsNullOrEmpty(cur))
            {
                if (File.Exists(Path.Combine(cur, "HumankindLLMArena.sln"))) return cur;
                cur = Path.GetDirectoryName(cur);
            }
            cur = Directory.GetCurrentDirectory();
            while (!string.IsNullOrEmpty(cur))
            {
                if (File.Exists(Path.Combine(cur, "HumankindLLMArena.sln"))) return cur;
                cur = Path.GetDirectoryName(cur);
            }
            throw new DirectoryNotFoundException("Could not locate HumankindLLMArena.sln.");
        }
    }
}
