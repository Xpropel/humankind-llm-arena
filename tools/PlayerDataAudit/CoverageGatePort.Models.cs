using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

public static partial class CoverageGatePort
{
    public sealed record BaselineEntry(string Domain, int Baseline);

    public sealed class CoverageFieldRow
    {
        public string Domain { get; set; } = string.Empty;
        public string Model { get; set; } = string.Empty;
        public string Field { get; set; } = string.Empty;
        public int Baseline { get; set; }
        public bool Present { get; set; }
        public int Frames { get; set; }
        public int Pairs { get; set; }
        public int Changes { get; set; }
        public List<int> Sources { get; set; } = new List<int>();
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? Tier { get; set; }
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public bool? ActionConfirmed { get; set; }
    }

    public sealed class CoverageGroupSummary
    {
        public int Baseline { get; set; }
        public int Observed { get; set; }
        public int Total { get; set; }
        public double RawPct { get; set; }
        public int Absent { get; set; }
        public int Changed { get; set; }
        public int Comparable { get; set; }
        public int Missing { get; set; }
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public int? Needed { get; set; }
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public bool? Meets99 { get; set; }
        public int RestrictedByPolicy { get; set; }
        public int InactiveDlc { get; set; }
        public int EligibleObserved { get; set; }
        public int EligibleTotal { get; set; }
        public double EligiblePct { get; set; }
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public int? EligibleNeeded { get; set; }
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public bool? EligibleMeets99 { get; set; }
        public int UnexpectedRestricted { get; set; }
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public CoverageTierSummary? Tiers { get; set; }
    }

    public sealed class AdditionalModelSummary
    {
        public int Total { get; set; }
        public int Observed { get; set; }
        public int Changed { get; set; }
    }

    public sealed class AdditionalFieldsSummaryDto
    {
        public int Total { get; set; }
        public int Observed { get; set; }
        public int Unobserved { get; set; }
        public int Changed { get; set; }
        public int Comparable { get; set; }
        public double ObservedPct { get; set; }
        public Dictionary<string, AdditionalModelSummary> ByModel { get; set; } = new Dictionary<string, AdditionalModelSummary>(StringComparer.Ordinal);
    }

    public sealed class CoverageSourceEntry
    {
        public string Mode { get; set; } = string.Empty;
        public int Frames { get; set; }
        public string Sha256 { get; set; } = string.Empty;
        public string Name { get; set; } = string.Empty;
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public Dictionary<string, object?>? Campaign { get; set; }
    }

    public sealed class CoverageDiffBlock
    {
        [JsonPropertyName("raw_delta")] public int RawDelta { get; set; }
        [JsonPropertyName("raw_pct_delta")] public double RawPctDelta { get; set; }
        [JsonPropertyName("eligible_delta")] public int EligibleDelta { get; set; }
        [JsonPropertyName("eligible_pct_delta")] public double EligiblePctDelta { get; set; }
        [JsonPropertyName("prior_raw")] public int PriorRaw { get; set; }
        [JsonPropertyName("current_raw")] public int CurrentRaw { get; set; }
        [JsonPropertyName("prior_eligible")] public int PriorEligible { get; set; }
        [JsonPropertyName("current_eligible")] public int CurrentEligible { get; set; }
    }

    public sealed class AdditionalDiffBlock
    {
        [JsonPropertyName("prior_observed")] public int PriorObserved { get; set; }
        [JsonPropertyName("current_observed")] public int CurrentObserved { get; set; }
        [JsonPropertyName("additional_delta")] public int AdditionalDelta { get; set; }
        [JsonPropertyName("prior_total")] public int PriorTotal { get; set; }
        [JsonPropertyName("current_total")] public int CurrentTotal { get; set; }
        [JsonPropertyName("additional_total_delta")] public int AdditionalTotalDelta { get; set; }
    }

    public sealed class CoverageComparison
    {
        public string? PriorVersion { get; set; }
        public string? CurrentVersion { get; set; }
        public int PriorFrames { get; set; }
        public int CurrentFrames { get; set; }
        [JsonPropertyName("raw_delta")] public int RawDelta { get; set; }
        [JsonPropertyName("raw_pct_delta")] public double RawPctDelta { get; set; }
        [JsonPropertyName("eligible_delta")] public int EligibleDelta { get; set; }
        [JsonPropertyName("eligible_pct_delta")] public double EligiblePctDelta { get; set; }
        [JsonPropertyName("additional_delta")] public int AdditionalDelta { get; set; }
        [JsonPropertyName("additional_total_delta")] public int AdditionalTotalDelta { get; set; }
        public CoverageDiffBlock AllOriginal { get; set; } = new CoverageDiffBlock();
        public CoverageDiffBlock ResearchTable { get; set; } = new CoverageDiffBlock();
        public AdditionalDiffBlock AdditionalFields { get; set; } = new AdditionalDiffBlock();
        public Dictionary<string, CoverageDiffBlock> Systems { get; set; } = new Dictionary<string, CoverageDiffBlock>(StringComparer.Ordinal);
    }

