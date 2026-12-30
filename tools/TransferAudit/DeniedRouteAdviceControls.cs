using System.Text.Json;
using System.Text.Json.Nodes;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    static void DeniedRouteAdviceControls(Action<bool,string> check,Func<J,Action<JsonNode>,J> edit)
    {
        void Test(bool pass,string what)=>check(pass,"move.denied-read."+what);
        J Make(object input)=>JsonSerializer.SerializeToElement(input);
        string Utc(int frame)=>DateTimeOffset.UnixEpoch.AddSeconds(frame).ToString("O");
        J View(int frame,int observation)=>Make(new{
            Meta=new{EmpireIndex=1,Turn=49,GameId="trial",LoadId="single",BridgeVersion="0.6.20",
                EmpireGuid=902,NumberOfMajorEmpires=4,WorldWidth=76,WorldHeight=43,IsAlive=true,
                SandboxFrame=frame,SeatObservationSequence=observation,CapturedAtUtc=Utc(frame)},
            UnavailableSections=Array.Empty<string>(),
            Military=new{VisibleForeignArmies=Array.Empty<object>(),OwnArmies=new[]{new{
                ArmyGuid=2190,OwnerEmpireIndex=1,TileIndex=2621,Column=37,Row=34,State="Idle",
                IsLocked=false,IsAutoExplore=false,IsRetreating=false,UnitsTotalCount=1,
                OwnCondition=new{IsLockedByBattle=false,OwnRosterVerified=true},Units=new[]{new{UnitGuid=7101}}}}},
            Map=new{HexTilesIncluded=true,ExploredHexTiles=new[]{
                new{TileIndex=2621,Column=37,Row=34,VisibleArmyGuid=2190,VisibilityState="LiveVisible"},
                new{TileIndex=2390,Column=34,Row=31,VisibleArmyGuid=0,VisibilityState="LiveVisible"}}}});
        var before=View(255,135);var after=View(256,136);
        const string command="move_army",args="""{"armyId":"2190","x":34,"y":31,"maxTurns":1}""";
        const string stop="Only you can choose a new destination or search horizon. No automatic retry.";
        const string old="ERROR [PlayerPathUnavailable] A complete player route could not be confirmed. No order sent. "+
            "You selected maxTurns=1. Own army 2190 at (37,34) on input F255. Both origin and destination (34,31) "+
            "are LiveVisible; path result was withheld (exact cause unconfirmed). Check range:2190:1 for visible waypoints. "+
            "The missing path status does not establish a blocker or travel time. "+stop;
        const string tip=" Optional read-only map_route(armyId=\"2190\",x=34,y=31,maxTurns=1) searches only current live sight. It cannot authorize a move.";
        const string text=old+tip;
        var order=Make(new{Turn=49,EmpireIndex=1,Round=15,SubPhaseIndex=1,ReceiptId="receipt",ToolCallId="only",
            ActionId="only",ActionType=command,Outcome="Rejected",OrderType="",OrderResponse="PlayerPathUnavailable",
            Succeeded=false,IsTimeout=false,Message=MissingRoute,PathResultStatus=(string?)null,PostOrderResponse=(string?)null,
            PostOrderResponseValue=(int?)null,ValidationFrame=(int?)null,ValidationStatus=(string?)null,
            ValidationReadings=(string?)null,EngineFailureFlags=(string?)null,FailureCode=(string?)null,
            Parameters=new{armyGuid="2190",tileIndex="2390",maxTurns="1"}});
        var primary=edit(order,n=>n["OutcomeKind"]=0);
        var empty=new{UnavailableSections=Array.Empty<string>()};
        J Tool(string s)=>Make(new{Turn=49,EmpireIndex=1,Round=15,ProviderCallSequence=96,ToolCallId="only",ToolName=command,
            ReceiptId="receipt",ArgumentsJson=args,OrderRows=1,VerifiedActions=0,PendingVerification=false,IsEndTurnGate=false,
            Succeeded=false,ErrorCode="PlayerPathUnavailable",Observation=new{Turn=49,EmpireIndex=1,GameId="trial",
                LoadId="single",InputFrame=255,ReturnedFrame=256,Input=empty,Returned=empty,ActionIds=new[]{"only"}},
            Delivery=new{Schema=1,BodyChars=s.Length,BodySha256=Digest(s),InputFrame=255,ReturnedFrame=256,
                InputObservation=135,ReturnedObservation=136,InputCapturedAtUtc=Utc(255),ReturnedCapturedAtUtc=Utc(256)}});
        var tool=Tool(text);
        bool Pass(J? t=null,J? row=null,J? ticket=null,J? a=null,J? b=null,string s=text)=>
            PlainMoveGuideText(t??tool,row??order,ticket??primary,a??before,b??after,s);
        Test(old.Length==450 && tip.Length==127 && old.EndsWith(stop,StringComparison.Ordinal) &&
            !text.EndsWith(stop,StringComparison.Ordinal) && !HasPlainMoveGuide(old) && HasPlainMoveGuide(text),"old-boundary");
        Test(Pass() && MoveEvidence(order,primary) && !Dispatched(order),"strict-positive");
        Test(Pass(edit(tool,n=>n["ArgumentsJson"]=args.Replace("\"maxTurns\":1","\"maxTurns\":4")),
            edit(order,n=>n["Parameters"]!["maxTurns"]="4"),s:text.Replace("maxTurns=1","maxTurns=4").Replace("2190:1","2190:4"))==false,
            "original-digest-required");
        string other=text.Replace("maxTurns=1","maxTurns=4").Replace("2190:1","2190:4");
        Test(Pass(edit(Tool(other),n=>n["ArgumentsJson"]=args.Replace("\"maxTurns\":1","\"maxTurns\":4")),
            edit(order,n=>n["Parameters"]!["maxTurns"]="4"),s:other),"other-horizon");
        int i=0;
        foreach(string bad in new[]{text+"!",tip+old,old+tip+tip,old+tip+" SUCCESS: applied",text.Replace("2190\"","2191\""),
            text.Replace(",x=34",",x=35"),text.Replace(",y=31",",y=21"),text.Replace(",maxTurns=1",",maxTurns=3"),
            text.Replace("map_route(","move_army("),text.Replace("No order sent.","Order sent."),text.Replace("F255","F256"),
            text.Replace("cannot authorize","authorizes"),text.Replace("live sight","all explored territory"),
            text.Replace("exact cause unconfirmed","an enemy blocks the route"),text+" PathResultStatus=Fail",
            text.Replace("Own army 2190","Own army 999"),text.Replace("range:2190:1","range:2190:2"),text[..^1]})
            Test(!Pass(Tool(bad),s:bad),"signed-text-"+(++i));
        foreach(var mutate in new Action<JsonNode>[] {
            n=>n["OrderRows"]=2,n=>n["VerifiedActions"]=1,n=>n["PendingVerification"]=true,n=>n["Succeeded"]=true,
            n=>n["ReceiptId"]="other",n=>n["ToolCallId"]="other",n=>n["ToolName"]="attack",
            n=>n["Observation"]!["ActionIds"]![0]="second",n=>n["Observation"]!["ReturnedFrame"]=255,
            n=>n["Observation"]!["EmpireIndex"]=2,n=>n["Delivery"]!["InputObservation"]=134,
            n=>n["Delivery"]!["InputCapturedAtUtc"]=Utc(254),n=>n["Delivery"]!["BodySha256"]=Digest("!"),
            n=>n["Delivery"]!["MovementAlert"]=new JsonObject(),n=>n["ArgumentsJson"]=args.Replace("\"2190\"","2190"),
            n=>n["ArgumentsJson"]=args.Replace("}",",\"x\":34}"),n=>n["ArgumentsJson"]=args.Replace("}",",\"forcedPenultimateTile\":14}")})
            Test(!Pass(edit(tool,mutate)),"binding-"+(++i));
        foreach(var mutate in new Action<JsonNode>[] {
            n=>n["Meta"]!["LoadId"]="other",n=>n["Meta"]!["Turn"]=50,n=>n["Meta"]!["EmpireIndex"]=0,
            n=>n["Meta"]!["WorldSeed"]=1,n=>n["Map"]!["ExploredHexTiles"]![1]!["VisibilityState"]="ExploredFogged",
            n=>n["Map"]!["ExploredHexTiles"]![1]!["VisibleArmyGuid"]=null,
            n=>n["Map"]!["ExploredHexTiles"]![1]!["VisibleArmyGuid"]=111,n=>n["Map"]!["ExploredHexTiles"]![0]!["VisibleArmyGuid"]=0,
            n=>n["Map"]!["ExploredHexTiles"]!.AsArray().Add(n["Map"]!["ExploredHexTiles"]![1]!.DeepClone()),
            n=>n["Military"]!["OwnArmies"]![0]!["OwnCondition"]!["OwnRosterVerified"]=false,
            n=>n["Military"]!["OwnArmies"]![0]!["IsRetreating"]=true,n=>n["Military"]!["OwnArmies"]![0]!["IsLocked"]=true,
            n=>n["Military"]!["OwnArmies"]![0]!["OwnCondition"]!["IsLockedByBattle"]=true,
            n=>n["Military"]!["OwnArmies"]![0]!["ViewerBattleSlot"]=0,n=>n["Military"]!["OwnArmies"]![0]!["IsAutoExplore"]=true,
            n=>n["Military"]!["OwnArmies"]![0]!["GoToDestinationTileIndex"]=2390,n=>n["Military"]!["OwnArmies"]![0]!["UnitsTotalCount"]=2})
            Test(!Pass(a:edit(before,mutate)),"own-snapshot-"+(++i));
        Test(!Pass(b:edit(after,n=>n["Meta"]!["GameId"]="else")) && !Pass(b:before) &&
            !Pass(row:edit(order,n=>n["Parameters"]!["tileIndex"]="2391")) &&
            !Pass(ticket:edit(primary,n=>n["SubmittedTargetTile"]=2390)) &&
            !Pass(ticket:edit(primary,n=>n["PathResultStatus"]="Fail")) &&
            !Pass(ticket:edit(primary,n=>n["OrderType"]="OrderGoTo")),"other-evidence");

        J Call(int seq,int r)=>Make(new{CallSequence=seq,Turn=49,EmpireIndex=1,Round=r,SubPhaseIndex=1,
            PhaseKind="Interactive",CallIndexWithinTurn=r,RequestedModel="fixture",ServedModel="fixture",WireMatches=true,
            StreamRequested=false,SseChunkCount=0,Succeeded=true,ParseSucceeded=true,HttpStatusCode=200});
        var sender=Call(96,15);var receiver=Call(97,16);var second=Make(new{ToolCallId="two",ToolName="map_hex",ArgumentsJson="{}"});
        J[] batch=[tool,second],stream=[sender,receiver];
        object Echo(J item)=>new{id=item.S("ToolCallId"),type="function",function=new{name=item.S("ToolName"),arguments=item.S("ArgumentsJson")}};
        var message=Make(new{messages=new object[]{new{role="assistant",tool_calls=batch.Select(Echo).ToArray()},
            new{role="tool",tool_call_id="only",content=text},new{role="tool",tool_call_id="two",content="ok"}}});
        foreach(int mask in new[]{0,1,2,3}){
            var audit=new Trial(new TransitControl([order],batch));
            audit.transitEchoes[tool]=TransitRecipient(sender,receiver,tool,stream,2,text)!;
            audit.RecordDeniedGuide(tool,sender,receiver,stream,message,batch,text);
            Test(audit.DeferDeniedGuide(tool,order,primary,before,after,text) &&
                !audit.DeferDeniedGuide(tool,order,primary,before,after,text) && audit.checks.Count==0,"defer-"+mask);
            if((mask&1)!=0)audit.transitProviders.Add(96);if((mask&2)!=0)audit.transitProviders.Add(97);
            audit.CompleteDeniedGuides();audit.CompleteDeniedGuides();
            Test(mask==3?audit.checks.Count==3 && audit.checks.All(c=>c.Stage=="MoveDeniedFeedback" && c.Status=="Match") &&
                audit.checks.Select(c=>c.Key).SequenceEqual(new[]{"NoPost","Input","Live"}):
                audit.checks is [{Status:"Unbound",Key:"NoPost"}],"provider-"+mask);
        }
        foreach(var bad in new[]{edit(receiver,n=>n["ParseSucceeded"]=false),edit(receiver,n=>n["Round"]=17),
            edit(receiver,n=>n["EmpireIndex"]=2),edit(receiver,n=>n["SubPhaseIndex"]=2),edit(receiver,n=>n["CallIndexWithinTurn"]=17),
            edit(receiver,n=>n["ServedModel"]="wrong")})
            Test(ArmyAdviceReceiver(sender,bad,[sender,bad],message,batch,tool,text)==0,"next-"+(++i));
        Test(ArmyAdviceReceiver(sender,receiver,[sender],message,batch,tool,text)==0 &&
             ArmyAdviceReceiver(sender,receiver,stream,edit(message,n=>n["messages"]![1]!["content"]=text+"!"),batch,tool,text)==0 &&
             ArmyAdviceReceiver(sender,receiver,stream,edit(message,n=>n["messages"]![2]!["tool_call_id"]="only"),batch,tool,text)==0 &&
             ArmyAdviceReceiver(sender,receiver,stream,message,[second,tool],tool,text)==0,"no-or-corrupt-echo");
    }
}
