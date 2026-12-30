using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;
using System.Globalization;

namespace HumankindArena.Orchestrator.Tools;

internal static partial class DefinitionInspectFormatter
{
    // An instance GUID describes a current unit. A future card is a separate
    // lookup. Never retry it silently or reveal an unknown unit's existence.
    private static (DefinitionInspectionRequestDto? Request, string? Error, string ErrorCode) UnitContextFailure(
        Dictionary<string, string> args, EmpireCompleteHumanView view, string target)
    {
        const string common = "ERROR [ContextNotOwned]: select a matching unit from your current military roster.";
        if (view?.Meta is not { IsAlive: true, SandboxFrame: >= 0 } meta || view.UnavailableSections?.Count != 0 ||
            args.Keys.Any(k => k is not ("definitionType" or "definitionName" or "contextArmyId" or "contextUnitId" or "maxLines")) ||
            args.GetValueOrDefault("definitionName") != target || !PriorQueueRow.Identifier(target) ||
            !ulong.TryParse(args.GetValueOrDefault("contextUnitId"), NumberStyles.None, CultureInfo.InvariantCulture, out var id) ||
            args["contextUnitId"] != id.ToString(CultureInfo.InvariantCulture) ||
            !ViewerUnitFacts.TryLocate(view, id, out var army, out var unit) ||
            FieldIdentity.Army(view, army.ArmyGuid) != army || army.OwnCondition?.OwnRosterVerified != true ||
            army.Units == null || army.Units.Count != army.UnitsTotalCount ||
            (args.TryGetValue("contextArmyId", out var owner) && owner != army.ArmyGuid.ToString(CultureInfo.InvariantCulture)) ||
            unit.HasUpgrade != true || unit.UpgradeDefinitionName != target || !PriorQueueRow.Identifier(unit.DefinitionName) ||
            string.Equals(unit.DefinitionName, target, StringComparison.OrdinalIgnoreCase))
            return (null, common, "ContextNotOwned");

        foreach (var member in army.Units)
            if (member?.UnitGuid is not ulong key || !ViewerUnitFacts.TryLocate(view, key, out var stack, out var row) ||
                stack != army || row != member || !PriorQueueRow.Identifier(member.DefinitionName))
                return (null, common, "ContextNotOwned");

        return (null, $"ERROR [UpgradeTargetContext] At F{meta.SandboxFrame}, unit {id} is {unit.DefinitionName}. " +
            $"{target} is its listed upgrade target. For the base card use " +
            $"inspect_definition(definitionType=\"unit\", definitionName=\"{target}\") without contextArmyId or contextUnitId. " +
            $"For current effects use definitionName=\"{unit.DefinitionName}\", contextArmyId=\"{army.ArmyGuid}\", contextUnitId=\"{id}\". " +
            "Check current eligibility on the military panel. No order was sent.", "UpgradeTargetContext");
    }
}
