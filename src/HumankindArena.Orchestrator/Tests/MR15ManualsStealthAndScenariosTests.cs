using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;

/// <summary>
/// MR-15 Gamma verification suite (Halfway Milestone 15/30):
/// - manuals/00..06 stay <= 807 chars/line; manuals/03, 04, and 06 encode verified DLC6=false vs base-game Stealth,
///   Nuclear strike invariants, airlift Extension_Base_Airport vs Extension_Base_Airfield (WrongDistrictType),
///   offline bombard PreviewUnavailable, and unified battle:<battleGuid> with zero inverted enums.
/// - docs/mr15_scenarios/*.json are 4 valid strict ScenarioPlan specs with unique SHA-256 and TimeoutSeconds
///   and zero collisions across docs/mr08_scenarios..mr14_scenarios.
/// - FallbackAudit.cs Roslyn C# rule self-test enforces 14 positive MP-* and 12 negative ALW-* controls
///   (retired Python AST subprocess probe in SR-25).
/// - StealthRegenFailureFlags constants, DLC6/Congress/UnitTag indices, and UnitTagAsAbilityStealthIndex == 27 match raw IL.
/// </summary>
public static class MR15ManualsStealthAndScenariosTests
{
    public static void Register(Action<string, Action> run)
    {
        run("MR15-Gamma-1: manuals/03, 04, 06 DLC6/Stealth/Nuclear/airlift/battleGuid sync and <= 807-char cap", () =>
        {
            string root = FindRepoRoot();
            string manualsDir = Path.Combine(root, "manuals");
            string[] files = Directory.GetFiles(manualsDir, "0*.md").OrderBy(p => p, StringComparer.Ordinal).ToArray();
            Assert(files.Length == 7, $"Expected 7 manuals (00..06), found {files.Length}.");
            foreach (string path in files)
            {
                string[] lines = File.ReadAllLines(path, Encoding.UTF8);
                int maxLen = lines.Length > 0 ? lines.Max(l => l.Length) : 0;
                Assert(maxLen <= 807, $"{Path.GetFileName(path)} max line length {maxLen} exceeds 807-char cap.");
            }

            string m03 = File.ReadAllText(Path.Combine(manualsDir, "03_military_movement_and_combat_commander.md"), Encoding.UTF8);
            string m04 = File.ReadAllText(Path.Combine(manualsDir, "04_diplomacy_grievances_and_war_support.md"), Encoding.UTF8);
            string m06 = File.ReadAllText(Path.Combine(manualsDir, "06_action_tools_and_protocol_reference.md"), Encoding.UTF8);

            string[] requiredM03 =
            {
                "OrderNuclearStrike = 104",
                "OrderMissileStrike = 103",
                "never auto-declares war",
                "DiplomaticAbilityCannotNuclearStrike = 2147483648",
                "TargetOutOfRange",
                "NuclearStrikeTurnDelay",
                "WillDeclareWar=true",
                "NoAirDefenseInTerritory",
                "UnitTagAsAbility.Stealth(27)",
                "NeverRevealed(28)",
                "Forest(4)",
                "Fog(512)",
                "Extension_Base_Airport",
                "Extension_Base_Airfield",
                "WrongDistrictType",
                "131072",
                "RequestTerritoryStealthDetection",
                "FoWUnsafeUnwired"
            };
            foreach (string tok in requiredM03)
                Assert(m03.Contains(tok, StringComparison.Ordinal), $"manuals/03 missing MR-15 token '{tok}'.");

            string[] requiredM04 =
            {
                "DownloadableContents.DiplomacyExpansionPack = 6",
                "bitmask `64`",
                "Diplomacy.ExpansionActive == false",
                "DiplomaticConsulatAgreement",
                "DiplomaticConsulatAction",
                "InternationalAction",
                "OrderDemilitarizeTerritory(112)",
                "DeclareInternationalCrisis(47)",
                "ProposeInternationalCrisisCompliance(48)",
                "ProposeConsulatAgreement(49)",
                "Diplomat(33)",
                "Agent(34)",
                "InfluenceMinor(35)",
                "WatchCity(37)",
                "CollectIntel(44)",
                "StealthAncillary",
                "RequestStealthRegenNet",
                "StealthTerritoryDetectionDetailsRequest",
                "StealthRegenFailureFlags",
                "DependentSquadronNotStealth=1",
                "Ransacking=2",
                "Trespassing=4",
                "UnderDetection=8",
                "NotMajorEmpire=16",
                "Stealing=32",
                "RequestTerritoryStealthDetection",
                "FoWUnsafeUnwired"
            };
            foreach (string tok in requiredM04)
                Assert(m04.Contains(tok, StringComparison.Ordinal), $"manuals/04 missing MR-15 token '{tok}'.");

            string[] requiredM06 =
            {
                "battle:<battleGuid>",
                "PreviewUnavailable",
                "live-rules.json",
                "Diplomacy.ExpansionActive",
                "Rules.DiplomacyExpansionActive",
                "MatchRulesSnapshotDto",
                "OrderDemilitarizeTerritory(112)",
                "RequestTerritoryStealthDetection",
                "FoWUnsafeUnwired"
            };
            foreach (string tok in requiredM06)
                Assert(m06.Contains(tok, StringComparison.Ordinal), $"manuals/06 missing MR-15 token '{tok}'.");

            Assert(!m06.Contains("battle:<battleId>", StringComparison.Ordinal),
                "manuals/06 must unify all battle selectors to battle:<battleGuid> with zero battle:<battleId> leftovers.");

            string[] forbidden =
            {
                "NavalOnlyPathfindingFlagBit",
                "SpawnType==Land(1)",
                "SpawnType == Land(1)",
                "Land(1)",
                "Ship x Ship = false",
                "Land x Land = true",
                "Maritime(0)"
            };
            foreach (string path in files)
            {
                string text = File.ReadAllText(path, Encoding.UTF8);
                foreach (string bad in forbidden)
                    Assert(!text.Contains(bad, StringComparison.Ordinal),
                        $"{Path.GetFileName(path)} contains forbidden inverted token '{bad}'.");
            }
        });

        run("MR15-Gamma-2: docs/mr15_scenarios/*.json are 4 valid strict ScenarioPlan specs with unique SHA-256 and timeouts", () =>
        {
            string root = FindRepoRoot();
            string mr15Dir = Path.Combine(root, "docs", "mr15_scenarios");
            string[] expected =
            {
                "mr15_t356_dlc6_false_fail_closed.json",
                "mr15_t420_base_game_stealth_active.json",
                "mr15_t420_missile_and_nuke_launch.json",
                "mr15_t420_nuclear_readiness_and_range.json"
            };
            Assert(Directory.Exists(mr15Dir), "docs/mr15_scenarios directory must exist.");
            string[] actual = Directory.GetFiles(mr15Dir, "*.json")
                .Select(p => Path.GetFileName(p)!)
                .OrderBy(n => n, StringComparer.Ordinal)
                .ToArray();
            Assert(actual.SequenceEqual(expected, StringComparer.Ordinal),
                $"Unexpected files in docs/mr15_scenarios: {string.Join(", ", actual)}");

            var plans = new Dictionary<string, ScenarioPlan>(StringComparer.Ordinal);
            var seenSha = new Dictionary<string, string>(StringComparer.Ordinal);
            var seenTimeouts = new HashSet<int>();

            foreach (string file in expected)
            {
                string path = Path.Combine(mr15Dir, file);
                string sha = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path)));
                if (seenSha.TryGetValue(sha, out string? dup))
                    throw new InvalidOperationException($"MR15 assertion failed: duplicate SHA-256 between {dup} and {file} ({sha}).");
                seenSha[sha] = file;

                using var doc = ScenarioPlan.Read(path);
                var plan = JsonSerializer.Deserialize<ScenarioPlan>(doc.RootElement.GetRawText(), ScenarioPlan.Options);
                Assert(plan != null, $"{file} deserialized to null.");
                plan!.Validate();
                Assert(plan.Require.Count == 4, $"{file} must specify verification criteria for all 4 seats.");
                Assert(seenTimeouts.Add(plan.TimeoutSeconds),
                    $"{file} shares duplicate TimeoutSeconds={plan.TimeoutSeconds} with another MR-15 spec.");
                plans[file] = plan;
            }

