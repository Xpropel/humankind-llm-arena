using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    // Count the recorded local refusals first. A missing tool, clock, usage
    // record or page must never make an otherwise in-scope order disappear.
    private object StrikeInputCoverage(int declared)
    {
        var rows=orders.Where(a=>a.S("PhaseKind")=="Interactive" && Preflight(a) &&
            a.S("Outcome")=="Rejected" && a.S("OrderResponse")=="OperationUnavailable" &&
            a.S("ActionType") is "air_strike" or "missile_strike" or "nuclear_strike").ToArray();
        var keys=rows.Select(a=>a.S("ReceiptId")).Where(x=>x.Length==32).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var ledger=orders.Where(a=>keys.Contains(a.S("ReceiptId"))).ToLookup(a=>a.S("ReceiptId"),StringComparer.OrdinalIgnoreCase);
        var linked=tools.Where(t=>keys.Contains(t.S("ReceiptId"))).ToLookup(t=>t.S("ReceiptId"),StringComparer.OrdinalIgnoreCase);
        var sequences=linked.SelectMany(g=>g).Select(t=>t.I("ProviderCallSequence")).Where(n=>n>0).ToHashSet();
        var issued=tools.Where(t=>sequences.Contains(t.I("ProviderCallSequence"))).ToLookup(t=>t.I("ProviderCallSequence"));
        var sources=calls.Where(c=>sequences.Contains(c.I("CallSequence"))).ToLookup(c=>c.I("CallSequence"));
        int withDeclaration=0,withoutDeclaration=0;
        foreach(var row in rows){
            string key=row.S("ReceiptId");
            if(!Guid.TryParseExact(key,"N",out var receipt) || receipt==Guid.Empty || ledger[key].Count()!=1 ||
               linked[key].Take(2).ToArray() is not [var tool])continue;
            int sequence=tool.I("ProviderCallSequence");
            if(sources[sequence].Take(2).ToArray() is not [var source] ||
               !StrikeCoverageLink(row,tool,source,issued[sequence].Take(65).ToArray()))continue;
            if(tool.P("PreflightInput").Known())withDeclaration++;
            else withoutDeclaration++;
        }
        return new{RecordedRefusalRows=rows.Length,WithDeclaration=withDeclaration,WithoutDeclaration=withoutDeclaration,
            UnresolvedRows=rows.Length-withDeclaration-withoutDeclaration,OtherDeclarations=declared-withDeclaration,
            Scope="Interactive local strike refusal rows in this archive. Unresolved rows remain in the total. "+
                "Other declarations have no unique ledger link to these rows. A declaration may be unreadable. "+
                "An absent declaration does not establish the cause, recorder version or file status. "+
                "These counts do not verify a provider response, visibility, delivery or a game effect."};
    }

    // The join uses recorded identities and the exact returned tool slot.
    // It neither consults the optional declaration nor calls the scoring path.
    private static bool StrikeCoverageLink(J order,J tool,J source,J[] batch)
    {
        int turn=order.I("Turn"),seat=order.I("EmpireIndex"),round=order.I("Round");
        string id=order.S("ActionId");
        if(turn<=0 || seat is <0 or >3 || round<=0 || string.IsNullOrWhiteSpace(id) ||
           !DecisionKeys(order) || !DecisionKeys(tool) || !DecisionKeys(source) ||
           order.S("ToolCallId")!=id || order.I("SubPhaseIndex")!=1 || order.I("SubPhase")!=round ||
           !FieldFalse(order,"Succeeded") || !FieldFalse(order,"IsTimeout") ||
           order.P("PostOrderResponse").Known() || order.P("PostOrderResponseValue").Known() ||
           tool.S("ReceiptId")!=order.S("ReceiptId") || tool.S("ToolCallId")!=id || tool.S("ToolName")!="air_command" ||
           tool.I("Turn")!=turn || tool.I("EmpireIndex")!=seat || tool.I("Round")!=round ||
           tool.S("ErrorCode")!="OperationUnavailable" || tool.I("OrderRows")!=1 || tool.I("VerifiedActions")!=0 ||
           !FieldFalse(tool,"Succeeded") || !FieldFalse(tool,"PendingVerification") || !FieldFalse(tool,"IsEndTurnGate") ||
           source.I("Turn")!=turn || source.I("EmpireIndex")!=seat || source.I("Round")!=round ||
           source.I("SubPhase")!=1 || source.I("SubPhaseIndex")!=1 || source.S("PhaseKind")!="Interactive" ||
           source.I("CallIndexWithinTurn")!=round || batch.Length is <1 or >64 ||
           tool.S("ArgumentsJson") is not {Length:>0 and <=8192} raw)return false;
        var hashes=source.List("ReturnedToolDigests").Take(65).Select(x=>x.Value()).ToArray();
        int slot=Array.IndexOf(batch,tool);
        if(slot<0 || !OneToOne(batch,hashes) || hashes[slot]!=ToolDigest(id,"air_command",raw))return false;
        try{
            var args=Parse(raw);
            return DecisionKeys(args) && args.S("op")==order.S("ActionType");
        }catch(JsonException){
            System.Diagnostics.Trace.TraceWarning("Invalid strike arguments. Left the refusal unresolved.");
            return false;
        }
    }
}
