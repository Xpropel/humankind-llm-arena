using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;

namespace HumankindArena.Orchestrator
{
    /// <summary>
    /// SR-35 unifier verification suite for ClassifyPort T1 proof + in-place resume strata:
    /// - SR35-UP-1: ClassifyPort contracts, hygiene, line cap (&lt;=500L), and untouched strict CLI audit.
    /// - SR35-UP-2: Live classify-admission JSON checks on FirstPlayableTurnProof and trial_continuations.jsonl.
    /// </summary>
    public static class SR35UnifierTests
    {
        private const int MaxPortLines = 500;
        private const int MaxTestLines = 220;

        private static readonly UTF8Encoding StrictUtf8NoBom =
            new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

        public static void Register(Action<string, Action> run)
        {
            run("SR35-UP-1: ClassifyPort tightens FullAutonomousFromT1 and adds in-place resume stratum", () =>
            {
                string root = FindRepoRoot();
                string cls = ReadClean(Path.Combine(root, "tools", "ScenarioBank", "Src", "ClassifyPort.cs"), MaxPortLines);
                string auditCpp = Path.Combine(root, "tools", "NativeArenaCli", "cmd_audit_run.cpp");
                Assert(File.Exists(auditCpp), "Missing NativeArenaCli cmd_audit_run.cpp");

                foreach (string token in new[]
                {
                    "FullAutonomousFromT1",
                    "FullAutonomousFromT1WithInPlaceResume",
                    "LateTakeoverTerminalValidated",
                    "TerminalWithUnverifiedOrders",
                    "MidGameEngineeringSegment",
                    "PausedOrInterrupted",
                    "AuditRejected",
                    "CheckFirstPlayableTurnProof",
                    "CheckInPlaceResume",
                    "FirstPlayableTurnProofVerified",
                    "HasInPlaceResume",
                    "InPlaceResumeVerified",
                    "PreArmedBeforeTurn1",
                    "PriorMovedUnitsCount",
                    "NativeAiOrdersOnControlledSeats",
                    "trial_continuations.jsonl",
                    "provider_changes.jsonl"
                })
                {
                    Assert(cls.Contains(token, StringComparison.Ordinal), "ClassifyPort.cs missing: " + token);
                }

                ReadClean(
                    Path.Combine(root, "src", "HumankindArena.Orchestrator", "Tests", "SR35UnifierTests.cs"),
                    MaxTestLines);
            });

            run("SR35-UP-2: Live classify-admission surfaces T1 proof and in-place resume flags", () =>
            {
                string root = FindRepoRoot();
                string relDll = Path.Combine(root, "tools", "ScenarioBank", "bin", "Release", "net8.0", "HumankindArena.ScenarioBank.dll");
                string dbgDll = Path.Combine(root, "tools", "ScenarioBank", "bin", "Debug", "net8.0", "HumankindArena.ScenarioBank.dll");
                string? sbDll = File.Exists(relDll) ? relDll : (File.Exists(dbgDll) ? dbgDll : null);
                if (sbDll == null) return;

                WithTempDir(tmp =>
                {
                    string man = "{\"RunId\":\"sr35_t1\",\"Status\":\"Completed\",\"ConfirmedGameEnd\":true,\"GameId\":\"g35\",\"LastLoadId\":\"l35\",\"FirstRecordedTurn\":1,\"LastRecordedTurn\":75,\"RedactedConfig\":{\"PlayerSeats\":[0,1],\"DefaultModelProfile\":{\"Model\":\"deepseek-v4.1-flash-1214\"}}}\n";
                    File.WriteAllText(Path.Combine(tmp, "match_manifest.json"), man, StrictUtf8NoBom);
                    string missingCli = Path.Combine(tmp, "missing_cli");

                    using (JsonDocument d1 = RunClassify(sbDll, tmp, missingCli))
                    {
                        JsonElement r = d1.RootElement;
                        Assert(r.GetProperty("Stratum").GetString() == "AuditRejected" &&
                               !r.GetProperty("NativePrePlayDetected").GetBoolean() &&
                               !r.GetProperty("FirstPlayableTurnProofVerified").GetBoolean() &&
                               !r.GetProperty("HasInPlaceResume").GetBoolean(),
                            "Expected missing T1 proof to report false: " + r.GetRawText());
                    }

                    SR36AdmissionTests.WriteRun(tmp, "l35");
                    using (JsonDocument d2 = RunClassify(sbDll, tmp, missingCli))
                    {
                        JsonElement r = d2.RootElement;
                        Assert(r.GetProperty("FirstPlayableTurnProofVerified").GetBoolean() &&
                               r.GetProperty("HasInPlaceResume").GetBoolean() &&
                               r.GetProperty("InPlaceResumeVerified").GetBoolean() &&
                               r.GetProperty("Stratum").GetString() == "AuditRejected",
                            "Expected verified T1 proof + valid resume (AuditRejected without CLI): " + r.GetRawText());
                    }

                    SR36AdmissionTests.WriteRun(tmp, "WRONG");
                    using (JsonDocument d3 = RunClassify(sbDll, tmp, missingCli))
                    {
                        JsonElement r = d3.RootElement;
                        Assert(r.GetProperty("HasInPlaceResume").GetBoolean() &&
                               !r.GetProperty("InPlaceResumeVerified").GetBoolean(),
                            "Expected mismatched LoadId resume to fail verification: " + r.GetRawText());
                    }
                });
            });
        }

