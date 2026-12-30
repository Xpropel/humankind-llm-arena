using System.IO.Compression;
using System.Text.Json.Nodes;

namespace HumankindArena.ScenarioBank;

/// <summary>
/// C# port of tools/ScenarioBank/test_readback20.py targeting real production
/// ReadbackPort.{Player,Plan,ConfirmedTrial,Compare,Expected,Question,Targets,Score}
/// and AuditPort.ValidatePlayer. Covers price/ConfirmedTrial, 11 live/FoW mutations,
/// 23 report tamper cases, technology queue source/index checks, signed IDs, and
/// duplicate-key guards.
/// </summary>
public static class SbTestReadback20Port
{
    public static int RunSelfTest(string repoRoot)
    {
        string release = BankPort.ReadReleaseVersion(repoRoot);
        string tmp = ScenarioJson.CreatePhysicalTempDir("sb_rb20_");
        string seatDir = Path.Combine(tmp, "empire_1");
        Directory.CreateDirectory(seatDir);
        try
        {
            string viewFile = Path.Combine(seatDir, "human_view.json.gz");
            JsonObject baseV = Frame(release);
            WriteGz(viewFile, baseV);
            JsonObject basePlan = ReadbackPort.Plan(viewFile, baseV, release, "ledger", resource: "Ore", other: 0, rounds: 6);
            JsonObject left = BuildReport(baseV, basePlan, release, CrossoverPort.DeepModel, new string('1', 32));
            JsonObject right = BuildReport(baseV, basePlan, release, CrossoverPort.QwenModel, new string('2', 32));

            // 1. Price topic + ConfirmedTrial target binding + mutations + zero quote.
            TestPriceAndConfirmedTrial(baseV, basePlan, release);

            // 2. All 11 live/FoW mutations + frame drift + invalid rounds + dup-key gzip Player().
            TestLiveAndFowMutations(tmp, viewFile, baseV, basePlan, release);

            // 3. Complete repeat + 23 tamper cases + preceded + missing usage + dup Summary.
            TestCompareAndTamperCases(tmp, viewFile, baseV, basePlan, left, right, release);

            // 4. Tech queue source validation (incl. 5 negative checks) & signed-ID precision.
            TestTechQueueAndSignedIds(release);

            // 5. Unsealed price clean-panel target check + duplicate-key JSON/JSONL/GZ guards.
            TestUnsealedPriceAndDupGuards(tmp, viewFile, baseV, release);

            Console.WriteLine("SbTestReadback20Port self-test: 5/5 passed");
            return 0;
        }
        finally { if (Directory.Exists(tmp)) Directory.Delete(tmp, recursive: true); }
    }

