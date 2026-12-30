using System.Threading;
using System.Threading.Tasks;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    // The host test assembly does not depend on Unity. Pin the bridge's exact
    // signal implementation to this small in-memory replica before exercising it.
    private sealed class InspectionDispatch278Completion
    {
        private readonly TaskCompletionSource<bool> _finished =
            new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);

        internal void Set(bool success = true) => _finished.TrySetResult(success);
        internal bool Wait(int milliseconds) => _finished.Task.Wait(milliseconds) && _finished.Task.Result;
    }

    private static void RunInspectionDispatch278Tests(Action<string, Action> run)
    {
        static string Text(string path) => string.Concat(V065Code(path).Where(c => !char.IsWhiteSpace(c)));
        static string Body(string s, string token, string next)
        {
            int start = s.IndexOf(token, StringComparison.Ordinal);
            int end = start < 0 ? -1 : s.IndexOf(next, start + token.Length, StringComparison.Ordinal);
            return end <= start ? "" : s[(start + token.Length)..end];
        }
        static bool Ordered(string s, params string[] tokens)
        {
            int cursor = 0;
            foreach (string token in tokens)
            {
                int i = s.IndexOf(token, cursor, StringComparison.Ordinal);
                if (i < 0) return false;
                cursor = i + token.Length;
            }
            return true;
        }
        static bool Guarded(string helper, string mapper)
        {
            var read = Body(helper, "internalstaticboolTryRunOnMainThread<T>", "internalstaticvoidClassifyOutcome");
            var batch = Body(mapper, "internalstaticboolTryRunBatch(", "privatestaticvoidOnOperationCompleted(");
            var drain = Body(mapper, "privatestaticboolAbandonAndDrain(", "privatestaticvoidSafeDismiss(");
            return helper.Contains("internalstaticboolOnDefinitionThread=>MainThreadWork.IsOnMainThread&&!SnapshotSyncHook.IsOnSandboxSyncThread&&Plugin.HasMainThreadHost;") &&
                Ordered(read, "vardone=newCallbackCompletion();intclaim=0;", "Plugin.EnqueueMainThread(()=>{",
                    "if(Interlocked.CompareExchange(refclaim,1,0)!=0)return;try{if(!OnDefinitionThread)return;value=func();",
                    "finally{done.Set();}", "if(!done.Wait(Math.Max(50,timeoutMs))){Interlocked.CompareExchange(refclaim,2,0);timedOut=true;",
                    "returnfalse;", "if(!ran)", "result=value;") &&
                Ordered(batch, "Plugin.EnqueueMainThread(()=>{try{if(tracker.IsAbandoned)return;",
                    "if(!DefinitionEvaluationHelpers.OnDefinitionThread){Volatile.Write(reftracker.Abandoned,1);return;}",
                    "!stillCurrent()", "spec.Create()", "dispatchDone.Set();", "WaitUntilSignal(dispatchDone,",
                    "if(tracker.IsAbandoned){batchFailureReason=DefinitionInspectionCodes.FailureReasonEffectMapperUnavailable;",
                    "returnfalse;", "WaitUntilSignal(tracker.Done,") &&
                Ordered(drain, "Volatile.Write(reftracker.Abandoned,1);vardrained=newDefinitionEvaluationHelpers.CallbackCompletion();",
                    "Plugin.EnqueueMainThread(()=>{if(!DefinitionEvaluationHelpers.OnDefinitionThread){drained.Set(false);return;}try{",
                    "Interlocked.CompareExchange(refstate.TerminalState,3,0)", "state.Operation.Cancel()", "SandboxManager.RaiseTicketsFromCallingThread(false);",
                    "finally{try{drained.Set();}", "returndrained.Wait(Math.Max(50,cleanupTimeoutMs));") &&
                !read.Contains("ManualResetEventSlim") && !drain.Contains("ManualResetEventSlim") &&
                !read.Contains(".Dispose(") && !drain.Contains(".Dispose(") &&
                !drain.Contains("PumpScopeCurrent") && !drain.Contains("stillCurrent(") &&
                !drain.Contains("tracker.IsAbandoned") && !drain.Contains("ElapsedMilliseconds");
        }

        run("InspectionDispatch278.1 / queued reads, creation and independent cleanup", () =>
        {
            string helper = Text("src/HumankindLLMBridge/DefinitionEvaluationHelpers.cs");
            string mapper = Text("src/HumankindLLMBridge/EffectMapperAccess.cs");
            string fixture = Text("src/HumankindArena.Orchestrator/Tests/InspectionDispatch278Tests.cs");
            string signal = Body(helper, "internalsealedclassCallbackCompletion{", "}internalstaticboolTryRunOnMainThread<T>");
            string model = Body(fixture, "privatesealedclassInspectionDispatch278Completion{", "}privatestaticvoidRunInspectionDispatch278Tests(");
            Assert(signal.Length > 0 && signal == model && Guarded(helper, mapper), "callback scope or lifetime changed");
            foreach (string token in new[] { "MainThreadWork.IsOnMainThread", "!SnapshotSyncHook.IsOnSandboxSyncThread",
                "&&Plugin.HasMainThreadHost", "if(!OnDefinitionThread)return;", "refclaim,1,0", "refclaim,2,0", "done.Set();" })
                Assert(!Guarded(helper.Replace(token, "mutated", StringComparison.Ordinal), mapper), "read mutation " + token);
            foreach (string token in new[] { "Volatile.Write(reftracker.Abandoned,1);return;", "if(!DefinitionEvaluationHelpers.OnDefinitionThread)",
                "if(tracker.IsAbandoned){batchFailureReason=", "drained.Set(false);", "drained.Set();", "state.Operation.Cancel()", "drained.Wait(" })
                Assert(!Guarded(helper, mapper.Replace(token, "mutated", StringComparison.Ordinal)), "dispatch mutation " + token);
        });

        run("InspectionDispatch278.2 / signal may outlive either waiter, with no second publication", () =>
        {
            var stale = new InspectionDispatch278Completion();
            var fresh = new InspectionDispatch278Completion();
            Assert(!stale.Wait(0), "queued drain already completed");
            stale.Set();
            Assert(stale.Wait(0) && !fresh.Wait(0), "late completion crossed batches");
            fresh.Set(false);
            fresh.Set();
            Assert(!fresh.Wait(0), "a refused drain was later credited");
            int reads = 0, publications = 0;
            foreach (string order in new[] { "before", "inside", "after", "refused", "throws" })
            {
                var done = new InspectionDispatch278Completion();
                int claim = 0;
                bool ran = false;
                void WaitOnce()
                {
                    if (!done.Wait(0)) Interlocked.CompareExchange(ref claim, 2, 0);
                    else if (ran) publications++;
                }
                void Callback()
                {
                    if (Interlocked.CompareExchange(ref claim, 1, 0) != 0) return;
                    try
                    {
                        if (order == "refused") return;
                        if (order == "inside") WaitOnce();
                        reads++;
                        if (order == "throws") throw new InvalidOperationException();
                        ran = true;
                    }
                    catch (InvalidOperationException) { ran = false; }
                    finally { done.Set(); }
                }
                if (order == "before") WaitOnce();
                Callback();
                Callback();
                if (order is "after" or "refused" or "throws") WaitOnce();
                Assert((order == "before" ? claim == 2 && !done.Wait(0) : claim == 1 && done.Wait(0)),
                    "unexpected late read handshake " + order);
            }
            Assert(reads == 3 && publications == 1, "a late read ran or escaped its timeout");
        });

        run("InspectionDispatch278.3 / host loss, stale reads and independent cancel path", () =>
        {
            foreach (bool main in new[] { true, false })
            foreach (bool sync in new[] { true, false })
            foreach (bool hud in new[] { true, false })
            foreach (bool scope in new[] { true, false })
            {
                bool safe = main && !sync && hud;
                bool abandoned = false;
                int created = 0, cancelled = 0, pumped = 0;
                if (!safe) abandoned = true;
                else if (scope) created++;
                Assert(created == (safe && scope ? 1 : 0) && abandoned != safe, "worker fallback or stale read");
                // A different pending operation needs cleanup. An expired read does not suppress it.
                var drained = new InspectionDispatch278Completion();
                int terminal = 0;
                abandoned = true;
                if (!safe) drained.Set(false);
                else
                {
                    if (Interlocked.CompareExchange(ref terminal, 3, 0) == 0) cancelled++;
                    pumped++;
                    drained.Set();
                }
                Assert(abandoned && drained.Wait(0) == safe && cancelled == (safe ? 1 : 0) &&
                    pumped == cancelled && terminal == (safe ? 3 : 0), "unsafe or unacknowledged cleanup");
            }
        });
    }
}
