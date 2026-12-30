using System.Text.Json;
using System.Text.Json.Nodes;
using J=System.Text.Json.JsonElement;
using static Source;
internal sealed partial class Trial
{
    static void BookControls(Action<bool,string> check,Func<J,Action<JsonNode>,J> edit)
    {
        J Row(object data)=>JsonSerializer.SerializeToElement(data);
        var view=Row(new{Meta=new{EmpireIndex=1,Turn=17,SandboxFrame=74,IsAlive=true},UnavailableSections=Array.Empty<string>(),
            Technology=new{CompletedCount=1,AllTechnologies=new[]{
                new{DefinitionName="Tech_A",EraIndex=1,State="Completed",IsInQueue=false,Cost=87m,CostExact=87m,InvestedScience=87m,InvestedScienceExact=87m},
                new{DefinitionName="Tech_B",EraIndex=2,State="Available",IsInQueue=true,Cost=100m,CostExact=100m,InvestedScience=2.5m,InvestedScienceExact=2.5m}}}});
        var sim=Row(new{Seat=1,Frame=75,TechnologyReadback=1,TechnologyBook=new{Viewer=1,Updated=74,Completed=1,Rows=new[]{
            new{Index=4,Definition="Tech_B",EraIndex=2,State="Available",Queued=true,Cost=100000,Invested=2500},
            new{Index=0,Definition="Tech_A",EraIndex=1,State="Completed",Queued=false,Cost=87000,Invested=87000}}}});
        var sample=Row(new{DetailSchema=3,ScienceOfferReadback=1,TechnologyReadback=1,Seats=new[]{new{Simulation=sim}}});
        check(TechnologyVersion(sample)==1 && TechnologyVersion(Row(new{}))==0,"147.schema");
        foreach(var (label,mutate) in new (string,Action<JsonNode>)[]{
            ("missing",n=>n.AsObject().Remove("TechnologyReadback")),("changed",n=>n["TechnologyReadback"]=2),
            ("version",n=>n["DetailSchema"]=2),("base",n=>n["ScienceOfferReadback"]=null),
            ("nested",n=>n["Seats"]![0]!["Simulation"]!["TechnologyReadback"]=null),
            ("untagged",n=>n["Seats"]![0]!["Simulation"]!.AsObject().Remove("TechnologyBook"))})
            check(TechnologyVersion(edit(sample,mutate))==-1,"147.schema-"+label);
        var x=ReadResearchBook(view,sim,17,1,74,1000);
        check(x.State=="Match" && x.Visible==2 && x.Verified==2,"147.complete");
        foreach(var (label,mutate) in new (string,Action<JsonNode>)[]{
            ("null",n=>n["TechnologyBook"]=null),("missing",n=>n["TechnologyBook"]!["Rows"]=null),
            ("seat",n=>n["Seat"]=2),("time",n=>n["Frame"]=80),("viewer",n=>n["TechnologyBook"]!["Viewer"]=3),
            ("stamp",n=>n["TechnologyBook"]!["Updated"]=76),("version",n=>n["TechnologyReadback"]=null),
            ("repeat",n=>n["TechnologyBook"]!["Rows"]![1]!["Definition"]="tech_b"),
            ("index",n=>n["TechnologyBook"]!["Rows"]![1]!["Index"]=4),
            ("state",n=>n["TechnologyBook"]!["Rows"]![1]!["Queued"]=true),("count",n=>n["TechnologyBook"]!["Completed"]=0)})
            check(ReadResearchBook(view,edit(sim,mutate),17,1,74,1000).State=="Unavailable","147.ignore-"+label);
        foreach(var (label,mutate) in new (string,Action<JsonNode>)[]{
            ("definition",n=>n["DefinitionName"]="Tech_C"),("case",n=>n["DefinitionName"]="tech_a"),
            ("duplicate",n=>n["DefinitionName"]="Tech_B"),("era",n=>n["EraIndex"]=3),("state",n=>n["State"]="Available"),
            ("unbound",n=>n["IsInQueue"]=null),("position",n=>n["IsInQueue"]=true),
            ("cost",n=>n["CostExact"]=87.1m),("approx",n=>n["Cost"]=86),("precision",n=>n["InvestedScience"]=null),
            ("progress",n=>{n["InvestedScience"]=86.999m;n["InvestedScienceExact"]=86.999m;})})
            check(ReadResearchBook(edit(view,n=>mutate(n["Technology"]!["AllTechnologies"]![0]!)),sim,17,1,74,1000).State=="Mismatch","147.diff-"+label);
        check(ReadResearchBook(edit(view,n=>n["Technology"]!["CompletedCount"]=0),sim,17,1,74,1000).State=="Mismatch","147.total");
        check(ReadResearchBook(view,sim,17,1,74,100).State=="Mismatch","147.scale");
        check(ReadResearchBook(view,sim,16,1,74,1000).State=="Unavailable","147.turn");
    }
}
