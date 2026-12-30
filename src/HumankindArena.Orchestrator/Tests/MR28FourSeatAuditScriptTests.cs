using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace HumankindArena.Orchestrator;

/// <summary>
/// MR-28 Gamma verification suite:
/// - Audits valid 4-seat 2-turn mock run dir with ISO C++17 native_arena_cli audit-run (exit 0).
/// - Verifies negative controls fail closed (exit 1) with exact failure codes.
/// - Enforces source hygiene on cmd_audit_run.cpp, audit_scoreboard_manifest.cpp, and ReconcilePort.cs.
/// - Enforces manuals/00..06 width cap (&lt;= 807 chars/line) and &lt;= 800L file caps.
/// </summary>
public static class MR28FourSeatAuditScriptTests
{
    private const string Model1214 = "deepseek-v4.1-flash-1214";
    private const string ModelQwen = "qwen4-max";
    private const string Model1017 = "deepseek-v4.1-flash-1017";
    private static readonly string ExpectedModelsSpec =
        $"0={Model1214},1={ModelQwen},2={Model1214},3={ModelQwen}";
    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);
    private static readonly string[] ExpectedManualFiles =
    {
        "manuals/00_core_rules_charter.md",
        "manuals/01_neolithic_and_era_evolution.md",
        "manuals/02_settlements_districts_and_economy.md",
        "manuals/03_military_movement_and_combat_commander.md",
        "manuals/04_diplomacy_grievances_and_war_support.md",
        "manuals/05_technology_civics_religion_and_wonders.md",
        "manuals/06_action_tools_and_protocol_reference.md"
    };

    public static void Register(Action<string, Action> run)
    {
        run("MR28-Gamma-1: native_arena_cli audit-run passes valid 4-seat 2-turn mock run with native tie-break (exit 0)", () =>
        {
            string root = FindRepoRoot();
            string tempRoot = CreateTempDir("mr28_gamma_valid_");
            try
            {
                string runDir = Path.Combine(tempRoot, "run_valid");
                WriteValidRun(runDir, includeWireMatches: true, includeHashChain: false);

                var (exitCode, stdout, stderr) = RunNativeAuditor(root, runDir, requireScoreboard: true);
                Assert(exitCode == 0, $"Expected exit 0 for valid run, got {exitCode}. stdout={stdout} stderr={stderr}");

                using var doc = JsonDocument.Parse(stdout);
                var r = doc.RootElement;
                Assert(r.GetProperty("schema").GetString() == "NativeArenaCli-AuditRun-v1", "Expected NativeArenaCli-AuditRun-v1 schema.");
                Assert(r.GetProperty("status").GetString() == "PASS", "Expected status=PASS.");
                Assert(r.GetProperty("zeroCallsTo1017").GetBoolean(), "Expected zeroCallsTo1017=true.");
                Assert(r.GetProperty("callsTo1017Count").GetInt32() == 0, "Expected callsTo1017Count=0.");
                Assert(r.GetProperty("llmCallCount").GetInt32() == 8, "Expected 8 LLM calls (4 seats x 2 turns).");
                Assert(r.GetProperty("wireMatchesCheckedCount").GetInt32() == 8, "Expected 8 WireMatches checks.");
                Assert(r.GetProperty("wireMatchesAllTrue").GetBoolean(), "Expected wireMatchesAllTrue=true.");
                var tc = r.GetProperty("turnCoverage");
                Assert(tc.GetProperty("markersFound").GetInt32() == 8, "Expected 8 session_complete markers.");
                var markerTurns = tc.GetProperty("completedMarkerTurnsBySeat");
                Assert(r.GetProperty("actionAudit").GetProperty("exists").GetBoolean(), "Expected actionAudit.exists=true.");
                Assert(r.GetProperty("actionAudit").GetProperty("rowCount").GetInt32() == 8, "Expected actionAudit.rowCount=8.");
                Assert(r.GetProperty("scoreboard").GetProperty("scoreboardRuleMatched").GetBoolean(), "Expected scoreboardRuleMatched=true.");
                Assert(r.GetProperty("secretLeakCount").GetInt32() == 0, "Expected zero secret leaks.");
                Assert(r.GetProperty("failures").GetArrayLength() == 0, "Expected empty failures list.");
                for (int seat = 0; seat < 4; seat++)
                {
                    string key = seat.ToString();
                    var s = r.GetProperty("perSeat").GetProperty(key);
                    Assert(s.GetProperty("calls").GetInt32() == 2, $"Expected seat {seat} calls=2.");
                    Assert(s.GetProperty("turnCount").GetInt32() == 2, $"Expected seat {seat} turnCount=2.");
                    Assert(s.GetProperty("errorCount").GetInt32() == 0, $"Expected seat {seat} errorCount=0.");
                    Assert(s.GetProperty("promptTokens").GetInt32() > 0, $"Expected seat {seat} promptTokens>0.");
                    Assert(markerTurns.GetProperty(key).GetArrayLength() == 2, $"Expected seat {seat} 2 marker turns.");
                }
            }
            finally
            {
                CleanupTempDir(tempRoot);
            }
        });

        run("MR28-Gamma-2: native_arena_cli audit-run fails closed (exit 1) on every negative control and validates hash chains", () =>
        {
            string root = FindRepoRoot();
            string tempRoot = CreateTempDir("mr28_gamma_neg_");
            try
            {
                // Valid hash-chained action_audit.jsonl must pass under --require-hash-chain.
                string chainOkDir = Path.Combine(tempRoot, "chain_ok");
                WriteValidRun(chainOkDir, includeWireMatches: true, includeHashChain: true);
                var okRes = RunNativeAuditor(root, chainOkDir, requireScoreboard: true, requireHashChain: true);
                Assert(okRes.ExitCode == 0, $"Valid hash-chained run should exit 0, got {okRes.ExitCode}: {okRes.Stdout} {okRes.Stderr}");
                using (var okDoc = JsonDocument.Parse(okRes.Stdout))
                {
                    var aa = okDoc.RootElement.GetProperty("actionAudit");
                    Assert(aa.GetProperty("hashChainValid").GetBoolean(), "Expected hashChainValid=true.");
                    Assert(aa.GetProperty("hashChainStatus").GetString() == "valid", "Expected hashChainStatus=valid.");
                }

                // Negative 1: call to 1017 model.
                AssertNegative(root, tempRoot, "neg_1017", "CALL_TO_1017", dir =>
                {
                    WriteValidRun(dir, includeWireMatches: true, includeHashChain: false);
                    MutateLlmRow(dir, 0, row =>
                    {
                        row["RequestedModel"] = Model1017;
                        row["ServedModel"] = Model1017;
                    });
                });

                // Negative 2: missing seat turn (< min-turns=2).
                AssertNegative(root, tempRoot, "neg_missing_turn", "MISSING_SEAT_TURNS", dir =>
                {
                    WriteValidRun(dir, includeWireMatches: true, includeHashChain: false);
                    var lines = File.ReadAllLines(Path.Combine(dir, "llm_calls.jsonl"), Utf8NoBom).ToList();
                    lines.RemoveAt(lines.Count - 1);
                    WriteLf(Path.Combine(dir, "llm_calls.jsonl"), string.Join("\n", lines) + "\n");
                });

                // Negative 3: wrong seat model (seat 1 assigned 1214 instead of qwen4-max).
                AssertNegative(root, tempRoot, "neg_wrong_model", "LLM_REQUESTED_MODEL_MISMATCH", dir =>
                {
                    WriteValidRun(dir, includeWireMatches: true, includeHashChain: false);
                    MutateLlmRow(dir, 1, row =>
                    {
                        row["RequestedModel"] = Model1214;
                        row["ServedModel"] = Model1214;
                    });
                });

                // Negative 4: StreamRequested=true.
                AssertNegative(root, tempRoot, "neg_stream_true", "LLM_STREAM_REQUESTED_TRUE_OR_MISSING", dir =>
                {
                    WriteValidRun(dir, includeWireMatches: true, includeHashChain: false);
                    MutateLlmRow(dir, 2, row => row["StreamRequested"] = true);
                });

                // Negative 5: SseChunkCount > 0.
                AssertNegative(root, tempRoot, "neg_sse_nonzero", "LLM_SSE_CHUNKS_NONZERO", dir =>
                {
                    WriteValidRun(dir, includeWireMatches: true, includeHashChain: false);
                    MutateLlmRow(dir, 2, row => row["SseChunkCount"] = 3);
                });

                // Negative 6: WireMatches=false.
                AssertNegative(root, tempRoot, "neg_wire_false", "LLM_WIRE_MATCH_FAILED", dir =>
                {
                    WriteValidRun(dir, includeWireMatches: true, includeHashChain: false);
                    MutateLlmRow(dir, 3, row => row["WireMatches"] = false);
                });

                // Negative 7: HttpStatusCode != 200.
                AssertNegative(root, tempRoot, "neg_http_500", "LLM_HTTP_STATUS_NOT_200", dir =>
                {
                    WriteValidRun(dir, includeWireMatches: true, includeHashChain: false);
                    MutateLlmRow(dir, 0, row => row["HttpStatusCode"] = 500);
                });

                // Negative 8: bad native_scoreboard tie-break (seat 0 ranked ahead of seat 1 at truncated fame 100).
                AssertNegative(root, tempRoot, "neg_bad_scoreboard", "SCOREBOARD_TIE_BREAK_MISMATCH", dir =>
                {
                    WriteValidRun(dir, includeWireMatches: true, includeHashChain: false);
                    WriteScoreboard(dir, new[] { 3, 0, 1, 2 }, new[] { "100.1", "100.9", "50.0", "200.5" }, witnessMatched: false);
                });

                // Negative 9: synthetic fake secret leak (constructed via concat so scanner stays clean).
                string fakeSecret = "sk-" + "st-" + "DUMMY_" + "FAKE_TEST_VALUE_0123456789";
                var leakReport = AssertNegative(root, tempRoot, "neg_secret_leak", "SECRET_LEAK_sk_st_prefix", dir =>
                {
                    WriteValidRun(dir, includeWireMatches: true, includeHashChain: false);
                    WriteLf(Path.Combine(dir, "leak_sample.log"), "auth=" + fakeSecret + "\n");
                });
                Assert(!leakReport.Contains(fakeSecret, StringComparison.Ordinal),
                    "Audit report/output must NEVER echo matched secret values.");

                // Negative 10: tampered action_audit.jsonl hash-chain.
                AssertNegative(root, tempRoot, "neg_hash_tamper", "ACTION_AUDIT_HASH_MISMATCH", dir =>
                {
                    WriteValidRun(dir, includeWireMatches: true, includeHashChain: true);
                    string auditPath = Path.Combine(dir, "action_audit.jsonl");
                    var lines = File.ReadAllLines(auditPath, Utf8NoBom);
                    var first = JsonNode.Parse(lines[0])!.AsObject();
                    first["ActionType"] = "TamperedAction";
                    lines[0] = first.ToJsonString();
                    WriteLf(auditPath, string.Join("\n", lines) + "\n");
                });
            }
            finally
            {
                CleanupTempDir(tempRoot);
            }
        });

        run("MR28-Gamma-3: Native auditor C++ and ReconcilePort.cs enforce hygiene, tie-break rule, and zero secret literals", () =>
        {
            string root = FindRepoRoot();
            string cmdPath = Path.Combine(root, "tools", "NativeArenaCli", "cmd_audit_run.cpp");
            string boardPath = Path.Combine(root, "tools", "NativeArenaCli", "audit_scoreboard_manifest.cpp");
            string reconcilePath = Path.Combine(root, "tools", "Observer", "Src", "ReconcilePort.cs");
            string cmdSrc = File.ReadAllText(cmdPath, Utf8NoBom);
            string boardSrc = File.ReadAllText(boardPath, Utf8NoBom);
            string reconcileSrc = File.ReadAllText(reconcilePath, Utf8NoBom);
            string nullCoalesceZero = "??" + " 0";
            string secretPrefix = "s" + "k-";

            foreach (var pair in new[]
                     {
                         ("cmd_audit_run.cpp", cmdSrc),
                         ("audit_scoreboard_manifest.cpp", boardSrc),
                         ("ReconcilePort.cs", reconcileSrc)
                     })
            {
                Assert(!Regex.IsMatch(pair.Item2, @"\bcatch\s*\([^)]*\)\s*\{\s*\}"),
                    $"{pair.Item1} must not silently swallow exceptions.");
                Assert(!pair.Item2.Contains(nullCoalesceZero, StringComparison.Ordinal),
                    $"{pair.Item1} must not contain null-coalescing-zero.");
                Assert(!Regex.IsMatch(pair.Item2, secretPrefix + @"[A-Za-z0-9_-]{20,}"),
                    $"{pair.Item1} must not contain hardcoded secret-like tokens.");
            }
            Assert(boardSrc.Contains("FameScoreEmpireSorter", StringComparison.Ordinal) &&
                   boardSrc.Contains("SCOREBOARD_TIE_BREAK_MISMATCH", StringComparison.Ordinal),
                "audit_scoreboard_manifest.cpp must enforce FameScoreEmpireSorter tie-break.");
            Assert(cmdSrc.Contains("audit_native_scoreboard", StringComparison.Ordinal) &&
                   cmdSrc.Contains("NativeArenaCli-AuditRun-v1", StringComparison.Ordinal),
                "cmd_audit_run.cpp must call audit_native_scoreboard and emit NativeArenaCli-AuditRun-v1.");
            Assert(reconcileSrc.Contains("VerifyNativeScoreboardOrder", StringComparison.Ordinal),
                "ReconcilePort.cs must define VerifyNativeScoreboardOrder.");
        });

        run("MR28-Gamma-4: manuals/00..06 <= 807 chars/line, Gamma files <= 800L, pure LF, no BOM, balanced braces", () =>
        {
            string root = FindRepoRoot();
            foreach (string rel in ExpectedManualFiles)
            {
                string full = Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar));
                Assert(File.Exists(full), $"Missing manual file: {rel}");
                int maxLen = File.ReadAllLines(full, Utf8NoBom).Select(l => l.Length).DefaultIfEmpty(0).Max();
                Assert(maxLen <= 807, $"{rel} has max line length {maxLen}, exceeding 807 chars.");
            }

            foreach (string rel in new[]
                     {
                         "tools/NativeArenaCli/cmd_audit_run.cpp",
                         "tools/NativeArenaCli/audit_scoreboard_manifest.cpp",
                         "src/HumankindArena.Orchestrator/Tests/MR28FourSeatAuditScriptTests.cs"
                     })
            {
                string full = Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar));
                byte[] bytes = File.ReadAllBytes(full);
                Assert(!(bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF),
                    $"{rel} must not contain a UTF-8 BOM.");
                string content = Utf8NoBom.GetString(bytes);
                Assert(!content.Contains('\r'), $"{rel} must preserve pure LF endings.");
                int lineCount = content.Split('\n').Length;
                if (content.EndsWith("\n", StringComparison.Ordinal)) lineCount--;
                Assert(lineCount <= 800, $"{rel} has {lineCount} lines, exceeding 800L cap.");
                Assert(CountChar(content, '{') == CountChar(content, '}'), $"{rel} braces must balance.");
            }
        });
    }

    private static string AssertNegative(string root, string tempRoot, string name, string expectedCode, Action<string> build)
    {
        string dir = Path.Combine(tempRoot, name);
        build(dir);
        var (exitCode, stdout, stderr) = RunNativeAuditor(root, dir, requireScoreboard: true);
        Assert(exitCode == 1, $"[{name}] Expected exit 1, got {exitCode}. stdout={stdout} stderr={stderr}");
        using var doc = JsonDocument.Parse(stdout);
        var rootEl = doc.RootElement;
        Assert(rootEl.GetProperty("status").GetString() == "FAIL", $"[{name}] Expected status=FAIL.");
        var codes = new HashSet<string>(StringComparer.Ordinal);
        foreach (var item in rootEl.GetProperty("failures").EnumerateArray())
        {
            if (item.GetProperty("code").GetString() is string code) codes.Add(code);
        }
        Assert(codes.Contains(expectedCode),
            $"[{name}] Expected failure code '{expectedCode}', observed [{string.Join(", ", codes)}].");
        return stdout + "\n" + stderr;
    }

    private static void WriteValidRun(string runDir, bool includeWireMatches, bool includeHashChain)
    {
        Directory.CreateDirectory(runDir);
        int[] turns = { 356, 357 };
        string[] models = { Model1214, ModelQwen, Model1214, ModelQwen };

        var llmLines = new List<string>();
        int seq = 0;
        foreach (int turn in turns)
        {
            for (int seat = 0; seat < 4; seat++)
            {
                seq++;
                var row = new JsonObject
                {
                    ["CallSequence"] = seq,
                    ["Turn"] = turn,
                    ["SubPhase"] = 1,
                    ["CallIndexWithinTurn"] = 1,
                    ["EmpireIndex"] = seat,
                    ["Succeeded"] = true,
                    ["HttpStatusCode"] = 200,
                    ["ErrorMessage"] = string.Empty,
                    ["RequestedModel"] = models[seat],
                    ["ServedModel"] = models[seat],
                    ["StreamRequested"] = false,
                    ["SseChunkCount"] = 0,
                    ["PromptTokens"] = 1000 + seat * 10,
                    ["CachedTokens"] = 200,
                    ["CompletionTokens"] = 150 + seat,
                    ["ReasoningTokens"] = 80,
                    ["TotalTokens"] = 1150 + seat * 11,
                    ["TotalElapsedMs"] = 1234.5 + seat,
                    ["Attempts"] = 1,
                    ["FinishReason"] = "stop",
                    ["PhaseKind"] = "Interactive"
                };
                if (includeWireMatches) row["WireMatches"] = true;
                llmLines.Add(row.ToJsonString());

                string markerDir = Path.Combine(runDir, "turns", $"turn_{turn:D4}", $"empire_{seat}");
                Directory.CreateDirectory(markerDir);
                WriteLf(Path.Combine(markerDir, "session_complete.marker"),
                    $"{{\"GameId\":\"g1\",\"LoadId\":\"l1\",\"Turn\":{turn},\"Seat\":{seat}}}\n");
            }
        }
        WriteLf(Path.Combine(runDir, "llm_calls.jsonl"), string.Join("\n", llmLines) + "\n");

        var tmLines = turns.Select(t => new JsonObject
        {
            ["Turn"] = t,
            ["Played"] = true,
            ["LlmCallCount"] = 4,
            ["TurnElapsedMs"] = 5000.0
        }.ToJsonString());
        WriteLf(Path.Combine(runDir, "turn_metrics.jsonl"), string.Join("\n", tmLines) + "\n");

        var auditLines = new List<string>();
        string prevHash = new string('0', 64);
        for (int i = 0; i < turns.Length; i++)
        {
            for (int seat = 0; seat < 4; seat++)
            {
                var row = new SortedDictionary<string, object>(StringComparer.Ordinal)
                {
                    ["ActionId"] = $"a_{turns[i]}_{seat}",
                    ["ActionType"] = "EndTurnReady",
                    ["EmpireIndex"] = seat,
                    ["OrderType"] = "OrderEndTurn",
                    ["PhaseKind"] = "BarrierRelease",
                    ["Succeeded"] = true,
                    ["Turn"] = turns[i]
                };
                if (includeHashChain)
                {
                    row["prevHash"] = prevHash;
                    string canonical = JsonSerializer.Serialize(row);
                    string hash = Convert.ToHexString(SHA256.HashData(Utf8NoBom.GetBytes(canonical))).ToLowerInvariant();
                    row["hash"] = hash;
                    prevHash = hash;
                }
                auditLines.Add(JsonSerializer.Serialize(row));
            }
        }
        WriteLf(Path.Combine(runDir, "action_audit.jsonl"), string.Join("\n", auditLines) + "\n");

        WriteScoreboard(runDir, new[] { 3, 1, 0, 2 }, new[] { "100.1", "100.9", "50.0", "200.5" }, witnessMatched: true);

        var manifest = new JsonObject
        {
            ["RunId"] = Path.GetFileName(runDir),
            ["Status"] = "Completed",
            ["TotalTurnsCompleted"] = 2,
            ["ConfirmedGameEnd"] = true,
            ["RedactedConfig"] = new JsonObject
            {
                ["DefaultModelProfile"] = new JsonObject { ["Model"] = Model1214 },
                ["EmpireModelOverrides"] = new JsonObject
                {
                    ["0"] = new JsonObject { ["Model"] = Model1214 },
                    ["1"] = new JsonObject { ["Model"] = ModelQwen },
                    ["2"] = new JsonObject { ["Model"] = Model1214 },
                    ["3"] = new JsonObject { ["Model"] = ModelQwen }
                }
            }
        };
        WriteLf(Path.Combine(runDir, "match_manifest.json"), manifest.ToJsonString() + "\n");
    }

    private static void WriteScoreboard(string runDir, int[] ranked, string[] fameDecimals, bool witnessMatched)
    {
        var rankedArr = new JsonArray(ranked.Select(s => (JsonNode)JsonValue.Create(s)!).ToArray());
        var fameArr = new JsonArray(fameDecimals.Select(f => (JsonNode)JsonNode.Parse(f)!).ToArray());
        var witness = new JsonObject
        {
            ["Schema"] = 1,
            ["Mode"] = "NativeScoreboard",
            ["NumberOfMajorEmpires"] = 4,
            ["NativeTieBreakRuleMatched"] = witnessMatched,
            ["FinalScoreboard"] = new JsonObject
            {
                ["EndGameStatus"] = "EndGame",
                ["RankedEmpireIndexes"] = rankedArr,
                ["FinalFamePerEmpireIndex"] = fameArr
            }
        };
        WriteLf(Path.Combine(runDir, "native_scoreboard.json"), witness.ToJsonString() + "\n");
    }

    private static void MutateLlmRow(string runDir, int index, Action<JsonObject> mutate)
    {
        string path = Path.Combine(runDir, "llm_calls.jsonl");
        var lines = File.ReadAllLines(path, Utf8NoBom);
        var obj = JsonNode.Parse(lines[index])!.AsObject();
        mutate(obj);
        lines[index] = obj.ToJsonString();
        WriteLf(path, string.Join("\n", lines) + "\n");
    }

    private static (int ExitCode, string Stdout, string Stderr) RunNativeAuditor(
        string root,
        string runDir,
        bool requireScoreboard,
        bool requireHashChain = false)
    {
        string exe = Path.Combine(
            root, "tools", "NativeArenaCli", "bin",
            OperatingSystem.IsWindows() ? "native_arena_cli.exe" : "native_arena_cli");
        Assert(File.Exists(exe), $"NativeArenaCli binary not found: {exe} (build via tools/NativeArenaCli/build_win.ps1).");

        var psi = new ProcessStartInfo(exe)
        {
            WorkingDirectory = root,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        psi.ArgumentList.Add("audit-run");
        psi.ArgumentList.Add(runDir);
        psi.ArgumentList.Add("--min-turns");
        psi.ArgumentList.Add("2");
        psi.ArgumentList.Add("--require-action-audit");
        psi.ArgumentList.Add("--expected-models");
        psi.ArgumentList.Add(ExpectedModelsSpec);
        if (requireScoreboard) psi.ArgumentList.Add("--require-scoreboard");
        if (requireHashChain) psi.ArgumentList.Add("--require-hash-chain");

        using var proc = Process.Start(psi);
        Assert(proc != null, "Failed launching native_arena_cli.");
        var stdoutTask = proc!.StandardOutput.ReadToEndAsync();
        var stderrTask = proc.StandardError.ReadToEndAsync();
        if (!proc.WaitForExit(30_000))
        {
            proc.Kill(entireProcessTree: true);
            throw new TimeoutException($"native_arena_cli audit-run timed out after 30s for {runDir}");
        }
        return (proc.ExitCode, stdoutTask.GetAwaiter().GetResult(), stderrTask.GetAwaiter().GetResult());
    }

    private static string CreateTempDir(string prefix)
    {
        string path = Path.Combine(Path.GetTempPath(), prefix + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(path);
        return path;
    }

    private static void CleanupTempDir(string path)
    {
        if (!Directory.Exists(path)) return;
        try { Directory.Delete(path, recursive: true); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine($"[MR28FourSeatAuditScriptTests] Temp cleanup failed for '{path}': {ex.GetType().Name}: {ex.Message}");
        }
    }

    private static void WriteLf(string path, string content) => File.WriteAllBytes(path, Utf8NoBom.GetBytes(content));

    private static int CountChar(string text, char target) => text.Count(c => c == target);

    private static string FindRepoRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "HumankindLLMArena.sln")) &&
                Directory.Exists(Path.Combine(dir.FullName, "src")))
                return dir.FullName;
        }
        throw new DirectoryNotFoundException("Could not locate HumankindLLMArena.sln from " + AppContext.BaseDirectory);
    }

    private static void Assert(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException("MR28-Gamma assertion failed: " + message);
    }
}
