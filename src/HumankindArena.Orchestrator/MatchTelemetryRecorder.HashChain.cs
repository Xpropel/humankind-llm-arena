using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator;

public sealed partial class MatchTelemetryRecorder
{
    internal const string ActionAuditGenesisHash = "0000000000000000000000000000000000000000000000000000000000000000";
    private string _lastActionAuditHash = ActionAuditGenesisHash;

    private void RestoreActionAuditHashChain()
    {
        if (!File.Exists(_actionAuditPath))
        {
            _lastActionAuditHash = ActionAuditGenesisHash;
            return;
        }
        string? lastLine = null;
        // Resume is offline. Keep other writers out until the boundary and
        // the last record have been checked on this same handle.
        using var input = File.Open(_actionAuditPath, FileMode.Open, FileAccess.Read, FileShare.Read);
        if (input.Length > 0)
        {
            input.Seek(-1, SeekOrigin.End);
            if (input.ReadByte() != '\n')
                throw new InvalidDataException("Unterminated action ledger. Reconcile before resume. Do not resubmit game orders.");
            input.Position = 0;
        }
        using var reader = new StreamReader(input, Utf8NoBom, detectEncodingFromByteOrderMarks:true);
        while (reader.ReadLine() is string line)
        {
            if (!string.IsNullOrWhiteSpace(line))
                lastLine = line;
        }
        if (lastLine == null)
        {
            _lastActionAuditHash = ActionAuditGenesisHash;
            return;
        }
        using JsonDocument doc = JsonDocument.Parse(lastLine);
        if (doc.RootElement.ValueKind != JsonValueKind.Object)
            throw new InvalidDataException("Cannot resume action_audit.jsonl: last row is not a JSON object.");
        string? hash = null;
        if (doc.RootElement.TryGetProperty("Hash", out JsonElement hPascal) && hPascal.ValueKind == JsonValueKind.String)
            hash = hPascal.GetString();
        else if (doc.RootElement.TryGetProperty("hash", out JsonElement hCamel) && hCamel.ValueKind == JsonValueKind.String)
            hash = hCamel.GetString();
        if (!IsLowerOrUpperHex64(hash))
            throw new InvalidDataException("Cannot resume action_audit.jsonl: last row lacks a valid 64-hex SHA-256 Hash.");
        _lastActionAuditHash = hash!.ToLowerInvariant();
    }

    private const string ActionLedgerWarning =
        "Action ledger write or close failed. The row may be incomplete or already written. " +
        "Stop and reconcile this run before continuing. Do not resubmit game orders.";
    private bool _actionLedgerUncertain;

    private void RequireActionLedgerLocked()
    {
        if (_actionLedgerUncertain) throw new InvalidOperationException(ActionLedgerWarning);
    }

    private void SealActionAuditLineLocked(ActionAuditLine audit)
    {
        audit.PrevHash = _lastActionAuditHash;
        audit.Hash = null;
        byte[] raw = JsonSerializer.SerializeToUtf8Bytes(audit, CompactJson);
        string digest = ComputeCanonicalActionAuditHash(raw, "Hash");
        audit.Hash = digest;
        // A failed open has written nothing. Once a write starts, even a close
        // error leaves the on-disk state uncertain. Never retry that append.
        try
        {
            AppendJsonLineLocked(_actionAuditPath, audit, () => _actionLedgerUncertain = true);
        }
        catch (Exception ex) when (_actionLedgerUncertain)
        {
            throw new IOException(ActionLedgerWarning, ex);
        }
        _lastActionAuditHash = digest;
        _actionLedgerUncertain = false;
    }

    internal static string ComputeCanonicalActionAuditHash(byte[] jsonUtf8, string excludeRootKey)
    {
        using JsonDocument doc = JsonDocument.Parse(jsonUtf8);
        string canonical = SerializeCanonicalJson(doc.RootElement, excludeRootKey);
        return Convert.ToHexString(SHA256.HashData(Utf8NoBom.GetBytes(canonical))).ToLowerInvariant();
    }

    internal static string SerializeCanonicalJson(JsonElement element, string excludeRootKey = "")
    {
        var sb = new StringBuilder();
        WriteCanonicalElement(element, sb, excludeRootKey);
        return sb.ToString();
    }

