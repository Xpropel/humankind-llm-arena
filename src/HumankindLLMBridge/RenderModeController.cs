using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using Amplitude.Framework;
using Amplitude.Framework.Networking;
using Amplitude.Mercury;
using Amplitude.Mercury.Interop;
using Amplitude.Mercury.Presentation;
using Amplitude.Mercury.Sandbox;
using Amplitude.Mercury.Terrain;
using BepInEx.Configuration;
using HarmonyLib;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;
using UnityEngine;
using UnityEngine.Rendering;
using Math = System.Math;

namespace HumankindLLMBridge
{
    /// <summary>
    /// Implements BOTH low-overhead execution modes:
    /// - Approach 2 (ZeroRender, default): keeps Unity DX11 + Presentation valid so you can toggle
    ///   3D rendering ON/OFF live at any time (F8 or HTTP API) while driving GPU usage to ~0% via
    ///   disabled Cameras + OnDemandRendering + Application.runInBackground + NoPawnPhysic.
    /// - Approach 3 (PureSandboxHeadless, server mode): activated via --arena-headless / -nographics /
    ///   -batchmode / env HUMANKIND_ARENA_MODE=PureSandboxHeadless / BepInEx config. Bypasses 3D
    ///   Presentation & Terrain GPU initialization completely and sends synthetic
    ///   PresentationStartedInstruction handshake to Sandbox.
    /// </summary>
    internal static class RenderModeController
    {
        private static readonly object StateLock = new object();

        private static volatile int _mode = (int)RenderExecutionMode.ZeroRender;
        private static volatile int _startupMode = (int)RenderExecutionMode.ZeroRender;
        private static volatile int _targetFps = 15;
        private static volatile int _renderFrameInterval = 15;
        private static volatile bool _muteAudio = true;
        private static volatile bool _alwaysSkipVideos = true;
        private static volatile bool _disableTelemetryAndCloudSync = true;
        private static string _lastNote = string.Empty;
        private static string _cachedGraphicsDeviceType = "Unknown";

        private static readonly HashSet<Camera> DisabledCameras = new HashSet<Camera>();
        private static float _lastCameraSweepTime;
        private static float _lastHeadlessPresentTime;

        private static readonly MethodInfo MiAppBaseStart =
            AccessTools.Method(typeof(ApplicationMercuryTerrain), "<>n__0");
        private static readonly MethodInfo MiAppLoadPlugins =
            AccessTools.Method(typeof(Amplitude.Framework.Application), "DoLoadPluginsScenes", new[] { typeof(Assembly) });
        private static readonly MethodInfo MiAppReloadRuntime =
            AccessTools.Method(typeof(ApplicationMercuryTerrain), "DoReloadRuntime");

        public static RenderExecutionMode Mode => (RenderExecutionMode)_mode;
        public static RenderExecutionMode StartupMode => (RenderExecutionMode)_startupMode;
        private static int originalVsync,originalFps,originalInterval;
        private static bool originalAudio,originalPawnPhysics;
        public static bool IsPureHeadless => Mode == RenderExecutionMode.PureSandboxHeadless;
        public static bool IsZeroRender => Mode == RenderExecutionMode.ZeroRender;
        // Mirror PresentationBattleController.OnUpdate's two startup checks only.
        // The controller owns the result report even with all 3D cameras disabled.
        // Never inspect local-player settings, presentation battles or other seats.
        internal static bool? NativeBattleResultPresentation()
        {
            if (IsPureHeadless && StartupMode==RenderExecutionMode.PureSandboxHeadless)return false;
            if ((Mode!=RenderExecutionMode.Normal && !IsZeroRender) ||
                (StartupMode!=RenderExecutionMode.Normal && StartupMode!=RenderExecutionMode.ZeroRender))return null;
            var startup=Presentation.PresentationStartupController;
            var battles=Presentation.PresentationBattleReportController;
            if (startup==null || battles==null)return null;
            bool active=startup.IsGameStarted &&
                battles.Status==PresentationController.PresentationControllerStatusEnum.Started;
            if (!ReferenceEquals(startup,Presentation.PresentationStartupController) ||
                !ReferenceEquals(battles,Presentation.PresentationBattleReportController))return null;
            return active;
        }

