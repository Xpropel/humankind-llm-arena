using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    // Validate the schema actually offered in this exact provider request.
    // Semantic eligibility is a different question. A permitted extra key is
    // recorded separately even if strict game-side parsing later rejects it.
    static string ContractStatus(J schema,J input,int depth=0)
    {
        if(depth>8 || schema.ValueKind!=JsonValueKind.Object)return "UnknownSchema";
        bool type=schema.S("type") switch {
            "array"=>input.ValueKind==JsonValueKind.Array,
            "object"=>input.ValueKind==JsonValueKind.Object,
            "boolean"=>input.ValueKind is JsonValueKind.True or JsonValueKind.False,
            "integer"=>input.D() is decimal n && decimal.Truncate(n)==n,
            "number"=>input.ValueKind==JsonValueKind.Number,
            "string"=>input.ValueKind==JsonValueKind.String,
            "null"=>input.ValueKind==JsonValueKind.Null,
            _=>false};
        if(!type)return schema.S("type")!=""?"WrongType":"UnknownSchema";
        if(schema.P("enum").Known() && !schema.List("enum").Any(x=>x.ValueKind==input.ValueKind && x.Value()==input.Value()))
            return "OutsideEnum";
        if(schema.EnumerateObject().Any(p=>p.Name is not ("type" or "properties" or "enum" or "items" or "description" or
            "examples" or "required" or "additionalProperties" or "minItems" or "maxItems" or "minimum" or "maximum" or "default" or "title")))
            return "UnknownSchema";
        if((schema.P("minimum").D() is decimal min && input.D()<min) ||
            (schema.P("maximum").D() is decimal max && input.D()>max))return "Range";
        if(input.ValueKind==JsonValueKind.Array){
            int n=input.GetArrayLength();
            if(n<schema.I("minItems") || schema.I("maxItems")>=0 && n>schema.I("maxItems"))return "ArrayCount";
            foreach(var entry in input.EnumerateArray()){
                var state=ContractStatus(schema.P("items"),entry,depth+1);
                if(state!="Match")return state;
            }
        }
        if(input.ValueKind!=JsonValueKind.Object)return "Match";
        var properties=schema.P("properties");
        if(properties.ValueKind!=JsonValueKind.Object)return "UnknownSchema";
        if(schema.List("required").Any(x=>x.ValueKind!=JsonValueKind.String ||
            !input.TryGetProperty(x.GetString()!,out _)))return "MissingRequired";
        bool extra=false;
        foreach(var entry in input.EnumerateObject()){
            if(!properties.TryGetProperty(entry.Name,out var data)){
                if(schema.P("additionalProperties").ValueKind==JsonValueKind.False)return "ExtraForbidden";
                if(schema.P("additionalProperties").ValueKind==JsonValueKind.Object)return "UnknownSchema";
                extra=true;continue;
            }
            var state=ContractStatus(data,entry.Value,depth+1);
            if(state!="Match")return state;
        }
        return extra?"ExtraOpenProperty":"Match";
    }

    void CompareArgumentSchema(J tool,J sent)
    {
        int t=tool.I("Turn"),e=tool.I("EmpireIndex"),r=tool.I("Round"),frame=tool.At("Delivery.InputFrame").D() is decimal f?(int)f:-1;
        string name=tool.S("ToolName");
        var schemas=sent.List("tools").Where(x=>x.At("function.name").Value()==name).ToArray();
        string verdict;
        try{
            var arguments=Parse(tool.S("ArgumentsJson"));
            verdict=schemas.Length!=1?"AmbiguousTool":!UniqueKeys(arguments)?"DuplicateProperty":
                ContractStatus(schemas[0].At("function.parameters"),arguments);
        }catch(JsonException){verdict="Malformed";}
        CheckValue("ArgumentSchema",t,e,r,frame,name,"advertised",verdict,verdict);
        if(verdict!="Match")
            CheckValue("ArgumentDisposition",t,e,r,frame,name,"schema",verdict,tool.B("Succeeded")?"Accepted":"Rejected");
    }
}