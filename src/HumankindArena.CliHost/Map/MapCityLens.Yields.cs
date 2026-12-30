using HumankindArena.Contracts;

namespace HumankindArena.CliHost;

public static partial class LiveMapDatabase
{
    public static string FormatFimsCompact(FimsDto? f)
    {
        if (f == null) return "Unknown";
        var parts = new List<string>(6);
        if (f.Food is >0 or <0) parts.Add($"F:{f.Food:+0.###;-0.###}");
        if (f.Industry is >0 or <0) parts.Add($"I:{f.Industry:+0.###;-0.###}");
        if (f.Money is >0 or <0) parts.Add($"M:{f.Money:+0.###;-0.###}");
        if (f.Science is >0 or <0) parts.Add($"S:{f.Science:+0.###;-0.###}");
        if (f.Influence is >0 or <0) parts.Add($"Inf:{f.Influence:+0.###;-0.###}");
        if (f.Faith is >0 or <0) parts.Add($"Fa:{f.Faith:+0.###;-0.###}");
        if (f.StealthDetection is >0 or <0) parts.Add($"StealthDetection:{f.StealthDetection:+0.###;-0.###}");
        if (parts.Count > 0) return string.Join(", ", parts);
        if (f.Food == 0 && f.Industry == 0 && f.Money == 0 && f.Science == 0 && f.Faith == 0)
            return "0";
        // A partial reading cannot establish zero for the whole vector.
        if (f.Food == 0) parts.Add("F:0");
        if (f.Industry == 0) parts.Add("I:0");
        if (f.Money == 0) parts.Add("M:0");
        if (f.Science == 0) parts.Add("S:0");
        if (f.Faith == 0) parts.Add("Fa:0");
        if (f.Influence == 0) parts.Add("Inf:0");
        return parts.Count > 0 ? string.Join(", ", parts) : "Unknown";
    }

    public static bool HasUsableEngineBreakdown(DistrictPlacementOptionDto? opt)
    {
        if (opt == null || !opt.HasExactEngineBreakdown || opt.SettlementGain == null) return false;
        return opt.OverallFims != null || HasAnyNonZeroFimsOrStability(opt.SettlementGain) ||
               HasAnyNonZeroFimsOrStability(opt.ExploitationGain) ||
               HasAnyNonZeroFimsOrStability(opt.SynergyOnDistrictGain) ||
               HasAnyNonZeroFimsOrStability(opt.SynergyOnNeighbourGain);
    }

    /// <summary>
    /// True for v0.6.17+ seat-safe hydrated placement breakdowns carrying
    /// <see cref="DistrictPlacementOptionDto.BreakdownDistrictGain"/> (distinct from legacy desktop net-delta
    /// <see cref="DistrictPlacementOptionDto.SettlementGain"/>).
    /// </summary>
    public static bool HasSeatSafeComponentBreakdown(DistrictPlacementOptionDto? opt)
    {
        if (opt == null || !opt.HasExactEngineBreakdown || opt.BreakdownDistrictGain == null) return false;
        if (opt.BreakdownRequestStatus != null && opt.BreakdownRequestStatus != "Completed") return false;
        if (opt.BreakdownFailureFlags is not (null or "None")) return false;
        return true;
    }

    public static string FormatSeatSafeComponentBreakdown(DistrictPlacementOptionDto opt, bool compact = false)
    {
        var parts = new List<string>(6);
        if (opt.NativeNetDelta != null)
            parts.Add($"EngineNetDelta:[{FormatFimsWithStability(opt.NativeNetDelta, alwaysShowStability: true)}]");
        if (!compact && opt.NativeExistingSiteFims != null)
            parts.Add($"ExistingSite:[{FormatFimsWithStability(opt.NativeExistingSiteFims)}]");
        parts.Add($"DistrictGain:[{FormatFimsWithStability(opt.BreakdownDistrictGain)}]");
        if (opt.ExploitationGain != null)
            parts.Add($"Exploit:[{FormatFimsWithStability(opt.ExploitationGain)}]");
        if (opt.SynergyOnDistrictGain != null)
            parts.Add($"DistrictSynergy:[{FormatFimsWithStability(opt.SynergyOnDistrictGain)}]");
        if (opt.SynergyOnNeighbourGain != null)
            parts.Add($"NeighbourSynergy:[{FormatFimsWithStability(opt.SynergyOnNeighbourGain)}]");
        return compact
            ? string.Join(", ", parts)
            : $"EngineComponents: {string.Join(", ", parts)}";
    }

