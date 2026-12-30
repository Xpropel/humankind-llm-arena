using System.Globalization;
using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;
internal sealed partial class Trial
{
 // Display-only reconstruction. Retiring a tactical header never grants
 // WholeFeedbackBody, BattleToModel, a tactical order, or any current receipt.
 void NoteWaitingPanel(J first,J next,J source,J request,J[] stream,J[] group,J[] following,HashSet<string> repeated){
  if(group.Length!=9 || group[0].S("ToolName")!="view_panel" || group[1].S("ToolName")!="city_workers" ||
     stream.FirstOrDefault(x=>x.I("CallSequence")>first.I("CallSequence")).I("CallSequence")!=next.I("CallSequence") ||
     group.Concat(following).Any(x=>repeated.Contains(x.S("ToolCallId"))) ||
     priorPanelGroups.Any(g=>g.Sent==first.I("CallSequence")))return;
  int t=first.I("Turn"),e=first.I("EmpireIndex"),r=first.I("Round");
  var here=checks.Where(x=>x.Turn==t && x.Seat==e && x.Round==r).ToArray();
  if(here.Count(x=>x.Stage=="WholeFeedbackBody")!=9 || here.Where(x=>x.Stage=="WholeFeedbackBody").ToArray() is not
      [{Key:"view_panel",Status:"Mismatch",Frame:var f},..] || f!=group[0].At("Delivery.InputFrame").D() ||
     here.Count(x=>x.Stage=="WholeFeedbackBody" && x.Status=="Match")!=8 ||
     here.Count(x=>x.Stage=="HistoricalPanel" && x.Frame==f && x.Status=="UnverifiedRetirement")!=1 ||
     here.Count(x=>x.Stage=="FeedbackInRequest" && x.Status=="Match")!=9)return;
  int at=Array.FindIndex(orders,o=>o.S("ReceiptId")==group[1].S("ReceiptId"));
  if(at<0 || at>orders.Length-3 || Enumerable.Range(0,3).Any(i=>orders[at+i].S("ReceiptId")!=group[1+i].S("ReceiptId")))return;
  var result=WaitingPanel(first,next,source,request,group,following,CivicPanelAction);
  if(result!=null)priorPanelGroups.Add(result);
 }

 static bool WaitingFooter(J previous,string tail,int t,int e,int r,int frame){
  if(previous.S("role")!="tool" || tail.Length>300)return false;
  string prefix=$"\n\n[T{t} E{e} turn response ";
  string cap=Match(tail,@"turn response [1-9][0-9]?/([1-9][0-9]{0,2})\]");
  if(!int.TryParse(cap,NumberStyles.None,CultureInfo.InvariantCulture,out int limit) || limit>100 || limit-r<=3)return false;
  string Tick(int n)=>prefix+$"{n}/{limit}] {limit-n+1} response(s) left including this one.";
  string prior=previous.S("content");
  return prior.Split(prefix,StringSplitOptions.None).Length==2 && prior.Contains(Tick(r),StringComparison.Ordinal) &&
      tail==Tick(r+1)+$" Tactical instructions from frames before T{t} E{e} F{frame} have expired. Check current controls before acting.";
 }

