using System.Text.Json;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

// This command is deliberately absent from the tool catalog. It is a local operator workflow.
internal static class ScenarioRunner
{
    internal const string Local = "http://127.0.0.1:18765";

    internal static async Task<int> RunAsync(string[] args,CancellationToken ct)
    {
        string? spec = null, config = null, handoff = null, archive=null, native=null, resume=null;
        bool validate = false, nativeFinish=false;
        int? play = null;
        var seen = new HashSet<string>();
        for (int i=0;i<args.Length;i++)
        {
            string arg=args[i];
            if (!seen.Add(arg)) throw new ArgumentException("Duplicate option.");
            if (arg=="--validate") {validate=true;continue;}
            if (arg=="--native-finish") {nativeFinish=true;continue;}
            if (++i >= args.Length) throw new ArgumentException("Missing argument.");
            switch (arg)
            {
                case "--spec": spec=args[i];break;
                case "--handoff": handoff=args[i];break;
                case "--resume-trial": resume=args[i];break;
                case "--record-native": native=args[i];break;
                case "--record-opening": archive=args[i];break;
                case "--config": config=args[i];break;
                case "--play-turns" when int.TryParse(args[i],out int n) && n>0: play=n;break;
                default: throw new ArgumentException("Unknown scenario argument or invalid turn count.");
            }
        }
        if ((spec==null)==(handoff==null) || config==null && (play.HasValue || handoff!=null) || validate && config!=null)
            throw new ArgumentException("Use --spec plan.json [--validate] or (--spec plan.json | --handoff report.operator.json) --config profile.json [--play-turns N].");
        if (resume!=null && (handoff==null || config==null || string.IsNullOrWhiteSpace(resume)))
            throw new ArgumentException("A reply-only continuation needs --handoff, --config and --resume-trial.");
        if (native!=null)
        {
            NativeJourney.Check(native);
            if (handoff!=null || archive!=null && Path.GetFullPath(native).TrimEnd(Path.DirectorySeparatorChar)
                .Equals(Path.GetFullPath(archive).TrimEnd(Path.DirectorySeparatorChar),StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException("Use --spec and separate folders for the native recording and opening archive.");
        }
        if (archive!=null && handoff!=null)
            throw new ArgumentException("Only --spec can record a new opening.");
        using var doc=ScenarioPlan.Read(handoff??spec!);
        var branch=handoff!=null?PreparedBranch.FromReport(doc.RootElement):null;
        var plan=branch?.Plan ?? doc.RootElement.Deserialize<ScenarioPlan>(ScenarioPlan.Options)
            ?? throw new InvalidDataException("No plan supplied.");
        plan.Validate();
        PreparationOrder.ValidateFieldChoices(plan,playerRun:config!=null || handoff!=null);
        if (nativeFinish && (native==null || config!=null || archive!=null || handoff!=null ||
            !NativeJourney.CanObserveFinish(plan)))
            throw new InvalidDataException("Native finish requires a pure operator recording, an explicit stop turn and no player inputs.");
        if (archive!=null) OpeningArchive.Check(archive,plan.TargetTurn);
        if (validate)
        {
            ScenarioSave.Import(plan,spec!,validateOnly:true);
            Console.WriteLine($"Scenario valid. Target T{plan.TargetTurn} for {plan.SeatCount} seats. No game or provider contacted.");
            return 0;
        }
        ArenaMatchConfig? cfg = config != null ? ArenaMatchConfig.LoadFromFile(config) : null;
        if (cfg?.ResumeOnOfficialDeepSeek==true && resume==null)
            throw new InvalidDataException("An outage fallback requires --handoff and --resume-trial.");
        if (cfg != null)
        {
            if (plan.Players is { } settings)
            {
                if (cfg.PlayerSeats!=null && !settings.Seats.Order().SequenceEqual(cfg.PlayerSeats.Order()))
                    throw new InvalidDataException("Resolve conflicting Players.Seats and PlayerSeats before launch.");
                cfg.PlayerSeats=settings.Seats;
                cfg.RequireManualBattles|=settings.ManualBattles;
                play??=settings.Turns;
            }
            if (play is not >0) throw new InvalidDataException("Supply --play-turns N or a Players block in the plan.");
            if (!string.Equals(cfg.BridgeBaseUrl.TrimEnd('/'),Local,StringComparison.OrdinalIgnoreCase) ||
                cfg.PlayerSeats is { } seats && (seats.Length==0 || seats.Distinct().Count()!=seats.Length ||
                    seats.Any(s=>s<0 || s>=plan.SeatCount)))
                throw new InvalidOperationException("Check local bridge and player seat selection.");
            var requested = cfg.PlayerSeats ?? Enumerable.Range(0,plan.SeatCount).ToArray();
            if (cfg.MissingPlayerCredential(requested))
                throw new InvalidDataException("A selected player has no API credential.");
            cfg.MaxTurns = checked(plan.TargetTurn+play!.Value)-1;
            cfg.EmpireCount=plan.SeatCount;
            cfg.RequireModelDecisions=true;
            cfg.EnableTacticalBattles=true;
            cfg.AutoSaveEveryNTurns=0; // preserve the human's quick save in experiment mode
            if (plan.NewGame!=null) cfg.NewGameOptions = plan.NewGame;
            RecordingSpace.Require(resume ?? cfg.RunsOutputDirectory);
        }
        using var bridge = new BridgeApiClient(Local);
        var health=await bridge.TryGetHealthAsync(ct);
        if (health?.PluginVersion!=ArenaRelease.Current)
            throw new InvalidOperationException($"Expected live protocol {ArenaRelease.Current}. No changes made.");
        TrialBuild.Require(health.Modules);
        if (branch!=null)
        {
            branch.RequireBuild(health?.Modules);
            if (health?.IsInGame!=true || !PlayerViewBoundary.SupportsLiveOrders(health.PluginVersion))
                throw new InvalidOperationException("The prepared game is no longer active.");
            if (resume!=null)
            {
                // The same claim cannot be continued by two CLI processes. Keep
                // the original result stop and report, including their exact load.
                using var lease=new FileStream(Path.Combine(resume,"reply.lock"),FileMode.OpenOrCreate,
                    FileAccess.ReadWrite,FileShare.None);
                var live=await bridge.GetOverviewAsync(true,ct);
                bridge.BindLiveMatch(live);
                var replies=TrialReplies.LoadPaused(resume,branch,live,await bridge.GetTurnBarrierStatusAsync(ct),cfg!);
                using var llm=new OpenAiStreamingClient();
                var runner=new ArenaMatchRunner(cfg!,bridge,llm,new ManualRepository())
                {
                    Prepared=new ArenaMatchRunner.Handoff(branch.Id,branch.Turn,branch.Digest),Replies=replies
                };
                string run=await runner.RunMatchAsync(30,true,ct,resumeRunDirectory:resume);
                var manifest=JsonSerializer.Deserialize<MatchManifestRecord>(ManifestFile.ReadText(Path.Combine(run,"match_manifest.json")));
                return manifest?.Status=="Completed"?0:2;
            }
            var held=await branch.VerifyAsync(bridge,ct);
            return await StartPlayersAsync(cfg!,bridge,held,branch.Id,branch.Digest,ct);
        }
        if (health?.CanQuitFromMenu != true || health.IsInGame || !PlayerViewBoundary.SupportsLiveOrders(health.PluginVersion))
            throw new InvalidOperationException("Start the matching bridge at its idle menu. No active match was closed.");
        string id = Guid.NewGuid().ToString("N");
        string path = ExperimentFiles.PathFor(id);
        string report = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(spec!))!,
            Path.GetFileNameWithoutExtension(spec)+"."+id+".operator.json");
        string stage="Source";
        var started=DateTimeOffset.UtcNow;
        GameOverviewDto current;
        string digest;
        try
        {
            (current,digest)=await PrepareAsync(bridge,plan,spec!,id,path,report,archive,native,value=>stage=value,ct,nativeFinish,
                archive!=null && native==null && handoff==null && cfg==null && play==null && resume==null);
        }
        catch (Exception error)
        {
            // This boundary precedes all provider initialization. Never serialize a
            // profile, provider response, prompt or exception string into the journal.
            SaveFailure(report,id,plan,started,stage,error);
            throw;
        }
        if (cfg == null)
        {
            if (nativeFinish)
            {
                if (string.IsNullOrEmpty(digest))
                {
                    Console.WriteLine("The engine published its final standings. Native recording only.");
                    return 0;
                }
                Console.WriteLine("Safety turn reached before game over. The held game has no winner record.");
                return 2;
            }
            Console.WriteLine("Prepared. Barrier retained. No model was called.");
            return 0;
        }
        return await StartPlayersAsync(cfg,bridge,current,id,digest,ct);
    }

