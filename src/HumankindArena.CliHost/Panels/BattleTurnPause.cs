using System.Globalization;
using HumankindArena.Contracts;

namespace HumankindArena.CliHost;

// Presentation only. A participant pause is scoped to one battle in one player
// observation. Optional control toggles keep their existing instructions.
public static class BattleTurnPause
{
    public const string Notice = "Paused until next turn. This battle does not block end_turn.";

    // Keep the existing prefix so superseded panels are retired by the normal history path.
    internal const string Routing = "No `battle_command` available (paused until next turn). This battle does not block end_turn.";

    internal static bool OnlyPausedParticipants(EmpireCompleteHumanView view)
    {
        var own = view.Military.ActiveBattles.Where(b => TacticalGuard.Participant(b, view.Meta.EmpireIndex));
        return own.Any() && own.All(b => Current(view, b));
    }

    public static bool Current(EmpireCompleteHumanView? view, BattleCompleteState? battle)
    {
        if (battle is not { BattleState: BattlePhase.StateWaitingSandboxTurnBegin, IsFinished: false,
                BattleGuid: > 0, NativeBattleIndex: null, ViewerBattleSlot: int slot,
                ViewerTurn: { CurrentTurn: >= 0, CanAcknowledgeResultNow: not true },
                Report: { Available: true, SimulationBattleState: BattlePhase.StateWaitingSandboxTurnBegin } report } ||
            view?.Meta is not { BridgeVersion: "0.6.20", IsAlive: true, WorldSeed: null,
                Turn: > 0, SandboxFrame: >= 0, SeatObservationSequence: > 0, EmpireIndex: >= 0 } m ||
            m.EmpireIndex >= m.NumberOfMajorEmpires || m.CapturedAtUtc == default ||
            string.IsNullOrWhiteSpace(m.GameId) || string.IsNullOrWhiteSpace(m.LoadId) ||
            view.UnavailableSections is not { Count: 0 } || view.Military?.ActiveBattles is not {} rows ||
            slot < 0 || slot >= rows.Count || !ReferenceEquals(rows[slot], battle) ||
            rows.Count(x => x?.ViewerBattleSlot == slot) != 1 ||
            !ReferenceEquals(TacticalRules.Find(view, battle.BattleGuid), battle) ||
            !DeploymentEndChecks.OwnParticipant(battle, m.EmpireIndex) ||
            !BattlePhase.ReportRoundMatches(battle.BattleState, report.SimulationBattleState, report.RoundCount, battle.CurrentRound))
            return false;

        // A conflicting native reminder, even if stale, is not evidence of a free turn.
        if (m.MandatoryTurnBlockers == null || m.MandatoryTurnBlockers.Any(x => x == null ||
            x.Category == "ActiveBattle" && (!ulong.TryParse(x.ReferenceId, NumberStyles.None, CultureInfo.InvariantCulture,
                out ulong id) || id == 0 || id == battle.BattleGuid))) return false;

        return !MandatoryDecisionService.BattleRequiresViewerCommandNow(view, battle) &&
            !EnginePanelInspector.EvaluateLiveBattleDecision(battle, m.EmpireIndex, true).CanIssueAnyCommand();
    }
}
