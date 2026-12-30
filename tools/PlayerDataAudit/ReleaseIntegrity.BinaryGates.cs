using System.Reflection;
using Srm = System.Reflection.Metadata;
using System.Security.Cryptography;
using System.Text.Json;
using System.Xml.Linq;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Mono.Cecil;

internal static partial class ReleaseIntegrity
{
    private static GateResult RunGate3ModulesAndPdb(
        VerifyOptions opts,
        string? version,
        string? versionError,
        JsonElement? manifestRoot,
        Dictionary<string, ModuleInfo> modulesOut)
    {
        var gate = new GateResult
        {
            Name = "Gate3_ModulesAndPdb",
            Code = "MODULE_OR_STALE_MISMATCH",
            FailureExitCode = ExitModuleOrStaleMismatch
        };

        if (versionError != null)
            gate.Fail(versionError);

        string normalizedRoot = Path.GetFullPath(opts.ProjectRoot).Replace('\\', '/').TrimEnd('/');
        var distinctVerifiedCs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var spec in ReleaseModules)
        {
            string dllPath = Path.Combine(opts.ProjectRoot, spec.RelDll.Replace('/', Path.DirectorySeparatorChar));
            string pdbPath = Path.Combine(opts.ProjectRoot, spec.RelPdb.Replace('/', Path.DirectorySeparatorChar));

            if (!File.Exists(dllPath))
            {
                gate.Fail($"Missing compiled Release DLL: {spec.RelDll}");
                continue;
            }

            string dllSha = Sha256Lower(dllPath);
            string mvid = "";
            try
            {
                using var mod = ModuleDefinition.ReadModule(dllPath);
                mvid = mod.Mvid.ToString("N");
            }
            catch (Exception ex)
            {
                gate.Fail($"Invalid compiled DLL '{spec.RelDll}': {ex.Message}");
                continue;
            }

            if (!File.Exists(pdbPath))
            {
                gate.Fail($"Missing Portable PDB for {spec.Name}: {spec.RelPdb}");
                continue;
            }

            string pdbSha = Sha256Lower(pdbPath);
            int verifiedDocs = VerifyPortablePdbSources(opts.ProjectRoot, normalizedRoot, spec.Name, pdbPath, gate, distinctVerifiedCs);
            if (verifiedDocs == 0)
                gate.Fail($"Portable PDB '{spec.RelPdb}' contained zero verifiable project source documents.");

            modulesOut[spec.Name] = new ModuleInfo
            {
                Name = spec.Name,
                Sha256 = dllSha,
                Mvid = mvid,
                PdbSha256 = pdbSha,
                VerifiedSourceFiles = verifiedDocs
            };
        }

        // Verify HumankindArena.Contracts.dll is byte-identical across ALL 6 build/stage outputs.
        if (!string.IsNullOrEmpty(version))
        {
            string[] contractsOutputs =
            {
                "src/HumankindArena.Contracts/bin/Release/netstandard2.0/HumankindArena.Contracts.dll",
                "src/HumankindLLMBridge/bin/Release/net472/HumankindArena.Contracts.dll",
                "src/HumankindArena.CliHost/bin/Release/net8.0/HumankindArena.Contracts.dll",
                "src/HumankindArena.Orchestrator/bin/Release/net8.0/HumankindArena.Contracts.dll",
                "src/HumankindArena.OverlayHud/bin/Release/net8.0-windows/HumankindArena.Contracts.dll",
                $"deploy_stage_v{version}/HumankindArena.Contracts.dll"
            };

            byte[]? canonicalBytes = null;
            string? canonicalRel = null;
            foreach (string rel in contractsOutputs)
            {
                string full = Path.Combine(opts.ProjectRoot, rel.Replace('/', Path.DirectorySeparatorChar));
                if (!File.Exists(full))
                {
                    gate.Fail($"Missing HumankindArena.Contracts.dll output: {rel}");
                    continue;
                }
                byte[] bytes = File.ReadAllBytes(full);
                if (canonicalBytes == null)
                {
                    canonicalBytes = bytes;
                    canonicalRel = rel;
                }
                else if (!bytes.AsSpan().SequenceEqual(canonicalBytes))
                {
                    string h1 = Convert.ToHexString(SHA256.HashData(canonicalBytes)).ToLowerInvariant();
                    string h2 = Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
                    gate.Fail($"HumankindArena.Contracts.dll mismatch between '{canonicalRel}' ({h1}) and '{rel}' ({h2}).");
                }
            }
        }

