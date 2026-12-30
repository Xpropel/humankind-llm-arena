using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;
internal sealed partial class Trial
{
    // One current participant battle, one opening read group, then signed non-battle orders.
    // No recovered text is sent to CheckTacticalPanel, RangeAudit or scoring.
    static bool HeldBattle(J view,J origin,RetiredStamp at,int t,int e,string battle,string phase)
    {
        var m=view.P("Meta");var first=origin.P("Meta");
        if(!PositiveId(battle) || m.S("GameId")=="" || m.S("LoadId")=="" ||
           m.S("GameId")!=first.S("GameId") || m.S("LoadId")!=first.S("LoadId") ||
           m.I("EmpireIndex")!=e || m.I("Turn")!=t || !m.B("IsAlive") || m.P("WorldSeed").Known() ||
           m.S("BridgeVersion")!="0.6.20" || m.I("WorldWidth")<1 || m.I("WorldHeight")<1 ||
           m.I("WorldWidth")!=first.I("WorldWidth") || m.I("WorldHeight")!=first.I("WorldHeight") ||
           !HasRows(view,"UnavailableSections") || view.List("UnavailableSections").Any() || CivicPanelClock(m,"")!=at ||
           view.P("Military").List("ActiveBattles").ToArray() is not [var b] ||
           b.P("BattleGuid").Value()!=battle || b.S("BattleState")!=phase ||
           b.P("IsFinished").ValueKind!=JsonValueKind.False || b.P("CurrentRound").ValueKind!=JsonValueKind.Number ||
           !b.P("CurrentRound").TryGetInt32(out int round))return false;
        var a=origin.P("Military").List("ActiveBattles").Single();var v=b.P("ViewerTurn");
        int left=b.I("AttackerEmpireIndex"),right=b.I("DefenderEmpireIndex");
        return left>=0 && right>=0 && left!=right && right==e && left==a.I("AttackerEmpireIndex") &&
            v.I("EmpireIndex")==e && v.S("ViewerRole")=="Defender" && v.B("OwnContenderVerified") &&
            v.B("RequireManualBattles") && v.B("PlayerControlEnabled") && v.P("ForceAIControl").ValueKind==JsonValueKind.False &&
            v.S("BattleState")==phase && v.I("CurrentTurn")>=0 && v.I("CurrentTurn")==a.P("ViewerTurn").I("CurrentTurn") &&
            round==a.I("CurrentRound") && (phase=="Deployment" ? round>=-1 && v.P("DeploymentReady").ValueKind==JsonValueKind.False :
                phase=="ContenderRound" && round>=0 && b.I("EmpirePlayingIndex")==e);
    }

    // SupersedeTacticalPanels leaves earlier requests untouched. An expiry reminder depends on
    // older Player view labels, not on the number of panels in the batch being retired now.
    static bool PreservedControlLabels(J source,J[] prefix,int t,int e,int open,out bool expired)
    {
        expired=false;
        J[] Labels(IEnumerable<J> rows)=>rows.Where(x=>x.S("role")=="tool" &&
            x.S("content").StartsWith("[Player view T",StringComparison.Ordinal)).ToArray();
        J[] original=Labels(source.List("messages")),held=Labels(prefix);
        if(original.Length!=held.Length || original.Length>512)return false;
        var seen=new HashSet<string>();
        for(int i=0;i<original.Length;i++){
            var msg=original[i];string body=msg.S("content"),id=msg.S("tool_call_id");
            string head=$"[Player view T{t} E{e} F";int end=body.IndexOf(']');
            if(!body.StartsWith(head,StringComparison.Ordinal) || end<=head.Length || end>head.Length+10 ||
               !int.TryParse(body.AsSpan(head.Length,end-head.Length),System.Globalization.NumberStyles.None,
                   System.Globalization.CultureInfo.InvariantCulture,out int f) || f<0 || f>open ||
               !body.StartsWith(head+f+"]\n",StringComparison.Ordinal) || id=="" || !seen.Add(id) ||
               msg.S("name") is not ("" or "view_panel" or "battle_preview") ||
               held[i].S("name")!=msg.S("name") || held[i].S("tool_call_id")!=id || held[i].S("content")!=body)return false;
        }
        expired=original.Length>0;return true;
    }

