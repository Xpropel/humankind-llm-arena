using System.Security.Cryptography;
using System.Text.Json;

namespace HumankindArena.Orchestrator;

// Historical evidence only. No live client, permit, recording directory or recovery entry point.
// The caller supplies independent, previously checked pins. None may be inferred from the claim.
internal static partial class HeldDecisionHistory
{
    internal sealed record Pins(string Game, string Load, string Run, int Turn, int Seat, int Round, long Sequence,
        int RoundLimit, int Frame, long PriorObservation, DateTimeOffset FailedAt, string RequestHash,
        string ManifestSha, string CallsSha, string PriorArchiveSha, string InventorySha, string CertificateSha256,
        TrialBuild SourceBuild, TrialBuild ControllerBuild);

    // Keep the original UTF-8 bytes including line endings. Pass the full committed journals.
    // The caller owns these buffers. No input bytes, identifiers or free text escape in the finding.
    internal sealed record Evidence(ReadOnlyMemory<byte> Claim, ReadOnlyMemory<byte> Send,
        ReadOnlyMemory<byte> Continuations, ReadOnlyMemory<byte> Calls,
        ReadOnlyMemory<byte> FailedRequest, ReadOnlyMemory<byte> NewRequest);

    internal enum Status { MissingEvidence, Conflict, SendReceiptOnly, HistoricalDecisionRecorded }
    internal enum Stage { Inputs, Pins, Claim, Send, Continuation, RequestBytes, Calls, Prefix, Previous,
        Failure, NewDecision, LaterRows, Complete }
    // RecoveredHttp502 counts earlier HTTP 502 attempts followed by a successful final response.
    // The count is not a usage estimate. The previous actor round is also identified separately.
    internal sealed record Finding(Status State, Stage Check, int? RecoveredHttp502 = null, bool? FailedUsageUnknown = null,
        bool? PreviousRoundRecovered502 = null)
    {
        internal int ExecutionCredit => 0;
        internal int ResearchCredit => 0;
        internal bool MatchedTrial => false;
        internal bool CanResume => false;
    }

    private static string Sha(ReadOnlyMemory<byte> data) => Convert.ToHexString(SHA256.HashData(data.Span));
    private static bool Hex(string? value) => value is { Length: 64 } && value.All(char.IsAsciiHexDigit);
    private static bool Module(string? value) => Guid.TryParseExact(value, "N", out var id) && id != Guid.Empty;
    private static bool Utc(DateTimeOffset at) => at != default && at.Offset == TimeSpan.Zero;
    private static bool Has(JsonElement obj, params string[] names) =>
        obj.ValueKind == JsonValueKind.Object && names.All(n => obj.TryGetProperty(n, out _));
    private static bool Exact(JsonElement obj, params string[] names) =>
        Has(obj, names) && obj.EnumerateObject().Count() == names.Length;
    private static bool Unique(JsonElement obj)
    {
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        return obj.ValueKind == JsonValueKind.Object && obj.EnumerateObject().All(p =>
            p.Name == p.Name.Trim() && names.Add(p.Name));
    }
    private static bool Build(JsonElement obj, TrialBuild expected) =>
        Exact(obj, "Game", "Contracts", "Host", "Client", "ManualsSha256") &&
        Exact(obj.GetProperty("Game"), "Bridge", "Contracts", "Simulation") &&
        expected.Matches(obj.Deserialize<TrialBuild>());

    private static bool Bound(Pins p) =>
        !string.IsNullOrWhiteSpace(p.Game) && !string.IsNullOrWhiteSpace(p.Load) && !string.IsNullOrWhiteSpace(p.Run) &&
        p.Turn > 0 && p.Seat >= 0 && p.Round > 1 && p.Round < p.RoundLimit && p.RoundLimit <= 100 &&
        p.Sequence > 1 && p.Sequence < long.MaxValue && p.Frame > 0 && p.PriorObservation > 0 && Utc(p.FailedAt) &&
        Hex(p.RequestHash) && Hex(p.ManifestSha) && Hex(p.CallsSha) && Hex(p.PriorArchiveSha) &&
        Hex(p.InventorySha) && Hex(p.CertificateSha256) &&
        p.SourceBuild is { } old && p.ControllerBuild is { } next && old.Matches(old) && next.Matches(next) &&
        Module(old.Host) && Module(next.Host) && !old.Host.Equals(next.Host, StringComparison.OrdinalIgnoreCase) &&
        TrialBuild.SameGame(old.Game, next.Game) && old.Contracts == next.Contracts && Module(old.Client) &&
        old.Client == next.Client && Hex(old.ManualsSha256) && old.ManualsSha256 == next.ManualsSha256;

