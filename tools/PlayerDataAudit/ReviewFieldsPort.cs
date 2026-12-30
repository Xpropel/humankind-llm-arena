using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

/// <summary>
/// C# port of tools/PlayerDataAudit/review_fields.py (Block III):
/// combines non-overlapping observation window CSVs against a historical archive CSV
/// without comparing unrelated turns, plus shared strict RFC 4180 CSV helpers.
/// </summary>
public static class ReviewFieldsPort
{
    public static readonly UTF8Encoding Utf8Bom = new(encoderShouldEmitUTF8Identifier: true);
    public static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);
    public static readonly UTF8Encoding StrictUtf8NoBom = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    private static readonly string[] CategoryHeaders =
    {
        "FramesWithZero", "FramesWithMinusOne", "FramesWithTrue", "FramesWithFalse",
        "FramesWithNull", "FramesWithEmptyArray", "FramesWithFraction"
    };

    private static readonly string[] OutputHeaders =
    {
        "Domain", "Model", "Field", "FieldType", "BridgeWriteSignal", "ReviewFinding", "LiveViews", "LiveViewsWithField",
        "NonNullLiveViewsIncludingZeroAndFalse", "ComparableLivePairs", "LiveChanges", "HistoricalChangesOnly",
        "NearbyLiteralWritesForReview", "BridgeWriteSites", "OtherWriteSites", "DirectDisplaySites"
    };

    public sealed record WindowData(Dictionary<(string Model, string Field), string[]> Rows, long Frames);

    public sealed record ReviewSummary(long Views, Dictionary<string, long> Totals, Dictionary<string, int> Reasons);

    public static List<string[]> ReadCsvStrict(string text) => ReadCsvStrict(text, strictQuotes: true);

    public static List<string[]> ReadCsvStrict(string text, bool strictQuotes)
    {
        if (text.Length > 0 && text[0] == '\uFEFF')
            text = text.Substring(1);
        var rows = new List<string[]>();
        int i = 0;
        int n = text.Length;
        while (i < n)
        {
            var row = new List<string>();
            while (true)
            {
                if (i < n && text[i] == '"')
                {
                    i++;
                    var cell = new StringBuilder();
                    bool closed = false;
                    while (i < n)
                    {
                        char ch = text[i++];
                        if (ch == '"')
                        {
                            if (i < n && text[i] == '"')
                            {
                                cell.Append('"');
                                i++;
                            }
                            else
                            {
                                closed = true;
                                break;
                            }
                        }
                        else
                        {
                            cell.Append(ch);
                        }
                    }
                    if (!closed && strictQuotes) throw new FormatException("unclosed_csv_quote");
                    while (!strictQuotes && i < n && text[i] != ',' && text[i] != '\r' && text[i] != '\n')
                        cell.Append(text[i++]);
                    row.Add(cell.ToString());
                    if (i < n && text[i] == ',') { i++; continue; }
                    if (i < n && (text[i] == '\r' || text[i] == '\n'))
                    {
                        if (text[i] == '\r' && i + 1 < n && text[i + 1] == '\n') i += 2;
                        else i++;
                        break;
                    }
                    if (i == n) break;
                    throw new FormatException("unexpected_char_after_csv_quote");
                }
                else
                {
                    int start = i;
                    while (i < n && text[i] != ',' && text[i] != '\r' && text[i] != '\n') i++;
                    row.Add(text.Substring(start, i - start));
                    if (i < n && text[i] == ',') { i++; continue; }
                    if (i < n && (text[i] == '\r' || text[i] == '\n'))
                    {
                        if (text[i] == '\r' && i + 1 < n && text[i + 1] == '\n') i += 2;
                        else i++;
                        break;
                    }
                    break;
                }
            }
            rows.Add(row.ToArray());
        }
        return rows;
    }

    public static string FormatCsvRow(IReadOnlyList<string> row)
    {
        var sb = new StringBuilder();
        for (int i = 0; i < row.Count; i++)
        {
            if (i > 0) sb.Append(',');
            string cell = row[i];
            if (cell.IndexOfAny(new[] { ',', '"', '\r', '\n' }) >= 0)
            {
                sb.Append('"').Append(cell.Replace("\"", "\"\"", StringComparison.Ordinal)).Append('"');
            }
            else
            {
                sb.Append(cell);
            }
        }
        sb.Append("\r\n");
        return sb.ToString();
    }

    public static void WriteCsvFile(string path, IReadOnlyList<string> header, IReadOnlyList<string[]> rows, bool createNew)
    {
        var sb = new StringBuilder();
        sb.Append(FormatCsvRow(header));
        foreach (var row in rows)
            sb.Append(FormatCsvRow(row));
        byte[] bytes = Utf8Bom.GetPreamble().Concat(Utf8NoBom.GetBytes(sb.ToString())).ToArray();
        using var fs = new FileStream(path, createNew ? FileMode.CreateNew : FileMode.Create, FileAccess.Write, FileShare.None);
        fs.Write(bytes, 0, bytes.Length);
    }

    private static long ParseLong(string raw) => long.Parse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture);

    public static WindowData Read(string path, string source)
    {
        string text = StrictUtf8NoBom.GetString(File.ReadAllBytes(path));
        var parsed = ReadCsvStrict(text, strictQuotes: false);
        if (parsed.Count == 0) throw new InvalidDataException($"Unexpected format in {path}");
        string[] header = parsed[0];
        bool legacy = AuditReportLabels.NormalizeColumns(header);
        bool okLen = header.Length == 22 || header.Length == 29 || header.Length == 30;
        bool okCol29 = header.Length != 30 || header[29] == "DistinctNonNullScalarsCappedAt2";
        bool okCats = header.Length < 29 || CategoryHeaders.SequenceEqual(header.Skip(22).Take(7), StringComparer.Ordinal);
        bool okPairs = header.Length >= 18 && header[16] == "ComparableAdjacentSeatObjectPairs" && header[17] == "Changes";
        if (!okLen || !okCol29 || !okCats || !okPairs)
            throw new InvalidDataException($"Unexpected format in {path}");

        var rows = new Dictionary<(string Model, string Field), string[]>();
        long? frames = null;
        for (int idx = 1; idx < parsed.Count; idx++)
        {
            string[] row = parsed[idx];
            var key = (row.Length > 1 ? row[1] : string.Empty, row.Length > 2 ? row[2] : string.Empty);
            if (row.Length != header.Length || !AuditReportLabels.MatchesSource(legacy, source, row[20]) || rows.ContainsKey(key))
                throw new InvalidDataException($"Wrong source or duplicate in {path}: {key}");
            long rowFrames = ParseLong(row[7]);
            if (!frames.HasValue) frames = rowFrames;
            long seen = ParseLong(row[8]);
            long pairs = ParseLong(row[16]);
            long changes = ParseLong(row[17]);
            long observed = ParseLong(row[19]);
            if (frames.Value <= 0 || rowFrames != frames.Value || changes < 0 || changes > pairs)
                throw new InvalidDataException($"Invalid sample counts in {path}: {key}");
            bool badRange = observed < 0 || observed > seen || seen > frames.Value;
            if (!badRange && header.Length >= 29)
            {
                for (int c = 22; c < 29; c++)
                {
                    long cat = ParseLong(row[c]);
                    if (cat < 0 || cat > seen) { badRange = true; break; }
                }
            }
            if (!badRange && header.Length == 30)
            {
                string d = row[29];
                if ((d != "0" && d != "1" && d != "2") || (ParseLong(d) != 0 && observed == 0))
                    badRange = true;
            }
            if (badRange)
                throw new InvalidDataException($"Invalid value categories in {path}: {key}");
            rows[key] = row;
        }
        if (rows.Count == 0 || !frames.HasValue)
            throw new InvalidDataException($"No samples in {path}");
        return new WindowData(rows, frames.Value);
    }

    public static string Note(string model, string field, string signal, string literal,
        long pairs, long changes, long past, long observed)
    {
        if ((model == "TurnMetaAndVictoryState" && field == "WorldSeed") ||
            (model == "HexTileCompleteState" && field == "BattleUnitIndex"))
            return "Intentionally hidden in the player view";
        if (model == "BattleExternalSupportDto" && field == "IsSquadron")
            return "Native support formation with verified ownership and viewer identity. See ParticipantSupport.cs.";
        if (model.StartsWith("Bombard", StringComparison.Ordinal) ||
            (model == "BattleCompleteState" && field == "BombardPreview"))
            return "The snapshot has no preselected target. Query StrikeAnswer only after the player selects an owned formation and a visible tile. Never infer hidden targets.";
        if (model == "LastHumanStandingProgressDto" &&
            (field == "EliminatedEmpireIndices" || field == "VassalizedEmpireIndices"))
            return "Derived from relations known to the player. See EndGameViewerProgress.cs.";
        if (model == "LeverageActionDto" && field == "CooldownRemainingTurns")
            return "ActionNotReady indicates whether this pair acted this turn. Do not infer a cooldown for a disabled ability.";
        if (model == "GrievanceOpportunityDto" && field == "Cost")
            return "The native slot lists no separate cost. Check eligibility and each account. Do not assume zero.";
        if (changes != 0) return "Changed in live observations";
        if (past != 0) return "Changed only in historical samples";
        if (observed == 0) return "No non-null values observed";
        if (pairs == 0) return "No comparable object or the field is a collection";
        if (!string.IsNullOrEmpty(literal)) return "Stable sample with a constant branch. Review required.";
        if (AuditReportLabels.WriteSignal(signal) == AuditReportLabels.NoDirect) return "Check for indirect writes";
        return "A stable sample cannot establish a hardcoded value.";
    }

    private static string ResolveForDistinct(string path)
    {
        string full = Path.GetFullPath(path);
        if (File.Exists(full))
        {
            var resolved = new FileInfo(full).ResolveLinkTarget(returnFinalTarget: true);
            if (resolved != null) return Path.GetFullPath(resolved.FullName);
        }
        string? dir = Path.GetDirectoryName(full);
        if (!string.IsNullOrEmpty(dir) && Directory.Exists(dir))
        {
            var rDir = new DirectoryInfo(dir).ResolveLinkTarget(returnFinalTarget: true);
            if (rDir != null) return Path.GetFullPath(Path.Combine(rDir.FullName, Path.GetFileName(full)));
        }
        return full;
    }

    public static ReviewSummary Generate(string archivePath, string outPath, IReadOnlyList<string> windowPaths)
    {
        if (windowPaths.Count == 0) throw new ArgumentException("At least one window CSV is required.");
        var comparer = OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
        var distinct = new HashSet<string>(comparer);
        foreach (string p in new[] { archivePath, outPath }.Concat(windowPaths))
        {
            if (!distinct.Add(ResolveForDistinct(p)))
                throw new ArgumentException("Use distinct inputs and output.");
        }
        var previous = Read(archivePath, AuditReportLabels.Archive);
        var windows = windowPaths.Select(p => Read(p, AuditReportLabels.Live)).ToList();
        long frames = windows.Sum(w => w.Frames);
        foreach (var w in windows)
        {
            if (w.Rows.Count != previous.Rows.Count)
                throw new InvalidDataException("Incompatible fields. Use one schema.");
            foreach (var kv in previous.Rows)
            {
                if (!w.Rows.TryGetValue(kv.Key, out var wr) ||
                    !kv.Value.Take(4).SequenceEqual(wr.Take(4), StringComparer.Ordinal))
                    throw new InvalidDataException("Incompatible fields. Use one schema.");
            }
        }
        var header = OutputHeaders.Concat(windowPaths.Select(p => "Changes in " + Path.GetFileName(p))).ToArray();
        var outRows = new List<string[]>(previous.Rows.Count);
        var reasons = new Dictionary<string, int>(StringComparer.Ordinal);
        var totals = new Dictionary<string, long>(StringComparer.Ordinal)
        {
            ["fields"] = 0, ["varying"] = 0, ["stable"] = 0, ["no_pairs"] = 0,
            ["nonnull"] = 0, ["pairs"] = 0, ["changes"] = 0, ["literal"] = 0, ["varying_literal"] = 0
        };
        foreach (var kv in previous.Rows)
        {
            string[] field = kv.Value;
            var wRows = windows.Select(w => w.Rows[kv.Key]).ToList();
            long seen = wRows.Sum(r => ParseLong(r[8]));
            long observed = wRows.Sum(r => ParseLong(r[19]));
            long pairs = wRows.Sum(r => ParseLong(r[16]));
            long changes = wRows.Sum(r => ParseLong(r[17]));
            long past = ParseLong(field[17]);
            string literal = field[15];
            string reason = Note(kv.Key.Model, kv.Key.Field, field[4], literal, pairs, changes, past, observed);
            reasons[reason] = reasons.TryGetValue(reason, out int prevReason) ? prevReason + 1 : 1;
            totals["fields"] += 1;
            if (changes > 0) totals["varying"] += 1;
            if (pairs > 0 && changes == 0) totals["stable"] += 1;
            if (pairs == 0) totals["no_pairs"] += 1;
            if (observed > 0) totals["nonnull"] += 1;
            totals["pairs"] += pairs;
            totals["changes"] += changes;
            if (!string.IsNullOrEmpty(literal)) totals["literal"] += 1;
            if (!string.IsNullOrEmpty(literal) && changes > 0) totals["varying_literal"] += 1;
            var row = new List<string>(header.Length)
            {
                field[0], field[1], field[2], field[3], AuditReportLabels.WriteSignal(field[4]), reason,
                frames.ToString(CultureInfo.InvariantCulture), seen.ToString(CultureInfo.InvariantCulture),
                observed.ToString(CultureInfo.InvariantCulture), pairs.ToString(CultureInfo.InvariantCulture),
                changes.ToString(CultureInfo.InvariantCulture), past.ToString(CultureInfo.InvariantCulture),
                literal, field[10], field[12], field[13]
            };
            foreach (var wr in wRows) row.Add(wr[17]);
            outRows.Add(row.ToArray());
        }
        WriteCsvFile(outPath, header, outRows, createNew: false);
        return new ReviewSummary(frames, totals, reasons);
    }

    public static int RunCli(string[] args)
    {
        string? archive = null;
        string? output = null;
        var windows = new List<string>();
        for (int i = 0; i < args.Length; i++)
        {
            if (args[i] == "--archive" && i + 1 < args.Length) archive = args[++i];
            else if (args[i].StartsWith("--archive=", StringComparison.Ordinal)) archive = args[i].Substring("--archive=".Length);
            else if (args[i] == "--out" && i + 1 < args.Length) output = args[++i];
            else if (args[i].StartsWith("--out=", StringComparison.Ordinal)) output = args[i].Substring("--out=".Length);
            else if (args[i].StartsWith("--", StringComparison.Ordinal))
            {
                Console.Error.WriteLine($"Unknown option: {args[i]}");
                return 2;
            }
            else windows.Add(args[i]);
        }
        if (string.IsNullOrEmpty(archive) || string.IsNullOrEmpty(output) || windows.Count == 0)
        {
            Console.Error.WriteLine("Usage: --archive <csv> --out <csv> <window.csv>...");
            return 2;
        }
        try
        {
            var summary = Generate(archive, output, windows);
            Console.WriteLine($"views {summary.Views} fields={summary.Totals["fields"]} varying={summary.Totals["varying"]} stable={summary.Totals["stable"]}");
            return 0;
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or ArgumentException or FormatException or DecoderFallbackException or OverflowException)
        {
            Console.Error.WriteLine(ex.Message);
            return 2;
        }
    }

    public static int RunSelfTest(string repoRoot)
    {
        _ = repoRoot;
        static void Assert(bool ok, string msg)
        {
            if (!ok) throw new InvalidOperationException("ReviewFieldsPort self-test failed: " + msg);
        }
        Assert(Note("TurnMetaAndVictoryState", "WorldSeed", "", "", 1, 0, 0, 0) == "Intentionally hidden in the player view", "WorldSeed note");
        Assert(Note("HexTileCompleteState", "BattleUnitIndex", "", "", 1, 0, 0, 0) == "Intentionally hidden in the player view", "BattleUnitIndex note");
        Assert(Note("BattleExternalSupportDto", "IsSquadron", "", "", 1, 0, 0, 0).Contains("ParticipantSupport.cs", StringComparison.Ordinal), "IsSquadron note");
        Assert(Note("BombardTarget", "Tile", "", "", 0, 0, 0, 0).Contains("StrikeAnswer", StringComparison.Ordinal), "Bombard note");
        Assert(Note("LastHumanStandingProgressDto", "EliminatedEmpireIndices", "", "", 0, 0, 0, 0).Contains("EndGameViewerProgress.cs", StringComparison.Ordinal), "LHS note");
        Assert(Note("LeverageActionDto", "CooldownRemainingTurns", "", "", 1, 0, 0, 0).Contains("ActionNotReady", StringComparison.Ordinal), "Leverage note");
        Assert(Note("GrievanceOpportunityDto", "Cost", "", "", 1, 0, 0, 0).Contains("no separate cost", StringComparison.Ordinal), "Grievance note");
        Assert(Note("X", "Y", "Direct assignment", "", 2, 1, 0, 1) == "Changed in live observations", "varying note");
        Assert(Note("X", "Y", "Direct assignment", "", 2, 0, 1, 1) == "Changed only in historical samples", "past note");
        Assert(Note("X", "Y", "Direct assignment", "", 0, 0, 0, 0) == "No non-null values observed", "unobserved note");
        Assert(Note("X", "Y", "Direct assignment", "", 0, 0, 0, 1) == "No comparable object or the field is a collection", "no pairs note");
        Assert(Note("X", "Y", "Direct assignment", "lit", 2, 0, 0, 1) == "Stable sample with a constant branch. Review required.", "literal note");
        Assert(Note("X", "Y", "No direct assignment found", "", 2, 0, 0, 1) == "Check for indirect writes", "indirect note");
        Assert(Note("X", "Y", "Direct assignment", "", 2, 0, 0, 1) == "A stable sample cannot establish a hardcoded value.", "stable note");

        var round = ReadCsvStrict(FormatCsvRow(new[] { "a,b", "c\"d", "e" }));
        Assert(round.Count == 1 && round[0][0] == "a,b" && round[0][1] == "c\"d" && round[0][2] == "e", "CSV roundtrip");
        bool badQuote = false;
        try { ReadCsvStrict("\"unclosed"); } catch (FormatException) { badQuote = true; }
        Assert(badQuote, "strict CSV must reject unclosed quote");

        string dir = Path.Combine(Path.GetTempPath(), "pda_rf_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var hdr = AuditReportLabels.Fields.Split(',');

            string[] MakeRow(string src, string model, string prop, string frames, string seen, string pairs, string chg, string obs, string d)
            {
                var r = new string[30];
                for (int i = 0; i < 30; i++) r[i] = "0";
                r[0] = "Dom"; r[1] = model; r[2] = prop; r[3] = "int"; r[4] = "Direct assignment";
                r[7] = frames; r[8] = seen; r[10] = "a.cs:1"; r[12] = ""; r[13] = ""; r[15] = "";
                r[16] = pairs; r[17] = chg; r[19] = obs; r[20] = src; r[29] = d;
                return r;
            }
            string arc = Path.Combine(dir, "archive.csv");
            string w1 = Path.Combine(dir, "win1.csv");
            string outCsv = Path.Combine(dir, "out.csv");
            WriteCsvFile(arc, hdr, new[] { MakeRow("Archived replay", "M", "F", "10", "10", "5", "2", "10", "2") }, true);
            WriteCsvFile(w1, hdr, new[] { MakeRow("Live", "M", "F", "6", "6", "3", "1", "6", "2") }, true);
            var sum = Generate(arc, outCsv, new[] { w1 });
            Assert(sum.Views == 6 && sum.Totals["varying"] == 1 && sum.Reasons["Changed in live observations"] == 1, "Generate integration");
            // Historic reports come in three widths. Their labels stay local to the reader.
            foreach (int width in new[] { 22, 29, 30 })
            {
                var legacy = AuditReportLabels.LegacyFields.Take(width).ToArray();
                string oldArc = Path.Combine(dir, $"archive-{width}.csv");
                string oldWin = Path.Combine(dir, $"window-{width}.csv");
                var ar = MakeRow("历史回放A", "M", "F", "10", "10", "5", "2", "10", "2");
                ar[4] = "未见直接赋值";
                var win = MakeRow("实机W1", "M", "F", "6", "6", "3", "1", "6", "2");
                win[4] = "有直接赋值";
                WriteCsvFile(oldArc, legacy, new[] { ar[..width] }, true);
                WriteCsvFile(oldWin, legacy, new[] { win[..width] }, true);
                var fromArchive = Generate(oldArc, outCsv, new[] { oldWin });
                var translated = ReadCsvStrict(File.ReadAllText(outCsv));
                Assert(fromArchive.Views == 6 && fromArchive.Totals["changes"] == 1 && translated[0][5] == "ReviewFinding" &&
                    translated[1][4] == "No direct assignment found" && translated[1][5] == "Changed in live observations" &&
                    translated[1][11] == "2", "legacy report labels or independent historical counts");
                Assert(Generate(oldArc, outCsv, new[] { w1 }).Totals["changes"] == 1, "English observations with an archived reference");
            }
            Assert(Note("X", "Y", "未见直接赋值", "", 2, 0, 0, 1) == "Check for indirect writes", "archived signal");

            string bad = Path.Combine(dir, "bad.csv");
            WriteCsvFile(bad, hdr, new[] { MakeRow("Live", "M", "F", "6", "6", "3", "0", "0", "1") }, true);
            bool rejected = false;
            try { Read(bad, "Live"); } catch (InvalidDataException) { rejected = true; }
            Assert(rejected, "col 29 nonzero with observed=0 must fail");
            var mixed = hdr.ToArray(); mixed[17] = AuditReportLabels.LegacyFields[17];
            WriteCsvFile(bad, mixed, new[] { MakeRow("Live", "M", "F", "6", "6", "3", "1", "6", "2") }, false);
            rejected = false;
            try { Read(bad, AuditReportLabels.Live); } catch (InvalidDataException) { rejected = true; }
            Assert(rejected, "mixed header rejected");
        }
        finally
        {
            Directory.Delete(dir, true);
        }
        return 0;
    }
}
