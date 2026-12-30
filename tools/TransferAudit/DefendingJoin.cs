using J=System.Text.Json.JsonElement;
using System.Text.Json;
using static Source;

internal sealed partial class Trial
{
 // Deployment can list an arriving formation as BeforeBattle, with no tactical cell
 // and no reserve entry. Do not use this branch to credit a reserve or deployment.
 sealed record DefendingJoin(string Army,string Battle,string[] Units,string[] Added,string Existing,
   int From,int Edge,int Width,int Height,int Start,int Limit,int KeptTile);
 readonly Dictionary<J,int> deploymentReaders=[];
 readonly List<object> deploymentJoins=[];
 void JoinReader(J tool,J current,J next,J[] session,J[] issued,J envelope){
  int src=current.I("CallSequence"),dst=next.I("CallSequence");
  if(src<1 || dst<=src || tool.I("ProviderCallSequence")!=src || !Valid(current) || !Valid(next) ||
     current.I("Turn")<=0 || current.I("EmpireIndex")<0 || current.I("Round")<=0 ||
     current.I("SubPhaseIndex")!=1 || current.S("PhaseKind")!="Interactive" || next.S("PhaseKind")!="Interactive" ||
     current.I("CallIndexWithinTurn")<=0 || current.I("CallIndexWithinTurn")+1!=next.I("CallIndexWithinTurn") ||
     new[]{"Turn","EmpireIndex","Round"}.Any(k=>tool.I(k)!=current.I(k)) ||
     new[]{"Turn","EmpireIndex","SubPhaseIndex"}.Any(k=>current.I(k)!=next.I(k)) ||
     current.I("Round")+1!=next.I("Round") || session.FirstOrDefault(k=>k.I("CallSequence")>src).I("CallSequence")!=dst ||
     issued.Count(x=>x.Equals(tool))!=1 || !ContiguousToolResults(envelope,issued,1))return;
  if(!deploymentReaders.TryAdd(tool,dst))deploymentReaders[tool]=-1;
  RememberDisbandLength(tool,envelope);
 }

