using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    // The visibility projection contains FaithNetFromDistricts. Simulation
    // contains every district and SumOfFaithInSettlement. Do not use any
    // one of those three meters as a stand-in for another one.
    readonly List<object> faithClocks=[];
    sealed record FaithReading(decimal Field,decimal Districts,decimal Total,int Rows);
    static FaithReading? ThreeFaithMeters(J source,J visible,int t,int e,int f,int scale,string id)
    {
        var m=visible.P("Meta");int width=m.I("WorldWidth"),height=m.I("WorldHeight");
        if(e<0 || t<=0 || f<0 || width<1 || height<1 || scale<=0 || !PositiveId(id) ||
            !m.B("IsAlive") || m.P("WorldSeed").Known() || !HasRows(visible,"UnavailableSections") ||
            visible.List("UnavailableSections").Any() || m.I("Turn")!=t || m.I("EmpireIndex")!=e ||
            m.I("SandboxFrame")!=f || m.I("SeatObservationSequence")<1 ||
            Stamp(m,"CapturedAtUtc") is not {} playerTime || m.S("GameId")=="" || m.S("LoadId")=="" ||
            visible.P("Economy").I("FixedPointScale")!=scale || source.I("One")!=scale ||
            source.S("Game")!=m.S("GameId") || source.S("Load")!=m.S("LoadId") ||
            source.I("Turn")!=t || source.I("Frame")!=f || CityFaithVersion(source)!=1 ||
            source.I("Revision")<0 || source.I("Tiles")!=(long)width*height ||
            Stamp(source,"BeganUtc") is not {} began || Stamp(source,"Utc") is not {} observed ||
            observed<began || observed>playerTime ||
            source.List("Seats").Where(x=>x.I("Seat")==e).Take(2).ToArray() is not [var slot] ||
            visible.List("Settlements").Where(x=>x.P("SettlementGuid").Value()==id).Take(2).ToArray() is not [var city])return null;
        var sim=slot.P("Simulation");var direct=Identified(sim,"Settlements",id);var projected=Identified(slot,"OwnSites",id);
        if(!direct.Known() || !projected.Known() || projected.S("Status")!="City" || projected.I("TileIndex")!=city.I("TileIndex") ||
            !ExactSite(projected,city,width,height) || sim.I("Seat")!=e || !PublishedAt(sim.I("Frame"),f) ||
            sim.I("CityFaithReadback")!=1 || NativeDecimal(projected.At("Measures.Faith"),scale) is not decimal field ||
            !HasRows(city,"Districts") || !UniquePositive(city.List("Districts").Select(x=>x.P("DistrictGuid").Value()).ToArray()) ||
            field!=city.At("LiveMeasures.ExactYields.Faith").D() ||
            CityFaithTest(direct,city,width,height,scale) is not ("Match" or "DistrictSumMismatch"))return null;
        var proof=direct.P("Belief");
        if(NativeDecimal(proof.P("DistrictSum"),scale) is not decimal sum || NativeDecimal(proof.P("Total"),scale) is not decimal total ||
            total!=city.At("LiveMeasures.SumOfFaithInSettlementExact").D())return null;
        return new(field,sum,total,proof.List("Rows").Count());
    }

    // Later updates of the same frame are saved as context only. In
    // particular a later update cannot earn credit for an earlier view.
    static FaithReading? LaterFaithMeter(J source,J later,J view,int t,int e,int f,int scale,string id)
    {
        if(Stamp(view.P("Meta"),"CapturedAtUtc") is not {} when || Stamp(later,"BeganUtc") is not {} began || began<=when ||
            Stamp(later,"Utc") is not {} end || end<began || later.I("Revision")<1 ||
            later.I("Revision")!=(long)source.I("Revision")+1 || later.S("Token")=="" || source.S("Token")!=later.S("Token") ||
            source.I("Process")<=0 || source.I("Process")!=later.I("Process") || later.S("Game")!=source.S("Game") ||
            later.S("Load")!=source.S("Load") || later.I("Turn")!=t || later.I("Frame")!=f ||
            later.I("One")!=scale || later.I("Tiles")!=source.I("Tiles") || CityFaithVersion(later)!=1 ||
            ThreeFaithMeters(source,view,t,e,f,scale,id) is not {} initial ||
            later.List("Seats").Where(x=>x.I("Seat")==e).Take(2).ToArray() is not [var next])return null;
        var prior=source.List("Seats").Single(x=>x.I("Seat")==e);
        var priorCity=Identified(prior,"OwnSites",id);var nextCity=Identified(next,"OwnSites",id);
        var prev=Identified(prior.P("Simulation"),"Settlements",id);
        var sim=next.P("Simulation");var direct=Identified(sim,"Settlements",id);
        if(sim.I("CityFaithReadback")!=1 || sim.I("Seat")!=e || !PublishedAt(sim.I("Frame"),f) ||
            !nextCity.Known() || !direct.Known() || nextCity.S("Status")!="City" || direct.S("Status")!="City" ||
            priorCity.I("TileIndex")!=nextCity.I("TileIndex") || new[]{"Column","Row"}.Any(key=>
                priorCity.I(key)!=nextCity.I(key) || prev.I(key)!=direct.I(key)) ||
            NativeDecimal(nextCity.At("Measures.Faith"),scale) is not decimal value ||
            !SameData(prev.P("Belief"),direct.P("Belief")))return null;
        return initial with{Field=value};
    }
    void RecordFaithClocks(J source,J v,int t,int e,int f,int scale,string hash,bool first)
    {
        if(CityFaithVersion(source)!=1 || !revisions.TryGetValue((t,f),out var group))return;
        var m=v.P("Meta");int index=RevisionFor(group,Stamp(m,"CapturedAtUtc"));
        if(index<0 || index!=source.I("Revision") || !group[index].Equals(source))return;
        var later=index+1<group.Count?group[index+1]:default;
        foreach(var town in v.List("Settlements").Where(c=>c.S("Status")=="City")){
            string id=town.P("SettlementGuid").Value();
            var bound=ThreeFaithMeters(source,v,t,e,f,scale,id);
            // Preserve the legacy cross-meter discrepancy, including its frame.
            // Add the independent agreement separately without changing any prior score.
            if(bound==null && !v.P("Meta").P("SeatObservationSequence").Known())continue;
            var following=bound!=null && later.Known()?LaterFaithMeter(source,later,v,t,e,f,scale,id):null;
            string context=bound==null?"Unbound":bound.Field==bound.Districts?"Same":
                following==null?"Distinct":following.Field==bound.Districts?"LaterProjectionEqualsRows":"StillDistinct";
            faithClocks.Add(new{Turn=t,Seat=e,Frame=f,Observation=m.I("SeatObservationSequence"),First=first,
                City=id,ViewSha256=hash,At=Stamp(m,"CapturedAtUtc"),Selected=index,SampleEnd=Stamp(source,"Utc"),
                Meters=bound,Context=context,LaterSampleBegin=following==null?null:Stamp(later,"BeganUtc"),
                LaterSampleEnd=following==null?null:Stamp(later,"Utc"),LaterMeters=following});
        }
    }
}