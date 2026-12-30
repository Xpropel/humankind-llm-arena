using System.Text;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;

namespace HumankindArena.CliHost;

public static partial class LateWarTelemetryPanels
{
    private static List<DistrictCombatDetailDto> DisplayDistricts(EmpireCompleteHumanView? view,LateWarTelemetryDto data)
    {
        if(data.DistrictCombatDetails==null)return [];
        if(view!=null && ActionAvailabilityEvaluator.SupportsBridgeVersion(view,0,6,20) &&
            (!ReferenceEquals(data,view.LateWarTelemetry) || !LateMapVisibility.Scoped(view)))return [];
        return data.DistrictCombatDetails.Where(row=>row!=null).ToList();
    }

    private static void AppendForeignDistrict(StringBuilder sb,DistrictCombatDetailDto row)
    {
        sb.Append($"  - Visible district @ tile={IntVal(row.TileIndex)}");
        if(row.FortificationBonusDisplay!=null)
            sb.Append($" · Terrain tooltip FortBonus={row.FortificationBonusDisplay} ({row.FortificationBonusDisplaySource})");
        if(row.DistrictStatus!=null)sb.Append($" · Status={row.DistrictStatus}");
        if(row.HasTrainStation==true)sb.Append(" · Provides rail");
        if(row.AllowsShipping==true)sb.Append(" · Allows shipping");
        sb.AppendLine();
    }
}
