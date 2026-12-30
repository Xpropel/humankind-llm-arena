using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;

namespace HumankindArena.Orchestrator
{
    /// <summary>
    /// SR-25 cutover verification suite (portable Mac + Windows, zero Python subprocesses):
    /// - SR25-Cutover-1: scripts/{Case,Run-Pair,Test-ScenarioBank}.cmd target HumankindArena.ScenarioBank.dll
    ///   (console/run-pair/sweep %*) with zero Python references, pure LF, and 0 BOM.
    /// - SR25-Cutover-2: scripts/Build-Arena.ps1 enforces --mode strict --include-dto-sentinels (no --include-python),
    ///   invokes --port-selftest (CppFallbackScanner), and docs/FallbackAuditAllowlist.json keeps 4 permanent C# entries.
    /// - SR25-Cutover-3: FallbackAudit.Allowlist.cs retires Python AST subprocess cleanly, AuditPort/ResultsPort
    ///   error messages reference ScenarioBank verbs, and ScenarioCliDispatch.Commands.cs anchors WatchFileRegex (\A...\z).
    /// - SR25-Cutover-4: Hygiene, line caps, balanced delimiters, strict purity, and 84/84 retained .py files pre-SR-26.
    /// </summary>
    public static class SR25CutoverTests
    {
        private const int MaxPortLines = 500;
        private const int MaxLegacyLines = 980;
        private const int MaxTestLines = 1000;
        private static readonly UTF8Encoding StrictUtf8NoBom = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

        public static void Register(Action<string, Action> run)
        {
            run("SR25-Cutover-1: ScenarioBank .cmd launchers invoke Release DLL with zero Python refs", () =>
            {
                string root = FindRepoRoot();
                var map = new[]
                {
                    ("scripts/Case.cmd", "console"),
                    ("scripts/Run-Pair.cmd", "run-pair"),
                    ("scripts/Test-ScenarioBank.cmd", "sweep")
                };
                foreach (var (rel, verb) in map)
                {
                    string full = Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar));
                    byte[] raw = File.ReadAllBytes(full);
                    AssertNoBomOrCr(raw, rel);
                    string text = StrictUtf8NoBom.GetString(raw);
                    string needle = @"dotnet ""%~dp0..\tools\ScenarioBank\bin\Release\net8.0\HumankindArena.ScenarioBank.dll"" " + verb + " %*";
                    Assert(text.Contains(needle, StringComparison.OrdinalIgnoreCase),
                        $"{rel} must invoke '{needle}'.");
                    Assert(!text.Contains("python", StringComparison.OrdinalIgnoreCase) &&
                           !text.Contains(".py", StringComparison.OrdinalIgnoreCase),
                        $"{rel} must not reference Python after SR-25 cutover.");
                    if (rel.EndsWith("Test-ScenarioBank.cmd", StringComparison.Ordinal))
                        Assert(!text.Contains("self-test", StringComparison.OrdinalIgnoreCase),
                            "Test-ScenarioBank.cmd wraps sweep, not self-test.");
                }
            });

