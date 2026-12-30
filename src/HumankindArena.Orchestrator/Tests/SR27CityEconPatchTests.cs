using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;

/// <summary>
/// SR-27 city-econ feedback closure tests (SR26-B FB#3 route LOS note, FB#4 research_queue 1-move guidance,
/// FB#5 move_army concurrent city Pop/Militia delta disclosure without fabricated causality).
/// </summary>
public static class SR27CityEconPatchTests
{
    public static void Register(Action<string, Action> run)
    {
        run("SR27-CEP-1: FB#3 MapRouteObservation discloses LOS/terrain/district causes without leaking fogged facts", () =>
        {
            string root = FindRepoRoot();
            string src = File.ReadAllText(Path.Combine(root, "src/HumankindArena.CliHost/Map/MapRouteObservation.cs"));
            Assert(src.Contains("forest/woods/ridges/elevation can keep adjacent ExploredFogged tiles outside live sight", StringComparison.Ordinal) &&
                   src.Contains("district passability", StringComparison.Ordinal) &&
                   src.Contains("UnexploredTarget", StringComparison.Ordinal) &&
                   src.Contains("UnexploredRoute", StringComparison.Ordinal),
                "PublicRouteFailure must disclose LOS/district passability guidance while keeping unexplored gates.");
        });

        run("SR27-CEP-2: FB#4 research_queue QueueChanged and schema explicitly steer 1 move/remove per response", () =>
        {
            string root = FindRepoRoot();
            string handler = File.ReadAllText(Path.Combine(root, "src/HumankindArena.Orchestrator/Tools/Queues/EditableQueueToolHandler.cs"));
            string toolDefs = File.ReadAllText(Path.Combine(root, "src/HumankindArena.Orchestrator/Tools/Catalog/DiplomacyAndSocietyToolDefs.cs"));
            Assert(handler.Contains("do not batch multiple op=\\\"move\\\"/\\\"remove\\\" calls in one response", StringComparison.Ordinal) &&
                   handler.Contains("no reorder/permutation op is exposed", StringComparison.Ordinal) &&
                   toolDefs.Contains("1 per response; multi-move batches hit QueueChanged and no reorder op exists", StringComparison.Ordinal),
                "QueueChangedNotice and research_queue description must explicitly steer 1 move/remove per response.");

            // Verify live QueueChanged guard still rejects second move when queue identity changes.
            var view = new EmpireCompleteHumanView
            {
                Meta = new TurnMetaAndVictoryState
                {
                    GameId = "g", LoadId = "l", EmpireIndex = 2, Turn = 359, SandboxFrame = 100,
                    WorldWidth = 64, WorldHeight = 40, BridgeVersion = ArenaRelease.Current
                },
                Technology = new TechnologyCompleteState
                {
                    QueueObserved = true, QueueViewerEmpireIndex = 2, QueueSource = ResearchVisibility.Department,
                    QueueConstraints = new List<ResearchQueueLink>(),
                    Queue = new List<QueuedTechnologyDto>
                    {
                        new() { QueueIndex = 0, DefinitionName = "Tech_A" },
                        new() { QueueIndex = 1, DefinitionName = "Tech_B" }
                    }
                }
            };
            var captured = EditableQueueToolHandler.DecisionQueues.Capture(view);
            var plan = EditableQueueToolHandler.MakeQueuePlan(view, "c1", new Dictionary<string, string>
            {
                ["op"] = "move", ["from"] = "1", ["to"] = "0"
            }, research: true);
            Assert(captured.Matches(plan), "Unchanged queue must match captured decision identity.");
            view.Technology.Queue.Reverse();
            view.Technology.Queue[0].QueueIndex = 0;
            view.Technology.Queue[1].QueueIndex = 1;
            var planAfter = EditableQueueToolHandler.MakeQueuePlan(view, "c2", new Dictionary<string, string>
            {
                ["op"] = "move", ["from"] = "1", ["to"] = "0"
            }, research: true);
            Assert(!captured.Matches(planAfter), "Modified queue must not match stale decision identity.");
        });

        run("SR27-CEP-3: FB#5 move_army receipt surfaces concurrent city Pop/Militia deltas honestly", () =>
        {
            var before = new EmpireCompleteHumanView
            {
                Meta = new TurnMetaAndVictoryState { GameId = "g", LoadId = "l", EmpireIndex = 0, Turn = 359, SandboxFrame = 100, WorldWidth = 64, WorldHeight = 40, BridgeVersion = ArenaRelease.Current },
                Military = new MilitaryCompleteState
                {
                    OwnArmies = new List<ArmyCompleteState>
                    {
                        new() { ArmyGuid = 18904UL, OwnerEmpireIndex = 0, TileIndex = 100, Column = 36, Row = 1, TerritoryIndex = 5, MovementSpeed = 4f }
                    }
                },
                Settlements = new List<SettlementCompleteState>
                {
                    new() { SettlementGuid = 1001UL, Name = "Konstantiniyye", Status = "City", Population = 2, MilitiaCount = 2 },
                    new() { SettlementGuid = 1002UL, Name = "Burusa", Status = "City", Population = 2, MilitiaCount = 2 }
                }
            };
            var after = new EmpireCompleteHumanView
            {
                Meta = new TurnMetaAndVictoryState { GameId = "g", LoadId = "l", EmpireIndex = 0, Turn = 359, SandboxFrame = 102, WorldWidth = 64, WorldHeight = 40, BridgeVersion = ArenaRelease.Current },
                Military = new MilitaryCompleteState
                {
                    OwnArmies = new List<ArmyCompleteState>
                    {
                        new() { ArmyGuid = 18904UL, OwnerEmpireIndex = 0, TileIndex = 101, Column = 37, Row = 1, TerritoryIndex = 5, MovementSpeed = 4f }
                    }
                },
                Settlements = new List<SettlementCompleteState>
                {
                    new() { SettlementGuid = 1001UL, Name = "Konstantiniyye", Status = "City", Population = 1, MilitiaCount = 2 },
                    new() { SettlementGuid = 1002UL, Name = "Burusa", Status = "City", Population = 1, MilitiaCount = 1 }
                }
            };
            var cmd = new GameActionCommandDto
            {
                ActionId = "test27-move", ActionType = "move_army",
                Parameters = new Dictionary<string, string> { ["armyGuid"] = "18904", ["tileIndex"] = "101" }
            };
            var res = new GameActionResultDto { ActionId = cmd.ActionId, ActionType = cmd.ActionType, OrderType = "OrderGoTo",
                Succeeded = true, OrderResponse = "Valid", PostOrderResponse = "Valid", PostOrderResponseValue = 1 };
            var verified = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(0, cmd, res, before, after);
            Assert(verified.Outcome == OrderOutcomeKind.Applied &&
                   verified.Feedback.Contains("ConcurrentCityDelta=", StringComparison.Ordinal) &&
                   verified.Feedback.Contains("Konstantiniyye(Pop `2->1`)", StringComparison.Ordinal) &&
                   verified.Feedback.Contains("Burusa(Pop `2->1`, Militia `2->1`)", StringComparison.Ordinal) &&
                   verified.Feedback.Contains("move_army does not report cause", StringComparison.Ordinal),
                $"Expected honest concurrent city Pop/Militia delta disclosure:\n{verified.Feedback}");

            // Unchanged cities must stay quiet (zero spurious noise).
            after.Settlements[0].Population = 2;
            after.Settlements[1].Population = 2;
            after.Settlements[1].MilitiaCount = 2;
            var clean = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(0, cmd, res, before, after);
            Assert(clean.Outcome == OrderOutcomeKind.Applied && !clean.Feedback.Contains("ConcurrentCityDelta", StringComparison.Ordinal),
                $"Unchanged cities must not emit ConcurrentCityDelta:\n{clean.Feedback}");
        });

        run("SR27-CEP-4: modified/created files satisfy EOL, BOM, line caps, braces, and purity", () =>
        {
            string root = FindRepoRoot();
            var targets = new (string Rel, int Cap, bool PureLf)[]
            {
                ("src/HumankindArena.CliHost/Map/MapRouteObservation.cs", 250, true),
                ("src/HumankindArena.Orchestrator/Tools/Queues/EditableQueueToolHandler.cs", 300, false),
                ("src/HumankindArena.Orchestrator/Tools/Catalog/DiplomacyAndSocietyToolDefs.cs", 350, false),
                ("src/HumankindArena.Orchestrator/Tools/Simulation/Diffs/MilitaryDiffVerifier.cs", 600, false),
                ("src/HumankindArena.Orchestrator/Tests/SR27CityEconPatchTests.cs", 220, true)
            };
            foreach (var (rel, cap, pureLf) in targets)
            {
                byte[] bytes = File.ReadAllBytes(Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar)));
                Assert(!(bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF), $"{rel} has UTF-8 BOM.");
                string raw = Encoding.UTF8.GetString(bytes);
                if (pureLf) Assert(!raw.Contains('\r'), $"{rel} must remain pure LF.");
                else Assert(raw.Contains("\r\n", StringComparison.Ordinal), $"{rel} must preserve CRLF.");
                int lines = raw.Split('\n').Length - (raw.EndsWith("\n", StringComparison.Ordinal) ? 1 : 0);
                Assert(lines <= cap, $"{rel} exceeded line cap: {lines}/{cap}.");
                string code = StripCommentsAndStrings(raw);
                Assert(code.Count(c => c == '{') == code.Count(c => c == '}'), $"{rel} has unbalanced braces.");
                Assert(!Regex.IsMatch(code, @"\?\?\s*0(?:\b|m|f|d|L|UL)", RegexOptions.CultureInvariant), $"{rel} has ?? 0.");
                Assert(!Regex.IsMatch(code, @"\bcatch\s*(?:\([^)]*\))?\s*\{\s*\}", RegexOptions.CultureInvariant), $"{rel} has empty catch.");
            }
        });
    }

    private static string StripCommentsAndStrings(string source) =>
        Regex.Replace(source, @"(@""(?:""""|[^""])*""|""(?:\\.|[^""\\])*""|'(?:\\.|[^'\\])*')|//[^\r\n]*|/\*[\s\S]*?\*/",
            m => m.Groups[1].Success ? "\"\"" : string.Empty);

    private static string FindRepoRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
            if (File.Exists(Path.Combine(dir.FullName, "HumankindLLMArena.sln")) && Directory.Exists(Path.Combine(dir.FullName, "src")))
                return dir.FullName;
        throw new DirectoryNotFoundException("Could not locate HumankindLLMArena.sln.");
    }

    private static void Assert(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException("SR27CityEconPatchTests assertion failed: " + message);
    }
}
