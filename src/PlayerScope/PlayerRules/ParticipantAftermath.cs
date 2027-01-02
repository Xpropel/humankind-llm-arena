#nullable disable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using HumankindArena.Contracts;

namespace HumankindArena.PlayerScope
{
    // A player may receive the native result after the corresponding active battle has
    // already closed. Never search another seat or echo a raw notification payload.
    public sealed class ParticipantAftermath
    {
        public ulong Id {get;private set;}
        public int? Attacker {get;private set;}
        public int? Defender {get;private set;}
        public string OwnGroupRole {get;private set;}
        public bool IsThirdParty {get;private set;}
        public int FirstSeen {get;private set;}
        public bool IsNewThisTurn {get;private set;}
        public bool UsedToBeDeletionLocked {get;private set;}
        public int Notification {get;private set;}
        public string Result {get;private set;}
        public string Resolution {get;private set;}
        public int Rounds {get;private set;}
        public int SideUnits {get;private set;}
        public int? SideLosses {get;private set;}
        public bool Siege {get;private set;}
        public int? VerdictNotice {get;private set;}
        private string Outcome => VerdictNotice.HasValue
            ? $"{Result} (your battle notification #{VerdictNotice})"
            : DescribeUnlinkedOutcome(Result,Resolution);
        private string LossesText => SideLosses.HasValue
            ? SideLosses.Value.ToString(CultureInfo.InvariantCulture)
            : "unknown";
        public string Summary => IsThirdParty
            ? $"Battle {Id} closed | {Outcome}, role={OwnGroupRole} (reinforcement), rounds={Rounds}, siege={Siege}, your losses={LossesText}/{SideUnits}, first observed T{FirstSeen}."
            : $"Battle {Id} closed | {Outcome}, rounds={Rounds}, siege={Siege}, own side losses={LossesText}/{SideUnits}, first observed T{FirstSeen}.";

        public static bool HasFlagToken(string flags, string token)
        {
            if (string.IsNullOrWhiteSpace(flags) || string.IsNullOrEmpty(token)) return false;
            var parts = flags.Split(new[] { '|', ',', ' ' }, StringSplitOptions.RemoveEmptyEntries);
            for (int i = 0; i < parts.Length; i++)
                if (string.Equals(parts[i], token, StringComparison.Ordinal)) return true;
            return false;
        }

        // The native result and the resolution are independent fields. NoContest can be
        // reported by name, but does not by itself establish a winner, loser or draw.
        public static bool HasDirectVerdict(string result,string resolution) =>
            (result=="Victory" || result=="Defeat" || result=="Draw") &&
            (resolution=="Extermination" || resolution=="Attrition" ||
             resolution=="Retreat" || resolution=="Surrender");

        public static string DescribeUnlinkedOutcome(string result,string resolution) =>
            HasDirectVerdict(result,resolution) ? $"{result} ({resolution})" :
            resolution=="NoContest" ? "outcome unconfirmed (native type NoContest)" : "outcome unconfirmed";

