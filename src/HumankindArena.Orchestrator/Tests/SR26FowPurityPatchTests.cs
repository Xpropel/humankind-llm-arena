using System;
using System.IO;
using System.Text;

namespace HumankindArena.Orchestrator;

/// <summary>
/// SR-26 E22 sync-thread batching and timeout-diagnostic regression tests:
/// - SR26-E22-1: OwnBattleEligibility.ReadButtons batches 4-7 validators into one TryExecuteOnSandboxSyncThread call
///               without mutating BattleViewerTurnDto inside the sandbox delegate, preserving inline fast-path and cooldown
/// - SR26-E22-2: SnapshotSyncHook.TryExecuteOnSandboxSyncThread logs frame, apiMutexHeld, isOptionalProbe, and activeOrder153Count
///               via non-blocking Monitor.TryEnter while keeping StateRunning drain wait and MR05-AckShim-1 literals intact
/// - SR26-E22-3: Pure LF, zero BOM, zero secrets, and file-length caps across touched files
/// </summary>
public static class SR26FowPurityPatchTests
{
    public static void Register(Action<string, Action> run)
    {
        run("SR26-E22-1: OwnBattleEligibility.ReadButtons batches validators into one sync-thread call", () =>
        {
            string elig = ReadRepo("src/HumankindLLMBridge/Extractors/OwnBattleEligibility.cs");
            string readButtons = Slice(elig, "internal static void ReadButtons(", "internal static void PopulateSingleDispatchButton(");

            Assert(CountOccurrences(readButtons, "SnapshotSyncHook.TryExecuteOnSandboxSyncThread(") == 1,
                "ReadButtons must dispatch exactly one batched TryExecuteOnSandboxSyncThread call per battle.");
            Assert(!readButtons.Contains("Validate(me,", StringComparison.Ordinal) &&
                   readButtons.Contains("isOptionalProbe: true", StringComparison.Ordinal) &&
                   readButtons.Contains("OptionalProbeTimeoutMs", StringComparison.Ordinal) &&
                   readButtons.Contains("OptionalProbeCooldownTicks", StringComparison.Ordinal) &&
                   readButtons.Contains("RenderModeController.NativeBattleResultPresentation()", StringComparison.Ordinal),
                "ReadButtons must replace per-button Validate calls with one optional probe batch while keeping cooldown and NativeResultPresentationActive.");

            // DTO assignments must happen strictly on the caller thread after TryExecuteOnSandboxSyncThread returns.
            int batchStart = readButtons.IndexOf("SnapshotSyncHook.TryExecuteOnSandboxSyncThread(", StringComparison.Ordinal);
            int batchEnd = readButtons.IndexOf("}, out results, OptionalProbeTimeoutMs, isOptionalProbe: true))", StringComparison.Ordinal);
            Assert(batchStart > 0 && batchEnd > batchStart, "Missing batched TryExecuteOnSandboxSyncThread block.");
            string lambdaBody = readButtons.Substring(batchStart, batchEnd - batchStart);
            Assert(!lambdaBody.Contains(".Assign(", StringComparison.Ordinal) &&
                   !lambdaBody.Contains("turn.", StringComparison.Ordinal),
                "ReadButtons sync lambda must never mutate BattleViewerTurnDto directly.");
            Assert(readButtons.IndexOf("probes[i].Assign(results[i]);", batchEnd, StringComparison.Ordinal) > batchEnd,
                "ReadButtons must assign results only after TryExecuteOnSandboxSyncThread succeeds.");

            // All 7 Cecil-verified pure validators must be represented in ReadButtons.
            foreach (string v in new[]
            {
                "ValidateOrderBattleSetForcedAIControl",
                "ValidateOrderBattleSetAutoDeploy",
                "ValidateOrderBattleConfirmation",
                "ValidateOrderBattleSetInstantResolve",
                "ValidateOrderBattleResultAcknowledge",
                "ValidateOrderBattleContinueSiege",
                "ValidateOrderBattleAbandonSiege"
            })
            {
                Assert(readButtons.Contains("\"" + v + "\"", StringComparison.Ordinal),
                    $"ReadButtons missing validator {v}.");
            }

            // Inline fast-path must remain guarded by !IsOnSandboxSyncThread + callerHoldsApiMutex + IsOnMainThread.
            Assert(readButtons.Contains("!SnapshotSyncHook.IsOnSandboxSyncThread && callerHoldsApiMutex && MainThreadWork.IsOnMainThread", StringComparison.Ordinal),
                "ReadButtons inline fast-path guard changed unexpectedly.");
        });

        run("SR26-E22-2: Timeout warnings carry frame/mutex/probe/Order153 diagnostics without blocking locks", () =>
        {
            string hook = ReadRepo("src/HumankindLLMBridge/SnapshotSyncHook.LateUpdate.cs");
            string execBody = Slice(hook, "internal static bool TryExecuteOnSandboxSyncThread<T>(", "private static PlayerObservation ExecutePlayerBattleCapture(");

            Assert(execBody.Contains("bool isOptionalProbe = false", StringComparison.Ordinal) &&
                   execBody.Contains("Volatile.Read(ref _lastKnownFrame)", StringComparison.Ordinal) &&
                   execBody.Contains("ZeroRenderBattleAckShim.TryGetActiveOrder153Count()", StringComparison.Ordinal) &&
                   execBody.Contains("\", frame=\" + frame", StringComparison.Ordinal) &&
                   execBody.Contains("\", apiMutexHeld=\" + callerHoldsApiMutex", StringComparison.Ordinal) &&
                   execBody.Contains("\", isOptionalProbe=\" + isOptionalProbe", StringComparison.Ordinal) &&
                   execBody.Contains("\", activeOrder153Count=\" + activeOrder153Count", StringComparison.Ordinal) &&
                   execBody.Contains("timed out after ", StringComparison.Ordinal) &&
                   execBody.Contains("wait expired after ", StringComparison.Ordinal) &&
                   execBody.Contains("item.Done.Task.Wait();", StringComparison.Ordinal),
                "TryExecuteOnSandboxSyncThread must emit enriched non-blocking timeout diagnostics and preserve StateRunning drain wait.");

            string summary = ReadRepo("src/HumankindLLMBridge/Orders/ZeroRenderBattleAckShim.BattleSummary.cs");
            string countFn = Slice(summary, "internal static int TryGetActiveOrder153Count()", "internal static Order153BattleSummary GetOrder153BattleSummary(");
            Assert(countFn.Contains("Monitor.TryEnter(StateLock, 0, ref entered);", StringComparison.Ordinal) &&
                   countFn.Contains("OrderFirstSeenActiveMs.Count", StringComparison.Ordinal) &&
                   countFn.Contains("if (entered) Monitor.Exit(StateLock);", StringComparison.Ordinal) &&
                   !countFn.Contains("lock (", StringComparison.Ordinal),
                "TryGetActiveOrder153Count must use non-blocking Monitor.TryEnter(StateLock, 0) with guaranteed exit.");

            string shim = ReadRepo("src/HumankindLLMBridge/Orders/ZeroRenderBattleAckShim.cs");
            Assert(shim.Contains("ShimRetryBackoffMs = 3000;", StringComparison.Ordinal) &&
                   shim.Contains("ShimStuckOrderThresholdMs = 20000;", StringComparison.Ordinal),
                "MR05-AckShim-1 literals 3000/20000 must stay untouched.");
        });

        run("SR273: Single validation reports its actual optional flag without changing sync policy", () =>
        {
            var file = ReadRepo("src/HumankindLLMBridge/Extractors/OwnBattleEligibility.cs");
            var hook = ReadRepo("src/HumankindLLMBridge/SnapshotSyncHook.LateUpdate.cs");
            int at = file.IndexOf("private static bool? Validate(", StringComparison.Ordinal);
            Assert(at >= 0, "Missing individual battle validator.");
            var single = file[at..];
            var sync = Slice(hook, "internal static bool TryExecuteOnSandboxSyncThread<T>(",
                "private static PlayerObservation ExecutePlayerBattleCapture(");
            const string label = ", isOptionalProbe: isOptionalProbe";
            const string wait = "int boundedWait = timeoutMs > 0 ? timeoutMs : SyncCaptureWaitMs;";
            bool Isolated(string call, string body) =>
                CountOccurrences(call, "SnapshotSyncHook.TryExecuteOnSandboxSyncThread(") == 1 &&
                call.Contains("int timeoutMs = isOptionalProbe ? OptionalProbeTimeoutMs : 0;", StringComparison.Ordinal) &&
                call.Contains("InvokeDepartmentValidator(me, method, input), out bool? result, timeoutMs" + label + "))", StringComparison.Ordinal) &&
                CountOccurrences(body, "isOptionalProbe") == 3 &&
                body.Contains("bool isOptionalProbe = false", StringComparison.Ordinal) &&
                body.Contains("\", isOptionalProbe=\" + isOptionalProbe", StringComparison.Ordinal) &&
                body.Contains(wait, StringComparison.Ordinal) &&
                body.Contains("item.Done.Task.Wait(boundedWait)", StringComparison.Ordinal) &&
                body.Contains("item.Done.Task.Wait();", StringComparison.Ordinal);
            Assert(Isolated(single, sync), "The real flag must reach only the timeout text.");
            foreach (var wrong in new[] { "", ", isOptionalProbe: false", ", isOptionalProbe: true", ", isOptionalProbe: !isOptionalProbe" })
                Assert(!Isolated(single.Replace(label, wrong), sync), "Missing or forged probe label accepted.");
            Assert(!Isolated(single, sync.Replace(wait, "if (isOptionalProbe) return false; " + wait)) &&
                   !Isolated(single, sync.Replace(wait, "int boundedWait = 1500;")),
                "A diagnostic flag must not become a dispatch gate or select the timeout.");
        });

        run("SR26-E22-3: Modified and new files satisfy pure LF, zero BOM, zero secrets, and line caps", () =>
        {
            string root = FindRepoRoot();
            string secretPrefix = "sk-" + "st-";
            foreach (var (rel, cap) in new[]
            {
                ("src/HumankindLLMBridge/Extractors/OwnBattleEligibility.cs", 500),
                ("src/HumankindLLMBridge/SnapshotSyncHook.LateUpdate.cs", 900),
                ("src/HumankindLLMBridge/Orders/ZeroRenderBattleAckShim.BattleSummary.cs", 200),
                ("src/HumankindLLMBridge/Orders/ZeroRenderBattleAckShim.cs", 960),
                ("src/HumankindArena.Orchestrator/Tests/SR26FowPurityPatchTests.cs", 250)
            })
            {
                string full = Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar));
                byte[] bytes = File.ReadAllBytes(full);
                Assert(!(bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF), $"{rel} has UTF-8 BOM.");
                string raw = Encoding.UTF8.GetString(bytes);
                Assert(!raw.Contains('\r') && !raw.Contains(secretPrefix, StringComparison.Ordinal), $"{rel} violated LF/secret hygiene.");
                int lines = raw.Split('\n').Length - (raw.EndsWith('\n') ? 1 : 0);
                Assert(lines <= cap, $"{rel} has {lines}L (cap {cap}L).");
            }
        });
    }

    private static int CountOccurrences(string text, string pattern)
    {
        int count = 0, idx = 0;
        while ((idx = text.IndexOf(pattern, idx, StringComparison.Ordinal)) >= 0) { count++; idx += pattern.Length; }
        return count;
    }

    private static string Slice(string text, string startMarker, string endMarker)
    {
        int s = text.IndexOf(startMarker, StringComparison.Ordinal);
        int e = s >= 0 ? text.IndexOf(endMarker, s, StringComparison.Ordinal) : -1;
        Assert(s >= 0 && e > s, $"Could not slice [{startMarker} .. {endMarker}].");
        return text.Substring(s, e - s);
    }

    private static string ReadRepo(string rel) =>
        File.ReadAllText(Path.Combine(FindRepoRoot(), rel.Replace('/', Path.DirectorySeparatorChar)), Encoding.UTF8);

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "HumankindLLMArena.sln"))) return dir.FullName;
            dir = dir.Parent;
        }
        throw new InvalidOperationException($"Could not locate HumankindLLMArena.sln above {AppContext.BaseDirectory}.");
    }

    private static void Assert(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException("ASSERTION FAILED: " + message);
    }
}
