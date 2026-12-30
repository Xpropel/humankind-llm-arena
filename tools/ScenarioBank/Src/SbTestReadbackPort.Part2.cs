using System.Text.Json.Nodes;

namespace HumankindArena.ScenarioBank;

/// <summary>
/// Part 2 of SbTestReadbackPort (tools/ScenarioBank/test_readback.py):
/// covers question plans, war turn revisions, active battle participation, support scoring,
/// ledger/research checks, protocol numeric indices, and opaque ReadbackPort.Compare/frame guards.
/// </summary>
public static partial class SbTestReadbackPort
{
    private static void TestNewQuestionPlansBindPanelsAndExcludeAnswers(string release)
    {
        var v = Negotiation();
        v["Meta"]!.AsObject()["BridgeVersion"] = release;
        (string Topic, int? Other, string[] Tabs)[] cases =
        {
            ("control", null, new[] { "empire", "cities" }),
            ("peace", 0, new[] { "diplomacy" })
        };
        foreach (var (topic, other, tabs) in cases)
        {
            ExpectInvalidData(() => ReadbackPort.Question(topic, other: other, protocol: 1), $"{topic} proto 1 rejected");
            ExpectInvalidData(() => ReadbackPort.Expected(v, topic, release, other: other, protocol: 1), $"{topic} expected proto 1 rejected");
            string tmp = ScenarioJson.CreatePhysicalTempDir("sb_test_rb_plan_");
            string seatDir = Path.Combine(tmp, "empire_1");
            Directory.CreateDirectory(seatDir);
            try
            {
                string file = Path.Combine(seatDir, "human_view.json.gz");
                WriteGzip(file, v.ToJsonString(ScenarioJson.CompactJson));
                AuditPort.ValidatePlayer(seatDir, 1, 252, null);
                var (task, panels) = ReadbackPort.Question(topic, other: other);
                var plan = new JsonObject
                {
                    ["EvidenceVersion"] = 1,
                    ["ViewSha256"] = ScenarioJson.Sha256HexUpper(File.ReadAllBytes(file)),
                    ["Seat"] = 1,
                    ["Turn"] = 252,
                    ["RequireJsonSummary"] = true,
                    ["RequiredPanels"] = new JsonArray(panels.Select(p => (JsonNode)JsonValue.Create(p)!).ToArray()),
                    ["Task"] = task
                };
                ScenarioJson.Check(panels.SequenceEqual(tabs, StringComparer.Ordinal), $"{topic} required panels");
                ScenarioJson.Check(!plan.ContainsKey("Expected"), "plan must never leak Expected");
                foreach (string hidden in new[] { "12.501", "252", "never include this", "CurrentSurrenderToOtherProposition", "E1" })
                    ScenarioJson.Check(!task.Contains(hidden, StringComparison.Ordinal), $"plan task leaked '{hidden}'");
            }
            finally { if (Directory.Exists(tmp)) Directory.Delete(tmp, recursive: true); }
        }
    }

    private static void TestWarTurnBelongsToExactQuestionRevision(string release)
    {
        var old = ReadbackPort.Expected(Seat(), "war", release, protocol: 2);
        var cur = ReadbackPort.Expected(Seat(), "war", release);
        ScenarioJson.Check(!old.ContainsKey("turn"), "proto 2 war omits turn");
        var withTurn = old.DeepClone().AsObject();
        withTurn["turn"] = 252;
        ScenarioJson.Check(ReadbackPort.Equal(withTurn, cur), "default war equals proto 2 + turn");
        ScenarioJson.Check(ReadbackPort.Question("war").Task.Contains("Return seat, turn, eraIndex", StringComparison.Ordinal), "current war prompt");
        ScenarioJson.Check(ReadbackPort.Question("war", protocol: 2).Task.Contains("Return seat, eraIndex", StringComparison.Ordinal), "proto 2 war prompt");
        ScenarioJson.Check(ScenarioJson.IsBool(ReadbackPort.Score(cur, old)["Exact"], out bool mt) && !mt, "missing turn fails score");
        ScenarioJson.Check(ScenarioJson.IsBool(ReadbackPort.Score(old, cur)["Exact"], out bool et) && !et, "extra turn fails score");
    }

