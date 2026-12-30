using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    static TargetAssessment ArmyDestination(J p,SimulationWitness a,SimulationWitness b)
    {
        string id=p.S("armyGuid");
        var first=Identified(a.Actual,"Armies",id);var last=Identified(b.Actual,"Armies",id);
        if(!first.Known() || !last.Known())return Unread("NoUniqueArmyPair");
        int before=TileOf(first,a),after=TileOf(last,b);
        if(before<0 || after<0 || !int.TryParse(p.S("tileIndex"),out int to) || to<0 || to>=(long)a.Width*a.Height)
            return Observed(false,"ArmyCoordinates");
        if(before==to)return new("ContextOnly","AlreadyAtDestination");
        return after==to?Observed(true,"ArmyArrival"):new("NotArrived","DifferentDestination");
    }

    static TargetAssessment TransferTarget(J p,SimulationWitness a,SimulationWitness b,bool split)
    {
        string src=p.S(split?"armyGuid":"sourceArmyGuid"),dst=p.S("targetArmyGuid");
        var units=p.S("unitGuids").Split(',',StringSplitOptions.TrimEntries);
        static string[] Members(J army)=>army.List("Units").Select(u=>u.Value()).Order().ToArray();
        static bool Complete(J x)=>HasRows(x,"Armies") &&
            UniquePositive(x.List("Armies").Select(r=>r.P("Id").Value())) &&
            x.List("Armies").All(r=>HasRows(r,"Units")) && UniquePositive(x.List("Armies").SelectMany(Members));
        if(!Complete(a.Actual)||!Complete(b.Actual))return Unread("UncertainForceMembership");
        const string proof="ExactSourceAndRecipient";
        var source=Identified(a.Actual,"Armies",src);var after=Identified(b.Actual,"Armies",src);
        if(!source.Known() || !UniquePositive(units) || units.Except(Members(source)).Any())
            return Observed(false,proof);
        var kept=Members(source).Except(units).Order().ToArray();
        if(kept.Length==0?after.Known():!after.Known() || !kept.SequenceEqual(Members(after)))return Observed(false,proof);
        var found=b.Actual.List("Armies").Where(r=>!units.Except(Members(r)).Any()).Take(2).ToArray();
        if(found is not [var target] || target.P("Id").Value()==src)return Observed(false,proof);
        string receiver=target.P("Id").Value();
        var previous=Identified(a.Actual,"Armies",receiver);
        bool expected=split? !previous.Known() && TileOf(target,b)>=0 && p.S("tileIndex")==TileOf(target,b).ToString()
            :receiver==dst && previous.Known() && Members(previous).Length>0;
        return Observed(expected && Members(target).SequenceEqual(Members(previous).Concat(units).Order()),proof);
    }

    static TargetAssessment BattleDestination(J p,SimulationWitness a,SimulationWitness b,bool eventFound)
    {
        string battle=p.S("battleGuid"),id=p.S("battleUnitGuid");
        var old=Identified(a.Actual,"Battles",battle);var now=Identified(b.Actual,"Battles",battle);
        var first=Identified(old,"Units",id);var last=Identified(now,"Units",id);
        if(!first.Known() || !last.Known())return Unread("NoUniqueBattleUnitPair");
        // Deployment may precede round zero. Do not conflate an explicit -1
        // with missing data, or an observed relocation with an attributed event.
        bool placement=p.S("phase")=="Deployment";
        bool clock=old.P("Round").ValueKind==JsonValueKind.Number && old.P("Round").TryGetInt32(out int n) &&
            old.P("Round").Value()==p.S("round") && (placement?n>=-1:n>=0 && p.S("phase")=="ContenderRound");
        if(placement && (now.S("State")!="Deployment" || now.P("Round").ValueKind!=JsonValueKind.Number ||
            now.P("Round").Value()!=p.S("round") || first.S("State") is not ("Deployed" or "Deploying") ||
            last.S("State") is not ("Deployed" or "Deploying")))return Unread("DeploymentChanged");
        bool moved=old.S("Role") is "Attacker" or "Defender" && old.S("Role")==now.S("Role") &&
            old.S("State")==p.S("phase") && clock &&
            TileOf(first,a)>=0 && TileOf(last,b)>=0 && TileOf(first,a)!=TileOf(last,b) &&
            p.S("from")==TileOf(first,a).ToString() && p.S("tileIndex")==TileOf(last,b).ToString();
        if(!moved)return Observed(false,"TacticalPositions");
        return eventFound?Observed(true,"TacticalPositionsAndEvent"):
            new("ContextOnly",placement?"DeploymentPositionsNoAttributedEvent":"NoAttributedMovementEvent");
    }
}
