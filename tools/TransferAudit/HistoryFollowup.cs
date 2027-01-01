using System.Globalization;
using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;
internal sealed partial class Trial
{
 // Historical reconstruction only. Never substitute a reconstructed panel for a live or full-body receipt.
 sealed record PriorPanel(int Slot,int OriginalChars,int PresentedChars,bool RendererCRLF){
   [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
   public int? SearchFrame {get;init;}
   [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
   public int? CursorFrame {get;init;}
 }
 sealed record FailedRead(int Slot,int InputFrame,long InputObservation,int ReturnedFrame,long ReturnedObservation,
    int ObservationLabelFrame,int PreviewLabelFrame,int EligibilityLabelFrame,int BodyChars,string Tool,string ErrorCode,
    bool ExactBody,int Orders,bool Succeeded,int PreviewCredit);
 sealed record PriorPanelGroup(int Turn,int Seat,int Round,int Sent,int Received,int Tools,int Orders,
    int InputFrame,long InputObservation,int AfterFrame,long AfterObservation,int RetirementFrame,long RetirementObservation,
    int NextInputFrame,long NextInputObservation,int FooterChars,PriorPanel[] Panels,
    [property:System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] FailedRead? RefusedPreview=null);
 readonly List<PriorPanelGroup> priorPanelGroups=[];
 object HistoryFollowupReport(){
   var histories=IssuedArmyHistory();
   return new{DiagnosticOnly=true,FullBodyCredit=0,CurrentPanelCredit=0,
   Scope="Reversible military history in a verified next request. Retiring frame, final action and subsequent input are separate clocks.",
   Ordinary=checks.Count(ComparableReply),Present=checks.Count(c=>ComparableReply(c) && c.Status=="Match"),
   WholeBody=checks.Count(c=>c.Stage=="WholeFeedbackBody" && c.Status=="Match"),
   Mismatch=checks.Count(c=>c.Stage=="WholeFeedbackBody" && c.Status=="Mismatch"),
   LocalOnly=preparedInputs.Where(z=>z.Packaging=="ExactLocalBatch" && !z.Acknowledged && z.Credited==0).Sum(z=>z.ExactBodies),
   ReversiblePanels=histories.Sum(g=>g.Panels.Length),Rows=histories,ProjectionAudit=ProjectionReport(histories)};
 }

 void NoteHistoryFollowup(J c,J next,J source,J request,J[] stream,J[] group,J[] following,HashSet<string> repeated){
  NoteBattleRoleBatch(c,next,source,request,stream,group,repeated);
  NoteWaitingPanel(c,next,source,request,stream,group,following,repeated);
  NoteIssuedArmy(c,next,source,request,stream,group,following,repeated);
  NoteHeldBattle(c,next,source,request,stream,group,following,repeated);
  NoteTextOnly(c,next,source,request,group,following,repeated);
   NoteProjection(c,next,source,request,group,following,repeated);
   NoteWakeHistory(c,next,source,request,group,following,repeated);
   NoteWakeMoveHistory(c,next,source,request,group,following,repeated);
  if((!group.Any(x=>x.S("ToolName")=="move_army") || !group.Any(x=>x.S("ToolName")=="city_workers")) &&
     (!group.Any(x=>x.S("ToolName")=="army_cursor_order") || !group.Any(x=>x.S("ToolName")=="battle_preview")) ||
     stream.FirstOrDefault(x=>x.I("CallSequence")>c.I("CallSequence")).I("CallSequence")!=next.I("CallSequence") ||
     group.Concat(following).Any(x=>repeated.Contains(x.S("ToolCallId"))) ||
     !request.List("messages").TakeLast(group.Length).Any(v=>v.S("role")=="tool" &&
       v.S("content").StartsWith("[Superseded T",StringComparison.Ordinal)))return;
  if(group.Any(k=>k.S("ToolName")=="battle_preview" && orders.Any(o=>o.I("Turn")==c.I("Turn") &&
     o.I("EmpireIndex")==c.I("EmpireIndex") && o.I("Round")==c.I("Round") && o.S("ToolCallId")==k.S("ToolCallId"))))return;
  var result=HistoryFollowup(c,next,source,request,group,following,CivicPanelAction);
  if(result!=null && !priorPanelGroups.Any(x=>x.Sent==result.Sent))priorPanelGroups.Add(result);
 }

 static bool PriorBattleFooter(J previous,string suffix,J owner,int t,int e,int r,int at){
  if(previous.S("role")!="tool" || owner.P("Military").List("ActiveBattles").ToArray() is not [var battle] ||
     battle.S("BattleState")!="Confirmation" || battle.P("IsFinished").ValueKind!=JsonValueKind.False ||
     !PositiveId(battle.P("BattleGuid").Value()) || suffix.Length>512)return false;
  string id=battle.P("BattleGuid").Value();
  string tick=$"\n\n[T{t} E{e} turn response ";
  string n=Match(suffix,@"turn response [1-9][0-9]?/([1-9][0-9]{0,2})\]");
  if(!int.TryParse(n,NumberStyles.None,CultureInfo.InvariantCulture,out int cap) || cap>100 || cap-r<=3)return false;
  string Text(int round)=>tick+$"{round}/{cap}] {cap-round+1} response(s) left including this one.";
  string last=previous.S("content");
  return last.Split(tick,StringSplitOptions.None).Length==2 && last.Contains(Text(r),StringComparison.Ordinal) &&
    suffix==Text(r+1)+$" Tactical instructions from frames before T{t} E{e} F{at} have expired. Check current controls before acting."+
    $" Your observed decisions at frame {at}: ActiveBattle {id}.";
 }

 static bool HistoryReadName(string name,bool split,bool refusal,bool before,bool final){
  if(!split)return name is "map_hex" or "map_route" or "view_panel";
  if(refusal)return !final && name=="battle_preview";
  if(final)return name=="read_manual";
  return name is "map_hex" or "view_panel" || !before && name is ("map_route" or "inspect_definition");
 }

 static bool NextConfirmation(J row,J owner){
  if(row.S("ToolName")!="battle_command" || owner.P("Military").List("ActiveBattles").ToArray() is not [var active])return false;
  J q;try{q=Parse(row.S("ArgumentsJson"));}catch(JsonException){return false;}
  return WholeObject(q,2) && q.S("action")=="confirm" && PositiveId(q.P("battleId").Value()) &&
    q.P("battleId").Value()==active.P("BattleGuid").Value();
 }

 // One expected read-only denial, on the first read after a split. Authenticate the
 // complete text, not a search for "No order". Do not certify the MP or a rejection cause.
 static bool PriorRefusal(J row,string text,int t,int seat,int f,int resumed,out int shown){
  shown=-1;
  if(row.S("ToolName")!="battle_preview" || row.P("Succeeded").ValueKind!=JsonValueKind.False ||
     row.S("ErrorCode")!="BattlePreviewUnavailable" || row.I("OrderRows")!=0 || row.I("VerifiedActions")!=0 ||
     row.P("PendingVerification").ValueKind!=JsonValueKind.False || row.P("IsEndTurnGate").ValueKind!=JsonValueKind.False ||
     row.I("Turn")!=t || row.I("EmpireIndex")!=seat || row.At("Delivery.InputFrame").D()!=f ||
     row.At("Delivery.ReturnedFrame").D()!=f || VerifiedBody(row.P("Delivery"),text)!=text ||
     row.At("Delivery.PanelAlert").Known() || PanelAnswer(row,text,out var core)!="AsRecorded" || core!=text)return false;
  J args;try{args=Parse(row.S("ArgumentsJson"));}catch(JsonException){return false;}
  string army=args.S("armyId");
  if(!WholeObject(args,3) || !PositiveId(army) || args.I("targetX")<0 || args.I("targetY")<0)return false;
  const string detail="ERROR [BattlePreviewUnavailable] RequestBattlePreview returned IsValid=false and IsFinished=false. "+
   "The request completed. IsFinished=false means the battle was not marked finished. No result is pending. "+
   "The game supplied no rejection reason. No order was sent. Do not repeat this same preview until position, locks, or diplomacy change. "+
   "(ProcessBattlePreviewRequest sets IsValid=false when DepartmentOfBattles.CheckBattleCombinations rejects the pairing.)";
  const string direct="[DirectEngagementPreview] Status=EngineInvalid (read-only; no order sent).";
  const string omitted="[ApproachRoutePreview] Status=Omitted — no route fields supplied; direct engagement preview only.";
  if(text.Length>2000 || text.Replace("\r\n","\n").Split('\n') is not [var head,detail,var fact,direct,omitted,var flag] ||
     head!=$"[Player view T{t} E{seat} F{f}]")return false;
  string token=Match(fact,@"\AYour observations at frame ([1-9][0-9]{0,9}) ");
  if(!int.TryParse(token,NumberStyles.None,CultureInfo.InvariantCulture,out int reflected) ||
     reflected<=f || reflected>=resumed || text!=head+"\n"+detail+"\n"+fact+"\r\n"+direct+"\r\n"+omitted+"\n"+flag)return false;
  string start=$"Your observations at frame {reflected} (preview frame {reflected}) are separate from the engine verdict. Your armyId={army} has ";
  string end=$"[BattleCreationEligibility] Visible=true@F{reflected} | Previewable=false | DirectOrderValid=unverified@F{reflected} | "+
     "GoToOrderValid=omitted | PublicReason=none (boolean-only refusal; engine supplied no reason)";
  if(!fact.StartsWith(start,StringComparison.Ordinal) || flag!=end)return false;
  string prefix=$"IsLocked=False, IsLockedByBattle=False. Your armyId={army} has MP=";
  if(!fact[start.Length..].StartsWith(prefix,StringComparison.Ordinal) ||
    !System.Text.RegularExpressions.Regex.IsMatch(fact[(start.Length+prefix.Length)..],
      @"\A\x60[0-9]{1,4}\.[0-9]/[0-9]{1,4}\.[0-9]\x60 \(\x60(?:100|[1-9][0-9]?(?:\.[0-9]{1,6})?)%\x60\)\.\z",
      System.Text.RegularExpressions.RegexOptions.CultureInvariant,TimeSpan.FromSeconds(1)))return false;
  shown=reflected;return true;
 }

 static PriorPanelGroup? HistoryFollowup(J c,J next,J source,J request,J[] group,J[] following,
    Func<J,int,int,int,string,string,CivicFramePair?> action){
  int t=c.I("Turn"),e=c.I("EmpireIndex"),r=c.I("Round"),seq=c.I("CallSequence"),seen=next.I("CallSequence");
  bool Call(J k,int round)=>Valid(k) && k.I("Turn")==t && k.I("EmpireIndex")==e && k.I("Round")==round &&
     k.I("CallIndexWithinTurn")==round && k.I("SubPhaseIndex")==1 && k.I("SubPhase")==1 && k.S("PhaseKind")=="Interactive";
  if(t<1 || e<0 || r is <2 or >98 || seq<=0 || seen<=seq || !Call(c,r) || !Call(next,r+1) ||
     c.S("ServedModel")!=next.S("ServedModel") || group.Length is <4 or >64 || following.Length==0 ||
     !CivicPanelMenu(c,source,out var menu) || !CivicPanelMenu(next,request,out var newMenu) ||
     !SameMapEchoBlock(request,group))return null;
  int cursor=Array.FindIndex(group,x=>x.S("ToolName")=="army_cursor_order");
  bool split=cursor>=0;
  var hashes=c.List("ReturnedToolDigests").Select(x=>x.Value()).ToArray();
  var later=next.List("ReturnedToolDigests").Select(x=>x.Value()).ToArray();
  if(!OneToOne(group,hashes) || !OneToOne(following,later) ||
     following.Any(x=>x.I("ProviderCallSequence")!=seen || !Binds(x,t,e,r+1,later,newMenu)) ||
     group.Concat(following).Select(x=>x.S("ToolCallId")).Distinct(StringComparer.Ordinal).Count()!=group.Length+following.Length ||
     following[0].S("ToolName")!=(split?"battle_command":"move_army") || CivicPanelClock(following[0].P("Delivery"),"Input") is not {} resumed ||
     CivicPanelClock(group[0].P("Delivery"),"Input") is not {} opened ||
     CivicPanelClock(group[^1].P("Delivery"),"Returned") is not {} retired || retired.Frame<=opened.Frame ||
     (split?retired.Frame>=resumed.Frame:(long)retired.Frame+1!=resumed.Frame) || retired.Observation>=resumed.Observation || retired.Time>=resumed.Time)return null;
  var messages=request.List("messages").ToArray();
  if(messages.Length<=group.Length)return null;
  var parent=messages[messages.Length-group.Length-1];var echo=parent.List("tool_calls").ToArray();
  if(parent.S("role")!="assistant" || echo.Length!=group.Length)return null;
  var original=source.List("messages").LastOrDefault();
  int move=split?cursor:Array.FindIndex(group,g=>g.S("ToolName")=="move_army");
  int lastOrder=split?cursor:Array.FindLastIndex(group,g=>g.S("ToolName")=="city_workers");
  if(move<=0 || !split && lastOrder<=move || lastOrder>=group.Length-1)return null;
  FailedRead? refusal=null;
  var recovered=new List<PriorPanel>();var now=opened;int lastIndex=-1;J mark=default;
  string footer="",server="",session="";
  bool View(J v,RetiredStamp point){
   var m=v.P("Meta");
   return server!="" && session!="" && m.S("GameId")==server && m.S("LoadId")==session &&
    m.I("Turn")==t && m.I("EmpireIndex")==e && m.B("IsAlive") && !m.P("WorldSeed").Known() &&
    HasRows(v,"UnavailableSections") && !v.List("UnavailableSections").Any() && CivicPanelClock(m,"")==point;
  }
  for(int i=0;i<group.Length;i++){
   var row=group[i];var stamp=row.P("Delivery");string id=row.S("ToolCallId"),name=row.S("ToolName");
   var msg=messages[messages.Length-group.Length+i];string body=msg.S("content");
   bool preview=split && i==move+1;
   if(row.I("ProviderCallSequence")!=seq || !Binds(row,t,e,r,hashes,menu) || !TypedEcho(echo[i],row) ||
      (preview?row.P("Succeeded").ValueKind!=JsonValueKind.False:!row.B("Succeeded")) || row.P("PendingVerification").ValueKind!=JsonValueKind.False ||
      row.P("IsEndTurnGate").ValueKind!=JsonValueKind.False || row.S("ErrorCode")!=(preview?"BattlePreviewUnavailable":"") ||
      msg.S("role")!="tool" || msg.S("tool_call_id")!=id || msg.P("name").Known() && msg.S("name")!=name ||
      messages.Count(k=>k.S("role")=="tool" && k.S("tool_call_id")==id)!=1 ||
      stamp.I("Schema")!=1 || stamp.I("BodyChars")<=0 || !UpperDigest(stamp.S("BodySha256")) ||
      CivicPanelClock(stamp,"Input") is not {} pre || CivicPanelClock(stamp,"Returned") is not {} post)return null;
   if(i>=move && i<=lastOrder){
    bool first=i==move;
    if(name!=(split?"army_cursor_order":first?"move_army":"city_workers") || pre!=now || pre.Frame>=post.Frame ||
       pre.Observation>=post.Observation || pre.Time>=post.Time || row.I("OrderRows")!=1 || row.I("VerifiedActions")!=1 ||
       action(row,t,e,r,split?"army_cursor_order":first?"move_army":"adjust_workplace_population",
         split?"OrderSplitAndGoTo":first?"OrderGoTo":"OrderMoveWorkplacePopulation") is not {} pair ||
       pair.PreSeq<=0 || !first && (long)lastIndex+2!=pair.PreSeq)return null;
    if(first){server=pair.First.P("Meta").S("GameId");session=pair.First.P("Meta").S("LoadId");}
    if(!View(pair.First,pre) || !View(pair.Last,post))return null;
    lastIndex=pair.PreSeq;now=post;mark=pair.Last;
   }else{
    if(row.I("OrderRows")!=0 || row.I("VerifiedActions")!=0 || row.S("ReceiptId")!="" || row.P("Observation").Known() ||
       stamp.P("OrderText").Known() || pre!=post || pre!=(i<move?opened:retired) ||
       !HistoryReadName(name,split,preview,i<move,i==group.Length-1))return null;
    if(name=="view_panel"){
     J arg;try{arg=Parse(row.S("ArgumentsJson"));}catch(JsonException){return null;}
     if(!UniqueKeys(arg) || arg.ValueKind!=JsonValueKind.Object)return null;
     if(i<move){
      bool eol=body.EndsWith("\r\n",StringComparison.Ordinal);
      var clipped=eol?body[..^2]:body;
      if(arg.S("tab")!="military" || clipped!=clipped.TrimEnd() ||
         !ReverseOldPanel(stamp,clipped,t,e,r+1,retired.Frame,out var exact) || exact!=exact.TrimEnd())return null;
      recovered.Add(new(i+1,stamp.I("BodyChars"),body.Length,eol));continue;
     }
     if(split?arg.S("tab")!="cities":arg.S("tab") is not ("minors" or "cultures"))return null;
    }
   }
   if(VerifiedBody(stamp,body) is not {} clean || clean!=clean.TrimEnd())return null;
   if(preview){
    if(!PriorRefusal(row,clean,t,e,retired.Frame,resumed.Frame,out int label))return null;
    refusal=new(i+1,retired.Frame,retired.Observation,retired.Frame,retired.Observation,
       label,label,label,clean.Length,name,row.S("ErrorCode"),true,0,false,0);
   }
   if(i==group.Length-1){
    if(name!=(split?"read_manual":"view_panel"))return null;
    footer=body[clean.Length..];
   }else if(body!=clean && body!=clean+"\r\n")return null;
  }
  if(recovered.Count==0 || now.Frame!=retired.Frame || now.Observation>=retired.Observation || now.Time>=retired.Time ||
     !PriorBattleFooter(original,footer,mark,t,e,r,retired.Frame))return null;
  if(split && (refusal==null || !NextConfirmation(following[0],mark)))return null;
  return new(t,e,r,seq,seen,group.Length,lastOrder-move+1,opened.Frame,opened.Observation,now.Frame,now.Observation,
    retired.Frame,retired.Observation,resumed.Frame,resumed.Observation,footer.Length,recovered.ToArray(),refusal);
 }
}