 static DefendingJoin? DefendingReport(ActionWitness w){
  var arg=w.Args;var p=w.Parameters;var native=w.Primary;
  var a=w.Before.P("Meta");var b=w.After.P("Meta");
  string army=arg.S("armyId"),battle=arg.S("battleId");
  int width=a.I("WorldWidth"),height=a.I("WorldHeight"),x=arg.I("x"),y=arg.I("y");
  if(!JoinedShape(w) || !WholeObject(arg,7) || !WholeObject(p,5) || !PositiveId(army) || !PositiveId(battle) ||
     army==battle || p.S("armyGuid")!=army || p.S("battleGuid")!=battle || p.S("acceptDirectTransition")!="true" ||
     p.S("maxTurns")!="1" || width<1 || height<1 || (long)width*height>int.MaxValue || x<0 || x>=width || y<0 || y>=height ||
     p.S("tileIndex")!=(x+y*width).ToString() || !SuccessfulOrder(native) || native.I("OutcomeKind")!=1 ||
     native.S("ActionType")!=w.Kind || native.S("OrderType")!=w.Order || native.S("PathResultStatus")!="Success" ||
     native.P("EngagementReceipt").Known() || native.S("ActionId")=="" || w.T<=0 || w.Seat<0 || w.Phase!=1 || w.Round<1 ||
     a.S("GameId")=="" || a.S("LoadId")=="" || a.S("BridgeVersion")=="" || JoinedNumber(a.P("EmpireGuid"))=="" ||
     a.I("SandboxFrame")<0 || a.I("SandboxFrame")>=w.Frame || b.I("SandboxFrame")!=w.Frame ||
     a.I("SeatObservationSequence")<=0 || a.I("SeatObservationSequence")>=b.I("SeatObservationSequence") ||
     !(Stamp(a,"CapturedAtUtc")<Stamp(b,"CapturedAtUtc")) || !IsReadyFlag(a,"WorldWrap") ||
     new[]{"GameId","LoadId","BridgeVersion","EmpireGuid","WorldWrap"}.Any(k=>!SameData(a.P(k),b.P(k))))return null;
  int edge=y*width+x;
  string[] ids=[],fresh=[];J old=default;
  int origin=-1,attacker=-1,limit=-1;
  bool Cell(J q,int tile)=>tile>=0 && tile<(long)width*height && q.I("TileIndex")==tile &&
     q.I("Column")==tile%width && q.I("Row")==tile/width;
  bool False(J item,string key)=>item.P(key).ValueKind==JsonValueKind.False;
  bool AbsentCell(J item)=>new[]{"Column","Row","TileIndex"}.All(k=>item.P(k).ValueKind==JsonValueKind.Number && item.P(k).D()==-1);
  foreach(bool after in new[]{false,true}){
   var v=after?w.After:w.Before;var members=v.P("Military");var meta=v.P("Meta");
   var u=JoinedOne(members,"OwnArmies","ArmyGuid",army);var combat=JoinedOne(members,"ActiveBattles","BattleGuid",battle);
   var turn=combat.P("ViewerTurn");var report=combat.P("Report");var candidate=JoinedOne(combat,"Reinforcements","ArmyGuid",army);
   if(!after){origin=u.I("TileIndex");attacker=combat.I("AttackerEmpireIndex");limit=combat.I("MaximumRoundCount");}
   int tile=after?edge:origin;
   if(origin==edge || attacker<0 || attacker==w.Seat || limit<=0 || meta.I("EmpireIndex")!=w.Seat ||
     meta.I("Turn")!=w.T || !meta.B("IsAlive") || meta.P("WorldSeed").Known() || meta.I("WorldWidth")!=width ||
     meta.I("WorldHeight")!=height || !HasRows(v,"UnavailableSections") || v.List("UnavailableSections").Any() ||
     !Cell(u,tile) || u.I("OwnerEmpireIndex")!=w.Seat || u.S("State")!=(after?"Defending":"Idle") ||
     u.P("IsLocked").ValueKind!=(after?JsonValueKind.True:JsonValueKind.False) ||
     u.At("OwnCondition.IsLockedByBattle").ValueKind!=u.P("IsLocked").ValueKind || !u.P("OwnCondition").B("OwnRosterVerified") ||
     u.P("ViewerBattleSlot").Known() || u.I("UnitsTotalCount")!=2 || combat.I("DefenderEmpireIndex")!=w.Seat ||
     combat.I("AttackerEmpireIndex")!=attacker || combat.S("BattleState")!="Deployment" || !False(combat,"IsFinished") ||
     combat.P("CurrentRound").D()!=-1 || combat.P("EmpirePlayingIndex").D()!=-1 || combat.I("MaximumRoundCount")!=limit ||
     turn.I("EmpireIndex")!=w.Seat || turn.I("CurrentTurn")!=0 || turn.S("ViewerRole")!="Defender" ||
     turn.S("OwnGroupRole")!="Defender" || turn.S("BattleState")!="Deployment" || !turn.B("OwnContenderVerified") ||
     !turn.B("RequireManualBattles") || !turn.B("PlayerControlEnabled") || !False(turn,"DeploymentReady") ||
     !False(turn,"AutoDeploy") || !False(turn,"ForceAIControl") || !turn.B("OwnReserveQueuesComplete") ||
     !HasRows(turn,"OwnReserves") || turn.List("OwnReserves").Any() || !HasRows(turn,"VisibleArenaTiles") ||
     turn.List("VisibleReinforcementEdges").Count(z=>z.ValueKind==JsonValueKind.Number && z.D()==edge)!=1 ||
     !candidate.B("OwnCandidate") || !candidate.B("IsVisibleToViewer") || !False(candidate,"IsThirdParty") ||
     candidate.S("Role")!="Defender" || candidate.I("EmpireIndex")!=w.Seat || candidate.I("TileIndex")!=tile ||
     !report.B("Available") || report.S("SimulationBattleState")!="Deployment" || report.P("RoundCount").D()!=-1 ||
     !HasRows(report,"Units"))return null;
   var roster=u.List("Units").Select(z=>JoinedNumber(z.P("UnitGuid"))).Order().ToArray();
   if(!after)ids=roster;
   if(roster.Length!=2 || !UniquePositive(roster) || roster.Contains(army) || roster.Contains(battle) || !roster.SequenceEqual(ids) ||
      ids.Any(id=>members.List("OwnArmies").SelectMany(m=>m.List("Units")).Count(z=>z.P("UnitGuid").Value()==id)!=1))return null;
   var all=report.List("Units").ToArray();var own=all.Where(z=>z.I("EmpireIndex")==w.Seat).ToArray();
   bool Related(J entry)=>entry.P("ArmyGuid").Value()==army || ids.Contains(entry.P("UnitGuid").Value());
   var added=all.Where(Related).ToArray();
   if(own.Length!=(after?3:1) || added.Length!=(after?2:0) ||
      own.Any(o=>JoinedNumber(o.P("UnitGuid"))=="" || JoinedNumber(o.P("ArmyGuid"))=="" || JoinedNumber(o.P("BattleUnitGuid"))=="" ||
       !o.B("IsVisibleToViewer") || !False(o,"IsDead") || o.P("ViewerTurn").ValueKind!=JsonValueKind.Object ||
       o.P("HealthRatio").D()!=1 || all.Count(k=>k.P("BattleUnitGuid").Value()==o.P("BattleUnitGuid").Value() ||
        k.P("UnitGuid").Value()==o.P("UnitGuid").Value())!=1) ||
      own.Where(o=>!Related(o)).ToArray() is not [var kept] || !Cell(kept,kept.I("TileIndex")) ||
      kept.S("BattleUnitState")!="Deployed" || !False(kept,"IsUndeployed"))return null;
   if(!after){old=kept;continue;}
   if(new[]{"UnitGuid","ArmyGuid","BattleUnitGuid","TileIndex"}.Any(k=>!SameData(old.P(k),kept.P(k))) ||
      !added.Select(o=>JoinedNumber(o.P("UnitGuid"))).Order().SequenceEqual(ids) ||
      added.Any(o=>o.I("EmpireIndex")!=w.Seat || JoinedNumber(o.P("ArmyGuid"))!=army || !o.B("IsUndeployed") ||
       o.S("BattleUnitState")!="BeforeBattle" || !AbsentCell(o)))return null;
   fresh=added.Select(o=>JoinedNumber(o.P("BattleUnitGuid"))).Order().ToArray();
   if(!UniquePositive(fresh) || fresh.Intersect(ids.Append(army).Append(battle)).Any() ||
      JoinedOne(w.Before.P("Military"),"ActiveBattles","BattleGuid",battle).P("Report").List("Units")
       .Any(o=>fresh.Contains(o.P("BattleUnitGuid").Value())))return null;
  }
  return new(army,battle,ids,fresh,JoinedNumber(old.P("BattleUnitGuid")),origin,edge,width,height,a.I("SandboxFrame"),limit,old.I("TileIndex"));
 }

