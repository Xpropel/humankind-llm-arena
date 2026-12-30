using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;

public static partial class ExposureLimitsPort
{
    public sealed class ExposureRow
    {
        public string Domain { get; set; } = string.Empty;
        public string Model { get; set; } = string.Empty;
        public string Field { get; set; } = string.Empty;
        public string Kind { get; set; } = string.Empty;
        public string Source { get; set; } = string.Empty;
        public string Reason { get; set; } = string.Empty;
        public bool? Observed { get; set; }
    }

    public sealed class ExposureSystemStatus
    {
        public int Total { get; set; }
        public int NeededFor99 { get; set; }
        public int Reserved { get; set; }
        public int UpperBound { get; set; }
        public bool Blocked { get; set; }
    }

    public sealed class ExposureSubtotal
    {
        public int Total { get; set; }
        public int Reserved { get; set; }
        public int UpperBound { get; set; }
        public int? Observed { get; set; }
        public int? Unexpected { get; set; }
    }

    public sealed class ExposureSummary
    {
        public int Schema { get; set; } = 1;
        public string FrozenSha256 { get; set; } = CoverageGatePort.BaseSha;
        public Dictionary<string, string>? Build { get; set; }
        public ExposureSubtotal ResearchTable { get; set; } = new ExposureSubtotal();
        public ExposureSubtotal OtherOriginal { get; set; } = new ExposureSubtotal();
        public ExposureSubtotal AllOriginal { get; set; } = new ExposureSubtotal();
        public List<string> BlockedSystems { get; set; } = new List<string>();
        public bool? FieldGate { get; set; }
        public int SourceCount { get; set; }
        public bool? SampleThreshold { get; set; }
        public Dictionary<string, ExposureSystemStatus> Systems { get; set; } = new Dictionary<string, ExposureSystemStatus>(StringComparer.Ordinal);
        public List<string> UnexpectedReadings { get; set; } = new List<string>();
    }