    public static string FormatNativePreviewDelta(DistrictPlacementOptionDto opt, FimsDto? fallbackRaw = null)
    {
        string delta = $"EngineNetDelta: [{FormatFimsWithStability(opt.NativeNetDelta, alwaysShowStability: true)}]";
        if (opt.NativeExistingSiteFims != null)
            delta += $" (ExistingSite:[{FormatFimsWithStability(opt.NativeExistingSiteFims)}])";
        return $"{delta} | TileRawEndowment: [{FormatFimsCompact(opt.RawTileFims ?? fallbackRaw)}]";
    }

    public static bool HasAnyNonZeroFimsOrStability(FimsDto? f)
    {
        if (f == null) return false;
        return f.Food is >0 or <0 || f.Industry is >0 or <0 ||
               f.Money is >0 or <0 || f.Science is >0 or <0 ||
               f.Influence is >0 or <0 || f.Faith is >0 or <0 ||
               f.Stability is >0 or <0 || f.StealthDetection is >0 or <0;
    }

    public static string FormatFimsWithStability(FimsDto? f, bool alwaysShowStability = false)
    {
        if (f == null) return "Unknown";
        string core = FormatFimsCompact(f);
        if (f.Stability is >0 or <0)
            return core is "0" or "Unknown" ? $"Stab:{f.Stability:+0.###;-0.###}" : $"{core}, Stab:{f.Stability:+0.###;-0.###}";
        if (alwaysShowStability)
        {
            string text = f.Stability.HasValue ? "Stab:0" : "Stab:Unknown";
            return core is "0" or "Unknown" ? text : $"{core}, {text}";
        }
        return core;
    }

    public const string OverbuildSignClarityNote =
        "*Overbuild note*: `Loses:` shows the replaced district's current signed yields (replacing a negative `Stab:-X` district removes that penalty, gaining `+X` Stability).";

    public static bool HasOverbuildLossData(DistrictPlacementOptionDto? opt, bool pollutionDisabled = false) =>
        opt != null && (opt.OverbuiltDistrictLostFims != null ||
                        opt.OverbuiltDistrictLostFoodNetExact.HasValue ||
                        opt.OverbuiltDistrictLostIndustryNetExact.HasValue ||
                        opt.OverbuiltDistrictLostMoneyNetExact.HasValue ||
                        opt.OverbuiltDistrictLostScienceNetExact.HasValue ||
                        opt.OverbuiltDistrictLostInfluenceNetExact.HasValue ||
                        opt.OverbuiltDistrictLostFaithNetExact.HasValue ||
                        opt.OverbuiltDistrictLostPublicOrderNetExact.HasValue ||
                        (!pollutionDisabled && opt.OverbuiltDistrictLostPollutionNetExact.HasValue) ||
                        opt.OverbuiltDistrictLostFortificationBonusExact.HasValue ||
                        opt.OverbuiltDistrictLostStealthDetectionExact.HasValue);

