using System.Text.Json.Nodes;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    static void EnemyAllianceControls(Action<bool,string> check){
        void C(bool ok,string name)=>check(ok,"ACRenounce."+name);
        const string action="grievance_action",order="OrderExecuteGrievanceAction";
        const int turn=14,peer=1,me=2,slot=6;
        var args=FlagJson(new{action="renounce",empireId=peer,grievanceId=slot});
        var p=FlagJson(new{action="RenounceGrievance",otherEmpireIndex="1",grievanceIndex="6"});
        DateTimeOffset Clock(bool last)=>DateTimeOffset.UnixEpoch.AddSeconds(last?3:1);
        J View(bool last){
            var meta=new{Turn=turn,EmpireIndex=me,EmpireGuid=51,GameId="G",LoadId="L",BridgeVersion="0.6.20",
                IsAlive=true,NumberOfMajorEmpires=4,SandboxFrame=last?115:111,SeatObservationSequence=last?45:40,
                CapturedAtUtc=Clock(last),KnownFameStandings=new[]{new{EmpireIndex=peer}}};
            var g=new{AggrievedEmpireIndex=me,OffenderEmpireIndex=peer,Index=slot,GrievanceType="AlliedWithMyEnemy",
                TargetGainType="DiplomaticAction",TargetGainParamName="",TargetEntityGuid=(int?)null,TargetTerritoryIndex=-1,
                MoneyValue=(int?)null,MoneyValueExact=(int?)null,ObsoleteGainExact=210,TurnCreated=turn,MaxDuration=6,
                IsCurrentlyValid=true,OverridedByDemand=false,Renounced=last,Status=last?"Renounced":"Active",LinkedDemandIndex=-1};
            var option=new{GrievanceIndex=slot,Action="RenounceGrievance",GrievanceType=g.GrievanceType,TurnObserved=turn,
                FailureFlags="None",IsAvailable=true};
            var r=new{OtherEmpireIndex=peer,OtherIsAlive=true,IsFullyKnown=true,IsAtWar=false,DiplomaticState="Peace",
                TurnWhenStateBegun=10,MyWarSupport=49,TheirWarSupport=51,TheirWarSupportKnown=true,
                Conflict=new{ViewerEmpireIndex=me,PartnerEmpireIndex=peer,DemandSourcesRead=true,EffectiveState="Peace"},
                GrievanceOpportunities=last?Array.Empty<object>():new object[]{option}};
            return FlagJson(new{Meta=meta,UnavailableSections=Array.Empty<string>(),
                Economy=new{FixedPointScale=1000,MoneyStock=125.625m,MoneyStockExact=125.625m,MoneyStockRaw=125625},
                Diplomacy=new{GrievanceViewerEmpireIndex=me,MajorRelations=new[]{r},Grievances=new[]{g},Demands=Array.Empty<object>()}});
        }
        string text="SUCCESS: Grievance `6` (`RenounceGrievance`, Type=`AlliedWithMyEnemy`, Created=T14, Gain=`DiplomaticAction`) against Empire #1."+
            " Active -> Renounced. ActiveOwnGrievances=`0` (0 linked, 1 renounced/inactive or non-own records)."+
            " The `grievance` tool unmounts dynamically until a new active grievance arises."+
            " Treasury Money `125.625` -> `125.625` (observed delta `0`)."+
            " Prior `ObsoleteGain=210` Money is the expiry/obsolescence figure (distinct from active renounce payout)."+
            " | WarSupport(E1): Mine=`49 -> 49`, Theirs=`51 -> 51`";
        J Ticket(string line)=>FlagJson(new{ActionId="A",ActionType=action,OrderType=order,OutcomeKind=1,Succeeded=true,
            OrderResponse="Valid",PostOrderResponse="Valid",PostOrderResponseValue=1,IsTimeout=false,FailureCode="",
            EngineFailureFlags=Array.Empty<string>(),VerificationMessage=line[9..]});
        J Row(string line)=>FlagEdit(Ticket(line),o=>{o["Turn"]=turn;o["Round"]=9;o["EmpireIndex"]=me;
            o["Outcome"]="Applied";o["SubPhaseIndex"]=1;o["Parameters"]=JsonNode.Parse(p.GetRawText());
            o["ToolCallId"]="A";o["ReceiptId"]="Receipt";});
        J Tool(string line)=>FlagJson(new{ToolCallId="A",ReceiptId="Receipt",ProviderCallSequence=20,ToolName="grievance",
            Turn=turn,EmpireIndex=me,Round=9,SubPhaseIndex=1,ArgumentsJson=args.GetRawText(),OrderRows=1,VerifiedActions=1,
            IsEndTurnGate=false,PendingVerification=false,Succeeded=true,Observation=new{GameId="G",LoadId="L",Turn=turn,
                EmpireIndex=me,ActionIds=new[]{"A"},InputFrame=111,ReturnedFrame=115,Input=new{UnavailableSections=Array.Empty<string>()},
                Returned=new{UnavailableSections=Array.Empty<string>()}},
            Delivery=new{Schema=1,BodyChars=line.Length,BodySha256=Digest(line),InputFrame=111,ReturnedFrame=115,
                InputObservation=40,ReturnedObservation=45,InputCapturedAtUtc=Clock(false),ReturnedCapturedAtUtc=Clock(true)}});
        var w=new ActionWitness(turn,me,1,9,115,action,order,p,args,View(false),View(true),text,null){Primary=Ticket(text),ExactReceiver=21};
        SimulationWitness Sample(int frame)=>new(turn,me,frame,54,44,1000,
            FlagJson(new{Seat=me,Frame=frame+1,TermReadback=1,EconomicReadback=1,Balances=new{Money=125625},
                OwnGrievances=Array.Empty<object>(),OutgoingDemands=Array.Empty<object>()}),"fixture",
            FlagJson(new{TermReadback=1,EconomicReadback=1}));
        void Test(string name,ActionWitness record,bool effect,bool feedback,J? actual=null,J? ledger=null){
            J t=actual??Tool(text),row=ledger??Row(text);
            var trial=new Trial(new TransitControl([row],[t]));
            trial.CheckEnemyAlliance(record,row,t,0,1);
            bool Has(string group)=>trial.checks.Count(k=>k.Stage==group && k.Status=="Match")==1;
            var direct=ObserveTarget(record,Sample(111),Sample(115),default,trial.checks.ToArray());
            C(Has("GameEffect")==effect && Has("FeedbackFacts")==feedback && direct.State!="Match" &&
              (!effect || direct is {State:"ContextOnly",Evidence:"StableOwnMoneyAndNoDemandsOnly"}),name);
        }
        Test("Exact",w,true,true);
        Test("Pending",w with{Delivery="Pending",Body="",ExactReceiver=0},true,false);
        Test("NoReceiver",w with{ExactReceiver=0},true,false);
        Test("Past",w with{ExactReceiver=20},true,false);
        Test("Stale",w with{Delivery="LastBatch"},true,false);
        int index=0;
        foreach(var forged in new[]{text.Replace("210","211"),text.Replace("49","51"),text.Replace("#1","#2"),
            text.Replace("Renounced.","Paid."),text.Replace("AlliedWithMyEnemy","NotJoiningWar"),
            text.Replace("Active ->","Pending ->"),text.Replace("125.625","125.626"),text+" extra"}){
            Test("Rebound"+(++index),w with{Body=forged,Primary=Ticket(forged)},true,false,Tool(forged),Row(forged));
        }
        foreach(string k in new[]{"TurnCreated","Index","OffenderEmpireIndex","AggrievedEmpireIndex","TargetGainType",
            "TargetEntityGuid","TargetTerritoryIndex","TargetGainParamName","ObsoleteGainExact","GrievanceType",
            "Renounced","Status","LinkedDemandIndex","OverridedByDemand","MaxDuration","MoneyValueExact","IsCurrentlyValid"})
            Test("Absent"+k,w with{After=FlagEdit(w.After,n=>n["Diplomacy"]!["Grievances"]![0]!.AsObject().Remove(k))},false,false);
        foreach(string k in new[]{"EmpireIndex","EmpireGuid","GameId","LoadId","SandboxFrame","SeatObservationSequence","CapturedAtUtc"})
            Test("Meta"+k,w with{After=FlagEdit(w.After,n=>n["Meta"]![k]=null)},false,false);
        static JsonNode Claim(JsonNode n)=>n["Diplomacy"]!["Grievances"]![0]!;
        static JsonNode Partner(JsonNode n)=>n["Diplomacy"]!["MajorRelations"]![0]!;
        foreach(var edit in new Action<JsonNode>[]{
            n=>Claim(n)["TargetGainType"]="Money",n=>Claim(n)["LinkedDemandIndex"]=2,n=>Claim(n)["MaxDuration"]=8,
            n=>Claim(n)["ObsoleteGainExact"]=211,n=>Claim(n)["OffenderEmpireIndex"]=0,n=>Claim(n)["IsCurrentlyValid"]=false,
            n=>Claim(n)["TargetEntityGuid"]=1,n=>Claim(n)["MoneyValueExact"]=0,n=>Claim(n)["Status"]="Expired",
            n=>n["Diplomacy"]!["Grievances"]!.AsArray().Add(Claim(n).DeepClone()),
            n=>n["Diplomacy"]!["Demands"]!.AsArray().Add(new JsonObject()),n=>Partner(n)["TheirWarSupportKnown"]=false,
            n=>Partner(n)["IsAtWar"]=true,n=>Partner(n)["MyWarSupport"]=0,n=>Partner(n)["DiplomaticState"]="Alliance",
            n=>n["Economy"]!["MoneyStockRaw"]=335625,n=>n["UnavailableSections"]!.AsArray().Add("Diplomacy")})
            Test("Mutated"+(++index),w with{After=FlagEdit(w.After,edit)},false,false);
        Test("MissingSource",w with{Before=FlagEdit(w.Before,n=>Partner(n)["GrievanceOpportunities"]!.AsArray().Clear())},false,false);
        Test("DifferentAction",w,false,false,FlagEdit(Tool(text),n=>n["ToolCallId"]="B"));
        Test("WrongObservation",w,false,false,FlagEdit(Tool(text),n=>n["Delivery"]!["InputObservation"]=42));
        Test("MutatedReceipt",w,true,false,FlagEdit(Tool(text),n=>n["Delivery"]!["BodySha256"]=Digest("other")));
        Test("UnexpectedPanel",w,true,false,FlagEdit(Tool(text),n=>n["Delivery"]!["OrderText"]=new JsonObject()));
        C(RenouncedEnemyAlliance(w) && !NoncashWarRenunciation(w) && !ReligionRenunciation(w) &&
          !RefusedTreatyRenunciation(w) && !BatchRenunciation(w),"Isolation");
    }
}
