using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Threading;
using Amplitude.Mercury.Interop;
using Amplitude.Mercury.Sandbox;
using HarmonyLib;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;
using Newtonsoft.Json;
using AISnapshots=Amplitude.Mercury.Interop.AI.Snapshots;

namespace HumankindLLMBridge
{
    internal static partial class ScenarioPreparation
    {
        // Worker side only. Nothing below is read by a player request without
        // the dedicated operator transport header.
        internal static string HeldSiegeTrial(MatchSnapshotLifetime scope,int actor,int atTurn)
        {
            if (scope==null || !Monitor.TryEnter(Gate))return null;
            try
            {
                if (!started || owner==null || stage!="Held" || !ExperimentFiles.ValidId(id) ||
                    stop!=null || capturedStop || pending!=null || turn!=atTurn ||
                    !ReferenceEquals(scope,SnapshotSyncHook.ObservedBattleScope) ||
                    !scope.Matches(game) || game!=SandboxAccess.GameId ||
                    !SpectatorController.AllAiAutoPlay || !Equals(Online.GetValue(owner,null),false) ||
                    Role.GetValue(owner,null)?.ToString()!="Authority" || !Equals(CurrentTurn.GetValue(owner,null),turn) ||
                    !ReferenceEquals(owner,AccessTools.Field(typeof(SandboxManager),"Sandbox")?.GetValue(null)))return null;
                return id;
            }
            finally {Monitor.Exit(Gate);}
        }
    }

    internal static partial class LlmTurnBarrierController
    {
        internal static bool HeldSiegeSeat(MatchSnapshotLifetime scope,int actor,int turn)
        {
            if (scope==null || !Monitor.TryEnter(BarrierLock))return false;
            try
            {
                return !scope.Closed && _trackedTurn==turn && _enabled && _holdTurnUntilLlmReady &&
                    !_manualBattles && _suppressNativeAiBrain && _enableTacticalBattles &&
                    actor>=0 && _tacticalLoad==scope.CacheKey && LlmEmpires.Contains(actor) &&
                    !AuthorizedEndTurnEmpires.Contains(actor);
            }
            finally {Monitor.Exit(BarrierLock);}
        }
    }

    // Worker thread owns the one-use grant. The simulation callbacks below
    // never access the filesystem, submit an order or alter its result.
    internal sealed class OperatorSiegeWitness : IDisposable
    {
        [ThreadStatic] private static OperatorSiegeWitness request;
        private static OperatorSiegeWitness current;
        private MatchSnapshotLifetime scope;
        private string id,key,action,decision,orderName;
        private int actor,turn,registrations,calls,deliveries;
        private int deliveredId=-1;
        private ulong battle;
        private object posted,engagement,ownGroup,tail;
        private IList inbox;
        private int count,entry;
        private volatile ExperimentSiege observed;

        private bool Alive() => OperatorSiegeHooks.Ready && ReferenceEquals(Volatile.Read(ref current),this) &&
            ReferenceEquals(scope,SnapshotSyncHook.ObservedBattleScope) &&
            scope.Matches(SandboxAccess.GameId) && AISnapshots.Game?.Turn==turn;

        internal static OperatorSiegeWitness Enter(Dictionary<string,string> headers,string path,int port,
            string raw,GameActionBatchRequest body,int seat)
        {
            try
            {
                if (!OperatorSiegeHooks.Ready || request!=null || !Thread.CurrentThread.IsThreadPoolThread || MainThreadWork.IsInsideDispatchedWork ||
                    !headers.TryGetValue(SiegeExperimentFiles.Header,out var token) || headers.ContainsKey("origin") ||
                    !headers.TryGetValue("host",out var host) || host!="127.0.0.1:"+port ||
                    !headers.TryGetValue("X-Arena-Game",out var game) ||
                    !headers.TryGetValue("X-Arena-Session",out var load) ||
                    path!="/api/v1/empires/"+seat+"/actions" || !(body?.ExpectedTurn is int atTurn) ||
                    !SiegeExperimentFiles.Selection(body,atTurn,out var who,out var mode,out var guid))return null;
                var scope=SnapshotSyncHook.ObservedBattleScope;
                if (scope==null || scope.LoadId!=load || !scope.Matches(game) ||
                    !LlmTurnBarrierController.HeldSiegeSeat(scope,seat,atTurn))return null;
                string prep=ScenarioPreparation.HeldSiegeTrial(scope,seat,atTurn);
                if (prep==null || File.Exists(HandoffFiles.ClaimPath(prep)) ||
                    !SiegeExperimentFiles.Consume(prep,token,game,load,seat,raw))return null;
                var w=new OperatorSiegeWitness {scope=scope,id=prep,key=token,action=who,
                    decision=mode,actor=seat,turn=atTurn,battle=guid};
                if (Interlocked.CompareExchange(ref current,w,null)!=null)return null;
                request=w;
                return w;
            }
            catch (Exception) { CaptureDiagnostics.Unavailable(); return null; }
        }

