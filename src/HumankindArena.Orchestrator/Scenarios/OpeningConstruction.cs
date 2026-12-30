using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;

// Optional operator assertions on the final, stable observation. No selection,
// order, state change or cross-player lookup is made from a check.
internal sealed class OpeningConstruction
{
    public string Kind { get; set; } = "";
    public ulong? CityId { get; set; }
    public int? Tile { get; set; }
    public int? Territory { get; set; }
    public string? Definition { get; set; }
    public string? Family { get; set; }
    public string[]? ExactQueue { get; set; }
    public decimal? ExactPopulation { get; set; }

    private static bool Key(string? s)=>!string.IsNullOrWhiteSpace(s) && s==s.Trim() && !s.Any(char.IsControl);
    internal bool Valid()
    {
        if (Kind=="Population")
            return CityId>0 && ExactPopulation>=0 && Tile==null && Territory==null && Definition==null && Family==null && ExactQueue==null;
        if (ExactPopulation.HasValue)return false;
        if (Kind is "WonderClaim" or "WonderReleased")
            return CityId==null && Tile==null && Territory==null && Family==null && ExactQueue==null && Key(Definition);
        if (CityId is not >0)return false;
        if (Kind=="Queue")
            return ExactQueue!=null && ExactQueue.All(Key) && Tile==null && Territory==null && Definition==null && Family==null;
        if (ExactQueue!=null)return false;
        if (Kind=="Attachment")return Territory>=0 && Tile==null && Definition==null && Family==null;
        if (Territory!=null || !Key(Definition))return false;
        if (Kind=="NationalSite")return Tile>=0 && Key(Family);
        if (Family!=null)return false;
        if (Kind=="Infrastructure")return Tile==null;
        return Tile>=0 && Kind is "District" or "CampExtractor" or "WonderSite" or "Participant" or "NotParticipating";
    }

    private static T? One<T>(IEnumerable<T>? rows,Func<T,bool> match) where T:class =>
        rows?.Where(x=>x!=null && match(x)).Take(2).ToArray() is [var row] ? row : null;

