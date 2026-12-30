#nullable disable
using HumankindArena.Contracts;

namespace HumankindArena.PlayerScope
{
    public static partial class EmpirePreviewChecks
    {
        // A technology or emblem card can display static prerequisites before the
        // item enters a city's menu. An arbitrary database key is not such a card.
        private static bool PublicConstructible(EmpireCompleteHumanView view, SettlementCompleteState city,string id)
        {
            if (city.AvailableConstructions?.Exists(r=>r?.DefinitionName==id)==true ||
                city.ConstructionQueue?.Exists(r=>r?.DefinitionName==id)==true ||
                city.BuiltInfrastructures?.Exists(r=>r?.DefinitionName==id)==true ||
                city.Districts?.Exists(r=>r?.DefinitionName==id)==true)return true;
            if (view.Technology?.AllTechnologies?.Exists(t=>t?.NativeUnlocks?.Exists(u=>
                    u?.UnlockType=="Constructible" && u.UnlockElementName==id)==true)==true)return true;
            var era=view.EraAndCulture;
            if (era?.EmblematicUnitNames?.Contains(id)==true || era?.NextEraCultureOptions?.Exists(c=>
                c?.EmblematicUnits?.Exists(r=>r?.DefinitionName==id)==true ||
                c?.EmblematicQuarters?.Exists(r=>r?.DefinitionName==id)==true)==true)return true;
            var projects=view.WondersAndProjects;
            return projects?.ArtificialWonders?.Exists(r=>r?.DefinitionName==id)==true ||
                projects?.NationalProjectDefinitions?.Exists(r=>r?.ViewerEmpireIndex==view.Meta.EmpireIndex &&
                    r.DefinitionName==id)==true;
        }

        // The city's own tooltip uses its card's quantity. A different UI, the
        // luxury effect tooltip, can independently authorize the exact same slot.
        // Neither route supplies a world total or derives one from the minimum.
        private static bool DynamicQuantity(EmpireCompleteHumanView v,NativeEmpireQueryRequest q,
            EmpireResourceStateDto r,out decimal quantity)
        {
            quantity=default;
            if (r==null || string.IsNullOrWhiteSpace(q.DefinitionName) || r.IsStrategic || !r.IsDiscovered || !r.HasAppeared || r.HaveGodAccess!=false ||
                r.WondrousDefinitionName!=q.DefinitionName || string.IsNullOrWhiteSpace(r.MapResourceName) ||
                string.IsNullOrWhiteSpace(r.Name) || v.Economy?.Resources==null ||
                v.Economy.Resources.FindAll(x=>x!=null && (x.Name==r.Name || x.MapResourceName==r.MapResourceName ||
                    x.WondrousDefinitionName==q.DefinitionName)).Count!=1)return false;
            int? native=ResourceSupremacyScope.VisibleCount(v.Meta,r);
            if (r.NativeSupremacyRequiredCount.HasValue && r.NativeSupremacyRequiredCount!=native)return false;
            var city=v.Settlements.Find(c=>c?.SettlementGuid==q.SettlementGuid);
            var cards=city?.AvailableConstructions?.FindAll(c=>c?.DefinitionName==q.DefinitionName);
            if (cards?.Count>1)return false;
            var needs=cards?.Count==1?cards[0].RequiredResources?.FindAll(n=>
                n!=null && (n.ResourceName==r.MapResourceName || n.ResourceDefinitionName==r.Name)):null;
            if (needs?.Count>1)return false;
            if (needs?.Count==1)
            {
                var n=needs[0];
                if (n.IsStrategic || n.ResourceDefinitionName!=r.Name || n.ResourceName!=r.MapResourceName ||
                    !(n.MinimalLevelAccess is float raw) || !(raw>0 && raw<int.MaxValue) || raw!=(int)raw ||
                    n.OptimalLevelAccess!=raw || native.HasValue && native.Value!=(int)raw)return false;
                quantity=(int)raw;
                return true;
            }
            if (!native.HasValue || r.NativeSupremacyRequiredCount!=native)return false;
            quantity=native.Value;
            return true;
        }

        // Called by the bridge before RequestConstructibleResourcePrerequisites.
        // A mod can attach this world-dependent array to a different constructible.
        public static bool MayPreviewSupremacy(EmpireCompleteHumanView view,NativeEmpireQueryRequest q,string mapName)
        {
            if (!MatchesView(view,q) || q.Kind!=ConstructiblePrereqsKind || !q.SettlementGuid.HasValue ||
                !OwnsSettlement(view,q.SettlementGuid.Value) || string.IsNullOrWhiteSpace(mapName))return false;
            var row=view.Economy?.Resources?.Find(x=>x?.MapResourceName==mapName);
            return DynamicQuantity(view,q,row,out _);
        }

        private static bool HasPrerequisiteCard(EmpireCompleteHumanView v,NativeEmpireQueryRequest q)
        {
            if (!q.SettlementGuid.HasValue || !OwnsSettlement(v,q.SettlementGuid.Value) ||
                string.IsNullOrWhiteSpace(q.DefinitionName) || !SameRequest(q,new NativeEmpireQueryRequest {
                    Viewer=q.Viewer,Turn=q.Turn,GameId=q.GameId,LoadId=q.LoadId,Kind=q.Kind,
                    SettlementGuid=q.SettlementGuid,DefinitionName=q.DefinitionName }))return false;
            var city=v.Settlements.Find(c=>c?.SettlementGuid==q.SettlementGuid);
            var parent=v.Economy?.Resources?.Find(x=>x?.WondrousDefinitionName==q.DefinitionName);
            if (parent!=null)return DynamicQuantity(v,q,parent,out _);
            return PublicConstructible(v,city,q.DefinitionName);
        }

        private static bool VisiblePrerequisites(EmpireCompleteHumanView v,NativeEmpireQueryRequest q,
            ConstructiblePrereqsPreviewDto p)
        {
            if (p.Resources==null)return false;
            var parent=v.Economy?.Resources?.Find(x=>x?.WondrousDefinitionName==q.DefinitionName);
            bool found=false;
            foreach(var item in p.Resources)
            {
                if (item==null || string.IsNullOrWhiteSpace(item.Resource) ||
                    string.IsNullOrWhiteSpace(item.ResourceDefinitionName))return false;
                if (parent!=null && (item.Resource==parent.MapResourceName || item.ResourceDefinitionName==parent.Name))
                {
                    if (found || item.Resource!=parent.MapResourceName || item.ResourceDefinitionName!=parent.Name ||
                        !DynamicQuantity(v,q,parent,out var amount) || item.MinimalLevelAccessExact!=amount ||
                        item.OptimalLevelAccessExact!=amount)return false;
                    found=true;
                    continue;
                }
                // An ordinary prerequisite is definition metadata. The name must
                // match an appeared resource or the seat's public technology tree.
                var pair=v.Economy?.Resources?.FindAll(x=>x!=null &&
                    (x.MapResourceName==item.Resource || x.Name==item.ResourceDefinitionName));
                if (pair?.Count>0)
                {
                    var own=pair[0];
                    if (pair.Count!=1 || !own.HasAppeared || !own.IsDiscovered || own.HaveGodAccess!=false ||
                        own.Name!=item.ResourceDefinitionName || own.MapResourceName!=item.Resource)return false;
                }
                else if (v.Technology?.AllTechnologies?.Exists(t=>t?.NativeUnlocks?.Exists(u=>
                    u?.UnlockType=="Resource" && u.UnlockElementName==item.ResourceDefinitionName)==true)!=true)
                    return false;
            }
            return parent==null || found;
        }
    }
}
