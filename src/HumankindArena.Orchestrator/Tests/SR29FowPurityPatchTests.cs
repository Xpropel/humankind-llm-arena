using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.Json;
using HumankindArena.Orchestrator.Llm;

namespace HumankindArena.Orchestrator;

/// <summary>
/// SR-29 F16 semantic-entity retention serialization tests:
/// - SR29-F16-1: BuildBudgetTelemetry forwards separator-normalized Pre/PostCompactSemanticEntityCount alongside raw tag counts
/// - SR29-F16-2: MatchTelemetryRecorder persists both nullable fields to llm_calls.jsonl while preserving legacy/10-arg null behavior
/// - SR29-F16-Hygiene: Touched/pinned files obey pure LF, zero BOM, zero secrets, and line caps
/// </summary>
public static class SR29FowPurityPatchTests
{
    public static void Register(Action<string, Action> run)
    {
        run("SR29-F16-1: BuildBudgetTelemetry forwards normalized semantic entity counts from real compaction retention", () =>
        {
            var bigIds = new StringBuilder();
            for (int k = 0; k < 60; k++) bigIds.Append($"army:{1000 + k} army {1000 + k} army#{1000 + k} city:0{2000 + k} ");
            var msgs = new List<LlmChatMessage>
            {
                new() { Role = "system", Content = "sys" },
                new() { Role = "user", Content = "turn1" },
                new() { Role = "assistant", Content = "a0", ToolCalls = new() { new() { Id = "t0", Name = "view_panel", ArgumentsJson = "{}" } } },
                new() { Role = "tool", ToolCallId = "t0", Name = "view_panel", Content = "hdr\n" + bigIds + new string('x', 70_000) }
            };
            for (int r = 1; r <= 5; r++)
            {
                msgs.Add(new LlmChatMessage { Role = "assistant", Content = $"r{r}", ToolCalls = new() { new() { Id = $"t{r}", Name = "view_panel", ArgumentsJson = "{}" } } });
                msgs.Add(new LlmChatMessage { Role = "tool", ToolCallId = $"t{r}", Name = "view_panel", Content = $"city:{r} city:0{r} ok" });
            }

            var pre = ToolOutputContinuationCompactor.MeasureRetention(msgs);
            var metrics = ToolOutputContinuationCompactor.ApplyToolOutputsOnly(msgs);
            var post = ToolOutputContinuationCompactor.MeasureRetention(msgs);
            Assert(metrics.CompactedEntries >= 1, "Expected compaction to run on oversized read-only output.");
            Assert(pre.PreVisibleObjectCount == 250 && pre.PreSemanticEntityCount == 125,
                $"Expected 250 raw tags / 125 semantic entities pre-compaction, got {pre}");

            var cb = new PromptContextBudgetConfig { UseDynamicProfileBudget = true };
            var tel = LlmCallAuditRecord.BuildBudgetTelemetry(cb, 3000, 12000, 12000, 6000, 393216, 900000, pre, post);
            Assert(tel.PreCompactVisibleObjectCount == 250 &&
                   tel.PostCompactVisibleObjectCount == post.PreVisibleObjectCount &&
                   tel.PreCompactSemanticEntityCount == 125 &&
                   tel.PostCompactSemanticEntityCount == post.PostSemanticEntityCount &&
                   tel.PostCompactSemanticEntityCount < tel.PreCompactSemanticEntityCount,
                $"BuildBudgetTelemetry semantic mismatch: {tel}");
        });

        run("SR29-F16-2: llm_calls.jsonl persists Pre/PostCompactSemanticEntityCount and preserves 10-arg/legacy nulls", () =>
        {
            string tempRoot = Path.Combine(Path.GetTempPath(), "sr29_f16_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempRoot);
            try
            {
                var cfg = new ArenaMatchConfig { RunsOutputDirectory = tempRoot, EmpireCount = 2, PlayerSeats = new[] { 0, 1 } };
                var rec = new MatchTelemetryRecorder(cfg, "sr29f16");
                var ok = new LlmStreamCallResult { Succeeded = true, HttpStatusCode = 200, PromptTokens = 40, CompletionTokens = 5, RequestedModel = "m", MaxOutputTokens = 393216, ToolSchemaChars = 10000 };
                var fullTel = new LlmCallBudgetTelemetry(3000, 10000, 5000, 393216, 570784, 981348, 250, 20, 6, 4, 125, 10);
                var legacy10Tel = new LlmCallBudgetTelemetry(3000, 10000, 5000, 393216, 570784, 981348, 20, 12, 8, 6);

                var r1 = rec.RecordLlmCall(1, 1, 1, 0, "E0", "F", 1, "sys", "usr", ok, new ParsedTurnDecision { ParseSucceeded = true }, round: 1, subPhaseIndex: 1, phaseKind: ActionAuditPhaseKind.Interactive, budgetTelemetry: fullTel);
                var r2 = rec.RecordLlmCall(1, 1, 2, 0, "E0", "F", 1, "sys", "usr", ok, new ParsedTurnDecision { ParseSucceeded = true }, round: 2, subPhaseIndex: 1, phaseKind: ActionAuditPhaseKind.Interactive, budgetTelemetry: legacy10Tel);
                var r3 = rec.RecordLlmCall(1, 1, 3, 0, "E0", "F", 1, "sys", "usr", ok, new ParsedTurnDecision { ParseSucceeded = true }, round: 3, subPhaseIndex: 1, phaseKind: ActionAuditPhaseKind.Interactive);

                Assert(r1.PreCompactSemanticEntityCount == 125 && r1.PostCompactSemanticEntityCount == 10, "r1 missing F16 semantic counts.");
                Assert(r2.PreCompactVisibleObjectCount == 20 && r2.PreCompactSemanticEntityCount == null && r2.PostCompactSemanticEntityCount == null, "10-arg LlmCallBudgetTelemetry must default F16 fields to null.");
                Assert(r3.PreCompactSemanticEntityCount == null && r3.PostCompactSemanticEntityCount == null, "Legacy RecordLlmCall must leave F16 fields null.");

                string[] lines = File.ReadAllLines(Path.Combine(rec.RunDirectory, "llm_calls.jsonl"));
                Assert(lines.Length == 3, $"Expected 3 llm_calls.jsonl rows, got {lines.Length}.");
                using var doc = JsonDocument.Parse(lines[0]);
                Assert(doc.RootElement.GetProperty("PreCompactSemanticEntityCount").GetInt32() == 125 &&
                       doc.RootElement.GetProperty("PostCompactSemanticEntityCount").GetInt32() == 10 &&
                       doc.RootElement.GetProperty("PreCompactVisibleObjectCount").GetInt32() == 250 &&
                       doc.RootElement.GetProperty("PostCompactVisibleObjectCount").GetInt32() == 20,
                    "llm_calls.jsonl JSON keys did not serialize expected F16 semantic + raw tag counts.");
                var rt = JsonSerializer.Deserialize<LlmCallAuditRecord>(lines[0])!;
                Assert(rt.PreCompactSemanticEntityCount == 125 && rt.PostCompactSemanticEntityCount == 10, "JSON round-trip lost F16 semantic counts.");
            }
            finally { if (Directory.Exists(tempRoot)) Directory.Delete(tempRoot, recursive: true); }
        });

        run("SR29-F16-Hygiene: Touched and pinned files satisfy pure LF, zero BOM, zero secrets, and line caps", () =>
        {
            string root = FindRepoRoot();
            string secretPrefix = "sk-" + "st-";
            foreach (var (rel, cap) in new[]
            {
                ("src/HumankindArena.Orchestrator/LlmCallAuditRecord.cs", 960),
                ("src/HumankindArena.Orchestrator/EmpireTurnToolSession.cs", 500),
                ("src/HumankindArena.Orchestrator/MatchTelemetryRecorder.cs", 955),
                ("src/HumankindArena.Orchestrator/Tests/SR29FowPurityPatchTests.cs", 250)
            })
            {
                byte[] bytes = File.ReadAllBytes(Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar)));
                Assert(!(bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF), $"{rel} has UTF-8 BOM.");
                string raw = Encoding.UTF8.GetString(bytes);
                Assert(!raw.Contains('\r') && !raw.Contains(secretPrefix, StringComparison.Ordinal), $"{rel} violated LF/secret hygiene.");
                int lines = raw.Split('\n').Length - (raw.EndsWith('\n') ? 1 : 0);
                Assert(lines <= cap, $"{rel} has {lines}L (cap {cap}L).");
            }
        });
    }

    private static string FindRepoRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
            if (File.Exists(Path.Combine(dir.FullName, "HumankindLLMArena.sln"))) return dir.FullName;
        throw new InvalidOperationException($"Could not locate HumankindLLMArena.sln above {AppContext.BaseDirectory}.");
    }

    private static void Assert(bool condition, string message) { if (!condition) throw new InvalidOperationException("ASSERTION FAILED: " + message); }
}
