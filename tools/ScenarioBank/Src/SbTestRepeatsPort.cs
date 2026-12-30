using System.Text.Json.Nodes;

namespace HumankindArena.ScenarioBank;

/// <summary>
/// C# port of tools/ScenarioBank/test_repeats.py (per-load refusal counting, ineligible setups,
/// mismatched source/instance rejection, and camera-anchored reference selection).
/// </summary>
public static class SbTestRepeatsPort
{
    public static int RunSelfTest(string repoRoot)
    {
        // 1. Refusal counted per load and attached cleanly by StudioPort.AttachRepeats.
        RepeatsPort.RepeatRow row = RepeatsPort.Summarize(Fixture("a"), new[] { Fixture("b", army: true, rejected: true), Fixture("c") });
        ScenarioJson.Check(row.Loads == 3 && row.Equal == 2 && row.Blocked == 1 && row.Variants == 2, "refusal counts");
        ScenarioJson.Check(row.ChangeAreas.Contains("E1 Map") && row.ChangeAreas.Contains("E0 Visible foreign armies"), "change areas");
        var rowObj = new JsonObject
        {
            ["Turn"] = row.Turn, ["SourceSha256"] = row.SourceSha256, ["Fingerprint"] = row.Fingerprint,
            ["Loads"] = row.Loads, ["Equal"] = row.Equal, ["Variants"] = row.Variants, ["Blocked"] = row.Blocked,
            ["ChangeAreas"] = new JsonArray(row.ChangeAreas.Select(s => (JsonNode)JsonValue.Create(s)!).ToArray())
        };
        string serialized = rowObj.ToJsonString();
        ScenarioJson.Check(!serialized.Contains("ArmyGuid", StringComparison.Ordinal) && !serialized.Contains("LoadId", StringComparison.Ordinal), "no secret IDs");

        var studioRows = new JsonArray(new JsonObject { ["SourceTurn"] = 237, ["Fingerprint"] = new string('B', 64), ["SourceSha256"] = new string('a', 64) });
        var repDoc = new JsonObject { ["Scope"] = "operator", ["FingerprintVersion"] = BankPort.FingerprintVersion, ["Rows"] = new JsonArray(rowObj.DeepClone()) };
        StudioPort.AttachRepeats(studioRows, repDoc);
        ScenarioJson.Check(ScenarioJson.IsExactInt(studioRows[0]!["Replication"]!["Loads"], out long ld) && ld == 3, "StudioPort attaches repeats");
        var legacyDoc = (JsonObject)repDoc.DeepClone();
        legacyDoc["Rows"]![0]!["ChangeAreas"] = new JsonArray("E1 \u5730\u56fe", "E0 \u53ef\u89c1\u7684\u5176\u4ed6\u519b\u961f");
        StudioPort.AttachRepeats(studioRows, legacyDoc);
        var displayed = studioRows[0]!["Replication"]!["ChangeAreas"]!.AsArray();
        ScenarioJson.Check(displayed.Count == 2 && displayed[0]!.GetValue<string>() == "E1 Map" &&
            displayed[1]!.GetValue<string>() == "E0 Visible foreign armies" &&
            legacyDoc["Rows"]![0]!["ChangeAreas"]![0]!.GetValue<string>() == "E1 \u5730\u56fe", "legacy areas, original unchanged");
        foreach (string invalid in new[] { "E1 Map ", "E11 Map", "E1 Unlisted", "E1 Map\n", "E1 <unsafe>" })
        {
            legacyDoc["Rows"]![0]!["ChangeAreas"] = new JsonArray(invalid);
            bool refused = false;
            try { StudioPort.AttachRepeats(studioRows, legacyDoc); } catch (InvalidDataException) { refused = true; }
            ScenarioJson.Check(refused, "invalid area rejected");
        }
        studioRows[0]!["SourceSha256"] = new string('b', 64);
        bool shaRejected = false;
        try { StudioPort.AttachRepeats(studioRows, repDoc); } catch (InvalidDataException) { shaRejected = true; }
        ScenarioJson.Check(shaRejected, "StudioPort rejects SHA drift");

        // 2. Different source instances, ineligible setup flags, and unsupported reports.
        JsonObject a = Fixture("a");
        foreach (string field in RepeatsPort.SetupFields)
        {
            JsonObject r = Fixture("b");
            r["Plan"]![field] = true;
            ScenarioJson.Check(!RepeatsPort.Eligible(r), "setup field ineligible: " + field);
        }
        (string Key, JsonNode Val)[] mismatches =
        {
            ("PreparationId", a["PreparationId"]!.DeepClone()),
            ("LoadId", a["LoadId"]!.DeepClone()),
            ("Turn", 345), ("GameId", "another"), ("FingerprintVersion", 1)
        };
        foreach (var (key, val) in mismatches)
        {
            JsonObject b = Fixture("b");
            b[key] = val;
            bool rejected = false;
            try { RepeatsPort.Summarize(a, new[] { b }); } catch (InvalidDataException) { rejected = true; }
            ScenarioJson.Check(rejected, "mismatch rejected: " + key);
        }
        JsonObject badSha = Fixture("b");
        badSha["Plan"]!["SourceSha256"] = new string('f', 64);
        bool badShaRejected = false;
        try { RepeatsPort.Summarize(a, new[] { badSha }); } catch (InvalidDataException) { badShaRejected = true; }
        ScenarioJson.Check(badShaRejected, "mismatch rejected: Plan.SourceSha256");
        JsonObject badFailure = Fixture("b", army: true, rejected: true);
        badFailure["Failures"] = new JsonArray("Turn changed");
        ScenarioJson.Check(!RepeatsPort.Eligible(badFailure), "wrong failure message ineligible");
        JsonObject badAuto = Fixture("b");
        badAuto["Captures"]![2]!["Automatic"] = true;
        ScenarioJson.Check(!RepeatsPort.Eligible(badAuto), "automatic capture ineligible");

        // 3. Camera receipt anchors reference even when other opens agree.
        string tmp = ScenarioJson.CreatePhysicalTempDir("sb_rep_");
        Directory.CreateDirectory(tmp);
        try
        {
            string[] sources = { Path.Combine(tmp, "r0"), Path.Combine(tmp, "r1"), Path.Combine(tmp, "r2") };
            JsonObject baseDoc = Fixture("a");
            JsonObject sample = Fixture("b", army: true);
            JsonObject[] docs = { baseDoc, sample, Fixture("c") };
            for (int i = 0; i < 3; i++)
            {
                string sub = Path.Combine(sources[i], "turns", "turn_0237");
                Directory.CreateDirectory(sub);
                ScenarioJson.WriteJsonNew(Path.Combine(sub, "operator.json"), docs[i]);
            }
            var camNote = (JsonObject)sample.DeepClone();
            camNote["SourceSha256"] = sample["Plan"]!["SourceSha256"]!.DeepClone();
            camNote["NumberOfMajorEmpires"] = 2;
            camNote["SandboxFrame"] = 301;
            string camDir = Path.Combine(tmp, "camera");
            string camSub = Path.Combine(camDir, "turn_0237");
            Directory.CreateDirectory(camSub);
            ScenarioJson.WriteJsonNew(Path.Combine(camSub, "opening.json"), camNote);

            RepeatsPort.RepeatReport analyzed = RepeatsPort.Analyze(sources[0], new[] { sources[1], sources[2] }, Array.Empty<string>(), 237, 237, camDir, requireRepeat: true);
            ScenarioJson.Check(analyzed.Rows.Count == 1 && analyzed.Rows[0].Equal == 1 &&
                               analyzed.Rows[0].Fingerprint == ScenarioJson.GetStrOrNull(sample, "Fingerprint"),
                "camera anchors repeat reference");
            bool singleRejected = false;
            try { RepeatsPort.Analyze(sources[0], Array.Empty<string>(), Array.Empty<string>(), 237, 237, camDir); }
            catch (InvalidDataException) { singleRejected = true; }
            ScenarioJson.Check(singleRejected, "single load without repeat rejected");
            Console.WriteLine("SbTestRepeatsPort self-test: 3/3 passed");
            return 0;
        }
        finally { if (Directory.Exists(tmp)) Directory.Delete(tmp, recursive: true); }
    }

