using System.Text.Json;
using J=System.Text.Json.JsonElement;
using K=System.Text.Json.JsonValueKind;
using static Source;

internal sealed partial class Trial
{
    // This is a comparison of two historical text representations. Never give the
    // reconstructed string to a receipt parser, a view reader or an order verifier.
    sealed record SupersededPage(int Slot,string Tool,bool Succeeded,int InputFrame,long InputObservation,
        int OriginalChars,int PresentedChars,bool RendererCrlf,string WholeFeedbackBody);
    sealed record SupersededBatch(int Turn,int Seat,int Round,int Sent,int Received,int Tools,
        int FirstFrame,long FirstObservation,int FinalFrame,long FinalObservation,SupersededPage[] Pages);
    readonly List<SupersededBatch> supersededCandidates=[];

    // CompareMessages measures the receiver only on the next iteration. Defer
    // both provider checks until all calls have been checked, retaining no text.
    SupersededBatch[] SupersededRows()
    {
        // The adjacent records may contradict the marked decision. They
        // cannot supply a missing marker or change its frame or observation.
        bool Bound(SupersededBatch b,int seq) =>
            calls.Where(c=>c.I("CallSequence")==seq).ToArray() is [var call] &&
            DecisionRequest(call,seq,b.Turn,b.Seat) &&
            DecisionPoint(call.P("DecisionView")) is {} point &&
            DecisionUtc(call,"TimestampUtc") is {} done &&
            DecisionOrder(call,seq,b.Turn,b.Seat,point,done);
        return supersededCandidates.Where(b=>
            supersededCandidates.Count(x=>x.Sent==b.Sent || x.Received==b.Received)==1 &&
            Bound(b,b.Sent) && Bound(b,b.Received)).OrderBy(b=>b.Sent).ToArray();
    }

    object SupersededReport()
    {
        var rows=SupersededRows();
        var pages=rows.SelectMany(r=>r.Pages).ToArray();
        return WithInterposedCards(new{DiagnosticOnly=true,FullBodyCredit=0,DeliveryCredit=0,CurrentPanelCredit=0,ExecutionCredit=0,ScoreCredit=0,
            Scope="Previous text reconstructed from an exact historical heading and signed body. "+
                "No current observation, full original delivery, action or result is inferred. Original checks stand.",
            Reconstructed=pages.Length,OriginalMismatch=pages.Count(p=>p.WholeFeedbackBody=="Mismatch"),
            OriginalRetiredView=pages.Count(p=>p.WholeFeedbackBody=="RetiredView"),
            RendererCrlf=pages.Count(p=>p.RendererCrlf),Rows=rows},rows);
    }

    static bool SupersededDecision(J call,int t,int e,int r,out RetiredStamp point)
    {
        point=default;
        var dv=call.P("DecisionView");
        if(!Valid(call) || !DecisionKeys(call) || call.EnumerateObject().Count(DecisionName)!=1 ||
           call.I("Turn")!=t || call.I("EmpireIndex")!=e || call.I("Round")!=r ||
           call.I("CallIndexWithinTurn")!=r || call.I("SubPhaseIndex")!=1 || call.I("SubPhase")!=1 ||
           call.S("PhaseKind")!="Interactive" || call.I("Attempts")!=1 ||
           dv.I("Turn")!=t || dv.I("Seat")!=e || DecisionPoint(dv) is not {} read ||
           !SupersededBeforeRequest(read.Time,call))return false;
        point=read;
        return true;
    }

    // TotalElapsedMs is rounded to hundredths. This is an upper bound on
    // eligibility, not an assertion of the exact provider dispatch time.
    static bool SupersededBeforeRequest(DateTimeOffset at,J call)=>
        DecisionUtc(call,"TimestampUtc") is {} end && call.P("TotalElapsedMs").D() is decimal ms &&
        ms>0 && (end-at).Ticks/10000m-0.005m>=ms;