        // Verify against manifest Modules if present.
        if (manifestRoot.HasValue && manifestRoot.Value.ValueKind == JsonValueKind.Object &&
            manifestRoot.Value.TryGetProperty("Modules", out var modulesElem) &&
            modulesElem.ValueKind == JsonValueKind.Object)
        {
            foreach (var spec in ReleaseModules)
            {
                if (!modulesElem.TryGetProperty(spec.Name, out var entry) || entry.ValueKind != JsonValueKind.Object)
                {
                    gate.Fail($"Manifest Modules is missing entry for '{spec.Name}'.");
                    continue;
                }
                if (!modulesOut.TryGetValue(spec.Name, out var actual))
                    continue;

                if (TryGetStringPropertyIgnoreCase(entry, "sha256", out string? expectedSha) &&
                    !string.Equals(actual.Sha256, expectedSha, StringComparison.OrdinalIgnoreCase))
                {
                    gate.Fail($"Module SHA-256 mismatch for {spec.Name}: expected {expectedSha}, actual {actual.Sha256}.");
                }

                if (TryGetStringPropertyIgnoreCase(entry, "mvid", out string? expectedMvid) &&
                    !string.IsNullOrWhiteSpace(expectedMvid) &&
                    !string.Equals(actual.Mvid, expectedMvid, StringComparison.OrdinalIgnoreCase))
                {
                    gate.Fail($"Module MVID mismatch for {spec.Name}: expected {expectedMvid}, actual {actual.Mvid}.");
                }

                if (TryGetStringPropertyIgnoreCase(entry, "pdbSha256", out string? expectedPdbSha) &&
                    !string.IsNullOrWhiteSpace(expectedPdbSha) &&
                    !string.Equals(actual.PdbSha256, expectedPdbSha, StringComparison.OrdinalIgnoreCase))
                {
                    gate.Fail($"Module PDB SHA-256 mismatch for {spec.Name}: expected {expectedPdbSha}, actual {actual.PdbSha256}.");
                }
            }
        }

