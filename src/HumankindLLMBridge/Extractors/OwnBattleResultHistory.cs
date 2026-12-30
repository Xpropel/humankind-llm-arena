using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using Amplitude.Mercury.Interop;
using Amplitude.Mercury.Sandbox;
using HarmonyLib;
using HumankindArena.Contracts;

namespace HumankindLLMBridge
{
    // DepartmentOfCommunication.Notify only sets DeletionLock for a ready living human.
    // A non-human participant's notification is normally gone before the first next-turn
    // capture. Observe that seat's own delivered list, immediately before native removal.
    [HarmonyPatch("Amplitude.Mercury.Simulation.DepartmentOfCommunication, Amplitude.Mercury.Firstpass",
        "TurnEnd_ClearNotifications")]
    internal static class OwnBattleResultHistory
    {
        private static readonly object TableLock = new object();
        private static readonly ConditionalWeakTable<MatchSnapshotLifetime,BattleResultHistory> Histories =
            new ConditionalWeakTable<MatchSnapshotLifetime,BattleResultHistory>();
        private static readonly FieldInfo SandboxInstance=AccessTools.Field(typeof(SandboxManager),"Sandbox");
        private static readonly Type SandboxType=AccessTools.TypeByName("Amplitude.Mercury.Sandbox.Sandbox");
        private static readonly FieldInfo Frame=AccessTools.Field(SandboxType,"Frame");
        private static readonly PropertyInfo Turn=AccessTools.Property(SandboxType,"Turn");

        private static void Prefix(object __instance)
        {
            try
            {
                // No engine mutex, bridge refresh lock, remote requests or simulation changes here.
                var scope=SnapshotSyncHook.ObservedBattleScope;
                if (__instance==null || scope==null || !scope.Matches(SandboxAccess.GameId))return;
                object actor=AccessTools.Field(__instance.GetType(),"Empire")?.GetValue(__instance);
                if (actor==null || !(AccessTools.Field(actor.GetType(),"Index")?.GetValue(actor) is int seat) ||
                    !ReferenceEquals(actor,SandboxAccess.TryGetSimMajorEmpire(seat)) ||
                    !ReferenceEquals(__instance,AccessTools.Field(actor.GetType(),"DepartmentOfCommunication")?.GetValue(actor)))return;
                var list=SandboxAccess.GetEmpireNotificationsList(seat);
                if (list==null || !ReferenceEquals(list,AccessTools.Field(__instance.GetType(),"Notifications")?.GetValue(__instance)) ||
                    !(Frame?.GetValue(null) is int frame) || !(Turn?.GetValue(SandboxInstance?.GetValue(null),null) is int turn))return;
                var rows=new List<RetainedBattleResult>();
                int count=list.Count;
                for (int i=0;i<count;i++)
                {
                    if (!(list[i] is Notification n) || n.NotificationId<0 ||
                        (n.NotificationFlags & NotificationFlags.DeletionLock)!=0)continue;
                    var field=n.GetType().GetField("Data",BindingFlags.Instance|BindingFlags.Public);
                    if (field?.FieldType!=typeof(BattleAftermathNotificationData) ||
                        !(field.GetValue(n) is BattleAftermathNotificationData received))continue;
                    try
                    {
                        var row=Project(scope,seat,n.NotificationId,turn,frame,received.BattleAftermathInfo);
                        if (row!=null)rows.Add(row);
                    }
                    catch (Exception) { CaptureDiagnostics.Unavailable(); /* An incomplete notice cannot establish this seat's result. */ }
                }
                if (count!=list.Count || scope!=SnapshotSyncHook.ObservedBattleScope || !scope.Matches(SandboxAccess.GameId) ||
                    !ReferenceEquals(actor,SandboxAccess.TryGetSimMajorEmpire(seat)) ||
                    !ReferenceEquals(list,SandboxAccess.GetEmpireNotificationsList(seat)))return;
                BattleResultHistory history;
                lock (TableLock) history=Histories.GetOrCreateValue(scope);
                history.Observe(scope.GameId,scope.LoadId,seat,turn,frame,rows);
            }
            catch (Exception) { CaptureDiagnostics.Unavailable(); /* The unmodified game must always finish its cleanup pass. */ }
        }

