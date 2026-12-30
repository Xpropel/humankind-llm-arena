using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace HumankindArena.ScenarioBank;

/// <summary>
/// C# port of tools/ScenarioBank/results.py.
/// Converts verified OutcomesPort summaries into a local, read-only HTML report with zero raw sessions.
/// </summary>
public static class ResultsPort
{
    public const string ArmLabels = "ABCDEFGHIJKLMNOPQRSTUVWXYZ";
    private const double ApproxTol = 0.000002;
    private const long MaxSafeCount = 1L << 53;
    private static readonly string[] Flags = { "Failures", "Pending", "DegradedGate", "ProviderErrors" };
    private static readonly string[] StatKeys = { "Calls", "Tools", "Failures", "AppliedOrders", "PendingOrders", "RejectedOrders", "TacticalReplyCalls", "Retries", "MedianMs", "P95Ms" };
    private static readonly Regex TitleRx = new(@"\A[\w ·\uFF08\uFF09()\u3001\u4E0E\uFF0B\uFF5E-]{1,48}\z", RegexOptions.Compiled);
    private static readonly Regex SecretRx = new(@"(?i)sk-|token|api.?key|authorization", RegexOptions.Compiled);
    private static readonly Regex WatchRx = new(@"\A[\w .()-]+\.html\z", RegexOptions.Compiled);
    private static readonly Regex ActionRx = new(@"\A[a-z][a-z0-9_]{1,63}\z", RegexOptions.Compiled);
    private static readonly Regex ActionSecretRx = new(@"(?i)secret|token|api_?key", RegexOptions.Compiled);
    private static readonly Regex InputFieldRx = new(@"\AE([0-9])\.(Money|Influence)Stock\z", RegexOptions.Compiled);

    public static readonly Dictionary<string, string> Metrics = new(StringComparer.Ordinal)
    {
        ["Money"] = "Treasury", ["MoneyNet"] = "Net Money per turn", ["Fame"] = "Fame",
        ["ControlledPopulation"] = "Controlled city population", ["ControlledCities"] = "Controlled cities",
        ["Armies"] = "Armies", ["ArmyUnits"] = "Army units", ["Aircraft"] = "Aircraft", ["Squadrons"] = "Squadrons",
        ["DirectWars"] = "Direct wars", ["LinkedConflicts"] = "Linked conflicts", ["ActiveBattles"] = "Active battles",
        ["Occupied"] = "Occupied own cities", ["Captured"] = "Captured foreign cities", ["SurrenderDrafts"] = "Surrender drafts",
        ["IncomingTerms"] = "Incoming terms", ["Influence"] = "Influence", ["ResearchNet"] = "Science per turn",
        ["Technologies"] = "Researched technologies", ["Era"] = "Era index", ["Stars"] = "Era stars",
        ["Queued"] = "Construction queue entries", ["AvailableUnitEntries"] = "Unit options across cities",
        ["CityCapUsed"] = "Cities counted toward cap", ["DeficitEndings"] = "Consecutive deficit turns",
        ["DebtStability"] = "Debt stability entries", ["Alive"] = "Alive"
    };