        public static bool AlwaysSkipVideos => _alwaysSkipVideos;
        public static bool DisableTelemetryAndCloudSync => _disableTelemetryAndCloudSync;

        public static void Initialize(ConfigFile config)
        {
            originalVsync=QualitySettings.vSyncCount;
            originalFps=UnityEngine.Application.targetFrameRate;
            originalAudio=AudioListener.pause;
            originalInterval=OnDemandRendering.renderFrameInterval;
            originalPawnPhysics=MercuryPreferences.NoPawnPhysic;
            var cfgStartup = config.Bind(
                "Performance",
                "StartupRenderMode",
                "ZeroRender",
                "Initial render execution mode: Normal, ZeroRender (Approach 2, ~0% GPU, F8 live toggle), or PureSandboxHeadless (Approach 3, server no-presentation mode).");

            var minimize=config.Bind("Performance","MinimizeZeroRenderOnStartup",false,
                "Minimize the game's own Unity window once when starting in ZeroRender. Restore from the taskbar and press F8 for 3D.");
            var background=config.Bind("Performance","KeepZeroRenderMinimized",false,
                "Keep only the game window minimized in ZeroRender. Restore and press F8 within six seconds to show 3D.");
            var cfgFps = config.Bind(
                "Performance",
                "ZeroRenderTargetFps",
                15,
                "Unity Update() target FPS in ZeroRender mode (keeps hotkeys and coroutines responsive while 3D cameras remain off).");

            var cfgInterval = config.Bind(
                "Performance",
                "ZeroRenderFrameInterval",
                15,
                "Unity OnDemandRendering.renderFrameInterval in ZeroRender mode (default 15 at 15 FPS = 1 status frame/sec so DWM stays responsive with ~0% GPU).");

            var cfgMute = config.Bind(
                "Performance",
                "ZeroRenderMuteAudio",
                true,
                "Mute audio while ZeroRender mode is active.");

            var cfgSkipVideos = config.Bind(
                "Performance",
                "AlwaysSkipVideos",
                true,
                "Always skip splash screens and all intro/era/wonder/end-game movies (even when viewing 3D in Normal mode).");

            var cfgDisableTelemetry = config.Bind(
                "Network",
                "DisableTelemetryAndCloudSync",
                true,
                "Disable Amplitude telemetry (--noanalytics) and remote cloud-save sync so saves remain strictly local.");

            var cfgForceLanguage = config.Bind(
                "Localization",
                "ForceLanguage",
                string.Empty,
                "Force HUMANKIND in-game UI and extracted localization strings to a specific language code (e.g. en-US). Leave empty to keep user setting.");

            var overrideSaved=config.Bind("Localization","OverrideSavedLanguage",false,
                "Opt into the ForceLanguage value. Older plugin configs populated it automatically.");
            LocalizationResolver.DesiredLanguage=overrideSaved.Value ? cfgForceLanguage.Value : string.Empty;

            RenderExecutionMode resolved = RenderExecutionMode.ZeroRender;
            if (Enum.TryParse<RenderExecutionMode>(cfgStartup.Value, true, out var parsedCfg))
                resolved = parsedCfg;

            // Environment variable override
            var envMode = Environment.GetEnvironmentVariable("HUMANKIND_ARENA_MODE");
            if (!string.IsNullOrEmpty(envMode) && Enum.TryParse<RenderExecutionMode>(envMode, true, out var parsedEnv))
                resolved = parsedEnv;

            // Command-line override (highest priority)
            _cachedGraphicsDeviceType = SystemInfo.graphicsDeviceType.ToString();
            bool hasNoGraphics = SystemInfo.graphicsDeviceType == GraphicsDeviceType.Null;
            var args = Environment.GetCommandLineArgs();
            for (int i = 0; i < args.Length; i++)
            {
                var a = args[i];
                if (a.Equals("--arena-headless", StringComparison.OrdinalIgnoreCase) ||
                    a.Equals("-nographics", StringComparison.OrdinalIgnoreCase) ||
                    a.Equals("-batchmode", StringComparison.OrdinalIgnoreCase))
                {
                    hasNoGraphics = true;
                }
                else if (a.StartsWith("--arena-mode=", StringComparison.OrdinalIgnoreCase))
                {
                    var val = a.Substring("--arena-mode=".Length).Trim();
                    if (val.Equals("headless", StringComparison.OrdinalIgnoreCase) ||
                        val.Equals("puresandboxheadless", StringComparison.OrdinalIgnoreCase))
                    {
                        resolved = RenderExecutionMode.PureSandboxHeadless;
                    }
                    else if (val.Equals("normal", StringComparison.OrdinalIgnoreCase))
                    {
                        resolved = RenderExecutionMode.Normal;
                    }
                    else if (val.Equals("zerorender", StringComparison.OrdinalIgnoreCase))
                    {
                        resolved = RenderExecutionMode.ZeroRender;
                    }
                }
            }

            if (hasNoGraphics)
                resolved = RenderExecutionMode.PureSandboxHeadless;

            lock (StateLock)
            {
                _startupMode = (int)resolved;
                _mode = (int)resolved;
                _targetFps = cfgFps.Value>0 || cfgFps.Value==-1 ? cfgFps.Value : originalFps;
                _renderFrameInterval = cfgInterval.Value>0 ? cfgInterval.Value : originalInterval;
                _muteAudio = cfgMute.Value;
                _alwaysSkipVideos = cfgSkipVideos.Value;
                _disableTelemetryAndCloudSync = cfgDisableTelemetry.Value;
                _lastNote = resolved == RenderExecutionMode.PureSandboxHeadless
                    ? "Startup PureSandboxHeadless mode active (Presentation bypassed)."
                    : (resolved == RenderExecutionMode.ZeroRender
                        ? "Startup ZeroRender mode active (3D GPU paused; press F8 to restore 3D graphics)."
                        : "Normal 3D rendering mode active.");
            }

            Plugin.Log?.LogInfo($"[RenderMode] Initialized: Mode={Mode}, GraphicsDevice={SystemInfo.graphicsDeviceType}, TargetFPS={_targetFps}, FrameInterval={_renderFrameInterval}, AlwaysSkipVideos={_alwaysSkipVideos}, DisableTelemetryAndCloudSync={_disableTelemetryAndCloudSync}");
            BackgroundGameWindow.Start(minimize.Value && IsZeroRender,background.Value);
            ApplyModeOnMainThread();
        }

