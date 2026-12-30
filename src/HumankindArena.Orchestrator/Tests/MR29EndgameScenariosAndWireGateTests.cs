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
/// MR-29 Gamma verification suite:
/// - Validates both docs/mr29_scenarios/*.json (ScenarioPlan.Read + Validate, Turns == 2,
///   Seats == [0,1,2,3], Require.Count == 4, unique TimeoutSeconds [21300, 21900] != 21600,
///   zero SHA-256/timeout collisions across mr08..mr29, exact mr27 Require baselines,
///   and MaxTurns arithmetic T420 + 2 - 1 == 421 / T296 + 2 - 1 == 297).
/// - Verifies ISO C++17 native_arena_cli audit-run --require-wire-matches strict gate (exit 0 when
///   all rows carry WireMatches: true; exit 1 LLM_WIRE_MATCH_MISSING / LLM_WIRE_MATCH_FAILED).
/// - Enforces source hygiene, strict wire gate, and zero secret literals on cmd_audit_run.cpp,
///   audit_scoreboard_manifest.cpp, and ReconcilePort.cs.
/// - Enforces manuals/00..06 width cap (&lt;= 807 chars/line), Gamma files &lt;= 800L, pure LF,
///   no UTF-8 BOM, and balanced braces.
/// </summary>
public static class MR29EndgameScenariosAndWireGateTests
{
    private const string T420File = "mr29_4seat_t420_era6_endgame_2turns.json";
    private const string T296File = "mr29_4seat_t296_era5_transition_2turns.json";
    private const string T420Baseline = "mr27_411_route_13_system_archive.json";
    private const string T296Baseline = "mr27_wonders_b3_and_metric_wrap_parity.json";
    private const string T420Sha = "8b85d0f687608ddb1b2713b9521d72c074f883ad6602c01f03986d92a6dbb6d4";
    private const string T296Sha = "b6f0cab1a15af162bc9b8a87208fffc459729a7249c6a3de9087dad352b366a1";
    private const string Model1214 = "deepseek-v4.1-flash-1214";
    private const string ModelQwen = "qwen4-max";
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
        run("MR29-Gamma-1: Both docs/mr29_scenarios/*.json validate with Turns=2, Seats=[0..3], unique TimeoutSeconds [21300,21900], zero collisions across mr08..mr29", () =>
        {
            string root = FindRepoRoot();
            string mr29Dir = Path.Combine(root, "docs", "mr29_scenarios");
            Assert(Directory.Exists(mr29Dir), "docs/mr29_scenarios directory must exist.");

            string[] expected = { T296File, T420File };
            string[] actual = Directory.GetFiles(mr29Dir, "*.json")
                .Select(p => Path.GetFileName(p)!)
                .OrderBy(n => n, StringComparer.Ordinal)
                .ToArray();
            Assert(actual.SequenceEqual(expected, StringComparer.Ordinal),
                $"Unexpected files in docs/mr29_scenarios: {string.Join(", ", actual)}");

            var seenSha = new Dictionary<string, string>(StringComparer.Ordinal);
            var seenTimeouts = new HashSet<int>();
            var plans = new Dictionary<string, ScenarioPlan>(StringComparer.Ordinal);

            foreach (string file in expected)
            {
                string path = Path.Combine(mr29Dir, file);
                string sha = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path)));
                Assert(!seenSha.ContainsKey(sha), $"Duplicate SHA-256 in docs/mr29_scenarios for {file} ({sha}).");
                seenSha[sha] = file;

