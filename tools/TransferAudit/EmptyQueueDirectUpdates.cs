using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    // Additional receipt proof for a direct cash district only. One separately
    // verified empty queue contributes no price. It is not an omitted estimate.
    static string? EmptyQueueDirectUpdates(ActionWitness w,CashSite s,J tool)
    {
        var c=s.Order;var d=tool.P("Delivery");
        if(!s.Retained || s.Luxury!=null || !DirectMoneyCandidate(w) || c.Queued || c.Tile==null ||
           c.Item!="Extension_Base_PublicOrder" || c.City!=w.Parameters.S("settlementGuid") ||
           w.Delivery!=null || w.Phase!=1 || w.ExactReceiver<=tool.I("ProviderCallSequence") ||
           tool.I("ProviderCallSequence")<=0 || tool.S("ToolName")!="city_buyout" || tool.S("ErrorCode")!="" ||
           tool.S("ReceiptId")=="" || !tool.B("Succeeded") || tool.I("VerifiedActions")!=1 ||
           tool.I("Turn")!=w.T || tool.I("EmpireIndex")!=w.Seat || tool.I("Round")!=w.Round ||
           tool.S("ArgumentsJson").Trim()!=w.Args.GetRawText() || VerifiedBody(d,w.Body)!=w.Body ||
           !FieldFalse(tool,"PendingVerification") || !UniqueKeys(tool) || !UpperDigest(d.S("BodySha256")) ||
           !CashSiteClock(w,tool) || !DraftCancellationClock(tool,w.Before,w.After) ||
           new[]{"Input","Returned"}.Any(k=>!HasRows(tool.P("Observation").P(k),"UnavailableSections") ||
               tool.P("Observation").P(k).List("UnavailableSections").Any()) ||
           new[]{"OrderText","MovementAlert","PanelAlert","ReadAlert","March"}.Any(k=>d.P(k).Known()) ||
           w.Body.Length>8192 || w.Body.Split("SUCCESS:",StringSplitOptions.None).Length!=2 ||
           c.Before<=c.After || c.After<0 || c.Before-c.After!=c.Paid || c.Influence!=0 ||
           PlayerCash(w.Before)!=c.Before || PlayerCash(w.After)!=c.After ||
           !LuxuryReceiptProjection(w.Before) || !LuxuryReceiptProjection(w.After) ||
           w.Before.At("Economy.FixedPointScale").D()!=1000 || w.After.At("Economy.FixedPointScale").D()!=1000 ||
           !StableTradeCities(w) || CashShiftCities(w,out bool complete)==null || !complete ||
           w.Before.At("Economy.MoneyNetExact").D() is not decimal oldNet ||
           w.After.At("Economy.MoneyNetExact").D() is not decimal net ||
           EmptyCityForecast(w,c) is not {} estimates)return null;
        string balance="- **Updated this turn** Money="+Number(c.After);
        if(EconomicUpdateLines(w,[balance,estimates],oldNet,net,true) is not {} notices)return null;
        string core="SUCCESS: "+w.Primary.S("VerificationMessage");
        if(!w.Body.StartsWith(core,StringComparison.Ordinal))return null;
        string suffix=w.Body[core.Length..];
        // Maintain the leading LF. CashNotices cannot prove this layout:
        // its general enumerator requires a nonempty head in every city.
        // Only the reconstructed lines can prove it. Preserve all conflict vetoes.
        if(CashNotices(w,c,suffix)=="Conflict")return null;
        return suffix=="\n"+notices?suffix:null;
    }

    static string? EmptyCityForecast(ActionWitness w,CashPurchase c)
    {
        // StableTradeCities has already established both complete owned City lists.
        // Keep the signed formatter's order. A shortfall is still a displayed price.
        int empty=0;
        var rows=new List<string>();
        var seen=new HashSet<string>(StringComparer.Ordinal){c.Construction};
        foreach(var city in w.After.List("Settlements")){
            string id=city.P("SettlementGuid").Value();
            var old=JoinedOne(w.Before,"Settlements","SettlementGuid",id);
            if(!old.B("IsAbleToProduce") || !city.B("IsAbleToProduce") ||
               OrderedState(w.Before,w.T,w.Seat,id) is not {} a || OrderedState(w.After,w.T,w.Seat,id) is not {} b ||
               old.I("ObservedConstructionQueueLength")!=a.Rows.Length ||
               city.I("ObservedConstructionQueueLength")!=b.Rows.Length || a.Binding!=b.Binding ||
               a.Rows.Length!=b.Rows.Length)return null;
            for(int i=0;i<b.Rows.Length;i++){
                var x=a.Rows[i];var y=b.Rows[i];
                if(x.S("Category")!=y.S("Category") || x.P("ConstructionId").ValueKind!=JsonValueKind.Number ||
                   y.P("ConstructionId").ValueKind!=JsonValueKind.Number || !seen.Add(y.P("ConstructionId").Value()))return null;
            }
            if(b.Rows.Length==0){
                if(id!=c.City || ++empty!=1)return null;
                continue;
            }
            var head=b.Rows[0];
            int stamp=a.Rows[0].P("Presentation").I("ConstructionQueueFrame");
            int next=head.P("Presentation").I("ConstructionQueueFrame");
            if(stamp<0 || stamp>(long)w.Before.P("Meta").I("SandboxFrame")+1 || next<stamp || next>(long)w.Frame+1 ||
               DirectHeadPrice(a.Rows[0],c.Before) is not decimal before ||
               DirectHeadPrice(head,c.After) is not decimal cost || before!=cost)return null;
            string delta=c.After>=cost?Number(c.After-cost)+" left":"short "+Number(cost-c.After);
            rows.Add($"cityId={id} constructionId={head.P("ConstructionId").Value()} cost {Number(cost)}, {delta}");
        }
        if(empty!=1 || rows.Count is <4 or >7)return null;
        return FormattableString.Invariant($"- Buyout estimates F{w.Frame}, each from {Number(c.After)} Money | ")+
            string.Join(" | ",rows)+FormattableString.Invariant($" | {rows.Count}/{rows.Count} estimates shown.");
    }

    static decimal? DirectHeadPrice(J q,decimal balance)
    {
        var ui=q.P("Presentation");
        if(q.S("Category") is not ("ExtensionDistrict" or "SettlementImprovement") ||
           q.S("FailureFlags")!="None" || ui.S("FailureFlags")!="None" ||
           !ui.B("MoneyAllowed") || !FieldFalse(ui,"Frozen") ||
           q.P("BuyoutMoneyExact").D() is not decimal cost || cost<0 || cost>(int.MaxValue-1m)/1000 ||
           decimal.Round(cost,3)!=cost || q.P("BuyoutMoneyCost").D()!=cost ||
           ui.P("MoneyAffordable").ValueKind!=(balance>=cost?JsonValueKind.True:JsonValueKind.False))return null;
        return cost;
    }
}
