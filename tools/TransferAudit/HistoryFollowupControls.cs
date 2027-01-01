using J=System.Text.Json.JsonElement;
using System.Text.Json;
using System.Text.Json.Nodes;
using static Source;
internal sealed partial class Trial
{
 static void HistoryFollowupControls(Action<bool,string> check,Func<J,Action<JsonNode>,J> edit){
  CursorHistoryControls(check,edit);
   ProjectionControls(check,edit);
   WakeHistoryControls(check,edit);
   WakeMoveHistoryControls(check,edit);
  J Val(object data)=>JsonSerializer.SerializeToElement(data);
  void Case(bool b,string k)=>check(b,"HistoryFollowup."+k);
  string[] names=["view_panel","view_panel","view_panel","map_hex","map_route","map_route","move_army","city_workers","city_workers",
     "map_hex","map_route","view_panel","view_panel"];
  string[] menu=names.Distinct().ToArray();
  var clocks=new[]{(626,350),(632,353),(635,354),(638,355),(638,356),(639,357)};
  string Time(int j)=>DateTimeOffset.UnixEpoch.AddSeconds(clocks[j].Item2).ToString("O");
  string Start="[Player view T23 E1 F626]";
  string Old="[Superseded T23 E1 F626. Historical observation only. Use the current controls at F638, or refresh before acting.]";
  string Tick(int r)=>$"\n\n[T23 E1 turn response {r}/80] {81-r} response(s) left including this one.";
  const string expiry=" Tactical instructions from frames before T23 E1 F638 have expired. Check current controls before acting.";
  const string last=" Your observed decisions at frame 638: ActiveBattle 4321.";
  string footer=Tick(5)+expiry+last;
  string Core(int i)=>i<3?(Start+"\n").PadRight(new[]{4013,3098,1132}[i],(char)('a'+i)):"verified"+i;
  string Presented(int i)=>(i<3?Core(i).Replace(Start,Old):Core(i))+(i switch{0 or 4 or 5 or 10=>"\r\n",12=>footer,_=>""});
  J Row(int i){
   int a=i<=6?0:i<9?i-6:i<13?4:5;int b=i is >=6 and <=8?a+1:a;
   string name=i<13?names[i]:"move_army";string id="x"+i;
   string arg=name=="view_panel"?Val(new{tab=i<3?"military":i==11?"minors":"cultures",page=i+1}).GetRawText():"{}";
   return Val(new{ProviderCallSequence=i<13?87:91,Turn=23,EmpireIndex=1,Round=i<13?4:5,ToolName=name,ToolCallId=id,
      Succeeded=true,PendingVerification=false,IsEndTurnGate=false,ErrorCode="",OrderRows=a==b?0:1,VerifiedActions=a==b?0:1,
      ArgumentsJson=arg,Delivery=new{Schema=1,BodyChars=Core(i).Length,BodySha256=Digest(Core(i)),
        InputFrame=clocks[a].Item1,InputObservation=clocks[a].Item2,InputCapturedAtUtc=Time(a),
        ReturnedFrame=clocks[b].Item1,ReturnedObservation=clocks[b].Item2,ReturnedCapturedAtUtc=Time(b)}});
  }
  J[] items=Enumerable.Range(0,13).Select(Row).ToArray();J[] after=[Row(13)];
  var functions=menu.Select(n=>new{type="function",function=new{name=n}}).ToArray();
  var src=Val(new{tools=functions,messages=new[]{new{role="tool",content="earlier"+Tick(4)}}});
  var messages=new List<object>{new{role="assistant",tool_calls=items.Select(q=>new{id=q.S("ToolCallId"),type="function",
    function=new{name=q.S("ToolName"),arguments=q.S("ArgumentsJson")}}).ToArray()}};
  messages.AddRange(items.Select((q,i)=>new{role="tool",name=q.S("ToolName"),tool_call_id=q.S("ToolCallId"),content=Presented(i)}));
  var request=Val(new{tools=functions,messages});
  J Call(int n,int r,J[] batch,J doc)=>Val(new{Turn=23,EmpireIndex=1,Round=r,SubPhaseIndex=1,SubPhase=1,PhaseKind="Interactive",
    CallSequence=n,CallIndexWithinTurn=r,Succeeded=true,ParseSucceeded=true,WireMatches=true,HttpStatusCode=200,StreamRequested=false,
    SseChunkCount=0,RequestedModel="test",ServedModel="test",ActiveTools=menu,ActiveToolCount=menu.Length,
    RequestSha256=Digest(doc.GetRawText()),ReturnedToolDigests=batch.Select(q=>ToolDigest(q.S("ToolCallId"),q.S("ToolName"),q.S("ArgumentsJson")))});
  var c=Call(87,4,items,src);var d=Call(91,5,after,request);
  J View(int n)=>Val(new{Meta=new{Turn=23,EmpireIndex=1,GameId="g",LoadId="l",SandboxFrame=clocks[n].Item1,
    SeatObservationSequence=clocks[n].Item2,CapturedAtUtc=Time(n),IsAlive=true},
    UnavailableSections=Array.Empty<string>(),Military=new{ActiveBattles=new[]{new{BattleGuid=4321,IsFinished=false,BattleState="Confirmation"}}}});
  CivicFramePair? TestAction(J item,int t,int e,int r,string kind,string native){
   int n=Array.FindIndex(items,k=>k.S("ToolCallId")==item.S("ToolCallId"))-6;
   if(n is <0 or >2 || t!=23 || e!=1 || r!=4 || kind!=(n==0?"move_army":"adjust_workplace_population") ||
      native!=(n==0?"OrderGoTo":"OrderMoveWorkplacePopulation"))return null;
   return new(199+2*n,View(n),View(n+1),default,default);
  }
  PriorPanelGroup? Inspect(J? origin=null,J? receiver=null,J? source=null,J? delivered=null,J[]? group=null,J[]? following=null,
      Func<J,int,int,int,string,string,CivicFramePair?>? action=null)=>
    HistoryFollowup(origin??c,receiver??d,source??src,delivered??request,group??items,following??after,action??TestAction);
  var x=Inspect();
  Case(x is {Sent:87,Received:91,Tools:13,Orders:3,FooterChars:231,
      InputFrame:626,InputObservation:350,AfterFrame:638,AfterObservation:355,
      RetirementFrame:638,RetirementObservation:356,NextInputFrame:639,NextInputObservation:357},"clock");
  Case(x?.Panels is [{Slot:1,OriginalChars:4013,PresentedChars:4104,RendererCRLF:true},
    {Slot:2,OriginalChars:3098,PresentedChars:3187,RendererCRLF:false},
    {Slot:3,OriginalChars:1132,PresentedChars:1221,RendererCRLF:false}],"renderer");
  Case(Enumerable.Range(0,3).All(i=>VerifiedBody(items[i].P("Delivery"),Presented(i))==null),"never-full");
  Case(!SharedHistoryClock(items[^1].P("Delivery"),Presented(12),23,1,5,638,"Interactive"),"distinct-footer");
  bool Wrong(int i,string text)=>Inspect(delivered:edit(request,p=>p["messages"]![i+1]!["content"]=text))==null;
  bool Broken(int i,Action<JsonNode> changed){
   var group=items.ToArray();group[i]=edit(group[i],changed);return Inspect(group:group)==null;
  }
  Case(Wrong(0,Presented(0)+"\r\n") && Wrong(1,Presented(1)+"\n") && Wrong(2,Presented(2)+" "),"extra-whitespace");
  Case(Wrong(0,Presented(0).Replace("F638","F639")) && Wrong(1,Presented(1).Replace("F626","F627")),"wrong-frame");
  Case(Wrong(1,Presented(1).Replace("E1","E0")) && Wrong(1,Presented(1).Replace("T23","T24")),"wrong-seat-turn");
  Case(Wrong(0,Presented(0).Replace("Historical","Current")) && Wrong(1,Presented(1)+"!") && Wrong(0,Presented(2)),"wrong-panel");
  Case(Wrong(0,Core(0)) && Wrong(0,"[Compacted earlier read-only output from Round 4]"),"non-expired");
  Case(Wrong(3,Presented(3)+"x") && Wrong(5,Presented(5)+"\r\n") && Wrong(8,Presented(8)+" changed"),"companion");
  Case(Wrong(12,Presented(12)+footer) && Wrong(12,Presented(12).Replace("F638","F639")),"footer-clock");
  Case(Wrong(12,Presented(12).Replace("4321","4322")) && Wrong(12,Presented(12).Replace("ActiveBattle","Result")),"footer-battle");
  Case(Wrong(12,Presented(12).Replace("76 response","75 response")) && Wrong(12,Presented(12).Replace("5/80","5/81")),"counter");
  Case(Wrong(12,Presented(12).Replace(expiry,"")) && Wrong(12,Presented(12)+" tail"),"unexpected-suffix");
  Case(Inspect(source:edit(src,w=>w["messages"]![0]!["content"]="other"+Tick(3)))==null &&
    Inspect(source:edit(src,w=>w["messages"]![0]!["content"]=Tick(4)+Tick(4)))==null,"prior-control");
  Case(Broken(0,p=>p["Delivery"]!["BodySha256"]=Digest("other")) && Broken(1,p=>p["Delivery"]!["BodyChars"]=3096),"panel-proof");
  Case(Broken(0,p=>p["Delivery"]!["InputFrame"]=627) && Broken(1,p=>p["Delivery"]!["ReturnedObservation"]=351),"panel-clock");
  Case(Broken(1,p=>p["PendingVerification"]=true) && Broken(2,p=>p["IsEndTurnGate"]=true),"blocked");
  Case(Broken(6,p=>p["OrderRows"]=2) && Broken(7,p=>p["VerifiedActions"]=0) && Broken(8,p=>p["Succeeded"]=false),"action-status");
  Case(Broken(7,p=>p["Delivery"]!["InputCapturedAtUtc"]=Time(0)) && Broken(8,p=>p["Delivery"]!["ReturnedFrame"]=636),"action-clock");
  Case(Broken(9,p=>p["Delivery"]!["ReturnedObservation"]=355) && Broken(11,p=>p["Delivery"]!["InputCapturedAtUtc"]=Time(3)),"final-read");
  Case(Inspect(following:[edit(after[0],p=>p["Delivery"]!["InputObservation"]=356)])==null &&
       Inspect(following:[edit(after[0],p=>p["Delivery"]!["InputFrame"]=638)])==null,"later-order");
  Case(Inspect(origin:edit(c,p=>p["SubPhaseIndex"]=2))==null && Inspect(receiver:edit(d,p=>p["CallIndexWithinTurn"]=6))==null,"subphase");
  Case(Inspect(receiver:edit(d,p=>p["ParseSucceeded"]=false))==null && Inspect(receiver:edit(d,p=>p["EmpireIndex"]=0))==null,"receiver");
  Case(Inspect(source:edit(src,p=>p["tools"]!.AsArray().RemoveAt(0)))==null &&
       Inspect(delivered:edit(request,p=>p["tools"]![0]!["function"]!["name"]="else"))==null,"menu");
  Case(Inspect(delivered:edit(request,p=>p["messages"]![0]!["tool_calls"]![2]!["function"]!["arguments"]="{}"))==null &&
       Inspect(delivered:edit(request,p=>p["messages"]![3]!["tool_call_id"]="x0"))==null,"echo");
  Case(Inspect(delivered:edit(request,p=>p["messages"]!.AsArray().RemoveAt(5)))==null &&
       Inspect(delivered:edit(request,p=>p["messages"]!.AsArray().Add(p["messages"]![1]!.DeepClone())))==null,"incomplete-or-repeated");
  Case(Inspect(action:(a,b,c,d,e,f)=>null)==null,"no-bound-actions");
  Case(Inspect(action:(a,b,c,d,e,f)=>TestAction(a,b,c,d,e,f)! with{PreSeq=199})==null,"reused-index");
  bool BadView(Action<JsonNode> change)=>Inspect(action:(a,b,c,d,e,f)=>{
    var y=TestAction(a,b,c,d,e,f)!;return y with{Last=edit(y.Last,change)};})==null;
  Case(BadView(n=>n["Meta"]!["LoadId"]="other") && BadView(n=>n["Meta"]!["EmpireIndex"]=2),"load");
  Case(BadView(n=>n["Military"]!["ActiveBattles"]![0]!["IsFinished"]=true) &&
    BadView(n=>n["Military"]!["ActiveBattles"]![0]!["BattleState"]="Deployment"),"state");
  Case(BadView(n=>n["Military"]!["ActiveBattles"]!.AsArray().Clear()) &&
    BadView(n=>n["Military"]!["ActiveBattles"]!.AsArray().Add(n["Military"]!["ActiveBattles"]![0]!.DeepClone())),"not-unique");
 }
}
