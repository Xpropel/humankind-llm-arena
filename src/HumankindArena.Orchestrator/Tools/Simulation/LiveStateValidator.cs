using System.Diagnostics;
using System.Globalization;
using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator.Tools;

public sealed partial class SimulationOrderToolHandler
{
    private static bool WrongArmyScope(string tool,EmpireCompleteHumanView view,ToolSessionContext ctx) =>
        tool is "army_cursor_order" or "move_army" or "army_upkeep" or "army_action" &&
        (view.Meta.EmpireIndex!=ctx.EmpireIndex || view.Meta.Turn!=ctx.Turn);

    internal static string? ValidateAgainstLiveState(GameActionCommandDto cmd, EmpireCompleteHumanView view)
    {
        var p = cmd.Parameters;
        string act = cmd.ActionType.ToLowerInvariant();
        int worldW = Math.Max(1, view.Meta.WorldWidth);
        if (IsMapPing(act))return CheckMapPing(cmd,view);
        if(act=="cut_forest" && ForestTileMismatch(cmd,view) is {} mismatch)return mismatch;
        if(act is "change_army_awake_state" or "further_actions")
            return !SameReadySelection(cmd,view) ? "ERROR [ArmyStateChanged] Refresh the current army actions." : null;
        if(act=="army_cursor_order")
            return ArmyCursorCommands.Bound(cmd,view)==null
                ? "ERROR [CursorSelection] The army, roster, destination, selected units or recipient changed." : null;
        return ValidateSettlementAndEconomy(cmd, view, p, act, worldW)
            ?? ValidateMilitaryAndSociety(cmd, view, p, act, worldW)
            ?? ValidateSpawnAndCulture(cmd, view, p, act, worldW);
    }
}