    public static string FormatOverbuildLossMetrics(DistrictPlacementOptionDto? opt, bool pollutionDisabled = false)
    {
        if (!HasOverbuildLossData(opt, pollutionDisabled)) return string.Empty;
        var f = opt!.OverbuiltDistrictLostFims;
        var parts = new List<string>(10);
        bool anyZeroObserved = false;

        void AddSignedFloat(string key, float? v)
        {
            if (!v.HasValue) return;
            if (v.Value != 0f) parts.Add($"{key}:{v.Value:+0.###;-0.###}");
            else anyZeroObserved = true;
        }
        void AddSignedDecOrFloat(string key, decimal? exact, float? raw)
        {
            if (exact.HasValue)
            {
                if (exact.Value != 0m) parts.Add($"{key}:{exact.Value.ToString("+0.###;-0.###", System.Globalization.CultureInfo.InvariantCulture)}");
                else anyZeroObserved = true;
                return;
            }
            AddSignedFloat(key, raw);
        }
        void AddPlainDecOrFloat(string key, decimal? exact, float? raw)
        {
            if (exact.HasValue)
            {
                if (exact.Value != 0m) parts.Add($"{key}:{exact.Value.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture)}");
                else anyZeroObserved = true;
                return;
            }
            if (raw.HasValue)
            {
                if (raw.Value != 0f) parts.Add($"{key}:{raw.Value:0.###}");
                else anyZeroObserved = true;
            }
        }

        AddSignedDecOrFloat("F", opt.OverbuiltDistrictLostFoodNetExact, f?.Food);
        AddSignedDecOrFloat("I", opt.OverbuiltDistrictLostIndustryNetExact, f?.Industry);
        AddSignedDecOrFloat("M", opt.OverbuiltDistrictLostMoneyNetExact, f?.Money);
        AddSignedDecOrFloat("S", opt.OverbuiltDistrictLostScienceNetExact, f?.Science);
        AddSignedDecOrFloat("Inf", opt.OverbuiltDistrictLostInfluenceNetExact, f?.Influence);
        AddSignedDecOrFloat("Fa", opt.OverbuiltDistrictLostFaithNetExact, f?.Faith);
        AddSignedDecOrFloat("Stab", opt.OverbuiltDistrictLostPublicOrderNetExact, f?.Stability);
        if (!pollutionDisabled)
            AddSignedDecOrFloat("Poll", opt.OverbuiltDistrictLostPollutionNetExact, f?.Pollution);
        AddPlainDecOrFloat("Fort", opt.OverbuiltDistrictLostFortificationBonusExact, null);
        AddPlainDecOrFloat("StealthDet", opt.OverbuiltDistrictLostStealthDetectionExact, f?.StealthDetection);

        if (parts.Count > 0) return string.Join(", ", parts);
        return anyZeroObserved ? "0" : string.Empty;
    }

    public static string FormatOverbuildLossTag(DistrictPlacementOptionDto? opt, DistrictCompleteState? existingBuilt = null, bool pollutionDisabled = false)
    {
        string? defName = !string.IsNullOrWhiteSpace(opt?.OverbuiltDistrictDefinitionName)
            ? opt!.OverbuiltDistrictDefinitionName
            : existingBuilt?.DefinitionName;
        string? title = !string.IsNullOrWhiteSpace(defName)
            ? (OfficialEnglishLocalization.ResolveOfficialTitle(defName, existingBuilt?.LocalizedName) ?? defName)
            : null;
        string prefix = !string.IsNullOrWhiteSpace(title) ? $"ReplacesBuilt:{title}" : "ReplacesBuilt";

        string lost = FormatOverbuildLossMetrics(opt, pollutionDisabled);
        if (!string.IsNullOrEmpty(lost))
            return $"{prefix}(Loses:{lost})";

        if (existingBuilt != null)
        {
            string liveOut = FormatFimsCompact(existingBuilt.Yields);
            if (!string.Equals(liveOut, "Unknown", StringComparison.Ordinal))
                return $"{prefix}(LiveOut:{liveOut})";
        }
        return prefix;
    }

    public static string FormatOverbuildLossForPlacementSurvey(DistrictPlacementOptionDto? opt, DistrictCompleteState? existingBuilt = null, bool pollutionDisabled = false)
    {
        if (opt == null) return string.Empty;
        string tag = FormatOverbuildLossTag(opt, existingBuilt, pollutionDisabled);
        if (HasUsableEngineBreakdown(opt))
            return $"{tag} | NetDelta:[{FormatFimsWithStability(opt.SettlementGain)}]";
        if (HasSeatSafeComponentBreakdown(opt))
            return $"{tag} | {FormatSeatSafeComponentBreakdown(opt, compact: true)}";
        return tag;
    }

    public static string FormatAirfieldOccupiedSiloWarning(
        EmpireCompleteHumanView? view,
        string? previewDefinitionName,
        DistrictCompleteState? existingBuilt)
    {
        if (view?.Military?.OwnSquadrons == null || existingBuilt == null || existingBuilt.TileIndex < 0)
            return string.Empty;
        if (!string.Equals(previewDefinitionName?.Trim(), "Extension_Base_Airfield", StringComparison.OrdinalIgnoreCase))
            return string.Empty;
        if (view.Meta == null || view.Meta.EmpireIndex < 0)
            return string.Empty;
        int seat = view.Meta.EmpireIndex;
        bool isSilo = string.Equals(existingBuilt.DefinitionName?.Trim(), "Extension_Base_MissileSilo", StringComparison.OrdinalIgnoreCase) ||
                      (view.Military.MissileSiloTileIndices != null && view.Military.MissileSiloTileIndices.Contains(existingBuilt.TileIndex));
        if (!isSilo)
            return string.Empty;
        bool occupiedByOwnSquadron = view.Military.OwnSquadrons.Any(sq =>
            sq != null && sq.OwnerEmpireIndex == seat && sq.TileIndex == existingBuilt.TileIndex);
        return occupiedByOwnSquadron ? " [occupied silo — would replace missile silo!]" : string.Empty;
    }
}
