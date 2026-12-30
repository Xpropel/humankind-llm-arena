using System.Text;
using System.Text.Json;
using J=System.Text.Json.JsonElement;
using K=System.Text.Json.JsonValueKind;
using static Source;

internal sealed partial class Trial
{
    // One finalized XS payload per logical call. Do not retain strings from the request.
    sealed record WireMeasure(string Binding,int? JsonUtf8Bytes=null,int? JsonChars=null,
        int? FirstUserChars=null,int? ContinuationChars=null);
    sealed record WireLegacy(int? PromptChars,int? ContinuationChars,int? ContinuationRawChars,
        int? CompactionTruncatedChars,bool? CompactionApplied,bool? WireCompactionApplied);
    sealed record WireSizeRow(int Sequence,int? Turn,int? Seat,int? Phase,int? Round,int? Index,int? Attempts,
        WireMeasure Final,WireLegacy Ledger,int? FirstUserMinusBase,int? ContinuationMinusLedger);
    readonly Dictionary<int,WireMeasure> wireMeasures=[];

    // Same semantic fields as ToolOutputContinuationCompactor.MeasureContinuationChars.
    // Count the assistant-side id once. A tool result's tool_call_id is a reference.
    static int? FinalContinuation(J messages)
    {
        int n=0;
        for(int i=2;i<messages.GetArrayLength();i++){
            J reply=messages[i],content=reply.P("content"),reason=reply.P("reasoning_content"),tools=reply.P("tool_calls");
            if(reply.S("role")!="assistant" || content.ValueKind is not (K.String or K.Null) ||
               reason.ValueKind is not (K.Undefined or K.String) || reply.P("tool_call_id").ValueKind!=K.Undefined)return null;
            n+=reply.S("content").Length+reply.S("reasoning_content").Length;
            if(tools.ValueKind==K.Undefined){
                if(content.ValueKind!=K.String || ++i>=messages.GetArrayLength() || !PlainWireMessage(messages[i],"user"))return null;
                n+=messages[i].S("content").Length;
                continue;
            }
            if(tools.ValueKind!=K.Array || tools.GetArrayLength()==0)return null;
            var ids=new HashSet<string>(StringComparer.Ordinal);
            foreach(var tool in tools.EnumerateArray()){
                string id=tool.S("id"),name=tool.P("function").S("name");
                if(tool.I("index")!=ids.Count || id.Length==0 || !ids.Add(id) || name.Length==0 ||
                   tool.S("type")!="function" || tool.At("function.arguments").ValueKind!=K.String ||
                   ++i>=messages.GetArrayLength() || !PlainWireMessage(messages[i],"tool") || messages[i].S("tool_call_id")!=id)return null;
                n+=id.Length+name.Length+tool.P("function").S("arguments").Length+messages[i].S("content").Length;
            }
        }
        return n;
    }
    static bool PlainWireMessage(J msg,string role)=>msg.S("role")==role && msg.P("content").ValueKind==K.String &&
        msg.P("reasoning_content").ValueKind==K.Undefined && msg.P("tool_calls").ValueKind==K.Undefined &&
        (role=="tool" || msg.P("tool_call_id").ValueKind==K.Undefined);

