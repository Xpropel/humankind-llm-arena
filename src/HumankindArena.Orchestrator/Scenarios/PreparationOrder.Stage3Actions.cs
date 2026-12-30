using System.Globalization;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

internal sealed partial class PreparationOrder
{
    /// <summary>Explicit operator opt-in for <c>battle_command(action="ack")</c> in AtHandoff (never forwarded to game).</summary>
    public bool AllowBattleAck { get; set; }

    // R28 (B-P1-4): Bounded, explicit AtHandoff validation for Stage 3 affinity, army_transfer,
    // religion (pick_tenet / adopt_religion), and tactical battle_command unit operations.
    // Never permitted in BeforeHandoff.
    private bool IsStage3HandoffStep(int count, bool held)
    {
        if (!held) return false;
        bool Exact(params string[] keys) => keys.Length == Args.Count && keys.All(Args.ContainsKey);
        bool PositiveId(string key, out ulong id)
        {
            id = 0;
            return Args.TryGetValue(key, out var raw) &&
                   ulong.TryParse(raw, NumberStyles.None, CultureInfo.InvariantCulture, out id) &&
                   id != 0UL &&
                   id.ToString(CultureInfo.InvariantCulture) == raw;
        }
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
        bool CanonicalUnits(string key) =>
            Args.TryGetValue(key, out var raw) &&
            FieldIdentity.TryUnits(raw, out var ids) &&
            string.Join(",", ids.Select(u => u.ToString(CultureInfo.InvariantCulture))) == raw;

        switch (Tool)
        {
            case "use_affinity":
            {
                string ability = (Args.GetValueOrDefault("ability") ?? string.Empty).Trim();
                if (!SimulationOrderToolHandler.IsKnownAffinityAbility(ability) || ability != Args["ability"])
                    return false;
                return SimulationOrderToolHandler.GetAffinityTargetKind(ability) switch
                {
                    "city" => Exact("ability", "cityId") && PositiveId("cityId", out _),
                    "territory" => Exact("ability", "territoryId") && CanonicalInt("territoryId", out _),
                    "army" => Exact("ability", "armyId") && PositiveId("armyId", out _),
                    "deposit" => Exact("ability", "x", "y") && CanonicalInt("x", out _) && CanonicalInt("y", out _),
                    _ => false
                };
            }

            case "army_transfer":
            {
                string op = Args.GetValueOrDefault("op") ?? string.Empty;
                if (op == "split")
                {
                    return Exact("op", "armyId", "units", "x", "y") &&
                           PositiveId("armyId", out _) &&
                           CanonicalUnits("units") &&
                           CanonicalInt("x", out _) &&
                           CanonicalInt("y", out _);
                }
                if (op == "merge")
                {
                    return Exact("op", "armyId", "targetArmyId", "units") &&
                           PositiveId("armyId", out ulong src) &&
                           PositiveId("targetArmyId", out ulong dst) &&
                           src != dst &&
                           CanonicalUnits("units");
                }
                return false;
            }

            case "pick_tenet":
                if (Exact("tenet")) return SafeToken("tenet");
                if (Exact("tenet", "religionAffinity"))
                    return SafeToken("tenet") && SafeToken("religionAffinity");
                return false;

            case "adopt_religion":
                return Exact("religionId") && CanonicalInt("religionId", out _);

            default:
                return false;
        }
    }

    private bool IsStage3BattleCommandSelection()
    {
        bool Only(params string[] keys) => keys.Length == Args.Count && keys.All(Args.ContainsKey);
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
        bool PositiveCanonicalInt(string key) =>
            Args.TryGetValue(key, out var raw) &&
            int.TryParse(raw, NumberStyles.None, CultureInfo.InvariantCulture, out int v) &&
            v >= 1 &&
            v.ToString(CultureInfo.InvariantCulture) == raw;

        if (Tool != "battle_command" || !PositiveId("battleId")) return false;
        return Args.GetValueOrDefault("action") switch
        {
            "surrender" => Only("battleId", "action"),
            "ack" => AllowBattleAck && Only("battleId", "action"),
            "end_unit" or "deploy_reserve" => Only("battleId", "action", "battleUnitId") && PositiveId("battleUnitId"),
            "reorder_reserve" =>
                Only("battleId", "action", "battleUnitId", "position") &&
                PositiveId("battleUnitId") && PositiveCanonicalInt("position"),
            "move_unit" or "attack_unit" or "swap_units" or "attack_district" =>
                Only("battleId", "action", "battleUnitId", "x", "y") &&
                PositiveId("battleUnitId") && CanonicalInt("x") && CanonicalInt("y"),
            "move_attack" or "move_attack_district" =>
                (Only("battleId", "action", "battleUnitId", "x", "y") ||
                 (Only("battleId", "action", "battleUnitId", "x", "y", "penultimateTileIndex") &&
                  CanonicalInt("penultimateTileIndex"))) &&
                PositiveId("battleUnitId") && CanonicalInt("x") && CanonicalInt("y"),
            _ => false
        };
    }

    private bool SameStage3BattleChoice(GameActionCommandDto command, string action) => action switch
    {
        "surrender" => command.Parameters.Count == 1 && command.ActionType == "battle_surrender",
        "ack" => command.Parameters.Count == 1 && command.ActionType == "acknowledge_battle_result",
        "move_unit" or "attack_unit" or "move_attack" or "swap_units" or "attack_district" or
        "move_attack_district" or "deploy_reserve" or "reorder_reserve" or "end_unit" =>
            command.ActionType == "battle_tactical" &&
            command.Parameters.GetValueOrDefault("operation") == action &&
            command.Parameters.GetValueOrDefault("battleUnitGuid") == Args.GetValueOrDefault("battleUnitId"),
        _ => false
    };
}
