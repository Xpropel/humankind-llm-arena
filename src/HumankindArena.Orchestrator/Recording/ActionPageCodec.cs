using System.Buffers.Binary;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;

namespace HumankindArena.Recording;

// Bytes and Sha256 always identify the exact original UTF-8 payload. The stored
// fields authenticate the single immutable gzip member associated with it.
internal readonly record struct ActionPageStorage(int StoredBytes, string StoredSha256);

internal static class ActionPageCodec
{
    // Match the maximum decoded opening size used for sealed archives. These
    // limits are specific to this format. Plain historical pages keep their reader.
    internal const int MaxBytes = 128 * 1024 * 1024;
    internal const string EncodingName = "gzip1";
    internal static string Suffix(bool packed) => packed ? ".json.gz" : ".json";

    private static InvalidDataException Invalid() =>
        new("Invalid action view encoding, length or digest.");

    private static JsonElement Field(JsonElement obj, string key)
    {
        if (obj.ValueKind != JsonValueKind.Object) throw Invalid();
        JsonElement value = default;
        foreach (var item in obj.EnumerateObject())
        {
            if (!string.Equals(item.Name.Trim(), key, StringComparison.OrdinalIgnoreCase)) continue;
            if (!item.NameEquals(key) || value.ValueKind != JsonValueKind.Undefined) throw Invalid();
            value = item.Value;
        }
        return value;
    }

    internal static bool Packed(JsonElement manifest)
    {
        var value = Field(manifest, "ActionViewEncoding");
        if (value.ValueKind is JsonValueKind.Undefined or JsonValueKind.Null) return false;
        if (value.ValueKind == JsonValueKind.String && value.ValueEquals(EncodingName)) return true;
        throw Invalid();
    }

    internal static bool RecordedCompactRequest(JsonElement manifest)
    {
        var config = Field(manifest, "RedactedConfig");
        if (config.ValueKind is JsonValueKind.Undefined or JsonValueKind.Null) return false;
        return Field(config, "CompactActionViews").ValueKind switch
        {
            JsonValueKind.Undefined or JsonValueKind.False => false,
            JsonValueKind.True => true,
            _ => throw Invalid()
        };
    }

    // Ordinary runs may have the option set, but always use plain pages. A
    // prepared run must carry both the original request and the selected mode.
    internal static bool CheckedEncoding(JsonElement manifest, bool prepared)
    {
        bool packed = Packed(manifest);
        bool requested = RecordedCompactRequest(manifest);
        if (packed != (prepared && requested)) throw Invalid();
        if (packed)
        {
            _ = Field(manifest, "Status");
            _ = Field(manifest, "RunId");
            _ = Field(manifest, "GameId");
            _ = Field(manifest, "LastLoadId");
        }
        return packed;
    }

    // Input must end at a committed line boundary. A live reader first takes
    // a byte snapshot and clips only the unpublished suffix.
    internal static IEnumerable<string> IndexRows(Stream input)
    {
        var utf8 = new System.Text.UTF8Encoding(false, true);
        byte[] block = new byte[16384];
        using var line = new MemoryStream();
        int count;
        while ((count = input.Read(block, 0, block.Length)) > 0)
        {
            int start = 0;
            while (start < count)
            {
                int lf = Array.IndexOf(block, (byte)10, start, count - start);
                int end = lf < 0 ? count : lf;
                line.Write(block, start, end - start);
                if (lf < 0) break;
                int length = checked((int)line.Length);
                if (length > 0 && line.GetBuffer()[length - 1] == 13) length--;
                string text;
                try { text = utf8.GetString(line.GetBuffer(), 0, length); }
                catch (System.Text.DecoderFallbackException ex)
                { throw new InvalidDataException("Invalid UTF-8 action page index.", ex); }
                if (string.IsNullOrWhiteSpace(text) || text[0] == '\uFEFF' || text.Contains('\r')) throw Invalid();
                yield return text;
                start = lf + 1;
                line.SetLength(0);
            }
        }
        if (line.Length != 0) throw Invalid();
    }

