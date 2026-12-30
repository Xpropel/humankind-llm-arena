#nullable disable
using System.Collections.Generic;
using HumankindArena.Contracts;

namespace HumankindArena.PlayerScope
{
    // Occupation is an observation about one visible city center. It is never
    // proof of city ownership or permission to inspect the settlement.
    public static class CityControlVisibility
    {
        public static bool Bound(EmpireCompleteHumanView v)
        {
            var c=v?.Economy?.CityCounts;
            if (c==null)return true;
            if (c.ViewerEmpireIndex==null && c.Turn==null && c.SandboxFrame==null)
                return c.ArmyCount==null && v.Map?.VisibleOccupiedCities==null;
            var m=v.Meta;
            return m!=null && m.EmpireIndex>=0 && m.Turn>=0 && m.SandboxFrame>=0 &&
                c.ViewerEmpireIndex==m.EmpireIndex && c.Turn==m.Turn && c.SandboxFrame==m.SandboxFrame &&
                !(c.ArmyCount<0);
        }

        public static TerritoryCompleteState Center(EmpireCompleteHumanView v,OccupiedCityObservationDto row)
        {
            var m=v?.Meta;
            var map=v?.Map;
            if (m==null || m.EmpireIndex<0 || m.WorldWidth<=0 || map?.HexTilesIncluded!=true ||
                map.ExploredHexTiles==null || map.ExploredTerritories==null || v.Settlements==null ||
                !Bound(v) || !(v.Economy?.CityCounts?.OccupiedCityCount>0) || row?.IsCaptured!=true ||
                row.OriginalEmpireIndex!=m.EmpireIndex || row.SettlementGuid==0 || !(row.TerritoryIndex>=0) ||
                !(row.CenterTileIndex>=0) || row.CenterTileIndex>=(long)m.WorldWidth*m.WorldHeight ||
                !(row.ControllerEmpireIndex is int controller) || controller==m.EmpireIndex ||
                controller<0 || controller>=m.NumberOfMajorEmpires || !DiplomaticViewerRules.KnowsMajor(m,controller) ||
                v.Settlements.Exists(s=>s==null || s.SettlementGuid==row.SettlementGuid || s.TileIndex==row.CenterTileIndex))
                return null;

            int tile=row.CenterTileIndex.Value;
            var cells=map.ExploredHexTiles.FindAll(t=>t!=null && t.TileIndex==tile);
            if (cells.Count!=1 || cells[0].VisibilityState!="LiveVisible" || cells[0].TerritoryIndex!=row.TerritoryIndex ||
                cells[0].Column!=tile%m.WorldWidth || cells[0].Row!=tile/m.WorldWidth)return null;
            // Attached territories can reference the same settlement. Only the
            // territory containing its actual center can identify the city.
            var areas=map.ExploredTerritories.FindAll(t=>t!=null && t.TerritoryIndex==row.TerritoryIndex);
            if (areas.Count!=1)return null;
            var area=areas[0];
            return area.Claimed==true && area.IsOwnedByCity==true && area.SettlementStatus=="City" &&
                area.SettlementGuid==row.SettlementGuid && area.OwnerEmpireIndex==controller &&
                area.SettlementCenterTileIndex==tile ? area : null;
        }

        public static bool Safe(EmpireCompleteHumanView view)
        {
            if (!Bound(view))return false;
            var c=view?.Economy?.CityCounts;
            var rows=view?.Map?.VisibleOccupiedCities;
            if (rows==null)return true;
            if (view.Map.HexTilesIncluded!=true || c==null || !c.OccupiedCityCount.HasValue ||
                rows.Count>c.OccupiedCityCount)return false;
            var ids=new HashSet<ulong>();
            var sites=new HashSet<int>();
            foreach (var row in rows)
                if (Center(view,row)==null || !ids.Add(row.SettlementGuid) || !sites.Add(row.CenterTileIndex.Value))
                    return false;
            return true;
        }
    }
}