    internal sealed class AbortedStart : Exception
    {
        internal AbortedStart() : base("The native save closed before a world was bound. No player calls.") {}
    }

    internal static void SaveFailure(string report,string id,ScenarioPlan plan,DateTimeOffset started,string stage,Exception error)
    {
        if (File.Exists(report))return; // Full condition report already written.
        string reason=error switch
        {
            AbortedStart=>"NativeStartAborted",
            OperationCanceledException=>"Cancelled",
            TimeoutException=>"TimedOut",
            HttpRequestException=>"LocalBridgeUnavailable",
            InvalidDataException=>"ConditionsOrInputInvalid",
            IOException=>"SaveOrFileUnavailable",
            _=>"PreparationIncomplete"
        };
        try
        {
            using var file=new FileStream(report,FileMode.CreateNew,FileAccess.Write,FileShare.None);
            JsonSerializer.Serialize(file,new
            {
                Schema=2,PreparationId=id,Started=started,Created=DateTimeOffset.UtcNow,Plan=plan,
                FailedStage=stage,ConditionsMet=false,Failures=new[]{reason},ModelCalls=0,Seats=Array.Empty<object>()
            },ScenarioPlan.Options);
            Console.Error.WriteLine($"Unsuccessful operator attempt recorded at {report} ({stage}, {reason}).");
        }
        catch (IOException) {Console.Error.WriteLine("The operator report could not be created. Check the plan folder.");}
        catch (UnauthorizedAccessException) {Console.Error.WriteLine("The plan folder is not writable.");}
    }

