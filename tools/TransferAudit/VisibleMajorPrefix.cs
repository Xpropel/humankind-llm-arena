using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    // No tool in a mixed prefix supplies part of the signed attack text. All
    // earlier receipts are verified in ledger, assistant and result order.
    bool MajorFieldPrefix(J source,J receiver,J[] toolsInCall,J[] messages)
    {
        int n=toolsInCall.Length,t=source.I("Turn"),e=source.I("EmpireIndex"),r=source.I("Round");
        int seq=source.I("CallSequence"),index=messages.Length-n-1;
        if(n is <4 or >64 || index<0 || messages[index].S("role")!="assistant" ||
           !UniqueKeys(messages[index]) || !ProjectionKey(source,t,e,r) || !ProjectionKey(receiver,t,e,r+1) ||
           calls.Any(c=>c.I("EmpireIndex")==e && c.I("CallSequence")>seq &&
             c.I("CallSequence")<receiver.I("CallSequence")))return false;
        var sent=messages[index].List("tool_calls").ToArray();
        var hashes=source.List("ReturnedToolDigests").Select(x=>x.Value()).ToArray();
        var menu=source.List("ActiveTools").Select(x=>x.Value()).ToHashSet(StringComparer.Ordinal);
        var ledger=orders.Where(x=>x.I("Turn")==t && x.I("EmpireIndex")==e && x.I("Round")==r &&
            x.I("SubPhaseIndex")==1).ToArray();
        if(sent.Length!=n || hashes.Length!=n || ledger.Length!=3 ||
           CivicPanelClock(toolsInCall[0].P("Delivery"),"Input") is not {} stamp)return false;
        var trace=checks.Where(x=>x.Turn==t && x.Seat==e && x.Round==r).ToArray();
        foreach(string stage in new[]{"ChosenTool","ArgumentSchema","FeedbackInRequest","WholeFeedbackBody"}){
            var rows=trace.Where(x=>x.Stage==stage).TakeLast(n).ToArray();
            if(rows.Length!=n || rows.Where((x,i)=>x.Key!=toolsInCall[i].S("ToolName") || x.Status!="Match" ||
                stage=="WholeFeedbackBody" && x.Frame!=toolsInCall[i].P("Delivery").I("ReturnedFrame")).Any())return false;
        }
        var final=toolsInCall[^1].P("Observation");
        var receipts=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if(final.S("GameId")=="" || final.S("LoadId")=="")return false;
        for(int i=0;i<n;i++){
            var x=toolsInCall[i];var d=x.P("Delivery");var response=messages[index+1+i];
            string key=x.S("ToolCallId"),name=x.S("ToolName"),wire=response.S("content");
            if(!UniqueKeys(x) || !UniqueKeys(response) || !TypedEcho(sent[i],x) ||
               x.I("ProviderCallSequence")!=seq || !Binds(x,t,e,r,hashes,menu) ||
               !hashes[i].Same(ToolDigest(key,name,x.S("ArgumentsJson"))) ||
               !x.B("Succeeded") || x.S("ErrorCode")!="" || !FieldFalse(x,"IsEndTurnGate") ||
               !FieldFalse(x,"PendingVerification") || x.I("OrderRows")!=x.I("VerifiedActions") ||
               response.S("role")!="tool" || response.S("tool_call_id")!=key ||
               response.P("name").Known() && response.S("name")!=name ||
               messages.Count(q=>q.S("role")=="tool" && q.S("tool_call_id")==key)!=1 ||
               messages.Where(q=>q.S("role")=="assistant").SelectMany(q=>q.List("tool_calls")).Count(q=>q.S("id")==key)!=1 ||
               VerifiedBody(d,wire) is not {Length:>0} signed || signed!=signed.TrimEnd() ||
               i<n-1 && signed!=wire || signed.StartsWith("[Superseded T",StringComparison.Ordinal) ||
               signed.Contains("[Compacted earlier",StringComparison.Ordinal) ||
               signed.Contains("[... compacted middle",StringComparison.Ordinal) ||
               CivicPanelClock(d,"Input")!=stamp || CivicPanelClock(d,"Returned") is not {} end)return false;
            int slot=i-(n-3);
            if(slot<0){
                if(name is not ("inspect_definition" or "map_city" or "view_panel" or "map_route") ||
                   x.I("OrderRows")!=0 || x.P("Observation").Known() || x.P("ReceiptId").Value()!="" ||
                   end!=stamp)return false;
                continue;
            }
            var row=ledger[slot];var obs=x.P("Observation");
            var (tool,kind,native)=slot switch{
                0=>("army_upkeep","heal_units","OrderHealUnits"),
                1=>("city_queue","enqueue_construction","OrderEnqueueConstructible"),
                _=>("attack","create_battle","OrderCreateBattle")};
            string sub=key+(slot==1?"_0":"");
            if(name!=tool || x.I("OrderRows")!=1 || !QueueReceiptKey(x.S("ReceiptId")) ||
               !receipts.Add(x.S("ReceiptId")) || !AttemptIds(row,x,1,0,1) || !SuccessfulOrder(row) || !Dispatched(row) ||
               row.S("ActionId")!=sub || row.S("ActionType")!=kind || row.S("OrderType")!=native ||
               row.S("Outcome")!="Applied" || end.Observation<=stamp.Observation || end.Frame<=stamp.Frame ||
               end.Time<=stamp.Time || obs.S("GameId")!=final.S("GameId") || obs.S("LoadId")!=final.S("LoadId") ||
               obs.I("Turn")!=t || obs.I("EmpireIndex")!=e || obs.I("InputFrame")!=stamp.Frame ||
               obs.I("ReturnedFrame")!=end.Frame || obs.List("ActionIds").ToArray() is not [var one] ||
               one.Value()!=sub || slot<2 && !MajorPreviousPost(row,x,sub,seq,stamp.Frame,end.Frame))return false;
            stamp=end;
        }
        return true;
    }

    bool MajorPreviousPost(J row,J tool,string id,int seq,int from,int to)
    {
        int t=row.I("Turn"),e=row.I("EmpireIndex"),r=row.I("Round");
        if(!attemptLinks.TryGetValue(row,out var attempts) ||
           attempts is not [{Slot:0,Count:1,State:"ExactToolBody"} hit] ||
           hit.Call!=seq || !hit.Digest.Same(Digest(row.S("ReceiptId"))) ||
           !byAction.TryGetValue((t,e,id),out var list) || list is not [var o] ||
           o.Ordinal!=0 || o.Sequence!=seq || o.Round!=r || o.Turn!=t || o.Seat!=e ||
           o.Action!=row.S("ActionType") || o.Tool!=tool.S("ToolName") ||
           o.InputFrame!=from || o.Frame!=to || o.Acknowledged!="Match" || o.Receipt!="FullBody" ||
           !queueOrderRanges.TryGetValue(o,out var range) || range.Start<0 || range.Start>=range.End ||
           range.End>checks.Count)return false;
        var facts=checks.GetRange(range.Start,range.End-range.Start)
            .Where(x=>x.Stage is "ActionFrames" or "OrderReceipt" or "ExecutionPair").ToArray();
        return facts.Length==4 && facts.All(x=>x.Status=="Match" && x.Turn==t && x.Seat==e && x.Round==r) &&
            facts.Count(x=>x.Stage=="OrderReceipt")==2 &&
            facts.Count(x=>x.Stage=="ActionFrames" && x.Frame==to && x.Key==o.Action)==1 &&
            facts.Count(x=>x.Stage=="ExecutionPair" && x.Frame==to && x.Key==o.Action)==1;
    }
}
