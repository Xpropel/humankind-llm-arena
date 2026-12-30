using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Threading;
using Amplitude;
using Amplitude.Framework.Simulation;
using Amplitude.Mercury.Sandbox;
using HarmonyLib;
using HumankindArena.Contracts;
using Newtonsoft.Json;

namespace HumankindLLMBridge
{
    // Only a local operator starting an isolated game can supply this file. Consume it once,
    // before entering staging. Nothing in Orders, inspection tools or player snapshots reads it.
    internal static partial class ScenarioPreparation
    {
        private static readonly object Gate = new object();
        private static ExperimentSetup pending;
        // The operator consumes pending and installs the turn barrier under this same lock.
        internal static bool HasPendingSetup { get { lock (Gate) return pending != null; } }
        private static object owner;
        private static string stage = "";
        private static string id = "";
        private static string game = "";
        private static int turn = -1;
        private static bool started;
        private static ExperimentStop stop;
        private static bool capturedStop;
        private static readonly Type SandboxType = AccessTools.TypeByName("Amplitude.Mercury.Sandbox.Sandbox");
        private static readonly PropertyInfo CurrentTurn = AccessTools.Property(SandboxType,"Turn");
        private static readonly PropertyInfo Online = AccessTools.Property(SandboxType,"IsSessionOnline");
        private static readonly PropertyInfo Role = AccessTools.Property(SandboxType,"Role");
        private static readonly FieldInfo Count = AccessTools.Field(SandboxType,"NumberOfMajorEmpires");
        private static readonly FieldInfo FiManagerSandbox = AccessTools.Field(typeof(SandboxManager),"Sandbox");
        private const int MaxPreArmSeats = 16;
        private static int _preArmActive;
        private static int _preArmSeatCount;
        private static int _preArmTargetTurn = -1;
        private static int _preArmFirstTurn = -1;
        private static bool _preArmEnableAllAi;
        private static string _preArmId = "";
        private static PreArmTurnBarrierProofDto _preArmProof;
        private static readonly long[] PreArmSuppressedAi = new long[MaxPreArmSeats];
        private static readonly long[] PreArmBlockedReady = new long[MaxPreArmSeats];
        private static readonly long[] PreArmUnsuppressedAi = new long[MaxPreArmSeats];
        private static readonly long[] PreArmDispatchedOrders = new long[MaxPreArmSeats];

        private static void ResetPreArmLocked(bool clearProof)
        {
            Volatile.Write(ref _preArmActive, 0);
            Volatile.Write(ref _preArmSeatCount, 0);
            _preArmTargetTurn = -1;
            Volatile.Write(ref _preArmFirstTurn, -1);
            _preArmEnableAllAi = false;
            _preArmId = "";
            for (int i = 0; i < MaxPreArmSeats; i++)
            {
                Interlocked.Exchange(ref PreArmSuppressedAi[i], 0L);
                Interlocked.Exchange(ref PreArmBlockedReady[i], 0L);
                Interlocked.Exchange(ref PreArmUnsuppressedAi[i], 0L);
                Interlocked.Exchange(ref PreArmDispatchedOrders[i], 0L);
            }
            if (clearProof)
                Volatile.Write(ref _preArmProof, null);
        }

        private static void BeginPreArmLocked(string setupId, ExperimentSetup spec)
        {
            ResetPreArmLocked(true);
            if (spec == null || spec.SourceTurn >= 0 || spec.TargetTurn > 1 || spec.SeatCount < 2 || spec.SeatCount > MaxPreArmSeats)
                return;
            _preArmId = setupId;
            _preArmTargetTurn = spec.TargetTurn;
            _preArmEnableAllAi = SpectatorController.AllAiAutoPlay;
            Volatile.Write(ref _preArmSeatCount, spec.SeatCount);
            Volatile.Write(ref _preArmActive, 1);
            Plugin.Log?.LogInfo("[Scenario] Pre-armed T" + spec.TargetTurn + " AI suppression & ready hold for " + spec.SeatCount + " seats (EnableAllAi=" + _preArmEnableAllAi + ").");
        }

