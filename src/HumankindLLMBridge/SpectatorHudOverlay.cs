using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Text;
using HumankindArena.Contracts;
using UnityEngine;

namespace HumankindLLMBridge
{
    /// <summary>
    /// Persistent Unity MonoBehaviour managing the main-thread action dispatch queue,
    /// F8/F9/F10/F11 hotkeys, periodic camera/snapshot pumps, and top-left status overlay.
    /// </summary>
    internal sealed class SpectatorHudOverlay : MonoBehaviour
    {
        // v0.6.7 (B-M1): the old pump was a hard 16-delegates-per-frame cap, which backlogs whenever a
        // frame is slow while ticket waiters keep enqueueing RaiseTicketsFromCallingThread nudges. Pump by
        // a per-frame time budget instead (with a high safety cap) and coalesce duplicate pending work:
        // non-capturing lambdas (the pump nudges) share one cached delegate instance, so HashSet reference
        // equality drops the duplicates that used to pile up and cascade into tool timeouts.
        private const double MainThreadPumpBudgetMs = 2.0;
        private const int MainThreadPumpMaxActionsPerFrame = 512;

        private readonly ConcurrentQueue<Action> _mainThreadQueue = new ConcurrentQueue<Action>();
        private readonly object _pendingActionsGate = new object();
        private readonly HashSet<Action> _pendingActions = new HashSet<Action>();
        private GUIStyle _boxStyle;
        private GUIStyle _titleStyle;
        private GUIStyle _labelStyle;
        private GUIStyle _bannerSubStyle;

        public void Enqueue(Action action)
        {
            if (action == null)
                return;
            // v0.6.7 (B-H4): reentrant main-thread dispatch. While a MainThreadWork item runs on the Unity main
            // thread, nested Plugin.EnqueueMainThread calls (e.g. the wonder-placement preview posted by order
            // diagnostics) execute inline instead of queueing behind the frame queue that is already executing
            // them — otherwise they would wait out their full 2.5s ticket timeout while the main thread blocks.
            if (MainThreadWork.IsInsideDispatchedWork)
            {
                MainThreadWork.RunReentrantInline(action);
                return;
            }
            lock (_pendingActionsGate)
            {
                if (!_pendingActions.Add(action))
                    return; // duplicate pending work (e.g. the same ticket-pump nudge) is coalesced
                _mainThreadQueue.Enqueue(action);
            }
        }

        private void PumpMainThreadQueue()
        {
            var budget = Stopwatch.StartNew();
            int processed = 0;
            while (processed < MainThreadPumpMaxActionsPerFrame &&
                   _mainThreadQueue.TryDequeue(out var action))
            {
                processed++;
                lock (_pendingActionsGate)
                {
                    _pendingActions.Remove(action);
                }
                try
                {
                    action();
                }
                catch (Exception ex)
                {
                    Plugin.Log?.LogWarning($"[MainThreadQueue] Exception: {ex.Message}");
                }
                // Time budget is checked after each action so even a large burst of cheap ticket nudges
                // drains in one frame while a single expensive action never blocks the queue forever.
                if (budget.Elapsed.TotalMilliseconds >= MainThreadPumpBudgetMs)
                    break;
            }
        }

        private static long _lastUpdate;
        internal static long? MainThreadAgeMs
        {
            get
            {
                long tick=System.Threading.Interlocked.Read(ref _lastUpdate);
                if(tick<=0)return null;
                long delta=Stopwatch.GetTimestamp()-tick;
                return delta<0 ? (long?)null : (long)(1000d*delta/Stopwatch.Frequency);
            }
        }

        private void Update()
        {
            System.Threading.Interlocked.Exchange(ref _lastUpdate,Stopwatch.GetTimestamp());
            PumpMainThreadQueue();

            RenderModeController.TickMainThread();
            SessionController.TickMainThread();
            CityStatusDurations.Tick();

            if (RenderModeController.IsPureHeadless)
                return;

            if (Input.GetKeyDown(KeyCode.F8))
            {
                RenderModeController.ToggleZeroRenderLive();
            }
            else if (Input.GetKeyDown(KeyCode.F9))
            {
                SpectatorController.ToggleAllAi();
            }
            else if (Input.GetKeyDown(KeyCode.F10))
            {
                SpectatorController.CycleVisionMode();
            }
            else if (Input.GetKeyDown(KeyCode.F11))
            {
                SpectatorController.HudVisible = !SpectatorController.HudVisible;
            }
        }

