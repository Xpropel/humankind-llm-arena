using System.Globalization;
using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;
internal sealed partial class Trial
{
    // One new, paid luxury access. A category, a shared access or a reduction
    // needs different accounting. Partner road and resource are distinct.
    sealed record SingleImport(int Seller,string Type,string Name,decimal Quote,decimal Cash,decimal Net,decimal Upkeep,
        decimal All,decimal Own,decimal Incoming,decimal LinkAfter,decimal AllAfter,decimal OwnAfter,decimal NetAfter,decimal CashAfter,bool Strategic=false);
    static string ImportAnnouncement(int seller,J link,J offer,int requested=1)
    {
        string[] f=["CurrentUpkeep","IncreaseResourceUpkeep","DecreaseResourceUpkeep","BuyAllLuxuriesUpkeep","BuyAllStrategicsUpkeep"];
        string[] g=["CurrentUpkeep","BaseUpkeep","UpkeepPreview","IncreaseResourceUpkeep","DecreaseResourceUpkeep",
            "BuyAllLuxuriesUpkeep","BuyAllStrategicsUpkeep"];
        List<string> fields=[seller.ToString(CultureInfo.InvariantCulture),requested.ToString(CultureInfo.InvariantCulture),"",link.S("TradeFailureFlags"),
            link.P("IsLuxuryTradeAllowed").Value(),link.P("IsStrategicTradeAllowed").Value()];
        fields.AddRange(f.Select(k=>FloatTag(link.P(k))));
        fields.AddRange(g.Select(k=>PriceTag(link.P(k+"Exact"))));
        fields.AddRange([offer.S("ResourceType"),offer.P("AvailableCount").Value(),offer.P("PurchasedCount").Value(),
            offer.P("AffordableCount").Value(),FloatTag(offer.P("MoneyCost"))+"/"+PriceTag(offer.P("MoneyCostExact")),
            offer.S("IncreaseTradeFailures"),offer.S("DecreaseTradeFailures"),offer.S("ResourceName")]);
        return Digest(string.Join("|",fields));
    }
    static SingleImport? FirstImport(ActionWitness w,int quantity=1)
    {
        J p=w.Parameters,arg=w.Args,t=w.Primary,a=w.Before.P("Meta"),b=w.After.P("Meta");
        int seller=arg.I("empireId");string id=arg.S("resource");
        if(w.Kind!="trade_resource" || w.Order!="OrderSetTradeResourceAccessCount" || !SuccessfulOrder(t) ||
            t.S("ActionId")=="" || t.S("ActionType")!=w.Kind || t.S("OrderType")!=w.Order ||
            p.ValueKind!=JsonValueKind.Object || arg.ValueKind!=JsonValueKind.Object || !UniqueKeys(p) || !UniqueKeys(arg) ||
            p.EnumerateObject().Count()!=4 || arg.EnumerateObject().Count()!=4 || arg.S("op")!="buy" ||
            quantity<1 || arg.I("count")!=quantity || p.S("count")!=quantity.ToString(CultureInfo.InvariantCulture) || seller<0 || seller==w.Seat || w.Seat<0 || w.T<=0 ||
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
            l.S("ResourceName")=="" || l.S("ResourceName")!=r.S("ResourceName") || l.I("AvailableCount")<quantity ||
            l.I("AffordableCount")<quantity || l.S("IncreaseTradeFailures")!="None" || l.P("MoneyCostExact").D() is not decimal quote ||
            quote<0 || l.P("MoneyCost").D() is not decimal projected || (float)projected!=(float)quote ||
            ImportAnnouncement(seller,left,l,quantity)!=p.S("quote"))return null;
        string name=l.S("ResourceName");
        bool SameType(J row)=>row.S("ResourceName")==name || row.S("ResourceType")==id;
        bool Exact(J row)=>row.S("ResourceName")==name && row.S("ResourceType")==id;
        if(new[]{left,right}.Any(x=>x.List("Offers").Count(SameType)!=1) ||
            new[]{l,r}.Any(o=>o.P("IsStrategic").ValueKind!=(strategic?JsonValueKind.True:JsonValueKind.False) || !False(o,"IsSharedExchange") || o.I("SharedCount")!=0 ||
                o.P("ReceivedCount").ValueKind!=JsonValueKind.Null || !HasRows(o,"FrozenAccesses") ||
                o.List("FrozenAccesses").Any() || !HasRows(o,"ValidAccesses")) ||
            l.I("PurchasedCount")!=0 || r.I("PurchasedCount")!=quantity || l.P("NativeDeliveredAccessCount").D()!=0 ||
            r.P("NativeDeliveredAccessCount").D()!=quantity || l.List("ValidAccesses").Any() ||
            r.List("ValidAccesses").ToArray() is not [var access] || access.I("Value")!=quantity || access.I("ShortSupply")!=0 ||
            access.I("LeechedResources")!=0 || l.S("ExchangeRoadStatus")!=left.S("RoadStatus") ||
            left.S("RoadStatus") is not ("None" or "Active") || right.S("RoadStatus")!="Active" || r.S("ExchangeRoadStatus")!="Active")return null;
        J u=w.Before.At("Diplomacy.TradeNetwork"),v=w.After.At("Diplomacy.TradeNetwork");
        if(new[]{u,v}.Any(h=>h.I("ViewerEmpireIndex")!=w.Seat || !HasRows(h,"ActiveTradeRoutes") ||
            h.List("ActiveTradeRoutes").Any(x=>x.I("OriginEmpireIndex")<0 || x.I("DestinationEmpireIndex")<0)))return null;
        J[] Routes(J scope)=>scope.List("ActiveTradeRoutes").Where(x=>x.I("OriginEmpireIndex")==seller &&
            x.I("DestinationEmpireIndex")==w.Seat).ToArray();
        var first=Routes(u);var last=Routes(v);
        J[] Exports(J z)=>z.List("ActiveTradeRoutes").Where(x=>x.I("OriginEmpireIndex")==w.Seat &&
            x.I("DestinationEmpireIndex")==seller).ToArray();
        var outgoing=Exports(u);var continued=Exports(v);
        if(first.Length==0 && left.S("RoadStatus")=="Active"){
            if(outgoing.Length==0 || outgoing.Length!=continued.Length ||
                a.P("CapturedAtUtc") is not {ValueKind:JsonValueKind.String} stamp ||
                b.P("CapturedAtUtc") is not {ValueKind:JsonValueKind.String} finish ||
                !stamp.TryGetDateTimeOffset(out var clock) || !finish.TryGetDateTimeOffset(out var endClock) || endClock<=clock ||
                a.P("WorldSeed").Known() || b.P("WorldSeed").Known())return null;
            bool GoodExport(J z)=>MemoryName(z.S("ResourceType")) && MemoryName(z.S("ResourceName")) &&
                !SameType(z) && z.S("TradeRoadStatus")=="Active" && z.I("TradedAccessCount")>0 &&
                z.P("DeliveredAccessCount").D()==z.I("TradedAccessCount") &&
                new[]{"IsSharedResource","IsPathIntercepted","IsShortSupplied","IsLeeched"}.All(k=>False(z,k));
            foreach(var side in new[]{outgoing,continued}){
                if(!side.All(GoodExport) || side.Select(z=>z.S("ResourceType")).Distinct(StringComparer.OrdinalIgnoreCase).Count()!=side.Length ||
                    side.Select(z=>z.S("ResourceName")).Distinct(StringComparer.OrdinalIgnoreCase).Count()!=side.Length)return null;
            }
            if(outgoing.Any(x=>!continued.Any(y=>y.S("ResourceType")==x.S("ResourceType") &&
                y.S("ResourceName")==x.S("ResourceName") && y.I("TradedAccessCount")==x.I("TradedAccessCount"))))return null;
        }
        if(first.Any(SameType) || last.Where(SameType).ToArray() is not [var path] || !Exact(path) ||
            first.Length+1!=last.Length || (first.Length+outgoing.Length>0)!=(left.S("RoadStatus")=="Active") ||
            first.Concat(last).Any(x=>x.S("TradeRoadStatus")!="Active" || x.S("ResourceName")=="" || x.S("ResourceType")=="") ||
            first.Any(x=>last.Count(y=>x.S("ResourceName")==y.S("ResourceName") && x.S("ResourceType")==y.S("ResourceType"))!=1) ||
            path.I("TradedAccessCount")!=quantity || path.P("DeliveredAccessCount").D()!=quantity || path.P("SetupCostExact").D()!=quote ||
            new[]{"IsSharedResource","IsPathIntercepted","IsShortSupplied","IsLeeched"}.Any(k=>!False(path,k)))return null;
        J money=w.Before.P("Economy"),after=w.After.P("Economy");
        J Own(J inView){
            var res=inView.List("Resources").Where(x=>x.S("MapResourceName")==id || x.S("Name")==name).ToArray();
            return res is [var one] && one.S("MapResourceName")==id && one.S("Name")==name &&
                one.P("IsStrategic").ValueKind==(strategic?JsonValueKind.True:JsonValueKind.False) && one.B("IsDiscovered")?one:default;
        }
        var mine=Own(money);var next=Own(after);
        if(mine.P("TotalAccessCountExact").D() is not decimal own || own<0 ||
            next.P("TotalAccessCountExact").D()!=own+quantity || mine.P("Receipt").I("Foreign")<0 ||
            next.P("Receipt").I("Foreign")!=(long)mine.P("Receipt").I("Foreign")+quantity ||
            money.P("MoneyStockExact").D() is not decimal start || after.P("MoneyStockExact").D() is not decimal end ||
            quantity>1 && (quote>int.MaxValue || !FirstBatchScope(w,quantity,quote,own,start,end,l,r)) ||
            start<quote*quantity || start-end!=quote*quantity || money.P("MoneyNetExact").D() is not decimal rate ||
            after.P("MoneyNetExact").D() is not decimal later || left.P("CurrentUpkeepExact").D() is not decimal prior ||
            right.P("CurrentUpkeepExact").D() is not decimal cost || money.P("TradeUpkeepExact").D() is not decimal all ||
            after.P("TradeUpkeepExact").D() is not decimal total || all<prior || total<cost || prior<0 || cost<0 ||
            first.Any(x=>x.P("PartnerLinkUpkeepExact").D()!=prior) || last.Any(x=>x.P("PartnerLinkUpkeepExact").D()!=cost))return null;
        var terms=new SingleImport(seller,id,name,quote,start,rate,prior,all,own,mine.P("Receipt").I("Foreign"),cost,total,own+quantity,later,end,strategic);
        if(strategic && quantity>1 && !InitialStrategicRows(w,terms,quantity))return null;
        return strategic && !StrategicScope(w,new(terms,0,quantity),quantity>1)?null:terms;
    }
    static string ImportFeedback(SingleImport r,bool complete)
    {
        string F(decimal n)=>n.ToString("0.0###########################",CultureInfo.InvariantCulture);
        string Signed(decimal n)=>(n>0?"+":"")+F(n);
        string prior=complete?"0":"unknown";
        string detail=complete?" | First license quote "+Number(r.Quote)+" Money. Partner upkeep is shared across this link":"";
        return $"SUCCESS: Trade licenses with Empire #{r.Seller}: {r.Name} ({r.Type}) Bought=0->1 | Received from this seller={prior} -> 1"+
            $" | Own total access for {r.Name}={Number(r.Own)} -> {Number(r.OwnAfter)}{detail}. "+
            $"Treasury={F(r.Cash)} -> {F(r.CashAfter)} (all changes), MoneyNet={Signed(r.Net)} -> {Signed(r.NetAfter)}/t, "+
            $"PartnerLinkUpkeep(E{r.Seller})={F(-r.Upkeep)} -> {F(-r.LinkAfter)}/t, EmpireTotalTradeUpkeep={F(-r.All)} -> {F(-r.AllAfter)}/t.";
    }
    static bool? ShowsImport(string text,SingleImport row)
    {
        var body=text.Split(" MoneyBreakdownShifts=[",StringSplitOptions.None);
        if(body.Length>2 || (body.Length==2 && new[]{"Bought=","Received from this seller","Own total access","First license",
            "Treasury=","MoneyNet=","PartnerLinkUpkeep","EmpireTotalTradeUpkeep"}.Any(x=>body[1].Contains(x))))return false;
        if(body[0]==ImportFeedback(row,false))return null;
        return body[0]==ImportFeedback(row,true);
    }
    void CheckImport(ActionWitness w,J tool=default)
    {
        var row=FirstImport(w);
        CheckValue("GameEffect",w.T,w.Seat,w.Round,w.Frame,"LicenseRouteLedgerAndFunds","observed",row!=null?"observed":"no",
            row==null?"UnboundFirstImport":null);
        if(row==null)return;
        if(row.Strategic){CheckStrategicReceipt(w,tool,new(row,0,1));return;}
        var shown=ShowsImport(w.Body,row);
        CheckValue("FeedbackFacts",w.T,w.Seat,w.Round,w.Frame,"BuyerPartnerAndAmounts","exact",shown==true?"exact":"no",
            w.Delivery??(shown==null?"PriorDeliveryUnknown":null));
    }
    static TargetAssessment ImportTarget(ActionWitness w,SimulationWitness a,SimulationWitness b)
    {
        if(FirstImport(w) is not {} r || !WitnessPair(a,b,w.T,w.Seat,w.Before.P("Meta").I("SandboxFrame"),w.Frame))
            return Unread("UnboundFirstImport");
        if(r.Strategic)return StrategicTarget(w,a,b,new(r,0,1));
        return CheckImportBalances(w,a,b,r,0,1);
    }
    static TargetAssessment CheckImportBalances(ActionWitness w,SimulationWitness a,SimulationWitness b,SingleImport r,
        int previous,int current)
    {
        bool? Funds(SimulationWitness x,decimal cash,decimal net){
            J balance=x.Actual.P("Balances");
            var money=NativeDecimal(balance.P("Money"),x.Scale);
            var rate=NativeDecimal(balance.P("EconomyRate"),x.Scale);
            if(money==null || rate==null)return null;
            return money==cash && rate==net;
        }
        var pre=Funds(a,r.Cash,r.Net);var post=Funds(b,r.CashAfter,r.NetAfter);
        if(pre==false || post==false)return Observed(false,"TradeBalanceOrIncome");
        if(pre==null || post==null)return Unread("NoTradeBalances");
        if(new[]{a,b}.Any(s=>s.Actual.I("BuyerReadback")!=1))
            return new("ContextOnly","CashAndNetWithoutIndependentLicenses");
        bool? Import(SimulationWitness sample,bool final){
            var ledgers=sample.Actual.List("BuyerLedger").Where(x=>x.I("Seller")==r.Seller).ToArray();
            if(ledgers is not [var link] || link.I("Buyer")!=w.Seat ||
                link.List("Items").Where(v=>v.S("Code")==r.Type || v.S("Name")==r.Name).ToArray() is not [var entry] ||
                entry.S("Code")!=r.Type || entry.S("Name")!=r.Name ||
                NativeDecimal(entry.P("Licensed"),sample.Scale) is not decimal licensed ||
                NativeDecimal(entry.P("Delivered"),sample.Scale) is not decimal count ||
                NativeDecimal(entry.P("Own"),sample.Scale) is not decimal total)return null;
            return licensed==(final?current:previous) && count==(final?current:previous) && total==(final?r.OwnAfter:r.Own);
        }
        var first=Import(a,false);var last=Import(b,true);
        if(first==false || last==false)return Observed(false,"TradeBuyerOrDeliveredAmount");
        if(first==null || last==null)return Unread("MissingBuyerResource");
        return Observed(true,previous>0?"IncreasedLicensesDeliveryAndCash":"BuyerLicensedDeliveredAndCash");
    }
}
