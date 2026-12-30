using System.Text.Json;
using System.Text.Json.Nodes;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    static J NoticeEdit(J v,Action<JsonNode> edit)
    {
        var root=JsonNode.Parse(v.GetRawText())!;edit(root);return Parse(root.ToJsonString());
    }
    static (ActionWitness W,J Tool,TargetAssessment Target,Check[] Facts) RosterNoticeCase()
    {
        static J E(object x)=>JsonSerializer.SerializeToElement(x);
        const string id="call",args="{\"armyId\":\"402\",\"x\":2,\"y\":1,\"maxTurns\":1}";
        const string a="2025-03-04T00:00:00Z",b="2025-03-04T00:00:02Z";
        J V(bool after){
            int at=after?10:12;
            var cell=new {TileIndex=10,Column=2,Row=1,TerritoryIndex=4,VisibilityState="LiveVisible",VisibleArmyGuid=0};
            var prior=new {TileIndex=12,Column=4,Row=1,TerritoryIndex=4,
                VisibilityState=after?"ExploredFogged":"LiveVisible",VisibleArmyGuid=after?0:402};
            var army=new {ArmyGuid=402,OwnerEmpireIndex=1,TileIndex=at,Column=at%8,Row=1,TerritoryIndex=4,
                UnitsTotalCount=1,IsLocked=false,IsAutoExplore=false,IsRetreating=false,State="Idle",MovementSpeed=6,
                GoToDestinationTileIndex=(int?)null,GoToDestinationTurn=(int?)null,
                OwnCondition=new{OwnRosterVerified=true,IsLockedByBattle=false,HasGoToAction=false,CanFurtherGoToAction=false},
                Units=new[]{new{UnitGuid=501,MovementRatio=after?.668m:1m,MovementRatioExact=after?.668m:1m}}};
            return E(new{Meta=new{WorldWidth=8,WorldHeight=4,WorldWrap=true,Turn=2,GameId="g",LoadId="l",EmpireIndex=1,
                EmpireGuid=81,WorldSeed=(int?)null,BridgeVersion="0.6.20",IsAlive=true,SandboxFrame=after?21:17,
                SeatObservationSequence=after?62:59,CapturedAtUtc=after?b:a},UnavailableSections=Array.Empty<string>(),
                Map=new{HexTilesIncluded=true,ExploredTileCount=20,ExploredHexTiles=new[]{cell,prior}},
                Military=new{OwnArmies=new[]{army},OwnSquadrons=Array.Empty<object>(),VisibleForeignArmies=Array.Empty<object>()}});
        }
        const string text="Army `402` now at `(2,1)` in Terr#4 (MP=`4.0/6.0` (`67%`) [Observed MP 6 -> 4.008. "+
            "Base terrain costs alone may differ from the actual path. Check map_route before movement.], MultiTurnGoTo=`None`, "+
            "NewlyRevealedHexes=`+0`, LiveCuriosityPins=`2`).";
        const string body="SUCCESS: "+text;
        var ticket=E(new{ActionType="move_army",OrderType="OrderGoTo",ActionId=id,OutcomeKind=1,Succeeded=true,IsTimeout=false,
            OrderResponse="Valid",PostOrderResponse="Valid",PostOrderResponseValue=1,PathResultStatus="Success",
            FailureCode=(string?)null,EngineFailureFlags=Array.Empty<string>(),VerificationMessage=text});
        var w=new ActionWitness(2,1,1,3,21,"move_army","OrderGoTo",E(new{armyGuid="402",tileIndex="10",maxTurns="1"}),
            Parse(args),V(false),V(true),body,null){Primary=ticket};
        var tool=E(new{Turn=2,EmpireIndex=1,Round=3,ToolName="move_army",ToolCallId=id,ProviderCallSequence=7,
            ReceiptId="00000000000000000000000000000001",ArgumentsJson=args,StateDiffSummary=FirstAlertLine(body),
            Succeeded=true,OrderRows=1,VerifiedActions=1,IsEndTurnGate=false,PendingVerification=false,
            Observation=new{GameId="g",LoadId="l",Turn=2,EmpireIndex=1,InputFrame=17,ReturnedFrame=21,ActionIds=new[]{id},
                Input=new{UnavailableSections=Array.Empty<string>()},Returned=new{UnavailableSections=Array.Empty<string>()}},
            Delivery=new{Schema=1,BodySha256=Digest(body),BodyChars=body.Length,InputFrame=17,InputObservation=59,
                ReturnedFrame=21,ReturnedObservation=62,InputCapturedAtUtc=a,ReturnedCapturedAtUtc=b,MovePairVersion=1}});
        var target=new TargetAssessment("Unavailable","NoScopedSimulationPair",Digest(w.Before.GetRawText()),Digest(w.After.GetRawText()));
        var trial=new Trial(new PairedFixture(E(new{})));
        trial.CheckValue("ActionFrames",2,1,3,21,"move_army","1","1");
        trial.CheckValue("ExecutionPair",2,1,3,21,"move_army","1","1");
        trial.CheckValue("OrderReceipt",2,1,3,-1,"move_army","1","1");
        trial.CheckValue("OrderReceipt",2,1,3,21,"move_army.Execution","1","1");
        trial.CompareEffects(w,tool,default);trial.CheckMarch(w,tool);
        return (w,tool,target,trial.checks.ToArray());
    }
    static (ActionWitness,J) NoticeSigned(ActionWitness w,J tool,string text){
        string body="SUCCESS: "+text;
        return (w with{Body=body,Primary=NoticeEdit(w.Primary,n=>n["VerificationMessage"]=text)},
             NoticeEdit(tool,n=>{n["Delivery"]!["BodyChars"]=body.Length;n["Delivery"]!["BodySha256"]=Digest(body);
                 n["StateDiffSummary"]=FirstAlertLine(body);}));
    }
    static void RosterNoticeControls(Action<bool,string> check)
    {
        var (w,tool,target,facts)=RosterNoticeCase();
        void Ok(bool x,string name)=>check(x,"RosterOnly."+name);
        Ok(RosterOnlyNotice(w,tool,target,facts)=="RosterOnlyCautionAbsent","unreported");
        string expected=ArrivalCaution(w)!;
        string text=w.Primary.S("VerificationMessage")+" "+expected;
        var (issued,received)=NoticeSigned(w,tool,text);
        Ok(RosterOnlyNotice(issued,received,target,facts)=="RosterOnlyCautionDelivered","qualified");
        var test=new Trial(new PairedFixture(Parse("{}")));
        test.checks.AddRange(facts);
        test.NoteArrivalMarker(w,tool,target,0);
        test.NoteArrivalMarker(issued,received,target,0);
        Ok(test.arrivalMarkers.ToArray() is [{InBody:false,InTicket:false,Notice:"RosterOnlyCautionAbsent"},
              {InBody:true,InTicket:true,Notice:"RosterOnlyCautionDelivered"}] &&
            test.checks.SequenceEqual(facts) && test.directTargets.Count==0 && test.outcomes.Count==0,"diagnosticOnly");
        var lower=target with{Pre=target.Pre!.ToLowerInvariant(),Post=target.Post!.ToLowerInvariant()};
        Ok(RosterOnlyNotice(w,tool,lower,facts)=="RosterOnlyCautionAbsent","lowercaseOld");
        Ok(RosterOnlyNotice(issued,received,lower,facts)=="RosterOnlyCautionDelivered","lowercaseNew");
        Ok(RosterOnlyNotice(issued,received,target with{Pre=lower.Pre},facts)=="RosterOnlyCautionDelivered","mixedCase");
        string pre=lower.Pre!,post=lower.Post!;
        string Other(string s)=>(s[0]=='0'?"1":"0")+s[1..];
        foreach(var bad in new[]{lower with{Pre=Other(pre)},lower with{Post=Other(post)},
            lower with{Pre=pre[1..]},lower with{Pre=pre+"0"},lower with{Post="g"+post[1..]},
            lower with{Post="０"+post[1..]},lower with{Pre=pre[..63]+" "},lower with{Post=target.Pre},
            lower with{Pre=post,Post=pre},lower with{Pre=null},lower with{Post=null}})
            Ok(RosterOnlyNotice(issued,received,bad,facts)==null,"wrongViewDigest");
        Ok(RosterOnlyNotice(issued with{Before=NoticeEdit(issued.Before,n=>n["Changed"]=1)},received,lower,facts)==null,"newPreBytes");
        Ok(RosterOnlyNotice(issued with{After=NoticeEdit(issued.After,n=>n["Changed"]=1)},received,lower,facts)==null,"newPostBytes");
        void Reject(ActionWitness x,string key)=>Ok(RosterOnlyNotice(x,received,target with{
            Pre=Digest(x.Before.GetRawText()),Post=Digest(x.After.GetRawText())},facts)==null,key);
        void Corrupt(Action<JsonNode> edit,string key)=>Ok(RosterOnlyNotice(issued,NoticeEdit(received,edit),target,facts)==null,key);
        void Pre(Action<JsonNode> edit,string key)=>Reject(issued with{Before=NoticeEdit(issued.Before,edit)},key);
        void Post(Action<JsonNode> edit,string key)=>Reject(issued with{After=NoticeEdit(issued.After,edit)},key);
        JsonNode A(JsonNode n)=>n["Military"]!["OwnArmies"]![0]!;
        JsonNode Cell(JsonNode n)=>n["Map"]!["ExploredHexTiles"]![0]!;
        foreach(string bad in new[]{text+" "+expected,text+" X",text.Replace("Map","Other")+"!","X"+text,
            text.Replace("Occupancy is unconfirmed","Occupancy is confirmed"),text.Replace("402","403"),
            text.Replace("4.008","4.009"),text.Replace("67%","66%"),text.Replace("6.0","5.0"),
            text.Replace("LiveCuriosityPins=`2","LiveCuriosityPins=`x"),text.Replace("No","XXX"),
            text.Replace("F21","F22"),text.Replace("2,1","1,2"),text+"\nObserved army 402"}){
            var (t,p)=NoticeSigned(w,tool,bad);
            Ok(RosterOnlyNotice(t,p,target,facts)==null,"signedWrong");
        }
        Reject(issued with{Delivery="Pending"},"pending");
        Reject(issued with{Body=issued.Body+" "},"trailing");
        Reject(issued with{Kind="goto_and_settle"},"kind");
        Reject(issued with{Order="OrderGoToAndCutForest"},"order");
        Reject(issued with{Primary=NoticeEdit(issued.Primary,n=>n["PathResultStatus"]="Fail")},"path");
        Reject(issued with{Args=NoticeEdit(issued.Args,n=>n["x"]=1)},"selection");
        Reject(issued with{Parameters=NoticeEdit(issued.Parameters,n=>n["maxTurns"]="2")},"horizon");
        Corrupt(n=>n["Delivery"]!["ReturnedObservation"]=60,"observation");
        Corrupt(n=>n["Delivery"]!["InputCapturedAtUtc"]="2025-03-04T00:00:00.001Z","clock");
        Corrupt(n=>n["Delivery"]!["BodySha256"]="0","sha");
        Corrupt(n=>n["Delivery"]!["March"]=new JsonObject(),"march");
        Corrupt(n=>n["Delivery"]!["OrderText"]=new JsonObject(),"fragment");
        Corrupt(n=>n["ToolCallId"]="x","cmd");
        Corrupt(n=>n["OrderRows"]=2,"multi");
        Corrupt(n=>n["StateDiffSummary"]="x","summary");
        Pre(n=>n["Meta"]!["GameId"]="wrong","game");
        Pre(n=>Cell(n)["VisibleArmyGuid"]=502,"occupied");
        Pre(n=>Cell(n)["VisibilityState"]="ExploredFogged","targetHiddenAtOrder");
        Pre(n=>n["Map"]!["ExploredHexTiles"]![1]!["VisibleArmyGuid"]=0,"originZero");
        Post(n=>n["Meta"]!["LoadId"]="other","load");
        Post(n=>n["Meta"]!["SeatObservationSequence"]=59,"reversed");
        Post(n=>n["Meta"]!["EmpireIndex"]=2,"viewer");
        Post(n=>n["Map"]!["ExploredHexTiles"]!.AsArray().Add(Cell(n).DeepClone()),"secondCell");
        Post(n=>Cell(n)["VisibleArmyGuid"]=402,"matched");
        Post(n=>Cell(n)["VisibleArmyGuid"]=null,"null");
        Post(n=>Cell(n)["VisibleArmyGuid"]=403,"wrong");
        Post(n=>Cell(n)["VisibilityState"]="Detected","detected");
        Post(n=>A(n)["OwnerEmpireIndex"]=0,"owner");
        Post(n=>A(n)["IsLocked"]=true,"lock");
        Post(n=>A(n)["IsAutoExplore"]=true,"auto");
        Post(n=>A(n)["OwnCondition"]!["HasGoToAction"]=true,"active");
        Post(n=>A(n)["OwnCondition"]!["OwnRosterVerified"]=false,"roster");
        Post(n=>A(n)["Units"]![0]!["UnitGuid"]=888,"member");
        Post(n=>n["Military"]!["VisibleForeignArmies"]!.AsArray().Add(new JsonObject{["TileIndex"]=10}),"foreign");
        Post(n=>n["Military"]!["OwnSquadrons"]!.AsArray().Add(A(n).DeepClone()),"squad");
        Ok(RosterOnlyNotice(issued,received,target,[..facts,facts[0]])==null,"repeated");
        Ok(RosterOnlyNotice(issued,received,target,facts.Skip(1).ToArray())==null,"missing");
        Ok(RosterOnlyNotice(issued,received,target,[..facts,facts[0] with{Stage="GameEffect",Status="Mismatch"}])==null,"discrepancy");
        Ok(RosterOnlyNotice(issued,received,target with{State="InTransit",Evidence="ConfirmedRouteOnly"},facts)==null,"notTransit");
        Ok(RosterOnlyNotice(issued,received,target with{State="Mismatch"},facts)==null,"notConflict");
    }
}
