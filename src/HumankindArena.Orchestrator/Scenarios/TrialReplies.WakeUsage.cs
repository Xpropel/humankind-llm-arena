using System.Text.Json;
using HumankindArena.Recording;

namespace HumankindArena.Orchestrator;

internal sealed partial record TrialReplies
{
    // Waves remains the last observed reply phase for the tactical evidence
    // check. Empty scans use up scan ordinals, never a class or a seat charge.
    internal int? ScannedThrough { get; init; }
    private bool BeforeFirstReply { get; init; }
    internal int SchedulerWave => ScannedThrough is int scan ? scan : Waves;

    private const string WakeError =
        "Cannot verify the interrupted turn's wake admissions and call ledger. No reply budget was restored.";

    private static LlmCallAuditRecord ReadTurnCall(JsonElement row, int? schema)
    {
        var call = LlmCallAuditRecord.ReadChecked(row);
        if (schema == null || call.PhaseKind != "WakeUp") return call;
        ValidateWakeFields(row, call);
        return call;
    }

    internal static void ValidateWakeFields(JsonElement row, LlmCallAuditRecord call)
    {
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        Require(row.EnumerateObject().All(p => names.Add(p.Name.Trim())) &&
            row.TryGetProperty(nameof(call.PhaseKind), out var phase) && phase.GetString() == "WakeUp" &&
            row.TryGetProperty(nameof(call.EmpireIndex), out _) && row.TryGetProperty(nameof(call.Turn), out _) &&
            row.TryGetProperty(nameof(call.CallSequence), out _) && row.TryGetProperty(nameof(call.SubPhase), out _) &&
            row.TryGetProperty(nameof(call.SubPhaseIndex), out _) && row.TryGetProperty(nameof(call.Round), out _) &&
            row.TryGetProperty(nameof(call.CallIndexWithinTurn), out _) && row.TryGetProperty(nameof(call.Succeeded), out _),
            WakeError);
    }

    internal static (int Regular, int Tactical, Dictionary<int, int> Seats, int Through) RecoverWakeUsage(
        ArenaMatchConfig config, MatchManifestRecord saved, int? referenceSchema, int turn, int lastReply,
        IReadOnlyList<LlmCallAuditRecord> calls, IReadOnlySet<(int Seat, int SubPhase)>? battleActions)
    {
        // A legacy compressed trial can acquire an index seal when it pauses
        // again. Only the immutable original handoff selects recorded classes.
        if (referenceSchema == null)
        {
            Require(saved.SameTurnWake == null, WakeError);
            var old = ComputeSpentWakeUpWaves(config, calls, battleActions);
            return (old.RegularWaves, old.TacticalWaves, old.SeatRegularWaves, lastReply);
        }

        // ValidateResume has already checked the raw schema and index binding.
        Require(referenceSchema == 1 && saved.SameTurnIndexSchema == 1 &&
            saved.ActionViewEncoding == ActionPageCodec.EncodingName &&
            saved.Status is ("PausedForPlayerInput" or "PausedProviderOutage") &&
            saved.LastRecordedTurn == turn && saved.SameTurnIndexSha256 is { Length: 64 }, WakeError);
        if (saved.SameTurnWake is not { } checkpoint)
        {
            Require(lastReply == 0 && !calls.Any(c => c.PhaseKind == "WakeUp"), WakeError);
            return (0, 0, new(), 0);
        }

        Require(checkpoint.Turn == turn && checkpoint.Through >= (checkpoint.BeforeFirst==null ? 1 : 0) &&
            (checkpoint.BeforeFirst==null || lastReply==0 && checkpoint.Charges.Length==0) &&
            checkpoint.Through >= lastReply &&
            checkpoint.Through < ArenaMatchRunner.ReplyAllowance(config) &&
            checkpoint.CallsSha256 == MatchTelemetryRecorder.WakeCallDigest(calls), WakeError);

        // The normal reader also requires the original opening roster, explicit
        // decisions, ordered phases and a confirmed action in the last reply.
        // Within a wave different seats can finish and append in either order.
        var rounds = new Dictionary<(int Wave, int Seat), (int Round, long Sequence)>();
        var sequences = new HashSet<long>();
        int maxRounds = Math.Max(4, Math.Clamp(config.TacticalWakeUpRounds, 1, 40));
        int latest = 0;
        long earlierMax = 0, latestMax = 0;
        foreach (var call in calls)
        {
            Require(call.Turn == turn && call.CallSequence > 0 && call.CallSequence > saved.TotalLlmCalls - calls.Count &&
                call.CallSequence <= saved.TotalLlmCalls &&
                sequences.Add(call.CallSequence), WakeError);
            if (call.PhaseKind != "WakeUp")
            {
                Require(latest == 0 && call.PhaseKind == "Interactive", WakeError);
                latestMax = Math.Max(latestMax, call.CallSequence);
                continue;
            }

            int phase = call.SubPhaseIndex;
            Require(call.Succeeded && phase >= 2 && phase <= checkpoint.Through + 1 &&
                phase == call.SubPhase && phase - 1 >= latest &&
                call.EmpireIndex >= 0 && call.EmpireIndex < config.EmpireCount &&
                call.CallIndexWithinTurn == EmpireTurnToolSession.ComputeCallIndexWithinTurn(phase,
                    call.Round, maxRounds, config.PlayerRoundsPerTurn, config.TacticalWakeUpRounds), WakeError);
            if (phase - 1 != latest)
            {
                earlierMax = latestMax;
                latest = phase - 1;
            }
            var key = (latest, call.EmpireIndex);
            var previous = rounds.GetValueOrDefault(key);
            Require(call.Round == previous.Round + 1 && call.Round <= maxRounds &&
                call.CallSequence > previous.Sequence && call.CallSequence > earlierMax, WakeError);
            latestMax = Math.Max(latestMax, call.CallSequence);
            rounds[key] = (call.Round, call.CallSequence);
        }

        Require(latest == lastReply && checkpoint.Charges.Length == rounds.Count, WakeError);
        var perSeat = new Dictionary<int, int>();
        int regular = 0, tactical = 0;
        int normalLimit = ArenaMatchRunner.ComputeEffectiveWakeUpWaveCap(config);
        int tacticalLimit = ArenaMatchRunner.ComputeTacticalWakeUpWaveCap(config);
        foreach (var wave in checkpoint.Charges.GroupBy(a => a.Wave))
        {
            var slots = new List<(int Seat, ArenaMatchRunner.WakeUpWaveKind Kind, int SeatRegularWave)>();
            var charged = new HashSet<int>();
            foreach (var entry in wave)
            {
                int seat = entry.Seat;
                Require(charged.Add(seat) && rounds.Remove((wave.Key, seat)), WakeError);
                int next = perSeat.GetValueOrDefault(seat) + 1;
                var kind = entry.Kind switch
                {
                    "Regular" when next <= normalLimit => ArenaMatchRunner.WakeUpWaveKind.Regular,
                    "Tactical" when tactical < tacticalLimit => ArenaMatchRunner.WakeUpWaveKind.Tactical,
                    _ => throw new InvalidDataException(WakeError)
                };
                slots.Add((seat, kind, next));
            }
            (regular, tactical) = ArenaMatchRunner.ApplyAttemptedWakeUpWaveQuota(
                regular, tactical, perSeat, slots, charged);
        }
        Require(rounds.Count == 0, WakeError);
        return (regular, tactical, perSeat, checkpoint.Through);
    }
}
