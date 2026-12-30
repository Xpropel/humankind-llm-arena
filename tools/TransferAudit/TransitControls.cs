using J=System.Text.Json.JsonElement;
using System.Text.Json;
using System.Text.Json.Nodes;
using static Source;

internal sealed partial class Trial
{
 sealed record TransitControl(J[] Orders,J[] Tools);
 Trial(TransitControl fixture){
  path=output=game=load=id="";m=default;calls=views=[];orders=fixture.Orders;tools=fixture.Tools;live=preparation=false;
 }

 static void TransitControls(Action<bool,string> check,Func<J,Action<JsonNode>,J> edit){
  void Case(bool ok,string name)=>check(ok,"transit."+name);
  J Data(object x)=>JsonSerializer.SerializeToElement(x);
  string Clock(int n)=>DateTimeOffset.UnixEpoch.AddSeconds(n).ToString("O");
  J SourceView(int frame,int tile,int? goal){
   var active=goal.HasValue;
   var army=new{ArmyGuid=44,TileIndex=tile,OwnerEmpireIndex=1,Column=tile%10,Row=tile/10,TerritoryIndex=3,
    GoToDestinationTileIndex=goal,IsAutoExplore=false,MovementSpeed=4,UnitsTotalCount=1,
    OwnCondition=new{OwnRosterVerified=true,IsLockedByBattle=false,HasGoToAction=active,CanFurtherGoToAction=false},
    Units=new[]{new{UnitGuid=45,MovementRatioExact=0.5M,MovementRatio=0.5F}}};
   return Data(new{
    Meta=new{Turn=8,EmpireIndex=1,EmpireGuid=111,WorldWidth=10,WorldHeight=6,WorldWrap=true,
      SandboxFrame=frame,SeatObservationSequence=frame,GameId="g",LoadId="l",BridgeVersion="0.6.20",IsAlive=true,CapturedAtUtc=Clock(frame)},
    UnavailableSections=Array.Empty<string>(),Military=new{OwnArmies=new[]{army}},
    Map=new{HexTilesIncluded=true,ExploredHexTiles=new[]{11,12,13}.Select(t=>new{TileIndex=t,Column=t%10,Row=t/10,VisibilityState="LiveVisible"})}
   });
  }
  SimulationWitness Sim(int frame,int tile,int? dst,Action<JsonNode>? alter=null){
   var actual=Data(new{Seat=1,Frame=frame+1,TravelReadback=1,
    Armies=new[]{new{Id=44,Column=tile%10,Row=tile/10,Units=new[]{45}}},
    Travel=new[]{new{Id=44,Viewer=1,Column=tile%10,Row=tile/10,Active=dst.HasValue,Destination=dst,Units=new[]{new{Id=45,Movement=500}}}}});
   if(alter!=null)actual=edit(actual,alter);
   var sample=Data(new{Turn=8,Frame=frame,Game="g",Load="l",Tiles=60,Revision=0,One=1000,DetailSchema=3,
      EconomicReadback=1,BilateralReadback=1,CommandReadback=1,TravelReadback=1,
      BeganUtc=Clock(frame-2),Utc=Clock(frame-1),Seats=new[]{new{Seat=1,Simulation=actual}}});
   return new(8,1,frame,10,6,1000,actual,Digest(actual.GetRawText()),sample);
  }
  var first=SourceView(20,11,null);var last=SourceView(25,11,18);
  var a=Sim(20,11,null);var b=Sim(25,11,18);
  TargetAssessment Proof(SimulationWitness l,SimulationWitness r)=>new("InTransit","ConfirmedRouteOnly",Digest("a"),Digest("b"),l.NativeSha256,r.NativeSha256);
  var result=Proof(a,b);
  var command=Data(new{ActionId="m",ActionType="move_army",OrderType="OrderGoTo",OrderResponse="Valid",PostOrderResponse="Valid",
    Succeeded=true,PostOrderResponseValue=1,IsTimeout=false,FailureCode="",EngineFailureFlags=Array.Empty<string>(),OutcomeKind=1,
    Turn=8,EmpireIndex=1,Round=4,SubPhaseIndex=2,ToolCallId="m",ReceiptId="rec",Outcome="Applied"});
  var w=new ActionWitness(8,1,2,4,25,"move_army","OrderGoTo",Data(new{armyGuid="44",tileIndex="18",maxTurns="2"}),
    Data(new{armyId="44",x=8,y=1,maxTurns=2}),first,last,"",null){Primary=command};
  TransitLeg? Leg(ActionWitness witness,SimulationWitness left,SimulationWitness right)=>
    TransitMotion(witness,Proof(left,right),left,right);
  Case(Leg(w,a,b) is {Army:"44",From:11,To:11,Target:18,Members:1,Change:"Selected"},"queued");
  var redirect=w with{Before=SourceView(20,11,13),After=SourceView(25,12,18)};
  Case(Leg(redirect,Sim(20,11,13),Sim(25,12,18)) is {Change:"Redirected",To:12},"redirect");
  var stationary=w with{Before=SourceView(20,11,13)};
  Case(Leg(stationary,Sim(20,11,13),b) is {Change:"Redirected",From:11,To:11,Target:18},
     "stationary-change-is-an-order");
  Case(Leg(stationary with{Before=edit(stationary.Before,z=>z["Military"]!["OwnArmies"]![0]!["OwnCondition"]!["HasGoToAction"]=false)},
      Sim(20,11,13),b)==null,"stationary-stale-before");
  Case(Leg(stationary,Sim(20,11,13),Sim(25,11,13))==null,"stationary-native-goal-disagrees");
  var basePoint=new TransitPoint(a,new TransitClock("111","0.6.20",true,8,DateTimeOffset.UnixEpoch.AddSeconds(15)),11,null,["45"]);
  Case(!LaterPoint(basePoint,basePoint with {Clock=basePoint.Clock with{Sequence=9,Captured=DateTimeOffset.UnixEpoch.AddSeconds(20)}}),
     "same-frame-later-observation-is-not-new-native-evidence");
  Case(Leg(w with{Before=SourceView(20,11,18)},Sim(20,11,18),b)==null,"unchanged");
  Case(Leg(w with{Before=SourceView(20,11,18),After=SourceView(25,12,18)},Sim(20,11,18),Sim(25,12,18))
        is {Change:"ExistingRouteAdvanced"},"preexisting");
  Case(Leg(w with{After=SourceView(25,18,null)},a,Sim(25,18,null))==null,"arrived");
  Case(Leg(w with{After=SourceView(25,12,null)},a,Sim(25,12,null))==null,"stopped");
  Case(Leg(w,a,Sim(25,11,19))==null && Leg(w,a,Sim(25,11,null))==null,"endpoint");
  Case(Leg(w,a,b with{Frame=24})==null && Leg(w,a,b with{Turn=9})==null && Leg(w,a,b with{Viewer=0})==null,"scope");
  Case(TransitMotion(w,result with{NativeAfter=Digest("bad")},a,b)==null,"digest");
  Case(Leg(w with{After=edit(last,n=>n["Meta"]!["LoadId"]="other")},a,b)==null,"load");
  Case(Leg(w with{Args=edit(w.Args,n=>n["x"]=7)},a,b)==null,"wrong-choice");
  foreach(var (why,mutate) in new (string,Action<JsonNode>)[]{
   ("off-clock",n=>n["Frame"]=25),("missing-end",n=>n["Travel"]![0]!["Destination"]=null),
   ("view",n=>n["Travel"]![0]!["Viewer"]=0),("other-army",n=>n["Armies"]![0]!["Id"]=46),
   ("other-member",n=>n["Armies"]![0]!["Units"]![0]=66),("column",n=>n["Travel"]![0]!["Column"]=5),
   ("changed-member",n=>n["Travel"]![0]!["Units"]![0]!["Id"]=46),("budget",n=>n["Travel"]![0]!["Units"]![0]!["Movement"]=499),
   ("duplicate-travel",n=>n["Travel"]!.AsArray().Add(n["Travel"]![0]!.DeepClone())),
   ("missing-activity",n=>n["Travel"]![0]!["Active"]=null),("no-version",n=>n["TravelReadback"]=null)
  })Case(Leg(w,a,Sim(25,11,18,mutate))==null,why);
  Case(TravelVersion(b.Snapshot)==1 && TravelVersion(b.Actual)<0 && b.Actual.I("TravelReadback")==1,"root-schema");
  Case(Leg(w,a,b with{Snapshot=edit(b.Snapshot,n=>n["TravelReadback"]=null)})==null &&
       Leg(w,a,b with{Snapshot=edit(b.Snapshot,n=>n["CommandReadback"]=null)})==null,"root-missing");
  Case(Leg(w,a,b with{Snapshot=edit(b.Snapshot,n=>n["BeganUtc"]=Clock(20))})==null,"overlap");
  Case(Leg(w,a,b with{Snapshot=edit(b.Snapshot,n=>n["Utc"]=Clock(26))})==null,"late");

  string line="Army `44` queued `MultiTurnGoTo=(8,1)`. No displacement observed for this order. Current MP=`2.0/4.0`; Army remains at `(1,1)` in Terr#3. Arrival is unconfirmed. Check the army next turn.";
  string note=line+"\n"+ReadMovePair(w)!.Text;
  var issued=w with{Body="SUCCESS: "+note,Primary=edit(command,z=>z["VerificationMessage"]=note)};
  J Receipt(string text)=>Data(new{
   ToolName="move_army",ToolCallId="m",ReceiptId="rec",ProviderCallSequence=41,Turn=8,EmpireIndex=1,Round=4,
   Succeeded=true,PendingVerification=false,OrderRows=1,VerifiedActions=1,ArgumentsJson=w.Args.GetRawText(),
   Observation=new{Turn=8,EmpireIndex=1,GameId="g",LoadId="l",ActionIds=new[]{"m"},InputFrame=20,ReturnedFrame=25,
     Input=new{UnavailableSections=Array.Empty<string>()},Returned=new{UnavailableSections=Array.Empty<string>()}},
   Delivery=new{Schema=1,MovePairVersion=1,InputFrame=20,ReturnedFrame=25,InputObservation=20,ReturnedObservation=25,
     InputCapturedAtUtc=Clock(20),ReturnedCapturedAtUtc=Clock(25),BodyChars=text.Length,BodySha256=Digest(text)}});
  var tool=Receipt(issued.Body);
  Check Row(string stage,string key)=>new(stage,8,1,4,25,key,"Match","1","1");
  Check[] facts=[Row("ActionFrames","move_army"),Row("OrderReceipt","move_army"),Row("OrderReceipt","move_army.Execution"),
    Row("ExecutionPair","move_army"),Row("FeedbackFacts","move_army.RouteSelected"),Row("FeedbackFacts","move_army.Position"),
    Row("FeedbackFacts","move_army.Army"),Row("FeedbackFacts","move_army.OwnOrderPair")];
  var link=new DeliveryLink(41,0,1,Digest("rec"),"ExactToolBody");
  Case(TransitPosted(issued,command,tool,facts,link),"accepted");
  Case(!TransitPosted(issued,command,tool,facts,link with{Slot=1}) &&
      !TransitPosted(issued,command,tool,facts,link with{Digest=Digest("other")}),"identity");
  Case(!TransitPosted(issued,command,tool,facts.Skip(1).ToArray(),link) &&
      !TransitPosted(issued,edit(command,z=>z["IsTimeout"]=true),tool,facts,link),"failed");
  Case(TransitWarning(issued,tool,facts),"alert");
  Case(!TransitWarning(issued with{Delivery="LastBatch"},tool,facts) &&
       !TransitWarning(issued,tool,facts[..^1]),"no-detail");
  Case(!TransitWarning(issued,edit(tool,z=>z["Delivery"]!["ReturnedObservation"]=23),facts) &&
       !TransitWarning(issued,edit(tool,z=>z["Delivery"]!["BodySha256"]=Digest("wrong")),facts),"unbound");
  foreach(var (key,find,other) in new[]{("claim","Arrival is unconfirmed.","Arrival is confirmed."),("actor","Army `44`","Army `45`"),
     ("bad-position","(1,1)","(1,2)"),("other-goal","(8,1)","(7,1)"),("no-warning","Arrival is unconfirmed.",""),
     ("extra","Check the army next turn.","Check the army next turn. Army arrived.")}){
   string changed=line.Replace(find,other,StringComparison.Ordinal)+"\n"+ReadMovePair(w)!.Text;
   var different=issued with{Primary=edit(command,z=>z["VerificationMessage"]=changed),Body="SUCCESS: "+changed};
   Case(!TransitWarning(different,Receipt(different.Body),facts),"text-"+key);
  }
  J Call(int seq,int round)=>Data(new{Turn=8,EmpireIndex=1,SubPhaseIndex=2,Round=round,CallSequence=seq});
  var issuer=Call(41,4);var recipient=Call(46,5);
  var echo=TransitRecipient(issuer,recipient,tool,[issuer,recipient],3,issued.Body);
  Case(echo is {Immediate:true,Received:46,Tools:3},"receiver");
  Case(TransitRecipient(issuer,recipient,tool,[issuer,Call(43,5),recipient],3,issued.Body) is {Immediate:false},"gap");
  Case(TransitRecipient(issuer,recipient,tool,[issuer,recipient],3,"") is null &&
       TransitRecipient(issuer,recipient,tool,[issuer,recipient],3,issued.Body+"!") is null,"unseen");
  foreach(string f in new[]{"Turn","EmpireIndex","SubPhaseIndex","Round","CallSequence"})
    Case(TransitRecipient(issuer,edit(recipient,z=>z[f]=0),tool,[issuer,recipient],3,issued.Body)==null,"recipient-"+f);
  var trial=new Trial(new TransitControl([command],[tool]));
  trial.checks.AddRange(facts);
  trial.directByView[result.Pre!]=a;trial.directByView[result.Post!]=b;
  trial.attemptLinks[command]=[link];trial.transitEchoes[tool]=echo!;
  trial.RecordTransit(issued,command,tool,result,0);
  var before=new Observation(8,1,20,"AsOf",true,1,0,0,2);var after=before with{Frame=25};
  var observed=new Outcome(8,1,4,41,0,"move_army","move_army",25,"Match","InTransit","Match","FullBody",true,2,4,1,20,before,after);
  TransitDelayControls(check,w,command,tool,facts,link,echo!,a,b,observed);
  MoveWire280Controls(check,edit);
  ManualMoveControls(check,edit);
  MoveSegmentControls280(check,edit);
  RetreatingRouteControls(check,edit,w,command,tool,facts);
  trial.directTargets.Add((observed,result));
  DeferredGroupControls(check,edit,trial,w.Parameters,SourceView(40,18,null),Sim(40,18,null));
  var existing=Data(new{Rows=new[]{new{Turn=8,Seat=1,Round=4,Frame=25,Army="44",RequestedTile=18,Intervening=false,Status="NoNextOpening",
      OperatorFollowup=new{Samples=8,OffClock=2,SameRoute=6,AllMatch=false}}}});
  J Summary()=>Data(trial.TransitSummary(existing)).List("Rows").Single();
  var noReceiver=Summary();
  Case(noReceiver.B("ActiveUnarrived") && !noReceiver.B("ExplicitUnarrivedReceipt") &&
       noReceiver.P("OperatorOnly").I("SameRoute")==6 && !noReceiver.P("FullBodyReceiver").Known(),"operator-not-delivery");
  trial.transitProviders.UnionWith([41,46]);
  var ok=Summary();
  Case(ok.B("ConfirmedNewOrChangedWithNextReceipt") && !ok.B("CleanFramePair") &&
       !ok.B("ExclusionFree") && !trial.Specific(observed) && !ConfirmedTarget((observed,result)),"no-arrival-credit");
  trial.transitProofs[result]=trial.transitProofs[result] with{Leg=null};
  Case(Summary().B("ExplicitUnarrivedReceipt") && !Summary().B("ConfirmedNewOrChangedWithNextReceipt"),"no-native");
  var saved=trial.transitProofs[result];
  trial.transitProofs[result]=saved with{Leg=new("44",11,12,18,1,"ExistingRouteAdvanced")};
  Case(Summary().B("ActiveUnarrived") && !Summary().B("ChangedRoute") &&
       !Summary().B("ConfirmedNewOrChangedWithNextReceipt"),"advance-not-new");
  trial.transitProofs[result]=saved with{Leg=Leg(w,a,b),Echo=echo! with{Immediate=false}};
  Case(Summary().B("ExplicitUnarrivedReceipt") && !Summary().B("ConfirmedNewOrChangedWithNextReceipt"),"not-immediate");
  trial.transitProofs[result]=saved with{Leg=Leg(w,a,b),ExplicitWarning=false};
  Case(Summary().P("FullBodyReceiver").I("Received")==46 && !Summary().B("ExplicitUnarrivedReceipt") &&
       !Summary().B("ConfirmedNewOrChangedWithNextReceipt"),"whole-vs-warning");
  trial.transitProofs[result]=saved with{Leg=Leg(w,a,b)};
  trial.directTargets[0]=(observed with{Returned="Mismatch"},result);
  Case(Summary().P("FullBodyReceiver").Known() && !Summary().B("ExplicitUnarrivedReceipt"),"inaccurate-delivery");
  trial.directTargets[0]=(observed with{Before=before with{Clock="AfterCapture"}},result);
  Case(!Summary().B("ActiveUnarrived") && !Summary().B("ConfirmedNewOrChangedWithNextReceipt"),"late-does-not-bind");
  trial.directTargets[0]=(observed with{Returned="LastBatch",Receipt="LastBatch"},result);
  Case(Summary().B("ActiveUnarrived") && !Summary().P("FullBodyReceiver").Known() &&
       !Summary().B("ConfirmedNewOrChangedWithNextReceipt"),"last-batch");
  trial.directTargets[0]=(observed,result);
  var laterResult=result with{Post=Digest("two")};
  trial.directTargets.Add((observed with{Frame=31,InputFrame=25},laterResult));
  var pairRows=Data(trial.TransitSummary(existing)).List("Rows").ToArray();
  Case(pairRows.Length==2 && pairRows[0].B("ConfirmedNewOrChangedWithNextReceipt") &&
       !pairRows[1].B("AcceptedPost") && !pairRows[1].P("FullBodyReceiver").Known() &&
       !pairRows[1].P("OperatorOnly").Known(),"no-row-merge");
  bool Collect(J[] replies,J[] orders,TransitEcho next,DeliveryLink proof){
   var temp=new Trial(new TransitControl(orders,replies));
   temp.checks.AddRange(facts);
   temp.attemptLinks[command]=[proof];temp.transitEchoes[tool]=next;
   temp.RecordTransit(issued,command,tool,result,0);
   return temp.transitProofs.TryGetValue(result,out var entry) && entry.Echo!=null;
  }
  Case(!Collect([tool,tool],[command],echo!,link) &&
       !Collect([tool],[command,command],echo!,link),"duplicate-ticket");
  Case(!Collect([tool],[command],echo! with{ActionSha=Digest("wrong")},link) &&
       !Collect([tool],[command],echo! with{ReceiptSha=Digest("different")},link),"wrong-sibling");
  Case(!Collect([tool],[command],echo!,link with{Call=42}) &&
       !Collect([tool],[command],echo!,link with{State="LastBatch"}),"different-attempt");
  J Block(string one,string two)=>Data(new{messages=new object[]{
      new{role="assistant",tool_calls=new[]{new{id="m"},new{id="n"}}},
      new{role="tool",tool_call_id=one},new{role="tool",tool_call_id=two}}});
  J[] group=[tool,edit(tool,k=>k["ToolCallId"]="n")];
  Case(ContiguousToolResults(Block("n","m"),group,1) && !ContiguousToolResults(Block("n","n"),group,1) &&
       !ContiguousToolResults(Block("n","j"),group,1),"batch");
  Case(!TransitPosted(issued,command,tool,[..facts,Row("ExecutionPair","move_army") with{Status="Mismatch"}],link),"conflict");
  Case(Leg(w,a,Sim(25,11,18,z=>z["Travel"]!.AsArray().Add(JsonSerializer.SerializeToNode(
       new{Id=55,Units=new[]{new{Id=45}}}))))==null,"another-formation");

 }
}