    private static void TestPriceAndConfirmedTrial(JsonObject baseV, JsonObject basePlan, string release)
    {
        JsonObject vPrice = (JsonObject)baseV.DeepClone();
        var item = new JsonObject
        {
            ["DefinitionName"] = "Repeatable_Food", ["FailureFlags"] = "None", ["FullFailureFlags"] = "None",
            ["IsSharedParticipation"] = false, ["ProviderEmpireIndex"] = 0 - 1, ["IsAvailable"] = true,
            ["IsPositionable"] = false, ["CanAffordMoneyBuyout"] = true,
            ["BuyoutInputs"] = new JsonObject { ["SettlementStatus"] = "City", ["Captured"] = false, ["DefinitionAllowsBuyout"] = true, ["BuyoutWithMoney"] = true, ["InfluenceOnly"] = false, ["MoneyOnly"] = false },
            ["UiBuyoutPrices"] = new JsonObject { ["TotalBuyoutWithMoneyCost"] = 1313 }
        };
        vPrice["Settlements"] = new JsonArray(new JsonObject { ["SettlementGuid"] = 732, ["Status"] = "City", ["AvailableConstructions"] = new JsonArray(item.DeepClone()) });
        JsonObject truth = ReadbackPort.Expected(vPrice, "price", release, project: "Repeatable_Food", city: 732);
        ScenarioJson.Check(ScenarioJson.IsNumber(truth["moneyQuote"], out double mq) && mq == 1313d &&
                           ScenarioJson.IsBool(truth["requiresHex"], out bool rh) && !rh, "price moneyQuote=1313");
        var (task, panels) = ReadbackPort.Question("price", project: "Repeatable_Food", city: 732);
        var targets = ReadbackPort.Targets("price", "Repeatable_Food", 732);
        ScenarioJson.Check(panels.SequenceEqual(new[] { "cities" }) && task.Contains(targets["cities"], StringComparison.Ordinal) &&
                           !task.Contains("1313", StringComparison.Ordinal), "price question hides quote");

        var pricePlan = (JsonObject)basePlan.DeepClone();
        pricePlan["RequiredTargets"] = new JsonObject { ["cities"] = targets["cities"] };
        pricePlan["RequiredPanels"] = new JsonArray(panels.Select(p => (JsonNode)JsonValue.Create(p)!).ToArray());
        pricePlan["Task"] = task;
        JsonObject resp = BuildReport(baseV, pricePlan, release, CrossoverPort.QwenModel, new string('3', 32));
        resp["Trace"]![0]!["Target"] = "1350:buyout:item:Repeatable_Food";
        ExpectInvalid(() => ReadbackPort.ConfirmedTrial(resp, panels, targets), "wrong price target");
        resp["Trace"]![0]!["Target"] = targets["cities"];
        _ = ReadbackPort.ConfirmedTrial(resp, panels, targets);

        foreach (var (k, val) in new (string, JsonNode?)[] { ("IsAvailable", false), ("ProviderEmpireIndex", 0), ("FailureFlags", "Locked"), ("UiBuyoutPrices", new JsonObject()), ("CanAffordMoneyBuyout", 1), ("IsSharedParticipation", true) })
        {
            var badItem = (JsonObject)item.DeepClone();
            badItem[k] = val;
            var badV = (JsonObject)vPrice.DeepClone();
            badV["Settlements"]![0]!["AvailableConstructions"] = new JsonArray(badItem);
            ExpectInvalid(() => ReadbackPort.Expected(badV, "price", release, project: "Repeatable_Food", city: 732), "bad price " + k);
        }
        var dupItemV = (JsonObject)vPrice.DeepClone();
        dupItemV["Settlements"]![0]!["AvailableConstructions"] = new JsonArray(item.DeepClone(), item.DeepClone());
        ExpectInvalid(() => ReadbackPort.Expected(dupItemV, "price", release, project: "Repeatable_Food", city: 732), "duplicate price item");

        var zeroItem = (JsonObject)item.DeepClone();
        zeroItem["CanAffordMoneyBuyout"] = null;
        zeroItem["UiBuyoutPrices"] = new JsonObject { ["TotalBuyoutWithMoneyCost"] = 0 };
        var zeroV = (JsonObject)vPrice.DeepClone();
        zeroV["Settlements"]![0]!["AvailableConstructions"] = new JsonArray(zeroItem);
        JsonObject zeroAns = ReadbackPort.Expected(zeroV, "price", release, project: "Repeatable_Food", city: 732);
        ScenarioJson.Check(ScenarioJson.IsNumber(zeroAns["moneyQuote"], out double zq) && zq == 0d && zeroAns["catalogAffordable"] == null, "zero moneyQuote preserved");
    }

