using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;
internal sealed partial class Trial
{
 // Independent diagnostic. The original OrderGoToAndSettle never earns settlement or arrival credit here.
 sealed record OutpostStart(int Turn,int Seat,int Frame,int Observation,string Hash,string Sight,
   string? OwnStatus,string? OwnId,bool ActorVisible,int? Receiver=null,string? Signal=null,DateTimeOffset? Captured=null);
 sealed record SiteStep(string State,int? Call=null,int? Frame=null,int? Tile=null,bool SpecificReceipt=false,
   [property:System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] OwnLeg? OwnViews=null);
 readonly Dictionary<J,OutpostStart> outpostStarts=[];
 readonly List<object> outpostProgress=[];

 static OutpostStart? SiteStartAt(J v,int t,int seat,int frame,string hash,string army,int target){
  var m=v.P("Meta");int w=m.I("WorldWidth"),h=m.I("WorldHeight");
  if(t<=0 || seat<0 || frame<0 || !m.B("IsAlive") || m.P("WorldSeed").Known() ||
     m.I("Turn")!=t || m.I("EmpireIndex")!=seat || m.I("SandboxFrame")!=frame ||
     m.I("SeatObservationSequence")<=0 || Stamp(m,"CapturedAtUtc")==null ||
     w<=0 || h<=0 || (long)w*h>int.MaxValue || target<0 || target>=w*h || !PositiveId(army) ||
     !HasRows(v,"UnavailableSections") || v.List("UnavailableSections").Any() ||
     !HasRows(v,"Settlements") || v.List("Settlements").Any(s=>s.I("TileIndex")<0 || s.I("TileIndex")>=w*h) ||
     !v.P("Map").B("HexTilesIncluded") || !HasRows(v.P("Map"),"ExploredHexTiles"))return null;
  var cells=v.P("Map").List("ExploredHexTiles").ToArray();
  J Cell(int tile)=>cells.Where(z=>z.I("TileIndex")==tile).Take(2).ToArray() is [var c] &&
    c.I("Column")==tile%w && c.I("Row")==tile/w?c:default;
  var actor=Participant149(v,army);var here=Cell(actor.I("TileIndex"));
  bool marked=actor.Known() && KnownPosition(ArmyMark(actor),w,h,seat) &&
    here.S("VisibilityState")=="LiveVisible" && here.P("VisibleArmyGuid").Value()==army &&
    cells.Count(c=>c.S("VisibilityState")=="LiveVisible" && c.P("VisibleArmyGuid").Value()==army)==1;
  string sight=Cell(target).S("VisibilityState") switch{"LiveVisible"=>"LiveVisible","ExploredFogged"=>"ExploredFogged",_=>"Unknown"};
  var spots=v.List("Settlements").Where(s=>s.I("TileIndex")==target).Take(2).ToArray();
  string? status=null,id=null;
  if(spots.Length>0){
   if(spots is not [var site] || sight!="LiveVisible" || site.S("Status") is not ("Camp" or "City" or "BeingSettled") ||
      !ExactSite(site,site,w,h) || !PositiveId(site.P("SettlementGuid").Value()) ||
      v.List("Settlements").Count(s=>s.P("SettlementGuid").Value()==site.P("SettlementGuid").Value())!=1)return null;
   status=site.S("Status");id=site.P("SettlementGuid").Value();
  }
  return new(t,seat,frame,m.I("SeatObservationSequence"),hash,sight,status,id,marked,Captured:Stamp(m,"CapturedAtUtc"));
 }

