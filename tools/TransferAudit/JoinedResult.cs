using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    static string JoinedNote(JoinedEvidence data) =>
        $"Own army {data.Actor} joined battle {data.Battle}. Options via `battle_command(battleId=\"{data.Battle}\", action=<move_unit|attack_unit|move_attack|swap_units|end_unit|deploy_reserve|end_round>)`.";
    static string JoinedDetail(JoinedEvidence d,int frame)=>FormattableString.Invariant($" F{frame} reserve battleUnitId={d.Member} at ({d.Tile%d.Width},{d.Tile/d.Width}) is awaiting deployment. Recheck the current queue before deploy_reserve.");
    static bool JoinedReply(ActionWitness w,J tool,JoinedEvidence data)
    {
        var proof=tool.P("Delivery");string id=tool.S("ToolCallId");
        bool Same(J m,string key)=>proof.P(key+"Frame").D()==m.P("SandboxFrame").D() &&
            proof.P(key+"Observation").D()==m.P("SeatObservationSequence").D() &&
            Stamp(proof,key+"CapturedAtUtc")==Stamp(m,"CapturedAtUtc");
        return w.Delivery==null && tool.S("ToolName")=="army_upkeep" && UniqueKeys(tool) &&
            id!="" && id==w.Primary.S("ActionId") && tool.S("ReceiptId")!="" && tool.I("Turn")==w.T &&
            tool.I("EmpireIndex")==w.Seat && tool.I("Round")==w.Round && tool.B("Succeeded") && tool.I("ProviderCallSequence")>0 &&
            tool.P("PendingVerification").ValueKind==JsonValueKind.False && tool.I("VerifiedActions")==1 && tool.I("OrderRows")==1 &&
            tool.S("ArgumentsJson").Trim()==w.Args.GetRawText() && Same(w.Before.P("Meta"),"Input") && Same(w.After.P("Meta"),"Returned") &&
            !proof.P("MovementAlert").Known() && !proof.P("OrderText").Known() && VerifiedBody(proof,w.Body)==w.Body &&
            (w.Primary.S("VerificationMessage")==JoinedNote(data) ||
                w.Primary.S("VerificationMessage")==JoinedNote(data)+JoinedDetail(data,w.Frame)) &&
            w.Body=="SUCCESS: "+w.Primary.S("VerificationMessage");
    }
    void CheckJoined(ActionWitness w,J tool)
    {
        var data=JoinedTransition(w);
        CheckValue("GameEffect",w.T,w.Seat,w.Round,w.Frame,w.Kind+".AddedToReserves","1",data!=null?"1":"0",
            data==null?"Unconfirmed":null);
        CheckValue("FeedbackFacts",w.T,w.Seat,w.Round,w.Frame,w.Kind+".ArmyAndBattle","1",
            data!=null && JoinedReply(w,tool,data)?"1":"0",w.Delivery ?? (data==null?"Unconfirmed":null));
    }

    static bool JoinedNative(JoinedEvidence d,int seat,SimulationWitness a,SimulationWitness b)
    {
        foreach(bool after in new[]{false,true}){
            var sample=after?b:a;var sim=sample.Actual;
            var army=JoinedOne(sim,"Armies","Id",d.Actor);var battle=JoinedOne(sim,"Battles","Id",d.Battle);
            var controls=battle.P("Controls");
            if(sample.Width!=d.Width || sample.Height!=d.Height || sample.Scale<1 || sim.I("Seat")!=seat ||
               army.S("State")!=(after?"Attacking":"Idle") || TileOf(army,sample)!=(after?d.Tile:d.SourceTile) ||
               army.List("Units").ToArray() is not [var unit] || JoinedNumber(unit)!=d.Unit ||
               sim.List("Armies").SelectMany(x=>x.List("Units")).Count(z=>JoinedNumber(z)==d.Unit)!=1 ||
               battle.S("State")!="ContenderRound" || battle.S("Role")!="Attacker" ||
               battle.I("Round")!=d.Round || battle.I("MaxRound")!=d.Rounds || controls.I("Seat")!=seat ||
               controls.S("Role")!="Attacker" || controls.I("Turn")!=d.Turn || !controls.B("Acting") ||
               controls.P("Automatic").ValueKind!=JsonValueKind.False)return false;
            var members=battle.List("Units").Select(z=>JoinedNumber(z.P("Id"))).Order();
            var expected=after?d.Existing.Append(d.Member):d.Existing;
            if(!members.SequenceEqual(expected.Order()))return false;
            if(!after)continue;
            var member=JoinedOne(battle,"Units","Id",d.Member);
            if(member.S("State")!="Deploying" || TileOf(member,sample)!=d.Tile || member.I("UnitHealth")!=sample.Scale)return false;
        }
        return true;
    }
    static TargetAssessment JoinedWitness(ActionWitness w,SimulationWitness a,SimulationWitness b,Check[] rows)
    {
        if(!JoinedShape(w) || JoinedTransition(w) is not {} d ||
           !WitnessPair(a,b,w.T,w.Seat,w.Before.P("Meta").I("SandboxFrame"),w.Frame) ||
           rows.Count(c=>c.Stage=="GameEffect" && c.Status=="Match" && c.Key==w.Kind+".AddedToReserves" &&
               c.Seat==w.Seat && c.Turn==w.T && c.Round==w.Round && c.Frame==w.Frame)!=1)return Unread("NoBoundJoin");
        if(!HasRows(a.Actual,"Armies") || !HasRows(b.Actual,"Armies") ||
           !HasRows(a.Actual,"Battles") || !HasRows(b.Actual,"Battles"))return Unread("NoNativeJoinRoster");
        return Observed(JoinedNative(d,w.Seat,a,b),"JoinedAtEdgeAwaitingDeployment");
    }
}
