using System.IO.Compression;
using System.Text.Json.Nodes;

namespace HumankindArena.ScenarioBank;

/// <summary>
/// C# port of tools/ScenarioBank/test_lab.py (Part 2: outcomes, review_pair,
/// calibrate/studio production port tests, drift rejection, catalog, XSS escaping, debt filter).
/// Retargeted directly onto CalibratePort and StudioPort with zero local clones remaining.
/// </summary>
public static partial class SbTestLabPort
{
    private static string MkSub(string parent, string name)
    {
        string dir = Path.Combine(parent, name);
        Directory.CreateDirectory(dir);
        return dir;
    }

    private static void RunPart2Suites(string root, string release, string save, string sha, string repoRoot)
    {
        // 6. Retry requires unbound matching failed start.
        var plan = new JsonObject { ["SourceTitle"] = "solo", ["SourceSha256"] = sha, ["SourceTurn"] = 300, ["TargetTurn"] = 300, ["SeatCount"] = 4 };
        var fail = new JsonObject
        {
            ["Schema"] = 2, ["Plan"] = plan.DeepClone(), ["PreparationId"] = new string('a', 32),
            ["ConditionsMet"] = false, ["ModelCalls"] = 0, ["FailedStage"] = "NativeOrBeforeHandoff",
            ["Seats"] = new JsonArray(), ["Failures"] = new JsonArray("NativeStartAborted")
        };
        var session = new JsonObject
        {
            ["AbortedPreparationId"] = new string('a', 32), ["PreparationId"] = "", ["PreparationState"] = "Shutdown",
            ["LastSessionAction"] = "LoadSaveFailed", ["RuntimeState"] = "RuntimeState_OutGame",
            ["LoadingScreenVisible"] = false, ["SandboxStarted"] = false
        };
        var state = new JsonObject
        {
            ["Session"] = session, ["PluginVersion"] = release, ["IsInGame"] = false,
            ["CanQuitFromMenu"] = true, ["TurnBarrier"] = new JsonObject { ["BarrierEnabled"] = false }
        };
        ScenarioJson.Check(CalibratePort.SameFailedStart(fail, state, plan, release), "valid failed start matches");
        foreach (var (k, v) in new (string, JsonNode)[] { ("LoadingScreenVisible", true), ("SandboxStarted", true), ("AbortedPreparationId", new string('b', 32)), ("PreparationId", new string('a', 32)), ("PreparationId", new JsonArray("active")), ("PreparationState", "Held"), ("LastSessionAction", "None") })
        {
            var st = (JsonObject)state.DeepClone();
            st["Session"]![k] = v.DeepClone();
            ScenarioJson.Check(!CalibratePort.SameFailedStart(fail, st, plan, release), "failed start rejects session." + k);
        }
        var badSeats = (JsonObject)fail.DeepClone();
        badSeats["Seats"] = true;
        ScenarioJson.Check(!CalibratePort.SameFailedStart(badSeats, state, plan, release), "failed start rejects truthy non-array Seats");
        var planWithStocks = (JsonObject)plan.DeepClone();
        planWithStocks["Stocks"] = new JsonArray(new JsonObject { ["Seat"] = 2, ["Money"] = 5 });
        ScenarioJson.Check(!CalibratePort.SameFailedStart(fail, state, planWithStocks, release), "failed start rejects Stocks");

        // 7. Unrelated openings and partial results stay held.
        var rec = new JsonObject { ["GameId"] = "g", ["LoadId"] = "my-load", ["PreparationId"] = new string('a', 32) };
        var live = new JsonObject
        {
            ["IsInGame"] = true, ["Turn"] = 300, ["GameId"] = "g", ["LoadId"] = "my-load",
            ["Spectator"] = new JsonObject { ["AllAiAutoPlay"] = true },
            ["Session"] = new JsonObject { ["PreparationState"] = "Held", ["PreparationId"] = new string('a', 32), ["PreparationResultHeld"] = false, ["PreparationStopTurn"] = unchecked(-1) }
        };
        CalibratePort.CheckHeld(live, rec, 300);
        live["Turn"] = 302;
        ExpectFail<InvalidOperationException>(() => CalibratePort.CheckHeld(live, rec, 302, result: true), "unheld result rejected");
        live["Session"]!["PreparationStopTurn"] = 302;
        live["Session"]!["PreparationResultHeld"] = true;
        CalibratePort.CheckHeld(live, rec, 302, result: true);
        live["Session"]!["PreparationId"] = new string('b', 32);
        ExpectFail<InvalidOperationException>(() => CalibratePort.CheckHeld(live, rec, 302, result: true), "wrong prep id rejected");

        // 8. Private env strips credentials (preserving mixed case) + official flash profile check.
        var dirty = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["PATH"] = "/usr/bin", ["foo"] = "1", ["FOO"] = "2", ["DEEPSEEK_API_KEY"] = "test", ["OPENAI_API_KEY"] = "test",
            ["HUMANKIND_ARENA_API_KEY"] = "test", ["ARENA_XS_API_KEY"] = "test", ["deepseek_api_key"] = "test"
        };
        var clean = CalibratePort.PrivateEnv(dirty);
        ScenarioJson.Check(clean.Count == 3 && clean.ContainsKey("PATH") && clean["foo"] == "1" && clean["FOO"] == "2", "private env stripped credentials preserving case");
        JsonObject flash = RunPairPort.FlashProfile(repoRoot);
        JsonObject defProf = ScenarioJson.GetObj(flash, "DefaultModelProfile")!;
        ScenarioJson.Check(ScenarioJson.IsExactInt(defProf["MaxOutputTokens"], out long mot) && mot == 393216 &&
            ScenarioJson.GetStrOrNull(defProf, "ReasoningEffort") == "max", "flash profile max/393216");

