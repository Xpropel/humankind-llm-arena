using J=System.Text.Json.JsonElement;
using System.Text.Json;
using static Source;

internal sealed partial class Trial
{
    // Queued, single-currency, untargeted food only. Never reinterpret a
    // repeatable as a building, a unit, a shared project or a second debit.
    static bool FoodBuyout(ActionWitness w)=>w.Kind=="buyout_construction" &&
        w.Primary.At("ObservedBuyout.DefinitionName").Value()=="Repeatable_Food";
    sealed record FoodReading(decimal Meal,decimal Growth,decimal Stock,int Pop,decimal Influence);
    static FoodReading? ReadFood(J view,J city)
    {
        var live=city.P("LiveMeasures");var e=view.P("Economy");
        if(!UniqueKeys(city) || !UniqueKeys(e) || !view.P("Meta").B("IsAlive") ||
            !HasRows(view,"UnavailableSections") || view.List("UnavailableSections").Any() ||
            city.P("OwnerEmpireIndex").Known() && city.I("OwnerEmpireIndex")!=view.P("Meta").I("EmpireIndex") ||
            live.At("ExactYields.FoodProduced").D() is not decimal meal || meal<0 ||
            live.At("Growth.Net").D() is not decimal growth || live.At("Growth.Stock").D() is not decimal stock ||
            live.At("ExactYields.Population").D() is not decimal pop || pop<0 || pop>=int.MaxValue || decimal.Truncate(pop)!=pop ||
            NativeDecimal(e.P("InfluenceStockRaw"),e.I("FixedPointScale")) is not decimal influence ||
            e.P("InfluenceStockExact").D()!=influence)return null;
        return new(meal,growth,stock,(int)pop,influence);
    }
    static bool FoodAsset(ActionWitness w,CashPurchase c)
    {
        var proof=w.Primary.P("ObservedBuyout");
        if(!FoodBuyout(w) || c.Item!="Repeatable_Food" || !c.Queued || c.Tile.HasValue || c.Influence.HasValue ||
            c.Paid<=0 || c.After<0 || c.Before-c.After!=c.Paid || !UniqueKeys(proof) ||
            w.Primary.I("OutcomeKind")!=1 || !UniqueKeys(w.Primary) ||
            new[]{"InfluencePaidExact","PopulationInvested","CompletionMoneyPaidExact","CompletionPopulationInvestedExact","Project","TileIndex"}
                .Any(key=>proof.P(key).ValueKind!=JsonValueKind.Null) ||
            w.Before.At("Meta.SeatObservationSequence").D() is not >0 ||
            w.After.At("Meta.SeatObservationSequence").D() is not decimal next ||
            next<=w.Before.At("Meta.SeatObservationSequence").D() ||
            w.Args.P("x").ValueKind!=JsonValueKind.Undefined || w.Args.P("y").ValueKind!=JsonValueKind.Undefined ||
            w.Before.At("Economy.FixedPointScale").D()!=w.After.At("Economy.FixedPointScale").D() ||
            ReadFood(w.Before,c.First) is not {} left || ReadFood(w.After,c.Last) is not {} right ||
            right.Pop!=left.Pop || right.Stock!=left.Stock || right.Influence!=left.Influence ||
            right.Meal<=left.Meal || right.Growth<=left.Growth)return false;
        var head=c.First.List("ConstructionQueue").First();
        if(head.S("Category")!="Repeatable" || head.S("FailureFlags")!="None" ||
            !head.P("Presentation").B("MoneyAllowed") || !head.P("Presentation").B("MoneyAffordable") ||
            head.At("Presentation.Frozen").ValueKind!=JsonValueKind.False || head.At("Presentation.FailureFlags").Value()!="None" ||
            head.P("BuyoutMoneyExact").D()!=c.Paid || head.P("BuyoutMoneyCost").D()!=c.Paid ||
            new[]{"TargetColumn","TargetRow","TargetTileIndex"}.Any(k=>head.P(k).D()!=-1) ||
            c.First.List("ConstructionQueue").Count(x=>x.S("DefinitionName")==c.Item)!=1)return false;
        // Empty pre-status arrays can result from an unavailable game reader.
        // Only assert a positively observed current status and actual deltas.
        if(!HasRows(c.First,"ActiveStatuses") ||
            c.Last.List("ActiveStatuses").ToArray() is not [var status] ||
            status.S("DefinitionName")!="Status_City_RepeatableFood" ||
            status.S("CategoryName")!="StatusCategory_City_RepeatableFood" ||
            status.S("State")!="Running" || status.I("TurnWhenApplied")!=w.T ||
            status.I("InitialDuration") is <=0 or int.MaxValue || status.I("RemainingTurns")!=status.I("InitialDuration"))return false;
        return !c.First.List("ActiveStatuses").Any() || TimedFoodPrior(w,c,status);
    }

