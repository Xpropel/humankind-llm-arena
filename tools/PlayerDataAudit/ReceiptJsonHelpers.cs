using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Numerics;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

internal sealed class ReceiptAuditError : Exception
{
    public ReceiptAuditError(string code) : base(code) { }
}

internal enum RKind { Null, Bool, Int, Decimal, String, Array, Object }

internal sealed class RVal
{
    public RKind Kind { get; private init; }
    public bool BoolVal { get; private init; }
    public BigInteger IntVal { get; private init; }
    public decimal DecVal { get; private init; }
    public string StrVal { get; private init; } = string.Empty;
    public List<RVal> ArrVal { get; private init; } = new();
    public Dictionary<string, RVal> ObjVal { get; private init; } = new(StringComparer.Ordinal);
    public string RawNum { get; private init; } = string.Empty;

    public static readonly RVal Null = new() { Kind = RKind.Null };
    public static RVal FromBool(bool b) => new() { Kind = RKind.Bool, BoolVal = b };
    public static RVal FromInt(BigInteger i, string raw) => new() { Kind = RKind.Int, IntVal = i, RawNum = raw };
    public static RVal FromDec(decimal d, string raw) => new() { Kind = RKind.Decimal, DecVal = d, RawNum = raw };
    public static RVal FromStr(string s) => new() { Kind = RKind.String, StrVal = s };
    public static RVal FromArr(List<RVal> a) => new() { Kind = RKind.Array, ArrVal = a };
    public static RVal FromObj(Dictionary<string, RVal> o) => new() { Kind = RKind.Object, ObjVal = o };

    public bool IsNull => Kind == RKind.Null;
    public bool IsBool => Kind == RKind.Bool;
    public bool IsInt => Kind == RKind.Int;
    public bool IsDec => Kind == RKind.Decimal;
    public bool IsStr => Kind == RKind.String;
    public bool IsArr => Kind == RKind.Array;
    public bool IsObj => Kind == RKind.Object;

    public RVal? Get(string key) =>
        Kind == RKind.Object && ObjVal.TryGetValue(key, out RVal? v) ? v : null;

    public bool Has(string key) =>
        Kind == RKind.Object && ObjVal.ContainsKey(key);

    public string? GetStr(string key) => Get(key) is { IsStr: true } s ? s.StrVal : null;
    public bool? GetBool(string key) => Get(key) is { IsBool: true } b ? b.BoolVal : null;
    public decimal? AsExactDecimal() =>
        Kind == RKind.Decimal ? DecVal :
        Kind == RKind.Int ? (decimal?)TryBigToDecimal(IntVal) : null;

    private static decimal? TryBigToDecimal(BigInteger value)
    {
        try { return (decimal)value; }
        catch (OverflowException) { return null; }
    }
}

