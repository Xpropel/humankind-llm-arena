using J=System.Text.Json.JsonElement;
using System.Text.Json;
using System.Text.RegularExpressions;
using static Source;
internal sealed partial class Trial
{
 // A direct manual attack against a visible minor army, followed by loss
 // of sight. The seat's unique dispatch receipt survives the projection.
 // It is distinct from independent observation of a defender or of damage.
 sealed record FieldStart(string Actor,string Selected,string Battle,int Peer,int Site,int Origin,
     int Width,int Height,int From,int Limit,string[] Members,string[] Participants);
 readonly List<object> fieldOpenings=[];
 static bool FieldFalse(J row,string key)=>row.P(key).ValueKind==JsonValueKind.False;
 static bool FieldNeighbor(int origin,int site,int width,bool wrap){
  if(width<3 || site<0 || origin<0 || origin==site)return false;
  int row=origin/width,dy=Math.Abs(row-site/width);
  long x=origin%width;
  bool At(int delta)=>site%width==(wrap?(x+delta+width)%width:x+delta);
  return dy==0 ? At(1)||At(-1) : dy==1 && (At(0)||At((row&1)==1?1:-1));
 }
 static FieldStart? ReadFieldStart(ActionWitness w)=>ReadDirectField(w,false);
 // The fogged minor and retained major are disjoint. Do not recover an id from a hidden tile.
 static FieldStart? ReadDirectField(ActionWitness w,bool major){
  J p=w.Parameters,a=w.Args,r=w.Primary,l=w.Before.P("Meta"),m=w.After.P("Meta");
  string army=a.S("armyId"),target=a.S("targetId"),receipt=r.S("EngagementReceipt");
  int width=l.I("WorldWidth"),height=l.I("WorldHeight"),count=l.I("NumberOfMajorEmpires"),tile=r.I("SubmittedTargetTile");
  if(w.Kind!="create_battle" || w.Order!="OrderCreateBattle" || w.T<1 || w.Round<1 || w.Phase!=1 ||
     !WholeObject(a,4) || !WholeObject(p,3) || a.S("mode")!="direct" || !FieldFalse(a,"useInstantResolve") ||
     !PositiveId(army) || !PositiveId(target) || army==target || p.S("attackerArmyGuid")!=army ||
     p.S("targetGuid")!=target || p.S("useInstantResolve")!="false" || !SuccessfulOrder(r) || !UniqueKeys(r) ||
     r.S("ActionId")=="" || r.S("ActionType")!=w.Kind || r.S("OrderType")!=w.Order || r.I("OutcomeKind")!=1 ||
     r.S("SubmittedTargetKind")!="Army" || r.P("SubmittedVisibleSettlement").Known() || r.P("PathResultStatus").Known() ||
     !Guid.TryParseExact(receipt,"N",out var token) || token==Guid.Empty || token.ToString("N")!=receipt ||
     w.Seat<0 || w.Seat>=count || count<2 || width<3 || height<1 || (long)width*height>int.MaxValue ||
     tile<0 || tile>=width*height || !IsReadyFlag(l,"WorldWrap") || l.I("SandboxFrame")<0 ||
     l.I("SandboxFrame")>=w.Frame || m.I("SandboxFrame")!=w.Frame || l.I("SeatObservationSequence")<=0 ||
     l.I("SeatObservationSequence")>=m.I("SeatObservationSequence") || !(Stamp(l,"CapturedAtUtc")<Stamp(m,"CapturedAtUtc")) ||
     l.S("GameId")=="" || l.S("LoadId")=="" || l.S("BridgeVersion")=="" || JoinedNumber(l.P("EmpireGuid"))=="" ||
     new[]{"GameId","LoadId","EmpireGuid","WorldWrap","BridgeVersion"}.Any(k=>!SameData(l.P(k),m.P(k))))return null;
  bool Cell(J row,int at)=>at>=0 && at<width*height && row.I("TileIndex")==at && row.I("Column")==at%width && row.I("Row")==at/width;
  var force=w.Before.P("Military");var updated=w.After.P("Military");
  int origin=JoinedOne(force,"OwnArmies","ArmyGuid",army).I("TileIndex");
  if(!FieldNeighbor(origin,tile,width,l.B("WorldWrap")) || !HasRows(force,"ActiveBattles") || force.List("ActiveBattles").Any() ||
     updated.List("ActiveBattles").ToArray() is not [var battle])return null;
  string id=JoinedNumber(battle.P("BattleGuid"));
  var turn=battle.P("ViewerTurn");var report=battle.P("Report");int peer=battle.I("DefenderEmpireIndex");
  if(id=="" || id==army || id==target || !UniqueKeys(battle) || !CurrentOwnContender(battle,w.Seat,army) ||
     JoinedNumber(battle.P("AttackerMainArmyGuid"))!=army ||
     (major ? peer<0 || peer>=count || JoinedNumber(battle.P("DefenderMainArmyGuid"))!=target
            : peer<count || battle.P("DefenderMainArmyGuid").D()!=0) ||
     battle.S("OwnEngagementReceipt")!=receipt || battle.S("BattleState")!="Confirmation" || battle.S("BattleType")!="Normal" ||
     !FieldFalse(battle,"IsAmbush") || !FieldFalse(battle,"IsFinished") || battle.P("CurrentRound").D()!=-1 ||
     battle.I("MaximumRoundCount")<=0 || battle.I("BattleTileIndex")!=origin || battle.I("BattleColumn")!=origin%width ||
     battle.I("BattleRow")!=origin/width || battle.I("ViewerBattleSlot")!=0 ||
     turn.S("ViewerRole")!="Attacker" || turn.S("OwnGroupRole")!="Attacker" || turn.I("CurrentTurn")!=0 ||
     !turn.B("PlayerControlEnabled") || !turn.B("RequireManualBattles") || !FieldFalse(turn,"ForceAIControl") || !FieldFalse(turn,"AutoDeploy") ||
     !turn.B("CanConfirmNow") || !FieldFalse(turn,"OwnConfirmationReady") || !FieldFalse(turn,"DeploymentReady") ||
     !report.B("Available") || report.S("SimulationBattleState")!="Confirmation" || report.P("RoundCount").D()!=-1 ||
     report.I("AttackerTileIndex")!=origin || report.P("DefenderTileIndex").D()!=(major?tile:-1))return null;
  string[] units=[];
  foreach(bool after in new[]{false,true}){
   var v=after?w.After:w.Before;var meta=v.P("Meta");var f=v.P("Military");var map=v.P("Map");
   if(!UniqueKeys(meta) || meta.I("Turn")!=w.T || meta.I("EmpireIndex")!=w.Seat || !meta.B("IsAlive") ||
      meta.P("WorldSeed").Known() || meta.I("WorldWidth")!=width || meta.I("WorldHeight")!=height ||
      meta.I("NumberOfMajorEmpires")!=count || !HasRows(v,"UnavailableSections") || v.List("UnavailableSections").Any() ||
      !map.B("HexTilesIncluded") || !HasRows(f,"VisibleForeignArmies") ||
      v.P("EventsAndNotifications").List("RecentNotifications").Any(n=>n.S("EngagementReceipt")==receipt) ||
      f.List("OwnArmies").Any(u=>u.P("ArmyGuid").Value()==target) ||
      f.List("VisibleForeignArmies").Any(q=>q.P("ArmyGuid").Value()==army))return null;
   var own=JoinedOne(f,"OwnArmies","ArmyGuid",army);var c=own.P("OwnCondition");
   if(!UniqueKeys(own) || !Cell(own,origin) || own.I("OwnerEmpireIndex")!=w.Seat || own.S("State")!="Idle" ||
      !c.B("OwnRosterVerified") || !FieldFalse(c,"HasGoToAction") ||
      own.P("GoToDestinationTileIndex").ValueKind!=JsonValueKind.Null ||
      own.P("IsLocked").ValueKind!=(after?JsonValueKind.True:JsonValueKind.False) ||
      own.P("IsLocked").ValueKind!=c.P("IsLockedByBattle").ValueKind ||
      (major && after ? own.I("ViewerBattleSlot")!=0 : own.P("ViewerBattleSlot").Known()))return null;
   var roster=own.List("Units").Select(u=>JoinedNumber(u.P("UnitGuid"))).Order().ToArray();
   if(!after)units=roster;
   if(units.Length<1 || own.I("UnitsTotalCount")!=units.Length || !UniquePositive(units) ||
      !roster.SequenceEqual(units) || units.Intersect(new[]{id,target,army}).Any() ||
      units.Any(k=>f.List("OwnArmies").SelectMany(g=>g.List("Units")).Count(u=>u.P("UnitGuid").Value()==k)!=1))return null;
   var contacts=f.List("VisibleForeignArmies").Where(q=>q.P("ArmyGuid").Value()==target).ToArray();
   if(map.List("ExploredHexTiles").Where(q=>q.I("TileIndex")==tile || q.P("VisibleArmyGuid").Value()==target).ToArray()
      is not [var site] || !Cell(site,tile) || !UniqueKeys(site))return null;
   if(major){
    if(!ApproachCurrentContact(v,new ApproachPair(army,target,peer,tile,receipt),w.Seat) ||
       !ApproachMarker(v,origin,army,false,out _) || f.List("OwnArmies").Any(x=>x.I("TileIndex")==tile) ||
       f.List("OwnArmies").Count(x=>x.I("TileIndex")==origin)!=1 ||
       f.List("VisibleForeignArmies").Any(x=>x.I("TileIndex")==origin))return null;
   }else if(after){
    if(contacts.Length!=0 || site.S("VisibilityState")!="ExploredFogged" || site.P("VisibleArmyGuid").D()!=0)return null;
   }else if(contacts is not [var opponent] || !UniqueKeys(opponent) || !Cell(opponent,tile) ||
      JoinedNumber(opponent.P("ArmyGuid"))!=target || opponent.I("OwnerEmpireIndex")!=peer || opponent.B("IsInvisible") ||
      site.S("VisibilityState")!="LiveVisible" || JoinedNumber(site.P("VisibleArmyGuid"))!=target)return null;
  }
  var all=report.List("Units").ToArray();var ours=all.Where(x=>x.I("EmpireIndex")==w.Seat).ToArray();
  var members=ours.Select(x=>JoinedNumber(x.P("BattleUnitGuid"))).Order().ToArray();
  var mapped=all.Where(u=>u.P("ArmyGuid").Value()==army || units.Contains(u.P("UnitGuid").Value())).ToArray();
  if(mapped.Length!=units.Length || !UniquePositive(members) || members.Intersect(units.Append(id).Append(target).Append(army)).Any() ||
     !mapped.Select(x=>JoinedNumber(x.P("UnitGuid"))).Order().SequenceEqual(units) ||
     mapped.Any(x=>!x.B("IsUndeployed") || x.I("EmpireIndex")!=w.Seat || JoinedNumber(x.P("ArmyGuid"))!=army) ||
     members.Any(k=>all.Count(row=>row.P("BattleUnitGuid").Value()==k)!=1) ||
     ours.Any(x=>!x.B("IsVisibleToViewer") || x.S("BattleUnitState")!="BeforeBattle" || !FieldFalse(x,"IsDead")))return null;
  return new(army,target,id,peer,tile,origin,width,height,l.I("SandboxFrame"),battle.I("MaximumRoundCount"),units,members);
 }

