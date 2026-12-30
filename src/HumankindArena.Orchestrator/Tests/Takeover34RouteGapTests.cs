using System;
using System.IO;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    /// <summary>
    /// R34 route hardening. Siege actions are the first two candidates in the
    /// native 313-order inventory that are safe to expose as player routes.
    /// These tests keep the route bound to native report anchors and receipts.
    /// </summary>
    private static void RunTakeover34RouteGapTests(Action<string, Action> run)
    {
        run("R34 siege route uses native battle anchors and never accepts model coordinates", () =>
        {
            string root = TestProjectRoot;
            string bridge = File.ReadAllText(Path.Combine(root, "src", "HumankindLLMBridge", "Orders", "PlayerBattleOrders.cs"));
            string diagnostics = File.ReadAllText(Path.Combine(root, "src", "HumankindLLMBridge", "SandboxOrderDiagnostics.MilitaryAndBattle.cs"));

            int manage = bridge.IndexOf("if (key == \"manage_siege\" || key == \"battle_surrender\")", StringComparison.Ordinal);
            int launch = bridge.IndexOf("OrderBattleLaunchCityAssault launch = null;", manage, StringComparison.Ordinal);
            int report = bridge.IndexOf("BattleReportL1Reader.TryRead(guid, viewer, out var live)", launch, StringComparison.Ordinal);
            int world = bridge.IndexOf("var world = AISnapshots.World", report, StringComparison.Ordinal);
            int send = bridge.IndexOf("return Send(launch);", world, StringComparison.Ordinal);

            Assert(manage >= 0 && launch > manage && report > launch && world > report && send > world,
                "R34 siege launch must derive its native order from a current L1 battle report.");
            Assert(bridge.Contains("live.ReportAvailable", StringComparison.Ordinal) &&
                   bridge.Contains("live.AttackerTileIndex < 0 || live.DefenderTileIndex < 0", StringComparison.Ordinal) &&
                   bridge.Contains("world?.Tiles == null", StringComparison.Ordinal),
                "R34 siege launch must fail closed when native report anchors or the world tile layer are unavailable.");

            int positionAssignment = bridge.IndexOf("AssaultPosition = position", launch, StringComparison.Ordinal);
            int inputPosition = bridge.IndexOf("p[\"assaultPosition\"]", manage, StringComparison.Ordinal);
            int inputDirection = bridge.IndexOf("p[\"assaultDirection\"]", manage, StringComparison.Ordinal);
            Assert(positionAssignment > world && inputPosition < 0 && inputDirection < 0,
                "R34 siege launch must never accept a model-supplied cell or direction.");

            Assert(diagnostics.Contains("CanEmpireLaunchAssault", StringComparison.Ordinal) &&
                   diagnostics.Contains("CanEmpireLaunchSortie", StringComparison.Ordinal) &&
                   diagnostics.Contains("ReadLaunchCityAssaultMilBat", StringComparison.Ordinal),
                "R34 siege validation must remain delegated to native DepartmentOfBattles checks.");
        });

        run("R34 continue-siege route is explicit, viewer-bound, and receipt-verifiable", () =>
        {
            string root = TestProjectRoot;
            string bridge = File.ReadAllText(Path.Combine(root, "src", "HumankindLLMBridge", "Orders", "PlayerBattleOrders.cs"));
            string guard = File.ReadAllText(Path.Combine(root, "src", "PlayerScope", "BridgeGuard", "TacticalGuard.cs"));
            string evidence = File.ReadAllText(Path.Combine(root, "src", "HumankindArena.Orchestrator", "Tools", "Simulation", "Diffs", "BattleOrderEvidence.cs"));

            Assert(bridge.Contains("TacticalGuard.CanSubmitContinuation(siege,b,viewer)", StringComparison.Ordinal) &&
                   bridge.Contains("new OrderBattleContinueSiege { BattleGUID = entity, EmpireIndex = viewer }", StringComparison.Ordinal) &&
                   bridge.Contains("continuation=siege", StringComparison.Ordinal),
                "R34 continue must require the native waiting window and submit the viewer's own empire index.");
            Assert(guard.Contains("ContinueWindow", StringComparison.Ordinal) &&
                   guard.Contains("waiting==true", StringComparison.Ordinal) &&
                   guard.Contains("alreadySubmitted==false", StringComparison.Ordinal),
                "R34 continue must be unavailable after submission or outside the native waiting window.");
            Assert(evidence.Contains("MatchingAcknowledgement(cmd,ticket,\"OrderBattleContinueSiege\")", StringComparison.Ordinal) &&
                   evidence.Contains("RecordedSiegeChoice", StringComparison.Ordinal) &&
                   evidence.Contains("WantsToContinueSiege:true", StringComparison.Ordinal),
                "R34 continue must only report Applied after a matching native receipt and own-seat state transition.");
        });

        run("R34 end-unit tactical route is bound to the selected actor and a native event", () =>
        {
            string root = TestProjectRoot;
            string tactical = File.ReadAllText(Path.Combine(root, "src", "HumankindLLMBridge", "Orders", "TacticalOrders.cs"));
            string receipt = File.ReadAllText(Path.Combine(root, "src", "HumankindArena.Orchestrator", "Tools", "Simulation", "Diffs", "TacticalReceipt.cs"));
            string handler = File.ReadAllText(Path.Combine(root, "src", "HumankindArena.Orchestrator", "Tools", "Simulation", "SimulationOrderToolHandler.cs"));
            Assert(tactical.Contains("case TacticalGuard.EndUnit: order = new OrderBattleEndUnitRound(bg, unit, true);", StringComparison.Ordinal) &&
                   receipt.Contains("if (op==TacticalRules.EndUnit)", StringComparison.Ordinal) &&
                   receipt.Contains("SingleNewEvent(prior.ViewerTurn.EndUnitOrderCount,actor.ViewerTurn?.EndUnitOrderCount)", StringComparison.Ordinal) &&
                   receipt.Contains("actor.UnitGuid!=prior.UnitGuid ||", StringComparison.Ordinal) &&
                   handler.Contains("TacticalRules.EndPlacement or TacticalRules.EndUnit", StringComparison.Ordinal),
                "R34 end-unit must preserve the explicit actor and require a native one-event receipt.");
        });
    }
}