    public static JsonObject Select(string title, JsonObject doc)
    {
        Check(TitleRx.IsMatch(title) && !SecretRx.IsMatch(title));
        Check(OptStr(doc, "Scope") == "operator" && ReqInt(doc, "Schema") == 1);
        var armArr = doc["Arms"] as JsonArray ?? throw Fail();
        Check(armArr.Count >= 1 && armArr.Count <= ArmLabels.Length);
        var firstArm = armArr[0]!.AsObject();
        int start = ReqInt(firstArm, "Start"), end = ReqInt(firstArm, "End");
        Check(start >= 0 && start < end);
        var inputs = doc["ExpectedOpeningDifferences"] as JsonArray ?? throw Fail();
        bool hasInputs = inputs.Count > 0;
        string labels = ArmLabels.Substring(0, armArr.Count);

        var data = new SortedDictionary<int, Dictionary<string, List<double?[]>>>();
        var rows = doc["Rows"] as JsonArray ?? throw Fail();
        foreach (var node in rows)
        {
            var row = node as JsonObject ?? throw Fail();
            int id = ReqInt(row, "Seat");
            string key = ReqStr(row, "Metric");
            Check(id >= 0 && id <= 9 && Metrics.ContainsKey(key));
            if (!data.TryGetValue(id, out var values)) { values = new Dictionary<string, List<double?[]>>(StringComparer.Ordinal); data[id] = values; }
            Check(!values.ContainsKey(key));
            var item = new List<double?[]>(labels.Length);
            foreach (char lbl in labels)
            {
                double? x = Reading(row, lbl + "Start"), y = Reading(row, lbl + "End");
                VerifyChange(Diff(y, x), Change(y, x), Reading(row, lbl + "Change"));
                item.Add(new[] { x, y });
            }
            if (item.Count == 2)
            {
                double? x = item[0][0], y = item[0][1], u = item[1][0], v = item[1][1];
                Check(hasInputs || x == u);
                VerifyChange(Diff(v, y), Change(v, y), Reading(row, "EndDifference"));
                VerifyChange(Diff(Diff(v, u), Diff(y, x)), ChangeGap(Change(v, u), Change(y, x)), Reading(row, "ChangeDifference"));
            }
            else if (item.Count > 2)
            {
                Check(hasInputs || item.Skip(1).All(pair => pair[0] == item[0][0]));
            }
            values[key] = item;
        }
        Check(data.Count >= 2 && data.Count <= 10 && data.Keys.SequenceEqual(Enumerable.Range(0, data.Count)));
        Check(data.Values.All(m => m.Count == Metrics.Count && Metrics.Keys.All(m.ContainsKey)));

        var arms = new JsonArray();
        foreach (var node in armArr)
        {
            var arm = node as JsonObject ?? throw Fail();
            Check(ReqInt(arm, "Start") == start && ReqInt(arm, "End") == end);
            bool manual = ReqBool(arm, "Manual");
            var seatsArr = arm["Seats"] as JsonArray ?? throw Fail();
            var seats = seatsArr.Select(s => ReqIntVal(s)).ToList();
            Check(seats.All(data.ContainsKey) && seats.Distinct().Count() == seats.Count);
            string src = ReqStr(arm, "Source");
            bool held = ReqBool(arm, "OpeningHeld");
            var counts = new JsonObject();
            if (src == "Native")
            {
                Check(!held && seats.Count == 0 && !manual);
            }
            else
            {
                Check(src == "Player" && held && seats.Count > 0);
                var flags = arm["Flags"] as JsonObject ?? throw Fail();
                foreach (string fk in Flags)
                {
                    int fv = ReqInt(flags, fk);
                    Check(fv >= 0);
                    counts[fk] = fv;
                }
            }
            arms.Add(new JsonObject { ["seats"] = new JsonArray(seats.Select(s => (JsonNode)JsonValue.Create(s)!).ToArray()), ["manual"] = manual, ["counts"] = counts });
        }

        JsonObject? change = null;
        if (hasInputs)
        {
            Check(arms.Count == 2 && SameIntArr(arms[0]!["seats"]!.AsArray(), arms[1]!["seats"]!.AsArray()) &&
                ReqBool(arms[0]!.AsObject(), "manual") == ReqBool(arms[1]!.AsObject(), "manual"));
            var match = inputs.Count == 1 ? InputFieldRx.Match(ReqStrVal(inputs[0])) : Match.Empty;
            if (match.Success)
            {
                int n = int.Parse(match.Groups[1].Value);
                string field = match.Groups[2].Value;
                Check(data.ContainsKey(n) && data[n][field][0][0] != data[n][field][1][0]);
                change = new JsonObject { ["seat"] = n, ["metric"] = field };
            }
            else change = new JsonObject { ["number"] = inputs.Count };
        }

        var dataObj = new JsonObject();
        foreach (var (seatId, metricMap) in data)
        {
            var mObj = new JsonObject();
            foreach (var (mk, list) in metricMap)
                mObj[mk] = new JsonArray(list.Select(pair => (JsonNode)new JsonArray(ToJsonNum(pair[0]), ToJsonNum(pair[1]))).ToArray());
            dataObj[seatId.ToString()] = mObj;
        }
        return WithChanges(new JsonObject { ["title"] = title, ["start"] = start, ["end"] = end, ["arms"] = arms, ["data"] = dataObj, ["change"] = change });
    }

