using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    // These sentences describe the lack of a verdict. They cannot prove a
    // route, a blocker, current visibility, an issued order or a battle.
    const string ArmyWarningOnly="WithheldArmyNotAdjacentAdvice";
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
    static bool ArmyWarningText(J tool,string original)
    {
        var d=tool.P("Delivery");
        if(tool.P("Succeeded").ValueKind!=JsonValueKind.False || tool.S("ErrorCode")!="BattlePreviewUnavailable" ||
           tool.I("VerifiedActions")!=0 || tool.I("ProviderCallSequence")<1 || string.IsNullOrWhiteSpace(tool.S("ToolCallId")) ||
           tool.P("PendingVerification").ValueKind!=JsonValueKind.False || tool.P("IsEndTurnGate").ValueKind!=JsonValueKind.False ||
           d.P("PanelAlert").Known() || d.P("OrderText").Known() || d.P("MovementAlert").Known() ||
           (original!=WithheldArmyNotice("\r\n") && original!=WithheldArmyNotice("\n")))return false;
        var a=Parse(tool.S("ArgumentsJson"));
        return WholeObject(a,3) && a.I("maxTurns")>0 && PositiveId(a.S("armyId")) &&
            PositiveId(a.S("targetArmyId")) && a.S("armyId")!=a.S("targetArmyId");
    }

    // Both requests have already passed Request(), including their byte digests.
    // Require one adjacent response block in the same order as the original tools.
    static int ArmyAdviceReceiver(J c,J receiver,J[] stream,J next,J[] issued,J tool,string body)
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
        if(i<0 || k<=i || rows[k].S("content")!=body || k-i+issued.Length>rows.Length ||
           rows[k-i-1].S("role")!="assistant")return 0;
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

    readonly List<(int T,int E,int R,int Frame,int Source,int Next)> armyAdvicePending=[];
    void CompleteArmyAdvice()
    {
        foreach(var (t,e,r,f,source,next) in armyAdvicePending){
            bool exact=next>source && transitProviders.Contains(source) && transitProviders.Contains(next);
            CheckValue("PreviewOrderBoundary",t,e,r,f,ArmyWarningOnly,"bounded",exact?"bounded":"",exact?null:"Unbound");
        }
        armyAdvicePending.Clear();
    }
}
