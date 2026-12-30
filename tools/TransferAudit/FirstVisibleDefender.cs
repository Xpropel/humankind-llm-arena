using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    // The native attacker sample covers our formation, battle and sight masks.
    // Only the player's current roster, report and map identify a visible defender.
    // Keep the original receipt checks and the separate confirmation chain unchanged.
    sealed record DefenderReading(ApproachScope Scope,ApproachPair Pair,string Battle,ApproachPoint Point,int Revision);
    readonly Dictionary<(int Seat,string Receipt),(int Frame,DefenderReading? Reading)> defenderFirst=[];

    void NoteFirstDefender(J view,J battle,OwnFight sight)
    {
        if(live || preparation || !Guid.TryParseExact(sight.Receipt,"N",out var token) || token==Guid.Empty)return;
        var key=(sight.Seat,sight.Receipt);
        bool seen=defenderFirst.TryGetValue(key,out var old);
        if(seen && old.Frame<sight.Frame)return;
        // The first frame stays unknown on missing evidence, even if a later view is clear.
        if(seen && old.Frame==sight.Frame && old.Reading==null)return;
        var read=ReadFirstDefender(view,battle,sight);
        if(seen && old.Frame==sight.Frame && old.Reading is {} prior && read!=null){
            var a=prior.Point;var b=read.Point;
            // Two observation numbers of one sample never count as two native readings.
            if(prior.Scope!=read.Scope || prior.Pair!=read.Pair || prior.Battle!=read.Battle ||
               prior.Revision!=read.Revision || a.Began!=b.Began || a.Site!=b.Site ||
               !a.Members.SequenceEqual(b.Members) || !a.Participants.SequenceEqual(b.Participants) ||
               a.Observation.CompareTo(b.Observation)!=a.Captured.CompareTo(b.Captured))read=null;
            else if(a.Observation<=b.Observation)read=prior;
        }
        defenderFirst[key]=(sight.Frame,read);
    }

    DefenderReading? ReadFirstDefender(J view,J b,OwnFight z)
    {
        var m=view.P("Meta");var f=view.P("Military");var report=b.P("Report");
        if(!z.Bound || z.State!="Confirmation" || z.Turn<=0 || z.Seat<0 || z.Frame<0 ||
           m.S("BridgeVersion")!="0.6.20" || m.S("GameId")!=game || m.S("LoadId")!=load || game=="" || load=="" ||
           JoinedNumber(m.P("EmpireGuid"))=="" || !IsReadyFlag(m,"WorldWrap") ||
           m.P("WorldSeed").Known() || b.S("BattleType")!="Normal" || b.I("ViewerBattleSlot")!=0 ||
           !PositiveId(z.Target) || z.Army==z.Target || z.Battle==z.Target || z.Battle==z.Army ||
           JoinedNumber(b.P("AttackerMainArmyGuid"))!=z.Army || JoinedNumber(b.P("DefenderMainArmyGuid"))!=z.Target ||
           !HasRows(b,"Reinforcements") || b.List("Reinforcements").Any(r=>r.ValueKind!=JsonValueKind.Object ||
               r.P("ArmyGuid").Value()==z.Target || r.P("ArmyGuid").Value()==z.Army) ||
           !revisions.TryGetValue((z.Turn,z.Frame),out var samples))return null;

        // Neither a candidate for reinforcement nor the opposing empire alone selects a main army.
        var own=JoinedOne(f,"OwnArmies","ArmyGuid",z.Army);
        var foe=JoinedOne(f,"VisibleForeignArmies","ArmyGuid",z.Target);
        int from=own.I("TileIndex"),to=foe.I("TileIndex"),width=m.I("WorldWidth"),height=m.I("WorldHeight");
        bool Group(string side,int leader,string main){
            var group=report.P(side);
            return group.S("Role")==side && group.I("LeaderEmpireIndex")==leader &&
                JoinedNumber(group.P("ArmyGuid"))==main;
        }
        if(!FieldNeighbor(from,to,width,m.B("WorldWrap")) || height<=0 || (long)width*height>int.MaxValue ||
           own.I("OwnerEmpireIndex")!=z.Seat || own.I("ViewerBattleSlot")!=0 ||
           !FieldFalse(own.P("OwnCondition"),"HasGoToAction") || own.P("GoToDestinationTileIndex").Known() ||
           foe.P("IsInvisible").ValueKind is not (JsonValueKind.False or JsonValueKind.Null) ||
           f.List("OwnArmies").Count(x=>x.I("TileIndex")==from)!=1 ||
           f.List("OwnArmies").Any(x=>x.I("TileIndex")==to) || f.List("VisibleForeignArmies").Any(x=>x.I("TileIndex")==from) ||
           b.I("BattleColumn")!=from%width || b.I("BattleRow")!=from/width ||
           report.I("AttackerTileIndex")!=from || report.I("DefenderTileIndex")!=to ||
           report.I("AttackerEmpireIndex")!=z.Seat || report.I("DefenderEmpireIndex")!=z.Peer ||
           !Group("Attacker",z.Seat,z.Army) || !Group("Defender",z.Peer,z.Target))return null;

        // ReadView calls this before CompareSample. Use the same independent as-of selector,
        // never ReferenceAt (it records checks), a later revision or the other side's sample.
        int index=RevisionFor(samples,Stamp(m,"CapturedAtUtc"));
        if(index<0)return null;
        var raw=samples[index];
        if(raw.I("One")<=0 || raw.List("Seats").Where(s=>s.I("Seat")==z.Seat).ToArray() is not [var me] ||
           !me.B("IsAlive") || me.P("Simulation").ValueKind!=JsonValueKind.Object)return null;
        var sim=me.P("Simulation");
        var scope=new ApproachScope(z.Turn,z.Seat,game,load,JoinedNumber(m.P("EmpireGuid")),
            m.S("BridgeVersion"),width,height,raw.I("One"),m.B("WorldWrap"));
        var pair=new ApproachPair(z.Army,z.Target,z.Peer,to,z.Receipt);
        var source=new SimulationWitness(z.Turn,z.Seat,z.Frame,width,height,scope.Scale,sim,Digest(sim.GetRawText()),raw);
        if(ApproachAt(view,source,samples,scope,pair,z.Battle,false) is not {Marker:true} point)return null;
        return new(scope,pair,z.Battle,point,index);
    }

    string FirstVisibleDefender(PendingFight q,OwnFight? first,OwnFight[] hit)
    {
        if(first==null || !PositiveId(q.Target) || first.Turn!=q.Turn || !LaterFight(q,first) ||
           !defenderFirst.TryGetValue((q.Seat,q.Receipt),out var frame) || frame.Frame!=first.Frame ||
           frame.Reading is not {} read || first.Target!=read.Pair.Contact || read.Battle!=first.Battle ||
           hit.Any(x=>x.Turn!=q.Turn || x.Target is not ("" or "0") && x.Target!=first.Target) ||
           sightings.Any(x=>x.Seat==q.Seat && x.Battle==first.Battle && x.Receipt!=q.Receipt) ||
           approachLegs.Where(l=>l.Battle=="" && l.Scope.Seat==q.Seat &&
               l.Pair.Token==q.Receipt).Take(2).ToArray() is not [var move] ||
           move.Scope!=read.Scope || move.Round!=q.Round || move.End.Frame!=q.Frame ||
           move.Pair.Actor!=q.Army || move.Pair.Contact!=q.Target || move.Pair.Peer!=q.Peer ||
           !ApproachLater(move.Start,move.End) || !ApproachLater(move.End,read.Point) ||
           !move.Start.Members.SequenceEqual(move.End.Members) ||
           !move.End.Members.SequenceEqual(read.Point.Members))return "Unknown";
        return read.Pair.Contact==q.Target?"SameVisibleMain":"DifferentVisibleMain";
    }
}
