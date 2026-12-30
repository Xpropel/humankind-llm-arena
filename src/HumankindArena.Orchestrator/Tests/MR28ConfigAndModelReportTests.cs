using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace HumankindArena.Orchestrator;

/// <summary>
/// MR-28 Alpha verification suite (R5 &amp; R7):
/// - R5: LlmEndpointProfile.Model defaults to active "deepseek-v4.1-flash-1214" (never retired "1017").
/// - R7: match_summary_report.md and inspect-run print per-seat effective models resolving EmpireModelOverrides.
/// - Preserves RequireServedModelMatch, MaxRetries, RequestTimeoutSeconds, and hygiene invariants.
/// </summary>
public static class MR28ConfigAndModelReportTests
{
    private const string ActiveDeepSeekModel = "deepseek-v4.1-flash-1214";
    private const string ActiveQwenModel = "qwen4-max";
    private const string ExpectedDualSeatSummary =
        "Seat 0: deepseek-v4.1-flash-1214, Seat 1: qwen4-max, Seat 2: deepseek-v4.1-flash-1214, Seat 3: qwen4-max";

    private static readonly string[] AlphaTouchedRelativePaths =
    {
        "src/HumankindArena.Orchestrator/OrchestratorConfig.cs",
        "src/HumankindArena.Orchestrator/Program.cs",
        "src/HumankindArena.Orchestrator/MatchTelemetryRecorder.cs",
        "src/HumankindArena.Orchestrator/MatchTelemetryRecorder.Result.cs",
        "src/HumankindArena.Orchestrator/Tests/MR28ConfigAndModelReportTests.cs"
    };

    private static readonly string[] StrictNoFallbackRelativePaths =
    {
        "src/HumankindArena.Orchestrator/OrchestratorConfig.cs",
        "src/HumankindArena.Orchestrator/MatchTelemetryRecorder.Result.cs",
        "src/HumankindArena.Orchestrator/Program.cs",
        "src/HumankindArena.Orchestrator/Tests/MR28ConfigAndModelReportTests.cs"
    };

