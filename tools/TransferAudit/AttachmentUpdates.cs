using System.Globalization;
using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    // Recover a single, fully delivered attachment surrounded by two separate
    // player updates. Do not attribute an earlier trade, a milestone, or city
    // changes to the attachment. Never use a later observation for the quote.
    static bool AttachmentWithUpdates(ActionWitness w,J tool,AttachmentLink link)
    {
        var d=tool.P("Delivery");var a=w.Before;var b=w.After;var p=w.Primary;
        if(w.Delivery!=null || w.ExactReceiver<=tool.I("ProviderCallSequence") || tool.I("ProviderCallSequence")<=0 ||
           !ExactOrderTool(tool.S("ToolName")) || tool.S("ToolName")!="attach_outpost" ||
           tool.S("ToolCallId")=="" || tool.S("ToolCallId")!=p.S("ActionId") ||
           !SuccessfulOrder(p) || p.I("OutcomeKind")!=1 || p.S("ActionType")!=w.Kind || p.S("OrderType")!=w.Order ||
           !UniqueKeys(p) || !UniqueKeys(d) || !DraftCancellationClock(tool,a,b) || d.P("OrderText").Known() ||
           d.P("MovementAlert").Known() || VerifiedBody(d,w.Body)!=w.Body ||
           link.Currency!="Influence" || link.Cost<=0 || w.Body.Contains('\r') ||
           !w.Body.StartsWith("- **Updated this turn** Money=",StringComparison.Ordinal) ||
           w.Body.Split("SUCCESS: ").Length!=2 || a.At("Meta.BridgeVersion").Value()!="0.6.20" ||
           a.At("Meta.BridgeVersion").Value()!=b.At("Meta.BridgeVersion").Value() ||
           !PositiveId(a.At("Meta.EmpireGuid").Value()) || !SameData(a.At("Meta.EmpireGuid"),b.At("Meta.EmpireGuid")) ||
           new[]{a,b}.Any(v=>v.At("Meta.WorldSeed").Known() || !v.P("Meta").B("IsAlive") ||
               v.At("Economy.FixedPointScale").D()!=1000 || !HasRows(v.P("Economy"),"MoneyBreakdown") ||
               v.List("Settlements").Any(c=>c.P("OwnerEmpireIndex").Known() && c.I("OwnerEmpireIndex")!=w.Seat)))return false;
        int start=a.At("Meta.SandboxFrame").GetInt32();
        var from=a.P("Economy");var to=b.P("Economy");
        if(PlayerCash(a) is not decimal cash || PlayerCash(b)!=cash || !Price39(from,"InfluenceStock",out var prior) ||
           !Price39(to,"InfluenceStock",out var paid) || prior-paid!=link.Cost ||
           NativeDecimal(from.P("InfluenceStockRaw"),1000)!=prior || NativeDecimal(to.P("InfluenceStockRaw"),1000)!=paid ||
           from.P("MoneyNetExact").D() is not decimal net || to.P("MoneyNetExact").D() is not decimal next ||
           OwnQueueForecast(a,w.T,w.Seat,start,cash) is not {Length:>0} forecast ||
           a.List("Settlements").Count()!=b.List("Settlements").Count()+1 ||
           b.List("Settlements").Any(c=>c.S("Status")!="City") ||
           a.List("Settlements").Where(c=>c.S("Status")!="City").ToArray() is not [var original] ||
           original.P("SettlementGuid").Value()!=link.Camp)return false;
        J Home(J v)=>v.List("Settlements").Single(x=>x.P("SettlementGuid").Value()==link.City);
        var old=Home(a);var town=Home(b);
        if(old.P("StabilityTarget").D() is not decimal low || town.P("StabilityTarget").D() is not decimal high ||
           BuyoutJobs(town) is not {Length:>0} jobs || BuyoutHeadAt(town,cash) is not {} queue ||
           ScopedProgress(w,false,true) is not {Length:>0} star)return false;
        string header="- **Updated this turn** Money="+Number(cash)+"\n"+forecast+"\n\n";
        string Amount(decimal n)=>n.ToString("0.0###########################",CultureInfo.InvariantCulture);
        string Percent(decimal n)=>n.ToString("0.###",CultureInfo.InvariantCulture);
        string receipt=$"Outpost {link.Camp} in territory {link.Area} joined city {link.City}. "+
            $"Stability target {Percent(low)} -> {Percent(high)}. Influence {Amount(prior)} -> {Amount(paid)}, "+
            $"Money {Amount(cash)} -> {Amount(cash)} (all balance changes)."+
            $" Attachment quote F{start} was {Number(link.Cost)} {link.Currency}. "+
            $"At F{w.Frame} the administrative center is ({link.CampTile%link.Width},{link.CampTile/link.Width}), "+
            $"city center ({link.CityTile%link.Width},{link.CityTile/link.Width})."+
            $" Later cityId={link.City} F{w.Frame} | {jobs}{queue}."+star;
        if(p.S("VerificationMessage")!=receipt)return false;
        string update="- **Updated this turn** Influence="+Number(paid);
        return EconomicUpdateLines(w,["SUCCESS: "+receipt,update],net,next,true) is {} complete &&
            w.Body==header+complete;
    }
}
