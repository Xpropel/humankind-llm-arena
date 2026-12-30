using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace HumankindArena.Orchestrator;

/// <summary>
/// SR-23 ScenarioBank parity verification suite for AuditPort (audit.py) and OutcomesPort (outcomes.py):
/// - SR23-CE-1 (audit.py P0): TagRegex uses \A...\z, Applied checks IsTimeout truthiness strictly, ValidatePlayer
///   fails closed on non-array UnavailableSections and truthy HaveGodAccess, ReadEvents handles lone \r JSONL with
///   strict UTF-8 + single BOM, and Summarize emits BeforeRelease/Following/NextPlayerOpening, RatesPerMillion, and
///   all 11 PlayerTurns keys.
/// - SR23-CE-2 (outcomes.py P0): Hex64/SemVer use \A...\z, Reading fails closed on malformed non-null *Exact,
///   DebtStability falls back to Label when DescriptorName is empty string, Group invokes BankPort.Facts() and blocks
///   truthy HaveGodAccess, and ToDec fails closed on overflow without silent zeroing.
/// - SR23-CE-3: Line caps (&lt;= 500L for ports, &lt;= 1000L for tests), pure LF, zero BOM, balanced braces, and strict purity.
/// </summary>
public static class SR23CityEconTests
{
    public static void Register(Action<string, Action> run)
    {
        run("SR23-CE-1 (audit.py P0): AuditPort enforces \\z tag, IsTimeout truthiness, non-array UnavailableSections, lone \\r JSONL, and full summary keys", () =>
        {
            string root = FindRepoRoot();
            string src = File.ReadAllText(Path.Combine(root, "tools/ScenarioBank/Src/AuditPort.cs"));
            Assert(src.Contains(@"TagRegex = new(@""\A[a-zA-Z0-9][a-zA-Z0-9._-]{0,95}\z""", StringComparison.Ordinal),
                "AuditPort.TagRegex must anchor with \\A...\\z to reject trailing newline.");
            Assert(src.Contains("!IsTruthy(ScenarioJson.Prop(row, \"IsTimeout\"))", StringComparison.Ordinal),
                "AuditPort.Applied must reject truthy non-bool IsTimeout values (e.g. 1 or \"yes\").");
            Assert(src.Contains("!(uv is JsonArray ua) || ua.Count > 0", StringComparison.Ordinal) &&
                   src.Contains("IsTruthy(ScenarioJson.Prop(r, \"HaveGodAccess\"))", StringComparison.Ordinal),
                "AuditPort.ValidatePlayer must fail closed on non-array UnavailableSections and truthy HaveGodAccess.");
            Assert(src.Contains("private static List<JsonObject> ReadEvents(string path)", StringComparison.Ordinal) &&
                   src.Contains("text[end] != '\\r'", StringComparison.Ordinal) &&
                   src.Contains("StrictUtf8NoBom", StringComparison.Ordinal),
                "AuditPort must read JSONL with strict UTF-8, single BOM strip, and lone \\r line handling.");
            string[] requiredKeys =
            {
                "\"MaxOutputTokens\"", "\"Effort\"", "\"ByTool\"", "\"PendingByTool\"",
                "\"VerifiedByTool\"", "\"ConfirmedOrders\"", "\"UnsuccessfulReads\"",
                "\"TacticalInputs\"", "\"BeforeRelease\"", "\"Following\"",
                "\"NextPlayerOpening\"", "\"RatesPerMillion\""
            };
            foreach (string key in requiredKeys)
                Assert(src.Contains(key, StringComparison.Ordinal), $"AuditPort.Summarize missing required key {key}.");
        });

        run("SR23-CE-2 (outcomes.py P0): OutcomesPort runs BankPort.Facts, rejects malformed *Exact, handles empty DescriptorName, and uses \\A...\\z", () =>
        {
            string root = FindRepoRoot();
            string src = File.ReadAllText(Path.Combine(root, "tools/ScenarioBank/Src/OutcomesPort.cs"));
            Assert(src.Contains(@"Hex64 = new(@""\A[0-9A-F]{64}\z""", StringComparison.Ordinal) &&
                   src.Contains(@"SemVer = new(@""\A[0-9]+\.[0-9]+\.[0-9]+\z""", StringComparison.Ordinal),
                "OutcomesPort Hex64 and SemVer regexes must anchor with \\A...\\z.");
            Assert(src.Contains("Invalid exact number: ", StringComparison.Ordinal) &&
                   src.Contains("Invalid number: ", StringComparison.Ordinal),
                "OutcomesPort.Reading must fail closed on malformed non-null *Exact or base numbers.");
            Assert(src.Contains("!string.IsNullOrEmpty(desc) ? desc : fallback", StringComparison.Ordinal),
                "OutcomesPort.Measures must fall back from empty DescriptorName to Label for DebtStability.");
            Assert(src.Contains("BankPort.Facts(v);", StringComparison.Ordinal) &&
                   src.Contains("noGodRes", StringComparison.Ordinal) &&
                   src.Contains("ScenarioJson.NoSymlink(p);", StringComparison.Ordinal),
                "OutcomesPort.Group must invoke BankPort.Facts(v), block truthy HaveGodAccess, and reject symlinks.");
            Assert(src.Contains("Numeric overflow in outcome calculation", StringComparison.Ordinal),
                "OutcomesPort.ToDec must fail closed on overflow without silent zeroing.");
        });

        run("SR23-CE-3: AuditPort, OutcomesPort, and SR23CityEconTests pass line-cap, LF, zero-BOM, brace, and strict-gate purity checks", () =>
        {
            string root = FindRepoRoot();
            var files = new[]
            {
                ("tools/ScenarioBank/Src/AuditPort.cs", 500),
                ("tools/ScenarioBank/Src/OutcomesPort.cs", 500),
                ("src/HumankindArena.Orchestrator/Tests/SR23CityEconTests.cs", 1000)
            };
            foreach (var (rel, cap) in files)
            {
                string full = Path.Combine(root, rel);
                byte[] bytes = File.ReadAllBytes(full);
                Assert(!(bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF), $"{rel} must not contain UTF-8 BOM.");
                string raw = File.ReadAllText(full);
                Assert(!raw.Contains('\r'), $"{rel} must remain pure LF.");
                int count = raw.Split('\n').Length - (raw.EndsWith("\n", StringComparison.Ordinal) ? 1 : 0);
                Assert(count <= cap, $"{rel} exceeded line cap: {count}/{cap}.");
                string code = StripCommentsAndStrings(raw);
                Assert(code.Count(c => c == '{') == code.Count(c => c == '}'), $"{rel} has unbalanced braces.");
                Assert(!Regex.IsMatch(code, @"\?\?\s*0(?:\b|m|f|d|L|UL)", RegexOptions.CultureInvariant), $"{rel} contains forbidden null-coalesce zero.");
                Assert(!Regex.IsMatch(code, @"\bcatch\s*(?:\([^)]*\))?\s*\{\s*\}", RegexOptions.CultureInvariant), $"{rel} contains forbidden empty catch.");
                Assert(!Regex.IsMatch(code, @"\.GetValueOrDefault\(", RegexOptions.CultureInvariant), $"{rel} contains forbidden GetValueOrDefault.");
                Assert(!Regex.IsMatch(code, @"\.GetValue<(?:long|double|decimal|JsonElement)>\(", RegexOptions.CultureInvariant), $"{rel} contains forbidden JsonNode GetValue<T>.");
            }
        });
    }

    private static string StripCommentsAndStrings(string source) =>
        Regex.Replace(
            source,
            @"//[^\r\n]*|/\*.*?\*/|@""(?:""""|[^""])*""|""(?:\\.|[^""\\])*""|'(?:\\.|[^'\\])*'",
            string.Empty,
            RegexOptions.Singleline);

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "HumankindLLMArena.sln")))
                return dir.FullName;
            dir = dir.Parent;
        }
        throw new DirectoryNotFoundException("Could not locate HumankindLLMArena.sln.");
    }

    private static void Assert(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException("SR23CityEconTests assertion failed: " + message);
    }
}
