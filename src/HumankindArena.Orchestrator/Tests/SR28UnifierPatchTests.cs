using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace HumankindArena.Orchestrator
{
    /// <summary>
    /// SR-28 unifier patch suite verifying docs/sr29_scenarios/sr29_newgame_timelimit_manual.json
    /// (EndGameDefinition_TimeLimit, Blitz, Small, VassalizationEnabled=False, ManualAll), both
    /// credential-free ManualAll profiles (dual 1214/glm-5.4 and 4x1214), global TimeoutSeconds
    /// uniqueness, and unchanged baseline profile / OrchestratorConfig invariants.
    /// </summary>
    public static class SR28UnifierPatchTests
    {
        private const int MaxTestLines = 220;
        private const string Model1214 = "deepseek-v4.1-flash-1214";
        private const string ModelGlm = "glm-5.4";
        private const string ExpectedGlmProfileSha =
            "9CB55E2160591EC4C1EA017FD239486770A5324E876A84E77FDF8E1BDACCA6B0";
        private static readonly UTF8Encoding Utf8NoBom =
            new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

        public static void Register(Action<string, Action> run)
        {
            run("SR28-UP-1: docs/sr29_scenarios/sr29_newgame_timelimit_manual.json validates with unique TimeoutSeconds", () =>
            {
                string root = FindRepoRoot();
                ReadClean(Path.Combine(root, "src", "HumankindArena.Orchestrator", "Tests", "SR28UnifierPatchTests.cs"), MaxTestLines);

                string sr29Dir = Path.Combine(root, "docs", "sr29_scenarios");
                string[] expected = { "sr29_newgame_timelimit_manual.json", "verif_sr29r2_steal_trade_2turns.json" };
                string[] actual = Directory.GetFiles(sr29Dir, "*.json").Select(Path.GetFileName).OrderBy(x => x, StringComparer.Ordinal).ToArray()!;
                Assert(expected.SequenceEqual(actual, StringComparer.Ordinal), "Unexpected docs/sr29_scenarios: " + string.Join(", ", actual));

                var timeouts = new HashSet<int>();
                foreach (string jf in Directory.GetFiles(Path.Combine(root, "docs"), "*.json", SearchOption.AllDirectories))
                {
                    using var doc = JsonDocument.Parse(File.ReadAllText(jf, Utf8NoBom));
                    if (doc.RootElement.ValueKind == JsonValueKind.Object &&
                        doc.RootElement.TryGetProperty("TimeoutSeconds", out var tv) &&
                        tv.ValueKind == JsonValueKind.Number)
                    {
                        Assert(timeouts.Add(tv.GetInt32()), "Duplicate TimeoutSeconds in " + jf);
                    }
                }

                string full = Path.Combine(sr29Dir, expected[0]);
                string raw = ReadClean(full, 200);
                Assert(!raw.Contains("FormalResearchGate", StringComparison.Ordinal), "Must omit unmapped FormalResearchGate.");
                using var planDoc = ScenarioPlan.Read(full);
                var plan = planDoc.RootElement.Deserialize<ScenarioPlan>(ScenarioPlan.Options)
                    ?? throw new InvalidOperationException("Null SR-29 plan.");
                plan.Validate();

                Assert(plan.SourceTitle == "" && plan.SourceTurn == -1 && plan.TargetTurn == 72 &&
                       plan.SeatCount == 4 && plan.TimeoutSeconds == 41100 &&
                       plan.Players?.Turns == 6 && plan.Players.ManualBattles &&
                       plan.AtHandoff.Count == 0 && plan.BeforeHandoff.Count == 0 &&
                       plan.NewGame != null &&
                       plan.NewGame.RequireIdleMenu == true &&
                       plan.NewGame.SlotCount == 4 &&
                       plan.NewGame.WorldSize == "Small" &&
                       plan.NewGame.GameSpeed == "Blitz" &&
                       plan.NewGame.Difficulty == "Easy" &&
                       plan.NewGame.EndGameConditions == "EndGameDefinition_TimeLimit" &&
                       plan.NewGame.EnableAllAi == true &&
                       plan.NewGame.ExtraGameOptions.GetValueOrDefault("GameOption_StartingEra") == "Era0" &&
                       plan.NewGame.ExtraGameOptions.GetValueOrDefault("GameOption_MaximumMinorFactor") == "None" &&
                       plan.NewGame.ExtraGameOptions.GetValueOrDefault("GameOption_PollutionEnabled") == "False" &&
                       plan.NewGame.ExtraGameOptions.GetValueOrDefault("GameOption_VassalizationEnabled") == "False",
                    "SR-29 NewGame TimeLimit ManualAll contract mismatch.");
            });

            run("SR28-UP-2: ManualAll profiles are credential-free, maxed, and keep baseline configs untouched", () =>
            {
                string root = FindRepoRoot();
                string baseProf = Path.Combine(root, "docs", "sr12_scenarios", "profiles", "highcap_700k_dual_1214_glm54.json");
                Assert(Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(baseProf))) == ExpectedGlmProfileSha,
                    "highcap_700k_dual_1214_glm54.json must stay untouched.");

                void CheckProfile(string file, string runName, string[] models)
                {
                    string path = Path.Combine(root, "docs", "sr12_scenarios", "profiles", file);
                    string raw = ReadClean(path, 200);
                    Assert(!raw.Contains("ApiKey", StringComparison.OrdinalIgnoreCase) &&
                           !raw.Contains("1017", StringComparison.Ordinal) &&
                           !raw.Contains("Bearer ", StringComparison.OrdinalIgnoreCase),
                        file + " must remain credential-free and omit 1017.");

                    var cfg = ArenaMatchConfig.LoadFromFile(path);
                    Assert(cfg.RunName == runName &&
                           cfg.RenderMode == "ZeroRender" &&
                           cfg.EnableTacticalBattles &&
                           cfg.RequireManualBattles &&
                           cfg.AllowTacticalContinuationAtLimit &&
                           cfg.RequireModelDecisions &&
                           cfg.ContextBudget.ContextWindowTokens == 1000000 &&
                           Math.Abs(cfg.ContextBudget.TargetContextUtilizationRatio - 0.7) < 0.0001 &&
                           cfg.ContextBudget.EnableHighCapacityPromptBudget &&
                           cfg.ContextBudget.UseDynamicProfileBudget,
                        file + " top-level ManualAll contract mismatch.");

                    var redacted = cfg.CreateRedactedClone();
                    Assert(redacted.DefaultModelProfile.ApiKey is "" or "****" &&
                           redacted.EmpireModelOverrides.Values.All(v => v.ApiKey is "" or "****"),
                        file + " redacted clone leaked credentials.");

                    void CheckSeat(LlmEndpointProfile p, string model, string label)
                    {
                        Assert(p.ProviderName == "XS" &&
                               p.BaseUrl == "https://relay.example.invalid/v1" &&
                               p.Model == model &&
                               p.ReasoningEffort == "max" &&
                               p.MaxOutputTokens == 393216 &&
                               !p.Stream &&
                               !p.ParallelToolCalls &&
                               p.RequestTimeoutSeconds == 720 &&
                               p.MaxRetries == 8 &&
                               p.RequireServedModelMatch,
                            file + " " + label + " endpoint mismatch.");
                    }

                    CheckSeat(cfg.DefaultModelProfile, Model1214, "Default");
                    for (int s = 0; s < 4; s++) CheckSeat(cfg.EmpireModelOverrides[s], models[s], "Seat" + s);
                }

                CheckProfile("highcap_700k_dual_1214_glm54_manualall.json", "xs_dual_1214_glm54_manualall_arena",
                    new[] { Model1214, ModelGlm, Model1214, ModelGlm });
                CheckProfile("highcap_700k_4x1214_manualall.json", "xs_4x1214_manualall_arena",
                    new[] { Model1214, Model1214, Model1214, Model1214 });

                var exCfg = ArenaMatchConfig.LoadFromFile(Path.Combine(root, "scripts", "profiles", "xs-dual-1214-qwen4.example.json"));
                Assert(new LlmEndpointProfile().MaxRetries == 3 &&
                       exCfg.DefaultModelProfile.MaxRetries == 5 &&
                       exCfg.EmpireModelOverrides.Values.All(p => p.MaxRetries == 5),
                    "OrchestratorConfig MaxRetries=3 or example profile MaxRetries=5 drifted.");
            });
        }

        private static string ReadClean(string path, int maxLines)
        {
            Assert(File.Exists(path), "Missing file: " + path);
            byte[] raw = File.ReadAllBytes(path);
            Assert(!(raw.Length >= 3 && raw[0] == 0xEF && raw[1] == 0xBB && raw[2] == 0xBF), "BOM in " + path);
            Assert(!raw.Contains((byte)'\r'), "CR in " + path);
            string text = Utf8NoBom.GetString(raw);
            int lines = text.Length == 0 ? 0 : text.Count(c => c == '\n') + (text.EndsWith('\n') ? 0 : 1);
            Assert(lines <= maxLines, path + " exceeds " + maxLines + " lines (" + lines + ").");
            Assert(!text.Contains("sk-" + "st-", StringComparison.Ordinal), "Secret prefix in " + path);
            return text;
        }

        private static void Assert(bool cond, string msg)
        {
            if (!cond) throw new InvalidOperationException("SR28-UP assertion failed: " + msg);
        }

        private static string FindRepoRoot()
        {
            foreach (string st in new[] { AppContext.BaseDirectory, Directory.GetCurrentDirectory() })
            {
                string? c = st;
                while (!string.IsNullOrEmpty(c))
                {
                    if (File.Exists(Path.Combine(c, "HumankindLLMArena.sln"))) return c;
                    c = Path.GetDirectoryName(c);
                }
            }
            throw new DirectoryNotFoundException("Could not locate HumankindLLMArena.sln.");
        }
    }
}
