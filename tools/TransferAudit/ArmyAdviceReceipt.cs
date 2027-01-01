using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    // These sentences describe the lack of a verdict. They cannot prove a
    // route, a blocker, current visibility, an issued order or a battle.
    const string ArmyWarningOnly="WithheldArmyNotAdjacentAdvice";
    // Exact read-only text only. The direct status does not authorize a battle or prove a path.
    const string SplitAdviceOnly="WithheldApproachDirectStatus";
    static string WithheldArmyNotice(string nl)=>
        "ERROR [BattlePreviewUnavailable]: Cannot confirm this route in the current player view."+nl+
        "- UnavailableReason=\u0060ApproachUnavailable\u0060. No combat verdict was returned."+nl+
        "- READ-ONLY: NO order was dispatched and no attack semantics were changed."+nl+
        "- Next steps: The current view establishes neither a route nor a blocker. Check the army position and target visibility.\n"+
        "The requested approach has no visible result. Neither a path nor a blocker is established. "+
        "Destination options are requests only. No applied route settings were reported. "+
        "A direct preview requires adjacency. Route options cannot move the army. "+
        "Recheck current positions and visibility. Wait for a change before repeating this preview."+nl+
        "[DirectEngagementPreview] Status=NotAdjacent — Attacker is not adjacent to the target tile for a direct preview without movement. No order sent."+nl+
        "[ApproachRoutePreview] Status=Unavailable — EntireRouteVisible preserved; no fog path revealed.\n"+
        "[BattleCreationEligibility] Visible=unknown@F? | Previewable=unknown | DirectOrderValid=unknown@F? | GoToOrderValid=unknown | PublicReason=ApproachUnavailable";

    // Called only after the original clock, body digest, role and zero-row checks.
    static string? ArmyAdviceKey(J tool,string original,bool separatedPanelAlert=false)
    {
        var d=tool.P("Delivery");
        if(tool.P("Succeeded").ValueKind!=JsonValueKind.False || tool.S("ErrorCode")!="BattlePreviewUnavailable" ||
           tool.I("VerifiedActions")!=0 || tool.I("ProviderCallSequence")<1 || string.IsNullOrWhiteSpace(tool.S("ToolCallId")) ||
           tool.P("PendingVerification").ValueKind!=JsonValueKind.False || tool.P("IsEndTurnGate").ValueKind!=JsonValueKind.False ||
           (separatedPanelAlert ? !d.P("PanelAlert").Known() : d.P("PanelAlert").Known()) ||
           d.P("OrderText").Known() || d.P("MovementAlert").Known())return null;
        string raw=tool.S("ArgumentsJson");
        var a=Parse(raw);
        bool city=a.P("targetCityId").Known();
        string own=a.S("armyId"),target=a.S(city?"targetCityId":"targetArmyId");
        int turns=a.I("maxTurns");
        bool simple=WholeObject(a,3);
        if((!simple && !(WholeObject(a,4) && IsReadyFlag(a,"acceptHostileAtDestination"))) ||
           turns<1 || !PositiveId(own) || !PositiveId(target) || own==target)return null;
        bool warning=!city && (original==WithheldArmyNotice("\r\n") || original==WithheldArmyNotice("\n"));
        if(simple && warning)return ArmyWarningOnly;

        // RequestIdentity adds exactly one LF and the caller's own request, never a result.
        // The argument digest and typed echo bind the foreign selector, which is not printed.
        if(raw.Length>512 || raw.Contains('\\') || tool.S("TargetKey")!="battle_preview:"+own ||
           tool.P("ReceiptId").ValueKind!=JsonValueKind.Null || tool.P("Observation").ValueKind!=JsonValueKind.Null ||
           a.P("maxTurns").GetRawText()!=turns.ToString(System.Globalization.CultureInfo.InvariantCulture))return null;
        if(d.P("ReadAlert").Known() || d.P("RouteAlert").Known() || d.P("TurnAlert").Known())return null;
        if(warning)return ArmyWarningOnly;
        if(WithheldPreview(a,original,currentSplit:true))return SplitAdviceOnly;
        if(!simple || city)return null;
        string label=FormattableString.Invariant($"\nRequest only. Own armyId={own}, requested maxTurns={turns}.");
        return original==WithheldArmyNotice("\r\n")+label || original==WithheldArmyNotice("\n")+label ? ArmyWarningOnly : null;
    }

    // Both requests have already passed Request(), including their byte digests.
    // Require one adjacent response block in the same order as the original tools.
    // Only the last result can carry a clock. Authenticate the unchanged signed body
    // first and verify both consecutive ticks against the recorded interactive limit.
    // This checks delivery of a withheld preview. It cannot establish a move or a path.
    static bool ClockedArmyNotice(J source,J prior,int limit,J[] issued,J[] rows,string body)
    {
        int turn=source.I("Turn"),seat=source.I("EmpireIndex"),round=source.I("Round");
        if(round<2 || limit is <6 or >100 || round>limit-4 || source.I("CallIndexWithinTurn")!=round ||
           issued.Length is <1 or >16 || rows.Length<=issued.Length || !UniqueKeys(prior) ||
           prior.S("role")!="tool" || string.IsNullOrWhiteSpace(prior.S("tool_call_id")) ||
           !UniqueKeys(source) || issued.Any(x=>x.S("ToolCallId")==prior.S("tool_call_id")) ||
           BoundPreviewOrder(issued[^1],body)!=ArmyWarningOnly)return false;
        string Clock(int r)=>FormattableString.Invariant(
            $"\n\n[T{turn} E{seat} turn response {r}/{limit}] {limit-r+1} response(s) left including this one.");
        string old=prior.S("content");int offset=old.Length-Clock(round).Length;
        if(offset<=0 || old.IndexOf("\n\n[T",StringComparison.Ordinal)!=offset ||
           !old.EndsWith(Clock(round),StringComparison.Ordinal) || rows[^1].S("content")!=body+Clock(round+1))
            return false;

        var last=issued[^1].P("Delivery");
        if(CivicPanelClock(last,"Input") is not {} stamp)return false;
        int start=rows.Length-issued.Length;
        var digests=source.List("ReturnedToolDigests").Select(x=>x.Value()).ToArray();
        if(start<2 || digests.Length!=issued.Length || !UniqueKeys(rows[start-1]) ||
           !UniqueKeys(rows[start-2]) || !SameData(prior,rows[start-2]))return false;
        for(int j=0;j<issued.Length;j++){
            var t=issued[j];var d=t.P("Delivery");var reply=rows[start+j];
            string name=t.S("ToolName"),id=t.S("ToolCallId");
            string signed=j==issued.Length-1?body:reply.S("content");
            if(!UniqueKeys(t) || !UniqueKeys(reply) || string.IsNullOrWhiteSpace(id) ||
               name is not ("battle_preview" or "map_route" or "view_panel") ||
               t.I("Turn")!=turn || t.I("EmpireIndex")!=seat || t.I("Round")!=round ||
               t.I("ProviderCallSequence")!=source.I("CallSequence") || t.I("OrderRows")!=0 ||
               t.I("VerifiedActions")!=0 || !FieldFalse(t,"PendingVerification") || !FieldFalse(t,"IsEndTurnGate") ||
               t.P("ReceiptId").Known() || t.P("Observation").Known() ||
               !ToolDigest(id,name,t.S("ArgumentsJson")).Same(digests[j]) ||
               d.I("Schema")!=1 || CivicPanelClock(d,"Input")!=stamp || CivicPanelClock(d,"Returned")!=stamp ||
               signed.Length==0 || VerifiedBody(d,signed)!=signed ||
               rows.Count(x=>x.S("role")=="tool" && x.S("tool_call_id")==id)!=1 ||
               rows.Where(x=>x.S("role")=="assistant").SelectMany(x=>x.List("tool_calls")).Count(x=>x.S("id")==id)!=1 ||
               (name=="battle_preview" ? BoundPreviewOrder(t,signed)!=ArmyWarningOnly :
                   !t.B("Succeeded") || t.S("ErrorCode")!=""))return false;
        }
        return true;
    }

    static bool LiveClockedArmyNotice(J source,int limit,J[] issued,J[] rows,string body,J prior=default)
    {
        int turn=source.I("Turn"),seat=source.I("EmpireIndex"),round=source.I("Round");
        if(turn<1 || seat<0 || round<1 || limit is <6 or >100 || round>=limit ||
           issued.Length is <1 or >16 || rows.Length<=issued.Length || !UniqueKeys(source) ||
           BoundPreviewOrder(issued[^1],body) is not (ArmyWarningOnly or SplitAdviceOnly))return false;
        var lastDelivery=issued[^1].P("Delivery");
        if(CivicPanelClock(lastDelivery,"Returned") is not {} finalStamp)return false;
        int start=rows.Length-issued.Length;
        var digests=source.List("ReturnedToolDigests").Select(x=>x.Value()).ToArray();
        if(start<2 || digests.Length!=issued.Length || !OneToOne(issued,digests) ||
           !UniqueKeys(rows[start-1]) || rows[start-1].S("role")!="assistant")return false;
        if(prior.ValueKind!=JsonValueKind.Undefined){
            if(!UniqueKeys(prior) || !UniqueKeys(rows[start-2]) || !SameData(prior,rows[start-2]))return false;
            if(prior.S("role")=="tool"){
                if(round<2 || string.IsNullOrWhiteSpace(prior.S("tool_call_id")) ||
                   issued.Any(x=>x.S("ToolCallId")==prior.S("tool_call_id")))return false;
                string prevClock=FormattableString.Invariant(
                    $"\n\n[T{turn} E{seat} turn response {round}/{limit}] {limit-round+1} response(s) left including this one.");
                string old=prior.S("content");
                int firstTick=old.IndexOf("\n\n[T",StringComparison.Ordinal);
                int lastTick=old.LastIndexOf("\n\n[T",StringComparison.Ordinal);
                if(firstTick<=0 || firstTick!=lastTick || !old[firstTick..].StartsWith(prevClock,StringComparison.Ordinal))
                    return false;
            }
        }
        int prevOutFrame=-1;long prevOutObs=-1;
        for(int j=0;j<issued.Length;j++){
            var t=issued[j];var d=t.P("Delivery");var reply=rows[start+j];
            string name=t.S("ToolName"),id=t.S("ToolCallId"),wire=reply.S("content");
            bool readOnly=name is "battle_preview" or "map_route" or "view_panel" or "map_hex" or "inspect_definition";
            if(!UniqueKeys(t) || !UniqueKeys(reply) || string.IsNullOrWhiteSpace(id) ||
               t.I("Turn")!=turn || t.I("EmpireIndex")!=seat || t.I("Round")!=round ||
               t.I("ProviderCallSequence")!=source.I("CallSequence") ||
               !FieldFalse(t,"PendingVerification") || !FieldFalse(t,"IsEndTurnGate") ||
               !ToolDigest(id,name,t.S("ArgumentsJson")).Same(digests[j]) ||
               d.I("Schema")!=1 || CivicPanelClock(d,"Input") is not {} inClk ||
               CivicPanelClock(d,"Returned") is not {} outClk ||
               (readOnly && (t.I("OrderRows")!=0 || t.I("VerifiedActions")!=0 ||
                   t.P("ReceiptId").Known() || t.P("Observation").Known() || inClk!=outClk)) ||
               outClk.Frame<inClk.Frame || outClk.Observation<inClk.Observation ||
               j>0 && (inClk.Frame<prevOutFrame || inClk.Observation<prevOutObs) ||
               rows.Count(x=>x.S("role")=="tool" && x.S("tool_call_id")==id)!=1 ||
               rows.Where(x=>x.S("role")=="assistant").SelectMany(x=>x.List("tool_calls")).Count(x=>x.S("id")==id)!=1)
                return false;
            prevOutFrame=outClk.Frame;prevOutObs=outClk.Observation;
            if(j<issued.Length-1){
                if(wire.Length==0)return false;
                if(VerifiedBody(d,wire)!=wire){
                    string trimmed=wire.EndsWith("\r\n",StringComparison.Ordinal)?wire[..^2]:wire;
                    if(!trimmed.StartsWith("[Superseded T",StringComparison.Ordinal) ||
                       !ReverseOldPanel(d,trimmed,turn,seat,round+1,finalStamp.Frame,out _))return false;
                }
            }else{
                if(VerifiedBody(d,wire)!=body ||
                   !SharedHistoryClock(d,wire,turn,seat,round+1,finalStamp.Frame,"Interactive"))return false;
            }
        }
        return true;
    }

    static int ArmyAdviceReceiver(J c,J receiver,J[] stream,J next,J[] issued,J tool,string body,
        J prior=default,int limit=0)
    {
        if(!Valid(c) || !Valid(receiver) || c.S("PhaseKind")!="Interactive" || receiver.S("PhaseKind")!="Interactive" ||
           c.S("ServedModel")!=receiver.S("ServedModel") || c.I("CallIndexWithinTurn")<1 ||
           receiver.I("CallIndexWithinTurn")!=c.I("CallIndexWithinTurn")+1 ||
           TransitRecipient(c,receiver,tool,stream,issued.Length,body) is not {Immediate:true} recipient ||
           !ContiguousToolResults(next,issued,1))return 0;
        string id=tool.S("ToolCallId");
        var rows=next.List("messages").ToArray();
        int i=Array.FindIndex(issued,x=>x.Equals(tool));
        int k=Array.FindIndex(rows,x=>x.S("role")=="tool" && x.S("tool_call_id")==id);
        if(i<0 || k<=i || k-i+issued.Length>rows.Length ||
           rows[k-i-1].S("role")!="assistant")return 0;
        if(tool.S("ToolName")=="battle_preview" && (c.I("SubPhaseIndex")!=1 || k-i+issued.Length!=rows.Length))return 0;
        if(rows[k].S("content")!=body && (i!=issued.Length-1 || k!=rows.Length-1 ||
           !ClockedArmyNotice(c,prior,limit,issued,rows,body) && !LiveClockedArmyNotice(c,limit,issued,rows,body,prior)))return 0;
        var echo=rows[k-i-1].List("tool_calls").ToArray();
        if(echo.Length!=issued.Length)return 0;
        for(int j=0;j<issued.Length;j++){
            var row=rows[k-i+j];
            if(!TypedEcho(echo[j],issued[j]) || row.S("role")!="tool" ||
               row.S("tool_call_id")!=issued[j].S("ToolCallId") ||
               row.P("name").Known() && row.S("name")!=issued[j].S("ToolName"))return 0;
        }
        return recipient.Received;
    }

    readonly List<(int T,int E,int R,int Frame,int Source,int Next,string Kind)> armyAdvicePending=[];
    void CompleteArmyAdvice()
    {
        foreach(var (t,e,r,f,source,next,kind) in armyAdvicePending){
            bool exact=next>source && MilitaryPassage(source) && MilitaryPassage(next);
            CheckValue("PreviewOrderBoundary",t,e,r,f,kind,"bounded",exact?"bounded":"",exact?null:"Unbound");
        }
        armyAdvicePending.Clear();
    }
}
