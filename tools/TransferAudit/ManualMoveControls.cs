using System.Text.Json;
using System.Text.Json.Nodes;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    static void ManualMoveControls(Action<bool,string> check,Func<J,Action<JsonNode>,J> edit)
    {
        void C(bool ok,string why)=>check(ok,"ManualMove."+why);
        J Data(object x)=>JsonSerializer.SerializeToElement(x);
        string At(int n)=>DateTimeOffset.UnixEpoch.AddSeconds(n).ToString("O");
        const string key="move-a",rid="00000000000000000000000000000034";
        const string transition=" AutoExplore changed True -> False for army 44 (F20 -> F25). It is already off. No disable order needed.";
        const string lead="Army `44` now at `(2,1)` in Terr#3 (MP=`0.0/4.0` (`0%`), Disembarked Water->Land "+
            "(non-Harbor disembark consumes remaining turn MP), MultiTurnGoTo=`(8,1)`, NewlyRevealedHexes=`+0`, LiveCuriosityPins=`1`) "+
            "Destination (8,1) remains active. Arrival is unconfirmed. Read your army again before issuing another order."+transition;
        const string last="\nOwn order 44 | F20 (1,1) MP 5/5, no prior target | F25 (2,1) MP 0/4 | selected (8,1) active. "+
            "Arrival unconfirmed. Continue action unavailable now.";
        const string caution=" Map marker unconfirmed at the reported position. Check the military panel and map_hex there before targeting."+
            " Do not repeat move_army to check progress.";
        const string both=lead+last+caution;
        var args=Data(new{armyId="44",x=8,y=1,maxTurns=3});
        var parameters=Data(new{armyGuid="44",tileIndex="18",maxTurns="3"});
        object Mark(bool after)=>new{ArmyGuid=44,TileIndex=after?12:11,State="Idle",IsLocked=false,
            GoToDestinationTileIndex=after?(int?)18:null,GoToDestinationTurn=after?(int?)3:null,Members=new[]{45,46}};
        J View(bool after){
            int tile=after?12:11,frame=after?25:20;
            var form=Mark(after);
            var actor=edit(Data(form),n=>{
                n["OwnerEmpireIndex"]=1;n["Column"]=tile%10;n["Row"]=1;n["TerritoryIndex"]=3;
                n["MovementSpeed"]=after?4:5;n["IsAutoExplore"]=!after;n["IsOnWater"]=!after;n["IsRetreating"]=false;
                n["NativeBattleIndex"]=null;n["ViewerBattleSlot"]=null;n["UnitsTotalCount"]=2;
                n["OwnCondition"]=JsonSerializer.SerializeToNode(new{OwnRosterVerified=true,IsLockedByBattle=false,
                    HasGoToAction=after,CanFurtherGoToAction=false});
                n["Units"]=JsonSerializer.SerializeToNode(new[]{45,46}.Select(uid=>
                    new{UnitGuid=uid,MovementRatioExact=after?0m:1m,MovementRatio=after?0f:1f}));
                n.AsObject().Remove("Members");
            });
            var battle=new{AttackerMainArmyGuid=90,DefenderMainArmyGuid=91,Report=new{Attacker=new{ArmyGuid=90},
                Defender=new{ArmyGuid=91},Units=new[]{new{UnitGuid=92,ArmyGuid=90}}},
                Reinforcements=new[]{new{ArmyGuid=44,OwnCandidate=true,CanJoin=false,CanJoinHere=false,PositionJoinAllowed=false,DestinationTileIndex=-1}}};
            return Data(new{Meta=new{Turn=8,EmpireIndex=1,GameId="game",LoadId="load",BridgeVersion="0.6.20",
                EmpireGuid=101,IsAlive=true,WorldWidth=10,WorldHeight=6,WorldWrap=true,SandboxFrame=frame,
                SeatObservationSequence=after?32:31,CapturedAtUtc=At(frame)},UnavailableSections=Array.Empty<string>(),
                Military=new{OwnArmies=new[]{actor},OwnArmyCount=1,OwnArmiesTotalCount=1,OwnSquadrons=Array.Empty<J>(),
                    VisibleForeignArmies=Array.Empty<J>(),ActiveBattles=new[]{battle}},
                EraAndCulture=new{CurrentEraIndex=4},
                Map=new{HexTilesIncluded=true,ExploredTileCount=60,ExploredHexTiles=Enumerable.Range(0,60).Select(i=>new{
                    TileIndex=i,Column=i%10,Row=i/10,TerritoryIndex=3,VisibilityState="LiveVisible",CollectibleIndex=i==14?7:-1,
                    VisibleArmyGuid=!after && i==11?44:0}),VisibleCollectibles=new[]{new{TileIndex=14,Column=4,Row=1,TerritoryIndex=3,
                        CollectibleIndex=7,IsVisible=true,IsAvailableToCollect=true,IsCollected=false,CollectibleType="Curiosity_Era4"}}}});
        }
        var before=View(false);var returned=View(true);
        J Row(string vm)=>Data(new{Turn=8,EmpireIndex=1,Round=4,SubPhaseIndex=1,SubPhase=4,PhaseKind="Interactive",
            ActionType="move_army",ActionId=key,ToolCallId=key,ReceiptId=rid,Outcome="Applied",OutcomeKind=1,OrderType="OrderGoTo",
            Succeeded=true,IsTimeout=false,OrderResponse="Valid",PostOrderResponse="Valid",PostOrderResponseValue=1,
            PathResultStatus="Success",EngineFailureFlags=Array.Empty<string>(),FailureCode="",Parameters=parameters,VerificationMessage=vm});
        object Edge(bool end)=>new{UnavailableSections=Array.Empty<string>(),Selections=new[]{new{ActionId=key,Armies=new[]{Mark(end)}}}};
        J Tool(string body)=>Data(new{Turn=8,EmpireIndex=1,Round=4,SubPhaseIndex=1,ToolName="move_army",ToolCallId=key,
            ReceiptId=rid,TargetKey="44",ProviderCallSequence=41,OrderRows=1,VerifiedActions=1,IsEndTurnGate=false,ErrorCode="",
            ArgumentsJson=args.GetRawText(),Succeeded=true,PendingVerification=false,
            Observation=new{Input=Edge(false),Returned=Edge(true),Turn=8,EmpireIndex=1,GameId="game",LoadId="load",
                ActionIds=new[]{key},InputFrame=20,ReturnedFrame=25},Delivery=new{Schema=1,MovePairVersion=1,
                InputFrame=20,ReturnedFrame=25,InputObservation=31,ReturnedObservation=32,InputCapturedAtUtc=At(20),
                ReturnedCapturedAtUtc=At(25),BodyChars=body.Length,BodySha256=Digest(body)}});
        static JsonNode Own(JsonNode z)=>z["Military"]!["OwnArmies"]![0]!;
        static JsonNode Cell(JsonNode z,int i=12)=>z["Map"]!["ExploredHexTiles"]![i]!;
        static JsonNode Battle(JsonNode z)=>z["Military"]!["ActiveBattles"]![0]!;

        // A changed VM is re-issued and re-hashed unless wire is explicitly overridden.
        string Run(string vm=both,string? wire=null,Action<JsonNode>? left=null,Action<JsonNode>? right=null,
            Action<JsonNode>? changeTool=null,Action<JsonNode>? changeRow=null,string echo="next",J? input=null,string? delivery=null)
        {
            string body=delivery==null?"SUCCESS: "+(wire??vm):"";
            var row=Row(vm);var tool=Tool(body);
            if(changeTool!=null)tool=edit(tool,changeTool);
            if(changeRow!=null)row=edit(row,changeRow);
            var w=new ActionWitness(8,1,1,4,25,"move_army","OrderGoTo",row.P("Parameters"),input??args,
                left==null?before:edit(before,left),right==null?returned:edit(returned,right),body,delivery){Primary=row};
            var tr=new Trial(new TransitControl([row],[tool]));
            J Call(int call,int round)=>Data(new{Turn=8,EmpireIndex=1,CallSequence=call,Round=round,SubPhaseIndex=1});
            var c=Call(41,4);var next=Call(46,5);
            if(echo!="absent" && TransitRecipient(c,next,tool,echo=="skip"?new[]{c,Call(43,5),next}:new[]{c,next},2,body) is {} captured)
                tr.transitEchoes[tool]=echo=="swapped"?captured with{ReceiptSha=Digest("another")}:captured;
            tr.CheckMovePair(w,tool);
            if(tr.checks.Count==0)return "Skipped";
            return tr.checks is [var hit] && hit.Stage=="FeedbackFacts" && hit.Key=="move_army.OwnOrderPair"?hit.Status:"Unexpected";
        }
        C(Run(lead)=="Skipped","legacy-v1-without-summary");
        C(Run(delivery:"NoFollowingRequest")=="Skipped","no-historical-delivery");
        C(Run(both.Replace(transition,""),left:n=>Own(n)["IsAutoExplore"]=false)=="Match","ordinary-branch-unchanged");
        C(Run()=="Match","explicit-zero-reinforcement-only");
        C(Run(lead+last,right:n=>Cell(n)["VisibleArmyGuid"]=44)=="Match","own-marker");
        C(Run(both.Replace("`+0`","`+2`"),left:n=>n["Map"]!["ExploredTileCount"]=58)=="Match","visible-delta");
        C(Run(both.Replace("Pins=`1`","Pins=`0`"),right:n=>n["EraAndCulture"]!["CurrentEraIndex"]=5)=="Match","different-era");
        C(Run(both.Replace("F20","F19"),left:n=>n["Meta"]!["SandboxFrame"]=19,changeTool:n=>{
            n["Observation"]!["InputFrame"]=19;n["Delivery"]!["InputFrame"]=19;})=="Match","different-frame");
        C(Run(right:n=>n["Military"]!["ActiveBattles"]=new JsonArray())=="Match","no-battle");
        C(Run(right:n=>{Cell(n,14)["VisibilityState"]="ExploredFogged";n["Map"]!["VisibleCollectibles"]![0]!["DetectedThroughFog"]=true;})=="Match","detected-pin");
        C(Run(lead+last)=="Mismatch","zero-needs-whole-caution");
        C(Run(right:n=>Cell(n)["VisibleArmyGuid"]=44)=="Mismatch","false-caution");
        C(Run(wire:lead)=="Mismatch" && Run(lead,both)=="Mismatch","removed-or-appended-after-ticket");
        C(Run(echo:"absent")=="Mismatch" && Run(echo:"skip")=="Mismatch" && Run(echo:"swapped")=="Mismatch","not-same-exact-receiver");
        C(Run(changeRow:n=>n["PathResultStatus"]="Failed")=="Mismatch" &&
          Run(changeRow:n=>n["Parameters"]!["maxTurns"]="03")=="Mismatch" &&
          Run(changeRow:n=>n["OrderResponse"]="Invalid")=="Mismatch" &&
          Run(changeRow:n=>n["PostOrderResponseValue"]=0)=="Mismatch","canonical-success");
        var opt=edit(args,n=>n["acceptFriendlyAtDestination"]=true);
        C(Run(input:opt,changeTool:n=>n["ArgumentsJson"]=opt.GetRawText(),
            changeRow:n=>n["Parameters"]!["acceptFriendlyAtDestination"]="true")=="Mismatch","extra-option");
        foreach(var (why,from,to) in new[]{("switch",transition,""),("duplicate",transition,transition+transition),
            ("bad-army","for army 44","for army 47"),("time","F20 -> F25","F20 -> F24"),("summary","MP 5/5","MP 4/5"),
            ("header","0.0/4.0","0.0/5.0"),("terrain","Water->Land","Land->Water"),("pins","Pins=`1`","Pins=`0`"),
            ("reveal","`+0`","`+2`"),("end",caution,caution+"!"),("line",last,last+last),("repeat",lead,lead+"\n"+lead),
            ("target","(8,1)","(9,1)"),("arrival","Arrival unconfirmed.","Arrived."),("arm","Own order 44","Own order 42"),
            ("false-route","True -> False","False -> True"),("interposed",last,"\nObserved army 44 positions in T8"+last)}){
            var altered=both.Replace(from,to,StringComparison.Ordinal);
            C(altered!=both && Run(altered)=="Mismatch","signed-"+why);
        }
        void A(string name,Action<JsonNode> mutate)=>C(Run(left:mutate)=="Mismatch","before-"+name);
        void B(string name,Action<JsonNode> mutate)=>C(Run(right:mutate)=="Mismatch","after-"+name);
        void T(string name,Action<JsonNode> mutate)=>C(Run(changeTool:mutate)=="Mismatch","tool-"+name);
        A("wrong-auto",z=>Own(z)["IsAutoExplore"]=false);
        A("counter",z=>Own(z)["GoToDestinationTurn"]=0);
        A("locked",z=>Own(z)["OwnCondition"]!["IsLockedByBattle"]=true);
        A("further",z=>Own(z)["OwnCondition"]!["CanFurtherGoToAction"]=true);
        A("origin",z=>Cell(z,11)["VisibleArmyGuid"]=0);
        A("goal-fog",z=>Cell(z,18)["VisibilityState"]="ExploredFogged");
        B("visibility",z=>z["Map"]!["HexTilesIncluded"]=false);
        B("unseen-pin",z=>z["Map"]!["VisibleCollectibles"]![0]!["IsVisible"]=false);
        B("stale",z=>z["Meta"]!["CapturedAtUtc"]=At(20));
        B("load",z=>z["Meta"]!["LoadId"]="other");
        B("empire",z=>z["Meta"]!["EmpireGuid"]=102);
        B("roster",z=>Own(z)["OwnCondition"]!["OwnRosterVerified"]=false);
        B("owner",z=>Own(z)["OwnerEmpireIndex"]=2);
        B("version",z=>z["Meta"]!["BridgeVersion"]="0.6.19");
        B("locked",z=>Own(z)["IsLocked"]=true);
        B("slot",z=>Own(z)["ViewerBattleSlot"]=0);
        B("native-slot",z=>Own(z)["NativeBattleIndex"]=0);
        B("retreat",z=>Own(z)["IsRetreating"]=true);
        B("auto",z=>Own(z)["IsAutoExplore"]=true);
        B("auto-unknown",z=>Own(z)["IsAutoExplore"]=null);
        B("member-in-squadron",z=>z["Military"]!["OwnSquadrons"]!.AsArray().Add(JsonSerializer.SerializeToNode(new{Units=new[]{new{UnitGuid=45}}})));
        B("further",z=>Own(z)["OwnCondition"]!["CanFurtherGoToAction"]=true);
        B("inactive",z=>Own(z)["OwnCondition"]!["HasGoToAction"]=false);
        B("goal",z=>Own(z)["GoToDestinationTileIndex"]=17);
        B("counter",z=>Own(z)["GoToDestinationTurn"]=null);
        B("speed",z=>Own(z)["MovementSpeed"]=5);
        B("territory",z=>Cell(z)["TerritoryIndex"]=7);
        B("fog",z=>Cell(z)["VisibilityState"]="ExploredFogged");
        B("marker-null",z=>Cell(z)["VisibleArmyGuid"]=null);
        B("marker-missing",z=>Cell(z).AsObject().Remove("VisibleArmyGuid"));
        B("other-marker",z=>Cell(z)["VisibleArmyGuid"]=45);
        B("duplicated",z=>Cell(z,19)["VisibleArmyGuid"]=44);
        B("foreign",z=>z["Military"]!["VisibleForeignArmies"]!.AsArray().Add(new JsonObject{["TileIndex"]=12,["ArmyGuid"]=66}));
        B("roster-count",z=>z["Military"]!["OwnArmyCount"]=2);
        B("unit",z=>Own(z)["Units"]![1]!["UnitGuid"]=47);
        B("fraction",z=>Own(z)["Units"]![1]!["MovementRatio"]=0.2);
        B("one-member-has-mp",z=>{var u=Own(z)["Units"]![1]!;u["MovementRatioExact"]=0.2m;u["MovementRatio"]=0.2;});
        B("main",z=>Battle(z)["DefenderMainArmyGuid"]=44);
        B("roster-main",z=>Battle(z)["Report"]!["Attacker"]!["ArmyGuid"]=44);
        B("roster-participant",z=>Battle(z)["Report"]!["Units"]![0]!["UnitGuid"]=45);
        B("roster-army",z=>Battle(z)["Report"]!["Units"]![0]!["ArmyGuid"]=44);
        T("target",z=>z["TargetKey"]="45");
        T("input",z=>z["Observation"]!["Input"]!["Selections"]![0]!["Armies"]![0]!["Members"]![1]=48);
        T("seat",z=>z["EmpireIndex"]=2);
        T("slot",z=>z["OrderRows"]=2);
        T("round",z=>z["Round"]=8);
        T("phase",z=>z["SubPhaseIndex"]=2);
        T("wrong-order",z=>z["Observation"]!["ActionIds"]![0]="move-b");
        T("stale",z=>z["Delivery"]!["ReturnedCapturedAtUtc"]=At(20));
        T("receipt",z=>z["ReceiptId"]="00000000000000000000000000000035");
        T("unsigned",z=>z["Delivery"]!["BodySha256"]=Digest("old"));
        T("frame",z=>z["Delivery"]!["ReturnedFrame"]=26);
        T("observation",z=>z["Delivery"]!["ReturnedObservation"]=0);
        T("version",z=>z["Delivery"]!.AsObject().Remove("MovePairVersion"));
        T("false-march",z=>z["Delivery"]!["March"]=new JsonObject());
        var issued=new ActionWitness(8,1,1,4,25,"move_army","OrderGoTo",parameters,args,before,returned,
            "SUCCESS: "+both,null){Primary=Row(both)};
        var sent=Tool(issued.Body);
        var finalTrial=new Trial(new TransitControl([issued.Primary],[sent]));
        finalTrial.transitEchoes[sent]=new(41,46,5,2,true,Digest(key),Digest(rid));
        finalTrial.CheckValue("OrderReceipt",8,1,4,25,"move_army","1","1");
        finalTrial.CheckValue("ActionFrames",8,1,4,25,"move_army","pair","pair");
        finalTrial.CompareEffects(issued,sent,default);
        finalTrial.CheckMovePair(issued,sent);
        finalTrial.RecordOutcome(issued.Primary,sent,0,0,null,issued.Body,null);
        C(ReadMovePair(issued)==null && !TransitWarning(issued,sent,finalTrial.checks.ToArray()) &&
          finalTrial.checks.Count(x=>x.Key=="move_army.OwnOrderPair" && x.Status=="Match")==1 && FullyReturned(finalTrial.outcomes.Single()) &&
          finalTrial.outcomes.Single().State=="InTransit" && !finalTrial.Specific(finalTrial.outcomes.Single()),"receipt-not-arrival");
    }
}
