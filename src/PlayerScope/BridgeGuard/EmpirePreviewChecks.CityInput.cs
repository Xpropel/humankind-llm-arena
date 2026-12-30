#nullable disable
using System;
using System.Collections.Generic;
using HumankindArena.Contracts;

namespace HumankindArena.PlayerScope
{
    public static partial class EmpirePreviewChecks
    {
        private static bool CurrentCityInput(EmpireCompleteHumanView view) =>
            Version.TryParse(view?.Meta?.BridgeVersion,out var version) && version>=new Version(0,6,20);

        private static bool MatchesWorkplaces(EmpireCompleteHumanView view,NativeEmpireQueryRequest q)
        {
            if(!q.SettlementGuid.HasValue || !OwnsSettlement(view,q.SettlementGuid.Value) ||
                string.IsNullOrWhiteSpace(q.OriginWorkplace) || string.IsNullOrWhiteSpace(q.DestinationWorkplace) ||
                string.Equals(q.OriginWorkplace,q.DestinationWorkplace,StringComparison.OrdinalIgnoreCase) ||
                !q.MovedPopulationsCount.HasValue || q.MovedPopulationsCount.Value<0 ||
                !SameRequest(q,new NativeEmpireQueryRequest{Kind=q.Kind,Viewer=q.Viewer,Turn=q.Turn,
                    GameId=q.GameId,LoadId=q.LoadId,SettlementGuid=q.SettlementGuid,OriginWorkplace=q.OriginWorkplace,
                    DestinationWorkplace=q.DestinationWorkplace,MovedPopulationsCount=q.MovedPopulationsCount}))return false;
            if(!CurrentCityInput(view))
                return ValidWorkplaceName(q.OriginWorkplace) && ValidWorkplaceName(q.DestinationWorkplace);
            var slots=view.Settlements.Find(s=>s?.SettlementGuid==q.SettlementGuid).Workplaces;
            return slots!=null && slots.FindAll(w=>w?.WorkplaceType==q.OriginWorkplace).Count==1 &&
                slots.FindAll(w=>w?.WorkplaceType==q.DestinationWorkplace).Count==1;
        }

        private static bool DistrictInput(EmpireCompleteHumanView view,NativeEmpireQueryRequest q)
        {
            if(!q.SettlementGuid.HasValue || !OwnsSettlement(view,q.SettlementGuid.Value) ||
                string.IsNullOrWhiteSpace(q.DefinitionName) || !SameRequest(q,new NativeEmpireQueryRequest{
                    Viewer=q.Viewer,Turn=q.Turn,GameId=q.GameId,LoadId=q.LoadId,Kind=q.Kind,
                    SettlementGuid=q.SettlementGuid,DefinitionName=q.DefinitionName,TileIndices=q.TileIndices}) ||
                !ValidDistrictFailureTiles(view,q.SettlementGuid.Value,q.TileIndices))return false;
            if(!CurrentCityInput(view))return true;
            var city=view.Settlements.Find(c=>c?.SettlementGuid==q.SettlementGuid);
            // A guessed database key cannot authorize a hidden placement query.
            // Both the current menu and the selected city's own queue are evidence.
            var menu=city.AvailableConstructions?.FindAll(c=>c?.DefinitionName==q.DefinitionName);
            if(menu?.Count>1)return false;
            if(menu?.Count==1 && menu[0].Category=="ExtensionDistrict" && menu[0].IsPositionable==true)return true;
            return city.ConstructionQueue?.Exists(c=>c!=null && c.DefinitionName==q.DefinitionName &&
                c.Category=="ExtensionDistrict" && c.TargetTileIndex>=0)==true;
        }

        // Never fill in a position from a bare index. Check the membership, both
        // coordinate representations and the viewer territory on each observation.
        private static bool ObservedCityTiles(EmpireCompleteHumanView v,ulong id,List<int> tiles)
        {
            var map=v.Map;int width=v.Meta.WorldWidth,height=v.Meta.WorldHeight;
            if(map==null || !map.HexTilesIncluded || map.ExploredHexTiles==null || map.ExploredTerritories==null ||
                width<=0 || height<=0)return false;
            var selected=new HashSet<int>(tiles);
            if(selected.Count!=tiles.Count)return false;
            var territories=new HashSet<int>();
            var repeated=new HashSet<int>();
            foreach(var t in map.ExploredTerritories)
            {
                if(t==null || !repeated.Add(t.TerritoryIndex))return false;
                if(t.TerritoryIndex>=0 && t.OwnerEmpireIndex==v.Meta.EmpireIndex && t.SettlementGuid==id)
                    territories.Add(t.TerritoryIndex);
            }
            var seen=new HashSet<int>();
            foreach(var h in map.ExploredHexTiles)
            {
                if(h==null || !selected.Contains(h.TileIndex))continue;
                if(!seen.Add(h.TileIndex) || h.TileIndex<0 || h.TileIndex>=(long)width*height ||
                    h.Column!=h.TileIndex%width || h.Row!=h.TileIndex/width || !territories.Contains(h.TerritoryIndex) ||
                    !(h.VisibilityState=="LiveVisible" || h.VisibilityState=="ExploredFogged" || h.VisibilityState=="Detected"))
                    return false;
            }
            return seen.Count==tiles.Count;
        }

        private static bool EchoedPosition(EmpireCompleteHumanView v,DistrictTileFailureDto row,bool allowUnknownCanPlaceWhenNone=false)
        {
            if(!CurrentCityInput(v))return true;
            var w=v.Meta.WorldWidth;
            bool flagsMatch = string.IsNullOrEmpty(row.FailureFlags)
                ? !row.CanPlace.HasValue
                : (row.FailureFlags == "None"
                    ? (allowUnknownCanPlaceWhenNone ? !row.CanPlace.HasValue : row.CanPlace == true)
                    : row.CanPlace == false);
            return w>0 && row.Row==row.TileIndex/w && row.Column==row.TileIndex%w && flagsMatch;
        }
    }
}