    private static void TestLiveAndFowMutations(string tmp, string viewFile, JsonObject baseV, JsonObject basePlan, string release)
    {
        ScenarioJson.Check(ScenarioJson.IsExactInt(basePlan["MaxRounds"], out long mr) && mr == 6 &&
                           !basePlan.ContainsKey("Expected") &&
                           (ScenarioJson.GetStrOrNull(basePlan, "ViewSha256")?.Length == 64), "plan metadata");
        ScenarioJson.Check(ScenarioJson.IsExactInt(ReadbackPort.Expected(baseV, "ledger", release, resource: "Ore", other: 0)["received"], out long rec) && rec == 11,
            "ledger received=11");

        Action<JsonObject>[] muts =
        {
            v => v["Meta"]!["KnownFameStandings"] = new JsonArray(),
            v => v["Meta"]!["KnownFameStandings"] = new JsonArray(new JsonObject { ["EmpireIndex"] = 0, ["IsSelf"] = true }),
            v => v["Meta"]!["BridgeVersion"] = release == "0.6.19" ? "0.6.18" : "0.6.19",
            v => v["Meta"]!["WorldSeed"] = 0,
            v => v["Meta"]!["EmpireIndex"] = 0,
            v => v["Diplomacy"]!["GrievanceViewerEmpireIndex"] = 0,
            v => v["Diplomacy"]!["MajorRelations"]![0]!["OtherIsAlive"] = false,
            v => v["Economy"]!["Resources"]![0]!["MapResourceName"] = "Other",
            v => v["Economy"]!["Resources"]![0]!["TotalAccessCountExact"] = 11,
            v => v["Economy"]!["Resources"]![0]!["HaveGodAccess"] = true,
            v => v["Map"]!["ExploredHexTiles"]!.AsArray().Add(new JsonObject { ["VisibilityState"] = "GodOmniscient" })
        };
        for (int i = 0; i < muts.Length; i++)
        {
            var mv = (JsonObject)baseV.DeepClone();
            muts[i](mv);
            WriteGz(viewFile, mv);
            ExpectInvalid(() => ReadbackPort.Plan(viewFile, mv, release, "ledger", resource: "Ore", other: 0, rounds: 6), $"live/FoW mutation #{i + 1}");
        }
        WriteGz(viewFile, baseV);
        var drifted = (JsonObject)baseV.DeepClone();
        drifted["Meta"]!["SandboxFrame"] = 80;
        ExpectInvalid(() => ReadbackPort.Plan(viewFile, drifted, release, "ledger", resource: "Ore", other: 0, rounds: 6), "mismatched frame vs file");
        foreach (int badRounds in new[] { 1, 21 })
            ExpectInvalid(() => ReadbackPort.Plan(viewFile, baseV, release, "ledger", resource: "Ore", other: 0, rounds: badRounds), "bad rounds " + badRounds);

        string dupRaw = baseV.ToJsonString(ScenarioJson.CompactJson).Replace("\"EmpireIndex\":1", "\"EmpireIndex\":2,\"EmpireIndex\":1", StringComparison.Ordinal);
        WriteGzBytes(viewFile, ScenarioJson.Utf8NoBom.GetBytes(dupRaw));
        ExpectInvalid(() => ReadbackPort.Player(viewFile), "duplicate EmpireIndex in gzip");
        WriteGz(viewFile, baseV);
    }

