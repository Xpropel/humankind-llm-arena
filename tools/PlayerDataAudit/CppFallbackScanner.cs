using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

/// <summary>
/// Scans tools/NativeArenaCli/*.{hpp,cpp} for C++17 port hygiene violations:
/// forbidden secret prefixes, banned &lt;tuple&gt; includes, 600-line file cap drift,
/// empty/silent catch swallows, untagged unary -1 sentinels, untagged hardcoded
/// numeric fallback constants, UTF-8 BOM, CRLF/CR drift, and invalid UTF-8 bytes.
/// </summary>
public static class CppFallbackScanner
{
    public const int MaxLineCount = 600;
    public const string RuleSecretPrefix = "CPP-SECRET-PREFIX";
    public const string RuleBannedTuple = "CPP-BANNED-TUPLE";
    public const string RuleLineCap = "CPP-LINE-CAP";
    public const string RuleEmptyCatch = "CPP-EMPTY-CATCH";
    public const string RuleNeg1Sentinel = "CPP-NEG1-SENTINEL";
    public const string RuleFallbackConst = "CPP-FALLBACK-CONST";
    public const string RuleUtf8Bom = "CPP-UTF8-BOM";
    public const string RuleCrlfDrift = "CPP-CRLF-DRIFT";
    public const string RuleInvalidUtf8 = "CPP-INVALID-UTF8";
    public const string RuleSymlink = "CPP-SYMLINK";

    public sealed record Finding(string RuleId, string File, int Line, string Detail);

    public sealed record ScanResult(int FilesScanned, IReadOnlyList<Finding> Findings)
    {
        public bool IsClean => Findings.Count == 0;
    }

