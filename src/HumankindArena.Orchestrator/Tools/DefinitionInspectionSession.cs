using System.Text;
using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator.Tools;

/// <summary>Read definitions through the current viewer's turn. Never combine results across viewers or turns.</summary>
internal static class DefinitionInspectionSession
{
    private const int MaxComparedChoices = 4;

    internal static bool MatchesView(DefinitionInspectionDto? result, EmpireCompleteHumanView view)
    {
        var m = view?.Meta;
        return m != null && result != null &&
            new DefinitionReadScope(m.EmpireIndex, m.GameId, m.LoadId, m.Turn, m.SandboxFrame).Accepts(result);
    }

    // A correct player and turn alone do not identify a card. A concurrent inspection can
    // involve a different choice, another city, or a different unit in the same army.
    internal static bool MatchesRequest(DefinitionInspectionRequestDto request, DefinitionInspectionDto result,
        EmpireCompleteHumanView view)
    {
        static bool Same(string? a, string? b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
        if (!MatchesView(result, view) || request.DefinitionType != result.DefinitionType ||
            string.IsNullOrWhiteSpace(request.DefinitionName)) return false;

        if (request.DefinitionType == DefinitionInspectionCodes.DefinitionTypeResource && result.Succeeded &&
            ResourceBinding(request.DefinitionName, view) is string bound)
        {
            if (bound.Length == 0 || !Same(bound, result.DefinitionName) || !string.IsNullOrEmpty(result.ResolvedFromParticipationName))
                return false;
        }
        else if (!Same(request.DefinitionName, result.DefinitionName))
        {
            if (!MatchesCanonicalDefinitionAlias(request, result, view))
                return false;
        }
        else if (!string.IsNullOrEmpty(result.ResolvedFromParticipationName)) return false;

        // Errors before resolution do not carry verified instance IDs or a resolved choice.
        if (!result.Succeeded)
            return string.IsNullOrEmpty(result.ContextCityId) && string.IsNullOrEmpty(result.ContextArmyId)
                && string.IsNullOrEmpty(result.ContextUnitId)
                && (string.IsNullOrEmpty(result.ChoiceName) || Same(result.ChoiceName, request.ChoiceName));

        if (request.DurationTurns is > 0 &&
            (request.DefinitionType != DefinitionInspectionCodes.DefinitionTypeStatus ||
             result.EffectiveDurationTurns != request.DurationTurns)) return false;
        if (result.Source != DefinitionInspectionCodes.SourceEngine || request.ContextTileIndex >= 0 ||
            !MatchesUnit(request, result, view)) return false;
        if (!string.IsNullOrEmpty(request.ContextCityId))
        {
            if (request.DefinitionType != DefinitionInspectionCodes.DefinitionTypeConstructible || result.CacheHit ||
                !ulong.TryParse(request.ContextCityId, out var id) || id == 0 ||
                !ulong.TryParse(result.ContextCityId, out var echoed) || id != echoed ||
                view.Settlements.Count(c => c.SettlementGuid == id) != 1) return false;
        }
        else if (!string.IsNullOrEmpty(result.ContextCityId)) return false;

        if (request.DefinitionType != DefinitionInspectionCodes.DefinitionTypeCivic)
        {
            if (!DefinitionInspectionCodes.SupportsChoiceName(request.DefinitionType))
                return string.IsNullOrEmpty(result.ChoiceName);
            if (string.IsNullOrWhiteSpace(request.ChoiceName))
                return true;
            return Same(request.ChoiceName, result.ChoiceName) ||
                   (!string.IsNullOrEmpty(result.ChoiceName) &&
                    result.ChoiceName.EndsWith(":" + request.ChoiceName.Trim(), StringComparison.OrdinalIgnoreCase));
        }
        if (!string.IsNullOrWhiteSpace(request.ChoiceName)) return Same(request.ChoiceName, result.ChoiceName);
        // Only a single-choice civic may resolve implicitly. Multi-choice comparisons send
        // explicit child requests and must never accept the effect lines of another child.
        var civic = view.CultureAndCivics.Civics.FirstOrDefault(c => Same(c.DefinitionName, request.DefinitionName));
        return civic?.Choices?.Count == 1 && Same(civic.Choices[0].Name, result.ChoiceName);
    }

    // SimulationEvaluator.Evaluate(RepeatableDefinition, output) receives no
    // settlement GUID. Keep the separate city-menu observation at its own frame.
    internal static string? CeremonyMenu(DefinitionInspectionDto result, EmpireCompleteHumanView view)
    {
        if (!result.Succeeded || result.CacheHit || result.Source != DefinitionInspectionCodes.SourceEngine ||
            result.DefinitionType != DefinitionInspectionCodes.DefinitionTypeConstructible ||
            !MatchesView(result,view) || !ulong.TryParse(result.ContextCityId,out var id) || id == 0) return null;
        var cities = view.Settlements.Where(c=>c?.SettlementGuid == id).Take(2).ToArray();
        if (cities.Length != 1) return null;
        var rows = cities[0].AvailableConstructions?.Where(c=>c?.DefinitionName == result.DefinitionName)
            .Take(2).ToArray();
        if (rows is not [{ Category: "Repeatable" } row] || row.ProviderEmpireIndex < -1 ||
            row.ProviderEmpireIndex >= 0 && !DiplomaticViewerRules.KnowsMajor(view.Meta,row.ProviderEmpireIndex)) return null;
        string line = $"City {id} menu at frame {view.Meta.SandboxFrame} | IsAvailable={row.IsAvailable}";
        if (!string.IsNullOrWhiteSpace(row.FailureFlags)) line += $" | FailureFlags={row.FailureFlags}";
        if (!string.IsNullOrWhiteSpace(row.FullFailureFlags) && row.FullFailureFlags != row.FailureFlags)
            line += $" | FullFailureFlags={row.FullFailureFlags}";
        return line + ". The engine shows the ceremony's definition effects. City yield changes are not evaluated here.";
    }

    private static bool MatchesCanonicalDefinitionAlias(DefinitionInspectionRequestDto request, DefinitionInspectionDto result, EmpireCompleteHumanView? view)
    {
        static bool Same(string? a, string? b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
        if (!result.Succeeded || string.IsNullOrWhiteSpace(result.DefinitionName))
            return false;
        string req = request.DefinitionName.Trim();
        string res = result.DefinitionName.Trim();
        switch (request.DefinitionType)
        {
            case DefinitionInspectionCodes.DefinitionTypeConstructible:
                // Only an actual engine reference can map the requested participation
                // ID to a public parent card. A naming convention cannot authenticate it.
                return !result.CacheHit && Same(req, result.ResolvedFromParticipationName);
            case DefinitionInspectionCodes.DefinitionTypeStatus:
            {
                string stripped = req.StartsWith("GameEffect_Status_", StringComparison.OrdinalIgnoreCase)
                    ? req["GameEffect_".Length..] : req;
                if (Same(stripped, res)) return true;
                string reqDomain = ExtractExplicitStatusDomain(stripped);
                string resDomain = ExtractExplicitStatusDomain(res);
                if (reqDomain.Length > 0)
                {
                    bool reqCitySett = reqDomain is "City" or "Settlement";
                    bool resCitySett = resDomain is "City" or "Settlement";
                    if (reqCitySett)
                    {
                        if (!resCitySett) return false;
                    }
                    else if (!Same(reqDomain, resDomain))
                    {
                        return false;
                    }
                }
                string reqStem = StripStatusDomainPrefix(stripped);
                string resStem = StripStatusDomainPrefix(res);
                if (reqStem.Length > 0 && resStem.Length > 0 && Same(reqStem, resStem))
                    return true;
                if (reqDomain.Length == 0 && !string.IsNullOrWhiteSpace(result.LocalizedName))
                {
                    string loc = result.LocalizedName.Trim();
                    string locCompact = CompactStatusAliasToken(loc);
                    if (Same(stripped, loc) ||
                        (reqStem.Length > 0 && Same(reqStem, loc)) ||
                        (locCompact.Length > 0 &&
                         (locCompact == CompactStatusAliasToken(stripped) ||
                          (reqStem.Length > 0 && locCompact == CompactStatusAliasToken(reqStem)))))
                        return true;
                }
                return false;
            }
            case DefinitionInspectionCodes.DefinitionTypeIdeologySection:
            {
                int colon = req.IndexOf(':');
                return colon > 0 && Same(req[..colon].Trim(), res);
            }
            case DefinitionInspectionCodes.DefinitionTypeDiplomaticAbility:
            case DefinitionInspectionCodes.DefinitionTypeAgreement:
                return Same("Effect_EmbassyBonus_" + req, res) ||
                       Same("Effect_DiplomaticAbility_" + req, res) ||
                       (req.Contains(':', StringComparison.Ordinal) && Same(req.Split(':')[0].Trim(), res));
            case DefinitionInspectionCodes.DefinitionTypeUnitAbility:
                return MatchesUnitAbilityAlias(req, res, result);
            case DefinitionInspectionCodes.DefinitionTypeTerrain:
                return MatchesTerrainAlias(req, res, result.LocalizedName);
            case DefinitionInspectionCodes.DefinitionTypeGrievance:
                return MatchesGrievanceAlias(req, res, result.LocalizedName);
            case DefinitionInspectionCodes.DefinitionTypeEra:
                return Same("EraDefinition_" + req, res) || Same("Era" + req, res) ||
                       Same("EraDefinition_Era" + req, res) ||
                       res.EndsWith("_Era" + req, StringComparison.OrdinalIgnoreCase) ||
                       (!string.IsNullOrWhiteSpace(result.LocalizedName) && Same(req, result.LocalizedName));
            case DefinitionInspectionCodes.DefinitionTypePollution:
                return req.Equals("default", StringComparison.OrdinalIgnoreCase) ||
                       req.Equals("current", StringComparison.OrdinalIgnoreCase) ||
                       req.Equals("pollution", StringComparison.OrdinalIgnoreCase) ||
                       req.Equals("GlobalPollution", StringComparison.OrdinalIgnoreCase) ||
                       req.Equals("Pollution_Default", StringComparison.OrdinalIgnoreCase) ||
                       req.Equals("atmosphere", StringComparison.OrdinalIgnoreCase) ||
                       req.Equals("territory", StringComparison.OrdinalIgnoreCase) ||
                       req.Equals("global", StringComparison.OrdinalIgnoreCase) ||
                       Same("PollutionDefinition_" + req, res) ||
                       Same("Pollution_" + req, res) ||
                       (req.StartsWith("PollutionDefinition_", StringComparison.OrdinalIgnoreCase) &&
                        Same("Pollution_" + req["PollutionDefinition_".Length..], res)) ||
                       (req.StartsWith("Pollution_", StringComparison.OrdinalIgnoreCase) &&
                        Same("PollutionDefinition_" + req["Pollution_".Length..], res)) ||
                       (!string.IsNullOrWhiteSpace(result.LocalizedName) && Same(req, result.LocalizedName));
            case DefinitionInspectionCodes.DefinitionTypeResource:
                return MatchesResourceAlias(req, res, result);
            default:
                return false;
        }
    }

    private static string ExtractExplicitStatusDomain(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return string.Empty;
        string s = raw.Trim();
        if (!s.StartsWith("Status_", StringComparison.OrdinalIgnoreCase)) return string.Empty;
        int second = s.IndexOf('_', 7);
        return second > 7 ? s[7..second] : string.Empty;
    }

    internal static bool ResourceVisible(EmpireCompleteHumanView? view, EmpireResourceStateDto? row) =>
        view?.UnavailableSections?.Contains("Domain3.Economy") != true && ResourceLedger.Visible(view, row);

    // null leaves an unrecognized token for normal engine resolution. Empty rejects a conflict.
    internal static string? ResourceBinding(string? raw, EmpireCompleteHumanView? view)
    {
        string token = raw?.Trim() ?? string.Empty;
        if (token.Length == 0) return string.Empty;
        const string deposit = "POI_ResourceDeposit";
        string key = token.StartsWith(deposit, StringComparison.OrdinalIgnoreCase) && token.Length > deposit.Length
            ? "Resource" + token[deposit.Length..] : token;
        static bool Same(string? a, string b) => string.Equals(a?.Trim(), b, StringComparison.OrdinalIgnoreCase);
        var claims = new List<(string Name, string? Type, string? Title)>();
        if (view?.Economy?.Resources is { } rows)
            foreach (var row in rows)
                if (ResourceVisible(view, row)) claims.Add((row.Name.Trim(), row.MapResourceName, row.LocalizedName));

        if (view?.Diplomacy?.MajorRelations is { } peers && view.UnavailableSections?.Contains("Domain10.Diplomacy") != true)
            foreach (var peer in peers)
            {
                if (peer?.ExternalTrade?.Offers == null || peer.IsFullyKnown != true || DiplomaticViewerRules.PartialContact(peer) ||
                    !TradeBinding.TryGetKnownTradePartner(view, peer.OtherEmpireIndex, out var trade, out bool minor) || minor) continue;
                foreach (var offer in trade.Offers)
                    if (!string.IsNullOrWhiteSpace(offer?.ResourceName) && !string.IsNullOrWhiteSpace(offer.ResourceType))
                        claims.Add((offer.ResourceName.Trim(), offer.ResourceType, null));
            }

        // Use the same exact-name priority as the engine. A title is never authoritative over an exact ID.
        foreach (var entry in claims)
            if (Same(entry.Name, token)) return entry.Name;
        var ids = claims.Where(x => Same(x.Type, key) || Same(x.Title, token)).Select(x => x.Name)
            .Distinct(StringComparer.OrdinalIgnoreCase).Take(2).ToArray();
        if (ids.Length > 1) return string.Empty;
        if (ids.Length == 1)
        {
            var types = claims.Where(x => Same(x.Name, ids[0]) && !string.IsNullOrWhiteSpace(x.Type))
                .Select(x => x.Type!.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).Take(2);
            return types.Count() > 1 ? string.Empty : ids[0];
        }
        return OfficialEnglishLocalization.InspectionResourceBinding(key);
    }

    private static bool MatchesResourceAlias(string req, string res, DefinitionInspectionDto result)
    {
        static bool Same(string? a, string? b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
        if (!string.IsNullOrWhiteSpace(result.LocalizedName) && Same(req, result.LocalizedName))
            return true;
        if (result.Groups != null)
        {
            foreach (var grp in result.Groups)
            {
                if (grp?.SimpleEffectLines == null) continue;
                foreach (string line in grp.SimpleEffectLines)
                    if (line != null && line.StartsWith("ResourceType:", StringComparison.OrdinalIgnoreCase) &&
                        Same(line["ResourceType:".Length..].Trim(), req))
                        return true;
            }
        }
        if (req.StartsWith("Resource", StringComparison.OrdinalIgnoreCase))
        {
            string suffix = req["Resource".Length..];
            if (res.StartsWith("Strategic", StringComparison.OrdinalIgnoreCase) && Same(suffix, res["Strategic".Length..]))
                return true;
            if (res.StartsWith("Luxury", StringComparison.OrdinalIgnoreCase) && Same(suffix, res["Luxury".Length..]))
                return true;
        }
        return false;
    }

    private static readonly string[] StatusAliasPrefixes =
    {
        "Status_City_", "Status_Settlement_", "Status_Unit_", "Status_UnitCollection_",
        "Status_Army_", "Status_District_", "Status_Territory_", "Status_Empire_", "Status_Battle_", "Status_"
    };

    private static string StripStatusDomainPrefix(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return string.Empty;
        string s = raw.Trim();
        if (s.StartsWith("StatusCategory_", StringComparison.OrdinalIgnoreCase))
            s = "Status_" + s["StatusCategory_".Length..];
        foreach (string prefix in StatusAliasPrefixes)
            if (s.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                return s[prefix.Length..];
        return s;
    }

    private static string CompactStatusAliasToken(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return string.Empty;
        var sb = new StringBuilder(raw.Length);
        foreach (char c in raw)
            if (char.IsLetterOrDigit(c)) sb.Append(char.ToLowerInvariant(c));
        return sb.ToString();
    }

    private static readonly string[] UnitAbilityAliasPrefixes =
    {
        "UnitAbility_", "BattleAbility_", "UnitSpecialty_", "Status_Unit_",
        "UnitTagAsAbility_", "UnitTagAsAbility", "Ability_"
    };

    private static readonly string[] TerrainAliasPrefixes =
    {
        "TerrainType_", "Terrain_", "Biome_", "POI_"
    };

    private static readonly string[] GrievanceAliasPrefixes =
    {
        "DiplomaticGrievanceType_", "DiplomaticGrievanceType",
        "DiplomaticGrievance_", "DiplomaticGrievance",
        "GrievanceType_", "Grievance_"
    };

    private static string StripAnyAliasPrefix(string raw, string[] prefixes)
    {
        if (string.IsNullOrWhiteSpace(raw)) return string.Empty;
        string s = raw.Trim();
        foreach (string prefix in prefixes)
            if (s.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                return s[prefix.Length..];
        return s;
    }

    private static string StripTrailingLevel(string raw)
    {
        int idx = raw.LastIndexOf("_Level", StringComparison.OrdinalIgnoreCase);
        if (idx <= 0 || idx + 6 >= raw.Length) return raw;
        for (int i = idx + 6; i < raw.Length; i++)
            if (!char.IsDigit(raw[i])) return raw;
        return raw[..idx];
    }

    private static bool MatchesLocalizedAlias(string req, string reqStem, string reqCompact, string altCompact, string? localizedName)
    {
        if (string.IsNullOrWhiteSpace(localizedName)) return false;
        string loc = localizedName.Trim();
        if (string.Equals(req, loc, StringComparison.OrdinalIgnoreCase) ||
            (reqStem.Length > 0 && string.Equals(reqStem, loc, StringComparison.OrdinalIgnoreCase)))
            return true;
        string locCompact = CompactStatusAliasToken(loc);
        if (locCompact.Length == 0) return false;
        return (reqCompact.Length > 0 && locCompact == reqCompact) ||
               (altCompact.Length > 0 && locCompact == altCompact) ||
               locCompact == CompactStatusAliasToken(req);
    }

    private static string ExtractExplicitUnitAbilityDomain(string raw)
    {
        if (raw.StartsWith("UnitAbility_", StringComparison.OrdinalIgnoreCase)) return "UnitAbility";
        if (raw.StartsWith("BattleAbility_", StringComparison.OrdinalIgnoreCase)) return "BattleAbility";
        if (raw.StartsWith("UnitSpecialty_", StringComparison.OrdinalIgnoreCase)) return "UnitSpecialty";
        if (raw.StartsWith("Status_Unit_", StringComparison.OrdinalIgnoreCase)) return "StatusUnit";
        return string.Empty;
    }

    private static string ExtractExplicitTerrainDomain(string raw)
    {
        if (raw.StartsWith("TerrainType_", StringComparison.OrdinalIgnoreCase)) return "TerrainType";
        if (raw.StartsWith("Biome_", StringComparison.OrdinalIgnoreCase)) return "Biome";
        if (raw.StartsWith("POI_", StringComparison.OrdinalIgnoreCase)) return "POI";
        return string.Empty;
    }

    private static bool MatchesUnitAbilityAlias(string req, string res, DefinitionInspectionDto result)
    {
        static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
        string reqDomain = ExtractExplicitUnitAbilityDomain(req);
        string resDomain = ExtractExplicitUnitAbilityDomain(res);
        if (reqDomain.Length > 0 && !Same(reqDomain, resDomain))
            return false;
        if (reqDomain.Length == 0 &&
            (Same("UnitAbility_" + req, res) || Same("BattleAbility_" + req, res) ||
             Same("UnitSpecialty_" + req, res) || Same("Status_Unit_" + req, res) ||
             (!req.Contains('_', StringComparison.Ordinal) && res.EndsWith("_" + req, StringComparison.OrdinalIgnoreCase))))
            return true;

        string reqStem = StripAnyAliasPrefix(req, UnitAbilityAliasPrefixes);
        string resStem = StripAnyAliasPrefix(res, UnitAbilityAliasPrefixes);
        string reqCompact = CompactStatusAliasToken(reqStem);
        string resCompact = CompactStatusAliasToken(resStem);
        string resNoLevel = CompactStatusAliasToken(StripTrailingLevel(resStem));
        string altCompact = reqCompact == "artillerystrike" ? "artillery"
            : reqCompact is "decoy" or "createarmydecoy" ? "armydecoy"
            : reqCompact.Length > 6 && reqCompact.EndsWith("strike", StringComparison.Ordinal) ? reqCompact[..^6]
            : string.Empty;

        if (reqCompact.Length > 0 && (reqCompact == resCompact || reqCompact == resNoLevel)) return true;
        if (altCompact.Length > 0 && (altCompact == resCompact || altCompact == resNoLevel)) return true;

        // Verify engine-reported TagAsAbility / BattleTagAsAbility lines from the inspected card.
        if (result.Groups != null)
        {
            foreach (var grp in result.Groups)
            {
                if (grp?.SimpleEffectLines == null) continue;
                foreach (string line in grp.SimpleEffectLines)
                {
                    if (string.IsNullOrWhiteSpace(line)) continue;
                    string? tagVal = line.StartsWith("TagAsAbility:", StringComparison.OrdinalIgnoreCase)
                        ? line["TagAsAbility:".Length..].Trim()
                        : line.StartsWith("BattleTagAsAbility:", StringComparison.OrdinalIgnoreCase)
                            ? line["BattleTagAsAbility:".Length..].Trim()
                            : null;
                    if (string.IsNullOrEmpty(tagVal)) continue;
                    string tagCompact = CompactStatusAliasToken(tagVal);
                    if (tagCompact.Length > 0 && (tagCompact == reqCompact || (altCompact.Length > 0 && tagCompact == altCompact)))
                        return true;
                }
            }
        }
        return MatchesLocalizedAlias(req, reqStem, reqCompact, altCompact, result.LocalizedName);
    }

    private static bool MatchesTerrainAlias(string req, string res, string? localizedName)
    {
        string reqDomain = ExtractExplicitTerrainDomain(req);
        string resDomain = ExtractExplicitTerrainDomain(res);
        if (reqDomain.Length > 0 && !string.Equals(reqDomain, resDomain, StringComparison.OrdinalIgnoreCase))
            return false;
        string reqStem = StripAnyAliasPrefix(req, TerrainAliasPrefixes);
        string resStem = StripAnyAliasPrefix(res, TerrainAliasPrefixes);
        if (reqStem.Length > 0 && resStem.Length > 0 && string.Equals(reqStem, resStem, StringComparison.OrdinalIgnoreCase))
            return true;
        string reqCompact = CompactStatusAliasToken(reqStem);
        string resCompact = CompactStatusAliasToken(resStem);
        if (reqCompact.Length > 0 && resCompact.Length > 0 && reqCompact == resCompact)
            return true;
        return MatchesLocalizedAlias(req, reqStem, reqCompact, string.Empty, localizedName);
    }

    private static bool MatchesGrievanceAlias(string req, string res, string? localizedName)
    {
        string reqStem = StripAnyAliasPrefix(req, GrievanceAliasPrefixes);
        string resStem = StripAnyAliasPrefix(res, GrievanceAliasPrefixes);
        if (reqStem.Length > 0 && resStem.Length > 0 && string.Equals(reqStem, resStem, StringComparison.OrdinalIgnoreCase))
            return true;
        string reqCompact = CompactStatusAliasToken(reqStem);
        string resCompact = CompactStatusAliasToken(resStem);
        if (reqCompact.Length > 0 && resCompact.Length > 0 && reqCompact == resCompact)
            return true;
        return MatchesLocalizedAlias(req, reqStem, reqCompact, string.Empty, localizedName);
    }

    // An older bridge might ignore the unit selector and return a sibling's card.
    internal static bool MatchesUnit(DefinitionInspectionRequestDto request, DefinitionInspectionDto result,
        EmpireCompleteHumanView view)
    {
        if (!MatchesView(result, view)) return false;
        if (string.IsNullOrEmpty(request.ContextUnitId) && string.IsNullOrEmpty(request.ContextArmyId))
            return string.IsNullOrEmpty(result.ContextUnitId) && string.IsNullOrEmpty(result.ContextArmyId);
        return string.IsNullOrEmpty(result.ContextCityId) && string.IsNullOrEmpty(result.ChoiceName) &&
            result.DefinitionType == "unit" && request.DefinitionType == "unit" &&
            result.Source == DefinitionInspectionCodes.SourceEngine && !result.CacheHit && result.SandboxFrame >= 0 &&
            ulong.TryParse(result.ContextUnitId, out var unitId) &&
            ViewerUnitFacts.TryLocate(view, unitId, out var army, out var unit) &&
            ulong.TryParse(request.ContextArmyId, out var armyId) && armyId == army.ArmyGuid &&
            ulong.TryParse(result.ContextArmyId, out var returned) && returned == armyId &&
            (string.IsNullOrEmpty(request.ContextUnitId) || request.ContextUnitId == result.ContextUnitId) &&
            string.Equals(result.DefinitionName, unit.DefinitionName, StringComparison.OrdinalIgnoreCase) &&
            string.Equals(request.DefinitionName, unit.DefinitionName, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// A parent civic has no single effect. Evaluate only named options already on this player's civic
    /// panel, keeping each result, condition and warning attached to the choice that caused it.
    /// Explicit choices and non-civic definitions continue through the single-card handler.
    /// </summary>
    internal static async Task<ToolProcessOutcome?> TryCompareCivicAsync(
        DefinitionInspectionRequestDto request, EmpireCompleteHumanView view, string target,
        Func<int, DefinitionInspectionRequestDto, CancellationToken, Task<DefinitionInspectionDto?>> inspect,
        CancellationToken ct)
    {
        if (request.DefinitionType != DefinitionInspectionCodes.DefinitionTypeCivic ||
            !string.IsNullOrEmpty(request.ChoiceName) || request.ContextTileIndex >= 0 ||
            !string.IsNullOrEmpty(request.ContextCityId) || !string.IsNullOrEmpty(request.ContextArmyId))
            return null;

        var civic = view.CultureAndCivics?.Civics?.FirstOrDefault(c => c != null &&
            string.Equals(c.DefinitionName, request.DefinitionName, StringComparison.OrdinalIgnoreCase));
        var choices = civic?.Choices?.Where(ch => ch != null && !string.IsNullOrWhiteSpace(ch.Name))
            .DistinctBy(ch => ch.Name, StringComparer.OrdinalIgnoreCase).ToList();
        if (civic == null || choices == null || choices.Count < 2) return null;
        if (choices.Count > MaxComparedChoices)
            return new ToolProcessOutcome(false,
                $"ERROR [CivicComparisonLimit]: {choices.Count} choices. A comparison supports up to {MaxComparedChoices} choices. " +
                "Inspect a single `choiceName` from `view_panel(tab=\"civics\")`.",
                new(), view, "CivicComparisonLimit", target);

        var start = view.Meta;
        var scope = new DefinitionReadScope(start.EmpireIndex, start.GameId, start.LoadId, start.Turn, start.SandboxFrame);
        bool Current()
        {
            var m = view.Meta;
            return m != null && m.EmpireIndex == scope.Viewer && scope.Current(m.GameId, m.LoadId, m.Turn, m.SandboxFrame);
        }
        ToolProcessOutcome Expired() => new(false, "The player view changed during comparison. Refresh and retry.",
            new(), view, "DefinitionInspectUnavailable", target);

        int count = choices.Count;
        int lineBudget = request.MaxLines is int limit && limit > 0 ? Math.Max(count, limit) : DefinitionInspectionCodes.DefaultMaxLines;
        var text = new StringBuilder($"## Civic `{civic.DefinitionName}` | E{view.Meta.EmpireIndex} | T{view.Meta.Turn} | READ-ONLY\n");
        int successes = 0;
        for (int i = 0; i < count; i++)
        {
            ct.ThrowIfCancellationRequested();
            var choice = choices[i];
            var query = new DefinitionInspectionRequestDto
            {
                DefinitionType = DefinitionInspectionCodes.DefinitionTypeCivic,
                DefinitionName = civic.DefinitionName,
                ChoiceName = choice.Name,
                MaxLines = lineBudget / count + (i < lineBudget % count ? 1 : 0)
            };
            if (!Current()) return Expired();
            var dto = await inspect(scope.Viewer, query, ct);
            ct.ThrowIfCancellationRequested();
            if (!Current()) return Expired();

            var section = new StringBuilder($"\n### choice={choice.ChoiceIndex} `{choice.Name}` {DefinitionInspectFormatter.CleanMarkup(choice.LocalizedName)}");
            if (string.Equals(civic.ActiveChoiceName, choice.Name, StringComparison.OrdinalIgnoreCase)) section.Append(" [ACTIVE]");
            if (!string.IsNullOrWhiteSpace(LiveSocietyReadout.Shift(choice,LiveSocietyReadout.Current(view))))
                section.Append($" | {DefinitionInspectFormatter.CleanMarkup(LiveSocietyReadout.Shift(choice,LiveSocietyReadout.Current(view)))}");
            section.AppendLine();
            if (dto == null || !scope.Accepts(dto) || !MatchesRequest(query, dto, view))
            {
                section.AppendLine("Effects unavailable for this viewer and turn. Inspect this choice separately.");
            }
            else if (!dto.Succeeded)
            {
                string code = DefinitionInspectFormatter.FormatFailure(dto, view).ErrorCode;
                section.AppendLine($"Effects unavailable [{code}]. Inspect this choice separately.");
            }
            else
            {
                successes++;
                section.AppendLine(DefinitionInspectFormatter.FormatResult(dto, view, includeDiagnostics: false, comparison: true));
            }

            // Pagination runs on the complete comparison so later choices remain reachable.
            text.Append(section);
        }
        if (!Current()) return Expired();
        return new ToolProcessOutcome(successes == count, text.ToString().TrimEnd(), new(), view,
            successes == count ? "" : "CivicComparisonIncomplete", target);
    }
}
