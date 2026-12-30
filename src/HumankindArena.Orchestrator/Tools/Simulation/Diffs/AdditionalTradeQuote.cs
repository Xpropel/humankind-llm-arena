using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator.Tools;

public sealed partial class SimulationOrderToolHandler
{
    // The command specifies the new total purchased from one seller. An
    // additional quote belongs to the change, not to the full license count.
    internal static string AdditionalTradeQuote(EmpireCompleteHumanView before,EmpireCompleteHumanView after,
        int seller,TradedResourceOfferDto start,TradedResourceOfferDto finish,bool initialBatch=false)
    {
        if(!PlayerViewBoundary.SameFrameScope(before,after) ||
            before.Meta is not {Turn:>0,IsAlive:true,EmpireIndex:>=0,BridgeVersion:"0.6.20",WorldSeed:null,
                SandboxFrame:>=0,SeatObservationSequence:>0,WorldWidth:>0,WorldHeight:>0} a ||
            after.Meta is not {IsAlive:true,BridgeVersion:"0.6.20",WorldSeed:null,SeatObservationSequence:>0} b ||
            a.SeatObservationSequence>=b.SeatObservationSequence || a.SandboxFrame>=b.SandboxFrame ||
            a.CapturedAtUtc==default || b.CapturedAtUtc<=a.CapturedAtUtc || string.IsNullOrWhiteSpace(a.GameId) ||
            string.IsNullOrWhiteSpace(a.LoadId) || a.NumberOfMajorEmpires!=b.NumberOfMajorEmpires ||
            seller<0 || seller>=a.NumberOfMajorEmpires || a.EmpireIndex>=a.NumberOfMajorEmpires || seller==a.EmpireIndex ||
            before.UnavailableSections is not {Count:0} || after.UnavailableSections is not {Count:0} ||
            start is not {IsSharedExchange:false,SharedCount:0,
                IncreaseTradeFailures:"None",MoneyCostExact:>=0m and <=int.MaxValue} ||
            (initialBatch ? start.PurchasedCount!=0 || finish==null || finish.PurchasedCount<2 :
                start.PurchasedCount<=0 || start.ExchangeRoadStatus!="Active") ||
            finish is not {IsSharedExchange:false,SharedCount:0,ExchangeRoadStatus:"Active"} ||
            finish.IsStrategic!=start.IsStrategic ||
            finish.PurchasedCount<=start.PurchasedCount || finish.PurchasedCount>start.AvailableCount ||
            string.IsNullOrWhiteSpace(start.ResourceType) || string.IsNullOrWhiteSpace(start.ResourceName) ||
            start.ResourceType!=finish.ResourceType || start.ResourceName!=finish.ResourceName ||
            start.MoneyCostExact!=finish.MoneyCostExact || start.MoneyCost!=(float)start.MoneyCostExact.Value ||
            finish.MoneyCost!=start.MoneyCost)return "";
        // The row is public even if some strategic goods are undiscovered.
        // No category preview, first-batch inference or price fallback.
        bool SingleStrategic(EmpireCompleteHumanView v,TradedResourceOfferDto expected){
            if(expected.ReceivedCount.HasValue || expected.AvailableCount<finish.PurchasedCount ||
                v.Diplomacy?.MajorRelations?.Where(x=>x?.OtherEmpireIndex==seller).Take(2).ToArray() is not [var peer] ||
                peer is not {OtherIsAlive:true,IsFullyKnown:true,ViewerAccess:{},Conflict:{}} ||
                DiplomaticViewerRules.PartialContact(peer) ||
                peer.ViewerAccess.ViewerEmpireIndex!=a.EmpireIndex || peer.ViewerAccess.PartnerEmpireIndex!=seller ||
                peer.Conflict.ViewerEmpireIndex!=a.EmpireIndex || peer.Conflict.PartnerEmpireIndex!=seller ||
                !TradeBinding.TryGetKnownTradePartner(v,seller,out var link,out bool minor) || minor ||
                link is not {TradeFailureFlags:"None",RoadStatus:"Active",IsStrategicTradeAllowed:true,
                    HasSharedResourcesDescriptor:false,Offers:{}} || !TradeBinding.ScopedPreviews(link) ||
                link.Offers.Any(x=>x==null) || link.Offers.Where(x=>
                    string.Equals(x.ResourceType,expected.ResourceType,StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(x.ResourceName,expected.ResourceName,StringComparison.OrdinalIgnoreCase))
                    .Take(2).ToArray() is not [var offered] || !ReferenceEquals(expected,offered) ||
                v.Economy?.Resources is not {} resources || resources.Any(x=>x==null) ||
                resources.Where(x=>string.Equals(x.MapResourceName,expected.ResourceType,StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(x.Name,expected.ResourceName,StringComparison.OrdinalIgnoreCase)).Take(2).ToArray()
                    is not [{HasAppeared:true,IsStrategic:true,IsDiscovered:true,IsResourceUnlocked:true,HaveGodAccess:false}])return false;
            return true;
        }
        if(start.IsStrategic && (start.MoneyCostExact<=0m || a.EmpireGuid==0 || a.EmpireGuid!=b.EmpireGuid ||
            !SingleStrategic(before,start) || !SingleStrategic(after,finish) ||
            initialBatch && !InitialStrategicRows(before,after,seller,start,finish)))return "";
        int added=finish.PurchasedCount-start.PurchasedCount;
        decimal price=start.MoneyCostExact.Value;
        decimal total=price*added;
        bool Leg(EmpireCompleteHumanView view,TradedResourceOfferDto item)
        {
            if(item.Received()!=item.PurchasedCount || item.NativeDeliveredAccessCount!=item.PurchasedCount ||
                item.ValidAccesses is not [{ShortSupply:0,LeechedResources:0} selected] || selected.Value!=item.PurchasedCount ||
                item.FrozenAccesses is not {Count:0} || view.Diplomacy?.TradeNetwork is not {ActiveTradeRoutes:{} routes} net ||
                net.ViewerEmpireIndex!=a.EmpireIndex || routes.Any(r=>r==null || r.OriginEmpireIndex<0 || r.DestinationEmpireIndex<0) ||
                routes.Where(r=>r.OriginEmpireIndex==seller && r.DestinationEmpireIndex==a.EmpireIndex &&
                    (r.ResourceName==item.ResourceName || r.ResourceType==item.ResourceType)).Take(2).ToArray() is not [var path])return false;
            return path is {TradeRoadStatus:"Active",IsSharedResource:false,IsShortSupplied:false,IsPathIntercepted:false,IsLeeched:false}
                && path.ResourceName==item.ResourceName && path.ResourceType==item.ResourceType && path.SetupCostExact==price &&
                path.TradedAccessCount==item.PurchasedCount && path.DeliveredAccessCount==item.PurchasedCount;
        }
        if(start.AffordableCount<added || (initialBatch ?
                FirstTradeDelivery.VerifiedQuote(before,after,seller,start,finish,added)!=price :
                !Leg(before,start)) || !Leg(after,finish) ||
            before.Economy is not {Resources:{},MoneyStockExact:>=0m,MoneyStockRaw:not null,FixedPointScale:>0} old ||
            after.Economy is not {Resources:{},MoneyStockExact:>=0m,MoneyStockRaw:not null,FixedPointScale:>0} now ||
            old.FixedPointScale!=now.FixedPointScale ||
            !BalanceReading.Consistent(old.MoneyStock,old.MoneyStockExact,old.MoneyStockRaw,old.FixedPointScale) ||
            !BalanceReading.Consistent(now.MoneyStock,now.MoneyStockExact,now.MoneyStockRaw,now.FixedPointScale) ||
            old.MoneyStockExact-now.MoneyStockExact!=total ||
            SelectedResource(before,start) is not {Receipt:{} prev} p || SelectedResource(after,finish) is not {Receipt:{} curr} q ||
            ResourceLedger.Access(p) is not decimal all || all<start.PurchasedCount || all>int.MaxValue || all!=decimal.Truncate(all) ||
            ResourceLedger.Access(q)!=all+added || prev.Foreign<start.PurchasedCount || prev.Foreign>all ||
            curr.Foreign!=(long)prev.Foreign+added)return "";
        if(initialBatch){
            // The quoted total and the observed stock change are separate facts.
            decimal decrease=old.MoneyStockExact.Value-now.MoneyStockExact.Value;
            return FormattableString.Invariant($" | First purchase from this seller {added} @ {price:G29} Money each. Total quote {total:G29} Money. Treasury decrease {decrease:G29} Money (all changes)");
        }
        return FormattableString.Invariant($" | Added {added} @ {price:G29} Money each. Total quote {total:G29} Money. Target count includes prior licenses");
    }

    // An active partner road may be carrying unrelated resources. Keep its
    // other imports and exports fixed. One separate, unchanged supplier may account for
    // the entire prior foreign total. The quote, access and stock checks remain mandatory.
    private static bool InitialStrategicRows(EmpireCompleteHumanView before,EmpireCompleteHumanView after,
        int seller,TradedResourceOfferDto start,TradedResourceOfferDto finish)
    {
        int buyer=before.Meta.EmpireIndex;
        if(start.PurchasedCount!=0 || SelectedResource(before,start)?.Receipt is not {Foreign:>=0} opening)return false;
        var heldSource=opening.Foreign>0 ? ExistingStrategicSupply(before,after,seller,start,finish) : null;
        if(opening.Foreign>0 && heldSource?.Units!=opening.Foreign)return false;
        bool Alias(string? code,string? name)=>
            string.Equals(code,start.ResourceType,StringComparison.OrdinalIgnoreCase) ||
            string.Equals(name,start.ResourceName,StringComparison.OrdinalIgnoreCase);
        bool Competing(TradePartnerStateDto? link)=>link?.Offers?.Any(q=>q!=null && Alias(q.ResourceType,q.ResourceName) &&
            (q.PurchasedCount!=0 || q.SharedCount!=0 || q.ReceivedCount is not (null or 0) ||
             q.NativeDeliveredAccessCount is not (null or 0m) || q.ValidAccesses is {Count:>0} || q.FrozenAccesses is {Count:>0}))==true;
        bool Side(EmpireCompleteHumanView v,TradedResourceOfferDto item,out Dictionary<string,(string Code,string Name,int N)> others)
        {
            others=new(StringComparer.OrdinalIgnoreCase);
            if(v.Meta.KnownFameStandings?.Count(q=>q?.EmpireIndex==seller)!=1 ||
               v.Diplomacy.TradeNetwork is not {ActiveTradeRoutes:{} rows} network || network.ViewerEmpireIndex!=buyer ||
               rows.Any(q=>q==null || q.OriginEmpireIndex<0 || q.DestinationEmpireIndex<0) ||
               v.Diplomacy.MajorRelations.Any(q=>q!=null && q.OtherEmpireIndex!=seller && q.OtherEmpireIndex!=heldSource?.Seller && Competing(q.ExternalTrade)) ||
               v.Diplomacy.KnownMinorFactions?.Any(q=>q!=null && Competing(q.ExternalTrade))==true ||
               !TradeBinding.TryGetKnownTradePartner(v,seller,out var link,out bool minor) || minor ||
               link.CurrentUpkeepExact is not >=0m || link.RoadStatus!=item.ExchangeRoadStatus ||
               SelectedResource(v,item) is not {Receipt:{} receipt,TotalAccessCountExact:decimal exact} resource ||
               receipt.Foreign!=(long)item.PurchasedCount+opening.Foreign || ResourceLedger.Access(resource)!=exact)return false;
            var names=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach(var path in rows){
                bool export=path.OriginEmpireIndex==buyer && path.DestinationEmpireIndex==seller;
                if(!export && path.DestinationEmpireIndex!=buyer)continue;
                if(Alias(path.ResourceType,path.ResourceName)){
                    if(path.OriginEmpireIndex==heldSource?.Seller && path.DestinationEmpireIndex==buyer)continue;
                    if(path.OriginEmpireIndex!=seller || path.ResourceType!=start.ResourceType ||
                       path.ResourceName!=start.ResourceName || path.PartnerLinkUpkeepExact!=link.CurrentUpkeepExact)return false;
                    continue; // the selected route is checked in Leg and VerifiedQuote
                }
                if(!export && path.OriginEmpireIndex!=seller)continue;
                string side=export?"out/":"in/";
                if(string.IsNullOrWhiteSpace(path.ResourceType) || string.IsNullOrWhiteSpace(path.ResourceName) ||
                   path is not {TradeRoadStatus:"Active",IsSharedResource:false,IsPathIntercepted:false,
                       IsShortSupplied:false,IsLeeched:false,TradedAccessCount:>0 and <int.MaxValue} ||
                   path.DeliveredAccessCount!=path.TradedAccessCount || !export && path.PartnerLinkUpkeepExact!=link.CurrentUpkeepExact ||
                   !names.Add(side+path.ResourceName) || !others.TryAdd(side+path.ResourceType,
                       (path.ResourceType,path.ResourceName,path.TradedAccessCount.Value)))return false;
                if(!export && (link.Offers.Where(o=>string.Equals(o.ResourceName,path.ResourceName,StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(o.ResourceType,path.ResourceType,StringComparison.OrdinalIgnoreCase)).Take(2).ToArray() is not [var held] ||
                    held.ResourceName!=path.ResourceName || held.ResourceType!=path.ResourceType ||
                    held is not {IsSharedExchange:false,ExchangeRoadStatus:"Active",FrozenAccesses:{Count:0},
                        ValidAccesses:[{ShortSupply:0,LeechedResources:0}]} ||
                    held.PurchasedCount!=path.TradedAccessCount || held.NativeDeliveredAccessCount!=path.DeliveredAccessCount ||
                    held.Received()!=path.DeliveredAccessCount))return false;
            }
            foreach(var offer in link.Offers){
                if(!ReferenceEquals(offer,item) && (offer.PurchasedCount>0 || offer.NativeDeliveredAccessCount>0m) &&
                   (string.IsNullOrWhiteSpace(offer.ResourceType) || !others.ContainsKey("in/"+offer.ResourceType)))return false;
            }
            return others.Keys.Any(k=>k.StartsWith("in/",StringComparison.Ordinal));
        }
        return Side(before,start,out var a) && Side(after,finish,out var b) &&
            a.Count==b.Count && a.All(q=>b.TryGetValue(q.Key,out var value) && value==q.Value);
    }
}
