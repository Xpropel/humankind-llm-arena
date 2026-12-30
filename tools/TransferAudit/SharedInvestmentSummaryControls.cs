using System.Text.Json.Nodes;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    static void SharedInvestmentSummaryControls(Action<bool,string> check)
    {
        void Test(bool ok,string name)=>check(ok,"SharedInvestmentReview."+name);
        JsonNode City(JsonNode n)=>n["Settlements"]![0]!;
        JsonNode Row(JsonNode n)=>City(n)["ConstructionQueue"]![0]!;
        JsonNode Actor(JsonNode n)=>n["Seats"]![0]!;
        JsonNode Sim(JsonNode n)=>Actor(n)["Simulation"]!;
        JsonNode Local(JsonNode n)=>City(Sim(n))["Construction"]!["Items"]![0]!;
        JsonNode Project(JsonNode n)=>Sim(n)["Projects"]![0]!;
        void Position(JsonNode city){
            city["Status"]="City";city["Column"]=2;city["Row"]=4;city["TileIndex"]=50;
        }
        var view=QEdit(QView(),n=>{
            var m=n["Meta"]!;m["BridgeVersion"]="0.6.20";m["EmpireGuid"]=77;m["NumberOfMajorEmpires"]=4;
            Position(City(n));City(n)["CurrentProductionInvested"]=19;
            City(n)["Workplaces"]=new JsonArray(new[]{"Food","Industry","Money","Science"}
                .Select(x=>(JsonNode)new JsonObject{{"WorkplaceType",x}}).ToArray());
            Row(n)["ProductionCost"]=40;Row(n)["InvestedProduction"]=19;
            Row(n)["Presentation"]!["ConstructionQueueFrame"]=98;
        });
        var sample=QEdit(QSample(0,"equal"),n=>{
            foreach(string key in new[]{"Version","EconomicReadback","BilateralReadback",
                "CommandReadback","TravelReadback","ProjectReadback"})n[key]=1;
            n["Process"]=7;n["Token"]="fixture";n["Tiles"]=144;
            Actor(n)["IsAlive"]=true;Position(Actor(n)["OwnSites"]![0]!);
            Sim(n)["EconomicReadback"]=1;Position(City(Sim(n)));Local(n)["Placed"]=false;
        });
        string digest=Digest(view.GetRawText());
        // Run the real comparison and companion builders. The synthetic turn
        // deliberately has no player request, payment or command.
        void Observe(Trial t,J raw,J v,bool first){
            string sha=Digest(v.GetRawText()),basis="AsOf",suffix=first?"":"Repeat";
            var owner=raw.List("Seats").Single();var sim=owner.P("Simulation");int scale=raw.I("One");
            if(first)t.revisions[(11,100)]=[raw];
            int start=t.checks.Count;
            t.CompareDetails(v,owner,11,1,100,scale,first);
            t.CheckValue("SimulationClock"+suffix,11,1,0,100,"Viewer","1",sim.P("Seat").Value());
            t.CheckValue("SimulationClock"+suffix,11,1,0,100,"Frame","101",sim.P("Frame").Value());
            t.EconomicReadback(v,sim,11,1,100,scale,first);
            t.RegisterDirect(raw,sim,v.P("Meta"),sha,11,1,100,scale,basis);
            t.projectionByView[sha]=owner;
            t.ProjectRows(raw,owner,v,11,1,100,scale,basis,sha,first);
            t.RecordDiscrepancies(raw,owner,v,basis,sha,start);
            var note=SampleQuality(11,1,100,basis,t.checks.Skip(start));
            t.observationProof[sha]=note;t.queueSampleRanges[note]=(start,t.checks.Count);
            t.NoteQueueSources(raw,owner,v,basis,sha,first);
        }
        SharedConflictCounts Read(Action<Trial>? edit=null,J raw=default,J v=default){
            var t=new Trial(new StampedFixture());
            Observe(t,raw.Known()?raw:sample,v.Known()?v:view,true);
            edit?.Invoke(t);
            var rows=t.checks.ToArray();int count=rows.Count(x=>x.Status=="Mismatch");
            string Companions()=>QJson(new{Source=t.QueueSourceReport(),Index=t.ProjectViewIndex(),Facts=t.Differences()}).GetRawText();
            string prior=Companions();
            var actual=t.SharedInvestmentReview(count);
            if(actual!=t.SharedInvestmentReview(count) || !rows.SequenceEqual(t.checks) || Companions()!=prior ||
               actual.RawConflicts!=count || actual.RemainingRawConflictsToReview!=count-actual.ExplainedSharedInvestments ||
               actual.ScoreCredit!=0 || !actual.DiagnosticOnly)throw new InvalidOperationException("Shared scope changed evidence");
            return actual;
        }
        Test(Read()==new SharedConflictCounts(1,1,0,0),"held-share");
        Test(Read(t=>t.CheckValue("NativeQueue",11,1,0,100,"Tech.Count","2","3"))==
            new SharedConflictCounts(2,1,0,1),"unrelated-remains");
        Test(Read(raw:QEdit(sample,n=>{
            Actor(n)["OwnSites"]![0]!["Constructions"]![0]!["Invested"]=2125;Local(n)["Invested"]=2125;
        }),v:QEdit(view,n=>Row(n)["Presentation"]!["ProductionInvestedExact"]=2.125m))==
            new SharedConflictCounts(1,1,0,0),"nonzero-local");
        // Two distinct queue heads can refer to a single pooled amount. Count the
        // raw comparisons, never sum the parent's investment across both towns.
        void AddTown(JsonNode parent,string key,bool projected,bool player,int construction){
            var town=parent[key]![0]!.DeepClone();town[player?"SettlementGuid":"Id"]=22;
            town["Column"]=3;town["TileIndex"]=51;
            var items=player?town["ConstructionQueue"]:projected?town["Constructions"]:town["Construction"]!["Items"];
            items![0]![player?"ConstructionId":"Id"]=construction;
            parent[key]!.AsArray().Add(town);
        }
        J TwoCities(int construction)=>QEdit(sample,n=>{
            AddTown(Actor(n),"OwnSites",true,false,construction);AddTown(Sim(n),"Settlements",false,false,construction);
            Project(n)["Contributors"]!.AsArray().Add(22);
        });
        J both=QEdit(view,n=>{
            AddTown(n,"Settlements",false,true,32);
            n["WondersAndProjects"]!["EmpireWideConstructions"]![0]!["ParticipatingSettlementGuids"]!.AsArray().Add(22);
        });
        Test(Read(raw:TwoCities(32),v:both)==new SharedConflictCounts(2,2,0,0),"two-distinct-raw-rows");
        Test(Read(raw:TwoCities(31),v:QEdit(both,n=>n["Settlements"]![1]!["ConstructionQueue"]![0]!["ConstructionId"]=31))==
            new SharedConflictCounts(2,0,0,2),"reused-construction");
        var again=QEdit(view,n=>{
            n["Meta"]!["SeatObservationSequence"]=9;
            n["Meta"]!["CapturedAtUtc"]="2030-02-02T00:00:04Z";
        });
        Test(Read(t=>Observe(t,sample,again,false))==new SharedConflictCounts(2,2,1,0),"separate-repeat");
        Test(Read(t=>Observe(t,sample,QEdit(again,n=>Row(n)["Presentation"]!["ConstructionQueueFrame"]=97),false))==
            new SharedConflictCounts(2,1,0,1),"repeat-needs-own-witness");
        Test(Read(t=>Observe(t,sample,QEdit(again,n=>n["Meta"]!["SeatObservationSequence"]=8),false))==
            new SharedConflictCounts(2,0,0,2),"ambiguous-observation");
        Test(Read(t=>{
            Observe(t,sample,again,false);
            t.projectViewCells.RemoveAll(c=>c.Field=="Cost"?c.View.FirstComparedAtFrame:!c.View.FirstComparedAtFrame);
        })==new SharedConflictCounts(2,0,0,2),"no-cross-view-stitch");
        void Deny(string name,Action<Trial>? edit=null,J raw=default,J v=default)=>
            Test(Read(edit,raw,v) is {RawConflicts:>0,ExplainedSharedInvestments:0,IncludedRepeatRows:0},name);
        Deny("ordinary",raw:QEdit(sample,n=>Local(n)["Shared"]=false),v:QEdit(view,n=>Row(n)["Category"]="SettlementImprovement"));
        Deny("wrong-parent",raw:QEdit(sample,n=>Project(n)["Observed"]!["Project"]="Elsewhere"));
        Deny("wrong-contributor",raw:QEdit(sample,n=>Project(n)["Contributors"]![0]=22));
        Deny("wrong-city",raw:QEdit(sample,n=>City(Sim(n))["Id"]=22));
        Deny("duplicate-parent",raw:QEdit(sample,n=>Sim(n)["Projects"]!.AsArray().Add(Project(n).DeepClone())));
        Deny("price-missing",raw:QEdit(sample,n=>Local(n).AsObject().Remove("Cost")));
        Deny("price-zero",raw:QEdit(sample,n=>Local(n)["Cost"]=0));
        Deny("wrong-projection",raw:QEdit(sample,n=>Local(n)["Invested"]=1));
        Deny("wrong-total",raw:QEdit(sample,n=>Project(n)["Observed"]!["Invested"]=19001));
        Deny("wrong-scale",raw:QEdit(sample,n=>n["One"]=100));
        Deny("stale-load",raw:QEdit(sample,n=>n["Load"]="Other"));
        Deny("stale-sample",raw:QEdit(sample,n=>n["Utc"]="2030-02-02T00:00:04Z"));
        Deny("stamp-differs",v:QEdit(view,n=>Row(n)["Presentation"]!["ConstructionQueueFrame"]=97));
        Deny("wrong-ui",v:QEdit(view,n=>Row(n)["Presentation"]!["ProductionInvestedExact"]=0.001m));
        Deny("wrong-head",v:QEdit(view,n=>City(n)["CurrentProductionInvested"]=18));
        Deny("no-native",t=>t.directByView.Remove(digest));
        Deny("no-projection",t=>t.projectionByView.Clear());
        Deny("no-raw-span",t=>t.queueSampleRanges.Clear());
        Deny("no-head",t=>t.projectViewCells[^1]=t.projectViewCells[^1] with{Head=null});
        Deny("no-discrepancy",t=>t.discrepancies.Clear());
        Deny("duplicate-page",t=>t.queueSourcePages.Add(t.queueSourcePages[0]));
        Deny("reused-check-number",t=>{
            var list=t.queueSourcePages.Single().Rows;
            int n=list.Single(x=>x.Field==QProjectField).CheckNumber;
            int j=Array.FindIndex(list,x=>x.Field=="21.0.Pool");list[j]=list[j] with{CheckNumber=n};
        });
        Deny("duplicate-cell",t=>t.projectViewCells.Add(t.projectViewCells[^1]));
        Deny("duplicate-discrepancy",t=>t.discrepancies.Add(t.discrepancies[0]));
        Deny("unbound-revision",t=>t.revisions.Clear());
        Deny("changed-raw",t=>{
            int i=t.checks.FindIndex(x=>x.Key==QProjectField);
            t.checks[i]=t.checks[i] with{Seen="18"};
        });
        void Mutate(string name,Func<QueueSourceRow,QueueSourceRow> change)=>Deny(name,t=>{
            var rows=t.queueSourcePages.Single().Rows;
            int i=Array.FindIndex(rows,x=>x.Field==QProjectField);rows[i]=change(rows[i]);
        });
        Mutate("wrong-row-index",r=>r with{CheckNumber=r.CheckNumber-1});
        Mutate("labels-only",r=>r with{Values=null});
        Mutate("wrong-parent-key",r=>r with{Values=QEdit(QJson(r.Values),n=>n["ProjectKey"]=Digest("other"))});
        Mutate("wrong-linked-id",r=>r with{Values=QEdit(QJson(r.Values),n=>n["City"]!["ConstructionId"]="32")});
        Mutate("wrong-linked-stamp",r=>r with{Values=QEdit(QJson(r.Values),n=>n["City"]!["UiUpdated"]=99)});
        Mutate("wrong-linked-amount",r=>r with{Values=QEdit(QJson(r.Values),n=>n["SimulationProject"]=20)});
        Test(new Trial(new StampedFixture()).SharedInvestmentReview(0)==new SharedConflictCounts(0,0,0,0),"none");
    }
}