 // Only compare the current player's independently scoped line inside its generated section.
 // A matching line in a note, a second header or an unrecognised suffix supplies no receipt.
 static string? OutpostLine(J v,J actor,OutpostStart start,int target,string[] lines){
  if(!start.ActorVisible || start.OwnStatus!=null || actor.I("GoToDestinationTileIndex")!=target ||
     !actor.At("OwnCondition.HasGoToAction").Known() || !actor.P("OwnCondition").B("HasGoToAction"))return null;
  string header=$"[Own settlement requests at F{start.Frame}. A route or arrival does not prove settlement. A site alone cannot establish which order created it.]";
  int at=Array.IndexOf(lines,header);
  if(at<0 || lines.Count(s=>s.StartsWith("[Own settlement requests at F",StringComparison.Ordinal))!=1)return null;
  int width=v.P("Meta").I("WorldWidth");if(width<=0)return null;
  string prefix=$"T{start.Turn-1} army {actor.P("ArmyGuid").Value()}, requested ({target%width},{target/width}), current ";
  var selected=lines.Skip(at+1).TakeWhile(x=>x.StartsWith("T",StringComparison.Ordinal) && x.Contains(", requested (",StringComparison.Ordinal))
     .Where(l=>l.StartsWith(prefix,StringComparison.Ordinal)).Take(2).ToArray();
  if(selected is not [var row] || lines.Count(l=>l.StartsWith(prefix,StringComparison.Ordinal))!=1)return null;
  string core=prefix+$"({actor.I("Column")},{actor.I("Row")}): InTransit.";
  if(row==core)return "InTransit";
  var own=v.P("Military").List("OwnArmies").ToArray();
  bool complete=UniquePositive(own.Select(x=>x.P("ArmyGuid").Value())) &&
    own.All(o=>o.I("OwnerEmpireIndex")==start.Seat && IsReadyFlag(o.P("OwnCondition"),"HasGoToAction") &&
      (!o.P("OwnCondition").B("HasGoToAction") || IsReadyFlag(o.P("OwnCondition"),"CanFurtherGoToAction")));
  string resume=!complete?" Check the military panel for current orders.":
      actor.P("OwnCondition").B("CanFurtherGoToAction")
      ? $" Continuation listed at F{start.Frame}. Before continue_routes refresh view_panel(tab=\"military\") for the full current armyIds."
      : $" Continuation not listed at F{start.Frame}.";
  return row==core+(start.Sight=="ExploredFogged"?" Target in fog. Current site conditions unknown.":"")+
      " Do not repeat this found_outpost order while active."+resume?"InTransitWithAdvice":null;
 }

 // Called once on the hash-checked opening, then, when present, on its validated interactive request.
 void NoteOutpostStart(J v,int turn,int seat,int frame,string hash,J call=default,string[]? lines=null){
  foreach(var a in orders.Where(z=>z.I("Turn")==turn-1 && z.I("EmpireIndex")==seat &&
      z.S("ActionType")=="goto_and_settle" && z.S("OrderType")=="OrderGoToAndSettle" && z.S("Outcome")=="PendingOrUnverified")){
   string id=a.At("Parameters.armyGuid").Value();
   if(!int.TryParse(a.At("Parameters.tileIndex").Value(),out int target))continue;
   if(lines==null){
    if(SiteStartAt(v,turn,seat,frame,hash,id,target) is {} start)outpostStarts[a]=start;
   }else if(outpostStarts.TryGetValue(a,out var seen) && seen.Hash==hash && seen.Frame==frame &&
           call.I("Turn")==turn && call.I("EmpireIndex")==seat && call.I("CallSequence")>0 &&
           call.I("SubPhaseIndex")==1 && call.I("Round")==1 && call.S("PhaseKind")=="Interactive" &&
           OutpostLine(v,Participant149(v,id),seen,target,lines) is {} signal)
    outpostStarts[a]=seen with{Receiver=call.I("CallSequence"),Signal=signal};
  }
 }

 static bool ActsOnSite(J a,string army,int tile){
  if(a.S("Outcome") is not ("Applied" or "PendingOrUnverified"))return false;
  var p=a.P("Parameters");
  if(a.S("ActionType")=="further_actions"){
   var ids=p.S("armyIds").Split(',');
   return !UniquePositive(ids) || ids.Contains(army,StringComparer.Ordinal);
  }
  return new[]{"armyGuid","attackerArmyGuid","sourceArmyGuid","targetArmyGuid"}.Any(k=>p.P(k).Value()==army) ||
    a.S("ActionType") is "found_outpost" or "goto_and_settle" && p.S("tileIndex")==tile.ToString();
 }

