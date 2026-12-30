using System.Globalization;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator.Tools;

/// <summary>Reject unrecognized or contradictory selections before an order can discard a field.</summary>
internal static class SettlementOrderSelection
{
    internal static string? Check(string action, Dictionary<string,string> args, EmpireCompleteHumanView view)
    {
        string Value(string key) => (args.GetValueOrDefault(key) ?? "").Trim();
        bool Only(params string[] keys) => args.Keys.All(k => keys.Contains(k, StringComparer.Ordinal));
        bool Whole(string key) => int.TryParse(Value(key), NumberStyles.None, CultureInfo.InvariantCulture, out _);
        SettlementCompleteState? Selected(string key)
        {
            if (!ulong.TryParse(Value(key), NumberStyles.None, CultureInfo.InvariantCulture, out var id) || id == 0)
                return null;
            var matches = view.Settlements.Where(c => c.SettlementGuid == id).Take(2).ToArray();
            return matches.Length == 1 ? matches[0] : null;
        }
        bool Site() => Whole("x") && Whole("y") && view.Meta.WorldWidth > 0 && view.Meta.WorldHeight > 0;
        const string fields = "ERROR [UnexpectedSettlementParameter] Use only the fields for this operation. Omit unused fields.";
        const string unknown = "ERROR [InvalidCityId] Select one current cityId from your settlement panel.";
        const string camp = "ERROR [InvalidOutpost] Select one current outpostId from your settlement panel.";
        string op = Value("op").ToLowerInvariant();
        var city = Selected("cityId");
        switch (action)
        {
            case "city_buyout":
                if (!Only("cityId","mode","available","index","item","x","y")) return fields;
                if (city == null) return unknown;
                if (Value("mode").ToLowerInvariant() is not ("money" or "pop" or "influence"))
                    return "ERROR [BuyoutMode] Supply mode=money, pop or influence for one purchase.";
                bool directPurchase = Value("available").Equals("true", StringComparison.OrdinalIgnoreCase);
                if (!directPurchase && args.ContainsKey("item") && Value("item") == "")
                    return "ERROR [BuyoutSelectionRequired] Supply an item or omit it when selecting by index.";
                if (args.ContainsKey("index") && !Whole("index"))
                    return "ERROR [BuyoutIndex] Supply a nonnegative queue index.";
                if (args.ContainsKey("available") && !bool.TryParse(Value("available"), out _))
                    return "ERROR [BuyoutSelection] Set available=true for direct purchase, false for a queued item.";
                if (directPurchase && Value("item") == "")
                {
                    var purchaseCity = city.SettlementGuid.ToString(CultureInfo.InvariantCulture);
                    return $"ERROR [BuyoutSelectionRequired] No order sent. For items and prices read view_panel(tab=\"cities\",targetId=\"{purchaseCity}:buyout\"). To buy, use available=true with the exact item and no index. Include x,y for sites.";
                }
                if ((args.ContainsKey("x") || args.ContainsKey("y"))
                    && (!Site() || !args.ContainsKey("item")))
                    return "ERROR [BuyoutCoordinates] Supply one item with complete site coordinates x and y.";
                if (!args.ContainsKey("index") && !args.ContainsKey("item"))
                {
                    var id = city.SettlementGuid.ToString(CultureInfo.InvariantCulture);
                    return $"ERROR [BuyoutSelectionRequired] No order sent. Check view_panel(tab=\"cities\",targetId=\"{id}:queue\") and choose the current construction with index=0 or a unique item. For direct buyout check {id}:buyout and use available=true with exact item and no index. Include x,y for sites.";
                }
                break;
            case "city_workers":
                if (!Only("cityId","job","toJob","delta")) return fields;
                if (city?.Status != "City") return unknown;
                if (Value("job")=="" || Value("toJob")=="" || !Whole("delta"))
                    return "ERROR [InvalidWorkplace] Select a source, destination and positive transfer amount.";
                break;
            case "city_admin":
                if (op == "remove_improvement")
                {
                    if (!Only("op","cityId","item","confirm")) return fields;
                    if (city?.Status != "City") return unknown;
                    if (!bool.TryParse(Value("confirm"),out bool confirmed) || !confirmed)
                        return "ERROR [RemovalConfirmationRequired] Removing this built improvement requires confirm=true.";
                    if (Value("item") == "" || Value("item") != args["item"] ||
                        string.IsNullOrEmpty(InfrastructureSelection.Bind(view,city.SettlementGuid,args["item"])))
                        return "ERROR [ImprovementUnavailable] Choose one current built definition from this city's completed improvements.";
                    break;
                }
                if (!Only("op","cityId","item","targetCityId","territoryId","priorityOrder","detachAllTerritories")) return fields;
                if (args.ContainsKey("cityId") && city == null) return unknown;
                if (op == "merge_city" && (Selected("targetCityId") is not { Status: "City" } receiver ||
                    city?.Status != "City" || receiver.SettlementGuid == city.SettlementGuid))
                    return "ERROR [InvalidMergeTarget] Choose distinct cityId and targetCityId from your current cities.";
                if (op == "buy_territory" && !Whole("territoryId"))
                    return "ERROR [InvalidTerritoryId] Supply the adjacent territoryId.";
                if (op == "policy" && (args.ContainsKey("item") == args.ContainsKey("priorityOrder") ||
                    args.ContainsKey("priorityOrder") && Value("priorityOrder").Split(',', '>', '|').Any(string.IsNullOrWhiteSpace)))
                {
                    // Expert is a panel label. Do not drop a supplied field or infer the intended order.
                    if (args.ContainsKey("item") && args.ContainsKey("priorityOrder"))
                        return Value("item") == "Expert"
                            ? "ERROR [InvalidPolicyTarget] No order sent. For Expert use priorityOrder only. Omit item."
                            : "ERROR [InvalidPolicyTarget] No order sent. Choose item OR priorityOrder. Omit the other key.";
                    return "ERROR [InvalidPolicyTarget] Select one item or a complete priorityOrder without empty slots.";
                }
                break;
            case "attach_outpost":
                if (!Only("cityId","outpostId")) return fields;
                if (city?.Status != "City") return unknown;
                if (Selected("outpostId") is not { Status: "Camp" } target) return camp;
                var links = city.AttachableTerritories.Where(t => t.CampSettlementGuid == target.SettlementGuid).Take(2).ToArray();
                if (links.Length != 1 || target.MainTerritoryIndex < 0 || links[0].TerritoryIndex != target.MainTerritoryIndex ||
                    links[0].AttachCurrency is not ("Money" or "Influence"))
                    return "ERROR [QuoteUnavailable] Refresh the unique attachment quote for this city and outpost.";
                if (links[0].CanAttachNow==null)
                    return "ERROR [AttachmentUnknown] This catalog row has no current engine verdict. Refresh this city and outpost.";
                if (links[0].CanAttachNow==false)
                    return "ERROR [CannotAttachOutpost] "+links[0].FailureFlags;
                break;
            case "upgrade_outpost":
                if (!Only("outpostId")) return fields;
                if (Selected("outpostId")?.Status != "Camp") return camp;
                break;
            case "detach_territory":
                if (!Only("cityId","territoryId")) return fields;
                if (city?.Status != "City") return unknown;
                if (!Whole("territoryId")) return "ERROR [InvalidTerritoryId] Supply the attached territoryId.";
                break;
            case "develop_deposit":
                if (!Only("op","x","y","item","cityId","currency")) return fields;
                if (!Site()) return "ERROR [MissingCoordinates] Supply the deposit x and y.";
                break;
            case "change_unit_spawn_position":
                if (!Only("cityId","spawnType","x","y","tileIndex")) return fields;
                if (city == null) return unknown;
                if (args.ContainsKey("tileIndex") && (args.ContainsKey("x") || args.ContainsKey("y")))
                    return "ERROR [ConflictingCoordinates] Choose one tileIndex or a pair of coordinates.";
                break;
        }
        return null;
    }
}
