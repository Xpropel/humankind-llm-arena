using System.Text.Json;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator;

// Store the same set of seat-filtered observations at both ends of an experiment,
// including native opponents. Never use these combined files as model input.
internal static class ScenarioOutcome
{
    internal static bool AtBoundary(SessionStatusDto? s,ArenaMatchRunner.Handoff prep,int stop,bool result) =>
        s is {PreparationState:"Held",LoadingScreenVisible:false} && s.PreparationId==prep.Id &&
        s.PreparationTurn==prep.Turn && s.PreparationStopTurn==stop && stop>prep.Turn &&
        s.PreparationResultHeld==result;

    internal static void Publish(string run,ArenaMatchRunner.Handoff prep,GameOverviewDto game,
        Dictionary<int,EmpireCompleteHumanView> group,int stop,bool result,TurnBarrierStatusDto? held=null)
    {
        int turn=result?stop:prep.Turn;
        if (!ExperimentFiles.ValidId(prep.Id) || !AtBoundary(game.Session,prep,stop,result) || game.Turn!=turn ||
            !game.IsInGame || game.Spectator?.AllAiAutoPlay!=true || game.CurrentSandboxState!="SandboxState_TurnMain" ||
            !PlayerViewBoundary.SupportsLiveOrders(game.PluginVersion) || game.NumberOfMajorEmpires is <2 or >10 ||
            !PlayerFrameBatch.SameCapture(game,Enumerable.Range(0,game.ReadSeatCount()).ToArray(),group.Values) ||
            group.Any(p=>p.Key!=p.Value.Meta.EmpireIndex || p.Value.Meta.IsAlive && p.Value.UnavailableSections.Count!=0))
            throw new InvalidDataException("Incomplete player group at the requested experiment boundary.");
        foreach (var (index,player) in group)PlayerViewBoundary.Check(player,index,game.GameId,turn);
        string hash=ScenarioPlan.Fingerprint(group);
        if (!result && hash!=prep.Fingerprint)
            throw new InvalidDataException("Opening drifted before recording. No player calls.");
        var report=JsonSerializer.SerializeToUtf8Bytes(new
        {
            Schema=1,Mode=result?"PlayerResult":"PlayerOpening",PreparationId=prep.Id,StartTurn=prep.Turn,
            StopTurn=stop,OpeningDigest=prep.Fingerprint,ObservedDigest=hash,FingerprintVersion=OpeningDecisions.Version,
            game.Turn,game.SandboxFrame,game.LoadId,game.GameId,game.PluginVersion,game.Modules,game.NumberOfMajorEmpires,Build=TrialBuild.Current(game.Modules,new HumankindArena.CliHost.ManualRepository()),
            game.CurrentSandboxState,AllSeatsHeld=true,ArchiveSeatSha256=OpeningArchive.SeatHashes(group),
            Time=DateTimeOffset.UtcNow
        });
        if (result)report=CombatWaitEvidence.AppendHeldResult(report,game,held);
        OpeningArchive.PublishFiles(Path.Combine(run,"scenario"),turn,group,"observation.json",report);
    }

    internal static async Task FinishAsync(string run,BridgeApiClient bridge,ArenaMatchRunner.Handoff prep,
        int stop,int[] seats,GameOverviewDto observed,CancellationToken ct)
    {
        // The first overview of the new turn can still carry the previous turn's
        // ready flags. Wait for the exact next TurnMain with no additional actions.
        for (int i=0;i<40;i++)
        {
            var g=await bridge.GetOverviewAsync(true,ct);
            if (!g.IsInGame || g.GameId!=observed.GameId || g.LoadId!=observed.LoadId ||
                g.Turn!=stop || g.Session?.PreparationId!=prep.Id)
                throw new InvalidDataException("The experiment passed its requested result boundary.");
            if (AtBoundary(g.Session,prep,stop,true) && g.CurrentSandboxState=="SandboxState_TurnMain")
            {
                var (fresh,group)=await PlayerFrameBatch.CaptureAsync(bridge,stop,seats,ct);
                if (fresh.GameId!=g.GameId || fresh.LoadId!=g.LoadId || fresh.Session?.PreparationId!=prep.Id)
                    throw new InvalidDataException("Experiment load changed while obtaining the result.");
                var state=await bridge.GetTurnBarrierStatusAsync(ct);
                if (ScenarioRunner.BarrierMatches(state,fresh,seats) && AtBoundary(fresh.Session,prep,stop,true) &&
                    group.Values.All(v=>!v.Meta.IsAlive || v.UnavailableSections.Count==0))
                {
                    Publish(run,prep,fresh,group,stop,true,state);
                    Console.WriteLine($"[Scenario] Final all-seat observation held at T{stop} F{fresh.SandboxFrame}.");
                    return;
                }
            }
            await Task.Delay(260,ct);
        }
        throw new InvalidDataException("No verified all-seat result. Keep the partial run separate from completed trials.");
    }
}