        private bool OwnOrder(object order) => decision=="surrender"
            ? order is OrderBattleSurrender surrender && surrender.EmpireIndex==actor && (ulong)surrender.BattleGUID==battle
            : decision=="abandon" && order is OrderBattleAbandonSiege abandon &&
                abandon.EmpireIndex==actor && (ulong)abandon.BattleGUID==battle;

        internal static void Register(int seat,string who,string type,object order)
        {
            var w=request;
            if (w==null)return;
            try
            {
                if (Interlocked.Increment(ref w.registrations)!=1 || !w.Alive() || w.actor!=seat ||
                    w.action!=who || type!="manage_siege" || !w.OwnOrder(order))return;
                w.orderName=order.GetType().Name;
                Volatile.Write(ref w.posted,order);
            }
            catch (Exception) { CaptureDiagnostics.Unavailable(); /* A missing association is never repaired by field equality. */ }
        }

        private static object Read(object instance,string field) =>
            instance==null? null : AccessTools.Field(instance.GetType(),field)?.GetValue(instance);
        private static int? Frame() => AccessTools.Field(AccessTools.TypeByName("Amplitude.Mercury.Sandbox.Sandbox"),
            "Frame")?.GetValue(null) as int?;
        private bool Actor(object instance,object order,out object group)
        {
            group=null;
            if (!Alive() || instance==null || !ReferenceEquals(Volatile.Read(ref posted),order) || !OwnOrder(order) ||
                !(Read(instance,"GUID") is Amplitude.Mercury.Simulation.SimulationEntityGUID guid) ||
                (ulong)guid!=battle)return false;
            bool defender=decision=="surrender";
            group=Read(instance,defender?"DefenderGroup":"AttackerGroup");
            return group!=null && Equals(Read(group,"LeaderEmpireIndex"),actor) &&
                Read(group,"Role")?.ToString()==(defender?"Defender":"Attacker");
        }

        internal static OperatorSiegeWitness Start(object battle,object order)
        {
            var w=Volatile.Read(ref current);
            if (w==null || order==null || !ReferenceEquals(Volatile.Read(ref w.posted),order))return null;
            try
            {
                if (Interlocked.Increment(ref w.calls)!=1 || !w.Actor(battle,order,out var own) ||
                    !Equals(Read(battle,"BattleState"),BattleState.Siege) || !Equals(Read(battle,"IsFinished"),false) ||
                    !(Frame() is int frame) || frame<0)return null;
                var notes=SandboxAccess.GetEmpireNotificationsList(w.actor);
                if (notes==null)return null;
                w.count=notes.Count;
                w.tail=w.count==0 ? null : notes[w.count-1];
                w.inbox=notes;w.engagement=battle;w.ownGroup=own;w.entry=frame;
                return w;
            }
            catch (Exception) { CaptureDiagnostics.Unavailable(); return null; }
        }