 // Independent simulation endpoints. The native battle rows have battle-unit IDs,
 // not the strategic UnitGuid/ArmyGuid links. Keep the linkage source explicit.
 static bool DefendingSamples(ActionWitness w,DefendingJoin d,SimulationWitness prior,SimulationWitness now){
  if(!WitnessPair(prior,now,w.T,w.Seat,d.Start,w.Frame) ||
    !(Stamp(w.Before.P("Meta"),"CapturedAtUtc")<Stamp(now.Snapshot,"BeganUtc")))return false;
  foreach(bool after in new[]{false,true}){
   var item=after?now:prior;var sim=item.Actual;var raw=item.Snapshot;var meta=(after?w.After:w.Before).P("Meta");
   if(item.Width!=d.Width || item.Height!=d.Height || raw.S("Game")!=meta.S("GameId") || raw.S("Load")!=meta.S("LoadId") ||
     raw.I("Turn")!=w.T || raw.I("Frame")!=item.Frame || raw.I("Tiles")!=(long)d.Width*d.Height ||
     raw.I("One")!=item.Scale || raw.I("DetailSchema")!=3 || raw.I("Revision")<0 || sim.I("CommandReadback")!=1 ||
     !(Stamp(raw,"BeganUtc")<=Stamp(raw,"Utc") && Stamp(raw,"Utc")<=Stamp(meta,"CapturedAtUtc")) ||
     raw.List("Seats").Where(s=>s.I("Seat")==w.Seat).ToArray() is not [var seat] || !seat.P("Simulation").Known() ||
     Digest(sim.GetRawText())!=item.NativeSha256 || Digest(seat.P("Simulation").GetRawText())!=item.NativeSha256)return false;
   var army=JoinedOne(sim,"Armies","Id",d.Army);var battle=JoinedOne(sim,"Battles","Id",d.Battle);var ctl=battle.P("Controls");
   if(army.S("State")!=(after?"Defending":"Idle") || TileOf(army,item)!=(after?d.Edge:d.From) ||
     !army.List("Units").Select(JoinedNumber).Order().SequenceEqual(d.Units) ||
     d.Units.Any(id=>sim.List("Armies").SelectMany(o=>o.List("Units")).Count(u=>u.Value()==id)!=1) ||
     !OwnCommandState(battle,ctl,w.Seat) || battle.S("State")!="Deployment" || battle.S("Role")!="Defender" ||
     battle.P("Round").ValueKind!=JsonValueKind.Number || battle.P("Round").D()!=-1 || battle.I("MaxRound")!=d.Limit ||
     ctl.I("Turn")!=0 || ctl.P("Deployment").ValueKind!=JsonValueKind.False || ctl.B("Automatic") || ctl.P("Acting").Known() ||
     !battle.List("Units").Select(o=>JoinedNumber(o.P("Id"))).Order()
       .SequenceEqual((after?d.Added:Array.Empty<string>()).Append(d.Existing).Order()))return false;
   var stayed=JoinedOne(battle,"Units","Id",d.Existing);
   if(stayed.S("State")!="Deployed" || TileOf(stayed,item)!=d.KeptTile || stayed.I("UnitHealth")!=item.Scale)return false;
   if(after)foreach(string id in d.Added){
    var unit=JoinedOne(battle,"Units","Id",id);
    if(unit.S("State")!="BeforeBattle" || unit.I("UnitHealth")!=item.Scale || unit.P("Column").D()!=-1 || unit.P("Row").D()!=-1)return false;
   }
  }
  return true;
 }
 static string DefendingMenu(DefendingJoin d)=>$"Own army {d.Army} joined battle {d.Battle}. Options via \u0060battle_command(battleId=\"{d.Battle}\", action=<move_unit|swap_units|end_deployment>)\u0060.";
 static string DefendingWarning(DefendingJoin d,int frame)=>$" At F{frame}, both new units are BeforeBattle and undeployed. Neither is listed for move_unit, swap_units or deploy_reserve. Recheck view_panel(tab=\"military\",targetId=\"battle:{d.Battle}:roster\").";

