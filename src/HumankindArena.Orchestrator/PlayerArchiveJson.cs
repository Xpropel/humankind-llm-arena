using System.Runtime.Serialization;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator;

// The Unity build uses Json.NET. System.Text.Json must honour the same write exclusions.
// Obsolete BattleIndex aliases have no setter. Archived aliases cannot overwrite a viewer-local slot.
internal static class PlayerArchiveJson
{
    internal static readonly JsonSerializerOptions Write = Create();
    private static JsonSerializerOptions Create()
    {
        var resolver = new DefaultJsonTypeInfoResolver();
        resolver.Modifiers.Add(type =>
        {
            if (type.Type.Assembly != typeof(EmpireCompleteHumanView).Assembly) return;
            foreach (var field in type.Properties)
                if (field.AttributeProvider?.IsDefined(typeof(IgnoreDataMemberAttribute), true) == true)
                    field.ShouldSerialize = static (_, _) => false;
        });
        return new JsonSerializerOptions { TypeInfoResolver = resolver };
    }
}
