namespace HumankindArena.Orchestrator;

public static class Takeover32PlayerTrialTests
{
    public static void Register(Action<string, Action> run)
    {
        run("R32 read-only trials disclose that end_turn is only a summary", () =>
        {
            string scope = PlayerTrial.ReadOnlyScopeText(requireJson: false);
            if (!scope.Contains("Pending events, battles", StringComparison.Ordinal) ||
                !scope.Contains("does not prove that the live game would allow the turn to end", StringComparison.Ordinal) ||
                !scope.Contains("No actions will be dispatched", StringComparison.Ordinal))
                throw new InvalidOperationException("Read-only trial scope omitted its action and end-turn limitation.");
        });
    }
}
