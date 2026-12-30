using J=System.Text.Json.JsonElement;
using System.Text.Json;
using static Source;

internal sealed partial class Trial
{
    // Operator only, after player authorization of both contacts at both frames.
    // Use the matching owner in this exact revision. Cross-army membership and
    // a defender's unit identities are never inferred from the attacker's view.
    static (string First,string Last)? MajorFieldSamples(ActionWitness w,FieldStart d,
        SimulationWitness a,SimulationWitness b,IReadOnlyList<J> first,IReadOnlyList<J> last)
    {
        var m=w.Before.P("Meta");
        if(!FieldSamples(w,d,a,b) || a.Snapshot.I("Revision")!=0 || b.Snapshot.I("Revision")!=0 ||
           first.Count==0 || last.Count==0 || !a.Snapshot.Equals(first[0]) || !b.Snapshot.Equals(last[0]))return null;
        var scope=new ApproachScope(w.T,w.Seat,m.S("GameId"),m.S("LoadId"),JoinedNumber(m.P("EmpireGuid")),
            m.S("BridgeVersion"),d.Width,d.Height,a.Scale,m.B("WorldWrap"));
        var pair=new ApproachPair(d.Actor,d.Selected,d.Peer,d.Site,w.Primary.S("EngagementReceipt"));
        // post=false at the second endpoint means "not yet confirmed" in ApproachParticipants.
        if(ApproachAt(w.Before,a,first,scope,pair,"",false) is not {} start ||
           ApproachAt(w.After,b,last,scope,pair,d.Battle,false) is not {} end ||
           !ApproachLater(start,end) || start.Site!=d.Origin || end.Site!=d.Origin ||
           !start.Marker || !end.Marker || !start.Members.SequenceEqual(d.Members) ||
           !end.Members.SequenceEqual(d.Members) || end.Participants.Length!=d.Participants.Length)return null;
        var peerA=OpposingInput(a,d.Peer);var peerB=OpposingInput(b,d.Peer);
        if(!peerA.Known() || !peerB.Known() || !UniqueKeys(peerA) || !UniqueKeys(peerB))return null;
        string[]? selected=null;
        foreach(bool after in new[]{false,true}){
            var s=after?b:a;var other=after?peerB:peerA;
            if(!HasRows(other,"Battles") || other.I("CommandReadback")!=1 || other.I("TravelReadback")!=1)return null;
            foreach(bool target in new[]{false,true}){
                int seat=target?d.Peer:w.Seat,at=target?d.Site:d.Origin;
                string id=target?d.Selected:d.Actor;
                var sim=target?other:s.Actual;
                if(s.Snapshot.List("Seats").Where(k=>k.I("Seat")==seat).Take(2).ToArray() is not [var owner] ||
                   !UniqueKeys(owner) || sim.I("Seat")!=seat)return null;
                var army=JoinedOne(sim,"Armies","Id",id);
                var travel=JoinedOne(sim,"Travel","Id",id);
                var root=JoinedOne(owner,"OwnArmies","Id",id);
                if(army.S("State")!="Idle" || root.S("State")!="Idle" || root.I("TileIndex")!=at ||
                   root.P("IsLocked").ValueKind!=(after?JsonValueKind.True:JsonValueKind.False) ||
                   TileOf(army,s)!=at || TileOf(travel,s)!=at || travel.I("Viewer")!=seat ||
                   !FieldFalse(travel,"Active") || travel.P("Destination").ValueKind!=JsonValueKind.Null ||
                   new[]{"Armies","Travel"}.Any(key=>sim.List(key).Count(u=>TileOf(u,s)==at)!=1) ||
                   owner.List("OwnArmies").Count(u=>u.I("TileIndex")==at)!=1)return null;
                var members=army.List("Units").Select(JoinedNumber).Order().ToArray();
                if(members.Length==0 || !UniquePositive(members) ||
                   !travel.List("Units").Select(u=>JoinedNumber(u.P("Id"))).Order().SequenceEqual(members) ||
                   !root.List("Members").Select(u=>JoinedNumber(u.P("Id"))).Order().SequenceEqual(members) ||
                   members.Any(k=>sim.List("Armies").SelectMany(z=>z.List("Units")).Count(u=>u.Value()==k)!=1 ||
                      sim.List("Travel").SelectMany(z=>z.List("Units")).Count(u=>u.P("Id").Value()==k)!=1 ||
                      owner.List("OwnArmies").SelectMany(z=>z.List("Members")).Count(u=>u.P("Id").Value()==k)!=1))return null;
                if(!target){
                    if(!members.SequenceEqual(d.Members))return null;
                }else if(!after){
                    if(members.Intersect(d.Members).Any())return null;
                    selected=members;
                }else if(selected==null || !selected.SequenceEqual(members))return null;
            }
            if(!after){
                if(other.List("Battles").Any())return null;
                continue;
            }
            if(other.List("Battles").ToArray() is not [var defense] ||
               JoinedNumber(defense.P("Id"))!=d.Battle || defense.S("Role")!="Defender" ||
               defense.S("State")!="Confirmation" || defense.P("Round").D()!=-1 ||
               defense.I("MaxRound")!=d.Limit || defense.List("Units").Any(u=>u.S("State")!="BeforeBattle") ||
               !defense.List("Units").Any() || !UniquePositive(defense.List("Units").Select(u=>JoinedNumber(u.P("Id")))))return null;
            var ctl=defense.P("Controls");
            if(!OwnCommandState(defense,ctl,d.Peer) || ctl.I("Turn")!=0 ||
               !FieldFalse(ctl,"Confirmation") || !FieldFalse(ctl,"Automatic"))return null;
        }
        // Hash the already authenticated observer records only. The two participant
        // sets need not be mirror images. No peer unit id is placed in the report.
        return (Digest(peerA.GetRawText()),Digest(peerB.GetRawText()));
    }
}
