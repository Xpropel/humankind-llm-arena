using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace HumankindArena.Orchestrator
{
    /// <summary>
    /// SR-33 unifier verification suite for PlayerDataAudit CLI wiring:
    /// - SR33-UP-1: Program.cs preserves SR-12/SR-19/SR-24 summary pins, routes
    ///   --historical-regression / --counterfactual-fow / --five-column-ledger via Sr33PdaCli,
    ///   and runs all 3 SR-33 self-tests under --port-selftest.
    /// - SR33-UP-2: Live exit-2 usage checks on bare SR-33 CLI verbs and missing --out values.
    /// - SR33-UP-3: Pure LF, zero BOM, line caps, zero secrets, and zero empty catches.
    /// </summary>
    public static class SR33UnifierPdaTests
    {
        private const int MaxProgramLines = 500;
        private const int MaxCliHelperLines = 200;
        private const int MaxHist36Lines = 600;
        private const int MaxCf6Lines = 300;
        private const int MaxFiveColLines = 2800;
        private const int MaxTestLines = 300;

        private static readonly UTF8Encoding StrictUtf8NoBom =
            new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

        private static readonly string[] Sr33Verbs =
        {
            "--historical-regression",
            "--counterfactual-fow",
            "--five-column-ledger"
        };

        public static void Register(Action<string, Action> run)
        {
            run("SR33-UP-1: PlayerDataAudit Program.cs wires 3 SR-33 verbs and preserves SR-12/SR-19 pins", () =>
            {
                string root = FindRepoRoot();
                string prog = File.ReadAllText(Path.Combine(root, "tools", "PlayerDataAudit", "Program.cs"), StrictUtf8NoBom);
                foreach (string verb in Sr33Verbs)
                {
                    Assert(prog.Contains("\"" + verb + "\"", StringComparison.Ordinal),
                        "PlayerDataAudit/Program.cs missing CLI verb: " + verb);
                }
                Assert(prog.Contains("Sr33PdaCli.Dispatch(verb, rootArg, rootRest)", StringComparison.Ordinal),
                    "PlayerDataAudit/Program.cs must route SR-33 verbs through Sr33PdaCli.Dispatch.");
                Assert(prog.Contains("PORT SELF-TEST SUMMARY: {ports.Length - portFailed} passed, {portFailed} failed", StringComparison.Ordinal) &&
                       prog.Contains("ALL SELF-TESTS SUMMARY: {ports.Length + 1 - totalFailed} passed, {totalFailed} failed", StringComparison.Ordinal) &&
                       prog.Contains("SR33 PDA SELF-TEST SUMMARY: {sr33Ports.Length - sr33Failed} passed, {sr33Failed} failed", StringComparison.Ordinal),
                    "PlayerDataAudit/Program.cs must preserve SR-12/SR-19 summary pins and add SR-33 summary.");
                Assert(prog.Contains("HistoricalRegression36.RunSelfTest", StringComparison.Ordinal) &&
                       prog.Contains("CounterfactualFow6.RunSelfTest", StringComparison.Ordinal) &&
                       prog.Contains("FiveColumnEvidenceExporter.RunSelfTest", StringComparison.Ordinal),
                    "PlayerDataAudit/Program.cs must invoke all 3 SR-33 RunSelfTest hooks.");
                Assert(prog.Contains("totalFailed += sr33Failed;", StringComparison.Ordinal) &&
                       prog.Contains("return totalFailed == 0 ? 0 : 1;", StringComparison.Ordinal),
                    "PlayerDataAudit/Program.cs must fold sr33Failed into totalFailed and preserve SR-19 return literal.");
            });

            run("SR33-UP-2: Live exit-2 usage checks on bare SR-33 verbs and bad --out options", () =>
            {
                string root = FindRepoRoot();
                string relDll = Path.Combine(root, "tools", "PlayerDataAudit", "bin", "Release", "net8.0", "PlayerDataAudit.dll");
                string dbgDll = Path.Combine(root, "tools", "PlayerDataAudit", "bin", "Debug", "net8.0", "PlayerDataAudit.dll");
                string? dll = File.Exists(relDll) ? relDll : (File.Exists(dbgDll) ? dbgDll : null);
                if (dll == null) return;

                foreach (string verb in Sr33Verbs)
                {
                    var (rc, stdout, stderr) = RunDotnet(dll, new[] { verb }, 30000);
                    Assert(rc == 2 && stderr.Contains("Usage:", StringComparison.Ordinal),
                        "Expected exit 2 Usage for bare '" + verb + "' (rc=" + rc + "): " + stdout + stderr);
                }

                var (rcHist, outHist, errHist) = RunDotnet(dll, new[] { root, "--historical-regression" }, 30000);
                Assert(rcHist == 2 && errHist.Contains("Usage:", StringComparison.Ordinal),
                    "Expected exit 2 Usage for --historical-regression without archiveRoot (rc=" + rcHist + "): " + outHist + errHist);

                var (rcCf, outCf, errCf) = RunDotnet(dll, new[] { root, "--counterfactual-fow", "--out" }, 30000);
                Assert(rcCf == 2 && errCf.Contains("Missing path value", StringComparison.Ordinal),
                    "Expected exit 2 for --counterfactual-fow --out without path (rc=" + rcCf + "): " + outCf + errCf);

                var (rcFive, outFive, errFive) = RunDotnet(dll, new[] { root, "--five-column-ledger", "--out", "x.json" }, 30000);
                Assert(rcFive == 2 && errFive.Contains("Usage:", StringComparison.Ordinal),
                    "Expected exit 2 Usage for --five-column-ledger without run dirs (rc=" + rcFive + "): " + outFive + errFive);

                var (rcDup, outDup, errDup) = RunDotnet(dll, new[] { root, "--five-column-ledger", "--out", "a.json", "--out", "b.json" }, 30000);
                Assert(rcDup == 2 && errDup.Contains("Duplicate --out", StringComparison.Ordinal),
                    "Expected exit 2 for duplicate --out option (rc=" + rcDup + "): " + outDup + errDup);
            });

            run("SR33-UP-3: SR-33 PDA files satisfy LF, zero BOM, line caps, zero secrets, and clean error handling", () =>
            {
                string root = FindRepoRoot();
                string pda = Path.Combine(root, "tools", "PlayerDataAudit");
                AssertHygiene(Path.Combine(pda, "Program.cs"), MaxProgramLines, strictFallback: true, allowCompareNeg1: true);
                AssertHygiene(Path.Combine(pda, "Sr33PdaCli.cs"), MaxCliHelperLines, strictFallback: true, allowCompareNeg1: false);
                AssertHygiene(Path.Combine(pda, "HistoricalRegression36.cs"), MaxHist36Lines, strictFallback: true, allowCompareNeg1: false);
                AssertHygiene(Path.Combine(pda, "CounterfactualFow6.cs"), MaxCf6Lines, strictFallback: true, allowCompareNeg1: false);
                AssertHygiene(Path.Combine(pda, "FiveColumnEvidenceExporter.cs"), MaxFiveColLines, strictFallback: false, allowCompareNeg1: false);
                AssertHygiene(
                    Path.Combine(root, "src", "HumankindArena.Orchestrator", "Tests", "SR33UnifierPdaTests.cs"),
                    MaxTestLines,
                    strictFallback: true,
                    allowCompareNeg1: false);
            });
        }

        private static void AssertHygiene(string path, int maxLines, bool strictFallback, bool allowCompareNeg1)
        {
            Assert(File.Exists(path), "Missing file: " + path);
            byte[] raw = File.ReadAllBytes(path);
            bool hasBom = raw.Length >= 3 && raw[0] == 0xEF && raw[1] == 0xBB && raw[2] == 0xBF;
            Assert(!hasBom, "UTF-8 BOM disallowed: " + path);
            string text = StrictUtf8NoBom.GetString(raw);
            Assert(text.IndexOf('\r') < 0, "CR disallowed (pure LF required): " + path);
            Assert(text.EndsWith("\n", StringComparison.Ordinal), "Trailing LF required: " + path);
            int lines = text.Split('\n').Length - 1;
            Assert(lines <= maxLines, "Line cap exceeded (" + lines + " > " + maxLines + "): " + path);

            string secret = "sk-" + "st-";
            Assert(!text.Contains(secret, StringComparison.Ordinal), "Secret prefix disallowed: " + path);
            Assert(!text.Contains("catch {" + " }", StringComparison.Ordinal) &&
                   !text.Contains("catch{" + "}", StringComparison.Ordinal),
                "Empty catch disallowed: " + path);

            if (strictFallback)
            {
                string[] banned = { "?" + "? 0", "?" + "? int.MaxValue", "GetValue" + "OrDefault" };
                foreach (string token in banned)
                    Assert(!text.Contains(token, StringComparison.Ordinal), "Banned pattern '" + token + "' in " + path);
                if (!allowCompareNeg1)
                    Assert(!Regex.IsMatch(text, @"(?<![=!<>])=\s*-1\b"), "Banned assignment pattern '= -' + '1' in " + path);
            }
        }

        private static (int ExitCode, string Stdout, string Stderr) RunDotnet(string dllPath, string[] args, int timeoutMs)
        {
            var psi = new ProcessStartInfo("dotnet")
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8
            };
            psi.ArgumentList.Add(dllPath);
            foreach (string arg in args) psi.ArgumentList.Add(arg);
            using (var proc = Process.Start(psi)!)
            {
                Task<string> outTask = proc.StandardOutput.ReadToEndAsync();
                Task<string> errTask = proc.StandardError.ReadToEndAsync();
                if (!proc.WaitForExit(timeoutMs))
                {
                    try { proc.Kill(true); }
                    catch (Exception ex) { Console.Error.WriteLine("[SR33-UP] Kill failed: " + ex.GetType().Name); }
                    throw new TimeoutException("Timed out running PlayerDataAudit: " + string.Join(" ", args));
                }
                Task.WaitAll(new Task[] { outTask, errTask }, 10000);
                return (proc.ExitCode, outTask.Result, errTask.Result);
            }
        }

        private static string FindRepoRoot()
        {
            string? dir = AppContext.BaseDirectory;
            while (!string.IsNullOrEmpty(dir))
            {
                if (File.Exists(Path.Combine(dir, "HumankindLLMArena.sln")))
                    return dir;
                dir = Path.GetDirectoryName(dir);
            }
            dir = Directory.GetCurrentDirectory();
            while (!string.IsNullOrEmpty(dir))
            {
                if (File.Exists(Path.Combine(dir, "HumankindLLMArena.sln")))
                    return dir;
                dir = Path.GetDirectoryName(dir);
            }
            throw new DirectoryNotFoundException("Could not locate HumankindLLMArena.sln.");
        }

        private static void Assert(bool condition, string message)
        {
            if (!condition)
                throw new InvalidOperationException("SR33UnifierPdaTests assertion failed: " + message);
        }
    }
}
