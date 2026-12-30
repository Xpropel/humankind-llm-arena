using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    // Bind the immediate receiver and reproduce the additional signed lines
    // from the same two observations. They say nothing about causal bonuses.
    static string? LuxuryUpdates(ActionWitness w,CashPurchase c,J tool)=>LuxuryUpdateBlock(w,c,tool,false);

    static string? LuxuryUpdateBlock(ActionWitness w,CashPurchase c,J tool,bool shared)
    {
        var d=tool.P("Delivery");
        if(w.Delivery!=null || w.ExactReceiver<=tool.I("ProviderCallSequence") || tool.I("ProviderCallSequence")<1 ||
           tool.S("ErrorCode")!="" || tool.S("ReceiptId")=="" || !UniqueKeys(tool) || !UpperDigest(d.S("BodySha256")) ||
           !CashSiteClock(w,tool) || !DraftCancellationClock(tool,w.Before,w.After) ||
           new[]{"OrderText","MovementAlert","PanelAlert","ReadAlert","March"}.Any(k=>d.P(k).Known()) ||
           w.Body.Length>8192 || w.Body.Split("SUCCESS:",StringSplitOptions.None).Length!=2 ||
           (!shared && !StableTradeCities(w)) || w.Before.At("Economy.MoneyNetExact").D() is not decimal a ||
           w.After.At("Economy.MoneyNetExact").D() is not decimal b)return null;
        string head="SUCCESS: "+w.Primary.S("VerificationMessage");
        if(!w.Body.StartsWith(head,StringComparison.Ordinal))return null;
        var rest=w.Body[head.Length..];
        var rows=rest.Split('\n');
        if(rows.Length is <3 or >5 || rows[0]!="")return null;
        var estimates=shared?SharedLuxuryForecast(w,c,tool):DetailedTradeForecast(w,c.After,rows[2],true);
        if(string.IsNullOrEmpty(estimates) || rows[2]!=estimates)return null;
        var x=w.Before.P("Meta");var y=w.After.P("Meta");
        if(x.P("OwnFameExact").D() is not decimal left || y.P("OwnFameExact").D() is not decimal right ||
           left<0 || right<0 || x.P("OwnFame").D()!=left || y.P("OwnFame").D()!=right)return null;
        var update="- **Updated this turn** Money="+Number(c.After)+(left==right?"":", Fame="+Number(right));
        if(rows[1]!=update || EconomicUpdateLines(w,[update,estimates],a,b,true) is not {} body ||
           rest!="\n"+body || CashNotices(w,c,rest)=="Conflict")return null;
        return rest;
    }

    // The extra upgrade line requires the same wallet projection as the
    // producing host. A disagreement cannot negate a separate raw payment.
    static bool LuxuryReceiptProjection(J view)
    {
        var e=view.P("Economy");
        if(e.P("FixedPointScale").ValueKind!=JsonValueKind.Number ||
           !e.P("FixedPointScale").TryGetInt32(out int scale) || scale<=0)return false;
        bool Same(string field)=>e.P(field).ValueKind==JsonValueKind.Number &&
            e.P(field).TryGetSingle(out float shown) && float.IsFinite(shown) &&
            e.P(field+"Raw").ValueKind==JsonValueKind.Number && e.P(field+"Raw").TryGetInt32(out int raw) &&
            raw is not (int.MaxValue or int.MinValue) && e.P(field+"Exact").ValueKind==JsonValueKind.Number &&
            e.P(field+"Exact").TryGetDecimal(out decimal amount) && amount==raw/(decimal)scale && (float)amount==shown;
        return Same("MoneyStock") && Same("InfluenceStock");
    }

    static string LuxuryDistrictLine(CashSite s,LuxuryReading r,int tile,int width)=>
        $"District ({tile%width},{tile/width}) | Direct constructionId={s.Order.Construction} districtId={s.District} | "+
        $"Upgraded {PriorLuxury} -> {s.Order.Item} | {r.Key} produced access {Number(r.Produced)} -> {Number(r.Produced)}, "+
        $"total access {Number(r.Total)} -> {Number(r.Total)} | ";
}
