using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator;

public sealed partial class MatchManifestRecord
{
    // The existing atomic manifest publication commits the observation with Paused.
    // Resuming removes it from the running manifest. Every new pause replaces it.
    private JsonElement? _soleSurvivorPause;
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public JsonElement? SoleSurvivorPause
    {
        get => Status == "Paused" && !ConfirmedGameEnd && GameResult == null ? _soleSurvivorPause : null;
        set => _soleSurvivorPause = value;
    }
}

// Operator-only projection of the already checked controller reads. No player
// page, spectator grid, name, private decision, or load identifier is copied.
internal static class SurvivorPauseProof
{
    internal sealed record Seat(int EmpireIndex, bool IsAlive, bool? IsReady);
    internal sealed record Reading(string ScopeSha256, int Turn, int Frame, DateTimeOffset CapturedAtUtc,
        string EndGameStatus, Seat[] Seats);
    internal sealed record Control(int EmpireIndex, bool IsAlive, bool? IsEngineReady,
        bool IsLlmControlled, bool HasSubmittedEndTurnForCurrentTurn);
    // The barrier reports a frame only. Do not substitute either overview's UTC.
    internal sealed record Register(string ScopeSha256, int Turn, int Frame, bool? SnapshotReadable,
        bool BarrierEnabled, bool AllLlmEmpiresReady, Control[] Seats);
    internal sealed record Readings(string PluginVersion, int NumberOfMajorEmpires, int Survivor,
        Reading Following, Reading Compact, Reading Full, Register Barrier);
    private sealed record Payload(int Schema, string Kind, bool ConfirmsNativeVictory,
        string BoundaryPauseSha256, Readings Observations);
    private sealed record Envelope(Payload Data, string Sha256);

