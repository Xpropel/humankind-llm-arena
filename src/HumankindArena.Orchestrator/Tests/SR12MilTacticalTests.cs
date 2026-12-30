using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

/// <summary>
/// SR-12 Military &amp; Tactical Combat tests:
/// - Verifies ShouldContinueMoveArmySettlePoll waits for 2 stable post-order frame polls on
///   Valid/Valid OrderGoTo when GoToDestinationTileIndex has not yet published asynchronously
///   (including 0.0 MP and frame-skip resilience), while preserving legacy 7-arg behavior,
///   immediate exit on arrival/lock/null, and dynamic escalation when GoTo publishes mid-poll.
/// - Verifies tactical tool definitions have no unnarrowed static engine action enums and
///   confirms SimulationOrderToolHandler.cs line cap (&lt;= 945), EOL, BOM, braces, and purity.
/// </summary>
public static class SR12MilTacticalTests
{
    public static void Register(Action<string, Action> run)
    {
        run("SR12-1: Valid/Valid OrderGoTo without published GoTo waits 2 stable post-order polls (pos MP, 0 MP, frame-skip) and exits on arrival/lock/null", () =>
        {
            const int startTile = 1920;
            const int destTile = 1921;

            var posMp = MakeArmy(startTile, mpRatio: 0.5f, goTo: null);
            int stable = 0;
            Assert(SimulationOrderToolHandler.ShouldContinueMoveArmySettlePoll(posMp, destTile, 50, startTile, 0.5f, 0, ref stable, orderGoToValid: true) && stable == 0,
                "posMP attempt 0 must wait for post-order frame 1.");
            Assert(SimulationOrderToolHandler.ShouldContinueMoveArmySettlePoll(posMp, destTile, 50, startTile, 0.5f, 1, ref stable, orderGoToValid: true) && stable == 1,
                "posMP attempt 1 unchanged must wait for post-order frame 2.");
            Assert(!SimulationOrderToolHandler.ShouldContinueMoveArmySettlePoll(posMp, destTile, 50, startTile, 0.5f, 2, ref stable, orderGoToValid: true) && stable == 2,
                "posMP attempt 2 unchanged must exit cleanly after 2 stable polls.");

            var zeroMp = MakeArmy(startTile, mpRatio: 0f, goTo: null);
            stable = 0;
            Assert(SimulationOrderToolHandler.ShouldContinueMoveArmySettlePoll(zeroMp, destTile, 50, startTile, 0f, 0, ref stable, orderGoToValid: true) && stable == 0,
                "0MP Valid/Valid OrderGoTo attempt 0 must wait for post-order frame 1.");
            Assert(SimulationOrderToolHandler.ShouldContinueMoveArmySettlePoll(zeroMp, destTile, 50, startTile, 0f, 1, ref stable, orderGoToValid: true) && stable == 1,
                "0MP Valid/Valid OrderGoTo attempt 1 unchanged must wait for post-order frame 2.");
            Assert(!SimulationOrderToolHandler.ShouldContinueMoveArmySettlePoll(zeroMp, destTile, 50, startTile, 0f, 2, ref stable, orderGoToValid: true) && stable == 2,
                "0MP Valid/Valid OrderGoTo attempt 2 unchanged must exit cleanly after 2 stable polls.");

            // Outer-loop SandboxFrame skips may advance settleAttempt before the first new frame arrives.
            var negGoTo = MakeArmy(startTile, mpRatio: 0f, goTo: -1);
            stable = 0;
            Assert(SimulationOrderToolHandler.ShouldContinueMoveArmySettlePoll(negGoTo, destTile, 50, startTile, 0f, 3, ref stable, orderGoToValid: true) && stable == 1,
                "Skipped settleAttempt with consecutiveUnchanged=0 must still wait for a 2nd stable post-order frame.");
            Assert(!SimulationOrderToolHandler.ShouldContinueMoveArmySettlePoll(negGoTo, destTile, 50, startTile, 0f, 4, ref stable, orderGoToValid: true) && stable == 2,
                "Second unchanged frame after skip must exit cleanly.");

            stable = 0;
            Assert(!SimulationOrderToolHandler.ShouldContinueMoveArmySettlePoll(null, destTile, 50, startTile, 0.5f, 0, ref stable, orderGoToValid: true),
                "Null army must exit immediately even with orderGoToValid.");
            var arrived = MakeArmy(destTile, mpRatio: 0.5f, goTo: null);
            Assert(!SimulationOrderToolHandler.ShouldContinueMoveArmySettlePoll(arrived, destTile, 50, startTile, 0.5f, 0, ref stable, orderGoToValid: true),
                "Arrived army must exit immediately even with orderGoToValid.");
            var locked = MakeArmy(startTile, mpRatio: 0.5f, goTo: null, isLocked: true);
            Assert(!SimulationOrderToolHandler.ShouldContinueMoveArmySettlePoll(locked, destTile, 50, startTile, 0.5f, 0, ref stable, orderGoToValid: true),
                "Locked army must exit immediately even with orderGoToValid.");
        });

        run("SR12-2: Legacy 7-arg behavior preserved and mid-poll GoTo publication transitions cleanly", () =>
        {
            const int startTile = 1920;
            const int destTile = 1921;

            var noGoToPos = MakeArmy(startTile, mpRatio: 0.5f, goTo: null);
            int stable = 0;
            Assert(!SimulationOrderToolHandler.ShouldContinueMoveArmySettlePoll(noGoToPos, destTile, 50, startTile, 0.5f, 1, ref stable) && stable == 1,
                "Legacy 7-arg stationary army with no GoTo must exit after 1 stable poll.");

            var noGoToZero = MakeArmy(startTile, mpRatio: 0f, goTo: null);
            stable = 0;
            Assert(!SimulationOrderToolHandler.ShouldContinueMoveArmySettlePoll(noGoToZero, destTile, 50, startTile, 0f, 0, ref stable),
                "Legacy 7-arg exhausted-MP army with no GoTo must exit immediately.");

            var inFlight = MakeArmy(startTile, mpRatio: 0.5f, goTo: destTile);
            stable = 0;
            bool p1 = SimulationOrderToolHandler.ShouldContinueMoveArmySettlePoll(inFlight, destTile, 50, startTile, 0.5f, 1, ref stable);
            bool p2 = SimulationOrderToolHandler.ShouldContinueMoveArmySettlePoll(inFlight, destTile, 50, startTile, 0.5f, 2, ref stable);
            bool p3 = SimulationOrderToolHandler.ShouldContinueMoveArmySettlePoll(inFlight, destTile, 50, startTile, 0.5f, 3, ref stable);
            bool p4 = SimulationOrderToolHandler.ShouldContinueMoveArmySettlePoll(inFlight, destTile, 50, startTile, 0.5f, 4, ref stable);
            bool p5 = SimulationOrderToolHandler.ShouldContinueMoveArmySettlePoll(inFlight, destTile, 50, startTile, 0.5f, 5, ref stable);
            Assert(p1 && p2 && p3 && p4 && !p5 && stable == 5,
                $"Legacy 7-arg same-turn in-flight GoTo must poll 5 stable frames (got {p1},{p2},{p3},{p4},{p5}, stable={stable}).");

            // Mid-poll async publication with positive MP escalates seamlessly to 5 stable polls.
            stable = 0;
            bool q1 = SimulationOrderToolHandler.ShouldContinueMoveArmySettlePoll(inFlight, destTile, 50, startTile, 0.5f, 1, ref stable, orderGoToValid: true);
            bool q2 = SimulationOrderToolHandler.ShouldContinueMoveArmySettlePoll(inFlight, destTile, 50, startTile, 0.5f, 2, ref stable, orderGoToValid: true);
            bool q3 = SimulationOrderToolHandler.ShouldContinueMoveArmySettlePoll(inFlight, destTile, 50, startTile, 0.5f, 3, ref stable, orderGoToValid: true);
            bool q4 = SimulationOrderToolHandler.ShouldContinueMoveArmySettlePoll(inFlight, destTile, 50, startTile, 0.5f, 4, ref stable, orderGoToValid: true);
            bool q5 = SimulationOrderToolHandler.ShouldContinueMoveArmySettlePoll(inFlight, destTile, 50, startTile, 0.5f, 5, ref stable, orderGoToValid: true);
            Assert(q1 && q2 && q3 && q4 && !q5 && stable == 5,
                $"Published GoTo with orderGoToValid must wait 5 stable frames (got {q1},{q2},{q3},{q4},{q5}, stable={stable}).");

            // Mid-poll async publication with 0.0 MP exits immediately since no further move can run this turn.
            var publishedZero = MakeArmy(startTile, mpRatio: 0f, goTo: destTile);
            stable = 0;
            Assert(!SimulationOrderToolHandler.ShouldContinueMoveArmySettlePoll(publishedZero, destTile, 50, startTile, 0f, 1, ref stable, orderGoToValid: true),
                "Published GoTo on exhausted-MP army must stop polling immediately.");
        });

        run("SR12-3: Tactical call-site passes Valid/Valid OrderGoTo and MilitaryAndCombatToolDefs has no unnarrowed static engine action enums", () =>
        {
            string root = FindRepoRoot();
            string handler = File.ReadAllText(Path.Combine(root, "src", "HumankindArena.Orchestrator", "Tools", "Simulation", "SimulationOrderToolHandler.cs"), Encoding.UTF8);
            Assert(handler.Contains("bool orderGoToValid = false)", StringComparison.Ordinal) &&
                   handler.Contains("primaryRes.OrderType, \"OrderGoTo\"", StringComparison.Ordinal) &&
                   handler.Contains("primaryRes.OrderResponse, \"Valid\"", StringComparison.Ordinal) &&
                   handler.Contains("primaryRes.PostOrderResponse, \"Valid\"", StringComparison.Ordinal) &&
                   handler.Contains("hasActiveGoTo || orderGoToValid ? 2 : 1", StringComparison.Ordinal) &&
                   handler.Contains("!(orderGoToValid && !hasActiveGoTo && consecutiveUnchanged < 2)", StringComparison.Ordinal),
                "SimulationOrderToolHandler.cs must wire orderGoToValid end-to-end.");

            string toolDefs = File.ReadAllText(Path.Combine(root, "src", "HumankindArena.Orchestrator", "Tools", "Catalog", "MilitaryAndCombatToolDefs.cs"), Encoding.UTF8);
            foreach (string openField in new[] { "[\"cursor\"]=Prop(\"string\"", "[\"op\"] = Prop(\"string\"", "[\"awakeState\"] = Prop(\"string\"" })
            {
                Assert(toolDefs.Contains(openField, StringComparison.Ordinal),
                    $"MilitaryAndCombatToolDefs.cs must keep open string schema for {openField}.");
            }
            Assert(toolDefs.Contains("[\"action\"] = PropEnum(\"string\", \"Listed phase action.\", DynamicActionSchemaPersonalizer.CanonicalBattleActions)", StringComparison.Ordinal) &&
                   toolDefs.Contains("[\"action\"] = PropEnum(\"string\", \"Role action.\", DynamicActionSchemaPersonalizer.CanonicalSiegeActions)", StringComparison.Ordinal) &&
                   !toolDefs.Contains("[\"op\"] = PropEnum(\"string\", \"Army op", StringComparison.Ordinal) &&
                   !toolDefs.Contains("[\"op\"] = PropEnum(\"string\", \"Air op", StringComparison.Ordinal) &&
                   !toolDefs.Contains("[\"op\"] = PropEnum(\"string\", \"Agent op", StringComparison.Ordinal),
                "MilitaryAndCombatToolDefs.cs must not introduce static engine action enums on army_upkeep/air_command/agent_action.");
        });

        run("SR12-4: Touched files obey line caps, exact EOL, zero BOM, balanced braces, and strict purity", () =>
        {
            string root = FindRepoRoot();
            CheckFile(Path.Combine(root, "src", "HumankindArena.Orchestrator", "Tools", "Simulation", "SimulationOrderToolHandler.cs"), 945, expectCrlf: false);
            CheckFile(Path.Combine(root, "src", "HumankindArena.Orchestrator", "Tools", "Catalog", "MilitaryAndCombatToolDefs.cs"), 1000, expectCrlf: true);
            CheckFile(Path.Combine(root, "src", "HumankindArena.Orchestrator", "Tests", "SR12MilTacticalTests.cs"), 1000, expectCrlf: false);
        });
    }

