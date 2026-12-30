using System.Collections.Concurrent;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using HumankindArena.Contracts;

namespace HumankindArena.CliHost;

public static class ReceiptOutcomeKinds
{
    public const string Applied = "Applied";
    public const string Rejected = "Rejected";
    public const string PendingOrUnverified = "PendingOrUnverified";
    public const string PreviewRejected = "PreviewRejected";
    public const string TurnControl = "TurnControl";
    public const string NotGameOrder = "NotGameOrder";

    public static readonly IReadOnlySet<string> All = new HashSet<string>(StringComparer.Ordinal)
    {
        Applied, Rejected, PendingOrUnverified, PreviewRejected, TurnControl, NotGameOrder
    };
}

public sealed class OrderReceiptRecord
{
    public string ReceiptId { get; set; } = string.Empty;
    public DateTimeOffset TimestampUtc { get; set; }
    public string GameId { get; set; } = string.Empty;
    public string LoadId { get; set; } = string.Empty;
    public int Turn { get; set; }
    public int? BeforeSandboxFrame { get; set; }
    public int? AfterSandboxFrame { get; set; }
    public int Seat { get; set; }
    public string ToolOrCommand { get; set; } = string.Empty;
    public string InputSummary { get; set; } = string.Empty;
    public string NativeOrderType { get; set; } = string.Empty;
    public string OrderResponse { get; set; } = string.Empty;
    public string? PostOrderResponse { get; set; }
    public byte? PostOrderResponseValue { get; set; }
    public List<string>? EngineFailureFlags { get; set; }
    public List<OrderValidationReading>? ValidationReadings { get; set; }
    public string OutcomeKind { get; set; } = string.Empty;
    public string VerificationMessage { get; set; } = string.Empty;
    public string? BeforeViewSha256 { get; set; }
    public string? AfterViewSha256 { get; set; }
    public string RecordSha256 { get; set; } = string.Empty;
}

public sealed class ReceiptManifestRecord
{
    public long TotalRecords { get; set; }
    public Dictionary<string, long> OutcomeCounts { get; set; } = new(StringComparer.Ordinal);
    public Dictionary<string, long> SeatCounts { get; set; } = new(StringComparer.Ordinal);
    public string ActionAuditPath { get; set; } = string.Empty;
    public string ActionAuditSha256 { get; set; } = string.Empty;
    public DateTimeOffset LastUpdatedUtc { get; set; }
}

public sealed record LedgerIntegrityResult(
    bool IsValid,
    long RecordCount,
    string? FailureReason,
    string? ExpectedFileSha256,
    string? ActualFileSha256);

/// <summary>
/// Thread-safe, UTF-8-no-BOM atomic append ledger emitting <c>action_audit.jsonl</c> and atomically replaced
/// <c>receipt_manifest.sha256.json</c>. Never writes API keys, bearer tokens, or raw LLM prompts.
/// </summary>
public sealed class AtomicOrderReceiptLedger
{
    public const string ActionAuditFileName = "action_audit.jsonl";
    public const string ManifestFileName = "receipt_manifest.sha256.json";