 static bool EmptyOwnAnchor(SimulationWitness s,int target)=>s.Actual.I("EconomicReadback")==1 &&
   HasRows(s.Actual,"Settlements") && s.Actual.List("Settlements").All(x=>TileOf(x,s)>=0 && TileOf(x,s)!=target);
 static bool SameSiteArmy(SimulationWitness s,ActiveSiteRoute edge,int tile,bool active){
  var travel=Identified(s.Actual,"Travel",edge.Army);var army=Identified(s.Actual,"Armies",edge.Army);
  return s.Actual.I("TravelReadback")==1 && travel.I("Viewer")==s.Viewer &&
     IsReadyFlag(travel,"Active") && travel.B("Active")==active &&
     (active?travel.I("Destination")==edge.Target:travel.P("Destination").ValueKind==JsonValueKind.Null) &&
     tile>=0 && TileOf(travel,s)==tile && TileOf(army,s)==tile &&
     army.List("Units").Select(z=>z.Value()).Order().SequenceEqual(edge.Units) &&
     travel.List("Units").Select(z=>z.P("Id").Value()).Order().SequenceEqual(edge.Units);
 }

 static string? LaterOwnSite(OutpostStart start,SimulationWitness s,int target){
  if(start.OwnId==null)return EmptyOwnAnchor(s,target)?"NoOwnSiteObserved":null;
  if(start.Sight!="LiveVisible" || s.Actual.I("EconomicReadback")!=1 ||
      !HasRows(s.Actual,"Settlements") || s.Actual.List("Settlements").Any(u=>TileOf(u,s)<0) ||
      s.Actual.List("Settlements").Where(u=>TileOf(u,s)==target || u.P("Id").Value()==start.OwnId).Take(2).ToArray() is not [var entry] ||
      entry.P("Id").Value()!=start.OwnId || TileOf(entry,s)!=target || entry.S("Status")!=start.OwnStatus)return null;
  return start.OwnStatus=="BeingSettled"?"OwnConstructionObserved":"OwnSiteObserved";
 }

 // A compact in-transit signal does not say how much movement is available.
 static decimal? OpeningAllowance(J actor,SimulationWitness s,ActiveSiteRoute edge){
  var units=actor.List("Units").ToArray();var movement=Identified(s.Actual,"Travel",edge.Army);
  if(units.Length==0 || !Travellers149(actor).SequenceEqual(edge.Units) ||
      !movement.List("Units").Select(u=>u.P("Id").Value()).Order().SequenceEqual(edge.Units))return null;
  decimal low=1;
  foreach(var u in units){
   string member=u.P("UnitGuid").Value();
   if(u.P("MovementRatioExact").D() is not decimal mp || mp is <0 or >1 ||
      u.P("MovementRatio").ValueKind!=JsonValueKind.Number || !u.P("MovementRatio").TryGetSingle(out var shown) ||
      shown!=(float)mp || NativeDecimal(Identified(movement,"Units",member).P("Movement"),s.Scale)!=mp)return null;
   low=Math.Min(low,mp);
  }
  return low;
 }

 static bool NextSampleScope(SimulationWitness origin,SimulationWitness s)=>s.Turn==origin.Turn+1 &&
   s.Viewer==origin.Viewer && s.Frame>origin.Frame && s.Scale==origin.Scale && s.Width==origin.Width && s.Height==origin.Height &&
   s.Snapshot.S("Game")!="" && s.Snapshot.S("Game")==origin.Snapshot.S("Game") &&
   s.Snapshot.S("Load")!="" && s.Snapshot.S("Load")==origin.Snapshot.S("Load") &&
   s.Actual.I("Seat")==s.Viewer && PublishedAt(s.Actual.I("Frame"),s.Frame) &&
   s.Snapshot.I("Turn")==s.Turn && s.Snapshot.I("Frame")==s.Frame && TravelVersion(s.Snapshot)==1 &&
   s.Snapshot.I("One")==s.Scale && s.Snapshot.I("Tiles")==(long)s.Width*s.Height &&
   Stamp(origin.Snapshot,"Utc") is {} prior && Stamp(s.Snapshot,"BeganUtc") is {} begin && begin>prior &&
   Stamp(s.Snapshot,"Utc")>=begin && Digest(s.Actual.GetRawText())==s.NativeSha256 &&
   s.Snapshot.List("Seats").Where(k=>k.I("Seat")==s.Viewer).Take(2).ToArray() is [var side] &&
   side.P("Simulation").Known() && Digest(side.P("Simulation").GetRawText())==s.NativeSha256;

