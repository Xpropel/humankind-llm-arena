using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace HumankindArena.ScenarioBank;

public static partial class CrossoverPort
{
    private static readonly HashSet<int> RetryHttpCodes = new() { 408, 429, 499, 500, 502, 503, 504 };
    private static readonly HashSet<string> RetryConnReasons = new(StringComparer.Ordinal) { "NameResolutionError", "ConnectionRefused" };
    private static readonly Regex DigitsRegex = new(@"^[0-9]+\z", RegexOptions.Compiled);
    private static readonly Regex DemandTokenRegex =
        new(@"(?<![A-Za-z0-9_])Demand#D(?:(<)|([0-9]+)(?![A-Za-z0-9_]))", RegexOptions.Compiled | RegexOptions.CultureInvariant);

    internal static JsonArray CanonicalizeDemandTokens(JsonArray msgs)
    {
        var map = new Dictionary<string, string>(StringComparer.Ordinal);
        bool changed = false;
        var outArr = new JsonArray();
        foreach (JsonNode? node in msgs)
        {
            if (node is not JsonObject obj) { outArr.Add(node?.DeepClone()); continue; }
            string? content = ScenarioJson.GetStrOrNull(obj, "content");
            if (content == null) { outArr.Add(obj.DeepClone()); continue; }
            string rewritten = DemandTokenRegex.Replace(content, m =>
            {
                changed = true;
                if (m.Groups[1].Success) return "Demand#D<<";
                string tok = m.Groups[2].Value;
                if (!map.TryGetValue(tok, out string? canon))
                {
                    canon = $"Demand#D<ord_{map.Count}>";
                    map[tok] = canon;
                }
                return canon;
            });
            var clone = new JsonObject();
            foreach (var kv in obj)
                clone[kv.Key] = kv.Key == "content" ? JsonValue.Create(rewritten) : ScenarioJson.CloneOrNull(kv.Value);
            outArr.Add(clone);
        }
        return changed ? outArr : msgs;
    }

    public sealed record ArmEnvelope(
        JsonObject Ref,
        Dictionary<int, string> Models,
        string SettingsSignature,
        Dictionary<string, string> ProfileSigs);

