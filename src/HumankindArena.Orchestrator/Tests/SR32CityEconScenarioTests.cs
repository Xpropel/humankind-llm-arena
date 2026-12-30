using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace HumankindArena.Orchestrator;

/// <summary>
/// SR-32 city-econ scenario &amp; profile suite:
/// - F03: 6 credential-free balanced 4-seat swap profiles (DDQQ, QQDD, DQDQ, QDQD, DQQD, QDDQ)
///   with Stream=false, ParallelToolCalls=false, 300s/6, ManualAll, and 1M/0.70 dynamic budget.
/// - F11: sr32_newgame_t1_takeover_6turns_manual.json (NewGame T1, EnableAllAi=true, non-simplified rules)
///   and sr32_era2_classical_4seat_manual.json (auto-save 1387.ctr, T28, Era 2 on seats 1..3).
/// </summary>
public static class SR32CityEconScenarioTests
{
    private const string DModel = "deepseek-v4.1-flash-1214";
    private const string QModel = "qwen4-max";

    public static void Register(Action<string, Action> run)
    {
        run("SR32-CEP-1: F03 six balanced seat-swap profiles are credential-free, ManualAll, and match exact assignments", () =>
        {
            string dir = Path.Combine(FindRepoRoot(), "docs/sr32_scenarios/profiles");
            var expected = new (string File, string[] Models)[]
            {
                ("highcap_700k_ddqq_1214_qwen4_manualall.json", new[] { DModel, DModel, QModel, QModel }),
                ("highcap_700k_qqdd_1214_qwen4_manualall.json", new[] { QModel, QModel, DModel, DModel }),
                ("highcap_700k_dqdq_1214_qwen4_manualall.json", new[] { DModel, QModel, DModel, QModel }),
                ("highcap_700k_qdqd_1214_qwen4_manualall.json", new[] { QModel, DModel, QModel, DModel }),
                ("highcap_700k_dqqd_1214_qwen4_manualall.json", new[] { DModel, QModel, QModel, DModel }),
                ("highcap_700k_qddq_1214_qwen4_manualall.json", new[] { QModel, DModel, DModel, QModel })
            };
            var actual = Directory.GetFiles(dir, "*.json").Select(Path.GetFileName).OrderBy(x => x, StringComparer.Ordinal).ToArray();
            Assert(actual.SequenceEqual(expected.Select(e => e.File).OrderBy(x => x, StringComparer.Ordinal)),
                "Unexpected docs/sr32_scenarios/profiles contents: " + string.Join(", ", actual));

            foreach (var (file, models) in expected)
            {
                string path = Path.Combine(dir, file);
                string raw = File.ReadAllText(path);
                Assert(!raw.Contains("ApiKey", StringComparison.OrdinalIgnoreCase) &&
                       !Regex.IsMatch(raw, "sk-" + "st-|Bearer\\s+[A-Za-z0-9._-]{16,}", RegexOptions.CultureInvariant),
                    $"{file} must contain zero credentials.");
                var cfg = ArenaMatchConfig.LoadFromFile(path);
                Assert(cfg.RequireManualBattles && cfg.EnableTacticalBattles && cfg.AllowTacticalContinuationAtLimit &&
                       cfg.RequireModelDecisions && cfg.ContextBudget.ContextWindowTokens == 1_000_000 &&
                       Math.Abs(cfg.ContextBudget.TargetContextUtilizationRatio - 0.7) < 1e-9 &&
                       cfg.ContextBudget.UseDynamicProfileBudget,
                    $"{file} missing ManualAll or 1M/0.70 dynamic budget flags.");
                for (int s = 0; s < 4; s++)
                {
                    var p = cfg.ResolveProfileForEmpire(s);
                    bool isQ = models[s] == QModel;
                    Assert(p.Model == models[s] && !p.Stream && !p.ParallelToolCalls &&
                           p.RequestTimeoutSeconds == 300 && p.MaxRetries == 6 && p.RequireServedModelMatch &&
                           p.ReasoningEffort == (isQ ? "xhigh" : "max") &&
                           p.MaxOutputTokens == (isQ ? 262144 : 393216) &&
                           p.ThinkingBudget == (isQ ? 262144 : null),
                        $"{file} seat {s} model/profile mismatch.");
                }
            }
        });

        run("SR32-CEP-2: F11 SR-32 scenarios validate cleanly with unique TimeoutSeconds, T1 non-simplified rules, and Era 2 Classical seats", () =>
        {
            static ScenarioPlan LoadAndValidate(string path)
            {
                using var doc = ScenarioPlan.Read(path);
                var plan = doc.RootElement.Deserialize<ScenarioPlan>(ScenarioPlan.Options)!;
                plan.Validate();
                return plan;
            }

            string root = FindRepoRoot();
            string sr32Dir = Path.Combine(root, "docs/sr32_scenarios");
            var t1 = LoadAndValidate(Path.Combine(sr32Dir, "sr32_newgame_t1_takeover_6turns_manual.json"));
            Assert(t1.NewGame != null && t1.SourceTitle == "" && t1.SourceTurn == -1 && t1.TargetTurn == 1 &&
                   t1.SeatCount == 4 && t1.TimeoutSeconds == 42000 && t1.NewGame.EnableAllAi == true &&
                   t1.NewGame.Difficulty == "Normal" && t1.NewGame.EndGameConditions == "EndGameDefinition_Standard" &&
                   t1.NewGame.GameSpeed == "Normal" && t1.Players != null && t1.Players.Turns == 6 &&
                   t1.Players.ManualBattles && t1.Players.Seats.SequenceEqual(new[] { 0, 1, 2, 3 }) &&
                   t1.Require.Count == 4 && t1.Require.All(r => r.Alive == true),
                "sr32_newgame_t1_takeover_6turns_manual.json contract mismatch.");
            var ex = t1.NewGame!.ExtraGameOptions;
            Assert(ex != null &&
                   ex.GetValueOrDefault("GameOption_PeacefulMode") == "False" &&
                   ex.GetValueOrDefault("GameOption_PollutionEnabled") == "True" &&
                   ex.GetValueOrDefault("GameOption_VassalizationEnabled") == "True" &&
                   ex.GetValueOrDefault("GameOption_MaximumMinorFactor") == "Normal" &&
                   ex.GetValueOrDefault("GameOption_ExclusiveTenets") == "True" &&
                   ex.GetValueOrDefault("GameOption_StartingEra") == "Era0",
                "sr32_newgame_t1_takeover_6turns_manual.json missing normal non-simplified ExtraGameOptions.");

            var era2 = LoadAndValidate(Path.Combine(sr32Dir, "sr32_era2_classical_4seat_manual.json"));
            Assert(era2.NewGame == null && era2.SourceTitle == "auto-save 1387" && era2.SourceTurn == 28 &&
                   era2.TargetTurn == 28 && era2.SeatCount == 4 && era2.TimeoutSeconds == 42300 &&
                   era2.Players != null && era2.Players.Turns == 3 && era2.Players.ManualBattles &&
                   era2.Players.Seats.SequenceEqual(new[] { 0, 1, 2, 3 }) &&
                   era2.Require.Count == 4 && era2.Require.All(r => r.Alive == true) &&
                   era2.Require.Count(r => r.Era == 2) == 3,
                "sr32_era2_classical_4seat_manual.json contract mismatch.");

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

        run("SR32-CEP-3: SR-32 city-econ files satisfy pure LF, zero BOM, line caps, braces, and purity", () =>
        {
            string root = FindRepoRoot();
            var rels = new (string Rel, int Cap)[]
            {
                ("docs/sr32_scenarios/profiles/highcap_700k_ddqq_1214_qwen4_manualall.json", 120),
                ("docs/sr32_scenarios/profiles/highcap_700k_qqdd_1214_qwen4_manualall.json", 120),
                ("docs/sr32_scenarios/profiles/highcap_700k_dqdq_1214_qwen4_manualall.json", 120),
                ("docs/sr32_scenarios/profiles/highcap_700k_qdqd_1214_qwen4_manualall.json", 120),
                ("docs/sr32_scenarios/profiles/highcap_700k_dqqd_1214_qwen4_manualall.json", 120),
                ("docs/sr32_scenarios/profiles/highcap_700k_qddq_1214_qwen4_manualall.json", 120),
                ("docs/sr32_scenarios/sr32_newgame_t1_takeover_6turns_manual.json", 120),
                ("docs/sr32_scenarios/sr32_era2_classical_4seat_manual.json", 120),
                ("src/HumankindArena.Orchestrator/Tests/SR32CityEconScenarioTests.cs", 200)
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
        if (!condition) throw new InvalidOperationException("SR32CityEconScenarioTests assertion failed: " + message);
    }
}