    private static JsonObject Fixture(string key, bool army = false, bool rejected = false)
    {
        char ch = key[0];
        string digest = new string(army ? 'A' : 'B', 64);
        var spec = new JsonObject
        {
            ["SourceTitle"] = "isolated", ["SourceSha256"] = new string('a', 64),
            ["SeatCount"] = 2, ["SourceTurn"] = 237, ["TargetTurn"] = 237
        };
        if (rejected) spec["ExpectedFingerprint"] = new string('F', 64);
        var seats = new JsonArray();
        for (int i = 0; i < 2; i++)
        {
            seats.Add(new JsonObject
            {
                ["Seat"] = i, ["Turn"] = 237,
                ["Decisions"] = new JsonObject { ["OtherArmies"] = army ? new JsonArray(55) : new JsonArray() },
                ["MapDigest"] = digest
            });
        }
        return new JsonObject
        {
            ["Schema"] = 2, ["FingerprintVersion"] = BankPort.FingerprintVersion,
            ["PreparationId"] = new string(ch, 32), ["LoadId"] = new string(ch, 32),
            ["GameId"] = "one", ["Turn"] = 237, ["Plan"] = spec,
            ["ConditionsMet"] = !rejected,
            ["Failures"] = rejected ? new JsonArray(RepeatsPort.Rejected[0]) : new JsonArray(),
            ["StartFrame"] = 300, ["EndFrame"] = 300, ["Fingerprint"] = digest, ["Seats"] = seats,
            ["Captures"] = new JsonArray(
                new JsonObject { ["SandboxFrame"] = 300, ["Fingerprint"] = digest, ["Automatic"] = false },
                new JsonObject { ["SandboxFrame"] = 300, ["Fingerprint"] = digest, ["Automatic"] = false },
                new JsonObject { ["SandboxFrame"] = 300, ["Fingerprint"] = digest, ["Automatic"] = false })
        };
    }
}
