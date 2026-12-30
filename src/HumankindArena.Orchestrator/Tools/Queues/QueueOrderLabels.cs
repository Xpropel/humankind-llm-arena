using System.Globalization;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator.Tools;

public sealed partial class EditableQueueToolHandler
{
    private static string OrderItemLabel(GameActionCommandDto order, EmpireCompleteHumanView view)
    {
        var p = order.Parameters;
        if (p.TryGetValue("technologyName", out string? tech) && !string.IsNullOrEmpty(tech)) return tech;
        if (p.TryGetValue("constructibleName", out string? item) && !string.IsNullOrEmpty(item))
            return int.TryParse(p.GetValueOrDefault("tileIndex"), NumberStyles.None, CultureInfo.InvariantCulture, out int t) &&
                   view.Meta.WorldWidth is > 0 && t / view.Meta.WorldWidth < view.Meta.WorldHeight
                ? $"{item} ({t % view.Meta.WorldWidth},{t / view.Meta.WorldWidth})"
                : item;
        return order.ActionType;
    }
}
