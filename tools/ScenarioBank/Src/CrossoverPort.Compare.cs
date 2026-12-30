using System.Text.Json.Nodes;

namespace HumankindArena.ScenarioBank;

public static partial class CrossoverPort
{
    public sealed record ArmOutcomes(
        Dictionary<int, Dictionary<string, double?>> Before,
        Dictionary<int, Dictionary<string, double?>> After);

    private static void LocalFileNoSymlink(string path)
    {
        ScenarioJson.Require(File.Exists(path), "Indirect, incomplete or missing seat evidence");
        ScenarioJson.NoSymlink(path);
        string? p1 = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(p1)) ScenarioJson.NoSymlink(p1);
        string? p2 = !string.IsNullOrEmpty(p1) ? Path.GetDirectoryName(p1) : null;
        if (!string.IsNullOrEmpty(p2)) ScenarioJson.NoSymlink(p2);
    }

    private static byte[] ReadGzipLocal(string path)
    {
        LocalFileNoSymlink(path);
        return ScenarioJson.DecompressGzipNoSymlink(path);
    }

    public static List<string>? BuildHistory(string runDir, JsonObject refDoc, bool openingOnly = false)
    {
        JsonObject? start = ScenarioJson.GetObj(refDoc, "Build");
        if (!ValidBuild(start)) return null;
        ScenarioJson.IsExactInt(refDoc["Turn"], out long startTurn);
        ScenarioJson.IsExactInt(refDoc["StopTurn"], out long stopTurn);
        long[] turns = openingOnly ? new[] { startTurn } : new[] { startTurn, stopTurn };
        foreach (long t in turns)
        {
            string obsPath = Path.Combine(runDir, "scenario", "turns", $"turn_{t:D4}", "observation.json");
            JsonObject marker = ScenarioJson.ReadStrictObject(obsPath);
            ScenarioJson.Require(SameValue(ScenarioJson.Prop(marker, "Modules"), start!["Game"]),
                "Different loaded game modules at the boundary");
        }
        var values = new List<string> { Signature(start) };
        string contPath = Path.Combine(runDir, "trial_continuations.jsonl");
        if (File.Exists(contPath))
        {
            List<JsonObject> rest = ScenarioJson.ReadJsonLines(contPath);
            ScenarioJson.Require(rest.Count > 0, "Invalid continuation record or different game modules");
            foreach (JsonObject row in rest)
            {
                JsonObject? rb = ScenarioJson.GetObj(row, "Build");
                ScenarioJson.Require(
                    ValidBuild(rb) &&
                    ScenarioJson.IsExactInt(row["Turn"], out long rt) && rt >= startTurn && rt < stopTurn &&
                    SameValue(rb!["Game"], start!["Game"]),
                    "Invalid continuation record or different game modules");
                values.Add(Signature(rb));
            }
        }
        return values;
    }

    public static (string TextSig, string ToolsSig, bool RequestBound) ObservedOpening(
        string reqPath, IReadOnlyList<JsonObject> seatCalls, int seat, JsonObject refDoc, string model, JsonObject? manifest = null)
    {
        ScenarioJson.IsExactInt(refDoc["Turn"], out long startTurn);
        var first = seatCalls.Where(c =>
            ScenarioJson.IsExactInt(c["Turn"], out long ct) && ct == startTurn &&
            ScenarioJson.IsExactInt(c["Round"], out long cr) && cr == 1 &&
            ScenarioJson.IsExactInt(c["SubPhaseIndex"], out long cs) && cs == 1 &&
            ScenarioJson.GetStrOrNull(c, "PhaseKind") == "Interactive").ToList();
        ScenarioJson.Require(first.Count == 1 && ScenarioJson.IsExactInt(first[0]["EmpireIndex"], out long fe) && fe == seat,
            "Ambiguous opening call");
        LocalFileNoSymlink(reqPath);
        byte[] raw = ScenarioJson.ReadAllBytesNoSymlink(reqPath);
        JsonObject body = ScenarioJson.ReadStrictObjectFromBytes(raw);
        var (textSig, toolsSig) = OpeningRequest(body, model, manifest);
        JsonObject row = first[0];
        if (!ScenarioJson.IsExactInt(refDoc["FingerprintVersion"], out long fpv) || fpv != BankPort.FingerprintVersion ||
            string.IsNullOrEmpty(ScenarioJson.GetStrOrNull(row, "RequestSha256")))
            return (textSig, toolsSig, false);

        JsonArray toolsArr = ScenarioJson.GetArr(body, "tools") ?? new JsonArray();
        var names = toolsArr.OfType<JsonObject>()
            .Where(t => ScenarioJson.GetStrOrNull(t, "type") == "function")
            .Select(t => ScenarioJson.GetStrOrNull(ScenarioJson.GetObj(t, "function"), "name") ?? string.Empty)
            .ToList();
        var active = (ScenarioJson.GetArr(row, "ActiveTools") ?? new JsonArray())
            .Select(n => ScenarioJson.IsStr(n, out string s) ? s : string.Empty).ToList();
        long? minSeq = null;
        foreach (JsonObject sc in seatCalls)
        {
            if (!ScenarioJson.IsExactInt(sc["CallSequence"], out long seqVal)) continue;
            if (!minSeq.HasValue || seqVal < minSeq.Value) minSeq = seqVal;
        }
        string parent = Path.GetDirectoryName(reqPath)!;
        bool hasDupSeq = Directory.EnumerateFiles(parent, "call_01_seq*_request.json").Any();
        ScenarioJson.Require(
            ScenarioJson.IsExactInt(row["CallIndexWithinTurn"], out long idx) && idx == 1 &&
            minSeq.HasValue && ScenarioJson.IsExactInt(row["CallSequence"], out long rSeq) && rSeq == minSeq.Value &&
            !hasDupSeq &&
            ScenarioJson.GetStrOrNull(row, "RequestSha256") == ScenarioJson.Sha256HexUpper(raw) &&
            names.SequenceEqual(active) &&
            ScenarioJson.IsExactInt(row["ActiveToolCount"], out long atc) && atc == names.Count && names.Count == toolsArr.Count &&
            names.Distinct(StringComparer.Ordinal).Count() == names.Count,
            "Initial request does not match the recorded seat");
        return (textSig, toolsSig, true);
    }

    public static bool CurrentEvidence(string runDir, JsonObject refDoc, JsonObject summary, string repoRoot)
    {
        string release = BankPort.ReadReleaseVersion(repoRoot);
        JsonObject ctrl = ScenarioJson.GetObj(summary, "ControlEvidence") ?? new JsonObject();
        JsonObject rcpt = ScenarioJson.GetObj(summary, "ReceiptIntegrity") ?? new JsonObject();
        JsonNode? disc = ScenarioJson.Prop(ctrl, "Discrepancies");
        bool noDisc = disc == null || (disc is JsonArray da && da.Count == 0) || (disc is JsonObject doj && doj.Count == 0);
        if (!ScenarioJson.IsExactInt(refDoc["FingerprintVersion"], out long fpv) || fpv != BankPort.FingerprintVersion ||
            !ValidBuild(ScenarioJson.GetObj(refDoc, "Build")) ||
            !ScenarioJson.GetBoolOrFalse(summary, "ReachedStop") ||
            !ScenarioJson.GetBoolOrFalse(ctrl, "ControlEvidenceComplete") ||
            !ScenarioJson.GetBoolOrFalse(ctrl, "ProviderToolsLinked") ||
            ScenarioJson.GetStrOrNull(ctrl, "Mode") != "Bound" || !noDisc ||
            ScenarioJson.GetStrOrNull(rcpt, "Mode") != "Linked" ||
            !ScenarioJson.GetBoolOrFalse(rcpt, "Balanced"))
            return false;

        ScenarioJson.IsExactInt(refDoc["Turn"], out long start);
        ScenarioJson.IsExactInt(refDoc["StopTurn"], out long stop);
        JsonObject manifest = SharedManifestPort.ReadManifest(Path.Combine(runDir, "match_manifest.json"));
        ScenarioJson.IsExactInt(manifest["NumberOfMajorEmpires"], out long count);
        var opening = new List<string>();
        foreach (long t in new[] { start, stop })
        {
            string folder = Path.Combine(runDir, "scenario", "turns", $"turn_{t:D4}");
            string obsPath = Path.Combine(folder, "observation.json");
            LocalFileNoSymlink(obsPath);
            JsonObject marker = ScenarioJson.ReadStrictObject(obsPath);
            OutcomesPort.VerifyNotes(marker, refDoc, (int)count, t == stop);
            if (ScenarioJson.GetStrOrNull(marker, "PluginVersion") != release || !SameValue(ScenarioJson.Prop(marker, "Build"), refDoc["Build"]))
                return false;
            JsonArray hashes = ScenarioJson.GetArr(marker, "ArchiveSeatSha256") ?? throw new InvalidDataException("Incomplete boundary capture");
            ScenarioJson.Require(hashes.Count == count, "Incomplete boundary capture");
            var hList = new List<string>(hashes.Count);
            for (int i = 0; i < hashes.Count; i++)
            {
                string digest = ScenarioJson.IsStr(hashes[i], out string ds) ? ds : throw new InvalidDataException("Incomplete boundary capture");
                byte[] raw = ReadGzipLocal(Path.Combine(folder, $"empire_{i}", "human_view.json.gz"));
                ScenarioJson.Require(ScenarioJson.Sha256HexUpper(raw) == digest, "Modified boundary capture");
                JsonObject m = ScenarioJson.GetObj(ScenarioJson.ReadStrictObjectFromBytes(raw), "Meta")
                    ?? throw new InvalidDataException("Seat or bridge version differs at boundary");
                ScenarioJson.Require(ScenarioJson.IsExactInt(m["EmpireIndex"], out long ei) && ei == i &&
                    ScenarioJson.GetStrOrNull(m, "BridgeVersion") == release, "Seat or bridge version differs at boundary");
                hList.Add(digest);
            }
            if (t == start) opening = hList;
        }

        var players = (ScenarioJson.GetArr(refDoc, "Players") ?? throw new InvalidDataException("Missing participant seats"))
            .Select(n => TryReadSeatIndex(n, out int v) ? v : throw new InvalidDataException("Invalid participant seat")).ToHashSet();
        for (long t = start; t < stop; t++)
        {
            string proofPath = Path.Combine(runDir, "operator_control", $"turn_{t:D4}.json");
            LocalFileNoSymlink(proofPath);
            JsonObject proof = ScenarioJson.ReadStrictObject(proofPath);
            JsonObject wait = ScenarioJson.GetObj(proof, "ManualBattleWait") ?? new JsonObject();
            if (ScenarioJson.GetStrOrNull(proof, "PluginVersion") != release ||
                !ScenarioJson.GetBoolOrFalse(wait, "HookBound") || !ScenarioJson.GetBoolOrFalse(wait, "Enabled"))
                return false;
            JsonArray links = ScenarioJson.GetArr(proof, "ArchiveSeatSha256") ?? throw new InvalidDataException("Opening differs from the selected scenario");
            foreach (JsonObject link in links.OfType<JsonObject>())
            {
                ScenarioJson.Require(ScenarioJson.IsExactInt(link["Seat"], out long seat) && players.Contains((int)seat) &&
                    (t != start || ScenarioJson.GetStrOrNull(link, "Sha256") == opening[(int)seat]),
                    "Opening differs from the selected scenario");
                byte[] raw = ReadGzipLocal(Path.Combine(runDir, "turns", $"turn_{t:D4}", $"empire_{seat}", "human_view.json.gz"));
                JsonObject m = ScenarioJson.GetObj(ScenarioJson.ReadStrictObjectFromBytes(raw), "Meta")
                    ?? throw new InvalidDataException("Unbound player opening");
                ScenarioJson.Require(
                    ScenarioJson.GetBoolOrFalse(m, "IsAlive") &&
                    ScenarioJson.GetStrOrNull(m, "BridgeVersion") == release &&
                    ScenarioJson.IsExactInt(m["EmpireIndex"], out long ei) && ei == seat &&
                    ScenarioJson.IsExactInt(m["Turn"], out long mt) && mt == t &&
                    SameValue(m["LoadId"], refDoc["LoadId"]) && SameValue(m["GameId"], refDoc["GameId"]) &&
                    SameValue(m["SandboxFrame"], proof["SandboxFrame"]) &&
                    m.TryGetPropertyValue("WorldSeed", out JsonNode? ws) && ws == null &&
                    ScenarioJson.Sha256HexUpper(raw) == ScenarioJson.GetStrOrNull(link, "Sha256"),
                    "Unbound player opening");
            }
        }
        return true;
    }

    public static ArmOutcomes PlayerOutcomes(string runDir)
    {
        JsonObject refDoc = ScenarioJson.ReadStrictObject(Path.Combine(runDir, "scenario_reference.json"));
        JsonObject manifest = SharedManifestPort.ReadManifest(Path.Combine(runDir, "match_manifest.json"));
        long start = 0L, stop = 0L;
        ScenarioJson.Require(
            BankPort.ReadableFingerprint(refDoc["FingerprintVersion"]) &&
            ScenarioJson.IsExactInt(refDoc["Turn"], out start) &&
            ScenarioJson.IsExactInt(refDoc["StopTurn"], out stop) && stop > start &&
            ScenarioJson.GetBoolOrFalse(refDoc, "Verified") &&
            SameValue(manifest["GameId"], refDoc["GameId"]) &&
            ScenarioJson.GetStrOrNull(manifest, "Status") == "Completed" &&
            ScenarioJson.IsExactInt(manifest["TotalTurnsCompleted"], out long done) && done == stop - start,
            "a complete recorded experiment is required");
        ScenarioJson.IsExactInt(manifest["NumberOfMajorEmpires"], out long count);
        JsonObject summary = AuditPort.Summarize(runDir);
        JsonObject totals = ScenarioJson.GetObj(summary, "Totals") ?? new JsonObject();
        JsonArray playerTurns = ScenarioJson.GetArr(summary, "PlayerTurns") ?? new JsonArray();
        ScenarioJson.Require(
            ScenarioJson.IsExactInt(totals["ProviderErrors"], out long pe) && pe == 0 &&
            playerTurns.OfType<JsonObject>().All(x => ScenarioJson.IsExactInt(x["PlayerEndTurns"], out long et) && et > 0),
            "incomplete player decisions");

        string root = Path.Combine(runDir, "scenario");
        var openNote = ScenarioJson.ReadStrictObject(Path.Combine(root, "turns", $"turn_{start:D4}", "observation.json"));
        OutcomesPort.VerifyNotes(openNote, refDoc, (int)count, isResult: false);
        ScenarioJson.IsExactInt(openNote["SandboxFrame"], out long openFrame);
        var before = OutcomesPort.Group(root, (int)start, openNote, (int)openFrame, (int)count);

        var resNote = ScenarioJson.ReadStrictObject(Path.Combine(root, "turns", $"turn_{stop:D4}", "observation.json"));
        OutcomesPort.VerifyNotes(resNote, refDoc, (int)count, isResult: true);
        ScenarioJson.IsExactInt(resNote["SandboxFrame"], out long resFrame);
        var after = OutcomesPort.Group(root, (int)stop, resNote, (int)resFrame, (int)count);
        return new ArmOutcomes(before, after);
    }

    public static ArmOutcomes OpeningMeasures(string runDir, JsonObject refDoc, JsonObject summary)
    {
        JsonObject m = SharedManifestPort.ReadManifest(Path.Combine(runDir, "match_manifest.json"));
        ScenarioJson.IsExactInt(m["NumberOfMajorEmpires"], out long count);
        ScenarioJson.IsExactInt(refDoc["Turn"], out long first);
        ScenarioJson.IsExactInt(refDoc["StopTurn"], out long last);
        string root = Path.Combine(runDir, "scenario");
        ScenarioJson.Require(
            ScenarioJson.GetStrOrNull(m, "Status") == "PausedForPlayerInput" &&
            ScenarioJson.IsExactInt(summary["TurnsCompleted"], out long done) && done >= 0 && done < last - first &&
            ScenarioJson.IsExactInt(m["LastRecordedTurn"], out long lrt) && lrt == first + done &&
            !File.Exists(Path.Combine(root, "turns", $"turn_{last:D4}", "observation.json")),
            "Unexpected partial boundary");
        JsonObject note = ScenarioJson.ReadStrictObject(Path.Combine(root, "turns", $"turn_{first:D4}", "observation.json"));
        OutcomesPort.VerifyNotes(note, refDoc, (int)count, isResult: false);
        ScenarioJson.IsExactInt(note["SandboxFrame"], out long frame);
        return new ArmOutcomes(OutcomesPort.Group(root, (int)first, note, (int)frame, (int)count), new Dictionary<int, Dictionary<string, double?>>());
    }

    public static JsonObject Row(
        string runDir, int seat, string model, JsonObject refDoc, JsonObject summary,
        bool paused = false, JsonObject? manifest = null)
    {
        JsonObject? spec = ScenarioJson.GetObj(ManifestSpecs(manifest), model);
        if (spec == null) throw new InvalidDataException("Undeclared model in row");
        JsonNode? expectedEffort = ScenarioJson.Prop(spec, "ReasoningEffort");
        JsonNode? expectedMaxOut = spec["MaxOutputTokens"];
        ScenarioJson.IsExactInt(refDoc["Turn"], out long startTurn);
        ScenarioJson.IsExactInt(refDoc["StopTurn"], out long stopTurn);
        ScenarioJson.IsExactInt(summary["TurnsCompleted"], out long done);
        long observedStop = paused ? startTurn + done + 1 : stopTurn;

        var data = (ScenarioJson.GetArr(summary, "PlayerTurns") ?? new JsonArray()).OfType<JsonObject>()
            .Where(x => ScenarioJson.IsExactInt(x["Seat"], out long s) && s == seat).ToList();
        var dataTurns = data.Select(x => ScenarioJson.IsExactInt(x["Turn"], out long t) ? t : (0L - 1L)).ToHashSet();
        var expectedTurns = Enumerable.Range(0, Math.Max(0, (int)(observedStop - startTurn))).Select(i => startTurn + i).ToHashSet();
        string callsPath = Path.Combine(runDir, "llm_calls.jsonl");
        LocalFileNoSymlink(callsPath);
        var calls = ScenarioJson.ReadJsonLines(callsPath)
            .Where(r => ScenarioJson.IsExactInt(r["EmpireIndex"], out long ei) && ei == seat).ToList();

        bool turnOk = observedStop <= stopTurn && dataTurns.SetEquals(expectedTurns) && data.All(x =>
        {
            long t = ScenarioJson.IsExactInt(x["Turn"], out long tv) ? tv : (0L - 1L);
            long endTurns = ScenarioJson.IsExactInt(x["PlayerEndTurns"], out long ev) ? ev : 0L;
            long provErr = ScenarioJson.IsExactInt(x["ProviderErrors"], out long pv) ? pv : 1L;
            long cCnt = ScenarioJson.IsExactInt(x["Calls"], out long cv) ? cv : 0L;
            long hOk = ScenarioJson.IsExactInt(x["HttpOk"], out long hv) ? hv : 0L;
            var modKeys = (ScenarioJson.GetObj(x, "Models") ?? new JsonObject()).Select(kv => kv.Key).ToHashSet(StringComparer.Ordinal);
            var srvKeys = (ScenarioJson.GetObj(x, "Served") ?? new JsonObject()).Select(kv => kv.Key).ToHashSet(StringComparer.Ordinal);
            var tc = calls.Where(c => ScenarioJson.IsExactInt(c["Turn"], out long ct) && ct == t).ToList();
            bool protoOk = tc.All(c => SameValue(ScenarioJson.Prop(c, "ReasoningEffort"), expectedEffort) &&
                                       SameValue(c["MaxOutputTokens"], expectedMaxOut));
            return (endTurns >= 1 || (paused && t == observedStop - 1)) && provErr == 0 && cCnt == hOk &&
                   modKeys.Count == 1 && modKeys.Contains(model) && srvKeys.Count == 1 && srvKeys.Contains(model) && protoOk;
        });
        ScenarioJson.Require(turnOk, "Unfinished turn, unreported model or changed inference protocol");

        ConfirmJsonCalls(calls);
        string reqPath = Path.Combine(runDir, "turns", $"turn_{startTurn:D4}", $"empire_{seat}", "call_01_request.json");
        var (textSig, toolsSig, requestBound) = ObservedOpening(reqPath, calls, seat, refDoc, model, manifest);
        bool allInputsBound = RecordedInputs(runDir, seat, refDoc, model, calls, manifest);

        var turnCounts = calls.GroupBy(c => ScenarioJson.IsExactInt(c["Turn"], out long t) ? t : (0L - 1L))
            .ToDictionary(g => g.Key, g => (long)g.Count());
        var dataCounts = data.ToDictionary(
            d => ScenarioJson.IsExactInt(d["Turn"], out long t) ? t : (0L - 1L),
            d => ScenarioJson.IsExactInt(d["Calls"], out long c) ? c : 0L);
        ScenarioJson.Require(
            turnCounts.Count == dataCounts.Count &&
            turnCounts.All(kv => dataCounts.TryGetValue(kv.Key, out long dv) && dv == kv.Value) &&
            calls.All(r => TransportRecord(r, model, manifest)),
            "Inconsistent transport or retry receipts");

        int openMatches = calls.Count(r =>
            ScenarioJson.IsExactInt(r["Turn"], out long t) && t == startTurn &&
            ScenarioJson.IsExactInt(r["Round"], out long rn) && rn == 1 &&
            ScenarioJson.IsExactInt(r["SubPhaseIndex"], out long sp) && sp == 1 &&
            ScenarioJson.GetStrOrNull(r, "PhaseKind") == "Interactive");
        ScenarioJson.Require(
            openMatches == 1 && calls.Count == data.Sum(x => ScenarioJson.IsExactInt(x["Calls"], out long cv) ? cv : 0L) &&
            calls.All(r =>
                ScenarioJson.IsExactInt(r["CachedTokens"], out long cached) &&
                ScenarioJson.IsExactInt(r["PromptTokens"], out long prompt) &&
                ScenarioJson.IsExactInt(r["CompletionTokens"], out long comp) &&
                cached >= 0 && cached <= prompt && comp >= 0 &&
                ScenarioJson.IsNumber(r["TotalElapsedMs"], out double ms) && ms >= 0d),
            "Invalid usage or latency");

        var tools = ScenarioJson.ReadJsonLines(Path.Combine(runDir, "tool_calls.jsonl"))
            .Where(r => ScenarioJson.IsExactInt(r["EmpireIndex"], out long ei) && ei == seat &&
                        ScenarioJson.IsExactInt(r["Turn"], out long tn) && dataTurns.Contains(tn)).ToList();
        var orders = ScenarioJson.ReadJsonLines(Path.Combine(runDir, "action_audit.jsonl"))
            .Where(r => ScenarioJson.IsExactInt(r["EmpireIndex"], out long ei) && ei == seat &&
                        ScenarioJson.IsExactInt(r["Turn"], out long tn) && dataTurns.Contains(tn)).ToList();
        var tacCounts = new SortedDictionary<string, long>(StringComparer.Ordinal);
        foreach (JsonObject o in orders.Where(r => ScenarioJson.GetStrOrNull(r, "ActionType") == "battle_tactical" && AuditPort.Applied(r)))
        {
            string op = AuditPort.Tag(ScenarioJson.Prop(ScenarioJson.GetObj(o, "Parameters"), "operation"));
            tacCounts[op] = tacCounts.TryGetValue(op, out long prev) ? prev + 1 : 1;
        }
        var tacObj = new JsonObject();
        foreach (var kv in tacCounts) tacObj[kv.Key] = kv.Value;

        var times = calls.Select(r => { ScenarioJson.IsNumber(r["TotalElapsedMs"], out double ms); return ms; }).OrderBy(x => x).ToList();
        double rawMedian = times.Count % 2 == 1
            ? times[times.Count / 2]
            : (times[times.Count / 2 - 1] + times[times.Count / 2]) / 2.0;
        long medianMs = (long)Math.Round(rawMedian, MidpointRounding.ToEven);
        long p95Ms = (long)Math.Round(times[(int)Math.Ceiling(0.95 * times.Count) - 1], MidpointRounding.ToEven);
        long reportedUsageCalls = calls.LongCount(r => ScenarioJson.GetBoolOrFalse(r, "UsageReported"));
        long? reportedThinking = CompleteSumStrict(calls, "ReasoningTokens", "ReasoningUsageReported");
        long? reportedCache = CompleteSumStrict(calls, "CachedTokens", "CacheUsageReported");
        long promptSum = data.Sum(x => ReadExactLong(x["PromptTokens"]));
        long outputSum = data.Sum(x => ReadExactLong(x["OutputTokens"]));

        var result = new JsonObject
        {
            ["Model"] = model, ["Seat"] = seat,
            ["OpeningText"] = textSig, ["OpeningTools"] = toolsSig,
            ["OpeningRequestBound"] = requestBound, ["AllRequestsBound"] = allInputsBound,
            ["ConfirmedJsonCalls"] = calls.Count,
            ["Calls"] = data.Sum(x => ReadExactLong(x["Calls"])),
            ["Tools"] = data.Sum(x => ReadExactLong(x["Tools"])),
            ["Failures"] = data.Sum(x => ReadExactLong(x["Failures"])),
            ["Pending"] = data.Sum(x => ReadExactLong(x["Pending"])),
            ["AppliedOrders"] = data.Sum(x => ReadExactLong(x["AppliedOrders"])),
            ["PendingOrders"] = data.Sum(x => ReadExactLong(x["PendingOrders"])),
            ["RejectedOrders"] = data.Sum(x => ReadExactLong(x["RejectedOrders"])),
            ["DegradedGate"] = data.Sum(x => ReadExactLong(x["DegradedGate"])),
            ["PlayerEndTurns"] = data.Sum(x => ReadExactLong(x["PlayerEndTurns"])),
            ["PromptTokens"] = reportedUsageCalls == calls.Count ? JsonValue.Create(promptSum) : null,
            ["CachedTokens"] = reportedCache.HasValue ? JsonValue.Create(reportedCache.Value) : null,
            ["OutputTokens"] = reportedUsageCalls == calls.Count ? JsonValue.Create(outputSum) : null,
            ["RepeatedFailedReads"] = data.Sum(x => ReadExactLong(x["RepeatedFailedReads"])),
            ["ByTool"] = AuditPort.Counts(tools, "ToolName"),
            ["TacticalInputs"] = tacObj,
            ["ConfirmedOrders"] = AuditPort.Counts(orders.Where(AuditPort.Applied), "ActionType"),
            ["FailureBreakdown"] = AuditPort.Counts(tools.Where(t => !ScenarioJson.GetBoolOrFalse(t, "Succeeded")), "ErrorCode"),
            ["PendingByTool"] = AuditPort.Counts(tools.Where(t => ScenarioJson.GetBoolOrFalse(t, "PendingVerification")), "ToolName"),
            ["MedianMs"] = medianMs, ["P95Ms"] = p95Ms,
            ["ReportedThinkingTokens"] = reportedThinking.HasValue ? JsonValue.Create(reportedThinking.Value) : null,
            ["ReportedCacheTokens"] = reportedCache.HasValue ? JsonValue.Create(reportedCache.Value) : null,
            ["Retries"] = calls.Sum(r => ReadExactLong(r["Attempts"]) - 1),
            ["ReportedUsageCalls"] = reportedUsageCalls,
            ["TacticalReplyCalls"] = calls.LongCount(r => ScenarioJson.GetStrOrNull(r, "PhaseKind") == "WakeUp"),
            ["InvalidResponseCalls"] = calls.LongCount(r => ScenarioJson.IsBool(r["ParseSucceeded"], out bool ps) && !ps)
        };
        return result;
    }

    public static JsonObject CompareArms(IReadOnlyList<string> runDirs, string repoRoot, bool allowPaused = false, string? manifestPath = null) =>
        CompareArms(runDirs, repoRoot, allowPaused, LoadManifest(manifestPath), manifestIsDefault: string.IsNullOrEmpty(manifestPath));

    public static JsonObject CompareArms(IReadOnlyList<string> runDirs, string repoRoot, bool allowPaused, JsonObject? manifest) =>
        CompareArms(runDirs, repoRoot, allowPaused, LoadManifest(manifest), manifestIsDefault: manifest == null);

    public static JsonObject Compare(string runA, string runB, string repoRoot, bool allowPaused = false, string? manifestPath = null) =>
        CompareArms(new[] { runA, runB }, repoRoot, allowPaused, manifestPath);

    private static JsonObject CompareArms(IReadOnlyList<string> runDirs, string repoRoot, bool allowPaused, JsonObject norm, bool manifestIsDefault)
    {
        var labels = GetArmLabels(runDirs.Count);
        var arms = runDirs.Select(r => Envelope(r, norm)).ToList();
        if (arms.Count == 2 && manifestIsDefault) CheckPair(arms[0], arms[1]);
        else CheckArms(arms, norm);

        var reports = runDirs.Select(r => AuditPort.Summarize(r)).ToList();
        var paused = reports.Select(s => ScenarioJson.GetStrOrNull(s, "Status") == "PausedForPlayerInput").ToList();
        ScenarioJson.Require(paused.All(p => !p) || allowPaused, "Unfinished arm. Use --decisions-only for a process audit.");

        var values = new List<ArmOutcomes>(runDirs.Count);
        for (int i = 0; i < runDirs.Count; i++)
            values.Add(paused[i] ? OpeningMeasures(runDirs[i], arms[i].Ref, reports[i]) : PlayerOutcomes(runDirs[i]));

        var checks = new JsonArray();
        var rows = new JsonArray();
        foreach (int seat in arms[0].Models.Keys.OrderBy(s => s))
        {
            var baselineBefore = values[0].Before[seat];
            for (int i = 1; i < values.Count; i++)
                ScenarioJson.Require(SameMeasures(values[i].Before[seat], baselineBefore), "Different observed opening measures");

            var armRows = new List<JsonObject>(runDirs.Count);
            for (int i = 0; i < runDirs.Count; i++)
            {
                JsonObject metrics = Row(runDirs[i], seat, arms[i].Models[seat], arms[i].Ref, reports[i], paused[i], norm);
                metrics["Arm"] = labels[i];
                metrics["Before"] = MeasuresToJson(values[i].Before[seat]);
                metrics["Status"] = ScenarioJson.CloneOrNull(reports[i]["Status"]);
                if (!allowPaused) metrics["After"] = MeasuresToJson(values[i].After[seat]);
                armRows.Add(metrics);
            }
            checks.Add(new JsonObject
            {
                ["Seat"] = seat,
                ["SamePrompt"] = armRows.Select(r => ScenarioJson.GetStrOrNull(r, "OpeningText")).Distinct(StringComparer.Ordinal).Count() == 1,
                ["SameTools"] = armRows.Select(r => ScenarioJson.GetStrOrNull(r, "OpeningTools")).Distinct(StringComparer.Ordinal).Count() == 1
            });
            foreach (JsonObject ar in armRows) rows.Add(ar);
        }

        var builds = runDirs.Select((r, i) => BuildHistory(r, arms[i].Ref, paused[i])).ToList();
        bool equal = checks.OfType<JsonObject>().All(c => ScenarioJson.GetBoolOrFalse(c, "SamePrompt") && ScenarioJson.GetBoolOrFalse(c, "SameTools"));
        bool match = builds.All(b => b != null) && builds.SelectMany(b => b!).Distinct(StringComparer.Ordinal).Count() == 1;
        bool interrupted = runDirs.Any(r => File.Exists(Path.Combine(r, "trial_continuations.jsonl")));
        var current = runDirs.Select((r, i) => !paused[i] && CurrentEvidence(r, arms[i].Ref, reports[i], repoRoot)).ToList();
        bool strict = !allowPaused && equal && match && !interrupted && current.All(x => x) &&
                      rows.OfType<JsonObject>().All(r => ReadExactLong(r["DegradedGate"]) == 0 &&
                          ScenarioJson.GetBoolOrFalse(r, "OpeningRequestBound") &&
                          ScenarioJson.GetBoolOrFalse(r, "AllRequestsBound"));

        JsonObject ref0 = arms[0].Ref;
        var buildArr = new JsonArray();
        foreach (var b in builds)
            buildArr.Add(b == null ? null : new JsonArray(b.Select(s => (JsonNode)JsonValue.Create(s)!).ToArray()));
        var manifestHeader = new JsonObject { ["Schema"] = 1, ["Models"] = ScenarioJson.GetArr(norm, "Models")!.DeepClone() };
        return new JsonObject
        {
            ["Schema"] = 2, ["Scope"] = "operator",
            ["Mode"] = allowPaused ? "DecisionTrace" : "SeatCrossover",
            ["ArmLabels"] = new JsonArray(labels.Select(l => (JsonNode)JsonValue.Create(l)!).ToArray()),
            ["Models"] = new JsonArray(ScenarioJson.GetArr(norm, "Models")!.OfType<JsonObject>().Select(s => (JsonNode)s["Model"]!.DeepClone()).ToArray()),
            ["ManifestSha256"] = Signature(manifestHeader),
            ["ReachedStop"] = new JsonArray(reports.Select(s => ScenarioJson.CloneOrNull(s["ReachedStop"])).ToArray()),
            ["Turn"] = ScenarioJson.CloneOrNull(ref0["Turn"]), ["StopTurn"] = ScenarioJson.CloneOrNull(ref0["StopTurn"]),
            ["FingerprintVersion"] = ScenarioJson.CloneOrNull(ref0["FingerprintVersion"]), ["Fingerprint"] = ScenarioJson.CloneOrNull(ref0["Fingerprint"]),
            ["BuildHistory"] = buildArr,
            ["SameInputs"] = equal, ["SameBuild"] = match, ["Interrupted"] = interrupted,
            ["CurrentControlEvidence"] = new JsonArray(current.Select(c => (JsonNode)JsonValue.Create(c)!).ToArray()),
            ["StrictPair"] = strict, ["StrictSet"] = strict, ["Checks"] = checks, ["Rows"] = rows
        };
    }

    private static long ReadExactLong(JsonNode? node) => ScenarioJson.IsExactInt(node, out long v) ? v : 0L;

    private static long? CompleteSumStrict(IReadOnlyList<JsonObject> rows, string key, string reportedKey)
    {
        if (rows.Count == 0) return null;
        long total = 0;
        foreach (JsonObject r in rows)
        {
            if (!ScenarioJson.IsBool(r[reportedKey], out bool rep) || !rep) return null;
            if (!ScenarioJson.IsExactInt(r[key], out long v)) return null;
            total += v;
        }
        return total;
    }

    private static bool SameMeasures(Dictionary<string, double?> a, Dictionary<string, double?> b) =>
        a.Count == b.Count && a.All(kv => b.TryGetValue(kv.Key, out double? bv) && Nullable.Equals(kv.Value, bv));

    private static JsonObject MeasuresToJson(Dictionary<string, double?> map)
    {
        var obj = new JsonObject();
        foreach (var kv in map) obj[kv.Key] = kv.Value.HasValue ? JsonValue.Create(kv.Value.Value) : null;
        return obj;
    }
}
