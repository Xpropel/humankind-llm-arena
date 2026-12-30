using HumankindArena.Contracts;

namespace HumankindArena.CliHost;

/// <summary>A single evaluation, kept separate from the original player snapshot.</summary>
public sealed record CityPlacement(ulong City,PlacementScope Scope,AvailableConstructionDto Build,
    BoroughLayout? Layout,DistrictPlacementOptionDto? Selected)
{
    // Preview and display must resolve to the same row. The exact identifier wins
    // over an unrelated title. Ambiguous aliases never select a provider.
    public static AvailableConstructionDto? ResolveDefinition(SettlementCompleteState city,string item,out bool multiple)
    {
        multiple=false;
        if (city.AvailableConstructions==null || string.IsNullOrWhiteSpace(item))return null;
        bool Exact(string? text)=>string.Equals(text,item,StringComparison.OrdinalIgnoreCase);
        var matches=city.AvailableConstructions.Where(c=>c!=null && Exact(c.DefinitionName)).Take(2).ToList();
        if(matches.Count==0)
            matches=city.AvailableConstructions.Where(c=>c!=null && (Exact(c.LocalizedName) ||
                Exact(OfficialEnglishLocalization.ResolveOfficialTitle(c.DefinitionName,c.LocalizedName)))).Take(2).ToList();
        multiple=matches.Count>1;
        return matches.Count==1 ? matches[0] : null;
    }

    // Informational positions only. Never pass them to queue, purchase or replacement calculations.
    public IReadOnlyList<SnapshotPlacementSiteDto>? SnapshotOnlyTiles { get; init; }

    public bool Current(EmpireCompleteHumanView view,SettlementCompleteState city,AvailableConstructionDto? item)=>
        item!=null && item.DefinitionName==Build.DefinitionName && city.SettlementGuid==City &&
        Scope.Same(PlacementIdentity.For(view.Meta,city));
}

/// <summary>
/// The native extension prerequisite checks the borough of each neighboring
/// district. All members of a borough share one flag. Only a complete, current
/// group can establish the effect of replacing one of its districts.
/// </summary>
public sealed class BoroughImpact
{
    private readonly Dictionary<int,BoroughGroup> _groups;
    private readonly Dictionary<int,HexTileCompleteState> _area;
    private readonly SettlementCompleteState _city;
    private readonly AvailableConstructionDto _build;
    private readonly BoroughLayout _rules;

    private BoroughImpact(Dictionary<int,BoroughGroup> groups,Dictionary<int,HexTileCompleteState> area,
        SettlementCompleteState city,AvailableConstructionDto build,BoroughLayout rules)
    {
        _groups=groups;_area=area;_city=city;_build=build;_rules=rules;
    }

    public static BoroughImpact? Read(EmpireCompleteHumanView v,SettlementCompleteState city,CityPlacement? placement)
    {
        if (placement?.Layout is not {Groups:not null, NeedsExtension:not null, Unrestricted:not null} info ||
            !v.Settlements.Contains(city) || v.Map.HexTilesIncluded!=true || city.SettlementGuid==0 ||
            !placement.Current(v,city,placement.Build) ||
            !city.AvailableConstructions.Any(x=>x.DefinitionName==placement.Build.DefinitionName &&
                x.AllowsBoroughExtension==placement.Build.AllowsBoroughExtension) ||
            !placement.Build.AllowsBoroughExtension.HasValue || info.NeedsExtension.Intersect(info.Unrestricted).Any())return null;
        var known=city.AvailableConstructions.Select(c=>c.DefinitionName)
            .Concat(city.ConstructionQueue.Select(q=>q.DefinitionName)).ToHashSet(StringComparer.Ordinal);
        if(info.NeedsExtension.Concat(info.Unrestricted).Any(name=>string.IsNullOrEmpty(name) || !known.Contains(name)))return null;
        var zones=v.Map.ExploredTerritories.Where(x=>x.SettlementGuid==city.SettlementGuid &&
            x.OwnerEmpireIndex==v.Meta.EmpireIndex).Select(x=>x.TerritoryIndex).ToHashSet();
        int width=v.Meta.WorldWidth;
        if(width<=0 || zones.Count==0)return null;
        var area=new Dictionary<int,HexTileCompleteState>();
        foreach(var tile in v.Map.ExploredHexTiles.Where(t=>zones.Contains(t.TerritoryIndex) &&
            t.VisibilityState is "LiveVisible" or "ExploredFogged" or "Detected"))
            if(tile.TileIndex<0 || tile.TileIndex>=(long)width*v.Meta.WorldHeight || tile.Column!=tile.TileIndex%width ||
                tile.Row!=tile.TileIndex/width || !area.TryAdd(tile.TileIndex,tile))return null;
        var districts=new Dictionary<int,DistrictCompleteState>();
        foreach(var d in city.Districts.Where(d=>area.ContainsKey(d.TileIndex)))
            if(!districts.TryAdd(d.TileIndex,d))return null;
        var groups=new Dictionary<int,BoroughGroup>();
        foreach(var g in info.Groups)
        {
            if(g?.Sites is not {Count:>0} || g.Contributors==null || g.CanExtend!=(g.Contributors.Count>0))return null;
            var allowed=new HashSet<int>();
            foreach(int at in g.Sites)
            {
                if(!groups.TryAdd(at,g) || !districts.TryGetValue(at,out var d) ||
                    !d.AllowsBoroughExtension.HasValue || string.IsNullOrWhiteSpace(d.DefinitionName) ||
                    d.DefinitionName!=area[at].DistrictName || d.Column!=area[at].Column || d.Row!=area[at].Row)return null;
                if(d.AllowsBoroughExtension==true)allowed.Add(at);
            }
            if(allowed.Count!=g.Contributors.Count || !allowed.SetEquals(g.Contributors))return null;
        }
        return new BoroughImpact(groups,area,city,placement.Build,info);
    }

