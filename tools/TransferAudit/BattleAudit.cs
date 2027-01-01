using J=System.Text.Json.JsonElement;
using static Source;
internal sealed partial class Trial
{
    private void CheckBattle(ActionWitness w,J receipt,bool enhanced)
    {
        var (t,e,phase,r,frame,kind,order,p,arg,b,f,body,delivery)=w;
        string op=kind=="battle_tactical"?p.S("operation"):kind;
        string id=p.P("battleGuid").Value();
        void Step(string k,bool yes)=>CheckValue("GameEffect",t,e,r,frame,op+"."+k,"1",yes?"1":"0");
        void Reply(string k,string actual,string seen,string? status=null)=>
            CheckValue("FeedbackFacts",t,e,r,frame,op+"."+k,actual,seen,delivery??status);
        J[] Combat(J v)=>v.P("Military").List("ActiveBattles").Where(x=>x.P("BattleGuid").Value()==id).ToArray();
        var prior=Combat(b);var next=Combat(f);
        if(phase>1 && kind=="battle_tactical")RememberTacticalEdge(w,prior,next);
        string request=op switch{"confirm_battle"=>"confirm","retreat_battle"=>"retreat",_=>op};
        Step("Intent",id!="" && id!="0" && arg.P("battleId").Value()==id && arg.S("action")==request);
        if(op is "attack_unit" or "move_attack"){
            ManualAttack(w,receipt,enhanced);
            CheckContact(w,receipt);
            if(perturbAttacks)PerturbAttack(w,receipt);
            if(prior.Length==1 && next.Length==1 && enhanced)ReviewHealth(w,op,prior[0],next[0]);
            return;
        }
        if(op=="end_round" && prior.Length==1 && next.Length==0){
            ClosedRound(w,receipt,prior[0]);return;
        }
        if(prior.Length!=1 || next.Length!=1){
            CheckValue("GameEffect",t,e,r,frame,op+".Battle","1","",next.Length==0?"BattleClosedBeforeRead":"NoUniqueBattle");
            return;
        }
        var a=prior[0];var z=next[0];var va=a.P("ViewerTurn");var vz=z.P("ViewerTurn");
        if(phase>1 && op=="move_unit")RememberWakeMoveSource(w,a,z);
        Step("OwnSide",va.I("EmpireIndex")==e && vz.I("EmpireIndex")==e && va.S("BattleState")==a.S("BattleState") &&
            vz.S("BattleState")==z.S("BattleState") && a.S("BattleState")!="" && z.S("BattleState")!="");
        Step("Manual",!va.B("ForceAIControl") && !va.B("AutoDeploy") && !vz.B("ForceAIControl") && !vz.B("AutoDeploy") &&
            va.P("ForceAIControl").Known() && va.P("AutoDeploy").Known() && vz.P("ForceAIControl").Known() && vz.P("AutoDeploy").Known());
        bool Selection(J select)=>select.I("Viewer")==e && select.S("GameId")==game && select.S("LoadId")==load &&
            select.I("Turn")==t && select.P("BattleGuid").Value()==id && select.S("Phase")==p.S("phase") &&
            select.P("BattleTurn").Value()==p.P("battleTurn").Value() && select.P("Round").Value()==p.P("round").Value();
        bool Plain(J pick)=>pick.P("Unit").D()==0 && pick.I("From")==-1 && pick.P("From").D()==-1 &&
            pick.P("To").D()==-1 && pick.I("ReservePosition")==0 && !pick.P("PenultimateTileIndex").Known() &&
            pick.S("Target")=="" && p.S("battleUnitGuid")=="0" && p.S("from")=="-1" && p.S("tileIndex")=="-1" && p.S("target")=="";
        if(kind=="battle_tactical"){
            Step("PhaseBound",p.S("phase")==a.S("BattleState") && p.P("round").Value()==a.P("CurrentRound").Value() &&
                p.P("battleTurn").Value()==va.P("CurrentTurn").Value());
        }
        J[] Own(J v,string guid)=>v.P("Report").List("Units").Where(x=>x.P("BattleUnitGuid").Value()==guid &&
            x.I("EmpireIndex")==e && x.B("IsVisibleToViewer")).ToArray();
        switch(op){
            case "confirm_battle":
                Step("Consent",order=="OrderBattleConfirmation" && a.S("BattleState")=="Confirmation" &&
                    va.P("OwnConfirmationReady").Value()=="False" && vz.B("OwnConfirmationReady"));
                break;
            case "swap_units" when p.S("phase")=="Deployment":
                CheckDeploymentSwap(w,receipt);
                break;
            case "move_unit":
            case "deploy_unit":{
                string unit=p.P("battleUnitGuid").Value();var source=Own(a,unit);var arrived=Own(z,unit);
                int x=arg.I("x"),y=arg.I("y"),width=b.P("Meta").I("WorldWidth");
                Step("Target",arg.P("battleUnitId").Value()==unit && x>=0 && y>=0 && x<width && y<b.P("Meta").I("WorldHeight") &&
                    ((long)y*width+x).ToString()==p.P("tileIndex").Value() && (op!="move_unit" || order=="OrderBattleMove"));
                Step("MatchedUnit",source.Length==1 && arrived.Length==1);
                if(source.Length==1 && arrived.Length==1){
                    var u=source[0];var changed=arrived[0];
                    Step("Identity",u.P("UnitGuid").Value()==changed.P("UnitGuid").Value() &&
                        u.P("ArmyGuid").Value()==changed.P("ArmyGuid").Value() && u.S("DefinitionName")==changed.S("DefinitionName"));
                    Step("From",op=="deploy_unit" || p.P("from").Value()==u.P("TileIndex").Value());
                    bool onTile=changed.I("Column")==x && changed.I("Row")==y && changed.P("TileIndex").Value()==p.P("tileIndex").Value() &&
                        !changed.B("IsDead") && !changed.B("IsUndeployed");
                    if(op=="move_unit"){
                        var movement=receipt.P("ObservedBattleMove");
                        var target=movement.P("Selection");
                        bool present=movement.Known();
                        bool witness=present && movement.S("ActionId")==receipt.S("ActionId") && movement.S("OrderType")==order &&
                            Selection(target) && target.P("Unit").Value()==unit && target.P("To").Value()==p.S("tileIndex") &&
                            target.P("From").Value()==p.S("from") && target.S("Target")==p.S("target") &&
                            movement.P("OwnUnitGuid").Value()==u.P("UnitGuid").Value() &&
                            movement.I("DestinationTile")==changed.I("TileIndex") && movement.I("DestinationTile")>=0 &&
                            movement.I("SelectionFrame")>=b.P("Meta").I("SandboxFrame") &&
                            movement.I("ObservedAtFrame")>=movement.I("SelectionFrame") && movement.I("ObservedAtFrame")<=frame;
                        if(p.S("phase")=="Deployment" || movement.P("Deployment").Known())
                            witness=witness && DeploymentEvent(w,receipt);
                        CheckValue("NativeMoveEvent",t,e,r,frame,op+".Attribution","1",witness?"1":"0",present?null:"NoEvent");
                        if(present || !onTile)Step("Event",witness);
                    }
                    CheckValue("GameEffect",t,e,r,frame,op+".Destination","onTile",onTile?"onTile":"different",
                        !onTile && body.Contains("[PartialMove:")?"PartialOrBlocked":null);
                    string shown=Match(body,@"battleUnitId="+unit+@" position (?:\(\d+,\d+\) -> )?\((\d+,\d+)\)");
                    Reply("ObservedPosition",changed.I("Column")+","+changed.I("Row"),shown,
                        shown==""&&!enhanced?"NotReported":null);
                }
                break;
            }
            case "end_deployment":{
                var posted=receipt.P("ObservedEndDeployment");
                Step("DeploymentRelease",order=="OrderBattleEndDeployment" && posted.S("ActionId")==receipt.S("ActionId") &&
                    Selection(posted.P("Selection")) && Plain(posted.P("Selection")) && posted.B("DeploymentReady") && posted.I("EmpireIndex")==e &&
                    posted.S("EventType")=="EndDeployment" && posted.S("OwnGroupRole")==va.S("OwnGroupRole") &&
                    posted.I("SelectionFrame")>=b.P("Meta").I("SandboxFrame") && posted.I("ObservedAtFrame")>=posted.I("SelectionFrame") &&
                    posted.I("ObservedAtFrame")<=frame && va.P("DeploymentReady").Value()=="False" &&
                    (vz.B("DeploymentReady") || z.S("BattleState")!="Deployment"));
                break;
            }
            case "end_round":{
                var pick=receipt.P("ObservedEndRound");
                int first=a.P("Report").I("OwnEndRoundCount"),last=z.P("Report").I("OwnEndRoundCount");
                bool same=a.I("CurrentRound")>=0 && z.I("CurrentRound")>=a.I("CurrentRound") &&
                    va.I("CurrentTurn")>=0 && vz.I("CurrentTurn")>=va.I("CurrentTurn");
                bool passed=z.I("CurrentRound")>a.I("CurrentRound") || vz.I("CurrentTurn")>va.I("CurrentTurn") ||
                    z.S("BattleState") is "ContenderRoundAcknowledge" or "WaitingSandboxTurnBegin" or "Result" or "ResultAcknowledge" ||
                    z.S("BattleState")=="ContenderRound" && z.I("EmpirePlayingIndex")>=0 && z.I("EmpirePlayingIndex")!=e;
                Step("RoundRelease",order=="OrderBattleEndRound" && Selection(pick) && Plain(pick) &&
                     a.S("BattleState")=="ContenderRound" && va.B("OwnContenderVerified") && vz.B("OwnContenderVerified") &&
                     va.S("OwnGroupRole")==vz.S("OwnGroupRole") && va.B("PlayerControlEnabled") && vz.B("PlayerControlEnabled") &&
                     same && passed);
                CheckValue("GameEffect",t,e,r,frame,op+".Counter","1",first>=0 && (long)first+1==last?"1":"0",
                    first<0 || last<0?"MissingCounter":null);
                break;
            }
            case "deploy_reserve":
            case "reorder_reserve":
                ReserveChange(w,a,z,op);break;
            default:
                CheckValue("UnmappedOrder",t,e,r,frame,op,order,"","Unhandled");return;
        }
        Reply("Battle",id,Match(body,@"Battle (\d+) verified"));
        Reply("Operation",op,Match(body,@"verified ([A-Za-z0-9_]+)"));
        Reply("Phase",z.S("BattleState"),Match(body,@"Phase=([A-Za-z0-9_]+)"));
        if(z.I("CurrentRound")>=0)Reply("Round",z.P("CurrentRound").Value(),Match(body,@"Phase=\w+, round=(\d+)"));
        ReviewHealth(w,op,a,z);
    }