 static PriorPanelGroup? WaitingPanel(J c,J next,J source,J request,J[] group,J[] following,
        Func<J,int,int,int,string,string,CivicFramePair?> getPair){
  int t=c.I("Turn"),e=c.I("EmpireIndex"),r=c.I("Round"),seq=c.I("CallSequence"),after=next.I("CallSequence");
  bool Call(J x,int round)=>Valid(x) && x.I("Turn")==t && x.I("EmpireIndex")==e && x.I("Round")==round &&
       x.I("CallIndexWithinTurn")==round && x.I("SubPhaseIndex")==1 && x.I("SubPhase")==1 && x.S("PhaseKind")=="Interactive";
  string[] shape=["view_panel","city_workers","city_queue","diplomacy","view_panel","view_panel","map_city","inspect_definition","view_panel"];
  if(t<=0 || e<0 || r is <2 or >96 || seq<1 || after<=seq || !Call(c,r) || !Call(next,r+1) ||
     c.S("ServedModel")!=next.S("ServedModel") || !CivicPanelMenu(c,source,out var menu) ||
     !CivicPanelMenu(next,request,out var later) || !menu.SetEquals(later) ||
     !group.Select(z=>z.S("ToolName")).SequenceEqual(shape) || !SameMapEchoBlock(request,group) ||
     following is not [var notes,var gate] || notes.S("ToolName")!="save_notes" || gate.S("ToolName")!="end_turn" ||
     notes.P("IsEndTurnGate").ValueKind!=JsonValueKind.False || !gate.B("IsEndTurnGate") ||
     !gate.P("GateDecision").B("Allowed") ||
     group.Concat(following).Select(x=>x.S("ToolCallId")).Distinct(StringComparer.Ordinal).Count()!=11)return null;
  var hashes=c.List("ReturnedToolDigests").Select(x=>x.Value()).ToArray();
  var more=next.List("ReturnedToolDigests").Select(x=>x.Value()).ToArray();
  if(!OneToOne(group,hashes) || !OneToOne(following,more) ||
     following.Any(x=>x.I("ProviderCallSequence")!=after || !Binds(x,t,e,r+1,more,later) || !x.B("Succeeded")) ||
     CivicPanelClock(group[0].P("Delivery"),"Input") is not {} first ||
     CivicPanelClock(group[8].P("Delivery"),"Returned") is not {} retired ||
     CivicPanelClock(notes.P("Delivery"),"Input") is not {} resumed ||
     CivicPanelClock(gate.P("Delivery"),"Input") is not {} closed ||
     resumed.Frame!=retired.Frame || closed.Frame!=retired.Frame || resumed.Observation<=retired.Observation ||
     closed.Observation<=resumed.Observation || resumed.Time<=retired.Time || closed.Time<=resumed.Time)return null;
  var messages=request.List("messages").ToArray();
  if(messages.Length<=9)return null;
  var parent=messages[^10];var echo=parent.List("tool_calls").ToArray();
  if(parent.S("role")!="assistant" || echo.Length!=9)return null;
  var previous=source.List("messages").LastOrDefault();
  string fight="",gameKey="",loadKey="",role="",suffix="";int last=0;
  bool View(J v,RetiredStamp stamp){
   var m=v.P("Meta");
   if(gameKey=="" || loadKey=="" || role is not ("Attacker" or "Defender") ||
      m.S("GameId")!=gameKey || m.S("LoadId")!=loadKey || m.I("EmpireIndex")!=e || m.I("Turn")!=t ||
      !m.B("IsAlive") || m.P("WorldSeed").Known() || m.S("BridgeVersion")!="0.6.20" ||
      !HasRows(v,"UnavailableSections") || v.List("UnavailableSections").Any() ||
      CivicPanelClock(m,"")!=stamp || v.P("Military").List("ActiveBattles").ToArray() is not [var battle] ||
      battle.P("BattleGuid").Value()!=fight || battle.P("IsFinished").ValueKind!=JsonValueKind.False ||
      battle.S("BattleState")!="WaitingSandboxTurnBegin")return false;
   var q=battle.P("ViewerTurn");
   return q.I("EmpireIndex")==e && q.S("ViewerRole")==role && q.S("BattleState")==battle.S("BattleState") &&
      q.B("RequireManualBattles") && q.B("OwnContenderVerified") && q.B("PlayerControlEnabled") && q.P("ForceAIControl").ValueKind==JsonValueKind.False;
  }
  var now=first;PriorPanel? panel=null;string lastDigest="";
  for(int i=0;i<9;i++){
   var row=group[i];var d=row.P("Delivery");var msg=messages[messages.Length-9+i];
   string id=row.S("ToolCallId"),body=msg.S("content");
   if(row.I("ProviderCallSequence")!=seq || !Binds(row,t,e,r,hashes,menu) || !TypedEcho(echo[i],row) ||
      !row.B("Succeeded") || row.P("PendingVerification").ValueKind!=JsonValueKind.False ||
      row.P("IsEndTurnGate").ValueKind!=JsonValueKind.False || row.S("ErrorCode")!="" ||
      msg.S("role")!="tool" || msg.S("tool_call_id")!=id || msg.P("name").Known() && msg.S("name")!=shape[i] ||
      messages.Count(m=>m.S("role")=="tool" && m.S("tool_call_id")==id)!=1 ||
      d.I("Schema")!=1 || d.I("BodyChars")<=0 || !UpperDigest(d.S("BodySha256")) ||
      CivicPanelClock(d,"Input") is not {} pre || CivicPanelClock(d,"Returned") is not {} post)return null;
   if(i is >=1 and <=3){
    var (kind,native)=i switch{1=>("adjust_workplace_population","OrderMoveWorkplacePopulation"),
      2=>("enqueue_construction","OrderEnqueueConstructible"),_=>("diplomatic_action","OrderDiplomaticAction")};
    if(row.I("OrderRows")!=1 || row.I("VerifiedActions")!=1 || pre!=now || post.Frame<=pre.Frame ||
       post.Observation<=pre.Observation || post.Time<=pre.Time ||
       getPair(row,t,e,r,kind,native) is not {} pair || pair.PreSeq<=0 || i>1 && (long)last+2!=pair.PreSeq)return null;
    if(i==1){
     gameKey=pair.First.At("Meta.GameId").Value();loadKey=pair.First.At("Meta.LoadId").Value();
     role=pair.First.P("Military").List("ActiveBattles").FirstOrDefault().At("ViewerTurn.ViewerRole").Value();
    }
    if(!View(pair.First,pre) || !View(pair.Last,post))return null;
    if(i>1 && Digest(pair.First.GetRawText())!=lastDigest)return null;
    lastDigest=Digest(pair.Last.GetRawText());last=pair.PreSeq;now=post;
   }else{
    if(pre!=post || pre!=(i==0?first:retired) || row.I("OrderRows")!=0 || row.I("VerifiedActions")!=0 ||
       row.S("ReceiptId")!="" || row.P("Observation").Known() || d.P("OrderText").Known())return null;
    if(shape[i]=="view_panel"){
     J args;try{args=Parse(row.S("ArgumentsJson"));}catch(JsonException){return null;}
     if(!UniqueKeys(args) || args.S("tab")!=(i==0?"military":i==8?"empire":"cities"))return null;
     if(i==0){
      const string replacement="Previous battle command status (";
      fight=Match(args.S("targetId"),@"\Abattle:([1-9][0-9]{0,19})\z");
      if(!PositiveId(fight) || !WholeObject(args,2) || d.P("PanelAlert").Known() || d.P("ReadAlert").Known() ||
         body.Length>1000000 || !body.EndsWith("\r\n",StringComparison.Ordinal) || body[..^2]!=body.TrimEnd() ||
         body.Split(replacement,StringSplitOptions.None).Length!=2 || body.Contains("[Previous phase]") ||
         body.Contains("Previous round control was") || VerifiedBody(d,body)!=null ||
         !ReverseOldPanel(d,body[..^2],t,e,r+1,retired.Frame,out var restored) ||
         restored.Split("No `battle_command` available (",StringSplitOptions.None).Length!=2 || restored!=restored.TrimEnd())return null;
      panel=new(1,restored.Length,body.Length,true);continue;
     }
    }
   }
   if(VerifiedBody(d,body) is not {} clean || clean!=clean.TrimEnd() || i<8 && clean!=body)return null;
   if(i==8)suffix=body[clean.Length..];
  }
  if(panel==null || now.Frame!=retired.Frame || now.Observation>=retired.Observation || now.Time>=retired.Time ||
     !WaitingFooter(previous,suffix,t,e,r,retired.Frame))return null;
  return new(t,e,r,seq,after,9,3,first.Frame,first.Observation,now.Frame,now.Observation,retired.Frame,
      retired.Observation,resumed.Frame,resumed.Observation,suffix.Length,[panel]);
 }
}
