using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;
internal sealed partial class Trial
{
    // Non-placed queue heads only. This is an InvestPopulation receipt.
    // Neither the subsequent price for the next item nor a census delta is a payment.
    sealed record PeopleBuilding(string City,string Item,string Id,int Paid,int Before,int After,
        decimal Cash,decimal Influence,J First,J Last);
    static bool PeopleBuildingOrder(ActionWitness w)=>w.Kind=="buyout_construction" &&
        w.Parameters.S("currency")=="Population" && w.Primary.P("ObservedBuyout").P("Project").ValueKind==JsonValueKind.Null &&
        w.Primary.P("ObservedBuyout").S("DefinitionName").StartsWith("Infrastructure_",StringComparison.Ordinal);
    static PeopleBuilding? ReadPeopleBuilding(ActionWitness w)
    {
        var t=w.Primary;var r=t.P("ObservedBuyout");var cmd=w.Parameters;
        string city=cmd.S("settlementGuid"),key=r.P("ConstructionId").Value(),name=r.S("DefinitionName");
        int paid=r.I("PopulationInvested");
        if(!PeopleBuildingOrder(w) || w.Order!="OrderBuyoutConstructionWithPopulationAt" || w.Round<1 ||
            !SuccessfulOrder(t) || !UniqueKeys(t) || t.I("OutcomeKind")!=1 || string.IsNullOrWhiteSpace(t.S("ActionId")) ||
            t.S("ActionId")!=r.S("ActionId") || t.S("OrderType")!=w.Order || t.S("ActionType")!=w.Kind || r.S("OrderType")!=w.Order ||
            r.I("Turn")!=w.T || r.I("ViewerEmpireIndex")!=w.Seat || !PositiveId(city) || !PositiveId(key) ||
            !MemoryName(name) || name=="Infrastructure_" || name.Any(c=>!char.IsAsciiLetterOrDigit(c) && c!='_') ||
            r.P("SettlementGuid").ValueKind!=JsonValueKind.Number || r.P("SettlementGuid").Value()!=city ||
            r.P("ConstructionId").ValueKind!=JsonValueKind.Number || w.Args.S("cityId")!=city || w.Args.S("mode")!="pop" ||
            paid is <=0 or int.MaxValue || !r.B("HasBeenBoughtOut") || !r.B("Completed") || r.S("FailureFlags")!="None" ||
            r.S("HasBeenBuyWith")!="Population" || new[]{"OrderCurrencyType","TileIndex","MoneyPaidExact","InfluencePaidExact",
                "CompletionMoneyPaidExact","CompletionPopulationInvestedExact"}.Any(k=>r.P(k).ValueKind!=JsonValueKind.Null))return null;
        var a=w.Before.P("Meta");var b=w.After.P("Meta");int scale=w.Before.P("Economy").I("FixedPointScale");
        if(!PositiveId(a.P("EmpireGuid").Value()) || !SameData(a.P("EmpireGuid"),b.P("EmpireGuid")) ||
            a.I("WorldWidth")!=b.I("WorldWidth") || a.I("WorldHeight")!=b.I("WorldHeight") || !IsReadyFlag(a,"WorldWrap") ||
            !SameData(a.P("WorldWrap"),b.P("WorldWrap")) || a.I("SandboxFrame")<0 || b.I("SandboxFrame")!=w.Frame ||
            a.I("SandboxFrame")>=w.Frame || a.I("SeatObservationSequence")<=0 || b.I("SeatObservationSequence")<=a.I("SeatObservationSequence") ||
            Stamp(a,"CapturedAtUtc") is not {} start || !(Stamp(b,"CapturedAtUtc")>start) ||
            OrderedState(w.Before,w.T,w.Seat,city) is not {} old || OrderedState(w.After,w.T,w.Seat,city) is not {} fresh ||
            old.Rows.Length!=fresh.Rows.Length+1 || !CashSelection(w.Args,cmd,old.Rows,name,key,null))return null;
        var head=old.Rows[0];var ui=head.P("Presentation");
        if(head.S("Category")!="SettlementImprovement" || head.S("FailureFlags")!="None" || head.P("BuyoutPopulationExact").D()!=paid ||
            head.P("BuyoutPopulationCost").D()!=paid || !ui.B("PopulationButtonVisible") || !ui.B("PopulationAllowed") ||
            !ui.B("PopulationAffordable") || ui.S("FailureFlags")!="None" || ui.P("Frozen").ValueKind!=JsonValueKind.False ||
            fresh.Rows.Any(x=>x.S("DefinitionName")==name || x.P("ConstructionId").Value()==key) ||
            !old.Rows.Skip(1).Zip(fresh.Rows).All(z=>SameQueueItem(z.First,z.Second,false) && z.First.S("Category")==z.Second.S("Category")))return null;
        (J Town,int People,decimal Cash,decimal Influence,string[] Names)? Read(J v){
            var m=v.P("Meta");var e=v.P("Economy");
            if(!UniqueKeys(m) || !UniqueKeys(e) || m.S("GameId")!=r.S("GameId") || m.S("LoadId")!=r.S("LoadId") ||
                m.S("BridgeVersion")!="0.6.20" || !m.B("IsAlive") || m.P("WorldSeed").ValueKind!=JsonValueKind.Null ||
                !HasRows(v,"UnavailableSections") || v.List("UnavailableSections").Any() || e.I("FixedPointScale")!=scale ||
                PlayerCash(v) is not decimal cash || NativeDecimal(e.P("InfluenceStockRaw"),scale) is not decimal influence ||
                influence!=e.P("InfluenceStockExact").D() || v.List("Settlements").Where(x=>x.P("SettlementGuid").Value()==city).ToArray() is not [var s] ||
                !UniqueKeys(s) || s.P("SettlementGuid").ValueKind!=JsonValueKind.Number || s.S("Status")!="City" ||
                !ExactSite(s,s,m.I("WorldWidth"),m.I("WorldHeight")) || !s.B("BuiltInfrastructuresObserved") || !HasRows(s,"BuiltInfrastructures") ||
                s.P("Population").D() is not decimal pop || pop<0 || pop>16777215 || decimal.Truncate(pop)!=pop ||
                s.At("LiveMeasures.ExactYields.Population").D()!=pop || s.P("QueuedPopulation").D()!=0 ||
                s.At("LiveMeasures.QueuedPopulation").D()!=0 || s.At("LiveMeasures.InvestedPopulation").D()!=0 ||
                BuyoutJobs(s) is not {Length:>0} || s.At("LiveMeasures.UnemployedPopulation").D() is not decimal idle ||
                idle<0 || idle!=pop-s.At("UiInputs.AssignedPopulation").D())return null;
            var names=s.List("BuiltInfrastructures").Select(x=>x.S("DefinitionName")).ToArray();
            if(!names.All(MemoryName) || names.Distinct(StringComparer.OrdinalIgnoreCase).Count()!=names.Length)return null;
            return (s,(int)pop,cash,influence,names);
        }
        if(Read(w.Before) is not {} left || Read(w.After) is not {} right || left.People-right.People!=paid ||
            left.Town.I("TileIndex")!=right.Town.I("TileIndex") || left.Cash!=right.Cash || left.Influence!=right.Influence ||
            left.Names.Contains(name) || !left.Names.Append(name).ToHashSet(StringComparer.Ordinal).SetEquals(right.Names))return null;
        return new(city,name,key,paid,left.People,right.People,left.Cash,left.Influence,left.Town,right.Town);
    }

