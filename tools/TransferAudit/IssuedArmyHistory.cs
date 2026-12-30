using System.Globalization;
using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    // SignPassage for the receiver is available only after CompareMessages
    // has advanced to that call. Keep only numeric candidates until reporting.
    readonly List<PriorPanelGroup> issuedArmyCandidates=[];
    PriorPanelGroup[] IssuedArmyHistory()
    {
        var accepted=priorPanelGroups.ToList();
        foreach(var g in issuedArmyCandidates){
            if(accepted.Any(p=>p.Sent==g.Sent) ||
               calls.Where(x=>x.I("CallSequence")==g.Sent).ToArray() is not [var from] ||
               calls.Where(x=>x.I("CallSequence")==g.Received).ToArray() is not [var to] ||
               !SignPassage(from) || !SignPassage(to))continue;
            accepted.Add(g);
        }
        return accepted.ToArray();
    }

    static bool IssuedBattle(J v,J first,RetiredStamp point,int t,int e,string id,string role)
    {
        var m=v.P("Meta");var prior=first.P("Meta");
        if(!PositiveId(id) || role is not ("Attacker" or "Defender") || m.I("EmpireIndex")!=e || m.I("Turn")!=t ||
           !m.B("IsAlive") || m.P("WorldSeed").Known() || m.S("BridgeVersion")!="0.6.20" ||
           m.S("GameId")=="" || m.S("LoadId")=="" || m.S("GameId")!=prior.S("GameId") || m.S("LoadId")!=prior.S("LoadId") ||
           m.I("WorldWidth")!=prior.I("WorldWidth") || m.I("WorldHeight")!=prior.I("WorldHeight") ||
           !HasRows(v,"UnavailableSections") || v.List("UnavailableSections").Any() || CivicPanelClock(m,"")!=point ||
           v.P("Military").List("ActiveBattles").ToArray() is not [var b] || b.P("BattleGuid").Value()!=id ||
           b.P("IsFinished").ValueKind!=JsonValueKind.False || b.S("BattleState")!="Confirmation")return false;
        var q=b.P("ViewerTurn");
        return q.I("EmpireIndex")==e && q.S("ViewerRole")==role && q.S("BattleState")=="Confirmation" &&
            q.B("OwnContenderVerified") && q.B("RequireManualBattles") && q.B("CanConfirmNow") &&
            q.P("ForceAIControl").ValueKind==JsonValueKind.False;
    }

    // The host emits the expiry sentence only if a previous tactical tool
    // also carried a Player view label. Bind every such earlier label to
    // its issuing receipt. Do not treat the old payload as current data.
    bool EarlierArmyTags(J source,J first,J[] stream,HashSet<string> repeated,RetiredStamp open)
    {
        int seq=first.I("CallSequence"),t=first.I("Turn"),e=first.I("EmpireIndex"),r=first.I("Round");
        var previous=stream.Where(x=>x.I("CallSequence")<seq).OrderByDescending(x=>x.I("CallSequence")).FirstOrDefault();
        if(!previous.Known() || !SignPassage(previous) || previous.I("Turn")!=t || previous.I("EmpireIndex")!=e ||
           previous.I("SubPhaseIndex")!=1 || previous.S("PhaseKind")!="Interactive" || previous.I("Round")!=r-1 ||
           previous.I("CallIndexWithinTurn")!=r-1 || previous.S("ServedModel")!=first.S("ServedModel"))return false;
        var rows=tools.Where(x=>x.I("ProviderCallSequence")==previous.I("CallSequence")).ToArray();
        var hashes=previous.List("ReturnedToolDigests").Select(x=>x.Value()).ToArray();
        var menu=previous.List("ActiveTools").Select(v=>v.Value()).ToHashSet(StringComparer.Ordinal);
        if(rows.Length is <1 or >64 || !OneToOne(rows,hashes) || !ContiguousToolResults(source,rows,1))return false;
        var prior=source.List("messages").Where(x=>x.S("role")=="tool").ToLookup(x=>x.S("tool_call_id"));
        var echoes=source.List("messages").Where(x=>x.S("role")=="assistant").SelectMany(x=>x.List("tool_calls")).ToLookup(x=>x.S("id"));
        int labels=0;
        foreach(var msg in source.List("messages").Where(x=>x.S("role")=="tool")){
            string raw=msg.S("content");
            if(!raw.StartsWith("[Player view T",StringComparison.Ordinal))continue;
            string id=msg.S("tool_call_id");
            if(id=="" || repeated.Contains(id) || prior[id].Count()!=1 || msg.P("name").Known() && msg.S("name")!="view_panel" ||
               rows.Where(x=>x.S("ToolCallId")==id).ToArray() is not [var x] || x.S("ToolName")!="view_panel" ||
               !Binds(x,t,e,r-1,hashes,menu) || echoes[id].ToArray() is not [var echo] || !TypedEcho(echo,x) ||
               x.I("OrderRows")!=0 || x.I("VerifiedActions")!=0 || x.P("IsEndTurnGate").ValueKind!=JsonValueKind.False ||
               x.P("PendingVerification").ValueKind!=JsonValueKind.False || !x.B("Succeeded"))return false;
            var d=x.P("Delivery");
            if(CivicPanelClock(d,"Input") is not {} priorView || CivicPanelClock(d,"Returned")!=priorView ||
               priorView.Frame>open.Frame || priorView.Observation>=open.Observation || priorView.Time>=open.Time ||
               !UpperDigest(d.S("BodySha256")) || VerifiedBody(d,raw) is not {} core || core!=core.TrimEnd() ||
               !core.StartsWith($"[Player view T{t} E{e} F{priorView.Frame}]\n",StringComparison.Ordinal))return false;
            J args;try{args=Parse(x.S("ArgumentsJson"));}catch(JsonException){return false;}
            if(!UniqueKeys(args) || args.S("tab")!="military")return false;
            labels++;
        }
        return labels>0;
    }

    void NoteIssuedArmy(J first,J next,J source,J request,J[] stream,J[] group,J[] following,HashSet<string> repeated)
    {
        if(group.Length is <2 or >64 || group[^1].S("ToolName")!="move_army" || following.Length is <1 or >64 ||
           following[0].S("ToolName")!="view_panel")return;
        int seq=first.I("CallSequence"),seen=next.I("CallSequence"),t=first.I("Turn"),e=first.I("EmpireIndex"),r=first.I("Round");
        int start=Array.FindIndex(group,x=>x.I("OrderRows")!=0);
        if(start<1 || group.Length-start>8 || issuedArmyCandidates.Any(g=>g.Sent==seq) ||
           priorPanelGroups.Any(g=>g.Sent==seq) || t<1 || e<0 || r is <2 or >96 || seq<=0 || seen<=seq ||
           stream.FirstOrDefault(x=>x.I("CallSequence")>seq).I("CallSequence")!=seen ||
           calls.Any(z=>z.I("EmpireIndex")==e && z.I("CallSequence")>seq && z.I("CallSequence")<seen) ||
           group.Concat(following).Any(x=>repeated.Contains(x.S("ToolCallId")) || !UniqueKeys(x)))return;
        var names=group.Select(x=>x.S("ToolName")).ToArray();
        int stale=Array.IndexOf(names,"view_panel");
        if(stale<0 || stale>=start || names.Take(start).Any(n=>n is not ("map_hex" or "map_route" or "map_city" or
                "view_panel" or "read_manual" or "inspect_definition")) ||
           names.Skip(start).Any(n=>n is not ("move_army" or "city_buyout" or "enact_civic")))return;
        var here=checks.Where(c=>c.Turn==t && c.Seat==e && c.Round==r).ToArray();
        foreach(string stage in new[]{"ChosenTool","ArgumentSchema","FeedbackInRequest","WholeFeedbackBody"}){
            var rows=here.Where(x=>x.Stage==stage).ToArray();
            if(!rows.Select(x=>x.Key).SequenceEqual(names))return;
            for(int i=0;i<rows.Length;i++)
                if(rows[i].Status!=(stage=="WholeFeedbackBody" && names[i]=="view_panel"?"Mismatch":"Match") ||
                   stage=="WholeFeedbackBody" && rows[i].Frame!=group[i].P("Delivery").I("ReturnedFrame"))return;
        }
        var earlier=here.Where(x=>x.Stage=="HistoricalPanel").ToArray();
        if(earlier.Length!=names.Count(x=>x=="view_panel") || earlier.Any(x=>x.Key!="RetiredAt" ||
           x.Frame!=group[0].P("Delivery").I("InputFrame") || x.Status!="UnverifiedRetirement"))return;
        var ledger=orders.Select((a,i)=>(a,i)).Where(x=>x.a.I("Turn")==t && x.a.I("EmpireIndex")==e &&
           x.a.I("Round")==r && x.a.I("SubPhaseIndex")==1).ToArray();
        if(ledger.Length!=group.Length-start || ledger.Where((x,i)=>x.i!=ledger[0].i+i ||
           x.a.S("ReceiptId")!=group[start+i].S("ReceiptId")).Any())return;
        if(CivicPanelClock(group[0].P("Delivery"),"Input") is not {} open ||
           !EarlierArmyTags(source,first,stream,repeated,open))return;
        var result=IssuedArmyBatch(first,next,source,request,group,following,start,CivicPanelAction);
        if(result!=null)issuedArmyCandidates.Add(result);
    }

    static PriorPanelGroup? IssuedArmyBatch(J first,J next,J source,J request,J[] group,J[] following,int start,
        Func<J,int,int,int,string,string,CivicFramePair?> action)
    {
        int seq=first.I("CallSequence"),seen=next.I("CallSequence"),t=first.I("Turn"),e=first.I("EmpireIndex"),r=first.I("Round");
        bool Call(J c,int round)=>Valid(c) && c.I("Turn")==t && c.I("EmpireIndex")==e && c.I("Round")==round &&
            c.I("CallIndexWithinTurn")==round && c.I("SubPhase")==1 && c.I("SubPhaseIndex")==1 && c.S("PhaseKind")=="Interactive";
        if(start<=0 || start>=group.Length || following.Length==0 || !Call(first,r) || !Call(next,r+1) ||
           first.S("ServedModel")!=next.S("ServedModel") || !CivicPanelMenu(first,source,out var before) ||
           !CivicPanelMenu(next,request,out var after) || !before.SetEquals(after) || !SameMapEchoBlock(request,group) ||
           group.Concat(following).Select(x=>x.S("ToolCallId")).Distinct(StringComparer.Ordinal).Count()!=group.Length+following.Length)return null;
        var hashes=first.List("ReturnedToolDigests").Select(x=>x.Value()).ToArray();
        var later=next.List("ReturnedToolDigests").Select(x=>x.Value()).ToArray();
        var head=following[0];var follow=head.P("Delivery");
        if(!OneToOne(group,hashes) || !OneToOne(following,later) ||
           following.Any(k=>k.I("ProviderCallSequence")!=seen || !Binds(k,t,e,r+1,later,after)) ||
           head.S("ToolName")!="view_panel" || !head.B("Succeeded") || head.I("OrderRows")!=0 || head.I("VerifiedActions")!=0 ||
           head.P("PendingVerification").ValueKind!=JsonValueKind.False || head.P("IsEndTurnGate").ValueKind!=JsonValueKind.False ||
           follow.I("Schema")!=1 || follow.I("BodyChars")<1 || !UpperDigest(follow.S("BodySha256")) ||
           CivicPanelClock(group[0].P("Delivery"),"Input") is not {} open ||
           CivicPanelClock(group[^1].P("Delivery"),"Returned") is not {} retired ||
           CivicPanelClock(follow,"Input") is not {} resumed || CivicPanelClock(follow,"Returned")!=resumed ||
           resumed.Frame!=retired.Frame || resumed.Time<=retired.Time || resumed.Observation<=retired.Observation)return null;
        var messages=request.List("messages").ToArray();
        if(messages.Length<=group.Length)return null;
        var parent=messages[^(group.Length+1)];var echoes=parent.List("tool_calls").ToArray();
        if(parent.S("role")!="assistant" || echoes.Length!=group.Length)return null;
        var now=open;J initial=default,final=default;int seq0=-1;
        string battle="",role="",footer="";
        for(int i=0;i<group.Length;i++){
            var x=group[i];var d=x.P("Delivery");var m=messages[messages.Length-group.Length+i];
            string id=x.S("ToolCallId"),tool=x.S("ToolName"),wire=m.S("content");
            if(x.I("ProviderCallSequence")!=seq || !Binds(x,t,e,r,hashes,before) || !TypedEcho(echoes[i],x) ||
               !hashes[i].Same(ToolDigest(id,tool,x.S("ArgumentsJson"))) ||
               !x.B("Succeeded") || x.S("ErrorCode")!="" || x.P("PendingVerification").ValueKind!=JsonValueKind.False ||
               x.P("IsEndTurnGate").ValueKind!=JsonValueKind.False || m.S("role")!="tool" || m.S("tool_call_id")!=id ||
               m.P("name").Known() && m.S("name")!=tool ||
               messages.Count(u=>u.S("role")=="tool" && u.S("tool_call_id")==id)!=1 ||
               d.I("Schema")!=1 || d.I("BodyChars")<1 || !UpperDigest(d.S("BodySha256")) ||
               CivicPanelClock(d,"Input") is not {} pre || CivicPanelClock(d,"Returned") is not {} post || pre!=now)return null;
            if(i<start){
                if(pre!=post || x.I("OrderRows")!=0 || x.I("VerifiedActions")!=0 || x.S("ReceiptId")!="" ||
                   x.P("Observation").Known() || d.P("OrderText").Known())return null;
                if(tool=="view_panel")continue;
            }else{
                var (kind,native)=tool switch{
                    "city_buyout"=>("buyout_construction","OrderBuyoutConstructionAt"),
                    "enact_civic"=>("activate_civic","OrderActivateCivic"),
                    "move_army"=>("move_army","OrderGoTo"),_=>("","")};
                if(kind=="" || x.I("OrderRows")!=1 || x.I("VerifiedActions")!=1 ||
                   pre.Frame>=post.Frame || pre.Observation>=post.Observation || pre.Time>=post.Time ||
                   action(x,t,e,r,kind,native) is not {} pair || pair.PreSeq<=0)return null;
                if(i==start){
                    initial=pair.First;seq0=pair.PreSeq;
                    var fight=initial.P("Military").List("ActiveBattles").FirstOrDefault();
                    battle=fight.P("BattleGuid").Value();role=fight.At("ViewerTurn.ViewerRole").Value();
                }else if((long)seq0+2*(i-start)!=pair.PreSeq || Digest(pair.First.GetRawText())!=Digest(final.GetRawText()))return null;
                if(!IssuedBattle(pair.First,initial,pre,t,e,battle,role) || !IssuedBattle(pair.Last,initial,post,t,e,battle,role))return null;
                final=pair.Last;now=post;
            }
            if(VerifiedBody(d,wire) is not {} core || core!=core.TrimEnd())return null;
            if(i==group.Length-1)footer=wire[core.Length..];
            else if(tool=="read_manual"?!PriorManualPage(x,wire,core):wire!=core)return null;
        }
        if(now!=retired || final.P("Meta").List("MandatoryTurnBlockers").ToArray() is not [var block] ||
           block.S("Category")!="ActiveBattle" || block.P("ReferenceId").Value()!=battle ||
           !PriorBattleFooter(source.List("messages").LastOrDefault(),footer,final,t,e,r,retired.Frame))return null;
        var found=new List<PriorPanel>();
        for(int i=0;i<start;i++){
            if(group[i].S("ToolName")!="view_panel")continue;
            string shown=messages[messages.Length-group.Length+i].S("content");
            if(IssuedArmyPanel(group[i],shown,initial,i+1,t,e,r,open.Frame,retired.Frame) is not {} panel)return null;
            found.Add(panel);
        }
        return found.Count==0?null:new(t,e,r,seq,seen,group.Length,group.Length-start,open.Frame,open.Observation,
            now.Frame,now.Observation,retired.Frame,retired.Observation,resumed.Frame,resumed.Observation,footer.Length,found.ToArray());
    }
}
