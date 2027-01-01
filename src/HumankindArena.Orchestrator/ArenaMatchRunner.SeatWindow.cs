using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator;

public sealed partial class ArenaMatchRunner
{
    internal sealed record SeatOpening(GameOverviewDto Game, Dictionary<int,EmpireCompleteHumanView> Views,
        List<EmpireSummaryDto> Living, TurnBarrierStatusDto? Authority)
    {
        internal string? PauseReason { get; init; }
    }

    private static void CheckRosterClock(GameOverviewDto basis,GameOverviewDto sample,int minimum,
        bool allowFollowing=false)
    {
        if (!sample.IsInGame || string.IsNullOrWhiteSpace(basis.GameId) || sample.GameId!=basis.GameId ||
            string.IsNullOrWhiteSpace(basis.LoadId) || sample.LoadId!=basis.LoadId ||
            sample.NumberOfMajorEmpires!=basis.NumberOfMajorEmpires || sample.PluginVersion!=basis.PluginVersion ||
            sample.ReadFrame()<minimum || sample.ReadTurn()!=basis.ReadTurn() &&
                (!allowFollowing || sample.Turn!=basis.Turn+1L))
            throw new InvalidDataException("Player roster crossed the bound game, load, turn or clock.");
    }

    // Diagnostics name the failed dimension only. Do not echo identifiers,
    // remote text, provider settings or private game data in an exception.
    private static InvalidDataException RegisterError(string field) =>
        new($"Player barrier mismatch ({field}). No new order authorized.");

    private void CheckRegisterPolicy(TurnBarrierStatusDto state,IReadOnlyCollection<int> assigned,int count)
    {
        var policy=state.Config;
        if (!state.BarrierEnabled)throw RegisterError("BarrierEnabled");
        if (policy?.Enabled!=true)throw RegisterError("Config.Enabled");
        if (!policy.HoldTurnUntilLlmReady)throw RegisterError("HoldTurnUntilLlmReady");
        if (!policy.SuppressNativeAiBrainOnLlmEmpires)throw RegisterError("SuppressNativeAiBrainOnLlmEmpires");
        if (policy.AutoDelegateActiveBattlesOnEndTurn)throw RegisterError("AutoDelegateActiveBattlesOnEndTurn");
        if (policy.EnableTacticalBattles!=_config.EnableTacticalBattles)throw RegisterError("EnableTacticalBattles");
        if (policy.RequireManualBattles!=_config.RequireManualBattles)throw RegisterError("RequireManualBattles");
        if (assigned.Count==0 || assigned.Distinct().Count()!=assigned.Count || assigned.Any(i=>i<0 || i>=count) ||
            policy.LlmControlledEmpireIndices==null || !policy.LlmControlledEmpireIndices.Order().SequenceEqual(assigned.Order()))
            throw RegisterError("LlmControlledEmpireIndices");
    }

    // GetStatus cannot supply a scope or a turn when it never acquires the mutex.
    // This exact empty response only permits another read, never a decision.
    private bool BusyRegister(GameOverviewDto basis,TurnBarrierStatusDto state,IReadOnlyCollection<int> assigned)
    {
        if (state.SnapshotReadable!=false)return false;
        CheckRegisterPolicy(state,assigned,basis.ReadSeatCount());
        if (state.SnapshotUnavailableReason!="AiApiMutexBusy")throw RegisterError("SnapshotUnavailableReason");
        if (state.GameId!=null)throw RegisterError("GameId");
        if (state.LoadId!=null)throw RegisterError("LoadId");
        if (state.Turn!=null)throw RegisterError("Turn");
        if (state.SandboxFrame!=null)throw RegisterError("SandboxFrame");
        if (state.ManualBattleWait!=null)throw RegisterError("ManualBattleWait");
        if (state.AllLlmEmpiresReady)throw RegisterError("AllLlmEmpiresReady");
        if (state.Empires is not {Count:0})throw RegisterError("Empires");
        return true;
    }

    private void CheckSeatRegister(GameOverviewDto basis,TurnBarrierStatusDto state,
        IReadOnlyCollection<int> assigned,int minimum)
    {
        int count=basis.ReadSeatCount();
        CheckRegisterPolicy(state,assigned,count);
        if (string.IsNullOrWhiteSpace(basis.GameId) || state.GameId!=basis.GameId)throw RegisterError("GameId");
        if (string.IsNullOrWhiteSpace(basis.LoadId) || state.LoadId!=basis.LoadId)throw RegisterError("LoadId");
        if (state.Turn!=basis.Turn)throw RegisterError("Turn");
        if (state.SandboxFrame is not int frame || frame<minimum)throw RegisterError("SandboxFrame");
        if (state.SnapshotReadable==false || !string.IsNullOrEmpty(state.SnapshotUnavailableReason))
            throw RegisterError("SnapshotReadable/SnapshotUnavailableReason");
        if (!ControlsIntact(state,_config))throw RegisterError("ManualBattleWait");
        if (state.Empires==null || state.Empires.Any(x=>x==null) ||
            !state.Empires.Select(e=>e.EmpireIndex).Order().SequenceEqual(Enumerable.Range(0,count)))
            throw RegisterError("Empires.EmpireIndex");
        if (state.Empires.Any(x=>x.IsLlmControlled!=assigned.Contains(x.EmpireIndex)))
            throw RegisterError("Empires.IsLlmControlled");
    }

