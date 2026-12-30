using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

internal static partial class ReleaseIntegrity
{
    internal const int ExitOk = 0;
    internal const int ExitUsage = 2;
    internal const int ExitSourceMismatch = 11;
    internal const int ExitTestRegistrationMismatch = 12;
    internal const int ExitModuleOrStaleMismatch = 13;
    internal const int ExitStageOrContractsMismatch = 14;
    internal const int ExitBuildIdentityMismatch = 15;

    private static readonly Guid PdbHashSha256 = new("8829d00f-11b8-4213-878b-770e8597ac16");
    private static readonly Guid PdbHashSha1 = new("ff1816ec-aa5e-4d10-87f7-6f4963833460");

    private static readonly HashSet<string> SkippedDirsAnyDepth = new(StringComparer.OrdinalIgnoreCase)
    {
        "bin", "obj", "__pycache__", ".git", ".vs", "node_modules"
    };

    private static readonly HashSet<string> SkippedTopLevelDirs = new(StringComparer.OrdinalIgnoreCase)
    {
        "logs", "backups"
    };

    private static readonly HashSet<string> ExplicitHelperOnlyFiles = new(StringComparer.OrdinalIgnoreCase)
    {
        "Audit18Agreements.cs",
        "Batch2TestFixtures.cs",
        "Batch3PromptFixtures.cs",
        "LegacyStateDiffAdapter.cs",
        "V065TestFixtures.cs"
    };

    private sealed record ModuleSpec(string Name, string RelDll, string RelPdb);

    private static readonly ModuleSpec[] ReleaseModules =
    {
        new("HumankindArena.Contracts.dll",
            "src/HumankindArena.Contracts/bin/Release/netstandard2.0/HumankindArena.Contracts.dll",
            "src/HumankindArena.Contracts/bin/Release/netstandard2.0/HumankindArena.Contracts.pdb"),
        new("HumankindLLMBridge.dll",
            "src/HumankindLLMBridge/bin/Release/net472/HumankindLLMBridge.dll",
            "src/HumankindLLMBridge/bin/Release/net472/HumankindLLMBridge.pdb"),
        new("HumankindArena.CliHost.dll",
            "src/HumankindArena.CliHost/bin/Release/net8.0/HumankindArena.CliHost.dll",
            "src/HumankindArena.CliHost/bin/Release/net8.0/HumankindArena.CliHost.pdb"),
        new("HumankindArena.Orchestrator.dll",
            "src/HumankindArena.Orchestrator/bin/Release/net8.0/HumankindArena.Orchestrator.dll",
            "src/HumankindArena.Orchestrator/bin/Release/net8.0/HumankindArena.Orchestrator.pdb"),
        new("HumankindArena.OverlayHud.dll",
            "src/HumankindArena.OverlayHud/bin/Release/net8.0-windows/HumankindArena.OverlayHud.dll",
            "src/HumankindArena.OverlayHud/bin/Release/net8.0-windows/HumankindArena.OverlayHud.pdb"),
        new("HumankindArena.WebDashboard.dll",
            "src/HumankindArena.WebDashboard/bin/Release/net8.0/HumankindArena.WebDashboard.dll",
            "src/HumankindArena.WebDashboard/bin/Release/net8.0/HumankindArena.WebDashboard.pdb")
    };

    private static readonly JsonSerializerOptions PrettyJson = new() { WriteIndented = true };

    private sealed class VerifyOptions
    {
        public string ProjectRoot = "";
        public string? ManifestPath;
        public string? SourceManifestPath;
        public string? GameDir;
        public bool CheckInstalled;
        public bool AllowOperatorReceipts;
        public string? UnitLogPath;
        public string? OutReportPath;
    }

    private sealed class GenerateOptions
    {
        public string ProjectRoot = "";
        public string OutputDir = "";
        public string Revision = "";
        public string? GameDir;
        public string? UnitLogPath;
    }

    private sealed class GateResult
    {
        public string Name { get; init; } = "";
        public string Code { get; init; } = "";
        public int FailureExitCode { get; init; }
        public string Status { get; set; } = "PASS";
        public List<string> Errors { get; } = new();
        public Dictionary<string, object?> Details { get; } = new();

        public void Fail(string reason)
        {
            Status = "FAIL";
            Errors.Add(reason);
        }
    }

    private sealed class ModuleInfo
    {
        public string Name = "";
        public string Sha256 = "";
        public string Mvid = "";
        public string PdbSha256 = "";
        public int VerifiedSourceFiles;
    }

