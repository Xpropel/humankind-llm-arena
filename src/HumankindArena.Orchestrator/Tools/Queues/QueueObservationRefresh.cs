using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator.Tools;

public sealed partial class EditableQueueToolHandler
{
    private static async Task<EmpireCompleteHumanView> TryRefreshAfterUncertainQueueStepAsync(
        EmpireCompleteHumanView current,
        Func<EmpireCompleteHumanView, int, Task<EmpireCompleteHumanView?>> refresh,
        CancellationToken ct, bool research)
    {
        try
        {
            var after = await refresh(current, 140);
            if (after != null &&
                PlayerViewBoundary.SameFrameScope(current, after) &&
                after.Meta.SandboxFrame > current.Meta.SandboxFrame &&
                after.UnavailableSections?.Count == 0 &&
                (!research || current.Meta.BridgeVersion == after.Meta.BridgeVersion && ReadQueue(after, 0, true, out _, current)))
            {
                return after;
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            Console.Error.WriteLine($"[QueueExecution] Refresh after uncertain step failed: {ex.GetType().Name}: {ex.Message}");
        }
        return current;
    }
}