    public static ArmEnvelope Envelope(string runDir, JsonObject? manifest = null)
    {
        JsonObject specs = ManifestSpecs(manifest);
        if (File.Exists(Path.Combine(runDir, "provider_changes.jsonl")))
            throw new InvalidDataException("Mixed provider trial");
        JsonObject meta = SharedManifestPort.ReadManifest(Path.Combine(runDir, "match_manifest.json"));
        JsonObject refDoc = ScenarioJson.ReadStrictObject(Path.Combine(runDir, "scenario_reference.json"));
        JsonObject cfg = ScenarioJson.GetObj(meta, "RedactedConfig") ?? new JsonObject();
        JsonArray seatsArr = ScenarioJson.GetArr(refDoc, "Players") ?? throw new InvalidDataException("Missing manual decisions or seat assignment");
        JsonArray cfgSeatsArr = ScenarioJson.GetArr(cfg, "PlayerSeats") ?? throw new InvalidDataException("Missing manual decisions or seat assignment");
        long major = ScenarioJson.IsExactInt(meta["NumberOfMajorEmpires"], out long mc) ? mc : 0L;
        var seats = new List<int>(seatsArr.Count);
        foreach (JsonNode? x in seatsArr)
        {
            if (!TryReadSeatIndex(x, out int si)) throw new InvalidDataException("Missing manual decisions or seat assignment");
            seats.Add(si);
        }
        var cfgSeats = new List<int>(cfgSeatsArr.Count);
        foreach (JsonNode? x in cfgSeatsArr)
        {
            if (!TryReadSeatIndex(x, out int csi)) throw new InvalidDataException("Missing manual decisions or seat assignment");
            cfgSeats.Add(csi);
        }
        long stopTurn = ScenarioJson.IsExactInt(refDoc["StopTurn"], out long st) ? st : 0L;
        bool valid = seats.Count > 1 && seats.All(i => i >= 0 && i < major) &&
                     seats.Distinct().Count() == seats.Count &&
                     ScenarioJson.GetBoolOrFalse(refDoc, "Verified") &&
                     ScenarioJson.GetBoolOrFalse(refDoc, "RequireManualBattles") &&
                     !ScenarioJson.GetBoolOrFalse(cfg, "ResumeOnOfficialDeepSeek") &&
                     ScenarioJson.IsExactInt(cfg["AutoSaveEveryNTurns"], out long asn) && asn == 0 &&
                     ScenarioJson.IsExactInt(cfg["MaxTurns"], out long mt) && mt == stopTurn - 1 &&
                     ScenarioJson.SameJson(meta["LastLoadId"], refDoc["LoadId"]) &&
                     ScenarioJson.SameJson(meta["GameId"], refDoc["GameId"]) &&
                     ScenarioJson.IsBool(cfg["ExposeMatchMaxTurnsToLlm"], out bool exm) && !exm &&
                     ScenarioJson.GetBoolOrFalse(cfg, "RequireManualBattles") &&
                     ScenarioJson.GetBoolOrFalse(cfg, "RequireModelDecisions") &&
                     ScenarioJson.GetBoolOrFalse(cfg, "EnableTacticalBattles") &&
                     ScenarioJson.GetStrOrNull(cfg, "RenderMode") == "ZeroRender" &&
                     cfgSeats.OrderBy(x => x).SequenceEqual(seats.OrderBy(x => x));
        if (!valid) throw new InvalidDataException("Missing manual decisions or seat assignment");

        var settings = new JsonObject();
        foreach (var kv in cfg)
            if (kv.Key is not ("RunName" or "RunsOutputDirectory" or "DefaultModelProfile" or "EmpireModelOverrides"))
                settings[kv.Key] = ScenarioJson.CloneOrNull(kv.Value);
        JsonObject defaultProf = ScenarioJson.GetObj(cfg, "DefaultModelProfile") ?? throw new InvalidDataException("Missing DefaultModelProfile");
        ValidateProfile(defaultProf, manifest);
        if (cfg.ContainsKey("EmpireModelOverrides") && cfg["EmpireModelOverrides"] is not JsonObject)
            throw new InvalidDataException("Invalid EmpireModelOverrides");
        JsonObject overrides = ScenarioJson.GetObj(cfg, "EmpireModelOverrides") ?? new JsonObject();
        var seatKeySet = seats.Select(s => s.ToString()).ToHashSet(StringComparer.Ordinal);
        if (overrides.Any(kv => !seatKeySet.Contains(kv.Key)))
            throw new InvalidDataException("Unassigned model override");

        var seatProfiles = new List<JsonObject>(seats.Count);
        var models = new Dictionary<int, string>();
        foreach (int s in seats)
        {
            string sk = s.ToString();
            if (overrides.ContainsKey(sk) && overrides[sk] is not JsonObject)
                throw new InvalidDataException("Invalid model override entry");
            JsonObject prof = ScenarioJson.GetObj(overrides, sk) ?? defaultProf;
            seatProfiles.Add(prof);
            models[s] = ValidateProfile(prof, manifest);
        }
        var expectedModels = specs.Select(kv => kv.Key).ToHashSet(StringComparer.Ordinal);
        if (!models.Values.ToHashSet(StringComparer.Ordinal).SetEquals(expectedModels))
            throw new InvalidDataException("Every declared model must participate in each game");
        return new ArmEnvelope(refDoc, models, Signature(settings), ProfileSignatures(seatProfiles, manifest));
    }

    public static void ConfirmJsonCalls(IEnumerable<JsonObject> calls)
    {
        var list = calls.ToList();
        if (list.Count == 0 || list.Any(r =>
            !(ScenarioJson.IsBool(r["StreamRequested"], out bool sr) && !sr) ||
            !(ScenarioJson.IsExactInt(r["SseChunkCount"], out long scc) && scc == 0) ||
            !r.ContainsKey("TtftMs") || r["TtftMs"] != null))
            throw new InvalidDataException("Every paired call must have an observed non-streaming transport");
    }