    private sealed class TestAuditInfo
    {
        public List<string> Registrations = new();
        public List<string> TestFiles = new();
        public List<string> HelperOnlyFiles = new();
        public int? ObservedPassCount;
        public string? ObservedPassNamesSha256;
    }

    internal static int VerifyCli(string[] args)
    {
        if (!TryParseVerifyArgs(args, out var opts, out string? usageError))
        {
            Console.Error.WriteLine(usageError);
            Console.Error.WriteLine("Usage: PlayerDataAudit <projectRoot> --verify-release [--manifest <release.json>] [--source-manifest <source.sha256.json>] [--game-dir <GameDir>] [--check-installed] [--allow-operator-receipts] [--unit-log <unit.log>] [--out <report.json>]");
            return ExitUsage;
        }
        return RunVerify(opts, out _);
    }

    internal static int GenerateCli(string[] args)
    {
        if (!TryParseGenerateArgs(args, out var opts, out string? usageError))
        {
            Console.Error.WriteLine(usageError);
            Console.Error.WriteLine("Usage: PlayerDataAudit <projectRoot> --generate-release-manifest --output-dir <outDir> --revision <rev> [--game-dir <GameDir>] [--unit-log <unit.log>]");
            return ExitUsage;
        }
        return RunGenerate(opts);
    }

    private static bool TryParseVerifyArgs(string[] args, out VerifyOptions opts, out string? error)
    {
        opts = new VerifyOptions { ProjectRoot = Path.GetFullPath(args[0]) };
        error = null;
        for (int i = 2; i < args.Length; i++)
        {
            string flag = args[i];
            switch (flag)
            {
                case "--manifest":
                    if (++i >= args.Length) { error = "Missing value for --manifest."; return false; }
                    opts.ManifestPath = Path.GetFullPath(args[i]);
                    break;
                case "--source-manifest":
                    if (++i >= args.Length) { error = "Missing value for --source-manifest."; return false; }
                    opts.SourceManifestPath = Path.GetFullPath(args[i]);
                    break;
                case "--game-dir":
                    if (++i >= args.Length) { error = "Missing value for --game-dir."; return false; }
                    opts.GameDir = Path.GetFullPath(args[i]);
                    break;
                case "--check-installed":
                    opts.CheckInstalled = true;
                    break;
                case "--allow-operator-receipts":
                    opts.AllowOperatorReceipts = true;
                    break;
                case "--unit-log":
                    if (++i >= args.Length) { error = "Missing value for --unit-log."; return false; }
                    opts.UnitLogPath = Path.GetFullPath(args[i]);
                    break;
                case "--out":
                    if (++i >= args.Length) { error = "Missing value for --out."; return false; }
                    opts.OutReportPath = Path.GetFullPath(args[i]);
                    break;
                default:
                    error = $"Unknown option '{flag}' for --verify-release.";
                    return false;
            }
        }
        return true;
    }

    private static bool TryParseGenerateArgs(string[] args, out GenerateOptions opts, out string? error)
    {
        opts = new GenerateOptions { ProjectRoot = Path.GetFullPath(args[0]) };
        error = null;
        for (int i = 2; i < args.Length; i++)
        {
            string flag = args[i];
            switch (flag)
            {
                case "--output-dir":
                    if (++i >= args.Length) { error = "Missing value for --output-dir."; return false; }
                    opts.OutputDir = Path.GetFullPath(args[i]);
                    break;
                case "--revision":
                    if (++i >= args.Length) { error = "Missing value for --revision."; return false; }
                    opts.Revision = args[i].Trim();
                    break;
                case "--game-dir":
                    if (++i >= args.Length) { error = "Missing value for --game-dir."; return false; }
                    opts.GameDir = Path.GetFullPath(args[i]);
                    break;
                case "--unit-log":
                    if (++i >= args.Length) { error = "Missing value for --unit-log."; return false; }
                    opts.UnitLogPath = Path.GetFullPath(args[i]);
                    break;
                default:
                    error = $"Unknown option '{flag}' for --generate-release-manifest.";
                    return false;
            }
        }
        if (string.IsNullOrWhiteSpace(opts.OutputDir)) { error = "Missing required --output-dir."; return false; }
        if (string.IsNullOrWhiteSpace(opts.Revision)) { error = "Missing required --revision."; return false; }
        return true;
    }

    private sealed class VerificationRunData
    {
        public string Version = "";
        public Dictionary<string, ModuleInfo> Modules = new(StringComparer.Ordinal);
        public TestAuditInfo Tests = new();
        public BuildStamp? BuildIdentity;
    }

