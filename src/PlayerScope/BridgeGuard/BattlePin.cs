#nullable disable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using HumankindArena.Contracts;

namespace HumankindArena.PlayerScope
{
    // A result pin belongs to the recipient's notification list. It is unrelated
    // to voting for a battle resolution or acknowledging an active combat round.
    public static class BattlePin
    {
        public const string Action="ack_battle_aftermath";
        public const int StatusNone=0;
        public const int StatusRead=1;
        public const int StatusDismissed=2;
        public const int FlagObsolete=1;
        public const int FlagDeletionLock=8;
        public const int FlagUsedToBeDeletionLocked=16;

        public static bool ShouldRetainNotification(
            int notificationId,
            int notificationStatus,
            int notificationFlags,
            int? readyWatermark,
            bool isUnackedOwnBattleAftermath,
            bool isMatchingUnackedBattleVerdict)
        {
            if(notificationId<0 || notificationStatus==StatusDismissed)return false;
            if((notificationFlags & (FlagObsolete | FlagDeletionLock | FlagUsedToBeDeletionLocked))!=0)return false;
            if(readyWatermark.HasValue && notificationId>=readyWatermark.Value)return true;
            if(isUnackedOwnBattleAftermath && (notificationStatus==StatusNone || notificationStatus==StatusRead))return true;
            return isMatchingUnackedBattleVerdict;
        }

        public static List<TurnNotificationDto> Active(EmpireCompleteHumanView v)
        {
            var result=new List<TurnNotificationDto>();
            var acks=v?.Military?.ReportAcknowledgements;
            if(acks==null || acks.Count==0 || !Ready(v.EventsAndNotifications))return result;
            var seenReports=new HashSet<string>(StringComparer.Ordinal);
            var seenBattles=new HashSet<ulong>();
            var seenNotifications=new HashSet<int>();
            for(int i=0;i<acks.Count;i++)
            {
                var r=acks[i];
                if(r==null || string.IsNullOrWhiteSpace(r.ReportId) || !Current(v,r))continue;
                if(!seenReports.Add(r.ReportId) || !seenBattles.Add(r.ResultBattleGuid.Value))continue;
                var notice=Find(v,r.ResultBattleGuid.Value);
                if(notice!=null && seenNotifications.Add(notice.NotificationId))result.Add(notice);
            }
            return result;
        }
        public static bool Ready(EventsAndNotificationsState e)
        {
            if(e?.RecentNotifications==null || e.UnreadableNotificationCount!=0 ||
                e.NotificationsTruncated!=false || e.NotificationCount!=e.RecentNotifications.Count)return false;
            var seen=new HashSet<int>();
            foreach(var n in e.RecentNotifications)
                if(n==null || n.NotificationId<0 || !seen.Add(n.NotificationId))return false;
            return true;
        }
        private static string Value(TurnNotificationDto n,string key) =>
            n?.Fields!=null && n.Fields.TryGetValue(key,out string result) ? result : null;
        private static bool TryParseSeat(string raw,out int seat)
        {
            seat=-1;
            return raw!=null && int.TryParse(raw,NumberStyles.None,CultureInfo.InvariantCulture,out seat) &&
                seat.ToString(CultureInfo.InvariantCulture)==raw;
        }

