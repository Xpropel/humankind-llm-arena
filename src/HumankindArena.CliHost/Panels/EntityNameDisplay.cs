using System.Text.RegularExpressions;
using HumankindArena.Contracts;

namespace HumankindArena.CliHost;

/// <summary>
/// Safe display formatting for player-renamable entities (religions, gift assets, formations, veteran units).
/// Treats custom names as untrusted data via <see cref="MapIdentity.Name"/> while preserving stock English names
/// and non-Latin custom text (e.g. CJK) intact.
/// </summary>
internal static class EntityNameDisplay
{
    private static readonly Regex PlaceholderReligion = new(@"^%?Religion[_ ]?\d+$", RegexOptions.Compiled | RegexOptions.IgnoreCase);

    public static string ReligionName(string? raw, int religionIndex)
    {
        string fallback = $"Religion {religionIndex}";
        if (string.IsNullOrWhiteSpace(raw)) return fallback;
        string trimmed = raw.Trim();
        if (PlaceholderReligion.IsMatch(trimmed)) return fallback;
        // Stock localization keys (e.g. "Religion_Affinity_Shamanism" or "%ReligionName...") resolve via English table.
        if (trimmed.StartsWith('%') || trimmed.StartsWith("Religion_", StringComparison.OrdinalIgnoreCase))
        {
            string resolved = OfficialEnglishLocalization.ToPureEnglishName(trimmed, $"Religion_{religionIndex}");
            return MapIdentity.Name(resolved, fallback);
        }
        return MapIdentity.Name(trimmed, fallback);
    }

    public static string ReligionRenameTag(EmpireCompleteHumanView view, int religionIndex)
    {
        var choice = view?.RenameChoices?.FirstOrDefault(c =>
            c != null && c.Kind == "religion" && c.ReligionIndex == religionIndex && c.EntityGuid != 0);
        return choice == null ? string.Empty : $", entityId={choice.EntityGuid}";
    }

    public static string UnitCustomTag(UnitCompleteState? unit) =>
        string.IsNullOrWhiteSpace(unit?.CustomName) ? string.Empty : $" Name={MapIdentity.Name(unit.CustomName)}";
}
