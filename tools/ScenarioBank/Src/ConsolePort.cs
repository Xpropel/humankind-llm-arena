using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace HumankindArena.ScenarioBank;

/// <summary>
/// C# port of tools/ScenarioBank/console.py (strict operator plan import validation,
/// secret screening, case folder lookup, manifest state check, and CLI arg validation).
/// </summary>
public static class ConsolePort
{
    public const int MaxPlanBytes = 512 * 1024;
    private static readonly Regex CaseIdRegex = new("\\A[a-f0-9]{16}\\z", RegexOptions.Compiled);
    private static readonly Regex Hex32Lower = new("\\A[a-f0-9]{32}\\z", RegexOptions.Compiled);
    private static readonly Regex SafeTitleRegex = new(@"\A[^\x00-\x1f:/\\?*|""<>]{1,160}\z", RegexOptions.Compiled);
    private static readonly Regex SecretRegex = new(@"(?i)(?:sk-[a-zA-Z0-9_-]{12,}|https?://|authorization|bearer\s|(?:api[_-]?key|baseurl|credential|password|access[_-]?token))", RegexOptions.Compiled);
    private static readonly JsonSerializerOptions UnescapedJson = new()
    {
        WriteIndented = false,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };
    private static readonly HashSet<string> AllowedTrialStates = new(StringComparer.Ordinal)
    {
        "Running", "PausedForPlayerInput", "Completed", "Paused",
        "PausedProviderOutage", "Failed", "Cancelled", "Aborted"
    };
    private static readonly HashSet<string> Operations = new(StringComparer.Ordinal)
    {
        "validate", "import", "status", "prepare", "menu", "close", "play", "resume", "record", "summary"
    };

    public static JsonObject ReadPlan(byte[] raw, string bankDir)
    {
        if (raw.Length == 0 || raw.Length > MaxPlanBytes)
            throw new InvalidDataException("Choose a single exported plan under 512 KiB");
        ReadOnlySpan<byte> clean = ScenarioJson.StripUtf8Bom(raw);
        var reader = new Utf8JsonReader(clean, new JsonReaderOptions { AllowTrailingCommas = false, CommentHandling = JsonCommentHandling.Disallow });
        CheckUniqueCaseInsensitiveKeys(ref reader);

        JsonObject obj = ScenarioJson.ReadStrictObjectFromBytes(raw, rejectDuplicateKeys: true);
        if (obj.Any(kv => !StudioPort.PlanKeys.Contains(kv.Key)) || !obj.ContainsKey("Players"))
            throw new InvalidDataException("Use the operator plan exported by the scenario editor");
        if (SecretRegex.IsMatch(obj.ToJsonString(UnescapedJson)) || ContainsSecretNode(obj))
            throw new InvalidDataException("Remove provider settings or secrets");

        string? title = ScenarioJson.GetStrOrNull(obj, "SourceTitle");
        string? filename = ScenarioJson.GetStrOrNull(obj, "SourceFile");
        if (title == null || !SafeTitleRegex.IsMatch(title) || filename == null)
            throw new InvalidDataException("Source name is missing");

        string fullBank = Path.GetFullPath(bankDir);
        string[] options =
        {
            Path.Combine(fullBank, "saves", title + ".ctr"),
            Path.Combine(fullBank, "branch", "saves", title + ".ctr")
        };
        string? matched = options.FirstOrDefault(opt => string.Equals(opt, filename, StringComparison.Ordinal));
        if (matched == null || !File.Exists(matched))
            throw new InvalidDataException("Choose an original save in this bank");
        ScenarioJson.NoSymlink(matched);
        if (!string.Equals(Path.GetFullPath(matched), matched, StringComparison.Ordinal))
            throw new InvalidDataException("Choose an original save in this bank");

        var (turn, actual, sha) = BankPort.ArchiveInfo(matched);
        string? objSha = ScenarioJson.GetStrOrNull(obj, "SourceSha256");
        if (actual != title || !ScenarioJson.IsExactInt(obj["SourceTurn"], out long st) || turn != st ||
            objSha == null || sha != objSha.ToLowerInvariant())
            throw new InvalidDataException("The referenced save has changed");
        return obj;
    }

