using System.Text;
using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    // Offline verifier for the local adapter's version 1 stdin protocol.
    // Re-render from the archived request, independently of any running adapter.
    // A receipt proves a completed write, not interpretation by a remote model.
    static bool VerifyLocalWrite(J proof,J doc)
    {
        if(proof.I("Schema")!=1 || !proof.S("SourceSha256").Same(Digest(doc.GetRawText())))return false;
        string[] tools=doc.List("tools").Select(x=>x.P("function").S("name")).ToArray();
        if(tools.Any(string.IsNullOrWhiteSpace) || tools.Distinct(StringComparer.Ordinal).Count()!=tools.Length)return false;
        bool parallel=doc.P("parallel_tool_calls").ValueKind!=JsonValueKind.False;
        var name=new Dictionary<string,object>{{"type","string"}};
        if(tools.Length>0)name.Add("enum",tools);
        var calls=new Dictionary<string,object>{
            ["type"]="array",["items"]=new{
                type="object",additionalProperties=false,required=new[]{"name","arguments_json"},
                properties=new{name,arguments_json=new{type="string"}}
            }};
        if(tools.Length==0)calls.Add("maxItems",0);
        else if(!parallel)calls.Add("maxItems",1);
        var schema=JsonSerializer.Serialize(new{type="object",additionalProperties=false,required=new[]{"assistant_message","tool_calls"},
            properties=new{assistant_message=new{type="string"},tool_calls=calls}});
        if(!Digest(schema).Same(proof.S("ToolSchemaSha256")))return false;
        List<string> lines=[
            "You are acting strictly as a stateless OpenAI Chat Completions backend for Humankind LLM Arena.",
            "Do NOT attempt to call any filesystem, shell, web, MCP, or subagent tool.",
            "Respond exclusively via structured_output matching the provided JSON schema:",
            "- assistant_message: brief assistant text (empty string if none).",
            "- tool_calls: array of {\"name\":\"<active tool name>\",\"arguments_json\":\"<valid JSON object string>\"}."
        ];
        if(tools.Length==0)lines.Add("- No tools are available this turn; tool_calls MUST be [].");
        else if(!parallel)lines.Add("- parallel_tool_calls=false; tool_calls MUST contain at most 1 item.");
        lines.Add("");lines.Add("=== CONVERSATION MESSAGES ===");
        foreach(var msg in doc.List("messages")){
            string role=msg.S("role").ToUpperInvariant();
            if(role is not ("SYSTEM" or "USER" or "ASSISTANT" or "TOOL"))return false;
            var id=msg.S("tool_call_id");
            if(role=="TOOL" && string.IsNullOrEmpty(id))return false;
            lines.Add("["+role+(id.Length>0?" tool_call_id="+id:"")+"]");
            var reason=msg.S("reasoning_content");var text=msg.S("content");
            if(reason.Length>0)lines.AddRange(["<reasoning>",reason,"</reasoning>"]);
            if(text.Length>0)lines.Add(text);
            foreach(var call in msg.List("tool_calls")){
                var fn=call.P("function");
                if(!fn.Known() || call.S("id")=="" || fn.S("name")=="" || fn.P("arguments").ValueKind!=JsonValueKind.String)return false;
                lines.Add("TOOL_CALL id="+call.S("id")+" name="+fn.S("name")+" arguments="+fn.S("arguments"));
            }
            lines.Add("");
        }
        if(tools.Length>0)lines.AddRange(["=== ACTIVE TOOLS (JSON SCHEMA) ===",doc.P("tools").GetRawText()]);
        // Preserve every byte inside authored messages. Only the adapter's own
        // inter-line separator depends on its OS, not the audit machine's OS.
        foreach(var separator in new[]{"\r\n","\n"}){
            string prompt=string.Join(separator,lines)+separator;
            if(!Digest(prompt).Same(proof.S("RenderedSha256")))continue;
            string line=JsonSerializer.Serialize(new{@event="user",message=new{content=prompt}})+"\n";
            return proof.I("InputBytes")==Encoding.UTF8.GetByteCount(line) && Digest(line).Same(proof.S("InputLineSha256"));
        }
        return false;
    }
}
