using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    sealed record ContactHistory(int Viewer,int Peer,int Start,int End,int From,int Target,int Origin,
        string Battle,string Actor,string Role,int Round,decimal ActorBefore,decimal ActorAfter,
        decimal Before,decimal After,decimal Hit,int Width,bool ActorDied=false)
    {
        internal string Text()=>$"Visible HP at ({Target%Width},{Target/Width}) was {Number(Before*100)}% at F{Start} "+
            $"and {Number(After*100)}% at F{End}. The tile may hold a different unit.";
    }
    // Battle-sight-only positions authorize one combat observation. They never
    // authorize reading a strategic hex or an enemy identifier into an answer.
    static ContactHistory? ContactAtImpact(ActionWitness w,J ticket)=>ContactReadings(w,ticket,false);
    // A new operator-only check can also use two explicitly authorized views
    // spanning the acknowledgement of the SAME round. Never relabel a phase.
    static ContactHistory? ContactReadings(ActionWitness w,J ticket,bool acknowledged)
    {
        var p=w.Parameters;var proof=ticket.P("ObservedTargetImpact");
        var select=proof.P("Selection");var ma=w.Before.P("Meta");var mz=w.After.P("Meta");
        int width=ma.I("WorldWidth"),height=ma.I("WorldHeight"),first=ma.I("SandboxFrame"),last=w.Frame;
        int from=select.I("From"),to=select.I("To"),origin=proof.I("AttackOrigin"),round=select.I("Round");
        string battle=p.S("battleGuid"),who=p.S("battleUnitGuid"),op=p.S("operation");
        int seat=w.Seat;bool ownDeath=proof.B("OwnIsDead");
        bool At(int i)=>i>=0 && i<(long)width*height;
        if(op is not ("attack_unit" or "move_attack") || w.Kind!="battle_tactical" || !SuccessfulOrder(ticket) ||
            w.Order!=(op=="attack_unit"?"OrderBattleAttack":"OrderBattleMoveAndAttack") ||
            ticket.S("ActionType")!=w.Kind || ticket.S("OrderType")!=w.Order || ticket.S("ActionId")=="" ||
            ticket.P("ObservedTargetDeath").Known() || proof.S("ActionId")!=ticket.S("ActionId") ||
            proof.S("OrderType")!=w.Order || proof.P("PrimaryAttackDamage").D() is not decimal hit ||
            hit<0 || first<0 || last<=first || mz.I("SandboxFrame")!=last || proof.I("SelectionFrame")<first ||
            proof.I("ObservedAtFrame")<proof.I("SelectionFrame") || proof.I("ObservedAtFrame")>last ||
            width<=0 || height<=0 || mz.I("WorldWidth")!=width || mz.I("WorldHeight")!=height || seat is <0 or >=32 ||
            select.I("Viewer")!=seat || w.T<1 || select.I("Turn")!=w.T || select.S("GameId")=="" || select.S("LoadId")=="" ||
            new[]{ma,mz}.Any(m=>m.I("Turn")!=w.T || m.I("EmpireIndex")!=seat || m.P("WorldSeed").Known() ||
                m.S("GameId")!=select.S("GameId") || m.S("LoadId")!=select.S("LoadId")) ||
            !At(from) || !At(origin) || !At(to) || origin==to || from==to || (op=="attack_unit")!=(origin==from) ||
            round<0 || select.I("BattleTurn")<0 || select.S("Phase")!="ContenderRound" || select.S("Phase")!=p.S("phase") ||
            select.P("BattleTurn").Value()!=p.S("battleTurn") || round.ToString()!=p.S("round") ||
            !PositiveId(battle) || !PositiveId(who) || p.S("target")!=select.S("Target") ||
            select.P("BattleGuid").Value()!=battle || select.P("Unit").Value()!=who ||
            from.ToString()!=p.S("from") || to.ToString()!=p.S("tileIndex") || w.Args.I("x")!=to%width ||
            w.Args.I("y")!=to/width || w.Args.S("action")!=op || w.Args.P("battleUnitId").Value()!=who ||
            w.Args.P("battleId").Value()!=battle)return null;
        (decimal own,decimal hp,string side,int other,J actor)? Read(J view,int here,bool after){
            var map=view.P("Map");
            if(!map.B("HexTilesIncluded") || !HasRows(view,"UnavailableSections") || view.List("UnavailableSections").Any() ||
                view.P("Military").List("ActiveBattles").Where(x=>x.P("BattleGuid").Value()==battle).ToArray() is not [var b])return null;
            var t=b.P("ViewerTurn");var report=b.P("Report");
            string role=t.S("OwnGroupRole");int attack=b.I("AttackerEmpireIndex"),defend=b.I("DefenderEmpireIndex");
            if(b.S("BattleState")!=(after && acknowledged?"ContenderRoundAcknowledge":"ContenderRound") || b.I("CurrentRound")!=round || b.I("ArenaSize")<=0 ||
                b.P("IsFinished").ValueKind!=JsonValueKind.False || !report.B("Available") || report.I("RoundCount")!=round ||
                report.S("SimulationBattleState")!=b.S("BattleState") || attack<0 || defend<0 || attack==defend ||
                t.I("EmpireIndex")!=seat || !t.B("OwnContenderVerified") || !t.B("PlayerControlEnabled") ||
                t.P("ForceAIControl").ValueKind!=JsonValueKind.False || role is not ("Attacker" or "Defender") ||
                t.S("ViewerRole")!=(seat==attack?"Attacker":seat==defend?"Defender":"Reinforcement") ||
                t.S("BattleState")!=b.S("BattleState") || t.I("CurrentTurn")!=select.I("BattleTurn") ||
                !HasRows(t,"VisibleArenaTiles"))return null;
            int tactical=t.List("BattleSightOnly").Count(x=>x.D()==to);
            int visible=t.List("VisibleArenaTiles").Count(x=>x.D()==to);
            var hex=map.List("ExploredHexTiles").Where(x=>x.I("TileIndex")==to).ToArray();
            bool Loc(J x,int i)=>x.I("Column")==i%width && x.I("Row")==i/width;
            if(tactical>1 || visible>1 || hex.Length>1 || tactical!=1 &&
                (visible!=1 || hex is not [var h] || !Loc(h,to) || h.S("VisibilityState")!="LiveVisible"))return null;
            bool Seen(J x)=>x.B("IsVisibleToViewer") && x.P("IsDead").ValueKind==JsonValueKind.False;
            bool Living(J x)=>Seen(x) && x.P("IsUndeployed").ValueKind==JsonValueKind.False && x.S("BattleUnitState")=="Deployed";
            // A dead own attacker can still be present, explicitly identified, at its attack origin.
            bool Self(J x)=>ownDeath && after
                ? x.B("IsVisibleToViewer") && x.B("IsDead") && x.S("BattleUnitState")=="Dead" &&
                  x.P("IsUndeployed").ValueKind==JsonValueKind.False && x.P("HealthRatio").D()==0
                : Living(x) && x.P("HealthRatio").D() is >0 and <=1;
            if(b.List("BattleUnits").Where(x=>x.I("TileIndex")==to && Seen(x)).ToArray() is not [var active] ||
                report.List("Units").Where(x=>x.I("TileIndex")==to && Living(x)).ToArray() is not [var cell] ||
                report.List("Units").Where(x=>x.P("BattleUnitGuid").Value()==who).ToArray() is not [var actor] ||
                !Loc(active,to) || !Loc(cell,to) || !Self(actor) || !Loc(actor,here) || actor.I("TileIndex")!=here ||
                actor.I("EmpireIndex")!=seat || actor.P("UnitGuid").Value()!=proof.P("OwnUnitGuid").Value() ||
                !PositiveId(actor.P("UnitGuid").Value()) || actor.P("HealthRatio").D() is not decimal own ||
                cell.P("HealthRatio").D() is not decimal hp || hp is <=0 or >1 || !MemoryName(cell.S("DefinitionName")) ||
                cell.P("UnitGuid").D()!=0 || cell.P("ArmyGuid").D()!=0 || cell.P("BattleUnitGuid").D()!=0 ||
                cell.P("ViewerTurn").Known())return null;
            int other=cell.I("EmpireIndex");
            string enemy=role=="Attacker"?"Defender":"Attacker";
            return other>=0 && other!=seat && other==active.I("EmpireIndex") &&
                (cell.S("VisibleGroupRole")==enemy || !cell.P("VisibleGroupRole").Known() &&
                other==(enemy=="Defender"?defend:attack)) && p.S("target")==$"visible:{other}:{cell.S("DefinitionName")}"
                ?(own,hp,role,other,actor):null;
        }
        if(Read(w.Before,from,false) is not {} start || Read(w.After,origin,true) is not {} end ||
            start.side!=end.side || start.other!=end.other || hit>=start.hp)return null;
        if(ownDeath){
            var x=start.actor;var y=end.actor;var a=x.P("ViewerTurn");var b=y.P("ViewerTurn");
            bool Counter(string name,string prior,int increment)=>a.I(name)>=0 && a.I(name)==proof.I(prior) &&
                (long)a.I(name)+increment==b.I(name);
            if(!PositiveId(x.P("ArmyGuid").Value()) || x.P("ArmyGuid").Value()!=y.P("ArmyGuid").Value() ||
                !MemoryName(x.S("DefinitionName")) || x.S("DefinitionName")!=y.S("DefinitionName") ||
                !Counter("AttackCount","PriorAttackCount",op=="attack_unit"?1:0) ||
                !Counter("MoveAttackCount","PriorMoveAttackCount",op=="move_attack"?1:0))return null;
        }
        return new(seat,start.other,first,last,from,to,origin,battle,who,start.side,round,start.own,end.own,start.hp,end.hp,hit,width,ownDeath);
    }
    void CheckContact(ActionWitness w,J ticket)
    {
        var comparison=ContactAtImpact(w,ticket);
        int rows=w.Body.Split("Visible HP at ").Length-1;
        int caution=w.Body.Split("The tile may hold a different unit.").Length-1;
        if(rows!=0 || caution!=0){
            bool correct=rows==1 && caution==1 && comparison!=null && w.Body.Contains(comparison.Text(),StringComparison.Ordinal);
            CheckValue("FeedbackFacts",w.T,w.Seat,w.Round,w.Frame,"Impact.CellReadingsQualified","yes",correct?"yes":"no",w.Delivery);
        }
        if(comparison==null)return;
        string op=w.Parameters.S("operation");
        CheckValue("ContactObservations",w.T,w.Seat,w.Round,w.Frame,op+".TwoVisibleCells",comparison.Text(),
            rows==1 && w.Body.Contains(comparison.Text(),StringComparison.Ordinal)?comparison.Text():"",
            w.Delivery??(rows==0?"NoCellLine":null));
        bool aligned=comparison.Before-comparison.After==comparison.Hit;
        CheckValue("ContactObservations",w.T,w.Seat,w.Round,w.Frame,op+".EventAndInterval",
            Number(comparison.Hit),Number(comparison.Before-comparison.After),aligned?"EqualAmounts":"SeparateInterval");
    }
}
