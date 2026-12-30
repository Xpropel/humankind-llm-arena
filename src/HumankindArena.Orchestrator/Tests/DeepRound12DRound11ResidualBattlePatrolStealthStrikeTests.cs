using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;

public static class DeepRound12DRound11ResidualBattlePatrolStealthStrikeTests
{
    private static void Assert(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException(message);
    }

    private static int CountOccurrences(string text, string needle)
    {
        int count = 0;
        int idx = 0;
        while ((idx = text.IndexOf(needle, idx, StringComparison.Ordinal)) >= 0)
        {
            count++;
            idx += needle.Length;
        }
        return count;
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

    private static EmpireCompleteHumanView BuildBaseView(int seat = 0, int turn = 356, int width = 50, int height = 40)
    {
        return new EmpireCompleteHumanView
        {
            Meta = new TurnMetaAndVictoryState
            {
                BridgeVersion = "0.6.17",
                GameId = "game-r12d",
                LoadId = "load-r12d",
                SandboxFrame = 4560,
                Turn = turn,
                WorldWidth = width,
                WorldHeight = height,
                WorldWrap = true,
                EmpireIndex = seat,
                EmpireName = $"Empire{seat}",
                NumberOfMajorEmpires = 4,
                IsAlive = true,
                KnownFameStandings = new List<FameStandingDto>
                {
                    new() { EmpireIndex = 0, EmpireName = "Turks", IsSelf = seat == 0, IsAlive = true },
                    new() { EmpireIndex = 1, EmpireName = "Japanese", IsSelf = seat == 1, IsAlive = true },
                    new() { EmpireIndex = 2, EmpireName = "Egyptians", IsSelf = seat == 2, IsAlive = true }
                }
            },
            EraAndCulture = new EraAndCultureState
            {
                CurrentEraIndex = 6,
                CurrentFactionName = "Civilization_Era6_Turks",
                CurrentFactionLocalizedName = "Turks"
            },
            Map = new MapVisionState
            {
                HexTilesIncluded = true,
                TotalWorldTiles = width * height
            }
        };
    }

    private static ArmyCompleteState MakeOwnArmy(ulong guid, int col, int row, int terrIdx, int width = 50) =>
        new()
        {
            ArmyGuid = guid,
            OwnerEmpireIndex = 0,
            Column = col,
            Row = row,
            TileIndex = row * width + col,
            TerritoryIndex = terrIdx,
            CombatStrength = 200f,
            HealthRatio = 1f,
            MovementSpeed = 6f,
            Units = new List<UnitCompleteState>
            {
                new() { UnitGuid = guid * 10UL + 1UL, DefinitionName = "LandUnit_Era6_Common_Tank", LocalizedName = "Tank", HealthRatio = 1f }
            }
        };

    public static void Run(Action<string, Action> runTest)
    {
        runTest("DeepR12D-1: Large battle:<id> collapses >=12 arena grid & >=12 reinforcement edges to 1 summary pointing to battle:<id>:terrain while :terrain keeps 100% and <12 battles stay inline", () =>
        {
            var view = BuildBaseView(seat: 0, width: 50, height: 40);
            var arenaTiles = new List<int>();
            var edgeTiles = new List<int>();

            view.Map.ExploredTerritories.Add(new TerritoryCompleteState { TerritoryIndex = 7, OwnerEmpireIndex = 1 });
            // 48 live-visible arena cells across 4 rows (y=10..13, x=10..21); 20 of them are reinforcement edges.
            for (int row = 10; row <= 13; row++)
            {
                for (int col = 10; col <= 21; col++)
                {
                    int idx = row * 50 + col;
                    arenaTiles.Add(idx);
                    view.Map.ExploredHexTiles.Add(new HexTileCompleteState
                    {
                        TileIndex = idx,
                        Column = col,
                        Row = row,
                        TerritoryIndex = 7,
                        TerrainType = col % 2 == 0 ? "TerrainType_Grassland" : "TerrainType_Forest",
                        Elevation = row - 8,
                        DistrictName = (row == 11 && col == 14) ? "Extension_Base_CityCenter" : null,
                        VisibilityState = "LiveVisible"
                    });
                    if (edgeTiles.Count < 20 && (row == 10 || row == 13))
                        edgeTiles.Add(idx);
                }
            }
            // Add fogged tiles in both lists — must NEVER leak into counts or terrain output!
            int fogTile = 14 * 50 + 10;
            view.Map.ExploredHexTiles.Add(new HexTileCompleteState
            {
                TileIndex = fogTile,
                Column = 10,
                Row = 14,
                TerritoryIndex = 7,
                TerrainType = "TerrainType_SecretFogMountain",
                Elevation = 9,
                VisibilityState = "ExploredFogged"
            });
            arenaTiles.Add(fogTile);
            edgeTiles.Add(fogTile);

            int ownUnitTile = 10 * 50 + 10;
            int enemyUnitTile = 11 * 50 + 15;
            int wallTile = 11 * 50 + 14;
            int cpTile = 12 * 50 + 16;

            view.Military.OwnArmies.Add(MakeOwnArmy(6001UL, 5, 5, 7));

            var largeBattle = new BattleCompleteState
            {
                BattleGuid = 45641UL,
                BattleType = "Field",
                BattleState = "ContenderRound",
                CurrentRound = 2,
                MaximumRoundCount = 12,
                BattleTileIndex = wallTile,
                BattleColumn = 14,
                BattleRow = 11,
                AttackerEmpireIndex = 0,
                DefenderEmpireIndex = 1,
                EmpirePlayingIndex = 0,
                ViewerTurn = new BattleViewerTurnDto
                {
                    EmpireIndex = 0,
                    CurrentTurn = 1,
                    BattleState = "ContenderRound",
                    ViewerRole = "Attacker",
                    OwnGroupRole = "Attacker",
                    OwnContenderVerified = true,
                    PlayerControlEnabled = true,
                    ForceAIControl = false,
                    AutoDeploy = false,
                    VisibleArenaTiles = arenaTiles,
                    VisibleReinforcementEdges = edgeTiles,
                    VisibleFortifications = new List<VisibleFortification>
                    {
                        new() { TileIndex = wallTile, EmpireIndex = 1, HealthRatio = 0.8f, VisibleGroupRole = "Defender" }
                    },
                    VisibleCapturePoints = new List<BattleCapturePointDto>
                    {
                        new() { TileIndex = cpTile, Column = 16, Row = 12, OwnerEmpireIndex = 1, OwnerGroup = "Defender", IsVisibleToViewer = true }
                    }
                },
                Reinforcements = new List<BattleReinforcementDto>
                {
                    new()
                    {
                        ArmyGuid = 6001UL,
                        TileIndex = 5 * 50 + 5,
                        EmpireIndex = 0,
                        OwnCandidate = true,
                        IsVisibleToViewer = true,
                        CanJoinHere = true,
                        DestinationTileIndex = -1
                    }
                },
                Report = new BattleReportDto
                {
                    Available = true,
                    RoundCount = 2,
                    AttackerEmpireIndex = 0,
                    DefenderEmpireIndex = 1,
                    Units = new List<BattleReportUnitDto>
                    {
                        new()
                        {
                            BattleUnitGuid = 5101UL,
                            UnitGuid = 60011UL,
                            EmpireIndex = 0,
                            TileIndex = ownUnitTile,
                            Column = 10,
                            Row = 10,
                            BattleUnitState = "Deployed",
                            IsVisibleToViewer = true,
                            DefinitionName = "LandUnit_Era6_Common_Tank",
                            LocalizedName = "Tank",
                            HealthRatio = 1f,
                            CanMove = true,
                            CanAttack = true,
                            ViewerTurn = new BattleViewerUnitTurnDto { IsTurnFinished = false, IsDeployedAndIdle = true, MovementRatio = 1f, AttackRange = 4f }
                        },
                        new()
                        {
                            BattleUnitGuid = 5201UL,
                            EmpireIndex = 1,
                            TileIndex = enemyUnitTile,
                            Column = 15,
                            Row = 11,
                            BattleUnitState = "Deployed",
                            IsVisibleToViewer = true,
                            DefinitionName = "Unit_TestRiflemen",
                            LocalizedName = "Riflemen",
                            HealthRatio = 0.9f,
                            CombatStrength = 55f,
                            VisibleGroupRole = "Defender"
                        }
                    }
                }
            };
            view.Military.ActiveBattles.Add(largeBattle);

            string mainPanel = EnginePanelInspector.InspectPanel(view, "military", "battle:45641");
            Assert(mainPanel.Contains("Visible arena: 48 cells across 4 rows; 20 reinforcement edges — inspect `view_panel(tab=\"military\", targetId=\"battle:45641:terrain\")` for full terrain grid & edge coordinates.", StringComparison.Ordinal),
                $"Large default battle:<id> must emit the 1-line collapsed arena/edge summary pointing to :terrain:\n{mainPanel}");
            Assert(mainPanel.Contains("Visible reinforcement edges: 20 tiles — inspect `view_panel(tab=\"military\", targetId=\"battle:45641:terrain\")` for full edge coordinates.", StringComparison.Ordinal),
                $"Large default battle:<id> must replace >=12 inline edge coordinates with a concise pointer to :terrain:\n{mainPanel}");
            Assert(!mainPanel.Contains("Visible arena by y.", StringComparison.Ordinal) &&
                   !mainPanel.Contains("y=10 ", StringComparison.Ordinal) &&
                   !mainPanel.Contains("y=13 ", StringComparison.Ordinal) &&
                   !mainPanel.Contains("(10,10) (11,10) (12,10)", StringComparison.Ordinal) &&
                   !mainPanel.Contains("SecretFogMountain", StringComparison.Ordinal),
                $"Large default battle:<id> must omit full y=... grid, omit 20-coord edge dump, and never leak fogged tiles:\n{mainPanel}");
            Assert(mainPanel.Contains("Fortified district (14,11)", StringComparison.Ordinal) &&
                   mainPanel.Contains("Capture point (16,12)", StringComparison.Ordinal) &&
                   mainPanel.Contains("Visible E1 Riflemen at (15,11)", StringComparison.Ordinal) &&
                   mainPanel.Contains("battleUnitId=5101", StringComparison.Ordinal),
                $"Large default battle:<id> must retain fortifications, capture points, visible enemy units, and own unit rows:\n{mainPanel}");

            // battle:<id>:terrain MUST keep 100% of full arena grid & all 20 live-visible edge coordinates while excluding fogged tiles!
            string terrainPanel = EnginePanelInspector.InspectPanel(view, "military", "battle:45641:terrain");
            Assert(terrainPanel.Contains("Visible arena by y.", StringComparison.Ordinal) &&
                   terrainPanel.Contains("y=10 ", StringComparison.Ordinal) &&
                   terrainPanel.Contains("y=13 ", StringComparison.Ordinal) &&
                   terrainPanel.Contains("10/Grassland/2", StringComparison.Ordinal) &&
                   terrainPanel.Contains("Visible reinforcement edges: (10,10) (11,10)", StringComparison.Ordinal) &&
                   terrainPanel.Contains("(17,13)", StringComparison.Ordinal) &&
                   !terrainPanel.Contains("SecretFogMountain", StringComparison.Ordinal) &&
                   !terrainPanel.Contains("(10,14)", StringComparison.Ordinal),
                $"battle:<id>:terrain must render 100% full grid and all live-visible reinforcement edges while excluding fogged tiles:\n{terrainPanel}");

            // Small battle (<12 arena cells and <12 reinforcement edges) MUST stay inline on default battle:<id>!
            var smallBattle = new BattleCompleteState
            {
                BattleGuid = 45642UL,
                BattleType = "Field",
                BattleState = "ContenderRound",
                CurrentRound = 1,
                MaximumRoundCount = 6,
                BattleTileIndex = ownUnitTile,
                BattleColumn = 10,
                BattleRow = 10,
                AttackerEmpireIndex = 0,
                DefenderEmpireIndex = 1,
                EmpirePlayingIndex = 0,
                ViewerTurn = new BattleViewerTurnDto
                {
                    EmpireIndex = 0,
                    CurrentTurn = 0,
                    BattleState = "ContenderRound",
                    ViewerRole = "Attacker",
                    OwnGroupRole = "Attacker",
                    OwnContenderVerified = true,
                    PlayerControlEnabled = true,
                    VisibleArenaTiles = arenaTiles.Take(6).ToList(),
                    VisibleReinforcementEdges = edgeTiles.Take(4).ToList()
                },
                Reinforcements = largeBattle.Reinforcements,
                Report = new BattleReportDto { Available = true, RoundCount = 1, Units = largeBattle.Report.Units }
            };
            view.Military.ActiveBattles.Add(smallBattle);
            string smallPanel = EnginePanelInspector.InspectPanel(view, "military", "battle:45642");
            Assert(smallPanel.Contains("Visible arena by y.", StringComparison.Ordinal) &&
                   smallPanel.Contains("y=10 ", StringComparison.Ordinal) &&
                   smallPanel.Contains("Visible reinforcement edges (10,10) (11,10) (12,10) (13,10)", StringComparison.Ordinal) &&
                   !smallPanel.Contains("for full terrain grid & edge coordinates", StringComparison.Ordinal),
                $"Small battle (<12 cells and <12 edges) must keep terrain grid and edges inline verbatim:\n{smallPanel}");
        });

        runTest("DeepR12D-2: battle:<id>:roster omits cannot direct-join / reinforcement block and default battle:<id> deduplicates duplicate reinforcement ArmyGuids", () =>
        {
            var view = BuildBaseView(seat: 0, width: 50, height: 40);
            var battle = new BattleCompleteState
            {
                BattleGuid = 45641UL,
                BattleType = "Siege",
                BattleState = "Siege",
                CurrentRound = null,
                MaximumRoundCount = 18,
                AttackerEmpireIndex = 0,
                DefenderEmpireIndex = 1,
                ViewerTurn = new BattleViewerTurnDto
                {
                    EmpireIndex = 0,
                    BattleState = "Siege",
                    ViewerRole = "Attacker",
                    OwnGroupRole = "Attacker",
                    OwnContenderVerified = true,
                    PlayerControlEnabled = true
                },
                Report = new BattleReportDto
                {
                    Available = true,
                    RoundCount = -1,
                    Units = new List<BattleReportUnitDto>
                    {
                        new()
                        {
                            BattleUnitGuid = 7101UL,
                            UnitGuid = 71011UL,
                            EmpireIndex = 0,
                            BattleUnitState = "Reserve",
                            IsUndeployed = true,
                            IsVisibleToViewer = true,
                            DefinitionName = "LandUnit_Era6_Common_Tank",
                            LocalizedName = "Tank",
                            HealthRatio = 1f
                        }
                    }
                }
            };

            // 6 distinct armies refusing CannotJoinInnerAreaOfBattle, with duplicates for the first 2 ArmyGuids!
            for (int i = 0; i < 6; i++)
            {
                ulong aid = (ulong)(5993 + i * 10);
                int tile = 2 * 50 + (10 + i);
                view.Military.OwnArmies.Add(MakeOwnArmy(aid, 10 + i, 2, 5));
                var row = new BattleReinforcementDto
                {
                    ArmyGuid = aid,
                    TileIndex = tile,
                    EmpireIndex = 0,
                    OwnCandidate = true,
                    IsVisibleToViewer = true,
                    CanJoinHere = false,
                    DestinationTileIndex = -1,
                    DirectJoinFailure = new EngineFlags
                    {
                        EnumType = "BattleReinforcementFailureFlags",
                        MaskHex = "0x1000",
                        Names = new[] { "CannotJoinInnerAreaOfBattle" }
                    }
                };
                battle.Reinforcements.Add(row);
                if (i < 2)
                {
                    // Duplicate engine row for same ArmyGuid must be deduplicated!
                    battle.Reinforcements.Add(new BattleReinforcementDto
                    {
                        ArmyGuid = aid,
                        TileIndex = tile,
                        EmpireIndex = 0,
                        OwnCandidate = true,
                        IsVisibleToViewer = true,
                        CanJoinHere = false,
                        DestinationTileIndex = -1,
                        DirectJoinFailure = row.DirectJoinFailure
                    });
                }
            }
            // DirectJoin=True army also duplicated in raw list!
            view.Military.OwnArmies.Add(MakeOwnArmy(99001UL, 20, 2, 5));
            for (int dup = 0; dup < 2; dup++)
            {
                battle.Reinforcements.Add(new BattleReinforcementDto
                {
                    ArmyGuid = 99001UL,
                    TileIndex = 2 * 50 + 20,
                    EmpireIndex = 0,
                    OwnCandidate = true,
                    IsVisibleToViewer = true,
                    CanJoinHere = true,
                    DestinationTileIndex = -1
                });
            }
            view.Military.ActiveBattles.Add(battle);

            string mainPanel = EnginePanelInspector.InspectPanel(view, "military", "battle:45641");
            Assert(mainPanel.Contains("- 6 armies cannot direct-join (`CannotJoinInnerAreaOfBattle`): [5993, 6003, 6013, 6023, 6033, 6043]", StringComparison.Ordinal) &&
                   CountOccurrences(mainPanel, "5993") == 1 &&
                   CountOccurrences(mainPanel, "armyId=99001 DirectJoin=True") == 1,
                $"Default battle:<id> must deduplicate duplicate reinforcement ArmyGuids in both grouped refusals and DirectJoin rows:\n{mainPanel}");

            string rosterPanel = EnginePanelInspector.InspectPanel(view, "military", "battle:45641:roster");
            Assert(rosterPanel.Contains("battleUnitId=7101", StringComparison.Ordinal) &&
                   !rosterPanel.Contains("cannot direct-join", StringComparison.Ordinal) &&
                   !rosterPanel.Contains("DirectJoin", StringComparison.Ordinal) &&
                   !rosterPanel.Contains("armyId=99001", StringComparison.Ordinal) &&
                   !rosterPanel.Contains("Visible reinforcement edges", StringComparison.Ordinal),
                $"battle:<id>:roster must keep own units while omitting reinforcement & cannot direct-join blocks:\n{rosterPanel}");
        });

        runTest("DeepR12D-3: military/patrols displays 9..24 and 25 uncovered territories with zero (+1 more) and caps >=26 at 24 (+N more)", () =>
        {
            EmpireCompleteHumanView BuildPatrolView(int uncoveredCount)
            {
                var view = BuildBaseView(seat: 0, width: 50, height: 40);
                view.Military.OwnSquadrons.Add(new SquadronCompleteState
                {
                    SquadronGuid = 7700UL,
                    OwnerEmpireIndex = 0,
                    Column = 10,
                    Row = 10,
                    OwnAirfieldDistrictGuid = 9901UL,
                    Units = new List<UnitCompleteState>
                    {
                        new() { UnitGuid = 44583UL, DefinitionName = "AirUnit_Era6_JetFighter", LocalizedName = "Jet Fighter" },
                        new() { UnitGuid = 44584UL, DefinitionName = "AirUnit_Era6_JetFighter", LocalizedName = "Jet Fighter" }
                    }
                });
                var patrols = new List<TerritoryAirPatrolDto>();
                for (int t = 1; t <= 6; t++)
                {
                    patrols.Add(new TerritoryAirPatrolDto
                    {
                        TerritoryIndex = t,
                        PatrollingUnitCount = 2,
                        OwnPatrollingUnitGuids = new List<ulong> { 44583UL, 44584UL },
                        ForeignPatrollingUnitCount = 0
                    });
                    view.Map.ExploredTerritories.Add(new TerritoryCompleteState { TerritoryIndex = t, OwnerEmpireIndex = 0, SettlementName = $"Covered{t}" });
                }
                for (int i = 0; i < uncoveredCount; i++)
                {
                    int tid = 30 + i;
                    view.Map.ExploredTerritories.Add(new TerritoryCompleteState { TerritoryIndex = tid, OwnerEmpireIndex = 0, SettlementName = $"City{tid}" });
                }
                // Uncontested foreign & ocean territories must stay excluded.
                view.Map.ExploredTerritories.Add(new TerritoryCompleteState { TerritoryIndex = 90, OwnerEmpireIndex = 2 });
                view.Map.ExploredTerritories.Add(new TerritoryCompleteState { TerritoryIndex = 91, OwnerEmpireIndex = -1, IsOcean = true });

                view.LateWarTelemetry = new LateWarTelemetryDto
                {
                    ViewerEmpireIndex = 0,
                    Turn = 356,
                    SandboxFrame = 4560,
                    OwnAirInfrastructure = new OwnAirInfrastructureDto { AirFieldsInProgressCount = 0 },
                    TerritoryAirPatrols = patrols
                };
                return view;
            }

            // (a) 9 uncovered territories (live T356 bug): all 9 shown, zero (+1 more)!
            var p9 = LiveLateTelemetryPanel.ReadLateTelemetry(BuildPatrolView(9), "military", "patrols", null);
            Assert(p9.Succeeded &&
                   p9.Feedback.Contains("Terr#30 (Own: City30)", StringComparison.Ordinal) &&
                   p9.Feedback.Contains("Terr#38 (Own: City38)", StringComparison.Ordinal) &&
                   !p9.Feedback.Contains("(+1 more)", StringComparison.Ordinal) &&
                   !p9.Feedback.Contains("more)", StringComparison.Ordinal) &&
                   !p9.Feedback.Contains("Terr#90", StringComparison.Ordinal) &&
                   !p9.Feedback.Contains("Terr#91", StringComparison.Ordinal),
                $"9 uncovered territories must all display without (+1 more):\n{p9.Feedback}");

            // (b) 24 uncovered territories: all 24 shown with zero truncation!
            var p24 = LiveLateTelemetryPanel.ReadLateTelemetry(BuildPatrolView(24), "military", "patrols", null);
            Assert(p24.Succeeded &&
                   p24.Feedback.Contains("Terr#30 (Own: City30)", StringComparison.Ordinal) &&
                   p24.Feedback.Contains("Terr#53 (Own: City53)", StringComparison.Ordinal) &&
                   !p24.Feedback.Contains("more)", StringComparison.Ordinal),
                $"24 uncovered territories must all display without truncation:\n{p24.Feedback}");

            // (c) 25 uncovered territories: NEVER truncate a single trailing (+1 more)!
            var p25 = LiveLateTelemetryPanel.ReadLateTelemetry(BuildPatrolView(25), "military", "patrols", null);
            Assert(p25.Succeeded &&
                   p25.Feedback.Contains("Terr#54 (Own: City54)", StringComparison.Ordinal) &&
                   !p25.Feedback.Contains("(+1 more)", StringComparison.Ordinal),
                $"25 uncovered territories must NOT emit a single trailing (+1 more):\n{p25.Feedback}");

            // (d) 26 uncovered territories: caps at 24 + (+2 more)!
            var p26 = LiveLateTelemetryPanel.ReadLateTelemetry(BuildPatrolView(26), "military", "patrols", null);
            Assert(p26.Succeeded &&
                   p26.Feedback.Contains("Terr#53 (Own: City53)", StringComparison.Ordinal) &&
                   !p26.Feedback.Contains("Terr#54", StringComparison.Ordinal) &&
                   p26.Feedback.Contains("(+2 more)", StringComparison.Ordinal),
                $"26 uncovered territories must display 24 plus (+2 more):\n{p26.Feedback}");
        });

        runTest("DeepR12D-4: Mixed stack armyId=33412 with depleted Commando unitId=33432 (0/20, Regen=+4) surfaces in late_war, stealth_intel, late_war:stealth, and late_war:army:33412 with split guidance", () =>
        {
            var view = BuildBaseView(seat: 0, width: 50, height: 40);

            // Live T356 mixed stack: Army.StealthMax = 0.0, 7 non-stealth Riflemen/Tanks + 1 depleted Commando (0/20, Regen=+4).
            var mixedDepleted = new ArmyCompleteState
            {
                ArmyGuid = 33412UL,
                OwnerEmpireIndex = 0,
                Column = 24,
                Row = 14,
                TileIndex = 14 * 50 + 24,
                TerritoryIndex = 7,
                StealthValue = 0f,
                StealthMax = 0f,
                Units = new List<UnitCompleteState>
                {
                    new() { UnitGuid = 33432UL, DefinitionName = "LandUnit_Era6_Common_Commandos", LocalizedName = "Commandos", OwnCondition = new OwnUnitConditionDto { StealthValue = 0f, StealthMax = 20f, StealthRegen = 4f } },
                    new() { UnitGuid = 33433UL, DefinitionName = "LandUnit_Era6_Common_Tank", LocalizedName = "Tank", OwnCondition = new OwnUnitConditionDto { StealthValue = 0f, StealthMax = 0f } },
                    new() { UnitGuid = 33434UL, DefinitionName = "LandUnit_Era6_Common_Riflemen", LocalizedName = "Riflemen", OwnCondition = null }
                }
            };
            // Mixed stack whose Commando is at FULL stealth (20/20) must stay baseline in late_war!
            var mixedFull = new ArmyCompleteState
            {
                ArmyGuid = 33415UL,
                OwnerEmpireIndex = 0,
                Column = 25,
                Row = 14,
                TileIndex = 14 * 50 + 25,
                TerritoryIndex = 7,
                StealthValue = 0f,
                StealthMax = 0f,
                Units = new List<UnitCompleteState>
                {
                    new() { UnitGuid = 33451UL, DefinitionName = "LandUnit_Era6_Common_Commandos", LocalizedName = "Commandos", OwnCondition = new OwnUnitConditionDto { StealthValue = 20f, StealthMax = 20f, StealthRegen = 4f } },
                    new() { UnitGuid = 33452UL, DefinitionName = "LandUnit_Era6_Common_Tank", LocalizedName = "Tank" }
                }
            };
            // Mixed stack absent from OwnArmyStealthDetails with native Regen=0f must still surface via fallback!
            var mixedFallback = new ArmyCompleteState
            {
                ArmyGuid = 33416UL,
                OwnerEmpireIndex = 0,
                Column = 26,
                Row = 14,
                TileIndex = 14 * 50 + 26,
                TerritoryIndex = 7,
                StealthValue = 0f,
                StealthMax = 0f,
                Units = new List<UnitCompleteState>
                {
                    new() { UnitGuid = 33461UL, DefinitionName = "LandUnit_Era6_Common_Commandos", LocalizedName = "Commandos", OwnCondition = new OwnUnitConditionDto { StealthValue = 5f, StealthMax = 20f, StealthRegen = 0f } },
                    new() { UnitGuid = 33462UL, DefinitionName = "LandUnit_Era6_Common_Tank", LocalizedName = "Tank" }
                }
            };
            // Spoofed foreign mixed army must NEVER cross-reference or leak!
            var spoofForeign = new ArmyCompleteState
            {
                ArmyGuid = 99412UL,
                OwnerEmpireIndex = 2,
                Column = 40,
                Row = 20,
                TileIndex = 20 * 50 + 40,
                StealthValue = 0f,
                StealthMax = 0f,
                Units = new List<UnitCompleteState>
                {
                    new() { UnitGuid = 99432UL, DefinitionName = "SecretForeignCommando", LocalizedName = "SecretForeignCommando", OwnCondition = new OwnUnitConditionDto { StealthValue = 0f, StealthMax = 20f, StealthRegen = 4f } }
                }
            };
            view.Military.OwnArmies.AddRange(new[] { mixedDepleted, mixedFull, mixedFallback, spoofForeign });

            var stealthDetails = new List<ArmyStealthDetailDto>
            {
                new() { ArmyGuid = 33412UL, UncoveredCauseFlags = "SomeUnitsCannotBeStealth", IsWatchingCity = false, IsDecoy = false, },
                new() { ArmyGuid = 33415UL, UncoveredCauseFlags = "SomeUnitsCannotBeStealth", IsWatchingCity = false, IsDecoy = false, }
            };
            for (int i = 1; i <= 5; i++)
            {
                stealthDetails.Add(new ArmyStealthDetailDto
                {
                    ArmyGuid = (ulong)(7300 + i),
                    UncoveredCauseFlags = "NoUnitsCanBeStealth",
                    IsWatchingCity = false,
                    IsDecoy = false,

                });
            }
            view.LateWarTelemetry = new LateWarTelemetryDto
            {
                ViewerEmpireIndex = 0,
                Turn = 356,
                SandboxFrame = 4560,
                OwnArmyStealthDetails = stealthDetails
            };

            const string expectedTag = "MixedStackStealthUnits=[unitId=33432 Commandos 0/20 (Regen=+4; split from non-stealth units to stealth)]";
            const string expectedFallbackTag = "MixedStackStealthUnits=[unitId=33461 Commandos 5/20 (Regen=0; split from non-stealth units to stealth)]";

            var lateWar = LiveLateTelemetryPanel.ReadLateTelemetry(view, "military", "late_war", null);
            Assert(lateWar.Succeeded &&
                   lateWar.Feedback.Contains("armyId=33412", StringComparison.Ordinal) &&
                   lateWar.Feedback.Contains(expectedTag, StringComparison.Ordinal) &&
                   lateWar.Feedback.Contains("armyId=33416", StringComparison.Ordinal) &&
                   lateWar.Feedback.Contains(expectedFallbackTag, StringComparison.Ordinal) &&
                   !lateWar.Feedback.Contains("armyId=33415", StringComparison.Ordinal) &&
                   !lateWar.Feedback.Contains("99412", StringComparison.Ordinal) &&
                   !lateWar.Feedback.Contains("SecretForeignCommando", StringComparison.Ordinal),
                $"military/late_war must promote mixed depleted army 33412 & fallback 33416 while keeping full-stealth mixed 33415 folded & isolating foreign 99412:\n{lateWar.Feedback}");

            var stealthIntel = LiveLateTelemetryPanel.ReadLateTelemetry(view, "military", "stealth_intel", null);
            Assert(stealthIntel.Succeeded &&
                   stealthIntel.Feedback.Contains(expectedTag, StringComparison.Ordinal) &&
                   stealthIntel.Feedback.Contains(expectedFallbackTag, StringComparison.Ordinal) &&
                   !stealthIntel.Feedback.Contains("99412", StringComparison.Ordinal),
                $"military/stealth_intel must surface mixed depleted Commando telemetry:\n{stealthIntel.Feedback}");

            var fullStealth = LiveLateTelemetryPanel.ReadLateTelemetry(view, "military", "late_war:stealth", null);
            Assert(fullStealth.Succeeded &&
                   fullStealth.Feedback.Contains(expectedTag, StringComparison.Ordinal) &&
                   fullStealth.Feedback.Contains(expectedFallbackTag, StringComparison.Ordinal) &&
                   !fullStealth.Feedback.Contains("99412", StringComparison.Ordinal),
                $"military/late_war:stealth must surface mixed depleted Commando telemetry:\n{fullStealth.Feedback}");

            var armyDetail = LiveLateTelemetryPanel.ReadLateTelemetry(view, "military", "late_war:army:33412", null);
            Assert(armyDetail.Succeeded &&
                   armyDetail.Feedback.Contains(expectedTag, StringComparison.Ordinal) &&
                   !armyDetail.Feedback.Contains("99412", StringComparison.Ordinal),
                $"military/late_war:army:33412 must surface mixed depleted Commando telemetry:\n{armyDetail.Feedback}");
        });

        runTest("DeepR12D-5: LiveStrikePanel omits 'Reason unknown.' when IsLockedByBattle=true or battle target link is known while keeping 'Reason unknown.' when no local facts exist", () =>
        {
            var view = BuildBaseView(seat: 1, turn: 356, width: 30, height: 20);
            int srcTile = 5 * 30 + 5;
            int dstTile = 5 * 30 + 8;
            view.Map.ExploredHexTiles.AddRange(new[]
            {
                new HexTileCompleteState { TileIndex = srcTile, Column = 5, Row = 5, TerrainType = "Plain", VisibilityState = "LiveVisible" },
                new HexTileCompleteState { TileIndex = dstTile, Column = 8, Row = 5, TerrainType = "Plain", VisibleArmyGuid = 50001UL, VisibilityState = "LiveVisible" }
            });
            var ownArtillery = new ArmyCompleteState
            {
                ArmyGuid = 44010UL,
                OwnerEmpireIndex = 1,
                TileIndex = srcTile,
                Column = 5,
                Row = 5,
                OwnCondition = new OwnArmyConditionDto { IsLockedByBattle = false },
                Units = new List<UnitCompleteState>
                {
                    new()
                    {
                        UnitGuid = 44011UL,
                        DefinitionName = "LandUnit_Era6_Common_SiegeArtillery",
                        OwnAbilityTags = new List<string> { "Artillery" },
                        Operations = new UnitOperationsDto { BombardPerTurn = 1f }
                    }
                }
            };
            view.Military.OwnArmies.Add(ownArtillery);
            var enemy = new ArmyCompleteState
            {
                ArmyGuid = 50001UL,
                OwnerEmpireIndex = 2,
                TileIndex = dstTile,
                Column = 8,
                Row = 5,
                IsInvisible = false
            };
            view.Military.VisibleForeignArmies.Add(enemy);

            Task<StrikeAnswer?> NullInspect(StrikeSelection _, CancellationToken __) => Task.FromResult<StrikeAnswer?>(null);

            // (a) No local facts -> keeps "Reason unknown."
            var noFacts = LiveStrikePanel.ReadAsync(view, 1, 356, "bombard:artillery_strike:44010:44011:8:5", null, NullInspect, CancellationToken.None).GetAwaiter().GetResult();
            Assert(!noFacts.Succeeded &&
                   noFacts.ErrorCode == "PreviewUnavailable" &&
                   noFacts.Feedback.Contains("No verifiable preview returned for this selection. Reason unknown.", StringComparison.Ordinal) &&
                   !noFacts.Feedback.Contains("Exact engine rejection flags were not returned", StringComparison.Ordinal),
                $"Missing preview with no local facts must keep 'Reason unknown.':\n{noFacts.Feedback}");

            // (b) IsLockedByBattle=true -> omits "Reason unknown." and clarifies missing engine rejection flags!
            ownArtillery.OwnCondition!.IsLockedByBattle = true;
            var locked = LiveStrikePanel.ReadAsync(view, 1, 356, "bombard:artillery_strike:44010:44011:8:5", null, NullInspect, CancellationToken.None).GetAwaiter().GetResult();
            Assert(!locked.Succeeded &&
                   locked.ErrorCode == "PreviewUnavailable" &&
                   !locked.Feedback.Contains("Reason unknown.", StringComparison.Ordinal) &&
                   locked.Feedback.Contains("No verifiable preview returned for this selection. Your selected army reports IsLockedByBattle=true. Exact engine rejection flags were not returned on this missing preview.", StringComparison.Ordinal),
                $"Missing preview with IsLockedByBattle=true must omit 'Reason unknown.' and report exact local fact without fabricating engine flags:\n{locked.Feedback}");

            // (c) Target linked to active visible participant battle (even with IsLockedByBattle=false) -> also omits "Reason unknown."!
            ownArtillery.OwnCondition.IsLockedByBattle = false;
            enemy.ViewerBattleSlot = 0;
            view.Military.ActiveBattles.Add(new BattleCompleteState
            {
                BattleGuid = 45641UL,
                ViewerBattleSlot = 0,
                BattleState = "ContenderRound",
                IsFinished = false,
                AttackerEmpireIndex = 1,
                DefenderEmpireIndex = 2,
                ViewerTurn = new BattleViewerTurnDto { EmpireIndex = 1, BattleState = "ContenderRound", OwnContenderVerified = true }
            });
            var targetLocked = LiveStrikePanel.ReadAsync(view, 1, 356, "bombard:artillery_strike:44010:44011:8:5", null, NullInspect, CancellationToken.None).GetAwaiter().GetResult();
            Assert(!targetLocked.Succeeded &&
                   targetLocked.ErrorCode == "PreviewUnavailable" &&
                   !targetLocked.Feedback.Contains("Reason unknown.", StringComparison.Ordinal) &&
                   targetLocked.Feedback.Contains("Your visible target, visible battleId=45641 (participant).", StringComparison.Ordinal) &&
                   targetLocked.Feedback.Contains("Exact engine rejection flags were not returned on this missing preview.", StringComparison.Ordinal),
                $"Missing preview with visible target battle link must omit 'Reason unknown.':\n{targetLocked.Feedback}");
        });

        runTest("DeepR12D-6: Source hygiene and strict line caps across all Round 12D owned files (LateWarTelemetryPanels<=650, all others<=980, zero LocalEmpire)", () =>
        {
            string root = FindRepoRoot();
            var ownedLimits = new (string RelPath, int MaxLines, bool CheckSourceHygiene)[]
            {
                ("src/HumankindArena.CliHost/Panels/LateWarTelemetryPanels.cs", 650, true),
                ("src/HumankindArena.CliHost/Panels/LateWarTelemetryPanels.Compact.cs", 980, true),
                ("src/HumankindArena.CliHost/Panels/BattleTurnPanel.cs", 980, true),
                ("src/HumankindArena.CliHost/Panels/TacticalPanel.cs", 980, true),
                ("src/HumankindArena.Orchestrator/Tools/LiveStrikePanel.cs", 980, true),
                ("src/HumankindArena.Orchestrator/Tests/DeepRound12DRound11ResidualBattlePatrolStealthStrikeTests.cs", 980, false)
            };

            foreach (var (relPath, maxLines, checkHygiene) in ownedLimits)
            {
                string fullPath = Path.Combine(root, relPath.Replace('/', Path.DirectorySeparatorChar));
                Assert(File.Exists(fullPath), $"Round 12D owned file missing: {relPath}");
                string[] lines = File.ReadAllLines(fullPath);
                Assert(lines.Length > 0 && lines.Length <= maxLines,
                    $"Round 12D owned file {relPath} has {lines.Length} lines (strict limit <= {maxLines}).");
                if (checkHygiene)
                {
                    string raw = string.Join("\n", lines);
                    Assert(!raw.Contains("LocalEmpire", StringComparison.OrdinalIgnoreCase),
                        $"Round 12D production file {relPath} must contain zero LocalEmpire references.");
                }
            }
        });
    }
}
