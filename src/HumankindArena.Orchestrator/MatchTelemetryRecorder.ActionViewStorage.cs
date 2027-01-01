using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using HumankindArena.Contracts;
using HumankindArena.Recording;

namespace HumankindArena.Orchestrator;

public sealed partial class MatchManifestRecord
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ActionViewEncoding { get; set; }
}

public sealed partial class MatchTelemetryRecorder
{
    private readonly record struct ViewPage(int Turn, int Seat, int Frame, int Bytes, string Sha256, ActionPageStorage? Storage);
    private bool _maySelectPageEncoding;
    private bool PackedActionViews => _manifest.ActionViewEncoding == ActionPageCodec.EncodingName;

    private static MatchManifestRecord ReadRecorderManifest(string path)
    {
        using var source = JsonDocument.Parse(ManifestFile.ReadText(path));
        string location = Path.Combine(Path.GetDirectoryName(path)!, "scenario_reference.json");
        long? referenceBytes = ViewFileBytes(location);
        bool packed = ActionPageCodec.CheckedEncoding(source.RootElement, referenceBytes.HasValue);
        bool requested = ActionPageCodec.RecordedCompactRequest(source.RootElement);
        bool anchored = false;
        // A marked handoff also detects an empty pause that lost both storage declarations.
        if (packed || (referenceBytes is > 0 && source.RootElement.TryGetProperty("Status", out var status) &&
            IsSameTurnPause(status)))
        {
            try
            {
                using var reference = JsonDocument.Parse(ManifestFile.ReadText(location));
                if (packed) ActionPageCodec.CheckReference(source.RootElement, reference.RootElement);
                anchored = HasIndexSchema(reference.RootElement);
            }
            catch (JsonException ex) { throw new InvalidDataException("Invalid action page reference.", ex); }
        }
        CheckSameTurnShape(source.RootElement, packed, anchored);
        CheckWakeShape(source.RootElement, anchored);
        var saved = source.RootElement.Deserialize<MatchManifestRecord>(ReadJson);
        if (saved == null || saved.ActionViewEncoding != (packed ? ActionPageCodec.EncodingName : null) ||
            requested != (saved.RedactedConfig?.CompactActionViews == true))
            throw new InvalidDataException("The recording has an invalid action view encoding.");
        saved.TrackWakeAdmissions = anchored;
        // ValidateResume runs before a same-turn provider change can be recorded.
        if (packed && saved.Status is ("PausedForPlayerInput" or "PausedProviderOutage"))
        {
            string root = Path.GetDirectoryName(path)!;
            CheckEmptyPackedJournal(root, ViewFileBytes(Path.Combine(root, "action_view_index.jsonl")), default);
            if (saved.SameTurnIndexSha256 != null && saved.SameTurnIndexSha256 != SameTurnIndexDigest(root, saved))
                throw InvalidPauseIndex();
        }
        return saved;
    }

    // Same loss sentinel as TransferAudit.HasAppliedOrder and the native archive
    // reader. A matching order excludes an empty index. It cannot identify a
    // particular page, prove delivery, or authorize another game command.
    private static void CheckEmptyPackedJournal(string root, long? indexBytes, CancellationToken token)
    {
        if (indexBytes is > 0) return;
        string path = Path.Combine(root, "action_audit.jsonl");
        if (ViewFileBytes(path) is not > 0) return;
        static string? Text(JsonElement row, string key) =>
            row.TryGetProperty(key, out var field) && field.ValueKind == JsonValueKind.String ? field.GetString() : null;
        using var input = File.OpenRead(path);
        // Both journals are written as complete UTF-8 lines. Do not use the
        // live reader's partial-line tolerance during an offline recovery.
        foreach (string line in ActionPageCodec.IndexRows(input))
        {
            token.ThrowIfCancellationRequested();
            try
            {
                using var doc = JsonDocument.Parse(line);
                var row = doc.RootElement;
                var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                if (row.ValueKind != JsonValueKind.Object || !row.EnumerateObject().All(p => names.Add(p.Name.Trim())))
                    throw new InvalidDataException("Ambiguous order ledger during action page recovery.");
                if (Text(row, "Outcome") == OrderAudit.Applied && Text(row, "PostOrderResponse") == "Valid" &&
                    Text(row, "OrderType") is { Length: > 5 } kind && kind.StartsWith("Order", StringComparison.Ordinal) &&
                    kind[5] is >= 'A' and <= 'Z' &&
                    row.TryGetProperty("PostOrderResponseValue", out var response) && response.ValueKind == JsonValueKind.Number &&
                    response.TryGetInt32(out int number) && number == 1)
                    throw new InvalidDataException("A recorded native order requires packed action pages. " +
                        "The action view index is absent or empty. Reconcile the recording. Do not resubmit orders.");
            }
            catch (JsonException)
            {
                throw new InvalidDataException("Invalid order ledger during action page recovery.");
            }
        }
    }

    private bool HasPublishedPageEncoding()
    {
        using var source = JsonDocument.Parse(ManifestFile.ReadText(_manifestPath));
        return ActionPageCodec.Packed(source.RootElement) == PackedActionViews &&
            ActionPageCodec.RecordedCompactRequest(source.RootElement) == (_manifest.RedactedConfig?.CompactActionViews == true);
    }

