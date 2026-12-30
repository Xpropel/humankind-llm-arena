using System;
using System.Collections;
using BepInEx;
using BepInEx.Logging;
using HarmonyLib;
using UnityEngine;

namespace HumankindLLMBridge
{
    [BepInPlugin(PluginGuid, PluginName, PluginVersion)]
    public sealed class Plugin : BaseUnityPlugin
    {
        public const string PluginGuid = "com.gaming.humankind.llmbridge";
        public const string PluginName = "Humankind LLM Bridge";
        public const string PluginVersion = ArenaRelease.Current;

        internal static readonly HumankindArena.Contracts.BridgeModulesDto Modules =
            new HumankindArena.Contracts.BridgeModulesDto
            {
                Bridge=typeof(Plugin).Assembly.ManifestModule.ModuleVersionId.ToString("N"),
                Contracts=typeof(HumankindArena.Contracts.GameOverviewDto).Assembly.ManifestModule.ModuleVersionId.ToString("N"),
                Simulation=typeof(Amplitude.Mercury.Interop.RequestBattleUnitActionAt).Assembly.ManifestModule.ModuleVersionId.ToString("N")
            };

        internal static ManualLogSource Log { get; private set; }
        internal static string GameVersion { get; private set; } = "unknown";
        private static SpectatorHudOverlay _hudOverlay;
        internal static bool HasMainThreadHost => _hudOverlay != null;

        private Harmony _harmony;
        private BridgeHttpServer _httpServer;

        private void Awake()
        {
            MainThreadWork.RegisterMainThread();
            Log = Logger;
            GameVersion = Application.version ?? "unknown";
            Log.LogInfo($"[{PluginName}] Initializing v{PluginVersion} (Unity {Application.unityVersion})...");

            try
            {
                var hostGo = new GameObject("HumankindLLMBridge_Overlay");
                hostGo.hideFlags = HideFlags.HideAndDontSave;
                DontDestroyOnLoad(hostGo);
                _hudOverlay = hostGo.AddComponent<SpectatorHudOverlay>();

                // Initialize RenderModeController BEFORE applying Harmony patches so PureSandboxHeadless
                // startup interceptors know the active mode on frame 0.
                RenderModeController.Initialize(Config);

                _harmony = new Harmony(PluginGuid);
                _harmony.PatchAll(typeof(Plugin).Assembly);
                OwnDistrictEngagement.InstallAndReport(_harmony,status=>Log.LogInfo(status));
                Log.LogInfo($"[{PluginName}] Own buyout observer ready={SandboxOrderDiagnostics.OwnBuyoutObserver.Install(_harmony)}");
                Log.LogInfo($"[{PluginName}] Own buyout payment observer ready={SandboxOrderDiagnostics.OwnBuyoutObserver.PaymentsReady}");
                Log.LogInfo($"[{PluginName}] Own project buyout observer ready={SandboxOrderDiagnostics.OwnBuyoutObserver.ProjectReady}");
                Log.LogInfo($"[{PluginName}] Own disband observer ready={CompleteHumanStateExtractor.OwnDisbandObserver.Install(_harmony)}");
                Log.LogInfo($"[{PluginName}] Own license observer ready={CompleteHumanStateExtractor.OwnLicenseObserver.Install(_harmony)}");
                bool siegeReady=false;
                try { siegeReady=OperatorSiegeHooks.Install(); }
                catch (Exception) { CaptureDiagnostics.Unavailable(); /* An optional binding must never block player requests. */ }
                Log.LogInfo($"[{PluginName}] Optional operator siege observer ready={siegeReady}");
                Log.LogInfo($"[{PluginName}] Harmony patches applied successfully. Player battle input ready={PlayerBattleInput.Ready}");

                _httpServer = new BridgeHttpServer(BridgeHttpServer.DefaultPort);
                _httpServer.Start();

                SessionController.CheckStartupCommandLineAutoLaunch();

                Log.LogInfo($"[{PluginName}] Ready! Mode={RenderModeController.Mode} | Hotkeys: F8=ZeroRender/3D, F9=All-AI, F10=Vision, F11=HUD.");
            }
            catch (Exception ex)
            {
                Log.LogError($"[{PluginName}] Initialization failed: {ex}");
            }
        }

        internal static void EnqueueMainThread(Action action)
        {
            if (_hudOverlay != null)
                _hudOverlay.Enqueue(action);
            else
                action?.Invoke();
        }

        internal static void StartMainThreadCoroutine(IEnumerator routine)
        {
            if (routine == null) return;
            EnqueueMainThread(() =>
            {
                if (_hudOverlay != null)
                    _hudOverlay.StartCoroutine(routine);
            });
        }

        private void OnDestroy()
        {
            try { OperatorSiegeHooks.Uninstall(); }
            catch (Exception) { CaptureDiagnostics.Unavailable(); /* Separate from normal shutdown. */ }
            try
            {
                OwnDistrictEngagement.Disable();
                _httpServer?.Dispose();
                _harmony?.UnpatchSelf();
            }
            catch
            {
                CaptureDiagnostics.Unavailable();
                // Non-fatal during shutdown
            }
        }
    }
}