        private void OnGUI()
        {
            // PureSandboxHeadless executes zero GUI draw calls (desktop HumankindArena.OverlayHud handles top-left status).
            if (RenderModeController.IsPureHeadless)
                return;

            EnsureStyles();

            if (RenderModeController.IsZeroRender)
            {
                if (Event.current != null && Event.current.type == EventType.Repaint)
                {
                    GL.Clear(true, true, new Color(0.04f, 0.05f, 0.08f, 1f));
                }

                // Bottom-center minimal resume hint even if native top-left HUD is hidden in favor of external OverlayHud
                float hintW = Math.Min(680f, Screen.width - 40f);
                var hintRect = new Rect((Screen.width - hintW) * 0.5f, Screen.height - 46f, hintW, 30f);
                GUI.Label(
                    hintRect,
                    "ZERO-RENDER TURBO MODE (3D GPU PAUSED) — Press [F8] anytime to resume 3D | [F11] Toggle Native HUD",
                    _bannerSubStyle);

                if (SpectatorController.HudVisible)
                {
                    DrawTopLeftNativeStatusPanel();
                }
                return;
            }

            if (!SpectatorController.HudVisible)
                return;

            DrawTopLeftNativeStatusPanel();
        }

        private void DrawTopLeftNativeStatusPanel()
        {
            var session = SessionController.GetStatus();
            var barrier = LlmTurnBarrierController.GetStatus();
            var recentActions = OrderExecutor.GetRecentActionSummaries(8);

            var sb = new StringBuilder(640);
            string visText = SpectatorController.VisionMode == SpectatorVisionMode.Empire
                ? $"Empire #{SpectatorController.VisionEmpireIndex}"
                : SpectatorController.VisionMode.ToString();

            sb.AppendLine($"HTTP: 127.0.0.1:{BridgeHttpServer.DefaultPort} | State: {session.RuntimeState}");
            sb.AppendLine($"Turn: {SnapshotSyncHook.LastTurn} | Mode [F8]: {RenderModeController.Mode} | Vision [F10]: {visText}");
            sb.AppendLine($"All-AI [F9]: {(SpectatorController.AllAiAutoPlay ? "ON" : "OFF")} | Barrier: {(barrier.BarrierEnabled ? "ON" : "OFF")} | Hide [F11]");

            if (barrier.Empires != null && barrier.Empires.Count > 0)
            {
                sb.Append("Empires: ");
                for (int i = 0; i < barrier.Empires.Count; i++)
                {
                    var emp = barrier.Empires[i];
                    if (i > 0) sb.Append(" | ");
                    string st = !emp.IsAlive ? "OUT" : (emp.HasSubmittedEndTurnForCurrentTurn ? "RDY" : "ACT");
                    sb.Append($"E{emp.EmpireIndex}:{st}");
                }
                sb.AppendLine();
            }

            if (recentActions.Count > 0)
            {
                sb.AppendLine("--- Recent LLM Actions ---");
                for (int i = 0; i < recentActions.Count; i++)
                {
                    sb.AppendLine(recentActions[i]);
                }
            }

            int lineCount = 5 + (barrier.Empires != null && barrier.Empires.Count > 0 ? 1 : 0) + (recentActions.Count > 0 ? recentActions.Count + 1 : 0);
            float width = Math.Min(460f, Screen.width - 28f);
            float height = Math.Min(Screen.height - 28f, 34f + lineCount * 17f);
            var hudRect = new Rect(14f, 14f, width, height);

            GUI.Box(hudRect, GUIContent.none, _boxStyle);
            GUI.Label(
                new Rect(hudRect.x + 10f, hudRect.y + 6f, hudRect.width - 20f, 22f),
                $"HUMANKIND LLM ARENA BRIDGE v{Plugin.PluginVersion} — LIVE STATUS",
                _titleStyle);
            GUI.Label(
                new Rect(hudRect.x + 10f, hudRect.y + 28f, hudRect.width - 20f, hudRect.height - 34f),
                sb.ToString(),
                _labelStyle);
        }

        private void EnsureStyles()
        {
            if (_boxStyle == null)
            {
                var tex = new Texture2D(1, 1);
                tex.SetPixel(0, 0, new Color(0.05f, 0.08f, 0.12f, 0.88f));
                tex.Apply();
                _boxStyle = new GUIStyle(GUI.skin.box);
                _boxStyle.normal.background = tex;
            }

            if (_titleStyle == null)
            {
                _titleStyle = new GUIStyle(GUI.skin.label)
                {
                    fontSize = 13,
                    fontStyle = FontStyle.Bold,
                    wordWrap = false
                };
                _titleStyle.normal.textColor = new Color(0.35f, 0.92f, 0.72f, 1f);
            }

            if (_labelStyle == null)
            {
                _labelStyle = new GUIStyle(GUI.skin.label)
                {
                    fontSize = 12,
                    wordWrap = false
                };
                _labelStyle.normal.textColor = new Color(0.92f, 0.96f, 1f, 1f);
            }

            if (_bannerSubStyle == null)
            {
                _bannerSubStyle = new GUIStyle(GUI.skin.label)
                {
                    fontSize = 12,
                    alignment = TextAnchor.MiddleCenter,
                    wordWrap = false
                };
                _bannerSubStyle.normal.textColor = new Color(0.68f, 0.78f, 0.90f, 1f);
            }
        }
    }
}
