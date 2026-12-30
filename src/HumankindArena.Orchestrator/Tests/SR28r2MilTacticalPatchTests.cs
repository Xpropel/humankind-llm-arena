using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

/// <summary>
/// SR-28r2 tactical patch verification suite:
/// - SR28r2-MT-1 (F07 / E24): OwnReinforcementFacts stops copying PositionJoinFailure onto DirectJoinFailure;
///   BattleTurnPanel drops legacy "DirectJoin is the current position check" alias, keeps OrderCheck vs
///   PositionCheck cleanly separated, and collapses >=5 PositionCheck-only refusals without misattributing
///   them to DirectJoinFailure.
/// - SR28r2-MT-2 (F06 / E16): LiveFormationPanel stamps SeatObservationSequence (SeatObsSeq) and stays
///   byte-identical when global ObservationSequence changes.
/// - SR28r2-MT-3: Pure LF, zero BOM, line caps, zero secrets, and zero python artifacts check.
/// </summary>
public static class SR28r2MilTacticalPatchTests
{
    public static void Register(Action<string, Action> run)
    {
        run("SR28r2-MT-1 (F07 / E24): Decouple DirectJoinFailure from PositionJoinFailure and remove legacy alias", () =>
        {
            string root = FindRepoRoot();
            string reinfSrc = File.ReadAllText(Path.Combine(root, "src", "HumankindLLMBridge", "Extractors", "OwnReinforcementFacts.cs"));
            Assert(reinfSrc.Contains("DirectJoinFailure = null,", StringComparison.Ordinal) &&
                   !reinfSrc.Contains("DirectJoinFailure = direct==false ? posFailure : null", StringComparison.Ordinal),
                "OwnReinforcementFacts must never copy PositionJoinFailure onto DirectJoinFailure.");

            var view = MakeBattleView(seat: 2, turn: 358, frame: 800, obsSeq: 100, seatObsSeq: 7);
            var battle = view.Military.ActiveBattles[0];
            battle.Reinforcements.Add(new BattleReinforcementDto
            {
                ArmyGuid = 45220UL, EmpireIndex = 2, TileIndex = 30 * 80 + 21, DestinationTileIndex = -1, Role = "Attacker",
                OwnCandidate = true, IsVisibleToViewer = true, CanJoin = true, CanJoinHere = true,
                OrderCheckFrame = 800, PositionJoinAllowed = false, PositionJoinCheckFrame = 800,
                PositionJoinFailure = new EngineFlags { EnumType = "BattleReinforcementFailureFlags", MaskHex = "0x2", Names = new[] { "ArmyAlreadyInBattle" } }
            });
            for (int i = 0; i < 5; i++)
            {
                ulong gid = 50000UL + (ulong)i;
                int t = 30 * 80 + 22 + i;
                view.Military.OwnArmies.Add(new ArmyCompleteState
                {
                    ArmyGuid = gid, OwnerEmpireIndex = 2, TileIndex = t, Column = 22 + i, Row = 30,
                    Units = new List<UnitCompleteState> { new UnitCompleteState { UnitGuid = gid + 100UL, MovementRatio = 1f } }
                });
                battle.Reinforcements.Add(new BattleReinforcementDto
                {
                    ArmyGuid = gid, EmpireIndex = 2, TileIndex = t, DestinationTileIndex = -1, Role = "Attacker",
                    OwnCandidate = true, IsVisibleToViewer = true, CanJoin = false, CanJoinHere = false,
                    DirectJoinFailure = null, OrderCheckFrame = 800, PositionJoinAllowed = false, PositionJoinCheckFrame = 800,
                    PositionJoinFailure = new EngineFlags { EnumType = "BattleReinforcementFailureFlags", MaskHex = "0x4", Names = new[] { "CannotJoinInnerAreaOfBattle" } }
                });
            }

            string rendered = EnginePanelInspector.RenderBattleTurnPanelForPolicy(view, "7777", PromptBudgetPolicy.HighCapacity1M70);
            Assert(!rendered.Contains("DirectJoin is the current position check", StringComparison.Ordinal) &&
                   rendered.Contains("OrderCheck(ValidateOrderJoinBattle)", StringComparison.Ordinal) &&
                   rendered.Contains("PositionCheck(RequestJoinBattleAvailability)", StringComparison.Ordinal) &&
                   rendered.Contains("DirectJoin=True", StringComparison.Ordinal) &&
                   rendered.Contains("Blocked:ArmyAlreadyInBattle", StringComparison.Ordinal) &&
                   rendered.Contains("OrderCheck returned True, but PositionCheck blocked", StringComparison.Ordinal) &&
                   rendered.Contains("- 5 armies blocked on PositionCheck (`CannotJoinInnerAreaOfBattle`; OrderCheck=False): [50000, 50001, 50002, 50003, 50004]", StringComparison.Ordinal) &&
                   !rendered.Contains("armies cannot direct-join", StringComparison.Ordinal),
                $"Unexpected BattleTurnPanel F07 readout:\n{rendered}");
        });

        run("SR28r2-MT-2 (F06 / E16): LiveFormationPanel emits SeatObsSeq and is invariant to global ObservationSequence", () =>
        {
            var viewA = MakeBattleView(seat: 2, turn: 358, frame: 800, obsSeq: 100, seatObsSeq: 7);
            var viewB = MakeBattleView(seat: 2, turn: 358, frame: 800, obsSeq: 99999, seatObsSeq: 7);
            string a = ReadFormationMenu(viewA);
            string b = ReadFormationMenu(viewB);
            Assert(a == b &&
                   a.Contains("MenuFrame=F801 | ViewFrame=F800 | SeatObsSeq=7", StringComparison.Ordinal) &&
                   !a.Contains("99999", StringComparison.Ordinal) &&
                   !a.Contains(" | ObsSeq=", StringComparison.Ordinal),
                $"LiveFormationPanel must depend solely on SeatObservationSequence:\nA={a}\nB={b}");

            var viewNoSeatSeq = MakeBattleView(seat: 2, turn: 358, frame: 800, obsSeq: 99999, seatObsSeq: null);
            string c = ReadFormationMenu(viewNoSeatSeq);
            Assert(!c.Contains("SeatObsSeq=", StringComparison.Ordinal) &&
                   !c.Contains("99999", StringComparison.Ordinal),
                $"LiveFormationPanel must never fall back to global ObservationSequence:\n{c}");
        });

        run("SR28r2-MT-3: Patch file hygiene (pure LF, zero BOM, line caps, zero secrets, zero python files)", () =>
        {
            string root = FindRepoRoot();
            foreach (var (rel, cap) in new[]
                     {
                         ("src/HumankindLLMBridge/Extractors/OwnReinforcementFacts.cs", 980),
                         ("src/HumankindArena.CliHost/Panels/BattleTurnPanel.cs", 980),
                         ("src/HumankindArena.CliHost/Panels/ReinforcementReadout.cs", 1000),
                         ("src/HumankindArena.Orchestrator/Tools/LiveFormationPanel.cs", 300),
                         ("src/HumankindArena.Orchestrator/Tests/SR24MilTacticalPatchTests.cs", 250),
                         ("src/HumankindArena.Orchestrator/Tests/SR28r2MilTacticalPatchTests.cs", 250)
                     })
            {
                string full = Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar));
                byte[] bytes = File.ReadAllBytes(full);
                Assert(bytes.Length > 0, $"Empty file: {rel}");
                Assert(!(bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF), $"BOM in {rel}");
                string text = Encoding.UTF8.GetString(bytes);
                Assert(!text.Contains('\r'), $"CR byte in {rel}");
                Assert(!text.Contains("sk-" + "st-", StringComparison.Ordinal), $"Secret prefix in {rel}");
                int lines = File.ReadAllLines(full).Length;
                Assert(lines > 0 && lines <= cap, $"{rel} has {lines}L > cap {cap}L");
            }
            string[] pyHits = Directory.GetFiles(root, "*.*", SearchOption.AllDirectories)
                .Where(p => p.EndsWith(".py", StringComparison.OrdinalIgnoreCase) ||
                            p.EndsWith(".pyc", StringComparison.OrdinalIgnoreCase) ||
                            p.EndsWith(".pyo", StringComparison.OrdinalIgnoreCase))
                .ToArray();
            Assert(pyHits.Length == 0, $"Forbidden Python artifacts present: {string.Join(", ", pyHits.Take(5))}");
        });
    }

    private static string ReadFormationMenu(EmpireCompleteHumanView view)
    {
        var outcome = LiveFormationPanel.ReadAsync(view, 2, 358, "actions:army:45220", null,
            (q, _) => Task.FromResult<FormationMenu?>(new FormationMenu
            {
                Selection = q, Frame = 801, Buttons = new List<FormationButton>()
            }), CancellationToken.None).GetAwaiter().GetResult();
        Assert(outcome.Succeeded, $"LiveFormationPanel failed: {outcome.Feedback}");
        return outcome.Feedback;
    }

    private static EmpireCompleteHumanView MakeBattleView(int seat, int turn, int frame, long? obsSeq, long? seatObsSeq)
    {
        const int w = 80;
        int tile = 30 * w + 20;
        return new EmpireCompleteHumanView
        {
            Meta = new TurnMetaAndVictoryState
            {
                EmpireIndex = seat, Turn = turn, SandboxFrame = frame, IsAlive = true,
                ObservationSequence = obsSeq, SeatObservationSequence = seatObsSeq,
                WorldWidth = w, WorldHeight = 50, GameId = "sr28r2-g", LoadId = "sr28r2-l",
                BridgeVersion = ArenaRelease.Current
            },
            Map = new MapVisionState
            {
                HexTilesIncluded = true,
                ExploredHexTiles = new List<HexTileCompleteState>
                {
                    new HexTileCompleteState { TileIndex = tile, Column = 20, Row = 30, VisibilityState = "LiveVisible" },
                    new HexTileCompleteState { TileIndex = tile + 1, Column = 21, Row = 30, VisibilityState = "LiveVisible" }
                }
            },
            Military = new MilitaryCompleteState
            {
                OwnArmies = new List<ArmyCompleteState>
                {
                    new ArmyCompleteState
                    {
                        ArmyGuid = 45220UL, OwnerEmpireIndex = seat, TileIndex = tile + 1, Column = 21, Row = 30,
                        Units = new List<UnitCompleteState> { new UnitCompleteState { UnitGuid = 1UL, MovementRatio = 1f } }
                    }
                },
                ActiveBattles = new List<BattleCompleteState>
                {
                    new BattleCompleteState
                    {
                        BattleGuid = 7777UL, BattleType = "Normal", BattleState = "ContenderRound",
                        IsFinished = false, AttackerEmpireIndex = seat, DefenderEmpireIndex = 0,
                        BattleTileIndex = tile, BattleColumn = 20, BattleRow = 30,
                        ViewerTurn = new BattleViewerTurnDto
                        {
                            EmpireIndex = seat, BattleState = "ContenderRound", ViewerRole = "Attacker",
                            OwnGroupRole = "Attacker", OwnContenderVerified = true,
                            VisibleArenaTiles = new List<int> { tile },
                            VisibleReinforcementEdges = new List<int> { tile + 1 }
                        },
                        Reinforcements = new List<BattleReinforcementDto>()
                    }
                }
            }
        };
    }

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "HumankindLLMArena.sln")) && Directory.Exists(Path.Combine(dir.FullName, "docs")))
                return dir.FullName;
            dir = dir.Parent;
        }
        throw new DirectoryNotFoundException("Could not locate repository root.");
    }

    private static void Assert(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
