using HumankindArena.Contracts;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator.Tools;

public sealed partial class SimulationOrderToolHandler
{
    private sealed record HeldSupply(int Seller,int Units,int Cities,int Outposts,decimal UnitPrice,decimal Base,decimal Current);

    // Only the buyer's public projections. Do not name the other partner in the receipt.
    // Require exactly one other supplier of this resource at both endpoints, with
    // the same paid, delivered and locally produced quantities. No inferred zeros.
    private static HeldSupply? ExistingStrategicSupply(EmpireCompleteHumanView before,EmpireCompleteHumanView after,
        int seller,TradedResourceOfferDto start,TradedResourceOfferDto finish)
    {
        int buyer=before.Meta.EmpireIndex;
        bool Alias(string? code,string? name)=>string.Equals(code,start.ResourceType,StringComparison.OrdinalIgnoreCase) ||
            string.Equals(name,start.ResourceName,StringComparison.OrdinalIgnoreCase);
        HeldSupply? Read(EmpireCompleteHumanView v,TradedResourceOfferDto selected)
        {
            if(v.Diplomacy?.TradeNetwork is not {ActiveTradeRoutes:{} routes} net || net.ViewerEmpireIndex!=buyer ||
                v.Diplomacy.KnownMinorFactions==null || v.Diplomacy.MajorRelations==null ||
                routes.Any(r=>r==null || r.OriginEmpireIndex<0 || r.DestinationEmpireIndex<0) ||
                routes.Where(r=>r.DestinationEmpireIndex==buyer && r.OriginEmpireIndex!=seller && Alias(r.ResourceType,r.ResourceName))
                    .Take(2).ToArray() is not [var path] ||
                path is not {TradeRoadStatus:"Active",TradedAccessCount:>0,IsSharedResource:false,IsLeeched:false,
                    IsShortSupplied:false,IsPathIntercepted:false,SetupCostExact:>=0m,PartnerLinkUpkeepExact:>=0m} ||
                path.ResourceType!=start.ResourceType || path.ResourceName!=start.ResourceName)return null;
            int partner=path.OriginEmpireIndex,n=path.TradedAccessCount.Value;
            if(partner==buyer || partner>=v.Meta.NumberOfMajorEmpires || path.DeliveredAccessCount!=n ||
                v.Meta.KnownFameStandings?.Count(x=>x?.EmpireIndex==partner)!=1 ||
                routes.Any(r=>r.OriginEmpireIndex==buyer && r.DestinationEmpireIndex==partner && Alias(r.ResourceType,r.ResourceName)) ||
                v.Diplomacy.MajorRelations.Where(x=>x?.OtherEmpireIndex==partner).Take(2).ToArray() is not [var peer] ||
                peer is not {IsFullyKnown:true,OtherIsAlive:true,ViewerAccess:{},Conflict:{}} ||
                string.IsNullOrWhiteSpace(peer.DiplomaticState) || DiplomaticViewerRules.PartialContact(peer) ||
                peer.ViewerAccess.ViewerEmpireIndex!=buyer || peer.ViewerAccess.PartnerEmpireIndex!=partner ||
                peer.Conflict.ViewerEmpireIndex!=buyer || peer.Conflict.PartnerEmpireIndex!=partner ||
                !TradeBinding.TryGetKnownTradePartner(v,partner,out var link,out bool minor) || minor ||
                link is not {IsStrategicTradeAllowed:true,TradeFailureFlags:"None",RoadStatus:"Active",
                    HasSharedResourcesDescriptor:false,Offers:{},CurrentUpkeepExact:>=0m,BaseUpkeepExact:>=0m} ||
                link.CurrentUpkeepExact!=path.PartnerLinkUpkeepExact || !TradeBinding.ScopedPreviews(link) ||
                link.Offers.Any(x=>x==null) || link.Offers.Where(x=>Alias(x.ResourceType,x.ResourceName)).Take(2).ToArray() is not [var held] ||
                held is not {IsStrategic:true,IsSharedExchange:false,SharedCount:0,ReceivedCount:null,ExchangeRoadStatus:"Active",
                    ValidAccesses:[{ShortSupply:0,LeechedResources:0}],FrozenAccesses:{Count:0}} ||
                held.ResourceType!=start.ResourceType || held.ResourceName!=start.ResourceName ||
                held.PurchasedCount!=n || held.NativeDeliveredAccessCount!=n || held.Received()!=n ||
                held.MoneyCostExact!=path.SetupCostExact || held.MoneyCost!=(float)path.SetupCostExact.Value)return null;
            if(SelectedResource(v,selected) is not {ProducedAccessCount:>=0m,TotalAccessCountExact:decimal total,Receipt:{} receipt} item ||
                receipt.Cities<0 || receipt.Outposts<0 || receipt.Spy!=0 || receipt.Leech!=0 ||
                receipt.UnlockedBonusAccess is not (null or 0m) || receipt.GameDifficultyAccess is not (null or 0m) ||
                receipt.Foreign!=(long)selected.PurchasedCount+n || item.ProducedAccessCount!=(long)receipt.Cities+receipt.Outposts ||
                total!=item.ProducedAccessCount+receipt.Foreign || ResourceLedger.Access(item)!=total)return null;
            return new(partner,n,receipt.Cities,receipt.Outposts,path.SetupCostExact.Value,link.BaseUpkeepExact.Value,link.CurrentUpkeepExact.Value);
        }
        return Read(before,start) is {} old && old==Read(after,finish)?old:null;
    }
}
