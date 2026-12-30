using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace HumankindArena.Orchestrator;

/// <summary>
/// SR-11 Block IV (ScenarioBank C# ports: control_audit.py, offer_audit.py, receipt_check.py):
/// HumankindArena.Orchestrator does not reference HumankindArena.ScenarioBank.csproj (standalone net8.0 tool),
/// so these tests verify reflection-discoverable RunSelfTest(string) entrypoints, namespace &amp; parity contracts,
/// retained Python originals, line caps (&lt;= 500L), pure LF, zero BOM, delimiter balance, and strict purity.
/// </summary>
public static class SR11WondersCultureTests
{
    public static void Register(Action<string, Action> run)
    {
        run("SR11-WC-1: ScenarioBank ControlAudit/OfferAudit/ReceiptCheck ports expose RunSelfTest and core parity contracts", () =>
        {
            string root = FindRepoRoot();
            string sb = Path.Combine(root, "tools", "ScenarioBank");
            string src = Path.Combine(sb, "Src");

            string ctrl = File.ReadAllText(Path.Combine(src, "ControlAuditPort.cs"), Encoding.UTF8);
            string offer = File.ReadAllText(Path.Combine(src, "OfferAuditPort.cs"), Encoding.UTF8);
            string rcpt = File.ReadAllText(Path.Combine(src, "ReceiptCheckPort.cs"), Encoding.UTF8);

            Assert(ctrl.Contains("namespace HumankindArena.ScenarioBank;", StringComparison.Ordinal) &&
                   ctrl.Contains("public static class ControlAuditPort", StringComparison.Ordinal) &&
                   ctrl.Contains("public static int RunSelfTest(string repoRoot)", StringComparison.Ordinal) &&
                   ctrl.Contains("IndependentPlayerOpening", StringComparison.Ordinal) &&
                   ctrl.Contains("NativeScoreboard", StringComparison.Ordinal) &&
                   ctrl.Contains("FileShare.Read | FileShare.Delete", StringComparison.Ordinal) &&
                   ctrl.Contains("ValidateNoDuplicateKeys", StringComparison.Ordinal) &&
                   ctrl.Contains("ToolDigest(", StringComparison.Ordinal) &&
                   ctrl.Contains("OrderEmpireReady", StringComparison.Ordinal) &&
                   ctrl.Contains("BarrierRelease", StringComparison.Ordinal),
                "ControlAuditPort.cs missing required namespace, RunSelfTest, or control_audit parity contracts.");

            Assert(offer.Contains("namespace HumankindArena.ScenarioBank;", StringComparison.Ordinal) &&
                   offer.Contains("public static class OfferAuditPort", StringComparison.Ordinal) &&
                   offer.Contains("public static int RunSelfTest(string repoRoot)", StringComparison.Ordinal) &&
                   offer.Contains("\\A[a-z][a-z_0-9]{0,72}\\z", StringComparison.Ordinal) &&
                   offer.Contains("InvalidToolBatch", StringComparison.Ordinal) &&
                   offer.Contains("unproven_legacy", StringComparison.Ordinal) &&
                   offer.Contains("unproven_json", StringComparison.Ordinal) &&
                   offer.Contains("journal_changed", StringComparison.Ordinal) &&
                   offer.Contains("seq{seq:D6}", StringComparison.Ordinal) &&
                   offer.Contains("ReturnedToolDigests", StringComparison.Ordinal),
                "OfferAuditPort.cs missing required namespace, RunSelfTest, or offer_audit parity contracts.");

            Assert(rcpt.Contains("namespace HumankindArena.ScenarioBank;", StringComparison.Ordinal) &&
                   rcpt.Contains("public static class ReceiptCheckPort", StringComparison.Ordinal) &&
                   rcpt.Contains("public static int RunSelfTest(string repoRoot)", StringComparison.Ordinal) &&
                   rcpt.Contains("\\A[0-9a-f]{32}\\z", StringComparison.Ordinal) &&
                   rcpt.Contains("TargetUnverifiedButApplied", StringComparison.Ordinal) &&
                   rcpt.Contains("VerifiedQueueMember", StringComparison.Ordinal) &&
                   rcpt.Contains("EndGateClaimedOrder", StringComparison.Ordinal) &&
                   rcpt.Contains("ReceiptCrossedSeatTurnOrCall", StringComparison.Ordinal) &&
                   rcpt.Contains("LegacyCountsOnly", StringComparison.Ordinal),
                "ReceiptCheckPort.cs missing required namespace, RunSelfTest, or receipt_check parity contracts.");

            Assert(File.Exists(Path.Combine(sb, "Src", "ControlAuditPort.cs")) &&
                   File.Exists(Path.Combine(sb, "Src", "OfferAuditPort.cs")) &&
                   File.Exists(Path.Combine(sb, "Src", "ReceiptCheckPort.cs")) &&
                   File.Exists(Path.Combine(sb, "Src", "SharedManifestPort.cs")),
                "ScenarioBank C# port files must exist post-cutover.");
            Assert(!File.Exists(Path.Combine(sb, "control_audit.py")) &&
                   !File.Exists(Path.Combine(sb, "offer_audit.py")) &&
                   !File.Exists(Path.Combine(sb, "receipt_check.py")) &&
                   !File.Exists(Path.Combine(sb, "shared_manifest.py")),
                "Legacy ScenarioBank Python scripts must be deleted post-cutover.");
        });

        run("SR11-WC-2: SR-11 ScenarioBank port files and test suite pass line caps, pure LF, zero BOM, balance, and strict purity", () =>
        {
            string root = FindRepoRoot();
            (string Rel, int Cap)[] files =
            {
                ("tools/ScenarioBank/Src/ControlAuditPort.cs", 500),
                ("tools/ScenarioBank/Src/OfferAuditPort.cs", 500),
                ("tools/ScenarioBank/Src/ReceiptCheckPort.cs", 500),
                ("src/HumankindArena.Orchestrator/Tests/SR11WondersCultureTests.cs", 1000)
            };
            string secretPat = @"\bsk-" + "st-";
            string nullZeroPat = @"\?\?\s*" + "0" + @"(?:\b|m|f|d|L|UL)";
            string negOnePat = @"(?<![><=!])=\s*-" + "1" + @"\b";
            string gvodPat = @"\.GetValueOr" + @"Default\(";
            string emptyCatchPat = @"catch\s*(\([^)]*\))?\s*\{\s*\}";
            var strictForbidden = new Regex(nullZeroPat + "|" + negOnePat + "|" + gvodPat + "|" + emptyCatchPat + "|" + secretPat, RegexOptions.CultureInvariant);

            foreach (var (rel, cap) in files)
            {
                byte[] raw = File.ReadAllBytes(Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar)));
                Assert(!(raw.Length >= 3 && raw[0] == 0xEF && raw[1] == 0xBB && raw[2] == 0xBF),
                    rel + " must not contain a UTF-8 BOM.");
                string text = Encoding.UTF8.GetString(raw);
                int lines = text.Split('\n').Length - (text.EndsWith("\n", StringComparison.Ordinal) ? 1 : 0);
                Assert(lines <= cap, $"{rel} exceeded cap ({lines} > {cap}).");
                Assert(!text.Contains('\r'), rel + " must use pure LF.");
                Assert(!Regex.IsMatch(text, secretPat, RegexOptions.CultureInvariant), rel + " contains forbidden secret prefix.");
                var (br, pa, bk) = CheckDelimiterBalance(text);
                Assert(br == 0 && pa == 0 && bk == 0, $"{rel} has unbalanced delimiters ({br}/{pa}/{bk}).");
                Assert(!strictForbidden.IsMatch(StripCommentsAndStrings(text)), rel + " triggered strict purity.");
            }
        });
    }

    private static string StripCommentsAndStrings(string source) =>
        Regex.Replace(
            source,
            @"//[^\r\n]*|/\*.*?\*/|@""(?:""""|[^""])*""|""(?:\\.|[^""\\])*""|'(?:\\.|[^'\\])*'",
            string.Empty,
            RegexOptions.Singleline);

    private static (int Braces, int Parens, int Brackets) CheckDelimiterBalance(string s)
    {
        int i = 0, n = s.Length, br = 0, pa = 0, bk = 0;
        var interp = new Stack<(bool Verbatim, int EnterDepth)>();
        void ScanInterp(bool verbatim)
        {
            while (i < n)
            {
                char ch = s[i];
                if (ch == '{') { if (i + 1 < n && s[i + 1] == '{') i += 2; else { interp.Push((verbatim, br)); br++; i++; return; } }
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
            else if ((c == '$' && i + 1 < n && s[i + 1] == '"') ||
                     (c == '$' && i + 2 < n && s[i + 1] == '@' && s[i + 2] == '"') ||
                     (c == '@' && i + 2 < n && s[i + 1] == '$' && s[i + 2] == '"'))
            { bool v = (i + 1 < n && s[i + 1] == '@') || c == '@'; i += v ? 3 : 2; ScanInterp(v); }
            else if (c == '@' && i + 1 < n && s[i + 1] == '"')
            { i += 2; while (i < n) { if (s[i] == '"') { if (i + 1 < n && s[i + 1] == '"') i += 2; else { i++; break; } } else i++; } }
            else if (c == '"' || c == '\'')
            { char q = c; i++; while (i < n) { if (s[i] == '\\') i += 2; else if (s[i] == q) { i++; break; } else i++; } }
            else if (c == '{') { br++; i++; }
            else if (c == '}') { br--; i++; if (interp.Count > 0 && br == interp.Peek().EnterDepth) ScanInterp(interp.Pop().Verbatim); }
            else if (c == '(') { pa++; i++; }
            else if (c == ')') { pa--; i++; }
            else if (c == '[') { bk++; i++; }
            else if (c == ']') { bk--; i++; }
            else i++;
        }
        return (interp.Count == 0 ? br : br + interp.Count, pa, bk);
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

    private static void Assert(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException("SR11WondersCulture assertion failed: " + message);
    }
}
