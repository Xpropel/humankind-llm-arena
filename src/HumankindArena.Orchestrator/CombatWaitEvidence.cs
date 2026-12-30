using System.Text.Json;
using System.Text.Json.Nodes;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator;

// A copy of the operator's existing register at the time it was read.
// No individual empire, battle or model data enter this record.
public sealed record CombatWaitEvidence(int Turn,int BarrierFrame,bool HookBound,bool Enabled,
    long Checks,long WaitPasses,long Windows,long Released,long ReadFailures,long ObservedForcedReleases,
    bool? WaitingAtLastCheck,int? LastCheckedTurn)
{
    internal static CombatWaitEvidence? Capture(GameOverviewDto view,TurnBarrierStatusDto? state)
    {
        if (state?.ManualBattleWait is not {} w || state.Config?.RequireManualBattles!=true ||
            !view.IsInGame || string.IsNullOrWhiteSpace(view.GameId) || view.GameId!=state.GameId ||
            string.IsNullOrWhiteSpace(view.LoadId) || view.LoadId!=state.LoadId ||
            view.Turn is not >=0 || state.Turn!=view.Turn || view.SandboxFrame is not >=0 ||
            state.SandboxFrame is not >=0 || state.SandboxFrame<view.SandboxFrame ||
            w.LastCheckedTurn>view.Turn)return null;
        // Preserve failure counts and an unbound hook exactly like successful reads.
        return new(view.Turn.Value,state.SandboxFrame.Value,w.HookBound,w.Enabled,w.Checks,w.WaitPasses,
            w.Windows,w.Released,w.ReadFailures,w.ObservedForcedReleases,w.WaitingAtLastCheck,w.LastCheckedTurn);
    }

    internal static byte[] AppendHeldResult(byte[] observation,GameOverviewDto game,TurnBarrierStatusDto? state)
    {
        if (Capture(game,state) is not {} sample)return observation;
        var report=JsonNode.Parse(observation)!.AsObject();
        report["HeldResultWait"]=JsonSerializer.SerializeToNode(sample);
        return JsonSerializer.SerializeToUtf8Bytes(report);
    }
}

public sealed partial class MatchTelemetryRecorder
{
    private (string Game,string Load,int? Frame,CombatWaitEvidence Sample)? readyWait;

    internal void ObserveReadyWait(GameOverviewDto frame,TurnBarrierStatusDto state)
    {
        var sample=CombatWaitEvidence.Capture(frame,state);
        lock (_fileLock)
            readyWait=sample==null ? null : (frame.GameId,frame.LoadId,frame.SandboxFrame,sample);
    }

    // Consume once. The readiness barrier may be newer than BeforeRelease.
    // Never label this sample as the following turn's or the final scoreboard's.
    private CombatWaitEvidence? TakeReadyWait(GameOverviewDto opening,TurnObservation? before,TurnObservation? next)
    {
        lock (_fileLock)
        {
            var recorded=readyWait;
            readyWait=null;
            if (recorded is not {} value || before==null || value.Frame!=before.Frame ||
                value.Sample.Turn!=before.Turn || opening.GameId!=value.Game || opening.LoadId!=value.Load ||
                next!=null && value.Sample.BarrierFrame>next.Frame)return null;
            return value.Sample;
        }
    }
}
