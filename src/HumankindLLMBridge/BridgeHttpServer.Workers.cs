using System;
using System.Collections.Generic;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;
using Stopwatch = System.Diagnostics.Stopwatch;

namespace HumankindLLMBridge
{
    internal sealed partial class BridgeHttpServer
    {
        private const int HeavyWorkerCount = 8;
        private const int MaxHeavyQueueDepth = 24;
        private const int AcceptDrainTimeoutMs = 500;
        private const int ClientDrainTimeoutMs = 1000;
        private const int WorkerDrainTimeoutMs = 500;

        private int _disposed;
        private int _activeClients;
        private readonly object _workerQueueLock = new object();
        private readonly Queue<HeavyWorkItem> _heavyQueue = new Queue<HeavyWorkItem>();
        private Thread[] _heavyWorkers;
        private bool _workerPoolStopped;

        // Only the worker currently serving a single HTTP request may use its
        // remaining wait budget. Include queue time and never share clocks across clients.
        [ThreadStatic] private static BridgeHttpServer currentServer;
        [ThreadStatic] private static Stopwatch currentOrderClock;
        internal static Stopwatch ActiveOrderClock =>
            currentServer!=null && Volatile.Read(ref currentServer._disposed)==0 ? currentOrderClock : null;

        private sealed class HeavyWorkItem
        {
            internal HttpRequestData Request;
            internal Stopwatch OrderClock;
            internal TaskCompletionSource<(int, string, object)> Completion;
        }

        private void StartHeavyWorkerPool()
        {
            lock (_workerQueueLock)
            {
                _workerPoolStopped = false;
                _heavyWorkers = new Thread[HeavyWorkerCount];
                for (int i = 0; i < HeavyWorkerCount; i++)
                {
                    var worker = new Thread(HeavyWorkerLoop)
                    {
                        IsBackground = true,
                        Name = "BridgeHttp-HeavyWorker-" + i
                    };
                    _heavyWorkers[i] = worker;
                    worker.Start();
                }
            }
        }

        private void HeavyWorkerLoop()
        {
            while (true)
            {
                HeavyWorkItem item;
                lock (_workerQueueLock)
                {
                    while (_heavyQueue.Count == 0 && !_workerPoolStopped)
                        Monitor.Wait(_workerQueueLock);
                    if (_heavyQueue.Count == 0 && _workerPoolStopped)
                        return;
                    item = _heavyQueue.Dequeue();
                }

                try
                {
                    currentServer = this;
                    currentOrderClock = item.OrderClock;
                    var result = RouteRequest(item.Request);
                    item.Completion.TrySetResult(result);
                }
                catch (Exception ex)
                {
                    item.Completion.TrySetException(ex);
                }
                finally
                {
                    currentOrderClock = null;
                    currentServer = null;
                }
            }
        }

        private Task<(int, string, object)> ExecuteOnHeavyWorkerAsync(HttpRequestData req)
        {
            var tcs = new TaskCompletionSource<(int, string, object)>(TaskCreationOptions.RunContinuationsAsynchronously);
            lock (_workerQueueLock)
            {
                if (_workerPoolStopped || Volatile.Read(ref _disposed) != 0)
                {
                    return Task.FromResult<(int, string, object)>(
                        (503, "Service Unavailable", new { error = "Bridge server shutting down." }));
                }
                if (_heavyQueue.Count >= MaxHeavyQueueDepth)
                {
                    return Task.FromResult<(int, string, object)>(
                        (503, "Service Unavailable", new { error = "Bridge heavy worker queue busy. Retry shortly." }));
                }
                var clock = req.Method=="POST" && req.Path.EndsWith("/actions",StringComparison.Ordinal) &&
                    req.Query?.Count==0 ? Stopwatch.StartNew() : null;
                _heavyQueue.Enqueue(new HeavyWorkItem { Request = req, Completion = tcs, OrderClock = clock });
                Monitor.Pulse(_workerQueueLock);
            }
            return tcs.Task;
        }

