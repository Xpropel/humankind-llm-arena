using J=System.Text.Json.JsonElement;
using static Source;
internal sealed partial class Trial
{
    void CheckSiegeOrRetreat(ActionWitness w)
    {
        var(t,e,_,r,frame,kind,order,p,arg,b,f,body,delivery)=w;
        bool retreat=kind=="retreat_battle";
        string id=p.S("battleGuid"),op=retreat?"retreat":p.S("decision");
        J[] Battle(J v)=>v.P("Military").List("ActiveBattles").Where(q=>q.P("BattleGuid").Value()==id).ToArray();
        bool Own(J z){
            var view=z.P("ViewerTurn");
            return view.I("EmpireIndex")==e && view.B("OwnContenderVerified") && view.B("PlayerControlEnabled") &&
                view.S("OwnGroupRole") is "Attacker" or "Defender" && z.S("BattleState")==view.S("BattleState") &&
                view.P("ForceAIControl").Value()=="False" && view.P("AutoDeploy").Value()=="False";
        }
        void Step(string name,bool ok)=>CheckValue("GameEffect",t,e,r,frame,op+"."+name,"1",ok?"1":"0");
        void Text(string name,string expected)=>CheckValue("FeedbackFacts",t,e,r,frame,op+"."+name,"1",
            body.Contains(expected,StringComparison.Ordinal)?"1":"0",delivery);
        var old=Battle(b);var next=Battle(f);
        Step("Bound",ulong.TryParse(id,out var battle) && battle>0 && id==arg.P("battleId").Value() && arg.S("action")==op &&
            old.Length==1 && Own(old[0]) && (next.Length==0 || next.Length==1 && Own(next[0])));
        if(old.Length!=1 || next.Length>1)return;
        var a=old[0];var va=a.P("ViewerTurn");string role=va.S("OwnGroupRole");
        if(retreat){
            Step("Available",order=="OrderBattleRetreat" && va.B("CanRetreatNow"));
            if(next.Length==0){
                var events=Results(f,id);var pins=Pins(f,id);
                Step("NewEvidence",Results(b,id).Length==0 && Pins(b,id).Length==0 && events.Length==1 && pins.Length==1 &&
                    CurrentPin(pins[0],e,t) && events[0].I("ViewerEmpireIndex")==e &&
                    events[0].I("NotificationId")>=0 && !b.P("EventsAndNotifications").List("RecentNotifications")
                        .Any(n=>n.I("NotificationId")==events[0].I("NotificationId")));
                if(events.Length!=1)return;
                var fields=events[0].P("Fields");
                Step("Withdrawal",fields.S("VictoryType")=="Retreat" && fields.S("OwnGroupRole")==role &&
                    fields.S(role+"Result")=="Defeat" && int.TryParse(fields.P("NumberOfRounds").Value(),out var rounds) && rounds>=0);
                Text("Battle",$"Your new battle report confirms withdrawal from battle {id}.");
                Text("Role",$"Own group {role}. Native result Defeat, Retreat.");
                Text("Rounds",$"Reported rounds {fields.P("NumberOfRounds").Value()}. [Stage=AftermathConfirmed");
            }else{
                var z=next[0];var vz=z.P("ViewerTurn");
                string phase=z.S("BattleState");
                // Restrict the older result-page rule to matching pre-0.6.19 archives.
                // An archived Applied claim and a result screen cannot establish who retreated.
                string version=b.P("Meta").S("BridgeVersion");
                bool legacyResult=phase is ("Result" or "ResultAcknowledge") &&
                    version==f.P("Meta").S("BridgeVersion") && Version.TryParse(version,out var protocol) &&
                    protocol.Build>=0 && version==protocol.ToString() && protocol<new Version(0,6,19);
                bool leaving=!(z.B("IsFinished")) && role==vz.S("OwnGroupRole") && vz.I("CurrentTurn")>=va.I("CurrentTurn") &&
                    (a.S("BattleState") is ("Confirmation" or "Deployment" or "ContenderRound") &&
                     (phase==role+"Retreat" || legacyResult) ||
                     a.S("BattleState")=="ContenderRound" && phase=="ContenderRound" && va.P("OwnRetreatInProgress").Value()=="False" &&
                     vz.B("OwnRetreatInProgress"));
                Step("Initiated",leaving);
                Text("Started",$"Your side started withdrawing from battle {id}. The final outcome and army destination are unverified.");
                Text("Separate","Stage=RetreatInitiated; Aftermath=unverified");
            }
            return;
        }
        Step("Siege",kind=="manage_siege" && a.S("BattleType")=="Siege" &&
            a.S("BattleState") is "Siege" or "SiegeContinued" && next.Length==1);
        if(next.Length!=1)return;
        var selected=next[0];var end=selected.P("ViewerTurn");
        switch(op){
            case "continue":
                Step("Vote",order=="OrderBattleContinueSiege" && va.P("WantsToContinueSiege").Value()=="False" &&
                    va.B("CanContinueSiegeNow") && end.B("WantsToContinueSiege") && role==end.S("OwnGroupRole") &&
                    end.P("CanContinueSiegeNow").Value()=="False" && selected.S("BattleState") is "Siege" or "SiegeContinued");
                Text("Vote",$"Battle {id} recorded your own siege choice.");break;
            case "assault":
            case "sortie":
                bool sortie=op=="sortie";
                Step("CityRole",sortie?role=="Defender" && a.I("DefenderEmpireIndex")==e:role=="Attacker" && a.I("AttackerEmpireIndex")==e);
                Step("Assault",order=="OrderBattleLaunchCityAssault" && selected.S("BattleState") is "Confirmation" or "Deployment" or "ContenderRound" &&
                    selected.I("AttackerEmpireIndex")==e && selected.I("DefenderEmpireIndex")>=0 &&
                    selected.I("DefenderEmpireIndex")!=e && !selected.B("IsFinished"));
                string note=sortie?"You still defend the city and now act as the tactical attacker.":"You are the tactical attacker.";
                Text("Decision",$"Battle {id} verified {op}. Phase={selected.S("BattleState")}. {note}");
                break;
            default:
                CheckValue("UnmappedOrder",t,e,r,frame,op,order,"","Unhandled");break;
        }
    }
}