        public static RenderConfigDto GetConfig()
        {
            lock (StateLock)
            {
                return new RenderConfigDto
                {
                    Mode = ((RenderExecutionMode)_mode).ToString(),
                    StartupMode = ((RenderExecutionMode)_startupMode).ToString(),
                    TargetFrameRate = _targetFps,
                    RenderFrameInterval = _renderFrameInterval,
                    MuteAudio = _muteAudio,
                    AlwaysSkipVideos = _alwaysSkipVideos,
                    DisableTelemetryAndCloudSync = _disableTelemetryAndCloudSync,
                    NoPawnPhysics = MercuryPreferences.NoPawnPhysic,
                    DisabledCameraCount = DisabledCameras.Count,
                    WindowMinimized = BackgroundGameWindow.Minimized,
                    GraphicsDeviceType = _cachedGraphicsDeviceType,
                    Note = _lastNote
                };
            }
        }

        public static RenderConfigDto ApplyUpdate(RenderConfigUpdateRequest req)
        {
            if (req==null || req.TargetFrameRate is 0 or < -1 || req.RenderFrameInterval<1)
                throw new PlayerInputError("Select a positive render interval and a positive frame rate or the engine's -1 setting.");
            lock (StateLock)
            {
                if (req.Mode!=null)
                {
                    var target=StrictInput.Named<RenderExecutionMode>(req.Mode);
                    if ((_startupMode==(int)RenderExecutionMode.PureSandboxHeadless)!=(target==RenderExecutionMode.PureSandboxHeadless))
                        throw new PlayerInputError("Switching the presentation engine requires a restart. No settings changed.");

                    _mode = (int)target;
                    _lastNote = target == RenderExecutionMode.ZeroRender
                        ? "Switched live to ZeroRender (~0% GPU; press F8 to resume 3D graphics)."
                        : "Switched live to Normal 3D rendering.";
                }

                if (req.TargetFrameRate.HasValue)
                    _targetFps = req.TargetFrameRate.Value;

                if (req.RenderFrameInterval.HasValue)
                    _renderFrameInterval = req.RenderFrameInterval.Value;

                if (req.MuteAudio.HasValue)
                    _muteAudio = req.MuteAudio.Value;

                if (req.AlwaysSkipVideos.HasValue)
                    _alwaysSkipVideos = req.AlwaysSkipVideos.Value;

                if (req.DisableTelemetryAndCloudSync.HasValue)
                    _disableTelemetryAndCloudSync = req.DisableTelemetryAndCloudSync.Value;
            }

            Plugin.EnqueueMainThread(ApplyModeOnMainThread);
            return GetConfig();
        }