        internal static void OnDelivered(object battleEvent,ulong battleId)
        {
            var w=Volatile.Read(ref current);
            if (w==null || w.engagement==null || w.battle!=battleId)return;
            try
            {
                if (Interlocked.Increment(ref w.deliveries)!=1 || !w.Alive() ||
                    !ReferenceEquals(w.engagement,Read(battleEvent,"Battle")) ||
                    !ReferenceEquals(w.inbox,SandboxAccess.GetEmpireNotificationsList(w.actor)) ||
                    !BattleVerdictNotice.DeliveredLoss(w.scope,w.actor,w.battle,w.inbox,w.count,out int notice))return;
                Volatile.Write(ref w.deliveredId,notice);
            }
            catch (Exception) { CaptureDiagnostics.Unavailable(); /* Do not bind an unconfirmed notification. */ }
        }

        internal void Finish(object instance,object order)
        {
            try
            {
                if (!ReferenceEquals(engagement,instance) || !Actor(instance,order,out var own) ||
                    !ReferenceEquals(own,ownGroup) || !ReferenceEquals(inbox,SandboxAccess.GetEmpireNotificationsList(actor)) ||
                    count>0 && (inbox.Count<count || tail==null || !ReferenceEquals(tail,inbox[count-1])) ||
                    Volatile.Read(ref deliveries)!=1 || Volatile.Read(ref deliveredId)<0 ||
                    !BattleVerdictNotice.DeliveredLoss(scope,actor,battle,inbox,count,out int notice) ||
                    notice!=Volatile.Read(ref deliveredId))return;
                // Only after the actor's exact loss notification has been
                // delivered. Never inspect the other group's result.
                var result=Read(own,"Result")?.ToString();
                var victory=Read(instance,"VictoryType")?.ToString();
                var phase=Read(instance,"BattleState")?.ToString();
                if (result!="Defeat" || victory!="Surrender" || phase!="Finished" ||
                    !Equals(Read(instance,"IsFinished"),true) || !(Frame() is int frame) || frame<entry || !Alive())return;
                observed=new ExperimentSiege
                {
                    PreparationId=id,GameId=scope.GameId,LoadId=scope.LoadId,Turn=turn,EmpireIndex=actor,
                    ActionId=action,OrderType=orderName,BattleGuid=battle,NotificationId=notice,
                    EntryFrame=entry,FinishFrame=frame,OwnGroupRole=Read(own,"Role")?.ToString(),
                    OwnResult=result,VictoryType=victory,BattleState=phase
                };
            }
            catch (Exception) { CaptureDiagnostics.Unavailable(); /* No receipt on incomplete evidence. */ }
        }

        internal void Publish(GameActionBatchResponse response)
        {
            try
            {
                var row=observed;
                if (row==null || !Thread.CurrentThread.IsThreadPoolThread || MainThreadWork.IsInsideDispatchedWork ||
                    !ReferenceEquals(request,this) || !Alive() || Volatile.Read(ref registrations)!=1 ||
                    Volatile.Read(ref calls)!=1 || Volatile.Read(ref deliveries)!=1 ||
                    response?.Results?.Count!=1 || response.EmpireIndex!=actor ||
                    response.Turn!=turn || response.TotalCommands!=1 || response.SucceededCount!=1 || response.FailedCount!=0 ||
                    !LlmTurnBarrierController.HeldSiegeSeat(scope,actor,turn) ||
                    ScenarioPreparation.HeldSiegeTrial(scope,actor,turn)!=id || File.Exists(HandoffFiles.ClaimPath(id)))return;
                var ticket=response.Results[0];
                if (ticket?.ActionId!=action || ticket.ActionType!="manage_siege" || !ticket.Succeeded ||
                    ticket.OrderType!=orderName || ticket.IsTimeout || ticket.OrderResponse!="Valid" ||
                    ticket.PostOrderResponse!="Valid" || ticket.PostOrderResponseValue!=(byte)PostOrderResponse.Valid || !OwnOrder(posted))return;
                SiegeExperimentFiles.Publish(id,key,JsonConvert.SerializeObject(row));
            }
            catch (Exception) { CaptureDiagnostics.Unavailable(); /* An archival failure cannot modify an accepted ticket. */ }
        }

        public void Dispose()
        {
            request=null;
            Interlocked.CompareExchange(ref current,null,this);
        }
    }
}
