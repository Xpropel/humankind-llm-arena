using System.Text.Json;
using System.Text.Json.Nodes;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    static void IndexControls(Action<bool,string> verify)
    {
        string head="### Exact | Camp cityId=736 @ (47,26)";
        string older="Pop=0/4 | Stability=0% → 40% Unrest | F/I/M/S=12/2/0/0, Influence=+1 (source sum), Faith=0, Growth=12";
        string detail="Pop=0/4 | Stability=0% (Unrest) → target 40% (Contentment) | F/I/M/S=12/2/0/0, Influence=+1 (source sum), Faith=0";
        string box="NetFood=12/t | GrowthBox=0/100 | StockDelta=+76.4/t";
        string body=$"[Panel input T1 E2 F83]\n[Panel page 1/1]\n## Your settlements | T1 | E2 | 1 records\n{head}\n{older}";
        J Data(object a)=>JsonSerializer.SerializeToElement(a);
        J Tool(string hash,int f=83,string target="")=>Data(new{ToolName="view_panel",Turn=1,EmpireIndex=2,Succeeded=true,
            ArgumentsJson=JsonSerializer.Serialize(new{tab="cities",targetId=target}),
            Delivery=new{InputFrame=83,ReturnedFrame=f,BodySha256=hash}});
        bool Page(J tool,string b)=>IndexPage(tool,b,2,1,83)!=null;
        string hash=Digest(body);var tool=Tool(hash);
        verify(Page(tool,body) && !Page(tool,body+" ") && !Page(Tool(hash,84),body),"20.index.bind");
        verify(!Page(Tool(hash,83,"736"),body) && !Page(tool,body.Replace("F83","F82")),"20.index.source");
        string foreign=body.Replace("E2","E1");
        verify(!Page(Tool(Digest(foreign)),foreign),"20.index.viewer");
        var h=Headers([head]);
        J Site(int ix=47,string status="Camp")=>Data(new{Id=736,Column=ix,Row=26,Status=status});
        J Simulator(int f=84)=>Data(new{Seat=2,Frame=f,EconomicReadback=1,Settlements=new[]{Site()}});
        J Projection(params J[] items)=>Data(new{Seat=2,OwnSites=items});
        verify(h is [{Id:"736",X:47,Y:26,Status:"Camp"}] && BindSite(h[0],Simulator(),Projection(Site()),2,83),"20.index.header");
        verify(!BindSite(h[0],Simulator(83),Projection(Site()),2,83) && !BindSite(h[0],Simulator(),Projection(Site(48)),2,83),"20.index.clock-tile");
        verify(!BindSite(h[0],Simulator(),Projection(Site(),Site()),2,83) && !BindSite(h[0],Simulator(),Projection(Site(47,"City")),2,83),"20.index.ambiguous");
        verify(IndexLines([older]) is {Label:"NetOnly",Values:["0","4","0","40","12","2","0","0","0","12"]},"20.index.net-only");
        verify(IndexLines([detail,box]) is {Label:"WithBox",Values:["0","4","0","40","12","2","0","0","0","12","0","100","+76.4"]},"20.index.separate");
        verify(IndexLines([older,box])==null && IndexLines([detail,box,box])==null && IndexLines([detail,older])==null,"20.index.composite");
        verify(IndexLines([detail,box.Replace("+76.4","-0.025")])?.Values[^1]=="-0.025" &&
            IndexLines([detail,box.Replace("+76.4","?")])?.Values[^1]=="?","20.index.negative-and-unknown");
        IndexRateControls(verify);
    }

    // Feed a signed index and synthetic native rows through the real receipt parser.
    // The cache and the independently reconstructed rates must be free to disagree.
    static void IndexRateControls(Action<bool,string> verify)
    {
        const string model="CityListToModel",cache="CityListCache";
        var at=DateTimeOffset.UnixEpoch.AddDays(12);
        var values=new{Population=5000,PopulationLimit=8000,StabilityCurrent=60000,StabilityTarget=72000,
            FoodProduced=32000,Industry=156000,Money=11000,Science=40800,Growth=4000,Stock=2000};
        var flags=new{Industry=true,Science=false};
        var city=new{Id=812,Column=4,Row=7,Status="City",Output=values,
            Modes=new{Flags=flags,Industry=205480,Science=40800}};
        var feed=new{city.Id,city.Column,city.Row,city.Status,Modes=new{Builder=new{IsToggledOn=true}},
            Measures=new{values.Population,values.PopulationLimit,values.StabilityCurrent,values.StabilityTarget,
                values.FoodProduced,Industry=205480,values.Money,values.Science,Faith=0,Net=values.Growth,
                values.Stock,Limit=120000,GainOrLoss=13000,ProductionNetBeforeAffinityBonus=values.Industry,
                ScienceNetBeforeAffinityBonus=values.Science}};
        var sim=new{Seat=2,Frame=81,ModeReadback=1,EconomicReadback=1,Settlements=new[]{city}};
        var sample=QJson(new{Turn=9,Frame=80,Revision=0,One=1000,DetailSchema=3,StarReadback=1,
            EconomicReadback=1,ModeReadback=1,BeganUtc=at.AddSeconds(-2),Utc=at.AddSeconds(-1),
            Seats=new[]{new{Seat=2,ModeReadback=1,Simulation=sim,OwnSites=new[]{feed}}}});
        JsonNode Seat(JsonNode x)=>x["Seats"]![0]!;
        JsonNode Sim(JsonNode x)=>Seat(x)["Simulation"]!;
        JsonNode City(JsonNode x)=>Sim(x)["Settlements"]![0]!;
        JsonNode Site(JsonNode x)=>Seat(x)["OwnSites"]![0]!;
        Trial Read(J source,string industry="205.48",string science="40.8",string kind="City",
            bool intact=true,bool complete=true,J? later=null)
        {
            var trial=new Trial(new QueueTest());
            trial.samples[(9,80)]=source;
            if(later.HasValue)trial.revisions[(9,80)]=[source,later.Value];
            string body=$"[Panel input T9 E2 F80]\n{SingleIndexLabel}\n## Your settlements | T9 | E2 | 1 records\n"+
                $"### Test | {kind} cityId=812 @ (4,7)\r\nPop=5/8 | Stability=60% (Stable) → target 72% (Stable) | "+
                $"F/I/M/S=32/{industry}/11/{science}, Influence=+1 (source sum), Faith=0\r\n"+
                "NetFood=4/t | GrowthBox=2/120 | StockDelta=+13/t";
            var tool=QJson(new{ToolName="view_panel",Turn=9,EmpireIndex=2,Round=8,ProviderCallSequence=16,
                Succeeded=true,OrderRows=0,VerifiedActions=0,ArgumentsJson="{\"tab\":\"cities\"}",
                Delivery=new{Schema=1,InputFrame=80,ReturnedFrame=80,InputObservation=22,ReturnedObservation=22,
                    InputCapturedAtUtc=at,ReturnedCapturedAtUtc=at,BodySha256=Digest(body),BodyChars=body.Length}});
            trial.CompareIndex(tool,intact?body:body.Replace("Pop=5","Pop=6"),null,complete);
            return trial;
        }
        Check Rate(Trial trial,string stage=model,string key="Industry")=>
            trial.checks.Single(x=>x.Stage==stage && x.Key=="812."+key);
        void Test(bool pass,string id)=>verify(pass,"index-rates."+id);
        var ok=Read(sample);
        Test(Rate(ok) is {Status:"Match",Expected:"205.48",Seen:"205.48"} &&
            Rate(ok,cache).Status=="Match" && Rate(ok,model,"Science").Expected=="40.8","builder");
        Test(ok.checks.Count(x=>x.Stage==model)==11 && ok.checks.Count(x=>x.Stage==cache)==13 &&
            ok.checks.All(x=>x.Status=="Match"),"same-columns");
        var detail=QJson(ok.sitePanels.Single()).P("PublishedRates");
        Test(detail.P("BaseIndustry").D()==156 && detail.P("ModifierIndustry").D()==205.48m &&
            detail.P("Queue").D()==205.48m && detail.B("IndustryMode"),"retained-base");
        var stale=QEdit(sample,n=>Site(n)["Measures"]!["Industry"]=156000);
        Test(Rate(Read(stale),cache).Status=="Mismatch" && Rate(Read(stale)).Status=="Match","stale-cache");
        Test(Rate(Read(stale,"156")) is {Status:"Mismatch",Expected:"205.48",Seen:"156"} &&
            Rate(Read(stale,"156"),cache).Status=="Match","base-cannot-substitute");
        var different=QEdit(sample,n=>City(n)["Modes"]!["Industry"]=205479);
        Test(Rate(Read(different)) is {Status:"Mismatch",Expected:"205.479",Seen:"205.48"},"exact");
        var future=QEdit(sample,n=>{
            n["Revision"]=1;n["BeganUtc"]=at.AddSeconds(1);n["Utc"]=at.AddSeconds(2);
        });
        Test(Rate(Read(different,later:future)).Status=="Mismatch","no-later-fill");
        Test(Rate(Read(sample,"?")).Status=="Missing","no-invented-display");
        var converted=QEdit(sample,n=>{
            var m=City(n)["Modes"]!;m["Flags"]!["Industry"]=false;m["Flags"]!["Science"]=true;m["Science"]=102300;
            Site(n)["Modes"]=new JsonObject{["Scientist"]=new JsonObject{["IsToggledOn"]=true}};
            var r=Site(n)["Measures"]!;r["Industry"]=0;r["Science"]=102300;
        });
        var on=Read(converted,"0","102.3");
        Test(Rate(on) is {Expected:"0",Status:"Match"} &&
            Rate(on,model,"Science") is {Expected:"102.3",Status:"Match"},"science-diversion");
        Test(Rate(Read(converted)).Status=="Mismatch" && Rate(Read(converted),model,"Science").Status=="Mismatch",
            "diversion-rejects-unadjusted");
        foreach(var (key,change) in new (string,Action<JsonNode>)[]{
            ("no-modes",n=>City(n)["Modes"]=null),("no-projection-tag",n=>Seat(n).AsObject().Remove("ModeReadback")),
            ("no-sim-tag",n=>Sim(n).AsObject().Remove("ModeReadback")),("no-root-tag",n=>n.AsObject().Remove("ModeReadback")),
            ("two-modes",n=>City(n)["Modes"]!["Flags"]!["Science"]=true),
            ("unknown-mode",n=>City(n)["Modes"]!["Flags"]!["Science"]=null),
            ("sentinel",n=>City(n)["Modes"]!["Industry"]=int.MaxValue),
            ("no-base",n=>City(n)["Output"]!["Industry"]=null)}){
            var missing=Read(QEdit(sample,change),"156");
            Test(Rate(missing).Status=="Unavailable" && Rate(missing,model,"Science").Status=="Unavailable" &&
                !QJson(missing.sitePanels.Single()).P("PublishedRates").Known(),key);
        }
        var legacy=QEdit(stale,n=>{
            foreach(var x in new[]{n,Seat(n),Sim(n)})x.AsObject().Remove("ModeReadback");
            City(n).AsObject().Remove("Modes");Site(n).AsObject().Remove("Modes");
        });
        Test(Rate(Read(legacy,"156")).Status=="Match" && Rate(Read(legacy)).Status=="Mismatch","legacy");
        var camp=QEdit(stale,n=>{
            foreach(var x in new[]{City(n),Site(n)}){x["Status"]="Camp";x["Modes"]=null;}
        });
        Test(Rate(Read(camp,"156",kind:"Camp")).Status=="Match","camp");
        foreach(var (key,change) in new (string,Action<JsonNode>)[]{
            ("overlap",n=>n["Utc"]=at.AddSeconds(1)),("frame",n=>Sim(n)["Frame"]=80),
            ("wrong-seat",n=>Sim(n)["Seat"]=1),("wrong-position",n=>City(n)["Row"]=8),
            ("duplicate",n=>Sim(n)["Settlements"]!.AsArray().Add(City(n).DeepClone()))}){
            var other=Read(QEdit(sample,change));
            Test(!other.checks.Any(x=>x.Stage==model && x.Key=="812.Industry") &&
                other.sitePanels.Single().Matched==false,key);
        }
        Test(Read(sample,intact:false).checks.Count==0 && Read(sample,complete:false).checks.Count==0,"receipt");
    }
}
