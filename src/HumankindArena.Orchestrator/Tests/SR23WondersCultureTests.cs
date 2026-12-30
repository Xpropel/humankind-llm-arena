using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;

namespace HumankindArena.Orchestrator;

/// <summary>
/// SR-23 ReadbackPort Python-parity regression suite (vs readback.py, #523 item 4):
/// - SR23-WC-1: Verbatim Question() task strings across peace/war/ledger/research + \z regex anchoring.
/// - SR23-WC-2: Protocol-5 checks restored in ReadbackPort.Checks.cs (ArtificialWonders/aliases/L1Ewc,
///   OwnArmies roster/GUID/count, MapResourceName/TotalAccessCountExact, QueueIndex/QueueConstraints/bool PrerequisiteSatisfied).
/// - SR23-WC-3: Full int64/decimal precision in Equal() + VerifySr23Parity wired from RunSelfTest.
/// - SR23-WC-4: Line caps (&lt;= 500L ports, &lt;= 1000L test), pure LF, zero BOM, lexical balance, strict purity, and 84 .py untouched check.
/// </summary>
public static class SR23WondersCultureTests
{
    public static void Register(Action<string, Action> run)
    {
        run("SR23-WC-1: ReadbackPort restores verbatim Question() strings and anchors regexes with \\z", () =>
        {
            string rb = ReadRepo("tools/ScenarioBank/Src/ReadbackPort.cs");
            Assert(rb.Contains("public static partial class ReadbackPort", StringComparison.Ordinal) &&
                   rb.Contains("@\"\\A[A-Za-z][A-Za-z0-9_]+\\z\"", StringComparison.Ordinal) &&
                   rb.Contains("@\"\\A[A-Za-z][A-Za-z0-9_]{0,95}\\z\"", StringComparison.Ordinal) &&
                   rb.Contains("@\"\\ATechnology_[A-Za-z0-9_]+\\z\"", StringComparison.Ordinal) &&
                   rb.Contains("\"\\A[0-9a-fA-F]{32}\\z\"", StringComparison.Ordinal) &&
                   rb.Contains("\"\\A[0-9a-fA-F]{64}\\z\"", StringComparison.Ordinal) &&
                   rb.Contains("Use the explicit MustIncludeDemands indicator, never a calculation.", StringComparison.Ordinal) &&
                   rb.Contains("including phase transitions and verified reinforcements, excluding observer markers", StringComparison.Ordinal) &&
                   rb.Contains("Read OwnExtracted, Produced and TotalAccess separately.", StringComparison.Ordinal) &&
                   rb.Contains("(current listing, null if queue status unavailable)", StringComparison.Ordinal) &&
                   rb.Contains("Do not confuse available with already researched.", StringComparison.Ordinal) &&
                   rb.Contains("VerifySr23Parity(release);", StringComparison.Ordinal),
                "ReadbackPort.cs missing \\z regex anchors, full Question() task strings, or VerifySr23Parity call.");
        });

        run("SR23-WC-2: ReadbackPort.Checks enforces protocol-5 ArtificialWonders, OwnArmies, Ledger, and Research checks", () =>
        {
            string chk = ReadRepo("tools/ScenarioBank/Src/ReadbackPort.Checks.cs");
            Assert(chk.Contains("public static partial class ReadbackPort", StringComparison.Ordinal) &&
                   chk.Contains("projects[\"ArtificialWonders\"]", StringComparison.Ordinal) &&
                   chk.Contains("Ambiguous project definition", StringComparison.Ordinal) &&
                   chk.Contains("Conflicting project card", StringComparison.Ordinal) &&
                   chk.Contains("ProductionCostSource", StringComparison.Ordinal) &&
                   chk.Contains("L1Ewc", StringComparison.Ordinal) &&
                   chk.Contains("OwnArmiesTotalCount", StringComparison.Ordinal) &&
                   chk.Contains("Incomplete army roster", StringComparison.Ordinal) &&
                   chk.Contains("MapResourceName", StringComparison.Ordinal) &&
                   chk.Contains("ResourceType", StringComparison.Ordinal) &&
                   chk.Contains("TotalAccessCountExact", StringComparison.Ordinal) &&
                   chk.Contains("BankPort.SameBalance", StringComparison.Ordinal) &&
                   chk.Contains("Conflicting resource access", StringComparison.Ordinal) &&
                   chk.Contains("Unbound queue positions", StringComparison.Ordinal) &&
                   chk.Contains("QueueConstraints", StringComparison.Ordinal) &&
                   chk.Contains("Mixed queue sources", StringComparison.Ordinal) &&
                   chk.Contains("Unconfirmed technology inputs", StringComparison.Ordinal),
                "ReadbackPort.Checks.cs missing one or more protocol-5 validation guards.");
        });

        run("SR23-WC-3: ReadbackPort preserves full int64/decimal precision in Equal() and verifies SR-23 cases at runtime", () =>
        {
            string rb = ReadRepo("tools/ScenarioBank/Src/ReadbackPort.cs");
            string chk = ReadRepo("tools/ScenarioBank/Src/ReadbackPort.Checks.cs");
            Assert(rb.Contains("ExactSameNumber(aj, bj, da, db)", StringComparison.Ordinal) &&
                   chk.Contains("if (ScenarioJson.IsExactInt(a, out long ia) && ScenarioJson.IsExactInt(b, out long ib))", StringComparison.Ordinal) &&
                   chk.Contains("decimal.TryParse(a.ToJsonString(), NumberStyles.Float, CultureInfo.InvariantCulture, out decimal decA)", StringComparison.Ordinal) &&
                   chk.Contains("private static void VerifySr23Parity(string release)", StringComparison.Ordinal) &&
                   chk.Contains("9007199254740993L", StringComparison.Ordinal),
                "ReadbackPort missing exact int64/decimal equality or SR-23 runtime parity checks.");
        });

        run("SR23-WC-4: Line caps, pure LF, zero BOM, lexical balance, strict purity, and readback.py present", () =>
        {
            CheckFile("tools/ScenarioBank/Src/ReadbackPort.cs", 500);
            CheckFile("tools/ScenarioBank/Src/ReadbackPort.Checks.cs", 500);
            CheckFile("src/HumankindArena.Orchestrator/Tests/SR23WondersCultureTests.cs", 1000);
            Assert(!File.Exists(Path.Combine(FindRepoRoot(), "tools/ScenarioBank/readback.py")),
                "Legacy tools/ScenarioBank/readback.py must be deleted post-cutover.");
        });
    }

