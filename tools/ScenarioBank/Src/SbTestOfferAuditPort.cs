using System.Text.Json;
using System.Text.Json.Nodes;

namespace HumankindArena.ScenarioBank;

/// <summary>
/// C# port of tools/ScenarioBank/test_offer_audit.py exercising OfferAuditPort.
/// Verifies all 13 wire-menu, receipt-binding, transport, collision-suffix, InvalidToolBatch,
/// empty-model, turn-zero, reasoning-effort, and terminal-turn-marker invariants.
/// </summary>
public static class SbTestOfferAuditPort
{
    private const int NegOne = 0 - 1;

    private sealed class Fixture
    {
        public string Root { get; }
        public string Folder { get; set; }
        public JsonObject ToolRow { get; set; }
        public JsonObject CallRow { get; set; }
        public JsonObject Body { get; set; }
        public JsonObject Manifest { get; set; }

        public Fixture()
        {
            Root = ScenarioJson.CreatePhysicalTempDir("sb_test_offer_");
            Folder = Path.Combine(Root, "turns", "turn_0013", "empire_1");
            Directory.CreateDirectory(Folder);
            ToolRow = new JsonObject
            {
                ["ProviderCallSequence"] = 1,
                ["Turn"] = 13,
                ["EmpireIndex"] = 1,
                ["Round"] = 1,
                ["ToolName"] = "map_hex",
                ["ToolCallId"] = "never-output",
                ["ArgumentsJson"] = "{\"note\":\"private\"}",
                ["Succeeded"] = true
            };
            CallRow = new JsonObject
            {
                ["ActiveTools"] = new JsonArray("map_hex", "view_panel"),
                ["ActiveToolCount"] = 2,
                ["ExcludedTools"] = new JsonObject { ["other"] = "hidden" },
                ["CallSequence"] = 1,
                ["Turn"] = 13,
                ["EmpireIndex"] = 1,
                ["Round"] = 1,
                ["CallIndexWithinTurn"] = 1,
                ["ReturnedToolDigests"] = new JsonArray(Digest(ToolRow)),
                ["RequestedModel"] = "test",
                ["ServedModel"] = "test",
                ["MaxOutputTokens"] = 10,
                ["ReasoningEffort"] = "sample",
                ["Succeeded"] = true,
                ["HttpStatusCode"] = 200,
                ["StreamRequested"] = false,
                ["SseChunkCount"] = 0,
                ["TtftMs"] = null,
                ["Attempts"] = 1,
                ["ParseSucceeded"] = true
            };
            Body = new JsonObject
            {
                ["model"] = "test",
                ["reasoning_effort"] = "sample",
                ["max_tokens"] = 10,
                ["stream"] = false,
                ["tools"] = new JsonArray(
                    new JsonObject { ["type"] = "function", ["function"] = new JsonObject { ["name"] = "map_hex" } },
                    new JsonObject { ["type"] = "function", ["function"] = new JsonObject { ["name"] = "view_panel" } }),
                ["messages"] = new JsonArray(new JsonObject { ["role"] = "user", ["content"] = "private" })
            };
            Manifest = new JsonObject
            {
                ["FirstRecordedTurn"] = 13,
                ["LastRecordedTurn"] = 13,
                ["NumberOfMajorEmpires"] = 2,
                ["Status"] = "Completed",
                ["TotalTurnsCompleted"] = 1,
                ["TotalLlmCalls"] = 1,
                ["TotalToolCalls"] = 1
            };
        }

        public void Write(bool omitTools = false)
        {
            PutJson(Path.Combine(Root, "match_manifest.json"), Manifest);
            PutJson(Path.Combine(Root, "llm_calls.jsonl"), CallRow);
            PutJson(Path.Combine(Folder, "call_01_meta.json"), CallRow);
            PutJson(Path.Combine(Folder, "call_01_request.json"), Body);
            if (omitTools)
                File.WriteAllBytes(Path.Combine(Root, "tool_calls.jsonl"), Array.Empty<byte>());
            else
                PutJson(Path.Combine(Root, "tool_calls.jsonl"), ToolRow);
        }

        public void Dispose()
        {
            if (Directory.Exists(Root)) Directory.Delete(Root, recursive: true);
        }
    }