    static string? BuildingHeader(ActionWitness w,PeopleBuilding p){
        if(BuyoutJobs(p.Last) is not {Length:>0} jobs || BuyoutHeadAt(p.Last,p.Cash) is not {} next)return null;
        return $"SUCCESS: Native completion confirmed for {p.Item} in settlement {p.City} using Population. "+
            $"Native payment {p.Paid} Population. Later cityId={p.City} F{w.Frame} | {jobs}{next}.";
    }
    static string BuildingDetail(ActionWitness w,PeopleBuilding p){
        var changes=new List<string>();
        foreach(var old in p.First.List("Workplaces")){
            string job=old.S("WorkplaceType");int a=old.I("AssignedPopulation");
            int b=p.Last.List("Workplaces").Single(x=>x.S("WorkplaceType")==job).I("AssignedPopulation");
            if(a!=b)changes.Add($"{job} {a} -> {b}");
        }
        var rows=p.Last.List("ConstructionQueue").ToArray();
        string next=rows.Length==0?"empty":rows[0].P("ConstructionId").Value();
        string jobs=changes.Count==0?"":" | Observed jobs "+string.Join(", ",changes);
        return $"Own cityId={p.City} F{w.Before.P("Meta").I("SandboxFrame")} -> F{w.Frame} | Added infrastructure {p.Item} | "+
            $"Completed constructionId={p.Id} | Queue {rows.Length+1} -> {rows.Length} next={next}{jobs} | Observed population {p.Before} -> {p.After}.";
    }

