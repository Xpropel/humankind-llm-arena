using System.Text.Json;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator;

// Both sources have non-nullable booleans. A missing wire field would
// silently become false, so a negative reading requires explicit typed rows.
internal static class LifeObservation
{
    internal static void RequireExplicit(string raw,string property,int? declaredCount=null)
    {
        static JsonElement Single(JsonElement node,string key)
        {
            if (node.ValueKind==JsonValueKind.Object && node.EnumerateObject()
                .Where(p=>string.Equals(p.Name,key,StringComparison.OrdinalIgnoreCase)).Take(2).ToArray() is [var p])
                return p.Value;
            throw new InvalidDataException("Missing or ambiguous life evidence.");
        }
        using var doc=JsonDocument.Parse(raw);
        if (declaredCount is int expected)
        {
            var value=Single(doc.RootElement,"NumberOfMajorEmpires");
            if (value.ValueKind!=JsonValueKind.Number || !value.TryGetInt32(out int count) || count!=expected)
                throw new InvalidDataException("Invalid declared empire count.");
        }
        var rows=Single(doc.RootElement,property);
        if(rows.ValueKind!=JsonValueKind.Array)throw new InvalidDataException("Missing player roster.");
        var seats=new HashSet<int>();
        foreach(var row in rows.EnumerateArray())
        {
            var id=Single(row,"EmpireIndex");
            if(id.ValueKind!=JsonValueKind.Number || !id.TryGetInt32(out int seat) || seat<0 || !seats.Add(seat) ||
                Single(row,"IsAlive").ValueKind is not (JsonValueKind.True or JsonValueKind.False))
                throw new InvalidDataException("Unverified life evidence.");
        }
    }
}

// No roster, overview or other seat's activity reaches a model session.
internal readonly record struct InputStatus(int? InactiveFrame,bool NextTurn);

public sealed partial class EmpireTurnToolSession
{
    internal Func<TurnMetaAndVictoryState,bool,CancellationToken,Task<InputStatus>>? InspectInput {get;set;}

    internal static bool SeatAtRisk(EmpireCompleteHumanView view,bool late) =>
        late || !view.Meta.IsAlive || view.Meta.IsInBattle==true || view.Meta.IsEliminationCountdownActive==true ||
        view.Meta.IsAtAllOutWar==true || view.Military.ActiveBattles.Any(b=>b?.ViewerTurn?.OwnContenderVerified==true) ||
        view.Military.VisibleForeignArmies.Count>0 && view.Settlements.Count==0 &&
        view.Military.OwnArmies.Count<=1 && view.Military.OwnArmies.All(a=>a.Units?.Count<=1);

    internal async Task<bool> StopBeforeCallAsync(EmpireCompleteHumanView view,EmpireTurnSessionResult result,CancellationToken ct)
    {
        if (InspectInput==null || !SeatAtRisk(view,_ctx.AfterReady))return false;
        var m=view.Meta;
        if(m.EmpireIndex!=_empireIndex || result.EmpireIndex!=_empireIndex || m.Turn!=_turn)
            throw new InvalidDataException("Player call identity changed.");
        InputStatus status;
        try { status=await InspectInput(m,_ctx.AfterReady,ct); }
        catch (Exception ex) when (ArenaMatchRunner.MissingSeatBeforeCall(ex,_replyOnly,_ctx.AfterReady,BeganWakeRound,ct))
        {
            _recorder.NoteUnstartedWake(m);
            throw;
        }
        if (!status.NextTurn && !status.InactiveFrame.HasValue)return false;
        result.InactiveFrame=status.InactiveFrame;
        result.ReplyExpired=status.NextTurn;
        return true;
    }
}

public sealed partial class ArenaMatchRunner
{
    // An in-process tag distinguishes two absent reads from a contradictory
    // seat or load. Do not infer a recoverable pause from exception text.
    private static readonly object SeatReadMissing = new();
    internal static bool MissingSeatBeforeCall(Exception ex,bool wake,bool late,bool began,CancellationToken ct) =>
        wake && !late && !began && !ct.IsCancellationRequested &&
        ex is PlayerInputRequiredException && ex.Data.Contains(SeatReadMissing);
    internal static Exception AbsentSeatRead(int turn,int seat) =>
        new PlayerInputRequiredException(turn,seat) { Data = { [SeatReadMissing]=true } };