    public sealed class CoverageReport
    {
        public int Schema { get; set; } = 1;
        public string Version { get; set; } = string.Empty;
        public Dictionary<string, string> Build { get; set; } = new Dictionary<string, string>(StringComparer.Ordinal);
        public int Frames { get; set; }
        public CoverageGroupSummary ResearchTable { get; set; } = new CoverageGroupSummary();
        public CoverageGroupSummary OtherOriginal { get; set; } = new CoverageGroupSummary();
        public string FrozenSha256 { get; set; } = BaseSha;
        public List<CoverageSourceEntry> Sources { get; set; } = new List<CoverageSourceEntry>();
        public CoverageGroupSummary AllOriginal { get; set; } = new CoverageGroupSummary();
        public bool DlcExpansionObserved { get; set; }
        public int AdditionalFields { get; set; }
        public AdditionalFieldsSummaryDto AdditionalFieldsSummary { get; set; } = new AdditionalFieldsSummaryDto();
        public Dictionary<string, CoverageGroupSummary> Systems { get; set; } = new Dictionary<string, CoverageGroupSummary>(StringComparer.Ordinal);
        public bool SampleThreshold { get; set; }
        public bool EligibleSampleThreshold { get; set; }
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public bool? Merged { get; set; }
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public int? MergedSourceCount { get; set; }
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? MergedBridgeMvid { get; set; }
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? MergedSha256 { get; set; }
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public CoverageComparison? Comparison { get; set; }
    }

    internal sealed record CsvCounter(int NonNull, int Pairs, int Changes, int Seen = 0, int NonZero = 0, CsvTierDiag? Diag = null);

    internal sealed class CheckedAuditFile
    {
        public string Mode { get; set; } = string.Empty;
        public string Version { get; set; } = string.Empty;
        public int Frames { get; set; }
        public string Sha256 { get; set; } = string.Empty;
        public Dictionary<string, string> Build { get; set; } = new Dictionary<string, string>(StringComparer.Ordinal);
        public List<string> FrameKeys { get; set; } = new List<string>();
        public Dictionary<string, object?>? Campaign { get; set; }
        public Dictionary<(string Model, string Field), CsvCounter> Rows { get; set; } = new Dictionary<(string Model, string Field), CsvCounter>();
    }

    internal static readonly JsonSerializerOptions PrettyJson = new JsonSerializerOptions
    {
        WriteIndented = true,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    internal static void Require(bool ok, string message)
    {
        if (!ok) throw new InvalidDataException(message);
    }

    internal static string Sha256Lower(byte[] bytes) =>
        Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();

    internal static string StripBom(string text) =>
        text.Length > 0 && text[0] == '\uFEFF' ? text.Substring(1) : text;

    internal static bool IsHexText(string? value, int expectedLength)
    {
        if (value == null || value.Length != expectedLength) return false;
        bool nonZero = false;
        for (int i = 0; i < value.Length; i++)
        {
            char c = value[i];
            bool ok = (c >= '0' && c <= '9') || (c >= 'a' && c <= 'f') || (c >= 'A' && c <= 'F');
            if (!ok) return false;
            if (c != '0') nonZero = true;
        }
        return nonZero;
    }

    internal static double RoundPct(int num, int den) =>
        den > 0 ? Math.Round(100.0 * num / den, 2, MidpointRounding.ToEven) : 0.0;

    internal static double Round2(double value) =>
        Math.Round(value, 2, MidpointRounding.ToEven);

    // Parses JSON strictly rejecting duplicate object property names at every nesting depth.
    internal static JsonElement ParseStrictJsonElement(string jsonText)
    {
        string clean = StripBom(jsonText);
        var reader = new Utf8JsonReader(Encoding.UTF8.GetBytes(clean), new JsonReaderOptions { CommentHandling = JsonCommentHandling.Disallow });
        ValidateNoDuplicateKeys(ref reader);
        using var doc = JsonDocument.Parse(clean);
        return doc.RootElement.Clone();
    }

    private static void ValidateNoDuplicateKeys(ref Utf8JsonReader reader)
    {
        while (reader.Read())
        {
            if (reader.TokenType == JsonTokenType.StartObject)
                ValidateObjectKeys(ref reader);
            else if (reader.TokenType == JsonTokenType.StartArray)
                ValidateArrayKeys(ref reader);
        }
    }

    private static void ValidateObjectKeys(ref Utf8JsonReader reader)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        while (reader.Read())
        {
            if (reader.TokenType == JsonTokenType.EndObject) return;
            Require(reader.TokenType == JsonTokenType.PropertyName, "expected JSON property name");
            string name = reader.GetString() ?? string.Empty;
            Require(seen.Add(name), "duplicate key in evidence receipt");
            Require(reader.Read(), "truncated JSON value");
            if (reader.TokenType == JsonTokenType.StartObject) ValidateObjectKeys(ref reader);
            else if (reader.TokenType == JsonTokenType.StartArray) ValidateArrayKeys(ref reader);
        }
        throw new InvalidDataException("unterminated JSON object");
    }

