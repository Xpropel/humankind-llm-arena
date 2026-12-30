using System;
using System.Collections.Generic;
using System.Reflection;
using System.Threading;
using Amplitude;
using Amplitude.Framework;
using Amplitude.Mercury;
using Amplitude.Mercury.Data.Simulation;
using Amplitude.Mercury.EffectMapper;
using Amplitude.Mercury.Interop;
using Amplitude.Mercury.Sandbox;
using Amplitude.Mercury.Simulation;
using HarmonyLib;
using HumankindArena.Contracts;
using Math = System.Math;
using Stopwatch = System.Diagnostics.Stopwatch;

namespace HumankindLLMBridge
{
    /// <summary>
    /// Batch 3 (P1): read-only adapter over HUMANKIND's human-UI <c>IEffectMapperService</c> (internal interface,
    /// resolved via <see cref="AccessTools.TypeByName"/> + the public <c>Services.GetService(Type)</c> locator).
    /// All evaluations run on the Unity main thread behind one global semaphore with bounded timeouts and
    /// synchronous B-C4 drain on timeout. Simulation-event evaluation always passes the explicit viewer empire index.
    /// </summary>
    internal static class EffectMapperAccess
    {
        internal const int OperationTimeoutMs = 2500;
        private const int CleanupTimeoutMs = 1500;
        private const string MissingLocSentinel = "\u0001";

        internal sealed class EffectMapperUnavailableException : Exception
        {
            internal EffectMapperUnavailableException(string message) : base(message) { }
        }

        private static readonly Type ServiceInterfaceType = AccessTools.TypeByName("Amplitude.Mercury.EffectMapper.IEffectMapperService");
        private static readonly Type ManagerType = AccessTools.TypeByName("Amplitude.Mercury.EffectMapper.EffectMapperManager");

        private static readonly MethodInfo MiGetConstructibleEffects = DefinitionEvaluationHelpers.ResolveServiceMethod(
            ServiceInterfaceType, ManagerType, "GetConstructibleEffects", typeof(ConstructibleDefinition), typeof(SimulationEntityGUID));
        private static readonly MethodInfo MiGetSimulationEventEffects = DefinitionEvaluationHelpers.ResolveServiceMethod(
            ServiceInterfaceType, ManagerType, "GetSimulationEventEffectsEvaluation", typeof(SimulationEventEffect[]), typeof(int));
        private static readonly MethodInfo MiGetUnlockEmpireBonusEffects = DefinitionEvaluationHelpers.ResolveServiceMethod(
            ServiceInterfaceType, ManagerType, "GetUnlockEmpireBonusEffects", typeof(StaticString));
        private static readonly MethodInfo MiGetCostModifier = DefinitionEvaluationHelpers.ResolveServiceMethod(
            ServiceInterfaceType, ManagerType, "GetCostModifierAsyncOperation", typeof(CostModifierDefinition));
        private static readonly MethodInfo MiGetStatusEffectsPreview = DefinitionEvaluationHelpers.ResolveServiceMethod(
            ServiceInterfaceType, ManagerType, "GetStatusEffectsPreview", typeof(StaticString), typeof(int));
        private static readonly MethodInfo MiGetUnitProperties = DefinitionEvaluationHelpers.ResolveServiceMethod(
            ServiceInterfaceType, ManagerType, "GetUnitProperties", typeof(UnitDefinition), typeof(SimulationEntityGUID));
        private static readonly MethodInfo MiGetUnitPropertiesByGuid = DefinitionEvaluationHelpers.ResolveServiceMethod(
            ServiceInterfaceType, ManagerType, "GetUnitProperties", typeof(SimulationEntityGUID));
        private static readonly MethodInfo MiGetVeterancyEffects = DefinitionEvaluationHelpers.ResolveServiceMethod(
            ServiceInterfaceType, ManagerType, "GetVeterancyEffectsAsyncOperation", typeof(SimulationEntityGUID));

