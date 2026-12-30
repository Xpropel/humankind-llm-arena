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
/// SR-03 Military, Tactical Combat, SR02-P2-1/BF[0] LiveVisible path diagnostics,
/// A-P0-2 &amp; SR-03 IL audit pins, MapRouteLens split, and HighCapacity air-patrol policy forwarding tests.
/// </summary>
public static class SR03MilTacticalTests
{
    public static void Register(Action<string, Action> run)
    {
        run("SR03-1 (SR02-P2-1 / BF[0]): PlayerPath reports LiveVisible TerrainOnly observations instead of claiming fog", () =>
        {
            var view = BuildArmy14525View();
            var army = view.Military.OwnArmies.Single();
            int originTile = 26 * 76 + 24;
            int destTile = 27 * 76 + 24;
            var terrainOnly = new RoutePreviewResponseDto
            {
                Succeeded = false,
                TerrainOnly = true,
                ViewerEmpireIndex = 0,
                ArmyGuid = 14525UL,
                OriginTileIndex = originTile,
                TargetTileIndex = destTile,
                LoadId = view.Meta.LoadId,
                Turn = view.Meta.Turn,
                TotalSteps = 0,
                UnexploredBoundaryTileIndex = -1,
                Steps = new List<RouteStepDto>(),
                StepTileIndices = new List<int>()
            };

            string liveText = LiveMapDatabase.FormatRoutePreview(view, army, 24, 27, terrainOnly);
            Assert(!liveText.Contains("Route withheld outside live sight", StringComparison.Ordinal) &&
                   liveText.Contains("No confirmable LiveVisible route for Army 14525 (24,26) → (24,27)", StringComparison.Ordinal) &&
                   liveText.Contains("Origin territory E2 ViewerAccess.CanCrossTerritory=False", StringComparison.Ordinal) &&
                   liveText.Contains("The path result remains unknown", StringComparison.Ordinal) &&
                   !liveText.Contains("The failure cause is unconfirmed", StringComparison.Ordinal) &&
                   !liveText.Contains("closed borders block", StringComparison.Ordinal) &&
                   !liveText.Contains("DEEP WATER WARNING", StringComparison.Ordinal),
                $"LiveVisible TerrainOnly route must not falsely claim fog and must surface origin territory access:\n{liveText}");

            // Locked own army reports IsLocked=True on LiveVisible TerrainOnly path.
            army.IsLocked = true;
            string lockedText = LiveMapDatabase.FormatRoutePreview(view, army, 24, 27, terrainOnly);
            Assert(lockedText.Contains("Army 14525 reports IsLocked=True", StringComparison.Ordinal),
                $"LiveVisible TerrainOnly route must surface IsLocked=True:\n{lockedText}");
            army.IsLocked = false;

            // Fogged TerrainOnly destination prints only already-explored terrain while withholding route/flags/access.
            var destHex = view.Map.ExploredHexTiles.Single(h => h.TileIndex == destTile);
            destHex.VisibilityState = "ExploredFogged";
            destHex.TerrainType = "TerrainType_Ocean";
            destHex.NodeFlags = "PrivateRoad";
            destHex.IsWater = true;
            string fogText = LiveMapDatabase.FormatRoutePreview(view, army, 24, 27, terrainOnly);
            Assert(fogText.Contains("Route withheld outside live sight", StringComparison.Ordinal) &&
                   fogText.Contains("Your explored map shows TerrainType_Ocean at (24,27)", StringComparison.Ordinal) &&
                   fogText.Contains("Travel time, path, costs and blockers are unknown", StringComparison.Ordinal) &&
                   !fogText.Contains("PrivateRoad", StringComparison.Ordinal) &&
                   !fogText.Contains("Origin territory", StringComparison.Ordinal) &&
                   !fogText.Contains("CanCrossTerritory", StringComparison.Ordinal) &&
                   !fogText.Contains("IsLocked", StringComparison.Ordinal),
                $"ExploredFogged TerrainOnly route must withhold route/flags/access:\n{fogText}");

            // When origin is fogged and destination is LiveVisible, do not claim origin is LiveVisible or leak origin territory.
            destHex.VisibilityState = "LiveVisible";
            destHex.IsWater = false;
            destHex.TerrainType = "TerrainType_Prairie";
            var originHex = view.Map.ExploredHexTiles.Single(h => h.TileIndex == originTile);
            originHex.VisibilityState = "ExploredFogged";
            string originFogText = LiveMapDatabase.FormatRoutePreview(view, army, 24, 27, terrainOnly);
            Assert(originFogText.Contains("origin outside live sight", StringComparison.Ordinal) &&
                   !originFogText.Contains("Origin territory E2", StringComparison.Ordinal),
                $"LiveVisible destination with fogged origin must not leak origin territory access:\n{originFogText}");
        });

        run("SR03-2 (SR02-P2-1 / BF[0]): PathFailureDetail surfaces LiveVisible observations on null-status PlayerPathUnavailable while keeping fog intact", () =>
        {
            var view = BuildArmy14525View();
            int originTile = 26 * 76 + 24;
            int destTile = 27 * 76 + 24;
            var cmd = new GameActionCommandDto
            {
                ActionId = "sr03-move-14525",
                ActionType = "move_army",
                Parameters = new Dictionary<string, string>
                {
                    ["armyGuid"] = "14525",
                    ["tileIndex"] = destTile.ToString(),
                    ["maxTurns"] = "2"
                }
            };
            var res = new GameActionResultDto
            {
                ActionId = "sr03-move-14525",
                ActionType = "move_army",
                Succeeded = false,
                IsTimeout = false,
                OutcomeKind = OrderOutcomeKind.Failed,
                OrderResponse = "PlayerPathUnavailable",
                PathResultStatus = null
            };

            string liveDetail = SimulationOrderToolHandler.PathFailureDetail(cmd, res, view);
            Assert(liveDetail.Contains("Both origin and destination (24,27) are LiveVisible", StringComparison.Ordinal) &&
                   liveDetail.Contains("Origin territory E2 ViewerAccess.CanCrossTerritory=False", StringComparison.Ordinal) &&
                   liveDetail.Contains("range:14525:2", StringComparison.Ordinal) &&
                   !liveDetail.Contains("OutsideLiveSight", StringComparison.Ordinal),
                $"LiveVisible PlayerPathUnavailable must report LiveVisible + origin territory access:\n{liveDetail}");

            // Stealthed foreign army at destination must never leak, while visible fortification & water mismatch do surface.
            var destHex = view.Map.ExploredHexTiles.Single(h => h.TileIndex == destTile);
            destHex.IsWater = true;
            destHex.DistrictName = "Extension_Fort";
            destHex.NodeFlags = "CannotClimbFortification";
            destHex.VisibleArmyGuid = 0UL;
            view.Military.VisibleForeignArmies.Add(new ArmyCompleteState
            {
                ArmyGuid = 9999UL, OwnerEmpireIndex = 2, TileIndex = destTile, Column = 24, Row = 27, IsInvisible = true
            });
            string waterFortDetail = SimulationOrderToolHandler.PathFailureDetail(cmd, res, view);
            Assert(!waterFortDetail.Contains("FortifiedDistrict", StringComparison.Ordinal) &&
                   waterFortDetail.Contains("visible district: Extension_Fort", StringComparison.Ordinal) &&
                   waterFortDetail.Contains("CannotClimbFortification", StringComparison.Ordinal) &&
                   waterFortDetail.Contains("destination is Water and armyId=14525 reports CanMoveOnWater=False", StringComparison.Ordinal) &&
                   !waterFortDetail.Contains("9999", StringComparison.Ordinal),
                $"LiveVisible PlayerPathUnavailable must surface visible district/flags/water facts without inventing FortifiedDistrict or leaking stealthed armies:\n{waterFortDetail}");

            // Fogged destination keeps exact Movement11 OutsideLiveSight output and ignores hidden NodeFlags.
            destHex.VisibilityState = "ExploredFogged";
            destHex.NodeFlags = "PrivateRoad|CannotClimbFortification";
            string fogDetail = SimulationOrderToolHandler.PathFailureDetail(cmd, res, view);
            Assert(fogDetail.Contains("OutsideLiveSight", StringComparison.Ordinal) &&
                   fogDetail.Contains("(24,27) outside live sight", StringComparison.Ordinal) &&
                   !fogDetail.Contains("PrivateRoad", StringComparison.Ordinal) &&
                   !fogDetail.Contains("FortifiedDistrict", StringComparison.Ordinal) &&
                   !fogDetail.Contains("Water", StringComparison.Ordinal) &&
                   !fogDetail.Contains("Origin territory", StringComparison.Ordinal),
                $"Fogged PlayerPathUnavailable must remain strictly withheld:\n{fogDetail}");

            // Ensure origin tile remains unused warning-free for symmetry check.
            Assert(view.Map.ExploredHexTiles.Any(h => h.TileIndex == originTile && h.VisibilityState == "LiveVisible"),
                "Origin tile must remain LiveVisible in fixture.");
        });

        run("SR03-3: A-P0-2 0-step Fail closures, Ransack failure-flag forwarding & deep-water FiniteTurns pins remain intact", () =>
        {
            string root = FindRepoRoot();
            string routePreviewSrc = ReadRepo(root, "src/HumankindLLMBridge/Orders/MilitaryAndCombatOrdersRoutePreview.cs");
            string armyCursorSrc = ReadRepo(root, "src/HumankindLLMBridge/Orders/ArmyCursor.cs");
            string extractorSrc = ReadRepo(root, "src/HumankindLLMBridge/Extractors/MilitaryAndCombatExtractor.cs");

            Assert(routePreviewSrc.Contains("sourceTile != targetTile && q.AStarResults.StepCount == 0", StringComparison.Ordinal) &&
                   routePreviewSrc.Contains("BuildLiveVisibleWorldArea(", StringComparison.Ordinal),
                "A-P0-2 0-step Fail rejection and LiveVisible area scoping must stay intact in MilitaryAndCombatOrdersRoutePreview.cs.");
            Assert(armyCursorSrc.Contains("sourceTile != targetTile && result.StepCount == 0", StringComparison.Ordinal) &&
                   armyCursorSrc.Contains("q.PathToTarget.ResultStatus != PathResultStatus.Success", StringComparison.Ordinal) &&
                   armyCursorSrc.Contains("ArmyFailures=PlayerFlags(q.ArmyActionFailureFlags)", StringComparison.Ordinal),
                "ArmyCursor.cs must keep 0-step Fail rejection and full PlayerFlags(q.ArmyActionFailureFlags) forwarding.");
            Assert(extractorSrc.Contains("TurnsBeforeDyingInDeepWater = NativeValue.FiniteTurns(unit.TurnsBeforeDyingInDeepWater)", StringComparison.Ordinal),
                "MilitaryAndCombatExtractor.cs must guard TurnsBeforeDyingInDeepWater with NativeValue.FiniteTurns.");
        });

        run("SR03-4: LateWarTelemetryPanels.AppendAirPatrolsAndInfrastructure forwards PromptBudgetPolicy and MapRouteLens split works", () =>
        {
            var view = BuildBaseView(seat: 0, turn: 420, frame: 500, width: 20, height: 10);
            for (int i = 1; i <= 30; i++)
                view.Map.ExploredTerritories.Add(new TerritoryCompleteState { TerritoryIndex = i, OwnerEmpireIndex = 0 });
            var lateDto = new LateWarTelemetryDto
            {
                ViewerEmpireIndex = 0,
                Turn = 420,
                SandboxFrame = 500,
                TerritoryAirPatrols = new List<TerritoryAirPatrolDto>()
            };
            // 4 patrolled territories sharing unit 9001UL triggers ShouldGroupAirPatrols -> 26 uncovered (Terr#5..30).
            for (int i = 1; i <= 4; i++)
            {
                lateDto.TerritoryAirPatrols.Add(new TerritoryAirPatrolDto
                {
                    TerritoryIndex = i,
                    PatrollingUnitCount = 1,
                    ForeignPatrollingUnitCount = 0,
                    OwnPatrollingUnitGuids = new List<ulong> { 9001UL }
                });
            }

            var sbLegacy = new StringBuilder();
            var sbHi = new StringBuilder();
            LateWarTelemetryPanels.AppendAirPatrolsAndInfrastructure(sbLegacy, lateDto, view, PromptBudgetPolicy.Legacy80K);
            LateWarTelemetryPanels.AppendAirPatrolsAndInfrastructure(sbHi, lateDto, view, PromptBudgetPolicy.HighCapacity1M70);

            Assert(sbLegacy.ToString().Contains("(+2 more)", StringComparison.Ordinal) &&
                   !sbLegacy.ToString().Contains("Terr#30", StringComparison.Ordinal),
                $"Legacy80K AppendAirPatrolsAndInfrastructure must cap uncovered territories at 24:\n{sbLegacy}");
            Assert(!sbHi.ToString().Contains("(+2 more)", StringComparison.Ordinal) &&
                   sbHi.ToString().Contains("Terr#30", StringComparison.Ordinal),
                $"HighCapacity1M70 AppendAirPatrolsAndInfrastructure must forward policy and list all 26 uncovered territories:\n{sbHi}");

            // Split helper IsDeepWaterHex remains publicly accessible on LiveMapDatabase.
            var deepHex = new HexTileCompleteState { IsWater = true, MovementType = "DeepWater", TerrainType = "TerrainType_Ocean" };
            var coastHex = new HexTileCompleteState { IsWater = true, MovementType = "CoastalWater", TerrainType = "TerrainType_Coast" };
            Assert(LiveMapDatabase.IsDeepWaterHex(deepHex) && !LiveMapDatabase.IsDeepWaterHex(coastHex),
                "MapRouteLens.DeepWater split must preserve LiveMapDatabase.IsDeepWaterHex behavior.");
        });

        run("SR03-5: Modified and created SR-03 files obey line caps, EOL invariants, zero BOM, balanced braces, and strict purity", () =>
        {
            string root = FindRepoRoot();
            var files = new (string Rel, int MaxLines, bool ExpectCrlf)[]
            {
                ("src/HumankindArena.CliHost/Map/PlayerPath.cs", 980, false),
                ("src/HumankindArena.Orchestrator/Tools/Simulation/PathFailureDetail.cs", 1000, false),
                ("src/HumankindArena.Orchestrator/Tools/BattleApproachFeedback.cs", 1000, false),
                ("src/HumankindArena.CliHost/Map/MapRouteLens.cs", 900, true),
                ("src/HumankindArena.CliHost/Map/MapRouteLens.DeepWater.cs", 250, false),
                ("src/HumankindArena.CliHost/Panels/LateWarTelemetryPanels.cs", 650, false),
                ("src/HumankindArena.Orchestrator/Tests/SR02MilTacticalTests.cs", 1000, false),
                ("src/HumankindArena.Orchestrator/Tests/SR03MilTacticalTests.cs", 1000, false)
            };

            foreach (var (rel, maxLines, expectCrlf) in files)
            {
                string full = Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar));
                byte[] bytes = File.ReadAllBytes(full);
                Assert(!(bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF),
                    rel + " must not contain a UTF-8 BOM.");
                if (expectCrlf)
                {
                    int crlf = 0;
                    int lf = 0;
                    for (int i = 0; i < bytes.Length; i++)
                    {
                        if (bytes[i] == (byte)'\n')
                        {
                            lf++;
                            if (i > 0 && bytes[i - 1] == (byte)'\r') crlf++;
                        }
                    }
                    Assert(lf > 0 && crlf == lf, rel + " must preserve pure CRLF line endings.");
                }
                else
                {
                    Assert(!bytes.Contains((byte)'\r'), rel + " must use pure LF line endings.");
                }
                string raw = Encoding.UTF8.GetString(bytes);
                int lines = raw.Split('\n').Length - (raw.EndsWith("\n", StringComparison.Ordinal) ? 1 : 0);
                Assert(lines <= maxLines, $"{rel} has {lines} lines (cap {maxLines}).");
                string stripped = StripCommentsAndStrings(raw);
                Assert(CountBraces(stripped) == 0, rel + " has unbalanced braces.");
                Assert(!Regex.IsMatch(stripped, @"catch\s*\{\s*\}"), rel + " must not contain empty catch blocks.");
                Assert(!Regex.IsMatch(stripped, @"\?\?\s*0\b") && !Regex.IsMatch(stripped, @"\?\?\s*int\.MaxValue\b"),
                    rel + " must not contain ?? 0 or ?? int.MaxValue.");
            }
        });

        run("SR03-6 (R22 + R26): Paired fortification truthfulness and all 6 R26 path states (LiveVisible, ExploredFogged, Unknown, Stale, 0-step Fail, Cross-fog)", () =>
        {
            // R22 (a): Unfortified named own district -> reports district name + native IsFortified=False, NEVER FortifiedDistrict.
            var r22View = BuildArmy14525View();
            int tile = 27 * 76 + 24;
            var hex = r22View.Map.ExploredHexTiles.Single(h => h.TileIndex == tile);
            hex.DistrictName = "Extension_Market";
            hex.NodeFlags = string.Empty;
            r22View.Settlements.Add(new SettlementCompleteState
            {
                SettlementGuid = 701UL,
                Districts = new List<DistrictCompleteState>
                {
                    new() { DistrictGuid = 702UL, TileIndex = tile, Column = 24, Row = 27, IsFortified = false }
                }
            });
            string unfort = SimulationOrderToolHandler.FormatVisibleFortificationBlocker(hex, r22View);
            Assert(unfort.Contains("visible district: Extension_Market", StringComparison.Ordinal) &&
                   unfort.Contains("native IsFortified=False", StringComparison.Ordinal) &&
                   !unfort.Contains("FortifiedDistrict", StringComparison.Ordinal),
                $"R22 unfortified own district must report IsFortified=False without FortifiedDistrict:\n{unfort}");

            // R22 (b): Foreign/unmatched named district -> reports district name only, zero fortification assertion.
            hex.DistrictName = "Extension_Harbour";
            r22View.Settlements.Clear();
            string foreignUnmatched = SimulationOrderToolHandler.FormatVisibleFortificationBlocker(hex, r22View);
            Assert(foreignUnmatched == "visible district: Extension_Harbour",
                $"R22 unmatched named district must report only district name:\n{foreignUnmatched}");

            // R22 (c): Fortified own district -> reports native IsFortified=True without invented FortifiedDistrict.
            hex.DistrictName = "Extension_CityCenter";
            r22View.Settlements.Add(new SettlementCompleteState
            {
                SettlementGuid = 701UL,
                Districts = new List<DistrictCompleteState>
                {
                    new() { DistrictGuid = 703UL, TileIndex = tile, Column = 24, Row = 27, IsFortified = true }
                }
            });
            string fortOwn = SimulationOrderToolHandler.FormatVisibleFortificationBlocker(hex, r22View);
            Assert(fortOwn.Contains("visible district: Extension_CityCenter", StringComparison.Ordinal) &&
                   fortOwn.Contains("native IsFortified=True", StringComparison.Ordinal) &&
                   !fortOwn.Contains("FortifiedDistrict", StringComparison.Ordinal),
                $"R22 fortified own district must report native IsFortified=True:\n{fortOwn}");

            // R22 (d): Visible battle fortification fact without own district match.
            r22View.Settlements.Clear();
            r22View.Military.ActiveBattles.Add(new BattleCompleteState
            {
                BattleGuid = 888UL,
                ViewerTurn = new BattleViewerTurnDto
                {
                    VisibleFortifications = new List<VisibleFortification> { new() { TileIndex = tile, EmpireIndex = 2 } }
                }
            });
            string battleFort = SimulationOrderToolHandler.FormatVisibleFortificationBlocker(hex, r22View);
            Assert(battleFort.Contains("visible battle fortification present", StringComparison.Ordinal) &&
                   !battleFort.Contains("FortifiedDistrict", StringComparison.Ordinal),
                $"R22 visible battle fortification must be reported explicitly:\n{battleFort}");

            // R22 (e): Nameless plain LiveVisible hex -> empty string.
            r22View.Military.ActiveBattles.Clear();
            hex.DistrictName = string.Empty;
            hex.NodeFlags = string.Empty;
            Assert(SimulationOrderToolHandler.FormatVisibleFortificationBlocker(hex, r22View).Length == 0,
                "R22 nameless unfortified LiveVisible hex must emit empty fortification string.");

            // R22 (f): ExploredFogged named fortified hex -> empty string (never leak fogged district/flags).
            hex.VisibilityState = "ExploredFogged";
            hex.DistrictName = "Extension_Fort";
            hex.NodeFlags = "ClimbWall|CannotClimbFortification";
            Assert(SimulationOrderToolHandler.FormatVisibleFortificationBlocker(hex, r22View).Length == 0,
                "R22 ExploredFogged hex must emit empty string.");

            // R26 across all 6 states (LiveVisible & ExploredFogged already verified in SR03-1/SR03-2).
            var r26View = BuildArmy14525View();
            var r26Army = r26View.Military.OwnArmies.Single();
            int originTile = 26 * 76 + 24;
            int destTile = 27 * 76 + 24;

            // R26 (3): Unknown / unexplored tile (absent from ExploredHexTiles).
            int unknownTile = 28 * 76 + 24;
            var unknownAnswer = new RoutePreviewResponseDto
            {
                Succeeded = false, TerrainOnly = true, ViewerEmpireIndex = 0, ArmyGuid = 14525UL,
                OriginTileIndex = originTile, TargetTileIndex = unknownTile,
                LoadId = r26View.Meta.LoadId, Turn = r26View.Meta.Turn, TotalSteps = 0,
                UnexploredBoundaryTileIndex = -1, Steps = new List<RouteStepDto>(), StepTileIndices = new List<int>()
            };
            string unknownRoute = LiveMapDatabase.FormatRoutePreview(r26View, r26Army, 24, 28, unknownAnswer);
            Assert(unknownRoute.Contains("Route withheld outside live sight", StringComparison.Ordinal) &&
                   !unknownRoute.Contains("Your explored map shows", StringComparison.Ordinal),
                $"R26 unknown tile must withhold without fabricating explored terrain:\n{unknownRoute}");
            var unknownCmd = new GameActionCommandDto
            {
                ActionId = "sr03-unk", ActionType = "move_army",
                Parameters = new Dictionary<string, string> { ["armyGuid"] = "14525", ["tileIndex"] = unknownTile.ToString(), ["maxTurns"] = "2" }
            };
            var unknownRes = new GameActionResultDto
            {
                ActionId = "sr03-unk", ActionType = "move_army", Succeeded = false, IsTimeout = false,
                OutcomeKind = OrderOutcomeKind.Failed, OrderResponse = "PlayerPathUnavailable", PathResultStatus = null
            };
            string unknownDetail = SimulationOrderToolHandler.PathFailureDetail(unknownCmd, unknownRes, r26View);
            Assert(!unknownDetail.Contains("OutsideLiveSight", StringComparison.Ordinal) &&
                   !unknownDetail.Contains("LiveVisible", StringComparison.Ordinal),
                $"R26 unknown PathFailureDetail must stay neutral:\n{unknownDetail}");

            // R26 (4): Stale envelope (even with TerrainOnly=true) reports RequestStatus=Stale honestly.
            var staleAnswer = new RoutePreviewResponseDto
            {
                Succeeded = false, TerrainOnly = true, RequestStatus = "Stale", ViewerEmpireIndex = 0, ArmyGuid = 14525UL,
                OriginTileIndex = originTile, TargetTileIndex = destTile,
                LoadId = r26View.Meta.LoadId, Turn = r26View.Meta.Turn, TotalSteps = 0,
                UnexploredBoundaryTileIndex = -1, Steps = new List<RouteStepDto>(), StepTileIndices = new List<int>()
            };
            string staleRoute = LiveMapDatabase.FormatRoutePreview(r26View, r26Army, 24, 27, staleAnswer);
            Assert(staleRoute.Contains("Route request Stale", StringComparison.Ordinal) &&
                   !staleRoute.Contains("Route withheld outside live sight", StringComparison.Ordinal) &&
                   !staleRoute.Contains("LiveVisible route", StringComparison.Ordinal),
                $"R26 stale route must report Stale honestly:\n{staleRoute}");

            // R26 (5): 0-step Fail (PathResultStatus="Fail", Steps.Count=0, LiveVisible) stays neutral without claiming fog.
            var zeroFailAnswer = new RoutePreviewResponseDto
            {
                Succeeded = false, TerrainOnly = false, RequestStatus = "Completed", PathResultStatus = "Fail",
                ViewerEmpireIndex = 0, ArmyGuid = 14525UL, OriginTileIndex = originTile, TargetTileIndex = destTile,
                LoadId = r26View.Meta.LoadId, Turn = r26View.Meta.Turn, TotalSteps = 0,
                UnexploredBoundaryTileIndex = -1, Steps = new List<RouteStepDto>(), StepTileIndices = new List<int>()
            };
            string zeroFailRoute = LiveMapDatabase.FormatRoutePreview(r26View, r26Army, 24, 27, zeroFailAnswer);
            Assert(zeroFailRoute.Contains("Player path status Fail", StringComparison.Ordinal) &&
                   zeroFailRoute.Contains("Origin territory E2 ViewerAccess.CanCrossTerritory=False", StringComparison.Ordinal) &&
                   zeroFailRoute.Contains("unconfirmed", StringComparison.Ordinal) &&
                   !zeroFailRoute.Contains("outside live sight", StringComparison.Ordinal),
                $"R26 0-step Fail on LiveVisible must report neutral observations without claiming fog:\n{zeroFailRoute}");

            // R26 (6): Cross-fog multi-step path containing a fogged intermediate tile fails closed without leaking the intermediate tile.
            int midTile = 26 * 76 + 25;
            r26View.Map.ExploredHexTiles.Add(new HexTileCompleteState
            {
                TileIndex = midTile, Column = 25, Row = 26, VisibilityState = "ExploredFogged",
                TerrainType = "TerrainType_Mountain", NodeFlags = "PrivateRoad"
            });
            var crossFogAnswer = new RoutePreviewResponseDto
            {
                Succeeded = true, TerrainOnly = false, RequestStatus = "Completed", PathResultStatus = "Success",
                ViewerEmpireIndex = 0, ArmyGuid = 14525UL, OriginTileIndex = originTile, TargetTileIndex = destTile,
                LoadId = r26View.Meta.LoadId, Turn = r26View.Meta.Turn, TotalSteps = 2, TurnsRequired = 1,
                UnexploredBoundaryTileIndex = -1,
                StepTileIndices = new List<int> { midTile, destTile },
                Steps = new List<RouteStepDto>
                {
                    new() { StepIndex = 0, TileIndex = midTile, Column = 25, Row = 26, TurnIndex = 0, IsExplored = true, TransitionFlags = "None" },
                    new() { StepIndex = 1, TileIndex = destTile, Column = 24, Row = 27, TurnIndex = 1, IsExplored = true, TransitionFlags = "None" }
                }
            };
            string crossFogRoute = LiveMapDatabase.FormatRoutePreview(r26View, r26Army, 24, 27, crossFogAnswer);
            Assert(crossFogRoute.Contains("Route unavailable. Refresh this formation and destination.", StringComparison.Ordinal) &&
                   !crossFogRoute.Contains("Mountain", StringComparison.Ordinal) &&
                   !crossFogRoute.Contains("PrivateRoad", StringComparison.Ordinal) &&
                   !crossFogRoute.Contains("(25,26)", StringComparison.Ordinal),
                $"R26 cross-fog intermediate tile must fail closed without leaking hidden tile info:\n{crossFogRoute}");
        });
    }

    private static EmpireCompleteHumanView BuildArmy14525View()
    {
        var view = BuildBaseView(seat: 0, turn: 203, frame: 900, width: 76, height: 48);
        view.UnavailableSections = new List<string>();
        view.Map.HexTilesIncluded = true;
        view.Map.ExploredTerritories.Add(new TerritoryCompleteState { TerritoryIndex = 40, OwnerEmpireIndex = 2 });
        view.Map.ExploredTerritories.Add(new TerritoryCompleteState { TerritoryIndex = 39, OwnerEmpireIndex = 0 });
        view.Map.ExploredHexTiles.Add(new HexTileCompleteState
        {
            TileIndex = 26 * 76 + 24, Column = 24, Row = 26, TerritoryIndex = 40,
            VisibilityState = "LiveVisible", TerrainType = "TerrainType_Prairie", Elevation = 1
        });
        view.Map.ExploredHexTiles.Add(new HexTileCompleteState
        {
            TileIndex = 27 * 76 + 24, Column = 24, Row = 27, TerritoryIndex = 39,
            VisibilityState = "LiveVisible", TerrainType = "TerrainType_Prairie", Elevation = 1
        });
        view.Military.OwnArmies.Add(new ArmyCompleteState
        {
            ArmyGuid = 14525UL, OwnerEmpireIndex = 0, TileIndex = 26 * 76 + 24, Column = 24, Row = 26,
            CanMoveOnWater = false, IsLocked = false,
            Units = new List<UnitCompleteState> { new() { UnitGuid = 1UL, MovementRatio = 1f, MovementRatioExact = 1m } }
        });
        view.Diplomacy.MajorRelations.Add(new MajorDiplomaticRelationDto
        {
            OtherEmpireIndex = 2,
            DiplomaticState = "Peace",
            IsAtWar = false,
            ViewerAccess = new EmbassyAccessDto
            {
                ViewerEmpireIndex = 0, PartnerEmpireIndex = 2, CanCrossTerritory = false, CanCrossCity = false
            }
        });
        return view;
    }

    private static EmpireCompleteHumanView BuildBaseView(int seat, int turn, int frame, int width, int height) => new()
    {
        Meta = new TurnMetaAndVictoryState
        {
            EmpireIndex = seat, Turn = turn, SandboxFrame = frame,
            GameId = "sr03-mil-game", LoadId = "sr03-mil-load",
            BridgeVersion = ArenaRelease.Current,
            WorldWidth = width, WorldHeight = height, WorldWrap = true,
            NumberOfMajorEmpires = 4, IsAlive = true,
            KnownFameStandings = Enumerable.Range(0, 4).Select(i => new FameStandingDto
            {
                EmpireIndex = i, IsSelf = i == seat, IsAlive = true, EmpireName = $"Empire{i}", Rank = i + 1
            }).ToList()
        }
    };

    private static string ReadRepo(string root, string rel) =>
        File.ReadAllText(Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar)), Encoding.UTF8);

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

    private static string StripCommentsAndStrings(string source) =>
        Regex.Replace(
            source,
            @"(@""(?:""""|[^""])*""|""(?:\\.|[^""\\])*""|'(?:\\.|[^'\\])*')|//[^\r\n]*|/\*[\s\S]*?\*/",
            m => m.Groups[1].Success ? "\"\"" : string.Empty);

    private static int CountBraces(string code)
    {
        int depth = 0;
        foreach (char c in code)
        {
            if (c == '{') depth++;
            else if (c == '}') depth--;
        }
        return depth;
    }

    private static void Assert(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException("SR03-MilTactical assertion failed: " + message);
    }
}