        private static JsonDocument RunClassify(string sbDll, string runDir, string cliPath)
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
            psi.ArgumentList.Add(sbDll);
            psi.ArgumentList.Add("classify-admission");
            psi.ArgumentList.Add(runDir);
            psi.ArgumentList.Add("--cli");
            psi.ArgumentList.Add(cliPath);
            using (var proc = Process.Start(psi)!)
            {
                Task<string> outTask = proc.StandardOutput.ReadToEndAsync();
                Task<string> errTask = proc.StandardError.ReadToEndAsync();
                if (!proc.WaitForExit(30000))
                {
                    try { proc.Kill(true); }
                    catch (Exception ex) { Console.Error.WriteLine("[SR35-UP] Kill failed: " + ex.GetType().Name); }
                    throw new TimeoutException("classify-admission timed out.");
                }
                Task.WaitAll(new Task[] { outTask, errTask }, 10000);
                Assert(proc.ExitCode == 1, "Expected exit 1 without CLI, got " + proc.ExitCode + ": " + outTask.Result + errTask.Result);
                return JsonDocument.Parse(outTask.Result);
            }
        }

        private static string ReadClean(string path, int maxLines)
        {
            Assert(File.Exists(path), "Missing file: " + path);
            byte[] raw = File.ReadAllBytes(path);
            bool hasBom = raw.Length >= 3 && raw[0] == 0xEF && raw[1] == 0xBB && raw[2] == 0xBF;
            Assert(!hasBom, "BOM disallowed: " + path);
            string text = StrictUtf8NoBom.GetString(raw);
            Assert(text.IndexOf('\r') < 0 && text.EndsWith("\n", StringComparison.Ordinal), "Pure LF + trailing LF required: " + path);
            int lines = text.Split('\n').Length - 1;
            Assert(lines <= maxLines, "Line cap exceeded (" + lines + " > " + maxLines + "): " + path);
            string[] banned = { "sk-" + "st-", "?" + "? 0", "= -" + "1", "?" + "? int.MaxValue", "catch {" + " }", "catch{" + "}", "GetValue" + "OrDefault" };
            foreach (string token in banned)
                Assert(!text.Contains(token, StringComparison.Ordinal), "Banned pattern '" + token + "' in " + path);
            return text;
        }

        private static void WithTempDir(Action<string> body)
        {
            string tmp = Path.Combine(Path.GetTempPath(), "sr35_unifier_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tmp);
            try { body(tmp); }
            finally
            {
                if (Directory.Exists(tmp)) Directory.Delete(tmp, recursive: true);
            }
        }

        private static string FindRepoRoot()
        {
            string? dir = AppContext.BaseDirectory;
            while (!string.IsNullOrEmpty(dir))
            {
                if (File.Exists(Path.Combine(dir, "HumankindLLMArena.sln"))) return dir;
                dir = Path.GetDirectoryName(dir);
            }
            dir = Directory.GetCurrentDirectory();
            while (!string.IsNullOrEmpty(dir))
            {
                if (File.Exists(Path.Combine(dir, "HumankindLLMArena.sln"))) return dir;
                dir = Path.GetDirectoryName(dir);
            }
            throw new DirectoryNotFoundException("Could not locate HumankindLLMArena.sln.");
        }

        private static void Assert(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException("SR35UnifierTests assertion failed: " + message);
        }
    }
}
