using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    // No inferred approach. The request, selection and order agree on the optional via.
    static bool BoundMovingSelection(ActionWitness w,J q,int strike,bool via)
    {
        var p=w.Parameters;var args=w.Args;const string key="penultimateTileIndex";
        if(p.ValueKind!=JsonValueKind.Object || args.ValueKind!=JsonValueKind.Object ||
            p.EnumerateObject().Count()!=(via?10:9) || args.EnumerateObject().Count()!=(via?6:5) ||
            args.S("battleId")!=p.S("battleGuid") || args.S("battleUnitId")!=p.S("battleUnitGuid") ||
            (via ? q.I("PenultimateTileIndex")!=strike || args.I(key)!=strike || p.S(key)!=strike.ToString() :
                args.P(key).ValueKind!=JsonValueKind.Undefined || p.P(key).ValueKind!=JsonValueKind.Undefined))return false;
        var v=w.Before;var t=OneBattle(v,p.S("battleGuid")).P("ViewerTurn");
        int width=v.P("Meta").I("WorldWidth");
        if(width<=0 || strike<0 || !HasRows(t,"VisibleArenaTiles") || !HasRows(t,"BattleSightOnly"))return false;
        int arena=t.List("VisibleArenaTiles").Count(x=>x.D()==strike);
        int local=t.List("BattleSightOnly").Count(x=>x.D()==strike);
        var tiles=v.P("Map").List("ExploredHexTiles").Where(x=>x.I("TileIndex")==strike).Take(2).ToArray();
        return arena+local==1 && tiles.Length<=1 && tiles.All(x=>x.I("Column")==strike%width && x.I("Row")==strike/width) &&
            (local==1 ? tiles.All(x=>x.S("VisibilityState")!="LiveVisible") :
                tiles is [var only] && only.S("VisibilityState")=="LiveVisible");
    }

    // The existing post-gate actor check and the optional masks are both computed
    // here, for this command only. Never accept an actor tag from another row.
    static TacticalGap WithOwnStrike(ActionWitness w,Check[] rows,SimulationWitness? a,SimulationWitness? b,
        string rule,TacticalGap gap,IReadOnlyDictionary<(int,int),List<J>> history)
    {
        var own=OwnDirectAttackEndpoints(w,rows,a,b,rule,gap);
        var result=gap with {OwnActorOnly=own,OwnRoundFlags=null};
        var flag=OwnStrikeRoundFlags(w,a,b,rule,result,history);
        if(own=="OwnActorDeployedAtNewAttackOrigin" && flag==null &&
            OwnAcknowledgedStrike(w,a,b,rule,result,history)==null)return result with {OwnActorOnly=null};
        return result with {OwnRoundFlags=flag};
    }

    // Independent simulation flags of the *friendly* selected actor, for diagnostics only.
    // A new HasKilled bit cannot identify a victim. A HasMoved bit does not prove displacement.
    static string? OwnStrikeRoundFlags(ActionWitness w,SimulationWitness? a,SimulationWitness? b,string rule,
        TacticalGap gap,IReadOnlyDictionary<(int,int),List<J>> history)
    {
        bool lethal=rule=="NoSameClockDefender";
        if(!lethal && rule!="NoSameClockContactOwner" || gap.OwnActorOnly is not
            ("OwnActorDeployedAtOrigin" or "OwnActorDeployedAtNewAttackOrigin") || gap.AcknowledgementBoundary!=false ||
            !gap.ScopedPair || !gap.OwnCommandPair || gap.TargetOutsideMajorSeats!=true ||
            gap.HasSameClockOwnerPair!=false || gap.BeforeVisibleLivingCell!=true || w.Seat is <0 or >=4 ||
            a==null || b==null || !WitnessPair(a,b,w.T,w.Seat,w.Before.P("Meta").I("SandboxFrame"),w.Frame) ||
            !(Stamp(w.Before.P("Meta"),"CapturedAtUtc")<Stamp(b.Snapshot,"BeganUtc")))return null;
        string battle=w.Parameters.S("battleGuid"),who=w.Parameters.S("battleUnitGuid");
        bool moving=w.Parameters.S("operation")=="move_attack";
        if(w.Args.S("battleId")!=battle || w.Args.S("battleUnitId")!=who ||
            !moving && (w.Args.EnumerateObject().Count()!=5 || w.Parameters.EnumerateObject().Count()!=9) ||
            moving!=(gap.OwnActorOnly=="OwnActorDeployedAtNewAttackOrigin") ||
            !lethal && (gap.AfterVisibleLivingCell!=true || ContactAtImpact(w,w.Primary) is not {ActorDied:false}))return null;
        bool Read(J v,SimulationWitness s,out ActionPair actor,out int kills,out Dictionary<string,ActionPair> roster){
            actor=null!;kills=-1;roster=new();
            var m=v.P("Meta");var sample=s.Snapshot;var sim=s.Actual;int rev=sample.I("Revision");
            if(m.I("NumberOfMajorEmpires")!=4 || m.I("SandboxFrame")!=s.Frame ||
                sample.I("DetailSchema")!=3 || sample.I("Frame")!=s.Frame || sample.I("Turn")!=w.T ||
                sample.S("Game")!=m.S("GameId") || sample.S("Load")!=m.S("LoadId") || sample.I("One")!=s.Scale ||
                sample.I("Tiles")!=(long)s.Width*s.Height || sample.I("BattleActionReadback")!=1 ||
                sim.I("BattleActionReadback")!=1 || sim.I("CommandReadback")!=1 || !UniqueKeys(sim) ||
                !history.TryGetValue((w.T,s.Frame),out var set) || rev<0 || rev>=set.Count ||
                Stamp(sample,"BeganUtc")==null || RevisionFor(set,Stamp(m,"CapturedAtUtc"))!=rev ||
                set[rev].GetRawText()!=sample.GetRawText() ||
                sample.List("Seats").Where(x=>x.I("Seat")==s.Viewer).Take(2).ToArray() is not [var mine] ||
                !mine.B("IsAlive") || !mine.P("Simulation").Known() || !s.NativeSha256.Same(Digest(mine.P("Simulation").GetRawText())) ||
                !s.NativeSha256.Same(Digest(sim.GetRawText())))return false;
            var group=Identified(sim,"Battles",battle);var controls=group.P("Controls");
            var shown=OneBattle(v,battle);var report=shown.P("Report");
            if(group.S("State")!="ContenderRound" || !controls.B("Acting") || shown.I("EmpirePlayingIndex")!=w.Seat ||
                report.I("OwnEndRoundCount")<0 || controls.I("EndRoundCount")!=report.I("OwnEndRoundCount") ||
                !HasRows(group,"Units") || !UniquePositive(group.List("Units").Select(x=>x.P("Id").Value())))return false;
            foreach(var u in group.List("Units").Where(x=>x.S("State")=="Deployed")){
                if(BattleActionPair(v,sim,group,u,w.T,w.Seat,s.Frame) is not {} pair ||
                    pair.R!=pair.SeenR || pair.B!=pair.SeenB || (pair.B & pair.R)!=pair.R ||
                    !roster.TryAdd(pair.Unit,pair))return false;
            }
            if(!roster.TryGetValue(who,out var match) ||
                report.List("Units").Where(x=>x.P("BattleUnitGuid").Value()==who).Take(2).ToArray() is not [var own])return false;
            actor=match;kills=own.I("UnitsKilled");return kills>=0;
        }
        if(!Read(w.Before,a,out var first,out int oldKills,out var old) ||
            !Read(w.After,b,out var last,out int newKills,out var current) ||
            OneBattle(w.Before,battle).At("Report.OwnEndRoundCount").D()!=OneBattle(w.After,battle).At("Report.OwnEndRoundCount").D() ||
            old.Count!=current.Count || old.Any(x=>x.Key!=who && (!current.TryGetValue(x.Key,out var y) || x.Value!=y)) ||
            first.R is not (0 or 1) || last.R!=(lethal?65555:65539) || (first.B|last.R)!=last.B ||
            (long)oldKills+(lethal?1:0)!=newKills)return null;
        return lethal?"OwnRoundHasAttackedAndHasKilledRaised":"OwnRoundHasAttackedRaised";
    }
}
