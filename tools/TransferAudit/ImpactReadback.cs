using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;
internal sealed partial class Trial
{
    // Operator evidence only. The target must already be visible in both
    // player views. A peer's private roster never becomes game feedback.
    static TargetAssessment VisibleImpact(ActionWitness w,SimulationWitness a,SimulationWitness b,Check[] rows)
    {
        string op=w.Parameters.S("operation");
        bool Good(string key)=>rows.Count(c=>c.Stage=="GameEffect" && c.Key==op+"."+key && c.Status=="Match" &&
            c.Turn==w.T && c.Seat==w.Seat && c.Round==w.Round && c.Frame==w.Frame)==1;
        if(!new[]{"Intent","Order","Requested","Battle","Control","Actor","Contact","SameActor","OwnEvent",
            "SingleReceipt","Selection","NativeEvent","Counts","Damage","Origin"}.All(Good) ||
            rows.Any(c=>c.Stage=="GameEffect" && c.Status!="Match"))return Unread("UnboundImpact");
        if(ContactAtImpact(w,w.Primary) is not {} c || w.Before.P("Meta").I("WorldHeight")!=a.Height ||
            !WitnessPair(a,b,w.T,w.Seat,c.Start,c.End))return Unread("NoTwoVisibleContactReadings");
        if(c.ActorDied && !Good("OwnState"))return Unread("UnboundImpact");
        return CorroborateImpact(c,a,b);
    }
    static TargetAssessment CorroborateImpact(ContactHistory c,SimulationWitness a,SimulationWitness b)
    {
        if(!WitnessPair(a,b,a.Turn,c.Viewer,c.Start,c.End) || a.Width!=c.Width || c.Target<0 ||
            c.Target>=(long)a.Width*a.Height || c.Hit<0 || c.Hit>=c.Before || c.Before is <=0 or >1 ||
            c.After is <=0 or >1 || c.ActorBefore is <=0 or >1 ||
            (c.ActorDied?c.ActorAfter!=0:c.ActorAfter is <=0 or >1) ||
            c.From<0 || c.Origin<0 || c.From==c.Target || c.Origin==c.Target || c.Round<0 ||
            c.Role is not ("Attacker" or "Defender") || c.Peer==c.Viewer || c.Peer<0 ||
            !PositiveId(c.Battle) || !PositiveId(c.Actor))return Unread("UnboundImpact");
        var first=OpposingInput(a,c.Peer);var last=OpposingInput(b,c.Peer);
        if(!first.Known() || !last.Known())return Unread("NoSameClockContactOwner");
        string opposite=c.Role=="Attacker"?"Defender":"Attacker";
        J Group(J sim,string role){
            var group=Identified(sim,"Battles",c.Battle);
            return group.S("State")=="ContenderRound" && group.S("Role")==role && group.I("Round")==c.Round &&
                HasRows(group,"Units") && UniquePositive(group.List("Units").Select(r=>r.P("Id").Value()))?group:default;
        }
        J SingleAt(J group,int position,SimulationWitness scope){
            var live=group.List("Units").Where(x=>x.S("State")=="Deployed" && TileOf(x,scope)==position).Take(2).ToArray();
            return live is [var u] && u.I("UnitHealth")>0 && u.I("UnitHealth")<=scope.Scale?u:default;
        }
        var x=SingleAt(Group(a.Actual,c.Role),c.From,a);
        var ownEnd=Group(b.Actual,c.Role);
        var y=c.ActorDied?Identified(ownEnd,"Units",c.Actor):SingleAt(ownEnd,c.Origin,b);
        // Never infer death from an empty cell, a missing actor or a zero reading alone.
        if(c.ActorDied && (y.S("State")!="Dead" || y.I("UnitHealth")!=0 || TileOf(y,b)!=c.Origin ||
            ownEnd.List("Units").Any(z=>z.S("State")=="Deployed" && TileOf(z,b)==c.Origin)))
            return Unread("NoIdentifiedDeadActor");
        var pre=SingleAt(Group(first,opposite),c.Target,a);
        var post=SingleAt(Group(last,opposite),c.Target,b);
        if(x.P("Id").Value()!=c.Actor || y.P("Id").Value()!=c.Actor || !pre.Known() || !post.Known() ||
            pre.P("Id").Value()==c.Actor || pre.P("Id").Value()!=post.P("Id").Value())return Unread("NoContinuousContactOwner");
        if(x.I("UnitHealth")!=c.ActorBefore*a.Scale || y.I("UnitHealth")!=c.ActorAfter*a.Scale ||
            pre.I("UnitHealth")!=c.Before*a.Scale || post.I("UnitHealth")!=c.After*a.Scale)
            return Observed(false,"ImpactHealthDiffers");
        if(c.Before-c.After!=c.Hit)return new("ContextOnly","ImpactAndIntervalDiffer");
        return Observed(true,"VisibleContactOwnerAndImpact") with{
            PeerBefore=Digest(first.GetRawText()),PeerAfter=Digest(last.GetRawText())};
    }
}
