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
    /// SR-27 unifier patch suite verifying docs/sr27_scenarios/*.json (unfortified T147
    /// camp &amp; obsidian ransack specs), docs/sr28_scenarios/sr28_T356_elim_continuation_manual_7turns.json
    /// (7-turn ManualAll elimination continuation), global TimeoutSeconds uniqueness, and unchanged
    /// highcap_700k_dual_1214_glm54.json / OrchestratorConfig / example profile invariants.
    /// </summary>
    public static class SR27UnifierPatchTests
    {
        private const int MaxTestLines = 220;
        private const string ExpectedGlmProfileSha =
            "9CB55E2160591EC4C1EA017FD239486770A5324E876A84E77FDF8E1BDACCA6B0";
        private static readonly UTF8Encoding Utf8NoBom =
            new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

        public static void Register(Action<string, Action> run)
        {
            run("SR27-UP-1: docs/sr27_scenarios/*.json and docs/sr28_scenarios/*.json validate with unique TimeoutSeconds", () =>
            {
                string root = FindRepoRoot();
                ReadClean(Path.Combine(root, "src", "HumankindArena.Orchestrator", "Tests", "SR27UnifierPatchTests.cs"), MaxTestLines);

                string sr27Dir = Path.Combine(root, "docs", "sr27_scenarios");
                string[] exp27 = { "verif_T147_ransack_camp_2turns.json", "verif_T147_ransack_obsidian_2turns.json" };
                string[] act27 = Directory.GetFiles(sr27Dir, "*.json").Select(Path.GetFileName).OrderBy(x => x, StringComparer.Ordinal).ToArray()!;
                Assert(exp27.SequenceEqual(act27, StringComparer.Ordinal), "Unexpected docs/sr27_scenarios: " + string.Join(", ", act27));

                string sr28Dir = Path.Combine(root, "docs", "sr28_scenarios");
                string[] exp28 = { "sr28_T356_elim_continuation_manual_7turns.json" };
                string[] act28 = Directory.GetFiles(sr28Dir, "*.json").Select(Path.GetFileName).OrderBy(x => x, StringComparer.Ordinal).ToArray()!;
                Assert(exp28.SequenceEqual(act28, StringComparer.Ordinal), "Unexpected docs/sr28_scenarios: " + string.Join(", ", act28));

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

                ScenarioPlan Load(string dir, string file)
                {
                    string full = Path.Combine(dir, file);
                    string raw = ReadClean(full, 200);
                    Assert(!raw.Contains("FormalResearchGate", StringComparison.Ordinal), file + " must omit unmapped FormalResearchGate.");
                    using var doc = ScenarioPlan.Read(full);
                    var plan = doc.RootElement.Deserialize<ScenarioPlan>(ScenarioPlan.Options)
                        ?? throw new InvalidOperationException("Null plan " + file);
                    plan.Validate();
                    return plan;
                }

                var camp = Load(sr27Dir, "verif_T147_ransack_camp_2turns.json");
                Assert(camp.TimeoutSeconds == 40200 && camp.Players?.Turns == 2 && camp.Players.ManualBattles == false &&
                       camp.AtHandoff.Count == 2 &&
                       camp.AtHandoff[0].Seat == 2 && camp.AtHandoff[0].Tool == "diplomacy" &&
                       camp.AtHandoff[1].Seat == 2 && camp.AtHandoff[1].Tool == "army_upkeep" &&
                       camp.AtHandoff[1].Args.GetValueOrDefault("op") == "ransack" &&
                       camp.AtHandoff[1].Args.GetValueOrDefault("armyId") == "5743" &&
                       camp.AtHandoff[1].Args.GetValueOrDefault("x") == "16" &&
                       camp.AtHandoff[1].Args.GetValueOrDefault("y") == "22",
                    "Camp ransack contract mismatch.");

                var obs = Load(sr27Dir, "verif_T147_ransack_obsidian_2turns.json");
                Assert(obs.TimeoutSeconds == 40500 && obs.Players?.Turns == 2 && obs.Players.ManualBattles == false &&
                       obs.AtHandoff.Count == 3 &&
                       obs.AtHandoff[0].Tool == "diplomacy" &&
                       obs.AtHandoff[1].Tool == "move_army" &&
                       obs.AtHandoff[1].Args.GetValueOrDefault("armyId") == "5743" &&
                       obs.AtHandoff[1].Args.GetValueOrDefault("x") == "17" &&
                       obs.AtHandoff[1].Args.GetValueOrDefault("y") == "21" &&
                       obs.AtHandoff[2].Tool == "army_upkeep" &&
                       obs.AtHandoff[2].Args.GetValueOrDefault("op") == "ransack" &&
                       obs.AtHandoff[2].Args.GetValueOrDefault("x") == "17" &&
                       obs.AtHandoff[2].Args.GetValueOrDefault("y") == "21",
                    "Obsidian ransack contract mismatch.");

                var elim = Load(sr28Dir, "sr28_T356_elim_continuation_manual_7turns.json");
                Assert(elim.TimeoutSeconds == 40800 && elim.Players?.Turns == 7 && elim.Players.ManualBattles == true &&
                       elim.AtHandoff.Count == 0 && elim.SourceTurn == 356 && elim.TargetTurn == 356,
                    "SR-28 T356 elimination continuation contract mismatch.");
            });

            run("SR27-UP-2: highcap_700k_dual_1214_glm54.json, OrchestratorConfig, and example profiles stay unchanged", () =>
            {
                string root = FindRepoRoot();
                string profPath = Path.Combine(root, "docs", "sr12_scenarios", "profiles", "highcap_700k_dual_1214_glm54.json");
                ReadClean(profPath, 200);
                string sha = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(profPath)));
                Assert(sha == ExpectedGlmProfileSha, "highcap_700k_dual_1214_glm54.json changed unexpectedly: " + sha);

                var cfg = ArenaMatchConfig.LoadFromFile(profPath);
                Assert(cfg.EmpireModelOverrides[1].RequestTimeoutSeconds == 720 &&
                       cfg.EmpireModelOverrides[1].MaxRetries == 8 &&
                       cfg.EmpireModelOverrides[3].RequestTimeoutSeconds == 720 &&
                       cfg.EmpireModelOverrides[3].MaxRetries == 8,
                    "glm-5.4 timeout/retry settings drifted.");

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
            if (!cond) throw new InvalidOperationException("SR27-UP assertion failed: " + msg);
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
