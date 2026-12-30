using HumankindArena.Contracts;

namespace HumankindArena.CliHost;

public static partial class EnginePanelInspector
{
    private static readonly string[] CivicMechanicalMarkers =
    {
        "State Religion", "Atheism", "buy out", "Vassal", "Grievance", "Prohibits action", "Unlocks action",
        "Unlocks constructible", "Synergy on", "Settlement Synergy", "Authorizes trade", "Prevents the spread",
        "must be used to claim", "Holy Site", "Tenet", "War Support", "CostModifier"
    };

    private static bool IsMechanicalCivicEffectLine(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return false;
        if (text.Any(char.IsDigit) || text.IndexOfAny(new[] { '+', '%' }) >= 0) return true;
        foreach (string marker in CivicMechanicalMarkers)
            if (text.Contains(marker, StringComparison.Ordinal)) return true;
        return false;
    }

    private static bool ShouldKeepCivicInspectHint(CivicChoiceDto choice, bool hasMechanicalEffect, string? resolvedDesc)
    {
        if (!hasMechanicalEffect)
            return true;
        bool hasBridgeEffects = (choice.EffectLines != null && choice.EffectLines.Count > 0) ||
                                (choice.CostModifierLines != null && choice.CostModifierLines.Count > 0);
        return !hasBridgeEffects &&
               !string.IsNullOrWhiteSpace(resolvedDesc) &&
               resolvedDesc.Contains("Synergy on ", StringComparison.Ordinal);
    }

    public static string? ResolveMercuryDatabasesBundlePath() =>
        OfficialEnglishLocalization.ResolveMercuryDatabasesBundlePath();

    internal static bool IsPhysicalNonWonderHolySite(DistrictCompleteState? d, bool liveView)
    {
        if (d == null) return false;
        if (!string.IsNullOrWhiteSpace(d.ConstructibleType))
            return string.Equals(d.ConstructibleType.Trim(), "HolySite", StringComparison.OrdinalIgnoreCase);
        if (d.IsHolySite.HasValue)
        {
            if (!d.IsHolySite.Value) return false;
            bool isWonder = string.Equals(d.DistrictType, "ArtificialWonder", StringComparison.OrdinalIgnoreCase) ||
                            (!string.IsNullOrWhiteSpace(d.DefinitionName) &&
                             d.DefinitionName.StartsWith("Extension_ArtificialWonder_", StringComparison.OrdinalIgnoreCase));
            return !isWonder;
        }
        return !liveView &&
               !string.IsNullOrWhiteSpace(d.DefinitionName) &&
               d.DefinitionName.StartsWith("Extension_HolySite_", StringComparison.OrdinalIgnoreCase);
    }

    internal static bool IsPhysicalNonWonderHolySite(EmpireWideConstructionDto? ew, bool liveView)
    {
        if (ew == null) return false;
        if (!string.IsNullOrWhiteSpace(ew.ConstructibleType))
            return string.Equals(ew.ConstructibleType.Trim(), "HolySite", StringComparison.OrdinalIgnoreCase);
        if (ew.IsHolySite.HasValue)
        {
            if (!ew.IsHolySite.Value) return false;
            bool isWonder = !string.IsNullOrWhiteSpace(ew.DefinitionName) &&
                            ew.DefinitionName.StartsWith("Extension_ArtificialWonder_", StringComparison.OrdinalIgnoreCase);
            return !isWonder;
        }
        return !liveView &&
               !string.IsNullOrWhiteSpace(ew.DefinitionName) &&
               ew.DefinitionName.StartsWith("Extension_HolySite_", StringComparison.OrdinalIgnoreCase);
    }
}