    public static (string TextSig, string ToolsSig) OpeningRequest(JsonObject payload, string model, JsonObject? manifest = null)
    {
        JsonObject specs = ManifestSpecs(manifest);
        JsonObject? spec = ScenarioJson.GetObj(specs, model);
        if (spec == null) throw new InvalidDataException("Undeclared model in opening request");

        var required = new HashSet<string>(StringComparer.Ordinal) { "model", "stream", "max_tokens", "messages", "tools", "tool_choice" };
        string? effort = ScenarioJson.GetStrOrNull(spec, "ReasoningEffort");
        JsonNode? temp = ScenarioJson.Prop(spec, "Temperature");
        bool parallel = ScenarioJson.GetBoolOrFalse(spec, "ParallelToolCalls");
        JsonObject reqFields = ScenarioJson.GetObj(spec, "RequestFields") ?? new JsonObject();
        if (effort != null) required.Add("reasoning_effort");
        if (temp != null) required.Add("temperature");
        if (parallel) required.Add("parallel_tool_calls");
        foreach (var kv in reqFields) required.Add(kv.Key);

        var actualKeys = payload.Select(kv => kv.Key).ToHashSet(StringComparer.Ordinal);
        bool ok = actualKeys.SetEquals(required) &&
                  ScenarioJson.GetStrOrNull(payload, "model") == model &&
                  ScenarioJson.IsBool(payload["stream"], out bool st) && !st &&
                  ScenarioJson.SameJson(payload["max_tokens"], spec["MaxOutputTokens"]) &&
                  (effort == null || ScenarioJson.GetStrOrNull(payload, "reasoning_effort") == effort) &&
                  (temp == null || SameValue(ScenarioJson.Prop(payload, "temperature"), temp)) &&
                  (!parallel || ScenarioJson.GetBoolOrFalse(payload, "parallel_tool_calls")) &&
                  reqFields.All(kv => SameValue(ScenarioJson.Prop(payload, kv.Key), kv.Value));
        if (!ok) throw new InvalidDataException("Request model or inference settings differ from the declared profile");

        JsonArray? msgs = ScenarioJson.GetArr(payload, "messages");
        JsonArray? tools = ScenarioJson.GetArr(payload, "tools");
        bool msgsOk = msgs != null && msgs.Count == 2 &&
                      ScenarioJson.GetStrOrNull(msgs[0] as JsonObject, "role") == "system" &&
                      ScenarioJson.GetStrOrNull(msgs[1] as JsonObject, "role") == "user" &&
                      msgs.OfType<JsonObject>().All(m =>
                          m.Count == 2 && m.ContainsKey("role") && m.ContainsKey("content") &&
                          !string.IsNullOrWhiteSpace(ScenarioJson.GetStrOrNull(m, "content")));
        if (!msgsOk || tools == null || tools.Count == 0 ||
            ScenarioJson.GetStrOrNull(payload, "tool_choice") != "auto" ||
            payload.ContainsKey("stream_options") ||
            (temp == null && payload.ContainsKey("temperature")) ||
            (!parallel && payload.ContainsKey("parallel_tool_calls")))
            throw new InvalidDataException("Not a fresh tool conversation");
        return (Signature(CanonicalizeDemandTokens(msgs!)), Signature(tools));
    }

    public static int TurnCallStride(JsonObject cfg)
    {
        long p = 20, t = 1;
        JsonNode? rawP = ScenarioJson.Prop(cfg, "PlayerRoundsPerTurn");
        JsonNode? rawT = ScenarioJson.Prop(cfg, "TacticalWakeUpRounds");
        if (rawP != null && !ScenarioJson.IsExactInt(rawP, out p))
            throw new InvalidDataException("Invalid round configuration for call stride");
        if (rawT != null && !ScenarioJson.IsExactInt(rawT, out t))
            throw new InvalidDataException("Invalid round configuration for call stride");
        return (int)Math.Max(20, Math.Max(Math.Min(100, Math.Max(1, p)), Math.Min(40, Math.Max(1, t))));
    }