    internal static bool ProviderWaitRequired(EmpireTurnSessionResult result) =>
        result.PromptTokens<=0 && !result.CalledEndTurnCleanly && result.VerifiedSucceededActions<=0 &&
        (result.ProviderFailed || result.TotalRounds!=0 || result.InactiveFrame==null);

    // A busy status register is not evidence of death. Retry a missing
    // clock, then restrict the backup observation to this player's own view.
    internal async Task<InputStatus> CheckSeatBeforeCallAsync(TurnMetaAndVictoryState m,bool afterReady,CancellationToken ct)
    {
        var state=await ReadSeatRegisterAsync(m.GameId,m.LoadId,m.SandboxFrame,ct);
        if(state!=null)return CheckSeatBeforeCall(m,state,_config,afterReady);
        var local=await _bridge.GetEmpireHumanViewAsync(m.EmpireIndex,false,true,ct);
        if(local==null && !afterReady)throw AbsentSeatRead(m.Turn,m.EmpireIndex);
        if (local?.Meta is not {} z || z.GameId!=m.GameId || z.LoadId!=m.LoadId ||
            z.EmpireIndex!=m.EmpireIndex || z.SandboxFrame<m.SandboxFrame || z.WorldSeed.HasValue ||
            z.BridgeVersion!=m.BridgeVersion || z.NumberOfMajorEmpires!=m.NumberOfMajorEmpires ||
            z.WorldWidth!=m.WorldWidth || z.WorldHeight!=m.WorldHeight || z.WorldWrap!=m.WorldWrap ||
            local.UnavailableSections?.Contains("Domain1.Meta")!=false)
            throw new PlayerInputRequiredException(m.Turn,m.EmpireIndex);
        if (afterReady && m.Turn<int.MaxValue && z.Turn==m.Turn+1 && z.SandboxFrame>m.SandboxFrame)
            return new(null,true);
        if(z.Turn!=m.Turn)throw new PlayerInputRequiredException(m.Turn,m.EmpireIndex);
        return new(!m.IsAlive ? m.SandboxFrame : !z.IsAlive ? z.SandboxFrame : null,false);
    }

    private async Task<TurnBarrierStatusDto?> ReadSeatRegisterAsync(string game,string load,int frame,CancellationToken ct)
    {
        for(int attempt=0;attempt<3;attempt++)
        {
            if(attempt!=0)await Task.Delay(100*attempt,ct);
            TurnBarrierStatusDto status;
            try {status=await _bridge.GetTurnBarrierStatusAsync(ct);}
            catch(InvalidDataException ex) when(!ct.IsCancellationRequested)
            {
                Console.Error.WriteLine($"[SeatElimination] Retrying barrier read after invalid data ({attempt+1}/3): {ex.Message}");
                continue;
            }
            catch(HttpRequestException ex) when(ex.StatusCode==System.Net.HttpStatusCode.ServiceUnavailable &&
                !ct.IsCancellationRequested)
            {
                Console.Error.WriteLine($"[SeatElimination] Retrying barrier read after HTTP 503 ({attempt+1}/3): {ex.Message}");
                continue;
            }
            if (!string.IsNullOrEmpty(status.GameId) && status.GameId!=game ||
                !string.IsNullOrEmpty(status.LoadId) && status.LoadId!=load)
                throw new InvalidDataException("Active game or load changed.");
            if(status.GameId==game && status.LoadId==load && status.Turn>=0 && status.SandboxFrame>=frame &&
               status.Empires is {Count:>0} && (!_config.RequireManualBattles || status.ManualBattleWait!=null))return status;
        }
        return null;
    }

    internal static InputStatus CheckSeatBeforeCall(TurnMetaAndVictoryState m,TurnBarrierStatusDto state,
        ArenaMatchConfig config,bool afterReady)
    {
        int seat=m.EmpireIndex;
        if (seat<0 || seat>=m.NumberOfMajorEmpires || m.Turn<0 || m.SandboxFrame<0 ||
            string.IsNullOrWhiteSpace(m.GameId) || m.GameId!=state.GameId ||
            string.IsNullOrWhiteSpace(m.LoadId) || m.LoadId!=state.LoadId ||
            state.SandboxFrame is not >=0 || state.SandboxFrame<m.SandboxFrame)
            throw new InvalidDataException("Cannot bind the current seat. No model call.");
        if (afterReady && m.Turn<int.MaxValue && state.Turn==m.Turn+1 && state.SandboxFrame>m.SandboxFrame)
            return new(null,true); // The runner still checks the independent turn boundary.
        if (state.Turn!=m.Turn || !ControlsIntact(state,config) ||
            state.Config.LlmControlledEmpireIndices.Count(i=>i==seat)!=1 ||
            state.Empires.Where(e=>e.EmpireIndex==seat).ToArray() is not [{IsLlmControlled:true} row])
            throw new InvalidDataException("Seat authority unavailable. No model call.");
        return new(!m.IsAlive ? m.SandboxFrame : !row.IsAlive ? state.SandboxFrame : null,false);
    }

