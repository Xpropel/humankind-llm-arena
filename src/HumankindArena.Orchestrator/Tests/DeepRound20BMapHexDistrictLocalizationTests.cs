using System;
using System.Collections.Generic;
using System.IO;
using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator;

public static class DeepRound20BMapHexDistrictLocalizationTests
{
    private static void Assert(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException(message);
    }

    private static string FindRepoRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "HumankindLLMArena.sln")) &&
                Directory.Exists(Path.Combine(dir.FullName, "src")))
                return dir.FullName;
        }
        throw new DirectoryNotFoundException("Could not locate HumankindLLMArena.sln root from test base directory.");
    }

    private static EmpireCompleteHumanView BuildBaseView(string bridgeVersion = "0.6.17", int seat = 0, int width = 76, int height = 43) =>
        new()
        {
            Meta = new TurnMetaAndVictoryState
            {
                BridgeVersion = bridgeVersion,
                GameId = "game-r20b",
                LoadId = "load-r20b",
                SandboxFrame = 2002,
                Turn = 366,
                WorldWidth = width,
                WorldHeight = height,
                WorldWrap = true,
                EmpireIndex = seat,
                EmpireName = $"Empire{seat}",
                NumberOfMajorEmpires = 4,
                IsAlive = true
            },
            EraAndCulture = new EraAndCultureState
            {
                CurrentEraIndex = 6,
                CurrentFactionName = "Civilization_Era6_Contemporary",
                CurrentFactionLocalizedName = "Contemporary"
            }
        };

    private static HexTileCompleteState MakeHex(int col, int row, int terrIdx, string districtName, string visibility = "LiveVisible", int width = 76) =>
        new()
        {
            TileIndex = row * width + col,
            Column = col,
            Row = row,
            TerritoryIndex = terrIdx,
            VisibilityState = visibility,
            TerrainType = "TerrainType_Prairie",
            Elevation = 3,
            MovementType = "Ground",
            MovementCost = 1f,
            NodeFlags = "CanGoThrough, Stoppable",
            DistrictName = districtName,
            BaseFims = new FimsDto { Food = 1f, Industry = 1f }
        };

    public static void Run(ref int passed, ref int failed)
    {
        int localPassed = passed;
        int localFailed = failed;
        Run((name, test) =>
        {
            try
            {
                test();
                localPassed++;
                Console.WriteLine($"  [PASS] {name}");
            }
            catch (Exception ex)
            {
                localFailed++;
                Console.WriteLine($"  [FAIL] {name} -> {ex.Message}\n{ex.StackTrace}");
            }
        });
        passed = localPassed;
        failed = localFailed;
    }

    public static void Run(Action<string, Action> runTest)
    {
        runTest("DeepR20B-1: map_hex localizes Extension_Base_Industry (Makers Quarter), Extension_Base_PublicOrder (Commons Quarter), Extension_Base_Money (Market Quarter), and Extension_NationalProject_SatelliteLaunch_Level3 (Satellite Network) via official bundle with raw ID in parens and zero nested backticks", () =>
        {
            var view = BuildBaseView("0.6.17");
            int w = view.Meta.WorldWidth;
            view.Map.ExploredTerritories = new List<TerritoryCompleteState>
            {
                new() { TerritoryIndex = 12, Name = "BabylonCore", OwnerEmpireIndex = 0, SettlementGuid = 1001UL, SettlementStatus = "City", SettlementName = "Babylon", Claimed = true },
                new() { TerritoryIndex = 13, Name = "NeighborCore", OwnerEmpireIndex = 1, SettlementGuid = 2001UL, SettlementStatus = "City", SettlementName = "Memphis", Claimed = true }
            };
            view.Map.ExploredHexTiles = new List<HexTileCompleteState>
            {
                MakeHex(37, 33, 12, "Extension_Base_Industry", width: w),
                MakeHex(38, 33, 12, "Extension_Base_PublicOrder", width: w),
                MakeHex(37, 34, 12, "Extension_Base_Money", width: w),
                MakeHex(36, 33, 12, "Extension_NationalProject_SatelliteLaunch_Level3", width: w),
                MakeHex(38, 34, 12, "Extension_Custom_DtoOnly", width: w),
                MakeHex(36, 34, 13, "Extension_Base_Industry", width: w)
            };
            view.Settlements = new List<SettlementCompleteState>
            {
                new()
                {
                    SettlementGuid = 1001UL,
                    Name = "Babylon",
                    Status = "City",
                    Column = 37,
                    Row = 33,
                    MainTerritoryIndex = 12,
                    Districts = new List<DistrictCompleteState>
                    {
                        new()
                        {
                            DistrictGuid = 5001UL,
                            DistrictType = "Extension",
                            DefinitionName = "Extension_Custom_DtoOnly",
                            LocalizedName = "Custom Forge",
                            TileIndex = 34 * w + 38,
                            Column = 38,
                            Row = 34
                        }
                    }
                }
            };

            string hexOut = LiveMapDatabase.ExecuteMapHex(view, 37, 33, null, null, radius: 2);
            Assert(!hexOut.Contains("``", StringComparison.Ordinal),
                $"map_hex must never emit nested/double backticks:\n{hexOut}");
            Assert(hexOut.Contains("Built:Custom Forge (`Extension_Custom_DtoOnly`)", StringComparison.Ordinal),
                $"map_hex must localize own built district from DTO LocalizedName when bundle has no entry:\n{hexOut}");

            bool hasLiveBundle = !string.IsNullOrWhiteSpace(
                OfficialEnglishLocalization.TryResolveExactEnKey("%ConstructibleExtensionIndustryTitle"));
            if (hasLiveBundle)
            {
                Assert(hexOut.Contains("Built:Makers Quarter (`Extension_Base_Industry`) |", StringComparison.Ordinal),
                    $"map_hex must localize Extension_Base_Industry as Makers Quarter (`Extension_Base_Industry`):\n{hexOut}");
                Assert(hexOut.Contains("Built:Commons Quarter (`Extension_Base_PublicOrder`) |", StringComparison.Ordinal),
                    $"map_hex must localize Extension_Base_PublicOrder as Commons Quarter (`Extension_Base_PublicOrder`):\n{hexOut}");
                Assert(hexOut.Contains("Built:Market Quarter (`Extension_Base_Money`) |", StringComparison.Ordinal),
                    $"map_hex must localize Extension_Base_Money as Market Quarter (`Extension_Base_Money`):\n{hexOut}");
                Assert(hexOut.Contains("Built:Satellite Network (`Extension_NationalProject_SatelliteLaunch_Level3`) |", StringComparison.Ordinal),
                    $"map_hex must localize Extension_NationalProject_SatelliteLaunch_Level3 as Satellite Network (`Extension_NationalProject_SatelliteLaunch_Level3`):\n{hexOut}");
                Assert(hexOut.Contains("Built:Makers Quarter (`Extension_Base_Industry`) [ForeignDistrict:check map_route]", StringComparison.Ordinal),
                    $"map_hex on live Bridge 0.6.17 must localize visible foreign districts without breaking [ForeignDistrict:check map_route]:\n{hexOut}");
            }
            else
            {
                Assert(hexOut.Contains("Built:`Extension_Base_Industry`", StringComparison.Ordinal) &&
                       hexOut.Contains("Built:`Extension_Base_PublicOrder`", StringComparison.Ordinal) &&
                       hexOut.Contains("Built:`Extension_NationalProject_SatelliteLaunch_Level3`", StringComparison.Ordinal),
                    $"Bundle-less fallback must preserve raw district IDs cleanly without nested backticks:\n{hexOut}");
            }
        });

        runTest("DeepR20B-2: Unresolved synthetic district names stay intact without nested backticks, FoW hides fogged foreign districts, and legacy Bridge 0.6.9 foreign tags retain V069PatrolTests parity", () =>
        {
            var view = BuildBaseView("0.6.17");
            int w = view.Meta.WorldWidth;
            view.Map.ExploredTerritories = new List<TerritoryCompleteState>
            {
                new() { TerritoryIndex = 20, Name = "OwnSynth", OwnerEmpireIndex = 0, SettlementGuid = 1002UL, SettlementStatus = "City", Claimed = true },
                new() { TerritoryIndex = 21, Name = "FogForeign", OwnerEmpireIndex = 2, SettlementGuid = 2002UL, SettlementStatus = "City", Claimed = true }
            };
            view.Map.ExploredHexTiles = new List<HexTileCompleteState>
            {
                MakeHex(10, 10, 20, "Extension_Synthetic_Unknown99", width: w),
                MakeHex(11, 10, 20, "Extension_Base_SyntheticQuarter", width: w),
                MakeHex(10, 11, 20, "Extension_Base_", width: w),
                MakeHex(11, 11, 20, "Extension_NationalProject_Synthetic_Level9", width: w),
                MakeHex(9, 10, 21, "Extension_Base_Industry", visibility: "ExploredFogged", width: w)
            };

            string hexOut = LiveMapDatabase.ExecuteMapHex(view, 10, 10, null, null, radius: 2);
            Assert(!hexOut.Contains("``", StringComparison.Ordinal),
                $"Synthetic fallback output must never contain nested/double backticks:\n{hexOut}");
            Assert(hexOut.Contains("Built:`Extension_Synthetic_Unknown99` |", StringComparison.Ordinal) &&
                   hexOut.Contains("Built:`Extension_Base_SyntheticQuarter` |", StringComparison.Ordinal) &&
                   hexOut.Contains("Built:`Extension_Base_` |", StringComparison.Ordinal) &&
                   hexOut.Contains("Built:`Extension_NationalProject_Synthetic_Level9` |", StringComparison.Ordinal),
                $"Unresolved synthetic district names (including bare Extension_Base_) must remain raw and uncorrupted:\n{hexOut}");
            Assert(!hexOut.Contains("Artisans Quarter (`Extension_Base_`)", StringComparison.Ordinal),
                $"Bare Extension_Base_ must never falsely resolve to Artisans Quarter:\n{hexOut}");
            Assert(hexOut.Contains("**(9,10)**") &&
                   hexOut.Contains("| Improvements=Unknown", StringComparison.Ordinal) &&
                   !hexOut.Contains("Makers Quarter", StringComparison.Ordinal) &&
                   !hexOut.Contains("Extension_Base_Industry", StringComparison.Ordinal),
                $"Fogged foreign district must stay hidden behind Improvements=Unknown (FoW-safe):\n{hexOut}");

            // Legacy Bridge 0.6.9 foreign built-city tags must preserve V069PatrolTests FB#15(c) assertions verbatim
            var legacy = BuildBaseView("0.6.9", seat: 1, width: 76, height: 43);
            legacy.Military.OwnArmies = new List<ArmyCompleteState>
            {
                new()
                {
                    ArmyGuid = 1744UL, OwnerEmpireIndex = 1, Column = 25, Row = 36,
                    TileIndex = 36 * 76 + 25, TerritoryIndex = 30, MovementSpeed = 4f, CombatStrength = 54f,
                    Units = new List<UnitCompleteState> { new() { UnitGuid = 1743UL, MovementRatio = 0.5f, LandSpeed = 4f } }
                }
            };
            legacy.Map.ExploredTerritories = new List<TerritoryCompleteState>
            {
                new() { TerritoryIndex = 30, Name = "Kaffaljidhma", OwnerEmpireIndex = 5, SettlementGuid = 1369UL, SettlementStatus = "City", SettlementName = "Luluban", AdminCenterTileIndex = 35 * 76 + 24 },
                new() { TerritoryIndex = 31, Name = "BorderCamp", OwnerEmpireIndex = 2, SettlementStatus = "Camp" }
            };
            legacy.Map.ExploredHexTiles = new List<HexTileCompleteState>
            {
                MakeHex(25, 36, 30, "", width: 76),
                MakeHex(24, 35, 30, "Extension_Base_CityCenter", width: 76),
                MakeHex(24, 36, 30, "Extension_Base_Strategic01", width: 76),
                MakeHex(23, 37, 30, "Extension_Base_Science", width: 76),
                MakeHex(26, 36, 31, "Extension_Camp_CampCenter", width: 76)
            };
            legacy.Diplomacy.KnownMinorFactions = new List<MinorFactionRelationDto>
            {
                new() { MinorEmpireIndex = 5, Name = "Lulubi", Status = "InDecline", IsPeaceful = false, CurrentPermission = "NonAggression, AllowInvestment" }
            };

            string legacyOut = LiveMapDatabase.ExecuteMapHex(legacy, null, null, armyId: 1744UL, territoryId: null, radius: 2);
            Assert(legacyOut.Contains("`Extension_Base_CityCenter` [ForeignDistrict:no-move_army]", StringComparison.Ordinal) &&
                   legacyOut.Contains("`Extension_Base_Strategic01` [ForeignDistrict:no-move_army]", StringComparison.Ordinal) &&
                   legacyOut.Contains("`Extension_Base_Science` [ForeignDistrict:no-move_army]", StringComparison.Ordinal) &&
                   !legacyOut.Contains("``", StringComparison.Ordinal),
                $"Legacy Bridge 0.6.9 foreign district output must retain V069PatrolTests parity:\n{legacyOut}");

            // Direct sweep of FormatHexDistrictLabel across base quarters & national projects when live AssetBundle is present
            bool hasLiveBundle = !string.IsNullOrWhiteSpace(
                OfficialEnglishLocalization.TryResolveExactEnKey("%ConstructibleExtensionIndustryTitle"));
            if (hasLiveBundle)
            {
                (string Def, string Expected)[] pairs =
                {
                    ("Extension_Base_Food", "Farmers Quarter (`Extension_Base_Food`)"),
                    ("Extension_Base_Industry", "Makers Quarter (`Extension_Base_Industry`)"),
                    ("Extension_Base_Money", "Market Quarter (`Extension_Base_Money`)"),
                    ("Extension_Base_Science", "Research Quarter (`Extension_Base_Science`)"),
                    ("Extension_Base_PublicOrder", "Commons Quarter (`Extension_Base_PublicOrder`)"),
                    ("Extension_Base_Military", "Garrison (`Extension_Base_Military`)"),
                    ("Extension_Base_CityCenter", "Main Plaza (`Extension_Base_CityCenter`)"),
                    ("Extension_Base_AdministrativeCenter", "Administrative Center (`Extension_Base_AdministrativeCenter`)"),
                    ("Extension_Base_VillageCenter", "Hamlet (`Extension_Base_VillageCenter`)"),
                    ("Extension_Base_Harbour", "Harbor (`Extension_Base_Harbour`)"),
                    ("Extension_Base_Luxury", "Artisans Quarter (`Extension_Base_Luxury`)"),
                    ("Extension_Base_Strategic01", "Horse Ranch (`Extension_Base_Strategic01`)"),
                    ("Extension_NationalProject_SatelliteLaunch_Level1", "Geosynchronous Satellite (`Extension_NationalProject_SatelliteLaunch_Level1`)"),
                    ("Extension_NationalProject_SatelliteLaunch_Level2", "Polar Satellite (`Extension_NationalProject_SatelliteLaunch_Level2`)"),
                    ("Extension_NationalProject_SatelliteLaunch_Level3", "Satellite Network (`Extension_NationalProject_SatelliteLaunch_Level3`)"),
                    ("Extension_NationalProject_SpaceRace_Level3", "Mars Colony (`Extension_NationalProject_SpaceRace_Level3`)"),
                    ("Extension_NationalProject_NuclearTest_Level3", "ICBM Test (`Extension_NationalProject_NuclearTest_Level3`)")
                };
                foreach (var (def, expected) in pairs)
                {
                    string actual = LiveMapDatabase.FormatHexDistrictLabel(null, def);
                    Assert(actual == expected && !actual.Contains("``", StringComparison.Ordinal),
                        $"FormatHexDistrictLabel({def}) expected '{expected}', got '{actual}'.");
                }
            }
        });

        runTest("DeepR20B-3: Strict line caps (MapHexAndPinsLens <= 970/980, test file <= 980), zero LocalEmpire/EffectMapper, and zero hardcoded English district titles in FormatHexDistrictLabel", () =>
        {
            string root = FindRepoRoot();
            (string RelPath, int MaxLines, bool CheckSource)[] owned =
            {
                ("src/HumankindArena.CliHost/Map/MapHexAndPinsLens.cs", 970, true),
                ("src/HumankindArena.Orchestrator/Tests/DeepRound20BMapHexDistrictLocalizationTests.cs", 980, false)
            };

            foreach (var (relPath, maxLines, checkSource) in owned)
            {
                string fullPath = Path.Combine(root, relPath.Replace('/', Path.DirectorySeparatorChar));
                Assert(File.Exists(fullPath), $"Owned file missing: {relPath}");
                string[] lines = File.ReadAllLines(fullPath);
                Assert(lines.Length > 0 && lines.Length <= maxLines && lines.Length <= 980,
                    $"Owned file {relPath} has {lines.Length} lines (cap <= {maxLines}, hard cap <= 980).");
                if (checkSource)
                {
                    string raw = string.Join("\n", lines);
                    Assert(!raw.Contains("LocalEmpire", StringComparison.Ordinal),
                        $"Owned file {relPath} must contain zero LocalEmpire references.");
                    Assert(!raw.Contains("EffectMapper", StringComparison.Ordinal),
                        $"Owned file {relPath} must contain zero EffectMapper references.");
                    int helperIdx = raw.LastIndexOf("public static string FormatHexDistrictLabel(", StringComparison.Ordinal);
                    Assert(helperIdx >= 0, $"Expected FormatHexDistrictLabel helper in {relPath}.");
                    string helperSlice = raw[helperIdx..];
                    Assert(!helperSlice.Contains("Makers Quarter", StringComparison.Ordinal) &&
                           !helperSlice.Contains("Commons Quarter", StringComparison.Ordinal) &&
                           !helperSlice.Contains("Satellite Network", StringComparison.Ordinal),
                        $"FormatHexDistrictLabel in {relPath} must resolve titles from the official AssetBundle with zero hardcoded English titles.");
                }
            }
        });
    }
}