    public static int RunSelfTest(string repoRoot)
    {
        _ = repoRoot;
        int passed = 0;

        WithFixture(TestPrivateInputNotExported); passed++;
        WithFixture(TestUnmatchedResponseNotCountedAsCalled); passed++;
        WithFixture(TestCrossedSeatAndStaleArguments); passed++;
        WithFixture(TestOutsideMenu); passed++;
        WithFixture(TestHiddenStreamAndMissingTransportAreRejected); passed++;
        WithFixture(TestHistoricalRecordsNeedExplicitBoundary); passed++;
        WithFixture(TestIncompleteOrReplacedArtifact); passed++;
        WithFixture(TestCollidingCallIndexResolvedBySeqSuffix); passed++;
        WithFixture(TestInvalidToolBatchNotCountedAsReceipts); passed++;
        WithFixture(TestEmptyOrNonStringModelRejected); passed++;
        WithFixture(TestTurnZeroArchivePasses); passed++;
        WithFixture(TestEmptyReasoningEffortMatchesOmittedRequestKey); passed++;
        WithFixture(TestTerminalEndMarkerLastRecordedTurnPlusOne); passed++;

        Console.WriteLine($"SbTestOfferAuditPort self-test: {passed}/13 passed");
        return 0;
    }

    private static void WithFixture(Action<Fixture> test)
    {
        var f = new Fixture();
        try { test(f); }
        finally { f.Dispose(); }
    }

    private static JsonElement El(JsonObject obj)
    {
        using var doc = JsonDocument.Parse(obj.ToJsonString(ScenarioJson.CompactJson));
        return doc.RootElement.Clone();
    }

    private static string Digest(JsonObject toolRow) => ControlAuditPort.ToolDigest(El(toolRow));

    private static void PutJson(string path, JsonObject obj) =>
        File.WriteAllText(path, obj.ToJsonString(ScenarioJson.CompactJson) + "\n", ScenarioJson.Utf8NoBom);

    private static void PutJsonl(string path, IEnumerable<JsonObject> items) =>
        File.WriteAllText(path, string.Concat(items.Select(x => x.ToJsonString(ScenarioJson.CompactJson) + "\n")), ScenarioJson.Utf8NoBom);

    private static void ExpectInvalidData(Action act, string msg, string? expectedCode = null)
    {
        try { act(); }
        catch (InvalidDataException ex)
        {
            if (expectedCode != null)
                ScenarioJson.Check(ex.Message == expectedCode, $"{msg} (expected '{expectedCode}', got '{ex.Message}')");
            return;
        }
        throw new InvalidOperationException("Expected InvalidDataException: " + msg);
    }

    private static void TestPrivateInputNotExported(Fixture f)
    {
        f.Write();
        var x = OfferAuditPort.Inspect(f.Root);
        ScenarioJson.Check(x.UniqueTools == 3 && x.Offered == 2 && x.WithReceipt == 1 && x.EverSucceeded == 1,
            "summary tool counts");
        ScenarioJson.Check(x.AllReceipted && x.NonStreaming == 1, "AllReceipted & NonStreaming");
        string serialized = JsonSerializer.Serialize(x);
        foreach (string secret in new[] { "private", "hidden", "never-output" })
            ScenarioJson.Check(!serialized.Contains(secret, StringComparison.Ordinal), $"secret '{secret}' leaked");
    }

    private static void TestUnmatchedResponseNotCountedAsCalled(Fixture f)
    {
        f.Manifest["TotalToolCalls"] = 0;
        f.Write(omitTools: true);
        var x = OfferAuditPort.Inspect(f.Root);
        ScenarioJson.Check(!x.AllReceipted && x.WithReceipt == 0, "unmatched call must not be receipted");
        ScenarioJson.Check(x.UnmatchedResponses.Count == 1 &&
                           x.UnmatchedResponses[0] == new OfferAuditPort.MissingCallInfo(13, 1, 1, 1),
            "unmatched response coordinates");
    }

    private static void TestCrossedSeatAndStaleArguments(Fixture f)
    {
        (string Key, JsonNode Val)[] muts =
        {
            ("EmpireIndex", JsonValue.Create(0)!),
            ("Round", JsonValue.Create(2)!),
            ("Turn", JsonValue.Create(14)!),
            ("ArgumentsJson", JsonValue.Create("{}")!),
            ("ProviderCallSequence", JsonValue.Create(2)!)
        };
        foreach (var (key, val) in muts)
        {
            JsonNode? old = f.ToolRow[key]?.DeepClone();
            f.ToolRow[key] = val.DeepClone();
            f.Write();
            ExpectInvalidData(() => OfferAuditPort.Inspect(f.Root), $"mutated {key} must fail");
            f.ToolRow[key] = old;
        }
    }

