#nullable disable
using System;
using System.Collections.Generic;
using System.Linq;
using HumankindArena.Contracts;

namespace HumankindArena.PlayerScope
{
    public static class NationalProjectReadings
    {
        // Active public ruleset stage definitions carry only this viewer's own science flags.
        // History rows stay strictly bound to the viewer's own empire and visible sites.
        public static bool Scoped(EmpireCompleteHumanView v)
        {
            var wp=v?.WondersAndProjects;
            if (v?.Meta==null || v.Meta.EmpireIndex<0 || wp?.NationalProjects==null ||
                wp.NationalProjectDefinitions==null)return false;
            int me=v.Meta.EmpireIndex;
            bool live=Version.TryParse(v.Meta.BridgeVersion,out var version) && version>=new Version(0,6,17);
            bool Outside(int? tile)=>tile.HasValue && tile>=0 &&
                (v.Meta.WorldWidth<=0 || v.Meta.WorldHeight<=0 || tile>=(long)v.Meta.WorldWidth*v.Meta.WorldHeight);
            if (wp.NationalProjects.Any(p=>p==null || p.EmpireIndex!=me || p.Guid is not >0 ||
                string.IsNullOrWhiteSpace(p.Family) || live && (!p.IsOwnEmpire ||
                    Outside(p.CurrentTileIndex) || Outside(p.LastCompletionTileIndex) || Outside(p.TileIndex))) ||
                wp.NationalProjects.Select(p=>p.Guid).Distinct().Count()!=wp.NationalProjects.Count)return false;
            if (live && version>=new Version(0,6,19))
            {
                bool VisibleHistory(int tile)=>tile>=0 && (v.Settlements.Any(c=>c.Districts.Any(d=>d.TileIndex==tile)) ||
                    v.Map?.ExploredHexTiles?.Any(h=>h.TileIndex==tile &&
                        h.VisibilityState is "LiveVisible" or "ExploredFogged" or "Detected")==true);
                foreach (var p in wp.NationalProjects)
                {
                    if (p.PoolAllocationIndex.HasValue || p.EmpireWideConstructionPoolAllocationIndex.HasValue ||
                        !string.IsNullOrEmpty(p.NextProjectDefinitionName) ||
                        p.LastCompletionTileIndex is int last && (!(p.IterationCount>0) || !VisibleHistory(last)) ||
                        p.TileIndex.HasValue && (p.IsPlacedOnTerrain!=true ||
                            p.CurrentTileIndex.HasValue && p.CurrentTileIndex!=p.TileIndex))return false;
                    var active=p.CurrentTileIndex??p.TileIndex;
                    if (active.HasValue!=p.DistrictGuid.HasValue || active.HasValue &&
                        (p.IsPlacedOnTerrain==false || active<0 || p.DistrictGuid==0 ||
                         v.Settlements.SelectMany(c=>c.Districts).Count(d=>
                             d.DistrictGuid==p.DistrictGuid && d.TileIndex==active)!=1))return false;
                }
            }
            var rows=wp.NationalProjectDefinitions;
            if (rows.Count==0)return true;
            if (rows.Any(d=>d==null || d.ViewerEmpireIndex!=me || string.IsNullOrWhiteSpace(d.Family) ||
                string.IsNullOrWhiteSpace(d.DefinitionName) || d.Family==d.DefinitionName ||
                (d.HasNextProject==true)!=(!string.IsNullOrEmpty(d.NextProjectDefinitionName))) ||
                rows.Select(d=>d.DefinitionName).Distinct().Count()!=rows.Count)return false;
            foreach (var d in rows)
            {
                if (d.HasNextProject==true && rows.Count(n=>n.Family==d.Family &&
                    n.DefinitionName==d.NextProjectDefinitionName)!=1)return false;
            }
            return rows.All(d=>!rows.Any(x=>x.DefinitionName==d.Family));
        }

        public static bool OwnFamily(EmpireCompleteHumanView view,string family)
        {
            if (string.IsNullOrWhiteSpace(family) || !Scoped(view))return false;
            var w=view.WondersAndProjects;
            return w.NationalProjects.Any(x=>x.Family==family) || w.NationalProjectDefinitions.Any(x=>x.Family==family);
        }
    }
}