    public static void Register(Action<string, Action> run)
    {
        run("MR28-Alpha-1: LlmEndpointProfile.Model defaults to deepseek-v4.1-flash-1214 (never retired 1017)", () =>
        {
            var profile = new LlmEndpointProfile();
            Assert(profile.Model == ActiveDeepSeekModel,
                $"Expected default LlmEndpointProfile.Model '{ActiveDeepSeekModel}', got '{profile.Model}'.");
            Assert(!profile.Model.Contains("1017", StringComparison.Ordinal),
                $"Default LlmEndpointProfile.Model must not reference retired 1017: '{profile.Model}'.");

            var cfg = new ArenaMatchConfig();
            Assert(cfg.DefaultModelProfile.Model == ActiveDeepSeekModel,
                $"Expected default ArenaMatchConfig.DefaultModelProfile.Model '{ActiveDeepSeekModel}', got '{cfg.DefaultModelProfile.Model}'.");

            string root = FindRepoRoot();
            string dualPath = Path.Combine(root, "scripts", "profiles", "xs-dual-1214-qwen4.example.json");
            Assert(File.Exists(dualPath), $"Missing dual profile: {dualPath}");
            string raw = File.ReadAllText(dualPath);
            Assert(!raw.Contains("1017", StringComparison.Ordinal),
                "xs-dual-1214-qwen4.example.json must not reference retired 1017.");
            var dualCfg = JsonSerializer.Deserialize<ArenaMatchConfig>(raw,
                new JsonSerializerOptions { PropertyNameCaseInsensitive = true })!;
            Assert(dualCfg.DefaultModelProfile.Model == ActiveDeepSeekModel &&
                   dualCfg.ResolveProfileForEmpire(0).Model == ActiveDeepSeekModel &&
                   dualCfg.ResolveProfileForEmpire(1).Model == ActiveQwenModel &&
                   dualCfg.ResolveProfileForEmpire(2).Model == ActiveDeepSeekModel &&
                   dualCfg.ResolveProfileForEmpire(3).Model == ActiveQwenModel,
                "xs-dual-1214-qwen4.example.json must map default/0/2 to 1214 and 1/3 to qwen4-max.");
        });

        run("MR28-Alpha-2: Per-seat effective model reporting resolves EmpireModelOverrides in match_summary_report.md and inspect-run", () =>
        {
            string tempRoot = Path.Combine(Path.GetTempPath(), "hk_mr28_r7_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempRoot);
            try
            {
                string fakeSecret = "sk-" + new string('T', 24);
                var dualCfg = new ArenaMatchConfig
                {
                    RunName = "mr28_r7_dual_test",
                    RunsOutputDirectory = tempRoot,
                    EmpireCount = 4,
                    DefaultModelProfile = new LlmEndpointProfile
                    {
                        ProviderName = "XS",
                        BaseUrl = "https://relay.example.invalid/v1",
                        Model = ActiveDeepSeekModel,
                        ReasoningEffort = "max",
                        MaxOutputTokens = 393216,
                        ApiKey = fakeSecret
                    },
                    EmpireModelOverrides = new Dictionary<int, LlmEndpointProfile>
                    {
                        [0] = new() { Model = ActiveDeepSeekModel, ReasoningEffort = "max", MaxOutputTokens = 393216, ApiKey = fakeSecret },
                        [1] = new() { Model = ActiveQwenModel, ReasoningEffort = "xhigh", MaxOutputTokens = 262144, ApiKey = fakeSecret },
                        [2] = new() { Model = ActiveDeepSeekModel, ReasoningEffort = "max", MaxOutputTokens = 393216, ApiKey = fakeSecret },
                        [3] = new() { Model = ActiveQwenModel, ReasoningEffort = "xhigh", MaxOutputTokens = 262144, ApiKey = fakeSecret }
                    }
                };

                var dualManifest = new MatchManifestRecord { RedactedConfig = dualCfg, NumberOfMajorEmpires = 4 };
                string formatted = MatchTelemetryRecorder.FormatEffectiveSeatModels(dualManifest);
                Assert(formatted == ExpectedDualSeatSummary,
                    $"Expected '{ExpectedDualSeatSummary}', got '{formatted}'.");

                var recorder = new MatchTelemetryRecorder(dualCfg, "r7");
                recorder.FinalizeRun("Completed", "mr28-unit-test");

                string reportPath = Path.Combine(recorder.RunDirectory, "match_summary_report.md");
                Assert(File.Exists(reportPath), $"Expected summary report at {reportPath}");
                string reportText = File.ReadAllText(reportPath);
                Assert(reportText.Contains($"- **Model**: `{ActiveDeepSeekModel}`", StringComparison.Ordinal),
                    $"Summary report must retain legacy '- **Model**:' header line:\n{reportText}");
                Assert(reportText.Contains($"- **Seat Models**: {ExpectedDualSeatSummary}", StringComparison.Ordinal),
                    $"Summary report must print all 4 effective seat models:\n{reportText}");
                Assert(!reportText.Contains(fakeSecret, StringComparison.Ordinal),
                    "Summary report must never contain raw API keys.");

                var originalOut = Console.Out;
                using var sw = new StringWriter();
                int exitCode;
                try
                {
                    Console.SetOut(sw);
                    exitCode = Program.CmdInspectRun(new[] { recorder.RunDirectory });
                }
                finally
                {
                    Console.SetOut(originalOut);
                }

                string inspectOut = sw.ToString();
                Assert(exitCode == 0, $"Expected CmdInspectRun exit code 0, got {exitCode}.");
                Assert(inspectOut.Contains($"Model={ActiveDeepSeekModel} |", StringComparison.Ordinal),
                    $"inspect-run must retain legacy 'Model=' header line:\n{inspectOut}");
                Assert(inspectOut.Contains($"SeatModels={ExpectedDualSeatSummary}", StringComparison.Ordinal),
                    $"inspect-run must print all 4 effective seat models:\n{inspectOut}");
                Assert(inspectOut.Contains("ApiKey=****", StringComparison.Ordinal) &&
                       !inspectOut.Contains(fakeSecret, StringComparison.Ordinal),
                    $"inspect-run must redact ApiKey without leaking secrets:\n{inspectOut}");

                // Partial overrides resolve un-overridden seats from DefaultModelProfile.
                var partialManifest = new MatchManifestRecord
                {
                    NumberOfMajorEmpires = 4,
                    RedactedConfig = new ArenaMatchConfig
                    {
                        EmpireCount = 4,
                        DefaultModelProfile = new LlmEndpointProfile { Model = ActiveDeepSeekModel },
                        EmpireModelOverrides = new Dictionary<int, LlmEndpointProfile>
                        {
                            [1] = new() { Model = ActiveQwenModel },
                            [3] = new() { Model = ActiveQwenModel }
                        }
                    }
                };
                Assert(MatchTelemetryRecorder.FormatEffectiveSeatModels(partialManifest) == ExpectedDualSeatSummary,
                    "Partial EmpireModelOverrides must resolve un-overridden seats to DefaultModelProfile.Model.");

                // Explicit PlayerSeats limits output to the played seats.
                var subsetManifest = new MatchManifestRecord
                {
                    NumberOfMajorEmpires = 4,
                    RedactedConfig = new ArenaMatchConfig
                    {
                        PlayerSeats = new[] { 0, 2 },
                        DefaultModelProfile = new LlmEndpointProfile { Model = ActiveDeepSeekModel },
                        EmpireModelOverrides = dualCfg.EmpireModelOverrides
                    }
                };
                Assert(MatchTelemetryRecorder.FormatEffectiveSeatModels(subsetManifest) ==
                       "Seat 0: deepseek-v4.1-flash-1214, Seat 2: deepseek-v4.1-flash-1214",
                    "Explicit PlayerSeats must restrict SeatModels output to played seats.");

                // NumberOfMajorEmpires caps unscoped override keys to valid seats in the match.
                var cappedManifest = new MatchManifestRecord
                {
                    NumberOfMajorEmpires = 2,
                    RedactedConfig = new ArenaMatchConfig
                    {
                        EmpireCount = 4,
                        DefaultModelProfile = new LlmEndpointProfile { Model = ActiveDeepSeekModel },
                        EmpireModelOverrides = dualCfg.EmpireModelOverrides
                    }
                };
                Assert(MatchTelemetryRecorder.FormatEffectiveSeatModels(cappedManifest) ==
                       "Seat 0: deepseek-v4.1-flash-1214, Seat 1: qwen4-max",
                    "NumberOfMajorEmpires must cap unscoped seat model reporting.");

                // Default-only 4-seat config with no overrides prints all 4 seats.
                var uniformManifest = new MatchManifestRecord
                {
                    NumberOfMajorEmpires = 4,
                    RedactedConfig = new ArenaMatchConfig
                    {
                        EmpireCount = 4,
                        DefaultModelProfile = new LlmEndpointProfile { Model = ActiveDeepSeekModel }
                    }
                };
                Assert(MatchTelemetryRecorder.FormatEffectiveSeatModels(uniformManifest) ==
                       "Seat 0: deepseek-v4.1-flash-1214, Seat 1: deepseek-v4.1-flash-1214, Seat 2: deepseek-v4.1-flash-1214, Seat 3: deepseek-v4.1-flash-1214",
                    "Uniform 4-seat config must list all 4 seats explicitly.");

                // Fail-closed semantics: null manifest, null config, blank override, null default profile.
                Assert(MatchTelemetryRecorder.FormatEffectiveSeatModels(null) == "unknown",
                    "Null manifest must return 'unknown'.");
                Assert(MatchTelemetryRecorder.FormatEffectiveSeatModels(new MatchManifestRecord()) == "unknown",
                    "Manifest with null RedactedConfig must return 'unknown'.");

                var blankOverrideManifest = new MatchManifestRecord
                {
                    NumberOfMajorEmpires = 2,
                    RedactedConfig = new ArenaMatchConfig
                    {
                        EmpireCount = 2,
                        DefaultModelProfile = new LlmEndpointProfile { Model = ActiveDeepSeekModel },
                        EmpireModelOverrides = new Dictionary<int, LlmEndpointProfile>
                        {
                            [1] = new() { Model = "   " }
                        }
                    }
                };
                Assert(MatchTelemetryRecorder.FormatEffectiveSeatModels(blankOverrideManifest) ==
                       "Seat 0: deepseek-v4.1-flash-1214, Seat 1: unknown",
                    "Blank override model must fail closed to 'unknown'.");

                var nullDefaultManifest = new MatchManifestRecord
                {
                    NumberOfMajorEmpires = 2,
                    RedactedConfig = new ArenaMatchConfig
                    {
                        EmpireCount = 2,
                        DefaultModelProfile = null!
                    }
                };
                Assert(MatchTelemetryRecorder.FormatEffectiveSeatModels(nullDefaultManifest) ==
                       "Seat 0: unknown, Seat 1: unknown",
                    "Null DefaultModelProfile must fail closed to 'unknown' without throwing.");

                var zeroSeatManifest = new MatchManifestRecord
                {
                    RedactedConfig = new ArenaMatchConfig
                    {
                        EmpireCount = 0,
                        DefaultModelProfile = new LlmEndpointProfile { Model = ActiveDeepSeekModel }
                    }
                };
                Assert(MatchTelemetryRecorder.FormatEffectiveSeatModels(zeroSeatManifest) == ActiveDeepSeekModel,
                    "Zero-seat config with default model must return DefaultModelProfile.Model.");

                var zeroSeatBlankManifest = new MatchManifestRecord
                {
                    RedactedConfig = new ArenaMatchConfig
                    {
                        EmpireCount = 0,
                        DefaultModelProfile = new LlmEndpointProfile { Model = "" }
                    }
                };
                Assert(MatchTelemetryRecorder.FormatEffectiveSeatModels(zeroSeatBlankManifest) == "unknown",
                    "Zero-seat config with blank default model must fail closed to 'unknown'.");
            }
            finally
            {
                if (Directory.Exists(tempRoot))
                    Directory.Delete(tempRoot, recursive: true);
            }
        });

        run("MR28-Alpha-3: OrchestratorConfig keeps RequireServedModelMatch, MaxRetries, RequestTimeoutSeconds intact with zero forbidden fallbacks", () =>
        {
            var profile = new LlmEndpointProfile();
            Assert(profile.RequireServedModelMatch,
                "LlmEndpointProfile.RequireServedModelMatch must remain true by default.");
            Assert(profile.MaxRetries == 3,
                $"LlmEndpointProfile.MaxRetries default changed unexpectedly: {profile.MaxRetries}.");
            Assert(profile.RequestTimeoutSeconds == 600,
                $"LlmEndpointProfile.RequestTimeoutSeconds default changed unexpectedly: {profile.RequestTimeoutSeconds}.");
            Assert(!profile.Stream,
                "LlmEndpointProfile.Stream must remain false by default.");

            string root = FindRepoRoot();
            string dualRaw = File.ReadAllText(Path.Combine(root, "scripts", "profiles", "xs-dual-1214-qwen4.example.json"));
            Assert(!dualRaw.Contains("ApiKey", StringComparison.OrdinalIgnoreCase) &&
                   !dualRaw.Contains("sk-", StringComparison.OrdinalIgnoreCase),
                "xs-dual-1214-qwen4.example.json must not contain secrets.");
            var dualCfg = JsonSerializer.Deserialize<ArenaMatchConfig>(dualRaw,
                new JsonSerializerOptions { PropertyNameCaseInsensitive = true })!;
            for (int seat = 0; seat < 4; seat++)
            {
                var p = dualCfg.ResolveProfileForEmpire(seat);
                Assert(p.RequireServedModelMatch && p.MaxRetries == 5 && p.RequestTimeoutSeconds == 720 && !p.Stream,
                    $"Seat {seat} in xs-dual-1214-qwen4.example.json must keep RequireServedModelMatch=true, MaxRetries=5, RequestTimeoutSeconds=720, Stream=false.");
            }

            var nullCoalesceZero = new Regex(@"\?\?\s*" + "0" + @"\b");
            var nullCoalesceMinusOne = new Regex(@"\?\?\s*-" + "1" + @"\b");
            var emptyCatch = new Regex(@"\b" + "catch" + @"\b(?:\s*\([^)]*\))?(?:\s+when\s*\([^)]*\))?\s*\{\s*\}");

            foreach (string rel in StrictNoFallbackRelativePaths)
            {
                string text = File.ReadAllText(Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar)));
                Assert(!nullCoalesceZero.IsMatch(text),
                    $"{rel} must not contain null-coalescing-to-zero fallback.");
                Assert(!nullCoalesceMinusOne.IsMatch(text),
                    $"{rel} must not contain null-coalescing-to-minus-one fallback.");
                Assert(!emptyCatch.IsMatch(text),
                    $"{rel} must not contain empty/silent catch handlers.");
            }

            string orchText = File.ReadAllText(Path.Combine(root, "src", "HumankindArena.Orchestrator", "OrchestratorConfig.cs"));
            string resultText = File.ReadAllText(Path.Combine(root, "src", "HumankindArena.Orchestrator", "MatchTelemetryRecorder.Result.cs"));
            string programText = File.ReadAllText(Path.Combine(root, "src", "HumankindArena.Orchestrator", "Program.cs"));
            var catchToken = new Regex(@"\b" + "catch" + @"\b");
            Assert(!catchToken.IsMatch(orchText) && !catchToken.IsMatch(resultText),
                "OrchestratorConfig.cs and MatchTelemetryRecorder.Result.cs must remain catch-free.");
            Assert(catchToken.Matches(programText).Count == 1 &&
                   programText.Contains("Console.Error.WriteLine($\"[FATAL]", StringComparison.Ordinal),
                "Program.cs must keep only its top-level fatal logging catch handler.");
        });

        run("MR28-Alpha-4: Alpha-touched .cs files stay <= 960 lines with pure LF and zero UTF-8 BOM", () =>
        {
            string root = FindRepoRoot();
            foreach (string rel in AlphaTouchedRelativePaths)
            {
                string fullPath = Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar));
                Assert(File.Exists(fullPath), $"Missing Alpha-touched file: {fullPath}");
                byte[] bytes = File.ReadAllBytes(fullPath);
                bool hasBom = bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF;
                Assert(!hasBom, $"{rel} must not contain a UTF-8 BOM.");
                string text = File.ReadAllText(fullPath);
                Assert(!text.Contains('\r'), $"{rel} must use pure LF line endings.");
                int lineCount = File.ReadAllLines(fullPath).Length;
                Assert(lineCount <= 960, $"{rel} exceeds 960 lines ({lineCount}).");
            }
        });
    }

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
        if (!condition) throw new InvalidOperationException("MR28-Alpha assertion failed: " + message);
    }
}
