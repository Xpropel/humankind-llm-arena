using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace HumankindArena.ScenarioBank;

/// <summary>
/// C# port of tools/ScenarioBank/readback.py trial binding and multi-model comparison methods:
/// Player, Plan, ConfirmedTrial, and Compare.
/// </summary>
public static partial class ReadbackPort
{
    private static readonly Regex Hex32Lower = new(@"\A[0-9a-f]{32}\z", RegexOptions.Compiled);
    private static readonly Regex Hex64Upper = new(@"\A[0-9A-F]{64}\z", RegexOptions.Compiled);
    private static readonly Regex PosIntKey = new(@"\A[1-9][0-9]*\z", RegexOptions.Compiled);
    private static readonly Regex SecretRedactRx = new(@"(?i)(sk" + @"-[a-z0-9_-]+|bearer\s+\S+)", RegexOptions.Compiled);
    private static readonly Dictionary<string, (string Effort, int MaxTokens)> ReadbackProfiles = new(StringComparer.Ordinal)
    {
        ["deepseek-flash"] = ("max", 393216),
        [CrossoverPort.DeepModel] = ("max", 393216),
        [CrossoverPort.QwenModel] = ("xhigh", 262144)
    };

    public static JsonObject Player(string path)
    {
        Require(!string.IsNullOrEmpty(path), "Select a recorded player file");
        string fullPath = Path.GetFullPath(path);
        string? parentDir = Path.GetDirectoryName(fullPath);
        Require(Path.GetFileName(fullPath) == "human_view.json.gz" && !string.IsNullOrEmpty(parentDir), "Select a recorded player file");
        ScenarioJson.NoSymlink(fullPath);
        ScenarioJson.NoSymlink(parentDir!);
        string stamp = ScenarioJson.Sha256HexLower(ScenarioJson.ReadAllBytesNoSymlink(fullPath));
        byte[] raw = ScenarioJson.DecompressGzipNoSymlink(fullPath);
        JsonObject v = ScenarioJson.ReadStrictObjectFromBytes(raw, rejectDuplicateKeys: true);
        JsonObject m = v["Meta"] as JsonObject ?? throw new InvalidDataException("Incorrect or incomplete player binding");
        JsonObject map = v["Map"] as JsonObject ?? throw new InvalidDataException("Incorrect or incomplete player binding");
        int seat = ReqNonNegInt(m, "EmpireIndex");
        int major = ReqNonNegInt(m, "NumberOfMajorEmpires");
        int turn = ReqNonNegInt(m, "Turn");
        ReqNonNegInt(m, "SandboxFrame");
        Require(seat < major && Path.GetFileName(parentDir) == $"empire_{seat}" &&
            m.TryGetPropertyValue("IsAlive", out var aln) && IsExactBool(aln, true) &&
            !string.IsNullOrEmpty(OptStr(m, "GameId")) && !string.IsNullOrEmpty(OptStr(m, "LoadId")) &&
            BankPort.SeedHidden(m) && map.TryGetPropertyValue("HexTilesIncluded", out var hti) && IsExactBool(hti, true) &&
            NoUnavailable(v), "Incorrect or incomplete player binding");
        AuditPort.ValidatePlayer(parentDir!, seat, turn, null);
        Require(stamp == ScenarioJson.Sha256HexLower(ScenarioJson.ReadAllBytesNoSymlink(fullPath)), "Player observation changed while being read");
        return v;
    }