        private static void FinalizePreArmLocked(string prepId, int targetTurn, bool holdSucceeded)
        {
            if (Volatile.Read(ref _preArmActive) == 0 && string.IsNullOrEmpty(_preArmId))
                return;
            int seats = Volatile.Read(ref _preArmSeatCount);
            int firstTurn = Volatile.Read(ref _preArmFirstTurn);
            var proof = new PreArmTurnBarrierProofDto
            {
                PreparationId = string.IsNullOrEmpty(_preArmId) ? (prepId == null ? "" : prepId) : _preArmId,
                TargetTurn = _preArmTargetTurn >= 0 ? _preArmTargetTurn : targetTurn,
                FirstObservedSandboxTurn = firstTurn >= 0 ? (int?)firstTurn : null,
                PreArmedBeforeTurn1 = true,
                EnableAllAiPreserved = _preArmEnableAllAi && SpectatorController.AllAiAutoPlay,
                HoldTransitionSucceeded = holdSucceeded
            };
            for (int i = 0; i < seats && i < MaxPreArmSeats; i++)
            {
                proof.Seats.Add(new PreArmSeatProofDto
                {
                    Seat = i,
                    PreArmSuppressedAiBrainRunCount = Interlocked.Read(ref PreArmSuppressedAi[i]),
                    PreArmBlockedOrderEmpireReadyCount = Interlocked.Read(ref PreArmBlockedReady[i]),
                    PreArmUnsuppressedAiBrainRunCount = Interlocked.Read(ref PreArmUnsuppressedAi[i]),
                    PreArmDispatchedNativeOrderCount = Interlocked.Read(ref PreArmDispatchedOrders[i])
                });
            }
            Volatile.Write(ref _preArmProof, proof);
            Volatile.Write(ref _preArmActive, 0);
        }

        private static bool TryReadPreArmSandboxTurn(out int turn)
        {
            turn = 0;
            try
            {
                if (!SandboxManager.IsStarted || FiManagerSandbox == null || CurrentTurn == null) return false;
                object sb = FiManagerSandbox.GetValue(null);
                if (sb == null) return false;
                object val = CurrentTurn.GetValue(sb, null);
                if (val is int t)
                {
                    if (t >= 0) Interlocked.CompareExchange(ref _preArmFirstTurn, t, -1);
                    turn = t;
                    return true;
                }
            }
            catch (Exception ex)
            {
                Plugin.Log?.LogWarning("[Scenario] Pre-arm turn read unavailable (" + ex.GetType().Name + ").");
            }
            return false;
        }

        internal static bool TryInterceptPreArmAiRun(int empireIndex)
        {
            if (Volatile.Read(ref _preArmActive) == 0) return false;
            int seats = Volatile.Read(ref _preArmSeatCount);
            if (empireIndex < 0 || empireIndex >= seats || empireIndex >= MaxPreArmSeats) return false;
            if (TryReadPreArmSandboxTurn(out int liveTurn) && liveTurn == 0)
            {
                Interlocked.Increment(ref PreArmUnsuppressedAi[empireIndex]);
                return false;
            }
            Interlocked.Increment(ref PreArmSuppressedAi[empireIndex]);
            return true;
        }

        internal static bool TryInterceptPreArmOrder(int empireIndex, bool isReadyOrder)
        {
            if (Volatile.Read(ref _preArmActive) == 0) return false;
            int seats = Volatile.Read(ref _preArmSeatCount);
            if (empireIndex < 0 || empireIndex >= seats || empireIndex >= MaxPreArmSeats) return false;
            bool hasTurn = TryReadPreArmSandboxTurn(out int liveTurn);
            if (isReadyOrder && (!hasTurn || liveTurn != 0))
            {
                Interlocked.Increment(ref PreArmBlockedReady[empireIndex]);
                return true;
            }
            Interlocked.Increment(ref PreArmDispatchedOrders[empireIndex]);
            return false;
        }

        internal static PreArmTurnBarrierProofDto GetPreArmProof()
        {
            var p = Volatile.Read(ref _preArmProof);
            if (p == null) return null;
            string activeId;
            lock (Gate) activeId = id;
            if (!string.IsNullOrEmpty(activeId) && !string.Equals(p.PreparationId, activeId, StringComparison.Ordinal))
                return null;
            return p;
        }

