using System;
using System.IO;
using System.Reflection;
using System.Runtime.Loader;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

/// <summary>
/// Offline PlayerDataAudit driver executing all 6 cross-seat counterfactual FoW pairs inside the real
/// compiled HumankindArena.Orchestrator assembly (prompt, dynamic tool catalog, all 19 panels,
/// and validator error codes), plus leaky-mutant rejection and negative 1-byte drift self-test.
/// </summary>
public static class CounterfactualFow6
{
    private const string ExpectedSchema = "PlayerDataAudit-CounterfactualFow6-v2";
    private const string TestTypeName = "HumankindArena.Orchestrator.SR33CounterfactualFowTests";
    private static readonly UTF8Encoding StrictUtf8NoBom =
        new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    public static int Run() => Run(FindRepoRoot(), null);

    public static int Run(string repoRoot, string? outJsonPath = null)
    {
        try
        {
            string root = Path.GetFullPath(repoRoot);
            string reportJson = InvokeOrchestratorMethod<string>(root, "BuildCounterfactualReportJson", new object[] { root });
            ValidateReportJson(reportJson);
            if (!string.IsNullOrWhiteSpace(outJsonPath))
            {
                string fullOut = Path.GetFullPath(outJsonPath);
                string? dir = Path.GetDirectoryName(fullOut);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                File.WriteAllText(fullOut, reportJson + "\n", StrictUtf8NoBom);
            }
            Console.WriteLine(reportJson);
            return 0;
        }
        catch (Exception ex) when (ex is InvalidDataException or FileNotFoundException or DirectoryNotFoundException or JsonException or TargetInvocationException or InvalidOperationException or IOException)
        {
            Console.Error.WriteLine($"CounterfactualFow6 Run failed: {ex.InnerException?.Message ?? ex.Message}");
            return 1;
        }
    }

    public static int RunSelfTest() => RunSelfTest(FindRepoRoot());

    public static int RunSelfTest(string repoRoot)
    {
        try
        {
            string root = Path.GetFullPath(repoRoot);
            string reportJson = InvokeOrchestratorMethod<string>(root, "BuildCounterfactualReportJson", new object[] { root });
            ValidateReportJson(reportJson);
            bool negOk = InvokeOrchestratorMethod<bool>(root, "VerifyNegativeMutationDetection", new object[] { root });
            if (!negOk)
                throw new InvalidDataException("CounterfactualFow6 negative 1-byte mutation detection returned false.");
            VerifyTamperRejection(reportJson);
            Console.WriteLine("CounterfactualFow6 self-test PASSED. Six scenarios, four seats, distinct sources, identical hidden projections and visible control changes.");
            return 0;
        }
        catch (Exception ex) when (ex is InvalidDataException or FileNotFoundException or DirectoryNotFoundException or JsonException or TargetInvocationException or InvalidOperationException or IOException)
        {
            Console.Error.WriteLine($"CounterfactualFow6 self-test FAILED: {ex.InnerException?.Message ?? ex.Message}");
            return 1;
        }
    }

    // The report is consumed in a separate assembly. Do not trust its summary flags:
    // require every named challenge and independently compare both derived surfaces.
    private static readonly (string Key, string[] Mutants)[] Challenges =
    {
        ("hidden_foreign_war_treaty", ["third_party_conflict_relation", "unmet_major_relation_injected", "hidden_war_initiator_injected"]),
        ("fogged_foreign_settlement_garrison_queue", ["fogged_territory_settlement_id", "fogged_tile_district_name",
            "fogged_tile_movement_and_border", "fogged_tile_garrison_guid", "fogged_occupied_city_observation"]),
        ("undetected_stealth_foreign_army", ["foreign_army_is_invisible_flag", "foreign_army_stealth_value",
            "foreign_army_upkeep_and_overtime", "foreign_unit_guid_leak", "foreign_army_under_fog"]),
        ("unshared_foreign_tech_civic_resource_stock", ["unmet_research_contributor_index",
            "raw_unidentified_contributor_bitmask", "resource_god_access_flag", "resource_world_total_without_receipt"]),
        ("spectator_observer_cache_populated_vs_empty", ["world_seed_injected", "god_omniscient_tile_injected"]),
        ("third_party_private_surrender_treaty_draft", ["third_party_surrender_draft", "surrender_raw_pool_allocation_index",
            "third_party_treaty_proposition", "third_party_private_telegram"])
    };

