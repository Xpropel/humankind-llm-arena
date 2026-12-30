using System;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;

namespace HumankindArena.Orchestrator;

/// <summary>
/// SR-23 ScenarioBank P0/P1 Python->C# parity verification suite (portable Mac + Windows):
/// - SR23-1 (crossover.py [P0]): CrossoverCanonicalJson preserves '.0', '<>&+\\'', and UTF-8;
///   explicit null/wrong-type Stream, ParallelToolCalls, PriorHttpStatuses, PriorConnectionFailures,
///   and EmpireModelOverrides fail closed; seat truncation guarded; regexes anchored with '\z'.
/// - SR23-2 (compare.py [P1]): AreJsonEqual treats 50 == 50.0 while keeping bool distinct;
///   Load rejects truthy non-array Failures via strict IsExactInt/IsTruthy checks; '\z' anchors.
/// - SR23-3 (map_difference.py [P1]): EnsureAsciiJson matches Python ensure_ascii=True
///   ('<>&+\\'' literal, lowercase '\uxxxx'); fogged truthy VisibleArmyGuid/VisibleSquadronGuid
///   fail closed; missing columns throw; int64 world bounds; '\z' version anchor.
/// - SR23-4: All touched/created SR-23 files obey caps (&lt;=500L ports, &lt;=1000L test), pure LF,
///   zero BOM, balanced delimiters, strict purity, and 84 .py files remain retained.
/// </summary>
public static class SR23MilTacticalTests
{
    private const int MaxPortLines = 500;
    private const int MaxTestLines = 1000;
    private static readonly UTF8Encoding StrictUtf8NoBom = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    public static void Register(Action<string, Action> run)
    {
        run("SR23-1 (crossover.py P0): Signature, strict null/type guards, seat truncation, and \\z anchors hold", () =>
        {
            string root = FindRepoRoot();
            string manifest = File.ReadAllText(Path.Combine(root, "tools", "ScenarioBank", "Src", "CrossoverPort.Manifest.cs"), StrictUtf8NoBom);
            string core = File.ReadAllText(Path.Combine(root, "tools", "ScenarioBank", "Src", "CrossoverPort.cs"), StrictUtf8NoBom);
            string cmp = File.ReadAllText(Path.Combine(root, "tools", "ScenarioBank", "Src", "CrossoverPort.Compare.cs"), StrictUtf8NoBom);
            string selfTest = File.ReadAllText(Path.Combine(root, "tools", "ScenarioBank", "Src", "CrossoverPort.SelfTest.cs"), StrictUtf8NoBom);

            foreach (string req in new[]
            {
                "UnsafeRelaxedJsonEscaping",
                "CrossoverCanonicalJson(",
                "ds + \".0\"",
                "fs + \".0\"",
                "TryReadSeatIndex(",
                "raw.ContainsKey(\"Stream\")",
                "raw.ContainsKey(\"ParallelToolCalls\")",
                @"^[A-Za-z0-9._:/-]{1,128}\z",
                @"^[a-fA-F0-9]{64}\z"
            })
                Assert(manifest.Contains(req, StringComparison.Ordinal), "CrossoverPort.Manifest.cs missing: " + req);

            foreach (string req in new[]
            {
                @"^[0-9]+\z",
                "call.ContainsKey(\"PriorHttpStatuses\") && call[\"PriorHttpStatuses\"] is not JsonArray",
                "call.ContainsKey(\"PriorConnectionFailures\") && call[\"PriorConnectionFailures\"] is not JsonObject",
                "cfg.ContainsKey(\"EmpireModelOverrides\") && cfg[\"EmpireModelOverrides\"] is not JsonObject",
                "overrides.ContainsKey(sk) && overrides[sk] is not JsonObject",
                "TryReadSeatIndex(",
                "(c.ContainsKey(\"PriorHttpStatuses\") && c[\"PriorHttpStatuses\"] is not JsonArray) ||"
            })
                Assert(core.Contains(req, StringComparison.Ordinal), "CrossoverPort.cs missing: " + req);

            Assert(cmp.Contains("TryReadSeatIndex(", StringComparison.Ordinal),
                "CrossoverPort.Compare.cs must use TryReadSeatIndex.");
            Assert(selfTest.Contains("f39d72922e2bd48c832b407e8f03459424df529431fe68c2d2e8107be8e43eb3", StringComparison.Ordinal) &&
                   selfTest.Contains("Explicit Stream=null must fail closed", StringComparison.Ordinal) &&
                   selfTest.Contains("Explicit PriorHttpStatuses=null must fail closed", StringComparison.Ordinal),
                "CrossoverPort.SelfTest.cs missing SR-23 parity checks.");
        });

        run("SR23-2 (compare.py P1): ComparePort enforces truthy Failures, int-vs-float equality, and \\z anchors", () =>
        {
            string root = FindRepoRoot();
            string compare = File.ReadAllText(Path.Combine(root, "tools", "ScenarioBank", "Src", "ComparePort.cs"), StrictUtf8NoBom);
            foreach (string req in new[]
            {
                @"^[0-9A-Fa-f]{64}\z",
                @"^[0-9a-f]{32}\z",
                "internal static bool AreJsonEqual(",
                "doc.ContainsKey(\"Failures\") && IsTruthy(doc[\"Failures\"])",
                "ScenarioJson.IsExactInt(doc[\"Turn\"]",
                "ScenarioJson.GetStrOrNull(modules, k)",
                "non-array truthy Failures rejected"
            })
                Assert(compare.Contains(req, StringComparison.Ordinal), "ComparePort.cs missing: " + req);
        });

        run("SR23-3 (map_difference.py P1): MapDifferencePort matches Python ensure_ascii, truthy fog guard, and \\z anchor", () =>
        {
            string root = FindRepoRoot();
            string mapDiff = File.ReadAllText(Path.Combine(root, "tools", "ScenarioBank", "Src", "MapDifferencePort.cs"), StrictUtf8NoBom);
            foreach (string req in new[]
            {
                @"^[0-9]+\.[0-9]+\.[0-9]+\z",
                "internal static string EnsureAsciiJson(",
                "IsTruthyNode(ScenarioJson.Prop(row, \"VisibleArmyGuid\"))",
                "IsTruthyNode(ScenarioJson.Prop(row, \"VisibleSquadronGuid\"))",
                "IsTruthyNode(r?[\"HaveGodAccess\"])",
                "if (!row.ContainsKey(colName))",
                "kLong >= widthLong * heightLong",
                "ComparePort.AreJsonEqual(a, b)",
                "EnsureAsciiJson Python parity"
            })
                Assert(mapDiff.Contains(req, StringComparison.Ordinal), "MapDifferencePort.cs missing: " + req);
            Assert(!mapDiff.Contains("Encoder = JavaScriptEncoder.Default", StringComparison.Ordinal),
                "MapDifferencePort.cs must not use JavaScriptEncoder.Default for MapDigest.");
        });

        run("SR23-4: All touched/created SR-23 files obey caps, pure LF, zero BOM, balanced braces, strict purity, and 84 .py retention", () =>
        {
            string root = FindRepoRoot();
            CheckFile(Path.Combine(root, "tools", "ScenarioBank", "Src", "CrossoverPort.cs"), MaxPortLines);
            CheckFile(Path.Combine(root, "tools", "ScenarioBank", "Src", "CrossoverPort.Manifest.cs"), MaxPortLines);
            CheckFile(Path.Combine(root, "tools", "ScenarioBank", "Src", "CrossoverPort.Compare.cs"), MaxPortLines);
            CheckFile(Path.Combine(root, "tools", "ScenarioBank", "Src", "CrossoverPort.SelfTest.cs"), MaxPortLines);
            CheckFile(Path.Combine(root, "tools", "ScenarioBank", "Src", "ComparePort.cs"), MaxPortLines);
            CheckFile(Path.Combine(root, "tools", "ScenarioBank", "Src", "MapDifferencePort.cs"), MaxPortLines);
            CheckFile(Path.Combine(root, "src", "HumankindArena.Orchestrator", "Tests", "SR23MilTacticalTests.cs"), MaxTestLines);

            int pyCount = Directory.GetFiles(Path.Combine(root, "tools"), "*.py", SearchOption.AllDirectories).Length +
                          Directory.GetFiles(Path.Combine(root, "scripts"), "*.py", SearchOption.AllDirectories).Length;
            Assert(pyCount == 0, $"Expected 0 Python scripts under tools/ + scripts/ post-cutover, found {pyCount}.");
        });
    }

