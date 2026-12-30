using System;
using System.Collections.Generic;
using System.Reflection;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Amplitude.Framework;
using Amplitude.Mercury.Sandbox;
using HarmonyLib;
using HumankindArena.Contracts;
using Math = System.Math;
using Stopwatch = System.Diagnostics.Stopwatch;

namespace HumankindLLMBridge
{
    /// <summary>
    /// Cohesive internal helpers for definition evaluation dispatch, ticket pumping,
    /// property-title sanitization, and typed async-operation capture.
    /// Keeps strictly read-only, main-thread-safe semantics with zero implicit viewer state.
    /// </summary>
    internal static class DefinitionEvaluationHelpers
    {
        private const int PollSliceMs = 4;

        private static readonly Regex PropTitleRichRegex = new Regex(
            @"</?(?:c|color|b|i|u|s|size|sprite|indent|align|alpha|line-height|pos|space|voffset|mspace|mark|sub|sup|style|font|material|noparse)(?:=[^>\r\n]*)?\s*/?>|<#[0-9A-Fa-f]{3,8}>",
            RegexOptions.IgnoreCase | RegexOptions.Compiled | RegexOptions.CultureInvariant);

        private static readonly Regex PropTitleBracketRegex = new Regex(
            @"\[([A-Za-z][A-Za-z0-9_]*)\]",
            RegexOptions.Compiled | RegexOptions.CultureInvariant);

        private static readonly Regex PropTitleSpaceRegex = new Regex(
            @"\s+",
            RegexOptions.Compiled | RegexOptions.CultureInvariant);

