using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    // A suspended, intercepted license is still a license. It is not a delivery.
    // Never infer that fact from a missing offer, a missing route or a cash delta.
    sealed record SuspendedSource(int Seller,int Units,decimal Quote,decimal Base);
    static bool SuspendedAlias(J row,string code,string name,string type="ResourceType",string title="ResourceName")=>
        string.Equals(row.S(type),code,StringComparison.OrdinalIgnoreCase) ||
        string.Equals(row.S(title),name,StringComparison.OrdinalIgnoreCase);

    static bool OtherSuspended(ActionWitness w,int seller,string code,string name)=>
        new[]{w.Before,w.After}.Any(v=>v.At("Diplomacy.TradeNetwork").List("ActiveTradeRoutes")
            .Any(r=>r.I("DestinationEmpireIndex")==w.Seat && r.I("OriginEmpireIndex")!=seller &&
                SuspendedAlias(r,code,name) && r.S("TradeRoadStatus")=="Suspended"));

    static SuspendedSource? ReadSuspendedSource(ActionWitness w,int amount,string code,string name)
    {
        int viewer=w.Seat,active=w.Args.I("empireId"),limit=w.Before.P("Meta").I("NumberOfMajorEmpires");
        if(amount<2 || limit<3 || viewer<0 || viewer>=limit || active<0 || active>=limit || viewer==active || !MemoryName(code) ||
           !MemoryName(name) || w.Args.S("resource")!=code || w.Args.I("count")!=amount || w.Args.S("op")!="buy" ||
           w.Kind!="trade_resource" || w.Order!="OrderSetTradeResourceAccessCount" || !SuccessfulOrder(w.Primary))return null;
        bool False(J n,string key)=>n.P(key).ValueKind==JsonValueKind.False;
        bool Alias(J row)=>SuspendedAlias(row,code,name);
        bool Exact(J row)=>row.S("ResourceType")==code && row.S("ResourceName")==name;
        bool ValidPeer(J v,J peer,int seller){
            var access=peer.P("ViewerAccess");var conf=peer.P("Conflict");
            return seller>=0 && seller<limit && seller!=viewer && UniqueKeys(peer) &&
                v.P("Meta").List("KnownFameStandings").Count(x=>x.I("EmpireIndex")==seller)==1 &&
                peer.B("OtherIsAlive") && peer.B("IsFullyKnown") && peer.S("DiplomaticState") is not ("" or "PartialyKnown") &&
                conf.S("EffectiveState")!="PartialyKnown" && conf.S("ExternalSubState")!="PartialyKnown" &&
                access.I("ViewerEmpireIndex")==viewer && access.I("PartnerEmpireIndex")==seller &&
                conf.I("ViewerEmpireIndex")==viewer && conf.I("PartnerEmpireIndex")==seller;
        }
        SuspendedSource? Read(J v,bool post){
            int expected=post?amount:0;
            var dip=v.P("Diplomacy");var econ=v.P("Economy");var net=dip.P("TradeNetwork");
            if(v.P("Meta").I("NumberOfMajorEmpires")!=limit || v.P("Meta").I("EmpireIndex")!=viewer ||
               !HasRows(dip,"KnownMinorFactions") || !HasRows(dip,"MajorRelations") ||
               !UniqueKeys(v) || !UniqueKeys(net) || !HasRows(net,"ActiveTradeRoutes") || net.I("ViewerEmpireIndex")!=viewer)return null;
            var routes=net.List("ActiveTradeRoutes").ToArray();
            if(routes.Where(x=>x.I("OriginEmpireIndex")!=active && x.I("DestinationEmpireIndex")==viewer && Alias(x))
                .Take(2).ToArray() is not [var held] || !Exact(held) || held.S("TradeRoadStatus")!="Suspended" ||
               held.I("TradedAccessCount") is <=0 or int.MaxValue || held.P("DeliveredAccessCount").D()!=0 ||
               held.P("IsPathIntercepted").ValueKind!=JsonValueKind.True ||
               !False(held,"IsSharedResource") || !False(held,"IsShortSupplied") || !False(held,"IsLeeched") ||
               held.P("PartnerLinkUpkeepExact").D()!=0 || held.P("LinkUpkeepExact").D()!=0 ||
               held.P("SetupCostExact").D() is not decimal unit || unit is <=0 or >=int.MaxValue)return null;
            int prior=held.I("OriginEmpireIndex"),units=held.I("TradedAccessCount");
            var old=Peer(v,viewer,prior);var source=old.P("ExternalTrade");
            var chosen=Peer(v,viewer,active);var link=chosen.P("ExternalTrade");
            if(!ValidPeer(v,old,prior) || !ValidPeer(v,chosen,active) ||
               routes.Any(x=>x.I("OriginEmpireIndex")==viewer && Alias(x)) ||
               source.S("RoadStatus")!="Suspended" || source.S("TradeFailureFlags")!="OnGoingCrisis" ||
               source.P("CurrentUpkeepExact").D()!=0 || source.P("BaseUpkeepExact").D() is not decimal basis || basis<0 ||
               !False(source,"HasSharedResourcesDescriptor") || !False(link,"HasSharedResourcesDescriptor") ||
               link.S("RoadStatus")!="Active" || link.S("TradeFailureFlags")!="None" ||
               !link.B("IsLuxuryTradeAllowed") || !link.B("LuxuryCatalogVisible") ||
               source.List("Offers").Where(Alias).ToArray() is not [var frozen] ||
               link.List("Offers").Where(Alias).ToArray() is not [var offered] ||
               !Exact(frozen) || !Exact(offered) || !False(frozen,"IsStrategic") || !False(offered,"IsStrategic") ||
               frozen.S("IncreaseTradeFailures")!="OnGoingCrisis" || frozen.S("DecreaseTradeFailures")!="OnGoingCrisis" ||
               frozen.I("PurchasedCount")!=units || frozen.P("NativeDeliveredAccessCount").D()!=0 ||
               frozen.P("ReceivedCount").ValueKind!=JsonValueKind.Null || frozen.I("SharedCount")!=0 ||
               !False(frozen,"IsSharedExchange") || frozen.S("ExchangeRoadStatus")!="Suspended" ||
               !HasRows(frozen,"ValidAccesses") || frozen.List("ValidAccesses").Any() ||
               frozen.List("FrozenAccesses").ToArray() is not [var stopped] || stopped.I("Value")!=units ||
               stopped.I("ShortSupply")!=0 || stopped.I("LeechedResources")!=0 ||
               frozen.P("MoneyCostExact").D()!=unit || !Price39(frozen,"MoneyCost",out _) ||
               offered.I("PurchasedCount")!=expected || offered.P("NativeDeliveredAccessCount").D()!=expected ||
               !Price39(offered,"MoneyCost",out var paid) || paid<=0 || offered.I("AvailableCount")<amount ||
               link.P("CurrentUpkeepExact").D() is not decimal upkeep || upkeep<0 ||
               link.P("BaseUpkeepExact").D() is not decimal baseCost || baseCost<0)return null;
            bool Residual(J h)=>h.P("ExternalTrade").List("Offers").Any(x=>Alias(x) &&
                (x.I("PurchasedCount")!=0 || x.I("SharedCount")!=0 || x.P("ReceivedCount").D() is not (null or 0) ||
                 x.P("NativeDeliveredAccessCount").D() is not (null or 0) || x.List("ValidAccesses").Any() || x.List("FrozenAccesses").Any()));
            if(dip.List("MajorRelations").Any(p=>p.I("OtherEmpireIndex")!=active && p.I("OtherEmpireIndex")!=prior && Residual(p)) ||
               dip.List("KnownMinorFactions").Any(Residual) ||
               econ.List("Resources").Where(x=>SuspendedAlias(x,code,name,"MapResourceName","Name")).ToArray() is not [var item] ||
               item.S("MapResourceName")!=code || item.S("Name")!=name || !False(item,"IsStrategic") ||
               !item.B("HasAppeared") || !item.B("IsDiscovered") || !False(item,"HaveGodAccess") ||
               item.P("TotalAccessCountExact").D()!=expected || item.P("TotalAccessCount").D()!=expected ||
               item.P("ProducedAccessCount").D()!=0 || item.I("ExtractedInOwnTerritories")!=0)return null;
            var stub=item.P("Receipt");
            if(stub.I("Foreign")!=expected || stub.I("Spy")!=0 || stub.I("Leech")!=0 || stub.I("Cities")!=0 || stub.I("Outposts")!=0 ||
               new[]{"UnlockedBonusAccess","GameDifficultyAccess"}.Any(k=>stub.P(k).D()!=0) ||
               new[]{"AccessesFromCities","AccessesFromOutposts"}.Any(k=>!HasRows(stub,k) || stub.List(k).Any()))return null;
            if(!Price39(econ,"ResearchNet",out _) ||
               !Price39(econ,"TradeUpkeep",out _) || econ.P("MoneyNetExact").D() is not decimal netMoney ||
               econ.P("MoneyNet").ValueKind!=JsonValueKind.Number || !econ.P("MoneyNet").TryGetSingle(out float shown) ||
               !float.IsFinite(shown) || shown!=(float)netMoney)return null;
            var paidRows=routes.Where(x=>x.I("OriginEmpireIndex")==active && x.I("DestinationEmpireIndex")==viewer).ToArray();
            if(paidRows.Length==0 || paidRows.Count(Alias)!=(post?1:0) ||
               paidRows.Select(x=>x.S("ResourceType")).Distinct(StringComparer.OrdinalIgnoreCase).Count()!=paidRows.Length ||
               paidRows.Select(x=>x.S("ResourceName")).Distinct(StringComparer.OrdinalIgnoreCase).Count()!=paidRows.Length ||
               paidRows.Any(x=>x.S("TradeRoadStatus")!="Active" || x.P("PartnerLinkUpkeepExact").D()!=upkeep ||
                   !False(x,"IsSharedResource") || !False(x,"IsShortSupplied") || !False(x,"IsLeeched") ||
                   !False(x,"IsPathIntercepted") || x.I("TradedAccessCount")<=0 ||
                   x.P("DeliveredAccessCount").D()!=x.I("TradedAccessCount")))return null;
            return new(prior,units,unit,basis);
        }
        return Read(w.Before,false) is {} old && Read(w.After,true)==old?old:null;
    }
}