    private static bool ControlsIntact(TurnBarrierStatusDto state,ArenaMatchConfig config) =>
        state is {BarrierEnabled:true,Config.Enabled:true,Config.HoldTurnUntilLlmReady:true,
            Config.SuppressNativeAiBrainOnLlmEmpires:true,Config.AutoDelegateActiveBattlesOnEndTurn:false} &&
        state.Config.EnableTacticalBattles==config.EnableTacticalBattles &&
        state.Config.RequireManualBattles==config.RequireManualBattles &&
        (!config.RequireManualBattles || PlayerControlAudit.CurrentManualControl(state));

    internal static void RequireCompleteRoster(GameOverviewDto frame,int count)
    {
        if (!frame.IsInGame || count<=0 || frame.NumberOfMajorEmpires!=count ||
            frame.MajorEmpires?.Count!=count || frame.MajorEmpires.Any(e=>e==null) ||
            !frame.MajorEmpires.Select(e=>e.EmpireIndex).Order().SequenceEqual(Enumerable.Range(0,count)))
            throw new InvalidDataException("Incomplete or changed major empire roster. Cannot determine the active players.");
    }

    // A capped selection keeps its original IDs. A surviving native seat must
    // never replace a lost controller or prevent a valid end of player control.
    private async Task VerifyNoLiveControllersAsync(GameOverviewDto frame,List<int> controllers,CancellationToken ct)
    {
        var state=await ReadSeatRegisterAsync(frame.GameId,frame.LoadId,frame.ReadFrame(),ct);
        if (state==null || !ControlsIntact(state,_config) || state.SnapshotReadable==false ||
            !string.IsNullOrEmpty(state.SnapshotUnavailableReason) ||
            state.Config.LlmControlledEmpireIndices==null || controllers.Count==0 ||
            (_config.PlayerSeats is { } requested
                ? controllers.Except(requested).Any() || frame.MajorEmpires.Any(e=>e.IsAlive && requested.Contains(e.EmpireIndex))
                : _config.EmpireCount>=frame.MajorEmpires.Count && frame.MajorEmpires.Any(e=>e.IsAlive)) ||
            !state.Config.LlmControlledEmpireIndices.Order().SequenceEqual(controllers.Order()) ||
            state.Empires.Count!=frame.MajorEmpires.Count || state.Empires.Any(e=>e==null) ||
            !state.Empires.Select(e=>e.EmpireIndex).Order().SequenceEqual(Enumerable.Range(0,frame.MajorEmpires.Count)) ||
            state.Empires.Any(e=>e.IsLlmControlled!=controllers.Contains(e.EmpireIndex) ||
                e.IsAlive!=frame.MajorEmpires.Single(m=>m.EmpireIndex==e.EmpireIndex).IsAlive) ||
            controllers.Any(i=>!ConfirmedElimination(frame,state,frame.ReadTurn(),i)))
            throw new InvalidDataException("Cannot confirm loss of every controlled seat in the current turn barrier.");
    }

