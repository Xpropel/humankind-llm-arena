using HumankindArena.Contracts;

namespace HumankindArena.CliHost;

/// <summary>
/// Batch 2 (P0-B) partial split: the "why is this construction missing from the city catalog" reason
/// resolver moved out of MapCityLens.cs to keep every Map/ source file comfortably below the
/// 1,000-line hygiene cap. Pure deterministic lookup over the view DTO (no engine calls, no orders).
/// </summary>
public static partial class LiveMapDatabase
{
    // Strictly factual view-resident context appended to NoCatalogMatch errors (never aliases,
    // guesses, or unverified deposit unlock verdicts). Leading '\n' preserves Map45 line-1 <= 180 chars.
    public static string MissingCatalogFacts(EmpireCompleteHumanView view, SettlementCompleteState city, string reqItem) =>
        MissingCatalogFacts(view,city,reqItem,null);

    public static string MissingCatalogFacts(EmpireCompleteHumanView view,SettlementCompleteState city,
        string reqItem,string? liveListCityId)
    {
        var m = view.Meta;
        if (m.EmpireIndex < 0 || !city.IsAbleToProduce || city.Status != "City" ||
            string.IsNullOrWhiteSpace(reqItem) || reqItem.Any(char.IsControl) ||
            view.UnavailableSections == null || view.UnavailableSections.Count != 0 ||
            view.Settlements.Count(s => s?.SettlementGuid == city.SettlementGuid) != 1)
            return string.Empty;

        string target = reqItem.Trim();
        var facts = new List<string>(5);
        int builtHere = city.Districts != null
            ? city.Districts.Count(d => d != null && string.Equals(d.DefinitionName, target, StringComparison.OrdinalIgnoreCase))
            : 0;
        if (builtHere > 0) facts.Add($"Built here: {builtHere} district(s)");

        if (city.BuiltInfrastructures != null &&
            city.BuiltInfrastructures.Any(b => b != null && string.Equals(b.DefinitionName, target, StringComparison.OrdinalIgnoreCase)))
            facts.Add("Already in built infrastructures");

        int queuedHere = city.ConstructionQueue != null
            ? city.ConstructionQueue.Count(q => q != null && string.Equals(q.DefinitionName, target, StringComparison.OrdinalIgnoreCase))
            : 0;
        if (queuedHere > 0) facts.Add($"Queued here: {queuedHere} row(s)");

        int otherCities = view.Settlements.Count(s =>
            s != null && s.SettlementGuid != city.SettlementGuid && s.AvailableConstructions != null &&
            s.AvailableConstructions.Any(c => c != null && string.Equals(c.DefinitionName, target, StringComparison.OrdinalIgnoreCase)));
        if (otherCities > 0) facts.Add($"In {otherCities} other own city catalog(s)");

        if (city.DepositDevelopmentOptions != null && view.Map?.ExploredTerritories != null)
        {
            var ownTerrIds = view.Map.ExploredTerritories
                .Where(t => t != null && t.OwnerEmpireIndex == m.EmpireIndex && t.SettlementGuid == city.SettlementGuid)
                .Select(t => t.TerritoryIndex)
                .ToHashSet();
            var depositHits = city.DepositDevelopmentOptions
                .Where(d => d != null && ownTerrIds.Contains(d.TerritoryIndex) &&
                    (string.Equals(d.ExtractorDefinitionName, target, StringComparison.OrdinalIgnoreCase) ||
                     string.Equals(d.ResourceName, target, StringComparison.OrdinalIgnoreCase)) &&
                    (!string.Equals(d.ExtractorDefinitionName, target, StringComparison.Ordinal) ||
                     d.CatalogMatchCount != 0 || d.SimulationCatalogMatchCount != 0))
                .Take(2)
                .ToList();
            if (depositHits.Count > 0)
            {
                var d = depositHits[0];
                string catTxt = d.CatalogMatchCount.HasValue ? d.CatalogMatchCount.Value.ToString() : "unknown";
                string simTxt = d.SimulationCatalogMatchCount.HasValue ? d.SimulationCatalogMatchCount.Value.ToString() : "unknown";
                string resName = !string.IsNullOrWhiteSpace(d.ResourceName) ? d.ResourceName.Trim() : "unknown";
                string extName = !string.IsNullOrWhiteSpace(d.ExtractorDefinitionName) ? d.ExtractorDefinitionName.Trim() : "unknown";
                facts.Add($"Own deposit option resource={resName} extractor={extName} (CatalogMatchCount={catTxt}, SimMatchCount={simTxt})");
            }
        }

        if (view.Technology?.AllTechnologies is { Count: > 0 } current &&
            current.Any(t=>t?.NativeUnlocks!=null) && ActionAvailabilityEvaluator.SupportsBridgeVersion(view,0,6,20))
        {
            var listCity=builtHere==0 && queuedHere==0 && otherCities>0 ? liveListCityId : null;
            if(ConstructionResearch.Read(view,city,target,listCity) is {} link)facts.Add(link);
        }
        else if (view.Technology?.AllTechnologies is { Count: > 0 } allTechs)
        {
            var unlockTech = PlayerUnlockFacts.Extractor(view, target);
            if (unlockTech == null)
            {
                var byConstructible = allTechs
                    .Where(t => t?.UnlockedConstructibles != null &&
                                t.UnlockedConstructibles.Any(k => string.Equals(k, target, StringComparison.OrdinalIgnoreCase)))
                    .Take(2)
                    .ToList();
                if (byConstructible.Count == 1) unlockTech = byConstructible[0];
            }
            if (unlockTech != null && !string.IsNullOrWhiteSpace(unlockTech.DefinitionName))
                facts.Add($"Unlock tech={unlockTech.DefinitionName} (State={unlockTech.State})");
        }

        string coverage=TerritoryDistricts.Read(view,city,target);
        return facts.Count == 0 ? coverage : "\nFactual catalog context: " + string.Join("; ", facts) + "."+coverage;
    }

