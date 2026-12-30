using System.Text.Json;
using System.Text.Json.Serialization;
namespace HumankindArena.Orchestrator;

// Accept the same scalar and item-list syntax as player calls. A malformed value
// must never turn into a default or a redirected operation on a different city.
internal sealed class PreparationArguments : JsonConverter<Dictionary<string,string>>
{
    public override Dictionary<string,string> Read(ref Utf8JsonReader reader,Type type,JsonSerializerOptions options)
    {
        using var document=JsonDocument.ParseValue(ref reader);
        var root=document.RootElement;
        if (root.ValueKind!=JsonValueKind.Object) throw new JsonException("Args must be a JSON object.");
        var values=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
        foreach(var entry in root.EnumerateObject())
        {
            string value=entry.Value.ValueKind switch
            {
                JsonValueKind.String=>entry.Value.GetString()!,
                JsonValueKind.True or JsonValueKind.False or JsonValueKind.Number=>entry.Value.GetRawText(),
                JsonValueKind.Array when entry.Name is "items" or "order" or "techs"=>entry.Value.GetRawText(),
                _=>throw new JsonException("Invalid operator argument.")
            };
            if (string.IsNullOrWhiteSpace(value) || !values.TryAdd(entry.Name,value))
                throw new JsonException("Blank or duplicate operator argument.");
        }
        return values;
    }
    public override void Write(Utf8JsonWriter writer,Dictionary<string,string> value,JsonSerializerOptions options)
        => JsonSerializer.Serialize(writer,value,options);
}