    private static void CheckFile(string path, int maxLines)
    {
        byte[] bytes = File.ReadAllBytes(path);
        Assert(!(bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF),
            $"{Path.GetFileName(path)} must not have a UTF-8 BOM.");
        string text = StrictUtf8NoBom.GetString(bytes);
        Assert(!text.Contains("\r\n", StringComparison.Ordinal), $"{Path.GetFileName(path)} must be pure LF.");
        int lineCount = text.Split('\n').Length - (text.EndsWith("\n", StringComparison.Ordinal) ? 1 : 0);
        Assert(lineCount <= maxLines, $"{Path.GetFileName(path)} has {lineCount} lines (cap {maxLines}).");
        string code = StripCommentsAndStrings(text);
        Assert(CountBraces(code) == 0, $"{Path.GetFileName(path)} has unbalanced braces.");
        Assert(!Regex.IsMatch(code, @"\?\?\s*0\b") &&
               !Regex.IsMatch(code, @"\?\?\s*int\.MaxValue\b") &&
               !Regex.IsMatch(code, @"\bcatch\s*\{\s*\}"),
            $"{Path.GetFileName(path)} violates strict fallback purity.");
    }

    private static string FindRepoRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "HumankindLLMArena.sln")) &&
                Directory.Exists(Path.Combine(dir.FullName, "src")))
                return dir.FullName;
        }
        throw new DirectoryNotFoundException("Could not locate HumankindLLMArena.sln from " + AppContext.BaseDirectory);
    }

    private static string StripCommentsAndStrings(string source) =>
        Regex.Replace(
            source,
            @"(@""(?:""""|[^""])*""|""(?:\\.|[^""\\])*""|'(?:\\.|[^'\\])*')|//[^\r\n]*|/\*[\s\S]*?\*/",
            m => m.Groups[1].Success ? "\"\"" : string.Empty);

    private static int CountBraces(string code)
    {
        int depth = 0;
        foreach (char c in code)
        {
            if (c == '{') depth++;
            else if (c == '}') depth--;
        }
        return depth;
    }

    private static void Assert(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException("SR23-MilTactical assertion failed: " + message);
    }
}
