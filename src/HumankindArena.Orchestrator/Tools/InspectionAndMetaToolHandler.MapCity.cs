using System.Globalization;
using System.Text;
using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator.Tools;

public sealed partial class InspectionAndMetaToolHandler
{
    private sealed record CityMapQuery(string? Id,string? Item,bool Compact,bool FreeOnly,int Page,
        int? Column,int? Row,string? Queued,string Refresh);

    private static async Task<ToolProcessOutcome> ReadMapCityAsync(
        ToolSessionContext ctx,EmpireCompleteHumanView view,Dictionary<string,string> args,
        List<(GameActionCommandDto Cmd,GameActionResultDto Res)> audited,CancellationToken ct)
    {
        if (ctx.EmpireIndex<0 || ctx.EmpireIndex!=view.Meta.EmpireIndex || ctx.Turn!=view.Meta.Turn)
            return new(false,"ERROR [MapUnavailable] The player or turn does not match.",audited,view,"MapUnavailable");
        string? cityId = args.GetValueOrDefault("cityId");
        string? previewItem = args.GetValueOrDefault("previewItem");
        bool compact = args.TryGetValue("compact", out string? cStr) && cStr.Equals("true", StringComparison.OrdinalIgnoreCase);
        bool freeOnly = args.TryGetValue("freeOnly", out string? fStr) && fStr.Equals("true", StringComparison.OrdinalIgnoreCase);

        int? x = ToolSessionContext.TryParseOptionalInt(args, "x");
        int? y = ToolSessionContext.TryParseOptionalInt(args, "y");
        if ((args.ContainsKey("x") || args.ContainsKey("y")) &&
            (x == null || y == null || string.IsNullOrWhiteSpace(previewItem)))
            return new ToolProcessOutcome(false, "ERROR: provide previewItem and both integer coordinates x and y.", audited, view, "InvalidPlacementTarget");
        int page=1;
        if(args.TryGetValue("page",out string? requested) && (string.IsNullOrWhiteSpace(previewItem) ||
            !int.TryParse(requested,System.Globalization.NumberStyles.None,System.Globalization.CultureInfo.InvariantCulture,out page) || page<1))
            return new(false,"ERROR [InvalidPage] Use a placement preview and page=1 or later.",audited,view,"InvalidPage");
        if (!string.IsNullOrWhiteSpace(previewItem) && ctx.EmpireIndex==view.Meta.EmpireIndex &&
            ctx.Turn==view.Meta.Turn && NationalProjectReadings.OwnFamily(view,previewItem.Trim()))
            return new(false,"ERROR [ProjectDefinitionRequired] This is a national project family. "+
                "Read it with inspect_definition(definitionType=constructible, definitionName="+previewItem.Trim()+
                ") and select the exact stage from the city catalogue.",audited,view,"ProjectDefinitionRequired");
        if (!string.IsNullOrWhiteSpace(cityId) && !string.IsNullOrWhiteSpace(previewItem) &&
            await ActionSites(view,ctx,cityId.Trim(),previewItem.Trim(),x,y,page,freeOnly,args,ct) is {} actionSites)
            return actionSites;
        var observation=new PlacementRead(view,null);
        if (!string.IsNullOrWhiteSpace(cityId) && !string.IsNullOrWhiteSpace(previewItem) && ctx.Bridge != null)
            observation=await ReadNationalPlacement(view,ctx.EmpireIndex,ctx.Turn,cityId.Trim(),previewItem.Trim(),
                x,y,ctx.Bridge.TryPreviewWonderPlacementAsync,ct) ??
                await TryHydrateLivePlacementPreviewAsync(view,ctx.EmpireIndex,ctx.Turn,
                    cityId.Trim(),previewItem.Trim(),x,y,ctx.Bridge.TryPreviewDistrictPlacementAsync,
                    token=>ctx.Bridge.ReadToolRefreshAsync(ctx.EmpireIndex,true,token,view),ct);
        // A parallel read batch publishes outcomes in request order, not frame order.
        // Only this map lens can use its refreshed copy. Never overwrite the shared seat frame.
        var live=observation.Placement;
        string? queued=x.HasValue && y.HasValue && (live!=null || observation.Failure is null or "NoCatalogMatch")
            ? ResolveQueuedSiteCard(observation.View,cityId,previewItem,x.Value,y.Value,live) : null;
        string check=observation.FirstIssue switch
        {
            null=>"",
            "ProjectDispatchUnavailable"=>" Read-only project preview retried once after dispatch was unavailable.",
            _=>$" Read-only refresh after {observation.FirstIssue}."
        };
        if(observation.Failure is string issue && issue.StartsWith("Project",StringComparison.Ordinal))
            return new(false,SanitizeWithWarning($"ERROR [PlacementUnverified] Empire-wide placement status={issue}.{check} "+
                "No order sent. This result does not establish that there are no sites. "+
                "Refresh the city's catalogue before selecting a location. "+(observation.Context??"")),
                audited,view,"PlacementUnverified",cityId??"");
        if (observation.Failure is "NoCatalogMatch" or "MultipleCatalogMatches" or "NoDistrictMetadata")
            return new(false,SanitizeWithWarning($"ERROR [PlacementUnverified] {observation.Failure}. "+
                observation.Context+(queued==null?"":"\n"+queued)),audited,view,"PlacementUnverified",cityId??"");
        if (observation.Failure is string placementFailure)
            return new(false,$"ERROR [PlacementUnverified] District placement status={placementFailure}.{check} " +
                "No current site list was confirmed. Refresh the city before selecting a site."+
                (observation.Context==null?"":" "+observation.Context),
                audited,view,"PlacementUnverified",cityId ?? "");

        // Uniform wording for the player's list, independent of any hidden or filtered sites.
        if(live?.Build.IsEmpireWideConstruction==true)
            check+=" Listed sites are preview candidates only. Unlisted sites are unconfirmed.";
        return RenderCityMap(ctx,view,audited,observation,
            new CityMapQuery(cityId,previewItem,compact,freeOnly,page,x,y,queued,check));
    }
}
