using J=System.Text.Json.JsonElement;
using System.Text.Json;
using System.Text.Json.Nodes;
using static Source;

internal sealed partial class Trial
{
    static void InstantControls(Action<bool,string> check,Func<J,Action<JsonNode>,J> edit)
    {
        J Data(object data)=>JsonSerializer.SerializeToElement(data);
        const string kind="enqueue_technology",order="OrderEnqueueTechnology",name="Tech_A";
        J View(bool post){
            var tech=new[]{new{DefinitionName=name,State=post?"Completed":"Available",IsInQueue=false,EraIndex=2,
                Cost=87,CostExact=87,ResearchCost=87,ResearchCostExact=87,InvestedScience=post?87:0,InvestedScienceExact=post?87:0},
                new{DefinitionName="Tech_B",State=post?"Available":"LockedByTechnology",IsInQueue=false,EraIndex=2,
                Cost=100,CostExact=100,ResearchCost=100,ResearchCostExact=100,InvestedScience=0,InvestedScienceExact=0}};
            int frame=post?21:18;
            return Data(new{Meta=new{Turn=17,EmpireIndex=3,SeatObservationSequence=frame+9,SandboxFrame=frame,IsAlive=true,GameId="g",LoadId="l",
                BridgeVersion="0.6.20",CapturedAtUtc=DateTimeOffset.UnixEpoch.AddSeconds(frame)},UnavailableSections=Array.Empty<string>(),
                Economy=new{CityCountingTowardCap=1,CityCap=post?4:3},
                Technology=new{QueueSource="Simulation.TechnologyQueue",QueueViewerEmpireIndex=3,QueueObserved=true,
                    QueueConstraints=Array.Empty<object>(),Queue=Array.Empty<object>(),ResearchStockSource="Simulation.TechnologyQueue.CurrentResourceStock",
                    CurrentResearchStock=post?171:258,ResearchStockExact=post?171:258,CompletedCount=post?1:0,AllTechnologies=tech}});
        }
        var reply=Data(new{ActionType=kind,OrderType=order,OrderResponse="Valid",PostOrderResponse="Valid",
            PostOrderResponseValue=1,Succeeded=true,IsTimeout=false,FailureCode=(string?)null,EngineFailureFlags=Array.Empty<string>()});
        var w=new ActionWitness(17,3,1,1,21,kind,order,Data(new{technologyName=name,atTop="false"}),
            Data(new{op="add",techs=new[]{name,"Tech_B","Tech_C"}}),View(false),View(true),"",null){Primary=reply};
        var x=InstantReading(w);check(x is {End:171,Start:258,Count:1,Cost:87,Prior:0},"148.read");
        if(x==null)return;
        check(InstantReading(w with{Args=Data(new{op="top",tech=name}),Parameters=Data(new{atTop="true",technologyName=name})})!=null,"148.top");
        check(InstantReading(w with{Args=Data(new{op="top",tech=name})})==null &&
            InstantReading(w with{Args=Data(new{op="add",tech="Tech_B"})})==null,"148.intent");
        foreach(var (label,change) in new (string,Action<JsonNode>)[]{
            ("rejected",n=>n["PostOrderResponseValue"]=0),("order",n=>n["OrderType"]="Other"),
            ("timeout",n=>n["IsTimeout"]=true),("wrong",n=>n["ActionType"]="move_technology"),
            ("flag",n=>n["FailureCode"]="X"),("not-successful",n=>n["Succeeded"]=false)})
            check(InstantReading(w with{Primary=edit(w.Primary,change)})==null,"148.receipt-"+label);
        foreach(var (label,change) in new (string,Action<JsonNode>)[]{
            ("turn",n=>n["Meta"]!["Turn"]=18),("seat",n=>n["Meta"]!["EmpireIndex"]=1),
            ("game",n=>n["Meta"]!["GameId"]="stale"),("load",n=>n["Meta"]!["LoadId"]="changed"),
            ("sequence",n=>n["Meta"]!["SeatObservationSequence"]=27),("clock",n=>n["Meta"]!["SandboxFrame"]=18),
            ("wall",n=>n["Meta"]!["CapturedAtUtc"]=DateTimeOffset.UnixEpoch),("version",n=>n["Meta"]!["BridgeVersion"]="other"),
            ("inactive",n=>n["Meta"]!["IsAlive"]=false),("scope",n=>n["Meta"]!["WorldSeed"]=3),
            ("stock",n=>n["Technology"]!["ResearchStockExact"]=171.001m),
            ("short",n=>{n["Technology"]!["ResearchStockExact"]=170;n["Technology"]!["CurrentResearchStock"]=170;}),
            ("count",n=>n["Technology"]!["CompletedCount"]=2),("queue",n=>n["Technology"]!["Queue"]=null),
            ("visible",n=>n["Technology"]!["QueueObserved"]=false),("viewer",n=>n["Technology"]!["QueueViewerEmpireIndex"]=2),
            ("source",n=>n["Technology"]!["QueueSource"]="AI"),("links",n=>n["Technology"]!["QueueConstraints"]=new JsonArray(1)),
            ("repeat",n=>n["Technology"]!["AllTechnologies"]![1]!["DefinitionName"]=name),
            ("extra",n=>{var item=n["Technology"]!["AllTechnologies"]![1]!;item["InvestedScience"]=1;item["InvestedScienceExact"]=1;}),
            ("other",n=>{var rows=n["Technology"]!["AllTechnologies"]!;rows[0]!["State"]="Available";rows[1]!["State"]="Completed";})})
            check(InstantReading(w with{After=edit(w.After,change)})==null,"148.after-"+label);
        foreach(var (label,change) in new (string,Action<JsonNode>)[]{
            ("name",n=>n["DefinitionName"]="tech_a"),("state",n=>n["State"]="LockedByEra"),
            ("era",n=>n["EraIndex"]=1),("absent",n=>n["IsInQueue"]=null),("queued",n=>n["IsInQueue"]=true),
            ("cost",n=>n["CostExact"]=88),("missing",n=>n["Cost"]=null),("quote",n=>n["ResearchCost"]=88),
            ("alternate",n=>n["ResearchCostExact"]=null),("invest",n=>n["InvestedScienceExact"]=1),
            ("prior",n=>{n["InvestedScience"]=2;n["InvestedScienceExact"]=2;})})
            check(InstantReading(w with{Before=edit(w.Before,n=>change(n["Technology"]!["AllTechnologies"]![0]!))})==null,"148.before-"+label);
        string caption="Confirmed enqueue_technology in frame 21. Observations=1. "+x.Caption;
        check(InstantLine(x,21,caption) && caption.Contains("Science stock 258 -> 171, spent 87."),"148.caption");
        foreach(var altered in new[]{caption.Replace("Tech_A","Tech_B"),caption.Replace("87.","97."),caption.Replace("1. ","4. "),caption+"\n"+caption,
            caption.Replace("frame 21","frame 24"),caption.Replace("No queue row remains.","")})
            check(!InstantLine(x,21,altered),"148.caption-"+Digest(altered)[..8]);
        var update=CompletionUpdate(w,x);
        check(update=="- **Updated this turn** ScienceStock=171, TechsCompleted=1, CityCap=1/4","148.delta");
        string pending="WARNING [PendingOrUnverified] research add request 1/3 (0 confirmed; 1 pending/unverified) Tech_A. Confirmed 0 items. "+
            "1 submitted item(s) pending/unverified (verify before retrying). Stopped at item 1/3 Tech_A (submitted): ";
        const string stop="Accepted. Queue still unchanged at frame 21. Observations=3. Check the latest queue. No further orders sent.";
        pending+=stop+" Items 2-3 not submitted. Review the latest research queue before deciding next steps. Attempted 1/3. Matched replies 1.\n"+
            "BatchBreakdown: [Applied]=[none] | [Auto-enqueued prerequisites]=[none] | [Pending/unverified]=[Tech_A] | [Unsubmitted remaining]=[Tech_B, Tech_C] | "+
            "[Stop reason]=PendingOrUnverified: Tech_A — "+stop+" (do not replay applied items; submit only remaining unsubmitted intents)\n"+
            "Current queue unconfirmed. Read the player panel before editing again.\n"+update;
        check(PendingScienceReply(w.Args,pending,21,update),"148.held");
        foreach(var forged in new[]{pending.Replace("2-3","2-4"),pending.Replace("Tech_A","Tech_C"),pending.Replace("1/3","2/3"),
            pending.Replace("Tech_B, Tech_C","Tech_C, Tech_B"),pending.Replace("0 confirmed","1 confirmed"),
            pending.Replace("frame 21","frame 20"),pending.Replace("171","170"),pending.Replace("CityCap=1/4","CityCap=1/3"),
            pending+"\n"+update,pending+"\nSUCCESS",pending.Replace(update,"")})
            check(!PendingScienceReply(w.Args,forged,21,update),"148.warn-"+Digest(forged)[..8]);
        SimulationWitness Frame(bool end){
            int f=end?21:18;
            var doc=Data(new{Seat=3,Frame=f+1,TechnologyReadback=1,
              Science=new{Updated=f,Rows=Array.Empty<object>(),Stock=end?171000:258000},
              TechnologyBook=new{Viewer=3,Updated=f,Completed=end?1:0,Rows=new[]{
                new{Definition=name,Index=1,EraIndex=2,Cost=87000,Invested=end?87000:0,State=end?"Completed":"Available",Queued=false},
                new{Definition="Tech_B",Index=4,EraIndex=2,Cost=100000,Invested=0,State=end?"Available":"LockedByTechnology",Queued=false}}}});
            return new(17,3,f,76,43,1000,doc,"sha");
        }
        var p=Frame(false);var q=Frame(true);
        SimulationWitness Legacy(SimulationWitness s)=>s with{Actual=edit(s.Actual,z=>{
            z.AsObject().Remove("TechnologyBook");z.AsObject().Remove("TechnologyReadback");})};
        check(InstantTarget(w,p,q).State=="Match","148.both");
        check(InstantTarget(w,Legacy(p),Legacy(q)).State=="ContextOnly","148.legacy");
        check(InstantTarget(w,p,Legacy(q)).State=="Unavailable","148.changed");
        foreach(var (label,change,want) in new (string,Action<JsonNode>,string)[]{
            ("seen",n=>n["Science"]!["Updated"]=99,"Unavailable"),("rows",n=>n["Science"]!["Rows"]=null,"Unavailable"),
            ("stock",n=>n["Science"]!["Stock"]=171,"Mismatch"),("scale",n=>n["Science"]!["Stock"]=171001,"Mismatch"),
            ("identity",n=>n["TechnologyBook"]!["Rows"]![0]!["Index"]=3,"Mismatch"),
            ("cost",n=>n["TechnologyBook"]!["Rows"]![0]!["Cost"]=86000,"Mismatch"),
            ("funds",n=>n["TechnologyBook"]!["Rows"]![0]!["Invested"]=0,"Mismatch"),
            ("viewer",n=>n["TechnologyBook"]!["Viewer"]=1,"Unavailable"),
            ("clock",n=>n["TechnologyBook"]!["Updated"]=99,"Unavailable"),
            ("queue",n=>n["Science"]!["Rows"]=new JsonArray(1),"Mismatch")})
            check(InstantTarget(w,p,q with{Actual=edit(q.Actual,change)}).State==want,"148.native-"+label);
    }
}
