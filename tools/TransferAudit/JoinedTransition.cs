using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    // One own unit entering an active battle. This does not prove deployment,
    // damage, the route taken, or a later reserve command.
    sealed record JoinedEvidence(string Actor,string Battle,string Unit,string Member,int SourceTile,int Tile,
        int Width,int Height,int Turn,int Round,int Rounds,string[] Existing);
    static string JoinedNumber(J value)=>value.ValueKind==JsonValueKind.Number && PositiveId(value.GetRawText())?value.GetRawText():"";
    static J JoinedOne(J row,string array,string field,string id)=>
        row.List(array).Where(x=>JoinedNumber(x.P(field))==id).Take(2).ToArray() is [var hit]?hit:default;
    static bool JoinedShape(ActionWitness w)=>w.Kind=="goto_and_join_battle" && w.Order=="OrderGoToAndJoinBattle" &&
        w.Args.S("op")=="move_reinforce" && w.Args.B("acceptDirectTransition") && w.Args.I("maxTurns")==1;

    static JoinedEvidence? JoinedTransition(ActionWitness w)
    {
        var p=w.Parameters;var arg=w.Args;var r=w.Primary;
        var first=w.Before.P("Meta");var last=w.After.P("Meta");
        int width=first.I("WorldWidth"),height=first.I("WorldHeight");
        int x=arg.I("x"),y=arg.I("y");string actor=arg.S("armyId"),battle=arg.S("battleId");
        if(!JoinedShape(w) || !WholeObject(arg,7) || !WholeObject(p,5) || !PositiveId(actor) || !PositiveId(battle) || actor==battle ||
           width<=0 || height<=0 || (long)width*height>int.MaxValue || x<0 || y<0 || x>=width || y>=height ||
           p.S("armyGuid")!=actor || p.S("battleGuid")!=battle || p.S("maxTurns")!="1" ||
           p.S("tileIndex")!=(y*width+x).ToString() || p.S("acceptDirectTransition")!="true" ||
           !SuccessfulOrder(r) || r.S("OrderType")!=w.Order || r.S("ActionType")!=w.Kind || r.S("ActionId")=="" ||
           r.S("PathResultStatus")!="Success" || r.I("OutcomeKind")!=1 || r.P("EngagementReceipt").Known() ||
           w.T<1 || w.Seat<0 || w.Round<1 || w.Frame!=last.I("SandboxFrame") ||
           first.I("SandboxFrame")<0 || first.I("SandboxFrame")>=w.Frame ||
           first.P("SeatObservationSequence").D() is not >0 ||
           !(first.P("SeatObservationSequence").D()<last.P("SeatObservationSequence").D()) ||
           !(Stamp(first,"CapturedAtUtc")<Stamp(last,"CapturedAtUtc")) ||
           string.IsNullOrWhiteSpace(first.S("GameId")) || first.S("GameId")!=last.S("GameId") ||
           string.IsNullOrWhiteSpace(first.S("LoadId")) || first.S("LoadId")!=last.S("LoadId") ||
           JoinedNumber(first.P("EmpireGuid"))=="" || JoinedNumber(first.P("EmpireGuid"))!=JoinedNumber(last.P("EmpireGuid")))return null;
        int tile=y*width+x;
        bool Cell(J row,int n)=>n>=0 && n<width*height && row.I("TileIndex")==n && row.I("Row")==n/width && row.I("Column")==n%width;
        bool False(J j,string key)=>j.P(key).ValueKind==JsonValueKind.False;
        J Army(J v)=>JoinedOne(v.P("Military"),"OwnArmies","ArmyGuid",actor);
        J Battle(J v)=>JoinedOne(v.P("Military"),"ActiveBattles","BattleGuid",battle);
        var start=Army(w.Before);var old=Battle(w.Before);var finish=Battle(w.After);
        int origin=start.I("TileIndex"),turn=old.P("ViewerTurn").I("CurrentTurn");
        int round=old.I("CurrentRound"),rounds=old.I("MaximumRoundCount");
        if(origin==tile || turn<0 || round<0 || rounds<=round || start.List("Units").ToArray() is not [var only])return null;
        string unit=JoinedNumber(only.P("UnitGuid"));
        if(unit=="" || unit==actor || unit==battle)return null;
        foreach(bool after in new[]{false,true}){
            var v=after?w.After:w.Before;var m=v.P("Meta");var a=Army(v);var b=after?finish:old;
            var t=b.P("ViewerTurn");var q=b.P("Report");var candidate=JoinedOne(b,"Reinforcements","ArmyGuid",actor);
            int pos=after?tile:origin;
            if(m.I("WorldWidth")!=width || m.I("WorldHeight")!=height || m.I("EmpireIndex")!=w.Seat || m.I("Turn")!=w.T ||
               !m.B("IsAlive") || m.P("WorldSeed").Known() || v.List("UnavailableSections").Any() ||
               !Cell(a,pos) || a.I("OwnerEmpireIndex")!=w.Seat || a.S("State")!=(after?"Attacking":"Idle") ||
               a.P("IsLocked").ValueKind!=(after?JsonValueKind.True:JsonValueKind.False) ||
               a.At("OwnCondition.IsLockedByBattle").ValueKind!=(after?JsonValueKind.True:JsonValueKind.False) ||
               a.I("UnitsTotalCount")!=1 || a.List("Units").ToArray() is not [var u] || JoinedNumber(u.P("UnitGuid"))!=unit ||
               v.P("Military").List("OwnArmies").SelectMany(z=>z.List("Units")).Count(z=>JoinedNumber(z.P("UnitGuid"))==unit)!=1 ||
               !False(b,"IsFinished") || b.S("BattleState")!="ContenderRound" || b.I("EmpirePlayingIndex")!=w.Seat ||
               b.I("CurrentRound")!=round || b.I("MaximumRoundCount")!=rounds ||
               b.I("AttackerEmpireIndex")!=w.Seat || b.I("DefenderEmpireIndex")<0 || b.I("DefenderEmpireIndex")==w.Seat ||
               b.I("DefenderEmpireIndex")!=old.I("DefenderEmpireIndex") ||
               t.I("EmpireIndex")!=w.Seat || t.I("CurrentTurn")!=turn || t.S("BattleState")!="ContenderRound" ||
               t.S("OwnGroupRole")!="Attacker" || t.S("ViewerRole")!="Attacker" || !t.B("OwnContenderVerified") ||
               !t.B("PlayerControlEnabled") || !False(t,"ForceAIControl") || !False(t,"AutoDeploy") || !t.B("OwnReserveQueuesComplete") ||
               !HasRows(t,"OwnReserves") || !t.List("OwnReserves").All(z=>HasRows(z,"Units")) ||
               t.List("VisibleReinforcementEdges").Count(z=>z.ValueKind==JsonValueKind.Number && z.GetRawText()==tile.ToString())!=1 ||
               !candidate.B("OwnCandidate") || !candidate.B("IsVisibleToViewer") || !False(candidate,"IsThirdParty") ||
               candidate.I("EmpireIndex")!=w.Seat || candidate.S("Role")!="Attacker" || candidate.I("TileIndex")!=pos ||
               !q.B("Available") || q.S("SimulationBattleState")!="ContenderRound" || q.I("RoundCount")!=round || !HasRows(q,"Units"))return null;
        }
        J[] Entries(J b)=>b.P("Report").List("Units").ToArray();
        J[] Related(J b)=>Entries(b).Where(z=>JoinedNumber(z.P("ArmyGuid"))==actor || JoinedNumber(z.P("UnitGuid"))==unit).ToArray();
        string[] Own(J b)=>Entries(b).Where(z=>z.I("EmpireIndex")==w.Seat).Select(z=>JoinedNumber(z.P("BattleUnitGuid"))).ToArray();
        string[] Reserves(J b)=>b.P("ViewerTurn").List("OwnReserves").SelectMany(z=>z.List("Units")).Select(JoinedNumber).ToArray();
        if(Related(old).Length!=0 || Related(finish) is not [var added] || !Cell(added,tile) ||
           JoinedNumber(added.P("ArmyGuid"))!=actor || JoinedNumber(added.P("UnitGuid"))!=unit ||
           added.I("EmpireIndex")!=w.Seat || !added.B("IsVisibleToViewer") || !False(added,"IsDead") ||
           !added.B("IsUndeployed") || added.S("BattleUnitState")!="Deploying" || added.P("HealthRatio").D()!=1)return null;
        string member=JoinedNumber(added.P("BattleUnitGuid"));
        string[] prior=Own(old),from=Reserves(old);
        if(member=="" || member==unit || member==actor || member==battle ||
           Entries(old).Any(z=>JoinedNumber(z.P("BattleUnitGuid"))==member) ||
           Entries(finish).Count(z=>JoinedNumber(z.P("BattleUnitGuid"))==member)!=1 ||
           prior.Length<1 || prior.Contains("") || prior.Distinct().Count()!=prior.Length ||
           !prior.Append(member).Order().SequenceEqual(Own(finish).Order()) || from.Except(prior).Any() ||
           from.Distinct().Count()!=from.Length || !from.Append(member).Order().SequenceEqual(Reserves(finish).Order()) ||
           finish.P("ViewerTurn").List("OwnReserves").Count(z=>z.B("EntryAvailable") &&
             z.List("Units").ToArray() is [var id] && JoinedNumber(id)==member)!=1)return null;
        return new(actor,battle,unit,member,origin,tile,width,height,turn,round,rounds,prior);
    }
}
