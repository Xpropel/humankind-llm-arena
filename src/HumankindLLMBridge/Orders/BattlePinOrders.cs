using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using Amplitude.Mercury.Interop;
using HarmonyLib;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;
using AISnapshots=Amplitude.Mercury.Interop.AI.Snapshots;

namespace HumankindLLMBridge
{
    internal static partial class SandboxAccess
    {
        internal sealed class PinSelection
        {
            internal PendingReportAck Screen;
            internal Notification Notice;
            internal int NotificationId;
        }

        private static bool IsOwnContenderAftermath(BattleAftermathInfo result,int seat)
        {
            var a=result.Attacker;
            var d=result.Defender;
            if ((ulong)result.BattleGUID==0 || a.LeaderEmpireIndex==d.LeaderEmpireIndex ||
                a.BattleContenderAftermathInfos==null || d.BattleContenderAftermathInfos==null ||
                !result.IsContender(seat))return false;
            bool atk=a.LeaderEmpireIndex==seat || a.ThirdPartyReinforcementEmpireIndexes?.Contains(seat)==true;
            bool def=d.LeaderEmpireIndex==seat || d.ThirdPartyReinforcementEmpireIndexes?.Contains(seat)==true;
            if (atk==def)return false;
            var group=atk?a:d;
            var other=atk?d:a;
            BattleGroupRoleType expectedRole=atk?BattleGroupRoleType.Attacker:BattleGroupRoleType.Defender;
            if (group.Role!=expectedRole ||
                group.BattleContenderAftermathInfos.Count(c=>c.EmpireIndex==seat)!=1 ||
                other.BattleContenderAftermathInfos.Any(c=>c.EmpireIndex==seat))return false;
            int slot=group.IndexOfContender(seat);
            if (slot<0 || slot>=group.BattleContenderAftermathInfos.Length)return false;
            var owner=group.BattleContenderAftermathInfos[slot];
            return owner.EmpireIndex==seat && owner.Role==group.Role;
        }

        // NotificationBannerSnapshot.Synchronize clones the selected department's list.
        // Use the same list for the requested seat without reading the desktop wrapper.
        internal static List<PinSelection> BattlePins(int seat,int turn,IList source=null)
        {
            var rows=new List<PinSelection>();
            var scope=SnapshotSyncHook.CacheKey;
            if(seat<0 || turn<0 || string.IsNullOrEmpty(scope) || AISnapshots.Game?.Turn!=turn)return rows;
            var actor=TryGetSimMajorEmpire(seat);
            if(actor==null || !(AccessTools.Field(actor.GetType(),"Index")?.GetValue(actor) is int owner) || owner!=seat)return rows;
            var department=AccessTools.Field(actor.GetType(),"DepartmentOfCommunication")?.GetValue(actor);
            var list=GetEmpireNotificationsList(seat);
            if(department==null || list==null || source!=null && !ReferenceEquals(source,list) ||
                !ReferenceEquals(list,AccessTools.Field(department.GetType(),"Notifications")?.GetValue(department)))return rows;

            int count=list.Count;
            var ids=new HashSet<int>();
            var battles=new HashSet<ulong>();
            for(int i=0;i<count;i++)
            {
                if(!(list[i] is Notification n) || n.NotificationId<0 || !ids.Add(n.NotificationId))
                    return new List<PinSelection>();
                if(!(n is Notification<BattleAftermathNotificationData> item))continue;
                var result=item.Data.BattleAftermathInfo;
                ulong battle=result.BattleGUID;
                if(battle==0)continue;
                // IndexOfBattleAftermath uses the first GUID match. A duplicate
                // cannot be bound safely to the notification the player selected.
                if(!battles.Add(battle))return new List<PinSelection>();
                if(n.NotificationStatus!=NotificationStatus.None && n.NotificationStatus!=NotificationStatus.Read ||
                    (n.NotificationFlags & NotificationFlags.Obsolete)!=0 ||
                    !IsOwnContenderAftermath(result,seat))continue;
                string phase=n.NotificationStatus.ToString();
                string material=FormattableString.Invariant($"{scope}|{turn}|{seat}|{BattlePin.Action}|{n.NotificationId}|{battle}|{phase}");
                string token;
                using (var hash=new HMACSHA256(ReportKey))
                    token=BitConverter.ToString(hash.ComputeHash(Encoding.UTF8.GetBytes(material))).Replace("-","");
                rows.Add(new PinSelection{Notice=n,NotificationId=n.NotificationId,Screen=new PendingReportAck{
                    Viewer=seat,Turn=turn,ResultBattleGuid=battle,Phase=phase,ReportId=token,
                    OwnParticipationVerified=true,Action=BattlePin.Action}});
            }
            if(list.Count!=count || scope!=SnapshotSyncHook.CacheKey || AISnapshots.Game?.Turn!=turn ||
                !ReferenceEquals(actor,TryGetSimMajorEmpire(seat)) || !ReferenceEquals(list,GetEmpireNotificationsList(seat)))
                rows.Clear();
            return rows;
        }

        internal static void PublishBattlePins(EmpireCompleteHumanView v,IList input)
        {
            if(v?.Meta==null || v.Military?.ReportAcknowledgements==null ||
                !BattlePin.Ready(v.EventsAndNotifications) || input==null)return;
            var ready=new List<PendingReportAck>();
            foreach(var item in BattlePins(v.Meta.EmpireIndex,v.Meta.Turn,input))
            {
                var row=item.Screen;
                var notice=BattlePin.Find(v,row.ResultBattleGuid.Value);
                if(notice==null || notice.NotificationId!=item.NotificationId || !BattlePin.Current(v,row))continue;
                ready.Add(row);
            }
            v.Military.ReportAcknowledgements.AddRange(ready);
        }
    }

    internal static partial class OrderExecutor
    {
        // Both mouse buttons on a battle result pin use this exact status
        // transition. This action never touches generic notices or combat orders.
        private static GameActionResultDto DismissBattlePin(int seat,int turn,string id,string type,
            Dictionary<string,string> parameters)
        {
            StrictInput.Only(parameters,"reportId");
            string token=RequireString(parameters,"reportId");
            SandboxAccess.PinSelection Resolve()
            {
                var matches=SandboxAccess.BattlePins(seat,turn).Where(x=>x.Screen.ReportId==token).Take(2).ToArray();
                return matches.Length==1?matches[0]:null;
            }
            SandboxAccess.PinSelection selected=null;
            if(!MainThreadWork.TryRun(()=>selected=Resolve(),DefaultOrderTimeoutMs,out _) || selected==null)
                return Fail(id,type,"Select one current battle result pin from your military reports.");
            bool StillSelected()
            {
                var now=Resolve();
                return now!=null && ReferenceEquals(now.Notice,selected.Notice) &&
                    now.NotificationId==selected.NotificationId &&
                    now.Screen.ResultBattleGuid==selected.Screen.ResultBattleGuid && now.Screen.Phase==selected.Screen.Phase;
            }
            return PostAndWaitOrder(seat,id,type,new OrderChangeNotificationStatus{
                NotificationId=selected.NotificationId,NewStatus=NotificationStatus.Dismissed
            },stillCurrent:StillSelected);
        }
    }
}
