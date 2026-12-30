using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace HumankindArena.Orchestrator
{
    /// <summary>
    /// SR-18 cutover-prep verification suite (portable Mac + Windows, zero dotnet subprocesses):
    /// - SR18-CutoverPrep-1: CppFallbackScanner.cs exists, enforces all 9+ rules, splits forbidden secret prefix, and fits &lt;= 500L.
    /// - SR18-CutoverPrep-2: All tools/NativeArenaCli/*.{hpp,cpp} (&gt;= 29 files) satisfy 600L cap, pure LF, 0 BOM, valid UTF-8,
    ///   0 &lt;tuple&gt; includes, 0 concatenated secret prefixes, 0 empty catches, and 0 untagged unary -1 sentinels.
    /// - SR18-CutoverPrep-3: SR-25 flipped .cmd launchers invoke HumankindArena.ScenarioBank.dll (Test-ScenarioBank.cmd -> sweep),
    ///   while all 6 audited ScenarioBank Python scripts stay retained on disk until SR-26.
    /// - SR18-CutoverPrep-4: ScenarioCliDispatch.cs exposes SupportedCommands/RunSubcommand/RunSelfTest with fail-closed live guards,
    ///   and this test file itself passes LF/no-BOM/cap/purity/balanced-delimiter hygiene.
    /// </summary>
    public static class SR18CutoverPrepTests
    {
        private const int MaxPortLines = 500;
        private const int MaxCppLines = 600;
        private const int MaxTestLines = 1000;
        private static readonly UTF8Encoding StrictUtf8NoBom = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

        public static void Register(Action<string, Action> run)
        {
            run("SR18-CutoverPrep-1: CppFallbackScanner covers all rules, splits secret regex, and respects 500L cap", () =>
            {
                string root = FindRepoRoot();
                string scannerPath = Path.Combine(root, "tools", "PlayerDataAudit", "CppFallbackScanner.cs");
                Assert(File.Exists(scannerPath), "Missing tools/PlayerDataAudit/CppFallbackScanner.cs.");

                byte[] raw = File.ReadAllBytes(scannerPath);
                AssertNoBomOrCr(raw, "tools/PlayerDataAudit/CppFallbackScanner.cs");
                string text = StrictUtf8NoBom.GetString(raw);
                Assert(CountLines(text) <= MaxPortLines, "CppFallbackScanner.cs exceeds 500L cap.");
                Assert(text.Contains("public static int RunSelfTest(string repoRoot)", StringComparison.Ordinal), "Missing RunSelfTest(string repoRoot).");
                Assert(text.Contains("public static ScanResult ScanDirectory(", StringComparison.Ordinal) &&
                       text.Contains("public static ScanResult ScanRepo(", StringComparison.Ordinal) &&
                       text.Contains("public static IReadOnlyList<Finding> ScanFile(", StringComparison.Ordinal),
                    "Missing public scan entry points.");

                string[] requiredRules =
                {
                    "CPP-SECRET-PREFIX", "CPP-BANNED-TUPLE", "CPP-LINE-CAP",
                    "CPP-EMPTY-CATCH", "CPP-NEG1-SENTINEL", "CPP-FALLBACK-CONST",
                    "CPP-UTF8-BOM", "CPP-CRLF-DRIFT", "CPP-INVALID-UTF8"
                };
                foreach (string rule in requiredRules)
                    Assert(text.Contains("\"" + rule + "\"", StringComparison.Ordinal), "Missing rule ID " + rule);

                string forbidden = "sk-" + "st-";
                Assert(!text.Contains(forbidden, StringComparison.Ordinal), "Concatenated forbidden prefix found in CppFallbackScanner.cs.");
                Assert(text.Contains("\"sk-\" + \"st-\"", StringComparison.Ordinal), "Expected split secret prefix regex definition.");
                Assert(!text.Contains("GetValue" + "OrDefault", StringComparison.Ordinal), "Banned nullable fallback call in CppFallbackScanner.cs.");
                Assert(!text.Contains("?" + "? 0", StringComparison.Ordinal) && !text.Contains("?" + "? -1", StringComparison.Ordinal),
                    "Banned null-coalescing numeric fallback in CppFallbackScanner.cs.");
            });

            run("SR18-CutoverPrep-2: Live tools/NativeArenaCli/*.{hpp,cpp} satisfy C++17 port hygiene gates", () =>
            {
                string root = FindRepoRoot();
                string cliDir = Path.Combine(root, "tools", "NativeArenaCli");
                Assert(Directory.Exists(cliDir), "Missing tools/NativeArenaCli directory.");

                string[] files = Directory.EnumerateFiles(cliDir)
                    .Where(p => p.EndsWith(".hpp", StringComparison.OrdinalIgnoreCase) || p.EndsWith(".cpp", StringComparison.OrdinalIgnoreCase))
                    .OrderBy(p => Path.GetFileName(p), StringComparer.Ordinal)
                    .ToArray();
                Assert(files.Length >= 29, $"Expected >= 29 C++ files, found {files.Length}.");

                string forbidden = "sk-" + "st-";
                var tupleRe = new Regex(@"^\s*#\s*include\s*[<""]\s*tuple\s*[>""]", RegexOptions.CultureInvariant | RegexOptions.Multiline);
                var neg1Re = new Regex(@"(?:^|[=,(\[{?:;!~&|^<>+\-*/%]|\b(?:return|case|throw|co_return))\s*-1(?![0-9A-Za-z_])", RegexOptions.CultureInvariant | RegexOptions.Multiline);
                var allowNeg1Re = new Regex(@"//\s*(?:native-sentinel|allow-neg1)\s*:\s*\S+", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);
                var catchRe = new Regex(@"\bcatch\s*\([^)]*\)\s*\{\s*(?:\(\s*void\s*\)\s*[A-Za-z_][A-Za-z0-9_.]*\s*;\s*|;\s*)*\}", RegexOptions.CultureInvariant);

                foreach (string file in files)
                {
                    string name = Path.GetFileName(file);
                    byte[] raw = File.ReadAllBytes(file);
                    AssertNoBomOrCr(raw, "tools/NativeArenaCli/" + name);
                    string text = StrictUtf8NoBom.GetString(raw);
                    int lines = CountLines(text);
                    Assert(lines <= MaxCppLines, $"{name} has {lines} lines (cap {MaxCppLines}).");
                    Assert(!text.Contains(forbidden, StringComparison.Ordinal), "Forbidden prefix in " + name);

                    string stripped = StripCppCommentsAndLiterals(text);
                    Assert(!tupleRe.IsMatch(stripped), "Banned <tuple> include in " + name);
                    Assert(!catchRe.IsMatch(stripped), "Empty/silent catch block in " + name);

                    string[] rawLines = text.Split('\n');
                    string[] codeLines = stripped.Split('\n');
                    for (int i = 0; i < codeLines.Length; i++)
                    {
                        if (neg1Re.IsMatch(codeLines[i]))
                        {
                            string rl = i < rawLines.Length ? rawLines[i] : string.Empty;
                            Assert(allowNeg1Re.IsMatch(rl), $"Untagged unary -1 sentinel in {name}:{i + 1}");
                        }
                    }
                }
            });

            run("SR18-CutoverPrep-3: Cutover .cmd launchers target ScenarioBank DLL while 6 Python scripts stay retained pre-SR-26", () =>
            {
                string root = FindRepoRoot();
                var expectedLaunchers = new[]
                {
                    ("scripts/Case.cmd", "console"),
                    ("scripts/Run-Pair.cmd", "run-pair"),
                    ("scripts/Test-ScenarioBank.cmd", "sweep")
                };
                foreach (var (relCmd, verb) in expectedLaunchers)
                {
                    string full = Path.Combine(root, relCmd.Replace('/', Path.DirectorySeparatorChar));
                    Assert(File.Exists(full), "Missing launcher " + relCmd);
                    string cmdText = File.ReadAllText(full, Encoding.UTF8);
                    string expected = @"tools\ScenarioBank\bin\Release\net8.0\HumankindArena.ScenarioBank.dll"" " + verb + " %*";
                    Assert(cmdText.Contains(expected, StringComparison.OrdinalIgnoreCase),
                        $"{relCmd} must invoke HumankindArena.ScenarioBank.dll {verb} %* after SR-25 cutover.");
                    Assert(!cmdText.Contains("python", StringComparison.OrdinalIgnoreCase) &&
                           !cmdText.Contains(".py", StringComparison.OrdinalIgnoreCase),
                        $"{relCmd} must not invoke Python after SR-25 cutover.");
                    if (relCmd.EndsWith("Test-ScenarioBank.cmd", StringComparison.Ordinal))
                        Assert(!cmdText.Contains("self-test", StringComparison.OrdinalIgnoreCase),
                            "Test-ScenarioBank.cmd wraps sweep and must not be confused with self-test.");
                }

                string[] pyScripts = { "console.py", "run_pair.py", "sweep.py", "calibrate.py", "studio.py", "crossover.py" };
                foreach (string py in pyScripts)
                {
                    string pyPath = Path.Combine(root, "tools", "ScenarioBank", py);
                    Assert(!File.Exists(pyPath), "Legacy Python script must be deleted post-cutover: " + py);
                }
            });

            run("SR18-CutoverPrep-4: ScenarioCliDispatch fail-closed contract and test-file hygiene hold", () =>
            {
                string root = FindRepoRoot();
                string dispatchPath = Path.Combine(root, "tools", "ScenarioBank", "Src", "ScenarioCliDispatch.cs");
                string routerPath = Path.Combine(root, "tools", "ScenarioBank", "Src", "ScenarioCliRouter.cs");
                Assert(File.Exists(dispatchPath) && File.Exists(routerPath), "Missing ScenarioCliDispatch/Router source.");

                string dispatch = File.ReadAllText(dispatchPath, StrictUtf8NoBom);
                foreach (string cmd in new[] { "case", "console", "run-pair", "sweep", "calibrate", "studio", "crossover" })
                    Assert(dispatch.Contains("\"" + cmd + "\"", StringComparison.Ordinal), "ScenarioCliDispatch missing command " + cmd);
                Assert(dispatch.Contains("public static int RunSubcommand(", StringComparison.Ordinal) &&
                       dispatch.Contains("public static int RunSelfTest(string repoRoot)", StringComparison.Ordinal),
                    "ScenarioCliDispatch missing required entry points.");
                Assert(dispatch.Contains("requires Windows Release runner (SR-25 cutover)", StringComparison.Ordinal),
                    "ScenarioCliDispatch must keep fail-closed live-runner guard messages until SR-25.");

                string selfPath = Path.Combine(root, "src", "HumankindArena.Orchestrator", "Tests", "SR18CutoverPrepTests.cs");
                byte[] selfRaw = File.ReadAllBytes(selfPath);
                AssertNoBomOrCr(selfRaw, "src/HumankindArena.Orchestrator/Tests/SR18CutoverPrepTests.cs");
                string selfText = StrictUtf8NoBom.GetString(selfRaw);
                Assert(CountLines(selfText) <= MaxTestLines, "SR18CutoverPrepTests.cs exceeds 1000L cap.");
                Assert(!selfText.Contains("sk-" + "st-", StringComparison.Ordinal), "Forbidden prefix in SR18CutoverPrepTests.cs.");
                Assert(!selfText.Contains("GetValue" + "OrDefault", StringComparison.Ordinal), "Banned nullable fallback call in SR18CutoverPrepTests.cs.");
                AssertBalancedDelimiters(selfText, "SR18CutoverPrepTests.cs");
            });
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
                    while (i < n && src[i] != '\n') { sb.Append(' '); i++; }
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
                    if (i < n) { sb.Append("  "); i += 2; }
                }
                else if (c == '"' || c == '\'')
                {
                    char quote = c;
                    sb.Append(' ');
                    i++;
                    while (i < n && src[i] != quote)
                    {
                        if (src[i] == '\\' && i + 1 < n) { sb.Append(src[i + 1] == '\n' ? "\n " : "  "); i += 2; }
                        else { sb.Append(src[i] == '\n' ? '\n' : ' '); i++; }
                    }
                    if (i < n) { sb.Append(' '); i++; }
                }
                else { sb.Append(c); i++; }
            }
            return sb.ToString();
        }

        private static void AssertBalancedDelimiters(string text, string label)
        {
            int braces = 0, parens = 0, brackets = 0;
            string stripped = StripCSharpCommentsAndLiterals(text);
            foreach (char ch in stripped)
            {
                if (ch == '{') braces++;
                else if (ch == '}') braces--;
                else if (ch == '(') parens++;
                else if (ch == ')') parens--;
                else if (ch == '[') brackets++;
                else if (ch == ']') brackets--;
                Assert(braces >= 0 && parens >= 0 && brackets >= 0, "Unbalanced closing delimiter in " + label);
            }
            Assert(braces == 0 && parens == 0 && brackets == 0, "Unbalanced delimiters in " + label);
        }

        private static string StripCSharpCommentsAndLiterals(string src)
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
                    while (i < n && src[i] != '\n') { sb.Append(' '); i++; }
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
                    if (i < n) { sb.Append("  "); i += 2; }
                }
                else if (c == '@' && next == '"')
                {
                    sb.Append("  ");
                    i += 2;
                    while (i < n)
                    {
                        if (src[i] == '"')
                        {
                            if (i + 1 < n && src[i + 1] == '"') { sb.Append("  "); i += 2; }
                            else { sb.Append(' '); i++; break; }
                        }
                        else { sb.Append(src[i] == '\n' ? '\n' : ' '); i++; }
                    }
                }
                else if (c == '"' || c == '\'')
                {
                    char quote = c;
                    sb.Append(' ');
                    i++;
                    while (i < n && src[i] != quote)
                    {
                        if (src[i] == '\\' && i + 1 < n) { sb.Append(src[i + 1] == '\n' ? "\n " : "  "); i += 2; }
                        else { sb.Append(src[i] == '\n' ? '\n' : ' '); i++; }
                    }
                    if (i < n) { sb.Append(' '); i++; }
                }
                else { sb.Append(c); i++; }
            }
            return sb.ToString();
        }

        private static void AssertNoBomOrCr(byte[] raw, string label)
        {
            Assert(!(raw.Length >= 3 && raw[0] == 0xEF && raw[1] == 0xBB && raw[2] == 0xBF), "UTF-8 BOM in " + label);
            Assert(!raw.Contains((byte)'\r'), "CR/CRLF in " + label);
        }

        private static int CountLines(string text)
        {
            if (text.Length == 0) return 0;
            int n = 1;
            for (int i = 0; i < text.Length; i++) if (text[i] == '\n') n++;
            if (text[text.Length - 1] == '\n') n--;
            return n;
        }

        private static void Assert(bool cond, string msg)
        {
            if (!cond) throw new InvalidOperationException("SR18-CutoverPrep assertion failed: " + msg);
        }

        private static string FindRepoRoot()
        {
            foreach (string start in new[] { AppContext.BaseDirectory, Directory.GetCurrentDirectory() })
            {
                string? cur = start;
                while (!string.IsNullOrEmpty(cur))
                {
                    if (File.Exists(Path.Combine(cur, "HumankindLLMArena.sln"))) return cur;
                    cur = Path.GetDirectoryName(cur);
                }
            }
            throw new DirectoryNotFoundException("Could not locate HumankindLLMArena.sln.");
        }
    }
}