    public static JsonObject Plan(string path, JsonObject v, string release, string topic, string? resource = null, int? other = null, string? tech = null, int rounds = 10, string? project = null, int? city = null)
    {
        var (task, panels) = Question(topic, resource, other, tech, protocol: 5, project, city);
        Require(rounds >= 2 && rounds <= 20, "Allow a panel response before the answer");
        JsonObject vMeta = v["Meta"] as JsonObject ?? throw new InvalidDataException("Missing Meta");
        Require(OptStr(vMeta, "BridgeVersion") == release, "Archived frames are for offline scoring only");
        string fullPath = Path.GetFullPath(path);
        string stamp = ScenarioJson.Sha256HexUpper(ScenarioJson.ReadAllBytesNoSymlink(fullPath));
        JsonObject exact = Player(fullPath);
        Require(CrossoverPort.Signature(exact) == CrossoverPort.Signature(v) &&
            ScenarioJson.Sha256HexUpper(ScenarioJson.ReadAllBytesNoSymlink(fullPath)) == stamp,
            "Selected player and file differ");
        Expected(exact, topic, release, resource, other, tech, protocol: 5, project, city);
        JsonObject m = exact["Meta"]!.AsObject();
        var targetsObj = new JsonObject();
        foreach (var kv in Targets(topic, project, city)) targetsObj[kv.Key] = kv.Value;
        return new JsonObject
        {
            ["EvidenceVersion"] = 1, ["ViewSha256"] = stamp,
            ["SandboxFrame"] = ReqNonNegInt(m, "SandboxFrame"), ["BridgeVersion"] = OptStr(m, "BridgeVersion"),
            ["Seat"] = ReqNonNegInt(m, "EmpireIndex"), ["Turn"] = ReqNonNegInt(m, "Turn"),
            ["View"] = fullPath, ["Task"] = task,
            ["RequiredPanels"] = new JsonArray(panels.Select(p => (JsonNode)JsonValue.Create(p)!).ToArray()),
            ["RequiredTargets"] = targetsObj, ["MaxRounds"] = rounds, ["RequireJsonSummary"] = true
        };
    }

