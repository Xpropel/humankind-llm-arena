using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

/// <summary>
/// SR-26 city-econ feedback closure tests (SR25B FB#4 NationalProject 0-site gap, SR25B FB#5 RazeDistrict).
/// </summary>
public static class SR26CityEconPatchTests
{
    public static void Register(Action<string, Action> run)
    {
        run("SR26-CEP-1: map_city discloses NationalProject 0-site gap and live cross-city availability", () =>
        {
            const string projDef = "Extension_NationalProject_SpaceRace_Level1";
            EmpireCompleteHumanView BuildView(bool includeGothiscandza)
            {
                var settlements = new List<SettlementCompleteState>
                {
                    new()
                    {
                        SettlementGuid = 6350UL, Name = "Cahokia", Status = "City", IsAbleToProduce = true,
                        AvailableConstructions = new List<AvailableConstructionDto>
                        {
                            new()
                            {
                                DefinitionName = projDef, LocalizedName = "Space Race", Category = "NationalProject",
                                IsAvailable = true, IsPositionable = true, FailureFlags = "None", ProductionCostExact = 938m,
                                ValidPlacementTilesTotalCount = 0, ValidPlacementTiles = new List<DistrictPlacementOptionDto>(),
                                ValidPlacementTileOrder = "EngineTerritoryOrder", ValidPlacementTilesTruncated = false
                            }
                        }
                    },
                    new()
                    {
                        SettlementGuid = 818UL, Name = "Assur", Status = "City", IsAbleToProduce = true,
                        AvailableConstructions = new List<AvailableConstructionDto>
                        {
                            new()
                            {
                                DefinitionName = projDef, LocalizedName = "Space Race", Category = "NationalProject",
                                IsAvailable = false, IsPositionable = true, FailureFlags = "NoValidTileInRegion", ProductionCostExact = 938m,
                                ValidPlacementTilesTotalCount = 0, ValidPlacementTiles = new List<DistrictPlacementOptionDto>(),
                                ValidPlacementTileOrder = "EngineTerritoryOrder", ValidPlacementTilesTruncated = false
                            }
                        }
                    }
                };
                if (includeGothiscandza)
                {
                    settlements.Add(new SettlementCompleteState
                    {
                        SettlementGuid = 1550UL, Name = "Gothiscandza", Status = "City", IsAbleToProduce = true,
                        AvailableConstructions = new List<AvailableConstructionDto>
                        {
                            new()
                            {
                                DefinitionName = projDef, LocalizedName = "Space Race", Category = "NationalProject",
                                IsAvailable = true, IsPositionable = true, FailureFlags = "None",
                                ValidPlacementTilesTotalCount = 9, ValidPlacementTilesTruncated = false
                            }
                        }
                    });
                }
                return new EmpireCompleteHumanView
                {
                    Meta = new TurnMetaAndVictoryState
                    {
                        EmpireIndex = 1, Turn = 357, SandboxFrame = 1850, WorldWidth = 64, WorldHeight = 40,
                        BridgeVersion = ArenaRelease.Current
                    },
                    WondersAndProjects = new WondersAndProjectsState
                    {
                        NationalProjects = new List<NationalProjectDto>(),
                        NationalProjectDefinitions = new List<NationalProjectDefinitionDto>
                        {
                            new()
                            {
                                ViewerEmpireIndex = 1, Family = "NationalProjectFamily_SpaceRace",
                                DefinitionName = projDef, NationalProjectLevel = 1, IsUnlocked = true,
                                IsForbidden = false, CanBuildProjectSite = true, ExclusionRadius = 2, ProductionCostExact = 938m
                            }
                        }
                    },
                    Settlements = settlements
                };
            }

            string cahokiaWithAlt = LiveMapDatabase.ExecuteMapCity(BuildView(true), "6350", projDef, false, false, null, 1);
            Assert(cahokiaWithAlt.Contains("Project Site Gap", StringComparison.Ordinal) &&
                   cahokiaWithAlt.Contains("CatalogueSites=0", StringComparison.Ordinal) &&
                   cahokiaWithAlt.Contains("order=`EngineTerritoryOrder`", StringComparison.Ordinal) &&
                   cahokiaWithAlt.Contains("truncated=`false`", StringComparison.Ordinal) &&
                   cahokiaWithAlt.Contains("ExclusionRadius=2", StringComparison.Ordinal) &&
                   cahokiaWithAlt.Contains("Gothiscandza(cityId=1550, sites=9)", StringComparison.Ordinal),
                $"Expected Project Site Gap diagnostics for Cahokia:\n{cahokiaWithAlt}");

            string assurWithAlt = LiveMapDatabase.ExecuteMapCity(BuildView(true), "818", projDef, false, false, null, 1);
            Assert(assurWithAlt.Contains("This city reports the stage unavailable", StringComparison.Ordinal) &&
                   assurWithAlt.Contains("Gothiscandza(cityId=1550, sites=9)", StringComparison.Ordinal),
                $"Unavailable city must point to eligible own city:\n{assurWithAlt}");

            string cahokiaNone = LiveMapDatabase.ExecuteMapCity(BuildView(false), "6350", projDef, false, false, null, 1);
            Assert(cahokiaNone.Contains("0 own cities report >0 sites in this observation", StringComparison.Ordinal) &&
                   !cahokiaNone.Contains("Gothiscandza", StringComparison.Ordinal),
                $"Zero-site empire must not fabricate eligible cities:\n{cahokiaNone}");
        });

        run("SR26-CEP-2: ConstructibleAction_RazeDistrict honestly discloses no execution tool is exposed", () =>
        {
            var view = new EmpireCompleteHumanView
            {
                Meta = new TurnMetaAndVictoryState { EmpireIndex = 1, Turn = 357, SandboxFrame = 1850, WorldWidth = 64, WorldHeight = 40, BridgeVersion = ArenaRelease.Current },
                Map = new MapVisionState
                {
                    HexTilesIncluded = true,
                    ExploredTerritories = new List<TerritoryCompleteState> { new() { TerritoryIndex = 10, SettlementGuid = 7313UL, OwnerEmpireIndex = 1 } },
                    ExploredHexTiles = new List<HexTileCompleteState> { new() { TileIndex = 65, Column = 1, Row = 1, TerritoryIndex = 10, VisibilityState = "LiveVisible" } }
                },
                Settlements = new List<SettlementCompleteState>
                {
                    new()
                    {
                        SettlementGuid = 7313UL, Name = "Port Royal", Status = "City", IsAbleToProduce = true,
                        MainTerritoryIndex = 10, TileIndex = 65, ObservedConstructionQueueLength = 0,
                        AvailableConstructions = new List<AvailableConstructionDto>
                        {
                            new()
                            {
                                DefinitionName = "ConstructibleAction_RazeDistrict", LocalizedName = "Raze District",
                                Category = "ConstructibleAction", IsAvailable = true, IsPositionable = true,
                                IsEmpireWideConstruction = false, IsSharedParticipation = false,
                                IsArtificialWonder = false, AllowsBoroughExtension = null, ProviderEmpireIndex = -1
                            }
                        }
                    }
                }
            };
            string? code = null;
            string? msg = null;
            try
            {
                EditableQueueToolHandler.MakeQueuePlan(view, "r1", new Dictionary<string, string>
                {
                    ["op"] = "add", ["cityId"] = "7313", ["item"] = "ConstructibleAction_RazeDistrict", ["x"] = "1", ["y"] = "1"
                }, research: false);
            }
            catch (EditableQueueToolHandler.QueueInputException ex) { code = ex.Code; msg = ex.Message; }
            Assert(code == "ActionSiteEvaluationRequired" && msg != null &&
                   msg.Contains("CityActionSites", StringComparison.Ordinal) &&
                   msg.Contains("map_city(cityId=\"7313\", previewItem=\"ConstructibleAction_RazeDistrict\")", StringComparison.Ordinal) &&
                   msg.Contains("LiveVisible", StringComparison.Ordinal) &&
                   msg.Contains("city_admin(op=\"remove_improvement\") accepts built Infrastructures only", StringComparison.Ordinal),
                $"Expected ActionSiteEvaluationRequired guard for unconfirmed RazeDistrict site, got code={code} msg={msg}");

            string root = FindRepoRoot();
            string actionSites = File.ReadAllText(Path.Combine(root, "src/HumankindArena.Orchestrator/Tools/InspectionAndMetaToolHandler.ActionSites.cs"));
            Assert(actionSites.Contains("ConstructibleAction_RazeDistrict, execute via city_queue", StringComparison.Ordinal) &&
                   actionSites.Contains("other ConstructibleAction entries remain preview-only", StringComparison.Ordinal),
                "ActionSites preview must disclose RazeDistrict city_queue execution and preview-only scope for others.");
        });

        run("SR26-CEP-3: modified/created files satisfy EOL, BOM, line caps, braces, and purity", () =>
        {
            string root = FindRepoRoot();
            var targets = new (string Rel, int Cap, bool PureLf)[]
            {
                ("src/HumankindArena.CliHost/Map/MapCityLens.cs", 860, true),
                ("src/HumankindArena.CliHost/Panels/CityBuildMenuFormatters.cs", 860, true),
                ("src/HumankindArena.Orchestrator/Tools/Queues/CityQueueHandler.cs", 300, false),
                ("src/HumankindArena.Orchestrator/Tools/InspectionAndMetaToolHandler.ActionSites.cs", 150, true),
                ("src/HumankindArena.Orchestrator/Tests/SR26CityEconPatchTests.cs", 220, true)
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
        if (!condition) throw new InvalidOperationException("SR26CityEconPatchTests assertion failed: " + message);
    }
}