    public static bool TransportRecord(JsonObject call, string model, JsonObject? manifest = null)
    {
        JsonObject? spec = ScenarioJson.GetObj(ManifestSpecs(manifest), model);
        if (spec == null) return false;
        if (!ScenarioJson.IsExactInt(call["Attempts"], out long attempts) || attempts <= 0) return false;
        if (call.ContainsKey("PriorHttpStatuses") && call["PriorHttpStatuses"] is not JsonArray) return false;
        if (call.ContainsKey("PriorConnectionFailures") && call["PriorConnectionFailures"] is not JsonObject) return false;
        JsonArray prior = ScenarioJson.GetArr(call, "PriorHttpStatuses") ?? new JsonArray();
        JsonObject failures = ScenarioJson.GetObj(call, "PriorConnectionFailures") ?? new JsonObject();
        bool priorOk = prior.All(x => ScenarioJson.IsExactInt(x, out long code) && code >= 100 && code <= 599);
        bool failOk = failures.All(kv => DigitsRegex.IsMatch(kv.Key) && int.TryParse(kv.Key, out int k) &&
                                         k.ToString() == kv.Key && k > 0 && k < attempts);
        bool tokensOk = new[] { "PromptTokens", "CompletionTokens", "CachedTokens", "ReasoningTokens" }
            .All(k => ScenarioJson.IsExactInt(call[k], out long v) && v >= 0);
        return ScenarioJson.GetStrOrNull(call, "RequestedModel") == model &&
               ScenarioJson.GetStrOrNull(call, "ServedModel") == model &&
               ScenarioJson.SameJson(ScenarioJson.Prop(call, "ReasoningEffort"), ScenarioJson.Prop(spec, "ReasoningEffort")) &&
               ScenarioJson.SameJson(call["MaxOutputTokens"], spec["MaxOutputTokens"]) &&
               ScenarioJson.IsExactInt(call["HttpStatusCode"], out long hc) && hc == 200 &&
               ScenarioJson.GetBoolOrFalse(call, "Succeeded") &&
               prior.Count + failures.Count == attempts - 1 && priorOk && failOk && tokensOk;
    }

    public static bool CheckArms(IReadOnlyList<ArmEnvelope> arms, JsonObject? manifest = null)
    {
        if (arms.Count < 2 || arms.Count > ArmLabels.Length)
            throw new InvalidDataException("At least 2 arms are required for crossover verification");
        ArmEnvelope first = arms[0];
        var ids = new HashSet<string>(StringComparer.Ordinal) { ScenarioJson.GetStrOrNull(first.Ref, "Id") ?? string.Empty };
        var loads = new HashSet<string>(StringComparer.Ordinal) { ScenarioJson.GetStrOrNull(first.Ref, "LoadId") ?? string.Empty };
        var expectedPlayers = (ScenarioJson.GetArr(first.Ref, "Players") ?? throw new InvalidDataException("Missing participant seats"))
            .Select(x => TryReadSeatIndex(x, out int s) ? s : throw new InvalidDataException("Invalid participant seat"))
            .OrderBy(x => x).ToList();
        var expectedSet = new HashSet<int>(expectedPlayers);
        if (!first.Models.Keys.ToHashSet().SetEquals(expectedSet))
            throw new InvalidDataException("Participant seats do not match model assignments");

        foreach (ArmEnvelope arm in arms.Skip(1))
        {
            string id = ScenarioJson.GetStrOrNull(arm.Ref, "Id") ?? string.Empty;
            string load = ScenarioJson.GetStrOrNull(arm.Ref, "LoadId") ?? string.Empty;
            var players = (ScenarioJson.GetArr(arm.Ref, "Players") ?? throw new InvalidDataException("Missing participant seats"))
                .Select(x => TryReadSeatIndex(x, out int s) ? s : throw new InvalidDataException("Invalid participant seat"))
                .OrderBy(x => x).ToList();
            bool sameHeader = new[] { "GameId", "Turn", "StopTurn", "FingerprintVersion", "Fingerprint", "RequireManualBattles" }
                .All(k => ScenarioJson.SameJson(ScenarioJson.Prop(first.Ref, k), ScenarioJson.Prop(arm.Ref, k)));
            if (!ids.Add(id) || !loads.Add(load) || !sameHeader ||
                !players.SequenceEqual(expectedPlayers) || !arm.Models.Keys.ToHashSet().SetEquals(expectedSet))
                throw new InvalidDataException("Independent loads, the same captured opening and identical participants are required");
            bool sameProfiles = first.ProfileSigs.Count == arm.ProfileSigs.Count &&
                                first.ProfileSigs.All(kv => arm.ProfileSigs.TryGetValue(kv.Key, out string? v) && v == kv.Value);
            if (arm.SettingsSignature != first.SettingsSignature || !sameProfiles)
                throw new InvalidDataException("Trial settings changed");
        }

        var declared = manifest != null
            ? ManifestSpecs(manifest).Select(kv => kv.Key).ToHashSet(StringComparer.Ordinal)
            : first.Models.Values.ToHashSet(StringComparer.Ordinal);
        if (arms.Count != declared.Count)
            throw new InvalidDataException("Arm count must match the number of declared models for a balanced rotation");
        foreach (int seat in expectedPlayers)
        {
            var seatModels = arms.Select(a => a.Models[seat]).ToList();
            if (seatModels.Distinct(StringComparer.Ordinal).Count() != arms.Count ||
                !seatModels.ToHashSet(StringComparer.Ordinal).SetEquals(declared))
                throw new InvalidDataException("Every selected seat must rotate across all declared models without repetition");
        }
        return true;
    }

