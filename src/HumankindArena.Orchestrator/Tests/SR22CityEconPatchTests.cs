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
/// SR-22 city-econ / Army 19145 non-faking diagnostic polish tests:
/// - SR22-CEP-1: FormatMoveArmyPendingDetail surfaces HasGoToAction, CanFurtherGoToAction, GoToTurn, and State
///   (using unknown/None when unobserved) while staying strictly PendingOrUnverified and preserving SR11-2/SR15-4 pins.
/// - SR22-CEP-2: ShouldContinueMoveArmySettlePoll escalates Valid/Valid OrderGoTo with HasGoToAction=true and
///   unpublished GoToDestinationTileIndex to 5 stable polls without altering legacy, false, or mismatched paths.
/// - SR22-CEP-3: Touched files obey line caps, pure LF, zero BOM, balanced braces, and strict fallback purity.
/// </summary>
public static class SR22CityEconPatchTests
{
    public static void Register(Action<string, Action> run)
    {
        run("SR22-CEP-1: FormatMoveArmyPendingDetail reports OwnCondition GoTo/State diagnostics while staying fail-closed", () =>
        {
            var cmd = new GameActionCommandDto
            {
                ActionId = "sr22-move-19145",
                ActionType = "move_army",
                Parameters = new Dictionary<string, string>
                {
                    ["armyGuid"] = "19145",
                    ["tileIndex"] = "1924"
                }
            };
            var ok = new GameActionResultDto
            {
                ActionId = "sr22-move-19145",
                ActionType = "move_army",
                Succeeded = true,
                OrderType = "OrderGoTo",
                OrderResponse = "Valid",
                PostOrderResponse = "Valid", PostOrderResponseValue = 1
            };

            var bIdle = MakeMoveView(95, 2069, 1f, null, null, null, null, "Idle");
            var aFlagged = MakeMoveView(120, 2069, 1f, null, 2, true, false, "Idle");
            var (oFlagged, mFlagged) = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(2, cmd, ok, bIdle, aFlagged);
            Assert(oFlagged == OrderOutcomeKind.PendingOrUnverified &&
                   mFlagged.Contains("OrderGoTo returned Valid/Valid", StringComparison.Ordinal) &&
                   mFlagged.Contains("ArmyGoToAction", StringComparison.Ordinal) &&
                   mFlagged.Contains("OrderCancelAction", StringComparison.Ordinal) &&
                   mFlagged.Contains("GoTo=None", StringComparison.Ordinal) &&
                   mFlagged.Contains("HasGoToAction=True", StringComparison.Ordinal) &&
                   mFlagged.Contains("CanFurtherGoToAction=False", StringComparison.Ordinal) &&
                   mFlagged.Contains("GoToTurn=2", StringComparison.Ordinal) &&
                   mFlagged.Contains("State=Idle", StringComparison.Ordinal) &&
                   mFlagged.Contains("Inspect the army before retrying.", StringComparison.Ordinal),
                $"Expected fail-closed stationary GoTo diagnostics, got: {oFlagged} | {mFlagged}");

            var aMissing = MakeMoveView(120, 2069, 1f, null, null, null, null, string.Empty);
            aMissing.Military.OwnArmies[0].OwnCondition = null;
            var (oMissing, mMissing) = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(2, cmd, ok, bIdle, aMissing);
            Assert(oMissing == OrderOutcomeKind.PendingOrUnverified &&
                   mMissing.Contains("HasGoToAction=unknown", StringComparison.Ordinal) &&
                   mMissing.Contains("CanFurtherGoToAction=unknown", StringComparison.Ordinal) &&
                   mMissing.Contains("GoToTurn=None", StringComparison.Ordinal) &&
                   mMissing.Contains("State=unknown", StringComparison.Ordinal),
                $"Unobserved condition/state must render unknown/None, got: {oMissing} | {mMissing}");

            var aPartial = MakeMoveView(120, 1921, 1f, null, null, false, null, "Idle");
            var (oPartial, mPartial) = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(2, cmd, ok, bIdle, aPartial);
            Assert(oPartial == OrderOutcomeKind.PendingOrUnverified &&
                   mPartial.Contains("unexplained partial move", StringComparison.Ordinal) &&
                   mPartial.Contains("newBattle=False", StringComparison.Ordinal) &&
                   mPartial.Contains("HasGoToAction=False", StringComparison.Ordinal) &&
                   mPartial.Contains("CanFurtherGoToAction=unknown", StringComparison.Ordinal) &&
                   mPartial.Contains("GoToTurn=None", StringComparison.Ordinal) &&
                   mPartial.Contains("State=Idle", StringComparison.Ordinal),
                $"Expected partial-move GoTo diagnostics, got: {oPartial} | {mPartial}");
        });

        run("SR22-CEP-2: ShouldContinueMoveArmySettlePoll escalates unpublished Valid/Valid OrderGoTo only when HasGoToAction is true", () =>
        {
            const int startTile = 2069;
            const int destTile = 1924;

            var flagged = MakeMoveArmy(startTile, 1f, null, true);
            int stable = 0;
            bool p1 = SimulationOrderToolHandler.ShouldContinueMoveArmySettlePoll(flagged, destTile, 296, startTile, 1f, 1, ref stable, orderGoToValid: true);
            bool p2 = SimulationOrderToolHandler.ShouldContinueMoveArmySettlePoll(flagged, destTile, 296, startTile, 1f, 2, ref stable, orderGoToValid: true);
            bool p3 = SimulationOrderToolHandler.ShouldContinueMoveArmySettlePoll(flagged, destTile, 296, startTile, 1f, 3, ref stable, orderGoToValid: true);
            bool p4 = SimulationOrderToolHandler.ShouldContinueMoveArmySettlePoll(flagged, destTile, 296, startTile, 1f, 4, ref stable, orderGoToValid: true);
            bool p5 = SimulationOrderToolHandler.ShouldContinueMoveArmySettlePoll(flagged, destTile, 296, startTile, 1f, 5, ref stable, orderGoToValid: true);
            Assert(p1 && p2 && p3 && p4 && !p5 && stable == 5,
                $"Expected 5 stable polls for HasGoToAction=true Valid/Valid OrderGoTo, got {p1},{p2},{p3},{p4},{p5} stable={stable}");

            var notFlagged = MakeMoveArmy(startTile, 1f, null, false);
            stable = 0;
            bool q1 = SimulationOrderToolHandler.ShouldContinueMoveArmySettlePoll(notFlagged, destTile, 296, startTile, 1f, 1, ref stable, orderGoToValid: true);
            bool q2 = SimulationOrderToolHandler.ShouldContinueMoveArmySettlePoll(notFlagged, destTile, 296, startTile, 1f, 2, ref stable, orderGoToValid: true);
            Assert(q1 && !q2 && stable == 2,
                $"Expected 2 stable polls for HasGoToAction=false Valid/Valid OrderGoTo, got {q1},{q2} stable={stable}");

            stable = 0;
            bool legacy = SimulationOrderToolHandler.ShouldContinueMoveArmySettlePoll(flagged, destTile, 296, startTile, 1f, 1, ref stable, orderGoToValid: false);
            Assert(!legacy && stable == 1,
                $"Legacy orderGoToValid=false must exit after 1 stable poll, got {legacy} stable={stable}");

            var otherDest = MakeMoveArmy(startTile, 1f, 1999, true);
            stable = 0;
            bool r1 = SimulationOrderToolHandler.ShouldContinueMoveArmySettlePoll(otherDest, destTile, 296, startTile, 1f, 1, ref stable, orderGoToValid: true);
            bool r2 = SimulationOrderToolHandler.ShouldContinueMoveArmySettlePoll(otherDest, destTile, 296, startTile, 1f, 2, ref stable, orderGoToValid: true);
            Assert(r1 && !r2 && stable == 2,
                $"Mismatched published GoTo must stay at 2 stable polls, got {r1},{r2} stable={stable}");
        });

        run("SR22-CEP-3: Touched files obey line caps, pure LF, zero BOM, balanced braces, and strict purity", () =>
        {
            string root = FindRepoRoot();
            var targets = new[]
            {
                ("src/HumankindArena.Orchestrator/Tools/Simulation/StateDiffVerifier.cs", 980),
                ("src/HumankindArena.Orchestrator/Tools/Simulation/SimulationOrderToolHandler.cs", 945),
                ("src/HumankindArena.Orchestrator/Tests/SR22CityEconPatchTests.cs", 250)
            };
            foreach (var (rel, cap) in targets)
            {
                string full = Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar));
                byte[] bytes = File.ReadAllBytes(full);
                Assert(!(bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF),
                    $"{rel} must not contain a UTF-8 BOM.");
                string raw = Encoding.UTF8.GetString(bytes);
                Assert(!raw.Contains('\r'), $"{rel} must remain pure LF.");
                int lines = raw.Split('\n').Length - (raw.EndsWith("\n", StringComparison.Ordinal) ? 1 : 0);
                Assert(lines <= cap, $"{rel} exceeded line cap: {lines}/{cap}.");
                string code = StripCommentsAndStrings(raw);
                Assert(code.Count(c => c == '{') == code.Count(c => c == '}'), $"{rel} has unbalanced braces.");
                Assert(!Regex.IsMatch(code, @"\?\?\s*0(?:\b|m|f|d|L|UL)", RegexOptions.CultureInvariant),
                    $"{rel} contains forbidden null-coalesce zero.");
                Assert(!Regex.IsMatch(code, @"\bcatch\s*(?:\([^)]*\))?\s*\{\s*\}", RegexOptions.CultureInvariant),
                    $"{rel} contains forbidden empty catch.");
            }
        });
    }

    private static EmpireCompleteHumanView MakeMoveView(
        int frame, int tile, float mp, int? goTo, int? goToTurn,
        bool? hasGoTo, bool? canFurther, string state)
    {
        var army = MakeMoveArmy(tile, mp, goTo, hasGoTo);
        army.GoToDestinationTurn = goToTurn;
        army.State = state;
        army.OwnCondition!.CanFurtherGoToAction = canFurther;
        return new EmpireCompleteHumanView
        {
            Meta = new TurnMetaAndVictoryState
            {
                GameId = "sr22-move",
                LoadId = "sr22-move-load",
                EmpireIndex = 2,
                Turn = 296,
                SandboxFrame = frame,
                BridgeVersion = ArenaRelease.Current,
                IsAlive = true,
                WorldWidth = 76,
                WorldHeight = 40,
                NumberOfMajorEmpires = 4
            },
            Map = new MapVisionState { HexTilesIncluded = true, TotalWorldTiles = 3040 },
            Military = new MilitaryCompleteState { OwnArmies = new List<ArmyCompleteState> { army } }
        };
    }

    private static ArmyCompleteState MakeMoveArmy(int tile, float mp, int? goTo, bool? hasGoTo) => new()
    {
        ArmyGuid = 19145UL,
        OwnerEmpireIndex = 2,
        TileIndex = tile,
        Column = tile % 76,
        Row = tile / 76,
        MovementSpeed = 6f,
        GoToDestinationTileIndex = goTo,
        IsLocked = false,
        State = "Idle",
        OwnCondition = new OwnArmyConditionDto
        {
            HasGoToAction = hasGoTo,
            IsLockedByBattle = false
        },
        Units = new List<UnitCompleteState>
        {
            new() { UnitGuid = 18906UL, MovementRatio = mp, MovementRatioExact = (decimal)mp }
        }
    };

    private static string StripCommentsAndStrings(string source) =>
        Regex.Replace(
            source,
            @"(@""(?:""""|[^""])*""|""(?:\\.|[^""\\])*""|'(?:\\.|[^'\\])*')|//[^\r\n]*|/\*[\s\S]*?\*/",
            m => m.Groups[1].Success ? "\"\"" : string.Empty);

    private static string FindRepoRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "HumankindLLMArena.sln")) &&
                Directory.Exists(Path.Combine(dir.FullName, "src")))
                return dir.FullName;
        }
        throw new DirectoryNotFoundException("Could not locate HumankindLLMArena.sln.");
    }

    private static void Assert(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException("SR22CityEconPatchTests assertion failed: " + message);
    }
}
