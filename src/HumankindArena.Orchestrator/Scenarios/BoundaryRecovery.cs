using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Serialization;
using HumankindArena.Contracts;
using HumankindArena.Recording;

namespace HumankindArena.Orchestrator;

public sealed partial class MatchManifestRecord
{
    // Older checkpoints did not attest the optional recording journals.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? BoundaryRecoverySha256 { get; set; }
}

public sealed partial class MatchTelemetryRecorder
{
    // Keep the existing six pause journals and the final batch wire format intact.
    // The view index contains each file's digest. Bind its restored sequence too,
    // including zero, so loss of the index and every indexed page is detectable.
    private string RecoveryDigest()
    {
        var value = new StringBuilder();
        value.Append(_actionViewSeq.ToString(System.Globalization.CultureInfo.InvariantCulture)).Append('\n');
        // Keep legacy recovery digests byte-for-byte, including empty journals.
        if (PackedActionViews) value.Append("ActionViewEncoding=").Append(ActionPageCodec.EncodingName).Append('\n');
        foreach (string path in new[] { Path.Combine(RunDirectory, "action_view_index.jsonl"),
            _telegramsPath, _deferredSettlementsPath, _bridgeFeedbackPath,
            Path.Combine(RunDirectory,"trial_continuations.jsonl") })
        {
            if (Directory.Exists(path)) throw new InvalidDataException("A recording journal is a directory.");
            string signature = File.Exists(path) ? TrialBoundaryPause.Digest(path) : "absent";
            value.Append(Path.GetFileName(path)).Append('=').Append(signature).Append('\n');
        }
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value.ToString())));
    }

    // Keep metadata only during a paused resume. The content and identity
    // checks use the regular recorder path, including all deduplication rules.
    private readonly record struct RestoredPage(long Bytes, long WrittenUtc, long CreatedUtc);
    private Dictionary<string,RestoredPage>? _recoveryPages;

    private static RestoredPage PageStamp(string path, long length)
    {
        var page = new FileInfo(path);
        if (!page.Exists || page.Length != length || (page.Attributes & FileAttributes.ReparsePoint) != 0)
            throw new InvalidDataException("A verified action view is missing or has changed.");
        return new(page.Length,page.LastWriteTimeUtc.Ticks,page.CreationTimeUtc.Ticks);
    }

    private void RememberPage(string path,long length)
    {
        if (_recoveryPages == null) return;
        var stamp = PageStamp(path,length);
        if (!_recoveryPages.TryAdd(path,stamp) && _recoveryPages[path] != stamp)
            throw new InvalidDataException("An action view changed during recovery.");
    }

    private void CheckRestoredPages(CancellationToken token)
    {
        var pages = _recoveryPages ?? throw new InvalidOperationException("Missing recovery index.");
        foreach (var (path,stamp) in pages)
        {
            token.ThrowIfCancellationRequested();
            if (PageStamp(path,stamp.Bytes) != stamp)
                throw new InvalidDataException("An action view changed during the final control check.");
            if (PackedActionViews)
            {
                string relative = "action_views/" + Path.GetFileName(path);
                if (!_occupiedActionViewPaths.TryGetValue(relative, out var page) || page.Storage is not { } storage)
                    throw new InvalidDataException("Missing verified storage for a restored action view.");
                CheckStoredBytes(path, storage);
            }
        }
        // The final index check also rescans both page suffixes before claiming.
        _recoveryPages = null;
    }

    // Check each target without creating a directory, opening a writer or
    // consuming the one-use receipt. Check again after the live control probe.
    private static void CheckDestinations(string directory,int turn)
    {
        var root = new DirectoryInfo(directory);
        static void RequireFolder(DirectoryInfo info)
        {
            if (!info.Exists || (info.Attributes & FileAttributes.ReparsePoint) != 0)
                throw new InvalidDataException("Expected the original recording directory.");
        }
        RequireFolder(root);
        foreach (string key in new[] { "turns","operator_control","checkpoints","operator_pauses" })
            RequireFolder(new DirectoryInfo(Path.Combine(root.FullName,key)));
        foreach (var entry in root.EnumerateFileSystemInfos("action_views"))
        {
            if (entry is not DirectoryInfo folder)
                throw new InvalidDataException("The action view directory is occupied.");
            RequireFolder(folder);
        }
        foreach (var entry in root.EnumerateFileSystemInfos("trial_continuations.jsonl"))
            if (entry is not FileInfo || (entry.Attributes & (FileAttributes.ReparsePoint | FileAttributes.ReadOnly)) != 0)
                throw new InvalidDataException("The continuation journal path is occupied or read-only.");
        if (Directory.EnumerateFileSystemEntries(Path.Combine(directory,"turns"),$"turn_{turn:D4}").Any() ||
            Directory.EnumerateFileSystemEntries(Path.Combine(directory,"operator_control"),$"turn_{turn:D4}.json").Any() ||
            Directory.EnumerateFileSystemEntries(Path.Combine(directory,"operator_pauses"),$"before_{turn:D4}.json.claimed").Any())
            throw new InvalidDataException("The next recording or claim path is already occupied.");
    }

    private void RestoreJournals(CancellationToken token,bool boundary)
    {
        RestoreAttemptAccounting();
        RestoreDeferredSettlements();
        if (boundary) _recoveryPages = new(StringComparer.Ordinal);
        RestoreActionViewIndex(token);
    }

    private void PublishRecorder(bool resuming, Action<MatchTelemetryRecorder>? publishOfficial = null)
    {
        if (resuming) RequireCurrentActionViewIndex();
        else Directory.CreateDirectory(RunDirectory);
        Directory.CreateDirectory(Path.Combine(RunDirectory, "turns"));
        Directory.CreateDirectory(Path.Combine(RunDirectory, "checkpoints"));
        if (publishOfficial == null) FlushManifest();
        else publishOfficial(this);
        _maySelectPageEncoding = !resuming;
    }

    // The caller holds the trial reply lock. Restore all archive state in memory
    // once, then recheck authority after the potentially lengthy page validation.
    internal static async Task<MatchTelemetryRecorder> ContinueBoundaryAsync(ArenaMatchConfig config, string directory,
        TrialBoundaryPause stop, Func<CancellationToken,Task> verifyControl, CancellationToken ct,
        Func<string,RecordingSpace.Capacity?>? volume = null)
    {
        ArgumentNullException.ThrowIfNull(verifyControl);
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);
        ct.ThrowIfCancellationRequested();
        CheckDestinations(directory,stop.NextTurn);
        string manifest = Path.Combine(directory, "match_manifest.json");
        string before = TrialBoundaryPause.Digest(manifest);
        var recorder = new MatchTelemetryRecorder(config, "", directory, stop, ct);
        await verifyControl(ct);
        ct.ThrowIfCancellationRequested();
        string path = recorder.RunDirectory;
        var saved = recorder._manifest;
        void CheckPause()
        {
            ct.ThrowIfCancellationRequested();
            CheckDestinations(path,stop.NextTurn);
            if (before != TrialBoundaryPause.Digest(manifest) ||
                saved.BoundaryPauseSha256 != TrialBoundaryPause.Digest(TrialBoundaryPause.FileName(path, stop.NextTurn)) ||
                !TrialBoundaryPause.Receipts(path,stop.NextTurn).OrderBy(p=>p.Key).SequenceEqual(stop.Journals.OrderBy(p=>p.Key)) ||
                saved.BoundaryRecoverySha256 is {} expected && recorder.RecoveryDigest() != expected)
                throw new InvalidDataException("The recording changed during recovery. The boundary was not claimed.");
        }
        CheckPause();
        RecordingSpace.Require((volume ?? RecordingSpace.Measure)(path));
        recorder.CheckRestoredPages(ct);
        recorder.RequireCurrentActionViewIndex();
        // Rebind the pause after the external probes and the full physical page
        // check. Comparing index length cannot detect an equal-size replacement.
        CheckPause();
        stop.Claim(path,ct);
        recorder.PublishRecorder(true);
        return recorder;
    }

    private static void RequireBoundary(MatchManifestRecord saved,TrialBoundaryPause stop,ArenaMatchConfig config)
    {
        bool packed = saved.ActionViewEncoding == ActionPageCodec.EncodingName;
        if (saved.Status != "Paused" || saved.RunId != stop.RunId || saved.GameId != stop.GameId ||
            saved.LastLoadId != stop.LoadId || saved.LastRecordedTurn != stop.NextTurn - 1 ||
            packed != (saved.RedactedConfig?.CompactActionViews == true) || packed != config.CompactActionViews ||
            packed && string.IsNullOrEmpty(saved.BoundaryRecoverySha256) ||
            string.IsNullOrEmpty(saved.BoundaryPauseSha256))
            throw new InvalidDataException("The paused recording is no longer the selected boundary.");
    }
}

