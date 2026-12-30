#nullable disable
using System.Collections.Generic;
using HumankindArena.Contracts;

namespace HumankindArena.PlayerScope
{
    /// <summary>Join settlement offers with the map already filtered for this viewer.</summary>
    public static class VisibleSettlementTargets
    {
        public static bool OwnStealTarget(SettlementCompleteState city,int territory,int tile,ulong district)
        {
            if(city==null || tile<0 || territory<0 || district==0 || city.Districts==null ||
                city.MainTerritoryIndex!=territory && city.AttachedTerritoryIndices?.Contains(territory)!=true)return false;
            int count=0;
            foreach(var d in city.Districts)
            {
                if(d==null || d.DistrictGuid!=district && d.TileIndex!=tile)continue;
                if(d.DistrictGuid!=district || d.TileIndex!=tile || ++count>1)return false;
            }
            return count==1;
        }

        public static bool OwnCamp(EmpireCompleteHumanView view,AttachableTerritoryDto option)
        {
            if(option==null || option.CampSettlementGuid==0 || option.TerritoryIndex<0 || view?.Settlements==null)
                return false;
            int count=0;
            foreach(var camp in view.Settlements)
            {
                if(camp==null || camp.SettlementGuid!=option.CampSettlementGuid &&
                    camp.MainTerritoryIndex!=option.TerritoryIndex)continue;
                if(camp.SettlementGuid!=option.CampSettlementGuid || camp.MainTerritoryIndex!=option.TerritoryIndex ||
                    camp.Status!="Camp" || ++count>1)return false;
            }
            return count==1;
        }

        public static void Bind(EmpireCompleteHumanView view)
        {
            var owners = new Dictionary<int, int>();
            var seen = new HashSet<int>();
            foreach (var t in view.Map.ExploredTerritories)
            {
                if (t == null || t.TerritoryIndex < 0)continue;
                if (!seen.Add(t.TerritoryIndex))
                {
                    owners.Remove(t.TerritoryIndex);
                    continue;
                }
                if (t.OwnerEmpireIndex is int owner && owner!=view.Meta.EmpireIndex &&
                    DiplomaticViewerRules.KnowsMajor(view.Meta,owner))
                    owners[t.TerritoryIndex]=owner;
            }

            foreach (var city in view.Settlements)
            {
                if (city == null) continue;
                city.OriginalEmpireIndex=DiplomaticViewerRules.KnownMajorOrUnknown(view.Meta,city.OriginalEmpireIndex);
                city.AttachableTerritories.RemoveAll(option=>city.Status!="City" || !OwnCamp(view,option));
                city.PurchasableTerritories.RemoveAll(p=>p==null ||
                    !owners.TryGetValue(p.TerritoryIndex,out int owner) || owner!=p.TargetEmpireIndex);
                // A territory quote applies only to its exact target. Never expose a
                // legacy aggregate, even when only one candidate survived projection.
                city.SettlementActionSummaries.RemoveAll(action => action?.OperationName == "buy_territory");
                foreach (var action in city.SettlementActionSummaries)
                    if (action?.OperationName == "liberate")
                        action.TargetEmpireIndex = city.OriginalEmpireIndex!=view.Meta.EmpireIndex?city.OriginalEmpireIndex:-1;
            }
        }
    }
}
