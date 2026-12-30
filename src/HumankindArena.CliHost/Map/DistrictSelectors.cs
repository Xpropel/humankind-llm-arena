using System.Globalization;
using HumankindArena.Contracts;

namespace HumankindArena.CliHost;

public static partial class LiveMapDatabase
{
    // Target selection uses only this player's current public map. A district
    // can be visible while its settlement center and the rest of the city are not.
    private static Dictionary<int,ulong> CurrentDistrictSelectors(EmpireCompleteHumanView v)
    {
        var result=new Dictionary<int,ulong>();
        if(v?.Meta is not {IsAlive:true,WorldSeed:null,BridgeVersion:"0.6.20",
                EmpireIndex:>=0,Turn:>0,SandboxFrame:>=0,WorldWidth:>0,WorldHeight:>0,SeatObservationSequence:>0} m ||
            m.EmpireIndex>=m.NumberOfMajorEmpires || string.IsNullOrWhiteSpace(m.GameId) ||
            string.IsNullOrWhiteSpace(m.LoadId) || m.CapturedAtUtc==default ||
            v.Map is not {HexTilesIncluded:true,ExploredHexTiles:not null,ExploredTerritories:not null} map ||
            v.UnavailableSections is not {Count:0} || v.Settlements==null)return result;

        var foreign=map.ExploredTerritories.Where(t=>t!=null && t.TerritoryIndex>=0)
            .GroupBy(t=>t.TerritoryIndex).Where(g=>g.Count()==1 && g.First().OwnerEmpireIndex is int owner &&
                owner>=0 && owner<m.NumberOfMajorEmpires && owner!=m.EmpireIndex)
            .Select(g=>g.Key).ToHashSet();
        var own=v.Settlements.Where(s=>s?.Districts!=null).SelectMany(s=>s.Districts)
            .Where(d=>d!=null).ToArray();
        var ownGuids=own.Select(d=>d.DistrictGuid).ToHashSet();
        var ownTiles=own.Select(d=>d.TileIndex).ToHashSet();
        var seen=new HashSet<int>();var repeated=new HashSet<int>();
        var ids=new HashSet<ulong>();var repeatedIds=new HashSet<ulong>();
        foreach(var h in map.ExploredHexTiles)
        {
            if(h==null || h.TileIndex<0)continue;
            if(!seen.Add(h.TileIndex))repeated.Add(h.TileIndex);
            if(h.VisibilityState!="LiveVisible" || h.VisibleDistrictGuid is not ulong id || id==0)continue;
            if(!ids.Add(id))repeatedIds.Add(id);
            if(h.TileIndex>=(long)m.WorldWidth*m.WorldHeight || h.Column!=h.TileIndex%m.WorldWidth ||
                h.Row!=h.TileIndex/m.WorldWidth || !foreign.Contains(h.TerritoryIndex) ||
                ownGuids.Contains(id) || ownTiles.Contains(h.TileIndex) || id==h.VisibleArmyGuid ||
                string.IsNullOrWhiteSpace(h.DistrictName) || h.DistrictName.Equals("Unknown",StringComparison.OrdinalIgnoreCase) ||
                h.DistrictName.Contains("CampCenter",StringComparison.OrdinalIgnoreCase))continue;
            result[h.TileIndex]=id;
        }
        foreach(int tile in repeated)result.Remove(tile);
        if(repeatedIds.Count>0)
            foreach(var row in result.Where(r=>repeatedIds.Contains(r.Value)).ToArray())result.Remove(row.Key);
        return result;
    }

    // For the host's refusal message. Do not infer attacker eligibility, a
    // settlement ID, a hidden garrison or a usable route from a selector.
    public static string VisiblePreviewChoices(EmpireCompleteHumanView v,int tile)
    {
        if(!CurrentDistrictSelectors(v).TryGetValue(tile,out var id) ||
            v.Military?.VisibleForeignArmies is not {} armies || v.Military.OwnArmies is not {} own)return "";
        var hex=v.Map.ExploredHexTiles.Single(h=>h?.TileIndex==tile);
        if(hex.VisibleArmyGuid==0 || own.Any(a=>a==null || a.TileIndex==tile || a.ArmyGuid==hex.VisibleArmyGuid) ||
            armies.Where(a=>a!=null && (a.TileIndex==tile || a.ArmyGuid==hex.VisibleArmyGuid)).Take(2).ToArray() is not [var other] ||
            other.OwnerEmpireIndex<0 || other.OwnerEmpireIndex==v.Meta.EmpireIndex || other.ArmyGuid!=hex.VisibleArmyGuid ||
            other.TileIndex!=tile || other.Column!=hex.Column || other.Row!=hex.Row ||
            v.Map.ExploredHexTiles.Count(x=>x?.VisibilityState=="LiveVisible" && x.VisibleArmyGuid==hex.VisibleArmyGuid)!=1)return "";
        return FormattableString.Invariant($"At ({hex.Column},{hex.Row}) on your F{v.Meta.SandboxFrame} map, select either targetArmyId=\"{other.ArmyGuid}\" or targetDistrictId=\"{id}\". Omit the tile and other target fields. These identify visible targets only.");
    }
}