public sealed partial class ArenaMatchRunner
{
    internal static bool HasBoundaryAuthority(GameOverviewDto game, TurnBarrierStatusDto barrier, bool manual)
        => game.IsInGame && !string.IsNullOrWhiteSpace(game.GameId) && !string.IsNullOrWhiteSpace(game.LoadId) &&
            barrier != null && game.GameId == barrier.GameId && game.LoadId == barrier.LoadId &&
            game.Turn.HasValue && game.Turn == barrier.Turn &&
            game.SandboxFrame.HasValue && barrier.SandboxFrame >= game.SandboxFrame &&
            barrier.BarrierEnabled && barrier.Config?.Enabled == true &&
            (!manual || PlayerControlAudit.CurrentManualControl(barrier));

    private async Task<GameOverviewDto> VerifyBoundaryAsync(TrialReplies replies, GameOverviewDto original,
        string directory, CancellationToken ct)
    {
        var current = await _bridge.GetOverviewAsync(fresh:true,ct);
        var barrier = await _bridge.GetTurnBarrierStatusAsync(ct);
        if (!HasBoundaryAuthority(current,barrier,_config.RequireManualBattles) ||
            !replies.Matches(current,barrier,_config) || !original.SandboxFrame.HasValue ||
            current.SandboxFrame < original.SandboxFrame)
            throw new InvalidDataException("The original turn or its player controls are no longer held.");
        MatchTelemetryRecorder.ValidateResume(directory,current,_config);
        return current;
    }
}