    private static void TestPhaseTransitionCountsPrincipalsOnly(string release)
    {
        var v = Seat();
        var b = new JsonObject
        {
            ["BattleGuid"] = 4994,
            ["AttackerEmpireIndex"] = 6,
            ["DefenderEmpireIndex"] = 1,
            ["ViewerTurn"] = null,
            ["BattleState"] = "ContenderRoundAcknowledge",
            ["IsFinished"] = false
        };
        v["Military"]!.AsObject()["ActiveBattles"]!.AsArray().Add(b);
        ScenarioJson.Check(ScenarioJson.IsExactInt(ReadbackPort.Expected(v, "war", release)["activeBattles"], out long ab4) && ab4 == 1,
            "proto 4 counts principal battle");
        ScenarioJson.Check(ScenarioJson.IsExactInt(ReadbackPort.Expected(v, "war", release, protocol: 3)["activeBattles"], out long ab3) && ab3 == 0,
            "proto 3 ignores battle without ViewerTurn");

        b["DefenderEmpireIndex"] = 3;
        b["ViewerTurn"] = new JsonObject
        {
            ["EmpireIndex"] = 1,
            ["OwnGroupRole"] = "Defender",
            ["ViewerRole"] = "Reinforcement",
            ["OwnContenderVerified"] = true,
            ["BattleState"] = "ContenderRoundAcknowledge"
        };
        ScenarioJson.Check(ScenarioJson.IsExactInt(ReadbackPort.Expected(v, "war", release)["activeBattles"], out long abr) && abr == 1,
            "verified reinforcement counted");

        (string Key, JsonNode Val)[] bads =
        {
            ("OwnContenderVerified", JsonValue.Create(false)!),
            ("EmpireIndex", JsonValue.Create(3)!),
            ("BattleState", JsonValue.Create("Deployment")!)
        };
        foreach (var (key, val) in bads)
        {
            var vt = b["ViewerTurn"]!.AsObject();
            JsonNode? old = vt[key]?.DeepClone();
            vt[key] = val.DeepClone();
            ExpectInvalidData(() => ReadbackPort.Expected(v, "war", release), $"bad ViewerTurn.{key} rejected");
            vt[key] = old;
        }
        v["Military"]!.AsObject()["ActiveBattles"]!.AsArray().Add(b.DeepClone());
        ExpectInvalidData(() => ReadbackPort.Expected(v, "war", release), "duplicate active battle rejected");
    }

    private static void TestKnownSupportDoesNotExposeObserverValues(string release)
    {
        var expected = ReadbackPort.Expected(Seat(), "war", release);
        var support = expected["support"]!.AsArray();
        ScenarioJson.Check(support[1]!.AsObject()["theirs"] == null, "unknown TheirWarSupport masked as null");
        ScenarioJson.Check(ScenarioJson.IsNumber(support[0]!.AsObject()["ours"], out double ours0) && ours0 == 0d, "true zero MyWarSupport preserved");
        ScenarioJson.Check(ScenarioJson.IsExactInt(expected["activeBattles"], out long ab) && ab == 0, "public marker not counted");

        var rev = expected.DeepClone().AsObject();
        rev["support"] = new JsonArray(support[1]!.DeepClone(), support[0]!.DeepClone());
        ScenarioJson.Check(ScenarioJson.IsBool(ReadbackPort.Score(expected, rev)["Exact"], out bool us) && us, "unordered support matches");

        JsonNode?[] wrongArmies = { JsonValue.Create(false), null, JsonValue.Create(1), new JsonArray() };
        foreach (JsonNode? wrong in wrongArmies)
        {
            var ans = expected.DeepClone().AsObject();
            ans["ownArmies"] = wrong?.DeepClone();
            ScenarioJson.Check(ScenarioJson.IsBool(ReadbackPort.Score(expected, ans)["Exact"], out bool wa) && !wa, "wrong ownArmies fails score");
        }
        var extra = expected.DeepClone().AsObject();
        extra["other"] = "untrusted";
        ScenarioJson.Check(ScenarioJson.IsBool(ReadbackPort.Score(expected, extra)["Exact"], out bool ex) && !ex, "extra untrusted field fails score");
    }

    private static void TestTradeCountsAndCompletedAlternatives(string release)
    {
        var v = Seat();
        var m = ReadbackPort.Expected(v, "ledger", release, resource: "Ore", other: 0);
        ScenarioJson.Check(ScenarioJson.IsNumber(m["purchased"], out double mp) && mp == 14d &&
                           ScenarioJson.IsExactInt(m["received"], out long rec) && rec == 11 &&
                           ScenarioJson.IsNumber(m["totalAccess"], out double mta) && mta == 17d &&
                           ScenarioJson.IsNumber(m["ownExtracted"], out double moe) && moe == 2d,
            "bilateral trade counts");
        var q = ReadbackPort.Expected(v, "research", release, tech: "Technology_A");
        var comp = q["completedParents"]!.AsArray();
        ScenarioJson.Check(comp.Count == 1 && ScenarioJson.IsStr(comp[0], out string cp0) && cp0 == "Technology_B" &&
                           ScenarioJson.IsBool(q["prerequisiteSatisfied"], out bool ps) && ps,
            "research prerequisites");

        v["Technology"]!.AsObject()["AllTechnologies"]!.AsArray()[0]!.AsObject().Remove("PrerequisiteSatisfied");
        ScenarioJson.Check(ReadbackPort.Expected(v, "research", release, tech: "Technology_A")["prerequisiteSatisfied"] == null,
            "missing PrerequisiteSatisfied yields null");
        v["Economy"]!.AsObject()["Resources"]!.AsArray()[0]!.AsObject()["HasAppeared"] = false;
        ExpectInvalidData(() => ReadbackPort.Expected(v, "ledger", release, resource: "Ore", other: 0), "unappeared resource rejected");
        ExpectInvalidData(() => ReadbackPort.Expected(v, "research", release, tech: "Technology_NotObserved"), "unobserved tech rejected");
    }

