using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using HumankindArena.Contracts;
using HumankindArena.Recording;

namespace HumankindArena.Orchestrator;

internal sealed record ActionViewBatchMeta(
    string BatchId,
    int ItemIndex,
    int BatchTotal,
    string NativeOrder,
    string Disposition,
    string[]? AutoQueuedPrerequisites = null);

public sealed partial class MatchTelemetryRecorder
{
    private readonly record struct ActionViewRef(int Turn, int Seat, int SandboxFrame, long? ObsSeq, string Sha256, int Bytes, string RelativePath);

    private long _actionViewSeq;
    private long? _actionViewIndexBytes;
    private bool _actionViewWriteBlocked;
    private const string PendingViewFile = "action_view_index.pending";
    private const string PendingViewWarning =
        "The action view journal is busy or incomplete. A row may already be on disk. " +
        "Stop and reconcile the recording before continuing. Do not resubmit orders.";
    private readonly Dictionary<(int Seat, string Sha256), string> _actionViewPathsByHash = new();
    private readonly Dictionary<string, ViewPage> _occupiedActionViewPaths = new(StringComparer.Ordinal);
    private readonly Dictionary<(string ActionId, string Stage), ActionViewRef> _actionViewRefsByActionStage = new();

    internal static void RequireNoPendingActionView(string directory)
    {
        if (Directory.EnumerateFileSystemEntries(directory, PendingViewFile).Any())
            throw new InvalidDataException(PendingViewWarning);
    }

    private static long? ViewFileBytes(string path)
    {
        // The journal can be absent before its first append. File.Exists alone
        // cannot distinguish an absent name from a directory or an access error.
        if (!File.Exists(path) && !Directory.EnumerateFileSystemEntries(
            Path.GetDirectoryName(path)!, Path.GetFileName(path)).Any()) return null;
        if ((File.GetAttributes(path) & (FileAttributes.Directory | FileAttributes.ReparsePoint)) != 0)
            throw new InvalidDataException("Expected a regular action view file.");
        return new FileInfo(path).Length;
    }

    // A second recorder can finish a whole append between two calls. Even a
    // deduplicated row changes the end of the journal without adding a page.
    private void RequireCurrentActionViewIndex()
    {
        if (_actionViewWriteBlocked) throw new InvalidOperationException(PendingViewWarning);
        RequireNoPendingActionView(RunDirectory);
        if (!HasPublishedPageEncoding())
            throw new InvalidDataException("The recording changed its action view encoding.");
        if (ViewFileBytes(Path.Combine(RunDirectory, "action_view_index.jsonl")) != _actionViewIndexBytes)
            throw new InvalidDataException("The action view index changed outside this recorder.");
        CheckActionViewDirectory();
    }

    private static bool IsHex64(string? s) => s != null && s.Length == 64 && s.All(Uri.IsHexDigit);

    private static bool HasRequiredActionViewIndexKeys(JsonElement el) =>
        el.ValueKind == JsonValueKind.Object &&
        el.TryGetProperty("Seq", out var seq) && seq.ValueKind == JsonValueKind.Number && seq.TryGetInt64(out _) &&
        el.TryGetProperty("Turn", out var turn) && turn.ValueKind == JsonValueKind.Number && turn.TryGetInt32(out _) &&
        el.TryGetProperty("Seat", out var seat) && seat.ValueKind == JsonValueKind.Number && seat.TryGetInt32(out _) &&
        el.TryGetProperty("SandboxFrame", out var frame) && frame.ValueKind == JsonValueKind.Number && frame.TryGetInt32(out _) &&
        el.TryGetProperty("Stage", out var stage) && stage.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(stage.GetString()) &&
        el.TryGetProperty("Bytes", out var bytes) && bytes.ValueKind == JsonValueKind.Number && bytes.TryGetInt32(out int byteVal) && byteVal > 0 &&
        el.TryGetProperty("Sha256", out var sha) && sha.ValueKind == JsonValueKind.String && IsHex64(sha.GetString()) &&
        el.TryGetProperty("RelativePath", out var rel) && rel.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(rel.GetString()) &&
        el.TryGetProperty("Deduplicated", out var dedup) && dedup.ValueKind is JsonValueKind.True or JsonValueKind.False;