    public static (string PlanFile, JsonObject Plan, string? ReportFile, JsonObject? ReportDoc) Lookup(string bankDir, string identity)
    {
        if (string.IsNullOrEmpty(identity) || !CaseIdRegex.IsMatch(identity))
            throw new InvalidDataException("Use the case id from import");
        string folder = Path.Combine(Path.GetFullPath(bankDir), "experiments", identity);
        string file = Path.Combine(folder, "plan.json");
        string shaFile = Path.Combine(folder, "sha256.txt");
        if (!Directory.Exists(folder) || !File.Exists(file) || !File.Exists(shaFile))
            throw new InvalidDataException("Unknown case");
        ScenarioJson.NoSymlink(folder);
        ScenarioJson.NoSymlink(file);
        byte[] raw = File.ReadAllBytes(file);
        if (ScenarioJson.Sha256HexLower(raw) != File.ReadAllText(shaFile, Encoding.ASCII))
            throw new InvalidDataException("A changed plan must be imported under a new id");
        JsonObject plan = ReadPlan(raw, bankDir);
        string[] attempts = Directory.GetFiles(folder, "plan.*.operator.json");
        if (attempts.Length > 1)
            throw new InvalidDataException("Multiple attempts found. Inspect the case folder");
        if (attempts.Length == 0)
            return (file, plan, null, null);

        string report = attempts[0];
        ScenarioJson.NoSymlink(report);
        JsonObject doc = ScenarioJson.ReadStrictObject(report, rejectDuplicateKeys: true);
        string? nonce = ScenarioJson.GetStrOrNull(doc, "PreparationId");
        JsonObject? dPlan = ScenarioJson.GetObj(doc, "Plan");
        bool planMatch = dPlan != null &&
            new[] { "SourceTitle", "SourceSha256", "TargetTurn", "SourceTurn", "SeatCount" }
                .All(k => ScenarioJson.SameJson(ScenarioJson.Prop(dPlan, k), ScenarioJson.Prop(plan, k))) &&
            ScenarioJson.SameJson(ScenarioJson.Prop(dPlan, "Players"), ScenarioJson.Prop(plan, "Players"));
        if (nonce == null || !Hex32Lower.IsMatch(nonce) ||
            Path.GetFileName(report) != $"plan.{nonce}.operator.json" ||
            !ScenarioJson.IsExactInt(doc["Schema"], out long sc) || sc != 2 || !planMatch)
            throw new InvalidDataException("The report does not match this export");
        return (file, plan, report, doc);
    }

    public static string ValidateTrialManifest(JsonObject manifest, JsonObject doc, string runName)
    {
        if (!ScenarioJson.SameJson(manifest["GameId"], doc["GameId"]) ||
            !ScenarioJson.SameJson(manifest["LastLoadId"], doc["LoadId"]) ||
            ScenarioJson.GetStrOrNull(manifest, "RunId") != runName)
            throw new InvalidDataException("Trial no longer belongs to the loaded case");
        string? status = ScenarioJson.GetStrOrNull(manifest, "Status");
        return status != null && AllowedTrialStates.Contains(status) ? status : "Unconfirmed";
    }

    public static void CheckOperationArgs(string operation, string? caseId, bool noReplay, int? seconds)
    {
        if (!Operations.Contains(operation))
            throw new InvalidDataException("Unknown case operation");
        if (noReplay && operation is not ("play" or "resume"))
            throw new InvalidDataException("Use --no-replay with play or resume");
        if (seconds.HasValue && (noReplay || operation is not ("play" or "resume" or "record") || seconds.Value < 1 || seconds.Value > 86400))
            throw new InvalidDataException("Use --seconds 1..86400 with play, resume or record");
        if ((operation is "validate" or "import") != (caseId == null))
            throw new InvalidDataException("Import and validate take a plan on standard input. Other commands take one case id.");
    }

    private static void CheckUniqueCaseInsensitiveKeys(ref Utf8JsonReader reader)
    {
        var stack = new Stack<HashSet<string>>();
        while (reader.Read())
        {
            if (reader.TokenType == JsonTokenType.StartObject) stack.Push(new HashSet<string>(StringComparer.Ordinal));
            else if (reader.TokenType == JsonTokenType.EndObject) stack.Pop();
            else if (reader.TokenType == JsonTokenType.PropertyName)
            {
                string key = CaseFoldKey(reader.GetString() ?? string.Empty);
                if (stack.Count == 0 || !stack.Peek().Add(key))
                    throw new InvalidDataException("Repeated JSON key");
            }
        }
    }