    public static JsonObject AttachCrossover(JsonObject item, JsonObject report, IReadOnlyCollection<string> profiles)
    {
        var arms = item["arms"]!.AsArray();
        int k = arms.Count;
        string labels = ArmLabels.Substring(0, k);
        bool strictPair = ReqBool(report, "StrictPair");
        bool strictSet = report.TryGetPropertyValue("StrictSet", out var ss) ? ReqBoolVal(ss) : strictPair;
        var reached = report["ReachedStop"] as JsonArray ?? throw Fail();
        Check(ReqInt(report, "Schema") == 2 && OptStr(report, "Scope") == "operator" &&
            OptStr(report, "Mode") == "SeatCrossover" && strictPair && strictSet &&
            ReqBool(report, "SameInputs") && ReqBool(report, "SameBuild") && !ReqBool(report, "Interrupted") &&
            k >= 2 && k <= ArmLabels.Length && reached.Count == k && reached.All(ReqBoolVal));
        Check(ReqInt(item, "start") == ReqInt(report, "Turn") && ReqInt(item, "end") == ReqInt(report, "StopTurn") &&
            item["change"] == null && arms.Skip(1).All(a => ReqBool(a!.AsObject(), "manual") == ReqBool(arms[0]!.AsObject(), "manual") &&
                SameIntArr(a["seats"]!.AsArray(), arms[0]!["seats"]!.AsArray())));
        var players = arms[0]!["seats"]!.AsArray().Select(ReqIntVal).ToList();
        var checks = report["Checks"] as JsonArray ?? throw Fail();
        Check(players.Count >= 2 && checks.Count == players.Count &&
            checks.All(c => c is JsonObject co && ReqBool(co, "SamePrompt") && ReqBool(co, "SameTools")) &&
            checks.Select(c => ReqInt(c!.AsObject(), "Seat")).OrderBy(x => x).SequenceEqual(players.OrderBy(x => x)));

        var data = new Dictionary<int, Dictionary<string, JsonObject>>();
        foreach (var node in report["Rows"] as JsonArray ?? throw Fail())
        {
            var r = node as JsonObject ?? throw Fail();
            int i = (int)ReqSafeCount(r, "Seat");
            string lbl = ReqStr(r, "Arm");
            string model = ReqStr(r, "Model");
            Check(players.Contains(i) && lbl.Length == 1 && labels.Contains(lbl) && profiles.Contains(model) &&
                OptStr(r, "Status") == "Completed" && ReqSafeCount(r, "DegradedGate") == 0);
            if (!data.TryGetValue(i, out var grp)) { grp = new Dictionary<string, JsonObject>(StringComparer.Ordinal); data[i] = grp; }
            Check(!grp.ContainsKey(lbl));
            int armIdx = labels.IndexOf(lbl[0]);
            var metricsObj = item["data"]![i.ToString()]!.AsObject();
            var beforeObj = r["Before"]!.AsObject(); var afterObj = r["After"]!.AsObject();
            foreach (var kv in metricsObj)
            {
                var expectedPair = kv.Value!.AsArray()[armIdx]!.AsArray();
                Check(Reading(beforeObj, kv.Key) == SafeNumber(expectedPair[0]) && Reading(afterObj, kv.Key) == SafeNumber(expectedPair[1]));
            }
            var stats = new JsonObject();
            var sv = new Dictionary<string, long>(StringComparer.Ordinal);
            foreach (string sk in StatKeys) { long v = ReqSafeCount(r, sk); sv[sk] = v; stats[sk] = v; }
            long calls = sv["Calls"], tools = sv["Tools"];
            long fails = sv["Failures"], tac = sv["TacticalReplyCalls"];
            long med = sv["MedianMs"], p95 = sv["P95Ms"];
            long applied = sv["AppliedOrders"];
            Check(calls > 0 && fails <= tools && tac <= calls && med <= p95);
            var orders = new JsonObject();
            long orderSum = 0;
            foreach (var kv in (r["ConfirmedOrders"] as JsonObject ?? throw Fail()))
            {
                Check(ActionRx.IsMatch(kv.Key) && !ActionSecretRx.IsMatch(kv.Key));
                long n = ReqSafeCountVal(kv.Value);
                orders[kv.Key] = n; orderSum += n;
            }
            Check(orderSum == applied);
            grp[lbl] = new JsonObject { ["model"] = model, ["stats"] = stats, ["orders"] = orders };
        }
        Check(data.Keys.ToHashSet().SetEquals(players));
        var declared = report["Models"] is JsonArray dm && dm.Count > 0
            ? dm.Select(ReqStrVal).ToHashSet(StringComparer.Ordinal)
            : data.Values.SelectMany(g => g.Values.Select(o => ReqStr(o, "model"))).ToHashSet(StringComparer.Ordinal);
        Check(declared.Count == k && declared.IsSubsetOf(profiles));
        var labelSet = labels.Select(c => c.ToString()).ToHashSet(StringComparer.Ordinal);
        foreach (var g in data.Values)
            Check(g.Keys.ToHashSet(StringComparer.Ordinal).SetEquals(labelSet) &&
                g.Values.Select(o => ReqStr(o, "model")).ToHashSet(StringComparer.Ordinal).SetEquals(declared));
        foreach (string l in labelSet)
            Check(data.Values.Select(g => ReqStr(g[l], "model")).ToHashSet(StringComparer.Ordinal).SetEquals(declared));

        var copy = item.DeepClone().AsObject();
        var xover = new JsonObject();
        foreach (var (s, g) in data.OrderBy(kv => kv.Key))
        {
            var gObj = new JsonObject();
            foreach (var (l, payload) in g.OrderBy(kv => kv.Key, StringComparer.Ordinal)) gObj[l] = payload;
            xover[s.ToString()] = gObj;
        }
        copy["crossover"] = xover;
        return copy;
    }

