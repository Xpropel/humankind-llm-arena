using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    // One transient slot. No tool content is retained. Only CompareMessages, after both
    // Request() byte checks, can supply the current and the immediately following wire.
    sealed record WakeRouteSlot(J Tool,string Hash)
    {
        internal bool Owns(J row,string signed)=>row.Equals(Tool) && Digest(signed)==Hash;
    }

    WakeRouteSlot? ReadWakeRoute(J source,J recipient,J sent,J next,J[] batch,J tool,string body,J cfg)
    {
        string name=tool.S("ToolName"),id=tool.S("ToolCallId");
        var d=tool.P("Delivery");
        if(name!="map_route" && !(name=="view_panel" && d.P("Range").Known()))return null;
        int t=tool.I("Turn"),e=tool.I("EmpireIndex"),r=tool.I("Round"),seq=tool.I("ProviderCallSequence");
        int p=source.I("SubPhaseIndex"),steps=cfg.I("PlayerRoundsPerTurn"),limit=cfg.I("TacticalWakeUpRounds");
        int stride=Math.Max(20,Math.Max(steps,limit));
        bool Wake(J x,int round)=>Valid(x) && x.I("Turn")==t && x.I("EmpireIndex")==e && x.I("Round")==round &&
            x.S("PhaseKind")=="WakeUp" && x.I("SubPhaseIndex")==p && x.I("SubPhase")==p &&
            x.I("CallIndexWithinTurn")==(p-1L)*stride+round;
        if(t<1 || e<0 || r<1 || seq<1 || steps is <1 or >100 || limit is <1 or >40 || r>=limit || p<=1 ||
           !Wake(source,r) || !Wake(recipient,r+1) || source.I("CallSequence")!=seq ||
           recipient.I("CallSequence")<=seq || source.S("ServedModel")!=recipient.S("ServedModel") ||
           !transitProviders.Contains(seq) || !SignPassage(source) ||
           !calls.Where(x=>x.I("Turn")==t && x.I("EmpireIndex")==e && x.I("CallSequence")>=seq)
               .OrderBy(x=>x.I("CallSequence")).Take(2).SequenceEqual(new[]{source,recipient}))return null;

        if(!UniqueKeys(tool) || !tool.B("Succeeded") || tool.S("ErrorCode")!="" || string.IsNullOrWhiteSpace(id) ||
           tool.P("SubPhaseIndex").ValueKind!=JsonValueKind.Undefined && tool.I("SubPhaseIndex")!=p ||
           tool.P("PhaseKind").ValueKind!=JsonValueKind.Undefined && tool.S("PhaseKind")!="WakeUp" ||
           tool.I("OrderRows")!=0 || tool.I("VerifiedActions")!=0 || tool.P("ReceiptId").ValueKind!=JsonValueKind.Null ||
           tool.P("Observation").ValueKind!=JsonValueKind.Null || tool.P("PendingVerification").ValueKind!=JsonValueKind.False ||
           tool.P("IsEndTurnGate").ValueKind!=JsonValueKind.False || d.P("OrderText").Known() || d.P("MovementAlert").Known() ||
           d.P("Route").Known() || d.I("InputFrame")<0 || d.I("ReturnedFrame")!=d.I("InputFrame") ||
           d.I("InputObservation")<1 || d.I("ReturnedObservation")!=d.I("InputObservation") ||
           Stamp(d,"InputCapturedAtUtc") is not {} at || Stamp(d,"ReturnedCapturedAtUtc")!=at ||
           VerifiedBody(d,body)!=body)return null;

        var menu=sent.List("tools").Select(x=>x.At("function.name").Value()).ToArray();
        var hashes=source.List("ReturnedToolDigests").Select(x=>x.Value()).ToArray();
        int slot=Array.IndexOf(batch,tool);
        if(slot<0 || menu.Count(x=>x==name)!=1 ||
           menu.Any(x=>x is "move_army" or "army_upkeep" or "army_transfer" or "attack" or "agent_action") ||
           !OneToOne(batch,hashes) || !ContiguousToolResults(next,batch,1))return null;
        var rows=next.List("messages").ToArray();
        int start=rows.Length-batch.Length;
        if(start<1 || rows[start-1].S("role")!="assistant")return null;
        var echo=rows[start-1].List("tool_calls").ToArray();
        if(echo.Length!=batch.Length || rows.Count(x=>x.S("role")=="tool" && x.S("tool_call_id")==id)!=1)return null;
        for(int j=0;j<batch.Length;j++){
            var issued=batch[j];var message=rows[start+j];
            string key=issued.S("ToolCallId"),kind=issued.S("ToolName");
            if(issued.I("Turn")!=t || issued.I("EmpireIndex")!=e || issued.I("Round")!=r ||
               issued.I("ProviderCallSequence")!=seq || !hashes[j].Same(ToolDigest(key,kind,issued.S("ArgumentsJson"))) ||
               message.S("role")!="tool" || message.S("tool_call_id")!=key ||
               message.P("name").Known() && message.S("name")!=kind || !TypedEcho(echo[j],issued))return null;
        }
        // Match only the signed core. The last tool may carry an unsigned reminder.
        string wire=rows[start+slot].S("content");
        if(VerifiedBody(d,wire)!=body || slot+1<batch.Length && wire!=body)return null;
        return new(tool,Digest(body));
    }

    void CompareRouteReads(J tool,string body,string? state,WakeRouteSlot? wake)
    {
        if(state==null)RangeAudit(tool,body,false,wake);
        CheckTacticalPanel(tool,body,state);
        CompareDynamicInput(tool,body,state,wake);
    }

    static bool WakeTerrainText(WakeRouteSlot? scope,J tool,string signed,string terrain)
    {
        if(scope?.Owns(tool,signed)!=true || tool.S("ToolName")!="map_route" ||
           tool.At("Delivery.Range").Known() || tool.At("Delivery.PanelAlert").Known() ||
           RouteReadCore(tool,signed) is not string text)return false;
        var a=Parse(tool.S("ArgumentsJson"));
        string army=a.S("armyId");
        int x=a.I("x"),y=a.I("y"),h=a.I("maxTurns");
        if(!PositiveId(army) || !UniqueKeys(a) || x<0 || y<0 || h<=0 ||
           terrain.Length==0 || terrain.Any(c=>c!='_' && !char.IsAsciiLetterOrDigit(c)) ||
           tool.S("TargetKey")!=$"{army}->({x},{y})" || !ValidWakeOptions(a))return false;
        string line=$"Route withheld outside live sight. Your explored map shows {terrain} at ({x},{y}). "+
            "Travel time, path, costs and blockers are unknown. Check an existing GoTo in view_panel(tab=\"military\"). "+
            $"Read-only request with armyId={army}, x={x}, y={y} and an explicit maxTurns. "+
            "Whole-army moves are unavailable in this reply. No order sent.";
        return text==line || WholeObject(a,4) && text==line+"\n"+RouteRangeHint(army,h);
    }

    static bool ValidWakeOptions(J a)=>a.EnumerateObject().All(k=>k.Name switch{
        "armyId" or "x" or "y" or "maxTurns"=>true,
        "forcedPenultimateTile"=>a.I(k.Name)>=0,
        "acceptFriendlyAtDestination" or "acceptHostileAtDestination" or "oneStepBeforeDestinationMustBeStoppable" or
            "lastTransitionShouldNotEmbarkOrDisembark" or "acceptDirectTransition"=>
                k.Value.ValueKind is JsonValueKind.True or JsonValueKind.False,
        _=>false
    });

    static bool WakeRangeClock(WakeRouteSlot? scope,J tool,string signed)
    {
        if(scope?.Owns(tool,signed)!=true || tool.S("ToolName")!="view_panel" || tool.S("TargetKey")!="military" ||
           tool.At("Delivery.RouteAlert").Known() || PanelAnswer(tool,signed,out var page) is not ("Separated" or "AsRecorded"))
            return false;
        var args=Parse(tool.S("ArgumentsJson"));var d=tool.P("Delivery");var n=d.P("Range");
        int first=d.I("InputFrame"),last=n.I("SearchFrame");
        if(last<=first || !UniqueKeys(args) || args.S("tab")!="military" ||
           args.S("targetId")!=$"range:{n.P("Army").Value()}:{n.I("Horizon")}" ||
           !(WholeObject(args,2) || WholeObject(args,3) && args.I("page")==1))return false;
        string label=$"T{tool.I("Turn")} E{tool.I("EmpireIndex")} F{first}]";
        var lines=page.Replace("\r\n","\n").Split('\n');
        return lines.Length>=5 && (lines[0]=="[Player view "+label || lines[0]=="[Panel input "+label) &&
            lines[1]=="[Panel page 1/1]" && lines[2].StartsWith("## Visible movement range · ",StringComparison.Ordinal) &&
            lines[3]==$"Native range status {n.S("State")}. The current turn counts as turn 1." &&
            lines[4]==$"Army and battle controls F{first}. Range result F{last}. Different frames.";
    }
}
