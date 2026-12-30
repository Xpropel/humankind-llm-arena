using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace HumankindArena.Orchestrator;

/// <summary>
/// SR-35 pre-marathon suite verifying both Blitz TimeLimit scenarios (80t full lifecycle and 8t Stage-F crossover),
/// balanced QDQD/DQDQ profiles with MaxRetries=10, global TimeoutSeconds uniqueness, and strict file hygiene.
/// </summary>
public static class SR35PreMarathonTests
{
    private const string DModel = "deepseek-v4.1-flash-1214";
    private const string QModel = "qwen4-max";

    public static void Register(Action<string, Action> run)
    {
        run("SR35-PRE-1: both SR-35 Blitz TimeLimit scenarios share identical rules and unique TimeoutSeconds", () =>
        {
            static ScenarioPlan Load(string path)
            {
                using var doc = ScenarioPlan.Read(path);
                var plan = doc.RootElement.Deserialize<ScenarioPlan>(ScenarioPlan.Options)!;
                plan.Validate();
                return plan;
            }

            string root = FindRepoRoot();
            string sr35Dir = Path.Combine(root, "docs/sr35_scenarios");
            var expected = new[]
            {
                "sr35_full_lifecycle_t1_to_gameover_blitz_manual.json",
                "sr35_stagef_crossover_t1_8turns_blitz_manual.json"
            };
            var actual = Directory.GetFiles(sr35Dir, "*.json").Select(Path.GetFileName).OrderBy(x => x, StringComparer.Ordinal).ToArray();
            Assert(actual.SequenceEqual(expected, StringComparer.Ordinal), "Unexpected docs/sr35_scenarios: " + string.Join(", ", actual));

            var full = Load(Path.Combine(sr35Dir, expected[0]));
            var stageF = Load(Path.Combine(sr35Dir, expected[1]));
            Assert(full.NewGame != null && stageF.NewGame != null &&
                   full.SourceTitle == "" && stageF.SourceTitle == "" &&
                   full.SourceTurn == -1 && stageF.SourceTurn == -1 &&
                   full.TargetTurn == 1 && stageF.TargetTurn == 1 &&
                   full.SeatCount == 4 && stageF.SeatCount == 4 &&
                   full.TimeoutSeconds == 44100 && stageF.TimeoutSeconds == 44400 &&
                   full.Players != null && full.Players.Turns == 80 && full.Players.ManualBattles &&
                   full.Players.Seats.SequenceEqual(new[] { 0, 1, 2, 3 }) &&
                   stageF.Players != null && stageF.Players.Turns == 8 && stageF.Players.ManualBattles &&
                   stageF.Players.Seats.SequenceEqual(new[] { 0, 1, 2, 3 }) &&
                   full.Require.Count == 4 && full.Require.All(r => r.Alive == true) &&
                   stageF.Require.Count == 4 && stageF.Require.All(r => r.Alive == true),
                "SR-35 scenario headers/turns/seats/Alive mismatch.");

            var fng = full.NewGame!;
            var sng = stageF.NewGame!;
            Assert(fng.RequireIdleMenu == sng.RequireIdleMenu &&
                   fng.SlotCount == sng.SlotCount &&
                   fng.WorldSize == sng.WorldSize &&
                   fng.GameSpeed == "Blitz" && sng.GameSpeed == "Blitz" &&
                   fng.Difficulty == "Normal" && sng.Difficulty == "Normal" &&
                   fng.EndGameConditions == "EndGameDefinition_TimeLimit" &&
                   sng.EndGameConditions == "EndGameDefinition_TimeLimit" &&
                   fng.EnableAllAi == true && sng.EnableAllAi == true,
                "SR-35 NewGame settings must match across marathon and Stage-F scenarios.");

            var fex = fng.ExtraGameOptions;
            var sex = sng.ExtraGameOptions;
            Assert(fex != null && sex != null && fex.Count == sex.Count &&
                   fex.All(kv => sex.TryGetValue(kv.Key, out var v) && v == kv.Value) &&
                   fex.GetValueOrDefault("GameOption_PeacefulMode") == "False" &&
                   fex.GetValueOrDefault("GameOption_PollutionEnabled") == "True" &&
                   fex.GetValueOrDefault("GameOption_VassalizationEnabled") == "True" &&
                   fex.GetValueOrDefault("GameOption_MaximumMinorFactor") == "Normal" &&
                   fex.GetValueOrDefault("GameOption_ExclusiveTenets") == "True" &&
                   fex.GetValueOrDefault("GameOption_StartingEra") == "Era0",
                "SR-35 ExtraGameOptions must match identically with non-simplified rules.");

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
            Assert(seen.ContainsKey(44100) && seen.ContainsKey(44400), "Missing TimeoutSeconds 44100/44400.");
        });

        run("SR35-PRE-2: QDQD and DQDQ profiles use MaxRetries=10, RequestTimeout=300, EqualBudget, PTC=true, and zero credentials", () =>
        {
            string dir = Path.Combine(FindRepoRoot(), "docs/sr35_scenarios/profiles");
            var qPath = Path.Combine(dir, "highcap_700k_sr35_blitz_qdqd_ptctrue_manualall.json");
            var dPath = Path.Combine(dir, "highcap_700k_sr35_blitz_dqdq_ptctrue_manualall.json");
            var specs = new (string Path, string[] Models)[]
            {
                (qPath, new[] { QModel, DModel, QModel, DModel }),
                (dPath, new[] { DModel, QModel, DModel, QModel })
            };

            var loaded = new List<ArenaMatchConfig>();
            foreach (var (path, models) in specs)
            {
                string raw = File.ReadAllText(path);
                Assert(!raw.Contains("ApiKey", StringComparison.OrdinalIgnoreCase) &&
                       !Regex.IsMatch(raw, "sk-" + "st-|Bearer\\s+[A-Za-z0-9._-]{16,}", RegexOptions.CultureInvariant),
                    $"{Path.GetFileName(path)} must contain zero credentials.");
                var cfg = ArenaMatchConfig.LoadFromFile(path);
                var clone = cfg.CreateRedactedClone();
                Assert(cfg.RequireManualBattles && cfg.EnableTacticalBattles && cfg.AllowTacticalContinuationAtLimit &&
                       cfg.RequireModelDecisions && cfg.PlayerRoundsPerTurn == 80 && cfg.SoftGateDegradeAfterRound == 52 &&
                       cfg.ContextBudget.ContextWindowTokens == 1_000_000 &&
                       Math.Abs(cfg.ContextBudget.TargetContextUtilizationRatio - 0.7) < 1e-9 &&
                       cfg.ContextBudget.UseDynamicProfileBudget && cfg.ContextBudget.EqualBudgetResearchMode &&
                       !cfg.ContextBudget.HighContextFullDetailMode &&
                       cfg.DefaultModelProfile.MaxRetries == 10 && cfg.DefaultModelProfile.RequestTimeoutSeconds == 300 &&
                       cfg.DefaultModelProfile.ParallelToolCalls && !cfg.DefaultModelProfile.Stream &&
                       clone.ContextBudget.EqualBudgetResearchMode && clone.DefaultModelProfile.MaxRetries == 10,
                    $"{Path.GetFileName(path)} missing SR-35 MaxRetries=10 / EqualBudget / PTC=true / clone invariants.");
                for (int s = 0; s < 4; s++)
                {
                    var p = cfg.ResolveProfileForEmpire(s);
                    bool isQ = models[s] == QModel;
                    Assert(p.Model == models[s] && p.MaxRetries == 10 && p.RequestTimeoutSeconds == 300 &&
                           p.ParallelToolCalls && !p.Stream && p.RequireServedModelMatch &&
                           p.ReasoningEffort == (isQ ? "xhigh" : "max") &&
                           p.MaxOutputTokens == (isQ ? 262144 : 393216) &&
                           p.ThinkingBudget == (isQ ? 262144 : null),
                        $"{Path.GetFileName(path)} seat {s} mismatch.");
                }
                loaded.Add(cfg);
            }

            Assert(loaded[0].RunName != loaded[1].RunName &&
                   loaded[0].PlayerRoundsPerTurn == loaded[1].PlayerRoundsPerTurn &&
                   loaded[0].SoftGateDegradeAfterRound == loaded[1].SoftGateDegradeAfterRound &&
                   loaded[0].ContextBudget.EqualBudgetResearchMode == loaded[1].ContextBudget.EqualBudgetResearchMode,
                "SR-35 QDQD/DQDQ crossover parity mismatch.");
        });

        run("SR35-PRE-3: all SR-35 scenario, profile, and test files satisfy pure LF, zero BOM, line caps, braces, and purity", () =>
        {
            string root = FindRepoRoot();
            var rels = new (string Rel, int Cap)[]
            {
                ("docs/sr35_scenarios/sr35_full_lifecycle_t1_to_gameover_blitz_manual.json", 120),
                ("docs/sr35_scenarios/sr35_stagef_crossover_t1_8turns_blitz_manual.json", 120),
                ("docs/sr35_scenarios/profiles/highcap_700k_sr35_blitz_qdqd_ptctrue_manualall.json", 120),
                ("docs/sr35_scenarios/profiles/highcap_700k_sr35_blitz_dqdq_ptctrue_manualall.json", 120),
                ("src/HumankindArena.Orchestrator/Tests/SR35PreMarathonTests.cs", 200)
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
        if (!condition) throw new InvalidOperationException("SR35PreMarathonTests assertion failed: " + message);
    }
}