        private static readonly SemaphoreSlim EvaluationGate = new SemaphoreSlim(1, 1);
        private static readonly object PropertyTitleCacheLock = new object();
        private static string PropertyTitleCacheLanguage;
        private static int PropertyTitleCacheRevision = -1;
        private static Dictionary<string, string> PropertyTitleCache;

        private static string ResolvePropertyMapperTitle(string rawKey)
        {
            if (string.IsNullOrWhiteSpace(rawKey)) return null;
            string trimmed = rawKey.Trim();
            string altKey = trimmed[0] == '%' ? (trimmed.Length > 1 ? trimmed.Substring(1) : null) : "%" + trimmed;
            for (int pass = 0; pass < 2; pass++)
            {
                string key = pass == 0 ? trimmed : altKey;
                string loc = !string.IsNullOrEmpty(key) ? LocalizationResolver.LocalizeKey(key, MissingLocSentinel) : null;
                string cleaned = (!string.IsNullOrEmpty(loc) && !string.Equals(loc, MissingLocSentinel, StringComparison.Ordinal))
                    ? DefinitionEvaluationHelpers.CleanPropertyDisplayTitle(loc)
                    : null;
                if (!string.IsNullOrEmpty(cleaned)) return cleaned;
            }
            return null;
        }

        internal static Dictionary<string, string> GetPropertyDisplayTitles()
        {
            string lang = LocalizationResolver.GetCurrentLanguage() ?? string.Empty;
            int rev = Databases.CurrentRevision;
            lock (PropertyTitleCacheLock)
            {
                if (PropertyTitleCache != null && PropertyTitleCacheRevision == rev &&
                    string.Equals(PropertyTitleCacheLanguage, lang, StringComparison.Ordinal))
                {
                    return PropertyTitleCache;
                }
            }
            var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            bool dbLoaded = false;
            try
            {
                PropertyMapper[] values = Databases.GetDatabase<PropertyMapper>(false)?.GetValues();
                dbLoaded = values != null && values.Length > 0;
                for (int i = 0; dbLoaded && i < values.Length; i++)
                {
                    PropertyMapper pm = values[i];
                    if (pm == null || StaticString.IsNullOrEmpty(pm.Name) || string.IsNullOrWhiteSpace(pm.Localization)) continue;
                    string title = ResolvePropertyMapperTitle(pm.Localization);
                    string key = !string.IsNullOrEmpty(title) ? pm.Name.ToString() : null;
                    if (key != null && !map.ContainsKey(key)) map[key] = title;
                }
            }
            catch { CaptureDiagnostics.Unavailable(); }
            if (dbLoaded && map.Count > 0)
            {
                lock (PropertyTitleCacheLock)
                {
                    PropertyTitleCacheLanguage = lang;
                    PropertyTitleCacheRevision = rev;
                    PropertyTitleCache = map;
                }
            }
            return map;
        }

        internal static bool IsAvailableOnMainThread(out string message)
        {
            message = string.Empty;
            if (ServiceInterfaceType == null)
            {
                message = "IEffectMapperService type is not present in this game build.";
                return false;
            }
            if (MiGetConstructibleEffects == null && MiGetSimulationEventEffects == null &&
                MiGetUnlockEmpireBonusEffects == null && MiGetCostModifier == null &&
                MiGetStatusEffectsPreview == null && MiGetUnitProperties == null &&
                MiGetUnitPropertiesByGuid == null && MiGetVeterancyEffects == null)
            {
                message = "No EffectMapper evaluation method could be reflected from this game build.";
                return false;
            }
            if (DefinitionEvaluationHelpers.ResolveService(ServiceInterfaceType) == null)
            {
                message = "IEffectMapperService is not bound yet (the game may still be loading or leaving a match).";
                return false;
            }
            return true;
        }

        internal static bool TryEnterEvaluation(int timeoutMs)
        {
            try { return EvaluationGate.Wait(Math.Max(1, timeoutMs)); }
            catch { CaptureDiagnostics.Unavailable(); return false; }
        }

        internal static void ExitEvaluation()
        {
            try { EvaluationGate.Release(); }
            catch { CaptureDiagnostics.Unavailable(); }
        }