        gate.Details["VerifiedModules"] = modulesOut.Count;
        gate.Details["VerifiedDistinctCsFiles"] = distinctVerifiedCs.Count;
        return gate;
    }

    private static int VerifyPortablePdbSources(
        string projectRoot,
        string normalizedRoot,
        string moduleName,
        string pdbPath,
        GateResult gate,
        HashSet<string> distinctVerifiedCs)
    {
        int verified = 0;
        try
        {
            using var fs = File.OpenRead(pdbPath);
            using var provider = Srm.MetadataReaderProvider.FromPortablePdbStream(fs);
            var reader = provider.GetMetadataReader();
            const string pathMapPrefix = "/_/HumankindLLMArena/";
            string rootPrefix = normalizedRoot + "/";

            foreach (var docHandle in reader.Documents)
            {
                var doc = reader.GetDocument(docHandle);
                if (doc.Name.IsNil) continue;
                string rawName = reader.GetString(doc.Name).Replace('\\', '/');
                string? rel = null;
                if (rawName.StartsWith(pathMapPrefix, StringComparison.OrdinalIgnoreCase))
                    rel = rawName.Substring(pathMapPrefix.Length);
                else if (rawName.StartsWith(rootPrefix, StringComparison.OrdinalIgnoreCase))
                    rel = rawName.Substring(rootPrefix.Length);
                else
                    continue;

                string[] parts = rel.Split('/', StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length == 0 || parts.Any(p =>
                        string.Equals(p, "obj", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(p, "bin", StringComparison.OrdinalIgnoreCase)))
                {
                    continue;
                }

                string diskPath = Path.Combine(projectRoot, rel.Replace('/', Path.DirectorySeparatorChar));
                if (!File.Exists(diskPath))
                {
                    gate.Fail($"Stale/missing source file referenced in {moduleName} PDB: {rel}");
                    continue;
                }

                if (doc.HashAlgorithm.IsNil || doc.Hash.IsNil)
                {
                    gate.Fail($"Missing source hash metadata in {moduleName} PDB for: {rel}");
                    continue;
                }

                Guid alg = reader.GetGuid(doc.HashAlgorithm);
                byte[] pdbHash = reader.GetBlobBytes(doc.Hash);
                byte[] diskBytes = File.ReadAllBytes(diskPath);
                byte[] diskHash;
                if (alg == PdbHashSha256)
                    diskHash = SHA256.HashData(diskBytes);
                else if (alg == PdbHashSha1)
                    diskHash = SHA1.HashData(diskBytes);
                else
                {
                    gate.Fail($"Unsupported PDB hash algorithm {alg} for {rel} in {moduleName}.");
                    continue;
                }

                if (!diskHash.AsSpan().SequenceEqual(pdbHash))
                {
                    gate.Fail($"Stale DLL detected ({moduleName} PDB hash differs from on-disk file): {rel}");
                    continue;
                }

                verified++;
                if (rel.EndsWith(".cs", StringComparison.OrdinalIgnoreCase))
                    distinctVerifiedCs.Add(rel);
            }
        }
        catch (Exception ex)
        {
            gate.Fail($"Failed to read Portable PDB '{pdbPath}': {ex.Message}");
        }
        return verified;
    }

    private static GateResult RunGate4StageAndContracts(VerifyOptions opts, string? version, string? versionError)
    {
        var gate = new GateResult
        {
            Name = "Gate4_StageAndContracts",
            Code = "STAGE_OR_CONTRACTS_MISMATCH",
            FailureExitCode = ExitStageOrContractsMismatch
        };

        if (versionError != null || string.IsNullOrEmpty(version))
        {
            gate.Fail(versionError ?? "ArenaReleaseVersion missing.");
            return gate;
        }

        string stageDir = Path.Combine(opts.ProjectRoot, $"deploy_stage_v{version}");
        string sumsPath = Path.Combine(stageDir, "SHA256SUMS.txt");
        string stagedContracts = Path.Combine(stageDir, "HumankindArena.Contracts.dll");
        string stagedBridge = Path.Combine(stageDir, "HumankindLLMBridge.dll");
        string builtBridge = Path.Combine(opts.ProjectRoot, "src", "HumankindLLMBridge", "bin", "Release", "net472", "HumankindLLMBridge.dll");
        string hostContracts = Path.Combine(opts.ProjectRoot, "src", "HumankindArena.Orchestrator", "bin", "Release", "net8.0", "HumankindArena.Contracts.dll");

        if (!Directory.Exists(stageDir)) { gate.Fail($"Missing deploy stage directory: {stageDir}"); return gate; }
        if (!File.Exists(sumsPath)) gate.Fail($"Missing stage digest file: {sumsPath}");
        if (!File.Exists(stagedContracts)) gate.Fail($"Missing staged Contracts DLL: {stagedContracts}");
        if (!File.Exists(stagedBridge)) gate.Fail($"Missing staged Bridge DLL: {stagedBridge}");
        if (gate.Errors.Count > 0) return gate;

        string stagedContractsUpper = Sha256Upper(stagedContracts);
        string stagedBridgeUpper = Sha256Upper(stagedBridge);

        // 1. Validate SHA256SUMS.txt exact uppercase hashes, no missing/extra entries.
        var expectedSums = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["HumankindArena.Contracts.dll"] = stagedContractsUpper,
            ["HumankindLLMBridge.dll"] = stagedBridgeUpper
        };
        var seenSums = new HashSet<string>(StringComparer.Ordinal);
        string[] rawLines = File.ReadAllLines(sumsPath);
        foreach (string raw in rawLines)
        {
            if (string.IsNullOrEmpty(raw)) continue;
            int sep = raw.IndexOf("  ", StringComparison.Ordinal);
            if (sep != 64 || raw.Length <= 66)
            {
                gate.Fail($"Malformed SHA256SUMS.txt line: '{raw}'");
                continue;
            }
            string hashToken = raw.Substring(0, 64);
            string fileToken = raw.Substring(66);
            if (!IsExactUppercaseHex(hashToken))
                gate.Fail($"SHA256SUMS.txt digest for '{fileToken}' is not exact uppercase hex.");
            if (!seenSums.Add(fileToken))
            {
                gate.Fail($"Duplicate entry in SHA256SUMS.txt: '{fileToken}'");
                continue;
            }
            if (!expectedSums.TryGetValue(fileToken, out string? expectedHash))
            {
                gate.Fail($"Unexpected extra entry in SHA256SUMS.txt: '{fileToken}'");
            }
            else if (!string.Equals(hashToken, expectedHash, StringComparison.Ordinal))
            {
                gate.Fail($"SHA256SUMS.txt digest mismatch for '{fileToken}': manifest={hashToken}, staged={expectedHash}.");
            }
        }
        foreach (string reqFile in expectedSums.Keys)
        {
            if (!seenSums.Contains(reqFile))
                gate.Fail($"Missing required entry in SHA256SUMS.txt: '{reqFile}'");
        }

        // 2. Compare staged Bridge & Contracts against Release outputs.
        if (!File.Exists(builtBridge))
            gate.Fail($"Missing built Bridge DLL: {builtBridge}");
        else if (!File.ReadAllBytes(stagedBridge).AsSpan().SequenceEqual(File.ReadAllBytes(builtBridge)))
            gate.Fail("Staged HumankindLLMBridge.dll differs from src/HumankindLLMBridge/bin/Release/net472/HumankindLLMBridge.dll.");

        if (!File.Exists(hostContracts))
            gate.Fail($"Missing Orchestrator Contracts DLL: {hostContracts}");
        else if (!File.ReadAllBytes(stagedContracts).AsSpan().SequenceEqual(File.ReadAllBytes(hostContracts)))
            gate.Fail("Staged HumankindArena.Contracts.dll differs from src/HumankindArena.Orchestrator/bin/Release/net8.0/HumankindArena.Contracts.dll.");

        // 3. Cecil cross-assembly verification: every Contracts Type/Method/Field ref in staged Bridge resolves cleanly,
        //    and ArenaRelease.Current matches Directory.Build.props ArenaReleaseVersion.
        VerifyCecilContractsBinding(stagedBridge, stagedContracts, version, gate);

        // 4. Optional read-only installed plugin check against Epic GameDir.
        if (opts.CheckInstalled)
        {
            if (string.IsNullOrWhiteSpace(opts.GameDir))
            {
                gate.Fail("--check-installed requires --game-dir <GameDir>.");
            }
            else
            {
                string pluginsDir = Path.Combine(opts.GameDir, "BepInEx", "plugins", "HumankindLLMBridge");
                string instContracts = Path.Combine(pluginsDir, "HumankindArena.Contracts.dll");
                string instBridge = Path.Combine(pluginsDir, "HumankindLLMBridge.dll");
                gate.Details["InstalledPluginsDir"] = pluginsDir;

                if (!File.Exists(instContracts))
                    gate.Fail($"Missing installed Contracts DLL: {instContracts}");
                else
                {
                    string instSha = Sha256Upper(instContracts);
                    if (!string.Equals(instSha, stagedContractsUpper, StringComparison.Ordinal))
                        gate.Fail($"Installed HumankindArena.Contracts.dll ({instSha}) differs from staged ({stagedContractsUpper}).");
                }

                if (!File.Exists(instBridge))
                    gate.Fail($"Missing installed Bridge DLL: {instBridge}");
                else
                {
                    string instSha = Sha256Upper(instBridge);
                    if (!string.Equals(instSha, stagedBridgeUpper, StringComparison.Ordinal))
                        gate.Fail($"Installed HumankindLLMBridge.dll ({instSha}) differs from staged ({stagedBridgeUpper}).");
                }
            }
        }

        return gate;
    }

    private static void VerifyCecilContractsBinding(string stagedBridge, string stagedContracts, string expectedVersion, GateResult gate)
    {
        try
        {
            using var contractsMod = ModuleDefinition.ReadModule(stagedContracts);
            using var bridgeMod = ModuleDefinition.ReadModule(stagedBridge);

            // Check ArenaRelease.Current inside staged Contracts (and Bridge if present).
            CheckArenaReleaseConstant(contractsMod, "HumankindArena.Contracts.dll", expectedVersion, required: true, gate);
            CheckArenaReleaseConstant(bridgeMod, "HumankindLLMBridge.dll", expectedVersion, required: false, gate);

            if (!bridgeMod.AssemblyReferences.Any(a => string.Equals(a.Name, "HumankindArena.Contracts", StringComparison.Ordinal)))
                gate.Fail("Staged HumankindLLMBridge.dll does not reference HumankindArena.Contracts.");

            var contractsTypes = contractsMod.GetTypes()
                .GroupBy(t => t.FullName, StringComparer.Ordinal)
                .ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);

            int typeRefsChecked = 0;
            foreach (var tr in bridgeMod.GetTypeReferences())
            {
                if (!TargetsContracts(tr)) continue;
                typeRefsChecked++;
                if (!contractsTypes.ContainsKey(tr.FullName))
                    gate.Fail($"Unresolved Contracts TypeReference in Bridge: {tr.FullName}");
            }

            int methodRefsChecked = 0;
            int fieldRefsChecked = 0;
            foreach (var mr in bridgeMod.GetMemberReferences())
            {
                var declElem = UnwrapType(mr.DeclaringType);
                if (!TargetsContracts(declElem)) continue;

                if (!contractsTypes.TryGetValue(declElem.FullName, out var targetType))
                {
                    gate.Fail($"Unresolved Contracts declaring type for member '{mr.FullName}'.");
                    continue;
                }

                if (mr is FieldReference fr)
                {
                    fieldRefsChecked++;
                    if (!ResolvesField(targetType, fr, contractsTypes))
                        gate.Fail($"Unresolved Contracts FieldReference in Bridge: {fr.FullName}");
                }
                else if (mr is MethodReference methRef)
                {
                    methodRefsChecked++;
                    if (!ResolvesMethod(targetType, methRef, contractsTypes))
                        gate.Fail($"Unresolved Contracts MethodReference in Bridge: {methRef.FullName}");
                }
            }

            if (typeRefsChecked == 0 || methodRefsChecked == 0)
                gate.Fail($"Unexpectedly empty Contracts surface referenced by Bridge (types={typeRefsChecked}, methods={methodRefsChecked}).");

            gate.Details["CecilTypeRefsChecked"] = typeRefsChecked;
            gate.Details["CecilMethodRefsChecked"] = methodRefsChecked;
            gate.Details["CecilFieldRefsChecked"] = fieldRefsChecked;
        }
        catch (Exception ex)
        {
            gate.Fail($"Cecil inspection of staged Bridge/Contracts failed: {ex.Message}");
        }
    }

    private static void CheckArenaReleaseConstant(ModuleDefinition mod, string label, string expectedVersion, bool required, GateResult gate)
    {
        var releaseType = mod.GetType("ArenaRelease");
        if (releaseType == null)
        {
            if (required) gate.Fail($"Missing ArenaRelease type in {label}.");
            return;
        }
        var currentField = releaseType.Fields.FirstOrDefault(f => f.Name == "Current" && f.IsLiteral);
        if (currentField?.Constant is not string actual)
        {
            gate.Fail($"Missing literal ArenaRelease.Current field in {label}.");
            return;
        }
        if (!string.Equals(actual, expectedVersion, StringComparison.Ordinal))
            gate.Fail($"ArenaRelease.Current mismatch in {label}: expected '{expectedVersion}', actual '{actual}'.");
    }

    private static bool TargetsContracts(TypeReference? tr)
    {
        while (tr != null)
        {
            if (tr is TypeSpecification spec)
            {
                tr = spec.ElementType;
                continue;
            }
            if (tr.Scope is AssemblyNameReference anr)
                return string.Equals(anr.Name, "HumankindArena.Contracts", StringComparison.Ordinal);
            if (tr.DeclaringType != null)
            {
                tr = tr.DeclaringType;
                continue;
            }
            return false;
        }
        return false;
    }

    private static TypeReference UnwrapType(TypeReference tr)
    {
        while (tr is TypeSpecification spec)
            tr = spec.ElementType;
        return tr;
    }

    private static string NormalizeTypeSig(TypeReference tr)
    {
        if (tr is GenericParameter gp)
            return (gp.Type == GenericParameterType.Method ? "!!" : "!") + gp.Position;
        if (tr is ByReferenceType br)
            return NormalizeTypeSig(br.ElementType) + "&";
        if (tr is ArrayType arr)
            return NormalizeTypeSig(arr.ElementType) + (arr.Rank == 1 ? "[]" : $"[{new string(',', arr.Rank - 1)}]");
        if (tr is GenericInstanceType git)
            return NormalizeTypeSig(git.ElementType) + "<" + string.Join(",", git.GenericArguments.Select(NormalizeTypeSig)) + ">";
        if (tr is OptionalModifierType opt)
            return NormalizeTypeSig(opt.ElementType);
        if (tr is RequiredModifierType req)
            return NormalizeTypeSig(req.ElementType);
        return tr.FullName;
    }

    private static bool ResolvesField(TypeDefinition start, FieldReference fr, Dictionary<string, TypeDefinition> contractsTypes)
    {
        string expectedSig = NormalizeTypeSig(fr.FieldType);
        TypeDefinition? cur = start;
        while (cur != null)
        {
            if (cur.Fields.Any(f => f.Name == fr.Name && NormalizeTypeSig(f.FieldType) == expectedSig))
                return true;
            cur = cur.BaseType != null && contractsTypes.TryGetValue(UnwrapType(cur.BaseType).FullName, out var next) ? next : null;
        }
        return false;
    }

    private static bool ResolvesMethod(TypeDefinition start, MethodReference mr, Dictionary<string, TypeDefinition> contractsTypes)
    {
        int genericArity = mr is GenericInstanceMethod gim ? gim.GenericArguments.Count : mr.GenericParameters.Count;
        string expectedRet = NormalizeTypeSig(mr.ReturnType);
        string[] expectedParams = mr.Parameters.Select(p => NormalizeTypeSig(p.ParameterType)).ToArray();

        TypeDefinition? cur = start;
        while (cur != null)
        {
            foreach (var m in cur.Methods)
            {
                if (m.Name != mr.Name || m.Parameters.Count != expectedParams.Length || m.GenericParameters.Count != genericArity)
                    continue;
                if (NormalizeTypeSig(m.ReturnType) != expectedRet)
                    continue;
                bool allMatch = true;
                for (int i = 0; i < expectedParams.Length; i++)
                {
                    if (NormalizeTypeSig(m.Parameters[i].ParameterType) != expectedParams[i])
                    {
                        allMatch = false;
                        break;
                    }
                }
                if (allMatch) return true;
            }
            cur = cur.BaseType != null && contractsTypes.TryGetValue(UnwrapType(cur.BaseType).FullName, out var next) ? next : null;
        }
        return false;
    }

    private static GateResult RunGate5BuildIdentity(VerifyOptions opts, JsonElement? manifestRoot, out BuildStamp? identity)
    {
        var gate = new GateResult
        {
            Name = "Gate5_BuildIdentity",
            Code = "BUILD_IDENTITY_MISMATCH",
            FailureExitCode = ExitBuildIdentityMismatch
        };
        identity = null;

        try
        {
            string hostDir = Path.Combine(opts.ProjectRoot, "src", "HumankindArena.Orchestrator", "bin", "Release", "net8.0");
            string bridgeDir = Path.Combine(opts.ProjectRoot, "src", "HumankindLLMBridge", "bin", "Release", "net472");
            string simPath = !string.IsNullOrWhiteSpace(opts.GameDir)
                ? Path.Combine(opts.GameDir, "Humankind_Data", "Managed", "Amplitude.Mercury.Firstpass.dll")
                : Assembly.GetExecutingAssembly().GetCustomAttributes<AssemblyMetadataAttribute>()
                    .Single(a => a.Key == "SimulationAssembly").Value!;

            string ReadMvid(string filePath, string label)
            {
                if (!File.Exists(filePath))
                    throw new FileNotFoundException($"Missing {label} assembly for BuildIdentity: {filePath}");
                using var mod = ModuleDefinition.ReadModule(filePath);
                if (mod.Mvid == Guid.Empty)
                    throw new InvalidDataException($"Empty MVID in {label}: {filePath}");
                return mod.Mvid.ToString("N");
            }

            string manualsDir = Path.Combine(opts.ProjectRoot, "manuals");
            if (!Directory.Exists(manualsDir))
                throw new DirectoryNotFoundException($"Missing manuals directory: {manualsDir}");

            var manuals = Directory.EnumerateFiles(manualsDir, "*.md")
                .OrderBy(Path.GetFileName, StringComparer.Ordinal)
                .Select(f => new { Name = Path.GetFileName(f), Hash = Sha256Upper(f) })
                .ToArray();
            if (manuals.Length == 0)
                throw new InvalidDataException("No manuals/*.md files found.");

            string manualsSha = Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(manuals)));

            identity = new BuildStamp(
                Bridge: ReadMvid(Path.Combine(bridgeDir, "HumankindLLMBridge.dll"), "Bridge"),
                Contracts: ReadMvid(Path.Combine(hostDir, "HumankindArena.Contracts.dll"), "Contracts"),
                Simulation: ReadMvid(simPath, "Simulation"),
                Host: ReadMvid(Path.Combine(hostDir, "HumankindArena.Orchestrator.dll"), "Host"),
                Client: ReadMvid(Path.Combine(hostDir, "HumankindArena.CliHost.dll"), "Client"),
                ManualsSha256: manualsSha);

            gate.Details["BuildIdentity"] = identity;
        }
        catch (Exception ex)
        {
            gate.Fail($"Failed to compute BuildIdentity: {ex.Message}");
            return gate;
        }

        if (manifestRoot.HasValue && manifestRoot.Value.ValueKind == JsonValueKind.Object &&
            manifestRoot.Value.TryGetProperty("BuildIdentity", out var biElem) &&
            biElem.ValueKind == JsonValueKind.Object)
        {
            void CheckField(string fieldName, string actualValue)
            {
                if (!TryGetStringProperty(biElem, fieldName, out string? expected) || string.IsNullOrWhiteSpace(expected))
                {
                    gate.Fail($"Manifest BuildIdentity is missing '{fieldName}'.");
                }
                else if (!string.Equals(actualValue, expected.Trim(), StringComparison.OrdinalIgnoreCase))
                {
                    gate.Fail($"BuildIdentity.{fieldName} mismatch: expected '{expected}', actual '{actualValue}'.");
                }
            }

            CheckField("Bridge", identity.Bridge);
            CheckField("Contracts", identity.Contracts);
            CheckField("Simulation", identity.Simulation);
            CheckField("Host", identity.Host);
            CheckField("Client", identity.Client);
            CheckField("ManualsSha256", identity.ManualsSha256);
        }

        return gate;
    }

    private static string? TryReadReleaseVersion(string projectRoot, out string? error)
    {
        error = null;
        string propsPath = Path.Combine(projectRoot, "Directory.Build.props");
        if (!File.Exists(propsPath))
        {
            error = $"Missing Directory.Build.props at {propsPath}";
            return null;
        }
        try
        {
            var doc = XDocument.Load(propsPath);
            string? val = doc.Descendants()
                .FirstOrDefault(e => string.Equals(e.Name.LocalName, "ArenaReleaseVersion", StringComparison.Ordinal))
                ?.Value?.Trim();
            if (string.IsNullOrWhiteSpace(val))
            {
                error = "ArenaReleaseVersion element missing or empty in Directory.Build.props.";
                return null;
            }
            return val;
        }
        catch (Exception ex)
        {
            error = $"Failed to parse Directory.Build.props: {ex.Message}";
            return null;
        }
    }

    private static List<(string Rel, string Full)> WalkSourceFiles(string projectRoot)
    {
        var files = new List<(string Rel, string Full)>();
        void Recurse(string dir, int depth)
        {
            foreach (string subDir in Directory.EnumerateDirectories(dir))
            {
                string name = Path.GetFileName(subDir);
                if (SkippedDirsAnyDepth.Contains(name)) continue;
                if (depth == 0 && (SkippedTopLevelDirs.Contains(name) ||
                    name.StartsWith("deploy_stage_", StringComparison.OrdinalIgnoreCase)))
                    continue;
                Recurse(subDir, depth + 1);
            }
            foreach (string file in Directory.EnumerateFiles(dir))
            {
                string rel = Path.GetRelativePath(projectRoot, file).Replace('\\', '/');
                files.Add((rel, file));
            }
        }
        if (Directory.Exists(projectRoot))
            Recurse(projectRoot, 0);
        files.Sort((a, b) => StringComparer.Ordinal.Compare(a.Rel, b.Rel));
        return files;
    }

    private static bool IsOperatorReceipt(string relPath)
    {
        const string prefix = "docs/cases/";
        return relPath.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) &&
            relPath.EndsWith(".operator.json", StringComparison.OrdinalIgnoreCase) &&
            relPath.IndexOf('/', prefix.Length) < 0;
    }

    private static bool IsActionStringAction(TypeSyntax? type)
    {
        if (type == null) return false;
        GenericNameSyntax? generic = type as GenericNameSyntax;
        if (generic == null && type is QualifiedNameSyntax qn)
        {
            if (qn.Left.ToString() != "System") return false;
            generic = qn.Right as GenericNameSyntax;
        }
        if (generic == null || generic.Identifier.ValueText != "Action" || generic.TypeArgumentList.Arguments.Count != 2)
            return false;

        string arg0 = generic.TypeArgumentList.Arguments[0].ToString().Trim();
        string arg1 = generic.TypeArgumentList.Arguments[1].ToString().Trim();
        return (arg0 == "string" || arg0 == "String" || arg0 == "System.String") &&
            (arg1 == "Action" || arg1 == "System.Action");
    }

    private static string? ExtractSimpleTypeName(ExpressionSyntax expr) => expr switch
    {
        IdentifierNameSyntax id => id.Identifier.ValueText,
        MemberAccessExpressionSyntax ma => ma.Name.Identifier.ValueText,
        _ => null
    };

    private static bool TryGetStringProperty(JsonElement obj, string name, out string? value)
    {
        value = null;
        if (obj.TryGetProperty(name, out var prop) && prop.ValueKind == JsonValueKind.String)
        {
            value = prop.GetString();
            return true;
        }
        return false;
    }

    private static bool TryGetStringPropertyIgnoreCase(JsonElement obj, string name, out string? value)
    {
        value = null;
        foreach (var prop in obj.EnumerateObject())
        {
            if (string.Equals(prop.Name, name, StringComparison.OrdinalIgnoreCase) &&
                prop.Value.ValueKind == JsonValueKind.String)
            {
                value = prop.Value.GetString();
                return true;
            }
        }
        return false;
    }

    private static bool TryGetIntProperty(JsonElement obj, string name, out int value)
    {
        value = 0;
        return obj.TryGetProperty(name, out var prop) && prop.ValueKind == JsonValueKind.Number && prop.TryGetInt32(out value);
    }

    private static bool TryGetStringArrayProperty(JsonElement obj, string name, out List<string> values)
    {
        values = new List<string>();
        if (!obj.TryGetProperty(name, out var prop) || prop.ValueKind != JsonValueKind.Array)
            return false;
        foreach (var item in prop.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.String) return false;
            values.Add(item.GetString()!);
        }
        return true;
    }

    private static string Sha256Lower(string filePath) =>
        Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(filePath))).ToLowerInvariant();

    private static string Sha256Upper(string filePath) =>
        Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(filePath)));

    private static bool IsExactUppercaseHex(string s)
    {
        for (int i = 0; i < s.Length; i++)
        {
            char c = s[i];
            if (!((c >= '0' && c <= '9') || (c >= 'A' && c <= 'F')))
                return false;
        }
        return s.Length > 0;
    }
}
