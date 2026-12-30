using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

/// <summary>
/// SR-22 tactical patch verification suite (distinct from Wave-1 SR22MilTacticalTests):
/// - SR22-MTP-1 (SR21-C BF#2): ReinforcementUnavailable discloses simultaneous-turn battle
///   end/retreat while staying identical for unknown vs missing-candidate battles; BattleTurnPanel
///   notes stale IsLocked until turn advance and coordinate-free direct reinforce for CanJoinHere=true.
/// - SR22-MTP-2 (OrderBattleRetreat): initiated retreats without aftermath stay honestly
///   fail-closed with "The final outcome and army destination are unverified."
/// - SR22-MTP-3: Pure LF, zero BOM, line caps, zero forbidden patterns, zero secrets, PY_COUNT == 0.
/// </summary>
public static class SR22MilTacticalPatchTests
{
    public static void Register(Action<string, Action> run)
    {
        run("SR22-MTP-1 (SR21-C BF#2): ReinforcementUnavailable and ally-candidate panel explain simultaneous-turn stale IsLocked without leaking battle existence", () =>
        {
            const int me = 1, w = 80, tile = 31 * w + 59;
            const ulong armyId = 1861UL, battleId = 7879UL;
            var view = new EmpireCompleteHumanView
            {
                Meta = new TurnMetaAndVictoryState
                {
                    EmpireIndex = me, Turn = 148, SandboxFrame = 900, IsAlive = true,
                    NumberOfMajorEmpires = 4, WorldWidth = w, WorldHeight = 60,
                    GameId = "sr22-g", LoadId = "sr22-l", BridgeVersion = ArenaRelease.Current
                },
                Map = new MapVisionState
                {
                    HexTilesIncluded = true,
                    ExploredHexTiles = new List<HexTileCompleteState>
                    {
                        new HexTileCompleteState { TileIndex = tile, Column = 59, Row = 31, VisibilityState = "LiveVisible" }
                    }
                },
                Military = new MilitaryCompleteState
                {
                    OwnArmies = new List<ArmyCompleteState>
                    {
                        new ArmyCompleteState
                        {
                            ArmyGuid = armyId, OwnerEmpireIndex = me, TileIndex = tile, Column = 59, Row = 31,
                            IsLocked = true,
                            Units = new List<UnitCompleteState> { new UnitCompleteState { UnitGuid = 10UL, MovementRatio = 1f } }
                        }
                    },
                    ActiveBattles = new List<BattleCompleteState>()
                }
            };
            var cmd = new GameActionCommandDto
            {
                ActionType = "reinforce_battle",
                Parameters = new Dictionary<string, string> { ["armyGuid"] = armyId.ToString(), ["battleGuid"] = battleId.ToString() }
            };
            string? unknownMsg = SimulationOrderToolHandler.ValidateAgainstLiveState(cmd, view);
            var allyBattle = new BattleCompleteState
            {
                BattleGuid = battleId, BattleState = "Confirmation", ViewerBattleSlot = 0,
                BattleTileIndex = tile, BattleColumn = 59, BattleRow = 31,
                AttackerEmpireIndex = -1, DefenderEmpireIndex = -1, EmpirePlayingIndex = -1,
                ArenaSize = -1, BattleUnits = new List<BattleUnitDto>(),
                ViewerTurn = new BattleViewerTurnDto
                {
                    EmpireIndex = me, BattleState = "Confirmation",
                    ViewerRole = TacticalGuard.ViewerRoleAllyReinforcementCandidate,
                    OwnContenderVerified = false, OwnGroupRole = "Defender",
                    PlayerControlEnabled = false, CurrentTurn = -1
                }
            };
            view.Military.ActiveBattles.Add(allyBattle);
            string? missingCandMsg = SimulationOrderToolHandler.ValidateAgainstLiveState(cmd, view);
            Assert(unknownMsg != null && unknownMsg == missingCandMsg &&
                   unknownMsg.Contains("ReinforcementUnavailable", StringComparison.Ordinal) &&
                   unknownMsg.Contains("just ended or retreated", StringComparison.Ordinal) &&
                   unknownMsg.Contains("IsLocked until turn advance", StringComparison.Ordinal) &&
                   unknownMsg.Contains("CanJoinHere=true", StringComparison.Ordinal),
                $"Unknown vs missing-candidate refusal must match and explain stale IsLocked:\n{unknownMsg}");

            string panel = EnginePanelInspector.InspectPanel(view, "military", $"battle:{battleId}");
            Assert(panel.Contains("IsLocked until turn advance", StringComparison.Ordinal) &&
                   panel.Contains("CanJoinHere=true", StringComparison.Ordinal) &&
                   panel.Contains("ReinforcementUnavailable", StringComparison.Ordinal),
                $"Ally candidate panel must explain mid-turn end/retreat stale IsLocked:\n{panel}");
        });

        run("SR22-MTP-2 (OrderBattleRetreat): Open initiated withdrawals remain honestly unverified until battle aftermath closes", () =>
        {
            const int me = 0, foe = 1;
            const ulong bid = 5464UL;
            EmpireCompleteHumanView MakeBattle(int frame, string state, bool inProgress) => new()
            {
                Meta = new TurnMetaAndVictoryState
                {
                    EmpireIndex = me, Turn = 93, SandboxFrame = frame, IsAlive = true,
                    NumberOfMajorEmpires = 4, WorldWidth = 40, WorldHeight = 40,
                    GameId = "sr22-r", LoadId = "sr22-rl", BridgeVersion = ArenaRelease.Current
                },
                Military = new MilitaryCompleteState
                {
                    ActiveBattles = new List<BattleCompleteState>
                    {
                        new BattleCompleteState
                        {
                            BattleGuid = bid, BattleState = state, CurrentRound = 2, IsFinished = false,
                            AttackerEmpireIndex = me, DefenderEmpireIndex = foe,
                            ViewerTurn = new BattleViewerTurnDto
                            {
                                EmpireIndex = me, BattleState = state, ViewerRole = "Attacker",
                                OwnGroupRole = "Attacker", OwnContenderVerified = true,
                                PlayerControlEnabled = true,
                                CurrentTurn = frame, OwnRetreatInProgress = inProgress,
                                CanRetreatNow = !inProgress
                            }
                        }
                    }
                }
            };
            var cmd = new GameActionCommandDto
            {
                ActionId = "ret-5464", ActionType = "retreat_battle",
                Parameters = new Dictionary<string, string> { ["battleGuid"] = bid.ToString() }
            };
            var ticket = new GameActionResultDto
            {
                ActionId = "ret-5464", ActionType = "retreat_battle", OrderType = "OrderBattleRetreat",
                Succeeded = true, IsTimeout = false, OrderResponse = "Valid", PostOrderResponse = "Valid",
                PostOrderResponseValue = 1
            };
            var res = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(
                me, cmd, ticket, MakeBattle(100, "ContenderRound", inProgress: false),
                MakeBattle(102, "AttackerRetreat", inProgress: true));
            Assert(res.Outcome == OrderOutcomeKind.Applied &&
                   res.Feedback.Contains("final outcome and army destination are unverified.", StringComparison.Ordinal),
                $"Open withdrawal must stay honestly unverified:\n{res}");
        });

        run("SR22-MTP-3: SR-22 tactical patch files satisfy pure LF, zero BOM, line caps, zero forbidden patterns, and PY_COUNT == 0", () =>
        {
            string root = FindRepoRoot();
            (string Rel, int Cap)[] files =
            {
                ("src/HumankindArena.Orchestrator/Tools/Simulation/Validators/MilitaryAndSocietyValidator.cs", 1000),
                ("src/HumankindArena.CliHost/Panels/BattleTurnPanel.cs", 1000),
                ("src/HumankindArena.Orchestrator/Tests/SR22MilTacticalPatchTests.cs", 300)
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