    public static bool CheckPair(ArmEnvelope left, ArmEnvelope right)
    {
        bool sameHeader = new[] { "GameId", "Turn", "StopTurn", "FingerprintVersion", "Fingerprint", "RequireManualBattles" }
            .All(k => ScenarioJson.SameJson(ScenarioJson.Prop(left.Ref, k), ScenarioJson.Prop(right.Ref, k)));
        var lp = (ScenarioJson.GetArr(left.Ref, "Players") ?? throw new InvalidDataException("Missing participant seats"))
            .Select(x => TryReadSeatIndex(x, out int s) ? s : throw new InvalidDataException("Invalid participant seat"))
            .OrderBy(x => x).ToList();
        var rp = (ScenarioJson.GetArr(right.Ref, "Players") ?? throw new InvalidDataException("Missing participant seats"))
            .Select(x => TryReadSeatIndex(x, out int s) ? s : throw new InvalidDataException("Invalid participant seat"))
            .OrderBy(x => x).ToList();
        if (ScenarioJson.SameJson(left.Ref["Id"], right.Ref["Id"]) ||
            ScenarioJson.SameJson(left.Ref["LoadId"], right.Ref["LoadId"]) ||
            !sameHeader || !lp.SequenceEqual(rp) ||
            !left.Models.Keys.ToHashSet().SetEquals(lp) || !right.Models.Keys.ToHashSet().SetEquals(lp))
            throw new InvalidDataException("Independent loads, the same captured opening and identical participants are required");
        bool sameProfiles = left.ProfileSigs.Count == right.ProfileSigs.Count &&
                            left.ProfileSigs.All(kv => right.ProfileSigs.TryGetValue(kv.Key, out string? v) && v == kv.Value);
        if (left.SettingsSignature != right.SettingsSignature || !sameProfiles)
            throw new InvalidDataException("Trial settings changed");
        if (left.Models.Any(kv => kv.Value == right.Models[kv.Key]))
            throw new InvalidDataException("Every selected seat must swap models");
        return true;
    }

