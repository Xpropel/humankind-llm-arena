namespace HumankindArena.CliHost;

public static partial class ActionAvailabilityEvaluator
{
    /// <summary>
    /// Exact Zone A fixed always-on HUD tool palette. Any tool outside this set and not
    /// explicitly handled in <see cref="EvaluateToolAvailability"/> fails closed as
    /// <c>UnregisteredDynamicTool</c>.
    /// </summary>
    private static readonly HashSet<string> FixedAlwaysAvailableTools = new(StringComparer.OrdinalIgnoreCase)
    {
        "view_panel",
        "read_manual",
        "map_atlas",
        "map_city",
        "map_hex",
        "map_pins",
        "map_route",
        "battle_preview",
        "inspect_definition",
        "save_notes",
        "send_feedback",
        "end_turn"
    };
}
