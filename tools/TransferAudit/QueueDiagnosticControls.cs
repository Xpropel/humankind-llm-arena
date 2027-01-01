using System.Text.Json.Nodes;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    // Reuse the real local/pooled fixture. Queue, department, catalog and
    // source evidence run through their normal comparisons in memory.
    static void QueueDiagnosticControls(Action<bool,string> check,J shared,J shown)
    {
        void Test(bool ok,string name)=>check(ok,"QueueConflictReview."+name);
        JsonNode Seat(JsonNode n)=>n["Seats"]![0]!;
        JsonNode Sim(JsonNode n)=>Seat(n)["Simulation"]!;
        JsonNode Book(JsonNode n)=>Sim(n)["TechnologyBook"]!;
        JsonNode Tech(JsonNode n)=>n["Technology"]!;
        var sample=QEdit(shared,n=>{
            n["TechnologyReadback"]=1;n["ScienceOfferReadback"]=1;Sim(n)["TechnologyReadback"]=1;
            var rows=Sim(n)["Science"]!["Rows"]!.DeepClone();
            foreach(var r in rows.AsArray()){r!["State"]="Queued";r!["Queued"]=true;}
            Sim(n)["TechnologyBook"]=new JsonObject{{"Viewer",1},{"Updated",98},{"Completed",0},{"Rows",rows}};
            Seat(n)["Research"]!.AsArray().RemoveAt(1);
        });
        var view=QEdit(shown,n=>{
            var t=Tech(n);t["CompletedCount"]=0;t["CurrentResearchStock"]=3;
            t["ResearchStockSource"]="Simulation.TechnologyQueue.CurrentResourceStock";
        });
        static void Observe(Trial t,J s,J v,bool first){
            string sha=Digest(v.GetRawText()),basis="AsOf";
            var owner=s.List("Seats").Single();var sim=owner.P("Simulation");int scale=s.I("One");
            int start=t.checks.Count;
            t.CompareDetails(v,owner,11,1,100,scale,first);
            t.CompareDirect(v,owner,11,1,100,scale,first);
            t.EconomicReadback(v,sim,11,1,100,scale,first);
            t.CompareResearchBook(v,sim,11,1,100,scale,first,basis);
            t.RegisterDirect(s,sim,v.P("Meta"),sha,11,1,100,scale,basis);
            t.projectionByView[sha]=owner;
            t.ProjectRows(s,owner,v,11,1,100,scale,basis,sha,first);
            t.RecordDiscrepancies(s,owner,v,basis,sha,start);
            var note=SampleQuality(11,1,100,basis,t.checks.Skip(start));
            t.observationProof[sha]=note;t.queueSampleRanges[note]=(start,t.checks.Count);
            t.NoteQueueSources(s,owner,v,basis,sha,first);
        }
        QueueReview Read(J s=default,J v=default,Action<Trial>? change=null,J later=default){
            if(!s.Known())s=sample;
            if(!v.Known())v=view;
            var t=new Trial(new StampedFixture());
            t.revisions[(11,100)]=later.Known()?[s,later]:[s];
            Observe(t,s,v,true);change?.Invoke(t);
            var before=t.checks.ToArray();int count=before.Count(x=>x.Status=="Mismatch");
            var old=t.SharedInvestmentReview(count);
            var result=t.QueueReviews(count);var summary=result.Queue;
            var buckets=new[]{summary.SharedHeadAmounts,summary.TechnologyProjectionPrefix,
                summary.SameFrameCountDisagreement,summary.Unresolved};
            if(!summary.DiagnosticOnly || summary.ScoreCredit!=0 || result.Shared!=old ||
               result!=t.QueueReviews(count) || !before.SequenceEqual(t.checks) ||
               summary.All.Rows!=before.Count(x=>x.Stage is ("NativeQueue" or "NativeQueueRepeat") && x.Status=="Mismatch") ||
               summary.All.RepeatRows!=before.Count(x=>x.Stage=="NativeQueueRepeat" && x.Status=="Mismatch") ||
               buckets.Sum(x=>x.Rows)!=summary.All.Rows || buckets.Sum(x=>x.BoundRows)!=summary.All.BoundRows ||
               buckets.Sum(x=>x.RepeatRows)!=summary.All.RepeatRows ||
               summary.SharedHeadAmounts.Rows!=old.ExplainedSharedInvestments)
                throw new InvalidOperationException("Queue diagnostic changed the raw evidence or double counted a finding.");
            return summary;
        }
        var full=Read();
        Test(full.All==new QueueTotals(2,0,2,1,1) && full.SharedHeadAmounts.Rows==1 &&
             full.TechnologyProjectionPrefix.Rows==1 && full.Unresolved.Rows==0,"two-fields-one-view");
        var json=QJson(full).GetRawText();
        Test(!json.Contains("TechItem") && !json.Contains("SharedPool") && !json.Contains("Sha256") &&
             !json.Contains("fixture") && !json.Contains("Definition"),"aggregates-only");
        var again=QEdit(view,n=>{
            n["Meta"]!["SeatObservationSequence"]=9;n["Meta"]!["CapturedAtUtc"]="2030-02-02T00:00:04Z";
        });
        var repeat=Read(change:t=>Observe(t,sample,again,false));
        Test(repeat.All==new QueueTotals(4,2,4,2,1) && repeat.SharedHeadAmounts.RepeatRows==1 &&
             repeat.TechnologyProjectionPrefix==new QueueTotals(2,1,2,2,1),"repeat-same-native");
        var next=QEdit(sample,n=>{
            n["Revision"]=1;n["BeganUtc"]="2030-02-02T00:00:05Z";n["Utc"]="2030-02-02T00:00:06Z";
        });
        var laterView=QEdit(again,n=>n["Meta"]!["CapturedAtUtc"]="2030-02-02T00:00:07Z");
        Test(Read(change:t=>Observe(t,next,laterView,false),later:next).All==new QueueTotals(4,2,4,2,2),
            "separate-native-revisions");
        var empty=Read(change:t=>t.CheckValue("SimulationQueue",11,1,0,100,"Extra","x","y"));
        Test(empty==full,"non-native-queue-outside-denominator");
        Test(Read(v:QEdit(view,n=>n["Settlements"]![0]!["ConstructionQueue"]![0]!["Presentation"]!
             ["ConstructionQueueFrame"]=97)) is {SharedHeadAmounts.Rows:0,TechnologyProjectionPrefix.Rows:1,
                 Unresolved.Rows:1},"stale-city-stamp");
        // A valid contribution below the head has no head-level witness.
        // The ordinary first row must never lend its progress to the project.
        var below=QEdit(sample,n=>{
            var a=Seat(n)["OwnSites"]![0]!["Constructions"]!.AsArray();
            var b=Sim(n)["Settlements"]![0]!["Construction"]!;
            var h=a[0]!.DeepClone();h["Id"]=45;h["Definition"]="LocalWork";
            h["Shared"]=false;h["Cost"]=40000;h["Placed"]=false;
            a.Insert(0,h);b["Items"]!.AsArray().Insert(0,h.DeepClone());b["Count"]=2;
        });
        var secondSlot=QEdit(view,n=>{
            var town=n["Settlements"]![0]!;var q=town["ConstructionQueue"]!.AsArray();
            var h=q[0]!.DeepClone();q[0]!["QueueIndex"]=1;
            h["ConstructionId"]=45;h["DefinitionName"]="LocalWork";h["Category"]="SettlementImprovement";
            h["InvestedProduction"]=0;h["InvestedProductionExact"]=0;h["Presentation"]!["ProductionCostExact"]=40;
            q.Insert(0,h);town["CurrentProductionInvested"]=0;town["ObservedConstructionQueueLength"]=2;
        });
        Test(Read(below,secondSlot) is {SharedHeadAmounts.Rows:0,TechnologyProjectionPrefix.Rows:1,
             Unresolved.Rows:1,All.Rows:2},"different-slot-no-head-credit");
        // This diagnostic is a subset of the historical unresolved rows. Neither
        // the head nor a second observation can supply missing evidence for it.
        void NonHead(string id,bool ok)=>Test(ok,"NonHead."+id);
        var second=Read(below,secondSlot);
        NonHead("own-slot",second.SharedNonHeadWithinUnresolved==new QueueTotals(1,0,1,1,1) &&
            second.OtherUnresolvedRows==0 && second.Unresolved.Rows==1 && second.SharedHeadAmounts.Rows==0);
        NonHead("head-stays-separate",full.SharedNonHeadWithinUnresolved.Rows==0 && full.SharedHeadAmounts.Rows==1);
        var shifted=QEdit(below,n=>{
            var q=Sim(n)["Settlements"]![0]!["Construction"]!;
            var work=q["Items"]![0]!.DeepClone();work["Id"]=46;
            q["Items"]!.AsArray().Insert(1,work);q["Count"]=3;
            Seat(n)["OwnSites"]![0]!["Constructions"]!.AsArray().Insert(1,work.DeepClone());
        });
        var thirdSlot=QEdit(secondSlot,n=>{
            var city=n["Settlements"]![0]!;var rows=city["ConstructionQueue"]!.AsArray();
            var work=rows[0]!.DeepClone();work["ConstructionId"]=46;work["QueueIndex"]=1;
            rows[1]!["QueueIndex"]=2;rows.Insert(1,work);city["ObservedConstructionQueueLength"]=3;
        });
        NonHead("third-slot",Read(shifted,thirdSlot).SharedNonHeadWithinUnresolved==new QueueTotals(1,0,1,1,1));
        var laterSlot=QEdit(secondSlot,n=>{
            n["Meta"]!["SeatObservationSequence"]=9;n["Meta"]!["CapturedAtUtc"]="2030-02-02T00:00:04Z";
        });
        NonHead("repeat-own-stamp",Read(below,secondSlot,t=>Observe(t,below,laterSlot,false))
            .SharedNonHeadWithinUnresolved==new QueueTotals(2,1,2,2,1));
        NonHead("separate-unresolved",Read(below,secondSlot,t=>t.CheckValue("NativeQueue",11,1,0,100,"Extra","2","3"))
            is {OtherUnresolvedRows:1,Unresolved.Rows:2,SharedNonHeadWithinUnresolved.Rows:1});
        J Contributors(int linkedId)=>QEdit(below,n=>{
            var a=Seat(n)["OwnSites"]![0]!.DeepClone();var b=Sim(n)["Settlements"]![0]!.DeepClone();
            foreach(var town in new[]{a,b}){
                town["Id"]=22;town["Column"]=3;town["TileIndex"]=51;
                var items=town["Constructions"]??town["Construction"]!["Items"]!;
                items[0]!["Id"]=47;items[1]!["Id"]=linkedId;
            }
            Seat(n)["OwnSites"]!.AsArray().Add(a);Sim(n)["Settlements"]!.AsArray().Add(b);
            Sim(n)["Projects"]![0]!["Contributors"]!.AsArray().Add(22);
        });
        J TwoSlots(int linkedId)=>QEdit(secondSlot,n=>{
            var town=n["Settlements"]![0]!.DeepClone();town["SettlementGuid"]=22;town["Column"]=3;town["TileIndex"]=51;
            var items=town["ConstructionQueue"]!;items[0]!["ConstructionId"]=47;items[1]!["ConstructionId"]=linkedId;
            n["Settlements"]!.AsArray().Add(town);
            n["WondersAndProjects"]!["EmpireWideConstructions"]![0]!["ParticipatingSettlementGuids"]!.AsArray().Add(22);
        });
        NonHead("one-pool-two-comparisons",Read(Contributors(32),TwoSlots(32))
            .SharedNonHeadWithinUnresolved==new QueueTotals(2,0,2,1,1));
        void Reject(string label,J raw=default,J player=default,Action<Trial>? edit=null){
            var result=Read(raw.Known()?raw:below,player.Known()?player:secondSlot,edit);
            NonHead(label,result.SharedNonHeadWithinUnresolved.Rows==0 && result.OtherUnresolvedRows==result.Unresolved.Rows &&
                result.SharedHeadAmounts.Rows==0 && result.Unresolved.Rows>0);
        }
        JsonNode Item(JsonNode n)=>Sim(n)["Settlements"]![0]!["Construction"]!["Items"]![1]!;
        JsonNode Shown(JsonNode n)=>n["Settlements"]![0]!["ConstructionQueue"]![1]!;
        Reject("one-id-two-contributors",Contributors(31),TwoSlots(31));
        Reject("wrong-parent",QEdit(below,n=>Sim(n)["Projects"]![0]!["Observed"]!["Project"]="Other"));
        Reject("wrong-member",QEdit(below,n=>Sim(n)["Projects"]![0]!["Contributors"]![0]=22));
        Reject("wrong-slot",player:QEdit(secondSlot,n=>Shown(n)["QueueIndex"]=0));
        Reject("wrong-local",QEdit(below,n=>Item(n)["Invested"]=1));
        Reject("changed-amount",QEdit(below,n=>Sim(n)["Projects"]![0]!["Observed"]!["Invested"]=19001));
        Reject("ordinary-slot",QEdit(below,n=>Item(n)["Shared"]=false),
            QEdit(secondSlot,n=>Shown(n)["Category"]="SettlementImprovement"));
        Reject("zero-is-not-an-absent-price",player:QEdit(secondSlot,n=>Shown(n)["Presentation"]!["ProductionCostExact"]=0));
        Reject("missing-price",player:QEdit(secondSlot,n=>Shown(n)["Presentation"]!.AsObject().Remove("ProductionCostExact")));
        Reject("ui-stamp",player:QEdit(secondSlot,n=>Shown(n)["Presentation"]!["ConstructionQueueFrame"]=97));
        Reject("wrong-load",QEdit(below,n=>n["Load"]="Another"));
        Reject("unbound-revision",edit:t=>t.revisions.Clear());
        Reject("mixed-observations",edit:t=>{
            Observe(t,below,laterSlot,false);
            t.projectViewCells.RemoveAll(r=>r.Field=="Cost"?r.View.FirstComparedAtFrame:!r.View.FirstComparedAtFrame);
        });
        Reject("duplicate-proof",edit:t=>t.projectViewCells.Add(t.projectViewCells[^1]));
        Reject("no-native",edit:t=>t.directByView.Clear());
        Reject("foreign-field",edit:t=>{
            int i=t.checks.FindIndex(c=>c.Stage=="NativeQueue" && c.Key=="Site21Q1.Id");
            t.checks[i]=t.checks[i] with{Seen="45"};
        });
        Reject("wrong-source-number",edit:t=>{
            var rows=t.queueSourcePages.Single().Rows;int i=Array.FindIndex(rows,r=>r.Field=="Site21Q1.Invested");
            rows[i]=rows[i] with{CheckNumber=rows[i].CheckNumber-1};
        });
        void BreakSource(string label,Action<JsonNode> edit)=>Reject(label,edit:t=>{
            var rows=t.queueSourcePages.Single().Rows;int i=Array.FindIndex(rows,r=>r.Field=="Site21Q1.Invested");
            rows[i]=rows[i] with{Values=QEdit(QJson(rows[i].Values),edit)};
        });
        BreakSource("wrong-project-key",n=>n["ProjectKey"]=Digest("Other"));
        BreakSource("head-id",n=>n["City"]!["ConstructionId"]="45");
        BreakSource("wrong-ui-stamp",n=>n["City"]!["UiUpdated"]=97);
        BreakSource("missing-ui-amount",n=>n["City"]!.AsObject().Remove("CityUi"));
        BreakSource("wrong-ui-shape",n=>n["City"]!["Shapes"]!["Presentation"]="Absent");
        BreakSource("wrong-total",n=>n["PlayerProject"]=18);
        var withoutSites=QEdit(sample,n=>{
            Seat(n)["OwnSites"]=new JsonArray();Sim(n)["Settlements"]=new JsonArray();Sim(n)["Projects"]=new JsonArray();
        });
        var emptyCities=QEdit(view,n=>{
            n["Settlements"]=new JsonArray();n["WondersAndProjects"]!["EmpireWideConstructions"]=new JsonArray();
        });
        Test(Read(withoutSites,emptyCities) is {All.Rows:1,TechnologyProjectionPrefix.Rows:1},
             "science-needs-no-shared-head");
        var noDifferences=QEdit(withoutSites,n=>Seat(n)["Research"]=Sim(n)["Science"]!["Rows"]!.DeepClone());
        Test(Read(noDifferences,emptyCities).All==new QueueTotals(0,0,0,0,0),"clean");
        var shorter=QEdit(view,n=>Tech(n)["Queue"]!.AsArray().RemoveAt(1));
        var equalProjection=QEdit(sample,n=>Seat(n)["Research"]=Sim(n)["Science"]!["Rows"]!.DeepClone());
        TechnologyOrderControls(check,equalProjection,view,Observe);
        Test(Read(equalProjection,shorter) is {SameFrameCountDisagreement.Rows:1,SharedHeadAmounts.Rows:1,
             TechnologyProjectionPrefix.Rows:0,Unresolved.Rows:0},"observed-count-disagrees-with-both");
        void Deny(string name,J s=default,J v=default,Action<Trial>? change=null,J later=default){
            var d=Read(s,v,change,later);
            Test(d.SameFrameCountDisagreement.Rows==0 && d.TechnologyProjectionPrefix.Rows==0 &&
                 d.Unresolved.Rows>0,name);
        }
        Deny("unobserved-array",equalProjection,QEdit(shorter,n=>Tech(n)["Queue"]=new JsonArray()));
        Deny("wrong-displayed-entry",equalProjection,QEdit(shorter,n=>Tech(n)["Queue"]![0]!["DefinitionName"]="Elsewhere"));
        Deny("no-direct-catalog",QEdit(sample,n=>Sim(n).AsObject().Remove("TechnologyBook")));
        Deny("catalog-wrong-seat",QEdit(sample,n=>Book(n)["Viewer"]=2));
        Deny("catalog-amount",QEdit(sample,n=>Book(n)["Rows"]![1]!["Invested"]=4100));
        Deny("catalog-unlisted",QEdit(sample,n=>Book(n)["Rows"]![1]!["Queued"]=false));
        Deny("unverified-short-array",QEdit(equalProjection,n=>Book(n)["Rows"]![1]!["State"]="Completed"),shorter);
        Deny("stock-absent",v:QEdit(view,n=>Tech(n).AsObject().Remove("ResearchStockExact")));
        Deny("stock-mirror",v:QEdit(view,n=>Tech(n)["CurrentResearchStock"]=4));
        Deny("wrong-source",v:QEdit(view,n=>Tech(n)["QueueSource"]="Projection"));
        Test(Read(v:QEdit(view,n=>Tech(n)["QueueViewerEmpireIndex"]=0)) is
             {All.Rows:1,SharedHeadAmounts.Rows:1,TechnologyProjectionPrefix.Rows:0},"missing-not-a-count-conflict");
        Deny("wrong-scale",QEdit(sample,n=>n["One"]=100));
        Deny("wrong-load",QEdit(sample,n=>n["Load"]="Other"));
        Deny("wrong-seat-frame",QEdit(sample,n=>Sim(n)["Frame"]=102));
        Deny("later-only",QEdit(sample,n=>n["Utc"]="2030-02-02T00:00:04Z"),later:next);
        Deny("later-book-cannot-repair",QEdit(sample,n=>Book(n)["Updated"]=102),later:next);
        Deny("overlap",later:QEdit(next,n=>n["BeganUtc"]="2030-02-02T00:00:02Z"));
        Deny("other-prefix",QEdit(sample,n=>Seat(n)["Research"]![0]!["Definition"]="Different"));
        Deny("same-key-wrong-era",QEdit(sample,n=>Seat(n)["Research"]![0]!["EraIndex"]=5));
        Deny("wrong-investment",QEdit(sample,n=>Seat(n)["Research"]![0]!["Invested"]=2500));
        Deny("empty-projection",QEdit(sample,n=>Seat(n)["Research"]=new JsonArray()));
        Deny("missing-proof",change:t=>t.queueCountReadings.Clear());
        Deny("duplicate-page",change:t=>t.queueSourcePages.Add(t.queueSourcePages.Single()));
        Deny("duplicate-clock",change:t=>Observe(t,sample,QEdit(again,n=>n["Meta"]!["SeatObservationSequence"]=8),false));
        Deny("unbound-native",change:t=>t.directByView.Clear());
        Deny("duplicate-fact",change:t=>t.discrepancies.Add(t.discrepancies.Single(x=>x.Field=="Tech.Count")));
        Deny("missing-technology-check",change:t=>{
            int i=t.checks.FindIndex(x=>x.Stage=="SimulationTechnology");
            t.checks[i]=t.checks[i] with{Status="Missing"};
        });
        Deny("wrong-original-count",change:t=>{
            int i=t.checks.FindIndex(x=>x.Key=="Tech.Count");
            t.checks[i]=t.checks[i] with{Seen="3"};
        });
        Deny("swapped-reference",change:t=>{
            var records=t.queueSourcePages.Single().Rows;int i=Array.FindIndex(records,x=>x.Field=="Tech.Count");
            records[i]=records[i] with{CheckNumber=records.Single(x=>x.Field==QProjectField).CheckNumber};
        });
        Deny("only-label-remains",change:t=>{
            var page=t.queueSourcePages.Single();t.queueSourcePages[0]=page with{Science=null};
        });
    }
}
