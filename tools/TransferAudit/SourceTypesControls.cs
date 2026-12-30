using System.Text.Json;
using System.Text.Json.Nodes;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    // Synthetic records only. No archive reads or mutations of the caller's check rows.
    void SourceTypesControls(Action<bool,string> verify)
    {
        const string pop="TotalCitiesPopulation",exact="Site7.Faith",mirror="Site7.Yields.Faith";
        J root=Parse("""{"DetailSchema":3,"Turn":1,"Frame":3,"PopulationReadback":1,"CityFaithReadback":1}""");
        J source=Parse("""{"Seat":1,"IsAlive":true,"Simulation":{"Seat":1,"Frame":4,"CityFaithReadback":1,"PopulationReadback":1},"TotalCitiesPopulation":174,"OwnSites":[{"Id":7,"Status":"City","Measures":{"Faith":9000}}]}""");
        J view=Parse("""{"Meta":{"BridgeVersion":"0.6.20","IsAlive":true,"EmpireIndex":1,"Turn":1,"SandboxFrame":3},"Economy":{"TotalCitiesPopulation":174},"Settlements":[{"SettlementGuid":7,"Status":"City","LiveMeasures":{"ExactYields":{"Faith":9}},"Yields":{"Faith":9}}]}""");
        J Edit(J row,Action<JsonNode> change){
            var n=JsonNode.Parse(row.GetRawText())!;change(n);return JsonSerializer.SerializeToElement(n);
        }
        J Site(Action<JsonNode> change)=>Edit(source,n=>change(n["OwnSites"]![0]!));
        J Town(Action<JsonNode> change)=>Edit(view,n=>change(n["Settlements"]![0]!));
        Check[] Compare(J a,J b,bool first=true,bool legacy=false){
            int start=checks.Count;
            try{
                CompareDetails(b,a,1,1,3,1000,first,!legacy && RequiredProjectionMeter(root,a,b,"CityFaithReadback"));
                CompareNativeChoices(b,a,1,1,3,first,!legacy && RequiredProjectionMeter(root,a,b,"PopulationReadback"));
                return checks.Skip(start).Where(x=>x.Key==pop || x.Key==exact || x.Key==mirror).ToArray();
            }finally{checks.RemoveRange(start,checks.Count-start);}
        }
        void Test(string name,bool ok)=>verify(ok,"SourceTypes276."+name);
        bool All(Check[] rows,string status,string? marker=null)=>rows.Length==2 &&
            rows.All(x=>x.Status==status && (marker==null || x.Seen==marker));
        Check[] Faith(J a,J b,bool legacy=false)=>Compare(a,b,legacy:legacy).Where(x=>x.Key!=pop).ToArray();
        Check People(J a,J b,bool legacy=false)=>Compare(a,b,legacy:legacy).Single(x=>x.Key==pop);
        var clean=Compare(source,view);
        Test("clean",clean.Length==3 && clean.All(x=>x.Status=="Match") && clean.SequenceEqual(Compare(source,view,legacy:true)));
        var old=Edit(source,n=>{n[pop]=169;n["OwnSites"]![0]!["Measures"]!["Faith"]=0;});
        var stale=Compare(old,view);
        Test("preserveDrift",stale.Length==3 && stale.All(x=>x.Status=="Mismatch") &&
            stale.SequenceEqual(Compare(old,view,legacy:true)));
        var again=Compare(old,view,false);
        Test("repeat",again.Length==3 && again.All(x=>x.Stage.EndsWith("Repeat") && x.Status=="Mismatch"));
        var badCount=Edit(source,n=>n[pop]="174");
        Test("textCount",People(badCount,view,true).Status=="Match" &&
            People(badCount,view) is {Status:"Mismatch",Seen:"MalformedSource"});
        Test("textDisplay",People(source,Edit(view,n=>n["Economy"]![pop]="174")) is {Status:"Mismatch",Seen:"MalformedPlayer"});
        Test("missingCount",People(Edit(source,n=>n.AsObject().Remove(pop)),view) is {Status:"Missing",Seen:"MissingSource"});
        Test("badCount",People(Edit(source,n=>n[pop]=-1),Edit(view,n=>n["Economy"]![pop]=-1))
            is {Status:"Mismatch",Seen:"MalformedSource"});
        Test("nullCount",People(source,Edit(view,n=>n["Economy"]![pop]=null)) is {Status:"Missing",Seen:"MissingPlayer"});
        var badExact=Town(s=>s["LiveMeasures"]!["ExactYields"]!["Faith"]="9");
        Test("textExact",All(Faith(source,badExact,true),"Match") &&
            Faith(source,badExact).Single(x=>x.Key==exact) is {Status:"Mismatch",Seen:"MalformedPlayer"});
        Test("textMirror",Faith(source,Town(s=>s["Yields"]!["Faith"]="9")).Single(x=>x.Key==mirror)
            is {Status:"Mismatch",Seen:"MalformedPlayer"});
        var absent=Site(s=>s.AsObject().Remove("Measures"));
        Test("missingBlock",Faith(absent,view,true).Length==0 && All(Faith(absent,view),"Missing","MissingSource"));
        Test("nullSource",All(Faith(Site(s=>s["Measures"]!["Faith"]=null),view),"Missing","MissingSource"));
        Test("badBlock",All(Faith(Site(s=>s["Measures"]="bad"),view),"Mismatch","MalformedSource"));
        var empty=Town(s=>{s["Yields"]!["Faith"]=null;s["LiveMeasures"]!["ExactYields"]!["Faith"]=null;});
        var deleted=Town(s=>{s["Yields"]!.AsObject().Remove("Faith");s["LiveMeasures"]!["ExactYields"]!.AsObject().Remove("Faith");});
        foreach(var (label,raw) in new[]{("String","\"9000\""),("Fraction","9.5"),("Boolean","false"),("OutOfRange","2147483648")}){
            var bad=Site(s=>s["Measures"]!["Faith"]=JsonNode.Parse(raw));
            Test("malformed"+label,All(Faith(bad,empty,true),"NativeSentinel") &&
                All(Faith(bad,empty),"Mismatch","MalformedSource"));
        }
        foreach(int raw in new[]{int.MinValue,int.MaxValue}){
            var edge=Site(s=>s["Measures"]!["Faith"]=raw);
            Test("extreme"+(raw<0?"Low":"High"),All(Faith(edge,empty),"NativeSentinel") &&
                All(Faith(edge,deleted),"Missing","MissingPlayer") && All(Faith(edge,view),"Mismatch","UnexpectedPlayer"));
        }
        Test("missingMirror",Faith(source,Town(s=>s["Yields"]!.AsObject().Remove("Faith")))
            .Single(x=>x.Key==mirror) is {Status:"Missing",Seen:"MissingPlayer"});
        Test("zero",All(Faith(Site(s=>s["Measures"]!["Faith"]=0),Town(s=>{
            s["Yields"]!["Faith"]=0;s["LiveMeasures"]!["ExactYields"]!["Faith"]=0;})),"Match"));
        var inactive=Edit(absent,n=>{n["IsAlive"]=false;n.AsObject().Remove("Simulation");n.AsObject().Remove(pop);});
        var retired=Edit(view,n=>{n["Meta"]!["IsAlive"]=false;n.AsObject().Remove("Economy");});
        Test("inactive",Compare(inactive,retired) is [{Status:"NoSource"}]);
        Test("legacy",Compare(badCount,Edit(view,n=>n["Meta"]!["BridgeVersion"]="0.6.19")).SequenceEqual(Compare(badCount,view,legacy:true)));
        Test("noChannel",Faith(Edit(absent,n=>n["Simulation"]!.AsObject().Remove("CityFaithReadback")),view).Length==0 &&
            !RequiredProjectionMeter(Edit(root,n=>n.AsObject().Remove("PopulationReadback")),source,view,"PopulationReadback"));
        Test("scope",!RequiredProjectionMeter(root,Edit(source,n=>n["IsAlive"]=false),view,"CityFaithReadback") &&
            !RequiredProjectionMeter(root,Edit(source,n=>n["Simulation"]!["Seat"]=2),view,"PopulationReadback") &&
            !RequiredProjectionMeter(root,Edit(source,n=>n["Simulation"]!["Frame"]=3),view,"CityFaithReadback") &&
            !RequiredProjectionMeter(Edit(root,n=>n["DetailSchema"]=2),source,view,"PopulationReadback"));
        Test("camp",Faith(Edit(absent,n=>n["OwnSites"]![0]!["Status"]="Camp"),Town(s=>s["Status"]="Camp")).Length==0);
    }
}
