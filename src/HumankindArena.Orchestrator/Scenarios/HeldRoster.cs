using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator;

// Check controller evidence only. The caller validates the permit, live load,
// handoff and end decisions separately. No roster data enters the request.
internal static class HeldRoster
{
    internal static bool Eligible(GameOverviewDto g, TurnBarrierStatusDto b, int count, int seat,
        int frame, IReadOnlyList<int>? expectedLiving)
    {
        if (count is < 2 or > 10 || seat < 0 || seat >= count || frame <= 0 ||
            g is not { IsInGame: true, Turn: > 0, MajorEmpires: { } majors } ||
            g.NumberOfMajorEmpires != count || majors.Count != count || majors.Any(e => e == null) ||
            string.IsNullOrWhiteSpace(g.GameId) || string.IsNullOrWhiteSpace(g.LoadId) ||
            b is not { SnapshotReadable: true, AllLlmEmpiresReady: false, Empires: { } rows,
                Config: { HoldTurnUntilLlmReady: true, SuppressNativeAiBrainOnLlmEmpires: true,
                    LlmControlledEmpireIndices: { } registered } } ||
            b.GameId != g.GameId || b.LoadId != g.LoadId || b.Turn != g.Turn ||
            g.SandboxFrame != frame || b.SandboxFrame != frame || !string.IsNullOrEmpty(b.SnapshotUnavailableReason) ||
            !PlayerControlAudit.CurrentManualControl(b) || rows.Count != count || rows.Any(e => e == null) ||
            registered.Count != count || !registered.Order().SequenceEqual(Enumerable.Range(0, count)))
            return false;

        // A named handoff can retain eliminated seats in the full register.
        // Only living seats require explicit readiness readings in both views.
        var players = majors.OrderBy(e => e.EmpireIndex).ToArray();
        var controls = rows.OrderBy(e => e.EmpireIndex).ToArray();
        int living = 0;
        for (int i = 0; i < count; i++)
        {
            var player = players[i];
            var control = controls[i];
            if (player.EmpireIndex != i || control.EmpireIndex != i || !control.IsLlmControlled ||
                control.HasSubmittedEndTurnForCurrentTurn || control.IsAlive != player.IsAlive)
                return false;
            if (!player.IsAlive) continue;
            if (player.IsReady != false || control.IsEngineReady != false) return false;
            // TrialReplies.Seats is the original, strictly ascending list of living seats.
            if (expectedLiving != null && (living >= expectedLiving.Count || expectedLiving[living] != i))
                return false;
            ++living;
        }
        return players[seat].IsAlive && living >= 2 && (expectedLiving == null || expectedLiving.Count == living);
    }
}