    private static void WriteCanonicalElement(JsonElement el, StringBuilder sb, string excludeRootKey)
    {
        switch (el.ValueKind)
        {
            case JsonValueKind.Null:
                sb.Append("null");
                break;
            case JsonValueKind.True:
                sb.Append("true");
                break;
            case JsonValueKind.False:
                sb.Append("false");
                break;
            case JsonValueKind.Number:
                sb.Append(NormalizeCanonicalNumber(el.GetRawText()));
                break;
            case JsonValueKind.String:
                WriteCanonicalQuoted(sb, el.GetString() ?? string.Empty);
                break;
            case JsonValueKind.Array:
                sb.Append('[');
                int idx = 0;
                foreach (JsonElement item in el.EnumerateArray())
                {
                    if (idx++ > 0) sb.Append(',');
                    WriteCanonicalElement(item, sb, string.Empty);
                }
                sb.Append(']');
                break;
            case JsonValueKind.Object:
                sb.Append('{');
                bool first = true;
                foreach (JsonProperty prop in el.EnumerateObject().OrderBy(p => p.Name, StringComparer.Ordinal))
                {
                    if (!string.IsNullOrEmpty(excludeRootKey) && string.Equals(prop.Name, excludeRootKey, StringComparison.Ordinal))
                        continue;
                    if (!first) sb.Append(',');
                    first = false;
                    WriteCanonicalQuoted(sb, prop.Name);
                    sb.Append(':');
                    WriteCanonicalElement(prop.Value, sb, string.Empty);
                }
                sb.Append('}');
                break;
            default:
                throw new InvalidDataException("Unsupported JSON token in canonical hash chain.");
        }
    }

    private static string NormalizeCanonicalNumber(string raw)
    {
        if (raw.IndexOfAny(new[] { 'e', 'E' }) >= 0)
            return raw.ToLowerInvariant();
        int dot = raw.IndexOf('.');
        if (dot < 0)
            return raw;
        int end = raw.Length;
        while (end > dot + 2 && raw[end - 1] == '0')
            end--;
        return end == raw.Length ? raw : raw.Substring(0, end);
    }

    private static void WriteCanonicalQuoted(StringBuilder sb, string value)
    {
        sb.Append('"');
        foreach (char c in value)
        {
            switch (c)
            {
                case '"': sb.Append("\\\""); break;
                case '\\': sb.Append("\\\\"); break;
                case '\b': sb.Append("\\b"); break;
                case '\f': sb.Append("\\f"); break;
                case '\n': sb.Append("\\n"); break;
                case '\r': sb.Append("\\r"); break;
                case '\t': sb.Append("\\t"); break;
                default:
                    if (c < 0x20)
                        sb.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
                    else
                        sb.Append(c);
                    break;
            }
        }
        sb.Append('"');
    }

    private static void ValidateResumeConfig(MatchManifestRecord saved, GameOverviewDto game, ArenaMatchConfig config)
    {
        if (!string.IsNullOrWhiteSpace(saved.PluginVersion) && !string.IsNullOrWhiteSpace(game.PluginVersion) &&
            saved.PluginVersion != game.PluginVersion)
            throw new InvalidDataException("Resume plugin/build version differs from the recorded manifest.");
        if (saved.LastRecordedTurn.HasValue && saved.LastRecordedTurn.Value >= 0 && game.Turn.HasValue &&
            game.Turn.Value != saved.LastRecordedTurn.Value && game.Turn.Value != saved.LastRecordedTurn.Value + 1)
            throw new InvalidDataException("Resume turn must equal LastRecordedTurn or LastRecordedTurn + 1.");
        if (saved.RedactedConfig == null)
            return;
        int[] savedSeats = saved.RedactedConfig.PlayerSeats ?? Array.Empty<int>();
        int[] curSeats = config.PlayerSeats ?? Array.Empty<int>();
        if (savedSeats.Length > 0 && curSeats.Length > 0 && !savedSeats.OrderBy(x => x).SequenceEqual(curSeats.OrderBy(x => x)))
            throw new InvalidDataException("Resume seat identity differs from the recorded manifest.");
        IEnumerable<int> checkSeats = savedSeats.Length > 0 ? savedSeats :
            (curSeats.Length > 0 ? (IEnumerable<int>)curSeats :
                (game.NumberOfMajorEmpires is int mc && mc > 0 ? Enumerable.Range(0, mc) : Enumerable.Empty<int>()));
        foreach (int seat in checkSeats)
        {
            string? oldModel = saved.RedactedConfig.ResolveProfileForEmpire(seat)?.Model;
            string? newModel = config.ResolveProfileForEmpire(seat)?.Model;
            if (!string.IsNullOrWhiteSpace(oldModel) && !string.IsNullOrWhiteSpace(newModel) &&
                !string.Equals(oldModel, newModel, StringComparison.Ordinal))
                throw new InvalidDataException($"Resume model profile mismatch for seat {seat}.");
        }
    }

    private static bool IsLowerOrUpperHex64(string? value)
    {
        if (value == null || value.Length != 64)
            return false;
        foreach (char c in value)
        {
            bool ok = (c >= '0' && c <= '9') || (c >= 'a' && c <= 'f') || (c >= 'A' && c <= 'F');
            if (!ok) return false;
        }
        return true;
    }
}
