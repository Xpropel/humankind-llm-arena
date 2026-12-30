using System.Globalization;
using HumankindArena.Orchestrator.Tools;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;

internal sealed partial class PreparationOrder
{
    // Bounded, explicit AtHandoff validation for society, city-admin, readiness,
    // exploration, map-ping, and entity-rename preparation steps. Never allowed in BeforeHandoff.
    private bool IsSocietyAndAdminHandoffStep(int count, bool held)
    {
        if (!held) return false;
        bool Exact(params string[] keys) => keys.Length == Args.Count && keys.All(Args.ContainsKey);
        bool PositiveId(string key) =>
            Args.TryGetValue(key, out var raw) &&
            ulong.TryParse(raw, NumberStyles.None, CultureInfo.InvariantCulture, out ulong id) &&
            id != 0UL &&
            id.ToString(CultureInfo.InvariantCulture) == raw;
        bool CanonicalInt(string key, out int value)
        {
            value = -1;
            return Args.TryGetValue(key, out var raw) &&
                   int.TryParse(raw, NumberStyles.None, CultureInfo.InvariantCulture, out value) &&
                   value >= 0 &&
                   value.ToString(CultureInfo.InvariantCulture) == raw;
        }
        bool SafeToken(string key, int maxLen = 128) =>
            Args.TryGetValue(key, out var raw) &&
            !string.IsNullOrWhiteSpace(raw) &&
            raw.Length <= maxLen &&
            raw == raw.Trim() &&
            !raw.Any(char.IsControl);

        switch (Tool)
        {
            case "resolve_event":
            {
                if (!Exact("eventId", "choice")) return false;
                string evId = Args["eventId"];
                string choice = Args["choice"];
                if (evId.StartsWith("osmosis:", StringComparison.Ordinal))
                {
                    return SafeToken("eventId", 160) &&
                           evId.Length > "osmosis:".Length &&
                           choice is "purchase" or "discard";
                }
                return PositiveId("eventId") && CanonicalInt("choice", out _);
            }
            case "repeal_civic":
                return Exact("civic") && SafeToken("civic");
            case "city_admin":
            {
                string op = Args.GetValueOrDefault("op") ?? string.Empty;
                switch (op)
                {
                    case "procession":
                    case "inquisition":
                    case "sacrifice":
                    case "change_capital":
                        return Exact("op", "cityId") && PositiveId("cityId");
                    case "policy":
                        if (!PositiveId("cityId")) return false;
                        if (Exact("op", "cityId", "item")) return SafeToken("item");
                        if (Exact("op", "cityId", "priorityOrder"))
                            return SafeToken("priorityOrder") &&
                                   SimulationOrderToolHandler.NormalizeWorkplacePriorityOrder(Args["priorityOrder"]).Error == null;
                        return false;
                    default:
                        return false;
                }
            }
            case "army_upkeep":
                return Exact("op", "armyId", "awakeState") &&
                       Args["op"] == "awake_state" &&
                       PositiveId("armyId") &&
                       Args["awakeState"] is "Awake" or "SkipOneTurn" or "Sleep" or "SleepUntilHealed";
            case "auto_explore":
                return Exact("armyId", "enabled") &&
                       PositiveId("armyId") &&
                       Args["enabled"] is "true" or "false";
            case "map_ping":
            {
                string op = Args.GetValueOrDefault("op") ?? string.Empty;
                if (op is "withdraw" or "acknowledge")
                    return Exact("op", "reference") && PlayerPingScope.Opaque(Args["reference"]);
                if (op != "create") return false;
                if (!CanonicalInt("x", out _) || !CanonicalInt("y", out _) || !SafeToken("content", 64))
                    return false;
                string target = Args.GetValueOrDefault("targetFilter") ?? string.Empty;
                if (target == "TileOwner")
                {
                    return Exact("op", "x", "y", "content", "targetFilter", "expectedOwner") &&
                           CanonicalInt("expectedOwner", out int owner) &&
                           owner >= 0 && owner < count && owner != Seat;
                }
                return target is "AllMajorEmpires" or "Allies" &&
                       Exact("op", "x", "y", "content", "targetFilter");
            }
            case "rename_entity":
                return Exact("kind", "entityId", "name", "confirm") &&
                       Args["kind"] is "city" or "army" or "unit" or "squadron" or "religion" &&
                       PositiveId("entityId") &&
                       EntityRename.Input(Args["name"]) != null &&
                       Args["confirm"] == "true";
            default:
                return false;
        }
    }
}
