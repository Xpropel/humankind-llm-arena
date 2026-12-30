using System.Globalization;
using System.Text;
using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator.Tools;

// Pay the extra engine reads only for an explicit selection of one owned city.
// No request is made while constructing automatic turn prompts.
public sealed partial class InspectionAndMetaToolHandler
{
    public const int DefaultDistrictCatalogLiveCheckLimit = 6;
    public const int DefaultPlacementSurveyPageSize = 5;
    public const int DefaultPlacementSurveyPreviewLimit = 4;

    internal static async Task<(EmpireCompleteHumanView View,string Summary)> ReadDistrictCatalog(
        EmpireCompleteHumanView v,string target,
        Func<int,DistrictPlacementPreviewRequestDto,CancellationToken,Task<DistrictPlacementPreviewResponseDto?>> request,
        CancellationToken ct,
        int? maxLiveChecks = null,
        bool highCapacity = false)
    {
        var scope=EnginePanelInspector.ParseCitiesPanelTargetFilter(target);
        if(scope.SectionFilter!="districts")return (v,"");
        var city=MapIdentity.OwnCity(v,scope.CityQuery,out _);
        if(city==null || city.SettlementGuid==0 || city.Status!="City" || !v.Map.HexTilesIncluded)return (v,"");
        ulong id=city.SettlementGuid;
        var queued=city.ConstructionQueue.Where(q=>q.TargetTileIndex>=0).Select(q=>q.TargetTileIndex).ToHashSet();
        var rows=city.AvailableConstructions;
        var missing=rows.Where(r=>Surveyable(r) && (r.ValidPlacementTiles==null ||
            r.ValidPlacementTiles.All(t=>queued.Contains(t.TileIndex)))).ToArray();
        if(missing.Length==0)return (v,"");
        var snapshots=new List<AvailableConstructionDto>(rows);
        int read=0;
        var failures=new List<string>();
        int? liveCheckCap = (maxLiveChecks is int mc && mc > 0) ? mc : (highCapacity ? (int?)null : DefaultDistrictCatalogLiveCheckLimit);
        IEnumerable<AvailableConstructionDto> itemsToCheck = liveCheckCap is int lc ? missing.Take(lc) : missing;
        // Bound automatic cursor work in default mode; highCapacity or explicit limit scales cleanly.
        foreach(var item in itemsToCheck)
        {
            var result=await ReadCityPreview(v,city,item,request,ct,
                onFailure:reason=>failures.Add(item.DefinitionName+"="+reason));
            if(result==null || !result.Current(v,city,item))continue;
            snapshots[rows.IndexOf(item)]=result.Build;
            read++;
        }
        string note=$"City {id} · live checks for {read}/{missing.Length} district entries with no unqueued snapshot site. "+
            $"Use targetId=\"{id}:placements\" for all visible placement pages or map_city for one item.\n";
        if(failures.Count>0)note+="Unverified live placements · "+string.Join(", ",failures)+"\n";
        return (read==0?v:v.ForCatalog(city,snapshots),note);
    }

    private static bool Surveyable(AvailableConstructionDto item)=>item.IsPositionable==true &&
        item.AllowsBoroughExtension.HasValue && item.IsEmpireWideConstruction!=true && !IsNationalProjectDefinition(item) && EnginePanelInspector.RequiresMapHex(item);

