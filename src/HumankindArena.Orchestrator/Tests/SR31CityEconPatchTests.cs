using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

/// <summary>
/// SR-31 city-econ patch tests:
/// - F05: RazeDelta 15 synthetic modes (plus planning visibility check) in MatchesRazeDistrictEdit.
/// - F06: buy_neighbour_territory returns TerritoryWaterOnly (never TerritoryUnclaimed / neutral land / found_outpost)
///   when all observed hexes in an unclaimed territory are water, while preserving mixed/land fallback.
/// - F07: Terraformation bypasses NoDistrictMetadata in Placement &amp; PlacementRefresh, renders hydrated live
///   MapCityLens previews, keeps offline ExecuteMapCity &amp; NoDistrictMetadata &amp; ConstructibleAction intact.
/// </summary>
public static class SR31CityEconPatchTests
{
    public static void Register(Action<string, Action> run)
    {
        run("SR31-CEP-1: F05 MatchesRazeDistrictEdit passes all 15 RazeDelta synthetic cases", () =>
        {
            const string name = "ConstructibleAction_RazeDistrict";
            static EmpireCompleteHumanView RazeView(int frame, string vis, string distType, string distStatus,
                string? lastDef = null, int? lastTile = null, bool? mainFlag = null, bool keepDist = true)
            {
                var dists = keepDist
                    ? new List<DistrictCompleteState>
                    {
                        new() { DistrictGuid = 5501UL, TileIndex = 65, Column = 1, Row = 1, DistrictType = distType, Status = distStatus, RansackHealthRatio = 1f }
                    }
                    : new List<DistrictCompleteState>();
                return new EmpireCompleteHumanView
                {
                    Meta = new TurnMetaAndVictoryState
                    {
                        GameId = "g10", LoadId = "l10", EmpireIndex = 1, Turn = 248, SandboxFrame = frame,
                        IsAlive = true, IsReady = false, NumberOfMajorEmpires = 4, WorldWidth = 64, WorldHeight = 40,
                        BridgeVersion = ArenaRelease.Current
                    },
                    UnavailableSections = new List<string>(),
                    Map = new MapVisionState
                    {
                        HexTilesIncluded = true,
                        ExploredTerritories = new List<TerritoryCompleteState> { new() { TerritoryIndex = 10, SettlementGuid = 7313UL, OwnerEmpireIndex = 1 } },
                        ExploredHexTiles = new List<HexTileCompleteState> { new() { TileIndex = 65, Column = 1, Row = 1, TerritoryIndex = 10, VisibilityState = vis } }
                    },
                    Settlements = new List<SettlementCompleteState>
                    {
                        new()
                        {
                            SettlementGuid = 7313UL, Name = "Assur", Status = "City", IsAbleToProduce = true,
                            MainTerritoryIndex = 10, TileIndex = 65, ObservedConstructionQueueLength = 0,
                            LastConstructionDefinitionName = lastDef, LastConstructionTileIndex = lastTile,
                            MainBoroughRazedFlag = mainFlag, Districts = dists,
                            AvailableConstructions = new List<AvailableConstructionDto>
                            {
                                new()
                                {
                                    DefinitionName = name, LocalizedName = name, Category = "ConstructibleAction",
                                    IsAvailable = true, IsPositionable = true, IsEmpireWideConstruction = false,
                                    IsSharedParticipation = false, IsArtificialWonder = false, AllowsBoroughExtension = null, ProviderEmpireIndex = -1
                                }
                            }
                        }
                    }
                };
            }

            var cases = new (string Mode, bool? Expected)[]
            {
                ("same_before_after", false),
                ("fresh_flag", true),
                ("missing_flag_first", true),
                ("prior_stamp_only", false),
                ("prior_flag_only", false),
                ("fresh_stamp_no_delta", false),
                ("prior_stamp_rubble_missing", false),
                ("fresh_direct_demotion", true),
                ("fresh_removed", true),
                ("fresh_flag_missing_stamp", false),
                ("same_frame", false),
                ("non_visible", null),
                ("wrong_post_target", false),
                ("missing_main_after", false),
                ("no_change_no_stamp", false)
            };

            foreach (var (mode, expected) in cases)
            {
                bool on = mode is "same_before_after" or "prior_flag_only" or "same_frame";
                bool anyOld = mode is "same_before_after" or "same_frame" or "prior_stamp_only" or "prior_stamp_rubble_missing" or "missing_main_after";
                bool post = mode is not ("fresh_flag_missing_stamp" or "no_change_no_stamp");
                string kind = mode.Contains("missing", StringComparison.Ordinal) && mode != "missing_flag_first" ? "Ruin" : "Extension";
                var before = RazeView(100, mode == "non_visible" ? "ExploredFogged" : "LiveVisible", kind, "Active",
                    lastDef: anyOld ? name : null, lastTile: anyOld ? 65 : null, mainFlag: mode == "missing_flag_first" ? null : on);
                bool flag = mode is not ("fresh_stamp_no_delta" or "prior_stamp_only" or "fresh_removed" or "fresh_direct_demotion" or "prior_stamp_rubble_missing" or "no_change_no_stamp");
                var after = RazeView(mode == "same_frame" ? 100 : 101, "LiveVisible", kind, mode == "fresh_direct_demotion" ? "Damaged" : "Active",
                    lastDef: post ? name : null, lastTile: post ? (mode == "wrong_post_target" ? 64 : 65) : null, mainFlag: flag,
                    keepDist: mode is not ("fresh_removed" or "prior_stamp_rubble_missing" or "missing_main_after"));
                if (expected == null)
                {
                    string? err = null;
                    try { EditableQueueToolHandler.MakeQueuePlan(before, "r1", new() { ["op"] = "top", ["cityId"] = "7313", ["item"] = name, ["x"] = "1", ["y"] = "1" }, false); }
                    catch (EditableQueueToolHandler.QueueInputException ex) { err = ex.Code; }
                    Assert(err == "ActionSiteEvaluationRequired", $"RazeDelta {mode}: expected ActionSiteEvaluationRequired, got {err}.");
                    continue;
                }
                var orders = EditableQueueToolHandler.MakeQueuePlan(before, "r1", new() { ["op"] = "top", ["cityId"] = "7313", ["item"] = name, ["x"] = "1", ["y"] = "1" }, false).Orders;
                bool actual = EditableQueueToolHandler.MatchesQueueEdit(before, after, orders, false);
                Assert(actual == expected.Value, $"RazeDelta {mode}: expected {expected}, got {actual}.");
            }
        });

        run("SR31-CEP-2: F06 buy_neighbour_territory separates WaterOnlyObserved ocean territories from unclaimed land", () =>
        {
            static EmpireCompleteHumanView BuildView(bool allWater, bool includeHexes) => new()
            {
                Meta = new TurnMetaAndVictoryState
                {
                    GameId = "g-f06", LoadId = "l-f06", EmpireIndex = 3, Turn = 74, SandboxFrame = 13328,
                    WorldWidth = 80, WorldHeight = 40, IsAlive = true, NumberOfMajorEmpires = 4,
                    BridgeVersion = ArenaRelease.Current
                },
                Economy = new EconomyAndResourcesState { MoneyStock = 1000f },
                Map = new MapVisionState
                {
                    HexTilesIncluded = includeHexes,
                    ExploredTerritories = new List<TerritoryCompleteState>
                    {
                        new() { TerritoryIndex = 10, Name = "Ocean10", OwnerEmpireIndex = -1, Claimed = false }
                    },
                    ExploredHexTiles = includeHexes
                        ? new List<HexTileCompleteState>
                        {
                            new() { TileIndex = 801, Column = 1, Row = 10, TerritoryIndex = 10, IsWater = true, VisibilityState = "LiveVisible" },
                            new() { TileIndex = 802, Column = 2, Row = 10, TerritoryIndex = 10, IsWater = allWater, VisibilityState = "ExploredFogged" }
                        }
                        : new List<HexTileCompleteState>()
                },
                Settlements = new List<SettlementCompleteState>
                {
                    new() { SettlementGuid = 934UL, Name = "Capital", Status = "City", MainTerritoryIndex = 12 }
                }
            };

            var cmd = new GameActionCommandDto
            {
                ActionType = "buy_neighbour_territory",
                Parameters = new Dictionary<string, string> { ["settlementGuid"] = "934", ["territoryIndex"] = "10" }
            };
            string? seaErr = SimulationOrderToolHandler.ValidateAgainstLiveState(cmd, BuildView(allWater: true, includeHexes: true));
            Assert(seaErr != null &&
                   seaErr.StartsWith("ERROR [TerritoryWaterOnly]:", StringComparison.Ordinal) &&
                   seaErr.Contains("WaterOnlyObserved", StringComparison.Ordinal) &&
                   seaErr.Contains("2 explored tiles", StringComparison.Ordinal) &&
                   seaErr.Contains("unexplored tiles, if any, remain unknown", StringComparison.Ordinal) &&
                   !seaErr.Contains("TerritoryUnclaimed", StringComparison.Ordinal) &&
                   !seaErr.Contains("neutral land", StringComparison.Ordinal) &&
                   !seaErr.Contains("found_outpost", StringComparison.Ordinal),
                $"Ocean territory error mismatch:\n{seaErr}");

            string? landErr = SimulationOrderToolHandler.ValidateAgainstLiveState(cmd, BuildView(allWater: false, includeHexes: true));
            Assert(landErr != null && landErr.Contains("TerritoryUnclaimed", StringComparison.Ordinal) && landErr.Contains("found_outpost", StringComparison.Ordinal),
                $"Mixed land/water territory must preserve TerritoryUnclaimed:\n{landErr}");

            string? noneErr = SimulationOrderToolHandler.ValidateAgainstLiveState(cmd, BuildView(allWater: true, includeHexes: false));
            Assert(noneErr != null && noneErr.Contains("TerritoryUnclaimed", StringComparison.Ordinal),
                $"Territory with zero observed hexes must preserve TerritoryUnclaimed:\n{noneErr}");
        });

        run("SR31-CEP-3: F07 Terraformation hydrates live map_city preview while preserving offline NoDistrictMetadata and ConstructibleAction gate", () =>
        {
            const int W = 40;
            const int tile = 2 * W + 3;
            var rawBase = new FimsDto { Food = 1f, Industry = 2f };
            var terra = new AvailableConstructionDto
            {
                DefinitionName = "Extension_Base_Reforestation", LocalizedName = "Forest", Category = "Terraformation",
                IsAvailable = true, IsPositionable = true, IsEmpireWideConstruction = false,
                IsSharedParticipation = false, IsArtificialWonder = false, AllowsBoroughExtension = null, ProviderEmpireIndex = -1
            };
            var action = new AvailableConstructionDto
            {
                DefinitionName = "ConstructibleAction_RazeDistrict", LocalizedName = "Raze", Category = "ConstructibleAction",
                IsAvailable = true, IsPositionable = true, IsEmpireWideConstruction = false,
                IsSharedParticipation = false, IsArtificialWonder = false, AllowsBoroughExtension = null, ProviderEmpireIndex = -1
            };
            var city = new SettlementCompleteState
            {
                SettlementGuid = 754UL, Name = "Byblos", Status = "City", IsAbleToProduce = true,
                MainTerritoryIndex = 5, AttachedTerritoryIndices = new List<int> { 5 },
                AvailableConstructions = new List<AvailableConstructionDto> { terra, action }
            };
            var view = new EmpireCompleteHumanView
            {
                Meta = new TurnMetaAndVictoryState
                {
                    GameId = "g-f07", LoadId = "l-f07", EmpireIndex = 0, Turn = 74, SandboxFrame = 13325,
                    WorldWidth = W, WorldHeight = 20, IsAlive = true, NumberOfMajorEmpires = 4, BridgeVersion = ArenaRelease.Current
                },
                UnavailableSections = new List<string>(),
                Map = new MapVisionState
                {
                    HexTilesIncluded = true,
                    ExploredTerritories = new List<TerritoryCompleteState> { new() { TerritoryIndex = 5, SettlementGuid = 754UL, OwnerEmpireIndex = 0, Claimed = true } },
                    ExploredHexTiles = new List<HexTileCompleteState>
                    {
                        new() { TileIndex = tile, Column = 3, Row = 2, TerritoryIndex = 5, VisibilityState = "LiveVisible", TerrainType = "TerrainType_Prairie", BaseFims = rawBase }
                    }
                },
                Settlements = new List<SettlementCompleteState> { city }
            };

            Assert(LiveMapDatabase.NoDistrictMetadata(view, terra) &&
                   LiveMapDatabase.IsTerraformationConstructible(terra) &&
                   !LiveMapDatabase.IsTerraformationConstructible(action),
                "NoDistrictMetadata must stay intact while IsTerraformationConstructible matches Terraformation only.");

            int calls = 0;
            Task<DistrictPlacementPreviewResponseDto?> Stub(int seat, DistrictPlacementPreviewRequestDto q, CancellationToken _)
            {
                calls++;
                return Task.FromResult<DistrictPlacementPreviewResponseDto?>(new DistrictPlacementPreviewResponseDto
                {
                    ViewerEmpireIndex = seat, SettlementGuid = q.SettlementGuid, DistrictDefinitionName = q.DistrictDefinitionName,
                    Scope = q.Scope, BreakdownColumn = q.BreakdownColumn, BreakdownRow = q.BreakdownRow,
                    Succeeded = true, RequestStatus = "Completed", ResultFrame = 13326,
                    ValidTiles = new List<DistrictPlacementOptionDto>
                    {
                        new()
                        {
                            TileIndex = tile, Column = 3, Row = 2, TerritoryIndex = 5, RawTileFims = rawBase,
                            BreakdownRequestStatus = q.BreakdownColumn.HasValue ? "Unavailable" : null
                        }
                    }
                });
            }

            var hydrated = InspectionAndMetaToolHandler.TryHydrateLivePlacementPreviewAsync(
                view, 0, 74, "754", terra.DefinitionName, 3, 2, Stub, _ => Task.FromResult<EmpireCompleteHumanView?>(null), CancellationToken.None)
                .GetAwaiter().GetResult();
            Assert(calls == 1 && hydrated.Placement != null && hydrated.Failure == null &&
                   hydrated.Placement.Build.ValidPlacementTiles.Count == 1 &&
                   LiveMapDatabase.ValidPlacementTooltip(hydrated.Placement.Selected!, 3, 2),
                $"Expected live hydrated Terraformation placement preview; calls={calls}, failure={hydrated.Failure}.");

            string liveRendered = LiveMapDatabase.ExecuteMapCity(view, "754", terra.DefinitionName, false, false, hydrated.Placement);
            Assert(!liveRendered.StartsWith("ERROR [PlacementUnverified]", StringComparison.Ordinal) &&
                   liveRendered.Contains("(3,2)", StringComparison.Ordinal) &&
                   liveRendered.Contains("TotalValidHexes=`1`", StringComparison.Ordinal),
                $"Hydrated ExecuteMapCity must render verified Terraformation sites:\n{liveRendered}");

            string offlineRendered = LiveMapDatabase.ExecuteMapCity(view, "754", terra.DefinitionName);
            Assert(offlineRendered.StartsWith("ERROR [PlacementUnverified] NoDistrictMetadata.", StringComparison.Ordinal),
                $"Offline ExecuteMapCity must preserve NoDistrictMetadata:\n{offlineRendered}");

            int actionCalls = 0;
            var blocked = InspectionAndMetaToolHandler.TryHydrateLivePlacementPreviewAsync(
                view, 0, 74, "754", action.DefinitionName, null, null,
                (_, _, _) => { actionCalls++; return Task.FromResult<DistrictPlacementPreviewResponseDto?>(null); },
                _ => Task.FromResult<EmpireCompleteHumanView?>(null), CancellationToken.None).GetAwaiter().GetResult();
            Assert(actionCalls == 0 && blocked.Failure == "NoDistrictMetadata" && blocked.Placement == null,
                $"ConstructibleAction must stay blocked with 0 Bridge calls; calls={actionCalls}, failure={blocked.Failure}.");
        });

        run("SR31-CEP-4: modified/created SR-31 city-econ files satisfy EOL, BOM, line caps, braces, and purity", () =>
        {
            string root = FindRepoRoot();
            var targets = new (string Rel, int Cap, bool PureLf)[]
            {
                ("src/HumankindArena.Orchestrator/Tools/Queues/QueueEvidence.cs", 300, true),
                ("src/HumankindArena.Orchestrator/Tools/Simulation/Validators/SettlementAndEconomyValidator.cs", 700, false),
                ("src/HumankindArena.CliHost/Map/MapCityLens.DistrictMenu.cs", 60, true),
                ("src/HumankindArena.Orchestrator/Tools/InspectionAndMetaToolHandler.Placement.cs", 220, true),
                ("src/HumankindArena.Orchestrator/Tools/InspectionAndMetaToolHandler.PlacementRefresh.cs", 180, true),
                ("src/HumankindArena.CliHost/Map/MapCityLens.cs", 860, true),
                ("src/HumankindLLMBridge/Orders/SettlementAndEconomyOrders.cs", 960, false),
                ("src/HumankindLLMBridge/Orders/SettlementAndEconomyOrders.Terraformation.cs", 250, true),
                ("src/HumankindArena.Orchestrator/Tests/SR31CityEconPatchTests.cs", 340, true)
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
            string qe = File.ReadAllText(Path.Combine(root, "src/HumankindArena.Orchestrator/Tools/Queues/QueueEvidence.cs"));
            Assert(Regex.Matches(StripCommentsAndStrings(qe), @"\.GetValueOrDefault\(").Count <= 6, "QueueEvidence.cs exceeded GetValueOrDefault cap.");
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
        if (!condition) throw new InvalidOperationException("SR31CityEconPatchTests assertion failed: " + message);
    }
}