    public string Rule => _rules.Needs(_build.DefinitionName) switch
    {
        true=>"Needs an adjacent extendable borough.",
        false=>"No extendable-borough prerequisite for this item.",
        _=>""
    };

    // Only mark sites whose entire six-neighbor ring can be evaluated on
    // the current map. The engine's own entries handle wrap and row parity.
    private bool SoleNeighbor(int at,BoroughGroup group)
    {
        if(!_area.TryGetValue(at,out var tile) || tile.Neighbors?.Count!=6)return false;
        bool linked=false;
        var seen=new HashSet<int>();
        foreach(var edge in tile.Neighbors)
        {
            if(!seen.Add(edge.TileIndex) || !_area.TryGetValue(edge.TileIndex,out var other) ||
                other.Column!=edge.Column || other.Row!=edge.Row ||
                !other.Neighbors.Any(e=>e.TileIndex==at))return false;
            if(_groups.TryGetValue(other.TileIndex,out var owner))
            {
                if(owner==group)linked=true;
                else if(owner.CanExtend)return false;
            }
            else if(!string.IsNullOrEmpty(other.DistrictName) && !_city.Districts.Any(d=>d.TileIndex==other.TileIndex &&
                d.DistrictType is "Exploitation" or "Ruin"))return false;
        }
        return linked;
    }

    public const int DefaultSoleNeighborSampleLimit = 6;

    public string Describe(int replaced) =>
        Describe(replaced, maxAffectedSites: DefaultSoleNeighborSampleLimit, highCapacity: false);

    public string Describe(int replaced, int? maxAffectedSites, bool highCapacity = false)
    {
        if(!_groups.TryGetValue(replaced,out var part))return "Borough extension unknown";
        int before=part.Contributors.Count;
        int after=before-(part.Contributors.Contains(replaced)?1:0)+(_build.AllowsBoroughExtension==true?1:0);
        if(before==after)return part.CanExtend?"Borough stays extendable":"Borough stays non-extending";
        if(after>0)return (before==0?"Borough gains extension":"Borough stays extendable")+
            $" ({before} → {after} enabling districts)";
        // A different connected district can keep every neighbor eligible.
        // Never turn a structural warning into a rejection or an order.
        string warning="Borough loses extension if replaced now (last enabling district)";
        string XY(int site)=>$"({_area[site].Column},{_area[site].Row})";
        var queued=_city.ConstructionQueue.Where(q=>q.TargetTileIndex>=0 &&
            _rules.Needs(q.DefinitionName)==true && SoleNeighbor(q.TargetTileIndex,part)).ToList();
        if(queued.Count>0)
            warning+=" | Recheck queued sites "+string.Join(", ",queued.Select(q=>$"#{q.QueueIndex} {XY(q.TargetTileIndex)}"));
        var sites=_city.AvailableConstructions.Where(c=>c.IsAvailable && _rules.Needs(c.DefinitionName)==true)
            .SelectMany(c=>c.ValidPlacementTiles).Select(x=>x.TileIndex).Distinct().Where(i=>i!=replaced &&
                !_city.ConstructionQueue.Any(q=>q.TargetTileIndex==i) && SoleNeighbor(i,part)).OrderBy(i=>i).ToList();
        if(sites.Count>0)
        {
            int? sampleLimit=(maxAffectedSites is int limit && limit>0)
                ? limit
                : (highCapacity ? (int?)null : DefaultSoleNeighborSampleLimit);
            var shownSites=sampleLimit is int cap ? sites.Take(cap) : sites;
            string suffix=sampleLimit is int shownCap && sites.Count>shownCap ? " …" : string.Empty;
            warning+=$" | {sites.Count} recorded sites lose their only adjacent extendable borough "+
                string.Join(" ",shownSites.Select(XY))+suffix;
        }
        return warning;
    }
}