        public static void ToggleZeroRenderLive()
        {
            if (StartupMode == RenderExecutionMode.PureSandboxHeadless)
            {
                Plugin.Log?.LogInfo("[RenderMode] F8 ignored in PureSandboxHeadless startup mode.");
                return;
            }

            var next = Mode == RenderExecutionMode.ZeroRender
                ? RenderExecutionMode.Normal
                : RenderExecutionMode.ZeroRender;
            ApplyUpdate(new RenderConfigUpdateRequest { Mode = next.ToString() });
        }

        public static void ApplyModeOnMainThread()
        {
            try
            {
                UnityEngine.Application.runInBackground = true;
                var current = Mode;

                if (current == RenderExecutionMode.PureSandboxHeadless)
                {
                    QualitySettings.vSyncCount = 0;
                    UnityEngine.Application.targetFrameRate = _targetFps;
                    AudioListener.pause = _muteAudio;
                    MercuryPreferences.NoPawnPhysic = true;
                    DisableAllCameras();
                }
                else if (current == RenderExecutionMode.ZeroRender)
                {
                    QualitySettings.vSyncCount = 0;
                    UnityEngine.Application.targetFrameRate = _targetFps;
                    OnDemandRendering.renderFrameInterval = _renderFrameInterval;
                    AudioListener.pause = _muteAudio;
                    MercuryPreferences.NoPawnPhysic = true;
                    // An F8 render change must not enable gameplay test timeouts.
                    DisableAllCameras();
                    Plugin.Log?.LogInfo($"[RenderMode] Applied ZeroRender (FPS={_targetFps}, Interval={_renderFrameInterval}, DisabledCameras={DisabledCameras.Count}, Mute={_muteAudio})");
                }
                else
                {
                    OnDemandRendering.renderFrameInterval=originalInterval;
                    QualitySettings.vSyncCount=originalVsync;
                    UnityEngine.Application.targetFrameRate=originalFps;
                    AudioListener.pause=originalAudio;
                    MercuryPreferences.NoPawnPhysic=originalPawnPhysics;
                    RestoreCameras();
                    SpectatorController.ForceRefreshPresentationVisibility();
                    Plugin.Log?.LogInfo("[RenderMode] Applied Normal 3D rendering.");
                }
            }
            catch (Exception ex)
            {
                Plugin.Log?.LogWarning($"[RenderMode] ApplyModeOnMainThread warning: {ex.Message}");
            }
        }

        public static void TickMainThread()
        {
            float now = Time.realtimeSinceStartup;

            BackgroundGameWindow.Tick(now);
            // Keep newly spawned scene cameras suppressed while in ZeroRender / PureSandboxHeadless
            if (Mode != RenderExecutionMode.Normal && now - _lastCameraSweepTime >= 1.0f)
            {
                _lastCameraSweepTime = now;
                DisableAllCameras();
            }

            // In PureSandboxHeadless, pump Snapshots.Present() once per second when in-game so
            // Amplitude.Mercury.Interop.Snapshots stays fresh even without InGameView/Presentation.
            if (IsPureHeadless && SandboxManager.IsStarted && now - _lastHeadlessPresentTime >= 1.0f)
            {
                _lastHeadlessPresentTime = now;
                try
                {
                    Snapshots.Present();
                }
                catch
                {
                    CaptureDiagnostics.Unavailable(); // Non-fatal while sandbox is transitioning
                }
            }
        }

        private static void DisableAllCameras()
        {
            try
            {
                DisabledCameras.RemoveWhere(c => c == null);
                var cams = Camera.allCameras;
                if (cams == null) return;
                for (int i = 0; i < cams.Length; i++)
                {
                    var c = cams[i];
                    if (c != null && c.enabled)
                    {
                        c.enabled = false;
                        DisabledCameras.Add(c);
                    }
                }
            }
            catch
            {
                CaptureDiagnostics.Unavailable(); // Non-fatal in -nographics
            }
        }

