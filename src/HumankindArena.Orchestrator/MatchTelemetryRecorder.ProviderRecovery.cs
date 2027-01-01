using System.Security.Cryptography;
using System.Text.Json;
using HumankindArena.Contracts;
using HumankindArena.Recording;

namespace HumankindArena.Orchestrator;

public sealed partial class MatchTelemetryRecorder
{
    private const string ChangesName = "provider_changes.jsonl";

    // This stamp is local to the existing reply.lock lease. It confers no
    // authority to change channels or to retry a request.
    internal sealed record ProviderActivation(string ManifestHash, string? PreviousHash);

    private static InvalidDataException InvalidProviderResume() =>
        new("The interrupted trial or its provider history changed. No continuation was submitted.");

    private static string? ProviderDigest(string path)
    {
        long? length = ViewFileBytes(path);
        if (length == null) return null;
        if (length == 0) throw InvalidProviderResume();
        return TrialBoundaryPause.Digest(path);
    }

    // R310 appended a row on every official continuation. Retain those
    // historical rows byte for byte. Only the original switch needs a nonempty
    // interruption list. Later pauses may be for tactical replies alone.
    private static void CheckProviderHistory(string path, MatchManifestRecord saved)
    {
        if (saved.RedactedConfig is not { PlayerSeats: { } seats } original ||
            saved.FirstRecordedTurn is not int first || saved.LastRecordedTurn is not int last)
            throw InvalidProviderResume();
        int limit = Math.Clamp(original.PlayerRoundsPerTurn, 1, 100);
        bool firstRow = true;
        static bool Fields(JsonElement obj, params string[] names) =>
            obj.ValueKind == JsonValueKind.Object && obj.EnumerateObject().Count() == names.Length &&
            names.All(k => obj.TryGetProperty(k, out _));
        try
        {
            foreach (string line in ActionPageCodec.IndexRows(path))
            {
                using var item = JsonDocument.Parse(line);
                var row = item.RootElement;
                if (!Fields(row, "Turn", "Frame", "Time", "Reason", "Interrupted", "Previous", "Next", "Model", "StrictComparison") ||
                    !row.GetProperty("Turn").TryGetInt32(out var turn) || turn < first || turn > last ||
                    !row.GetProperty("Frame").TryGetInt32(out var frame) || frame < 0 ||
                    !row.GetProperty("Time").TryGetDateTimeOffset(out var time) || time == default || time.Offset != TimeSpan.Zero ||
                    row.GetProperty("Reason").GetString() != "EmptyProviderFailure" ||
                    row.GetProperty("Previous").GetString() != "XS" || row.GetProperty("Next").GetString() != "DeepSeek" ||
                    row.GetProperty("Model").GetString() != "deepseek-flash" ||
                    row.GetProperty("StrictComparison").ValueKind != JsonValueKind.False)
                    throw InvalidProviderResume();
                var interrupted = row.GetProperty("Interrupted");
                if (interrupted.ValueKind != JsonValueKind.Array || firstRow && interrupted.GetArrayLength() == 0)
                    throw InvalidProviderResume();
                var seen = new HashSet<int>();
                foreach (var pause in interrupted.EnumerateArray())
                    if (!Fields(pause, "Seat", "RoundsUsed") || !pause.GetProperty("Seat").TryGetInt32(out int seat) ||
                        !seats.Contains(seat) || !seen.Add(seat) || !pause.GetProperty("RoundsUsed").TryGetInt32(out int spent) ||
                        spent < 1 || spent >= limit)
                        throw InvalidProviderResume();
                firstRow = false;
            }
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException)
        {
            throw new InvalidDataException("Invalid provider history.", ex);
        }
        if (firstRow) throw InvalidProviderResume();
    }

    internal static ProviderActivation PinProvider(string directory, MatchManifestRecord saved,
        string checkpoint, bool previouslyChanged)
    {
        string changes = Path.Combine(directory, ChangesName);
        string? prior = ProviderDigest(changes);
        if (saved.Status is not ("PausedForPlayerInput" or "PausedProviderOutage") ||
            previouslyChanged != (prior != null) ||
            checkpoint != TrialBoundaryPause.Digest(Path.Combine(directory, "match_manifest.json")))
            throw InvalidProviderResume();
        if (prior != null) CheckProviderHistory(changes, saved);
        return new(checkpoint, prior);
    }

