using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    // A response can be reconstructed using the endpoints without claiming that
    // there was no intervening observation, or attributing macro changes to an order.
    static bool KnownDepositEconomy(ActionWitness w,string message,decimal influence)
    {
        var old=w.Before.List("Settlements").ToArray();var latest=w.After.List("Settlements").ToArray();
        var ids=new HashSet<string>();var tiles=new HashSet<int>();var names=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var m=w.Before.P("Meta");
        bool Fixed(J j)=>j.ValueKind==JsonValueKind.Number && j.D() is decimal n &&
            n>int.MinValue/1000m && n<int.MaxValue/1000m && decimal.Round(n,3)==n;
        foreach(var v in new[]{w.Before,w.After})
            if(!Fixed(v.At("Economy.MoneyNetExact")) || !Fixed(v.At("Economy.ResearchNetExact")))return false;
        if(old.Length==0 || old.Length!=latest.Length)return false;
        foreach(var y in latest){
            string id=y.P("SettlementGuid").Value(),name=y.S("Name");
            if(!ids.Add(id) || !tiles.Add(y.I("TileIndex")) || !names.Add(name) || ShiftCityName(name)==null ||
               old.Where(z=>z.P("SettlementGuid").Value()==id).Take(2).ToArray() is not [var x] ||
               x.S("Status")!="City" || y.S("Status")!="City" || x.S("Name")!=name ||
               !ExactSite(x,y,m.I("WorldWidth"),m.I("WorldHeight")))return false;
            foreach(var key in new[]{"ExactYields.Population","Growth.Net","ExactYields.Industry","ExactYields.StabilityTarget"}){
                var a=x.P("LiveMeasures").At(key);var b=y.P("LiveMeasures").At(key);
                if(!Fixed(a) || !Fixed(b) || key!="Growth.Net" && a.D()!=b.D() ||
                   key=="ExactYields.Population" && (a.D()<0 || a.D()%1!=0) ||
                   key=="ExactYields.StabilityTarget" && a.D() is <0 or >100)return false;
            }
        }
        return w.Before.At("Economy.MoneyNetExact").D() is decimal net && w.After.At("Economy.MoneyNetExact").D() is decimal next &&
            EconomicUpdateLines(w,["SUCCESS: "+message,"- **Updated this turn** Influence="+Number(influence)],net,next,true)==w.Body;
    }

    void CheckKnownInvestor(ActionWitness w,InvestorChange c,J row,J tool)
    {
        CheckValue("GameEffect",w.T,w.Seat,w.Round,w.Frame,OwnDepositKey,"bound","bound");
        var d=tool.P("Delivery");
        bool bound=w.Delivery==null && w.Phase==1 && tool.I("ProviderCallSequence")>0 &&
            w.ExactReceiver>tool.I("ProviderCallSequence") && QueueReceiptKey(tool.S("ReceiptId")) &&
            UniqueKeys(tool) && new[]{"OrderText","ReadAlert","PanelAlert","MovementAlert"}.All(k=>!d.P(k).Known()) &&
            w.Body.IndexOfAny(['\r','\u2028','\u2029'])<0 && VerifiedBody(d,w.Body)==w.Body;
        string status=w.Delivery??"UnboundInvestorNotices";
        if(bound && DirectDistrictStars(w) is {Length:>0} stars && InvestorReadingsText(w,c) is {Length:>0} readings){
            string first=InvestorBuildLine(c);
            string message=w.Primary.S("VerificationMessage");
            var notice=w.After.At("EraAndCulture.PowerInvestor.ThresholdExact").D() is decimal limit?
                FormattableString.Invariant($" F{w.Frame} Power Investor meter 0/{limit:G29} (ActionNotReady). No tile is ready. Recheck before investing again."):"";
            bool legacy=message==first+stars;
            bool current=notice.Length!=0 && message==first+FormattableString.Invariant(
                $" At F{w.Before.P("Meta").I("SandboxFrame")} the tile was fogged. Your deposit showed no extractor.")+
                readings+notice+stars;
            if((legacy || current) && row.S("VerificationMessage")==message && KnownDepositEconomy(w,message,c.After.Influence)){
                status="Match";
                CheckValue("InvestorDetail",w.T,w.Seat,w.Round,w.Frame,
                    legacy?"LegacyQuoteAndAfterListing":"KnownDepositAndAccessReadings","bound","bound");
                if(current)CheckValue("InvestorPostUse",w.T,w.Seat,w.Round,w.Frame,"ActionNotReadyAtReturn","bound","bound");
            }
        }
        CheckValue("FeedbackFacts",w.T,w.Seat,w.Round,w.Frame,"PowerInvestor.SiteUsesQuoteMoneyAndInfluence",
            "bound",status=="Match"?"bound":"",status);
    }
}
