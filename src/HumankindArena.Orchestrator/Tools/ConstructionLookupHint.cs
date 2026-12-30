using System.Globalization;
using HumankindArena.Contracts;
using HumankindArena.CliHost;

namespace HumankindArena.Orchestrator.Tools;

/// <summary>Resolution failures carry no confirmed context. Anchor a separate hint to the
/// requested player menu, without treating any other row as a successful match.</summary>
internal static class ConstructionLookupHint
{
    // A definition card is global. Bind the operation to visible rows in
    // this seat's own current catalog, never to a translation or prefix.
    internal static string MenuOperation(DefinitionInspectionRequestDto request,DefinitionInspectionDto result,
        EmpireCompleteHumanView view)
    {
        if(request.DefinitionType!=DefinitionInspectionCodes.DefinitionTypeConstructible || !result.Succeeded ||
            request.DefinitionName is not {Length:>0 and <=112} name ||
            name.Any(c=>!char.IsAsciiLetterOrDigit(c) && c!='_') || name!=result.DefinitionName ||
            !string.IsNullOrEmpty(result.ResolvedFromParticipationName) ||
            view?.Meta is not {IsAlive:true,WorldSeed:null,Turn:>0,EmpireIndex:>=0,SandboxFrame:>=0,
                BridgeVersion:"0.6.20",SeatObservationSequence:>0} meta ||
            view.UnavailableSections is not {Count:0} || view.Settlements is not {Count:>0} cities ||
            cities.Any(c=>c==null || c.SettlementGuid==0) || cities.Select(c=>c.SettlementGuid).Distinct().Count()!=cities.Count ||
            !DefinitionInspectionSession.MatchesRequest(request,result,view))return "";
        string? kind=null;
        var selected=new List<ulong>();
        string filter=request.ContextCityId??"";
        foreach(var city in cities){
            if(filter.Length>0 && filter!=city.SettlementGuid.ToString(CultureInfo.InvariantCulture))continue;
            if(city.Status!="City" || !city.IsAbleToProduce || city.AvailableConstructions==null)continue;
            var hits=city.AvailableConstructions.Where(item=>item!=null &&
                string.Equals(item.DefinitionName,name,StringComparison.OrdinalIgnoreCase)).Take(2).ToList();
            if(hits.Count==0)continue;
            if(hits.Count!=1 || hits[0].DefinitionName!=name)return "";
            var entry=hits[0];
            if(!entry.IsAvailable || entry.ProviderEmpireIndex!=-1 || entry.FailureFlags!="None" ||
                entry.FullFailureFlags!="None" || entry.IsSharedParticipation==true ||
                entry.Category=="EmpireWideConstructionParticipation")continue;
            string op=entry switch{
                {IsEmpireWideConstruction:true,IsPositionable:true,IsSharedParticipation:false}=>"start_shared",
                {IsEmpireWideConstruction:false,IsPositionable:false,Category:"SettlementImprovement"}=>"add",
                _=>""
            };
            if(op=="" || kind!=null && op!=kind)return "";
            kind=op;selected.Add(city.SettlementGuid);
        }
        if(selected.Count==0 || selected.Count>12)return "";
        string list=string.Join(", ",selected.Order().Select(id=>id.ToString(CultureInfo.InvariantCulture)));
        string label=$"\n- Own catalog F{meta.SandboxFrame} | {name} | Listed available in cityId=[{list}]. ";
        return label+(kind=="start_shared"
            ? "Preview the chosen city and item in map_city. Use city_queue op=start_shared with one item, x and y. Site validity still needs checking."
            : "Use city_queue op=add or top without coordinates. Check each city's own catalog before a batch.");
    }

    internal static string For(DefinitionInspectionRequestDto request, DefinitionInspectionDto result,
        EmpireCompleteHumanView view, string code)
    {
        if (code != "DefinitionNotFound" || result.Succeeded ||
            request.DefinitionType != DefinitionInspectionCodes.DefinitionTypeConstructible ||
            !DefinitionInspectionSession.MatchesRequest(request, result, view)) return string.Empty;

        if (string.IsNullOrWhiteSpace(request.ContextCityId))
            return "\nFor local construction IDs use view_panel(tab=\"cities\") and <cityId>:catalog. " +
                   "Copy DefinitionName exactly. A static card alone cannot establish local availability.";

        if (!ulong.TryParse(request.ContextCityId, NumberStyles.None, CultureInfo.InvariantCulture, out ulong id) ||
            id == 0 || view.Settlements.Where(s => s?.SettlementGuid == id).Take(2).ToArray() is not [var city])
            return string.Empty;

        string panel = $"\nYour menu at T{view.Meta.Turn} E{view.Meta.EmpireIndex} F{view.Meta.SandboxFrame} " +
            $"(separate observation): view_panel(tab=\"cities\",targetId=\"{id}:catalog\"). " +
            "Copy a DefinitionName exactly. Menu entries can have unmet requirements.";
        if (city.AvailableConstructions == null) return panel;
        var priority = city.Status == "City" && request.ContextCityId == id.ToString(CultureInfo.InvariantCulture)
            ? PlayerLookupRecovery.SamplePriority(request, result, view) : static (string _) => 0;
        var visible = city.AvailableConstructions.Where(row => row != null &&
                (row.ProviderEmpireIndex == -1 ||
                 row.ProviderEmpireIndex >= 0 && DiplomaticViewerRules.KnowsMajor(view.Meta, row.ProviderEmpireIndex)) &&
                row.DefinitionName is {Length: > 0 and <= 112} name &&
                name.All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-' or '.') &&
                !name.Equals(request.DefinitionName, StringComparison.OrdinalIgnoreCase))
            .GroupBy(row => row.DefinitionName, StringComparer.OrdinalIgnoreCase)
            .Where(group => group.Count() == 1).Select(group => group.First())
            .OrderByDescending(row => priority(row.DefinitionName)).Take(4)
            .Select(row => $"'{row.DefinitionName}' (IsAvailable={row.IsAvailable}" +
                (row.FullFailureFlags is {Length: > 0 and <= 110} flags && flags != "None" &&
                 flags.All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or ',' or ' ' or '|')
                    ? $", FullFailureFlags={flags}" : string.Empty) + ")")
            .ToArray();
        return visible.Length == 0 ? panel : panel + " Sample IDs: " + string.Join(", ", visible) + ".";
    }
}
