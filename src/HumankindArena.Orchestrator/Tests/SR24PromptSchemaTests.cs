using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator;

/// <summary>
/// SR-24 tests covering:
/// - Restored negative/value parity assertions in SbTestResultsPort (8), SbTestRepeatsPort (2),
///   and SbTestForwardingPort (seat=false non-integer guard + strongly typed long seat).
/// - Read-only preflight verification of the 6 target SR-24 live scenarios plus highcap_700k_default.json.
/// - Hygiene / 500L / 1000L / LF / no-BOM / strict purity gates across all SR-24 files.
/// </summary>
public static class SR24PromptSchemaTests
{
    private static readonly string[] PortFiles =
    {
        "tools/ScenarioBank/Src/SbTestResultsPort.cs",
        "tools/ScenarioBank/Src/SbTestRepeatsPort.cs",
        "tools/ScenarioBank/Src/SbTestForwardingPort.cs"
    };

    public static void Register(Action<string, Action> run)
    {
        run("SR24-1: SbTestResultsPort restores all 8 missing negative/value checks plus csvCell/armCls pins", () =>
        {
            string src = File.ReadAllText(Path.Combine(FindRepoRoot(), PortFiles[0]), Encoding.UTF8);
            string[] pins =
            {
                "\"E1 Money values\"",
                "JsonValue.Create(double.NaN)",
                "(\"ReachedStop\", new JsonArray(true, false))",
                "(\"Checks\", new JsonArray())",
                "(\"Model\", \"Y\")",
                "[\"user text\"] = 1",
                "[\"api_key\"] = 1",
                "[\"Before\"]![\"Money\"] = 5",
                "armCls=i=>String.fromCharCode(65+(i%12))"
            };
            foreach (string pin in pins)
                Assert(src.Contains(pin, StringComparison.Ordinal), $"SbTestResultsPort.cs missing restored check '{pin}'.");
        });

        run("SR24-2: SbTestRepeatsPort restores Plan.SourceSha256 mismatch and wrong-Failures assertions", () =>
        {
            string src = File.ReadAllText(Path.Combine(FindRepoRoot(), PortFiles[1]), Encoding.UTF8);
            Assert(src.Contains("badSha[\"Plan\"]![\"SourceSha256\"] = new string('f', 64);", StringComparison.Ordinal) &&
                   src.Contains("mismatch rejected: Plan.SourceSha256", StringComparison.Ordinal) &&
                   src.Contains("badFailure[\"Failures\"] = new JsonArray(\"Turn changed\");", StringComparison.Ordinal) &&
                   src.Contains("wrong failure message ineligible", StringComparison.Ordinal),
                "SbTestRepeatsPort.cs missing restored SourceSha256 or Turn-changed assertions.");
        });

        run("SR24-3: SbTestForwardingPort enforces non-bool seat=false guard matching strongly typed BankPort.CheckPayload", () =>
        {
            string root = FindRepoRoot();
            string fwd = File.ReadAllText(Path.Combine(root, PortFiles[2]), Encoding.UTF8);
            string bank = File.ReadAllText(Path.Combine(root, "tools/ScenarioBank/Src/BankPort.cs"), Encoding.UTF8);
            Assert(fwd.Contains("ScenarioJson.IsExactInt(JsonValue.Create(false), out _)", StringComparison.Ordinal) &&
                   fwd.Contains("seat=false rejected as exact integer", StringComparison.Ordinal) &&
                   bank.Contains("public static void CheckPayload(byte[] raw, JsonObject record, long seat)", StringComparison.Ordinal),
                "seat=false non-integer guard or long-seat signature missing.");
        });

        run("SR24-4: 6 target live scenarios and highcap_700k_default.json pass strict preflight validation", () =>
        {
            string root = FindRepoRoot();
            string secretPrefix = "sk-" + "st-";
            string[] scenarios =
            {
                "docs/sr21_scenarios/cov_T356_nuclear_silos_war_3turns.json",
                "docs/sr21_scenarios/cov_T147_merchant_5turns.json",
                "docs/sr12_scenarios/ctrl_T254_manual.json",
                "docs/sr12_scenarios/ctrl_T254_choice.json",
                "docs/sr12_scenarios/xover_T147_armA.json",
                "docs/sr12_scenarios/xover_T147_armB.json"
            };
            var timeoutCounts = new Dictionary<int, int>();
            foreach (string dir in Directory.GetDirectories(Path.Combine(root, "docs"), "sr*_scenarios"))
            {
                foreach (string file in Directory.GetFiles(dir, "*.json"))
                {
                    var p = JsonSerializer.Deserialize<ScenarioPlan>(File.ReadAllText(file, Encoding.UTF8), ScenarioPlan.Options);
                    if (p != null)
                        timeoutCounts[p.TimeoutSeconds] = timeoutCounts.TryGetValue(p.TimeoutSeconds, out int c) ? c + 1 : 1;
                }
            }
            var seenTimeouts = new HashSet<int>();
            foreach (string rel in scenarios)
            {
                string raw = File.ReadAllText(Path.Combine(root, rel), Encoding.UTF8);
                Assert(!raw.Contains(secretPrefix, StringComparison.Ordinal) && !raw.Contains("1017", StringComparison.Ordinal),
                    $"{rel} contains secret or deprecated 1017 reference.");
                var plan = JsonSerializer.Deserialize<ScenarioPlan>(raw, ScenarioPlan.Options)!;
                plan.Validate();
                Assert(seenTimeouts.Add(plan.TimeoutSeconds) && timeoutCounts[plan.TimeoutSeconds] == 1,
                    $"{rel} TimeoutSeconds={plan.TimeoutSeconds} is not unique.");
            }

            string profPath = Path.Combine(root, "docs/sr12_scenarios/profiles/highcap_700k_default.json");
            string profRaw = File.ReadAllText(profPath, Encoding.UTF8);
            Assert(!profRaw.Contains(secretPrefix, StringComparison.Ordinal) && !profRaw.Contains("1017", StringComparison.Ordinal),
                "highcap_700k_default.json contains secret or 1017.");
            var cfg = ArenaMatchConfig.LoadFromFile(profPath);
            var p1214 = EmpireTurnToolSession.ResolvePromptPolicy(cfg.ContextBudget, cfg.ResolveProfileForEmpire(0), 36_000);
            var pQwen = EmpireTurnToolSession.ResolvePromptPolicy(cfg.ContextBudget, cfg.ResolveProfileForEmpire(1), 36_000);
            Assert(cfg.ContextBudget.UseDynamicProfileBudget &&
                   p1214.TargetUserPromptChars == 420_578 && p1214.ContinuationHardBudgetChars == 981_348 &&
                   pQwen.TargetUserPromptChars == 515_789 && pQwen.ContinuationHardBudgetChars == 1_203_509,
                "highcap_700k_default.json did not resolve expected 570,784t / 700,000t policies.");
        });

        run("SR24-5: SR-24 files satisfy 500L/1000L caps, pure LF, no-BOM, and strict purity gates", () =>
        {
            string root = FindRepoRoot();
            string[] forbidden =
            {
                "?" + "? 0",
                "= " + "-1",
                "?" + "? int.MaxValue",
                "catch" + " { }",
                "catch" + " {}",
                "GetValue" + "OrDefault(",
                "GetValue<" + "int>()",
                "GetValue<" + "bool>()",
                "GetValue<" + "long>()",
                "GetValue<" + "double>()",
                "GetValue<" + "decimal>()",
                "GetValue<" + "JsonElement>()"
            };
            var targets = new (string Rel, int MaxLines)[]
            {
                (PortFiles[0], 500),
                (PortFiles[1], 500),
                (PortFiles[2], 500),
                ("src/HumankindArena.Orchestrator/Tests/SR24PromptSchemaTests.cs", 1000)
            };
            foreach (var (rel, maxLines) in targets)
            {
                byte[] raw = File.ReadAllBytes(Path.Combine(root, rel));
                Assert(!(raw.Length >= 3 && raw[0] == 0xEF && raw[1] == 0xBB && raw[2] == 0xBF), $"{rel} has BOM.");
                string text = Encoding.UTF8.GetString(raw);
                Assert(!text.Contains('\r'), $"{rel} must use pure LF.");
                int lines = text.Split('\n').Length - (text.EndsWith('\n') ? 1 : 0);
                Assert(lines <= maxLines, $"{rel} exceeds {maxLines}L ({lines}).");
                foreach (string bad in forbidden)
                    Assert(!text.Contains(bad, StringComparison.Ordinal), $"{rel} contains '{bad}'.");
            }
        });
    }

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "HumankindLLMArena.sln")))
                return dir.FullName;
            dir = dir.Parent;
        }
        throw new InvalidOperationException($"Could not locate HumankindLLMArena.sln above {AppContext.BaseDirectory}.");
    }

    private static void Assert(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException("ASSERTION FAILED: " + message);
    }
}
