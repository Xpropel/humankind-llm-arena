using HumankindArena.Contracts;

namespace HumankindArena.CliHost;

public static partial class LiveMapDatabase
{
    // On a matched bridge row only DistrictDefinition populates this non-nullable
    // native Boolean. Both false and true prove that the district metadata existed.
    // Positionable actions can instead require a different cursor.
    public static bool NoDistrictMetadata(EmpireCompleteHumanView view,AvailableConstructionDto? row) =>
        ActionAvailabilityEvaluator.SupportsBridgeVersion(view,0,6,19) &&
        row is {IsPositionable:true,IsEmpireWideConstruction:false,IsSharedParticipation:false,
            IsArtificialWonder:false,AllowsBoroughExtension:null};

    public static bool IsTerraformationConstructible(AvailableConstructionDto? row) =>
        row != null && string.Equals(row.Category, "Terraformation", StringComparison.OrdinalIgnoreCase);

    // Only rows already present in this city's current menu. No guesses, aliases,
    // area scan, placement query, provider fallback or ordering by perceived value.
    public static string DistrictMenu(EmpireCompleteHumanView view,SettlementCompleteState city) =>
        DistrictMenu(view,city,false);

    public static string DistrictMenu(EmpireCompleteHumanView view,SettlementCompleteState city,bool missingEntry)
    {
        var m=view.Meta;
        if (m.EmpireIndex<0 || m.SandboxFrame<0 || city.SettlementGuid==0 ||
            view.Settlements.Where(c=>c?.SettlementGuid==city.SettlementGuid).Take(2).ToArray() is not [var unique] ||
            !ReferenceEquals(unique,city) || city.AvailableConstructions==null ||
            view.UnavailableSections==null || view.UnavailableSections.Contains("Domain4.Settlements"))
            return "City menu unavailable.";
        string source=$"T{m.Turn} F{m.SandboxFrame}. view_panel(tab=\"cities\",targetId=\"{city.SettlementGuid}:catalog\").";
        if (!ActionAvailabilityEvaluator.SupportsBridgeVersion(view,0,6,19) || !city.IsAbleToProduce ||
            city.Status!="City" || view.UnavailableSections.Count!=0 ||
            string.IsNullOrWhiteSpace(m.GameId) || string.IsNullOrWhiteSpace(m.LoadId))return source;

        var options=new List<string>();
        foreach(var matches in city.AvailableConstructions.Where(x=>x!=null && !string.IsNullOrWhiteSpace(x.DefinitionName))
                    .GroupBy(x=>x.DefinitionName,StringComparer.OrdinalIgnoreCase))
        {
            if (matches.Count()!=1)continue;
            var row=matches.First();
            if (!row.IsAvailable || row.IsPositionable!=true || row.IsEmpireWideConstruction!=false ||
                row.IsSharedParticipation!=false || row.IsArtificialWonder!=false || !row.AllowsBoroughExtension.HasValue ||
                row.ProviderEmpireIndex!=-1 && row.ProviderEmpireIndex!=m.EmpireIndex ||
                row.DefinitionName.Any(char.IsControl))continue;
            string label=string.IsNullOrWhiteSpace(row.LocalizedName) || row.LocalizedName.Any(char.IsControl)
                ? row.DefinitionName : $"{row.LocalizedName} (`{row.DefinitionName}`)";
            options.Add(label);
        }
        return options.Count==0 ? source : source+"\nListed district entries, sites unverified · "+string.Join(", ",options)+
            (missingEntry?"\nTile validity is unknown. Copy an exact key from this city's catalog into previewItem.":"");
    }
}
