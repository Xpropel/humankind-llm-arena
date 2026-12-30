using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    // DiagnosticOnly. Never infer an enemy outcome from the actor, the ticket, or an empty cell.
    // The receiver has already checked the unique execution pair and both as-of view hashes.
    static string? OwnDirectAttackEndpoints(ActionWitness w,Check[] rows,SimulationWitness? a,SimulationWitness? b,
        string rule,TacticalGap facts)
    {
        bool lethal=rule=="NoSameClockDefender";
        string op=w.Parameters.S("operation");bool moving=op=="move_attack";
        if(moving && !lethal && (rule!="NoSameClockContactOwner" || facts.AfterVisibleLivingCell!=true ||
            facts.AcknowledgementBoundary!=false || ContactAtImpact(w,w.Primary) is not {ActorDied:false}))return null;
        if(!lethal && rule is not ("NoSameClockContactOwner" or "NoTwoVisibleContactReadings") ||
            !facts.ScopedPair || !facts.OwnCommandPair || facts.TargetOutsideMajorSeats!=true ||
            facts.HasSameClockOwnerPair!=false || facts.BeforeVisibleLivingCell!=true || a==null || b==null ||
            w.Kind!="battle_tactical" || w.Order!=(moving?"OrderBattleMoveAndAttack":"OrderBattleAttack") || !moving && op!="attack_unit")
            return null;
        var p=w.Parameters;var x=w.Primary;var arg=w.Args;var ma=w.Before.P("Meta");var mb=w.After.P("Meta");
        string field=lethal?"ObservedTargetDeath":"ObservedTargetImpact";
        var proof=x.P(field);var q=proof.P("Selection");
        string id=p.S("battleGuid"),who=p.S("battleUnitGuid"),member=proof.P("OwnUnitGuid").Value();
        int seat=w.Seat,first=ma.I("SandboxFrame"),origin=q.I("From"),tile=q.I("To"),round=q.I("Round"),turn=q.I("BattleTurn");
        int strike=proof.I("AttackOrigin");
        bool via=q.P("PenultimateTileIndex").Known();
        if(moving && (!BoundMovingSelection(w,q,strike,via) || strike==origin || strike==tile ||
            strike<0 || strike>=(long)a.Width*a.Height))return null;
        // A named approach is required for the new moving case. The two live
        // arena cells are authorized separately; an empty cell never proves a death.
        if(moving && lethal){
            if(!via || !UniqueKeys(proof) || !UniqueKeys(q) || proof.I("ObservedAtFrame")<=first ||
               facts.Category!="OwnerOutsideMajorSeats" || facts.AfterVisibleLivingCell!=false ||
               facts.AcknowledgementBoundary==null || VisibleOwner(p)<4 ||
               new[]{w.Before,w.After}.Any(v=>{
                   var panel=OneBattle(v,id);var turn=panel.P("ViewerTurn");
                   return !turn.B("RequireManualBattles") || turn.P("AutoDeploy").ValueKind!=JsonValueKind.False ||
                       !HasRows(turn,"VisibleArenaTiles") || !HasRows(turn,"BattleSightOnly") ||
                       turn.List("VisibleArenaTiles").Count(t=>t.D()==tile)!=1 ||
                       turn.List("BattleSightOnly").Any(t=>t.D()==tile) ||
                       v.P("Map").List("ExploredHexTiles").Where(h=>h.I("TileIndex")==tile).Take(2).ToArray() is not [var cell] ||
                       cell.I("Column")!=tile%a.Width || cell.I("Row")!=tile/a.Width || cell.S("VisibilityState")!="LiveVisible";
               }))return null;
            var earlier=OneBattle(w.Before,id);var later=OneBattle(w.After,id);
            if(!OwnMovingRoster(earlier,later,a,b,id,who,seat) ||
               earlier.List("BattleUnits").Where(t=>t.I("TileIndex")==tile).Take(2).ToArray() is not [var shown] ||
               shown.P("BattleSightOnly").ValueKind!=JsonValueKind.False || shown.S("State")!="Deployed" ||
               shown.P("OwnBattleUnitGuid").Known() || shown.P("CombatHealthRatio").D() is not (>0 and <=1) ||
               shown.S("DefinitionName")=="" || p.S("target")!=$"visible:{shown.I("EmpireIndex")}:{shown.S("DefinitionName")}" ||
               !earlier.P("Report").List("Units").Any(u=>u.I("TileIndex")==tile && u.B("IsVisibleToViewer") &&
                    u.P("HealthRatio").D()==shown.P("CombatHealthRatio").D()) ||
               later.List("BattleUnits").Any(u=>u.I("TileIndex")==tile) ||
               later.P("Report").List("Units").Any(u=>u.I("TileIndex")==tile))return null;
        }
        bool Flag(J j,string k,bool value)=>j.P(k).ValueKind==(value?JsonValueKind.True:JsonValueKind.False);
        bool Positive(J j,string k)=>j.P(k).ValueKind==JsonValueKind.Number && j.P(k).TryGetUInt64(out var n) && n>0;
        bool Sequence(J j,out long value){
            value=0;
            return j.P("SeatObservationSequence").ValueKind==JsonValueKind.Number &&
                j.P("SeatObservationSequence").TryGetInt64(out value) && value>0;
        }
        bool Good(string name)=>rows.Count(r=>r.Stage=="GameEffect" && r.Key==op+"."+name && r.Status=="Match" &&
            r.Turn==w.T && r.Seat==seat && r.Round==w.Round && r.Frame==w.Frame)==1;
        if(!new[]{"Intent","Order","Requested","Battle","Control","Actor","Contact","SameActor","OwnEvent",
            "SingleReceipt","Selection","NativeEvent"}.All(Good) || rows.Any(r=>r.Stage=="GameEffect" && r.Status!="Match") ||
            !(lethal?Good("Death") && proof.B("IsDead"):Good("Counts") && Good("Damage") && Good("Origin") &&
                proof.P("PrimaryAttackDamage").D()>=0 && proof.I("SelectionFrame")>=first &&
                proof.I("SelectionFrame")<=proof.I("ObservedAtFrame")) ||
            !UniqueKeys(x) || !UniqueKeys(p) || !UniqueKeys(arg) || !SuccessfulOrder(x) || x.I("OutcomeKind")!=1 || x.S("OrderType")!=w.Order ||
            x.S("ActionType")!=w.Kind || x.S("ActionId")=="" || x.S("ActionId")!=proof.S("ActionId") || proof.S("OrderType")!=w.Order ||
            x.EnumerateObject().Any(k=>k.Name!=field && k.Value.Known() &&
                (k.Name.StartsWith("Observed",StringComparison.Ordinal) || k.Name=="EngagementReceipt")) ||
            !WitnessPair(a,b,w.T,seat,first,w.Frame) || w.Frame!=mb.I("SandboxFrame") || (long)a.Width*a.Height>int.MaxValue ||
            first>proof.I("ObservedAtFrame") || proof.I("ObservedAtFrame")>w.Frame || !moving && strike!=origin ||
            origin<0 || origin>=a.Width*a.Height || tile<0 || tile>=a.Width*a.Height || origin==tile ||
            !Positive(q,"BattleGuid") || q.P("BattleGuid").Value()!=id || !Positive(q,"Unit") || q.P("Unit").Value()!=who ||
            !Positive(proof,"OwnUnitGuid") || q.S("GameId")=="" || q.S("LoadId")=="" || q.I("Viewer")!=seat || q.I("Turn")!=w.T ||
            q.S("Phase")!="ContenderRound" || p.S("phase")!=q.S("Phase") || round<0 || p.S("round")!=round.ToString() ||
            turn<0 || p.S("battleTurn")!=turn.ToString() || origin.ToString()!=p.S("from") || tile.ToString()!=p.S("tileIndex") ||
            q.S("Target")!=p.S("target") || q.I("ReservePosition")!=0 ||
            !moving && (via || p.P("penultimateTileIndex").Known() || arg.P("penultimateTileIndex").Known()) || arg.S("action")!=op ||
            arg.P("battleId").Value()!=id || arg.P("battleUnitId").Value()!=who || arg.I("x")!=tile%a.Width || arg.I("y")!=tile/a.Width ||
            !Positive(ma,"EmpireGuid") || !SameData(ma.P("EmpireGuid"),mb.P("EmpireGuid")) ||
            ma.S("BridgeVersion")=="" || ma.S("BridgeVersion")!=mb.S("BridgeVersion") ||
            ma.I("NumberOfMajorEmpires")<=seat || mb.I("NumberOfMajorEmpires")!=ma.I("NumberOfMajorEmpires") ||
            VisibleOwner(p)<ma.I("NumberOfMajorEmpires") || !Sequence(ma,out long seq) || !Sequence(mb,out long lastSeq) || lastSeq<=seq ||
            Stamp(ma,"CapturedAtUtc") is not {} start || Stamp(mb,"CapturedAtUtc") is not {} end || start>=end)return null;
        var old=OneBattle(w.Before,id);var next=OneBattle(w.After,id);
        string role=old.At("ViewerTurn.OwnGroupRole").Value();
        int attack=old.I("AttackerEmpireIndex"),defend=old.I("DefenderEmpireIndex");
        if(attack<0 || defend<0 || attack==defend || role is not ("Attacker" or "Defender") ||
            seat==attack && role!="Attacker" || seat==defend && role!="Defender" ||
            OwnVisibleContact(w.Before,old,seat,VisibleOwner(p),tile)!=true ||
            old.P("Report").List("Units").Where(u=>u.I("TileIndex")==tile && u.B("IsVisibleToViewer") &&
                Flag(u,"IsDead",false) && Flag(u,"IsUndeployed",false)).Take(2).ToArray() is not [var selected] ||
            !MemoryName(selected.S("DefinitionName")) || p.S("target")!=$"visible:{selected.I("EmpireIndex")}:{selected.S("DefinitionName")}" ||
            (selected.P("VisibleGroupRole").Known()?selected.S("VisibleGroupRole")!=(role=="Attacker"?"Defender":"Attacker"):
                selected.I("EmpireIndex")!=(role=="Attacker"?defend:attack)))return null;
        bool Endpoint(J v,J group,SimulationWitness s,bool after,out J actor){
            actor=default;
            var m=v.P("Meta");var report=group.P("Report");var view=group.P("ViewerTurn");
            var native=Identified(s.Actual,"Battles",id);var controls=native.P("Controls");var unit=Identified(native,"Units",who);
            string phase=group.S("BattleState");
            if(m.S("GameId")!=q.S("GameId") || m.S("LoadId")!=q.S("LoadId") || m.I("Turn")!=w.T || m.I("EmpireIndex")!=seat ||
                m.I("WorldWidth")!=a.Width || m.I("WorldHeight")!=a.Height || m.P("WorldSeed").Known() || !m.B("IsAlive") ||
                !HasRows(v,"UnavailableSections") || v.List("UnavailableSections").Any() || !UniqueKeys(m) || !UniqueKeys(group) ||
                group.I("AttackerEmpireIndex")!=attack || group.I("DefenderEmpireIndex")!=defend || !Flag(group,"IsFinished",false) ||
                group.I("CurrentRound")!=round || phase!="ContenderRound" && (!after || phase!="ContenderRoundAcknowledge") ||
                !report.B("Available") || report.I("RoundCount")!=round || report.S("SimulationBattleState")!=phase ||
                view.I("EmpireIndex")!=seat || view.I("CurrentTurn")!=turn || view.S("BattleState")!=phase ||
                !view.B("OwnContenderVerified") || view.S("OwnGroupRole")!=role || !view.B("PlayerControlEnabled") ||
                view.S("ViewerRole")!=(seat==attack?"Attacker":seat==defend?"Defender":"Reinforcement") || !Flag(view,"ForceAIControl",false) ||
                s.Actual.I("CommandReadback")!=1 || !s.NativeSha256.Same(Digest(s.Actual.GetRawText())) || !UniqueKeys(native) || !OwnCommandState(native,controls,seat) ||
                controls.I("Turn")!=turn || controls.B("Automatic") || native.S("Role")!=role || native.I("Round")!=round ||
                native.S("State")!=phase || !HasRows(native,"Units") || !UniquePositive(native.List("Units").Select(u=>u.P("Id").Value())) ||
                !after && (!controls.B("Acting") || group.I("EmpirePlayingIndex")!=seat) ||
                report.List("Units").Where(u=>u.P("BattleUnitGuid").Value()==who || u.P("UnitGuid").Value()==member)
                    .Take(2).ToArray() is not [var own])return false;
            int here=after?strike:origin;
            bool dead=after && own.B("IsDead");
            string state=dead?"Dead":"Deployed";
            if(report.List("Units").Count(u=>u.I("TileIndex")==here && u.B("IsVisibleToViewer") &&
                    Flag(u,"IsDead",false) && Flag(u,"IsUndeployed",false))!=(dead?0:1) ||
                !Positive(own,"BattleUnitGuid") || !Positive(own,"UnitGuid") || !Positive(own,"ArmyGuid") ||
                own.P("BattleUnitGuid").Value()!=who || own.P("UnitGuid").Value()!=member || own.I("EmpireIndex")!=seat ||
                !own.B("IsVisibleToViewer") || !Flag(own,"IsDead",dead) || !Flag(own,"IsUndeployed",false) ||
                own.S("BattleUnitState")!=state || own.I("TileIndex")!=here || own.I("Column")!=here%a.Width || own.I("Row")!=here/a.Width ||
                own.P("HealthRatio").D() is not decimal hp || (dead?hp!=0:hp is <=0 or >1) ||
                !Positive(unit,"Id") || unit.S("State")!=state || TileOf(unit,s)!=here || unit.I("UnitHealth")!=hp*s.Scale ||
                native.List("Units").Count(u=>u.S("State")=="Deployed" && TileOf(u,s)==here)!=(dead?0:1) ||
                after && !lethal && (!Flag(proof,"OwnIsDead",dead) || !Good("OwnState")))return false;
            actor=own;return true;
        }
        if(!Endpoint(w.Before,old,a,false,out var u) || !Endpoint(w.After,next,b,true,out var v) ||
            !MemoryName(u.S("DefinitionName")) || u.S("DefinitionName")!=v.S("DefinitionName") ||
            !SameData(u.P("ArmyGuid"),v.P("ArmyGuid")))return null;
        var prev=u.P("ViewerTurn");var last=v.P("ViewerTurn");
        bool Count(string name,int n)=>prev.I(name)>=0 && (long)prev.I(name)+n==last.I(name) &&
            (lethal || proof.I("Prior"+name)==prev.I(name));
        if(!Count("AttackCount",moving?0:1) || !Count("MoveAttackCount",moving?1:0) || !lethal &&
            (selected.P("HealthRatio").D() is not decimal hp || proof.P("PrimaryAttackDamage").D() is not decimal damage || damage>=hp))return null;
        if(moving)return v.B("IsDead")?null:"OwnActorDeployedAtNewAttackOrigin";
        return v.B("IsDead")?"OwnActorDeadAtOrigin":"OwnActorDeployedAtOrigin";
    }
    // Only the selected member has a different observed endpoint. Previous
    // actions by other members may be nonzero; their counts must not change.
    static bool OwnMovingRoster(J first,J last,SimulationWitness a,SimulationWitness b,string id,string who,int seat)
    {
        Dictionary<string,(string Member,string Army,int Tile,int Direct,int Move,int Kills)> before=[];
        bool Read(J panel,SimulationWitness s,bool after){
            var rows=panel.P("Report").List("Units").Where(u=>u.I("EmpireIndex")==seat).ToArray();
            var group=Identified(s.Actual,"Battles",id);
            if(rows.Length==0 || rows.Length!=group.List("Units").Count() ||
                !UniquePositive(rows.Select(u=>u.P("BattleUnitGuid").Value())) ||
                !UniquePositive(rows.Select(u=>u.P("UnitGuid").Value())))return false;
            var cells=new HashSet<int>();
            foreach(var row in rows){
                string key=row.P("BattleUnitGuid").Value(),member=row.P("UnitGuid").Value(),army=row.P("ArmyGuid").Value();
                var native=Identified(group,"Units",key);int tile=TileOf(native,s);
                var v=row.P("ViewerTurn");int attack=v.I("AttackCount"),move=v.I("MoveAttackCount"),kills=row.I("UnitsKilled");
                if(!PositiveId(army) || tile<0 || !cells.Add(tile) || native.S("State")!="Deployed" ||
                    row.I("TileIndex")!=tile || row.I("Column")!=tile%s.Width || row.I("Row")!=tile/s.Width ||
                    row.S("BattleUnitState")!="Deployed" || !row.B("IsVisibleToViewer") ||
                    row.P("IsDead").ValueKind!=JsonValueKind.False || row.P("IsUndeployed").ValueKind!=JsonValueKind.False ||
                    attack<0 || move<0 || kills<0)return false;
                if(!after){before.Add(key,(member,army,tile,attack,move,kills));continue;}
                if(!before.Remove(key,out var prior) || (prior.Member,prior.Army,prior.Direct)!=(member,army,attack) ||
                    (key==who?tile==prior.Tile || (long)prior.Move+1!=move || (long)prior.Kills+1!=kills:
                     (prior.Tile,prior.Move,prior.Kills)!=(tile,move,kills)))return false;
            }
            return true;
        }
        return Read(first,a,false) && before.ContainsKey(who) && Read(last,b,true) && before.Count==0;
    }
}
