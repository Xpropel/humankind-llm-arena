using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

/// <summary>
/// SR-11 Military &amp; Tactical Combat tests (SR09-P2-1 / SR13 IL section 3):
/// - Verifies StateDiffVerifier diagnoses every distinct OrderGoTo Valid/Valid -> PendingOrUnverified
///   sub-cause (stale frame, incomplete sections, missing pre/post army, already-queued destination,
///   unexplained partial move, and async ArmyGoToAction not yet published / canceled via OrderCancelAction)
///   while preserving fail-closed semantics (zero fake Applied) and DeepRound04 pins.
/// </summary>
public static class SR11MilTacticalTests
{
    public static void Register(Action<string, Action> run)
    {
        run("SR11-1 (SR09-P2-1): StateDiffVerifier separates stale frame, incomplete sections, and missing before/after army", () =>
        {
            var cmd = MakeMoveCmd(19145UL, 1921);
            var ok = MakeOkMoveTicket();

            var b = MakeMoveView(frame: 700, armyGuid: 19145UL, tile: 1920, col: 0, row: 16, mp: 1f, goTo: null);
            var stale = MakeMoveView(frame: 700, armyGuid: 19145UL, tile: 1920, col: 0, row: 16, mp: 1f, goTo: null);
            var (oStale, mStale) = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(2, cmd, ok, b, stale);
            Assert(oStale == OrderOutcomeKind.PendingOrUnverified &&
                   mStale.Contains("stale SandboxFrame 700 -> 700", StringComparison.Ordinal),
                $"Expected stale SandboxFrame diagnostic, got: {oStale} | {mStale}");

            var incomplete = MakeMoveView(frame: 701, armyGuid: 19145UL, tile: 1920, col: 0, row: 16, mp: 1f, goTo: null);
            incomplete.UnavailableSections.Add("Military");
            var (oInc, mInc) = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(2, cmd, ok, b, incomplete);
            Assert(oInc == OrderOutcomeKind.PendingOrUnverified &&
                   mInc.Contains("UnavailableSections=1", StringComparison.Ordinal),
                $"Expected incomplete sections diagnostic, got: {oInc} | {mInc}");

            var missingAfter = MakeMoveView(frame: 701, armyGuid: 19145UL, tile: 1920, col: 0, row: 16, mp: 1f, goTo: null);
            missingAfter.Military.OwnArmies.Clear();
            var (oMissA, mMissA) = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(2, cmd, ok, b, missingAfter);
            Assert(oMissA == OrderOutcomeKind.PendingOrUnverified &&
                   mMissA.Contains("post-order view", StringComparison.Ordinal),
                $"Expected missing post-order army diagnostic, got: {oMissA} | {mMissA}");

            var missingBefore = MakeMoveView(frame: 700, armyGuid: 19145UL, tile: 1920, col: 0, row: 16, mp: 1f, goTo: null);
            missingBefore.Military.OwnArmies.Clear();
            var afterOk = MakeMoveView(frame: 701, armyGuid: 19145UL, tile: 1921, col: 1, row: 16, mp: 0.5f, goTo: null);
            var (oMissB, mMissB) = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(2, cmd, ok, missingBefore, afterOk);
            Assert(oMissB == OrderOutcomeKind.PendingOrUnverified &&
                   mMissB.Contains("pre-order view", StringComparison.Ordinal),
                $"Expected missing pre-order army diagnostic, got: {oMissB} | {mMissB}");
        });

        run("SR11-2 (SR09-P2-1 / SR13): StateDiffVerifier diagnoses already-queued, unexplained partial move, and async OrderGoTo non-commit", () =>
        {
            var cmd = MakeMoveCmd(19145UL, 1921); // (1,16) on w=120
            var ok = MakeOkMoveTicket();

            // (a) Already queued to destination before order -> stays PendingOrUnverified with explicit reason.
            var bQueued = MakeMoveView(frame: 700, armyGuid: 19145UL, tile: 1920, col: 0, row: 16, mp: 0f, goTo: 1921);
            var aQueued = MakeMoveView(frame: 701, armyGuid: 19145UL, tile: 1920, col: 0, row: 16, mp: 0f, goTo: 1921);
            bQueued.Military.OwnArmies.Single().OwnCondition!.HasGoToAction = true;
            aQueued.Military.OwnArmies.Single().OwnCondition!.HasGoToAction = true;
            var (oAlready, mAlready) = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(2, cmd, ok, bQueued, aQueued);
            Assert(oAlready == OrderOutcomeKind.PendingOrUnverified &&
                   mAlready.Contains("already queued before this order", StringComparison.Ordinal) &&
                   mAlready.Contains("(1,16)", StringComparison.Ordinal),
                $"Expected already-queued diagnostic, got: {oAlready} | {mAlready}");

            // (b) Stationary with GoTo != target -> mentions async ArmyGoToAction / OrderCancelAction + own MP/lock/frame.
            var bIdle = MakeMoveView(frame: 700, armyGuid: 19145UL, tile: 1920, col: 0, row: 16, mp: 0.5f, goTo: null);
            var aIdle = MakeMoveView(frame: 702, armyGuid: 19145UL, tile: 1920, col: 0, row: 16, mp: 0.5f, goTo: null);
            var (oAsync, mAsync) = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(2, cmd, ok, bIdle, aIdle);
            Assert(oAsync == OrderOutcomeKind.PendingOrUnverified &&
                   mAsync.Contains("OrderGoTo returned Valid/Valid", StringComparison.Ordinal) &&
                   mAsync.Contains("ArmyGoToAction", StringComparison.Ordinal) &&
                   mAsync.Contains("OrderCancelAction", StringComparison.Ordinal) &&
                   mAsync.Contains("GoTo=None", StringComparison.Ordinal) &&
                   mAsync.Contains("frame 700 -> 702", StringComparison.Ordinal),
                $"Expected async OrderGoTo diagnostic, got: {oAsync} | {mAsync}");

            // (c) Partial move without MP drop, new battle, or lock -> stays PendingOrUnverified (never fake Applied).
            var bPart = MakeMoveView(frame: 700, armyGuid: 19145UL, tile: 1919, col: 119, row: 15, mp: 1f, goTo: null);
            var aPart = MakeMoveView(frame: 701, armyGuid: 19145UL, tile: 1920, col: 0, row: 16, mp: 1f, goTo: null);
            var (oPart, mPart) = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(2, cmd, ok, bPart, aPart);
            Assert(oPart == OrderOutcomeKind.PendingOrUnverified &&
                   mPart.Contains("unexplained partial move", StringComparison.Ordinal) &&
                   mPart.Contains("newBattle=False", StringComparison.Ordinal),
                $"Expected unexplained partial move diagnostic, got: {oPart} | {mPart}");
        });

        run("R270-ReceiptFlags retained goal and missing or inactive action", () =>
        {
            var cmd = MakeMoveCmd(19145UL, 1921); // (1,16) on w=120
            var ok = MakeOkMoveTicket();
            var bQueued = MakeMoveView(frame: 700, armyGuid: 19145UL, tile: 1920, col: 0, row: 16, mp: 0f, goTo: 1921);
            var aQueued = MakeMoveView(frame: 701, armyGuid: 19145UL, tile: 1920, col: 0, row: 16, mp: 0f, goTo: 1921);
            var unknown = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(2, cmd, ok, bQueued, aQueued);
            Assert(unknown.Outcome == OrderOutcomeKind.PendingOrUnverified &&
                unknown.Feedback.Contains("GoTo before: unknown. Now: unknown.", StringComparison.Ordinal) &&
                !unknown.Feedback.Contains("already queued", StringComparison.Ordinal), "Missing route flag.");
            bQueued.Military.OwnArmies.Single().OwnCondition!.HasGoToAction = false;
            aQueued.Military.OwnArmies.Single().OwnCondition!.HasGoToAction = true;
            var changed = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(2, cmd, ok, bQueued, aQueued);
            Assert(changed.Outcome == OrderOutcomeKind.PendingOrUnverified &&
                changed.Feedback.Contains("GoTo before: off. Now: on.", StringComparison.Ordinal) &&
                !changed.Feedback.Contains("already queued", StringComparison.Ordinal), "Inactive earlier destination.");
            aQueued.Military.OwnArmies.Single().OwnCondition!.HasGoToAction = false;
            var off = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(2, cmd, ok, bQueued, aQueued);
            Assert(off.Outcome == OrderOutcomeKind.PendingOrUnverified &&
                off.Feedback.Contains("GoTo off.", StringComparison.Ordinal) &&
                !off.Feedback.Contains("already queued", StringComparison.Ordinal), "Inactive current destination.");
        });

        run("SR11-3: Valid arrival and newly queued GoTo continue to resolve cleanly as Applied", () =>
        {
            var cmd = MakeMoveCmd(19145UL, 1921);
            var ok = MakeOkMoveTicket();
            var b = MakeMoveView(frame: 700, armyGuid: 19145UL, tile: 1920, col: 0, row: 16, mp: 1f, goTo: null);

            var arrived = MakeMoveView(frame: 701, armyGuid: 19145UL, tile: 1921, col: 1, row: 16, mp: 0.5f, goTo: null);
            Assert(SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(2, cmd, ok, b, arrived).Outcome == OrderOutcomeKind.Applied,
                "Arrived army at target tile must classify as Applied.");

            var queued = MakeMoveView(frame: 701, armyGuid: 19145UL, tile: 1920, col: 0, row: 16, mp: 0f, goTo: 1921);
            Assert(SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(2, cmd, ok, b, queued).Outcome == OrderOutcomeKind.Applied,
                "Newly queued GoTo matching target tile must classify as Applied.");
        });

        run("SR11-4: Modified and created SR-11 files obey line caps, LF EOL, zero BOM, balanced braces, and strict purity", () =>
        {
            string root = FindRepoRoot();
            foreach (var (rel, maxLines) in new[]
            {
                ("src/HumankindArena.Orchestrator/Tools/Simulation/StateDiffVerifier.cs", 980),
                ("src/HumankindArena.Orchestrator/Tests/SR11MilTacticalTests.cs", 1000)
            })
            {
                string full = Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar));
                byte[] bytes = File.ReadAllBytes(full);
                Assert(!(bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF),
                    rel + " must not contain a UTF-8 BOM.");
                Assert(!bytes.Contains((byte)'\r'), rel + " must use pure LF.");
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
    }

    private static GameActionCommandDto MakeMoveCmd(ulong armyGuid, int tileIndex) => new()
    {
        ActionId = "sr11-mv",
        ActionType = "move_army",
        Parameters = new Dictionary<string, string>
        {
            ["armyGuid"] = armyGuid.ToString(),
            ["tileIndex"] = tileIndex.ToString(),
            ["maxTurns"] = "1"
        }
    };

    private static GameActionResultDto MakeOkMoveTicket() => new()
    {
        ActionId = "sr11-mv",
        ActionType = "move_army",
        Succeeded = true,
        OrderType = "OrderGoTo",
        OrderResponse = "Valid",
        PostOrderResponse = "Valid",
        PostOrderResponseValue = 1
    };

    private static EmpireCompleteHumanView MakeMoveView(
        int frame, ulong armyGuid, int tile, int col, int row, float mp, int? goTo)
    {
        var v = new EmpireCompleteHumanView
        {
            Meta = new TurnMetaAndVictoryState
            {
                EmpireIndex = 2, Turn = 297, SandboxFrame = frame,
                GameId = "sr11-g", LoadId = "sr11-l",
                BridgeVersion = ArenaRelease.Current,
                WorldWidth = 120, WorldHeight = 60, NumberOfMajorEmpires = 4, IsAlive = true
            },
            UnavailableSections = new List<string>()
        };
        v.Map.HexTilesIncluded = true;
        v.Military.OwnArmies.Add(new ArmyCompleteState
        {
            ArmyGuid = armyGuid,
            OwnerEmpireIndex = 2,
            TileIndex = tile,
            Column = col,
            Row = row,
            MovementSpeed = 4f,
            GoToDestinationTileIndex = goTo,
            IsLocked = false,
            OwnCondition = new OwnArmyConditionDto { IsLockedByBattle = false },
            Units = new List<UnitCompleteState>
            {
                new() { UnitGuid = 500UL, MovementRatio = mp, MovementRatioExact = (decimal)mp }
            }
        });
        return v;
    }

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
            throw new InvalidOperationException("SR11-MilTactical assertion failed: " + message);
    }
}