    // F01/G06: Restore and verify every indexed action view (keys, contiguous seq 1..N,
    // canonical path/dedup chain, file bytes/SHA-256, Meta match, and zero orphan files).
    private void RestoreActionViewIndex(CancellationToken token)
    {
        string indexPath = Path.Combine(RunDirectory, "action_view_index.jsonl");
        bool packed = PackedActionViews;
        RequireNoPendingActionView(RunDirectory);
        _actionViewIndexBytes = ViewFileBytes(indexPath);
        // Cover direct restoration as well as loss since preflight. A boundary
        // resume independently checks the sealed journal and its restored count.
        if (packed && _recoveryPages == null)
            CheckEmptyPackedJournal(RunDirectory, _actionViewIndexBytes, token);
        if (_actionViewIndexBytes == null)
        {
            RequireCurrentActionViewIndex();
            return;
        }
        string rootFull = Path.GetFullPath(RunDirectory);
        string rootPrefix = rootFull.EndsWith(Path.DirectorySeparatorChar) ? rootFull : rootFull + Path.DirectorySeparatorChar;
        // Only this restore pass can supply an owner. Never retain page bytes, a DOM or a player view.
        var packedOwners = new Dictionary<(string Path, ViewPage Identity), long?>();
        long rowCount = 0;
        foreach (string line in packed ? ActionPageCodec.IndexRows(indexPath) : File.ReadLines(indexPath))
        {
            token.ThrowIfCancellationRequested();
            if (string.IsNullOrWhiteSpace(line)) continue;
            rowCount++;
            ActionViewIndexLine? row;
            ActionPageStorage? storage;
            try
            {
                using var doc = JsonDocument.Parse(line);
                if (!HasRequiredActionViewIndexKeys(doc.RootElement))
                    throw new InvalidDataException($"Missing or invalid required keys at action_view_index.jsonl row {rowCount}. Resume aborted.");
                CheckPageKeys(doc.RootElement);
                storage = ActionPageCodec.Parse(doc.RootElement);
                if (storage.HasValue != packed)
                    throw new InvalidDataException($"Unexpected action view storage at row {rowCount}.");
                row = doc.RootElement.Deserialize<ActionViewIndexLine>(ReadJson);
            }
            catch (JsonException ex)
            {
                throw new InvalidDataException($"Malformed JSON at action_view_index.jsonl row {rowCount}: {ex.Message}", ex);
            }
            if (row == null || row.Seq != rowCount || row.Bytes <= 0 || !IsHex64(row.Sha256) ||
                row.Turn < 0 || row.Seat < 0 || row.SandboxFrame < 0 ||
                string.IsNullOrWhiteSpace(row.Stage) || SanitizeActionViewStage(row.Stage) != row.Stage)
                throw new InvalidDataException($"Corrupt action_view_index.jsonl row {rowCount}. Resume aborted.");
            string normRel = row.RelativePath.Replace('\\', '/');
            string expectedSha = row.Sha256.ToLowerInvariant();
            var identity = new ViewPage(row.Turn, row.Seat, row.SandboxFrame, row.Bytes, expectedSha, storage);
            if (packed && normRel != row.RelativePath)
                throw new InvalidDataException($"Non-canonical packed action path at row {rowCount}.");
            if (row.Deduplicated)
            {
                if (!_actionViewPathsByHash.TryGetValue((row.Seat, expectedSha), out string? priorRel) ||
                    !string.Equals(priorRel, normRel, packed ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase) ||
                    !_occupiedActionViewPaths.TryGetValue(priorRel, out var prior) || prior != identity)
                    throw new InvalidDataException($"Invalid deduplicated action view reference at index row {rowCount}.");
            }
            else
            {
                string expectedCanon = $"action_views/T{row.Turn:D4}_E{row.Seat}_seq{row.Seq:D4}_{row.Stage}" + ActionPageCodec.Suffix(packed);
                if (normRel != expectedCanon || packed && _actionViewPathsByHash.ContainsKey((row.Seat, expectedSha)))
                    throw new InvalidDataException($"Invalid primary action view at index row {rowCount}.");
            }
            string fullPath = Path.GetFullPath(Path.Combine(rootFull, normRel.Replace('/', Path.DirectorySeparatorChar)));
            if (!fullPath.StartsWith(rootPrefix, StringComparison.OrdinalIgnoreCase) || !File.Exists(fullPath))
                throw new InvalidDataException($"Invalid or missing action view path at index row {rowCount}: '{row.RelativePath}'.");
            RememberPage(fullPath, storage?.StoredBytes ?? row.Bytes);
            if (packed && row.Deduplicated)
            {
                long? observed = RecheckPackedAlias(packedOwners, fullPath, identity);
                RestoreActionReference(row, normRel, identity, observed);
                continue;
            }
            byte[] raw = storage is { } encoded
                ? ActionPageCodec.Read(fullPath, encoded, row.Bytes, expectedSha) : File.ReadAllBytes(fullPath);
            if (!packed && (raw.Length != row.Bytes || Convert.ToHexString(SHA256.HashData(raw)).ToLowerInvariant() != expectedSha))
                throw new InvalidDataException($"Action view integrity mismatch at index row {rowCount}: '{normRel}'.");
            EmpireCompleteHumanView? av;
            try
            {
                if (packed)
                {
                    using var body = JsonDocument.Parse(raw);
                    ActionPageCodec.CheckIdentity(body.RootElement, row.Seat, row.Turn, row.SandboxFrame,
                        _manifest.GameId!, _manifest.LastLoadId!);
                    av = body.RootElement.Deserialize<EmpireCompleteHumanView>(ReadJson);
                }
                else av = JsonSerializer.Deserialize<EmpireCompleteHumanView>(raw, ReadJson);
            }
            catch (JsonException ex)
            {
                throw new InvalidDataException($"Malformed action view JSON at index row {rowCount}: '{normRel}'.", ex);
            }
            if (av?.Meta == null || av.Meta.EmpireIndex != row.Seat || av.Meta.Turn != row.Turn || av.Meta.SandboxFrame != row.SandboxFrame ||
                (!string.IsNullOrEmpty(_manifest.GameId) && !string.IsNullOrEmpty(av.Meta.GameId) && av.Meta.GameId != _manifest.GameId) ||
                (!string.IsNullOrEmpty(_manifest.LastLoadId) && !string.IsNullOrEmpty(av.Meta.LoadId) && av.Meta.LoadId != _manifest.LastLoadId))
                throw new InvalidDataException($"Action view Meta mismatch at index row {rowCount}: '{normRel}'.");
            if (packed) CheckPackedScope(row.Turn, row.Seat, av);
            if (!row.Deduplicated)
            {
                _occupiedActionViewPaths.Add(normRel, identity);
                _actionViewPathsByHash.TryAdd((row.Seat, expectedSha), normRel);
            }
            long? observation = av.Meta.ObservationSequence ?? av.Meta.SeatObservationSequence;
            if (packed) packedOwners.Add((fullPath, identity), observation);
            RestoreActionReference(row, normRel, identity, observation);
        }
        RequireCurrentActionViewIndex();
        _actionViewSeq = rowCount;
    }