        public static TurnNotificationDto Find(EmpireCompleteHumanView v,ulong battle)
        {
            if(v?.Meta==null || battle==0 || v.Meta.EmpireIndex<0 || v.Meta.Turn<0 ||
                !Version.TryParse(v.Meta.BridgeVersion,out var version) || version<new Version(0,6,20) ||
                !Ready(v.EventsAndNotifications))return null;
            string key=battle.ToString(CultureInfo.InvariantCulture);
            var rows=v.EventsAndNotifications.RecentNotifications.Where(n=>n.DataType=="BattleAftermathNotificationData" &&
                Value(n,"BattleGUID")==key).Take(2).ToArray();
            if(rows.Length!=1)return null;
            var row=rows[0];
            if(row.ViewerEmpireIndex!=v.Meta.EmpireIndex || row.ObservedAtTurn!=v.Meta.Turn ||
                row.Category!="BattleAftermath" || string.IsNullOrWhiteSpace(row.Flags) ||
                row.Flags.IndexOf("Obsolete",StringComparison.Ordinal)>=0)return null;
            int viewer=v.Meta.EmpireIndex;
            string attRaw=Value(row,"AttackerEmpireIndex"), defRaw=Value(row,"DefenderEmpireIndex");
            int att=-1, def=-1;
            bool hasAtt=attRaw!=null, hasDef=defRaw!=null;
            if((hasAtt && !TryParseSeat(attRaw,out att)) || (hasDef && !TryParseSeat(defRaw,out def)))return null;
            if(hasAtt && hasDef && att==def)return null;
            bool a=hasAtt && att==viewer, d=hasDef && def==viewer;
            string role=Value(row,"OwnGroupRole");
            if(a!=d)
            {
                string side=a?"Attacker":"Defender";
                string other=a?"Defender":"Attacker";
                return (role==null || role==side) &&
                    !string.IsNullOrWhiteSpace(Value(row,side+"Result")) &&
                    string.IsNullOrWhiteSpace(Value(row,other+"Result")) ? row:null;
            }
            if(a || d || (role!="Attacker" && role!="Defender"))return null;
            string otherSide=role=="Attacker"?"Defender":"Attacker";
            return !string.IsNullOrWhiteSpace(Value(row,role+"Result")) &&
                string.IsNullOrWhiteSpace(Value(row,otherSide+"Result")) ? row:null;
        }
        public static bool Current(EmpireCompleteHumanView v,PendingReportAck r)
        {
            if(r?.Action!=Action || r.TileIndex.HasValue || !r.ResultBattleGuid.HasValue ||
                r.Viewer!=v?.Meta?.EmpireIndex || r.Turn!=v.Meta.Turn || r.OwnParticipationVerified!=true ||
                (r.Phase!="Read" && r.Phase!="None"))return false;
            var notice=Find(v,r.ResultBattleGuid.Value);
            return notice!=null && notice.Status==r.Phase;
        }
        public static bool Dismissed(EmpireCompleteHumanView before,EmpireCompleteHumanView after,string key)
        {
            if(before?.Military?.ReportAcknowledgements==null || after?.Military?.ReportAcknowledgements==null ||
                string.IsNullOrWhiteSpace(key) || string.IsNullOrWhiteSpace(before.Meta?.GameId) ||
                string.IsNullOrWhiteSpace(before.Meta.LoadId) || before.Meta.GameId!=after.Meta?.GameId ||
                before.Meta.LoadId!=after.Meta.LoadId || before.Meta.Turn!=after.Meta.Turn ||
                before.Meta.EmpireIndex!=after.Meta.EmpireIndex || after.Meta.SandboxFrame<=before.Meta.SandboxFrame)return false;
            var rows=before.Military.ReportAcknowledgements.Where(r=>r?.ReportId==key).Take(2).ToList();
            if(rows.Count!=1 || !Current(before,rows[0]))return false;
            var battle=rows[0].ResultBattleGuid.Value;
            if(before.Military.ReportAcknowledgements.Count(r=>r?.ResultBattleGuid==battle)!=1 ||
                after.Military.ReportAcknowledgements.Any(r=>r==null || r.ReportId==key || r.ResultBattleGuid==battle))return false;
            var a=Find(before,battle);var b=Find(after,battle);
            return a!=null && b!=null && b.NotificationId==a.NotificationId && b.Status=="Dismissed" &&
                b.FirstSeenTurn==a.FirstSeenTurn && b.IsNewThisTurn==a.IsNewThisTurn &&
                !b.Flags.Split(new[]{'|',',',' '},StringSplitOptions.RemoveEmptyEntries).Contains("DeletionLock") &&
                Value(a,"AttackerEmpireIndex")==Value(b,"AttackerEmpireIndex") &&
                Value(a,"DefenderEmpireIndex")==Value(b,"DefenderEmpireIndex") &&
                Value(a,"OwnGroupRole")==Value(b,"OwnGroupRole") &&
                Value(a,"AttackerResult")==Value(b,"AttackerResult") && Value(a,"DefenderResult")==Value(b,"DefenderResult");
        }
    }
}
