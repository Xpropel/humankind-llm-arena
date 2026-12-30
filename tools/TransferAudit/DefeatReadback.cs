using J=System.Text.Json.JsonElement;
using System.Text.Json;
using static Source;

internal sealed partial class Trial
{
    // Operator audit only. Never use a peer snapshot as a source of player
    // contacts. Only compare an already visible selected contact with its
    // owner's record after verification of the native kill receipt.
    static J OpposingInput(SimulationWitness s,int peer)
    {
        if(peer<0 || peer==s.Viewer || s.Snapshot.I("Turn")!=s.Turn || s.Snapshot.I("One")!=s.Scale ||
            s.Snapshot.I("Frame")!=s.Frame || s.Snapshot.I("DetailSchema")!=3)return default;
        var rows=s.Snapshot.List("Seats").Where(x=>x.I("Seat")==peer).Take(2).ToArray();
        if(rows is not [var only])return default;
        var sim=only.P("Simulation");
        return sim.I("Seat")==peer && PublishedAt(sim.I("Frame"),s.Frame) && sim.I("Frame")==s.Actual.I("Frame")
            ? sim:default;
    }

    static TargetAssessment VerifyDefeat(SimulationWitness a,SimulationWitness b,string battle,string who,
        int peer,int from,int target,string round)
    {
        if(!WitnessPair(a,b,a.Turn,a.Viewer,a.Frame,b.Frame) || peer==a.Viewer || peer<0 ||
            !PositiveId(battle) || !PositiveId(who) || from==target || from<0 || target<0 ||
            from>=(long)a.Width*a.Height || target>=(long)a.Width*a.Height)return Unread("UnboundKill");
        var otherA=OpposingInput(a,peer);var otherB=OpposingInput(b,peer);
        if(!otherA.Known() || !otherB.Known())return Unread("NoSameClockDefender");
        var ally=Identified(a.Actual,"Battles",battle);var after=Identified(b.Actual,"Battles",battle);
        var source=Identified(ally,"Units",who);var end=Identified(after,"Units",who);
        var before=Identified(otherA,"Battles",battle);var next=Identified(otherB,"Battles",battle);
        if(!before.Known() || !next.Known() || !source.Known() || !end.Known())return Unread("NoTwoSidedRoster");
        if(ally.S("Role") is not ("Attacker" or "Defender") || before.S("Role") is not ("Attacker" or "Defender") ||
            ally.S("Role")==before.S("Role") || after.S("Role")!=ally.S("Role") || next.S("Role")!=before.S("Role") ||
            ally.S("State")!="ContenderRound" || before.S("State")!=ally.S("State") || next.S("State")!=after.S("State") ||
            ally.I("Round")<0 || ally.I("Round").ToString()!=round || before.I("Round")!=ally.I("Round") ||
            next.I("Round")!=after.I("Round") || next.I("Round")<0)return Unread("NoCommonBattleRound");
        if(TileOf(source,a)!=from || source.S("State")!="Deployed" ||
            source.I("UnitHealth")<=0 || source.I("UnitHealth")>a.Scale)return Observed(false,"AttackOrigin");
        var targets=before.List("Units").Where(u=>TileOf(u,a)==target && u.S("State")=="Deployed").Take(2).ToArray();
        if(targets is not [var contact] || !PositiveId(contact.P("Id").Value()) || contact.P("Id").Value()==who ||
            contact.I("UnitHealth")<=0 || contact.I("UnitHealth")>a.Scale ||
            !Identified(before,"Units",contact.P("Id").Value()).Known())return Unread("NoUniqueLivingContact");
        var later=Identified(next,"Units",contact.P("Id").Value());
        if(!later.Known() || !later.P("UnitHealth").Known())return Unread("TargetNoLongerSampled");
        if(later.S("State")!="Dead" || later.I("UnitHealth")!=0 || TileOf(later,b)!=target)
            return Observed(false,"UnconfirmedDeath");
        return Observed(true,"VisibleTargetDeathAndEvent") with {
            PeerBefore=Digest(otherA.GetRawText()),PeerAfter=Digest(otherB.GetRawText())};
    }

    static TargetAssessment VisibleDefeat(ActionWitness w,SimulationWitness a,SimulationWitness b,Check[] rows)
    {
        string op=w.Parameters.S("operation");
        bool Good(string name)=>rows.Count(c=>c.Stage=="GameEffect" && c.Key==op+"."+name && c.Status=="Match" &&
            c.Turn==w.T && c.Seat==w.Seat && c.Round==w.Round && c.Frame==w.Frame)==1;
        if(!new[]{"Intent","Order","Requested","Battle","Control","Actor","Contact","SingleReceipt",
            "Selection","NativeEvent","Death"}.All(Good) || rows.Any(c=>c.Stage=="GameEffect" && c.Status!="Match"))
            return Unread("NoConfirmedDeathEvent");
        var p=w.Parameters;string[] focus=p.S("target").Split(':',3);
        if(focus is not ["visible",_,{Length:>0}] || !int.TryParse(focus[1],out int peer) || peer.ToString()!=focus[1] ||
            !int.TryParse(p.S("from"),out int from) || !int.TryParse(p.S("tileIndex"),out int target))
            return Unread("InvalidAttackSelection");
        return VerifyDefeat(a,b,p.S("battleGuid"),p.S("battleUnitGuid"),peer,from,target,p.S("round"));
    }
}
