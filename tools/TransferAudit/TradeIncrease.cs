using System.Globalization;
using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;
internal sealed partial class Trial
{
    // Count is a target level. Two corroborating deliveries and a matching
    // quote difference are required before we describe the additional access.
    sealed record IncreasedPurchase(SingleImport Terms,int Previous,int Target);
    static IncreasedPurchase? ReadIncrease(ActionWitness w)
    {
        J p=w.Parameters,arg=w.Args,t=w.Primary,a=w.Before.P("Meta"),b=w.After.P("Meta");
        int seller=arg.I("empireId"),target=arg.I("count");string id=arg.S("resource");
        if(w.Kind!="trade_resource" || w.Order!="OrderSetTradeResourceAccessCount" || !SuccessfulOrder(t) ||
            t.S("ActionId")=="" || t.S("ActionType")!=w.Kind || t.S("OrderType")!=w.Order ||
            p.ValueKind!=JsonValueKind.Object || arg.ValueKind!=JsonValueKind.Object || !UniqueKeys(p) || !UniqueKeys(arg) ||
            p.EnumerateObject().Count()!=4 || arg.EnumerateObject().Count()!=4 || arg.S("op")!="buy" ||
            target<2 || p.S("count")!=target.ToString(CultureInfo.InvariantCulture) || seller<0 || seller==w.Seat || w.Seat<0 || w.T<=0 ||
            p.S("otherEmpireIndex")!=seller.ToString(CultureInfo.InvariantCulture) || string.IsNullOrWhiteSpace(id) ||
            p.S("resourceType")!=id || a.I("SandboxFrame")<0 || b.I("SandboxFrame")!=w.Frame || a.I("SandboxFrame")>=w.Frame ||
            a.P("SeatObservationSequence").D() is not decimal seq || seq<1 || !(b.P("SeatObservationSequence").D()>seq) ||
            new[]{"GameId","LoadId","BridgeVersion"}.Any(k=>string.IsNullOrWhiteSpace(a.S(k)) || a.S(k)!=b.S(k)) ||
            new[]{a,b}.Any(m=>m.I("EmpireIndex")!=w.Seat || m.I("Turn")!=w.T || !m.B("IsAlive") ||
                m.I("NumberOfMajorEmpires")<=Math.Max(seller,w.Seat)) || a.I("NumberOfMajorEmpires")!=b.I("NumberOfMajorEmpires") ||
            new[]{w.Before,w.After}.Any(v=>!HasRows(v,"UnavailableSections") || v.List("UnavailableSections").Any()))return null;
        var old=Peer(w.Before,w.Seat,seller);var now=Peer(w.After,w.Seat,seller);
        if(new[]{old,now}.Any(x=>!x.B("IsFullyKnown") || !x.B("OtherIsAlive") ||
            x.P("ViewerAccess").I("ViewerEmpireIndex")!=w.Seat || x.P("ViewerAccess").I("PartnerEmpireIndex")!=seller))return null;
        J left=old.P("ExternalTrade"),right=now.P("ExternalTrade");
        bool False(J x,string k)=>x.P(k).ValueKind==JsonValueKind.False;
        bool strategic=left.List("Offers").Any(x=>x.S("ResourceType")==id && x.B("IsStrategic"));
        if(new[]{left,right}.Any(h=>!(strategic?StrategicLink(h):h.B("IsLuxuryTradeAllowed") && h.B("LuxuryCatalogVisible")) ||
            h.S("TradeFailureFlags")!="None" || !False(h,"HasSharedResourcesDescriptor") || !HasRows(h,"Offers")) ||
            left.List("Offers").Where(r=>r.S("ResourceType")==id).ToArray() is not [var l] ||
            right.List("Offers").Where(r=>r.S("ResourceType")==id).ToArray() is not [var r] ||
            l.S("ResourceName")=="" || l.S("ResourceName")!=r.S("ResourceName") || l.I("AvailableCount")<1 ||
            l.I("AffordableCount")<1 || l.S("IncreaseTradeFailures")!="None" || l.P("MoneyCostExact").D() is not decimal quote ||
            quote<0 || l.P("MoneyCost").D() is not decimal projected || (float)projected!=(float)quote ||
            ImportAnnouncement(seller,left,l,target)!=p.S("quote"))return null;
        string name=l.S("ResourceName");
        bool SameType(J row)=>row.S("ResourceName")==name || row.S("ResourceType")==id;
        bool Exact(J row)=>row.S("ResourceName")==name && row.S("ResourceType")==id;
        int previous=l.I("PurchasedCount");
        if(previous==0)return FirstImport(w,target) is {} batch ? new(batch,0,target) : null;
        if(previous<0 || previous>=target)return null;
        int delta=target-previous;
        if(a.P("CapturedAtUtc") is not {ValueKind:JsonValueKind.String} stamp ||
            b.P("CapturedAtUtc") is not {ValueKind:JsonValueKind.String} finish ||
            !stamp.TryGetDateTimeOffset(out var t0) || !finish.TryGetDateTimeOffset(out var t1) || t0==default || t1<=t0 ||
            a.I("WorldWidth")<=0 || a.I("WorldWidth")!=b.I("WorldWidth") ||
            a.I("WorldHeight")<=0 || a.I("WorldHeight")!=b.I("WorldHeight") || !UniqueKeys(a) || !UniqueKeys(b) ||
            !UniqueKeys(t) || !UniqueKeys(w.Before) || !UniqueKeys(w.After))return null;
        if(target>l.I("AvailableCount") || r.I("PurchasedCount")!=target ||
            l.I("AffordableCount")<delta || quote>int.MaxValue || r.P("MoneyCostExact").D()!=quote ||
            r.P("MoneyCost").D() is not decimal projectedNow || (float)projectedNow!=(float)quote ||
            a.S("BridgeVersion")!="0.6.20" || a.P("WorldSeed").Known() || b.P("WorldSeed").Known() ||
            !UniqueKeys(l) || !UniqueKeys(r) || !UniqueKeys(left) || !UniqueKeys(right))return null;
        decimal totalQuote=delta*quote;
        bool ValidOffer(J o,int units)=>o.P("IsStrategic").ValueKind==(strategic?JsonValueKind.True:JsonValueKind.False) && False(o,"IsSharedExchange") && o.I("SharedCount")==0 &&
            o.S("ExchangeRoadStatus")=="Active" && o.P("ReceivedCount").ValueKind==JsonValueKind.Null &&
            o.P("NativeDeliveredAccessCount").D()==units && HasRows(o,"FrozenAccesses") && !o.List("FrozenAccesses").Any() &&
            HasRows(o,"ValidAccesses") && o.List("ValidAccesses").ToArray() is [var entry] && UniqueKeys(entry) &&
            entry.I("Value")==units && entry.I("ShortSupply")==0 && entry.I("LeechedResources")==0;
        if(new[]{left,right}.Any(k=>k.List("Offers").Count(SameType)!=1 || k.S("RoadStatus")!="Active") ||
            !ValidOffer(l,previous) || !ValidOffer(r,target))return null;

        J u=w.Before.At("Diplomacy.TradeNetwork"),v=w.After.At("Diplomacy.TradeNetwork");
        J[] Routes(J scope)=>scope.List("ActiveTradeRoutes").Where(x=>x.I("OriginEmpireIndex")==seller &&
            x.I("DestinationEmpireIndex")==w.Seat).ToArray();
        var first=Routes(u);var last=Routes(v);
        bool Leg(J[] list,int n)=>list.Where(SameType).ToArray() is [var item] && Exact(item) && UniqueKeys(item) &&
            item.I("TradedAccessCount")==n && item.P("DeliveredAccessCount").D()==n &&
            item.P("SetupCostExact").D()==quote && new[]{"IsSharedResource","IsPathIntercepted","IsShortSupplied","IsLeeched"}.All(k=>False(item,k));
        if(new[]{u,v}.Any(tn=>!UniqueKeys(tn) || tn.I("ViewerEmpireIndex")!=w.Seat || !HasRows(tn,"ActiveTradeRoutes") ||
            tn.List("ActiveTradeRoutes").Any(x=>x.I("OriginEmpireIndex")<0 || x.I("DestinationEmpireIndex")<0)) ||
            !Leg(first,previous) || !Leg(last,target) || first.Length!=last.Length || first.Concat(last).Any(row=>
                row.S("TradeRoadStatus")!="Active" || row.S("ResourceName")=="" || row.S("ResourceType")=="") ||
            new[]{first,last}.Any(rows=>rows.Select(z=>z.S("ResourceType")).Distinct().Count()!=rows.Length ||
                rows.Select(z=>z.S("ResourceName")).Distinct(StringComparer.OrdinalIgnoreCase).Count()!=rows.Length) ||
            first.Where(row=>!SameType(row)).Any(x=>!last.Any(y=>y.S("ResourceType")==x.S("ResourceType") &&
                y.S("ResourceName")==x.S("ResourceName") && y.I("TradedAccessCount")==x.I("TradedAccessCount") &&
                y.P("DeliveredAccessCount").D()==x.P("DeliveredAccessCount").D())))return null;
        // A purchase from a different seller must not account for the increase.
        static IEnumerable<(int,string,string,int,string,string)> Other(J net,int who,int from,string resource,string resourceName)=>net.List("ActiveTradeRoutes")
            .Where(z=>z.I("DestinationEmpireIndex")==who && z.I("OriginEmpireIndex")!=from &&
                (z.S("ResourceType")==resource || z.S("ResourceName")==resourceName))
            .Select(z=>(z.I("OriginEmpireIndex"),z.S("ResourceType"),z.S("ResourceName"),z.I("TradedAccessCount"),
                z.P("DeliveredAccessCount").Value(),z.S("TradeRoadStatus"))).Order();
        if(!Other(u,w.Seat,seller,id,name).SequenceEqual(Other(v,w.Seat,seller,id,name)))return null;
        J money=w.Before.P("Economy"),after=w.After.P("Economy");
        J Own(J inView){
            var res=inView.List("Resources").Where(x=>x.S("MapResourceName")==id || x.S("Name")==name).ToArray();
            return res is [var one] && one.S("MapResourceName")==id && one.S("Name")==name &&
                one.P("IsStrategic").ValueKind==(strategic?JsonValueKind.True:JsonValueKind.False) && one.B("IsDiscovered")?one:default;
        }
        var mine=Own(money);var next=Own(after);
        if(new[]{mine,next,money,after}.Any(row=>row.ValueKind!=JsonValueKind.Object || !UniqueKeys(row)) ||
            mine.P("TotalAccessCountExact").D() is not decimal own || own<previous || own>int.MaxValue || own!=decimal.Truncate(own) ||
            next.P("TotalAccessCountExact").D()!=own+delta || mine.P("Receipt").I("Foreign")<previous || mine.P("Receipt").I("Foreign")>own ||
            next.P("Receipt").I("Foreign")!=mine.P("Receipt").I("Foreign")+(long)delta ||
            money.P("MoneyStockExact").D() is not decimal start || after.P("MoneyStockExact").D() is not decimal end ||
            start<totalQuote || start-end!=totalQuote || money.P("MoneyNetExact").D() is not decimal rate ||
            after.P("MoneyNetExact").D() is not decimal later || left.P("CurrentUpkeepExact").D() is not decimal prior ||
            right.P("CurrentUpkeepExact").D() is not decimal cost || money.P("TradeUpkeepExact").D() is not decimal all ||
            after.P("TradeUpkeepExact").D() is not decimal total || all<prior || total<cost || prior<0 || cost<0 ||
            first.Any(x=>x.P("PartnerLinkUpkeepExact").D()!=prior) || last.Any(x=>x.P("PartnerLinkUpkeepExact").D()!=cost))return null;
        var change=new IncreasedPurchase(new(seller,id,name,quote,start,rate,prior,all,own,mine.P("Receipt").I("Foreign"),cost,total,own+delta,later,end,strategic),previous,target);
        return strategic && !StrategicScope(w,change)?null:change;
    }

