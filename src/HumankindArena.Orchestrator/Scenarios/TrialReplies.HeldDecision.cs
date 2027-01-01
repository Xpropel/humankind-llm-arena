using System.Text.Json;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator;

internal sealed partial record TrialReplies
{
    // Only the protected migration entry can supply this in-memory permit.
    // Reading a held turn never claims a file, replays a request or sends an order.
    internal static TrialReplies LoadHeldDecision(string directory, PreparedBranch branch, GameOverviewDto game,
        TurnBarrierStatusDto state, ArenaMatchConfig config, HeldDecisionPermit permit)
    {
        ArgumentNullException.ThrowIfNull(permit);
        return LoadPausedCore(directory, branch, game, state, config, null, new HeldDecisionScan(permit));
    }

    // The complete ledger must contain one failed provider call, last both by
    // sequence and physical append. Earlier successful calls can interleave.
    internal static bool HeldLedgerEntry(JsonElement x, long ordinal, long last, int turn)
    {
        if (ordinal <= 0 || ordinal > last || turn <= 0 || x.ValueKind != JsonValueKind.Object ||
            !x.TryGetProperty("CallSequence", out var key) || key.ValueKind != JsonValueKind.Number ||
            !key.TryGetInt64(out long seq) || seq <= 0 || seq > last ||
            !x.TryGetProperty("Turn", out var stamp) || stamp.ValueKind != JsonValueKind.Number ||
            !stamp.TryGetInt32(out int at) || at > turn || !x.TryGetProperty("Succeeded", out var ok)) return false;
        if (at == turn && (!x.TryGetProperty("PhaseKind", out var kind) ||
            kind.ValueKind != JsonValueKind.String || kind.GetString() != "Interactive")) return false;
        if (ordinal < last) return seq < last && ok.ValueKind == JsonValueKind.True;
        // Numeric and boolean defaults on an absent field are not evidence of an empty result.
        return at == turn && seq == last && ok.ValueKind == JsonValueKind.False &&
            x.TryGetProperty("EmpireIndex", out var seat) && seat.ValueKind == JsonValueKind.Number &&
            x.TryGetProperty("ParseSucceeded", out var parse) && parse.ValueKind == JsonValueKind.False &&
            x.TryGetProperty("ReturnedToolDigests", out var tools) && tools.ValueKind == JsonValueKind.Array &&
            tools.GetArrayLength() == 0 && Zero("HttpStatusCode") && Zero("CommandCount") &&
            Zero("SseChunkCount") && Zero("ResponseChars") && Zero("ReasoningChars");

        bool Zero(string name) => x.TryGetProperty(name, out var n) && n.ValueKind == JsonValueKind.Number &&
            n.TryGetInt32(out int value) && value == 0;
    }

    // A normally recoverable pause cannot also qualify for a new held decision.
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

    internal static bool HeldFailureMatches(LlmCallAuditRecord row, int seat, int turn, int round,
        long sequence, int limit, bool recoverable) =>
        !recoverable && seat >= 0 && turn > 0 && round > 0 && round < limit && sequence > 0 &&
        row.EmpireIndex == seat && row.Turn == turn && row.Round == round && row.CallIndexWithinTurn == round &&
        row.CallSequence == sequence && row is
        {
            PhaseKind: "Interactive", SubPhase: 1, SubPhaseIndex: 1, FinalTransportStage: "AmbiguousPostSend",
            HttpStatusCode: 0, Succeeded: false, ParseSucceeded: false, CommandCount: 0, DecisionView: null,
            ReturnedToolDigests.Length: 0, ResponseChars: 0, ReasoningChars: 0, SseChunkCount: 0
        };

    internal static bool HeldToolSettled(ToolCallAuditLine row, long last) =>
        !row.PendingVerification && row.TimestampUtc != default && row.TimestampUtc != DateTimeOffset.MaxValue &&
        row.ProviderCallSequence is long sequence && sequence > 0 && sequence < last;

    internal static bool HeldOrderResolved(ActionAuditLine row) =>
        row.ActionType != "end_turn" && row.OrderType != "OrderEmpireReady" &&
        (!row.IsTimeout || row.Outcome == OrderAudit.Applied) &&
        row.OrderResponse is not ("PendingUnverified" or "TimeoutPendingVerification") &&
        row.Outcome is OrderAudit.Applied or OrderAudit.Batch or OrderAudit.Rejected or OrderAudit.Meta;

    internal static bool HeldToolsComplete(IReadOnlyCollection<LlmCallAuditRecord> calls, IReadOnlyDictionary<long, int> received) =>
        calls.All(c => c.ReturnedToolDigests is { } digests &&
            digests.Length == received.GetValueOrDefault(c.CallSequence)) &&
        received.Keys.All(key => calls.Any(c => c.CallSequence == key && c.Succeeded));

