using System.Globalization;
using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    // A cleared paid license is not an unobserved or missing item. Require the
    // recorded action, both live offers, actual seller delivery and buyer totals.
    // Shared, suspended, mixed-source and partly delivered access remain unknown.
    static IncreasedPurchase? ClearedImport(ActionWitness w)
    {
        var arg=w.Args;var ticket=w.Primary;var p=w.Parameters;var stamp=ticket.P("ObservedLicenseChange");
        int seller=arg.I("empireId"),buyer=w.Seat,previous=stamp.I("PreviousPurchasedCount");
        string code=arg.S("resource"),name=stamp.S("ResourceName");
        var pre=w.Before.P("Meta");var post=w.After.P("Meta");
        if(w.T<=0 || buyer<0 || seller<0 || seller==buyer || previous<=0 ||
            w.Kind!="trade_resource" || w.Order!="OrderSetTradeResourceAccessCount" ||
            !WholeObject(arg,4) || !WholeObject(p,4) || !UniqueKeys(ticket) || !WholeObject(stamp,11) ||
            arg.S("op")!="reduce" || arg.I("count")!=0 || p.S("count")!="0" ||
            string.IsNullOrWhiteSpace(code) || string.IsNullOrWhiteSpace(name) || p.S("resourceType")!=code ||
            p.S("otherEmpireIndex")!=seller.ToString(CultureInfo.InvariantCulture) ||
            !SuccessfulOrder(ticket) || ticket.I("OutcomeKind")!=1 || ticket.S("OrderType")!=w.Order ||
            ticket.S("ActionType")!=w.Kind || string.IsNullOrWhiteSpace(ticket.S("ActionId")) ||
            new[]{"ObservedEndRound","ObservedEndDeployment","ObservedTargetDeath","ObservedTargetImpact",
                "ObservedBattleMove","ObservedWallBreach","ObservedPingAcknowledgement","ObservedAirReport",
                "ObservedBuyout","ObservedDisband","EngagementReceipt"}.Any(k=>ticket.P(k).Known()) ||
            stamp.S("ActionId")!=ticket.S("ActionId") || stamp.S("GameId")!=pre.S("GameId") ||
            stamp.S("LoadId")!=pre.S("LoadId") || stamp.I("ViewerEmpireIndex")!=buyer ||
            stamp.I("Turn")!=w.T || stamp.I("OtherEmpireIndex")!=seller || stamp.S("ResourceType")!=code ||
            stamp.I("PurchasedCount")!=0 || stamp.S("ReviewedQuote")!=p.S("quote") ||
            pre.I("SandboxFrame")<0 || post.I("SandboxFrame")!=w.Frame || w.Frame<=pre.I("SandboxFrame") ||
            pre.I("SeatObservationSequence")<1 || post.I("SeatObservationSequence")<=pre.I("SeatObservationSequence") ||
            Stamp(pre,"CapturedAtUtc") is not {} at || at==default || !(Stamp(post,"CapturedAtUtc")>at) ||
            new[]{"GameId","LoadId"}.Any(k=>string.IsNullOrWhiteSpace(pre.S(k)) || pre.S(k)!=post.S(k)) ||
            pre.I("WorldWidth")<1 || pre.I("WorldHeight")<1 || !PositiveId(pre.P("EmpireGuid").Value()) ||
            !IsReadyFlag(pre,"WorldWrap") || pre.I("NumberOfMajorEmpires")<=Math.Max(buyer,seller) ||
            new[]{"EmpireGuid","NumberOfMajorEmpires","WorldWidth","WorldHeight","WorldWrap"}
                .Any(k=>!SameData(pre.P(k),post.P(k))))return null;
        int scale=w.Before.At("Economy.FixedPointScale").D() is decimal s && s>0 && s<=int.MaxValue && (int)s==s?(int)s:0;
        bool Flag(J source,string key,bool state)=>source.P(key).ValueKind==(state?JsonValueKind.True:JsonValueKind.False);
        bool Alias(string a,string b)=>StringComparer.OrdinalIgnoreCase.Equals(a,code) || StringComparer.OrdinalIgnoreCase.Equals(b,name);
        bool Exact(J z)=>z.S("ResourceType")==code && z.S("ResourceName")==name;
        bool Kind(J z)=>Alias(z.S("ResourceType"),z.S("ResourceName"));
        static bool Amount(J v,string key,decimal expected)=>v.P(key).ValueKind==JsonValueKind.Number &&
            v.P(key).TryGetSingle(out float shown) && float.IsFinite(shown) && shown==(float)expected;
        (decimal Money,decimal Rate,decimal Link,decimal Total,decimal Own,decimal Cost,bool Strategic,string[] Others)? Side(J v,bool cleared)
        {
            int n=cleared?0:previous;
            var m=v.P("Meta");var e=v.P("Economy");var peer=Peer(v,buyer,seller);
            var link=peer.P("ExternalTrade");var net=v.At("Diplomacy.TradeNetwork");
            if(!UniqueKeys(v) || !UniqueKeys(m) || !UniqueKeys(e) || !UniqueKeys(peer) || !UniqueKeys(link) ||
                !UniqueKeys(net) || !HasRows(v,"UnavailableSections") || v.List("UnavailableSections").Any() ||
                m.S("BridgeVersion")!="0.6.20" || m.I("EmpireIndex")!=buyer || m.I("Turn")!=w.T ||
                m.P("WorldSeed").ValueKind!=JsonValueKind.Null || !m.B("IsAlive") ||
                !peer.B("IsFullyKnown") || !peer.B("OtherIsAlive") || peer.S("DiplomaticState")=="PartialyKnown" ||
                peer.At("Conflict.EffectiveState").Value()=="PartialyKnown" || peer.At("Conflict.ExternalSubState").Value()=="PartialyKnown" ||
                peer.P("ViewerAccess").I("ViewerEmpireIndex")!=buyer || peer.P("ViewerAccess").I("PartnerEmpireIndex")!=seller ||
                !HasRows(link,"Offers") || link.S("TradeFailureFlags")!="None" || !Flag(link,"HasSharedResourcesDescriptor",false) ||
                link.List("Offers").Where(Kind).Take(2).ToArray() is not [var offer] || !Exact(offer) ||
                !UniqueKeys(offer) || !IsReadyFlag(offer,"IsStrategic") || !Flag(offer,"IsSharedExchange",false) ||
                offer.I("SharedCount")!=0 || offer.P("ReceivedCount").ValueKind!=JsonValueKind.Null ||
                offer.S("ExchangeRoadStatus")!=link.S("RoadStatus") || offer.I("PurchasedCount")!=n ||
                offer.P("NativeDeliveredAccessCount").D()!=n || !HasRows(offer,"FrozenAccesses") ||
                offer.List("FrozenAccesses").Any() || !HasRows(offer,"ValidAccesses") ||
                offer.P("MoneyCostExact").D() is not decimal price || price<0 || !Amount(offer,"MoneyCost",price) ||
                !cleared && (offer.S("DecreaseTradeFailures")!="None" || ImportAnnouncement(seller,link,offer,0)!=p.S("quote")) ||
                !HasRows(net,"ActiveTradeRoutes") || net.I("ViewerEmpireIndex")!=buyer)return null;
            bool strategic=offer.B("IsStrategic");
            if(strategic?!StrategicLink(link) || !link.B("StrategicCatalogVisible"):
                !link.B("IsLuxuryTradeAllowed") || !link.B("LuxuryCatalogVisible"))return null;
            var access=offer.List("ValidAccesses").ToArray();
            if(cleared?access.Length!=0:access is not [var line] || !UniqueKeys(line) ||
                line.I("Value")!=n || line.I("ShortSupply")!=0 || line.I("LeechedResources")!=0)return null;
            if(!HasRows(e,"Resources") || e.List("Resources").Where(z=>Alias(z.S("MapResourceName"),z.S("Name")))
                .Take(2).ToArray() is not [var item] || !UniqueKeys(item) || item.S("MapResourceName")!=code || item.S("Name")!=name ||
                !Flag(item,"IsStrategic",strategic) || !item.B("HasAppeared") || !item.B("IsDiscovered") ||
                !item.B("IsResourceUnlocked") || !Flag(item,"HaveGodAccess",false) ||
                item.P("Receipt").I("Foreign")!=n || !UniqueKeys(item.P("Receipt")) ||
                item.P("TotalAccessCountExact").D() is not decimal resources || resources<n ||
                resources>int.MaxValue || resources!=decimal.Truncate(resources) || !Amount(item,"TotalAccessCount",resources) ||
                e.I("FixedPointScale")!=scale || scale<1 || e.P("MoneyStockExact").D() is not decimal cash ||
                NativeDecimal(e.P("MoneyStockRaw"),scale)!=cash || !Amount(e,"MoneyStock",cash) ||
                e.P("MoneyNetExact").D() is not decimal netMoney || !Amount(e,"MoneyNet",netMoney) ||
                link.P("CurrentUpkeepExact").D() is not decimal paid || !Amount(link,"CurrentUpkeep",paid) || paid<0 ||
                e.P("TradeUpkeepExact").D() is not decimal all || !Amount(e,"TradeUpkeep",all) || all<paid)return null;
            var routes=net.List("ActiveTradeRoutes").ToArray();
            if(routes.Any(z=>z.ValueKind!=JsonValueKind.Object || !UniqueKeys(z) ||
                z.I("OriginEmpireIndex")<0 || z.I("DestinationEmpireIndex")<0))return null;
            var incoming=routes.Where(z=>z.I("DestinationEmpireIndex")==buyer).ToArray();
            bool Competing(J entry)=>entry.P("ExternalTrade").List("Offers").Any(o=>Kind(o) &&
                (o.I("PurchasedCount")!=0 || o.I("SharedCount")!=0 ||
                 o.P("ReceivedCount").D() is not (null or 0m) || o.P("NativeDeliveredAccessCount").D() is not (null or 0m) ||
                 o.List("ValidAccesses").Any() || o.List("FrozenAccesses").Any()));
            if(incoming.Any(z=>z.I("OriginEmpireIndex")==buyer ||
                 string.IsNullOrWhiteSpace(z.S("ResourceType")) || string.IsNullOrWhiteSpace(z.S("ResourceName")) ||
                 z.S("ResourceType")!=z.S("ResourceType").Trim() || z.S("ResourceName")!=z.S("ResourceName").Trim() ||
                 Kind(z) && z.I("OriginEmpireIndex")!=seller) ||
               v.P("Diplomacy").List("MajorRelations").Any(p=>p.I("OtherEmpireIndex")!=seller && Competing(p)) ||
               v.P("Diplomacy").List("KnownMinorFactions").Any(Competing))return null;
            var lines=incoming.Where(z=>z.I("OriginEmpireIndex")==seller).ToArray();
            if(link.S("RoadStatus")!=(lines.Length>0?"Active":"None") ||
                lines.Select(z=>z.S("ResourceType")).Distinct(StringComparer.OrdinalIgnoreCase).Count()!=lines.Length ||
                lines.Select(z=>z.S("ResourceName")).Distinct(StringComparer.OrdinalIgnoreCase).Count()!=lines.Length ||
                lines.Any(z=>string.IsNullOrWhiteSpace(z.S("ResourceType")) || string.IsNullOrWhiteSpace(z.S("ResourceName")) ||
                    z.I("TradedAccessCount")<=0 || z.P("DeliveredAccessCount").D()!=z.I("TradedAccessCount") ||
                    z.S("TradeRoadStatus")!="Active" || z.P("PartnerLinkUpkeepExact").D()!=paid ||
                    new[]{"IsSharedResource","IsShortSupplied","IsPathIntercepted","IsLeeched"}.Any(k=>!Flag(z,k,false))))return null;
            var selected=lines.Where(Kind).ToArray();
            if(cleared?selected.Length!=0:selected is not [var row] || !Exact(row) || row.I("TradedAccessCount")!=n)return null;
            if(link.List("Offers").Any(o=>(o.I("PurchasedCount")>0 || o.P("NativeDeliveredAccessCount").D()>0) &&
                !lines.Any(r=>o.S("ResourceType")==r.S("ResourceType") && o.S("ResourceName")==r.S("ResourceName"))))return null;
            // A remaining route must also be present in the buyer's visible offers.
            foreach(var other in lines.Where(z=>!Kind(z))){
                int qty=other.I("TradedAccessCount");
                string type=other.S("ResourceType"),label=other.S("ResourceName");
                if(qty==int.MaxValue || link.List("Offers").Where(q=>
                   StringComparer.OrdinalIgnoreCase.Equals(q.S("ResourceType"),type) ||
                   StringComparer.OrdinalIgnoreCase.Equals(q.S("ResourceName"),label)).Take(2).ToArray() is not [var extra] ||
                   extra.S("ResourceType")!=type || extra.S("ResourceName")!=label ||
                   extra.I("PurchasedCount")!=qty || extra.P("NativeDeliveredAccessCount").D()!=qty ||
                   extra.I("SharedCount")!=0 || !Flag(extra,"IsSharedExchange",false) ||
                   extra.P("ReceivedCount").ValueKind!=JsonValueKind.Null || extra.S("ExchangeRoadStatus")!="Active" ||
                   !HasRows(extra,"FrozenAccesses") || extra.List("FrozenAccesses").Any() ||
                   extra.List("ValidAccesses").ToArray() is not [var src] || src.I("Value")!=qty ||
                   src.I("ShortSupply")!=0 || src.I("LeechedResources")!=0)return null;
            }
            var others=lines.Where(z=>!Kind(z)).Select(z=>Digest(Digest(z.S("ResourceType"))+Digest(z.S("ResourceName"))+
                z.I("TradedAccessCount").ToString(CultureInfo.InvariantCulture))).Order(StringComparer.Ordinal).ToArray();
            return (cash,netMoney,paid,all,resources,price,strategic,others);
        }
        if(Side(w.Before,false) is not {} a || Side(w.After,true) is not {} b ||
            a.Strategic!=b.Strategic || !a.Others.SequenceEqual(b.Others) ||
            a.Money!=b.Money || a.Own-b.Own!=previous)return null;
        return new(new(seller,code,name,a.Cost,a.Money,a.Rate,a.Link,a.Total,a.Own,previous,
            b.Link,b.Total,b.Own,b.Rate,b.Money,a.Strategic),previous,0);
    }

    static string? ClearedFeedback(ActionWitness w,J tool,IncreasedPurchase record)
    {
        var d=tool.P("Delivery");
        bool Clock(J meta,string part)=>d.I(part+"Frame")==meta.I("SandboxFrame") &&
            d.I(part+"Observation")==meta.I("SeatObservationSequence") &&
            Stamp(d,part+"CapturedAtUtc")==Stamp(meta,"CapturedAtUtc");
        if(w.Delivery!=null || !UniqueKeys(tool) || !UniqueKeys(d) || tool.S("ToolName")!="trade_buy" ||
           tool.S("ToolCallId")!=w.Primary.S("ActionId") || tool.S("ReceiptId")=="" || tool.I("OrderRows")!=1 ||
           tool.I("VerifiedActions")!=1 || !tool.B("Succeeded") || tool.P("PendingVerification").ValueKind!=JsonValueKind.False ||
           tool.I("Turn")!=w.T || tool.I("EmpireIndex")!=w.Seat || tool.I("Round")!=w.Round ||
           tool.S("ArgumentsJson").Trim()!=w.Args.GetRawText() || !Clock(w.Before.P("Meta"),"Input") ||
           !Clock(w.After.P("Meta"),"Returned") || VerifiedBody(d,w.Body)!=w.Body ||
           w.Body!="SUCCESS: "+w.Primary.S("VerificationMessage") ||
           BatchMoneyShifts(w.Before,w.After) is not {} changes)return null;
        string core=IncreaseLine(record,false)+" License reduction yields 0% refund (B12).";
        string tag="Received from this seller="+record.Previous.ToString(CultureInfo.InvariantCulture)+" -> ";
        if(w.Body==core+changes)return "Match";
        return w.Body==core.Replace(tag+"0",tag+"unknown",StringComparison.Ordinal)+changes?"SellerDeliveryNotReported":null;
    }

    void CheckClearedImport(ActionWitness w,J tool)
    {
        var record=ClearedImport(w);
        CheckValue("GameEffect",w.T,w.Seat,w.Round,w.Frame,"LicenseClearedAndBuyerTotals","observed",
            record!=null?"observed":"no",record==null?"UnboundReduction":null);
        if(record==null)return;
        string? state=ClearedFeedback(w,tool,record);
        CheckValue("FeedbackFacts",w.T,w.Seat,w.Round,w.Frame,"ClearedLicenseDelivery","exact",
            state=="Match"?"exact":"no",w.Delivery??(state=="SellerDeliveryNotReported"?state:null));
    }
    static TargetAssessment ClearedTarget(ActionWitness w,SimulationWitness a,SimulationWitness b)
    {
        if(ClearedImport(w) is not {} c || !WitnessPair(a,b,w.T,w.Seat,w.Before.P("Meta").I("SandboxFrame"),w.Frame) ||
           !ImportWitnessAt(w,a,w.Before) || !ImportWitnessAt(w,b,w.After))return Unread("UnboundTradeRelease");
        if(!(Stamp(b.Snapshot,"BeganUtc")>Stamp(w.Before.P("Meta"),"CapturedAtUtc")))
            return Unread("ReleaseSampleBeforeInput");
        var result=CheckImportBalances(w,a,b,c.Terms,c.Previous,0);
        if(result.State!="Match")return result;
        // Check only this buyer and partner. Never add a link charge once per item.
        foreach(var (s,v) in new[]{(a,w.Before),(b,w.After)}){
            int seller=c.Terms.Seller;
            var trade=Peer(v,w.Seat,seller).P("ExternalTrade");
            var book=s.Actual.List("BuyerLedger").Single(z=>z.I("Seller")==seller);
            var items=book.List("Items").ToArray();
            if(items.Count(i=>StringComparer.OrdinalIgnoreCase.Equals(i.S("Code"),c.Terms.Type) ||
                StringComparer.OrdinalIgnoreCase.Equals(i.S("Name"),c.Terms.Name))!=1)return Unread("AmbiguousReleaseItem");
            var active=v.At("Diplomacy.TradeNetwork").List("ActiveTradeRoutes")
                .Where(z=>z.I("OriginEmpireIndex")==seller && z.I("DestinationEmpireIndex")==w.Seat).ToArray();
            if(s.Actual.I("MaintenanceReadback")==1){
                bool? basis=LinkCost(book,trade,s.Scale,false),current=LinkCost(book,trade,s.Scale,true);
                if(basis==false || current==false)return Observed(false,"ReleasePartnerUpkeepConflict");
                if(!book.P("BaseMaintenance").Known() || basis==null || current==null)return Unread("ReleaseUpkeepMissing");
            }else if(active.Any(z=>z.S("ResourceType")!=c.Terms.Type))return Unread("ReleaseActiveUpkeepMissing");
            foreach(var route in active){
                string type=route.S("ResourceType"),name=route.S("ResourceName");
                if(items.Where(i=>StringComparer.OrdinalIgnoreCase.Equals(i.S("Code"),type) ||
                    StringComparer.OrdinalIgnoreCase.Equals(i.S("Name"),name)).Take(2).ToArray() is not [var match] ||
                    match.S("Code")!=type || match.S("Name")!=name ||
                    NativeDecimal(match.P("Licensed"),s.Scale) is not decimal held ||
                    NativeDecimal(match.P("Delivered"),s.Scale) is not decimal delivered)return Unread("ReleaseLinkItemMissing");
                if(held!=route.I("TradedAccessCount") || delivered!=held)return Observed(false,"ReleaseLinkItemConflict");
            }
            if(items.Any(i=>(i.P("Licensed").D()>0 || i.P("Delivered").D()>0) &&
                !active.Any(r=>i.S("Code")==r.S("ResourceType") && i.S("Name")==r.S("ResourceName"))))
                return Unread("ReleaseUnmappedImport");
        }
        return Observed(true,"ClearedLicensesDeliveryAndTreasury");
    }
}
