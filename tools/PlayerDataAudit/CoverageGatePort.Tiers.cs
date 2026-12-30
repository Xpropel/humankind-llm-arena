using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

public static partial class CoverageGatePort
{
    internal sealed record CsvTierDiag(bool Present, int Zeros, int MinusOnes, int EmptyLists, int ScalarKinds);

    public sealed class CoverageTierSummary
    {
        public int Unobserved { get; set; }
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public int? EmptyCollectionOnly { get; set; }
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public int? OnlyNeg1 { get; set; }
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public int? OnlyZero { get; set; }
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public int? OtherConstant { get; set; }
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public int? ObservedMultiNoDelta { get; set; }
        public int ObservedNoDiag { get; set; }
        public int LiveDelta { get; set; }
        public int Comparable { get; set; }
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public int? ActionConfirmed { get; set; }
        public bool DiagnosticsComplete { get; set; }
        public bool ActionReceiptsProvided { get; set; }
    }

    internal sealed class TierMergeState
    {
        public int SeenFrames;
        public int NonZeroFrames;
        public int EmptyListFrames;
        public int ZeroFrames;
        public int MinusOneFrames;
        public int NonNullFiles;
        public int OnlyZeroFiles;
        public int OnlyNeg1Files;
        public int SingleScalarFiles;
        public bool SawAnyRow;
        public bool AllRowsHaveDiag = true;
    }

    private static readonly string[] DiagColumns =
    {
        "FramesWithZero", "FramesWithMinusOne", "FramesWithEmptyArray", "DistinctNonNullScalarsCappedAt2"
    };

    internal static CsvTierDiag ReadOptionalTierDiag(Dictionary<string, string> r, int totalFrames, int nn)
    {
        int found = 0;
        for (int i = 0; i < DiagColumns.Length; i++)
            if (r.ContainsKey(DiagColumns[i])) found++;
        if (found == 0) return new CsvTierDiag(false, 0, 0, 0, 0);
        Require(found == DiagColumns.Length, "incomplete diagnostic columns in audit CSV");
        if (!(ParseIntCell(r, DiagColumns[0], out int zeros) &&
              ParseIntCell(r, DiagColumns[1], out int minusOnes) &&
              ParseIntCell(r, DiagColumns[2], out int emptyLists) &&
              ParseIntCell(r, DiagColumns[3], out int scalarKinds)))
            throw new InvalidDataException("inconsistent diagnostic counters");
        if (zeros < 0 || zeros > totalFrames || minusOnes < 0 || minusOnes > totalFrames ||
            emptyLists < 0 || emptyLists > totalFrames || scalarKinds < 0 || scalarKinds > 2 ||
            (nn == 0 && scalarKinds != 0))
            throw new InvalidDataException("inconsistent diagnostic counters");
        return new CsvTierDiag(true, zeros, minusOnes, emptyLists, scalarKinds);
    }

    internal static void RecordTierObservation(
        Dictionary<(string Model, string Field), TierMergeState> map,
        (string Model, string Field) key,
        CsvCounter counter)
    {
        if (!map.TryGetValue(key, out var st))
            map[key] = st = new TierMergeState();
        st.SawAnyRow = true;
        st.SeenFrames += counter.Seen;
        st.NonZeroFrames += counter.NonZero;
        if (counter.Diag == null || !counter.Diag.Present)
        {
            st.AllRowsHaveDiag = false;
            return;
        }
        var d = counter.Diag;
        st.EmptyListFrames += d.EmptyLists;
        st.ZeroFrames += d.Zeros;
        st.MinusOneFrames += d.MinusOnes;
        if (counter.NonNull > 0)
        {
            st.NonNullFiles++;
            if (d.ScalarKinds == 1)
            {
                st.SingleScalarFiles++;
                if (d.Zeros == counter.NonNull) st.OnlyZeroFiles++;
                if (d.MinusOnes == counter.NonNull) st.OnlyNeg1Files++;
            }
        }
    }

    internal static void ApplyTierClassifications(
        List<CoverageFieldRow> fields,
        Dictionary<(string Model, string Field), TierMergeState> map,
        string? actionReceiptsPath)
    {
        HashSet<string>? confirmed = actionReceiptsPath == null ? null : LoadConfirmedFields(actionReceiptsPath);
        foreach (var row in fields)
        {
            map.TryGetValue((row.Model, row.Field), out var st);
            bool hasDiag = st != null && st.SawAnyRow && st.AllRowsHaveDiag;
            if (row.Pairs > 0 && row.Changes > 0)
                row.Tier = "LiveDelta";
            else if (row.Frames == 0)
                row.Tier = hasDiag && st!.EmptyListFrames > 0 ? "EmptyCollectionOnly" : "Unobserved";
            else if (!hasDiag)
                row.Tier = "ObservedNoDiag";
            else if (st!.NonZeroFrames == 0 && st.EmptyListFrames > 0 && st.SingleScalarFiles == 0 && st.ZeroFrames == 0 && st.MinusOneFrames == 0)
                row.Tier = "EmptyCollectionOnly";
            else if (st.NonNullFiles > 0 && st.OnlyNeg1Files == st.NonNullFiles)
                row.Tier = "OnlyNeg1";
            else if (st.NonNullFiles > 0 && st.OnlyZeroFiles == st.NonNullFiles)
                row.Tier = "OnlyZero";
            else if (st.NonNullFiles == 1 && st.SingleScalarFiles == 1)
                row.Tier = "OtherConstant";
            else
                row.Tier = "ObservedMultiNoDelta";

            if (confirmed != null)
                row.ActionConfirmed = confirmed.Contains(row.Model + "." + row.Field);
        }
    }

