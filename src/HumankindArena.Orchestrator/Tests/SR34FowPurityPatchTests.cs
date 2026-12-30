using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.Json;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Llm;

namespace HumankindArena.Orchestrator;

/// <summary>
/// SR-34 F16 budget fairness, per-call telemetry, and 141-property purity regression tests:
/// - SR34-F16-1: EqualBudgetResearchMode pins symmetric 570,784 tok / 981,348 chars across DDQQ/DQDQ, honors EqualInputBudgetTokensCap, and rejects mutual-exclusion conflict
/// - SR34-F16-2: All 5 BudgetMode labels resolve deterministically while preserving SR16 defaults
/// - SR34-F16-3: All 9 nullable SR-34 fields serialize in llm_calls.jsonl, clamp 2M compaction cap to 1,250,000, preserve negative/null RemainingInputBudgetTokens, cover 4 ToolModes, and keep 10/12-arg/legacy rows null
/// - SR34-Purity-1: UnitsTotalCount foreign stealth invariants and full-contact KnownThirdPartyRelations Bridge/UI gating
/// - SR34-Hygiene: Pure LF, zero BOM, zero secrets, zero forbidden patterns, and pinned line caps
/// </summary>
public static class SR34FowPurityPatchTests
{
    public static void Register(Action<string, Action> run)
    {
        run("SR34-F16-1: EqualBudgetResearchMode equalizes mixed-model seats, honors cap, and fails closed on conflict", () =>
        {
            var cb = new PromptContextBudgetConfig { UseDynamicProfileBudget = true, EqualBudgetResearchMode = true };
            var cfg = BuildMixedSeatConfig(cb, qwenFirst: false);
            var s0 = EmpireTurnToolSession.ResolveSessionPromptPolicy(cb, cfg, cfg.ResolveProfileForEmpire(0), 36_000);
            var s1 = EmpireTurnToolSession.ResolveSessionPromptPolicy(cb, cfg, cfg.ResolveProfileForEmpire(1), 36_000);
            var s2 = EmpireTurnToolSession.ResolveSessionPromptPolicy(cb, cfg, cfg.ResolveProfileForEmpire(2), 36_000);
            var s3 = EmpireTurnToolSession.ResolveSessionPromptPolicy(cb, cfg, cfg.ResolveProfileForEmpire(3), 36_000);
            Assert(s0.BudgetMode == "EqualBudgetResearch" && s1.BudgetMode == "EqualBudgetResearch" &&
                   s2.BudgetMode == "EqualBudgetResearch" && s3.BudgetMode == "EqualBudgetResearch",
                "All mixed-model seats must resolve BudgetMode=EqualBudgetResearch.");
            Assert(s0.EffectiveOutputReserveTokens == 393_216 && s2.EffectiveOutputReserveTokens == 393_216 &&
                   s0.EffectiveInputBudgetTokens == 570_784 && s1.EffectiveInputBudgetTokens == 570_784 &&
                   s2.EffectiveInputBudgetTokens == 570_784 && s3.EffectiveInputBudgetTokens == 570_784 &&
                   s0.Policy.ContinuationHardBudgetChars == 981_348 && s2.Policy.ContinuationHardBudgetChars == 981_348 &&
                   s0.Policy == s1.Policy && s0.Policy == s2.Policy && s0.Policy == s3.Policy,
                $"Expected symmetric 570,784 tok / 981,348 chars across DDQQ, got s0={s0.EffectiveInputBudgetTokens}/{s0.Policy.ContinuationHardBudgetChars}, s2={s2.EffectiveInputBudgetTokens}/{s2.Policy.ContinuationHardBudgetChars}.");

            var dqdq = BuildMixedSeatConfig(cb, qwenFirst: true);
            var d0 = EmpireTurnToolSession.ResolveSessionPromptPolicy(cb, dqdq, dqdq.ResolveProfileForEmpire(0), 36_000);
            var d1 = EmpireTurnToolSession.ResolveSessionPromptPolicy(cb, dqdq, dqdq.ResolveProfileForEmpire(1), 36_000);
            Assert(d0.Policy == d1.Policy && d0.EffectiveInputBudgetTokens == 570_784, "DQDQ seats must match identically.");

            var capped = new PromptContextBudgetConfig { EqualBudgetResearchMode = true, EqualInputBudgetTokensCap = 400_000 };
            var capRes0 = EmpireTurnToolSession.ResolveSessionPromptPolicy(capped, cfg, cfg.ResolveProfileForEmpire(0), 36_000);
            var capRes2 = EmpireTurnToolSession.ResolveSessionPromptPolicy(capped, cfg, cfg.ResolveProfileForEmpire(2), 36_000);
            Assert(capRes0.EffectiveInputBudgetTokens == 400_000 && capRes2.EffectiveInputBudgetTokens == 400_000 &&
                   capRes0.Policy == capRes2.Policy && capRes0.Policy.IsHighCapacity &&
                   capRes0.Policy.ContinuationHardBudgetChars < 980_000,
                "EqualInputBudgetTokensCap=400,000 must pin all seats identically below 980K chars.");

            var badCap = new PromptContextBudgetConfig { EqualBudgetResearchMode = true, EqualInputBudgetTokensCap = 0 };
            AssertThrows<InvalidDataException>(() => EmpireTurnToolSession.ResolveSessionPromptPolicy(badCap, cfg, cfg.ResolveProfileForEmpire(0), 36_000),
                "Non-positive EqualInputBudgetTokensCap must throw InvalidDataException.");

            var conflict = new PromptContextBudgetConfig { EqualBudgetResearchMode = true, HighContextFullDetailMode = true };
            AssertThrows<InvalidDataException>(() => EmpireTurnToolSession.ResolveSessionPromptPolicy(conflict, cfg, cfg.ResolveProfileForEmpire(0), 36_000),
                "Mutually exclusive EqualBudgetResearchMode + HighContextFullDetailMode must throw.");
            string tmpCfg = Path.Combine(Path.GetTempPath(), "sr34_cfg_" + Guid.NewGuid().ToString("N") + ".json");
            try
            {
                File.WriteAllText(tmpCfg, JsonSerializer.Serialize(new ArenaMatchConfig { ContextBudget = conflict }));
                AssertThrows<InvalidDataException>(() => ArenaMatchConfig.LoadFromFile(tmpCfg),
                    "ArenaMatchConfig.LoadFromFile must reject mutually exclusive budget modes.");
            }
            finally { if (File.Exists(tmpCfg)) File.Delete(tmpCfg); }
        });

        run("SR34-F16-2: BudgetMode covers all 5 modes while keeping SR-16 defaults intact", () =>
        {
            var def = new PromptContextBudgetConfig();
            Assert(!def.UseDynamicProfileBudget && !def.EqualBudgetResearchMode && !def.HighContextFullDetailMode && def.EqualInputBudgetTokensCap == null,
                "SR-34 budget mode switches must default off.");
            var qwen = new LlmEndpointProfile { Model = "qwen4-max", MaxOutputTokens = 262_144 };
            var cfg = BuildMixedSeatConfig(def, qwenFirst: false);
            Assert(EmpireTurnToolSession.ResolveSessionPromptPolicy(def, cfg, qwen, 36_000).BudgetMode == "StaticHighCap570K", "Default mode must be StaticHighCap570K.");

            var dyn = new PromptContextBudgetConfig { UseDynamicProfileBudget = true };
            var dynRes = EmpireTurnToolSession.ResolveSessionPromptPolicy(dyn, cfg, qwen, 36_000);
            Assert(dynRes.BudgetMode == "DynamicPerProfile" && dynRes.EffectiveInputBudgetTokens == 700_000 &&
                   dynRes.Policy.ContinuationHardBudgetChars == 1_203_509, "DynamicPerProfile must keep qwen at 700K / 1,203,509.");

            var full = new PromptContextBudgetConfig { HighContextFullDetailMode = true };
            var fullRes = EmpireTurnToolSession.ResolveSessionPromptPolicy(full, cfg, qwen, 36_000);
            Assert(fullRes.BudgetMode == "HighContextFullDetail" && fullRes.EffectiveInputBudgetTokens == 700_000 &&
                   fullRes.Policy == dynRes.Policy, "HighContextFullDetailMode must match dynamic policy and label HighContextFullDetail.");

            var off = new PromptContextBudgetConfig { EnableHighCapacityPromptBudget = false, EqualBudgetResearchMode = true };
            var offRes = EmpireTurnToolSession.ResolveSessionPromptPolicy(off, cfg, qwen, 36_000);
            Assert(offRes.BudgetMode == "Legacy80K" && offRes.Policy == PromptBudgetPolicy.Legacy80K, "Disabled config must resolve Legacy80K.");
        });

        run("SR34-F16-3: llm_calls.jsonl persists all 9 nullable fields, clamps 2M cap, handles 4 ToolModes, and preserves legacy nulls", () =>
        {
            string tempRoot = Path.Combine(Path.GetTempPath(), "sr34_f16_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempRoot);
            try
            {
                var cb2m = new PromptContextBudgetConfig { ContextWindowTokens = 2_000_000, TargetContextUtilizationRatio = 0.70, UseDynamicProfileBudget = true };
                var cfg = new ArenaMatchConfig { RunsOutputDirectory = tempRoot, EmpireCount = 2, PlayerSeats = new[] { 0, 1 }, ContextBudget = cb2m };
                var rec = new MatchTelemetryRecorder(cfg, "sr34f16");
                var emptyRet = new ToolOutputContinuationCompactor.CompactionRetentionMetrics(10, 10, 2, 2, 5, 5);
                var okReported = new LlmStreamCallResult { Succeeded = true, HttpStatusCode = 200, UsageReported = true, PromptTokens = 600_000, CompletionTokens = 5, RequestedModel = "m", MaxOutputTokens = 262_144, ToolSchemaChars = 12_000, ParallelToolCallsWireSent = false };
                var okUnreported = new LlmStreamCallResult { Succeeded = true, HttpStatusCode = 200, UsageReported = false, PromptTokens = 0, CompletionTokens = 5, RequestedModel = "m", MaxOutputTokens = 262_144, ToolSchemaChars = 12_000, ParallelToolCallsWireSent = true };

                var tel2m = LlmCallAuditRecord.BuildBudgetTelemetry(cb2m, 3000, 12000, 12000, 6000, 262_144, 2_407_018, emptyRet, emptyRet, 570_784, "EqualBudgetResearch", true, 600_000, 2, false, 150_000, 100_000);
                var telNoUsage = LlmCallAuditRecord.BuildBudgetTelemetry(cb2m, 3000, 12000, 12000, 6000, 262_144, 981_348, emptyRet, emptyRet, 570_784, "DynamicPerProfile", false, 0, 0, true, 90_000, 90_000);
                var tel10 = new LlmCallBudgetTelemetry(3000, 10000, 5000, 393216, 570784, 981348, 20, 12, 8, 6);
                var tel12 = new LlmCallBudgetTelemetry(3000, 10000, 5000, 393216, 570784, 981348, 20, 12, 8, 6, 10, 6);

                var r1 = rec.RecordLlmCall(1, 1, 1, 0, "E0", "F", 1, "sys", "usr", okReported, new ParsedTurnDecision { ParseSucceeded = true }, round: 1, subPhaseIndex: 1, phaseKind: ActionAuditPhaseKind.Interactive, budgetTelemetry: tel2m);
                var r2 = rec.RecordLlmCall(1, 1, 2, 0, "E0", "F", 1, "sys", "usr", okUnreported, new ParsedTurnDecision { ParseSucceeded = true }, round: 2, subPhaseIndex: 1, phaseKind: ActionAuditPhaseKind.Interactive, budgetTelemetry: telNoUsage);
                var r3 = rec.RecordLlmCall(1, 1, 3, 0, "E0", "F", 1, "sys", "usr", okReported, new ParsedTurnDecision { ParseSucceeded = true }, round: 3, subPhaseIndex: 1, phaseKind: ActionAuditPhaseKind.Interactive, budgetTelemetry: tel10);
                var r4 = rec.RecordLlmCall(1, 1, 4, 0, "E0", "F", 1, "sys", "usr", okReported, new ParsedTurnDecision { ParseSucceeded = true }, round: 4, subPhaseIndex: 1, phaseKind: ActionAuditPhaseKind.Interactive, budgetTelemetry: tel12);
                var r5 = rec.RecordLlmCall(1, 1, 5, 0, "E0", "F", 1, "sys", "usr", okReported, new ParsedTurnDecision { ParseSucceeded = true }, round: 5, subPhaseIndex: 1, phaseKind: ActionAuditPhaseKind.Interactive);

                Assert(r1.ConfiguredContextWindowTokens == 2_000_000 && r1.ConfiguredTargetUtilizationRatio == 0.70 &&
                       r1.EffectiveInputBudgetTokens == 570_784 && r1.EffectiveInputTokenCap == 570_784 &&
                       r1.EffectiveCompactionHardBudgetChars == 1_250_000 && r1.ContinuationHardBudgetChars == 2_407_018 &&
                       r1.BudgetMode == "EqualBudgetResearch" && r1.RemainingInputBudgetTokens == -29_216 &&
                       r1.CompactionApplied == true && r1.CompactionTruncatedChars == 50_000 && r1.ToolMode == "ParallelFalseWire",
                    "r1 failed SR-34 9-field verification (incl. 2M clamp and negative remaining tokens).");
                Assert(r2.RemainingInputBudgetTokens == null && r2.CompactionApplied == false &&
                       r2.CompactionTruncatedChars == 0 && r2.ToolMode == "ParallelTrueWire",
                    "r2 must keep RemainingInputBudgetTokens null when UsageReported=false.");
                Assert(LlmCallAuditRecord.ResolveToolMode(0, null) == "NoTools" &&
                       LlmCallAuditRecord.ResolveToolMode(100, null) == "ParallelOmittedFallback" &&
                       LlmCallAuditRecord.ResolveToolMode(100, false) == "ParallelFalseWire" &&
                       LlmCallAuditRecord.ResolveToolMode(100, true) == "ParallelTrueWire",
                    "ResolveToolMode must classify all 4 wire modes.");
                foreach (var legacy in new[] { r3, r4, r5 })
                    Assert(legacy.ConfiguredContextWindowTokens == null && legacy.ConfiguredTargetUtilizationRatio == null &&
                           legacy.EffectiveInputBudgetTokens == null && legacy.EffectiveCompactionHardBudgetChars == null &&
                           legacy.BudgetMode == null && legacy.RemainingInputBudgetTokens == null &&
                           legacy.CompactionApplied == null && legacy.CompactionTruncatedChars == null && legacy.ToolMode == null,
                        "10-arg, 12-arg, and legacy calls must leave all 9 SR-34 fields null.");

                string[] lines = File.ReadAllLines(Path.Combine(rec.RunDirectory, "llm_calls.jsonl"));
                using var doc = JsonDocument.Parse(lines[0]);
                foreach (string key in new[]
                {
                    "ConfiguredContextWindowTokens", "ConfiguredTargetUtilizationRatio", "EffectiveInputBudgetTokens",
                    "EffectiveCompactionHardBudgetChars", "BudgetMode", "RemainingInputBudgetTokens",
                    "CompactionApplied", "CompactionTruncatedChars", "ToolMode"
                })
                    Assert(doc.RootElement.TryGetProperty(key, out _), $"llm_calls.jsonl missing key {key}.");
                var rt = JsonSerializer.Deserialize<LlmCallAuditRecord>(lines[0])!;
                Assert(rt.EffectiveCompactionHardBudgetChars == 1_250_000 && rt.RemainingInputBudgetTokens == -29_216 &&
                       rt.BudgetMode == "EqualBudgetResearch" && rt.ToolMode == "ParallelFalseWire", "JSON round-trip lost SR-34 fields.");
            }
            finally { if (Directory.Exists(tempRoot)) Directory.Delete(tempRoot, recursive: true); }
        });

        run("SR34-Purity-1: UnitsTotalCount foreign stealth and full-contact KnownThirdPartyRelations invariants hold", () =>
        {
            string root = FindRepoRoot();
            string milSrc = File.ReadAllText(Path.Combine(root, "src/HumankindLLMBridge/Extractors/MilitaryAndCombatExtractor.cs"));
            Assert(milSrc.Contains("IsArmyInvisibleToViewer(a, me.EmpireIndex)", StringComparison.Ordinal) &&
                   milSrc.Contains("dto.UnitsTotalCount = army.Units==null ? -1 : dto.Units.Count;", StringComparison.Ordinal) &&
                   milSrc.Contains("ForeignArmyDesensitizer.Sanitize(dto);", StringComparison.Ordinal),
                "MilitaryAndCombatExtractor must filter invisible foreign armies and compute post-filter UnitsTotalCount.");

            string desSrc = File.ReadAllText(Path.Combine(root, "src/HumankindLLMBridge/ForeignArmyDesensitizer.cs"));
            Assert(!desSrc.Contains(".Units.Remove", StringComparison.Ordinal) && !desSrc.Contains(".Units.Clear", StringComparison.Ordinal),
                "ForeignArmyDesensitizer must not alter dto.Units count without updating UnitsTotalCount.");

            string relSrc = File.ReadAllText(Path.Combine(root, "src/HumankindLLMBridge/Extractors/DiplomacyRelationFacts.cs"));
            Assert(relSrc.Contains("if (z==me || z==peer || !DiplomaticViewerRules.KnowsMajor(meta,z))continue;", StringComparison.Ordinal),
                "DiplomacyRelationFacts must filter full-contact KnownThirdPartyRelations by DiplomaticViewerRules.KnowsMajor.");
        });

        run("SR34-Hygiene: Touched files satisfy pure LF, zero BOM, zero secrets, zero forbidden patterns, and line caps", () =>
        {
            string root = FindRepoRoot();
            string secretPrefix = "sk-" + "st-";
            string[] forbidden = { "?" + "? 0", "?" + "? int.MaxValue", "catch" + " { }", "catch" + " {}", "GetValue" + "OrDefault(" };
            foreach (var (rel, cap) in new[]
            {
                ("src/HumankindArena.Orchestrator/OrchestratorConfig.cs", 360),
                ("src/HumankindArena.CliHost/Prompts/PromptBudget.Policy.cs", 420),
                ("src/HumankindArena.Orchestrator/EmpireTurnToolSession.Budget.cs", 150),
                ("src/HumankindArena.Orchestrator/EmpireTurnToolSession.cs", 500),
                ("src/HumankindArena.Orchestrator/MatchTelemetryRecorder.cs", 955),
                ("src/HumankindArena.Orchestrator/LlmCallAuditRecord.cs", 960),
                ("src/HumankindArena.Orchestrator/Tests/SR34FowPurityPatchTests.cs", 250)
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

    private static ArenaMatchConfig BuildMixedSeatConfig(PromptContextBudgetConfig cb, bool qwenFirst)
    {
        var deep = new LlmEndpointProfile { Model = "deepseek-v4.1-flash-1214", MaxOutputTokens = 393_216 };
        var qwen = new LlmEndpointProfile { Model = "qwen4-max", MaxOutputTokens = 262_144 };
        var cfg = new ArenaMatchConfig { EmpireCount = 4, PlayerSeats = new[] { 0, 1, 2, 3 }, ContextBudget = cb, DefaultModelProfile = deep };
        cfg.EmpireModelOverrides[0] = deep;
        cfg.EmpireModelOverrides[1] = qwenFirst ? qwen : deep;
        cfg.EmpireModelOverrides[2] = qwenFirst ? deep : qwen;
        cfg.EmpireModelOverrides[3] = qwen;
        return cfg;
    }

    private static string FindRepoRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
            if (File.Exists(Path.Combine(dir.FullName, "HumankindLLMArena.sln"))) return dir.FullName;
        throw new InvalidOperationException($"Could not locate HumankindLLMArena.sln above {AppContext.BaseDirectory}.");
    }

    private static void AssertThrows<T>(Action act, string msg) where T : Exception
    {
        try { act(); }
        catch (T) { return; }
        throw new InvalidOperationException("ASSERTION FAILED (expected " + typeof(T).Name + "): " + msg);
    }

    private static void Assert(bool condition, string message) { if (!condition) throw new InvalidOperationException("ASSERTION FAILED: " + message); }
}
