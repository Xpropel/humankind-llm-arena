using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;

public static class ReleaseIntegrityPortTests
{
    private static readonly HashSet<string> SkipAnyDepth = new(StringComparer.OrdinalIgnoreCase)
    {
        "bin", "obj", "__pycache__", ".git", ".vs", "node_modules"
    };

    private static readonly HashSet<string> SkipTopLevel = new(StringComparer.OrdinalIgnoreCase)
    {
        "logs", "backups"
    };

    internal static readonly string[] ReleaseBinFiles =
    {
        "src/HumankindArena.Contracts/bin/Release/netstandard2.0/HumankindArena.Contracts.dll",
        "src/HumankindArena.Contracts/bin/Release/netstandard2.0/HumankindArena.Contracts.pdb",
        "src/HumankindLLMBridge/bin/Release/net472/HumankindLLMBridge.dll",
        "src/HumankindLLMBridge/bin/Release/net472/HumankindLLMBridge.pdb",
        "src/HumankindLLMBridge/bin/Release/net472/HumankindArena.Contracts.dll",
        "src/HumankindArena.CliHost/bin/Release/net8.0/HumankindArena.CliHost.dll",
        "src/HumankindArena.CliHost/bin/Release/net8.0/HumankindArena.CliHost.pdb",
        "src/HumankindArena.CliHost/bin/Release/net8.0/HumankindArena.Contracts.dll",
        "src/HumankindArena.Orchestrator/bin/Release/net8.0/HumankindArena.Orchestrator.dll",
        "src/HumankindArena.Orchestrator/bin/Release/net8.0/HumankindArena.Orchestrator.pdb",
        "src/HumankindArena.Orchestrator/bin/Release/net8.0/HumankindArena.Contracts.dll",
        "src/HumankindArena.Orchestrator/bin/Release/net8.0/HumankindArena.CliHost.dll",
        "src/HumankindArena.OverlayHud/bin/Release/net8.0-windows/HumankindArena.OverlayHud.dll",
        "src/HumankindArena.OverlayHud/bin/Release/net8.0-windows/HumankindArena.OverlayHud.pdb",
        "src/HumankindArena.OverlayHud/bin/Release/net8.0-windows/HumankindArena.Contracts.dll",
        "src/HumankindArena.WebDashboard/bin/Release/net8.0/HumankindArena.WebDashboard.dll",
        "src/HumankindArena.WebDashboard/bin/Release/net8.0/HumankindArena.WebDashboard.pdb"
    };

    private static string ReadReleaseVersion(string root)
    {
        var doc = XDocument.Load(Path.Combine(root, "Directory.Build.props"));
        foreach (var el in doc.Descendants())
        {
            if (el.Name.LocalName == "ArenaReleaseVersion" && !string.IsNullOrWhiteSpace(el.Value))
                return el.Value.Trim();
        }
        throw new InvalidDataException("ArenaReleaseVersion not found in Directory.Build.props");
    }

    private static string? ResolveDefaultGameDir()
    {
        foreach (string key in new[] { "HUMANKIND_INSTALL_DIR", "HUMANKIND_GAME_DIR" })
        {
            string? val = Environment.GetEnvironmentVariable(key);
            if (!string.IsNullOrWhiteSpace(val) && Directory.Exists(val)) return val;
        }
        const string fallback = @".local\HUMANKIND";
        return Directory.Exists(fallback) ? fallback : null;
    }