        private void StopHeavyWorkerPool()
        {
            Thread[] workers;
            lock (_workerQueueLock)
            {
                _workerPoolStopped = true;
                while (_heavyQueue.Count > 0)
                {
                    var pending = _heavyQueue.Dequeue();
                    pending.Completion.TrySetResult(
                        (503, "Service Unavailable", new { error = "Bridge server shutting down." }));
                }
                Monitor.PulseAll(_workerQueueLock);
                workers = _heavyWorkers;
                _heavyWorkers = null;
            }

            if (workers == null) return;
            var sw = Stopwatch.StartNew();
            for (int i = 0; i < workers.Length; i++)
            {
                int remaining = WorkerDrainTimeoutMs - (int)sw.ElapsedMilliseconds;
                if (remaining <= 0) break;
                try { workers[i]?.Join(remaining); }
                catch { CaptureDiagnostics.Unavailable(); }
            }
        }

        private static bool IsHeavyRoute(HttpRequestData req)
        {
            if (req == null || string.IsNullOrEmpty(req.Path)) return false;
            string path = req.Path.TrimEnd('/');
            if (string.IsNullOrEmpty(path)) return false;

            // Keep health & lightweight status/config/cache-only observer probes off the heavy queue.
            if (req.Method == "GET" &&
                (path.Equals("/api/v1/health", StringComparison.OrdinalIgnoreCase) ||
                 path.Equals("/api/v1/spectator/config", StringComparison.OrdinalIgnoreCase) ||
                 path.Equals("/api/v1/render/config", StringComparison.OrdinalIgnoreCase) ||
                 path.Equals("/api/v1/localization", StringComparison.OrdinalIgnoreCase) ||
                 path.Equals("/api/v1/session/status", StringComparison.OrdinalIgnoreCase) ||
                 path.Equals("/api/v1/turn-barrier/status", StringComparison.OrdinalIgnoreCase) ||
                 path.Equals("/api/v1/turn-barrier/config", StringComparison.OrdinalIgnoreCase) ||
                 path.Equals("/api/v1/diplomacy/telegrams", StringComparison.OrdinalIgnoreCase)))
                return false;

            if (path.IndexOf("/preview/", StringComparison.OrdinalIgnoreCase) >= 0 ||
                path.EndsWith("-preview", StringComparison.OrdinalIgnoreCase) ||
                path.EndsWith("/actions", StringComparison.OrdinalIgnoreCase) ||
                path.EndsWith("/live-rules", StringComparison.OrdinalIgnoreCase) ||
                path.EndsWith("/tech-tree", StringComparison.OrdinalIgnoreCase) ||
                path.EndsWith("/city-action-sites", StringComparison.OrdinalIgnoreCase) ||
                path.EndsWith("/army-cursor", StringComparison.OrdinalIgnoreCase) ||
                path.EndsWith("/formation-menu", StringComparison.OrdinalIgnoreCase) ||
                path.EndsWith("/movement-range", StringComparison.OrdinalIgnoreCase) ||
                path.EndsWith("/battle-cell", StringComparison.OrdinalIgnoreCase) ||
                path.EndsWith("/battle-cells", StringComparison.OrdinalIgnoreCase) ||
                path.EndsWith("/battle-targets", StringComparison.OrdinalIgnoreCase) ||
                path.EndsWith("/diplomacy-details", StringComparison.OrdinalIgnoreCase) ||
                path.EndsWith("/army-unit-actions", StringComparison.OrdinalIgnoreCase) ||
                path.EndsWith("/inspect-definition", StringComparison.OrdinalIgnoreCase) ||
                path.Equals("/api/v1/match-rules", StringComparison.OrdinalIgnoreCase))
                return true;

            if (path.EndsWith("/human-view", StringComparison.OrdinalIgnoreCase) ||
                path.Equals("/api/v1/game/overview", StringComparison.OrdinalIgnoreCase) ||
                path.Equals("/api/v1/spectator/god-view", StringComparison.OrdinalIgnoreCase))
                return !IsObserverCacheOnly(req);

            return false;
        }

