using HumankindArena.Contracts;

namespace HumankindArena.CliHost;

public static partial class EnginePanelInspector
{
    // The airport check compares the current access balance to a requirement.
    // No consumption, available destination or ability to fly is implied.
    private static string AirportNeed(EmpireCompleteHumanView view,ResourceAccessDetailDto row)
    {
        var r=UnitResourceScope.Match(view,row);
        if(r==null)return "";
        string? title = OfficialEnglishLocalization.ResolveOfficialTitle(r.Name, r.LocalizedName);
        string nameLabel = !string.IsNullOrWhiteSpace(title) && !title.Equals(r.Name, StringComparison.OrdinalIgnoreCase)
            ? $"{title} ({r.Name}/{r.MapResourceName})"
            : $"{r.Name} ({r.MapResourceName})";
        return $"{nameLabel} access={ResourceLedger.Total(r)}, "+
            $"min={ResourceLedger.Text(row.MinimalLevelAccessExact)}, opt={ResourceLedger.Text(row.OptimalLevelAccessExact)}";
    }

    internal static string AirportUseDetails(EmpireCompleteHumanView view,LateWarTelemetryDto source)
    {
        var rows=source?.OwnAirInfrastructure?.UseAirportResourceAccess;
        if (rows==null || !UnitResourceScope.Readable(view,source,rows))return "unknown";
        return rows.Count==0?"none":string.Join(", ",rows.Select(q=>AirportNeed(view,q)));
    }

    private static string AirportUseLabel(EmpireCompleteHumanView view)
    {
        if (!ActionAvailabilityEvaluator.SupportsBridgeVersion(view,0,6,19))
            return "Airport oil prerequisite="+OperationNumber(view.Military.AirportUseOilPrerequisite);
        var list=view.LateWarTelemetry?.OwnAirInfrastructure?.UseAirportResourceAccess;
        if(list?.Count!=1 || !UnitResourceScope.Readable(view,view.LateWarTelemetry,list) ||
            list[0].MinimalLevelAccessExact is not decimal amount ||
            !UnitResourceScope.MatchesAirportValue(view,view.LateWarTelemetry,amount) ||
            view.Military.AirportUseOilPrerequisite!=(float)amount)return "Airport requirement unknown";
        return $"Airport requirement={ResourceLedger.Text(amount)} {list[0].ResourceDefinitionName}";
    }

    private static string AirportSupply(EmpireCompleteHumanView view,EmpireResourceStateDto row)
    {
        var data=view.LateWarTelemetry;
        var needs=data?.OwnAirInfrastructure?.UseAirportResourceAccess;
        if(needs==null || !UnitResourceScope.Readable(view,data,needs))return "";
        var hit=needs.Where(r=>UnitResourceScope.Match(view,r)==row).Take(2).ToArray();
        if(hit is not [var need])return "";
        return $"Airport use requirement · min={ResourceLedger.Text(need.MinimalLevelAccessExact)}"+
            $", opt={ResourceLedger.Text(need.OptimalLevelAccessExact)}. Confirm the departure site and transport rights separately.";
    }
}
