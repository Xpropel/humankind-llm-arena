using System.Globalization;

namespace HumankindArena.Orchestrator;

internal sealed partial class PreparationOrder
{
    // Bounded explicit AtHandoff validation for ongoing agent ops (e.g. steal_trade).
    // Never permitted in BeforeHandoff.
    internal bool ReadAgentStep()
    {
        if (Tool != "agent_action") return false;
        bool Exact(params string[] keys) => keys.Length == Args.Count && keys.All(Args.ContainsKey);
        bool PositiveId(string key) =>
            Args.TryGetValue(key, out var raw) &&
            ulong.TryParse(raw, NumberStyles.None, CultureInfo.InvariantCulture, out ulong id) &&
            id != 0UL &&
            id.ToString(CultureInfo.InvariantCulture) == raw;
        bool CanonicalInt(string key) =>
            Args.TryGetValue(key, out var raw) &&
            int.TryParse(raw, NumberStyles.None, CultureInfo.InvariantCulture, out int v) &&
            v >= 0 &&
            v.ToString(CultureInfo.InvariantCulture) == raw;
        string op = Args.GetValueOrDefault("op") ?? string.Empty;
        return op switch
        {
            "steal_trade" or "watch_city" or "manipulate_city" or "disrupt_district" or "exploit_district" =>
                Exact("op", "armyId", "x", "y", "stop") &&
                PositiveId("armyId") &&
                CanonicalInt("x") &&
                CanonicalInt("y") &&
                Args["stop"] is "true" or "false",
            _ => false
        };
    }
}
