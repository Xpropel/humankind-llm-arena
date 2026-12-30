using System;
using System.Collections.Generic;
using System.Reflection;
using System.Threading;
using Amplitude.Mercury.Interop;
using Amplitude.Mercury.Simulation;
using HarmonyLib;
using HumankindArena.Contracts;

namespace HumankindLLMBridge
{
    /// <summary>
    /// Strictly gated Harmony prefix on <c>PresentationBattle.OnBattleResultAcknowledge</c>.
    /// Suppresses native single-human instant auto-ack ONLY in <c>ZeroRender</c> or
    /// <c>PureSandboxHeadless</c> mode when <see cref="ZeroRenderBattleAckShim.ShouldSuppressPresentationResultAck"/>
    /// is true (<c>AutoAckBattleResult == false</c> or <c>AutoAckBattleResultDelayMs &gt; 0</c>),
    /// so Phase A holds <c>BattleState == ResultAcknowledge (17)</c> and Phase B emits a live
    /// <c>OrderBattleResultAcknowledge (137)</c>. Normal human render mode is 100% untouched.
    /// </summary>
    [HarmonyPatch]
    internal static class PresentationBattleResultAckGatePatch
    {
        private const string TargetTypeName = "Amplitude.Mercury.Presentation.PresentationBattle";
        private const string TargetMethodName = "OnBattleResultAcknowledge";

        private static readonly object LogLock = new object();
        private static readonly HashSet<ulong> LoggedBattleGuids = new HashSet<ulong>();
        private static readonly Type PresentationBattleType = AccessTools.TypeByName(TargetTypeName);
        private static readonly FieldInfo FiBattleGuid = PresentationBattleType != null
            ? AccessTools.Field(PresentationBattleType, "BattleGuid")
            : null;

        private static volatile bool _isBound;
        private static int _boundLogEmitted;
        private static int _skippedLogEmitted;
        private static int _failedLogEmitted;

        internal static bool IsBound => _isBound;

        internal static void ResetLogLatch()
        {
            lock (LogLock)
                LoggedBattleGuids.Clear();
        }

        private static MethodBase TargetMethod()
        {
            if (PresentationBattleType == null)
                return null;

            Type refActionType = typeof(BattleReportAction).MakeByRefType();
            Type valActionType = typeof(BattleReportAction);
            MethodInfo[] methods = PresentationBattleType.GetMethods(
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);

            MethodInfo exactRef = null;
            int refMatches = 0;
            MethodInfo exactVal = null;
            int valMatches = 0;

            for (int i = 0; i < methods.Length; i++)
            {
                MethodInfo m = methods[i];
                if (!string.Equals(m.Name, TargetMethodName, StringComparison.Ordinal) ||
                    m.ReturnType != typeof(void))
                    continue;
                ParameterInfo[] parameters = m.GetParameters();
                if (parameters.Length != 1)
                    continue;
                Type paramType = parameters[0].ParameterType;
                if (paramType == refActionType)
                {
                    exactRef = m;
                    refMatches++;
                }
                else if (paramType == valActionType)
                {
                    exactVal = m;
                    valMatches++;
                }
            }

            if (refMatches == 1)
                return exactRef;
            if (refMatches == 0 && valMatches == 1)
                return exactVal;
            return null;
        }

        private static bool Prepare()
        {
            try
            {
                MethodBase target = TargetMethod();
                bool bound = target != null;
                _isBound = bound;
                if (!bound)
                {
                    if (Interlocked.CompareExchange(ref _skippedLogEmitted, 1, 0) == 0)
                    {
                        Plugin.Log?.LogWarning(
                            "[BattleAckShim] PresentationBattleResultAckGatePatch skipped: " +
                            TargetTypeName + "." + TargetMethodName + " not uniquely resolved.");
                    }
                }
                else
                {
                    if (Interlocked.CompareExchange(ref _boundLogEmitted, 1, 0) == 0)
                    {
                        Plugin.Log?.LogInfo(
                            "[BattleAckShim] PresentationBattleResultAckGatePatch bound to " +
                            TargetTypeName + "." + target.Name + ".");
                    }
                }
                return bound;
            }
            catch (Exception ex)
            {
                _isBound = false;
                CaptureDiagnostics.Unavailable();
                if (Interlocked.CompareExchange(ref _failedLogEmitted, 1, 0) == 0)
                {
                    Plugin.Log?.LogWarning(
                        "[BattleAckShim] PresentationBattleResultAckGatePatch prepare failed: " + ex.GetType().Name);
                }
                return false;
            }
        }

        private static bool Prefix(object __instance)
        {
            if (!(RenderModeController.IsZeroRender ||
                  RenderModeController.Mode == RenderExecutionMode.PureSandboxHeadless))
                return true;

            if (!ZeroRenderBattleAckShim.ShouldSuppressPresentationResultAck())
                return true;

            LogSuppressedOnce(__instance);
            return false;
        }

        private static void LogSuppressedOnce(object instance)
        {
            try
            {
                ulong battleGuid = 0UL;
                if (instance != null && FiBattleGuid != null)
                {
                    object raw = FiBattleGuid.GetValue(instance);
                    if (raw is SimulationEntityGUID seg)
                        battleGuid = (ulong)seg;
                    else if (raw is ulong u)
                        battleGuid = u;
                }

                bool firstLog;
                lock (LogLock)
                    firstLog = LoggedBattleGuids.Add(battleGuid);

                if (firstLog)
                {
                    Plugin.Log?.LogInfo(
                        "[BattleAckShim] Suppressed PresentationBattle.OnBattleResultAcknowledge battle=" +
                        battleGuid +
                        " autoAck=" + ZeroRenderBattleAckShim.AutoAckBattleResult +
                        " delayMs=" + ZeroRenderBattleAckShim.AutoAckBattleResultDelayMs +
                        " (holding State 17 for player/shim Order 137).");
                }
            }
            catch (Exception)
            {
                CaptureDiagnostics.Unavailable();
            }
        }
    }
}
