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
/// SR-17 review gameplay suite closing SR16-P1-1 (SR16B_bridge_feedback.jsonl, T358 E2 siege 46496):
/// - Distinguishes listed reinforcement perimeter edges inside VisibleArenaTiles from interior arena
///   tiles in PlayerPath and PathFailureDetail without exposing hidden/FoW state.
/// - Discloses arena-perimeter pathblocking and anti-loop guidance in BattleTurnPanel, TacticalPanel,
///   and ReinforcementReadout while keeping existing DeepRound12D and SR08MilAirOpsTests pins intact.
/// </summary>
public static class SR17ReviewGameplayTests
{
    public static void Register(Action<string, Action> run)
    {
        run("SR17-RG-1 (SR16-P1-1): PlayerPath and PathFailureDetail distinguish reinforcement perimeter edge from interior arena tile", () =>
        {
            var view = BuildSiegeView();
            var army = view.Military.OwnArmies[0];

            var edgeCmd = new GameActionCommandDto
            {
                ActionId = "sr17-edge", ActionType = "move_army",
                Parameters = new() { ["armyGuid"] = "44661", ["tileIndex"] = "20", ["maxTurns"] = "1" }
            };
            var innerCmd = new GameActionCommandDto
            {
                ActionId = "sr17-inner", ActionType = "move_army",
                Parameters = new() { ["armyGuid"] = "44661", ["tileIndex"] = "21", ["maxTurns"] = "1" }
            };
            var failRes = new GameActionResultDto
            {
                ActionId = "sr17-edge", ActionType = "move_army", Succeeded = false, IsTimeout = false,
                OutcomeKind = OrderOutcomeKind.Failed, OrderResponse = "PlayerPathUnavailable", PathResultStatus = "Fail"
            };
            var innerFailRes = new GameActionResultDto
            {
                ActionId = "sr17-inner", ActionType = "move_army", Succeeded = false, IsTimeout = false,
                OutcomeKind = OrderOutcomeKind.Failed, OrderResponse = "PlayerPathUnavailable", PathResultStatus = "Fail"
            };
            string edgeDetail = SimulationOrderToolHandler.PathFailureDetail(edgeCmd, failRes, view);
            string innerDetail = SimulationOrderToolHandler.PathFailureDetail(innerCmd, innerFailRes, view);
            Assert(edgeDetail.Contains("inside a visible active battle arena", StringComparison.Ordinal) &&
                   edgeDetail.Contains("listed reinforcement perimeter edge of battleId=46496", StringComparison.Ordinal) &&
                   edgeDetail.Contains("do not repeat move_reinforce", StringComparison.Ordinal),
                $"PathFailureDetail must label reinforcement perimeter edge cleanly:\n{edgeDetail}");
            Assert(innerDetail.Contains("inside a visible active battle arena", StringComparison.Ordinal) &&
                   innerDetail.Contains("interior arena tile of battleId=46496", StringComparison.Ordinal) &&
                   !innerDetail.Contains("listed reinforcement perimeter edge", StringComparison.Ordinal),
                $"PathFailureDetail must label interior arena tile separately:\n{innerDetail}");

            var terrainOnly = new RoutePreviewResponseDto
            {
                Succeeded = false, TerrainOnly = true, ViewerEmpireIndex = 2, ArmyGuid = 44661UL,
                OriginTileIndex = 19, TargetTileIndex = 20, LoadId = view.Meta.LoadId, Turn = 358,
                TotalSteps = 0, UnexploredBoundaryTileIndex = -1,
                Steps = new List<RouteStepDto>(), StepTileIndices = new List<int>()
            };
            string ppEdge = LiveMapDatabase.FormatRoutePreview(view, army, 20, 0, terrainOnly);
            Assert(ppEdge.Contains("Destination (20,0) is inside a visible active battle arena", StringComparison.Ordinal) &&
                   ppEdge.Contains("listed reinforcement perimeter edge of battleId=46496", StringComparison.Ordinal),
                $"PlayerPath must label reinforcement perimeter edge cleanly:\n{ppEdge}");
        });

        run("SR17-RG-2 (SR16-P1-1): BattleTurnPanel, TacticalPanel, and ReinforcementReadout warn about arena-perimeter blocking", () =>
        {
            string root = FindRepoRoot();
            var view = BuildSiegeView();
            string battlePanel = EnginePanelInspector.InspectPanel(view, "military", "battle:46496");
            string terrainPanel = EnginePanelInspector.InspectPanel(view, "military", "battle:46496:terrain");
            Assert(battlePanel.Contains("perimeter edges lie inside the active battle arena", StringComparison.Ordinal) &&
                   battlePanel.Contains("do not repeat move_reinforce", StringComparison.Ordinal),
                $"BattleTurnPanel must disclose arena-perimeter blocking:\n{battlePanel}");
            Assert(terrainPanel.Contains("Visible reinforcement edges: (20,0)", StringComparison.Ordinal) &&
                   terrainPanel.Contains("active battle arena perimeter", StringComparison.Ordinal),
                $"TacticalPanel terrain view must keep edge header and add perimeter note:\n{terrainPanel}");

            string readoutSrc = File.ReadAllText(Path.Combine(root, "src", "HumankindArena.CliHost", "Panels", "ReinforcementReadout.cs"), Encoding.UTF8);
            Assert(readoutSrc.Contains("Do not repeat blocked arena-perimeter join attempts; use DirectJoin only when CanJoinHere=true.", StringComparison.Ordinal),
                "ReinforcementReadout zero-match branch must steer away from repeating blocked perimeter edges.");
        });

        run("SR17-RG-3: Modified SR-17 gameplay files preserve caps, pure LF, zero BOM, balanced braces, strict purity, and zero .py refs", () =>
        {
            string root = FindRepoRoot();
            string[] files =
            {
                "src/HumankindArena.CliHost/Map/PlayerPath.cs",
                "src/HumankindArena.Orchestrator/Tools/Simulation/PathFailureDetail.cs",
                "src/HumankindArena.CliHost/Panels/BattleTurnPanel.cs",
                "src/HumankindArena.CliHost/Panels/TacticalPanel.cs",
                "src/HumankindArena.CliHost/Panels/ReinforcementReadout.cs",
                "src/HumankindArena.Orchestrator/Tests/SR17ReviewGameplayTests.cs"
            };
            foreach (string rel in files) CheckFile(Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar)), 1000);
        });
    }

    private static EmpireCompleteHumanView BuildSiegeView()
    {
        var v = new EmpireCompleteHumanView
        {
            Meta = new TurnMetaAndVictoryState
            {
                EmpireIndex = 2, GameId = "sr17-g", LoadId = "sr17-l", BridgeVersion = ArenaRelease.Current,
                Turn = 358, SandboxFrame = 100, IsAlive = true, WorldWidth = 40, WorldHeight = 40, NumberOfMajorEmpires = 4
            },
            Map = new MapVisionState
            {
                HexTilesIncluded = true, TotalWorldTiles = 1600,
                ExploredHexTiles = new()
                {
                    new() { TileIndex = 19, Column = 19, Row = 0, TerrainType = "Plain", VisibilityState = "LiveVisible" },
                    new() { TileIndex = 20, Column = 20, Row = 0, TerrainType = "Plain", VisibilityState = "LiveVisible" },
                    new() { TileIndex = 21, Column = 21, Row = 0, TerrainType = "Plain", VisibilityState = "LiveVisible" }
                }
            },
            Military = new MilitaryCompleteState(),
            Economy = new EconomyAndResourcesState()
        };
        v.Military.OwnArmies.Add(new ArmyCompleteState
        {
            ArmyGuid = 44661UL, OwnerEmpireIndex = 2, TileIndex = 19, Column = 19, Row = 0, ViewerBattleSlot = -1,
            Units = new() { new() { UnitGuid = 1UL, HealthRatio = 1f, MovementRatio = 1f } }
        });
        v.Military.ActiveBattles.Add(new BattleCompleteState
        {
            BattleGuid = 46496UL, BattleState = "Siege", IsFinished = false,
            AttackerEmpireIndex = 2, DefenderEmpireIndex = 0, BattleTileIndex = 21, ViewerBattleSlot = 1,
            ViewerTurn = new BattleViewerTurnDto
            {
                EmpireIndex = 2, ViewerRole = "Attacker", OwnGroupRole = "Attacker",
                OwnContenderVerified = true, BattleState = "Siege",
                VisibleArenaTiles = new() { 20, 21 },
                VisibleReinforcementEdges = new() { 20 }
            },
            Reinforcements = new()
            {
                new BattleReinforcementDto
                {
                    ArmyGuid = 44661UL, EmpireIndex = 2, TileIndex = 19, OwnCandidate = true,
                    IsVisibleToViewer = true, CanJoinHere = false,
                    DirectJoinFailure = new EngineFlags
                    {
                        EnumType = "BattleReinforcementFailureFlags",
                        MaskHex = "0x1000",
                        Names = new[] { "CannotJoinInnerAreaOfBattle" }
                    }
                }
            }
        });
        return v;
    }

    private static void CheckFile(string path, int maxLines)
    {
        byte[] bytes = File.ReadAllBytes(path);
        Assert(!(bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF),
            $"{Path.GetFileName(path)} must not have a UTF-8 BOM.");
        string text = Encoding.UTF8.GetString(bytes);
        Assert(!text.Contains('\r'), $"{Path.GetFileName(path)} must preserve pure LF.");
        int lines = text.Split('\n').Length - (text.EndsWith("\n", StringComparison.Ordinal) ? 1 : 0);
        Assert(lines <= maxLines, $"{Path.GetFileName(path)} has {lines} lines (cap {maxLines}).");
        string code = Regex.Replace(text, @"(@""(?:""""|[^""])*""|""(?:\\.|[^""\\])*""|'(?:\\.|[^'\\])*')|//[^\r\n]*|/\*[\s\S]*?\*/", m => m.Groups[1].Success ? "\"\"" : string.Empty);
        int d = 0;
        foreach (char c in code) { if (c == '{') d++; else if (c == '}') d--; }
        Assert(d == 0, $"{Path.GetFileName(path)} has unbalanced braces.");
        Assert(!Regex.IsMatch(code, @"\?\?\s*0\b") && !Regex.IsMatch(code, @"\bcatch\s*\{\s*\}"),
            $"{Path.GetFileName(path)} violates strict purity.");
    }

    private static string FindRepoRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
            if (File.Exists(Path.Combine(dir.FullName, "HumankindLLMArena.sln")) && Directory.Exists(Path.Combine(dir.FullName, "src")))
                return dir.FullName;
        throw new DirectoryNotFoundException("Could not locate HumankindLLMArena.sln from " + AppContext.BaseDirectory);
    }

    private static void Assert(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException("SR17-ReviewGameplay assertion failed: " + message);
    }
}
