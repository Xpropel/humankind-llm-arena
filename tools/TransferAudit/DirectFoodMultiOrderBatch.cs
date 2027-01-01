using System.Text.Json;
using System.Text.RegularExpressions;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    // Verified multi-order interactive batch support for Repeatable_Food direct buyouts
    // (strictly gated on >= 2 order rows in the round so the single-order DirectFoodBatch
    // and its 48 read-prefix negative controls remain completely untouched).
    bool DirectFoodMultiOrderBatch(ActionWitness w,J tool,J row,J source,J[] batch,Func<J,J> request)
    {
        int seq=source.I("CallSequence"),t=w.T,e=w.Seat,r=w.Round;
        int idx=Array.FindIndex(batch,x=>SameData(x,tool));
        if(idx<0 || batch.Length is <2 or >64 || w.Delivery!=null || w.Body=="" ||
           !SignPassage(source) || source.I("CallIndexWithinTurn")<1 ||
           NoticePeriod(source) is not {} from)return false;

        var roundOrders=orders.Where(x=>x.I("Turn")==t && x.I("EmpireIndex")==e && x.I("Round")==r &&
            x.I("SubPhaseIndex")==1).ToArray();
        if(roundOrders.Length<2 || roundOrders.Count(x=>SameData(x,row))!=1 ||
           batch.Sum(x=>x.I("OrderRows"))!=roundOrders.Length)return false;

        var receiver=calls.Where(c=>c.I("EmpireIndex")==e && c.I("CallSequence")>seq)
            .OrderBy(c=>c.I("CallSequence")).FirstOrDefault();
        int next=receiver.I("CallSequence");
        if(next<=seq || !Valid(receiver) || receiver.I("Turn")!=t || receiver.I("Round")!=r+1 ||
           receiver.I("SubPhaseIndex")!=1 || receiver.S("PhaseKind")!="Interactive" ||
           receiver.I("CallIndexWithinTurn")!=source.I("CallIndexWithinTurn")+1 ||
           receiver.S("ServedModel")!=source.S("ServedModel") || NoticePeriod(receiver) is not {} to ||
           w.ExactReceiver!=0 && w.ExactReceiver!=next)return false;

        J doc;
        try{doc=request(receiver);}
        catch(Exception ex) when(ex is JsonException or InvalidDataException or IOException or UnauthorizedAccessException){return false;}
        if(doc.ValueKind!=JsonValueKind.Object || !UniqueKeys(doc) || !Digest(doc.GetRawText()).Same(receiver.S("RequestSha256")) ||
           !ContiguousToolResults(doc,batch,1))return false;

        var ms=doc.List("messages").ToArray();
        int at=ms.Length-batch.Length-1;
        if(at<2 || ms[at].S("role")!="assistant")return false;
        var echo=ms[at].List("tool_calls").ToArray();
        var ids=batch.Select(x=>x.S("ToolCallId")).ToHashSet(StringComparer.Ordinal);
        if(echo.Length!=batch.Length || ids.Count!=batch.Length ||
           ms.Count(x=>x.S("role")=="tool" && ids.Contains(x.S("tool_call_id")))!=batch.Length ||
           tools.Any(x=>x.I("Turn")==t && x.I("EmpireIndex")==e && x.I("ProviderCallSequence")!=seq &&
               ids.Contains(x.S("ToolCallId"))))return false;

        var priorStamp=from.Done;
        int prevOutFrame=-1;
        long prevOutObs=-1;
        DateTimeOffset prevOutTime=default;
        var usedOrders=new HashSet<int>();
        var receipts=new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        for(int i=0;i<batch.Length;i++){
            var x=batch[i];var proof=x.P("Delivery");var reply=ms[at+1+i];
            string key=x.S("ToolCallId"),name=x.S("ToolName"),text=reply.S("content");
            bool isTarget=i==idx,isLast=i==batch.Length-1;
            if(!UniqueKeys(x) || !UniqueKeys(proof) || x.I("Turn")!=t || x.I("EmpireIndex")!=e || x.I("Round")!=r ||
               x.P("SubPhaseIndex").Known() && x.I("SubPhaseIndex")!=1 ||
               !FieldFalse(x,"IsEndTurnGate") || !FieldFalse(x,"PendingVerification") ||
               CivicPanelClock(proof,"Input") is not {} inClk || CivicPanelClock(proof,"Returned") is not {} outClk ||
               DecisionUtc(proof,"InputCapturedAtUtc")!=inClk.Time || DecisionUtc(proof,"ReturnedCapturedAtUtc")!=outClk.Time ||
               outClk.Frame<inClk.Frame || outClk.Observation<inClk.Observation || outClk.Time<inClk.Time ||
               i>0 && (inClk.Frame<prevOutFrame || inClk.Observation<prevOutObs || inClk.Time<prevOutTime) ||
               DecisionUtc(x,"TimestampUtc") is not {} stamp || stamp<priorStamp || stamp<outClk.Time ||
               !TypedEcho(echo[i],x) || reply.S("role")!="tool" || reply.S("tool_call_id")!=key ||
               reply.P("name").Known() && reply.S("name")!=name ||
               VerifiedBody(proof,text) is not {Length:>0} signed || string.IsNullOrWhiteSpace(signed) ||
               signed.StartsWith("[Superseded T",StringComparison.Ordinal))return false;

            if(isTarget && (signed!=w.Body || name!="city_buyout" || !x.B("Succeeded") || x.I("OrderRows")!=1 || x.I("VerifiedActions")!=1))
                return false;

            int orderRows=x.I("OrderRows");
            if(orderRows==0){
                if(x.B("Succeeded")){
                    if(x.S("ErrorCode")!="" || x.I("VerifiedActions")!=0 ||
                       outClk!=inClk || x.P("Observation").Known() ||
                       x.P("ReceiptId").Known() && (x.P("ReceiptId").ValueKind!=JsonValueKind.String || x.S("ReceiptId")!=""))
                        return false;
                }else{
                    if(isTarget || x.S("ErrorCode")=="" || x.I("VerifiedActions")!=0 ||
                       outClk.Frame!=inClk.Frame || outClk.Observation<inClk.Observation || x.P("Observation").Known() ||
                       x.P("ReceiptId").Known() && (x.P("ReceiptId").ValueKind is not (JsonValueKind.Null or JsonValueKind.String) ||
                           x.P("ReceiptId").ValueKind==JsonValueKind.String && x.S("ReceiptId")!=""))
                        return false;
                }
            }else if(orderRows==1){
                string actionId=name=="city_queue"?key+"_0":key;
                int matchIdx=-1;
                for(int oi=0;oi<roundOrders.Length;oi++){
                    if(roundOrders[oi].S("ActionId")==actionId){
                        if(matchIdx>=0)return false;
                        matchIdx=oi;
                    }
                }
                if(matchIdx<0 || !usedOrders.Add(matchIdx))return false;
                var ord=roundOrders[matchIdx];
                if(x.B("Succeeded")){
                    if(x.S("ErrorCode")!="" || x.I("VerifiedActions")!=1 || !ord.B("Succeeded") ||
                       ord.S("Outcome")!="Applied" || !QueueReceiptKey(x.S("ReceiptId")) ||
                       !receipts.Add(x.S("ReceiptId")) || outClk.Frame<=inClk.Frame ||
                       outClk.Observation<=inClk.Observation || outClk.Time<=inClk.Time)
                        return false;
                }else{
                    // Only a cleanly rejected non-target peer (e.g., cursor unconfirmed) is admissible.
                    if(isTarget || x.I("VerifiedActions")!=0 || x.S("ErrorCode")=="" ||
                       ord.B("Succeeded") || ord.S("Outcome")!="Rejected" ||
                       outClk.Frame!=inClk.Frame || outClk.Observation<inClk.Observation)
                        return false;
                }
            }else return false;

            if(!isLast){
                if(signed!=text)return false;
            }else if(text.Length!=signed.Length){
                int limit=m.P("RedactedConfig").I("PlayerRoundsPerTurn");
                if(limit is <4 or >100 || r>=limit)return false;
                string palette="";
                var srcActive=source.List("ActiveTools").Select(a=>a.Value()).ToArray();
                var dstActive=receiver.List("ActiveTools").Select(a=>a.Value()).ToArray();
                if(srcActive.Length>0 || dstActive.Length>0){
                    var nextTools=doc.List("tools").Select(a=>a.At("function.name").Value()).ToArray();
                    var oldSet=new HashSet<string>(srcActive,StringComparer.Ordinal);
                    var freshSet=new HashSet<string>(dstActive,StringComparer.Ordinal);
                    if(oldSet.Count!=srcActive.Length || freshSet.Count!=dstActive.Length ||
                       nextTools.Length==0 || !dstActive.SequenceEqual(nextTools,StringComparer.Ordinal) ||
                       RetirementPalette(source,receiver,oldSet,freshSet) is not {} computed)return false;
                    palette=computed;
                }
                string prefix=signed+palette;
                if(!text.StartsWith(prefix,StringComparison.Ordinal))return false;
                string tail=text[prefix.Length..];
                if(tail.EndsWith(DeniedLimitNotice,StringComparison.Ordinal)){
                    J sentDoc;
                    try{sentDoc=request(source);}
                    catch(Exception ex) when(ex is JsonException or InvalidDataException or IOException or UnauthorizedAccessException){return false;}
                    if(DeniedClockBody(source,sentDoc,tail) is not {} trimmed)return false;
                    tail=trimmed;
                }
                string tick=FormattableString.Invariant($"\n\n[T{t} E{e} turn response {r+1}/{limit}] {limit-r} response(s) left including this one.");
                string expired=FormattableString.Invariant($" Tactical instructions from frames before T{t} E{e} F{outClk.Frame} have expired. Check current controls before acting.");
                string passiveWait=FormattableString.Invariant($"\nAt T{t} E{e} F{outClk.Frame}, no tactical input is due from you. Continue other actions if needed. If finished, use end_turn(summary=\"...\") last with your own nonempty summary. This records your intent. The game can ask you for further decisions this turn.");
                if(tail!=tick && tail!=tick+expired && tail!=tick+passiveWait && tail!=tick+expired+passiveWait)return false;
            }

            priorStamp=stamp;
            prevOutFrame=outClk.Frame;
            prevOutObs=outClk.Observation;
            prevOutTime=outClk.Time;
        }
        return usedOrders.Count==roundOrders.Length && (to.Done-priorStamp).Ticks/10000m-0.005m>=to.Ms;
    }
}