        private static ParticipantAftermath Read(TurnNotificationDto n,int me,int turn)
        {
            if (n?.DataType!="BattleAftermathNotificationData" || n.Category!="BattleAftermath" ||
                n.Fields==null || (n.ObservedAtTurn??n.Turn)!=turn || (n.ViewerEmpireIndex.HasValue && n.ViewerEmpireIndex!=me) || n.FirstSeenTurn<0 || n.FirstSeenTurn>turn ||
                n.NotificationId<0 || n.IsNewThisTurn!=(n.FirstSeenTurn==turn)) return null;
            string Text(string key)=>n.Fields.TryGetValue(key,out var text)?text:null;
            bool Number(string key,out int i)=>int.TryParse(Text(key),NumberStyles.None,CultureInfo.InvariantCulture,out i);
            bool ParseSeat(string raw,out int value)
            {
                value=-1;
                return int.TryParse(raw,NumberStyles.None,CultureInfo.InvariantCulture,out value) &&
                    value.ToString(CultureInfo.InvariantCulture)==raw;
            }
            if (!ulong.TryParse(Text("BattleGUID"),NumberStyles.None,CultureInfo.InvariantCulture,out ulong id) || id==0 ||
                !Number("NumberOfRounds",out int rounds) || !bool.TryParse(Text("WasSiege"),out bool siege)) return null;
            string attRaw=Text("AttackerEmpireIndex"), defRaw=Text("DefenderEmpireIndex");
            int? a=null, d=null;
            if (attRaw!=null)
            {
                if (!ParseSeat(attRaw,out int av)) return null;
                a=av;
            }
            if (defRaw!=null)
            {
                if (!ParseSeat(defRaw,out int dv)) return null;
                d=dv;
            }
            if (a.HasValue && d.HasValue && a.Value==d.Value) return null;
            string ownRole=Text("OwnGroupRole");
            bool isLeaderA=a.HasValue && a.Value==me;
            bool isLeaderD=d.HasValue && d.Value==me;
            string side;
            bool thirdParty;
            if (isLeaderA!=isLeaderD)
            {
                side=isLeaderA?"Attacker":"Defender";
                if (ownRole!=null && ownRole!=side) return null;
                if (ownRole==null && (!a.HasValue || !d.HasValue)) return null;
                thirdParty=false;
            }
            else if (!isLeaderA && !isLeaderD)
            {
                if (ownRole!="Attacker" && ownRole!="Defender") return null;
                side=ownRole;
                thirdParty=true;
            }
            else return null;
            string otherSide=side=="Attacker"?"Defender":"Attacker";
            string result=Text(side+"Result"),kind=Text("VictoryType");
            if (!(result=="Victory" || result=="Defeat" || result=="Draw") ||
                !string.IsNullOrWhiteSpace(Text(otherSide+"Result")) ||
                string.IsNullOrWhiteSpace(kind) || kind.Any(c=>!char.IsLetterOrDigit(c) && c!='_') ||
                !Number(side+"Units",out int units)) return null;
            string deadRaw=Text(side+"DeadUnits");
            int? losses=null;
            if (deadRaw!=null)
            {
                if (!int.TryParse(deadRaw,NumberStyles.None,CultureInfo.InvariantCulture,out int parsedLosses) || parsedLosses>units) return null;
                losses=parsedLosses;
            }
            else if (!thirdParty) return null;
            return new ParticipantAftermath {Id=id,Attacker=a,Defender=d,OwnGroupRole=side,IsThirdParty=thirdParty,
                FirstSeen=n.FirstSeenTurn,IsNewThisTurn=n.IsNewThisTurn,
                UsedToBeDeletionLocked=HasFlagToken(n.Flags,"UsedToBeDeletionLocked"),
                Notification=n.NotificationId,Result=HasDirectVerdict(result,kind) ? result : "Unconfirmed",
                Resolution=kind,Rounds=rounds,SideUnits=units,SideLosses=losses,Siege=siege};
        }

        // Some siege sorties send VictoryType=None and Draw to both sides even on capture.
        // Join the actual Won/Lost banner only when the same seat has exactly one such
        // fight and one verdict at its site. The game's banner has no BattleGUID.
        public static void LinkVerdicts(IList<TurnNotificationDto> notes,int me,int turn,
            IReadOnlyDictionary<TurnNotificationDto,(string Position,int Prior)> sites)
        {
            if (notes==null || me<0 || sites==null) return;
            foreach (var entry in sites)
            {
                var note=entry.Key;
                note.ParticipantVerdictNotificationId=null;
                var row=Read(note,me,turn);
                if (row==null || row.IsThirdParty || !row.Attacker.HasValue || !row.Defender.HasValue ||
                    row.Resolution!="None" || string.IsNullOrEmpty(entry.Value.Position) ||
                    !notes.Contains(note) || notes.Count(n=>n?.NotificationId==note.NotificationId)!=1) continue;
                int other=row.Attacker.Value==me ? row.Defender.Value : row.Attacker.Value;
                // Multiple reports at a site, or one with an unknown site, are ambiguous.
                if (sites.Any(p=>p.Key!=note && p.Key.FirstSeenTurn==row.FirstSeen &&
                    (string.IsNullOrEmpty(p.Value.Position) || p.Value.Position==entry.Value.Position) &&
                    (!(Read(p.Key,me,turn) is ParticipantAftermath sibling) || sibling.Siege==row.Siege &&
                     (sibling.IsThirdParty || !sibling.Attacker.HasValue || !sibling.Defender.HasValue ||
                      (sibling.Attacker.Value==me?sibling.Defender.Value:sibling.Attacker.Value)==other)))) continue;
                var banners=notes.Where(n=>Matches(n,note,other) && n.Fields.TryGetValue("BattlePosition",out var pos) &&
                    pos==entry.Value.Position).Take(2).ToList();
                if (banners.Count==1 && banners[0].NotificationId>entry.Value.Prior &&
                    banners[0].NotificationId<note.NotificationId &&
                    notes.Count(n=>n?.NotificationId==banners[0].NotificationId)==1)
                    note.ParticipantVerdictNotificationId=banners[0].NotificationId;
            }
        }