        internal static void ReadStatus(SessionStatusDto status)
        {
            lock (Gate)
            {
                status.PreparationId = id;
                status.PreparationState = stage;
                status.PreparationTurn = turn;
                status.PreparationStopTurn = stop != null ? stop.StopTurn : -1;
                status.PreparationResultHeld = capturedStop;
            }
        }

        internal static bool Arm(string setupId, string title, int sourceTurn, int expectedCount = 0)
        {
            if (string.IsNullOrEmpty(setupId)) return true;
            if (!ExperimentFiles.ValidId(setupId) || SandboxManager.IsStarted || LlmTurnBarrierController.Enabled ||
                !SpectatorController.AllAiAutoPlay) return false;
            try
            {
                string path = ExperimentFiles.PathFor(setupId);
                var info = new FileInfo(path);
                if (!info.Exists || info.Length > 16384 || (info.Attributes & FileAttributes.ReparsePoint) != 0) return false;
                string consumed = path + ".consumed";
                File.Move(path,consumed);
                ExperimentSetup spec;
                try
                {
                    spec = JsonConvert.DeserializeObject<ExperimentSetup>(File.ReadAllText(consumed),
                        new JsonSerializerSettings { MissingMemberHandling=MissingMemberHandling.Error, TypeNameHandling=TypeNameHandling.None, FloatParseHandling=FloatParseHandling.Decimal });
                }
                finally { File.Delete(consumed); }
                if (spec == null || !spec.Matches(setupId,title,sourceTurn,DateTime.UtcNow.Ticks) ||
                    expectedCount > 0 && spec.SeatCount != expectedCount) return false;
                lock (Gate)
                {
                    if (pending != null || SandboxManager.IsStarted) return false;
                    stop = null;
                    capturedStop = false;
                    owner = null;
                    game = "";
                    started = false;
                    stage = "AwaitingSandbox";
                    id = setupId;
                    turn = spec.TargetTurn;
                    BeginPreArmLocked(setupId, spec);
                    Volatile.Write(ref pending,spec);
                    return true;
                }
            }
            catch (Exception ex)
            {
                Plugin.Log?.LogWarning("[Scenario] Cannot consume operator setup ("+ex.GetType().Name+").");
                return false;
            }
        }

        internal static void Clear(string reason)
        {
            ExperimentSetup aborted=null;
            lock (Gate)
            {
                if (reason=="Shutdown" && !string.IsNullOrEmpty(id))
                {
                    if (stage=="AwaitingSandbox" && pending!=null && owner==null && pending.Id==id &&
                        !string.IsNullOrEmpty(pending.SourceTitle)) aborted=pending;
                    if (stage=="Held" || stage=="OperatorInput" || stage=="SetupFailed")
                        LlmTurnBarrierController.CloseScenario();
                    id="";
                    started=false;
                    turn=-1;
                    stage="Shutdown";
                    ResetPreArmLocked(true);
                }
                else if (pending != null)
                {
                    stage = reason;
                    FinalizePreArmLocked(id, turn, false);
                }
                Volatile.Write(ref stop,null);
                capturedStop=false;
                owner = null;
                game = "";
                Volatile.Write(ref pending,null);
            }
            // GetStatus takes StatusLock before Gate. Never invert that order.
            if (aborted!=null) SessionController.NoteAbortedLoad(aborted.Id,aborted.SourceTitle);
        }

        internal static void OnRelease()
        {
            lock (Gate)
            {
                if (stage=="OperatorInput" && pending!=null)
                {
                    turn=pending.InputTurns.Count==0 ? pending.TargetTurn : pending.InputTurns[0];
                    stage="RunningNative";
                }
                else if (stage=="Held")
                {
                    stage="Released";
                    Volatile.Write(ref stop,null);
                    capturedStop=false;
                }
            }
        }

