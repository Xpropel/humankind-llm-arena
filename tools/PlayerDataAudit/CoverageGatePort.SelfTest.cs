using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;

public static partial class CoverageGatePort
{
    public static int RunSelfTest(string repoRoot)
    {
        var baseMap = LoadBaseline(repoRoot);
        string release = ReadReleaseVersion(repoRoot);
        var restrictions = ExposureLimitsPort.BuildReasons(baseMap);
        string tmp = Path.Combine(Path.GetTempPath(), "coverage_gate_selftest_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tmp);
        int passed = 0;

        static void Check(bool ok, string msg)
        {
            if (!ok) throw new InvalidOperationException("CoverageGatePort self-test failed: " + msg);
        }
        static void ExpectFail(Action action, string label)
        {
            bool threw = false;
            try { action(); }
            catch (InvalidDataException) { threw = true; }
            Check(threw, "Expected InvalidDataException: " + label);
        }

        string WriteSample(string name, int key, string mode = "--openings", HashSet<string>? avail = null, bool omitReligion = false, bool change = false, Func<(string Model, string Field), int>? hitFn = null, List<(string Model, string Field, int Hit)>? extras = null)
        {
            string csvPath = Path.Combine(tmp, name + ".csv");
            var header = new[] { "Model", "Field", "SeenFrames", "NonNullFramesIncludingZeroAndFalse", "NonNullNonzeroFrames", "SampleSource", "SampleFrames", "ComparableAdjacentSeatObjectPairs", "Changes" };
            var rows = new List<IEnumerable<string>>();
            foreach (var kv in baseMap)
            {
                if (omitReligion && kv.Value.Domain == "Religion") continue;
                int hit = hitFn != null ? hitFn(kv.Key) : (avail == null ? kv.Value.Baseline : (avail.Contains(kv.Value.Domain) ? 1 : 0));
                int chg = (change && hit > 0) ? 1 : 0;
                rows.Add(new[] { kv.Key.Model, kv.Key.Field, "2", hit.ToString(CultureInfo.InvariantCulture), "0", Modes[mode], "2", chg.ToString(CultureInfo.InvariantCulture), chg.ToString(CultureInfo.InvariantCulture) });
            }
            if (extras != null)
                foreach (var ex in extras)
                    rows.Add(new[] { ex.Model, ex.Field, "2", ex.Hit.ToString(CultureInfo.InvariantCulture), ex.Hit.ToString(CultureInfo.InvariantCulture), Modes[mode], "2", "0", "0" });
            WriteFreshUtf8BomCsv(csvPath, header, rows);
            WriteReceipt(csvPath, release, mode, rows.Count, key, new string('c', 32), new string('c', 32));
            return csvPath;
        }

        static void WriteReceipt(string csvPath, string ver, string mode, int fieldCount, int key, string bridge, string contracts)
        {
            var build = IdKeys.ToDictionary(k => k, k => k == "ManualsSha256" ? new string('c', 64) : (k == "Bridge" ? bridge : (k == "Contracts" ? contracts : new string('c', 32))), StringComparer.Ordinal);
            var obj = new
            {
                Schema = 1,
                Version = ver,
                Mode = mode,
                Fields = fieldCount,
                Frames = 2,
                Sha256 = Sha256Lower(File.ReadAllBytes(csvPath)),
                Build = build,
                FrameKeys = new[] { key.ToString("x64", CultureInfo.InvariantCulture), (key + 1).ToString("x64", CultureInfo.InvariantCulture) }
            };
            string receiptPath = csvPath + ".evidence.json";
            if (File.Exists(receiptPath)) File.Delete(receiptPath);
            WriteFreshUtf8Json(receiptPath, obj);
        }

        try
        {
            // 1. Baseline zero/false/rounding.
            string first = WriteSample("first", 1);
            var (r1, f1) = Assess(repoRoot, new[] { first });
            Check(f1.Count == 3011 && r1.AllOriginal.Observed == 2259 && r1.Systems.Count == 13 && r1.ResearchTable.Total == 2795 && r1.OtherOriginal.Total == 216, "baseline counts");
            Check(r1.ResearchTable.Meets99 == null && r1.ResearchTable.Needed == null && r1.Systems["Military"].Needed == 181 && r1.Systems["EventsAndNotifications"].Needed == 24 && !r1.SampleThreshold, "baseline thresholds");
            passed++;

            // Build receipts over the original bytes, including malformed header fixtures.
            string LabelCase(string testName, bool legacy, string source, string fault = "")
            {
                string path = Path.Combine(tmp, testName + ".csv");
                string[] names = legacy ? AuditReportLabels.LegacyFields : AuditReportLabels.Fields.Split(',');
                var columns = new[] { 1, 2, 8, 19, 9, 20, 7, 16, 17, 22, 23, 27, 29 }.Select(i => names[i]).ToList();
                var cells = new List<string> { "Test", "Flag", "2", "2", "1", source, "2", "1", "1", "1", "0", "0", "2" };
                if (fault == "mixed") columns[9] = AuditReportLabels.LegacyFields[22];
                if (fault == "alias") { columns.Add(AuditReportLabels.LegacyFields[1]); cells.Add("Test"); }
                if (fault == "duplicate") { columns.Add(columns[0]); cells.Add("Test"); }
                if (fault == "partial") { columns.RemoveAt(12); cells.RemoveAt(12); }
                WriteFreshUtf8BomCsv(path, columns, new[] { cells });
                WriteReceipt(path, release, "--journey", 1, 301, new string('c', 32), new string('c', 32));
                return path;
            }
            string currentLabel = Modes["--journey"];
            string archivedLabel = AuditReportLabels.LegacyMode("--journey");
            string oldCsv = LabelCase("archived", true, archivedLabel);
            string newCsv = LabelCase("current", false, currentLabel);
            var oldSample = ReadCheckedFile(oldCsv, release);
            var newSample = ReadCheckedFile(newCsv, release);
            Check(oldSample.Sha256 != newSample.Sha256 && oldSample.Rows[("Test", "Flag")] == newSample.Rows[("Test", "Flag")] &&
                oldSample.Rows[("Test", "Flag")].Diag is { Present: true, Zeros: 1, ScalarKinds: 2 }, "exact archived and English counters");
            ExpectFail(() => Assess(repoRoot, new[] { oldCsv, newCsv }), "same frames under two report languages");
            ExpectFail(() => ReadCheckedFile(LabelCase("wrongLabel", false, archivedLabel), release), "label language mismatch");
            ExpectFail(() => ReadCheckedFile(LabelCase("wrongMode", true, AuditReportLabels.LegacyMode("--live")), release), "archived mode mismatch");
            foreach (string fault in new[] { "mixed", "alias", "duplicate", "partial" })
                ExpectFail(() => ReadCheckedFile(LabelCase(fault, false, currentLabel, fault), release), fault);
            passed++;

            // 2. Union by field without cross-reload changes + journey changes.
            string uA = WriteSample("uA", 11, avail: new HashSet<string>(StringComparer.Ordinal) { "Religion" });
            string uB = WriteSample("uB", 13, avail: new HashSet<string>(Systems.Where(s => s != "Religion"), StringComparer.Ordinal));
            var (r2, _) = Assess(repoRoot, new[] { uA, uB });
            Check(r2.SampleThreshold && r2.AllOriginal.Changed == 0 && r2.Frames == 4, "union coverage");
            string jC = WriteSample("jC", 17, mode: "--journey", avail: new HashSet<string>(StringComparer.Ordinal) { "Technology" }, change: true);
            Check(Assess(repoRoot, new[] { jC }).Report.Systems["Technology"].Changed == 62, "journey changed count");
            passed++;

            // 3. Missing fields do not shrink denominator.
            string absent = WriteSample("absent", 21, omitReligion: true);
            var (r3, _) = Assess(repoRoot, new[] { absent });
            var rel = r3.Systems["Religion"];
            Check(rel.Total == 63 && rel.Absent == 63 && rel.Needed == 63 && !r3.SampleThreshold, "absent fields");
            passed++;

            // 4. Rejections: duplicates, fabricated transitions, wrong bridge/version, tampered CSV.
            ExpectFail(() => Assess(repoRoot, new[] { first, first }), "duplicate file");
            string fake = WriteSample("fake", 31, change: true);
            ExpectFail(() => Assess(repoRoot, new[] { fake }), "fabricated opening transition");
            string badBridge = WriteSample("badBridge", 41);
            WriteReceipt(badBridge, release, "--openings", baseMap.Count, 41, new string('b', 32), new string('c', 32));
            ExpectFail(() => Assess(repoRoot, new[] { first, badBridge }), "bridge mismatch");
            string badVer = WriteSample("badVer", 51);
            WriteReceipt(badVer, "0.6.19", "--openings", baseMap.Count, 51, new string('c', 32), new string('c', 32));
            ExpectFail(() => Assess(repoRoot, new[] { badVer }), "wrong release version");
            string tampered = WriteSample("tampered", 61);
            File.AppendAllText(tampered, "x");
            ExpectFail(() => Assess(repoRoot, new[] { tampered }), "tampered CSV");
            ExpectFail(() => ParseStrictJsonElement("{\"a\":1,\"a\":2}"), "duplicate JSON receipt key");
            passed++;

            // 5. Policy-eligible diagnostics & DLC inactive vs active.
            string eligBase = WriteSample("eligBase", 101, hitFn: k => restrictions.ContainsKey(k) || IsDlcExpansionField(k.Model, k.Field) ? 0 : 2);
            var (rb, _) = Assess(repoRoot, new[] { eligBase });
            Check(!rb.DlcExpansionObserved && rb.AllOriginal.RestrictedByPolicy == 209 && rb.ResearchTable.RestrictedByPolicy == 193 && rb.ResearchTable.InactiveDlc == 158 && rb.AllOriginal.EligibleObserved == rb.AllOriginal.EligibleTotal && rb.AllOriginal.EligiblePct == 100.0 && rb.EligibleSampleThreshold && !rb.SampleThreshold, "eligible base");
            string eligDlc = WriteSample("eligDlc", 201, hitFn: k => restrictions.ContainsKey(k) ? 0 : 2);
            var (rd, _) = Assess(repoRoot, new[] { eligDlc });
            Check(rd.DlcExpansionObserved && rd.AllOriginal.InactiveDlc == 0 && rd.AllOriginal.EligibleTotal == 3011 - 209 && rd.EligibleSampleThreshold, "eligible dlc");
            passed++;

            // 6. Extras summary + base-game models never trigger DLC.
            Check(!DlcExpansionModels.Contains("AgentCapSummaryDto") && !DlcExpansionModels.Contains("InternationalVoteStateDto") && DlcExpansionModels.Contains("IdeologicalConsensusDto") && DlcExpansionModels.Contains("StealthIntelSightingDto"), "DLC model sets");
            string withExtras = WriteSample("extras", 301, hitFn: k => restrictions.ContainsKey(k) || IsDlcExpansionField(k.Model, k.Field) ? 0 : 2, extras: new List<(string, string, int)> { ("Post0618ModelA", "FieldOne", 2), ("Post0618ModelA", "FieldTwo", 0), ("Post0618ModelB", "FieldThree", 2) });
            var (reRep, _) = Assess(repoRoot, new[] { withExtras });
            Check(!reRep.DlcExpansionObserved && reRep.AdditionalFields == 3 && reRep.AdditionalFieldsSummary.Observed == 2 && reRep.AdditionalFieldsSummary.Unobserved == 1 && reRep.AdditionalFieldsSummary.ByModel["Post0618ModelA"].Observed == 1, "additional summary");
            passed++;

            // 7. Deterministic --merge + --out + CLI --eligible / --json / --compare.
            string mA = WriteSample("mA", 401, avail: new HashSet<string>(StringComparer.Ordinal) { "Religion", "Technology" });
            string mB = WriteSample("mB", 403, avail: new HashSet<string>(StringComparer.Ordinal) { "Military", "LateWarTelemetry" });
            var (ab, _) = MergeSameBuild(repoRoot, new[] { mA, mB });
            var (ba, _) = MergeSameBuild(repoRoot, new[] { mB, mA });
            Check(ab.Merged == true && ab.MergedSha256 == ba.MergedSha256 && ab.Systems["LateWarTelemetry"].InactiveDlc == 4 && ab.Systems["Military"].InactiveDlc == 28, "deterministic merge");
            string outMerged = Path.Combine(tmp, "merged.json");
            var sw = new StringWriter();
            Check(RunCli(repoRoot, new[] { "--merge", mA, mB, "--out", outMerged }, sw) == 1 && File.Exists(outMerged) && File.Exists(Path.ChangeExtension(outMerged, ".csv")), "CLI merge out");
            Check(RunCli(repoRoot, new[] { "--merge", mA, mB, "--out", outMerged }, new StringWriter(), new StringWriter()) == 2, "refuse overwrite");
            Check(RunCli(repoRoot, new[] { eligBase }, new StringWriter()) == 1 && RunCli(repoRoot, new[] { "--eligible", eligBase }, new StringWriter()) == 0, "CLI eligible exit codes");
            string s1 = WriteSample("s1", 601, hitFn: k => (baseMap[k].Domain == "Religion" || baseMap[k].Domain == "Technology") && !restrictions.ContainsKey(k) && !IsDlcExpansionField(k.Model, k.Field) ? 2 : 0, extras: new List<(string, string, int)> { ("ExtraM", "F1", 2), ("ExtraM", "F2", 0) });
            string s1Out = Path.Combine(tmp, "s1_report.json");
            Check(RunCli(repoRoot, new[] { "--eligible", "--out", s1Out, s1 }, new StringWriter()) == 1 && File.Exists(s1Out), "CLI s1_report out");
            string s2 = WriteSample("s2", 603, hitFn: k => (baseMap[k].Domain == "Religion" || baseMap[k].Domain == "Technology" || baseMap[k].Domain == "Military" || baseMap[k].Domain == "Economy") && !restrictions.ContainsKey(k) && !IsDlcExpansionField(k.Model, k.Field) ? 2 : 0, extras: new List<(string, string, int)> { ("ExtraM", "F1", 2), ("ExtraM", "F2", 2) });
            var jsonOut = new StringWriter();
            Check(RunCli(repoRoot, new[] { "--json", "--eligible", "--compare", s1Out, s2 }, jsonOut) == 1, "CLI compare json");
            var parsedCmp = ParseStrictJsonElement(jsonOut.ToString());
            Check(parsedCmp.GetProperty("Comparison").GetProperty("additional_delta").GetInt32() == 1 && parsedCmp.GetProperty("Comparison").GetProperty("raw_delta").GetInt32() > 0, "compare deltas");
            ExpectFail(() => CompareReports(ab, ParseStrictJsonElement(File.ReadAllText(s1Out).Replace("2795", "2700"))), "tampered prior denominator");
            passed++;

            // 8. D19 4-tier breakdown (30-col diag, 9-col legacy null-safe, merge conflict, optional --action-receipts).
            string WriteDiagSample(string name, int key, Func<(string Model, string Field), (int Nn, int Nz, int Z, int M1, int E, int K, int Pairs, int Chg)> fn)
            {
                string csvPath = Path.Combine(tmp, name + ".csv");
                var header = new[] { "Model", "Field", "SeenFrames", "NonNullFramesIncludingZeroAndFalse", "NonNullNonzeroFrames", "SampleSource", "SampleFrames", "ComparableAdjacentSeatObjectPairs", "Changes", "FramesWithZero", "FramesWithMinusOne", "FramesWithEmptyArray", "DistinctNonNullScalarsCappedAt2" };
                var rows = new List<IEnumerable<string>>();
                foreach (var kv in baseMap)
                {
                    var d = fn(kv.Key);
                    rows.Add(new[] { kv.Key.Model, kv.Key.Field, "2", d.Nn.ToString(CultureInfo.InvariantCulture), d.Nz.ToString(CultureInfo.InvariantCulture), Modes["--journey"], "2", d.Pairs.ToString(CultureInfo.InvariantCulture), d.Chg.ToString(CultureInfo.InvariantCulture), d.Z.ToString(CultureInfo.InvariantCulture), d.M1.ToString(CultureInfo.InvariantCulture), d.E.ToString(CultureInfo.InvariantCulture), d.K.ToString(CultureInfo.InvariantCulture) });
                }
                WriteFreshUtf8BomCsv(csvPath, header, rows);
                WriteReceipt(csvPath, release, "--journey", rows.Count, key, new string('c', 32), new string('c', 32));
                return csvPath;
            }
            var orderedKeys = baseMap.Keys.OrderBy(k => k.Model, StringComparer.Ordinal).ThenBy(k => k.Field, StringComparer.Ordinal).ToList();
            var neg1Keys = orderedKeys.Take(6).ToHashSet();
            var zeroKeys = orderedKeys.Skip(6).Take(10).ToHashSet();
            var emptyKeys = orderedKeys.Skip(16).Take(2).ToHashSet();
            var deltaKeys = orderedKeys.Skip(18).Take(3).ToHashSet();
            string diagCsv = WriteDiagSample("diag30", 701, k =>
                neg1Keys.Contains(k) ? (2, 0, 0, 2, 0, 1, 0, 0) :
                zeroKeys.Contains(k) ? (2, 0, 2, 0, 0, 1, 0, 0) :
                emptyKeys.Contains(k) ? (0, 0, 0, 0, 2, 0, 0, 0) :
                deltaKeys.Contains(k) ? (2, 2, 0, 0, 0, 2, 1, 1) : (0, 0, 0, 0, 0, 0, 0, 0));
            var (rt30, _) = Assess(repoRoot, new[] { diagCsv });
            var t30 = rt30.AllOriginal.Tiers!;
            Check(rt30.AllOriginal.Total == 3011 && rt30.ResearchTable.Total == 2795 && rt30.AllOriginal.Observed == 19, "D19 frozen denom + legal zeros retained");
            Check(t30.OnlyNeg1 == 6 && t30.OnlyZero == 10 && t30.EmptyCollectionOnly == 2 && t30.LiveDelta == 3 && t30.ActionConfirmed == null && !t30.ActionReceiptsProvided && t30.DiagnosticsComplete, "D19 30-col tier counts");
            // 9-col legacy CSV must leave sentinel counts null (no false imputation).
            var t9 = r1.AllOriginal.Tiers!;
            Check(t9.OnlyNeg1 == null && t9.OnlyZero == null && t9.EmptyCollectionOnly == null && !t9.DiagnosticsComplete && t9.ActionConfirmed == null, "D19 9-col legacy stays null");
            // Two-file merge: OnlyZero + OnlyNeg1 must NOT stay classified as either sentinel.
            var conflictKey = orderedKeys[0];
            string mZero = WriteDiagSample("mZero", 711, k => k == conflictKey ? (2, 0, 2, 0, 0, 1, 0, 0) : (0, 0, 0, 0, 0, 0, 0, 0));
            string mNeg = WriteDiagSample("mNeg", 713, k => k == conflictKey ? (2, 0, 0, 2, 0, 1, 0, 0) : (0, 0, 0, 0, 0, 0, 0, 0));
            var (rm, _) = MergeSameBuild(repoRoot, new[] { mZero, mNeg });
            Check(rm.AllOriginal.Tiers!.OnlyZero == 0 && rm.AllOriginal.Tiers!.OnlyNeg1 == 0 && rm.AllOriginal.Tiers!.ObservedMultiNoDelta == 1, "D19 merge conflict suppresses false sentinel");
            // Optional --action-receipts sidecar confirms only explicit Applied matches.
            string sidecar = Path.Combine(tmp, "receipts.jsonl");
            File.WriteAllText(sidecar, "{\"Outcome\":\"Applied\",\"confirmedFields\":[\"" + conflictKey.Model + "." + conflictKey.Field + "\"]}\n{\"Outcome\":\"Rejected\",\"confirmedFields\":[\"Ignored.Field\"]}\n", new UTF8Encoding(false));
            string tiersOut = Path.Combine(tmp, "tiers_out.json");
            Check(RunCli(repoRoot, new[] { "--action-receipts", sidecar, "--out", tiersOut, diagCsv }, new StringWriter()) == 1 && File.Exists(Path.ChangeExtension(tiersOut, ".tiers.csv")), "D19 CLI sidecar + tiers CSV");
            var parsedTiers = ParseStrictJsonElement(File.ReadAllText(tiersOut, new UTF8Encoding(false)));
            Check(parsedTiers.GetProperty("AllOriginal").GetProperty("Tiers").GetProperty("ActionConfirmed").GetInt32() == 1 && parsedTiers.GetProperty("AllOriginal").GetProperty("Tiers").GetProperty("ActionReceiptsProvided").GetBoolean(), "D19 ActionConfirmed sidecar count");
            passed++;

            Console.WriteLine($"[PASS] CoverageGatePort self-test: {passed} groups passed");
            return 0;
        }
        finally
        {
            if (Directory.Exists(tmp)) Directory.Delete(tmp, true);
        }
    }
}
