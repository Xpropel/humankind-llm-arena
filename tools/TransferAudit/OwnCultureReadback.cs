using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    static int DominanceSchema(J r)
    {
        bool field=r.P("OwnCultureReadback").ValueKind!=JsonValueKind.Undefined;
        if(field && (r.I("OwnCultureReadback")!=1 || EconomyVersion(r)!=1))return -1;
        foreach(var seat in r.List("Seats")){
            var sim=seat.P("Simulation");
            if(!sim.Known())continue;
            if(field ? sim.I("OwnCultureReadback")!=1 || sim.I("RegionReadback")!=1 :
                sim.P("OwnCultureReadback").ValueKind!=JsonValueKind.Undefined ||
                sim.List("Settlements").Any(x=>x.At("Land.Dominance").ValueKind!=JsonValueKind.Undefined))return -1;
        }
        return field?1:0;
    }

    // Only a boolean self/non-self relationship is observed. Neither a
    // foreign empire name nor the difference between unknown and none can
    // be established here. Require a complete reverse-linked own region.
    static string OwnDominance(J sim,J town,J view,int viewer)
    {
        var land=town.P("Land");var culture=land.P("Dominance");
        if(sim.I("Seat")!=viewer || viewer<0 || sim.I("OwnCultureReadback")!=1 || sim.I("RegionReadback")!=1 ||
            view.At("Meta.EmpireIndex").D()!=viewer || !PublishedAt(sim.I("Frame"),view.P("Meta").I("SandboxFrame")) ||
            culture.I("Viewer")!=viewer || culture.I("Updated")<0 || culture.I("Updated")>sim.I("Frame") ||
            !land.B("ReverseLinks") || !Areas(land,"Territories",out var regions) || !HasRows(culture,"Areas") ||
            !HasRows(view.P("Map"),"ExploredTerritories") || !PositiveId(town.P("Id").Value()))return "Unavailable";
        var cards=culture.List("Areas").ToArray();
        if(!cards.Select(c=>c.I("Territory")).Order().SequenceEqual(regions))return "Unavailable";
        var visible=view.P("Map").List("ExploredTerritories").Where(t=>t.P("SettlementGuid").Value()==town.P("Id").Value()).ToArray();
        if(!visible.Select(c=>c.I("TerritoryIndex")).Order().SequenceEqual(regions))return "Mismatch";
        foreach(var q in cards){
            if(q.P("OwnerMatches").ValueKind is not (JsonValueKind.True or JsonValueKind.False) ||
                q.P("SelfDominant").ValueKind is not (JsonValueKind.True or JsonValueKind.False))return "Unavailable";
            var t=visible.Single(x=>x.I("TerritoryIndex")==q.I("Territory"));
            if(t.P("DominantCultureEmpireIndex").ValueKind!=JsonValueKind.Number ||
                !t.P("DominantCultureEmpireIndex").TryGetInt32(out var side) ||
                side< -1 || side>=view.P("Meta").I("NumberOfMajorEmpires"))return "Unavailable";
            if(!q.B("OwnerMatches") || t.I("OwnerEmpireIndex")!=viewer || t.I("SettlementCenterTileIndex")!=
                town.I("Column")+(long)town.I("Row")*view.P("Meta").I("WorldWidth") || t.S("SettlementStatus")!=town.S("Status") ||
                q.B("SelfDominant")!=(side==viewer))return "Mismatch";
        }
        return "Match";
    }

    static TargetAssessment DominancePair(ActionWitness w,SimulationWitness a,SimulationWitness b,CulturalPoint x,CulturalPoint y)
    {
        if(a.Actual.I("OwnCultureReadback")!=1 || b.Actual.I("OwnCultureReadback")!=1)
            return new("ContextOnly","CulturalSettlementBalancesWithoutDominance");
        string Check(SimulationWitness s,CulturalPoint c,J view)
        {
            var site=Identified(s.Actual,"Settlements",c.Settlement);
            string proof=OwnDominance(s.Actual,site,view,w.Seat);
            if(proof!="Match")return proof;
            var rows=site.At("Land.Dominance").List("Areas").Where(k=>k.I("Territory")==c.Region).ToArray();
            return rows.Length==1 && rows[0].B("SelfDominant")==(c.Dominant==w.Seat)?"Match":"Mismatch";
        }
        string early=Check(a,x,w.Before),late=Check(b,y,w.After);
        if(early=="Mismatch" || late=="Mismatch")return Observed(false,"CulturalSelfDominance");
        return early=="Match" && late=="Match"?Observed(true,"CulturalSettlementBalancesAndSelfDominance"):
            Unread("CulturalDominanceMissing");
    }
}
