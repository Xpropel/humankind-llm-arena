using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    // Each participant has a different notice for the same battle. Bind it
    // to the offered report before accepting any dismissal transition.
    sealed record BattleDismissal(int Viewer,int Turn,string Battle,int Notice,int Rounds,string Old);
    static bool SelectedReport(J b,string key,int e,int t,out J chosen)
    {
        chosen=default;
        if(e<0 || t<1 || string.IsNullOrWhiteSpace(key) || b.At("Meta.EmpireIndex").D()!=e ||
            b.At("Meta.Turn").D()!=t || !HasRows(b.P("Military"),"ReportAcknowledgements"))return false;
        var options=b.P("Military").List("ReportAcknowledgements").Where(x=>x.S("ReportId")==key).Take(2).ToArray();
        if(options is not [var one] || one.S("Action")!="ack_battle_aftermath" || !CurrentPin(one,e,t))return false;
        string id=one.P("ResultBattleGuid").Value();
        if(!PositiveId(id) || Pins(b,id).Length!=1)return false;
        chosen=one;return true;
    }

    static BattleDismissal? PlayerDismissal(J b,J f,string key,int e,int t)
    {
        if(!SelectedReport(b,key,e,t,out var chosen) || f.At("Meta.EmpireIndex").D()!=e || f.At("Meta.Turn").D()!=t ||
            !HasRows(f.P("Military"),"ReportAcknowledgements") ||
            f.P("Military").List("ReportAcknowledgements").Any(x=>x.S("ReportId")==key) ||
            !AllNotes(b) || !AllNotes(f))return null;
        string id=chosen.P("ResultBattleGuid").Value();
        if(Pins(f,id).Length!=0 || Results(b,id) is not [var old] || Results(f,id) is not [var now])return null;
        bool Valid(J n)=>n.I("ViewerEmpireIndex")==e && n.I("ObservedAtTurn")==t && n.I("NotificationId")>=0 &&
            n.S("Category")=="BattleAftermath" && n.S("Channel")=="Warfare" &&
            n.At("Fields.OwnGroupRole").Value() is "Attacker" or "Defender" &&
            n.I("FirstSeenTurn")>=0 && n.I("FirstSeenTurn")<=t;
        if(!Valid(old) || !Valid(now) || old.I("NotificationId")!=now.I("NotificationId") ||
            old.I("FirstSeenTurn")!=now.I("FirstSeenTurn") || chosen.S("Phase")!=old.S("Status") ||
            now.S("Status")!="Dismissed" || old.At("Fields.OwnGroupRole").Value()!=now.At("Fields.OwnGroupRole").Value() ||
            old.At("Fields.NumberOfRounds").Value()!=now.At("Fields.NumberOfRounds").Value() ||
            !int.TryParse(old.At("Fields.NumberOfRounds").Value(),out int rounds) || rounds<0)return null;
        return new(e,t,id,old.I("NotificationId"),rounds,old.S("Status"));
    }

    static TargetAssessment DismissalObserved(BattleDismissal selected,J a,J b)
    {
        if(selected.Viewer<0 || selected.Turn<=0 || !PositiveId(selected.Battle) || selected.Notice<0 || selected.Rounds<0 ||
            selected.Old is not ("None" or "Read"))return Unread("UnboundDismissal");
        bool Available(J state)=>state.I("Seat")==selected.Viewer && state.I("PersonalReadback")==1 && HasRows(state,"Aftermath");
        if(!Available(a)||!Available(b))return Unread("NoPersonalNoticeChannel");
        bool Matches(J state,string status){
            var notices=state.List("Aftermath").ToArray();
            if(notices.Any(n=>n.I("Viewer")!=selected.Viewer || !n.B("Contender") || n.I("Notice")<0 ||
                !PositiveId(n.P("Battle").Value())) ||
                notices.Select(n=>n.I("Notice")).Distinct().Count()!=notices.Length)return false;
            var relevant=notices.Where(n=>n.I("Notice")==selected.Notice || n.P("Battle").Value()==selected.Battle).ToArray();
            return relevant is [var n] && n.I("Notice")==selected.Notice && n.P("Battle").Value()==selected.Battle &&
                n.I("Rounds")==selected.Rounds && n.S("State")==status && n.P("Obsolete").ValueKind==JsonValueKind.False;
        }
        return Observed(Matches(a,selected.Old)&&Matches(b,"Dismissed"),"OwnAftermathNotification");
    }

    static TargetAssessment DismissalTarget(ActionWitness w,SimulationWitness a,SimulationWitness b,Check[] checks)
    {
        string key=w.Parameters.S("reportId");
        if(w.Kind!="ack_battle_aftermath" || w.Order!="OrderChangeNotificationStatus" || key!=w.Args.S("reportId") ||
            PlayerDismissal(w.Before,w.After,key,w.Seat,w.T) is not {} notice ||
            !new[]{"Intent","Dismissed"}.All(s=>checks.Count(x=>x.Stage=="GameEffect" && x.Status=="Match" &&
                x.Key==w.Kind+"."+s && x.Seat==w.Seat && x.Turn==w.T && x.Round==w.Round && x.Frame==w.Frame)==1))
            return Unread("UnboundDismissal");
        if(a.Snapshot.I("PersonalReadback")!=1||b.Snapshot.I("PersonalReadback")!=1)
            return Unread("NoPersonalNoticeChannel");
        return DismissalObserved(notice,a.Actual,b.Actual);
    }
}