    private static void Require(bool valid, string field)
    {
        if (!valid) throw new InvalidDataException("Missing or contradictory FoW evidence for " + field + ".");
    }

    private static JsonElement Field(JsonElement parent, string key, JsonValueKind kind)
    {
        if (parent.ValueKind != JsonValueKind.Object || !parent.TryGetProperty(key, out var value) || value.ValueKind != kind)
            throw new InvalidDataException("Missing or invalid FoW field " + key + ".");
        return value;
    }

    private static int Number(JsonElement parent, string key)
    {
        Require(Field(parent, key, JsonValueKind.Number).TryGetInt32(out int value), key);
        return value;
    }

    private static string Hash(JsonElement row, string name)
    {
        var digest = Field(row, name, JsonValueKind.String).GetString()!;
        Require(digest.Length == 64 && digest.All(c => c is >= '0' and <= '9' or >= 'a' and <= 'f'), name);
        return digest;
    }

    private static void ValidateSeat(JsonElement seat, int viewer, string[] challenges, HashSet<string> distinctViews)
    {
        Require(Number(seat, "Viewer") == viewer && Number(seat, "KnownPeer") == (viewer + 1) % 4 &&
            Number(seat, "ThirdPartyA") == (viewer + 2) % 4 && Number(seat, "ThirdPartyB") == (viewer + 3) % 4,
            "four-seat rotation");
        Field(seat, "ViewByteIdentical", JsonValueKind.True);
        Field(seat, "VisibleControlChanged", JsonValueKind.True);
        var a = Field(seat, "Base", JsonValueKind.Object);
        var b = Field(seat, "Hidden", JsonValueKind.Object);
        var c = Field(seat, "Visible", JsonValueKind.Object);
        foreach (var row in new[] { a, b, c })
            Require(Number(row, "SourceBytes") > 0 && Number(row, "ViewBytes") > 0, "input size");
        Require(new[] { a, b, c }.Select(x => Hash(x, "SourceSha256")).Distinct().Count() == 3, "upstream differences");
        Require(Number(a, "ViewBytes") == Number(b, "ViewBytes") &&
            Hash(a, "ViewSha256") == Hash(b, "ViewSha256") && Hash(b, "ViewSha256") != Hash(c, "ViewSha256") &&
            distinctViews.Add(Hash(a, "ViewSha256")), "full player view");
        bool renderedChange = false;
        foreach (string surface in new[] { "PromptSha256", "CatalogSha256", "PanelsSha256", "ValidatorSha256" })
        {
            var baseline = Hash(a, surface);
            Require(baseline == Hash(b, surface), surface);
            if (baseline != Hash(c, surface) && surface is "PromptSha256" or "PanelsSha256") renderedChange = true;
        }
        Require(renderedChange, "public control text");
        var rejected = Field(seat, "RejectedMutants", JsonValueKind.Array);
        Require(rejected.GetArrayLength() == challenges.Length &&
            challenges.ToHashSet(StringComparer.Ordinal).SetEquals(rejected.EnumerateArray().Select(x =>
                x.ValueKind == JsonValueKind.String ? x.GetString()! : string.Empty)), "rejected mutants");
    }