        private static (int, string, object) HandleBattleAckConfigUpdate(HttpRequestData req)
        {
            var body = BridgeInput.Body<HumankindArena.Contracts.BattleAckConfigUpdateRequest>(req.Body);
            return (200, "OK", ZeroRenderBattleAckShim.ApplyConfig(body));
        }

        private static HumankindArena.Contracts.TurnBarrierStatusWithBattleAckDto BuildTurnBarrierStatusWithBattleAck()
        {
            var status = LlmTurnBarrierController.GetStatus();
            return new HumankindArena.Contracts.TurnBarrierStatusWithBattleAckDto
            {
                GameId = status.GameId,
                LoadId = status.LoadId,
                SandboxFrame = status.SandboxFrame,
                Turn = status.Turn,
                BarrierEnabled = status.BarrierEnabled,
                SnapshotReadable = status.SnapshotReadable,
                SnapshotUnavailableReason = status.SnapshotUnavailableReason,
                ManualBattleWait = status.ManualBattleWait,
                AllLlmEmpiresReady = status.AllLlmEmpiresReady,
                PreArmProof = status.PreArmProof,
                Config = status.Config,
                Empires = status.Empires,
                BattleAckShim = ZeroRenderBattleAckShim.GetStats()
            };
        }

        private static (int, string, object) HandleTechTree(int empireIdx, HttpRequestData req)
        {
            if (!req.Headers.TryGetValue("X-Arena-Game", out var ttGame) ||
                string.IsNullOrWhiteSpace(ttGame) || !string.Equals(ttGame, SandboxAccess.GameId, StringComparison.Ordinal) ||
                !req.Headers.TryGetValue("X-Arena-Session", out var ttLoad) ||
                string.IsNullOrWhiteSpace(ttLoad) || !SnapshotSyncHook.MatchesLoad(ttLoad) ||
                !req.Headers.TryGetValue("X-Arena-Turn", out var ttTurnRaw) ||
                !int.TryParse(ttTurnRaw, out int ttTurn) || ttTurn < 0)
                return (409, "Conflict", new { error = "Player scope required." });
            var tree = OrderExecutor.InspectAllTechnologies(empireIdx, ttGame, ttLoad, ttTurn);
            if (tree == null || tree.EmpireIndex != empireIdx)
                return (409, "Conflict", new { error = "Technology tree unavailable." });
            return (200, "OK", tree);
        }

        private static void ObserveFaultOnTimeout(Task task)
        {
            task.ContinueWith(
                t => { Exception ignored = t.Exception; if (ignored != null) { } },
                CancellationToken.None,
                TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously,
                TaskScheduler.Default);
        }

        private static void TryCloseClient(TcpClient client)
        {
            try { client?.Close(); }
            catch { CaptureDiagnostics.Unavailable(); }
        }

        private void DisposeServer()
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0)
                return;

            try { _cts.Cancel(); } catch { CaptureDiagnostics.Unavailable(); }
            try { _listener?.Stop(); } catch { CaptureDiagnostics.Unavailable(); }

            StopHeavyWorkerPool();

            try
            {
                Task accept = _acceptLoop;
                if (accept != null && !accept.IsCompleted)
                    accept.Wait(AcceptDrainTimeoutMs);
            }
            catch { CaptureDiagnostics.Unavailable(); }

            var drain = Stopwatch.StartNew();
            while ((Volatile.Read(ref _activeClients) > 0 || Volatile.Read(ref _activeOverloadRejects) > 0) &&
                   drain.ElapsedMilliseconds < ClientDrainTimeoutMs)
            {
                Thread.Sleep(5);
            }

            try { _cts.Dispose(); } catch { CaptureDiagnostics.Unavailable(); }
        }
    }
}