    static string IncreaseLine(IncreasedPurchase change,bool amount)
    {
        var r=change.Terms;
        string F(decimal n)=>n.ToString("0.0###########################",CultureInfo.InvariantCulture);
        string Signed(decimal n)=>(n>0?"+":"")+F(n);
        int added=change.Target-change.Previous;
        string detail=amount?$" | Added {added} @ {Number(r.Quote)} Money each. Total quote {Number(added*r.Quote)} Money. Target count includes prior licenses":"";
        return $"SUCCESS: Trade licenses with Empire #{r.Seller}: {r.Name} ({r.Type}) Bought={change.Previous}->{change.Target}"+
            $" | Received from this seller={change.Previous} -> {change.Target}"+
            $" | Own total access for {r.Name}={Number(r.Own)} -> {Number(r.OwnAfter)}{detail}. "+
            $"Treasury={F(r.Cash)} -> {F(r.CashAfter)} (all changes), MoneyNet={Signed(r.Net)} -> {Signed(r.NetAfter)}/t, "+
            $"PartnerLinkUpkeep(E{r.Seller})={F(-r.Upkeep)} -> {F(-r.LinkAfter)}/t, EmpireTotalTradeUpkeep={F(-r.All)} -> {F(-r.AllAfter)}/t.";
    }
    static bool ShowsIncrease(string body,IncreasedPurchase change)
    {
        if(body.Contains('\r') && body.Replace("\r\n","").Contains('\r'))return false;
        var lines=body.Replace("\r\n","\n").Split('\n');
        var markers=new[]{"Trade licenses with Empire","Bought=","Received from this seller","Own total access",
            "First license","Added ","Total quote ","Treasury=","MoneyNet=","PartnerLinkUpkeep(","EmpireTotalTradeUpkeep="};
        if(lines.Skip(1).Any(x=>markers.Any(k=>x.Contains(k,StringComparison.Ordinal))))return false;
        return lines[0]==IncreaseLine(change,false) || lines[0]==IncreaseLine(change,true);
    }
    void CheckIncrease(ActionWitness w,J tool=default)
    {
        var inc=ReadIncrease(w);
        if(inc is {Previous:0}){CheckFirstBatch(w,inc,tool);return;}
        CheckValue("GameEffect",w.T,w.Seat,w.Round,w.Frame,"IncreasedAccessAndTreasury","observed",inc!=null?"observed":"no",
            inc==null?"IncreaseNotBound":null);
        if(inc is {Terms.Strategic:true}){CheckStrategicReceipt(w,tool,inc);return;}
        if(inc!=null)CheckValue("FeedbackFacts",w.T,w.Seat,w.Round,w.Frame,"IncreasedAccessDelivery","exact",
            ShowsIncrease(w.Body,inc) || TradeAnnexReceipt(w,tool,inc) || BeingSettledLuxuryTradeReceipt(w,tool,inc)?"exact":"no",w.Delivery);
    }
    static TargetAssessment IncreaseTarget(ActionWitness w,SimulationWitness a,SimulationWitness b)
    {
        if(ReadIncrease(w) is not {} inc || !WitnessPair(a,b,w.T,w.Seat,w.Before.P("Meta").I("SandboxFrame"),w.Frame))
            return Unread("UnboundLicenseIncrease");
        if(inc.Previous==0)return FirstBatchTarget(w,a,b,inc);
        if(inc.Terms.Strategic)return StrategicTarget(w,a,b,inc);
        return CheckImportBalances(w,a,b,inc.Terms,inc.Previous,inc.Target);
    }
}
