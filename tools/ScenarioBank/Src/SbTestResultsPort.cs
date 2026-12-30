using System.Text.Json.Nodes;

namespace HumankindArena.ScenarioBank;

/// <summary>
/// C# port of tools/ScenarioBank/test_results.py (results metadata stripping, bad-fact &amp; XSS
/// rejection, unmatched-start guards, K&gt;=3 multi-arm headers, and R27 CSV/palette contract).
/// </summary>
public static class SbTestResultsPort
{
    private static readonly string[] Flags = { "Failures", "Pending", "DegradedGate", "ProviderErrors" };

    public static int RunSelfTest(string repoRoot)
    {
        string template = File.ReadAllText(Path.Combine(Path.GetFullPath(repoRoot), "tools", "ScenarioBank", "results.html"), ScenarioJson.Utf8NoBom);

        // 1. Metadata stripping & XSS / traversal rejection.
        JsonObject sample = MakeSample();
        sample["Arms"]![0]!["Raw"] = "must not display";
        sample["Rows"]![0]!["Extra"] = 1234567;
        JsonObject selected = ResultsPort.Select("Comparison", sample);
        string page = ResultsPort.Render(new JsonArray(selected.DeepClone()), "watch.html", template);
        ScenarioJson.Check(!page.Contains("must not display", StringComparison.Ordinal) &&
                           !page.Contains("1234567", StringComparison.Ordinal) &&
                           !page.Contains("internal", StringComparison.Ordinal), "no metadata leak");
        ScenarioJson.Check(page.Contains("<html lang=\"en\">", StringComparison.Ordinal) &&
            page.Contains("Scenario results", StringComparison.Ordinal) &&
            page.Contains("Treasury", StringComparison.Ordinal) &&
            page.Contains("Export all seats to CSV", StringComparison.Ordinal), "English results and metrics");
        // Titles and local replay filenames from older reports remain valid.
        var legacy = ResultsPort.Select("\u5bf9\u7167", sample);
        ScenarioJson.Check(ScenarioJson.GetStrOrNull(legacy, "title") == "\u5bf9\u7167" &&
            ResultsPort.Render(new JsonArray(legacy.DeepClone()), "\u89c2\u6218.html", template).Length > 0, "legacy titles");
        ScenarioJson.Check(ScenarioJson.IsExactInt(selected["change"]!["seat"], out long cs) && cs == 1 &&
                           ScenarioJson.GetStrOrNull(selected["change"] as JsonObject, "metric") == "Money", "change detected");
        var s1Money = selected["data"]!["1"]!["Money"]!.AsArray();
        ScenarioJson.Check(ScenarioJson.IsExactInt(s1Money[0]![0], out long m00) && m00 == 0 - 3 &&
                           ScenarioJson.IsExactInt(s1Money[0]![1], out long m01) && m01 == 0 &&
                           ScenarioJson.IsExactInt(s1Money[1]![0], out long m10) && m10 == 0 &&
                           ScenarioJson.IsExactInt(s1Money[1]![1], out long m11) && m11 == 1, "E1 Money values");
        ExpectFail(() => ResultsPort.Select("</script>", MakeSample()), "script title");
        ExpectFail(() => ResultsPort.Render(new JsonArray(), "../watch.html", template), "path traversal");

        // 2. Bad facts & unmatched starting delta rejection.
        (string Key, JsonNode? Val)[] badRows =
        {
            ("AEnd", 5), ("Seat", false), ("Metric", "Chat"),
            ("AChange", JsonValue.Create(double.NaN)),
            ("AChange", null), ("EndDifference", 0 - 1), ("ChangeDifference", 20)
        };
        foreach (var (key, val) in badRows)
        {
            JsonObject bad = MakeSample();
            bad["Rows"]![0]![key] = val;
            ExpectFail(() => ResultsPort.Select("Comparison", bad), "bad row " + key);
        }
        JsonObject missing = MakeSample();
        missing["Rows"]!.AsArray().RemoveAt(0);
        ExpectFail(() => ResultsPort.Select("Comparison", missing), "missing metric");
        JsonObject noExp = MakeSample();
        noExp["ExpectedOpeningDifferences"] = new JsonArray();
        ExpectFail(() => ResultsPort.Select("Comparison", noExp), "undeclared delta");
        JsonObject badSeat = MakeSample();
        badSeat["Arms"]![0]!["Seats"] = new JsonArray(0, 1);
        ExpectFail(() => ResultsPort.Select("Comparison", badSeat), "mismatched arm seats");
        JsonObject notHeld = MakeSample();
        notHeld["Arms"]![0]!["OpeningHeld"] = false;
        ExpectFail(() => ResultsPort.Select("Comparison", notHeld), "unheld opening");

        // 3. Crossover swap verification & row negative controls.
        var (item, doc) = MakeSwap();
        JsonObject enriched = ResultsPort.AttachCrossover(item, doc, new[] { "X", "Y" });
        ScenarioJson.Check(ScenarioJson.GetStrOrNull(enriched["crossover"]!["0"]!["B"] as JsonObject, "model") == "Y", "swap model Y");
        ScenarioJson.Check(!ResultsPort.Render(new JsonArray(enriched), null, template).Contains("omit raw", StringComparison.Ordinal), "raw omitted");
        foreach (var (k, v) in new (string, JsonNode)[]
        {
            ("StrictPair", false), ("SameInputs", false), ("Interrupted", true),
            ("Mode", "DecisionTrace"), ("ReachedStop", new JsonArray(true, false)), ("Checks", new JsonArray())
        })
        {
            var bad = (JsonObject)doc.DeepClone();
            bad[k] = v;
            ExpectFail(() => ResultsPort.AttachCrossover(item, bad, new[] { "X", "Y" }), "bad doc " + k);
        }
        foreach (var (k, v) in new (string, JsonNode)[]
        {
            ("Calls", false), ("Seat", 0 - 1), ("Arm", "B"), ("AppliedOrders", 2),
            ("Model", "Y"), ("Model", "secret"), ("P95Ms", 0 - 1), ("Status", "PausedForPlayerInput"),
            ("ConfirmedOrders", new JsonObject { ["user text"] = 1 }),
            ("ConfirmedOrders", new JsonObject { ["api_key"] = 1 })
        })
        {
            var bad = (JsonObject)doc.DeepClone();
            bad["Rows"]![0]![k] = v;
            ExpectFail(() => ResultsPort.AttachCrossover(item, bad, new[] { "X", "Y" }), "bad row " + k);
        }
        var badBefore = (JsonObject)doc.DeepClone();
        badBefore["Rows"]![0]!["Before"]!["Money"] = 5;
        ExpectFail(() => ResultsPort.AttachCrossover(item, badBefore, new[] { "X", "Y" }), "tampered Before.Money");

        // 4. K=3 multi-arm select & R27 palette / csvCell template checks.
        var rows3 = new JsonArray();
        for (int seat = 0; seat < 3; seat++)
            foreach (string k in ResultsPort.Metrics.Keys)
                rows3.Add(new JsonObject { ["Seat"] = seat, ["Metric"] = k, ["AStart"] = 10, ["AEnd"] = 12, ["AChange"] = 2, ["BStart"] = 10, ["BEnd"] = 15, ["BChange"] = 5, ["CStart"] = 10, ["CEnd"] = 9, ["CChange"] = 0 - 1 });
        JsonObject Arm3() => new() { ["Source"] = "Player", ["Start"] = 300, ["End"] = 302, ["OpeningHeld"] = true, ["Manual"] = true, ["Seats"] = new JsonArray(0, 1, 2), ["Flags"] = ZeroFlags(), ["Fingerprint"] = "internal" };
        JsonObject item3 = ResultsPort.Select("Three runs", new JsonObject { ["Scope"] = "operator", ["Schema"] = 1, ["Arms"] = new JsonArray(Arm3(), Arm3(), Arm3()), ["Rows"] = rows3, ["ExpectedOpeningDifferences"] = new JsonArray() });
        string html3 = ResultsPort.Render(new JsonArray(item3), null, template);
        ScenarioJson.Check(html3.Contains("String.fromCharCode(65+i)", StringComparison.Ordinal) &&
                           html3.Contains("const csvCell=", StringComparison.Ordinal) &&
                           html3.Contains(@"if(/^[=+\-@\t\r]/.test(s))s=""'""+s;", StringComparison.Ordinal) &&
                           html3.Contains("armCls=i=>String.fromCharCode(65+(i%12))", StringComparison.Ordinal), "K>=3 script, csvCell formula guard & armCls");
        foreach (char letter in "GHIJKL")
            ScenarioJson.Check(html3.Contains($".{letter}{{color:var(--{char.ToLowerInvariant(letter)})}}", StringComparison.Ordinal), "palette " + letter);
        CheckMeasurements(item3);
        Console.WriteLine("SbTestResultsPort self-test: 5/5 passed");
        return 0;
    }

