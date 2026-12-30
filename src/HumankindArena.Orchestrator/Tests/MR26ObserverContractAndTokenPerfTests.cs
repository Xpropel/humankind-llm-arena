using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using HumankindArena.CliHost;
using HumankindArena.Orchestrator.Llm;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

/// <summary>
/// MR-26 Gamma verification suite:
/// - Zero-drift EstimateTokenWeight refactor in ToolOutputContinuationCompactor.EstimateContinuationTokens
///   and ContinuationPromptBudget.EstimateTokens (no StringBuilder allocation, exact token parity vs legacy).
/// - Observer ExportWatchValidators.cs W3 contract fix (optional tieBreakAuditBadge allow/reject semantics, zero empty catches).
/// - Exact 4 docs/mr26_scenarios/*.json specs (ScenarioPlan.Read + Validate, unique TimeoutSeconds &amp; SHA-256).
/// - manuals/00..06 line-width cap (&lt;= 807 chars/line) and modified file line-count caps (&lt;= 970L).
/// </summary>
public static class MR26ObserverContractAndTokenPerfTests
{
    public static void Register(Action<string, Action> run)
    {
        run("MR26-Gamma-1: EstimateContinuationTokens & ContinuationPromptBudget.EstimateTokens match legacy formula with zero StringBuilder", () =>
        {
            string root = FindRepoRoot();

            // (a) Direct single-string parity for ManualRepository.EstimateTokenWeight / EstimateTokens.
            string?[] samples =
            {
                null,
                "",
                "plain ASCII text 12345!\nline two",
                "你好世界，欢迎来到人类文明。",
                "\u4DFF\u4E00\u9FFF\uA000",
                "mix 中文 + English + {\"k\":\"值\"}\n" + new string('汉', 50) + new string('A', 77)
            };
            foreach (string? s in samples)
            {
                double expectedW = LegacyEstimateWeight(s);
                double actualW = ManualRepository.EstimateTokenWeight(s);
                Assert(actualW == expectedW,
                    $"EstimateTokenWeight drift on len={s?.Length ?? -1}: expected {expectedW:R}, got {actualW:R}.");
                Assert(ManualRepository.EstimateTokens(s) == (int)Math.Ceiling(expectedW),
                    $"EstimateTokens ceiling mismatch on len={s?.Length ?? -1}.");
            }

            // (b) Reflective invocation of both private estimators on multi-message CJK + ASCII + reasoning + tool-call fixtures.
            var compactorEst = typeof(ToolOutputContinuationCompactor).GetMethod(
                "EstimateContinuationTokens",
                BindingFlags.NonPublic | BindingFlags.Static);
            Assert(compactorEst != null, "ToolOutputContinuationCompactor.EstimateContinuationTokens not found.");

            var enricherEst = typeof(ContinuationPromptBudget).GetMethod(
                "EstimateTokens",
                BindingFlags.NonPublic | BindingFlags.Static);
            Assert(enricherEst != null, "ContinuationPromptBudget.EstimateTokens not found.");

            var fixtures = BuildTokenFixtures();
            foreach (var (name, msgs) in fixtures)
            {
                int legacyTokens = LegacyEstimateMessages(msgs, out double legacyWeight);
                double splitWeight = SplitEstimateMessagesWeight(msgs);
                double delta = Math.Abs(splitWeight - legacyWeight);
                double tol = Math.Max(1e-8, 1e-11 * Math.Max(1.0, Math.Abs(legacyWeight)));
                Assert(delta <= tol,
                    $"Raw double weight drift on fixture '{name}' exceeded {tol:E3}: legacy={legacyWeight:R}, split={splitWeight:R}, delta={delta:E3}.");
                Assert((int)Math.Ceiling(splitWeight) == legacyTokens,
                    $"Ceiling mismatch between legacy and split weight on fixture '{name}': legacy={legacyTokens}, split={(int)Math.Ceiling(splitWeight)}.");

                int actualCompactor = (int)compactorEst!.Invoke(null, new object[] { msgs })!;
                int actualEnricher = (int)enricherEst!.Invoke(null, new object[] { msgs })!;
                Assert(actualCompactor == legacyTokens,
                    $"EstimateContinuationTokens mismatch on '{name}': expected {legacyTokens}, got {actualCompactor}.");
                Assert(actualEnricher == legacyTokens,
                    $"ContinuationPromptBudget.EstimateTokens mismatch on '{name}': expected {legacyTokens}, got {actualEnricher}.");
            }

            // (c) Source guard: zero StringBuilder allocation and zero whole-buffer EstimateTokens call in either method.
            string compactorSrc = ReadRepo(root, "src/HumankindArena.Orchestrator/Llm/ToolOutputContinuationCompactor.cs");
            string enricherSrc = ReadRepo(root, "src/HumankindArena.Orchestrator/Tools/WonderPlacementEnricher.Execution.cs");
            string compactorBody = ExtractMethodBody(compactorSrc, "private static int EstimateContinuationTokens(List<LlmChatMessage> messages)");
            string enricherBody = ExtractMethodBody(enricherSrc, "private static int EstimateTokens(List<LlmChatMessage> messages)");

            foreach (var (label, body) in new[]
                     {
                         ("ToolOutputContinuationCompactor.EstimateContinuationTokens", compactorBody),
                         ("ContinuationPromptBudget.EstimateTokens", enricherBody)
                     })
            {
                Assert(!body.Contains("StringBuilder", StringComparison.Ordinal),
                    $"{label} must not allocate or reference StringBuilder.");
                Assert(!body.Contains("ManualRepository.EstimateTokens(", StringComparison.Ordinal),
                    $"{label} must call ManualRepository.AddTokenCounts, not EstimateTokens.");
                Assert(body.Contains("ManualRepository.AddTokenCounts(", StringComparison.Ordinal),
                    $"{label} must accumulate via ManualRepository.AddTokenCounts.");
                Assert(body.Contains("ManualRepository.CeilingFromCounts(", StringComparison.Ordinal),
                    $"{label} must apply ManualRepository.CeilingFromCounts once at the end.");
            }
        });

        run("MR26-Gamma-2: ExportWatchValidators.cs W3 allows optional tieBreakAuditBadge with strict fail-closed validation", () =>
        {
            string root = FindRepoRoot();
            string observerDll = FindObserverDll(root);
            var (exit, stdout, stderr) = RunObserver(observerDll, "--self-test");
            Assert(exit == 0, $"Observer --self-test failed (exit {exit}): {stderr} {stdout}");
            Assert(stdout.Contains("OBSERVER SELF-TEST SUMMARY:", StringComparison.Ordinal) &&
                   stdout.Contains("0 failed", StringComparison.Ordinal),
                $"Expected Observer --self-test summary with 0 failed:\n{stdout}");

            string src = ReadRepo(root, "tools/Observer/Src/ExportWatchValidators.cs");
            Assert(src.Contains("TieBreakAuditBadges", StringComparison.Ordinal),
                "ExportWatchValidators.cs must define TieBreakAuditBadges.");
            Assert(src.Contains("\"truncated-tie-order-differs-from-decimal\"", StringComparison.Ordinal) &&
                   src.Contains("\"native-order-differs-from-truncated-tie-rule\"", StringComparison.Ordinal),
                "ExportWatchValidators.cs must allowlist both WatchPodium tieBreakAuditBadge values.");
            Assert(src.Contains("keys.Contains(\"turn\") && keys.Contains(\"standings\")", StringComparison.Ordinal) &&
                   src.Contains("keys.All(k => k == \"turn\" || k == \"standings\" || k == \"tieBreakAuditBadge\")", StringComparison.Ordinal),
                "ExportWatchValidators.cs must accept optional tieBreakAuditBadge while keeping turn/standings required and rejecting extra keys.");
            Assert(src.Contains("ObserverJson.IsStr(badgeNode, out string badge) && TieBreakAuditBadges.Contains(badge)", StringComparison.Ordinal),
                "ExportWatchValidators.cs must strictly validate badge exact string type and allowlist membership.");

            string obsSrcDir = Path.Combine(root, "tools", "Observer", "Src");
            var emptyCatchRx = new Regex(@"catch\s*(?:\([^)]*\))?\s*\{\s*\}", RegexOptions.CultureInvariant);
            foreach (string csPath in Directory.GetFiles(obsSrcDir, "*.cs").OrderBy(p => p, StringComparer.Ordinal))
            {
                string text = File.ReadAllText(csPath, Encoding.UTF8);
                Assert(!emptyCatchRx.IsMatch(text),
                    $"{Path.GetFileName(csPath)} must not contain empty catch blocks.");
                Assert(!text.Contains("reason=\"none\"", StringComparison.OrdinalIgnoreCase) &&
                       !text.Contains("Reason = \"none\"", StringComparison.OrdinalIgnoreCase),
                    $"{Path.GetFileName(csPath)} must not swallow errors with reason=none.");
            }
        });

        run("MR26-Gamma-3: 4 strict unique docs/mr26_scenarios/*.json specs across mr08..mr26", () =>
        {
            string root = FindRepoRoot();
            string mr26Dir = Path.Combine(root, "docs", "mr26_scenarios");
            string[] expected =
            {
                "mr26_estimate_tokens_zero_drift_perf.json",
                "mr26_export_watch_tiebreak_badge_contract.json",
                "mr26_overlay_era6_stars_and_action_labels.json",
                "mr26_watch_lategame_nuclear_and_tiebreak.json"
            };
            Assert(Directory.Exists(mr26Dir), "docs/mr26_scenarios directory must exist.");
            string[] actual = Directory.GetFiles(mr26Dir, "*.json")
                .Select(p => Path.GetFileName(p)!)
                .OrderBy(n => n, StringComparer.Ordinal)
                .ToArray();
            Assert(actual.SequenceEqual(expected, StringComparer.Ordinal),
                $"Unexpected files in docs/mr26_scenarios: {string.Join(", ", actual)}");

            var seenSha = new Dictionary<string, string>(StringComparer.Ordinal);
            var seenTimeouts = new HashSet<int>();
            var plans = new Dictionary<string, ScenarioPlan>(StringComparer.Ordinal);

            foreach (string file in expected)
            {
                string path = Path.Combine(mr26Dir, file);
                string sha = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path)));
                Assert(!seenSha.ContainsKey(sha), $"Duplicate SHA-256 in docs/mr26_scenarios for {file} ({sha}).");
                seenSha[sha] = file;

                using var doc = ScenarioPlan.Read(path);
                var plan = JsonSerializer.Deserialize<ScenarioPlan>(doc.RootElement.GetRawText(), ScenarioPlan.Options);
                Assert(plan != null, $"{file} deserialized to null.");
                plan!.Validate();
                Assert(plan.Require.Count == 4, $"{file} must specify verification criteria for all 4 seats.");
                Assert(seenTimeouts.Add(plan.TimeoutSeconds),
                    $"{file} shares duplicate TimeoutSeconds={plan.TimeoutSeconds} within MR-26.");
                plans[file] = plan;
            }