internal static class ReceiptJson
{
    public static readonly UTF8Encoding Utf8Strict = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);
    public static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);
    private static readonly Regex Hex64LowerOrUpper = new(@"\A[A-Fa-f0-9]+\z", RegexOptions.Compiled);
    private static readonly Regex Hex64Upper = new(@"\A[A-F0-9]{64}\z", RegexOptions.Compiled);
    private static readonly Regex Hex32Lower = new(@"\A[0-9a-f]{32}\z", RegexOptions.Compiled);
    private static readonly Regex UIntStrRegex = new(@"\A(0|[1-9][0-9]{0,19})\z", RegexOptions.Compiled);
    private static readonly BigInteger TwoPow64 = BigInteger.One << 64;
    private const int MaxDepth = 64;

    public static void Need(bool ok, string code)
    {
        if (!ok) throw new ReceiptAuditError(code);
    }

    public static RVal Parse(byte[] raw, bool allowBom = false, bool caseInsensitiveKeys = false, string dupErr = "duplicate_field", string nonFiniteErr = "non_finite")
    {
        int off = 0;
        if (allowBom && raw.Length >= 3 && raw[0] == 0xEF && raw[1] == 0xBB && raw[2] == 0xBF) off = 3;
        string text = Utf8Strict.GetString(raw, off, raw.Length - off);
        return Parse(text, caseInsensitiveKeys, dupErr, nonFiniteErr);
    }

    public static RVal Parse(string text, bool caseInsensitiveKeys = false, string dupErr = "duplicate_field", string nonFiniteErr = "non_finite")
    {
        var p = new Parser(text, caseInsensitiveKeys, dupErr, nonFiniteErr);
        return p.ParseRoot();
    }

    public static byte[] ReadRegularFile(string path, long limit = 16L * 1024 * 1024, bool rejectEmpty = true)
    {
        Need(!IsLink(path) && File.Exists(path), "absent_or_oversize");
        var info = new FileInfo(path);
        Need((rejectEmpty ? info.Length > 0 : info.Length >= 0) && info.Length <= limit, "absent_or_oversize");
        byte[] data = File.ReadAllBytes(path);
        Need(data.Length <= limit && (!rejectEmpty || data.Length > 0), "oversize");
        return data;
    }

    public static bool IsLink(string path)
    {
        if (!File.Exists(path) && !Directory.Exists(path)) return false;
        var attrs = File.GetAttributes(path);
        return (attrs & FileAttributes.ReparsePoint) != 0;
    }

    public static byte[] ReadGzip(string path, long maxCompressed = 128L * 1024 * 1024, long maxDecompressed = 256L * 1024 * 1024)
    {
        byte[] gz = ReadRegularFile(path, maxCompressed, rejectEmpty: true);
        using var input = new MemoryStream(gz);
        using var gzip = new GZipStream(input, CompressionMode.Decompress);
        using var output = new MemoryStream();
        byte[] buf = new byte[65536];
        long total = 0;
        int got;
        while ((got = gzip.Read(buf, 0, buf.Length)) > 0)
        {
            total += got;
            Need(total <= maxDecompressed, "oversize");
            output.Write(buf, 0, got);
        }
        return output.ToArray();
    }

    public static List<RVal> ReadJournalLines(string path, bool allowBom = false, bool requireTrailingNewline = false, string dupErr = "duplicate_field", string nonFiniteErr = "non_finite")
    {
        byte[] raw = ReadRegularFile(path, rejectEmpty: true);
        if (requireTrailingNewline) Need(raw.Length > 0 && raw[^1] == (byte)'\n', "unfinished_journal");
        int off = (allowBom && raw.Length >= 3 && raw[0] == 0xEF && raw[1] == 0xBB && raw[2] == 0xBF) ? 3 : 0;
        string text = Utf8Strict.GetString(raw, off, raw.Length - off);
        var list = new List<RVal>();
        int start = 0;
        while (start < text.Length)
        {
            int nl = text.IndexOf('\n', start);
            int end = nl < 0 ? text.Length : nl;
            string line = text.Substring(start, end - start);
            if (line.EndsWith('\r')) line = line.Substring(0, line.Length - 1);
            start = nl < 0 ? text.Length : nl + 1;
            if (line.Length == 0 && nl < 0) break;
            list.Add(Parse(line, caseInsensitiveKeys: false, dupErr, nonFiniteErr));
        }
        return list;
    }

    public static string Sha256Lower(byte[] data)
    {
        using var sha = SHA256.Create();
        return Convert.ToHexString(sha.ComputeHash(data)).ToLowerInvariant();
    }

    public static string Sha256Upper(byte[] data)
    {
        using var sha = SHA256.Create();
        return Convert.ToHexString(sha.ComputeHash(data));
    }

    public static string Sha256UpperUtf8(string s) => Sha256Upper(Utf8NoBom.GetBytes(s));

    public static string DigestHex(RVal? v, int n = 64, bool requireNonZero = true)
    {
        Need(v is { IsStr: true } && v.StrVal.Length == n && Hex64LowerOrUpper.IsMatch(v.StrVal), "invalid_digest");
        string s = v!.StrVal;
        if (requireNonZero)
        {
            bool anyNonZero = s.Any(c => c != '0');
            Need(anyNonZero, "invalid_digest");
        }
        return s.ToLowerInvariant();
    }

    public static string ProofUpper64(RVal? v)
    {
        Need(v is { IsStr: true } && Hex64Upper.IsMatch(v.StrVal), "malformed-digest");
        return v!.StrVal;
    }

    public static bool IsLowerHex32(string? s) => s != null && Hex32Lower.IsMatch(s);

    public static BigInteger ExactInt(RVal? v, long low = 0, string code = "invalid_integer")
    {
        Need(v is { IsInt: true } && v.IntVal >= low, code);
        return v!.IntVal;
    }

    public static BigInteger ParseUIntStr(RVal? v, long low = 0, string code = "invalid_selection")
    {
        Need(v is { IsStr: true } && UIntStrRegex.IsMatch(v.StrVal), code);
        var val = BigInteger.Parse(v!.StrVal, CultureInfo.InvariantCulture);
        Need(val >= low, code);
        return val;
    }

    public static bool IsPositiveUInt64(RVal? v) =>
        v is { IsInt: true } && v.IntVal > 0 && v.IntVal < TwoPow64;

    public static string Canonical(RVal v)
    {
        var sb = new StringBuilder();
        WriteCanonical(v, sb);
        return sb.ToString();
    }

    public static bool Equal(RVal? a, RVal? b)
    {
        if (ReferenceEquals(a, b)) return true;
        if (a == null || b == null) return false;
        return Canonical(a) == Canonical(b);
    }

    public static bool EqualObj(RVal? a, RVal? b) =>
        a != null && b != null && Canonical(a) == Canonical(b);

    public static void WriteCanonical(RVal v, StringBuilder sb)
    {
        switch (v.Kind)
        {
            case RKind.Null: sb.Append("null"); break;
            case RKind.Bool: sb.Append(v.BoolVal ? "true" : "false"); break;
            case RKind.Int: sb.Append(v.IntVal.ToString(CultureInfo.InvariantCulture)); break;
            case RKind.Decimal: sb.Append(NormalizeDec(v.DecVal, v.RawNum)); break;
            case RKind.String: AppendQuoted(sb, v.StrVal); break;
            case RKind.Array:
                sb.Append('[');
                for (int i = 0; i < v.ArrVal.Count; i++)
                {
                    if (i > 0) sb.Append(',');
                    WriteCanonical(v.ArrVal[i], sb);
                }
                sb.Append(']');
                break;
            case RKind.Object:
                sb.Append('{');
                var keys = v.ObjVal.Keys.OrderBy(k => k, StringComparer.Ordinal).ToList();
                for (int i = 0; i < keys.Count; i++)
                {
                    if (i > 0) sb.Append(',');
                    AppendQuoted(sb, keys[i]);
                    sb.Append(':');
                    WriteCanonical(v.ObjVal[keys[i]], sb);
                }
                sb.Append('}');
                break;
        }
    }

    private static string NormalizeDec(decimal d, string raw)
    {
        if (raw.IndexOfAny(new[] { 'e', 'E' }) >= 0) return raw.ToLowerInvariant();
        string s = d.ToString(CultureInfo.InvariantCulture);
        if (!s.Contains('.')) return s + ".0";
        return s;
    }

    public static void AppendQuoted(StringBuilder sb, string value)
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
                    if (c < 0x20) sb.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
                    else sb.Append(c);
                    break;
            }
        }
        sb.Append('"');
    }

    public static string DisplayDec(decimal d)
    {
        string s = d.ToString("0.############################", CultureInfo.InvariantCulture);
        return s == "-0" ? "0" : s;
    }

    public static bool NumericEqual(RVal? a, RVal? b)
    {
        if (a == null || b == null) return false;
        if (a.IsInt && b.IsInt) return a.IntVal == b.IntVal;
        if ((a.IsInt || a.IsDec) && (b.IsInt || b.IsDec))
        {
            decimal? da = a.AsExactDecimal();
            decimal? db = b.AsExactDecimal();
            return da.HasValue && db.HasValue && da.Value == db.Value;
        }
        return false;
    }

    private sealed class Parser
    {
        private readonly string _s;
        private readonly bool _ciKeys;
        private readonly string _dupErr;
        private readonly string _nonFiniteErr;
        private int _pos;

        public Parser(string s, bool ciKeys, string dupErr, string nonFiniteErr)
        {
            _s = s;
            _ciKeys = ciKeys;
            _dupErr = dupErr;
            _nonFiniteErr = nonFiniteErr;
        }

        public RVal ParseRoot()
        {
            SkipWs();
            RVal v = ParseValue(0);
            SkipWs();
            Need(_pos == _s.Length, "trailing_json");
            return v;
        }

        private void SkipWs()
        {
            while (_pos < _s.Length && (_s[_pos] == ' ' || _s[_pos] == '\t' || _s[_pos] == '\r' || _s[_pos] == '\n'))
                _pos++;
        }

        private RVal ParseValue(int depth)
        {
            Need(depth <= MaxDepth && _pos < _s.Length, "invalid_json");
            char c = _s[_pos];
            if (c == '{') return ParseObj(depth);
            if (c == '[') return ParseArr(depth);
            if (c == '"') return RVal.FromStr(ParseStr());
            if (Match("true")) return RVal.FromBool(true);
            if (Match("false")) return RVal.FromBool(false);
            if (Match("null")) return RVal.Null;
            if (Match("NaN") || Match("Infinity") || Match("-Infinity"))
                throw new ReceiptAuditError(_nonFiniteErr);
            if (c == '-' || (c >= '0' && c <= '9')) return ParseNum();
            throw new ReceiptAuditError("invalid_json");
        }

        private bool Match(string literal)
        {
            if (string.Compare(_s, _pos, literal, 0, literal.Length, StringComparison.Ordinal) == 0)
            {
                _pos += literal.Length;
                return true;
            }
            return false;
        }

        private RVal ParseObj(int depth)
        {
            _pos++;
            SkipWs();
            var dict = new Dictionary<string, RVal>(StringComparer.Ordinal);
            var seen = _ciKeys ? new HashSet<string>(StringComparer.OrdinalIgnoreCase) : null;
            if (_pos < _s.Length && _s[_pos] == '}') { _pos++; return RVal.FromObj(dict); }
            while (_pos < _s.Length)
            {
                Need(_s[_pos] == '"', "invalid_json");
                string key = ParseStr();
                if (seen != null) Need(seen.Add(key), _dupErr);
                else Need(!dict.ContainsKey(key), _dupErr);
                SkipWs();
                Need(_pos < _s.Length && _s[_pos] == ':', "invalid_json");
                _pos++;
                SkipWs();
                dict[key] = ParseValue(depth + 1);
                SkipWs();
                Need(_pos < _s.Length, "invalid_json");
                if (_s[_pos] == '}') { _pos++; return RVal.FromObj(dict); }
                Need(_s[_pos] == ',', "invalid_json");
                _pos++;
                SkipWs();
            }
            throw new ReceiptAuditError("invalid_json");
        }

        private RVal ParseArr(int depth)
        {
            _pos++;
            SkipWs();
            var list = new List<RVal>();
            if (_pos < _s.Length && _s[_pos] == ']') { _pos++; return RVal.FromArr(list); }
            while (_pos < _s.Length)
            {
                list.Add(ParseValue(depth + 1));
                SkipWs();
                Need(_pos < _s.Length, "invalid_json");
                if (_s[_pos] == ']') { _pos++; return RVal.FromArr(list); }
                Need(_s[_pos] == ',', "invalid_json");
                _pos++;
                SkipWs();
            }
            throw new ReceiptAuditError("invalid_json");
        }

        private string ParseStr()
        {
            _pos++;
            var sb = new StringBuilder();
            while (_pos < _s.Length)
            {
                char c = _s[_pos++];
                if (c == '"') return sb.ToString();
                Need(c >= 0x20, "invalid_json");
                if (c != '\\') { sb.Append(c); continue; }
                Need(_pos < _s.Length, "invalid_json");
                char e = _s[_pos++];
                switch (e)
                {
                    case '"': sb.Append('"'); break;
                    case '\\': sb.Append('\\'); break;
                    case '/': sb.Append('/'); break;
                    case 'b': sb.Append('\b'); break;
                    case 'f': sb.Append('\f'); break;
                    case 'n': sb.Append('\n'); break;
                    case 'r': sb.Append('\r'); break;
                    case 't': sb.Append('\t'); break;
                    case 'u':
                        Need(_pos + 4 <= _s.Length, "invalid_json");
                        ushort u = Convert.ToUInt16(_s.Substring(_pos, 4), 16);
                        _pos += 4;
                        sb.Append((char)u);
                        break;
                    default: throw new ReceiptAuditError("invalid_json");
                }
            }
            throw new ReceiptAuditError("invalid_json");
        }

        private RVal ParseNum()
        {
            int start = _pos;
            if (_s[_pos] == '-') _pos++;
            Need(_pos < _s.Length, "invalid_json");
            if (_s[_pos] == '0')
            {
                _pos++;
                Need(_pos >= _s.Length || !char.IsDigit(_s[_pos]), "invalid_json");
            }
            else
            {
                Need(char.IsDigit(_s[_pos]), "invalid_json");
                while (_pos < _s.Length && char.IsDigit(_s[_pos])) _pos++;
            }
            bool isFloat = false;
            if (_pos < _s.Length && _s[_pos] == '.')
            {
                isFloat = true;
                _pos++;
                Need(_pos < _s.Length && char.IsDigit(_s[_pos]), "invalid_json");
                while (_pos < _s.Length && char.IsDigit(_s[_pos])) _pos++;
            }
            if (_pos < _s.Length && (_s[_pos] == 'e' || _s[_pos] == 'E'))
            {
                isFloat = true;
                _pos++;
                if (_pos < _s.Length && (_s[_pos] == '+' || _s[_pos] == '-')) _pos++;
                Need(_pos < _s.Length && char.IsDigit(_s[_pos]), "invalid_json");
                while (_pos < _s.Length && char.IsDigit(_s[_pos])) _pos++;
            }
            string raw = _s.Substring(start, _pos - start);
            if (!isFloat && BigInteger.TryParse(raw, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out BigInteger bi))
                return RVal.FromInt(bi, raw);
            if (decimal.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out decimal dv))
                return RVal.FromDec(dv, raw);
            throw new ReceiptAuditError(_nonFiniteErr);
        }
    }
}
