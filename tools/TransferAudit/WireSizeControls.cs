using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    static void WireSizeControls(Action<bool,string> verify)
    {
        void C(bool ok,string key)=>verify(ok,"wire-size."+key);
        const string canary="WIRE_CANARY";
        // Literal UTF-8: four more bytes than UTF-16 code units in this user entry.
        const string root="{\"model\":\""+RelayModel+"\",\"stream\":false,\"messages\":[";
        const string opening="{\"role\":\"system\",\"content\":\"WIRE_CANARY\"},{\"role\":\"user\",\"content\":\"u😀汉\"}";
        const string command="{\"role\":\"assistant\",\"content\":null,\"reasoning_content\":\"abc\",\"tool_calls\":[{\"index\":0,\"id\":\"x\",\"type\":\"function\",\"function\":{\"name\":\"t\",\"arguments\":\"{}\"}}]}";
        const string tool="{\"role\":\"tool\",\"tool_call_id\":\"x\",\"content\":\"done";
        string Batch(string suffix)=>","+command+","+tool+suffix+"\"}";
        string Json(string rest)=>root+opening+rest+"]}";
        string original=Json(Batch(new string('z',69)));
        const int basis=3+1+1+2+4,withNotice=basis+69;
        J Call(int sequence=14,int seat=0,int round=7,int attempts=1)=>JsonSerializer.SerializeToElement(new{
            CallSequence=sequence,EmpireIndex=seat,Turn=51,SubPhase=1,SubPhaseIndex=1,Round=round,CallIndexWithinTurn=round,
            PhaseKind="Interactive",Attempts=attempts,Succeeded=true,ParseSucceeded=true,WireMatches=true,HttpStatusCode=200,
            SseChunkCount=0,StreamRequested=false,ServedModel=RelayModel,RequestedModel=RelayModel,PromptChars=2,
            RequestSha256=Digest(original),ContinuationChars=basis,ContinuationRawChars=basis,CompactionTruncatedChars=0,
            CompactionApplied=false,BudgetCheck=new{Enforced=true,CandidateUtf8Bytes=Encoding.UTF8.GetByteCount(original)}});
        J Change(J v,Action<JsonNode> change){
            var node=JsonNode.Parse(v.GetRawText())!;
            change(node);
            return JsonSerializer.SerializeToElement(node);
        }
        J Bind(string json,Action<JsonNode>? change=null)=>Change(Call(),node=>{
            node["RequestSha256"]=Digest(json);
            node["BudgetCheck"]!["CandidateUtf8Bytes"]=Encoding.UTF8.GetByteCount(json);
            change?.Invoke(node);
        });
        static void Proof(Trial tr,J row,bool passage=true,string channel="RemoteHttp",int? seat=null)=>
            tr.mixedChecks.Add(new(row.I("CallSequence"),seat??row.I("EmpireIndex"),channel,true,true,true,true,passage));
        WireSizeRow Run(string json,Action<JsonNode>? edit=null,string test=""){
            var c=Bind(json,edit);
            var tr=new Trial(new TransitControl([],[]),[c]);
            if(test!="none")Proof(tr,c,test!="failed",test=="cli"?"LocalCli":"RemoteHttp",test=="seat"?1:0);
            if(test=="double")Proof(tr,c);
            tr.NoteWireSize(c,Parse(json));
            if(test=="twice")tr.NoteWireSize(c,Parse(json));
            return tr.WireSizeRows().Single();
        }
        var sample=Run(original);
        C(sample.Final is {Binding:"Bound",FirstUserChars:4,ContinuationChars:withNotice} &&
          sample.ContinuationMinusLedger==69 && sample.FirstUserMinusBase==2 &&
          sample.Final.JsonChars==original.Length && sample.Final.JsonUtf8Bytes==original.Length+4 &&
          sample.Ledger is {ContinuationChars:basis,WireCompactionApplied:null},"utf8-net-notice");
        var first=Run(Json(""),x=>{x["ContinuationChars"]=0;x["ContinuationRawChars"]=0;
            x["Round"]=1;x["CallIndexWithinTurn"]=1;});
        C(first.Final.ContinuationChars==0 && first.ContinuationMinusLedger==0,"opening-known-zero");
        var legacy=Run(original,x=>{x.AsObject().Remove("PromptChars");x["ContinuationChars"]=null;
            x["ContinuationRawChars"]=-1;x["CompactionApplied"]="false";x["CompactionTruncatedChars"]=false;});
        C(legacy.Ledger is {PromptChars:null,ContinuationChars:null,ContinuationRawChars:null,
            CompactionApplied:null,CompactionTruncatedChars:null} && legacy.Final.ContinuationChars==basis+69 &&
            legacy.ContinuationMinusLedger==null && legacy.FirstUserMinusBase==null,"old-missing");
        var reduced=Run(Json(Batch("")),n=>n["ContinuationChars"]=basis+2);
        C(reduced.ContinuationMinusLedger==-2,"net-shorter");
        var escaped=Run(Json(Batch("\\r\\n")));
        C(escaped.Final.ContinuationChars==basis+2 && escaped.ContinuationMinusLedger==2,"decoded-crlf");
        var used=Run(original,n=>{n["ContinuationChars"]=basis+69;n["ContinuationRawChars"]=basis+90;
            n["CompactionTruncatedChars"]=21;n["CompactionApplied"]=true;
            n["BudgetCheck"]!["WireCompaction"]=new JsonObject{["Applied"]=true,["SavedChars"]=21};});
        C(used.ContinuationMinusLedger==0 && used.Ledger.WireCompactionApplied==true,"no-double-compaction");
        var rejected=Run(original,n=>n["BudgetCheck"]!["WireCompaction"]=new JsonObject{["Applied"]=false,["SavedChars"]=21});
        C(rejected.Ledger.WireCompactionApplied==false && rejected.ContinuationMinusLedger==69,"rejected-trial");
        var two=Run(Json(Batch("")+Batch("")));
        C(two.Final.ContinuationChars==2*basis && two.ContinuationMinusLedger==basis,"same-id-separate-batches");
        var pair=Run(Json(Batch("").Replace("}]}","},{\"index\":1,\"id\":\"y\",\"type\":\"function\",\"function\":{\"name\":\"tt\",\"arguments\":\"{}\"}}]}")
            +","+tool.Replace("\"x\"","\"y\"")+"\"}"));
        C(pair.Final.ContinuationChars==basis+1+2+2+4,"multiple-tools");
        var wake=Run(original,n=>{n["PhaseKind"]="WakeUp";n["SubPhase"]=2;n["SubPhaseIndex"]=2;n["CallIndexWithinTurn"]=82;});
        C(wake.Final.ContinuationChars==withNotice && wake.Phase==2,"wake-clock");
        var answer=Run(Json(",{\"role\":\"assistant\",\"content\":\"A\",\"reasoning_content\":\"B\"},{\"role\":\"user\",\"content\":\"go\"}"));
        C(answer.Final.ContinuationChars==4,"non-tool-followup");
        foreach(var key in new[]{"seat","cli","none","failed","double","twice"}){
            var bad=Run(original,test:key);
            C(bad.Final.JsonChars==null && bad.Final.ContinuationChars==null && bad.ContinuationMinusLedger==null,key);
        }
        foreach(var key in new[]{"hash","clock","wire","status","budget","attempt","bytes","phase"}){
            var bad=Run(original,n=>{switch(key){
                case "hash":n["RequestSha256"]=Digest("different");break;
                case "clock":n["CallIndexWithinTurn"]=1;break;
                case "wire":n["WireMatches"]=false;break;
                case "status":n["HttpStatusCode"]=502;break;
                case "budget":n["BudgetCheck"]!["Enforced"]=false;break;
                case "attempt":n["Attempts"]=0;break;
                case "bytes":n["BudgetCheck"]!["CandidateUtf8Bytes"]=original.Length;break;
                case "phase":n["SubPhaseIndex"]=2;break;
            }});
            C(bad.Final is {JsonChars:null,JsonUtf8Bytes:null,ContinuationChars:null} &&
                bad.Ledger.ContinuationChars==basis,key);
        }
        foreach(string rest in new[]{","+command,Batch("").Replace("\"index\":0","\"index\":1"),
            Batch("").Replace("\"tool_call_id\":\"x\"","\"tool_call_id\":\"y\""),
            Batch("").Replace("\"arguments\":\"{}\"","\"arguments\":{}"),Batch("").Replace("\"abc\"","true")}){
            var invalid=Run(Json(rest));
            C(invalid.Final is {Binding:"HistoryShapeUnknown",FirstUserChars:4,ContinuationChars:null} &&
                invalid.Final.JsonChars!=null,"invalid-history");
        }
        var badHead=Run(original.Replace("\"system\"","\"assistant\""));
        C(badHead.Final is {Binding:"JsonOnly",FirstUserChars:null,ContinuationChars:null},"bad-first-role");
        J a=Call(),b=Call(18,2,7,2);
        var failed=Change(Call(19,2,8),n=>n["Succeeded"]=false);
        var group=new Trial(new TransitControl([],[]),[failed,b,a]);
        Proof(group,b);Proof(group,a);
        group.NoteWireSize(b,Parse(original));group.NoteWireSize(a,Parse(original));
        var result=group.WireSizeRows();
        C(result.Length==3 && result[0].Sequence==14 && result[1] is {Sequence:18,Attempts:2} &&
            result[0].ContinuationMinusLedger==69 && result[1].ContinuationMinusLedger==69 &&
            result[2].Final.JsonChars==null && result[2].Final.ContinuationChars==null,"per-logical-call");
        var report=JsonSerializer.SerializeToElement(group.WireSizeReport());
        C(report.B("DiagnosticOnly") && report.I("ScoreCredit")==0 && report.I("BillingCredit")==0 &&
            report.I("Calls")==3 && report.I("JsonBound")==2 && report.I("Comparable")==2 && report.I("Different")==2 &&
            !report.GetRawText().Contains(canary,StringComparison.Ordinal) && !report.GetRawText().Contains(Digest(original),StringComparison.Ordinal) &&
            !report.GetRawText().Contains(RelayModel,StringComparison.Ordinal) && group.checks.Count==0,"no-body-or-credit");
        var collision=new Trial(new TransitControl([],[]),[a,Call(15)]);
        Proof(collision,a);
        collision.NoteWireSize(a,Parse(original));
        C(collision.WireSizeRows()[0].Final.Binding=="AmbiguousClock","duplicate-seat-clock");
    }
}