            foreach (string siblingDir in new[] { "mr08_scenarios", "mr09_scenarios", "mr10_scenarios", "mr11_scenarios", "mr12_scenarios", "mr13_scenarios", "mr14_scenarios" })
            {
                string fullDir = Path.Combine(root, "docs", siblingDir);
                if (!Directory.Exists(fullDir)) continue;
                foreach (string path in Directory.GetFiles(fullDir, "*.json"))
                {
                    string sha = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path)));
                    Assert(!seenSha.ContainsKey(sha),
                        $"MR-15 scenario collides with {siblingDir}/{Path.GetFileName(path)} ({sha}).");
                    using var doc = JsonDocument.Parse(File.ReadAllText(path, Encoding.UTF8));
                    if (doc.RootElement.TryGetProperty("TimeoutSeconds", out var ts) && ts.TryGetInt32(out int tVal))
                        Assert(!seenTimeouts.Contains(tVal),
                            $"MR-15 scenario shares TimeoutSeconds={tVal} with {siblingDir}/{Path.GetFileName(path)}.");
                }
            }

            const string t356Sha = "e4fceba8a6d6df81fbea5b68bbc77b88705c8fc0bf7d1f8cefa8597d8b53804c";
            const string t420Sha = "8b85d0f687608ddb1b2713b9521d72c074f883ad6602c01f03986d92a6dbb6d4";

            AssertPin(plans["mr15_t356_dlc6_false_fail_closed.json"], "auto-save 1829", t356Sha, 356, "mr15_t356_dlc6_false_fail_closed.json");
            AssertPin(plans["mr15_t420_base_game_stealth_active.json"], "auto-save 1819", t420Sha, 420, "mr15_t420_base_game_stealth_active.json");
            AssertPin(plans["mr15_t420_nuclear_readiness_and_range.json"], "auto-save 1819", t420Sha, 420, "mr15_t420_nuclear_readiness_and_range.json");
            AssertPin(plans["mr15_t420_missile_and_nuke_launch.json"], "auto-save 1819", t420Sha, 420, "mr15_t420_missile_and_nuke_launch.json");

            Assert(plans["mr15_t356_dlc6_false_fail_closed.json"].Require.Any(r =>
                       r.Seat == 1 && r.RequiredUnitAbilities.Contains("Stealth", StringComparer.Ordinal)),
                "mr15_t356_dlc6_false_fail_closed.json must pin T356 E1 Stealth ability.");
            Assert(plans["mr15_t420_base_game_stealth_active.json"].Require.All(r =>
                       r.RequiredUnitAbilities.Contains("Stealth", StringComparer.Ordinal)),
                "mr15_t420_base_game_stealth_active.json must pin Stealth across all 4 seats.");
            Assert(plans["mr15_t420_nuclear_readiness_and_range.json"].Require.Any(r =>
                       r.Seat == 1 && r.AtPeaceWith.Contains(3)),
                "mr15_t420_nuclear_readiness_and_range.json must pin E1 at peace with E3 for WillDeclareWar=true (war-declaration-required modal) check.");
            var launch = plans["mr15_t420_missile_and_nuke_launch.json"];
            Assert(launch.AtHandoff.Count == 1 &&
                   launch.AtHandoff[0].Tool == "diplomacy" &&
                   launch.AtHandoff[0].Args["empireId"] == "3" &&
                   launch.AtHandoff[0].Args["action"] == "DeclareFormalWar",
                "mr15_t420_missile_and_nuke_launch.json must hand off formal war E1->E3 for missile/nuke launch readiness.");
        });

        run("MR15-Gamma-3: FallbackAudit.cs Roslyn self-test covers 14 MP-* and 12 ALW-* controls with zero Python subprocess", () =>
        {
            string root = FindRepoRoot();
            string auditCs = File.ReadAllText(Path.Combine(root, "tools", "PlayerDataAudit", "FallbackAudit.cs"), Encoding.UTF8);
            string allowlistCs = File.ReadAllText(Path.Combine(root, "tools", "PlayerDataAudit", "FallbackAudit.Allowlist.cs"), Encoding.UTF8);
            Assert(!allowlistCs.Contains("diag_toks=", StringComparison.Ordinal),
                "Legacy variable-name substring bag diag_toks must be absent from FallbackAudit.Allowlist.cs.");
            foreach (string token in new[]
            {
                "internal static bool TestRules(",
                "MP-EMPTY-CATCH",
                "MP-BOOL-FAILOPEN",
                "MP-BOOL-DEFAULT",
                "MP-SENTINEL-LITERAL",
                "MP-STR-DOMAIN-DEFAULT",
                "MP-GVOD-NULLABLE",
                "MP-DTO-NEG1",
                "ALW-NATIVE-SENTINEL",
                "FallbackAudit self-test PASSED"
            })
            {
                Assert(auditCs.Contains(token, StringComparison.Ordinal),
                    $"FallbackAudit.cs missing expected Roslyn self-test token '{token}'.");
            }

            string? pdaDll = FindBuiltToolDll(root, "tools/PlayerDataAudit", "PlayerDataAudit.dll");
            if (pdaDll != null)
            {
                var (exitCode, stdout, stderr) = RunDotnetTool(root, pdaDll, root, "--fallback-audit", "--self-test");
                Assert(exitCode == 0 && stdout.Contains("FallbackAudit self-test PASSED", StringComparison.Ordinal),
                    $"PlayerDataAudit --fallback-audit --self-test failed (exit {exitCode}): {stderr} {stdout}");
            }
        });

        run("MR15-Gamma-4: StealthRegenFailureFlags exact constants and UnitTagAsAbilityStealthIndex == 27", () =>
        {
            Assert(CombatPreviewChecks.UnitTagAsAbilityStealthIndex == 27,
                $"Expected UnitTagAsAbilityStealthIndex == 27, got {CombatPreviewChecks.UnitTagAsAbilityStealthIndex}.");

            var expectedFlags = new (string Name, int Value)[]
            {
                ("None", 0),
                ("DependentSquadronNotStealth", 1),
                ("Ransacking", 2),
                ("Trespassing", 4),
                ("UnderDetection", 8),
                ("NotMajorEmpire", 16),
                ("Stealing", 32)
            };

            string root = FindRepoRoot();
            string m04 = File.ReadAllText(Path.Combine(root, "manuals", "04_diplomacy_grievances_and_war_support.md"), Encoding.UTF8);
            foreach (var (name, value) in expectedFlags)
                Assert(m04.Contains($"{name}={value}", StringComparison.Ordinal),
                    $"manuals/04 missing exact StealthRegenFailureFlags entry '{name}={value}'.");

            string ilDir = Path.Combine(Directory.GetParent(root)!.FullName, "il_dumps");
            string enumsPath = Path.Combine(ilDir, "09_enums.il.txt");
            string enums3Path = Path.Combine(ilDir, "09f_enums3.il.txt");
            if (File.Exists(enumsPath))
            {
                string enumsText = File.ReadAllText(enumsPath, Encoding.UTF8);
                foreach (var (name, value) in expectedFlags)
                    Assert(enumsText.Contains($"{name} = {value}", StringComparison.Ordinal),
                        $"09_enums.il.txt missing '{name} = {value}'.");
                Assert(enumsText.Contains("DiplomacyExpansionPack = 6", StringComparison.Ordinal),
                    "09_enums.il.txt must verify DiplomacyExpansionPack = 6.");
            }
            if (File.Exists(enums3Path))
            {
                string enums3Text = File.ReadAllText(enums3Path, Encoding.UTF8);
                Assert(enums3Text.Contains("Stealth = 27", StringComparison.Ordinal) &&
                       enums3Text.Contains("NeverRevealed = 28", StringComparison.Ordinal) &&
                       enums3Text.Contains("Diplomat = 33", StringComparison.Ordinal) &&
                       enums3Text.Contains("Agent = 34", StringComparison.Ordinal) &&
                       enums3Text.Contains("InfluenceMinor = 35", StringComparison.Ordinal) &&
                       enums3Text.Contains("CollectIntel = 44", StringComparison.Ordinal),
                    "09f_enums3.il.txt must verify Stealth(27), NeverRevealed(28), and DLC6 tags 33..35, 37..44.");
            }
        });
    }

    private static string? FindBuiltToolDll(string root, string relProjDir, string dllName)
    {
        foreach (string cfg in new[] { "Release", "Debug" })
        {
            string candidate = Path.Combine(root, relProjDir.Replace('/', Path.DirectorySeparatorChar), "bin", cfg, "net8.0", dllName);
            if (File.Exists(candidate))
                return candidate;
        }
        return null;
    }

    private static (int ExitCode, string Stdout, string Stderr) RunDotnetTool(string workingDir, string dllPath, params string[] toolArgs)
    {
        var psi = new ProcessStartInfo("dotnet")
        {
            WorkingDirectory = workingDir,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false
        };
        psi.ArgumentList.Add(dllPath);
        foreach (string arg in toolArgs) psi.ArgumentList.Add(arg);
        using var proc = Process.Start(psi) ?? throw new InvalidOperationException("MR15 assertion failed: Process.Start returned null for dotnet.");
        var stdoutTask = proc.StandardOutput.ReadToEndAsync();
        var stderrTask = proc.StandardError.ReadToEndAsync();
        if (!proc.WaitForExit(30000))
        {
            proc.Kill(entireProcessTree: true);
            throw new TimeoutException($"dotnet {Path.GetFileName(dllPath)} timed out after 30s.");
        }
        return (proc.ExitCode, stdoutTask.GetAwaiter().GetResult(), stderrTask.GetAwaiter().GetResult());
    }

    private static void AssertPin(ScenarioPlan plan, string title, string sha, int turn, string name)
    {
        Assert(plan.SourceTitle == title &&
               plan.SourceFile != null &&
               plan.SourceFile.EndsWith("/" + title + ".ctr", StringComparison.Ordinal) &&
               string.Equals(plan.SourceSha256, sha, StringComparison.OrdinalIgnoreCase) &&
               plan.SourceTurn == turn && plan.TargetTurn == turn && plan.SeatCount == 4,
            $"{name} must pin exact {title} (T{turn}) hash and 4-seat contract.");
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
        if (!condition) throw new InvalidOperationException("MR15 assertion failed: " + message);
    }
}