        // 9. Outcomes VerifyNotes & Contrast.
        var r = new JsonObject { ["Id"] = "x", ["GameId"] = "game", ["LoadId"] = "held", ["Turn"] = 300, ["StopTurn"] = 302, ["SandboxFrame"] = 12, ["FingerprintVersion"] = BankPort.FingerprintVersion, ["Fingerprint"] = new string('E', 64) };
        var end = new JsonObject { ["Schema"] = 1, ["Mode"] = "PlayerResult", ["PreparationId"] = "x", ["GameId"] = "game", ["LoadId"] = "held", ["Turn"] = 302, ["StartTurn"] = 300, ["StopTurn"] = 302, ["SandboxFrame"] = 14, ["FingerprintVersion"] = BankPort.FingerprintVersion, ["OpeningDigest"] = new string('E', 64), ["ObservedDigest"] = new string('B', 64), ["NumberOfMajorEmpires"] = 4, ["AllSeatsHeld"] = true, ["CurrentSandboxState"] = "SandboxState_TurnMain" };
        OutcomesPort.VerifyNotes(end, r, 4, true);
        var oldR = (JsonObject)r.DeepClone(); oldR["FingerprintVersion"] = 13;
        var oldEnd = (JsonObject)end.DeepClone(); oldEnd["FingerprintVersion"] = 13;
        OutcomesPort.VerifyNotes(oldEnd, oldR, 4, true);
        ExpectFail<InvalidDataException>(() => OutcomesPort.VerifyNotes(end, oldR, 4, true), "fpv 14 vs 13");
        ExpectFail<InvalidDataException>(() => OutcomesPort.VerifyNotes(oldEnd, r, 4, true), "fpv 13 vs 14");

