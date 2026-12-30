using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;
using HumankindArena.PlayerScope;
using Editor = HumankindArena.Orchestrator.Tools.EditableQueueToolHandler;

namespace HumankindArena.Orchestrator
{
    /// <summary>
    /// SR-08 unifier verification suite:
    /// - SR08-Unifier-1: Observer export_watch C# port (4/13) + Sub-Wave B C++17/Python/Queue hygiene,
    ///   caps (&lt;= 500L Observer modules, &lt;= 600L C++, &lt;= 800L Audit-4SeatMatchRun.py), strict purity, retention.
    /// - SR08-Unifier-2: docs/sr08_scenarios (main_T017/main_T028 paired, 28800..29700) and global
    ///   TimeoutSeconds uniqueness (&gt;= 95 unique, 0 duplicates).
    /// - SR08-Unifier-3: Live standalone HumankindArena.Observer.dll --self-test including R24, R29,
    ///   MR26, MR27, and TilePacket parity assertions (when built).
    /// - SR08-Unifier-4: Live paired QueueExecution action_views/ across all 4 cases:
    ///   (a) sequential, (b) auto-prereq LockedByTechnology insertion, (c) mid-batch rejection, (d) stale view.
    /// - SR08-Unifier-5: Live NativeArenaCli strict readiness codes, per-turn parse check,
    ///   completed-turn mismatch, and recoveredParseFailureSeats (audit-run + summarize-run).
    /// </summary>
    public static class SR08UnifierTests
    {
        private const int MaxModuleLines = 500;
        private const int MaxCsLines = 1000;
        private const int MaxCppLines = 600;
        private const string Model1214 = "deepseek-v4.1-flash-1214";
        private const string ModelQwen = "qwen4-max";
        private const string ExpectedModels = "0=" + Model1214 + ",1=" + ModelQwen + ",2=" + Model1214 + ",3=" + ModelQwen;
        private const string T017Sha = "9439544929d39171a6f5374e581099bb18ba137f51ceeca08af61aebb8f71e77";
        private const string T028Sha = "2abcdac84d86e1f640c7657087d2426288fb9deedfc341e61ba4681ee033d164";

        private static readonly UTF8Encoding Utf8NoBom = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
        private static readonly JsonSerializerOptions CompactJson = new JsonSerializerOptions { WriteIndented = false };

