using System.Text.Json;
using System.Text.Json.Nodes;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    static void MoneyDemandControls(Action<bool,string> check,Func<J,Action<JsonNode>,J> edit)
    {
        static J Data(object value)=>JsonSerializer.SerializeToElement(value);
        void Assert(bool condition,string key)=>check(condition,"MoneyBatch."+key);
        const string name="grievance_action_batch",order="OrderExecuteGrievanceActionBatch",aid="sample",
            rid="11223344556677889900aabbccddeeff";
        static DateTimeOffset Time(int frame)=>DateTimeOffset.UnixEpoch.AddSeconds(frame);
        var ids=new[]{4,5,2};var slots=new[]{0,1,2};var prices=new[]{2000,2000,2000};
        var range=Enumerable.Range(0,3).ToArray();
        J Page(bool post){
            int frame=post?517:514;
            var meta=new{EmpireIndex=2,EmpireGuid=11,Turn=50,NumberOfMajorEmpires=4,BridgeVersion="0.6.20",GameId="game",LoadId="load",
                WorldWidth=76,WorldHeight=43,IsAlive=true,IsReady=false,KnownFameStandings=new[]{new{EmpireIndex=1}},
                SandboxFrame=frame,SeatObservationSequence=post?205:203,CapturedAtUtc=Time(frame)};
            var cards=range.Select(i=>new{Index=ids[i],GrievanceType="UnprovokedAttack",AggrievedEmpireIndex=2,OffenderEmpireIndex=1,
                TargetGainType="Money",TargetTerritoryIndex=-1,TargetGainParamName="",TargetEntityGuid=i==2?3809L:(long?)null,
                MoneyValue=prices[i],MoneyValueExact=prices[i],Status="Active",TurnCreated=48+i,MaxDuration=10,
                IsCurrentlyValid=true,OverridedByDemand=false,Renounced=false,LinkedDemandIndex=post?slots[i]:-1}).ToArray();
            var claims=range.Select(i=>new{InitiatorEmpireIndex=2,TargetEmpireIndex=1,TurnCreated=50,Index=slots[i],
                TargetGainType="Money",TargetTerritoryIndex=-1,TargetGainParamName="",MoneyValue=prices[i],MoneyValueExact=prices[i],
                ConversionGain=(int?)null,ConversionGainExact=(int?)null,WarScoreCost=(int?)null,WarScoreCostExact=(int?)null,
                GrievanceType="UnprovokedAttack",Status="Valid",GrievanceCount=1,IncomingReference=(string?)null}).ToArray();
            var choices=(from op in new[]{"RenounceGrievance","CreateDemand"} from i in range select new{
                Action=op,Category="Aggression",GrievanceType="UnprovokedAttack",GrievanceIndex=ids[i],TurnObserved=48+i,MaxDuration=10,
                NumberOfUsableGrievances=3,IsAvailable=true,BatchAvailable=true,FailureFlags="None",
                MoralGainExact=0,OtherMoralGainExact=0,LeveragePointGainExact=(int?)null}).ToArray();
            var peer=new{OtherEmpireIndex=1,IsFullyKnown=true,OtherIsAlive=true,IsAtWar=false,DiplomaticState="Peace",
                TurnWhenStateBegun=25,MyWarSupport=55,TheirWarSupport=85,GrievanceOpportunities=post?[]:choices,
                Conflict=new{ViewerEmpireIndex=2,PartnerEmpireIndex=1,DemandSourcesRead=true,HasStalled=false,
                    MustAnswerEnforcedDemand=false,CrisisStatus=post?"OnGoing":"None"}};
            return Data(new{Meta=meta,Economy=new{FixedPointScale=1000,MoneyStockRaw=768760,MoneyStockExact=768.76m},
                UnavailableSections=Array.Empty<string>(),Diplomacy=new{GrievanceViewerEmpireIndex=2,MajorRelations=new[]{peer},
                    Grievances=cards,Demands=post?claims:[]}});
        }
        ActionWitness Make(){
            J before=Page(false),after=Page(true);
            string selection=string.Join(",",ids);
            var offered=Peer(before,2,1).List("GrievanceOpportunities").Where(x=>x.S("Action")=="CreateDemand").ToArray();
            string message="E1 CreateDemand confirmed for grievance IDs ["+selection+"]. "+string.Join(" ",range.Select(i=>
                $"Grievance#{ids[i]} → Demand#{slots[i]} created, validity=Valid."));
            var args=Data(new{action="demand_all",empireId=1,grievanceIds=selection});
            var p=Data(new{action="CreateDemand",otherEmpireIndex="1",grievanceIndices=selection,
                review=ReviewedMoneyLinks(before,1,offered)});
            return new(50,2,1,18,517,name,order,p,args,before,after,"SUCCESS: "+message,null){
                Primary=Data(new{ActionId=aid,ActionType=name,OrderType=order,OutcomeKind=1,VerificationMessage=message,
                    Succeeded=true,IsTimeout=false,OrderResponse="Valid",PostOrderResponse="Valid",PostOrderResponseValue=1,
                    FailureCode=(string?)null,EngineFailureFlags=Array.Empty<string>()})};
        }
        SimulationWitness Sample(bool post,Action<JsonNode>? mutate=null){
            int frame=post?517:514;
            var entries=range.Reverse().Select(i=>new{Viewer=2,Target=1,Kind="UnprovokedAttack",Gain="Money",Slot=slots[i],
                Money=prices[i],Created=50,Count=1,Active=true,Valid=false,StoredValidity=false,EffectiveMoneyValidity=true}).ToArray();
            var sim=Data(new{Seat=2,Frame=frame+1,TermReadback=1,PersonalReadback=1,EconomicReadback=1,BilateralReadback=1,
                OwnGrievanceReadback=1,OwnGrievances=Array.Empty<int>(),OutgoingDemands=post?entries:[],Balances=new{Money=768760},
                Partners=new[]{new{Viewer=2,Peer=1,State="Peace",Since=25,Stalled=false,Updated=post?515:509}}});
            if(mutate!=null)sim=edit(sim,mutate);
            var snap=Data(new{Version=1,DetailSchema=3,One=1000,Turn=50,Revision=post?1:0,Frame=frame,Token="sample",Process=7,
                Tiles=3268,Game="game",Load="load",BeganUtc=Time(frame).AddMilliseconds(-2),Utc=Time(frame).AddMilliseconds(-1),
                TermReadback=1,PersonalReadback=1,EconomicReadback=1,BilateralReadback=1,OwnGrievanceReadback=1,
                Seats=new[]{new{Seat=2,IsAlive=true,Simulation=sim}}});
            return new(50,2,frame,76,43,1000,sim,Digest(sim.GetRawText()),snap);
        }
        var w=Make();var batch=ReadMoneyBatch(w);
        Assert(batch!=null && w.Body.Length==205,"primary");
        var good=new Check("GameEffect",50,2,18,517,MoneyBatchEffect,"Match","bound","bound");
        var receipt=new Check("FeedbackFacts",50,2,18,517,MoneyBatchEffect,"BoundActionCoreOnly","exact","");
        var left=Sample(false);var right=Sample(true);
        var match=MoneyBatchTarget(w,left,right,[good,receipt]);
        Assert(match.State=="Match" && match.OwnMoneyDemandSlots is {Feedback:"ActionCoreOnly",AmountInActionCore:false,
            PaymentEstablished:false,GrievanceLinkSource:"PlayerViewsAndActionTicketOnly"} evidence &&
            evidence.PlayerLinks.Select(x=>x.Grievance).SequenceEqual(ids) && evidence.NativeOutgoing.Length==3 &&
            evidence.NativeOutgoing.All(x=>x.Amount==2000 && !x.StoredValidity && x.EffectiveMoneyValidity),"slots");
        Assert(MoneyBatchTarget(w,left,right,[good]).OwnMoneyDemandSlots?.Feedback=="Unconfirmed","noReceiver");
        Assert(MoneyBatchTarget(w,left,right,[good,receipt with{Status="Match"}]).OwnMoneyDemandSlots?.Feedback=="FullExact","exact");
        Assert(MoneyBatchTarget(w,left,right,[good,good]).State!="Match","duplicateCheck");
        Assert(MoneyBatchTarget(w,left,right,[good with{Status="Mismatch"}]).State!="Match","wrongCheck");
        void Reject(ActionWitness fault,string key)=>Assert(ReadMoneyBatch(fault)==null,key);
        void Before(Action<JsonNode> bad,string key)=>Reject(w with{Before=edit(w.Before,bad)},key);
        void After(Action<JsonNode> bad,string key)=>Reject(w with{After=edit(w.After,bad)},key);
        Reject(w with{Args=edit(w.Args,x=>x["grievanceIds"]="2,4,5")},"argOrder");
        Reject(w with{Parameters=edit(w.Parameters,x=>x["grievanceIndices"]="4,5,5")},"duplicateId");
        Reject(w with{Parameters=edit(w.Parameters,x=>x["review"]=Digest("wrong"))},"review");
        Reject(w with{Primary=edit(w.Primary,x=>x["VerificationMessage"]="short")},"ticket");
        Reject(w with{Primary=edit(w.Primary,x=>x["PostOrderResponse"]="Invalid")},"rejected");
        Reject(w with{Phase=2},"phase");
        Before(x=>x["Meta"]!["IsAlive"]=false,"eliminated");
        After(x=>x["Meta"]!["LoadId"]="elsewhere","load");
        After(x=>x["Meta"]!["SeatObservationSequence"]=203,"observation");
        After(x=>x["Economy"]!["MoneyStockRaw"]=768761,"cash");
        After(x=>x["Diplomacy"]!["MajorRelations"]![0]!["TheirWarSupport"]=90,"support");
        After(x=>x["Diplomacy"]!["MajorRelations"]![0]!["Conflict"]!["CrisisStatus"]="None","crisis");
        Before(x=>x["Diplomacy"]!["MajorRelations"]![0]!["GrievanceOpportunities"]![3]!["MoralGainExact"]=9,"reviewedGain");
        Before(x=>x["Diplomacy"]!["MajorRelations"]![0]!["GrievanceOpportunities"]![4]!["BatchAvailable"]=false,"unavailable");
        Before(x=>x["Diplomacy"]!["MajorRelations"]![0]!["GrievanceOpportunities"]![5]!["NumberOfUsableGrievances"]=2,"partial");
        After(x=>{var g=x["Diplomacy"]!["Grievances"]!;g[0]!["LinkedDemandIndex"]=1;g[1]!["LinkedDemandIndex"]=0;},"equalPriceSwap");
        After(x=>x["Diplomacy"]!["Grievances"]![1]!["LinkedDemandIndex"]=0,"duplicateSlot");
        After(x=>x["Diplomacy"]!["Grievances"]![2]!["TargetEntityGuid"]=null,"cardChanged");
        After(x=>x["Diplomacy"]!["Grievances"]![0]!["Renounced"]=true,"renounced");
        After(x=>x["Diplomacy"]!["Demands"]![2]!["GrievanceCount"]=2,"grouped");
        After(x=>x["Diplomacy"]!["Demands"]![2]!["Status"]="Invalid","invalid");
        After(x=>x["Diplomacy"]!["Demands"]![2]!["InitiatorEmpireIndex"]=1,"sender");
        After(x=>x["Diplomacy"]!["Demands"]![2]!["IncomingReference"]="other","reference");
        After(x=>x["Diplomacy"]!["Demands"]!.AsArray().RemoveAt(0),"missing");
        void Missing(SimulationWitness altered,string key)=>Assert(MoneyBatchTarget(w,left,altered,[good]).State!="Match",key);
        void Raw(Action<JsonNode> bad,string key)=>Missing(right with{Snapshot=edit(right.Snapshot,bad)},key);
        void Sim(Action<JsonNode> bad,string key)=>Missing(Sample(true,bad),key);
        void Term(Action<JsonNode> bad,string key)=>Sim(x=>bad(x["OutgoingDemands"]![0]!),key);
        Raw(x=>x["BeganUtc"]=Time(514),"overlap");
        Raw(x=>x["Utc"]=Time(517).AddMilliseconds(1),"late");
        Raw(x=>x["Frame"]=516,"neighbor");
        Raw(x=>x["Process"]=9,"process");
        Raw(x=>x["Game"]="other","game");
        Raw(x=>x["Token"]="other","window");
        Raw(x=>x["Seats"]![0]!["Simulation"]!["Frame"]=519,"digest");
        Raw(x=>x["Seats"]![0]!["IsAlive"]=false,"dead");
        Raw(x=>x["TermReadback"]=0,"reader");
        Missing(right with{NativeSha256=Digest("wrong")},"nativeDigest");
        Missing(right with{Viewer=0},"viewer");
        Sim(x=>x["Frame"]=517,"internalFrame");
        Sim(x=>x["Partners"]![0]!["Updated"]=514,"stale");
        Sim(x=>x["Partners"]![0]!["Stalled"]=true,"stall");
        Sim(x=>x["Balances"]!["Money"]=1,"wallet");
        Sim(x=>x["OutgoingDemands"]!.AsArray().RemoveAt(2),"incomplete");
        Sim(x=>x["OutgoingDemands"]!.AsArray().Add(new JsonObject()),"extra");
        Term(x=>x["Slot"]=1,"wrongNativeSlot");
        Term(x=>x["Active"]=false,"inactive");
        Term(x=>x["Target"]=0,"nativePeer");
        Term(x=>x["Viewer"]=1,"nativeSender");
        Term(x=>x["Count"]=2,"count");
        Term(x=>x["Created"]=49,"staleDemand");
        Term(x=>x["EffectiveMoneyValidity"]=false,"ineffective");
        Term(x=>x["EffectiveMoneyValidity"]=null,"unproven");
        Term(x=>x["StoredValidity"]=true,"inconsistentStorage");
        Term(x=>x["Money"]=2000000,"wrongScale");
        Term(x=>x["Money"]=2000.5m,"fraction");
        Term(x=>x["Kind"]="Trespassing","kind");
        Term(x=>x["Gain"]="DiplomaticAction","gain");
        var stored=Sample(true,x=>{var term=x["OutgoingDemands"]![0]!;term["Valid"]=true;term["StoredValidity"]=true;});
        Assert(MoneyBatchTarget(w,left,stored,[good]).OwnMoneyDemandSlots?.NativeOutgoing.Count(t=>t.StoredValidity)==1,"explicitTrue");
        var stub=new{UnavailableSections=Array.Empty<string>()};
        var tool=Data(new{ReceiptId=rid,ToolCallId=aid,ToolName="grievance",Turn=50,EmpireIndex=2,Round=18,ProviderCallSequence=165,
            ArgumentsJson=w.Args.GetRawText(),OrderRows=1,VerifiedActions=1,Succeeded=true,PendingVerification=false,
            IsEndTurnGate=false,ErrorCode="",Delivery=new{Schema=1,InputFrame=514,ReturnedFrame=517,InputObservation=203,
                ReturnedObservation=205,InputCapturedAtUtc=Time(514),ReturnedCapturedAtUtc=Time(517),
                BodyChars=w.Body.Length,BodySha256=Digest(w.Body)},
            Observation=new{GameId="game",LoadId="load",Turn=50,EmpireIndex=2,InputFrame=514,ReturnedFrame=517,
                ActionIds=new[]{aid},Input=stub,Returned=stub}});
        var action=Data(new{ReceiptId=rid,ToolCallId=aid,ActionId=aid,Turn=50,EmpireIndex=2,Round=18,SubPhase=18,SubPhaseIndex=1,
            PhaseKind="Interactive",OrderType=order,ActionType=name,Outcome="Applied",Succeeded=true,IsTimeout=false,
            OrderResponse="Valid",PostOrderResponse="Valid",PostOrderResponseValue=1,FailureCode=(string?)null,
            EngineFailureFlags=Array.Empty<string>(),VerificationMessage=w.Primary.S("VerificationMessage"),Parameters=w.Parameters});
        J Boundary(bool post)=>Data(new{ActionType=name,ActionId=aid,Turn=50,Seat=2,ToolName="grievance",Seq=post?174:173,
            Stage=post?"post_settle":"pre_action",SandboxFrame=post?517:514,Sha256=Digest(post?"after":"before")});
        bool Bound(J row,J sent,J end)=>OwnSingleActionBound(w,row,sent,0,1,"grievance") &&
            TrespassBinding(w,row,sent,Boundary(false),end,0,1);
        Assert(Bound(action,tool,Boundary(true)),"binding");
        MoneyNoticeControls(check,edit,w,action,tool,Boundary(false),Boundary(true),match);
        AdditionalMoneyControls(check,edit,w,action,tool,Boundary(false),Boundary(true),left,right);
        Assert(!Bound(action,edit(tool,x=>x["Delivery"]!["InputObservation"]=204),Boundary(true)),"inputClock");
        Assert(!Bound(action,edit(tool,x=>x["Observation"]!["ActionIds"]![0]="other"),Boundary(true)),"foreign");
        Assert(!Bound(action,tool,edit(Boundary(true),x=>x["Seq"]=175)),"gap");
        Assert(!Bound(edit(action,x=>x["Parameters"]!["grievanceIndices"]="4,2,5"),tool,Boundary(true)),"rowSwap");
        var exact=w with{ExactReceiver=166};
        Assert(MoneyBatchReceipt(w,batch!,tool,false)=="BoundActionCoreOnly","tailNotFull");
        Assert(MoneyBatchReceipt(exact,batch!,tool,false)=="BoundActionCoreOnly","failedReceiver");
        Assert(MoneyBatchReceipt(exact,batch!,tool,true)=="Match","noTail");
        Assert(MoneyBatchReceipt(exact with{Body=w.Body+" detached"},batch!,tool,true)=="UnverifiedMoneyBatch","extra");
        Assert(MoneyBatchReceipt(exact with{Delivery="Pending"},batch!,tool,true)=="UnverifiedMoneyBatch","pending");
        Assert(MoneyBatchReceipt(exact,batch!,edit(tool,x=>x["Delivery"]!["BodySha256"]=Digest("other")),true)=="UnverifiedMoneyBatch","bodyDigest");
        Assert(MoneyBatchReceipt(exact,batch!,edit(tool,x=>x["Delivery"]!["OrderText"]=new JsonObject()),true)=="UnverifiedMoneyBatch","envelope");
        // No particular slot numbers, sorting, or equal prices are assumed.
        ids=[7,0,13];slots=[9,4,11];prices=[150,300,225];
        var other=Make();var pair=Sample(false);var terminal=Sample(true);
        Assert(MoneyBatchTarget(other,pair,terminal,[good]).State=="Match","nonsequential");
        var swap=Sample(true,x=>{var sent=x["OutgoingDemands"]!;sent[0]!["Money"]=300;sent[1]!["Money"]=225;});
        Assert(MoneyBatchTarget(other,pair,swap,[good]).State!="Match","sameSumDifferentSlots");
    }
}