    private const int MaxInputSummaryChars = 512;
    private const int MaxVerificationMessageChars = 1024;

    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);
    private static readonly JsonSerializerOptions CompactJson = new()
    {
        WriteIndented = false,
        DefaultIgnoreCondition = JsonIgnoreCondition.Never
    };
    private static readonly JsonSerializerOptions PrettyJson = new()
    {
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.Never
    };

    private sealed class LedgerState
    {
        public readonly object Gate = new();
        public long TotalRecords;
        public readonly SortedDictionary<string, long> OutcomeCounts = new(StringComparer.Ordinal);
        public readonly SortedDictionary<string, long> SeatCounts = new(StringComparer.Ordinal);
        public readonly HashSet<string> SeenReceiptIds = new(StringComparer.Ordinal);
    }

    private static readonly ConcurrentDictionary<string, LedgerState> DirectoryStates = new(
        OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);

    private static readonly Regex OpenAiKeyRegex = new(@"\bsk-[A-Za-z0-9_\-]{12,}\b", RegexOptions.Compiled);
    private static readonly Regex BearerRegex = new(@"\bBearer\s+[A-Za-z0-9\._\-+/=]{8,}\b", RegexOptions.Compiled | RegexOptions.IgnoreCase);
    private static readonly Regex SecretKvRegex = new(
        @"(?i)\b(api[_-]?key|access[_-]?token|auth[_-]?token|authorization|secret|password)\b([""']?\s*[:=]\s*)(?:""[^""]*""|'[^']*'|[^\s,;}\]]+)",
        RegexOptions.Compiled);
    private static readonly Regex RawPromptMarkerRegex = new(
        @"(?is)(#\s*\[SYSTEM PROMPT\]|#\s*\[USER TURN PROMPT\]|<system_prompt>|<user_prompt>).*$",
        RegexOptions.Compiled);

    private readonly LedgerState _state;
    private object _gate => _state.Gate;

    public string LedgerDirectory { get; }
    public string ActionAuditPath { get; }
    public string ManifestPath { get; }

    public AtomicOrderReceiptLedger(string directory)
    {
        if (string.IsNullOrWhiteSpace(directory))
            throw new ArgumentException("Ledger directory must be non-empty.", nameof(directory));

        LedgerDirectory = Path.TrimEndingDirectorySeparator(Path.GetFullPath(directory));
        ActionAuditPath = Path.Combine(LedgerDirectory, ActionAuditFileName);
        ManifestPath = Path.Combine(LedgerDirectory, ManifestFileName);
        _state = DirectoryStates.GetOrAdd(LedgerDirectory, static _ => new LedgerState());

        lock (_gate)
        {
            Directory.CreateDirectory(LedgerDirectory);
            if (File.Exists(ActionAuditPath))
                LoadExistingStateLocked();
            else
            {
                _state.TotalRecords = 0;
                _state.OutcomeCounts.Clear();
                _state.SeatCounts.Clear();
                _state.SeenReceiptIds.Clear();
            }
        }
    }

    public OrderReceiptRecord AppendOrderReceipt(OrderReceiptRecord receipt)
    {
        ArgumentNullException.ThrowIfNull(receipt);
        var record = CloneAndSanitize(receipt);
        return AppendValidated(record);
    }

    public OrderReceiptRecord AppendOrderReceipt(
        string gameId,
        string loadId,
        int turn,
        int? beforeSandboxFrame,
        int? afterSandboxFrame,
        int seat,
        string toolOrCommand,
        string inputSummary,
        GameActionResultDto result,
        string? beforeViewSha256 = null,
        string? afterViewSha256 = null,
        string? receiptId = null)
    {
        ArgumentNullException.ThrowIfNull(result);
        var record = new OrderReceiptRecord
        {
            ReceiptId = receiptId ?? string.Empty,
            TimestampUtc = DateTimeOffset.UtcNow,
            GameId = gameId ?? string.Empty,
            LoadId = loadId ?? string.Empty,
            Turn = turn,
            BeforeSandboxFrame = beforeSandboxFrame,
            AfterSandboxFrame = afterSandboxFrame,
            Seat = seat,
            ToolOrCommand = toolOrCommand ?? string.Empty,
            InputSummary = SanitizeAuditText(inputSummary, MaxInputSummaryChars),
            NativeOrderType = result.OrderType ?? string.Empty,
            OrderResponse = result.OrderResponse ?? string.Empty,
            PostOrderResponse = result.PostOrderResponse,
            PostOrderResponseValue = result.PostOrderResponseValue,
            EngineFailureFlags = CloneStringList(result.EngineFailureFlags),
            ValidationReadings = CloneValidationReadings(result.ValidationReadings),
            OutcomeKind = ClassifyOrderOutcome(result),
            VerificationMessage = SanitizeAuditText(
                !string.IsNullOrEmpty(result.VerificationMessage) ? result.VerificationMessage : result.Message,
                MaxVerificationMessageChars),
            BeforeViewSha256 = beforeViewSha256,
            AfterViewSha256 = afterViewSha256
        };
        return AppendValidated(record);
    }

    public OrderReceiptRecord AppendPreviewReceipt(
        string gameId,
        string loadId,
        int turn,
        int? beforeSandboxFrame,
        int? afterSandboxFrame,
        int seat,
        string toolOrCommand,
        string inputSummary,
        string verificationMessage,
        string? orderResponse = ReceiptOutcomeKinds.PreviewRejected,
        List<string>? engineFailureFlags = null,
        List<OrderValidationReading>? validationReadings = null,
        string? beforeViewSha256 = null,
        string? afterViewSha256 = null,
        string? receiptId = null)
    {
        var record = new OrderReceiptRecord
        {
            ReceiptId = receiptId ?? string.Empty,
            TimestampUtc = DateTimeOffset.UtcNow,
            GameId = gameId ?? string.Empty,
            LoadId = loadId ?? string.Empty,
            Turn = turn,
            BeforeSandboxFrame = beforeSandboxFrame,
            AfterSandboxFrame = afterSandboxFrame,
            Seat = seat,
            ToolOrCommand = toolOrCommand ?? string.Empty,
            InputSummary = SanitizeAuditText(inputSummary, MaxInputSummaryChars),
            NativeOrderType = string.Empty,
            OrderResponse = orderResponse ?? ReceiptOutcomeKinds.PreviewRejected,
            PostOrderResponse = null,
            PostOrderResponseValue = null,
            EngineFailureFlags = CloneStringList(engineFailureFlags),
            ValidationReadings = CloneValidationReadings(validationReadings),
            OutcomeKind = ReceiptOutcomeKinds.PreviewRejected,
            VerificationMessage = SanitizeAuditText(verificationMessage, MaxVerificationMessageChars),
            BeforeViewSha256 = beforeViewSha256,
            AfterViewSha256 = afterViewSha256
        };
        return AppendValidated(record);
    }

    public ReceiptManifestRecord ReadManifest()
    {
        lock (_gate)
        {
            if (!File.Exists(ManifestPath))
                throw new FileNotFoundException("Receipt manifest does not exist.", ManifestPath);
            byte[] bytes = File.ReadAllBytes(ManifestPath);
            if (HasUtf8Bom(bytes))
                throw new InvalidDataException("Receipt manifest unexpectedly contains a UTF-8 BOM.");
            return JsonSerializer.Deserialize<ReceiptManifestRecord>(Utf8NoBom.GetString(bytes), PrettyJson)
                ?? throw new InvalidDataException("Receipt manifest JSON deserialized to null.");
        }
    }

    public static string ClassifyOrderOutcome(GameActionResultDto result)
    {
        ArgumentNullException.ThrowIfNull(result);
        if (result.OrderResponse == "NotGameOrder" || result.OrderType == "EmpireMemoryScratchpad")
            return ReceiptOutcomeKinds.NotGameOrder;
        if (result.ActionType == "end_turn" || result.OrderType == "OrderEmpireReady")
            return ReceiptOutcomeKinds.TurnControl;
        if (result.OutcomeKind == OrderOutcomeKind.PendingOrUnverified ||
            result.OrderResponse is "PendingUnverified" or "TimeoutPendingVerification" ||
            (result.IsTimeout && result.OutcomeKind != OrderOutcomeKind.Applied))
            return ReceiptOutcomeKinds.PendingOrUnverified;
        if (!result.Succeeded)
            return ReceiptOutcomeKinds.Rejected;
        if (result.OutcomeKind != OrderOutcomeKind.Applied)
            return ReceiptOutcomeKinds.PendingOrUnverified;
        return ReceiptOutcomeKinds.Applied;
    }

    public static string? ComputeViewSha256(string? canonicalViewJson)
    {
        if (string.IsNullOrEmpty(canonicalViewJson))
            return null;
        return Convert.ToHexString(SHA256.HashData(Utf8NoBom.GetBytes(canonicalViewJson)));
    }

    public static string ComputeRecordSha256(OrderReceiptRecord record)
    {
        ArgumentNullException.ThrowIfNull(record);
        string previous = record.RecordSha256;
        try
        {
            record.RecordSha256 = string.Empty;
            byte[] jsonBytes = JsonSerializer.SerializeToUtf8Bytes(record, CompactJson);
            return Convert.ToHexString(SHA256.HashData(jsonBytes));
        }
        finally
        {
            record.RecordSha256 = previous;
        }
    }

    public static LedgerIntegrityResult VerifyLedgerIntegrity(string directory)
    {
        if (string.IsNullOrWhiteSpace(directory))
            return new LedgerIntegrityResult(false, 0, "EmptyDirectory", null, null);

        string fullDir = Path.TrimEndingDirectorySeparator(Path.GetFullPath(directory));
        string auditPath = Path.Combine(fullDir, ActionAuditFileName);
        string manifestPath = Path.Combine(fullDir, ManifestFileName);

        if (!IsRegularFile(auditPath))
            return new LedgerIntegrityResult(false, 0, "MissingActionAuditFile", null, null);
        if (!IsRegularFile(manifestPath))
            return new LedgerIntegrityResult(false, 0, "MissingReceiptManifest", null, null);

        object gate = DirectoryStates.GetOrAdd(fullDir, static _ => new LedgerState()).Gate;
        lock (gate)
        {
            byte[] manifestBytes = File.ReadAllBytes(manifestPath);
            if (HasUtf8Bom(manifestBytes))
                return new LedgerIntegrityResult(false, 0, "ManifestHasUtf8Bom", null, null);

            ReceiptManifestRecord? manifest;
            try
            {
                manifest = JsonSerializer.Deserialize<ReceiptManifestRecord>(Utf8NoBom.GetString(manifestBytes), PrettyJson);
            }
            catch (JsonException ex)
            {
                return new LedgerIntegrityResult(false, 0, "ManifestInvalidJson: " + ex.Message, null, null);
            }
            if (manifest == null)
                return new LedgerIntegrityResult(false, 0, "ManifestNull", null, null);

            if (!string.Equals(Path.GetFileName(manifest.ActionAuditPath), ActionAuditFileName, StringComparison.Ordinal))
                return new LedgerIntegrityResult(false, 0, "ManifestActionAuditPathMismatch", manifest.ActionAuditSha256, null);

            byte[] auditBytes = File.ReadAllBytes(auditPath);
            if (HasUtf8Bom(auditBytes))
                return new LedgerIntegrityResult(false, 0, "ActionAuditHasUtf8Bom", manifest.ActionAuditSha256, null);

            string actualFileSha = Convert.ToHexString(SHA256.HashData(auditBytes));
            if (!string.Equals(actualFileSha, manifest.ActionAuditSha256, StringComparison.Ordinal))
                return new LedgerIntegrityResult(false, 0, "ActionAuditSha256Mismatch", manifest.ActionAuditSha256, actualFileSha);

            string content = Utf8NoBom.GetString(auditBytes);
            var outcomes = new SortedDictionary<string, long>(StringComparer.Ordinal);
            var seats = new SortedDictionary<string, long>(StringComparer.Ordinal);
            var seenIds = new HashSet<string>(StringComparer.Ordinal);
            long count = 0;

            if (content.Length > 0)
            {
                string[] lines = content.Split('\n');
                int limit = lines[^1].Length == 0 ? lines.Length - 1 : lines.Length;
                for (int i = 0; i < limit; i++)
                {
                    string rawLine = lines[i].TrimEnd('\r');
                    if (rawLine.Length == 0)
                        return new LedgerIntegrityResult(false, count, $"BlankLineAt:{i + 1}", manifest.ActionAuditSha256, actualFileSha);

                    OrderReceiptRecord? rec;
                    try
                    {
                        rec = JsonSerializer.Deserialize<OrderReceiptRecord>(rawLine, CompactJson);
                    }
                    catch (JsonException ex)
                    {
                        return new LedgerIntegrityResult(false, count, $"InvalidJsonLine:{i + 1}: {ex.Message}", manifest.ActionAuditSha256, actualFileSha);
                    }
                    if (rec == null || string.IsNullOrWhiteSpace(rec.ReceiptId))
                        return new LedgerIntegrityResult(false, count, $"MissingReceiptIdAtLine:{i + 1}", manifest.ActionAuditSha256, actualFileSha);
                    if (!seenIds.Add(rec.ReceiptId))
                        return new LedgerIntegrityResult(false, count, $"DuplicateReceiptIdAtLine:{i + 1}", manifest.ActionAuditSha256, actualFileSha);
                    if (!ReceiptOutcomeKinds.All.Contains(rec.OutcomeKind))
                        return new LedgerIntegrityResult(false, count, $"InvalidOutcomeKindAtLine:{i + 1}", manifest.ActionAuditSha256, actualFileSha);

                    string expectedRecordSha = ComputeRecordSha256(rec);
                    if (!IsHex64(rec.RecordSha256) || !string.Equals(rec.RecordSha256, expectedRecordSha, StringComparison.Ordinal))
                        return new LedgerIntegrityResult(false, count, $"RecordSha256MismatchAtLine:{i + 1}", manifest.ActionAuditSha256, actualFileSha);

                    Increment(outcomes, rec.OutcomeKind);
                    Increment(seats, rec.Seat.ToString(CultureInfo.InvariantCulture));
                    count++;
                }
            }

            if (manifest.TotalRecords != count)
                return new LedgerIntegrityResult(false, count, "ManifestTotalRecordsMismatch", manifest.ActionAuditSha256, actualFileSha);
            if (!CountsEqual(manifest.OutcomeCounts, outcomes))
                return new LedgerIntegrityResult(false, count, "ManifestOutcomeCountsMismatch", manifest.ActionAuditSha256, actualFileSha);
            if (!CountsEqual(manifest.SeatCounts, seats))
                return new LedgerIntegrityResult(false, count, "ManifestSeatCountsMismatch", manifest.ActionAuditSha256, actualFileSha);

            return new LedgerIntegrityResult(true, count, null, manifest.ActionAuditSha256, actualFileSha);
        }
    }

    public static string SanitizeAuditText(string? raw, int maxChars)
    {
        if (string.IsNullOrEmpty(raw))
            return string.Empty;

        string cleaned = RawPromptMarkerRegex.Replace(raw, "[REDACTED_PROMPT]");
        cleaned = OpenAiKeyRegex.Replace(cleaned, "[REDACTED_KEY]");
        cleaned = BearerRegex.Replace(cleaned, "Bearer [REDACTED]");
        cleaned = SecretKvRegex.Replace(cleaned, "$1$2[REDACTED]");

        if (maxChars > 0 && cleaned.Length > maxChars)
            cleaned = cleaned[..maxChars];
        return cleaned;
    }

    private OrderReceiptRecord AppendValidated(OrderReceiptRecord record)
    {
        if (string.IsNullOrWhiteSpace(record.ReceiptId))
            record.ReceiptId = Guid.NewGuid().ToString("N");
        if (record.TimestampUtc == default)
            record.TimestampUtc = DateTimeOffset.UtcNow;
        if (!ReceiptOutcomeKinds.All.Contains(record.OutcomeKind))
            throw new ArgumentException($"Unsupported OutcomeKind '{record.OutcomeKind}'.", nameof(record));

        record.RecordSha256 = ComputeRecordSha256(record);
        byte[] lineBytes = Utf8NoBom.GetBytes(JsonSerializer.Serialize(record, CompactJson) + "\n");

        lock (_gate)
        {
            Directory.CreateDirectory(LedgerDirectory);
            if (!_state.SeenReceiptIds.Add(record.ReceiptId))
                throw new InvalidOperationException($"Duplicate ReceiptId '{record.ReceiptId}'.");

            using (var fs = new FileStream(ActionAuditPath, FileMode.Append, FileAccess.Write, FileShare.Read))
            {
                fs.Write(lineBytes, 0, lineBytes.Length);
                fs.Flush(flushToDisk: true);
            }

            _state.TotalRecords++;
            Increment(_state.OutcomeCounts, record.OutcomeKind);
            Increment(_state.SeatCounts, record.Seat.ToString(CultureInfo.InvariantCulture));

            string auditSha = ComputeFileSha256(ActionAuditPath);
            var manifest = new ReceiptManifestRecord
            {
                TotalRecords = _state.TotalRecords,
                OutcomeCounts = new Dictionary<string, long>(_state.OutcomeCounts, StringComparer.Ordinal),
                SeatCounts = new Dictionary<string, long>(_state.SeatCounts, StringComparer.Ordinal),
                ActionAuditPath = ActionAuditFileName,
                ActionAuditSha256 = auditSha,
                LastUpdatedUtc = DateTimeOffset.UtcNow
            };
            WriteManifestAtomicLocked(manifest);
        }

        return record;
    }

    private void LoadExistingStateLocked()
    {
        byte[] bytes = File.ReadAllBytes(ActionAuditPath);
        if (HasUtf8Bom(bytes))
            throw new InvalidDataException("Existing action_audit.jsonl unexpectedly contains a UTF-8 BOM.");
        string content = Utf8NoBom.GetString(bytes);
        long total = 0;
        var outcomes = new SortedDictionary<string, long>(StringComparer.Ordinal);
        var seats = new SortedDictionary<string, long>(StringComparer.Ordinal);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        if (content.Length > 0)
        {
            string[] lines = content.Split('\n');
            int limit = lines[^1].Length == 0 ? lines.Length - 1 : lines.Length;
            for (int i = 0; i < limit; i++)
            {
                string rawLine = lines[i].TrimEnd('\r');
                if (rawLine.Length == 0)
                    throw new InvalidDataException($"Blank line in existing action_audit.jsonl at line {i + 1}.");
                var rec = JsonSerializer.Deserialize<OrderReceiptRecord>(rawLine, CompactJson)
                    ?? throw new InvalidDataException($"Null record in existing action_audit.jsonl at line {i + 1}.");
                if (string.IsNullOrWhiteSpace(rec.ReceiptId) || !ReceiptOutcomeKinds.All.Contains(rec.OutcomeKind))
                    throw new InvalidDataException($"Invalid receipt metadata in existing action_audit.jsonl at line {i + 1}.");
                if (!string.Equals(rec.RecordSha256, ComputeRecordSha256(rec), StringComparison.Ordinal))
                    throw new InvalidDataException($"RecordSha256 mismatch in existing action_audit.jsonl at line {i + 1}.");
                if (!seen.Add(rec.ReceiptId))
                    throw new InvalidDataException($"Duplicate ReceiptId in existing action_audit.jsonl at line {i + 1}.");
                total++;
                Increment(outcomes, rec.OutcomeKind);
                Increment(seats, rec.Seat.ToString(CultureInfo.InvariantCulture));
            }
        }
        _state.TotalRecords = total;
        _state.OutcomeCounts.Clear();
        foreach (var kv in outcomes) _state.OutcomeCounts[kv.Key] = kv.Value;
        _state.SeatCounts.Clear();
        foreach (var kv in seats) _state.SeatCounts[kv.Key] = kv.Value;
        _state.SeenReceiptIds.Clear();
        foreach (var id in seen) _state.SeenReceiptIds.Add(id);
    }

    private void WriteManifestAtomicLocked(ReceiptManifestRecord manifest)
    {
        byte[] jsonBytes = Utf8NoBom.GetBytes(JsonSerializer.Serialize(manifest, PrettyJson));
        string tempPath = Path.Combine(LedgerDirectory, $".{ManifestFileName}.{Guid.NewGuid():N}.tmp");
        try
        {
            using (var fs = new FileStream(tempPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                fs.Write(jsonBytes, 0, jsonBytes.Length);
                fs.Flush(flushToDisk: true);
            }

            PublishFileAtomic(tempPath, ManifestPath);
        }
        catch
        {
            try { File.Delete(tempPath); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                System.Threading.Interlocked.Increment(ref _tempCleanupErrorCount);
                System.Threading.Volatile.Write(ref _lastTempCleanupError, ex.GetType().Name);
            }
            throw;
        }
    }

    private static int _tempCleanupErrorCount;
    private static string? _lastTempCleanupError;
    public static int TempCleanupErrorCount => System.Threading.Volatile.Read(ref _tempCleanupErrorCount);
    public static string? LastTempCleanupError => System.Threading.Volatile.Read(ref _lastTempCleanupError);

    private static void PublishFileAtomic(string tempPath, string targetPath)
    {
        const int sharing = unchecked((int)0x80070020);
        const int locking = unchecked((int)0x80070021);
        for (int attempt = 0; ; attempt++)
        {
            try
            {
                if (OperatingSystem.IsWindows() && File.Exists(targetPath))
                    File.Replace(tempPath, targetPath, destinationBackupFileName: null, ignoreMetadataErrors: true);
                else
                    File.Move(tempPath, targetPath, overwrite: true);
                return;
            }
            catch (IOException ex) when (OperatingSystem.IsWindows() && attempt < 6 && ex.HResult is sharing or locking)
            {
                Thread.Sleep(10 << attempt);
            }
        }
    }

    private static OrderReceiptRecord CloneAndSanitize(OrderReceiptRecord src) => new()
    {
        ReceiptId = src.ReceiptId ?? string.Empty,
        TimestampUtc = src.TimestampUtc,
        GameId = src.GameId ?? string.Empty,
        LoadId = src.LoadId ?? string.Empty,
        Turn = src.Turn,
        BeforeSandboxFrame = src.BeforeSandboxFrame,
        AfterSandboxFrame = src.AfterSandboxFrame,
        Seat = src.Seat,
        ToolOrCommand = src.ToolOrCommand ?? string.Empty,
        InputSummary = SanitizeAuditText(src.InputSummary, MaxInputSummaryChars),
        NativeOrderType = src.NativeOrderType ?? string.Empty,
        OrderResponse = src.OrderResponse ?? string.Empty,
        PostOrderResponse = src.PostOrderResponse,
        PostOrderResponseValue = src.PostOrderResponseValue,
        EngineFailureFlags = CloneStringList(src.EngineFailureFlags),
        ValidationReadings = CloneValidationReadings(src.ValidationReadings),
        OutcomeKind = src.OutcomeKind ?? string.Empty,
        VerificationMessage = SanitizeAuditText(src.VerificationMessage, MaxVerificationMessageChars),
        BeforeViewSha256 = src.BeforeViewSha256,
        AfterViewSha256 = src.AfterViewSha256
    };

    private static List<string>? CloneStringList(List<string>? src) =>
        src == null ? null : new List<string>(src);

    private static List<OrderValidationReading>? CloneValidationReadings(List<OrderValidationReading>? src)
    {
        if (src == null) return null;
        byte[] bytes = JsonSerializer.SerializeToUtf8Bytes(src, CompactJson);
        return JsonSerializer.Deserialize<List<OrderValidationReading>>(bytes, CompactJson);
    }

    private static string ComputeFileSha256(string path)
    {
        using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        return Convert.ToHexString(SHA256.HashData(fs));
    }

    private static bool HasUtf8Bom(byte[] bytes) =>
        bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF;

    private static bool IsHex64(string? value)
    {
        if (value is not { Length: 64 }) return false;
        foreach (char c in value)
        {
            if (!((c >= '0' && c <= '9') || (c >= 'A' && c <= 'F')))
                return false;
        }
        return true;
    }

    private static bool IsRegularFile(string path)
    {
        try
        {
            if (!File.Exists(path)) return false;
            const FileAttributes invalid = FileAttributes.Directory | FileAttributes.ReparsePoint;
            return (File.GetAttributes(path) & invalid) == 0;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            System.Threading.Interlocked.Increment(ref _tempCleanupErrorCount);
            System.Threading.Volatile.Write(ref _lastTempCleanupError, $"isRegularFile:{ex.GetType().Name}");
            return false;
        }
    }

    private static void Increment(IDictionary<string, long> map, string key) =>
        map[key] = map.TryGetValue(key, out long count) ? count + 1 : 1;

    private static bool CountsEqual(Dictionary<string, long>? actual, SortedDictionary<string, long> expected)
    {
        if (actual == null || actual.Count != expected.Count)
            return false;
        foreach (var kv in expected)
        {
            if (!actual.TryGetValue(kv.Key, out long value) || value != kv.Value)
                return false;
        }
        return true;
    }
}