    private static void TestCompareAndTamperCases(string tmp, string viewFile, JsonObject baseV, JsonObject basePlan, JsonObject leftOrig, JsonObject rightOrig, string release)
    {
        JsonObject CompareReports(params JsonObject[] reports)
        {
            var paths = new List<string>(reports.Length);
            for (int j = 0; j < reports.Length; j++)
            {
                string fp = Path.Combine(tmp, $"cmp_{Guid.NewGuid():N}_{j}.json");
                File.WriteAllText(fp, reports[j].ToJsonString(ScenarioJson.CompactJson), ScenarioJson.Utf8NoBom);
                paths.Add(fp);
            }
            return ReadbackPort.Compare(viewFile, paths, release, "ledger", resource: "Ore", other: 0);
        }

        var left = (JsonObject)leftOrig.DeepClone();
        var right = (JsonObject)rightOrig.DeepClone();
        left["Requests"]![0]!["Attempts"] = 3;
        left["Requests"]![0]!["PriorHttpStatuses"] = new JsonArray(503);
        left["Requests"]![0]!["PriorConnectionFailures"] = new JsonObject { ["1"] = "network" };
        JsonObject okCmp = CompareReports(left, right);
        ScenarioJson.Check(ScenarioJson.IsBool(okCmp["ComparableModels"], out bool cm) && cm &&
                           ScenarioJson.IsBool(okCmp["SameInputs"], out bool si) && si &&
                           okCmp["Rows"]!.AsArray().OfType<JsonObject>().All(x =>
                               ScenarioJson.IsBool(x["Eligible"], out bool el) && el &&
                               ScenarioJson.IsBool(x["Result"]?["Exact"], out bool ex) && ex) &&
                           ScenarioJson.IsExactInt(okCmp["Rows"]![0]!["Retries"], out long ret) && ret == 2,
            "complete repeat comparison");
        string cmpJson = okCmp.ToJsonString(ScenarioJson.CompactJson);
        ScenarioJson.Check(!cmpJson.Contains("network", StringComparison.Ordinal) && !cmpJson.Contains("never include", StringComparison.Ordinal),
            "no leaked failure detail or notes");
        ExpectInvalid(() => CompareReports(left, right, left), "duplicate trial identity");

        var extra = (JsonObject)left.DeepClone();
        extra["TrialId"] = new string('3', 32);
        var extraR = (JsonObject)right.DeepClone();
        extraR["TrialId"] = new string('4', 32);
        ScenarioJson.Check(ScenarioJson.IsBool(CompareReports(left, right, extra)["ComparableModels"], out bool cm3) && !cm3, "unbalanced 3 trials");
        ScenarioJson.Check(ScenarioJson.IsBool(CompareReports(left, right, extra, extraR)["ComparableModels"], out bool cm4) && cm4, "balanced 4 trials");

        Action<JsonObject>[] driftMuts =
        {
            r => r["Inputs"]!["Build"]!["Host"] = new string('8', 32),
            r => r["Inputs"]!["MessagesSha256"] = new string('C', 64),
            r => r["Inputs"]!["MaxRounds"] = 7,
            r => r["Controls"]!["RequestTimeoutSeconds"] = 71
        };
        foreach (var dm in driftMuts)
        {
            var alt = (JsonObject)right.DeepClone();
            dm(alt);
            ScenarioJson.Check(ScenarioJson.IsBool(CompareReports(left, alt)["ComparableModels"], out bool cd) && !cd, "settings drift not comparable");
        }

        Action<JsonObject>[] tampers =
        {
            r => r["TrialId"] = new string('0', 32),
            r => r["Served"] = CrossoverPort.DeepModel,
            r => r["Inputs"]!["Build"] = null,
            r => r["Inputs"]!["RequiredTargets"] = new JsonObject { ["cities"] = "any" },
            r => r["Inputs"]!["Build"]!["ManualsSha256"] = new string('0', 64),
            r => r["Inputs"]!["Build"]!["Game"] = new JsonObject(),
            r => r["Inputs"]!["ViewSha256"] = new string('A', 64),
            r => r["ToolCalls"] = 0,
            r => r["Errors"] = 1,
            r => r["Prompt"] = 49,
            r => r["Trace"]!.AsArray().Last()!["Tool"] = "read_manual",
            r => r["Trace"]![0]!["Tool"] = "send_message",
            r => r["Trace"]![0]!["Chars"] = 0,
            r => r["Trace"]![0]!["ErrorCode"] = "OutOfScope",
            r => r["Controls"]!["Route"] = "OfficialDeepSeek",
            r => r["Requests"]![0]!["StreamRequested"] = null,
            r => r["Requests"]![0]!["ReturnedTools"] = 10_000_000_000L,
            r => r["Requests"]![0]!["ReturnedTools"] = 0,
            r => { r["Requests"]![0]!["Attempts"] = 2; r["Requests"]![0]!["PriorConnectionFailures"] = new JsonObject { ["2"] = "error" }; },
            r => r["Requests"]![0]!["RequestedModel"] = CrossoverPort.DeepModel,
            r => r["Requests"]![0]!["WireMatches"] = false,
            r => r["Requests"]![0]!["UsageReported"] = false,
            r => r["Requests"]![0]!["SseChunkCount"] = 1
        };
        for (int i = 0; i < tampers.Length; i++)
        {
            var bad = (JsonObject)right.DeepClone();
            tampers[i](bad);
            ExpectInvalid(() => CompareReports(left, bad), $"tamper #{i + 1}");
        }

        var wrongOrder = (JsonObject)right.DeepClone();
        foreach (JsonObject tr in wrongOrder["Trace"]!.AsArray().OfType<JsonObject>()) tr["Round"] = 2;
        wrongOrder["Requests"]![0]!["ReturnedTools"] = 0;
        wrongOrder["Requests"]![0]!["FinishReason"] = "stop";
        wrongOrder["Requests"]![1]!["ReturnedTools"] = wrongOrder["Trace"]!.AsArray().Count;
        bool sawPreceded = false;
        try { CompareReports(left, wrongOrder); }
        catch (InvalidDataException ex) { sawPreceded = ex.Message.Contains("preceded", StringComparison.OrdinalIgnoreCase); }
        ScenarioJson.Check(sawPreceded, "final observation must precede submission");

        var missingUsage = (JsonObject)right.DeepClone();
        foreach (JsonObject rq in missingUsage["Requests"]!.AsArray().OfType<JsonObject>())
        {
            rq["UsageReported"] = false; rq["Prompt"] = null; rq["Completion"] = null; rq["Cached"] = null;
        }
        missingUsage["Prompt"] = null; missingUsage["Completion"] = null; missingUsage["Cached"] = null;
        ScenarioJson.Check(CompareReports(left, missingUsage)["Rows"]![1]!["Prompt"] == null, "unreported usage stays null");

        var dupSummary = (JsonObject)right.DeepClone();
        dupSummary["Summary"] = "{\"x\":1,\"x\":2}";
        ScenarioJson.Check(ScenarioJson.IsBool(CompareReports(left, dupSummary)["ComparableModels"], out bool dsc) && !dsc, "dup Summary JSON fails comparability");
    }

