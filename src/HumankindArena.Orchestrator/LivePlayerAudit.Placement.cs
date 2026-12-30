using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

internal static partial class LivePlayerAudit
{
    // Operator-only, single-seat placement audit. The standard player-frame
    // denominator is independent of these on-demand, non-mutating observations.
    internal sealed record PlacementChoice(int Seat,ulong? City=null,string? Definition=null,
        int? X=null,int? Y=null,bool Overbuild=false)
    {
        internal static PlacementChoice Parse(string[] args)
        {
            var seen=new HashSet<string>();
            int? seat=null,x=null,y=null;
            ulong? city=null;
            string? name=null;
            bool replace=false;
            for (int i=0;i<args.Length;i++)
            {
                string key=args[i];
                if(!seen.Add(key))throw new ArgumentException(Usage);
                if(key=="--overbuild"){replace=true;continue;}
                if(++i>=args.Length)throw new ArgumentException(Usage);
                string value=args[i];
                int Number()=>int.TryParse(value,NumberStyles.None,CultureInfo.InvariantCulture,out int n)
                    ? n : throw new ArgumentException(Usage);
                switch(key)
                {
                    case "--seat":seat=Number();break;
                    case "--x":x=Number();break;
                    case "--y":y=Number();break;
                    case "--city" when ulong.TryParse(value,NumberStyles.None,CultureInfo.InvariantCulture,out var id)
                        && id!=0:city=id;break;
                    case "--definition" when !string.IsNullOrWhiteSpace(value):name=value;break;
                    default:throw new ArgumentException(Usage);
                }
            }
            if(seat==null || x.HasValue!=y.HasValue || x.HasValue && (city==null || name==null))
                throw new ArgumentException(Usage);
            return new(seat.Value,city,name,x,y,replace);
        }
    }

    private static async Task<int> AuditPlacementAsync(BridgeApiClient bridge,string[] args,TextWriter output,CancellationToken ct)
    {
        var choice=PlacementChoice.Parse(args);
        try
        {
            var game=await bridge.GetOverviewAsync(true,ct);
            bool Id(string? id)=>Guid.TryParseExact(id,"N",out var value) && value!=Guid.Empty;
            if(game.PluginVersion!=Version || game.Turn is not >=0 || game.SandboxFrame is not >=0 ||
                !game.IsInGame || !Id(game.Modules?.Bridge) || !Id(game.Modules?.Contracts) ||
                !Id(game.Modules?.Simulation) || game.Modules?.Contracts!=typeof(EmpireCompleteHumanView).Module.ModuleVersionId.ToString("N") ||
                game.MajorEmpires.Count(e=>e.EmpireIndex==choice.Seat)!=1)
                throw new AuditFailure("Version, modules or seat unavailable.");
            bridge.BindLiveMatch(game);
            bridge.BindPlayerTurn(game.Turn.Value);
            var view=await bridge.GetEmpireHumanViewAsync(choice.Seat,true,false,ct)
                ?? throw new AuditFailure("Player view unavailable.");
            CheckScope(game,choice.Seat,view);
            if(view.Meta.SandboxFrame!=game.SandboxFrame || view.Meta.CapturedAtUtc!=game.CapturedAtUtc)
                throw new AuditFailure("Overview and seat frame do not match.");
            var report=await ObservePlacementAsync(view,choice,bridge.TryPreviewDistrictPlacementAsync,ct);
            output.WriteLine(JsonSerializer.Serialize(new{
                Source="map_city.placement-preview",Protocol=Version,Modules=game.Modules,
                Host=typeof(LivePlayerAudit).Module.ModuleVersionId.ToString("N"),
                Client=typeof(LiveMapDatabase).Module.ModuleVersionId.ToString("N"),
                Seat=choice.Seat,view.Meta.Turn,Frame=view.Meta.SandboxFrame,view.Meta.CapturedAtUtc,
                report.ResultFrame,report.Status,report.SelectionSha256,report.EvaluatedSites,
                report.TooltipStatus,report.Fields,report.Selected,
                EvidenceKind="OperatorReadOnlyPreview",FieldsScope="FinalEvaluatedSites",
                GateEligible=false,ModelDelivery="NotMeasured"
            }));
            return report.Status=="Completed" ? 0 : 2;
        }
        catch(AuditFailure ex){output.WriteLine("[placement audit] "+ex.Message);}
        catch(Exception ex) when (ex is InvalidDataException or JsonException or HttpRequestException or OperationCanceledException)
        { output.WriteLine("[placement audit] "+ex.GetType().Name); }
        return 1;
    }

