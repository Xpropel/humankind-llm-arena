using System.Text.Json;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator;

// Historical event payloads are separate observations. A real slot from an
// old notice is never sufficient evidence to identify a live foreign claim.
internal static class ClaimNoticeGuard
{
    private static readonly HashSet<string> PrivateKeys=new(StringComparer.OrdinalIgnoreCase)
    {
        "DemandIndex","GiftPropositionIndex","CrisisVoteIndex","CrisisId","ActiveCivicVoteIndex",
        "PoolAllocationIndex","OfferReference","IncomingReference"
    };

    private static bool Forbidden(string key,bool current) => PrivateKeys.Contains(key) || current &&
        (key.Equals("IsObsolete",StringComparison.OrdinalIgnoreCase) ||
         key.Equals("MoneyGainedForObsolescence",StringComparison.OrdinalIgnoreCase));

    private static bool PublicValue(object? value,bool current) =>
        value is JsonElement element ? Public(element,current) :
        value is null or string or decimal || value.GetType().IsPrimitive ||
        Public(JsonSerializer.SerializeToElement(value),current);

    private static bool Public(JsonElement node,bool current) => node.ValueKind switch
    {
        JsonValueKind.Array => node.EnumerateArray().All(x=>Public(x,current)),
        JsonValueKind.Object => node.EnumerateObject().All(p=>!Forbidden(p.Name,current) && Public(p.Value,current)),
        _ => true
    };

    internal static bool Scoped(EmpireCompleteHumanView view)
    {
        if (view.EventsAndNotifications?.RecentNotifications==null)return false;
        bool current=DemandIdentity.ActiveList(view.Meta);
        foreach (var n in view.EventsAndNotifications.RecentNotifications)
        {
            if (n==null || n.Fields?.Keys.Any(k=>Forbidden(k,current))==true ||
                n.Payload?.Any(pair=>Forbidden(pair.Key,current) || !PublicValue(pair.Value,current))==true)return false;
        }
        return true;
    }
}
