using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace HumankindArena.ScenarioBank;

/// <summary>
/// C# port of tools/ScenarioBank/crossover.py — manifest validation, K>=2 balanced rotation,
/// 2-arm seat swap, profile signature checks, and build identity helpers.
/// </summary>
public static partial class CrossoverPort
{
    public const string XsEndpoint = "https://relay.example.invalid/v1";
    public const string DeepModel = "deepseek-v4.1-flash-1214";
    public const string LegacyDeepModel1017 = "deepseek-v4.1-flash-" + "1017";
    public const string QwenModel = "qwen4-max";
    public const string ArmLabels = "ABCDEFGHIJKLMNOPQRSTUVWXYZ";

    private static readonly Regex ModelRegex = new(@"^[A-Za-z0-9._:/-]{1,128}\z", RegexOptions.Compiled);
    private static readonly Regex ModelSecretRegex = new("(?i)" + "sk" + "-|api[_-]?key|secret|token|authorization", RegexOptions.Compiled);
    private static readonly Regex ProviderRegex = new(@"^[A-Za-z0-9._ -]{1,64}\z", RegexOptions.Compiled);
    private static readonly Regex EffortRegex = new(@"^[A-Za-z0-9._-]{1,32}\z", RegexOptions.Compiled);
    private static readonly Regex Hex32 = new(@"^[a-fA-F0-9]{32}\z", RegexOptions.Compiled);
    private static readonly Regex Hex64 = new(@"^[a-fA-F0-9]{64}\z", RegexOptions.Compiled);
    private static readonly JsonSerializerOptions RelaxedJson = new()
    {
        WriteIndented = false,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };
    private static readonly HashSet<string> CoreRequestKeys = new(StringComparer.Ordinal)
    {
        "model", "stream", "max_tokens", "messages", "tools", "tool_choice",
        "stream_options", "reasoning_effort", "temperature", "parallel_tool_calls"
    };

    public static JsonObject BuildDefaultManifest() => new()
    {
        ["Schema"] = 1,
        ["Models"] = new JsonArray(
            new JsonObject
            {
                ["Model"] = DeepModel, ["ProviderName"] = "XS", ["BaseUrl"] = XsEndpoint,
                ["ReasoningEffort"] = "max", ["MaxOutputTokens"] = 393216, ["ThinkingBudget"] = null,
                ["Stream"] = false, ["ParallelToolCalls"] = false, ["Temperature"] = null,
                ["RequestFields"] = new JsonObject { ["thinking"] = new JsonObject { ["type"] = "enabled" } },
                ["ProfilePath"] = null
            },
            new JsonObject
            {
                ["Model"] = QwenModel, ["ProviderName"] = "XS", ["BaseUrl"] = XsEndpoint,
                ["ReasoningEffort"] = "xhigh", ["MaxOutputTokens"] = 262144, ["ThinkingBudget"] = 262144,
                ["Stream"] = false, ["ParallelToolCalls"] = false, ["Temperature"] = null,
                ["RequestFields"] = new JsonObject { ["enable_thinking"] = true, ["thinking_budget"] = 262144 },
                ["ProfilePath"] = null
            })
    };

    public static string Signature(JsonNode? data) =>
        ScenarioJson.Sha256HexLower(ScenarioJson.Utf8NoBom.GetBytes(CrossoverCanonicalJson(data)));