    // Budget exhaustion or an unavailable response is never a vote.
    // A genuine provider interruption must continue to pause the run.
    internal async Task<HashSet<int>> ResolveMissingEndsAsync(GameOverviewDto opening,
        IReadOnlyList<EmpireTurnSessionResult> incomplete,List<int> controllers,CancellationToken ct)
    {
        var turn=opening.ReadTurn();
        foreach (var r in incomplete)
            if (r.ProviderFailed || r.ReplyExpired || r.CalledEndTurnCleanly || ProviderWaitRequired(r))
                throw new PlayerInputRequiredException(turn, r.EmpireIndex,
                    r.ProviderFailed ? FormatProviderPauseDetail(r)
                    : ProviderWaitRequired(r) ? "Session ended without prompt tokens or confirmed end_turn."
                    : r.ReplyExpired ? "Turn advanced before reply finished."
                    : "Session ended without confirmed end_turn (round/reply budget reached).");
        var game=await _bridge.GetOverviewAsync(true,ct);
        var state=await ReadSeatRegisterAsync(game.GameId,game.LoadId,game.ReadFrame(),ct)
            ?? throw new PlayerInputRequiredException(turn,incomplete[0].EmpireIndex);
        var orderedControllers = controllers.Order().ToArray();
        var living=game.MajorEmpires.Where(e=>e.IsAlive && controllers.Contains(e.EmpireIndex))
            .Select(e=>e.EmpireIndex).Order().ToArray();
        if (living.Length==0 && (orderedControllers.Length==0 ||
            !orderedControllers.All(c=>ConfirmedElimination(game,state,turn,c))))
            throw new PlayerInputRequiredException(turn,incomplete[0].EmpireIndex);
        var exempted=new HashSet<int>();
        foreach(var result in incomplete)
        {
            int seat=result.EmpireIndex;
            if (!opening.IsInGame || opening.GameId!=game.GameId || opening.LoadId!=game.LoadId ||
                opening.NumberOfMajorEmpires!=game.NumberOfMajorEmpires ||
                opening.MajorEmpires.Count(s=>s.EmpireIndex==seat && s.IsAlive)!=1 ||
                game.ReadFrame()<=opening.ReadFrame() || result.InactiveFrame>game.SandboxFrame ||
                !ConfirmedElimination(game,state,turn,seat) || !ControlsIntact(state,_config) ||
                !TrialReplies.RosterMatches(game,state,_config,orderedControllers,living) ||
                !exempted.Add(seat))
                throw new PlayerInputRequiredException(turn,seat);
        }
        return exempted;
    }

    internal static bool LifeChangedAtRelease(GameOverviewDto view,TurnBarrierStatusDto state,int seat) =>
        view.MajorEmpires.Any(e=>e.EmpireIndex==seat && e.IsAlive) &&
        state.Empires.Any(e=>e.EmpireIndex==seat && !e.IsAlive);

    // Revalidate a lost seat against the exact BeforeRelease observation,
    // including players who had already made their final choice when they died.
    internal static int[] CheckReleaseRoster(GameOverviewDto frame,TurnBarrierStatusDto state,int[] seats,
        IReadOnlySet<int>? withdrawn,ArenaMatchConfig config)
    {
        int[] dead=seats.Where(i=>withdrawn?.Contains(i)==true ||
            frame.MajorEmpires.Any(e=>e.EmpireIndex==i && !e.IsAlive) ||
            state.Empires.Any(e=>e.EmpireIndex==i && !e.IsAlive)).ToArray();
        if (dead.Length==0 && withdrawn is not {Count:>0})return dead;
        if (!ControlsIntact(state,config) || withdrawn?.Except(seats).Any()==true ||
            dead.Any(i=>!ConfirmedElimination(frame,state,frame.ReadTurn(),i)))
            throw new InvalidDataException("Player loss not confirmed before release. No ready orders submitted.");
        return dead;
    }
}

public sealed partial class MatchTelemetryRecorder
{
    internal void RecordEliminations(GameOverviewDto frame,TurnBarrierStatusDto state,int[] seats)
    {
        var observed=new {Schema=1,Mode="EliminatedBeforeRelease",RunId,frame.GameId,frame.LoadId,frame.Turn,
            OverviewFrame=frame.SandboxFrame,BarrierFrame=state.SandboxFrame,
            Seats=seats.Order().Select(i=>new {Seat=i,
                OverviewAlive=frame.MajorEmpires.Single(e=>e.EmpireIndex==i).IsAlive,
                ControlAlive=state.Empires.Single(e=>e.EmpireIndex==i).IsAlive,
                Controlled=state.Empires.Single(e=>e.EmpireIndex==i).IsLlmControlled}).ToArray()};
        lock (_fileLock)
        {
            if (_manifest.GameId!=frame.GameId || _manifest.LastLoadId!=frame.LoadId)
                throw new InvalidDataException("Elimination outside this recording.");
            File.AppendAllText(Path.Combine(RunDirectory,"operator_eliminations.jsonl"),
                JsonSerializer.Serialize(observed)+Environment.NewLine);
        }
    }
}