    // The runner makes this selection only for a newly created Prepared run.
    // A resume inherits the original choice even if the journal was empty.
    internal void EnablePackedActionViews()
    {
        lock (_fileLock)
        {
            if (!_maySelectPageEncoding || _manifest.RedactedConfig?.CompactActionViews != true ||
                _manifestFlushCount != 1 || _manifest.ActionViewEncoding != null ||
                _manifest.FirstRecordedTurn.HasValue || _actionViewSeq != 0 || _actionViewIndexBytes != null)
                throw new InvalidOperationException("Action view storage can only be selected at recording creation.");
            RequireCurrentActionViewIndex();
            _maySelectPageEncoding = false;
            _actionViewWriteBlocked = true;
            string pending = Path.Combine(RunDirectory, PendingViewFile);
            File.Open(pending, FileMode.CreateNew, FileAccess.Write, FileShare.None).Dispose();
            // Recheck the pristine publication after acquiring the journal.
            if (ManifestFile.ReadText(_manifestPath) != JsonSerializer.Serialize(_manifest, PrettyJson) ||
                ViewFileBytes(Path.Combine(RunDirectory, "action_view_index.jsonl")) != null)
                throw new InvalidDataException("The original recording changed before storage selection.");
            CheckActionViewDirectory();
            _manifest.ActionViewEncoding = ActionPageCodec.EncodingName;
            _manifest.SameTurnIndexSchema = 1;
            FlushManifestLocked();
            File.Delete(pending);
            _actionViewWriteBlocked = false;
        }
    }

    private static void RequirePageFolder(string directory)
    {
        if ((File.GetAttributes(directory) & (FileAttributes.Directory | FileAttributes.ReparsePoint)) != FileAttributes.Directory)
            throw new InvalidDataException("Expected the original action view directory.");
    }

    private void CheckActionViewDirectory()
    {
        string folder = Path.Combine(RunDirectory, "action_views");
        if (!Directory.EnumerateFileSystemEntries(RunDirectory, "action_views").Any())
        {
            if (_occupiedActionViewPaths.Count != 0) throw new InvalidDataException("Missing action view directory.");
            return;
        }
        RequirePageFolder(folder);
        int found = 0;
        foreach (var page in new DirectoryInfo(folder).EnumerateFileSystemInfos())
        {
            if (!PackedActionViews && !page.Name.EndsWith(ActionPageCodec.Suffix(false), StringComparison.OrdinalIgnoreCase) &&
                !page.Name.EndsWith(ActionPageCodec.Suffix(true), StringComparison.OrdinalIgnoreCase)) continue;
            if (page is not FileInfo || (page.Attributes & FileAttributes.ReparsePoint) != 0 ||
                !_occupiedActionViewPaths.ContainsKey("action_views/" + page.Name))
                throw new InvalidDataException("An unindexed or invalid action view was found.");
            found++;
        }
        if (found != _occupiedActionViewPaths.Count) throw new InvalidDataException("An indexed action view is missing.");
    }

    private static void CheckPageKeys(JsonElement row)
    {
        var keys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in row.EnumerateObject())
            if (!keys.Add(item.Name)) throw new InvalidDataException("Duplicate action view index key.");
    }

    private void CheckPackedScope(int turn, int seat, EmpireCompleteHumanView view)
    {
        if (turn < 0 || seat < 0 || view.Meta.Turn != turn || view.Meta.EmpireIndex != seat || view.Meta.SandboxFrame < 0 ||
            !string.IsNullOrEmpty(_manifest.GameId) && view.Meta.GameId != _manifest.GameId ||
            !string.IsNullOrEmpty(_manifest.LastLoadId) && view.Meta.LoadId != _manifest.LastLoadId)
            throw new InvalidDataException("The action view does not belong to this turn, seat or load.");
    }

    // An alias never recompresses a page. The first publication or a full
    // restore bound both digests. Confirm the same physical bytes still exist.
    private static void CheckStoredBytes(string path, ActionPageStorage stored)
    {
        RequirePageFolder(Path.GetDirectoryName(path)!);
        if (ViewFileBytes(path) != stored.StoredBytes)
            throw new InvalidDataException("A packed action view is missing or changed in size.");
        using var input = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 65536, FileOptions.SequentialScan);
        if (input.Length != stored.StoredBytes ||
            !Convert.ToHexString(SHA256.HashData(input)).Equals(stored.StoredSha256, StringComparison.OrdinalIgnoreCase) ||
            input.Length != stored.StoredBytes)
            throw new InvalidDataException("A packed action view changed after verification.");
    }

    private static void RejectSiblingPage(string path, bool packed)
    {
        string stem = path[..^ActionPageCodec.Suffix(packed).Length];
        if (Path.Exists(stem + ActionPageCodec.Suffix(!packed)))
            throw new InvalidDataException("The same action view slot is occupied in the other storage format.");
    }

    private ViewPage StoreActionPage(string relative, bool alias, int turn, int seat, int frame,
        byte[] payload, string sha, bool packed)
    {
        string path = Path.Combine(RunDirectory, relative);
        var identity = new ViewPage(turn, seat, frame, payload.Length, sha, null);
        if (alias)
        {
            if (!_occupiedActionViewPaths.TryGetValue(relative, out var owner) ||
                owner.Storage.HasValue != packed || owner != (identity with { Storage = owner.Storage }))
                throw new InvalidDataException("The original action view does not match this alias.");
            RejectSiblingPage(path, packed);
            if (owner.Storage is { } storage) CheckStoredBytes(path, storage);
            else if (ViewFileBytes(path) != payload.LongLength)
                throw new InvalidDataException("The original action view is missing or its size changed.");
            return owner;
        }

        string folder = Path.Combine(RunDirectory, "action_views");
        Directory.CreateDirectory(folder);
        RequirePageFolder(folder);
        if (packed)
        {
            var encoded = ActionPageCodec.Encode(payload);
            WriteUtf8BytesAtomic(path, encoded.Data, overwrite: false);
            return identity with { Storage = encoded.Storage };
        }
        WriteUtf8BytesAtomic(path, payload, overwrite: false);
        return identity;
    }
}
