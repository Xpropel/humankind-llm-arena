using System.Text.Json;
using System.Text.Json.Nodes;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    static void RecruitmentTailControls(Action<bool,string> check,Func<J,Action<JsonNode>,J> edit)
    {
        int seq=0;
        void Test(bool ok)=>check(ok,"110.rejected-tail."+(++seq));
        J To(object a)=>JsonSerializer.SerializeToElement(a);
        const string A="LandUnit_Archers",B="LandUnit_Spearmen",id="case",receipt="126e0e214f2911ed96960242ac120002";
        const string confirm="Confirmed enqueue_construction in frame 31. Observations=1.",stop="Rejected. No further orders sent.";
        const string d0="2026-01-01T01:04:01Z",d1="2026-01-01T01:04:02Z";
        var meta0=To(new{GameId="game",LoadId="load",Turn=6,EmpireIndex=2,SandboxFrame=29,SeatObservationSequence=4,CapturedAtUtc=d0});
        var meta1=To(new{GameId="game",LoadId="load",Turn=6,EmpireIndex=2,SandboxFrame=31,SeatObservationSequence=5,CapturedAtUtc=d1});
        var args=To(new{op="add",items=new[]{new{item=A},new{item=B}},cityId="41"});
        var wanted=ReadRequested(args,false);
        var tool=To(new{ToolName="city_queue",Turn=6,EmpireIndex=2,Round=8,ToolCallId=id,ReceiptId=receipt,ArgumentsJson=args.GetRawText(),
            ErrorCode="Invalid",Succeeded=false,VerifiedActions=1,OrderRows=2,PendingVerification=false,
            Observation=new{GameId="game",LoadId="load",Turn=6,EmpireIndex=2,InputFrame=29,ReturnedFrame=31,ActionIds=new[]{"case_0","case_1"}},
            Delivery=new{Schema=1,InputFrame=29,ReturnedFrame=31,InputObservation=4,ReturnedObservation=5,InputCapturedAtUtc=d0,ReturnedCapturedAtUtc=d1}});
        var good=To(new{ActionId="case_0",ToolCallId=id,ReceiptId=receipt,Turn=6,EmpireIndex=2,Round=8,SubPhaseIndex=0,
            ActionType="enqueue_construction",OrderType=AddUnitOrder,Outcome="Applied",Succeeded=true,IsTimeout=false,
            OrderResponse="Valid",PostOrderResponse="Valid",PostOrderResponseValue=1,FailureCode=(string?)null,
            EngineFailureFlags=(string[]?)null,Parameters=new{settlementGuid="41",constructibleName=A,atTop="false"},VerificationMessage=confirm});
        object[] readings=[new{Source="DepartmentOfIndustry.ValidateOrderEnqueueConstructible",Accepted=false,Masks=(object?)null},
            new{Source="AvailableConstruction.FailureFlags",ProviderEmpireIndex=-1,Accepted=(bool?)null,
                Masks=new[]{new{EnumType="ConstructionFailureFlags",MaskHex="0x4",Names=new[]{NoRecruit}}}}];
        var denied=To(new{ActionId="case_1",ToolCallId=id,ReceiptId=receipt,Turn=6,EmpireIndex=2,Round=8,SubPhaseIndex=0,
            ActionType="enqueue_construction",OrderType=AddUnitOrder,Outcome="Rejected",Succeeded=false,IsTimeout=false,
            OrderResponse="Invalid",PostOrderResponse="Invalid",PostOrderResponseValue=2,FailureCode=(string?)null,
            EngineFailureFlags=new[]{NoRecruit},Parameters=new{settlementGuid="41",constructibleName=B,atTop="false"},VerificationMessage=stop,
            ValidationStatus="Rechecked",ValidationFrame=31,ValidationReadings=readings});
        var n0=To(new{ActionId="case_0",OutcomeKind=1});
        var n1=To(new{ActionId="case_1",OutcomeKind=0,ValidationReadings=readings});
        J[] history=Enumerable.Range(0,4).Select(i=>To(new{Seq=16+i,Turn=6,Seat=2,SandboxFrame=i==0?29:31,
            ActionId="case_"+(i/2),BatchId="case_0",ToolName="city_queue",ActionType="enqueue_construction",NativeOrder=AddUnitOrder,
            Stage=i%2==0?"pre_action":i==1?"post_accept":"post_reject",Disposition=i%2==0?"pre_action":i==1?"confirmed":"rejected",
            ItemIndex=i/2+1,BatchTotal=2,RelativePath=i==0?"first":"second",Sha256=Digest(i==0?"first":"second")})).ToArray();
        bool Order(J t,J ok,J bad,J nx)=>RecruitmentItems(t,[ok,bad],wanted,0,31,[n0,nx]);
        Test(Order(tool,good,denied,n1));
        foreach(Action<JsonNode> change in new Action<JsonNode>[]{
            x=>x["ToolCallId"]="old",x=>x["VerifiedActions"]=2,x=>x["Succeeded"]=true,x=>x["OrderRows"]=1,
            x=>x["PendingVerification"]=true,x=>x["Observation"]!["ActionIds"]![1]="case_0",x=>x["ReceiptId"]="",
            x=>x["ArgumentsJson"]=edit(args,n=>n["items"]![1]!["x"]=5).GetRawText()})Test(!Order(edit(tool,change),good,denied,n1));
        foreach(Action<JsonNode> change in new Action<JsonNode>[]{
            x=>x["ActionId"]="case_0",x=>x["Parameters"]!["atTop"]="true",x=>x["Parameters"]!["constructibleName"]=A,
            x=>x["Parameters"]!["settlementGuid"]="23",x=>x["ValidationFrame"]=29,x=>x["Outcome"]="Applied",
            x=>x["IsTimeout"]=true,x=>x["OrderType"]="PreFlightValidation",x=>x["PostOrderResponseValue"]=1,x=>x["SubPhaseIndex"]=1,
            x=>x["ValidationStatus"]=null,x=>x["EngineFailureFlags"]![0]="Other"})Test(!Order(tool,good,edit(denied,change),n1));
        foreach(Action<JsonNode> change in new Action<JsonNode>[]{
            x=>x["ValidationReadings"]![0]!["Accepted"]=true,x=>x["ValidationReadings"]![1]!["ProviderEmpireIndex"]=1,
            x=>x["ValidationReadings"]![1]!["Masks"]![0]!["MaskHex"]="0x1",x=>x["ValidationReadings"]![1]!["Masks"]![0]!["Names"]![0]="Other",
            x=>x["ValidationReadings"]![1]!["Source"]="guess"}){
            Test(!Order(tool,good,edit(denied,change),edit(n1,change)));
        }
        Test(!Order(tool,good,denied,edit(n1,x=>x["ValidationReadings"]=null)));
        Test(!Order(tool,edit(good,x=>x["Succeeded"]=false),denied,n1));

        bool Bound(J[] steps)=>RecruitFrames(tool,steps,meta0,meta1,2);
        Test(Bound(history));
        Test(!Bound(history[..3]));
        Test(!Bound([..history,history[^1]]));
        foreach(var (k,field,value) in new[]{(0,"NativeOrder","other"),(1,"Sha256",Digest("false")),(2,"ActionId","case_0"),
            (3,"BatchId","case_2"),(3,"Stage","post_unsubmitted"),(3,"Disposition","confirmed"),(3,"RelativePath","mismatch")}){
            var copy=history.ToArray();copy[k]=edit(copy[k],x=>x[field]=value);
            Test(!Bound(copy));
        }
        foreach(var pair in new[]{(3,"SandboxFrame",32),(3,"Seq",18),(2,"ItemIndex",1),(1,"BatchTotal",1),(3,"Seat",0),(3,"Turn",8)}){
            var copy=history.ToArray();copy[pair.Item1]=edit(copy[pair.Item1],x=>x[pair.Item2]=pair.Item3);
            Test(!Bound(copy));
        }
        Test(!RecruitFrames(tool,history,edit(meta0,x=>x["LoadId"]="older"),meta1,2));
        Test(!RecruitFrames(tool,history,meta0,edit(meta1,x=>x["SeatObservationSequence"]=6),2));
        Test(!RecruitFrames(tool,history,meta0,edit(meta1,x=>x["CapturedAtUtc"]=d0),2));
        var city=To(new{SettlementGuid=41,Status="City",Population=2,QueuedPopulation=2,LiveMeasures=new{QueuedPopulation=2,ExactYields=new{Population=2}},
            ObservedConstructionQueueLength=2,ConstructionQueue=new[]{1,2},AvailableConstructions=new[]{new{DefinitionName=B,ProviderEmpireIndex=-1,
            Category="Unit",FullFailureFlags=NoRecruit,PopulationInstantExact=1,PopulationInstantCost=1}}});
        bool BoundBudget(J c)=>RecruitBalance(To(new{Settlements=new[]{c}}),"41",B);
        Test(BoundBudget(city));
        foreach(Action<JsonNode> change in new Action<JsonNode>[]{
            x=>x["Status"]="Camp",x=>x["QueuedPopulation"]=1,x=>x["Population"]=4,x=>x["LiveMeasures"]!["QueuedPopulation"]=null,
            x=>x["AvailableConstructions"]![0]!["PopulationInstantCost"]=0,x=>x["AvailableConstructions"]![0]!["FullFailureFlags"]="None",
            x=>x["AvailableConstructions"]![0]!["DefinitionName"]=A,x=>x["ObservedConstructionQueueLength"]=1})Test(!BoundBudget(edit(city,change)));
        const string reason="enqueue_construction returned Invalid. EngineFailureFlags=NotEnoughPopulation. Order OrderEnqueueConstructible returned Invalid. "+
            "Check current player restrictions and refresh the target. [ConstructionFailureFlags=NotEnoughPopulation] "+stop;
        string text=$"ERROR [Invalid] cityId=41 add request 2/2 (1 confirmed) {B}. {reason} Attempted 2/2. Matched replies 2.\n{confirm}\n"+
            $"BatchBreakdown: [Applied]=[{A}] | [Auto-enqueued prerequisites]=[none] | [Unsubmitted remaining]=[none] | [Stop reason]=Invalid: {B} — {reason} "+
            "(do not replay applied items; submit only remaining unsubmitted intents)\n- **Test Live Construction Queue (2 item(s))\nrow";
        bool Report(string s)=>PrintedRecruitRejection(s,"41",wanted,[good,denied],history);
        Test(Report(text));
        foreach(string token in new[]{"41","(1 confirmed)",A,B,"Attempted 2/2","Matched replies 2","[none]","[Applied]","31.","Observations=1",
            "Live Construction Queue","[Invalid]",NoRecruit,"Rejected.","Stop reason"})Test(!Report(text.Replace(token,"tamper")));
        Test(!Report(text+"\n"+confirm));
        Test(!Report(text+"\nSUCCESS: extra"));
        Test(!Report(text+"\n[Applied]=[more]"));
    }
}