        private static void RestoreCameras()
        {
            try
            {
                foreach (var c in DisabledCameras)
                {
                    if (c != null)
                        c.enabled = true;
                }
                DisabledCameras.Clear();

                if (Camera.main != null && !Camera.main.enabled)
                    Camera.main.enabled = true;
            }
            catch
            {
                CaptureDiagnostics.Unavailable(); // Non-fatal
            }
        }

        private static IEnumerator EmptyCoroutine()
        {
            yield break;
        }

        /// <summary>
        /// Recursively iterates an IEnumerator and converts any WaitForEndOfFrame yield
        /// into null so coroutines never stall forever under Unity -batchmode -nographics.
        /// </summary>
        private static IEnumerator SanitizeEndOfFrame(IEnumerator inner)
        {
            if (inner == null) yield break;
            var stack = new Stack<IEnumerator>();
            stack.Push(inner);

            while (stack.Count > 0)
            {
                var top = stack.Peek();
                bool hasNext;
                try
                {
                    hasNext = top.MoveNext();
                }
                catch (Exception ex)
                {
                    Plugin.Log?.LogWarning($"[PureHeadless] Coroutine inner exception suppressed: {ex.Message}");
                    stack.Pop();
                    continue;
                }

                if (!hasNext)
                {
                    stack.Pop();
                    continue;
                }

                var current = top.Current;
                if (current is IEnumerator nested)
                {
                    stack.Push(nested);
                }
                else if (current is WaitForEndOfFrame)
                {
                    yield return null;
                }
                else
                {
                    yield return current;
                }
            }
        }

        private static IEnumerator HeadlessStartApplicationCoroutine(ApplicationMercuryTerrain app)
        {
            Plugin.Log?.LogInfo("[PureHeadless] Intercepted ApplicationMercuryTerrain.DoStartApplication -> skipping 3D terrain & Presentation startup.");

            if (MiAppBaseStart?.Invoke(app, null) is IEnumerator baseEnum)
            {
                yield return SanitizeEndOfFrame(baseEnum);
            }

            try
            {
                Amplitude.Framework.Application.LogAssembliesDefineSymbols();
            }
            catch { CaptureDiagnostics.Unavailable(); }

            if (MiAppLoadPlugins?.Invoke(app, new object[] { typeof(ApplicationMercuryTerrain).Assembly }) is IEnumerator pluginsEnum)
            {
                yield return SanitizeEndOfFrame(pluginsEnum);
            }

            if (MiAppReloadRuntime?.Invoke(app, null) is IEnumerator reloadEnum)
            {
                yield return SanitizeEndOfFrame(reloadEnum);
            }

            Plugin.Log?.LogInfo("[PureHeadless] Application runtime initialized cleanly without 3D Terrain / Presentation.");
        }

        private static IEnumerator HeadlessInGameFocusCoroutine(bool focus)
        {
            if (!focus)
                yield break;

            Plugin.Log?.LogInfo("[PureHeadless] Intercepted InGameView.DoFocus(true) -> bypassing PresentationPrefab & sending PresentationStartedInstruction.");

            try
            {
                Snapshots.Present();
            }
            catch (Exception ex)
            {
                Plugin.Log?.LogWarning($"[PureHeadless] Initial Snapshots.Present warning: {ex.Message}");
            }

            yield return null;

            try
            {
                var netSvc = Services.GetService<INetworkingService>();
                var sender = netSvc?.CreateMessageSender();
                if (sender != null)
                {
                    sender.SendLocalMessage(new SandboxControlMessage(new PresentationStartedInstruction()));
                    Plugin.Log?.LogInfo("[PureHeadless] Sent synthetic PresentationStartedInstruction to Sandbox.");
                }
                else
                {
                    Plugin.Log?.LogWarning("[PureHeadless] INetworkingService.CreateMessageSender() returned null!");
                }
            }
            catch (Exception ex)
            {
                Plugin.Log?.LogError($"[PureHeadless] Failed to send PresentationStartedInstruction: {ex}");
            }

            try
            {
                LoadingScreen.Unlock("ingameview");
                LoadingScreen.Unlock("Presentation.WaitingBeginTurn");
                LoadingScreen.Unlock("Presentation.WaitingIntroVideo");
            }
            catch { CaptureDiagnostics.Unavailable(); }

            yield return null;

            try
            {
                Snapshots.Present();
            }
            catch { CaptureDiagnostics.Unavailable(); }
        }

