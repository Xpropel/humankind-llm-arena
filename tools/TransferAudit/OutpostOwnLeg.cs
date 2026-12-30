using J=System.Text.Json.JsonElement;
using System.Text.Json;
using static Source;
internal sealed partial class Trial
{
 // Narrow diagnostic for a single selected, still active army. Do not promote a late
 // observer sample, a missing map flag, or a received text to a direct target pair.
 sealed record OwnLeg(int FromFrame,int FromObservation,int FromTile,int ToObservation,string FromFlag,string ToFlag,
   string BeforeClock,string AfterClock,double? StartDelayMs,double? FinishDelayMs,string DelayedTravel,
   string Independent,bool DirectCredit,int? Receiver);
 sealed record OwnLegCandidate(TargetAssessment Pair,int Call,int Before,int After,int Observation,int NextObservation,
   DateTimeOffset First,DateTimeOffset Last,string Army,int From,int To,int Target,string[] Members,
   string Flag,int? Receiver);
 readonly Dictionary<J,int> siteReceiptCalls=[];
 readonly Dictionary<J,OwnLegCandidate?> sitePlayerSteps=[];

 // CompareMessages has validated this exact request and the echoed tool arguments.
 // Require the immediate successful call in the same subphase and a contiguous tool block too.
 void NoteSiteRecipient(J tool,J source,J receiver,J[] stream,J[] issued,J doc){
  int input=source.I("CallSequence"),seen=receiver.I("CallSequence");
  if(input<=0 || seen<=input || tool.I("ProviderCallSequence")!=input ||
     source.I("CallIndexWithinTurn")<0 || receiver.I("CallIndexWithinTurn")!=source.I("CallIndexWithinTurn")+1 ||
     tool.I("Turn")!=source.I("Turn") || tool.I("EmpireIndex")!=source.I("EmpireIndex") ||
     tool.I("Round")!=source.I("Round") || receiver.I("Round")!=source.I("Round")+1 || !Valid(source) || !Valid(receiver) ||
     source.I("SubPhaseIndex")<=0 || source.I("Turn")<=0 || source.I("EmpireIndex")<0 ||
     new[]{"Turn","EmpireIndex","SubPhaseIndex"}.Any(k=>source.I(k)!=receiver.I(k)) ||
     stream.FirstOrDefault(x=>x.I("CallSequence")>input).I("CallSequence")!=seen ||
     issued.Count(x=>x.Equals(tool))!=1 || !ContiguousToolResults(doc,issued,1))return;
  if(!siteReceiptCalls.TryAdd(tool,seen))siteReceiptCalls[tool]=-1;
 }

 // Preserve a zero on exactly one visible cell as an absent flag. A hidden cell,
 // omitted flag, a flag at another location or a different flag is not this case.
 static string? SiteMarker(J v,J unit,OutpostStart view){
  if(view.ActorVisible)return "Matched";
  var cells=v.P("Map").List("ExploredHexTiles").ToArray();
  if(cells.Where(c=>c.I("TileIndex")==unit.I("TileIndex")).Take(2).ToArray() is not [var exact] ||
     exact.S("VisibilityState")!="LiveVisible" || exact.I("Column")!=unit.I("Column") ||
     exact.I("Row")!=unit.I("Row") || exact.P("VisibleArmyGuid").Value()!="0" ||
     cells.Any(c=>c.S("VisibilityState")=="LiveVisible" && c.P("VisibleArmyGuid").Value()==unit.P("ArmyGuid").Value()))return null;
  return "ExplicitZero";
 }

