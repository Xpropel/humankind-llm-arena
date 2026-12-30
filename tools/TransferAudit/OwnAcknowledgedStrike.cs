using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    // Player report only. The native state transition is verifiable. The native unit
    // action masks stop at ContenderRound. No victim, damage or end-turn assignment.
    const string PlayerAckLabel="PlayerAttackCounterAndRoundMaskAtAcknowledgement_NoNativePostMask";

    static string? OwnAcknowledgedStrike(ActionWitness w,SimulationWitness? a,SimulationWitness? b,
        string rule,TacticalGap g,IReadOnlyDictionary<(int,int),List<J>> history)
    {
        // OwnActorOnly is freshly set by WithOwnStrike for this execution, including
        // the selection, receipt, exact actor, origin, own attack count and both views.
        bool moving=w.Parameters.S("operation")=="move_attack";
        if(rule!="NoSameClockDefender" || g.OwnActorOnly!=(moving?"OwnActorDeployedAtNewAttackOrigin":"OwnActorDeployedAtOrigin") ||
           g.OwnRoundFlags!=null || g.AcknowledgementBoundary!=true || g.BeforeVisibleLivingCell!=true ||
           g.AfterVisibleLivingCell!=false || !g.ScopedPair || !g.OwnCommandPair ||
           g.TargetOutsideMajorSeats!=true || g.HasSameClockOwnerPair!=false ||
           (!moving && w.Parameters.S("operation")!="attack_unit") || w.Order!=(moving?"OrderBattleMoveAndAttack":"OrderBattleAttack") ||
           w.Seat is <0 or >=4 || a==null || b==null ||
           !WitnessPair(a,b,w.T,w.Seat,w.Before.P("Meta").I("SandboxFrame"),w.Frame) ||
           !(Stamp(w.Before.P("Meta"),"CapturedAtUtc")<Stamp(b.Snapshot,"BeganUtc")))return null;
        string id=w.Parameters.S("battleGuid"),who=w.Parameters.S("battleUnitGuid");
        var death=w.Primary.P("ObservedTargetDeath");int origin=death.I("AttackOrigin");
        if(w.Args.EnumerateObject().Count()!=(moving?6:5) || w.Parameters.EnumerateObject().Count()!=(moving?10:9) ||
           moving && !BoundMovingSelection(w,death.P("Selection"),origin,true) ||
           w.Args.S("battleId")!=id || w.Args.S("battleUnitId")!=who ||
           !w.Primary.At("ObservedTargetDeath.IsDead").ValueKind.Equals(JsonValueKind.True))return null;
        var old=OneBattle(w.Before,id);int count=old.P("Report").I("OwnEndRoundCount");
        if(count<0)return null;
        var cases=new Dictionary<string,(int Tile,string Member,string Army,int Mask,int Attack,int Move,int Kills)>();
        bool Read(J view,SimulationWitness s,bool last){
            var m=view.P("Meta");var sample=s.Snapshot;var sim=s.Actual;int rev=sample.I("Revision");
            if(m.I("NumberOfMajorEmpires")!=4 || sample.I("Turn")!=w.T || sample.I("Frame")!=s.Frame ||
               sample.S("Game")!=m.S("GameId") || sample.S("Load")!=m.S("LoadId") ||
               sample.I("DetailSchema")!=3 || sample.I("One")!=s.Scale || sample.I("Tiles")!=(long)s.Width*s.Height ||
               sample.I("BattleActionReadback")!=1 || sim.I("BattleActionReadback")!=1 || sim.I("CommandReadback")!=1 ||
               !history.TryGetValue((w.T,s.Frame),out var set) || rev<0 || rev>=set.Count ||
               Stamp(sample,"BeganUtc")==null || RevisionFor(set,Stamp(m,"CapturedAtUtc"))!=rev ||
               set[rev].GetRawText()!=sample.GetRawText() ||
               sample.List("Seats").Where(x=>x.I("Seat")==w.Seat).Take(2).ToArray() is not [var mine] ||
               !mine.B("IsAlive") || !mine.P("Simulation").Known() || !UniqueKeys(sim) ||
               !Digest(mine.P("Simulation").GetRawText()).Same(s.NativeSha256) ||
               !Digest(sim.GetRawText()).Same(s.NativeSha256))return false;
            var btl=Identified(sim,"Battles",id);var ctl=btl.P("Controls");
            var shown=OneBattle(view,id);var rep=shown.P("Report");
            var units=btl.List("Units").ToArray();
            var players=rep.List("Units").Where(x=>x.I("EmpireIndex")==w.Seat).ToArray();
            if(shown.I("EmpirePlayingIndex")!=w.Seat || btl.S("State")!=(last?"ContenderRoundAcknowledge":"ContenderRound") ||
               ctl.P("Acting").ValueKind!=(last?JsonValueKind.Null:JsonValueKind.True) ||
               ctl.I("EndRoundCount")!=count || rep.I("OwnEndRoundCount")!=count || units.Length==0 ||
               players.Length!=units.Length || !UniquePositive(units.Select(x=>x.P("Id").Value())) ||
               !UniquePositive(players.Select(x=>x.P("UnitGuid").Value())))return false;
            foreach(var u in units){
                string uid=u.P("Id").Value();int tile=TileOf(u,s);
                if(u.S("State")!="Deployed" || tile<0 || units.Count(x=>TileOf(x,s)==tile)!=1 ||
                   players.Where(x=>x.P("BattleUnitGuid").Value()==uid).Take(2).ToArray() is not [var row] ||
                   !row.B("IsVisibleToViewer") || row.S("BattleUnitState")!="Deployed" ||
                   row.P("IsDead").ValueKind!=JsonValueKind.False || row.P("IsUndeployed").ValueKind!=JsonValueKind.False ||
                   row.I("TileIndex")!=tile || row.I("Column")!=tile%s.Width || row.I("Row")!=tile/s.Width)return false;
                var turn=row.P("ViewerTurn");int mask=OwnRoundMask(turn.P("OwnRoundActions"));
                string member=row.P("UnitGuid").Value(),army=row.P("ArmyGuid").Value();
                int attack=turn.I("AttackCount"),move=turn.I("MoveAttackCount"),kills=row.I("UnitsKilled");
                if(!PositiveId(army) || mask<0 || attack<0 || move<0 || kills<0)return false;
                if(!last){
                    if(BattleActionPair(view,sim,btl,u,w.T,w.Seat,s.Frame) is not {} flags ||
                       flags.R!=mask || flags.R!=flags.SeenR || flags.B!=flags.SeenB || (flags.B&flags.R)!=flags.R ||
                       !cases.TryAdd(uid,(tile,member,army,mask,attack,move,kills)))return false;
                }else{
                    if(u.P("Actions").ValueKind!=JsonValueKind.Null || !cases.Remove(uid,out var before) ||
                       (before.Member,before.Army)!=(member,army))return false;
                    if(uid==who){
                        if(before.Mask!=0 || mask!=65555 || (long)before.Kills+1!=kills ||
                           (moving?before.Tile==tile || tile!=origin || before.Attack!=attack || (long)before.Move+1!=move:
                            before.Tile!=tile || before.Move!=move || (long)before.Attack+1!=attack))return false;
                    }else if((before.Tile,before.Mask,before.Attack,before.Move,before.Kills)!=(tile,mask,attack,move,kills))return false;
                }
            }
            return true;
        }
        if(!Read(w.Before,a,false) || !cases.ContainsKey(who) || !Read(w.After,b,true) || cases.Count!=0)return null;
        return moving?"PlayerMoveAttackCounterAndRoundMaskAtAcknowledgement_NoNativePostMask":PlayerAckLabel;
    }
}
