#nullable disable
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using HumankindArena.Contracts;

namespace HumankindArena.PlayerScope
{
    // Only pairs already delivered to one viewer for the same native event can
    // be connected. Unknown fields and duplicate evidence are deliberately skipped.
    public static class BattleNoticeBinding
    {
        public sealed class Evidence
        {
            public readonly int Seat,Peer,Notice;
            public readonly ulong Battle;
            public Evidence(int seat,int peer,int id,ulong battle)
            { Seat=seat;Peer=peer;Notice=id;Battle=battle; }
        }

        private static string Text(TurnNotificationDto n,string key) =>
            n?.Fields!=null && n.Fields.TryGetValue(key,out var x) ? x : null;

        public static bool SameDelivery(TurnNotificationDto notice,TurnNotificationDto result,int me,int peer)
        {
            if (me<0 || peer<0 || me==peer || notice==null || result==null ||
                notice.ViewerEmpireIndex!=me || result.ViewerEmpireIndex!=me || notice.NotificationId<0 ||
                notice.NotificationId>=result.NotificationId || notice.FirstSeenTurn<0 ||
                notice.FirstSeenTurn!=result.FirstSeenTurn || notice.IsNewThisTurn!=result.IsNewThisTurn ||
                notice.ObservedAtTurn==null || result.ObservedAtTurn!=notice.ObservedAtTurn ||
                result.Category!="BattleAftermath" || result.DataType!="BattleAftermathNotificationData" ||
                (notice.Category!="BattleWon" && notice.Category!="BattleLost") || notice.DataType!=notice.Category+"NotificationData")
                return false;
            string own=me.ToString(CultureInfo.InvariantCulture), other=peer.ToString(CultureInfo.InvariantCulture);
            string a=Text(result,"AttackerEmpireIndex"),d=Text(result,"DefenderEmpireIndex");
            bool Flag(string label,string original)
            {
                string state=Text(notice,label);
                return (state=="True" || state=="False") && Text(result,original)==state;
            }
            return (a==own && d==other || a==other && d==own) &&
                Text(notice,"OtherEmpireIndex")==other && Flag("IsAmbush","WasAmbush") && Flag("IsSiege","WasSiege");
        }

        public static bool Consistent(TurnMetaAndVictoryState meta,List<TurnNotificationDto> rows)
        {
            if (rows==null)return true;
            var seen=new HashSet<int>();
            foreach (var row in rows)
            {
                if (row?.ParticipantVerdictNotificationId is int id)
                {
                    if (!seen.Add(id) || meta==null || row.ObservedAtTurn!=meta.Turn ||
                        !ulong.TryParse(Text(row,"BattleGUID"),NumberStyles.None,CultureInfo.InvariantCulture,out ulong battle) ||
                        battle==0 || rows.Count(m=>m?.NotificationId==row.NotificationId)!=1 ||
                        rows.Count(m=>m?.DataType=="BattleAftermathNotificationData" &&
                            Text(m,"BattleGUID")==Text(row,"BattleGUID"))!=1)return false;
                    var banners=rows.Where(n=>n?.NotificationId==id).Take(2).ToArray();
                    if (banners.Length!=1 || !int.TryParse(Text(banners[0],"OtherEmpireIndex"),
                        NumberStyles.None,CultureInfo.InvariantCulture,out int peer) ||
                        !SameDelivery(banners[0],row,meta.EmpireIndex,peer))return false;
                }
            }
            return true;
        }

        public static void Attach(TurnMetaAndVictoryState meta,List<TurnNotificationDto> rows,List<Evidence> links)
        {
            if (meta==null || rows==null || links==null || links.Count==0 ||
                rows.Any(r=>r==null || r.ObservedAtTurn!=meta.Turn || r.ViewerEmpireIndex!=meta.EmpireIndex))return;
            foreach (var link in links)
            {
                if (link==null || link.Seat!=meta.EmpireIndex || link.Battle==0 || link.Notice<0 ||
                    links.Count(x=>x!=null && (x.Battle==link.Battle || x.Notice==link.Notice))!=1)continue;
                string id=link.Battle.ToString(CultureInfo.InvariantCulture);
                var notes=rows.Where(r=>r.NotificationId==link.Notice).Take(2).ToArray();
                var details=rows.Where(r=>r.DataType=="BattleAftermathNotificationData" &&
                    Text(r,"BattleGUID")==id).Take(2).ToArray();
                if (notes.Length!=1 || details.Length!=1 || details[0].ParticipantVerdictNotificationId.HasValue ||
                    rows.Count(r=>r.NotificationId==details[0].NotificationId)!=1 ||
                    !SameDelivery(notes[0],details[0],link.Seat,link.Peer))continue;
                details[0].ParticipantVerdictNotificationId=link.Notice;
            }
        }
    }
}