 // Called only with the two hash-verified action views. Keep no text or view object.
 void NoteSitePlayerStep(J order,J tool,ActionWitness w,TargetAssessment ev){
  ObserveContinuationRosters(order,tool,w,ev);
  var p=w.Before.P("Meta");var q=w.After.P("Meta");int f=p.I("SandboxFrame");
  if(ev is not {State:"Unavailable",Evidence:"NoScopedSimulationPair",Pre:{Length:64},Post:{Length:64},NativeBefore:null,NativeAfter:null} ||
     ev.Pre.Same(ev.Post) || !AttemptIds(order,tool,w.Phase,0,1) || !tool.B("Succeeded") ||
     tool.I("VerifiedActions")!=1 || tool.P("PendingVerification").ValueKind!=JsonValueKind.False ||
     w.Args.ValueKind!=JsonValueKind.Object || tool.S("ArgumentsJson").Trim()!=w.Args.GetRawText() || tool.S("ToolName")!="army_upkeep" || order.S("Outcome")!="Applied" ||
     order.S("ActionId")!=w.Primary.S("ActionId") || w.Primary.I("OutcomeKind")!=1 ||
     order.I("Turn")!=w.T || order.I("EmpireIndex")!=w.Seat || order.I("Round")!=w.Round ||
     !OrderedPairs(order.P("Parameters"),w.Parameters) || !DraftCancellationClock(tool,w.Before,w.After) ||
     Stamp(p,"CapturedAtUtc") is not {} begin || Stamp(q,"CapturedAtUtc") is not {} end || begin>=end ||
     Continuations(w) is not [{Active:true,AtSite:false} leg] group)return;
  int target=leg.Previous.I("GoToDestinationTileIndex");
  if(SiteStartAt(w.Before,w.T,w.Seat,f,ev.Pre,leg.Id,target) is not {ActorVisible:true,OwnStatus:null} left ||
     SiteStartAt(w.After,w.T,w.Seat,w.Frame,ev.Post,leg.Id,target) is not {OwnStatus:null} right ||
     SiteMarker(w.After,leg.Current,right) is not {} flag ||
     !directByView.TryGetValue(ev.Pre,out var a) || directByView.ContainsKey(ev.Post) ||
     a.Snapshot.S("Game")!=p.S("GameId") || a.Snapshot.S("Load")!=p.S("LoadId") ||
     a.Width!=p.I("WorldWidth") || a.Height!=p.I("WorldHeight") ||
     !(Stamp(a.Snapshot,"Utc")<=begin) || !TravelStamp(Identified(a.Actual,"Travel",leg.Id),leg.Previous,w.Seat,a.Width,a.Height))return;
  int? receiver=siteReceiptCalls.TryGetValue(tool,out int rc) && rc>tool.I("ProviderCallSequence") &&
     w.Delivery==null && VerifiedBody(tool.P("Delivery"),w.Body)==w.Body &&
     ContinuationText(w.Body,f,w.Frame,group)==true?rc:null;
  if(!sitePlayerSteps.TryAdd(order,new(ev,tool.I("ProviderCallSequence"),f,w.Frame,left.Observation,right.Observation,
     begin,end,leg.Id,leg.Previous.I("TileIndex"),leg.Current.I("TileIndex"),target,Travellers149(leg.Previous),flag,receiver)))
    sitePlayerSteps[order]=null;
 }

 SiteStep? OwnSiteContinuation(J order,Outcome x,TargetAssessment ev,OutpostStart open,
    ActiveSiteRoute route,SimulationWitness origin,int at){
  if(x is not {Tool:"army_upkeep",Action:"further_actions",Ordinal:0,NativePaired:false,
       State:"Match",Acknowledged:"Match",Issues:0,EffectChecks:1,
       Before:{Clock:"AsOf",SimulationAligned:true} head,After:{Clock:"AfterCapture",SimulationAligned:true} tail} ||
     order.S("OrderType")!="OrderFurtherActions" || head.Turn!=x.Turn || head.Seat!=x.Seat || head.Frame!=x.InputFrame ||
     tail.Turn!=x.Turn || tail.Seat!=x.Seat || tail.Frame!=x.Frame || AllDifferences(head)!=0 || AllDifferences(tail)!=0 ||
     !sitePlayerSteps.TryGetValue(order,out var leg) || leg==null || !ReferenceEquals(ev,leg.Pair) ||
     leg.Before!=x.InputFrame || leg.After!=x.Frame || leg.Call!=x.Sequence ||
     leg.Army!=route.Army || leg.Target!=route.Target || leg.From!=at || !leg.Members.SequenceEqual(route.Units) ||
     open.Frame>=leg.Before || open.Observation>=leg.Observation || !(open.Captured<leg.First) ||
     !attemptLinks.TryGetValue(order,out var links) || links is not [{Slot:0,Count:1} link] ||
     link.Call!=x.Sequence || link.Digest!=Digest(order.S("ReceiptId")) ||
     !directByView.TryGetValue(ev.Pre!,out var a) || directByView.ContainsKey(ev.Post!) ||
     !NextSampleScope(origin,a) || !(Stamp(a.Snapshot,"BeganUtc")>open.Captured) ||
     a.Frame!=leg.Before || !EmptyOwnAnchor(a,route.Target) ||
     !SameSiteArmy(a,route,leg.From,true))return null;
  double? start=null,finish=null;
  if(laterByView.TryGetValue(ev.Post!,out var late)){
   var b=late.Observation;
   if(late.Captured!=leg.Last || late.Began<=late.Captured || late.Sampled<late.Began ||
      late.Sampled-late.Captured>TimeSpan.FromMilliseconds(100) || b.Snapshot.I("Revision")!=0 ||
      Stamp(b.Snapshot,"BeganUtc")!=late.Began || Stamp(b.Snapshot,"Utc")!=late.Sampled ||
      !NextSampleScope(origin,b) || b.Frame!=leg.After || !SameSiteArmy(b,route,leg.To,true) ||
      !EmptyOwnAnchor(b,route.Target))return null;
   start=(late.Began-late.Captured).TotalMilliseconds;finish=(late.Sampled-late.Captured).TotalMilliseconds;
  }
  int? receiver=FullyReturned(x) && link.State=="ExactToolBody" && x.FeedbackChecks==1?leg.Receiver:null;
  return new("OwnRosterInTransit",x.Sequence,x.Frame,leg.To,receiver.HasValue,new(leg.Before,leg.Observation,leg.From,
    leg.NextObservation,"Matched",leg.Flag,head.Clock,tail.Clock,start,finish,
    start.HasValue?"LaterSameArmyAndGoal":"NotCompared","NoScopedSimulationPair",false,receiver));
 }
}