    private static int RunVerify(VerifyOptions opts, out VerificationRunData runData)
    {
        runData = new VerificationRunData();
        JsonDocument? manifestDoc = null;
        string? manifestLoadError = null;
        if (opts.ManifestPath != null)
        {
            try
            {
                if (!File.Exists(opts.ManifestPath))
                    manifestLoadError = $"Manifest not found: {opts.ManifestPath}";
                else
                    manifestDoc = JsonDocument.Parse(File.ReadAllBytes(opts.ManifestPath));
            }
            catch (Exception ex)
            {
                manifestLoadError = $"Failed to parse manifest JSON: {ex.Message}";
            }
        }

        using (manifestDoc)
        {
            JsonElement? manifestRoot = manifestDoc?.RootElement;
            string? version = TryReadReleaseVersion(opts.ProjectRoot, out string? versionError);
            runData.Version = version ?? "";

            var gate1 = RunGate1Source(opts, version, versionError, manifestRoot, manifestLoadError);
            var gate2 = RunGate2Tests(opts, manifestRoot, runData.Tests);
            var gate3 = RunGate3ModulesAndPdb(opts, version, versionError, manifestRoot, runData.Modules);
            var gate4 = RunGate4StageAndContracts(opts, version, versionError);
            var gate5 = RunGate5BuildIdentity(opts, manifestRoot, out var identity);
            runData.BuildIdentity = identity;

            var gates = new[] { gate1, gate2, gate3, gate4, gate5 };
            var firstFailure = gates.FirstOrDefault(g => g.Status == "FAIL");
            int exitCode = firstFailure?.FailureExitCode ?? ExitOk;

            var report = new Dictionary<string, object?>
            {
                ["Schema"] = 1,
                ["ProjectRoot"] = opts.ProjectRoot,
                ["Version"] = version,
                ["Succeeded"] = exitCode == ExitOk,
                ["ExitCode"] = exitCode,
                ["FailureCode"] = firstFailure?.Code,
                ["AllowOperatorReceipts"] = opts.AllowOperatorReceipts,
                ["CheckInstalled"] = opts.CheckInstalled,
                ["BuildIdentity"] = identity,
                ["Gates"] = gates.Select(g => new Dictionary<string, object?>
                {
                    ["Name"] = g.Name,
                    ["Code"] = g.Code,
                    ["Status"] = g.Status,
                    ["Errors"] = g.Errors,
                    ["Details"] = g.Details
                }).ToArray()
            };

            if (!string.IsNullOrWhiteSpace(opts.OutReportPath))
            {
                string? outDir = Path.GetDirectoryName(opts.OutReportPath);
                if (!string.IsNullOrEmpty(outDir)) Directory.CreateDirectory(outDir);
                File.WriteAllText(opts.OutReportPath, JsonSerializer.Serialize(report, PrettyJson), new UTF8Encoding(false));
            }

            foreach (var g in gates)
            {
                Console.WriteLine($"[RELEASE-INTEGRITY] {g.Name} ({g.Code}): {g.Status}");
                foreach (string err in g.Errors.Take(20))
                    Console.Error.WriteLine($"  - {err}");
                if (g.Errors.Count > 20)
                    Console.Error.WriteLine($"  - ... ({g.Errors.Count - 20} more errors)");
            }

            if (exitCode == ExitOk)
                Console.WriteLine($"PASS · ReleaseIntegrity v{version} · {runData.Tests.Registrations.Count} registrations · {runData.Modules.Count} modules verified");
            else
                Console.Error.WriteLine($"FAIL · ReleaseIntegrity exit={exitCode} ({firstFailure!.Code})");

            return exitCode;
        }
    }

    private static int RunGenerate(GenerateOptions opts)
    {
        var verifyOpts = new VerifyOptions
        {
            ProjectRoot = opts.ProjectRoot,
            GameDir = opts.GameDir,
            UnitLogPath = opts.UnitLogPath
        };
        int checkExit = RunVerify(verifyOpts, out var data);
        if (checkExit != ExitOk)
        {
            Console.Error.WriteLine($"FAIL · Refusing to generate release manifest because structural gate failed (exit {checkExit}).");
            return checkExit;
        }

        var sourceFiles = WalkSourceFiles(opts.ProjectRoot);
        var sourceMap = new SortedDictionary<string, string>(StringComparer.Ordinal);
        foreach (var (rel, fullPath) in sourceFiles)
            sourceMap[rel] = Sha256Lower(fullPath);

        Directory.CreateDirectory(opts.OutputDir);
        string sourceManifestName = "source.sha256.json";
        string sourceManifestPath = Path.Combine(opts.OutputDir, sourceManifestName);
        byte[] sourceManifestBytes = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(sourceMap, PrettyJson));
        File.WriteAllBytes(sourceManifestPath, sourceManifestBytes);
        string sourceManifestSha = Convert.ToHexString(SHA256.HashData(sourceManifestBytes)).ToLowerInvariant();

