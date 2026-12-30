using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace HumankindArena.Orchestrator;

/// <summary>
/// SR-25 Python-free test migration verification suite for MR-19 and MR-20 Observer B1 audits:
/// - SR25-CE-1: MR19TradeManualsObserverAndScenariosTests and MR20DiplomacyDiagnosticsReconcileAndScenariosTests
///   invoke HumankindArena.Observer --audit-b1 via async pipe drain with zero Python subprocess references.
/// - SR25-CE-2: ReconcilePort.AuditB1BuyAllTradeRecords emits full DiplomaticParameter == 65 parity wording.
/// - SR25-CE-3: Line caps (&lt;= 500L port, &lt;= 1000L test), pure LF, zero BOM, balanced braces, and strict purity.
/// </summary>
public static class SR25CityEconTests
{
    public static void Register(Action<string, Action> run)
    {
        run("SR25-CE-1: MR19 and MR20 invoke Observer --audit-b1 directly with zero Python subprocess calls", () =>
        {
            string root = FindRepoRoot();
            string[] migrated =
            {
                "src/HumankindArena.Orchestrator/Tests/MR19TradeManualsObserverAndScenariosTests.cs",
                "src/HumankindArena.Orchestrator/Tests/MR20DiplomacyDiagnosticsReconcileAndScenariosTests.cs"
            };
            foreach (string rel in migrated)
            {
                string src = File.ReadAllText(Path.Combine(root, rel));
                Assert(src.Contains("RunObserverAuditB1(", StringComparison.Ordinal) &&
                       src.Contains("\"--audit-b1\"", StringComparison.Ordinal) &&
                       src.Contains("ReadToEndAsync()", StringComparison.Ordinal) &&
                       src.Contains("Kill(entireProcessTree: true)", StringComparison.Ordinal),
                    $"{rel} must invoke Observer --audit-b1 with deadlock-safe async pipe draining.");
                Assert(!src.Contains("RunPython", StringComparison.Ordinal) &&
                       !src.Contains("reconcile.py", StringComparison.Ordinal) &&
                       !src.Contains("\"python3\"", StringComparison.Ordinal) &&
                       !src.Contains("\"python\"", StringComparison.Ordinal),
                    $"{rel} must contain zero remaining Python subprocess references.");
            }
        });

        run("SR25-CE-2: ReconcilePort B1 warning text matches reconcile.py DiplomaticParameter == 65 contract", () =>
        {
            string root = FindRepoRoot();
            string rp = File.ReadAllText(Path.Combine(root, "tools/Observer/Src/ReconcilePort.cs"));
            Assert(rp.Contains("B1 audit warning: {B1BuyAllOrder}", StringComparison.Ordinal) &&
                   rp.Contains("DiplomaticParameter == 65 to a resource enum.", StringComparison.Ordinal),
                "ReconcilePort must emit the exact DiplomaticParameter == 65 B1 audit warning.");
        });

        run("SR25-CE-3: ReconcilePort, MR19, MR20, and SR25CityEconTests pass line-cap, LF, BOM, brace, and strict purity checks", () =>
        {
            string root = FindRepoRoot();
            var files = new[]
            {
                ("tools/Observer/Src/ReconcilePort.cs", 500),
                ("src/HumankindArena.Orchestrator/Tests/MR19TradeManualsObserverAndScenariosTests.cs", 1000),
                ("src/HumankindArena.Orchestrator/Tests/MR20DiplomacyDiagnosticsReconcileAndScenariosTests.cs", 1000),
                ("src/HumankindArena.Orchestrator/Tests/SR25CityEconTests.cs", 1000)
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
                Assert(!Regex.IsMatch(code, @"\.GetValue<(?:int|long|double|decimal|bool|JsonElement)>\(", RegexOptions.CultureInvariant), $"{rel} contains forbidden JsonNode GetValue<T>.");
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
            throw new InvalidOperationException("SR25CityEconTests assertion failed: " + message);
    }
}