    static SupersededPage? RebuildSuperseded(J tool,string wire,int slot,RetiredStamp old,int current,string status)
    {
        var proof=tool.P("Delivery");
        string name=tool.S("ToolName");
        bool panel=name=="view_panel",ok=tool.B("Succeeded");
        int t=tool.I("Turn"),e=tool.I("EmpireIndex");
        if(status is not ("Mismatch" or "RetiredView") || current<=old.Frame ||
           !panel && name!="battle_preview" || tool.P("Succeeded").ValueKind is not (K.True or K.False) ||
           tool.S("ErrorCode")!=(ok?"":"BattlePreviewUnavailable") || panel && !ok ||
           tool.I("OrderRows")!=0 || tool.I("VerifiedActions")!=0 || tool.P("Observation").Known() ||
           tool.P("ReceiptId").Known() || tool.P("PendingVerification").ValueKind!=K.False ||
           proof.P("OrderText").Known() || proof.P("MovementAlert").Known() || proof.P("ReadAlert").Known() ||
           wire.Length is <1 or >1000000 || VerifiedBody(proof,wire)!=null)return null;

        J args;
        try{args=Parse(tool.S("ArgumentsJson"));}
        catch(JsonException){return null;}
        if(!DecisionKeys(args) || !UniqueKeys(args) ||
           panel && !args.S("tab").Equals("military",StringComparison.OrdinalIgnoreCase))return null;
        bool crlf=wire.EndsWith("\r\n",StringComparison.Ordinal);
        if(crlf && !panel)return null;
        string shown=crlf?wire[..^2]:wire;
        string label=$"[Player view T{t} E{e} F{old.Frame}]\n";
        // The host hashes TrimEnd(). Only one optional final CRLF on a military
        // panel is outside the signed body. Interior line endings stay literal.
        if(shown!=shown.TrimEnd() ||
           !ReverseOldPanel(proof,shown,t,e,tool.I("Round")+1,current,out string original) ||
           !original.StartsWith(label,StringComparison.Ordinal) || original!=original.TrimEnd() ||
           !original.AsSpan(label.Length).SequenceEqual(shown.AsSpan(shown.IndexOf('\n')+1)) ||
           string.IsNullOrWhiteSpace(original[label.Length..]) ||
           FirstAlertLine(original[label.Length..])!=tool.S("StateDiffSummary") ||
           PanelAnswer(tool,original,out var answer)!=(proof.P("PanelAlert").Known()?"Separated":"AsRecorded") ||
           !answer.StartsWith(label,StringComparison.Ordinal))return null;
        string core=answer[label.Length..];
        if(ok?core.StartsWith("ERROR [",StringComparison.Ordinal):
            !core.StartsWith("ERROR [BattlePreviewUnavailable]: ",StringComparison.Ordinal))return null;
        return new(slot,name,ok,old.Frame,old.Observation,original.Length,wire.Length,crlf,status);
    }

    // A non-final panel has no clock suffix. The final tool binds the shared
    // clock. These two optional reminders are syntax checks only. Do not use
    // either one as independent evidence of negotiations or permission.
    static bool SupersededFooter(string tail,int t,int e,int r,int limit,int frame,bool prior)
    {
        if(limit is <2 or >100 || r<2 || limit-r+1<=2)return false;
        string clock=$"\n\n[T{t} E{e} turn response {r}/{limit}] {limit-r+1} response(s) left including this one.";
        if(prior)clock+=$" Tactical instructions from frames before T{t} E{e} F{frame} have expired. Check current controls before acting.";
        if(tail==clock)return true;
        string prefix=clock+$" Your observed decisions at frame {frame}: ";
        if(limit-r+1<=3 || !tail.StartsWith(prefix,StringComparison.Ordinal))return false;
        string item=tail[prefix.Length..];
        for(int other=0;other<4;other++){
            if(other==e)continue;
            if(item==$"SurrenderDraft {other}:Draft:force.")return true;
            foreach(var kind in new[]{"Agreement","Treaty"})
                if(item==$"DiplomaticProposal {other}:{kind}:Proposed." ||
                   item==$"DiplomaticProposal {other}:{kind}:Countered.")return true;
        }
        return false;
    }