    private static string CaseFoldKey(string key) =>
        key.Replace("ẞ", "ss", StringComparison.Ordinal)
           .Replace("ß", "ss", StringComparison.Ordinal)
           .Replace("ς", "σ", StringComparison.Ordinal)
           .ToLowerInvariant();

    private static bool ContainsSecretNode(JsonNode? node)
    {
        if (node is JsonObject obj)
        {
            foreach (var kv in obj)
                if (SecretRegex.IsMatch(kv.Key) || ContainsSecretNode(kv.Value)) return true;
            return false;
        }
        if (node is JsonArray arr)
            return arr.Any(ContainsSecretNode);
        return node != null && ScenarioJson.IsStr(node, out string s) && SecretRegex.IsMatch(s);
    }

    public static int RunSelfTest(string repoRoot)
    {
        CheckOperationArgs("validate", null, false, null);
        CheckOperationArgs("play", "0123456789abcdef", false, 300);
        bool badArgs = false;
        try { CheckOperationArgs("import", "0123456789abcdef", false, null); } catch (InvalidDataException) { badArgs = true; }
        ScenarioJson.Check(badArgs, "import rejects case id");

        string tmp = ScenarioJson.CreatePhysicalTempDir("sb_console_");
        string savesDir = Path.Combine(tmp, "saves");
        Directory.CreateDirectory(savesDir);
        try
        {
            string save = Path.Combine(savesDir, "auto-save 33.ctr");
            PairPort.WriteSyntheticSave(save, 33, "auto-save 33");
            string sha = BankPort.ArchiveInfo(save).Sha256Lower;
            var plan = new JsonObject
            {
                ["SourceTitle"] = "auto-save 33", ["SourceFile"] = save, ["SourceSha256"] = sha,
                ["SourceTurn"] = 33, ["TargetTurn"] = 33, ["SeatCount"] = 2,
                ["Players"] = new JsonObject { ["Seats"] = new JsonArray(0, 1), ["Turns"] = 2 }
            };
            byte[] raw = ScenarioJson.Utf8NoBom.GetBytes(plan.ToJsonString());
            JsonObject parsed = ReadPlan(raw, tmp);
            ScenarioJson.Check(ScenarioJson.GetStrOrNull(parsed, "SourceTitle") == "auto-save 33", "valid plan accepted");

            var badDup = ScenarioJson.Utf8NoBom.GetBytes("{\"SourceTitle\":\"a\",\"sourcetitle\":\"b\"}");
            bool dupRejected = false;
            try { ReadPlan(badDup, tmp); } catch (InvalidDataException) { dupRejected = true; }
            ScenarioJson.Check(dupRejected, "case-fold duplicate rejected");

            var secretPlan = (JsonObject)plan.DeepClone();
            secretPlan["Players"]!["endpoint"] = "https://example.invalid";
            bool secRejected = false;
            try { ReadPlan(ScenarioJson.Utf8NoBom.GetBytes(secretPlan.ToJsonString()), tmp); } catch (InvalidDataException) { secRejected = true; }
            ScenarioJson.Check(secRejected, "secret URL rejected");

            string caseId = "0123456789abcdef";
            string expDir = Path.Combine(tmp, "experiments", caseId);
            Directory.CreateDirectory(expDir);
            File.WriteAllBytes(Path.Combine(expDir, "plan.json"), raw);
            File.WriteAllText(Path.Combine(expDir, "sha256.txt"), ScenarioJson.Sha256HexLower(raw));
            var looked = Lookup(tmp, caseId);
            ScenarioJson.Check(looked.ReportDoc == null, "lookup finds unattempted case");

            string state = ValidateTrialManifest(
                new JsonObject { ["GameId"] = "g", ["LastLoadId"] = "l", ["RunId"] = "r1", ["Status"] = "Completed" },
                new JsonObject { ["GameId"] = "g", ["LoadId"] = "l" }, "r1");
            ScenarioJson.Check(state == "Completed", "trial manifest validated");
            Console.WriteLine("ConsolePort self-test: 6/6 passed");
            return 0;
        }
        finally { if (Directory.Exists(tmp)) Directory.Delete(tmp, recursive: true); }
    }
}
