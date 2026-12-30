using System;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Threading;
using Amplitude.Mercury.Interop;
using HarmonyLib;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;
using AISnapshots = Amplitude.Mercury.Interop.AI.Snapshots;

namespace HumankindLLMBridge
{
    // Capture only the newly appended UnitMove under the exact OrderBattleMove
    // submitted by this seat. A flag-capturing move can close the battle before
    // the first post-order snapshot.
    internal static class OwnBattleMoveObserver
    {
        private static readonly object TableLock = new object();
        private static readonly ConditionalWeakTable<Order, Watch> Pending = new ConditionalWeakTable<Order, Watch>();
        private static readonly FieldInfo Frame = AccessTools.Field(
            AccessTools.TypeByName("Amplitude.Mercury.Sandbox.Sandbox"), "Frame");

        internal sealed class Watch : IDisposable
        {
            internal OrderBattleMove Order;
            internal BattleCellRequest Cell;
            internal string Action, SelectedFort;
            internal DeploymentMoveStamp Placement;
            internal bool SamePhase() => Placement==null ? Cell.Phase==BattlePhase.StateContenderRound :
                DeploymentMoveChecks.Shape(Cell) && Cell.Viewer==Placement.EmpireIndex;
            internal MatchSnapshotLifetime Scope;
            internal ulong Actor;
            internal int SelectionFrame, Calls, Start;
            internal BattleReport Report;
            internal volatile ObservedBattleMove Move;

            internal void Complete(GameActionResultDto ticket)
            {
                var move = Move;
                if (move == null || !SamePhase() || Cell.Target != (SelectedFort ?? "open") || Volatile.Read(ref Calls) != 1 || ticket?.ActionId != Action ||
                    ticket.ActionType != "battle_tactical" || !ticket.Succeeded || ticket.IsTimeout ||
                    ticket.PostOrderResponse != "Valid" || ticket.PostOrderResponseValue != 1 ||
                    ticket.OrderResponse != "Valid" || ticket.OrderType != "OrderBattleMove" ||
                    Scope != SnapshotSyncHook.ObservedBattleScope || !Scope.Matches(SandboxAccess.GameId) ||
                    Scope.LoadId != Cell.LoadId)
                    return;
                ticket.ObservedBattleMove = move;
            }

            public void Dispose() { lock (TableLock) Pending.Remove(Order); }
        }

        internal static Watch Observe(OrderBattleMove order, PlayerObservation observation, BattleCellRequest q, string action, ulong selected)
        {
            bool placing=q?.Phase==BattlePhase.StateDeployment;
            if (order == null || (!placing && q?.Phase != BattlePhase.StateContenderRound) || string.IsNullOrWhiteSpace(action) ||
                q.Unit == 0 || q.From < 0 || q.To < 0 || q.From == q.To ||
                q.PenultimateTileIndex.HasValue)
                return null;
            var scope = SnapshotSyncHook.ObservedBattleScope;
            var view = observation?.View;
            if (scope == null || !scope.Matches(q.GameId) || scope.LoadId != q.LoadId ||
                placing && !DeploymentMoveChecks.Selected(view,q) ||
                (q.Target=="open" ? selected!=0 : selected==0 || !BattleMoveChecks.FortSelection(view,q)) ||
                !BattleObservation.Matches(observation, q, selected))
                return null;
            var battle = TacticalGuard.Find(view, q.BattleGuid);
            var actor = TacticalGuard.UnitAt(battle, q.From);
            if (battle == null || actor == null || actor.BattleUnitGuid != q.Unit || actor.UnitGuid == 0 ||
                actor.EmpireIndex != q.Viewer || actor.IsDead || !TacticalGuard.LiveCell(view, battle, q.To))
                return null;
            if (!OrderMatches(order, q)) return null;
            var watch = new Watch
            {
                Order = order,
                Scope = scope,
                Action = action,
                SelectedFort = q.Target=="open" ? null : q.Target,
                Cell = q,
                Actor = actor.UnitGuid,
                Placement = placing ? new DeploymentMoveStamp {
                    EventType=BattleReportActionTypes.UnitTeleport.ToString(), EmpireIndex=q.Viewer,
                    OwnGroupRole=battle.ViewerTurn.OwnGroupRole,SelectionObservation=view.Meta.SeatObservationSequence,
                    SelectionCapturedAtUtc=view.Meta.CapturedAtUtc.ToUniversalTime()
                } : null,
                SelectionFrame = view.Meta.SandboxFrame
            };
            lock (TableLock) Pending.Add(order, watch);
            return watch;
        }

        private static bool OrderMatches(OrderBattleMove m, BattleCellRequest q)
        {
            return m != null && (ulong)m.BattleGUID == q.BattleGuid && (ulong)m.BattleUnitGUID == q.Unit &&
                m.AStarResults.StepCount > 0 && m.AStarResults.Steps != null &&
                m.AStarResults.StepCount <= m.AStarResults.Steps.Length &&
                m.AStarResults.Steps[m.AStarResults.StepCount - 1].TileIndex == q.To;
        }