    internal static IEnumerable<string> IndexRows(string path)
    {
        using var stream = File.OpenRead(path);
        foreach (string row in IndexRows(stream)) yield return row;
    }

    private static string Name(JsonElement obj, string field)
    {
        var value = Field(obj, field);
        if (value.ValueKind != JsonValueKind.String || string.IsNullOrWhiteSpace(value.GetString())) throw Invalid();
        return value.GetString()!;
    }

    internal static void CheckReference(JsonElement manifest, JsonElement reference)
    {
        if (Name(manifest, "GameId") != Name(reference, "GameId") ||
            Name(manifest, "LastLoadId") != Name(reference, "LoadId")) throw Invalid();
    }

    internal static void CheckIdentity(JsonElement root, int seat, int turn, int frame, string game, string load)
    {
        var meta = Field(root, "Meta");
        static void CheckNumber(JsonElement obj, string field, int expected)
        {
            var value = Field(obj, field);
            if (expected < 0 || value.ValueKind != JsonValueKind.Number ||
                !value.TryGetInt32(out int number) || number != expected) throw Invalid();
        }
        CheckNumber(meta, "Turn", turn);
        CheckNumber(meta, "EmpireIndex", seat);
        CheckNumber(meta, "SandboxFrame", frame);
        if (Name(meta, "GameId") != game || Name(meta, "LoadId") != load) throw Invalid();
    }

    private static bool Digest(string? s) => s is { Length: 64 } && s.All(char.IsAsciiHexDigit);

    private static void Validate(ActionPageStorage storage, int bytes, string? sha256)
    {
        if (bytes is <= 0 or > MaxBytes || storage.StoredBytes < 18 ||
            storage.StoredBytes > bytes + 1024 * 1024 ||
            !Digest(sha256) || !Digest(storage.StoredSha256)) throw Invalid();
    }

    // The caller must also check the selected mode, the canonical path and
    // matching turn, seat, frame and original owner for every deduplicated row.
    internal static ActionPageStorage? Parse(JsonElement row)
    {
        var path = Field(row, "RelativePath");
        var size = Field(row, "StoredBytes");
        var digest = Field(row, "StoredSha256");
        if (path.ValueKind != JsonValueKind.String) throw Invalid();
        string name = path.GetString()!;
        if (name.EndsWith(Suffix(false), StringComparison.Ordinal))
        {
            if (size.ValueKind != JsonValueKind.Undefined || digest.ValueKind != JsonValueKind.Undefined)
                throw Invalid();
            return null;
        }

        foreach (string key in new[] { "Turn", "Seat", "Seq", "Stage", "SandboxFrame", "Deduplicated" })
            _ = Field(row, key);
        var length = Field(row, "Bytes");
        var identity = Field(row, "Sha256");
        if (!name.EndsWith(Suffix(true), StringComparison.Ordinal) ||
            size.ValueKind != JsonValueKind.Number || !size.TryGetInt32(out int storedBytes) ||
            length.ValueKind != JsonValueKind.Number || !length.TryGetInt32(out int bytes) ||
            digest.ValueKind != JsonValueKind.String || identity.ValueKind != JsonValueKind.String) throw Invalid();
        var stored = new ActionPageStorage(storedBytes, digest.GetString()!);
        Validate(stored, bytes, identity.GetString());
        return stored with { StoredSha256 = stored.StoredSha256.ToLowerInvariant() };
    }

    internal static (byte[] Data, ActionPageStorage Storage) Encode(byte[] raw)
    {
        if (raw is not { Length: > 0 and <= MaxBytes }) throw Invalid();
        using var sink = new MemoryStream();
        using (var encoder = new GZipStream(sink, CompressionLevel.Optimal, leaveOpen: true))
            encoder.Write(raw);
        var data = sink.ToArray();
        if (data.Length == 0 || data.Length > raw.Length + 1024 * 1024) throw Invalid();
        return (data, new(data.Length, Convert.ToHexString(SHA256.HashData(data)).ToLowerInvariant()));
    }