    private static string ResolveMissingCatalogReason(
        EmpireCompleteHumanView view,
        SettlementCompleteState settlement,
        string reqItem,
        string? missingPriorInfraDef,
        string? refTitle,
        string? refDesc)
    {
        if (!string.Equals(settlement.Status, "City", StringComparison.OrdinalIgnoreCase))
            return $"OutpostNoCityQueue(Status={settlement.Status})";

        if (!string.IsNullOrWhiteSpace(missingPriorInfraDef))
            return $"PriorInfraTierRequired({missingPriorInfraDef})";

        var techs = view.Technology?.AllTechnologies;
        if (techs != null && techs.Count > 0)
        {
            var unlockTech = PlayerUnlockFacts.Extractor(view,reqItem);
            if (unlockTech != null &&
                !unlockTech.State.Contains("Completed", StringComparison.OrdinalIgnoreCase) &&
                !unlockTech.State.Contains("Researched", StringComparison.OrdinalIgnoreCase))
            {
                string tTitle = OfficialEnglishLocalization.ResolveOfficialTitle(unlockTech.DefinitionName, unlockTech.LocalizedName) ?? unlockTech.DefinitionName;
                return $"TechLocked({tTitle} [{unlockTech.DefinitionName}], Era {unlockTech.EraIndex}, State={unlockTech.State})";
            }
        }

        if (reqItem.StartsWith("Extension_", StringComparison.OrdinalIgnoreCase))
        {
            int builtSameCount = settlement.Districts.Count(d =>
                string.Equals(d.DistrictType, "Extension", StringComparison.OrdinalIgnoreCase) &&
                d.DefinitionName.Equals(reqItem, StringComparison.OrdinalIgnoreCase));
            int queuedSameCount = settlement.ConstructionQueue.Count(q =>
                q.DefinitionName.Equals(reqItem, StringComparison.OrdinalIgnoreCase));

            if (HumanTooltipCalculator.OnePerTerritory(settlement, reqItem, view))
            {
                int terrCount = GetSettlementTerritorySet(settlement).Count;
                if (terrCount > 0 && builtSameCount + queuedSameCount >= terrCount)
                    return $"OnePerTerritoryCapReached({builtSameCount + queuedSameCount}/{terrCount} territory(ies) already have a built or queued copy)";
            }

            bool liveView = ActionAvailabilityEvaluator.SupportsBridgeVersion(view, 0, 6, 17);
            bool isBaselineStandardQuarter = !liveView &&
                (reqItem.Equals("Extension_Base_Food", StringComparison.OrdinalIgnoreCase) ||
                 reqItem.Equals("Extension_Base_Industry", StringComparison.OrdinalIgnoreCase) ||
                 reqItem.Equals("Extension_Base_Money", StringComparison.OrdinalIgnoreCase) ||
                 reqItem.Equals("Extension_Base_Science", StringComparison.OrdinalIgnoreCase) ||
                 reqItem.Equals("Extension_Base_PublicOrder", StringComparison.OrdinalIgnoreCase) ||
                 reqItem.Equals("Extension_Base_Military", StringComparison.OrdinalIgnoreCase));
            bool availableInAnotherOwnCity = view.Settlements.Any(other =>
                other.SettlementGuid != settlement.SettlementGuid &&
                other.AvailableConstructions.Any(c => c.DefinitionName.Equals(reqItem, StringComparison.OrdinalIgnoreCase)));

            if (isBaselineStandardQuarter || availableInAnotherOwnCity || builtSameCount > 0 || queuedSameCount > 0)
            {
                if (builtSameCount > 0)
                {
                    return $"NoValidPlacementHexesInCity(District IS unlocked for your empire, NOT permanently locked; {builtSameCount} copy(ies) already built here —0 empty eligible hexes and 0 different-type overbuildable Quarters adjacent to an extendable Borough remain right now; HUMANKIND forbids same-type overbuilds [SameDistrictAlreadyBuilt], and converting a built copy to another district type or attaching a territory immediately re-enables {reqItem} here)";
                }
                return "NoValidPlacementHexesInCity(District IS unlocked for your empire, NOT Era/Culture/Civic locked —this City currently has 0 valid placement hexes matching terrain, deposit, or Borough-adjacency prerequisites)";
            }
        }

        if (!string.IsNullOrWhiteSpace(refTitle) || !string.IsNullOrWhiteSpace(refDesc))
            return "NotInCityCatalog(Era/Culture/Civic/UniqueLocked)";

        // Patrol #96 (FB#12): If the caller guessed an extractor alias like `Extension_Extractor_Horses`,
        // list the City's real extractor DefinitionNames (e.g. `Extension_Base_Strategic01`, `Extension_Base_Luxury`).
        if (reqItem.Contains("Extractor", StringComparison.OrdinalIgnoreCase) ||
            reqItem.Contains("Ranch", StringComparison.OrdinalIgnoreCase) ||
            reqItem.Contains("Mine", StringComparison.OrdinalIgnoreCase) ||
            reqItem.Contains("Horses", StringComparison.OrdinalIgnoreCase) ||
            reqItem.Contains("Copper", StringComparison.OrdinalIgnoreCase) ||
            reqItem.Contains("Iron", StringComparison.OrdinalIgnoreCase))
        {
            bool live0620 = ActionAvailabilityEvaluator.SupportsBridgeVersion(view, 0, 6, 20);
            var realExtractors = settlement.AvailableConstructions
                .Where(c => c.ExtractResource.HasValue
                    ? c.ExtractResource.Value
                    : (!live0620 && (c.DefinitionName.StartsWith("Extension_Base_Strategic", StringComparison.OrdinalIgnoreCase) ||
                                     c.DefinitionName.Equals("Extension_Base_Luxury", StringComparison.OrdinalIgnoreCase))))
                .Select(c => $"{OfficialEnglishLocalization.FormatDefinitionLabel(c.LocalizedName, c.DefinitionName)}[Avail={c.IsAvailable}{(c.IsAvailable ? "" : $",Flags={c.FailureFlags}")}]")
                .ToList();
            if (realExtractors.Count == 0 && settlement.DepositDevelopmentOptions is { Count: > 0 })
            {
                realExtractors = settlement.DepositDevelopmentOptions
                    .Where(d => d != null && !string.IsNullOrWhiteSpace(d.ExtractorDefinitionName))
                    .Select(d => d.ExtractorDefinitionName.Trim())
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .Select(def => OfficialEnglishLocalization.FormatDefinitionLabel(null, def))
                    .ToList();
            }
            if (realExtractors.Count > 0)
                return $"UnknownDefinition(Extractor DefinitionNames in this City are: {string.Join(", ", realExtractors)})";
            return live0620
                ? "UnknownDefinition(No extractor definition is currently in this City's catalog — inspect revealed deposits or unlocking technologies via view_panel(tab=\"research\"))"
                : "UnknownDefinition(Strategic extractors use `Extension_Base_Strategic01..08` and Luxury extractors use `Extension_Base_Luxury` once the unlocking tech is completed)";
        }

        // For legacy captures, a possible spelling match must occur in the
        // selected city's own menu. Never manufacture an alias from a fixed list.
        var tokens = reqItem
            .Split(new[] { '_', ' ', '-' }, StringSplitOptions.RemoveEmptyEntries)
            .Where(tok => tok.Length >= 4 &&
                          !tok.Equals("Extension", StringComparison.OrdinalIgnoreCase) &&
                          !tok.Equals("Base", StringComparison.OrdinalIgnoreCase) &&
                          !tok.Equals("Infrastructure", StringComparison.OrdinalIgnoreCase))
            .ToList();
        if (tokens.Count > 0 && settlement.AvailableConstructions != null && settlement.AvailableConstructions.Count > 0)
        {
            var nearMatches = settlement.AvailableConstructions
                .Where(c => tokens.Any(tok =>
                    (!string.IsNullOrEmpty(c.LocalizedName) && c.LocalizedName.Contains(tok, StringComparison.OrdinalIgnoreCase)) ||
                    (!string.IsNullOrEmpty(c.DefinitionName) && c.DefinitionName.Contains(tok, StringComparison.OrdinalIgnoreCase))))
                .Take(3)
                .Select(c => OfficialEnglishLocalization.FormatDefinitionLabel(c.LocalizedName, c.DefinitionName))
                .ToList();
            if (nearMatches.Count > 0)
                return $"UnknownDefinition(Did you mean: {string.Join(", ", nearMatches)}? Pass the exact engine DefinitionName)";
        }

        return "UnknownDefinition";
    }
}
