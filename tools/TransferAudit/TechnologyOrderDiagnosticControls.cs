using System.Text.Json.Nodes;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    static void TechnologyOrderControls(Action<bool,string> check,J original,J displayed,Action<Trial,J,J,bool> observe)
    {
        void Test(bool ok,string name)=>check(ok,"TechnologyOrderOnly."+name);
        static JsonNode Owner(JsonNode n)=>n["Seats"]![0]!;
        static JsonNode Sim(JsonNode n)=>Owner(n)["Simulation"]!;
        static JsonNode Queue(JsonNode n)=>Sim(n)["Science"]!["Rows"]!;
        static JsonNode Projection(JsonNode n)=>Owner(n)["Research"]!;
        static JsonNode Book(JsonNode n)=>Sim(n)["TechnologyBook"]!["Rows"]!;

        // Exercise the normal department, catalog, shared-city and projection comparisons.
        // Vary the amounts by identity while preserving the permutation.
        (J Sample,J View) Pair(bool samePrice=false,bool sameInvestment=true)
        {
            var source=QEdit(original,n=>{
                foreach(var list in new[]{Queue(n),Book(n)}){
                    if(sameInvestment)list[1]!["Invested"]=3000;
                    if(samePrice){list[1]!["Cost"]=10000;list[1]!["EraIndex"]=2;}
                }
                Owner(n)["Research"]=new JsonArray(Queue(n)[1]!.DeepClone(),Queue(n)[0]!.DeepClone());
            });
            var view=QEdit(displayed,n=>{
                foreach(string list in new[]{"Queue","AllTechnologies"}){
                    var row=n["Technology"]![list]![1]!;
                    if(sameInvestment){row["InvestedScienceExact"]=3;row["InvestedScience"]=3;}
                    if(samePrice){row["CostExact"]=10;row["Cost"]=10;row["EraIndex"]=2;}
                }
            });
            return (source,view);
        }
        var (swapped,shown)=Pair();
        Trial Read(J sample=default,J view=default,J later=default)
        {
            var t=new Trial(new StampedFixture());
            if(!sample.Known())sample=swapped;
            t.revisions[(11,100)]=later.Known()?[sample,later]:[sample];
            observe(t,sample,view.Known()?view:shown,true);
            return t;
        }
        static TechnologyOrderReport Report(Trial t)
        {
            t.QueueReviews(t.checks.Count(x=>x.Status=="Mismatch"),out var report);
            return report;
        }
        var trial=Read();
        var prior=trial.checks.ToArray();
        string State()=>QJson(new{Source=trial.QueueSourceReport(),Comparison=trial.QueueCrosscheckReport(),
            Differences=trial.Differences(),Targets=trial.TargetEvidence()}).GetRawText();
        string previous=State();
        var result=trial.QueueReviews(prior.Count(x=>x.Status=="Mismatch"),out var proof);
        Test(proof is {DiagnosticOnly:true,ScoreCredit:0,HistoricalChanges:0,OriginalUnresolvedRows:6,
                TechnologyOrderOnlyWithinUnresolved:6,Definitions:2,Eras:2,Costs:2,Investments:0,DifferentQueueItems:2} &&
            result.Queue.Unresolved.Rows==6 && result.Queue.SharedHeadAmounts.Rows==1 &&
            proof.Rows is [{Items:2,EqualPrefix:0,Moved:2,SameViewReceiptChannel:null,Later:null}],
            "mixed-page-unchanged-unresolved");
        var first=proof.Rows.Single();
        Test(first.MismatchChecks.Length==6 && first.DifferentQueueItemChecks.Length==2 &&
            first.MismatchChecks.All(i=>prior[i-1].Stage=="NativeQueue" && prior[i-1].Status=="Mismatch" &&
                prior[i-1].Key.StartsWith("TechQ",StringComparison.Ordinal)) &&
            first.DifferentQueueItemChecks.All(i=>prior[i-1].Status=="DifferentQueueItem") &&
            first.MismatchChecks.Concat(first.DifferentQueueItemChecks).Distinct().Count()==8,"original-check-numbers");
        string bytes=QJson(proof).GetRawText();
        Test(bytes==QJson(Report(trial)).GetRawText() && previous==State() && prior.SequenceEqual(trial.checks) &&
            result==trial.QueueReviews(prior.Count(x=>x.Status=="Mismatch")) &&
            !bytes.Contains("TechItem") && !bytes.Contains("Sha256") && !bytes.Contains("SharedPool"),
            "repeat-pure-and-redacted");
        var (equal,viewEqual)=Pair(samePrice:true);
        Test(Report(Read(equal,viewEqual)) is {Definitions:2,TechnologyOrderOnlyWithinUnresolved:2,
            DifferentQueueItems:6,Costs:0,Eras:0,Investments:0},"equal-amounts-not-credited");
        var (paid,viewPaid)=Pair(sameInvestment:false);
        Test(Report(Read(paid,viewPaid)) is {Definitions:2,TechnologyOrderOnlyWithinUnresolved:8,
            DifferentQueueItems:0,Investments:2},"investment-follows-identity");
        var prefix=QEdit(swapped,n=>{
            var item=new JsonObject{{"Index",9},{"Definition","FirstTech"},{"EraIndex",1},{"Cost",9000},{"Invested",5000}};
            Queue(n).AsArray().Insert(0,item.DeepClone());
            Projection(n).AsArray().Insert(0,item.DeepClone());
            item["State"]="Queued";item["Queued"]=true;Book(n).AsArray().Insert(0,item);
        });
        var withPrefix=QEdit(shown,n=>{
            foreach(string name in new[]{"Queue","AllTechnologies"}){
                var list=n["Technology"]![name]!.AsArray();
                for(int i=0;i<list.Count;i++)list[i]!["QueueIndex"]=i+1;
                list.Insert(0,new JsonObject{{"QueueIndex",0},{"DefinitionName","FirstTech"},{"EraIndex",1},
                    {"Cost",9},{"CostExact",9},{"InvestedScience",5},{"InvestedScienceExact",5},
                    {"IsInQueue",true},{"State","Queued"}});
            }
        });
        Test(Report(Read(prefix,withPrefix)).Rows is [{Items:3,EqualPrefix:1,Moved:2,MismatchChecks.Length:6}],
            "unchanged-head-and-shifted-tail");
        var aligned=QEdit(swapped,n=>{
            n["Revision"]=1;n["BeganUtc"]="2030-02-02T00:00:05Z";n["Utc"]="2030-02-02T00:00:06Z";
            Owner(n)["Research"]=Queue(n).DeepClone();
        });
        Test(Report(Read(later:aligned)).Rows is [{Revision:0,Later:{Basis:"SameFrameLater",Revision:1},
            MismatchChecks.Length:6}],"later-revision-context-only");
        var next=QEdit(shown,n=>{
            n["Meta"]!["SeatObservationSequence"]=9;n["Meta"]!["CapturedAtUtc"]="2030-02-02T00:00:04Z";
        });
        var repeated=Read();
        observe(repeated,swapped,next,false);
        Test(Report(repeated) is {OriginalUnresolvedRows:12,TechnologyOrderOnlyWithinUnresolved:6,
            Rows:[{Observation:8}]},"repeat-keeps-its-own-mismatches");

        // Exercise only the presentation of an existing receipt. This creates no new receipt.
        string? Channel(string type,int count,bool receiver=true,bool twice=false,bool wrongView=false)
        {
            var t=Read();var row=t.queueCrosschecks.Single();
            t.transitProviders.Add(1);if(receiver)t.transitProviders.Add(2);
            var r=new QueueReceipt(type,1,2,count,row.DepartmentHead,row.Cost,type=="MoveHeadOnly"?1m:null);
            t.queueReadings[wrongView?Digest("other"):row.View]=twice?[r,r]:[r];
            return Report(t).Rows.Single().SameViewReceiptChannel;
        }
        Test(Channel("ReorderedQueue",2)=="ReorderedQueue" && Channel("FinalEnqueueQueue",2)=="FinalEnqueueQueue" &&
            Channel("MoveHeadOnly",1)=="MoveHeadOnly","existing-channels-stay-separate");
        Test(Channel("ReorderedQueue",1)==null && Channel("MoveHeadOnly",2)==null &&
            Channel("ReorderedQueue",2,receiver:false)==null && Channel("ReorderedQueue",2,twice:true)==null &&
            Channel("ReorderedQueue",2,wrongView:true)==null,"no-receipt-transfer");

        void Deny(string name,J sample=default,J view=default,J later=default,Action<Trial>? edit=null)
        {
            var t=Read(sample,view,later);edit?.Invoke(t);
            Test(Report(t) is {Rows.Length:0,TechnologyOrderOnlyWithinUnresolved:0},name);
        }
        Deny("identical",original,displayed);
        Deny("prefix",QEdit(swapped,n=>Projection(n).AsArray().RemoveAt(0)));
        Deny("same-item-cost",QEdit(swapped,n=>Projection(n)[0]!["Cost"]=10000));
        Deny("same-item-era",QEdit(swapped,n=>Projection(n)[0]!["EraIndex"]=2));
        Deny("same-item-investment",QEdit(swapped,n=>Projection(n)[1]!["Invested"]=2000));
        Deny("duplicate",QEdit(swapped,n=>Projection(n)[0]=Projection(n)[1]!.DeepClone()));
        Deny("different-set",QEdit(swapped,n=>Projection(n)[1]!["Definition"]="NewItem"));
        Deny("wrong-seat",QEdit(swapped,n=>Sim(n)["TechnologyBook"]!["Viewer"]=2));
        Deny("wrong-load",QEdit(swapped,n=>n["Load"]="Other"));
        Deny("wrong-frame",QEdit(swapped,n=>Sim(n)["Frame"]=100));
        Deny("missing-book",QEdit(swapped,n=>Sim(n).AsObject().Remove("TechnologyBook")));
        Deny("uncertain-source",view:QEdit(shown,n=>n["Technology"]!["QueueSource"]="AI"));
        Deny("different-player-cost",view:QEdit(shown,n=>n["Technology"]!["Queue"]![0]!["CostExact"]=11));
        Deny("crosses-capture",later:QEdit(aligned,n=>n["BeganUtc"]="2030-02-02T00:00:02Z"));
        Deny("late-only",QEdit(swapped,n=>n["Utc"]="2030-02-02T00:00:04Z"),later:aligned);
        Deny("ambiguous-clock",edit:t=>observe(t,swapped,QEdit(next,n=>n["Meta"]!["SeatObservationSequence"]=8),false));
        Deny("duplicate-source",edit:t=>t.queueSourcePages.Add(t.queueSourcePages.Single()));
        Deny("duplicate-comparison",edit:t=>t.queueCrosschecks.Add(t.queueCrosschecks.Single()));
        Deny("no-direct-anchor",edit:t=>t.directByView.Clear());
        Deny("wrong-revision",edit:t=>t.queueCrosschecks[0]=t.queueCrosschecks[0] with{Revision=1});
        Deny("wrong-prefix",edit:t=>t.queueCrosschecks[0]=t.queueCrosschecks[0] with{EqualPrefix=1});
        Deny("unverified-head",prefix,withPrefix,edit:t=>{
            int i=t.checks.FindIndex(c=>c.Key=="TechQ0.Era");
            t.checks[i]=t.checks[i] with{Status="Missing"};
        });
        Deny("wrong-check",edit:t=>{
            var links=t.queueSourcePages.Single().Rows;int i=Array.FindIndex(links,x=>x.Field=="TechQ0.Cost");
            links[i]=links[i] with{CheckNumber=links.Single(x=>x.Field=="TechQ1.Cost").CheckNumber};
        });
        Deny("missing-proof",edit:t=>t.discrepancies.RemoveAll(d=>d.Field=="TechQ1.Era"));
        Deny("detached-price",edit:t=>{
            int i=t.discrepancies.FindIndex(d=>d.Field=="TechQ0.Cost");
            t.discrepancies[i]=t.discrepancies[i] with{SameTechnology=null};
        });
        Deny("unearned-equal-credit",edit:t=>{
            int i=t.checks.FindIndex(c=>c.Key=="TechQ0.Invested");
            t.checks[i]=t.checks[i] with{Status="Match"};
        });
        Deny("inconsistent-simulation",edit:t=>{
            int i=t.checks.FindIndex(c=>c.Stage=="SimulationQueue" && c.Key=="Tech1.Cost");
            t.checks[i]=t.checks[i] with{Status="Mismatch"};
        });
    }
}
