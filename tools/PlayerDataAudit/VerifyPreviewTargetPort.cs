using System.Diagnostics;
using System.Text;
using System.Xml.Linq;

/// <summary>
/// C# port of tools/PlayerDataAudit/verify_preview_target.py.
/// Compiles and executes src/HumankindLLMBridge/Orders/PreviewLockRetry.cs against deterministic fakes
/// in an isolated temporary net8.0 project (zero game or network access).
/// </summary>
public static class VerifyPreviewTargetPort
{
    private const string ProbeCs = """
using System;
using System.Collections.Generic;
using System.Diagnostics;
namespace Amplitude.Mercury.Interop { public class Request {} }
namespace HumankindLLMBridge {
    internal static class MainThreadWork {
        internal const int DefaultTimeoutMs = 5000;
        internal static bool IsInsideDispatchedWork, Fail;
        internal static readonly List<int> Budgets = new();
        internal static bool TryRun(Action work, int budgetMs, out string error) {
            error = null; Budgets.Add(budgetMs);
            if (Fail) return false;
            work();
            return true;
        }
        internal static bool TryRun(Action work, int budgetMs, out string error, string expectedLoadId, int? expectedTurn = null) =>
            TryRun(work, budgetMs, out error);
    }
    internal static class PlayerRequest {
        internal static bool AllowRead;
        internal static int Calls;
        internal static readonly List<int> Budgets = new();
        internal static Func<int, (bool ok, string status, bool busy)> Handler;
        public static bool Read<T>(T request, int turn, string load, Func<bool> current,
            out string status, out bool busy, int timeout) {
            if (!AllowRead)
                throw new InvalidOperationException("a game request must never be made by mutex retries");
            Budgets.Add(timeout);
            int attempt = Calls++;
            var res = Handler(attempt);
            status = res.status;
            busy = res.busy;
            return res.ok;
        }
    }
    internal static class SnapshotSyncHook {
        internal static bool Same;
        internal static bool MatchesLoad(string id) => id == "bound" && Same;
    }
    internal static class CityRead {
        internal static int Contended, Attempts;
        internal static Action<int> OnAttempt;
        internal static bool Locked(Func<bool> body, out bool busy) {
            int attempt = Attempts++;
            OnAttempt?.Invoke(attempt);
            busy = attempt < Contended;
            return !busy && body();
        }
    }
    internal static class Program {
        static void Require(bool good, string label) {
            if (!good) throw new Exception(label);
        }
        public static void Main() {
            int passed = 0;
            void Check(bool good, string label) { Require(good, label); passed++; }

            // Section 1: TryMainThreadLocked (9 original cases)
            PlayerRequest.AllowRead = false;
            int reads = 0;
            bool Run(int busy, bool target = true, bool dispatch = true, bool current = true, bool inside = false,
                bool answer = true, int budgetMs = 3000, string load = "bound", int backoff = 1) {
                reads = 0; CityRead.Attempts = 0; CityRead.Contended = busy; CityRead.OnAttempt = null;
                MainThreadWork.Budgets.Clear(); MainThreadWork.IsInsideDispatchedWork = inside;
                MainThreadWork.Fail = !dispatch; SnapshotSyncHook.Same = current;
                bool ok = PreviewLockRetry.TryMainThreadLocked(() => { reads++; return answer; },
                    out var mutex, out var team, load, timeoutMs: budgetMs, maxAttempts: 2,
                    retryDelayMs: backoff, waitForTargetMutex: target);
                int last = budgetMs;
                foreach (int budget in MainThreadWork.Budgets) {
                    Require(budget > 0 && budget <= last, "retry budget increased");
                    last = budget;
                }
                Require(reads <= 1, "read body executed more than once");
                return ok;
            }
            Check(Run(0) && reads == 1 && CityRead.Attempts == 1, "main: free lock");
            Check(!Run(3, target: false) && reads == 0 && CityRead.Attempts == 2, "main: default cap changed");
            Check(Run(3) && reads == 1 && CityRead.Attempts == 4, "main: target did not recover within the same budget");
            Check(!Run(4, answer: false) && reads == 1 && CityRead.Attempts == 5, "main: executed refusal repeated");
            Check(!Run(1, current: false) && reads == 0 && CityRead.Attempts == 1, "main: stale load retried");
            Check(!Run(1, inside: true) && reads == 0 && CityRead.Attempts == 1, "main: reentrant main thread waited");
            Check(!Run(0, load: "") && reads == 0 && CityRead.Attempts == 0, "main: missing binding accepted");
            Check(!Run(0, dispatch: false) && reads == 0 && MainThreadWork.Budgets.Count == 1, "main: late dispatch repeated");
            var sw = Stopwatch.StartNew();
            Check(!Run(int.MaxValue, budgetMs: 75, backoff: 7) && reads == 0 &&
                CityRead.Attempts > 0 && sw.ElapsedMilliseconds < 1500, "main: deadline not respected");

            // Section 2: TryWorkerLocked (strictly zero game requests)
            bool RunWorker(int busy, out bool outBusy, bool current = true, bool inside = false, bool answer = true,
                int maxAttempts = 4, int backoff = 1, int maxElapsedMs = 3000, string load = "bound",
                Action<int> onAttempt = null, bool nullBody = false) {
                reads = 0; CityRead.Attempts = 0; CityRead.Contended = busy; CityRead.OnAttempt = onAttempt;
                MainThreadWork.IsInsideDispatchedWork = inside; SnapshotSyncHook.Same = current;
                Func<bool> body = nullBody ? null : () => { reads++; return answer; };
                bool ok = PreviewLockRetry.TryWorkerLocked(body, out outBusy, load,
                    maxAttempts: maxAttempts, retryDelayMs: backoff, maxElapsedMs: maxElapsedMs);
                Require(reads <= 1, "worker read body executed more than once");
                return ok;
            }
            Check(RunWorker(0, out var wb) && !wb && reads == 1 && CityRead.Attempts == 1, "worker: free lock");
            Check(RunWorker(2, out wb, maxAttempts: 4) && !wb && reads == 1 && CityRead.Attempts == 3, "worker: transient contention recovery");
            Check(!RunWorker(5, out wb, current: false, maxAttempts: 4) && !wb && reads == 0 && CityRead.Attempts == 1, "worker: stale load abort");
            Check(!RunWorker(5, out wb, current: true, maxAttempts: 4, onAttempt: a => { if (a == 1) SnapshotSyncHook.Same = false; }) &&
                !wb && reads == 0 && CityRead.Attempts == 2, "worker: mid-backoff stale load abort");
            Check(!RunWorker(2, out wb, answer: false, maxAttempts: 5) && !wb && reads == 1 && CityRead.Attempts == 3, "worker: non-busy refusal not retried");
            Check(!RunWorker(10, out wb, maxAttempts: 3) && wb && reads == 0 && CityRead.Attempts == 3, "worker: maxAttempts cap");
            sw.Restart();
            Check(!RunWorker(5, out wb, inside: true, maxAttempts: 4, backoff: 50) && wb && reads == 0 &&
                CityRead.Attempts == 1 && sw.ElapsedMilliseconds < 40, "worker: IsInsideDispatchedWork single-shot");
            Check(!RunWorker(0, out wb, nullBody: true) && !wb && reads == 0 && CityRead.Attempts == 0, "worker: null body rejected");
            sw.Restart();
            Check(!RunWorker(int.MaxValue, out wb, maxAttempts: 100, backoff: 10, maxElapsedMs: 60) && wb &&
                reads == 0 && CityRead.Attempts > 0 && CityRead.Attempts < 100 && sw.ElapsedMilliseconds < 1500, "worker: deadline cap");

            // Section 3: TryReadPlayerRequestWithRetry
            PlayerRequest.AllowRead = true;
            var sampleReq = new Amplitude.Mercury.Interop.Request();
            bool RunReq(Func<int, (bool ok, string status, bool busy)> handler,
                out string status, out bool busy, bool waitForDispatchMutex = false, bool current = true, bool inside = false,
                int budgetMs = 3000, int maxAttempts = 2, int backoff = 1, string load = "bound", int turn = 356,
                Amplitude.Mercury.Interop.Request req = null, bool useNullRequest = false) {
                PlayerRequest.Calls = 0; PlayerRequest.Budgets.Clear(); PlayerRequest.Handler = handler;
                MainThreadWork.IsInsideDispatchedWork = inside; SnapshotSyncHook.Same = current;
                var targetReq = useNullRequest ? null : (req ?? sampleReq);
                bool ok = PreviewLockRetry.TryReadPlayerRequestWithRetry(
                    targetReq, turn, load, () => true, out status, out busy,
                    timeoutMs: budgetMs, maxAttempts: maxAttempts, retryDelayMs: backoff,
                    waitForDispatchMutex: waitForDispatchMutex);
                int last = Math.Max(50, budgetMs);
                foreach (int budget in PlayerRequest.Budgets) {
                    Require(budget >= 50 && budget <= last, "request retry budget out of monotonic bounds");
                    last = budget;
                }
                return ok;
            }
            Check(RunReq(_ => (true, "Completed", false), out var st, out var db) &&
                st == "Completed" && !db && PlayerRequest.Calls == 1, "req: immediate success");
            Check(!RunReq(_ => (false, "DispatchUnavailable", true), out st, out db, waitForDispatchMutex: false, maxAttempts: 3) &&
                st == "DispatchUnavailable" && db && PlayerRequest.Calls == 3, "req: stops at maxAttempts without waitForDispatchMutex");
            Check(RunReq(a => a < 4 ? (false, "DispatchUnavailable", true) : (true, "Completed", false),
                out st, out db, waitForDispatchMutex: true, maxAttempts: 2, budgetMs: 3000, backoff: 5) &&
                st == "Completed" && !db && PlayerRequest.Calls == 5 &&
                PlayerRequest.Budgets.Count == 5 && PlayerRequest.Budgets[4] <= PlayerRequest.Budgets[0],
                "req: waitForDispatchMutex recovers past maxAttempts with monotonic budget");
            Check(!RunReq(a => { if (a == 0) SnapshotSyncHook.Same = false; return (false, "DispatchUnavailable", true); },
                out st, out db, waitForDispatchMutex: true, maxAttempts: 2, backoff: 1) &&
                st == "Stale" && !db && PlayerRequest.Calls == 1,
                "req: waitForDispatchMutex aborts Stale when load flips on attempt 0");
            Check(!RunReq(a => { if (a == 2) SnapshotSyncHook.Same = false; return (false, "DispatchUnavailable", true); },
                out st, out db, waitForDispatchMutex: true, maxAttempts: 2, backoff: 1) &&
                st == "Stale" && !db && PlayerRequest.Calls == 3,
                "req: waitForDispatchMutex aborts Stale when load flips past maxAttempts");
            foreach (bool wait in new[] { false, true }) {
                Check(!RunReq(_ => (false, "Stale", false), out st, out db, waitForDispatchMutex: wait, maxAttempts: 4) &&
                    st == "Stale" && !db && PlayerRequest.Calls == 1, $"req: no retry on Stale (wait={wait})");
                Check(!RunReq(_ => (false, "Stale", true), out st, out db, waitForDispatchMutex: wait, maxAttempts: 4) &&
                    st == "Stale" && db && PlayerRequest.Calls == 1, $"req: no retry on Stale even with busy=true (wait={wait})");
                Check(!RunReq(_ => (false, "RequestFailed", false), out st, out db, waitForDispatchMutex: wait, maxAttempts: 4) &&
                    st == "RequestFailed" && !db && PlayerRequest.Calls == 1, $"req: no retry on RequestFailed (wait={wait})");
                Check(!RunReq(_ => (false, "Unavailable", false), out st, out db, waitForDispatchMutex: wait, maxAttempts: 4) &&
                    st == "Unavailable" && !db && PlayerRequest.Calls == 1, $"req: no retry on Unavailable (wait={wait})");
                Check(!RunReq(_ => (false, "DispatchUnavailable", false), out st, out db, waitForDispatchMutex: wait, maxAttempts: 4) &&
                    st == "DispatchUnavailable" && !db && PlayerRequest.Calls == 1, $"req: no retry on non-busy DispatchUnavailable (wait={wait})");
            }
            sw.Restart();
            Check(!RunReq(_ => (false, "DispatchUnavailable", true), out st, out db,
                waitForDispatchMutex: true, maxAttempts: 2, budgetMs: 120, backoff: 65) &&
                st == "Timeout" && db && PlayerRequest.Calls >= 1 && PlayerRequest.Calls <= 3 &&
                sw.ElapsedMilliseconds < 1500, "req: perpetual contention returns Timeout before next sleep exceeds budget");
            sw.Restart();
            Check(!RunReq(_ => (false, "DispatchUnavailable", true), out st, out db,
                waitForDispatchMutex: true, maxAttempts: 2, budgetMs: 110, backoff: 7) &&
                (st == "Timeout" || st == "DispatchUnavailable") && db &&
                PlayerRequest.Calls > 2 && sw.ElapsedMilliseconds < 1500,
                "req: short-backoff perpetual contention bounded by budgetMs");
            sw.Restart();
            Check(!RunReq(_ => (false, "DispatchUnavailable", true), out st, out db,
                waitForDispatchMutex: false, maxAttempts: 100, budgetMs: 80, backoff: 15) &&
                (st == "Timeout" || st == "DispatchUnavailable") && db &&
                PlayerRequest.Calls > 0 && PlayerRequest.Calls < 100 && sw.ElapsedMilliseconds < 1500,
                "req: large maxAttempts bounded by budgetMs without waitForDispatchMutex");
            sw.Restart();
            Check(!RunReq(_ => (false, "DispatchUnavailable", true), out st, out db,
                waitForDispatchMutex: true, inside: true, maxAttempts: 4, backoff: 50) &&
                st == "DispatchUnavailable" && db && PlayerRequest.Calls == 1 &&
                sw.ElapsedMilliseconds < 40, "req: IsInsideDispatchedWork never sleeps or retries");
            Check(!RunReq(_ => (true, "Completed", false), out st, out db, load: "") &&
                st == "Unavailable" && !db && PlayerRequest.Calls == 0, "req: empty loadId rejected with 0 calls");
            Check(!RunReq(_ => (true, "Completed", false), out st, out db, load: null) &&
                st == "Unavailable" && !db && PlayerRequest.Calls == 0, "req: null loadId rejected with 0 calls");
            Check(!RunReq(_ => (true, "Completed", false), out st, out db, useNullRequest: true) &&
                st == "Unavailable" && !db && PlayerRequest.Calls == 0, "req: null request rejected with 0 calls");
            int badTurn = 0 - 1;
            Check(!RunReq(_ => (true, "Completed", false), out st, out db, turn: badTurn) &&
                st == "Unavailable" && !db && PlayerRequest.Calls == 0, "req: negative turn rejected with 0 calls");
            Check(!PreviewLockRetry.TryReadPlayerRequestWithRetry("bound", (PreviewLockRetry.PlayerRequestReader)null,
                out st, out db) && st == "Unavailable" && !db, "req: null delegate rejected");
            int delegateCalls = 0; SnapshotSyncHook.Same = true; MainThreadWork.IsInsideDispatchedWork = false;
            Check(PreviewLockRetry.TryReadPlayerRequestWithRetry("bound",
                (out string ds, out bool dBusy) => {
                    if (delegateCalls++ < 3) { ds = "DispatchUnavailable"; dBusy = true; return false; }
                    ds = "Completed"; dBusy = false; return true;
                }, out st, out db, timeoutMs: 3000, maxAttempts: 2, retryDelayMs: 1, waitForDispatchMutex: true) &&
                st == "Completed" && !db && delegateCalls == 4, "req: delegate overload recovers past maxAttempts");
            Console.WriteLine($"Preview lock & request retry checks passed {passed} cases (9 main-thread + 9 worker + {passed - 18} player-request).");
        }
    }
}
""";

