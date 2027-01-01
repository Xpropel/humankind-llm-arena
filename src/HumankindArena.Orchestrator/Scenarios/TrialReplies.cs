using System.Text.Json;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator;

// A pause can occur before the first mandatory reply or between two
// tactical rounds. Carry forward all spent phases. Never replay strategic
// calls, re-claim the handoff or infer an end-turn decision.
internal sealed partial record TrialReplies(int Turn,int[] Seats,int[] Pending,int Input,int Output,int Reasoning,
    string Game,string Load,string Id,int Start,int Stop,int Frame,int Waves=0)
{
    // Only a provider response with no model tokens and no commands is an
    // eligible interruption. We restore counters, never the old request body.
    internal Dictionary<int,ProviderPause> Interrupted {get;init;}=new();

    internal static (bool Recoverable, string Stage, string Reason) InspectPauseRecoverability(
        LlmCallAuditRecord row, int limit, LlmEndpointProfile profile)
    {
        if (row.Succeeded && row.CodexUnclosed!=null) return (false, "AmbiguousPostSend", "contradictory_cli_record");
        if (row.Succeeded) return (false, "Succeeded", "call_succeeded");
        if (row.PhaseKind != "Interactive" || row.SubPhaseIndex != 1) return (false, "NonInteractive", "other_phase");
        if (row.Round <= 0 || row.Round >= limit) return (false, "RoundBudget", "no_round_left");
        if (row.StreamRequested == true) return (false, "StreamMode", "stream_requested_not_false");
        if (row.PromptTokens is not (null or 0) || row.CompletionTokens is not (null or 0) || row.ReasoningTokens is not (null or 0))
            return (false, "TokensReceived", "positive_tokens");
        if (row.SseChunkCount != 0) return (false, "SseReceived", "sse_chunks_nonzero");
        if (row.CommandCount != 0) return (false, "CommandsRecorded", "positive_command_count");
        if (row.ResponseChars != 0) return (false, "ReplyTextRecorded", "reported_reply_text");
        if (row.ReturnedToolDigests is { Length: > 0 })
            return (false, "ToolDigestsRecorded", "nonempty_tool_digest");
        if (row.RequestedModel != profile.Model || row.ReasoningEffort != profile.ReasoningEffort ||
            row.MaxOutputTokens != profile.MaxOutputTokens)
            return (false, "ProfileMismatch", "wrong_profile");
        if (!string.IsNullOrEmpty(row.FinishReason)) return (false, "FinishReasonPresent", "finish_reason_present");
        if (row.FinalTransportStage=="BudgetPreflight" && row.CodexUnclosed==null)
            return LocalInputLimit.Proven(row,profile) ? (true,"BudgetPreflight","verified_input_limit_before_send") :
                (false,"BudgetPreflight","unverified_local_limit");
        return AttemptAccounting.Interruption(row,profile);
    }

    internal static bool Recoverable(LlmCallAuditRecord row,int limit,LlmEndpointProfile profile) =>
        InspectPauseRecoverability(row, limit, profile).Recoverable;

    internal sealed record ProviderPause(int Seat,int Turn,int Spent,List<ToolCallAuditLine> History)
    {
        internal bool Valid(int seat,int turn,int max) => Seat==seat && Turn==turn && Spent>0 && Spent<max &&
            History.All(t=>t.EmpireIndex==seat && t.Turn==turn && t.Round>0 && t.Round<Spent &&
                !(t.IsEndTurnGate && t.Succeeded));
    }

    // Keep the controller roster fixed across an interruption. Only seats still
    // alive open a session. An omitted seat must be eliminated in both the game
    // and the barrier, never merely absent from the caller's settings.
    internal int[] Controllers {get;init;}=Seats;
    internal static bool RosterMatches(GameOverviewDto game,TurnBarrierStatusDto state,ArenaMatchConfig config,
        int[] controllers,int[] living)
    {
        if (controllers.Length==0 || controllers.Distinct().Count()!=controllers.Length ||
            state?.Config?.Enabled!=true || !state.BarrierEnabled || state.Empires==null ||
            game.GameId!=state.GameId || game.LoadId!=state.LoadId || game.Turn!=state.Turn ||
            string.IsNullOrEmpty(game.LoadId) || !game.SandboxFrame.HasValue || !state.SandboxFrame.HasValue ||
            state.SandboxFrame<game.SandboxFrame || game.NumberOfMajorEmpires is not int count || count<=0 ||
            !controllers.SequenceEqual(controllers.Order()) || controllers.Any(i=>i<0 || i>=count) ||
            !game.MajorEmpires.Select(e=>e.EmpireIndex).Order().SequenceEqual(Enumerable.Range(0,count)) ||
            !state.Empires.Select(e=>e.EmpireIndex).Order().SequenceEqual(Enumerable.Range(0,count)) ||
            !state.Config.LlmControlledEmpireIndices.Order().SequenceEqual(controllers) ||
            config.PlayerSeats!=null && !config.PlayerSeats.Order().SequenceEqual(controllers) ||
            (living.Length>0 || config.PlayerSeats!=null) && !config.SelectPlayerSeats(game).SequenceEqual(living) ||
            !game.MajorEmpires.Where(e=>e.IsAlive && controllers.Contains(e.EmpireIndex))
                .Select(e=>e.EmpireIndex).Order().SequenceEqual(living))return false;
        if (living.Length==0 && (!game.Turn.HasValue ||
            !controllers.All(seat=>ArenaMatchRunner.ConfirmedElimination(game,state,game.Turn.Value,seat))))
            return false;
        return state.Empires.All(e=>e.IsLlmControlled==controllers.Contains(e.EmpireIndex) &&
            e.IsAlive==game.MajorEmpires.Single(m=>m.EmpireIndex==e.EmpireIndex).IsAlive);
    }

    internal sealed record ClosingReplyMarker(int Schema,string GameId,string LoadId,int Turn,int Seat,
        int SandboxFrame,int TotalRounds,bool ClosingReplyAtLimit,bool ClosingReviewRequired,int FailedToolAttempts);

    internal static void SaveClosingReply(string runDir,TurnMetaAndVictoryState meta,EmpireTurnSessionResult result)
    {
        if (string.IsNullOrWhiteSpace(runDir) || meta==null || !result.ClosingReplyAtLimit ||
            string.IsNullOrWhiteSpace(meta.GameId) || string.IsNullOrWhiteSpace(meta.LoadId))return;
        string empDir=Path.Combine(runDir,"turns",$"turn_{meta.Turn:D4}",$"empire_{result.EmpireIndex}");
        Directory.CreateDirectory(empDir);
        string target=Path.Combine(empDir,"closing_reply.marker");
        string temp=Path.Combine(empDir,"."+Guid.NewGuid().ToString("N")+".tmp");
        var marker=new ClosingReplyMarker(1,meta.GameId,meta.LoadId,meta.Turn,result.EmpireIndex,
            meta.SandboxFrame,result.TotalRounds,result.ClosingReplyAtLimit,result.ClosingReviewRequired,
            result.FailedToolAttempts);
        try
        {
            File.WriteAllText(temp,JsonSerializer.Serialize(marker));
            ManifestFile.Publish(temp,target,OperatingSystem.IsWindows(),()=>File.Move(temp,target,true),Thread.Sleep);
        }
        catch
        {
            try { File.Delete(temp); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                Console.Error.WriteLine($"[TrialReplies] Temp cleanup failed for '{temp}': {e.GetType().Name}: {e.Message}");
            }
            throw;
        }
    }

    internal static ClosingReplyMarker? ReadClosingReply(string runDir,GameOverviewDto game,int seat,int limit)
    {
        string path=Path.Combine(runDir,"turns",$"turn_{game.ReadTurn():D4}",$"empire_{seat}","closing_reply.marker");
        if (!File.Exists(path))return null;
        var marker=JsonSerializer.Deserialize<ClosingReplyMarker>(File.ReadAllText(path))
            ?? throw new InvalidDataException("Corrupt closing reply marker.");
        Require(marker.Schema==1 && marker.GameId==game.GameId && marker.LoadId==game.LoadId &&
            marker.Turn==game.ReadTurn() && marker.Seat==seat && marker.TotalRounds==limit &&
            marker.ClosingReplyAtLimit && marker.SandboxFrame>=0 && marker.SandboxFrame<=game.ReadFrame(),
            "Closing reply marker does not match the held trial frame.");
        return marker;
    }

    internal sealed record TacticalContinuationReceipt(
        int Schema,string GameId,string LoadId,int Turn,int Seat,
        ulong BattleGuid,int SandboxFrame,int TotalRounds,
        long CallSequence,string ToolCallId,string ReceiptId,
        string ActionType,string ActionId,
        string OrderResponse,string PostOrderResponse,string Outcome,
        string MandatoryBlockerSignature);

    internal static void SaveTacticalContinuation(string runDir,TurnMetaAndVictoryState meta,EmpireTurnSessionResult result)
    {
        var receipt=result.TacticalReceipt;
        if (string.IsNullOrWhiteSpace(runDir) || meta==null || !result.TacticalContinuationAtLimit || receipt==null ||
            string.IsNullOrWhiteSpace(meta.GameId) || string.IsNullOrWhiteSpace(meta.LoadId))return;
        string empDir=Path.Combine(runDir,"turns",$"turn_{meta.Turn:D4}",$"empire_{result.EmpireIndex}");
        Directory.CreateDirectory(empDir);
        string target=Path.Combine(empDir,"tactical_continuation.marker");
        string temp=Path.Combine(empDir,"."+Guid.NewGuid().ToString("N")+".tmp");
        try
        {
            File.WriteAllText(temp,JsonSerializer.Serialize(receipt));
            ManifestFile.Publish(temp,target,OperatingSystem.IsWindows(),()=>File.Move(temp,target,true),Thread.Sleep);
        }
        catch
        {
            try { File.Delete(temp); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                Console.Error.WriteLine($"[TrialReplies] Temp cleanup failed for '{temp}': {e.GetType().Name}: {e.Message}");
            }
            throw;
        }
    }

    internal static TacticalContinuationReceipt? ReadTacticalContinuation(string runDir,GameOverviewDto game,int seat,int limit)
    {
        string path=Path.Combine(runDir,"turns",$"turn_{game.ReadTurn():D4}",$"empire_{seat}","tactical_continuation.marker");
        if (!File.Exists(path))return null;
        var marker=JsonSerializer.Deserialize<TacticalContinuationReceipt>(File.ReadAllText(path))
            ?? throw new InvalidDataException("Corrupt tactical continuation marker.");
        Require(marker.Schema==1 && marker.GameId==game.GameId && marker.LoadId==game.LoadId &&
            marker.Turn==game.ReadTurn() && marker.Seat==seat && marker.BattleGuid!=0UL &&
            marker.TotalRounds==limit && marker.SandboxFrame>=0 && marker.SandboxFrame<=game.ReadFrame() &&
            marker.CallSequence>0 && !string.IsNullOrWhiteSpace(marker.ToolCallId) &&
            !string.IsNullOrWhiteSpace(marker.ReceiptId) && !string.IsNullOrWhiteSpace(marker.ActionId) &&
            marker.MandatoryBlockerSignature=="ActiveBattle:"+marker.BattleGuid.ToString(System.Globalization.CultureInfo.InvariantCulture) &&
            EmpireTurnToolSession.IsManualTacticalActionType(marker.ActionType) &&
            marker.OrderResponse=="Valid" && marker.PostOrderResponse=="Valid" && marker.Outcome==OrderAudit.Applied,
            "Tactical continuation marker does not match the held trial frame.");
        return marker;
    }

    internal static bool FinalTacticalContinuation(
        ArenaMatchConfig config,
        IReadOnlyList<ToolCallAuditLine> finalTools,
        IReadOnlyDictionary<string,List<ActionAuditLine>> actionsByReceipt,
        TacticalContinuationReceipt marker,
        LlmCallAuditRecord call,
        int seat,int turn,int limit)
    {
        if (!config.AllowTacticalContinuationAtLimit || !config.RequireManualBattles ||
            !config.EnableTacticalBattles || config.MaxTacticalWakeUpWaves<=0 ||
            finalTools.Count==0 || call.CallSequence<=0 || call.CallSequence!=marker.CallSequence ||
            marker.Seat!=seat || marker.Turn!=turn || marker.TotalRounds!=limit ||
            marker.BattleGuid==0UL || call.CommandCount<=0)
            return false;
        int totalOrders=0;
        ActionAuditLine? matchedFinal=null;
        foreach (var tool in finalTools)
        {
            if (tool.EmpireIndex!=seat || tool.Turn!=turn || tool.Round!=limit ||
                tool.IsEndTurnGate || !tool.Succeeded || tool.PendingVerification ||
                tool.ProviderCallSequence!=call.CallSequence)
                return false;
            if (!tool.OrderRows.HasValue)
                return false;
            if (tool.OrderRows.Value==0)
            {
                if (!EmpireTurnToolSession.ParallelSafeReadOnlyTools.Contains(tool.ToolName))
                    return false;
                continue;
            }
            if (tool.ToolName is not ("battle_command" or "siege_command") ||
                string.IsNullOrWhiteSpace(tool.ReceiptId) ||
                !actionsByReceipt.TryGetValue(tool.ReceiptId,out var rows) ||
                rows.Count!=tool.OrderRows)
                return false;
            foreach (var row in rows)
            {
                totalOrders++;
                if (row.EmpireIndex!=seat || row.Turn!=turn || row.Round!=limit ||
                    row.ToolCallId!=tool.ToolCallId || row.ReceiptId!=tool.ReceiptId ||
                    !EmpireTurnToolSession.IsManualTacticalActionType(row.ActionType) ||
                    !row.Succeeded || row.IsTimeout ||
                    row.OrderResponse!="Valid" || row.PostOrderResponse!="Valid" ||
                    row.Outcome!=OrderAudit.Applied ||
                    !row.Parameters.TryGetValue("battleGuid",out string? rawGuid) ||
                    !ulong.TryParse(rawGuid,System.Globalization.NumberStyles.None,System.Globalization.CultureInfo.InvariantCulture,out ulong guid) ||
                    guid!=marker.BattleGuid)
                    return false;
                matchedFinal=row;
            }
        }
        return totalOrders==call.CommandCount && matchedFinal!=null &&
               matchedFinal.ReceiptId==marker.ReceiptId &&
               matchedFinal.ToolCallId==marker.ToolCallId &&
               matchedFinal.ActionType==marker.ActionType &&
               matchedFinal.ActionId==marker.ActionId &&
               matchedFinal.OrderResponse==marker.OrderResponse &&
               matchedFinal.PostOrderResponse==marker.PostOrderResponse &&
               matchedFinal.Outcome==marker.Outcome;
    }

    internal TrialBoundaryPause? Boundary {get;init;}
    internal GameOverviewDto? OriginalOpening {get;init;}
    internal List<LlmCallAuditRecord> EarlierCalls {get;init;}=new();
    internal MatchTelemetryRecorder.ProviderActivation? OfficialProof { get; init; }
    internal bool OfficialContinuation => OfficialProof != null;
    internal int[] TacticalPending {get;init;}=Array.Empty<int>();
    internal Dictionary<int,TacticalContinuationReceipt> TacticalReceipts {get;init;}=new();
    internal int[] DraftPending {get;init;}=Array.Empty<int>();
    internal int[] ClosingPending {get;init;}=Array.Empty<int>();
    internal int[] ReviewPending {get;init;}=Array.Empty<int>();
    internal int RegularWaves {get;init;} internal int TacticalWaves {get;init;}
    internal Dictionary<int,int> SeatRegularWaves {get;init;}=new();

    internal static (int RegularWaves,int TacticalWaves,Dictionary<int,int> SeatRegularWaves) ComputeSpentWakeUpWaves(
        ArenaMatchConfig config,IReadOnlyList<LlmCallAuditRecord> turnCalls,IReadOnlySet<(int Seat,int SubPhase)>? battleActionPhases=null)
    {
        int tacticalCap=ArenaMatchRunner.ComputeTacticalWakeUpWaveCap(config);
        int regularWaves=0,tacticalWaves=0;
        var seatRegular=new Dictionary<int,int>();
        foreach (var waveGroup in turnCalls.Where(c=>c!=null && c.PhaseKind=="WakeUp" && c.SubPhaseIndex>=2)
            .GroupBy(c=>c.SubPhaseIndex).OrderBy(g=>g.Key))
        {
            bool anyRegular=false,anyTactical=false;
            foreach (var seatGroup in waveGroup.GroupBy(c=>c.EmpireIndex))
            {
                int seat=seatGroup.Key;
                bool isBattleAction=battleActionPhases?.Contains((seat,waveGroup.Key))==true;
                bool exceededRegularRounds=seatGroup.Any(c=>c.Round>4);
                bool hasBattleTool=seatGroup.Any(c=>c.ActiveTools!=null &&
                    c.ActiveTools.Any(t=>t is "battle_command" or "siege_command"));
                bool hasNonBattleDecisionTool=seatGroup.Any(c=>c.ActiveTools!=null &&
                    c.ActiveTools.Any(t=>t is "resolve_event" or "diplomacy" or "surrender_terms"
                        or "consulate_action" or "culture_transition" or "grievance"));
                bool isTactical=tacticalCap>0 && (isBattleAction || exceededRegularRounds || (hasBattleTool && !hasNonBattleDecisionTool));
                if (isTactical) anyTactical=true;
                else
                {
                    anyRegular=true;
                    seatRegular[seat]=seatRegular.GetValueOrDefault(seat)+1;
                }
            }
            if (anyRegular) regularWaves++;
            if (anyTactical) tacticalWaves++;
        }
        return (regularWaves,tacticalWaves,seatRegular);
    }

    internal static bool FinalPrivateNote(IEnumerable<ToolCallAuditLine> last,int seat,int turn,int limit)
    {
        var rows=last.Take(2).ToArray();
        return rows.Length==1 && rows[0] is {ToolName:"save_notes",Succeeded:true,IsEndTurnGate:false,
            PendingVerification:false,VerifiedActions:0} && rows[0].EmpireIndex==seat && rows[0].Turn==turn &&
            rows[0].Round==limit;
    }

    // An exhausted strategic budget does not imply an end-turn decision.
    // A successful final inspection can only lead to a separately verified
    // manual battle input for the same player, using the existing reply cap.
    internal static bool FinalInspections(IEnumerable<ToolCallAuditLine> last,int seat,int turn,int limit)
    {
        var rows=last.ToList();
        return rows.Count>0 && rows.All(t=>t.EmpireIndex==seat && t.Turn==turn && t.Round==limit &&
            !t.IsEndTurnGate && t.Succeeded && !t.PendingVerification && t.VerifiedActions==0 &&
            EmpireTurnToolSession.ParallelSafeReadOnlyTools.Contains(t.ToolName));
    }

    internal static bool SameControlsForFallback(ArenaMatchConfig old,ArenaMatchConfig current)
    {
        if (!current.ResumeOnOfficialDeepSeek || old.ResumeOnOfficialDeepSeek ||
            old.PlayerSeats==null || !old.RequireModelDecisions ||
            !old.DefaultModelProfile.IsXsRelay() ||
            old.EmpireModelOverrides.Any(p=>!p.Value.IsXsRelay() || !old.PlayerSeats.Contains(p.Key)) ||
            !current.DefaultModelProfile.IsOfficialDeepSeek() || current.EmpireModelOverrides.Count!=0 ||
            current.DefaultModelProfile is not {Model:"deepseek-flash",ReasoningEffort:"max",MaxOutputTokens:393216} ||
            string.IsNullOrWhiteSpace(current.DefaultModelProfile.ApiKey))return false;
        var original=old.CreateRedactedClone();
        var proposed=current.CreateRedactedClone();
        proposed.DefaultModelProfile=original.DefaultModelProfile;
        proposed.EmpireModelOverrides=original.EmpireModelOverrides;
        proposed.ResumeOnOfficialDeepSeek=false;
        return JsonSerializer.Serialize(original)==JsonSerializer.Serialize(proposed);
    }

    private static void Require(bool ok,string reason)
    {
        if(!ok)throw new InvalidDataException(reason);
    }

    internal static bool IsPendingEnd(ToolCallAuditLine? last,int maxRounds) =>
        last is {ToolName:"end_turn",IsEndTurnGate:true,Succeeded:false,ErrorCode:"MandatoryDecisionsPending"} &&
        last.Round==maxRounds && last.GateBlockingCategories is {Count:>0} &&
        last.GateBlockingCategories.All(k=>k.Split(':')[0] is "ActiveBattle" or "NarrativeEvent" or "CulturalOsmosis" or
            "CultureConfirmation" or "ForcedSurrender" or "SurrenderProposal" or "SurrenderDraft" or "ConsulateProposal" or
            "DiplomaticProposal" or "EnforcedDemand" or "DiplomaticGift");

    internal bool Matches(GameOverviewDto g,TurnBarrierStatusDto state,ArenaMatchConfig config)
    {
        if (!g.IsInGame || g.GameId!=Game || g.LoadId!=Load || g.Turn!=Turn || g.SandboxFrame<Frame ||
            g.CurrentSandboxState!="SandboxState_TurnMain" || g.Spectator?.AllAiAutoPlay!=true ||
            !ArenaMatchRunner.IsMatchOngoing(g.EndGameStatus,g.CurrentSandboxState) ||
            !ScenarioOutcome.AtBoundary(g.Session,new ArenaMatchRunner.Handoff(Id,Start,""),Stop,false) ||
            !config.RequireModelDecisions || config.MaxTurns!=Stop-1 || g.NumberOfMajorEmpires!=config.EmpireCount ||
            !config.SelectPlayerSeats(g).SequenceEqual(Seats) || state?.Config==null || !state.BarrierEnabled ||
            state.Turn!=Turn || !state.Config.HoldTurnUntilLlmReady || !state.Config.SuppressNativeAiBrainOnLlmEmpires ||
            state.Config.AutoDelegateActiveBattlesOnEndTurn || !state.Config.EnableTacticalBattles ||
            state.Config.RequireManualBattles!=config.RequireManualBattles ||
            !RosterMatches(g,state,config,Controllers,Seats))return false;
        return Seats.Length>0 && Waves>=0 && SchedulerWave>=Waves && SchedulerWave<ArenaMatchRunner.ReplyAllowance(config) &&
            DraftPending.All(i=>config.MaxSameTurnWakeUpWaves>0 && Pending.Contains(i) && !TacticalPending.Contains(i)) &&
            TacticalPending.All(i=>config.RequireManualBattles && config.EnableTacticalBattles && Pending.Contains(i)) &&
            TacticalReceipts.All(kv=>TacticalPending.Contains(kv.Key) && config.AllowTacticalContinuationAtLimit &&
                kv.Value.Seat==kv.Key && kv.Value.Turn==Turn && kv.Value.GameId==Game && kv.Value.LoadId==Load &&
                kv.Value.BattleGuid!=0UL && kv.Value.SandboxFrame<=g.SandboxFrame) &&
            ClosingPending.All(i=>config.AllowClosingReplyAtLimit && config.MaxSameTurnWakeUpWaves>0 &&
                Pending.Contains(i) && !TacticalPending.Contains(i) && !DraftPending.Contains(i)) &&
            ReviewPending.All(i=>config.AllowClosingReviewAfterRejection && ClosingPending.Contains(i)) &&
            (Boundary!=null ? SchedulerWave==0 && Pending.Length==0 && Interrupted.Count==0 && !OfficialContinuation &&
                Boundary.PreparationId==Id && Boundary.NextTurn==Turn && Boundary.NextFrame<=g.SandboxFrame &&
                Boundary.GameId==Game && Boundary.LoadId==Load && Start<Turn && Turn<Stop :
             Waves==0 ? Pending.Length>0 || Interrupted.Count>0 ||
                BeforeFirstReply && (!OfficialContinuation || OfficialProof?.PreviousHash!=null) &&
                PlayerControlAudit.CurrentManualControl(state) :
                Pending.Length==0 && Interrupted.Count==0 && config.RequireManualBattles) && Pending.All(Seats.Contains) &&
            Interrupted.All(pair=>Seats.Contains(pair.Key) && !Pending.Contains(pair.Key) &&
                pair.Value.Valid(pair.Key,Turn,Math.Clamp(config.PlayerRoundsPerTurn,1,100))) &&
            Seats.All(i=>g.MajorEmpires.Count(x=>x.EmpireIndex==i && x.IsAlive && x.IsReady==false)==1 &&
                state.Empires.Count(x=>x.EmpireIndex==i && x.IsLlmControlled && x.IsEngineReady==false &&
                    !x.HasSubmittedEndTurnForCurrentTurn)==1);
    }

    private static T Read<T>(string path) where T:class =>
        JsonSerializer.Deserialize<T>(File.ReadAllText(path)) ?? throw new InvalidDataException("Trial record missing.");

    private sealed record Reference(string Id,int Turn,int StopTurn,string Fingerprint,int FingerprintVersion,
        bool Verified,string GameId,string LoadId,int SandboxFrame,int[] Players,bool RequireManualBattles,int? SameTurnIndexSchema=null);

    internal static TrialReplies LoadPaused(string directory,PreparedBranch branch,GameOverviewDto game,
        TurnBarrierStatusDto state,ArenaMatchConfig config,Func<string,string>? claimPath=null)
    {
        string path=Path.GetFullPath(directory);
        string manifest=Path.Combine(path,"match_manifest.json");
        string? checkpoint=config.ResumeOnOfficialDeepSeek ? TrialBoundaryPause.Digest(manifest) : null;
        var saved=JsonSerializer.Deserialize<MatchManifestRecord>(ManifestFile.ReadText(manifest))
            ?? throw new InvalidDataException("Trial record missing.");
        var r=Read<Reference>(Path.Combine(path,"scenario_reference.json"));
        int stop=config.MaxTurns+1,turn=game.ReadTurn();
        int[] players=config.SelectPlayerSeats(game).ToArray();
        Require(r.Verified && r.Id==branch.Id && r.Turn==branch.Turn && r.Fingerprint==branch.Digest &&
            r.FingerprintVersion==OpeningDecisions.Version && r.StopTurn==stop && r.GameId==branch.Game &&
            r.LoadId==branch.Load && r.RequireManualBattles==config.RequireManualBattles &&
            RosterMatches(game,state,config,r.Players,players) && r.Turn<=turn && turn<stop,"The opening, players or duration do not match.");
        var claim=Read<ExperimentStop>((claimPath??HandoffFiles.ClaimPath)(r.Id));
        Require(claim.Matches(r.Id,r.GameId,r.LoadId,r.Turn,game.ReadSeatCount()) && claim.StopTurn==stop,
            "The original one-use handoff claim is unavailable.");
        MatchTelemetryRecorder.ValidateResume(path,game);
        var priorConfig=saved.RedactedConfig??throw new InvalidDataException("Missing trial settings.");
        bool transition=SameControlsForFallback(priorConfig,config);
        string transitions=Path.Combine(path,"provider_changes.jsonl");
        bool previouslyChanged=File.Exists(transitions);
        Require(!previouslyChanged || transition,"An official continuation cannot be returned to the relay.");
        bool boundary=saved.Status=="Paused" && !transition && !previouslyChanged && turn>r.Turn && saved.LastRecordedTurn==turn-1;
        Require((boundary || saved.Status is "PausedForPlayerInput" or "PausedProviderOutage") && saved.RunId==Path.GetFileName(Path.TrimEndingDirectorySeparator(path)) &&
            saved.FirstRecordedTurn==r.Turn && saved.TotalTurnsCompleted==turn-r.Turn &&
            (boundary || saved.LastRecordedTurn==turn) && ArenaMatchRunner.ComputeEffectiveWakeUpWaveCap(config)>0 &&
            (transition || JsonSerializer.Serialize(saved.RedactedConfig)==JsonSerializer.Serialize(config.CreateRedactedClone())),
            "Only a paused decision in the same trial with unchanged player settings may continue.");
        string source=Path.Combine(path,"scenario","turns",$"turn_{r.Turn:D4}","observation.json");
        using var note=JsonDocument.Parse(File.ReadAllBytes(source));
        var n=note.RootElement;
        Require(n.GetProperty("Mode").GetString()=="PlayerOpening" && n.GetProperty("PreparationId").GetString()==r.Id &&
            n.GetProperty("LoadId").GetString()==r.LoadId && n.GetProperty("GameId").GetString()==r.GameId &&
            n.GetProperty("ObservedDigest").GetString()==r.Fingerprint && n.GetProperty("OpeningDigest").GetString()==r.Fingerprint &&
            n.GetProperty("SandboxFrame").GetInt32()==r.SandboxFrame && n.GetProperty("AllSeatsHeld").GetBoolean(),
            "The original all-seat capture is unavailable.");

        if (boundary)
        {
            var savedBoundary=TrialBoundaryPause.Read(path,saved,r.Id,r.Turn,game,r.Players);
            var next=new TrialReplies(turn,players,[],0,0,0,r.GameId,r.LoadId,r.Id,r.Turn,stop,savedBoundary.NextFrame)
                {Controllers=r.Players,Boundary=savedBoundary};
            Require(next.Matches(game,state,config),"The next player turn is not held.");
            return next;
        }
        // Read the counters and gate decisions only. No request or response history is replayed.
        int input=0,output=0,reasoning=0;
        var opening=TrialOpeningReceipt.Original(path,saved,game,r.Id,players,r.Players,config);
        var opened=opening.MajorEmpires.Where(e=>e.IsAlive && r.Players.Contains(e.EmpireIndex))
            .Select(e=>e.EmpireIndex).ToArray();
        var missing=opened.Except(players).ToArray();
        Require(missing.All(i=>ArenaMatchRunner.ConfirmedElimination(game,state,turn,i) &&
            !state.Empires.Single(e=>e.EmpireIndex==i).HasSubmittedEndTurnForCurrentTurn &&
            (!config.RequireManualBattles || PlayerControlAudit.CurrentManualControl(state))),
            "No independent elimination evidence for a former player.");
        var earlier=new List<LlmCallAuditRecord>();
        var paused=new Dictionary<int,ProviderPause>();
        var rounds=new Dictionary<int,int>();
        var noReply=new HashSet<(int,int)>(); var noReplySeqs=new HashSet<long>();
        int limit=Math.Clamp(config.PlayerRoundsPerTurn,1,100);
        var replies=new Dictionary<(int Seat,int Wave),int>();
        var capped=new Dictionary<int,LlmCallAuditRecord>();
        var terminal=new HashSet<int>();
        var inspections=new List<ToolCallAuditLine>();
        int waves=0; long count=0;
        DateTimeOffset firstReply=DateTimeOffset.MaxValue;
        TrialPauseBindings? scope=new(turn,r.GameId,r.LoadId);
        foreach(string line in File.ReadLines(Path.Combine(path,"llm_calls.jsonl")))
        {
            using var doc=JsonDocument.Parse(line);
            var x=doc.RootElement;
            scope.Observe(x);
            count++;
            if(x.GetProperty("Turn").GetInt32()!=turn)continue;
            var checkedCall=ReadTurnCall(x,r.SameTurnIndexSchema);
            earlier.Add(checkedCall);
            int me=x.GetProperty("EmpireIndex").GetInt32();
            int round=x.GetProperty("Round").GetInt32();
            string? phase=x.GetProperty("PhaseKind").GetString();
            int index=x.GetProperty("SubPhaseIndex").GetInt32();
            Require(opened.Contains(me),"Missing player call.");
            if (!x.GetProperty("Succeeded").GetBoolean())
            {
                var failed=checkedCall;
                Require((Recoverable(failed,limit,priorConfig.ResolveProfileForEmpire(me)) ||
                    previouslyChanged && Recoverable(failed,limit,config.ResolveProfileForEmpire(me))) &&
                    noReply.Add((me,round)), "No verified provider interruption before tool dispatch.");
                if (failed.FinalTransportStage=="BudgetPreflight")
                    Require(!transition && !previouslyChanged && LocalInputLimit.FilesMatch(path,failed,line),
                        "Local limit proof missing or incompatible with a provider change.");
                if (failed.CallSequence > 0) noReplySeqs.Add(failed.CallSequence);
                paused[me]=new ProviderPause(me,turn,round,new());
            }
            else if (phase=="Interactive")paused.Remove(me);
            if (phase=="Interactive" && index==1)
            {
                Require(waves==0 && round==rounds.GetValueOrDefault(me)+1 &&
                    round<=Math.Clamp(config.PlayerRoundsPerTurn,1,100),"Unexpected strategic call.");
                rounds[me]=round;
                if(round==limit)capped[me]=checkedCall;
            }
            else
            {
                var when=x.GetProperty("TimestampUtc").GetDateTimeOffset();
                Require(phase=="WakeUp" && index>=2 && index-1>=waves && config.RequireManualBattles &&
                    index-1<ArenaMatchRunner.ReplyAllowance(config) && round==replies.GetValueOrDefault((me,index))+1 &&
                    round<=Math.Max(4,Math.Clamp(config.TacticalWakeUpRounds,1,40)) && when!=default,
                    "Missing, reordered or exhausted reply phase.");
                waves=index-1;
                replies[(me,index)]=round;
                if(when<firstReply)firstReply=when;
            }
            if (x.GetProperty("PromptTokens").ValueKind != JsonValueKind.Null) input=checked(input+x.GetProperty("PromptTokens").GetInt32());
            if (x.GetProperty("CompletionTokens").ValueKind != JsonValueKind.Null) output=checked(output+x.GetProperty("CompletionTokens").GetInt32());
            if (x.GetProperty("ReasoningTokens").ValueKind != JsonValueKind.Null) reasoning=checked(reasoning+x.GetProperty("ReasoningTokens").GetInt32());
        }
        Require(count==saved.TotalLlmCalls && (input>0 || paused.Count==players.Length),"Incomplete player call accounting.");
        Require(paused.Count==0 || waves==0,"Cannot restore strategic input after replies.");
        Require(missing.Length==0 || waves==0 && paused.Count>0 && missing.All(i=>!paused.ContainsKey(i) &&
            earlier.LastOrDefault(c=>c.EmpireIndex==i) is {Succeeded:true,HttpStatusCode:200,PromptTokens:>0}),
            "An eliminated player cannot be retried or hide an unfinished provider call.");
        // Only a marked trial can distinguish an interrupted scan or already
        // recovered strategic call from a missing decision on an older recording.
        bool preCall=saved.SameTurnWake?.BeforeFirst!=null && waves==0 && paused.Count==0 &&
            players.All(i=>File.Exists(Path.Combine(path,"turns",$"turn_{turn:D4}",$"empire_{i}","session_complete.marker")));
        bool mixed=waves>0 && noReplySeqs.Count>0 && paused.Count==0 && r.SameTurnIndexSchema==1;
        var replay=preCall || mixed ? new WakeReplayProof(saved,r.SameTurnIndexSchema,config,game,state,players,
            opening.ReadFrame(),earlier,waves,firstReply,missing.Length!=0 || transition!=previouslyChanged) : null;
        if(paused.Count==0 && replay==null)scope=null;
        else scope.Bind(count,earlier,replay);
        long tools=0;
        var last=new Dictionary<int,ToolCallAuditLine>();
        string toolFile=Path.Combine(path,"tool_calls.jsonl");
        foreach(string line in File.Exists(toolFile) ? File.ReadLines(toolFile) : Array.Empty<string>())
        {
            var action=scope?.Tool(line)??JsonSerializer.Deserialize<ToolCallAuditLine>(line)??throw new InvalidDataException();
            tools++;
            if(action.Turn!=turn)continue;
            Require(opened.Contains(action.EmpireIndex) && action.TimestampUtc!=default,
                "Tool audit is missing a seat or a timestamp.");
            Require(!(action.ProviderCallSequence is long failedSeq && noReplySeqs.Contains(failedSeq)),
                "A failed model call has recorded tools.");
            if(action.TimestampUtc<firstReply)
            {
                Require(!noReply.Contains((action.EmpireIndex,action.Round)), "A failed model call has recorded tools.");
                last[action.EmpireIndex]=action;
                if (action.IsEndTurnGate && action.Succeeded)terminal.Add(action.EmpireIndex);
                if(action.Round==limit)inspections.Add(action);
                if(paused.TryGetValue(action.EmpireIndex,out var pause))pause.History.Add(action);
            }
        }
        Require(tools==saved.TotalToolCalls,"Incomplete tool accounting.");
        foreach(int seat in missing)
        {
            var folder=Path.Combine(path,"turns",$"turn_{turn:D4}",$"empire_{seat}");
            var decision=ArenaMatchRunner.EndTurnDecision.Read(path,game,seat);
            scope?.Decision(seat,decision);
            Require(!Directory.EnumerateFiles(folder,"session_complete.marker.*.attempt").Any() &&
                (decision==null ? !terminal.Contains(seat) : last.TryGetValue(seat,out var final) &&
                 final is {IsEndTurnGate:true,Succeeded:true,ToolName:"end_turn"} && decision.CallId==final.ToolCallId),
                "Prior release attempt or inconsistent final choice for an eliminated player.");
        }
        if (paused.Count>0 || noReplySeqs.Count>0 || replay!=null)
        {
            string file=Path.Combine(path,"action_audit.jsonl");
            int actions=0;
            foreach (string line in File.Exists(file)?File.ReadLines(file):Array.Empty<string>())
            {
                var action=scope?.Order(line)??JsonSerializer.Deserialize<ActionAuditLine>(line)??throw new InvalidDataException();
                actions++;
                if (action.Turn!=turn)continue;
                // A verified receipt maps to a specific successful wake call.
                // Its round number can also occur in the earlier failed session.
                if (replay!=null && action.PhaseKind=="WakeUp")continue;
                Require(opened.Contains(action.EmpireIndex) && action.ActionType!="end_turn" &&
                    action.PhaseKind=="Interactive" && action.SubPhaseIndex==1 &&
                    !noReply.Contains((action.EmpireIndex,action.Round)) &&
                    action.Round>0 && action.Round<=rounds.GetValueOrDefault(action.EmpireIndex),
                    "Prior barrier release or action without a completed model call.");
            }
            Require(actions==saved.TotalCommandsExecuted,"Incomplete action accounting.");
        }
        var battleActionPhases=new HashSet<(int Seat,int SubPhase)>();
        if(waves>0)
        {
            // A late-reply continuation is only supported before the outer
            // ready orders were sent. The live barrier must independently agree.
            bool evidence=false;
            foreach(string line in File.ReadLines(Path.Combine(path,"action_audit.jsonl")))
            {
                using var doc=JsonDocument.Parse(line);
                var x=doc.RootElement;
                if(x.GetProperty("Turn").GetInt32()!=turn)continue;
                int i=x.GetProperty("EmpireIndex").GetInt32();
                int phase=x.GetProperty("SubPhaseIndex").GetInt32();
                string? kind=x.GetProperty("PhaseKind").GetString();
                string? actType=x.GetProperty("ActionType").GetString();
                Require(players.Contains(i) && actType!="end_turn" &&
                    (kind=="Interactive" && phase==1 || kind=="WakeUp" && replies.ContainsKey((i,phase))),
                    "Previous barrier or unrelated action detected.");
                if(kind=="WakeUp" && actType is "battle_tactical" or "confirm_battle" or "instant_resolve_battle"
                    or "retreat_battle" or "acknowledge_battle_result" or "battle_surrender" or "manage_siege"
                    or "set_battle_ai_control" or "set_battle_auto_deploy")
                    battleActionPhases.Add((i,phase));
                if(kind=="WakeUp" && phase==waves+1 &&
                    actType=="battle_tactical" &&
                    x.GetProperty("Outcome").GetString()=="Applied")evidence=true;
            }
            Require(evidence,"No confirmed tactical action at the last reply boundary.");
        }
        var pending=new List<int>();
        var tactical=new List<int>();
        var tacticalReceipts=new Dictionary<int,TacticalContinuationReceipt>();
        Dictionary<string,List<ActionAuditLine>>? actionsByReceipt=null;
        var draft=new List<int>();
        var closing=new List<int>();
        var review=new List<int>();
        foreach(int me in players)
        {
            bool done=File.Exists(Path.Combine(path,"turns",$"turn_{turn:D4}",$"empire_{me}","session_complete.marker"));
            if(scope!=null)
            {
                var folder=Path.Combine(path,"turns",$"turn_{turn:D4}",$"empire_{me}");
                Require(!(replay==null ? Directory.EnumerateFiles(folder,"session_complete.marker.*.attempt") :
                    Directory.EnumerateFileSystemEntries(folder,"session_complete.marker.*.attempt")).Any(),
                    "A release attempt already exists for this interrupted turn.");
                var committed=ArenaMatchRunner.EndTurnDecision.Read(path,game,me);
                Require((committed!=null)==done,"Inconsistent end-turn marker.");
                if(committed!=null)TrialPauseBindings.Marker(folder,committed);
                scope.Decision(me,committed);
            }
            if (paused.TryGetValue(me,out var interrupted))
            {
                Require(!done && interrupted.Valid(me,turn,limit) && rounds.GetValueOrDefault(me)==interrupted.Spent,
                    "The interrupted session has already ended or exhausted its budget.");
                continue;
            }
            var end=last.GetValueOrDefault(me);
            var closingMarker=ReadClosingReply(path,game,me,limit);
            var tacticalMarker=ReadTacticalContinuation(path,game,me,limit);
            if(closingMarker==null && !done && !terminal.Contains(me) && waves==0 && config.MaxSameTurnWakeUpWaves>0 &&
                capped.TryGetValue(me,out var noteCall) && noteCall is {Succeeded:true,ParseSucceeded:true,HttpStatusCode:200,
                    CommandCount:1,PromptTokens:>0,FinishReason:"tool_calls" or "stop"} &&
                noteCall.RequestedModel==priorConfig.ResolveProfileForEmpire(me).Model &&
                FinalPrivateNote(inspections.Where(t=>t.EmpireIndex==me),me,turn,limit))
            {
                // A fresh check of the live own draft is mandatory before this
                // continuation is recorded or any reply is requested.
                pending.Add(me);
                draft.Add(me);
                continue;
            }
            if(closingMarker==null && tacticalMarker==null && !done && !terminal.Contains(me) && waves==0 && config.RequireManualBattles &&
                config.EnableTacticalBattles && config.MaxTacticalWakeUpWaves>0 &&
                capped.TryGetValue(me,out var call) && call is {Succeeded:true,ParseSucceeded:true,
                    HttpStatusCode:200,CommandCount:0,PromptTokens:>0,FinishReason:"tool_calls" or "stop"} &&
                call.RequestedModel==priorConfig.ResolveProfileForEmpire(me).Model &&
                FinalInspections(inspections.Where(t=>t.EmpireIndex==me),me,turn,limit))
            {
                // ArenaMatchRunner must additionally see the live mandatory
                // battle for this seat before it can spend a reply wave.
                pending.Add(me);
                tactical.Add(me);
                continue;
            }
            if(closingMarker==null && tacticalMarker!=null && !done && !terminal.Contains(me) && waves==0 &&
                config.AllowTacticalContinuationAtLimit && config.RequireManualBattles &&
                config.EnableTacticalBattles && config.MaxTacticalWakeUpWaves>0 &&
                capped.TryGetValue(me,out var tacCall) && tacCall is {Succeeded:true,ParseSucceeded:true,
                    HttpStatusCode:200,CommandCount:>0,PromptTokens:>0,FinishReason:"tool_calls" or "stop"} &&
                tacCall.RequestedModel==priorConfig.ResolveProfileForEmpire(me).Model)
            {
                if (actionsByReceipt==null)
                {
                    actionsByReceipt=new Dictionary<string,List<ActionAuditLine>>(StringComparer.Ordinal);
                    string actionFile=Path.Combine(path,"action_audit.jsonl");
                    foreach(string line in File.Exists(actionFile)?File.ReadLines(actionFile):Array.Empty<string>())
                    {
                        var act=JsonSerializer.Deserialize<ActionAuditLine>(line)??throw new InvalidDataException();
                        if (string.IsNullOrWhiteSpace(act.ReceiptId))continue;
                        if (!actionsByReceipt.TryGetValue(act.ReceiptId,out var list))
                            actionsByReceipt[act.ReceiptId]=list=new List<ActionAuditLine>();
                        list.Add(act);
                    }
                }
                if (FinalTacticalContinuation(config,inspections.Where(t=>t.EmpireIndex==me).ToList(),
                    actionsByReceipt,tacticalMarker,tacCall,me,turn,limit))
                {
                    pending.Add(me);
                    tactical.Add(me);
                    tacticalReceipts[me]=tacticalMarker;
                    continue;
                }
            }
            if(!done && !terminal.Contains(me) && waves==0 && config.AllowClosingReplyAtLimit &&
                config.MaxSameTurnWakeUpWaves>0 && capped.TryGetValue(me,out var closingCall) &&
                closingCall is {Succeeded:true,ParseSucceeded:true,HttpStatusCode:200,PromptTokens:>0,
                    FinishReason:"tool_calls" or "stop"} &&
                (closingCall.RequestedModel==priorConfig.ResolveProfileForEmpire(me).Model ||
                    previouslyChanged && closingCall.RequestedModel==config.ResolveProfileForEmpire(me).Model))
            {
                var finalTools=inspections.Where(t=>t.EmpireIndex==me && t.Turn==turn && t.Round==limit).ToList();
                bool invalidBatch=finalTools.Any(t=>t.ErrorCode=="InvalidToolBatch");
                bool cleanRegular=finalTools.Count>0 && !invalidBatch &&
                    finalTools.All(t=>!t.IsEndTurnGate && t.Succeeded && !t.PendingVerification);
                bool rejectedForReview=config.AllowClosingReviewAfterRejection && finalTools.Count>0 && !invalidBatch &&
                    finalTools.Any(t=>!t.IsEndTurnGate && (!t.Succeeded || t.PendingVerification)) &&
                    finalTools.Where(t=>t.IsEndTurnGate).All(t=>t.ToolName=="end_turn" && !t.Succeeded &&
                        t.ErrorCode=="ActionErrorInSameRound") &&
                    finalTools.Count(t=>t.IsEndTurnGate)<=1 &&
                    (!finalTools.Any(t=>t.IsEndTurnGate) || finalTools[^1].IsEndTurnGate);
                if (cleanRegular && (closingMarker==null || !closingMarker.ClosingReviewRequired))
                {
                    pending.Add(me);
                    closing.Add(me);
                    continue;
                }
                if (rejectedForReview && (closingMarker==null || closingMarker.ClosingReviewRequired))
                {
                    pending.Add(me);
                    closing.Add(me);
                    review.Add(me);
                    continue;
                }
            }
            Require(closingMarker==null,"Closing reply marker did not match audited final-round calls.");
            Require(waves>0 || tacticalMarker==null,"Tactical continuation marker did not match audited final-round calls.");
            Require(end!=null && end.Round==rounds.GetValueOrDefault(me) && end.IsEndTurnGate && end.ToolName=="end_turn" &&
                (done ? end.Succeeded : IsPendingEnd(end,Math.Clamp(config.PlayerRoundsPerTurn,1,100))),
                "No matching end-turn decision for this player. No strategic rounds were replayed.");
            if(!done)pending.Add(me);
        }
        scope?.Finish(pending);
        replay?.Finish(pending);
        Require(!transition || previouslyChanged || paused.Count>0,
            "The official fallback is available only for an audited empty provider failure.");
        var spent=RecoverWakeUsage(config,saved,r.SameTurnIndexSchema,turn,waves,earlier,battleActionPhases);
        var permit=transition ? MatchTelemetryRecorder.PinProvider(path,saved,checkpoint!,previouslyChanged) : null;
        var resume=new TrialReplies(turn,players,pending.ToArray(),input,output,reasoning,r.GameId,r.LoadId,r.Id,r.Turn,stop,r.SandboxFrame,waves){OriginalOpening=opening,EarlierCalls=earlier,Controllers=r.Players,Interrupted=paused,OfficialProof=permit,TacticalPending=tactical.ToArray(),TacticalReceipts=tacticalReceipts,DraftPending=draft.ToArray(),ClosingPending=closing.ToArray(),ReviewPending=review.ToArray(),RegularWaves=spent.Regular,TacticalWaves=spent.Tactical,SeatRegularWaves=spent.Seats,ScannedThrough=spent.Through};
        if(preCall)resume=resume with {BeforeFirstReply=true};
        Require(resume.Matches(game,state,config),"The held player barrier no longer matches the trial.");
        return resume;
    }
}