    private static void CheckMeasurements(JsonObject threeArms)
    {
        static JsonObject Export(JsonObject item)
        {
            string payload = ResultsPort.Render(new JsonArray(item.DeepClone()), null, "<!-- REPORT -->");
            return JsonNode.Parse(payload)!["items"]![0]!.AsObject();
        }

        static void Verify(JsonObject item, string cells)
        {
            var expected = JsonNode.Parse(cells);
            ScenarioJson.Check(ScenarioJson.SameJson(item["deltas"]!["0"]!["Money"], expected), "selected changes");
            var legacy = item.DeepClone().AsObject();
            legacy.Remove("deltas");
            var rendered = Export(legacy);
            ScenarioJson.Check(!legacy.ContainsKey("deltas") &&
                ScenarioJson.SameJson(rendered["deltas"]!["0"]!["Money"], expected) &&
                ScenarioJson.SameJson(rendered["data"], item["data"]), "rebuild from unchanged legacy pairs");
            legacy["deltas"] = "untrusted";
            ScenarioJson.Check(ScenarioJson.SameJson(Export(legacy)["deltas"]!["0"]!["Money"], expected),
                "stale display cells ignored");
        }

        Verify(threeArms, """["2","5","-1"]""");
        var doc = MakeSample();
        var row = doc["Rows"]![0]!.AsObject();
        row["AStart"] = 0.1; row["AEnd"] = 0.3; row["AChange"] = 0.2;
        row["BStart"] = 0.1; row["BEnd"] = 0.30001; row["BChange"] = 0.20001;
        row["EndDifference"] = 0.00001; row["ChangeDifference"] = 0.00001;
        Verify(ResultsPort.Select("Precision", doc), """["0.2","0.20001","0.00001","0.00001"]""");

        row["AEnd"] = 0.1; row["AChange"] = 0;
        row["BEnd"] = 0.0999999; row["BChange"] = -0.0000001;
        row["EndDifference"] = -0.0000001; row["ChangeDifference"] = -0.0000001;
        Verify(ResultsPort.Select("Decrease", doc), """["0","-0.0000001","-0.0000001","-0.0000001"]""");
        foreach (string key in new[] { "BChange", "EndDifference", "ChangeDifference" })
        {
            var wrong = doc.DeepClone().AsObject();
            wrong["Rows"]![0]![key] = 0;
            ExpectFail(() => ResultsPort.Select("Rounded", wrong), "sub-tolerance zero " + key);
        }

        doc["ExpectedOpeningDifferences"]!.AsArray().Add("E0.MoneyStock");
        row["BStart"] = 0.2; row["BEnd"] = 0.4; row["BChange"] = 0.2;
        row["AEnd"] = 0.3; row["AChange"] = 0.2;
        row["EndDifference"] = 0.1; row["ChangeDifference"] = 0;
        Verify(ResultsPort.Select("Equal changes", doc), """["0.2","0.2","0.1","0"]""");
        row["ChangeDifference"] = (0.4 - 0.2) - (0.3 - 0.1);
        Verify(ResultsPort.Select("Legacy subtraction", doc), """["0.2","0.2","0.1","0"]""");

        row["BEnd"] = null; row["BChange"] = null;
        row["EndDifference"] = null; row["ChangeDifference"] = null;
        var partial = ResultsPort.Select("Missing reading", doc);
        Verify(partial, """["0.2",null,null,null]""");
        foreach (string key in new[] { "BEnd", "BChange", "EndDifference", "ChangeDifference" })
        {
            var missing = doc.DeepClone().AsObject();
            missing["Rows"]![0]!.AsObject().Remove(key);
            ExpectFail(() => ResultsPort.Select("Missing key", missing), "absent key " + key);
        }
        var bad = partial.DeepClone().AsObject();
        var pair = bad["data"]!["0"]!["Money"]![1]!.AsArray();
        pair[1] = "0";
        ExpectFail(() => Export(bad), "string endpoint");
        pair[0] = 0; pair[1] = 1e-40;
        ExpectFail(() => Export(bad), "decimal underflow");
        pair.RemoveAt(1);
        ExpectFail(() => Export(bad), "absent endpoint");
        bad.Remove("data");
        ExpectFail(() => Export(bad), "absent readings");
    }

