using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator;

// A checkpoint covers one held turn only. The scan ordinal includes empty
// probes. Only sessions that began a round are listed as charged seats.
public sealed record WakeSeatCharge(int Wave, int Seat, string Kind);
public sealed record WakeReadStop(int Seat, int Frame, long Observation, DateTimeOffset CapturedAtUtc);
public sealed record WakeUsageCheckpoint(int Turn, int Through, WakeSeatCharge[] Charges, string CallsSha256)
{
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public WakeReadStop? BeforeFirst { get; init; }
}

public sealed partial class MatchManifestRecord
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public WakeUsageCheckpoint? SameTurnWake { get; set; }

    // Selected by the original compressed handoff. A legacy trial that later
    // acquires an index digest cannot acquire undocumented earlier admissions.
    [JsonIgnore]
    internal bool TrackWakeAdmissions { get; set; }
}

public sealed partial class MatchTelemetryRecorder
{
    // Keep scalar call coordinates only. Two seats in a wave can commit in
    // either order, so the physical order of their JSON lines is insignificant.
    private readonly record struct WakeCall(long Sequence, int Turn, int Seat, int Phase,
        int PhaseIndex, int Round, int Index, bool Succeeded)
    {
        internal static WakeCall From(LlmCallAuditRecord row) => new(row.CallSequence, row.Turn, row.EmpireIndex,
            row.SubPhase, row.SubPhaseIndex, row.Round, row.CallIndexWithinTurn, row.Succeeded);
    }

    private sealed class WakeScans(int turn)
    {
        internal readonly int Turn = turn;
        internal readonly List<WakeCall> Calls = [];
        internal readonly List<WakeSeatCharge> Charges = [];
        internal int Through;
        internal bool Discontinuous;
        internal WakeReadStop? Stop;
        internal bool MultipleStops;
    }

    private WakeUsageCheckpoint? _previousWake;
    private WakeScans? _currentWake;

    private WakeScans WakeFor(int turn)
    {
        if (_currentWake == null || _currentWake.Turn != turn) _currentWake = new(turn);
        return _currentWake;
    }

    // The full seat page belongs to the admission attempt. A missing later
    // register is neither a live roster nor a vote. Never grant a new scan.
    internal void NoteUnstartedWake(TurnMetaAndVictoryState m)
    {
        lock (_fileLock)
        {
            if (!_manifest.TrackWakeAdmissions || _manifest.LastRecordedTurn != m.Turn ||
                _manifest.GameId != m.GameId || _manifest.LastLoadId != m.LoadId ||
                m.BridgeVersion != ArenaRelease.Current || !m.IsAlive || m.IsReady != false ||
                m.EmpireIndex < 0 || m.EmpireIndex >= m.NumberOfMajorEmpires || m.EmpireGuid == 0 ||
                m.SandboxFrame < 0 || m.SeatObservationSequence is not long observation || observation <= 0 ||
                m.CapturedAtUtc == default || m.CapturedAtUtc.Offset != TimeSpan.Zero ||
                m.CapturedAtUtc > DateTimeOffset.UtcNow) return;
            var scan = WakeFor(m.Turn);
            if (scan.Stop != null) scan.MultipleStops = true;
            scan.Stop = new(m.EmpireIndex, m.SandboxFrame, observation, m.CapturedAtUtc);
        }
    }

    // AccumulateTurnCall covers both the first recording and RestoreOpeningCounts.
    // The restored rows rebuild the call projection, never the admission class.
    private void KeepWakeCall(LlmCallAuditRecord row)
    {
        if (_manifest.TrackWakeAdmissions && row.PhaseKind == "WakeUp")
            WakeFor(row.Turn).Calls.Add(WakeCall.From(row));
    }

    internal void KeepWakeScan(int turn, int wave,
        IReadOnlyList<(int Seat, ArenaMatchRunner.WakeUpWaveKind Kind, int SeatRegularWave)> charged)
    {
        if (!_manifest.TrackWakeAdmissions) return;
        lock (_fileLock)
        {
            var run = WakeFor(turn);
            int previous = run.Through > 0 ? run.Through : _previousWake?.Turn == turn ? _previousWake.Through : 0;
            // Never replace a worker's exception in the scheduler's finally.
            // A gap must instead prevent publication of a resumable checkpoint.
            if (wave != previous + 1) run.Discontinuous = true;
            foreach (var entry in charged.OrderBy(x => x.Seat))
                run.Charges.Add(new(wave, entry.Seat, entry.Kind.ToString()));
            run.Through = wave;
        }
    }

    private static string WakeDigest(IEnumerable<WakeCall> calls) => Convert.ToHexString(SHA256.HashData(
        JsonSerializer.SerializeToUtf8Bytes(calls.OrderBy(c => c.Sequence).ToArray())));

    internal static string WakeCallDigest(IEnumerable<LlmCallAuditRecord> rows) =>
        WakeDigest(rows.Where(c => c.PhaseKind == "WakeUp").Select(WakeCall.From));