    private static void ValidateArrayKeys(ref Utf8JsonReader reader)
    {
        while (reader.Read())
        {
            if (reader.TokenType == JsonTokenType.EndArray) return;
            if (reader.TokenType == JsonTokenType.StartObject) ValidateObjectKeys(ref reader);
            else if (reader.TokenType == JsonTokenType.StartArray) ValidateArrayKeys(ref reader);
        }
        throw new InvalidDataException("unterminated JSON array");
    }

    internal static List<Dictionary<string, string>> ParseCsvWithHeader(string csvText) =>
        ParseHeaderRows(csvText, fieldReport: false, out _);

    private static List<Dictionary<string, string>> ParseHeaderRows(string csvText, bool fieldReport, out bool archived)
    {
        var rows = ParseCsvRows(StripBom(csvText));
        Require(rows.Count >= 1, "empty CSV");
        var header = rows[0];
        archived = fieldReport && AuditReportLabels.NormalizeColumns(header);
        var result = new List<Dictionary<string, string>>(Math.Max(0, rows.Count - 1));
        for (int r = 1; r < rows.Count; r++)
        {
            var cols = rows[r];
            var map = new Dictionary<string, string>(StringComparer.Ordinal);
            for (int c = 0; c < header.Count; c++)
                map[header[c]] = c < cols.Count ? cols[c] : string.Empty;
            result.Add(map);
        }
        return result;
    }

    private static List<List<string>> ParseCsvRows(string text)
    {
        var rows = new List<List<string>>();
        var row = new List<string>();
        var cell = new StringBuilder();
        bool inQuotes = false;
        int i = 0;
        while (i < text.Length)
        {
            char c = text[i];
            if (inQuotes)
            {
                if (c == '"')
                {
                    if (i + 1 < text.Length && text[i + 1] == '"') { cell.Append('"'); i += 2; }
                    else { inQuotes = false; i++; }
                }
                else { cell.Append(c); i++; }
            }
            else if (c == '"' && cell.Length == 0) { inQuotes = true; i++; }
            else if (c == ',') { row.Add(cell.ToString()); cell.Clear(); i++; }
            else if (c == '\r' || c == '\n')
            {
                row.Add(cell.ToString()); cell.Clear();
                rows.Add(row); row = new List<string>();
                if (c == '\r' && i + 1 < text.Length && text[i + 1] == '\n') i += 2;
                else i++;
            }
            else { cell.Append(c); i++; }
        }
        if (cell.Length > 0 || row.Count > 0)
        {
            row.Add(cell.ToString());
            rows.Add(row);
        }
        return rows;
    }

    internal static string EscapeCsv(string? value)
    {
        string s = value ?? string.Empty;
        if (s.IndexOfAny(new[] { ',', '"', '\r', '\n' }) < 0) return s;
        return "\"" + s.Replace("\"", "\"\"") + "\"";
    }

    internal static int ReadStrictInt(JsonElement obj, string prop)
    {
        if (!(obj.TryGetProperty(prop, out var el) && el.ValueKind == JsonValueKind.Number && el.TryGetInt32(out int v)))
            throw new InvalidDataException("non-integer campaign identity");
        return v;
    }

    internal static long ReadStrictLong(JsonElement obj, string prop)
    {
        if (obj.TryGetProperty(prop, out var el) && el.ValueKind == JsonValueKind.Number)
        {
            string raw = el.GetRawText();
            if (raw.IndexOf('.') < 0 && raw.IndexOf('e') < 0 && raw.IndexOf('E') < 0 && el.TryGetInt64(out long v))
                return v;
        }
        throw new InvalidDataException("non-integer campaign identity: " + prop);
    }

