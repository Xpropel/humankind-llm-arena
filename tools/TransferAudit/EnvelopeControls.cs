using System.Text.Json;
using System.Text.Json.Nodes;
using J=System.Text.Json.JsonElement;
using static Source;
internal sealed partial class Trial
{
    // These inputs are controls only. None are saved as evidence for a provider.
    void ExerciseMaxEnvelope(Action<bool,string> verify)
    {
        var c=calls.First(x=>Valid(x) && x.S("RequestedModel")==RelayModel && x.B("ParallelToolCallsWireSent"));
        J Edited(J source,Action<JsonNode> edit){
            var node=JsonNode.Parse(source.GetRawText())!;
            edit(node);return JsonSerializer.SerializeToElement(node, new JsonSerializerOptions{
                Encoder=System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping});
        }
        J wire=Request(c);
        string rel=$"turns/turn_{c.I("Turn"):D4}/empire_{c.I("EmpireIndex")}/call_{c.I("CallIndexWithinTurn"):D2}_raw_response.json";
        var raw=Parse(File.ReadAllBytes(Child(rel)));
        var cfg=m.P("RedactedConfig");
        J before=cfg.P("DefaultModelProfile");
        var baseLine=XsMax(cfg,before,c,wire,raw);
        verify(baseLine.Identity && baseLine.Request && !baseLine.Limits && baseLine.Counters,"19.lower-output");
        J profile=Edited(before,n=>n["MaxOutputTokens"]=393216);
        var desired=Edited(cfg,n=>{
            n["DefaultModelProfile"]=JsonNode.Parse(profile.GetRawText());
            n["EmpireModelOverrides"]=new JsonObject();
            n["ContextBudget"]!["OutputReserveTokens"]=393216;
            n["ContextBudget"]!["TargetContextUtilizationRatio"]=0.9m;
            n["ContextBudget"]!.AsObject().Remove("EqualInputBudgetTokensCap");
        });
        var request=Parse(wire.GetRawText().Replace("\"max_tokens\":65536","\"max_tokens\":393216",StringComparison.Ordinal));
        var row=Edited(c,n=>{
            n["MaxOutputTokens"]=393216;n["ConfiguredTargetUtilizationRatio"]=0.9m;
            n["EffectiveInputBudgetTokens"]=570784;n["EffectiveInputTokenCap"]=570784;n["EffectiveOutputReserveTokens"]=393216;
            n["BudgetCheck"]!["OutputReserve"]=393216;n["BudgetCheck"]!["InputLimit"]=570784;
            long size=System.Text.Encoding.UTF8.GetByteCount(request.GetRawText());
            n["BudgetCheck"]!["CandidateUtf8Bytes"]=size;n["BudgetCheck"]!["EstimatedInputTokens"]=(size*2+4)/5;
        });
        bool Good(J def,J p,J ledger,J envelope,J response)
            =>XsMax(def,p,ledger,envelope,response) is {Identity:true,Request:true,Limits:true,Counters:true};
        verify(Good(desired,profile,row,request,raw),"19.envelope-control");
        void Wire(string name,Action<JsonNode> change)=>verify(!Good(desired,profile,row,Edited(request,change),raw),"19.wire-"+name);
        void Row(string name,Action<JsonNode> change)=>verify(!Good(desired,profile,Edited(row,change),request,raw),"19.record-"+name);
        Wire("reasoning",n=>n["reasoning_effort"]="low");
        Wire("flags",n=>n["parallel_tool_calls"]=false);
        Wire("thinking",n=>n["thinking"]!["type"]="disabled");
        Wire("format",n=>n["stream"]=true);
        Wire("lower",n=>n["max_tokens"]=65536);
        Wire("model",n=>n["model"]="another");
        Row("mixed",n=>n["AgyWrite"]=new JsonObject());
        Row("reserve",n=>n["BudgetCheck"]!["OutputReserve"]=65536);
        Row("schema",n=>n["EstimatedSystemAndToolTokens"]=1);
        Row("cap",n=>n["BudgetCheck"]!["InputLimit"]=570785);
        Row("usage",n=>n["OutputCapExceeded"]=true);
        Row("served",n=>n["ServedModel"]="other");
        Row("early",n=>n["FinishReason"]="length");
        verify(!Good(desired,profile,row,request,Edited(raw,n=>n["model"]="another")),"19.response-model");
        verify(!Good(desired,profile,row,request,Edited(raw,n=>n["usage"]!["prompt_tokens"]=1)),"19.response-input");
        verify(!Good(desired,Edited(profile,n=>n["BaseUrl"]="offline"),row,request,raw),"19.wrong-relay");
        verify(!Good(Edited(desired,n=>n["ContextBudget"]!["EqualInputBudgetTokensCap"]=320000),profile,row,request,raw),"19.fixed-cap");
    }
}
