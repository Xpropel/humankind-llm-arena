#nullable disable
using System;
using System.Collections.Generic;
using System.Linq;
using HumankindArena.Contracts;

namespace HumankindArena.PlayerScope
{
    public static class CityActionSitesGuard
    {
        public static CityActionSitesQuery Select(EmpireCompleteHumanView view,SettlementCompleteState city,
            AvailableConstructionDto row)
        {
            if (view?.Meta==null || city?.ConstructionQueue==null || city.ConstructionQueue.Any(x=>x==null) ||
                row==null || city.AvailableConstructions?.Contains(row)!=true || view.Settlements?.Contains(city)!=true)return null;
            var selection=new CityActionSitesQuery
            {
                Source=PlacementIdentity.For(view.Meta,city),SettlementGuid=city.SettlementGuid,DefinitionName=row.DefinitionName
            };
            return selection.Bound(view) ? selection : null;
        }

        private static SettlementCompleteState Resolve(CityActionSitesQuery q,EmpireCompleteHumanView view)
        {
            var m=view?.Meta;
            if (m==null || !m.IsAlive || m.IsReady!=false || view.UnavailableSections?.Count!=0 ||
                m.WorldWidth<=0 || m.WorldHeight<=0 || view.Map?.HexTilesIncluded!=true ||
                view.Map.ExploredHexTiles==null || view.Map.ExploredTerritories==null ||
                q?.Source?.Valid(m.EmpireIndex)!=true || q.SettlementGuid==0 ||
                !FormationButtonChecks.Identifier(q.DefinitionName))return null;
            var matches=view.Settlements?.Where(c=>c?.SettlementGuid==q.SettlementGuid).Take(2).ToArray();
            if(matches==null || matches.Length!=1)return null;
            var c=matches[0];
            if(c.Status!="City" || !c.IsAbleToProduce || c.Districts==null || c.AvailableConstructions==null ||
                c.ConstructionQueue==null || c.ObservedConstructionQueueLength!=c.ConstructionQueue.Count ||
                c.ConstructionQueue.Where((r,i)=>r==null || r.QueueIndex!=i).Any() ||
                !q.Source.Same(PlacementIdentity.For(m,c)))return null;
            var rows=c.AvailableConstructions.Where(x=>string.Equals(x?.DefinitionName,q.DefinitionName,
                StringComparison.OrdinalIgnoreCase)).Take(2).ToArray();
            if(rows.Length!=1 || rows[0].DefinitionName!=q.DefinitionName)return null;
            var item=rows[0];
            return item.Category=="ConstructibleAction" && item.IsPositionable==true && item.IsAvailable &&
                item.IsEmpireWideConstruction==false && item.IsSharedParticipation==false &&
                item.IsArtificialWonder==false && !item.AllowsBoroughExtension.HasValue &&
                (item.ProviderEmpireIndex < 0 ? item.ProviderEmpireIndex==-1 : item.ProviderEmpireIndex==m.EmpireIndex)
                ? c : null;
        }

        public static bool Bound(this CityActionSitesQuery q,EmpireCompleteHumanView view) => Resolve(q,view)!=null;

        // The two original UI paths differ: razing requires current sight. Renovation
        // can include an explored administrative district still controlled by this city.
        private static bool Cell(EmpireCompleteHumanView v,SettlementCompleteState city,int tile,
            ulong? expected,bool? raze)
        {
            int width=v.Meta.WorldWidth;
            if(tile<0 || tile/width>=v.Meta.WorldHeight)return false;
            var cells=v.Map.ExploredHexTiles.Where(h=>h!=null && (h.TileIndex==tile ||
                h.Column==tile%width && h.Row==tile/width)).Take(2).ToArray();
            if (cells.Length!=1 || cells[0].TileIndex!=tile || cells[0].Column!=tile%width ||
                cells[0].Row!=tile/width)return false;
            var map=cells[0];
            var owners=v.Map.ExploredTerritories.Where(t=>t?.TerritoryIndex==map.TerritoryIndex).Take(2).ToArray();
            if (map.TerritoryIndex<0 || owners.Length!=1 || owners[0].OwnerEmpireIndex!=v.Meta.EmpireIndex ||
                owners[0].SettlementGuid!=city.SettlementGuid ||
                map.TerritoryIndex!=city.MainTerritoryIndex && city.AttachedTerritoryIndices?.Contains(map.TerritoryIndex)!=true)
                return false;
            var districts=city.Districts.Where(d=>d!=null && (d.TileIndex==tile ||
                expected.HasValue && d.DistrictGuid==expected)).Take(2).ToArray();
            if (districts.Length!=1 || districts[0].DistrictGuid==0 || districts[0].TileIndex!=tile ||
                expected.HasValue && districts[0].DistrictGuid!=expected ||
                districts[0].Column!=map.Column || districts[0].Row!=map.Row)return false;
            bool live=map.VisibilityState=="LiveVisible";
            if (raze==true)return live;
            if (raze==null && live)return true;
            return districts[0].IsAdministrative &&
                (live || map.VisibilityState=="ExploredFogged" || map.VisibilityState=="Detected");
        }

        public static bool SelectableCell(CityActionSitesQuery q,EmpireCompleteHumanView view,int tile)
        {
            var city=Resolve(q,view);
            return city!=null && Cell(view,city,tile,null,null);
        }

        public static bool InScope(this CityActionSitesAnswer answer,CityActionSitesQuery requested,
            EmpireCompleteHumanView view)
        {
            var city=Resolve(requested,view);
            var received=answer?.Selection;
            if (city==null || received==null || !requested.Source.Same(received.Source) ||
                requested.SettlementGuid!=received.SettlementGuid || requested.DefinitionName!=received.DefinitionName ||
                !answer.ResultFrame.HasValue || answer.ResultFrame.Value<requested.Source.Frame || answer.Sites==null ||
                answer.ActionType!="RazeDistrict" && answer.ActionType!="UpgradeAdminCenterVisualAffinity")return false;
            bool raze=answer.ActionType=="RazeDistrict";
            var tiles=new HashSet<int>();
            var districts=new HashSet<ulong>();
            foreach (var row in answer.Sites)
            {
                if (row==null || !row.TileIndex.HasValue || !row.DistrictGuid.HasValue ||
                    !tiles.Add(row.TileIndex.Value) || !districts.Add(row.DistrictGuid.Value) ||
                    !Cell(view,city,row.TileIndex.Value,row.DistrictGuid,raze) ||
                    (raze ? !FormationButtonChecks.Identifier(row.ConditionFlags) : row.ConditionFlags!=null))return false;
            }
            return true;
        }
    }
}