    private static async Task<(GameOverviewDto Current,string Digest)> PrepareAsync(BridgeApiClient bridge,ScenarioPlan plan,
        string spec,string id,string path,string report,string? archive,string? native,Action<string> stage,CancellationToken ct,bool nativeFinish,bool operatorRecording)
    {
        bool imported=ScenarioSave.Import(plan,spec!);
        var catalog = await bridge.ListSavesAsync(ct);
        if (plan.NewGame == null && catalog.Count(d=>d.Title==plan.SourceTitle && d.Turn==plan.SourceTurn)!=1)
            throw new InvalidDataException("The exact source title and turn must exist once in the game's save list.");
        if (plan.CheckpointTitle != null && catalog.Any(d=>plan.CheckpointTitle.Equals(d.Title,StringComparison.OrdinalIgnoreCase)))
            throw new IOException("Checkpoint title in use. No save overwritten.");
        stage("Setup");
        var recording=native==null?null:new NativeJourney(native,NativeJourney.ActiveSaves(),plan,id);
        var setup = plan.Setup(id,DateTime.UtcNow.Ticks);
        Directory.CreateDirectory(ExperimentFiles.DirectoryPath);
        using (var output = new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.None))
            JsonSerializer.Serialize(output,setup);
        GameOverviewDto frame;
        try
        {
            stage("Start");
            SessionActionResponseDto start;
            if (plan.NewGame == null)
                start = await bridge.LoadSaveAsync(new SessionLoadSaveRequest
                {
                    Latest=false,Title=plan.SourceTitle,ExpectedTurn=plan.SourceTurn,
                    RequireIdleMenu=true,EnableAllAi=true,LocalSetupId=id
                },ct);
            else
            {
                var request = JsonSerializer.Deserialize<SessionNewGameRequest>(JsonSerializer.Serialize(plan.NewGame))!;
                request.LocalSetupId=id;
                request.RequireIdleMenu=true;
                await LobbyChoicesValidator.RequireValidAsync(bridge,request,ct);
                start=await bridge.StartNewGameAsync(request,ct);
            }
            if (!start.Accepted) throw new InvalidOperationException(start.Message);
            stage("NativeOrBeforeHandoff");
            frame = await WaitForHoldAsync(bridge,plan,id,recording,ct,nativeFinish);
            if (nativeFinish && recording!=null &&
                (frame.EndGameStatus=="EndGame" || frame.CurrentSandboxState=="SandboxState_GameOver"))
            {
                stage("NativeResult");
                await recording.PublishNativeEndAsync(frame,bridge,report,ct);
                return (frame,"");
            }
        }
        catch
        {
            try {recording?.Finish(false);}catch(IOException){Console.WriteLine("Incomplete recording. Review the operator archive.");}
            throw;
        }
        finally { File.Delete(path); }
        recording?.Finish(true);

