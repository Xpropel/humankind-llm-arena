using System.Globalization;
using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    // A single visible offer is sufficient for a single resource order. Buy-all
    // requires the whole catalog and must never enter this branch.
    static bool StrategicLink(J x)=>x.B("IsStrategicTradeAllowed") && IsReadyFlag(x,"IsLuxuryTradeAllowed") &&
        IsReadyFlag(x,"StrategicCatalogVisible") && IsReadyFlag(x,"LuxuryCatalogVisible") &&
        (x.B("StrategicCatalogVisible") || !x.P("BuyAllStrategicsUpkeep").Known() && !x.P("BuyAllStrategicsUpkeepExact").Known()) &&
        (x.B("LuxuryCatalogVisible") || !x.P("BuyAllLuxuriesUpkeep").Known() && !x.P("BuyAllLuxuriesUpkeepExact").Known());

    static bool StrategicScope(ActionWitness w,IncreasedPurchase inc,bool initialBatch=false)
    {
        var a=w.Before.P("Meta");var b=w.After.P("Meta");var r=inc.Terms;
        int added=inc.Target-inc.Previous,scale=w.Before.P("Economy").I("FixedPointScale");
        if(!r.Strategic || inc.Previous<0 || added<=0 || (inc.Previous==0 && inc.Target>1)!=initialBatch ||
           !MemoryName(r.Type) || !MemoryName(r.Name) ||
            r.Quote is <=0 or >int.MaxValue || r.CashAfter<0 || r.Cash-r.CashAfter!=r.Quote*added || scale<=0 ||
            !UniqueKeys(w.Primary) || w.Primary.I("OutcomeKind")!=1 || w.Primary.P("ObservedLicenseChange").Known() ||
            a.S("BridgeVersion")!="0.6.20" || !PositiveId(a.P("EmpireGuid").Value()) || !SameData(a.P("EmpireGuid"),b.P("EmpireGuid")) ||
            a.I("WorldWidth")<=0 || a.I("WorldHeight")<=0 || !IsReadyFlag(a,"WorldWrap") ||
            new[]{"WorldWidth","WorldHeight","WorldWrap"}.Any(k=>!SameData(a.P(k),b.P(k))) ||
            Stamp(a,"CapturedAtUtc") is not {} wall || !(Stamp(b,"CapturedAtUtc")>wall))return false;
        bool Float(J j,string key,decimal n)=>j.P(key).ValueKind==JsonValueKind.Number && j.P(key).TryGetSingle(out var f) &&
            float.IsFinite(f) && f==(float)n;
        bool Same(J j,string key,string name)=>j.S(key).Equals(r.Type,StringComparison.OrdinalIgnoreCase) ||
            j.S(name).Equals(r.Name,StringComparison.OrdinalIgnoreCase);
        bool CheckSide(J v,int count,decimal cash,decimal own,decimal net,decimal upkeep){
            var m=v.P("Meta");var e=v.P("Economy");var dip=v.P("Diplomacy");var peer=Peer(v,w.Seat,r.Seller);var link=peer.P("ExternalTrade");
            if(!UniqueKeys(m) || !UniqueKeys(e) || !UniqueKeys(dip) || m.P("WorldSeed").Known() ||
                m.I("SeatObservationSequence")<=0 || e.I("FixedPointScale")!=scale ||
                m.List("KnownFameStandings").Count(x=>x.I("EmpireIndex")==r.Seller)!=1 ||
                peer.S("DiplomaticState")=="PartialyKnown" || peer.P("Conflict").S("EffectiveState")=="PartialyKnown" ||
                peer.P("Conflict").S("ExternalSubState")=="PartialyKnown" ||
                NativeDecimal(e.P("MoneyStockRaw"),scale)!=cash || !Float(e,"MoneyStock",cash) ||
                !Float(e,"MoneyNet",net) || !Float(e,"TradeUpkeep",upkeep) || own<0 || own>int.MaxValue || decimal.Truncate(own)!=own ||
                link.List("Offers").Where(o=>Same(o,"ResourceType","ResourceName")).ToArray() is not [var offer] ||
                offer.P("MoneyCostExact").D()!=r.Quote || !Float(offer,"MoneyCost",r.Quote) || offer.I("AvailableCount")<inc.Target ||
                e.List("Resources").Where(o=>Same(o,"MapResourceName","Name")).ToArray() is not [var item] ||
                !item.B("HasAppeared") || !item.B("IsResourceUnlocked") || item.P("HaveGodAccess").ValueKind!=JsonValueKind.False ||
                item.P("TotalAccessCount").D()!=own || item.P("Receipt").I("Foreign")<count || item.P("Receipt").I("Foreign")>own)return false;
            return true;
        }
        if(!CheckSide(w.Before,inc.Previous,r.Cash,r.Own,r.Net,r.All) || !CheckSide(w.After,inc.Target,r.CashAfter,r.OwnAfter,r.NetAfter,r.AllAfter))return false;

        // Bind the same seller's other deliveries, reverse trades and any
        // matching imports from another seller. Link upkeep is not a unit fee.
        var other=new List<(int,int,string,string,int)>[2];
        for(int side=0;side<2;side++){
            var v=side==0?w.Before:w.After;
            var seen=new HashSet<(int,int,string)>();var names=new HashSet<(int,int,string)>();
            other[side]=[];
            foreach(var x in v.At("Diplomacy.TradeNetwork").List("ActiveTradeRoutes")){
                int from=x.I("OriginEmpireIndex"),to=x.I("DestinationEmpireIndex"),n=x.I("TradedAccessCount");
                string type=x.S("ResourceType"),name=x.S("ResourceName");
                if(!(from==r.Seller && to==w.Seat || from==w.Seat && to==r.Seller ||
                    to==w.Seat && Same(x,"ResourceType","ResourceName")))continue;
                if(from==to || !MemoryName(type) || !MemoryName(name) || !seen.Add((from,to,type.ToUpperInvariant())) ||
                    !names.Add((from,to,name.ToUpperInvariant())) || n<=0 || x.P("DeliveredAccessCount").D()!=n ||
                    x.S("TradeRoadStatus")!="Active" || new[]{"IsPathIntercepted","IsShortSupplied","IsLeeched","IsSharedResource"}
                    .Any(k=>x.P(k).ValueKind!=JsonValueKind.False))return false;
                if(Same(x,"ResourceType","ResourceName")){
                    if(type!=r.Type || name!=r.Name)return false;
                    if(from==r.Seller && to==w.Seat)continue;
                }
                other[side].Add((from,to,type,name,n));
            }
        }
        return other[0].Count==other[1].Count && other[0].ToHashSet().SetEquals(other[1]);
    }

    static TargetAssessment StrategicTarget(ActionWitness w,SimulationWitness a,SimulationWitness b,IncreasedPurchase inc)
    {
        var r=inc.Terms;
        bool Bound(SimulationWitness z,J v){
            var q=z.Snapshot;var m=v.P("Meta");
            return q.I("DetailSchema")==3 && q.I("Turn")==w.T && q.I("Frame")==z.Frame && q.I("One")==z.Scale &&
                q.I("Tiles")==(long)z.Width*z.Height && z.Width==m.I("WorldWidth") && z.Height==m.I("WorldHeight") &&
                v.P("Economy").I("FixedPointScale")==z.Scale && q.S("Game")==m.S("GameId") && q.S("Load")==m.S("LoadId") &&
                Stamp(q,"BeganUtc") is {} first && Stamp(q,"Utc") is {} last && first<=last && Stamp(m,"CapturedAtUtc")>=last &&
                q.List("Seats").Where(x=>x.I("Seat")==w.Seat).ToArray() is [var seat] && seat.P("Simulation").ValueKind==JsonValueKind.Object &&
                UniqueKeys(z.Actual) && Digest(z.Actual.GetRawText()).Same(z.NativeSha256) && Digest(seat.P("Simulation").GetRawText()).Same(z.NativeSha256);
        }
        if(!WitnessPair(a,b,w.T,w.Seat,w.Before.P("Meta").I("SandboxFrame"),w.Frame) ||
            !Bound(a,w.Before) || !Bound(b,w.After) || !(Stamp(b.Snapshot,"BeganUtc")>Stamp(w.Before.P("Meta"),"CapturedAtUtc")))
            return Unread("UnboundStrategicImport");
        var core=CheckImportBalances(w,a,b,r,inc.Previous,inc.Target);
        if(core.State!="Match")return core;
        foreach(var (z,v) in new[]{(a,w.Before),(b,w.After)}){
            var link=Peer(v,w.Seat,r.Seller).P("ExternalTrade");
            if(z.Actual.I("MaintenanceReadback")!=1 || z.Actual.List("BuyerLedger").Where(x=>x.I("Seller")==r.Seller).ToArray() is not [var entry] ||
                !entry.P("BaseMaintenance").Known() || LinkCost(entry,link,z.Scale,false) is not bool basis ||
                LinkCost(entry,link,z.Scale,true) is not bool now)return Unread("NoIndependentStrategicUpkeep");
            if(!basis || !now)return Observed(false,"StrategicLinkUpkeep");
        }
        return Observed(true,inc.Previous==0?"FirstStrategicLicenseDeliveryAndCash":"MoreStrategicLicensesDeliveryAndCash");
    }

    // Only a strategic 0 -> N purchase. The preceding checks still bind the
    // quote, before/after balances, action, complete receipt and both clocks.
    // A legacy omission flag covers only the three actually displayed rows.
    static string? FirstBatchForecast(ActionWitness w,IncreasedPurchase inc)
    {
        if(inc.Previous!=0 || inc.Target<2 || !inc.Terms.Strategic || w.Delivery!=null ||
            w.Kind!="trade_resource" || w.Order!="OrderSetTradeResourceAccessCount" ||
            !SuccessfulOrder(w.Primary) || w.After.P("Meta").I("SandboxFrame")!=w.Frame ||
            !HasRows(w.After,"Settlements"))return null;
        var body=w.Body.Replace("\r\n","\n").Split('\n');
        if(body.Length<3)return null;
        return DetailedTradeForecast(w,inc.Terms.CashAfter,body[2],false);
    }

    static string? DetailedTradeForecast(ActionWitness w,decimal funds,string displayed,bool fullOnly)
    {
        string? full=EnumeratedQueueForecast(w,funds,fullOnly,out var old);
        return displayed==full || !fullOnly && displayed==old ? displayed : null;
    }

    // Build from the player's settlements before comparing any received text.
    // The old three-row omission form remains exclusive to callers that allow it.
    static string? EnumeratedQueueForecast(ActionWitness w,decimal funds,bool fullOnly,out string? old)
    {
        old=null;
        var ids=new HashSet<ulong>();
        var rows=new List<string>();
        int total=0,within=0;
        foreach(var city in w.After.List("Settlements")){
            if(!UniqueKeys(city) || city.P("SettlementGuid").ValueKind!=JsonValueKind.Number ||
                !city.P("SettlementGuid").TryGetUInt64(out var guid) || guid==0 || !ids.Add(guid) ||
                city.P("OwnerEmpireIndex").Known() && city.I("OwnerEmpireIndex")!=w.Seat ||
                string.IsNullOrWhiteSpace(city.S("Status")))return null;
            if(city.S("Status")!="City")continue;
            string id=guid.ToString(CultureInfo.InvariantCulture);
            if(city.P("IsAbleToProduce").ValueKind!=JsonValueKind.True ||
                OrderedState(w.After,w.T,w.Seat,id) is not {Rows.Length:>0} state ||
                state.Rows.Any(line=>!UniqueKeys(line)))return null;
            var q=state.Rows[0];var ui=q.P("Presentation");
            if(q.P("ConstructionId").ValueKind!=JsonValueKind.Number || q.P("QueueIndex").ValueKind!=JsonValueKind.Number ||
               q.S("Category") is "" or "EmpireWideConstructionParticipation" || !UniqueKeys(ui) ||
               ui.P("MoneyAllowed").ValueKind!=JsonValueKind.True || ui.P("Frozen").ValueKind!=JsonValueKind.False ||
               ui.S("FailureFlags")!="None" || q.S("FailureFlags")!="None" ||
               q.P("BuyoutMoneyExact").ValueKind!=JsonValueKind.Number || q.P("BuyoutMoneyCost").ValueKind!=JsonValueKind.Number ||
               q.P("BuyoutMoneyExact").D() is not decimal cost || cost<0 || cost>=int.MaxValue ||
               q.P("BuyoutMoneyCost").D()!=cost || ui.P("MoneyAffordable").ValueKind!=(funds>=cost?JsonValueKind.True:JsonValueKind.False))return null;
            if(++total>8){if(cost<=funds)within++;continue;}
            string delta=funds>=cost?Number(funds-cost)+" left":"short "+Number(cost-funds);
            rows.Add($"cityId={id} constructionId={q.P("ConstructionId").Value()} cost {Number(cost)}, {delta}");
        }
        if(total<=3 || fullOnly && total>rows.Count)return null;
        string prefix=FormattableString.Invariant($"- Buyout estimates F{w.Frame}, each from {Number(funds)} Money | ");
        if(!fullOnly)old=prefix+string.Join(" | ",rows.Take(3))+" | More cities omitted.";
        string full=prefix+string.Join(" | ",rows)+FormattableString.Invariant($" | {rows.Count}/{total} estimates shown.");
        if(total>rows.Count)full+=FormattableString.Invariant($" {total-rows.Count} omitted ({within} within funds).");
        return full;
    }

    static string? StrategicLines(ActionWitness w,IncreasedPurchase inc,bool quote,string? batchLine=null)
    {
        var r=inc.Terms;
        if(!r.Strategic || !HasRows(w.Before.P("Economy"),"MoneyBreakdown") || !HasRows(w.After.P("Economy"),"MoneyBreakdown") ||
            BatchMoneyShifts(w.Before,w.After) is not {} components ||
            (FoodForecast(w,r.CashAfter) ?? (batchLine==null?null:FirstBatchForecast(w,inc))) is not {} estimate ||
            !HasRows(w.Before,"Settlements") || !HasRows(w.After,"Settlements"))return null;
        List<string> lines=[(batchLine??(inc.Previous==0?ImportFeedback(r,true):IncreaseLine(inc,quote)))+components,
            "- **Updated this turn** Money="+Number(r.CashAfter)];
        if(estimate!="")lines.Add(estimate);
        return EconomicUpdateLines(w,lines,r.Net,r.NetAfter,batchLine!=null);
    }

    // The order-specific prefix and the observed empire changes have separate sources.
    static string? EconomicUpdateLines(ActionWitness w,List<string> lines,decimal previousNet,decimal currentNet,bool allowResearch)
    {
        var ids=new HashSet<string>();var cities=new List<string>();
        var old=w.Before.List("Settlements").Where(z=>z.S("Status")=="City").ToArray();
        foreach(var z in w.After.List("Settlements").Where(z=>z.S("Status")=="City")){
            string id=z.P("SettlementGuid").Value();
            if(!PositiveId(id) || !ids.Add(id) || old.Where(k=>k.P("SettlementGuid").Value()==id).ToArray() is not [var previous])return null;
            var fields=new List<string>();
            bool Change(string label,string key,string fmt,string unit){
                var a=previous.P("LiveMeasures").At(key);var b=z.P("LiveMeasures").At(key);
                if(!a.Known() && !b.Known())return true;
                if(a.D() is not decimal x || b.D() is not decimal y || decimal.Round(x,3)!=x || decimal.Round(y,3)!=y)return false;
                if(x!=y)fields.Add(label+" `"+x.ToString(fmt,CultureInfo.InvariantCulture)+(unit=="%"?"%":"")+"->"+
                    y.ToString(fmt,CultureInfo.InvariantCulture)+unit+"`");
                return true;
            }
            if(!Change("Pop","ExactYields.Population","0.###","") || !Change("FoodNet","Growth.Net","+0.0##;-0.0##;0.0","/t") ||
               !Change("Ind","ExactYields.Industry","0.0##","/t") || !Change("StabTarget","ExactYields.StabilityTarget","0.###","%"))return null;
            if(fields.Count==0)continue;
            string name=z.S("Name");
            if(previous.S("Name")!=name || ShiftCityName(name) is not {} display ||
                old.Count(k=>k.S("Name")==name)!=1 || w.After.List("Settlements").Count(k=>k.S("Name")==name)!=1)return null;
            cities.Add(display+": "+string.Join(", ",fields));
        }
        if(ids.Count!=old.Length)return null;
        if(cities.Count>0)lines.Add("  - *Affected City Shifts vs previous observation `[L2.4]`*: "+string.Join("; ",cities));
        if(w.Before.At("Economy.ResearchNetExact").D() is not decimal science ||
           w.After.At("Economy.ResearchNetExact").D() is not decimal next || science!=next && !allowResearch)return null;
        string Rate(decimal x)=>x.ToString("+0.0###########################;-0.0###########################;0.0",CultureInfo.InvariantCulture);
        var shifts=new List<string>();
        if(previousNet!=currentNet)shifts.Add($"MoneyNet `{Rate(previousNet)}->{Rate(currentNet)}/t`");
        if(science!=next)shifts.Add($"SciNet `{Rate(science)}->{Rate(next)}/t`");
        if(shifts.Count!=0)lines.Add("  - *Empire Macro Shift vs previous observation `[L2.3]`*: "+string.Join(", ",shifts));
        return string.Join("\n",lines);
    }
    void CheckStrategicReceipt(ActionWitness w,J tool,IncreasedPurchase inc)
    {
        var d=tool.P("Delivery");
        bool Clock(J m,string key)=>d.I(key+"Frame")==m.I("SandboxFrame") && d.I(key+"Observation")==m.I("SeatObservationSequence") &&
            Stamp(d,key+"CapturedAtUtc")==Stamp(m,"CapturedAtUtc");
        bool bound=w.Delivery==null && tool.S("ToolName")=="trade_buy" && tool.S("ToolCallId")==w.Primary.S("ActionId") &&
            tool.S("ReceiptId")!="" && tool.B("Succeeded") && tool.I("OrderRows")==1 && tool.I("VerifiedActions")==1 &&
            tool.P("PendingVerification").ValueKind==JsonValueKind.False && tool.I("Turn")==w.T && tool.I("EmpireIndex")==w.Seat &&
            tool.I("Round")==w.Round && tool.S("ArgumentsJson").Trim()==w.Args.GetRawText() && UniqueKeys(tool) &&
            Clock(w.Before.P("Meta"),"Input") && Clock(w.After.P("Meta"),"Returned") && VerifiedBody(d,w.Body)==w.Body;
        string text=w.Body.Replace("\r\n","\n");
        bool added=bound && (StrategicLines(w,inc,true)==text ||
            inc.Previous>0 && (FullStrategicReport(w,tool,inc,IncreaseLine(inc,true)) ||
                LateStrategicReport(w,tool,inc,IncreaseLine(inc,true)) ||
                ShortStrategicNotice(w,tool,inc)) ||
            inc is {Previous:0,Target:1} && w.Body.StartsWith("SUCCESS: ",StringComparison.Ordinal) &&
                (FullStrategicReport(w,tool,inc,ImportFeedback(inc.Terms,true)) ||
                 LateStrategicReport(w,tool,inc,ImportFeedback(inc.Terms,true))));
        bool legacy=bound && !added && inc.Previous>0 && StrategicLines(w,inc,false)==text;
        CheckValue("FeedbackFacts",w.T,w.Seat,w.Round,w.Frame,legacy?"StrategicQuantitiesAndCashNoQuote":"StrategicQuantitiesCashAndQuote",
            "exact",added || legacy?"exact":"no",w.Delivery);
    }
}
