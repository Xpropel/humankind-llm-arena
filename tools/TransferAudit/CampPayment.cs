using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;
internal sealed partial class Trial
{
    // Require an exact match to the message the player received. A bank
    // update alone cannot identify which tile gained a district.
    static bool? CampBody(ActionWitness w,CampAsset c)
    {
        string text=w.Body.Replace("\r\n","\n");
        if(text.IndexOfAny(['\r','\u2028','\u2029'])>=0)return false;
        string[] lines=text.Split('\n');
        string lead=$"SUCCESS: Native completion confirmed for {c.Item} in settlement {c.Owner} using Influence. "+
            $"Native payment 0 Money, {Number(c.Price)} Influence.";
        if(lines[0]!=lead || text.Split("Native completion confirmed ").Length!=2 ||
            text.Split("Native payment ").Length!=2 || text.Contains("Completion payment "))return false;
        const string prefix="- **Updated this turn** ";
        var updates=lines.Where(x=>x.StartsWith(prefix,StringComparison.Ordinal)).ToArray();
        if(c.After!=c.Funds && (updates is not [var notice] ||
            !notice[prefix.Length..].Split(", ").Contains("Influence="+Number(c.After))))return false;
        if(text.Split("Influence=").Length!=(c.After==c.Funds?1:2))return false;
        string[] markers=["Own campId="," | Extension (","districtId=","Completed constructionId=","Observed influence "];
        if(!markers.Any(text.Contains))return null;
        string detail=$"Own campId={c.Owner} F{w.Before.P("Meta").I("SandboxFrame")} -> F{w.Frame} | "+
            $"Extension ({c.X},{c.Y}) {c.Item} districtId={c.District} | Completed constructionId={c.Construction} | "+
            $"Observed influence {Number(c.Funds)} -> {Number(c.After)}, money {Number(c.Money)} -> {Number(c.Cash)}.";
        return lines.Length>1 && lines[1]==detail && markers.All(k=>text.Split(k).Length==2);
    }

    void CheckCampPurchase(ActionWitness w)
    {
        void Record(string step,string key,bool ok,string? reason=null)=>CheckValue(step,w.T,w.Seat,w.Round,w.Frame,
            w.Kind+"."+key,"yes",ok?"yes":"no",reason);
        var x=CampOrder(w);
        Record("GameEffect","CampExtensionAndPayment",x!=null,x==null?"UnboundCampExtension":null);
        if(x==null)return;
        bool net=x.Funds-x.After==x.Price && x.Cash==x.Money;
        Record("PurchasePrice","CampNetChange",net,net?null:"SeparateNetChange");
        bool? full=CampBody(w,x);
        Record("PurchaseIdentity","CampChargeAndBalance",full!=false,w.Delivery);
        Record("FeedbackFacts","CampExtensionIdSiteAndBalances",full==true,w.Delivery??(full==null?"PaymentOnly":null));
    }

    // The passive channel samples the same camp, area, queue and both
    // balances. Tile and district identity are established by the processor
    // and viewer, not by this version of the independent sampling plug-in.
    static bool CampLedgerPair(ActionWitness w,CampAsset c,SimulationWitness a,SimulationWitness b)
    {
        bool Check(SimulationWitness s,J view,J town,decimal funds,decimal money)
        {
            var raw=s.Actual;var camp=Identified(raw,"Settlements",c.Owner);var q=camp.P("Construction");
            return s.Width==view.P("Meta").I("WorldWidth") && s.Height==view.P("Meta").I("WorldHeight") &&
                s.Scale==view.P("Economy").I("FixedPointScale") && raw.I("EconomicReadback")==1 && raw.I("RegionReadback")==1 &&
                camp.S("Status")=="Camp" && ExactSite(camp,town,s.Width,s.Height) &&
                camp.P("Land").B("ReverseLinks") && Areas(camp.P("Land"),"Territories",out var ids) &&
                ids.Length==1 && ids[0]==c.Territory &&
                q.I("Count")==0 && HasRows(q,"Items") && !q.List("Items").Any() &&
                NativeDecimal(raw.At("Balances.Money"),s.Scale)==money &&
                NativeDecimal(raw.At("Balances.Influence"),s.Scale)==funds;
        }
        return WitnessPair(a,b,w.T,w.Seat,w.Before.P("Meta").I("SandboxFrame"),w.Frame) &&
            Check(a,w.Before,c.Start,c.Funds,c.Money) && Check(b,w.After,c.End,c.After,c.Cash);
    }
    static TargetAssessment CampResult(ActionWitness w,SimulationWitness a,SimulationWitness b,Check[] rows)
    {
        if(rows.Count(r=>r.Seat==w.Seat && r.Turn==w.T && r.Round==w.Round && r.Frame==w.Frame && r.Stage=="GameEffect" &&
            r.Key==w.Kind+".CampExtensionAndPayment" && r.Status=="Match")!=1 || CampOrder(w) is not {} c)
            return Unread("UnboundCampAsset");
        if(a.Actual.I("EconomicReadback")!=1 || b.Actual.I("EconomicReadback")!=1 ||
            a.Actual.I("RegionReadback")!=1 || b.Actual.I("RegionReadback")!=1)return Unread("NoCampEconomyOrLand");
        if(!CampLedgerPair(w,c,a,b))return Observed(false,"CampRegionQueueOrBalance");
        if(c.Funds-c.After!=c.Price || c.Cash!=c.Money)return new("ContextOnly","SeparateCampNetChange");
        return Observed(true,"NativeCampRegionQueueAndFundsWithCompletionReceipt");
    }
}
