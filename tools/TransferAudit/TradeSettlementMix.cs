using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    // Disjoint luxury-repeat annex path when one or more settlements are BeingSettled
    // (SettlementEvolution / Instantiate_Extension_Camp_CampCenter) alongside 4..8 normal Cities.
    // Keeps TradeAnnexPrices and all TradeAnnexControls negative tests completely untouched.
    static bool BeingSettledLuxuryTradeReceipt(ActionWitness w,J tool,IncreasedPurchase inc)
    {
        var r=inc.Terms;var d=tool.P("Delivery");
        if(r.Strategic || inc.Previous<=0 || r.Incoming!=inc.Previous || r.Upkeep!=r.LinkAfter ||
           !MemoryName(r.Name) || !MemoryName(r.Type) || !TradeMixEnvelope(w,tool,inc))return false;
        foreach(var v in new[]{w.Before,w.After}){
            var edges=v.At("Diplomacy.TradeNetwork").List("ActiveTradeRoutes");
            if(edges.Count(x=>x.I("DestinationEmpireIndex")==w.Seat &&
                (StringComparer.OrdinalIgnoreCase.Equals(x.S("ResourceType"),r.Type) ||
                 StringComparer.OrdinalIgnoreCase.Equals(x.S("ResourceName"),r.Name)))!=1)return false;
        }
        if(BatchMoneyShifts(w.Before,w.After) is not {Length:>0} changes || HasTradeShiftLeak(changes))return false;
        string head=IncreaseLine(inc,true)+changes;
        if(head!="SUCCESS: "+w.Primary.S("VerificationMessage") ||
           TradeMixPrices(w,r.CashAfter,beingSettledMode:true) is not {} prices)return false;
        return EconomicUpdateLines(w,[head,"- **Updated this turn** Money="+Number(r.CashAfter),prices],
            r.Net,r.NetAfter,true)==w.Body;
    }

    // Disjoint first-batch strategic annex path when 4..8 queued Cities coexist with
    // explicitly empty newly-evolved Cities and/or >=2 explicitly empty Camps.
    // Keeps TradeAnnexPrices and all TradeAnnexControls negative tests completely untouched.
    static bool MultiOutpostStrategicBatchReceipt(ActionWitness w,J tool,IncreasedPurchase inc,string firstLine)
    {
        var r=inc.Terms;
        if(!r.Strategic || string.IsNullOrEmpty(firstLine) || inc.Previous!=0 || inc.Target<2 || r.Incoming<0 ||
           (r.Incoming!=0 && ExistingStrategicSupply(w,r,inc.Target)==null) || !TradeMixEnvelope(w,tool,inc))return false;
        if(BatchMoneyShifts(w.Before,w.After) is not {Length:>0} changes || HasTradeShiftLeak(changes))return false;
        string head=firstLine+changes;
        if(head!="SUCCESS: "+w.Primary.S("VerificationMessage") ||
           TradeMixPrices(w,r.CashAfter,beingSettledMode:false) is not {} prices)return false;
        return EconomicUpdateLines(w,[head,"- **Updated this turn** Money="+Number(r.CashAfter),prices],
            r.Net,r.NetAfter,true)==w.Body;
    }

    static bool HasTradeShiftLeak(string changes)=>
        new[]{"SUCCESS:", "ERROR", "Trade licenses", "Bought=", "Received from this seller", "Own total access",
              "Total quote", "Treasury=", "MoneyNet=", "PartnerLinkUpkeep(", "EmpireTotalTradeUpkeep=",
              "Updated this turn", "cityId=", "constructionId=", "Added ", "First purchase"}
            .Any(x=>changes.Contains(x,StringComparison.OrdinalIgnoreCase));

    static bool TradeMixEnvelope(ActionWitness w,J tool,IncreasedPurchase inc)
    {
        var r=inc.Terms;var d=tool.P("Delivery");
        if(w.Delivery!=null || !UniqueKeys(tool) || !UniqueKeys(d) || tool.S("ToolName")!="trade_buy" ||
           w.ExactReceiver<=tool.I("ProviderCallSequence") || tool.I("ProviderCallSequence")<=0 ||
           tool.P("IsEndTurnGate").ValueKind!=JsonValueKind.False || tool.S("ErrorCode")!="" ||
           tool.S("ToolCallId")!=w.Primary.S("ActionId") || tool.S("ReceiptId")=="" ||
           tool.I("OrderRows")!=1 || tool.I("VerifiedActions")!=1 || !tool.B("Succeeded") ||
           tool.P("PendingVerification").ValueKind!=JsonValueKind.False || tool.I("Turn")!=w.T ||
           tool.I("EmpireIndex")!=w.Seat || tool.I("Round")!=w.Round || w.Phase!=1 ||
           tool.EnumerateObject().Any(p=>p.Name.Trim().Equals("SubPhaseIndex",StringComparison.OrdinalIgnoreCase) &&
               (p.Name!="SubPhaseIndex" || tool.I("SubPhaseIndex")!=w.Phase)) ||
           tool.S("ArgumentsJson").Trim()!=w.Args.GetRawText() || !DraftCancellationClock(tool,w.Before,w.After) ||
           !UpperDigest(d.S("BodySha256")) || VerifiedBody(d,w.Body)!=w.Body ||
           new[]{"OrderText","MovementAlert","ReadAlert","PanelAlert","March"}.Any(k=>d.P(k).Known()) ||
           w.Body.Any(c=>c!='\n' && (char.IsControl(c) || c is '\u2028' or '\u2029')) ||
           w.Body.Split("SUCCESS: ",StringSplitOptions.None).Length!=2 ||
           ReadIncrease(w)!=inc || r.Quote<=0 || r.Cash-r.CashAfter!=(inc.Target-inc.Previous)*r.Quote ||
           r.AllAfter-r.All!=r.LinkAfter-r.Upkeep || r.Net==r.NetAfter)return false;
        foreach(var v in new[]{w.Before,w.After}){
            var e=v.P("Economy");
            if(!HasRows(e,"MoneyBreakdown") || !e.List("MoneyBreakdown").Any() ||
               e.List("MoneyBreakdown").Any(x=>!UniqueKeys(x)) || !Price39(e,"ResearchNet",out _) ||
               !Price39(e,"TradeUpkeep",out _) || !Price39(e,"MoneyNet",out _) ||
               !Price39(e,"MoneyStock",out var stock) || e.I("FixedPointScale")<=0 ||
               NativeDecimal(e.P("MoneyStockRaw"),e.I("FixedPointScale"))!=stock)return false;
        }
        return true;
    }

    static string? TradeMixPrices(ActionWitness w,decimal funds,bool beingSettledMode)
    {
        if(!HasRows(w.Before,"Settlements") || !HasRows(w.After,"Settlements"))return null;
        var old=w.Before.List("Settlements").ToArray();
        var current=w.After.List("Settlements").ToArray();
        int maxSites=beingSettledMode?8:12;
        if(old.Length!=current.Length || current.Length<1 || current.Length>maxSites)return null;
        var m=w.Before.P("Meta");
        int width=m.I("WorldWidth"),height=m.I("WorldHeight");
        if(width<=0 || height<=0 || width!=w.After.P("Meta").I("WorldWidth") || height!=w.After.P("Meta").I("WorldHeight"))return null;
        string viewer=JoinedNumber(m.P("EmpireGuid"));
        if(viewer=="" || viewer!=JoinedNumber(w.After.At("Meta.EmpireGuid")))return null;
        var ids=new HashSet<string>();var tiles=new HashSet<int>();var names=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var prices=new List<string>();
        int beingSettled=0,emptyCities=0,emptyCamps=0;
        foreach(var city in current){
            string id=city.P("SettlementGuid").Value();int tile=city.I("TileIndex");
            if(!ids.Add(id) || !tiles.Add(tile) || tile<0 || tile>=(long)width*height ||
               ShiftCityName(city.S("Name")) is not {} name || !names.Add(name) ||
               old.Where(x=>x.P("SettlementGuid").Value()==id).ToArray() is not [var prior] ||
               prior.S("Name")!=city.S("Name") || prior.I("TileIndex")!=tile)return null;
            string status=city.S("Status");
            if(prior.S("Status")!=status)return null;
            if(status=="BeingSettled"){
                if(!beingSettledMode)return null;
                bool ValidEvolution(J site){
                    if(!UniqueKeys(site) || site.S("Status")!="BeingSettled" || !site.B("IsAbleToProduce") ||
                       JoinedNumber(site.P("SettlementGuid"))!=id ||
                       (site.P("OwnerEmpireIndex").ValueKind!=JsonValueKind.Undefined && site.I("OwnerEmpireIndex")!=w.Seat) ||
                       site.I("ObservedConstructionQueueLength")!=1 || !HasRows(site,"ConstructionQueue"))return false;
                    var rows=site.List("ConstructionQueue").ToArray();
                    if(rows.Length!=1 || !UniqueKeys(rows[0]))return false;
                    var q=rows[0];var ui=q.P("Presentation");
                    return q.S("Category")=="SettlementEvolution" &&
                        q.S("DefinitionName")=="Instantiate_Extension_Camp_CampCenter" &&
                        UniqueKeys(ui) && ui.P("MoneyAllowed").ValueKind==JsonValueKind.False &&
                        q.P("BuyoutMoneyExact").ValueKind==JsonValueKind.Null &&
                        q.P("BuyoutMoneyCost").ValueKind==JsonValueKind.Null;
                }
                if(!ValidEvolution(prior) || !ValidEvolution(city) || !ExactSite(prior,city,width,height))return null;
                beingSettled++;
                continue;
            }
            if(status=="Camp"){
                if(beingSettledMode)return null;
                bool EmptyCamp(J site)=>UniqueKeys(site) && site.S("Status")=="Camp" && site.B("IsAbleToProduce") &&
                    JoinedNumber(site.P("SettlementGuid"))==id &&
                    (site.P("OwnerEmpireIndex").ValueKind==JsonValueKind.Undefined || site.I("OwnerEmpireIndex")==w.Seat) &&
                    site.I("ObservedConstructionQueueLength")==0 && HasRows(site,"ConstructionQueue") &&
                    !site.List("ConstructionQueue").Any();
                if(!EmptyCamp(prior) || !EmptyCamp(city) || !ExactSite(prior,city,width,height))return null;
                emptyCamps++;
                continue;
            }
            if(status!="City")return null;
            bool EmptyCity(J site){
                var live=site.P("LiveMeasures");
                return UniqueKeys(site) && site.S("Status")=="City" && site.P("IsAbleToProduce").ValueKind==JsonValueKind.True &&
                    JoinedNumber(site.P("SettlementGuid"))==id &&
                    (!site.P("OwnerEmpireIndex").Known() || site.I("OwnerEmpireIndex")==w.Seat) &&
                    site.I("ObservedConstructionQueueLength")==0 && HasRows(site,"ConstructionQueue") &&
                    !site.List("ConstructionQueue").Any() && UniqueKeys(live) && UniqueKeys(live.P("ExactYields")) &&
                    UniqueKeys(live.P("Growth")) &&
                    !new[]{"ExactYields.Population","Growth.Net","ExactYields.Industry","ExactYields.StabilityTarget"}
                        .Any(k=>live.At(k).ValueKind!=JsonValueKind.Number || live.At(k).D() is not decimal n || decimal.Round(n,3)!=n);
            }
            if(!beingSettledMode && prior.I("ObservedConstructionQueueLength")==0 && city.I("ObservedConstructionQueueLength")==0){
                if(!EmptyCity(prior) || !EmptyCity(city) || !ExactSite(prior,city,width,height))return null;
                emptyCities++;
                continue;
            }
            if(OrderedState(w.Before,w.T,w.Seat,id) is not {Rows.Length:>0} a ||
               OrderedState(w.After,w.T,w.Seat,id) is not {Rows.Length:>0} b || a.Binding!=b.Binding ||
               a.Rows[0].S("Category")!=b.Rows[0].S("Category"))return null;
            bool skip=b.Rows[0].S("Category")=="EmpireWideConstructionParticipation";
            decimal? amount=null;
            foreach(var (v,site,rows) in new[]{(w.Before,prior,a),(w.After,city,b)}){
                var live=site.P("LiveMeasures");var q=rows.Rows[0];var ui=q.P("Presentation");
                if(!UniqueKeys(site) || site.P("SettlementGuid").ValueKind!=JsonValueKind.Number ||
                   site.P("OwnerEmpireIndex").Known() && site.I("OwnerEmpireIndex")!=w.Seat ||
                   site.P("TileIndex").ValueKind!=JsonValueKind.Number || site.S("Status")!="City" ||
                   site.P("IsAbleToProduce").ValueKind!=JsonValueKind.True ||
                   !UniqueKeys(live) || !UniqueKeys(live.P("ExactYields")) || !UniqueKeys(live.P("Growth")) ||
                   new[]{"ExactYields.Population","Growth.Net","ExactYields.Industry","ExactYields.StabilityTarget"}
                     .Any(k=>live.At(k).ValueKind!=JsonValueKind.Number || live.At(k).D() is not decimal n || decimal.Round(n,3)!=n) ||
                   rows.Rows.Any(x=>!UniqueKeys(x)) || q.P("ConstructionId").ValueKind!=JsonValueKind.Number ||
                   q.P("QueueIndex").ValueKind!=JsonValueKind.Number || q.S("Category")=="" || !UniqueKeys(ui) ||
                   ui.P("Frozen").ValueKind!=JsonValueKind.False || ui.S("FailureFlags")!="None" || q.S("FailureFlags")!="None")return null;
                if(skip){
                    if(ui.P("MoneyAllowed").ValueKind!=JsonValueKind.False ||
                       q.P("BuyoutMoneyExact").ValueKind!=JsonValueKind.Null ||
                       q.P("BuyoutMoneyCost").ValueKind!=JsonValueKind.Null)return null;
                }else{
                    if(ui.P("MoneyAllowed").ValueKind!=JsonValueKind.True ||
                       q.P("BuyoutMoneyExact").ValueKind!=JsonValueKind.Number || q.P("BuyoutMoneyCost").ValueKind!=JsonValueKind.Number ||
                       q.P("BuyoutMoneyExact").D() is not decimal cost || cost<0 || cost>=int.MaxValue ||
                       q.P("BuyoutMoneyCost").D()!=cost || v.At("Economy.MoneyStockExact").D() is not decimal cash ||
                       ui.P("MoneyAffordable").ValueKind!=(cash>=cost?JsonValueKind.True:JsonValueKind.False))return null;
                    amount=cost;
                }
            }
            if(skip)continue;
            if(amount is not decimal value)return null;
            string rest=value>funds?"short "+Number(value-funds):Number(funds-value)+" left";
            prices.Add($"cityId={id} constructionId={b.Rows[0].P("ConstructionId").Value()} cost {Number(value)}, {rest}");
        }
        if(beingSettledMode && beingSettled<1)return null;
        if(!beingSettledMode && emptyCities==0 && emptyCamps<2)return null;
        if(prices.Count is <4 or >8)return null;
        return FormattableString.Invariant($"- Buyout estimates F{w.Frame}, each from {Number(funds)} Money | ")+
            string.Join(" | ",prices)+FormattableString.Invariant($" | {prices.Count}/{prices.Count} estimates shown.");
    }
}
