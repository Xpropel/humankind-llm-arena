using System.Text;
using HumankindArena.Contracts;

namespace HumankindArena.CliHost;

public static partial class EnginePanelInspector
{
    private static void AppendCurrentEraChoice(StringBuilder stringBuilder,EmpireCompleteHumanView view2)
    {
        if (TryGetNextFactionChoicePanelState(view2, out _, out bool factionChoiceConfirmed, out _))
        {
            string pendingCultureLine = FormatPendingCultureConfirmationPanelLine(view2);
            if (pendingCultureLine.Length > 0)
            {
                stringBuilder.AppendLine(pendingCultureLine);
            }
            else if (LiveEraReadout.Current(view2))
            {
                string observed=LiveEraReadout.Transition(view2);
                if (observed.Length>0) stringBuilder.AppendLine("- "+observed);
            }
            else if (factionChoiceConfirmed)
            {
                string nextCult = !string.IsNullOrWhiteSpace(view2.EraAndCulture.NextFactionName)
                    ? OfficialEnglishLocalization.FormatDefinitionLabel(null, view2.EraAndCulture.NextFactionName)
                    : $"Era {view2.EraAndCulture.CurrentEraIndex + 1}";
                string eraTail = view2.EraAndCulture.CurrentEraIndex == 0
                    ? "— Era 1 `upgrade_outpost` (Outpost->City) and City Construction Queues unlock at the start of next turn."
                    : $"— next-Era technologies (`LockedByEra`) and Era {view2.EraAndCulture.CurrentEraIndex + 1} unlocks apply at the start of next turn.";
                stringBuilder.AppendLine($"- **Pending Era Transition (Effective at Turn End)**: Era `{view2.EraAndCulture.CurrentEraIndex} -> {view2.EraAndCulture.CurrentEraIndex + 1}` as **{nextCult}** is confirmed and resolves at `end_turn` {eraTail}");
            }
        }
    }
}