        private static RetainedBattleResult Project(MatchSnapshotLifetime scope,int seat,int id,int turn,int frame,
            BattleAftermathInfo info)
        {
            var a=info.Attacker;
            var d=info.Defender;
            if ((ulong)info.BattleGUID==0 || a.LeaderEmpireIndex==d.LeaderEmpireIndex ||
                a.BattleContenderAftermathInfos==null || d.BattleContenderAftermathInfos==null ||
                !info.IsContender(seat))return null;
            bool attacking=a.LeaderEmpireIndex==seat || a.ThirdPartyReinforcementEmpireIndexes?.Contains(seat)==true;
            bool defending=d.LeaderEmpireIndex==seat || d.ThirdPartyReinforcementEmpireIndexes?.Contains(seat)==true;
            if (attacking==defending)return null;
            var group=attacking?a:d;
            var other=attacking?d:a;
            if (group.Role!=(attacking?BattleGroupRoleType.Attacker:BattleGroupRoleType.Defender) ||
                group.BattleContenderAftermathInfos.Count(c=>c.EmpireIndex==seat)!=1 ||
                other.BattleContenderAftermathInfos.Any(c=>c.EmpireIndex==seat) ||

                !Enum.IsDefined(group.BattleResult.GetType(),group.BattleResult) ||
                !Enum.IsDefined(info.VictoryType.GetType(),info.VictoryType))return null;
            int slot=group.IndexOfContender(seat);
            if (slot<0 || slot>=group.BattleContenderAftermathInfos.Length)return null;
            var owner=group.BattleContenderAftermathInfos[slot];
            if (owner.EmpireIndex!=seat || owner.Role!=group.Role)return null;
            return new RetainedBattleResult
            {
                GameId=scope.GameId,LoadId=scope.LoadId,ViewerEmpireIndex=seat,NotificationId=id,
                ObservedAtTurn=turn,ObservedAtFrame=frame,BattleGuid=info.BattleGUID,OwnGroupRole=owner.Role.ToString(),
                GroupResult=group.BattleResult.ToString(),VictoryType=info.VictoryType.ToString(),
                NumberOfRounds=info.NumberOfRounds,WasSiege=info.WasSiege,WasAmbush=info.WasAmbush,
                NumberOfOwnUnits=owner.NumberOfUnits,OwnUnits=ReadOwnUnits(owner)
            };
        }

        private static List<OwnBattleUnitResult> ReadOwnUnits(BattleContenderAftermathInfo owner)
        {
            // This version fills the group casualty count, but not the contender casualty
            // count. A partner's units must never be mixed into a seat's individual totals.
            var parties=owner.ParticipantAftermathInfos;
            if (parties==null || owner.ParticipantAftermathInfosCount<0 || owner.ParticipantAftermathInfosCount>parties.Length)
                return null;
            var result=new List<OwnBattleUnitResult>();
            var seen=new HashSet<ulong>();
            for (int i=0;i<owner.ParticipantAftermathInfosCount;i++)
            {
                var party=parties[i];
                if (party.EmpireIndex!=owner.EmpireIndex || party.BattleUnitAftermathInfos==null)return null;
                foreach (var u in party.BattleUnitAftermathInfos)
                {
                    if (u.EmpireIndex!=owner.EmpireIndex || (ulong)u.UnitGUID==0 || !seen.Add(u.UnitGUID) ||
                        !NativeValue.Present(u.HealthRatioAfter))return null;
                    result.Add(new OwnBattleUnitResult {EmpireIndex=u.EmpireIndex,UnitGuid=u.UnitGUID,
                        HealthRatioBefore=NativeValue.Exact(u.HealthRatioBefore),HealthRatioAfter=NativeValue.Exact(u.HealthRatioAfter),
                        IsDead=u.IsDead});
                }
            }
            return result.Count==owner.NumberOfUnits?result:null;
        }

        internal static void Attach(EmpireCompleteHumanView view)
        {
            var scope=SnapshotSyncHook.ObservedBattleScope;
            if (scope==null || !scope.Matches(view.Meta.GameId))return;
            BattleResultHistory history;
            bool found;
            lock (TableLock) found=Histories.TryGetValue(scope,out history);
            if (!found)return;
            var rows=history.Read(view.Meta,scope.LoadId);
            if (scope!=SnapshotSyncHook.ObservedBattleScope)return;
            view.Military.RetainedBattleResults.AddRange(rows.Where(r=>
                !view.Military.ActiveBattles.Any(b=>b?.BattleGuid==r.BattleGuid)));
        }
    }
}