        private static bool Matches(TurnNotificationDto banner,TurnNotificationDto note,int other)
        {
            if (banner?.Fields==null || banner.NotificationId<0 || banner.FirstSeenTurn!=note.FirstSeenTurn ||
                (banner.ObservedAtTurn??banner.Turn)!=(note.ObservedAtTurn??note.Turn) || banner.ViewerEmpireIndex!=note.ViewerEmpireIndex ||
                banner.IsNewThisTurn!=note.IsNewThisTurn ||
                (banner.Category!="BattleWon" && banner.Category!="BattleLost") ||
                banner.DataType!=banner.Category+"NotificationData") return false;
            bool SameFlag(string a,string b)=>note.Fields.TryGetValue(a,out string x) &&
                (x=="True" || x=="False") && banner.Fields.TryGetValue(b,out string y) && x==y;
            return banner.Fields.TryGetValue("OtherEmpireIndex",out var enemy) &&
                enemy==other.ToString(CultureInfo.InvariantCulture) && SameFlag("WasSiege","IsSiege") &&
                SameFlag("WasAmbush","IsAmbush") && banner.Fields.TryGetValue("BattlePosition",out string where) &&
                !string.IsNullOrEmpty(where);
        }

        public static IEnumerable<ParticipantAftermath> Recent(EmpireCompleteHumanView v)
        {
            var notes=v?.EventsAndNotifications?.RecentNotifications;
            if (notes==null || v.Meta==null || v.Meta.EmpireIndex<0 || v.Military?.ActiveBattles==null) yield break;
            var rows=notes.Select(n=>Read(n,v.Meta.EmpireIndex,v.Meta.Turn)).Where(n=>n!=null);
            foreach (var group in rows.GroupBy(r=>r.Id))
            {
                if (group.Count()!=1 || v.Military.ActiveBattles.Any(b=>b?.BattleGuid==group.Key)) continue;
                var row=group.First();
                if (notes.Count(n=>n?.NotificationId==row.Notification)!=1) continue;
                var note=notes.First(n=>n?.NotificationId==row.Notification);
                if (!row.IsThirdParty && row.Attacker.HasValue && row.Defender.HasValue &&
                    row.Resolution=="None" && note.ParticipantVerdictNotificationId is int id && id<row.Notification &&
                    notes.Count(n=>n?.ParticipantVerdictNotificationId==id)==1 && notes.Count(n=>n?.NotificationId==id)==1)
                {
                    var banner=notes.First(n=>n?.NotificationId==id);
                    int other=row.Attacker.Value==v.Meta.EmpireIndex ? row.Defender.Value : row.Attacker.Value;
                    bool direct=Version.TryParse(v.Meta.BridgeVersion,out var version) && version>=new Version(0,6,19);
                    if (direct ? BattleNoticeBinding.SameDelivery(banner,note,v.Meta.EmpireIndex,other) &&
                        BattleNoticeBinding.Consistent(v.Meta,notes) :
                        Matches(banner,note,other) && notes.Count(n=>Matches(n,note,other) &&
                        n.Fields["BattlePosition"]==banner.Fields["BattlePosition"])==1)
                    {
                        row.VerdictNotice=id;
                        row.Result=banner.Category=="BattleWon" ? "Victory" : "Defeat";
                    }
                }
                yield return row;
            }
        }