    internal static bool HeldSeatComplete(TrialReplies trial, IReadOnlySet<int> terminal, int seat, int turn,
        int round, long sequence, int limit)
    {
        if (trial.Turn != turn || trial.Waves != 0 || trial.SchedulerWave != 0 || trial.Boundary != null ||
            trial.BeforeFirstReply || trial.OfficialContinuation || trial.Pending.Length != 0 ||
            trial.Interrupted.Count != 1 || !trial.Interrupted.TryGetValue(seat, out var pause) ||
            pause.Spent != round || !pause.Valid(seat, turn, limit) || terminal.Contains(seat) ||
            !trial.Seats.Contains(seat) || trial.Seats.Any(i => i != seat && !terminal.Contains(i)) ||
            trial.EarlierCalls.Count == 0 || trial.EarlierCalls[^1].CallSequence != sequence) return false;
        var actor = trial.EarlierCalls.Where(c => c.EmpireIndex == seat).ToArray();
        return actor.Length == round && actor[^1].CallSequence == sequence &&
            actor.Select(c => c.Round).SequenceEqual(Enumerable.Range(1, round)) &&
            trial.EarlierCalls.All(c => c.Turn == turn && c.PhaseKind == "Interactive" &&
                c.SubPhase == 1 && c.SubPhaseIndex == 1 && c.CallIndexWithinTurn == c.Round &&
                (c.CallSequence < sequence ? c.Succeeded : c.CallSequence == sequence && !c.Succeeded));
    }

    private sealed class HeldDecisionScan(HeldDecisionPermit permit)
    {
        private LlmCallAuditRecord? selected;
        private readonly Dictionary<long, int> received = new();

        internal void Begin(MatchManifestRecord saved, ArenaMatchConfig prior, ArenaMatchConfig config,
            TurnBarrierStatusDto state, int[] players, int turn, bool transition, bool providerHistory)
        {
            Require(!transition && !providerHistory && !prior.ResumeOnOfficialDeepSeek && !config.ResumeOnOfficialDeepSeek,
                "A held decision cannot change the provider or follow a provider change.");
            Require(saved.Status == "PausedForPlayerInput" && !saved.ConfirmedGameEnd && saved.GameResult == null &&
                saved.SameTurnWake == null && saved.LastRecordedTurn == turn && permit.Turn == turn &&
                players.Contains(permit.Seat) && permit.CallSequence == saved.TotalLlmCalls,
                "The permit does not name the last call of an active same-turn player pause.");
            Require(state.SnapshotReadable == true && string.IsNullOrEmpty(state.SnapshotUnavailableReason) &&
                !state.AllLlmEmpiresReady && state.Empires.All(e => !e.HasSubmittedEndTurnForCurrentTurn) &&
                config.RequireManualBattles && PlayerControlAudit.CurrentManualControl(state),
                "A readable manual player barrier is required for a new decision.");
        }

        internal void Observe(JsonElement row, long count) =>
            Require(HeldLedgerEntry(row, count, permit.CallSequence, permit.Turn),
                "Expected one empty final provider failure, no earlier failed calls and no replies this turn.");

        internal void SelectFailure(LlmCallAuditRecord row, int limit, bool recoverable)
        {
            Require(selected == null && HeldFailureMatches(row, permit.Seat, permit.Turn, permit.Round,
                permit.CallSequence, limit, recoverable),
                "The failed call is recoverable, ambiguous in scope, or out of remaining strategic rounds.");
            selected = row;
        }

        // TrialPauseBindings already matches each digest, receipt and order.
        // Count the recorded tools as well so an omitted read cannot reset a cap.
        internal void Tool(ToolCallAuditLine row)
        {
            if (!HeldToolSettled(row, permit.CallSequence) || row.ProviderCallSequence is not long sequence)
                throw new InvalidDataException("Pending tool or missing prior provider identity in the held turn.");
            received[sequence] = checked(received.GetValueOrDefault(sequence) + 1);
        }

        internal void Order(ActionAuditLine row) => Require(HeldOrderResolved(row),
            "A pending, unknown or release order prevents a new held decision.");

        internal void Finish(TrialReplies trial, IReadOnlySet<int> terminal, int limit, ArenaMatchConfig prior)
        {
            var failed = selected ?? throw new InvalidDataException("Missing final provider failure.");
            Require(ReferenceEquals(trial.EarlierCalls.LastOrDefault(), failed) &&
                HeldSeatComplete(trial, terminal, permit.Seat, permit.Turn, permit.Round, permit.CallSequence, limit),
                "Only the named unfinished seat may continue, with all other living end gates intact.");
            Require(HeldToolsComplete(trial.EarlierCalls, received),
                "The held turn is missing one or more returned tools.");
            // Consume only in memory and only after every original check, including Matches.
            Require(permit.ConsumeFailedRow(failed, limit, prior.ResolveProfileForEmpire(permit.Seat)),
                "The held decision permit does not confirm this failed provider call.");
        }
    }
}