    private static void TestTechQueueAndSignedIds(string release)
    {
        JsonObject vTech = Frame(release);
        JsonObject tech = ScenarioJson.GetObj(vTech, "Technology")!;
        JsonObject node = tech["AllTechnologies"]![0]!.AsObject();
        node["IsInQueue"] = null;
        var qItem = new JsonObject { ["QueueIndex"] = 0, ["DefinitionName"] = "Technology_A" };
        tech["QueueObserved"] = true;
        tech["QueueSource"] = "Interop.AI.Entities.TechnologyQueue";
        tech["QueueViewerEmpireIndex"] = 1;
        tech["Queue"] = new JsonArray(qItem.DeepClone());
        ScenarioJson.Check(ScenarioJson.IsBool(ReadbackPort.Expected(vTech, "research", release, tech: "Technology_A")["isQueued"], out bool q1) && q1, "AI queue true");
        tech["Queue"] = new JsonArray();
        ScenarioJson.Check(ScenarioJson.IsBool(ReadbackPort.Expected(vTech, "research", release, tech: "Technology_A")["isQueued"], out bool q2) && !q2, "AI queue false");
        tech["QueueObserved"] = false;
        ScenarioJson.Check(ReadbackPort.Expected(vTech, "research", release, tech: "Technology_A")["isQueued"] == null, "unobserved queue null");
        tech["QueueObserved"] = true;
        tech["QueueSource"] = "Simulation.TechnologyQueue";
        node["IsInQueue"] = false;
        ScenarioJson.Check(ScenarioJson.IsBool(ReadbackPort.Expected(vTech, "research", release, tech: "Technology_A")["isQueued"], out bool q3) && !q3, "sim queue agrees false");
        tech["Queue"] = new JsonArray(qItem.DeepClone());
        ExpectInvalid(() => ReadbackPort.Expected(vTech, "research", release, tech: "Technology_A"), "contradictory sim queue");
        tech["Queue"] = new JsonArray();
        tech["QueueViewerEmpireIndex"] = 0;
        ExpectInvalid(() => ReadbackPort.Expected(vTech, "research", release, tech: "Technology_A"), "wrong queue viewer");
        tech["QueueViewerEmpireIndex"] = 1;
        tech["QueueSource"] = "hidden";
        ExpectInvalid(() => ReadbackPort.Expected(vTech, "research", release, tech: "Technology_A"), "hidden queue source");
        tech["QueueSource"] = "Simulation.TechnologyQueue";
        tech["Queue"] = new JsonArray(qItem.DeepClone(), qItem.DeepClone());
        ExpectInvalid(() => ReadbackPort.Expected(vTech, "research", release, tech: "Technology_A"), "duplicate queue entry");
        var badIdx = (JsonObject)qItem.DeepClone();
        badIdx["QueueIndex"] = 2;
        tech["Queue"] = new JsonArray(badIdx);
        ExpectInvalid(() => ReadbackPort.Expected(vTech, "research", release, tech: "Technology_A"), "non-contiguous queue index");

        ScenarioJson.Check(!ScenarioJson.GetBoolOrFalse(ReadbackPort.Score(new JsonObject { ["seat"] = 1 }, new JsonObject { ["seat"] = 1.0 }), "Exact"), "IdKey int vs float rejected");
        ScenarioJson.Check(!ScenarioJson.GetBoolOrFalse(ReadbackPort.Score(new JsonObject { ["cityId"] = 9007199254740993L }, new JsonObject { ["cityId"] = 9007199254740992.0 }), "Exact"), "large cityId precision loss rejected");
    }