    private static void TestOutsideMenu(Fixture f)
    {
        f.ToolRow["ToolName"] = "other";
        f.CallRow["ReturnedToolDigests"] = new JsonArray(Digest(f.ToolRow));
        f.Write();
        var res = OfferAuditPort.Inspect(f.Root);
        ScenarioJson.Check(!res.AllReceipted && res.WithReceipt == 0, "outside-menu call not counted as receipt");
        ScenarioJson.Check(res.OutsideMenu.Count == 1 && res.OutsideMenu.TryGetValue("Successful", out int s) && s == 1,
            "outside-menu bucket");
    }

    private static void TestHiddenStreamAndMissingTransportAreRejected(Fixture f)
    {
        (string Key, JsonNode? Val)[] rowMuts =
        {
            ("StreamRequested", null),
            ("StreamRequested", JsonValue.Create(true)),
            ("SseChunkCount", JsonValue.Create(1)),
            ("TtftMs", JsonValue.Create(0)),
            ("ActiveTools", new JsonArray("view_panel", "map_hex")),
            ("ActiveToolCount", JsonValue.Create(3)),
            ("ActiveToolCount", JsonValue.Create(true)),
            ("ExcludedTools", new JsonObject { ["map_hex"] = "x" }),
            ("ServedModel", JsonValue.Create("other"))
        };
        foreach (var (key, val) in rowMuts)
        {
            var row = f.CallRow.DeepClone().AsObject();
            row[key] = val?.DeepClone();
            ExpectInvalidData(() => OfferAuditPort.Palette(El(row), El(f.Body), false), $"row.{key} rejected");
        }
        (string Key, JsonNode Val)[] bodyMuts =
        {
            ("stream", JsonValue.Create(true)!),
            ("stream", JsonValue.Create(0)!),
            ("stream_options", new JsonObject()),
            ("tools", new JsonArray())
        };
        foreach (var (key, val) in bodyMuts)
        {
            var body = f.Body.DeepClone().AsObject();
            body[key] = val.DeepClone();
            ExpectInvalidData(() => OfferAuditPort.Palette(El(f.CallRow), El(body), false), $"body.{key} rejected");
        }
    }

    private static void TestHistoricalRecordsNeedExplicitBoundary(Fixture f)
    {
        f.Body["stream"] = true;
        f.Body["stream_options"] = new JsonObject { ["include_usage"] = true };
        f.CallRow.Remove("StreamRequested");
        f.CallRow["SseChunkCount"] = 11;
        f.CallRow["TtftMs"] = 30;
        f.Write();
        ExpectInvalidData(() => OfferAuditPort.Inspect(f.Root), "legacy stream without boundary rejected");
        ScenarioJson.Check(OfferAuditPort.Inspect(f.Root, 13).LegacyStreaming == 1, "legacy boundary 13 accepted");
        foreach (int limit in new[] { 0, 12, 14 })
            ExpectInvalidData(() => OfferAuditPort.Inspect(f.Root, limit), $"bad legacy limit {limit}", "bad_legacy_range");
    }

    private static void TestIncompleteOrReplacedArtifact(Fixture f)
    {
        f.Write();
        string metaPath = Path.Combine(f.Folder, "call_01_meta.json");
        File.WriteAllText(metaPath, "{\"x\":1,\"x\":2}", ScenarioJson.Utf8NoBom);
        ExpectInvalidData(() => OfferAuditPort.Inspect(f.Root), "duplicate keys in meta rejected");
        File.WriteAllText(metaPath, "{\"Turn\":13}", ScenarioJson.Utf8NoBom);
        ExpectInvalidData(() => OfferAuditPort.Inspect(f.Root), "replaced meta rejected", "metadata_changed");
        f.Manifest["Status"] = "Running";
        f.Write();
        ExpectInvalidData(() => OfferAuditPort.Inspect(f.Root), "Running manifest rejected", "not_complete");
    }