    // Called only on the request already read and digest-checked by Messages.Request.
    // A CLI projection, failed request, or local preflight is not a delivered XS envelope.
    void NoteWireSize(J c,J request)
    {
        int seq=c.I("CallSequence"),seat=c.I("EmpireIndex"),t=c.I("Turn"),r=c.I("Round");
        int phase=c.I("SubPhaseIndex"),index=c.I("CallIndexWithinTurn");
        WireMeasure Measure(){
            if(seq<=0 || seat is <0 or >3 || t<1 || phase<1 || r<1 || index<1 || phase!=c.I("SubPhase") || (phase==1?index!=r:index<=r) ||
               c.S("PhaseKind")!=(phase==1?"Interactive":"WakeUp") ||
               calls.Count(a=>a.I("Turn")==t && a.I("EmpireIndex")==seat &&
                 (a.I("CallIndexWithinTurn")==index || a.I("SubPhaseIndex")==phase && a.I("Round")==r))!=1)
                return new("AmbiguousClock");
            if(!Valid(c) || c.I("Attempts")<1 || c.S("RequestedModel")!=RelayModel ||
               mixedChecks.Where(p=>p.Sequence==seq).ToArray() is not
                 [{Channel:"RemoteHttp",Identity:true,Request:true,Limits:true,Usage:true,Passage:true} proof] || proof.Seat!=seat)
                return new("NoVerifiedXsResponse");
            if(!UniqueKeys(c) || !UniqueKeys(request) || request.S("model")!=RelayModel ||
               request.P("stream").ValueKind!=K.False || c.At("BudgetCheck.Enforced").ValueKind!=K.True)
                return new("UnboundEnvelope");
            string raw=request.GetRawText();
            int bytes=Encoding.UTF8.GetByteCount(raw);
            if(!Digest(raw).Same(c.S("RequestSha256")) || bytes!=c.P("BudgetCheck").I("CandidateUtf8Bytes"))
                return new("UnboundBytes");
            J list=request.P("messages");
            if(list.ValueKind!=K.Array || list.GetArrayLength()<2 || !PlainWireMessage(list[0],"system") || !PlainWireMessage(list[1],"user"))
                return new("JsonOnly",bytes,raw.Length);
            int? final=FinalContinuation(list);
            return new(final.HasValue?"Bound":"HistoryShapeUnknown",bytes,raw.Length,list[1].S("content").Length,final);
        }
        WireMeasure result;
        try{result=Measure();}
        catch(Exception ex) when(ex is JsonException or InvalidOperationException or ArgumentException or FormatException){
            result=new("UnsupportedEncoding");
        }
        if(!wireMeasures.TryAdd(seq,result))wireMeasures[seq]=new("RepeatedMeasurement");
    }

    WireSizeRow[] WireSizeRows()
    {
        static int? Counter(J j,string k){int n=j.I(k);return n>=0?n:null;}
        static bool? Flag(J j)=>j.ValueKind switch{K.True=>true,K.False=>false,_=>null};
        return calls.OrderBy(c=>c.I("CallSequence")).Select(c=>{
            int seq=c.I("CallSequence");
            var seen=wireMeasures.GetValueOrDefault(seq) ?? new WireMeasure("NoVerifiedXsResponse");
            var ledger=new WireLegacy(Counter(c,"PromptChars"),Counter(c,"ContinuationChars"),Counter(c,"ContinuationRawChars"),
                Counter(c,"CompactionTruncatedChars"),Flag(c.P("CompactionApplied")),Flag(c.At("BudgetCheck.WireCompaction.Applied")));
            return new WireSizeRow(seq,Counter(c,"Turn"),Counter(c,"EmpireIndex"),Counter(c,"SubPhaseIndex"),Counter(c,"Round"),
                Counter(c,"CallIndexWithinTurn"),Counter(c,"Attempts"),seen,ledger,
                seen.FirstUserChars-ledger.PromptChars,seen.ContinuationChars-ledger.ContinuationChars);
        }).ToArray();
    }
    object WireSizeReport(){
        var rows=WireSizeRows();
        return new{Schema=1,DiagnosticOnly=true,ScoreCredit=0,BillingCredit=0,
            Calls=rows.Length,JsonBound=rows.Count(x=>x.Final.JsonChars.HasValue),
            ContinuationBound=rows.Count(x=>x.Final.ContinuationChars.HasValue),
            Comparable=rows.Count(x=>x.ContinuationMinusLedger.HasValue),
            Different=rows.Count(x=>x.ContinuationMinusLedger is <0 or >0),Rows=rows};
    }
}