 // The simulation has its own army roster and its battle-unit set. The
 // strategic-to-battle mapping is only published on the player's report.
 static bool FieldSamples(ActionWitness w,FieldStart d,SimulationWitness prior,SimulationWitness now){
  if(!WitnessPair(prior,now,w.T,w.Seat,d.From,w.Frame) ||
     !(Stamp(w.Before.P("Meta"),"CapturedAtUtc")<Stamp(now.Snapshot,"BeganUtc")))return false;
  foreach(bool after in new[]{false,true}){
   var item=after?now:prior;var sim=item.Actual;var raw=item.Snapshot;var v=after?w.After:w.Before;var meta=v.P("Meta");
   if(item.Width!=d.Width || item.Height!=d.Height || raw.S("Game")!=meta.S("GameId") || raw.S("Load")!=meta.S("LoadId") ||
      raw.I("Turn")!=w.T || raw.I("Frame")!=item.Frame || raw.I("Tiles")!=(long)d.Width*d.Height ||
      raw.I("One")!=item.Scale || raw.I("DetailSchema")!=3 || raw.I("Revision")<0 || sim.I("CommandReadback")!=1 ||
      sim.I("TravelReadback")!=1 || !HasRows(sim,"Battles") ||
      !(Stamp(raw,"BeganUtc")<=Stamp(raw,"Utc") && Stamp(raw,"Utc")<=Stamp(meta,"CapturedAtUtc")) ||
      raw.List("Seats").Where(s=>s.I("Seat")==w.Seat).ToArray() is not [var seat] || !seat.P("Simulation").Known() ||
      Digest(sim.GetRawText())!=item.NativeSha256 || Digest(seat.P("Simulation").GetRawText())!=item.NativeSha256)return false;
   var actor=JoinedOne(sim,"Armies","Id",d.Actor);var march=JoinedOne(sim,"Travel","Id",d.Actor);
   var u=JoinedOne(v.P("Military"),"OwnArmies","ArmyGuid",d.Actor);
   if(actor.S("State")!="Idle" || TileOf(actor,item)!=d.Origin || !TravelStamp(march,u,w.Seat,d.Width,d.Height) ||
      !actor.List("Units").Select(JoinedNumber).Order().SequenceEqual(d.Members) ||
      !march.List("Units").Select(x=>JoinedNumber(x.P("Id"))).Order().SequenceEqual(d.Members) ||
      d.Members.Any(k=>sim.List("Armies").SelectMany(x=>x.List("Units")).Count(y=>y.Value()==k)!=1))return false;
   if(!after){if(sim.List("Battles").Any())return false;continue;}
   if(sim.List("Battles").ToArray() is not [var fight] || JoinedNumber(fight.P("Id"))!=d.Battle ||
      fight.S("State")!="Confirmation" || fight.S("Role")!="Attacker" || fight.P("Round").D()!=-1 || fight.I("MaxRound")!=d.Limit)return false;
   var ctl=fight.P("Controls");
   if(!OwnCommandState(fight,ctl,w.Seat) || ctl.I("Turn")!=0 || !FieldFalse(ctl,"Automatic") ||
      !FieldFalse(ctl,"Deployment") || !FieldFalse(ctl,"Confirmation") ||
      !fight.List("Units").Select(q=>JoinedNumber(q.P("Id"))).Order().SequenceEqual(d.Participants) ||
      fight.List("Units").Any(q=>q.S("State")!="BeforeBattle"))return false;
  }
  return true;
 }