    private static bool Claim(JsonElement x, Pins p, out DateTimeOffset when)
    {
        when = default;
        return Exact(x, "Schema", "Time", "Action", "Game", "Load", "Run", "Turn", "Seat", "Round",
            "CallSequence", "RequestSha256", "ManifestSha", "CallsSha", "PriorArchiveSha", "InventorySha",
            "CertificateSha256", "SourceBuild", "ControllerBuild", "UsageUnknown", "MatchedTrial", "ResumeAt",
            "ResearchCredit") &&
            x.GetProperty("Schema").GetInt32() == 1 && x.GetProperty("Action").ValueEquals("AbandonUnansweredSend") &&
            x.GetProperty("Game").ValueEquals(p.Game) && x.GetProperty("Load").ValueEquals(p.Load) &&
            x.GetProperty("Run").ValueEquals(p.Run) && x.GetProperty("Turn").GetInt32() == p.Turn &&
            x.GetProperty("Seat").GetInt32() == p.Seat && x.GetProperty("Round").GetInt32() == p.Round &&
            x.GetProperty("CallSequence").GetInt64() == p.Sequence && x.GetProperty("ResumeAt").GetInt32() == p.Round + 1 &&
            x.GetProperty("RequestSha256").ValueEquals(p.RequestHash) && x.GetProperty("ManifestSha").ValueEquals(p.ManifestSha) &&
            x.GetProperty("CallsSha").ValueEquals(p.CallsSha) && x.GetProperty("PriorArchiveSha").ValueEquals(p.PriorArchiveSha) &&
            x.GetProperty("InventorySha").ValueEquals(p.InventorySha) && x.GetProperty("CertificateSha256").ValueEquals(p.CertificateSha256) &&
            Build(x.GetProperty("SourceBuild"), p.SourceBuild) && Build(x.GetProperty("ControllerBuild"), p.ControllerBuild) &&
            x.GetProperty("UsageUnknown").ValueKind == JsonValueKind.True &&
            x.GetProperty("MatchedTrial").ValueKind == JsonValueKind.False && x.GetProperty("ResearchCredit").GetInt32() == 0 &&
            x.GetProperty("Time").TryGetDateTimeOffset(out when) && Utc(when) && when > p.FailedAt;
    }

    private static bool Stamp(JsonElement value) =>
        Exact(value, "Schema", "Turn", "Seat", "Frame", "SeatObservation", "CapturedAtUtc");

    private static bool Send(JsonElement x, Pins p, Evidence data, DateTimeOffset claimTime, out DateTimeOffset when,
        out DecisionViewStamp? view)
    {
        view = null;
        when = default;
        if (!Exact(x, "Schema", "Time", "ClaimSha256", "Turn", "Seat", "Round", "NextSequence", "PriorFailedSequence",
            "PriorUsageUnknown", "NewRequestSha256", "NewView", "State", "ResearchCredit") ||
            !Stamp(x.GetProperty("NewView"))) return false;
        view = x.GetProperty("NewView").Deserialize<DecisionViewStamp>();
        return x.GetProperty("Schema").GetInt32() == 1 && x.GetProperty("State").ValueEquals("AuthorizedBeforeSend") &&
            x.GetProperty("ClaimSha256").ValueEquals(Sha(data.Claim)) && x.GetProperty("Turn").GetInt32() == p.Turn &&
            x.GetProperty("Seat").GetInt32() == p.Seat && x.GetProperty("Round").GetInt32() == p.Round + 1 &&
            x.GetProperty("NextSequence").GetInt64() == p.Sequence + 1 &&
            x.GetProperty("PriorFailedSequence").GetInt64() == p.Sequence &&
            x.GetProperty("PriorUsageUnknown").ValueKind == JsonValueKind.True && x.GetProperty("ResearchCredit").GetInt32() == 0 &&
            x.GetProperty("Time").TryGetDateTimeOffset(out when) && Utc(when) && view is { Schema: 1 } &&
            view.Seat == p.Seat && view.Turn == p.Turn && view.Frame >= p.Frame && view.SeatObservation > p.PriorObservation &&
            Utc(view.CapturedAtUtc) && view.CapturedAtUtc > claimTime && when >= view.CapturedAtUtc;
    }

