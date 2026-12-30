using J=System.Text.Json.JsonElement;
using System.Text.Json;
using System.Text.Json.Nodes;
using static Source;
internal sealed partial class Trial
{
 static void CursorHistoryControls(Action<bool,string> check,Func<J,Action<JsonNode>,J> edit){
  J Val(object p)=>JsonSerializer.SerializeToElement(p);
  void Test(bool ok,string k)=>check(ok,"CursorHistory."+k);
  string[] names=["view_panel","view_panel","map_hex","view_panel","army_cursor_order","battle_preview",
    "map_route","map_route","map_hex","inspect_definition","view_panel","view_panel","read_manual","battle_command"];
  string[] menu=names.Distinct().ToArray();
  var clocks=new[]{(69,46),(77,54),(77,55),(94,60)};
  string Time(int k)=>DateTimeOffset.UnixEpoch.AddSeconds(clocks[k].Item2).ToString("O");
  const string prefix="[Player view T23 E1 F69]";
  const string old="[Superseded T23 E1 F69. Historical observation only. Use the current controls at F77, or refresh before acting.]";
  string Tick(int n)=>$"\n\n[T23 E1 turn response {n}/80] {81-n} response(s) left including this one.";
  string note=Tick(5)+" Tactical instructions from frames before T23 E1 F77 have expired. Check current controls before acting."+
    " Your observed decisions at frame 77: ActiveBattle 8364.";
  const string declined="[Player view T23 E1 F77]\nERROR [BattlePreviewUnavailable] RequestBattlePreview returned IsValid=false and IsFinished=false. "+
    "The request completed. IsFinished=false means the battle was not marked finished. No result is pending. "+
    "The game supplied no rejection reason. No order was sent. Do not repeat this same preview until position, locks, or diplomacy change. "+
    "(ProcessBattlePreviewRequest sets IsValid=false when DepartmentOfBattles.CheckBattleCombinations rejects the pairing.)\n"+
    "Your observations at frame 80 (preview frame 80) are separate from the engine verdict. Your armyId=4132 has IsLocked=False, "+
    "IsLockedByBattle=False. Your armyId=4132 has MP=\u00604.0/4.0\u0060 (\u0060100%\u0060).\r\n"+
    "[DirectEngagementPreview] Status=EngineInvalid (read-only; no order sent).\r\n"+
    "[ApproachRoutePreview] Status=Omitted — no route fields supplied; direct engagement preview only.\n"+
    "[BattleCreationEligibility] Visible=true@F80 | Previewable=false | DirectOrderValid=unverified@F80 | GoToOrderValid=omitted | "+
    "PublicReason=none (boolean-only refusal; engine supplied no reason)";
  string Original(int i)=>i switch{0 or 1 or 3=>prefix+"\nHistory "+i,5=>declined,_=>"read"+i};
  string Wire(int i)=>Original(i).Replace(prefix,old)+(i switch{0 or 7=>"\r\n",12=>note,_=>""});
  J Row(int i){
   int an=i<=4?0:i==13?3:2;int bn=i==4?1:an;
   string arg=i switch{0 or 1 or 3=>Val(new{tab="military",page=i+1}).GetRawText(),
    5=>Val(new{armyId="4132",targetX=7,targetY=23}).GetRawText(),10 or 11=>Val(new{tab="cities",page=i-9}).GetRawText(),
    13=>Val(new{action="confirm",battleId="8364"}).GetRawText(),_=>"{}"};
   return Val(new{Turn=23,EmpireIndex=1,Round=i<13?4:5,ProviderCallSequence=i<13?8:17,ToolCallId="yc"+i,ToolName=names[i],
      ArgumentsJson=arg,Succeeded=i!=5,PendingVerification=false,IsEndTurnGate=false,ErrorCode=i==5?"BattlePreviewUnavailable":"",
      OrderRows=i==4?1:0,VerifiedActions=i==4?1:0,Delivery=new{Schema=1,BodyChars=Original(i).Length,BodySha256=Digest(Original(i)),
      InputFrame=clocks[an].Item1,InputObservation=clocks[an].Item2,InputCapturedAtUtc=Time(an),
      ReturnedFrame=clocks[bn].Item1,ReturnedObservation=clocks[bn].Item2,ReturnedCapturedAtUtc=Time(bn)}});
  }
  var batch=Enumerable.Range(0,13).Select(Row).ToArray();
  J[] following=[Row(13)];
  var functions=menu.Select(n=>new{type="function",function=new{name=n}}).ToArray();
  var source=Val(new{tools=functions,messages=new[]{new{role="tool",content="previous"+Tick(4)}}});
  J RequestOf(J[] group){
   var whole=new List<object>{new{role="assistant",tool_calls=group.Select(k=>new{id=k.S("ToolCallId"),type="function",
      function=new{name=k.S("ToolName"),arguments=k.S("ArgumentsJson")}}).ToArray()}};
   whole.AddRange(group.Select((k,i)=>new{role="tool",name=k.S("ToolName"),tool_call_id=k.S("ToolCallId"),content=Wire(i)}));
   return Val(new{tools=functions,messages=whole});
  }
  var request=RequestOf(batch);
  J Call(int n,int r,J[] group,J doc)=>Val(new{Turn=23,EmpireIndex=1,Round=r,SubPhaseIndex=1,SubPhase=1,PhaseKind="Interactive",
    CallSequence=n,CallIndexWithinTurn=r,Succeeded=true,ParseSucceeded=true,WireMatches=true,HttpStatusCode=200,StreamRequested=false,
    SseChunkCount=0,RequestedModel="test",ServedModel="test",ActiveTools=menu,ActiveToolCount=menu.Length,
    RequestSha256=Digest(doc.GetRawText()),ReturnedToolDigests=group.Select(q=>ToolDigest(q.S("ToolCallId"),q.S("ToolName"),q.S("ArgumentsJson")))});
  J View(int n)=>Val(new{Meta=new{Turn=23,EmpireIndex=1,GameId="g",LoadId="l",SandboxFrame=clocks[n].Item1,
    SeatObservationSequence=clocks[n].Item2,CapturedAtUtc=Time(n),IsAlive=true},
    UnavailableSections=Array.Empty<string>(),Military=new{ActiveBattles=new[]{new{BattleGuid=8364,IsFinished=false,BattleState="Confirmation"}}}});
  CivicFramePair? Confirm(J row,int t,int seat,int round,string kind,string order)=>
    row.S("ToolCallId")=="yc4" && kind=="army_cursor_order" && order=="OrderSplitAndGoTo" && t==23 && seat==1 && round==4?
    new(13,View(0),View(1),default,default):null;
  PriorPanelGroup? Observe(J[]? rows=null,J[]? follow=null,J? wire=null){
    var items=rows??batch;var after=follow??following;var got=wire??RequestOf(items);
    return HistoryFollowup(Call(8,4,items,source),Call(17,5,after,got),source,got,items,after,Confirm);
  }
  bool Corrupt(int i,Action<JsonNode> act){
   var changed=batch.ToArray();changed[i]=edit(changed[i],act);return Observe(rows:changed)==null;
  }
  bool Denied(string s){
   var changed=batch.ToArray();changed[5]=edit(changed[5],n=>{n["Delivery"]!["BodyChars"]=s.Length;n["Delivery"]!["BodySha256"]=Digest(s);});
   return Observe(rows:changed,wire:edit(request,n=>n["messages"]![6]!["content"]=s))==null;
  }
  bool BadConfirm(Action<JsonNode> act)=>Observe(follow:[edit(following[0],act)])==null;
  var x=Observe();
  Test(x is {Sent:8,Received:17,Tools:13,Orders:1,FooterChars:229,InputFrame:69,InputObservation:46,AfterFrame:77,
    AfterObservation:54,RetirementFrame:77,RetirementObservation:55,NextInputFrame:94,NextInputObservation:60},"all-clocks");
  Test(x?.Panels is [{Slot:1,RendererCRLF:true},{Slot:2,RendererCRLF:false},{Slot:4,RendererCRLF:false}],"alternating");
  Test(x?.RefusedPreview is {Slot:6,InputFrame:77,InputObservation:55,ReturnedFrame:77,ReturnedObservation:55,
    ObservationLabelFrame:80,PreviewLabelFrame:80,EligibilityLabelFrame:80,BodyChars:1041,
    Tool:"battle_preview",ErrorCode:"BattlePreviewUnavailable",Succeeded:false,Orders:0,ExactBody:true,PreviewCredit:0},"refusal-only");
  Test(Corrupt(5,p=>p["Succeeded"]=true) && Corrupt(5,p=>p.AsObject().Remove("Succeeded")),"false-required");
  Test(Corrupt(5,p=>p["OrderRows"]=1) && Corrupt(5,p=>p["VerifiedActions"]=1) && Corrupt(5,p=>p["ReceiptId"]="other"),"no-order");
  Test(Corrupt(5,p=>p["PendingVerification"]=true) && Corrupt(5,p=>p["IsEndTurnGate"]=true),"no-pending");
  Test(Corrupt(5,p=>p["ErrorCode"]="BattlePreviewTimedOut") && Corrupt(5,p=>p["ErrorCode"]=""),"denial-code");
  Test(Corrupt(6,p=>{p["Succeeded"]=false;p["ErrorCode"]="BattlePreviewUnavailable";}),"extra-failure");
  Test(Corrupt(5,p=>p["ToolName"]="map_hex") && Corrupt(4,p=>p["ToolName"]="move_army"),"typed-tools");
  Test(Corrupt(5,p=>p["ArgumentsJson"]="{\"armyId\":\"4133\",\"targetX\":7,\"targetY\":23}") &&
    Corrupt(5,p=>p["ArgumentsJson"]="{\"armyId\":\"4132\",\"targetX\":7,\"targetY\":23,\"maxTurns\":1}"),"selection");
  Test(Corrupt(5,p=>p["Delivery"]!["ReturnedFrame"]=80) && Corrupt(5,p=>p["Delivery"]!["InputObservation"]=54),"delivery-clock");
  Test(Corrupt(5,p=>p["Delivery"]!["BodySha256"]=Digest("other")) && Corrupt(5,p=>p["Delivery"]!["PanelAlert"]=new JsonObject()),"delivery-digest");
  Test(Denied(declined.Replace("F77","F80")) && Denied(declined.Replace("E1 F77","E2 F77")),"bad-header");
  Test(Denied(declined.Replace("observations at frame 80","observations at frame 81")) &&
       Denied(declined.Replace("preview frame 80","preview frame 77")),"bad-inner");
  Test(Denied(declined.Replace("80","77")) && Denied(declined.Replace("80","94")) && Denied(declined.Replace("80","68")),"reversed");
  Test(Denied(declined.Replace("Visible=true@F80","Visible=true@F77")) &&
       Denied(declined.Replace("unverified@F80","unverified@F77")),"eligibility");
  Test(Denied(declined.Replace("Previewable=false","Previewable=true")) &&
       Denied(declined.Replace("GoToOrderValid=omitted","GoToOrderValid=true")),"false-success");
  Test(Denied(declined.Replace("IsValid=false","IsValid=true")) && Denied(declined.Replace("IsFinished=false","IsFinished=true")),"verdict");
  Test(Denied(declined.Replace("Status=EngineInvalid","Status=Confirmed")) && Denied(declined.Replace("Status=Omitted","Status=Unavailable")),"not-a-route");
  Test(Denied(declined.Replace("No order was sent.","Order sent.")) && Denied(declined+"\nSUCCESS:"),"order-claim");
  Test(Denied(declined.Replace("4132","4131")) && Denied(declined.Replace("Your armyId=4132 has MP","Your armyId=4134 has MP")),"actor");
  Test(Denied(declined.Replace("IsLocked=False","IsLocked=True")) && Denied(declined.Replace("100%","100% (confirmed)")),"unexpected-facts");
  Test(BadConfirm(n=>n["ArgumentsJson"]="{\"action\":\"confirm\",\"battleId\":\"8365\"}") &&
       BadConfirm(n=>n["ArgumentsJson"]="{\"action\":\"end_round\",\"battleId\":\"8364\"}"),"wrong-battle");
  Test(BadConfirm(n=>n["Delivery"]!["InputFrame"]=80) && BadConfirm(n=>n["Delivery"]!["InputObservation"]=55),"resumption");
  Test(Corrupt(3,n=>n["Delivery"]!["ReturnedFrame"]=77) && Corrupt(8,n=>n["Delivery"]!["ReturnedFrame"]=80),"wrong-read-clocks");
  Test(Observe(wire:edit(request,n=>n["messages"]![13]!["content"]=Wire(12).Replace("F77","F80")))==null &&
       Observe(wire:edit(request,n=>n["messages"]![4]!["content"]=Wire(3).Replace("F77","F94")))==null,"wrong-retirement");
 }
}
