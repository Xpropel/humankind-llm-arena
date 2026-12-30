using System;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Threading;
using Amplitude.Mercury.Interop;
using HarmonyLib;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;
using AISnapshots=Amplitude.Mercury.Interop.AI.Snapshots;

namespace HumankindLLMBridge
{
    // Passive observer. An end-deployment order with a negative seat processes
    // every contender, so neither the ready bit nor the event alone can prove
    // this player's command. Only watch the exact local object we submitted.
    [HarmonyPatch("Amplitude.Mercury.Simulation.Battle, Amplitude.Mercury.Firstpass",
        "Amplitude.Mercury.Simulation.IBattleOrderProcessor.ProcessOrderBattleEndDeployment")]
    internal static class OwnDeploymentEndObserver
    {
        private static readonly object TableLock = new object();
        private static readonly ConditionalWeakTable<OrderBattleEndDeployment,Watch> Pending=
            new ConditionalWeakTable<OrderBattleEndDeployment,Watch>();
        private static readonly FieldInfo Frame=AccessTools.Field(
            AccessTools.TypeByName("Amplitude.Mercury.Sandbox.Sandbox"),"Frame");

        internal sealed class Watch : IDisposable
        {
            internal OrderBattleEndDeployment Order;
            internal MatchSnapshotLifetime Scope;
            internal BattleCellRequest Cell;
            internal BattleReport Report;
            internal string Action,Group;
            internal int SelectionFrame,Start,Calls;
            internal volatile ObservedDeploymentEnd Proof;

            internal bool Bound()=>Scope==SnapshotSyncHook.ObservedBattleScope && Scope.Matches(SandboxAccess.GameId) &&
                Scope.LoadId==Cell.LoadId && Scope.GameId==Cell.GameId && Cell.Viewer>=0 &&
                (ulong)Order.BattleGUID==Cell.BattleGuid && Order.EmpireIndex==Cell.Viewer;

            internal void Complete(GameActionResultDto ticket)
            {
                var receipt=Proof;
                if (receipt==null || Volatile.Read(ref Calls)!=1 || ticket?.ActionId!=Action ||
                    ticket.ActionType!="battle_tactical" || !ticket.Succeeded || ticket.IsTimeout ||
                    ticket.PostOrderResponse!="Valid" || ticket.PostOrderResponseValue!=1 ||
                    ticket.OrderResponse!="Valid" || ticket.OrderType!=nameof(OrderBattleEndDeployment))return;
                try { if (Bound())ticket.ObservedEndDeployment=receipt; }
                catch (Exception) { CaptureDiagnostics.Unavailable(); /* No evidence after a load change. */ }
            }

            public void Dispose() { lock (TableLock) Pending.Remove(Order); }
        }

        internal static Watch Observe(OrderBattleEndDeployment order,EmpireCompleteHumanView view,
            BattleCellRequest q,string action)
        {
            if (order==null || q?.Phase!=BattlePhase.StateDeployment || q.Unit!=0 ||
                string.IsNullOrWhiteSpace(action) || view?.Meta==null || view.Meta.SandboxFrame<0 ||
                !TacticalGuard.Same(q,TacticalGuard.Select(view,q.BattleGuid,0,-1,TacticalGuard.EndPlacement)))return null;
            var selected=TacticalGuard.Find(view,q.BattleGuid);
            var scope=SnapshotSyncHook.ObservedBattleScope;
            if (scope==null || !DeploymentEndChecks.OwnParticipant(selected,q.Viewer))return null;
            var w=new Watch {Order=order,Scope=scope,Cell=q,Action=action,
                Group=selected.ViewerTurn.OwnGroupRole,SelectionFrame=view.Meta.SandboxFrame};
            if (!w.Bound())return null;
            lock (TableLock) Pending.Add(order,w);
            return w;
        }

        private static void Prefix(object __instance,OrderBattleEndDeployment __0,out Watch __state)
        {
            __state=null;
            try
            {
                if (__0==null)return;
                Watch w;
                bool found;
                lock (TableLock) found=Pending.TryGetValue(__0,out w);
                if (!found || !ReferenceEquals(w.Order,__0) ||
                    Interlocked.Increment(ref w.Calls)!=1 || !w.Bound() || AISnapshots.Game?.Turn!=w.Cell.Turn)return;
                var report=BattleReportL1Reader.DeploymentEndReport(__instance,w.Cell,w.Group);
                if (report==null || report.BattleActions==null || report.BattleActionCount<0 || report.BattleActionCount>report.BattleActions.Length)return;
                w.Report=report;
                w.Start=report.BattleActionCount;
                __state=w;
            }
            catch (Exception) { __state=null; }
        }

        private static void Postfix(object __instance,OrderBattleEndDeployment __0,Watch __state)
        {
            var w=__state;
            if (w==null)return;
            try
            {
                if (!ReferenceEquals(w.Order,__0) || !w.Bound() || AISnapshots.Game?.Turn!=w.Cell.Turn ||
                    !BattleReportL1Reader.SameEndReport(__instance,w.Cell,w.Report) ||
                    !(Frame?.GetValue(null) is int frame) || frame<w.SelectionFrame)return;
                bool? ready=BattleReportL1Reader.OwnDeploymentReady(__instance,w.Cell.Viewer);
                var rows=w.Report.BattleActions;
                int stop=w.Report.BattleActionCount;
                if (ready!=true || rows==null || stop>rows.Length || stop<=w.Start || w.Start<0)return;
                int found=-1;
                for (int i=w.Start;i<stop;i++)
                {
                    if (rows[i].Type!=BattleReportActionTypes.EndDeployment)continue;
                    if (found>=0 || rows[i].EmpireIndex!=w.Cell.Viewer)return;
                    found=i;
                }
                if (found<0 || w.Report.BattleActionCount!=stop || !ReferenceEquals(rows,w.Report.BattleActions))return;
                w.Proof=new ObservedDeploymentEnd{ActionId=w.Action,Selection=w.Cell,OwnGroupRole=w.Group,
                    SelectionFrame=w.SelectionFrame,ObservedAtFrame=frame,DeploymentReady=ready,
                    EmpireIndex=rows[found].EmpireIndex,EventType=rows[found].Type.ToString()};
            }
            catch (Exception) { CaptureDiagnostics.Unavailable(); /* A missing reading does not alter engine processing. */ }
        }
    }

    internal static partial class BattleReportL1Reader
    {
        internal static bool? OwnDeploymentReady(object battle,int viewer)=>ReadViewerReady(battle,_deploymentReady,viewer);

        internal static BattleReport DeploymentEndReport(object battle,BattleCellRequest q,string group)
        {
            if (q.Phase!=BattlePhase.StateDeployment || ReadEnumName(battle,_phase)!=q.Phase ||
                ReadInteger(battle,_fiCurrentRound)!=q.Round || ReadInteger(battle,_turn)!=q.BattleTurn ||
                ReadUlong(battle,_fiBattleGuid)!=q.BattleGuid || OwnDeploymentReady(battle,q.Viewer)!=false ||
                ObservedGroup(battle,q.Viewer)!=group || _tryGetContender==null)return null;
            object[] args={q.Viewer,null};
            if (!(_tryGetContender.Invoke(battle,args) is bool found) || !found ||
                ReadInteger(args[1],_contenderEmpire)!=q.Viewer || !(ReadRaw(args[1],_forceAI) is bool ai) || ai)return null;
            return ReadRaw(battle,_fiBattleReport) as BattleReport;
        }
    }
}
