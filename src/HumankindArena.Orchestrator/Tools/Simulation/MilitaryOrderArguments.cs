using System.Globalization;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator.Tools;

/// <summary>
/// A multi-operation tool has a wider schema than any one native order.
/// Check the player's actual selection before the translator drops extra fields.
/// </summary>
internal static class MilitaryOrderArguments
{
    internal static bool Handles(string tool) => tool.Trim().ToLowerInvariant() is
        "move_army" or "auto_explore" or "attack" or "army_transfer" or "army_upkeep" or
        "army_action" or "battle_command" or "siege_command" or "acknowledge_report" or
        "air_command" or "agent_action";

    internal static bool AutomationRequested(string name,Dictionary<string,string> args)
    {
        if (name=="attack")
            return args.ContainsKey("useInstantResolve") &&
                (!bool.TryParse(args.GetValueOrDefault("useInstantResolve"),out var instant) || instant);
        if (name!="battle_command")return false;
        string? op=args.GetValueOrDefault("action")?.Trim().ToLowerInvariant();
        return op=="instant" || op is "ai" or "auto_deploy" &&
            (!bool.TryParse(args.GetValueOrDefault("enabled"),out var enable) || enable);
    }

    // The coordinate reader checks that every supplied alias agrees.
    private static readonly string[] Position =
    {
        "x","y","column","row","targetX","targetY","tileIndex","targetTileIndex",
        "targetTile","destinationTileIndex","destinationTile"
    };