    internal static string CrossoverCanonicalJson(JsonNode? node)
    {
        if (node == null) return "null";
        if (node is JsonObject obj)
        {
            var keys = obj.Select(kv => kv.Key).OrderBy(k => k, StringComparer.Ordinal);
            return "{" + string.Join(",", keys.Select(k => JsonSerializer.Serialize(k, RelaxedJson) + ":" + CrossoverCanonicalJson(obj[k]))) + "}";
        }
        if (node is JsonArray arr)
            return "[" + string.Join(",", arr.Select(CrossoverCanonicalJson)) + "]";
        if (node is JsonValue jv)
        {
            if (jv.TryGetValue<bool>(out bool bv)) return bv ? "true" : "false";
            if (jv.TryGetValue<string>(out string? sv)) return JsonSerializer.Serialize(sv, RelaxedJson);
            if (jv.TryGetValue<long>(out long lv)) return lv.ToString(CultureInfo.InvariantCulture);
            if (jv.TryGetValue<int>(out int iv)) return iv.ToString(CultureInfo.InvariantCulture);
            if (jv.TryGetValue<ulong>(out ulong ulv)) return ulv.ToString(CultureInfo.InvariantCulture);
            if (jv.TryGetValue<uint>(out uint uiv)) return uiv.ToString(CultureInfo.InvariantCulture);
            if (jv.TryGetValue<decimal>(out decimal dm))
            {
                string ds = dm.ToString(CultureInfo.InvariantCulture);
                return ds.IndexOfAny(new[] { '.', 'e', 'E' }) < 0 ? ds + ".0" : ds;
            }
            if (jv.TryGetValue<double>(out double dv))
            {
                if (!double.IsFinite(dv)) throw new InvalidDataException("Non-finite JSON number in signature");
                string fs = dv.ToString("R", CultureInfo.InvariantCulture);
                return fs.IndexOfAny(new[] { '.', 'e', 'E' }) < 0 ? fs + ".0" : fs;
            }
            if (jv.TryGetValue<float>(out float fv))
            {
                if (!float.IsFinite(fv)) throw new InvalidDataException("Non-finite JSON number in signature");
                string fs = ((double)fv).ToString("R", CultureInfo.InvariantCulture);
                return fs.IndexOfAny(new[] { '.', 'e', 'E' }) < 0 ? fs + ".0" : fs;
            }
        }
        return node.ToJsonString(RelaxedJson);
    }

    internal static bool TryReadSeatIndex(JsonNode? node, out int seat)
    {
        seat = 0;
        if (ScenarioJson.IsExactInt(node, out long raw) && raw >= 0 && raw <= int.MaxValue)
        {
            seat = (int)raw;
            return true;
        }
        return false;
    }

    public static bool ValidBaseUrl(string? url)
    {
        if (string.IsNullOrEmpty(url) || url.Any(char.IsWhiteSpace)) return false;
        if (!Uri.TryCreate(url, UriKind.Absolute, out Uri? parsed)) return false;
        return parsed.Scheme == "https" && !string.IsNullOrEmpty(parsed.Host) &&
               string.IsNullOrEmpty(parsed.UserInfo) && !url.Contains('@') &&
               string.IsNullOrEmpty(parsed.Query) && string.IsNullOrEmpty(parsed.Fragment);
    }

    public static bool SameValue(JsonNode? actual, JsonNode? expected)
    {
        if (expected == null) return actual == null;
        if (ScenarioJson.IsBool(expected, out bool eb))
            return ScenarioJson.IsBool(actual, out bool ab) && ab == eb;
        if (ScenarioJson.IsExactInt(expected, out long el) && ScenarioJson.IsExactInt(actual, out long al))
            return al == el;
        if (ScenarioJson.IsNumber(expected, out double ed))
            return ScenarioJson.IsNumber(actual, out double ad) && ad == ed;
        if (expected is JsonObject eo)
            return actual is JsonObject ao && ao.Count == eo.Count &&
                   eo.All(kv => ao.ContainsKey(kv.Key) && SameValue(ao[kv.Key], kv.Value));
        if (expected is JsonArray ea)
            return actual is JsonArray aa && aa.Count == ea.Count &&
                   Enumerable.Range(0, ea.Count).All(i => SameValue(aa[i], ea[i]));
        if (ScenarioJson.IsStr(expected, out string es))
            return ScenarioJson.IsStr(actual, out string astr) && astr == es;
        return false;
    }

