using J=System.Text.Json.JsonElement;
using K=System.Text.Json.JsonValueKind;
using static Source;

internal sealed partial class Trial
{
    // This separate report describes a historical display change. It is never
    // consulted by CheckExpiredView, CompareActions, receipt or score code.
    sealed record WakeMoveHistory(int Turn,int Seat,int Phase,int Round,int Sent,int Received,
        int DecisionFrame,long DecisionObservation,int PanelFrame,long PanelObservation,
        int RetiredFrame,long RetiredObservation,int ResumedFrame,long ResumedObservation,
        int OriginalChars,int PresentedChars,int CommandChars,int FooterChars,bool SameSelectedUnit)
    {
        public string WholeFeedbackBody=>"Mismatch";
        public string ReceivedForm=>"Superseded";
        public bool HeaderOnlyReversible=>true;
        public bool OriginalBodyReceived=>false;
    }
    readonly List<WakeMoveHistory> wakeMoveHistory=[];

    object WakeMoveHistoryReport()
    {
        // CompareProvider has not yet evaluated the receiver when the two
        // messages are in scope. Require both finalized providers here.
        bool Bound(WakeMoveHistory row,int seq)=>
            calls.Where(x=>x.I("CallSequence")==seq).ToArray() is [var c] &&
            DecisionRequest(c,seq,row.Turn,row.Seat) && DecisionPoint(c.P("DecisionView")) is {} point &&
            DecisionUtc(c,"TimestampUtc") is {} done && DecisionOrder(c,seq,row.Turn,row.Seat,point,done);
        var rows=wakeMoveHistory.Where(row=>
            wakeMoveHistory.Count(x=>x.Sent==row.Sent || x.Received==row.Received)==1 &&
            Bound(row,row.Sent) && Bound(row,row.Received)).OrderBy(x=>x.Sent).ToArray();
        return new{DiagnosticOnly=true,FullBodyCredit=0,DeliveryCredit=0,CurrentPanelCredit=0,
            ExecutionCredit=0,FeedbackCredit=0,TargetCredit=0,ScoreCredit=0,
            Scope="A signed movement page can be reconstructed from a retired heading. The adjacent move may select another unit. "+
                "No original-body delivery, legal move, outcome or current visibility is inferred. Original checks stand.",
            Reconstructed=rows.Length,Rows=rows};
    }

    bool WakeMoveGroup(J call,J request,J[] group,int t,int e,int p,int r,HashSet<string> repeated,
        out RetiredStamp decision,out DateTimeOffset done)
    {
        decision=default;done=default;
        int seq=call.I("CallSequence");
        var mark=call.P("DecisionView");
        if(!Valid(call) || !DecisionKeys(call) || call.EnumerateObject().Count(DecisionName)!=1 ||
           !calls.Contains(call) || seq<1 || call.I("Turn")!=t || call.I("EmpireIndex")!=e || call.I("Round")!=r ||
           call.S("PhaseKind")!="WakeUp" || call.I("SubPhaseIndex")!=p || call.I("SubPhase")!=p ||
           call.I("Attempts")!=1 || call.I("CommandCount")!=1 || mark.I("Turn")!=t || mark.I("Seat")!=e ||
           DecisionPoint(mark) is not {} at || !SupersededBeforeRequest(at.Time,call) ||
           DecisionUtc(call,"TimestampUtc") is not {} time || !CivicPanelMenu(call,request,out var names) ||
           !names.Contains("view_panel") || !names.Contains("battle_command") ||
           !tools.Where(x=>x.I("ProviderCallSequence")==seq).SequenceEqual(group))return false;
        var hashes=call.List("ReturnedToolDigests").Select(x=>x.Value()).ToArray();
        if(!OneToOne(group,hashes))return false;
        for(int i=0;i<group.Length;i++){
            var k=group[i];var d=k.P("Delivery");string id=k.S("ToolCallId");
            if(!UniqueKeys(k) || !DecisionKeys(k) || !DecisionKeys(d) || repeated.Contains(id) ||
               !Binds(k,t,e,r,hashes,names) || hashes[i]!=ToolDigest(id,k.S("ToolName"),k.S("ArgumentsJson")) ||
               k.P("SubPhaseIndex").ValueKind!=K.Undefined && k.I("SubPhaseIndex")!=p ||
               k.P("PhaseKind").ValueKind!=K.Undefined && k.S("PhaseKind")!="WakeUp" ||
               k.P("PendingVerification").ValueKind!=K.False || k.P("IsEndTurnGate").ValueKind!=K.False ||
               !k.B("Succeeded") || k.S("ErrorCode")!="" || d.I("Schema")!=1 || !UpperDigest(d.S("BodySha256")) ||
               d.I("BodyChars")<=0 || d.P("PanelAlert").Known() || d.P("ReadAlert").Known() ||
               d.P("OrderText").Known() || d.P("MovementAlert").Known() ||
               DecisionUtc(d,"InputCapturedAtUtc")==null || DecisionUtc(d,"ReturnedCapturedAtUtc")==null ||
               CivicPanelClock(d,"Input") is not {} start || CivicPanelClock(d,"Returned") is not {} end ||
               !DecisionOrdered(start,end) || DecisionUtc(k,"TimestampUtc") is not {} posted || posted<end.Time)return false;
        }
        decision=at;done=time;return true;
    }

