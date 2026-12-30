using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Linq;
using System.Reflection;
using System.Threading;
using Amplitude.Mercury.Interop;
using HarmonyLib;
using HumankindArena.Contracts;
using AISnapshots = Amplitude.Mercury.Interop.AI.Snapshots;

namespace HumankindLLMBridge
{
    // The engine also calls BattleEndRound from ForceNextState. Only observe its
    // player order processor, for the very object posted by this tactical command.
    [HarmonyPatch]
    internal static class OwnEndRoundObserver
    {
        private sealed class OrderIdentity : IEqualityComparer<OrderBattleEndRound>
        {
            public bool Equals(OrderBattleEndRound x,OrderBattleEndRound y)=>ReferenceEquals(x,y);
            public int GetHashCode(OrderBattleEndRound order)=>RuntimeHelpers.GetHashCode(order);
        }

        private static readonly ConcurrentDictionary<OrderBattleEndRound,Watch> Pending =
            new ConcurrentDictionary<OrderBattleEndRound,Watch>(new OrderIdentity());

        private static MethodBase TargetMethod()
        {
            var battle=typeof(BattleReport).Assembly.GetType("Amplitude.Mercury.Simulation.Battle");
            var candidates=battle?.GetMethods(BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Instance)
                .Where(m=>m.Name.EndsWith("IBattleOrderProcessor.ProcessOrderBattleEndRound",StringComparison.Ordinal) &&
                    m.ReturnType==typeof(void) && m.GetParameters().Length==1 &&
                    m.GetParameters()[0].ParameterType==typeof(OrderBattleEndRound)).Take(2).ToArray();
            return candidates?.Length==1?candidates[0]:null;
        }

        private static bool Prepare()
        {
            try { return TargetMethod()!=null; }
            catch (Exception) { CaptureDiagnostics.Unavailable(); return false; }
        }

        internal sealed class Watch : IDisposable
        {
            internal OrderBattleEndRound Order;
            internal BattleCellRequest Cell;
            internal string Action;
            internal BattleReport Report;
            internal int Start, Calls;
            internal volatile bool Recorded;

            internal void Complete(GameActionResultDto ticket)
            {
                if (!Recorded || Volatile.Read(ref Calls)!=1 || ticket?.ActionId!=Action ||
                    ticket.ActionType!="battle_tactical" || ticket.OrderType!="OrderBattleEndRound")return;
                if (ticket.IsTimeout)
                {
                    if (string.Equals(ticket.OrderResponse, "Timeout", StringComparison.Ordinal))
                    {
                        try
                        {
                            if (Cell.GameId==SandboxAccess.GameId && SnapshotSyncHook.MatchesLoad(Cell.LoadId))
                            {
                                const string note = " [Read-only: ProcessOrderBattleEndRound recorded EndEmpireRound+UpdateBattleUnits after wait expired; verify battle round before retrying.]";
                                if (string.IsNullOrEmpty(ticket.Message) || ticket.Message.IndexOf("ProcessOrderBattleEndRound recorded", StringComparison.Ordinal) < 0)
                                    ticket.Message = (ticket.Message ?? string.Empty) + note;
                            }
                        }
                        catch (Exception) { CaptureDiagnostics.Unavailable(); /* Timeout stays PendingOrUnverified on changing session. */ }
                    }
                    return;
                }
                if (!ticket.Succeeded || ticket.PostOrderResponse!="Valid")return;
                // The worker rechecks the session here. Neither simulation callback takes a bridge lock.
                try
                {
                    if (Cell.GameId==SandboxAccess.GameId && SnapshotSyncHook.MatchesLoad(Cell.LoadId))
                        ticket.ObservedEndRound=Cell;
                }
                catch (Exception) { CaptureDiagnostics.Unavailable(); /* A changing session has no usable receipt. */ }
            }

            public void Dispose() => Pending.TryRemove(Order,out _);
        }

        internal static Watch Observe(OrderBattleEndRound order,BattleCellRequest cell,string action)
        {
            if (order==null || cell==null || cell.Viewer<0 || cell.Unit!=0 || cell.BattleGuid==0 ||
                string.IsNullOrEmpty(action) || string.IsNullOrEmpty(cell.LoadId) || string.IsNullOrEmpty(cell.GameId))return null;
            var watch=new Watch {Order=order,Cell=cell,Action=action};
            return Pending.TryAdd(order,watch)?watch:null;
        }

        private static void Prefix(object __instance,OrderBattleEndRound __0,out Watch __state)
        {
            __state=null;
            try
            {
                if (__0==null || !Pending.TryGetValue(__0,out var watch) || !ReferenceEquals(__0,watch.Order) ||
                    Interlocked.Increment(ref watch.Calls)!=1)return;
                var q=watch.Cell;
                if (__0.EmpireIndex!=q.Viewer || (ulong)__0.BattleGUID!=q.BattleGuid ||
                    q.GameId!=SandboxAccess.GameId || AISnapshots.Game?.Turn!=q.Turn)return;
                var report=BattleReportL1Reader.OwnEndReport(__instance,q);
                if (report==null || report.BattleActionCount<0)return;
                watch.Report=report;
                watch.Start=report.BattleActionCount;
                __state=watch;
            }
            catch (Exception) { __state=null; }
        }

        private static void Postfix(object __instance,Watch __state)
        {
            if (__state==null)return;
            try
            {
                var w=__state;
                var report=w.Report;
                if (!BattleReportL1Reader.SameEndReport(__instance,w.Cell,report))return;
                var rows=report.BattleActions;
                int stop=report.BattleActionCount;
                if (rows==null || stop>rows.Length || stop<=w.Start)return;
                int matching=0;
                for (int i=w.Start;i<stop;i++)
                {
                    if (rows[i].Type!=BattleReportActionTypes.EndEmpireRound || rows[i].EmpireIndex!=w.Cell.Viewer)continue;
                    // BattleEndRound appends the participant's update immediately after their end event.
                    if (++matching!=1 || i+1>=stop || rows[i+1].Type!=BattleReportActionTypes.UpdateBattleUnits ||
                        rows[i+1].EmpireIndex!=w.Cell.Viewer)return;
                }
                w.Recorded=matching==1 && report.BattleActionCount==stop && ReferenceEquals(rows,report.BattleActions);
            }
            catch (Exception) { CaptureDiagnostics.Unavailable(); /* Observation failure must leave native processing untouched. */ }
        }
    }

    internal static partial class BattleReportL1Reader
    {
        internal static BattleReport OwnEndReport(object live,BattleCellRequest q)
        {
            if (q.Phase!="ContenderRound" || ReadEnumName(live,_phase)!=q.Phase ||
                ReadInteger(live,_fiCurrentRound)!=q.Round || ReadInteger(live,_turn)!=q.BattleTurn ||
                ReadUlong(live,_fiBattleGuid)!=q.BattleGuid || _tryGetContender==null)return null;
            object[] args={q.Viewer,null};
            if (!(_tryGetContender.Invoke(live,args) is bool found) || !found ||
                ReadInteger(args[1],_contenderEmpire)!=q.Viewer || !(ReadRaw(args[1],_forceAI) is bool ai) || ai)return null;
            return ReadRaw(live,_fiBattleReport) as BattleReport;
        }

        internal static bool SameEndReport(object live,BattleCellRequest q,BattleReport report) =>
            ReadUlong(live,_fiBattleGuid)==q.BattleGuid && ReferenceEquals(ReadRaw(live,_fiBattleReport),report);
    }
}
