using System.Text.Json;
using System.Text.Json.Nodes;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    static void ProjectStopControls(Action<bool,string> check,Func<J,Action<JsonNode>,J> edit)
    {
        static J Data(object row)=>JsonSerializer.SerializeToElement(row);
        void C(bool ok,string label)=>check(ok,"ProjectStop."+label);
        var clock=DateTimeOffset.UnixEpoch.AddHours(2);
        const string name="Extension_ArtificialWonder_Test",id="example",aid=id+"_0";
        string args=Data(new{op="start_shared",cityId="1204",item=name,x=24,y=22}).GetRawText();
        J View(string sight)=>Data(new{
            Meta=new{BridgeVersion="0.6.20",SandboxFrame=481,Turn=50,EmpireIndex=1,WorldWidth=76,WorldHeight=43,
                GameId="g",LoadId="l",IsAlive=true,IsReady=false,NumberOfMajorEmpires=4,SeatObservationSequence=209,CapturedAtUtc=clock},
            UnavailableSections=Array.Empty<string>(),
            Settlements=new[]{new{Status="City",SettlementGuid=1204,MainTerritoryIndex=33,ObservedConstructionQueueLength=1,
                AvailableConstructions=new[]{new{DefinitionName=name,IsEmpireWideConstruction=true,IsPositionable=true,
                    IsArtificialWonder=true,ProviderEmpireIndex=-1,IsSharedParticipation=false,IsAvailable=false,
                    FailureFlags="NoValidTileInRegion|ConstructionInsideBattle"}},
                ConstructionQueue=new[]{new{QueueIndex=0,ConstructionId=23,DefinitionName="Building_A",TargetTileIndex=-1,
                    FailureFlags="ConstructionInsideBattle",InvestedProductionExact=10,ProductionCostExact=80}},Districts=Array.Empty<int>()}},
            Map=new{HexTilesIncluded=true,ExploredHexTiles=new[]{new{TileIndex=1696,Column=24,Row=22,TerritoryIndex=33,VisibilityState=sight}},
                ExploredTerritories=new[]{new{TerritoryIndex=33,OwnerEmpireIndex=1,SettlementGuid=1204}}},
            WondersAndProjects=new{ArtificialWonders=new[]{new{DefinitionName=name,Status="Claimed",IsClaimedByViewer=true,
                PlacementCheckKnown=true,CanPlaceNow=true,IsBuilt=false,IsInConstruction=false,ClaimerEmpireIndex=1,ClaimedByEmpireIndex=1,
                BuiltTileIndex=-1}}},
            Military=new{ActiveBattles=new[]{new{BattleGuid=96,AttackerEmpireIndex=0,DefenderEmpireIndex=1,IsFinished=false,
                BattleState="Confirmation",BattleTileIndex=77,ViewerTurn=new{OwnContenderVerified=true,EmpireIndex=1,BattleState="Confirmation"}}}}});
        var view=View("LiveVisible");
        string queue="- **Sample Live Construction Queue (1 item(s), Industry=`50/t`)**:\r\n"+
            "- Population for new recruitment F481 | 7 current - 1 reserved by queue = 6 unreserved.\r\n"+
            "  - **[Queue Paused — `ConstructionInsideBattle`]**: paused\r\n"+
            "  - `[0]` Warehouse (`Building_A`) | `10/80` Ind";
        string head="ERROR [ProjectSelectionUnavailable] cityId=1204 start_shared request 1/1 (0 confirmed) "+name+
            " (24,22). Select a current project in this city's construction menu. Attempted 0/1. Matched replies 0.";
        string body=head+"\n"+queue;
        string mark="`battleId=\"96\"` @ (1,1)",state="State=`Confirmation`, Attacker=E0 (Sample) vs Defender=E1 (You)";
        string lead=Notice+mark+" ("+state+") => Call `battle_command(battleId=\"96\", action=\"confirm\")`\n"+
            Detail+mark+" | "+state+"\n"+SelectionNotice+"\n\n";
        J Tool(string text)=>Data(new{Turn=50,EmpireIndex=1,Round=11,ToolName="city_queue",ProviderCallSequence=145,TargetKey="1204",
            ToolCallId=id,ArgumentsJson=args,Succeeded=false,OrderRows=0,VerifiedActions=0,IsEndTurnGate=false,PendingVerification=false,
            ErrorCode=ProjectSelectionStop,ReceiptId=(string?)null,Observation=(string?)null,
            Delivery=new{Schema=1,InputFrame=481,ReturnedFrame=481,InputObservation=209,ReturnedObservation=209,
                InputCapturedAtUtc=clock,ReturnedCapturedAtUtc=clock,BodyChars=text.Length,BodySha256=Digest(text)}});
        J Index(bool end)=>Data(new{Seq=end?2:1,TimestampUtc=clock.AddSeconds(end?2:1),Turn=50,Seat=1,SandboxFrame=481,
            Stage=end?"post_unsubmitted":"pre_action",ToolName="city_queue",ActionType=PlaceShared,ActionId=aid,
            Sha256=Digest(view.GetRawText()).ToLowerInvariant(),Bytes=System.Text.Encoding.UTF8.GetByteCount(view.GetRawText()),
            RelativePath="action_views/T0050_E1_seq0001_pre_action.json",Deduplicated=end,BatchId=aid,ItemIndex=1,
            BatchTotal=1,NativeOrder=PlaceNative,Disposition=end?"not_submitted":"pre_action"});
        J tool=Tool(body),start=Index(false),stop=Index(true);
        var selected=BlockedProjectAt(tool,view);
        C(selected is {Tile:1696} && BlockedProjectAt(tool,View("ExploredFogged"))==selected,"eligible");
        C(ProjectStopPair(tool,[tool],[],[start,stop])!=null,"onePair");
        C(ProjectStopPair(tool,[tool,tool],[],[start,stop])==null,"sameIdTwice");
        C(ProjectStopPair(tool,[tool],[Data(new{ToolCallId=id})],[start,stop])==null,"hasAction");
        C(ProjectStopPair(tool,[tool],[Data(new{ToolCallId="other",ActionId=aid})],[start,stop])==null,"keyReused");
        C(ProjectStopPair(tool,[tool],[],[start,stop,stop])==null,"duplicate");
        C(ProjectStopPair(tool,[tool],[],[start,stop,Data(new{Seq=1})])==null,"duplicateSeq");
        C(ProjectStopPair(tool,[tool],[],[start])==null,"half");
        C(ProjectStopPair(tool,[tool],[],[stop,start])==null,"order");
        void BadTool(Action<JsonNode> action,string key){
            var altered=edit(tool,action);C(ProjectStopPair(altered,[altered],[],[start,stop])==null,key);
        }
        BadTool(n=>n["OrderRows"]=1,"row");
        BadTool(n=>n["VerifiedActions"]=1,"verified");
        BadTool(n=>n["Succeeded"]=true,"success");
        BadTool(n=>n["PendingVerification"]=true,"pending");
        BadTool(n=>n["ErrorCode"]="InvalidWonderPlacementSite","otherCode");
        BadTool(n=>n["ReceiptId"]="other","receipt");
        BadTool(n=>n["Observation"]=new JsonObject(),"execution");
        BadTool(n=>n["Delivery"]!["ReturnedObservation"]=210,"sameFrame");
        BadTool(n=>n["Delivery"]!["InputCapturedAtUtc"]=clock.AddTicks(-1),"clock");
        void BadIndex(Action<JsonNode> action,string key)=>C(ProjectStopPair(tool,[tool],[],[start,edit(stop,action)])==null,key);
        BadIndex(n=>n["TimestampUtc"]=clock,"time");
        BadIndex(n=>n["BatchId"]="other","batch");
        BadIndex(n=>n["Seq"]=3,"hole");
        BadIndex(n=>n["ActionId"]=id,"suffix");
        BadIndex(n=>n["ActionType"]="enqueue_construction","kind");
        BadIndex(n=>n["NativeOrder"]="OrderEnqueueConstructible","native");
        BadIndex(n=>n["Stage"]="post_accept","accepted");
        BadIndex(n=>n["Disposition"]="confirmed","confirmed");
        BadIndex(n=>n["Sha256"]=Digest("wrong"),"hash");
        BadIndex(n=>n["Bytes"]=1,"bytes");
        BadIndex(n=>n["RelativePath"]="../elsewhere.json","path");
        BadIndex(n=>n["Seat"]=0,"seat");
        BadIndex(n=>n["Turn"]=49,"turn");
        BadIndex(n=>n["ItemIndex"]=2,"slot");
        BadIndex(n=>n["Deduplicated"]=false,"dedup");
        BadIndex(n=>n["BatchTotal"]=2,"size");
        BadIndex(n=>n["SandboxFrame"]=482,"frame");
        void BadView(Action<JsonNode> action,string key)=>C(BlockedProjectAt(tool,edit(view,action))==null,key);
        BadView(n=>n["Meta"]!["EmpireIndex"]=0,"viewer");
        BadView(n=>n["Meta"]!["WorldSeed"]=1,"scope");
        BadView(n=>n["Meta"]!["SeatObservationSequence"]=211,"differentRead");
        BadView(n=>n["Settlements"]![0]!["AvailableConstructions"]![0]!["IsAvailable"]=true,"available");
        BadView(n=>n["Settlements"]![0]!["AvailableConstructions"]![0]!["IsAvailable"]=null,"unknown");
        BadView(n=>n["Settlements"]![0]!["AvailableConstructions"]![0]!["ProviderEmpireIndex"]=0,"provider");
        BadView(n=>n["Settlements"]![0]!["AvailableConstructions"]![0]!["FailureFlags"]="None","noFlags");
        BadView(n=>n["Settlements"]![0]!["ConstructionQueue"]![0]!["TargetTileIndex"]=1696,"occupied");
        BadView(n=>n["WondersAndProjects"]!["ArtificialWonders"]![0]!["CanPlaceNow"]=false,"notClaimable");
        BadView(n=>n["WondersAndProjects"]!["ArtificialWonders"]![0]!["ClaimerEmpireIndex"]=0,"wrongOwner");
        BadView(n=>n["Map"]!["ExploredHexTiles"]![0]!["VisibilityState"]="Unexplored","hidden");
        BadView(n=>n["Map"]!["ExploredTerritories"]![0]!["SettlementGuid"]=2,"otherCity");
        BadView(n=>n["Map"]!["ExploredTerritories"]![0]!["OwnerEmpireIndex"]=0,"foreign");
        C(BlockedProjectAt(edit(tool,n=>n["TargetKey"]="other"),view)==null,"target");
        C(BlockedProjectAt(edit(tool,n=>n["ArgumentsJson"]=args.Replace("24","25")),view)==null,"argSite");
        C(SelectionHeading(body,tool,view,selected!,out bool alert)=="GenericSelection" && !alert,"plain");
        C(SelectionHeading(lead+body,Tool(lead+body),view,selected!,out alert)=="GenericSelection" && alert,"battle");
        string future=body.Replace(ProjectGateOld,SelectionAdvice(selected!,481));
        C(SelectionHeading(future,Tool(future),view,selected!,out _)=="EmpireAndCitySeparated","newAdvice");
        void BadBody(string text,string key)=>C(SelectionHeading(text,Tool(text),view,selected!,out _)==null,key);
        BadBody(body.Replace("24,22","23,22"),"wrongSite");
        BadBody(body.Replace("cityId=1204","cityId=12040"),"wrongCity");
        BadBody(body.Replace("Attempted 0/1","Attempted 1/1"),"attempted");
        BadBody(body.Replace("Matched replies 0","Matched replies 1"),"replies");
        BadBody(body.Replace("Building_A","Building_B"),"wrongQueue");
        BadBody(body.Replace("10/80","11/80"),"wrongCost");
        BadBody(lead.Replace("96","95")+body,"battleId");
        BadBody(lead.Replace(SelectionNotice,"  - stale")+body,"stale");
        BadBody("anything\n\n"+body,"anonymous");
        BadBody(body+"\n"+head,"conflict");
        C(SelectionHeading(body,Tool(body+" "),view,selected!,out _)==null,"digest");
        string digest=ToolDigest(id,"city_queue",args);
        var sender=Data(new{Turn=50,EmpireIndex=1,SubPhaseIndex=1,Round=11,CallSequence=145,CallIndexWithinTurn=11,
            PhaseKind="Interactive",ServedModel="test",ReturnedToolDigests=new[]{digest}});
        var receiver=Data(new{Turn=50,EmpireIndex=1,SubPhaseIndex=1,Round=12,CallSequence=146,CallIndexWithinTurn=12,
            PhaseKind="Interactive",ServedModel="test"});
        J Envelope(string content)=>Data(new{messages=new object[]{
            new{role="assistant",tool_calls=new[]{new{id,type="function",function=new{name="city_queue",arguments=args}}}},
            new{role="tool",tool_call_id=id,content}}});
        bool Linked(J first,J next,J request,J[] stream)=>SelectionEnvelope(first,next,stream,request,[tool],tool,body,out _);
        var doc=Envelope(body);
        C(Linked(sender,receiver,doc,[sender,receiver]),"adjacent");
        C(SelectionEnvelope(sender,receiver,[sender,receiver],Envelope(body+"\r\nhost"),[tool],tool,body,out int tail) && tail==6,"outside");
        C(!Linked(sender,receiver,Envelope(body+"\nERROR [other]"),[sender,receiver]),"outsideConflict");
        C(!Linked(sender,receiver,Envelope(body+"x"),[sender,receiver]),"noBoundary");
        C(!Linked(sender,receiver,edit(doc,x=>x["messages"]![0]!["tool_calls"]![0]!["function"]!["arguments"]="{}"),
            [sender,receiver]),"forgedEcho");
        C(!Linked(sender,receiver,edit(doc,x=>x["messages"]![1]!["tool_call_id"]="other"),[sender,receiver]),"receiptId");
        C(!Linked(sender,edit(receiver,x=>x["EmpireIndex"]=3),doc,[sender,receiver]),"wrongReceiver");
        C(!Linked(sender,edit(receiver,x=>x["CallIndexWithinTurn"]=13),doc,[sender,receiver]),"skip");
        C(!Linked(sender,edit(receiver,x=>x["SubPhaseIndex"]=2),doc,[sender,receiver]),"wake");
        C(!Linked(sender,receiver,doc,[sender,edit(receiver,x=>x["CallSequence"]=147)]),"interrupted");
        var proof=new SelectionProof(50,1,11,145,146,481,209,1,2,"1204",name,1696,"unavailable","GenericSelection",
            false,0,Digest(id),Digest(body),Digest(view.GetRawText()));
        C(IndependentStop(proof,[proof],new()),"isolated");
        C(!IndependentStop(proof,[proof,proof],new()),"collision");
        C(!IndependentStop(proof,[proof,proof with{StartSeq=2,EndSeq=3,Call=148,ToolIdentitySha256=Digest("b")}],new()),"overlap");
        C(!IndependentStop(proof,[proof],new(){2}),"claimedAlready");
    }
}
