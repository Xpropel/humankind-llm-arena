using System.Globalization;
using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    // The final read fixes the retirement frame. The next action only bounds the
    // later resumption. Never infer why the simulation advanced between reads.
    readonly record struct RetiredStamp(int Frame,long Observation,DateTimeOffset Time);
    static RetiredStamp? CivicPanelClock(J source,string side)
    {
        int frame=source.I(side==""?"SandboxFrame":side+"Frame");
        var n=source.P(side==""?"SeatObservationSequence":side+"Observation");
        return frame>=0 && n.ValueKind==JsonValueKind.Number && n.TryGetInt64(out long observation) && observation>0 &&
            Stamp(source,side+"CapturedAtUtc") is {} utc ? new(frame,observation,utc):null;
    }
    static bool CivicPanelMenu(J call,J request,out HashSet<string> names)
    {
        names=new(StringComparer.Ordinal);
        if(!HasRows(call,"ActiveTools") || !HasRows(request,"tools") || !UpperDigest(call.S("RequestSha256")))return false;
        foreach(var item in request.List("tools")){
            string key=item.At("function.name").Value();
            if(item.S("type")!="function" || key=="" || !names.Add(key))return false;
        }
        var catalog=call.List("ActiveTools").Select(x=>x.Value()).ToArray();
        return names.Count>0 && names.Count==call.I("ActiveToolCount") && catalog.Length==names.Count && names.SetEquals(catalog);
    }
    static string? CivicPanelPalette(J after,HashSet<string> beforeSet,HashSet<string> nextSet)
    {
        const string removed="enact_civic";
        if(!beforeSet.Contains(removed) || nextSet.Contains(removed) || !nextSet.Contains("battle_command") ||
           !beforeSet.SetEquals(nextSet.Append(removed)) || !UniqueKeys(after.P("ExcludedTools")))return null;
        string reason=after.P("ExcludedTools").S(removed);
        if(reason.Length is <1 or >100 || reason.Any(c=>!char.IsAsciiLetterOrDigit(c) && c is not ('_' or '-' or '.')))return null;
        return "\n[Dynamic Palette Update — Unmounted Action Tool(s) After Mid-Turn State Change: "+
            $"\u0060{removed}\u0060 (\u0060{reason}\u0060) (live palette tracks current Influence/Money/MP/targets rather than turn-start HUD labels)]";
    }
    static bool CivicPanelDeployment(J view,int t,int e,string guid,string battleTurn)
    {
        var m=view.P("Meta");
        if(m.S("GameId")=="" || m.S("LoadId")=="" || m.I("Turn")!=t || m.I("EmpireIndex")!=e || !m.B("IsAlive") || m.P("WorldSeed").Known() ||
           !HasRows(view,"UnavailableSections") || view.List("UnavailableSections").Any() ||
           m.List("MandatoryTurnBlockers").ToArray() is not [var block] || block.S("Category")!="ActiveBattle" ||
           block.P("ReferenceId").Value()!=guid ||
           view.P("Military").List("ActiveBattles").ToArray() is not [var b] || b.P("BattleGuid").Value()!=guid ||
           b.P("IsFinished").ValueKind!=JsonValueKind.False || b.S("BattleState")!="Deployment" ||
           b.At("Report.SimulationBattleState").Value()!="Deployment")return false;
        var v=b.P("ViewerTurn");
        return v.I("EmpireIndex")==e && v.S("BattleState")=="Deployment" && v.B("OwnContenderVerified") &&
            v.P("ForceAIControl").ValueKind==JsonValueKind.False &&
            v.B("RequireManualBattles") && v.B("PlayerControlEnabled") && v.P("DeploymentReady").ValueKind==JsonValueKind.False &&
            v.P("CurrentTurn").ValueKind==JsonValueKind.Number && v.I("CurrentTurn").ToString(CultureInfo.InvariantCulture)==battleTurn;
    }

    sealed record CivicFramePair(int PreSeq,J First,J Last,J Action,J Receipt);
    CivicFramePair? CivicPanelAction(J row,int t,int e,int r,string kind,string native)
    {
        var delivery=row.P("Delivery");var obs=row.P("Observation");
        string toolId=row.S("ToolCallId"),receipt=row.S("ReceiptId");
        // A single enqueued item has an item ID. The tool ID is still the
        // parent envelope ID. All the previous scalar actions are unchanged.
        bool enqueue=kind=="enqueue_construction" && native=="OrderEnqueueConstructible" && row.S("ToolName")=="city_queue" ||
            kind=="enqueue_technology" && native=="OrderEnqueueTechnology" && row.S("ToolName")=="research_queue";
        if(toolId=="")return null;
        string id=enqueue?toolId+"_0":toolId;
        if(!Guid.TryParseExact(receipt,"N",out var key) || key==Guid.Empty || id=="" ||
           row.I("Turn")!=t || row.I("EmpireIndex")!=e || row.I("Round")!=r ||
           row.I("OrderRows")!=1 || row.I("VerifiedActions")!=1 || !row.B("Succeeded") || row.P("IsEndTurnGate").ValueKind!=JsonValueKind.False ||
           row.P("PendingVerification").ValueKind!=JsonValueKind.False || row.S("ErrorCode")!="" ||
           obs.I("Turn")!=t || obs.I("EmpireIndex")!=e || obs.S("GameId")!=game || obs.S("LoadId")!=load ||
           obs.I("InputFrame")!=delivery.I("InputFrame") || obs.I("ReturnedFrame")!=delivery.I("ReturnedFrame") ||
           obs.List("ActionIds").Select(x=>x.Value()).ToArray() is not [var link] || link!=id ||
           delivery.I("Schema")!=1 || !UpperDigest(delivery.S("BodySha256")) || delivery.I("BodyChars")<=0 ||
           tools.Count(x=>x.S("ReceiptId")==receipt)!=1 || orders.Count(x=>x.S("ActionId")==id || x.S("ToolCallId")==toolId ||
               enqueue && (x.S("ToolCallId")==id || x.S("ActionId")==toolId))!=1 ||
           orders.Where(x=>x.S("ReceiptId")==receipt).ToArray() is not [var a] ||
           a.S("ToolCallId")!=toolId || a.S("ActionId")!=id || a.S("ActionType")!=kind || a.S("OrderType")!=native ||
           a.I("Turn")!=t || a.I("EmpireIndex")!=e || a.I("Round")!=r || a.I("SubPhaseIndex")!=1 ||
           a.S("PhaseKind")!="Interactive" || a.I("SubPhase")!=r || !SuccessfulOrder(a) || a.S("Outcome")!="Applied" ||
           SidecarsFor(a) is not [var report] || !AlignExecution(a,report.row,0,1,out var output) || output.I("OutcomeKind")!=1 ||
           CivicPanelClock(delivery,"Input") is not {} start || CivicPanelClock(delivery,"Returned") is not {} end ||
           start.Frame>=end.Frame || start.Observation>=end.Observation || start.Time>=end.Time)return null;
        var pair=views.Where(x=>x.S("ActionId")==id).OrderBy(x=>x.I("Seq")).ToArray();
        if(pair is not [var entry,var exit] || entry.I("Seq")<=0 || (long)entry.I("Seq")+1!=exit.I("Seq") ||
           entry.S("Stage")!="pre_action" || exit.S("Stage")!=(enqueue?"post_accept":"post_settle") ||
           entry.I("SandboxFrame")!=start.Frame || exit.I("SandboxFrame")!=end.Frame ||
           pair.Any(x=>x.I("Turn")!=t || x.I("Seat")!=e || x.S("ToolName")!=row.S("ToolName") ||
               x.S("ActionType")!=kind || x.S("RelativePath")=="" ||
               // The action-view index stores lowercase SHA-256. Both canonical
               // casings still require byte verification in DecodeVerifiedView.
               !(UpperDigest(x.S("Sha256")) || x.S("Sha256") is {Length:64} sha && sha.All(char.IsAsciiHexDigitLower)) ||
               views.Count(q=>q.I("Seq")==x.I("Seq"))!=1))return null;
        J View(J x)=>DecodeVerifiedView(x.S("RelativePath"),t,e,x.I("SandboxFrame"),x.S("Sha256"),false);
        var prior=View(entry);var later=View(exit);
        if(CivicPanelClock(prior.P("Meta"),"")!=start || CivicPanelClock(later.P("Meta"),"")!=end)return null;
        return new(entry.I("Seq"),prior,later,a,output);
    }

    bool RetiredCivicBatch(J tool,string text,J first,J next,J source,J request,J[] following,int resumed,out string original)
    {
        original="";
        int t=tool.I("Turn"),e=tool.I("EmpireIndex"),r=tool.I("Round");
        int seq=first.I("CallSequence"),after=next.I("CallSequence");
        bool Call(J c,int round)=>Valid(c) && c.I("Turn")==t && c.I("EmpireIndex")==e && c.I("Round")==round &&
            c.I("CallIndexWithinTurn")==round && c.I("SubPhaseIndex")==1 && c.I("SubPhase")==1 && c.S("PhaseKind")=="Interactive";
        if(t<=0 || e<0 || r is <2 or >=100 || seq<1 || after<=seq || !Call(first,r) || !Call(next,r+1) ||
           first.S("ServedModel")!=next.S("ServedModel") || !source.Known() ||
           calls.Count(c=>c.I("CallSequence")==seq || c.I("CallSequence")==after)!=2 ||
           calls.Any(c=>c.I("EmpireIndex")==e && c.I("CallSequence")>seq && c.I("CallSequence")<after) ||
           !CivicPanelMenu(first,source,out var oldMenu) || !CivicPanelMenu(next,request,out var newMenu) ||
           CivicPanelPalette(next,oldMenu,newMenu) is not {} dynamicNotice)return false;
        var group=tools.Where(x=>x.I("ProviderCallSequence")==seq).ToArray();
        var hashes=first.List("ReturnedToolDigests").Select(x=>x.Value()).ToArray();
        var replies=next.List("ReturnedToolDigests").Select(x=>x.Value()).ToArray();
        if(group.Length is <4 or >64 || !OneToOne(group,hashes) || !SameMapEchoBlock(request,group) ||
           !OneToOne(following,replies) || following.Length==0 || following[0].S("ToolName")!="battle_command" ||
           following.Any(x=>x.I("ProviderCallSequence")!=after || !Binds(x,t,e,r+1,replies,newMenu)))return false;
        var involved=group.Append(following[0]).Select(x=>x.S("ToolCallId")).ToHashSet(StringComparer.Ordinal);
        var session=calls.Where(c=>c.I("Turn")==t && c.I("EmpireIndex")==e && c.I("SubPhaseIndex")==1)
            .Select(c=>c.I("CallSequence")).ToHashSet();
        if(involved.Count!=group.Length+1 || tools.Count(x=>session.Contains(x.I("ProviderCallSequence")) &&
            involved.Contains(x.S("ToolCallId")))!=involved.Count)return false;
        var all=request.List("messages").ToArray();
        if(all.Length<=group.Length)return false;
        var parent=all[all.Length-1-group.Length];var echo=parent.List("tool_calls").ToArray();
        var delivered=all[^group.Length..];
        if(parent.S("role")!="assistant" || echo.Length!=group.Length ||
           group[2].S("ToolName")!="enact_civic" || group[^1].S("ToolName")!="inspect_definition")return false;
        var previous=source.List("messages").LastOrDefault();
        if(previous.S("role")!="tool")return false;
        var action=group[2];var battle=following[0];var d=action.P("Delivery");var last=group[^1].P("Delivery");
        if(CivicPanelClock(d,"Input") is not {} start || CivicPanelClock(d,"Returned") is not {} end ||
           CivicPanelClock(last,"Returned") is not {} sent || CivicPanelClock(battle.P("Delivery"),"Input") is not {} pre ||
           start.Frame>=end.Frame || start.Observation>=end.Observation || start.Time>=end.Time ||
           sent.Frame!=end.Frame || sent.Observation<=end.Observation || sent.Time<=end.Time ||
           (long)sent.Frame+1!=resumed || pre.Frame!=resumed || pre.Observation<=sent.Observation || pre.Time<=sent.Time)return false;
        J Args(J row){
            try {var arg=Parse(row.S("ArgumentsJson"));return UniqueKeys(arg) && arg.ValueKind==JsonValueKind.Object?arg:default;}
            catch(JsonException){return default;}
        }
        var selection=Args(battle);
        string id=selection.P("battleId").Value();
        if(!PositiveId(id) || !WholeObject(selection,2) || selection.S("action")!="end_deployment" ||
           !ulong.TryParse(id,NumberStyles.None,CultureInfo.InvariantCulture,out ulong fight))return false;
        string? restored=null;
        for(int i=0;i<group.Length;i++){
            var row=group[i];var stamp=row.P("Delivery");var message=delivered[i];var args=Args(row);
            string name=row.S("ToolName"),uid=row.S("ToolCallId"),body=message.S("content");
            if(!args.Known() || !Binds(row,t,e,r,hashes,oldMenu) || !TypedEcho(echo[i],row) ||
               message.S("role")!="tool" || message.S("tool_call_id")!=uid || message.P("name").Known() && message.S("name")!=name ||
               all.Count(v=>v.S("role")=="tool" && v.S("tool_call_id")==uid)!=1 ||
               row.P("PendingVerification").ValueKind!=JsonValueKind.False || !row.B("Succeeded") || row.S("ErrorCode")!="" ||
               row.P("IsEndTurnGate").ValueKind!=JsonValueKind.False || stamp.I("Schema")!=1 || stamp.I("BodyChars")<=0 || !UpperDigest(stamp.S("BodySha256")) ||
               CivicPanelClock(stamp,"Input")!=(i<=2?start:sent) ||
               CivicPanelClock(stamp,"Returned")!=(i<2?start:i==2?end:sent))return false;
            if(i!=2 && (row.I("OrderRows")!=0 || row.I("VerifiedActions")!=0 || row.S("ReceiptId")!="" ||
                row.P("Observation").Known() || stamp.P("OrderText").Known()))return false;
            if(i<2){
                if(name!="view_panel" || !WholeObject(args,2) || args.S("tab")!="military" ||
                   args.S("targetId")!="battle:"+id+(i==0?"":":roster") || !body.EndsWith("\r\n",StringComparison.Ordinal) ||
                   body[..^2]!=body.TrimEnd() || !ReverseOldPanel(stamp,body[..^2],t,e,r+1,sent.Frame,out var prior))return false;
                if(uid==tool.S("ToolCallId")){
                    if(restored!=null || body!=text || row.GetRawText()!=tool.GetRawText())return false;
                    restored=prior;
                }
            }else{
                if(i>2 && name is not ("map_hex" or "view_panel" or "inspect_definition") ||
                   name=="view_panel" && args.S("tab")!="cities" || VerifiedBody(stamp,body) is not {} clean ||
                   clean!=clean.TrimEnd() || i<group.Length-1 && body!=clean)return false;
                if(i==group.Length-1){
                    string tail=body[clean.Length..];
                    if(!tail.StartsWith(dynamicNotice,StringComparison.Ordinal) ||
                       !SharedHistoryClock(stamp,clean+tail[dynamicNotice.Length..],t,e,r+1,sent.Frame,"Interactive",false,fight))return false;
                    string prefix=$"\n\n[T{t} E{e} turn response ";
                    string time=tail[(dynamicNotice.Length+prefix.Length+(r+1).ToString().Length+1)..];
                    int cut=time.IndexOf(']');
                    if(cut<=0 || !int.TryParse(time[..cut],NumberStyles.None,CultureInfo.InvariantCulture,out int cap) ||
                       cap>100 || cap-r<=3)return false;
                    string old=prefix+$"{r}/{cap}] {cap-r+1} response(s) left including this one.";
                    string marked=previous.S("content");
                    if(marked.Split(old,StringSplitOptions.None).Length!=2 ||
                       marked.Split(prefix,StringSplitOptions.None).Length!=2)return false;
                }
            }
        }
        if(restored==null || CivicPanelAction(action,t,e,r,"activate_civic","OrderActivateCivic") is not {} law ||
           CivicPanelAction(battle,t,e,r+1,"battle_tactical","OrderBattleEndDeployment") is not {} deploy ||
           (long)law.PreSeq+2!=deploy.PreSeq)return false;
        int where=Array.FindIndex(orders,a=>a.S("ReceiptId")==law.Action.S("ReceiptId"));
        if(where<0 || where+1>=orders.Length || orders[where+1].S("ReceiptId")!=deploy.Action.S("ReceiptId"))return false;
        var parameters=deploy.Action.P("Parameters");string battleTurn=parameters.S("battleTurn");
        if(parameters.S("operation")!="end_deployment" || parameters.S("phase")!="Deployment" ||
           parameters.S("battleGuid")!=id || !int.TryParse(battleTurn,NumberStyles.None,CultureInfo.InvariantCulture,out int turn) ||
           turn<0 || turn.ToString(CultureInfo.InvariantCulture)!=battleTurn)return false;
        static string Role(J v)=>v.P("Military").List("ActiveBattles").FirstOrDefault().At("ViewerTurn.ViewerRole").Value();
        string role=Role(law.First);
        var bridge=law.First.At("Meta.BridgeVersion").Value();
        if(role is not ("Attacker" or "Defender") || bridge=="" || new[]{law.First,law.Last,deploy.First}.Any(v=>
           Role(v)!=role || v.At("Meta.BridgeVersion").Value()!=bridge ||
           !CivicPanelDeployment(v,t,e,id,battleTurn)))return false;
        var w=new ActionWitness(t,e,1,r,end.Frame,"activate_civic","OrderActivateCivic",law.Action.P("Parameters"),
            Args(action),law.First,law.Last,delivered[2].S("content"),null){Primary=law.Receipt};
        var tag=d.P("OrderText");
        if(tag.P("Leading").Known() || !tag.P("Trailing").Known() || ChosenLaw(w) is not {} lawData ||
           !CheckedCivicReply(w,action,lawData))return false;
        original=restored;
        return true;
    }
}