    public static JsonObject ContrastMulti(IReadOnlyList<JsonObject> sources)
    {
        Check(sources.Count >= 2 && sources.Count <= ArmLabels.Length);
        if (sources.Count == 2) return OutcomesPort.Contrast(sources[0], sources[1]);
        var first = sources[0];
        var loads = new HashSet<string>(StringComparer.Ordinal) { ReqStr(first, "Load") };
        var ids = new HashSet<string>(StringComparer.Ordinal) { ReqStr(first, "ID") };
        var firstSeats = first["Before"]!.AsObject().Select(kv => kv.Key).OrderBy(k => k, StringComparer.Ordinal).ToList();
        foreach (var s in sources.Skip(1))
        {
            string ld = ReqStr(s, "Load"), id = ReqStr(s, "ID");
            Check(ReqInt(s, "Version") == ReqInt(first, "Version") && OptStr(s, "Game") == OptStr(first, "Game") &&
                loads.Add(ld) && ids.Add(id) && ReqInt(s, "Start") == ReqInt(first, "Start") && ReqInt(s, "End") == ReqInt(first, "End") &&
                OptStr(s, "Fingerprint") == OptStr(first, "Fingerprint") &&
                SameIntArr(s["Seats"]!.AsArray(), first["Seats"]!.AsArray()) && ReqBool(s, "Manual") == ReqBool(first, "Manual") &&
                s["Before"]!.AsObject().Select(kv => kv.Key).OrderBy(k => k, StringComparer.Ordinal).SequenceEqual(firstSeats));
        }
        var rows = new JsonArray();
        foreach (string sk in firstSeats.OrderBy(int.Parse))
        {
            var fb = first["Before"]![sk]!.AsObject();
            foreach (var kv in fb)
            {
                double? a = SafeNumber(kv.Value);
                var row = new JsonObject { ["Seat"] = int.Parse(sk), ["Metric"] = kv.Key };
                for (int i = 0; i < sources.Count; i++)
                {
                    double? b = Reading(sources[i]["Before"]![sk]!.AsObject(), kv.Key);
                    double? y = Reading(sources[i]["After"]![sk]!.AsObject(), kv.Key);
                    Check(b == a);
                    decimal? chg = OutcomesPort.SignedDiff(y, b);
                    string lbl = ArmLabels[i].ToString();
                    row[lbl + "Start"] = ToJsonNum(b); row[lbl + "End"] = ToJsonNum(y);
                    row[lbl + "Change"] = chg.HasValue ? JsonValue.Create((double)chg.Value) : null;
                }
                rows.Add(row);
            }
        }
        var arms = new JsonArray();
        foreach (var s in sources)
        {
            var c = new JsonObject();
            foreach (var kv in s) if (kv.Key is not ("Before" or "After" or "ID" or "Game" or "Load")) c[kv.Key] = kv.Value?.DeepClone();
            arms.Add(c);
        }
        return new JsonObject { ["Schema"] = 1, ["Scope"] = "operator", ["Arms"] = arms, ["ExpectedOpeningDifferences"] = new JsonArray(), ["Rows"] = rows };
    }

    private static double? Reading(JsonObject row, string key) =>
        row.TryGetPropertyValue(key, out var n) ? SafeNumber(n) : throw Fail();

