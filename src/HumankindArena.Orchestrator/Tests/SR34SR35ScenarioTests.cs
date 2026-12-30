using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace HumankindArena.Orchestrator;

/// <summary>
/// SR-34 and SR-35 scenario &amp; profile suite:
/// - docs/sr34_scenarios/: bilateral field battle (T147, 43500) and siege/occupation (T93, 43800).
/// - docs/sr35_scenarios/: full-lifecycle T1->GameOver Blitz TimeLimit (75t cap, normal non-peaceful rules,
///   44100) plus credential-free QDQD/DQDQ profiles with EqualBudgetResearchMode=true, ParallelToolCalls=true,
///   Stream=false, and PlayerRoundsPerTurn=80.
/// </summary>
public static class SR34SR35ScenarioTests
{
    private const string DModel = "deepseek-v4.1-flash-1214";
    private const string QModel = "qwen4-max";

    public static void Register(Action<string, Action> run)
    {
        run("SR34-SR35-SCEN-1: SR-34 and SR-35 scenarios validate with explicit Alive=true, Blitz TimeLimit rules, and unique TimeoutSeconds", () =>
        {
            static ScenarioPlan LoadAndValidate(string path)
            {
                using var doc = ScenarioPlan.Read(path);
                var plan = doc.RootElement.Deserialize<ScenarioPlan>(ScenarioPlan.Options)!;
                plan.Validate();
                return plan;
            }

            string root = FindRepoRoot();
            var sr34Dir = Path.Combine(root, "docs/sr34_scenarios");
            var sr34Expected = new[]
            {
                "sr34_bilateral_field_battle_qdqd_manual.json",
                "sr34_siege_occupation_settlement_ddqq_manual.json"
            };
            var sr34Actual = Directory.GetFiles(sr34Dir, "*.json").Select(Path.GetFileName).OrderBy(x => x, StringComparer.Ordinal).ToArray();
            Assert(sr34Actual.SequenceEqual(sr34Expected, StringComparer.Ordinal), "Unexpected docs/sr34_scenarios: " + string.Join(", ", sr34Actual));

            var field = LoadAndValidate(Path.Combine(sr34Dir, sr34Expected[0]));
            Assert(field.NewGame == null && field.SourceTitle == "auto-save 1506" && field.SourceTurn == 147 &&
                   field.TargetTurn == 147 && field.SeatCount == 4 && field.TimeoutSeconds == 43500 &&
                   field.Players != null && field.Players.Turns == 3 && field.Players.ManualBattles &&
                   field.Players.Seats.SequenceEqual(new[] { 0, 1, 2, 3 }) &&
                   field.Require.Count == 4 && field.Require.All(r => r.Alive == true),
                "sr34_bilateral_field_battle_qdqd_manual.json mismatch.");

            var siege = LoadAndValidate(Path.Combine(sr34Dir, sr34Expected[1]));
            Assert(siege.NewGame == null && siege.SourceTitle == "auto-save 1452" && siege.SourceTurn == 93 &&
                   siege.TargetTurn == 93 && siege.SeatCount == 4 && siege.TimeoutSeconds == 43800 &&
                   siege.Players != null && siege.Players.Turns == 4 && siege.Players.ManualBattles &&
                   siege.Players.Seats.SequenceEqual(new[] { 0, 1, 2, 3 }) &&
                   siege.Require.Count == 4 && siege.Require.All(r => r.Alive == true),
                "sr34_siege_occupation_settlement_ddqq_manual.json mismatch.");

            var sr35Dir = Path.Combine(root, "docs/sr35_scenarios");
            var sr35File = Path.Combine(sr35Dir, "sr35_full_lifecycle_t1_to_gameover_blitz_manual.json");
            var marathon = LoadAndValidate(sr35File);
            Assert(marathon.NewGame != null && marathon.SourceTitle == "" && marathon.SourceTurn == -1 &&
                   marathon.TargetTurn == 1 && marathon.SeatCount == 4 && marathon.TimeoutSeconds == 44100 &&
                   marathon.NewGame!.EnableAllAi == true && marathon.NewGame!.GameSpeed == "Blitz" &&
                   marathon.NewGame!.Difficulty == "Normal" && marathon.NewGame!.EndGameConditions == "EndGameDefinition_TimeLimit" &&
                   marathon.Players != null && marathon.Players.Turns == 80 && marathon.Players.ManualBattles &&
                   marathon.Players.Seats.SequenceEqual(new[] { 0, 1, 2, 3 }) &&
                   marathon.Require.Count == 4 && marathon.Require.All(r => r.Alive == true),
                "sr35_full_lifecycle_t1_to_gameover_blitz_manual.json mismatch.");
            var ex = marathon.NewGame!.ExtraGameOptions;
            Assert(ex != null &&
                   ex.GetValueOrDefault("GameOption_PeacefulMode") == "False" &&
                   ex.GetValueOrDefault("GameOption_PollutionEnabled") == "True" &&
                   ex.GetValueOrDefault("GameOption_VassalizationEnabled") == "True" &&
                   ex.GetValueOrDefault("GameOption_MaximumMinorFactor") == "Normal" &&
                   ex.GetValueOrDefault("GameOption_ExclusiveTenets") == "True" &&
                   ex.GetValueOrDefault("GameOption_StartingEra") == "Era0",
                "sr35 marathon scenario missing non-simplified ExtraGameOptions.");

            var seen = new Dictionary<int, string>();
            foreach (string file in Directory.GetFiles(Path.Combine(root, "docs"), "*.json", SearchOption.AllDirectories))
            {
                string norm = file.Replace('\\', '/');
                if (!norm.Contains("_scenarios/", StringComparison.Ordinal) || norm.Contains("/profiles/", StringComparison.Ordinal))
                    continue;
                using var doc = JsonDocument.Parse(File.ReadAllText(file));
                if (!doc.RootElement.TryGetProperty("TimeoutSeconds", out var tsEl) || tsEl.ValueKind != JsonValueKind.Number)
                    continue;
                int ts = tsEl.GetInt32();
                Assert(!seen.TryGetValue(ts, out string? prev), $"Duplicate TimeoutSeconds={ts}: {prev} vs {norm}");
                seen[ts] = norm;
            }
        });

        run("SR34-SR35-SCEN-2: SR-35 QDQD/DQDQ profiles are credential-free, EqualBudgetResearchMode=true, ParallelToolCalls=true, and ManualAll", () =>
        {
            string dir = Path.Combine(FindRepoRoot(), "docs/sr35_scenarios/profiles");
            var expected = new (string File, string[] Models)[]
            {
                ("highcap_700k_sr35_blitz_qdqd_ptctrue_manualall.json", new[] { QModel, DModel, QModel, DModel }),
                ("highcap_700k_sr35_blitz_dqdq_ptctrue_manualall.json", new[] { DModel, QModel, DModel, QModel })
            };
            var actual = Directory.GetFiles(dir, "*.json").Select(Path.GetFileName).OrderBy(x => x, StringComparer.Ordinal).ToArray();
            Assert(actual.SequenceEqual(expected.Select(e => e.File).OrderBy(x => x, StringComparer.Ordinal)),
                "Unexpected docs/sr35_scenarios/profiles: " + string.Join(", ", actual));

            foreach (var (file, models) in expected)
            {
                string path = Path.Combine(dir, file);
                string raw = File.ReadAllText(path);
                Assert(!raw.Contains("ApiKey", StringComparison.OrdinalIgnoreCase) &&
                       !Regex.IsMatch(raw, "sk-" + "st-|Bearer\\s+[A-Za-z0-9._-]{16,}", RegexOptions.CultureInvariant),
                    $"{file} must contain zero credentials.");
                var cfg = ArenaMatchConfig.LoadFromFile(path);
                Assert(cfg.RequireManualBattles && cfg.EnableTacticalBattles && cfg.AllowTacticalContinuationAtLimit &&
                       cfg.RequireModelDecisions && cfg.PlayerRoundsPerTurn == 80 && cfg.SoftGateDegradeAfterRound == 52 &&
                       cfg.ContextBudget.ContextWindowTokens == 1_000_000 &&
                       Math.Abs(cfg.ContextBudget.TargetContextUtilizationRatio - 0.7) < 1e-9 &&
                       cfg.ContextBudget.UseDynamicProfileBudget && cfg.ContextBudget.EqualBudgetResearchMode &&
                       !cfg.ContextBudget.HighContextFullDetailMode,
                    $"{file} missing SR-35 EqualBudget/ManualAll/rounds flags.");
                for (int s = 0; s < 4; s++)
                {
                    var p = cfg.ResolveProfileForEmpire(s);
                    bool isQ = models[s] == QModel;
                    Assert(p.Model == models[s] && !p.Stream && p.ParallelToolCalls &&
                           p.RequestTimeoutSeconds == 300 && p.MaxRetries == 10 && p.RequireServedModelMatch &&
                           p.ReasoningEffort == (isQ ? "xhigh" : "max") &&
                           p.MaxOutputTokens == (isQ ? 262144 : 393216) &&
                           p.ThinkingBudget == (isQ ? 262144 : null),
                        $"{file} seat {s} model/profile mismatch.");
                }
            }
        });

        run("SR34-SR35-SCEN-3: all SR-34 and SR-35 files satisfy pure LF, zero BOM, line caps, braces, and purity", () =>
        {
            string root = FindRepoRoot();
            var rels = new (string Rel, int Cap)[]
            {
                ("docs/sr34_scenarios/sr34_bilateral_field_battle_qdqd_manual.json", 120),
                ("docs/sr34_scenarios/sr34_siege_occupation_settlement_ddqq_manual.json", 120),
                ("docs/sr35_scenarios/sr35_full_lifecycle_t1_to_gameover_blitz_manual.json", 120),
                ("docs/sr35_scenarios/profiles/highcap_700k_sr35_blitz_qdqd_ptctrue_manualall.json", 120),
                ("docs/sr35_scenarios/profiles/highcap_700k_sr35_blitz_dqdq_ptctrue_manualall.json", 120),
                ("src/HumankindArena.Orchestrator/Tests/SR34SR35ScenarioTests.cs", 200)
            };
            foreach (var (rel, cap) in rels)
            {
                byte[] bytes = File.ReadAllBytes(Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar)));
                Assert(!(bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF), $"{rel} has UTF-8 BOM.");
                string raw = Encoding.UTF8.GetString(bytes);
                Assert(!raw.Contains('\r'), $"{rel} must remain pure LF.");
                int lines = raw.Split('\n').Length - (raw.EndsWith("\n", StringComparison.Ordinal) ? 1 : 0);
                Assert(lines <= cap, $"{rel} exceeded line cap: {lines}/{cap}.");
                if (rel.EndsWith(".cs", StringComparison.Ordinal))
                {
                    string code = StripCommentsAndStrings(raw);
                    Assert(code.Count(c => c == '{') == code.Count(c => c == '}'), $"{rel} has unbalanced braces.");
                    Assert(!Regex.IsMatch(code, @"\?\?\s*0(?:\b|m|f|d|L|UL)", RegexOptions.CultureInvariant), $"{rel} has ?? 0.");
                    Assert(!Regex.IsMatch(code, @"\bcatch\s*(?:\([^)]*\))?\s*\{\s*\}", RegexOptions.CultureInvariant), $"{rel} has empty catch.");
                }
            }
        });
    }

    private static string StripCommentsAndStrings(string source) =>
        Regex.Replace(source, @"(@""(?:""""|[^""])*""|""(?:\\.|[^""\\])*""|'(?:\\.|[^'\\])*')|//[^\r\n]*|/\*[\s\S]*?\*/",
            m => m.Groups[1].Success ? "\"\"" : string.Empty);

    private static string FindRepoRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
            if (File.Exists(Path.Combine(dir.FullName, "HumankindLLMArena.sln")) && Directory.Exists(Path.Combine(dir.FullName, "src")))
                return dir.FullName;
        throw new DirectoryNotFoundException("Could not locate HumankindLLMArena.sln.");
    }

    private static void Assert(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException("SR34SR35ScenarioTests assertion failed: " + message);
    }
}
