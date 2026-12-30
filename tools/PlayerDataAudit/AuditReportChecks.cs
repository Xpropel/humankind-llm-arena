// Synthetic inventories exercise the same parser and caller stamps as the CLI.
// No production inventory, game assembly or archived session is needed.
internal static class AuditReportChecks
{
    internal static void CheckNativeHeaders(string dir)
    {
        CheckComparisonHeader();
        string[] current = ReviewNativeRoutesPort.Header;
        string[] legacy = AuditReportLabels.LegacyNative;
        var records = new List<string[]>();
        var entries = new Dictionary<string, ReviewNativeRoutesPort.ManifestEntry>(StringComparer.Ordinal);
        var counts = new Dictionary<string, int>(StringComparer.Ordinal) { ["Order"] = 313, ["Request"] = 98 };
        foreach (var (kind, count) in counts)
        {
            for (int i = 0; i < count; i++)
            {
                string name = kind + "Example" + i;
                var cells = Enumerable.Repeat(string.Empty, current.Length).ToArray();
                cells[0] = kind;
                cells[1] = name;
                cells[2] = "Synthetic evidence";
                cells[6] = cells[18] = "UI.Panel.Select@IL_0004";
                cells[15] = "False";
                var row = current.Zip(cells).ToDictionary(p => p.First, p => p.Second, StringComparer.Ordinal);
                entries.Add(name, new(ReviewNativeRoutesPort.Stamp(row), false, Array.Empty<string>()));
                records.Add(cells);
            }
        }
        var table = new ReviewNativeRoutesPort.ManifestTable(1, "fixture", "fixture", counts, entries);
        string Write(string name, string[] header)
        {
            string path = Path.Combine(dir, name + ".csv");
            ReviewFieldsPort.WriteCsvFile(path, header, records, createNew: true);
            return path;
        }
        void Reject(string name, string[] header, string code)
        {
            string path = Write(name, header);
            try { ReviewNativeRoutesPort.ReadCsv(path, table); }
            catch (InvalidDataException ex) when (ex.Message == code) { return; }
            throw new InvalidOperationException("Invalid native report accepted: " + name);
        }

        var a = ReviewNativeRoutesPort.ReadCsv(Write("english", current), table);
        var b = ReviewNativeRoutesPort.ReadCsv(Write("legacy", legacy), table);
        if (a.InputSha == b.InputSha || a.Rows.Count != 411 || a.Rows.Count != b.Rows.Count ||
            !a.Rows.Zip(b.Rows).All(p => current.All(h => p.First[h] == p.Second[h])))
            throw new InvalidOperationException("Header conversion changed native evidence or lost the original byte digest.");

        var malformed = current.ToArray();
        malformed[1] = legacy[1];
        Reject("mixed-language", malformed, "unexpected_header");
        malformed[1] = current[0];
        Reject("duplicate", malformed, "unexpected_header");
        records[0][6] = "UI.Other.Select@IL_0004";
        Reject("changed-legacy", legacy, "native_callers_changed");
        Reject("changed-current", current, "native_callers_changed");
    }

    private static void CheckComparisonHeader()
    {
        // Only the keys required by the original comparison are mandatory here.
        const string file = "comparison.csv";
        string[] old = AuditReportLabels.LegacyNative;
        string[] keys = { old[0], old[1], AuditReportLabels.CatalogScope, old[3], old[8], old[10] };
        string[] labels =
        {
            "Kind", "NativeClass", "NativeReviewScope", "BridgeConstructors",
            "DebugOrEditorConstructors", "OtherConstructors"
        };
        Native411MatrixBuilder.VerifyCatalogColumns(new HashSet<string>(keys, StringComparer.Ordinal), file);
        for (int i = 0; i < keys.Length; i++)
        {
            var header = new HashSet<string>(keys, StringComparer.Ordinal);
            header.Remove(keys[i]);
            header.Add(labels[i]);
            try { Native411MatrixBuilder.VerifyCatalogColumns(header, file); }
            catch (InvalidDataException ex) when (ex.Message == $"Missing columns in {file}: {labels[i]}") { continue; }
            throw new InvalidOperationException("A display label was accepted as a reference column.");
        }
    }
}
