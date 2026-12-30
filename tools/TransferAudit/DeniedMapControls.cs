using System.Text.Json;
using System.Text.Json.Nodes;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    static void DeniedMapControls(Action<bool,string> check,Func<J,Action<JsonNode>,J> edit)
    {
        void C(bool b,string code)=>check(b,"denied.map."+code);
        J D(object x)=>JsonSerializer.SerializeToElement(x);
        string At(int f)=>DateTimeOffset.UnixEpoch.AddSeconds(f).ToString("O");
        const string receipt="abcabcabcabcabcabcabcabcabcabcab",move="move_army",refused="PlayerPathUnavailable";
        const string argument="""{"armyId":"1267","x":27,"y":21,"maxTurns":2}""";
        const string primaryLine="A complete player route could not be confirmed. No order sent.";
        const string start="ERROR [PlayerPathUnavailable] "+primaryLine+
            " You selected maxTurns=2. Own army 1267 at (28,23) on input F337."+
            " Both origin and destination (27,21) are LiveVisible; path result was withheld (exact cause unconfirmed).";
        const string info=" Current map observations: [Destination] ";
        const string border="Destination territory E0 ViewerAccess.CanCrossTerritory=False"+
            " (diplomatic border state only; own IsTrespassing/CanTrespass flags and EmpireDetectionBits apply for Expansionist trespass)";
        const string own="; [Actor] own trespass flags: IsTrespassing=False, CanTrespass=True, TrespassingDemilitarized=False";
        const string origin="; [Origin context] Origin territory E1 ViewerAccess.CanCrossTerritory=True.";
        const string advice=" Check range:1267:2 for visible waypoints. The missing path status does not establish a blocker or travel time."+
            " Only you can choose a new destination or search horizon. No automatic retry.";
        const string selector=" Optional read-only map_route(armyId=\"1267\",x=27,y=21,maxTurns=2) searches only current live sight. It cannot authorize a move.";
        const string extra=" maxTurns sets the search horizon. Border flags alone do not explain this result."+
            " Read-only movement check for this turn: view_panel(tab=\"military\", targetId=\"range:1267:1\"). Visible stops alone cannot confirm a route or attack.";
        const string basic=start+info+border+own+origin+advice+selector;
        const string district="visible district: Extension_Demo; district wall/fortification state not exposed here";
        const string older=" (ordinary movement may reject walled or main-borough tiles; check attack or battle_preview if hostile)";
        const string recent=". A district alone does not confirm a combat target. battle_preview is read-only. attack requests combat";
        const string city="; Destination ViewerAccess.CanCrossCity=False";
        string DistrictText(string note)=>start+info+district+note+"; "+border+city+own+origin+advice+selector;
        string Tick(int r)=>$"\n\n[T39 E2 turn response {r}/80] {81-r} response(s) left including this one.";
        object Relation(int e)=>new{OtherEmpireIndex=e,ViewerAccess=new{ViewerEmpireIndex=2,PartnerEmpireIndex=e,CanCrossTerritory=e==1,CanCrossCity=false}};
        object Cell(int index,int land,int marker)=>new{TileIndex=index,Column=index%76,Row=index/76,TerritoryIndex=land,
            VisibleArmyGuid=marker,VisibilityState="LiveVisible",DistrictName="",IsWater=false,
            NodeFlags="CanGoThrough, Stoppable, MovingOnRiver",Neighbors=new[]{new{TileIndex=index+1}}};
        object Army(int id,int tile,int member)=>new{ArmyGuid=id,OwnerEmpireIndex=2,TileIndex=tile,Column=tile%76,Row=tile/76,
            TerritoryIndex=7,State="Idle",IsLocked=false,IsRetreating=false,IsAutoExplore=false,IsTrespassing=false,
            CanMoveOnWater=true,SpawnType="Land",ViewerBattleSlot=(int?)null,GoToDestinationTileIndex=(int?)null,GoToDestinationTurn=(int?)null,
            OwnCondition=new{IsLockedByBattle=false,OwnRosterVerified=true,HasGoToAction=false,CanFurtherGoToAction=false,
                CanTrespass=true,TrespassingDemilitarized=false},UnitsTotalCount=1,Units=new[]{new{UnitGuid=member,MovementRatio=1}}};
        J View(int f,int o)=>D(new{Meta=new{EmpireIndex=2,Turn=39,GameId="g",LoadId="l",BridgeVersion="0.6.20",
                EmpireGuid=700,NumberOfMajorEmpires=4,WorldWidth=76,WorldHeight=43,WorldWrap=true,IsAlive=true,IsReady=false,
                SandboxFrame=f,SeatObservationSequence=o,CapturedAtUtc=At(f)},
            UnavailableSections=Array.Empty<string>(),Settlements=Array.Empty<object>(),
            Military=new{OwnArmies=new[]{Army(1267,1776,77),Army(9988,1781,88)},ActiveBattles=Array.Empty<object>(),VisibleForeignArmies=Array.Empty<object>()},
            Map=new{HexTilesIncluded=true,ExploredHexTiles=new[]{Cell(1776,7,1267),Cell(1623,8,0),Cell(1781,7,9988)},
                ExploredTerritories=new[]{new{TerritoryIndex=7,OwnerEmpireIndex=1},new{TerritoryIndex=8,OwnerEmpireIndex=0}}},
            Diplomacy=new{MajorRelations=new[]{Relation(0),Relation(1)}}});
        var a=View(337,44);var z=View(339,45);
        var row=D(new{Turn=39,EmpireIndex=2,Round=6,SubPhase=6,SubPhaseIndex=1,PhaseKind="Interactive",
            ReceiptId=receipt,ToolCallId="stop",ActionId="stop",ActionType=move,Outcome="Rejected",OrderType="",OrderResponse=refused,
            Succeeded=false,IsTimeout=false,Message=primaryLine,PathResultStatus=(string?)null,PostOrderResponse=(string?)null,
            PostOrderResponseValue=(int?)null,ValidationFrame=(int?)null,ValidationStatus=(string?)null,
            ValidationReadings=(string?)null,EngineFailureFlags=(string?)null,FailureCode=(string?)null,
            Parameters=new{armyGuid="1267",tileIndex="1623",maxTurns="2"}});
        var primary=edit(row,n=>n["OutcomeKind"]=0);
        var observation=new{UnavailableSections=Array.Empty<string>(),Selections=new[]{new{ActionId="stop",Armies=new[]{
            new{ArmyGuid=1267,TileIndex=1776,State="Idle",IsLocked=false,GoToDestinationTileIndex=(int?)null,GoToDestinationTurn=(int?)null,Members=new[]{77}}}}}};
        J Tool(string text)=>D(new{Turn=39,EmpireIndex=2,Round=6,ProviderCallSequence=32,ToolCallId="stop",ToolName=move,
            ReceiptId=receipt,ArgumentsJson=argument,OrderRows=1,VerifiedActions=0,PendingVerification=false,IsEndTurnGate=false,
            Succeeded=false,ErrorCode=refused,Observation=new{Turn=39,EmpireIndex=2,GameId="g",LoadId="l",
                InputFrame=337,ReturnedFrame=339,Input=observation,Returned=observation,ActionIds=new[]{"stop"}},
            Delivery=new{Schema=1,MovePairVersion=1,BodyChars=text.Length,BodySha256=Digest(text),InputFrame=337,ReturnedFrame=339,
                InputObservation=44,ReturnedObservation=45,InputCapturedAtUtc=At(337),ReturnedCapturedAtUtc=At(339)}});
        var tool=Tool(basic);
        bool Match(string text=basic,J? input=null,J? final=null,J? issue=null,J? order=null,J? ticket=null)=>
            PlainMoveGuideText(issue??Tool(text),order??row,ticket??primary,input??a,final??z,text);
        JsonNode CellAt(JsonNode j,int i=1)=>j["Map"]!["ExploredHexTiles"]![i]!;
        JsonNode Own(JsonNode j)=>j["Military"]!["OwnArmies"]![0]!;
        JsonNode Access(JsonNode j)=>j["Diplomacy"]!["MajorRelations"]![0]!["ViewerAccess"]!;
        C(Match() && Match(basic+extra) && !Dispatched(row),"both-versions");
        var one=basic.Replace("maxTurns=2","maxTurns=1").Replace("range:1267:2","range:1267:1");
        C(Match(one,issue:edit(Tool(one),n=>n["ArgumentsJson"]=argument.Replace("Turns\":2","Turns\":1")),
            order:edit(row,n=>n["Parameters"]!["maxTurns"]="1")),"one-turn");
        var urban=edit(a,n=>CellAt(n)["DistrictName"]="Extension_Demo");
        C(Match(DistrictText(older),urban) && Match(DistrictText(recent)+extra,urban),"district-pairs");
        var ownDistrict=edit(urban,n=>n["Settlements"]=JsonSerializer.SerializeToNode(new[]{new{Districts=new[]{new{
            TileIndex=1623,Column=27,Row=21,DefinitionName="Extension_Demo",IsFortified=false}}}}));
        var known=start+info+"visible district: Extension_Demo; native IsFortified=False; "+border+city+own+origin+advice+selector;
        C(Match(known,ownDistrict) && !Match(known.Replace("IsFortified=False","IsFortified=True"),ownDistrict) &&
            !Match(known,urban) && !Match(DistrictText(older),ownDistrict),"district-observation");
        C(!Match(DistrictText(older)+extra,urban) && !Match(DistrictText(recent),urban) && !Match(basic,urban),"no-mixed-renderers");
        string zone=start+info+"destination (27,21) is inside a visible active battle arena"+
            " (interior arena tile of battleId=2121, not a listed reinforcement edge); Destination territory E0 ViewerAccess.CanCrossTerritory=True"+
            own+origin+advice+selector;
        var inArena=edit(a,n=>{
            Access(n)["CanCrossTerritory"]=true;
            n["Military"]!["ActiveBattles"]=JsonSerializer.SerializeToNode(new[]{new{BattleGuid=2121,IsFinished=false,BattleState="Deployment",
                ViewerTurn=new{EmpireIndex=2,BattleState="Deployment",VisibleArenaTiles=new[]{1623},VisibleReinforcementEdges=new[]{100}}}});
        });
        C(zone.Length==985 && Match(zone,inArena) && !Match(zone) && !Match(zone.Replace("2121","2122"),inArena),"same-length-is-insufficient");
        C(!Match(zone,edit(inArena,n=>n["Military"]!["ActiveBattles"]![0]!["ViewerTurn"]!["EmpireIndex"]=3)) &&
            !Match(zone,edit(inArena,n=>n["Military"]!["ActiveBattles"]![0]!["ViewerTurn"]!["VisibleReinforcementEdges"]![0]=1623)),"arena-block");
        J Index(int seq,string stage,int frame,int seat=2)=>D(new{Turn=39,Seat=seat,Seq=seq,ToolName=move,
            ActionType=move,ActionId="stop",SandboxFrame=frame,Stage=stage,Sha256=Digest(stage).ToLowerInvariant()});
        var pre=Index(14,"pre_action",337);var post=Index(16,"post_reject",339);
        var sibling=Index(15,"pre_action",337,1);
        C(DeniedMapIndex([pre,sibling,post],pre,post,row) &&
            !DeniedMapIndex([pre,Index(15,"pre_action",337),post],pre,post,row) &&
            !DeniedMapIndex([pre,pre,post],pre,post,row),"global-seq");
        var copied=edit(post,n=>n["Sha256"]=pre.S("Sha256").ToUpperInvariant());
        C(!DeniedMapIndex([pre,copied],pre,copied,row) && !DeniedMapIndex([pre,post],post,pre,row),"duplicate-view");
        int k=0;
        foreach(var altered in new[]{basic+"!",basic[..^1],basic.Replace("[Actor] ",""),basic.Replace("No order sent.","Order posted."),
            basic.Replace("CanTrespass=True","CanTrespass=False"),basic.Replace("E0 Viewer","E1 Viewer"),
            basic.Replace("F337","F339"),basic.Replace("1267","9988"),basic.Replace("28,23","29,23"),basic.Replace("27,21","27,22"),
            basic.Replace("x=27","x=26"),basic.Replace("=2) searches","=1) searches"),basic.Replace("range:1267:2","range:1267:1"),
            start+advice+selector,start+info+own+border+origin+advice+selector,basic.Replace(selector,""),
            basic+extra[..^1],basic+extra+extra,basic+extra.Replace("range:1267:1","range:1267:2"),basic+" SUCCESS: moved"})
            C(!Match(altered),"resigned-text-"+ ++k);
        foreach(var mutate in new Action<JsonNode>[]{
            n=>n["OrderRows"]=2,n=>n["VerifiedActions"]=1,n=>n["ReceiptId"]="wrong",n=>n["ToolCallId"]="other",
            n=>n["Succeeded"]=true,n=>n["ErrorCode"]="Invalid",n=>n["Round"]=7,n=>n["Turn"]=40,n=>n["EmpireIndex"]=1,
            n=>n["ArgumentsJson"]=argument.Replace("}",",\"acceptHostileAtDestination\":false}"),
            n=>n["ArgumentsJson"]=argument.Replace("}",",\"forcedPenultimateTile\":1}"),
            n=>n["ArgumentsJson"]=argument.Replace("}",",\"x\":27}"),n=>n["ArgumentsJson"]=argument.Replace("1267","9988"),
            n=>n["Observation"]!["Input"]!["Selections"]![0]!["ActionId"]="other",
            n=>n["Observation"]!["Returned"]!["Selections"]![0]!["Armies"]![0]!["Members"]![0]=91,
            n=>n["Delivery"]!["BodyChars"]=1,n=>n["Delivery"]!["BodySha256"]=Digest("!"),
            n=>n["Delivery"]!["ReturnedObservation"]=44,n=>n["Delivery"]!["InputCapturedAtUtc"]=At(338),
            n=>n["Delivery"]!["MovePairVersion"]=0,n=>n["Delivery"]!["March"]=new JsonObject()})
            C(!Match(issue:edit(tool,mutate)),"tool-"+ ++k);
        foreach(var mutate in new Action<JsonNode>[]{
            n=>n["ActionId"]="other",n=>n["OrderType"]="OrderGoTo",n=>n["PostOrderResponseValue"]=0,
            n=>n["PostOrderResponse"]="Valid",n=>n["OrderResponse"]="Invalid",n=>n["Succeeded"]=true,
            n=>n["PathResultStatus"]="Fail",n=>n["ValidationFrame"]=337,n=>n["IsTimeout"]=true,
            n=>n["Message"]="No order",n=>n["FailureCode"]="Other",n=>n["VerificationMessage"]="posted",
            n=>n.AsObject().Remove("PostOrderResponse")})
            C(!Match(order:edit(row,mutate)) && !Match(ticket:edit(primary,mutate)),"no-post-"+ ++k);
        C(!Match(order:edit(row,n=>n["Outcome"]="Applied")) && !Match(ticket:edit(primary,n=>n["OutcomeKind"]=1)) &&
            !Match(order:edit(row,n=>n["Parameters"]!["tileIndex"]="1624")) &&
            !Match(order:edit(row,n=>n["Parameters"]!["forcedPenultimateTile"]="1624")),"wrong-selection");
        foreach(var mutate in new Action<JsonNode>[]{
            n=>n["Meta"]!["LoadId"]="L",n=>n["Meta"]!["WorldWrap"]=false,n=>n["Meta"]!["GameId"]="other",
            n=>n["Meta"]!["Turn"]=40,n=>n["Meta"]!["SeatObservationSequence"]=99,
            n=>Own(n)["TileIndex"]=1623,n=>Own(n)["Units"]![0]!["UnitGuid"]=89,n=>Own(n)["OwnerEmpireIndex"]=0,
            n=>Own(n)["IsLocked"]=true,n=>Own(n)["IsRetreating"]=true,n=>Own(n)["Units"]![0]!["MovementRatio"]=0,
            n=>Own(n)["OwnCondition"]!["HasGoToAction"]=true,n=>Own(n)["OwnCondition"]!["CanFurtherGoToAction"]=null})
            C(!Match(input:edit(a,mutate)) && !Match(final:edit(z,mutate)),"endpoints-"+ ++k);
        foreach(var mutate in new Action<JsonNode>[]{
            n=>CellAt(n)["VisibilityState"]="ExploredFogged",n=>CellAt(n,0)["VisibleArmyGuid"]=0,n=>CellAt(n)["VisibleArmyGuid"]=22,
            n=>CellAt(n)["NodeFlags"]="ClimbWall",n=>CellAt(n,0)["Neighbors"]![0]!["TileIndex"]=1623,
            n=>Access(n)["PartnerEmpireIndex"]=1,n=>Access(n)["CanCrossTerritory"]=true,n=>Access(n)["ViewerEmpireIndex"]=1,
            n=>n["Diplomacy"]!["MajorRelations"]!.AsArray().Add(n["Diplomacy"]!["MajorRelations"]![0]!.DeepClone()),
            n=>n["Map"]!["ExploredTerritories"]!.AsArray().Add(n["Map"]!["ExploredTerritories"]![1]!.DeepClone()),
            n=>n["Military"]!["VisibleForeignArmies"]!.AsArray().Add(new JsonObject{["TileIndex"]=1623}),
            n=>Own(n)["OwnCondition"]!.AsObject().Remove("CanTrespass")})
            C(!Match(input:edit(a,mutate)) && !Match(basic+extra,edit(a,mutate)),"visible-"+ ++k);
        C(!Match(basic+extra,edit(a,n=>n["Meta"]!["IsReady"]=true)) &&
            !Match(basic+extra,issue:tool) && !Match(basic,issue:Tool(basic+extra)),"variant-digest");

        // Mimic the receipt pipeline without files. The sibling is an independent
        // positive move-shaped record. It cannot provide this tool's ticket or text.
        bool Released(string mode,J? budget=null,J? envelope=null,string? suffix=null,bool plain=false,
            bool dispatch=false,Action<JsonNode>? changeTool=null,Action<JsonNode>? changeInput=null,
            Action<JsonNode>? changeReturn=null,bool expectMismatch=false){
            var other=D(new{Turn=39,EmpireIndex=2,Round=6,ProviderCallSequence=32,ToolCallId="go",ToolName=move,
                ArgumentsJson=argument.Replace("1267","9988"),OrderRows=1,Succeeded=true,VerifiedActions=1,
                ReceiptId="eeeeeeeeeeeeeeeeeeeeeeeeeeeeeeee"});
            bool last=plain ? mode is not ("nonterminal" or "peer-clock" or "crossed-slot") : mode is "tick" or "wrong-clock" or "new" or "sole" or "buried" or "older-block";
            string body=plain?start+advice+selector:mode=="new"?basic+extra:basic;
            J ClearAccess(J v)=>edit(v,n=>n["Diplomacy"]!["MajorRelations"]=new JsonArray());
            J sourceView=plain && mode!="erased"?ClearAccess(a):a;
            J returnedView=plain?ClearAccess(z):z;
            J selected=Tool(body);
            if(changeTool!=null)selected=edit(selected,changeTool);
            if(changeInput!=null)sourceView=edit(sourceView,changeInput);
            if(changeReturn!=null)returnedView=edit(returnedView,changeReturn);
            J[] batch=last ? [other,selected] : [selected,other];
            if(mode=="sole")batch=[selected];
            string[] digests=batch.Select(x=>ToolDigest(x.S("ToolCallId"),move,x.S("ArgumentsJson"))).ToArray();
            if(mode is "reorder" or "crossed-slot")Array.Reverse(digests);
            J Call(int n,int r)=>D(new{Turn=39,EmpireIndex=2,Round=r,SubPhaseIndex=1,SubPhase=1,PhaseKind="Interactive",
                CallIndexWithinTurn=r,CallSequence=n,RequestedModel="fixture",ServedModel="fixture",
                WireMatches=true,StreamRequested=false,SseChunkCount=0,Succeeded=true,ParseSucceeded=true,HttpStatusCode=200,
                FinishReason="tool_calls",PromptTokens=6,CompletionTokens=2,ReturnedToolDigests=digests});
            var left=Call(32,6);var right=Call(35,mode=="skipped"?8:7);
            if(budget is {} source){
                left=edit(left,n=>{
                    foreach(var field in source.EnumerateObject())n[field.Name]=JsonNode.Parse(field.Value.GetRawText());
                });
                right=edit(right,n=>{
                    n["RequestedModel"]=source.S("RequestedModel");
                    n["ServedModel"]=source.S("ServedModel");
                });
            }
            if(mode=="wrong-seat")right=edit(right,n=>n["EmpireIndex"]=1);
            J[] stream=mode=="gap" ? [left,Call(33,9),right] : [left,right];
            object Echo(J x)=>new{id=x.S("ToolCallId"),type="function",function=new{name=move,arguments=x.S("ArgumentsJson")}};
            string clock=mode switch{"tick" or "nonterminal"=>Tick(7),"wrong-clock"=>Tick(8),"tamper"=>" edited",_=>""};
            if(suffix!=null && mode!="peer-clock")clock=suffix;
            string peer="SUCCESS: another army"+(mode=="peer-clock"?suffix:"");
            var replies=new List<object>{new{role="assistant",tool_calls=batch.Select(Echo).ToArray()}};
            foreach(var x in batch)replies.Add(new{role="tool",tool_call_id=x.S("ToolCallId"),
                content=(x.Equals(selected)^(mode=="swap"))?body+clock:peer});
            if(mode=="buried")replies.Add(new{role="user",content="other"});
            if(mode=="older-block"){
                replies.Add(new{role="assistant",tool_calls=new[]{new{id="later",type="function",function=new{name=move,arguments=argument}}}});
                replies.Add(new{role="tool",tool_call_id="later",content="other"+Tick(7)});
            }
            var next=D(new{messages=replies});var prev=envelope??D(new{messages=new[]{new{role="tool",content="ok"+Tick(6)}}});
            if(mode=="bad-echo")next=edit(next,n=>n["messages"]![0]!["tool_calls"]![1]!["function"]!["arguments"]="other");
            var tr=new Trial(new TransitControl(mode=="twice" ? [row,row] : [row],batch),stream,true);
            if(TransitRecipient(left,right,selected,stream,batch.Length,body) is not {} pair)return false;
            tr.transitEchoes.Add(selected,pair);
            tr.RecordDeniedGuide(selected,left,right,stream,next,batch,body,prev);
            bool staged=dispatch
                ? tr.DispatchPlainGuide([pre,sibling,post],pre,post,selected,row,primary,sourceView,returnedView,body)
                : tr.StageDeniedMap(selected,row,primary,sourceView,returnedView,body,clockedPlain:plain);
            if(!staged)return false;
            void Wire()=>tr.NoteTransitRelease(left,right,prev,next,stream,batch,new(){move},[]);
            Wire();if(mode=="repeat")Wire();
            foreach(int n in new[]{32,35}){
                tr.transitProviders.Add(n);
                tr.mixedChecks.Add(new(n,2,"Fixture",true,true,true,true,mode!=(n==32?"source":"receiver")));
            }
            tr.CompleteDeniedGuides();tr.CompleteDeniedGuides();
            if(expectMismatch)return tr.checks is [{Stage:"MoveDeniedFeedback",Key:"NoPost",Status:"Mismatch"}] &&
                tr.directTargets.Count==0 && !tr.routeReleases.ContainsKey(selected);
            return tr.checks.Count==3 && tr.checks.All(c=>c.Stage=="MoveDeniedFeedback" && c.Status=="Match") &&
                tr.checks.Select(c=>c.Key).SequenceEqual(new[]{"NoPost","Input","Live"}) && tr.directTargets.Count==0 &&
                !tr.routeReleases.ContainsKey(selected);
        }
        foreach(string mode in new[]{"bare","tick","new"})C(Released(mode),"release-"+mode);
        const string reminder=" The previous request used at least 70% of the local input estimate limit. Earlier reasoning and tool history count toward this limit. Prioritize outstanding decisions, keep follow-ups focused, and use end_turn when ready. A long session can pause before you use every response.";
        var message=D(new{messages=new[]{new{role="tool",content="fixture "+Tick(6)}}});
        int bytes=System.Text.Encoding.UTF8.GetByteCount(message.GetRawText()),estimate=(bytes*2+4)/5;
        J SourceCall(int cap)=>D(new{
            RequestedModel="deepseek-v4.1-flash-1214",ServedModel="deepseek-v4.1-flash-1214",
            RequestSha256=Digest(message.GetRawText()).ToLowerInvariant(),PromptTokens=6,MaxOutputTokens=120,
            BudgetCheck=new{ContextWindow=cap+120,OutputReserve=120,InputLimit=cap,Enforced=true,ActualInput=6,
                PreflightViolation=(string?)null,PostflightViolation=(string?)null,WireCompaction=(string?)null,
                CandidateUtf8Bytes=bytes,EstimatedInputTokens=estimate}});
        string notice=Tick(7)+reminder;
        int boundary=estimate*10/7;
        var sender=SourceCall(boundary);
        bool Clock(J from,string tail)=>DeniedClockBody(from,message,tail) is {} clock &&
            TextRetirementClock(message.List("messages").Last(),clock,39,2,6,339,"","",false);
        C(Clock(sender,notice) && Clock(SourceCall(boundary+1),Tick(7)),"budget-threshold");
        C(!Clock(sender,Tick(7)) && !Clock(SourceCall(boundary+1),notice),"budget-missing-or-unearned");
        C(!Clock(sender,notice+" ") && !Clock(sender,notice+reminder) && !Clock(sender,Tick(8)+reminder) &&
            !Clock(sender,notice.Replace("70%","71%")),"budget-tail-edits");
        C(!Clock(SourceCall(estimate-1),notice) && !Clock(D(new{}),notice),"budget-overflow-and-missing");
        C(!Clock(edit(sender,n=>n["RequestSha256"]=Digest("other")),notice) &&
            !Clock(edit(sender,n=>n["ServedModel"]="other"),notice),"budget-origin");
        C(!Clock(edit(sender,n=>n["BudgetCheck"]!["CandidateUtf8Bytes"]=bytes+1),notice) &&
            !Clock(edit(sender,n=>n["BudgetCheck"]!["EstimatedInputTokens"]=estimate+1),notice),"budget-size");
        C(!Clock(edit(sender,n=>n["BudgetCheck"]!["ActualInput"]=9),notice) &&
            !Clock(edit(sender,n=>n["BudgetCheck"]!["EstimatedInputTokens"]=estimate.ToString()),notice),"budget-types");
        C(!Clock(edit(sender,n=>n["BudgetCheck"]!["Enforced"]=false),notice) &&
            !Clock(edit(sender,n=>n["BudgetCheck"]!["PreflightViolation"]="pre"),notice) &&
            !Clock(edit(sender,n=>n["BudgetCheck"]!["PostflightViolation"]="post"),notice) &&
            !Clock(edit(sender,n=>n["BudgetCheck"]!["WireCompaction"]="later"),notice),"budget-guard");
        // These are signed denials in the last slot, with a verifiable clock.
        // A naked body uses the original receiver path and cannot pass here.
        C(Released("tick",plain:true),"plain-clock-batch");
        C(Released("sole",plain:true,suffix:Tick(7)),"plain-clock-only");
        C(Released("sole",sender,message,notice,plain:true),"plain-earned-advisory");
        C(!Released("sole",sender,message,Tick(7),plain:true),"plain-stripped-advisory");
        C(!Released("sole",SourceCall(boundary+1),message,notice,plain:true),"plain-unearned-advisory");
        C(!Released("sole",sender,message,notice+" ",plain:true),"plain-extra-tail");
        foreach(string mode in new[]{"bare","wrong-clock","nonterminal","buried","older-block","twice","bad-echo",
            "gap","skipped","swap","source","receiver","repeat","erased","wrong-seat","reorder"})
            C(!Released(mode,plain:true,suffix:mode=="bare"?null:mode=="wrong-clock"?Tick(8):Tick(7)),"plain-reject-"+mode);
        C(Released("sole",sender,message,notice),"sole-advisory");
        C(Released("sole",SourceCall(boundary+1),message,Tick(7)),"sole-clock");
        C(Released("peer-clock",sender,message,notice),"nonterminal-sibling-advisory");
        C(!Released("sole",sender,message,""),"stripped-whole-tail");
        C(!Released("sole",sender,message,Tick(7)),"stripped-advisory");
        C(!Released("sole",SourceCall(boundary+1),message,notice),"unearned-advisory");
        C(!Released("nonterminal",sender,message,notice),"budget-first-slot");
        C(!Released("buried",sender,message,notice),"not-tail-user");
        C(!Released("older-block",sender,message,notice),"not-tail-another-batch");
        var prev9=D(new{messages=new[]{new{role="tool",content="fixture "+Tick(9)}}});
        var wide=edit(sender,n=>n["RequestSha256"]=Digest(prev9.GetRawText()));
        string full=Tick(10)+reminder;
        C(full.Length==348 && DeniedClockBody(wide,prev9,full) is {} tick9 &&
            TextRetirementClock(prev9.List("messages").Last(),tick9,39,2,9,339,"","",false),"wide-clock-budget");
        foreach(string mode in new[]{"gap","skipped","wrong-seat","wrong-clock","nonterminal","tamper","swap","twice",
            "bad-echo","repeat","source","receiver","reorder"})C(!Released(mode),"blocked-"+mode);

        // Go through the same legacy-or-clocked decision as CheckDeclinedMove. Calling
        // StageDeniedMap alone would miss a bare last slot taken by the historical path.
        bool Route(string mode,J? from,J? sent,string? tail,Action<JsonNode>? changeTool=null,
            Action<JsonNode>? changeInput=null,Action<JsonNode>? changeReturn=null,bool mismatch=false)=>
            Released(mode,from,sent,tail,plain:true,dispatch:true,changeTool:changeTool,changeInput:changeInput,
                changeReturn:changeReturn,expectMismatch:mismatch);
        C(Route("sole",sender,message,notice) && Route("tick",sender,message,notice) &&
            Route("sole",SourceCall(boundary+1),message,Tick(7)),"dispatch-clock");
        C(Route("sole",sender,message,"",mismatch:true) && Route("tick",sender,message,"",mismatch:true) &&
            Route("sole",sender,message,Tick(7),mismatch:true),"dispatch-no-advisory-bypass");
        C(Route("sole",SourceCall(boundary+1),message,"") &&
            Route("peer-clock",sender,message,notice),"dispatch-bare-allowed");
        C(Route("sole",null,null,"",n=>{
            n["Delivery"]!.AsObject().Remove("MovePairVersion");
            foreach(var side in new[]{"Input","Returned"})n["Observation"]![side]!.AsObject().Remove("Selections");
        }),"dispatch-legacy-bare");
        C(!Route("sole",sender,message,notice+" ") && !Route("sole",sender,message,Tick(8)+reminder) &&
            !Route("nonterminal",sender,message,notice) && !Route("sole",sender,prev9,"") &&
            !Route("sole",edit(sender,n=>n.AsObject().Remove("BudgetCheck")),message,Tick(7)) &&
            !Route("crossed-slot",sender,message,"") &&
            !Route("sole",edit(sender,n=>n.AsObject().Remove("BudgetCheck")),message,"") &&
            !Route("sole",edit(sender,n=>n["BudgetCheck"]!["EstimatedInputTokens"]=1),message,""),
            "dispatch-bad-tail-or-proof");
        foreach(string mode in new[]{"gap","skipped","swap","repeat","wrong-seat","source","receiver","reorder","bad-echo","buried"})
            C(!Route(mode,sender,message,notice),"dispatch-window-"+mode);

        JsonNode Selected(JsonNode n,string side)=>n["Observation"]![side]!["Selections"]![0]!;
        JsonNode Members(JsonNode n,string side)=>Selected(n,side)["Armies"]![0]!["Members"]!;
        foreach(string side in new[]{"Input","Returned"}){
            foreach(var change in new Action<JsonNode>[]{
                n=>n["Observation"]![side]!.AsObject().Remove("Selections"),
                n=>Selected(n,side)["ActionId"]="other",
                n=>Selected(n,side)["Armies"]![0]!["ArmyGuid"]=9988,
                n=>Selected(n,side)["Armies"]![0]!["TileIndex"]=1781,
                n=>Members(n,side)[0]=88,n=>Members(n,side)[0]="77",n=>Members(n,side).AsArray().Add(77)})
                C(!Route("sole",sender,message,notice,change),"dispatch-selection-"+side+"-"+ ++k);
        }
        C(!Route("sole",sender,message,notice,n=>Members(n,"Returned")[0]=91,
            changeReturn:n=>Own(n)["Units"]![0]!["UnitGuid"]=91),"dispatch-replaced-member");
        void PairUnits(JsonNode n,bool reverse){
            Own(n)["UnitsTotalCount"]=2;
            Own(n)["Units"]=JsonSerializer.SerializeToNode(new[]{
                new{UnitGuid=reverse?91:77,MovementRatio=1},new{UnitGuid=reverse?77:91,MovementRatio=1}});
        }
        C(Route("sole",sender,message,notice,n=>{
            Members(n,"Input").AsArray().Add(91);
            Members(n,"Returned").AsArray().Insert(0,91);
        },n=>PairUnits(n,false),n=>PairUnits(n,true)),"dispatch-member-order");
        foreach(var change in new Action<JsonNode>[]{
            n=>n["Delivery"]!["March"]=new JsonObject(),n=>n["Delivery"]!["BodySha256"]=Digest("other"),
            n=>n["Delivery"]!["BodyChars"]=4,n=>n["Delivery"]!["ReturnedObservation"]=44,
            n=>n["Delivery"]!.AsObject().Remove("MovePairVersion"),n=>n["ReceiptId"]="wrong"})
            C(!Route("sole",sender,message,notice,change),"dispatch-proof-"+ ++k);

        void Occupant(JsonNode n,int tile)=>n["Military"]!["VisibleForeignArmies"]=JsonSerializer.SerializeToNode(new[]{
            new{ArmyGuid=9922,OwnerEmpireIndex=0,TileIndex=tile,Column=tile%76,Row=tile/76,IsInvisible=false}});
        void Arena(JsonNode n,int tile)=>n["Military"]!["ActiveBattles"]=JsonSerializer.SerializeToNode(new[]{
            new{BattleGuid=2121,IsFinished=false,BattleState="Deployment",ViewerTurn=new{EmpireIndex=2,BattleState="Deployment",
                VisibleArenaTiles=new[]{tile},VisibleReinforcementEdges=Array.Empty<int>()}}});
        void Edge(JsonNode n,bool ridge,int elevation){
            CellAt(n,0)["Neighbors"]=JsonSerializer.SerializeToNode(new[]{new{TileIndex=1623,Column=27,Row=21,HasRidge=ridge}});
            CellAt(n,0)["Elevation"]=1;CellAt(n)["Elevation"]=elevation;
        }
        foreach(var change in new Action<JsonNode>[]{
            n=>CellAt(n)["DistrictName"]="Extension_Demo",
            n=>n["Settlements"]=JsonSerializer.SerializeToNode(new[]{new{Districts=new[]{new{
                TileIndex=1623,Column=27,Row=21,IsFortified=false}}}}),
            n=>CellAt(n)["NodeFlags"]="CannotCrossHostileFortifications",
            n=>CellAt(n)["VisibilityState"]="ExploredFogged",n=>CellAt(n)["VisibleArmyGuid"]=98,
            n=>Occupant(n,1623),n=>Arena(n,1623),n=>Own(n)["Units"]![0]!["MovementRatio"]=0,
            n=>{CellAt(n)["IsWater"]=true;Own(n)["CanMoveOnWater"]=false;},n=>Own(n)["SpawnType"]="Maritime",
            n=>Edge(n,true,1),n=>Edge(n,false,2),
            n=>{Occupant(n,1777);n["Map"]!["ExploredHexTiles"]!.AsArray().Add(JsonSerializer.SerializeToNode(Cell(1777,7,9922)));}})
            C(!Route("sole",sender,message,notice,changeInput:change),"dispatch-detail-"+ ++k);
        C(Route("sole",sender,message,notice,changeInput:n=>{Arena(n,100);Occupant(n,285);}) &&
            Route("sole",sender,message,notice,changeReturn:n=>CellAt(n)["DistrictName"]="Extension_Demo"),
            "dispatch-input-only");
    }
}