        stage("Capture");
        bridge.BindLiveMatch(frame);
        bridge.BindPlayerTurn(frame.ReadTurn());
        int[] indices=Enumerable.Range(0,plan.SeatCount).ToArray();
        var lastBarrier=await GetVerifiedBarrierWithTransientRetryAsync(bridge,frame,indices,ct);
        RequireBarrier(lastBarrier,frame,indices);
        await TurnStartMovementSettler.AwaitTurnStartMovementSettledAsync(bridge,indices,frame.ReadTurn(),ct);
        var (firstFrame,initial)=await PlayerFrameBatch.CaptureAsync(bridge,plan.TargetTurn,indices,ct);
        string beforeSetup=ScenarioPlan.Fingerprint(initial);
        var witness=OperatorSiegeAudit.ForRecording(operatorRecording,id,plan,firstFrame);
        if (plan.AtHandoff.Count>0)
        {
            stage("OpeningOrders");
            RequireBarrier(await GetVerifiedBarrierWithTransientRetryAsync(bridge,firstFrame,indices,ct),firstFrame,indices);
            if (plan.Check(initial,beforeOrders:true).Any())
                throw new InvalidDataException("Initial balances or seats did not match. No operator orders submitted.");
            using var local=witness?.Open();
            await PreparationOrder.ExecuteAsync(local??bridge,plan,id,firstFrame,ct,finalTurn:true);
            (firstFrame,initial)=await PlayerFrameBatch.CaptureAsync(bridge,plan.TargetTurn,indices,ct);
        }
        stage("Stabilization");
        var current=firstFrame;
        var final=initial;
        string digest = ScenarioPlan.Fingerprint(initial);
        bool automatic=InAutomaticBattlePhase(initial);
        int consecutive=automatic ? 0 : 1;
        var observations=new[]{new {firstFrame.SandboxFrame,Fingerprint=digest,Automatic=automatic}}.ToList();
        var stableWatch=System.Diagnostics.Stopwatch.StartNew();
        // Loading a save can resume animations, automatic travel and existing encounters.
        // The guard is held throughout. Never search past a failed *stable* requirement.
        while (consecutive<3 && stableWatch.Elapsed<TimeSpan.FromSeconds(Math.Min(60,plan.TimeoutSeconds)))
        {
            await Task.Delay(400,ct);
            var (snapshot,group)=await PlayerFrameBatch.CaptureAsync(bridge,plan.TargetTurn,indices,ct);
            lastBarrier=await GetVerifiedBarrierWithTransientRetryAsync(bridge,snapshot,indices,ct);
            RequireBarrier(lastBarrier,snapshot,indices);
            if (snapshot.Session?.PreparationId!=id || snapshot.Session.PreparationState!="Held" ||
                snapshot.CurrentSandboxState!="SandboxState_TurnMain" || snapshot.SandboxFrame<current.SandboxFrame)
                throw new InvalidDataException("Scenario changed while waiting for a stable starting position.");
            string observed=ScenarioPlan.Fingerprint(group);
            automatic=InAutomaticBattlePhase(group);
            observations.Add(new {snapshot.SandboxFrame,Fingerprint=observed,Automatic=automatic});
            consecutive=automatic ? 0 : observed==digest ? consecutive+1 : 1;
            current=snapshot;final=group;digest=observed;
        }
        var failures=plan.Check(final).Distinct().ToList();
        if (consecutive<3)failures.Add(automatic ? "A participant battle is still transitioning." : "Starting conditions did not stabilize.");
        if (failures.Count==0 && plan.CheckpointTitle != null)
        {
            stage("SaveCheckpoint");
            await SaveAsync(bridge,plan.CheckpointTitle,current,ct);
            var (saved,after)=await PlayerFrameBatch.CaptureAsync(bridge,plan.TargetTurn,indices,ct);
            RequireBarrier(await GetVerifiedBarrierWithTransientRetryAsync(bridge,saved,indices,ct),saved,indices);
            if (ScenarioPlan.Fingerprint(after)!=digest)
                throw new InvalidDataException("Conditions changed while saving. No player calls.");
        }
        stage("Verification");
        var build=TrialBuild.Require(current.Modules);
        if (!TrialBuild.SameGame(frame.Modules,current.Modules) || frame.PluginVersion!=current.PluginVersion)
            throw new InvalidDataException("The loaded game modules changed during preparation.");
        var data=JsonSerializer.SerializeToUtf8Bytes(new
            {
                Schema=2,FingerprintVersion=OpeningDecisions.Version,ImportedNewFile=imported,PreparationId=id,Created=DateTimeOffset.UtcNow,Plan=plan,BeforeTargetOrders=beforeSetup,frame.GameId,frame.LoadId,frame.PluginVersion,frame.Modules,Build=build,
                DistinctCaptureFrames=observations.Select(s=>s.SandboxFrame).Distinct().Count(),
                frame.Turn,StartFrame=firstFrame.SandboxFrame,EndFrame=current.SandboxFrame,Fingerprint=digest,
                ConditionsMet=failures.Count==0,Failures=failures,Captures=observations,Seats=ScenarioPlan.Describe(final),
                ArchiveSeatSha256=archive!=null && failures.Count==0 ? OpeningArchive.SeatHashes(final) : null,
                FirstPlayableTurnProof=(plan.NewGame!=null && plan.TargetTurn==1 || lastBarrier.PreArmProof!=null)
                    ? FirstPlayableTurnProofBuilder.Build(current,lastBarrier,final,indices,id)
                    : null
            },ScenarioPlan.Options);
        if (archive!=null && failures.Count==0)
        {
            if (witness!=null)data=witness.Attach(data,final);
            stage("RecordOpening");
            OpeningArchive.Publish(archive,current,final,id,digest,data);
        }
        using (var file=new FileStream(report,FileMode.CreateNew,FileAccess.Write,FileShare.None))
            file.Write(data);
        Console.WriteLine($"Operator report {report}");
        Console.WriteLine($"T{frame.Turn} held. Fingerprint {digest}");
        if (failures.Count!=0)
            throw new InvalidDataException("No player calls. This branch remains held. Check " + string.Join(", ",failures));
        return (current,digest);
    }

    private static async Task<int> StartPlayersAsync(ArenaMatchConfig cfg,BridgeApiClient bridge,GameOverviewDto current,
        string id,string digest,CancellationToken ct)
    {
        var living = cfg.SelectPlayerSeats(current);
        if (living.Count==0 || cfg.PlayerSeats!=null && living.Count!=cfg.PlayerSeats.Length)
            throw new InvalidDataException("A requested player seat is no longer alive.");
        // Scenario preparation can take time. Protect the one-use handoff.
        RecordingSpace.Require(cfg.RunsOutputDirectory);
        PreparedBranch.Claim(id,current,cfg.MaxTurns);
        using var llm = new OpenAiStreamingClient();
        var runner=new ArenaMatchRunner(cfg,bridge,llm,new ManualRepository())
        {
            Prepared=new ArenaMatchRunner.Handoff(id,current.ReadTurn(),digest)
        };
        string run=await runner.RunMatchAsync(30,true,ct);
        var manifest=JsonSerializer.Deserialize<MatchManifestRecord>(ManifestFile.ReadText(Path.Combine(run,"match_manifest.json")));
        return manifest?.Status=="Completed"?0:2;
    }

    // A save can resume the engine's acknowledgement animation. Several fresh captures of
    // that exact simulation frame do not prove that the next actor has already been selected.
    // A human decision (including waiting for the next world turn) must never be auto-played.
    internal static bool InAutomaticBattlePhase(IReadOnlyDictionary<int,EmpireCompleteHumanView> seats) =>
        seats.Any(p=>p.Value.Military.ActiveBattles.Any(b=>!b.IsFinished && b.ViewerTurn?.EmpireIndex==p.Key &&
            TacticalGuard.Participant(b,p.Key) && (BattleActionPolicy.IsPresentationTransition(b) ||
             b.BattleState is BattleActionPolicy.StateInitialized or BattleActionPolicy.StateStart or
                BattleActionPolicy.StateInstantResolve or
                BattleActionPolicy.StateWaitingStrike ||
             b.BattleState==BattleActionPolicy.StateContenderRound &&
                b.EmpirePlayingIndex >= p.Value.Meta.NumberOfMajorEmpires && p.Value.Meta.NumberOfMajorEmpires>0)));

    internal const int MaxTransientBarrierRetries = 16;
    internal const int TransientBarrierRetryDelayMs = 250;

    internal static void RequireBarrier(TurnBarrierStatusDto? state,GameOverviewDto? frame,int[]? indices)
    {
        var (ok,code,detail)=EvaluateBarrier(state,frame,indices);
        if (ok)return;
        string stateTurn=state?.Turn.HasValue==true?state.Turn.Value.ToString():"null";
        string frameTurn=frame?.Turn.HasValue==true?frame.Turn.Value.ToString():"null";
        string stateFrame=state?.SandboxFrame.HasValue==true?state.SandboxFrame.Value.ToString():"null";
        string frameFrame=frame?.SandboxFrame.HasValue==true?frame.SandboxFrame.Value.ToString():"null";
        throw new InvalidOperationException(
            $"Cannot verify the unplayed starting turn. No player calls. " +
            $"[BarrierPredicate={code} GameId={state?.GameId ?? "null"}/{frame?.GameId ?? "null"} " +
            $"LoadId={state?.LoadId ?? "null"}/{frame?.LoadId ?? "null"} " +
            $"Turn={stateTurn}/{frameTurn} Frame={stateFrame}/{frameFrame} Seat={detail}]");
    }

    internal static bool BarrierMatches(TurnBarrierStatusDto? state,GameOverviewDto? frame,int[]? indices) =>
        EvaluateBarrier(state,frame,indices).Ok;

    internal static (bool Ok,string Code,string Detail) EvaluateBarrier(TurnBarrierStatusDto? state,GameOverviewDto? frame,int[]? indices)
    {
        if (frame==null)return (false,"OverviewNull","none");
        if (indices==null || indices.Length==0)return (false,"InvalidExpectedSeats","empty");
        var expectedSeats=new HashSet<int>();
        foreach (int s in indices)
            if (!expectedSeats.Add(s))return (false,"InvalidExpectedSeats",s.ToString());
        if (state==null)return (false,"BarrierNull","none");
        if (state.SnapshotReadable==false)
            return (false,"SnapshotUnavailable",string.IsNullOrEmpty(state.SnapshotUnavailableReason)?"unknown":state.SnapshotUnavailableReason);
        if (state.Config==null)return (false,"ConfigNull","none");
        if (!state.BarrierEnabled)return (false,"BarrierDisabled","none");
        if (!state.Config.Enabled)return (false,"ConfigDisabled","none");
        if (!state.Config.HoldTurnUntilLlmReady)return (false,"HoldTurnDisabled","none");
        if (!state.Config.SuppressNativeAiBrainOnLlmEmpires)return (false,"NativeAiSuppressionDisabled","none");
        if (!state.Config.EnableTacticalBattles)return (false,"TacticalBattlesDisabled","none");
        if (state.Config.AutoDelegateActiveBattlesOnEndTurn)return (false,"AutoDelegateEnabled","none");
        // Note: RequireManualBattles may legitimately be false during ScenarioPreparation.HoldScenario
        // and OperatorSiegeWitness (ScenarioPreparation.cs:321, OperatorSiegeWitness.cs:47);
        // player-match manual enforcement happens in ArenaMatchRunner / TrialReplies.cs:207.
        if (string.IsNullOrEmpty(frame.GameId) || string.IsNullOrEmpty(state.GameId))return (false,"GameIdMissing","none");
        if (!string.Equals(state.GameId,frame.GameId,StringComparison.Ordinal))return (false,"GameIdMismatch","none");
        if (string.IsNullOrEmpty(frame.LoadId) || string.IsNullOrEmpty(state.LoadId))return (false,"LoadIdMissing","none");
        if (!string.Equals(state.LoadId,frame.LoadId,StringComparison.Ordinal))return (false,"LoadIdMismatch","none");
        if (!state.Turn.HasValue)return (false,"TurnMissing","none");
        if (!frame.Turn.HasValue || state.Turn.Value!=frame.Turn.Value)return (false,"TurnMismatch","none");
        if (!state.SandboxFrame.HasValue)return (false,"SandboxFrameMissing","none");
        if (!frame.SandboxFrame.HasValue || state.SandboxFrame.Value<frame.SandboxFrame.Value)return (false,"SandboxFrameStale","none");
        if (frame.Spectator?.AllAiAutoPlay!=true)return (false,"AllAiAutoPlayDisabled","none");
        if (frame.NumberOfMajorEmpires!=indices.Length)return (false,"EmpireCountMismatch","none");
        if (state.Config.LlmControlledEmpireIndices==null ||
            state.Config.LlmControlledEmpireIndices.Count!=indices.Length ||
            !state.Config.LlmControlledEmpireIndices.OrderBy(x=>x).SequenceEqual(indices.OrderBy(x=>x)))
            return (false,"AssignedSeatSetMismatch","config");
        if (state.AllLlmEmpiresReady)return (false,"AllEmpiresReady","all");

        if (frame.MajorEmpires==null)return (false,"OverviewEmpiresNull","all");
        var overviewBySeat=new Dictionary<int,EmpireSummaryDto>(frame.MajorEmpires.Count);
        foreach (var row in frame.MajorEmpires)
        {
            if (row==null)return (false,"NullOverviewSeatRow","unknown");
            if (!expectedSeats.Contains(row.EmpireIndex))return (false,"UnexpectedOverviewSeat",row.EmpireIndex.ToString());
            if (!overviewBySeat.TryAdd(row.EmpireIndex,row))return (false,"DuplicateOverviewSeat",row.EmpireIndex.ToString());
        }
        foreach (int seat in indices)
            if (!overviewBySeat.ContainsKey(seat))return (false,"MissingOverviewSeat",seat.ToString());

        if (state.Empires==null)return (false,"BarrierEmpiresNull","all");
        var barrierBySeat=new Dictionary<int,TurnBarrierEmpireStateDto>(state.Empires.Count);
        foreach (var row in state.Empires)
        {
            if (row==null)return (false,"NullBarrierSeatRow","unknown");
            if (!expectedSeats.Contains(row.EmpireIndex))return (false,"UnexpectedBarrierSeat",row.EmpireIndex.ToString());
            if (!barrierBySeat.TryAdd(row.EmpireIndex,row))return (false,"DuplicateBarrierSeat",row.EmpireIndex.ToString());
        }
        foreach (int seat in indices)
        {
            if (!barrierBySeat.TryGetValue(seat,out var b))return (false,"MissingBarrierSeat",seat.ToString());
            var ov=overviewBySeat[seat];
            if (ov.IsAlive!=b.IsAlive)return (false,"SeatAliveMismatch",seat.ToString());
            if (!b.IsAlive)continue;
            if (!b.IsLlmControlled)return (false,"SeatNotLlmControlled",seat.ToString());
            if (ov.IsReady!=false)return (false,"SeatOverviewReady",seat.ToString());
            if (!b.IsEngineReady.HasValue)return (false,"SeatEngineReadyUnknown",seat.ToString());
            if (b.IsEngineReady.Value)return (false,"SeatEngineReady",seat.ToString());
            if (b.HasSubmittedEndTurnForCurrentTurn)return (false,"SeatAlreadySubmitted",seat.ToString());
        }
        return (true,"Ok","none");
    }

    internal static bool IsTransientUnreadableBarrier(TurnBarrierStatusDto? status,GameOverviewDto? frame)
    {
        if (frame==null || !frame.IsInGame || status==null || !status.BarrierEnabled ||
            status.Config==null || !status.Config.Enabled || status.AllLlmEmpiresReady)
            return false;
        if (!string.IsNullOrEmpty(status.GameId) && !string.Equals(status.GameId,frame.GameId,StringComparison.Ordinal))
            return false;
        if (!string.IsNullOrEmpty(status.LoadId) && !string.Equals(status.LoadId,frame.LoadId,StringComparison.Ordinal))
            return false;
        if (status.Empires!=null)
        {
            foreach (var row in status.Empires)
                if (row!=null && (row.HasSubmittedEndTurnForCurrentTurn || row.IsEngineReady==true))
                    return false;
        }
        return status.SnapshotReadable==false || !status.Turn.HasValue || !status.SandboxFrame.HasValue ||
               status.Empires==null || status.Empires.Count==0;
    }

    private static async Task<TurnBarrierStatusDto> GetVerifiedBarrierWithTransientRetryAsync(
        BridgeApiClient bridge,GameOverviewDto frame,int[] indices,CancellationToken ct)
    {
        var status=await bridge.GetTurnBarrierStatusAsync(ct);
        for (int retry=1;retry<=MaxTransientBarrierRetries && IsTransientUnreadableBarrier(status,frame);retry++)
        {
            string reason=string.IsNullOrEmpty(status.SnapshotUnavailableReason)?"unreadable_or_empty":status.SnapshotUnavailableReason;
            Console.Error.WriteLine($"[ScenarioRunner] Transient unreadable barrier ({retry}/{MaxTransientBarrierRetries}, reason={reason}, turn={status.Turn?.ToString() ?? "null"}, frame={status.SandboxFrame?.ToString() ?? "null"}); retrying.");
            await Task.Delay(TransientBarrierRetryDelayMs,ct);
            status=await bridge.GetTurnBarrierStatusAsync(ct);
        }
        return status;
    }

    private static async Task<GameOverviewDto> WaitForHoldAsync(BridgeApiClient bridge,ScenarioPlan plan,string id,NativeJourney? recording,CancellationToken ct,bool nativeFinish)
    {
        var elapsed=System.Diagnostics.Stopwatch.StartNew();
        int printed=-1;
        bool entered=false;
        var completed=new HashSet<int>();
        while (elapsed.Elapsed.TotalSeconds<plan.TimeoutSeconds)
        {
            await Task.Delay(recording==null?800:430,ct);
            var state=await bridge.GetSessionStatusAsync(ct);
            if (state.AbortedPreparationId==id && state.LastSessionAction=="LoadSaveFailed" &&
                state.PreparationState=="Shutdown" && string.IsNullOrEmpty(state.PreparationId))
                throw new AbortedStart();
            if (state.LastSessionAction.EndsWith("Failed",StringComparison.Ordinal))
                throw new InvalidOperationException(state.LastSessionAction+" "+state.LastError);
            if (state.PreparationId!=id)
            {
                if (entered || elapsed.Elapsed.TotalSeconds>100) throw new InvalidDataException("Local preparation was not bound.");
                continue;
            }
            entered=true;
            if (state.PreparationState is not ("AwaitingSandbox" or "RunningNative" or "Held" or "OperatorInput"))
                throw new InvalidOperationException("Preparation stopped. "+state.PreparationState);
            if (!state.SandboxStarted || state.LoadingScreenVisible) continue;
            GameOverviewDto g;
            try {g=await bridge.GetOverviewAsync(recording?.NeedsCapture==true,ct);}
            catch(HttpRequestException ex)
            {
                Console.Error.WriteLine($"[ScenarioRunner] Transient overview poll error: {ex.Message}");
                continue;
            }
            if (!g.IsInGame || g.Turn is not >=0 || g.SandboxFrame is not >=0) continue;
            if (g.Turn != printed && (printed<0 || g.Turn%10==0 || g.Turn==plan.TargetTurn))
            {printed=g.ReadTurn(); Console.WriteLine($"Native preparation T{g.ReadTurn()}/{plan.TargetTurn} {state.PreparationState}");}
            if (nativeFinish && recording!=null && g.Turn<=plan.TargetTurn && g.Session?.PreparationId==id &&
                (g.EndGameStatus=="EndGame" || g.CurrentSandboxState=="SandboxState_GameOver"))return g;
            if (g.Turn>plan.TargetTurn || !ArenaMatchRunner.IsMatchOngoing(g.EndGameStatus,g.CurrentSandboxState))
                throw new InvalidOperationException("Match ended or advanced beyond the requested turn. No player calls.");
            if (recording!=null && g.Session?.PreparationId==id)
                await recording.ObserveAsync(bridge,g,ct);
            if (state.PreparationState is "OperatorInput" or "Held" && state.PreparationTurn==g.Turn &&
                g.CurrentSandboxState=="SandboxState_TurnMain")
            {
                // Right after a native turn the UI still reports the previous turn's ready flags.
                // Fail closed unless the *fresh* overview and the barrier agree for this exact load.
                g=await AwaitReadySnapshotAsync(bridge,g,id,state.PreparationState,plan.SeatCount,ct);
                if (state.PreparationState=="OperatorInput" && completed.Add(g.ReadTurn()))
                    await PreparationOrder.ExecuteAsync(bridge,plan,id,g,ct);
            }
            if (state.PreparationState=="Held" && completed.Count != plan.BeforeHandoff.Select(s=>s.Turn).Distinct().Count())
                throw new InvalidDataException("Missing an operator preparation. No model calls.");
            if (state.PreparationState=="Held" && state.PreparationTurn==plan.TargetTurn &&
                g.Turn==plan.TargetTurn && g.CurrentSandboxState=="SandboxState_TurnMain") return g;
        }
        throw new TimeoutException("No verified preparation at the target turn. Check the local game before another launch.");
    }

    private static async Task<GameOverviewDto> AwaitReadySnapshotAsync(BridgeApiClient bridge,GameOverviewDto held,
        string id,string phase,int count,CancellationToken ct)
    {
        int[] seats=Enumerable.Range(0,count).ToArray();
        for (int attempt=0;attempt<24;attempt++)
        {
            var frame=await bridge.GetOverviewAsync(true,ct);
            if (!frame.IsInGame || frame.Turn!=held.Turn || frame.GameId!=held.GameId || frame.LoadId!=held.LoadId ||
                frame.Session?.PreparationId!=id || frame.Session.PreparationState!=phase ||
                frame.Session.PreparationTurn!=frame.Turn || frame.CurrentSandboxState!="SandboxState_TurnMain")
                throw new InvalidDataException("Prepared game changed before handoff. No orders issued.");
            var status=await bridge.GetTurnBarrierStatusAsync(ct);
            if (!status.BarrierEnabled || (status.Empires!=null && status.Empires.Any(e=>e!=null && e.HasSubmittedEndTurnForCurrentTurn)))
                throw new InvalidDataException("The starting barrier was released or a player already committed.");
            try
            {
                RequireBarrier(status,frame,seats);
                return frame;
            }
            catch(InvalidOperationException ex) when (attempt<23 && (IsTransientUnreadableBarrier(status,frame) || status.Turn<=frame.Turn))
            {
                Console.Error.WriteLine($"[ScenarioRunner] Waiting for barrier sync ({attempt+1}/24): {ex.Message}");
            }
            await Task.Delay(250,ct);
        }
        throw new InvalidDataException("The starting UI did not synchronize with the held turn.");
    }

    internal static async Task SaveAsync(BridgeApiClient bridge,string title,GameOverviewDto game,CancellationToken ct)
    {
        var response = await bridge.SaveCheckpointAsync(title,game,ct);
        if (!response.Accepted) throw new InvalidOperationException(response.Message);
        for (int i=0;i<200;i++)
        {
            await Task.Delay(500,ct);
            var st = await bridge.GetSessionStatusAsync(ct);
            if (st.LastSessionAction=="SaveGameFailed") throw new IOException(st.LastError);
            if (st.LastSessionAction=="SavedGame:"+title &&
                (await bridge.ListSavesAsync(ct)).Count(d=>d.Title==title && d.Turn==game.Turn)==1)
            {
                Console.WriteLine($"Named checkpoint verified at T{game.Turn} ({title}).");
                return;
            }
        }
        throw new TimeoutException("No matching completed save. No model calls.");
    }
}
