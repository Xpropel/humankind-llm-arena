using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    // Additional full-body evidence only. A pricing line cannot supply a missing purchase,
    // and a concurrent shift is never attributed to the order.
    static bool TradeAnnexReceipt(ActionWitness w,J tool,IncreasedPurchase inc,string? firstLine=null)
    {
        var r=inc.Terms;var d=tool.P("Delivery");
        if(w.Delivery!=null || !UniqueKeys(tool) || !UniqueKeys(d) || tool.S("ToolName")!="trade_buy" ||
           w.ExactReceiver<=tool.I("ProviderCallSequence") || tool.I("ProviderCallSequence")<=0 ||
           tool.P("IsEndTurnGate").ValueKind!=JsonValueKind.False || tool.S("ErrorCode")!="" ||
           tool.S("ToolCallId")!=w.Primary.S("ActionId") || tool.S("ReceiptId")=="" ||
           tool.I("OrderRows")!=1 || tool.I("VerifiedActions")!=1 || !tool.B("Succeeded") ||
           tool.P("PendingVerification").ValueKind!=JsonValueKind.False || tool.I("Turn")!=w.T ||
           tool.I("EmpireIndex")!=w.Seat || tool.I("Round")!=w.Round || w.Phase!=1 ||
           // ToolCallAuditLine has no phase field. ExactReceiver already binds the
           // order and both interactive calls to this phase. Reject conflicting data.
           tool.EnumerateObject().Any(p=>p.Name.Trim().Equals("SubPhaseIndex",StringComparison.OrdinalIgnoreCase) &&
               (p.Name!="SubPhaseIndex" || tool.I("SubPhaseIndex")!=w.Phase)) ||
           tool.S("ArgumentsJson").Trim()!=w.Args.GetRawText() || !DraftCancellationClock(tool,w.Before,w.After) ||
           !UpperDigest(d.S("BodySha256")) || VerifiedBody(d,w.Body)!=w.Body ||
           new[]{"OrderText","MovementAlert","ReadAlert","PanelAlert","March"}.Any(k=>d.P(k).Known()) ||
           w.Body.Any(c=>c!='\n' && (char.IsControl(c) || c is '\u2028' or '\u2029')) ||
           w.Body.Split("SUCCESS: ",StringSplitOptions.None).Length!=2 ||
           ReadIncrease(w)!=inc || r.Quote<=0 || r.Cash-r.CashAfter!=(inc.Target-inc.Previous)*r.Quote ||
           r.AllAfter-r.All!=r.LinkAfter-r.Upkeep || r.Net==r.NetAfter)return false;
        // firstLine is only supplied by BatchReceipt after constructing its complete
        // first-purchase statement. An existing supplier must still be bound there.
        if(r.Strategic){
            if(firstLine==null || inc.Previous!=0 || inc.Target<2 || r.Incoming<=0 ||
               ExistingStrategicSupply(w,r,inc.Target)==null)return false;
        }else{
            if(firstLine!=null || inc.Previous<=0 || r.Incoming!=inc.Previous ||
               r.Upkeep!=r.LinkAfter || !MemoryName(r.Name) || !MemoryName(r.Type))return false;
            foreach(var v in new[]{w.Before,w.After}){
                var edges=v.At("Diplomacy.TradeNetwork").List("ActiveTradeRoutes");
                if(edges.Count(x=>x.I("DestinationEmpireIndex")==w.Seat &&
                    (StringComparer.OrdinalIgnoreCase.Equals(x.S("ResourceType"),r.Type) ||
                     StringComparer.OrdinalIgnoreCase.Equals(x.S("ResourceName"),r.Name)))!=1)return false;
            }
            firstLine=IncreaseLine(inc,true);
        }
        foreach(var v in new[]{w.Before,w.After}){
            var e=v.P("Economy");
            if(!HasRows(e,"MoneyBreakdown") || !e.List("MoneyBreakdown").Any() ||
               e.List("MoneyBreakdown").Any(x=>!UniqueKeys(x)) || !Price39(e,"ResearchNet",out _) ||
               !Price39(e,"TradeUpkeep",out _) || !Price39(e,"MoneyNet",out _) ||
               !Price39(e,"MoneyStock",out var stock) || e.I("FixedPointScale")<=0 ||
               NativeDecimal(e.P("MoneyStockRaw"),e.I("FixedPointScale"))!=stock)return false;
        }
        if(BatchMoneyShifts(w.Before,w.After) is not {Length:>0} changes ||
           new[]{"SUCCESS:", "ERROR", "Trade licenses", "Bought=", "Received from this seller", "Own total access",
                 "Total quote", "Treasury=", "MoneyNet=", "PartnerLinkUpkeep(", "EmpireTotalTradeUpkeep=",
                 "Updated this turn", "cityId=", "constructionId=", "Added ", "First purchase"}
                 .Any(x=>changes.Contains(x,StringComparison.OrdinalIgnoreCase)))return false;
        string head=firstLine+changes;
        if(head!="SUCCESS: "+w.Primary.S("VerificationMessage") ||
           TradeAnnexPrices(w,r.CashAfter,r.Strategic) is not {} prices)return false;
        return EconomicUpdateLines(w,[head,"- **Updated this turn** Money="+Number(r.CashAfter),prices],
            r.Net,r.NetAfter,true)==w.Body;
    }

    // BuyoutAsOf.Changed excludes shared participation, not the other payable
    // heads. Check both complete city lists and the queue binding before skipping.
    static string? TradeAnnexPrices(ActionWitness w,decimal funds,bool sharedRequired)
    {
        if(!HasRows(w.Before,"Settlements") || !HasRows(w.After,"Settlements"))return null;
        var old=w.Before.List("Settlements").ToArray();
        var current=w.After.List("Settlements").ToArray();
        if(old.Length!=current.Length || current.Length is <1 or >8)return null;
        var ids=new HashSet<string>();var tiles=new HashSet<int>();var names=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var prices=new List<string>();int shared=0;bool emptyCamp=false;
        foreach(var city in current){
            string id=city.P("SettlementGuid").Value();int tile=city.I("TileIndex");
            if(!ids.Add(id) || !tiles.Add(tile) || tile<0 || tile>=(long)w.After.P("Meta").I("WorldWidth")*w.After.P("Meta").I("WorldHeight") ||
               ShiftCityName(city.S("Name")) is not {} name || !names.Add(name) ||
               old.Where(x=>x.P("SettlementGuid").Value()==id).ToArray() is not [var prior] ||
               prior.S("Name")!=city.S("Name") || prior.I("TileIndex")!=tile)return null;
            // BuyoutAsOf.Changed quotes city heads only. A single camp may be
            // absent from a repeat purchase forecast if both queues are explicitly empty.
            if(city.S("Status")=="Camp"){
                bool Empty(J site)=>UniqueKeys(site) && site.S("Status")=="Camp" && site.B("IsAbleToProduce") &&
                    JoinedNumber(site.P("SettlementGuid"))==id &&
                    (site.P("OwnerEmpireIndex").ValueKind==JsonValueKind.Undefined || site.I("OwnerEmpireIndex")==w.Seat) &&
                    site.I("ObservedConstructionQueueLength")==0 && HasRows(site,"ConstructionQueue") &&
                    !site.List("ConstructionQueue").Any();
                var m=w.Before.P("Meta");string viewer=JoinedNumber(m.P("EmpireGuid"));
                if(sharedRequired || emptyCamp || id=="" || viewer=="" || viewer!=JoinedNumber(w.After.At("Meta.EmpireGuid")) ||
                   !Empty(prior) || !Empty(city) || !ExactSite(prior,city,m.I("WorldWidth"),m.I("WorldHeight")))return null;
                emptyCamp=true;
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
                    if(!sharedRequired || ui.P("MoneyAllowed").ValueKind!=JsonValueKind.False ||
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
            if(skip){shared++;continue;}
            if(amount is not decimal value)return null;
            string rest=value>funds?"short "+Number(value-funds):Number(funds-value)+" left";
            prices.Add($"cityId={id} constructionId={b.Rows[0].P("ConstructionId").Value()} cost {Number(value)}, {rest}");
        }
        if((shared>0)!=sharedRequired || prices.Count==0)return null;
        string count=prices.Count>3?FormattableString.Invariant($" | {prices.Count}/{prices.Count} estimates shown."):"";
        return FormattableString.Invariant($"- Buyout estimates F{w.Frame}, each from {Number(funds)} Money | ")+string.Join(" | ",prices)+count;
    }
}