        var oa = new JsonObject { ["Version"] = BankPort.FingerprintVersion, ["Source"] = "Player", ["Start"] = 300, ["End"] = 302, ["Game"] = "g", ["Load"] = "a", ["ID"] = "a", ["Seats"] = new JsonArray(1), ["Manual"] = true, ["Fingerprint"] = new string('A', 64), ["Before"] = new JsonObject { ["1"] = new JsonObject { ["Money"] = 15, ["Cities"] = 2 } }, ["After"] = new JsonObject { ["1"] = new JsonObject { ["Money"] = 16, ["Cities"] = 3 } } };
        var ob = (JsonObject)oa.DeepClone(); ob["Load"] = "b"; ob["ID"] = "b"; ob["After"] = new JsonObject { ["1"] = new JsonObject { ["Money"] = 12, ["Cities"] = null } };
        JsonArray contrastRows = ScenarioJson.GetArr(OutcomesPort.Contrast(oa, ob), "Rows")!;
        ScenarioJson.Check(ScenarioJson.IsNumber(contrastRows[0]!["ChangeDifference"], out double cd) && cd == -4d && contrastRows[1]!["ChangeDifference"] == null, "outcome contrast delta");
        ScenarioJson.Check(SeatOptionsPort.Stock(new JsonObject { ["MoneyStock"] = -27803.3242, ["MoneyStockExact"] = -27803.324 }, "Money") == -27803.324d, "exact negative money stock");

        // 10. Exploration DescribePair does not certify design.
        string sExp = MkSub(root, "exp");
        string expSave = StubSave(sExp, 300, "solo");
        string expSha = BankPort.ArchiveInfo(expSave).Sha256Lower;
        string ca = Capture(sExp, release, expSha, "a");
        string cb = Capture(sExp, release, expSha, "b", 22);
        JsonObject summary = RunPairPort.DescribePair(ca, cb, "BA", repoRoot);
        ScenarioJson.Check(ScenarioJson.GetStrOrNull(summary["Differences"]![0] as JsonObject, "Path") == "E1.MoneyStock" &&
            ScenarioJson.GetStrOrNull(summary, "ExecutionOrder") == "BA" && !ScenarioJson.GetBoolOrFalse(summary, "Played") &&
            !summary.ContainsKey("WithinDesign") && !summary.ContainsKey("Plans"), "DescribePair exploratory only");
        ExpectFail<InvalidDataException>(() => RunPairPort.DescribePair(ca, ca, "AB", repoRoot), "identical pair rejected");
        ExpectFail<InvalidDataException>(() => RunPairPort.DescribePair(ca, cb, "AA", repoRoot), "AA order rejected");

        // 11. ReviewPair render/criteria/pin/verify.
        string html = ReviewPairPort.Render(ca, cb, repoRoot);
        ScenarioJson.Check(html.Contains("connect-src 'none'", StringComparison.Ordinal) && !html.Contains("solo.ctr", StringComparison.Ordinal) && !html.Contains("PreparationId", StringComparison.Ordinal), "review html CSP & redaction");
        string marker = "<script id=\"input\" type=\"application/json\">";
        int start = html.IndexOf(marker, StringComparison.Ordinal) + marker.Length;
        int stop = html.IndexOf("</script>", start, StringComparison.Ordinal);
        JsonObject payload = ScenarioJson.ReadStrictObjectFromBytes(ScenarioJson.Utf8NoBom.GetBytes(html.Substring(start, stop - start)));
        ScenarioJson.Check(ScenarioJson.GetStrOrNull(payload["rows"]![0] as JsonObject, "delta") == "+7", "review delta +7");
        JsonObject design = (JsonObject)payload["design"]!;
        ExpectFail<InvalidDataException>(() => ReviewPairPort.Criteria(design), "unreviewed rejected");
        var review = (JsonObject)design.DeepClone(); review["Reviewed"] = true;
        ScenarioJson.Check(ReviewPairPort.Criteria(review).SequenceEqual(new[] { "E1.MoneyStock" }), "criteria matches");
        var plans = new Dictionary<string, JsonObject> { ["A"] = (JsonObject)ScenarioJson.ReadStrictObject(ca)["Plan"]!.DeepClone(), ["B"] = (JsonObject)ScenarioJson.ReadStrictObject(cb)["Plan"]!.DeepClone() };
        ScenarioJson.Check(ScenarioJson.GetStrOrNull(ReviewPairPort.Pin(plans, review)["B"], "ExpectedFingerprint") == new string('B', 64), "pin binds B fp");
        ReviewPairPort.Verify(ca, cb, review, repoRoot);
        ExpectFail<InvalidDataException>(() => ReviewPairPort.Verify(cb, ca, review, repoRoot), "swapped review verify fails");
        ExpectFail<InvalidDataException>(() => ReviewPairPort.Verify(ca, Capture(sExp, release, expSha, "c", 19), review, repoRoot), "changed arm verify fails");