    internal static byte[] Decode(ReadOnlyMemory<byte> encoded, ActionPageStorage stored, int bytes, string sha256)
    {
        Validate(stored, bytes, sha256);
        if (encoded.Length != stored.StoredBytes ||
            !Convert.ToHexString(SHA256.HashData(encoded.Span)).Equals(stored.StoredSha256, StringComparison.OrdinalIgnoreCase))
            throw Invalid();

        // Only the fixed 10-byte header is written. Check the DEFLATE boundary
        // independently: GZipStream alone accepts concatenated or padded input.
        var span = encoded.Span;
        if (span[0] != 31 || span[1] != 139 || span[2] != 8 || span[3] != 0 ||
            BinaryPrimitives.ReadUInt32LittleEndian(span[^4..]) != (uint)bytes)
            throw Invalid();
        var result = new byte[bytes];
        using (var source = new CompressedInput(encoded[10..^8], exact: true))
        using (var decoder = new DeflateStream(source, CompressionMode.Decompress))
        {
            try { decoder.ReadExactly(result); }
            catch (EndOfStreamException) { throw Invalid(); }
            if (decoder.ReadByte() != -1 || source.Remaining != 0) throw Invalid();
        }
        if (!Convert.ToHexString(SHA256.HashData(result)).Equals(sha256, StringComparison.OrdinalIgnoreCase))
            throw Invalid();

        // The standard gzip reader validates CRC32 and the size trailer.
        // The first pass bounded the member and rejected any trailing bytes.
        using (var input = new CompressedInput(encoded, exact: false))
        using (var gzip = new GZipStream(input, CompressionMode.Decompress))
            gzip.CopyTo(Stream.Null);
        return result;
    }

    // Reserve one byte until the decoder asks for it. A stream ending before
    // that byte leaves Remaining positive. A truncated stream needs another
    // refill, which is an error even on runtimes that tolerate a short input.
    private sealed class CompressedInput(ReadOnlyMemory<byte> data, bool exact) : Stream
    {
        private int offset;
        internal int Remaining => data.Length - offset;
        public override int Read(Span<byte> buffer)
        {
            if (buffer.IsEmpty) return 0;
            if (exact && Remaining == 0) throw Invalid();
            int available = exact && Remaining > 1 ? Remaining - 1 : Remaining;
            int count = Math.Min(buffer.Length, available);
            data.Span.Slice(offset, count).CopyTo(buffer);
            offset += count;
            return count;
        }
        public override int Read(byte[] buffer, int start, int count) => Read(buffer.AsSpan(start, count));
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => data.Length;
        public override long Position { get => offset; set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override long Seek(long value, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int start, int count) => throw new NotSupportedException();
    }

    internal static byte[] Read(string path, ActionPageStorage stored, int bytes, string sha256, bool live = false)
    {
        Validate(stored, bytes, sha256);
        var item = new FileInfo(path);
        if (!path.EndsWith(Suffix(true), StringComparison.Ordinal) ||
            !item.Exists || (item.Attributes & FileAttributes.ReparsePoint) != 0 ||
            item.Directory is not { } directory || (directory.Attributes & FileAttributes.ReparsePoint) != 0)
            throw Invalid();
        byte[] data;
        using (var input = new FileStream(item.FullName, FileMode.Open, FileAccess.Read,
            live ? FileShare.ReadWrite | FileShare.Delete : FileShare.Read, 65536, FileOptions.SequentialScan))
        {
            if (input.Length != stored.StoredBytes) throw Invalid();
            data = new byte[stored.StoredBytes];
            input.ReadExactly(data);
            if (input.Length != data.Length) throw Invalid();
        }
        return Decode(data, stored, bytes, sha256);
    }
}
