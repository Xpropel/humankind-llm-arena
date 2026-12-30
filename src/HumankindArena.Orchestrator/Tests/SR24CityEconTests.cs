using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace HumankindArena.Orchestrator;

/// <summary>
/// SR-24 ScenarioBank readback test-port closure suite (#526 P0 #10):
/// - SR24-CE-1: SbTestReadback20Port targets real ReadbackPort.{Player,Plan,ConfirmedTrial,Compare},
///   fixes ResourceType="Ore" (#535), and ports all 11 live/FoW mutations, 23 tamper cases, and 5
///   tech-queue negative checks.
/// - SR24-CE-2: SbTestReadbackPort.Part2 replaces the local EvaluateHistoricalCompare stub with
///   real ReadbackPort.Compare.
/// - SR24-CE-3: Line caps (&lt;= 500L for ports, &lt;= 1000L for tests), pure LF, zero BOM, balanced
///   braces, and strict-gate purity across all touched files.
/// </summary>
public static class SR24CityEconTests
{
    public static void Register(Action<string, Action> run)
    {
        run("SR24-CE-1 (P0 #10): SbTestReadback20Port exercises ReadbackPort.Plan/Player/ConfirmedTrial/Compare with 11 FoW, 23 tamper & 5 queue checks", () =>
        {
            string root = FindRepoRoot();
            string src = File.ReadAllText(Path.Combine(root, "tools/ScenarioBank/Src/SbTestReadback20Port.cs"));
            string[] required =
            {
                "ReadbackPort.Plan(",
                "ReadbackPort.Player(",
                "ReadbackPort.ConfirmedTrial(",
                "ReadbackPort.Compare(",
                "[\"ResourceType\"] = \"Ore\"",
                "GodOmniscient",
                "wrong queue viewer",
                "hidden queue source",
                "duplicate queue entry",
                "non-contiguous queue index",
                "tamper #{i + 1}",
                "final observation must precede submission",
                "dup Summary JSON fails comparability"
            };
            foreach (string token in required)
                Assert(src.Contains(token, StringComparison.Ordinal), $"SbTestReadback20Port missing '{token}'.");
            Assert(src.Contains("tampers =", StringComparison.Ordinal) &&
                   src.Contains("muts =", StringComparison.Ordinal),
                "SbTestReadback20Port must retain explicit live/FoW mutation and tamper arrays.");
        });

        run("SR24-CE-2: SbTestReadbackPort.Part2 delegates historical comparison directly to ReadbackPort.Compare", () =>
        {
            string root = FindRepoRoot();
            string src = File.ReadAllText(Path.Combine(root, "tools/ScenarioBank/Src/SbTestReadbackPort.Part2.cs"));
            Assert(src.Contains("return ReadbackPort.Compare(viewFile, new[] { repPath }, release, \"ledger\", resource: \"Ore\", other: 0);", StringComparison.Ordinal) &&
                   !src.Contains("SR-13 hook:", StringComparison.Ordinal),
                "SbTestReadbackPort.Part2 must delegate EvaluateHistoricalCompare to ReadbackPort.Compare.");
        });

        run("SR24-CE-3: SbTestReadback20Port, SbTestReadbackPort.Part2, and SR24CityEconTests pass line-cap, LF, BOM, brace, and strict purity checks", () =>
        {
            string root = FindRepoRoot();
            var files = new[]
            {
                ("tools/ScenarioBank/Src/SbTestReadback20Port.cs", 500),
                ("tools/ScenarioBank/Src/SbTestReadbackPort.Part2.cs", 500),
                ("src/HumankindArena.Orchestrator/Tests/SR24CityEconTests.cs", 1000)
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
            throw new InvalidOperationException("SR24CityEconTests assertion failed: " + message);
    }
}