    public static JsonObject ValidateManifest(JsonObject manifest)
    {
        if (!ScenarioJson.IsExactInt(manifest["Schema"], out long sc) || sc != 1)
            throw new InvalidDataException("Experiment manifest must have Schema=1");
        JsonArray? entries = ScenarioJson.GetArr(manifest, "Models");
        if (entries == null || entries.Count < 2 || entries.Count > ArmLabels.Length)
            throw new InvalidDataException("Experiment manifest requires at least 2 declared models");

        var byModel = new JsonObject();
        var ordered = new JsonArray();
        foreach (JsonNode? rawNode in entries)
        {
            if (rawNode is not JsonObject raw)
                throw new InvalidDataException("Each manifest model entry must be an object");
            string? model = ScenarioJson.GetStrOrNull(raw, "Model");
            string? provider = ScenarioJson.GetStrOrNull(raw, "ProviderName");
            string? baseUrl = ScenarioJson.GetStrOrNull(raw, "BaseUrl");
            string? effort = ScenarioJson.GetStrOrNull(raw, "ReasoningEffort");
            JsonNode? effortNode = ScenarioJson.Prop(raw, "ReasoningEffort");
            JsonNode? budgetNode = ScenarioJson.Prop(raw, "ThinkingBudget");
            JsonNode? tempNode = ScenarioJson.Prop(raw, "Temperature");
            JsonNode? rawReq = ScenarioJson.Prop(raw, "RequestFields");
            JsonNode? apiKeyNode = ScenarioJson.Prop(raw, "ApiKey");
            JsonNode? streamNode = ScenarioJson.Prop(raw, "Stream");
            JsonNode? parallelNode = ScenarioJson.Prop(raw, "ParallelToolCalls");
            JsonNode? profilePathNode = ScenarioJson.Prop(raw, "ProfilePath");

            if (rawReq != null && rawReq is not JsonObject)
                throw new InvalidDataException("Invalid RequestFields in manifest");
            JsonObject reqFields = rawReq is JsonObject ro ? ro : new JsonObject();
            if (model == null || !ModelRegex.IsMatch(model) || ModelSecretRegex.IsMatch(model) || byModel.ContainsKey(model))
                throw new InvalidDataException("Invalid or duplicate model identifier in manifest");
            if (provider == null || !ProviderRegex.IsMatch(provider) || string.IsNullOrWhiteSpace(provider))
                throw new InvalidDataException("Invalid provider name in manifest");
            if (!ValidBaseUrl(baseUrl))
                throw new InvalidDataException("Manifest BaseUrl must be an HTTPS endpoint without credentials");
            if (apiKeyNode != null && !(ScenarioJson.IsStr(apiKeyNode, out string ak) && (ak.Length == 0 || ak == "****")))
                throw new InvalidDataException("Manifest must never include API credentials");
            if (!ScenarioJson.IsExactInt(raw["MaxOutputTokens"], out long maxTok) || maxTok <= 0)
                throw new InvalidDataException("Manifest MaxOutputTokens must be a positive integer");
            if (effortNode != null && (effort == null || !EffortRegex.IsMatch(effort)))
                throw new InvalidDataException("Invalid ReasoningEffort in manifest");
            if (budgetNode != null && (!ScenarioJson.IsExactInt(budgetNode, out long bVal) || bVal <= 0))
                throw new InvalidDataException("Invalid ThinkingBudget in manifest");
            bool hasStreamKey = raw.ContainsKey("Stream");
            bool streamOk = !hasStreamKey || (streamNode != null && ScenarioJson.IsBool(streamNode, out bool sb) && !sb);
            if (!streamOk)
                throw new InvalidDataException("Matched experiments require Stream=false");
            bool parallel = false;
            bool hasParallelKey = raw.ContainsKey("ParallelToolCalls");
            if (hasParallelKey && (parallelNode == null || !ScenarioJson.IsBool(parallelNode, out parallel)))
                throw new InvalidDataException("ParallelToolCalls must be a boolean");
            if (tempNode != null && (!ScenarioJson.IsNumber(tempNode, out double tv) || tv < 0d || tv > 2d))
                throw new InvalidDataException("Temperature must be null or a finite number in [0, 2]");
            if (reqFields.Any(kv => string.IsNullOrEmpty(kv.Key) || CoreRequestKeys.Contains(kv.Key)))
                throw new InvalidDataException("Invalid RequestFields in manifest");
            if (profilePathNode != null && (!ScenarioJson.IsStr(profilePathNode, out string pp) || string.IsNullOrWhiteSpace(pp)))
                throw new InvalidDataException("Invalid ProfilePath in manifest");

            var spec = new JsonObject
            {
                ["Model"] = model, ["ProviderName"] = provider, ["BaseUrl"] = baseUrl,
                ["ReasoningEffort"] = effort, ["MaxOutputTokens"] = maxTok,
                ["ThinkingBudget"] = ScenarioJson.CloneOrNull(budgetNode),
                ["Stream"] = false, ["ParallelToolCalls"] = parallel,
                ["Temperature"] = ScenarioJson.CloneOrNull(tempNode),
                ["RequestFields"] = reqFields.DeepClone(),
                ["ProfilePath"] = ScenarioJson.CloneOrNull(profilePathNode)
            };
            byModel[model] = spec.DeepClone();
            ordered.Add(spec);
        }
        return new JsonObject { ["Schema"] = 1, ["Models"] = ordered, ["ByModel"] = byModel };
    }

