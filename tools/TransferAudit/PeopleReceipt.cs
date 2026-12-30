using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    static bool? PeopleReceipt(ActionWitness w,PeopleExtension p)
    {
        var body=w.Body.Replace("\r\n","\n");
        if(body.IndexOfAny(['\r','\u2028','\u2029'])>=0 || BuyoutJobs(p.Last) is not {Length:>0} jobs ||
            BuyoutHeadAt(p.Last,p.Money) is not {} next)return false;
        var lines=body.Split('\n');
        string headline=$"SUCCESS: Native completion confirmed for {p.Item} in settlement {p.City} using Population. "+
            $"Native payment {p.Paid} Population. Later cityId={p.City} F{w.Frame} | {jobs}{next}.";
        string[] reserved=["Native completion confirmed ","Native payment ","Completion payment ","Later cityId=",
            "Jobs assigned/slots ","Head [","Queue empty","MoneyPrice=","MoneyAffordable=","PopulationPrice=",
            "PopulationAffordable=","InfluencePrice=","InfluenceAffordable=","Treasury="," Flags="," Frozen="];
        if(lines[0]!=headline || reserved.Any(key=>body.Split(key).Length!=headline.Split(key).Length))return false;
        string[] markers=["Own cityId=","Converted exploitation (","New district (","districtId=","Completed constructionId=",
            " | Queue "," next=","Observed population "];
        if(!markers.Any(key=>lines.Skip(1).Any(line=>line.Contains(key,StringComparison.Ordinal))))
            return PurchaseRates(w,p.City,p.First,p.Last,false)==null?null:false;
        int width=w.Before.P("Meta").I("WorldWidth");
        var queue=p.Last.List("ConstructionQueue").ToArray();
        string following=queue.Length==0?"empty":queue[0].P("ConstructionId").Value();
        string label=p.Converted?"Converted exploitation":"New district";
        string detail=$"Own cityId={p.City} F{w.Before.P("Meta").I("SandboxFrame")} -> F{w.Frame} | "+
            $"{label} ({p.Tile%width},{p.Tile/width}) {p.Item} districtId={p.District} | "+
            $"Completed constructionId={p.Key} | Queue {queue.Length+1} -> {queue.Length} next={following} | "+
            $"Observed population {p.Before} -> {p.After}.";
        if(lines.Length<2 || lines[1]!=detail || markers.Any(key=>body.Split(key).Length!=(headline+"\n"+detail).Split(key).Length))
            return false;
        return PurchaseRates(w,p.City,p.First,p.Last,true);
    }

    void CheckPeopleExtension(ActionWitness w)
    {
        void Record(string stage,string name,bool ok,string? reason=null)=>CheckValue(stage,w.T,w.Seat,w.Round,w.Frame,
            w.Kind+"."+name,"yes",ok?"yes":"no",reason);
        var p=ReadPeopleExtension(w);
        Record("GameEffect","CensusQueueAndExtension",p!=null,p==null?"UnboundPopulationExtension":null);
        if(p==null)return;
        bool? body=PeopleReceipt(w,p);
        Record("PurchaseIdentity","ExtensionPaymentJobsAndHead",body!=false,w.Delivery);
        Record("FeedbackFacts","ExtensionSiteCensusAndRates",body==true,w.Delivery??(body==null?"Partial":null));
    }

    static bool NativePeopleOrder(ActionWitness w,PeopleExtension p,SimulationWitness a,SimulationWitness b)
    {
        bool Read(SimulationWitness s,J view,J town,int count)
        {
            var r=s.Actual;var own=Identified(r,"Settlements",p.City);var q=own.P("Construction");
            var items=q.List("Items").ToArray();var actual=town.List("ConstructionQueue").ToArray();
            if(s.Width!=view.P("Meta").I("WorldWidth") || s.Height!=view.P("Meta").I("WorldHeight") ||
                s.Scale!=view.P("Economy").I("FixedPointScale") ||
                NativeDecimal(r.At("Balances.Money"),s.Scale)!=p.Money ||
                NativeDecimal(r.At("Balances.Influence"),s.Scale)!=p.Influence ||
                PopulationReading(view,r,own,w.T,w.Seat,s.Frame,s.Scale) is not {} pair ||
                pair.Count!=count || pair.Held!=0 || pair.Invested!=0 || pair.Unreserved!=pair.PlayerUnreserved ||
                !HasRows(q,"Items") || q.I("Count")!=items.Length || items.Length!=actual.Length)return false;
            return items.Zip(actual).All(z=>z.First.P("Id").Value()==z.Second.P("ConstructionId").Value() &&
                z.First.S("Definition")==z.Second.S("DefinitionName") && ExactQueueSite(z.First,z.Second,s.Width,s.Height));
        }
        return WitnessPair(a,b,w.T,w.Seat,w.Before.P("Meta").I("SandboxFrame"),w.Frame) &&
            Read(a,w.Before,p.First,p.Before) && Read(b,w.After,p.Last,p.After);
    }
    static TargetAssessment PeopleTarget(ActionWitness w,SimulationWitness a,SimulationWitness b,Check[] rows)
    {
        if(rows.Count(x=>x.Stage=="GameEffect" && x.Status=="Match" && x.Turn==w.T && x.Seat==w.Seat &&
            x.Round==w.Round && x.Frame==w.Frame && x.Key==w.Kind+".CensusQueueAndExtension")!=1 ||
            ReadPeopleExtension(w) is not {} p)return Unread("UnboundPopulationExtension");
        if(a.Actual.I("PopulationReadback")!=1 || b.Actual.I("PopulationReadback")!=1 ||
            a.Actual.I("EconomicReadback")!=1 || b.Actual.I("EconomicReadback")!=1)
            return Unread("NoExtensionCensusOrEconomy");
        return Observed(NativePeopleOrder(w,p,a,b),"NativeCensusQueueAndBalancesWithExtensionReceipt");
    }
}