    private static JsonObject ZeroFlags()
    {
        var f = new JsonObject();
        foreach (string k in Flags) f[k] = 0;
        return f;
    }

    internal static JsonObject MakeSample()
    {
        var rows = new JsonArray();
        for (int seat = 0; seat < 2; seat++)
            foreach (string k in ResultsPort.Metrics.Keys)
            {
                int a = (k == "Money" && seat == 1) ? (0 - 3) : 0;
                rows.Add(new JsonObject { ["Seat"] = seat, ["Metric"] = k, ["AStart"] = a, ["AEnd"] = 0, ["AChange"] = -a, ["BStart"] = 0, ["BEnd"] = 1, ["BChange"] = 1, ["EndDifference"] = 1, ["ChangeDifference"] = 1 + a });
            }
        JsonObject Arm() => new() { ["Source"] = "Player", ["Start"] = 300, ["End"] = 302, ["OpeningHeld"] = true, ["Manual"] = true, ["Seats"] = new JsonArray(1), ["Flags"] = ZeroFlags(), ["Fingerprint"] = "internal" };
        return new JsonObject { ["Scope"] = "operator", ["Schema"] = 1, ["Arms"] = new JsonArray(Arm(), Arm()), ["Rows"] = rows, ["ExpectedOpeningDifferences"] = new JsonArray("E1.MoneyStock") };
    }

