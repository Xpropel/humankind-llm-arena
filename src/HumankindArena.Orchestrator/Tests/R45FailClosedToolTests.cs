using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator;

public static class R45FailClosedToolTests
{
    public static void Register(Action<string, Action> run)
    {
        static void Assert(bool condition, string message)
        {
            if (!condition)
                throw new InvalidOperationException(message);
        }

        static EmpireCompleteHumanView BuildMinimalLiveView() => new()
        {
            Meta = new TurnMetaAndVictoryState
            {
                BridgeVersion = "0.6.20",
                EmpireIndex = 0,
                NumberOfMajorEmpires = 4,
                Turn = 1,
                IsAlive = true
            },
            Military = new MilitaryCompleteState()
        };

        run("R45-1: All 12 Zone A fixed tools remain available with reason FixedTool", () =>
        {
            var view = BuildMinimalLiveView();
            string[] zoneAFixedTools =
            {
                "view_panel",
                "read_manual",
                "map_atlas",
                "map_city",
                "map_hex",
                "map_pins",
                "map_route",
                "battle_preview",
                "inspect_definition",
                "save_notes",
                "send_feedback",
                "end_turn"
            };
            Assert(zoneAFixedTools.Length == 12, "Expected exactly 12 Zone A fixed tools.");
            foreach (string tool in zoneAFixedTools)
            {
                var (avail, reason) = ActionAvailabilityEvaluator.EvaluateToolAvailability(tool, view);
                Assert(avail && reason == "FixedTool",
                    $"Zone A tool '{tool}' expected (true, FixedTool), got ({avail}, {reason}).");
            }
        });

        run("R45-2: Unregistered dynamic tool names fail closed as UnregisteredDynamicTool", () =>
        {
            var view = BuildMinimalLiveView();
            string[] unknownTools =
            {
                "cheat_give_gold",
                "unregistered_future_order",
                "force_win_match",
                "diplomatic_cheat_action",
                "map_ping_v2"
            };
            foreach (string tool in unknownTools)
            {
                var (avail, reason) = ActionAvailabilityEvaluator.EvaluateToolAvailability(tool, view);
                Assert(!avail && reason == "UnregisteredDynamicTool",
                    $"Unknown tool '{tool}' must fail closed as UnregisteredDynamicTool, got ({avail}, {reason}).");
            }
        });

        run("R45-3: Mixed-case army_cursor_preview and army_cursor_order do not bypass evaluation", () =>
        {
            var view = BuildMinimalLiveView();
            foreach (string tool in new[]
                     {
                         "ARMY_CURSOR_PREVIEW",
                         "Army_Cursor_Preview",
                         "ARMY_CURSOR_ORDER",
                         "Army_Cursor_Order"
                     })
            {
                var (avail, reason) = ActionAvailabilityEvaluator.EvaluateToolAvailability(tool, view);
                Assert(!avail && reason == "NoCurrentArmyRoster",
                    $"Mixed-case '{tool}' must hit army cursor evaluation and return (false, NoCurrentArmyRoster), got ({avail}, {reason}).");
            }
        });

        run("R45-4: Null, empty, and whitespace tool names fail closed as UnregisteredDynamicTool", () =>
        {
            var view = BuildMinimalLiveView();
            foreach (string tool in new[] { string.Empty, " ", "\t\r\n", null! })
            {
                var (avail, reason) = ActionAvailabilityEvaluator.EvaluateToolAvailability(tool, view);
                Assert(!avail && reason == "UnregisteredDynamicTool",
                    $"Blank tool name must fail closed as UnregisteredDynamicTool, got ({avail}, {reason}).");
            }
        });
    }
}
