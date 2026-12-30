using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using Amplitude.Mercury.Interop;
using Amplitude.Mercury.Sandbox;
using HarmonyLib;
using HumankindArena.PlayerScope;

namespace HumankindLLMBridge
{
    // Vanilla DepartmentOfCommunication.Notify<T> sets DeletionLock only when
    // Empire.IsReady && Empire.IsAlive && Empire.IsControlledByHuman. Because LLM
    // seats run with ControlledByHuman=false, notifications emitted after
    // OrderEmpireReady (and unacknowledged battle aftermath pins emitted earlier in
    // the turn barrier window) would otherwise be purged at TurnEnd_ClearNotifications.
    // NEVER Harmony-patch open generic DepartmentOfCommunication::Notify<T> on Mono.
    internal static class BattlePinRetention
    {
        private struct TurnSeatKey : IEquatable<TurnSeatKey>
        {
            internal readonly int Turn;
            internal readonly int Seat;

            internal TurnSeatKey(int turn, int seat)
            {
                Turn = turn;
                Seat = seat;
            }

            public bool Equals(TurnSeatKey other)
            {
                return Turn == other.Turn && Seat == other.Seat;
            }

            public override bool Equals(object obj)
            {
                return obj is TurnSeatKey other && Equals(other);
            }

            public override int GetHashCode()
            {
                unchecked { return (Turn * 397) ^ Seat; }
            }
        }

        private sealed class ScopeWatermarks
        {
            internal readonly Dictionary<TurnSeatKey, int> ReadyWatermarks = new Dictionary<TurnSeatKey, int>();
        }

        private static readonly object StateLock = new object();
        private static ConditionalWeakTable<MatchSnapshotLifetime, ScopeWatermarks> Scopes =
            new ConditionalWeakTable<MatchSnapshotLifetime, ScopeWatermarks>();

        private static readonly FieldInfo SandboxInstance = AccessTools.Field(typeof(SandboxManager), "Sandbox");
        private static readonly Type SandboxType = AccessTools.TypeByName("Amplitude.Mercury.Sandbox.Sandbox");
        private static readonly PropertyInfo SandboxTurn = AccessTools.Property(SandboxType, "Turn");
        private static readonly Type DeptCommType = AccessTools.TypeByName("Amplitude.Mercury.Simulation.DepartmentOfCommunication");
        private static readonly FieldInfo AgencyEmpire = AccessTools.Field(DeptCommType, "Empire");
        private static readonly FieldInfo DeptNotifications = AccessTools.Field(DeptCommType, "Notifications");
        private static readonly Type EmpireType = AccessTools.TypeByName("Amplitude.Mercury.Simulation.Empire");
        private static readonly FieldInfo EmpireIndex = AccessTools.Field(EmpireType, "Index");
        private static readonly FieldInfo EmpireIsAlive = AccessTools.Field(EmpireType, "IsAlive");
        private static readonly PropertyInfo EmpireIsReady = AccessTools.Property(EmpireType, "IsReady");
        private static readonly FieldInfo EmpireDeptComm = AccessTools.Field(EmpireType, "DepartmentOfCommunication");

        internal static void Reset()
        {
            lock (StateLock)
            {
                Scopes = new ConditionalWeakTable<MatchSnapshotLifetime, ScopeWatermarks>();
            }
        }

        private static void RecordWatermark(MatchSnapshotLifetime scope, int turn, int seat, int nextNotificationId)
        {
            if (scope == null || turn < 0 || seat < 0 || nextNotificationId < 0) return;
            lock (StateLock)
            {
                var table = Scopes.GetOrCreateValue(scope);
                var key = new TurnSeatKey(turn, seat);
                if (table.ReadyWatermarks.TryGetValue(key, out int existing))
                {
                    if (nextNotificationId < existing)
                        table.ReadyWatermarks[key] = nextNotificationId;
                }
                else
                {
                    table.ReadyWatermarks[key] = nextNotificationId;
                }

                if (table.ReadyWatermarks.Count > 64)
                {
                    var stale = new List<TurnSeatKey>();
                    foreach (var kv in table.ReadyWatermarks)
                    {
                        if (kv.Key.Turn < turn - 2)
                            stale.Add(kv.Key);
                    }
                    for (int i = 0; i < stale.Count; i++)
                        table.ReadyWatermarks.Remove(stale[i]);
                }
            }
        }

        private static void ClearWatermark(MatchSnapshotLifetime scope, int turn, int seat)
        {
            if (scope == null || turn < 0 || seat < 0) return;
            lock (StateLock)
            {
                if (Scopes.TryGetValue(scope, out var table))
                    table.ReadyWatermarks.Remove(new TurnSeatKey(turn, seat));
            }
        }

        private static int? TryGetWatermark(MatchSnapshotLifetime scope, int turn, int seat)
        {
            if (scope == null || turn < 0 || seat < 0) return null;
            lock (StateLock)
            {
                if (!Scopes.TryGetValue(scope, out var table)) return null;
                return table.ReadyWatermarks.TryGetValue(new TurnSeatKey(turn, seat), out int watermark)
                    ? (int?)watermark
                    : null;
            }
        }

