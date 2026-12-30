using System.Text.Json;
using System.Globalization;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    static int OfferSchema(J row)
    {
        bool tagged=row.P("ScienceOfferReadback").ValueKind!=JsonValueKind.Undefined;
        if(tagged && (row.I("ScienceOfferReadback")!=1 || EconomyVersion(row)!=1))return -1;
        foreach(var s in row.List("Seats")){
            J sim=s.P("Simulation");
            if(!sim.Known())continue;
            if(tagged?sim.I("ScienceOfferReadback")!=1 || sim.I("EconomicReadback")!=1 :
                sim.P("ScienceOfferReadback").ValueKind!=JsonValueKind.Undefined ||
                sim.P("ScienceOffers").ValueKind!=JsonValueKind.Undefined)return -1;
        }
        return tagged?1:0;
    }

    sealed record ResearchStep(string Item,int Era,decimal Prior,decimal Final,decimal Cost,bool Completed);
    sealed record ResearchGrant(J Offer,decimal Total,decimal Cash,decimal Influence,decimal Charge,decimal Remainder,
        ResearchStep[] Steps,int Starting,int Ending,decimal Initial=0);
    static string Amount39(decimal n)=>n.ToString("G29",CultureInfo.InvariantCulture);
    static bool Price39(J row,string name,out decimal amount){
        amount=row.P(name+"Exact").D()??-1;
        return amount is >=0 and <int.MaxValue && row.P(name).ValueKind==JsonValueKind.Number &&
            row.P(name).TryGetSingle(out float mirror) && float.IsFinite(mirror) && mirror==(float)amount;
    }
    static bool OfferKey(string id)=>id.Length==40 && id.StartsWith("osmosis:",StringComparison.Ordinal) &&
        id.Skip(8).All(x=>x is >='a' and <='f' or >='0' and <='9');
    static J[]? PlayerScience(J view,int turn,int seat,out J[] nodes,out decimal stock)
    {
        var v=view.P("Technology");var m=view.P("Meta");nodes=[];stock=-1;
        if(m.I("EmpireIndex")!=seat || m.I("Turn")!=turn || !m.B("IsAlive") || !HasRows(view,"UnavailableSections") ||
            view.List("UnavailableSections").Any() || v.I("QueueViewerEmpireIndex")!=seat || !v.B("QueueObserved") ||
            v.S("QueueSource")!="Simulation.TechnologyQueue" || v.S("ResearchStockSource")!="Simulation.TechnologyQueue.CurrentResourceStock" ||
            v.P("ResearchStockExact").D() is not decimal s || s is <0 or >=int.MaxValue || s!=v.P("CurrentResearchStock").D() ||
            !HasRows(v,"AllTechnologies") || !HasRows(v,"Queue"))return null;
        stock=s;nodes=v.List("AllTechnologies").ToArray();var list=v.List("Queue").ToArray();
        bool UniqueRows(J[] records)=>records.All(n=>MemoryName(n.S("DefinitionName"))) &&
            records.Select(n=>n.S("DefinitionName")).Distinct().Count()==records.Length;
        if(nodes.Length==0 || !UniqueRows(list) || !UniqueRows(nodes) ||
            nodes.Count(n=>n.S("State")=="Completed")!=v.I("CompletedCount") ||
            nodes.Count(n=>n.B("IsInQueue"))!=list.Length)return null;
        for(int i=0;i<list.Length;i++){
            var row=list[i];var n=nodes.SingleOrDefault(x=>x.S("DefinitionName")==row.S("DefinitionName"));
            if(row.I("QueueIndex")!=i || !n.B("IsInQueue") || row.I("EraIndex")!=n.I("EraIndex") || n.S("State")=="Completed" ||
                !Price39(row,"Cost",out var cost) || !Price39(row,"InvestedScience",out var spent) || spent>=cost ||
                !Price39(n,"Cost",out var price) || price!=cost || !Price39(n,"InvestedScience",out var used) || used!=spent)return null;
        }
        return list;
    }

    static ResearchGrant? GrantReading(ActionWitness w)
    {
        string id=w.Parameters.S("playerEventId");
        if(w.T<=0 || w.Seat<0 || w.Kind!="resolve_osmosis_event" || w.Order!="OrderDiscardCulturalOsmosisEvent" ||
            !SuccessfulOrder(w.Primary) || w.Primary.S("ActionType")!=w.Kind || w.Primary.S("OrderType")!=w.Order ||
            !OfferKey(id) || w.Args.S("eventId")!=id || w.Args.S("choice")!="discard" || w.Parameters.S("decision")!="discard" ||
            !UniqueKeys(w.Args) || !UniqueKeys(w.Parameters) || w.Args.EnumerateObject().Count()!=2 || w.Parameters.EnumerateObject().Count()!=2)return null;
        var a=w.Before.P("Meta");var b=w.After.P("Meta");
        if(new[]{"GameId","LoadId","BridgeVersion"}.Any(k=>a.S(k)=="" || b.S(k)!=a.S(k)) ||
            a.I("SandboxFrame")<0 || a.I("SandboxFrame")>=w.Frame || b.I("SandboxFrame")!=w.Frame ||
            a.I("SeatObservationSequence")<=0 || b.I("SeatObservationSequence")<=a.I("SeatObservationSequence"))return null;
        J[]? Offers(J frame){
            var section=frame.P("CultureAndCivics");
            if(!section.B("OsmosisListComplete") || !HasRows(section,"ActiveOsmosisEvents"))return null;
            var cards=section.List("ActiveOsmosisEvents").ToArray();
            if(cards.Select(x=>x.S("PlayerEventId")).Distinct().Count()!=cards.Length ||
                cards.Any(x=>!OfferKey(x.S("PlayerEventId")) || x.I("Receiver")!=w.Seat || x.P("PoolAllocationIndex").Known()))return null;
            return cards;
        }
        var inputs=Offers(w.Before);var outputs=Offers(w.After);
        if(inputs==null || outputs==null || inputs.Length!=outputs.Length+1 ||
            !inputs.Select(x=>x.S("PlayerEventId")).Where(x=>x!=id).Order().SequenceEqual(outputs.Select(x=>x.S("PlayerEventId")).Order()))return null;
        var q=inputs.SingleOrDefault(x=>x.S("PlayerEventId")==id);
        if(!q.B("IsChoice") || q.S("OsmosisType")!="TechnologyForSale" || !q.B("DiscardOrderValid") ||
            q.S("DiscardFailureFlags")!="None" || !MemoryName(q.S("ItemName")) || q.S("CivicChoiceName")!="" ||
            !Price39(q,"DiscardScienceBoost",out var grant) || grant<=0 || !Price39(q,"DiscardInfluenceCost",out var charge) ||
            q.I("TerritoryIndex")<0 || !PositiveId(q.P("SettlementGuid").Value()))return null;
        int scale=w.Before.P("Economy").I("FixedPointScale");
        foreach(var v in new[]{w.Before,w.After}){
            var economy=v.P("Economy");
            if(v.List("Settlements").Count(site=>site.P("SettlementGuid").Value()==q.P("SettlementGuid").Value() &&
                site.I("MainTerritoryIndex")==q.I("TerritoryIndex"))!=1 || economy.I("FixedPointScale")!=scale ||
                !Price39(economy,"MoneyStock",out var m) || !Price39(economy,"InfluenceStock",out var f) ||
                NativeDecimal(economy.P("MoneyStockRaw"),scale)!=m || NativeDecimal(economy.P("InfluenceStockRaw"),scale)!=f)return null;
        }
        decimal cash=w.Before.At("Economy.MoneyStockExact").GetDecimal(),influence=w.Before.At("Economy.InfluenceStockExact").GetDecimal();
        if(cash!=w.After.At("Economy.MoneyStockExact").D() || influence-w.After.At("Economy.InfluenceStockExact").D()!=charge)return null;
        var prior=PlayerScience(w.Before,w.T,w.Seat,out var start,out var oldStock);
        var final=PlayerScience(w.After,w.T,w.Seat,out var end,out var stock);
        if(prior==null || final==null || stock>grant+oldStock || stock>0 && final.Length>0 ||
            oldStock>0 && (prior.Length!=0 || final.Length!=0 || stock-oldStock!=grant ||
                !IdleResearchBalance(w,start,end)) ||
            !start.Any(n=>n.S("DefinitionName")==q.S("ItemName")) ||
            !start.Select(n=>n.S("DefinitionName")).Order().SequenceEqual(end.Select(n=>n.S("DefinitionName")).Order()))return null;
        int done=prior.Length-final.Length;
        if(done<0 || !prior.Skip(done).Select(n=>n.S("DefinitionName")).SequenceEqual(final.Select(n=>n.S("DefinitionName"))))return null;
        var completed=start.Where(n=>n.S("State")=="Completed").Concat(prior.Take(done)).Select(n=>n.S("DefinitionName")).Order();
        if(!completed.SequenceEqual(end.Where(n=>n.S("State")=="Completed").Select(n=>n.S("DefinitionName")).Order()))return null;
        // Independently spend the offered amount in order, not the displayed
        // completion count. A changed price or altered later row breaks it.
        var steps=new List<ResearchStep>();
        decimal available=grant;
        foreach(var row in prior){
            string name=row.S("DefinitionName");
            var node=end.Single(n=>n.S("DefinitionName")==name);
            decimal basis=row.P("InvestedScienceExact").GetDecimal(),limit=row.P("CostExact").GetDecimal();
            decimal chargeHere=Math.Min(limit-basis,available);available-=chargeHere;
            decimal value=basis+chargeHere;
            if(!Price39(node,"Cost",out var updated) || updated!=limit || !Price39(node,"InvestedScience",out var spent) ||
                spent!=value || (node.S("State")=="Completed")!=(spent==limit) ||
                node.P("IsInQueue").ValueKind!=(spent==limit?JsonValueKind.False:JsonValueKind.True))return null;
            steps.Add(new(name,row.I("EraIndex"),basis,value,limit,spent==limit));
        }
        return available+oldStock==stock?new(q,grant,cash,influence,charge,stock,steps.ToArray(),
            start.Count(n=>n.S("State")=="Completed"),end.Count(n=>n.S("State")=="Completed"),oldStock):null;
    }
    static bool IdleResearchBalance(ActionWitness w,J[] start,J[] end)
    {
        if(w.Before.At("Meta.CapturedAtUtc") is not {ValueKind:JsonValueKind.String} a || !a.TryGetDateTimeOffset(out var first) ||
            w.After.At("Meta.CapturedAtUtc") is not {ValueKind:JsonValueKind.String} b || !b.TryGetDateTimeOffset(out var last) || first>=last ||
            start.Select(x=>x.S("DefinitionName")).Distinct(StringComparer.OrdinalIgnoreCase).Count()!=start.Length)return false;
        foreach(var panel in new[]{w.Before.P("Technology"),w.After.P("Technology")})
            if(!HasRows(panel,"QueueConstraints") || panel.List("QueueConstraints").Any())return false;
        foreach(var old in start){
            var item=end.SingleOrDefault(x=>x.S("DefinitionName")==old.S("DefinitionName"));
            if(!item.Known() || old.I("EraIndex")!=item.I("EraIndex") || old.S("State")=="" ||
                old.S("State")!=item.S("State") || old.P("IsInQueue").ValueKind!=JsonValueKind.False ||
                item.P("IsInQueue").ValueKind!=JsonValueKind.False ||
                !Price39(old,"Cost",out var cost) || !Price39(item,"Cost",out var limit) || limit!=cost ||
                !Price39(old,"InvestedScience",out var from) || !Price39(item,"InvestedScience",out var to) || from!=to)return false;
        }
        return true;
    }

    static string ResearchBreakdown(ResearchGrant x)
    {
        var list=x.Steps.Where(n=>n.Final>n.Prior)
            .Select(n=>$"{n.Item} +{Amount39(n.Final-n.Prior)} ({Amount39(n.Prior)} -> {Amount39(n.Final)}/{Amount39(n.Cost)}{(n.Completed?" completed":"")})").ToArray();
        string details=list.Length>0?string.Join(", ",list):"none";
        return $" Discard quote +{Amount39(x.Total)} Science matches the observed research change. Queue allocations [{details}]. "+
            $"Unspent Science {Amount39(x.Initial)} -> {Amount39(x.Remainder)}.";
    }

    static string GrantMessage(ResearchGrant x,string body)
    {
        string line=body.Split('\n',2)[0].TrimEnd('\r');
        string label=$"SUCCESS: Cultural osmosis `TechnologyForSale`, `{x.Offer.S("ItemName")}`";
        string outcome=$" resolved via `discard`. Observed changes including concurrent actions. Money {Amount39(x.Cash)} → {Amount39(x.Cash)}, "+
            $"Influence {Amount39(x.Influence)} → {Amount39(x.Influence-x.Charge)}, completed technologies {x.Starting} → {x.Ending}.";
        if(new[]{"SUCCESS: Cultural osmosis ","completed technologies ","Queue allocations [","Discard quote +","Unspent Science "}
            .Any(k=>body.Split(k,StringSplitOptions.None).Length!=line.Split(k,StringSplitOptions.None).Length))return "Mismatch";
        if(line==label+" ``"+outcome || line==label+outcome)return "CompletionOnly";
        return line==label+outcome+ResearchBreakdown(x)?"Match":"Mismatch";
    }

    void CheckScienceGrant(ActionWitness w)
    {
        var data=GrantReading(w);
        CheckValue("GameEffect",w.T,w.Seat,w.Round,w.Frame,"Osmosis.ScienceAndPayment","exact",data==null?"":"exact",
            data==null?"UnboundResearchTransition":null);
        if(data==null)return;
        string state=GrantMessage(data,ActionBody(w.Body,w.Before,w.After,w.Seat));
        CheckValue("FeedbackFacts",w.T,w.Seat,w.Round,w.Frame,"Osmosis.CompletionsAndCost","exact",state!="Mismatch"?"exact":"wrong",w.Delivery);
        CheckValue("ScienceGrantFeedback",w.T,w.Seat,w.Round,w.Frame,"Osmosis.Distribution","complete",state=="Match"?"complete":"",
            w.Delivery??(state=="CompletionOnly"?state:null));
    }
    static TargetAssessment ScienceTransition(ActionWitness w,SimulationWitness first,SimulationWitness last)
    {
        var x=GrantReading(w);
        if(x==null || !WitnessPair(first,last,w.T,w.Seat,w.Before.P("Meta").I("SandboxFrame"),w.Frame))
            return Unread("NoBoundResearchChange");
        string Keys(SimulationWitness sample, bool before)
        {
            J s=sample.Actual;var q=s.P("Science");var cash=s.P("Balances");
            if(!HasRows(q,"Rows") || s.I("EconomicReadback")!=1 || q.I("Updated")<0 || q.I("Updated")>s.I("Frame"))
                return "Unavailable";
            if(NativeDecimal(cash.P("Money"),sample.Scale)!=x.Cash ||
                NativeDecimal(cash.P("Influence"),sample.Scale)!=(before?x.Influence:x.Influence-x.Charge) ||
                NativeDecimal(q.P("Stock"),sample.Scale)!=(before?x.Initial:x.Remainder))return "Mismatch";
            var actual=q.List("Rows").ToArray();var wanted=x.Steps.Where(n=>before || !n.Completed).ToArray();
            if(actual.Length!=wanted.Length || actual.Any(k=>k.I("Index")<0) ||
                actual.Select(k=>k.I("Index")).Distinct().Count()!=actual.Length)return "Mismatch";
            for(int i=0;i<wanted.Length;i++){
                var row=actual[i];var n=wanted[i];
                if(row.S("Definition")!=n.Item || row.I("EraIndex")!=n.Era ||
                    NativeDecimal(row.P("Invested"),sample.Scale)!=(before?n.Prior:n.Final) ||
                    NativeDecimal(row.P("Cost"),sample.Scale)!=n.Cost)return "Mismatch";
            }
            return "Match";
        }
        string a=Keys(first,true),b=Keys(last,false);
        if(a=="Mismatch" || b=="Mismatch")return Observed(false,"ResearchQueueOrCosts");
        if(a!="Match" || b!="Match")return Unread("MissingResearchSnapshot");
        if(!first.Actual.P("Science").List("Rows").Skip(x.Ending-x.Starting).Select(n=>n.I("Index")).SequenceEqual(
            last.Actual.P("Science").List("Rows").Select(n=>n.I("Index"))))return Observed(false,"ReplacedTechnologyRows");
        var item=x.Offer;
        if(first.Actual.I("ScienceOfferReadback")!=1 || last.Actual.I("ScienceOfferReadback")!=1)
            return new("ContextOnly","QueueAndBalancesWithoutOfferSample");
        J[]? Active(SimulationWitness s)
        {
            J readings=s.Actual.P("ScienceOffers");
            if(readings.I("Viewer")!=w.Seat || readings.I("Updated")<0 || readings.I("Updated")>s.Actual.I("Frame") ||
                !HasRows(readings,"VisibleChoices") || readings.List("VisibleChoices").Any(o=>o.I("Viewer")!=w.Seat))return null;
            return readings.List("VisibleChoices").Where(o=>o.P("Settlement").Value()==item.P("SettlementGuid").Value() &&
                o.S("Technology")==item.S("ItemName")).Take(2).ToArray();
        }
        if(Active(first) is not [var sale] || Active(last) is not {} after)return Unread("UnboundResearchOffer");
        return Observed(after.Length==0 && NativeDecimal(sale.P("Boost"),first.Scale)==x.Total &&
            NativeDecimal(sale.P("InfluenceCost"),first.Scale)==x.Charge &&
            NativeDecimal(sale.P("CashPrice"),first.Scale) is decimal money && money==item.P("AcceptMoneyCostExact").D() &&
            sale.S("Discard")==item.S("DiscardFailureFlags") && sale.S("Purchase")==item.S("AcceptFailureFlags"),
            "VisibleOfferQueueAndBalances");
    }
}
