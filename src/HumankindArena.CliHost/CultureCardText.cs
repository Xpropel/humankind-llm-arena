using HumankindArena.Contracts;

namespace HumankindArena.CliHost;

// A faction key cannot identify a particular legacy trait, quarter or unit.
// Localized public definitions may enrich only keys actually listed by the game.
public static class CultureCardText
{
    // Compare both readings from this seat. A pending ID can outlive a
    // temporarily missing gallery but must not be inferred from its label.
    public static string? Selected(EraAndCultureState? era)
    {
        var row=era?.NextFactionChoice;
        return era?.HasChosenNextFaction==true && row?.IsChosen==true &&
            !string.IsNullOrWhiteSpace(row.NextFactionName) && row.NextFactionName==era.NextFactionName &&
            row.IsConfirmed==era.IsNextFactionConfirmed ? row.NextFactionName : null;
    }

    public static string Title(CultureDefinitionReference card)
    {
        if (!string.IsNullOrWhiteSpace(card.LocalizedName)) return card.LocalizedName;
        if (string.IsNullOrWhiteSpace(card.DefinitionName)) return "?";
        return OfficialEnglishLocalization.ResolveOfficialTitle(card.DefinitionName) ?? card.DefinitionName;
    }

    public static string? Description(CultureDefinitionReference card, int limit, bool allowLegacyDb = true)
    {
        if (!string.IsNullOrWhiteSpace(card.StaticDescription)) return card.StaticDescription;
        if (string.IsNullOrWhiteSpace(card.DefinitionName)) return null;
        return allowLegacyDb
            ? OfficialEnglishLocalization.ResolveOfficialDescription(card.DefinitionName, limit)
            : OfficialEnglishLocalization.ResolveOfficialLocalizationText(card.DefinitionName, limit);
    }

    public static string Summary(CultureDefinitionReference card, bool allowLegacyDb = true)
    {
        string? text=Description(card,360,allowLegacyDb);
        return Title(card)+(string.IsNullOrWhiteSpace(text)?"":" ("+text+")");
    }
}
