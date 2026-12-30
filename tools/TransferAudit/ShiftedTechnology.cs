using System.Text.Json;
using System.Text.RegularExpressions;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    sealed record TechnologyComparison(string Technology,int PlayerPosition,int SimulationPosition,
        int? ProjectionPosition,int Era,int SimulationFrame,int FixedPointScale,string Measure,decimal Player,
        decimal Independent,decimal? ProjectedForSameTechnology,string Status);

    // The original discrepancy remains in the record. A comparison by identity
    // must never credit an adjacent item merely because it costs the same.
    static TechnologyComparison? CompareShiftedTechnology(J raw,J v,int seat,int frame,int scale,string key,string basis)
    {
        if(ResolveFact(raw,v,seat,frame,scale,key,basis).Status!="DifferentTechnology" ||
            v.At("Technology.QueueSource").Value()!="Simulation.TechnologyQueue" ||
            v.At("Economy.FixedPointScale").D()!=scale || frame<0)return null;
        var focus=Regex.Match(key,@"^TechQ(0|[1-9]\d*)\.(Cost|Invested|Era)$",RegexOptions.CultureInvariant,TimeSpan.FromSeconds(1));
        if(!focus.Success || !int.TryParse(focus.Groups[1].Value,out int pos))return null;
        var player=v.P("Technology").List("Queue").ToArray();
        var direct=raw.At("Simulation.Science").List("Rows").ToArray();
        var projection=raw.List("Research").ToArray();
        string id=player[pos].S("DefinitionName");
        if(player.Where((q,i)=>q.P("QueueIndex").D()!=i).Any() || player.Length!=direct.Length || !player.Select(x=>x.S("DefinitionName")).SequenceEqual(direct.Select(x=>x.S("Definition"))))
            return null;
        string name=focus.Groups[2].Value;
        // An era is a native integer identifier. A scaled yield or a price
        // match cannot authenticate it. Keep an actual disagreement visible
        // even if this is the reason the other amounts must be withheld.
        static int? Era(J row){
            int n=row.I("EraIndex");
            return n>=0 && n<int.MaxValue && row.P("EraIndex").D()==n?n:null;
        }
        for(int i=0;i<player.Length;i++){
            if(Era(player[i]) is not int mine || Era(direct[i]) is not int theirs ||
                mine!=theirs && (name!="Era" || i!=pos))return null;
        }
        int era=player[pos].I("EraIndex");
        if(name=="Era"){
            int projected=Array.FindIndex(projection,row=>row.S("Definition")==id);
            int seen=direct[pos].I("EraIndex");
            return new(id,pos,pos,projected<0?null:projected,era,raw.At("Simulation.Frame").GetInt32(),scale,name,era,seen,
                projected<0?null:Era(projection[projected]),era==seen?"IndependentMatch":"IndependentMismatch");
        }
        string member=name=="Cost"?"Cost":"InvestedScience";
        decimal? Value(J value)=>NativeDecimal(value.P(name),scale);
        if(player[pos].P(member+"Exact").D() is not decimal shown || shown<0 ||
            player[pos].P(member).D() is not decimal mirror || (float)shown!=(float)mirror ||
            Value(direct[pos]) is not decimal actual || actual<0)return null;
        int found=Array.FindIndex(projection,x=>x.S("Definition")==id);
        decimal? amount=found<0 || projection[found].P("EraIndex").D()!=era?null:Value(projection[found]);
        return new(id,pos,pos,found<0?null:found,era,raw.At("Simulation.Frame").GetInt32(),scale,name,shown,actual,
            amount>=0?amount:null,shown==actual?"IndependentMatch":"IndependentMismatch");
    }
}