 void RecordDeploymentJoin(J order,J tool,ActionWitness w,TargetAssessment ev){
  if(ev is not {State:"Unavailable",Evidence:"NoBoundJoin",Pre:{Length:64},Post:{Length:64},NativeBefore:{Length:64},NativeAfter:{Length:64}} ||
     ev.Pre.Same(ev.Post) || !AttemptIds(order,tool,w.Phase,0,1) || order.S("Outcome")!="Applied" ||
     !SuccessfulOrder(order) || order.S("ActionType")!=w.Kind || order.S("OrderType")!=w.Order ||
     order.S("ActionId")!=w.Primary.S("ActionId") || order.S("ActionId")!=tool.S("ToolCallId") ||
     order.I("Turn")!=w.T || order.I("EmpireIndex")!=w.Seat || order.I("Round")!=w.Round ||
     orders.Count(j=>j.I("Turn")==w.T && j.I("EmpireIndex")==w.Seat && j.S("ActionId")==order.S("ActionId"))!=1 ||
     !OrderedPairs(order.P("Parameters"),w.Parameters) || tool.S("ToolName")!="army_upkeep" ||
     !tool.B("Succeeded") || tool.I("VerifiedActions")!=1 || tool.P("PendingVerification").ValueKind!=JsonValueKind.False ||
     !DraftCancellationClock(tool,w.Before,w.After) || DefendingReport(w) is not {} d ||
     tool.S("ArgumentsJson").Trim()!=w.Args.GetRawText() ||
     !attemptLinks.TryGetValue(order,out var links) || links is not [{Slot:0,Count:1} hit] ||
     hit.Call!=tool.I("ProviderCallSequence") || hit.Digest!=Digest(order.S("ReceiptId")) ||
     !directByView.TryGetValue(ev.Pre,out var pre) || !directByView.TryGetValue(ev.Post,out var post) ||
     pre.NativeSha256!=ev.NativeBefore || post.NativeSha256!=ev.NativeAfter || !DefendingSamples(w,d,pre,post))return;
  string menu=DefendingMenu(d),msg=w.Primary.S("VerificationMessage");
  bool delivered=w.Delivery==null && hit.State=="ExactToolBody" && !tool.At("Delivery.OrderText").Known() &&
     !tool.At("Delivery.MovementAlert").Known() && VerifiedBody(tool.P("Delivery"),w.Body)==w.Body &&
     w.Body=="SUCCESS: "+msg && deploymentReaders.ContainsKey(tool) && deploymentReaders[tool]>hit.Call;
  string? scope=!delivered?null:msg==menu?"JoinedAndBattleOptions":
      msg==menu+DefendingWarning(d,w.Frame)?"JoinedOptionsAndUndeployedStatus":null;
  deploymentJoins.Add(new{Turn=w.T,w.Seat,w.Round,Call=hit.Call,FromFrame=d.Start,w.Frame,d.Army,d.Battle,d.From,d.Edge,
     Phase="Deployment",Role="Defender",NewBattleMembers=d.Added,StrategicMemberCount=d.Units.Length,NativeArmyAndMemberSet=true,
     NativeNewBeforeBattleSet=true,StrategicToBattleMemberLink="OwnReportOnly",NativeMemberMappingCredit=false,
     OwnReserveEntries=0,NewMembersDeployed=0,SpecificReceiver=scope==null?(int?)null:deploymentReaders[tool],
     SpecificReceipt=scope,UndeployedNoticeDelivered=scope=="JoinedOptionsAndUndeployedStatus",
     OriginalRule=ev.Evidence,DirectCredit=false});
 }
}
