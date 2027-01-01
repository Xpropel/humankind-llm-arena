using System.Text.Json;
using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator;

public static partial class TurnToolCatalog
{
    private static Dictionary<string,object> ArmyCursorArgs(bool submit)
    {
        var p=new Dictionary<string,object>{
            ["armyId"]=Prop("string","Own armyId."),
            ["units"]=Prop("string","CSV. Move leaves 1+. Transfer any or all. Others need all."),
            ["cursor"]=Prop("string","Choose a different LiveVisible tile. "+string.Join("|",Tools.ArmyCursorCommands.Choices)+
                ". StealTerritory cannot target the army's own tile. For current-tile annexation check view_panel(tab=\"cultures\")."),
            ["targetArmyId"]=Prop("string","Receiving own armyId (Transfer only)."),
            ["x"]=Prop("integer","Visible dest x."), ["y"]=Prop("integer","Visible dest y."),
            ["penultimate"]=Prop("integer","Approach tileIndex. Omit or -1 for auto, else visible next to destination."),
            ["ranged"]=Prop("boolean","Omit or set false (legacy).")
        };
        if(submit)p["acceptConditions"]=Prop("string","Exact PathArmyActionConditionFlags from preview ('|' joined or None).");
        return p;
    }

    private static void AddMilitaryAndCombatTools(List<ToolSpec> list)
    {
        list.AddRange(new[]
        {
            Make("army_cursor_preview", isFixed: false, ToolCardinalityKind.ReadOnlyInspection, maxCalls: int.MaxValue, "", "",
                "Preview world cursor to a visible cell (Move splits subset; Transfer merges into targetArmyId; others need full roster). A movement ratio is share of turn allowance; Per-step MP spent is unavailable. No orders.",
                ArmyCursorArgs(false),required:new[]{"armyId","units","cursor","x","y"}),

            Make("army_cursor_order", isFixed: false, ToolCardinalityKind.RepeatableEditable, maxCalls: int.MaxValue, "", "",
                "Submit combined order matching army_cursor_preview & acceptConditions (1-step split/merge: army_transfer).",
                ArmyCursorArgs(true),required:new[]{"armyId","units","cursor","x","y","acceptConditions"}),

            Make("move_army", isFixed: false, ToolCardinalityKind.RepeatableEditable, maxCalls: 18, "", "",
                "Move whole army. Check tile, active GoTo and remaining MP after movement.",
                new()
                {
                    ["maxTurns"] = Prop("integer", "Positive search limit. Arrival can be later."),
                    ["forcedPenultimateTile"] = Prop("integer", "LiveVisible tile index just before goal."),
                    ["acceptFriendlyAtDestination"] = Prop("boolean", "A plain move_army (OrderGoTo) rejects stopping on any occupied own army tile. Use army_transfer to merge."),
                    ["acceptHostileAtDestination"] = Prop("boolean", "Pathfinding only. No attack or stop on an army."),
                    ["oneStepBeforeDestinationMustBeStoppable"] = Prop("boolean", "Require stoppable penultimate hex."),
                    ["lastTransitionShouldNotEmbarkOrDisembark"] = Prop("boolean", "Forbid embark change on arrival."),
                    ["acceptDirectTransition"] = Prop("boolean", "Allow direct transition."),
                    ["armyId"] = Prop("string", "Own army ID. MP and menu access do not prove a route."),
                    ["x"] = Prop("integer", "Dest x."),
                    ["y"] = Prop("integer", "Dest y.")
                }, required: new[] { "armyId", "x", "y", "maxTurns" },
                menuDescription: "Move whole army. Split dependent moves across replies. Check tile, GoTo, MP."),

            Make("auto_explore", isFixed: false, ToolCardinalityKind.RepeatableEditable, maxCalls: 8, "armyId", "enabled",
                "Set auto-scouting on an owned army. Check AutoExplore after a manual move. An unchanged setting is read only, except enabling can wake a sleeping army.",
                new()
                {
                    ["armyId"] = Prop("string", "Numeric armyId."),
                    ["enabled"] = Prop("boolean", "true or false.")
                },
                required: new[] { "armyId", "enabled" }),

            Make("attack", isFixed: false, ToolCardinalityKind.RepeatableEditable, maxCalls: 8, "", "",
                "Engage visible targetId (enemy army or DefenderGuid from battle_preview). direct needs useInstantResolve; move needs maxTurns.",
                new()
                {
                    ["maxTurns"] = Prop("integer", "Positive turn horizon (move)."),
                    ["forcedPenultimateTile"] = Prop("integer", "Optional penultimate tile index."),
                    ["acceptFriendlyAtDestination"] = Prop("boolean", "Pathfinding option only (not a stop-on-friendly override for plain OrderGoTo)."),
                    ["acceptHostileAtDestination"] = Prop("boolean", "Allow foreign/ally at destination in pathfinding. Omit for cursor default. Check battle_preview."),
                    ["oneStepBeforeDestinationMustBeStoppable"] = Prop("boolean", "Require stoppable penultimate hex."),
                    ["lastTransitionShouldNotEmbarkOrDisembark"] = Prop("boolean", "Forbid embark change on arrival."),
                    ["acceptDirectTransition"] = Prop("boolean", "Allow direct transition."),
                    // Live narrowing: DynamicActionSchemaPersonalizer.EnrichAttack (own unlocked armies' MovementRatio vs adjacent LiveVisible foreign army/district targets; fails open to both if ambiguous).
                    ["mode"] = PropEnum("string", "direct or move.", new[] { "direct", "move" }),
                    ["useInstantResolve"] = Prop("boolean", "Required for direct (false in manual battles); omit for move."),
                    ["armyId"] = Prop("string", "Attacking armyId."),
                    ["targetId"] = Prop("string", "Exact enemy armyId or DefenderGuid."),
                    ["x"] = Prop("integer", "Optional target x."),
                    ["y"] = Prop("integer", "Optional target y.")
                },
                required: new[] { "armyId", "mode", "targetId" }),

            Make("army_transfer", isFixed: false, ToolCardinalityKind.RepeatableEditable, maxCalls: 8, "", "",
                "Split units csv to adjacent (x,y) or merge into adjacent targetArmyId (each unit needs >0 MP).",
                new()
                {
                    // Live narrowing: DynamicActionSchemaPersonalizer.EnrichArmyTransfer (own unlocked armies with >=2 units & >0 MP for split; same-tile/adjacent own army pairs for merge; fails open if empty/ambiguous).
                    ["op"] = PropEnum("string", "Transfer op.", new[] { "split", "merge" }),
                    ["armyId"] = Prop("string", "Source armyId."),
                    ["units"] = Prop("string", "Unit GUIDs csv."),
                    ["x"] = Prop("integer", "Adjacent x (split)."),
                    ["y"] = Prop("integer", "Adjacent y (split)."),
                    ["targetArmyId"] = Prop("string", "Adjacent receiving armyId (merge).")
                },
                required: new[] { "op", "armyId", "units" }),

            Make("army_upkeep", isFixed: false, ToolCardinalityKind.RepeatableEditable, maxCalls: 10, "", "",
                "Army/squadron ops (supply armyId, or squadronId for heal/upgrade; omit for continue_routes). heal/upgrade/disband need units (disband permanently removes units. Check city population and Money separately); ransack/cut_forest need stop+x,y. cut_forest works only on the army’s current tile. For a different tile check map_route, then move_cut_forest with x,y,maxTurns and no stop; settler_found/move_settler_found need 1 Settler unit from this army+x,y. settler_found requires the current tile; move_* need x,y+maxTurns; reinforce/move_reinforce need battleId; continue_routes needs armyIds.",
                new()
                {
                    ["op"] = Prop("string", "Army op: " + string.Join("|", DynamicActionSchemaPersonalizer.CanonicalArmyUpkeepOps) + "."),
                    ["maxTurns"] = Prop("integer", "Positive turn horizon (move_*)."),
                    ["forcedPenultimateTile"] = Prop("integer", "Optional penultimate tile index."),
                    ["acceptFriendlyAtDestination"] = Prop("boolean", "Pathfinding option only (not a stop-on-friendly override for plain OrderGoTo)."),
                    ["acceptHostileAtDestination"] = Prop("boolean", "Allow hostile at dest."),
                    ["oneStepBeforeDestinationMustBeStoppable"] = Prop("boolean", "Require stoppable penultimate hex."),
                    ["lastTransitionShouldNotEmbarkOrDisembark"] = Prop("boolean", "Forbid embark change on arrival."),
                    ["acceptDirectTransition"] = Prop("boolean", "Allow direct transition."),
                    ["stop"] = Prop("boolean", "ransack/cut_forest: false=start, true=stop. cut_forest always uses the current tile. Omit stop for move_cut_forest."),
                    ["armyId"] = Prop("string", "Target armyId."),
                    ["squadronId"] = Prop("string", "Own squadronId (heal/upgrade only)."),
                    ["units"] = Prop("string", "Unit ID(s) csv (1 for artillery_strike/settler)."),
                    ["awakeState"] = Prop("string", "For awake_state only: " + string.Join("|", DynamicActionSchemaPersonalizer.CanonicalAwakeStates) + "."),
                    ["armyIds"] = Prop("string", "For continue_routes only. Use the latest complete CanFurtherGoToAction CSV."),
                    ["upgradeNames"] = Prop("string", "Optional UpgradeTarget csv in unit order (upgrade)."),
                    ["x"] = Prop("integer", "Target x (omit for direct reinforce)."),
                    ["y"] = Prop("integer", "Target y."),
                    ["battleId"] = Prop("string", "Required for reinforce/move_reinforce.")
                },
                required: new[] { "op" }),

            Make("battle_command", isFixed: false, ToolCardinalityKind.RepeatableEditable, maxCalls: 32, "", "",
                "Act in participant battle (battle:<id>: phase/arena/battleUnitId). confirm=manual; instant/auto_deploy/ai set prefs (set_battle_ai_control is internal Bridge action; call battle_command(action=\"ai\")). Inspect battle:<id>:unit:<buId>:<x>:<y>[:approaches|:via:<x>:<y>]; one order & refresh.",
                new()
                {
                    ["battleId"] = Prop("string", "battleId."),
                    // Live narrowing: DynamicActionSchemaPersonalizer.EnrichBattleCommand (BattleViewerTurnDto + EnginePanelInspector.EvaluateLiveBattleDecision backed by Battle.BattleState, DepartmentOfBattles.ValidateOrderBattle*, Battle.GetRetreatFailureFlags).
                    ["action"] = PropEnum("string", "Listed phase action.", DynamicActionSchemaPersonalizer.CanonicalBattleActions),
                    ["enabled"] = Prop("boolean", "For ai/auto_deploy only."),
                    ["position"] = Prop("integer", "1-based reserve slot (reorder_reserve)."),
                    ["battleUnitId"] = Prop("string", "Own battleUnitId (unit orders)."),
                    ["x"] = Prop("integer", "Arena x."),
                    ["y"] = Prop("integer", "Arena y."),
                    ["penultimateTileIndex"] = Prop("integer", "Optional :via approach tile (move_attack*)."),
                },
                required: new[] { "battleId", "action" }),

            Make("siege_command", isFixed: false, ToolCardinalityKind.RepeatableEditable, maxCalls: 6, "", "",
                "Command a live siege (use listed role action; refresh panel after assault).",
                new()
                {
                    ["battleId"] = Prop("string", "Siege battleId."),
                    // Live narrowing: DynamicActionSchemaPersonalizer.EnrichSiegeCommand (SiegeSummaryDto.CanLaunchAssault/CanLaunchSortie/SiegeState/ViewerRole + EnginePanelInspector.EvaluateLiveSiegeDecision backed by Battle.CanEmpireLaunchAssault/CanEmpireLaunchSortie).
                    ["action"] = PropEnum("string", "Role action.", DynamicActionSchemaPersonalizer.CanonicalSiegeActions)
                },
                required: new[] { "battleId", "action" }),

            Make("acknowledge_report",isFixed:false,ToolCardinalityKind.OncePerTargetPerTurn,maxCalls:32,"reportId","",
                "Dismiss one listed report or battle pin from military reports.",
                new() { ["reportId"]=Prop("string","Exact reportId.") },
                required:new[]{"reportId"}),

            Make("air_command", isFixed: false, ToolCardinalityKind.RepeatableEditable, maxCalls: 12, "", "",
                "Command your squadron. Strikes need a LiveVisible world tile.",
                new()
                {
                    ["op"] = Prop("string", "Air op: " + string.Join("|", DynamicActionSchemaPersonalizer.CanonicalAirOps) + ". Examples use ability tags across squadrons."),
                    ["squadronId"] = Prop("string", "Own squadronId."),
                    ["units"] = Prop("string", "Unit IDs csv (1 for missile/nuclear; omit for full fly_to)."),
                    ["targetSquadronId"] = Prop("string", "Merge recipient (needs x,y)."),
                    ["x"] = Prop("integer", "Omit for patrol or disband."),
                    ["y"] = Prop("integer", "Omit for patrol or disband."),
                    ["enabled"] = Prop("boolean", "For patrol only.")
                },
                required: new[] { "op", "squadronId" }),

            Make("agent_action", isFixed: false, ToolCardinalityKind.RepeatableEditable, maxCalls: 8, "", "",
                "Execute own agent ability (check military operations panel).",
                new()
                {
                    ["op"] = Prop("string", "Agent op: " + string.Join("|", DynamicActionSchemaPersonalizer.CanonicalAgentOps) + "."),
                    ["armyId"] = Prop("string", "Own armyId."),
                    ["unitId"] = Prop("string", "Single own unitGuid (track/disorganize/decoy)."),
                    ["targetArmyId"] = Prop("string", "Visible foreign armyId at x,y (track/disorganize)."),
                    ["x"] = Prop("integer", "Target x."),
                    ["y"] = Prop("integer", "Target y."),
                    ["stop"] = Prop("boolean", "Ongoing ops: false=start, true=stop.")
                },
                required: new[] { "op", "armyId", "x", "y" }),

        });
    }
}
