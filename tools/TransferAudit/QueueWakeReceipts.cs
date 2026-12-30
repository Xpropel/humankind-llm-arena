using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    // A typed, same-turn reminder is its own channel. It never enters boundDetail,
    // boundCount, wakeDeliveries or an Outcome's ordinary tool-message verdict.
    private sealed record QueueWakeRow(int Turn,int Seat,int? SourceCall,int? Frame,int? ReceiverCall,int? ReceiverPhase,
        bool SourceBound,bool Claimed,string Status);
    private readonly List<QueueWakeRow> queueWakeRows=[];
    private const string QueueMarker="[Earlier queue result ";
    private static bool QueueReceiptKey(string id)=>Guid.TryParseExact(id,"N",out var guid) && guid!=Guid.Empty;

    private static bool QueueObservation(J value,out long n){
        n=0;
        return value.ValueKind==System.Text.Json.JsonValueKind.Number && value.TryGetInt64(out n) && n>0;
    }

    private static bool QueueWakeScope(J call,J[] batch,J tool,J order,int before,int frame,string game,string load,bool move=false)
    {
        int t=tool.I("Turn"),e=tool.I("EmpireIndex"),r=tool.I("Round"),seq=tool.I("ProviderCallSequence");
        if(t<1 || e<0 || r<1 || seq<=0 || before<0 || frame<=before || !Valid(call) ||
            call.I("Turn")!=t || call.I("EmpireIndex")!=e || call.I("Round")!=r || call.I("CallSequence")!=seq ||
            call.I("SubPhaseIndex")!=1 || call.S("PhaseKind")!="Interactive" || batch.Length<2 ||
            !QueueReceiptKey(tool.S("ReceiptId")) || tool.S("ToolName")!="city_queue" ||
            tool.I("VerifiedActions")!=1 || tool.I("OrderRows")!=1 ||
            batch.Any(x=>x.I("Turn")!=t || x.I("EmpireIndex")!=e || x.I("Round")!=r ||
                x.I("ProviderCallSequence")!=seq || !x.B("Succeeded") || x.B("PendingVerification")) ||
            batch.Count(x=>x.S("ReceiptId")==tool.S("ReceiptId"))!=1 ||
            batch[..^1].Any(x=>x.B("IsEndTurnGate") || x.S("ToolName")=="end_turn" ||
                x.S("ReceiptId")!=tool.S("ReceiptId") && (x.I("VerifiedActions")!=0 ||
                    x.I("OrderRows")!=0 && x.S("ToolName") is not ("save_notes" or "send_feedback" or "send_message" or "read_manual"))))return false;
        var digests=call.List("ReturnedToolDigests").Select(x=>x.Value()).ToArray();
        if(!OneToOne(batch,digests) || !batch.Select(x=>ToolDigest(x.S("ToolCallId"),x.S("ToolName"),x.S("ArgumentsJson")))
                .SequenceEqual(digests,StringComparer.OrdinalIgnoreCase))return false;
        if(batch[..^1].Where(v=>v.S("ReceiptId")==tool.S("ReceiptId")).ToArray() is not [var member] ||
            !member.Equals(tool))return false;
        var gate=batch[^1];var status=gate.P("GateDecision");var g=gate.P("Delivery");
        var d=tool.P("Delivery");var obs=tool.P("Observation");
        if(gate.S("ToolName")!="end_turn" || !gate.B("IsEndTurnGate") || status.I("Schema")!=1 ||
            status.S("Session")!="Interactive" || !status.B("Allowed") || status.I("Blockers")!=0 ||
            g.I("Schema")!=1 || g.I("InputFrame")!=frame || g.I("ReturnedFrame")!=frame ||
            !QueueObservation(d.P("InputObservation"),out long start) || !QueueObservation(d.P("ReturnedObservation"),out long finish) ||
            !QueueObservation(g.P("InputObservation"),out long gateIn) || !QueueObservation(g.P("ReturnedObservation"),out long gateOut) ||
            finish<=start || gateIn<=finish || gateOut!=gateIn ||
            d.I("Schema")!=1 || d.I("InputFrame")!=before || d.I("ReturnedFrame")!=frame ||
            game=="" || load=="" || obs.S("GameId")!=game || obs.S("LoadId")!=load ||
            obs.I("Turn")!=t || obs.I("EmpireIndex")!=e || obs.I("InputFrame")!=before || obs.I("ReturnedFrame")!=frame ||
            obs.List("ActionIds").ToArray() is not [var action] || action.Value()=="" || action.Value()!=order.S("ActionId"))return false;
        return order.S("ReceiptId")==tool.S("ReceiptId") && order.S("ToolCallId")==tool.S("ToolCallId") &&
            order.I("Turn")==t && order.I("EmpireIndex")==e && order.I("SubPhaseIndex")==1 && order.I("Round")==r &&
            order.S("Outcome")=="Applied" &&
            (move ? order.S("ActionType")=="reorder_construction" && order.S("OrderType")=="OrderMoveConstructionInConstructionQueue" :
                (order.S("ActionType"),order.S("OrderType")) is ("enqueue_construction","OrderEnqueueConstructible")
                or ("participate_shared_project","OrderParticipateToEmpireWideConstruction"));
    }

    private static string QueueWakeText(int turn,int seat,int frame,string edit)=>
        $"[Earlier queue result T{turn} E{seat} F{frame}]{edit}. Historical only. No action requested.";

    private static bool QueueWakeReceiver(J source,J receiver)=>
        QueueReceiptKey(source.S("ReceiptId")) && source.I("ProviderCallSequence")>0 &&
        receiver.I("CallSequence")>source.I("ProviderCallSequence") &&
        receiver.I("Turn")==source.I("Turn") && receiver.I("EmpireIndex")==source.I("EmpireIndex") &&
        receiver.S("PhaseKind")=="WakeUp" && receiver.I("SubPhaseIndex")>1 && receiver.I("Round")==1;

    private static string QueueWakeDelivery(J source,J receiver,J request,string expected)
    {
        string receipt=source.S("ReceiptId");
        if(!QueueWakeReceiver(source,receiver))return "WrongReceiver";
        if(!Valid(receiver))return "UnverifiedProvider";
        if(request.List("messages").Where(m=>m.S("role")=="user").ToArray() is not [var user])return "WrongRole";
        string content=user.S("content");
        var lines=content.Split('\n').Select(s=>s.TrimEnd('\r')).Where(s=>s!="").ToArray();
        if(receiver.S("PreviousQueueReceiptId")!=receipt || content.Contains(receipt,StringComparison.Ordinal) ||
            lines.Count(s=>s.StartsWith(QueueMarker,StringComparison.Ordinal))!=1)return "UnboundLine";
        // Queue precedes signed levels, then the battle exit. Neither companion
        // receives credit here. Their own handlers still require exact text and identity.
        var ids=receiver.List("PreviousAgreementReceiptIds").Select(x=>x.Value()).ToArray();
        string battle=receiver.S("PreviousRoundReceiptId");
        if(ids.Length>12 || ids.Any(x=>!QueueReceiptKey(x) || x.Same(receipt) || x.Same(battle) || content.Contains(x,StringComparison.Ordinal)) ||
            ids.Distinct(StringComparer.OrdinalIgnoreCase).Count()!=ids.Length ||
            battle!="" && (!QueueReceiptKey(battle) || battle.Same(receipt) || content.Contains(battle,StringComparison.Ordinal)) ||
            lines.Count(s=>s.StartsWith("[Earlier agreement result ",StringComparison.Ordinal))!=ids.Length ||
            lines.Count(s=>s.StartsWith("[Earlier battle result ",StringComparison.Ordinal))!=(battle!=""?1:0))return "BadCompanion";
        int pos=Array.IndexOf(lines,expected);
        if(pos<0 || lines.Length-pos!=1+ids.Length+(battle!=""?1:0))return "DifferentLine";
        foreach(string _ in ids)
            if(!lines[++pos].StartsWith("[Earlier agreement result ",StringComparison.Ordinal))return "BadCompanion";
        if(battle!="" && !lines[++pos].StartsWith("[Earlier battle result ",StringComparison.Ordinal))return "BadCompanion";
        return "Match";
    }

    void CheckQueueWakeReceipts(Func<J,J> authenticatedRequest)
    {
        var claims=calls.Where(c=>c.P("PreviousQueueReceiptId").Known()).ToArray();
        var handled=new HashSet<int>();
        void Add(QueueWakeRow row){
            queueWakeRows.Add(row);
            CheckValue("QueueWakeReceipt",row.Turn,row.Seat,1,row.Frame??-1,"city_queue","exact",
                row.Status=="Match"?"exact":"",row.Status is "WrongReceiver" or "WrongRole" or "BadCompanion" or
                    "DifferentLine" or "UnboundLine" ? "Mismatch" : row.Status);
        }
        foreach(var x in outcomes.Where(v=>v.Tool=="city_queue" && v.Returned=="LastBatch" &&
                    v.Action is "enqueue_construction" or "participate_shared_project" or "reorder_construction" && v.Ordinal==0)){
            int t=x.Turn,e=x.Seat,seq=x.Sequence;
            var batch=tools.Where(k=>k.I("ProviderCallSequence")==seq).ToArray();
            var selection=batch.Where(k=>k.S("ToolName")=="city_queue" && k.I("OrderRows")==1 &&
                k.At("Delivery.ReturnedFrame").D()==x.Frame).ToArray();
            if(selection is not [var tool])continue;
            string receipt=tool.S("ReceiptId");
            var src=calls.Single(k=>k.I("CallSequence")==seq);
            if(src.I("SubPhaseIndex")!=1 || !QueueReceiptKey(receipt))continue;
            var rows=orders.Where(a=>a.S("ReceiptId")==receipt).ToArray();
            bool bound=x.Acknowledged=="Match" && x.State=="Match" && x.NativePaired &&
                tools.Count(k=>k.S("ReceiptId").Same(receipt))==1 && rows is [var order] && SuccessfulOrder(order) &&
                byAction.TryGetValue((t,e,order.S("ActionId")),out var targets) && targets is [var target] && ReferenceEquals(target,x) &&
                QueueWakeScope(src,batch,tool,order,x.InputFrame,x.Frame,game,load,x.Action=="reorder_construction");
            string edit=bound?FinalEdits(tool,rows,x.Frame):"";
            bool moved=x.Action=="reorder_construction";
            if(moved)bound=bound && x.Receipt=="LastBatch" && transitProviders.Contains(seq) &&
                directTargets.Where(a=>ReferenceEquals(a.Order,x)).ToArray() is [var proof] &&
                ConfirmedTarget(proof) && proof.Evidence.Evidence=="ExactConstructionPermutation" &&
                MovedQueueOrigin(src,batch,tool,rows[0],x.InputFrame,x.Frame,game,load) && MovedQueueDetail(rows[0],edit);
            else bound=bound && edit.StartsWith(" cityId=",StringComparison.Ordinal) && edit.Contains(" queued=[",StringComparison.Ordinal);
            if(bound){
                var menu=authenticatedRequest(src).List("tools").Select(k=>k.At("function.name").Value()).ToHashSet(StringComparer.Ordinal);
                bound=batch.All(k=>menu.Contains(k.S("ToolName")));
            }
            var linked=claims.Where(k=>k.S("PreviousQueueReceiptId").Same(receipt)).ToArray();
            foreach(var c in linked)handled.Add(c.I("CallSequence"));
            var next=linked.Length==1?linked[0]:default;
            string status;
            if(!bound)status="UnboundSource";
            else if(linked.Length>1)status="Ambiguous";
            else if(!next.Known())status=calls.Any(c=>c.I("CallSequence")>seq && c.I("Turn")==t &&
                c.I("EmpireIndex")==e && c.I("SubPhaseIndex")>1 && Valid(c))?"NotReported":live?"Pending":"TerminalHorizon";
            else if(!QueueWakeReceiver(tool,next))status="WrongReceiver";
            else if(calls.Count(k=>k.I("Turn")==t && k.I("EmpireIndex")==e &&
                    k.I("SubPhaseIndex")==next.I("SubPhaseIndex") && k.I("Round")==1)!=1)status="Ambiguous";
            else if(!Valid(next))status="UnverifiedProvider";
            else if(moved){
                int dest=next.I("CallSequence");
                status=transitProviders.Contains(dest) &&
                    !calls.Any(c=>c.I("EmpireIndex")==e && c.I("CallSequence")>seq && c.I("CallSequence")<dest) &&
                    MovedQueueDestination(batch,next,tools.Where(v=>v.I("ProviderCallSequence")==dest).ToArray(),
                        authenticatedRequest(next),QueueWakeText(t,e,x.Frame,edit)) ? "Match":"UnboundLine";
            }
            else status=QueueWakeDelivery(tool,next,authenticatedRequest(next),QueueWakeText(t,e,x.Frame,edit));
            Add(new(t,e,seq,x.Frame,next.Known()?next.I("CallSequence"):null,next.Known()?next.I("SubPhaseIndex"):null,
                bound,linked.Length>0,status));
        }
        foreach(var c in claims.Where(k=>!handled.Contains(k.I("CallSequence"))))
            Add(new(c.I("Turn"),c.I("EmpireIndex"),null,null,c.I("CallSequence"),c.I("SubPhaseIndex"),false,true,"OrphanClaim"));
    }
}
