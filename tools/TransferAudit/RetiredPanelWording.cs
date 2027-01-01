using J=System.Text.Json.JsonElement;
using K=System.Text.Json.JsonValueKind;
using static Source;

internal sealed partial class Trial
{
    // A comparison of text only. No restored string leaves this classifier or
    // becomes a panel answer, a receipt, an execution result or a current view.
    sealed record WordingPage(int Slot,int Frame,long Observation,int OriginalChars,int PresentedChars,
        int WaitChanges,int AvailabilityChanges,int RoundChanges,string WholeFeedbackBody);
    sealed record WordingBatch(int Turn,int Seat,int Phase,int Round,int Sent,int Received,int Tools,
        int DecisionFrame,long DecisionObservation,int HostChars,WordingPage[] Pages)
    {
        [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
        public int? PenultimateNoticeResponse {get;init;}
    }
    readonly List<WordingBatch> wordingBatches=[];

    object RetiredPanelWordingReport()
    {
        // The receiver's provider check runs after the source batch. Both have
        // to be complete before a row can leave the private comparison list.
        bool Proven(WordingBatch row,int seq)=>
            calls.Where(c=>c.I("CallSequence")==seq).ToArray() is [var c] &&
            DecisionRequest(c,seq,row.Turn,row.Seat) && DecisionPoint(c.P("DecisionView")) is {} stamp &&
            DecisionUtc(c,"TimestampUtc") is {} done && DecisionOrder(c,seq,row.Turn,row.Seat,stamp,done);
        var rows=wordingBatches.Where(row=>wordingBatches.Count(x=>x.Sent==row.Sent || x.Received==row.Received)==1 &&
            Proven(row,row.Sent) && Proven(row,row.Received)).OrderBy(row=>row.Sent).ToArray();
        var pages=rows.SelectMany(x=>x.Pages).ToArray();
        return new{DiagnosticOnly=true,FullBodyCredit=0,DeliveryCredit=0,CurrentPanelCredit=0,ExecutionCredit=0,
            TargetCredit=0,FeedbackCredit=0,ScoreCredit=0,OriginalBodyReceived=false,VerifiedHostAdvice=false,
            Scope="Historical military text only. Each page has one renderer CRLF. The original digest and forward text match. "+
                "The final tool anchors the decision clock. Its host advice is outside the panel proof. "+
                "Other reports can cover the same slots. Do not sum them or replace original checks.",
            Reconstructed=pages.Length,WithPhraseChanges=pages.Count(x=>x.WaitChanges+x.AvailabilityChanges+x.RoundChanges>0),
            OriginalMismatch=pages.Count(x=>x.WholeFeedbackBody=="Mismatch"),
            OriginalRetiredView=pages.Count(x=>x.WholeFeedbackBody=="RetiredView"),Rows=rows};
    }

    static bool MixedWordingHeader(string body)=>
        body.Contains("[Player view",StringComparison.OrdinalIgnoreCase) ||
        body.Contains("[Panel input",StringComparison.OrdinalIgnoreCase) ||
        body.Contains("[Superseded",StringComparison.OrdinalIgnoreCase);

    static WordingPage? ReversibleWording(J tool,string wire,int slot,RetiredStamp start,int current,string state)
    {
        int turn=tool.I("Turn"),seat=tool.I("EmpireIndex"),round=tool.I("Round");
        var d=tool.P("Delivery");
        if(state is not ("Mismatch" or "RetiredView") || tool.S("ToolName")!="view_panel" ||
           tool.S("TargetKey")!="military" || !WakeMoveArgs(tool,2,out var args) ||
           args.S("tab")!="military" || args.S("targetId").Split(':') is not ["battle",var number,..] || !PositiveId(number) ||
           args.S("targetId").Split(':').Any(s=>s.Length==0 || s.Any(c=>!char.IsAsciiLetterOrDigit(c) && c!='_')) ||
           d.P("PanelAlert").Known() ||
           d.P("OrderText").Known() || d.P("ReadAlert").Known() || d.P("MovementAlert").Known() ||
           wire.Length is <3 or >1000000 || !wire.EndsWith("\r\n",StringComparison.Ordinal) ||
           char.IsWhiteSpace(wire[^3]) || VerifiedBody(d,wire)!=null)return null;
        const string pageTag="[Panel page 1/1]\n";
        string shown=wire[..^2],label=$"[Player view T{turn} E{seat} F{start.Frame}]\n";
        // This existing inverse verifies exact UTF-16 length, SHA-256 of UTF-8,
        // the original and replacement headers and the complete forward rewrite.
        if(!ReverseOldPanel(d,shown,turn,seat,round+1,current,out var old) ||
           !old.StartsWith(label,StringComparison.Ordinal) || old!=old.TrimEnd() ||
           FirstAlertLine(old[label.Length..])!=tool.S("StateDiffSummary") ||
           PanelAnswer(tool,old,out var panel)!="AsRecorded" ||
           !panel.StartsWith(label+pageTag,StringComparison.Ordinal) ||
           panel.LastIndexOf("[Panel page",StringComparison.OrdinalIgnoreCase)!=label.Length)return null;
        string body=shown[(shown.IndexOf('\n')+1)..];
        if(MixedWordingHeader(body) || body.Contains('\0') || string.IsNullOrWhiteSpace(panel[(label.Length+pageTag.Length)..]))return null;
        int N(string text)=>body.Split(text,StringSplitOptions.None).Length-1;
        return new(slot,start.Frame,start.Observation,old.Length,wire.Length,N("[Previous phase]"),
            N("Previous battle command status ("),N("Previous round control was"),state);
    }

    static bool WordingClock(string tail,string palette,int t,int e,int phase,int response,int limit,int frame,bool prior)
    {
        if(tail.Length>16384 || !tail.StartsWith(palette,StringComparison.Ordinal) || MixedWordingHeader(tail) ||
           tail.Contains('\0') || tail.Contains("[PassiveBattleWaitEnded",StringComparison.OrdinalIgnoreCase) ||
           tail.Split(" response(s) left including this one.",StringSplitOptions.None).Length!=2)return false;
        string channel=phase==1?"turn":"reply";
        bool AtLimit(int n)
        {
            if(n<response)return false;
            string expected=palette+$"\n\n[T{t} E{e} {channel} response {response}/{n}] {n-response+1} response(s) left including this one.";
            if(prior)expected+=$" Tactical instructions from frames before T{t} E{e} F{frame} have expired. Check current controls before acting.";
            if(!tail.StartsWith(expected,StringComparison.Ordinal))return false;
            string rest=tail[expected.Length..];
            // The signed request can contain extra host advice after the clock.
            // Bound its location, but never parse advice as a panel or award it credit.
            return !rest.Contains("[Dynamic Palette Update",StringComparison.OrdinalIgnoreCase) &&
                !rest.Contains("Tactical instructions from frames before",StringComparison.OrdinalIgnoreCase) &&
                !rest.Contains("turn response ",StringComparison.OrdinalIgnoreCase) &&
                !rest.Contains("reply response ",StringComparison.OrdinalIgnoreCase) &&
                (rest.Length==0 || rest.StartsWith($" Your observed decisions at frame {frame}: ",StringComparison.Ordinal) &&
                    rest.Split("Your observed decisions at frame ",StringSplitOptions.None).Length==2);
        }
        // Regular wake-ups have a four-response cap, including mixed decision sessions.
        return AtLimit(limit) || phase>1 && limit!=4 && AtLimit(4);
    }

    bool WordingAnchor(J c,J tool,RetiredStamp input,RetiredStamp final,DateTimeOffset logged,int offset)
    {
        int t=c.I("Turn"),e=c.I("EmpireIndex"),p=c.I("SubPhaseIndex"),r=c.I("Round");
        var obs=tool.P("Observation");string key=tool.S("ReceiptId");
        // CompareActions already bound the action views and native sidecar.
        // Reuse that one batch only. A match in another batch cannot replace it.
        bool Pair(string stage,string expected)=>checks.Skip(offset).Where(x=>x.Stage==stage && x.Frame>=0).ToArray()
            is [var found] && found.Turn==t && found.Seat==e && found.Round==r && found.Key==expected &&
            found.Status=="Match" && found.Frame==final.Frame;
        return tool.S("ToolName")!="view_panel" && tool.I("VerifiedActions")==1 && tool.I("OrderRows")==1 && QueueReceiptKey(key) &&
            input.Frame<final.Frame && DecisionOrdered(input,final) &&
            DecisionKeys(obs) && obs.S("GameId")==game && obs.S("LoadId")==load &&
            obs.I("EmpireIndex")==e && obs.I("Turn")==t && obs.I("InputFrame")==input.Frame && obs.I("ReturnedFrame")==final.Frame &&
            obs.List("ActionIds").ToArray() is [var action] && action.ValueKind==K.String && !string.IsNullOrWhiteSpace(action.Value()) &&
            tools.Count(x=>x.S("ReceiptId").Same(key))==1 && orders.Count(x=>x.S("ReceiptId").Same(key))==1 &&
            orders.Where(x=>x.I("Turn")==t && x.I("EmpireIndex")==e && x.I("SubPhaseIndex")==p && x.I("Round")==r).ToArray() is [var row] &&
            AttemptIds(row,tool,p,0,1) && row.S("PhaseKind")==c.S("PhaseKind") && row.I("SubPhase")==(p-1L)*20+r &&
            row.S("ActionId")==action.Value() && row.S("Outcome")=="Applied" && SuccessfulOrder(row) &&
            DecisionUtc(row,"TimestampUtc") is {} posted && posted>=final.Time && posted<=logged &&
            Pair("ActionFrames",row.S("ActionType")) && Pair("ExecutionPair",row.S("ActionType")) &&
            Pair("OrderReceipt",row.S("ActionType")+".Execution");
    }

    // Called from the existing comparison of a closed batch. It only retains
    // clock values, counts and the original WholeFeedbackBody classification.
    void NoteRetiredPanelWording(J source,J next,J sent,J received,J[] batch,HashSet<string> repeated,int offset,Check[] receipt)
    {
        if(receipt[^1].Status!="Match" || batch.Take(batch.Length-1).Any(x=>x.S("ToolName")!="view_panel") ||
           !receipt.Any(x=>x.Key=="view_panel" && x.Status is ("Mismatch" or "RetiredView")))return;
        int t=source.I("Turn"),e=source.I("EmpireIndex"),p=source.I("SubPhaseIndex"),r=source.I("Round");
        int a=source.I("CallSequence"),b=next.I("CallSequence");
        int limit=m.P("RedactedConfig").I(p==1?"PlayerRoundsPerTurn":"TacticalWakeUpRounds");
        bool Scope(J c,J doc,int local,out RetiredStamp stamp)
        {
            stamp=default;
            var tag=c.P("DecisionView");
            if(!Valid(c) || !DecisionKeys(c) || c.EnumerateObject().Count(DecisionName)!=1 ||
               c.I("Turn")!=t || c.I("EmpireIndex")!=e || c.I("Round")!=local ||
               c.I("SubPhaseIndex")!=p || c.I("SubPhase")!=p || c.S("PhaseKind")!=(p==1?"Interactive":"WakeUp") ||
               c.I("Attempts")!=1 || !c.B("ParallelToolCallsWireSent") || !doc.B("parallel_tool_calls") ||
               tag.I("Turn")!=t || tag.I("Seat")!=e || DecisionPoint(tag) is not {} point ||
               !SupersededBeforeRequest(point.Time,c) || !Digest(doc.GetRawText()).Same(c.S("RequestSha256")))return false;
            stamp=point;return true;
        }
        if(t<1 || e is <0 or >3 || p<1 || r<1 || limit<2 || limit>(p==1?100:40) || r>=limit || a<=0 || b<=a ||
           source.S("ServedModel")!=next.S("ServedModel") || source.S("RequestSha256").Same(next.S("RequestSha256")) ||
           !calls.Contains(source) || !calls.Contains(next) || calls.Any(x=>x.I("EmpireIndex")==e &&
               x.I("CallSequence")>a && x.I("CallSequence")<b) ||
           !tools.Where(x=>x.I("ProviderCallSequence")==a).SequenceEqual(batch) ||
           !CivicPanelMenu(source,sent,out var menu) || !CivicPanelMenu(next,received,out var fresh) ||
           !SameMapEchoBlock(received,batch) || !Scope(source,sent,r,out var before) || !Scope(next,received,r+1,out var final) ||
           DecisionUtc(source,"TimestampUtc") is not {} done || final.Time<=done ||
           RetirementPalette(source,next,menu,fresh) is not {} palette)return;
        var hashes=source.List("ReturnedToolDigests").Select(x=>x.Value()).ToArray();
        var msg=received.List("messages").ToArray();
        int pos=msg.Length-batch.Length;
        if(pos<3 || msg[pos-1].S("role")!="assistant")return;
        var echo=msg[pos-1].List("tool_calls").ToArray();
        if(echo.Length!=batch.Length ||
           !OneToOne(batch,hashes) || CivicPanelClock(batch[0].P("Delivery"),"Input") is not {} open ||
           open.Time<=done || !DecisionOrdered(before,open) || open.Frame>=final.Frame ||
           !PreservedControlLabels(sent,msg[..(pos-1)],t,e,open.Frame,out bool prior))return;
        foreach(string stage in new[]{"ChosenTool","ArgumentSchema","FeedbackInRequest"}){
            var rows=checks.Skip(offset).Where(x=>x.Stage==stage).ToArray();
            if(rows.Length!=batch.Length || rows.Where((x,i)=>x.Turn!=t || x.Seat!=e || x.Round!=r ||
                x.Key!=batch[i].S("ToolName") || x.Status!="Match").Any())return;
        }
        var pages=new List<WordingPage>();
        var previous=open;var latest=done;
        // This branch explains only the penultimate ordinary response. Keep the
        // original mismatch and all scoring checks. The cap is the recorded
        // player limit, never a number parsed from the presented notice.
        bool penultimate=p==1 && r+2==limit;
        bool CapClock(string signed,string tail,RetiredStamp anchorInput)
        {
            if(!penultimate || limit<3 || batch.Length!=2 || batch[1].S("ToolName")!="move_army" ||
               receipt[0].Status!="Mismatch" || anchorInput!=open || palette!="" || !menu.Contains("end_turn") ||
               !DecisionKeys(m) || !DecisionKeys(m.P("RedactedConfig")) || !UniqueKeys(sent) || !UniqueKeys(received) ||
               !SupersededDecision(source,t,e,r,out _) || !SupersededDecision(next,t,e,r+1,out _) ||
               msg[pos].S("content").Contains("[RoundCapNotice",StringComparison.OrdinalIgnoreCase) ||
               !signed.StartsWith("SUCCESS: ",StringComparison.Ordinal) || MixedWordingHeader(signed) ||
               signed.Contains("[RoundCapNotice",StringComparison.OrdinalIgnoreCase) ||
               signed.Contains(" response(s) left including this one.",StringComparison.Ordinal) ||
               orders.Where(x=>x.S("ReceiptId")==batch[1].S("ReceiptId")).ToArray() is not [var move] ||
               move.S("ActionType")!="move_army" || move.S("OrderType")!="OrderGoTo" ||
               move.S("ActionId")!=batch[1].S("ToolCallId"))return false;
            var history=sent.List("messages").ToArray();
            if(history.Length!=pos-1 || history[0].S("role")!="system" || history[1].S("role")!="user" ||
               history.Where((x,i)=>x.GetRawText()!=msg[i].GetRawText()).Any() ||
               history.Any(x=>x.S("content").Contains("[RoundCapNotice",StringComparison.OrdinalIgnoreCase)))return false;
            if(r==1 && history.Length!=2)return false;
            if(r>1){
                // A lookalike clock in earlier free text does not bind the budget.
                if(history.Length<4 || history[^1].S("role")!="tool" || history[^2].S("role")!="assistant" ||
                   history[^2].List("tool_calls").ToArray() is not [var priorEcho] ||
                   calls.Where(c=>c.I("Turn")==t && c.I("EmpireIndex")==e && c.I("Round")==r-1 &&
                       c.I("SubPhaseIndex")==1 && c.I("CallSequence")<a).ToArray() is not [var sender] ||
                   !DecisionRequest(sender,sender.I("CallSequence"),t,e) ||
                   tools.Where(k=>k.I("ProviderCallSequence")==sender.I("CallSequence")).ToArray() is not [var priorTool] ||
                   !TypedEcho(priorEcho,priorTool) || history[^1].S("tool_call_id")!=priorTool.S("ToolCallId") ||
                   history[^1].P("name").Known() && history[^1].S("name")!=priorTool.S("ToolName") ||
                   CivicPanelClock(priorTool.P("Delivery"),"Returned")!=before)return false;
                string last=history[^1].S("content");
                if(VerifiedBody(priorTool.P("Delivery"),last) is not {} original ||
                   last!=original+$"\n\n[T{t} E{e} turn response {r}/{limit}] 3 response(s) left including this one.")return false;
            }
            string expected=$"\n\n[T{t} E{e} turn response {r+1}/{limit}] 2 response(s) left including this one.";
            if(prior)expected+=$" Tactical instructions from frames before T{t} E{e} F{final.Frame} have expired. Check current controls before acting.";
            return tail==expected+" Your private notes do not close decisions or submit end_turn."+
                $"\n\n[RoundCapNotice:{r+1}/{limit}]\nTURN INPUT NOTICE. 2 tool-calling rounds remain in this turn."+
                " Review optional actions and their receipts now. Leave the final call for `end_turn(summary=...)` or a required decision."+
                " The host will hold unresolved input and cannot choose for you.";
        }
        int host=0;
        for(int i=0;i<batch.Length;i++){
            var x=batch[i];var proof=x.P("Delivery");var item=msg[pos+i];var check=receipt[i];
            string id=x.S("ToolCallId"),name=x.S("ToolName"),wire=item.S("content");
            if(!DecisionKeys(x) || !UniqueKeys(x) || !DecisionKeys(proof) || !Binds(x,t,e,r,hashes,menu) ||
               hashes[i]!=ToolDigest(id,name,x.S("ArgumentsJson")) || repeated.Contains(id) ||
               sent.List("messages").Any(y=>y.S("tool_call_id")==id || y.List("tool_calls").Any(z=>z.S("id")==id)) ||
               x.I("ProviderCallSequence")!=a || !x.B("Succeeded") || x.S("ErrorCode")!="" ||
               x.P("IsEndTurnGate").ValueKind!=K.False || x.P("PendingVerification").ValueKind!=K.False ||
               x.P("PhaseKind").ValueKind!=K.Undefined && x.S("PhaseKind")!=source.S("PhaseKind") ||
               x.P("SubPhaseIndex").ValueKind!=K.Undefined && x.I("SubPhaseIndex")!=p ||
               echo[i].I("index")!=i || echo[i].S("type")!="function" || !TypedEcho(echo[i],x) ||
               item.S("role")!="tool" || item.S("tool_call_id")!=id || item.P("name").Known() && item.S("name")!=name ||
               msg.Count(k=>k.S("role")=="tool" && k.S("tool_call_id")==id)!=1 ||
               proof.I("Schema")!=1 || proof.I("BodyChars")<=0 || !UpperDigest(proof.S("BodySha256")) ||
               DecisionUtc(proof,"InputCapturedAtUtc")==null || DecisionUtc(proof,"ReturnedCapturedAtUtc")==null ||
               CivicPanelClock(proof,"Input") is not {} start || CivicPanelClock(proof,"Returned") is not {} end ||
               !DecisionOrdered(previous,start) || !DecisionOrdered(start,end) ||
               DecisionUtc(x,"TimestampUtc") is not {} at || at<latest || at<end.Time ||
               check.Turn!=t || check.Seat!=e || check.Round!=r || check.Frame!=end.Frame || check.Key!=name ||
               check.Expected!="complete" || check.Seen!=(check.Status=="Match"?"complete":"altered"))return;
            if(i==batch.Length-1){
                if(end!=final || !WordingAnchor(source,x,start,end,at,offset) || VerifiedBody(proof,wire) is not {} signed ||
                   signed!=signed.TrimEnd())return;
                string tail=wire[signed.Length..];
                if(penultimate ? !CapClock(signed,tail,start) : !WordingClock(tail,palette,t,e,p,r+1,limit,final.Frame,prior))return;
                host=wire.Length-signed.Length;
            }else{
                if(start!=end || x.I("VerifiedActions")!=0 || x.I("OrderRows")!=0 ||
                   x.P("ReceiptId").Known() || x.P("Observation").Known())return;
                if(check.Status=="Match"){
                    if(VerifiedBody(proof,wire) is not {} signed || signed!=signed.TrimEnd() ||
                       wire[signed.Length..] is not ("" or "\r\n") || wire.Contains("[Superseded",StringComparison.OrdinalIgnoreCase) ||
                       wire.Contains("[Player view",StringComparison.OrdinalIgnoreCase))return;
                }else if(ReversibleWording(x,wire,i+1,start,final.Frame,check.Status) is {} page)pages.Add(page);
                else return;
            }
            previous=end;latest=at;
        }
        if(!SupersededBeforeRequest(latest,next) || !pages.Any(x=>x.WaitChanges+x.AvailabilityChanges+x.RoundChanges>0))return;
        wordingBatches.Add(new(t,e,p,r,a,b,batch.Length,final.Frame,final.Observation,host,pages.ToArray())
            { PenultimateNoticeResponse=penultimate?r+1:null });
    }
}