    private void ReviewHealth(ActionWitness w,string op,J a,J z)
    {
        int t=w.T,e=w.Seat,r=w.Round,frame=w.Frame;
        string body=w.Body;
        void Reply(string k,string actual,string seen,string? status=null)=>
            CheckValue("FeedbackFacts",t,e,r,frame,op+"."+k,actual,seen,w.Delivery??status);
        J[] Own(J v,string guid)=>v.P("Report").List("Units").Where(x=>x.P("BattleUnitGuid").Value()==guid &&
            x.I("EmpireIndex")==e && x.B("IsVisibleToViewer")).ToArray();
        foreach(var unit in z.P("Report").List("Units").Where(x=>x.I("EmpireIndex")==e && x.B("IsVisibleToViewer"))){
            string uid=unit.P("BattleUnitGuid").Value();
            var old=Own(a,uid); if(old.Length!=1 || Own(z,uid).Length!=1 || uid=="0")continue;
            decimal? start=old[0].P("HealthRatio").D(),end=unit.P("HealthRatio").D();
            if(start==null || end==null || end==start || start<0 || start>1 || end<0 || end>1)continue;
            var changes=Match(body,@"battleUnitId="+uid+@"(?: position [(),\d \->]+)? HP ([\d.]+% -> [\d.]+%)");
            string engine=$"{Number(start.Value*100)}% -> {Number(end.Value*100)}%";
            Reply("HP"+uid,engine,changes,changes==""?"NotReported":null);
        }
    }

