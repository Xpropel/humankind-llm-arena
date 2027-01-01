using System.Text;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public sealed partial class EmpireTurnToolSession
{
    // Task.WhenAll preserves call order. The actual player reads can occur in a different order.
    // Advance alerts and the session view together without changing a tool's original input or reply.
    internal static async Task<EmpireCompleteHumanView> ApplyParallelReadResultsAsync(
        ToolSessionContext ctx, EmpireCompleteHumanView snapshotView,
        (LlmToolCall Tc, ToolProcessOutcome Outcome, double ElapsedMs)[] completed,
        string preReadSimultaneousAlert, StringBuilder roundEmittedAlertText,
        Action<LlmToolCall, ToolProcessOutcome, double, EmpireCompleteHumanView?> recordResult,
        Func<EmpireCompleteHumanView, CancellationToken, Task> refreshWonders, CancellationToken ct)
    {
        // Inspect order without consuming any observation. Reusing the shared input
        // is not a refresh and does not interfere with an ordered pair of reads.
        var high = snapshotView;
        var skipped = new List<EmpireCompleteHumanView>();
        foreach (var (_, result, _) in completed)
        {
            var page = result.UpdatedView;
            if (ReferenceEquals(page, snapshotView) || ReferenceEquals(page, high)) continue;
            if (AdvancesParallelView(ctx, high, page)) high = page;
            else skipped.Add(page);
        }
        var currentView = snapshotView;
        bool attachedPreReadAlert = false;
        foreach (var (tc, rawOutcome, elapsedMs) in completed)
        {
            var outcome = rawOutcome;
            if (!attachedPreReadAlert && !string.IsNullOrEmpty(preReadSimultaneousAlert))
            {
                outcome = outcome.PrependReadAlert(preReadSimultaneousAlert);
                attachedPreReadAlert = true;
            }
            if (!ReferenceEquals(outcome.UpdatedView, snapshotView) &&
                AdvancesParallelView(ctx, currentView, outcome.UpdatedView))
            {
                if (skipped.Count != 0)
                {
                    // Consume only omitted inboxes strictly between these two pages.
                    // This group cannot establish which reply first carried a notice.
                    foreach (var page in skipped.Where(v => AdvancesParallelView(ctx, currentView, v) &&
                                 AdvancesParallelView(ctx, v, outcome.UpdatedView)).OrderBy(v => v.Meta.SeatObservationSequence))
                        ctx.ObserveQuietInbox(page);
                    ctx.ObserveQuietInbox(null);
                }
                string midTurnAlert = ctx.BuildSimultaneousMidTurnAlertIfChanged(outcome.UpdatedView);
                if (!string.IsNullOrEmpty(midTurnAlert))
                {
                    roundEmittedAlertText.AppendLine(midTurnAlert);
                    outcome = outcome.AppendTurnAlert(midTurnAlert);
                }
                currentView = outcome.UpdatedView;
                await refreshWonders(currentView, ct);
            }
            recordResult(tc, outcome, elapsedMs, snapshotView);
        }
        return currentView;
    }

    internal static bool AdvancesParallelView(ToolSessionContext ctx,
        EmpireCompleteHumanView current, EmpireCompleteHumanView next)
    {
        if (!PlayerViewBoundary.SameFrameScope(current, next)) return false;
        var a = current.Meta;
        var b = next.Meta;
        if (a.EmpireIndex != ctx.EmpireIndex || a.Turn != ctx.Turn || string.IsNullOrWhiteSpace(a.GameId) ||
            a.BridgeVersion != b.BridgeVersion || a.NumberOfMajorEmpires != b.NumberOfMajorEmpires ||
            a.SandboxFrame < 0 || b.SandboxFrame < a.SandboxFrame) return false;

        // Older recordings can lack a seat clock. A frame tie alone never proves a new read.
        if (PlayerViewBoundary.SupportsLiveOrders(a.BridgeVersion) && string.IsNullOrWhiteSpace(a.LoadId)) return false;
        if (ActionAvailabilityEvaluator.SupportsBridgeVersion(current, 0, 6, 20) &&
            (!a.IsAlive || !b.IsAlive || a.EmpireGuid == 0 || a.EmpireGuid != b.EmpireGuid ||
             a.SeatObservationSequence is not > 0 || a.CapturedAtUtc == default)) return false;
        bool later = b.SeatObservationSequence > a.SeatObservationSequence;
        if (a.SeatObservationSequence > 0 && !later ||
            a.CapturedAtUtc != default && b.CapturedAtUtc <= a.CapturedAtUtc) return false;
        return b.SandboxFrame > a.SandboxFrame || later;
    }
}