        var modulesObj = new SortedDictionary<string, object>(StringComparer.Ordinal);
        foreach (var mod in data.Modules.OrderBy(kv => kv.Key, StringComparer.Ordinal))
        {
            modulesObj[mod.Key] = new Dictionary<string, object?>
            {
                ["sha256"] = mod.Value.Sha256,
                ["mvid"] = mod.Value.Mvid,
                ["pdbSha256"] = mod.Value.PdbSha256,
                ["verifiedSourceFiles"] = mod.Value.VerifiedSourceFiles
            };
        }

        var testsObj = new Dictionary<string, object?>
        {
            ["Registrations"] = data.Tests.Registrations,
            ["TestFiles"] = data.Tests.TestFiles,
            ["HelperOnlyFiles"] = data.Tests.HelperOnlyFiles
        };
        if (data.Tests.ObservedPassCount.HasValue)
        {
            testsObj["ExpectedPassCount"] = data.Tests.ObservedPassCount.Value;
            testsObj["PassNamesSha256"] = data.Tests.ObservedPassNamesSha256;
        }

        var manifest = new Dictionary<string, object?>
        {
            ["Schema"] = 1,
            ["Version"] = data.Version,
            ["Revision"] = opts.Revision,
            ["SourceManifest"] = sourceManifestName,
            ["SourceManifestSha256"] = sourceManifestSha,
            ["SourceCount"] = sourceMap.Count,
            ["BuildIdentity"] = data.BuildIdentity,
            ["Modules"] = modulesObj,
            ["Tests"] = testsObj
        };

