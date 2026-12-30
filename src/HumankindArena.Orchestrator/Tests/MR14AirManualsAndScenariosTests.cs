using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace HumankindArena.Orchestrator;

/// <summary>
/// MR-14 Gamma verification suite:
/// - manuals/00..06 stay <= 807 chars/line; manuals/03 and manuals/06 contain all MR-14 Air/Airport/Airlift,
///   ActiveTradeThefts.ArmyGuid, no-tab="battle", NoAirDefenseInTerritory, and IsEmbarked invariants with zero inverted enums.
/// - docs/mr14_scenarios/*.json are 4 valid strict ScenarioPlan specs with unique SHA-256 and TimeoutSeconds,
///   mirroring late_scenarios/t420_e1_airstrike_report.json coordinates on the airstrike spec.
/// - FallbackAudit.cs Roslyn C# rule self-test enforces zero-fallback MP-* and ALW-* controls
///   (retired Python AST subprocess probe in SR-25).
/// - tools/Observer/Src/RecordWatchCore.cs OwnActiveTradeTheftCount isolates own seat and AllocationVerified.
/// </summary>
public static class MR14AirManualsAndScenariosTests
{
    public static void Register(Action<string, Action> run)
    {
        run("MR14-Gamma-1: manuals/03 and manuals/06 Air/Airport/Airlift/ActiveTradeThefts/no-tab=battle sync and <= 807-char cap", () =>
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
            string m06 = File.ReadAllText(Path.Combine(manualsDir, "06_action_tools_and_protocol_reference.md"), Encoding.UTF8);

            string[] requiredM03 =
            {
                "UnitSpawnType.Air = 2",
                "BombardmentAftermathInfo",
                "IsLockedByAirStrike",
                "NoAirDefenseInTerritory",
                "Target territory air-defense preview unavailable.",
                "zero stealth oracle",
                "Domain=Water",
                "IsEmbarked=null",
                "TileIndex=-1",
                "MovementRatio == 1.0",
                "[squadronTerritory] + AdjacentTerritories"
            };
            foreach (string tok in requiredM03)
                Assert(m03.Contains(tok, StringComparison.Ordinal), $"manuals/03 missing MR-14 token '{tok}'.");

            string[] requiredM06 =
            {
                "AirportSpawnSites",
                "ExtraBuiltCityAirports",
                "MR04 P2-3",
                "live-rules.json",
                "tech-tree.json",
                "view_panel(tab=\"military\", targetId=\"battle:<battleGuid>\")",
                "**no** `tab=\"battle\"`",
                "ActiveTradeThefts.ArmyGuid",
                "StealingTradeInfo",
                "world.Tiles[TileIndex].Army",
                "OwnerEmpireIndex == me",
                "State == \"StealingTrade\"",
                "PoolAllocationIndex == slot",
                "OrderFlyTo",
                "MovementRatio == 1.0",
                "1-hop territory coverage",
                "OrderUseAirport",
                "airlift",
                "air_strike",
                "artillery_strike",
                "toggle_squadron_patrol"
            };
            foreach (string tok in requiredM06)
                Assert(m06.Contains(tok, StringComparison.Ordinal), $"manuals/06 missing MR-14 token '{tok}'.");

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

        run("MR14-Gamma-2: docs/mr14_scenarios/*.json are 4 valid strict ScenarioPlan specs with unique SHA-256 and timeouts", () =>
        {
            string root = FindRepoRoot();
            string mr14Dir = Path.Combine(root, "docs", "mr14_scenarios");
            string[] expected =
            {
                "mr14_t356_trade_theft_probe.json",
                "mr14_t420_e1_airlift_use_airport.json",
                "mr14_t420_e1_airstrike_and_aftermath.json",
                "mr14_t420_e1_bombard_aa_zero.json"
            };
            Assert(Directory.Exists(mr14Dir), "docs/mr14_scenarios directory must exist.");
            string[] actual = Directory.GetFiles(mr14Dir, "*.json")
                .Select(p => Path.GetFileName(p)!)
                .OrderBy(n => n, StringComparer.Ordinal)
                .ToArray();
            Assert(actual.SequenceEqual(expected, StringComparer.Ordinal),
                $"Unexpected files in docs/mr14_scenarios: {string.Join(", ", actual)}");

            var plans = new Dictionary<string, ScenarioPlan>(StringComparer.Ordinal);
            var seenSha = new Dictionary<string, string>(StringComparer.Ordinal);
            var seenTimeouts = new HashSet<int>();

            foreach (string file in expected)
            {
                string path = Path.Combine(mr14Dir, file);
                string sha = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path)));
                if (seenSha.TryGetValue(sha, out string? dup))
                    throw new InvalidOperationException($"MR14 assertion failed: duplicate SHA-256 between {dup} and {file} ({sha}).");
                seenSha[sha] = file;

                using var doc = ScenarioPlan.Read(path);
                var plan = JsonSerializer.Deserialize<ScenarioPlan>(doc.RootElement.GetRawText(), ScenarioPlan.Options);
                Assert(plan != null, $"{file} deserialized to null.");
                plan!.Validate();
                Assert(plan.Require.Count == 4, $"{file} must specify verification criteria for all 4 seats.");
                Assert(seenTimeouts.Add(plan.TimeoutSeconds),
                    $"{file} shares duplicate TimeoutSeconds={plan.TimeoutSeconds} with another MR-14 spec.");
                plans[file] = plan;
            }

            // Ensure no SHA-256 or TimeoutSeconds collisions against MR-08..MR-13 specs.
            foreach (string siblingDir in new[] { "mr08_scenarios", "mr09_scenarios", "mr10_scenarios", "mr11_scenarios", "mr12_scenarios", "mr13_scenarios" })
            {
                string fullDir = Path.Combine(root, "docs", siblingDir);
                if (!Directory.Exists(fullDir)) continue;
                foreach (string path in Directory.GetFiles(fullDir, "*.json"))
                {
                    string sha = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path)));
                    Assert(!seenSha.ContainsKey(sha),
                        $"MR-14 scenario collides with {siblingDir}/{Path.GetFileName(path)} ({sha}).");
                    using var doc = JsonDocument.Parse(File.ReadAllText(path, Encoding.UTF8));
                    if (doc.RootElement.TryGetProperty("TimeoutSeconds", out var ts) && ts.TryGetInt32(out int tVal))
                        Assert(!seenTimeouts.Contains(tVal),
                            $"MR-14 scenario shares TimeoutSeconds={tVal} with {siblingDir}/{Path.GetFileName(path)}.");
                }
            }

            const string t356Sha = "e4fceba8a6d6df81fbea5b68bbc77b88705c8fc0bf7d1f8cefa8597d8b53804c";
            const string t420Sha = "8b85d0f687608ddb1b2713b9521d72c074f883ad6602c01f03986d92a6dbb6d4";

            AssertPin(plans["mr14_t420_e1_airlift_use_airport.json"], "auto-save 1819", t420Sha, 420, "mr14_t420_e1_airlift_use_airport.json");
            AssertPin(plans["mr14_t420_e1_airstrike_and_aftermath.json"], "auto-save 1819", t420Sha, 420, "mr14_t420_e1_airstrike_and_aftermath.json");
            AssertPin(plans["mr14_t420_e1_bombard_aa_zero.json"], "auto-save 1819", t420Sha, 420, "mr14_t420_e1_bombard_aa_zero.json");
            AssertPin(plans["mr14_t356_trade_theft_probe.json"], "auto-save 1829", t356Sha, 356, "mr14_t356_trade_theft_probe.json");

            var airstrike = plans["mr14_t420_e1_airstrike_and_aftermath.json"];
            Assert(airstrike.AtHandoff.Count == 2 &&
                   airstrike.AtHandoff[0].Tool == "diplomacy" &&
                   airstrike.AtHandoff[0].Args["empireId"] == "3" &&
                   airstrike.AtHandoff[0].Args["action"] == "DeclareFormalWar" &&
                   airstrike.AtHandoff[1].Tool == "air_command" &&
                   airstrike.AtHandoff[1].Args["op"] == "air_strike" &&
                   airstrike.AtHandoff[1].Args["squadronId"] == "44588" &&
                   airstrike.AtHandoff[1].Args["units"] == "44328,44339" &&
                   airstrike.AtHandoff[1].Args["x"] == "0" &&
                   airstrike.AtHandoff[1].Args["y"] == "7",
                "mr14_t420_e1_airstrike_and_aftermath.json must mirror late_scenarios/t420_e1_airstrike_report.json coordinates.");

            var bombard = plans["mr14_t420_e1_bombard_aa_zero.json"];
            Assert(bombard.AtHandoff.Count == 1 &&
                   bombard.AtHandoff[0].Tool == "diplomacy" &&
                   bombard.AtHandoff[0].Args["action"] == "DeclareFormalWar" &&
                   bombard.AtHandoff[0].Args["empireId"] == "3",
                "mr14_t420_e1_bombard_aa_zero.json must declare formal war E1->E3 for bombard preview.");

            Assert(plans["mr14_t420_e1_airlift_use_airport.json"].Require.Any(r =>
                       r.Seat == 1 && r.BuiltDistricts.Contains("Extension_Base_Airport", StringComparer.Ordinal)),
                "mr14_t420_e1_airlift_use_airport.json must require E1 Extension_Base_Airport.");

            Assert(plans["mr14_t356_trade_theft_probe.json"].Require.Any(r =>
                       r.Seat == 1 && r.RequiredUnitAbilities.Contains("Stealth", StringComparer.Ordinal)),
                "mr14_t356_trade_theft_probe.json must pin T356 E1 Stealth ability.");
        });

        run("MR14-Gamma-3: FallbackAudit.cs Roslyn self-test enforces MP-* and ALW-* controls with zero Python subprocess", () =>
        {
            string root = FindRepoRoot();
            string auditCs = File.ReadAllText(Path.Combine(root, "tools", "PlayerDataAudit", "FallbackAudit.cs"), Encoding.UTF8);
            foreach (string token in new[]
            {
                "internal static bool TestRules(",
                "MP-EMPTY-CATCH",
                "MP-NUM-ZERO",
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

        run("MR14-Gamma-4: RecordWatchCore.cs OwnActiveTradeTheftCount isolates own seat and AllocationVerified", () =>
        {
            string root = FindRepoRoot();
            string rwCore = File.ReadAllText(Path.Combine(root, "tools", "Observer", "Src", "RecordWatchCore.cs"), Encoding.UTF8);
            string rwHuman = File.ReadAllText(Path.Combine(root, "tools", "Observer", "Src", "RecordWatchHuman.cs"), Encoding.UTF8);
            foreach (string token in new[]
            {
                "internal static long? OwnActiveTradeTheftCount(JsonObject? army, long viewer)",
                "if (viewer < 0 || army == null) return null;",
                "\"ActiveTradeThefts\"",
                "\"StealerEmpireIndex\"",
                "\"TileIndex\"",
                "ti >= 0",
                "\"AllocationVerified\"",
                "\"IsStealing\"",
                "\"SetupRemainingTurns\"",
                "sr > 0",
                "\"OwnActiveTradeTheftCount\"",
                "prior >= 0"
            })
            {
                Assert(rwCore.Contains(token, StringComparison.Ordinal),
                    $"RecordWatchCore.cs missing OwnActiveTradeTheftCount guard '{token}'.");
            }
            Assert(rwHuman.Contains("RecordWatchCore.OwnActiveTradeTheftCount(army, n)", StringComparison.Ordinal),
                "RecordWatchHuman.cs must delegate OwnActiveTradeTheftCount to RecordWatchCore.");

            string? obsDll = FindBuiltToolDll(root, "tools/Observer", "HumankindArena.Observer.dll");
            if (obsDll != null)
            {
                var (exitCode, stdout, stderr) = RunDotnetTool(root, obsDll, "--self-test");
                Assert(exitCode == 0 && stdout.Contains("0 failed", StringComparison.Ordinal),
                    $"Observer --self-test failed (exit {exitCode}): {stderr} {stdout}");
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
        using var proc = Process.Start(psi) ?? throw new InvalidOperationException("MR14 assertion failed: Process.Start returned null for dotnet.");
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
        if (!condition) throw new InvalidOperationException("MR14 assertion failed: " + message);
    }
}
