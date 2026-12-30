using System.Text.Json;
using System.Text.Json.Nodes;
using J=System.Text.Json.JsonElement;
using static Source;
internal sealed partial class Trial
{
  static void ProjectionControls(Action<bool,string> check,Func<J,Action<JsonNode>,J> edit){
    J V(object o)=>JsonSerializer.SerializeToElement(o);
    void Assert(bool ok,string key)=>check(ok,"Projection."+key);
    const string head="[Player view T36 E2 F56]\n";
    const string title="[Superseded T36 E2 F56. Historical observation only. Use the current controls at F62, or refresh before acting.]\n";
    const string notice="- Current observations updated\n  - Current seat\n\n";
    const string expired=" Tactical instructions from frames before T36 E2 F62 have expired. Check current controls before acting.";
    const string manual="\nManual input for E2 at T36 F62. Instant resolution and AI delegation are disabled.\n"+
       "battleId=4321, phase=Deployment. Inspect view_panel(tab=\"military\",targetId=\"battle:4321\"). Use end_deployment to finish this phase.";
    const string palette="\n[Dynamic Palette Update — Newly Mounted Tool(s) Now Active in Your Function List for the Next Round: \u0060battle_command\u0060]";
    const string removed="\n[Dynamic Palette Update — Unmounted Action Tool(s) After Mid-Turn State Change: \u0060acknowledge_report\u0060 (\u0060NoPendingReport\u0060) (live palette tracks current Influence/Money/MP/targets rather than turn-start HUD labels)]";
    string Tick(int r)=>$"\n\n[T36 E2 turn response {r}/80] {81-r} response(s) left including this one.";
    string Time(int o)=>DateTimeOffset.UnixEpoch.AddSeconds(o).ToString("O");
    object Seal(string s)=>new{Chars=s.Length,Sha256=Digest(s)};
    for(int mode=0;mode<5;mode++){
      int n=new[]{13,10,6,12,13}[mode],first=new[]{4,2,4,7,3}[mode],end=mode==4?first+1:first,r=mode==2?1:3;
      int[] slots=mode switch{0=>[0,2,3],1=>[0,1],2=>[3],3=>[0,1,3],_=>[1]};
      bool dead=mode is 1 or 3 or 4,deploy=mode is 1 or 3,draft=mode==3,delta=mode==0;
      string battle=mode is 2 or 4?"":" Your observed decisions at frame 62: "+(draft?"SurrenderDraft 1:Draft:force, ":"")+"ActiveBattle 4321.";
      string suffix=(delta?palette:mode==2?removed:"")+Tick(r+1)+(dead?expired:"")+battle+(deploy?manual:"");
      string Name(int i)=>i>=first && i<=end ? mode switch{1=>"enact_civic",2=>"acknowledge_report",_=>"city_queue"} :
            slots.Contains(i)?"view_panel":mode==1 && i==6?"army_cursor_preview":i==n-1?mode switch{
                2=>"view_panel",4=>"send_feedback",0=>"map_pins",_=>"inspect_definition"}:"map_hex";
      bool CR(int i)=>i<2 && deploy;
      string Lead(int i)=>i==0 && delta?notice:"";
      string Answer(int i)=>"[Panel page 1/1]\n## Unit "+(100+i);
      string Core(int i)=>slots.Contains(i)?head+Lead(i)+Answer(i):"signed"+i;
      string Present(int i)=>(slots.Contains(i)?title+Core(i)[head.Length..]:Core(i))+
            (i==n-1?suffix:CR(i)?"\r\n":"");
      J Row(int i){
        int start=i<=first?43:i<=end?44:i<n?46:48,finish=i>=first && i<=end?i==end?45:44:start;
        int Frame(int o)=>o switch{43=>56,44=>59,48=>65,_=>62};
        int count=start==finish?0:mode is 0 or 3?2:1;
        string name=Name(i),id="t"+i,args=name=="view_panel"?V(new{tab=slots.Contains(i)?"military":"empire"}).GetRawText():"{}";
        bool err=mode==1 && i==6;
        object? alert=Lead(i)==""?null:new{Schema=1,ToolDigest=ToolDigest(id,name,args),HeaderChars=head.Length,Leading=Seal(Lead(i)),Answer=Seal(Answer(i))};
        return V(new{ProviderCallSequence=i<n?21:29,Turn=36,EmpireIndex=2,Round=i<n?r:r+1,ToolName=name,ToolCallId=id,
          Succeeded=!err,PendingVerification=false,IsEndTurnGate=false,ErrorCode=err?"CursorSelection":"",OrderRows=count,
          VerifiedActions=count,ArgumentsJson=args,StateDiffSummary=FirstAlertLine(Lead(i)),Delivery=new{
          Schema=1,BodyChars=Core(i).Length,BodySha256=Digest(Core(i)),PanelAlert=alert,InputFrame=Frame(start),InputObservation=start,
          InputCapturedAtUtc=Time(start),ReturnedFrame=Frame(finish),ReturnedObservation=finish,ReturnedCapturedAtUtc=Time(finish)}});
      }
      var batch=Enumerable.Range(0,n).Select(Row).ToArray();J[] following=[Row(n)];
      string[] fresh=Enumerable.Range(0,n+1).Select(Name).Append("battle_command").Distinct().ToArray();
      string[] old=delta?fresh.Where(x=>x!="battle_command").ToArray():fresh;
      if(mode==2)fresh=fresh.Where(x=>x!="acknowledge_report").ToArray();
      object[] Menu(string[] tools)=>tools.Select(x=>(object)new{type="function",function=new{name=x}}).ToArray();
      var messages=new List<object>{new{role="system"},new{role="user"}};
      if(r>1)messages.Add(new{role="tool",tool_call_id="old",name="view_panel",content=(dead?head:"")+"earlier"+Tick(r)});
      var sent=V(new{tools=Menu(old),messages});int pos=messages.Count+1;
      messages.Add(new{role="assistant",tool_calls=batch.Select(q=>new{id=q.S("ToolCallId"),type="function",
        function=new{name=q.S("ToolName"),arguments=q.S("ArgumentsJson")}}).ToArray()});
      messages.AddRange(batch.Select((q,i)=>new{role="tool",name=q.S("ToolName"),tool_call_id=q.S("ToolCallId"),content=Present(i)}));
      var got=V(new{tools=Menu(fresh),messages});
      J Call(int seq,int rr,J[] rows,J doc,string[] menu)=>V(new{CallSequence=seq,Turn=36,EmpireIndex=2,Round=rr,
        CallIndexWithinTurn=rr,SubPhase=1,SubPhaseIndex=1,PhaseKind="Interactive",Succeeded=true,ParseSucceeded=true,
        WireMatches=true,HttpStatusCode=200,StreamRequested=false,SseChunkCount=0,RequestedModel="test",ServedModel="test",
        ExcludedTools=new{acknowledge_report="NoPendingReport"},FinishReason="tool_calls",CompactionApplied=false,CompactionTruncatedChars=0,ActiveTools=menu,ActiveToolCount=menu.Length,
        RequestSha256=Digest(doc.GetRawText()),ReturnedToolDigests=rows.Select(q=>ToolDigest(q.S("ToolCallId"),q.S("ToolName"),q.S("ArgumentsJson")))});
      J a=Call(21,r,batch,sent,old),b=Call(29,r+1,following,got,fresh);
      J View(int o){
        bool empty=mode is 2 or 4;
        string phase=deploy?"Deployment":mode==4?"ContenderRound":"Confirmation";
        int tile=8+o%2;
        object[] locks=empty?[]:[new{Category="ActiveBattle",ReferenceId="4321"}];
        if(draft)locks=[new{Category="SurrenderTerms",ReferenceId="1"},..locks];
        object fight=empty?new{BattleGuid=0,BattleState=phase,IsFinished=false,ViewerTurn=(object?)null,
          ViewerBattleSlot=0,AttackerMainArmyGuid=0,DefenderMainArmyGuid=0,AttackerEmpireIndex=-1,DefenderEmpireIndex=-1,
          ArenaSize=-1,EmpirePlayingIndex=-1,BattleUnits=Array.Empty<object>(),Reinforcements=Array.Empty<object>(),
          BattleTileIndex=tile,BattleColumn=tile%5,BattleRow=tile/5}:new{BattleGuid=4321,BattleState=phase,IsFinished=false,
          ViewerTurn=new{EmpireIndex=2,BattleState=phase,OwnContenderVerified=true,PlayerControlEnabled=true,RequireManualBattles=true,
            ForceAIControl=false,CanConfirmNow=true,OwnConfirmationReady=false,DeploymentReady=false}};
        return V(new{Meta=new{Turn=36,EmpireIndex=2,GameId="game",LoadId="load",IsAlive=true,SeatObservationSequence=o,WorldWidth=5,WorldHeight=5,
          CapturedAtUtc=Time(o),SandboxFrame=o==43?56:o==44?59:62,MandatoryTurnBlockers=locks},UnavailableSections=Array.Empty<string>(),
          Diplomacy=new{SurrenderPropositions=draft?[new{EmpireToFill=2,WinnerEmpireIndex=2,LoserEmpireIndex=1,EditorSlot="ForcedOtherToSurrenderProposition",Status="None"}]:Array.Empty<object>()},
          Military=new{ActiveBattles=new[]{fight}},
          Map=new{HexTilesIncluded=true,ExploredHexTiles=new[]{new{TileIndex=tile,Column=tile%5,Row=tile/5,VisibilityState="LiveVisible"}}}});
      }
      CivicFramePair? Pair(J x){
        var d=x.P("Delivery");
        return new(1+2*(d.I("InputObservation")-43),View(d.I("InputObservation")),View(d.I("ReturnedObservation")),default,default);
      }
      ProjectionBatch? Run(J? packet=null,J? after=null,J[]? tools=null,Func<J,CivicFramePair?>? read=null,int[]? retired=null,int limit=80)=>
        ProjectBatch(a,after??b,sent,packet??got,tools??batch,following,retired??slots,read??Pair,limit);
      J Msg(int i,string value)=>edit(got,z=>z["messages"]![pos+i]!["content"]=value);
      J[] Mutate(int k,Action<JsonNode> action)=>batch.Select((x,i)=>i==k?edit(x,action):x).ToArray();
      var test=Run();string tag="batch"+mode+".";
      Assert(test!=null && test.Pages.Select(p=>p.SlotZero).SequenceEqual(slots) && test.Pages.Count(p=>p.Alert)==(delta?1:0) &&
        test.Pages.Count(p=>p.Form=="ExactHeadingAndRendererCRLF")== (deploy?2:0) && test.Commands==(mode is 0 or 3 or 4?2:1) &&
        test.SourceFrame==56 && test.OrderFrame==62 && test.OrderObservation==45 && test.RetiredObservation==46 && test.ResumedFrame==65 &&
        test.FailedReads==(mode==1?1:0) && test.ExpiryReminder==dead,tag+"reconstructed");
      void Block(string label,Action<JsonNode> mut,bool firstView=false){
        CivicFramePair Broken(J x){
          var pair=Pair(x)!;
          return firstView ? pair with{First=edit(pair.First,mut)}:pair with{Last=edit(pair.Last,mut)};
        }
        Assert(Run(read:Broken)==null,tag+label);
      }
      JsonNode Pin(JsonNode n)=>n["Military"]!["ActiveBattles"]![0]!;
      if(mode is 2 or 4){
        Assert(test!.PublicPinsOnly,tag+"zeroOnly");
        Block("notZero",z=>Pin(z)["BattleGuid"]=123);
        Block("startNotZero",z=>Pin(z)["BattleGuid"]=123,true);
        Block("zeroText",z=>Pin(z)["BattleGuid"]="0");
        Block("missingGuid",z=>Pin(z).AsObject().Remove("BattleGuid"));
        Block("native",z=>Pin(z)["NativeBattleIndex"]=0);
        Block("slot",z=>Pin(z)["ViewerBattleSlot"]=1);
        Block("viewer",z=>Pin(z)["ViewerTurn"]=new JsonObject());
        Block("missingViewer",z=>Pin(z).AsObject().Remove("ViewerTurn"));
        Block("unmasked",z=>Pin(z)["AttackerMainArmyGuid"]=123);
        Block("report",z=>Pin(z)["Report"]=new JsonObject());
        Block("unit",z=>Pin(z)["BattleUnits"]=new JsonArray(1));
        Block("done",z=>Pin(z)["IsFinished"]=true);
        Block("approaching",z=>Pin(z)["BattleState"]="Deployment");
        Block("unverified",z=>Pin(z).AsObject().Remove("EmpirePlayingIndex"));
        Block("blocker",z=>z["Meta"]!["MandatoryTurnBlockers"]!.AsArray().Add(new JsonObject()));
        Block("fog",z=>z["Map"]!["ExploredHexTiles"]![0]!["VisibilityState"]="ExploredFogged");
        Block("copy",z=>z["Map"]!["ExploredHexTiles"]!.AsArray().Add(z["Map"]!["ExploredHexTiles"]![0]!.DeepClone()));
        Assert(Run(Msg(n-1,Present(n-1)+manual))==null,tag+"controlText");
      }else{
        Assert(!test!.PublicPinsOnly,tag+"hasControls");
        Block("controlledZero",z=>Pin(z)["BattleGuid"]=0);
      }
      int k=slots[0];string original=Present(k);
      Assert(Run(Msg(k,original.Replace("F62","F65")))==null,tag+"laterClock");
      Assert(Run(Msg(k,original.Replace("T36 E2","T36 E1")))==null,tag+"seat");
      Assert(Run(Msg(k,original.Replace("Unit","unit")))==null,tag+"oneByte");
      Assert(Run(Msg(k,original.TrimEnd()+"\n"))==null,tag+"bareLF");
      Assert(Run(Msg(k,original.TrimEnd()+"\r\n\r\n"))==null,tag+"twoEOL");
      Assert(Run(Msg(k,original.TrimEnd()+" "))==null,tag+"space");
      Assert(Run(Msg(k,Core(k)))==null,tag+"verbatim");
      Assert(Run(Msg(n-1,Present(n-1)+"!"))==null,tag+"footer");
      Assert(Run(Msg(n-1,Core(n-1)+Tick(r+1)))==null,tag+"droppedNotice");
      Assert(Run(read:x=>null)==null,tag+"noAction");
      Assert(Run(read:x=>Pair(x)! with{Last=edit(Pair(x)!.Last,z=>z["Meta"]!["LoadId"]="other")})==null,tag+"crossLoad");
      Assert(Run(tools:Mutate(k,z=>z["Delivery"]!["BodySha256"]=Digest("edited")))==null,tag+"digest");
      Assert(Run(tools:Mutate(k,z=>z["Delivery"]!["BodyChars"]=Core(k).Length-1))==null,tag+"length");
      Assert(Run(tools:Mutate(k,z=>z["Delivery"]!["ReturnedObservation"]=44))==null,tag+"clock");
      if(mode==1)Assert(Run(tools:Mutate(6,z=>z["ErrorCode"]="Other"))==null,tag+"cursorOnly");
      if(draft)Assert(Run(Msg(n-1,Present(n-1).Replace("1:Draft","0:Draft")))==null,tag+"draftRecipient");
      if(!delta)continue;
      Assert(Run(after:edit(b,z=>z["CompactionApplied"]=true))==null,tag+"compacted");
      Assert(Run(after:edit(b,z=>z["CompactionTruncatedChars"]=1))==null,tag+"droppedChar");
      Assert(Run(after:edit(b,z=>z["BudgetCheck"]=new JsonObject{["WireCompaction"]=new JsonObject{["Applied"]=true}}))==null,tag+"wire");
      Assert(Run(after:edit(b,z=>z["CallIndexWithinTurn"]=r+2))==null,tag+"skip");
      Assert(Run(after:edit(b,z=>z["Succeeded"]=false))==null,tag+"noSuccess");
      Assert(Run(after:edit(b,z=>z["SubPhaseIndex"]=2))==null,tag+"subphase");
      Assert(Run(after:edit(b,z=>z["RequestSha256"]="a"))==null,tag+"requestDigest");
      Assert(Run(edit(got,z=>z["messages"]![pos-2]!["content"]="other"))==null,tag+"changedPrefix");
      Assert(Run(edit(got,z=>z["messages"]![pos]!["tool_call_id"]="t2"))==null,tag+"alias");
      Assert(Run(edit(got,z=>z["messages"]![pos-1]!["tool_calls"]![0]!["function"]!["arguments"]="{}"))==null,tag+"otherArgs");
      Assert(Run(edit(got,z=>z["messages"]!.AsArray().RemoveAt(pos+1)))==null,tag+"droppedSibling");
      Assert(Run(tools:Mutate(0,z=>z["Delivery"]!["PanelAlert"]!["Leading"]!["Sha256"]=Digest("x")))==null,tag+"alert");
      Assert(Run(tools:Mutate(0,z=>z["Delivery"]!["PanelAlert"]=null))==null,tag+"unmarkedAlert");
      Assert(Run(tools:Mutate(first,z=>z["VerifiedActions"]=1))==null,tag+"oneOfTwoOrders");
      Assert(Run(Msg(first,Present(first)+"\nextra"))==null,tag+"unboundTail");
      Assert(Run(retired:[0,3])==null,tag+"missingPanel");
      Assert(Run(limit:79)==null,tag+"limit");
    }
    J Entry(bool post)=>V(new{Turn=36,Seat=2,ActionId="item_1",BatchId="item_0",ToolName="city_queue",ActionType="enqueue_construction",
      NativeOrder="OrderEnqueueConstructible",ItemIndex=2,BatchTotal=2,RelativePath="sample",Sha256=Digest("view"),
      Seq=post?14:13,Stage=post?"post_accept":"pre_action",Disposition=post?"confirmed":"pre_action"});
    bool Item(J last)=>ProjectionItem(Entry(false),last,"item",1,2,36,2);
    Assert(Item(Entry(true)),"item.bound");
    foreach(string key in new[]{"ActionId","BatchId","ItemIndex","BatchTotal","Seq","Stage","NativeOrder","Disposition","Sha256","Seat"})
      Assert(!Item(edit(Entry(true),x=>x.AsObject().Remove(key))),"item.missing"+key);
  }
}
