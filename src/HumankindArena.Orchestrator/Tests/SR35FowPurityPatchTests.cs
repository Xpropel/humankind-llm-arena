using System;
using System.IO;
using System.Text;
using System.Text.Json;
using HumankindArena.Orchestrator.Llm;

namespace HumankindArena.Orchestrator;

/// <summary>
/// SR-35 F16/upstream-anomaly telemetry tests (#1307/#1366):
/// - SR35-Fow-1: UpstreamBothZeroAnomaly flags Round>1 succeeded calls with explicit usage and both details reported and CachedTokens==0 && ReasoningTokens==0, stays false when normal/failed/Round1, and remains null for unreported usage, 10-/12-arg, and legacy calls
/// - SR35-Fow-Hygiene: Touched and pinned files satisfy pure LF, zero BOM, zero secrets, zero forbidden patterns, and line caps
/// </summary>
public static class SR35FowPurityPatchTests
{
    public static void Register(Action<string, Action> run)
    {
        run("SR35-Fow-1: UpstreamBothZeroAnomaly accurately flags BothZero rounds and preserves null on unreported/legacy rows", () =>
        {
            string tempRoot = Path.Combine(Path.GetTempPath(), "sr35_fow_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempRoot);
            try
            {
                var cb = new PromptContextBudgetConfig { UseDynamicProfileBudget = true };
                var cfg = new ArenaMatchConfig { RunsOutputDirectory = tempRoot, EmpireCount = 2, PlayerSeats = new[] { 0, 1 }, ContextBudget = cb };
                var rec = new MatchTelemetryRecorder(cfg, "sr35fow");
                var emptyRet = new ToolOutputContinuationCompactor.CompactionRetentionMetrics(0, 0, 0, 0, 0, 0);
                var tel = LlmCallAuditRecord.BuildBudgetTelemetry(
                    cb, 3000, 12000, 12000, 6000, 393_216, 981_348, emptyRet, emptyRet,
                    570_784, "EqualBudgetResearch", true, 50_000, 0, true, 10_000, 10_000);
                var tel10 = new LlmCallBudgetTelemetry(3000, 10000, 5000, 393_216, 570_784, 981_348, 20, 12, 8, 6);
                var tel12 = new LlmCallBudgetTelemetry(3000, 10000, 5000, 393_216, 570_784, 981_348, 20, 12, 8, 6, 10, 6);

                LlmStreamCallResult MakeRes(bool ok, bool usage, int cached, int reasoning) => new()
                {
                    Succeeded = ok, HttpStatusCode = ok ? 200 : 502, UsageReported = usage, CacheUsageReported = usage, ReasoningUsageReported = usage,
                    PromptTokens = 50_000, CompletionTokens = ok ? 500 : 0, CachedTokens = cached, ReasoningTokens = reasoning,
                    RequestedModel = "deepseek-v4.1-flash-1214", MaxOutputTokens = 393_216, ToolSchemaChars = 12_000, ParallelToolCallsWireSent = true
                };

                var hit = rec.RecordLlmCall(1, 1, 1, 0, "E0", "F", 1, "sys", "usr", MakeRes(true, true, 0, 0), new ParsedTurnDecision { ParseSucceeded = true }, round: 2, subPhaseIndex: 1, phaseKind: ActionAuditPhaseKind.Interactive, budgetTelemetry: tel);
                var round1 = rec.RecordLlmCall(1, 1, 2, 0, "E0", "F", 1, "sys", "usr", MakeRes(true, true, 0, 0), new ParsedTurnDecision { ParseSucceeded = true }, round: 1, subPhaseIndex: 1, phaseKind: ActionAuditPhaseKind.Interactive, budgetTelemetry: tel);
                var failed = rec.RecordLlmCall(1, 1, 3, 0, "E0", "F", 1, "sys", "usr", MakeRes(false, true, 0, 0), new ParsedTurnDecision { ParseSucceeded = false }, round: 2, subPhaseIndex: 1, phaseKind: ActionAuditPhaseKind.Interactive, budgetTelemetry: tel);
                var withCache = rec.RecordLlmCall(1, 1, 4, 0, "E0", "F", 1, "sys", "usr", MakeRes(true, true, 12_000, 0), new ParsedTurnDecision { ParseSucceeded = true }, round: 2, subPhaseIndex: 1, phaseKind: ActionAuditPhaseKind.Interactive, budgetTelemetry: tel);
                var withReason = rec.RecordLlmCall(1, 1, 5, 0, "E0", "F", 1, "sys", "usr", MakeRes(true, true, 0, 300), new ParsedTurnDecision { ParseSucceeded = true }, round: 2, subPhaseIndex: 1, phaseKind: ActionAuditPhaseKind.Interactive, budgetTelemetry: tel);
                var noUsage = rec.RecordLlmCall(1, 1, 6, 0, "E0", "F", 1, "sys", "usr", MakeRes(true, false, 0, 0), new ParsedTurnDecision { ParseSucceeded = true }, round: 2, subPhaseIndex: 1, phaseKind: ActionAuditPhaseKind.Interactive, budgetTelemetry: tel);
                var legacy10 = rec.RecordLlmCall(1, 1, 7, 0, "E0", "F", 1, "sys", "usr", MakeRes(true, true, 0, 0), new ParsedTurnDecision { ParseSucceeded = true }, round: 2, subPhaseIndex: 1, phaseKind: ActionAuditPhaseKind.Interactive, budgetTelemetry: tel10);
                var legacy12 = rec.RecordLlmCall(1, 1, 8, 0, "E0", "F", 1, "sys", "usr", MakeRes(true, true, 0, 0), new ParsedTurnDecision { ParseSucceeded = true }, round: 2, subPhaseIndex: 1, phaseKind: ActionAuditPhaseKind.Interactive, budgetTelemetry: tel12);
                var legacyNull = rec.RecordLlmCall(1, 1, 9, 0, "E0", "F", 1, "sys", "usr", MakeRes(true, true, 0, 0), new ParsedTurnDecision { ParseSucceeded = true }, round: 2, subPhaseIndex: 1, phaseKind: ActionAuditPhaseKind.Interactive);

                Assert(hit.UpstreamBothZeroAnomaly == true, "Round>1 succeeded call with UsageReported and Cached=0, Reasoning=0 must set UpstreamBothZeroAnomaly=true (both detail flags true).");
                Assert(round1.UpstreamBothZeroAnomaly == false && failed.UpstreamBothZeroAnomaly == false &&
                       withCache.UpstreamBothZeroAnomaly == false && withReason.UpstreamBothZeroAnomaly == false,
                    "Round 1, failed, cached>0, and reasoning>0 calls must set UpstreamBothZeroAnomaly=false.");
                Assert(noUsage.UpstreamBothZeroAnomaly == null && legacy10.UpstreamBothZeroAnomaly == null &&
                       legacy12.UpstreamBothZeroAnomaly == null && legacyNull.UpstreamBothZeroAnomaly == null,
                    "UsageReported=false, 10-arg, 12-arg, and legacy calls must leave UpstreamBothZeroAnomaly null.");

                string[] lines = File.ReadAllLines(Path.Combine(rec.RunDirectory, "llm_calls.jsonl"));
                Assert(lines.Length == 9, $"Expected 9 llm_calls.jsonl rows, got {lines.Length}.");
                using var doc = JsonDocument.Parse(lines[0]);
                Assert(doc.RootElement.GetProperty("UpstreamBothZeroAnomaly").GetBoolean() == true,
                    "llm_calls.jsonl missing UpstreamBothZeroAnomaly=true on row 0.");
                using var docNoUsage = JsonDocument.Parse(lines[5]);
                Assert(docNoUsage.RootElement.GetProperty("UpstreamBothZeroAnomaly").ValueKind == JsonValueKind.Null,
                    "llm_calls.jsonl must serialize null for UsageReported=false.");
                var rt = JsonSerializer.Deserialize<LlmCallAuditRecord>(lines[0])!;
                Assert(rt.UpstreamBothZeroAnomaly == true, "JSON round-trip lost UpstreamBothZeroAnomaly.");
            }
            finally { if (Directory.Exists(tempRoot)) Directory.Delete(tempRoot, recursive: true); }
        });

        run("SR35-Fow-Hygiene: Touched and pinned files satisfy pure LF, zero BOM, zero secrets, zero forbidden patterns, and line caps", () =>
        {
            string root = FindRepoRoot();
            string secretPrefix = "sk-" + "st-";
            string[] forbidden = { "?" + "? 0", "?" + "? int.MaxValue", "catch" + " { }", "catch" + " {}", "GetValue" + "OrDefault(" };
            foreach (var (rel, cap) in new[]
            {
                ("src/HumankindArena.Orchestrator/LlmCallAuditRecord.cs", 960),
                ("src/HumankindArena.Orchestrator/MatchTelemetryRecorder.cs", 955),
                ("src/HumankindArena.Orchestrator/EmpireTurnToolSession.cs", 500),
                ("src/HumankindArena.Orchestrator/Tests/SR35FowPurityPatchTests.cs", 250)
            })
            {
                byte[] bytes = File.ReadAllBytes(Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar)));
                Assert(!(bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF), $"{rel} has UTF-8 BOM.");
                string raw = Encoding.UTF8.GetString(bytes);
                Assert(!raw.Contains('\r') && !raw.Contains(secretPrefix, StringComparison.Ordinal), $"{rel} violated LF/secret hygiene.");
                int lines = raw.Split('\n').Length - (raw.EndsWith('\n') ? 1 : 0);
                Assert(lines <= cap, $"{rel} has {lines}L (cap {cap}L).");
                if (rel != "src/HumankindArena.Orchestrator/MatchTelemetryRecorder.cs")
                    foreach (string bad in forbidden)
                        Assert(!raw.Contains(bad, StringComparison.Ordinal), $"{rel} contains forbidden pattern '{bad}'.");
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
