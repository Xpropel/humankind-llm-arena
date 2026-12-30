using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public static class Takeover33DataIntegrityTests
{
    public static void Register(Action<string, Action> run)
    {
        run("R33 unknown bridge versions fail closed and locked armies are not mounted", () =>
        {
            if (ActionAvailabilityEvaluator.SupportsV050(new EmpireCompleteHumanView()))
                throw new InvalidOperationException("An unknown bridge version was treated as v0.5 support.");
            if (ActionAvailabilityEvaluator.EvaluateToolAvailability("move_army", new EmpireCompleteHumanView()).IsAvailable)
                throw new InvalidOperationException("An unavailable view was treated as an actionable army view.");
            var view = new EmpireCompleteHumanView
            {
                Meta = new TurnMetaAndVictoryState { BridgeVersion = "0.6.20", EmpireIndex = 0, NumberOfMajorEmpires = 2 },
                Military = new MilitaryCompleteState()
            };
            view.Military.OwnArmies.Add(new ArmyCompleteState { ArmyGuid = 7, OwnerEmpireIndex = 0, IsLocked = true });
            if (ActionAvailabilityEvaluator.EvaluateToolAvailability("move_army", view).IsAvailable)
                throw new InvalidOperationException("A locked army was mounted for move_army.");
        });

        run("R33 player trial accepts case-insensitive view hashes", () =>
        {
            var view = new EmpireCompleteHumanView
            {
                Meta = new TurnMetaAndVictoryState
                {
                    BridgeVersion = ArenaRelease.Current, IsAlive = true, WorldSeed = null,
                    EmpireIndex = 0, NumberOfMajorEmpires = 1, Turn = 3, SandboxFrame = 8,
                    GameId = "game", LoadId = "load"
                }
            };
            var trial = new PlayerTrial.Trial
            {
                EvidenceVersion = 1, BridgeVersion = ArenaRelease.Current, Seat = 0,
                Turn = 3, SandboxFrame = 8, ViewSha256 = new string('A', 64)
            };
            if (!PlayerTrial.Bound(trial, view.Meta, new string('a', 64), new[] { 0 }))
                throw new InvalidOperationException("A valid lower-case view hash was rejected.");
        });

        run("R33 preserves native failure codes and restricts NotGameOrder to meta routes", () =>
        {
            var failed = new GameActionResultDto
            {
                OrderResponse = "NativeRejected", PostOrderResponse = "", FailureCode = "Fallback"
            };
            if (SimulationOrderToolHandler.ResolveFailureCode(failed) != "NativeRejected")
                throw new InvalidOperationException("An empty post-order field masked the native rejection code.");
            if (SimulationOrderToolHandler.IsMetaOrderSuccess(
                    new GameActionResultDto { Succeeded = true, OrderResponse = "NotGameOrder", OrderType = "Other" },
                    "move_army"))
                throw new InvalidOperationException("A simulation NotGameOrder was treated as an applied receipt.");
            if (!SimulationOrderToolHandler.IsMetaOrderSuccess(
                    new GameActionResultDto { Succeeded = true, OrderResponse = "NotGameOrder", OrderType = "DiplomaticTelegram" },
                    "send_diplomatic_telegram"))
                throw new InvalidOperationException("A supported meta-order acknowledgement was rejected.");
        });

        run("R33 keeps ownership denial separate from retryable context unavailability", () =>
        {
            var denied = new ToolProcessOutcome(false, "private", new(), new EmpireCompleteHumanView(), "ContextNotOwned");
            if (LivePlayerAudit.ReadFailure(denied, null) != "ContextNotOwned")
                throw new InvalidOperationException("ContextNotOwned was collapsed into a retryable ContextUnavailable result.");
        });
    }
}