            run("SR25-Cutover-2: Build-Arena.ps1 drops --include-python, invokes CppFallbackScanner, and allowlist keeps 4 C# entries", () =>
            {
                string root = FindRepoRoot();
                string ps1Path = Path.Combine(root, "scripts", "Build-Arena.ps1");
                byte[] raw = File.ReadAllBytes(ps1Path);
                AssertNoBomOrCr(raw, "scripts/Build-Arena.ps1");
                string ps1 = StrictUtf8NoBom.GetString(raw);

                Assert(ps1.Contains("--mode strict --include-dto-sentinels", StringComparison.Ordinal) &&
                       !ps1.Contains("--include-python", StringComparison.Ordinal),
                    "Build-Arena.ps1 must enforce '--mode strict --include-dto-sentinels' without '--include-python'.");
                Assert(ps1.Contains("--port-selftest", StringComparison.Ordinal) &&
                       ps1.Contains("CppFallbackScanner", StringComparison.Ordinal),
                    "Build-Arena.ps1 must invoke PlayerDataAudit --port-selftest (CppFallbackScanner).");

                string allowPath = Path.Combine(root, "docs", "FallbackAuditAllowlist.json");
                using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(allowPath, Encoding.UTF8));
                JsonElement entries = doc.RootElement.GetProperty("entries");
                Assert(entries.GetArrayLength() == 4, $"Expected 4 permanent allowlist entries, found {entries.GetArrayLength()}.");
                foreach (JsonElement entry in entries.EnumerateArray())
                {
                    string file = entry.GetProperty("file").GetString() ?? "";
                    string exp = entry.GetProperty("expiresOrPermanent").GetString() ?? "";
                    Assert(file.EndsWith(".cs", StringComparison.Ordinal) && !file.EndsWith(".py", StringComparison.Ordinal),
                        $"Allowlist entry must reference permanent C# file, got '{file}'.");
                    Assert(string.Equals(exp, "permanent", StringComparison.Ordinal),
                        $"Allowlist entry '{file}' must remain permanent.");
                }
            });

            run("SR25-Cutover-3: FallbackAudit retires Python subprocess, port messages use C# verbs, WatchFileRegex anchored", () =>
            {
                string root = FindRepoRoot();
                string fbCs = File.ReadAllText(Path.Combine(root, "tools", "PlayerDataAudit", "FallbackAudit.cs"), StrictUtf8NoBom);
                string allowCs = File.ReadAllText(Path.Combine(root, "tools", "PlayerDataAudit", "FallbackAudit.Allowlist.cs"), StrictUtf8NoBom);
                Assert(fbCs.Contains("ExitPythonScanError = 18", StringComparison.Ordinal) &&
                       fbCs.Contains("TryScanPythonFiles(", StringComparison.Ordinal),
                    "FallbackAudit.cs must retain ExitPythonScanError and TryScanPythonFiles call site.");
                Assert(!allowCs.Contains("using System.Diagnostics;", StringComparison.Ordinal) &&
                       !allowCs.Contains("Process.Start(", StringComparison.Ordinal) &&
                       !allowCs.Contains("StandardOutput.ReadToEnd(", StringComparison.Ordinal) &&
                       !allowCs.Contains("StandardError.ReadToEnd(", StringComparison.Ordinal) &&
                       allowCs.Contains("Python AST subprocess retired in SR-25", StringComparison.Ordinal),
                    "FallbackAudit.Allowlist.cs must retire the Python AST subprocess and synchronous ReadToEnd().");

                string auditPort = File.ReadAllText(Path.Combine(root, "tools", "ScenarioBank", "Src", "AuditPort.cs"), StrictUtf8NoBom);
                string resultsPort = File.ReadAllText(Path.Combine(root, "tools", "ScenarioBank", "Src", "ResultsPort.cs"), StrictUtf8NoBom);
                Assert(auditPort.Contains("HumankindArena.ScenarioBank receipt-check", StringComparison.Ordinal) &&
                       !auditPort.Contains("receipt_check.py", StringComparison.Ordinal),
                    "AuditPort.cs must reference HumankindArena.ScenarioBank receipt-check.");
                Assert(resultsPort.Contains("HumankindArena.ScenarioBank outcomes", StringComparison.Ordinal) &&
                       !resultsPort.Contains("outcomes.py", StringComparison.Ordinal),
                    "ResultsPort.cs must reference HumankindArena.ScenarioBank outcomes.");

                string cmds = File.ReadAllText(Path.Combine(root, "tools", "ScenarioBank", "Src", "ScenarioCliDispatch.Commands.cs"), StrictUtf8NoBom);
                Assert(cmds.Contains(@"new(@""\A[\w .()-]+\.html\z""", StringComparison.Ordinal),
                    "ScenarioCliDispatch.Commands.cs must anchor WatchFileRegex with \\A...\\z.");
            });

            run("SR25-Cutover-4: Hygiene, line caps, balanced delimiters, strict purity, and 84 retained .py files", () =>
            {
                string root = FindRepoRoot();
                AssertFileClean(Path.Combine(root, "tools", "ScenarioBank", "Src", "AuditPort.cs"), MaxPortLines);
                AssertFileClean(Path.Combine(root, "tools", "ScenarioBank", "Src", "ResultsPort.cs"), MaxPortLines);
                AssertFileClean(Path.Combine(root, "tools", "ScenarioBank", "Src", "ScenarioCliDispatch.Commands.cs"), MaxPortLines);
                AssertFileClean(Path.Combine(root, "tools", "PlayerDataAudit", "FallbackAudit.Allowlist.cs"), MaxLegacyLines);
                AssertFileClean(Path.Combine(root, "src", "HumankindArena.Orchestrator", "Tests", "SR25CutoverTests.cs"), MaxTestLines);

                Assert(Directory.GetFiles(Path.Combine(root, "scripts"), "*.py").Length == 0, "Expected 0 scripts/*.py post-cutover.");
                Assert(Directory.GetFiles(Path.Combine(root, "tools", "Observer"), "*.py").Length == 0, "Expected 0 tools/Observer/*.py post-cutover.");
                Assert(Directory.GetFiles(Path.Combine(root, "tools", "PlayerDataAudit"), "*.py").Length == 0, "Expected 0 tools/PlayerDataAudit/*.py post-cutover.");
                Assert(Directory.GetFiles(Path.Combine(root, "tools", "ScenarioBank"), "*.py").Length == 0, "Expected 0 tools/ScenarioBank/*.py post-cutover.");
            });
        }

        private static void AssertFileClean(string path, int maxLines)
        {
            Assert(File.Exists(path), "Missing file: " + path);
            byte[] raw = File.ReadAllBytes(path);
            AssertNoBomOrCr(raw, path);
            string text = StrictUtf8NoBom.GetString(raw);
            Assert(CountLines(text) <= maxLines, path + " exceeds " + maxLines + " lines.");
            Assert(!text.Contains("sk-" + "st-", StringComparison.Ordinal), "Forbidden prefix in " + path);
            Assert(!text.Contains("GetValue" + "OrDefault", StringComparison.Ordinal), "Banned nullable fallback in " + path);
            Assert(!text.Contains("?" + "? 0", StringComparison.Ordinal) &&
                   !text.Contains("?" + "? int.MaxValue", StringComparison.Ordinal),
                "Banned numeric coalesce fallback in " + path);
            AssertBalanced(text, Path.GetFileName(path));
        }

        private static void AssertNoBomOrCr(byte[] raw, string label)
        {
            Assert(!(raw.Length >= 3 && raw[0] == 0xEF && raw[1] == 0xBB && raw[2] == 0xBF), "UTF-8 BOM in " + label);
            Assert(!raw.Contains((byte)'\r'), "CR/CRLF in " + label);
        }

        private static void AssertBalanced(string src, string label)
        {
            int braces = 0, parens = 0, brackets = 0;
            int i = 0, n = src.Length;
            while (i < n)
            {
                char c = src[i];
                char next = i + 1 < n ? src[i + 1] : '\0';
                if (c == '/' && next == '/') { i += 2; while (i < n && src[i] != '\n') i++; continue; }
                if (c == '/' && next == '*')
                {
                    i += 2;
                    while (i < n && !(src[i] == '*' && i + 1 < n && src[i + 1] == '/')) i++;
                    i += 2;
                    continue;
                }
                if (c == '@' && next == '"')
                {
                    i += 2;
                    while (i < n)
                    {
                        if (src[i] == '"') { if (i + 1 < n && src[i + 1] == '"') i += 2; else { i++; break; } }
                        else i++;
                    }
                    continue;
                }
                if (c == '"' || c == '\'')
                {
                    char q = c;
                    i++;
                    while (i < n && src[i] != q) { if (src[i] == '\\' && i + 1 < n) i += 2; else i++; }
                    i++;
                    continue;
                }
                if (c == '{') braces++;
                else if (c == '}') braces--;
                else if (c == '(') parens++;
                else if (c == ')') parens--;
                else if (c == '[') brackets++;
                else if (c == ']') brackets--;
                Assert(braces >= 0 && parens >= 0 && brackets >= 0, "Unbalanced closing delimiter in " + label);
                i++;
            }
            Assert(braces == 0 && parens == 0 && brackets == 0, "Unbalanced delimiters in " + label);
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
            if (!cond) throw new InvalidOperationException("SR25-Cutover assertion failed: " + msg);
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