            int[] expectedTimeouts = { 18300, 18600, 18900, 19200 };
            Assert(seenTimeouts.OrderBy(t => t).SequenceEqual(expectedTimeouts),
                $"MR-26 TimeoutSeconds must be [18300, 18600, 18900, 19200], got [{string.Join(", ", seenTimeouts.OrderBy(t => t))}].");

            for (int mr = 8; mr <= 25; mr++)
            {
                string siblingDir = $"mr{mr:D2}_scenarios";
                string fullDir = Path.Combine(root, "docs", siblingDir);
                if (!Directory.Exists(fullDir)) continue;
                foreach (string path in Directory.GetFiles(fullDir, "*.json"))
                {
                    string sha = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path)));
                    Assert(!seenSha.ContainsKey(sha),
                        $"MR-26 scenario collides with {siblingDir}/{Path.GetFileName(path)} ({sha}).");
                    using var doc = JsonDocument.Parse(File.ReadAllText(path, Encoding.UTF8));
                    if (doc.RootElement.TryGetProperty("TimeoutSeconds", out var ts) && ts.TryGetInt32(out int tVal))
                        Assert(!seenTimeouts.Contains(tVal),
                            $"MR-26 scenario shares TimeoutSeconds={tVal} with {siblingDir}/{Path.GetFileName(path)}.");
                }
            }

            const string t420Sha = "8b85d0f687608ddb1b2713b9521d72c074f883ad6602c01f03986d92a6dbb6d4";
            const string t356Sha = "e4fceba8a6d6df81fbea5b68bbc77b88705c8fc0bf7d1f8cefa8597d8b53804c";
            const string t296Sha = "b6f0cab1a15af162bc9b8a87208fffc459729a7249c6a3de9087dad352b366a1";
            const string t202Sha = "25875d78dc24d67608f6fee3349eaad4f1d2ffc5c198e271e7365791689024c7";

            AssertPin(plans["mr26_watch_lategame_nuclear_and_tiebreak.json"], "auto-save 1819", t420Sha, 420, "mr26_watch_lategame_nuclear_and_tiebreak.json");
            AssertPin(plans["mr26_export_watch_tiebreak_badge_contract.json"], "auto-save 1829", t356Sha, 356, "mr26_export_watch_tiebreak_badge_contract.json");
            AssertPin(plans["mr26_overlay_era6_stars_and_action_labels.json"], "auto-save 1655", t296Sha, 296, "mr26_overlay_era6_stars_and_action_labels.json");
            AssertPin(plans["mr26_estimate_tokens_zero_drift_perf.json"], "auto-save 1561", t202Sha, 202, "mr26_estimate_tokens_zero_drift_perf.json");
        });

        run("MR26-Gamma-4: manuals/00..06 stay <= 807 chars/line and Gamma target C# files stay <= 970L", () =>
        {
            string root = FindRepoRoot();
            string manualsDir = Path.Combine(root, "manuals");
            string[] manuals = Enumerable.Range(0, 7)
                .SelectMany(i => Directory.GetFiles(manualsDir, $"0{i}_*.md"))
                .OrderBy(p => Path.GetFileName(p), StringComparer.Ordinal)
                .ToArray();
            Assert(manuals.Length == 7, $"Expected 7 canonical manuals (00..06), found {manuals.Length}.");
            foreach (string manual in manuals)
            {
                string[] lines = File.ReadAllText(manual, Encoding.UTF8).Split('\n');
                for (int i = 0; i < lines.Length; i++)
                {
                    int len = lines[i].TrimEnd('\r').Length;
                    Assert(len <= 807,
                        $"{Path.GetFileName(manual)}:{i + 1} has {len} chars, exceeding the 807-char cap.");
                }
            }

            foreach (string rel in new[]
                     {
                         "src/HumankindArena.Orchestrator/Llm/ToolOutputContinuationCompactor.cs",
                         "src/HumankindArena.Orchestrator/Tools/WonderPlacementEnricher.Execution.cs",
                         "src/HumankindArena.Orchestrator/Tests/MR26ObserverContractAndTokenPerfTests.cs"
                     })
            {
                int lines = File.ReadAllLines(Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar)), Encoding.UTF8).Length;
                Assert(lines <= 970, $"{rel} has {lines} lines, exceeding the 970-line MR-26 cap.");
            }
        });
    }

    private static List<(string Name, List<LlmChatMessage> Messages)> BuildTokenFixtures()
    {
        var large = new List<LlmChatMessage>
        {
            new() { Role = "system", Content = "sys" },
            new() { Role = "user", Content = "turn 1" }
        };
        for (int i = 0; i < 6; i++)
        {
            large.Add(new LlmChatMessage
            {
                Role = "assistant",
                Content = $"第{i}轮行动计划 step {i}",
                ReasoningContent = $"[R{i}] 思考：" + new string('策', 5_000) + new string('x', 5_000),
                ToolCalls = new List<LlmToolCall>
                {
                    new() { Id = $"id_{i}", Name = "view_panel", ArgumentsJson = "{\"tab\":\"cities\",\"note\":\"备注\"}" }
                }
            });
            large.Add(new LlmChatMessage
            {
                Role = "tool",
                ToolCallId = $"id_{i}",
                Name = "view_panel",
                Content = $"## Panel {i}\n" + new string('城', 2_000) + new string('P', 8_000)
            });
        }

        return new List<(string, List<LlmChatMessage>)>
        {
            ("empty", new List<LlmChatMessage>()),
            ("header-only", new List<LlmChatMessage>
            {
                new() { Role = "system", Content = "ignored system prompt 中文" },
                new() { Role = "user", Content = "ignored round-1 user prompt" }
            }),
            ("mixed-cjk-ascii-reasoning-tools", new List<LlmChatMessage>
            {
                new() { Role = "system", Content = "sys" },
                new() { Role = "user", Content = "turn 1" },
                new()
                {
                    Role = "assistant",
                    Content = "规划阶段：进攻城邦并保护首都",
                    ReasoningContent = "先分析地形、补给、外交关系与时代星数。Step 1: check city queue.",
                    ToolCalls = new List<LlmToolCall>
                    {
                        new() { Id = "ignored-id-1", Name = "view_panel", ArgumentsJson = "{\"tab\":\"cities\",\"filter\":\"中文\"}" },
                        new() { Id = "ignored-id-2", Name = "", ArgumentsJson = null! }
                    }
                },
                new()
                {
                    Role = "tool",
                    ToolCallId = "ignored-id-1",
                    Name = "view_panel",
                    Content = "## Cities\n首都(人口12) - 工业+45 科技+32\nCity Two: Food +18"
                },
                new()
                {
                    Role = "assistant",
                    Content = null!,
                    ReasoningContent = "继续思考 " + new string('战', 120) + " ABCDEFGH",
                    ToolCalls = null
                }
            }),
            ("exact-cjk-boundaries", new List<LlmChatMessage>
            {
                new() { Role = "system", Content = "s" },
                new() { Role = "user", Content = "u" },
                new() { Role = "assistant", Content = new string('中', 10), ReasoningContent = new string('文', 20) },
                new() { Role = "tool", Content = new string('一', 100) + "abcd" }
            }),
            ("null-slots", new List<LlmChatMessage>
            {
                new() { Role = "system", Content = "s" },
                new() { Role = "user", Content = "u" },
                null!,
                new()
                {
                    Role = "assistant",
                    Content = "ok",
                    ToolCalls = new List<LlmToolCall>
                    {
                        null!,
                        new() { Id = "c1", Name = "end_turn", ArgumentsJson = "{}" }
                    }
                }
            }),
            ("large-120k-mixed", large)
        };
    }

    private static double LegacyEstimateWeight(string? text)
    {
        if (string.IsNullOrEmpty(text)) return 0;
        long cjk = 0L;
        long nonCjk = 0L;
        foreach (char ch in text)
        {
            if (ch >= 0x4E00 && ch <= 0x9FFF)
                cjk++;
            else
                nonCjk++;
        }
        return (cjk * 21L + nonCjk * 10L) / 30.0;
    }

    private static int LegacyEstimateMessages(List<LlmChatMessage> messages, out double weight)
    {
        var sb = new StringBuilder();
        for (int i = 2; i < messages.Count; i++)
        {
            var m = messages[i];
            if (m == null) continue;
            if (!string.IsNullOrEmpty(m.Role)) sb.Append(m.Role).Append('\n');
            if (!string.IsNullOrEmpty(m.Content)) sb.Append(m.Content).Append('\n');
            if (!string.IsNullOrEmpty(m.ReasoningContent)) sb.Append(m.ReasoningContent).Append('\n');
            if (m.ToolCalls != null)
            {
                foreach (var call in m.ToolCalls)
                {
                    if (call == null) continue;
                    if (!string.IsNullOrEmpty(call.Name)) sb.Append(call.Name).Append('\n');
                    if (!string.IsNullOrEmpty(call.ArgumentsJson)) sb.Append(call.ArgumentsJson).Append('\n');
                }
            }
        }
        string joined = sb.ToString();
        weight = LegacyEstimateWeight(joined);
        return ManualRepository.EstimateTokens(joined);
    }

    private static double SplitEstimateMessagesWeight(List<LlmChatMessage> messages)
    {
        long cjk = 0L;
        long nonCjk = 0L;
        for (int i = 2; i < messages.Count; i++)
        {
            var m = messages[i];
            if (m == null) continue;
            if (!string.IsNullOrEmpty(m.Role)) { ManualRepository.AddTokenCounts(m.Role, ref cjk, ref nonCjk); nonCjk++; }
            if (!string.IsNullOrEmpty(m.Content)) { ManualRepository.AddTokenCounts(m.Content, ref cjk, ref nonCjk); nonCjk++; }
            if (!string.IsNullOrEmpty(m.ReasoningContent)) { ManualRepository.AddTokenCounts(m.ReasoningContent, ref cjk, ref nonCjk); nonCjk++; }
            if (m.ToolCalls != null)
            {
                foreach (var call in m.ToolCalls)
                {
                    if (call == null) continue;
                    if (!string.IsNullOrEmpty(call.Name)) { ManualRepository.AddTokenCounts(call.Name, ref cjk, ref nonCjk); nonCjk++; }
                    if (!string.IsNullOrEmpty(call.ArgumentsJson)) { ManualRepository.AddTokenCounts(call.ArgumentsJson, ref cjk, ref nonCjk); nonCjk++; }
                }
            }
        }
        return (cjk * ManualRepository.CjkWeightNumerator + nonCjk * ManualRepository.NonCjkWeightNumerator) / (double)ManualRepository.WeightDenominator;
    }

    private static string ExtractMethodBody(string source, string signature)
    {
        int sigIdx = source.IndexOf(signature, StringComparison.Ordinal);
        Assert(sigIdx >= 0, $"Method signature not found: {signature}");
        int openIdx = source.IndexOf('{', sigIdx);
        Assert(openIdx > sigIdx, $"Opening brace not found for: {signature}");
        int depth = 0;
        for (int i = openIdx; i < source.Length; i++)
        {
            if (source[i] == '{') depth++;
            else if (source[i] == '}')
            {
                depth--;
                if (depth == 0)
                    return source[openIdx..(i + 1)];
            }
        }
        throw new InvalidOperationException("Unbalanced braces in method: " + signature);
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

    private static string ReadRepo(string root, string rel) =>
        File.ReadAllText(Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar)), Encoding.UTF8);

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

    private static string FindObserverDll(string root)
    {
        string rel = Path.Combine(root, "tools", "Observer", "bin", "Release", "net8.0", "HumankindArena.Observer.dll");
        if (File.Exists(rel)) return rel;
        string dbg = Path.Combine(root, "tools", "Observer", "bin", "Debug", "net8.0", "HumankindArena.Observer.dll");
        if (File.Exists(dbg)) return dbg;
        throw new FileNotFoundException($"HumankindArena.Observer.dll not found at {rel} or {dbg}.");
    }

    private static (int ExitCode, string StdOut, string StdErr) RunObserver(string observerDll, params string[] args)
    {
        var psi = new ProcessStartInfo("dotnet")
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false
        };
        psi.ArgumentList.Add(observerDll);
        foreach (string a in args) psi.ArgumentList.Add(a);
        using var proc = Process.Start(psi)
            ?? throw new InvalidOperationException("Failed to start dotnet for HumankindArena.Observer.dll.");
        var stdoutTask = proc.StandardOutput.ReadToEndAsync();
        var stderrTask = proc.StandardError.ReadToEndAsync();
        proc.WaitForExit();
        return (proc.ExitCode, stdoutTask.GetAwaiter().GetResult(), stderrTask.GetAwaiter().GetResult());
    }

    private static void Assert(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException("MR26-Gamma assertion failed: " + message);
    }
}
