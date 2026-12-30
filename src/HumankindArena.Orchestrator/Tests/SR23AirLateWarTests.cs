using System;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;

namespace HumankindArena.Orchestrator;

/// <summary>
/// SR-23 Observer port-parity regression tests (diff84-obs #521):
/// - ExportWatchValidators.cs: rejects non-array opponent blockers and anchors ScopeSeatRegex/ActivityNameRegex with \A...\z;
/// - ObserverJson.cs: reads double before float and preserves null decimal on overflow (no 1e30 -> 0m silent zeroing);
/// - ReconcilePort.cs: float64/int64 diff parity, mixed-key standing rejection, 1e30 rejection, and "1e2"/"1_000" fame parsing;
/// - Program.cs: strips leading UTF-8 BOM on --audit-b1 JSONL reads.
/// </summary>
public static class SR23AirLateWarTests
{
    public static void Register(Action<string, Action> run)
    {
        run("SR23-OBS-1: ExportWatchValidators rejects non-array opponent blockers and uses \\A...\\z anchors", () =>
        {
            string root = FindRepoRoot();
            string src = ReadRepo(root, "tools/Observer/Src/ExportWatchValidators.cs");
            Assert(src.Contains("ScopeSeatRegex = new(@\"\\Ae[0-9]\\z\"", StringComparison.Ordinal) &&
                   src.Contains("ActivityNameRegex = new(@\"\\A[A-Za-z0-9_]{1,128}\\z\"", StringComparison.Ordinal) &&
                   src.Contains("ObserverJson.Require(ScopeSeatRegex.IsMatch(scope), \"Not a seat view\");", StringComparison.Ordinal) &&
                   src.Contains("if (row.TryGetPropertyValue(\"blockers\", out JsonNode? blockersNode) && blockersNode != null)", StringComparison.Ordinal) &&
                   src.Contains("ObserverJson.Require(blockersNode is JsonArray ba && ba.Count == 0, \"Opponent's private metrics\");", StringComparison.Ordinal) &&
                   !src.Contains("new(\"^e[0-9]$\"", StringComparison.Ordinal) &&
                   !src.Contains("new(\"^[A-Za-z0-9_]{1,128}$\"", StringComparison.Ordinal),
                "ExportWatchValidators.cs must use \\A...\\z anchors and reject non-array opponent blockers.");
        });

        run("SR23-OBS-2: ObserverJson, ReconcilePort, and Program close float64/1e30/mixed-key/JSONL-BOM divergences", () =>
        {
            string root = FindRepoRoot();
            string obsJson = ReadRepo(root, "tools/Observer/Src/ObserverJson.cs");
            string reconcile = ReadRepo(root, "tools/Observer/Src/ReconcilePort.cs");
            string program = ReadRepo(root, "tools/Observer/Src/Program.cs");

            int doubleIdx = obsJson.IndexOf("jv.TryGetValue<double>", StringComparison.Ordinal);
            int floatIdx = obsJson.IndexOf("jv.TryGetValue<float>", StringComparison.Ordinal);
            Assert(obsJson.Contains("internal static bool IsNumberExact(", StringComparison.Ordinal) &&
                   doubleIdx > 0 && floatIdx > doubleIdx &&
                   !obsJson.Contains("catch (OverflowException) { decVal = 0m; }", StringComparison.Ordinal) &&
                   obsJson.Contains("catch (OverflowException) { decVal = null; }", StringComparison.Ordinal) &&
                   obsJson.Contains("decimal.MaxValue : (dblVal < 0d ? decimal.MinValue : 0m)", StringComparison.Ordinal),
                "ObserverJson.cs must probe double before float and never silently map OverflowException to 0m.");

            Assert(reconcile.Contains("ObserverJson.IsNumberExact(a, out _, out double fa)", StringComparison.Ordinal) &&
                   reconcile.Contains("if (aInt && bInt ? la == lb : fa == fb) return;", StringComparison.Ordinal) &&
                   reconcile.Contains("row.ContainsKey(\"seat\") && row.ContainsKey(\"fame\") && !row.ContainsKey(\"EmpireIndex\") && !row.ContainsKey(\"FinalFame\")", StringComparison.Ordinal) &&
                   reconcile.Contains("row.ContainsKey(\"EmpireIndex\") && row.ContainsKey(\"FinalFame\") && !row.ContainsKey(\"seat\") && !row.ContainsKey(\"fame\")", StringComparison.Ordinal) &&
                   reconcile.Contains("ObserverJson.Require(double.IsFinite(dbl) && d.HasValue, \"invalid or out-of-range fame value\");", StringComparison.Ordinal) &&
                   reconcile.Contains("NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint | NumberStyles.AllowExponent", StringComparison.Ordinal) &&
                   reconcile.Contains("FameDecimalRegex", StringComparison.Ordinal) &&
                   reconcile.Contains("trimmed.Replace(\"_\", string.Empty, StringComparison.Ordinal)", StringComparison.Ordinal),
                "ReconcilePort.cs must enforce exact float64/int64 diff, reject mixed keys & 1e30 overflow, and parse 1e2 / 1_000 strings.");

            Assert(program.Contains("File.ReadLines(Path.GetFullPath(args[1]), System.Text.Encoding.UTF8)", StringComparison.Ordinal) &&
                   !program.Contains("File.ReadLines(Path.GetFullPath(args[1]), ObserverJson.Utf8NoBom)", StringComparison.Ordinal),
                "Observer Program.cs must tolerate leading UTF-8 BOM on --audit-b1 JSONL inputs.");
        });

        run("SR23-OBS-3: Touched Observer port files and SR23AirLateWarTests obey pure LF, zero BOM, caps, delimiters, and strict purity", () =>
        {
            string root = FindRepoRoot();
            var checks = new (string Rel, int MaxLines)[]
            {
                ("tools/Observer/Src/ExportWatchValidators.cs", 500),
                ("tools/Observer/Src/ObserverJson.cs", 500),
                ("tools/Observer/Src/ReconcilePort.cs", 500),
                ("tools/Observer/Src/Program.cs", 500),
                ("src/HumankindArena.Orchestrator/Tests/SR23AirLateWarTests.cs", 1000)
            };
            string forbiddenPrefix = "sk-" + "st-";
            foreach (var (rel, maxLines) in checks)
            {
                byte[] bytes = File.ReadAllBytes(Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar)));
                Assert(!(bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF), rel + " must not have UTF-8 BOM.");
                Assert(!bytes.Contains((byte)'\r'), rel + " must use pure LF.");
                string raw = Encoding.UTF8.GetString(bytes);
                int lines = raw.Split('\n').Length - (raw.EndsWith("\n", StringComparison.Ordinal) ? 1 : 0);
                Assert(lines <= maxLines, $"{rel} has {lines} lines (>{maxLines}).");
                string stripped = StripCommentsAndStrings(raw);
                Assert(CountChars(stripped, '{', '}') == 0 && CountChars(stripped, '(', ')') == 0 && CountChars(stripped, '[', ']') == 0,
                    rel + " has unbalanced delimiters.");
                Assert(!Regex.IsMatch(stripped, @"catch\s*\{\s*\}") &&
                       !Regex.IsMatch(stripped, @"\?\?\s*0\b") &&
                       !Regex.IsMatch(stripped, @"(?<!Try)GetValue<\s*(?:long|double|decimal|JsonElement)\s*>") &&
                       !raw.Contains("must" + "Purge", StringComparison.Ordinal) &&
                       !raw.Contains(forbiddenPrefix, StringComparison.Ordinal) &&
                       !Regex.IsMatch(stripped, @"\.GetValueOrDefault\s*\(\s*\)"),
                    rel + " violates strict hygiene gate.");
            }
        });
    }

    private static string ReadRepo(string root, string rel) =>
        File.ReadAllText(Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar)), Encoding.UTF8);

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

    private static int CountChars(string code, char open, char close)
    {
        int depth = 0;
        foreach (char c in code)
        {
            if (c == open) depth++;
            else if (c == close) depth--;
        }
        return depth;
    }

    private static void Assert(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException("SR23-AirLateWar assertion failed: " + message);
    }
}