        public static ParticipantAftermath DirectResult(EmpireCompleteHumanView before,EmpireCompleteHumanView after,
            GameActionResultDto ticket,int opponent)
        {
            string token=ticket?.EngagementReceipt;
            if (ticket==null || !ticket.Succeeded || ticket.IsTimeout || (ticket.OrderType!="OrderCreateBattle" && ticket.OrderType!="OrderGoToAndCreateBattle") ||
                !Guid.TryParseExact(token,"N",out var parsed) || parsed==Guid.Empty || opponent<0 ||
                before?.Meta==null || after?.Meta==null || before.Meta.EmpireIndex!=after.Meta.EmpireIndex ||
                before.Meta.GameId!=after.Meta.GameId || string.IsNullOrEmpty(before.Meta.LoadId) ||
                before.Meta.LoadId!=after.Meta.LoadId || before.Meta.Turn!=after.Meta.Turn ||
                before.Meta.SandboxFrame>=after.Meta.SandboxFrame || before.Military?.ActiveBattles==null ||
                before.EventsAndNotifications?.RecentNotifications==null || after.EventsAndNotifications?.RecentNotifications==null)
                return null;
            var rows=after.EventsAndNotifications.RecentNotifications.Where(n=>n?.EngagementReceipt==token).Take(2).ToArray();
            if (rows.Length!=1 || before.EventsAndNotifications.RecentNotifications.Any(n=>n?.EngagementReceipt==token))return null;
            var row=Read(rows[0],before.Meta.EmpireIndex,after.Meta.Turn);
            bool allowDistrict=ticket.SubmittedTargetKind=="District" || ticket.SubmittedTargetKind=="MainBorough";
            if (row==null || row.IsThirdParty || (row.Siege && !allowDistrict) || !row.Attacker.HasValue || !row.Defender.HasValue ||
                row.Attacker.Value!=before.Meta.EmpireIndex || row.Defender.Value!=opponent ||
                before.Military.ActiveBattles.Any(b=>b.BattleGuid==row.Id))return null;
            if (allowDistrict &&
                ((!rows[0].Fields.TryGetValue("WasAmbush",out var ambush) || ambush!="False") ||
                 (after.Military?.ActiveSieges!=null && after.Military.ActiveSieges.Any(s=>s!=null && s.BattleGuid==row.Id))))
                return null;
            return NewlyClosed(before,after,new BattleCompleteState
            { BattleGuid=row.Id,AttackerEmpireIndex=row.Attacker.Value,DefenderEmpireIndex=row.Defender.Value });
        }

        public static ParticipantAftermath NewlyClosed(EmpireCompleteHumanView before,EmpireCompleteHumanView after,
            BattleCompleteState battle)
        {
            if (battle==null || after?.Meta==null) return null;
            var row=Recent(after).FirstOrDefault(r=>r.Id==battle.BattleGuid && r.FirstSeen==after.Meta.Turn &&
                (r.IsThirdParty
                    ? battle.ViewerTurn!=null && battle.ViewerTurn.EmpireIndex==after.Meta.EmpireIndex &&
                      battle.ViewerTurn.ViewerRole=="Reinforcement" && battle.ViewerTurn.OwnContenderVerified==true &&
                      battle.ViewerTurn.OwnGroupRole==r.OwnGroupRole &&
                      (!r.Attacker.HasValue || battle.AttackerEmpireIndex<0 || r.Attacker.Value==battle.AttackerEmpireIndex) &&
                      (!r.Defender.HasValue || battle.DefenderEmpireIndex<0 || r.Defender.Value==battle.DefenderEmpireIndex)
                    : r.Attacker.HasValue && r.Defender.HasValue &&
                      (r.Attacker.Value==battle.AttackerEmpireIndex && r.Defender.Value==battle.DefenderEmpireIndex ||
                       r.Siege && r.Defender.Value==battle.AttackerEmpireIndex && r.Attacker.Value==battle.DefenderEmpireIndex &&
                       before?.Military?.ActiveSieges!=null &&
                       before.Military.ActiveSieges.Count(s=>s.BattleGuid==battle.BattleGuid && s.SiegeState=="Sortie" &&
                          s.BesiegerEmpireIndex==r.Attacker.Value && s.DefenderEmpireIndex==r.Defender.Value)==1)));
            if (row==null || before?.EventsAndNotifications?.RecentNotifications==null ||
                before.EventsAndNotifications.RecentNotifications.Any(n=>n!=null && (n.NotificationId==row.Notification ||
                    n.Fields!=null && n.Fields.TryGetValue("BattleGUID",out var text) &&
                    ulong.TryParse(text,out var old) && old==row.Id))) return null;
            return row;
        }
    }
}
