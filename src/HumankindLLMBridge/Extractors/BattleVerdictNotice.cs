using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Threading;
using Amplitude.Mercury.Interop;
using Amplitude.Mercury.Simulation;
using HarmonyLib;
using HumankindArena.Contracts;

namespace HumankindLLMBridge
{
    // BattleWon/Lost has no battle ID. The engine emits each participant's own
    // notification inside BattleTerminated_Raised. Attach provenance to that very
    // wrapper. No site inference, global notification search, or cross-seat join.
    [HarmonyPatch("Amplitude.Mercury.Simulation.DiplomaticMoralInfluence_BattleTerminated, Amplitude.Mercury.Firstpass",
        "BattleTerminated_Raised")]
    internal static partial class BattleVerdictNotice
    {
        private sealed class Delivery
        {
            internal MatchSnapshotLifetime Scope;
            internal int Seat,Peer,Id,Ambiguous;
            internal ulong Battle;
        }
        private sealed class Inbox
        {
            internal int Seat,Peer,Count;
            internal IList List;
            internal Notification Tail;
        }
        private sealed class Pending
        {
            internal MatchSnapshotLifetime Scope;
            internal ulong Battle;
            internal Inbox Attacker,Defender;
        }
        private static readonly object TableLock = new object();
        private static readonly ConditionalWeakTable<Notification,Delivery> Delivered=
            new ConditionalWeakTable<Notification,Delivery>();

        private static object Value(object o,string name) =>
            o==null ? null : AccessTools.Field(o.GetType(),name)?.GetValue(o);

        private static ulong Identity(object e) =>
            Value(Value(e,"Battle"),"GUID") is SimulationEntityGUID guid ? (ulong)guid : 0;

        private static Inbox Begin(int seat,int other)
        {
            object actor=SandboxAccess.TryGetSimMajorEmpire(seat);
            if (!(Value(actor,"Index") is int i) || seat!=i)return null;
            var list=SandboxAccess.GetEmpireNotificationsList(seat);
            if (list==null || !ReferenceEquals(list,Value(Value(actor,"DepartmentOfCommunication"),"Notifications")))return null;
            int count=list.Count;
            return new Inbox{Seat=seat,Peer=other,List=list,Count=count,
                Tail=count==0 ? null : list[count-1] as Notification};
        }

        private static void Prefix(object __1,out Pending __state)
        {
            __state=null;
            try
            {
                var scope=SnapshotSyncHook.ObservedBattleScope;
                if (scope==null || !scope.Matches(SandboxAccess.GameId) ||
                    !(Value(__1,"AttackerLeaderEmpireIndex") is int a) ||
                    !(Value(__1,"DefenderLeaderEmpireIndex") is int d) || a<0 || d<0 || a==d)return;
                ulong battle=Identity(__1);
                if (battle!=0)__state=new Pending{Scope=scope,Battle=battle,Attacker=Begin(a,d),Defender=Begin(d,a)};
            }
            catch (Exception) { __state=null; }
        }

        private static void Finish(Pending source,Inbox own)
        {
            if (own==null || !ReferenceEquals(own.List,SandboxAccess.GetEmpireNotificationsList(own.Seat)) ||
                own.List.Count!=own.Count+1 || own.Count>0 && (own.Tail==null ||
                !ReferenceEquals(own.Tail,own.List[own.Count-1])) ||
                !(own.List[own.Count] is Notification n) || n.NotificationId<0)return;
            var field=n.GetType().GetField("Data",BindingFlags.Instance|BindingFlags.Public);
            object raw=field?.GetValue(n);
            if (!(raw is BattleWonNotificationData won && won.OtherEmpireIndex==own.Peer ||
                  raw is BattleLostNotificationData lost && lost.OtherEmpireIndex==own.Peer))return;
            var delivery=new Delivery{Scope=source.Scope,Battle=source.Battle,Id=n.NotificationId,
                Seat=own.Seat,Peer=own.Peer};
            Delivery seen;
            lock (TableLock) seen=Delivered.GetValue(n,_=>delivery);
            if (!ReferenceEquals(seen,delivery))Interlocked.Exchange(ref seen.Ambiguous,1);
        }

        private static void Postfix(object __1,Pending __state)
        {
            try
            {
                if (__state==null || __state.Scope!=SnapshotSyncHook.ObservedBattleScope ||
                    !__state.Scope.Matches(SandboxAccess.GameId) || Identity(__1)!=__state.Battle)return;
                Finish(__state,__state.Attacker);
                Finish(__state,__state.Defender);
                OperatorSiegeWitness.OnDelivered(__1,__state.Battle);
            }
            catch (Exception) { CaptureDiagnostics.Unavailable(); /* Missing evidence must not affect the simulation. */ }
        }

        internal static void Bind(TurnMetaAndVictoryState meta,string captureKey,IList own,List<TurnNotificationDto> rows)
        {
            var scope=SnapshotSyncHook.ObservedBattleScope;
            // TryComplete only stamps the public LoadId after all seats are extracted.
            // Use the private capture key read by this extractor to reject cross-load events.
            if (scope==null || !scope.Matches(meta.GameId) || scope.CacheKey!=captureKey ||
                !string.IsNullOrEmpty(meta.LoadId) && scope.LoadId!=meta.LoadId ||
                own==null || rows==null || own.Count!=rows.Count)return;
            var links=new List<BattleNoticeBinding.Evidence>();
            for (int i=0;i<rows.Count;i++)
            {
                if (!(own[i] is Notification n) || n.NotificationId!=rows[i].NotificationId)return;
                Delivery link;
                bool found;
                lock (TableLock) found=Delivered.TryGetValue(n,out link);
                if (!found || Volatile.Read(ref link.Ambiguous)!=0 ||
                    link.Scope!=scope || link.Seat!=meta.EmpireIndex || link.Id!=n.NotificationId)continue;
                links.Add(new BattleNoticeBinding.Evidence(link.Seat,link.Peer,link.Id,link.Battle));
            }
            if (scope==SnapshotSyncHook.ObservedBattleScope && own.Count==rows.Count)
                BattleNoticeBinding.Attach(meta,rows,links);
        }

        internal static bool TryGetDeliveredBattle(MatchSnapshotLifetime scope,int seat,Notification notice,out ulong battleGuid)
        {
            battleGuid=0;
            if (scope==null || notice==null || notice.NotificationId<0)return false;
            Delivery link;
            bool found;
            lock (TableLock) found=Delivered.TryGetValue(notice,out link);
            if (!found || Volatile.Read(ref link.Ambiguous)!=0)return false;
            if (link.Scope!=scope || link.Seat!=seat || link.Id!=notice.NotificationId || link.Battle==0)return false;
            battleGuid=link.Battle;
            return true;
        }
    }
}
