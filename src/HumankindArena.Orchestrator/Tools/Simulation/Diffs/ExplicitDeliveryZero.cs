using HumankindArena.Contracts;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator.Tools;

public sealed partial class SimulationOrderToolHandler
{
    // A zero-license row has no paid entitlement for Received() to value.
    // Only a single-item reduction can report the seller's separately measured
    // zero. Neither a removed route nor a change in funds supplies this value.
    internal static bool ExplicitDeliveryZero(EmpireCompleteHumanView before,EmpireCompleteHumanView after,
        int seller,TradedResourceOfferDto prior,TradedResourceOfferDto now)
    {
        if(!PlayerViewBoundary.SameFrameScope(before,after) ||
            before.Meta is not {Turn:>0,IsAlive:true,EmpireIndex:>=0,BridgeVersion:"0.6.20",WorldSeed:null,
                SandboxFrame:>=0,SeatObservationSequence:>0,WorldWidth:>0,WorldHeight:>0} a ||
            after.Meta is not {IsAlive:true,BridgeVersion:"0.6.20",WorldSeed:null,SeatObservationSequence:>0} b ||
            a.EmpireGuid==0 || a.EmpireGuid!=b.EmpireGuid || a.NumberOfMajorEmpires!=b.NumberOfMajorEmpires ||
            a.WorldWidth!=b.WorldWidth || a.WorldHeight!=b.WorldHeight || a.WorldWrap!=b.WorldWrap ||
            string.IsNullOrWhiteSpace(a.GameId) || string.IsNullOrWhiteSpace(a.LoadId) ||
            seller<0 || seller>=a.NumberOfMajorEmpires || a.EmpireIndex>=a.NumberOfMajorEmpires || seller==a.EmpireIndex ||
            a.SeatObservationSequence>=b.SeatObservationSequence || a.SandboxFrame>=b.SandboxFrame ||
            a.CapturedAtUtc==default || b.CapturedAtUtc<=a.CapturedAtUtc ||
            before.UnavailableSections is not {Count:0} || after.UnavailableSections is not {Count:0} ||
            prior is not {PurchasedCount:>0,SharedCount:0,IsSharedExchange:false,ReceivedCount:null,
                DecreaseTradeFailures:"None",ExchangeRoadStatus:"Active",FrozenAccesses:{Count:0},
                ValidAccesses:[{ShortSupply:0,LeechedResources:0}]} ||
            prior.NativeDeliveredAccessCount!=prior.PurchasedCount || prior.Received()!=prior.PurchasedCount ||
            now is not {PurchasedCount:0,SharedCount:0,IsSharedExchange:false,ReceivedCount:null,
                NativeDeliveredAccessCount:0m,ValidAccesses:{Count:0},FrozenAccesses:{Count:0},
                ExchangeRoadStatus:"Active" or "None"} ||
            prior.ResourceType!=now.ResourceType || prior.ResourceName!=now.ResourceName ||
            string.IsNullOrWhiteSpace(now.ResourceType) || string.IsNullOrWhiteSpace(now.ResourceName) ||
            prior.IsStrategic!=now.IsStrategic)return false;
        int buyer=a.EmpireIndex;
        bool Alias(string? type,string? name)=>
            string.Equals(type,now.ResourceType,StringComparison.OrdinalIgnoreCase) ||
            string.Equals(name,now.ResourceName,StringComparison.OrdinalIgnoreCase);
        bool Side(EmpireCompleteHumanView v,TradedResourceOfferDto item,bool cleared,
            out decimal all,out int foreign)
        {
            all=foreign=0;
            if(v.Diplomacy?.MajorRelations?.Where(z=>z?.OtherEmpireIndex==seller).Take(2).ToArray() is not [var peer] ||
                peer is not {IsFullyKnown:true,OtherIsAlive:true,ViewerAccess:{},Conflict:{}} ||
                DiplomaticViewerRules.PartialContact(peer) ||
                peer.ViewerAccess.ViewerEmpireIndex!=buyer || peer.ViewerAccess.PartnerEmpireIndex!=seller ||
                peer.Conflict.ViewerEmpireIndex!=buyer || peer.Conflict.PartnerEmpireIndex!=seller ||
                !TradeBinding.TryGetKnownTradePartner(v,seller,out var link,out bool minor) || minor ||
                link is not {HasSharedResourcesDescriptor:false,TradeFailureFlags:"None",Offers:{}} ||
                !TradeBinding.ScopedPreviews(link) || link.RoadStatus!=item.ExchangeRoadStatus ||
                (item.IsStrategic?link.IsStrategicTradeAllowed!=true || link.StrategicCatalogVisible!=true:
                    link.IsLuxuryTradeAllowed!=true || link.LuxuryCatalogVisible!=true) ||
                link.Offers.Any(o=>o==null) ||
                link.Offers.Where(o=>Alias(o.ResourceType,o.ResourceName)).Take(2).ToArray() is not [var hit] ||
                !ReferenceEquals(hit,item) ||
                v.Economy?.Resources is not {} resources || resources.Any(r=>r==null) ||
                resources.Count(r=>Alias(r.MapResourceName,r.Name))!=1 ||
                SelectedResource(v,item) is not {IsDiscovered:true,HasAppeared:true,IsResourceUnlocked:true,
                    HaveGodAccess:false,TotalAccessCountExact:decimal exact,Receipt:{}} resource ||
                exact<0 || exact>int.MaxValue || decimal.Truncate(exact)!=exact ||
                ResourceLedger.Access(resource)!=exact || resource.Receipt.Foreign<item.PurchasedCount ||
                resource.Receipt.Foreign>exact ||
                v.Diplomacy.TradeNetwork is not {ActiveTradeRoutes:{} routes} net ||
                net.ViewerEmpireIndex!=buyer || routes.Any(r=>r==null || r.OriginEmpireIndex<0 || r.DestinationEmpireIndex<0))return false;
            all=exact;foreign=resource.Receipt.Foreign;
            var lines=routes.Where(r=>r.DestinationEmpireIndex==buyer && Alias(r.ResourceType,r.ResourceName))
                .Take(2).ToArray();
            if(cleared)return lines.Length==0 && foreign==0 &&
                (routes.Any(r=>r.OriginEmpireIndex==seller && r.DestinationEmpireIndex==buyer &&
                    r.TradeRoadStatus=="Active" && !string.IsNullOrWhiteSpace(r.ResourceName) &&
                    !string.IsNullOrWhiteSpace(r.ResourceType))==(link.RoadStatus=="Active"));
            return lines is [{IsSharedResource:false,IsPathIntercepted:false,IsShortSupplied:false,
                       IsLeeched:false,TradeRoadStatus:"Active"} loss] && loss.OriginEmpireIndex==seller &&
                loss.ResourceType==item.ResourceType && loss.ResourceName==item.ResourceName &&
                loss.TradedAccessCount==item.PurchasedCount && loss.DeliveredAccessCount==item.PurchasedCount &&
                foreign==item.PurchasedCount;
        }
        // A partner road can stay active when other imports survive. An
        // unidentified row or an inconsistent companion cannot prove that.
        bool Retained(EmpireCompleteHumanView v,out Dictionary<string,(string Type,string Name,int Count)> keep)
        {
            keep=new(StringComparer.OrdinalIgnoreCase);
            bool AlsoOffered(TradePartnerStateDto? p)=>p?.Offers?.Any(o=>o!=null &&
                Alias(o.ResourceType,o.ResourceName) && (o.PurchasedCount!=0 || o.SharedCount!=0 ||
                o.ReceivedCount is not (null or 0) || o.NativeDeliveredAccessCount is not (null or 0m) ||
                o.ValidAccesses is {Count:>0} || o.FrozenAccesses is {Count:>0}))==true;
            if(v.Diplomacy.MajorRelations.Any(r=>r!=null && r.OtherEmpireIndex!=seller && AlsoOffered(r.ExternalTrade)) ||
                v.Diplomacy.KnownMinorFactions?.Any(r=>r!=null && AlsoOffered(r.ExternalTrade))==true)return false;
            var names=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach(var r in v.Diplomacy.TradeNetwork.ActiveTradeRoutes){
                if(r.DestinationEmpireIndex!=buyer)continue;
                if(r.OriginEmpireIndex==buyer || string.IsNullOrWhiteSpace(r.ResourceType) ||
                    string.IsNullOrWhiteSpace(r.ResourceName) || r.ResourceType!=r.ResourceType.Trim() ||
                    r.ResourceName!=r.ResourceName.Trim())return false;
                if(r.OriginEmpireIndex!=seller || Alias(r.ResourceType,r.ResourceName))continue;
                if(r is not {IsSharedResource:false,IsPathIntercepted:false,IsShortSupplied:false,
                    IsLeeched:false,TradeRoadStatus:"Active",TradedAccessCount:>0 and <int.MaxValue} ||
                    r.DeliveredAccessCount!=r.TradedAccessCount || !names.Add(r.ResourceName) ||
                    !keep.TryAdd(r.ResourceType,(r.ResourceType,r.ResourceName,r.TradedAccessCount.Value)))return false;
            }
            return true;
        }
        return Side(before,prior,false,out var first,out _) &&
            Side(after,now,true,out var last,out _) && first-last==prior.PurchasedCount &&
            Retained(before,out var oldRows) && Retained(after,out var newRows) &&
            oldRows.Count==newRows.Count && oldRows.All(x=>newRows.TryGetValue(x.Key,out var y) && x.Value==y);
    }
}
