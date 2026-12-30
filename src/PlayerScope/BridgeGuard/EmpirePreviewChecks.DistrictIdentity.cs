#nullable disable
using System;
using HumankindArena.Contracts;

namespace HumankindArena.PlayerScope
{
    public static partial class EmpirePreviewChecks
    {
        // BuiltDistrictCount is an independent statistic. It cannot identify a missing
        // member of the selected settlement or authorize a probe of the entity repository.
        private static DistrictCompleteState SelectedOwnDistrict(EmpireCompleteHumanView view,
            ulong cityId,ulong districtId,out int area)
        {
            area=-1;
            var m=view?.Meta;
            if(m==null || m.EmpireIndex<0 || m.WorldSeed.HasValue || districtId==0 ||
                !OwnsSettlement(view,cityId) || view.UnavailableSections?.Count!=0)return null;
            SettlementCompleteState selected=null;
            DistrictCompleteState found=null;
            foreach(var city in view.Settlements)
            {
                if(city?.Districts==null)continue;
                foreach(var district in city.Districts)
                {
                    if(district==null || district.DistrictGuid!=districtId)continue;
                    if(found!=null || city.SettlementGuid!=cityId || district.TileIndex<0)return null;
                    found=district;
                    selected=city;
                }
            }
            if(found==null || selected.Districts.Exists(d=>d!=null && d!=found && d.TileIndex==found.TileIndex))
                return null;
            // Older journal fixtures sometimes included only the explicit own roster.
            // They still require exact membership, never a count or a visible foreign GUID.
            if(string.IsNullOrEmpty(m.BridgeVersion) ||
                Version.TryParse(m.BridgeVersion,out var version) && version<new Version(0,6,19))return found;
            if(!m.IsAlive || m.WorldWidth<=0 || m.WorldHeight<=0 ||
                found.TileIndex>=(long)m.WorldWidth*m.WorldHeight ||
                found.Column!=found.TileIndex%m.WorldWidth || found.Row!=found.TileIndex/m.WorldWidth ||
                view.Map?.HexTilesIncluded!=true || view.Map.ExploredHexTiles==null ||
                view.Map.ExploredTerritories==null)return null;
            HexTileCompleteState cell=null;
            foreach(var h in view.Map.ExploredHexTiles)
            {
                if(h==null || h.TileIndex!=found.TileIndex && h.VisibleDistrictGuid!=districtId &&
                    (h.Column!=found.Column || h.Row!=found.Row))continue;
                if(cell!=null || h.TileIndex!=found.TileIndex || h.Column!=found.Column ||
                    h.Row!=found.Row || h.TerritoryIndex<0 ||
                    h.VisibilityState!="LiveVisible" && h.VisibilityState!="ExploredFogged" &&
                    h.VisibilityState!="Detected" ||
                    h.VisibleDistrictGuid.HasValue &&
                    (h.VisibleDistrictGuid.Value!=districtId || h.VisibilityState!="LiveVisible"))return null;
                cell=h;
            }
            if(cell==null || selected.MainTerritoryIndex!=cell.TerritoryIndex &&
                selected.AttachedTerritoryIndices?.Contains(cell.TerritoryIndex)!=true)return null;
            foreach(var land in view.Map.ExploredTerritories)
            {
                if(land==null || land.TerritoryIndex!=cell.TerritoryIndex)continue;
                if(area>=0 || land.OwnerEmpireIndex!=m.EmpireIndex || land.SettlementGuid!=cityId)return null;
                area=land.TerritoryIndex;
            }
            return area>=0?found:null;
        }

        private static bool MatchingDistrict(EmpireCompleteHumanView before,EmpireCompleteHumanView after,
            ulong city,ulong district,DistrictPropertiesPreviewDto properties)
        {
            if(before.Meta.BridgeVersion!=after.Meta.BridgeVersion || before.Meta.WorldWidth!=after.Meta.WorldWidth ||
                before.Meta.WorldHeight!=after.Meta.WorldHeight || before.Meta.WorldWrap!=after.Meta.WorldWrap)return false;
            var a=SelectedOwnDistrict(before,city,district,out int first);
            var b=SelectedOwnDistrict(after,city,district,out int last);
            if(a==null || b==null || first!=last || a.TileIndex!=b.TileIndex || a.Column!=b.Column ||
                a.Row!=b.Row || a.DefinitionName!=b.DefinitionName || a.DistrictType!=b.DistrictType)return false;
            if(properties==null)return true;
            // No new site or definition can be smuggled into a valid identifier pair.
            return (!properties.TileIndex.HasValue || properties.TileIndex.Value==a.TileIndex) &&
                properties.Column.HasValue==properties.Row.HasValue &&
                (!properties.Column.HasValue || properties.Column.Value==a.Column && properties.Row.Value==a.Row) &&
                (properties.DistrictDefinitionName==null || properties.DistrictDefinitionName==a.DefinitionName);
        }
    }
}
