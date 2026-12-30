using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;
internal sealed partial class Trial
{
    static int CityFaithVersion(J sample)=>sample.P("CityFaithReadback").ValueKind==JsonValueKind.Undefined?0:
        sample.I("CityFaithReadback")==1 && EconomyVersion(sample)==1?1:-1;

    // Both meters use Faith units. One comes from the city property, the
    // other from an independently bound collection. They need not be equal.
    static string CityFaithTest(J direct,J visible,int width,int height,int scale)
    {
        if(width<=0 || height<=0 || (long)width*height>int.MaxValue || scale<=0 ||
           !PositiveId(direct.P("Id").Value()) || direct.P("Id").Value()!=visible.P("SettlementGuid").Value() ||
           !ExactSite(direct,visible,width,height) || direct.S("Status")!="City" || visible.S("Status")!="City")
            return "Unbound";
        var belief=direct.P("Belief");var stats=visible.P("LiveMeasures");
        if(!HasRows(belief,"Rows") || !HasRows(visible,"Districts") ||
           NativeDecimal(belief.P("Total"),scale) is not decimal total ||
           NativeDecimal(belief.P("DistrictSum"),scale) is not decimal sum ||
           stats.P("SumOfFaithInSettlementExact").D() is not decimal shownTotal ||
           stats.At("ExactYields.Faith").D() is not decimal shownSum)return "Unavailable";
        var readings=new Dictionary<int,decimal>();
        foreach(var row in belief.List("Rows")){
            if(row.ValueKind!=JsonValueKind.Array || row.GetArrayLength()!=3 ||
               row[0].ValueKind!=JsonValueKind.Number || row[1].ValueKind!=JsonValueKind.Number ||
               !row[0].TryGetInt32(out int x) || !row[1].TryGetInt32(out int y) ||
               x<0 || y<0 || x>=width || y>=height || NativeDecimal(row[2],scale) is not decimal n ||
               !readings.TryAdd(y*width+x,n))return "InvalidRoster";
        }
        if(readings.Count==0 || readings.Values.Sum()!=sum)return "InvalidAggregate";
        var seen=new HashSet<int>();bool differs=false;
        bool Mirror(J number,decimal exact)=>number.ValueKind==JsonValueKind.Number && number.TryGetSingle(out float v) &&
            float.IsFinite(v) && (float)exact==v;
        foreach(var district in visible.List("Districts")){
            int tile=district.I("TileIndex");
            if(tile<0 || district.P("Column").D()!=tile%width || district.P("Row").D()!=tile/width ||
                !seen.Add(tile) || !readings.TryGetValue(tile,out decimal value))return "DifferentRoster";
            if(district.At("Yields.Faith").D()==null)return "Unavailable";
            if(!Mirror(district.At("Yields.Faith"),value))differs=true;
        }
        if(seen.Count!=readings.Count)return "DifferentRoster";
        if(differs)return "DistrictMismatch";
        if(!Mirror(visible.At("Yields.Faith"),shownSum) || !Mirror(stats.P("SumOfFaithInSettlement"),shownTotal))
            return "MirrorMismatch";
        if(sum!=shownSum)return "DistrictSumMismatch";
        if(total!=shownTotal)return "TotalMismatch";
        return "Match";
    }

    void ObserveCityFaith(J direct,J v,int turn,int seat,int frame,int scale,string clock,bool first)
    {
        string stage=first?"SimulationCityFaith":"SimulationCityFaithRepeat";
        void Mark(string field,string result)=>CheckValue(stage,turn,seat,0,frame,field,"Match",result,result switch {
            "Match"=>"Match","OffClock"=>"OffClock","Unavailable"=>"Unavailable",
            "Unbound" or "InvalidAggregate" or "InvalidRoster"=>"Ambiguous", _=>"Mismatch"});
        if(clock!="AsOf" || !PublishedAt(direct.I("Frame"),frame) || direct.I("Seat")!=seat ||
            v.At("Meta.SandboxFrame").D()!=frame || v.At("Meta.Turn").D()!=turn || v.At("Meta.EmpireIndex").D()!=seat)
            {Mark("Clock","OffClock");return;}
        if(direct.I("CityFaithReadback")!=1 || v.At("Economy.FixedPointScale").D()!=scale ||
            !HasRows(direct,"Settlements") || !HasRows(v,"Settlements"))
            {Mark("Schema","Unavailable");return;}
        var native=direct.List("Settlements").ToArray();var towns=v.List("Settlements").ToArray();
        var ids=native.Select(x=>x.P("Id").Value()).Order().ToArray();
        if(!ids.All(PositiveId) || ids.Distinct().Count()!=ids.Length ||
            !ids.SequenceEqual(towns.Select(x=>x.P("SettlementGuid").Value()).Order()))
            {Mark("Roster","Unbound");return;}
        foreach(var site in native.Where(x=>x.S("Status")=="City")){
            string id=site.P("Id").Value();var town=towns.Single(x=>x.P("SettlementGuid").Value()==id);
            string state=CityFaithTest(site,town,v.P("Meta").I("WorldWidth"),
                v.P("Meta").I("WorldHeight"),scale);
            Mark(id+".Faith",state);
        }
    }
}