        internal sealed class EffectLinesSnapshot
        {
            internal readonly List<string> SimpleEffectLines = new List<string>();
            internal readonly List<string> Conditions = new List<string>();
            internal readonly List<string> EffectLines = new List<string>();
            internal readonly List<int> ConditionIndexPerEffect = new List<int>();
            internal readonly List<bool> HasConditionIndex = new List<bool>();
            internal readonly List<string> BreakdownLines = new List<string>();
            internal readonly List<string> CostModifierLines = new List<string>();

            internal int TotalLineCount
            {
                get { return SimpleEffectLines.Count + EffectLines.Count + CostModifierLines.Count + Conditions.Count + BreakdownLines.Count; }
            }

            internal void Capture(EffectEvaluation evaluation, LocalizedCostModifierLineCollection costModifiers, bool captureCostModifiers)
            {
                int[] conditionRemap = CopyConditions(evaluation.Conditions, evaluation.ConditionCount);
                CopyEffectLines(evaluation, conditionRemap);
                DefinitionEvaluationHelpers.CopyLines(evaluation.SimpleEffectLines, evaluation.SimpleEffectsCount, SimpleEffectLines);
                DefinitionEvaluationHelpers.CopyLines(evaluation.BreakdownLines, evaluation.BreakdownCount, BreakdownLines);
                if (captureCostModifiers)
                    DefinitionEvaluationHelpers.CopyLines(costModifiers.CostModifierLines, costModifiers.CostModifierCount, CostModifierLines);
            }

            private int[] CopyConditions(string[] source, int count)
            {
                if (source == null || count <= 0) return null;
                int safeCount = Math.Min(count, source.Length);
                var remap = new int[safeCount];
                for (int i = 0; i < safeCount; i++)
                {
                    remap[i] = Conditions.Count;
                    Conditions.Add(source[i]);
                }
                return remap;
            }

            private void CopyEffectLines(EffectEvaluation evaluation, int[] conditionRemap)
            {
                string[] source = evaluation.EffectLines;
                if (source == null || evaluation.EffectCount <= 0) return;
                int[] mapping = evaluation.ConditionIndexPerEffect;
                int safeCount = Math.Min(evaluation.EffectCount, source.Length);
                for (int i = 0; i < safeCount; i++)
                {
                    if (string.IsNullOrEmpty(source[i])) continue;
                    bool hasIndex = mapping != null && i < mapping.Length;
                    HasConditionIndex.Add(hasIndex);
                    int rawIndex = hasIndex ? mapping[i] : -1;
                    EffectLines.Add(source[i]);
                    ConditionIndexPerEffect.Add(conditionRemap != null && rawIndex >= 0 && rawIndex < conditionRemap.Length
                        ? conditionRemap[rawIndex]
                        : rawIndex);
                }
            }
        }

        internal sealed class OperationSpec
        {
            internal string Label = string.Empty;
            internal string EngineSource = string.Empty;
            internal bool Optional;
            internal Func<RequestAsyncOperation> Create;
            internal Action<RequestAsyncOperation> Capture;
        }

        internal sealed class OperationOutcome
        {
            internal string Label = string.Empty;
            internal string EngineSource = string.Empty;
            internal bool Optional;
            internal bool Succeeded;
            internal string FailureReason = string.Empty;
            internal string FailureMessage = string.Empty;
        }

        private sealed class OperationState
        {
            internal OperationSpec Spec;
            internal RequestAsyncOperation Operation;
            internal int TerminalState;
            internal string FailureReason = string.Empty;
            internal string FailureMessage = string.Empty;

            internal void MarkFailed(string reason, string message)
            {
                FailureReason = reason ?? DefinitionInspectionCodes.FailureReasonEngineEvaluationFailed;
                FailureMessage = message ?? string.Empty;
                Interlocked.Exchange(ref TerminalState, 2);
            }
        }

        private sealed class BatchTracker
        {
            internal int Pending;
            internal int Abandoned;
            internal readonly ManualResetEventSlim Done = new ManualResetEventSlim(false);