        private static bool TryResolveLiveLlmOwner(object deptComm, out MatchSnapshotLifetime scope, out object actor, out int seat, out int turn)
        {
            scope = SnapshotSyncHook.ObservedBattleScope;
            actor = null;
            seat = -1;
            turn = -1;
            if (deptComm == null || scope == null || !scope.Matches(SandboxAccess.GameId)) return false;
            actor = AgencyEmpire?.GetValue(deptComm);
            if (actor == null || !(EmpireIndex?.GetValue(actor) is int parsedSeat) || parsedSeat < 0) return false;
            if (!LlmTurnBarrierController.IsLlmControlled(parsedSeat)) return false;
            if (!(EmpireIsAlive?.GetValue(actor) is bool alive) || !alive) return false;
            if (!ReferenceEquals(actor, SandboxAccess.TryGetSimMajorEmpire(parsedSeat))) return false;
            if (!ReferenceEquals(deptComm, EmpireDeptComm?.GetValue(actor))) return false;
            object sandbox = SandboxInstance?.GetValue(null);
            if (sandbox == null || !(SandboxTurn?.GetValue(sandbox, null) is int currentTurn) || currentTurn < 0) return false;
            seat = parsedSeat;
            turn = currentTurn;
            return true;
        }

        [HarmonyPatch("Amplitude.Mercury.Simulation.DepartmentOfCommunication, Amplitude.Mercury.Firstpass",
            "ProcessOrderEmpireReady")]
        internal static class ReadyWatermarkPatch
        {
            private static void Postfix(object __instance, OrderEmpireReady __0, int ___nextNotificationId)
            {
                try
                {
                    if (__0 == null) return;
                    if (!TryResolveLiveLlmOwner(__instance, out var scope, out var actor, out int seat, out int turn)) return;
                    if (!(EmpireIsReady?.GetValue(actor, null) is bool ready)) return;
                    if (!ready)
                    {
                        ClearWatermark(scope, turn, seat);
                        return;
                    }
                    if (___nextNotificationId < 0) return;
                    RecordWatermark(scope, turn, seat, ___nextNotificationId);
                }
                catch (Exception) { CaptureDiagnostics.Unavailable(); /* Passive watermark capture must never disrupt ready processing. */ }
            }
        }

        [HarmonyPatch("Amplitude.Mercury.Simulation.DepartmentOfCommunication, Amplitude.Mercury.Firstpass",
            "TurnEnd_ClearNotifications")]
        internal static class ClearNotificationsPatch
        {
            // Run before OwnBattleResultHistory.Prefix (default Priority.Normal) so retained
            // notifications already carry DeletionLock and are not double-archived.
            [HarmonyPriority(Priority.High)]
            private static void Prefix(object __instance)
            {
                try
                {
                    if (!TryResolveLiveLlmOwner(__instance, out var scope, out var actor, out int seat, out int turn)) return;
                    var list = SandboxAccess.GetEmpireNotificationsList(seat);
                    if (list == null || !ReferenceEquals(list, DeptNotifications?.GetValue(__instance))) return;

                    int? readyWatermark = TryGetWatermark(scope, turn, seat);
                    int count = list.Count;
                    var unackedAftermathBattles = new HashSet<ulong>();

                    for (int i = 0; i < count; i++)
                    {
                        if (!(list[i] is Notification n) || n.NotificationId < 0) continue;
                        if (n.NotificationStatus != NotificationStatus.None && n.NotificationStatus != NotificationStatus.Read) continue;
                        if ((n.NotificationFlags & (NotificationFlags.Obsolete | NotificationFlags.DeletionLock | NotificationFlags.UsedToBeDeletionLocked)) != 0)
                            continue;
                        var dataField = n.GetType().GetField("Data", BindingFlags.Instance | BindingFlags.Public);
                        if (dataField?.FieldType != typeof(BattleAftermathNotificationData)) continue;
                        if (!(dataField.GetValue(n) is BattleAftermathNotificationData aftermath)) continue;
                        ulong battleGuid = aftermath.BattleAftermathInfo.BattleGUID;
                        if (battleGuid != 0 && aftermath.BattleAftermathInfo.IsContender(seat))
                            unackedAftermathBattles.Add(battleGuid);
                    }

                    for (int i = 0; i < count; i++)
                    {
                        if (!(list[i] is Notification n) || n.NotificationId < 0) continue;
                        bool isUnackedAftermath = false;
                        bool isMatchingVerdict = false;
                        var dataField = n.GetType().GetField("Data", BindingFlags.Instance | BindingFlags.Public);
                        if (dataField != null)
                        {
                            if (dataField.FieldType == typeof(BattleAftermathNotificationData))
                            {
                                if (dataField.GetValue(n) is BattleAftermathNotificationData aftermath)
                                {
                                    ulong battleGuid = aftermath.BattleAftermathInfo.BattleGUID;
                                    isUnackedAftermath = battleGuid != 0 && aftermath.BattleAftermathInfo.IsContender(seat);
                                }
                            }
                            else if ((dataField.FieldType == typeof(BattleWonNotificationData) ||
                                      dataField.FieldType == typeof(BattleLostNotificationData)) &&
                                     unackedAftermathBattles.Count > 0 &&
                                     BattleVerdictNotice.TryGetDeliveredBattle(scope, seat, n, out ulong verdictBattle) &&
                                     unackedAftermathBattles.Contains(verdictBattle))
                            {
                                isMatchingVerdict = true;
                            }
                        }

                        if (BattlePin.ShouldRetainNotification(
                                n.NotificationId,
                                (int)n.NotificationStatus,
                                (int)n.NotificationFlags,
                                readyWatermark,
                                isUnackedAftermath,
                                isMatchingVerdict))
                        {
                            n.NotificationFlags |= NotificationFlags.DeletionLock;
                        }
                    }
                }
                catch (Exception) { CaptureDiagnostics.Unavailable(); /* Unmodified native cleanup must always complete. */ }
            }
        }
    }
}