    bool WakeMoveOrder(J tool,int phase,WakeMoveSource source,out J action)
    {
        action=default;
        int t=tool.I("Turn"),e=tool.I("EmpireIndex"),r=tool.I("Round");
        string ticket=tool.S("ReceiptId"),id=tool.S("ToolCallId");
        var proof=tool.P("Delivery");var obs=tool.P("Observation");
        if(tool.S("ToolName")!="battle_command" || tool.I("OrderRows")!=1 || tool.I("VerifiedActions")!=1 ||
           !DecisionKeys(obs) || obs.I("Turn")!=t || obs.I("EmpireIndex")!=e || obs.S("GameId")!=game || obs.S("LoadId")!=load ||
           obs.I("InputFrame")!=proof.I("InputFrame") || obs.I("ReturnedFrame")!=proof.I("ReturnedFrame") ||
           obs.List("ActionIds").ToArray() is not [var single] || single.ValueKind!=K.String || single.Value()!=id ||
           !QueueReceiptKey(ticket) || tools.Count(x=>x.S("ReceiptId").Same(ticket))!=1 ||
           orders.Count(x=>x.S("ReceiptId").Same(ticket) || x.S("ActionId")==id || x.S("ToolCallId")==id)!=1 ||
           orders.Where(x=>x.I("Turn")==t && x.I("EmpireIndex")==e && x.I("SubPhaseIndex")==phase &&
              x.I("Round")==r).ToArray() is not [var order] || !AttemptIds(order,tool,phase,0,1) ||
           order.S("ActionId")!=id || order.S("ActionType")!="battle_tactical" || order.S("OrderType")!="OrderBattleMove" ||
           order.S("PhaseKind")!="WakeUp" || order.I("SubPhase")!=(phase-1L)*20+r ||
           !SuccessfulOrder(order) || order.S("Outcome")!="Applied" || !DecisionKeys(order) ||
           !evidenceBySeat.TryGetValue((t,e),out var cache) || cache[ticket].ToArray() is not [var sidecar] ||
           !AlignExecution(order,sidecar.row,0,1,out _) || !WakeMoveArgs(tool,5,out var args))return false;
        var p=order.P("Parameters");
        int x=args.I("x"),y=args.I("y");
        if(!WholeObject(p,9) || !DecisionKeys(p) || p.S("operation")!="move_unit" || p.S("phase")!="ContenderRound" ||
           p.S("target")!="open" || p.S("battleGuid")!=source.Battle || p.S("battleUnitGuid")!=args.S("battleUnitId") ||
           !PositiveId(args.S("battleUnitId")) || args.S("battleId")!=source.Battle || args.S("action")!="move_unit" ||
           x<0 || x>=source.Width || y<0 || y>=source.Height || p.S("tileIndex")!=(y*source.Width+x).ToString() ||
           !int.TryParse(p.S("from"),out int origin) || origin<0 || origin>=source.Width*source.Height ||
           p.S("from")!=origin.ToString() || p.S("from")==p.S("tileIndex") ||
           !int.TryParse(p.S("round"),out int round) || round<0 || p.S("round")!=round.ToString() ||
           !int.TryParse(p.S("battleTurn"),out int turn) || turn<0 || p.S("battleTurn")!=turn.ToString() ||
           CivicPanelClock(proof,"Input") is not {} a || CivicPanelClock(proof,"Returned") is not {} b ||
           a.Frame>=b.Frame || !DecisionOrdered(a,b) ||
           DecisionUtc(order,"TimestampUtc") is not {} written || written<b.Time ||
           DecisionUtc(tool,"TimestampUtc") is not {} logged || logged<written)return false;
        action=order;return true;
    }

