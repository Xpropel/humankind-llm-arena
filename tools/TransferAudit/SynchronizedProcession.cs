using System.Globalization;
using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    // No native timed-status witness. Check the own status separately from
    // the independently observed amounts and the existing target assessment.
    TargetAssessment WithProcessionReading(ActionWitness w,J row,J tool,J pre,int receiver,TargetAssessment target)
    {
        if(w.Delivery=="LastBatch" && receiver==0 && ClosedProcession(w,row,tool,pre,target) is {} closed){
            var home=w.After.List("Settlements").Single(c=>c.P("SettlementGuid").Value()==closed.City);
            CheckValue("GameEffect",w.T,w.Seat,w.Round,w.Frame,w.Kind+".OwnRunning",
                "Status_Settlement_Procession",home.List("ActiveStatuses").Single().S("DefinitionName"));
            CheckValue("GameEffect",w.T,w.Seat,w.Round,w.Frame,w.Kind+".ObservedDebitEqualsQuote",
                Number(closed.Closing!.Quote),Number(closed.Before.Treasury-closed.After.Treasury));
            // No recipient. Neither a matching issue digest nor a later notebook is a returned tool message.
            return target with{ProcessionReadback=closed};
        }
        var observed=ProcessionReadings(w,row,tool,receiver,target);
        if(observed?.FirstLine is "FaithAligned" or "FaithAlignedWithFrames")
        {
            J Home(J view)=>view.List("Settlements").Single(x=>x.P("SettlementGuid").Value()==observed.City);
            var old=Home(w.Before).P("ProcessionAction");var active=Home(w.After).List("ActiveStatuses").Single();
            CheckValue("GameEffect",w.T,w.Seat,w.Round,w.Frame,w.Kind+".OwnStatus",
                old.S("StatusDefinitionName"),active.S("DefinitionName"));
            CheckValue("GameEffect",w.T,w.Seat,w.Round,w.Frame,w.Kind+".Payment",
                Number(old.P("MoneyCostExact").D()!.Value),Number(observed.Before.Treasury-observed.After.Treasury));
            CheckValue("FeedbackFacts",w.T,w.Seat,w.Round,w.Frame,w.Kind+".StatusAndObservedBalances","bound",
                observed.Receiver>tool.I("ProviderCallSequence") && VerifiedBody(tool.P("Delivery"),w.Body)==w.Body?"bound":"different");
        }
        else CompareEffects(w,tool,pre);
        return observed==null?target:target with{ProcessionReadback=observed};
    }

    static ProcessionObservation? SynchronizedProcession(ActionWitness w,J order,J tool,int receiver,
        string id,string name,ProcessionSide before,ProcessionSide after,int duration,J old,J current)
    {
        static bool Aligned(FaithReading m)=>m.Rows>0 && m.Total==m.Field && m.Field==m.Districts;
        if(w.ExactReceiver!=receiver || !Aligned(before.Faith) || !Aligned(after.Faith) || before.Faith.Total==after.Faith.Total ||
           old.List("ActiveStatuses").Any() || current.List("ActiveStatuses").Count()!=1 ||
           !UniqueKeys(w.Parameters) || w.Args.P("cityId").ValueKind!=JsonValueKind.String ||
           w.Parameters.P("settlementGuid").ValueKind!=JsonValueKind.String || !UniqueKeys(w.Primary) || w.Primary.I("OutcomeKind")!=1 || w.Primary.EnumerateObject().Any(x=>
              x.Value.Known() && (x.Name.StartsWith("Observed",StringComparison.Ordinal) ||
              x.Name.StartsWith("Submitted",StringComparison.Ordinal) || x.Name is "EngagementReceipt" or "PathResultStatus")) ||
           tool.At("Delivery.OrderText").Known() || tool.At("Delivery.MovementAlert").Known() ||
           w.Body.Contains('\r') || !HasRows(w.Before,"Settlements") || !HasRows(w.After,"Settlements"))return null;
        bool Exact(J view,J city,ProcessionSide side)
        {
            var e=view.P("Economy");var m=view.P("Meta");var offer=city.P("ProcessionAction");
            int scale=e.I("FixedPointScale");
            if(scale<=0 || !UniqueKeys(offer) || !UniqueKeys(city) || !UniqueKeys(m) || !UniqueKeys(e) ||
               city.P("OwnerEmpireIndex").Known() && city.I("OwnerEmpireIndex")!=w.Seat ||
               city.S("Status")!="City" || view.At("Map.ExploredHexTiles").ValueKind!=JsonValueKind.Array ||
               view.P("Map").List("ExploredHexTiles").Count(x=>x.I("Column")==city.I("Column") && x.I("Row")==city.I("Row"))!=1 ||
               view.List("Settlements").Any(s=>s.P("SettlementGuid").Value()!=id &&
                   s.List("AttachedTerritoryIndices").Any(k=>k.D()==city.I("MainTerritoryIndex"))) ||
               PlayerCash(view)!=side.Treasury ||
               NativeDecimal(e.P("InfluenceStockRaw"),scale)!=side.Influence ||
               !Price39(e,"MoneyStock",out var money) || money!=side.Treasury ||
               !Price39(e,"InfluenceStock",out var influence) || influence!=side.Influence ||
               !Price39(offer,"MoneyCost",out _) || !Price39(offer,"PopulationCost",out _) || !Price39(offer,"InfluenceCost",out _) ||
               city.P("StabilityTarget").ValueKind!=JsonValueKind.Number ||
               city.P("Population").ValueKind!=JsonValueKind.Number || !city.P("Population").TryGetSingle(out float pop) || pop!=(float)side.Population)return false;
            return city.P("StabilityTarget").D()==side.StabilityTarget &&
                decimal.Round(side.Faith.Total,3)==side.Faith.Total && decimal.Round(side.Treasury,3)==side.Treasury &&
                decimal.Round(side.StabilityTarget,3)==side.StabilityTarget;
        }
        if(!Exact(w.Before,old,before) || !Exact(w.After,current,after) ||
           DirectMoneyUpdates(w,id,after.Treasury) is not {Length:>0} tail)return null;

        string Signed(decimal n)=>n.ToString("+0.0##;-0.0##;0.0",CultureInfo.InvariantCulture);
        string Cash(decimal n)=>n.ToString("0.0##",CultureInfo.InvariantCulture);
        const string effect="Status_Settlement_Procession";
        string line=$"procession executed in **{name}** (`cityId={id}`) at T{w.T}. GainedStatus=[`{effect}` ({duration}/{duration}t)], "+
            $"Money=`{Cash(before.Treasury)} -> {Cash(after.Treasury)}`, Faith=`{Signed(before.Faith.Field)} -> {Signed(after.Faith.Field)}/t`, "+
            $"Stability target=`{Number(before.StabilityTarget)}% -> {Number(after.StabilityTarget)}%`.";
        string detail=$" F{before.Frame} -> F{after.Frame} | Faith/t matches the city total, city district field and sum of {after.Faith.Rows} shown district rows at both frames.";
        string first=w.Primary.S("VerificationMessage");
        if(first!=order.S("VerificationMessage") || first!=line && first!=line+detail ||
           w.Body!="SUCCESS: "+first+tail)return null;
        return new(id,before,after,duration,first==line?"FaithAligned":"FaithAlignedWithFrames",receiver);
    }
}
