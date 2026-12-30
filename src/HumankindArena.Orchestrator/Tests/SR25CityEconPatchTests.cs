using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator;

/// <summary>
/// SR-25 city-econ feedback closure tests:
/// - SR25-CEP-1: CityBuildMenuFormatters surfaces live silo-ready counts and blocker hints (0 silos in city /
///   empire silo coords / full spawn occupancy) across full and compact city menus with zero hardcoded city IDs.
/// - SR25-CEP-2: City overview and dynamics disclose 'Stationed Units' using live StabilityPerStationedUnit.
/// - SR25-CEP-3: Touched files obey exact EOL (CRLF for SettlementPanels.cs), 0 BOM, line caps, braces, purity.
/// </summary>
public static class SR25CityEconPatchTests
{
    public static void Register(Action<string, Action> run)
    {
        run("SR25-CEP-1: CityBuildMenuFormatters surfaces live missile-silo readiness and blocker hints", () =>
        {
            const int width = 64;
            int SiloTile(int x, int y) => y * width + x;
            var view = new EmpireCompleteHumanView
            {
                Meta = new TurnMetaAndVictoryState
                {
                    EmpireIndex = 1, Turn = 356, SandboxFrame = 1829, WorldWidth = width, WorldHeight = 40,
                    BridgeVersion = ArenaRelease.Current
                },
                Military = new MilitaryCompleteState
                {
                    MissileSiloTileIndices = new List<int> { SiloTile(44, 19), SiloTile(72 % width, 9) },
                    OwnSquadrons = new List<SquadronCompleteState>
                    {
                        new() { SquadronGuid = 42350UL, OwnerEmpireIndex = 1, TileIndex = SiloTile(72 % width, 9), UnitCount = 8 }
                    }
                },
                Settlements = new List<SettlementCompleteState>
                {
                    new()
                    {
                        SettlementGuid = 949UL, Name = "Haojing", Status = "City", IsAbleToProduce = true,
                        Districts = new List<DistrictCompleteState>
                        {
                            new() { TileIndex = SiloTile(44, 19), DistrictType = "Extension", DefinitionName = "Extension_Base_MissileSilo", Status = "None" }
                        },
                        AvailableConstructions = new List<AvailableConstructionDto>
                        {
                            new()
                            {
                                DefinitionName = "AirUnit_Era6_Common_NuclearWarheads", LocalizedName = "Nuclear Warhead",
                                Category = "Unit", IsAvailable = true, IsPositionable = false, ProductionCostExact = 1200m
                            }
                        }
                    },
                    new()
                    {
                        SettlementGuid = 2687UL, Name = "Carthage", Status = "City", IsAbleToProduce = true,
                        Districts = new List<DistrictCompleteState>
                        {
                            new() { TileIndex = SiloTile(72 % width, 9), DistrictType = "Extension", DefinitionName = "Extension_Base_MissileSilo", Status = "None" }
                        },
                        AvailableConstructions = new List<AvailableConstructionDto>
                        {
                            new()
                            {
                                DefinitionName = "AirUnit_Era6_Common_NuclearWarheads", LocalizedName = "Nuclear Warhead",
                                Category = "Unit", IsAvailable = false, IsPositionable = false,
                                FailureFlags = "SettlementSpawnLocationIsFull", ProductionCostExact = 1200m
                            }
                        }
                    },
                    new()
                    {
                        SettlementGuid = 818UL, Name = "Luoyang", Status = "City", IsAbleToProduce = true,
                        AvailableConstructions = new List<AvailableConstructionDto>
                        {
                            new()
                            {
                                DefinitionName = "AirUnit_Era6_Common_NuclearWarheads", LocalizedName = "Nuclear Warhead",
                                Category = "Unit", IsAvailable = false, IsPositionable = false,
                                FailureFlags = "NoMissileSpawnPointAvailable", ProductionCostExact = 1200m
                            }
                        }
                    }
                }
            };

            string haojingFull = EnginePanelInspector.InspectPanel(view, "cities", "949:units");
            string haojingCompact = EnginePanelInspector.InspectPanel(view, "cities", "949:units:compact");
            Assert(haojingFull.Contains("[silo-ready: 1 silo(s) in city, 1 empty]", StringComparison.Ordinal) &&
                   haojingCompact.Contains("[silo-ready: 1 silo(s) in city, 1 empty]", StringComparison.Ordinal),
                $"Ready city must show live silo-ready badge in full & compact menus:\n{haojingFull}\n---\n{haojingCompact}");

            string luoyangFull = EnginePanelInspector.InspectPanel(view, "cities", "818:units");
            string luoyangCompact = EnginePanelInspector.InspectPanel(view, "cities", "818:units:compact");
            Assert(luoyangFull.Contains("0 silos in city", StringComparison.Ordinal) &&
                   luoyangFull.Contains("(44,19)", StringComparison.Ordinal) &&
                   luoyangFull.Contains("Haojing", StringComparison.Ordinal) &&
                   luoyangCompact.Contains("0 silos in city", StringComparison.Ordinal),
                $"Silo-less city must show 0 silos in city and point to live empire silo:\n{luoyangFull}\n---\n{luoyangCompact}");

            string carthageFull = EnginePanelInspector.InspectPanel(view, "cities", "2687:units");
            Assert(carthageFull.Contains("SettlementSpawnLocationIsFull", StringComparison.Ordinal) &&
                   carthageFull.Contains("in-city spawn slot full", StringComparison.Ordinal) &&
                   carthageFull.Contains("squadronId=42350", StringComparison.Ordinal),
                $"Occupied-silo city must surface occupying squadron hint:\n{carthageFull}");
        });

        run("SR25-CEP-2: City panel and dynamics clarify Stationed Units using live StabilityPerStationedUnit", () =>
        {
            var city = new SettlementCompleteState
            {
                SettlementGuid = 500UL, Name = "Brasilia", Status = "City",
                StabilityCurrent = 90f, StabilityTarget = 100f,
                LiveMeasures = new SettlementLiveMeasuresDto { StabilityPerStationedUnit = 10f },
                StabilityTooltipBreakdown = new List<PropertyBreakdownLineDto>
                {
                    new() { Label = "+150 from Stationed Units", Gain = 150f, GainExact = 150m, BaseValue = "Standard", BaseValueCode = 0 }
                }
            };
            var view = new EmpireCompleteHumanView
            {
                Meta = new TurnMetaAndVictoryState { EmpireIndex = 2, Turn = 247, BridgeVersion = ArenaRelease.Current },
                Settlements = new List<SettlementCompleteState> { city }
            };

            string panel = EnginePanelInspector.InspectPanel(view, "cities", "500:overview");
            Assert(panel.Contains("'Stationed Units' counts own units inside this settlement's territories, not only the city tile", StringComparison.Ordinal) &&
                   panel.Contains("live StabilityPerStationedUnit=10", StringComparison.Ordinal),
                $"City overview must clarify Stationed Units with live value:\n{panel}");

            city.StabilityTooltipBreakdown = new List<PropertyBreakdownLineDto>
            {
                new() { Label = "+40 Base", Gain = 40f, GainExact = 40m, BaseValue = "Standard", BaseValueCode = 0 }
            };
            string noStationed = EnginePanelInspector.InspectPanel(view, "cities", "500:overview");
            Assert(!noStationed.Contains("'Stationed Units' counts own units", StringComparison.Ordinal),
                $"Note must be omitted when Stationed Units line is absent:\n{noStationed}");
        });

        run("SR25-CEP-3: modified/created files satisfy EOL, BOM, line caps, braces, and purity", () =>
        {
            string root = FindRepoRoot();
            var targets = new (string Rel, int Cap, bool PureLf)[]
            {
                ("src/HumankindArena.CliHost/Panels/CityBuildMenuFormatters.cs", 860, true),
                ("src/HumankindArena.CliHost/Panels/SettlementDynamics.cs", 960, true),
                ("src/HumankindArena.CliHost/Panels/SettlementPanels.cs", 970, false),
                ("src/HumankindArena.Orchestrator/Tests/SR25CityEconPatchTests.cs", 250, true)
            };
            foreach (var (rel, cap, pureLf) in targets)
            {
                string full = Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar));
                byte[] bytes = File.ReadAllBytes(full);
                Assert(!(bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF),
                    $"{rel} must not contain a UTF-8 BOM.");
                string raw = Encoding.UTF8.GetString(bytes);
                if (pureLf) Assert(!raw.Contains('\r'), $"{rel} must remain pure LF.");
                else Assert(raw.Contains("\r\n", StringComparison.Ordinal), $"{rel} must preserve CRLF.");
                int lines = raw.Split('\n').Length - (raw.EndsWith("\n", StringComparison.Ordinal) ? 1 : 0);
                Assert(lines <= cap, $"{rel} exceeded line cap: {lines}/{cap}.");
                string code = StripCommentsAndStrings(raw);
                Assert(code.Count(c => c == '{') == code.Count(c => c == '}'), $"{rel} has unbalanced braces.");
                Assert(!Regex.IsMatch(code, @"\?\?\s*0(?:\b|m|f|d|L|UL)", RegexOptions.CultureInvariant),
                    $"{rel} contains forbidden null-coalesce zero.");
                Assert(!Regex.IsMatch(code, @"\bcatch\s*(?:\([^)]*\))?\s*\{\s*\}", RegexOptions.CultureInvariant),
                    $"{rel} contains forbidden empty catch.");
            }
        });
    }

    private static string StripCommentsAndStrings(string source) =>
        Regex.Replace(
            source,
            @"(@""(?:""""|[^""])*""|""(?:\\.|[^""\\])*""|'(?:\\.|[^'\\])*')|//[^\r\n]*|/\*[\s\S]*?\*/",
            m => m.Groups[1].Success ? "\"\"" : string.Empty);

    private static string FindRepoRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "HumankindLLMArena.sln")) &&
                Directory.Exists(Path.Combine(dir.FullName, "src")))
                return dir.FullName;
        }
        throw new DirectoryNotFoundException("Could not locate HumankindLLMArena.sln.");
    }

    private static void Assert(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException("SR25CityEconPatchTests assertion failed: " + message);
    }
}