    internal static async Task<ToolProcessOutcome> ReadPlacementPage(EmpireCompleteHumanView v,int seat,int turn,
        string selection,string? page,
        Func<int,DistrictPlacementPreviewRequestDto,CancellationToken,Task<DistrictPlacementPreviewResponseDto?>>? request,
        CancellationToken ct,
        int? pageSize = null,
        int? maxSiteSamples = null,
        bool highCapacity = false)
    {
        ToolProcessOutcome Invalid(string code,string note)=>new(false,$"ERROR [{code}] "+note,new(),v,code,"cities");
        bool own=v.Meta.EmpireIndex==seat && v.Meta.Turn==turn && seat>=0;
        int split=selection.LastIndexOf(':');
        if(!own || split<=0 || !selection[split..].Equals(":placements",StringComparison.OrdinalIgnoreCase))
            return Invalid("PlacementUnavailable","Select one controlled city by unique cityId:placements.");
        if(MapIdentity.OwnCity(v,selection[..split],out _) is not { Status:"City", SettlementGuid: >0 } city)
            return Invalid("PlacementUnavailable","Select one controlled city by unique cityId:placements.");
        ulong id=city.SettlementGuid;
        var choices=city.AvailableConstructions.Where(Surveyable).OrderBy(x=>x.DefinitionName,StringComparer.Ordinal).ToArray();
        // A disconnected read remains useful when the player's own snapshot contains
        // placement metadata. Keep the old refusal for an empty/unknown catalog so a
        // missing city menu is never presented as an empty placement survey.
        if(request==null && choices.Length==0)
            return Invalid("PlacementUnavailable","Live bridge connection is required for :placements survey.");
        int size = (pageSize is int ps && ps > 0)
            ? ps
            : (highCapacity ? Math.Max(DefaultPlacementSurveyPageSize, Math.Max(1, choices.Length)) : DefaultPlacementSurveyPageSize);
        int? siteSampleCap = (maxSiteSamples is int ms && ms > 0)
            ? ms
            : (highCapacity ? (int?)null : DefaultPlacementSurveyPreviewLimit);
        int pages=Math.Max(1,(int)(((long)choices.Length+size-1L)/size));
        if(!int.TryParse(page??"1",NumberStyles.None,CultureInfo.InvariantCulture,out int number) || number<1 || number>pages)
            return Invalid("InvalidPage",$"Use page=1 through {pages}.");
        var text=new StringBuilder($"City {id} · district survey {number}/{pages}");
        if(number<pages)text.Append($" | next page={number+1}");
        text.AppendLine();
        if(choices.Length==0)text.AppendLine("No available district with a live placement definition.");
        var builtByTile=city.Districts.Where(d=>d.DistrictType=="Extension").GroupBy(d=>d.TileIndex).ToDictionary(g=>g.Key,g=>g.First());
        var built=builtByTile.Keys.ToHashSet();
        var areas=v.Map.ExploredTerritories.Where(t=>t.OwnerEmpireIndex==seat && t.SettlementGuid==id).ToList();
        var hexes=LiveMapDatabase.BuildHexLookup(v);
        var known=LiveMapDatabase.BuildAppearedResourceSet(v);
        bool pollOff=EnginePanelInspector.IsPollutionDisabledInMatch(v);
        bool anyOverbuildShown=false;
        bool offline=request==null;
        bool snapshotMapAvailable=v.Map?.HexTilesIncluded==true &&
            v.UnavailableSections?.Contains("Domain1.Map")!=true &&
            v.UnavailableSections?.Contains("Domain4.Settlements")!=true;
        foreach(var c in choices.Skip((number-1)*size).Take(size))
        {
            text.Append("- ").Append(c.DefinitionName).Append(" · ");
            string? failure=null;
            CityPlacement? result = offline ? null : await ReadCityPreview(v,city,c,request!,ct,onFailure:reason=>failure=reason);
            if (offline)
            {
                int? rowCount=c.ValidPlacementTiles?.Count;
                int? total=c.ValidPlacementTilesTotalCount;
                bool metadataInvalid=total is < 0 || (total.HasValue && rowCount.HasValue && rowCount.Value>total.Value);
                bool completenessUnknown=!total.HasValue || c.ValidPlacementTilesTruncated is null || !rowCount.HasValue;
                bool partial=c.ValidPlacementTilesTruncated==true || (total.HasValue && rowCount.HasValue && rowCount.Value<total.Value);
                if (!snapshotMapAvailable)
                {
                    text.AppendLine("status=unknown (map or settlement section unavailable in this snapshot; live bridge not connected). ");
                    continue;
                }
                if (metadataInvalid)
                {
                    text.AppendLine("status=unknown (snapshot placement metadata is inconsistent; no sites inferred). ");
                    continue;
                }
                if (completenessUnknown && (!rowCount.HasValue || rowCount.Value==0) && total is null)
                {
                    text.AppendLine("status=unknown (snapshot contains no placement enumeration; live bridge not connected). ");
                    continue;
                }
                var offlineSites=LiveMapDatabase.ResolvePureEngineValidPlacementOptions(city,c,areas,hexes,v.Meta.WorldWidth,known);
                string rawWarning=ExtractorPlacementCheck.Notice(city,c,v.Meta.WorldWidth);
                if(rawWarning.Length!=0)text.Append(rawWarning+" ");
                var offlineChanges=offlineSites.Where(t=>built.Contains(t.TileIndex)).ToArray();
                string completeness=partial ? "truncated" : completenessUnknown ? "available, completeness unknown" : "available";
                string countLabel = completenessUnknown
                    ? $"candidates {offlineSites.Count}/unknown"
                    : $"sites {offlineSites.Count}/{total!.Value.ToString(CultureInfo.InvariantCulture)}";
                text.Append($"snapshot {completeness} · {countLabel}");
                if (c.ValidPlacementTileOrder is { Length: >0 } order) text.Append($" · order={order}");
                text.Append(" · live validation=unavailable");
                if (offlineChanges.Length>0) text.Append($" · ReplacesBuilt {offlineChanges.Length}");
                text.AppendLine();
                var shownOfflineSites = siteSampleCap is int offCap ? offlineSites.Take(offCap) : offlineSites;
                foreach(var t in shownOfflineSites)
                    text.AppendLine($"    ({t.Column},{t.Row}) · snapshot candidate{(built.Contains(t.TileIndex) ? " · ReplacesBuilt" : " · free")}");
                if (siteSampleCap is int shownOffCap && offlineSites.Count>shownOffCap) text.AppendLine($"    +{offlineSites.Count-shownOffCap} more snapshot candidates; inspect map_city for details.");
                if (partial || completenessUnknown)
                    text.AppendLine("    Missing locations remain unconfirmed. This read is informational and cannot authorize queueing.");
                if (offlineChanges.Length>0) anyOverbuildShown=true;
                continue;
            }
            if(result==null || !result.Current(v,city,c))
            {
                if(failure!=null)text.Append("status=").Append(failure).Append(". ");
                text.AppendLine("No confirmed evaluation. Refresh this item's map_city preview.");
                continue;
            }
            var sites=LiveMapDatabase.ResolvePureEngineValidPlacementOptions(city,result.Build,areas,hexes,v.Meta.WorldWidth,known);
            string detailWarning=ExtractorPlacementCheck.Notice(city,result.Build,v.Meta.WorldWidth);
            if(detailWarning.Length!=0)text.Append(detailWarning+" ");
            var changes=sites.Where(t=>built.Contains(t.TileIndex)).ToArray();
            var impact=BoroughImpact.Read(v,city,result);
            if(!c.IsAvailable)text.Append("catalog unavailable (").Append(c.FailureFlags).Append(") · ");
            text.Append($"explored · free {sites.Count-changes.Length}, ReplacesBuilt {changes.Length}");
            if (result.SnapshotOnlyTiles is {Count:>0} extra)
                text.Append($" | snapshot only {extra.Count} (placement unconfirmed, see map_city)");
            if (impact!=null && impact.Rule!="")text.Append(" | ").Append(impact.Rule);
            text.AppendLine();
            if (changes.Length>0) anyOverbuildShown=true;
            var shownChanges = siteSampleCap is int chCap ? changes.Take(chCap) : changes;
            foreach(var t in shownChanges)
                text.AppendLine($"    ({t.Column},{t.Row}) · {LiveMapDatabase.FormatOverbuildLossForPlacementSurvey(t, builtByTile.GetValueOrDefault(t.TileIndex), pollOff)} · {impact?.Describe(t.TileIndex,siteSampleCap,highCapacity)??"borough effect unknown"}");
            if (siteSampleCap is int shownChCap && changes.Length>shownChCap)text.AppendLine($"    +{changes.Length-shownChCap} more replacements via map_city.");
        }
        if (anyOverbuildShown) text.AppendLine(LiveMapDatabase.OverbuildSignClarityNote);
        text.Append("Inspect an item with map_city and previewItem. A queued site's prerequisites can change before completion.");
        return new(true,SanitizeWithWarning(text.ToString()),new(),v,TargetKey:"cities");
    }
}