    // #135 has one ancillary Farmer update. It is an empire score, not the city's population.
    // Do not strip an arbitrary suffix, or infer the score from the payment.
    static string? BuildingStar(ActionWitness w)
    {
        var a=w.Before.P("EraAndCulture");var b=w.After.P("EraAndCulture");
        if(a.I("CurrentEraIndex")<=0 || a.I("CurrentEraIndex")!=b.I("CurrentEraIndex") ||
            a.I("EraStarsEarned")<0 || a.I("EraStarsEarned")!=b.I("EraStarsEarned") ||
            a.I("EraStarsRequired")<=0 || a.I("EraStarsRequired")!=b.I("EraStarsRequired") ||
            !HasRows(a,"EraStars") || !HasRows(b,"EraStars") || !UniqueKeys(a) || !UniqueKeys(b))return null;
        var old=a.List("EraStars").ToArray();var now=b.List("EraStars").ToArray();
        if(old.Length==0 || old.Length!=now.Length || old.Length>128 || old.Any(x=>!MemoryName(x.S("DefinitionName"))) ||
            old.Select(x=>x.S("DefinitionName")).Distinct(StringComparer.OrdinalIgnoreCase).Count()!=old.Length)return null;
        string result="";
        foreach(var prev in old){
            string id=prev.S("DefinitionName");
            if(now.Where(x=>x.S("DefinitionName")==id).ToArray() is not [var cur] || cur.S("Orientation")!=prev.S("Orientation") ||
                prev.I("MaxLevel")<1 || prev.I("MaxLevel")!=cur.I("MaxLevel") || prev.I("UnlockedLevel")<0 ||
                prev.I("UnlockedLevel")!=cur.I("UnlockedLevel") || prev.P("CurrentScoreExact").D() is not decimal left ||
                cur.P("CurrentScoreExact").D() is not decimal right)return null;
            if(left==right)continue;
            var label=cur.S("LocalizedName");int tier=cur.I("UnlockedLevel"),max=cur.I("MaxLevel");
            if(id!="Fame_EraStar_Farmer" || cur.S("Orientation")!="Farmer" || tier>=max || label.Length is <1 or >80 ||
                label.Any(c=>!char.IsLetter(c) && c!=' ') || label.Trim()!=label || label!=prev.S("LocalizedName") ||
                prev.P("NextThresholdExact").D() is not decimal goal || cur.P("NextThresholdExact").D()!=goal ||
                left<0 || right<0 || left>=goal || right>=goal || new[]{left,right,goal}.Any(z=>decimal.Round(z,3)!=z))return null;
            string orient=label.Contains("Farmer",StringComparison.OrdinalIgnoreCase)?"":" (Farmer)";
            result=$"- **[ERA STAR PROGRESS]**: {label}{orient} `{Number(left)} -> {Number(right)}/{Number(goal)}` "+
                $"(need `+{Number(goal-right)}` L{tier}/{max}) | EraStars=`{b.I("EraStarsEarned")}/{b.I("EraStarsRequired")}` "+
                "(live anytime via `view_panel(tab=\"cultures\")`).";
        }
        return result;
    }
    void CheckPeopleBuilding(ActionWitness w)
    {
        void Record(string stage,string field,bool ok,string? state=null)=>CheckValue(stage,w.T,w.Seat,w.Round,w.Frame,w.Kind+"."+field,"yes",ok?"yes":"no",state);
        var p=ReadPeopleBuilding(w);
        Record("GameEffect","PopulationPaymentQueueAndBuilding",p!=null,p==null?"UnboundPopulationBuilding":null);
        if(p==null)return;
        string text=w.Body.Replace("\r\n","\n");
        var lines=text.Split('\n');var star=BuildingStar(w);
        bool headline=BuildingHeader(w,p) is {} h && lines[0]==h;
        int suffix=star==""?0:1;
        bool bounded=headline && star!=null && (suffix==0 || lines[^1]==star);
        bool old=bounded && lines.Length==1+suffix;
        bool full=bounded && lines.Length==3+suffix && lines[1]==BuildingDetail(w,p) &&
            PurchaseRates(w,p.City,p.First,p.Last,true)==true;
        Record("PurchaseIdentity","BuildingPaymentJobsAndHead",headline,w.Delivery);
        string? missing=old?"Partial":headline && star==null?"NoBoundStarSuffix":null;
        Record("FeedbackFacts","BuildingQueueCensusJobsAndRates",full,w.Delivery??missing);
    }