            internal bool IsAbandoned
            {
                get { return Volatile.Read(ref Abandoned) != 0; }
            }

            internal void SignalCompletion()
            {
                if (Interlocked.Decrement(ref Pending) > 0) return;
                try { Done.Set(); } catch { CaptureDiagnostics.Unavailable(); }
            }
        }

        internal static bool TryRunBatch(
            IReadOnlyList<OperationSpec> specs,
            int timeoutMs, Func<bool> stillCurrent, DefinitionReadScope scope,
            out List<OperationOutcome> outcomes,
            out string batchFailureReason,
            out string batchFailureMessage)
        {
            outcomes = new List<OperationOutcome>();
            batchFailureReason = string.Empty;
            batchFailureMessage = string.Empty;
            if (specs == null || specs.Count == 0) return true;
            int timeout = Math.Max(50, timeoutMs);
            int total = specs.Count;
            var stopwatch = Stopwatch.StartNew();
            var states = new OperationState[total];
            var tracker = new BatchTracker { Pending = total };
            var dispatchDone = new ManualResetEventSlim(false);
            Exception dispatchError = null;

            Plugin.EnqueueMainThread(() =>
            {
                try
                {
                    if (tracker.IsAbandoned) return;
                    if (!DefinitionEvaluationHelpers.OnDefinitionThread)
                    {
                        Volatile.Write(ref tracker.Abandoned, 1);
                        return;
                    }
                    for (int i = 0; i < total; i++)
                    {
                        if (tracker.IsAbandoned) return;
                        OperationSpec spec = specs[i];
                        var state = new OperationState { Spec = spec };
                        states[i] = state;
                        try
                        {
                            if (stillCurrent == null || !stillCurrent())
                                throw new InvalidOperationException("The inspection expired before dispatch.");
                            RequestAsyncOperation operation = spec.Create != null ? spec.Create() : null;
                            if (operation == null)
                                throw new EffectMapperUnavailableException(spec.EngineSource + " did not return an async operation.");
                            state.Operation = operation;
                            operation.UponCompletion(op => OnOperationCompleted(state, op, tracker));
                            operation.UponException((op, ex) => OnOperationFailed(state, op, ex, tracker));
                        }
                        catch (Exception ex)
                        {
                            string reason = ex is EffectMapperUnavailableException
                                ? DefinitionInspectionCodes.FailureReasonEffectMapperUnavailable
                                : DefinitionInspectionCodes.FailureReasonEngineEvaluationFailed;
                            state.MarkFailed(reason, DefinitionEvaluationHelpers.ExtractMessage(ex));
                            tracker.SignalCompletion();
                        }
                    }
                }
                catch (Exception ex)
                {
                    dispatchError = ex;
                    DefinitionEvaluationHelpers.MarkBatchUndispatched(
                        states.Length, i => states[i] != null, i => Volatile.Read(ref states[i].TerminalState),
                        i => states[i] = new OperationState { Spec = specs[i] },
                        (i, r, m) => states[i].MarkFailed(r, m), tracker.SignalCompletion, ex);
                }
                finally { try { dispatchDone.Set(); } catch { CaptureDiagnostics.Unavailable(); } }
            });

            DefinitionEvaluationHelpers.BuildTimeoutMessages(out string dispatchMsg, out string drainSuffix,
                out string evalDrainFailMsg, out string evalCancelMsg, out string optTimeoutMsg, timeout);
            // One stable delegate per batch for the HUD's pending-action set.
            // Do not gate the independent cancellation and cleanup pass.
            Func<bool> waiting = () => dispatchDone.IsSet && !tracker.Done.IsSet &&
                Volatile.Read(ref tracker.Pending) > 0 && !tracker.IsAbandoned && stopwatch.ElapsedMilliseconds < timeout;
            Action pump = () => DefinitionEvaluationHelpers.PumpTickets(scope, waiting);
            if (DefinitionEvaluationHelpers.WaitUntilSignal(dispatchDone, stopwatch, timeout, pump))
            {
                bool drained = AbandonAndDrain(states, tracker, CleanupTimeoutMs);
                outcomes = BuildTimeoutOutcomes(specs, total);
                batchFailureReason = DefinitionInspectionCodes.FailureReasonTimedOut;
                batchFailureMessage = dispatchMsg + (drained ? string.Empty : drainSuffix);
                return false;
            }
            // An inline worker fallback has not created any operation. Refuse the whole batch,
            // including the case where every requested operation was optional.
            if (tracker.IsAbandoned)
            {
                batchFailureReason = DefinitionInspectionCodes.FailureReasonEffectMapperUnavailable;
                batchFailureMessage = "Definition evaluation requires the Unity main-thread host.";
                return false;
            }
            if (DefinitionEvaluationHelpers.WaitUntilSignal(tracker.Done, stopwatch, timeout, pump) && !tracker.Done.IsSet)
            {
                bool drained = AbandonAndDrain(states, tracker, CleanupTimeoutMs);
                var localOutcomes = BuildOutcomes(states, specs, total, true);
                outcomes = localOutcomes;
                if (!drained)
                {
                    batchFailureReason = DefinitionInspectionCodes.FailureReasonTimedOut;
                    batchFailureMessage = evalDrainFailMsg;
                    return false;
                }
                if (DefinitionEvaluationHelpers.HasUnresolvedNonOptional(localOutcomes.Count, i => localOutcomes[i].Succeeded, i => localOutcomes[i].Optional))
                {
                    batchFailureReason = DefinitionInspectionCodes.FailureReasonTimedOut;
                    batchFailureMessage = evalCancelMsg;
                    return false;
                }
                batchFailureMessage = optTimeoutMsg;
                return true;
            }
            if (dispatchError != null && tracker.Pending > 0)
            {
                batchFailureReason = DefinitionInspectionCodes.FailureReasonEngineEvaluationFailed;
                batchFailureMessage = DefinitionEvaluationHelpers.ExtractMessage(dispatchError);
                return false;
            }
            outcomes = BuildOutcomes(states, specs, total, false);
            return true;
        }

