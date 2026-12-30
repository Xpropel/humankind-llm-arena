using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace HumankindArena.ScenarioBank;

/// <summary>
/// C# port of tools/ScenarioBank/audit.py (summarizes completed/paused scenario runs without
/// emitting prompts, reasoning, or order arguments). Self-contained receipt/control helpers
/// live in AuditPort.Evidence.cs to avoid cross-worker coupling during SR-11.
/// </summary>
public static partial class AuditPort
{
    private static readonly Regex TagRegex = new(@"\A[a-zA-Z0-9][a-zA-Z0-9._-]{0,95}\z", RegexOptions.Compiled);
    private static readonly UTF8Encoding StrictUtf8NoBom = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);
    private static readonly HashSet<string> ReadTools = new(StringComparer.Ordinal)
    {
        "view_panel", "read_manual", "inspect_definition", "battle_preview",
        "map_atlas", "map_city", "map_hex", "map_pins", "map_route"
    };
    private static readonly string[] StableSettings =
    {
        "RequireModelDecisions", "EnableTacticalBattles", "MaxParallelLlmCalls",
        "PlayerRoundsPerTurn", "AllowClosingReplyAtLimit", "AllowClosingReviewAfterRejection",
        "MaxTacticalWakeUpWaves", "TacticalWakeUpRounds", "SoftGateDegradeAfterRound",
        "MaxSameTurnWakeUpWaves", "MaxSubPhasesPerTurn", "ExposeMatchMaxTurnsToLlm", "MaxTurns"
    };

    private static bool IsTruthy(JsonNode? node)
    {
        if (node == null) return false;
        if (ScenarioJson.IsBool(node, out bool b)) return b;
        if (ScenarioJson.IsStr(node, out string s)) return s.Length > 0;
        if (ScenarioJson.IsNumber(node, out double d)) return d != 0.0;
        if (node is JsonArray arr) return arr.Count > 0;
        if (node is JsonObject obj) return obj.Count > 0;
        return true;
    }

    private static List<JsonObject> ReadEvents(string path) => ReadEvents(path, exactDecimals: false);

    private static List<JsonObject> ReadEvents(string path, bool exactDecimals)
    {
        ScenarioJson.NoSymlink(path);
        byte[] bytes = File.ReadAllBytes(path);
        int offset = bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF ? 3 : 0;
        string text = StrictUtf8NoBom.GetString(bytes, offset, bytes.Length - offset);
        var rows = new List<JsonObject>();
        int pos = 0;
        while (pos < text.Length)
        {
            int end = pos;
            while (end < text.Length && text[end] != '\n' && text[end] != '\r') end++;
            string line = text.Substring(pos, end - pos);
            pos = end < text.Length && text[end] == '\r' && end + 1 < text.Length && text[end + 1] == '\n' ? end + 2 : end + 1;
            if (string.IsNullOrWhiteSpace(line)) continue;
            rows.Add(ScenarioJson.ReadStrictObjectFromBytes(StrictUtf8NoBom.GetBytes(line),
                rejectDuplicateKeys: true, exactDecimals: exactDecimals));
        }
        return rows;
    }

    public static string Tag(JsonNode? value) =>
        ScenarioJson.IsStr(value, out string s) && TagRegex.IsMatch(s) ? s : "unrecognized";

    public static bool Applied(JsonObject row)
    {
        if (row.ContainsKey("Outcome"))
            return ScenarioJson.GetStrOrNull(row, "Outcome") == "Applied" &&
                   ScenarioJson.IsBool(row["Succeeded"], out bool ok) && ok &&
                   !IsTruthy(ScenarioJson.Prop(row, "IsTimeout"));
        bool succ = !row.ContainsKey("Succeeded") || (ScenarioJson.IsBool(row["Succeeded"], out bool sb) && sb);
        return ScenarioJson.GetStrOrNull(row, "OrderResponse") == "VerifiedInSandbox" && succ;
    }

    public static JsonObject Counts(IEnumerable<JsonObject> records, string key)
    {
        var map = new SortedDictionary<string, long>(StringComparer.Ordinal);
        foreach (JsonObject r in records)
        {
            string t = Tag(ScenarioJson.Prop(r, key));
            map[t] = map.TryGetValue(t, out long prev) ? prev + 1 : 1;
        }
        var obj = new JsonObject();
        foreach (var kv in map) obj[kv.Key] = kv.Value;
        return obj;
    }

    public static (long RepeatedFailedReads, JsonObject RepeatedByTool, long MostFailuresForOneRead) ReadRepetitions(IEnumerable<JsonObject> rows)
    {
        var active = new Dictionary<(string Tool, string Args), long>();
        var repeated = new SortedDictionary<string, long>(StringComparer.Ordinal);
        long maxFail = 0;
        foreach (JsonObject row in rows)
        {
            string? name = ScenarioJson.GetStrOrNull(row, "ToolName");
            if (name == null || !ReadTools.Contains(name)) continue;
            string? rawArgs = ScenarioJson.GetStrOrNull(row, "ArgumentsJson");
            if (rawArgs == null) continue;
            JsonObject parsed;
            try { parsed = ScenarioJson.ReadStrictObjectFromBytes(ScenarioJson.Utf8NoBom.GetBytes(rawArgs), rejectDuplicateKeys: false); }
            catch (Exception ex) when (ex is InvalidDataException or System.Text.Json.JsonException) { continue; }
            var key = (name, ScenarioJson.CanonicalJson(parsed));
            if (ScenarioJson.IsBool(row["Succeeded"], out bool succ) && succ)
            {
                active.Remove(key);
            }
            else if (ScenarioJson.IsBool(row["Succeeded"], out bool fail) && !fail)
            {
                long cnt = active.TryGetValue(key, out long prev) ? prev + 1 : 1;
                active[key] = cnt;
                if (cnt > 1) repeated[name] = repeated.TryGetValue(name, out long rPrev) ? rPrev + 1 : 1;
                if (cnt > maxFail) maxFail = cnt;
            }
        }
        var byTool = new JsonObject();
        foreach (var kv in repeated) byTool[kv.Key] = kv.Value;
        return (repeated.Values.Sum(), byTool, maxFail);
    }

    public static string? Prices(long prompt, long cached, long output, (decimal Miss, decimal Hit, decimal Output)? rates)
    {
        if (!rates.HasValue) return null;
        if (cached < 0 || cached > prompt || output < 0)
            throw new InvalidDataException("invalid token usage");
        var (miss, hit, gen) = rates.Value;
        if (miss < 0m || hit < 0m || gen < 0m)
            throw new InvalidDataException("invalid price vector");
        decimal total = ((prompt - cached) * miss + cached * hit + output * gen) / 1_000_000m;
        return total.ToString(CultureInfo.InvariantCulture);
    }

    public static JsonObject ValidatePlayer(string baseDir, long seat, long turn, JsonObject? reference)
    {
        string file = Path.Combine(baseDir, "human_view.json.gz");
        byte[] raw = ScenarioJson.DecompressGzipNoSymlink(file);
        JsonObject v = ScenarioJson.ReadStrictObjectFromBytes(raw, rejectDuplicateKeys: true);
        JsonObject m = ScenarioJson.GetObj(v, "Meta") ?? throw new InvalidDataException("Missing Meta");
        JsonObject eco = ScenarioJson.GetObj(v, "Economy") ?? throw new InvalidDataException("Missing Economy");
        JsonObject era = ScenarioJson.GetObj(v, "EraAndCulture") ?? throw new InvalidDataException("Missing EraAndCulture");
        JsonObject mil = ScenarioJson.GetObj(v, "Military") ?? throw new InvalidDataException("Missing Military");
        JsonObject dip = ScenarioJson.GetObj(v, "Diplomacy") ?? throw new InvalidDataException("Missing Diplomacy");
        JsonObject map = ScenarioJson.GetObj(v, "Map") ?? throw new InvalidDataException("Missing Map");
        bool badUnavail = v.TryGetPropertyValue("UnavailableSections", out JsonNode? uv) && uv != null &&
                          (!(uv is JsonArray ua) || ua.Count > 0);
        bool refMismatch = reference != null &&
            (!ScenarioJson.SameJson(m["SandboxFrame"], reference["SandboxFrame"]) ||
             !ScenarioJson.SameJson(m["LoadId"], reference["LoadId"]));
        if (!ScenarioJson.IsExactInt(m["EmpireIndex"], out long empIdx) || empIdx != seat ||
            !ScenarioJson.IsExactInt(m["Turn"], out long mTurn) || mTurn != turn ||
            string.IsNullOrEmpty(ScenarioJson.GetStrOrNull(m, "LoadId")) ||
            string.IsNullOrEmpty(ScenarioJson.GetStrOrNull(m, "GameId")) ||
            !BankPort.SeedHidden(m) || badUnavail || refMismatch)
            throw new InvalidDataException($"wrong or incomplete starting snapshot T{turn} E{seat}");
        if (ScenarioJson.Prop(m, "OwnOccupiedHomeCities") is JsonNode occ &&
            !(occ is JsonArray oa && oa.Count == 0))
            throw new InvalidDataException("Legacy occupied-city metadata is unsuitable for a current player comparison");
        var ownArmies = (ScenarioJson.GetArr(mil, "OwnArmies") ?? new JsonArray()).OfType<JsonObject>().ToList();
        var ownSquads = (ScenarioJson.GetArr(mil, "OwnSquadrons") ?? new JsonArray()).OfType<JsonObject>().ToList();
        if (ownArmies.Concat(ownSquads).Any(a => !ScenarioJson.IsExactInt(a["OwnerEmpireIndex"], out long oe) || oe != seat))
            throw new InvalidDataException("foreign roster marked own");
        if ((ScenarioJson.GetArr(map, "ExploredHexTiles") ?? new JsonArray()).OfType<JsonObject>()
            .Any(h => ScenarioJson.GetStrOrNull(h, "VisibilityState") == "GodOmniscient"))
            throw new InvalidDataException("observer tiles");
        if ((ScenarioJson.GetArr(eco, "Resources") ?? new JsonArray()).OfType<JsonObject>()
            .Any(r => IsTruthy(ScenarioJson.Prop(r, "HaveGodAccess"))))
            throw new InvalidDataException("observer resources");

        double? money = SeatOptionsPort.Stock(eco, "Money");
        double? infl = SeatOptionsPort.Stock(eco, "Influence");
        return new JsonObject
        {
            ["StartMoney"] = money.HasValue ? JsonValue.Create(money.Value) : null,
            ["StartInfluence"] = infl.HasValue ? JsonValue.Create(infl.Value) : null,
            ["StartFame"] = ScenarioJson.CloneOrNull(m["OwnFame"]),
            ["StartEra"] = ScenarioJson.CloneOrNull(era["CurrentEraIndex"]),
            ["StartArmies"] = ownArmies.Count,
            ["StartCities"] = ScenarioJson.CloneOrNull(eco["CityCountingTowardCap"]),
            ["StartWars"] = ScenarioJson.CloneOrNull(dip["NumberOfWars"]),
            ["StartFrame"] = ScenarioJson.CloneOrNull(m["SandboxFrame"])
        };
    }

    public static JsonObject Summarize(string runDir, (decimal Miss, decimal Hit, decimal Output)? rates = null, bool officialFlash = false)
    {
        JsonObject refDoc = ScenarioJson.ReadStrictObject(Path.Combine(runDir, "scenario_reference.json"));
        JsonObject manifest = SharedManifestPort.ReadManifest(Path.Combine(runDir, "match_manifest.json"));
        if (!ScenarioJson.IsExactInt(refDoc["Turn"], out long first) ||
            !ScenarioJson.IsExactInt(manifest["NumberOfMajorEmpires"], out long majorCount) ||
            !ScenarioJson.GetBoolOrFalse(refDoc, "Verified") ||
            !ScenarioJson.IsHex64(ScenarioJson.GetStrOrNull(refDoc, "Fingerprint"), upperOnly: true))
            throw new InvalidDataException("invalid scenario reference");
        var seats = (ScenarioJson.GetArr(refDoc, "Players") ?? new JsonArray())
            .Select(n => ScenarioJson.IsExactInt(n, out long s) ? s : (0L - 1L)).ToList();
        if (seats.Count == 0 || seats.Distinct().Count() != seats.Count || seats.Min() < 0 || seats.Max() >= majorCount)
            throw new InvalidDataException("invalid scenario reference");
        var seatSet = new HashSet<long>(seats);

        List<JsonObject> calls = ReadEvents(Path.Combine(runDir, "llm_calls.jsonl"));
        List<JsonObject> tools = ReadEvents(Path.Combine(runDir, "tool_calls.jsonl"));
        List<JsonObject> orders = ReadEvents(Path.Combine(runDir, "action_audit.jsonl"));
        JsonObject integrity = ReconcileReceipts(manifest, tools, orders);
        if (ScenarioJson.GetStrOrNull(integrity, "Mode") == "Linked" && !ScenarioJson.GetBoolOrFalse(integrity, "Balanced"))
            throw new InvalidDataException("Inconsistent tool/order accounting. Run HumankindArena.ScenarioBank receipt-check on the original logs.");

        string tmPath = Path.Combine(runDir, "turn_metrics.jsonl");
        List<JsonObject> metrics;
        if (File.Exists(tmPath))
            metrics = ReadEvents(tmPath);
        else if (ScenarioJson.GetStrOrNull(manifest, "Status") is "PausedForPlayerInput" or "PausedProviderOutage" &&
                 ScenarioJson.IsExactInt(manifest["TotalTurnsCompleted"], out long tc0) && tc0 == 0)
            metrics = new List<JsonObject>();
        else
            throw new InvalidDataException("Missing recorded turn boundaries");

        if (calls.Concat(tools).Concat(orders).Any(r =>
            !ScenarioJson.IsExactInt(r["EmpireIndex"], out long ei) || !seatSet.Contains(ei) ||
            !ScenarioJson.IsExactInt(r["Turn"], out long tn) || tn < first))
            throw new InvalidDataException("event outside selected seat or turn range");
        var firstTurnCallers = calls.Where(a => ScenarioJson.IsExactInt(a["Turn"], out long tn) && tn == first)
            .Select(a => ScenarioJson.IsExactInt(a["EmpireIndex"], out long ei) ? ei : (0L - 1L)).ToHashSet();
        if (!firstTurnCallers.SetEquals(seatSet))
            throw new InvalidDataException("missing initial player call");
        bool requireManual = ScenarioJson.GetBoolOrFalse(refDoc, "RequireManualBattles");
        if (orders.Any(a => ScenarioJson.GetStrOrNull(a, "OrderType") == "OrderBattleInstantResolve" ||
                            (requireManual && ScenarioJson.GetStrOrNull(a, "ActionType") is "set_battle_ai_control" or "delegate_battle_to_ai" or "instant_resolve_battle" &&
                             IsTruthy(ScenarioJson.Prop(a, "Succeeded")))))
            throw new InvalidDataException("disallowed battle resolution");
        if (officialFlash && calls.Any(a => ScenarioJson.GetStrOrNull(a, "RequestedModel") != "deepseek-flash" ||
                                            ScenarioJson.GetStrOrNull(a, "ReasoningEffort") != "max" ||
                                            !ScenarioJson.IsExactInt(a["MaxOutputTokens"], out long mot) || mot != 393216))
            throw new InvalidDataException("unexpected Flash model settings");

        JsonObject cfg = ScenarioJson.GetObj(manifest, "RedactedConfig") ?? new JsonObject();
        var stable = new JsonObject();
        foreach (string k in StableSettings) stable[k] = ScenarioJson.CloneOrNull(ScenarioJson.Prop(cfg, k));

        var details = new JsonArray();
        var pairs = calls.Select(r => (Turn: ReadLong(r["Turn"]), Seat: ReadLong(r["EmpireIndex"])))
            .Distinct().OrderBy(p => p.Turn).ThenBy(p => p.Seat).ToList();
        foreach (var (turn, seat) in pairs)
        {
            var cc = calls.Where(r => ReadLong(r["Turn"]) == turn && ReadLong(r["EmpireIndex"]) == seat).ToList();
            var tt = tools.Where(r => ReadLong(r["Turn"]) == turn && ReadLong(r["EmpireIndex"]) == seat).ToList();
            var aa = orders.Where(r => ReadLong(r["Turn"]) == turn && ReadLong(r["EmpireIndex"]) == seat).ToList();
            string root = Path.Combine(runDir, "turns", $"turn_{turn:D4}", $"empire_{seat}");
            JsonObject info = ValidatePlayer(root, seat, turn, turn == first ? refDoc : null);
            long prompt = cc.Sum(r => ReadLong(r["PromptTokens"]));
            long cached = cc.Sum(r => ReadLong(r["CachedTokens"]));
            long output = cc.Sum(r => ReadLong(r["CompletionTokens"]));
            var failures = tt.Where(r => !IsTruthy(ScenarioJson.Prop(r, "Succeeded"))).ToList();
            var pend = tt.Where(r => IsTruthy(ScenarioJson.Prop(r, "PendingVerification"))).ToList();
            var verified = tt.Where(t => ReadLong(t["VerifiedActions"]) > 0).ToList();
            var manual = aa.Where(r => ScenarioJson.GetStrOrNull(r, "ActionType") == "battle_tactical" && Applied(r)).ToList();
            var (repCount, repByTool, maxFail) = ReadRepetitions(tt);
            string? opening = Directory.Exists(root)
                ? Directory.EnumerateFiles(root, "call_*_prompt.md").OrderBy(p => p, StringComparer.Ordinal).FirstOrDefault()
                : null;
            JsonObject? metric = metrics.FirstOrDefault(t =>
                ScenarioJson.IsExactInt(t["Turn"], out long mt) && mt == turn &&
                !(ScenarioJson.IsBool(t["Played"], out bool playedFlag) && !playedFlag));
            JsonObject Observation(string key)
            {
                JsonObject? obs = metric != null ? ScenarioJson.GetObj(metric, key) : null;
                if (obs == null || obs.Count == 0) return new JsonObject();
                JsonArray emps = ScenarioJson.GetArr(obs, "Empires") ?? throw new InvalidDataException("missing Empires in boundary observation");
                JsonObject? line = emps.OfType<JsonObject>().FirstOrDefault(e => ScenarioJson.IsExactInt(e["EmpireIndex"], out long ei) && ei == seat);
                if (line == null) throw new InvalidDataException("missing seat in boundary observation");
                return new JsonObject
                {
                    ["Turn"] = ScenarioJson.CloneOrNull(obs["Turn"]),
                    ["Frame"] = ScenarioJson.CloneOrNull(obs["Frame"]),
                    ["Source"] = key,
                    ["Armies"] = IsTruthy(ScenarioJson.Prop(line, "FormationCountsVerified")) ? ScenarioJson.CloneOrNull(line["ArmyCount"]) : null,
                    ["Squadrons"] = ScenarioJson.CloneOrNull(line["SquadronCount"]),
                    ["Fame"] = ScenarioJson.CloneOrNull(line["Fame"]),
                    ["Money"] = ScenarioJson.CloneOrNull(line["MoneyStock"])
                };
            }
            JsonObject beforeObs = Observation("BeforeRelease");
            JsonObject endObs = Observation("Following");
            string laterDir = Path.Combine(runDir, "turns", $"turn_{turn + 1:D4}", $"empire_{seat}");
            if (endObs.Count == 0 && File.Exists(Path.Combine(laterDir, "human_view.json.gz")))
            {
                JsonObject lv = ValidatePlayer(laterDir, seat, turn + 1, null);
                endObs = new JsonObject
                {
                    ["Turn"] = turn + 1, ["Frame"] = ScenarioJson.CloneOrNull(lv["StartFrame"]),
                    ["Source"] = "NextPlayerOpening", ["Armies"] = ScenarioJson.CloneOrNull(lv["StartArmies"]),
                    ["Fame"] = ScenarioJson.CloneOrNull(lv["StartFame"]), ["Money"] = ScenarioJson.CloneOrNull(lv["StartMoney"])
                };
            }
            var maxOutList = new SortedSet<long>();
            foreach (JsonObject cr in cc)
                if (ScenarioJson.IsExactInt(cr["MaxOutputTokens"], out long motVal)) maxOutList.Add(motVal);
            var tacticalMap = new SortedDictionary<string, long>(StringComparer.Ordinal);
            foreach (JsonObject mr in manual)
            {
                string opTag = Tag(ScenarioJson.GetObj(mr, "Parameters")?["operation"]);
                tacticalMap[opTag] = tacticalMap.TryGetValue(opTag, out long prevOp) ? prevOp + 1 : 1;
            }
            var tacticalCounts = new JsonObject();
            foreach (var kv in tacticalMap) tacticalCounts[kv.Key] = kv.Value;
            var unsucReads = failures.Where(r =>
                !IsTruthy(ScenarioJson.Prop(r, "PendingVerification")) &&
                ScenarioJson.GetStrOrNull(r, "ToolName") is string tn &&
                (tn is "view_panel" or "read_manual" or "inspect_definition" or "battle_preview" || tn.StartsWith("map_", StringComparison.Ordinal))).ToList();
            var row = new JsonObject();
            foreach (var kv in info) row[kv.Key] = ScenarioJson.CloneOrNull(kv.Value);
            row["Turn"] = turn;
            row["Seat"] = seat;
            row["InitialPromptSha256"] = opening != null ? ScenarioJson.Sha256HexLower(ScenarioJson.ReadAllBytesNoSymlink(opening)) : null;
            row["Models"] = Counts(cc, "RequestedModel");
            row["Served"] = Counts(cc, "ServedModel");
            row["Calls"] = cc.Count;
            row["HttpOk"] = cc.LongCount(r => ReadLong(r["HttpStatusCode"]) == 200);
            row["ProviderErrors"] = cc.LongCount(r => !IsTruthy(ScenarioJson.Prop(r, "Succeeded")));
            row["Attempts"] = cc.Sum(r => ReadLong(r["Attempts"]));
            row["MaxOutputTokens"] = new JsonArray(maxOutList.Select(v => (JsonNode)JsonValue.Create(v)).ToArray());
            row["Effort"] = Counts(cc, "ReasoningEffort");
            row["PromptTokens"] = prompt;
            row["CachedTokens"] = cached;
            row["OutputTokens"] = output;
            row["EstimatedCost"] = Prices(prompt, cached, output, rates);
            row["Tools"] = tt.Count;
            row["ByTool"] = Counts(tt, "ToolName");
            row["Failures"] = failures.Count;
            row["FailureBreakdown"] = Counts(failures, "ErrorCode");
            row["RepeatedFailedReads"] = repCount;
            row["RepeatedByTool"] = repByTool;
            row["MostFailuresForOneRead"] = maxFail;
            row["Pending"] = pend.Count;
            row["PendingByTool"] = Counts(pend, "ToolName");
            row["VerifiedChanges"] = verified.Sum(t => ReadLong(t["VerifiedActions"]));
            row["VerifiedByTool"] = Counts(verified, "ToolName");
            row["ConfirmedOrders"] = Counts(aa.Where(Applied), "ActionType");
            row["AppliedOrders"] = aa.LongCount(Applied);
            row["PendingOrders"] = aa.LongCount(r => ScenarioJson.GetStrOrNull(r, "Outcome") == "PendingOrUnverified");
            row["RejectedOrders"] = aa.LongCount(r => ScenarioJson.GetStrOrNull(r, "Outcome") == "Rejected");
            row["UnsuccessfulReads"] = Counts(unsucReads, "ErrorCode");
            row["TacticalInputs"] = tacticalCounts;
            row["QueueMembers"] = aa.LongCount(r => ScenarioJson.GetStrOrNull(r, "Outcome") == "VerifiedQueueMember");
            row["DegradedGate"] = tt.LongCount(r => IsTruthy(ScenarioJson.Prop(r, "DegradedSoftGatePass")));
            row["PlayerEndTurns"] = tt.LongCount(r => ScenarioJson.GetStrOrNull(r, "ToolName") == "end_turn" && IsTruthy(ScenarioJson.Prop(r, "Succeeded")));
            row["ProviderWakeups"] = cc.LongCount(r => ReadLong(r["SubPhaseIndex"]) > 1);
            row["BeforeRelease"] = beforeObs;
            row["Following"] = endObs;
            details.Add(row);
        }

        string[] sumKeys =
        {
            "Calls", "HttpOk", "ProviderErrors", "Attempts", "PromptTokens", "CachedTokens", "OutputTokens",
            "Tools", "Failures", "RepeatedFailedReads", "Pending", "VerifiedChanges", "QueueMembers",
            "DegradedGate", "PlayerEndTurns", "AppliedOrders", "PendingOrders", "RejectedOrders"
        };
        var totals = new JsonObject();
        foreach (string sk in sumKeys) totals[sk] = details.OfType<JsonObject>().Sum(d => ReadLong(d[sk]));
        totals["EstimatedCost"] = Prices(ReadLong(totals["PromptTokens"]), ReadLong(totals["CachedTokens"]), ReadLong(totals["OutputTokens"]), rates);
        long turnsDone = ReadLong(manifest["TotalTurnsCompleted"]);
        bool reachedStop = ScenarioJson.GetStrOrNull(manifest, "Status") == "Completed" && first + turnsDone == ReadLong(refDoc["StopTurn"]);
        return new JsonObject
        {
            ["Schema"] = 1, ["Run"] = Tag(JsonValue.Create(Path.GetFileName(runDir.TrimEnd(Path.DirectorySeparatorChar)))),
            ["Status"] = Tag(manifest["Status"]), ["StartTurn"] = first, ["ReachedStop"] = reachedStop,
            ["ReceiptIntegrity"] = integrity,
            ["ControlEvidence"] = ControlEvidence(runDir, manifest, refDoc, metrics, calls, tools, orders),
            ["ConfirmedGameEnd"] = ScenarioJson.CloneOrNull(manifest["ConfirmedGameEnd"]),
            ["NativeResultVerified"] = NativeResult(runDir),
            ["FirstPlaceEmpireIndex"] = ScenarioJson.CloneOrNull(ScenarioJson.GetObj(manifest, "GameResult")?["FirstPlaceEmpireIndex"]),
            ["Interrupted"] = File.Exists(Path.Combine(runDir, "trial_continuations.jsonl")) || File.Exists(Path.Combine(runDir, "provider_changes.jsonl")),
            ["FingerprintVersion"] = ScenarioJson.CloneOrNull(refDoc["FingerprintVersion"]),
            ["TurnsCompleted"] = turnsDone,
            ["Players"] = new JsonArray(seats.Select(s => (JsonNode)JsonValue.Create(s)).ToArray()),
            ["ManualBattles"] = requireManual, ["Fingerprint"] = ScenarioJson.CloneOrNull(refDoc["Fingerprint"]),
            ["RatesPerMillion"] = rates.HasValue
                ? new JsonArray(
                    rates.Value.Miss.ToString(CultureInfo.InvariantCulture),
                    rates.Value.Hit.ToString(CultureInfo.InvariantCulture),
                    rates.Value.Output.ToString(CultureInfo.InvariantCulture))
                : null,
            ["Settings"] = stable, ["Totals"] = totals, ["PlayerTurns"] = details
        };
    }

    private static long ReadLong(JsonNode? node) => ScenarioJson.IsExactInt(node, out long v) ? v : 0L;

    public static int RunSelfTest(string repoRoot)
    {
        ScenarioJson.Check(Tag("safe_tool-1.2") == "safe_tool-1.2" && Tag("bad value!") == "unrecognized", "tag sanitizer");
        ScenarioJson.Check(Applied(new JsonObject { ["Outcome"] = "Applied", ["Succeeded"] = true, ["IsTimeout"] = false }), "applied outcome");
        ScenarioJson.Check(!Applied(new JsonObject { ["Outcome"] = "PendingOrUnverified", ["Succeeded"] = true, ["IsTimeout"] = false }), "pending not applied");
        ScenarioJson.Check(Prices(1_000_000, 200_000, 100_000, (2m, 0.5m, 4m)) == "2.1", "price vector calculation");
        var reads = new[]
        {
            new JsonObject { ["ToolName"] = "map_hex", ["ArgumentsJson"] = "{\"y\":1,\"x\":2}", ["Succeeded"] = false },
            new JsonObject { ["ToolName"] = "map_hex", ["ArgumentsJson"] = "{\"x\":2,\"y\":1}", ["Succeeded"] = false },
            new JsonObject { ["ToolName"] = "map_hex", ["ArgumentsJson"] = "{\"x\":2,\"y\":1}", ["Succeeded"] = true },
            new JsonObject { ["ToolName"] = "map_hex", ["ArgumentsJson"] = "{\"x\":2,\"y\":1}", ["Succeeded"] = false }
        };
        var (repCnt, _, maxF) = ReadRepetitions(reads);
        ScenarioJson.Check(repCnt == 1 && maxF == 2, "read repetition resets on success");
        string rid = "0123456789abcdef0123456789abcdef";
        var manifest = new JsonObject { ["TotalToolCalls"] = 1, ["TotalCommandsExecuted"] = 1, ["AppliedOrders"] = 1 };
        var tools = new List<JsonObject> { new() { ["ToolCallId"] = "c1", ["Turn"] = 10, ["Round"] = 1, ["EmpireIndex"] = 0, ["OrderRows"] = 1, ["ReceiptId"] = rid, ["VerifiedActions"] = 1, ["PendingVerification"] = false } };
        var orders = new List<JsonObject> { new() { ["ToolCallId"] = "c1", ["ActionId"] = "a1", ["Turn"] = 10, ["Round"] = 1, ["EmpireIndex"] = 0, ["PhaseKind"] = "Interactive", ["ReceiptId"] = rid, ["Outcome"] = "Applied", ["VerificationMessage"] = "ok" } };
        JsonObject rec = ReconcileReceipts(manifest, tools, orders);
        ScenarioJson.Check(ScenarioJson.GetBoolOrFalse(rec, "Balanced") && ScenarioJson.GetStrOrNull(rec, "Mode") == "Linked", "linked receipt reconcile");
        Console.WriteLine("AuditPort self-test: 6/6 passed");
        return 0;
    }
}