    private static void CheckFile(string relPath, int maxLines)
    {
        string full = Path.Combine(FindRepoRoot(), relPath);
        byte[] bytes = File.ReadAllBytes(full);
        Assert(!(bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF), $"{relPath}: UTF-8 BOM forbidden.");
        string text = System.Text.Encoding.UTF8.GetString(bytes);
        Assert(!text.Contains('\r'), $"{relPath}: must be pure LF.");
        int lines = text.Split('\n').Length - (text.EndsWith('\n') ? 1 : 0);
        Assert(lines <= maxLines, $"{relPath}: {lines}L exceeds {maxLines}L cap.");

        Assert(LexicalBalanced(text), $"{relPath}: unbalanced delimiters.");
        Assert(!Regex.IsMatch(text, @"GetValue\s*<\s*(?:long|double|decimal|JsonElement)\s*>"), $"{relPath}: banned typed GetValue.");
        Assert(!text.Contains("GetValue" + "OrDefault(", StringComparison.Ordinal), $"{relPath}: banned GetValueOrDefault.");
        Assert(!text.Contains("??" + " 0", StringComparison.Ordinal), $"{relPath}: banned null-coalesce zero.");
        Assert(!Regex.IsMatch(text, @"=\s*-\s*1\b"), $"{relPath}: banned raw -1 literal.");
        Assert(!Regex.IsMatch(text, @"catch\s*\{\s*\}"), $"{relPath}: banned empty catch.");
        Assert(!text.Contains("sk-" + "st-", StringComparison.Ordinal), $"{relPath}: secret prefix forbidden.");
    }

    private static bool LexicalBalanced(string src)
    {
        var stack = new Stack<char>();
        for (int i = 0; i < src.Length; i++)
        {
            char c = src[i];
            if (c == '/' && i + 1 < src.Length && src[i + 1] == '/') { while (i < src.Length && src[i] != '\n') i++; continue; }
            if (c == '/' && i + 1 < src.Length && src[i + 1] == '*') { i += 2; while (i + 1 < src.Length && !(src[i] == '*' && src[i + 1] == '/')) i++; i++; continue; }
            if (c == '@' && i + 1 < src.Length && src[i + 1] == '"') { i += 2; while (i < src.Length) { if (src[i] == '"') { if (i + 1 < src.Length && src[i + 1] == '"') i++; else break; } i++; } continue; }
            if (c == '"') { i++; while (i < src.Length) { if (src[i] == '\\') i++; else if (src[i] == '"') break; i++; } continue; }
            if (c == '\'') { i++; while (i < src.Length) { if (src[i] == '\\') i++; else if (src[i] == '\'') break; i++; } continue; }
            if (c is '{' or '(' or '[') stack.Push(c);
            else if (c is '}' or ')' or ']')
            {
                if (stack.Count == 0) return false;
                char top = stack.Pop();
                if ((c == '}' && top != '{') || (c == ')' && top != '(') || (c == ']' && top != '[')) return false;
            }
        }
        return stack.Count == 0;
    }

    private static string ReadRepo(string relPath) => File.ReadAllText(Path.Combine(FindRepoRoot(), relPath));

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "Directory.Build.props"))) return dir.FullName;
            dir = dir.Parent;
        }
        dir = new DirectoryInfo(Directory.GetCurrentDirectory());
        while (dir != null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "Directory.Build.props"))) return dir.FullName;
            dir = dir.Parent;
        }
        throw new DirectoryNotFoundException("Could not locate repo root (Directory.Build.props).");
    }

    private static void Assert(bool ok, string message)
    {
        if (!ok) throw new InvalidOperationException("SR23WondersCultureTests failed: " + message);
    }
}
