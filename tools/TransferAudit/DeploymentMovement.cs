using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    // Only a new typed deployment observation may close a placement. Plain round moves retain their own guard.
    static bool DeploymentEvent(ActionWitness w,J ticket)
    {
        var p=w.Parameters;var arg=w.Args;var move=ticket.P("ObservedBattleMove");var q=move.P("Selection");
        var d=move.P("Deployment");var a=w.Before.P("Meta");var z=w.After.P("Meta");
        string id=p.S("battleGuid"),unit=p.S("battleUnitGuid"),team=d.S("OwnGroupRole");
        int width=a.I("WorldWidth"),height=a.I("WorldHeight"),actor=w.Seat,turn=w.T;
        int from=q.I("From"),to=q.I("To"),round=q.I("Round"),battleTurn=q.I("BattleTurn");
        static bool Number(J row,string key,int n)=>row.P(key).ValueKind==JsonValueKind.Number &&
            row.P(key).TryGetInt32(out int value) && value==n;
        static bool Positive(J row,string key)=>row.P(key).ValueKind==JsonValueKind.Number &&
            row.P(key).TryGetUInt64(out ulong value) && value>0;
        static bool Flag(J j,string key,bool b)=>j.P(key).ValueKind==(b?JsonValueKind.True:JsonValueKind.False);
        if (!UniqueKeys(ticket) || !UniqueKeys(arg) || !UniqueKeys(p) || !w.Primary.Known() || !SameData(w.Primary,ticket) ||
            w.Kind!="battle_tactical" || w.Order!="OrderBattleMove" || !SuccessfulOrder(ticket) || ticket.I("OutcomeKind")!=1 ||
            ticket.S("ActionId")=="" || ticket.S("ActionId")!=move.S("ActionId") || ticket.S("ActionType")!=w.Kind ||
            ticket.S("OrderType")!=w.Order || move.S("OrderType")!=w.Order ||
            ticket.EnumerateObject().Any(k=>k.Name!="ObservedBattleMove" &&
                (k.Name.StartsWith("Observed",StringComparison.Ordinal) || k.Name=="EngagementReceipt") && k.Value.Known()) ||
            p.S("operation")!="move_unit" || p.S("phase")!="Deployment" || p.S("target")!="open" ||
            p.EnumerateObject().Count()!=9 || arg.S("action")!="move_unit" || arg.P("battleUnitId").Value()!=unit ||
            arg.P("battleId").Value()!=id || arg.EnumerateObject().Count()!=5 ||
            d.S("EventType")!="UnitTeleport" || d.I("EmpireIndex")!=actor || team is not ("Attacker" or "Defender") ||
            actor<0 || turn<=0 || width<=0 || height<=0 || (long)width*height>int.MaxValue ||
            q.I("Viewer")!=actor || q.I("Turn")!=turn || q.S("GameId")=="" || q.S("LoadId")=="" ||
            !Positive(q,"BattleGuid") || !Positive(q,"Unit") || !Positive(move,"OwnUnitGuid") ||
            q.P("BattleGuid").Value()!=id || q.P("Unit").Value()!=unit || q.S("Target")!="open" ||
            q.S("Phase")!="Deployment" || q.I("ReservePosition")!=0 || q.P("PenultimateTileIndex").Known() ||
            round< -1 || !Number(q,"Round",round) || round.ToString()!=p.S("round") ||
            battleTurn<0 || battleTurn.ToString()!=p.S("battleTurn") ||
            from<0 || to<0 || from==to || from>=width*height || to>=width*height || from.ToString()!=p.S("from") ||
            to.ToString()!=p.S("tileIndex") || move.I("DestinationTile")!=to || arg.I("x")!=to%width || arg.I("y")!=to/width)return false;
        long Obs(J j,string key)=>j.P(key).ValueKind==JsonValueKind.Number && j.P(key).TryGetInt64(out long n)?n:-1;
        long first=Obs(a,"SeatObservationSequence"),chosen=Obs(d,"SelectionObservation"),last=Obs(z,"SeatObservationSequence");
        int f=a.I("SandboxFrame"),g=z.I("SandboxFrame"),s=move.I("SelectionFrame"),e=move.I("ObservedAtFrame");
        if (f<0 || g!=w.Frame || s<f || s>=g || e<s || e>g || first<=0 || chosen<first || chosen>=last ||
            Stamp(a,"CapturedAtUtc") is not {} start || Stamp(z,"CapturedAtUtc") is not {} end ||
            Stamp(d,"SelectionCapturedAtUtc") is not {} selected || selected<start || selected>=end ||
            (chosen==first ? selected!=start || s!=f : selected<=start) ||
            !SameData(a.P("WorldWrap"),z.P("WorldWrap")) || !IsReadyFlag(a,"WorldWrap") ||
            !Positive(a,"EmpireGuid") || !SameData(a.P("EmpireGuid"),z.P("EmpireGuid")) ||
            a.S("BridgeVersion")=="" || a.S("BridgeVersion")!=z.S("BridgeVersion"))return false;

        bool Endpoint(J v,bool after,out J member,out J battle){
            member=default;battle=OneBattle(v,id);
            var m=v.P("Meta");var t=battle.P("ViewerTurn");var report=battle.P("Report");
            int attacking=battle.I("AttackerEmpireIndex"),defending=battle.I("DefenderEmpireIndex");
            if (m.I("Turn")!=turn || m.I("EmpireIndex")!=actor || m.S("GameId")!=q.S("GameId") || m.S("LoadId")!=q.S("LoadId") ||
                m.I("WorldWidth")!=width || m.I("WorldHeight")!=height || !m.B("IsAlive") || m.P("WorldSeed").Known() ||
                !HasRows(v,"UnavailableSections") || v.List("UnavailableSections").Any() || !v.P("Map").B("HexTilesIncluded") ||
                !battle.Known() || !UniqueKeys(battle) || battle.S("BattleState")!="Deployment" || !Flag(battle,"IsFinished",false) ||
                battle.I("ArenaSize")<=0 || !Number(battle,"CurrentRound",round) || !Number(report,"RoundCount",round) ||
                !report.B("Available") || report.S("SimulationBattleState")!="Deployment" || !HasRows(report,"Units") ||
                !HasRows(battle,"BattleUnits") || t.I("EmpireIndex")!=actor || t.S("OwnGroupRole")!=team ||
                !t.B("OwnContenderVerified") || !t.B("PlayerControlEnabled") || !Flag(t,"ForceAIControl",false) ||
                !Flag(t,"AutoDeploy",false) || !Flag(t,"DeploymentReady",false) || t.S("BattleState")!="Deployment" ||
                t.I("CurrentTurn")!=battleTurn || attacking==defending ||
                t.S("ViewerRole")!=(actor==attacking?"Attacker":actor==defending?"Defender":"Reinforcement"))return false;
            var units=report.List("Units").Where(u=>u.P("BattleUnitGuid").Value()==unit || u.P("UnitGuid").Value()==move.P("OwnUnitGuid").Value()).ToArray();
            if(units is not [var row] || !Positive(row,"BattleUnitGuid") || !Positive(row,"UnitGuid") ||
                row.P("BattleUnitGuid").Value()!=unit || row.P("UnitGuid").Value()!=move.P("OwnUnitGuid").Value() ||
                row.I("EmpireIndex")!=actor || row.I("TileIndex")!=(after?to:from) || row.I("TileIndex")!=row.I("Row")*width+row.I("Column") ||
                row.I("Column")!=row.I("TileIndex")%width || !row.B("IsVisibleToViewer") || !Flag(row,"IsDead",false) ||
                !Flag(row,"IsUndeployed",false) || row.S("BattleUnitState")!="Deployed" || !row.P("ViewerTurn").Known())return false;
            foreach(int tile in new[]{from,to}){
                int tactical=t.List("BattleSightOnly").Count(x=>x.D()==tile),seen=t.List("VisibleArenaTiles").Count(x=>x.D()==tile);
                if(t.List("ViewerDeploymentTiles").Count(x=>x.D()==tile)!=1 || tactical+seen!=1)return false;
                if(tactical==0){
                    var world=v.P("Map").List("ExploredHexTiles").Where(h=>h.I("TileIndex")==tile).ToArray();
                    if(world is not [var h] || h.S("VisibilityState")!="LiveVisible" || h.I("Column")!=tile%width || h.I("Row")!=tile/width)return false;
                }
                bool Here(J u)=>u.B("IsVisibleToViewer") && !u.B("IsDead") && u.I("TileIndex")==tile;
                bool occupied=tile==(after?to:from);
                var cells=battle.List("BattleUnits").Where(Here).ToArray();
                if(report.List("Units").Count(u=>Here(u) && !u.B("IsUndeployed"))!=(occupied?1:0) ||
                    cells.Length>(occupied?1:0) || occupied && tactical==0 && cells.Length!=1 || cells.Any(u=>u.I("EmpireIndex")!=actor))return false;
            }
            member=row;return true;
        }
        return Endpoint(w.Before,false,out var x,out var pre) && Endpoint(w.After,true,out var y,out var post) &&
            x.S("DefinitionName")!="" && x.S("DefinitionName")==y.S("DefinitionName") &&
            SameData(x.P("ArmyGuid"),y.P("ArmyGuid")) && pre.I("AttackerEmpireIndex")==post.I("AttackerEmpireIndex") &&
            pre.I("DefenderEmpireIndex")==post.I("DefenderEmpireIndex");
    }

    static TargetAssessment AttributedMovement(ActionWitness w,SimulationWitness a,SimulationWitness b,Check[] rows)
    {
        var p=w.Parameters;var ticket=w.Primary;
        var traces=rows.Where(c=>c.Stage=="NativeMoveEvent" && c.Key=="move_unit.Attribution" &&
            c.Seat==w.Seat && c.Turn==w.T && c.Round==w.Round && c.Frame==w.Frame).ToArray();
        bool seen=traces is [{Status:"Match"}];
        if(p.S("phase")!="Deployment"){
            if(ticket.At("ObservedBattleMove.Deployment").Known())return Observed(false,"UnexpectedDeploymentEvent");
            return BattleDestination(p,a,b,seen);
        }
        if(!ticket.P("ObservedBattleMove").Known())return BattleDestination(p,a,b,false);
        if(!seen || !DeploymentEvent(w,ticket))return Observed(false,"UnboundDeploymentEvent");
        if(!WitnessPair(a,b,w.T,w.Seat,w.Before.P("Meta").I("SandboxFrame"),w.Frame))
            return Unread("NoScopedSimulationPair");
        bool Native(SimulationWitness sample,J view){
            var own=Identified(sample.Actual,"Battles",p.S("battleGuid"));var t=own.P("Controls");
            return sample.Width==view.P("Meta").I("WorldWidth") && sample.Height==view.P("Meta").I("WorldHeight") &&
                sample.Actual.I("CommandReadback")==1 && OwnCommandState(own,t,w.Seat) &&
                t.S("Role")==ticket.At("ObservedBattleMove.Deployment").S("OwnGroupRole") &&
                t.P("Turn").Value()==p.S("battleTurn") && t.P("Deployment").ValueKind==JsonValueKind.False &&
                t.P("Automatic").ValueKind==JsonValueKind.False;
        }
        if(!Native(a,w.Before) || !Native(b,w.After))return Unread("NoDeploymentCommandPair");
        return BattleDestination(p,a,b,true);
    }
}