    private static void ValidateReportJson(string reportJson)
    {
        using var doc = JsonDocument.Parse(reportJson);
        var root = doc.RootElement;
        Require(Field(root, "Schema", JsonValueKind.String).GetString() == ExpectedSchema &&
            Field(root, "InputKind", JsonValueKind.String).GetString() == "OfflineContractRows", "schema and sample type");
        Require(Number(root, "PairsTotal") == Challenges.Length && Number(root, "PairsPassed") == Challenges.Length &&
            Number(root, "SeatTrials") == 4 * Challenges.Length, "challenge counts");
        foreach (string key in new[] { "AllByteIdentical", "AllLeakyMutantsRejected", "NegativeMutationDetectionPassed" })
            Field(root, key, JsonValueKind.True);
        var pairs = Field(root, "Pairs", JsonValueKind.Array);
        Require(pairs.GetArrayLength() == Challenges.Length, "challenge list");
        for (int i = 0; i < Challenges.Length; i++)
        {
            var pair = pairs[i];
            var expected = Challenges[i];
            Require(Number(pair, "Id") == i + 1 && Field(pair, "Key", JsonValueKind.String).GetString() == expected.Key,
                "challenge identity");
            foreach (string key in new[] { "AllByteIdentical", "AllLeakyMutantsRejected", "PromptByteIdentical",
                "CatalogByteIdentical", "PanelsByteIdentical", "ValidatorByteIdentical" })
                Field(pair, key, JsonValueKind.True);
            Require(Number(pair, "SeatsChecked") == 4 && Field(pair, "Failures", JsonValueKind.Array).GetArrayLength() == 0 &&
                Number(pair, "LeakyMutantsTotal") == 4 * expected.Mutants.Length &&
                Number(pair, "LeakyMutantsRejected") == 4 * expected.Mutants.Length, "challenge verdict");
            var seats = Field(pair, "SeatEvidence", JsonValueKind.Array);
            Require(seats.GetArrayLength() == 4, "seat evidence");
            var distinctViews = new HashSet<string>(StringComparer.Ordinal);
            for (int viewer = 0; viewer < 4; viewer++)
                ValidateSeat(seats[viewer], viewer, expected.Mutants, distinctViews);
        }
    }

    private static void VerifyTamperRejection(string reportJson)
    {
        void Reject(string label, Action<JsonNode> tamper)
        {
            var edited = JsonNode.Parse(reportJson)!;
            tamper(edited);
            try { ValidateReportJson(edited.ToJsonString()); }
            catch (InvalidDataException)
            {
                Console.WriteLine("FoW negative control rejected " + label);
                return;
            }
            throw new InvalidDataException("FoW verifier accepted " + label);
        }
        static JsonNode Pair(JsonNode report) => report["Pairs"]![0]!;
        static JsonNode Seat(JsonNode report) => Pair(report)["SeatEvidence"]![0]!;
        Reject("wrong summary", r => r["PairsPassed"] = 5);
        Reject("repeated challenge", r => r["Pairs"]![1] = Pair(r).DeepClone());
        Reject("empty evidence", r => Pair(r)["SeatEvidence"] = new JsonArray());
        Reject("repeated seat", r => Pair(r)["SeatEvidence"]![1] = Seat(r).DeepClone());
        Reject("relabelled seat", r =>
        {
            foreach (var stage in new[] { "Base", "Hidden", "Visible" })
                Pair(r)["SeatEvidence"]![1]![stage] = Seat(r)[stage]!.DeepClone();
        });
        Reject("same upstream state", r => Seat(r)["Hidden"]!["SourceSha256"] = Seat(r)["Base"]!["SourceSha256"]!.DeepClone());
        Reject("missing upstream bytes", r => Seat(r)["Base"]!["SourceBytes"] = 0);
        Reject("false view equality", r => Seat(r)["Hidden"]!["ViewSha256"] = Seat(r)["Visible"]!["ViewSha256"]!.DeepClone());
        Reject("same visible control", r => Seat(r)["Visible"]!["ViewSha256"] = Seat(r)["Hidden"]!["ViewSha256"]!.DeepClone());
        Reject("public text unchanged", r =>
        {
            foreach (string text in new[] { "PromptSha256", "PanelsSha256" })
                Seat(r)["Visible"]![text] = Seat(r)["Hidden"]![text]!.DeepClone();
        });
        foreach (var surface in new[] { "PromptSha256", "CatalogSha256", "PanelsSha256", "ValidatorSha256" })
            Reject("drift in " + surface, r => Seat(r)["Hidden"]![surface] = new string('f', 64));
        Reject("absent rejection", r => Seat(r)["RejectedMutants"]!.AsArray().RemoveAt(0));
        Reject("duplicate rejection", r => Seat(r)["RejectedMutants"]![1] = Seat(r)["RejectedMutants"]![0]!.DeepClone());
        Reject("contradictory failure", r => Pair(r)["Failures"]!.AsArray().Add("mismatch"));
    }