    public static (string TrialId, string SettingsSignature) ConfirmedTrial(JsonObject r, IReadOnlyList<string> panels, IReadOnlyDictionary<string, string> targets)
    {
        JsonObject evidence = ReqObj(r, "Inputs");
        JsonArray requests = ReqArr(r, "Requests");
        JsonArray trace = ReqArr(r, "Trace");
        JsonObject settings = ReqObj(r, "Controls");
        string uid = OptStr(r, "TrialId") ?? "";
        JsonArray missingPanels = ReqArr(r, "MissingPanels");
        int maxRounds = ReqNonNegInt(evidence, "MaxRounds");
        int calls = ReqNonNegInt(r, "Calls");
        int errors = ReqNonNegInt(r, "Errors");
        int toolCalls = ReqNonNegInt(r, "ToolCalls");
        _ = calls;
        Require(Hex32Lower.IsMatch(uid) && uid.Any(c => c != '0') &&
            ReqNonNegInt(evidence, "EvidenceVersion") == 1 &&
            evidence.TryGetPropertyValue("RequireManualBattles", out var rmb) && IsJsonBool(rmb) &&
            TargetsEqual(evidence["RequiredTargets"], targets) &&
            maxRounds >= 2 && maxRounds <= 20 && toolCalls == trace.Count &&
            IsNonZeroHex64(OptStr(evidence, "ViewSha256")) &&
            IsNonZeroHex64(OptStr(evidence, "MessagesSha256")) &&
            IsNonZeroHex64(OptStr(evidence, "ToolsSha256")) && missingPanels.Count >= 0,
            "Unbound trial counts, controls or evidence");

        JsonObject build = ReqObj(evidence, "Build");
        Require(build.ContainsKey("Game") && build["Game"] == null &&
            IsNonZeroHex32(OptStr(build, "Client")) && IsNonZeroHex32(OptStr(build, "Host")) &&
            IsNonZeroHex32(OptStr(build, "Contracts")) && IsNonZeroHex64(OptStr(build, "ManualsSha256")),
            "Reader build evidence is missing");

        string model = OptStr(r, "Requested") ?? throw new InvalidDataException("Missing Requested model");
        string route = model is CrossoverPort.DeepModel or CrossoverPort.QwenModel ? "XS" : "OfficialDeepSeek";
        int maxRetries = ReqNonNegInt(settings, "MaxRetries");
        int timeoutSec = ReqNonNegInt(settings, "RequestTimeoutSeconds");
        Require(OptStr(settings, "Route") == route &&
            settings.TryGetPropertyValue("ParallelToolCalls", out var ptc) && IsExactBool(ptc, false) &&
            settings.ContainsKey("Temperature") && settings["Temperature"] == null &&
            maxRetries > 0 && timeoutSec > 0,
            "Unconfirmed route or request controls");

        int invalid = 0;
        var returned = new List<int>();
        bool submitted = OptStr(r, "Status") == "Submitted";
        string[] usageParts = { "Prompt", "Completion", "Cached", "Reasoning" };
        var usageTotals = new Dictionary<string, long?>(StringComparer.Ordinal) { ["Prompt"] = 0L, ["Completion"] = 0L, ["Cached"] = 0L, ["Reasoning"] = 0L };

        for (int i = 1; i <= requests.Count; i++)
        {
            JsonObject x = requests[i - 1] as JsonObject ?? throw new InvalidDataException("Invalid model request ledger");
            int attempts = ReqNonNegInt(x, "Attempts");
            int returnedTools = ReqNonNegInt(x, "ReturnedTools");
            int httpCode = ReqNonNegInt(x, "HttpStatusCode");
            bool validBatch = ReqBool(x, "ValidBatch");
            bool usageReported = ReqBool(x, "UsageReported");
            bool reqSucceeded = ReqBool(x, "Succeeded");
            JsonArray priorHttp = ReqArr(x, "PriorHttpStatuses");
            JsonObject priorConn = ReqObj(x, "PriorConnectionFailures");
            Require(ReqNonNegInt(x, "Round") == i && OptStr(x, "RequestedModel") == model &&
                Equal(x["MaxOutputTokens"], r["MaxOutputTokens"]) && Equal(x["ReasoningEffort"], r["ReasoningEffort"]) &&
                x.TryGetPropertyValue("TotalElapsedMs", out var em) && ScenarioJson.IsNumber(em, out double elapsed) && elapsed >= 0 &&
                priorHttp.All(c => TryNonNegInt(c, out int code) && code >= 100 && code <= 599) &&
                priorConn.All(kv => PosIntKey.IsMatch(kv.Key) && long.TryParse(kv.Key, out long ai) && ai > 0 && ai < attempts),
                "Invalid model request ledger");
            if (submitted)
            {
                string? fin = OptStr(x, "FinishReason");
                Require(x.TryGetPropertyValue("WireMatches", out var wm) && IsExactBool(wm, true) &&
                    attempts <= maxRetries && httpCode == 200 && reqSucceeded &&
                    OptStr(x, "ServedModel") == model &&
                    (returnedTools == 0 || fin is "stop" or "tool_calls" or "function_call"),
                    "A response cannot be matched to this model or request");
            }
            if (!validBatch) invalid++;
            else if (submitted)
            {
                Require(returned.Count + returnedTools <= trace.Count, "Tool count exceeds trace");
                for (int k = 0; k < returnedTools; k++) returned.Add(i);
            }
            var rowUsage = new Dictionary<string, long?>(StringComparer.Ordinal);
            foreach (string part in usageParts)
            {
                Require(x.TryGetPropertyValue(part, out var un), "Invalid usage counter");
                long? uv = un == null ? null : (ScenarioJson.IsExactInt(un, out long ul) && ul >= 0 ? ul : throw new InvalidDataException("Invalid usage counter"));
                rowUsage[part] = uv;
                if (!uv.HasValue || !usageTotals[part].HasValue) usageTotals[part] = null;
                else usageTotals[part] = checked(usageTotals[part]!.Value + uv.Value);
            }
            Require((usageReported && rowUsage["Prompt"].HasValue && rowUsage["Completion"].HasValue) ||
                (!usageReported && !rowUsage["Prompt"].HasValue && !rowUsage["Completion"].HasValue),
                "Token usage mask mismatch");
            if (rowUsage["Prompt"].HasValue && rowUsage["Cached"].HasValue)
                Require(rowUsage["Cached"]!.Value <= rowUsage["Prompt"]!.Value, "Cache count exceeds input");
        }

        (string Part, string Total)[] totalPairs = { ("Prompt", "Prompt"), ("Completion", "Completion"), ("Cached", "Cached"), ("Reasoning", "ReasoningTokens") };
        foreach (var (part, totalKey) in totalPairs)
        {
            Require(r.TryGetPropertyValue(totalKey, out var tn), "Unbound token total");
            long? tv = tn == null ? null : (ScenarioJson.IsExactInt(tn, out long tl) && tl >= 0 ? tl : throw new InvalidDataException("Unbound token total"));
            Require(tv == usageTotals[part], "Unbound token total");
        }

        var traceRows = new List<(int Round, bool Ok, string Tool, int Chars, string? Err)>(trace.Count);
        foreach (JsonNode? yn in trace)
        {
            JsonObject y = yn as JsonObject ?? throw new InvalidDataException("Tool totals do not match the trace");
            int round = ReqNonNegInt(y, "Round");
            bool ok = ReqBool(y, "Succeeded");
            string tool = OptStr(y, "Tool") ?? throw new InvalidDataException("Tool totals do not match the trace");
            int chars = ReqNonNegInt(y, "Chars");
            string? err = !y.TryGetPropertyValue("ErrorCode", out var en) || en == null ? null : (ScenarioJson.IsStr(en, out string es) ? es : throw new InvalidDataException("Invalid ErrorCode"));
            traceRows.Add((round, ok, tool, chars, err));
        }
        Require(errors == invalid + traceRows.Count(y => !y.Ok), "Tool totals do not match the trace");

        if (submitted)
        {
            int lastIdx = traceRows.Count - 1;
            var endTurns = traceRows.Select((y, idx) => (y, idx)).Where(t => t.y.Tool == "end_turn" && t.y.Ok).Select(t => t.idx).ToList();
            Require(returned.SequenceEqual(traceRows.Select(y => y.Round)) && OptStr(r, "Served") == model && traceRows.Count > 0 &&
                traceRows.Where(y => y.Ok).All(y => AllowedTools.Contains(y.Tool) && y.Chars > 0 && string.IsNullOrEmpty(y.Err)) &&
                endTurns.Count == 1 && endTurns[0] == lastIdx && traceRows[lastIdx].Round == requests.Count,
                "Unverified final submission or mixed model");
            int lastRound = traceRows[lastIdx].Round;
            foreach (string p in panels)
            {
                string? target = targets.TryGetValue(p, out var tgt) ? tgt : null;
                Require(trace.Any(yn => yn is JsonObject yo && PanelSafe(yo, p, target) && ReqNonNegInt(yo, "Round") < lastRound),
                    "The answer preceded the requested observations");
            }
        }
        return (uid, CrossoverPort.Signature(settings));
    }