    private static void VerifyChange(double? estimate, decimal? exact, double? stated)
    {
        // Retain the legacy floating-point check. Its tolerance must not turn a real change into zero.
        Check(Approx(estimate, stated) && exact.HasValue == stated.HasValue);
        if (exact.HasValue && Math.Sign(exact.Value) != Math.Sign(stated!.Value))
            Check(exact.Value == 0m && estimate == stated); // A legacy binary subtraction may leave a residual.
    }

    private static decimal? Change(double? end, double? start)
    {
        try
        {
            decimal? amount = OutcomesPort.SignedDiff(end, start);
            if (amount == 0m) Check(end == start);
            return amount;
        }
        catch (OverflowException) { throw Fail(); }
    }

    private static decimal? ChangeGap(decimal? second, decimal? first)
    {
        try { return second - first; }
        catch (OverflowException) { throw Fail(); }
    }

    private static JsonNode? DecimalCell(decimal? n) => n.HasValue
        ? JsonValue.Create(n.Value == 0m ? "0" : n.Value.ToString("0.############################", CultureInfo.InvariantCulture))
        : null;

    // Keep the original endpoint pairs. Rebuild every display cell, including for older selections.
    // Decimal text survives the JSON/JavaScript boundary without a second rounding step.
    private static JsonObject WithChanges(JsonObject item)
    {
        var data = item["data"] as JsonObject ?? throw Fail();
        int count = (item["arms"] as JsonArray ?? throw Fail()).Count;
        Check(data.Count > 0 && count > 0 && count <= ArmLabels.Length);
        var deltas = new JsonObject();
        foreach (var (seat, fields) in data)
        {
            if (fields is not JsonObject values || values.Count == 0) throw Fail();
            var seatDeltas = new JsonObject();
            foreach (var (key, row) in values)
            {
                if (row is not JsonArray pairs || pairs.Count != count) throw Fail();
                var changes = new decimal?[count];
                var ends = new double?[count];
                var cells = new JsonArray();
                for (int i = 0; i < count; i++)
                {
                    if (pairs[i] is not JsonArray pair || pair.Count != 2) throw Fail();
                    ends[i] = SafeNumber(pair[1]);
                    changes[i] = Change(ends[i], SafeNumber(pair[0]));
                    cells.Add(DecimalCell(changes[i]));
                }
                if (count == 2)
                {
                    cells.Add(DecimalCell(Change(ends[1], ends[0])));
                    cells.Add(DecimalCell(ChangeGap(changes[1], changes[0])));
                }
                seatDeltas[key] = cells;
            }
            deltas[seat] = seatDeltas;
        }
        item["deltas"] = deltas;
        return item;
    }

    public static string Render(JsonArray selected, string? watch, string templateHtml)
    {
        if (watch != null) Check(WatchRx.IsMatch(watch));
        var mObj = new JsonObject();
        foreach (var (k, v) in Metrics) mObj[k] = v;
        var items = selected.DeepClone().AsArray();
        Check(items.Count > 0);
        foreach (var item in items) WithChanges(item as JsonObject ?? throw Fail());
        var root = new JsonObject { ["items"] = items, ["metrics"] = mObj, ["watch"] = watch };
        string payload = root.ToJsonString(new JsonSerializerOptions { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping })
            .Replace("<", "\\u003c", StringComparison.Ordinal).Replace(">", "\\u003e", StringComparison.Ordinal)
            .Replace("&", "\\u0026", StringComparison.Ordinal).Replace("\u2028", "\\u2028", StringComparison.Ordinal)
            .Replace("\u2029", "\\u2029", StringComparison.Ordinal);
        return templateHtml.Replace("<!-- REPORT -->", payload, StringComparison.Ordinal);
    }

