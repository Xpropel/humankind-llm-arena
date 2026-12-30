using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    // The selectors are recomputed from the verified input. The returned observation
    // only bounds the denial. It cannot supply a missing fact for the earlier text.
    static bool DeniedMapText(J tool,J row,J ticket,J before,J after,J actor,J origin,J dest,
        string lead,string end,string body)
    {
        string key=row.S("ActionId");
        int seat=tool.I("EmpireIndex"),width=before.P("Meta").I("WorldWidth"),height=before.P("Meta").I("WorldHeight");
        var proof=tool.P("Delivery");var obs=tool.P("Observation");
        bool EmptyVerification(J x)=>x.P("VerificationMessage").ValueKind is JsonValueKind.Null or JsonValueKind.Undefined ||
            x.P("VerificationMessage").ValueKind==JsonValueKind.String && x.S("VerificationMessage")=="";
        if(proof.I("MovePairVersion")!=1 || !QueueReceiptKey(tool.S("ReceiptId")) || row.S("PhaseKind")!="Interactive" ||
           row.I("SubPhase")!=row.I("Round") || seat is <0 or >3 || !UniqueKeys(ticket) ||
           row.P("SubmittedTargetTile").Known() || ticket.P("SubmittedTargetTile").Known() ||
           !EmptyVerification(row) || !EmptyVerification(ticket) ||
           new[]{"March","OrderText","MovementAlert","ReadAlert","PanelAlert"}.Any(x=>proof.P(x).Known()) ||
           new[]{before,after}.Any(v=>v.At("Meta.BridgeVersion").Value()!="0.6.20" ||
               v.P("Meta").I("NumberOfMajorEmpires")!=4 || !IsReadyFlag(v.P("Meta"),"WorldWrap") ||
               v.At("Meta.EmpireGuid").ValueKind!=JsonValueKind.Number) ||
           before.P("Meta").B("WorldWrap")!=after.P("Meta").B("WorldWrap") ||
           actor.P("ArmyGuid").ValueKind!=JsonValueKind.Number || actor.I("TerritoryIndex")!=origin.I("TerritoryIndex") ||
           actor.I("TileIndex")!=origin.I("TileIndex") || !KnownPosition(ArmyMark(actor),width,height,seat))return false;

        bool Endpoint(J v,string side){
            if(v.P("Military").List("OwnArmies").Where(x=>x.P("ArmyGuid").Value()==actor.P("ArmyGuid").Value())
                  .Take(2).ToArray() is not [var a] || ArmyMark(a)!=ArmyMark(actor) || a.S("State")!="Idle" ||
               a.I("TerritoryIndex")!=origin.I("TerritoryIndex") || a.P("ArmyGuid").ValueKind!=JsonValueKind.Number ||
               a.At("OwnCondition.OwnRosterVerified").ValueKind!=JsonValueKind.True ||
               a.P("ViewerBattleSlot").Known() && a.P("ViewerBattleSlot").D() is not <0 ||
               new[]{"IsLocked","IsRetreating","IsAutoExplore","OwnCondition.IsLockedByBattle",
                     "OwnCondition.HasGoToAction","OwnCondition.CanFurtherGoToAction"}.Any(k=>a.At(k).ValueKind!=JsonValueKind.False) ||
               new[]{"GoToDestinationTileIndex","GoToDestinationTurn"}.Any(k=>a.P(k).ValueKind!=JsonValueKind.Null) ||
               a.I("UnitsTotalCount")<=0 || a.I("UnitsTotalCount")!=a.List("Units").Count() ||
               a.List("Units").Any(u=>u.P("MovementRatio").D() is not (>0 and <=1) ||
                   u.P("UnitGuid").ValueKind!=JsonValueKind.Number || !PositiveId(u.P("UnitGuid").GetRawText())) ||
               obs.P(side).List("Selections").ToArray() is not [var choice] || choice.S("ActionId")!=key ||
               choice.List("Armies").ToArray() is not [var read] ||
               new[]{"ArmyGuid","TileIndex","State","IsLocked","GoToDestinationTileIndex","GoToDestinationTurn"}
                   .Any(k=>read.P(k).ValueKind!=a.P(k).ValueKind || !SameData(read.P(k),a.P(k))))return false;
            var ids=a.List("Units").Select(u=>u.P("UnitGuid").GetRawText()).ToArray();
            return ids.SequenceEqual(read.List("Members").Select(x=>x.GetRawText())) &&
                ids.Order().SequenceEqual(actor.List("Units").Select(u=>u.P("UnitGuid").GetRawText()).Order());
        }
        if(!Endpoint(before,"Input") || !Endpoint(after,"Returned") ||
           !RefusedMapFacts(before,actor,origin,dest,false,out var first))return false;
        if(body==lead+first+end)return true;
        return before.At("Meta.IsReady").ValueKind==JsonValueKind.False &&
            RefusedMapFacts(before,actor,origin,dest,true,out var second) &&
            body==lead+second+end+DeniedRange(actor.P("ArmyGuid").Value());
    }

    // A global Seq may have intervening seats. The index is not an
    // observation clock. Both capture stamps come from the digested views.
    static bool DeniedMapIndex(J[] index,J first,J last,J order)
    {
        int lo=first.I("Seq"),hi=last.I("Seq"),t=order.I("Turn"),e=order.I("EmpireIndex");
        bool Own(J x)=>x.I("Turn")==t && x.I("Seat")==e;
        if(lo<0 || hi<=lo || first.I("SandboxFrame")>=last.I("SandboxFrame") ||
           first.S("Stage")!="pre_action" || last.S("Stage")!="post_reject" ||
           first.S("Sha256").Same(last.S("Sha256")) ||
           index.Count(x=>Own(x) && x.S("ActionId")==order.S("ActionId"))!=2 ||
           index.Any(x=>Own(x) && x.I("Seq")>lo && x.I("Seq")<hi))return false;
        foreach(var x in new[]{first,last}){
            string sha=x.S("Sha256");
            if(!Own(x) || x.S("ToolName")!="move_army" || x.S("ActionType")!="move_army" ||
               x.S("ActionId")!=order.S("ActionId") || sha.Length!=64 || !sha.All(char.IsAsciiHexDigit) ||
               index.Count(k=>k.I("Seq")==x.I("Seq"))!=1 || !index.Contains(x))return false;
        }
        return true;
    }

    // No successful tool, native post or positive transit receipt enters this table.
    sealed record DeniedMapPair(TransitEcho Echo,bool Standalone);
    readonly Dictionary<J,DeniedMapPair> deniedMapPairs=[];
    readonly Dictionary<J,bool> deniedMapWindows=[];

    bool StageDeniedMap(J tool,J order,J ticket,J before,J after,string body)
    {
        string key=tool.S("ReceiptId");
        if(!HasPlainMoveGuide(body) || !body.Contains(DeniedMapIntro,StringComparison.Ordinal) ||
           !transitEchoes.TryGetValue(tool,out var q) || !q.Immediate || q.Issued!=tool.I("ProviderCallSequence") ||
           q.Received<=q.Issued || q.Round!=tool.I("Round")+1 || q.ActionSha!=Digest(tool.S("ToolCallId")) ||
           q.ReceiptSha!=Digest(key) || !PlainMoveGuideText(tool,order,ticket,before,after,body) ||
           tools.Count(x=>x.S("ReceiptId").Same(key))!=1 || orders.Count(x=>x.S("ReceiptId").Same(key))!=1 ||
           orders.Count(x=>x.I("Turn")==tool.I("Turn") && x.I("EmpireIndex")==tool.I("EmpireIndex") &&
             (x.S("ToolCallId")==tool.S("ToolCallId") || x.S("ActionId")==order.S("ActionId")))!=1)return false;
        return deniedMapPairs.TryAdd(tool,new(q,exactDeniedGuides.Remove(tool)));
    }

    // Reached through NoteTransitRelease only after the sender digest order, tool
    // menu and complete, adjacent typed assistant/result block have all matched.
    void DeniedMapWindow(J tool,J from,J to,J sent,string wire,int index,int count,bool finalBlock)
    {
        if(!deniedMapPairs.TryGetValue(tool,out var pending))return;
        bool Check(){
            var q=pending.Echo;var d=tool.P("Delivery");
            if(!finalBlock || q.Tools!=count || index<0 || index>=count || q.Issued!=from.I("CallSequence") ||
               q.Received!=to.I("CallSequence") || q.Round!=to.I("Round") ||
               VerifiedBody(d,wire) is not {} signed)return false;
            // Only the last tool can carry the host clock. For an enforced XS
            // sender a bare last slot must also survive the budget check: an
            // absent clock and advisory cannot bypass the missing-notice test.
            if(wire==signed)return pending.Standalone && (index+1<count ||
                from.S("RequestedModel")!=RelayModel || !from.P("BudgetCheck").B("Enforced") ||
                DeniedClockBody(from,sent,"")=="");
            int t=from.I("Turn"),e=from.I("EmpireIndex"),r=from.I("Round");
            int limit=m.P("RedactedConfig").I("PlayerRoundsPerTurn");
            if(DeniedClockBody(from,sent,wire[signed.Length..]) is not {} tick)return false;
            return !pending.Standalone && index+1==count && limit>r &&
                tick.StartsWith($"\n\n[T{t} E{e} turn response {r+1}/{limit}] ",StringComparison.Ordinal) &&
                TextRetirementClock(sent.List("messages").LastOrDefault(),tick,t,e,r,d.I("ReturnedFrame"),"","",false);
        }
        if(!deniedMapWindows.TryAdd(tool,Check()))deniedMapWindows[tool]=false;
    }

    // The advisory is issued by LocalInputLimit from the *previous* request.
    // Recompute from the authenticated sender bytes. Never accept free-form text
    // after the turn clock or use actual billed input as the estimate.
    const string DeniedLimitNotice=" The previous request used at least 70% of the local input estimate limit. Earlier reasoning and tool history count toward this limit. Prioritize outstanding decisions, keep follow-ups focused, and use end_turn when ready. A long session can pause before you use every response.";

    static string? DeniedClockBody(J call,J sent,string tail)
    {
        var b=call.P("BudgetCheck");
        bool notice=tail.EndsWith(DeniedLimitNotice,StringComparison.Ordinal);
        if(!b.Known())return notice ? null : tail;
        if(b.ValueKind!=JsonValueKind.Object || !UniqueKeys(b) || !UniqueKeys(call) ||
           sent.ValueKind!=JsonValueKind.Object || !UniqueKeys(sent) ||
           !b.B("Enforced") || b.P("PreflightViolation").ValueKind!=JsonValueKind.Null ||
           b.P("PostflightViolation").ValueKind!=JsonValueKind.Null ||
           b.P("WireCompaction").ValueKind!=JsonValueKind.Null ||
           b.P("AgyPromptAndSchemaBytes").Known() || b.P("CodexInputBytes").Known() ||
           call.S("RequestedModel")!="deepseek-v4.1-flash-1214" || call.S("ServedModel")!=call.S("RequestedModel") ||
           !Digest(sent.GetRawText()).Same(call.S("RequestSha256")))return null;
        foreach(string k in new[]{"ContextWindow","OutputReserve","InputLimit","CandidateUtf8Bytes","EstimatedInputTokens","ActualInput"})
            if(b.P(k).ValueKind!=JsonValueKind.Number || !b.P(k).TryGetInt32(out int i) || i<=0)return null;
        long size=System.Text.Encoding.UTF8.GetByteCount(sent.GetRawText());
        long estimate=(size*2+4)/5;
        long cap=Math.Min(b.I("InputLimit"),b.I("ContextWindow")-(long)b.I("OutputReserve"));
        if(b.I("CandidateUtf8Bytes")!=size || b.I("EstimatedInputTokens")!=estimate ||
           call.I("PromptTokens")!=b.I("ActualInput") || call.I("MaxOutputTokens")!=b.I("OutputReserve") ||
           cap<=0 || b.I("ActualInput")>cap || estimate>cap || notice!=(estimate*10>=cap*7))return null;
        return notice ? tail[..^DeniedLimitNotice.Length] : tail;
    }

    void CompleteDeniedMaps()
    {
        bool Signed(int seq)=>transitProviders.Contains(seq) &&
            calls.Where(c=>c.I("CallSequence")==seq).Take(2).ToArray() is [var call] && SignPassage(call);
        foreach(var (tool,entry) in deniedMapPairs){
            bool ok=deniedMapWindows.TryGetValue(tool,out bool exact) && exact &&
                Signed(entry.Echo.Issued) && Signed(entry.Echo.Received);
            void Note(string key)=>CheckValue("MoveDeniedFeedback",tool.I("Turn"),tool.I("EmpireIndex"),tool.I("Round"),
                tool.P("Delivery").I("InputFrame"),key,"1",ok?"1":"0",ok?null:"Unbound");
            Note("NoPost");if(ok){Note("Input");Note("Live");}
        }
        deniedMapPairs.Clear();deniedMapWindows.Clear();
    }
}
