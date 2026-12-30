using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;

namespace HumankindArena.Orchestrator;

/// <summary>
/// SR-22 PairPort / ReviewPairPort Python-parity regression suite (vs sbd-2 diff-parity-84 #513):
/// - SR22-1: PairPort.cs + PairPort.Canonical.cs enforce strict NewGame bool/falsy check, fail-closed non-string
///   ExpectedFingerprint, IsEmptyOrAbsentString helper, casefold eszett dedup, -1.0 AtHandoff compaction, and
///   Python-exact CanonicalJson (Rune ordering, float normalization, 1e15, raw C1/HTML UTF-8).
/// - SR22-2: ReviewPairPort.cs enforces lowercase SourceHash in Pin, rejects non-string ExpectedFingerprint,
///   handles 1e30 deltas without decimal OverflowException, skips SettlementGuid=0, trims trailing zeros,
///   and pins exact Python SHA-256 Signature digests inside RunSelfTest.
/// - SR22-3: Line caps (&lt;= 500L ports, &lt;= 1000L test), pure LF, zero UTF-8 BOM, balanced delimiters, strict purity.
/// </summary>
public static class SR22EarlyProgressTests
{
    public static void Register(Action<string, Action> run)
    {
        run("SR22-1: PairPort enforces strict NewGame/ExpectedFingerprint, casefold, -1.0, and Python-exact CanonicalJson", () =>
        {
            string pair = ReadRepo("tools/ScenarioBank/Src/PairPort.cs");
            Assert(pair.Contains("internal static bool IsEmptyOrAbsentString(JsonNode? node)", StringComparison.Ordinal) &&
                   pair.Contains("bool expFpBad = expFpNode != null && AsString(expFpNode) == null;", StringComparison.Ordinal) &&
                   pair.Contains("bool newGame = p[\"NewGame\"] != null && (!IsJsonBool(p[\"NewGame\"], out bool ng) || ng);", StringComparison.Ordinal) &&
                   pair.Contains("CasefoldKey(key)", StringComparison.Ordinal) &&
                   pair.Contains("ScenarioJson.IsNumber(kv.Value, out double td) && td == (0d - 1d)", StringComparison.Ordinal) &&
                   pair.Contains("newGame || expFpBad ||", StringComparison.Ordinal) &&
                   pair.Contains("SR-22 PairPort parity checks failed", StringComparison.Ordinal),
                "PairPort.cs missing one or more SR-22 parity guards.");

            string canon = ReadRepo("tools/ScenarioBank/Src/PairPort.Canonical.cs");
            Assert(canon.Contains("s.Replace(\"ß\", \"ss\", StringComparison.Ordinal)", StringComparison.Ordinal) &&
                   canon.Contains("EnumerateRunes()", StringComparison.Ordinal) &&
                   canon.Contains("Require(double.IsFinite(d), \"Non-finite JSON number\");", StringComparison.Ordinal) &&
                   canon.Contains("if (exp >= -4 && exp < 16)", StringComparison.Ordinal) &&
                   canon.Contains("if (ch < 0x20)", StringComparison.Ordinal),
                "PairPort.Canonical.cs missing Python-exact CanonicalJson parity logic.");
        });

        run("SR22-2: ReviewPairPort pins lowercase SourceHash, non-string ExpectedFingerprint, 1e30 Render, and exact SHA-256 digests", () =>
        {
            string rev = ReadRepo("tools/ScenarioBank/Src/ReviewPairPort.cs");
            Assert(rev.Contains("(rowFpNode == null || rowFp != null) &&", StringComparison.Ordinal) &&
                   rev.Contains("string.Equals(rowSha.ToLowerInvariant(), PairPort.AsString(review[\"SourceHash\"]), StringComparison.Ordinal)", StringComparison.Ordinal) &&
                   rev.Contains("private static bool IsTruthyGuid(JsonNode? node)", StringComparison.Ordinal) &&
                   rev.Contains("SafeDecLimit", StringComparison.Ordinal) &&
                   rev.Contains("TrimFracZeros(", StringComparison.Ordinal) &&
                   rev.Contains("8706b5798a29d65739b3d1bbb1d009f87d005c71c8130c5353c4990c15ddfec8", StringComparison.Ordinal) &&
                   rev.Contains("bf32f56236899e13ef54db875d136c6cbcc65244464829c54911aa9069b0ae25", StringComparison.Ordinal) &&
                   rev.Contains("f7bf9231f88f0ed72a3e79c10f0c27cc1769f8d09f9b7169df9cf51b750d4b5c", StringComparison.Ordinal) &&
                   rev.Contains("e3d2928207709a941b09283524faa25705d986ac4db1a22a2b828cd4f401e54a", StringComparison.Ordinal) &&
                   rev.Contains("SR-22 ReviewPairPort parity failed", StringComparison.Ordinal),
                "ReviewPairPort.cs missing one or more SR-22 parity fixes or SHA-256 pins.");
        });

        run("SR22-3: Line caps, pure LF, zero UTF-8 BOM, lexical brace balance, and strict purity", () =>
        {
            var checks = new (string Rel, int MaxLines)[]
            {
                ("tools/ScenarioBank/Src/PairPort.cs", 500),
                ("tools/ScenarioBank/Src/PairPort.Canonical.cs", 500),
                ("tools/ScenarioBank/Src/ReviewPairPort.cs", 500),
                ("src/HumankindArena.Orchestrator/Tests/SR22EarlyProgressTests.cs", 1000)
            };
            string[] banned =
            {
                "?" + "? 0",
                "?" + "? int.MaxValue",
                "GetValueOrDefault" + "()",
                "sk-" + "st-"
            };
            var negOneAssign = new Regex(@"(?<![=!<>])=" + @"\s*-1\b");
            var emptyCatch = new Regex(@"catch\s*(?:\([^)]*\))?\s*\{\s*\}");
            string root = FindRepoRoot();

            foreach (var (rel, maxLines) in checks)
            {
                string full = Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar));
                byte[] bytes = File.ReadAllBytes(full);
                Assert(!(bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF),
                    $"{rel} must not contain a UTF-8 BOM.");
                string text = File.ReadAllText(full);
                Assert(!text.Contains("\r", StringComparison.Ordinal), $"{rel} must use pure LF.");
                int lineCount = text.Split('\n').Length - (text.EndsWith("\n", StringComparison.Ordinal) ? 1 : 0);
                Assert(lineCount <= maxLines, $"{rel} has {lineCount} lines, exceeding cap {maxLines}.");
                Assert(CheckBraceBalance(text) == 0, $"{rel} has unbalanced braces.");
                foreach (string token in banned)
                    Assert(!text.Contains(token, StringComparison.Ordinal), $"{rel} contains banned token {token}.");
                Assert(!negOneAssign.IsMatch(text), $"{rel} contains banned -1 assignment.");
                Assert(!emptyCatch.IsMatch(text), $"{rel} contains empty catch block.");
            }
        });
    }

    private static string ReadRepo(string relPath) =>
        File.ReadAllText(Path.Combine(FindRepoRoot(), relPath.Replace('/', Path.DirectorySeparatorChar)));

    private static int CheckBraceBalance(string s)
    {
        int depth = 0, i = 0, n = s.Length;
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
                else if (ch == '"')
                {
                    if (verbatim && i + 1 < n && s[i + 1] == '"') i += 2;
                    else { i++; return; }
                }
                else if (!verbatim && ch == '\\') i += 2;
                else i++;
            }
        }
        while (i < n)
        {
            char c = s[i];
            if (c == '/' && i + 1 < n && s[i + 1] == '/') { while (i < n && s[i] != '\n') i++; }
            else if (c == '/' && i + 1 < n && s[i + 1] == '*')
            {
                i += 2;
                while (i + 1 < n && !(s[i] == '*' && s[i + 1] == '/')) i++;
                i += 2;
            }
            else if ((c == '$' && i + 1 < n && s[i + 1] == '"') ||
                     (c == '$' && i + 2 < n && s[i + 1] == '@' && s[i + 2] == '"') ||
                     (c == '@' && i + 2 < n && s[i + 1] == '$' && s[i + 2] == '"'))
            {
                bool verbatim = (i + 1 < n && s[i + 1] == '@') || c == '@';
                i += verbatim ? 3 : 2;
                ScanInterpolatedText(verbatim);
            }
            else if (c == '@' && i + 1 < n && s[i + 1] == '"')
            {
                i += 2;
                while (i < n)
                {
                    if (s[i] == '"') { if (i + 1 < n && s[i + 1] == '"') i += 2; else { i++; break; } }
                    else i++;
                }
            }
            else if (c == '"' || c == '\'')
            {
                char q = c;
                i++;
                while (i < n) { if (s[i] == '\\') i += 2; else if (s[i] == q) { i++; break; } else i++; }
            }
            else if (c == '{') { depth++; i++; }
            else if (c == '}')
            {
                depth--;
                i++;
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
            if (File.Exists(Path.Combine(dir.FullName, "HumankindLLMArena.sln")) &&
                Directory.Exists(Path.Combine(dir.FullName, "src")))
                return dir.FullName;
        }
        throw new DirectoryNotFoundException("Could not locate HumankindLLMArena.sln from " + AppContext.BaseDirectory);
    }

    private static void Assert(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException("SR22EarlyProgress assertion failed: " + message);
    }
}