    private static string Sha256Upper(string path) =>
        Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path)));

    private static Dictionary<string, JsonElement> ReadGateMap(string reportPath)
    {
        using var doc = JsonDocument.Parse(File.ReadAllText(reportPath, Encoding.UTF8));
        var map = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
        foreach (var g in doc.RootElement.GetProperty("Gates").EnumerateArray())
        {
            string code = g.GetProperty("Code").GetString() ?? string.Empty;
            map[code] = g.Clone();
        }
        return map;
    }

    private static void CopyDirectory(string src, string dst)
    {
        Directory.CreateDirectory(dst);
        foreach (string dir in Directory.EnumerateDirectories(src))
            CopyDirectory(dir, Path.Combine(dst, Path.GetFileName(dir)));
        foreach (string file in Directory.EnumerateFiles(src))
            File.Copy(file, Path.Combine(dst, Path.GetFileName(file)), overwrite: true);
    }

    private static void CopyIsolatedProject(string srcRoot, string dstRoot, string version)
    {
        string stageName = "deploy_stage_v" + version;
        void Walk(string curSrc, string curDst, bool isTop)
        {
            Directory.CreateDirectory(curDst);
            foreach (string file in Directory.EnumerateFiles(curSrc))
                File.Copy(file, Path.Combine(curDst, Path.GetFileName(file)), overwrite: true);
            foreach (string dir in Directory.EnumerateDirectories(curSrc))
            {
                string name = Path.GetFileName(dir);
                if (SkipAnyDepth.Contains(name)) continue;
                if (isTop && (SkipTopLevel.Contains(name) || name.StartsWith("deploy_stage_", StringComparison.OrdinalIgnoreCase)))
                    continue;
                Walk(dir, Path.Combine(curDst, name), false);
            }
        }
        Walk(srcRoot, dstRoot, true);
        CopyDirectory(Path.Combine(srcRoot, stageName), Path.Combine(dstRoot, stageName));
        foreach (string rel in ReleaseBinFiles)
        {
            string s = Path.Combine(srcRoot, rel.Replace('/', Path.DirectorySeparatorChar));
            string d = Path.Combine(dstRoot, rel.Replace('/', Path.DirectorySeparatorChar));
            Directory.CreateDirectory(Path.GetDirectoryName(d)!);
            File.Copy(s, d, overwrite: true);
        }
    }

    private static void Check(bool ok, string message)
    {
        if (!ok) throw new InvalidOperationException("ReleaseIntegrityPortTests failed: " + message);
    }

    public static int RunSelfTest(string repoRoot)
    {
        string version = ReadReleaseVersion(repoRoot);
        Check(Regex.IsMatch(version, @"^[0-9]+\.[0-9]+\.[0-9]+$"), "Invalid ArenaReleaseVersion: " + version);
        string stageDir = Path.Combine(repoRoot, "deploy_stage_v" + version);
        if (!Directory.Exists(stageDir) || ReleaseBinFiles.Any(rel => !File.Exists(Path.Combine(repoRoot, rel.Replace('/', Path.DirectorySeparatorChar)))))
        {
            Console.WriteLine("[SKIP] ReleaseIntegrityPortTests: compiled Release artifacts or stage directory missing.");
            return 0;
        }

        string? gameDir = ResolveDefaultGameDir();
        string tmp = Path.Combine(Path.GetTempPath(), "ri_port_selftest_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tmp);
        string baseCopy = Path.Combine(tmp, "base_proj");
        string baseManifest = Path.Combine(tmp, "base_manifest");
        string unitLog = Path.Combine(tmp, "unit.log");
        int passed = 0;

        (string Proj, string Mdir, string Report) CloneCase(string label)
        {
            string p = Path.Combine(tmp, label + "_proj");
            string m = Path.Combine(tmp, label + "_manifest");
            string r = Path.Combine(tmp, label + "_report.json");
            CopyDirectory(baseCopy, p);
            CopyDirectory(baseManifest, m);
            return (p, m, r);
        }

        try
        {
            CopyIsolatedProject(repoRoot, baseCopy, version);
            File.WriteAllText(unitLog, "  [PASS] SampleCase-A\n  [PASS] SampleCase-B\n=== UNIT TEST SUMMARY: 2 PASSED, 0 FAILED ===\n", new UTF8Encoding(false));
            var genArgs = new List<string> { baseCopy, "--generate-release-manifest", "--output-dir", baseManifest, "--revision", "SR11-test", "--unit-log", unitLog };
            if (gameDir != null) { genArgs.Add("--game-dir"); genArgs.Add(gameDir); }
            Check(ReleaseIntegrity.GenerateCli(genArgs.ToArray()) == ReleaseIntegrity.ExitOk, "baseline manifest generation");
            Check(File.Exists(Path.Combine(baseManifest, "source.sha256.json")) && File.Exists(Path.Combine(baseManifest, "release-integrity.json")), "manifest outputs");

            // Case 1: clean verify + dropped unit.log PASS -> exit 12.
            string rOk = Path.Combine(tmp, "ok_report.json");
            var verArgs = new List<string> { baseCopy, "--verify-release", "--manifest", Path.Combine(baseManifest, "release-integrity.json"), "--unit-log", unitLog, "--out", rOk };
            if (gameDir != null) { verArgs.Add("--game-dir"); verArgs.Add(gameDir); }
            Check(ReleaseIntegrity.VerifyCli(verArgs.ToArray()) == ReleaseIntegrity.ExitOk, "clean verify");
            string badLog = Path.Combine(tmp, "unit_bad.log");
            File.WriteAllText(badLog, "  [PASS] SampleCase-A\n", new UTF8Encoding(false));
            var badVer = verArgs.Select(a => a == unitLog ? badLog : a).ToArray();
            Check(ReleaseIntegrity.VerifyCli(badVer) == ReleaseIntegrity.ExitTestRegistrationMismatch, "dropped PASS -> exit 12");
            passed++;

            // Case 2: Fault 1 — missing / stale edited source file (exit 11 / 13).
            var f1 = CloneCase("f1");
            string srcFile = Path.Combine(f1.Proj, "src", "HumankindLLMBridge", "BridgeHttpServer.PlacementScope.cs");
            byte[] origSrc = File.ReadAllBytes(srcFile);
            File.Delete(srcFile);
            Check(ReleaseIntegrity.VerifyCli(new[] { f1.Proj, "--verify-release", "--manifest", Path.Combine(f1.Mdir, "release-integrity.json"), "--out", f1.Report }) == ReleaseIntegrity.ExitSourceMismatch, "F1 missing w/ manifest -> 11");
            var g1 = ReadGateMap(f1.Report);
            Check(g1["SOURCE_MISMATCH"].GetProperty("Status").GetString() == "FAIL" && g1["MODULE_OR_STALE_MISMATCH"].GetProperty("Status").GetString() == "FAIL", "F1 gate flags");
            Check(ReleaseIntegrity.VerifyCli(new[] { f1.Proj, "--verify-release", "--out", f1.Report }) == ReleaseIntegrity.ExitModuleOrStaleMismatch, "F1 missing structural -> 13");
            File.WriteAllBytes(srcFile, origSrc.Concat(Encoding.UTF8.GetBytes("\n// stale-edit\n")).ToArray());
            Check(ReleaseIntegrity.VerifyCli(new[] { f1.Proj, "--verify-release", "--out", f1.Report }) == ReleaseIntegrity.ExitModuleOrStaleMismatch, "F1 stale edit -> 13");
            passed++;

            // Case 3: Fault 2 — commented / removed test registration (exit 12).
            var f2 = CloneCase("f2");
            string archPath = Path.Combine(f2.Proj, "src", "HumankindArena.Orchestrator", "Tests", "ArchitectureUnitTests.cs");
            string testPath = Path.Combine(f2.Proj, "src", "HumankindArena.Orchestrator", "Tests", "Round17ReleaseAndPlacement20Tests.cs");
            string archText = File.ReadAllText(archPath, Encoding.UTF8);
            const string regLine = "Round17ReleaseAndPlacement20Tests.Register(Run, Assert);";
            Check(archText.Contains(regLine, StringComparison.Ordinal), "regLine present");
            File.WriteAllText(archPath, archText.Replace(regLine, "// " + regLine), new UTF8Encoding(false));
            Check(ReleaseIntegrity.VerifyCli(new[] { f2.Proj, "--verify-release", "--out", f2.Report }) == ReleaseIntegrity.ExitTestRegistrationMismatch, "F2 commented reg -> 12");
            Check(ReadGateMap(f2.Report)["TEST_REGISTRATION_MISMATCH"].GetProperty("Status").GetString() == "FAIL", "F2 Gate 2 fail");
            File.WriteAllText(archPath, archText.Replace(regLine, string.Empty), new UTF8Encoding(false));
            File.Delete(testPath);
            using (var mDoc = JsonDocument.Parse(File.ReadAllText(Path.Combine(f2.Mdir, "release-integrity.json"), Encoding.UTF8)))
            {
                string testsOnly = Path.Combine(tmp, "tests_only_manifest.json");
                var slim = new Dictionary<string, object> { ["Version"] = mDoc.RootElement.GetProperty("Version").Clone(), ["Tests"] = mDoc.RootElement.GetProperty("Tests").Clone() };
                File.WriteAllText(testsOnly, JsonSerializer.Serialize(slim, new JsonSerializerOptions { WriteIndented = true }), new UTF8Encoding(false));
                Check(ReleaseIntegrity.VerifyCli(new[] { f2.Proj, "--verify-release", "--manifest", testsOnly, "--out", f2.Report }) == ReleaseIntegrity.ExitTestRegistrationMismatch, "F2 deleted w/ tests-only manifest -> 12");
            }
            passed++;

            // Case 4: Fault 3 — Contracts vs stage & SHA256SUMS mismatch (exit 13/14 and exact 14).
            var f3 = CloneCase("f3");
            string stDir = Path.Combine(f3.Proj, "deploy_stage_v" + version);
            string stContracts = Path.Combine(stDir, "HumankindArena.Contracts.dll");
            string stBridge = Path.Combine(stDir, "HumankindLLMBridge.dll");
            string sumsPath = Path.Combine(stDir, "SHA256SUMS.txt");
            string donor = Path.Combine(f3.Proj, "src", "HumankindArena.WebDashboard", "bin", "Release", "net8.0", "HumankindArena.WebDashboard.dll");
            byte[] origContracts = File.ReadAllBytes(stContracts);
            string origSums = File.ReadAllText(sumsPath, Encoding.UTF8);
            File.Copy(donor, stContracts, overwrite: true);
            int rcA = ReleaseIntegrity.VerifyCli(new[] { f3.Proj, "--verify-release", "--out", f3.Report });
            Check(rcA == 13 || rcA == 14, "F3a exit 13/14");
            var g3a = ReadGateMap(f3.Report);
            Check(g3a["MODULE_OR_STALE_MISMATCH"].GetProperty("Status").GetString() == "FAIL" && g3a["STAGE_OR_CONTRACTS_MISMATCH"].GetProperty("Status").GetString() == "FAIL", "F3a gates");
            File.WriteAllText(sumsPath, $"{Sha256Upper(stContracts)}  HumankindArena.Contracts.dll\n{Sha256Upper(stBridge)}  HumankindLLMBridge.dll\n", new UTF8Encoding(false));
            int rcB = ReleaseIntegrity.VerifyCli(new[] { f3.Proj, "--verify-release", "--out", f3.Report });
            Check(rcB == 13 || rcB == 14, "F3b exit 13/14");
            string g4Errs = string.Join("\n", ReadGateMap(f3.Report)["STAGE_OR_CONTRACTS_MISMATCH"].GetProperty("Errors").EnumerateArray().Select(e => e.GetString()));
            Check(g4Errs.Contains("Orchestrator", StringComparison.Ordinal) && (g4Errs.Contains("Unresolved Contracts", StringComparison.Ordinal) || g4Errs.Contains("ArenaRelease", StringComparison.Ordinal)), "F3b Cecil error");
            File.WriteAllBytes(stContracts, origContracts);
            File.WriteAllText(sumsPath, origSums.ToLowerInvariant(), new UTF8Encoding(false));
            Check(ReleaseIntegrity.VerifyCli(new[] { f3.Proj, "--verify-release", "--out", f3.Report }) == ReleaseIntegrity.ExitStageOrContractsMismatch, "F3c lowercase SHA256SUMS -> 14");
            var g3c = ReadGateMap(f3.Report);
            Check(g3c["MODULE_OR_STALE_MISMATCH"].GetProperty("Status").GetString() == "PASS" && g3c["STAGE_OR_CONTRACTS_MISMATCH"].GetProperty("Status").GetString() == "FAIL", "F3c gate split");
            passed++;

            // Case 5: Fault 5 — BuildIdentity mismatch (exit 15) + fail-closed GenerateCli (exit 12).
            var f5 = CloneCase("f5");
            string manPath = Path.Combine(f5.Mdir, "release-integrity.json");
            var manObj = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(manPath, Encoding.UTF8))!.AsObject();
            manObj["BuildIdentity"]!.AsObject()["ManualsSha256"] = new string('0', 64);
            File.WriteAllText(manPath, manObj.ToJsonString(new JsonSerializerOptions { WriteIndented = true }), new UTF8Encoding(false));
            Check(ReleaseIntegrity.VerifyCli(new[] { f5.Proj, "--verify-release", "--manifest", manPath, "--out", f5.Report }) == ReleaseIntegrity.ExitBuildIdentityMismatch, "F5 BuildIdentity -> 15");
            Check(ReadGateMap(f5.Report)["BUILD_IDENTITY_MISMATCH"].GetProperty("Status").GetString() == "FAIL", "F5 Gate 5 fail");
            string f5Arch = Path.Combine(f5.Proj, "src", "HumankindArena.Orchestrator", "Tests", "ArchitectureUnitTests.cs");
            File.WriteAllText(f5Arch, File.ReadAllText(f5Arch, Encoding.UTF8).Replace(regLine, string.Empty), new UTF8Encoding(false));
            string blockedOut = Path.Combine(tmp, "blocked_manifest");
            Check(ReleaseIntegrity.GenerateCli(new[] { f5.Proj, "--generate-release-manifest", "--output-dir", blockedOut, "--revision", "SR11-blocked" }) == ReleaseIntegrity.ExitTestRegistrationMismatch, "F5 blocked generate -> 12");
            Check(!File.Exists(Path.Combine(blockedOut, "release-integrity.json")) && !File.Exists(Path.Combine(blockedOut, "source.sha256.json")), "F5 no partial manifest written");
            passed++;

            // Case 6: D17 3-pointer LATEST.json validation (ApprovedResearchVersion must be null when FormalResearchGate=false).
            Check(ValidateLatestPointers("{\"InstalledVersion\":\"v0.6.20-SR20\",\"ValidatedVersion\":\"v0.6.20-SR20\",\"ApprovedResearchVersion\":null,\"FormalResearchGate\":false}", out _), "D17 valid 3-pointer unapproved");
            Check(!ValidateLatestPointers("{\"InstalledVersion\":\"v0.6.20-SR20\",\"ValidatedVersion\":\"v0.6.20-SR20\",\"ApprovedResearchVersion\":\"v0.6.20-SR20\",\"FormalResearchGate\":false}", out _), "D17 rejects ApprovedResearchVersion when gate=false");
            Check(!ValidateLatestPointers("{\"ValidatedVersion\":\"v0.6.20-SR20\",\"FormalResearchGate\":false}", out _), "D17 requires InstalledVersion");
            Check(ValidateLatestPointers("{\"InstalledVersion\":\"v0.6.20-SR20\",\"ValidatedVersion\":\"v0.6.20-SR20\",\"ApprovedResearchVersion\":\"v0.6.20-SR20\",\"FormalResearchGate\":true}", out _), "D17 allows ApprovedResearchVersion when gate=true");
            passed++;

            Console.WriteLine($"[PASS] ReleaseIntegrityPortTests self-test: {passed} groups passed");
            return 0;
        }
        finally
        {
            if (Directory.Exists(tmp)) Directory.Delete(tmp, true);
        }
    }

    public static bool ValidateLatestPointers(string json, out string error)
    {
        error = string.Empty;
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object) { error = "LATEST.json root must be object"; return false; }
            if (!root.TryGetProperty("InstalledVersion", out var inst) || inst.ValueKind != JsonValueKind.String || string.IsNullOrWhiteSpace(inst.GetString()))
            { error = "Missing InstalledVersion"; return false; }
            if (!root.TryGetProperty("ValidatedVersion", out var val) || val.ValueKind != JsonValueKind.String || string.IsNullOrWhiteSpace(val.GetString()))
            { error = "Missing ValidatedVersion"; return false; }
            if (!root.TryGetProperty("FormalResearchGate", out var gate) || (gate.ValueKind != JsonValueKind.True && gate.ValueKind != JsonValueKind.False))
            { error = "Missing boolean FormalResearchGate"; return false; }
            bool gateOpen = gate.GetBoolean();
            bool hasApproved = root.TryGetProperty("ApprovedResearchVersion", out var app) && app.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(app.GetString());
            if (!gateOpen && hasApproved)
            { error = "ApprovedResearchVersion must be null when FormalResearchGate is false"; return false; }
            return true;
        }
        catch (JsonException ex) { error = ex.Message; return false; }
    }
}