    private static (JsonObject Item, JsonObject Doc) MakeSwap()
    {
        JsonObject s = MakeSample();
        s["ExpectedOpeningDifferences"] = new JsonArray();
        foreach (JsonObject r in s["Rows"]!.AsArray().OfType<JsonObject>()) { r["AStart"] = 0; r["AChange"] = 0; r["ChangeDifference"] = 1; }
        foreach (JsonObject a in s["Arms"]!.AsArray().OfType<JsonObject>()) a["Seats"] = new JsonArray(0, 1);
        JsonObject item = ResultsPort.Select("Seat swap", s);
        var docRows = new JsonArray();
        for (int i = 0; i < 2; i++)
            for (int j = 0; j < 2; j++)
            {
                var before = new JsonObject(); var after = new JsonObject();
                foreach (var kv in item["data"]![i.ToString()]!.AsObject())
                {
                    before[kv.Key] = ScenarioJson.CloneOrNull(kv.Value![j]![0]);
                    after[kv.Key] = ScenarioJson.CloneOrNull(kv.Value![j]![1]);
                }
                docRows.Add(new JsonObject
                {
                    ["Arm"] = ResultsPort.ArmLabels[j].ToString(), ["Seat"] = i, ["Status"] = "Completed",
                    ["Model"] = ((i ^ j) == 0 ? "X" : "Y"), ["Before"] = before, ["After"] = after,
                    ["Calls"] = 3, ["Tools"] = 7, ["Failures"] = 0, ["AppliedOrders"] = 1, ["PendingOrders"] = 0,
                    ["RejectedOrders"] = 0, ["DegradedGate"] = 0, ["TacticalReplyCalls"] = 0, ["Retries"] = 0,
                    ["MedianMs"] = 2, ["P95Ms"] = 6, ["ConfirmedOrders"] = new JsonObject { ["move_army"] = 1 },
                    ["OpeningText"] = "omit raw data", ["Untrusted"] = "omit raw fields"
                });
            }
        var doc = new JsonObject
        {
            ["Schema"] = 2, ["Scope"] = "operator", ["Mode"] = "SeatCrossover", ["StrictPair"] = true,
            ["SameInputs"] = true, ["SameBuild"] = true, ["Interrupted"] = false,
            ["ReachedStop"] = new JsonArray(true, true), ["Turn"] = 300, ["StopTurn"] = 302,
            ["Checks"] = new JsonArray(new JsonObject { ["Seat"] = 0, ["SamePrompt"] = true, ["SameTools"] = true }, new JsonObject { ["Seat"] = 1, ["SamePrompt"] = true, ["SameTools"] = true }),
            ["Rows"] = docRows
        };
        return (item, doc);
    }

    private static void ExpectFail(Action act, string why)
    {
        bool bad = false;
        try { act(); } catch (InvalidDataException) { bad = true; }
        ScenarioJson.Check(bad, "expected rejection: " + why);
    }
}
