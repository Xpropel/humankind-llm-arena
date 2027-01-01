using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace HumankindArena.Orchestrator;

public sealed partial class MatchManifestRecord
{
    // The version survives a successful resume. Only an interrupted turn has a checkpoint.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? SameTurnIndexSchema { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public long? SameTurnIndexRows { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? SameTurnIndexSha256 { get; set; }
}

public sealed partial class MatchTelemetryRecorder
{
    private const string SchemaKey = nameof(MatchManifestRecord.SameTurnIndexSchema);
    private const string RowsKey = nameof(MatchManifestRecord.SameTurnIndexRows);
    private const string DigestKey = nameof(MatchManifestRecord.SameTurnIndexSha256);

    // Called only for the original handoff. An old reference can already be
    // bound by a boundary receipt and must never be rewritten during recovery.
    internal string ScenarioReferenceJson<T>(T reference)
    {
        if (!PackedActionViews) return JsonSerializer.Serialize(reference);
        var root = JsonSerializer.SerializeToNode(reference)!.AsObject();
        root.Add(SchemaKey, 1);
        _manifest.TrackWakeAdmissions = true;
        return root.ToJsonString();
    }

    private static InvalidDataException InvalidPauseIndex() =>
        new("The interrupted turn's action view checkpoint is incomplete or changed. Reconcile the recording before continuing.");

    private static JsonElement PauseKey(JsonElement root, string name)
    {
        if (root.ValueKind != JsonValueKind.Object) throw InvalidPauseIndex();
        JsonElement found = default;
        foreach (var p in root.EnumerateObject())
        {
            if (!p.Name.Trim().Equals(name, StringComparison.OrdinalIgnoreCase)) continue;
            if (found.ValueKind != JsonValueKind.Undefined || !p.NameEquals(name)) throw InvalidPauseIndex();
            found = p.Value;
        }
        return found;
    }

    private static bool HasIndexSchema(JsonElement root)
    {
        var version = PauseKey(root, SchemaKey);
        if (version.ValueKind == JsonValueKind.Undefined) return false;
        if (version.ValueKind != JsonValueKind.Number || !version.TryGetInt32(out int n) || n != 1)
            throw InvalidPauseIndex();
        return true;
    }

    private static bool IsSameTurnPause(JsonElement status) => status.ValueKind == JsonValueKind.String &&
        status.GetString() is ("PausedProviderOutage" or "PausedForPlayerInput");

    private static void CheckSameTurnShape(JsonElement root, bool packed, bool anchored)
    {
        bool marked = HasIndexSchema(root);
        var rows = PauseKey(root, RowsKey);
        var digest = PauseKey(root, DigestKey);
        if ((anchored && !marked) || (marked && !packed)) throw InvalidPauseIndex();
        if (!marked || !IsSameTurnPause(PauseKey(root, "Status")))
        {
            if (rows.ValueKind != JsonValueKind.Undefined || digest.ValueKind != JsonValueKind.Undefined)
                throw InvalidPauseIndex();
            return;
        }
        var time = PauseKey(root, "EndedAtUtc");
        var turn = PauseKey(root, "LastRecordedTurn");
        if (rows.ValueKind != JsonValueKind.Number || !rows.TryGetInt64(out long n) || n < 0 ||
            digest.ValueKind != JsonValueKind.String || !IsHex64(digest.GetString()) ||
            time.ValueKind != JsonValueKind.String || !time.TryGetDateTimeOffset(out _) ||
            turn.ValueKind != JsonValueKind.Number || !turn.TryGetInt32(out _))
            throw InvalidPauseIndex();
    }

    // Bind the exact journal, including aliases and line endings, to this pause.
    // Existing zero-order recordings may represent an empty index either way.
    // This detects accidental loss. Neither file is a trusted external signature.
    private static string SameTurnIndexDigest(string root, MatchManifestRecord saved)
    {
        if (saved.SameTurnIndexRows is not long count || count < 0 ||
            saved.EndedAtUtc is not { } end || end.Offset != TimeSpan.Zero || end == default ||
            saved.LastRecordedTurn is null or < 0 || string.IsNullOrWhiteSpace(saved.RunId) ||
            string.IsNullOrWhiteSpace(saved.GameId) || string.IsNullOrWhiteSpace(saved.LastLoadId))
            throw InvalidPauseIndex();
        string reference = Path.Combine(root, "scenario_reference.json");
        string index = Path.Combine(root, "action_view_index.jsonl");
        if (ViewFileBytes(reference) is not > 0) throw InvalidPauseIndex();
        var stored = ViewFileBytes(index);
        long length;
        string hash;
        if (count == 0)
        {
            // Before the first append the journal may be absent or an empty regular file.
            if (stored is not (null or 0)) throw InvalidPauseIndex();
            byte[] empty = Array.Empty<byte>();
            length = empty.LongLength;
            hash = Convert.ToHexString(SHA256.HashData(empty));
        }
        else
        {
            if (stored is not long bytes || bytes <= 0) throw InvalidPauseIndex();
            length = bytes;
            hash = TrialBoundaryPause.Digest(index);
        }
        var binding = new
        {
            saved.SameTurnIndexSchema, saved.ActionViewEncoding, saved.RunId, saved.GameId,
            saved.LastLoadId, saved.LastRecordedTurn, saved.Status, EndTicks = end.UtcDateTime.Ticks,
            Reference = TrialBoundaryPause.Digest(reference), Rows = count, Bytes = length, Sha256 = hash
        };
        string indexHash = Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(binding)));
        return WithWakeDigest(indexHash, saved.SameTurnWake);
    }

    // A failed binding must not publish a resumable pause. No new file is needed.
    private void BindSameTurnIndexLocked()
    {
        if (!PackedActionViews || _manifest.Status is not ("PausedProviderOutage" or "PausedForPlayerInput")) return;
        RequireCurrentActionViewIndex();
        _manifest.SameTurnIndexSchema = 1;
        _manifest.SameTurnIndexRows = _actionViewSeq;
        _manifest.SameTurnWake = CurrentWakeUsage();
        _manifest.SameTurnIndexSha256 = SameTurnIndexDigest(RunDirectory, _manifest);
        RequireCurrentActionViewIndex();
    }

    // Preflight checked the pause before any continuation. Recheck after the
    // full owner/alias pass, before switching the persisted status to Running.
    private void FinishManifestRecovery()
    {
        if (_manifest.SameTurnIndexSha256 is { } digest &&
            (_manifest.SameTurnIndexRows != _actionViewSeq ||
             ReadRecorderManifest(_manifestPath).SameTurnIndexSha256 != digest))
            throw InvalidPauseIndex();
        _previousWake = _manifest.SameTurnWake;
        _manifest.SameTurnWake = null;
        _manifest.SameTurnIndexRows = null;
        _manifest.SameTurnIndexSha256 = null;
        _manifest.Status = "Running";
        _manifest.CompletionReason = string.Empty;
        _manifest.EndedAtUtc = null;
    }
}