    private static void TestCollidingCallIndexResolvedBySeqSuffix(Fixture f)
    {
        var r1 = f.ToolRow.DeepClone().AsObject();
        r1["ProviderCallSequence"] = 1; r1["Round"] = 21; r1["ToolName"] = "map_hex"; r1["ToolCallId"] = "c1";
        var r2 = f.ToolRow.DeepClone().AsObject();
        r2["ProviderCallSequence"] = 2; r2["Round"] = 1; r2["ToolName"] = "view_panel"; r2["ToolCallId"] = "c2";
        var c1 = f.CallRow.DeepClone().AsObject();
        c1["CallSequence"] = 1; c1["Round"] = 21; c1["CallIndexWithinTurn"] = 21;
        c1["ReturnedToolDigests"] = new JsonArray(Digest(r1));
        var c2 = f.CallRow.DeepClone().AsObject();
        c2["CallSequence"] = 2; c2["Round"] = 1; c2["CallIndexWithinTurn"] = 21;
        c2["ReturnedToolDigests"] = new JsonArray(Digest(r2));
        var m = f.Manifest.DeepClone().AsObject();
        m["TotalLlmCalls"] = 2; m["TotalToolCalls"] = 2;

        PutJson(Path.Combine(f.Root, "match_manifest.json"), m);
        PutJsonl(Path.Combine(f.Root, "llm_calls.jsonl"), new[] { c1, c2 });
        PutJsonl(Path.Combine(f.Root, "tool_calls.jsonl"), new[] { r1, r2 });
        PutJson(Path.Combine(f.Folder, "call_21_meta.json"), c1);
        PutJson(Path.Combine(f.Folder, "call_21_request.json"), f.Body);
        string seqMeta = Path.Combine(f.Folder, "call_21_seq000002_meta.json");
        string seqReq = Path.Combine(f.Folder, "call_21_seq000002_request.json");
        PutJson(seqMeta, c2);
        PutJson(seqReq, f.Body);

        var res = OfferAuditPort.Inspect(f.Root);
        ScenarioJson.Check(res.Calls == 2 && res.Receipts == 2 && res.WithReceipt == 2 &&
                           res.EverSucceeded == 2 && res.InvalidBatchCalls == 0 && res.AllReceipted,
            "colliding call index resolved by seq suffix");

        File.Delete(seqMeta);
        File.Delete(seqReq);
        ExpectInvalidData(() => OfferAuditPort.Inspect(f.Root), "missing seq suffix collides", "call_identity");

        if (!TrySymlink(seqMeta, Path.Combine(f.Folder, "call_21_meta.json"))) return;
        ExpectInvalidData(() => OfferAuditPort.Inspect(f.Root), "symlinked seq meta rejected", "file");
        File.Delete(seqMeta);
        PutJson(seqMeta, c2);
        if (!TrySymlink(seqReq, Path.Combine(f.Folder, "call_21_request.json"))) return;
        ExpectInvalidData(() => OfferAuditPort.Inspect(f.Root), "symlinked seq req rejected", "file");
    }

    private static bool TrySymlink(string link, string target)
    {
        try { File.CreateSymbolicLink(link, target); return true; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or PlatformNotSupportedException) { return false; }
    }

