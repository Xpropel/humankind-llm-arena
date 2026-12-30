using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

/// <summary>
/// SR-21 tactical feedback verification suite (distinct from Wave-1 SR21MilTacticalTests):
/// - SR21-MTP-1 (SR20r2-A BF#2): BattleRoster explains prior damage != ongoing visibility;
///   ReinforcementReadout preserves the SR17 retry guard and distinguishes a missing visible
///   edge from a path verdict. PathFailureDetail covers null-status goto_and_join_battle.
/// - SR21-MTP-2 (SR20r2-B BF#1): PlayerPath surfaces own partial MP and omitted
///   acceptHostileAtDestination cursor default on LiveVisible foreign-occupied destination
///   while withholding fogged destinations.
/// - SR21-MTP-3 (SR20r2-C BF#2): ArmyCursorCommands same-tile StealTerritory clarifies
///   cultures / use_affinity / OrderToggleArmyStealTerritoryAction vs distinct cursor tile;
///   NativeCombatPreviewPanels FormatStealTarget explains territory-only eligibility.
/// - SR21-MTP-4: Pure LF, zero BOM, line caps, balanced braces, zero forbidden fallbacks, PY_COUNT == 0.
/// </summary>
public static class SR21MilTacticalPatchTests
{
    public static void Register(Action<string, Action> run)
    {
        run("SR21-MTP-1 (SR20r2-A BF#2): BattleRoster, ReinforcementReadout, and null-status PathFailureDetail clarify visibility and arena blocking", () =>
        {
            var view = new EmpireCompleteHumanView
            {
                Meta = new TurnMetaAndVictoryState
                {
                    EmpireIndex = 0, Turn = 94, SandboxFrame = 400, IsAlive = true,
                    WorldWidth = 30, WorldHeight = 30, GameId = "sr21-g", LoadId = "sr21-l",
                    BridgeVersion = ArenaRelease.Current
                }
            };
            var battle = new BattleCompleteState
            {
                BattleGuid = 5064UL, BattleState = "ContenderRound", CurrentRound = 6,
                AttackerEmpireIndex = 0, DefenderEmpireIndex = 1,
                ViewerTurn = new BattleViewerTurnDto { EmpireIndex = 0, BattleState = "ContenderRound", OwnContenderVerified = true },
                Report = new BattleReportDto { Available = true, SimulationBattleState = "ContenderRound", RoundCount = 6, Units = new List<BattleReportUnitDto>() }
            };
            string contacts = EnginePanelInspector.BattleContacts(view, battle);
            Assert(contacts.Contains("No opposing unit is confirmed visible", StringComparison.Ordinal) &&
                   contacts.Contains("prior damage does not keep", StringComparison.Ordinal) &&
                   contacts.Contains("battle:5064:targets", StringComparison.Ordinal),
                $"BattleContacts must clarify prior damage != current sight:\n{contacts}");

            ArchitectureUnitTests.AssertRangeAdmissionEvidence();

            var joinCmd = new GameActionCommandDto
            {
                ActionId = "join-null-1", ActionType = "goto_and_join_battle",
                Parameters = new Dictionary<string, string> { ["armyGuid"] = "2768", ["maxTurns"] = "3", ["tileIndex"] = "532" }
            };
            var joinRes = new GameActionResultDto
            {
                ActionId = "join-null-1", ActionType = "goto_and_join_battle", Succeeded = false, IsTimeout = false,
                OutcomeKind = OrderOutcomeKind.Failed, OrderResponse = "PlayerPathUnavailable", PathResultStatus = null
            };
            string detail = SimulationOrderToolHandler.PathFailureDetail(joinCmd, joinRes);
            Assert(detail.Contains("range:2768:3", StringComparison.Ordinal) &&
                   detail.Contains("DirectJoin=true", StringComparison.Ordinal) &&
                   detail.Contains("No automatic retry", StringComparison.Ordinal),
                $"PathFailureDetail must handle null-status goto_and_join_battle:\n{detail}");
        });

        run("SR21-MTP-2 (SR20r2-B BF#1): PlayerPath surfaces own partial MP and omitted acceptHostileAtDestination without leaking fog", () =>
        {
            const int me = 2, foe = 1, w = 30, originTile = 14 * w + 25, destTile = 14 * w + 26, fogTile = 14 * w + 27;
            var view = new EmpireCompleteHumanView
            {
                Meta = new TurnMetaAndVictoryState
                {
                    EmpireIndex = me, Turn = 147, SandboxFrame = 100, IsAlive = true,
                    WorldWidth = w, WorldHeight = 30, GameId = "sr21-b", LoadId = "sr21-bl",
                    BridgeVersion = ArenaRelease.Current
                },
                Map = new MapVisionState
                {
                    HexTilesIncluded = true,
                    ExploredHexTiles = new List<HexTileCompleteState>
                    {
                        new HexTileCompleteState { TileIndex = originTile, Column = 25, Row = 14, VisibilityState = "LiveVisible", TerrainType = "TerrainType_Plain" },
                        new HexTileCompleteState { TileIndex = destTile, Column = 26, Row = 14, VisibilityState = "LiveVisible", TerrainType = "TerrainType_Plain", VisibleArmyGuid = 9001UL },
                        new HexTileCompleteState { TileIndex = fogTile, Column = 27, Row = 14, VisibilityState = "ExploredFogged", TerrainType = "TerrainType_Forest" }
                    }
                },
                Military = new MilitaryCompleteState
                {
                    OwnArmies = new List<ArmyCompleteState>
                    {
                        new ArmyCompleteState
                        {
                            ArmyGuid = 2707UL, OwnerEmpireIndex = me, TileIndex = originTile, Column = 25, Row = 14,
                            MovementSpeed = 4f,
                            Units = new List<UnitCompleteState> { new UnitCompleteState { UnitGuid = 10UL, MovementRatio = 0.5f } }
                        }
                    },
                    VisibleForeignArmies = new List<ArmyCompleteState>
                    {
                        new ArmyCompleteState { ArmyGuid = 9001UL, OwnerEmpireIndex = foe, TileIndex = destTile, Column = 26, Row = 14, IsInvisible = false }
                    }
                }
            };
            var format = typeof(LiveMapDatabase).GetMethod("FormatNativePath", BindingFlags.Static | BindingFlags.NonPublic)!;
            var army = view.Military.OwnArmies[0];
            var failAns = new RoutePreviewResponseDto
            {
                ViewerEmpireIndex = me, ArmyGuid = army.ArmyGuid, OriginTileIndex = originTile, TargetTileIndex = destTile,
                LoadId = "sr21-bl", Turn = 147, TerrainOnly = true, Succeeded = false, RequestStatus = "Completed",
                TotalSteps = 0, UnexploredBoundaryTileIndex = -1
            };
            string liveOut = (string)format.Invoke(null, new object[] { view, army, 26, 14, failAns })!;
            Assert(liveOut.Contains("remaining MP=`2.0/4.0` (`50%`)", StringComparison.Ordinal) &&
                   liveOut.Contains("horizon/terrain cost not inferred", StringComparison.Ordinal) &&
                   liveOut.Contains("acceptHostileAtDestination", StringComparison.Ordinal) &&
                   liveOut.Contains("armyId=9001", StringComparison.Ordinal),
                $"Expected own partial MP and hostile-cursor note on LiveVisible fail:\n{liveOut}");

            var fogAns = new RoutePreviewResponseDto
            {
                ViewerEmpireIndex = me, ArmyGuid = army.ArmyGuid, OriginTileIndex = originTile, TargetTileIndex = fogTile,
                LoadId = "sr21-bl", Turn = 147, TerrainOnly = true, Succeeded = false,
                TotalSteps = 0, UnexploredBoundaryTileIndex = -1
            };
            string fogOut = (string)format.Invoke(null, new object[] { view, army, 27, 14, fogAns })!;
            Assert(fogOut.Contains("Route withheld outside live sight", StringComparison.Ordinal) &&
                   !fogOut.Contains("remaining MP=", StringComparison.Ordinal) &&
                   !fogOut.Contains("acceptHostileAtDestination", StringComparison.Ordinal),
                $"Fogged route must stay withheld:\n{fogOut}");
        });

        run("SR21-MTP-3 (SR20r2-C BF#2): StealTerritory same-tile refusal and steal_target preview clarify territory eligibility vs cursor tile", () =>
        {
            const int me = 2, w = 40, tile = 22 * w + 16;
            var view = new EmpireCompleteHumanView
            {
                Meta = new TurnMetaAndVictoryState
                {
                    EmpireIndex = me, Turn = 148, SandboxFrame = 500, IsAlive = true,
                    WorldWidth = w, WorldHeight = 40, GameId = "sr21-c", LoadId = "sr21-cl",
                    BridgeVersion = ArenaRelease.Current
                },
                Map = new MapVisionState
                {
                    HexTilesIncluded = true,
                    ExploredHexTiles = new List<HexTileCompleteState>
                    {
                        new HexTileCompleteState { TileIndex = tile, Column = 16, Row = 22, TerritoryIndex = 36, VisibilityState = "LiveVisible" }
                    }
                },
                Military = new MilitaryCompleteState
                {
                    OwnArmies = new List<ArmyCompleteState>
                    {
                        new ArmyCompleteState
                        {
                            ArmyGuid = 5743UL, OwnerEmpireIndex = me, TileIndex = tile, Column = 16, Row = 22,
                            UnitsTotalCount = 1,
                            Units = new List<UnitCompleteState> { new UnitCompleteState { UnitGuid = 8801UL, MovementRatio = 1f } }
                        }
                    }
                }
            };
            var args = new Dictionary<string, string>
            {
                ["armyId"] = "5743", ["units"] = "8801", ["cursor"] = "StealTerritory", ["x"] = "16", ["y"] = "22"
            };
            string? err = ArmyCursorCommands.Read(args, view, submit: false, out _);
            Assert(err != null &&
                   err.Contains("already occupies (16,22)", StringComparison.Ordinal) &&
                   err.Contains("use_affinity", StringComparison.Ordinal) &&
                   err.Contains("OrderToggleArmyStealTerritoryAction", StringComparison.Ordinal) &&
                   err.Contains("steal_target/actions:army reports territory eligibility only", StringComparison.Ordinal) &&
                   !err.Contains("targetArmyId", StringComparison.Ordinal),
                $"Unexpected StealTerritory same-tile hint:\n{err}");

            var resp = new NativeCombatQueryResponse
            {
                SandboxFrame = 500, Succeeded = true, RequestStatus = "Completed",
                Selection = new NativeCombatQueryRequest { Kind = CombatPreviewChecks.StealTargetKind, ArmyGuid = 5743UL, TerritoryIndex = 36 },
                StealTarget = new StealTargetPreviewDto
                {
                    ArmyGuid = 5743UL, TerritoryIndex = 36, HasStealableTarget = true,
                    StealableTileIndex = tile, Column = 16, Row = 22
                }
            };
            string formatted = NativeCombatPreviewPanels.Format(view, resp);
            Assert(formatted.Contains("HasStealableTarget: `true`", StringComparison.Ordinal) &&
                   formatted.Contains("territory eligibility only", StringComparison.Ordinal) &&
                   formatted.Contains("use_affinity", StringComparison.Ordinal),
                $"FormatStealTarget must clarify territory eligibility vs cursor tile:\n{formatted}");
        });

        run("SR21-MTP-4: SR-21 tactical patch files satisfy pure LF, zero BOM, line caps, zero forbidden patterns, and PY_COUNT == 0", () =>
        {
            string root = FindRepoRoot();
            (string Rel, int Cap)[] files =
            {
                ("src/HumankindArena.CliHost/Panels/BattleRoster.cs", 980),
                ("src/HumankindArena.CliHost/Panels/ReinforcementReadout.cs", 1000),
                ("src/HumankindArena.Orchestrator/Tools/Simulation/PathFailureDetail.cs", 1000),
                ("src/HumankindArena.CliHost/Map/PlayerPath.cs", 980),
                ("src/HumankindArena.Orchestrator/Tools/ArmyCursorCommands.cs", 1000),
                ("src/HumankindArena.CliHost/Panels/NativeCombatPreviewPanels.Extended.cs", 1000),
                ("src/HumankindArena.Orchestrator/Tests/SR21MilTacticalPatchTests.cs", 1000)
            };
            foreach (var (rel, cap) in files)
            {
                string full = Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar));
                byte[] bytes = File.ReadAllBytes(full);
                Assert(!(bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF),
                    $"UTF-8 BOM detected in {rel}");
                string text = System.Text.Encoding.UTF8.GetString(bytes);
                Assert(!text.Contains('\r'), $"CR detected in {rel}");
                int lines = text.Split('\n').Length - (text.EndsWith('\n') ? 1 : 0);
                Assert(lines <= cap, $"{rel} has {lines}L > cap {cap}L");
                string code = Regex.Replace(text, @"//[^\r\n]*|/\*.*?\*/|@""(?:""""|[^""])*""|""(?:\\.|[^""\\])*""", "", RegexOptions.Singleline);
                Assert(!code.Contains("?? 0", StringComparison.Ordinal) &&
                       !code.Contains("catch { }", StringComparison.Ordinal) &&
                       !code.Contains("catch {}", StringComparison.Ordinal),
                    $"Forbidden pattern detected in {rel}");
            }
            int pyCount = Directory.EnumerateFiles(root, "*.py", SearchOption.AllDirectories)
                .Count(p => !p.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase) &&
                            !p.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase));
            Assert(pyCount == 0, $"Expected PY_COUNT == 0, found {pyCount}.");
        });
    }

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "HumankindLLMArena.sln")) &&
                Directory.Exists(Path.Combine(dir.FullName, "docs")))
                return dir.FullName;
            dir = dir.Parent;
        }
        throw new DirectoryNotFoundException("Could not locate repository root.");
    }

    private static void Assert(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException(message);
    }
}