    private static void TestUnsealedPriceAndDupGuards(string tmp, string viewFile, JsonObject baseV, string release)
    {
        var v = (JsonObject)baseV.DeepClone();
        var item = new JsonObject
        {
            ["DefinitionName"] = "Repeatable_Food", ["FailureFlags"] = "None", ["FullFailureFlags"] = "None",
            ["IsSharedParticipation"] = false, ["ProviderEmpireIndex"] = 0 - 1, ["IsAvailable"] = true,
            ["IsPositionable"] = false, ["CanAffordMoneyBuyout"] = true,
            ["BuyoutInputs"] = new JsonObject { ["SettlementStatus"] = "City", ["Captured"] = false, ["DefinitionAllowsBuyout"] = true, ["BuyoutWithMoney"] = true, ["InfluenceOnly"] = false, ["MoneyOnly"] = false },
            ["UiBuyoutPrices"] = new JsonObject { ["TotalBuyoutWithMoneyCost"] = 1313 }
        };
        v["Settlements"] = new JsonArray(new JsonObject { ["SettlementGuid"] = 732, ["Status"] = "City", ["AvailableConstructions"] = new JsonArray(item) });
        WriteGz(viewFile, v);
        JsonObject p = ReadbackPort.Plan(viewFile, v, release, "price", project: "Repeatable_Food", city: 732, rounds: 6);
        JsonObject truth = ReadbackPort.Expected(v, "price", release, project: "Repeatable_Food", city: 732);
        string[] targets = { "1350:buyout:item:Repeatable_Food", "", "732:buyout:item:Repeatable_Food" };
        var files = new List<string>();
        for (int i = 0; i < targets.Length; i++)
        {
            var r = BuildReport(v, p, release, CrossoverPort.QwenModel, new string((char)('5' + i), 32));
            r["Summary"] = truth.ToJsonString(ScenarioJson.CompactJson);
            r["Trace"]![0]!["Target"] = targets[i].Length == 0 ? null : targets[i];
            r["Inputs"]!.AsObject().Remove("EvidenceVersion");
            string fp = Path.Combine(tmp, $"price_{i}.json");
            File.WriteAllText(fp, r.ToJsonString(ScenarioJson.CompactJson), ScenarioJson.Utf8NoBom);
            files.Add(fp);
        }
        JsonObject priceOut = ReadbackPort.Compare(viewFile, files, release, "price", project: "Repeatable_Food", city: 732);
        ScenarioJson.Check(priceOut["Rows"]![0]!["Result"] == null &&
                           priceOut["Rows"]![1]!["Result"] == null &&
                           ScenarioJson.IsBool(priceOut["Rows"]![2]!["Result"]?["Exact"], out bool pe) && pe,
            "unsealed clean-panel target check");

        string dupJson = Path.Combine(tmp, "dup.json");
        File.WriteAllText(dupJson, "{\"a\":1,\"a\":2}", ScenarioJson.Utf8NoBom);
        ExpectInvalid(() => ScenarioJson.ReadStrictObject(dupJson), "dup json");
        string dupJsonl = Path.Combine(tmp, "dup.jsonl");
        File.WriteAllText(dupJsonl, "{\"a\":1,\"a\":2}\n", ScenarioJson.Utf8NoBom);
        ExpectInvalid(() => ScenarioJson.ReadJsonLines(dupJsonl), "dup jsonl");
        string dupDir = Path.Combine(tmp, "dup_view");
        Directory.CreateDirectory(dupDir);
        WriteGzBytes(Path.Combine(dupDir, "human_view.json.gz"), ScenarioJson.Utf8NoBom.GetBytes("{\"Meta\":{\"Turn\":1,\"Turn\":2}}"));
        ExpectInvalid(() => AuditPort.ValidatePlayer(dupDir, 1, 1, null), "dup gz view");
    }

