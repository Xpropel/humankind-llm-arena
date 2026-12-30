using System;
using System.Linq;
using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    // Explanatory evidence only. No observation, outcome, target, gate, score or receipt is updated.
    internal sealed record TacticalGap(
        string Category,bool ScopedPair,bool OwnCommandPair,bool? TargetOutsideMajorSeats,
        bool? HasSameClockOwnerPair,bool? BeforeVisibleLivingCell,bool? AfterVisibleLivingCell,
        bool? AcknowledgementBoundary,bool? MovementEventSupplied)
    {
        [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
        public string? OwnActorOnly {get;init;}
        [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
        public string? OwnReportEvent {get;init;}
        [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
        public string? OwnRoundFlags {get;init;}
        [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
        public SharedAttackIndex? OwnEventIndex {get;init;}
    }

    static J OneBattle(J view,string battle) =>
        view.At("Military.ActiveBattles").ValueKind==JsonValueKind.Array &&
        view.P("Military").List("ActiveBattles").Where(b=>b.P("BattleGuid").Value()==battle).Take(2).ToArray()
        is [var only]?only:default;

    // Never fetches another seat's view or a unit at a non-visible cell.
    // Returns true only for a visible living contact in both of this player's projections.
    // Two true values do not identify the same unit over time.
    static bool? OwnVisibleContact(J v,J b,int seat,int owner,int tile)
    {
        var m=v.P("Meta");var turn=b.P("ViewerTurn");var report=b.P("Report");
        int width=m.I("WorldWidth"),height=m.I("WorldHeight");
        if(width<=0 || height<=0 || tile<0 || tile>=(long)width*height || seat<0 || owner<0 || owner==seat ||
            m.I("EmpireIndex")!=seat || m.P("WorldSeed").Known() || !HasRows(v,"UnavailableSections") ||
            v.List("UnavailableSections").Any() || turn.I("EmpireIndex")!=seat || !turn.B("OwnContenderVerified") ||
            !b.Known() || !report.B("Available") || !HasRows(b,"BattleUnits") || !HasRows(report,"Units") ||
            !HasRows(turn,"VisibleArenaTiles") || !v.At("Map.HexTilesIncluded").ValueKind.Equals(JsonValueKind.True))return null;
        int tactical=turn.List("BattleSightOnly").Count(x=>x.D()==tile);
        int seen=turn.List("VisibleArenaTiles").Count(x=>x.D()==tile);
        bool Here(J x)=>x.I("TileIndex")==tile && x.I("Column")==tile%width && x.I("Row")==tile/width;
        var hex=v.P("Map").List("ExploredHexTiles").Where(x=>x.I("TileIndex")==tile).Take(2).ToArray();
        if(tactical>1 || seen>1 || hex.Length>1)return null;
        if(tactical!=1 && (seen!=1 || hex is not [var h] || !Here(h) || h.S("VisibilityState")!="LiveVisible"))return false;
        bool Visible(J x)=>x.B("IsVisibleToViewer") && x.I("TileIndex")==tile && x.P("IsDead").ValueKind==JsonValueKind.False;
        var active=b.List("BattleUnits").Where(Visible).Take(2).ToArray();
        var living=report.List("Units").Where(x=>Visible(x) && x.P("IsUndeployed").ValueKind==JsonValueKind.False &&
            x.S("BattleUnitState")=="Deployed").Take(2).ToArray();
        if(active.Length>1 || living.Length>1)return null;
        return active is [var a] && living is [var y] && Here(a) && Here(y) && a.I("EmpireIndex")==owner &&
            y.I("EmpireIndex")==owner && y.P("HealthRatio").D() is >0 and <=1 &&
            y.P("UnitGuid").D()==0 && y.P("ArmyGuid").D()==0 && y.P("BattleUnitGuid").D()==0 && !y.P("ViewerTurn").Known();
    }

    static int VisibleOwner(J p)
    {
        string[] split=p.S("target").Split(':',3);
        return split is ["visible",_,{Length:>0}] && int.TryParse(split[1],out int i) && i>=0 &&
            i.ToString()==split[1] ? i : -1;
    }

    static TacticalGap ExplainTactical(bool applied,string rule,int t,int seat,J p,J before,J after,J ticket,
        SimulationWitness? a,SimulationWitness? b)
    {
        TacticalGap None(string label)=>new(label,false,false,null,null,null,null,null,null);
        if(!applied)return None("PendingOrNotApplied");
        var first=before.P("Meta");var last=after.P("Meta");
        int f=first.I("SandboxFrame"),g=last.I("SandboxFrame");
        if(!PositiveId(p.S("battleGuid")) || t<=0 || seat<0 || f<0 || g<=f ||
            first.I("EmpireIndex")!=seat || last.I("EmpireIndex")!=seat || first.I("Turn")!=t || last.I("Turn")!=t ||
            first.S("GameId")=="" || first.S("LoadId")=="" || first.S("GameId")!=last.S("GameId") ||
            first.S("LoadId")!=last.S("LoadId") || first.P("WorldSeed").Known() || last.P("WorldSeed").Known())
            return None("UnboundActorView");
        bool pair=a!=null && b!=null && WitnessPair(a,b,t,seat,f,g);
        string id=p.S("battleGuid");
        bool Channel(SimulationWitness s)=>s.Actual.I("CommandReadback")==1 &&
            Identified(s.Actual,"Battles",id) is var group && OwnCommandState(group,group.P("Controls"),seat);
        bool commands=pair && Channel(a!) && Channel(b!);
        int n=first.I("NumberOfMajorEmpires"),peer=VisibleOwner(p);
        bool? outside=null,ownerPair=null,atStart=null,atEnd=null,changed=null,eventSupplied=null;
        string op=p.S("operation");
        if(op is "attack_unit" or "move_attack" && peer>=0 && peer!=seat &&
            int.TryParse(p.S("tileIndex"),out int tile) && tile>=0){
            var old=OneBattle(before,id);var now=OneBattle(after,id);
            if(n>0 && last.I("NumberOfMajorEmpires")==n && seat<n)outside=peer>=n;
            if(pair)ownerPair=OpposingInput(a!,peer).Known() && OpposingInput(b!,peer).Known();
            atStart=OwnVisibleContact(before,old,seat,peer,tile);
            atEnd=OwnVisibleContact(after,now,seat,peer,tile);
            if(old.Known() && now.Known())changed=old.S("BattleState")=="ContenderRound" &&
                now.S("BattleState")=="ContenderRoundAcknowledge" &&
                old.I("CurrentRound")>=0 && old.I("CurrentRound")==now.I("CurrentRound");
        }
        if(op=="move_unit")eventSupplied=ticket.P("ObservedBattleMove").Known();
        // Each label states only what was observed, never that this is the sole reason for non-closure.
        string category=rule switch {
            "NoScopedSimulationPair" when !pair => "MissingScopedPair",
            "NoCommandChannel" when pair && !commands => "NoNativeCommandState",
            "DeploymentPositionsNoAttributedEvent" when pair && p.S("phase")=="Deployment" && eventSupplied==false
                => "PlacementWithoutEvent",
            "NoAttributedMovementEvent" when pair && p.S("phase")=="ContenderRound" && eventSupplied==false
                => "MoveWithoutEvent",
            "NoTwoVisibleContactReadings" when atStart==true && atEnd==true && changed==true
                => "TwoVisibleCellsAcrossAcknowledgement",
            "NoSameClockContactOwner" or "NoSameClockDefender" when pair && outside==true && ownerPair==false
                => "OwnerOutsideMajorSeats",
            _ => "NoFurtherDiagnosis"
        };
        return new(category,pair,commands,outside,ownerPair,atStart,atEnd,changed,eventSupplied);
    }
}
