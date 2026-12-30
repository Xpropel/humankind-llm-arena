using System.Text;
using HumankindArena.Contracts;

namespace HumankindArena.CliHost;

public static partial class EnginePanelInspector
{
    private static string RenderOwnedTerritories(EmpireCompleteHumanView view, string? filter)
    {
        int selected = -1;
        const string noMatch = "No matching territory under your control. Use an owned territoryId or omit targetId.";
        if (view.Meta.EmpireIndex < 0) return noMatch;
        if (!string.IsNullOrWhiteSpace(filter))
        {
            string query=filter.Trim();
            if (query.StartsWith("Terr#",StringComparison.OrdinalIgnoreCase)) query=query[5..].Trim();
            if (!int.TryParse(query,out selected))
            {
                var areas=view.Map.ExploredTerritories.Where(t=>t.OwnerEmpireIndex==view.Meta.EmpireIndex &&
                    MapIdentity.Matches(t.Name,query)).Take(2).ToArray();
                if (areas.Length>1) return "ERROR: Ambiguous territory name. Use the numeric territoryId.";
                if (areas.Length!=1) return noMatch;
                selected=areas[0].TerritoryIndex;
            }
            if (selected<0) return noMatch;
        }
        var result = new StringBuilder("## Own territories | culture, religion and infrastructure\n");
        result.AppendLine("Remaining is the engine countdown. Duration is the full cycle. A missing timer does not prove immunity.");
        var explored=LiveMapDatabase.BuildHexLookup(view).Values.ToLookup(h=>h.TerritoryIndex);
        int displayed = 0;
        foreach (var t in view.Map.ExploredTerritories.OrderBy(t => t.TerritoryIndex))
        {
            int id = t.TerritoryIndex;
            if (id < 0 || t.OwnerEmpireIndex != view.Meta.EmpireIndex || (selected >= 0 && selected != id)) continue;
            var links=view.Settlements.Where(s => (s.MainTerritoryIndex == id || s.AttachedTerritoryIndices.Contains(id)) &&
                (t.SettlementGuid==0 || s.SettlementGuid==t.SettlementGuid)).Take(2).ToArray();
            string settlement=links.Length==1 && links[0].SettlementGuid!=0
                ? $"cityId={links[0].SettlementGuid} ({links[0].Status})" : "Settlement link unknown";
            displayed++;
            string statusTag = V065FollowupRenderFacts.FormatTerritoryStatusTag(t, view.Meta.WorldWidth);
            string statusSuffix = string.IsNullOrWhiteSpace(statusTag) ? string.Empty : " " + statusTag.Trim();
            result.AppendLine($"### Terr#{id} {MapIdentity.Name(t.Name)} | {settlement}{statusSuffix}");
            if (t.NumberOfDistricts>=0 || t.HasHarbour.HasValue || t.HasAirport.HasValue || t.HasAirField.HasValue ||
                t.HasTrainStation.HasValue || t.HasMilitaryDistrict.HasValue || t.HasMissileSilo.HasValue)
            {
                var facilities = new List<string>();
                if (t.HasHarbour==true) facilities.Add("harbour");
                if (t.HasAirport==true) facilities.Add("airport");
                if (t.HasAirField==true) facilities.Add("airfield");
                if (t.HasTrainStation==true) facilities.Add("rail station");
                if (t.HasMilitaryDistrict==true) facilities.Add("military district");
                if (t.HasMissileSilo==true) facilities.Add("missile silo");
                if (!t.HasHarbour.HasValue || !t.HasAirport.HasValue || !t.HasAirField.HasValue ||
                    !t.HasTrainStation.HasValue || !t.HasMilitaryDistrict.HasValue || !t.HasMissileSilo.HasValue)
                    facilities.Add("partial information");
                result.AppendLine($"- Districts={(t.NumberOfDistricts>=0?t.NumberOfDistricts.Value.ToString():"?")} | Facilities {(facilities.Count == 0 ? "none listed" : string.Join(", ",facilities))}");
            }
            var cells=explored[id];
            if (cells.Any())
                result.AppendLine($"- Observed cells with a landmark={cells.Count(h=>!string.IsNullOrWhiteSpace(h.LandmarkName))} | With a natural wonder={cells.Count(h=>!string.IsNullOrWhiteSpace(h.NaturalWonderName))}");
            string Empire(int? index) => index is int ei && DiplomaticViewerRules.KnowsMajor(view.Meta, ei) ? $"E{ei}" : "unidentified";
            string Religion(int? index) => index is int ri && ri >= 0 && (ri == view.Religion.StateReligionIndex ||
                view.Religion.KnownReligions.Any(r => r.ReligionIndex == ri)) ? $"Rel#{ri}" : "unidentified";
            var culture = view.CultureAndCivics.TerritoryCulturalSpheres.FirstOrDefault(x => x.TerritoryIndex == id);
            var faith = view.Religion.TerritoryReligiousSpheres.FirstOrDefault(x => x.TerritoryIndex == id);
            void Add(string label, string dominant, TerritoryBeliefDto? facts, string contender)
            {
                result.Append($"- {label} | Dominant={dominant}");
                if (facts != null)
                {
                    if (facts.OwnerStrengthExact.HasValue && SocietyVisibility.StrengthMatches(view,facts,label=="Religion"))
                    {
                        string source=label=="Religion"?"Faith produced":"Culture produced";
                        result.Append($" | {source}={facts.OwnerStrengthExact:G29}");
                        if (facts.DominantStrengthExact.HasValue)result.Append(" (current dominant belief)");
                    }
                    if (contender != "unidentified") result.Append($" | Contender={contender}");
                    if (facts.TurnsBeforeConversion >= 0) result.Append($" | Remaining={facts.TurnsBeforeConversion}t");
                    if (facts.ConversionDurationTurns >= 0) result.Append($" | Duration={facts.ConversionDurationTurns:0.##}t");
                    if (facts.CanBeInfluenced.HasValue) result.Append($" | Can be influenced={facts.CanBeInfluenced}");
                    if (facts.CanProduceInfluence.HasValue) result.Append($" | Can produce influence={facts.CanProduceInfluence}");
                }
                result.AppendLine();
            }
            Add("Culture", Empire(t.DominantCultureEmpireIndex), culture, Empire(culture?.ContestantCultureEmpireIndex));
            Add("Religion", Religion(faith?.DominantIndex ?? t.DominantReligionIndex), faith, Religion(faith?.ContestantBeliefIndex));
        }
        return displayed == 0 ? noMatch : result.ToString().TrimEnd();
    }
}
