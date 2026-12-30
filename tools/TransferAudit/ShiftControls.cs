using System.Text.Json;
using System.Text.Json.Nodes;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    static void ShiftControls(Action<bool,string> check,Func<J,Action<JsonNode>,J> edit)
    {
        var data=JsonSerializer.SerializeToElement(new{
            Seat=2, Research=new[]{new{Definition="X",EraIndex=1,Invested=1000,Cost=45000},new{Definition="Y",EraIndex=1,Invested=0,Cost=25000}},
            Simulation=new{Seat=2,Frame=1077,Science=new{Rows=new[]{new{Definition="Y",EraIndex=1,Invested=0,Cost=25000},
                new{Definition="X",EraIndex=1,Invested=1000,Cost=45000}}}}});
        var v=JsonSerializer.SerializeToElement(new{
            Meta=new{EmpireIndex=2,SandboxFrame=1076},Economy=new{FixedPointScale=1000},
            Technology=new{QueueObserved=true,QueueViewerEmpireIndex=2,QueueSource="Simulation.TechnologyQueue",Queue=new[]{
                new{DefinitionName="Y",QueueIndex=0,EraIndex=1,Cost=25,CostExact=25m,InvestedScience=0,InvestedScienceExact=0m},
                new{DefinitionName="X",QueueIndex=1,EraIndex=1,Cost=45,CostExact=45m,InvestedScience=1,InvestedScienceExact=1m}}}});
        TechnologyComparison? Compare(J a,J b,string key="TechQ0.Cost",string basis="AsOf")=>
            CompareShiftedTechnology(a,b,2,1076,1000,key,basis);
        check(Compare(data,v) is {Status:"IndependentMatch",ProjectionPosition:1,PlayerPosition:0,Independent:25,ProjectedForSameTechnology:25},
            "41.shifted-cost");
        check(Compare(data,v,"TechQ1.Invested") is {Status:"IndependentMatch",ProjectionPosition:0,Independent:1,Technology:"X"},
            "41.shifted-invested");
        check(Compare(edit(data,n=>n["Research"]![1]!["Definition"]="Z"),v) is {Status:"IndependentMatch",ProjectionPosition:null,ProjectedForSameTechnology:null},
            "41.shifted-no-peer");
        check(Compare(edit(data,n=>n["Simulation"]!["Science"]!["Rows"]![0]!["Cost"]=30000),v) is {Status:"IndependentMismatch"},
            "41.shifted-amount-disagrees");
        check(Compare(data,v,"TechQ0.Definition")==null && Compare(data,v,"TechQ2.Invested")==null &&
            Compare(data,v,"TechQ1.Invested","Latest")==null,"41.invalid-key-or-time");
        foreach(string key in new[]{"Seat","Frame"})
            check(Compare(edit(data,n=>n["Simulation"]![key]=0),v)==null,"41.bad-source."+key);
        foreach(string key in new[]{"Definition","EraIndex","Cost"}){
            check(Compare(edit(data,n=>n["Simulation"]!["Science"]!["Rows"]![0]![key]=null),v)==null,"41.bad-native."+key);
        }
        foreach(string key in new[]{"DefinitionName","EraIndex","Cost","CostExact","QueueIndex"})
            check(Compare(data,edit(v,n=>n["Technology"]!["Queue"]![0]![key]=null))==null,"41.bad-view."+key);
        check(Compare(data,edit(v,n=>n["Technology"]!["Queue"]![0]!["Cost"]=26))==null,"41.mirror");
        check(Compare(data,edit(v,n=>n["Technology"]!["Queue"]![1]!["DefinitionName"]="Y"))==null,"41.duplicate");
        check(Compare(data,edit(v,n=>n["Technology"]!["QueueSource"]="Projection"))==null,"41.other-source");
        check(Compare(data,edit(v,n=>n["Economy"]!["FixedPointScale"]=100))==null,"41.scale");
        check(Compare(edit(data,n=>n["Simulation"]!["Science"]!["Rows"]![1]!["Definition"]="Z"),v)==null,"41.other-item");
        J cross=edit(data,n=>{
            n["Research"]![1]!["EraIndex"]=2;n["Simulation"]!["Science"]!["Rows"]![0]!["EraIndex"]=2;});
        J switched=edit(v,n=>n["Technology"]!["Queue"]![0]!["EraIndex"]=2);
        const string era="TechQ0.Era";
        check(Compare(cross,switched,era) is {Technology:"Y",PlayerPosition:0,SimulationPosition:0,ProjectionPosition:1,
            Measure:"Era",Player:2,Independent:2,ProjectedForSameTechnology:2,Status:"IndependentMatch"},"79.era-swap");
        check(Compare(cross,switched,"TechQ1.Era") is {Technology:"X",Player:1,Independent:1,Status:"IndependentMatch"},
            "79.era-reciprocal");
        check(Compare(data,switched,era) is {Player:2,Independent:1,ProjectedForSameTechnology:1,Status:"IndependentMismatch"} &&
            Compare(data,switched,"TechQ0.Cost")==null,"79.era-independent");
        check(Compare(cross,switched,era,"Latest")==null && Compare(cross,switched,"TechQ01.Era")==null &&
            Compare(cross,switched,"TechQ1.ERA")==null,"79.strict-key");
        check(Compare(edit(cross,n=>n["Research"]![1]!["Definition"]="Z"),switched,era) is
            {ProjectionPosition:null,ProjectedForSameTechnology:null,Status:"IndependentMatch"},"79.era-no-prior");
        check(Compare(edit(cross,n=>n["Research"]![1]!["EraIndex"]=3),switched,era) is
            {ProjectedForSameTechnology:3,Independent:2,Status:"IndependentMatch"},"79.era-keeps-counterevidence");
        check(Compare(edit(cross,n=>n["Simulation"]!["Science"]!["Rows"]![1]!["EraIndex"]=4),switched,era)==null,
            "79.other-era");
        check(Compare(edit(cross,n=>n["Research"]![0]!["Definition"]="Y"),switched,era)==null &&
            Compare(cross,edit(switched,n=>n["Technology"]!["Queue"]![1]!["QueueIndex"]=0),era)==null,"79.ambiguous");
        foreach(var bad in new decimal[]{-1,1.25m,int.MaxValue,(decimal)int.MaxValue+1}){
            J wrong=edit(cross,n=>n["Simulation"]!["Science"]!["Rows"]![0]!["EraIndex"]=bad);
            J broken=edit(switched,n=>n["Technology"]!["Queue"]![0]!["EraIndex"]=bad);
            check(Compare(wrong,switched,era)==null && Compare(cross,broken,era)==null,"79.era-bad-"+bad);
        }
    }
}