    private static readonly UTF8Encoding StrictUtf8NoBom = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);
    private static readonly Regex SkStPrefixRegex = new(Regex.Escape("sk-" + "st-"), RegexOptions.CultureInvariant);
    private static readonly Regex LongSkTokenRegex = new(@"(?<![A-Za-z0-9_-])sk-[A-Za-z0-9_-]{20,}", RegexOptions.CultureInvariant);
    private static readonly Regex TupleIncludeRegex = new(@"\A\s*#\s*include\s*[<""]\s*tuple\s*[>""]", RegexOptions.CultureInvariant);
    private static readonly Regex IncludeDirectiveRegex = new(@"\A\s*#\s*include\b", RegexOptions.CultureInvariant);
    private static readonly Regex CatchHeaderRegex = new(@"\bcatch\s*\([^)]*\)\s*\{", RegexOptions.CultureInvariant);
    private static readonly Regex SilentVoidCastRegex = new(@"\A\s*(?:\(\s*void\s*\)\s*[A-Za-z_][A-Za-z0-9_.]*\s*;\s*|;\s*)*\z", RegexOptions.CultureInvariant);
    private static readonly Regex Neg1UnaryRegex = new(@"(?:\A|[=,(\[{?:;!~&|^<>+\-*/%]|\b(?:return|case|throw|co_return))\s*-1(?![0-9A-Za-z_])", RegexOptions.CultureInvariant);
    private static readonly Regex ValueOrConstRegex = new(@"\.value_or\s*\(\s*(-?[1-9][0-9]*|-?\d+\.\d+)\s*\)", RegexOptions.CultureInvariant);
    private static readonly Regex FallbackAssignRegex = new(@"\b(?:fallback|default)_[A-Za-z0-9_]*\s*=\s*(-?[1-9][0-9]*|-?\d+\.\d+)(?![A-Za-z0-9_])", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);
    private static readonly Regex TernaryConstRegex = new(@"\?[^:;\n]+:\s*(-?[1-9][0-9]*|-?\d+\.\d+)(?![A-Za-z0-9_])", RegexOptions.CultureInvariant);
    private static readonly Regex ExitCodeTernaryRegex = new(@"(?:\breturn\s+[^:;\n]+\?\s*0\s*:\s*1\s*;|\bout_exit\s*=\s*WIFEXITED\([^)]*\)\s*\?\s*WEXITSTATUS\([^)]*\)\s*:\s*1\s*;)", RegexOptions.CultureInvariant);
    private static readonly Regex AllowSentinelTagRegex = new(@"//\s*(?:native-sentinel|allow-neg1)\s*:\s*\S+", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);
    private static readonly Regex AllowFallbackTagRegex = new(@"//\s*(?:fallback-allow|allow-fallback)\s*:\s*\S+", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);

    public static ScanResult ScanRepo(string repoRoot, IReadOnlySet<string>? allowlist = null)
    {
        string targetDir = Path.Combine(Path.GetFullPath(repoRoot), "tools", "NativeArenaCli");
        return ScanDirectory(targetDir, allowlist);
    }

    public static ScanResult ScanDirectory(string dirPath, IReadOnlySet<string>? allowlist = null)
    {
        string fullDir = Path.GetFullPath(dirPath);
        if (!Directory.Exists(fullDir))
            throw new DirectoryNotFoundException("NativeArenaCli directory not found: " + fullDir);

        string[] files = Directory.EnumerateFiles(fullDir)
            .Where(IsCppSourceFile)
            .OrderBy(p => Path.GetFileName(p), StringComparer.Ordinal)
            .ToArray();

        var findings = new List<Finding>();
        foreach (string file in files)
        {
            string rel = Path.GetFileName(file);
            findings.AddRange(ScanFile(file, rel, allowlist));
        }
        return new ScanResult(files.Length, findings);
    }

    public static IReadOnlyList<Finding> ScanFile(string filePath, string displayPath, IReadOnlySet<string>? allowlist = null)
    {
        var findings = new List<Finding>();
        void Emit(string ruleId, int line, string detail)
        {
            if (IsAllowlisted(allowlist, displayPath, line, ruleId))
                return;
            findings.Add(new Finding(ruleId, displayPath, line, detail));
        }

        var attrs = File.GetAttributes(filePath);
        if ((attrs & FileAttributes.ReparsePoint) != 0)
        {
            Emit(RuleSymlink, 1, "Symlink/reparse point is disallowed under NativeArenaCli.");
            return findings;
        }

        byte[] raw = File.ReadAllBytes(filePath);
        bool hasBom = raw.Length >= 3 && raw[0] == 0xEF && raw[1] == 0xBB && raw[2] == 0xBF;
        if (hasBom)
            Emit(RuleUtf8Bom, 1, "UTF-8 BOM detected; pure UTF-8 without BOM is required.");

        for (int i = 0; i < raw.Length; i++)
        {
            if (raw[i] == (byte)'\r')
            {
                int crLine = CountLinesUpToByte(raw, i);
                Emit(RuleCrlfDrift, crLine, "CR/CRLF byte detected; pure LF is required.");
                break;
            }
        }

        string text;
        try
        {
            int offset = hasBom ? 3 : 0;
            text = StrictUtf8NoBom.GetString(raw, offset, raw.Length - offset);
        }
        catch (DecoderFallbackException ex)
        {
            Emit(RuleInvalidUtf8, 1, "Invalid UTF-8 byte sequence: " + ex.Message);
            return findings;
        }

        string normalized = text.Replace("\r\n", "\n").Replace('\r', '\n');
        int lineCount = CountLines(normalized);
        if (lineCount > MaxLineCount)
            Emit(RuleLineCap, lineCount, $"File has {lineCount} lines (cap {MaxLineCount}).");

        string[] rawLines = SplitLines(normalized);
        string stripped = StripCppCommentsAndLiterals(normalized);
        string[] codeLines = SplitLines(stripped);

        for (int idx = 0; idx < rawLines.Length; idx++)
        {
            int lineNo = idx + 1;
            string rawLine = rawLines[idx];
            string codeLine = idx < codeLines.Length ? codeLines[idx] : string.Empty;

            if (SkStPrefixRegex.IsMatch(rawLine) || LongSkTokenRegex.IsMatch(rawLine))
                Emit(RuleSecretPrefix, lineNo, "Forbidden API key prefix/token pattern detected.");

            if (IncludeDirectiveRegex.IsMatch(codeLine) && TupleIncludeRegex.IsMatch(rawLine))
                Emit(RuleBannedTuple, lineNo, "Banned <tuple> include detected.");

            if (Neg1UnaryRegex.IsMatch(codeLine) && !AllowSentinelTagRegex.IsMatch(rawLine))
                Emit(RuleNeg1Sentinel, lineNo, "Untagged unary -1 sentinel; tag with '// native-sentinel: <reason>' or return typed optional/bool.");

            if (!AllowFallbackTagRegex.IsMatch(rawLine))
            {
                if (ValueOrConstRegex.IsMatch(codeLine))
                    Emit(RuleFallbackConst, lineNo, "Untagged numeric .value_or(...) fallback constant.");
                else if (FallbackAssignRegex.IsMatch(codeLine))
                    Emit(RuleFallbackConst, lineNo, "Untagged fallback_/default_ numeric constant assignment.");
                else if (TernaryConstRegex.IsMatch(codeLine) && !ExitCodeTernaryRegex.IsMatch(codeLine))
                    Emit(RuleFallbackConst, lineNo, "Untagged ternary numeric fallback constant.");
            }
        }

        ScanEmptyCatches(stripped, Emit);
        return findings;
    }

    private static void ScanEmptyCatches(string strippedCode, Action<string, int, string> emit)
    {
        foreach (Match m in CatchHeaderRegex.Matches(strippedCode))
        {
            int openBrace = m.Index + m.Length - 1;
            int closeBrace = FindMatchingBrace(strippedCode, openBrace);
            if (closeBrace < 0)
                continue;
            string body = strippedCode.Substring(openBrace + 1, closeBrace - openBrace - 1);
            if (SilentVoidCastRegex.IsMatch(body))
            {
                int lineNo = CountLinesBeforeIndex(strippedCode, m.Index);
                emit(RuleEmptyCatch, lineNo, "Empty or silent-swallow catch block detected.");
            }
        }
    }

    private static int FindMatchingBrace(string text, int openIndex)
    {
        int depth = 0;
        for (int i = openIndex; i < text.Length; i++)
        {
            if (text[i] == '{') depth++;
            else if (text[i] == '}')
            {
                depth--;
                if (depth == 0) return i;
            }
        }
        return -1; // native-sentinel: private parser helper for unmatched brace
    }

    private static string StripCppCommentsAndLiterals(string src)
    {
        var sb = new StringBuilder(src.Length);
        int i = 0;
        int n = src.Length;
        while (i < n)
        {
            char c = src[i];
            char next = i + 1 < n ? src[i + 1] : '\0';
            if (c == '/' && next == '/')
            {
                sb.Append("  ");
                i += 2;
                while (i < n && src[i] != '\n')
                {
                    sb.Append(' ');
                    i++;
                }
            }
            else if (c == '/' && next == '*')
            {
                sb.Append("  ");
                i += 2;
                while (i < n && !(src[i] == '*' && i + 1 < n && src[i + 1] == '/'))
                {
                    sb.Append(src[i] == '\n' ? '\n' : ' ');
                    i++;
                }
                if (i < n)
                {
                    sb.Append("  ");
                    i += 2;
                }
            }
            else if (c == '"' || c == '\'')
            {
                char quote = c;
                sb.Append(' ');
                i++;
                while (i < n && src[i] != quote)
                {
                    if (src[i] == '\\' && i + 1 < n)
                    {
                        sb.Append(src[i + 1] == '\n' ? "\n " : "  ");
                        i += 2;
                    }
                    else
                    {
                        sb.Append(src[i] == '\n' ? '\n' : ' ');
                        i++;
                    }
                }
                if (i < n)
                {
                    sb.Append(' ');
                    i++;
                }
            }
            else
            {
                sb.Append(c);
                i++;
            }
        }
        return sb.ToString();
    }

    private static bool IsCppSourceFile(string path)
    {
        string ext = Path.GetExtension(path);
        return ext.Equals(".hpp", StringComparison.OrdinalIgnoreCase) ||
               ext.Equals(".cpp", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsAllowlisted(IReadOnlySet<string>? allowlist, string file, int line, string ruleId)
    {
        if (allowlist == null || allowlist.Count == 0)
            return false;
        return allowlist.Contains(file + ":" + line + ":" + ruleId) ||
               allowlist.Contains(file + ":" + ruleId);
    }

    private static int CountLines(string lfText)
    {
        if (lfText.Length == 0) return 0;
        int count = 1;
        for (int i = 0; i < lfText.Length; i++)
            if (lfText[i] == '\n') count++;
        if (lfText[lfText.Length - 1] == '\n') count--;
        return count;
    }

    private static string[] SplitLines(string lfText)
    {
        if (lfText.Length == 0) return Array.Empty<string>();
        string[] lines = lfText.Split('\n');
        if (lines.Length > 0 && lines[lines.Length - 1].Length == 0)
            Array.Resize(ref lines, lines.Length - 1);
        return lines;
    }

    private static int CountLinesUpToByte(byte[] raw, int index)
    {
        int line = 1;
        for (int i = 0; i < index; i++)
            if (raw[i] == (byte)'\n') line++;
        return line;
    }

    private static int CountLinesBeforeIndex(string text, int index)
    {
        int line = 1;
        for (int i = 0; i < index && i < text.Length; i++)
            if (text[i] == '\n') line++;
        return line;
    }

    public static int RunSelfTest(string repoRoot)
    {
        static void Check(bool ok, string msg)
        {
            if (!ok) throw new InvalidOperationException("CppFallbackScanner self-test failed: " + msg);
        }

        // 1. Live repository tools/NativeArenaCli/*.{hpp,cpp} must pass with 0 findings.
        ScanResult live = ScanRepo(repoRoot);
        Check(live.FilesScanned >= 29, $"Expected >= 29 C++ files in tools/NativeArenaCli, found {live.FilesScanned}.");
        if (!live.IsClean)
        {
            string first = string.Join("; ", live.Findings.Take(5).Select(f => $"{f.RuleId}@{f.File}:{f.Line}"));
            throw new InvalidOperationException($"Live NativeArenaCli scan failed ({live.Findings.Count} finding(s)): {first}");
        }

        // 2. Temp-dir clean and violating fixtures.
        string tmp = Path.Combine(Path.GetTempPath(), "cpp_fallback_selftest_" + Guid.NewGuid().ToString("N"));
        string cleanDir = Path.Combine(tmp, "clean");
        string badDir = Path.Combine(tmp, "bad");
        Directory.CreateDirectory(cleanDir);
        Directory.CreateDirectory(badDir);
        try
        {
            string skA = "sk-";
            string skB = "st-";
            string cleanHpp =
                "#pragma once\n" +
                "// #include <tuple> is banned in code\n" +
                "#include <cstdint>\n" +
                "int helper(int n);\n";
            string cleanCpp =
                "#include \"clean.hpp\"\n" +
                "int helper(int n) {\n" +
                "    int last = n - 1;\n" +
                "    int tagged_sentinel = -1; // native-sentinel: explicit unset index\n" +
                "    int tagged_fb = 42; // fallback-allow: explicit fixture constant\n" +
                "    const char* detector = \"" + skA + "\" \"" + skB + "\";\n" +
                "    (void)tagged_sentinel; (void)tagged_fb; (void)detector;\n" +
                "    return last == 0 ? 0 : 1;\n" +
                "}\n";
            File.WriteAllBytes(Path.Combine(cleanDir, "clean.hpp"), StrictUtf8NoBom.GetBytes(cleanHpp));
            File.WriteAllBytes(Path.Combine(cleanDir, "clean.cpp"), StrictUtf8NoBom.GetBytes(cleanCpp));
            ScanResult cleanRes = ScanDirectory(cleanDir);
            Check(cleanRes.FilesScanned == 2 && cleanRes.IsClean,
                "Clean fixture expected 0 findings, got " + string.Join(", ", cleanRes.Findings.Select(f => $"{f.RuleId}@{f.File}:{f.Line}")));

            // Violating fixtures across all rule IDs.
            string secretCpp = "const char* bad = \"" + skA + skB + "FIXTURE_ONLY_0001\";\n" +
                               "const char* long_tok = \"" + skA + "ABCDEFGHIJKLMNOPQRSTUVWX\";\n";
            string tupleHpp = "#  include <tuple>\n#include \"tuple\"\n";
            var capBuilder = new StringBuilder();
            for (int i = 1; i <= MaxLineCount + 1; i++)
                capBuilder.Append("int v").Append(i).Append(" = 0;\n");
            string catchCpp =
                "void f() {\n" +
                "  try { } catch (...) " + "{ }\n" +
                "  try { } catch (const int& e) {\n" +
                "    /* silently ignored */\n" +
                "    (void)e;\n" +
                "  }\n" +
                "}\n";
            string fallbackCpp =
                "int bad_ret() { return -1; }\n" +
                "int bad_vo(int x) { return opt.value_or(77); }\n" +
                "int fallback_timeout_ms = 500;\n" +
                "int bad_tern(bool ok, int v) { return ok ? v : 99; }\n";
            byte[] bomBytes = new byte[] { 0xEF, 0xBB, 0xBF }.Concat(StrictUtf8NoBom.GetBytes("int bom = 0;\n")).ToArray();
            byte[] crlfBytes = StrictUtf8NoBom.GetBytes("int cr = 0;\r\nint lf = 0;\n");
            byte[] invalidUtf8Bytes = new byte[] { 0x69, 0x6E, 0x74, 0x20, 0xFF, 0xFE, 0x0A };

            File.WriteAllBytes(Path.Combine(badDir, "secret.cpp"), StrictUtf8NoBom.GetBytes(secretCpp));
            File.WriteAllBytes(Path.Combine(badDir, "tuple.hpp"), StrictUtf8NoBom.GetBytes(tupleHpp));
            File.WriteAllBytes(Path.Combine(badDir, "cap.cpp"), StrictUtf8NoBom.GetBytes(capBuilder.ToString()));
            File.WriteAllBytes(Path.Combine(badDir, "catch.cpp"), StrictUtf8NoBom.GetBytes(catchCpp));
            File.WriteAllBytes(Path.Combine(badDir, "fallback.cpp"), StrictUtf8NoBom.GetBytes(fallbackCpp));
            File.WriteAllBytes(Path.Combine(badDir, "bom.hpp"), bomBytes);
            File.WriteAllBytes(Path.Combine(badDir, "crlf.cpp"), crlfBytes);
            File.WriteAllBytes(Path.Combine(badDir, "utf8.cpp"), invalidUtf8Bytes);

            ScanResult badRes = ScanDirectory(badDir);
            Check(badRes.FilesScanned == 8, "Bad fixture expected 8 files scanned.");
            Check(badRes.Findings.Count(f => f.RuleId == RuleSecretPrefix) == 2, "Expected 2 secret prefix findings.");
            Check(badRes.Findings.Count(f => f.RuleId == RuleBannedTuple) == 2, "Expected 2 <tuple> findings.");
            Check(badRes.Findings.Count(f => f.RuleId == RuleLineCap) == 1, "Expected 1 line-cap finding.");
            Check(badRes.Findings.Count(f => f.RuleId == RuleEmptyCatch) == 2, "Expected 2 empty-catch findings.");
            Check(badRes.Findings.Count(f => f.RuleId == RuleNeg1Sentinel) == 1, "Expected 1 untagged -1 sentinel finding.");
            Check(badRes.Findings.Count(f => f.RuleId == RuleFallbackConst) == 3, "Expected 3 fallback-const findings.");
            Check(badRes.Findings.Count(f => f.RuleId == RuleUtf8Bom) == 1, "Expected 1 UTF-8 BOM finding.");
            Check(badRes.Findings.Count(f => f.RuleId == RuleCrlfDrift) == 1, "Expected 1 CRLF finding.");
            Check(badRes.Findings.Count(f => f.RuleId == RuleInvalidUtf8) == 1, "Expected 1 invalid UTF-8 finding.");

            // 3. Explicit allowlist suppresses only the targeted file+rule pair.
            var allow = new HashSet<string>(StringComparer.Ordinal) { "tuple.hpp:" + RuleBannedTuple };
            ScanResult filtered = ScanDirectory(badDir, allow);
            Check(filtered.Findings.Count(f => f.RuleId == RuleBannedTuple) == 0, "Allowlist must suppress matching rule.");
            Check(filtered.Findings.Count(f => f.RuleId == RuleSecretPrefix) == 2, "Allowlist must not suppress unrelated rules.");

            Console.WriteLine($"CppFallbackScanner self-test: PASS (live={live.FilesScanned} clean, badControls=14/14, allowlist=OK)");
            return 0;
        }
        finally
        {
            if (Directory.Exists(tmp))
                Directory.Delete(tmp, recursive: true);
        }
    }
}
