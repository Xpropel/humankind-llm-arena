using System;
using System.Collections.Generic;
using System.IO;
using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator;

public static class DeepRound19ATacticalPanelMinorLabelsTests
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

    private static EmpireCompleteHumanView BuildBaseView(int seat = 0, int width = 40, int height = 20, int majorCount = 4) =>
        new()
        {
            Meta = new TurnMetaAndVictoryState
            {
                BridgeVersion = "0.6.17",
                GameId = "game-r19a",
                LoadId = "load-r19a",
                SandboxFrame = 4900,
                Turn = 42,
                WorldWidth = width,
                WorldHeight = height,
                WorldWrap = true,
                EmpireIndex = seat,
                EmpireName = $"Empire{seat}",
                NumberOfMajorEmpires = majorCount,
                IsAlive = true,
                IsInBattle = true,
                KnownFameStandings = new List<FameStandingDto>
                {
                    new() { EmpireIndex = seat, EmpireName = $"Empire{seat}", IsSelf = true, IsAlive = true, EraIndex = 2, Rank = seat },
                    new() { EmpireIndex = 1, EmpireName = "Empire1", IsSelf = seat == 1, IsAlive = true, EraIndex = 2, Rank = 1 }
                }
            },
            EraAndCulture = new EraAndCultureState
            {
                CurrentEraIndex = 2,
                CurrentEraName = "Classical",
                CurrentFactionName = "Civilization_Era2_Romans",
                CurrentFactionLocalizedName = "Romans"
            },
            Map = new MapVisionState
            {
                HexTilesIncluded = true,
                TotalWorldTiles = width * height
            },
            Diplomacy = new DiplomacyCompleteState
            {
                ExpansionActive = false,
                LiegeEmpireIndex = -1,
                VassalEmpireIndices = new List<int>(),
                KnownMinorFactions = new List<MinorFactionRelationDto>()
            }
        };

    private static int AddHex(
        EmpireCompleteHumanView view,
        int col,
        int row,
        int territoryIndex,
        string visibilityState,
        string terrainType,
        int elevation = 1,
        string? districtName = null)
    {
        int tile = row * view.Meta.WorldWidth + col;
        view.Map.ExploredHexTiles.Add(new HexTileCompleteState
        {
            TileIndex = tile,
            Column = col,
            Row = row,
            TerritoryIndex = territoryIndex,
            VisibilityState = visibilityState,
            TerrainType = terrainType,
            Elevation = elevation,
            DistrictName = districtName
        });
        return tile;
    }

    public static void Run(ref int passed, ref int failed)
    {
        int localPassed = 0;
        int localFailed = 0;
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
        passed += localPassed;
        failed += localFailed;
    }

    public static void Run(Action<string, Action> runTest)
    {
        runTest("DeepR19A-1: TacticalPanel renders Minor#4 visible battle units (live + battlefield-sight-only), fortified districts (walls), and capture points (live + battlefield-sight-only) as Minor#4 / Minor#4(...) and never E4", () =>
        {
            var view = BuildBaseView(seat: 0, width: 40, height: 20, majorCount: 4);
            view.Map.ExploredTerritories.Add(new TerritoryCompleteState { TerritoryIndex = 1, OwnerEmpireIndex = 0 });
            view.Map.ExploredTerritories.Add(new TerritoryCompleteState { TerritoryIndex = 2, OwnerEmpireIndex = 4 });

            int ownTile = AddHex(view, 5, 1, 1, "LiveVisible", "TerrainType_Grassland", elevation: 1);
            int minorLiveUnitTile = AddHex(view, 6, 1, 2, "LiveVisible", "TerrainType_Plain", elevation: 1);
            int minorWallTile = AddHex(view, 7, 1, 2, "LiveVisible", "TerrainType_Grassland", elevation: 2, districtName: "Extension_Base_CityCenter");
            int minorLiveCpTile = AddHex(view, 8, 1, 2, "LiveVisible", "TerrainType_Plain", elevation: 1);
            int unknownCpTile = AddHex(view, 9, 1, 2, "LiveVisible", "TerrainType_Plain", elevation: 1);
            int minorSightOnlyTile = AddHex(view, 10, 1, 2, "ExploredFogged", "TerrainType_Forest", elevation: 2);

            var battle = new BattleCompleteState
            {
                BattleGuid = 91901UL,
                BattleType = "Normal",
                BattleState = "ContenderRound",
                IsFinished = false,
                IsAmbush = false,
                ArenaSize = 10,
                CurrentRound = 1,
                MaximumRoundCount = 6,
                EmpirePlayingIndex = 0,
                AttackerEmpireIndex = 4,
                DefenderEmpireIndex = 0,
                BattleTileIndex = minorWallTile,
                BattleColumn = 7,
                BattleRow = 1,
                BattleUnits = new List<BattleUnitDto>
                {
                    new() { OwnBattleUnitGuid = 9001UL, EmpireIndex = 0, State = "Deployed", TileIndex = ownTile, Column = 5, Row = 1, IsVisibleToViewer = true },
                    new() { EmpireIndex = 4, State = "Deployed", TileIndex = minorLiveUnitTile, Column = 6, Row = 1, IsVisibleToViewer = true },
                    new() { EmpireIndex = 4, State = "Deployed", TileIndex = minorSightOnlyTile, Column = 10, Row = 1, IsVisibleToViewer = true, BattleSightOnly = true }
                },
                ViewerTurn = new BattleViewerTurnDto
                {
                    EmpireIndex = 0,
                    CurrentTurn = 1,
                    BattleState = "ContenderRound",
                    ViewerRole = "Defender",
                    OwnGroupRole = "Defender",
                    OwnContenderVerified = true,
                    PlayerControlEnabled = true,
                    ForceAIControl = false,
                    AutoDeploy = false,
                    VisibleArenaTiles = new List<int> { ownTile, minorLiveUnitTile, minorWallTile, minorLiveCpTile, unknownCpTile },
                    BattleSightOnly = new List<int> { minorSightOnlyTile },
                    VisibleFortifications = new List<VisibleFortification>
                    {
                        new() { TileIndex = minorWallTile, EmpireIndex = 4, HealthRatio = 0.75f, VisibleGroupRole = "Attacker" }
                    },
                    VisibleCapturePoints = new List<BattleCapturePointDto>
                    {
                        new() { TileIndex = minorLiveCpTile, Column = 8, Row = 1, OwnerEmpireIndex = 4, OwnerGroup = "Attacker", IsVisibleToViewer = true },
                        new() { TileIndex = unknownCpTile, Column = 9, Row = 1, OwnerEmpireIndex = -1, OwnerGroup = "Defender", IsVisibleToViewer = true }
                    },
                    BattleSightCapturePoints = new List<BattleCapturePointDto>
                    {
                        new() { TileIndex = minorSightOnlyTile, Column = 10, Row = 1, OwnerEmpireIndex = 4, OwnerGroup = "Attacker", IsVisibleToViewer = true }
                    }
                },
                Report = new BattleReportDto
                {
                    Available = true,
                    SimulationBattleState = "ContenderRound",
                    RoundCount = 1,
                    MaximumRoundPerTurn = 3,
                    AttackerEmpireIndex = 4,
                    DefenderEmpireIndex = 0,
                    Attacker = new BattleReportGroupDto { Role = "Attacker", LeaderEmpireIndex = 4 },
                    Defender = new BattleReportGroupDto { Role = "Defender", LeaderEmpireIndex = 0 },
                    Units = new List<BattleReportUnitDto>
                    {
                        new()
                        {
                            BattleUnitGuid = 9001UL,
                            UnitGuid = 9101UL,
                            EmpireIndex = 0,
                            DefinitionName = "Unit_TestOwnScout",
                            LocalizedName = "Scout",
                            BattleUnitState = "Deployed",
                            TileIndex = ownTile,
                            Column = 5,
                            Row = 1,
                            HealthRatio = 1f,
                            IsVisibleToViewer = true,
                            CanMove = true,
                            CanAttack = true,
                            ViewerTurn = new BattleViewerUnitTurnDto
                            {
                                IsTurnFinished = false,
                                IsDeployedAndIdle = true,
                                MovementRatio = 1f,
                                AttackRange = 1f,
                                VisionRange = 4f
                            }
                        },
                        new()
                        {
                            EmpireIndex = 4,
                            DefinitionName = "Unit_TestMinorWarrior",
                            LocalizedName = "Warrior",
                            BattleUnitState = "Deployed",
                            TileIndex = minorLiveUnitTile,
                            Column = 6,
                            Row = 1,
                            HealthRatio = 1f,
                            CombatStrength = 19f,
                            CombatStrengthExact = 19m,
                            IsVisibleToViewer = true,
                            VisibleGroupRole = "Attacker"
                        },
                        new()
                        {
                            EmpireIndex = 4,
                            DefinitionName = "Unit_TestMinorArcher",
                            LocalizedName = "Archer",
                            BattleUnitState = "Deployed",
                            TileIndex = minorSightOnlyTile,
                            Column = 10,
                            Row = 1,
                            HealthRatio = 0.5f,
                            CombatStrength = 22f,
                            CombatStrengthExact = 22m,
                            IsVisibleToViewer = true,
                            VisibleGroupRole = "Attacker"
                        }
                    }
                }
            };
            view.Military.ActiveBattles.Add(battle);

            string[] selectors = { "battle:91901", "battle:91901:terrain" };

            // (a) Unmet Minor#4 (KnownMinorFactions empty, NumberOfMajorEmpires = 4): visible units (live + sight-only) render Minor#4, never E4.
            foreach (string sel in selectors)
            {
                string rendered = EnginePanelInspector.InspectPanel(view, "military", sel);
                Assert(rendered.Contains("Visible Minor#4 Warrior at (6,1) | Original group=Attacker, current side=Attacker | HP=100% Strength=19", StringComparison.Ordinal) &&
                       rendered.Contains("Visible Minor#4 Archer at (10,1) | Original group=Attacker, current side=Attacker | HP=50% Strength=22", StringComparison.Ordinal) &&
                       rendered.Contains("Capture point (9,1) | Owner group Defender", StringComparison.Ordinal) &&
                       !rendered.Contains("Owner group Defender unknown", StringComparison.Ordinal) &&
                       !rendered.Contains("E4", StringComparison.Ordinal),
                    $"{sel} must render unmet Minor#4 battle units as Minor#4 with zero E4:\n{rendered}");
            }

            // (b) Known unnamed Minor#4: fortified wall, live capture point, battle-sight capture point, and units all render Minor#4 (never E4).
            view.Diplomacy.KnownMinorFactions.Add(new MinorFactionRelationDto
            {
                MinorEmpireIndex = 4,
                Name = string.Empty,
                IsPeaceful = false
            });
            foreach (string sel in selectors)
            {
                string rendered = EnginePanelInspector.InspectPanel(view, "military", sel);
                Assert(rendered.Contains($"Fortified district (7,1) | Minor#4 | fortification {0.75f:P1}. Original group=Attacker, current side=Attacker.", StringComparison.Ordinal) &&
                       rendered.Contains("Capture point (8,1) | Owner group Attacker Minor#4", StringComparison.Ordinal) &&
                       rendered.Contains("Capture point (10,1) | Owner group Attacker Minor#4 | battlefield sight only", StringComparison.Ordinal) &&
                       rendered.Contains("Visible Minor#4 Warrior at (6,1)", StringComparison.Ordinal) &&
                       rendered.Contains("Visible Minor#4 Archer at (10,1)", StringComparison.Ordinal) &&
                       !rendered.Contains("E4", StringComparison.Ordinal),
                    $"{sel} must render Minor#4 wall, capture points, and visible units as Minor#4 with zero E4:\n{rendered}");
            }

            // (c) Known named Minor#4 (single-word & multi-word names): renders Minor#4(Ugarit) / Minor#4("Rebels from the Indians") across all 3 surfaces, never E4.
            var namedCases = new (string RawName, string ExpectedLabel)[]
            {
                ("Ugarit", "Minor#4(Ugarit)"),
                ("Rebels from the Indians", "Minor#4(\"Rebels from the Indians\")")
            };
            foreach (var (rawName, expectedLabel) in namedCases)
            {
                view.Diplomacy.KnownMinorFactions[0].Name = rawName;
                foreach (string sel in selectors)
                {
                    string rendered = EnginePanelInspector.InspectPanel(view, "military", sel);
                    Assert(rendered.Contains($"Fortified district (7,1) | {expectedLabel} | fortification {0.75f:P1}.", StringComparison.Ordinal) &&
                           rendered.Contains($"Capture point (8,1) | Owner group Attacker {expectedLabel}", StringComparison.Ordinal) &&
                           rendered.Contains($"Capture point (10,1) | Owner group Attacker {expectedLabel} | battlefield sight only", StringComparison.Ordinal) &&
                           rendered.Contains($"Visible {expectedLabel} Warrior at (6,1)", StringComparison.Ordinal) &&
                           rendered.Contains($"Visible {expectedLabel} Archer at (10,1)", StringComparison.Ordinal) &&
                           !rendered.Contains("E4", StringComparison.Ordinal),
                        $"{sel} must render named Minor#4 ({rawName}) as {expectedLabel} across walls, capture points, and units with zero E4:\n{rendered}");
                }
            }
        });

        runTest("DeepR19A-2: TacticalPanel preserves E0/E1 labels on major empire units, fortified districts, and capture points (never mislabeling majors as Minor#)", () =>
        {
            var view = BuildBaseView(seat: 0, width: 40, height: 20, majorCount: 4);
            view.Map.ExploredTerritories.Add(new TerritoryCompleteState { TerritoryIndex = 1, OwnerEmpireIndex = 0 });
            view.Map.ExploredTerritories.Add(new TerritoryCompleteState { TerritoryIndex = 2, OwnerEmpireIndex = 1 });

            int ownWallTile = AddHex(view, 5, 1, 1, "LiveVisible", "TerrainType_Grassland", elevation: 2, districtName: "Extension_Base_CityCenter");
            int majorLiveUnitTile = AddHex(view, 6, 1, 2, "LiveVisible", "TerrainType_Plain", elevation: 1);
            int majorWallTile = AddHex(view, 7, 1, 2, "LiveVisible", "TerrainType_Grassland", elevation: 2, districtName: "Extension_Base_Garrison");
            int ownCpTile = AddHex(view, 8, 1, 1, "LiveVisible", "TerrainType_Plain", elevation: 1);
            int majorCpTile = AddHex(view, 9, 1, 2, "LiveVisible", "TerrainType_Plain", elevation: 1);
            int majorSightOnlyTile = AddHex(view, 10, 1, 2, "ExploredFogged", "TerrainType_Forest", elevation: 2);

            var battle = new BattleCompleteState
            {
                BattleGuid = 91902UL,
                BattleType = "Normal",
                BattleState = "ContenderRound",
                IsFinished = false,
                IsAmbush = false,
                ArenaSize = 10,
                CurrentRound = 1,
                MaximumRoundCount = 6,
                EmpirePlayingIndex = 0,
                AttackerEmpireIndex = 1,
                DefenderEmpireIndex = 0,
                BattleTileIndex = majorWallTile,
                BattleColumn = 7,
                BattleRow = 1,
                BattleUnits = new List<BattleUnitDto>
                {
                    new() { OwnBattleUnitGuid = 9201UL, EmpireIndex = 0, State = "Deployed", TileIndex = ownWallTile, Column = 5, Row = 1, IsVisibleToViewer = true },
                    new() { EmpireIndex = 1, State = "Deployed", TileIndex = majorLiveUnitTile, Column = 6, Row = 1, IsVisibleToViewer = true },
                    new() { EmpireIndex = 1, State = "Deployed", TileIndex = majorSightOnlyTile, Column = 10, Row = 1, IsVisibleToViewer = true, BattleSightOnly = true }
                },
                ViewerTurn = new BattleViewerTurnDto
                {
                    EmpireIndex = 0,
                    CurrentTurn = 1,
                    BattleState = "ContenderRound",
                    ViewerRole = "Defender",
                    OwnGroupRole = "Defender",
                    OwnContenderVerified = true,
                    PlayerControlEnabled = true,
                    ForceAIControl = false,
                    AutoDeploy = false,
                    VisibleArenaTiles = new List<int> { ownWallTile, majorLiveUnitTile, majorWallTile, ownCpTile, majorCpTile },
                    BattleSightOnly = new List<int> { majorSightOnlyTile },
                    VisibleFortifications = new List<VisibleFortification>
                    {
                        new() { TileIndex = ownWallTile, EmpireIndex = 0, HealthRatio = 0.9f, VisibleGroupRole = "Defender" },
                        new() { TileIndex = majorWallTile, EmpireIndex = 1, HealthRatio = 0.6f, VisibleGroupRole = "Attacker" }
                    },
                    VisibleCapturePoints = new List<BattleCapturePointDto>
                    {
                        new() { TileIndex = ownCpTile, Column = 8, Row = 1, OwnerEmpireIndex = 0, OwnerGroup = "Defender", IsVisibleToViewer = true },
                        new() { TileIndex = majorCpTile, Column = 9, Row = 1, OwnerEmpireIndex = 1, OwnerGroup = "Attacker", IsVisibleToViewer = true }
                    },
                    BattleSightCapturePoints = new List<BattleCapturePointDto>
                    {
                        new() { TileIndex = majorSightOnlyTile, Column = 10, Row = 1, OwnerEmpireIndex = 1, OwnerGroup = "Attacker", IsVisibleToViewer = true }
                    }
                },
                Report = new BattleReportDto
                {
                    Available = true,
                    SimulationBattleState = "ContenderRound",
                    RoundCount = 1,
                    MaximumRoundPerTurn = 3,
                    AttackerEmpireIndex = 1,
                    DefenderEmpireIndex = 0,
                    Attacker = new BattleReportGroupDto { Role = "Attacker", LeaderEmpireIndex = 1 },
                    Defender = new BattleReportGroupDto { Role = "Defender", LeaderEmpireIndex = 0 },
                    Units = new List<BattleReportUnitDto>
                    {
                        new()
                        {
                            BattleUnitGuid = 9201UL,
                            UnitGuid = 9301UL,
                            EmpireIndex = 0,
                            DefinitionName = "Unit_TestOwnDefender",
                            LocalizedName = "Spearman",
                            BattleUnitState = "Deployed",
                            TileIndex = ownWallTile,
                            Column = 5,
                            Row = 1,
                            HealthRatio = 1f,
                            IsVisibleToViewer = true,
                            CanMove = true,
                            CanAttack = true,
                            ViewerTurn = new BattleViewerUnitTurnDto
                            {
                                IsTurnFinished = false,
                                IsDeployedAndIdle = true,
                                MovementRatio = 1f,
                                AttackRange = 1f,
                                VisionRange = 4f
                            }
                        },
                        new()
                        {
                            EmpireIndex = 1,
                            DefinitionName = "Unit_TestMajorInfantry",
                            LocalizedName = "Infantry",
                            BattleUnitState = "Deployed",
                            TileIndex = majorLiveUnitTile,
                            Column = 6,
                            Row = 1,
                            HealthRatio = 1f,
                            CombatStrength = 35f,
                            CombatStrengthExact = 35m,
                            IsVisibleToViewer = true,
                            VisibleGroupRole = "Attacker"
                        },
                        new()
                        {
                            EmpireIndex = 1,
                            DefinitionName = "Unit_TestMajorCavalry",
                            LocalizedName = "Cavalry",
                            BattleUnitState = "Deployed",
                            TileIndex = majorSightOnlyTile,
                            Column = 10,
                            Row = 1,
                            HealthRatio = 0.8f,
                            CombatStrength = 38f,
                            CombatStrengthExact = 38m,
                            IsVisibleToViewer = true,
                            VisibleGroupRole = "Attacker"
                        }
                    }
                }
            };
            view.Military.ActiveBattles.Add(battle);

            foreach (string sel in new[] { "battle:91902", "battle:91902:terrain" })
            {
                string rendered = EnginePanelInspector.InspectPanel(view, "military", sel);
                Assert(rendered.Contains("Current leaders: attacking E1, defending E0.", StringComparison.Ordinal) &&
                       rendered.Contains($"Fortified district (5,1) | E0 | fortification {0.9f:P1}. Original group=Defender, current side=Defender. Own district.", StringComparison.Ordinal) &&
                       rendered.Contains($"Fortified district (7,1) | E1 | fortification {0.6f:P1}. Original group=Attacker, current side=Attacker.", StringComparison.Ordinal) &&
                       rendered.Contains("Capture point (8,1) | Owner group Defender E0", StringComparison.Ordinal) &&
                       rendered.Contains("Capture point (9,1) | Owner group Attacker E1", StringComparison.Ordinal) &&
                       rendered.Contains("Capture point (10,1) | Owner group Attacker E1 | battlefield sight only", StringComparison.Ordinal) &&
                       rendered.Contains("Visible E1 Infantry at (6,1) | Original group=Attacker, current side=Attacker | HP=100% Strength=35", StringComparison.Ordinal) &&
                       rendered.Contains("Visible E1 Cavalry at (10,1) | Original group=Attacker, current side=Attacker | HP=80% Strength=38", StringComparison.Ordinal) &&
                       !rendered.Contains("Minor#0", StringComparison.Ordinal) &&
                       !rendered.Contains("Minor#1", StringComparison.Ordinal),
                    $"{sel} must keep major empire labels as E0/E1 across walls, capture points, and visible units:\n{rendered}");
            }
        });

        runTest("DeepR19A-3: Strict line caps (<= 980), zero LocalEmpire/EffectMapper, and zero hardcoded E{...} owner labels in TacticalPanel.cs", () =>
        {
            string root = FindRepoRoot();
            var owned = new (string RelPath, int MaxLines, bool CheckHygiene)[]
            {
                ("src/HumankindArena.CliHost/Panels/TacticalPanel.cs", 980, true),
                ("src/HumankindArena.Orchestrator/Tests/DeepRound19ATacticalPanelMinorLabelsTests.cs", 980, false)
            };

            foreach (var (relPath, maxLines, checkHygiene) in owned)
            {
                string fullPath = Path.Combine(root, relPath.Replace('/', Path.DirectorySeparatorChar));
                Assert(File.Exists(fullPath), $"Missing Round 19A owned file: {relPath}");
                string[] lines = File.ReadAllLines(fullPath);
                Assert(lines.Length > 0 && lines.Length <= maxLines,
                    $"Round 19A owned file {relPath} has {lines.Length} lines (strict limit <= {maxLines}).");
                if (checkHygiene)
                {
                    string raw = string.Join("\n", lines);
                    Assert(!raw.Contains("LocalEmpire", StringComparison.OrdinalIgnoreCase) &&
                           !raw.Contains("EffectMapper", StringComparison.OrdinalIgnoreCase),
                        $"Production file {relPath} must contain zero LocalEmpire or EffectMapper references.");
                }
            }

            string tacticalSrc = File.ReadAllText(Path.Combine(root, "src", "HumankindArena.CliHost", "Panels", "TacticalPanel.cs"));
            Assert(tacticalSrc.Contains("V065FollowupRenderFacts.FormatBattleReportActorLabel(view, wall.EmpireIndex)", StringComparison.Ordinal) &&
                   tacticalSrc.Contains("V065FollowupRenderFacts.FormatBattleReportActorLabel(view, p.OwnerEmpireIndex)", StringComparison.Ordinal) &&
                   tacticalSrc.Contains("V065FollowupRenderFacts.FormatBattleReportActorLabel(view, u.EmpireIndex)", StringComparison.Ordinal) &&
                   !tacticalSrc.Contains("| E{wall.EmpireIndex}", StringComparison.Ordinal) &&
                   !tacticalSrc.Contains(" E{p.OwnerEmpireIndex}", StringComparison.Ordinal) &&
                   !tacticalSrc.Contains("Visible E{u.EmpireIndex}", StringComparison.Ordinal),
                "TacticalPanel.cs must format walls, capture points, and visible battle units via V065FollowupRenderFacts.FormatBattleReportActorLabel (zero hardcoded E{...} owner labels).");
        });
    }
}