        internal static string CleanPropertyDisplayTitle(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw))
                return null;
            string noRich = PropTitleRichRegex.Replace(raw, " ");
            string stripped = PropTitleSpaceRegex.Replace(PropTitleBracketRegex.Replace(noRich, " "), " ").Trim();
            if (stripped.Length > 0)
                return stripped.StartsWith("%", StringComparison.Ordinal) ? null : stripped;
            Match m = PropTitleBracketRegex.Match(noRich);
            string tok = m.Success ? m.Groups[1].Value : null;
            if (string.IsNullOrEmpty(tok) ||
                string.Equals(tok, "Bulletpoint", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(tok, "Bullet", StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }
            if (tok.Length > 7 && tok.EndsWith("Colored", StringComparison.OrdinalIgnoreCase))
                tok = tok.Substring(0, tok.Length - 7);
            return tok.Length > 0 ? tok : null;
        }

        internal static MethodInfo ResolveServiceMethod(
            Type serviceInterfaceType,
            Type managerType,
            string name,
            params Type[] parameterTypes)
        {
            try
            {
                if (serviceInterfaceType != null)
                {
                    MethodInfo onInterface = AccessTools.Method(serviceInterfaceType, name, parameterTypes);
                    if (onInterface != null)
                        return onInterface;
                }
                if (managerType != null)
                    return AccessTools.Method(managerType, name, parameterTypes);
            }
            catch
            {
                CaptureDiagnostics.Unavailable();
                // Fall through: unavailable methods fail closed at call time.
            }
            return null;
        }

        internal static object ResolveService(Type serviceInterfaceType)
        {
            if (serviceInterfaceType == null)
                return null;
            try
            {
                return Services.GetService(serviceInterfaceType);
            }
            catch
            {
                CaptureDiagnostics.Unavailable();
                return null;
            }
        }

        internal static void CopyLines(string[] source, int count, List<string> target)
        {
            if (source == null || count <= 0)
                return;
            int safeCount = Math.Min(count, source.Length);
            for (int i = 0; i < safeCount; i++)
            {
                string line = source[i];
                if (!string.IsNullOrEmpty(line))
                    target.Add(line);
            }
        }

        internal static bool WaitUntilSignal(ManualResetEventSlim signal, Stopwatch stopwatch, int timeoutMs, Action pump)
        {
            while (!signal.IsSet)
            {
                if (stopwatch.ElapsedMilliseconds >= timeoutMs)
                    return true;
                if (signal.Wait(PollSliceMs))
                    return false;
                if (stopwatch.ElapsedMilliseconds < timeoutMs)
                    Plugin.EnqueueMainThread(pump);
            }
            return false;
        }

        // A nudge can be dequeued after the wait, a reload or a timeout. Check
        // at execution, never call the sandbox from the hostless fallback.
        internal static void PumpTickets(DefinitionReadScope scope, Func<bool> waiting)
        {
            if (!MainThreadWork.IsOnMainThread || MainThreadWork.IsInsideDispatchedWork ||
                SnapshotSyncHook.IsOnSandboxSyncThread || !waiting() || !PumpScopeCurrent(scope) || !waiting()) return;
            try { SandboxManager.RaiseTicketsFromCallingThread(false); } catch { CaptureDiagnostics.Unavailable(); }
        }

        private static bool PumpScopeCurrent(DefinitionReadScope scope)
        {
            try
            {
                // Observe only. Do not enter RefreshGate or cause a cache reset here.
                if (!Plugin.HasMainThreadHost || SnapshotSyncHook.Closing) return false;
                var owner = SnapshotSyncHook.ObservedScope;
                var live = Amplitude.Mercury.Interop.AI.Snapshots.Game;
                return owner != null && live != null && owner.Matches(scope.GameId) &&
                    scope.Current(SandboxAccess.GameId, owner.LoadId, live.Turn, live.SandboxFrame) &&
                    ReferenceEquals(live, Amplitude.Mercury.Interop.AI.Snapshots.Game) &&
                    ReferenceEquals(owner, SnapshotSyncHook.ObservedScope) && !owner.Closed;
            }
            catch { CaptureDiagnostics.Unavailable(); return false; }
        }

        internal static void SafeAction(Action action, string warningPrefix)
        {
            if (action == null)
                return;
            try
            {
                action();
            }
            catch (Exception ex)
            {
                if (!string.IsNullOrEmpty(warningPrefix))
                    Plugin.Log?.LogWarning(warningPrefix + ex.Message);
            }
        }

        // EnqueueMainThread can run inline on a worker if the HUD went away.
        // Check at invocation. Cleanup must remain independent of the read's scope and deadline.
        internal static bool OnDefinitionThread => MainThreadWork.IsOnMainThread &&
            !SnapshotSyncHook.IsOnSandboxSyncThread && Plugin.HasMainThreadHost;

        // The callback can finish after the worker returns. There is no wait handle to dispose.
        internal sealed class CallbackCompletion
        {
            private readonly TaskCompletionSource<bool> _finished =
                new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);

            internal void Set(bool success = true) => _finished.TrySetResult(success);
            internal bool Wait(int milliseconds) => _finished.Task.Wait(milliseconds) && _finished.Task.Result;
        }

        internal static bool TryRunOnMainThread<T>(Func<T> func, int timeoutMs, out T result, out string error, out bool timedOut)
        {
            result = default;
            error = string.Empty;
            timedOut = false;
            if (func == null)
                return true;

            T value = default;
            Exception captured = null;
            bool ran = false;
            var done = new CallbackCompletion();
            int claim = 0; // 0 queued, 1 claimed, 2 expired before the callback started
            Plugin.EnqueueMainThread(() =>
            {
                if (Interlocked.CompareExchange(ref claim, 1, 0) != 0) return;
                try
                {
                    if (!OnDefinitionThread) return;
                    value = func();
                    ran = true;
                }
                catch (Exception ex)
                {
                    captured = ex;
                }
                finally { done.Set(); }
            });

            if (!done.Wait(Math.Max(50, timeoutMs)))
            {
                // A claimed read may still finish. Never publish its result on the timeout path.
                Interlocked.CompareExchange(ref claim, 2, 0);
                timedOut = true;
                error = "Main-thread dispatch timed out.";
                return false;
            }

            if (captured != null)
            {
                error = ExtractMessage(captured);
                return false;
            }
            if (!ran)
            {
                error = "Main-thread dispatch did not run.";
                return false;
            }
            result = value;
            return true;
        }