    private static JsonObject Frame(string release)
    {
        JsonObject v = SbTestReadbackPort.Negotiation();
        v["Meta"]!["BridgeVersion"] = release;
        v["Meta"]!["FameLeaderboardEnabled"] = false;
        v["Diplomacy"]!["GrievanceViewerEmpireIndex"] = 1;
        v["Economy"]!["Resources"]![0]!["MapResourceName"] = "Ore";
        v["Diplomacy"]!["MajorRelations"]![0]!["OtherIsAlive"] = true;
        v["Diplomacy"]!["MajorRelations"]![0]!["ExternalTrade"]!["Offers"]![0]!["ResourceType"] = "Ore";
        return v;
    }

    private static JsonObject BuildReport(JsonObject v, JsonObject p, string release, string model, string uid)
    {
        bool isQwen = model == CrossoverPort.QwenModel;
        string effort = isQwen ? "xhigh" : "max";
        int tokens = isQwen ? 262144 : 393216;
        var build = new JsonObject { ["Game"] = null, ["Contracts"] = new string('1', 32), ["Host"] = new string('2', 32), ["Client"] = new string('3', 32), ["ManualsSha256"] = new string('4', 64) };
        var inputs = new JsonObject
        {
            ["ViewSha256"] = p["ViewSha256"]!.DeepClone(), ["RequiredPanels"] = p["RequiredPanels"]!.DeepClone(),
            ["RequiredTargets"] = p["RequiredTargets"]!.DeepClone(), ["MaxRounds"] = p["MaxRounds"]!.DeepClone(),
            ["RequireJsonSummary"] = p["RequireJsonSummary"]!.DeepClone(), ["EvidenceVersion"] = p["EvidenceVersion"]!.DeepClone(),
            ["ToolsSha256"] = new string('A', 64), ["MessagesSha256"] = new string('B', 64), ["RequireManualBattles"] = true, ["Build"] = build
        };
        var controls = new JsonObject { ["Route"] = "XS", ["ParallelToolCalls"] = false, ["Temperature"] = null, ["RequestTimeoutSeconds"] = 720, ["MaxRetries"] = 3 };
        var trace = new JsonArray();
        foreach (JsonNode? tab in p["RequiredPanels"]!.AsArray())
            trace.Add(new JsonObject { ["Round"] = 1, ["Tool"] = "view_panel", ["Tab"] = tab?.DeepClone(), ["Target"] = null, ["Succeeded"] = true, ["Chars"] = 19, ["ErrorCode"] = "" });
        trace.Add(new JsonObject { ["Round"] = 2, ["Tool"] = "end_turn", ["Tab"] = null, ["Target"] = null, ["Succeeded"] = true, ["Chars"] = 4, ["ErrorCode"] = "" });
        var requests = new JsonArray(
            BuildReq(1, trace.Count - 1, model, effort, tokens),
            BuildReq(2, 1, model, effort, tokens));
        return new JsonObject
        {
            ["Seat"] = p["Seat"]!.DeepClone(), ["Turn"] = p["Turn"]!.DeepClone(), ["SandboxFrame"] = p["SandboxFrame"]!.DeepClone(),
            ["BridgeVersion"] = p["BridgeVersion"]!.DeepClone(), ["Requested"] = model, ["Served"] = model,
            ["ReasoningEffort"] = effort, ["MaxOutputTokens"] = tokens, ["ThinkingBudget"] = isQwen ? 262144 : null,
            ["Task"] = p["Task"]!.DeepClone(), ["TrialId"] = uid, ["Controls"] = controls, ["Inputs"] = inputs,
            ["Status"] = "Submitted", ["Calls"] = 2, ["Errors"] = 0, ["ToolCalls"] = trace.Count, ["MissingPanels"] = new JsonArray(),
            ["Trace"] = trace, ["Requests"] = requests, ["Prompt"] = 50, ["Completion"] = 4, ["Cached"] = 0,
            ["ReasoningTokens"] = null, ["Summary"] = ReadbackPort.Expected(v, "ledger", release, resource: "Ore", other: 0).ToJsonString(ScenarioJson.CompactJson)
        };
    }

