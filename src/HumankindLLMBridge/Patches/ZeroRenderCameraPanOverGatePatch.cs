using System.Threading;
using HarmonyLib;
using HumankindArena.Contracts;

namespace HumankindLLMBridge
{
    /// <summary>
    /// Strictly gated static Harmony prefixes suppressing <c>CameraSequenceActionProgress_PanOver</c>
    /// (<c>OnActionUpdate</c> / <c>GetRivalCapital</c>) solely in <c>ZeroRender</c> or
    /// <c>PureSandboxHeadless</c> mode to prevent GameOver/post-battle camera NRE/IOORE spam
    /// observed in SR29r2-A2 (585 Unity errors). Normal human render mode is 100% untouched.
    /// </summary>
    internal static class ZeroRenderCameraPanOverGatePatch
    {
        private static volatile bool _onActionUpdateBound;
        private static volatile bool _getRivalCapitalBound;
        private static int _boundLogEmitted;
        private static int _suppressedLogEmitted;

        internal static bool IsBound => _onActionUpdateBound && _getRivalCapitalBound;

        private static void MarkBoundLogIfReady()
        {
            if (_onActionUpdateBound && _getRivalCapitalBound &&
                Interlocked.CompareExchange(ref _boundLogEmitted, 1, 0) == 0)
            {
                Plugin.Log?.LogInfo(
                    "[ZeroRender] ZeroRenderCameraPanOverGatePatch enabled for " +
                    "CameraSequenceActionProgress_PanOver.OnActionUpdate and GetRivalCapital " +
                    "(suppressed only in ZeroRender/PureSandboxHeadless).");
            }
        }

        internal static void MarkOnActionUpdateBound()
        {
            _onActionUpdateBound = true;
            MarkBoundLogIfReady();
        }

        internal static void MarkGetRivalCapitalBound()
        {
            _getRivalCapitalBound = true;
            MarkBoundLogIfReady();
        }

        internal static bool ShouldAllow()
        {
            if (!(RenderModeController.IsZeroRender ||
                  RenderModeController.Mode == RenderExecutionMode.PureSandboxHeadless))
                return true;

            if (Interlocked.CompareExchange(ref _suppressedLogEmitted, 1, 0) == 0)
            {
                Plugin.Log?.LogInfo(
                    "[ZeroRender] Suppressing CameraSequenceActionProgress_PanOver callbacks in " +
                    RenderModeController.Mode + " mode.");
            }
            return false;
        }

        [HarmonyPatch("Amplitude.Mercury.Presentation.CameraSequenceActionProgress_PanOver, Assembly-CSharp", "OnActionUpdate")]
        internal static class Patch_PanOver_OnActionUpdate
        {
            private static bool Prepare()
            {
                MarkOnActionUpdateBound();
                return true;
            }

            private static bool Prefix() => ShouldAllow();
        }

        [HarmonyPatch("Amplitude.Mercury.Presentation.CameraSequenceActionProgress_PanOver, Assembly-CSharp", "GetRivalCapital")]
        internal static class Patch_PanOver_GetRivalCapital
        {
            private static bool Prepare()
            {
                MarkGetRivalCapitalBound();
                return true;
            }

            private static bool Prefix() => ShouldAllow();
        }
    }
}