    public static JsonObject Compare(string path, IReadOnlyList<string> files, string release, string topic, string? resource = null, int? other = null, string? tech = null, int? protocol = null, string? project = null, int? city = null)
    {
        Require(files != null && files.Count > 0 && files.Select(Path.GetFullPath).Distinct(StringComparer.Ordinal).Count() == files.Count,
            "Repeated or missing result path");
        string fullView = Path.GetFullPath(path);
        string stamp = ScenarioJson.Sha256HexUpper(ScenarioJson.ReadAllBytesNoSymlink(fullView));
        JsonObject v = Player(fullView);
        JsonObject m = v["Meta"]!.AsObject();
        int proto = protocol ?? (OptStr(m, "BridgeVersion") == release ? 5 : 4);
        JsonObject truth = Expected(v, topic, release, resource, other, tech, proto, project, city);
        var (task, panels) = Question(topic, resource, other, tech, proto, project, city);
        var rows = new JsonArray();
        var stamps = new SortedSet<string>(StringComparer.Ordinal);
        var controlsSeen = new HashSet<string>(StringComparer.Ordinal);
        var ids = new HashSet<string>(StringComparer.Ordinal);
        var modelCounts = new Dictionary<string, int>(StringComparer.Ordinal);

        foreach (string file in files!)
        {
            JsonObject r = ScenarioJson.ReadStrictObject(file, rejectDuplicateKeys: true);
            JsonObject evidence = ReqObj(r, "Inputs");
            JsonArray reqPanels = ReqArr(evidence, "RequiredPanels");
            Require(ReqNonNegInt(r, "Seat") == ReqNonNegInt(m, "EmpireIndex") &&
                ReqNonNegInt(r, "Turn") == ReqNonNegInt(m, "Turn") &&
                ReqNonNegInt(r, "SandboxFrame") == ReqNonNegInt(m, "SandboxFrame") &&
                OptStr(r, "BridgeVersion") == OptStr(m, "BridgeVersion") &&
                OptStr(evidence, "ViewSha256") == stamp && OptStr(r, "Task") == task &&
                reqPanels.Count == panels.Length && reqPanels.Select((n, i) => ScenarioJson.IsStr(n, out string s) && s == panels[i]).All(b => b) &&
                evidence.TryGetPropertyValue("RequireJsonSummary", out var rjs) && IsExactBool(rjs, true) &&
                Hex64Upper.IsMatch(OptStr(evidence, "MessagesSha256") ?? "") &&
                Hex64Upper.IsMatch(OptStr(evidence, "ToolsSha256") ?? ""),
                "Trial input differs from the selected player view or question");

            string model = OptStr(r, "Requested") ?? throw new InvalidDataException("Unrecognized inference settings");
            Require(ReadbackProfiles.TryGetValue(model, out var prof) &&
                OptStr(r, "ReasoningEffort") == prof.Effort &&
                ReqNonNegInt(r, "MaxOutputTokens") == prof.MaxTokens &&
                (model == CrossoverPort.QwenModel
                    ? (r.TryGetPropertyValue("ThinkingBudget", out var tbq) && TryNonNegInt(tbq, out int tbv) && tbv == 262144)
                    : (!r.TryGetPropertyValue("ThinkingBudget", out var tbo) || tbo == null)),
                "Unrecognized inference settings");

            JsonArray requests = ReqArr(r, "Requests");
            int calls = ReqNonNegInt(r, "Calls");
            int maxRounds = ReqNonNegInt(evidence, "MaxRounds");
            Require(requests.Count >= 1 && requests.Count == calls && calls <= maxRounds, "Incomplete provider records");
            var reqObjs = new List<JsonObject>(requests.Count);
            long retries = 0;
            for (int i = 1; i <= requests.Count; i++)
            {
                JsonObject x = requests[i - 1] as JsonObject ?? throw new InvalidDataException("Incomplete provider records");
                int attempts = ReqNonNegInt(x, "Attempts");
                JsonArray priorHttp = ReqArr(x, "PriorHttpStatuses");
                int priorConnCount = !x.TryGetPropertyValue("PriorConnectionFailures", out var pcn) ? 0 : ReqObj(x, "PriorConnectionFailures").Count;
                Require(ReqNonNegInt(x, "Round") == i && attempts >= 1 && priorHttp.Count + priorConnCount == attempts - 1, "Incomplete provider records");
                retries += attempts - 1;
                reqObjs.Add(x);
            }

            bool recorded = reqObjs.Any(c => c.ContainsKey("StreamRequested") || c.ContainsKey("SseChunkCount") || c.ContainsKey("TtftMs"));
            if (recorded) CrossoverPort.ConfirmJsonCalls(reqObjs);
            stamps.Add(CrossoverPort.Signature(evidence));
            bool verified = proto == 5 && recorded && TryNonNegInt(evidence["EvidenceVersion"], out int ev) && ev == 1;
            if (verified)
            {
                var (key, ctrl) = ConfirmedTrial(r, panels, Targets(topic, project, city));
                Require(ids.Add(key), "Repeated trial identity");
                controlsSeen.Add(ctrl);
            }

            JsonArray trace = ReqArr(r, "Trace");
            bool clean = OptStr(r, "Status") == "Submitted" && ReqArr(r, "MissingPanels").Count == 0 &&
                reqObjs.All(x => x.TryGetPropertyValue("Succeeded", out var s) && IsExactBool(s, true) && OptStr(x, "ServedModel") == model && TryNonNegInt(x["HttpStatusCode"], out int hc) && hc == 200) &&
                panels.All(p => trace.Any(yn => yn is JsonObject yo && PanelSafe(yo, p)));
            if (topic == "project")
                clean = clean && trace.Any(yn => yn is JsonObject yo && PanelSafe(yo, "wonders", $"project_cost:{project}:{city}"));
            else if (topic == "price")
                clean = clean && trace.Any(yn => yn is JsonObject yo && PanelSafe(yo, "cities", $"{city}:buyout:item:{project}"));

            JsonObject? points = null;
            string? scoreError = null;
            if (clean)
            {
                try
                {
                    string summary = OptStr(r, "Summary") ?? throw new InvalidDataException("Answer must be a JSON object");
                    JsonObject ans = ScenarioJson.ReadStrictObjectFromBytes(ScenarioJson.Utf8NoBom.GetBytes(summary), rejectDuplicateKeys: true);
                    points = Score(truth, ans);
                }
                catch (Exception ex) when (ex is InvalidDataException or JsonException or OverflowException)
                {
                    string cleanMsg = SecretRedactRx.Replace(string.Join(" ", ex.Message.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)), "[redacted]");
                    if (cleanMsg.Length > 80) cleanMsg = cleanMsg.Substring(0, 80);
                    scoreError = cleanMsg.Length > 0 ? $"{ex.GetType().Name}: {cleanMsg}" : ex.GetType().Name;
                }
            }
            modelCounts[model] = modelCounts.TryGetValue(model, out int mc) ? mc + 1 : 1;
            rows.Add(new JsonObject
            {
                ["Model"] = model, ["Eligible"] = verified && clean && points != null, ["Result"] = points,
                ["ScoreError"] = scoreError, ["Evidence"] = verified ? "Sealed" : "Historical",
                ["Transport"] = recorded ? "NonStreamingJson" : "Unrecorded",
                ["Calls"] = calls, ["Tools"] = r["ToolCalls"]?.DeepClone(), ["Errors"] = r["Errors"]?.DeepClone(),
                ["Status"] = AuditPort.Tag(r["Status"]), ["Retries"] = retries,
                ["Prompt"] = r["Prompt"]?.DeepClone(), ["Completion"] = r["Completion"]?.DeepClone(),
                ["Cached"] = r["Cached"]?.DeepClone(), ["ReportedReasoning"] = r["ReasoningTokens"]?.DeepClone()
            });
        }