    private static ReadOnlyMemory<byte> Line(ReadOnlyMemory<byte> journal, ref int start)
    {
        int offset = journal.Span[start..].IndexOf((byte)'\n');
        if (offset <= 0) throw new InvalidDataException();
        var body = journal.Slice(start, offset);
        start += offset + 1;
        if (body.Span[^1] == '\r') body = body[..^1];
        if (body.IsEmpty || body.Span.Contains((byte)'\r')) throw new InvalidDataException();
        return body;
    }

    private static bool Continuation(ReadOnlyMemory<byte> journal, Pins p, DecisionViewStamp view, DateTimeOffset send)
    {
        // No continuation existed before the claim. The first row must be this migration.
        int position = 0;
        using var first = JsonDocument.Parse(Line(journal, ref position));
        var x = first.RootElement;
        string[] pending = ["Pending", "TacticalPending", "DraftPending", "ClosingPending", "ReviewPending",
            "TacticalContinuationSeats"];
        if (!Exact(x, "Turn", "Waves", "OriginalOpeningFrame", "ResumeFrame", "GameId", "LoadId",
            "Pending", "TacticalPending", "DraftPending", "ClosingPending", "ReviewPending",
            "TacticalContinuationSeats", "Build", "Time") ||
            x.GetProperty("Turn").GetInt32() != p.Turn || x.GetProperty("Waves").GetInt32() != 0 ||
            x.GetProperty("OriginalOpeningFrame").GetInt32() < 0 ||
            x.GetProperty("OriginalOpeningFrame").GetInt32() > p.Frame || x.GetProperty("ResumeFrame").GetInt32() != view.Frame ||
            !x.GetProperty("GameId").ValueEquals(p.Game) || !x.GetProperty("LoadId").ValueEquals(p.Load) ||
            !Build(x.GetProperty("Build"), p.ControllerBuild) || pending.Any(k => x.GetProperty(k).GetArrayLength() != 0) ||
            !x.GetProperty("Time").TryGetDateTimeOffset(out var time) || !Utc(time) || time < view.CapturedAtUtc || time > send)
            return false;
        while (position < journal.Length)
        {
            using var later = JsonDocument.Parse(Line(journal, ref position));
            var row = later.RootElement;
            if (!Unique(row) || row.GetProperty("Turn").GetInt32() < p.Turn ||
                !row.GetProperty("Time").TryGetDateTimeOffset(out var at) || !Utc(at) || at <= send) return false;
        }
        return true;
    }

    internal static Finding Review(Pins? pins, Evidence? data)
    {
        if (pins == null || data == null || data.Claim.IsEmpty || data.Send.IsEmpty || data.Continuations.IsEmpty ||
            data.Calls.IsEmpty || data.FailedRequest.IsEmpty) return new(Status.MissingEvidence, Stage.Inputs);
        var stage = Stage.Pins;
        try
        {
            if (!Bound(pins)) return new(Status.Conflict, stage);
            stage = Stage.Claim;
            using var claim = JsonDocument.Parse(data.Claim);
            if (!Claim(claim.RootElement, pins, out var at)) return new(Status.Conflict, stage);
            stage = Stage.Send;
            using var send = JsonDocument.Parse(data.Send);
            if (!Send(send.RootElement, pins, data, at, out var issued, out var reading) || reading == null)
                return new(Status.Conflict, stage);
            stage = Stage.Continuation;
            if (!Continuation(data.Continuations, pins, reading, issued)) return new(Status.Conflict, stage);
            stage = Stage.RequestBytes;
            string? next = send.RootElement.GetProperty("NewRequestSha256").GetString();
            if (Sha(data.FailedRequest) != pins.RequestHash || next is not { Length: 64 } ||
                !next.All(char.IsAsciiHexDigitUpper) || next == pins.RequestHash ||
                (!data.NewRequest.IsEmpty && Sha(data.NewRequest) != next)) return new(Status.Conflict, stage);
            stage = Stage.Calls;
            return Ledger(pins, data, issued, reading, next, ref stage);
        }
        catch (Exception e) when (e is JsonException or FormatException or InvalidOperationException or
            KeyNotFoundException or InvalidDataException or OverflowException or ArgumentException)
        {
            // Do not return a serializer message, identifier, request fragment or exception text.
            return new(Status.Conflict, stage);
        }
    }
}