    public static bool RecordedInputs(string runDir, int seat, JsonObject refDoc, string model, IReadOnlyList<JsonObject> calls, JsonObject? manifest = null)
    {
        if (!ScenarioJson.IsExactInt(refDoc["FingerprintVersion"], out long fpv) || fpv != BankPort.FingerprintVersion ||
            calls.Any(c => string.IsNullOrEmpty(ScenarioJson.GetStrOrNull(c, "RequestSha256"))))
            return false;
        JsonObject cfg = ScenarioJson.GetObj(SharedManifestPort.ReadManifest(Path.Combine(runDir, "match_manifest.json")), "RedactedConfig") ?? new JsonObject();
        if (cfg.ContainsKey("EmpireModelOverrides") && cfg["EmpireModelOverrides"] is not JsonObject)
            throw new InvalidDataException("Inconsistent seat settings");
        JsonObject overrides = ScenarioJson.GetObj(cfg, "EmpireModelOverrides") ?? new JsonObject();
        if (overrides.ContainsKey(seat.ToString()) && overrides[seat.ToString()] is not JsonObject)
            throw new InvalidDataException("Inconsistent seat settings");
        JsonObject profile = ScenarioJson.GetObj(overrides, seat.ToString()) ?? ScenarioJson.GetObj(cfg, "DefaultModelProfile") ?? new JsonObject();
        if (ValidateProfile(profile, manifest) != model)
            throw new InvalidDataException("Inconsistent seat settings");
        long maxRetries = ScenarioJson.IsExactInt(profile["MaxRetries"], out long mr) ? mr : 0L;
        int stride = TurnCallStride(cfg);
        long startTurn = ScenarioJson.IsExactInt(refDoc["Turn"], out long st) ? st : 0L;
        long stopTurn = ScenarioJson.IsExactInt(refDoc["StopTurn"], out long sp) ? sp : 0L;
        var used = new HashSet<(long, long)>();
        foreach (JsonObject c in calls.OrderBy(r => ScenarioJson.IsExactInt(r["CallSequence"], out long cs) ? cs : 0L))
        {
            if (!ScenarioJson.IsExactInt(c["CallSequence"], out long seq) || seq <= 0 ||
                !ScenarioJson.IsExactInt(c["CallIndexWithinTurn"], out long step) || step <= 0 ||
                !ScenarioJson.IsExactInt(c["Round"], out long round) || round <= 0 ||
                !ScenarioJson.IsExactInt(c["SubPhaseIndex"], out long sub) || sub <= 0 ||
                step != (sub - 1) * stride + round ||
                !ScenarioJson.IsExactInt(c["Turn"], out long turn) || turn < startTurn || turn >= stopTurn ||
                !ScenarioJson.IsExactInt(c["EmpireIndex"], out long emp) || emp != seat ||
                !ScenarioJson.IsExactInt(c["Attempts"], out long att) || att > maxRetries ||
                (c.ContainsKey("PriorHttpStatuses") && c["PriorHttpStatuses"] is not JsonArray) ||
                (c.ContainsKey("PriorConnectionFailures") && c["PriorConnectionFailures"] is not JsonObject) ||
                !(ScenarioJson.GetArr(c, "PriorHttpStatuses") ?? new JsonArray()).All(x => ScenarioJson.IsExactInt(x, out long code) && code >= 100 && code <= 599 && RetryHttpCodes.Contains((int)code)) ||
                !(ScenarioJson.GetObj(c, "PriorConnectionFailures") ?? new JsonObject()).All(kv => ScenarioJson.IsStr(kv.Value, out string rs) && RetryConnReasons.Contains(rs)))
                throw new InvalidDataException("Invalid seat, retry or tool-round evidence");
            string baseDir = Path.Combine(runDir, "turns", $"turn_{turn:D4}", $"empire_{seat}");
            string stem = $"call_{step:D2}";
            if (!used.Add((turn, step))) stem += $"_seq{seq:D6}";
            string metaPath = Path.Combine(baseDir, stem + "_meta.json");
            string reqPath = Path.Combine(baseDir, stem + "_request.json");
            JsonObject meta = ScenarioJson.ReadStrictObject(metaPath);
            byte[] reqBytes = ScenarioJson.ReadAllBytesNoSymlink(reqPath);
            if (Signature(meta) != Signature(c) || ScenarioJson.Sha256HexUpper(reqBytes) != ScenarioJson.GetStrOrNull(c, "RequestSha256"))
                throw new InvalidDataException("Call receipt does not match the archived request");
        }
        return true;
    }

    public static long? CompleteSum(IReadOnlyList<JsonObject> rows, string key, string reportedKey) =>
        rows.Count > 0 && rows.All(r => ScenarioJson.GetBoolOrFalse(r, reportedKey))
            ? rows.Sum(r => ScenarioJson.IsExactInt(r[key], out long v) ? v : 0L)
            : null;
}