    private WakeUsageCheckpoint? CurrentWakeUsage()
    {
        if (!_manifest.TrackWakeAdmissions || _manifest.LastRecordedTurn is not int turn) return null;
        var prior = _previousWake?.Turn == turn ? _previousWake : null;
        // A prior failed read cannot be offered as the cause of a new pause.
        if (prior?.BeforeFirst != null)
            prior = prior.Through == 0 ? null : prior with { BeforeFirst = null };
        if (_currentWake is not { } current || current.Turn != turn) return prior;
        if (current.Discontinuous) throw InvalidPauseIndex();
        if (_manifest.Status == "PausedForPlayerInput" && current.Stop != null && !current.MultipleStops &&
            current.Calls.Count == 0 && current.Charges.Count == 0 && prior?.Charges.Length is null or 0)
        {
            int through = prior == null ? current.Through : Math.Max(current.Through, prior.Through);
            return new(turn, through, [], WakeDigest(current.Calls)) { BeforeFirst = current.Stop };
        }
        if (current.Through == 0) return prior;
        WakeSeatCharge[] entries = prior == null ? [.. current.Charges] : [.. prior.Charges, .. current.Charges];
        return new(turn, current.Through, entries, WakeDigest(current.Calls));
    }

    // Leave the previous digest exactly intact when the turn has no wake data.
    private static string WithWakeDigest(string indexHash, WakeUsageCheckpoint? wake) =>
        wake == null ? indexHash : Convert.ToHexString(SHA256.HashData(
            JsonSerializer.SerializeToUtf8Bytes(new { Index = indexHash, Wake = wake })));

    // Recheck the compact projection on the existing transport ledger pass,
    // before a Running manifest or a provider change can be published.
    private void RecheckWakeLedger(List<WakeCall> rows)
    {
        if (_manifest.SameTurnWake is not { } held)
        {
            if (rows.Count != 0) throw InvalidPauseIndex();
            return;
        }
        if (held.CallsSha256 != WakeDigest(rows)) throw InvalidPauseIndex();
        var starts = rows.Where(r => r.Round == 1).Select(r => (r.PhaseIndex - 1, r.Seat))
            .OrderBy(x => x.Item1).ThenBy(x => x.Seat);
        if (!starts.SequenceEqual(held.Charges.Select(c => (c.Wave, c.Seat)))) throw InvalidPauseIndex();
    }

    // Check raw keys before case-insensitive DTO conversion. Missing fields,
    // explicit nulls, aliases and duplicate properties cannot supply defaults.
    private static void CheckWakeShape(JsonElement root, bool anchored)
    {
        var value = PauseKey(root, nameof(MatchManifestRecord.SameTurnWake));
        if (value.ValueKind == JsonValueKind.Undefined) return;
        static bool Number(JsonElement obj, string key, out int n)
        {
            n = -1;
            return obj.TryGetProperty(key, out var field) && field.ValueKind == JsonValueKind.Number &&
                field.TryGetInt32(out n) && n >= 0;
        }
        var stopped = PauseKey(value, nameof(WakeUsageCheckpoint.BeforeFirst));
        bool waiting = stopped.ValueKind != JsonValueKind.Undefined;
        if (!anchored || !IsSameTurnPause(PauseKey(root, "Status")) ||
            value.ValueKind != JsonValueKind.Object || value.EnumerateObject().Count() != (waiting ? 5 : 4) ||
            !Number(root, "LastRecordedTurn", out int held) || !Number(value, "Turn", out int turn) || held != turn ||
            !Number(value, "Through", out int scan) || scan > 65 || scan == 0 && !waiting ||
            !value.TryGetProperty("CallsSha256", out var hash) || hash.ValueKind != JsonValueKind.String ||
            !IsHex64(hash.GetString()) || !value.TryGetProperty("Charges", out var list) || list.ValueKind != JsonValueKind.Array)
            throw InvalidPauseIndex();
        if (waiting && (PauseKey(root,"Status").GetString()!="PausedForPlayerInput" || list.GetArrayLength()!=0 ||
            stopped.ValueKind!=JsonValueKind.Object || stopped.EnumerateObject().Count()!=4 ||
            !Number(stopped,"Seat",out _) || !Number(stopped,"Frame",out _) ||
            !stopped.TryGetProperty("Observation",out var raw) || raw.ValueKind!=JsonValueKind.Number ||
            !raw.TryGetInt64(out long obs) || obs<=0 ||
            !stopped.TryGetProperty("CapturedAtUtc",out var clock) || clock.ValueKind!=JsonValueKind.String ||
            !clock.TryGetDateTimeOffset(out var at) || at==default || at.Offset!=TimeSpan.Zero))
            throw InvalidPauseIndex();
        int previousWave = 0, previousSeat = -1;
        foreach (var item in list.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object || item.EnumerateObject().Count() != 3 ||
                !Number(item, "Wave", out int wave) || wave < 1 || wave > scan || wave < previousWave ||
                !Number(item, "Seat", out int seat) || wave == previousWave && seat <= previousSeat ||
                !item.TryGetProperty("Kind", out var kind) || kind.ValueKind != JsonValueKind.String ||
                kind.GetString() is not ("Regular" or "Tactical")) throw InvalidPauseIndex();
            (previousWave, previousSeat) = (wave, seat);
        }
    }
}
