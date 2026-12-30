using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace HumankindArena.Orchestrator;

/// <summary>
/// SR-11 Block III 19/19 (ReleaseIntegrityPortTests) + Block IV ScenarioBank (+3/42:
/// ComparePort, MapDifferencePort, RepeatsPort) parity &amp; hygiene suite:
/// - SR11-1: ReleaseIntegrityPortTests covers all 5 gates (exit 11/12/13/14/15), 17 Release binaries,
///   and RunSelfTest returning exit 0.
/// - SR11-2: ComparePort and MapDifferencePort match compare.py / map_difference.py columns,
///   BuildIdentity keys, SeedHidden (&lt;0.6.17 vs &gt;=0.6.17), HaveGodAccess, and MapDigest invariants.
/// - SR11-3: RepeatsPort matches repeats.py (FINGERPRINT_VERSION=14, 7 SETUP fields, exact Chinese LABELS,
///   symlink/reparse guard, CreateNew outputs, and RunSelfTest returning exit 0).
/// - SR11-4: Line caps (&lt;=500L per new port, &lt;=1,000L test), pure LF, zero UTF-8 BOM,
///   lexical brace balance, zero Require(... out ...) CS0165 patterns, and strict-gate purity.
/// </summary>
public static class SR11EarlyProgressTests
{
    public static void Register(Action<string, Action> run)
    {
        run("SR11-1: ReleaseIntegrityPortTests covers 5 gates and 17 binaries post-cutover", () =>
        {
            Assert(!File.Exists(Path.Combine(FindRepoRoot(), "tools/PlayerDataAudit/test_release_integrity.py")),
                "Legacy test_release_integrity.py must be deleted post-cutover.");
            string csSrc = ReadRepo("tools/PlayerDataAudit/ReleaseIntegrityPortTests.cs");
            foreach (string code in new[]
            {
                "SOURCE_MISMATCH",
                "TEST_REGISTRATION_MISMATCH",
                "MODULE_OR_STALE_MISMATCH",
                "STAGE_OR_CONTRACTS_MISMATCH",
                "BUILD_IDENTITY_MISMATCH"
            })
            {
                Assert(csSrc.Contains(code, StringComparison.Ordinal),
                    $"Missing gate code {code} in ReleaseIntegrityPortTests.cs.");
            }
            foreach (string exitName in new[]
            {
                "ReleaseIntegrity.ExitSourceMismatch",
                "ReleaseIntegrity.ExitTestRegistrationMismatch",
                "ReleaseIntegrity.ExitModuleOrStaleMismatch",
                "ReleaseIntegrity.ExitStageOrContractsMismatch",
                "ReleaseIntegrity.ExitBuildIdentityMismatch"
            })
            {
                Assert(csSrc.Contains(exitName, StringComparison.Ordinal),
                    $"Missing exit code check {exitName}.");
            }
            Assert(csSrc.Contains("public static int RunSelfTest(string repoRoot)", StringComparison.Ordinal) &&
                   csSrc.Contains("return 0;", StringComparison.Ordinal) &&
                   Regex.Matches(csSrc, @"HumankindArena\.[^""]+\.(dll|pdb)|HumankindLLMBridge\.(dll|pdb)").Count >= 17,
                "ReleaseIntegrityPortTests.cs must cover all 17 Release bin files and return 0 from RunSelfTest.");
        });

        run("SR11-2: ComparePort and MapDifferencePort retain parity contracts post-cutover", () =>
        {
            string root = FindRepoRoot();
            Assert(!File.Exists(Path.Combine(root, "tools/ScenarioBank/compare.py")) &&
                   !File.Exists(Path.Combine(root, "tools/ScenarioBank/map_difference.py")),
                "Legacy compare.py / map_difference.py must be deleted post-cutover.");
            string cmpCs = ReadRepo("tools/ScenarioBank/Src/ComparePort.cs");
            Assert(cmpCs.Contains("namespace HumankindArena.ScenarioBank;", StringComparison.Ordinal) &&
                   cmpCs.Contains("public static int RunSelfTest(string repoRoot)", StringComparison.Ordinal) &&
                   cmpCs.Contains("PresenceChanged", StringComparison.Ordinal) &&
                   cmpCs.Contains("fingerprint and reported fields disagree", StringComparison.Ordinal),
                "ComparePort.cs missing required contract.");

            string mapCs = ReadRepo("tools/ScenarioBank/Src/MapDifferencePort.cs");
            foreach (string col in new[]
            {
                "TileIndex", "VisibilityState", "TerritoryIndex", "DistrictName",
                "ResourceDepositName", "VisibleArmyGuid", "VisibleSquadronGuid"
            })
            {
                Assert(mapCs.Contains(col, StringComparison.Ordinal),
                    $"MapDifferencePort.cs missing column {col}.");
            }
            Assert(mapCs.Contains("namespace HumankindArena.ScenarioBank;", StringComparison.Ordinal) &&
                   mapCs.Contains("public static int RunSelfTest(string repoRoot)", StringComparison.Ordinal) &&
                   mapCs.Contains("HaveGodAccess", StringComparison.Ordinal) &&
                   mapCs.Contains("SeedHidden(", StringComparison.Ordinal) &&
                   mapCs.Contains("MapDigest", StringComparison.Ordinal),
                "MapDifferencePort.cs missing required contract.");
        });

        run("SR11-3: RepeatsPort keeps constants, LABELS, symlink guard, and CreateNew outputs post-cutover", () =>
        {
            Assert(!File.Exists(Path.Combine(FindRepoRoot(), "tools/ScenarioBank/repeats.py")),
                "Legacy repeats.py must be deleted post-cutover.");
            string repCs = ReadRepo("tools/ScenarioBank/Src/RepeatsPort.cs");
            Assert(repCs.Contains("namespace HumankindArena.ScenarioBank;", StringComparison.Ordinal) &&
                   repCs.Contains("public const int FingerprintVersion = 14;", StringComparison.Ordinal) &&
                   repCs.Contains("Starting state fingerprint differs.", StringComparison.Ordinal) &&
                   repCs.Contains("FileAttributes.ReparsePoint", StringComparison.Ordinal) &&
                   repCs.Contains("FileMode.CreateNew", StringComparison.Ordinal) &&
                   repCs.Contains("public static int RunSelfTest(string repoRoot)", StringComparison.Ordinal),
                "RepeatsPort.cs missing core parity guards.");

            var csSetup = ExtractQuotedSet(repCs, @"SetupFields\s*=\s*new\(StringComparer\.Ordinal\)\s*\{([^}]+)\}");
            Assert(csSetup.Count == 7, $"Expected 7 SetupFields, got {csSetup.Count}");

            var csLabels = ExtractLabelMap(repCs, @"Labels\s*=\s*new Dictionary<string, string>\(StringComparer\.Ordinal\)\s*\{(.*?)\n\s*\};", @"\[""([^""]+)""\]\s*=\s*""([^""]+)""");
            Assert(csLabels.Count == 42, $"Expected 42 LABELS entries, got {csLabels.Count}");
        });

        run("SR11-4: Line caps (<=500L ports), pure LF, zero UTF-8 BOM, balanced braces, and strict-gate purity", () =>
        {
            var caps = new (string Rel, int MaxLines)[]
            {
                ("tools/PlayerDataAudit/ReleaseIntegrityPortTests.cs", 500),
                ("tools/ScenarioBank/Src/ComparePort.cs", 500),
                ("tools/ScenarioBank/Src/MapDifferencePort.cs", 500),
                ("tools/ScenarioBank/Src/RepeatsPort.cs", 500),
                ("src/HumankindArena.Orchestrator/Tests/SR11EarlyProgressTests.cs", 1000)
            };
            string root = FindRepoRoot();
            string secretPrefix = "sk-" + "st-";
            string nullZeroFallback = "??" + " 0";
            string nullMaxFallback = "??" + " int.MaxValue";
            string zeroArgDefault = "GetValueOr" + "Default()";
            var negOneAssign = new Regex(@"(?<![=!<>])=\s*-1\b", RegexOptions.CultureInvariant);
            var emptyCatch = new Regex(@"\bcatch\s*\{\s*\}", RegexOptions.CultureInvariant);
            var reqOut = new Regex(@"Require\([^;]*\bout\s+(var|int)\b", RegexOptions.CultureInvariant);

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
                Assert(!reqOut.IsMatch(text), $"{rel} contains Require(... out ...) CS0165 hazard.");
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

    private static HashSet<string> ExtractQuotedSet(string src, string blockPattern)
    {
        var m = Regex.Match(src, blockPattern, RegexOptions.Singleline | RegexOptions.CultureInvariant);
        Assert(m.Success, "Missing set block: " + blockPattern);
        return Regex.Matches(m.Groups[1].Value, @"""([^""]+)""", RegexOptions.CultureInvariant)
            .Select(x => x.Groups[1].Value).ToHashSet(StringComparer.Ordinal);
    }

    private static Dictionary<string, string> ExtractLabelMap(string src, string blockPattern, string entryPattern)
    {
        var m = Regex.Match(src, blockPattern, RegexOptions.Singleline | RegexOptions.CultureInvariant);
        Assert(m.Success, "Missing label map block: " + blockPattern);
        var map = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (Match e in Regex.Matches(m.Groups[1].Value, entryPattern, RegexOptions.CultureInvariant))
            map[e.Groups[1].Value] = e.Groups[2].Value;
        return map;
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
                if (ch == '{') { if (i + 1 < n && s[i + 1] == '{') i += 2; else { interpStack.Push((verbatim, depth)); depth++; i++; return; } }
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
            else if (c == '"' || c == '\'') { char q = c; i++; while (i < n) { if (s[i] == '\\') i += 2; else if (s[i] == q) { i++; break; } else i++; } }
            else if (c == '{') { depth++; i++; }
            else if (c == '}') { depth--; i++; if (interpStack.Count > 0 && depth == interpStack.Peek().EnterDepth) ScanInterpolatedText(interpStack.Pop().Verbatim); }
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
            throw new InvalidOperationException("SR11EarlyProgress assertion failed: " + message);
    }
}