        private static void OnOperationCompleted(OperationState state, RequestAsyncOperation operation, BatchTracker tracker)
        {
            if (tracker.IsAbandoned)
            {
                Interlocked.CompareExchange(ref state.TerminalState, 3, 0);
                tracker.SignalCompletion();
                SafeDismiss(operation);
                return;
            }
            bool captured = false;
            string captureError = null;
            try
            {
                state.Spec?.Capture?.Invoke(operation);
                captured = true;
            }
            catch (Exception ex) { captureError = DefinitionEvaluationHelpers.ExtractMessage(ex); }

            if (captured) Interlocked.Exchange(ref state.TerminalState, 1);
            else state.MarkFailed(DefinitionInspectionCodes.FailureReasonEngineEvaluationFailed, "Result capture failed: " + captureError);

            tracker.SignalCompletion();
            SafeDismiss(operation);
        }

        private static void OnOperationFailed(OperationState state, RequestAsyncOperation operation, Exception exception, BatchTracker tracker)
        {
            if (tracker.IsAbandoned)
            {
                Interlocked.CompareExchange(ref state.TerminalState, 3, 0);
                tracker.SignalCompletion();
                SafeDismiss(operation);
                return;
            }
            state.MarkFailed(DefinitionInspectionCodes.FailureReasonEngineEvaluationFailed,
                exception == null || string.IsNullOrEmpty(exception.Message)
                    ? "Engine evaluation raised an unspecified exception."
                    : exception.Message);
            tracker.SignalCompletion();
            SafeDismiss(operation);
        }