    public static JsonObject LoadManifest(string? path = null) =>
        string.IsNullOrEmpty(path) ? ValidateManifest(BuildDefaultManifest()) : ValidateManifest(ScenarioJson.ReadStrictObject(path));

    public static JsonObject LoadManifest(JsonObject? manifest) =>
        manifest == null ? ValidateManifest(BuildDefaultManifest()) : ValidateManifest(manifest);

    public static JsonObject ManifestSpecs(JsonObject? manifest = null)
    {
        if (manifest != null && manifest.ContainsKey("ByModel") && manifest.ContainsKey("Models"))
            return ScenarioJson.GetObj(manifest, "ByModel") ?? new JsonObject();
        return ScenarioJson.GetObj(LoadManifest(manifest), "ByModel") ?? new JsonObject();
    }

    public static List<string> GetArmLabels(int count)
    {
        if (count < 2 || count > ArmLabels.Length)
            throw new InvalidDataException("At least 2 arms are required");
        return Enumerable.Range(0, count).Select(i => ArmLabels[i].ToString()).ToList();
    }

    public static string ValidateProfile(JsonObject p, JsonObject? manifest = null)
    {
        JsonObject specs = ManifestSpecs(manifest);
        string? model = ScenarioJson.GetStrOrNull(p, "Model");
        JsonObject? spec = model != null ? ScenarioJson.GetObj(specs, model) : null;
        JsonNode? rawReq = ScenarioJson.Prop(p, "RequestFields");
        JsonObject? specReq = ScenarioJson.GetObj(spec, "RequestFields");
        bool reqOk = spec != null && (
            (rawReq == null && (specReq == null || specReq.Count == 0)) ||
            (rawReq is JsonObject rr && SameValue(rr, specReq)));
        JsonNode? apiKeyNode = ScenarioJson.Prop(p, "ApiKey");
        bool keyOk = apiKeyNode == null || (ScenarioJson.IsStr(apiKeyNode, out string ak) && (ak.Length == 0 || ak == "****"));
        if (spec == null || model == null ||
            !ScenarioJson.SameJson(p["ProviderName"], spec["ProviderName"]) ||
            !ScenarioJson.SameJson(p["BaseUrl"], spec["BaseUrl"]) || !keyOk ||
            !ScenarioJson.SameJson(ScenarioJson.Prop(p, "ReasoningEffort"), ScenarioJson.Prop(spec, "ReasoningEffort")) ||
            !ScenarioJson.SameJson(p["MaxOutputTokens"], spec["MaxOutputTokens"]) ||
            !ScenarioJson.SameJson(ScenarioJson.Prop(p, "ThinkingBudget"), ScenarioJson.Prop(spec, "ThinkingBudget")) ||
            !ScenarioJson.SameJson(ScenarioJson.Prop(p, "Stream"), spec["Stream"]) ||
            !ScenarioJson.SameJson(ScenarioJson.Prop(p, "ParallelToolCalls"), spec["ParallelToolCalls"]) ||
            !SameValue(ScenarioJson.Prop(p, "Temperature"), ScenarioJson.Prop(spec, "Temperature")) || !reqOk ||
            !ScenarioJson.IsExactInt(p["RequestTimeoutSeconds"], out long to) || to <= 0 ||
            !ScenarioJson.IsExactInt(p["MaxRetries"], out long mr) || mr <= 0)
            throw new InvalidDataException("Check the declared endpoint, thinking settings, Stream=false and redaction");
        return model;
    }