    internal static MatchTelemetryRecorder ContinueOfficial(ArenaMatchConfig config, string directory,
        TrialReplies replies, GameOverviewDto game, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (!config.ResumeOnOfficialDeepSeek || replies.OfficialProof is not { } proof || replies.Boundary != null ||
            string.IsNullOrWhiteSpace(directory) || replies.Turn != game.Turn || replies.Game != game.GameId ||
            replies.Load != game.LoadId || game.SandboxFrame is not int frame || frame < replies.Frame ||
            proof.PreviousHash == null && replies.Interrupted.Count == 0)
            throw InvalidProviderResume();

        // The private constructor restores every journal and the complete page
        // index before invoking this callback in place of the first Running flush.
        var recorder = new MatchTelemetryRecorder(config, "", directory, null, token, pending =>
        {
            token.ThrowIfCancellationRequested();
            var saved = pending._manifest;
            if (saved.GameId != replies.Game || saved.LastLoadId != replies.Load || saved.LastRecordedTurn != replies.Turn ||
                saved.RedactedConfig is not { } original || !TrialReplies.SameControlsForFallback(original, config))
                throw InvalidProviderResume();
            ValidateResumeConfig(saved, game, config);
            int limit = Math.Clamp(config.PlayerRoundsPerTurn, 1, 100);
            foreach (var (seat, pause) in replies.Interrupted)
            {
                if (!replies.Seats.Contains(seat) || replies.Pending.Contains(seat) || !pause.Valid(seat, replies.Turn, limit) ||
                    replies.EarlierCalls.Where(c => c.Turn == replies.Turn && c.EmpireIndex == seat &&
                        c.PhaseKind == "Interactive" && c.Round == pause.Spent).Take(2).ToArray() is not [var failed] ||
                    failed.FinalTransportStage == "BudgetPreflight" ||
                    !(TrialReplies.Recoverable(failed, limit, original.ResolveProfileForEmpire(seat)) ||
                      proof.PreviousHash != null && TrialReplies.Recoverable(failed, limit, config.ResolveProfileForEmpire(seat))))
                    throw InvalidProviderResume();
            }
            pending.CommitProvider(proof, replies, frame, config.DefaultModelProfile.Model, token, pending.FlushManifest);
        });
        Console.WriteLine("[Arena] Continuing on official DeepSeek. Excluded from matched comparisons.");
        return recorder;
    }

    private void CommitProvider(ProviderActivation proof, TrialReplies replies, int frame, string model,
        CancellationToken token, Action publish)
    {
        string changes = Path.Combine(RunDirectory, ChangesName);
        if (proof.ManifestHash != TrialBoundaryPause.Digest(_manifestPath) || ProviderDigest(changes) != proof.PreviousHash)
            throw InvalidProviderResume();
        token.ThrowIfCancellationRequested();
        if (proof.PreviousHash != null)
        {
            publish();
            return;
        }

        var audit = new
        {
            Turn = replies.Turn, Frame = frame, Time = DateTimeOffset.UtcNow, Reason = "EmptyProviderFailure",
            Interrupted = replies.Interrupted.Select(p => new { Seat = p.Key, RoundsUsed = p.Value.Spent }),
            Previous = "XS", Next = "DeepSeek", Model = model, StrictComparison = false
        };
        byte[] row = Utf8NoBom.GetBytes(JsonSerializer.Serialize(audit) + Environment.NewLine);
        string owned = Convert.ToHexString(SHA256.HashData(row));

        // Publish the evidence first. If the process stops between renames, the
        // next official attempt recognizes the complete row and cannot append it again.
        WriteUtf8BytesAtomic(changes, row, overwrite: false);
        try
        {
            token.ThrowIfCancellationRequested();
            publish();
        }
        catch (Exception failure)
        {
            // Never remove a preexisting or replaced receipt. If publication is
            // ambiguous, preserve the evidence and require operator reconciliation.
            try
            {
                if (TrialBoundaryPause.Digest(_manifestPath) != proof.ManifestHash || ProviderDigest(changes) != owned)
                    throw InvalidProviderResume();
                File.Delete(changes);
            }
            catch (Exception cleanup) when (cleanup is IOException or InvalidDataException or UnauthorizedAccessException)
            {
                throw new IOException("Provider publication is uncertain. Reconcile the recording before retrying.",
                    new AggregateException(failure, cleanup));
            }
            throw;
        }
    }
}
