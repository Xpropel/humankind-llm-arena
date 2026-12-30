using System.Diagnostics;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator.Tools;

public sealed partial class SimulationOrderToolHandler
{
    /// <summary>
    /// R28 (B-P1-1): Bounded next-frame polling for heavy Era 5-6 ZeroRender frames where a single
    /// simulation frame can exceed 500ms. Polls until <c>SandboxFrame &gt; before.Meta.SandboxFrame</c>
    /// with complete sections (up to <paramref name="maxPolls"/> / <paramref name="maxWaitMs"/>), plus
    /// <paramref name="postAdvanceExtraChecks"/> extra check(s) after frame advance in case the state
    /// diff lands one frame after the frame counter bumps. Never fabricates Applied without a real diff.
    /// </summary>
    internal static async Task<EmpireCompleteHumanView> PollNextFrameOrderAsync(
        int empireIndex,
        GameActionCommandDto cmd,
        GameActionResultDto ticket,
        EmpireCompleteHumanView before,
        EmpireCompleteHumanView initial,
        Func<EmpireCompleteHumanView, CancellationToken, Task<EmpireCompleteHumanView>> read,
        Func<bool> stopPolling,
        CancellationToken ct,
        int maxPolls = 8,
        int maxWaitMs = 4000,
        int postAdvanceExtraChecks = 2,
        HashSet<DisputedEngagement>? disputes = null)
    {
        var current = initial;
        int polls = 0;
        int postAdvanceChecks = 0;
        var clock = Stopwatch.StartNew();

        while (!stopPolling() && polls < maxPolls && clock.ElapsedMilliseconds < maxWaitMs)
        {
            bool frameAdvancedAndComplete =
                current.Meta.SandboxFrame > before.Meta.SandboxFrame &&
                current.UnavailableSections?.Count == 0;
            bool requireAdvancingCompleteFrame =
                PlayerViewBoundary.SupportsLiveOrders(before.Meta.BridgeVersion) &&
                cmd.ActionType.Equals("grievance_action", StringComparison.OrdinalIgnoreCase);

            var (probeOutcome, _) = VerifyDuringReadback(empireIndex, cmd, ticket, before, current, disputes);
            if (probeOutcome == OrderOutcomeKind.Applied && (!requireAdvancingCompleteFrame || frameAdvancedAndComplete))
                break;

            if (frameAdvancedAndComplete)
            {
                if (postAdvanceChecks >= postAdvanceExtraChecks)
                    break;
                postAdvanceChecks++;
            }

            ct.ThrowIfCancellationRequested();
            polls++;
            var next = await read(current, ct);
            if (!PlayerViewBoundary.SameFrameScope(before, next) ||
                next.Meta.BridgeVersion != before.Meta.BridgeVersion ||
                next.Meta.SandboxFrame < current.Meta.SandboxFrame)
                break;
            current = next;
        }

        return current;
    }
}
