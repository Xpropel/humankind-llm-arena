using System.Text.Json;
using System.Globalization;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    // Only 0 -> N with N>=2 for this exporter and resource. Existing imports
    // from a different seller and prior purchases of another item are allowed.
    static bool FirstBatchScope(ActionWitness w,int amount,decimal price,decimal own,decimal cash,decimal final,J beforeOffer,J afterOffer)
    {
        var a=w.Before.P("Meta");var b=w.After.P("Meta");int seller=w.Args.I("empireId");
        var left=w.Before.P("Economy");var right=w.After.P("Economy");int scale=left.I("FixedPointScale");
        bool Stock(J e,decimal exact)=>e.I("FixedPointScale")==scale && scale>0 && exact>=0 &&
            NativeDecimal(e.P("MoneyStockRaw"),scale)==exact && e.P("MoneyStock").ValueKind==JsonValueKind.Number &&
            e.P("MoneyStock").TryGetSingle(out var projected) && float.IsFinite(projected) && projected==(float)exact;
        if(amount<2 || price<0 || price>int.MaxValue || !UniqueKeys(w.Primary) || w.Primary.I("OutcomeKind")!=1 ||
            w.Primary.P("ObservedLicenseChange").Known() || a.S("BridgeVersion")!="0.6.20" ||
            w.Seat>=a.I("NumberOfMajorEmpires") || !PositiveId(a.P("EmpireGuid").Value()) ||
            !SameData(a.P("EmpireGuid"),b.P("EmpireGuid")) || a.P("WorldSeed").Known() || b.P("WorldSeed").Known() ||
            Stamp(a,"CapturedAtUtc") is not {} wall || !(Stamp(b,"CapturedAtUtc")>wall) ||
            a.I("WorldWidth")<1 || a.I("WorldHeight")<1 || a.I("WorldWidth")!=b.I("WorldWidth") ||
            a.I("WorldHeight")!=b.I("WorldHeight") || !IsReadyFlag(a,"WorldWrap") || !SameData(a.P("WorldWrap"),b.P("WorldWrap")) ||
            !Stock(left,cash) || !Stock(right,final) || cash-final!=price*amount ||
            own!=decimal.Truncate(own) || own>int.MaxValue || afterOffer.P("MoneyCostExact").D()!=price ||
            afterOffer.P("MoneyCost").D() is not decimal shown || (float)shown!=(float)price ||
            !UniqueKeys(beforeOffer) || !UniqueKeys(afterOffer) ||
            new[]{a,b,left,right,w.Before.P("Diplomacy"),w.After.P("Diplomacy")}.Any(q=>!UniqueKeys(q)))return false;
        string code=beforeOffer.S("ResourceType"),name=beforeOffer.S("ResourceName");
        var old=left.List("Resources").Single(x=>x.S("MapResourceName")==code && x.S("Name")==name);
        if(old.P("Receipt").I("Foreign")>own)return false;
        SuspendedSource? suspended=null;
        if(OtherSuspended(w,seller,code,name)){
            suspended=ReadSuspendedSource(w,amount,code,name);
            if(suspended==null)return false;
        }
        // Compare every other incoming item for this link and the same resource
        // from other sellers. Partner-wide upkeep may move concurrently.
        (int,string,string,int,decimal?,string)[]? Others(J v){
            var all=v.At("Diplomacy.TradeNetwork").List("ActiveTradeRoutes")
                .Where(x=>x.I("DestinationEmpireIndex")==w.Seat &&
                    (x.I("OriginEmpireIndex")==seller || x.S("ResourceType")==code || x.S("ResourceName")==name))
                .Where(x=>!((x.I("OriginEmpireIndex")==seller || x.I("OriginEmpireIndex")==suspended?.Seller) &&
                    x.S("ResourceType")==code && x.S("ResourceName")==name)).ToArray();
            if(all.Any(x=>x.S("ResourceName")=="" || x.S("ResourceType")=="" || x.S("TradeRoadStatus")!="Active" ||
                x.I("OriginEmpireIndex")<0 || x.I("OriginEmpireIndex")==w.Seat || x.I("TradedAccessCount")<=0 ||
                x.P("DeliveredAccessCount").D()!=x.I("TradedAccessCount") ||
                (x.S("ResourceType")==code)!=(x.S("ResourceName")==name)) ||
                all.GroupBy(x=>(x.I("OriginEmpireIndex"),x.S("ResourceType"))).Any(g=>g.Count()!=1) ||
                all.GroupBy(x=>(x.I("OriginEmpireIndex"),x.S("ResourceName"))).Any(g=>g.Count()!=1))return null;
            return all.Select(x=>(x.I("OriginEmpireIndex"),x.S("ResourceType"),x.S("ResourceName"),
                x.I("TradedAccessCount"),x.P("DeliveredAccessCount").D(),x.S("TradeRoadStatus"))).Order().ToArray();
        }
        return Others(w.Before) is {} prior && Others(w.After) is {} later && prior.SequenceEqual(later);
    }

    static bool ImportWitnessAt(ActionWitness w,SimulationWitness z,J view){
        var q=z.Snapshot;var m=view.P("Meta");
        return q.I("DetailSchema")==3 && q.I("Turn")==w.T && q.I("Frame")==z.Frame && q.I("One")==z.Scale &&
            q.S("Game")==m.S("GameId") && q.S("Load")==m.S("LoadId") &&
            m.I("SandboxFrame")==z.Frame && m.I("WorldWidth")==z.Width && m.I("WorldHeight")==z.Height &&
            view.P("Economy").I("FixedPointScale")==z.Scale && Stamp(q,"BeganUtc") is {} begin &&
            Stamp(q,"Utc") is {} end && begin<=end && Stamp(m,"CapturedAtUtc")>=end &&
            q.List("Seats").Where(x=>x.I("Seat")==w.Seat).ToArray() is [var seat] &&
            seat.P("Simulation").ValueKind==JsonValueKind.Object && UniqueKeys(z.Actual) &&
            Digest(seat.P("Simulation").GetRawText()).Same(z.NativeSha256) && Digest(z.Actual.GetRawText()).Same(z.NativeSha256);
    }
    static TargetAssessment FirstBatchTarget(ActionWitness w,SimulationWitness a,SimulationWitness b,IncreasedPurchase data)
    {
        if(data.Previous!=0 || data.Target<2 || !WitnessPair(a,b,w.T,w.Seat,w.Before.P("Meta").I("SandboxFrame"),w.Frame) ||
            !ImportWitnessAt(w,a,w.Before) || !ImportWitnessAt(w,b,w.After))return Unread("UnboundFirstBatch");
        if(data.Terms.Strategic)return InitialStrategicTarget(w,a,b,data);
        if(OtherSuspended(w,data.Terms.Seller,data.Terms.Type,data.Terms.Name))return SuspendedImportTarget(w,a,b,data);
        var result=CheckImportBalances(w,a,b,data.Terms,0,data.Target);
        return result.State=="Match"?Observed(true,"InitialLicensesBuyerDeliveryAndStock"):result;
    }

    // Build a complete first line independently. Do not strip arbitrary suffixes
    // that might contradict the seller, units, prices or either treasury.
    static string? BatchMoneyShifts(J before,J after)
    {
        Dictionary<string,decimal>? Totals(J v){
            var map=new Dictionary<string,decimal>(StringComparer.Ordinal);
            foreach(var row in v.P("Economy").List("MoneyBreakdown")){
                string code=row.S("Label").Trim();
                if(code=="")code=string.IsNullOrWhiteSpace(row.S("DescriptorName"))?"Unknown":row.S("DescriptorName");
                if(!string.IsNullOrWhiteSpace(row.S("BaseValue")))code+="/"+row.S("BaseValue").Trim();
                if(code.Contains('\r') || code.Contains('\n') || row.P("GainExact").D() is not decimal n || Math.Abs(n)>1_000_000_000_000m)return null;
                map[code]=map.GetValueOrDefault(code)+n;
            }
            return map;
        }
        var a=Totals(before);var b=Totals(after);
        if(a==null || b==null)return null;
        if(a.Count==0 || b.Count==0)return "";
        var strings=a.Keys.Union(b.Keys,StringComparer.Ordinal)
            .Select(key=>(key,first:a.GetValueOrDefault(key),last:b.GetValueOrDefault(key))).Where(x=>x.first!=x.last)
            .OrderByDescending(x=>Math.Abs(x.last-x.first)).ThenBy(x=>x.key,StringComparer.Ordinal).Take(4)
            .Select(x=>FormattableString.Invariant($"{x.key} {x.first:G29}->{x.last:G29} ({x.last-x.first:+0.############################;-0.############################;0})")).ToArray();
        return strings.Length==0?"":" MoneyBreakdownShifts=["+string.Join("; ",strings)+"] (other component changes are concurrent empire shifts, not guaranteed order savings).";
    }
    static string? BatchReceipt(ActionWitness w,J tool,IncreasedPurchase inc)
    {
        var d=tool.P("Delivery");var r=inc.Terms;int n=inc.Target;
        bool Clock(J meta,string k)=>meta.I("SandboxFrame")==d.I(k+"Frame") && d.I(k+"Observation")==meta.I("SeatObservationSequence") &&
            Stamp(meta,"CapturedAtUtc")==Stamp(d,k+"CapturedAtUtc");
        if(inc.Previous!=0 || n<2 || w.Delivery!=null || tool.S("ToolName")!="trade_buy" ||
            tool.S("ToolCallId")!=w.Primary.S("ActionId") || tool.S("ReceiptId")=="" || !tool.B("Succeeded") ||
            tool.I("OrderRows")!=1 || tool.I("VerifiedActions")!=1 || tool.P("PendingVerification").ValueKind!=JsonValueKind.False ||
            tool.I("Turn")!=w.T || tool.I("EmpireIndex")!=w.Seat || tool.I("Round")!=w.Round ||
            tool.S("ArgumentsJson").Trim()!=w.Args.GetRawText() || !UniqueKeys(tool) ||
            !Clock(w.Before.P("Meta"),"Input") || !Clock(w.After.P("Meta"),"Returned") ||
            VerifiedBody(d,w.Body)!=w.Body || BatchMoneyShifts(w.Before,w.After) is not {} shift)return null;
        string baseLine=IncreaseLine(inc,false);
        string earlier=baseLine.Replace("Received from this seller=0 -> ","Received from this seller=unknown -> ",StringComparison.Ordinal);
        decimal decrease=r.Cash-r.CashAfter;
        string extra=FormattableString.Invariant($" | First purchase from this seller {n} @ {r.Quote:G29} Money each. Total quote {n*r.Quote:G29} Money. Treasury decrease {decrease:G29} Money (all changes)");
        string complete=baseLine.Replace(". Treasury=",extra+". Treasury=",StringComparison.Ordinal);
        if(!r.Strategic && OtherSuspended(w,r.Seller,r.Type,r.Name))
            return SuspendedReceipt(w,tool,inc,complete+shift)?"Match":null;
        if(r.Strategic){
            bool old=w.Body.StartsWith(earlier+shift,StringComparison.Ordinal);
            if("SUCCESS: "+w.Primary.S("VerificationMessage")!=(old?earlier:complete)+shift ||
               tool.S("ErrorCode")!="" || tool.P("SubPhaseIndex").Known() && tool.I("SubPhaseIndex")!=w.Phase ||
               StrategicLines(w,inc,true,old?earlier:complete)!=w.Body.Replace("\r\n","\n") &&
                (old || !FullStrategicReport(w,tool,inc,complete) && !TradeAnnexReceipt(w,tool,inc,complete) &&
                    !MultiOutpostStrategicBatchReceipt(w,tool,inc,complete)))return null;
            return old?"PriorDeliveryUnknown":"Match";
        }
        var lines=w.Body.Replace("\r\n","\n").Split('\n');
        if(lines.Any(x=>x.Contains('\r')) || lines.Length<2 || lines[1]!="- **Updated this turn** Money="+Number(r.CashAfter))return null;
        string[] markers={"SUCCESS:","ERROR","Trade licenses","Bought=","Received from this seller","Own total access","First purchase",
            "Added ","Total quote ","Treasury","MoneyNet=","PartnerLinkUpkeep(","EmpireTotalTradeUpkeep=","Money="};
        string[] tags={"- Buyout estimates F"+w.Frame+", each from "+Number(r.CashAfter)+" Money | ",
            "  - *Affected City Shifts vs previous observation `[L2.4]`*: ",
            "  - *Empire Macro Shift vs previous observation `[L2.3]`*: "};
        int last=-1;
        foreach(var l in lines.Skip(2)){
            int k=Array.FindIndex(tags,t=>l.StartsWith(t,StringComparison.Ordinal));
            if(k<=last || markers.Any(v=>l.Contains(v,StringComparison.Ordinal)))return null;
            last=k;
        }
        if(lines[0]==earlier+shift)return "PriorDeliveryUnknown";
        return lines[0]==complete+shift?"Match":null;
    }
    void CheckFirstBatch(ActionWitness w,IncreasedPurchase inc,J tool)
    {
        CheckValue("GameEffect",w.T,w.Seat,w.Round,w.Frame,"InitialLicenseBatchAndStock","observed","observed");
        string? result=BatchReceipt(w,tool,inc);
        CheckValue("FeedbackFacts",w.T,w.Seat,w.Round,w.Frame,"InitialLicenseBatchAndAmounts","exact",result=="Match"?"exact":"different",
            w.Delivery??(result=="PriorDeliveryUnknown"?result:null));
    }

    // First paid batch of a strategic item on an existing import link.
    // The caller also requires FirstBatchScope and StrategicScope.
    static bool InitialStrategicRows(ActionWitness w,SingleImport r,int n)
    {
        bool Is(J o,string type,string name)=>StringComparer.OrdinalIgnoreCase.Equals(o.S("ResourceType"),type) ||
            StringComparer.OrdinalIgnoreCase.Equals(o.S("ResourceName"),name);
        bool OtherSource(J p)=>p.P("ExternalTrade").List("Offers").Any(o=>Is(o,r.Type,r.Name) &&
            (o.I("PurchasedCount")!=0 || o.I("SharedCount")!=0 || o.P("ReceivedCount").D() is not (null or 0m) ||
             o.P("NativeDeliveredAccessCount").D() is not (null or 0m) || o.List("ValidAccesses").Any() || o.List("FrozenAccesses").Any()));
        var heldSource=r.Incoming==0?null:ExistingStrategicSupply(w,r,n);
        if(n<2 || r.Incoming!=0 && heldSource==null || !UniqueKeys(w.Before) || !UniqueKeys(w.After) ||
           string.IsNullOrWhiteSpace(w.Primary.S("ActionId")) ||
           new[]{"ObservedEndRound","ObservedEndDeployment","ObservedTargetDeath","ObservedTargetImpact","ObservedBattleMove",
               "ObservedWallBreach","ObservedPingAcknowledgement","ObservedAirReport","ObservedBuyout","ObservedDisband","EngagementReceipt"}
               .Any(k=>w.Primary.P(k).Known()))return false;
        foreach(var v in new[]{w.Before,w.After}){
            var dip=v.P("Diplomacy");var ext=Peer(v,w.Seat,r.Seller).P("ExternalTrade");
            var rows=dip.P("TradeNetwork").List("ActiveTradeRoutes").ToArray();
            if(ext.S("RoadStatus")!="Active" || !Price39(v.P("Economy"),"ResearchNet",out _) || dip.List("KnownMinorFactions").Any(OtherSource) ||
               dip.List("MajorRelations").Any(q=>q.I("OtherEmpireIndex")!=r.Seller && q.I("OtherEmpireIndex")!=heldSource?.Seller && OtherSource(q)) ||
               rows.Any(z=>Is(z,r.Type,r.Name) && (z.I("DestinationEmpireIndex")==w.Seat && z.I("OriginEmpireIndex")!=r.Seller && z.I("OriginEmpireIndex")!=heldSource?.Seller ||
                   z.I("OriginEmpireIndex")==w.Seat && z.I("DestinationEmpireIndex")==r.Seller)))return false;
            var incoming=rows.Where(z=>z.I("DestinationEmpireIndex")==w.Seat && z.I("OriginEmpireIndex")==r.Seller).ToArray();
            if(!incoming.Any(x=>!Is(x,r.Type,r.Name)) || ext.List("Offers").Any(o=>(o.I("PurchasedCount")>0 ||
               o.P("NativeDeliveredAccessCount").D()>0) && !incoming.Any(z=>z.S("ResourceType")==o.S("ResourceType") &&
                   z.S("ResourceName")==o.S("ResourceName"))))return false;
            foreach(var route in incoming.Where(x=>!Is(x,r.Type,r.Name))){
                string code=route.S("ResourceType"),name=route.S("ResourceName");int amount=route.I("TradedAccessCount");
                if(ext.List("Offers").Where(o=>Is(o,code,name)).Take(2).ToArray() is not [var held] ||
                   held.S("ResourceType")!=code || held.S("ResourceName")!=name || held.S("ExchangeRoadStatus")!="Active" ||
                   held.I("PurchasedCount")!=amount || held.P("NativeDeliveredAccessCount").D()!=amount ||
                   held.P("IsSharedExchange").ValueKind!=JsonValueKind.False || held.I("SharedCount")!=0 ||
                   held.P("ReceivedCount").ValueKind!=JsonValueKind.Null || !HasRows(held,"FrozenAccesses") || held.List("FrozenAccesses").Any() ||
                   held.List("ValidAccesses").ToArray() is not [var source] || source.I("Value")!=amount ||
                   source.I("ShortSupply")!=0 || source.I("LeechedResources")!=0)return false;
            }
        }
        return true;
    }

    static TargetAssessment InitialStrategicTarget(ActionWitness w,SimulationWitness a,SimulationWitness b,IncreasedPurchase data)
    {
        var proof=StrategicTarget(w,a,b,data);
        if(proof.State!="Match")return proof;
        var r=data.Terms;
        foreach(var (z,v) in new[]{(a,w.Before),(b,w.After)}){
            var rows=v.At("Diplomacy.TradeNetwork").List("ActiveTradeRoutes")
                .Where(q=>q.I("OriginEmpireIndex")==r.Seller && q.I("DestinationEmpireIndex")==w.Seat).ToArray();
            var items=z.Actual.List("BuyerLedger").Single(q=>q.I("Seller")==r.Seller).List("Items").ToArray();
            bool Same(J o,string code,string name)=>StringComparer.OrdinalIgnoreCase.Equals(o.S("Code"),code) ||
                StringComparer.OrdinalIgnoreCase.Equals(o.S("Name"),name);
            if(items.Count(o=>Same(o,r.Type,r.Name))!=1 || items.Any(o=>(o.P("Licensed").D()>0 || o.P("Delivered").D()>0) &&
                !rows.Any(q=>q.S("ResourceType")==o.S("Code") && q.S("ResourceName")==o.S("Name"))))
                return Unread("UnmappedStrategicBatchItem");
            foreach(var row in rows){
                string code=row.S("ResourceType"),name=row.S("ResourceName");
                if(items.Where(o=>Same(o,code,name)).Take(2).ToArray() is not [var item] ||
                   item.S("Code")!=code || item.S("Name")!=name || NativeDecimal(item.P("Licensed"),z.Scale) is not decimal held ||
                   NativeDecimal(item.P("Delivered"),z.Scale) is not decimal delivered)return Unread("MissingStrategicBatchItem");
                if(held!=row.I("TradedAccessCount") || held!=delivered)return Observed(false,"StrategicBatchItemConflict");
            }
            if(z.Actual.I("EconomicReadback")!=1 || NativeDecimal(z.Actual.At("Balances.ResearchRate"),z.Scale) is not decimal science ||
               v.At("Economy.ResearchNetExact").D() is not decimal rate)return Unread("MissingStrategicBatchRate");
            if(science!=rate)return Observed(false,"StrategicBatchRateConflict");
        }
        if(r.Incoming!=0)return ExistingStrategicTarget(w,a,b,data);
        return Observed(true,"InitialStrategicBatchDeliveryAndStock");
    }
}