    internal static string? Check(string tool, Dictionary<string,string> args)
    {
        if (!Handles(tool)) return null;
        var allowed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        void Allow(params string[] names) => allowed.UnionWith(names);
        bool needsPosition=false, needsUnits=false, upkeepSquadronChoice=false;
        void Cell()
        {
            needsPosition=true;
            Allow(Position);
        }
        void SelectUnits()
        {
            needsUnits=true;
            Allow("units");
        }
        string Read(string key) => (args.GetValueOrDefault(key) ?? "").Trim().ToLowerInvariant();
        string op=Read("op");
        switch (tool)
        {
            case "move_army":
                Allow("armyId"); Cell(); Allow(PlayerRouteInput.Keys);
                break;
            case "auto_explore":
                Allow("armyId","enabled");
                break;
            case "attack":
                Allow("armyId","targetId","mode"); Allow(Position);
                if (Read("mode")=="move") Allow(PlayerRouteInput.Keys);
                else if (Read("mode")=="direct") Allow("useInstantResolve");
                else return "ERROR [MissingAttackMode] Choose direct or move.";
                break;
            case "army_transfer":
            case "army_upkeep":
            case "army_action":
                if(op=="continue_routes")
                {
                    if(tool!="army_upkeep" || !FieldOperationRules.TryUnits(args.GetValueOrDefault("armyIds"),out _))
                        return "ERROR [RouteSelection] List every current own formation marked CanFurtherGoToAction.";
                    Allow("op","armyIds");
                    break;
                }
                Allow("op","armyId");
                bool transfer=op is "split" or "merge";
                if (tool=="army_transfer" && !transfer || tool=="army_upkeep" && transfer)
                    return "ERROR [ArmyOperation] Use army_transfer for split or merge and army_upkeep for other actions.";
                upkeepSquadronChoice = tool=="army_upkeep" && op is "heal" or "upgrade";
                if (upkeepSquadronChoice) Allow("squadronId");
                switch (op)
                {
                    case "split": SelectUnits(); Cell(); break;
                    case "merge": SelectUnits(); Allow("targetArmyId","targetId"); break;
                    case "heal": case "disband": SelectUnits(); break;
                    case "upgrade": SelectUnits(); Allow("upgradeNames"); break;
                    case "cancel_move": case "cancel_annexation": break;
                    case "awake_state": Allow("awakeState"); break;
                    case "ransack": case "cut_forest": Cell(); Allow("stop"); break;
                    case "settler_found": case "artillery_strike": Cell(); SelectUnits(); break;
                    case "move_settler_found": Cell(); SelectUnits(); Allow(PlayerRouteInput.Keys); break;
                    case "move_cut_forest": Cell(); Allow(PlayerRouteInput.Keys); break;
                    case "airlift": Cell(); break;
                    case "reinforce": Allow("battleId"); break;
                    case "move_reinforce": Cell(); Allow("battleId"); Allow(PlayerRouteInput.Keys); break;
                    default: return "ERROR [InvalidArmyOp] Choose a listed army operation.";
                }
                break;
            case "battle_command":
                // The tactical translator also rejects fields unrelated to the selected phase or action.
                Allow("battleId","action","enabled","battleUnitId","x","y","penultimateTileIndex","position");
                break;
            case "siege_command": Allow("battleId","action"); break;
            case "acknowledge_report": Allow("reportId"); break;
            case "air_command":
                Allow("op","squadronId");
                switch (op)
                {
                    case "fly_to": Cell(); break;
                    case "patrol": SelectUnits(); Allow("enabled"); break;
                    case "disband": SelectUnits(); break;
                    case "merge": SelectUnits(); Cell(); Allow("targetSquadronId","targetId"); break;
                    case "split": case "air_strike": case "missile_strike": case "nuclear_strike":
                        SelectUnits(); Cell(); break;
                    default: return "ERROR [InvalidAirOp] Choose a listed air operation.";
                }
                break;
            case "agent_action":
                Allow("op","armyId"); Cell();
                switch (op)
                {
                    case "track_army": case "disorganize_army": Allow("unitId","targetArmyId"); break;
                    case "decoy": Allow("unitId"); break;
                    case "watch_city": case "manipulate_city": case "disrupt_district":
                    case "exploit_district": case "steal_trade": Allow("stop"); break;
                    default: return "ERROR [InvalidAgentOp] Choose a listed agent operation.";
                }
                break;
        }

        foreach (var key in args.Keys)
        {
            if (!allowed.Contains(key))
                return $"ERROR [UnexpectedMilitaryArgument] Remove unrelated parameter {key} for this operation.";
            if (string.IsNullOrWhiteSpace(args[key]))
                return $"ERROR [EmptyMilitaryArgument] Supply a value for {key} or omit it if optional.";
        }
        bool HasKey(string name) => args.Keys.Any(k => k.Equals(name, StringComparison.OrdinalIgnoreCase));
        if (upkeepSquadronChoice)
        {
            bool hasArmy = HasKey("armyId");
            bool hasSquadron = HasKey("squadronId");
            if (hasArmy == hasSquadron)
                return "ERROR [MilitarySelection] Supply exactly one of armyId or squadronId for this upkeep operation.";
        }
        // Only merge uses targetId as an alias. Both forms must agree, even when one is malformed.
        if (op=="merge" && !args.ContainsKey("targetId") &&
            !args.ContainsKey(tool=="air_command" ? "targetSquadronId" : "targetArmyId"))
            return "ERROR [MergeTarget] Select the receiving formation by ID.";
        foreach (string id in new[]{"armyId","squadronId","targetArmyId","targetSquadronId","targetId","battleId","unitId"})
        {
            if (!allowed.Contains(id) || tool=="attack" && id=="targetId" ||
                op=="merge" && id.StartsWith("target",StringComparison.Ordinal) && !args.ContainsKey(id) ||
                upkeepSquadronChoice && id is "armyId" or "squadronId" && !HasKey(id))continue;
            if (!ulong.TryParse(Read(id),NumberStyles.None,CultureInfo.InvariantCulture,out var n) || n==0)
                return $"ERROR [MilitarySelection] Choose an explicit {id} from the current player panel.";
        }
        if (needsUnits && !FieldOperationRules.TryUnits(args.GetValueOrDefault("units"),out _))
            return "ERROR [InvalidUnitIds] Supply a comma-separated list of distinct unit IDs from the selected formation.";
        if (needsPosition && !Position.Any(args.ContainsKey))
            return "ERROR [MissingCoordinates] Select the destination or target with x and y.";
        return null;
    }
}
