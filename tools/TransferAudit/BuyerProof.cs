using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;
internal sealed partial class Trial
{
    // The synchronizer copies TradeUpkeep into BaseUpkeep and
    // TradeUpkeepAfterResourceDiversification into CurrentUpkeep.
    // Earlier observers read just the first. Never reconstruct the second.
    static bool? LinkCost(J row,J trade,int scale,bool current)
    {
        string key=current?"DiversifiedMaintenance":"Maintenance";
        if(NativeDecimal(row.P(key),scale) is not decimal amount || amount<0 ||
            trade.P(current?"CurrentUpkeepExact":"BaseUpkeepExact").ValueKind!=JsonValueKind.Number ||
            trade.P(current?"CurrentUpkeepExact":"BaseUpkeepExact").D() is not decimal mapped || mapped<0)return null;
        if(!current && row.P("BaseMaintenance").Known() && NativeDecimal(row.P("BaseMaintenance"),scale)!=amount)return false;
        return amount==mapped;
    }

    static bool? BuyerCount(J source,J shown,int scale,bool received)
    {
        var expected=NativeDecimal(source.P(received?"Delivered":"Licensed"),scale);
        var field=shown.P(received?"NativeDeliveredAccessCount":"PurchasedCount");
        if(expected is null or <0 || field.ValueKind!=JsonValueKind.Number || field.D() is not decimal actual ||
            actual<0 || !received && actual!=decimal.Truncate(actual))return null;
        return expected==actual;
    }

    void CompareBuyer(J v,J direct,int turn,int seat,int frame,int scale,bool first)
    {
        if(direct.I("BuyerReadback")!=1)return;
        string stage=first?"SimulationBuyer":"SimulationBuyerRepeat";
        void Check(string name,bool? yes,string state="Unavailable")=>
            CheckValue(stage,turn,seat,0,frame,name,"agrees",yes==true?"agrees":"different",yes.HasValue?null:state);
        var meta=v.P("Meta");var dip=v.P("Diplomacy");
        if(seat<0 || turn<=0 || scale<=0 || meta.I("EmpireIndex")!=seat || direct.I("Seat")!=seat ||
            meta.I("Turn")!=turn || meta.I("SandboxFrame")!=frame || !PublishedAt(direct.I("Frame"),frame) ||
            meta.I("NumberOfMajorEmpires")<=seat || !HasRows(direct,"BuyerLedger") || !HasRows(dip,"MajorRelations")){
            Check("Scope",null,"Unbound");return;
        }
        var native=direct.List("BuyerLedger").ToArray();
        var peers=dip.List("MajorRelations").Where(x=>x.B("IsFullyKnown") && x.B("OtherIsAlive") &&
            x.P("ExternalTrade").ValueKind==JsonValueKind.Object).ToArray();
        foreach(int seller in peers.Select(x=>x.I("OtherEmpireIndex")).Distinct()){
            var p=Peer(v,seat,seller);var trade=p.P("ExternalTrade");var access=p.P("ViewerAccess");
            if(seller<0 || seller>=meta.I("NumberOfMajorEmpires") || seller==seat ||
                access.I("ViewerEmpireIndex")!=seat || access.I("PartnerEmpireIndex")!=seller ||
                !p.B("OtherIsAlive") || !p.B("IsFullyKnown") || !HasRows(trade,"Offers")){
                Check("PartnerScope",null,"Unbound");continue;
            }
            string tag="Partner"+seller+".";
            var offers=trade.List("Offers").ToArray();
            var linked=native.Where(x=>x.I("Seller")==seller).ToArray();
            bool Active(J x)=>x.P("PurchasedCount").D()>0 || x.P("NativeDeliveredAccessCount").D()>0;
            if(!offers.Any(Active) && trade.P("CurrentUpkeepExact").D() is not >0 &&
                !linked.Any(x=>x.List("Items").Any(i=>i.P("Licensed").D()>0 || i.P("Delivered").D()>0)))continue;
            if(linked is not [var row] || row.I("Buyer")!=seat || !HasRows(row,"Items")){
                Check(tag+"Exchange",null,"Unbound");continue;
            }
            bool latest=direct.I("MaintenanceReadback")==1;
            Check(tag+"Base",latest && !row.P("BaseMaintenance").Known()?null:LinkCost(row,trade,scale,false));
            Check(tag+"Current",latest?LinkCost(row,trade,scale,true):null,latest?"Unavailable":"NoDirectCurrent");
            if(trade.P("HasSharedResourcesDescriptor").ValueKind!=JsonValueKind.False){
                Check(tag+"Licenses",null,"SharedOrUnknown");continue;
            }
            var goods=row.List("Items").ToArray();
            // Confirm each visible type once. Do not multiply a partner's
            // total upkeep by the number of goods. Never emit hidden IDs.
            int n=0;
            foreach(var offer in offers){
                string id=offer.S("ResourceType"),name=offer.S("ResourceName");
                var source=goods.Where(g=>g.S("Code")==id || g.S("Name")==name).ToArray();
                if(!Active(offer) && !source.Any(g=>g.P("Licensed").D()>0 || g.P("Delivered").D()>0))continue;
                string alias=tag+"Line"+(++n)+".";
                if(id=="" || name=="" || offers.Count(o=>o.S("ResourceType")==id || o.S("ResourceName")==name)!=1 ||
                    source is not [var item] || item.S("Code")!=id || item.S("Name")!=name ||
                    offer.P("IsSharedExchange").ValueKind!=JsonValueKind.False || offer.I("SharedCount")!=0){
                    Check(alias+"Identity",null,"Unbound");continue;
                }
                Check(alias+"Licensed",BuyerCount(item,offer,scale,false));
                Check(alias+"Delivered",BuyerCount(item,offer,scale,true));
            }
            if(goods.Any(g=>(g.P("Licensed").D()>0 || g.P("Delivered").D()>0) &&
                !offers.Any(o=>o.S("ResourceType")==g.S("Code") && o.S("ResourceName")==g.S("Name"))))
                Check(tag+"OtherLicenses",null,"MissingVisibleRow");
        }
    }
}