        private static List<OperationOutcome> BuildOutcomes(OperationState[] states, IReadOnlyList<OperationSpec> specs, int total, bool timedOut)
        {
            var outcomes = new List<OperationOutcome>(total);
            for (int i = 0; i < total; i++)
            {
                OperationSpec spec = specs[i];
                OperationState state = states[i];
                DefinitionEvaluationHelpers.ClassifyOutcome(
                    state != null, state != null ? Volatile.Read(ref state.TerminalState) : 0,
                    state != null ? state.FailureReason : string.Empty,
                    state != null ? state.FailureMessage : string.Empty,
                    timedOut, out bool succeeded, out string reason, out string message);
                outcomes.Add(new OperationOutcome
                {
                    Label = spec.Label, EngineSource = spec.EngineSource, Optional = spec.Optional,
                    Succeeded = succeeded, FailureReason = reason, FailureMessage = message
                });
            }
            return outcomes;
        }

        private static List<OperationOutcome> BuildTimeoutOutcomes(IReadOnlyList<OperationSpec> specs, int total)
        {
            var outcomes = new List<OperationOutcome>(total);
            for (int i = 0; i < total; i++)
            {
                outcomes.Add(new OperationOutcome
                {
                    Label = specs[i].Label, EngineSource = specs[i].EngineSource, Optional = specs[i].Optional,
                    FailureReason = DefinitionInspectionCodes.FailureReasonTimedOut,
                    FailureMessage = "Unity main-thread dispatch timed out; operation was never dispatched."
                });
            }
            return outcomes;
        }

        private static bool AbandonAndDrain(OperationState[] states, BatchTracker tracker, int cleanupTimeoutMs)
        {
            Volatile.Write(ref tracker.Abandoned, 1);
            var drained = new DefinitionEvaluationHelpers.CallbackCompletion();
            Plugin.EnqueueMainThread(() =>
            {
                if (!DefinitionEvaluationHelpers.OnDefinitionThread)
                {
                    drained.Set(false);
                    return;
                }
                try
                {
                    for (int i = 0; i < states.Length; i++)
                    {
                        OperationState state = states[i];
                        if (state == null || Interlocked.CompareExchange(ref state.TerminalState, 3, 0) != 0) continue;
                        if (state.Operation != null) DefinitionEvaluationHelpers.SafeAction(() => state.Operation.Cancel(), null);
                    }
                    try { SandboxManager.RaiseTicketsFromCallingThread(false); } catch { CaptureDiagnostics.Unavailable(); }
                }
                finally
                {
                    try { drained.Set(); } catch { CaptureDiagnostics.Unavailable(); }
                }
            });
            return drained.Wait(Math.Max(50, cleanupTimeoutMs));
        }

        private static void SafeDismiss(RequestAsyncOperation operation)
        {
            if (operation != null) DefinitionEvaluationHelpers.SafeAction(() => operation.Dismiss(), "[EffectMapperAccess] Dismiss failed: ");
        }

        internal static bool TryRunOnMainThread<T>(Func<T> func, int timeoutMs, out T result, out string error, out bool timedOut) =>
            DefinitionEvaluationHelpers.TryRunOnMainThread(func, timeoutMs, out result, out error, out timedOut);

        private static RequestAsyncOperation Invoke(MethodInfo method, string apiName, params object[] arguments)
        {
            object raw = DefinitionEvaluationHelpers.InvokeServiceMethod(ServiceInterfaceType, method, apiName, msg => new EffectMapperUnavailableException(msg), arguments);
            RequestAsyncOperation operation = raw as RequestAsyncOperation;
            if (operation == null) throw new EffectMapperUnavailableException(apiName + " did not return a RequestAsyncOperation.");
            return operation;
        }

        private static OperationSpec MakeSpec(string label, string source, bool optional, Func<RequestAsyncOperation> create, Action<RequestAsyncOperation> capture) =>
            new OperationSpec { Label = label, EngineSource = source, Optional = optional, Create = create, Capture = capture };

        internal static OperationSpec CreateConstructibleSpec(string label, string engineSource, ConstructibleDefinition definition, SimulationEntityGUID context, EffectLinesSnapshot snapshot, bool optional) =>
            MakeSpec(label, engineSource, optional, () => Invoke(MiGetConstructibleEffects, "GetConstructibleEffects", definition, context),
                op => { var t = (ConstructibleEffectAsyncOperation)op; snapshot.Capture(t.EffectEvaluation, t.LocalizedCostModifierLineCollection, true); });

