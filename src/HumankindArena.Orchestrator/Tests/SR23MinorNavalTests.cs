using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace HumankindArena.Orchestrator;

/// <summary>
/// SR-23 Observer <c>record_watch</c> P0 parity closure tests (matching <c>tools/Observer/record_watch.py</c>):
/// - <c>RecordWatchHuman.cs</c>: <c>\z</c> semver anchor (blocks <c>"0.6.16\n"</c> WorldSeed bypass),
///   non-string <c>BridgeVersion</c> fail-closed, and non-array <c>UnavailableSections</c> rejection.
/// - <c>RecordWatchCore.cs</c>: <c>\z</c> token anchor, <c>BattleGuid=0.0/false</c> public-pin rejection,
///   and <c>IsTruthy</c> using <c>double</c> instead of overflow-zeroed <c>decimal</c> (<c>1e30 -&gt; 0m</c>).
/// - <c>RecordWatchLibrary.cs</c>: <c>\z</c> regex anchors, printable-char check blocking bidi/format chars
///   (<c>U+202E</c>, <c>U+200B</c>, <c>U+2028</c>), and UTF-8 BOM stripping on <c>tool_calls.jsonl</c>.
/// </summary>
public static class SR23MinorNavalTests
{
    public static void Register(Action<string, Action> run)
    {
        run("SR23-MN-1: RecordWatchHuman blocks trailing-newline semver, non-string BridgeVersion, and non-array UnavailableSections", () =>
        {
            string root = FindRepoRoot();
            string src = ReadRepo(root, "tools/Observer/Src/RecordWatchHuman.cs");
            Assert(src.Contains(@"^[0-9]+\.[0-9]+\.[0-9]+\z", StringComparison.Ordinal) &&
                   !src.Contains(@"^[0-9]+\.[0-9]+\.[0-9]+$", StringComparison.Ordinal),
                "SemverRegex must use \\z so trailing newline (\"0.6.16\\n\") cannot bypass WorldSeed redaction.");
            Assert(src.Contains("bool bridgePresent = m.TryGetPropertyValue(\"BridgeVersion\", out JsonNode? bvNode) && bvNode != null;", StringComparison.Ordinal) &&
                   src.Contains("bool allowZero = !bridgePresent || (legacy != null && SemverRegex.IsMatch(legacy)", StringComparison.Ordinal),
                "Non-string BridgeVersion must fail closed instead of enabling legacy WorldSeed=0.");
            Assert(src.Contains("bool unavailEmpty = !row.TryGetPropertyValue(\"UnavailableSections\", out JsonNode? unavailNode) ||", StringComparison.Ordinal) &&
                   src.Contains("(unavailNode is JsonArray ua && ua.Count == 0);", StringComparison.Ordinal) &&
                   !src.Contains("(unavail == null || unavail.Count == 0)", StringComparison.Ordinal),
                "UnavailableSections must reject non-array payloads such as \"Military\".");
        });

        run("SR23-MN-2: RecordWatchCore anchors tokens with \\z, rejects BattleGuid=0.0/false, and avoids 1e30 decimal zeroing", () =>
        {
            string root = FindRepoRoot();
            string src = ReadRepo(root, "tools/Observer/Src/RecordWatchCore.cs");
            Assert(src.Contains(@"^[A-Za-z][A-Za-z0-9_]{0,63}\z", StringComparison.Ordinal) &&
                   !src.Contains(@"^[A-Za-z][A-Za-z0-9_]{0,63}$", StringComparison.Ordinal),
                "BattleTokenRegex must use \\z.");
            Assert(src.Contains("bool bgIsExactZero = ObserverJson.IsExactInt(bgNode, out long bg) && bg == 0;", StringComparison.Ordinal) &&
                   src.Contains("(ObserverJson.IsBool(bgNode, out bool bgb) && !bgb)", StringComparison.Ordinal) &&
                   src.Contains("(ObserverJson.IsNumber(bgNode, out _, out double bgd) && bgd == 0d);", StringComparison.Ordinal) &&
                   src.Contains("if (!bgIsExactZero || !slotOk || !unitsEmpty || !reportNull || !turnNull || !notFinished || !sentinelsOk)", StringComparison.Ordinal),
                "RecordWatchCore.Battle must treat 0.0/false BattleGuid as zero-like public pins and reject them.");
            Assert(src.Contains("if (ObserverJson.IsNumber(node, out _, out double dbl)) return dbl != 0d;", StringComparison.Ordinal) &&
                   !src.Contains("if (ObserverJson.IsNumber(node, out decimal d, out _)) return d != 0m;", StringComparison.Ordinal),
                "RecordWatchCore.IsTruthy must use double (avoiding 1e30 -> 0m OverflowException coercion).");
        });

        run("SR23-MN-3: RecordWatchLibrary blocks U+202E bidi titles, strips JSONL BOM, and anchors all regexes with \\z", () =>
        {
            string root = FindRepoRoot();
            string src = ReadRepo(root, "tools/Observer/Src/RecordWatchLibrary.cs");
            foreach (string anchor in new[]
            {
                @"^[a-zA-Z0-9][a-zA-Z0-9_:/+.-]{0,57}\z",
                @"^[a-z][a-z0-9_]{1,51}\z",
                @"^[0-9T:.Z+-]+\z",
                @"^T([0-9]{1,9})-F([0-9]{1,9})\z",
                @"^turn_([0-9]{1,9})\z"
            })
            {
                Assert(src.Contains(anchor, StringComparison.Ordinal), $"Missing \\z-anchored regex: {anchor}");
            }
            Assert(src.Contains("Name.All(IsPrintableTitleChar)", StringComparison.Ordinal) &&
                   src.Contains("UnicodeCategory.Format", StringComparison.Ordinal) &&
                   src.Contains("UnicodeCategory.LineSeparator", StringComparison.Ordinal) &&
                   src.Contains("UnicodeCategory.ParagraphSeparator", StringComparison.Ordinal) &&
                   src.Contains("UnicodeCategory.SpaceSeparator", StringComparison.Ordinal),
                "Library title validation must reject bidi/format/line-separator/non-ASCII-space chars (e.g. U+202E).");
            Assert(src.Contains("byte[] rawLog = File.ReadAllBytes(logPath);", StringComparison.Ordinal) &&
                   src.Contains("rawLog[0] == 0xEF && rawLog[1] == 0xBB && rawLog[2] == 0xBF", StringComparison.Ordinal),
                "Library.Link must strip a leading UTF-8 BOM from tool_calls.jsonl (matching utf-8-sig).");
        });

        run("SR23-MN-4: Touched Observer files obey <=500L cap, pure LF, zero BOM, balanced delimiters, and strict purity", () =>
        {
            string root = FindRepoRoot();
            var files = new (string Rel, int MaxLines)[]
            {
                ("tools/Observer/Src/RecordWatchHuman.cs", 500),
                ("tools/Observer/Src/RecordWatchCore.cs", 500),
                ("tools/Observer/Src/RecordWatchLibrary.cs", 500),
                ("src/HumankindArena.Orchestrator/Tests/SR23MinorNavalTests.cs", 1000)
            };
            foreach (var f in files)
            {
                string full = Path.Combine(root, f.Rel.Replace('/', Path.DirectorySeparatorChar));
                byte[] bytes = File.ReadAllBytes(full);
                Assert(!(bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF), f.Rel + " has UTF-8 BOM.");
                Assert(!bytes.Contains((byte)'\r'), f.Rel + " contains CR.");
                string text = Encoding.UTF8.GetString(bytes);
                int lines = CountLines(text);
                Assert(lines > 0 && lines <= f.MaxLines, $"{f.Rel} has {lines} lines (cap {f.MaxLines}).");
                string code = StripCommentsAndStrings(text);
                Assert(CountBraces(code) == 0, f.Rel + " has unbalanced braces.");
                Assert(!code.Contains(".GetValueOrDefault(", StringComparison.Ordinal), f.Rel + " uses nullable .GetValueOrDefault().");
                Assert(!Regex.IsMatch(code, @"\bGetValue<(?:long|double|decimal|JsonElement)>\("), f.Rel + " uses banned GetValue<T>().");
                Assert(!text.Contains("sk-" + "st-", StringComparison.Ordinal), f.Rel + " contains secret prefix.");
            }
        });
    }

    private static string ReadRepo(string root, string rel) =>
        File.ReadAllText(Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar)), Encoding.UTF8);

    private static int CountLines(string text)
    {
        if (string.IsNullOrEmpty(text)) return 0;
        int count = text.Count(ch => ch == '\n');
        return text.EndsWith('\n') ? count : count + 1;
    }

    private static int CountBraces(string code)
    {
        int depth = 0;
        for (int i = 0; i < code.Length; i++)
        {
            if (code[i] == '{') depth++;
            else if (code[i] == '}') depth--;
        }
        return depth;
    }

    private static string StripCommentsAndStrings(string source) =>
        Regex.Replace(
            source,
            @"//[^\r\n]*|/\*.*?\*/|@""(?:""""|[^""])*""|""(?:\\.|[^""\\])*""|'(?:\\.|[^'\\])*'",
            string.Empty,
            RegexOptions.Singleline);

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

    private static void Assert(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException("SR23-MinorNaval assertion failed: " + message);
    }
}