    private static T InvokeOrchestratorMethod<T>(string repoRoot, string methodName, object[] args)
    {
        string orchDll = ResolveOrchestratorDll(repoRoot);
        string binDir = Path.GetDirectoryName(orchDll)!;
        var context = new HostLoadContext(binDir);
        try
        {
            Assembly asm = context.LoadFromAssemblyPath(orchDll);
            Type? testType = asm.GetType(TestTypeName, throwOnError: false);
            if (testType == null)
                throw new InvalidDataException($"Type {TestTypeName} not found in {orchDll}.");
            MethodInfo? method = testType.GetMethod(methodName, BindingFlags.Public | BindingFlags.Static);
            if (method == null)
                throw new InvalidDataException($"Method {TestTypeName}.{methodName} not found in {orchDll}.");
            object? result = method.Invoke(null, args);
            if (result is not T typed)
                throw new InvalidDataException($"{TestTypeName}.{methodName} returned unexpected type {result?.GetType().FullName ?? "null"}.");
            return typed;
        }
        finally
        {
            context.Unload();
        }
    }

    private static string ResolveOrchestratorDll(string repoRoot)
    {
        string release = Path.Combine(repoRoot, "src", "HumankindArena.Orchestrator", "bin", "Release", "net8.0", "HumankindArena.Orchestrator.dll");
        if (File.Exists(release)) return release;
        string debug = Path.Combine(repoRoot, "src", "HumankindArena.Orchestrator", "bin", "Debug", "net8.0", "HumankindArena.Orchestrator.dll");
        if (File.Exists(debug)) return debug;
        throw new FileNotFoundException(
            "HumankindArena.Orchestrator.dll not found under bin/{Release,Debug}/net8.0; build Orchestrator before running CounterfactualFow6.",
            release);
    }

    private static string FindRepoRoot()
    {
        foreach (string start in new[] { AppContext.BaseDirectory, Directory.GetCurrentDirectory() })
        {
            if (string.IsNullOrEmpty(start)) continue;
            for (var dir = new DirectoryInfo(start); dir != null; dir = dir.Parent)
                if (File.Exists(Path.Combine(dir.FullName, "HumankindLLMArena.sln")))
                    return dir.FullName;
        }
        throw new DirectoryNotFoundException($"Could not locate HumankindLLMArena.sln above {AppContext.BaseDirectory}.");
    }

    private sealed class HostLoadContext : AssemblyLoadContext
    {
        private readonly string _binDir;

        public HostLoadContext(string binDir) : base("CounterfactualFow6Ctx", isCollectible: true)
        {
            _binDir = binDir;
        }

        protected override Assembly? Load(AssemblyName assemblyName)
        {
            if (string.IsNullOrEmpty(assemblyName.Name)) return null;
            string candidate = Path.Combine(_binDir, assemblyName.Name + ".dll");
            return File.Exists(candidate) ? LoadFromAssemblyPath(candidate) : null;
        }
    }
}
