using System.Globalization;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator.Tools;

public sealed partial class InspectionAndMetaToolHandler
{
    // A positionable city action has its own cursor. Never generate a district
    // order, merge snapshot sites, expose a global ID or retry a different entry.
    private static async Task<ToolProcessOutcome?> ActionSites(EmpireCompleteHumanView view,ToolSessionContext ctx,
        string cityInput,string itemInput,int? x,int? y,int page,bool freeOnly,Dictionary<string,string> args,CancellationToken ct)
    {
        if (!ActionAvailabilityEvaluator.SupportsBridgeVersion(view,0,6,20))return null;
        var (city,_,ambiguous)=LiveMapDatabase.ResolveMapCity(view,cityInput);
        if (city==null || ambiguous)return null;
        var row=CityPlacement.ResolveDefinition(city,itemInput,out bool duplicates);
        if (duplicates || row?.Category!="ConstructibleAction" || !LiveMapDatabase.NoDistrictMetadata(view,row))return null;
        string target=city.SettlementGuid.ToString(CultureInfo.InvariantCulture);
        ToolProcessOutcome Unverified()=>new(false,
            "ERROR [PlacementUnverified] NoDistrictMetadata. No verified city action sites for this selection.",
            new(),view,"PlacementUnverified",target);
        if(ctx.EmpireIndex!=view.Meta.EmpireIndex || ctx.Turn!=view.Meta.Turn ||
            CityActionSitesGuard.Select(view,city,row) is not {} query || ctx.Bridge==null)return Unverified();
        if (args.Keys.Any(k=>!TurnToolCatalog.AllSpecs["map_city"].ParameterNames.Contains(k,StringComparer.Ordinal)) ||
            args.TryGetValue("compact",out var compact) && !bool.TryParse(compact,out _) ||
            args.TryGetValue("freeOnly",out var free) && !bool.TryParse(free,out _))
            return new(false,"ERROR [InvalidArguments] Invalid city action preview parameter.",new(),view,"InvalidArguments",target);
        if (freeOnly)return new(false,"ERROR [InvalidActionFilter] A city action targets existing districts.",
            new(),view,"InvalidActionFilter",target);
        int? selected=null;
        int width=view.Meta.WorldWidth;
        if(x.HasValue || y.HasValue)
        {
            if (x is not int col || y is not int line || col<0 || line<0 || line>=view.Meta.WorldHeight ||
                col>=width || (long)line*width+col>int.MaxValue ||
                !CityActionSitesGuard.SelectableCell(query,view,line*width+col))return Unverified();
            selected=line*width+col;
        }
        var answer=await ctx.Bridge.TryCityActionSitesAsync(query,view,ct);
        if (answer==null || !answer.InScope(query,view))return Unverified();
        var lines=new List<string>
        {
            $"Read-only city action · cityId={target} T{query.Source.Turn} F{answer.ResultFrame} · {row.DefinitionName} ({answer.ActionType})",
            "Only sites confirmed in this player's city view are shown. No order submitted.",
            "For ConstructibleAction_RazeDistrict, execute via city_queue(op=\"add\"|\"top\", cityId, item=\"ConstructibleAction_RazeDistrict\", x, y) on a confirmed LiveVisible site above; other ConstructibleAction entries remain preview-only and city_admin(op=\"remove_improvement\") handles built Infrastructures only."
        };
        var visible=answer.Sites.Where(s=>!selected.HasValue || selected==s.TileIndex).ToArray();
        if (visible.Length==0)
            lines.Add(selected.HasValue ? "The selected cell was not among the confirmed sites." :
                "No confirmed sites in this visible selection.");
        foreach (var site in visible)
        {
            int tile=site.TileIndex!.Value;
            string condition=site.ConditionFlags==null?"":" · ConditionFlags="+site.ConditionFlags;
            lines.Add($"({tile%width},{tile/width}){condition}");
        }
        if (!PanelPages.TryRead(SanitizeWithWarning(string.Join("\n",lines)),page.ToString(CultureInfo.InvariantCulture),
                out var text,MapPageCharacters,"City action sites"))
            return new(false,text,new(),view,"InvalidPage",target);
        return new(true,text,new(),view,TargetKey:target);
    }
}