    private static void TestInvalidToolBatchNotCountedAsReceipts(Fixture f)
    {
        var rIn = f.ToolRow.DeepClone().AsObject();
        rIn["ToolName"] = "map_hex"; rIn["ToolCallId"] = "in-1"; rIn["Succeeded"] = false; rIn["ErrorCode"] = "InvalidToolBatch";
        var rOut = f.ToolRow.DeepClone().AsObject();
        rOut["ToolName"] = "other"; rOut["ToolCallId"] = "out-1"; rOut["Succeeded"] = false; rOut["ErrorCode"] = "InvalidToolBatch";
        var cMixed = f.CallRow.DeepClone().AsObject();
        cMixed["ParseSucceeded"] = false;
        cMixed["ReturnedToolDigests"] = new JsonArray(Digest(rIn), Digest(rOut));
        var m2 = f.Manifest.DeepClone().AsObject();
        m2["TotalLlmCalls"] = 1; m2["TotalToolCalls"] = 2;

        PutJson(Path.Combine(f.Root, "match_manifest.json"), m2);
        PutJsonl(Path.Combine(f.Root, "llm_calls.jsonl"), new[] { cMixed });
        PutJsonl(Path.Combine(f.Root, "tool_calls.jsonl"), new[] { rIn, rOut });
        PutJson(Path.Combine(f.Folder, "call_01_meta.json"), cMixed);
        PutJson(Path.Combine(f.Folder, "call_01_request.json"), f.Body);

        var mixed = OfferAuditPort.Inspect(f.Root);
        ScenarioJson.Check(!mixed.AllReceipted && mixed.Receipts == 0 && mixed.WithReceipt == 0 &&
                           mixed.EverSucceeded == 0 && mixed.InvalidBatchCalls == 1 &&
                           mixed.OutsideMenu.TryGetValue("Rejected", out int rej) && rej == 1 &&
                           mixed.UnmatchedResponses.Count == 0,
            "mixed InvalidToolBatch classification");

        var rIn2 = f.ToolRow.DeepClone().AsObject();
        rIn2["ToolName"] = "view_panel"; rIn2["ToolCallId"] = "in-2"; rIn2["Succeeded"] = false; rIn2["ErrorCode"] = "InvalidToolBatch";
        var cPure = f.CallRow.DeepClone().AsObject();
        cPure["ParseSucceeded"] = false;
        cPure["ReturnedToolDigests"] = new JsonArray(Digest(rIn), Digest(rIn2));
        PutJsonl(Path.Combine(f.Root, "llm_calls.jsonl"), new[] { cPure });
        PutJsonl(Path.Combine(f.Root, "tool_calls.jsonl"), new[] { rIn, rIn2 });
        PutJson(Path.Combine(f.Folder, "call_01_meta.json"), cPure);

        var pure = OfferAuditPort.Inspect(f.Root);
        ScenarioJson.Check(pure.AllReceipted && pure.Receipts == 0 && pure.WithReceipt == 0 &&
                           pure.EverSucceeded == 0 && pure.InvalidBatchCalls == 2 && pure.OutsideMenu.Count == 0,
            "pure InvalidToolBatch classification");

        (bool? ParseOk, bool Succeeded)[] badCombos = { (true, false), (false, true), (true, true), (null, false) };
        foreach (var (parseOk, succeeded) in badCombos)
        {
            var badR = rIn.DeepClone().AsObject();
            badR["Succeeded"] = succeeded;
            var badC = f.CallRow.DeepClone().AsObject();
            badC["ParseSucceeded"] = parseOk.HasValue ? JsonValue.Create(parseOk.Value) : null;
            badC["ReturnedToolDigests"] = new JsonArray(Digest(badR));
            var m1 = f.Manifest.DeepClone().AsObject();
            m1["TotalLlmCalls"] = 1; m1["TotalToolCalls"] = 1;
            PutJson(Path.Combine(f.Root, "match_manifest.json"), m1);
            PutJsonl(Path.Combine(f.Root, "llm_calls.jsonl"), new[] { badC });
            PutJsonl(Path.Combine(f.Root, "tool_calls.jsonl"), new[] { badR });
            PutJson(Path.Combine(f.Folder, "call_01_meta.json"), badC);
            ExpectInvalidData(() => OfferAuditPort.Inspect(f.Root), "InvalidToolBatch flag combo rejected", "tool_binding");
        }
    }

    private static void TestEmptyOrNonStringModelRejected(Fixture f)
    {
        JsonNode?[] badModels = { JsonValue.Create(""), JsonValue.Create("   "), JsonValue.Create("\t\n"), null, JsonValue.Create(123) };
        foreach (JsonNode? bad in badModels)
        {
            var row = f.CallRow.DeepClone().AsObject();
            var body = f.Body.DeepClone().AsObject();
            row["RequestedModel"] = bad?.DeepClone();
            row["ServedModel"] = bad?.DeepClone();
            body["model"] = bad?.DeepClone();
            ExpectInvalidData(() => OfferAuditPort.Palette(El(row), El(body), false), "bad model rejected", "provider");
        }
        var omitRow = f.CallRow.DeepClone().AsObject();
        var omitBody = f.Body.DeepClone().AsObject();
        omitRow["RequestedModel"] = null;
        omitRow["ServedModel"] = null;
        omitBody.Remove("model");
        ExpectInvalidData(() => OfferAuditPort.Palette(El(omitRow), El(omitBody), false), "omitted model rejected", "provider");
    }

