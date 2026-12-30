using System.Text.Json.Nodes;

namespace HumankindArena.Observer;

internal static partial class ObserverSelfTest
{
    internal static int Run()
    {
        int passed = 0;
        int failed = 0;

        void Check(bool ok, string label)
        {
            if (ok) { passed++; Console.WriteLine("[PASS] " + label); }
            else { failed++; Console.WriteLine("[FAIL] " + label); }
        }

        // 1. ReconcilePort: binary32 float spelling vs real diff & B1 audit sensitive-key skip.
        var left = JsonNode.Parse("{\"Meta\":{\"SandboxFrame\":10},\"Economy\":{\"MoneyStock\":0.10000000149011612}}")!;
        var right = JsonNode.Parse("{\"Meta\":{\"SandboxFrame\":12},\"Economy\":{\"MoneyStock\":0.1}}")!;
        var (spell, diff) = ReconcilePort.Changes(left, right);
        Check(spell == 1 && diff.Count == 0, "reconcile binary32 spelling match ignores SandboxFrame");

        var realDiff = JsonNode.Parse("{\"Meta\":{\"SandboxFrame\":10},\"Economy\":{\"MoneyStock\":0.2}}")!;
        var (_, diff2) = ReconcilePort.Changes(left, realDiff);
        Check(diff2.Count == 1 && diff2[0] == "Economy.MoneyStock", "reconcile detects real value change");

        var (b1Count, b1Warns) = ReconcilePort.AuditB1BuyAllTradeRecords(new JsonNode?[]
        {
            JsonNode.Parse("{\"Turn\":10,\"EmpireIndex\":1,\"OrderType\":\"OrderBuyAllTradeResourceAccesses\",\"prompt\":{\"OrderType\":\"OrderBuyAllTradeResourceAccesses\"}}")
        });
        Check(b1Count == 1 && b1Warns.Count == 1, "reconcile B1 audit flags OrderType and skips prompt");

        // 2. ReconcilePort: FameScoreEmpireSorter tie-break (truncated int desc, higher seat wins ties).
        var validBoard = JsonNode.Parse("[{\"seat\":3,\"fame\":100.9},{\"seat\":1,\"fame\":100.1},{\"seat\":0,\"fame\":50.0}]")!.AsArray();
        var badBoard = JsonNode.Parse("[{\"seat\":1,\"fame\":100.1},{\"seat\":3,\"fame\":100.9}]")!.AsArray();
        Check(ReconcilePort.VerifyNativeScoreboardOrder(validBoard) && !ReconcilePort.VerifyNativeScoreboardOrder(badBoard),
            "reconcile VerifyNativeScoreboardOrder tie-break");

        bool rejectedDup = false;
        try { ReconcilePort.VerifyNativeScoreboardOrder(JsonNode.Parse("[{\"seat\":1,\"fame\":10},{\"seat\":1,\"fame\":9}]")!.AsArray()); }
        catch (InvalidDataException) { rejectedDup = true; }
        Check(rejectedDup, "reconcile rejects duplicate standing seat");

        // 2b. D14: BattlePolicyStratum separation prevents pooling instant/auto battles into ManualAll.
        var manManifest = JsonNode.Parse("{\"RedactedConfig\":{\"RequireManualBattles\":true}}")!.AsObject();
        var autoManifest = JsonNode.Parse("{\"RedactedConfig\":{\"RequireManualBattles\":false}}")!.AsObject();
        Check(ReconcilePort.ClassifyBattlePolicyStratum(manManifest, null, new JsonNode?[] { JsonNode.Parse("{\"RequireManualBattles\":true,\"ForceAIControl\":false}") }) == "ManualAll" &&
              ReconcilePort.ClassifyBattlePolicyStratum(autoManifest) == "MixedAutoOrInstant" &&
              ReconcilePort.ClassifyBattlePolicyStratum(manManifest, new JsonNode?[] { JsonNode.Parse("{\"OrderType\":\"OrderToggleAutoResolveBattle\"}") }) == "MixedAutoOrInstant" &&
              ReconcilePort.ClassifyBattlePolicyStratum(manManifest, null, new JsonNode?[] { JsonNode.Parse("{\"RequireManualBattles\":true,\"ForceAIControl\":true}") }) == "MixedAutoOrInstant" &&
              ReconcilePort.ClassifyBattlePolicyStratum(JsonNode.Parse("{\"RedactedConfig\":{}}")!.AsObject()) == "Unknown",
            "reconcile BattlePolicyStratum separates ManualAll/MixedAutoOrInstant/Unknown");

        // 3. CaseRecordingPort: Matches, RunForCase, FilterPublicToolEvents, SessionSampler dedupe.
        string tmp = Path.Combine(Path.GetTempPath(), "obs_cs_st_" + Guid.NewGuid().ToString("N"));
        try
        {
            string runDir = Path.Combine(tmp, "runs", "test");
            Directory.CreateDirectory(runDir);
            string prep = new string('a', 32);
            string fp = new string('f', 64);
            string sha = new string('b', 64);
            var doc = new JsonObject
            {
                ["Schema"] = 2, ["GameId"] = "same", ["LoadId"] = "demo", ["Turn"] = 300, ["EndFrame"] = 12,
                ["PreparationId"] = prep, ["FingerprintVersion"] = 5, ["Fingerprint"] = fp,
                ["ConditionsMet"] = true, ["Failures"] = new JsonArray(),
                ["Plan"] = new JsonObject
                {
                    ["SourceTurn"] = 300, ["TargetTurn"] = 300, ["SeatCount"] = 2, ["SourceSha256"] = sha,
                    ["Players"] = new JsonObject { ["Seats"] = new JsonArray(1), ["Turns"] = 1 }
                }
            };
            File.WriteAllText(Path.Combine(runDir, "scenario_reference.json"), new JsonObject
            {
                ["Verified"] = true, ["Players"] = new JsonArray(1), ["Id"] = prep, ["GameId"] = "same",
                ["LoadId"] = "demo", ["Turn"] = 300, ["StopTurn"] = 301, ["FingerprintVersion"] = 5, ["Fingerprint"] = fp
            }.ToJsonString(), ObserverJson.Utf8NoBom);
            var ov = new JsonObject
            {
                ["GameId"] = "same", ["LoadId"] = "demo", ["Turn"] = 300, ["SandboxFrame"] = 14,
                ["NumberOfMajorEmpires"] = 2, ["IsInGame"] = true,
                ["Session"] = new JsonObject { ["PreparationId"] = prep, ["PreparationState"] = "Held", ["PreparationResultHeld"] = false, ["LoadingScreenVisible"] = false },
                ["Spectator"] = new JsonObject { ["AllAiAutoPlay"] = true }
            };
            var world = new JsonObject { ["Overview"] = ov.DeepClone() };
            int specCalls = 0;
            var sampler = new CaseRecordingPort.SessionSampler(Path.Combine(tmp, "runs"), doc, 5, (route, _) =>
            {
                if (route.StartsWith("spectator", StringComparison.Ordinal)) { specCalls++; return world; }
                return ov;
            });
            Check(CaseRecordingPort.RunForCase(Path.Combine(tmp, "runs"), doc) == runDir, "case_recording RunForCase matches");
            Check(sampler.Step() && sampler.Step() && sampler.SampleCount == 1 && specCalls == 1,
                "case_recording deduplicates matching frames");

            var filtered = CaseRecordingPort.FilterPublicToolEvents(new[]
            {
                JsonNode.Parse("{\"EmpireIndex\":1,\"Round\":1,\"Turn\":301,\"ToolName\":\"map_ping\",\"ArgumentsJson\":\"private\",\"Succeeded\":true}")!.AsObject(),
                JsonNode.Parse("{\"EmpireIndex\":1,\"Round\":1,\"Turn\":301,\"ToolName\":\"map_atlas\",\"ArgumentsJson\":\"private\",\"Succeeded\":true}")!.AsObject(),
                JsonNode.Parse("{\"EmpireIndex\":0,\"Round\":1,\"Turn\":301,\"ToolName\":\"city_queue\",\"ArgumentsJson\":\"private\",\"Succeeded\":true}")!.AsObject()
            }, new HashSet<long> { 1 });
            Check(filtered.Count == 1 && ObserverJson.GetStrOrNull(filtered[0], "ToolName") == "map_ping" &&
                  !filtered[0].ContainsKey("ArgumentsJson"),
                "case_recording preserves map_ping, filters map_atlas and other seats");

            // 4. ChroniclePort: Identity, ValidateGridIndices, Metric.
            var unmodDoc = (JsonObject)doc.DeepClone();
            ((JsonObject)unmodDoc["Plan"]!).Remove("Players");
            var ident = ChroniclePort.Identity(unmodDoc);
            Check(ident["SourceSha256"]!.GetValue<string>() == sha, "chronicle Identity valid");
            ChroniclePort.ValidateGridIndices(JsonNode.Parse("[{\"TileIndex\":0},{\"TileIndex\":1}]")!.AsArray());
            var mView = JsonNode.Parse("{\"Meta\":{\"EmpireIndex\":1,\"Turn\":300,\"LoadId\":\"demo\",\"SandboxFrame\":14,\"OwnFame\":120},\"Economy\":{\"MoneyStockExact\":55.5,\"Resources\":[{\"ObservedLicenses\":3,\"ObservedDelivery\":1}]},\"EraAndCulture\":{\"CurrentEraIndex\":2,\"CurrentFactionName\":\"TestCiv\"},\"Diplomacy\":{\"NumberOfWars\":0,\"MajorRelations\":[{\"IsAtWar\":true}]}}")!.AsObject();
            var metric = ChroniclePort.Metric(mView);
            Check(metric["WarCounter"]!.GetValue<long>() == 0 && metric["Wars"]!.GetValue<long>() == 1 &&
                  metric["Shortfall"]!.GetValue<long>() == 1,
                "chronicle Metric separates WarCounter vs Wars and computes Shortfall");
        }
        finally
        {
            if (Directory.Exists(tmp)) Directory.Delete(tmp, recursive: true);
        }

        RunExportWatchTests(Check);
        RunRecordWatchTests(Check);
        RunCaseAndLiveTests(Check);
        RunProjectionTests(Check);
        Console.WriteLine($"OBSERVER SELF-TEST SUMMARY: {passed} passed, {failed} failed");
        return failed == 0 ? 0 : 1;
    }
}