    public static int RunSelfTest(string repoRoot)
    {
        string template = File.ReadAllText(Path.Combine(Path.GetFullPath(repoRoot), "tools", "ScenarioBank", "results.html"), Encoding.UTF8);
        Check(template.Contains("<!-- REPORT -->", StringComparison.Ordinal));
        // 1. Metadata stripping + render safety
        var sample = MakeSample();
        sample["Arms"]![0]!["Raw"] = "must not display";
        sample["Rows"]![0]!["Extra"] = 1234567;
        var data = Select("Comparison", sample);
        string page = Render(new JsonArray(data.DeepClone()), "watch.html", template);
        Check(!page.Contains("must not display", StringComparison.Ordinal) && !page.Contains("1234567", StringComparison.Ordinal) && !page.Contains("internal", StringComparison.Ordinal));
        Check(ReqInt(data["change"]!.AsObject(), "seat") == 1 && ReqStr(data["change"]!.AsObject(), "metric") == "Money");
        // 2. Bad facts & XSS rejection
        ExpectFail(() => Select("</script>", MakeSample()), "script title");
        ExpectFail(() => Render(new JsonArray(), "../watch.html", template), "path traversal watch");
        var badRow = MakeSample(); badRow["Rows"]![0]!["AEnd"] = 5; ExpectFail(() => Select("Comparison", badRow), "wrong diff");
        var missingRow = MakeSample(); missingRow["Rows"]!.AsArray().RemoveAt(0); ExpectFail(() => Select("Comparison", missingRow), "missing metric");
        var noExp = MakeSample(); noExp["ExpectedOpeningDifferences"] = new JsonArray(); ExpectFail(() => Select("Comparison", noExp), "undeclared start delta");
        // 3. Crossover swap verification
        var (item, doc) = MakeSwap();
        var enriched = AttachCrossover(item, doc, new[] { "X", "Y" });
        Check(ReqStr(enriched["crossover"]!["0"]!["B"]!.AsObject(), "model") == "Y");
        Check(!Render(new JsonArray(enriched), null, template).Contains("omit raw", StringComparison.Ordinal));
        var badX = doc.DeepClone().AsObject(); badX["StrictPair"] = false; ExpectFail(() => AttachCrossover(item, badX, new[] { "X", "Y" }), "StrictPair false");
        var badAct = doc.DeepClone().AsObject(); badAct["Rows"]![0]!["ConfirmedOrders"] = new JsonObject { ["api_key"] = 1 }; ExpectFail(() => AttachCrossover(item, badAct, new[] { "X", "Y" }), "secret action");
        Check(data["deltas"]!["1"]!["Money"]!.ToJsonString() == "[\"3\",\"1\",\"1\",\"-2\"]");
        Console.WriteLine("ResultsPort self-test passed (3/3 suites).");
        return 0;
    }

    private static JsonObject MakeSample()
    {
        var rows = new JsonArray();
        for (int seat = 0; seat < 2; seat++)
            foreach (string k in Metrics.Keys)
            {
                int a = (k == "Money" && seat == 1) ? (0 - 3) : 0;
                rows.Add(new JsonObject { ["Seat"] = seat, ["Metric"] = k, ["AStart"] = a, ["AEnd"] = 0, ["AChange"] = -a, ["BStart"] = 0, ["BEnd"] = 1, ["BChange"] = 1, ["EndDifference"] = 1, ["ChangeDifference"] = 1 + a });
            }
        JsonObject Arm() => new() { ["Source"] = "Player", ["Start"] = 300, ["End"] = 302, ["OpeningHeld"] = true, ["Manual"] = true, ["Seats"] = new JsonArray(1), ["Flags"] = new JsonObject { ["Failures"] = 0, ["Pending"] = 0, ["DegradedGate"] = 0, ["ProviderErrors"] = 0 }, ["Fingerprint"] = "internal" };
        return new JsonObject { ["Scope"] = "operator", ["Schema"] = 1, ["Arms"] = new JsonArray(Arm(), Arm()), ["Rows"] = rows, ["ExpectedOpeningDifferences"] = new JsonArray("E1.MoneyStock") };
    }