        // 12. Reject drift, matching replication, changed bytes.
        ExpectFail<InvalidDataException>(() => PairPort.CreatePair(ca, ca, Path.Combine(sExp, "bad1"), Array.Empty<string>(), repoRoot), "duplicate arm create");
        ExpectFail<InvalidDataException>(() => PairPort.CreatePair(ca, cb, Path.Combine(sExp, "bad2"), new[] { "E0.MoneyStock" }, repoRoot), "wrong field create");
        ScenarioJson.Check(!Directory.Exists(Path.Combine(sExp, "bad2")), "no partial dir left");
        string cbSame = Capture(sExp, release, expSha, "d", 15);
        JsonObject rep = PairPort.CreatePair(ca, cbSame, Path.Combine(sExp, "same"), Array.Empty<string>(), repoRoot);
        ScenarioJson.Check(ScenarioJson.GetBoolOrFalse(rep, "FingerprintMatched"), "matching replication");
        using (var fs = new FileStream(expSave, FileMode.Open, FileAccess.ReadWrite))
        using (var zip = new ZipArchive(fs, ZipArchiveMode.Update))
            using (Stream es = zip.CreateEntry("extra.dat").Open()) es.Write(ScenarioJson.Utf8NoBom.GetBytes("another game"));
        ExpectFail<InvalidDataException>(() => PairPort.CreatePair(ca, cb, Path.Combine(sExp, "bad3"), new[] { "E1.MoneyStock" }, repoRoot), "changed save bytes rejected");

        // 13. Catalog & turns & wrong renamed save & offline editor XSS & scope diff & debt filter.
        string catDir = MkSub(root, "cat");
        string catSave = StubSave(catDir, 300, "solo");
        string catSha = BankPort.ArchiveInfo(catSave).Sha256Lower;
        StubSave(catDir, 300, "another");
        ExpectFail<InvalidDataException>(() => CalibratePort.Inventory(catDir, "", new HashSet<int> { 300 }), "mixed branch inventory rejected");
        ScenarioJson.Check(CalibratePort.Inventory(catDir, "solo", new HashSet<int> { 300 })[300].Sha256Lower == catSha, "prefixed inventory matches");
        ScenarioJson.Check(CalibratePort.ParseTurns("8,11-13,12").SetEquals(new[] { 8, 11, 12, 13 }), "turns parser");
        ScenarioJson.Check(CalibratePort.ParseTurns("2147483647").SetEquals(new[] { int.MaxValue }), "ParseTurns int.MaxValue terminates");
        foreach (string badT in new[] { "0", "2-1", "3.5", "-1", "1,,2", "2-999999" })
            ExpectFail<InvalidDataException>(() => CalibratePort.ParseTurns(badT), "bad turns " + badT);

        string renamed = Path.Combine(catDir, "renamed.ctr");
        File.Move(catSave, renamed);
        ExpectFail<InvalidDataException>(() => BankPort.ArchiveInfo(renamed), "renamed save rejected");