    private void CheckAssignment(ActionWitness w)
    {
        var(t,e,phase,r,frame,kind,order,p,arg,b,f,body,delivery)=w;
        string id=p.P("settlementGuid").Value();string requested=p.P("priorityOrder").Value();
        J[] City(J v)=>v.List("Settlements").Where(s=>s.P("SettlementGuid").Value()==id).ToArray();
        string Priority(J c)=>string.Join(",",c.List("WorkplacePriorityOrder").Select(x=>x.Value()));
        void Fact(string stage,string k,string expected,string seen,bool reply=false)=>
            CheckValue(stage,t,e,r,frame,kind+"."+k,expected,seen,reply?delivery:null);
        var before=City(b);var after=City(f);
        if(before.Length==1 && after.Length==1 && (HasWorkplaceWeight(before[0]) || HasWorkplaceWeight(after[0]))){
            var status=AssignmentAt(after[0],false);
            bool picked=before[0].S("Status")=="City" && after[0].S("Status")=="City" && before[0].I("TileIndex")>=0 &&
                before[0].I("TileIndex")==after[0].I("TileIndex") && status!=null &&
                AssignmentAt(before[0],false)!=null && AssignmentSelected(w,status);
            Fact("GameEffect","ActiveWeights","bound",picked?"bound":"other");
            if(!picked || status==null)return;
            Fact("FeedbackFacts","PriorityCue","bound",AssignmentCue(body,after[0],status)?"bound":"other",true);
            if(!status.Expert){
                Fact("FeedbackFacts","City",id,Match(body,@"cityId=(\d+)"),true);
                Fact("FeedbackFacts","NamedPolicy",status.Definition,Match(body,@"to Policy `([A-Za-z0-9_]+)`"),true);
                return;
            }
        }
        bool bound=id==arg.P("cityId").Value() && before.Length==1 && after.Length==1 && id!="" && id!="0" &&
            arg.S("op")=="policy" && (HasWorkplaceWeight(after[0]) || arg.S("priorityOrder")==requested) &&
            before[0].I("TileIndex")==after[0].I("TileIndex");
        Fact("GameEffect","Selection","bound",bound?"bound":"different");if(!bound)return;
        Fact("GameEffect","Order",requested,Priority(after[0]));
        Fact("FeedbackFacts","City",id,Match(body,@"cityId=(\d+)"),true);
        Fact("FeedbackFacts","Order",Priority(after[0]),Match(body,@"Expert priority `([A-Za-z,]+)`"),true);
        Fact("FeedbackFacts","PriorOrder",Priority(before[0]),Match(body,@"PriorOrder=`\[([A-Za-z,]+)\]`"),true);
    }
}