    // Called at the end of one CompareMessages batch while both hash-verified
    // requests are in scope. Require the original ordered checks, not a search
    // for a matching sentence or a result with a similar name in another turn.
    void NoteSuperseded(J source,J next,J sent,J received,J[] batch,HashSet<string> repeated,int offset)
    {
        if(live || preparation || batch.Length is <2 or >64 || offset<0 || offset>=checks.Count ||
           m.S("Status") is not ("Completed" or "Paused") || string.IsNullOrWhiteSpace(game) ||
           string.IsNullOrWhiteSpace(load) || !m.P("RedactedConfig").B("RequireManualBattles"))return;
        var receipt=checks.Skip(offset).Where(x=>x.Stage=="WholeFeedbackBody").ToArray();
        if(receipt.Length!=batch.Length ||
           !receipt.Any(x=>x.Status is ("Mismatch" or "RetiredView") && x.Key is ("view_panel" or "battle_preview")))return;
        NoteRetiredPanelWording(source,next,sent,received,batch,repeated,offset,receipt);
        int t=source.I("Turn"),e=source.I("EmpireIndex"),r=source.I("Round");
        int a=source.I("CallSequence"),b=next.I("CallSequence");
        int limit=m.P("RedactedConfig").I("PlayerRoundsPerTurn");
        if(t<=0 || e is <0 or >3 || r<1 || limit is <2 or >100 || r>=limit || a<=0 || b<=a ||
           !calls.Contains(source) || !calls.Contains(next) ||
           !tools.Where(x=>x.I("ProviderCallSequence")==a).SequenceEqual(batch) ||
           !SupersededDecision(source,t,e,r,out var before) || !SupersededDecision(next,t,e,r+1,out var final) ||
           source.S("ServedModel")!=next.S("ServedModel") || source.S("RequestSha256")==next.S("RequestSha256") ||
           calls.Any(x=>x.I("EmpireIndex")==e && x.I("CallSequence")>a && x.I("CallSequence")<b) ||
           !CivicPanelMenu(source,sent,out var menu) || !CivicPanelMenu(next,received,out var after) ||
           !menu.SetEquals(after) || !SameMapEchoBlock(received,batch) ||
           DecisionUtc(source,"TimestampUtc") is not {} done || final.Time<=done)return;

        foreach(string stage in new[]{"ChosenTool","ArgumentSchema","FeedbackInRequest"}){
            var rows=checks.Skip(offset).Where(x=>x.Stage==stage).ToArray();
            if(rows.Length!=batch.Length || rows.Where((x,i)=>x.Turn!=t || x.Seat!=e ||
                x.Round!=r || x.Key!=batch[i].S("ToolName") || x.Status!="Match").Any())return;
        }
        var digest=source.List("ReturnedToolDigests").Select(x=>x.Value()).ToArray();
        if(!OneToOne(batch,digest))return;
        var msg=received.List("messages").ToArray();
        int pos=msg.Length-batch.Length;
        if(pos<3 || msg[pos-1].S("role")!="assistant" ||
           CivicPanelClock(batch[0].P("Delivery"),"Input") is not {} first ||
           first.Time<=done || !DecisionOrdered(before,first) || first.Frame>=final.Frame ||
           !PreservedControlLabels(sent,msg[..(pos-1)],t,e,first.Frame,out bool prior))return;
        var echoes=msg[pos-1].List("tool_calls").ToArray();
        if(echoes.Length!=batch.Length)return;
        if(prior && batch.Length==4)NoteInterposedCards(source,next,sent,received,batch,echoes,msg,repeated,receipt,offset,first,final,limit);
        var pages=new List<SupersededPage>();
        var prev=first;
        var lastLogged=done;
        for(int i=0;i<batch.Length;i++){
            var tool=batch[i];var proof=tool.P("Delivery");var wire=msg[pos+i];
            string name=tool.S("ToolName"),id=tool.S("ToolCallId"),body=wire.S("content");
            var check=receipt[i];
            if(!UniqueKeys(tool) || !DecisionKeys(tool) || !DecisionKeys(proof) ||
               !Binds(tool,t,e,r,digest,menu) || repeated.Contains(id) ||
               tool.I("ProviderCallSequence")!=a || tool.P("IsEndTurnGate").ValueKind!=K.False ||
               tool.P("SubPhaseIndex").ValueKind!=K.Undefined && tool.I("SubPhaseIndex")!=1 ||
               tool.P("PhaseKind").ValueKind!=K.Undefined && tool.S("PhaseKind")!="Interactive" ||
               digest[i]!=ToolDigest(id,name,tool.S("ArgumentsJson")) || !TypedEcho(echoes[i],tool) ||
               echoes[i].I("index")!=i || wire.S("role")!="tool" || wire.S("tool_call_id")!=id ||
               wire.P("name").Known() && wire.S("name")!=name ||
               msg.Count(x=>x.S("role")=="tool" && x.S("tool_call_id")==id)!=1 ||
               proof.I("Schema")!=1 || proof.I("BodyChars")<=0 || !UpperDigest(proof.S("BodySha256")) ||
               DecisionUtc(proof,"InputCapturedAtUtc")==null || DecisionUtc(proof,"ReturnedCapturedAtUtc")==null ||
               CivicPanelClock(proof,"Input") is not {} input || CivicPanelClock(proof,"Returned") is not {} output ||
               !DecisionOrdered(prev,input) || !DecisionOrdered(input,output) ||
               DecisionUtc(tool,"TimestampUtc") is not {} written || written<lastLogged || written<output.Time ||
               check.Turn!=t || check.Seat!=e || check.Round!=r || check.Key!=name || check.Frame!=output.Frame ||
               check.Expected!="complete" || check.Seen!=(check.Status=="Match"?"complete":"altered"))return;
            bool end=i==batch.Length-1;
            if(check.Status=="Match"){
                if(VerifiedBody(proof,body) is not {} signed || signed!=signed.TrimEnd())return;
                string tail=body[signed.Length..];
                if(end ? !SupersededFooter(tail,t,e,r+1,limit,final.Frame,prior) :
                    tail!="" && tail!="\r\n")return;
            }else{
                if(end || input!=output || RebuildSuperseded(tool,body,i+1,input,final.Frame,check.Status) is not {} page)return;
                pages.Add(page);
            }
            lastLogged=written;
            prev=output;
        }
        // The receiver's first tool may already have refreshed to a later frame.
        // Bind to the decision observation, never the next tool or a later page.
        if(prev!=final || pages.Count==0 || !SupersededBeforeRequest(lastLogged,next))return;
        supersededCandidates.Add(new(t,e,r,a,b,batch.Length,first.Frame,first.Observation,
            final.Frame,final.Observation,pages.ToArray()));
    }
}