    public static int RunSelfTest(string repoRoot)
    {
        string source = Path.Combine(Path.GetFullPath(repoRoot), "src", "HumankindLLMBridge", "Orders", "PreviewLockRetry.cs");
        if (!File.Exists(source))
        {
            Console.Error.WriteLine("Missing PreviewLockRetry.cs: " + source);
            return 2;
        }

        string tempDir = Path.Combine(Path.GetTempPath(), "arena-lock-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        try
        {
            var proj = new XDocument(
                new XElement("Project", new XAttribute("Sdk", "Microsoft.NET.Sdk"),
                    new XElement("PropertyGroup",
                        new XElement("OutputType", "Exe"),
                        new XElement("TargetFramework", "net8.0"),
                        new XElement("NuGetAudit", "false")),
                    new XElement("ItemGroup",
                        new XElement("Compile", new XAttribute("Include", source), new XAttribute("Link", "PreviewLockRetry.cs")))));
            File.WriteAllText(Path.Combine(tempDir, "Probe.csproj"), proj.ToString(SaveOptions.DisableFormatting), Encoding.UTF8);
            File.WriteAllText(Path.Combine(tempDir, "Program.cs"), ProbeCs, Encoding.UTF8);
            File.WriteAllText(Path.Combine(tempDir, "NuGet.Config"),
                "<configuration><packageSources><clear /></packageSources></configuration>", Encoding.UTF8);

            var psi = new ProcessStartInfo("dotnet")
            {
                WorkingDirectory = tempDir,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false
            };
            psi.ArgumentList.Add("run");
            psi.ArgumentList.Add("--project");
            psi.ArgumentList.Add(Path.Combine(tempDir, "Probe.csproj"));
            psi.ArgumentList.Add("-c");
            psi.ArgumentList.Add("Release");
            // This temporary project builds independently of the outer test host.
            psi.ArgumentList.Add("--disable-build-servers");
            psi.ArgumentList.Add("-p:UseSharedCompilation=false");
            psi.ArgumentList.Add("-p:BuildInParallel=false");
            psi.Environment["DOTNET_CLI_TELEMETRY_OPTOUT"] = "1";
            psi.Environment["DOTNET_NOLOGO"] = "1";

            using var proc = Process.Start(psi) ?? throw new InvalidOperationException("Failed to start dotnet.");
            proc.StandardInput.Close();
            var outTask = proc.StandardOutput.ReadToEndAsync();
            var errTask = proc.StandardError.ReadToEndAsync();
            if (!proc.WaitForExit(120000))
            {
                try { proc.Kill(entireProcessTree: true); } catch (Exception ex) { Console.Error.WriteLine(ex.Message); }
                Console.Error.WriteLine("VerifyPreviewTargetPort timed out.");
                return 1;
            }
            string stdout = outTask.GetAwaiter().GetResult();
            string stderr = errTask.GetAwaiter().GetResult();
            if (!string.IsNullOrEmpty(stdout)) Console.Write(stdout);
            if (!string.IsNullOrEmpty(stderr)) Console.Error.Write(stderr);
            return proc.ExitCode;
        }
        finally
        {
            try { Directory.Delete(tempDir, recursive: true); } catch (Exception ex) { Console.Error.WriteLine("Cleanup warning: " + ex.Message); }
        }
    }
}