    internal static double ReadStrictFiniteDouble(JsonElement obj, string prop)
    {
        if (obj.TryGetProperty(prop, out var el) && el.ValueKind == JsonValueKind.Number &&
            el.TryGetDouble(out double d) && double.IsFinite(d))
            return d;
        throw new InvalidDataException("non-finite numeric property: " + prop);
    }

    internal static string? ReadStrictOptString(JsonElement obj, string prop)
    {
        if (!obj.TryGetProperty(prop, out var el) || el.ValueKind == JsonValueKind.Null) return null;
        if (el.ValueKind == JsonValueKind.String) return el.GetString();
        throw new InvalidDataException("non-string property: " + prop);
    }

    internal static bool ReadStrictBool(JsonElement obj, string prop)
    {
        if (!(obj.TryGetProperty(prop, out var el) &&
              (el.ValueKind == JsonValueKind.True || el.ValueKind == JsonValueKind.False)))
            throw new InvalidDataException("non-boolean receipt property " + prop);
        return el.GetBoolean();
    }

    internal static string ReadStrictString(JsonElement obj, string prop)
    {
        if (!(obj.TryGetProperty(prop, out var el) && el.ValueKind == JsonValueKind.String))
            throw new InvalidDataException("missing string property " + prop);
        return el.GetString() ?? string.Empty;
    }

    internal static string ComputeCanonicalMergeSha256(string version, Dictionary<string, string> normBuild, IEnumerable<string> sourceShas)
    {
        var sb = new StringBuilder();
        sb.Append("{\"Build\":{");
        var orderedKeys = normBuild.Keys.OrderBy(k => k, StringComparer.Ordinal).ToArray();
        for (int i = 0; i < orderedKeys.Length; i++)
        {
            if (i > 0) sb.Append(',');
            string k = orderedKeys[i];
            sb.Append(JsonSerializer.Serialize(k)).Append(':').Append(JsonSerializer.Serialize(normBuild[k]));
        }
        sb.Append("},\"Sources\":[");
        int idx = 0;
        foreach (string s in sourceShas)
        {
            if (idx++ > 0) sb.Append(',');
            sb.Append(JsonSerializer.Serialize(s.ToLowerInvariant()));
        }
        sb.Append("],\"Version\":").Append(JsonSerializer.Serialize(version)).Append('}');
        return Sha256Lower(Encoding.UTF8.GetBytes(sb.ToString()));
    }

