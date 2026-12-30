using J=System.Text.Json.JsonElement;
using System.Text.Json;
using System.Text.Json.Nodes;
using static Source;
internal sealed partial class Trial
{
 static void FieldOpeningControls(Action<bool,string> check,Func<J,Action<JsonNode>,J> edit){
  void Test(bool ok,string id)=>check(ok,"FieldOpening."+id);
  J Data(object x)=>JsonSerializer.SerializeToElement(x);
  string Time(int f,int delta=0)=>DateTimeOffset.UnixEpoch.AddSeconds(f*10+delta).ToString("O");
  const string kind="create_battle",native="OrderCreateBattle",token="11111111222233334444555555555555";
  int[] ids=[1466,1488,1490],battleIds=[1797,1798,1799,1839,1840,1841,1842,1888];
  var p=Data(new{attackerArmyGuid="1489",targetGuid="1192",useInstantResolve="false"});
  var arg=Data(new{armyId="1489",targetId="1192",mode="direct",useInstantResolve=false});
  J View(bool after){
   int frame=after?152:146;
   var actors=new{ArmyGuid=1489,OwnerEmpireIndex=1,State="Idle",TileIndex=2241,Column=37,Row=29,IsLocked=after,
     ViewerBattleSlot=(int?)null,GoToDestinationTileIndex=(int?)null,UnitsTotalCount=3,
     OwnCondition=new{IsLockedByBattle=after,HasGoToAction=false,OwnRosterVerified=true},
     Units=ids.Select(z=>new{UnitGuid=z}).ToArray()};
   var contacts=new{ArmyGuid=1192,OwnerEmpireIndex=11,TileIndex=2318,Column=38,Row=30,IsInvisible=false};
   var battle=new{BattleGuid=1794,AttackerMainArmyGuid=1489,DefenderMainArmyGuid=0,AttackerEmpireIndex=1,DefenderEmpireIndex=11,
    ViewerBattleSlot=0,OwnEngagementReceipt=token,IsAmbush=false,IsFinished=false,BattleState="Confirmation",BattleType="Normal",
    BattleTileIndex=2241,BattleColumn=37,BattleRow=29,CurrentRound=-1,MaximumRoundCount=12,CanHumanInstantResolve=true,
    ViewerTurn=new{Seat=1,EmpireIndex=1,ViewerRole="Attacker",OwnGroupRole="Attacker",BattleState="Confirmation",CurrentTurn=0,
      OwnContenderVerified=true,PlayerControlEnabled=true,RequireManualBattles=true,ForceAIControl=false,CanConfirmNow=true,
      CanRetreatNow=true,DeploymentReady=false,OwnConfirmationReady=false,AutoDeploy=false},
    Report=new{Available=true,AttackerTileIndex=2241,DefenderTileIndex=-1,SimulationBattleState="Confirmation",RoundCount=-1,
     Units=battleIds.Select((b,i)=>new{BattleUnitGuid=b,EmpireIndex=1,ArmyGuid=i<3?1489:9000+i,UnitGuid=i<3?ids[i]:8000+i,
       IsVisibleToViewer=true,BattleUnitState="BeforeBattle",IsUndeployed=true,IsDead=false}).ToArray()}};
   return Data(new{Meta=new{Turn=26,EmpireIndex=1,EmpireGuid=7,NumberOfMajorEmpires=4,WorldWidth=76,WorldHeight=43,WorldWrap=true,
       IsAlive=true,GameId="g",LoadId="l",BridgeVersion="0.6.20",CapturedAtUtc=Time(frame),SandboxFrame=frame,SeatObservationSequence=after?71:67},
     UnavailableSections=Array.Empty<string>(),EventsAndNotifications=new{RecentNotifications=Array.Empty<object>()},
     Diplomacy=new{KnownMinorFactions=new[]{new{MinorEmpireIndex=11,IsPeaceful=true,Name="Testers"}}},
     Map=new{HexTilesIncluded=true,ExploredHexTiles=new[]{new{TileIndex=2318,Column=38,Row=30,VisibleArmyGuid=after?0:1192,
       VisibilityState=after?"ExploredFogged":"LiveVisible"}}},Military=new{OwnArmies=new[]{actors},
      VisibleForeignArmies=after?Array.Empty<object>():new object[]{contacts},ActiveBattles=after?new object[]{battle}:Array.Empty<object>()}});
  }
  SimulationWitness Sample(bool after,Action<JsonNode>? mutate=null){
   int f=after?152:146;
   var d=Data(new{Seat=1,Frame=f+1,CommandReadback=1,TravelReadback=1,
    Armies=new[]{new{Id=1489,State="Idle",Column=37,Row=29,Units=ids}},
    Travel=new[]{new{Id=1489,Viewer=1,Active=false,Destination=(int?)null,Column=37,Row=29,Units=ids.Select(x=>new{Id=x}).ToArray()}},
    Battles=after?new object[]{new{Id=1794,Role="Attacker",State="Confirmation",Round=-1,MaxRound=12,
      Controls=new{Seat=1,Role="Attacker",Turn=0,Automatic=false,Confirmation=false,Deployment=false},
      Units=battleIds.Select(k=>new{Id=k,State="BeforeBattle"}).ToArray()}}:Array.Empty<object>()});
   if(mutate!=null)d=edit(d,mutate);
   var raw=Data(new{Game="g",Load="l",Turn=26,Frame=f,One=1000,Tiles=76*43,Revision=0,DetailSchema=3,
       BeganUtc=Time(f,-2),Utc=Time(f,-1),Seats=new[]{new{Seat=1,Simulation=d}}});
   return new(26,1,f,76,43,1000,d,Digest(d.GetRawText()),raw);
  }
  const string menu="Options via \u0060battle_command(battleId=\"1794\", action=<confirm|retreat>)\u0060.";
  const string at="\u0060battleId=\"1794\"\u0060 @ (37,29)";
  const string tag="State=\u0060Confirmation\u0060, Attacker=E1 (You) vs Defender=Independent People \u0060Testers\u0060 (Minor #11, Peaceful)";
  const string message="Engagement verified for army 1489 in battleId=1794 (Confirmation). "+menu+"\n- **[NEW ACTIVE BATTLE ALERT]** "+at+" ("+tag+"). "+menu;
  const string alert=Notice+at+" ("+tag+") => Call \u0060battle_command(battleId=\"1794\", action=\"confirm\" | \"retreat\")\u0060";
  const string details="  - Telemetry: \u0060battleId=\"1794\"\u0060 @ (37,29) | State=\u0060Confirmation\u0060, Attacker=E1 (You) vs Defender=Independent People \u0060Testers\u0060 (Minor #11, Peaceful), Round=\u0060unknown/12\u0060, CanHumanInstantResolve=\u0060True\u0060 (engine flag; disabled by manual-battles policy), YourConfirmReady=\u0060False\u0060, EngagedArmies=[Atk: Army 1489(Str=57, 3u: ExampleTest(Str=20,HP=98.4%), Example(Str=20,HP=100%), Example(Str=17,HP=100%)) vs Def: Unknown], Report=(MaxRoundPerTurn=3,VisibleUnits=8/Kills=0,OwnSupports=0), Reinforcements=(OwnVisible=2,CanJoin=0), BombardPreview=OnDemand(view_panel military bombard:<op>:<ownFormationId>:<unitId(s)>:<x>:<y>)";
  const string full="SUCCESS: "+message+"\n"+alert+"\n"+details;
  J Order(string text=message)=>Data(new{Turn=26,EmpireIndex=1,Round=4,SubPhaseIndex=1,ReceiptId="receipt",ToolCallId="order",
    ActionId="order",ActionType=kind,OrderType=native,Succeeded=true,IsTimeout=false,OrderResponse="Valid",PostOrderResponse="Valid",
    PostOrderResponseValue=1,FailureCode="",EngineFailureFlags=Array.Empty<int>(),Outcome="Applied",OutcomeKind=1,
    Parameters=p,EngagementReceipt=token,SubmittedTargetKind="Army",SubmittedTargetTile=2318,SubmittedVisibleSettlement=(int?)null,VerificationMessage=text});
  J Tool(string body)=>Data(new{Turn=26,EmpireIndex=1,Round=4,ToolName="attack",ToolCallId="order",ReceiptId="receipt",
    ProviderCallSequence=14,OrderRows=1,VerifiedActions=1,Succeeded=true,PendingVerification=false,ArgumentsJson=arg.GetRawText(),
    Delivery=new{Schema=1,InputFrame=146,ReturnedFrame=152,InputObservation=67,ReturnedObservation=71,
      InputCapturedAtUtc=Time(146),ReturnedCapturedAtUtc=Time(152),BodyChars=body.Length,BodySha256=Digest(body)}});
  J Call(int seq,int r)=>Data(new{CallSequence=seq,Round=r,Turn=26,EmpireIndex=1,PhaseKind="Interactive",CallIndexWithinTurn=r,
    SubPhaseIndex=1,RequestedModel="test",ServedModel="test",Succeeded=true,ParseSucceeded=true,HttpStatusCode=200,WireMatches=true,
    StreamRequested=false,SseChunkCount=0});
  var from=Call(14,4);var to=Call(17,5);
  var w=new ActionWitness(26,1,1,4,152,kind,native,p,arg,View(false),View(true),full,null){Primary=Order()};
  var a=Sample(false);var b=Sample(true);var d=ReadFieldStart(w)!;
  Test(d is {Actor:"1489",Battle:"1794",Selected:"1192",Origin:2241,Site:2318,Members.Length:3,Participants.Length:8},"own-link");
  Test(FieldSamples(w,d,a,b),"both-samples");
  Test(message.Length==378 && full.Length==1292 && full.Split('\n').Select(x=>x.Length).SequenceEqual(new[]{148,238,288,615}),"shape");
  Test(FieldReceipt(w,Tool(full),d),"full");
  Test(VerifiedBody(Tool(full).P("Delivery"),full+"\n"+new string('x',497))==full,"excluded-external-notice");
  Test(VerifiedBody(Tool(full).P("Delivery"),full+"x")==null,"no-boundary");
  Test(FieldNeighbor(2241,2318,76,true) && FieldNeighbor(2318,2241,76,true) && !FieldNeighbor(2241,2316,76,true) &&
    FieldNeighbor(0,75,76,true) && !FieldNeighbor(0,75,76,false) && !FieldNeighbor(2241,2241,76,true),"geometry");
  void Wrong(bool end,Action<JsonNode> mutate,string label)=>Test(ReadFieldStart(end?w with{After=edit(w.After,mutate)}:
      w with{Before=edit(w.Before,mutate)})==null,label);
  JsonNode Battle(JsonNode n)=>n["Military"]!["ActiveBattles"]![0]!;
  JsonNode Own(JsonNode n)=>n["Military"]!["OwnArmies"]![0]!;
  JsonNode Unit(JsonNode n)=>Battle(n)["Report"]!["Units"]![0]!;
  JsonNode Tile(JsonNode n)=>n["Map"]!["ExploredHexTiles"]![0]!;
  Wrong(false,n=>n["Meta"]!["EmpireIndex"]=0,"wrong-seat");
  Wrong(true,n=>n["Meta"]!["Turn"]=27,"turn");
  Wrong(true,n=>n["Meta"]!["GameId"]="new","game");
  Wrong(true,n=>n["Meta"]!["LoadId"]="new","load");
  Wrong(true,n=>n["Meta"]!["SeatObservationSequence"]=67,"clock");
  Wrong(true,n=>n["Meta"]!["CapturedAtUtc"]=Time(146),"same-time");
  Wrong(false,n=>Own(n)["OwnCondition"]!["HasGoToAction"]=true,"moving");
  Wrong(true,n=>Own(n)["GoToDestinationTileIndex"]=2318,"residual");
  Wrong(true,n=>Own(n)["IsLocked"]=false,"unlock");
  Wrong(true,n=>Own(n)["ViewerBattleSlot"]=0,"unhandled-slot");
  Wrong(false,n=>Own(n)["Units"]![0]!["UnitGuid"]=77,"member-change");
  Wrong(true,n=>Own(n)["OwnCondition"]!["OwnRosterVerified"]=false,"roster");
  Wrong(false,n=>n["Military"]!["ActiveBattles"]!.AsArray().Add(new JsonObject()),"previous");
  Wrong(true,n=>n["Military"]!["ActiveBattles"]!.AsArray().Add(Battle(n).DeepClone()),"multiple");
  Wrong(false,n=>n["Military"]!["VisibleForeignArmies"]![0]!["OwnerEmpireIndex"]=12,"peer");
  Wrong(false,n=>Tile(n)["VisibleArmyGuid"]=0,"unseen");
  Wrong(false,n=>Tile(n)["VisibilityState"]="ExploredFogged","old-fog");
  Wrong(false,n=>n["Map"]!["ExploredHexTiles"]!.AsArray().Add(Tile(n).DeepClone()),"duplicate-cell");
  Wrong(true,n=>Tile(n)["VisibleArmyGuid"]=1192,"leaked-banner");
  Wrong(true,n=>Battle(n)["BattleGuid"]=1192,"identity-conflict");
  Wrong(true,n=>Battle(n)["OwnEngagementReceipt"]="","unlinked");
  Wrong(true,n=>Battle(n)["OwnEngagementReceipt"]=new string('a',32),"another-receipt");
  Wrong(true,n=>Battle(n)["DefenderMainArmyGuid"]=1193,"other-defender");
  Wrong(true,n=>Battle(n)["AttackerMainArmyGuid"]=1771,"previous-mover");
  Wrong(true,n=>Battle(n)["BattleState"]="Deployment","later-phase");
  Wrong(true,n=>Battle(n)["IsAmbush"]=true,"ambush");
  Wrong(true,n=>Battle(n)["IsFinished"]=true,"finished");
  Wrong(true,n=>Battle(n)["ViewerTurn"]!["OwnGroupRole"]="Defender","wrong-role");
  Wrong(true,n=>Battle(n)["ViewerTurn"]!["OwnConfirmationReady"]=true,"already-confirmed");
  Wrong(true,n=>Battle(n)["ViewerTurn"]!["OwnContenderVerified"]=false,"observer");
  Wrong(true,n=>Unit(n)["ArmyGuid"]=1771,"army-link");
  Wrong(true,n=>Unit(n)["UnitGuid"]=77,"missing-link");
  Wrong(true,n=>Unit(n)["IsVisibleToViewer"]=false,"hidden");
  Wrong(true,n=>Unit(n)["IsDead"]=true,"dead");
  Wrong(true,n=>Unit(n)["BattleUnitGuid"]=1798,"member-duplicate");
  Wrong(true,n=>Unit(n)["IsUndeployed"]=false,"deployed");
  void Ticket(Action<JsonNode> change,string name)=>Test(ReadFieldStart(w with{Primary=edit(w.Primary,change)})==null,name);
  Ticket(q=>q["IsTimeout"]=true,"timeout");Ticket(q=>q["SubmittedTargetTile"]=2241,"actor-as-target");
  Ticket(q=>q["PostOrderResponse"]="Invalid","rejected");Ticket(q=>q["SubmittedTargetKind"]="District","district");
  Ticket(q=>q["PathResultStatus"]="Success","path-order");
  Test(ReadFieldStart(w with{Args=edit(arg,n=>n["mode"]="move")})==null,"approach");
  Test(ReadFieldStart(w with{Args=edit(arg,n=>n["targetId"]="1193")})==null,"wrong-target");
  Test(ReadFieldStart(w with{Args=edit(arg,n=>n["useInstantResolve"]=true)})==null,"instant");
  void BadSim(Action<JsonNode> mutate,string name)=>Test(!FieldSamples(w,d,a,Sample(true,mutate)),name);
  BadSim(n=>n["Frame"]=152,"native-freeze");
  BadSim(n=>n["Seat"]=0,"native-other-seat");
  BadSim(n=>n["Armies"]![0]!["Units"]![0]=12,"native-army");
  BadSim(n=>n["Travel"]![0]!["Active"]=true,"native-travel");
  BadSim(n=>n["Battles"]![0]!["Units"]![1]!["Id"]=43,"native-battle-unit");
  BadSim(n=>n["Battles"]![0]!["Id"]=1793,"native-battle");
  BadSim(n=>n["Battles"]![0]!["Controls"]!["Confirmation"]=true,"native-ack");
  BadSim(n=>n["Battles"]![0]!["Controls"]!["Turn"]=1,"native-turn");
  BadSim(n=>n["Battles"]![0]!["Role"]="Defender","native-role");
  BadSim(n=>n["Battles"]![0]!["State"]="Deployment","native-phase");
  Test(!FieldSamples(w,d,a,b with{Snapshot=edit(b.Snapshot,n=>n["Utc"]=Time(152,1))}),"late");
  Test(!FieldSamples(w,d,a,b with{Snapshot=edit(b.Snapshot,n=>n["BeganUtc"]=Time(146))}),"not-separated");
  Test(!FieldSamples(w,d,a,b with{NativeSha256=Digest("wrong")}),"hash");
  Test(!FieldSamples(w,d,a,b with{Snapshot=edit(b.Snapshot,n=>n["Seats"]![0]!["Simulation"]!["Frame"]=155)}),"source");
  Test(!FieldSamples(w,d,Sample(false,n=>n["Battles"]!.AsArray().Add(new JsonObject())),b),"previous-native");
  Test(!FieldSamples(w,d,Sample(false,n=>n.AsObject().Remove("Battles")),b),"missing-zero");
  void BadText(string body,string label)=>Test(!FieldReceipt(w with{Body=body},Tool(body),d),label);
  BadText(full.Replace("Engagement verified for army 1489","Engagement verified for army 1771"),"another-army");
  BadText(full.Replace("1794","1795"),"another-battle");
  BadText(full.Replace("Confirmation","Deployment"),"different-phase");
  BadText(full.Replace("confirm|retreat","instant"),"options");
  BadText(full.Replace("Minor #11","Minor #12"),"minor");
  BadText(full.Replace("vs Def: Unknown","vs Def: Army 1192"),"rehydrated");
  BadText(full.Replace("YourConfirmReady=\u0060False","YourConfirmReady=\u0060True"),"false-ready");
  BadText(full.Replace("Atk: Army 1489","Atk: Army 1771"),"wrong-telemetry");
  BadText(full+"\nSUCCESS: Victory","invented-result");
  BadText(full[(full.IndexOf('\n')+1)..],"alert-alone");
  Test(FieldReceipt(w with{Body="SUCCESS: "+message},Tool("SUCCESS: "+message),d),"no-attached-alert");
  Test(!FieldReceipt(w,edit(Tool(full),n=>n["Delivery"]!["BodySha256"]=Digest("wrong")),d),"body-digest");
  Trial Replay(bool delivered=true,bool gap=false,bool failed=false,bool duplicate=false,bool broken=false,
    Action<JsonNode>? fixTool=null,Action<JsonNode>? fixOrder=null,SimulationWitness? sim=null,string body=full){
   J order=Order(),tool=Tool(body);if(fixTool!=null)tool=edit(tool,fixTool);if(fixOrder!=null)order=edit(order,fixOrder);
   var seen=w with{Body=body,Delivery=delivered?null:"LastBatch"};
   var tr=new Trial(new JoinFixture(duplicate?[order,edit(order,q=>q["ActionId"]="other")]:[order]));
   J receiver=failed?edit(to,n=>n["ParseSucceeded"]=false):to;
   var group=Enumerable.Range(0,10).Select(i=>i==9?tool:Data(new{ToolCallId="x"+i})).ToArray();
   var batch=new List<object>{new{role="assistant",tool_calls=group.Select(t=>new{id=t.S("ToolCallId")}).ToArray()}};
   batch.AddRange(group.Skip(broken?1:0).Select(q=>new{role="tool",tool_call_id=q.S("ToolCallId")}));
   if(delivered)tr.JoinReader(tool,from,receiver,gap?[from,Call(16,5),receiver]:[from,receiver],group,Data(new{messages=batch}));
   tr.RememberAttempt(order,tool,1,0,1,body,seen.Delivery);
   tr.checks.AddRange([new("OrderReceipt",26,1,4,-1,kind,"Match","",""),new("ActionFrames",26,1,4,152,kind,"Match","",""),
    new("ExecutionPair",26,1,4,152,kind,"Match","",""),new("OrderReceipt",26,1,4,152,kind+".Execution","Match","","")]);
   var left=Data(new{Sha256=Digest("pre"),SandboxFrame=146});var right=Data(new{Sha256=Digest("post"),SandboxFrame=152});
   tr.directByView.Add(left.S("Sha256"),a);tr.directByView.Add(right.S("Sha256"),sim??b);
   tr.CheckBattleCreation(seen,seen.Primary,order,tool);
   var prior=tr.DirectResult(seen,left,right,tr.checks.ToArray());
   var assessed=tr.RecordFieldOpening(order,tool,seen,prior);
   tr.RecordOutcome(order,tool,0,0,seen.Delivery,body,assessed);
   return tr;
  }
  J Only(Trial tr)=>tr.fieldOpenings.Count==1?Data(tr.fieldOpenings.Single()):default;
  var instance=Replay();var result=Only(instance);
  Test(result.I("SpecificReceiver")==17 && result.S("NativeOwnOpening")=="AttackerConfirmation" &&
       result.I("OwnStrategicMembers")==3 && result.I("OwnBattleMembers")==8 &&
       result.S("TargetLink")=="OwnEngagementReceipt" && result.S("MembershipLink")=="OwnReportOnly" &&
       !result.B("NativeDefenderVerified") && !result.B("DirectCredit") && result.B("PlayerReceiptBound"),"sidecar");
  Test(instance.outcomes.Single() is {State:"Match",Returned:"Match",Receipt:"FullBody"} && instance.Specific(instance.outcomes.Single()),"player-opening");
  Test(instance.directTargets.Single().Evidence is {State:"ContextOnly",Evidence:"OwnAttackerConfirmation"} &&
      !ConfirmedTarget(instance.directTargets.Single()),"context-only");
  Test(Replay(duplicate:true).outcomes.Single().State=="Unhandled" && Replay(fixOrder:q=>q["SubmittedTargetTile"]=2319).outcomes.Single().State=="Unhandled","no-blanket-credit");
  Test(!result.GetRawText().Contains(token) && !result.GetRawText().Contains("Testers"),"safe-export");
  Test(!Only(Replay(duplicate:true)).Known(),"token-reuse");
  Test(!Only(Replay(fixTool:q=>q["Delivery"]!["InputObservation"]=65)).Known(),"wrong-observation");
  Test(!Only(Replay(fixOrder:q=>q["SubmittedTargetTile"]=2319)).Known(),"wrong-ticket-vs-row");
  Test(!Only(Replay(fixOrder:q=>q["ActionId"]="prior")).Known(),"another-order");
  Test(!Only(Replay(sim:b with{NativeSha256=Digest("unrelated")})).Known(),"unrelated-sample");
  foreach(var pair in new[]{("intervening",Replay(gap:true)),("failed",Replay(failed:true)),("incomplete",Replay(broken:true)),
      ("last",Replay(delivered:false)),("altered",Replay(body:full+"!"))}){
    Test(!pair.Item2.Specific(pair.Item2.outcomes.Single()),"no-credit."+pair.Item1);
    J row=Only(pair.Item2);Test(row.Known() && !row.P("SpecificReceiver").Known() && !row.P("SpecificReceipt").Known(),pair.Item1);
  }
 }
}
