using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;

/// <summary>
/// SR-29 city-econ patch tests:
/// - SR28r2B4 FB#2: city_admin schema clarifies remove_improvement applies to built Infrastructures only
///   and no raze_district / ConstructibleAction_RazeDistrict tool is exposed.
/// - SR28r2B4 FB#1: AffinityChoicePanel.Guide clarifies Farmer cities share a single empire cooldown
///   (single use per cooldown; zero hardcoded turn counts).
/// </summary>
public static class SR29CityEconPatchTests
{
    public static void Register(Action<string, Action> run)
    {
        run("SR29-CEP-1: SR28r2B4 FB#2 city_admin schema states remove_improvement is Infrastructure-only and routes RazeDistrict to city_queue", () =>
        {
            string json = JsonSerializer.Serialize(TurnToolCatalog.AllSpecs["city_admin"].OpenAiDefinition);
            Assert(json.Contains("built Infrastructures only", StringComparison.Ordinal) &&
                   json.Contains("ConstructibleAction_RazeDistrict", StringComparison.Ordinal) &&
                   json.Contains("CityActionSites", StringComparison.Ordinal),
                $"city_admin schema missing RazeDistrict routing note:\n{json}");
        });

        run("SR29-CEP-2: SR28r2B4 FB#1 Farmer affinity guide states cities are single-use alternatives under shared empire cooldown", () =>
        {
            var view = new EmpireCompleteHumanView
            {
                Meta = new TurnMetaAndVictoryState
                {
                    GameId = "sr29-g", LoadId = "sr29-l", EmpireIndex = 1, Turn = 247, SandboxFrame = 100,
                    IsAlive = true, NumberOfMajorEmpires = 4, WorldWidth = 64, WorldHeight = 40,
                    BridgeVersion = ArenaRelease.Current
                },
                Settlements = new List<SettlementCompleteState>
                {
                    new() { SettlementGuid = 2687UL, Name = "Konstantiniyye", Status = "City" },
                    new() { SettlementGuid = 2688UL, Name = "Burusa", Status = "City" }
                },
                EraAndCulture = new EraAndCultureState
                {
                    AffinityOrientation = "Agrarian",
                    AffinityTargets = new AffinityChoiceSet
                    {
                        ViewerEmpireIndex = 1, Turn = 247, SandboxFrame = 100,
                        Ability = AffinityChoices.Farmer,
                        Targets = new List<AffinityChoice>
                        {
                            new() { TargetId = 2687UL, FailureFlags = "None", CooldownTurns = 0 },
                            new() { TargetId = 2688UL, FailureFlags = "None", CooldownTurns = 0 }
                        }
                    }
                }
            };
            string guide = AffinityChoicePanel.Guide(view);
            Assert(guide.Contains("Cities are alternatives (single use per cooldown; shared empire cooldown applies across remaining cities)", StringComparison.Ordinal) &&
                   !Regex.IsMatch(guide, @"\b\d+t\b", RegexOptions.CultureInvariant),
                $"Farmer affinity guide missing shared-cooldown wording or leaked hardcoded turn count:\n{guide}");
        });

        run("SR29-CEP-3: modified/created SR-29 city-econ files satisfy EOL, BOM, line caps, braces, and purity", () =>
        {
            string root = FindRepoRoot();
            var targets = new (string Rel, int Cap, bool PureLf)[]
            {
                ("src/HumankindArena.Orchestrator/Tools/Catalog/SettlementAndEconomyToolDefs.cs", 970, false),
                ("src/HumankindArena.CliHost/Panels/AffinityChoicePanel.cs", 250, true),
                ("src/HumankindArena.Orchestrator/Tests/SR29CityEconPatchTests.cs", 160, true)
            };
            foreach (var (rel, cap, pureLf) in targets)
            {
                byte[] bytes = File.ReadAllBytes(Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar)));
                Assert(!(bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF), $"{rel} has UTF-8 BOM.");
                string raw = Encoding.UTF8.GetString(bytes);
                if (pureLf) Assert(!raw.Contains('\r'), $"{rel} must remain pure LF.");
                else Assert(raw.Contains("\r\n", StringComparison.Ordinal), $"{rel} must preserve CRLF.");
                int lines = raw.Split('\n').Length - (raw.EndsWith("\n", StringComparison.Ordinal) ? 1 : 0);
                Assert(lines <= cap, $"{rel} exceeded line cap: {lines}/{cap}.");
                string code = StripCommentsAndStrings(raw);
                Assert(code.Count(c => c == '{') == code.Count(c => c == '}'), $"{rel} has unbalanced braces.");
                Assert(!Regex.IsMatch(code, @"\?\?\s*0(?:\b|m|f|d|L|UL)", RegexOptions.CultureInvariant), $"{rel} has ?? 0.");
                Assert(!Regex.IsMatch(code, @"\bcatch\s*(?:\([^)]*\))?\s*\{\s*\}", RegexOptions.CultureInvariant), $"{rel} has empty catch.");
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
        if (!condition) throw new InvalidOperationException("SR29CityEconPatchTests assertion failed: " + message);
    }
}