        Require(ScenarioJson.Sha256HexUpper(ScenarioJson.ReadAllBytesNoSymlink(fullView)) == stamp, "Player observation changed during scoring");
        bool comparable = stamps.Count == 1 && controlsSeen.Count == 1 && modelCounts.Count >= 2 &&
            modelCounts.Values.Distinct().Count() == 1 && rows.All(rn => rn is JsonObject ro && ro.TryGetPropertyValue("Eligible", out var el) && IsExactBool(el, true));
        return new JsonObject
        {
            ["Schema"] = 2, ["Scope"] = "operator", ["Mode"] = "ReadOnly", ["Protocol"] = proto,
            ["Topic"] = topic, ["Turn"] = ReqNonNegInt(m, "Turn"), ["Seat"] = ReqNonNegInt(m, "EmpireIndex"),
            ["InputHashes"] = new JsonArray(stamps.Select(s => (JsonNode)JsonValue.Create(s)!).ToArray()),
            ["SameInputs"] = stamps.Count == 1, ["ComparableModels"] = comparable, ["Rows"] = rows, ["Expected"] = truth
        };
    }

    private static bool PanelSafe(JsonObject row, string tab, string? target = null) =>
        OptStr(row, "Tool") == "view_panel" && row.TryGetPropertyValue("Succeeded", out var sv) && IsExactBool(sv, true) &&
        OptStr(row, "Tab") is string obs && obs.Trim().ToLowerInvariant() == tab &&
        (target == null || (OptStr(row, "Target") is string sel && sel.Trim() == target));

    private static bool TargetsEqual(JsonNode? node, IReadOnlyDictionary<string, string> expected)
    {
        if (node is not JsonObject obj || obj.Count != expected.Count) return false;
        foreach (var kv in expected)
            if (!obj.TryGetPropertyValue(kv.Key, out var val) || !ScenarioJson.IsStr(val, out string s) || s != kv.Value) return false;
        return true;
    }

    private static bool IsNonZeroHex32(string? s) => s != null && Hex32.IsMatch(s) && s.Any(c => c != '0');
    private static bool IsNonZeroHex64(string? s) => s != null && Hex64.IsMatch(s) && s.Any(c => c != '0');
    private static JsonObject ReqObj(JsonObject o, string k) => o.TryGetPropertyValue(k, out var n) && n is JsonObject jo ? jo : throw new InvalidDataException("Expected object: " + k);
    private static JsonArray ReqArr(JsonObject o, string k) => o.TryGetPropertyValue(k, out var n) && n is JsonArray ja ? ja : throw new InvalidDataException("Expected array: " + k);
}