    private static ArmyCompleteState MakeArmy(int tile, float mpRatio, int? goTo, bool isLocked = false) => new()
    {
        ArmyGuid = 19145UL,
        OwnerEmpireIndex = 2,
        TileIndex = tile,
        Column = tile % 120,
        Row = tile / 120,
        MovementSpeed = 4f,
        GoToDestinationTileIndex = goTo,
        GoToDestinationTurn = 0,
        IsLocked = isLocked,
        Units = new List<UnitCompleteState>
        {
            new() { UnitGuid = 500UL, MovementRatio = mpRatio, MovementRatioExact = (decimal)mpRatio }
        }
    };

    private static void CheckFile(string path, int maxLines, bool expectCrlf)
    {
        byte[] bytes = File.ReadAllBytes(path);
        Assert(!(bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF),
            $"{Path.GetFileName(path)} must not have a UTF-8 BOM.");
        string text = Encoding.UTF8.GetString(bytes);
        int crlf = Regex.Matches(text, "\r\n").Count;
        int lf = Regex.Matches(text, "\n").Count;
        Assert(expectCrlf ? crlf == lf && crlf > 0 : crlf == 0,
            $"{Path.GetFileName(path)} EOL mismatch (crlf={crlf}, lf={lf}, expectCrlf={expectCrlf}).");
        int lineCount = text.Split('\n').Length - (text.EndsWith("\n", StringComparison.Ordinal) ? 1 : 0);
        Assert(lineCount <= maxLines, $"{Path.GetFileName(path)} has {lineCount} lines (cap {maxLines}).");
        string code = StripCommentsAndStrings(text);
        Assert(CountBraces(code) == 0, $"{Path.GetFileName(path)} has unbalanced braces.");
        Assert(!Regex.IsMatch(code, @"\?\?\s*0\b") &&
               !Regex.IsMatch(code, @"\?\?\s*int\.MaxValue\b") &&
               !Regex.IsMatch(code, @"\bcatch\s*\{\s*\}"),
            $"{Path.GetFileName(path)} violates strict fallback purity.");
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
            throw new InvalidOperationException("SR12-MilTactical assertion failed: " + message);
    }
}
