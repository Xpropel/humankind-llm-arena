using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator.Tools;

// Received() describes a purchased license. A buyer with no prior license can
// still have a separately observed delivery total from a specific exporter.
// Never infer that total solely from an absent route or from a balance delta.
internal static class FirstTradeDelivery
{
    internal static decimal? VerifiedQuote(EmpireCompleteHumanView before,EmpireCompleteHumanView after,int seller,
        TradedResourceOfferDto old,TradedResourceOfferDto fresh,int quantity=1)
    {
        if(old is not {PurchasedCount:0,SharedCount:0,ReceivedCount:null,IsSharedExchange:false,
                NativeDeliveredAccessCount:0m,ValidAccesses:{Count:0},FrozenAccesses:{Count:0},ExchangeRoadStatus:"None" or "Active",
                MoneyCostExact:>=0m,IncreaseTradeFailures:"None"} ||
            quantity<1 || fresh is not {SharedCount:0,ReceivedCount:null,IsSharedExchange:false,
                ExchangeRoadStatus:"Active"} || fresh.PurchasedCount!=quantity ||
            fresh.NativeDeliveredAccessCount!=quantity || fresh.Received()!=quantity ||
            string.IsNullOrEmpty(old.ResourceType) || old.ResourceType!=fresh.ResourceType ||
            string.IsNullOrEmpty(old.ResourceName) || old.ResourceName!=fresh.ResourceName || old.IsStrategic!=fresh.IsStrategic ||
            !PlayerViewBoundary.SameFrameScope(before,after) || !ActionAvailabilityEvaluator.SupportsBridgeVersion(before,0,6,20) ||
            before.Meta.BridgeVersion!=after.Meta.BridgeVersion || before.Meta.EmpireIndex<0 || seller<0 ||
            before.Meta.EmpireIndex==seller || seller>=before.Meta.NumberOfMajorEmpires ||
            string.IsNullOrWhiteSpace(before.Meta.GameId) || string.IsNullOrWhiteSpace(before.Meta.LoadId) ||
            before.UnavailableSections?.Count!=0 || after.UnavailableSections?.Count!=0 ||
            before.Meta.SandboxFrame<0 || before.Meta.SandboxFrame>=after.Meta.SandboxFrame ||
            before.Meta.SeatObservationSequence is not >0 || after.Meta.SeatObservationSequence is not >0 ||
            before.Meta.SeatObservationSequence>=after.Meta.SeatObservationSequence ||
            before.Diplomacy?.TradeNetwork is not {ActiveTradeRoutes:{} first} a ||
            after.Diplomacy?.TradeNetwork is not {ActiveTradeRoutes:{} last} b ||
            a.ViewerEmpireIndex!=before.Meta.EmpireIndex || b.ViewerEmpireIndex!=after.Meta.EmpireIndex ||
            first.Any(x=>x==null) || last.Any(x=>x==null))return null;
        bool Matches(TradeRouteDetailDto row)=>
            (row.OriginEmpireIndex==seller || row.OriginEmpireIndex<0) &&
            (row.DestinationEmpireIndex==a.ViewerEmpireIndex || row.DestinationEmpireIndex<0) &&
            (row.ResourceType==old.ResourceType || row.ResourceName==old.ResourceName);
        // ExchangeRoadStatus is per partner. On a subsequent distinct import
        // the road can already be active while this item has no access yet.
        bool SharedLink(TradeRouteDetailDto r)=>r.OriginEmpireIndex==seller &&
            r.DestinationEmpireIndex==a.ViewerEmpireIndex && r.TradeRoadStatus=="Active" &&
            !string.IsNullOrWhiteSpace(r.ResourceName) && !string.IsNullOrWhiteSpace(r.ResourceType) && !Matches(r);
        var active=first.Where(SharedLink).ToArray();
        bool carriesOldImport=active.Any(r=>last.Any(q=>SharedLink(q) &&
            q.ResourceType==r.ResourceType && q.ResourceName==r.ResourceName));
        bool Export(TradeRouteDetailDto row)=>row.OriginEmpireIndex==a.ViewerEmpireIndex && row.DestinationEmpireIndex==seller;
        // The empire may already be exporting through this link. Require
        // every reverse license to persist unchanged, an empty inbound side
        // and exactly one new inbound resource. No zero is inferred from
        // the road alone. Both seller delivery counters are still required.
        bool KeptExports(){
            if(!before.Meta.IsAlive || !after.Meta.IsAlive || before.Meta.WorldSeed.HasValue || after.Meta.WorldSeed.HasValue ||
                before.Meta.CapturedAtUtc==default || before.Meta.CapturedAtUtc>=after.Meta.CapturedAtUtc ||
                before.Meta.NumberOfMajorEmpires!=after.Meta.NumberOfMajorEmpires ||
                first.Concat(last).Any(x=>x.OriginEmpireIndex<0 || x.DestinationEmpireIndex<0) ||
                first.Any(x=>x.OriginEmpireIndex==seller && x.DestinationEmpireIndex==a.ViewerEmpireIndex) ||
                last.Count(x=>x.OriginEmpireIndex==seller && x.DestinationEmpireIndex==a.ViewerEmpireIndex)!=1)return false;
            var prior=first.Where(Export).ToArray();var latest=last.Where(Export).ToArray();
            if(prior.Length==0 || latest.Length!=prior.Length)return false;
            foreach(var group in new[]{prior,latest}){
                if(group.Select(x=>x.ResourceType).Distinct(StringComparer.OrdinalIgnoreCase).Count()!=group.Length ||
                    group.Select(x=>x.ResourceName).Distinct(StringComparer.OrdinalIgnoreCase).Count()!=group.Length ||
                    group.Any(x=>string.IsNullOrWhiteSpace(x.ResourceType) || string.IsNullOrWhiteSpace(x.ResourceName) ||
                        x.ResourceType==old.ResourceType || x.ResourceName==old.ResourceName ||
                        x.TradeRoadStatus!="Active" || x.TradedAccessCount<=0 || x.DeliveredAccessCount is not >0 ||
                        x.TradedAccessCount!=x.DeliveredAccessCount || x.IsSharedResource!=false || x.IsLeeched!=false ||
                        x.IsPathIntercepted!=false || x.IsShortSupplied!=false))return false;
            }
            return prior.All(x=>latest.Any(y=>y.ResourceType==x.ResourceType && y.ResourceName==x.ResourceName &&
                y.TradedAccessCount==x.TradedAccessCount));
        }
        if(old.ExchangeRoadStatus=="Active" ? !carriesOldImport && !KeptExports() :
            active.Length!=0 || first.Any(Export))return null;
        if(first.Any(Matches) || last.Where(Matches).Take(2).ToArray() is not [var path] ||
            path.OriginEmpireIndex!=seller || path.DestinationEmpireIndex!=a.ViewerEmpireIndex ||
            path.ResourceType!=old.ResourceType || path.ResourceName!=old.ResourceName || path.TradedAccessCount!=quantity ||
            path.DeliveredAccessCount!=quantity || path.IsSharedResource!=false || path.TradeRoadStatus!="Active" ||
            path.IsShortSupplied!=false || path.IsLeeched!=false || path.IsPathIntercepted!=false ||
            path.SetupCostExact!=old.MoneyCostExact || old.MoneyCost!=(float)old.MoneyCostExact.Value)return null;
        return old.MoneyCostExact;
    }
}
