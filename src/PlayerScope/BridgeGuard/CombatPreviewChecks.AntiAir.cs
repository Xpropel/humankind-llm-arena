#nullable disable
using System;
using System.Linq;
using HumankindArena.Contracts;

namespace HumankindArena.PlayerScope
{
    public static partial class CombatPreviewChecks
    {
        public static bool CurrentAntiAir(EmpireCompleteHumanView v) =>
            Version.TryParse(v?.Meta?.BridgeVersion,out var build) && build>=new Version(0,6,20);

        // AdministrativeCenterPin_DetailsItem obtains both identifiers from the
        // selected Village. Full visibility of unrelated empires is not a selection.
        public static TerritoryCompleteState AntiAirCenter(EmpireCompleteHumanView v,int owner,int index,
            out ulong district)
        {
            district=0;
            var m=v?.Meta;
            if(m==null || m.EmpireIndex<0 || !m.IsAlive || m.WorldSeed.HasValue || owner<0 || index<0 ||
                v.UnavailableSections?.Count!=0 || v.Map?.HexTilesIncluded!=true || m.WorldWidth<=0 ||
                m.WorldHeight<=0 || v.Map.ExploredHexTiles==null || v.Map.ExploredTerritories==null)return null;
            bool own=owner==m.EmpireIndex;
            TerritoryCompleteState Territory(int key)
            {
                var rows=v.Map.ExploredTerritories.Where(t=>t!=null && t.TerritoryIndex==key).Take(2).ToArray();
                return rows.Length==1?rows[0]:null;
            }
            HexTileCompleteState Cell(int tile)
            {
                if(tile<0 || tile>=(long)m.WorldWidth*m.WorldHeight)return null;
                var rows=v.Map.ExploredHexTiles.Where(h=>h!=null && h.TileIndex==tile).Take(2).ToArray();
                if(rows.Length!=1 || rows[0].Column!=tile%m.WorldWidth || rows[0].Row!=tile/m.WorldWidth)return null;
                string vision=rows[0].VisibilityState;
                return vision=="LiveVisible" || own && (vision=="ExploredFogged" || vision=="Detected") ? rows[0]:null;
            }
            var area=Territory(index);
            if(area==null || area.OwnerEmpireIndex!=owner || area.Claimed!=true || area.SettlementGuid==0 ||
                area.SettlementStatus!="City" || area.AdminCenterTileIndex==area.SettlementCenterTileIndex)return null;
            var admin=Cell(area.AdminCenterTileIndex);
            var center=Cell(area.SettlementCenterTileIndex);
            if(admin==null || admin.TerritoryIndex!=index || center==null || center.TerritoryIndex==index ||
                center.TerritoryIndex<0)return null;
            var main=Territory(center.TerritoryIndex);
            if(main==null || main.OwnerEmpireIndex!=owner || main.Claimed!=true ||
                main.SettlementGuid!=area.SettlementGuid || main.SettlementStatus!="City" ||
                main.SettlementCenterTileIndex!=center.TileIndex)return null;
            if(own)
            {
                var cities=v.Settlements?.Where(c=>c?.SettlementGuid==area.SettlementGuid).Take(2).ToArray();
                if(cities==null || cities.Length!=1 || cities[0].Status!="City" ||
                    cities[0].TileIndex!=center.TileIndex || cities[0].MainTerritoryIndex!=main.TerritoryIndex ||
                    cities[0].AttachedTerritoryIndices?.Contains(index)!=true)return null;
                var members=cities[0].Districts?.Where(d=>d!=null && d.TileIndex==admin.TileIndex).Take(2).ToArray();
                if(members==null || members.Length!=1 || !members[0].IsAdministrative ||
                    members[0].DistrictGuid==0 || members[0].Column!=admin.Column || members[0].Row!=admin.Row ||
                    admin.VisibleDistrictGuid.HasValue && admin.VisibleDistrictGuid.Value!=members[0].DistrictGuid)
                    return null;
                district=members[0].DistrictGuid;
            }
            else
            {
                if(!KnowsEmpire(v,owner) || !TerritoryFullyLiveVisible(v,index) ||
                    v.Map.ExploredHexTiles.Count(h=>h!=null && h.TerritoryIndex==index)!=area.TotalTileCount ||
                    !admin.VisibleDistrictGuid.HasValue || admin.VisibleDistrictGuid.Value==0 ||
                    string.IsNullOrWhiteSpace(admin.DistrictName))return null;
                district=admin.VisibleDistrictGuid.Value;
            }
            return area;
        }

        private static bool SameAntiAirCenter(EmpireCompleteHumanView before,EmpireCompleteHumanView after,
            NativeCombatQueryResponse response,AntiAirStrengthPreviewDto p)
        {
            if(before.Meta.BridgeVersion!=after.Meta.BridgeVersion)return false;
            if(!CurrentAntiAir(before))return true;
            var a=AntiAirCenter(before,p.EmpireIndex,p.TerritoryIndex,out var prior);
            var b=AntiAirCenter(after,p.EmpireIndex,p.TerritoryIndex,out var current);
            if(a==null || b==null || prior!=current || a.SettlementGuid!=b.SettlementGuid ||
                a.SettlementCenterTileIndex!=b.SettlementCenterTileIndex || a.AdminCenterTileIndex!=b.AdminCenterTileIndex ||
                a.SettlementGuid!=p.SelectedSettlementGuid || a.AdminCenterTileIndex!=p.SelectedAdminTileIndex ||
                prior!=p.SelectedDistrictGuid || response.RequestStatus!="Completed")return false;
            if(p.EmpireIndex==before.Meta.EmpireIndex)
                return p.TotalAntiAirStrengthExact>0m && p.TotalDisplay==null && p.TotalDisplaySource==null;
            if(p.TotalAntiAirStrengthExact.HasValue || p.Lines==null ||
                p.Lines.Any(row=>row==null || row.GainExact.HasValue || row.BaseValue!=null ||
                    string.IsNullOrWhiteSpace(row.Line)))return false;
            if(p.TotalDisplay==null)return p.TotalDisplaySource==null && p.Lines.Count>0;
            return p.TotalDisplaySource=="FormatUtils.FormatAmount" &&
                !string.IsNullOrWhiteSpace(p.TotalDisplay) && !p.TotalDisplay.Any(char.IsControl);
        }
    }
}
