using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    sealed record HeldSupply(int Seller,int Units,int Cities,int Outposts,decimal UnitPrice,decimal Base,decimal Current);

    // An initial 0 -> N order with one supplier may coexist with a paid and delivered
    // import from a different supplier. Bind both in the buyer's own visible rows.
    static HeldSupply? ExistingStrategicSupply(ActionWitness w,SingleImport terms,int count)
    {
        if(!terms.Strategic || terms.Incoming is <=0 or >int.MaxValue || count<2 ||
            terms.Incoming!=decimal.Truncate(terms.Incoming))return null;
        int n=(int)terms.Incoming;
        bool Is(J q,string code="ResourceType",string key="ResourceName")=>
            StringComparer.OrdinalIgnoreCase.Equals(q.S(code),terms.Type) || StringComparer.OrdinalIgnoreCase.Equals(q.S(key),terms.Name);
        bool Off(J row,string key)=>row.P(key).ValueKind==JsonValueKind.False;
        HeldSupply? Read(J v,int purchased){
            var m=v.P("Meta");var dip=v.P("Diplomacy");var net=dip.P("TradeNetwork");var routes=net.List("ActiveTradeRoutes").ToArray();
            if(!HasRows(dip,"KnownMinorFactions") || !HasRows(dip,"MajorRelations") || !UniqueKeys(net) ||
                net.I("ViewerEmpireIndex")!=w.Seat || !HasRows(net,"ActiveTradeRoutes") ||
                routes.Where(z=>z.I("DestinationEmpireIndex")==w.Seat && z.I("OriginEmpireIndex")!=terms.Seller && Is(z))
                    .Take(2).ToArray() is not [var path] || !UniqueKeys(path) ||
                path.S("ResourceType")!=terms.Type || path.S("ResourceName")!=terms.Name || path.S("TradeRoadStatus")!="Active" ||
                path.I("TradedAccessCount")!=n || path.P("DeliveredAccessCount").D()!=n ||
                new[]{"IsSharedResource","IsLeeched","IsShortSupplied","IsPathIntercepted"}.Any(k=>!Off(path,k)) ||
                path.P("SetupCostExact").D() is not decimal price || price<0)return null;
            int other=path.I("OriginEmpireIndex");
            var peer=Peer(v,w.Seat,other);var access=peer.P("ViewerAccess");var conflict=peer.P("Conflict");var link=peer.P("ExternalTrade");
            if(other<0 || other==w.Seat || other>=m.I("NumberOfMajorEmpires") ||
                routes.Any(x=>x.I("OriginEmpireIndex")==w.Seat && x.I("DestinationEmpireIndex")==other && Is(x)) ||
                m.List("KnownFameStandings").Count(x=>x.I("EmpireIndex")==other)!=1 ||
                !UniqueKeys(peer) || !UniqueKeys(access) || !UniqueKeys(conflict) || !UniqueKeys(link) ||
                access.I("ViewerEmpireIndex")!=w.Seat || access.I("PartnerEmpireIndex")!=other ||
                !peer.B("IsFullyKnown") || !peer.B("OtherIsAlive") || peer.S("DiplomaticState")=="PartialyKnown" ||
                conflict.S("EffectiveState")=="PartialyKnown" || conflict.S("ExternalSubState")=="PartialyKnown" ||
                !StrategicLink(link) || link.S("RoadStatus")!="Active" || link.S("TradeFailureFlags")!="None" ||
                !Off(link,"HasSharedResourcesDescriptor") || link.P("CurrentUpkeepExact").D() is not decimal upkeep || upkeep<0 ||
                link.P("BaseUpkeepExact").D() is not decimal basis || basis<0 || path.P("PartnerLinkUpkeepExact").D()!=upkeep ||
                link.List("Offers").Where(q=>Is(q)).Take(2).ToArray() is not [var o] || !UniqueKeys(o) ||
                o.S("ResourceType")!=terms.Type || o.S("ResourceName")!=terms.Name || !o.B("IsStrategic") ||
                o.S("ExchangeRoadStatus")!="Active" || o.I("PurchasedCount")!=n || o.P("NativeDeliveredAccessCount").D()!=n ||
                !Off(o,"IsSharedExchange") || o.I("SharedCount")!=0 || o.P("ReceivedCount").ValueKind!=JsonValueKind.Null ||
                !HasRows(o,"FrozenAccesses") || o.List("FrozenAccesses").Any() ||
                o.List("ValidAccesses").ToArray() is not [var part] || !UniqueKeys(part) || part.I("Value")!=n ||
                part.I("ShortSupply")!=0 || part.I("LeechedResources")!=0 || o.P("MoneyCostExact").D()!=price ||
                o.P("MoneyCost").D() is not decimal shown || (float)shown!=(float)price)return null;
            if(v.P("Economy").List("Resources").Where(q=>Is(q,"MapResourceName","Name")).Take(2).ToArray() is not [var item] ||
                !UniqueKeys(item) || item.P("Receipt") is not {ValueKind:JsonValueKind.Object} receipt || !UniqueKeys(receipt) ||
                receipt.I("Spy")!=0 || receipt.I("Leech")!=0 || receipt.I("Cities")<0 || receipt.I("Outposts")<0 ||
                new[]{"UnlockedBonusAccess","GameDifficultyAccess"}.Any(k=>receipt.P(k).Known() && receipt.P(k).D()!=0) ||
                receipt.I("Foreign")!=(long)purchased+n || item.P("ProducedAccessCount").D() is not decimal own ||
                own!=(long)receipt.I("Cities")+receipt.I("Outposts") || item.P("TotalAccessCountExact").D()!=own+receipt.I("Foreign"))return null;
            return new(other,n,receipt.I("Cities"),receipt.I("Outposts"),price,basis,upkeep);
        }
        return Read(w.Before,0) is {} old && old==Read(w.After,count)?old:null;
    }

    // Called only after the existing strategic proof, including the selected supplier's
    // independent license, delivery, total, balances and the bound simulation clocks.
    static TargetAssessment ExistingStrategicTarget(ActionWitness w,SimulationWitness a,SimulationWitness b,IncreasedPurchase data)
    {
        var r=data.Terms;
        if(ExistingStrategicSupply(w,r,data.Target) is not {} source)return Unread("UnboundOtherSupply");
        bool Same(J x)=>StringComparer.OrdinalIgnoreCase.Equals(x.S("Code"),r.Type) ||
            StringComparer.OrdinalIgnoreCase.Equals(x.S("Name"),r.Name);
        foreach(var (z,v,expected) in new[]{(a,w.Before,r.Own),(b,w.After,r.OwnAfter)}){
            var link=Peer(v,w.Seat,source.Seller).P("ExternalTrade");
            var ledger=z.Actual.List("BuyerLedger").ToArray();
            if(z.Snapshot.I("BuyerReadback")!=1 || z.Snapshot.I("MaintenanceReadback")!=1 ||
                ledger.Where(x=>x.I("Seller")==source.Seller).Take(2).ToArray() is not [var line] ||
                !UniqueKeys(line) || line.I("Buyer")!=w.Seat || !line.P("BaseMaintenance").Known() ||
                LinkCost(line,link,z.Scale,false) is not bool basis || LinkCost(line,link,z.Scale,true) is not bool current ||
                line.List("Items").Where(Same).Take(2).ToArray() is not [var item] || !UniqueKeys(item) ||
                item.S("Code")!=r.Type || item.S("Name")!=r.Name ||
                NativeDecimal(item.P("Licensed"),z.Scale) is not decimal bought ||
                NativeDecimal(item.P("Delivered"),z.Scale) is not decimal received ||
                NativeDecimal(item.P("Own"),z.Scale) is not decimal total)return Unread("NoIndependentOtherSupply");
            if(!basis || !current || bought!=source.Units || received!=source.Units || total!=expected)
                return Observed(false,"ConflictingOtherSupply");
            if(ledger.Where(x=>x.I("Seller")!=source.Seller && x.I("Seller")!=r.Seller)
                .Any(x=>x.List("Items").Any(q=>Same(q) && (q.P("Licensed").D()!=0 || q.P("Delivered").D()!=0))))
                return Unread("AdditionalSourceUnresolved");
        }
        return Observed(true,"InitialStrategicBatchOtherSupplyStable");
    }
}