        internal static void ClassifyOutcome(
            bool hasState,
            int terminalState,
            string stateReason,
            string stateMessage,
            bool timedOut,
            out bool succeeded,
            out string failureReason,
            out string failureMessage)
        {
            succeeded = false;
            failureReason = string.Empty;
            failureMessage = string.Empty;
            if (!hasState)
            {
                failureReason = DefinitionInspectionCodes.FailureReasonEngineEvaluationFailed;
                failureMessage = "Operation was not dispatched.";
            }
            else if (terminalState == 1)
            {
                succeeded = true;
            }
            else if (terminalState == 2)
            {
                failureReason = stateReason;
                failureMessage = stateMessage;
            }
            else
            {
                failureReason = DefinitionInspectionCodes.FailureReasonTimedOut;
                failureMessage = "Operation did not complete within the inspection timeout" +
                                 (timedOut ? " (batched, cancelled)." : ".");
            }
        }

        internal static object InvokeServiceMethod(
            Type serviceInterfaceType,
            MethodInfo method,
            string apiName,
            Func<string, Exception> unavailableFactory,
            params object[] arguments)
        {
            if (method == null)
                throw unavailableFactory(apiName + " is not available on this game build.");

            object service = ResolveService(serviceInterfaceType);
            if (service == null)
                throw unavailableFactory("Evaluation service is not bound on this frame.");

            try
            {
                return method.Invoke(service, arguments);
            }
            catch (TargetInvocationException invocation)
            {
                throw new InvalidOperationException(apiName + " failed: " +
                    ExtractMessage(invocation.InnerException ?? invocation));
            }
        }

        internal static string ExtractMessage(Exception exception)
        {
            if (exception == null)
                return string.Empty;
            Exception inner = exception is TargetInvocationException && exception.InnerException != null
                ? exception.InnerException
                : exception;
            return string.IsNullOrEmpty(inner.Message) ? inner.GetType().Name : inner.Message;
        }

        internal static void MarkBatchUndispatched(
            int total,
            Func<int, bool> hasState,
            Func<int, int> getTerminalState,
            Action<int> createState,
            Action<int, string, string> markFailed,
            Action signalCompletion,
            Exception ex)
        {
            string message = ExtractMessage(ex);
            for (int i = 0; i < total; i++)
            {
                if (!hasState(i))
                {
                    createState(i);
                    markFailed(i, DefinitionInspectionCodes.FailureReasonEngineEvaluationFailed, message);
                    signalCompletion();
                }
                else if (getTerminalState(i) == 0)
                {
                    markFailed(i, DefinitionInspectionCodes.FailureReasonEngineEvaluationFailed, message);
                    signalCompletion();
                }
            }
        }

        internal static void BuildTimeoutMessages(
            out string dispatchTimeoutPrefix,
            out string drainFailedSuffix,
            out string evalDrainFailedMessage,
            out string evalCancelledMessage,
            out string optionalTimedOutMessage,
            int timeout)
        {
            dispatchTimeoutPrefix = "The Unity main thread did not dispatch the definition evaluation within " + timeout + "ms. No data was read.";
            drainFailedSuffix = " The bounded main-thread cancellation handshake was not confirmed; the inspection fails closed.";
            evalDrainFailedMessage = "The engine definition evaluation did not complete within " + timeout +
                                     "ms and the bounded main-thread cancellation handshake was not confirmed; no result was read or cached (fail-closed). Retry later.";
            evalCancelledMessage = "The engine definition evaluation did not complete within " + timeout +
                                   "ms; the timed-out operation(s) were cancelled and drained on the Unity main thread before returning. No result was read or cached (the game may be busy loading/synchronizing). Retry later.";
            optionalTimedOutMessage = "Optional engine group(s) timed out after " + timeout + "ms (cancelled and drained on the main thread).";
        }

        internal static bool HasUnresolvedNonOptional(int count, Func<int, bool> succeeded, Func<int, bool> optional)
        {
            for (int i = 0; i < count; i++)
                if (!succeeded(i) && !optional(i)) return true;
            return false;
        }
    }
}