    private static (JsonObject Item, JsonObject Doc) MakeSwap()
    {
        var s = MakeSample(); s["ExpectedOpeningDifferences"] = new JsonArray();
        foreach (var r in s["Rows"]!.AsArray().OfType<JsonObject>()) { r["AStart"] = 0; r["AChange"] = 0; r["ChangeDifference"] = 1; }
        foreach (var a in s["Arms"]!.AsArray().OfType<JsonObject>()) a["Seats"] = new JsonArray(0, 1);
        var item = Select("Seat swap", s);
        var docRows = new JsonArray();
        for (int i = 0; i < 2; i++)
            for (int j = 0; j < 2; j++)
            {
                var before = new JsonObject(); var after = new JsonObject();
                foreach (var kv in item["data"]![i.ToString()]!.AsObject()) { before[kv.Key] = kv.Value![j]![0]?.DeepClone(); after[kv.Key] = kv.Value![j]![1]?.DeepClone(); }
                docRows.Add(new JsonObject { ["Arm"] = ArmLabels[j].ToString(), ["Seat"] = i, ["Status"] = "Completed", ["Model"] = ((i ^ j) == 0 ? "X" : "Y"), ["Before"] = before, ["After"] = after, ["Calls"] = 3, ["Tools"] = 7, ["Failures"] = 0, ["AppliedOrders"] = 1, ["PendingOrders"] = 0, ["RejectedOrders"] = 0, ["DegradedGate"] = 0, ["TacticalReplyCalls"] = 0, ["Retries"] = 0, ["MedianMs"] = 2, ["P95Ms"] = 6, ["ConfirmedOrders"] = new JsonObject { ["move_army"] = 1 }, ["OpeningText"] = "omit raw data" });
            }
        var doc = new JsonObject { ["Schema"] = 2, ["Scope"] = "operator", ["Mode"] = "SeatCrossover", ["StrictPair"] = true, ["SameInputs"] = true, ["SameBuild"] = true, ["Interrupted"] = false, ["ReachedStop"] = new JsonArray(true, true), ["Turn"] = 300, ["StopTurn"] = 302, ["Checks"] = new JsonArray(new JsonObject { ["Seat"] = 0, ["SamePrompt"] = true, ["SameTools"] = true }, new JsonObject { ["Seat"] = 1, ["SamePrompt"] = true, ["SameTools"] = true }), ["Rows"] = docRows };
        return (item, doc);
    }

    private static double? Diff(double? end, double? start) => end.HasValue && start.HasValue ? end.Value - start.Value : null;
    private static bool Approx(double? a, double? b) => (!a.HasValue && !b.HasValue) || (a.HasValue && b.HasValue && Math.Abs(a.Value - b.Value) < ApproxTol);
    private static double? SafeNumber(JsonNode? n) { if (n == null) return null; if (ScenarioJson.IsNumber(n, out double d)) return d; throw Fail(); }
    private static JsonNode? ToJsonNum(double? v)
    {
        if (!v.HasValue) return null;
        double d = v.Value;
        if (double.IsFinite(d) && Math.Truncate(d) == d && Math.Abs(d) < MaxSafeCount)
            return JsonValue.Create((long)d);
        return JsonValue.Create(d);
    }
    private static int ReqInt(JsonObject o, string k) => o.TryGetPropertyValue(k, out var n) ? ReqIntVal(n) : throw Fail();
    private static int ReqIntVal(JsonNode? n) => ScenarioJson.IsExactInt(n, out long v) && v >= int.MinValue && v <= int.MaxValue ? (int)v : throw Fail();
    private static long ReqSafeCount(JsonObject o, string k) => o.TryGetPropertyValue(k, out var n) ? ReqSafeCountVal(n) : throw Fail();
    private static long ReqSafeCountVal(JsonNode? n) => ScenarioJson.IsExactInt(n, out long v) && v >= 0 && v < MaxSafeCount ? v : throw Fail();
    private static bool ReqBool(JsonObject o, string k) => o.TryGetPropertyValue(k, out var n) ? ReqBoolVal(n) : throw Fail();
    private static bool ReqBoolVal(JsonNode? n) => n is JsonValue jv && jv.GetValueKind() is JsonValueKind.True or JsonValueKind.False ? jv.GetValueKind() == JsonValueKind.True : throw Fail();
    private static string ReqStr(JsonObject o, string k) => o.TryGetPropertyValue(k, out var n) ? ReqStrVal(n) : throw Fail();
    private static string ReqStrVal(JsonNode? n) => n is JsonValue jv && jv.GetValueKind() == JsonValueKind.String ? jv.GetValue<string>() : throw Fail();
    private static string? OptStr(JsonObject o, string k) => !o.TryGetPropertyValue(k, out var n) || n == null ? null : ReqStrVal(n);
    private static bool SameIntArr(JsonArray a, JsonArray b) => a.Count == b.Count && a.Select(ReqIntVal).SequenceEqual(b.Select(ReqIntVal));
    private static void Check(bool ok) { if (!ok) throw Fail(); }
    private static InvalidDataException Fail() => new("Inconsistent result. Export a complete comparison with HumankindArena.ScenarioBank outcomes.");
    private static void ExpectFail(Action act, string why) { bool bad = false; try { act(); } catch (InvalidDataException) { bad = true; } if (!bad) throw new InvalidOperationException("Expected rejection: " + why); }
}