        string rawXss = "</script><iframe src='remote'>";
        string page = StudioPort.CompilePage(new JsonObject { ["rows"] = new JsonArray(new JsonObject { ["SourceTitle"] = rawXss }), ["resources"] = new JsonObject(), ["presets"] = new JsonArray() }, Path.Combine(repoRoot, "tools", "ScenarioBank"));
        ScenarioJson.Check(!page.Contains(rawXss, StringComparison.Ordinal) && page.Contains("connect-src 'none'", StringComparison.Ordinal), "editor XSS escaped + CSP");
        string stDir = MkSub(root, "studio_cat");
        string stSave = StubSave(stDir, 300, "solo");
        string stSha = BankPort.ArchiveInfo(stSave).Sha256Lower;
        string stIdx = Path.Combine(stDir, "index.json");
        ScenarioJson.WriteJsonNew(stIdx, new JsonObject
        {
            ["Schema"] = 1, ["Scope"] = "operator", ["ResourceLabels"] = new JsonObject(),
            ["Rows"] = new JsonArray(new JsonObject { ["SourceTitle"] = "solo", ["SourceTurn"] = 300, ["SourceFile"] = "solo.ctr", ["SourceSha256"] = stSha, ["Verified"] = true, ["Fingerprint"] = new string('C', 64), ["Seats"] = new JsonArray(new JsonObject { ["Seat"] = 0, ["Era"] = 1 }) })
        });
        ScenarioJson.Check(ScenarioJson.GetStrOrNull(StudioPort.Prepare(stIdx), "seriesKey")?.Length == 24, "StudioPort.Prepare seriesKey");

        string sScope = MkSub(root, "scope");
        string scopeSave = StubSave(sScope, 300, "solo");
        string scopeSha = BankPort.ArchiveInfo(scopeSave).Sha256Lower;
        JsonObject sa = ComparePort.Load(Capture(sScope, release, scopeSha, "a"));
        JsonObject sb = ComparePort.Load(Capture(sScope, release, scopeSha, "b", 9));
        sb["Seats"]![0]!["MapDigest"] = new string('C', 64);
        var scopeRes = ComparePort.Compare(sa, sb, new[] { "E1.MoneyStock" }, sameSource: true);
        ScenarioJson.Check(!scopeRes.WithinDesign && scopeRes.UnexpectedChanges.SequenceEqual(new[] { "E0.MapDigest" }), "unexpected MapDigest flagged");

        var debtDemand = new JsonObject { ["TargetEmpireIndex"] = 2, ["InitiatorEmpireIndex"] = 1, ["TargetGainType"] = "Money", ["Status"] = "Valid", ["MoneyValue"] = 1500, ["GrievanceCount"] = 2 };
        var debtAct = new JsonObject { ["Action"] = "AcceptDemands", ["IsAvailable"] = true, ["CanAfford"] = true, ["FailureFlags"] = "None" };
        var debtView = new JsonObject
        {
            ["Meta"] = new JsonObject { ["EmpireIndex"] = 2 },
            ["Economy"] = new JsonObject { ["MoneyStock"] = 1117.4 },
            ["Diplomacy"] = new JsonObject
            {
                ["Demands"] = new JsonArray(debtDemand.DeepClone(), new JsonObject { ["TargetEmpireIndex"] = 0, ["InitiatorEmpireIndex"] = 1, ["TargetGainType"] = "Money", ["Status"] = "Valid", ["MoneyValue"] = 1500, ["GrievanceCount"] = 2 }),
                ["MajorRelations"] = new JsonArray(new JsonObject { ["OtherEmpireIndex"] = 1, ["IsAtWar"] = false, ["AvailableActions"] = new JsonArray(debtAct) })
            }
        };
        JsonArray debt = SeatOptionsPort.DebtDecisions(debtView);
        ScenarioJson.Check(debt.Count == 1 && ScenarioJson.IsExactInt(debt[0]![1], out long dAmt) && dAmt == 3000 &&
            ScenarioJson.IsNumber(debt[0]![2], out double dBal) && Math.Abs(dBal - (-1882.6)) < 1e-6, "debt sums only this seat");
        debtAct["IsAvailable"] = false;
        ScenarioJson.Check(SeatOptionsPort.DebtDecisions(debtView).Count == 0, "unavailable AcceptDemands returns empty");
        _ = save;
        _ = sha;
    }
}