        // === Harmony Patches for Approach 2 (Skip Movies) & Approach 3 (PureSandboxHeadless) ===

        [HarmonyPatch(typeof(ApplicationMercuryTerrain), "DoStartApplication")]
        internal static class Patch_ApplicationMercuryTerrain_DoStartApplication
        {
            static bool Prefix(ApplicationMercuryTerrain __instance, ref IEnumerator __result)
            {
                if (!IsPureHeadless) return true;
                __result = HeadlessStartApplicationCoroutine(__instance);
                return false;
            }
        }

        [HarmonyPatch(typeof(Presentation), "DoStart")]
        internal static class Patch_Presentation_DoStart
        {
            static bool Prefix(ref IEnumerator __result)
            {
                if (!IsPureHeadless) return true;
                Plugin.Log?.LogInfo("[PureHeadless] Bypassed Presentation.DoStart.");
                __result = EmptyCoroutine();
                return false;
            }
        }

        [HarmonyPatch(typeof(InGameView), "DoFocus")]
        internal static class Patch_InGameView_DoFocus
        {
            static bool Prefix(bool focus, ref IEnumerator __result)
            {
                if (!IsPureHeadless) return true;
                __result = HeadlessInGameFocusCoroutine(focus);
                return false;
            }
        }

        [HarmonyPatch(typeof(PostRenderMovieLayer), "DoPlayMovie")]
        internal static class Patch_PostRenderMovieLayer_DoPlayMovie
        {
            static bool Prefix(ref IEnumerator __result)
            {
                if (!AlwaysSkipVideos && Mode == RenderExecutionMode.Normal) return true;
                try
                {
                    if (Amplitude.Mercury.Application.CommandLineArguments != null)
                        Amplitude.Mercury.Application.CommandLineArguments.NoVideo = true;
                }
                catch { CaptureDiagnostics.Unavailable(); }
                __result = EmptyCoroutine();
                return false;
            }
        }

        [HarmonyPatch(typeof(Amplitude.Mercury.SplashScreen), "set_Visible")]
        internal static class Patch_SplashScreen_SetVisible
        {
            static void Prefix(ref bool value)
            {
                if (AlwaysSkipVideos)
                {
                    value = false;
                    try
                    {
                        if (Amplitude.Mercury.Application.CommandLineArguments != null)
                            Amplitude.Mercury.Application.CommandLineArguments.NoVideo = true;
                    }
                    catch { CaptureDiagnostics.Unavailable(); }
                }
            }
        }

        [HarmonyPatch(typeof(Amplitude.Mercury.Application), "StartAnalytics")]
        internal static class Patch_Application_StartAnalytics
        {
            static bool Prefix()
            {
                if (!DisableTelemetryAndCloudSync) return true;
                try
                {
                    if (Amplitude.Mercury.Application.CommandLineArguments != null)
                        Amplitude.Mercury.Application.CommandLineArguments.NoAnalytics = true;
                }
                catch { CaptureDiagnostics.Unavailable(); }
                return false;
            }
        }

        [HarmonyPatch(typeof(Amplitude.Mercury.Application), "set_IsCloudRemoteStorageSupported")]
        internal static class Patch_Application_SetIsCloudRemoteStorageSupported
        {
            static void Prefix(ref bool value)
            {
                if (DisableTelemetryAndCloudSync)
                {
                    value = false;
                }
            }
        }

        [HarmonyPatch(typeof(ProceduralTerrainRenderer), "LoadSector")]
        internal static class Patch_ProceduralTerrainRenderer_LoadSector
        {
            static bool Prefix()
            {
                return !IsPureHeadless;
            }
        }

        [HarmonyPatch(typeof(VulkanEditorStarter), "Awake")]
        internal static class Patch_VulkanEditorStarter_Awake
        {
            static bool Prefix()
            {
                return !IsPureHeadless;
            }
        }

        [HarmonyPatch(typeof(VulkanEditorStarter), "Update")]
        internal static class Patch_VulkanEditorStarter_Update
        {
            static bool Prefix()
            {
                return !IsPureHeadless;
            }
        }
    }
}