 // The 1st and 2nd lines are the signed command result. An attached
 // alert never supplies a missing confirmation. Its military figures
 // and any reminder outside Delivery.BodyChars receive no credit.
 static bool FieldReceipt(ActionWitness w,J tool,FieldStart d){
  var proof=tool.P("Delivery");var battle=w.After.P("Military").List("ActiveBattles").Single();
  if(w.Delivery!=null || !UniqueKeys(proof) || VerifiedBody(proof,w.Body)!=w.Body || proof.P("OrderText").Known() ||
     proof.P("MovementAlert").Known() || !battle.P("ViewerTurn").B("CanRetreatNow") ||
     w.After.P("Diplomacy").List("KnownMinorFactions").Where(q=>q.I("MinorEmpireIndex")==d.Peer).ToArray() is not [var owner] ||
     !owner.B("IsPeaceful") || !Regex.IsMatch(owner.S("Name"),@"\A[A-Za-z][A-Za-z0-9 '-]{0,70}\z") ||
     w.Body.IndexOfAny(['\r','\0','\u2028','\u2029'])>=0 ||
     w.Body.Contains(w.Primary.S("EngagementReceipt"),StringComparison.OrdinalIgnoreCase))return false;
  string at=$"\u0060battleId=\"{d.Battle}\"\u0060 @ ({d.Origin%d.Width},{d.Origin/d.Width})";
  string state=$"State=\u0060Confirmation\u0060, Attacker=E{w.Seat} (You) vs Defender=Independent People \u0060{owner.S("Name")}\u0060 (Minor #{d.Peer}, Peaceful)";
  string menu=$"Options via \u0060battle_command(battleId=\"{d.Battle}\", action=<confirm|retreat>)\u0060.";
  string selected=$"Engagement verified for army {d.Actor} in battleId={d.Battle} (Confirmation). {menu}";
  string alert=$"- **[NEW ACTIVE BATTLE ALERT]** {at} ({state}). {menu}";
  string full="SUCCESS: "+selected+"\n"+alert;
  if(w.Primary.S("VerificationMessage")!=selected+"\n"+alert)return false;
  if(w.Body==full)return true;
  string hard=$"{Notice}{at} ({state}) => Call \u0060battle_command(battleId=\"{d.Battle}\", action=\"confirm\" | \"retreat\")\u0060";
  string flag=battle.P("CanHumanInstantResolve").ValueKind switch{
    JsonValueKind.True=>", CanHumanInstantResolve=\u0060True\u0060 (engine flag; disabled by manual-battles policy)",
    JsonValueKind.False=>", CanHumanInstantResolve=\u0060False\u0060",_=>""};
  string head=$"{full}\n{hard}\n{Detail}{at} | {state}, Round=\u0060unknown/{d.Limit}\u0060{flag}, "+
    $"YourConfirmReady=\u0060False\u0060, EngagedArmies=[Atk: Army {d.Actor}(";
  if(!w.Body.StartsWith(head,StringComparison.Ordinal) || w.Body.Length>head.Length+1200)return false;
  string rest=w.Body[head.Length..];
  const string amount=@"(?:Unknown|\d{1,8}(?:\.\d{1,8})?)";
  string unit=@"[A-Za-z][A-Za-z0-9 '_-]{0,70}\(Str="+amount+@",HP="+amount+@"%\)";
  string roster=string.Join(", ",Enumerable.Repeat(unit,Math.Min(4,d.Members.Length)))+
      (d.Members.Length>4?@", \+"+(d.Members.Length-4):"");
  string suffix=@"\AStr="+amount+", "+d.Members.Length+"u: "+roster+@"\) vs Def: Unknown\], Report=\("+
     @"(?:MaxRoundPerTurn=\d+,)?VisibleUnits=\d+/Kills="+amount+@"(?:,OwnSupports=(?:\d+|Incomplete))?\), "+
     @"Reinforcements=\(OwnVisible=\d+,CanJoin=\d+(?:,OwnJoinUnknown=\d+)?(?:,ThirdPartyRole=\d+)?(?:; subsets overlap OwnVisible)?\), "+
     @"BombardPreview=OnDemand\(view_panel military bombard:<op>:<ownFormationId>:<unitId\(s\)>:<x>:<y>\)\z";
  return Regex.IsMatch(rest,suffix,RegexOptions.CultureInvariant);
 }
 (FieldStart Start,DeliveryLink Hit,int? Receiver)? FieldLink(J order,J tool,ActionWitness w){
  if(!AttemptIds(order,tool,w.Phase,0,1) ||
     order.S("Outcome")!="Applied" || !SuccessfulOrder(order) || order.S("ActionType")!=w.Kind || order.S("OrderType")!=w.Order ||
     order.S("ActionId")!=w.Primary.S("ActionId") || order.S("ActionId")!=tool.S("ToolCallId") ||
     order.I("Turn")!=w.T || order.I("EmpireIndex")!=w.Seat || order.I("Round")!=w.Round ||
     !OrderedPairs(order.P("Parameters"),w.Parameters) || tool.S("ToolName")!="attack" || !tool.B("Succeeded") ||
     tool.I("VerifiedActions")!=1 || !FieldFalse(tool,"PendingVerification") || !DraftCancellationClock(tool,w.Before,w.After) ||
     tool.S("ArgumentsJson").Trim()!=w.Args.GetRawText() || ReadFieldStart(w) is not {} d ||
     new[]{"SubmittedTargetKind","SubmittedTargetTile","EngagementReceipt","VerificationMessage"}.Any(k=>!SameData(order.P(k),w.Primary.P(k))) ||
     orders.Count(x=>x.I("Turn")==w.T && x.I("EmpireIndex")==w.Seat && x.S("ActionId")==order.S("ActionId"))!=1 ||
     orders.Count(x=>x.I("Turn")==w.T && x.I("EmpireIndex")==w.Seat && x.S("EngagementReceipt")==order.S("EngagementReceipt"))!=1 ||
     !attemptLinks.TryGetValue(order,out var links) || links is not [{Slot:0,Count:1} hit] ||
     hit.Call!=tool.I("ProviderCallSequence") || hit.Digest!=Digest(order.S("ReceiptId")))return null;
  int? receiver=hit.State=="ExactToolBody" && deploymentReaders.TryGetValue(tool,out int seq) && seq>hit.Call &&
    FieldReceipt(w,tool,d)?seq:null;
  return (d,hit,receiver);
 }
 TargetAssessment RecordFieldOpening(J order,J tool,ActionWitness w,TargetAssessment ev){
  if(MajorFieldBound(w,order,tool) is {} retained)return MajorFieldTarget(w,retained,ev);
  if(w.Primary.S("SubmittedTargetKind")=="MainBorough" && w.Primary.P("SubmittedVisibleSettlement").D()>0)
   return VisibleSiegeOpening(order,tool,w,ev);
  if(ev is not {State:"OutsideScope",Evidence:"NoDirectRule",Pre:{Length:64},Post:{Length:64},NativeBefore:{Length:64},NativeAfter:{Length:64}} ||
     ev.Pre.Same(ev.Post) || ev.NativeBefore.Same(ev.NativeAfter) || FieldLink(order,tool,w) is not {} bound ||
     !directByView.TryGetValue(ev.Pre,out var left) || !directByView.TryGetValue(ev.Post,out var right) ||
     left.NativeSha256!=ev.NativeBefore || right.NativeSha256!=ev.NativeAfter || !FieldSamples(w,bound.Start,left,right))return ev;
  var (d,hit,receiver)=bound;
  fieldOpenings.Add(new{Turn=w.T,w.Seat,w.Round,Call=hit.Call,FromFrame=d.From,w.Frame,d.Actor,
    SelectedWhileVisible=d.Selected,SelectedTile=d.Site,d.Origin,d.Battle,
    BeforeRevision=left.Snapshot.I("Revision"),AfterRevision=right.Snapshot.I("Revision"),
    BeforeObservation=w.Before.P("Meta").I("SeatObservationSequence"),AfterObservation=w.After.P("Meta").I("SeatObservationSequence"),
    TargetLink="OwnEngagementReceipt",TargetAfter="Fogged",NativeDefenderVerified=false,NativeOwnOpening="AttackerConfirmation",
    OwnStrategicMembers=d.Members.Length,OwnBattleMembers=d.Participants.Length,MembershipLink="OwnReportOnly",
    ActiveRouteBefore=false,ActiveRouteAfter=false,PositionChanged=false,OwnConfirmationReady=false,
    SpecificReceiver=receiver,SpecificReceipt=receiver.HasValue?"OwnArmyBattleIdConfirmationAndOptions":null,
    OriginalRule=ev.Evidence,DirectCredit=false,PlayerReceiptBound=receiver.HasValue});
  return ev with{State="ContextOnly",Evidence="OwnAttackerConfirmation"};
 }
}
