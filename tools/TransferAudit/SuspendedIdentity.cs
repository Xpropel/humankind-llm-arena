using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    // Identity and the native inactive flag only. Never substitute this result
    // for a production, resource quantity or complete roster comparison.
    static string SuspendedObservation(J town,J city,J view,int viewer,int width,int height,int published,int sampled)
    {
        if(viewer<0 || width<=0 || height<=0 || (long)width*height>1000000 || published<0 ||
           (long)published+1!=sampled || view.At("Meta.SandboxFrame").D()!=published ||
           view.At("Meta.WorldWidth").D()!=width || view.At("Meta.WorldHeight").D()!=height ||
           view.At("Meta.SeatObservationSequence").D() is not >0 || town.I("Updated")<0 || town.I("Updated")>sampled ||
           town.S("UnlistedExtractorGuard")!="ResourceClock" || town.S("ResourceClockKind")!="Unset" ||
           town.P("UnlistedExtractors").ValueKind!=JsonValueKind.Null || !HasRows(town,"SuspendedExtractorIdentity") ||
           town.S("Status")!="City" || city.S("Status")!="City" || !PositiveId(town.P("Id").Value()) ||
           town.P("Id").Value()!=city.P("SettlementGuid").Value() || !UniqueKeys(town) || !UniqueKeys(city) ||
           !ExactSite(town,city,width,height) || !DistinctFacilities(town,width,height) || !HasRows(city,"Districts"))
           return "Unavailable";
        var old=town.List("Extractors").ToArray();
        var rows=town.List("SuspendedExtractorIdentity").ToArray();
        if(rows.Length is 0 or >10000 || old.Any(x=>x.P("Listed").ValueKind!=JsonValueKind.Undefined))return "Unavailable";
        string[] fields=["Id","Column","Row","Territory","Definition","Inactive","Resource","Ledger","Listed"];
        var all=old.Concat(rows).ToArray();
        var present=city.List("Districts").Where(x=>x.B("ExtractResource")).ToArray();
        if(!all.Select(x=>x.P("Id").Value()).Order().SequenceEqual(present.Select(x=>x.P("DistrictGuid").Value()).Order()) ||
           all.Select(x=>x.P("Id").Value()).Distinct().Count()!=all.Length ||
           all.Select(x=>(x.I("Column"),x.I("Row"))).Distinct().Count()!=all.Length)return "Mismatch";
        foreach(var d in rows){
            if(d.ValueKind!=JsonValueKind.Object || !d.EnumerateObject().Select(x=>x.Name).Order().SequenceEqual(fields.Order()) ||
               !MemoryName(d.S("Definition")) || d.S("Inactive")!="CityBesieged" ||
               !BoundOutsideExtractor(view,city,d,viewer,width,height))return "Mismatch";
        }
        return "Match";
    }
}