    public static Dictionary<(string Model, string Field), ExposureRow> BuildReasons(
        IReadOnlyDictionary<(string Model, string Field), CoverageGatePort.BaselineEntry> baseMap,
        IReadOnlyList<ExposureRule>? rulesOverride = null)
    {
        var rules = rulesOverride ?? Rules;
        var outMap = new Dictionary<(string Model, string Field), ExposureRow>();
        foreach (var rule in rules)
        {
            string[] fields = rule.Fields.Split(new[] { ' ', '\t', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
            foreach (string field in fields)
            {
                var key = (rule.Model, field);
                if (!(baseMap.TryGetValue(key, out var entry) && !outMap.ContainsKey(key)))
                    throw new InvalidDataException("unrecognized or duplicate protected field " + rule.Model + "." + field);
                outMap[key] = new ExposureRow
                {
                    Domain = entry!.Domain,
                    Model = rule.Model,
                    Field = field,
                    Kind = rule.Kind,
                    Source = rule.Source,
                    Reason = rule.Reason
                };
            }
        }
        return outMap;
    }

    public static (ExposureSummary Summary, List<ExposureRow> Rows) Inspect(
        string repoRoot,
        IReadOnlyList<string>? paths = null,
        Func<IReadOnlyList<string>, (CoverageGatePort.CoverageReport Report, List<CoverageGatePort.CoverageFieldRow> Fields)>? assessOverride = null,
        IReadOnlyList<ExposureRule>? rulesOverride = null)
    {
        var baseMap = CoverageGatePort.LoadBaseline(repoRoot);
        var restrictions = BuildReasons(baseMap, rulesOverride);
        var rows = restrictions.Values.ToList();
        bool hasPaths = paths != null && paths.Count > 0;
        CoverageGatePort.CoverageReport? report = null;
        List<CoverageGatePort.CoverageFieldRow> observed = new List<CoverageGatePort.CoverageFieldRow>();
        if (hasPaths)
        {
            var assessed = assessOverride != null ? assessOverride(paths!) : CoverageGatePort.Assess(repoRoot, paths!);
            report = assessed.Report;
            observed = assessed.Fields;
        }

        var seen = new HashSet<(string Model, string Field)>(
            observed.Where(r => r.Frames > 0).Select(r => (r.Model, r.Field)));
        var conflicts = new List<string>();
        foreach (var kv in restrictions)
        {
            kv.Value.Observed = report != null ? seen.Contains(kv.Key) : (bool?)null;
            if (report != null && seen.Contains(kv.Key))
                conflicts.Add(kv.Key.Model + "." + kv.Key.Field);
        }
        conflicts.Sort(StringComparer.Ordinal);

        var systems = new Dictionary<string, ExposureSystemStatus>(StringComparer.Ordinal);
        var blockedList = new List<string>();
        foreach (string domain in CoverageGatePort.Systems)
        {
            int size = baseMap.Values.Count(v => v.Domain == domain);
            int required = (99 * size + 99) / 100;
            int reserved = rows.Count(r => r.Domain == domain);
            int upper = size - reserved;
            bool blocked = upper < required;
            systems[domain] = new ExposureSystemStatus
            {
                Total = size, NeededFor99 = required, Reserved = reserved, UpperBound = upper, Blocked = blocked
            };
            if (blocked) blockedList.Add(domain);
        }

        ExposureSubtotal Subtotal(HashSet<string> domains)
        {
            var group = baseMap.Where(kv => domains.Contains(kv.Value.Domain)).Select(kv => kv.Key).ToHashSet();
            int reserved = group.Count(k => restrictions.ContainsKey(k));
            return new ExposureSubtotal
            {
                Total = group.Count,
                Reserved = reserved,
                UpperBound = group.Count - reserved,
                Observed = report != null ? group.Count(k => seen.Contains(k)) : (int?)null,
                Unexpected = report != null ? group.Count(k => restrictions.ContainsKey(k) && seen.Contains(k)) : (int?)null
            };
        }

        var researchDomains = new HashSet<string>(CoverageGatePort.Systems, StringComparer.Ordinal);
        var allDomains = new HashSet<string>(baseMap.Values.Select(v => v.Domain), StringComparer.Ordinal);
        var otherDomains = new HashSet<string>(allDomains.Except(researchDomains, StringComparer.Ordinal), StringComparer.Ordinal);

        var summary = new ExposureSummary
        {
            Schema = 1,
            FrozenSha256 = CoverageGatePort.BaseSha,
            Build = report?.Build,
            ResearchTable = Subtotal(researchDomains),
            OtherOriginal = Subtotal(otherDomains),
            AllOriginal = Subtotal(allDomains),
            BlockedSystems = blockedList,
            FieldGate = report != null ? (report.SampleThreshold && blockedList.Count == 0 && conflicts.Count == 0) : (bool?)null,
            SourceCount = paths != null ? paths.Count : 0,
            SampleThreshold = report != null ? report.SampleThreshold : (bool?)null,
            Systems = systems,
            UnexpectedReadings = conflicts
        };
        return (summary, rows);
    }

    public static int RunCli(string repoRoot, string[] args, TextWriter? stdout = null, TextWriter? stderr = null)
    {
        var output = stdout ?? Console.Out;
        var err = stderr ?? Console.Error;
        var csvPaths = new List<string>();
        string? outPath = null;
        try
        {
            for (int i = 0; i < args.Length; i++)
            {
                if (args[i] == "--out")
                {
                    CoverageGatePort.Require(i + 1 < args.Length, "--out requires path");
                    outPath = args[++i];
                }
                else if (args[i].StartsWith("--out=", StringComparison.Ordinal))
                {
                    outPath = args[i].Substring("--out=".Length);
                }
                else
                {
                    csvPaths.Add(args[i]);
                }
            }
            var (summary, rows) = Inspect(repoRoot, csvPaths);
            if (outPath != null)
            {
                string csvOut = Path.ChangeExtension(outPath, ".csv");
                CoverageGatePort.Require(
                    Path.GetExtension(outPath) == ".json" &&
                    !string.IsNullOrEmpty(Path.GetFileNameWithoutExtension(outPath)) &&
                    !File.Exists(outPath) && !File.Exists(csvOut),
                    "use a fresh .json path");
                var header = new[] { "Domain", "Model", "Field", "Kind", "Source", "Reason", "Observed" };
                var data = rows.Select(r => (IEnumerable<string>)new[]
                {
                    r.Domain, r.Model, r.Field, r.Kind, r.Source, r.Reason,
                    r.Observed.HasValue ? (r.Observed.Value ? "True" : "False") : string.Empty
                });
                CoverageGatePort.WriteFreshUtf8BomCsv(csvOut, header, data);
                CoverageGatePort.WriteFreshUtf8Json(outPath, summary);
            }
            foreach (var kv in summary.Systems)
            {
                if (kv.Value.Blocked)
                    output.WriteLine($"{kv.Key} {kv.Value.UpperBound} / {kv.Value.Total} required {kv.Value.NeededFor99}");
            }
            string threshText = summary.SampleThreshold.HasValue ? (summary.SampleThreshold.Value ? "True" : "False") : "None";
            string gateText = summary.FieldGate.HasValue ? (summary.FieldGate.Value ? "True" : "False") : "None";
            output.WriteLine($"Unexpected readings {summary.UnexpectedReadings.Count} original sample threshold {threshText}");
            output.WriteLine($"Reserved across original fields {summary.AllOriginal.Reserved} within research table {summary.ResearchTable.Reserved} combined field gate {gateText}");
            return summary.UnexpectedReadings.Count > 0 ? 1 : 0;
        }
        catch (Exception ex) when (ex is IOException || ex is InvalidDataException || ex is JsonException || ex is FormatException || ex is ArgumentException || ex is UnauthorizedAccessException || ex is DecoderFallbackException)
        {
            err.WriteLine(ex.Message);
            return 2;
        }
    }

    public static int RunSelfTest(string repoRoot)
    {
        var baseMap = CoverageGatePort.LoadBaseline(repoRoot);
        int passed = 0;

        static void Check(bool ok, string msg)
        {
            if (!ok) throw new InvalidOperationException("ExposureLimitsPort self-test failed: " + msg);
        }

        // 1. Inventory keeps every field & source exists.
        var (res0, rows0) = Inspect(repoRoot);
        var byKey = rows0.ToDictionary(r => (r.Model, r.Field));
        Check(Rules.Length == 87 && rows0.Count == 209 && byKey.Count == 209, "rules/expanded key count");
        Check(res0.Systems.Values.Sum(s => s.Total) == 2795 && res0.SampleThreshold == null && res0.FieldGate == null && res0.AllOriginal.Unexpected == null, "baseline totals");
        Check(res0.ResearchTable.Total == 2795 && res0.OtherOriginal.Total == 216 && res0.AllOriginal.Total == 3011, "subtotals");
        Check(res0.ResearchTable.Reserved == 193 && res0.AllOriginal.Reserved == 209 && res0.ResearchTable.Reserved + res0.OtherOriginal.Reserved == 209, "reserved counts");
        foreach (var r in rows0)
        {
            Check(r.Observed == null && File.Exists(Path.Combine(repoRoot, r.Source.Replace('/', Path.DirectorySeparatorChar))) && baseMap.ContainsKey((r.Model, r.Field)), "row source/membership: " + r.Model + "." + r.Field);
        }
        foreach (var kv in res0.Systems)
            Check(kv.Value.Blocked == (kv.Value.UpperBound * 100 < 99 * kv.Value.Total) && kv.Value.Total == kv.Value.Reserved + kv.Value.UpperBound, "system math: " + kv.Key);
        Check(res0.Systems["Economy"].Blocked && res0.Systems["Religion"].Blocked && res0.Systems["Technology"].Total == 62 && res0.Systems["Technology"].Blocked, "blocked core systems");
        passed++;

        // 2. FieldGate distinguishes unobserved, conflict, and incomplete.
        foreach (bool active in new[] { false, true })
        {
            var obs = baseMap.Keys.Select(k => new CoverageGatePort.CoverageFieldRow { Model = k.Model, Field = k.Field, Frames = active ? 1 : 0 }).ToList();
            var (r, _) = Inspect(repoRoot, new[] { "fixture.csv" }, _ => (new CoverageGatePort.CoverageReport { Build = new Dictionary<string, string>(), SampleThreshold = active }, obs));
            Check(r.FieldGate == false && r.SampleThreshold == active && r.AllOriginal.Unexpected == (active ? rows0.Count : 0) && r.ResearchTable.Observed == (active ? 2795 : 0) && r.OtherOriginal.Observed == (active ? 216 : 0), "field gate active=" + active);
        }
        passed++;

        // 3. Duplicate or unknown rule throws.
        bool dupThrew = false;
        try { BuildReasons(baseMap, Rules.Concat(new[] { Rules[0] }).ToList()); } catch (InvalidDataException) { dupThrew = true; }
        bool unkThrew = false;
        try { BuildReasons(baseMap, new[] { new ExposureRule("kind", "Missing", "Column", "", "") }); } catch (InvalidDataException) { unkThrew = true; }
        Check(dupThrew && unkThrew, "duplicate/unknown rule rejection");
        passed++;

        // 4. Key round-18 / 21 / 22 / 28 classifications & TurnRefused / Gift caps / LHS projections.
        Check(res0.Systems["Diplomacy"].Total == 653 && res0.Systems["Settlements"].Total == 550 && res0.Systems["Military"].Total == 592 && res0.Systems["Religion"].Total == 63 && res0.Systems["EventsAndNotifications"].Total == 45 && res0.Systems["EraAndCulture"].Total == 129, "domain totals");
        Check(byKey[("QueuePresentationDto", "ConstructionFrame")].Kind == "PrivateAllocation" &&
              byKey[("SurrenderDemandTermDto", "MoneyAmount")].Kind == "LegacyProjection" &&
              byKey[("ArmyCompleteState", "AircraftCarrierArmyGuid")].Kind == "WrongEntity" &&
              byKey[("TurnMetaAndVictoryState", "WorldSeed")].Kind == "Fog" &&
              byKey[("EndGameConditionDto", "IsMet")].Kind == "Fog" &&
              byKey[("EndGameStatusDto", "LastHumanStanding")].Kind == "OrchestratorProjection" &&
              byKey[("DiplomaticPropositionDto", "TurnRefused")].Kind == "UnwrittenNativeMember" &&
              byKey[("GiftPropositionDto", "MoneyMax")].Kind == "LegacyProjection" &&
              !byKey.ContainsKey(("CulturalOsmosisDto", "Details")), "specific rule classifications");
        var turnRefObs = new List<CoverageGatePort.CoverageFieldRow> { new CoverageGatePort.CoverageFieldRow { Model = "DiplomaticPropositionDto", Field = "TurnRefused", Frames = 1 } };
        var (flagged, _) = Inspect(repoRoot, new[] { "fixture.csv" }, _ => (new CoverageGatePort.CoverageReport { Build = new Dictionary<string, string>(), SampleThreshold = false }, turnRefObs));
        Check(flagged.UnexpectedReadings.Count == 1 && flagged.UnexpectedReadings[0] == "DiplomaticPropositionDto.TurnRefused", "TurnRefused conflict");
        passed++;

        Console.WriteLine($"[PASS] ExposureLimitsPort self-test: {passed} groups passed");
        return 0;
    }
}