        public static void Register(Action<string, Action> run)
        {
            run("SR08-Unifier-1: Observer export_watch (4/13) and Sub-Wave B hygiene, caps, and retention", () =>
            {
                string root = FindRepoRoot();
                string forbidden = "sk-" + "st-";
                string[] banned =
                {
                    "?" + "? 0",
                    "= -" + "1",
                    "?" + "? int.MaxValue",
                    "catch {" + " }",
                    "catch{" + "}",
                    "GetValue" + "OrDefault"
                };

                string obsSrc = Path.Combine(root, "tools", "Observer", "Src");
                AssertFileHygiene(Path.Combine(obsSrc, "ExportWatchValidators.cs"), MaxModuleLines, forbidden, banned);
                AssertFileHygiene(Path.Combine(obsSrc, "ExportWatchValidators.LateGame.cs"), MaxModuleLines, forbidden, banned);
                AssertFileHygiene(Path.Combine(obsSrc, "ExportWatchPacker.cs"), MaxModuleLines, forbidden, banned);
                AssertFileHygiene(Path.Combine(obsSrc, "ObserverSelfTest.ExportWatch.cs"), MaxModuleLines, forbidden, banned);
                AssertFileHygiene(Path.Combine(obsSrc, "ObserverSelfTest.cs"), MaxCsLines, forbidden, banned);
                AssertFileHygiene(Path.Combine(root, "src", "HumankindArena.Orchestrator", "MatchTelemetryRecorder.ActionViews.cs"), MaxCsLines, forbidden, banned);
                AssertFileHygiene(Path.Combine(root, "src", "HumankindArena.Orchestrator", "Tests", "SR08UnifierTests.cs"), MaxCsLines, forbidden, banned);

                string queueExecPath = Path.Combine(root, "src", "HumankindArena.Orchestrator", "Tools", "Queues", "QueueExecution.cs");
                string queueText = File.ReadAllText(queueExecPath, Utf8NoBom);
                Assert(CountLines(queueText) <= MaxCsLines &&
                       queueText.Contains("ActionViewBatchMeta", StringComparison.Ordinal) &&
                       queueText.Contains("stale_view_unsubmitted", StringComparison.Ordinal),
                    "QueueExecution.cs missing paired action_views wiring or exceeds 1,000 lines.");

                string cliDir = Path.Combine(root, "tools", "NativeArenaCli");
                AssertCppHygiene(Path.Combine(cliDir, "audit_readiness.hpp"), forbidden);
                AssertCppHygiene(Path.Combine(cliDir, "audit_readiness.cpp"), forbidden);
                foreach (string f in Directory.EnumerateFiles(cliDir)
                             .Where(p => p.EndsWith(".hpp", StringComparison.Ordinal) || p.EndsWith(".cpp", StringComparison.Ordinal)))
                {
                    AssertCppHygiene(f, forbidden);
                }

                Assert(!File.Exists(Path.Combine(root, "scripts", "Audit-4SeatMatchRun.py")),
                    "Legacy Audit-4SeatMatchRun.py must be deleted post-cutover.");

                string sln = File.ReadAllText(Path.Combine(root, "HumankindLLMArena.sln"), Utf8NoBom);
                Assert(!sln.Contains("HumankindArena.Observer", StringComparison.Ordinal),
                    "HumankindArena.Observer.csproj must remain standalone.");
                Assert(Directory.GetFiles(Path.Combine(root, "scripts"), "*.py").Length == 0,
                    "Expected 0 scripts/*.py post-cutover.");
                Assert(Directory.GetFiles(Path.Combine(root, "tools", "Observer"), "*.py").Length == 0,
                    "Expected 0 tools/Observer/*.py post-cutover.");
            });

            run("SR08-Unifier-2: SR-08 paired scenarios (T017/T028) and global TimeoutSeconds uniqueness", () =>
            {
                string root = FindRepoRoot();
                string sr08Dir = Path.Combine(root, "docs", "sr08_scenarios");
                var expected = new (string File, int Timeout, int Turn, string Sha, bool Manual)[]
                {
                    ("main_T017_manual.json", 28800, 17, T017Sha, true),
                    ("main_T017_choice.json", 29100, 17, T017Sha, false),
                    ("main_T028_manual.json", 29400, 28, T028Sha, true),
                    ("main_T028_choice.json", 29700, 28, T028Sha, false)
                };
                foreach (var item in expected)
                {
                    string path = Path.Combine(sr08Dir, item.File);
                    Assert(File.Exists(path), "Missing scenario: " + item.File);
                    byte[] raw = File.ReadAllBytes(path);
                    Assert(!(raw.Length >= 3 && raw[0] == 0xEF && raw[1] == 0xBB && raw[2] == 0xBF), "BOM in " + item.File);
                    Assert(!raw.Contains((byte)'\r'), "CR in " + item.File);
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
                Assert(seen.Count >= 95, "Expected >= 95 unique TimeoutSeconds, got " + seen.Count);
            });

            run("SR08-Unifier-3: Live Observer --self-test with ExportWatch R24/R29/MR26/MR27 parity", () =>
            {
                string root = FindRepoRoot();
                string relDll = Path.Combine(root, "tools", "Observer", "bin", "Release", "net8.0", "HumankindArena.Observer.dll");
                string dbgDll = Path.Combine(root, "tools", "Observer", "bin", "Debug", "net8.0", "HumankindArena.Observer.dll");
                string? dll = File.Exists(relDll) ? relDll : (File.Exists(dbgDll) ? dbgDll : (string?)null);
                if (dll == null) return;

                var (rc, stdout, stderr) = RunProcess("dotnet", new[] { dll, "--self-test" });
                Assert(rc == 0 &&
                       stdout.Contains("export_watch R24", StringComparison.Ordinal) &&
                       stdout.Contains("export_watch R29", StringComparison.Ordinal) &&
                       stdout.Contains("export_watch MR26", StringComparison.Ordinal) &&
                       stdout.Contains("export_watch MR27", StringComparison.Ordinal) &&
                       stdout.Contains("0 failed", StringComparison.Ordinal),
                    "Observer --self-test failed (rc=" + rc + "): " + stdout + stderr);
            });

            run("SR08-Unifier-4: Paired QueueExecution action_views across sequential, auto-prereq, reject, and stale cases", () =>
            {
                string tmp = Path.Combine(Path.GetTempPath(), "sr08_qav_" + Guid.NewGuid().ToString("N"));
                try
                {
                    // (a) Sequential 2-item batch.
                    var cfgA = new ArenaMatchConfig { RunsOutputDirectory = Path.Combine(tmp, "a"), RequireModelDecisions = false };
                    var recA = new MatchTelemetryRecorder(cfgA);
                    var v0 = BuildResearchView(10, new[] { ("TechA", "Available", false), ("TechB", "Available", false) }, Array.Empty<string>(), Array.Empty<(string, string)>());
                    var v1 = BuildResearchView(11, new[] { ("TechA", "Available", true), ("TechB", "Available", false) }, new[] { "TechA" }, Array.Empty<(string, string)>());
                    var v2 = BuildResearchView(12, new[] { ("TechA", "Available", true), ("TechB", "Available", true) }, new[] { "TechA", "TechB" }, Array.Empty<(string, string)>());
                    var planSeq = new Editor.QueuePlan(true, 0, "add", new List<GameActionCommandDto>
                    {
                        new() { ActionId = "seq1", ActionType = "enqueue_technology", Parameters = new() { ["technologyName"] = "TechA", ["atTop"] = "false" } },
                        new() { ActionId = "seq2", ActionType = "enqueue_technology", Parameters = new() { ["technologyName"] = "TechB", ["atTop"] = "false" } }
                    });
                    int subA = 0, refA = 0;
                    EmpireCompleteHumanView[] obsA = { v1, v2 };
                    var outA = Editor.ExecuteSteps(v0, planSeq, (_, _) => Task.CompletedTask, cmd =>
                    {
                        subA++;
                        return Task.FromResult(new GameActionResultDto { ActionId = cmd.ActionId, ActionType = cmd.ActionType, Succeeded = true, OrderResponse = "Valid", PostOrderResponse = "Valid", PostOrderResponseValue=1, OrderType = "OrderEnqueueTechnology" });
                    }, (_, _) => Task.FromResult<EmpireCompleteHumanView?>(obsA[refA++]), CancellationToken.None,
                    recordView: (st, cmd, snap, meta) => recA.RecordActionView(92, 2, "research_queue", cmd.ActionType, st, snap, cmd.ActionId, meta)).GetAwaiter().GetResult();
                    Assert(outA.Succeeded && subA == 2, "Sequential batch failed: " + outA.Feedback);
                    JsonObject[] idxA = ReadIndexRows(recA.RunDirectory);
                    Assert(idxA.Length == 4 &&
                           idxA[0]["BatchId"]!.GetValue<string>() == "seq1" &&
                           idxA[1]["ItemIndex"]!.GetValue<int>() == 1 && idxA[1]["BatchTotal"]!.GetValue<int>() == 2 &&
                           idxA[1]["Disposition"]!.GetValue<string>() == "confirmed" &&
                           idxA[3]["ItemIndex"]!.GetValue<int>() == 2 && idxA[3]["Disposition"]!.GetValue<string>() == "confirmed" &&
                           idxA[3]["NativeOrder"]!.GetValue<string>() == "OrderEnqueueTechnology",
                        "Sequential action_view_index rows mismatch.");

                    // (b) Auto-prereq tech insertion (LockedByTechnology).
                    var cfgB = new ArenaMatchConfig { RunsOutputDirectory = Path.Combine(tmp, "b"), RequireModelDecisions = false };
                    var recB = new MatchTelemetryRecorder(cfgB);
                    var b0 = BuildResearchView(10, new[] { ("TechPrereq", "Available", false), ("TechTarget", "LockedByTechnology", false) }, Array.Empty<string>(), Array.Empty<(string, string)>(), ("TechTarget", "TechPrereq"));
                    var b1 = BuildResearchView(11, new[] { ("TechPrereq", "Available", true), ("TechTarget", "LockedByTechnology", true) }, new[] { "TechPrereq", "TechTarget" }, new[] { ("TechPrereq", "TechTarget") }, ("TechTarget", "TechPrereq"));
                    var planPre = new Editor.QueuePlan(true, 0, "add", new List<GameActionCommandDto>
                    {
                        new() { ActionId = "pre1", ActionType = "enqueue_technology", Parameters = new() { ["technologyName"] = "TechTarget", ["atTop"] = "false" } }
                    });
                    var outB = Editor.ExecuteSteps(b0, planPre, (_, _) => Task.CompletedTask, cmd =>
                        Task.FromResult(new GameActionResultDto { ActionId = cmd.ActionId, ActionType = cmd.ActionType, Succeeded = true, OrderResponse = "Valid", PostOrderResponse = "Valid", PostOrderResponseValue=1, OrderType = "OrderEnqueueTechnology" }),
                        (_, _) => Task.FromResult<EmpireCompleteHumanView?>(b1), CancellationToken.None,
                        recordView: (st, cmd, snap, meta) => recB.RecordActionView(92, 2, "research_queue", cmd.ActionType, st, snap, cmd.ActionId, meta)).GetAwaiter().GetResult();
                    Assert(outB.Succeeded, "Auto-prereq batch failed: " + outB.Feedback);
                    JsonObject[] idxB = ReadIndexRows(recB.RunDirectory);
                    Assert(idxB.Length == 2 && idxB[1]["AutoQueuedPrerequisites"]!.AsArray().Select(n => n!.GetValue<string>()).SequenceEqual(new[] { "TechPrereq" }),
                        "AutoQueuedPrerequisites missing TechPrereq.");

                    // (c) Mid-batch rejection stops batch cleanly.
                    var cfgC = new ArenaMatchConfig { RunsOutputDirectory = Path.Combine(tmp, "c"), RequireModelDecisions = false };
                    var recC = new MatchTelemetryRecorder(cfgC);
                    int subC = 0;
                    var planRej = new Editor.QueuePlan(true, 0, "add", new List<GameActionCommandDto>
                    {
                        new() { ActionId = "rej1", ActionType = "enqueue_technology", Parameters = new() { ["technologyName"] = "TechA", ["atTop"] = "false" } },
                        new() { ActionId = "rej2", ActionType = "enqueue_technology", Parameters = new() { ["technologyName"] = "TechB", ["atTop"] = "false" } }
                    });
                    var outC = Editor.ExecuteSteps(v0, planRej, (_, _) => Task.CompletedTask, cmd =>
                    {
                        subC++;
                        bool ok = subC == 1;
                        return Task.FromResult(new GameActionResultDto { ActionId = cmd.ActionId, ActionType = cmd.ActionType, Succeeded = ok, OrderResponse = ok ? "Valid" : "Invalid", PostOrderResponse = ok ? "Valid" : "Invalid", PostOrderResponseValue=(byte)(ok?1:2), OrderType = "OrderEnqueueTechnology" });
                    }, (_, _) => Task.FromResult<EmpireCompleteHumanView?>(v1), CancellationToken.None,
                    recordView: (st, cmd, snap, meta) => recC.RecordActionView(92, 2, "research_queue", cmd.ActionType, st, snap, cmd.ActionId, meta)).GetAwaiter().GetResult();
                    Assert(!outC.Succeeded && subC == 2, "Mid-batch reject unexpected outcome.");
                    JsonObject[] idxC = ReadIndexRows(recC.RunDirectory);
                    Assert(idxC.Length == 4 && idxC[1]["Disposition"]!.GetValue<string>() == "confirmed" &&
                           idxC[3]["Disposition"]!.GetValue<string>() == "rejected",
                        "Mid-batch reject index dispositions mismatch.");

                    // (d) Stale view (QueueChanged -> 0 submissions).
                    var cfgD = new ArenaMatchConfig { RunsOutputDirectory = Path.Combine(tmp, "d"), RequireModelDecisions = false };
                    var recD = new MatchTelemetryRecorder(cfgD);
                    int subD = 0;
                    var planStale = new Editor.QueuePlan(true, 0, "remove", new List<GameActionCommandDto>
                    {
                        new() { ActionId = "st1", ActionType = "remove_technology", Parameters = new() { ["technologyName"] = "TechA", [QueueIdentity.Field] = "stale-queue-token" } }
                    });
                    var outD = Editor.ExecuteSteps(v1, planStale, (_, _) => Task.CompletedTask, _ =>
                    {
                        subD++;
                        return Task.FromResult(new GameActionResultDto());
                    }, (_, _) => Task.FromResult<EmpireCompleteHumanView?>(null), CancellationToken.None,
                    recordView: (st, cmd, snap, meta) => recD.RecordActionView(92, 2, "research_queue", cmd.ActionType, st, snap, cmd.ActionId, meta)).GetAwaiter().GetResult();
                    Assert(!outD.Succeeded && subD == 0 && outD.ErrorCode == "QueueChanged", "Stale view did not abort before submit.");
                    JsonObject[] idxD = ReadIndexRows(recD.RunDirectory);
                    Assert(idxD.Length == 2 && idxD[1]["Disposition"]!.GetValue<string>() == "stale_view_unsubmitted",
                        "Stale view index disposition mismatch.");
                }
                finally
                {
                    if (Directory.Exists(tmp)) Directory.Delete(tmp, recursive: true);
                }
            });

            run("SR08-Unifier-5: Live NativeArenaCli extended readiness codes and parse-recovery stats", () =>
            {
                string root = FindRepoRoot();
                string exe = Path.Combine(root, "tools", "NativeArenaCli", "bin",
                    OperatingSystem.IsWindows() ? "native_arena_cli.exe" : "native_arena_cli");
                Assert(File.Exists(exe), "Missing native_arena_cli binary: " + exe);
                string tmp = Path.Combine(Path.GetTempPath(), "sr08_ext_" + Guid.NewGuid().ToString("N"));
                try
                {
                    Directory.CreateDirectory(tmp);
                    RunExtCase(exe, Path.Combine(tmp, "wrong_order"), a => a["OrderType"] = "OrderGoTo", null, 2, false, "READY_PAIR_MISMATCH");
                    RunExtCase(exe, Path.Combine(tmp, "wrong_phase"), a => a["PhaseKind"] = "Interactive", null, 2, false, "READY_WRONG_PHASE");
                    RunExtCase(exe, Path.Combine(tmp, "timeout"), a => a["IsTimeout"] = true, null, 2, false, "READY_TIMEOUT");
                    RunExtCase(exe, Path.Combine(tmp, "outcome_missing"), a => a.Remove("Outcome"), null, 2, false, "READY_OUTCOME_INVALID");
                    RunExtCase(exe, Path.Combine(tmp, "missing_post"), a => a.Remove("PostOrderResponse"), null, 2, false, "READY_RESPONSE_NOT_VALID");
                    RunExtCase(exe, Path.Combine(tmp, "parse_one_turn"), null, l => l["ParseSucceeded"] = false, 2, false, "STRICT_ADMISSION_PARSE_FAILED");
                    RunExtCase(exe, Path.Combine(tmp, "completed_count"), null, null, 12, false, "MANIFEST_COMPLETED_TURNS_MISMATCH");

                    string recDir = Path.Combine(tmp, "recovered_parse");
                    RunExtCase(exe, recDir, null, null, 2, true, null);
                    var (src, sOut, sErr) = RunProcess(exe, new[] { "summarize-run", recDir });
                    Assert(src == 0, "summarize-run failed: " + sErr);
                    JsonObject sj = JsonNode.Parse(sOut)!.AsObject();
                    Assert(sj["llmStats"]!["parseFailedCount"]!.GetValue<int>() == 1 &&
                           sj["llmStats"]!["recoveredParseFailureSeats"]!.AsArray().Select(n => n!.GetValue<int>()).SequenceEqual(new[] { 3 }),
                        "summarize-run recoveredParseFailureSeats mismatch: " + sOut);
                }
                finally
                {
                    if (Directory.Exists(tmp)) Directory.Delete(tmp, recursive: true);
                }
            });
        }

        private static void RunExtCase(string exe, string dir, Action<JsonObject>? tweakAction, Action<JsonObject>? tweakLlm,
            int totalCompleted, bool addRecoveredParseFail, string? requiredCode)
        {
            Directory.CreateDirectory(dir);
            string[] models = { Model1214, ModelQwen, Model1214, ModelQwen };
            var llmRows = new List<JsonObject>();
            var actRows = new List<JsonObject>();
            foreach (int t in new[] { 356, 357 })
            {
                for (int s = 0; s < 4; s++)
                {
                    string mDir = Path.Combine(dir, "turns", "turn_" + t.ToString("D4"), "empire_" + s);
                    Directory.CreateDirectory(mDir);
                    File.WriteAllText(Path.Combine(mDir, "session_complete.marker"),
                        JsonSerializer.Serialize(new { GameId = "g1", LoadId = "l1", Turn = t, Seat = s }, CompactJson) + "\n", Utf8NoBom);
                    if (addRecoveredParseFail && t == 357 && s == 3)
                    {
                        llmRows.Add(MakeLlmRow(t, s, models[s], false));
                    }
                    llmRows.Add(MakeLlmRow(t, s, models[s], true));
                    actRows.Add(new JsonObject
                    {
                        ["ActionType"] = "end_turn", ["EmpireIndex"] = s, ["OrderResponse"] = "Valid",
                        ["OrderType"] = "OrderEmpireReady", ["Outcome"] = "TurnControl",
                        ["PhaseKind"] = "BarrierRelease", ["PostOrderResponse"] = "Valid",
                        ["Succeeded"] = true, ["Turn"] = t
                    });
                }
            }
            if (tweakAction != null) tweakAction(actRows[actRows.Count - 1]);
            if (tweakLlm != null) tweakLlm(llmRows[llmRows.Count - 1]);

            string prev = new string('0', 64);
            var aaLines = new List<string>();
            foreach (JsonObject row in actRows)
            {
                var sorted = new SortedDictionary<string, JsonNode?>(StringComparer.Ordinal);
                foreach (var kv in row) sorted[kv.Key] = kv.Value == null ? (JsonNode?)null : kv.Value.DeepClone();
                sorted["PrevHash"] = JsonValue.Create(prev);
                var canonObj = new JsonObject();
                foreach (var kv in sorted) canonObj[kv.Key] = kv.Value;
                string hash = Convert.ToHexString(SHA256.HashData(Utf8NoBom.GetBytes(canonObj.ToJsonString(CompactJson)))).ToLowerInvariant();
                canonObj["Hash"] = hash;
                prev = hash;
                aaLines.Add(canonObj.ToJsonString(CompactJson));
            }
            File.WriteAllText(Path.Combine(dir, "llm_calls.jsonl"), string.Join("\n", llmRows.Select(r => r.ToJsonString(CompactJson))) + "\n", Utf8NoBom);
            File.WriteAllText(Path.Combine(dir, "action_audit.jsonl"), string.Join("\n", aaLines) + "\n", Utf8NoBom);
            File.WriteAllText(Path.Combine(dir, "turn_metrics.jsonl"),
                "{\"Turn\":356,\"Played\":true,\"ReadinessOk\":true}\n{\"Turn\":357,\"Played\":true,\"ReadinessOk\":true}\n", Utf8NoBom);
            var gameResult = new
            {
                GameId = "g1", LoadId = "l1", Turn = 358, SandboxFrame = 100, FirstPlaceEmpireIndex = 3,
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
            File.WriteAllText(Path.Combine(dir, "game_result.json"), JsonSerializer.Serialize(gameResult, CompactJson) + "\n", Utf8NoBom);
            File.WriteAllText(Path.Combine(dir, "match_manifest.json"), JsonSerializer.Serialize(new
            {
                Status = "Completed", GameId = "g1", LastLoadId = "l1", TotalTurnsCompleted = totalCompleted,
                LastRecordedTurn = 357, ConfirmedGameEnd = true, GameResult = gameResult, FinalStandings = finalStandings,
                RedactedConfig = new { PlayerSeats = new[] { 0, 1, 2, 3 }, RequireManualBattles = true, DefaultModelProfile = new { Model = Model1214 } }
            }, CompactJson) + "\n", Utf8NoBom);
            File.WriteAllText(Path.Combine(dir, "native_scoreboard.json"), JsonSerializer.Serialize(new
            {
                GameId = "g1", LoadId = "l1", NumberOfMajorEmpires = 4, NativeTieBreakRuleMatched = true,
                Turn = 358, SandboxFrame = 100,
                FinalScoreboard = new { EndGameStatus = "EndGame", RankedEmpireIndexes = new[] { 3, 1, 0, 2 }, FinalFamePerEmpireIndex = new[] { 100.1, 100.9, 50.0, 200.5 } }
            }, CompactJson) + "\n", Utf8NoBom);

            var (rc, stdout, stderr) = RunProcess(exe, new[]
            {
                "audit-run", dir, "--require-action-audit", "--expected-models", ExpectedModels,
                "--strict-admission", "--require-wire-matches", "--require-scoreboard", "--require-hash-chain", "--min-turns", "2"
            });
            int wantRc = requiredCode == null ? 0 : 1;
            Assert(rc == wantRc, Path.GetFileName(dir) + " exit=" + rc + " want=" + wantRc + " err=" + stderr + " out=" + stdout);
            if (requiredCode != null)
                Assert(stdout.Contains(requiredCode, StringComparison.Ordinal), Path.GetFileName(dir) + " missing code " + requiredCode + ": " + stdout);
            else if (addRecoveredParseFail)
            {
                JsonObject aj = JsonNode.Parse(stdout)!.AsObject();
                Assert(aj["recoveredParseFailureSeats"]!.AsArray().Select(n => n!.GetValue<int>()).SequenceEqual(new[] { 3 }),
                    "audit-run recoveredParseFailureSeats mismatch: " + stdout);
            }
        }

        private static JsonObject MakeLlmRow(int t, int s, string model, bool parseOk) => new()
        {
            ["Turn"] = t, ["EmpireIndex"] = s, ["RequestedModel"] = model, ["ServedModel"] = model,
            ["StreamRequested"] = false, ["SseChunkCount"] = 0, ["HttpStatusCode"] = 200,
            ["Succeeded"] = true, ["WireMatches"] = true, ["ParseSucceeded"] = parseOk
        };

        private static EmpireCompleteHumanView BuildResearchView(int frame, (string Name, string State, bool InQueue)[] techs,
            string[] queue, (string Parent, string Child)[] links, (string Child, string Parent)? prereq = null) => new()
        {
            Meta = new TurnMetaAndVictoryState
            {
                GameId = "g-q", LoadId = "l-q", Turn = 92, EmpireIndex = 2,
                SeatObservationSequence=frame,CapturedAtUtc=DateTimeOffset.UnixEpoch.AddMilliseconds(frame),
                SandboxFrame = frame, BridgeVersion = "0.6.20", WorldWidth = 10, WorldHeight = 10
            },
            UnavailableSections = new List<string>(),
            Technology = new TechnologyCompleteState
            {
                ResearchStockExact = 0,
                ResearchNet = 100f,
                Queue = queue.Select((name, i) => new QueuedTechnologyDto { QueueIndex = i, DefinitionName = name }).ToList(),
                AllTechnologies = techs.Select(t => new TechnologyNodeDto
                {
                    DefinitionName = t.Name,
                    State = t.State,
                    IsInQueue = t.InQueue,
                    Prerequisites = prereq.HasValue && prereq.Value.Child == t.Name
                        ? new List<string> { prereq.Value.Parent } : new List<string>()
                }).ToList(),
                QueueConstraints = links.Select(l => new ResearchQueueLink { Parent = l.Parent, Child = l.Child }).ToList()
            }
        };

        private static JsonObject[] ReadIndexRows(string runDir) =>
            File.ReadAllLines(Path.Combine(runDir, "action_view_index.jsonl"), Utf8NoBom)
                .Where(l => !string.IsNullOrWhiteSpace(l))
                .Select(l => JsonNode.Parse(l)!.AsObject())
                .ToArray();

        private static void AssertFileHygiene(string path, int maxLines, string forbidden, string[] banned)
        {
            Assert(File.Exists(path), "Missing file: " + path);
            byte[] raw = File.ReadAllBytes(path);
            Assert(!(raw.Length >= 3 && raw[0] == 0xEF && raw[1] == 0xBB && raw[2] == 0xBF), "UTF-8 BOM in " + path);
            Assert(!raw.Contains((byte)'\r'), "CR found in " + path);
            string text = Utf8NoBom.GetString(raw);
            Assert(CountLines(text) <= maxLines, path + " exceeds " + maxLines + " lines.");
            Assert(!text.Contains(forbidden, StringComparison.Ordinal), "Forbidden secret prefix in " + path);
            foreach (string token in banned)
                Assert(!text.Contains(token, StringComparison.Ordinal), "Banned pattern '" + token + "' in " + path);
        }

        private static void AssertCppHygiene(string path, string forbidden)
        {
            Assert(File.Exists(path), "Missing C++ file: " + path);
            byte[] raw = File.ReadAllBytes(path);
            Assert(!(raw.Length >= 3 && raw[0] == 0xEF && raw[1] == 0xBB && raw[2] == 0xBF), "UTF-8 BOM in " + path);
            Assert(!raw.Contains((byte)'\r'), "CR found in " + path);
            string text = Utf8NoBom.GetString(raw);
            Assert(CountLines(text) <= MaxCppLines, path + " exceeds " + MaxCppLines + " lines.");
            Assert(!text.Contains("<tuple>", StringComparison.Ordinal), "Forbidden <tuple> in " + path);
            Assert(!text.Contains(forbidden, StringComparison.Ordinal), "Forbidden secret prefix in " + path);
        }

        private static (int ExitCode, string Stdout, string Stderr) RunProcess(string exe, string[] args)
        {
            var psi = new ProcessStartInfo(exe)
            {
                RedirectStandardOutput = true, RedirectStandardError = true,
                UseShellExecute = false, StandardOutputEncoding = Utf8NoBom, StandardErrorEncoding = Utf8NoBom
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

        private static int CountLines(string text)
        {
            if (text.Length == 0) return 0;
            int n = 1;
            for (int i = 0; i < text.Length; i++) if (text[i] == '\n') n++;
            if (text[text.Length - 1] == '\n') n--;
            return n;
        }

        private static void Assert(bool cond, string msg)
        {
            if (!cond) throw new InvalidOperationException("ASSERT FAILED: " + msg);
        }

        private static string FindRepoRoot()
        {
            foreach (string start in new[] { AppContext.BaseDirectory, Directory.GetCurrentDirectory() })
            {
                string? cur = start;
                while (!string.IsNullOrEmpty(cur))
                {
                    if (File.Exists(Path.Combine(cur, "HumankindLLMArena.sln"))) return cur;
                    cur = Path.GetDirectoryName(cur);
                }
            }
            throw new DirectoryNotFoundException("Could not locate HumankindLLMArena.sln.");
        }
    }
}
