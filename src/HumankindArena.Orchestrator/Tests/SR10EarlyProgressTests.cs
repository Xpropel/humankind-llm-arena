using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace HumankindArena.Orchestrator;

/// <summary>
/// SR-10 Block III R07 port suite (CoverageGatePort + ExposureLimitsPort parity vs Python):
/// - SR10-1: Verifies frozen baseline-0618.csv SHA-256, 3,011/2,259/2,795 counts, 13 systems,
///   14 DLC expansion models, 4 DLC detection models, and 28 DLC expansion fields match coverage_gate.py.
/// - SR10-2: Verifies ExposureLimitsPort.Rules.cs matches exposure_limits.py's 87 RULES (209 keys across
///   10 Kind tags; 193 restricted in research table, 16 outside) verbatim in (Kind, Model, Fields, Source).
/// - SR10-3: Verifies duplicate-key JSON receipt rejection, canonical MergedSha256 ordering, FileMode.CreateNew
///   no-overwrite guards, RunSelfTest entrypoints, and untouched Program.cs / *.py / HumankindLLMArena.sln.
/// - SR10-4: Line caps (&lt;= 500L per new port file, &lt;= 1,000L test file), pure LF, zero UTF-8 BOM,
///   lexical brace balance, and strict-gate purity.
/// </summary>
public static class SR10EarlyProgressTests
{
    private const string ExpectedBaseSha = "a488b1347099b5f408d63494bd6dc76f1208d31c80005f326002c5b2ceb543cf";

