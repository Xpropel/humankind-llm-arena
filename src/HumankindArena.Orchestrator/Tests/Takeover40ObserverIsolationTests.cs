using System;
using System.IO;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunTakeover40ObserverIsolationTests(Action<string, Action> run)
    {
        run("R40 observer and god-view routes stay outside player tool scope", () =>
        {
            string protocol = File.ReadAllText(Path.Combine(TestProjectRoot, "src", "HumankindArena.Orchestrator", "Tests", "ScenarioAndProtocolTests.cs"));
            string catalog = File.ReadAllText(Path.Combine(TestProjectRoot, "src", "HumankindArena.Orchestrator", "Tools", "Catalog", "TurnToolCatalog.cs"));
            string client = File.ReadAllText(Path.Combine(TestProjectRoot, "src", "HumankindArena.Orchestrator", "BridgeApiClient.cs"));
            string server = File.ReadAllText(Path.Combine(TestProjectRoot, "src", "HumankindLLMBridge", "BridgeHttpServer.cs"));
            string spectator = File.ReadAllText(Path.Combine(TestProjectRoot, "src", "HumankindLLMBridge", "SpectatorController.cs"));
            Assert(protocol.Contains("god-view", StringComparison.Ordinal) &&
                   protocol.Contains("spectator", StringComparison.Ordinal),
                "Operator-only spectator/god-view routes must remain covered by the protocol exclusion test.");
            Assert(!catalog.Contains("god-view", StringComparison.OrdinalIgnoreCase) &&
                   !catalog.Contains("spectator/config", StringComparison.OrdinalIgnoreCase),
                "God-view and spectator control endpoints must not become player LLM tools.");
            Assert(client.Contains("PlayerViewBoundary.Check(view, empireIndex, _gameId)", StringComparison.Ordinal),
                "Player HTTP reads must retain the seat-bound player boundary.");
            Assert(server.Contains("view.Meta.EmpireIndex != empireIdx", StringComparison.Ordinal) &&
                   server.Contains("IsObserverCacheOnly(req)", StringComparison.Ordinal),
                "The player endpoint must reject a mismatched seat and keep observer cache reads explicit.");
            Assert(spectator.Contains("PresentationVisibilityController", StringComparison.Ordinal) &&
                   !spectator.Contains("typeof(Sandbox.VisibilityController)", StringComparison.Ordinal) &&
                   !spectator.Contains("TypeByName(\"Amplitude.Mercury.Sandbox.VisibilityController\"", StringComparison.Ordinal),
                "Spectator vision overrides must remain presentation-only and never rewrite sandbox visibility.");
        });
    }
}