    private static long? RecheckPackedAlias(
        IReadOnlyDictionary<(string Path, ViewPage Identity), long?> owners, string path, ViewPage identity)
    {
        if (identity.Storage is not { } stored || !owners.TryGetValue((path, identity), out long? observation))
            throw new InvalidDataException("No matching verified owner for the packed action view.");
        // Reopen and hash every stored byte, even for aliases without an action ID.
        // Only identical gzip input and scope inherit the owner's complete decode and validation.
        CheckStoredBytes(path, stored);
        return observation;
    }

    private void RestoreActionReference(ActionViewIndexLine row, string relative, ViewPage identity, long? observation)
    {
        if (!string.IsNullOrEmpty(row.ActionId))
            _actionViewRefsByActionStage[(row.ActionId, row.Stage)] = new ActionViewRef(
                row.Turn, row.Seat, row.SandboxFrame, observation, identity.Sha256, row.Bytes, relative);
    }

    /// <summary>
    /// Persists content-hash-deduplicated single-seat FoW-safe snapshots under
    /// <c>&lt;RunDir&gt;/action_views/</c> in the manifest's original storage mode
    /// and appends an index row to <c>action_view_index.jsonl</c> (UTF-8 no-BOM).
    /// </summary>
    internal void RecordActionView(
        int turn,
        int seat,
        string toolName,
        string actionType,
        string stage,
        EmpireCompleteHumanView? view,
        string actionId = "",
        ActionViewBatchMeta? batchMeta = null) =>
        RecordActionViewTo(turn, seat, toolName, actionType, stage, view, actionId, batchMeta,
            static path => new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.Read));

    private void RecordActionViewTo(int turn, int seat, string toolName, string actionType,
        string stage, EmpireCompleteHumanView? view, string actionId, ActionViewBatchMeta? batchMeta,
        Func<string, Stream> openIndex)
    {
        lock (_fileLock)
            if (_actionViewWriteBlocked) throw new InvalidOperationException(PendingViewWarning);
        if (view == null || view.Meta == null)
            return;
        if (view.Meta.EmpireIndex != seat)
        {
            Console.Error.WriteLine(
                $"[MatchTelemetryRecorder] Refused action_view write: view seat {view.Meta.EmpireIndex} != expected seat {seat}.");
            return;
        }

        byte[] payload = JsonSerializer.SerializeToUtf8Bytes(view, PlayerArchiveJson.Write);
        string sha = Convert.ToHexString(SHA256.HashData(payload)).ToLowerInvariant();
        string safeStage = SanitizeActionViewStage(stage);
        string indexPath = Path.Combine(RunDirectory, "action_view_index.jsonl");
        string pending = Path.Combine(RunDirectory, PendingViewFile);

        lock (_fileLock)
        {
            if (_actionViewWriteBlocked) throw new InvalidOperationException(PendingViewWarning);
            _actionViewWriteBlocked = true;
            try
            {
                // CreateNew arbitrates writers, including separate recorder instances.
                // Never clean up a pre-existing marker or clear ours in a finally block.
                File.Open(pending, FileMode.CreateNew, FileAccess.Write, FileShare.None).Dispose();
                if (ViewFileBytes(indexPath) != _actionViewIndexBytes || !HasPublishedPageEncoding())
                {
                    // We hold our own marker and have attempted no page or ledger write.
                    File.Delete(pending);
                    throw new InvalidDataException("The action view index or storage mode changed outside this recorder.");
                }

                bool packed = PackedActionViews;
                if (packed) CheckPackedScope(turn, seat, view);
                long seq = checked(_actionViewSeq + 1);
                string canonical = $"action_views/T{turn:D4}_E{seat}_seq{seq:D4}_{safeStage}" + ActionPageCodec.Suffix(packed);
                string fullPath = Path.Combine(RunDirectory, canonical);
                if (_occupiedActionViewPaths.ContainsKey(canonical) || Path.Exists(fullPath))
                    throw new InvalidDataException("The next action view path is occupied. Sequence numbers cannot be skipped.");
                RejectSiblingPage(fullPath, packed);
                bool deduplicated = _actionViewPathsByHash.TryGetValue((seat, sha), out string? existing);
                string relPath = deduplicated ? existing! : canonical;
                var page = StoreActionPage(relPath, deduplicated, turn, seat, view.Meta.SandboxFrame, payload, sha, packed);

                var indexRow = new ActionViewIndexLine
                {
                    Seq = seq,
                    TimestampUtc = DateTimeOffset.UtcNow,
                    Turn = turn,
                    Seat = seat,
                    SandboxFrame = view.Meta.SandboxFrame,
                    Stage = safeStage,
                    ToolName = toolName ?? string.Empty,
                    ActionType = actionType ?? string.Empty,
                    ActionId = actionId ?? string.Empty,
                    Sha256 = sha,
                    Bytes = payload.Length,
                    RelativePath = relPath,
                    Deduplicated = deduplicated,
                    BatchId = batchMeta?.BatchId,
                    ItemIndex = batchMeta?.ItemIndex,
                    BatchTotal = batchMeta?.BatchTotal,
                    NativeOrder = batchMeta?.NativeOrder,
                    Disposition = batchMeta?.Disposition,
                    AutoQueuedPrerequisites = batchMeta?.AutoQueuedPrerequisites,
                    StoredBytes = page.Storage?.StoredBytes,
                    StoredSha256 = page.Storage?.StoredSha256
                };
                // Same wire bytes and bounded acquisition retry as AppendJsonLineLocked.
                // AppendOnce is synchronous and returns only after the stream closes.
                byte[] bytes = Utf8NoBom.GetBytes(JsonSerializer.Serialize(indexRow, CompactJson) + Environment.NewLine);
                long end = checked((_actionViewIndexBytes is long start ? start : 0L) + bytes.LongLength);
                LedgerWriter.AppendOnce(bytes, OperatingSystem.IsWindows(), () => openIndex(indexPath), Thread.Sleep);
                if (ViewFileBytes(indexPath) != end)
                    throw new InvalidDataException("The action view append did not reach the expected byte boundary.");

                if (!deduplicated)
                {
                    _actionViewPathsByHash.Add((seat, sha), relPath);
                    _occupiedActionViewPaths.Add(relPath, page);
                }
                if (!string.IsNullOrEmpty(actionId))
                    _actionViewRefsByActionStage[(actionId, safeStage)] = new ActionViewRef(
                        turn, seat, view.Meta.SandboxFrame, view.Meta.ObservationSequence ?? view.Meta.SeatObservationSequence, sha, payload.Length, relPath);
                _actionViewSeq = seq;
                _actionViewIndexBytes = end;
                File.Delete(pending);
                _actionViewWriteBlocked = false;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
            {
                throw new IOException(PendingViewWarning, ex);
            }
        }
    }

    private static string SanitizeActionViewStage(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
            return "event";
        var sb = new StringBuilder(raw.Length);
        foreach (char c in raw)
        {
            char lc = char.ToLowerInvariant(c);
            if ((lc >= 'a' && lc <= 'z') || (lc >= '0' && lc <= '9') || lc == '_')
                sb.Append(lc);
            else
                sb.Append('_');
        }
        return sb.Length == 0 ? "event" : sb.ToString();
    }

    private static void WriteUtf8BytesAtomic(string path, byte[] bytes, bool overwrite = true)
    {
        string temp = Path.Combine(Path.GetDirectoryName(path)!, "." + Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            File.WriteAllBytes(temp, bytes);
            ManifestFile.Publish(temp, path, OperatingSystem.IsWindows(),
                () => File.Move(temp, path, overwrite: overwrite), Thread.Sleep);
        }
        catch
        {
            try { File.Delete(temp); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                Console.Error.WriteLine($"[MatchTelemetryRecorder] Action-view temp cleanup failed for '{temp}': {e.GetType().Name}: {e.Message}");
            }
            throw;
        }
    }
}

public sealed class ActionViewIndexLine
{
    public long Seq { get; set; }
    public DateTimeOffset TimestampUtc { get; set; }
    public int Turn { get; set; }
    public int Seat { get; set; }
    public int SandboxFrame { get; set; }
    public string Stage { get; set; } = string.Empty;
    public string ToolName { get; set; } = string.Empty;
    public string ActionType { get; set; } = string.Empty;
    public string ActionId { get; set; } = string.Empty;
    public string Sha256 { get; set; } = string.Empty;
    public int Bytes { get; set; }
    public string RelativePath { get; set; } = string.Empty;
    public bool Deduplicated { get; set; }
    public string? BatchId { get; set; }
    public int? ItemIndex { get; set; }
    public int? BatchTotal { get; set; }
    public string? NativeOrder { get; set; }
    public string? Disposition { get; set; }
    public string[]? AutoQueuedPrerequisites { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? StoredBytes { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? StoredSha256 { get; set; }
}
