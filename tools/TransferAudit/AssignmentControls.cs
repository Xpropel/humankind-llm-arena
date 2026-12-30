using System.Text.Json;
using System.Text.Json.Nodes;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    void AssignmentControls(Action<bool,string> check,Func<J,Action<JsonNode>,J> change)
    {
        const string policy="PopulationAssignmentPolicy_Balanced";
        string[] roles=["Food","Industry","Money","Science"],stored=["Food","Industry","Science","Money"];
        int[] weights=[3,2,0,1];
        J Data(object value)=>JsonSerializer.SerializeToElement(value);
        J View(bool expert,int frame){
            string name=expert?"":policy;
            return Data(new{
                Meta=new{WorldWidth=76,WorldHeight=43,Turn=2,EmpireIndex=2,SandboxFrame=frame},
                Settlements=new[]{new{Status="City",SettlementGuid=736,Column=48,Row=26,TileIndex=2024,PopulationAssignmentPolicyName=name,
                    AssignmentPolicyName=name,WorkplacePriorityOrder=stored,UiInputs=new{AssignedPopulation=1},
                    LiveMeasures=new{ExactYields=new{Population=1,PopulationLimit=8}},Workplaces=roles.Select((job,i)=>
                        new{WorkplaceType=job,AssignmentPriority=expert?weights[i]:0,AssignedPopulation=job=="Industry"?1:0,MaxSlots=2})}}});
        }
        SimulationWitness Real(bool expert,int frame){
            var direct=Data(new{AssignmentReadback=1,Seat=2,CommandReadback=1,Frame=frame+1,
                Settlements=new[]{new{Id=736,Column=48,Row=26,Status="City",Priority=stored,
                    Assignment=new{Definition=expert?"":policy,Stored=stored,
                        ByJob=roles.Select((job,i)=>new{Job=job,Weight=expert?weights[i]:0})}}}});
            return new(2,2,frame,76,43,1000,direct,Digest(direct.GetRawText()));
        }
        var first=Real(false,246);var last=Real(true,249);
        var input=View(false,246);var after=View(true,249);
        var record=Data(new{AssignmentReadback=1,ModeReadback=1,DetailSchema=3,EconomicReadback=1,CommandReadback=1,Seats=new[]{new{Simulation=last.Actual}}});
        check(AssignmentVersion(record)==1 && AssignmentVersion(Data(new{DetailSchema=3}))==0 &&
            AssignmentVersion(change(record,x=>x["Seats"]![0]!["Simulation"]!["AssignmentReadback"]=null))==-1 &&
            AssignmentVersion(change(record,x=>x.AsObject().Remove("AssignmentReadback")))==-1,"22.priority.schema");
        string priority=string.Join(",",stored);
        string text="SUCCESS: Updated assignment policy in **Harappa** (`cityId=736`) to Expert priority `"+priority+
            "` (PriorPolicy=`"+policy+"`, PriorOrder=`["+priority+"]`). Assignment after order | Policy Expert | Priority "+
            "Food > Industry > Science > Money. If nothing else changes, one new resident would take Food.";
        var w=new ActionWitness(2,2,1,10,249,"set_assignment_policy","OrderSetAssignmentPolicyExpert",
            Data(new{settlementGuid="736",priorityOrder=priority}),Data(new{cityId="736",op="policy",priorityOrder=priority}),input,after,text,null);
        var current=after.List("Settlements").Single();
        var cert=AssignmentAt(current,false);
        check(cert!=null && ConditionalJob(current,cert)=="Food" && AssignmentCue(text,current,cert) &&
            !AssignmentCue(text.Replace("take Food","take Money"),current,cert) &&
            !AssignmentCue(text.Replace("Science > Money","Money > Science"),current,cert) &&
            !AssignmentCue(text+text,current,cert),"22.priority.typed-feedback");
        check(CommandTarget(w,first,last).State=="Match" && CommandTarget(w,first,Real(false,249)).State=="Mismatch",
            "22.priority.saved-order-does-not-certify-expert");
        check(CommandTarget(w with{Args=change(w.Args,x=>x["priorityOrder"]="Food,Industry,Money,Science")},first,last).State=="Mismatch" &&
            CommandTarget(w with{After=change(w.After,x=>x["Settlements"]![0]!["Workplaces"]![1]!["AssignmentPriority"]=0)},first,last).State=="Mismatch",
            "22.priority.request-and-current-scoped");
        var named=w with{Order="OrderSetAssignmentPolicyDefinition",Parameters=Data(new{settlementGuid="736",policyName=policy}),
            Args=Data(new{cityId="736",op="policy",item=policy}),Before=View(true,246),After=View(false,249)};
        check(CommandTarget(named,Real(true,246),Real(false,249)).State=="Match" &&
            CommandTarget(named,Real(true,246),last).State=="Mismatch","22.priority.named");
        check(AssignmentAt(change(current,x=>x["Workplaces"]![1]!["WorkplaceType"]="Money"),false)==null &&
            AssignmentAt(change(current,x=>x["Workplaces"]![2]!["AssignmentPriority"]=null),false)==null &&
            AssignmentAt(change(current,x=>x["PopulationAssignmentPolicyName"]=policy),false)==null &&
            AssignmentAt(change(current,x=>x["WorkplacePriorityOrder"]![0]="Industry"),false)==null,"22.priority.corrupt");
        checks.Clear();CheckAssignment(w);check(checks.Count(c=>c.Stage=="GameEffect")==3 && checks.Count(c=>c.Stage=="FeedbackFacts")==4 &&
            checks.All(c=>c.Status=="Match"),"22.priority.receipt");
        checks.Clear();CompareAssignment(after,last.Actual,2,2,249,true);
        check(checks.Count==5 && checks.All(c=>c.Status=="Match"),"22.priority.counts");
        checks.Clear();CompareAssignment(after,first.Actual,2,2,249,true);
        check(checks.Single().Status=="Unavailable","22.priority.clock");
        checks.Clear();
    }
}