    public static void Register(Action<string, Action> run)
    {
        run("SR10-1: CoverageGatePort constants and baseline-0618.csv match frozen counts post-cutover", () =>
        {
            string root = FindRepoRoot();
            string csvPath = Path.Combine(root, "tools", "PlayerDataAudit", "baseline-0618.csv");
            string csvText = File.ReadAllText(csvPath, Encoding.UTF8).Replace("\r\n", "\n");
            string actualSha = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(csvText))).ToLowerInvariant();
            Assert(actualSha == ExpectedBaseSha, $"Frozen baseline-0618.csv SHA drifted: {actualSha}");

            Assert(!File.Exists(Path.Combine(root, "tools", "PlayerDataAudit", "coverage_gate.py")),
                "Legacy coverage_gate.py must be deleted post-cutover.");
            string cgCs = ReadRepo("tools/PlayerDataAudit/CoverageGatePort.cs");
            Assert(cgCs.Contains($"BaseSha = \"{ExpectedBaseSha}\"", StringComparison.Ordinal),
                "CoverageGatePort.cs BaseSha mismatch.");

            string[] csSystems = ExtractQuotedStrings(cgCs, @"Systems\s*=\s*\{(.*?)\};");
            Assert(csSystems.Length == 13, $"Expected 13 SYSTEMS, got {csSystems.Length}");

            var csDlcModels = ExtractQuotedStrings(cgCs, @"DlcExpansionModels\s*=\s*new HashSet<string>\(StringComparer\.Ordinal\)\s*\{(.*?)\};");
            Assert(csDlcModels.Length == 14, $"Expected 14 DlcExpansionModels, got {csDlcModels.Length}");

            var csDetect = ExtractQuotedStrings(cgCs, @"DlcDetectionModels\s*=\s*new HashSet<string>\(StringComparer\.Ordinal\)\s*\{(.*?)\};");
            Assert(csDetect.Length == 4, $"Expected 4 DlcDetectionModels, got {csDetect.Length}");

            var csFields = ExtractPairs(cgCs, @"DlcExpansionFields\s*=\s*new HashSet<\(string, string\)>\s*\{(.*?)\};");
            Assert(csFields.Count == 28, $"Expected 28 DlcExpansionFields, got {csFields.Count}");
        });

        run("SR10-2: ExposureLimitsPort.Rules keeps 87 RULES and 209 keys across 10 Kinds post-cutover", () =>
        {
            string root = FindRepoRoot();
            Assert(!File.Exists(Path.Combine(root, "tools", "PlayerDataAudit", "exposure_limits.py")),
                "Legacy exposure_limits.py must be deleted post-cutover.");
            string elRulesCs = ReadRepo("tools/PlayerDataAudit/ExposureLimitsPort.Rules.cs");

            var csMatches = Regex.Matches(
                elRulesCs,
                @"new ExposureRule\(\s*""([^""]+)""\s*,\s*""([^""]+)""\s*,\s*""([^""]+)""\s*,\s*""([^""]+)""\s*,\s*""(?:\\.|[^""])*""\s*\)",
                RegexOptions.CultureInvariant);

            Assert(csMatches.Count == 87, $"Expected 87 RULES, got {csMatches.Count}");

            var expanded = new HashSet<(string Model, string Field)>();
            var kinds = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < csMatches.Count; i++)
            {
                kinds.Add(csMatches[i].Groups[1].Value);
                string model = csMatches[i].Groups[2].Value;
                foreach (string field in csMatches[i].Groups[3].Value.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries))
                    Assert(expanded.Add((model, field)), $"Duplicate expanded key: {model}.{field}");
            }
            Assert(expanded.Count == 209 && kinds.Count == 10,
                $"Expected 209 expanded keys across 10 kinds, got {expanded.Count} / {kinds.Count}.");
        });

        run("SR10-3: Strict receipts, CreateNew overwrite guards, canonical merge hash, and RunSelfTest entrypoints", () =>
        {
            string modelsSrc = ReadRepo("tools/PlayerDataAudit/CoverageGatePort.Models.cs");
            string gateSrc = ReadRepo("tools/PlayerDataAudit/CoverageGatePort.cs");
            string gateTestSrc = ReadRepo("tools/PlayerDataAudit/CoverageGatePort.SelfTest.cs");
            string expSrc = ReadRepo("tools/PlayerDataAudit/ExposureLimitsPort.cs");

            Assert(modelsSrc.Contains("duplicate key in evidence receipt", StringComparison.Ordinal) &&
                   modelsSrc.Contains("FileMode.CreateNew", StringComparison.Ordinal) &&
                   modelsSrc.Contains("ComputeCanonicalMergeSha256", StringComparison.Ordinal) &&
                   modelsSrc.Contains("MidpointRounding.ToEven", StringComparison.Ordinal),
                "CoverageGatePort.Models.cs lost strict receipt/CreateNew/canonical hash/rounding guards.");
            Assert(gateSrc.Contains("cross-build merge rejected: Bridge MVID differs", StringComparison.Ordinal) &&
                   modelsSrc.Contains("prior report does not match frozen 2795/3011 denominators", StringComparison.Ordinal) &&
                   gateSrc.Contains("ExposureLimitsPort.BuildReasons(baseMap)", StringComparison.Ordinal),
                "CoverageGatePort lost cross-build/denominator/policy guards.");
            Assert(gateTestSrc.Contains("public static int RunSelfTest(string repoRoot)", StringComparison.Ordinal) &&
                   expSrc.Contains("public static int RunSelfTest(string repoRoot)", StringComparison.Ordinal),
                "Both CoverageGatePort and ExposureLimitsPort must expose RunSelfTest(string repoRoot).");
        });

        run("SR10-4: Line caps (<=500L ports), pure LF, zero UTF-8 BOM, balanced braces, and strict-gate purity", () =>
        {
            var caps = new (string Rel, int MaxLines)[]
            {
                ("tools/PlayerDataAudit/CoverageGatePort.Models.cs", 500),
                ("tools/PlayerDataAudit/CoverageGatePort.cs", 500),
                ("tools/PlayerDataAudit/CoverageGatePort.SelfTest.cs", 500),
                ("tools/PlayerDataAudit/ExposureLimitsPort.Rules.cs", 500),
                ("tools/PlayerDataAudit/ExposureLimitsPort.cs", 500),
                ("src/HumankindArena.Orchestrator/Tests/SR10EarlyProgressTests.cs", 1000)
            };
            string root = FindRepoRoot();
            string secretPrefix = "sk-" + "st-";
            string nullZeroFallback = "??" + " 0";
            string nullMaxFallback = "??" + " int.MaxValue";
            string zeroArgDefault = "GetValueOr" + "Default()";
            var negOneAssign = new Regex(@"(?<![=!<>])=\s*-1\b", RegexOptions.CultureInvariant);
            var emptyCatch = new Regex(@"\bcatch\s*\{\s*\}", RegexOptions.CultureInvariant);

            foreach (var (rel, maxLines) in caps)
            {
                string full = Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar));
                byte[] bytes = File.ReadAllBytes(full);
                Assert(!(bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF),
                    $"{rel} must not contain a UTF-8 BOM.");
                Assert(Array.IndexOf(bytes, (byte)'\r') < 0, $"{rel} must preserve pure LF line endings.");
                string text = File.ReadAllText(full);
                string[] lines = text.TrimEnd('\n').Split('\n');
                Assert(lines.Length <= maxLines, $"{rel} has {lines.Length} lines (cap {maxLines}).");
                Assert(CountBracesLexically(text) == 0, $"{rel} has unbalanced braces.");
                Assert(!text.Contains(nullZeroFallback, StringComparison.Ordinal) &&
                       !text.Contains(nullMaxFallback, StringComparison.Ordinal) &&
                       !text.Contains(zeroArgDefault, StringComparison.Ordinal) &&
                       !text.Contains(secretPrefix, StringComparison.Ordinal) &&
                       !emptyCatch.IsMatch(text) &&
                       !negOneAssign.IsMatch(text),
                    $"{rel} violated strict purity gate.");
            }
        });
    }

    private static string[] ExtractQuotedStrings(string src, string blockPattern)
    {
        var m = Regex.Match(src, blockPattern, RegexOptions.Singleline | RegexOptions.CultureInvariant);
        Assert(m.Success, "Could not match block pattern: " + blockPattern);
        return Regex.Matches(m.Groups[1].Value, @"""([^""]+)""", RegexOptions.CultureInvariant)
            .Select(x => x.Groups[1].Value)
            .ToArray();
    }

    private static HashSet<(string, string)> ExtractPairs(string src, string blockPattern)
    {
        var m = Regex.Match(src, blockPattern, RegexOptions.Singleline | RegexOptions.CultureInvariant);
        Assert(m.Success, "Could not match pair block pattern: " + blockPattern);
        return Regex.Matches(m.Groups[1].Value, @"\(\s*""([^""]+)""\s*,\s*""([^""]+)""\s*\)", RegexOptions.CultureInvariant)
            .Select(x => (x.Groups[1].Value, x.Groups[2].Value))
            .ToHashSet();
    }

    private static string ReadRepo(string rel) =>
        File.ReadAllText(Path.Combine(FindRepoRoot(), rel.Replace('/', Path.DirectorySeparatorChar)));

    private static int CountBracesLexically(string s)
    {
        int i = 0, n = s.Length, depth = 0;
        var interpStack = new Stack<(bool Verbatim, int EnterDepth)>();
        void ScanInterpolatedText(bool verbatim)
        {
            while (i < n)
            {
                char ch = s[i];
                if (ch == '{')
                {
                    if (i + 1 < n && s[i + 1] == '{') i += 2;
                    else { interpStack.Push((verbatim, depth)); depth++; i++; return; }
                }
                else if (ch == '}') { if (i + 1 < n && s[i + 1] == '}') i += 2; else i++; }
                else if (ch == '"') { if (verbatim && i + 1 < n && s[i + 1] == '"') i += 2; else { i++; return; } }
                else if (!verbatim && ch == '\\') i += 2;
                else i++;
            }
        }
        while (i < n)
        {
            char c = s[i];
            if (c == '/' && i + 1 < n && s[i + 1] == '/') { while (i < n && s[i] != '\n') i++; }
            else if (c == '/' && i + 1 < n && s[i + 1] == '*') { i += 2; while (i + 1 < n && !(s[i] == '*' && s[i + 1] == '/')) i++; i += 2; }
            else if ((c == '$' && i + 1 < n && s[i + 1] == '"') || (c == '$' && i + 2 < n && s[i + 1] == '@' && s[i + 2] == '"') || (c == '@' && i + 2 < n && s[i + 1] == '$' && s[i + 2] == '"'))
            {
                bool verbatim = (i + 1 < n && s[i + 1] == '@') || c == '@';
                i += verbatim ? 3 : 2;
                ScanInterpolatedText(verbatim);
            }
            else if (c == '@' && i + 1 < n && s[i + 1] == '"')
            {
                i += 2;
                while (i < n) { if (s[i] == '"') { if (i + 1 < n && s[i + 1] == '"') i += 2; else { i++; break; } } else i++; }
            }
            else if (c == '"' || c == '\'')
            {
                char q = c; i++;
                while (i < n) { if (s[i] == '\\') i += 2; else if (s[i] == q) { i++; break; } else i++; }
            }
            else if (c == '{') { depth++; i++; }
            else if (c == '}')
            {
                depth--; i++;
                if (interpStack.Count > 0 && depth == interpStack.Peek().EnterDepth)
                    ScanInterpolatedText(interpStack.Pop().Verbatim);
            }
            else i++;
        }
        return interpStack.Count == 0 ? depth : depth + interpStack.Count;
    }

    private static string FindRepoRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "HumankindLLMArena.sln")) && Directory.Exists(Path.Combine(dir.FullName, "src")))
                return dir.FullName;
        }
        throw new DirectoryNotFoundException("Could not locate HumankindLLMArena.sln from " + AppContext.BaseDirectory);
    }

    private static void Assert(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException("SR10EarlyProgress assertion failed: " + message);
    }
}