    internal bool Matches(EmpireCompleteHumanView v,int seat)
    {
        if (!Valid() || seat<0 || v.Meta.EmpireIndex!=seat || v.Meta.SandboxFrame<0 ||
            v.UnavailableSections?.Count!=0 || !v.Meta.IsAlive)return false;
        var w=v.WondersAndProjects;
        var wonder=One(w?.ArtificialWonders,x=>x.DefinitionName==Definition);
        bool Ours()=>wonder!=null && wonder.IsClaimedByViewer && !wonder.IsBuilt && wonder.ClaimerEmpireIndex==seat &&
            wonder.ClaimedByEmpireIndex==seat && wonder.CurrentEmpireIndex==seat;
        if (Kind is "WonderClaim" or "WonderReleased")
        {
            if (wonder==null || wonder.IsBuilt || wonder.IsInConstruction || wonder.BuiltTileIndex>=0 ||
                wonder.PlacementSettlementGuid!=0 ||
                w?.EmpireWideConstructions?.Any(x=>x.EmpireIndex==seat && x.DefinitionName==Definition)!=false)return false;
            return Kind=="WonderClaim" ? Ours() && wonder.Status=="Claimed" :
                wonder.Status=="Unclaimed" && !wonder.IsClaimedByViewer && wonder.ClaimerEmpireIndex is not >=0 &&
                wonder.ClaimedByEmpireIndex is not >=0 && wonder.CurrentEmpireIndex is not >=0;
        }
        var city=One(v.Settlements,s=>s.SettlementGuid==CityId);
        if (city==null || city.Status!=(Kind=="CampExtractor"?"Camp":"City"))return false;
        if (Kind=="Population")return city.LiveMeasures?.ExactYields?.Population==ExactPopulation;
        bool VerifiedQueue()=>city.ConstructionQueue!=null && city.ObservedConstructionQueueLength==city.ConstructionQueue.Count &&
            (city.ConstructionQueue.Count==0 || QueueIdentity.For(v,CityId)!=null);
        if (Kind=="Queue")
            return VerifiedQueue() && city.ConstructionQueue.OrderBy(q=>q.QueueIndex)
                .Select(q=>q.DefinitionName).SequenceEqual(ExactQueue!,StringComparer.Ordinal);
        if (Kind=="Infrastructure")
            return city.BuiltInfrastructuresObserved==true && One(city.BuiltInfrastructures,x=>x.DefinitionName==Definition)!=null;
        if (Kind=="Attachment")
        {
            var area=One(v.Map?.ExploredTerritories,t=>t.TerritoryIndex==Territory);
            return area!=null && area.OwnerEmpireIndex==seat && area.SettlementGuid==CityId &&
                area.SettlementStatus=="City" && city.MainTerritoryIndex!=Territory &&
                city.AttachedTerritoryIndices?.Count(t=>t==Territory)==1 &&
                !v.Settlements.Any(s=>s.SettlementGuid!=CityId && (s.MainTerritoryIndex==Territory ||
                    s.AttachedTerritoryIndices?.Contains(area.TerritoryIndex)==true));
        }
        if (Tile is not int tile || tile<0 || v.Meta.WorldWidth<=0 || tile>=(long)v.Meta.WorldWidth*v.Meta.WorldHeight)return false;
        var project=One(w?.EmpireWideConstructions,p=>p.EmpireIndex==seat && p.DefinitionName==Definition && p.IsAllocated &&
            p.Status is "InConstruction" or "Freezed");
        bool active=project is {VisibleSiteOnly:false} && project.TileIndex==tile;
        if (Kind is "Participant" or "NotParticipating")
            return active && VerifiedQueue() &&
                ReferenceEquals(project,SharedProjectExit.Find(v,city.SettlementGuid,project!.ParticipationDefinitionName,Kind=="Participant"));

        if (v.Map?.ExploredHexTiles==null || v.Map.ExploredTerritories==null || city.AttachedTerritoryIndices==null ||
            !EditableQueueToolHandler.CurrentSite(v,city,tile,out _))return false;
        if (Kind=="WonderSite")
            return active && project!.IsArtificialWonder==true && Ours() && wonder!.Status=="InConstruction" &&
                wonder.IsInConstruction && wonder.BuiltTileIndex==tile && wonder.PlacementSettlementGuid==CityId &&
                Key(wonder.ParticipationDefinitionName) && wonder.ParticipationDefinitionName==project.ParticipationDefinitionName;
        var district=One(city.Districts,d=>d.TileIndex==tile);
        if (district==null || district.DefinitionName!=Definition || district.DistrictGuid==0)return false;
        if (Kind=="District")return true;
        if (Kind=="CampExtractor")
            return One(v.Map.ExploredTerritories,t=>t.TerritoryIndex==city.MainTerritoryIndex) is {SettlementStatus:"Camp"} campArea &&
                campArea.OwnerEmpireIndex==seat && campArea.SettlementGuid==CityId &&
                One(v.Map.ExploredHexTiles,h=>h.TileIndex==tile)?.TerritoryIndex==city.MainTerritoryIndex;
        if (!active || project!.IsArtificialWonder!=false || Kind!="NationalSite" || w==null)return false;
        var stage=One(w.NationalProjectDefinitions,d=>d.DefinitionName==Definition && d.ViewerEmpireIndex==seat);
        var family=One(w.NationalProjects,p=>p.EmpireIndex==seat && p.IsOwnEmpire && p.Family==Family);
        return stage!=null && stage.Family==Family && family!=null && family.IsPlacedOnTerrain==true &&
            family.TileIndex==tile && family.CurrentTileIndex==tile && family.DistrictGuid==district.DistrictGuid;
    }
}
