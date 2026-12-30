namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    // Source checks use the same repository reader as DefinitionLoadTests.
    // The simulated queue below does not load Unity or execute a ticket.
    private static void RunInspectionPump277Tests(Action<string, Action> run)
    {
        static string Product(string file) => string.Concat(V065Code("src/HumankindLLMBridge/" + file + ".cs")
            .Where(c => !char.IsWhiteSpace(c)));
        static bool Pinned(string inspector, string batch, string helper)
        {
            int start = helper.IndexOf("internalstaticboolWaitUntilSignal(", StringComparison.Ordinal);
            int stop = helper.IndexOf("internalstaticvoidSafeAction(", StringComparison.Ordinal);
            if (start < 0 || stop <= start) return false;
            string nudge = helper[start..stop];
            const string drain = "booldrained=AbandonAndDrain(states,tracker,CleanupTimeoutMs);";
            return inspector.Contains("prepare.Operations,RemainingMs(stopwatch),()=>Current(preparedScope),preparedScope,") &&
                inspector.Contains("TotalInspectTimeoutMs=2500;") && helper.Contains("PollSliceMs=4;") &&
                batch.Contains("CleanupTimeoutMs=1500;") &&
                batch.Contains("Func<bool>waiting=()=>dispatchDone.IsSet&&!tracker.Done.IsSet&&Volatile.Read(reftracker.Pending)>0&&!tracker.IsAbandoned&&stopwatch.ElapsedMilliseconds<timeout;") &&
                batch.Contains("Actionpump=()=>DefinitionEvaluationHelpers.PumpTickets(scope,waiting);") &&
                batch.Contains("if(DefinitionEvaluationHelpers.WaitUntilSignal(dispatchDone,stopwatch,timeout,pump)){" + drain) &&
                batch.Contains("if(DefinitionEvaluationHelpers.WaitUntilSignal(tracker.Done,stopwatch,timeout,pump)&&!tracker.Done.IsSet){" + drain) &&
                batch.Contains("Volatile.Write(reftracker.Abandoned,1);") &&
                batch.Contains("SafeAction(()=>state.Operation.Cancel(),null);") &&
                batch.Contains("try{SandboxManager.RaiseTicketsFromCallingThread(false);}catch{CaptureDiagnostics.Unavailable();}}finally{try{drained.Set();}") &&
                batch.Contains("returndrained.Wait(Math.Max(50,cleanupTimeoutMs));") &&
                nudge.Contains("if(signal.Wait(PollSliceMs))returnfalse;if(stopwatch.ElapsedMilliseconds<timeoutMs)Plugin.EnqueueMainThread(pump);") &&
                nudge.Contains("if(!MainThreadWork.IsOnMainThread||MainThreadWork.IsInsideDispatchedWork||SnapshotSyncHook.IsOnSandboxSyncThread||!waiting()||!PumpScopeCurrent(scope)||!waiting())return;try{SandboxManager.RaiseTicketsFromCallingThread(false);}") &&
                nudge.Contains("if(!Plugin.HasMainThreadHost||SnapshotSyncHook.Closing)returnfalse;") &&
                nudge.Contains("varowner=SnapshotSyncHook.ObservedScope;varlive=Amplitude.Mercury.Interop.AI.Snapshots.Game;") &&
                nudge.Contains("returnowner!=null&&live!=null&&owner.Matches(scope.GameId)&&scope.Current(SandboxAccess.GameId,owner.LoadId,live.Turn,live.SandboxFrame)&&ReferenceEquals(live,Amplitude.Mercury.Interop.AI.Snapshots.Game)&&ReferenceEquals(owner,SnapshotSyncHook.ObservedScope)&&!owner.Closed;") &&
                nudge.Split("RaiseTicketsFromCallingThread", StringSplitOptions.None).Length == 2 &&
                !new[] { "lock(", "Monitor.", "RefreshGate", "MatchesLoad(", "CurrentRulesLoadId", "RequestTicketPump(",
                    "TryRun(", "RunReentrantInline(", "Thread.Sleep(", "PostAndTrack", "GetAiApiMutex(" }.Any(s => nudge.Contains(s));
        }

        run("InspectionPump277.1 / both waits share one callback, independent cleanup, guarded execution", () =>
        {
            string inspector = Product("DefinitionInspector"), batch = Product("EffectMapperAccess"), helper = Product("DefinitionEvaluationHelpers");
            Assert(Pinned(inspector, batch, helper), "pump guards or independent timeout cleanup changed");
            Assert(Product("SpectatorHudOverlay").Contains("if(!_pendingActions.Add(action))return;") &&
                Product("Plugin").Contains("MainThreadWork.RegisterMainThread();"), "HUD dispatch assumptions");
            void Mutate(string source, Action<string> check, params string[] needles)
            {
                foreach (var needle in needles)
                {
                    string changed = source.Replace(needle, "MUTATED", StringComparison.Ordinal);
                    Assert(changed != source, "missing mutation site " + needle);
                    check(changed);
                }
            }
            Mutate(inspector, x => Assert(!Pinned(x, batch, helper), "lost scope/budget"), "Current(preparedScope),preparedScope", "TotalInspectTimeoutMs=2500");
            Mutate(batch, x => Assert(!Pinned(inspector, x, helper), "lost batch condition"),
                "dispatchDone.IsSet", "!tracker.Done.IsSet", "Volatile.Read(reftracker.Pending)>0", "!tracker.IsAbandoned",
                "stopwatch.ElapsedMilliseconds<timeout", "timeout,pump", "state.Operation.Cancel()", "drained.Set()", "CleanupTimeoutMs=1500");
            Mutate(helper, x => Assert(!Pinned(inspector, batch, x), "lost execution condition"),
                "PollSliceMs=4", "Plugin.EnqueueMainThread(pump)", "!MainThreadWork.IsOnMainThread", "MainThreadWork.IsInsideDispatchedWork",
                "SnapshotSyncHook.IsOnSandboxSyncThread", "!PumpScopeCurrent(scope)||!waiting()", "!Plugin.HasMainThreadHost",
                "SnapshotSyncHook.Closing", "owner.Matches(scope.GameId)", "owner.LoadId,live.Turn,live.SandboxFrame",
                "ReferenceEquals(live,Amplitude.Mercury.Interop.AI.Snapshots.Game)", "ReferenceEquals(owner,SnapshotSyncHook.ObservedScope)", "!owner.Closed");
            foreach (var injected in new[] { "lock(x){}", "SnapshotSyncHook.MatchesLoad(x);", "MainThreadWork.RequestTicketPump();",
                "SandboxManager.RaiseTicketsFromCallingThread(false);", "Thread.Sleep(1);" })
                Assert(!Pinned(inspector, batch, helper.Replace("varowner=", injected + "varowner=", StringComparison.Ordinal)),
                    "forbidden side path");
        });

        run("InspectionPump277.2 / synthetic delay, liveness, reload and coalescing model", () =>
        {
            // Pure schedule model with the product lifetime and scope contracts.
            // State is sampled on execution, never inferred from enqueue time.
            var owner = new MatchSnapshotLifetime("same-game");
            var scope = new DefinitionReadScope(0, owner.GameId, owner.LoadId, 57, 267);
            var observed = owner;
            int pending = 1, elapsed = 1, turn = 57, frame = 267, raised = 0;
            bool dispatch = true, done = false, abandoned = false, main = true, nested = false, host = true, sync = false;
            bool Waiting() => dispatch && !done && pending > 0 && !abandoned && elapsed < 2487;
            Action? between = null;
            Action pump = () =>
            {
                if (!main || nested || sync || !Waiting() || !host || !observed.Matches(scope.GameId) ||
                    !scope.Current(owner.GameId, observed.LoadId, turn, frame)) return;
                between?.Invoke();
                if (Waiting()) raised++;
            };
            var queued = new HashSet<Action>();
            void Dequeue(bool expected, Action? change = null)
            {
                int prior = raised;
                for (int i = 0; i < 623; i++) queued.Add(pump);
                Assert(queued.Count == 1, "each wait reused one delegate");
                change?.Invoke();
                var one = queued.Single();
                queued.Clear();
                one();
                Assert(raised == prior + (expected ? 1 : 0), "queued work accepted outside its lifetime");
            }
            Dequeue(true);
            Dequeue(true, () => frame++);
            Dequeue(false, () => done = true); done = false;
            Dequeue(false, () => pending = 0); pending = 2;
            Dequeue(false, () => abandoned = true); abandoned = false;
            Dequeue(false, () => dispatch = false); dispatch = true;
            Dequeue(false, () => main = false); main = true;
            Dequeue(false, () => nested = true); nested = false;
            Dequeue(false, () => host = false); host = true;
            Dequeue(false, () => sync = true); sync = false;
            Dequeue(false, () => turn++); turn--;
            Dequeue(false, () => frame = 266); frame = 267;
            Dequeue(false, () => observed = new MatchSnapshotLifetime(owner.GameId)); observed = owner;
            between = () => done = true; Dequeue(false); done = false;
            between = () => abandoned = true; Dequeue(false); abandoned = false; between = null;
            Dequeue(true, () => elapsed = 2486);
            Dequeue(false, () => elapsed = 2487);
            Dequeue(false, () => elapsed++); elapsed = 1;
            Dequeue(true);
            Dequeue(false, owner.Close);
            Assert(raised == 4, "same-turn forward frames allowed, no retained suppression state");
        });
    }
}
