using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    // A gain in research can accompany a strategic purchase without changing MoneyNet.
    // Verify the reported deltas separately. Do not attribute them to this purchase.
    static bool ShortStrategicNotice(ActionWitness w,J tool,IncreasedPurchase inc)
    {
        var r=inc.Terms;var receipt=tool.P("Delivery");
        if(!r.Strategic || inc.Previous<=0 || inc.Target<=inc.Previous || r.Quote<=0 ||
           !StableTradeCities(w) || w.Delivery!=null || tool.I("ProviderCallSequence")<=0 ||
           w.ExactReceiver<=tool.I("ProviderCallSequence") || tool.S("ErrorCode")!="" ||
           tool.P("IsEndTurnGate").ValueKind!=JsonValueKind.False || !UniqueKeys(receipt) ||
           tool.P("SubPhaseIndex").Known() && tool.I("SubPhaseIndex")!=w.Phase ||
           !DraftCancellationClock(tool,w.Before,w.After) || VerifiedBody(receipt,w.Body)!=w.Body ||
           !UpperDigest(receipt.S("BodySha256")) ||
           new[]{"OrderText","MovementAlert","ReadAlert","PanelAlert","March"}.Any(k=>receipt.P(k).Known()) ||
           w.Body.Any(c=>c!='\n' && (char.IsControl(c) || c is '\u2028' or '\u2029')) ||
           w.Body.Split("SUCCESS: ",StringSplitOptions.None).Length!=2 ||
           w.Primary.S("ActionId")!=tool.S("ToolCallId") || ReadIncrease(w)!=inc)return false;
        var a=w.Before.P("Economy");var b=w.After.P("Economy");
        if(!HasRows(a,"MoneyBreakdown") || !HasRows(b,"MoneyBreakdown") ||
           BatchMoneyShifts(w.Before,w.After) is not {} components ||
           !Price39(a,"ResearchNet",out var prior) || !Price39(b,"ResearchNet",out var next) ||
           prior==next || r.Net!=r.NetAfter || r.All!=r.AllAfter || r.Upkeep!=r.LinkAfter)return false;
        string head=IncreaseLine(inc,true)+components;
        if(head!="SUCCESS: "+w.Primary.S("VerificationMessage") ||
           FoodForecast(w,r.CashAfter) is not {Length:>0} prices)return false;
        int eligible=0;
        foreach(var city in w.After.List("Settlements")){
            if(city.P("IsAbleToProduce").ValueKind!=JsonValueKind.True ||
               OrderedState(w.After,w.T,w.Seat,city.P("SettlementGuid").Value()) is not {} queue)return false;
            if(queue.Rows.Length==0)continue;
            var q=queue.Rows[0];var ui=q.P("Presentation");
            if(ui.B("Frozen")){
                if(!FrozenTradeQueue(w,city,queue))return false;
                continue;
            }
            if(q.S("Category") is "" or "EmpireWideConstructionParticipation" ||
               q.P("ConstructionId").ValueKind!=JsonValueKind.Number ||
               ui.P("MoneyAllowed").ValueKind!=JsonValueKind.True || ui.P("Frozen").ValueKind!=JsonValueKind.False ||
               ui.S("FailureFlags")!="None" || q.S("FailureFlags")!="None")return false;
            eligible++;
        }
        if(eligible is <1 or >3)return false;
        var exact=EconomicUpdateLines(w,[head,"- **Updated this turn** Money="+Number(r.CashAfter),prices],r.Net,r.NetAfter,true);
        return exact!=null && w.Body==exact;
    }

    // The live quote display excludes a city under battle. An unaffordable
    // available row instead remains in the display and carries a shortfall.
    static bool FrozenTradeQueue(ActionWitness w,J city,SelectedRows current)
    {
        string id=city.P("SettlementGuid").Value();
        if(OrderedState(w.Before,w.T,w.Seat,id) is not {Rows.Length:>0} prior ||
           w.Before.List("Settlements").Single(x=>x.P("SettlementGuid").Value()==id)
            .P("IsAbleToProduce").ValueKind!=JsonValueKind.True ||
           prior.Rows.Length!=current.Rows.Length || prior.Binding!=current.Binding)return false;
        decimal? quote=null;
        foreach(var (v,row) in new[]{(w.Before,prior.Rows[0]),(w.After,current.Rows[0])}){
            var ui=row.P("Presentation");
            if(row.S("Category")!="ExtensionDistrict" || row.P("ConstructionId").ValueKind!=JsonValueKind.Number ||
               row.P("QueueIndex").D()!=0 || row.S("FailureFlags")!="ConstructionInsideBattle" ||
               ui.S("FailureFlags")!="ConstructionInsideBattle" || ui.P("MoneyAllowed").ValueKind!=JsonValueKind.True ||
               ui.P("Frozen").ValueKind!=JsonValueKind.True || row.P("BuyoutMoneyExact").D() is not decimal cost ||
               cost is <=0 or >=int.MaxValue || row.P("BuyoutMoneyCost").D()!=cost || quote.HasValue && quote.Value!=cost ||
               v.At("Economy.MoneyStockExact").D() is not decimal money ||
               ui.P("MoneyAffordable").ValueKind!=(money>=cost?JsonValueKind.True:JsonValueKind.False))return false;
            quote=cost;
        }
        return true;
    }
}