    void NoteHeldBattle(J first,J next,J source,J request,J[] stream,J[] group,J[] following,HashSet<string> repeated)
    {
        if(group.Length is <3 or >64 || group[0].S("ToolName")!="view_panel" || following.Length is <1 or >64)return;
        int from=first.I("CallSequence"),to=next.I("CallSequence"),t=first.I("Turn"),e=first.I("EmpireIndex"),r=first.I("Round");
        if(from<=0 || to<=from || t<1 || e<0 || r is <2 or >96 || issuedArmyCandidates.Any(g=>g.Sent==from) ||
            priorPanelGroups.Any(g=>g.Sent==from) || stream.FirstOrDefault(x=>x.I("CallSequence")>from).I("CallSequence")!=to ||
            calls.Any(x=>x.I("EmpireIndex")==e && x.I("CallSequence")>from && x.I("CallSequence")<to) ||
            group.Concat(following).Any(x=>!UniqueKeys(x) || repeated.Contains(x.S("ToolCallId"))))return;
        int start=Array.FindIndex(group,x=>x.I("OrderRows")!=0);
        if(start<2)return;
        int count=group.Skip(start).TakeWhile(x=>x.I("OrderRows")==1).Count();
        string[] names=group.Select(x=>x.S("ToolName")).ToArray();
        if(names.Skip(start).Take(count).ToArray() is not (["army_upkeep"] or ["move_army","diplomacy"] or
              ["research_queue","diplomacy"] or ["city_workers"]) ||
           names.Take(start).Any(k=>k is not ("view_panel" or "map_hex" or "map_route" or "inspect_definition")) ||
           names.Skip(start+count).Any(k=>k!="view_panel"))return;
        var here=checks.Where(q=>q.Turn==t && q.Seat==e && q.Round==r).ToArray();
        foreach(var stage in new[]{"ChosenTool","ArgumentSchema","FeedbackInRequest"}){
            var matched=here.Where(q=>q.Stage==stage).ToArray();
            if(!matched.Select(z=>z.Key).SequenceEqual(names) || matched.Any(q=>q.Status!="Match"))return;
        }
        var paid=here.Where(x=>x.Stage=="WholeFeedbackBody").ToArray();
        int stale=paid.TakeWhile(x=>x.Status=="Mismatch").Count();
        if(stale<2 || stale>start || !paid.Select(x=>x.Key).SequenceEqual(names) ||
           paid.Take(stale).Any(x=>x.Key!="view_panel") || paid.Skip(stale).Any(x=>x.Status!="Match") ||
           paid.Where((x,i)=>x.Frame!=group[i].P("Delivery").I("ReturnedFrame")).Any())return;
        var history=here.Where(x=>x.Stage=="HistoricalPanel").ToArray();
        if(history.Length!=stale || history.Any(x=>x.Frame!=paid[0].Frame || x.Key!="RetiredAt" || x.Status!="UnverifiedRetirement"))return;
        var ledger=orders.Select((a,i)=>(a,i)).Where(x=>x.a.I("Turn")==t && x.a.I("EmpireIndex")==e &&
            x.a.I("Round")==r && x.a.I("SubPhaseIndex")==1).ToArray();
        if(ledger.Length!=count || ledger.Where((x,i)=>x.i!=ledger[0].i+i || x.a.S("ReceiptId")!=group[start+i].S("ReceiptId")).Any())return;
        var result=HeldBattleBatch(first,next,source,request,group,following,stale,start,count,CivicPanelAction);
        if(result!=null)issuedArmyCandidates.Add(result);
    }