    private static void TestProtocolPinsNumericIndicesAndSeparateProduction(string release)
    {
        var v = Seat();
        var res0 = v["Economy"]!.AsObject()["Resources"]!.AsArray()[0]!.AsObject();
        res0["ProducedAccessCount"] = 11;
        res0["DepositsInOwnTerritories"] = 8;
        var cur = ReadbackPort.Expected(v, "ledger", release, resource: "Ore", other: 0);
        var old = ReadbackPort.Expected(v, "ledger", release, resource: "Ore", other: 0, protocol: 1);
        ScenarioJson.Check(!old.ContainsKey("produced"), "proto 1 omits produced");
        ScenarioJson.Check(ScenarioJson.IsNumber(cur["ownExtracted"], out double coe) && coe == 2d &&
                           ScenarioJson.IsNumber(cur["produced"], out double cp) && cp == 11d &&
                           ScenarioJson.IsNumber(cur["territoryAccessUnits"], out double ctu) && ctu == 8d,
            "production/extracted/territory deposits stay distinct");

        var wrongAns = cur.DeepClone().AsObject();
        wrongAns["seat"] = "E1";
        wrongAns["ownExtracted"] = 11;
        var score = ReadbackPort.Score(cur, wrongAns);
        ScenarioJson.Check(ScenarioJson.IsBool(score["Exact"], out bool se) && !se, "string seat and swapped production fail score");
        var wrongFields = score["Fields"]!.AsObject().Where(kv => !(ScenarioJson.IsBool(kv.Value, out bool fb) && fb)).Select(kv => kv.Key).OrderBy(x => x, StringComparer.Ordinal).ToList();
        ScenarioJson.Check(wrongFields.SequenceEqual(new[] { "ownExtracted", "seat" }, StringComparer.Ordinal), "exact failing fields");

        ScenarioJson.Check(ReadbackPort.Question("research", tech: "Technology_A").Task.Contains("integer indexes", StringComparison.Ordinal), "current research prompt");
        ScenarioJson.Check(!ReadbackPort.Question("research", tech: "Technology_A", protocol: 1).Task.Contains("integer indexes", StringComparison.Ordinal), "proto 1 research prompt");
        ExpectInvalidData(() => ReadbackPort.Question("war", protocol: 0), "proto 0 rejected");
        ExpectInvalidData(() => ReadbackPort.Question("war", protocol: 6), "proto 6 rejected");
    }