    static TargetAssessment PeopleBuildingTarget(ActionWitness w,SimulationWitness a,SimulationWitness b,Check[] checks)
    {
        if(checks.Count(x=>x.Stage=="GameEffect" && x.Status=="Match" && x.Turn==w.T && x.Seat==w.Seat &&
                x.Round==w.Round && x.Frame==w.Frame && x.Key==w.Kind+".PopulationPaymentQueueAndBuilding")!=1 ||
            ReadPeopleBuilding(w) is not {} p || !WitnessPair(a,b,w.T,w.Seat,w.Before.P("Meta").I("SandboxFrame"),w.Frame) ||
            !(Stamp(b.Snapshot,"BeganUtc")>Stamp(w.Before.P("Meta"),"CapturedAtUtc")))return Unread("UnboundPeopleBuildingPair");
        return NativePeopleBuilding(w,a,b,p,false);
    }
    static TargetAssessment NativePeopleBuilding(ActionWitness w,SimulationWitness a,SimulationWitness b,PeopleBuilding p,bool direct)
    {
        bool? Side(SimulationWitness z,J v,J s,int count){
            var q=z.Snapshot;var m=v.P("Meta");var sim=z.Actual;
            if(q.I("DetailSchema")!=3 || q.I("Turn")!=w.T || q.I("Frame")!=z.Frame || q.I("One")!=z.Scale ||
                q.I("Tiles")!=(long)z.Width*z.Height || q.S("Game")!=m.S("GameId") || q.S("Load")!=m.S("LoadId") ||
                m.I("WorldWidth")!=z.Width || m.I("WorldHeight")!=z.Height || v.P("Economy").I("FixedPointScale")!=z.Scale ||
                Stamp(q,"BeganUtc") is not {} start || Stamp(q,"Utc") is not {} end || start>end || !(Stamp(m,"CapturedAtUtc")>=end) ||
                q.List("Seats").Where(x=>x.I("Seat")==w.Seat).ToArray() is not [var seat] ||
                seat.P("Simulation").ValueKind!=JsonValueKind.Object || !Digest(seat.P("Simulation").GetRawText()).Same(z.NativeSha256) ||
                !Digest(sim.GetRawText()).Same(z.NativeSha256) || !UniqueKeys(sim) ||
                sim.I("PopulationReadback")!=1 || sim.I("EconomicReadback")!=1 || sim.I("AssignmentReadback")!=1)return null;
            var city=Identified(sim,"Settlements",p.City);var queue=city.P("Construction");
            var jobs=city.P("Jobs");var output=city.P("Output");
            if(PopulationReading(v,sim,city,w.T,w.Seat,z.Frame,z.Scale) is not {} pop ||
                NativeDecimal(sim.At("Balances.Money"),z.Scale) is not decimal cash ||
                NativeDecimal(sim.At("Balances.Influence"),z.Scale) is not decimal influence ||
                AssignmentAt(city,true) is not {} actual || AssignmentAt(s,false) is not {} chosen ||
                !HasRows(queue,"Items") || queue.I("Count")<0 || jobs.I("Assigned")<0 ||
                NativeDecimal(jobs.P("Idle"),z.Scale) is not decimal idle || idle<0 || decimal.Truncate(idle)!=idle)return null;
            if(cash!=p.Cash || influence!=p.Influence || pop.Count!=count || pop.Held!=0 || pop.Invested!=0 ||
                pop.Unreserved!=pop.PlayerUnreserved || !actual.SameAs(chosen) || jobs.I("Assigned")!=s.At("UiInputs.AssignedPopulation").D() ||
                idle!=s.At("LiveMeasures.UnemployedPopulation").D() || jobs.I("Assigned")+idle!=count)return false;
            foreach(var slot in s.List("Workplaces")){
                string job=slot.S("WorkplaceType");
                if(NativeDecimal(jobs.P(job),z.Scale) is not decimal qty ||
                    NativeDecimal(jobs.P(job+"Slots"),z.Scale) is not decimal limit)return null;
                if(qty!=slot.I("AssignedPopulation") || limit!=slot.I("MaxSlots"))return false;
            }
            foreach(var (source,field) in new[]{("Growth","Growth.Net"),("Industry","ExactYields.Industry"),("StabilityTarget","ExactYields.StabilityTarget")}){
                if(NativeDecimal(output.P(source),z.Scale) is not decimal read || s.P("LiveMeasures").At(field).D() is not decimal shown)return null;
                if(read!=shown)return false;
            }
            var rows=queue.List("Items").ToArray();var projected=s.List("ConstructionQueue").ToArray();
            if(rows.Length!=queue.I("Count") || rows.Length!=projected.Length)return false;
            foreach(var (source,row) in rows.Zip(projected)){
                if(source.P("Id").ValueKind!=JsonValueKind.Number || !IsReadyFlag(source,"Shared") ||
                    NativeDecimal(source.P("Cost"),z.Scale) is not decimal cost || cost<0 ||
                    NativeDecimal(source.P("Invested"),z.Scale) is not decimal paid || paid<0 ||
                    row.P("ProductionCostExact").D() is not decimal observed || row.P("InvestedProductionExact").D() is not decimal invested)return null;
                if(source.B("Shared") || source.P("Id").Value()!=row.P("ConstructionId").Value() ||
                    source.S("Definition")!=row.S("DefinitionName") || !ExactQueueSite(source,row,z.Width,z.Height) ||
                    cost!=observed || paid!=invested)return false;
            }
            return true;
        }
        var before=Side(a,w.Before,p.First,p.Before);var after=Side(b,w.After,p.Last,p.After);
        if(before==false || after==false)return Observed(false,"NativeBuildingCensusJobsQueueOrCash");
        if(before==null || after==null)return Unread("IncompleteBuildingCensusJobsOrQueue");
        // The sample has no built-infrastructure inventory. Only the processor
        // and the city's two observed inventories corroborate the asset itself.
        return Observed(true,direct?"NativeCensusJobsAndRetainedQueueWithDirectBuildingReceipt":
            "NativePopulationJobsAndQueueWithBuildingReceipt");
    }
}
