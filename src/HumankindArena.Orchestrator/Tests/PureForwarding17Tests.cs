using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunPureForwarding17Tests(Action<string, Action> Run)
    {
        static EmpireCompleteHumanView ReadinessView(bool isLocked = false, bool battleLocked = false)
        {
            var v = BuildBaseEra1View();
            v.Meta.EmpireIndex = 0;
            v.Meta.GameId = "game-pf";
            v.Meta.LoadId = "load-pf";
            v.Meta.BridgeVersion = "0.6.17";
            v.Meta.SandboxFrame = 10;
            v.Meta.IsAlive = true;
            v.Military.OwnArmies.Clear();
            v.Military.OwnArmies.Add(new ArmyCompleteState
            {
                ArmyGuid = 7001,
                OwnerEmpireIndex = 0,
                TileIndex = 100,
                Column = 24,
                Row = 1,
                IsLocked = isLocked,
                OwnCondition = new OwnArmyConditionDto
                {
                    AwakeState = "Awake",
                    IsLockedByBattle = battleLocked,
                    HasGoToAction = true,
                    CanFurtherGoToAction = true
                },
                Units = new List<UnitCompleteState>
                {
                    new() { UnitGuid = 8001, DefinitionName = "Unit_Era1_Warrior", HealthRatio = 1f, MovementRatio = 1f, LandSpeed = 4f }
                }
            });
            return v;
        }

        Run("PureForwarding17: awake_state rejects locked and battle-locked armies across translator and bridge source", () =>
        {
            var locked = ReadinessView(isLocked: true, battleLocked: false);
            var (err1, cmd1) = SimulationOrderToolHandler.TranslateToBridgeCommand("a1", "army_upkeep",
                new Dictionary<string, string> { ["op"] = "awake_state", ["armyId"] = "7001", ["awakeState"] = "Sleep" }, locked);
            Assert(err1 != null && cmd1 == null, "Locked army must be rejected for awake_state.");

            var battleLocked = ReadinessView(isLocked: false, battleLocked: true);
            var (err2, cmd2) = SimulationOrderToolHandler.TranslateToBridgeCommand("a2", "army_upkeep",
                new Dictionary<string, string> { ["op"] = "awake_state", ["armyId"] = "7001", ["awakeState"] = "Sleep" }, battleLocked);
            Assert(err2 != null && cmd2 == null, "Battle-locked army must be rejected for awake_state.");

            var free = ReadinessView(isLocked: false, battleLocked: false);
            var (err3, cmd3) = SimulationOrderToolHandler.TranslateToBridgeCommand("a3", "army_upkeep",
                new Dictionary<string, string> { ["op"] = "awake_state", ["armyId"] = "7001", ["awakeState"] = "Sleep" }, free);
            Assert(err3 == null && cmd3 != null, $"Unlocked army must translate cleanly: {err3}");

            string bridgeSrc = V065Code("src/HumankindLLMBridge/Orders/ArmyReadiness.cs");
            Assert(bridgeSrc.Contains("IsLockedByBattle", StringComparison.Ordinal) &&
                   bridgeSrc.Contains("IsArmyActionEnabled", StringComparison.Ordinal),
                "ArmyReadiness.cs must check IsLockedByBattle and ScenarioUtils.IsArmyActionEnabled.");
        });

        Run("PureForwarding17: further_actions settle poll waits for multi-hex walk and verifies merge/settle completion", () =>
        {
            var before = ReadinessView(false, false);
            var selected = new[] { before.Military.OwnArmies[0] };
            var tracker = new Dictionary<ulong, (int Tile, float? Mp, int StableCount)>
            {
                [7001] = (100, 4f, 0)
            };

            // Mid-walk step 1: tile moved 100 -> 101, HasGoToAction=true, MP=3 > 0 => must keep polling!
            var midWalk = ReadinessView(false, false);
            midWalk.Meta.SandboxFrame = 11;
            midWalk.Military.OwnArmies[0].TileIndex = 101;
            midWalk.Military.OwnArmies[0].OwnCondition.CanFurtherGoToAction = false;
            midWalk.Military.OwnArmies[0].OwnCondition.HasGoToAction = true;
            midWalk.Military.OwnArmies[0].Units[0].MovementRatio = 0.75f;
            Assert(SimulationOrderToolHandler.ShouldContinueFurtherActionsSettlePoll(selected, before, midWalk, tracker),
                "Mid-walk frame with remaining MP and active GoTo must keep polling.");

            // Two consecutive unchanged frames at tile 102, MP=1 => settled.
            var stop1 = ReadinessView(false, false);
            stop1.Meta.SandboxFrame = 12;
            stop1.Military.OwnArmies[0].TileIndex = 102;
            stop1.Military.OwnArmies[0].OwnCondition.CanFurtherGoToAction = false;
            stop1.Military.OwnArmies[0].OwnCondition.HasGoToAction = true;
            stop1.Military.OwnArmies[0].Units[0].MovementRatio = 0.25f;
            Assert(SimulationOrderToolHandler.ShouldContinueFurtherActionsSettlePoll(selected, before, stop1, tracker), "First frame at new tile resets stability.");
            Assert(SimulationOrderToolHandler.ShouldContinueFurtherActionsSettlePoll(selected, before, stop1, tracker), "First stable repeat still confirms one more frame.");
            Assert(!SimulationOrderToolHandler.ShouldContinueFurtherActionsSettlePoll(selected, before, stop1, tracker), "Second consecutive unchanged frame finishes settle poll.");

            // Route army merged into another own army (unit 8001 transferred into army 7002) => verified Applied!
            var (err, cmd) = SimulationOrderToolHandler.TranslateToBridgeCommand("f1", "army_upkeep",
                new Dictionary<string, string> { ["op"] = "continue_routes", ["armyIds"] = "7001" }, before);
            Assert(err == null && cmd != null, $"continue_routes translation failed: {err}");
            var mergedAfter = BuildBaseEra1View();
            mergedAfter.Meta.EmpireIndex = 0;
            mergedAfter.Meta.GameId = "game-pf";
            mergedAfter.Meta.LoadId = "load-pf";
            mergedAfter.Meta.BridgeVersion = "0.6.17";
            mergedAfter.Meta.SandboxFrame = 14;
            mergedAfter.Meta.IsAlive = true;
            mergedAfter.Military.OwnArmies.Clear();
            mergedAfter.Military.OwnArmies.Add(new ArmyCompleteState
            {
                ArmyGuid = 7002,
                OwnerEmpireIndex = 0,
                TileIndex = 103,
                Units = new List<UnitCompleteState>
                {
                    new() { UnitGuid = 8001, DefinitionName = "Unit_Era1_Warrior", HealthRatio = 1f }
                }
            });
            var receipt = new GameActionResultDto
            {
                ActionId = cmd!.ActionId, ActionType = "further_actions", Succeeded = true,
                OrderType = "OrderFurtherActions", OrderResponse = "Valid", PostOrderResponse = "Valid"
            };
            var (mergedOutcome, _) = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(0, cmd, receipt, before, mergedAfter);
            Assert(mergedOutcome == OrderOutcomeKind.Applied, $"Merged route army must verify as Applied, got {mergedOutcome}.");

            // Unexplained disappearance without merge or new settlement stays PendingOrUnverified.
            mergedAfter.Military.OwnArmies.Clear();
            var (vanishedOutcome, _) = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(0, cmd, receipt, before, mergedAfter);
            Assert(vanishedOutcome == OrderOutcomeKind.PendingOrUnverified, "Unexplained disappearance must stay PendingOrUnverified.");
        });

        Run("PureForwarding17: PlayerReportOrders includes air strike victims and artillery StrikerUnit/battle contender resolution", () =>
        {
            string reportSrc = V065Code("src/HumankindLLMBridge/Orders/PlayerReportOrders.cs");
            Assert(reportSrc.Contains("&& !victim && !concerned", StringComparison.Ordinal),
                "PlayerReportOrders must include victim and concerned checks for AirStrike.");
            Assert(reportSrc.Contains("StrikerUnit", StringComparison.Ordinal) &&
                   reportSrc.Contains("IsBattleContender", StringComparison.Ordinal),
                "PlayerReportOrders must resolve ArtilleryStrike StrikerUnit owner and battle contender participation.");
        });
    }
}