    void NoteWakeMoveHistory(J c,J next,J sent,J received,J[] group,J[] following,HashSet<string> repeated)
    {
        if(live || preparation || wakeMoveSources.Count==0 || group is not [var panel,var command] ||
           following is not [var subsequent] || panel.S("ToolName")!="view_panel" || panel.S("TargetKey")!="military" ||
           panel.P("ReceiptId").ValueKind!=K.Null || panel.P("Observation").ValueKind!=K.Null ||
           string.IsNullOrWhiteSpace(game) || string.IsNullOrWhiteSpace(load))return;
        int t=c.I("Turn"),e=c.I("EmpireIndex"),p=c.I("SubPhaseIndex"),r=c.I("Round");
        int a=c.I("CallSequence"),b=next.I("CallSequence"),limit=m.P("RedactedConfig").I("TacticalWakeUpRounds");
        if(t<1 || e is <0 or >3 || p<2 || a<=0 || b<=a || limit is <3 or >40 || r!=limit-2 ||
           wakeMoveSources.Where(x=>x.Sequence==a).ToArray() is not [var source] ||
           calls.Any(x=>x.I("EmpireIndex")==e && x.I("CallSequence")>a && x.I("CallSequence")<b) ||
           c.S("ServedModel")!=next.S("ServedModel") || c.S("RequestSha256")==next.S("RequestSha256") ||
           !WakeMoveGroup(c,sent,group,t,e,p,r,repeated,out var decision,out var sentAt) ||
           !WakeMoveGroup(next,received,following,t,e,p,r+1,repeated,out var final,out var receivedAt) ||
           !WakeMoveOrder(command,p,source,out var order) || !WakeMoveOrder(subsequent,p,source,out _) ||
           order.At("Parameters.battleUnitGuid").Value()!=source.MovedUnit ||
           !SameMapEchoBlock(received,group) || !WakeMoveArgs(panel,2,out var pick) ||
           pick.S("tab")!="military" || pick.S("targetId")!=$"battle:{source.Battle}:unit:{source.ReadUnit}:moves")return;

        var first=source.Input;var end=source.Returned;
        var d=panel.P("Delivery");var anchor=command.P("Delivery");
        if(!DecisionOrdered(decision,first) || first.Time<=sentAt || CivicPanelClock(d,"Input")!=first ||
           CivicPanelClock(d,"Returned")!=first || CivicPanelClock(anchor,"Input")!=first ||
           CivicPanelClock(anchor,"Returned")!=end || final!=end ||
           DecisionUtc(panel,"TimestampUtc") is not {} read || read>end.Time ||
           DecisionUtc(command,"TimestampUtc") is not {} logged || !SupersededBeforeRequest(logged,next) ||
           CivicPanelClock(subsequent.P("Delivery"),"Input") is not {} resumed ||
           resumed.Frame<=end.Frame || resumed.Time<=receivedAt || !DecisionOrdered(end,resumed))return;

        // Keep the old check slice exactly as issued, even if another phase has
        // the same turn and round. No later call can supply missing checks.
        int offset=checks.FindLastIndex(x=>x.Stage=="ToolBatch");
        if(offset<0)return;
        var slice=checks.Skip(offset).Where(x=>x.Turn==t && x.Seat==e && x.Round==r).ToArray();
        // WakeChecks uses only the input and retirement frames of its argument.
        // Never add the legacy page type to wakePages for this distinct renderer.
        var shape=new WakePage(t,e,p,r,a,b,"Moves",first.Frame,first.Observation,end.Frame,end.Observation,
            resumed.Frame,resumed.Observation,0,0,0,0);
        if(!WakeChecks(slice,shape) ||
           slice.Where(x=>x.Stage=="WholeFeedbackBody").ToArray() is not
              [{Key:"view_panel",Expected:"complete",Seen:"altered"},{Key:"battle_command",Expected:"complete",Seen:"complete"}] ||
           slice.Where(x=>x.Stage=="OrderBinding").ToArray() is not [{Key:"battle_command",Status:"Match"}] ||
           slice.Any(x=>x.Stage=="GameEffect" && x.Status!="Match") ||
           new[]{"Intent","OwnSide","Manual","PhaseBound","Target","MatchedUnit","Identity","From","Destination"}
               .Any(s=>slice.Count(x=>x.Stage=="GameEffect" && x.Key=="move_unit."+s && x.Frame==end.Frame)!=1))return;

        var msg=received.List("messages").ToArray();
        if(msg.Length<5 || msg[^3].S("role")!="assistant" || msg[^3].List("tool_calls").ToArray() is not {Length:2} echo ||
           !PreservedControlLabels(sent,msg[..^3],t,e,first.Frame,out bool expired))return;
        var ids=group.Concat(following).Select(x=>x.S("ToolCallId")).ToHashSet(StringComparer.Ordinal);
        if(ids.Count!=3 || sent.List("messages").Concat(msg[..^3]).Any(x=>ids.Contains(x.S("tool_call_id")) ||
            x.List("tool_calls").Any(y=>ids.Contains(y.S("id")))))return;
        for(int i=0;i<2;i++){
            var item=msg[msg.Length-2+i];string id=group[i].S("ToolCallId");
            if(!TypedEcho(echo[i],group[i]) || echo[i].I("index")!=i || echo[i].S("type")!="function" ||
               item.S("role")!="tool" || item.S("tool_call_id")!=id ||
               item.P("name").Known() && item.S("name")!=group[i].S("ToolName"))return;
        }
        string wire=msg[^2].S("content"),last=msg[^1].S("content"),vm=order.S("VerificationMessage");
        if(!WakeMovePageText(source,panel,wire) || string.IsNullOrWhiteSpace(vm) ||
           VerifiedBody(anchor,last) is not {} signed || signed!="SUCCESS: "+vm || signed!=signed.TrimEnd() ||
           !WakeMoveFooter(last[signed.Length..],source,t,e,r+1,limit,expired))return;
        wakeMoveHistory.Add(new(t,e,p,r,a,b,decision.Frame,decision.Observation,first.Frame,first.Observation,
            end.Frame,end.Observation,resumed.Frame,resumed.Observation,d.I("BodyChars"),wire.Length,
            signed.Length,last.Length-signed.Length,source.ReadUnit==source.MovedUnit));
    }
}