    static PriorPanelGroup? HeldBattleBatch(J first,J next,J source,J request,J[] group,J[] following,int stale,int start,int count,
        Func<J,int,int,int,string,string,CivicFramePair?> action)
    {
        int seq=first.I("CallSequence"),received=next.I("CallSequence"),t=first.I("Turn"),e=first.I("EmpireIndex"),r=first.I("Round");
        bool Call(J c,int n)=>Valid(c) && c.I("Turn")==t && c.I("EmpireIndex")==e && c.I("Round")==n &&
            c.I("CallIndexWithinTurn")==n && c.I("SubPhaseIndex")==1 && c.I("SubPhase")==1 && c.S("PhaseKind")=="Interactive";
        if(stale<2 || start<stale || count<1 || start+count>group.Length || following.Length==0 ||
           !Call(first,r) || !Call(next,r+1) || first.S("ServedModel")!=next.S("ServedModel") ||
           !CivicPanelMenu(first,source,out var menu) || !CivicPanelMenu(next,request,out var later) ||
           !SameMapEchoBlock(request,group) || group.Concat(following).Select(q=>q.S("ToolCallId")).Distinct().Count()!=group.Length+following.Length)return null;
        var hashes=first.List("ReturnedToolDigests").Select(x=>x.Value()).ToArray();
        var after=next.List("ReturnedToolDigests").Select(x=>x.Value()).ToArray();
        var msg=request.List("messages").ToArray();int offset=msg.Length-group.Length;
        if(!OneToOne(group,hashes) || !OneToOne(following,after) || offset<1 || msg[offset-1].S("role")!="assistant" ||
           following.Any(x=>x.I("ProviderCallSequence")!=received || !Binds(x,t,e,r+1,after,later)) ||
           !following[0].B("Succeeded") || following[0].P("Delivery").I("Schema")!=1 ||
           CivicPanelClock(group[0].P("Delivery"),"Input") is not {} open ||
           CivicPanelClock(group[^1].P("Delivery"),"Returned") is not {} retired ||
           CivicPanelClock(following[0].P("Delivery"),"Input") is not {} resume ||
           resume.Frame<retired.Frame || resume.Observation<=retired.Observation || resume.Time<=retired.Time ||
           !PreservedControlLabels(source,msg[..(offset-1)],t,e,open.Frame,out bool expired))return null;
        var echo=msg[offset-1].List("tool_calls").ToArray();
        if(echo.Length!=group.Length)return null;
        RetiredStamp now=open;int prevSeq=0;
        string battle="",phase="",tail="";
        J initial=default,final=default;
        for(int i=0;i<group.Length;i++){
            var x=group[i];var d=x.P("Delivery");var wire=msg[offset+i];
            string tool=x.S("ToolName"),id=x.S("ToolCallId"),shown=wire.S("content");
            if(!Binds(x,t,e,r,hashes,menu) || x.I("ProviderCallSequence")!=seq || !TypedEcho(echo[i],x) ||
               !hashes[i].Same(ToolDigest(id,tool,x.S("ArgumentsJson"))) || !x.B("Succeeded") ||
               x.P("PendingVerification").ValueKind!=JsonValueKind.False || x.P("IsEndTurnGate").ValueKind!=JsonValueKind.False ||
               x.S("ErrorCode")!="" || wire.S("role")!="tool" || wire.S("tool_call_id")!=id ||
               wire.P("name").Known() && wire.S("name")!=tool ||
               msg.Count(q=>q.S("role")=="tool" && q.S("tool_call_id")==id)!=1 ||
               d.I("Schema")!=1 || d.I("BodyChars")<1 || !UpperDigest(d.S("BodySha256")) ||
               CivicPanelClock(d,"Input") is not {} pre || CivicPanelClock(d,"Returned") is not {} post)return null;
            if(i>=start && i<start+count){
                var (kind,native)=tool switch{
                    "army_upkeep"=>("further_actions","OrderFurtherActions"),
                    "move_army"=>("move_army","OrderGoTo"),
                    "diplomacy"=>("diplomatic_action","OrderDiplomaticAction"),
                    "research_queue"=>("enqueue_technology","OrderEnqueueTechnology"),
                    "city_workers"=>("adjust_workplace_population","OrderMoveWorkplacePopulation"),_=>("","")};
                if(kind=="" || pre!=now || pre.Frame>=post.Frame || pre.Observation>=post.Observation || pre.Time>=post.Time ||
                   action(x,t,e,r,kind,native) is not {} pair || pair.PreSeq<=0)return null;
                if(i==start){
                    initial=pair.First;
                    var fight=initial.P("Military").List("ActiveBattles").FirstOrDefault();
                    battle=fight.P("BattleGuid").Value();phase=fight.S("BattleState");
                }else if((long)prevSeq+2!=pair.PreSeq || Digest(final.GetRawText())!=Digest(pair.First.GetRawText()))return null;
                if(!HeldBattle(pair.First,initial,pre,t,e,battle,phase) || !HeldBattle(pair.Last,initial,post,t,e,battle,phase))return null;
                prevSeq=pair.PreSeq;final=pair.Last;now=post;
            }else{
                if(x.I("OrderRows")!=0 || x.I("VerifiedActions")!=0 || x.S("ReceiptId")!="" ||
                   x.P("Observation").Known() || d.P("OrderText").Known() || pre!=post ||
                   pre!=(i<start?open:retired))return null;
                if(i<stale)continue;
            }
            if(VerifiedBody(d,shown) is not {} core || core!=core.TrimEnd() ||
                core.StartsWith("[Player view T",StringComparison.Ordinal) || core.StartsWith("[Superseded T",StringComparison.Ordinal))return null;
            if(i==group.Length-1)tail=shown[core.Length..];
            else if(shown!=core && !(tool is "map_hex" or "map_route" && shown==core+"\r\n"))return null;
        }
        if(now.Frame!=retired.Frame || (group.Length==start+count?now!=retired:
               now.Observation>=retired.Observation || now.Time>=retired.Time) ||
           final.P("Meta").List("MandatoryTurnBlockers").ToArray() is not [var block] ||
           block.S("Category")!="ActiveBattle" || block.P("ReferenceId").Value()!=battle ||
           !HeldClock(source.List("messages").LastOrDefault(),tail,t,e,r,retired.Frame,battle,phase,expired,menu,later))return null;
        var panels=new List<PriorPanel>();
        for(int i=0;i<stale;i++){
            if(HeldPanel(group[i],msg[offset+i].S("content"),initial,i+1,t,e,r,open.Frame,retired.Frame) is not {} p)return null;
            panels.Add(p);
        }
        return new(t,e,r,seq,received,group.Length,count,open.Frame,open.Observation,now.Frame,now.Observation,
            retired.Frame,retired.Observation,resume.Frame,resume.Observation,tail.Length,panels.ToArray());
    }
}
