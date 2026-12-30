using HumankindArena.Contracts;
using HumankindArena.CliHost;

namespace HumankindArena.Orchestrator;

/// <summary>
/// Monitor active battle work, not frame numbers or repeated API replies. Clock input is
/// monotonic so adjusting the host time cannot silently extend a player's session.
/// </summary>
internal sealed class BattleProgressWatch
{
    private readonly double normal, quiet, limit;
    private readonly Dictionary<int,string> prior = new();
    private double expires;

    internal BattleProgressWatch(int turnTimeout, int battleIdle, int maximum)
    {
        normal = Math.Max(30, turnTimeout);
        quiet = Math.Max(normal, battleIdle);
        limit = Math.Max(quiet, maximum);
        expires = normal;
    }
    internal bool CanWait(double elapsed) => elapsed < expires;
    // The slow sequential refresh can still include eliminated seats with a retained battle.
    internal bool ObserveLiving(double elapsed, EmpireCompleteHumanView? view,int turn) =>
        view?.Meta is {IsAlive:true} m && m.Turn==turn && Observe(elapsed,view);

    internal bool Observe(double elapsed, EmpireCompleteHumanView view)
    {
        if (!CanWait(elapsed) || view?.Meta == null || view.UnavailableSections.Count != 0) return false;
        int seat = view.Meta.EmpireIndex;
        string signature = string.Join(";", view.Military.ActiveBattles
            .Where(b => b?.ViewerTurn?.EmpireIndex == seat && !MandatoryDecisionService.IsMultiTurnNonBlockingBattleState(b.BattleState))
            .OrderBy(b => b.BattleGuid).Select(b => TacticalRules.Progress(b, seat)).Where(x=>x.Length!=0));
        if (!prior.TryGetValue(seat, out var old) && signature == "" || old == signature) return false;
        prior[seat] = signature;
        expires = Math.Min(limit, Math.Max(expires, elapsed + (signature == "" ? normal : quiet)));
        return true;
    }
}
