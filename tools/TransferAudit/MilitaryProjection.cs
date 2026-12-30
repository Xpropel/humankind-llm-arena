using System.Globalization;
using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
  // Diagnostic only. A stale military page never becomes a current or verbatim receipt.
  sealed record ProjectionPage(int SlotZero,int SignedChars,int WireChars,string Form,bool Alert);
  sealed record ProjectionBatch(int Sent,int Received,int Turn,int Seat,int Round,int Tools,int Commands,int FailedReads,
    int SourceFrame,long SourceObservation,int OrderFrame,long OrderObservation,long RetiredObservation,
    int ResumedFrame,long ResumedObservation,int FooterChars,bool ExpiryReminder,ProjectionPage[] Pages){ public bool PublicPinsOnly {get;init;} }
  readonly List<ProjectionBatch> projectionCandidates=[];

  object ProjectionReport(PriorPanelGroup[] existing){
    var covered=existing.Select(g=>g.Sent).Concat(RetiredTextRows().Select(g=>g.Sent)).ToHashSet();
    bool Bound(int seq)=>transitProviders.Contains(seq) && calls.Where(c=>c.I("CallSequence")==seq).ToArray() is [var c] && SignPassage(c);
    var rows=projectionCandidates.Where(g=>!covered.Contains(g.Sent) &&
      projectionCandidates.Count(p=>p.Sent==g.Sent || p.Received==g.Received)==1 && Bound(g.Sent) && Bound(g.Received))
      .OrderBy(g=>g.Sent).ToArray();
    var pages=rows.SelectMany(g=>g.Pages).ToArray();
    return new{DiagnosticOnly=true,FullBodyCredit=0,CurrentPanelCredit=0,TargetCredit=0,
      Scope="Verified historical projection only. Existing retired-page reports excluded. The original discrepancies and unanswered tools remain unchanged.",
      Count=pages.Length,HeadingOnly=pages.Count(p=>p.Form=="ExactHeadingOnly"),
      RendererCRLF=pages.Count(p=>p.Form=="ExactHeadingAndRendererCRLF"),Rows=rows};
  }

  void NoteProjection(J c,J next,J sent,J received,J[] batch,J[] following,HashSet<string> repeated){
    int t=c.I("Turn"),e=c.I("EmpireIndex"),r=c.I("Round"),seq=c.I("CallSequence"),to=next.I("CallSequence");
    if(batch.Length is <3 or >64 || !batch.Any(x=>x.S("ToolName")=="view_panel") ||
       !received.List("messages").TakeLast(batch.Length).Any(m=>m.S("role")=="tool" &&
          m.S("content").StartsWith("[Superseded T",StringComparison.Ordinal)) ||
       calls.Any(x=>x.I("EmpireIndex")==e && x.I("CallSequence")>seq && x.I("CallSequence")<to) ||
       batch.Concat(following).Any(x=>repeated.Contains(x.S("ToolCallId"))))return;
    var trace=checks.Where(h=>h.Turn==t && h.Seat==e && h.Round==r).ToArray();
    foreach(string stage in new[]{"ChosenTool","ArgumentSchema","FeedbackInRequest"}){
      var values=trace.Where(x=>x.Stage==stage).TakeLast(batch.Length).ToArray();
      if(values.Any(x=>x.Status!="Match") || !values.Select(x=>x.Key).SequenceEqual(batch.Select(x=>x.S("ToolName"))))return;
    }
    var bodies=trace.Where(x=>x.Stage=="WholeFeedbackBody").TakeLast(batch.Length).ToArray();
    if(bodies.Length!=batch.Length || bodies.Where((x,i)=>x.Status is not ("Match" or "Mismatch") ||
      x.Key!=batch[i].S("ToolName") || x.Frame!=batch[i].P("Delivery").I("ReturnedFrame")).Any())return;
    int[] slots=Enumerable.Range(0,batch.Length).Where(i=>bodies[i].Status=="Mismatch").ToArray();
    if(slots.Length==0 || slots.Any(i=>batch[i].S("ToolName")!="view_panel"))return;
    var legacy=trace.Where(x=>x.Stage=="HistoricalPanel").TakeLast(slots.Length).ToArray();
    if(legacy.Length!=slots.Length || legacy.Where((x,i)=>x.Status!="UnverifiedRetirement" || x.Frame!=bodies[slots[i]].Frame).Any())return;
    var ledger=orders.Where(x=>x.I("Turn")==t && x.I("EmpireIndex")==e && x.I("SubPhaseIndex")==1 && x.I("Round")==r).ToArray();
    if(ledger.Length!=batch.Sum(x=>(long)x.I("OrderRows")) ||
       !ledger.Select(x=>x.S("ReceiptId")).Distinct().SequenceEqual(batch.Where(x=>x.I("OrderRows")>0).Select(x=>x.S("ReceiptId"))))return;
    if(ProjectBatch(c,next,sent,received,batch,following,slots,ProjectOrder,m.P("RedactedConfig").I("PlayerRoundsPerTurn")) is {} group)projectionCandidates.Add(group);
  }

  static bool ProjectionKey(J q,int t,int e,int round)=>UniqueKeys(q) && Valid(q) && q.I("Turn")==t &&
    q.I("EmpireIndex")==e && q.I("Round")==round && q.I("CallIndexWithinTurn")==round &&
    q.I("SubPhaseIndex")==1 && q.I("SubPhase")==1 && q.S("PhaseKind")=="Interactive" && q.S("FinishReason")=="tool_calls" &&
    q.P("CompactionApplied").ValueKind==JsonValueKind.False && q.I("CompactionTruncatedChars")==0 && (!q.At("BudgetCheck.WireCompaction").Known() ||
        q.At("BudgetCheck.WireCompaction.Applied").ValueKind==JsonValueKind.False);

  static ProjectionPage? ProjectPage(J row,string wire,int i,int t,int e,int r,int opened,int at){
    var proof=row.P("Delivery");J arg;
    try{arg=Parse(row.S("ArgumentsJson"));}catch(JsonException){return null;}
    if(!UniqueKeys(arg) || arg.S("tab")!="military" || proof.P("OrderText").Known() || proof.P("ReadAlert").Known() ||
       proof.P("MovementAlert").Known() || VerifiedBody(proof,wire)!=null || wire.Length is <2 or >1000000)return null;
    bool cr=wire.EndsWith("\r\n",StringComparison.Ordinal);
    string text=cr?wire[..^2]:wire;
    if(text!=text.TrimEnd() || !ReverseOldPanel(proof,text,t,e,r+1,at,out string restored) ||
       restored!=restored.TrimEnd() || restored.Length!=proof.I("BodyChars") ||
       !restored.StartsWith($"[Player view T{t} E{e} F{opened}]\n",StringComparison.Ordinal) ||
       restored[(restored.IndexOf('\n')+1)..]!=text[(text.IndexOf('\n')+1)..] ||
       PanelAnswer(row,restored,out var answer)!=(proof.P("PanelAlert").Known()?"Separated":"AsRecorded") ||
       !answer.StartsWith($"[Player view T{t} E{e} F{opened}]\n[Panel page 1/1]\n",StringComparison.Ordinal) ||
       answer.Split("[Panel page ",StringSplitOptions.None).Length!=2)return null;
    return new(i,restored.Length,wire.Length,cr?"ExactHeadingAndRendererCRLF":"ExactHeadingOnly",proof.P("PanelAlert").Known());
  }

  static ProjectionBatch? ProjectBatch(J c,J next,J sent,J received,J[] batch,J[] following,int[] slots,
      Func<J,CivicFramePair?> action,int limit){
    int t=c.I("Turn"),e=c.I("EmpireIndex"),r=c.I("Round"),seq=c.I("CallSequence"),dest=next.I("CallSequence");
    if(t<=0 || e<0 || seq<=0 || dest<=seq || r is <1 or >96 ||
       !ProjectionKey(c,t,e,r) || !ProjectionKey(next,t,e,r+1) || c.S("ServedModel")!=next.S("ServedModel") ||
       batch.Length is <3 or >64 || following.Length is <1 or >64 || slots.Length==0 ||
       !CivicPanelMenu(c,sent,out var old) || !CivicPanelMenu(next,received,out var menu) ||
       !old.Contains("view_panel") || !menu.Contains("view_panel") ||
       RetirementPalette(c,next,old,menu) is not {} palette || !SameMapEchoBlock(received,batch))return null;
    bool Bound(J[] rows,J parent,HashSet<string> active){
      string[] hashes=parent.List("ReturnedToolDigests").Select(x=>x.Value()).ToArray();
      return OneToOne(rows,hashes) && rows.Select((x,i)=>UniqueKeys(x) &&
        x.I("ProviderCallSequence")==parent.I("CallSequence") && Binds(x,t,e,parent.I("Round"),hashes,active) &&
        hashes[i].Same(ToolDigest(x.S("ToolCallId"),x.S("ToolName"),x.S("ArgumentsJson")))).All(v=>v);
    }
    var before=sent.List("messages").ToArray();var msgs=received.List("messages").ToArray();
    int at=before.Length+1;
    if(!Bound(batch,c,old) || !Bound(following,next,menu) || before.Length<2 || msgs.Length!=at+batch.Length ||
       batch.Concat(following).Select(x=>x.S("ToolCallId")).Distinct().Count()!=batch.Length+following.Length ||
       before.Where((x,i)=>x.S("role")!=msgs[i].S("role") || x.S("role")=="tool" &&
          (x.S("name")!=msgs[i].S("name") || x.S("tool_call_id")!=msgs[i].S("tool_call_id") || x.S("content")!=msgs[i].S("content"))).Any() ||
       msgs[at-1].S("role")!="assistant" || following[0].P("Delivery").I("Schema")!=1 ||
       CivicPanelClock(batch[0].P("Delivery"),"Input") is not {} open ||
       CivicPanelClock(batch[^1].P("Delivery"),"Returned") is not {} closed ||
       CivicPanelClock(following[0].P("Delivery"),"Input") is not {} resumed ||
       resumed.Frame<closed.Frame || resumed.Observation<=closed.Observation || resumed.Time<=closed.Time ||
       !PreservedControlLabels(sent,msgs[..(at-1)],t,e,open.Frame,out bool expired))return null;
    var calls=msgs[at-1].List("tool_calls").ToArray();
    int begin=Array.FindIndex(batch,x=>x.I("OrderRows")>0),end=Array.FindLastIndex(batch,x=>x.I("OrderRows")>0);
    if(begin<1 || end>=batch.Length-1 || slots.Any(i=>i<0 || i>=begin) || calls.Length!=batch.Length)return null;
    var restored=new List<ProjectionPage>();string footer="";
    int commands=0,failed=0,previousIndex=0;RetiredStamp last=open;J anchor=default,stop=default;
    for(int i=0;i<batch.Length;i++){
      var x=batch[i];var d=x.P("Delivery");var msg=msgs[i+at];
      string id=x.S("ToolCallId"),name=x.S("ToolName"),body=msg.S("content");
      bool rejected=name=="army_cursor_preview" && x.S("ErrorCode")=="CursorSelection";
      if(!TypedEcho(calls[i],x) || msg.S("role")!="tool" || msg.S("tool_call_id")!=id ||
         msg.P("name").Known() && msg.S("name")!=name || msgs.Count(m=>m.S("role")=="tool" && m.S("tool_call_id")==id)!=1 ||
         x.P("Succeeded").ValueKind!=(rejected?JsonValueKind.False:JsonValueKind.True) || !rejected && x.S("ErrorCode")!="" ||
         x.P("PendingVerification").ValueKind!=JsonValueKind.False || x.P("IsEndTurnGate").ValueKind!=JsonValueKind.False ||
         d.I("Schema")!=1 || d.I("BodyChars")<1 || !UpperDigest(d.S("BodySha256")) ||
         body.Contains("[Compacted earlier read-only",StringComparison.Ordinal) ||
         body.Contains("[... compacted middle of earlier",StringComparison.Ordinal) ||
         CivicPanelClock(d,"Input") is not {} a || CivicPanelClock(d,"Returned") is not {} b)return null;
      if(i>=begin && i<=end){
        if(rejected || a!=last || b.Frame<=a.Frame || b.Time<=a.Time || b.Observation<=a.Observation ||
           x.I("OrderRows") is <1 or >2 || x.I("VerifiedActions")!=x.I("OrderRows") ||
           action(x) is not {} pair || pair.PreSeq<=previousIndex ||
           !ProjectionViews(pair.First,pair.Last,t,e,a,b) || i>begin && pair.First.At("Meta.GameId").Value()!=anchor.At("Meta.GameId").Value() ||
           i>begin && pair.First.At("Meta.LoadId").Value()!=anchor.At("Meta.LoadId").Value())return null;
        if(i==begin)anchor=pair.First;
        previousIndex=pair.PreSeq;stop=pair.Last;last=b;commands+=x.I("OrderRows");
      }else{
        if(name is not ("view_panel" or "map_hex" or "map_pins" or "map_route" or "map_atlas" or "map_city" or
             "inspect_definition" or "army_cursor_preview" or "battle_preview" or "send_feedback" or "read_manual") ||
           x.I("OrderRows")!=0 || x.I("VerifiedActions")!=0 || x.S("ReceiptId")!="" ||
           x.P("Observation").Known() || a!=b || a!=(i<begin?open:closed))return null;
        if(rejected && (i<=end || ++failed>1 || batch[begin].S("ToolName")!="enact_civic"))return null;
      }
      if(slots.Contains(i)){
        if(name!="view_panel" || ProjectPage(x,body,i,t,e,r,open.Frame,closed.Frame) is not {} page)return null;
        restored.Add(page);continue;
      }
      if(VerifiedBody(d,body) is not {} clean || clean!=clean.TrimEnd() || body.StartsWith("[Superseded T",StringComparison.Ordinal))return null;
      if(i==batch.Length-1)footer=body[clean.Length..];
      else if(body!=clean && body!=clean+"\r\n")return null;
    }
    if(commands is <1 or >2 || !restored.Select(p=>p.SlotZero).SequenceEqual(slots) ||
       closed.Frame!=last.Frame || closed.Observation<=last.Observation || closed.Time<=last.Time ||
       !ProjectionClock(before[^1],footer,anchor,stop,t,e,r,open,last,expired,palette,menu,limit))return null;
    return new(seq,dest,t,e,r,batch.Length,commands,failed,open.Frame,open.Observation,
       last.Frame,last.Observation,closed.Observation,resumed.Frame,resumed.Observation,footer.Length,expired,restored.ToArray()){
         PublicPinsOnly=stop.P("Military").List("ActiveBattles").Single().I("BattleGuid")==0};
  }


  static bool ProjectionViews(J first,J last,int t,int e,RetiredStamp a,RetiredStamp b){
    bool Match(J x,RetiredStamp s){
      var meta=x.P("Meta");
      return meta.I("Turn")==t && meta.I("EmpireIndex")==e && meta.B("IsAlive") && !meta.P("WorldSeed").Known() &&
        meta.S("LoadId")!="" && meta.S("GameId")!="" && HasRows(x,"UnavailableSections") &&
        !x.List("UnavailableSections").Any() && CivicPanelClock(meta,"")==s;
    }
    return a.Frame<b.Frame && a.Time<b.Time && a.Observation<b.Observation && Match(first,a) && Match(last,b) &&
      first.At("Meta.LoadId").Value()==last.At("Meta.LoadId").Value() && first.At("Meta.GameId").Value()==last.At("Meta.GameId").Value();
  }

  static bool ProjectionItem(J entry,J exit,string id,int slot,int n,int t,int e){
    bool Bound(J x)=>x.I("Turn")==t && x.I("Seat")==e && x.S("ActionId")==id+"_"+slot && x.S("BatchId")==id+"_0" &&
      x.S("ToolName")=="city_queue" && x.S("ActionType")=="enqueue_construction" && x.I("ItemIndex")==slot+1 &&
      x.I("BatchTotal")==n && x.S("NativeOrder")=="OrderEnqueueConstructible" && x.S("RelativePath")!="" &&
      x.S("Sha256") is {Length:64} sha && (UpperDigest(sha) || sha.All(char.IsAsciiHexDigitLower));
    return n is 1 or 2 && slot>=0 && slot<n && id!="" && Bound(entry) && Bound(exit) &&
      entry.I("Seq")>0 && (long)entry.I("Seq")+1==exit.I("Seq") &&
      entry.S("Stage")=="pre_action" && exit.S("Stage")=="post_accept" &&
      entry.S("Disposition")=="pre_action" && exit.S("Disposition")=="confirmed";
  }

  CivicFramePair? ProjectOrder(J x){
    int t=x.I("Turn"),e=x.I("EmpireIndex"),r=x.I("Round"),n=x.I("OrderRows");
    if(x.S("ToolName")!="city_queue")return x.S("ToolName") switch{
      "enact_civic"=>CivicPanelAction(x,t,e,r,"activate_civic","OrderActivateCivic"),
      "acknowledge_report"=>CivicPanelAction(x,t,e,r,"ack_battle_aftermath","OrderChangeNotificationStatus"),_=>null};
    string id=x.S("ToolCallId"),key=x.S("ReceiptId");
    var d=x.P("Delivery");var obs=x.P("Observation");
    J args;try{args=Parse(x.S("ArgumentsJson"));}catch(JsonException){return null;}
    if(n is not (1 or 2) || !QueueReceiptKey(key) || !UniqueKeys(args) || ReadRequested(args,false).Length!=n ||
       obs.I("Turn")!=t || obs.I("EmpireIndex")!=e || obs.S("GameId")!=game || obs.S("LoadId")!=load ||
       obs.I("InputFrame")!=d.I("InputFrame") || obs.I("ReturnedFrame")!=d.I("ReturnedFrame") ||
       !obs.List("ActionIds").Select(v=>v.Value()).SequenceEqual(Enumerable.Range(0,n).Select(i=>id+"_"+i)) ||
       tools.Count(q=>q.S("ReceiptId")==key)!=1 || CivicPanelClock(d,"Input") is not {} prior)return null;
    var ledger=orders.Where(q=>q.S("ToolCallId")==id || q.S("ReceiptId")==key || q.S("ActionId")==id ||
      q.S("ActionId")==id+"_0" || q.S("ActionId")==id+"_1").ToArray();
    var idx=views.Where(v=>v.S("ActionId")==id || v.S("BatchId")==id+"_0" ||
      v.S("ActionId")==id+"_0" || v.S("ActionId")==id+"_1").OrderBy(v=>v.I("Seq")).ToArray();
    if(ledger.Length!=n || idx.Length!=2*n || idx.Any(v=>views.Count(q=>q.I("Seq")==v.I("Seq"))!=1))return null;
    J View(J q)=>DecodeVerifiedView(q.S("RelativePath"),t,e,q.I("SandboxFrame"),q.S("Sha256"),false);
    J first=default,last=default,raw=default;
    for(int i=0;i<n;i++){
      var a=ledger[i];var pre=idx[i*2];var post=idx[i*2+1];
      if(!AttemptIds(a,x,1,i,n) || a.S("PhaseKind")!="Interactive" || a.I("SubPhase")!=r ||
         a.S("ActionId")!=id+"_"+i || a.S("ActionType")!="enqueue_construction" || a.S("OrderType")!="OrderEnqueueConstructible" ||
         !SuccessfulOrder(a) || a.S("Outcome")!="Applied" || SidecarsFor(a) is not [var report] ||
         !AlignExecution(a,report.row,i,n,out raw) || raw.I("OutcomeKind")!=1 || !ProjectionItem(pre,post,id,i,n,t,e) ||
         i>0 && pre.I("Seq")!=idx[0].I("Seq")+2 || pre.I("SandboxFrame")!=prior.Frame)return null;
      J start=View(pre);last=View(post);
      if(CivicPanelClock(last.P("Meta"),"") is not {} now || now.Frame!=post.I("SandboxFrame") ||
         !ProjectionViews(start,last,t,e,prior,now) || start.P("Meta").S("LoadId")!=load || start.P("Meta").S("GameId")!=game)return null;
      if(i==0)first=start;
      prior=now;
    }
    return prior==CivicPanelClock(d,"Returned") ? new(idx[0].I("Seq"),first,last,ledger[^1],raw) : null;
  }

  // Strict subset of PlayerScope.PublicBattleMarker. A zero pin is not an identifier.
  // Check the two public endpoints separately. Never link or publish a battle.
  static bool ProjectionPin(J view){
    var meta=view.P("Meta");var map=view.P("Map");
    if(!HasRows(meta,"MandatoryTurnBlockers") || meta.List("MandatoryTurnBlockers").Any() ||
       view.P("Military").List("ActiveBattles").ToArray() is not [var p] || p.I("ViewerBattleSlot")!=0 ||
       p.P("NativeBattleIndex").Known() || p.P("ViewerTurn").ValueKind!=JsonValueKind.Null ||
       p.P("IsFinished").ValueKind!=JsonValueKind.False || p.S("BattleState") is not ("Confirmation" or "ContenderRound") ||
       p.P("BattleType").Known() && p.S("BattleType")!="Siege")return false;
    bool Integer(string k,int value)=>p.P(k).ValueKind==JsonValueKind.Number && p.I(k)==value;
    if(!new[]{"BattleGuid","AttackerMainArmyGuid","DefenderMainArmyGuid"}.All(k=>Integer(k,0)) ||
       !new[]{"ArenaSize","AttackerEmpireIndex","DefenderEmpireIndex","EmpirePlayingIndex"}.All(k=>Integer(k,-1)) ||
       new[]{"AttackerIsWildlife","DefenderIsWildlife","OwnEngagementReceipt","CurrentRound","MaximumRoundCount",
        "IsAmbush","IsNavalBattle","CanHumanInstantResolve","AttackerConfirmationReady","DefenderConfirmationReady",
        "Report","BombardPreview"}.Any(k=>p.P(k).Known()) ||
       new[]{"AttackerRetreatFailures","DefenderRetreatFailures"}.Any(k=>p.P(k).Known() &&
         (p.P(k).ValueKind!=JsonValueKind.String || p.S(k)!="")) ||
       new[]{"BattleUnits","Reinforcements"}.Any(k=>!HasRows(p,k) || p.List(k).Any()))return false;
    int tile=p.I("BattleTileIndex"),w=meta.I("WorldWidth"),h=meta.I("WorldHeight");
    return w>0 && h>0 && tile>=0 && tile<(long)w*h && map.B("HexTilesIncluded") &&
      p.I("BattleColumn")==tile%w && p.I("BattleRow")==tile/w &&
      map.List("ExploredHexTiles").Where(x=>x.I("TileIndex")==tile).Take(2).ToArray() is [var cell] &&
      cell.S("VisibilityState")=="LiveVisible" && cell.I("Column")==tile%w && cell.I("Row")==tile/w;
  }
  // Rebuild the footer as a whole. Never infer a present-day battle state or a draft from an untrusted suffix.
  static bool ProjectionClock(J prev,string suffix,J first,J last,int t,int e,int r,RetiredStamp open,
     RetiredStamp post,bool expired,string palette,HashSet<string> menu,int limit){
    if(limit>100 || limit-r<=4 || r<1 || suffix.Length>2048 || !first.P("Military").List("ActiveBattles").Any() ||
       !ProjectionViews(first,last,t,e,open,post) || !HasRows(last.P("Military"),"ActiveBattles"))return false;
    string stem=$"\n\n[T{t} E{e} turn response ";
    string Tick(int round)=>stem+$"{round}/{limit}] {limit-round+1} response(s) left including this one.";
    if(r==1 ? prev.S("role")!="user" || expired : prev.S("role")!="tool" ||
       prev.S("content").Split(stem,StringSplitOptions.None).Length!=2 || !prev.S("content").Contains(Tick(r),StringComparison.Ordinal))return false;
    int f=post.Frame;
    string text=palette+Tick(r+1)+(expired?
      $" Tactical instructions from frames before T{t} E{e} F{f} have expired. Check current controls before acting.":"");
    var battles=last.P("Military").List("ActiveBattles").ToArray();
    var blockers=last.P("Meta").List("MandatoryTurnBlockers").ToArray();
    if(!HasRows(last.P("Meta"),"MandatoryTurnBlockers"))return false;
    if(battles is not [var b] || b.P("IsFinished").ValueKind!=JsonValueKind.False)return false;
    if(b.I("BattleGuid")==0)return suffix==text && ProjectionPin(first) && ProjectionPin(last);
    if(!PositiveId(b.P("BattleGuid").Value()))return false;
    string id=b.P("BattleGuid").Value(),phase=b.S("BattleState");
    var v=b.P("ViewerTurn");
    if(v.I("EmpireIndex")!=e || v.S("BattleState")!=phase || !v.B("OwnContenderVerified") ||
       v.P("ForceAIControl").ValueKind!=JsonValueKind.False || !v.B("RequireManualBattles") || !v.B("PlayerControlEnabled"))return false;
    if(!menu.Contains("battle_command"))return false;
    if(blockers.Count(h=>h.S("Category")=="ActiveBattle" && h.P("ReferenceId").Value()==id)!=1)return false;
    string extra="";
    var proposals=last.P("Diplomacy").List("SurrenderPropositions").ToArray();
    if(proposals.Length!=0){
      if(blockers.Length!=2 || blockers.Count(h=>h.S("Category")=="SurrenderTerms")!=1 ||
         proposals is not [var sp] || sp.I("WinnerEmpireIndex")!=e || sp.I("EmpireToFill")!=e ||
         sp.I("LoserEmpireIndex") is <0 or >3 || sp.I("LoserEmpireIndex")==e || sp.S("Status") is not ("Draft" or "None") ||
         !(sp.S("EditorSlot")=="ForcedOtherToSurrenderProposition" ||
           sp.S("Status")=="Draft" && sp.P("EditorSlot").ValueKind==JsonValueKind.Null))return false;
      extra=$"SurrenderDraft {sp.I("LoserEmpireIndex")}:Draft:force, ";
    }
    else if(blockers.Length!=1)return false;
    text+=$" Your observed decisions at frame {f}: {extra}ActiveBattle {id}.";
    if(phase=="Confirmation")return v.B("CanConfirmNow") && v.P("OwnConfirmationReady").ValueKind==JsonValueKind.False && suffix==text;
    return phase=="Deployment" && v.P("DeploymentReady").ValueKind==JsonValueKind.False &&
      suffix==text+$"\nManual input for E{e} at T{t} F{f}. Instant resolution and AI delegation are disabled.\n"+
        $"battleId={id}, phase=Deployment. Inspect view_panel(tab=\"military\",targetId=\"battle:{id}\"). Use end_deployment to finish this phase.";
  }
}
