using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    static J[] Pins(J view,string battle)=>view.P("Military").List("ReportAcknowledgements")
        .Where(x=>x.S("Action")=="ack_battle_aftermath"&&x.P("ResultBattleGuid").Value()==battle).ToArray();
    static J[] Results(J view,string battle)=>view.P("EventsAndNotifications").List("RecentNotifications")
        .Where(x=>x.S("DataType")=="BattleAftermathNotificationData"&&x.At("Fields.BattleGUID").Value()==battle).ToArray();
    static bool AllNotes(J v)
    {
        var eventList=v.P("EventsAndNotifications");var notes=eventList.List("RecentNotifications").ToArray();
        return eventList.P("NotificationsTruncated").Value()=="False" && eventList.I("UnreadableNotificationCount")==0 &&
            notes.Length==eventList.I("NotificationCount") && notes.Select(n=>n.I("NotificationId")).Distinct().Count()==notes.Length;
    }
    static bool CurrentPin(J p,int e,int t)=>p.I("Viewer")==e && p.I("Turn")==t && p.B("OwnParticipationVerified") &&
        p.S("ReportId")!="" && p.S("Phase") is "None" or "Read";
    void ClosedRound(ActionWitness w,J receipt,J prior)
    {
        var(t,e,phase,r,frame,kind,order,p,arg,b,f,body,delivery)=w;
        string id=p.P("battleGuid").Value();var proof=receipt.P("ObservedEndRound");
        void Step(string key,bool ok)=>CheckValue("GameEffect",t,e,r,frame,"end_round."+key,"verified",ok?"verified":"different");
        void Feedback(string key,string expected,string shown,bool optional=false)=>
            CheckValue("FeedbackFacts",t,e,r,frame,"end_round."+key,expected,shown,delivery??(optional&&shown==""?"NotReported":null));
        bool same=order=="OrderBattleEndRound" && proof.I("Viewer")==e && proof.I("Turn")==t &&
            proof.S("GameId")==game && proof.S("LoadId")==load && proof.P("BattleGuid").Value()==id &&
            proof.S("Phase")==prior.S("BattleState") && proof.S("Phase")==p.P("phase").Value() &&
            proof.P("Round").Value()==p.P("round").Value() && proof.I("Round")==prior.I("CurrentRound") &&
            proof.P("BattleTurn").Value()==p.P("battleTurn").Value() && prior.At("ViewerTurn.EmpireIndex").Value()==e.ToString();
        Step("NativeExit",same);
        Feedback("RecordedBattle",id,Match(body,@"Battle (\d+) recorded your end_round"));
        Feedback("RecordedRound",p.P("round").Value(),Match(body,@"recorded your end_round for round (\d+)"));
        if(!same)return;
        var pins=Pins(f,id);var result=Results(f,id);
        if(!AllNotes(b)||!AllNotes(f)||pins.Length!=1||result.Length!=1||Results(b,id).Length!=0){
            CheckValue("BattleResolution",t,e,r,frame,"Aftermath","","","NoUniqueImmediateResult");return;
        }
        var fields=result[0].P("Fields");
        bool defense=prior.I("DefenderEmpireIndex")==e;
        string side=defense?"Defender":"Attacker";
        bool bound=CurrentPin(pins[0],e,t) && result[0].I("ViewerEmpireIndex")==e && result[0].I("ObservedAtTurn")==t &&
            result[0].S("Category")=="BattleAftermath" && result[0].I("FirstSeenTurn")==t && result[0].B("IsNewThisTurn") &&
            fields.S("OwnGroupRole")==side && fields.S(side+"EmpireIndex")==e.ToString() && prior.I(side+"EmpireIndex")==e &&
            prior.At("ViewerTurn.OwnGroupRole").Value()==side && prior.P("ViewerTurn").B("OwnContenderVerified");
        Step("OwnAftermath",bound);
        if(!bound)return;
        string resultName=fields.S(side+"Result"),cause=fields.S("VictoryType");
        if(resultName is not ("Victory" or "Defeat" or "Draw") || cause is "None" or ""){
            CheckValue("BattleResolution",t,e,r,frame,"Verdict","","","Indeterminate");return;
        }
        string units=fields.S(side+"Units"),dead=fields.S(side+"DeadUnits");
        Step("Losses",int.TryParse(units,out int total)&&int.TryParse(dead,out int n)&&n>=0&&n<=total);
        Feedback("Outcome",resultName,Match(body,@"closed \| (Victory|Defeat|Draw) "),true);
        Feedback("Resolution",cause,Match(body,@"closed \| \w+ \((\w+)\)"),true);
        Feedback("RoundCount",fields.S("NumberOfRounds"),Match(body,@"rounds=(\d+)"),true);
        Feedback("Losses",dead+"/"+units,Match(body,@"losses=(\d+/\d+)"),true);
    }

    void CheckDismissal(ActionWitness w)
    {
        var(t,e,phase,r,frame,kind,order,p,arg,b,f,body,delivery)=w;
        void Step(string key,bool ok)=>CheckValue("GameEffect",t,e,r,frame,kind+"."+key,"1",ok?"1":"0");
        string report=p.S("reportId");
        // The report key never appears in this audit's output.
        bool bound=arg.S("reportId")==report && order=="OrderChangeNotificationStatus" &&
            SelectedReport(b,report,e,t,out _);
        Step("Intent",bound);if(!bound)return;
        bool same=PlayerDismissal(b,f,report,e,t)!=null;
        Step("Dismissed",same);
        CheckValue("FeedbackFacts",t,e,r,frame,kind+".Notification","Dismissed",
            Match(body,@"notification is now (Dismissed)"),delivery);
    }
}
