using System.Text.Json;
using System.Text.RegularExpressions;
using J=System.Text.Json.JsonElement;
using static Source;
internal sealed partial class Trial
{
    // Bind the action to its own actor, the visible tile and the per-order event.
    // A missing contact, HP delta or victory by itself cannot identify a hit.
    void ManualAttack(ActionWitness w,J a,bool enhanced=false)
    {
        var (t,e,_,r,frame,kind,native,p,arg,b,f,body,delivery)=w;
        string op=p.S("operation");bool move=op=="move_attack";
        void Check(string key,bool value,string? status=null)=>CheckValue("GameEffect",t,e,r,frame,op+"."+key,"1",value?"1":"0",status);
        void Feedback(string key,string expected,string actual,string? status=null)=>
            CheckValue("FeedbackFacts",t,e,r,frame,op+"."+key,expected,actual,delivery??status);
        string id=p.S("battleGuid"),uid=p.S("battleUnitGuid");
        int width=b.P("Meta").I("WorldWidth"),height=b.P("Meta").I("WorldHeight");
        int x=arg.I("x"),y=arg.I("y"),start=b.P("Meta").I("SandboxFrame");
        bool ValidCell(int tile)=>tile>=0 && tile<(long)width*height;
        bool At(J u,int tile)=>ValidCell(tile) && u.I("TileIndex")==tile && u.I("Column")==tile%width &&
            u.I("Row")==tile/width && u.B("IsVisibleToViewer") && u.P("IsDead").Value()=="False" && u.P("IsUndeployed").Value()=="False";
        bool fromOk=int.TryParse(p.S("from"),out int from)&&ValidCell(from);
        bool toOk=int.TryParse(p.S("tileIndex"),out int to)&&ValidCell(to);
        string expectedOrder=move?"OrderBattleMoveAndAttack":"OrderBattleAttack";
        Check("Order",kind=="battle_tactical" && a.S("ActionType")==kind && native==expectedOrder && SuccessfulOrder(a) &&
            a.S("ActionId")!="" && !a.P("ObservedEndRound").Known() && !a.P("ObservedEndDeployment").Known() &&
            !a.P("ObservedBattleMove").Known() && !a.P("ObservedWallBreach").Known());
        Check("Requested",ulong.TryParse(id,out var bid) && bid>0 && ulong.TryParse(uid,out var buid) && buid>0 &&
            arg.S("action")==op && arg.P("battleId").Value()==id && arg.P("battleUnitId").Value()==uid &&
            width==f.P("Meta").I("WorldWidth") && height==f.P("Meta").I("WorldHeight") && x>=0 && x<width && y>=0 && y<height &&
            fromOk && toOk && from!=to && (long)y*width+x==to && p.S("penultimateTileIndex")==arg.P("penultimateTileIndex").Value());
        J[] Battle(J v)=>v.P("Military").List("ActiveBattles").Where(z=>z.P("BattleGuid").Value()==id).ToArray();
        var first=Battle(b);var last=Battle(f);
        Check("Battle",first.Length==1 && last.Length<=1);
        if(first.Length!=1)return;
        J before=first[0],owner=before.P("ViewerTurn");
        bool Controlled(J z)=>z.I("EmpireIndex")==e && z.B("OwnContenderVerified") &&
            z.B("PlayerControlEnabled") && z.P("ForceAIControl").Value()=="False" && z.P("AutoDeploy").Value()=="False";
        Check("Control",Controlled(owner) && owner.S("BattleState")=="ContenderRound" && before.S("BattleState")==owner.S("BattleState") &&
             p.S("phase")==owner.S("BattleState") && before.P("CurrentRound").Value()==p.S("round") &&
             owner.P("CurrentTurn").Value()==p.S("battleTurn") && before.I("CurrentRound")>=0 && owner.I("CurrentTurn")>=0);
        J[] Own(J z)=>z.P("Report").List("Units").Where(u=>u.P("BattleUnitGuid").Value()==uid && u.I("EmpireIndex")==e).ToArray();
        var actors=Own(before);
        Check("Actor",actors.Length==1 && At(actors[0],from) && actors[0].P("UnitGuid").D()>0);
        var contacts=before.P("Report").List("Units").Where(u=>At(u,to)).ToArray();
        Check("Contact",contacts.Length==1 && contacts[0].I("EmpireIndex")>=0 && contacts[0].I("EmpireIndex")!=e &&
            contacts[0].S("DefinitionName")!="" && p.S("target")==$"visible:{contacts[0].I("EmpireIndex")}:{contacts[0].S("DefinitionName")}");
        if(actors.Length!=1)return;
        var actor=actors[0];
        var prior=actor.P("ViewerTurn");
        var now=last.Length==1?Own(last[0]):Array.Empty<J>();
        var dead=a.P("ObservedTargetDeath");var hit=a.P("ObservedTargetImpact");
        bool killed=dead.Known(),timed=hit.Known();
        if(!killed || now.Length!=0){
            bool self=hit.B("OwnIsDead");
            if(now.Length==0 && self){
                Check("Retaliation",last.Length==0,"NeedsAftermathProof");
            }else{
                Check("SameActor",now.Length==1 && now[0].P("UnitGuid").Value()==actor.P("UnitGuid").Value() &&
                    now[0].S("DefinitionName")==actor.S("DefinitionName") && now[0].P("ArmyGuid").Value()==actor.P("ArmyGuid").Value());
                if(now.Length==1){
                    var current=now[0].P("ViewerTurn");
                    bool Counter(string name,int delta)=>prior.I(name)>=0 && (long)prior.I(name)+delta==current.I(name);
                    Check("OwnEvent",Counter("AttackCount",move?0:1) && Counter("MoveAttackCount",move?1:0));
                }
            }
        }
        string prefix=killed?"recorded the selected target's death during your ":"recorded your ";
        string line=$"Battle {id} {prefix}{op} in round {p.S("round")}.";
        var feedback=Regex.Matches(body,@"Battle \d+ recorded (?:the selected target's death during )?your (?:move_attack|attack_unit) in round \d+\.");
        Feedback("Message","1",feedback.Count==1 && feedback[0].Value==line?"1":"0");
        Check("SingleReceipt",killed!=timed);
        if(killed==timed)return;
        var proof=killed?dead:hit;var q=proof.P("Selection");
        int at=proof.I("ObservedAtFrame"),origin=proof.I("AttackOrigin");
        Check("Selection",q.I("Viewer")==e && q.I("Turn")==t && q.S("GameId")==game && q.S("LoadId")==load &&
            q.P("BattleGuid").Value()==id && q.S("Phase")==p.S("phase") && q.P("Round").Value()==p.S("round") &&
            q.P("BattleTurn").Value()==p.S("battleTurn") && q.P("Unit").Value()==uid && q.I("From")==from && q.I("To")==to &&
            q.S("Target")==p.S("target") && q.I("ReservePosition")==0 && q.P("PenultimateTileIndex").Value()==p.S("penultimateTileIndex"));
        Check("NativeEvent",proof.S("OrderType")==native && proof.S("ActionId")==a.S("ActionId") && start>=0 && at>=start && at<=frame &&
            proof.P("OwnUnitGuid").Value()==actor.P("UnitGuid").Value() && ValidCell(origin) && origin!=to &&
            (move?origin!=from:origin==from) && (!q.P("PenultimateTileIndex").Known() || move && q.I("PenultimateTileIndex")==origin));
        if(killed){
            Check("Death",dead.B("IsDead"));
            Feedback("NoDamageClaim","1",body.Contains("native damage ratio for this attack was",StringComparison.Ordinal)?"0":"1");
            return;
        }
        Check("Counts",prior.I("AttackCount")>=0 && prior.I("MoveAttackCount")>=0 && hit.I("PriorAttackCount")==prior.I("AttackCount") &&
            hit.I("PriorMoveAttackCount")==prior.I("MoveAttackCount") && hit.I("SelectionFrame")>=start && hit.I("SelectionFrame")<=at);
        Check("Damage",hit.P("PrimaryAttackDamage").D()>=0);
        if(now.Length==1 && hit.P("OwnIsDead").Known())
            Check("OwnState",hit.P("OwnIsDead").Value()==now[0].P("IsDead").Value());
        if(enhanced && hit.B("OwnIsDead") && now.Length==1 && now[0].B("IsDead"))
            Feedback("OwnDeath","1",body.Contains($"Your attacking battleUnitId={uid} died in this exchange.",StringComparison.Ordinal)?"1":"0");
        Check("Origin",now.Length==1?now[0].I("TileIndex")==origin:hit.B("OwnIsDead"));
        var values=Regex.Matches(body,@"The selected contact's native damage ratio for this attack was ([0-9]+(?:\.[0-9]+)?)\.(?:\s|$)");
        Feedback("Amount",hit.P("PrimaryAttackDamage").Value(),values.Count==1?values[0].Groups[1].Value:values.Count>1?"duplicate":"");
    }
}