        // Read only the claim at the active preparation id. No client-specified
        // stop turn or seat changes are accepted over a player tool.
        internal static void ReadOperatorStop()
        {
            lock (Gate)
            {
                if (stage!="Held" || stop!=null || owner==null || !started || !ExperimentFiles.ValidId(id))return;
                try
                {
                    var info=new FileInfo(HandoffFiles.ClaimPath(id));
                    if (!info.Exists || info.Length>4096 || (info.Attributes & FileAttributes.ReparsePoint)!=0)return;
                    var candidate=JsonConvert.DeserializeObject<ExperimentStop>(File.ReadAllText(info.FullName),
                        new JsonSerializerSettings {MissingMemberHandling=MissingMemberHandling.Error,TypeNameHandling=TypeNameHandling.None});
                    if (candidate!=null && candidate.Matches(id,game,candidate.LoadId,turn,(int)Count.GetValue(null)) &&
                        SnapshotSyncHook.MatchesLoad(candidate.LoadId))
                        Volatile.Write(ref stop,candidate);
                }
                catch (Exception ex)
                {
                    Plugin.Log?.LogWarning("[Scenario] Cannot bind operator result ("+ex.GetType().Name+").");
                }
            }
        }

        // Before another native seat can act, hold *all* seats again. Neither
        // setup orders nor stock edits can be replayed here, even for multi-turn runs.
        private static void StopAtResult(object sandbox)
        {
            lock (Gate)
            {
                var req=stop;
                if (req==null || capturedStop || sandbox==null || stage!="Held" || owner!=sandbox)return;
                int current=(int)CurrentTurn.GetValue(sandbox,null);
                if (current<req.StopTurn)return;
                if (current!=req.StopTurn || !started || !SpectatorController.AllAiAutoPlay ||
                    !Equals(Online.GetValue(sandbox,null),false) || Role.GetValue(sandbox,null)?.ToString()!="Authority" ||
                    !req.Matches(id,SandboxAccess.GameId,req.LoadId,turn,(int)Count.GetValue(null)) ||
                    !SnapshotSyncHook.MatchesLoad(req.LoadId) ||
                    !LlmTurnBarrierController.HoldScenario(req.SeatCount,current,true))
                {
                    Plugin.Log?.LogError("[Scenario] Could not confirm result boundary.");
                    return;
                }
                capturedStop=true;
                Plugin.Log?.LogInfo("[Scenario] Operator result held before T"+current+" player input.");
            }
        }

        internal static void OnStart()
        {
            lock (Gate)
            {
                if (pending == null) return;
                if (started || owner != null || pending.ExpiresUtcTicks < DateTime.UtcNow.Ticks)
                    Clear("StartMismatch");
                else started = true;
            }
        }

        private static void Enter(object sandbox)
        {
            if (Volatile.Read(ref pending) == null) return;
            lock (Gate)
            {
                var spec = pending;
                if (spec == null) return;
                try
                {
                    if (!started || sandbox == null || !SpectatorController.AllAiAutoPlay ||
                        LlmTurnBarrierController.Enabled || !Equals(Online.GetValue(sandbox,null),false) ||
                        Role.GetValue(sandbox,null)?.ToString() != "Authority" ||
                        !Equals(Count.GetValue(null),spec.SeatCount))
                    { Clear("RequiresLocalAllAi"); return; }
                    string gameId=SandboxAccess.GameId;
                    if (string.IsNullOrEmpty(gameId) || owner != null && (owner != sandbox || game != gameId))
                    { Clear("GameMismatch"); return; }
                    int current = (int)CurrentTurn.GetValue(sandbox,null);
                    if (current >= 0) Interlocked.CompareExchange(ref _preArmFirstTurn, current, -1);
                    if (owner == null && spec.SourceTurn >= 0 && current != spec.SourceTurn)
                    { Clear("SourceTurnMismatch"); return; }
                    owner = sandbox;
                    game = gameId;
                    int next=spec.InputTurns.Count==0 ? spec.TargetTurn : spec.InputTurns[0];
                    if (current < next) { stage = "RunningNative"; turn=next; return; }
                    if (current != next) { Clear("TargetMissed"); return; }
                    if (current<spec.TargetTurn)
                    {
                        if (!LlmTurnBarrierController.HoldScenario(spec.SeatCount,current))
                        { Clear("TurnNotHeld"); return; }
                        spec.InputTurns.RemoveAt(0);
                        turn=current;
                        stage="OperatorInput";
                        return;
                    }
                    turn=current;

                    // This runs on the simulation thread, before the game's TurnMain.Begin
                    // unlocks the native AI. Consume before applying to prevent retries on reload.
                    Volatile.Write(ref pending,null);
                    bool held = LlmTurnBarrierController.HoldScenario(spec.SeatCount,current);
                    FinalizePreArmLocked(spec.Id, spec.TargetTurn, held);
                    if (!held)
                    { stage = "TurnNotHeld"; return; }
                    ApplyInitialBalances(spec);
                    stage = "Held";
                    Plugin.Log?.LogInfo("[Scenario] Offline turn held at T"+current+" before AI input.");
                }
                catch (Exception ex)
                {
                    Clear("SetupFailed");
                    stage = "SetupFailed";
                    Plugin.Log?.LogError("[Scenario] Setup failed ("+ex.GetType().Name+"). Discard this branch.");
                }
            }
        }