    internal static bool ParseIntCell(Dictionary<string, string> row, string key, out int value)
    {
        value = 0;
        return row.TryGetValue(key, out string? raw) &&
            int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out value);
    }

    internal static void WriteFreshUtf8BomCsv(string path, IEnumerable<string> header, IEnumerable<IEnumerable<string>> rows)
    {
        using var fs = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        using var sw = new StreamWriter(fs, new UTF8Encoding(encoderShouldEmitUTF8Identifier: true)) { NewLine = "\n" };
        sw.WriteLine(string.Join(",", header.Select(EscapeCsv)));
        foreach (var r in rows)
            sw.WriteLine(string.Join(",", r.Select(EscapeCsv)));
    }

    internal static void WriteFreshUtf8Json(string path, object payload)
    {
        using var fs = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        using var sw = new StreamWriter(fs, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false)) { NewLine = "\n" };
        sw.Write(JsonSerializer.Serialize(payload, PrettyJson));
    }

    public static CoverageComparison CompareReports(CoverageReport current, JsonElement prior)
    {
        Require(prior.ValueKind == JsonValueKind.Object, "prior report must be a JSON object");
        if (prior.TryGetProperty("FrozenSha256", out var shaEl))
            Require(shaEl.ValueKind == JsonValueKind.String && shaEl.GetString() == BaseSha, "prior report uses a different frozen denominator");
        foreach (string sec in new[] { "AllOriginal", "ResearchTable", "Systems" })
        {
            if (!(prior.TryGetProperty(sec, out var secEl) && secEl.ValueKind == JsonValueKind.Object))
                throw new InvalidDataException("prior report missing " + sec);
        }
        var pAll = prior.GetProperty("AllOriginal");
        var pRes = prior.GetProperty("ResearchTable");
        var pSys = prior.GetProperty("Systems");
        Require(ReadStrictInt(pAll, "Total") == 3011 && ReadStrictInt(pRes, "Total") == 2795, "prior report does not match frozen 2795/3011 denominators");

        static CoverageDiffBlock Diff(CoverageGroupSummary cur, JsonElement prev)
        {
            int pRaw = ReadStrictInt(prev, "Observed");
            double pRawPct = ReadStrictFiniteDouble(prev, "RawPct");
            int pElig = prev.TryGetProperty("EligibleObserved", out _) ? ReadStrictInt(prev, "EligibleObserved") : pRaw;
            double pEligPct = prev.TryGetProperty("EligiblePct", out _) ? ReadStrictFiniteDouble(prev, "EligiblePct") : pRawPct;
            return new CoverageDiffBlock { RawDelta = cur.Observed - pRaw, RawPctDelta = Round2(cur.RawPct - pRawPct), EligibleDelta = cur.EligibleObserved - pElig, EligiblePctDelta = Round2(cur.EligiblePct - pEligPct), PriorRaw = pRaw, CurrentRaw = cur.Observed, PriorEligible = pElig, CurrentEligible = cur.EligibleObserved };
        }

        var sysDeltas = new Dictionary<string, CoverageDiffBlock>(StringComparer.Ordinal);
        foreach (string name in Systems)
        {
            if (!(pSys.TryGetProperty(name, out var sEl) && sEl.ValueKind == JsonValueKind.Object))
                throw new InvalidDataException("prior report missing system " + name);
            sysDeltas[name] = Diff(current.Systems[name], sEl);
        }
        bool hasAfs = prior.TryGetProperty("AdditionalFieldsSummary", out var afsEl) && afsEl.ValueKind == JsonValueKind.Object;
        int prevAddObs = hasAfs && afsEl.TryGetProperty("Observed", out _) ? ReadStrictInt(afsEl, "Observed") : 0;
        int prevAddTot = hasAfs && afsEl.TryGetProperty("Total", out _)
            ? ReadStrictInt(afsEl, "Total")
            : (prior.TryGetProperty("AdditionalFields", out _) ? ReadStrictInt(prior, "AdditionalFields") : 0);
        int curAddObs = current.AdditionalFieldsSummary.Observed;
        int curAddTot = current.AdditionalFieldsSummary.Total;
        var overall = Diff(current.AllOriginal, pAll);
        return new CoverageComparison
        {
            PriorVersion = ReadStrictOptString(prior, "Version"),
            CurrentVersion = current.Version,
            PriorFrames = prior.TryGetProperty("Frames", out _) ? ReadStrictInt(prior, "Frames") : 0,
            CurrentFrames = current.Frames,
            RawDelta = overall.RawDelta, RawPctDelta = overall.RawPctDelta, EligibleDelta = overall.EligibleDelta, EligiblePctDelta = overall.EligiblePctDelta,
            AdditionalDelta = curAddObs - prevAddObs, AdditionalTotalDelta = curAddTot - prevAddTot,
            AllOriginal = overall, ResearchTable = Diff(current.ResearchTable, pRes),
            AdditionalFields = new AdditionalDiffBlock { PriorObserved = prevAddObs, CurrentObserved = curAddObs, AdditionalDelta = curAddObs - prevAddObs, PriorTotal = prevAddTot, CurrentTotal = curAddTot, AdditionalTotalDelta = curAddTot - prevAddTot },
            Systems = sysDeltas
        };
    }

    public static void Save(string outJsonPath, CoverageReport report, IReadOnlyList<CoverageFieldRow> fields)
    {
        string csvPath = Path.ChangeExtension(outJsonPath, ".csv");
        Require(Path.GetExtension(outJsonPath).Equals(".json", StringComparison.OrdinalIgnoreCase) && !File.Exists(outJsonPath) && !File.Exists(csvPath), "use a new .json report name");
        var header = new[] { "Domain", "Model", "Field", "Baseline", "Present", "Frames", "Pairs", "Changes", "Sources" };
        var dataRows = fields.Select(r => (IEnumerable<string>)new[] { r.Domain, r.Model, r.Field, r.Baseline.ToString(CultureInfo.InvariantCulture), r.Present ? "True" : "False", r.Frames.ToString(CultureInfo.InvariantCulture), r.Pairs.ToString(CultureInfo.InvariantCulture), r.Changes.ToString(CultureInfo.InvariantCulture), string.Join(" ", r.Sources.Select(s => s.ToString(CultureInfo.InvariantCulture))) });
        WriteFreshUtf8BomCsv(csvPath, header, dataRows);
        WriteFreshUtf8Json(outJsonPath, report);
    }

}
