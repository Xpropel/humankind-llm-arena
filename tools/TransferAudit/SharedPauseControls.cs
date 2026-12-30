using System.Text.Json;
using System.Text.Json.Nodes;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    static void SharedPauseControls(Action<bool,string> check)
    {
        const string kind="participate_shared_project",native="OrderParticipateToEmpireWideConstruction";
        const string id="join_0",receipt="33333333333333333333333333333333";
        const string category="EmpireWideConstructionParticipation";
        const string vm="Confirmed participate_shared_project in frame 14. Observations=1.\n"+
            "Shared site | F11 -> F14 | E2 | city 901 | Shrine at (3,1) | InConstruction | invested 0/64 | "+
            "participants 1 | rate 16/t | timer 4t | city row 52 at [0].";
        const string note="**Shared Participation Paused Prior Head**: Inserting New site (`JoinB`) at `[0]` shifted Old site (`JoinA`) "+
            "(Shared project total 22 -> 22/77 Ind. City contribution unknown.) from `[0]` to `[1]` "+
            "(this city pauses participation while behind the head). To resume it first, use "+
            "`city_queue(cityId=\"901\", op=\"move\", from=0, to=1)` (or `op=\"remove\", index=0` to stop this city's participation).";
        const string shortTag="[**PAUSED SHARED** 0/t here]";
        const string stalled="[**PAUSED SHARED — EMPIRE-WIDE STALLED: 0 Cities funding at `[0]`, `+0.0 Ind/t`!**]";
        const string ordinary="[Queued behind shared `[0]` — 0 Ind/t until `[0]` finishes]";
        const string body="SUCCESS Queue edits confirmed. Attempted 1/1. Matched replies 1.\n"+vm+"\n"+note+
            "\n- **Fixture Live Construction Queue (2 item(s), Industry=`+16/t`)**\r\n"+
            "  - `[0]` New site (`JoinB`) [**ACTIVE SHARED — funding +16 Ind/t**] | `0/64` Ind | displayed gain 16 Ind · UI progress 0/? Ind\r\n"+
            "  - `[1]` Old site (`JoinA`) "+stalled+" | `22/77` Ind | UI progress 0/? Ind";
        static J D(object x)=>JsonSerializer.SerializeToElement(x);
        static J Edit(J v,Action<JsonNode>? f){
            if(f==null)return v;
            var copy=JsonNode.Parse(v.GetRawText())!;f(copy);return D(copy);
        }
        static JsonNode Prior(JsonNode n)=>n["WondersAndProjects"]!["EmpireWideConstructions"]![0]!;
        static JsonNode Tail(JsonNode n)=>n["Settlements"]![0]!["ConstructionQueue"]![1]!;
        static string Time(int i)=>DateTimeOffset.UnixEpoch.AddSeconds(i).ToString("O");
        var args=D(new{op="shared",cityId="901",item="JoinB"});
        var p=D(new{settlementGuid="901",constructibleName="JoinB"});
        J Item(int index,bool prior)=>D(new{QueueIndex=index,ConstructionId=prior?35:52,DefinitionName=prior?"JoinA":"JoinB",
            Category=category,TargetColumn=-1,TargetRow=-1,TargetTileIndex=-1,ProductionCostExact=prior?77:64,
            InvestedProductionExact=prior?22:0,Presentation=new{ProductionGainExact=16,ProductionInvestedExact=0,
                ProductionCostExact=(int?)null}});
        J Site(bool prior,bool post)=>D(new{DefinitionName=prior?"Monument":"Shrine",ParticipationDefinitionName=prior?"JoinA":"JoinB",
            ProjectReference=new string(prior?'A':'B',64),EmpireIndex=2,IsAllocated=true,VisibleSiteOnly=false,ParticipantsObserved=true,
            ParticipatingSettlementGuids=prior || post?new[]{901}:Array.Empty<int>(),Status="InConstruction",TileIndex=prior?12:13,
            CostExact=prior?77:64,InvestedExact=prior?22:0,ProductionGainPerTurnExact=prior==post?0:16,
            IsFrozen=false,NumberOfRemainingProductionTurns=4,RemainingTurns=4});
        J View(bool post)=>D(new{Meta=new{GameId="g",LoadId="l",EmpireGuid=88,Turn=7,EmpireIndex=2,SandboxFrame=post?14:11,
            SeatObservationSequence=post?6:5,CapturedAtUtc=Time(post?14:11),WorldWidth=10,WorldHeight=10,IsAlive=true,BridgeVersion="0.6.20"},
            UnavailableSections=Array.Empty<string>(),Economy=new{FixedPointScale=1000},
            WondersAndProjects=new{EmpireWideConstructions=new[]{Site(true,post),Site(false,post)}},
            Settlements=new[]{new{SettlementGuid=901,Status="City",ObservedConstructionQueueLength=post?2:1,
                ConstructionQueue=post?new[]{Item(0,false),Item(1,true)}:new[]{Item(0,true)},
                AvailableConstructions=new[]{new{DefinitionName="JoinB",IsAvailable=true,IsSharedParticipation=true,
                    IsPositionable=false,IsEmpireWideConstruction=false}},LiveMeasures=new{ExactYields=new{Industry=16}},CurrentProductionStock=0}}});
        var order=D(new{ActionId=id,ActionType=kind,OrderType=native,Turn=7,EmpireIndex=2,Round=3,SubPhaseIndex=1,
            ReceiptId=receipt,ToolCallId="join",Parameters=p,Outcome="Applied",OutcomeKind=1,VerificationMessage=vm,Succeeded=true,
            IsTimeout=false,OrderResponse="Valid",PostOrderResponse="Valid",PostOrderResponseValue=1,FailureCode="",EngineFailureFlags=Array.Empty<int>()});
        J Index(bool after)=>D(new{ActionId=id,ActionType=kind,Turn=7,Seat=2,Seq=after?6:5,SandboxFrame=after?14:11,ToolName="city_queue",
            Stage=after?"post_accept":"pre_action",BatchId=id,BatchTotal=1,ItemIndex=1,NativeOrder=native,Disposition=after?"confirmed":"pre_action"});
        // Reseal mutated text unless this control explicitly attacks the signed length or digest.
        J Case(string text=body,Action<JsonNode>? post=null,Action<JsonNode>? toolChange=null,
            bool repeat=false,string? state=null,bool ordinaryHead=false,bool verifyRaw=false,bool wrongBatch=false)
        {
            var before=View(false);var after=Edit(View(true),post);
            if(ordinaryHead){
                before=Edit(before,n=>n["Settlements"]![0]!["ConstructionQueue"]![0]!["Category"]="Unit");
                after=Edit(after,n=>Tail(n)["Category"]="Unit");
            }
            var end=new{UnavailableSections=Array.Empty<string>()};
            var tool=Edit(D(new{ToolName="city_queue",ToolCallId="join",ReceiptId=receipt,ProviderCallSequence=9,
                Turn=7,EmpireIndex=2,Round=3,ArgumentsJson=args.GetRawText(),OrderRows=1,VerifiedActions=1,
                Succeeded=true,PendingVerification=false,IsEndTurnGate=false,ErrorCode="",
                Delivery=new{Schema=1,InputFrame=11,ReturnedFrame=14,InputObservation=5,ReturnedObservation=6,
                    InputCapturedAtUtc=Time(11),ReturnedCapturedAtUtc=Time(14),BodyChars=text.Length,BodySha256=Digest(text)},
                Observation=new{Turn=7,EmpireIndex=2,GameId="g",LoadId="l",ActionIds=new[]{id},InputFrame=11,
                    ReturnedFrame=14,Input=end,Returned=end}}),toolChange);
            var output=wrongBatch?Edit(Index(true),n=>n["BatchId"]="foreign_0"):Index(true);
            var tr=new Trial(new TransitControl([order],[tool]),Array.Empty<J>(),new[]{Index(false),output});
            tr.RememberAttempt(order,tool,1,0,1,text,state);
            if(repeat)tr.RememberAttempt(order,tool,1,0,1,text,state);
            var w=new ActionWitness(7,2,1,3,14,kind,native,p,args,before,after,text,state){Primary=order};
            tr.CheckQueue(w,Index(false),output,0,1,id,1);
            if(verifyRaw)check(tr.checks.Count(x=>x.Status!="Match")== (ordinaryHead?0:1) &&
                tr.checks.Single(x=>x.Stage=="FeedbackFacts" && x.Key=="Shared.Pause").Status==(ordinaryHead?"Match":"Mismatch"),
                "SharedPause.raw-"+(ordinaryHead?"ordinary":"shared"));
            return D(tr.participations.Single()).P("PauseDisplay");
        }
        void C(bool pass,string name)=>check(pass,"SharedPause."+name);
        var sample=Case(verifyRaw:true);
        C(sample.S("Scope")=="SignedBodyOnly" && sample.B("DiagnosticOnly") && sample.I("ScoreCredit")==0 &&
            sample.S("Notice")=="ExactCityPause" && sample.S("RowOne")=="StalledLabel" && sample.B("HeaderFound") &&
            sample.B("ShiftFound") && FieldFalse(sample,"OrdinaryRowTagFound"),"separate-markers");
        C(!Case(body.Replace(stalled,ordinary),ordinaryHead:true,verifyRaw:true).Known(),"ordinary-not-reclassified");
        C(Case(body.Replace(stalled,"[**PAUSED SHARED — behind `[0]`, 0 Ind/t until moved to `[0]`**]")).S("RowOne")=="SharedBehind","behind");
        C(Case(body.Replace(stalled,shortTag)).S("RowOne")=="SharedShort","reported-only");
        C(Case(body.Replace(stalled,"[SHARED · local production paused]")).S("RowOne")=="ProductionPaused","local-paused");
        C(Case(body.Replace(stalled,"[SHARED · local contribution uncertain]")).S("RowOne")=="ContributionUncertain","uncertain");
        C(Case(body.Replace(stalled,ordinary)).S("RowOne")=="Ordinary","legacy-tag-on-shared-row");
        C(Case(body.Replace(note+"\n","")).S("Notice")=="Absent","absent-notice");
        C(Case(body.Replace(note,note+"\n"+note)).S("Notice")=="OtherOrAmbiguous","duplicate-notice");
        C(Case(body.Replace("22 -> 22","0 -> 22")).S("Notice")=="OtherOrAmbiguous","wrong-pooled-figure");
        C(Case(body.Replace("cityId=\"901\"","cityId=\"902\"")).S("Notice")=="OtherOrAmbiguous","other-city");
        C(Case(body.Replace(stalled,shortTag.Replace("0/t here","10/t here"))).S("RowOne")=="Other","wrong-tag");
        C(Case(body.Replace("`22/77`","`0/77`")).S("RowOne")=="Unverified","other-amount");
        var dup=Case(body+"\n  - `[1]` "+ordinary);
        C(dup.S("Scope")=="UnboundDisplay" && !dup.P("OrdinaryRowTagFound").Known(),"duplicate-row");
        C(Case(body.Replace("at [0].","at [1].")).S("Scope")=="UnboundDisplay","changed-verification");
        C(Case(post:n=>Tail(n)["ConstructionId"]=77).S("Scope")=="UnboundShift","replaced-row");
        C(Case(post:n=>Prior(n)["ProjectReference"]=new string('D',64)).S("Scope")=="UnboundPriorProject","replaced-parent");
        C(Case(post:n=>n["WondersAndProjects"]!["EmpireWideConstructions"]!.AsArray().Add(Prior(n).DeepClone()))
            .S("Scope")=="UnboundPriorProject","ambiguous-parent");
        C(Case(post:n=>n["WondersAndProjects"]!["EmpireWideConstructions"]![1]!["ProductionGainPerTurnExact"]=4)
            .S("Scope")=="UnboundDisplay","other-new-rate");
        C(Case(wrongBatch:true).S("Scope")=="UnboundBatch","other-batch");
        C(Case(post:n=>Prior(n)["ParticipatingSettlementGuids"]![0]=902).S("Scope")=="UnboundPriorProject","lost-membership");
        C(Case(post:n=>Prior(n)["InvestedExact"]=23).S("Scope")=="UnboundPriorProject","inconsistent-project");
        C(Case(post:n=>n["Meta"]!["LoadId"]="new").S("Scope")=="UnboundShift","other-load");
        C(Case(toolChange:n=>n["Delivery"]!["BodyChars"]=body.Length-1).S("Scope")=="UnboundReceipt","unsigned-tail");
        C(Case(toolChange:n=>n["Delivery"]!["BodySha256"]=Digest("changed")).S("Scope")=="UnboundReceipt","digest");
        C(Case(toolChange:n=>n["Delivery"]!["ReturnedObservation"]=7).S("Scope")=="UnboundReceipt","other-observation");
        C(Case(toolChange:n=>n["Observation"]!["ActionIds"]![0]="other").S("Scope")=="UnboundReceipt","other-order");
        C(Case(repeat:true).S("Scope")=="UnboundReceipt","duplicate");
        C(Case(state:"LastBatch").S("Scope")=="UnboundReceipt","no-following-request");
        var noNotice=body.Replace(note+"\n","");
        var pasted=Case(noNotice+"\n"+note,toolChange:n=>{
            n["Delivery"]!["BodyChars"]=noNotice.Length;
            n["Delivery"]!["BodySha256"]=Digest(noNotice);
        });
        C(pasted.S("Scope")=="UnboundReceipt" && !pasted.P("HeaderFound").Known(),"notice-outside-signed-body");
    }
}
