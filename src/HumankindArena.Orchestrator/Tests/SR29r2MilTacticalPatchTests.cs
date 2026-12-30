using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;

/// <summary>
/// SR-29r2 tactical patch verification suite (G11):
/// - SR29r2-MT-1: TacticalRules.SelectionProblem tags unseen/OutOfSight cells and unconfirmed targets with
///   SeatObsSeq + Frame and forbids automatic target substitution.
/// - SR29r2-MT-2: BattleCommandBatchTracker leaves single battle_command &amp; non-battle tools untouched,
///   halts subsequent same-battle calls after Executed or PendingOrUnverified mutations with explicit
///   Executed / HaltedForRefresh / Rejected breakdown, and does not halt unrelated battles.
/// - SR29r2-MT-3: ActionFailureDiagnostics.FormatBattleTacticalFailureEcho includes SeatObsSeq + Frame.
/// - SR29r2-MT-4: Pure LF, zero BOM, line caps (EmpireTurnToolSession.cs &lt;= 500L), zero secrets, PY=0.
/// </summary>
public static class SR29r2MilTacticalPatchTests
{
    public static void Register(Action<string, Action> run)
    {
        run("SR29r2-MT-1 (G11): SelectionProblem tags OutOfSight and unconfirmed targets with SeatObsSeq and Frame", () =>
        {
            var view = MakeBattleView(seat: 1, turn: 358, frame: 810, obsSeq: 555, seatObsSeq: 42);
            int hiddenTile = 30 * 80 + 25;
            int emptyVisibleTile = 30 * 80 + 22;

            string hiddenMsg = TacticalRules.SelectionProblem(view, 7777UL, 1001UL, hiddenTile, TacticalRules.Attack);
            Assert(hiddenMsg.Contains("OutOfSight", StringComparison.Ordinal) &&
                   hiddenMsg.Contains("never substitute another target automatically", StringComparison.Ordinal) &&
                   hiddenMsg.Contains("[SeatObsSeq=42, Frame=F810]", StringComparison.Ordinal) &&
                   hiddenMsg.Contains("No order sent.", StringComparison.Ordinal),
                $"Unexpected unseen cell message:\n{hiddenMsg}");

            string emptyMsg = TacticalRules.SelectionProblem(view, 7777UL, 1001UL, emptyVisibleTile, TacticalRules.Attack);
            Assert(emptyMsg.Contains("No confirmed visible opposing unit at (22,30)", StringComparison.Ordinal) &&
                   emptyMsg.Contains("never substitute another target automatically", StringComparison.Ordinal) &&
                   emptyMsg.Contains("[SeatObsSeq=42, Frame=F810]", StringComparison.Ordinal),
                $"Unexpected unconfirmed enemy message:\n{emptyMsg}");

            view.Meta.SeatObservationSequence = null;
            string noSeatObsMsg = TacticalRules.SelectionProblem(view, 7777UL, 1001UL, emptyVisibleTile, TacticalRules.Attack);
            Assert(noSeatObsMsg.Contains("[Frame=F810]", StringComparison.Ordinal) &&
                   !noSeatObsMsg.Contains("SeatObsSeq=", StringComparison.Ordinal) &&
                   !noSeatObsMsg.Contains("555", StringComparison.Ordinal),
                $"Must never fall back to global ObservationSequence:\n{noSeatObsMsg}");
        });

        run("SR29r2-MT-2 (G11): BattleCommandBatchTracker halts stale same-battle commands cleanly", () =>
        {
            var view = MakeBattleView(seat: 1, turn: 358, frame: 810, obsSeq: 555, seatObsSeq: 42);
            var singleCall = new LlmToolCall { Id = "c1", Name = "battle_command", ArgumentsJson = "{\"battleId\":\"7777\",\"action\":\"attack\"}" };
            var singleTracker = EmpireTurnToolSession.BattleCommandBatchTracker.Create(new[] { singleCall });
            var okExecuted = new ToolProcessOutcome(true, "Applied",
                new List<(GameActionCommandDto, GameActionResultDto)>
                {
                    (new GameActionCommandDto { ActionType = "battle_tactical" },
                     new GameActionResultDto { Succeeded = true, OutcomeKind = OrderOutcomeKind.Applied, OrderResponse = "Valid", PostOrderResponse = "Valid" })
                }, view, string.Empty, "military");
            Assert(singleTracker.TryHalt(singleCall, view) == null &&
                   singleTracker.RecordOutcome(singleCall, okExecuted, view).Feedback == "Applied",
                "Single battle_command response must stay untouched.");

            var c1 = new LlmToolCall { Id = "c1", Name = "battle_command", ArgumentsJson = "{\"battleId\":\"7777\",\"action\":\"attack\"}" };
            var c2 = new LlmToolCall { Id = "c2", Name = "battle_command", ArgumentsJson = "{\"battleId\":\"7777\",\"action\":\"move\"}" };
            var c3 = new LlmToolCall { Id = "c3", Name = "battle_command", ArgumentsJson = "{\"battleId\":\"7777\",\"action\":\"attack\"}" };
            var cOther = new LlmToolCall { Id = "c4", Name = "battle_command", ArgumentsJson = "{\"battleId\":\"8888\",\"action\":\"attack\"}" };
            var cRead = new LlmToolCall { Id = "c5", Name = "view_panel", ArgumentsJson = "{\"tab\":\"military\"}" };

            var tracker = EmpireTurnToolSession.BattleCommandBatchTracker.Create(new[] { c1, c2, c3, cOther, cRead });
            var rejected = new ToolProcessOutcome(false, "ERROR [BattleSelectionUnavailable]: OutOfSight", new(), view, "BattleSelectionUnavailable", "military");
            var r1 = tracker.RecordOutcome(c1, rejected, view);
            Assert(r1.Feedback.Contains("Rejected (c1, `attack`", StringComparison.Ordinal) &&
                   tracker.TryHalt(c2, view) == null,
                $"Rejected pre-flight item must not halt next battle_command:\n{r1.Feedback}");

            var r2 = tracker.RecordOutcome(c2, okExecuted, view);
            Assert(r2.Feedback.Contains("Executed (c2, `move`)", StringComparison.Ordinal) &&
                   r2.Feedback.Contains("Executed=[c2]", StringComparison.Ordinal) &&
                   r2.Feedback.Contains("Rejected=[c1]", StringComparison.Ordinal),
                $"Executed item must emit batch breakdown:\n{r2.Feedback}");

            var halted = tracker.TryHalt(c3, view);
            Assert(halted != null && !halted.Succeeded && halted.ErrorCode == "HaltedForRefresh" &&
                   halted.AuditedActions.Count == 0 &&
                   halted.Feedback.Contains("[SeatObsSeq=42, Frame=F810]", StringComparison.Ordinal) &&
                   halted.Feedback.Contains("Executed=[c2] | HaltedForRefresh=[c3] | Rejected=[c1]", StringComparison.Ordinal),
                $"Subsequent same-battle command must halt cleanly without sending order:\n{halted?.Feedback}");

            Assert(tracker.TryHalt(cOther, view) == null, "Unrelated battleId=8888 must not be halted.");
            Assert(tracker.TryHalt(cRead, view) == null, "Read-only view_panel must not be halted.");

            var p1 = new LlmToolCall { Id = "p1", Name = "battle_command", ArgumentsJson = "{\"battleId\":\"7777\",\"action\":\"move\"}" };
            var p2 = new LlmToolCall { Id = "p2", Name = "battle_command", ArgumentsJson = "{\"battleId\":\"7777\",\"action\":\"attack\"}" };
            var pendingTracker = EmpireTurnToolSession.BattleCommandBatchTracker.Create(new[] { p1, p2 });
            var pendingOutcome = new ToolProcessOutcome(false, "Pending",
                new List<(GameActionCommandDto, GameActionResultDto)>
                {
                    (new GameActionCommandDto { ActionType = "battle_tactical" },
                     new GameActionResultDto { Succeeded = true, IsTimeout = true, OutcomeKind = OrderOutcomeKind.PendingOrUnverified })
                }, view, "PendingOrUnverified", "military");
            pendingTracker.RecordOutcome(p1, pendingOutcome, view);
            var p2Halted = pendingTracker.TryHalt(p2, view);
            Assert(p2Halted != null && p2Halted.ErrorCode == "HaltedForRefresh",
                "PendingOrUnverified tactical mutation must also halt subsequent same-battle commands.");
        });

        run("SR29r2-MT-3 (G11): FormatBattleTacticalFailureEcho includes Frame and SeatObsSeq", () =>
        {
            var view = MakeBattleView(seat: 1, turn: 358, frame: 810, obsSeq: 555, seatObsSeq: 42);
            var echo = SimulationOrderToolHandler.FormatBattleTacticalFailureEcho(
                new Dictionary<string, string> { ["battleGuid"] = "7777", ["operation"] = "attack" }, view);
            Assert(echo.Contains("Frame=F810", StringComparison.Ordinal) &&
                   echo.Contains("SeatObsSeq=42", StringComparison.Ordinal),
                $"Expected Frame and SeatObsSeq in tactical failure echo:\n{echo}");
        });

        run("SR29r2-MT-4: Patch file hygiene (pure LF, zero BOM, line caps, zero secrets, zero python files)", () =>
        {
            string root = FindRepoRoot();
            foreach (var (rel, cap) in new[]
                     {
                         ("src/PlayerScope/PlayerRules/TacticalRules.cs", 980),
                         ("src/HumankindArena.Orchestrator/Tools/Simulation/Diagnostics/ActionFailureDiagnostics.Extended.cs", 980),
                         ("src/HumankindArena.Orchestrator/EmpireTurnToolSession.Combat.cs", 300),
                         ("src/HumankindArena.Orchestrator/EmpireTurnToolSession.cs", 500),
                         ("src/HumankindArena.Orchestrator/Tests/SR29r2MilTacticalPatchTests.cs", 250)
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

    private static EmpireCompleteHumanView MakeBattleView(int seat, int turn, int frame, long? obsSeq, long? seatObsSeq)
    {
        const int w = 80;
        int selfTile = 30 * w + 20;
        int emptyTile = 30 * w + 22;
        return new EmpireCompleteHumanView
        {
            Meta = new TurnMetaAndVictoryState
            {
                EmpireIndex = seat, Turn = turn, SandboxFrame = frame, IsAlive = true,
                ObservationSequence = obsSeq, SeatObservationSequence = seatObsSeq,
                WorldWidth = w, WorldHeight = 50, GameId = "sr29r2-g", LoadId = "sr29r2-l",
                BridgeVersion = ArenaRelease.Current
            },
            Map = new MapVisionState
            {
                HexTilesIncluded = true,
                ExploredHexTiles = new List<HexTileCompleteState>
                {
                    new HexTileCompleteState { TileIndex = selfTile, Column = 20, Row = 30, VisibilityState = "LiveVisible" },
                    new HexTileCompleteState { TileIndex = emptyTile, Column = 22, Row = 30, VisibilityState = "LiveVisible" }
                }
            },
            Military = new MilitaryCompleteState
            {
                ActiveBattles = new List<BattleCompleteState>
                {
                    new BattleCompleteState
                    {
                        BattleGuid = 7777UL, BattleType = "Normal", BattleState = "ContenderRound",
                        IsFinished = false, AttackerEmpireIndex = seat, DefenderEmpireIndex = 0,
                        EmpirePlayingIndex = seat, CurrentRound = 1,
                        BattleTileIndex = selfTile, BattleColumn = 20, BattleRow = 30,
                        ViewerTurn = new BattleViewerTurnDto
                        {
                            EmpireIndex = seat, BattleState = "ContenderRound", ViewerRole = "Attacker",
                            OwnGroupRole = "Attacker", OwnContenderVerified = true, PlayerControlEnabled = true,
                            ForceAIControl = false, CurrentTurn = 1,
                            VisibleArenaTiles = new List<int> { selfTile, emptyTile }
                        },
                        Report = new BattleReportDto
                        {
                            Available = true, SimulationBattleState = "ContenderRound",
                            Units = new List<BattleReportUnitDto>
                            {
                                new BattleReportUnitDto
                                {
                                    EmpireIndex = seat, BattleUnitGuid = 1001UL, TileIndex = selfTile,
                                    IsVisibleToViewer = true, IsDead = false, CanAttack = true, CanMove = true,
                                    ViewerTurn = new BattleViewerUnitTurnDto { IsTurnFinished = false }
                                }
                            }
                        }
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