                using var doc = ScenarioPlan.Read(path);
                var plan = JsonSerializer.Deserialize<ScenarioPlan>(doc.RootElement.GetRawText(), ScenarioPlan.Options);
                Assert(plan != null, $"{file} deserialized to null.");
                plan!.Validate();
                Assert(plan.SeatCount == 4, $"{file} must set SeatCount=4.");
                Assert(plan.Players != null, $"{file} must declare a Players block.");
                Assert(plan.Players!.Turns == 2, $"{file} must set Players.Turns=2, got {plan.Players.Turns}.");
                Assert(plan.Players.Seats.OrderBy(s => s).SequenceEqual(new[] { 0, 1, 2, 3 }),
                    $"{file} must cover all 4 seats [0,1,2,3].");
                Assert(!plan.Players.ManualBattles, $"{file} must keep ManualBattles=false.");
                Assert(plan.AtHandoff.Count == 0, $"{file} must keep AtHandoff empty.");
                Assert(plan.Require.Count == 4, $"{file} must include Require checks for all 4 seats.");
                Assert(seenTimeouts.Add(plan.TimeoutSeconds),
                    $"{file} shares duplicate TimeoutSeconds={plan.TimeoutSeconds} within MR-29.");
                plans[file] = plan;
            }

            int[] expectedTimeouts = { 21300, 21900 };
            Assert(seenTimeouts.OrderBy(t => t).SequenceEqual(expectedTimeouts),
                $"MR-29 TimeoutSeconds must be [21300, 21900], got [{string.Join(", ", seenTimeouts.OrderBy(t => t))}].");
            Assert(!seenTimeouts.Contains(21600), "MR-29 must avoid MR-11 TimeoutSeconds=21600.");

            for (int mr = 8; mr <= 28; mr++)
            {
                string siblingDir = $"mr{mr:D2}_scenarios";
                string fullDir = Path.Combine(root, "docs", siblingDir);
                if (!Directory.Exists(fullDir)) continue;
                foreach (string path in Directory.GetFiles(fullDir, "*.json"))
                {
                    string sha = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path)));
                    Assert(!seenSha.ContainsKey(sha),
                        $"MR-29 scenario collides with {siblingDir}/{Path.GetFileName(path)} ({sha}).");
                    using var doc = JsonDocument.Parse(File.ReadAllText(path, Utf8NoBom));
                    if (doc.RootElement.TryGetProperty("TimeoutSeconds", out var ts) && ts.TryGetInt32(out int tVal))
                        Assert(!seenTimeouts.Contains(tVal),
                            $"MR-29 scenario shares TimeoutSeconds={tVal} with {siblingDir}/{Path.GetFileName(path)}.");
                }
            }

            var t420 = plans[T420File];
            AssertPin(t420, "auto-save 1819", T420Sha, 420, T420File);
            Assert(t420.TimeoutSeconds == 21300, $"{T420File} must use TimeoutSeconds=21300.");
            Assert(checked(t420.TargetTurn + t420.Players!.Turns) - 1 == 421,
                $"{T420File} must yield MaxTurns=421 for T420 + 2 - 1.");
            AssertRequireMatchesBaseline(root, T420File, T420Baseline);

            var t296 = plans[T296File];
            AssertPin(t296, "auto-save 1655", T296Sha, 296, T296File);
            Assert(t296.TimeoutSeconds == 21900, $"{T296File} must use TimeoutSeconds=21900.");
            Assert(checked(t296.TargetTurn + t296.Players!.Turns) - 1 == 297,
                $"{T296File} must yield MaxTurns=297 for T296 + 2 - 1.");
            AssertRequireMatchesBaseline(root, T296File, T296Baseline);
        });

        run("MR29-Gamma-2: native_arena_cli audit-run --require-wire-matches enforces strict WireMatches: true on every row", () =>
        {
            string root = FindRepoRoot();
            string tempRoot = CreateTempDir("mr29_gamma_wire_");
            try
            {
                // Positive: all 8 rows carry WireMatches: true -> exit 0.
                string okDir = Path.Combine(tempRoot, "wire_ok");
                WriteValidRun(okDir, includeWireMatches: true);
                var okRes = RunNativeAuditor(root, okDir, requireWireMatches: true);
                Assert(okRes.ExitCode == 0,
                    $"Expected exit 0 with WireMatches=true, got {okRes.ExitCode}. stdout={okRes.Stdout} stderr={okRes.Stderr}");
                using (var doc = JsonDocument.Parse(okRes.Stdout))
                {
                    var r = doc.RootElement;
                    Assert(r.GetProperty("status").GetString() == "PASS", "Expected status=PASS.");
                    Assert(r.GetProperty("wireMatchesRequired").GetBoolean(), "Expected wireMatchesRequired=true.");
                    Assert(r.GetProperty("wireMatchesCheckedCount").GetInt32() == 8, "Expected 8 WireMatches checks.");
                    Assert(r.GetProperty("wireMatchesAllTrue").GetBoolean(), "Expected wireMatchesAllTrue=true.");
                    Assert(r.GetProperty("failures").GetArrayLength() == 0, "Expected empty failures list.");
                }

                // Backwards-compatibility: without --require-wire-matches, absent WireMatches still exits 0.
                string compatDir = Path.Combine(tempRoot, "wire_compat");
                WriteValidRun(compatDir, includeWireMatches: false);
                var compatRes = RunNativeAuditor(root, compatDir, requireWireMatches: false);
                Assert(compatRes.ExitCode == 0,
                    $"Expected backwards-compatible exit 0 without --require-wire-matches, got {compatRes.ExitCode}.");
                using (var doc = JsonDocument.Parse(compatRes.Stdout))
                {
                    var r = doc.RootElement;
                    Assert(!r.GetProperty("wireMatchesRequired").GetBoolean(), "Expected wireMatchesRequired=false.");
                    Assert(r.GetProperty("wireMatchesAllTrue").ValueKind == JsonValueKind.Null,
                        "Expected wireMatchesAllTrue=null when optional and absent.");
                }

                // Negative 1: WireMatches absent on all rows -> LLM_WIRE_MATCH_MISSING.
                AssertNegative(root, tempRoot, "neg_all_missing", "LLM_WIRE_MATCH_MISSING", expectWireAllTrueFalse: true,
                    dir => WriteValidRun(dir, includeWireMatches: false));

                // Negative 2: WireMatches omitted on a single row -> LLM_WIRE_MATCH_MISSING.
                AssertNegative(root, tempRoot, "neg_one_missing", "LLM_WIRE_MATCH_MISSING", expectWireAllTrueFalse: true, dir =>
                {
                    WriteValidRun(dir, includeWireMatches: true);
                    MutateLlmRow(dir, 5, row => row.Remove("WireMatches"));
                });

                // Negative 3: only camelCase wireMatches: true without PascalCase WireMatches -> LLM_WIRE_MATCH_MISSING.
                AssertNegative(root, tempRoot, "neg_camel_only", "LLM_WIRE_MATCH_MISSING", expectWireAllTrueFalse: true, dir =>
                {
                    WriteValidRun(dir, includeWireMatches: true);
                    MutateLlmRow(dir, 2, row =>
                    {
                        row.Remove("WireMatches");
                        row["wireMatches"] = true;
                    });
                });

                // Negative 4: any row has WireMatches: false -> LLM_WIRE_MATCH_FAILED.
                AssertNegative(root, tempRoot, "neg_wire_false", "LLM_WIRE_MATCH_FAILED", expectWireAllTrueFalse: true, dir =>
                {
                    WriteValidRun(dir, includeWireMatches: true);
                    MutateLlmRow(dir, 3, row => row["WireMatches"] = false);
                });

                // Negative 5: truthy non-bool WireMatches: 1 -> LLM_WIRE_MATCH_FAILED.
                AssertNegative(root, tempRoot, "neg_wire_int_one", "LLM_WIRE_MATCH_FAILED", expectWireAllTrueFalse: true, dir =>
                {
                    WriteValidRun(dir, includeWireMatches: true);
                    MutateLlmRow(dir, 7, row => row["WireMatches"] = 1);
                });
            }
            finally
            {
                CleanupTempDir(tempRoot);
            }
        });

        run("MR29-Gamma-3: Native auditor C++ and ReconcilePort.cs enforce hygiene, strict wire gate, and zero secret literals", () =>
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
            Assert(cmdSrc.Contains("--require-wire-matches", StringComparison.Ordinal) &&
                   cmdSrc.Contains("LLM_WIRE_MATCH_MISSING", StringComparison.Ordinal) &&
                   cmdSrc.Contains("LLM_WIRE_MATCH_FAILED", StringComparison.Ordinal) &&
                   cmdSrc.Contains("!wn->is_bool() || !wn->bool_val", StringComparison.Ordinal) &&
                   cmdSrc.Contains("opts.require_wire_matches && !has_pascal_wire", StringComparison.Ordinal),
                "cmd_audit_run.cpp must enforce strict --require-wire-matches checking.");
            Assert(boardSrc.Contains("FameScoreEmpireSorter", StringComparison.Ordinal) &&
                   reconcileSrc.Contains("VerifyNativeScoreboardOrder", StringComparison.Ordinal),
                "audit_scoreboard_manifest.cpp and ReconcilePort.cs must preserve native tie-break verification.");
        });

        run("MR29-Gamma-4: manuals/00..06 <= 807 chars/line, Gamma files <= 800L, pure LF, no BOM, balanced braces", () =>
        {
            string root = FindRepoRoot();
            foreach (string rel in ExpectedManualFiles)
            {
                string full = Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar));
                Assert(File.Exists(full), $"Missing manual file: {rel}");
                int maxLen = File.ReadAllLines(full, Utf8NoBom).Select(l => l.Length).DefaultIfEmpty(0).Max();
                Assert(maxLen <= 807, $"{rel} has max line length {maxLen}, exceeding 807 chars.");
            }

            string[] gammaFiles =
            {
                $"docs/mr29_scenarios/{T420File}",
                $"docs/mr29_scenarios/{T296File}",
                "tools/NativeArenaCli/cmd_audit_run.cpp",
                "tools/NativeArenaCli/audit_scoreboard_manifest.cpp",
                "src/HumankindArena.Orchestrator/Tests/MR29EndgameScenariosAndWireGateTests.cs"
            };
            foreach (string rel in gammaFiles)
            {
                string full = Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar));
                Assert(File.Exists(full), $"Missing Gamma file: {rel}");
                byte[] bytes = File.ReadAllBytes(full);
                bool hasBom = bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF;
                Assert(!hasBom, $"{rel} must not contain a UTF-8 BOM.");
                Assert(!bytes.Contains((byte)'\r'), $"{rel} must preserve pure LF endings.");
                string content = Utf8NoBom.GetString(bytes);
                int lineCount = content.Split('\n').Length;
                if (content.EndsWith("\n", StringComparison.Ordinal)) lineCount--;
                Assert(lineCount <= 800, $"{rel} has {lineCount} lines, exceeding 800L cap.");
                Assert(CountChar(content, '{') == CountChar(content, '}'), $"{rel} braces must balance.");
            }
        });
    }

    private static void AssertPin(ScenarioPlan plan, string title, string sha, int turn, string name)
    {
        Assert(plan.SourceTitle == title &&
               plan.SourceFile != null &&
               plan.SourceFile.EndsWith("/" + title + ".ctr", StringComparison.Ordinal) &&
               string.Equals(plan.SourceSha256, sha, StringComparison.OrdinalIgnoreCase) &&
               plan.SourceTurn == turn && plan.TargetTurn == turn && plan.SeatCount == 4,
            $"{name} must pin exact {title} (T{turn}) hash and 4-seat contract.");
    }

    private static void AssertRequireMatchesBaseline(string root, string mr29File, string mr27File)
    {
        var mr29Node = JsonNode.Parse(File.ReadAllText(Path.Combine(root, "docs", "mr29_scenarios", mr29File), Utf8NoBom));
        var mr27Node = JsonNode.Parse(File.ReadAllText(Path.Combine(root, "docs", "mr27_scenarios", mr27File), Utf8NoBom));
        Assert(mr29Node != null && mr27Node != null, $"Failed parsing {mr29File} or baseline {mr27File}.");
        var mr29Req = mr29Node!["Require"];
        var mr27Req = mr27Node!["Require"];
        Assert(JsonNode.DeepEquals(mr29Req, mr27Req),
            $"{mr29File} Require baseline drifted from docs/mr27_scenarios/{mr27File}.");
    }

    private static void AssertNegative(
        string root,
        string tempRoot,
        string name,
        string expectedCode,
        bool expectWireAllTrueFalse,
        Action<string> build)
    {
        string dir = Path.Combine(tempRoot, name);
        build(dir);
        var (exitCode, stdout, stderr) = RunNativeAuditor(root, dir, requireWireMatches: true);
        Assert(exitCode == 1, $"[{name}] Expected exit 1, got {exitCode}. stdout={stdout} stderr={stderr}");
        using var doc = JsonDocument.Parse(stdout);
        var r = doc.RootElement;
        Assert(r.GetProperty("status").GetString() == "FAIL", $"[{name}] Expected status=FAIL.");
        Assert(r.GetProperty("wireMatchesRequired").GetBoolean(), $"[{name}] Expected wireMatchesRequired=true.");
        if (expectWireAllTrueFalse)
        {
            Assert(r.GetProperty("wireMatchesAllTrue").ValueKind == JsonValueKind.False,
                $"[{name}] Expected wireMatchesAllTrue=false.");
        }
        var codes = new HashSet<string>(StringComparer.Ordinal);
        foreach (var item in r.GetProperty("failures").EnumerateArray())
        {
            if (item.GetProperty("code").GetString() is string code) codes.Add(code);
        }
        Assert(codes.Contains(expectedCode),
            $"[{name}] Expected failure code '{expectedCode}', observed [{string.Join(", ", codes)}].");
    }

    private static void WriteValidRun(string runDir, bool includeWireMatches)
    {
        Directory.CreateDirectory(runDir);
        int[] turns = { 420, 421 };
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
                    ["PromptTokens"] = 1200 + seat * 10,
                    ["CachedTokens"] = 240,
                    ["CompletionTokens"] = 180 + seat,
                    ["ReasoningTokens"] = 90,
                    ["TotalTokens"] = 1380 + seat * 11,
                    ["TotalElapsedMs"] = 1450.5 + seat,
                    ["Attempts"] = 1,
                    ["FinishReason"] = "stop",
                    ["PhaseKind"] = "Interactive"
                };
                if (includeWireMatches) row["WireMatches"] = true;
                llmLines.Add(row.ToJsonString());

                string markerDir = Path.Combine(runDir, "turns", $"turn_{turn:D4}", $"empire_{seat}");
                Directory.CreateDirectory(markerDir);
                WriteLf(Path.Combine(markerDir, "session_complete.marker"),
                    $"{{\"GameId\":\"g29\",\"LoadId\":\"l29\",\"Turn\":{turn},\"Seat\":{seat}}}\n");
            }
        }
        WriteLf(Path.Combine(runDir, "llm_calls.jsonl"), string.Join("\n", llmLines) + "\n");

        var tmLines = turns.Select(t => new JsonObject
        {
            ["Turn"] = t,
            ["Played"] = true,
            ["LlmCallCount"] = 4,
            ["TurnElapsedMs"] = 5200.0
        }.ToJsonString());
        WriteLf(Path.Combine(runDir, "turn_metrics.jsonl"), string.Join("\n", tmLines) + "\n");

        var auditLines = new List<string>();
        foreach (int turn in turns)
        {
            for (int seat = 0; seat < 4; seat++)
            {
                var row = new JsonObject
                {
                    ["ActionId"] = $"a_{turn}_{seat}",
                    ["ActionType"] = "EndTurnReady",
                    ["EmpireIndex"] = seat,
                    ["OrderType"] = "OrderEndTurn",
                    ["PhaseKind"] = "BarrierRelease",
                    ["Succeeded"] = true,
                    ["Turn"] = turn
                };
                auditLines.Add(row.ToJsonString());
            }
        }
        WriteLf(Path.Combine(runDir, "action_audit.jsonl"), string.Join("\n", auditLines) + "\n");

        var manifest = new JsonObject
        {
            ["RunId"] = Path.GetFileName(runDir),
            ["Status"] = "Completed",
            ["TotalTurnsCompleted"] = 2,
            ["ConfirmedGameEnd"] = false,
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
        bool requireWireMatches)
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
        if (requireWireMatches) psi.ArgumentList.Add("--require-wire-matches");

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
            Console.Error.WriteLine($"[MR29EndgameScenariosAndWireGateTests] Temp cleanup failed for '{path}': {ex.GetType().Name}: {ex.Message}");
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
        if (!condition) throw new InvalidOperationException("MR29-Gamma assertion failed: " + message);
    }
}