    private static JsonObject BuildReq(int round, int tools, string model, string effort, int tokens) => new()
    {
        ["Round"] = round, ["Attempts"] = 1, ["PriorHttpStatuses"] = new JsonArray(), ["PriorConnectionFailures"] = new JsonObject(),
        ["ValidBatch"] = true, ["ReturnedTools"] = tools, ["WireMatches"] = true, ["Succeeded"] = true, ["HttpStatusCode"] = 200,
        ["ServedModel"] = model, ["RequestedModel"] = model, ["ReasoningEffort"] = effort, ["MaxOutputTokens"] = tokens,
        ["FinishReason"] = "tool_calls", ["TotalElapsedMs"] = 10, ["UsageReported"] = true, ["Prompt"] = 25, ["Completion"] = 2,
        ["Reasoning"] = null, ["Cached"] = 0, ["StreamRequested"] = false, ["SseChunkCount"] = 0, ["TtftMs"] = null
    };

    private static void WriteGz(string path, JsonObject obj) => WriteGzBytes(path, ScenarioJson.Utf8NoBom.GetBytes(CrossoverPort.CrossoverCanonicalJson(obj)));

    private static void WriteGzBytes(string path, byte[] bytes)
    {
        using var fs = File.Create(path);
        using var gz = new GZipStream(fs, CompressionLevel.Fastest);
        gz.Write(bytes, 0, bytes.Length);
    }

    private static void ExpectInvalid(Action act, string why)
    {
        bool bad = false;
        try { act(); } catch (InvalidDataException) { bad = true; }
        ScenarioJson.Check(bad, "expected rejection: " + why);
    }
}
