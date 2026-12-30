using System.Globalization;
using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    // A loss banner alone can describe other outcomes. Require the viewer's own
    // directly linked, newly delivered Retreat/Defeat pair and keep earlier fights separate.
    static bool DirectRetreatPair(ActionWitness w,J old,J note)
    {
        int peer=old.I("AttackerEmpireIndex"),seat=w.Seat,t=w.T;
        int lossId=note.I("ParticipantVerdictNotificationId"),notice=note.I("NotificationId");
        var left=w.Before.P("Meta");var right=w.After.P("Meta");
        bool Known(J meta)=>meta.I("NumberOfMajorEmpires")>Math.Max(peer,seat) &&
            meta.List("KnownFameStandings").Where(s=>s.I("EmpireIndex")==peer).Take(2).ToArray() is [var p] &&
            p.P("IsSelf").ValueKind==JsonValueKind.False;
        bool Number(J n,string key,int value)=>n.At("Fields."+key).ValueKind==JsonValueKind.String &&
            n.At("Fields."+key).GetString()==value.ToString(CultureInfo.InvariantCulture) &&
            n.P("Payload").I(key)==value;
        bool Flag(J n,string key,bool value)=>n.P("Fields").S(key)==(value?"True":"False") &&
            n.At("Payload."+key).ValueKind==(value?JsonValueKind.True:JsonValueKind.False);
        if(peer<0 || peer==seat || !Known(left) || !Known(right) || lossId<0 || lossId>=notice ||
           left.I("NumberOfMajorEmpires")!=right.I("NumberOfMajorEmpires") ||
           !Number(note,"AttackerEmpireIndex",peer) || !Flag(note,"WasSiege",false) || !Flag(note,"WasAmbush",false) ||
           note.At("Fields.AttackerResult").ValueKind!=JsonValueKind.Undefined ||
           note.At("Payload.AttackerResult").ValueKind!=JsonValueKind.Undefined)return false;
        var before=w.Before.P("EventsAndNotifications").List("RecentNotifications").ToArray();
        var after=w.After.P("EventsAndNotifications").List("RecentNotifications").ToArray();
        bool Alias(J n)=>n.I("NotificationId")==lossId || n.I("NotificationId")==notice ||
            n.I("ParticipantVerdictNotificationId")==lossId || n.I("ParticipantVerdictNotificationId")==notice;
        if(before.Any(Alias) || after.Count(Alias)!=2 ||
           after.Where(n=>n.I("NotificationId")==lossId).Take(2).ToArray() is not [var lost] ||
           !UniqueKeys(lost) || lost.S("Category")!="BattleLost" || lost.S("DataType")!="BattleLostNotificationData" ||
           lost.I("ViewerEmpireIndex")!=seat || lost.I("FirstSeenTurn")!=t || lost.I("ObservedAtTurn")!=t ||
           !lost.B("IsNewThisTurn") || lost.P("Turn").Known() && lost.I("Turn")!=t ||
           lost.P("ParticipantVerdictNotificationId").Known() || lost.At("Fields.BattleGUID").ValueKind!=JsonValueKind.Undefined ||
           lost.At("Payload.BattleGUID").ValueKind!=JsonValueKind.Undefined ||
           !Number(lost,"OtherEmpireIndex",peer) || !Flag(lost,"IsSiege",false) || !Flag(lost,"IsAmbush",false) ||
           !Flag(lost,"IsRetreat",true) || lost.P("Payload").I("MoralLoss")<0 ||
           !Number(lost,"MoralLoss",lost.P("Payload").I("MoralLoss")))return false;

        // No competing notices, reused links or disappearing prior conflicts.
        // The only extra battle notices are this loss and its report.
        static bool Battle(J n)=>n.S("Category") is "BattleLost" or "BattleWon" or "BattleAftermath" ||
            n.S("DataType") is "BattleLostNotificationData" or "BattleWonNotificationData" or "BattleAftermathNotificationData";
        var past=before.Where(Battle).ToArray();
        var retained=after.Where(n=>Battle(n) && !Alias(n)).ToArray();
        if(retained.Length!=past.Length)return false;
        string[] facts=["NotificationId","DataType","Category","ObservedAtTurn","FirstSeenTurn","IsNewThisTurn",
            "ViewerEmpireIndex","Turn","Fields","Payload","ParticipantVerdictNotificationId"];
        foreach(var n in past)
        {
            if(n.I("NotificationId")>=lossId || !UniqueKeys(n) ||
               retained.Where(r=>r.I("NotificationId")==n.I("NotificationId")).ToArray() is not [var r] ||
               !UniqueKeys(r) || facts.Any(k=>!SameData(n.P(k),r.P(k))))return false;
        }
        return true;
    }
}