    internal sealed record PlacementEvidence(string Status,int? ResultFrame=null,string? SelectionSha256=null,
        int? EvaluatedSites=null,string? TooltipStatus=null,string[]? Fields=null,SelectedPlacement? Selected=null);

    // Fields remains the historical union of the final evaluated candidates.
    // The selected site is one row of that same response. Neither records what a
    // model received, a successful order or an additional player frame.
    internal sealed record SelectedPlacement(string Origin,string TargetSha256,string ResultSha256,
        int? DiscoveryFrame,string? DiscoverySha256,bool TooltipConfirmed,string? TooltipFailureFlags,string[] Fields);

    private static string PlacementHash<T>(T value)=>
        Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(value)));

    internal static async Task<PlacementEvidence> ObservePlacementAsync(
        EmpireCompleteHumanView view,PlacementChoice choice,
        Func<int,DistrictPlacementPreviewRequestDto,CancellationToken,Task<DistrictPlacementPreviewResponseDto?>> read,
        CancellationToken ct)
    {
        var meta=view.Meta;
        if (meta.EmpireIndex!=choice.Seat || meta.WorldSeed.HasValue || view.UnavailableSections.Count!=0 ||
            !view.Map.HexTilesIncluded || meta.WorldWidth<=0 || meta.WorldHeight<=0 ||
            !PlayerViewBoundary.SupportsLiveOrders(meta.BridgeVersion) || choice.X.HasValue!=choice.Y.HasValue)
            return new("ScopeUnavailable");

        // Choose one row only, using the player's catalog. No map-wide requests.
        var candidates=from city in view.Settlements
            where city.SettlementGuid!=0 && (choice.City==null || city.SettlementGuid==choice.City)
                && view.Settlements.Count(c=>c.SettlementGuid==city.SettlementGuid)==1
            from item in city.AvailableConstructions
            where item.IsPositionable==true && item.IsEmpireWideConstruction!=true &&
                item.IsArtificialWonder!=true && !InspectionAndMetaToolHandler.IsNationalProjectDefinition(item) &&
                !string.IsNullOrWhiteSpace(item.DefinitionName) &&
                (choice.Definition==null || item.DefinitionName==choice.Definition) &&
                city.AvailableConstructions.Count(row=>row.DefinitionName==item.DefinitionName)==1
            let existing=city.Districts.Where(d=>d.DistrictType=="Extension").Select(d=>d.TileIndex).ToHashSet()
            orderby item.IsAvailable descending, item.ValidPlacementTiles.Any(t=>existing.Contains(t.TileIndex)) descending,
                item.ValidPlacementTiles.Count descending
            select new{city,item,existing};
        var pair=candidates.FirstOrDefault();
        if(pair==null)return new("NoSelection");
        var scope=PlacementIdentity.For(meta,pair.city);
        ulong cityId=pair.city.SettlementGuid;
        string definition=pair.item.DefinitionName;
        if(!scope.Valid(choice.Seat))return new("ScopeUnavailable");
        if(choice.X.HasValue)
        {
            var targets=view.Map.ExploredHexTiles.Where(h=>h.Column==choice.X && h.Row==choice.Y &&
                PlayerViewBoundary.ExploredSite(h)).Take(2).ToArray();
            if(targets.Length!=1 || choice.Overbuild && !pair.existing.Contains(targets[0].TileIndex) ||
                !view.Map.ExploredTerritories.Any(t=>t.TerritoryIndex==targets[0].TerritoryIndex &&
                    t.OwnerEmpireIndex==choice.Seat && t.SettlementGuid==pair.city.SettlementGuid))
                return new("SelectionUnavailable");
        }

        string? issue=null;
        int? frame=null;
        string? hash=null,discoveryHash=null;
        int? discoveryFrame=null;
        int? x=choice.X,y=choice.Y;
        async Task<DistrictPlacementPreviewResponseDto?> Request(int seat,DistrictPlacementPreviewRequestDto q,CancellationToken token)
        {
            if(seat!=choice.Seat || q.SettlementGuid!=cityId || q.DistrictDefinitionName!=definition ||
                q.BreakdownColumn!=x || q.BreakdownRow!=y || !scope.Same(q.Scope))return null;
            hash=PlacementHash(q);
            var answer=await read(seat,q,token);
            if(answer is {Succeeded:true} && answer.RequestStatus!="Completed")return null;
            return hash==PlacementHash(q) && scope.Same(q.Scope) ? answer : null;
        }
        Task<CityPlacement?> Query()=>InspectionAndMetaToolHandler.ReadCityPreview(
            view,pair.city,pair.item,Request,ct,x,y,reason=>issue=reason,result=>frame=result);
        var sites=await Query();
        if(sites==null)return new(issue??"Unavailable");
        if(!choice.X.HasValue && sites.Build.ValidPlacementTiles.Count==0)
            return new(choice.Overbuild?"NoOverbuildSite":"NoEvaluatedSite",frame,hash,sites.Build.ValidPlacementTiles.Count);
        if(!choice.X.HasValue)
        {
            var target=sites.Build.ValidPlacementTiles
                .Where(t=>!choice.Overbuild || pair.existing.Contains(t.TileIndex))
                .OrderByDescending(t=>pair.existing.Contains(t.TileIndex))
                .ThenByDescending(t=>t.ExploitationTiles!=null?t.ExploitationTiles.Count:-1).FirstOrDefault();
            if(target==null)return new("NoOverbuildSite");
            discoveryFrame=frame;
            discoveryHash=hash;
            x=target.Column;y=target.Row;
            int tile=target.TileIndex,zone=target.TerritoryIndex;
            frame=null;hash=null;
            sites=await Query();
            if(sites==null)return new(issue??"Unavailable");
            if(frame<discoveryFrame || sites.Selected?.TileIndex!=tile || sites.Selected.TerritoryIndex!=zone)
                return new("SiteChanged");
        }
        var selected=sites.Selected;
        if(selected==null || selected.Column!=x || selected.Row!=y ||
            selected.Column<0 || selected.Column>=meta.WorldWidth || selected.Row<0 || selected.Row>=meta.WorldHeight ||
            selected.TileIndex!=(long)selected.Row*meta.WorldWidth+selected.Column ||
            sites.Build.ValidPlacementTiles.Count(t=>t.Column==x && t.Row==y)!=1 ||
            !sites.Build.ValidPlacementTiles.Contains(selected))return new("SiteUnavailable");
        if(frame==null || hash==null || !scope.Same(sites.Scope) || !sites.Current(view,pair.city,pair.item) ||
            sites.City!=cityId || sites.Build.DefinitionName!=definition ||
            !view.Settlements.Contains(pair.city) || !pair.city.AvailableConstructions.Contains(pair.item) ||
            view.UnavailableSections.Count!=0 || view.Meta.WorldSeed.HasValue)return new("Stale");

        // Target is comparable only within controlled copies of the same scenario.
        // Authorization always depends on the exact request (including load and queue).
        string targetHash=PlacementHash(new{choice.Seat,scope.Turn,meta.WorldWidth,meta.WorldHeight,cityId,
            definition,selected.TileIndex,selected.TerritoryIndex,selected.Column,selected.Row});
        string resultHash=PlacementHash(new{Request=hash,Frame=frame,Site=selected});
        var fields=new SortedSet<string>(StringComparer.Ordinal);
        // Count only populated fields. Zero and false are readings. An empty array
        // proves nothing about its element properties. No row values are logged.
        void Observe(object value)
        {
            var type=value.GetType();
            foreach(var property in type.GetProperties())
            {
                var item=property.GetValue(value);
                if(item==null || item is string text && string.IsNullOrWhiteSpace(text))continue;
                if(item is System.Collections.IList list)
                {
                    if(list.Count==0)continue;
                    foreach(object child in list)Observe(child);
                }
                if(item is FimsDto yields)
                {
                    if(!yields.GetType().GetProperties().Any(p=>p.GetValue(yields)!=null))continue;
                    Observe(yields);
                }
                fields.Add(type.Name+"."+property.Name);
            }
        }
        Observe(selected);
        var confirmed=selected.BreakdownRequestStatus=="Completed" && selected.BreakdownFailureFlags=="None" &&
            selected.HasExactEngineBreakdown && fields.Contains(nameof(DistrictPlacementOptionDto)+"."+
                nameof(DistrictPlacementOptionDto.BreakdownDistrictGain));
        var detail=new SelectedPlacement(choice.X.HasValue?"ExplicitCoordinates":"OperatorCandidate",
            targetHash,resultHash,discoveryFrame,discoveryHash,confirmed,selected.BreakdownFailureFlags,fields.ToArray());
        foreach(var site in sites.Build.ValidPlacementTiles)
            if(!ReferenceEquals(site,selected))Observe(site);
        return new("Completed",frame,hash,sites.Build.ValidPlacementTiles.Count,
            selected.BreakdownRequestStatus,fields.ToArray(),detail);
    }
}