    // A forecast is a separate quote for another queue head. It must never
    // be counted as part of the payment, even when the stock is sufficient.
    static string? FoodForecast(ActionWitness w,decimal funds)=>
        OwnQueueForecast(w.After,w.T,w.Seat,w.Frame,funds);
    static string? OwnQueueForecast(J view,int turn,int seat,int frame,decimal funds)
    {
        var prices=new List<string>();
        foreach(var city in view.List("Settlements")){
            if(city.S("Status")!="City" || !city.B("IsAbleToProduce"))continue;
            string id=city.P("SettlementGuid").Value();
            if(OrderedState(view,turn,seat,id) is not {} state)return null;
            if(state.Rows.Length==0)continue;
            var q=state.Rows[0];var ui=q.P("Presentation");
            if(q.S("Category")=="EmpireWideConstructionParticipation" || !ui.B("MoneyAllowed") ||
                ui.P("Frozen").ValueKind!=JsonValueKind.False || ui.S("FailureFlags")!="None" || q.S("FailureFlags")!="None")continue;
            if(q.P("BuyoutMoneyExact").D() is not decimal cost || cost<0 || cost>=int.MaxValue ||
                cost!=q.P("BuyoutMoneyCost").D() || ui.P("MoneyAffordable").ValueKind!=(funds>=cost?JsonValueKind.True:JsonValueKind.False))return null;
            string side=funds>=cost?Number(funds-cost)+" left":"short "+Number(cost-funds);
            prices.Add($"cityId={id} constructionId={q.P("ConstructionId").Value()} cost {Number(cost)}, {side}");
        }
        if(prices.Count>3)return null;
        if(prices.Count==0)return "";
        return $"- Buyout estimates F{frame}, each from {Number(funds)} Money | "+string.Join(" | ",prices);
    }
    static bool FoodReceipt(ActionWitness w,CashPurchase c)
    {
        if(w.Delivery!=null || !PurchaseText(w.Body,c,w.Frame) ||
            !OnlyTreasury(w.Body,c,w.Before.At("Meta.SandboxFrame").GetInt32(),w.Frame) ||
            ReadFood(w.Before,c.First) is not {} x || ReadFood(w.After,c.Last) is not {} y)return false;
        var lines=w.Body.Split('\n');
        var estimate=FoodForecast(w,c.After) ?? (lines.Length==5 ? DetailedTradeForecast(w,c.After,lines[3],true) : null) ??
            LateCityQueueForecast(w.After,w.T,w.Seat,w.Frame,c.After,true);
        return estimate!=null && lines.Length==(estimate.Length==0?4:5) && lines[2]=="- **Updated this turn** Money="+Number(c.After) &&
            (estimate.Length==0 || lines[3]==estimate) && BuyoutCityShifts(w,c.City,x.Pop,y.Pop,foodOnly:true);
    }
    void CheckFoodPurchase(ActionWitness w,CashPurchase c,J row,J tool,int slot,int count)
    {
        bool renewal=c.First.List("ActiveStatuses").Any();
        bool effect=FoodAsset(w,c) && (!renewal || TimedFoodOrder(w,row,tool,slot,count));
        // Preserve the original unsupported state outside this positive rule.
        CheckValue("GameEffect",w.T,w.Seat,w.Round,w.Frame,w.Kind+".Asset","yes",effect?"yes":"",
            effect?null:"UnsupportedAsset");
        if(!effect)return;
        CheckValue("PurchasePrice",w.T,w.Seat,w.Round,w.Frame,w.Kind+".PreOrderQuote",
            Number(c.Paid),Number(c.First.List("ConstructionQueue").First().P("BuyoutMoneyExact").D()!.Value));
        CheckValue("PurchasePrice",w.T,w.Seat,w.Round,w.Frame,w.Kind+".NetChange",Number(c.Paid),Number(c.Before-c.After));
        bool detailed=CompleteFoodReceipt(w,c);
        bool sent=detailed || FoodReceipt(w,c);
        bool packet=!renewal || !sent || TimedFoodPacket(w,row,tool,detailed);
        if(!packet)sent=detailed=false;
        CheckValue("FeedbackFacts",w.T,w.Seat,w.Round,w.Frame,w.Kind+".FoodPaymentHeadBalanceAndGrowth","yes",sent?"yes":"no",
            w.Delivery??(packet?null:"UnboundFoodReceipt"));
        CheckValue("PurchaseDetail",w.T,w.Seat,w.Round,w.Frame,w.Kind+".StatusDurationAndGrossOutput","yes",detailed?"yes":"",
            w.Delivery??(detailed?null:sent?"GrowthOnly":"Unverified"));
    }
    static TargetAssessment FoodPurchaseTarget(ActionWitness w,SimulationWitness a,SimulationWitness b,Check[] checks)
    {
        bool Bound(string key)=>checks.Where(q=>q.Stage=="GameEffect" && q.Key==w.Kind+"."+key &&
            q.Seat==w.Seat && q.Turn==w.T && q.Round==w.Round && q.Frame==w.Frame).ToArray() is [{Status:"Match"}];
        if(!Bound("Asset") || !Bound("SelectedPaymentAndQueue") || CashEvidence(w,w.Primary) is not {} c || !FoodAsset(w,c) ||
            !WitnessPair(a,b,w.T,w.Seat,w.Before.At("Meta.SandboxFrame").GetInt32(),w.Frame))return Unread("NoBoundFoodPurchase");
        if(c.First.List("ActiveStatuses").Any() && !TimedFoodNative(w,c,a,b))return Unread("UnboundFoodRenewalClock");
        bool Complete(SimulationWitness sim)
        {
            var s=sim.Actual;var town=Identified(s,"Settlements",c.City);
            var queue=town.P("Construction");
            return s.I("EconomicReadback")==1 && town.I("Updated")>=0 && HasRows(queue,"Items") &&
                new[]{"Money","Influence"}.All(k=>NativeDecimal(s.P("Balances").P(k),sim.Scale)!=null) &&
                new[]{"FoodProduced","Growth","Stock","Population"}.All(k=>NativeDecimal(town.P("Output").P(k),sim.Scale)!=null) &&
                queue.List("Items").All(r=>r.P("Shared").ValueKind==JsonValueKind.True ||
                    r.P("Shared").ValueKind==JsonValueKind.False && NativeDecimal(r.P("Cost"),sim.Scale)!=null &&
                    NativeDecimal(r.P("Invested"),sim.Scale)!=null);
        }
        if(!Complete(a) || !Complete(b))return Unread("IncompleteFoodEconomy");
        bool Same(SimulationWitness sim,J view,J site,decimal money)
        {
            var s=sim.Actual;var town=Identified(s,"Settlements",c.City);var raw=town.P("Output");
            if(!UniqueKeys(town) || !UniqueKeys(s.P("Balances")) || s.I("EconomicReadback")!=1 ||
                town.I("Updated")<0 || town.I("Updated")>s.I("Frame") ||
                view.At("Economy.FixedPointScale").D()!=sim.Scale || view.At("Meta.WorldWidth").D()!=sim.Width ||
                view.At("Meta.WorldHeight").D()!=sim.Height || town.S("Status")!="City" ||
                !ExactSite(town,site,sim.Width,sim.Height) || ReadFood(view,site) is not {} expected ||
                NativeDecimal(s.At("Balances.Money"),sim.Scale)!=money || NativeDecimal(s.At("Balances.Influence"),sim.Scale)!=expected.Influence ||
                NativeDecimal(raw.P("FoodProduced"),sim.Scale)!=expected.Meal || NativeDecimal(raw.P("Growth"),sim.Scale)!=expected.Growth ||
                NativeDecimal(raw.P("Stock"),sim.Scale)!=expected.Stock || NativeDecimal(raw.P("Population"),sim.Scale)!=expected.Pop)return false;
            var queue=town.P("Construction");var rows=queue.List("Items").ToArray();var ordered=site.List("ConstructionQueue").ToArray();
            if(!HasRows(queue,"Items") || queue.I("Count")!=rows.Length || rows.Length!=ordered.Length)return false;
            for(int i=0;i<rows.Length;i++){
                var r=rows[i];var item=ordered[i];bool shared=item.S("Category")=="EmpireWideConstructionParticipation";
                if(r.P("Id").Value()!=item.P("ConstructionId").Value() || r.S("Definition")!=item.S("DefinitionName") ||
                    !ExactQueueSite(r,item,sim.Width,sim.Height) || r.P("Shared").ValueKind!=(shared?JsonValueKind.True:JsonValueKind.False))return false;
                if(shared)continue; // Local city pool and project totals are different channels.
                if(NativeDecimal(r.P("Cost"),sim.Scale) is not decimal cost || cost<0 || cost!=item.P("ProductionCostExact").D() ||
                    NativeDecimal(r.P("Invested"),sim.Scale) is not decimal spent || spent<0 || spent!=item.P("InvestedProductionExact").D())return false;
            }
            return true;
        }
        // Status name and duration were not sampled by EngineSample34.
        return Observed(Same(a,w.Before,c.First,c.Before) && Same(b,w.After,c.Last,c.After),
            "NativeMoneyQueueFoodOutputAndGrowth");
    }
}
