using J=System.Text.Json.JsonElement;
using System.Text.Json;
using System.Text.Json.Nodes;
using static Source;

internal sealed partial class Trial
{
    // Test-only constructor. Does not enter the production file-reading path.
    sealed record QueueTest;
    private Trial(QueueTest _){
        path=output=game=load=id="";m=default;calls=tools=orders=views=[];
        live=preparation=false;
    }
    static J QJson(object? obj)=>JsonSerializer.SerializeToElement(obj);
    static J QEdit(J original,Action<JsonNode> edit){
        var n=JsonNode.Parse(original.GetRawText())!; edit(n); return QJson(n);
    }
    static object QRow(int pos,bool projected=false)=>new{
        Index=pos+10,Definition="TechItem"+pos,EraIndex=2+pos,Cost=10000+pos*1000,Invested=projected?0:3000+pos*1000};
    static J QSample(int revision=0,string baseline="prefix"){
        var desired=new[]{QRow(0),QRow(1)};
        var research=baseline switch{
            "empty"=>Array.Empty<object>(),"prefix"=>new[]{QRow(0)},"swapped"=>desired.Reverse().ToArray(),
            "short"=>new[]{QRow(1)},"paid"=>new[]{QRow(0,true),QRow(1)},
            "equal"=>desired,"other"=>new[]{QRow(0),QRow(2)},_=>throw new ArgumentException()};
        var link=new{Id=31,Definition="Contribute",Shared=true,Column=-1,Row=-1,TileIndex=-1,Invested=0,Cost=int.MaxValue};
        var root=new{VerifiedSlot=true,Seat=1,Participation="Contribute",Project="SharedPool",Status="InConstruction",Tile=20,Cost=40000,Invested=19000};
        var simulation=new{Seat=1,Frame=101,ProjectReadback=1,Science=new{Updated=99,Rate=2000,Stock=3000,Rows=desired},
           Settlements=new[]{new{Id=21,Construction=new{Count=1,Updated=98,Items=new[]{link}}}},
           Projects=new[]{new{Contributors=new[]{21},Observed=root}}};
        var actor=new{Seat=1,Research=research,Simulation=simulation,OwnSites=new[]{new{Id=21,Constructions=new[]{link}}}};
        int step=revision*4;
        return QJson(new{Turn=11,Frame=100,Game="A",Load="B",One=1000,DetailSchema=3,Revision=revision,
            BeganUtc=$"2030-02-02T00:00:{step:00}Z",Utc=$"2030-02-02T00:00:{step+1:00}Z",Seats=new[]{actor}});
    }
    static J QView(){
        object Player(int i)=>new{QueueIndex=i,DefinitionName="TechItem"+i,EraIndex=2+i,
            Cost=10+i,CostExact=10+i,InvestedScience=3+i,InvestedScienceExact=3+i,IsInQueue=true,State="Queued"};
        var rows=new[]{Player(0),Player(1)};
        var item=new{ConstructionId=31,QueueIndex=0,Category="EmpireWideConstructionParticipation",DefinitionName="Contribute",
            TargetTileIndex=-1,TargetColumn=-1,TargetRow=-1,ProductionCostExact=40,InvestedProductionExact=19,
            Presentation=new{ProductionCostExact=(decimal?)null,ProductionInvestedExact=0}};
        var project=new{IsAllocated=true,ParticipantsObserved=true,VisibleSiteOnly=false,EmpireIndex=1,
            Status="InConstruction",DefinitionName="SharedPool",ParticipationDefinitionName="Contribute",
            CostExact=40,InvestedExact=19,ParticipatingSettlementGuids=new[]{21},TileIndex=20};
        return QJson(new{Meta=new{EmpireIndex=1,Turn=11,SandboxFrame=100,GameId="A",LoadId="B",IsAlive=true,
              WorldWidth=12,WorldHeight=12,SeatObservationSequence=8,CapturedAtUtc="2030-02-02T00:00:03Z"},
           Economy=new{FixedPointScale=1000,ResearchNet=2,ResearchNetExact=2},UnavailableSections=Array.Empty<string>(),
           Technology=new{QueueObserved=true,QueueViewerEmpireIndex=1,QueueSource="Simulation.TechnologyQueue",Queue=rows,
              AllTechnologies=rows,QueueConstraints=Array.Empty<object>(),ResearchStockExact=3,ResearchNet=2,ResearchNetExact=2},
           Settlements=new[]{new{SettlementGuid=21,ObservedConstructionQueueLength=1,ConstructionQueue=new[]{item}}},
           WondersAndProjects=new{EmpireWideConstructions=new[]{project}}});
    }
    const string QProjectField="Site21Q0.Invested";
    static Discrepancy QCapture(Trial t,J sample,J view,string key,string stage="NativeQueue",string basis="AsOf"){
        int start=t.checks.Count;
        t.checks.Add(new(stage,11,1,0,100,key,"Mismatch","observed","different"));
        var raw=sample.List("Seats").First();
        t.RecordDiscrepancies(sample,raw,view,basis,Digest(view.GetRawText()),start);
        if(t.checks.Count!=start+1 || t.checks[^1].Status!="Mismatch")throw new InvalidOperationException();
        return t.discrepancies[^1];
    }
    static Discrepancy QCompare(J sample,J view,string key="Tech.Count",J later=default,string clock="AsOf"){
        var test=new Trial(new QueueTest());test.revisions[(11,100)]=later.Known()?[sample,later]:[sample];
        return QCapture(test,sample,view,key,basis:clock);
    }
    static void QueueOriginControls(Action<bool,string> check){
        int n=0;
        void Test(string group,Func<bool> run)=>check(run(),"QueueContext."+group+"."+(++n));
        var v=QView();var first=QSample();var next=QSample(1,"equal");
        Test("science",()=>QCompare(first,v,later:next) is
           {Result:"SimulationAgreesWithPlayer",SameScienceQueue.State:"QueueAndCatalogMatch",
             QueueReading:{Basis:"ProjectedPrefix",LaterDiagnostic:"ProjectionConverged",LaterRevision:1}});
        Test("science",()=>QCompare(QSample(0,"empty"),v).QueueReading?.Basis=="EmptyProjection");
        Test("science",()=>QCompare(QEdit(first,n=>n["Seats"]![0]!["Research"]=null),v).QueueReading==null);
        Test("science",()=>QCompare(QEdit(first,n=>n["Seats"]![0]!.AsObject().Remove("Research")),v).QueueReading==null);
        Test("science",()=>QCompare(QEdit(first,n=>n["Seats"]![0]!["Research"]!.AsArray().Add(n["Seats"]![0]!["Research"]![0]!.DeepClone())),v,"TechQ1.Definition").QueueReading==null);
        Test("science",()=>QCompare(first,v).QueueReading is {Basis:"ProjectedPrefix",LaterDiagnostic:null});
        Test("science",()=>QCompare(first,v,later:QSample(1)).QueueReading?.LaterDiagnostic=="ProjectionUnchanged");
        Test("science",()=>QCompare(first,v,later:QSample(1,"other")).QueueReading?.LaterDiagnostic=="ProjectionChanged");
        Test("science",()=>QCompare(QSample(0,"short"),v).QueueReading?.Basis=="DifferentLength");
        Test("science",()=>QCompare(QSample(0,"paid"),v,"TechQ0.Invested").QueueReading?.Basis=="InvestedOnly");
        Test("science",()=>QCompare(QSample(0,"swapped"),v,"TechQ0.Definition").QueueReading?.Basis=="OrderOnly");
        Test("science",()=>QCompare(QSample(0,"swapped"),v,"TechQ1.Invested").QueueReading?.Basis=="OrderOnly");
        Test("science",()=>QCompare(QSample(0,"other"),v,"TechQ1.Definition").QueueReading?.Basis=="OtherProjectionDifference");
        Test("science",()=>QCompare(QSample(0,"equal"),v).QueueReading==null);
        foreach(int stamp in new[]{0,99,100,101})
           Test("stamp",()=>QCompare(QEdit(first,x=>x["Seats"]![0]!["Simulation"]!["Science"]!["Updated"]=stamp),v)
               .QueueReading?.Basis=="ProjectedPrefix");
        foreach(string reason in new[]{"Ambiguous","AfterCapture","NoCaptureClock","NoSampleClock","SamplingOverlap"})
           Test("clock",()=>QCompare(first,v,clock:reason).QueueReading==null);
        foreach(Action<JsonNode> mutate in new Action<JsonNode>[]{
           x=>x["Meta"]!["GameId"]="B",x=>x["Meta"]!["LoadId"]="C",x=>x["Meta"]!["SandboxFrame"]=101,
           x=>x["Meta"]!["IsAlive"]=false,x=>x["Meta"]!["EmpireIndex"]=2,x=>x["Meta"]!["Turn"]=12,
           x=>x["Economy"]!["FixedPointScale"]=100,x=>x["Meta"]!["CapturedAtUtc"]=null,
           x=>x["Meta"]!["CapturedAtUtc"]="2030-02-02T00:00:00Z",
           x=>x["Meta"]!["CapturedAtUtc"]="2030-02-02T00:00:04Z",
           x=>x["Meta"]!["CapturedAtUtc"]="2030-02-02T00:00:05Z",
           x=>x["Technology"]!["QueueSource"]="AI",x=>x["Technology"]!["QueueViewerEmpireIndex"]=0,
           x=>x["Technology"]!["QueueObserved"]=false,x=>x["Technology"]!["ResearchStockExact"]=4,
           x=>x["Technology"]!["ResearchNetExact"]=4,x=>x["Technology"]!["Queue"]![0]!["QueueIndex"]=1,
           x=>x["Technology"]!["AllTechnologies"]![0]!["IsInQueue"]=false,
           x=>x["Technology"]!["AllTechnologies"]![1]!["CostExact"]=140,
           x=>x["Technology"]!["AllTechnologies"]![1]!["InvestedScienceExact"]=140,
           x=>x["Technology"]!["AllTechnologies"]![0]!["EraIndex"]=8,
           x=>x["Technology"]!["Queue"]![0]!["EraIndex"]=8,
           x=>x["UnavailableSections"]!.AsArray().Add("Science")
        }) Test("invalid_view",()=>QCompare(first,QEdit(v,mutate),later:next).QueueReading==null);
        foreach(Action<JsonNode> mutate in new Action<JsonNode>[]{
           x=>x["Game"]="else",x=>x["Load"]="else",x=>x["Frame"]=101,x=>x["Turn"]=12,x=>x["One"]=10,x=>x["Revision"]=2,
           x=>x["Seats"]!.AsArray().Add(x["Seats"]![0]!.DeepClone()),
           x=>x["Seats"]![0]!["Seat"]=0,x=>x["Seats"]![0]!["Simulation"]!["Seat"]=0,
           x=>x["Seats"]![0]!["Simulation"]!["Frame"]=100,x=>x["Seats"]![0]!["Simulation"]!["Frame"]=102,
           x=>x["Seats"]![0]!["Simulation"]!["Science"]!["Updated"]=-1,
           x=>x["Seats"]![0]!["Simulation"]!["Science"]!["Updated"]=102,
           x=>x["Seats"]![0]!["Simulation"]!["Science"]!["Rows"]![0]!["Index"]=11,
           x=>x["Seats"]![0]!["Simulation"]!["Science"]!["Rows"]![0]!["Index"]=int.MaxValue,
           x=>x["Seats"]![0]!["Research"]![0]!["EraIndex"]=int.MaxValue,
           x=>x["Seats"]![0]!["Simulation"]!["Science"]!["Rows"]![0]!["Cost"]=int.MaxValue,
           x=>x["Seats"]![0]!["Simulation"]!["Science"]!["Rows"]![0]!["Definition"]="wrong",
           x=>x["Seats"]![0]!["Research"]![0]!["Cost"]=int.MaxValue,
           x=>x["Seats"]![0]!["Research"]![0]!["Invested"]=null,
           x=>x["Seats"]![0]!["Research"]![0]!["Definition"]=""
        }){
           Test("bad_scope",()=>QCompare(QEdit(first,mutate),v).QueueReading==null);
           Test("unusable_later",()=>QCompare(first,v,later:QEdit(next,mutate)).QueueReading is
                   {Basis:"ProjectedPrefix",LaterDiagnostic:null});
        }
        foreach(Action<JsonNode> mutate in new Action<JsonNode>[]{
           x=>x["Seats"]![0]!["Simulation"]!["Science"]!["Rows"]![0]!["Index"]=24,
           x=>x["Seats"]![0]!["Simulation"]!["Science"]!["Rows"]![0]!["Invested"]=9,
           x=>x["Seats"]![0]!["Simulation"]!["Science"]!["Stock"]=0,
           x=>x["Seats"]![0]!["Simulation"]!["Science"]!["Updated"]=100,
           x=>x["Seats"]![0]!["Simulation"]!["Science"]!["Rows"]![0]!["EraIndex"]=10
        }) Test("unusable_later",()=>QCompare(first,v,later:QEdit(next,mutate)).QueueReading is
                   {Basis:"ProjectedPrefix",LaterDiagnostic:null});
        Test("shared",()=>QCompare(first,v,QProjectField) is {Result:"ProjectTotalMatches",
           QueueReading:{Basis:"DistinctLevelsVerified",Invested:{Projection:"Zero",City:"Zero",Presentation:"Zero"},
                         Cost:{Projection:"MaxSentinel",City:"MaxSentinel",Presentation:"Null"}}});
        Test("shared",()=>QCompare(first,QEdit(v,n=>n["Settlements"]![0]!["ConstructionQueue"]![0]!["Presentation"]!
              .AsObject().Remove("ProductionCostExact")),QProjectField).QueueReading?.Cost?.Presentation=="Absent");
        foreach(var pair in new (object? Input,string State)[]{(int.MaxValue,"MaxSentinel"),(int.MinValue,"MinSentinel"),
              (-1,"Negative"),(0,"Zero"),(1,"Positive"),(0.5m,"Invalid"),((long)int.MaxValue+1,"Invalid"),
              ("1","Invalid"),(null,"Null")})
            Test("shapes",()=>QuantityShape(QJson(pair.Input),true)==pair.State);
        Test("shapes",()=>QuantityShape(default,true)=="Absent");
        Test("shapes",()=>QuantityShape(QJson(1.5m),false)=="Positive");
        foreach(Action<JsonNode> mutate in new Action<JsonNode>[]{
           x=>x["Seats"]![0]!["Simulation"]!["ProjectReadback"]=0,
           x=>x["Seats"]![0]!["Simulation"]!["Projects"]![0]!["Observed"]!["Seat"]=2,
           x=>x["Seats"]![0]!["Simulation"]!["Projects"]![0]!["Observed"]!["Project"]="another",
           x=>x["Seats"]![0]!["Simulation"]!["Projects"]![0]!["Observed"]!["Tile"]=-1,
           x=>x["Seats"]![0]!["Simulation"]!["Projects"]![0]!["Observed"]!["Invested"]=0,
           x=>x["Seats"]![0]!["Simulation"]!["Projects"]![0]!["Observed"]!["Cost"]=int.MaxValue,
           x=>x["Seats"]![0]!["Simulation"]!["Projects"]![0]!["Contributors"]![0]=22,
           x=>x["Seats"]![0]!["Simulation"]!["Projects"]![0]!["Observed"]!["VerifiedSlot"]=false,
           x=>x["Seats"]![0]!["Simulation"]!["Settlements"]![0]!["Construction"]!["Items"]![0]!["Shared"]=false,
           x=>x["Seats"]![0]!["Simulation"]!["Settlements"]![0]!["Construction"]!["Items"]![0]!["Id"]=32,
           x=>x["Seats"]![0]!["OwnSites"]![0]!["Constructions"]![0]!["Definition"]="else",
        })Test("wrong_parent",()=>QCompare(QEdit(first,mutate),v,QProjectField).QueueReading==null);
        foreach(var state in new[]{"LocalProjectionMismatch","LocalUiMismatch","ProjectOnlyPartialLocalReading","ProjectOnlyNoLocalReading"}){
           Test("local_scope",()=>{
              J sample=first,view=v;
              if(state=="LocalProjectionMismatch")sample=QEdit(first,n=>n["Seats"]![0]!["OwnSites"]![0]!["Constructions"]![0]!["Invested"]=1000);
              if(state=="LocalUiMismatch")view=QEdit(v,n=>n["Settlements"]![0]!["ConstructionQueue"]![0]!["Presentation"]!["ProductionInvestedExact"]=1);
              if(state=="ProjectOnlyPartialLocalReading")view=QEdit(v,n=>n["Settlements"]![0]!["ConstructionQueue"]![0]!["Presentation"]=null);
              if(state=="ProjectOnlyNoLocalReading")sample=QEdit(first,n=>n["Seats"]![0]!["Simulation"]!["Settlements"]![0]!["Construction"]!["Items"]![0]!["Invested"]=null);
              return QCompare(sample,view,QProjectField).QueueReading?.Basis==state;
           });
        }
        // A valid pooled total does not verify a conflicting local price.
        {
            var priced=QEdit(first,n=>{
                n["Seats"]![0]!["OwnSites"]![0]!["Constructions"]![0]!["Cost"]=13000;
                n["Seats"]![0]!["Simulation"]!["Settlements"]![0]!["Construction"]!["Items"]![0]!["Cost"]=14000;
            });
            var shown=QEdit(v,n=>n["Settlements"]![0]!["ConstructionQueue"]![0]!["Presentation"]!["ProductionCostExact"]=14);
            Test("metric",()=>QCompare(priced,shown,"Site21Q0.Cost").QueueReading?.Basis=="LocalProjectionMismatch");
            Test("metric",()=>QCompare(priced,shown,QProjectField).QueueReading?.Basis=="DistinctLevelsVerified");
            var same=QEdit(priced,n=>n["Seats"]![0]!["OwnSites"]![0]!["Constructions"]![0]!["Cost"]=14000);
            var wrong=QEdit(shown,n=>n["Settlements"]![0]!["ConstructionQueue"]![0]!["Presentation"]!["ProductionCostExact"]=12);
            Test("metric",()=>QCompare(same,wrong,"Site21Q0.Cost").QueueReading?.Basis=="LocalUiMismatch");
            var badInvestment=QEdit(shown,n=>n["Settlements"]![0]!["ConstructionQueue"]![0]!["Presentation"]!["ProductionInvestedExact"]=1);
            Test("metric",()=>QCompare(same,badInvestment,"Site21Q0.Cost").QueueReading?.Basis=="DistinctLevelsVerified");
        }
        foreach(var field in new[]{"Tech.Count",QProjectField}){
           Test("repeat",()=>{
              var t=new Trial(new QueueTest());t.revisions[(11,100)]=[first];QCapture(t,first,v,field);
              return QCapture(t,first,v,field,"NativeQueueRepeat").QueueReading?.Repeat=="SameRevisionAndReadings";
           });
           Test("repeat",()=>{
              var t=new Trial(new QueueTest());t.revisions[(11,100)]=[first];QCapture(t,first,v,field);
              var second=QSample(1);t.revisions[(11,100)].Add(second);
              return QCapture(t,second,QEdit(v,n=>n["Meta"]!["CapturedAtUtc"]="2030-02-02T00:00:06Z"),field,
                   "NativeQueueRepeat").QueueReading?.Repeat=="DifferentRevision";
           });
           Test("repeat",()=>{
              var t=new Trial(new QueueTest());t.revisions[(11,100)]=[first];
              return QCapture(t,first,v,field,"NativeQueueRepeat").QueueReading?.Repeat=="NoComparableFirst";
           });
        }
    }
}