    // The controller list remains fixed. Only an ordinary opening can lose a living seat
    // during the automatic move window. Never take over an unselected surviving empire.
    internal async Task<SeatOpening> CaptureSeatOpeningAsync(GameOverviewDto initial,List<int> assigned,
        int[] allSeats,bool handoff,bool recovering,CancellationToken ct,
        Func<GameOverviewDto,Task>? beforePlayerBatch=null)
    {
        int turn=initial.ReadTurn(), floor=initial.ReadFrame();
        RequireCompleteRoster(initial,allSeats.Length);
        if (assigned.Count==0 || assigned.Distinct().Count()!=assigned.Count || assigned.Except(allSeats).Any() ||
            !allSeats.SequenceEqual(Enumerable.Range(0,allSeats.Length)))
            throw new InvalidDataException("Missing or ambiguous opening controllers.");

        var living=initial.MajorEmpires.Where(e=>e.IsAlive && assigned.Contains(e.EmpireIndex))
            .OrderBy(e=>e.EmpireIndex).ToList();
        var original=living.Select(e=>e.EmpireIndex).ToArray();
        if (original.Length==0)return new(initial,new(),living,null);

        var lost=initial.MajorEmpires.Where(e=>!e.IsAlive).Select(e=>e.EmpireIndex).ToHashSet();
        bool pinned=handoff || recovering;
        GameOverviewDto? boundary=null;
        int[] Select(GameOverviewDto frame,bool full)
        {
            CheckRosterClock(initial,frame,floor);
            floor=frame.ReadFrame();
            if (!IsMatchOngoing(frame.EndGameStatus,frame.CurrentSandboxState))
            {
                boundary=frame;
                return [];
            }
            RequireCompleteRoster(frame,allSeats.Length);
            if (frame.WorldWidth!=initial.WorldWidth || frame.WorldHeight!=initial.WorldHeight ||
                frame.WorldWrap!=initial.WorldWrap)throw RegisterError("WorldDimensions");
            if (frame.MajorEmpires.Any(e=>e.IsAlive && lost.Contains(e.EmpireIndex)))
                throw new InvalidDataException("A previously eliminated player reappeared during the opening.");
            lost.UnionWith(frame.MajorEmpires.Where(e=>!e.IsAlive).Select(e=>e.EmpireIndex));
            living=frame.MajorEmpires.Where(e=>e.IsAlive && assigned.Contains(e.EmpireIndex))
                .OrderBy(e=>e.EmpireIndex).ToList();
            if (pinned && living.Count!=original.Length)
                throw new InvalidDataException("Player loss changed the pinned handoff or recovery.");
            return full && handoff ? allSeats : living.Select(e=>e.EmpireIndex).ToArray();
        }

        GameOverviewDto? settled=null;
        await Tools.TurnStartMovementSettler.AwaitTurnStartMovementSettledAsync(_bridge,original,turn,ct,
            f=>{settled=f;return Select(f,false);});
        if (boundary!=null)return new(boundary,new(),new(),null);

        // The completed compact probe is a lower bound, never an input to the model.
        // Optional observer work runs only once, outside both player retry loops.
        if (beforePlayerBatch!=null && !pinned && turn>1 && living.Count>0)
        {
            await beforePlayerBatch(settled ?? throw RegisterError("OpeningBasis"));
            ct.ThrowIfCancellationRequested();
        }

        for (int attempt=0;attempt<3;attempt++)
        {
            if (attempt!=0)await Task.Delay(100,ct);
            var (game,views)=await PlayerFrameBatch.CaptureAsync(_bridge,turn,handoff?allSeats:original,ct,
                requireCompleteLivingViews:Prepared!=null,selectOpeningSeats:f=>Select(f,true));
            if (boundary!=null || living.Count==0)return new(game,new(),new(),null);
            // Keep the original fingerprint and resume checks, including the full
            // handoff roster and the authority read after the handover.
            if (pinned)return new(game,views,living,null);

            var state=await _bridge.GetTurnBarrierStatusAsync(ct);
            if (BusyRegister(game,state,assigned))
            {
                if (attempt==2)throw RegisterError("SnapshotReadable/AiApiMutexBusy after three opening samples");
                continue;
            }
            CheckSeatRegister(game,state,assigned,floor);
            if (state.Empires.All(row=>game.MajorEmpires.Single(e=>e.EmpireIndex==row.EmpireIndex).IsAlive==row.IsAlive)
                && views.Values.All(v=>v.Meta.IsAlive))
                return new(game,views,living,state);

            // The register may be newer. Do not splice a death into the old player
            // batch or admit any decisions until both readings agree.
            floor=state.SandboxFrame!.Value;
        }
        throw new PlayerInputRequiredException(turn,original[0],"Opening Empires.IsAlive and player Meta.IsAlive did not converge.");
    }
}
