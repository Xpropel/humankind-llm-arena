using J=System.Text.Json.JsonElement;
using System.Text.Json;
using System.Text.Json.Nodes;
using static Source;
internal sealed partial class Trial
{
 sealed record SiteFixture(J[] Orders);
 private Trial(SiteFixture f){path=output=game=load=id="";m=default;calls=tools=views=[];orders=f.Orders;live=preparation=false;}
 static void OutpostProgressControls(Action<bool,string> check,Func<J,Action<JsonNode>,J> edit){
  void Case(bool b,string k)=>check(b,"site-followup."+k);
  J Data(object p)=>JsonSerializer.SerializeToElement(p);
  string StampAt(int f,int delta=0)=>DateTimeOffset.UnixEpoch.AddSeconds(f*4+delta).ToString("O");
  J View(int t,int f,int o,int tile,int? goal,bool further,int mp){
   J Actor(int id,int at,int unit,int? dst,bool resume,int mov,bool auto)=>Data(new{ArmyGuid=id,OwnerEmpireIndex=0,
    TileIndex=at,Column=at%76,Row=at/76,TerritoryIndex=9,IsAutoExplore=auto,IsLocked=false,IsRetreating=false,
    GoToDestinationTileIndex=dst,MovementSpeed=4,UnitsTotalCount=1,
    OwnCondition=new{OwnRosterVerified=true,IsLockedByBattle=false,HasGoToAction=dst.HasValue,CanFurtherGoToAction=resume},
    Units=new[]{new{UnitGuid=unit,MovementRatio=mov/1000f,MovementRatioExact=mov/1000m}}});
   return Data(new{Meta=new{Turn=t,EmpireIndex=0,EmpireGuid=88,WorldWidth=76,WorldHeight=43,BridgeVersion="0.6.20",WorldWrap=true,
     IsAlive=true,GameId="g",LoadId="l",SandboxFrame=f,SeatObservationSequence=o,CapturedAtUtc=StampAt(f)},
    Map=new{HexTilesIncluded=true,ExploredHexTiles=new[]{
      new{TileIndex=tile,Column=tile%76,Row=tile/76,VisibleArmyGuid=1450,VisibilityState="LiveVisible"},
      new{TileIndex=1828,Column=4,Row=24,VisibleArmyGuid=0,VisibilityState=f==138?"LiveVisible":"ExploredFogged"}}},
    UnavailableSections=Array.Empty<string>(),Settlements=Array.Empty<string>(),
    Military=new{OwnArmies=new[]{Actor(687,2116,688,null,false,1000,true),Actor(1450,tile,1449,goal,further,mp,false),
       Actor(1487,2436,1486,null,false,1000,true)}}});
  }
  SimulationWitness Sim(int t,int f,int tile,int? goal,int mp,int member=1449){
   var sim=Data(new{Frame=f+1,Seat=0,TravelReadback=1,EconomicReadback=1,Settlements=Array.Empty<string>(),
    Travel=new[]{new{Id=1450,Viewer=0,Column=tile%76,Row=tile/76,Active=goal.HasValue,Destination=goal,Units=new[]{new{Id=member,Movement=mp}}}},
    Armies=new[]{new{Id=1450,Column=tile%76,Row=tile/76,Units=new[]{member}}}});
   var snapshot=Data(new{Turn=t,Frame=f,Revision=0,DetailSchema=3,TravelReadback=1,CommandReadback=1,BilateralReadback=1,EconomicReadback=1,
    Game="g",Load="l",Tiles=76*43,One=1000,BeganUtc=StampAt(f,-2),Utc=StampAt(f,-1),
    Seats=new[]{new{Seat=0,OwnArmies=new[]{new{Id=1450,TileIndex=tile,Members=new[]{new{Id=member}}}},Simulation=sim}}});
   return new(t,0,f,76,43,1000,sim,Digest(sim.GetRawText()),snapshot);
  }
  // Position is now the listed tile, but the route remains active. A zero
  // flag and a missing native destination cannot prove site or completion.
  void AtGoal(){
   var from=edit(View(28,1454,173,1371,1295,true,1000),n=>n["Military"]!["OwnArmies"]![1]!["State"]="Idle");
   var to=edit(View(28,1458,174,1295,1295,false,0),n=>{
    n["Map"]!["ExploredHexTiles"]![0]!["VisibleArmyGuid"]=0;n["Military"]!["OwnArmies"]![1]!["State"]="Idle";
   });
   var values=Data(new{armyIds="1450",origins="1371"});
   var selection=Data(new{op="continue_routes",armyIds="1450"});
   const string shortText="SUCCESS: The selected routes advanced or ended for 1450. No end-turn order was submitted.";
   const string updated="\n- **Updated this turn** Fame=1234";
   const string full=shortText+"\nOwn routes F1454 -> F1458 | armyId=1450 (3,18) -> (3,17), destination (3,17). "+
     "Own roster at the listed tile. No matching map flag. GoTo remains active. No further step available now. "+
     "Recheck view_panel(tab=\"military\") and map_hex(x=3,y=17) before reissuing. No follow-up action confirmed. All units have 0 movement left.";
   var native=edit(ActionRow("further_actions","OrderFurtherActions","go",values,false),n=>{
     n["Turn"]=28;n["VerificationMessage"]=full[9..];
   });
   var actual=new ActionWitness(28,0,1,6,1458,"further_actions","OrderFurtherActions",values,selection,from,to,full+updated,null){Primary=native};
   var group=Continuations(actual)!;
   Case(group is [{Active:true,AtSite:true,Spent:true,Id:"1450"}] && !RouteRecorded(group[0].Previous,group[0].Current,1295,0,76,43),"listed");
   Case(ContinuationText(full+updated,1454,1458,group)==true && ContinuationText(shortText+updated,1454,1458,group)==null,"both-texts");
   foreach(string key in new[]{"still-active","actor","position","flag","cta","spent","future","frame"}){
    string changed=key switch{"still-active"=>full.Replace("GoTo remains active.","Route ended."),"actor"=>full.Replace("1450","1451"),
     "position"=>full.Replace("(3,18)","(3,17)"),"flag"=>full.Replace("No matching map flag.","Marker matched."),
     "cta"=>full.Replace("map_hex(x=3,y=17)","map_hex(x=4,y=17)"),"spent"=>full.Replace("0 movement","2 movement"),
     "future"=>full+" Outpost complete.",_=>full.Replace("1458","1457")};
    Case(ContinuationText(changed,1454,1458,group)==false,"listed-text-"+key);
   }
   void Bad(Action<JsonNode> mut,string key)=>Case(Continuations(actual with{After=edit(to,mut)})==null,"listed-"+key);
   JsonNode Site(JsonNode n)=>n["Map"]!["ExploredHexTiles"]![0]!;
   JsonNode ActorAt(JsonNode n)=>n["Military"]!["OwnArmies"]![1]!;
   Bad(n=>Site(n)["VisibleArmyGuid"]=1451,"other-flag");
   Bad(n=>Site(n).AsObject().Remove("VisibleArmyGuid"),"missing-flag");
   Bad(n=>Site(n)["VisibilityState"]="ExploredFogged","fog");
   Bad(n=>n["Map"]!["ExploredHexTiles"]!.AsArray().Add(Site(n).DeepClone()),"duplicate-cell");
   Bad(n=>n["Map"]!["ExploredHexTiles"]!.AsArray().Add(new JsonObject{["TileIndex"]=99,["VisibleArmyGuid"]=1450,["VisibilityState"]="LiveVisible"}),"other-position");
   Bad(n=>n["Military"]!["OwnArmies"]![0]!["TileIndex"]=1295,"stack");
   Bad(n=>ActorAt(n)["GoToDestinationTileIndex"]=1371,"new-goal");
   Bad(n=>ActorAt(n)["OwnCondition"]!["CanFurtherGoToAction"]=true,"continuable");
   Bad(n=>ActorAt(n)["OwnCondition"]!["OwnRosterVerified"]=false,"unverified");
   Bad(n=>ActorAt(n)["Units"]![0]!["UnitGuid"]=999,"wrong-member");
   Bad(n=>n["Meta"]!["CapturedAtUtc"]=StampAt(1454),"time");
   Bad(n=>n["Meta"]!["WorldSeed"]=9,"world");
   Bad(n=>n["Meta"]!["EmpireIndex"]=1,"other-seat");
   Case(Continuations(actual with{Before=edit(from,n=>Site(n)["VisibleArmyGuid"]=0)})==null,"listed-origin");
   SimulationWitness NativeAt(bool later,Action<JsonNode>? bad=null){
    var initial=later?Sim(28,1458,1295,1295,0):Sim(28,1454,1371,1295,1000);
    var projection=edit(initial.Actual,n=>{
      n["RouteTimeReadback"]=1;n["Armies"]![0]!["State"]="Idle";
      var leg=n["Travel"]![0]!;
      if(later){leg["Destination"]=null;leg["FinalNodeTurn"]=null;leg["ActionStart"]=null;}
      else{leg["FinalNodeTurn"]=1;leg["ActionStart"]=0;}
      bad?.Invoke(n);
    });
    var scope=edit(initial.Snapshot,n=>n["Seats"]![0]!["Simulation"]=JsonNode.Parse(projection.GetRawText()));
    return initial with{Actual=projection,Snapshot=scope,NativeSha256=Digest(projection.GetRawText())};
   }
   var first=NativeAt(false);var last=NativeAt(true);
   var answer=ContinuationTarget(actual,first,last);
   Case(answer is {State:"ContextOnly",Evidence:"ListedTileActiveWithoutNativeDestination"} &&
      ExplainPriorMarch(actual,first,last,answer)==null,"listed-context");
   void Miss(Action<JsonNode> mut,string key)=>Case(ContinuationTarget(actual,first,NativeAt(true,mut)).State=="Unavailable","listed-source-"+key);
   Miss(n=>n["Travel"]![0]!["Destination"]=1390,"conflict");
   Miss(n=>n["Travel"]![0]!["Destination"]=1295,"different-case");
   Miss(n=>n["Travel"]![0]!.AsObject().Remove("Destination"),"absent");
   Miss(n=>n["Travel"]![0]!["FinalNodeTurn"]=1,"turn");
   Miss(n=>n["Travel"]![0]!["ActionStart"]=0,"start");
   Miss(n=>n["Travel"]![0]!["Active"]=false,"inactive");
   Miss(n=>n["Travel"]![0]!["Viewer"]=1,"wrong-viewer");
   Miss(n=>n["Travel"]![0]!["Units"]![0]!["Movement"]=1000,"mp");
   Miss(n=>n["Armies"]![0]!["Units"]![0]=23,"roster");
   Miss(n=>n["Armies"]![0]!["Row"]=18,"tile");
   Miss(n=>n["Frame"]=1458,"publication");
   Case(ContinuationTarget(actual,first,last with{Snapshot=edit(last.Snapshot,n=>n["BeganUtc"]=StampAt(1454))}).State=="Unavailable","listed-overlap");
   Case(ContinuationTarget(actual,first,last with{Snapshot=edit(last.Snapshot,n=>n["Utc"]=StampAt(1458,1))}).State=="Unavailable","listed-late");
   Case(ContinuationTarget(actual,first,last with{NativeSha256=Digest("unrelated")}).State=="Unavailable","listed-sha");
   Case(ContinuationTarget(actual,NativeAt(false,n=>n["Travel"]![0]!["Destination"]=1400),last).State=="Unavailable","listed-initial");
   (string Effect,string Reply) Result(string body,string ticket,bool delivered=true,Action<JsonNode>? mutate=null){
    var command=edit(native,n=>n["VerificationMessage"]=ticket[9..]);
    var tool=Data(new{ToolName="army_upkeep",ToolCallId="go",ReceiptId="receiptgo",Turn=28,EmpireIndex=0,Round=6,
     OrderRows=1,VerifiedActions=1,PendingVerification=false,Succeeded=true,ProviderCallSequence=178,ArgumentsJson=selection.GetRawText(),
     Delivery=new{Schema=1,InputFrame=1454,ReturnedFrame=1458,InputObservation=173,ReturnedObservation=174,
        InputCapturedAtUtc=StampAt(1454),ReturnedCapturedAtUtc=StampAt(1458),BodyChars=body.Length,BodySha256=Digest(body)}});
    if(mutate!=null)tool=edit(tool,mutate);
    var trial=new Trial(new SiteFixture([command]));
    if(delivered)trial.siteReceiptCalls[tool]=182;
    trial.CheckContinuation(actual with{Primary=command,Body=body},tool);
    return (trial.checks.First().Status,trial.checks.FirstOrDefault(k=>k.Stage=="FeedbackFacts")?.Status??"");
   }
   Case(Result(shortText+updated,shortText)==("Match","RouteSummaryOnly"),"listed-old");
   Case(Result(full+updated,full)==("Match","Match"),"listed-new");
   Case(Result(full,full,false)==("Match","Unverified"),"listed-not-sent");
   Case(Result(full,shortText)==("Match","Unverified"),"listed-wrong-ticket");
   Case(Result(full,full,true,n=>n["Delivery"]!["BodySha256"]=Digest("wrong"))==("Match","Unverified"),"listed-digest");
   Case(Result(full,full,true,n=>n["Delivery"]!["InputObservation"]=172).Effect=="UnboundContinuation","listed-time-mismatch");
   Case(Result(full,full,true,n=>n["ToolCallId"]="other").Effect=="UnboundContinuation","listed-action-mismatch");
  }
  AtGoal();
  ContinuationSiteControls(check,edit);
  var start=View(22,138,40,2133,null,false,1000);var post=View(22,143,41,2057,1828,false,0);
  var opening=View(23,576,78,2057,1828,true,1000);var prior=Sim(22,143,2057,1828,0);var open=Sim(23,576,2057,1828,1000);
  var pre=View(23,679,94,2057,1828,true,1000);var end=View(23,689,95,1981,1828,false,0);
  var aa=Sim(23,679,2057,1828,1000);var bb=Sim(23,689,1981,1828,0);
  var args=Data(new{armyId="1450",mode="move",x=4,y=24,convertIntoCity=false,maxTurns=8});
  var p=Data(new{armyGuid="1450",tileIndex="1828",convertIntoCity="false",maxTurns="8"});
  J ActionRow(string kind,string type,string name,J parameters,bool pending)=>Data(new{
    ActionId=name,ToolCallId=name,ReceiptId="receipt"+name,ActionType=kind,OrderType=type,
    Turn=pending?22:23,EmpireIndex=0,Round=pending?8:6,SubPhaseIndex=1,Parameters=parameters,
    Succeeded=true,OrderResponse="Valid",PostOrderResponse="Valid",PostOrderResponseValue=1,IsTimeout=false,
    EngineFailureFlags=Array.Empty<string>(),FailureCode="",Outcome=pending?"PendingOrUnverified":"Applied",OutcomeKind=pending?2:1});
  var order=ActionRow("goto_and_settle","OrderGoToAndSettle","initial",p,true);
  var c=new ActionWitness(22,0,1,8,143,"goto_and_settle","OrderGoToAndSettle",p,args,start,post,"",null){Primary=order};
  var edge=SiteRoute(c)!;
  Case(edge is {Army:"1450",From:2133,At:2057,Target:1828,Previous:-1} && RouteToSiteReadback(c,edge,Sim(22,138,2133,null,1000),prior),"origin");
  string sent=edge.Reply;
  var tool=Data(new{ToolName="found_outpost",ToolCallId="initial",ReceiptId="receiptinitial",ProviderCallSequence=32,
    Turn=22,EmpireIndex=0,Round=8,OrderRows=1,Delivery=new{Schema=1,BodyChars=sent.Length,BodySha256=Digest(sent)}});
  var row=new TravelToSite(order,order,tool,sent,null);
  string header="[Own settlement requests at F576. A route or arrival does not prove settlement. A site alone cannot establish which order created it.]";
  string line="T22 army 1450, requested (4,24), current (5,27): InTransit.";
  const string advice=" Target in fog. Current site conditions unknown. Do not repeat this found_outpost order while active. Continuation listed at F576. Before continue_routes refresh view_panel(tab=\"military\") for the full current armyIds.";
  string hash=Digest(opening.GetRawText());
  var signal=SiteStartAt(opening,23,0,576,hash,"1450",1828)!;
  string? ParseLine(params string[] lines)=>OutpostLine(opening,Participant149(opening,"1450"),signal,1828,lines);
  Case(signal is {Sight:"ExploredFogged",ActorVisible:true,OwnStatus:null} && ParseLine(header,line)=="InTransit","current");
  Case(ParseLine(header,line+advice)=="InTransitWithAdvice","future");
  Case(ParseLine(line)==null && ParseLine(header,line,line)==null && ParseLine(header,line,header)==null &&
       ParseLine(header,"other",line)==null && ParseLine(header,line+" Founded.")==null,"framing");
  Case(ParseLine(header.Replace("576","577"),line)==null && ParseLine(header,line.Replace("1450","1451"))==null &&
       ParseLine(header,line.Replace("4,24","4,25"))==null && ParseLine(header,line.Replace("5,27","6,27"))==null,"identity");
  Case(ParseLine(header,line+advice.Replace("576","679"))==null && ParseLine(header,line+advice.Replace("current armyIds","armyIds=1450"))==null,"no-stale");
  var q=Data(new{armyIds="1450",origins="2057"});
  var later=ActionRow("further_actions","OrderFurtherActions","continued",q,false);
  var call=Data(new{Turn=23,EmpireIndex=0,Round=1,SubPhaseIndex=1,PhaseKind="Interactive",CallSequence=78});
  const string text="SUCCESS: The selected routes advanced or ended for 1450. No end-turn order was submitted.\nOwn routes F679 -> F689 | armyId=1450 (5,27) -> (5,26), destination (4,24). Route still active, destination not reached. All units have 0 movement left.";
  var witness=new ActionWitness(23,0,1,6,689,"further_actions","OrderFurtherActions",q,Data(new{armyIds="1450",op="continue_routes"}),
      pre,end,text,null){Primary=later};
  var direct=ContinuationTarget(witness,aa,bb);
  var proof=direct with{Pre=Digest("pre"),Post=Digest("post"),NativeBefore=aa.NativeSha256,NativeAfter=bb.NativeSha256,
     ExistingMarch=ExplainPriorMarch(witness,aa,bb,direct)};
  Case(proof is {State:"Match",Evidence:"OwnRouteContinuationAndMovement",ExistingMarch:[{Selection:"Continue",EndState:"Active",MatchedReceipt:"OwnRouteDetails"}]},"independent");
  var before=new Observation(23,0,679,"AsOf",true,0,0,0,0);var after=before with{Frame=689};
  var x=new Outcome(23,0,6,93,0,"further_actions","army_upkeep",689,"Match","Match","Match","FullBody",true,1,1,0,679,before,after);

  Trial Make(J[]? actions=null,bool deliver=true){
   var run=new Trial(new SiteFixture(actions??[order,later]));
   run.RememberAttempt(order,tool,1,0,1,sent,null);
   run.NoteArmyOpening(opening,23,0,576,hash);
   run.NoteOutpostStart(opening,23,0,576,hash);
   if(deliver)run.NoteOutpostStart(opening,23,0,576,hash,call,[header,line]);
   run.directByView[hash]=open;run.directByView[proof.Pre!]=aa;run.directByView[proof.Post!]=bb;
   run.directTargets.Add((x,proof));run.byAction[(23,0,"continued")]=[x];return run;
  }
  J Inspect(Trial run){
   run.ReviewSiteFollowup(row,edge,prior,true);
   return run.outpostProgress.Count==1?Data(run.outpostProgress[0]):default;
  }
  var observed=Inspect(Make());

  // Single own route. Its pre-view has an AsOf observer, its post-view only a delayed one.
  var emptyFlag=edit(end,n=>n["Map"]!["ExploredHexTiles"]![0]!["VisibleArmyGuid"]=0);
  var sub=witness with{After=emptyFlag};
  var bridge=Data(new{Turn=23,EmpireIndex=0,Round=6,SubPhaseIndex=1,ToolName="army_upkeep",ProviderCallSequence=93,
    OrderRows=1,VerifiedActions=1,PendingVerification=false,Succeeded=true,ToolCallId="continued",ReceiptId="receiptcontinued",
    ArgumentsJson=sub.Args.GetRawText(),Delivery=new{Schema=1,InputFrame=679,ReturnedFrame=689,InputObservation=94,ReturnedObservation=95,
    InputCapturedAtUtc=StampAt(679),ReturnedCapturedAtUtc=StampAt(689),BodyChars=text.Length,BodySha256=Digest(text)}});
  J Envelope(int seq,int round)=>Data(new{Turn=23,EmpireIndex=0,SubPhaseIndex=1,Round=round,CallSequence=seq,CallIndexWithinTurn=round,
    Succeeded=true,ParseSucceeded=true,HttpStatusCode=200,WireMatches=true,StreamRequested=false,SseChunkCount=0,
    RequestedModel="test",ServedModel="test"});
  var emit=Envelope(93,6);var receive=Envelope(95,7);
  var batch=Data(new{messages=new object[]{new{role="assistant",tool_calls=new[]{new{id="one"},new{id="two"},new{id="continued"},new{id="four"}}},
    new{role="tool",tool_call_id="continued"},new{role="tool",tool_call_id="two"},
    new{role="tool",tool_call_id="one"},new{role="tool",tool_call_id="four"}}});
  var noScope=new TargetAssessment("Unavailable","NoScopedSimulationPair",proof.Pre,proof.Post);
  var observedOnly=x with{NativePaired=false,After=after with{Clock="AfterCapture"}};
  var moment=Stamp(emptyFlag.P("Meta"),"CapturedAtUtc")!.Value;
  var delayed=bb with{Snapshot=edit(bb.Snapshot,n=>{
    n["BeganUtc"]=moment.AddMilliseconds(8).ToString("O");n["Utc"]=moment.AddTicks(596025).ToString("O");})};
  var diagnostic=AfterView(delayed.Snapshot,emptyFlag.P("Meta"),delayed,"AfterCapture")!;
  Trial Own(ActionWitness? c=null,J? op=null,Outcome? record=null,TargetAssessment? assessment=null,
       J? recv=null,J? echo=null,bool immediate=true,bool repeat=false,bool late=true,J[]? actions=null){
    var w=c??sub;var row=op??bridge;var outc=record??observedOnly;var result=assessment??noScope;
    var tr=Make(actions);tr.directByView.Remove(proof.Post!);if(late)tr.laterByView[proof.Post!]=diagnostic;
    tr.RememberAttempt(later,row,1,0,1,w.Body,w.Delivery);
    tr.byAction[(23,0,"continued")]=[outc];tr.directTargets[0]=(outc,result);
    J target=recv??receive;J[] stream=immediate?[emit,target]:[emit,Envelope(94,7),target];
    tr.NoteSiteRecipient(row,emit,target,stream,[Data(new{ToolCallId="one"}),Data(new{ToolCallId="two"}),row,Data(new{ToolCallId="four"})],echo??batch);
    tr.NoteSitePlayerStep(later,row,w,result);
    if(repeat)tr.NoteSitePlayerStep(later,row,w,result);
    return tr;
  }
  J Step(Trial t)=>Inspect(t).List("Steps").Single();
  bool Unknown(Trial t)=>Step(t).S("State")=="OtherOrUnboundAction";
  bool Unsent(Trial t){
    var z=Step(t);return z.S("State")=="OwnRosterInTransit" && !z.B("SpecificReceipt") && !z.At("OwnViews.Receiver").Known();
  }
  var player=Own();
  var expectedOwn=Step(player);var details=expectedOwn.P("OwnViews");
  Case(expectedOwn.S("State")=="OwnRosterInTransit" && expectedOwn.I("Call")==93 && expectedOwn.I("Tile")==1981 &&
    expectedOwn.I("Frame")==689 && expectedOwn.B("SpecificReceipt") && details.I("Receiver")==95,"roster-only");
  Case(details.I("FromFrame")==679 && details.I("FromTile")==2057 && details.I("FromObservation")==94 &&
    details.I("ToObservation")==95 && details.S("FromFlag")=="Matched" && details.S("ToFlag")=="ExplicitZero","separate-flags");
  Case(details.S("BeforeClock")=="AsOf" && details.S("AfterClock")=="AfterCapture" &&
    details.S("Independent")=="NoScopedSimulationPair" && details.P("DirectCredit").ValueKind==JsonValueKind.False &&
    !ConfirmedTarget(player.directTargets.Single()) && !Timed(observedOnly.Before,observedOnly.After),"no-credit");
  Case(details.S("DelayedTravel")=="LaterSameArmyAndGoal" && details.I("StartDelayMs")==8 && details.P("FinishDelayMs").D()==59.6025m,"delayed-clock");
  Case(Step(Own(witness)).At("OwnViews.ToFlag").Value()=="Matched","matching-flag");
  Case(Step(Own(late:false)).At("OwnViews.DelayedTravel").Value()=="NotCompared","unavailable-detail");
  var unobserved=Own();
  var idxPre=Data(new{Sha256=proof.Pre,SandboxFrame=679});var idxEnd=Data(new{Sha256=proof.Post,SandboxFrame=689});
  Check[] baseline=[new("ExecutionPair",23,0,6,689,"further_actions","Match","",""),
    new("OrderReceipt",23,0,6,-1,"further_actions","Match","",""),new("OrderReceipt",23,0,6,689,"further_actions.Execution","Match","",""),
    new("ActionFrames",23,0,6,689,"further_actions","Match","","")];
  Case(unobserved.DirectResult(sub,idxPre,idxEnd,baseline)==noScope &&
    unobserved.DirectResult(sub,idxPre,idxEnd,baseline[..3]).State=="Unbound","real-direct-rule");
  Case(!observed.List("Steps").Single().P("OwnViews").Known() && unobserved.checks.Count==0,"sidecar-only");
  Case(Unknown(Own(repeat:true)) && Unknown(Own(assessment:noScope with{Evidence="NoTravelChannel"})) &&
    Unknown(Own(assessment:noScope with{State="Mismatch"})),"ambiguous-or-other");
  Case(Unknown(Own(record:observedOnly with{After=after with{Clock="SamplingOverlap"}})) &&
    Unknown(Own(record:observedOnly with{Before=before with{Clock="AfterCapture"}})) &&
    Unknown(Own(record:observedOnly with{NativePaired=true})),"other-clock");
  Case(Unknown(Own(record:observedOnly with{Acknowledged="Missing"})) &&
    Unknown(Own(record:observedOnly with{State="Mismatch"})) && Unknown(Own(record:observedOnly with{Issues=1})),"wrong-outcome");
  Case(Unknown(Own(op:edit(bridge,n=>n["Delivery"]!["ReturnedFrame"]=690))) &&
    Unknown(Own(op:edit(bridge,n=>n["Delivery"]!["InputObservation"]=93))) &&
    Unknown(Own(op:edit(bridge,n=>n["Delivery"]!["InputCapturedAtUtc"]=StampAt(677)))),"clock-binding");
  Case(Unknown(Own(op:edit(bridge,n=>n["ReceiptId"]="unrelated"))) &&
    Unknown(Own(op:edit(bridge,n=>n["ArgumentsJson"]="{}"))) &&
    Unknown(Own(op:edit(bridge,n=>n["ProviderCallSequence"]=94))),"receipt-binding");
  Case(Unknown(Own(sub with{Primary=edit(later,n=>n["ActionId"]="other")})) &&
    Unknown(Own(sub with{Parameters=edit(q,n=>n["origins"]="2100")})) &&
    Unknown(Own(sub with{Args=edit(sub.Args,n=>n["armyIds"]="1450,687")})),"order-identity");
  bool InvalidAfter(Action<JsonNode> mutate)=>Unknown(Own(sub with{After=edit(emptyFlag,mutate)}));
  Case(InvalidAfter(n=>n["Map"]!["ExploredHexTiles"]![0]!["VisibleArmyGuid"]=687) &&
    InvalidAfter(n=>n["Map"]!["ExploredHexTiles"]![0]!.AsObject().Remove("VisibleArmyGuid")) &&
    InvalidAfter(n=>n["Map"]!["ExploredHexTiles"]![0]!["VisibilityState"]="ExploredFogged"),"conflicting-or-unknown-flag");
  Case(InvalidAfter(n=>n["Map"]!["ExploredHexTiles"]!.AsArray().Add(JsonSerializer.SerializeToNode(
    new{TileIndex=2060,Column=8,Row=27,VisibilityState="LiveVisible",VisibleArmyGuid=1450}))) &&
    InvalidAfter(n=>n["Map"]!["ExploredHexTiles"]!.AsArray().Add(n["Map"]!["ExploredHexTiles"]![0]!.DeepClone())),"elsewhere-or-duplicate");
  Case(InvalidAfter(n=>n["Military"]!["OwnArmies"]![1]!["Units"]![0]!["UnitGuid"]=999) &&
    InvalidAfter(n=>n["Military"]!["OwnArmies"]![1]!["OwnCondition"]!["OwnRosterVerified"]=false) &&
    InvalidAfter(n=>n["Military"]!["OwnArmies"]![1]!["GoToDestinationTileIndex"]=1830),"changed-roster-or-goal");
  Case(InvalidAfter(n=>n["Meta"]!["LoadId"]="elsewhere") && InvalidAfter(n=>n["Meta"]!["EmpireIndex"]=1) &&
    InvalidAfter(n=>n["Settlements"]!.AsArray().Add(JsonSerializer.SerializeToNode(new{TileIndex=1828}))),"bad-scope");
  Case(Unknown(Own(sub with{Before=edit(pre,n=>n["Map"]!["ExploredHexTiles"]![0]!["VisibleArmyGuid"]=0)})),"pre-marker");
  Case(Unsent(Own(recv:edit(receive,n=>n["EmpireIndex"]=1))) && Unsent(Own(recv:edit(receive,n=>n["Succeeded"]=false))) &&
       Unsent(Own(recv:edit(receive,n=>n["SubPhaseIndex"]=2))) && Unsent(Own(immediate:false)),"no-immediate-receiver");
  Case(Unsent(Own(echo:edit(batch,n=>n["messages"]![1]!["tool_call_id"]="other"))) &&
    Unsent(Own(op:edit(bridge,n=>n["Delivery"]!["BodySha256"]=Digest("other")))),"no-exact-body");
  Case(Unsent(Own(sub with{Body=text.Replace("1450","1451")})) &&
    Unsent(Own(sub with{Delivery="LastBatch"},record:observedOnly with{Receipt="LastBatch",Returned="LastBatch"})) &&
    Unsent(Own(record:observedOnly with{Returned="Mismatch"})),"unverified-feedback");
  var wrong=Own();wrong.directByView[proof.Post!]=bb;Case(Unknown(wrong),"dual-clock");
  wrong=Own();wrong.laterByView[proof.Post!]=diagnostic with{Sampled=moment.AddMilliseconds(110)};
  Case(Unknown(wrong),"stale-detail");
  wrong=Own();wrong.laterByView[proof.Post!]=diagnostic with{Observation=delayed with{Actual=edit(delayed.Actual,n=>n["Travel"]![0]!["Destination"]=1700)}};
  Case(Unknown(wrong),"altered-readback");
  wrong=Own();wrong.outpostStarts[order]=signal with{Captured=Stamp(pre.P("Meta"),"CapturedAtUtc")};
  Case(Unknown(wrong),"prior-clock");
  Case(Unsent(Own(recv:edit(receive,n=>n["CallIndexWithinTurn"]=8))) &&
       Unsent(Own(echo:edit(batch,n=>n["messages"]!.AsArray().RemoveAt(4)))) &&
       Unsent(Own(echo:edit(batch,n=>n["messages"]![2]!["tool_call_id"]="continued"))),"four-tool-batch");
  Case(Unknown(Own(record:observedOnly with{Before=before with{ProjectionDifferences=1}})) &&
       Unknown(Own(record:observedOnly with{After=observedOnly.After! with{SimulationDifferences=1}})),"observed-conflicts");
  Case(Unknown(Own(op:edit(bridge,n=>n["PendingVerification"]=true))) &&
       Unknown(Own(op:edit(bridge,n=>n["VerifiedActions"]=0))) && Unknown(Own(op:edit(bridge,n=>n["OrderRows"]=2))),"tool-preconditions");
  // Even an intact digest cannot certify a wrong goal, a claim of arrival, or an incomplete route line.
  bool WrongText(string t){
   var current=edit(bridge,n=>{n["Delivery"]!["BodyChars"]=t.Length;n["Delivery"]!["BodySha256"]=Digest(t);});
   return Unsent(Own(sub with{Body=t},op:current));
  }
  Case(WrongText(text.Replace("(4,24)","(4,25)")) && WrongText(text.Replace("1450","1451")) &&
       WrongText(text.Split('\n')[0]) && WrongText(text.Replace("Route still active, destination not reached.","At destination, route ended.")),"wrong-content-valid-hash");
  var noBridge=Own();noBridge.byAction[(23,0,"continued")]=[observedOnly,observedOnly];
  Case(Unknown(noBridge),"ambiguous-action");
  var beforeAgain=Own();beforeAgain.directByView[proof.Pre!]=Sim(23,679,2057,1829,1000);
  Case(Unknown(beforeAgain),"contradictory-pre");
  var duplicateReturn=Own();duplicateReturn.RememberAttempt(later,bridge,1,0,1,text,null);
  Case(Unknown(duplicateReturn),"duplicate-attempt");
  var afterOrder=edit(later,n=>{n["ActionId"]="after";n["ReceiptId"]="later";n["Parameters"]!["origins"]="1981";});
  var stopHere=Own(actions:[order,later,afterOrder]);
  // The player-only step is terminal for this diagnostic, even if another order follows.
  Case(ActsOnSite(afterOrder,"1450",1828) && Step(stopHere).S("State")!="ContinuedInTransit","no-native-chain");

  Case(observed.S("Origin")=="PendingOrUnverified" && observed.I("OpeningReceiver")==78 &&
    observed.B("SameTargetActive") && observed.S("Site")=="NoOwnSiteObserved" && observed.S("Sight")=="ExploredFogged","bound");
  Case(observed.List("Steps").ToArray() is [var step] && step.I("Call")==93 && step.I("Tile")==1981 &&
    step.I("Frame")==689 && step.S("State")=="ContinuedInTransit" && step.B("SpecificReceipt"),"progress");
  Case(observed.I("OpeningTile")==2057 && observed.B("OpeningCanFurtherGoToAction") &&
       observed.P("OpeningMinMovementRatio").D()==1 && observed.S("OriginWarning")=="Match","observations");
  Case(OpeningAllowance(Participant149(opening,"1450"),Sim(23,576,2057,1828,999),edge)==null,"opening-mp");
  var beforeReceipt=Make();
  beforeReceipt.outpostStarts[order]=signal with{Receiver=99,Signal="InTransit"};
  Case(Inspect(beforeReceipt).List("Steps").Single().S("State")=="OtherOrUnboundAction","before-inbox");
  var duplicate=edit(order,z=>{z["ActionId"]="dupe";z["ReceiptId"]="dupe";});
  var ambiguous=Inspect(Make([duplicate,order,later]));
  Case(!ambiguous.B("UniquePendingSelection") && !ambiguous.P("OpeningReceiver").Known() &&
       !ambiguous.List("Steps").Any(),"duplicate-selection");
  var declined=Make(deliver:false);
  declined.NoteOutpostStart(opening,23,0,576,hash,edit(call,z=>z["EmpireIndex"]=2),[header,line]);
  Case(!Inspect(declined).P("OpeningReceiver").Known(),"other-seat");
  var wrongPhase=Make(deliver:false);
  wrongPhase.NoteOutpostStart(opening,23,0,576,hash,edit(call,z=>z["SubPhaseIndex"]=2),[header,line]);
  Case(!Inspect(wrongPhase).P("OpeningReceiver").Known(),"wrong-phase");
  var badView=Make(deliver:false);
  badView.NoteOutpostStart(opening,23,0,576,Digest("unrelated"),call,[header,line]);
  Case(!Inspect(badView).P("OpeningReceiver").Known(),"different-view");
  var badPin=edit(opening,n=>n["Map"]!["ExploredHexTiles"]![0]!["VisibleArmyGuid"]=0);
  Case(SiteStartAt(badPin,23,0,576,hash,"1450",1828) is {ActorVisible:false},"missing-flag");
  var obscured=edit(opening,n=>n["Map"]!["ExploredHexTiles"]![0]!["VisibilityState"]="ExploredFogged");
  Case(SiteStartAt(obscured,23,0,576,hash,"1450",1828) is {ActorVisible:false},"missing-sight");
  var silent=Inspect(Make(deliver:false));
  Case(silent.B("SameTargetActive") && !silent.P("OpeningReceiver").Known() &&
       silent.List("Steps").Single().B("SpecificReceipt"),"missing-opening-receipt");
  var skipped=Make();skipped.directByView.Clear();
  Case(!Inspect(skipped).Known(),"unclocked");
  skipped=Make();skipped.attemptLinks.Clear();Case(!Inspect(skipped).Known(),"unlinked");
  skipped=Make();skipped.directByView[hash]=Sim(23,576,2057,1828,1000,777);
  Case(!Inspect(skipped).B("SameTargetActive"),"changed-members");
  skipped=Make();skipped.directByView[hash]=Sim(23,576,2057,1830,1000);
  Case(!Inspect(skipped).B("SameTargetActive"),"different-goal");
  skipped=Make();skipped.directByView[hash]=open with{Snapshot=edit(open.Snapshot,n=>n["Load"]="other")};
  Case(!Inspect(skipped).Known(),"load");
  skipped=Make();skipped.directByView[hash]=open with{Actual=edit(open.Actual,n=>n["Frame"]=576)};
  Case(!Inspect(skipped).Known(),"clock");
  skipped=Make();skipped.directByView[hash]=open with{Frame=580};
  Case(!Inspect(skipped).Known(),"opening-frame");
  skipped=Make();skipped.directByView[proof.Post!]=Sim(23,689,1981,1828,0,999);
  Case(Inspect(skipped).List("Steps").Single().S("State")=="OtherOrUnboundAction","late-members");
  skipped=Make();skipped.byAction[(23,0,"continued")]=[x,x];
  Case(Inspect(skipped).List("Steps").Single().S("State")=="OtherOrUnboundAction","ambiguous");
  skipped=Make();skipped.directTargets[0]=(x,proof with{ExistingMarch=null});
  Case(Inspect(skipped).List("Steps").Single().S("State")=="OtherOrUnboundAction","absent-continuation");
  skipped=Make();skipped.directTargets[0]=(x,proof with{ExistingMarch=[proof.ExistingMarch![0] with{MatchedReceipt=null}]});
  var noBody=Inspect(skipped).List("Steps").Single();
  Case(noBody.S("State")=="ContinuedInTransit" && !noBody.B("SpecificReceipt"),"legacy-summary");
  var interrupted=edit(later,n=>{n["ActionId"]="intervening";n["Turn"]=22;});
  var found=Inspect(Make([order,interrupted,later]));
  Case(found.B("InterveningOrder") && !found.List("Steps").Any(),"intervention");
  Case(ActsOnSite(later,"1450",1828) && !ActsOnSite(later,"145",1828) &&
    ActsOnSite(edit(later,n=>n["Parameters"]!["armyIds"]="687,1450"),"1450",1828) &&
    !ActsOnSite(edit(later,n=>n["Parameters"]!["armyIds"]="687,14501"),"1450",1828),"group");
  Case(ActsOnSite(edit(later,n=>n["Parameters"]!["armyIds"]="687,,1451"),"1450",1828),"malformed");
  var cancellation=ActionRow("cancel_army_movement","OrderCancelArmyMovement","cancel",Data(new{armyGuid="1450"}),false);
  var tracked=Make([order,cancellation]);var cancel=x with{Action="cancel_army_movement"};
  tracked.byAction.Clear();tracked.byAction[(23,0,"cancel")]=[cancel];
  var halted=Sim(23,689,2057,null,1000);
  var closed=proof with{Evidence="NativeDestinationClearedPositionAndMovement",ExistingMarch=null,NativeAfter=halted.NativeSha256};
  tracked.directTargets[0]=(cancel,closed);tracked.directByView[proof.Post!]=halted;
  var stop=tracked.NextSiteAction(cancellation,edge,prior,576,2057,32);
  Case(stop is {State:"Cancelled",SpecificReceipt:false},"cancellation");
  tracked.checks.Add(new("RouteCancellation",23,0,6,689,"DestinationPositionAndMovement","Match","bound","bound"));
  Case(tracked.NextSiteAction(cancellation,edge,prior,576,2057,32) is {State:"Cancelled",SpecificReceipt:true},"clear-receipt");
  tracked.directByView[proof.Post!]=bb;
  Case(tracked.NextSiteAction(cancellation,edge,prior,576,2057,32).State=="OtherOrUnboundAction","still-active");
  var known=signal with{Sight="LiveVisible",OwnId="88",OwnStatus="BeingSettled"};
  var active=edit(open.Actual,n=>n["Settlements"]=JsonSerializer.SerializeToNode(new[]{new{Id=88,Column=4,Row=24,Status="BeingSettled"}}));
  Case(LaterOwnSite(known,open with{Actual=active},1828)=="OwnConstructionObserved" &&
    LaterOwnSite(known with{Sight="ExploredFogged"},open with{Actual=active},1828)==null &&
    LaterOwnSite(known,open,1828)==null && LaterOwnSite(signal,open with{Actual=active},1828)==null,"site-start");
  var camp=edit(active,n=>n["Settlements"]![0]!["Status"]="Camp");
  Case(LaterOwnSite(known with{OwnStatus="Camp"},open with{Actual=camp},1828)=="OwnSiteObserved" &&
    LaterOwnSite(known,open with{Actual=camp},1828)==null,"camp");
 }
}