        private static void ApplyInitialBalances(ExperimentSetup spec)
        {
            var edits = new List<(FieldInfo field,object empire,EditableProperty previous,EditableProperty desired)>();
            foreach (var row in spec.Stocks)
            {
                var empire = SandboxAccess.TryGetSimMajorEmpire(row.Seat);
                if (empire == null || !Equals(AccessTools.Field(empire.GetType(),"IsAlive")?.GetValue(empire),true))
                    throw new InvalidOperationException();
                void Prepare(string fieldName, decimal? amount)
                {
                    if (amount == null) return;
                    FieldInfo field = AccessTools.Field(empire.GetType(),fieldName);
                    var old = (EditableProperty)field.GetValue(empire);
                    var next = old;
                    if (FixedPoint.Epsilon.Raw!=1 || !ExperimentFiles.ValidStock(amount,FixedPoint.One.Raw))throw new InvalidOperationException("Unexpected balance precision.");
                    int whole=decimal.ToInt32(amount.Value);
                    int fraction=decimal.ToInt32((amount.Value-whole)*FixedPoint.One.Raw);
                    next.Value = (FixedPoint)whole + FixedPoint.Epsilon*fraction;
                    if (next.Value.Raw!=amount.Value*FixedPoint.One.Raw) throw new OverflowException();
                    edits.Add((field,empire,old,next));
                }
                Prepare("MoneyStock",row.Money);
                Prepare("InfluenceStock",row.Influence);
            }
            int written = 0;
            try
            {
                foreach (var edit in edits)
                {
                    edit.field.SetValue(edit.empire,edit.desired);
                    written++;
                    if (((EditableProperty)edit.field.GetValue(edit.empire)).Value != edit.desired.Value)
                        throw new InvalidOperationException();
                }
            }
            catch
            {
                for (int i = written-1; i >= 0; --i)
                    edits[i].field.SetValue(edits[i].empire,edits[i].previous);
                throw;
            }
        }

        [HarmonyPatch("Amplitude.Mercury.Sandbox.SandboxState_TurnMain, Amplitude.Mercury.Firstpass","Begin")]
        internal static class BeforeMain
        {
            private static void Prefix(object __instance)
            {
                if (Volatile.Read(ref pending)==null && Volatile.Read(ref stop)==null)return;
                try
                {
                    var sandbox=AccessTools.Field(__instance.GetType(), "sandbox")?.GetValue(__instance);
                    if (Volatile.Read(ref pending)!=null) Enter(sandbox);
                    else StopAtResult(sandbox);
                }
                catch { Clear("SandboxUnavailable"); }
            }
        }
    }

    internal static partial class LlmTurnBarrierController
    {
        internal static bool HoldScenario(int count, int turn, bool resume=false)
        {
            string scope = SnapshotSyncHook.CacheKey;
            lock (BarrierLock)
            {
                if (!PlayerBattleInput.Ready || string.IsNullOrEmpty(scope) || _enabled!=resume || count < 2 || count > 10 ||
                    resume && (!_holdTurnUntilLlmReady || !_suppressNativeAiBrain || !_enableTacticalBattles ||
                        _tacticalLoad!=scope)) return false;
                LlmEmpires.Clear();
                for (int i=0;i<count;i++) LlmEmpires.Add(i);
                _enabled = _holdTurnUntilLlmReady = _suppressNativeAiBrain = _enableTacticalBattles = true;
                _manualBattles = false;
                _tacticalLoad = _trackedGameId = scope;
                _resolvedReadyLoad = scope;
                _trackedTurn = turn;
                AuthorizedEndTurnEmpires.Clear();
                BlockedReadyCounts.Clear();
                SuppressedBrainCounts.Clear();
                return true;
            }
        }
    }
}