 SiteStep NextSiteAction(J next,ActiveSiteRoute route,SimulationWitness origin,int frame,int at,int previous,OutpostStart? opening=null){
  int t=origin.Turn+1,e=origin.Viewer;string id=next.S("ActionId");
  var unknown=new SiteStep("OtherOrUnboundAction");
  if(next.I("Turn")!=t || next.I("EmpireIndex")!=e || !SuccessfulOrder(next) || next.S("Outcome")!="Applied" ||
     id=="" || orders.Count(a=>a.I("Turn")==t && a.I("EmpireIndex")==e && a.S("ActionId")==id)!=1 ||
     !byAction.TryGetValue((t,e,id),out var tracked) || tracked is not [var x] ||
     x.Turn!=t || x.Seat!=e || x.Round!=next.I("Round") || x.InputFrame<frame || x.Sequence<=previous ||
     x.Action!=next.S("ActionType") || directTargets.Where(z=>ReferenceEquals(z.Order,x)).ToArray() is not [var pair])return unknown;
  if(opening!=null && opening.Frame==frame && pair.Evidence is {State:"Unavailable",Evidence:"NoScopedSimulationPair"})
   return OwnSiteContinuation(next,x,pair.Evidence,opening,route,origin,at)??unknown;
  if(!Timed(x.Before,x.After) || !ConfirmedTarget(pair) ||
     !directByView.TryGetValue(pair.Evidence.Pre!,out var a) || !directByView.TryGetValue(pair.Evidence.Post!,out var b) ||
     a.NativeSha256!=pair.Evidence.NativeBefore || b.NativeSha256!=pair.Evidence.NativeAfter ||
     !WitnessPair(a,b,t,e,x.InputFrame,x.Frame) || !NextSampleScope(origin,a) || !NextSampleScope(origin,b) ||
     !(Stamp(a.Snapshot,"Utc")<Stamp(b.Snapshot,"BeganUtc")) ||
     !EmptyOwnAnchor(a,route.Target) || !SameSiteArmy(a,route,at,true))return unknown;
  var ev=pair.Evidence;
  if(x.Action=="further_actions" && next.S("OrderType")=="OrderFurtherActions" &&
     ev.Evidence=="OwnRouteContinuationAndMovement" && ev.ExistingMarch is {Length:>0} march &&
     march.Where(r=>r.Army==route.Army).Take(2).ToArray() is [var step] &&
     step.Selection=="Continue" && step.Origin==at && step.Previous==route.Target && step.Requested==route.Target &&
     step.Current!=at && EmptyOwnAnchor(b,route.Target)){
   var ids=next.At("Parameters.armyIds").Value().Split(',');
   if(!UniquePositive(ids) || !ids.SequenceEqual(march.Select(k=>k.Army)) ||
      next.At("Parameters.origins").Value()!=string.Join(",",march.Select(k=>k.Origin)) ||
      !SameSiteArmy(b,route,step.Current,step.EndState=="Active"))return unknown;
   string? state=step.EndState switch{"Active" when step.Current!=route.Target=>"ContinuedInTransit",
      "AtTargetEnded" when step.Current==route.Target=>"AtTargetNoOwnSiteObserved",
      "StoppedShort" when step.Current!=route.Target=>"StoppedBeforeSite",_=>null};
   if(state!=null)return new(state,x.Sequence,x.Frame,step.Current,FullyReturned(x) && step.MatchedReceipt=="OwnRouteDetails");
  }
  if(x.Action=="cancel_army_movement" && next.At("Parameters.armyGuid").Value()==route.Army &&
     next.S("OrderType")=="OrderCancelArmyMovement" && ev.Evidence=="NativeDestinationClearedPositionAndMovement" &&
     EmptyOwnAnchor(b,route.Target) && SameSiteArmy(b,route,at,false))
   return new("Cancelled",x.Sequence,x.Frame,at,FullyReturned(x) && checks.Count(c=>c.Stage=="RouteCancellation" &&
     c.Key=="DestinationPositionAndMovement" && c.Turn==t && c.Seat==e && c.Round==x.Round &&
     c.Frame==x.Frame && c.Status=="Match")==1);
  if(x.Action is "found_outpost" or "goto_and_settle" && ev.Evidence=="NewSettlementAndFounder" &&
     next.At("Parameters.tileIndex").Value()==route.Target.ToString())return new("SeparateFoundingOrder",x.Sequence,x.Frame);
  return unknown;
 }