        private static Watch Before(object battle, OrderBattleMove order)
        {
            try
            {
                if (order == null) return null;
                Watch w;
                bool found;
                lock (TableLock) found = Pending.TryGetValue(order, out w);
                if (!found || !ReferenceEquals(order, w.Order) ||
                    Interlocked.Increment(ref w.Calls) != 1 || w.Scope != SnapshotSyncHook.ObservedBattleScope ||
                    !w.Scope.Matches(SandboxAccess.GameId) || AISnapshots.Game?.Turn != w.Cell.Turn ||
                    !OrderMatches(order, w.Cell))
                    return null;
                if (!w.SamePhase())return null;
                var report = w.Placement==null ? BattleReportL1Reader.OwnEndReport(battle, w.Cell) :
                    BattleReportL1Reader.DeploymentEndReport(battle,w.Cell,w.Placement.OwnGroupRole);
                if (report == null || report.BattleActionCount < 0 ||
                    (report.BattleActions == null ? report.BattleActionCount != 0 : report.BattleActionCount > report.BattleActions.Length))
                    return null;
                w.Report = report;
                w.Start = report.BattleActionCount;
                return w;
            }
            catch (Exception) { CaptureDiagnostics.Unavailable(); return null; }
        }

        private static void After(object battle, Watch w)
        {
            if (w == null) return;
            try
            {
                var q = w.Cell;
                if (w.Scope != SnapshotSyncHook.ObservedBattleScope || !OrderMatches(w.Order, q) ||
                    !BattleReportL1Reader.SameEndReport(battle, q, w.Report))
                    return;
                int stop = w.Report.BattleActionCount;
                var rows = w.Report.BattleActions;
                if (rows == null || w.Start < 0 || stop <= w.Start || stop > rows.Length) return;
                if (!w.SamePhase())return;
                bool placing=w.Placement!=null;
                if (placing && (stop-w.Start!=1 || AISnapshots.Game?.Turn!=q.Turn ||
                    !ReferenceEquals(w.Report,BattleReportL1Reader.DeploymentEndReport(battle,q,w.Placement.OwnGroupRole))))return;
                var expected=placing?BattleReportActionTypes.UnitTeleport:BattleReportActionTypes.UnitMove;
                int moves = 0;
                bool ambiguous = false;
                BattleReportAction move = default(BattleReportAction);
                for (int i = w.Start; i < stop; i++)
                {
                    var e = rows[i];
                    if (placing && e.ChildrenCount!=0 || !placing && e.Type==BattleReportActionTypes.UnitTeleport)return;
                    if (e.Type != expected)
                    {
                        if (OwnBattleDeathObserver.IsCombatReportAction(e.Type) ||
                            OwnBattleDeathObserver.ContainsCombatAction(e))
                            ambiguous = true;
                        continue;
                    }
                    if (++moves != 1 || e.EmpireIndex != q.Viewer || (ulong)e.EntityGUID != q.Unit ||
                        OwnBattleDeathObserver.ContainsCombatAction(e))
                        return;
                    move = e;
                }
                if (ambiguous || moves != 1 || move.Type != expected ||
                    move.BattleUnitInfo == null || move.BattleUnitInfo.Length != 1)
                    return;
                var own = move.BattleUnitInfo[0];
                if (!own.WorldPosition.IsWorldPositionValid()) return;
                int destTile = own.WorldPosition.ToTileIndex();
                if (placing)
                {
                    if (own.EmpireIndex!=q.Viewer || (ulong)own.BattleUnitGuid!=q.Unit ||
                        (ulong)own.UnitGuid!=w.Actor || destTile!=q.To || destTile==q.From)return;
                }
                else if (!BattleMoveChecks.NativeMatch(q, w.Actor, move.EmpireIndex, move.EntityGUID,
                        own.EmpireIndex, own.BattleUnitGuid, own.UnitGuid, destTile, w.SelectedFort))return;
                if (w.Report.BattleActionCount != stop || !ReferenceEquals(rows, w.Report.BattleActions) ||
                    !BattleReportL1Reader.SameEndReport(battle, q, w.Report) ||
                    !(Frame?.GetValue(null) is int frame) || frame < w.SelectionFrame)
                    return;
                w.Move = new ObservedBattleMove
                {
                    ActionId = w.Action,
                    OrderType = "OrderBattleMove",
                    Selection = q,
                    SelectionFrame = w.SelectionFrame,
                    ObservedAtFrame = frame,
                    OwnUnitGuid = own.UnitGuid,
                    Deployment = w.Placement,
                    DestinationTile = destTile
                };
            }
            catch (Exception) { CaptureDiagnostics.Unavailable(); /* A missing native receipt leaves closure unconfirmed. */ }
        }

        [HarmonyPatch("Amplitude.Mercury.Simulation.Battle, Amplitude.Mercury.Firstpass",
            "Amplitude.Mercury.Simulation.IBattleOrderProcessor.ProcessOrderBattleMove")]
        internal static class MovePatch
        {
            private static void Prefix(object __instance, OrderBattleMove __0, out Watch __state) =>
                __state = Before(__instance, __0);
            private static void Postfix(object __instance, Watch __state) => After(__instance, __state);
        }
    }
}