    private static void TestOpaqueOutputAndMismatchedFrames(string release)
    {
        string tmp = ScenarioJson.CreatePhysicalTempDir("sb_test_rb_cmp_");
        string seatDir = Path.Combine(tmp, "empire_1");
        Directory.CreateDirectory(seatDir);
        try
        {
            string file = Path.Combine(seatDir, "human_view.json.gz");
            var v = Seat();
            WriteGzip(file, v.ToJsonString(ScenarioJson.CompactJson));
            AuditPort.ValidatePlayer(seatDir, 1, 252, null);
            ExpectInvalidData(() => ReadbackPort.Expected(v, "ledger", release, resource: "Ore", other: 0, protocol: 5),
                "archived 0.6.17 frame rejected at protocol 5");

            var (task, panels) = ReadbackPort.Question("ledger", resource: "Ore", other: 0, protocol: 4);
            ScenarioJson.Check(!task.Contains("17", StringComparison.Ordinal), "question excludes expected value");
            var truth = ReadbackPort.Expected(v, "ledger", release, resource: "Ore", other: 0);
            var summaryObj = truth.DeepClone().AsObject();
            summaryObj["notes"] = "do not copy this answer";
            var req = new JsonObject
            {
                ["Round"] = 1, ["Attempts"] = 1, ["PriorHttpStatuses"] = new JsonArray(),
                ["Succeeded"] = true, ["HttpStatusCode"] = 200, ["ServedModel"] = "deepseek-flash"
            };
            var report = new JsonObject
            {
                ["Seat"] = 1, ["Turn"] = 252, ["SandboxFrame"] = 79, ["BridgeVersion"] = "0.6.17",
                ["Requested"] = "deepseek-flash", ["MaxOutputTokens"] = 393216, ["ReasoningEffort"] = "max",
                ["Task"] = task, ["Status"] = "Submitted", ["Summary"] = summaryObj.ToJsonString(ScenarioJson.CompactJson),
                ["Trace"] = new JsonArray(panels.Select(t => (JsonNode)new JsonObject { ["Tool"] = "view_panel", ["Tab"] = t, ["Succeeded"] = true }).ToArray()),
                ["Calls"] = 1, ["MissingPanels"] = new JsonArray(), ["Prompt"] = 20, ["Completion"] = 1,
                ["ReasoningTokens"] = null, ["Cached"] = 0, ["Errors"] = 0, ["ToolCalls"] = 3,
                ["Inputs"] = new JsonObject
                {
                    ["ViewSha256"] = ScenarioJson.Sha256HexUpper(File.ReadAllBytes(file)),
                    ["ToolsSha256"] = new string('A', 64), ["MessagesSha256"] = new string('B', 64),
                    ["RequiredPanels"] = new JsonArray(panels.Select(p => (JsonNode)JsonValue.Create(p)!).ToArray()),
                    ["RequireJsonSummary"] = true, ["MaxRounds"] = 10
                },
                ["Requests"] = new JsonArray(req)
            };

            JsonObject out1 = EvaluateHistoricalCompare(tmp, file, report, release);
            ScenarioJson.Check(ScenarioJson.IsBool(out1["SameInputs"], out bool s1) && s1 &&
                               ScenarioJson.IsBool(out1["ComparableModels"], out bool c1) && !c1, "historical flags");
            var row1 = out1["Rows"]!.AsArray()[0]!.AsObject();
            ScenarioJson.Check(ScenarioJson.IsExactInt(row1["Result"]!.AsObject()["UnexpectedFields"], out long uf) && uf == 1,
                "UnexpectedFields == 1");
            ScenarioJson.Check(!out1.ToJsonString(ScenarioJson.CompactJson).Contains("do not copy", StringComparison.Ordinal),
                "summary notes never copied");
            ScenarioJson.Check(row1["ReportedReasoning"] == null &&
                               ScenarioJson.IsBool(row1["Eligible"], out bool e1) && !e1 &&
                               ScenarioJson.GetStrOrNull(row1, "Transport") == "Unrecorded",
                "unrecorded transport row");

            req["StreamRequested"] = false; req["SseChunkCount"] = 0; req["TtftMs"] = null;
            JsonObject out2 = EvaluateHistoricalCompare(tmp, file, report, release);
            var row2 = out2["Rows"]!.AsArray()[0]!.AsObject();
            ScenarioJson.Check(ScenarioJson.IsBool(row2["Eligible"], out bool e2) && !e2 &&
                               ScenarioJson.GetStrOrNull(row2, "Transport") == "NonStreamingJson",
                "recorded non-streaming transport");

            (string Key, JsonNode Val)[] badTransports =
            {
                ("StreamRequested", JsonValue.Create(true)!),
                ("StreamRequested", JsonValue.Create(0)!),
                ("SseChunkCount", JsonValue.Create(1)!),
                ("TtftMs", JsonValue.Create(0)!)
            };
            foreach (var (key, val) in badTransports)
            {
                var alt = report.DeepClone().AsObject();
                alt["Requests"]!.AsArray()[0]!.AsObject()[key] = val.DeepClone();
                ExpectInvalidData(() => EvaluateHistoricalCompare(tmp, file, alt, release), $"bad transport {key} rejected");
            }
            var badFrame = report.DeepClone().AsObject();
            badFrame["SandboxFrame"] = 42;
            ExpectInvalidData(() => EvaluateHistoricalCompare(tmp, file, badFrame, release), "mismatched SandboxFrame rejected");

            v["Meta"]!.AsObject()["EmpireIndex"] = 0;
            WriteGzip(file, v.ToJsonString(ScenarioJson.CompactJson));
            ExpectInvalidData(() => AuditPort.ValidatePlayer(seatDir, 1, 252, null), "wrong EmpireIndex rejected");
        }
        finally { if (Directory.Exists(tmp)) Directory.Delete(tmp, recursive: true); }
    }

    private static JsonObject EvaluateHistoricalCompare(string dir, string viewFile, JsonObject report, string release)
    {
        string repPath = Path.Combine(dir, $"hist_{Guid.NewGuid():N}.json");
        File.WriteAllText(repPath, report.ToJsonString(ScenarioJson.CompactJson), ScenarioJson.Utf8NoBom);
        return ReadbackPort.Compare(viewFile, new[] { repPath }, release, "ledger", resource: "Ore", other: 0);
    }
}