    private static HashSet<string> LoadConfirmedFields(string path)
    {
        Require(File.Exists(path), "action receipts sidecar not found: " + path);
        var confirmed = new HashSet<string>(StringComparer.Ordinal);
        foreach (string raw in File.ReadLines(path, new UTF8Encoding(false, throwOnInvalidBytes: true)))
        {
            string line = raw.Trim();
            if (line.Length == 0) continue;
            var obj = ParseStrictJsonElement(line);
            Require(obj.ValueKind == JsonValueKind.Object, "action receipt row must be a JSON object");
            string? outcome = ReadStrictOptString(obj, "Outcome");
            if (!string.Equals(outcome, "Applied", StringComparison.Ordinal)) continue;
            if (!obj.TryGetProperty("confirmedFields", out var arr) || arr.ValueKind == JsonValueKind.Null) continue;
            Require(arr.ValueKind == JsonValueKind.Array, "confirmedFields must be an array");
            foreach (var item in arr.EnumerateArray())
            {
                Require(item.ValueKind == JsonValueKind.String, "confirmedFields entry must be a string");
                string? name = item.GetString();
                if (!string.IsNullOrWhiteSpace(name)) confirmed.Add(name!);
            }
        }
        return confirmed;
    }

    internal static CoverageTierSummary BuildTierSummary(
        List<CoverageFieldRow> group,
        Dictionary<(string Model, string Field), TierMergeState> map,
        bool actionReceiptsProvided)
    {
        bool diagComplete = group.Count > 0 && group.All(r =>
            r.Frames == 0 || (map.TryGetValue((r.Model, r.Field), out var st) && st.SawAnyRow && st.AllRowsHaveDiag));
        bool anyDiag = group.Any(r => map.TryGetValue((r.Model, r.Field), out var st) && st.SawAnyRow && st.AllRowsHaveDiag);
        return new CoverageTierSummary
        {
            Unobserved = group.Count(r => r.Tier == "Unobserved"),
            EmptyCollectionOnly = anyDiag ? group.Count(r => r.Tier == "EmptyCollectionOnly") : (int?)null,
            OnlyNeg1 = anyDiag ? group.Count(r => r.Tier == "OnlyNeg1") : (int?)null,
            OnlyZero = anyDiag ? group.Count(r => r.Tier == "OnlyZero") : (int?)null,
            OtherConstant = anyDiag ? group.Count(r => r.Tier == "OtherConstant") : (int?)null,
            ObservedMultiNoDelta = anyDiag ? group.Count(r => r.Tier == "ObservedMultiNoDelta") : (int?)null,
            ObservedNoDiag = group.Count(r => r.Tier == "ObservedNoDiag"),
            LiveDelta = group.Count(r => r.Tier == "LiveDelta"),
            Comparable = group.Count(r => r.Pairs > 0),
            ActionConfirmed = actionReceiptsProvided ? group.Count(r => r.ActionConfirmed == true) : (int?)null,
            DiagnosticsComplete = diagComplete,
            ActionReceiptsProvided = actionReceiptsProvided
        };
    }

    internal static void WriteTiersCsv(string outJsonPath, IReadOnlyList<CoverageFieldRow> fields)
    {
        string tiersPath = Path.ChangeExtension(outJsonPath, ".tiers.csv");
        Require(!File.Exists(tiersPath), "use a new .json report name (tiers CSV exists)");
        var header = new[] { "Domain", "Model", "Field", "Tier", "Frames", "Pairs", "Changes", "ActionConfirmed" };
        var dataRows = fields.Select(r => (IEnumerable<string>)new[]
        {
            r.Domain, r.Model, r.Field, r.Tier ?? string.Empty,
            r.Frames.ToString(CultureInfo.InvariantCulture),
            r.Pairs.ToString(CultureInfo.InvariantCulture),
            r.Changes.ToString(CultureInfo.InvariantCulture),
            r.ActionConfirmed.HasValue ? (r.ActionConfirmed.Value ? "True" : "False") : string.Empty
        });
        WriteFreshUtf8BomCsv(tiersPath, header, dataRows);
    }

    internal static string FormatTiersLine(CoverageTierSummary t)
    {
        static string Opt(int? v) => v.HasValue ? v.Value.ToString(CultureInfo.InvariantCulture) : "n/a";
        return $"Tiers: unobserved={t.Unobserved} empty_col={Opt(t.EmptyCollectionOnly)} only_neg1={Opt(t.OnlyNeg1)} " +
               $"only_zero={Opt(t.OnlyZero)} other_const={Opt(t.OtherConstant)} live_delta={t.LiveDelta} " +
               $"observed_no_diag={t.ObservedNoDiag} action_confirmed={Opt(t.ActionConfirmed)} diag_complete={t.DiagnosticsComplete}";
    }
}
