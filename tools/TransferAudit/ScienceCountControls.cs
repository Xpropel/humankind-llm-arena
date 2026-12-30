using System.Text.Json;
using System.Text.Json.Nodes;
using J=System.Text.Json.JsonElement;
using static Source;
internal sealed partial class Trial
{
    static void ScienceCountControls(Action<bool,string> check,Func<J,Action<JsonNode>,J> edit){
        J Data(object x)=>JsonSerializer.SerializeToElement(x);
        var techs=new[]{"Technology_A","Technology_B","Technology_C"};
        var rows=techs.Select((name,i)=>new{DefinitionName=name,EraIndex=3,QueueIndex=i,
            Cost=912,CostExact=912,InvestedScience=i==0?415.77m:0m,InvestedScienceExact=i==0?415.77m:0m,
            State="Available",IsInQueue=true}).ToArray();
        var view=Data(new{Meta=new{Turn=147,EmpireIndex=0,IsAlive=true,SeatObservationSequence=99,
                GameId="g",LoadId="l",WorldWidth=76,WorldHeight=43,SandboxFrame=742},
            UnavailableSections=Array.Empty<string>(),Economy=new{FixedPointScale=1000,ResearchNet=122.44m,ResearchNetExact=122.44m},
            Technology=new{Queue=rows,QueueConstraints=Array.Empty<object>(),AllTechnologies=rows,QueueViewerEmpireIndex=0,
                QueueObserved=true,QueueSource="Simulation.TechnologyQueue",ResearchStockExact=0,ResearchNetExact=122.44m,ResearchNet=122.44m}});
        var raw=Data(new{Seat=0,Research=new[]{new{Definition="Technology_A"},new{Definition="Technology_B"}},
            Simulation=new{Seat=0,Frame=743,Science=new{Updated=739,Stock=0,Rate=122440,Rows=techs.Select((name,i)=>
                new{Index=23+i,Definition=name,EraIndex=3,Cost=912000,Invested=i==0?415770:0})}}});
        QueueCountProof? Read(J player,J native)=>ReviewScienceCount(native,player,0,147,742,1000,"AsOf");
        check(Read(view,raw) is {State:"QueueAndCatalogMatch",ProjectionLength:2,PlayerLength:3,NativeLength:3,MatchedRows:3,SharedPrefix:2}
            && ResolveFact(raw,view,0,742,1000,"Tech.Count","AsOf").Status=="SimulationAgreesWithPlayer","106.count-and-order");
        check(ReviewScienceCount(raw,view,0,147,742,1000,"Prior")==null && ReviewScienceCount(raw,view,0,146,742,1000,"AsOf")==null &&
            ReviewScienceCount(raw,view,0,147,742,100,"AsOf")==null,"106.scope");
        JsonNode Tech(JsonNode x)=>x["Technology"]!;
        JsonNode Simulation(JsonNode x)=>x["Simulation"]!["Science"]!;
        foreach(var (key,change) in new (string,Action<JsonNode>)[]{
            ("game",n=>n["Meta"]!["GameId"]=""),("viewer",n=>n["Meta"]!["EmpireIndex"]=1),
            ("turn",n=>n["Meta"]!["Turn"]=148),("stamp",n=>n["Meta"]!["SandboxFrame"]=743),
            ("seed",n=>n["Meta"]!["WorldSeed"]=0),("obs",n=>n["Meta"]!["SeatObservationSequence"]=0),
            ("missing",n=>n["UnavailableSections"]!.AsArray().Add("Science")),
            ("source",n=>Tech(n)["QueueSource"]="Previous"),("seat",n=>Tech(n)["QueueViewerEmpireIndex"]=1),
            ("hidden",n=>Tech(n)["QueueObserved"]=false),("gap",n=>Tech(n)["Queue"]![1]!["QueueIndex"]=2),
            ("lost",n=>Tech(n)["AllTechnologies"]![1]!["IsInQueue"]=false),("done",n=>Tech(n)["AllTechnologies"]![1]!["State"]="Completed"),
            ("legacy",n=>Tech(n)["Queue"]![0]!["Cost"]=911),("rate",n=>Tech(n)["ResearchNet"]=0),
            ("overlap",n=>Tech(n)["AllTechnologies"]!.AsArray().Add(Tech(n)["AllTechnologies"]![0]!.DeepClone()))})
            check(Read(edit(view,change),raw)==null,"106.player-"+key);
        foreach(var (k,chg) in new (string,Action<JsonNode>)[]{
            ("clock",n=>n["Simulation"]!["Frame"]=744),("seat",n=>n["Simulation"]!["Seat"]=1),
            ("updated",n=>Simulation(n)["Updated"]=744),("dup",n=>Simulation(n)["Rows"]![1]!["Index"]=23),
            ("incomplete",n=>Simulation(n)["Rows"]!.AsArray().RemoveAt(2)),
            ("alternative",n=>n["Research"]!.AsArray().Add(new JsonObject{{"Definition","Technology_C"}}))})
            check(Read(view,edit(raw,chg))==null,"106.source-"+k);
        foreach(var (k,chg) in new (string,Action<JsonNode>)[]{
            ("cost",n=>n["Cost"]=912001),("investment",n=>n["Invested"]=1),("era",n=>n["EraIndex"]=4),
            ("same-price-other-tech",n=>n["Definition"]="Technology_D")})
            check(Read(view,edit(raw,n=>chg(Simulation(n)["Rows"]![2]!))) is {State:"DifferentNativeRow",MatchedRows:2,Sequence:null},
                "106.changes-"+k);
        check(Read(view,edit(raw,n=>{
            Simulation(n)["Rows"]![1]!["Definition"]="Technology_C";
            Simulation(n)["Rows"]![2]!["Definition"]="Technology_B";
        })) is {State:"DifferentNativeRow",MatchedRows:1},"106.permutation");
        check(Read(edit(view,n=>Tech(n)["AllTechnologies"]![2]!["EraIndex"]=4),raw) is {State:"DifferentCatalogRow",MatchedRows:2},
            "106.catalog");
        check(Read(view,edit(raw,n=>Simulation(n)["Stock"]=1)) is {State:"DifferentQueueReading"} &&
            Read(view,edit(raw,n=>Simulation(n)["Rate"]=-10)) is {State:"DifferentQueueReading"},"106.rate-and-stock");
    }
}