using J=System.Text.Json.JsonElement;
using System.Text.Json;
using System.Text.Json.Nodes;
using static Source;
internal sealed partial class Trial
{
 sealed record JoinFixture(J[] Actions);
 private Trial(JoinFixture f){path=output=game=load=id="";m=default;tools=calls=views=[];orders=f.Actions;live=preparation=false;}
 static void DeploymentJoinControls(Action<bool,string> check,Func<J,Action<JsonNode>,J> edit){
  void Test(bool ok,string id)=>check(ok,"DeploymentJoin."+id);
  J Data(object x)=>JsonSerializer.SerializeToElement(x);
  string Time(int f,int delta=0)=>DateTimeOffset.UnixEpoch.AddSeconds(10*f+delta).ToString("O");
  J View(bool after){
   int pos=after?2077:2153,f=after?186:178;
   var units=new List<object>{new{ArmyGuid=1362,UnitGuid=1361,BattleUnitGuid=1663,EmpireIndex=1,
      IsVisibleToViewer=true,ViewerTurn=new{},BattleUnitState="Deployed",IsDead=false,IsUndeployed=false,HealthRatio=1,Column=22,Row=27,TileIndex=2074}};
   if(after)foreach(int i in new[]{0,1})units.Add(new{ArmyGuid=1635,UnitGuid=7011+i,BattleUnitGuid=1703+i,EmpireIndex=1,
      IsVisibleToViewer=true,ViewerTurn=new{},BattleUnitState="BeforeBattle",IsDead=false,IsUndeployed=true,HealthRatio=1,Column=-1,Row=-1,TileIndex=-1});
   var own=new{ArmyGuid=1635,OwnerEmpireIndex=1,State=after?"Defending":"Idle",TileIndex=pos,Column=pos%76,Row=pos/76,
     IsLocked=after,OwnCondition=new{IsLockedByBattle=after,OwnRosterVerified=true},UnitsTotalCount=2,Units=new[]{new{UnitGuid=7011},new{UnitGuid=7012}}};
   var battle=new{BattleGuid=1662,AttackerEmpireIndex=3,DefenderEmpireIndex=1,BattleState="Deployment",IsFinished=false,
     CurrentRound=-1,EmpirePlayingIndex=-1,MaximumRoundCount=6,
     ViewerTurn=new{EmpireIndex=1,CurrentTurn=0,ViewerRole="Defender",OwnGroupRole="Defender",BattleState="Deployment",
       OwnContenderVerified=true,RequireManualBattles=true,PlayerControlEnabled=true,DeploymentReady=false,ForceAIControl=false,
       AutoDeploy=false,OwnReserveQueuesComplete=true,OwnReserves=Array.Empty<object>(),VisibleArenaTiles=new[]{2074,2077},
       VisibleReinforcementEdges=new[]{2077}},
     Reinforcements=new[]{new{ArmyGuid=1635,OwnCandidate=true,IsVisibleToViewer=true,IsThirdParty=false,Role="Defender",
        EmpireIndex=1,TileIndex=pos}},
     Report=new{Available=true,SimulationBattleState="Deployment",RoundCount=-1,Units=units}};
   return Data(new{Meta=new{GameId="g",LoadId="l",WorldWidth=76,WorldHeight=43,WorldWrap=true,EmpireIndex=1,EmpireGuid=9,
     SandboxFrame=f,Turn=23,BridgeVersion="0.6.20",SeatObservationSequence=after?83:81,CapturedAtUtc=Time(f),IsAlive=true},
     UnavailableSections=Array.Empty<string>(),Military=new{OwnArmies=new[]{own},ActiveBattles=new[]{battle}}});
  }
  SimulationWitness Sample(bool after,Action<JsonNode>? change=null){
   int pos=after?2077:2153,f=after?186:178;
   var rows=new List<object>{new{Id=1663,State="Deployed",Column=22,Row=27,UnitHealth=1000}};
   if(after)foreach(int i in new[]{0,1})rows.Add(new{Id=1703+i,State="BeforeBattle",Column=-1,Row=-1,UnitHealth=1000});
   var m=Data(new{Seat=1,Frame=f+1,CommandReadback=1,
     Armies=new[]{new{Id=1635,State=after?"Defending":"Idle",Units=new[]{7012,7011},Column=pos%76,Row=pos/76}},
     Battles=new[]{new{Id=1662,State="Deployment",Role="Defender",Round=-1,MaxRound=6,
        Controls=new{Seat=1,Role="Defender",Turn=0,Acting=(bool?)null,Automatic=false,Deployment=false},Units=rows}}});
   if(change!=null)m=edit(m,change);
   var snap=Data(new{Game="g",Load="l",Turn=23,Frame=f,One=1000,Tiles=76*43,Revision=0,DetailSchema=3,
     BeganUtc=Time(f,-2),Utc=Time(f,-1),Seats=new[]{new{Seat=1,Simulation=m}}});
   return new(23,1,f,76,43,1000,m,Digest(m.GetRawText()),snap);
  }
  const string kind="goto_and_join_battle",native="OrderGoToAndJoinBattle";
  var p=Data(new{armyGuid="1635",battleGuid="1662",tileIndex="2077",maxTurns="1",acceptDirectTransition="true"});
  var arg=Data(new{armyId="1635",battleId="1662",x=25,y=27,op="move_reinforce",maxTurns=1,acceptDirectTransition=true});
  const string menu="Own army 1635 joined battle 1662. Options via \u0060battle_command(battleId=\"1662\", action=<move_unit|swap_units|end_deployment>)\u0060.";
  const string detail=" At F186, both new units are BeforeBattle and undeployed. Neither is listed for move_unit, swap_units or deploy_reserve. Recheck view_panel(tab=\"military\",targetId=\"battle:1662:roster\").";
  J Order(string msg)=>Data(new{Turn=23,EmpireIndex=1,Round=7,SubPhaseIndex=1,ReceiptId="receipt",ToolCallId="join",
    ActionId="join",ActionType=kind,OrderType=native,Succeeded=true,IsTimeout=false,OrderResponse="Valid",PostOrderResponse="Valid",
    PostOrderResponseValue=1,FailureCode="",EngineFailureFlags=Array.Empty<int>(),Outcome="Applied",OutcomeKind=1,
    Parameters=p,PathResultStatus="Success",VerificationMessage=msg});
  J Tool(string full)=>Data(new{Turn=23,EmpireIndex=1,Round=7,ToolName="army_upkeep",ToolCallId="join",ReceiptId="receipt",
    ProviderCallSequence=25,OrderRows=1,VerifiedActions=1,Succeeded=true,PendingVerification=false,ArgumentsJson=arg.GetRawText(),
    Delivery=new{Schema=1,InputFrame=178,ReturnedFrame=186,InputObservation=81,ReturnedObservation=83,
    InputCapturedAtUtc=Time(178),ReturnedCapturedAtUtc=Time(186),BodyChars=full.Length,BodySha256=Digest(full)}});
  J Call(int seq,int r)=>Data(new{CallSequence=seq,Round=r,Turn=23,EmpireIndex=1,PhaseKind="Interactive",CallIndexWithinTurn=r,
    SubPhaseIndex=1,RequestedModel="test",ServedModel="test",Succeeded=true,ParseSucceeded=true,HttpStatusCode=200,WireMatches=true,
    StreamRequested=false,SseChunkCount=0});
  var from=Call(25,7);var dest=Call(29,8);var raw=Order(menu);
  var w=new ActionWitness(23,1,1,7,186,kind,native,p,arg,View(false),View(true),"SUCCESS: "+menu,null){Primary=raw};
  var d=DefendingReport(w)!;var a=Sample(false);var b=Sample(true);
  Test(d is {From:2153,Edge:2077,Existing:"1663",Added:["1703","1704"]} && JoinedTransition(w)==null,"different-phase");
  Test(menu.Length==126 && w.Body.Length==135 && menu==DefendingMenu(d) && DefendingWarning(d,186)==detail,"menu");
  Test(DefendingSamples(w,d,a,b),"both-native-sets");
  Trial Replay(string message=menu,bool delivered=true,bool broken=false,bool failed=false,bool gap=false,
      bool duplicate=false,SimulationWitness? sampled=null,Action<JsonNode>? toolEdit=null){
    var order=Order(message);string body="SUCCESS: "+message;var tool=Tool(body);
    if(toolEdit!=null)tool=edit(tool,toolEdit);
    var seen=w with{Primary=order,Body=body,Delivery=delivered?null:"LastBatch"};
    var tr=new Trial(new JoinFixture(duplicate?[order,order]:[order]));
    var group=Enumerable.Range(0,11).Select(i=>i==3?tool:Data(new{ToolCallId="x"+i})).ToArray();
    var batch=new List<object>{new{role="assistant",tool_calls=group.Select(t=>new{id=t.S("ToolCallId")}).ToArray()}};
    batch.AddRange(group.Reverse().Skip(broken?1:0).Select(q=>new{role="tool",tool_call_id=q.S("ToolCallId")}));
    J recv=failed?edit(dest,n=>n["ParseSucceeded"]=false):dest;
    if(delivered)tr.JoinReader(tool,from,recv,gap?[from,Call(27,8),recv]:[from,recv],group,Data(new{messages=batch}));
    tr.RememberAttempt(order,tool,1,0,1,body,seen.Delivery);
    tr.checks.AddRange([new("OrderReceipt",23,1,7,-1,kind,"Match","",""),new("ActionFrames",23,1,7,186,kind,"Match","",""),
      new("ExecutionPair",23,1,7,186,kind,"Match","",""),new("OrderReceipt",23,1,7,186,kind+".Execution","Match","","")]);
    tr.CheckJoined(seen,tool);
    var left=Data(new{Sha256=Digest("pre"),SandboxFrame=178});var right=Data(new{Sha256=Digest("post"),SandboxFrame=186});
    tr.directByView.Add(left.S("Sha256"),a);tr.directByView.Add(right.S("Sha256"),sampled??b);
    var prior=tr.DirectResult(seen,left,right,tr.checks.ToArray());
    tr.RecordDeploymentJoin(order,tool,seen,prior);
    return tr;
  }
  J Only(Trial r)=>r.deploymentJoins.Count==1?Data(r.deploymentJoins.Single()):default;
  var test=Replay();var answer=Only(test);
  Test(answer.I("SpecificReceiver")==29 && answer.S("SpecificReceipt")=="JoinedAndBattleOptions" &&
    !answer.B("UndeployedNoticeDelivered") && !answer.B("DirectCredit") && answer.S("StrategicToBattleMemberLink")=="OwnReportOnly" &&
    !answer.B("NativeMemberMappingCredit") && answer.I("NewMembersDeployed")==0 && answer.S("OriginalRule")=="NoBoundJoin","scope");
  Test(test.checks.Count==6 && test.checks.Skip(4).All(c=>c.Status=="Unconfirmed") && test.outcomes.Count==0,"keeps-scoring");
  Test(Only(Replay(menu+detail)).B("UndeployedNoticeDelivered"),"new-detail");
  foreach(string item in new[]{"F186","BeforeBattle","move_unit","swap_units","deploy_reserve","battle:1662:roster"})
    Test(!Only(Replay(menu+detail.Replace(item,"other"))).P("SpecificReceiver").Known(),"bad-detail."+item.Replace(':','-'));
  Test(!Only(Replay(menu.Replace("1635","1636"))).P("SpecificReceipt").Known(),"wrong-actor");
  Test(!Only(Replay(menu+" Deployed.")).P("SpecificReceipt").Known(),"extra-claim");
  Test(!Only(Replay(delivered:false)).P("SpecificReceiver").Known() && !Only(Replay(broken:true)).P("SpecificReceiver").Known(),"partial");
  Test(!Only(Replay(failed:true)).P("SpecificReceiver").Known() && !Only(Replay(gap:true)).P("SpecificReceiver").Known(),"next-invalid");
  Test(!Only(Replay(duplicate:true)).Known(),"duplicate-action");
  Test(!Only(Replay(toolEdit:n=>n["Delivery"]!["InputObservation"]=80)).Known(),"bad-clock");
  Test(!Only(Replay(toolEdit:n=>n["Delivery"]!["BodySha256"]=Digest("altered"))).P("SpecificReceipt").Known(),"bad-body");
  Test(!Only(Replay(toolEdit:n=>n["ReceiptId"]="unrelated")).Known(),"bad-receipt");
  JsonNode Battle(JsonNode v)=>v["Military"]!["ActiveBattles"]![0]!;
  JsonNode Unit(JsonNode v)=>Battle(v)["Report"]!["Units"]![1]!;
  void Wrong(Action<JsonNode> mutate,string id)=>Test(DefendingReport(w with{After=edit(w.After,mutate)})==null,id);
  Wrong(n=>n["Meta"]!["LoadId"]="other","load");
  Wrong(n=>n["Meta"]!["SandboxFrame"]=178,"frame");
  Wrong(n=>n["Meta"]!["EmpireIndex"]=2,"seat");
  Wrong(n=>n["Military"]!["OwnArmies"]![0]!["Units"]![0]!["UnitGuid"]=6999,"member");
  Wrong(n=>n["Military"]!["OwnArmies"]![0]!["OwnCondition"]!["OwnRosterVerified"]=false,"missing-roster");
  Wrong(n=>Battle(n)["AttackerEmpireIndex"]=1,"sides");
  Wrong(n=>Battle(n)["ViewerTurn"]!["DeploymentReady"]=true,"ready");
  Wrong(n=>Battle(n)["ViewerTurn"]!["OwnReserveQueuesComplete"]=false,"queue");
  Wrong(n=>Battle(n)["Report"]!["Units"]![0]!["UnitGuid"]=999,"old-member");
  Wrong(n=>Battle(n)["Report"]!["Units"]!.AsArray().RemoveAt(1),"missing");
  Wrong(n=>Battle(n)["Reinforcements"]![0]!["IsThirdParty"]=true,"other-side");
  Wrong(n=>Unit(n)["IsDead"]=true,"dead");
  Wrong(n=>Unit(n)["IsVisibleToViewer"]=false,"hidden");
  Wrong(n=>Unit(n)["IsUndeployed"]=false,"deployed");
  Wrong(n=>Unit(n)["BattleUnitState"]="Deploying","reserve");
  Wrong(n=>Unit(n)["TileIndex"]=2077,"edge-as-cell");
  Wrong(n=>Unit(n).AsObject().Remove("TileIndex"),"missing-sentinel");
  Wrong(n=>Unit(n)["UnitGuid"]=7012,"duplicate-member");
  Wrong(n=>Unit(n)["BattleUnitGuid"]=1704,"duplicate-id");
  Wrong(n=>Unit(n)["ArmyGuid"]=9911,"other-army");
  Test(DefendingReport(w with{Args=edit(arg,n=>n["x"]=24)})==null &&
       DefendingReport(w with{Args=edit(arg,n=>n["acceptDirectTransition"]=false)})==null,"selection");
  Test(DefendingReport(w with{Primary=edit(raw,n=>n["PathResultStatus"]="Fail")})==null,"path-failure");
  void Native(Action<JsonNode> mutate,string id)=>Test(!Only(Replay(sampled:Sample(true,mutate))).Known(),"engine."+id);
  Native(n=>n["Armies"]![0]!["Units"]![0]=7009,"strategic");
  Native(n=>n["Armies"]![0]!["Column"]=24,"position");
  Native(n=>n["Battles"]![0]!["Id"]=1663,"battle");
  Native(n=>n["Battles"]![0]!["Controls"]!["Role"]="Attacker","role");
  Native(n=>n["Battles"]![0]!["Controls"]!["Automatic"]=true,"automatic");
  Native(n=>n["Battles"]![0]!["Controls"]!["Deployment"]=true,"completing");
  Native(n=>n["Battles"]![0]!["Units"]![1]!["Column"]=25,"unplaced");
  Native(n=>n["Battles"]![0]!["Units"]![1]!.AsObject().Remove("Column"),"absent-column");
  Native(n=>n["Battles"]![0]!["Units"]![2]!["Id"]=7997,"wrong-member");
  Native(n=>n["Battles"]![0]!["Units"]![2]!["State"]="Deployed","wrong-state");
  Native(n=>n["Battles"]![0]!["Units"]![0]!["UnitHealth"]=998,"old-health");
  Native(n=>n["Battles"]![0]!["Units"]!.AsArray().RemoveAt(2),"partial");
  Native(n=>n["Frame"]=186,"published-frame");
  Test(!DefendingSamples(w,d,a,b with{NativeSha256=Digest("other")}),"foreign-hash");
  Test(!DefendingSamples(w,d,a,b with{Snapshot=edit(b.Snapshot,n=>n["Utc"]=Time(186,1))}),"late");
  Test(!DefendingSamples(w,d,a,b with{Snapshot=edit(b.Snapshot,n=>n["BeganUtc"]=Time(178))}),"overlap");
 }
}