    private static string Digest<T>(T value) =>
        Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(value)));
    private static string Scope(string game, string load) => Digest(new { GameId = game, LoadId = load });
    private static Seat[] Project(IEnumerable<EmpireSummaryDto> rows) => rows.OrderBy(x => x.EmpireIndex)
        .Select(x => new Seat(x.EmpireIndex, x.IsAlive, x.IsReady)).ToArray();
    private static Reading Read(GameOverviewDto g) => new(Scope(g.GameId, g.LoadId), g.ReadTurn(), g.ReadFrame(),
        g.CapturedAtUtc, g.EndGameStatus, Project(g.MajorEmpires));

    internal static Readings Capture(GameOverviewDto following, GameOverviewDto compact,
        ArenaMatchRunner.SeatOpening opening, TurnBarrierStatusDto barrier)
    {
        if (barrier is not { Turn: int turn, SandboxFrame: int frame } ||
            turn != opening.Game.ReadTurn() || frame < opening.Game.ReadFrame())
            throw new InvalidDataException("Missing or inconsistent barrier clock for the sole-survivor pause.");

        return new(opening.Game.PluginVersion, opening.Game.ReadSeatCount(), opening.Living.Single().EmpireIndex,
            Read(following), Read(compact), Read(opening.Game),
            new(Scope(barrier.GameId, barrier.LoadId), turn, frame,
                barrier.SnapshotReadable, barrier.BarrierEnabled, barrier.AllLlmEmpiresReady,
                barrier.Empires.OrderBy(x => x.EmpireIndex).Select(x => new Control(x.EmpireIndex,
                    x.IsAlive, x.IsEngineReady, x.IsLlmControlled, x.HasSubmittedEndTurnForCurrentTurn)).ToArray()));
    }

    // SHA-256 covers Data as a compact UTF-8 JsonElement in declaration order.
    // It detects changes relative to the published manifest. It is not a signature.
    private static string BodyDigest(Payload data) => Digest(JsonSerializer.SerializeToElement(data));

    internal static JsonElement Seal(Readings readings, string pauseHash)
    {
        var data = new Payload(1, "SoleSurvivorObservation", false, pauseHash, readings);
        return JsonSerializer.SerializeToElement(new Envelope(data, BodyDigest(data)));
    }

    // Offline only. Supply the original verified TrialBoundaryPause and its last
    // journal row. A null result never affects control, recovery, ranking or scoring.
    internal static int? Review(MatchManifestRecord saved, TrialBoundaryPause pause, TurnMetricLine metric)
    {
        if (saved.Status != "Paused" || saved.ConfirmedGameEnd || saved.GameResult != null ||
            saved.RedactedConfig is not { PauseOnSoleSurvivor: true } policy ||
            saved.SoleSurvivorPause is not { ValueKind: JsonValueKind.Object } raw ||
            saved.BoundaryPauseSha256 is not { Length: 64 } hash || saved.RunId != pause.RunId ||
            string.IsNullOrWhiteSpace(pause.GameId) || string.IsNullOrWhiteSpace(pause.LoadId) ||
            saved.GameId != pause.GameId || saved.LastLoadId != pause.LoadId ||
            pause.NextTurn < 2 || saved.LastRecordedTurn != pause.NextTurn - 1 ||
            saved.StandingsObservedTurn != pause.NextTurn || saved.StandingsObservedFrame != pause.NextFrame ||
            metric.Played != true || metric.Turn != saved.LastRecordedTurn || metric.Following is not { } next ||
            next.Turn != pause.NextTurn || next.Frame != pause.NextFrame || Digest(pause) != hash)
            return null;

        Envelope? proof;
        try { proof = raw.Deserialize<Envelope>(); }
        catch (JsonException)
        {
            Console.Error.WriteLine("[SurvivorPauseProof] Invalid observation JSON. The pause could not be verified.");
            return null;
        }
        // Reject duplicate, extra and missing members, including defaulted flags.
        if (proof?.Data is not { Schema: 1, Kind: "SoleSurvivorObservation", ConfirmsNativeVictory: false,
                Observations: { } o } data || data.BoundaryPauseSha256 != hash || BodyDigest(data) != proof.Sha256 ||
            !JsonSerializer.SerializeToUtf8Bytes(raw).AsSpan().SequenceEqual(
                JsonSerializer.SerializeToUtf8Bytes(JsonSerializer.SerializeToElement(proof))))
            return null;

        int n = o.NumberOfMajorEmpires, id = o.Survivor;
        if (n is < 2 or > 10 || id < 0 || id >= n || n != saved.NumberOfMajorEmpires || n != policy.EmpireCount ||
            string.IsNullOrWhiteSpace(o.PluginVersion) || o.PluginVersion != saved.PluginVersion ||
            o.Following == null || o.Compact == null || o.Full == null ||
            o.Barrier is not { SnapshotReadable: true, BarrierEnabled: true, AllLlmEmpiresReady: false } barrier)
            return null;
        string scope = Scope(pause.GameId, pause.LoadId);
        int[] all = Enumerable.Range(0, n).ToArray();
        bool Valid(Reading r) => r.Turn == pause.NextTurn && r.ScopeSha256 == scope && r.Frame >= 0 &&
            r.CapturedAtUtc != default && r.CapturedAtUtc.Offset == TimeSpan.Zero &&
            r.EndGameStatus is ("NotEnded" or "LastTurn") && r.Seats?.Length == n &&
            r.Seats.All(x => x != null) && r.Seats.Select(x => x.EmpireIndex).SequenceEqual(all);
        if (!Valid(o.Following) || !Valid(o.Compact) || !Valid(o.Full) ||
            o.Following.Frame != next.Frame || o.Following.EndGameStatus != next.Status ||
            next.Empires == null || next.Empires.Any(x => x == null) ||
            saved.LatestStandings == null || saved.LatestStandings.Any(x => x == null) ||
            !Project(next.Empires).SequenceEqual(o.Following.Seats) ||
            !Project(saved.LatestStandings).SequenceEqual(o.Following.Seats) ||
            o.Following.Frame > o.Compact.Frame || o.Following.CapturedAtUtc > o.Compact.CapturedAtUtc ||
            o.Following.CapturedAtUtc == o.Compact.CapturedAtUtc &&
                (o.Following.Frame != o.Compact.Frame || !o.Following.Seats.SequenceEqual(o.Compact.Seats)) ||
            o.Compact.Frame > o.Full.Frame || o.Compact.CapturedAtUtc >= o.Full.CapturedAtUtc ||
            !o.Following.Seats[id].IsAlive || o.Compact.Seats.Any(x => x.IsAlive != (x.EmpireIndex == id)) ||
            o.Full.Seats.Any(x => x.IsAlive != (x.EmpireIndex == id)) || o.Full.Seats[id].IsReady != false)
            return null;
        if (barrier.ScopeSha256 != scope || barrier.Turn != pause.NextTurn || barrier.Frame < o.Full.Frame ||
            barrier.Seats?.Length != n || barrier.Seats.Any(x => x == null) ||
            !barrier.Seats.Select(x => x.EmpireIndex).SequenceEqual(all) ||
            barrier.Seats.Any(x => x.IsAlive != (x.EmpireIndex == id)) ||
            barrier.Seats[id] is not { IsLlmControlled: true, IsEngineReady: false, HasSubmittedEndTurnForCurrentTurn: false })
            return null;
        var held = barrier.Seats.Where(x => x.IsLlmControlled).Select(x => x.EmpireIndex).ToArray();
        if (pause.Memories == null || pause.Memories.Any(x => x == null) ||
            !held.SequenceEqual(pause.Memories.Select(x => x.Seat).Order()) ||
            policy.PlayerSeats != null && (!policy.PlayerSeats.Order().SequenceEqual(all) || !held.SequenceEqual(all)) ||
            metric.Empires == null || metric.Empires.Any(x => x == null || x.IsAlive && !held.Contains(x.EmpireIndex)) ||
            !metric.Empires.Select(x => x.EmpireIndex).Order().SequenceEqual(all) ||
            metric.Empires.Any(x => !x.IsAlive && o.Following.Seats[x.EmpireIndex].IsAlive))
            return null;
        return id;
    }
}