 void ReviewSiteFollowup(TravelToSite row,ActiveSiteRoute route,SimulationWitness prior,bool reported){
  var src=row.Order;int t=src.I("Turn");int seat=src.I("EmpireIndex");int seq=row.Tool.I("ProviderCallSequence");
  if(TraceSiteWarning(row,reported) is not {} trace || !outpostStarts.TryGetValue(src,out var open) ||
     !armyOpenings.TryGetValue((t+1,seat),out var entry) || open.Turn!=t+1 || open.Seat!=seat ||
     open.Frame!=entry.Frame || entry.ViewHash!=open.Hash || !directByView.TryGetValue(open.Hash,out var next) ||
     !NextSampleScope(prior,next) || next.Frame!=open.Frame || entry.Width!=next.Width || entry.Height!=next.Height ||
     LaterOwnSite(open,next,route.Target) is not {} site)return;
  var later=orders.SkipWhile(o=>!o.Equals(src)).Skip(1).Where(o=>o.I("EmpireIndex")==seat &&
     o.I("Turn")<=t+1 && ActsOnSite(o,route.Army,route.Target)).ToArray();
  bool intervened=later.Any(o=>o.I("Turn")<=t);
  var actor=entry.Published.Where(a=>a.P("ArmyGuid").Value()==route.Army).Take(2).ToArray();
  var journey=open.ActorVisible && actor is [var own] && Travellers149(own).SequenceEqual(route.Units)
     ? CompareJourney(prior,next,own,route.Army,route.Target):null;
  bool same=journey is {State:"Match",Observation:"SameRouteActive",Location:{} here} &&
     journey.Destination==route.Target && here!=route.Target && SameSiteArmy(next,route,here,true) && site=="NoOwnSiteObserved";
  bool unique=orders.Count(o=>o.I("EmpireIndex")==seat && o.I("Turn")==t &&
      o.S("ActionType")=="goto_and_settle" && o.S("Outcome")=="PendingOrUnverified" &&
      o.At("Parameters.armyGuid").Value()==route.Army && o.At("Parameters.tileIndex").Value()==route.Target.ToString())==1;
  var allowance=same?OpeningAllowance(actor[0],next,route):null;
  bool? canFurther=same && IsReadyFlag(actor[0].P("OwnCondition"),"CanFurtherGoToAction")?
       actor[0].P("OwnCondition").B("CanFurtherGoToAction"):null;
  int? received=same && !intervened && unique && open.Receiver>seq ? open.Receiver:null;
  var steps=new List<SiteStep>();
  if(same && !intervened && unique){
   int frame=open.Frame,at=journey!.Location!.Value,prev=received??seq;
   foreach(var candidate in later){
    var step=NextSiteAction(candidate,route,prior,frame,at,prev,open);
    steps.Add(step);
    if(step.State!="ContinuedInTransit")break;
    frame=step.Frame!.Value;at=step.Tile!.Value;prev=step.Call!.Value;
   }
  }
  outpostProgress.Add(new{Turn=t,Seat=seat,Sequence=seq,trace.ActionSha,trace.ReceiptSha,route.Army,route.Target,
   Origin="PendingOrUnverified",OriginWarning=trace.WarningStatus,UniquePendingSelection=unique,OpeningTurn=open.Turn,OpeningFrame=open.Frame,OpeningObservation=open.Observation,
   open.Sight,Site=site,Journey=journey?.State=="Match"?journey.Observation:null,SameTargetActive=same,
   OpeningTile=journey?.State=="Match"?journey.Location:null,OpeningCanFurtherGoToAction=canFurther,
   OpeningMinMovementRatio=allowance,OpeningReceiver=received,OpeningLine=received.HasValue?open.Signal:null,InterveningOrder=intervened,Steps=steps});
 }
}