    public static Dictionary<string, Dictionary<int, string>> Choices(
        IReadOnlyList<int> seats, IReadOnlyList<int> swapSeats, IReadOnlyList<string>? models = null, JsonObject? manifest = null)
    {
        if (models != null && manifest != null)
            throw new InvalidDataException("Pass either models or manifest to choices, not both");
        string modelB, modelA;
        if (models != null)
        {
            if (models.Count != 2 || models.Distinct(StringComparer.Ordinal).Count() != 2 || models.Any(string.IsNullOrEmpty))
                throw new InvalidDataException("Provide exactly 2 distinct model identifiers for a 2-arm seat swap");
            modelB = models[0]; modelA = models[1];
        }
        else if (manifest != null)
        {
            JsonObject norm = manifest.ContainsKey("ByModel") && manifest.ContainsKey("Models") ? manifest : LoadManifest(manifest);
            JsonArray arr = ScenarioJson.GetArr(norm, "Models") ?? new JsonArray();
            if (arr.Count != 2) throw new InvalidDataException("2-arm seat swap requires a manifest with exactly 2 models");
            modelB = ScenarioJson.GetStrOrNull(arr[0] as JsonObject, "Model")!;
            modelA = ScenarioJson.GetStrOrNull(arr[1] as JsonObject, "Model")!;
        }
        else
        {
            modelB = DeepModel; modelA = QwenModel;
        }
        var seatSet = new HashSet<int>(seats);
        var swapSet = new HashSet<int>(swapSeats);
        if (seats.Count == 0 || seatSet.Count != seats.Count || seats.Any(s => s < 0 || s >= 10) ||
            swapSet.Count != swapSeats.Count || swapSet.Count == 0 || !swapSet.IsProperSubsetOf(seatSet))
            throw new InvalidDataException("Select a nonempty strict subset of the participating seats for the swapped model in arm A");

        var ordered = seats.OrderBy(s => s).ToList();
        return new Dictionary<string, Dictionary<int, string>>(StringComparer.Ordinal)
        {
            ["A"] = ordered.ToDictionary(s => s, s => swapSet.Contains(s) ? modelA : modelB),
            ["B"] = ordered.ToDictionary(s => s, s => swapSet.Contains(s) ? modelB : modelA)
        };
    }

    public static Dictionary<string, Dictionary<int, string>> RotationChoices(IReadOnlyList<int> seats, IReadOnlyList<string> models)
    {
        if (seats.Any(s => s < 0 || s >= 10) || seats.Distinct().Count() != seats.Count)
            throw new InvalidDataException("Select distinct valid participating seats");
        if (models.Count < 2 || models.Count > ArmLabels.Length ||
            models.Distinct(StringComparer.Ordinal).Count() != models.Count || models.Any(string.IsNullOrEmpty))
            throw new InvalidDataException("Provide at least 2 distinct model identifiers");
        if (seats.Count < models.Count)
            throw new InvalidDataException("At least as many participating seats as declared models are required for balanced rotation");

        var ordered = seats.OrderBy(s => s).ToList();
        int k = models.Count;
        var labels = GetArmLabels(k);
        var result = new Dictionary<string, Dictionary<int, string>>(StringComparer.Ordinal);
        for (int a = 0; a < k; a++)
        {
            var map = new Dictionary<int, string>();
            for (int i = 0; i < ordered.Count; i++)
                map[ordered[i]] = models[(i + a) % k];
            result[labels[a]] = map;
        }
        return result;
    }

    public static Dictionary<string, string> ProfileSignatures(IEnumerable<JsonObject> profiles, JsonObject? manifest = null)
    {
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        var controls = new HashSet<(long, long)>();
        foreach (JsonObject q in profiles)
        {
            string model = ValidateProfile(q, manifest);
            long retries = ScenarioJson.IsExactInt(q["MaxRetries"], out long mr) ? mr : 0L;
            long timeout = ScenarioJson.IsExactInt(q["RequestTimeoutSeconds"], out long to) ? to : 0L;
            controls.Add((retries, timeout));
            var clean = new JsonObject();
            foreach (var kv in q) if (kv.Key != "ApiKey") clean[kv.Key] = ScenarioJson.CloneOrNull(kv.Value);
            string stamp = Signature(clean);
            if (result.TryGetValue(model, out string? existing) && existing != stamp)
                throw new InvalidDataException("A seat uses different inference controls for the same model");
            result[model] = stamp;
        }
        if (controls.Count != 1)
            throw new InvalidDataException("Retry limits or request timeouts differ between providers");
        return result;
    }

    public static bool ValidBuild(JsonNode? node)
    {
        static bool Mod(JsonNode? x) =>
            ScenarioJson.IsStr(x, out string s) && Hex32.IsMatch(s) && s.Any(c => c != '0');
        if (node is not JsonObject b) return false;
        JsonObject? game = ScenarioJson.GetObj(b, "Game");
        string? manuals = ScenarioJson.GetStrOrNull(b, "ManualsSha256");
        return game != null &&
               Mod(b["Contracts"]) && Mod(b["Client"]) && Mod(b["Host"]) &&
               Mod(game["Contracts"]) && Mod(game["Bridge"]) && Mod(game["Simulation"]) &&
               ScenarioJson.SameJson(game["Contracts"], b["Contracts"]) &&
               manuals != null && Hex64.IsMatch(manuals) && manuals.Any(c => c != '0');
    }
}
