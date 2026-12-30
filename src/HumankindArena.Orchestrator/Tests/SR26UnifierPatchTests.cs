using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;

namespace HumankindArena.Orchestrator
{
    /// <summary>
    /// SR-26 unifier patch suite verifying the tracked credential-free dual 1214/glm-5.4
    /// profile (highcap_700k_dual_1214_glm54.json), docs/sr26_scenarios/*.json contracts,
    /// global TimeoutSeconds uniqueness, and strict zero-secret hygiene.
    /// </summary>
    public static class SR26UnifierPatchTests
    {
        private const int MaxTestLines = 250;
        private const string Model1214 = "deepseek-v4.1-flash-1214";
        private const string ModelGlm = "glm-5.4";
        private static readonly UTF8Encoding Utf8NoBom =
            new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

        public static void Register(Action<string, Action> run)
        {
            run("SR26-UP-1: highcap_700k_dual_1214_glm54.json is credential-free, maxed, and preserves 1M/0.70 budget", () =>
            {
                string root = FindRepoRoot();
                string path = Path.Combine(root, "docs", "sr12_scenarios", "profiles", "highcap_700k_dual_1214_glm54.json");
                string raw = ReadClean(path, 200);
                Assert(!raw.Contains("ApiKey", StringComparison.OrdinalIgnoreCase) &&
                       !raw.Contains("1017", StringComparison.Ordinal) &&
                       !raw.Contains("Bearer ", StringComparison.OrdinalIgnoreCase),
                    "Profile must remain credential-free and omit 1017.");

                var cfg = ArenaMatchConfig.LoadFromFile(path);
                Assert(cfg.RenderMode == "ZeroRender" &&
                       cfg.AllowTacticalContinuationAtLimit &&
                       cfg.ContextBudget.ContextWindowTokens == 1000000 &&
                       Math.Abs(cfg.ContextBudget.TargetContextUtilizationRatio - 0.7) < 0.0001 &&
                       cfg.ContextBudget.EnableHighCapacityPromptBudget &&
                       cfg.ContextBudget.UseDynamicProfileBudget,
                    "Profile must preserve ZeroRender, AllowTacticalContinuationAtLimit, and 1M/0.70 dynamic budget.");

                void CheckSeat(LlmEndpointProfile p, string expectedModel, string label)
                {
                    Assert(p.ProviderName == "XS" &&
                           p.BaseUrl == "https://relay.example.invalid/v1" &&
                           p.Model == expectedModel &&
                           p.ReasoningEffort == "max" &&
                           p.MaxOutputTokens == 393216 &&
                           !p.Stream &&
                           !p.ParallelToolCalls &&
                           p.RequestTimeoutSeconds == 720 &&
                           p.MaxRetries == 8 &&
                           p.RequireServedModelMatch,
                        label + " profile contract mismatch.");
                }
                var redacted = cfg.CreateRedactedClone();
                Assert(redacted.DefaultModelProfile.ApiKey is "" or "****" &&
                       redacted.EmpireModelOverrides.Values.All(v => v.ApiKey is "" or "****"),
                    "Redacted clone must never leak credentials.");

                CheckSeat(cfg.DefaultModelProfile, Model1214, "Default");
                CheckSeat(cfg.EmpireModelOverrides[0], Model1214, "Seat0");
                CheckSeat(cfg.EmpireModelOverrides[1], ModelGlm, "Seat1");
                CheckSeat(cfg.EmpireModelOverrides[2], Model1214, "Seat2");
                CheckSeat(cfg.EmpireModelOverrides[3], ModelGlm, "Seat3");
            });

            run("SR26-UP-2: docs/sr26_scenarios/*.json validate with proven AtHandoff steps and unique TimeoutSeconds", () =>
            {
                string root = FindRepoRoot();
                ReadClean(Path.Combine(root, "src", "HumankindArena.Orchestrator", "Tests", "SR26UnifierPatchTests.cs"), MaxTestLines);

                string sr26Dir = Path.Combine(root, "docs", "sr26_scenarios");
                string[] expected = { "verif_T147_ransack_2turns.json", "verif_T356_nuclear_gothiscandza_4turns.json" };
                string[] actual = Directory.GetFiles(sr26Dir, "*.json").Select(Path.GetFileName).OrderBy(x => x, StringComparer.Ordinal).ToArray()!;
                Assert(expected.SequenceEqual(actual, StringComparer.Ordinal), "Unexpected docs/sr26_scenarios files: " + string.Join(", ", actual));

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

                foreach (string file in expected)
                {
                    string full = Path.Combine(sr26Dir, file);
                    string raw = ReadClean(full, 200);
                    Assert(!raw.Contains("FormalResearchGate", StringComparison.Ordinal), file + " must omit unmapped FormalResearchGate.");
                    using var doc = ScenarioPlan.Read(full);
                    var plan = doc.RootElement.Deserialize<ScenarioPlan>(ScenarioPlan.Options)
                        ?? throw new InvalidOperationException("Null plan " + file);
                    plan.Validate();
                    Assert(plan.Players?.ManualBattles == false, file + " must keep ManualBattles=false.");
                    if (file == "verif_T356_nuclear_gothiscandza_4turns.json")
                    {
                        Assert(plan.TimeoutSeconds == 39600 &&
                               plan.AtHandoff.Count == 5 &&
                               plan.AtHandoff.All(s => s.Tool != "air_command" || s.Args.GetValueOrDefault("op") != "patrol") &&
                               plan.AtHandoff[2].Args.GetValueOrDefault("cityId") == "1550" &&
                               plan.AtHandoff[2].Args.GetValueOrDefault("x") == "3" &&
                               plan.AtHandoff[2].Args.GetValueOrDefault("y") == "22",
                            "T356 Gothiscandza must use 5 steps, cityId=1550 (3,22), and omit patrol=false.");
                    }
                    else
                    {
                        Assert(plan.TimeoutSeconds == 39900 &&
                               plan.AtHandoff.Count == 3 &&
                               plan.AtHandoff[0].Tool == "diplomacy" &&
                               plan.AtHandoff[1].Tool == "move_army" &&
                               plan.AtHandoff[2].Tool == "army_upkeep" &&
                               plan.AtHandoff[2].Args.GetValueOrDefault("op") == "ransack",
                            "T147 ransack must declare war, move army 7783 onto (24,21), and start ransack.");
                    }
                }
            });

            run("SR26-UP-3: Pre-existing SR-25 Haojing spec and default profiles remain intact", () =>
            {
                string root = FindRepoRoot();
                Assert(File.Exists(Path.Combine(root, "docs", "sr25_scenarios", "verif_T356_nuclear_haojing_4turns.json")),
                    "docs/sr25_scenarios/verif_T356_nuclear_haojing_4turns.json must stay untouched.");
                Assert(File.Exists(Path.Combine(root, "docs", "sr12_scenarios", "profiles", "highcap_700k_default.json")),
                    "highcap_700k_default.json must stay untouched.");
                string[] exampleProfiles = Directory.GetFiles(Path.Combine(root, "scripts", "profiles"), "*.example.json");
                Assert(exampleProfiles.Length == 7, "Expected 7 scripts/profiles/*.example.json files, found " + exampleProfiles.Length);
                var exCfg = ArenaMatchConfig.LoadFromFile(Path.Combine(root, "scripts", "profiles", "xs-dual-1214-qwen4.example.json"));
                Assert(new LlmEndpointProfile().MaxRetries == 3 &&
                       exCfg.DefaultModelProfile.MaxRetries == 5 &&
                       exCfg.EmpireModelOverrides.Values.All(p => p.MaxRetries == 5),
                    "OrchestratorConfig MaxRetries=3 and xs-dual-1214-qwen4.example.json MaxRetries=5 must stay untouched.");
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
            if (!cond) throw new InvalidOperationException("SR26-UP assertion failed: " + msg);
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
