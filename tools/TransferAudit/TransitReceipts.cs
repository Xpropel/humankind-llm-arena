using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
 // Separate route commitment from destination arrival. Keep neither the request nor a copy of its text.
 sealed record TransitEcho(int Issued,int Received,int Round,int Tools,bool Immediate,string ActionSha,string ReceiptSha);
 sealed record TransitLeg(string Army,int From,int To,int Target,int Members,string Change);
 sealed record TransitFact(int Phase,string ActionSha,string ReceiptSha,TransitLeg? Leg,TransitEcho? Echo,bool ExplicitWarning,OffClockMove? OffClock=null);
 readonly HashSet<int> transitProviders=[];
 readonly Dictionary<J,TransitEcho> transitEchoes=[];
 readonly Dictionary<TargetAssessment,TransitFact> transitProofs=new(ReferenceEqualityComparer.Instance);

 // CompareMessages has validated both requests, the selected call and its typed result block.
 static TransitEcho? TransitRecipient(J c,J receiver,J tool,J[] stream,int size,string body){
  int from=c.I("CallSequence"),next=receiver.I("CallSequence");
  if(size<1 || from<1 || next<=from || c.I("SubPhaseIndex")<0 || receiver.I("Round")<=c.I("Round") ||
     from!=tool.I("ProviderCallSequence") || tool.I("Round")!=c.I("Round") ||
     new[]{"Turn","EmpireIndex","SubPhaseIndex"}.Any(k=>receiver.I(k)!=c.I(k)) ||
     tool.I("Turn")!=c.I("Turn") || tool.I("EmpireIndex")!=c.I("EmpireIndex") ||
     VerifiedBody(tool.P("Delivery"),body)!=body || string.IsNullOrWhiteSpace(body))return null;
  bool immediate=stream.FirstOrDefault(x=>x.I("CallSequence")>from).I("CallSequence")==next &&
      receiver.I("Round")==c.I("Round")+1;
  return new(from,next,receiver.I("Round"),size,immediate,Digest(tool.S("ToolCallId")),Digest(tool.S("ReceiptId")));
 }

 static bool TransitPosted(ActionWitness w,J order,J tool,Check[] facts,DeliveryLink? link){
  string id=order.S("ActionId");
  return w.Kind=="move_army" && w.Order=="OrderGoTo" && tool.S("ToolName")==w.Kind &&
    order.S("Outcome")=="Applied" && order.S("ActionType")==w.Kind && order.S("OrderType")==w.Order &&
    w.Primary.S("ActionId")==id && tool.S("ToolCallId")==id && w.Primary.S("ActionType")==w.Kind &&
    w.Primary.S("OrderType")==w.Order && w.Primary.I("OutcomeKind")==1 &&
    w.T==order.I("Turn") && w.Seat==order.I("EmpireIndex") && w.Round==order.I("Round") &&
    Dispatched(order) && SuccessfulOrder(order) && SuccessfulOrder(w.Primary) &&
    AttemptIds(order,tool,w.Phase,0,1) && link is {Slot:0,Count:1} &&
    link.Call==tool.I("ProviderCallSequence") && link.Digest==Digest(tool.S("ReceiptId")) &&
    link.State==AttemptReturn(tool.P("Delivery"),w.Body,w.Delivery) &&
    facts.Where(z=>z.Stage is "OrderReceipt" or "ExecutionPair" or "ActionFrames").All(z=>
       z.Status=="Match" && z.Turn==w.T && z.Seat==w.Seat && z.Round==w.Round) &&
    facts.Count(z=>z.Stage=="OrderReceipt")==2 &&
    facts.Count(z=>z.Stage=="ExecutionPair" && z.Key==w.Kind && z.Frame==w.Frame && z.Status=="Match")==1 &&
    facts.Count(z=>z.Stage=="ActionFrames" && z.Key==w.Kind && z.Frame==w.Frame && z.Status=="Match")==1;
 }

 // Reuse the sealed AsOf witness pair and the same own-order endpoints. Also require the
 // selected members in both engine lists, with their exact movement allowances.
 static TransitLeg? TransitMotion(ActionWitness w,TargetAssessment proof,SimulationWitness a,SimulationWitness b){
  if(proof is not {State:"InTransit",Evidence:"ConfirmedRouteOnly",Pre:{Length:64},Post:{Length:64}} ||
     proof.Pre.Same(proof.Post) || proof.NativeBefore!=a.NativeSha256 || proof.NativeAfter!=b.NativeSha256 ||
     !WitnessPair(a,b,w.T,w.Seat,w.Before.P("Meta").I("SandboxFrame"),w.Frame) ||
     a.Snapshot.S("Game")=="" || a.Snapshot.S("Load")=="" || a.Snapshot.S("Game")!=b.Snapshot.S("Game") ||
     a.Snapshot.S("Load")!=b.Snapshot.S("Load") || Stamp(w.Before.P("Meta"),"CapturedAtUtc") is not {} t0 ||
     !(Stamp(b.Snapshot,"BeganUtc")>t0) || ReadMovePair(w) is not {Active:true} pair ||
     !int.TryParse(w.Parameters.S("tileIndex"),out int target))return null;
  string id=pair.Id;
  J Endpoint(J view,SimulationWitness s){
   var own=view.P("Military").List("OwnArmies").Single(x=>x.P("ArmyGuid").Value()==id);
   var leg=Identified(s.Actual,"Travel",id);var army=Identified(s.Actual,"Armies",id);
   var ids=own.List("Units").Select(x=>x.P("UnitGuid").Value()).Order().ToArray();
   if(TravelVersion(s.Snapshot)!=1 || s.Actual.I("TravelReadback")!=1 || s.Snapshot.I("Frame")!=s.Frame || s.Snapshot.I("Turn")!=w.T ||
      s.Snapshot.I("Revision")<0 || s.Snapshot.I("One")!=s.Scale || s.Snapshot.I("Tiles")!=(long)s.Width*s.Height ||
      Stamp(s.Snapshot,"BeganUtc") is not {} start || Stamp(s.Snapshot,"Utc") is not {} end || start>end ||
      !(end<=Stamp(view.P("Meta"),"CapturedAtUtc")) || Digest(s.Actual.GetRawText())!=s.NativeSha256 ||
      s.Snapshot.List("Seats").Where(k=>k.I("Seat")==w.Seat).ToArray() is not [var who] ||
      !who.P("Simulation").Known() || Digest(who.P("Simulation").GetRawText())!=s.NativeSha256 ||
      s.Actual.List("Armies").Any(other=>other.P("Id").Value()!=id &&
          other.List("Units").Any(u=>ids.Contains(u.Value()))) ||
      s.Actual.List("Travel").Any(other=>other.P("Id").Value()!=id &&
          other.List("Units").Any(u=>ids.Contains(u.P("Id").Value()))) ||
      !ExactSite(army,own,s.Width,s.Height) || !ids.SequenceEqual(army.List("Units").Select(x=>x.Value()).Order()) ||
      !ids.SequenceEqual(leg.List("Units").Select(x=>x.P("Id").Value()).Order()))return default;
   foreach(var unit in leg.List("Units")){
    var shown=own.List("Units").Single(u=>u.P("UnitGuid").Value()==unit.P("Id").Value());
    if(NativeDecimal(unit.P("Movement"),s.Scale)!=shown.P("MovementRatioExact").D())return default;
   }
   return own;
  }
  var first=Endpoint(w.Before,a);var last=Endpoint(w.After,b);
  if(!first.Known() || !last.Known() ||
     IndependentRoute(a.Actual,b.Actual,first,last,id,w.Seat,a.Width,a.Height,target)!="ConfirmedRouteOnly")return null;
  int old=first.I("GoToDestinationTileIndex");
  return new(id,first.I("TileIndex"),last.I("TileIndex"),target,first.I("UnitsTotalCount"),
     old<0?"Selected":old==target?"ExistingRouteAdvanced":"Redirected");
 }

 static bool TransitWarning(ActionWitness w,J tool,Check[] facts){
  bool One(string key)=>facts.Count(c=>c.Stage=="FeedbackFacts" && c.Key=="move_army."+key &&
    c.Status=="Match" && c.Turn==w.T && c.Seat==w.Seat && c.Round==w.Round && c.Frame==w.Frame)==1;
  if(w.Delivery!=null || ReadMovePair(w) is not {Active:true} pair ||
    !new[]{"RouteSelected","Army","Position","OwnOrderPair"}.All(One) ||
    facts.Any(c=>c.Stage=="FeedbackFacts" && c.Status!="Match") || !MovePairReceipt(w,tool,pair))return false;
  string verified=w.Primary.S("VerificationMessage");
  return verified.Split('\n')[0].Contains("Arrival is unconfirmed.",StringComparison.Ordinal) &&
     verified.EndsWith("\n"+pair.Text,StringComparison.Ordinal) && w.Body.Contains("SUCCESS: "+verified,StringComparison.Ordinal);
 }

 void RecordTransit(ActionWitness w,J order,J tool,TargetAssessment target,int start){
  var facts=checks.Skip(start).ToArray();
  if(target.State!="InTransit" && !facts.Any(x=>x.Stage=="GameEffect" && x.Key=="move_army.Position" &&
       x.Status=="InTransit"))return;
  if(!attemptLinks.TryGetValue(order,out var links) || links is not [var link] ||
     !TransitPosted(w,order,tool,facts,link) ||
     tools.Count(s=>s.I("Turn")==w.T && s.I("EmpireIndex")==w.Seat &&
       s.S("ReceiptId")==order.S("ReceiptId"))!=1 ||
     orders.Count(a=>a.I("Turn")==w.T && a.I("EmpireIndex")==w.Seat &&
       (a.S("ActionId")==order.S("ActionId") || a.S("ReceiptId")==order.S("ReceiptId")))!=1)return;
  string id=Digest(order.S("ActionId"));
  var leg=target.Pre!=null && target.Post!=null && directByView.TryGetValue(target.Pre,out var a) &&
      directByView.TryGetValue(target.Post,out var b)?TransitMotion(w,target,a,b):null;
  var echo=link.State=="ExactToolBody" && transitEchoes.TryGetValue(tool,out var sent) && sent.Issued==link.Call &&
      sent.ActionSha==id && sent.ReceiptSha==link.Digest?sent:null;
  bool warning=echo!=null && TransitWarning(w,tool,facts);
  var own=warning && echo is {Immediate:true} && leg==null
      ? ObservedTransitOutsideClock(w,tool,target,facts):null;
  transitProofs[target]=new(w.Phase,id,link.Digest,leg,echo,warning,own);
  if(warning && leg!=null && echo is {Immediate:true} && PlainOfferTicket(w.Primary))
   NoteMovePost(tool,target,leg,w.Before,w.After);
  if(warning && echo is {Immediate:true} && leg is {Change:"Selected"} &&
     ReadRetreatingMove(w,order,tool,target,leg,facts) is {} row &&
     !retreatReads.TryAdd(target,row))retreatReads[target]=null;
 }

 // The existing deferred report remains authoritative for later observations. Never count
 // an operator sample or a new opening as delivery of the issuing tool.
 object TransitSummary(J deferred){
  var rows=directTargets.Where(k=>k.Order.Action=="move_army" &&
          (k.Order.State=="InTransit" || k.Evidence.State=="InTransit")).Select(k=>{
   var x=k.Order;var t=transitProofs.GetValueOrDefault(k.Evidence);
   bool posted=t!=null && x.Acknowledged=="Match";
   var leg=posted && x.State=="InTransit" && x.NativePaired && Timed(x.Before,x.After) &&
       x.Before?.SimulationAligned==true && x.After?.SimulationAligned==true?t?.Leg:null;
   var echo=posted && x.Receipt=="FullBody" && t?.Echo is {} e &&
       transitProviders.Contains(e.Issued) && transitProviders.Contains(e.Received)?e:null;
   bool explicitNotice=echo!=null && FullyReturned(x) && t!.ExplicitWarning;
   var own=explicitNotice && echo is {Immediate:true} && echo.Issued==x.Sequence &&
       echo.Round==x.Round+1 && x.State=="InTransit" && !x.NativePaired && x.Ordinal==0 &&
       x.Before is {Clock:"AsOf",SimulationAligned:true,SimulationDifferences:0} left &&
       x.After is {SimulationAligned:true,SimulationDifferences:0} right &&
       left.Turn==x.Turn && right.Turn==x.Turn && left.Seat==x.Seat && right.Seat==x.Seat &&
       left.Frame==x.InputFrame && right.Frame==x.Frame && t?.OffClock is {} detail &&
       right.Clock==detail.EndClock ? detail:null;
   bool changed=leg!=null && leg.Change!="ExistingRouteAdvanced";
   var later=leg!=null && deferred.List("Rows").Where(v=>v.I("Turn")==x.Turn && v.I("Seat")==x.Seat &&
       v.I("Round")==x.Round && v.I("Frame")==x.Frame && v.S("Army")==leg.Army &&
       v.I("RequestedTile")==leg.Target).Take(2).ToArray() is [var hit]?hit:default;
   // Only explicit false clears this gate. Missing, null and string "false" do not.
   var barrier=later.P("Intervening").ValueKind;
   bool clear=barrier==System.Text.Json.JsonValueKind.False;
   string? status=later.Known()?later.S("Status"):null;
   bool located=status is "AtRequestedTile" or "RouteStillActive" or "ElsewhereOrRouteChanged";
   if(located && !clear)status=barrier==System.Text.Json.JsonValueKind.True?"InterveningOrder":"UnboundContinuationGroup";
   var observer=clear && status=="NoNextOpening"?later.P("OperatorFollowup"):default;
   return new{x.Turn,x.Seat,x.Round,x.Sequence,x.Ordinal,Phase=t?.Phase,x.InputFrame,x.Frame,ActionSha=t?.ActionSha,ReceiptSha=t?.ReceiptSha,
     AcceptedPost=posted,ActiveUnarrived=leg!=null,Leg=leg,ChangedRoute=changed,OwnOutsideClock=own,
     FullBodyReceiver=echo==null?null:new{echo.Received,echo.Round,echo.Tools,echo.Immediate},ExplicitUnarrivedReceipt=explicitNotice,ConfirmedNewOrChangedWithNextReceipt=changed &&
       explicitNotice && echo!.Immediate,PreviousTerminalVerdict=x.State,x.Issues,
     CleanFramePair=x.Issues==0 && VerifiedPair(x.Before,x.After),ExclusionFree=ZeroExclusions(x.Before,x.After),
     LaterObservation=status,NextOpening=clear && located?later.At("OpeningJourney.Observation").Value():"",
     OperatorOnly=observer.Known()?new{Samples=observer.I("Samples"),OffClock=observer.I("OffClock"),
       SameRoute=observer.I("SameRoute"),AllMatch=observer.B("AllMatch")}:null};
  }).ToArray();
  return new{DiagnosticOnly=true,Scope="Accepted orders, active routes and actual same-phase receipts only. No destination credit. Follow-up observations are not a model request.",
    Eligible=rows.Length,Accepted=rows.Count(x=>x.AcceptedPost),Active=rows.Count(x=>x.ActiveUnarrived),
    WithExplicitWarning=rows.Count(x=>x.ExplicitUnarrivedReceipt),ChangedWithImmediateReceipt=rows.Count(x=>x.ConfirmedNewOrChangedWithNextReceipt),Rows=rows};
 }
}