    private static void TestTurnZeroArchivePasses(Fixture f)
    {
        f.Folder = Path.Combine(f.Root, "turns", "turn_0000", "empire_1");
        Directory.CreateDirectory(f.Folder);
        f.Manifest["FirstRecordedTurn"] = 0;
        f.Manifest["LastRecordedTurn"] = 0;
        f.Manifest["TotalTurnsCompleted"] = 1;
        f.ToolRow["Turn"] = 0;
        f.CallRow["Turn"] = 0;
        f.CallRow["ReturnedToolDigests"] = new JsonArray(Digest(f.ToolRow));
        f.Write();
        var res = OfferAuditPort.Inspect(f.Root);
        ScenarioJson.Check(res.FirstTurn == 0 && res.LastTurn == 0 && res.Calls == 1 && res.Receipts == 1 &&
                           res.WithReceipt == 1 && res.EverSucceeded == 1 && res.InvalidBatchCalls == 0 && res.AllReceipted,
            "turn zero archive passes");
        f.Manifest["FirstRecordedTurn"] = NegOne;
        f.Write();
        ExpectInvalidData(() => OfferAuditPort.Inspect(f.Root), "negative FirstRecordedTurn rejected", "bad_integer");
    }

    private static void TestEmptyReasoningEffortMatchesOmittedRequestKey(Fixture f)
    {
        (bool Present, JsonNode? ReqVal, JsonNode? RowVal)[] good =
        {
            (false, null, JsonValue.Create("")),
            (true, null, JsonValue.Create("")),
            (true, JsonValue.Create(""), null),
            (true, JsonValue.Create(""), JsonValue.Create(""))
        };
        foreach (var (present, reqVal, rowVal) in good)
        {
            var row = f.CallRow.DeepClone().AsObject();
            row["ReasoningEffort"] = rowVal?.DeepClone();
            var body = f.Body.DeepClone().AsObject();
            if (present) body["reasoning_effort"] = reqVal?.DeepClone();
            else body.Remove("reasoning_effort");
            OfferAuditPort.Palette(El(row), El(body), false);
        }
        (JsonNode Req, JsonNode Row)[] bad =
        {
            (JsonValue.Create("high")!, JsonValue.Create("")!),
            (JsonValue.Create("")!, JsonValue.Create("high")!),
            (JsonValue.Create(0)!, JsonValue.Create("")!),
            (JsonValue.Create(false)!, JsonValue.Create("")!),
            (JsonValue.Create("")!, JsonValue.Create(0)!)
        };
        foreach (var (req, rowVal) in bad)
        {
            var row = f.CallRow.DeepClone().AsObject();
            row["ReasoningEffort"] = rowVal.DeepClone();
            var body = f.Body.DeepClone().AsObject();
            body["reasoning_effort"] = req.DeepClone();
            ExpectInvalidData(() => OfferAuditPort.Palette(El(row), El(body), false), "mismatched reasoning_effort", "provider");
        }
    }

    private static void TestTerminalEndMarkerLastRecordedTurnPlusOne(Fixture f)
    {
        f.Manifest["FirstRecordedTurn"] = 13;
        f.Manifest["LastRecordedTurn"] = 14;
        f.Manifest["TotalTurnsCompleted"] = 1;
        f.Write();
        var res = OfferAuditPort.Inspect(f.Root);
        ScenarioJson.Check(res.FirstTurn == 13 && res.LastTurn == 13 && res.Calls == 1 && res.AllReceipted,
            "LastRecordedTurn == last + 1 accepted");
        f.Manifest["LastRecordedTurn"] = 15;
        f.Write();
        ExpectInvalidData(() => OfferAuditPort.Inspect(f.Root), "LastRecordedTurn == last + 2 rejected", "not_complete");
        f.Manifest["LastRecordedTurn"] = 14;
        f.CallRow["Turn"] = 14;
        f.ToolRow["Turn"] = 14;
        f.CallRow["ReturnedToolDigests"] = new JsonArray(Digest(f.ToolRow));
        string folder14 = Path.Combine(f.Root, "turns", "turn_0014", "empire_1");
        Directory.CreateDirectory(folder14);
        PutJson(Path.Combine(folder14, "call_01_meta.json"), f.CallRow);
        PutJson(Path.Combine(folder14, "call_01_request.json"), f.Body);
        f.Write();
        ExpectInvalidData(() => OfferAuditPort.Inspect(f.Root), "call past completed turn rejected", "call_identity");
    }
}