        string releaseManifestPath = Path.Combine(opts.OutputDir, "release-integrity.json");
        File.WriteAllText(releaseManifestPath, JsonSerializer.Serialize(manifest, PrettyJson), new UTF8Encoding(false));
        Console.WriteLine($"GENERATED · {sourceManifestPath} ({sourceMap.Count} files, sha256={sourceManifestSha})");
        Console.WriteLine($"GENERATED · {releaseManifestPath} (v{data.Version}, rev={opts.Revision})");
        return ExitOk;
    }

    private static GateResult RunGate1Source(
        VerifyOptions opts,
        string? version,
        string? versionError,
        JsonElement? manifestRoot,
        string? manifestLoadError)
    {
        var gate = new GateResult
        {
            Name = "Gate1_SourceIntegrity",
            Code = "SOURCE_MISMATCH",
            FailureExitCode = ExitSourceMismatch
        };

        if (opts.ManifestPath == null && opts.SourceManifestPath == null)
        {
            gate.Status = "SKIPPED";
            gate.Details["Reason"] = "No --manifest or --source-manifest supplied (structural-only mode).";
            return gate;
        }

        if (versionError != null)
            gate.Fail(versionError);

        if (manifestLoadError != null)
        {
            gate.Fail(manifestLoadError);
            return gate;
        }

        string? resolvedSourceManifest = opts.SourceManifestPath;
        string? expectedSourceManifestSha = null;
        int? expectedSourceCount = null;

        if (manifestRoot.HasValue)
        {
            var root = manifestRoot.Value;
            if (root.ValueKind != JsonValueKind.Object)
            {
                gate.Fail("Release manifest root must be a JSON object.");
                return gate;
            }

            if (TryGetStringProperty(root, "Version", out string? manifestVersion))
            {
                gate.Details["ManifestVersion"] = manifestVersion;
                if (version != null && !string.Equals(manifestVersion, version, StringComparison.Ordinal))
                    gate.Fail($"ArenaReleaseVersion '{version}' in Directory.Build.props != manifest Version '{manifestVersion}'.");
            }
            else
            {
                gate.Fail("Release manifest is missing required string property 'Version'.");
            }

            if (TryGetStringProperty(root, "SourceManifestSha256", out string? smSha) && !string.IsNullOrWhiteSpace(smSha))
                expectedSourceManifestSha = smSha.Trim();

            if (TryGetIntProperty(root, "SourceCount", out int smCount))
                expectedSourceCount = smCount;

            if (resolvedSourceManifest == null)
            {
                string manifestDir = Path.GetDirectoryName(opts.ManifestPath!)!;
                if (TryGetStringProperty(root, "SourceManifest", out string? smRel) && !string.IsNullOrWhiteSpace(smRel))
                {
                    resolvedSourceManifest = Path.IsPathRooted(smRel)
                        ? smRel
                        : Path.GetFullPath(Path.Combine(manifestDir, smRel));
                }
                else if (expectedSourceManifestSha != null)
                {
                    string sibling = Path.Combine(manifestDir, "source.sha256.json");
                    if (File.Exists(sibling))
                        resolvedSourceManifest = sibling;
                    else
                        gate.Fail("Manifest specifies SourceManifestSha256 but no --source-manifest was supplied and sibling source.sha256.json does not exist.");
                }
            }
        }

        if (resolvedSourceManifest == null)
            return gate;

        gate.Details["SourceManifestPath"] = resolvedSourceManifest;
        if (!File.Exists(resolvedSourceManifest))
        {
            gate.Fail($"Source manifest not found: {resolvedSourceManifest}");
            return gate;
        }

        byte[] smBytes = File.ReadAllBytes(resolvedSourceManifest);
        string actualSmSha = Convert.ToHexString(SHA256.HashData(smBytes)).ToLowerInvariant();
        gate.Details["SourceManifestSha256"] = actualSmSha;
        if (expectedSourceManifestSha != null &&
            !string.Equals(actualSmSha, expectedSourceManifestSha, StringComparison.OrdinalIgnoreCase))
        {
            gate.Fail($"source.sha256.json SHA-256 mismatch: expected {expectedSourceManifestSha}, actual {actualSmSha}.");
        }

        Dictionary<string, string> expectedFiles;
        try
        {
            using var smDoc = JsonDocument.Parse(smBytes);
            if (smDoc.RootElement.ValueKind != JsonValueKind.Object)
            {
                gate.Fail("source.sha256.json must be a JSON object mapping relative paths to SHA-256 hashes.");
                return gate;
            }
            expectedFiles = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var prop in smDoc.RootElement.EnumerateObject())
            {
                if (prop.Value.ValueKind != JsonValueKind.String || string.IsNullOrWhiteSpace(prop.Value.GetString()))
                {
                    gate.Fail($"Invalid hash value for '{prop.Name}' in source.sha256.json.");
                    return gate;
                }
                expectedFiles[prop.Name.Replace('\\', '/')] = prop.Value.GetString()!.Trim();
            }
        }
        catch (Exception ex)
        {
            gate.Fail($"Failed to parse source.sha256.json: {ex.Message}");
            return gate;
        }

        if (expectedSourceCount.HasValue && expectedFiles.Count != expectedSourceCount.Value)
            gate.Fail($"SourceCount mismatch: manifest declares {expectedSourceCount.Value}, source.sha256.json has {expectedFiles.Count}.");

        var diskFiles = WalkSourceFiles(opts.ProjectRoot);
        var diskMap = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (rel, fullPath) in diskFiles)
            diskMap[rel] = fullPath;

        var missing = new List<string>();
        var modified = new List<string>();
        var extra = new List<string>();
        var operatorReceipts = new List<string>();

        foreach (var kv in expectedFiles.OrderBy(k => k.Key, StringComparer.Ordinal))
        {
            if (!diskMap.TryGetValue(kv.Key, out string? fullPath))
            {
                missing.Add(kv.Key);
            }
            else
            {
                string actualHash = Sha256Lower(fullPath);
                if (!string.Equals(actualHash, kv.Value, StringComparison.OrdinalIgnoreCase))
                    modified.Add(kv.Key);
            }
        }

        foreach (string rel in diskMap.Keys.OrderBy(k => k, StringComparer.Ordinal))
        {
            if (expectedFiles.ContainsKey(rel)) continue;
            if (IsOperatorReceipt(rel))
            {
                operatorReceipts.Add(rel);
                if (!opts.AllowOperatorReceipts)
                    extra.Add(rel);
            }
            else
            {
                extra.Add(rel);
            }
        }

        gate.Details["ExpectedCount"] = expectedFiles.Count;
        gate.Details["DiskCount"] = diskMap.Count;
        gate.Details["MissingCount"] = missing.Count;
        gate.Details["ModifiedCount"] = modified.Count;
        gate.Details["ExtraCount"] = extra.Count;
        gate.Details["OperatorReceipts"] = operatorReceipts;
        if (missing.Count > 0) gate.Details["Missing"] = missing;
        if (modified.Count > 0) gate.Details["Modified"] = modified;
        if (extra.Count > 0) gate.Details["Extra"] = extra;

        foreach (string m in missing) gate.Fail($"Missing source file: {m}");
        foreach (string m in modified) gate.Fail($"Modified source file: {m}");
        foreach (string e in extra) gate.Fail($"Extra untracked file: {e}");
        return gate;
    }

    private sealed record MethodEntry(
        string OwnerType,
        string MethodName,
        string RelativeFile,
        MethodDeclarationSyntax Syntax,
        bool TakesActionRunner,
        bool IsTestsClassRunner);

    private static GateResult RunGate2Tests(VerifyOptions opts, JsonElement? manifestRoot, TestAuditInfo outputInfo)
    {
        var gate = new GateResult
        {
            Name = "Gate2_TestRegistration",
            Code = "TEST_REGISTRATION_MISMATCH",
            FailureExitCode = ExitTestRegistrationMismatch
        };

        string testsDir = Path.Combine(opts.ProjectRoot, "src", "HumankindArena.Orchestrator", "Tests");
        string archFile = Path.Combine(testsDir, "ArchitectureUnitTests.cs");
        if (!Directory.Exists(testsDir) || !File.Exists(archFile))
        {
            gate.Fail($"Tests directory or ArchitectureUnitTests.cs missing under {testsDir}.");
            return gate;
        }

        var csFiles = Directory.EnumerateFiles(testsDir, "*.cs", SearchOption.AllDirectories)
            .Select(f => (Rel: Path.GetRelativePath(testsDir, f).Replace('\\', '/'), Full: f))
            .OrderBy(x => x.Rel, StringComparer.Ordinal)
            .ToList();

        var methodMap = new Dictionary<(string Type, string Method), List<MethodEntry>>();
        var allEntries = new List<MethodEntry>();
        MethodDeclarationSyntax? runAllMethod = null;

        foreach (var (rel, full) in csFiles)
        {
            SyntaxTree tree;
            try
            {
                tree = CSharpSyntaxTree.ParseText(File.ReadAllText(full), path: full);
            }
            catch (Exception ex)
            {
                gate.Fail($"Failed to read/parse {rel}: {ex.Message}");
                continue;
            }

            var parseErrors = tree.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error).ToList();
            if (parseErrors.Count > 0)
            {
                gate.Fail($"C# syntax error in Tests/{rel}: {parseErrors[0].GetMessage()}");
                continue;
            }

            var root = tree.GetRoot();
            foreach (var method in root.DescendantNodes().OfType<MethodDeclarationSyntax>())
            {
                var owner = method.Ancestors().OfType<TypeDeclarationSyntax>().FirstOrDefault();
                if (owner == null) continue;
                string ownerName = owner.Identifier.ValueText;
                string methodName = method.Identifier.ValueText;
                bool takesAction = method.ParameterList.Parameters.Any(p => IsActionStringAction(p.Type));
                bool isTestsClassRunner = owner is ClassDeclarationSyntax &&
                    ownerName.Contains("Tests", StringComparison.Ordinal) &&
                    !string.Equals(ownerName, "ArchitectureUnitTests", StringComparison.Ordinal) &&
                    methodName is "Run" or "RunAll" or "Register";

                var entry = new MethodEntry(ownerName, methodName, rel, method, takesAction, isTestsClassRunner);
                allEntries.Add(entry);
                var key = (ownerName, methodName);
                if (!methodMap.TryGetValue(key, out var list))
                {
                    list = new List<MethodEntry>();
                    methodMap[key] = list;
                }
                list.Add(entry);

                if (string.Equals(rel, "ArchitectureUnitTests.cs", StringComparison.OrdinalIgnoreCase) &&
                    ownerName == "ArchitectureUnitTests" &&
                    methodName == "RunAll" &&
                    method.ParameterList.Parameters.Count == 0)
                {
                    runAllMethod = method;
                }
            }
        }

        if (runAllMethod?.Body == null)
        {
            gate.Fail("ArchitectureUnitTests.RunAll() method body not found.");
            return gate;
        }

        var registrations = ExtractRegistrationsFromRunAll(runAllMethod.Body);
        outputInfo.Registrations = registrations;

        // Reachability BFS from ArchitectureUnitTests.RunAll across all methods in Tests/.
        var reachableMethods = new HashSet<(string Type, string Method)>();
        var reachableFiles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var queue = new Queue<(string Type, string Method)>();

        void Enqueue(string typeName, string methodName)
        {
            var key = (typeName, methodName);
            if (methodMap.ContainsKey(key) && reachableMethods.Add(key))
                queue.Enqueue(key);
        }

        Enqueue("ArchitectureUnitTests", "RunAll");
        while (queue.Count > 0)
        {
            var current = queue.Dequeue();
            if (!methodMap.TryGetValue(current, out var entries)) continue;
            foreach (var entry in entries)
            {
                reachableFiles.Add(entry.RelativeFile);
                SyntaxNode? bodyNode = (SyntaxNode?)entry.Syntax.Body ?? entry.Syntax.ExpressionBody;
                if (bodyNode == null) continue;

                foreach (var call in bodyNode.DescendantNodes().OfType<InvocationExpressionSyntax>())
                {
                    if (call.Expression is IdentifierNameSyntax id)
                    {
                        Enqueue(entry.OwnerType, id.Identifier.ValueText);
                    }
                    else if (call.Expression is MemberAccessExpressionSyntax ma)
                    {
                        string? targetType = ExtractSimpleTypeName(ma.Expression);
                        if (targetType != null)
                            Enqueue(targetType, ma.Name.Identifier.ValueText);
                    }
                }

                foreach (var arg in bodyNode.DescendantNodes().OfType<ArgumentSyntax>())
                {
                    if (arg.Expression is MemberAccessExpressionSyntax ma)
                    {
                        string? targetType = ExtractSimpleTypeName(ma.Expression);
                        if (targetType != null)
                            Enqueue(targetType, ma.Name.Identifier.ValueText);
                    }
                    else if (arg.Expression is IdentifierNameSyntax id)
                    {
                        Enqueue(entry.OwnerType, id.Identifier.ValueText);
                    }
                }
            }
        }

        foreach (var entry in allEntries)
        {
            var key = (entry.OwnerType, entry.MethodName);
            if (ExplicitHelperOnlyFiles.Contains(entry.RelativeFile))
            {
                if (entry.TakesActionRunner || entry.IsTestsClassRunner)
                    gate.Fail($"Helper-only file '{entry.RelativeFile}' must not contain test runner method {entry.OwnerType}.{entry.MethodName}.");
                continue;
            }

            if (entry.TakesActionRunner && !reachableMethods.Contains(key))
                gate.Fail($"Unreachable Action<string,Action> test method: {entry.OwnerType}.{entry.MethodName} in Tests/{entry.RelativeFile}");

            if (entry.IsTestsClassRunner && !reachableMethods.Contains(key))
                gate.Fail($"Unreachable *Tests* runner method: {entry.OwnerType}.{entry.MethodName} in Tests/{entry.RelativeFile}");
        }

        var testFiles = new List<string>();
        var helperFiles = new List<string>();
        foreach (var (rel, _) in csFiles)
        {
            if (ExplicitHelperOnlyFiles.Contains(rel))
            {
                helperFiles.Add(rel);
            }
            else
            {
                testFiles.Add(rel);
                if (!string.Equals(rel, "ArchitectureUnitTests.cs", StringComparison.OrdinalIgnoreCase) &&
                    !reachableFiles.Contains(rel))
                {
                    gate.Fail($"Unreachable test file in Tests/: {rel}");
                }
            }
        }

        outputInfo.TestFiles = testFiles;
        outputInfo.HelperOnlyFiles = helperFiles;
        gate.Details["RegistrationCount"] = registrations.Count;
        gate.Details["TestFileCount"] = testFiles.Count;
        gate.Details["HelperOnlyFiles"] = helperFiles;

        if (opts.UnitLogPath != null)
            ParseAndValidateUnitLog(opts.UnitLogPath, gate, outputInfo);

        if (manifestRoot.HasValue && manifestRoot.Value.ValueKind == JsonValueKind.Object &&
            manifestRoot.Value.TryGetProperty("Tests", out var testsElem) &&
            testsElem.ValueKind == JsonValueKind.Object)
        {
            if (TryGetStringArrayProperty(testsElem, "Registrations", out var expectedRegs))
            {
                if (!registrations.SequenceEqual(expectedRegs, StringComparer.Ordinal))
                {
                    var missingRegs = expectedRegs.Except(registrations, StringComparer.Ordinal).ToList();
                    var extraRegs = registrations.Except(expectedRegs, StringComparer.Ordinal).ToList();
                    gate.Fail($"Manifest Tests.Registrations mismatch (expected {expectedRegs.Count}, actual {registrations.Count}; missing=[{string.Join(", ", missingRegs.Take(5))}], extra=[{string.Join(", ", extraRegs.Take(5))}]).");
                }
            }

            if (TryGetStringArrayProperty(testsElem, "TestFiles", out var expectedTestFiles))
            {
                var sortedExpected = expectedTestFiles.OrderBy(x => x, StringComparer.Ordinal).ToList();
                if (!testFiles.SequenceEqual(sortedExpected, StringComparer.Ordinal))
                {
                    var missingTf = sortedExpected.Except(testFiles, StringComparer.Ordinal).ToList();
                    var extraTf = testFiles.Except(sortedExpected, StringComparer.Ordinal).ToList();
                    gate.Fail($"Manifest Tests.TestFiles mismatch (missing=[{string.Join(", ", missingTf.Take(5))}], extra=[{string.Join(", ", extraTf.Take(5))}]).");
                }
            }

            if (TryGetStringArrayProperty(testsElem, "HelperOnlyFiles", out var expectedHelpers))
            {
                var sortedHelpers = expectedHelpers.OrderBy(x => x, StringComparer.Ordinal).ToList();
                if (!helperFiles.SequenceEqual(sortedHelpers, StringComparer.Ordinal))
                    gate.Fail("Manifest Tests.HelperOnlyFiles mismatch.");
            }

            if (opts.UnitLogPath != null && outputInfo.ObservedPassCount.HasValue)
            {
                if (TryGetIntProperty(testsElem, "ExpectedPassCount", out int expectedPassCount) &&
                    outputInfo.ObservedPassCount.Value != expectedPassCount)
                {
                    gate.Fail($"Unit-log [PASS] count mismatch: expected {expectedPassCount}, actual {outputInfo.ObservedPassCount.Value}.");
                }
                if (TryGetStringProperty(testsElem, "PassNamesSha256", out string? expectedPassSha) &&
                    !string.IsNullOrWhiteSpace(expectedPassSha) &&
                    !string.Equals(outputInfo.ObservedPassNamesSha256, expectedPassSha, StringComparison.OrdinalIgnoreCase))
                {
                    gate.Fail($"Unit-log PassNamesSha256 mismatch: expected {expectedPassSha}, actual {outputInfo.ObservedPassNamesSha256}.");
                }
            }
        }

        return gate;
    }

    private static List<string> ExtractRegistrationsFromRunAll(BlockSyntax body)
    {
        var result = new List<string>();
        foreach (var stmt in body.Statements)
        {
            if (stmt is not ExpressionStatementSyntax { Expression: InvocationExpressionSyntax inv })
                continue;
            if (inv.Expression is IdentifierNameSyntax id)
            {
                string name = id.Identifier.ValueText;
                if (name == "Run" && inv.ArgumentList.Arguments.Count >= 2)
                {
                    var targetExpr = inv.ArgumentList.Arguments[1].Expression;
                    if (targetExpr is MemberAccessExpressionSyntax ma)
                        result.Add(ma.ToString());
                    else if (targetExpr is IdentifierNameSyntax targetId)
                        result.Add(targetId.Identifier.ValueText);
                    else
                        result.Add("Run:" + inv.ArgumentList.Arguments[0].Expression.ToString());
                }
                else
                {
                    result.Add(name);
                }
            }
            else if (inv.Expression is MemberAccessExpressionSyntax ma)
            {
                if (string.Equals(ma.Expression.ToString(), "Console", StringComparison.Ordinal))
                    continue;
                result.Add(ma.ToString());
            }
        }
        return result;
    }

    private static void ParseAndValidateUnitLog(string unitLogPath, GateResult gate, TestAuditInfo info)
    {
        if (!File.Exists(unitLogPath))
        {
            gate.Fail($"Unit log not found: {unitLogPath}");
            return;
        }

        var passNames = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var duplicates = new List<string>();
        int failCount = 0;

        foreach (string rawLine in File.ReadLines(unitLogPath))
        {
            string line = rawLine.Trim();
            if (line.StartsWith("[FAIL] ", StringComparison.Ordinal))
            {
                failCount++;
            }
            else if (line.StartsWith("[PASS] ", StringComparison.Ordinal))
            {
                string name = line.Substring("[PASS] ".Length);
                passNames.Add(name);
                if (!seen.Add(name))
                    duplicates.Add(name);
            }
        }

        if (failCount > 0)
            gate.Fail($"Unit log contains {failCount} [FAIL] entries.");
        if (passNames.Count == 0)
            gate.Fail("Unit log contains zero [PASS] entries.");
        if (duplicates.Count > 0)
            gate.Fail($"Unit log contains duplicate [PASS] test names: {string.Join(", ", duplicates.Take(5))}");

        if (passNames.Count > 0)
        {
            string joined = string.Join("\n", passNames.OrderBy(n => n, StringComparer.Ordinal));
            string sha = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(joined))).ToLowerInvariant();
            info.ObservedPassCount = passNames.Count;
            info.ObservedPassNamesSha256 = sha;
            gate.Details["UnitLogPassCount"] = passNames.Count;
            gate.Details["UnitLogPassNamesSha256"] = sha;
        }
    }

}