        internal static OperationSpec CreateSimulationEventSpec(string label, string engineSource, SimulationEventEffect[] effects, int viewerEmpireIndex, EffectLinesSnapshot snapshot, bool optional) =>
            MakeSpec(label, engineSource, optional, () => Invoke(MiGetSimulationEventEffects, "GetSimulationEventEffectsEvaluation", effects, viewerEmpireIndex),
                op => { var t = (SimulationEventEffectsAsyncOperation)op; snapshot.Capture(t.EffectEvaluation, t.LocalizedCostModifierLineCollection, true); });

        internal static OperationSpec CreateDescriptorSpec(string label, string engineSource, string descriptorName, EffectLinesSnapshot snapshot, bool optional) =>
            MakeSpec(label, engineSource, optional, () => Invoke(MiGetUnlockEmpireBonusEffects, "GetUnlockEmpireBonusEffects", new StaticString(descriptorName ?? string.Empty)),
                op => { var t = (UnlockEmpireBonusEffectAsyncOperation)op; snapshot.Capture(t.EffectEvaluation, default(LocalizedCostModifierLineCollection), false); });

        internal static OperationSpec CreateCostModifierSpec(string label, string engineSource, CostModifierDefinition definition, EffectLinesSnapshot snapshot, bool optional) =>
            MakeSpec(label, engineSource, optional, () => Invoke(MiGetCostModifier, "GetCostModifierAsyncOperation", definition),
                op => { var t = (CostModifierAsyncOperation)op; snapshot.Capture(default(EffectEvaluation), t.LocalizedCostModifierLineCollection, true); });

        internal static OperationSpec CreateStatusPreviewSpec(string label, string engineSource, string statusName, int duration, EffectLinesSnapshot snapshot, bool optional) =>
            MakeSpec(label, engineSource, optional, () => Invoke(MiGetStatusEffectsPreview, "GetStatusEffectsPreview", new StaticString(statusName ?? string.Empty), duration),
                op => { var t = (StatusInfosEffectsPreviewAsyncOperation)op; snapshot.Capture(t.EffectEvaluation, t.LocalizedCostModifierLineCollection, true); });

        internal static OperationSpec CreateUnitPropertiesSpec(string label, string engineSource, UnitDefinition definition, UnitPropertiesSnapshot snapshot, bool optional) =>
            MakeSpec(label, engineSource, optional, () => Invoke(MiGetUnitProperties, "GetUnitProperties", definition, SimulationEntityGUID.Zero),
                op => { var t = (UnitPropertiesAsyncOperation)op; snapshot.Capture(t.UnitPropertiesEvaluation); });

        internal static OperationSpec CreateUnitInstancePropertiesSpec(string label, string engineSource, SimulationEntityGUID unitGuid, UnitPropertiesSnapshot snapshot, bool optional) =>
            MakeSpec(label, engineSource, optional, () => Invoke(MiGetUnitPropertiesByGuid, "GetUnitProperties", unitGuid),
                op => { var t = (UnitPropertiesAsyncOperation)op; snapshot.Capture(t.UnitPropertiesEvaluation, true); });

        internal static OperationSpec CreateVeterancySpec(string label, string engineSource, SimulationEntityGUID unitGuid, VeterancySnapshot snapshot, EffectLinesSnapshot appliedEffects, EffectLinesSnapshot nextEffects, bool optional) =>
            MakeSpec(label, engineSource, optional, () => Invoke(MiGetVeterancyEffects, "GetVeterancyEffectsAsyncOperation", unitGuid),
                op => { var t = (VeterancyEffectsAsyncOperation)op; snapshot.Capture(t.VeterancyEvaluation); appliedEffects?.Capture(t.AlreadyAppliedEffectsEffectEvaluation, default(LocalizedCostModifierLineCollection), false); nextEffects?.Capture(t.NextEffectToBeUnlockedEffectEvaluation, default(LocalizedCostModifierLineCollection), false); });
    }
}
