using System.Text.Json;
using System.Text.RegularExpressions;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    // A participation in a shared project has no city-local placement. Bind
    // the asset to the parent and the charge to the native buyout receipt.
    sealed record PopulationProject(string City,string Id,string Part,string Name,int Tile,string District,int Paid,
        int Before,int After,decimal Cash,decimal Influence,decimal Cost,decimal Invested,J First,J Last);
    static bool IsPopulationProject(ActionWitness w)=>w.Kind=="buyout_construction" &&
        w.Parameters.S("currency")=="Population" && w.Primary.At("ObservedBuyout.Project").Known();
    static PopulationProject? ReadPopulationProject(ActionWitness w)
    {
        var ticket=w.Primary;var tag=ticket.P("ObservedBuyout");var project=tag.P("Project");
        var m=w.Before.P("Meta");var n=w.After.P("Meta");var args=w.Args;var p=w.Parameters;
        string place=p.S("settlementGuid"),id=tag.P("ConstructionId").Value(),name=project.S("DefinitionName"),part=tag.S("DefinitionName");
        if(!IsPopulationProject(w) || w.Order!="OrderBuyoutConstructionWithPopulationAt" ||
            !SuccessfulOrder(ticket) || !UniqueKeys(tag) || ticket.S("ActionType")!=w.Kind || ticket.S("OrderType")!=w.Order ||
            ticket.S("ActionId")=="" || ticket.S("ActionId")!=tag.S("ActionId") || tag.S("OrderType")!=w.Order ||
            ticket.I("OutcomeKind")!=1 || w.Round<1 ||
            tag.I("Turn")!=w.T || tag.I("ViewerEmpireIndex")!=w.Seat || w.Seat<0 || w.T<=0 ||
            tag.S("GameId")=="" || tag.S("LoadId")=="" || !PositiveId(place) || !PositiveId(id) ||
            tag.P("SettlementGuid").D()==null || tag.P("ConstructionId").D()==null || tag.P("SettlementGuid").Value()!=place ||
            args.P("cityId").Value()!=place || args.S("mode")!="pop" || !MemoryName(name) ||
            part==name || !MemoryName(part) ||
            project.S("Status")!="Finished" || project.S("BuyOutType")!="Population" ||
            project.S("FailureFlags")!="None" || tag.I("PopulationInvested")<=0 ||
            project.P("PopulationBoughtOutPaidExact").D()!=tag.I("PopulationInvested") ||
            new[]{"OrderCurrencyType","HasBeenBuyWith","TileIndex","MoneyPaidExact","InfluencePaidExact",
                "CompletionMoneyPaidExact","CompletionPopulationInvestedExact","HasBeenBoughtOut","Completed","FailureFlags"}
                .Any(key=>tag.P(key).ValueKind!=JsonValueKind.Null) || !WholeObject(project,5))return null;
        bool InScope(J v){
            var meta=v.P("Meta");
            return meta.B("IsAlive") && meta.P("WorldSeed").ValueKind==JsonValueKind.Null &&
                HasRows(v,"UnavailableSections") && !v.List("UnavailableSections").Any() &&
                meta.I("Turn")==w.T && meta.I("EmpireIndex")==w.Seat &&
                meta.S("GameId")==tag.S("GameId") && meta.S("LoadId")==tag.S("LoadId") &&
                HasRows(v.P("WondersAndProjects"),"EmpireWideConstructions");
        }
        if(!InScope(w.Before) || !InScope(w.After) || m.I("SandboxFrame")<0 || m.I("SandboxFrame")>=w.Frame ||
            n.I("SandboxFrame")!=w.Frame || m.I("WorldWidth")!=n.I("WorldWidth") || m.I("WorldHeight")!=n.I("WorldHeight") ||
            Stamp(m,"CapturedAtUtc") is not {} start || Stamp(n,"CapturedAtUtc") is not {} end || end<=start ||
            m.I("SeatObservationSequence")<=0 || m.I("SeatObservationSequence")>=n.I("SeatObservationSequence"))return null;
        var a=OrderedState(w.Before,w.T,w.Seat,place);var b=OrderedState(w.After,w.T,w.Seat,place);
        if(a==null || b==null || !CashSelection(args,p,a.Rows,part,id,null) || a.Rows.Length!=b.Rows.Length+1 ||
            a.Rows.Count(x=>x.S("DefinitionName")==part)!=1 ||
            !a.Rows.Skip(1).Zip(b.Rows).All(x=>SameQueueItem(x.First,x.Second,false)))return null;
        var head=a.Rows[0];var button=head.P("Presentation");
        J[] Parents(J v)=>v.P("WondersAndProjects").List("EmpireWideConstructions").Where(x=>x.I("EmpireIndex")==w.Seat &&
            (x.S("DefinitionName")==name || x.S("ParticipationDefinitionName")==part)).ToArray();
        if(Parents(w.Before) is not [var parent] || Parents(w.After).Length!=0 || !parent.B("ParticipantsObserved") ||
            parent.List("ParticipatingSettlementGuids").ToArray() is not [var one] || one.Value()!=place ||
            parent.S("DefinitionName")!=name || parent.S("ParticipationDefinitionName")!=part || !parent.B("IsAllocated") ||
            parent.S("Status")!="InConstruction" || parent.P("IsFrozen").ValueKind!=JsonValueKind.False ||
            parent.P("VisibleSiteOnly").ValueKind!=JsonValueKind.False || parent.P("CostExact").D() is not decimal cost ||
            parent.P("InvestedExact").D() is not decimal invested || invested<0 || cost<=invested ||
            head.P("ProductionCostExact").D()!=cost || head.P("InvestedProductionExact").D()!=invested ||
            head.S("Category")!="EmpireWideConstructionParticipation" || head.S("FailureFlags")!="None" ||
            button.S("FailureFlags")!="None" || button.P("Frozen").ValueKind!=JsonValueKind.False ||
            !button.B("PopulationAllowed") || !button.B("PopulationButtonVisible") || !button.B("PopulationAffordable"))return null;
        int tile=parent.I("TileIndex"),width=m.I("WorldWidth");
        J[] Town(J v)=>v.List("Settlements").Where(c=>c.P("SettlementGuid").Value()==place).ToArray();
        if(tile<0 || tile>=(long)width*m.I("WorldHeight") || Town(w.Before) is not [var old] || Town(w.After) is not [var now] ||
            old.S("Status")!="City" || now.S("Status")!="City" || old.I("TileIndex")<0 || old.I("TileIndex")!=now.I("TileIndex") ||
            now.List("Districts").Where(d=>d.I("TileIndex")==tile).ToArray() is not [var built] ||
            !PositiveId(built.P("DistrictGuid").Value()) || built.S("DefinitionName")!=name)return null;
        decimal? Influence(J v){
            var econ=v.P("Economy");var value=NativeDecimal(econ.P("InfluenceStockRaw"),econ.I("FixedPointScale"));
            return value==econ.P("InfluenceStockExact").D()?value:null;
        }
        static int People(J c)=>c.P("Population").D() is {} n && n>=0 && n<int.MaxValue && decimal.Truncate(n)==n?(int)n:-1;
        int paid=tag.I("PopulationInvested"),before=People(old),after=People(now);
        bool Census(J c,int expected)=>expected>=0 && c.At("LiveMeasures.ExactYields.Population").D()==expected &&
            c.P("QueuedPopulation").D()==0 && c.At("LiveMeasures.QueuedPopulation").D()==0 &&
            c.At("LiveMeasures.InvestedPopulation").D()==0;
        if(!Census(old,before) || !Census(now,after) || before-after!=paid ||
            PlayerCash(w.Before) is not decimal cash || PlayerCash(w.After)!=cash ||
            Influence(w.Before) is not decimal inf || Influence(w.After)!=inf)return null;
        return new(place,id,part,name,tile,built.P("DistrictGuid").Value(),paid,before,after,cash,inf,cost,invested,old,now);
    }

    static bool ProjectLocation(ActionWitness w,PopulationProject p)
    {
        int tile=p.Tile,width=w.Before.P("Meta").I("WorldWidth");
        if(width<=0)return false;
        bool At(J r)=>r.I("TileIndex")==tile && r.I("Column")==tile%width && r.I("Row")==tile/width;
        int Territory(J view,J city,bool built){
            if(!view.P("Map").B("HexTilesIncluded") || !HasRows(city,"Districts") ||
                city.List("Districts").Where(x=>x.I("TileIndex")==tile || x.P("DistrictGuid").Value()==p.District)
                    .Take(2).ToArray() is not [var row] || !At(row) || row.P("DistrictGuid").Value()!=p.District ||
                row.S("DefinitionName")!=(built?p.Name:"Exploitation") || row.S("DistrictType")!=(built?"Extension":"Exploitation") ||
                row.S("InactiveFlags")!="None" || row.P("ExtractResource").ValueKind is not (JsonValueKind.False or JsonValueKind.Null) ||
                view.P("Map").List("ExploredHexTiles").Where(x=>x.I("TileIndex")==tile || x.P("VisibleDistrictGuid").Value()==p.District)
                    .Take(2).ToArray() is not [var h] || !At(h) || h.S("VisibilityState")!="LiveVisible" ||
                h.P("DistrictName").ValueKind!=JsonValueKind.String || h.S("DistrictName")!=(built?p.Name:"") ||
                (built?h.P("VisibleDistrictGuid").Value()!=p.District:h.P("VisibleDistrictGuid").ValueKind!=JsonValueKind.Null) ||
                view.P("Map").List("ExploredTerritories").Where(x=>x.I("TerritoryIndex")==h.I("TerritoryIndex")).Take(2).ToArray() is not [var land] ||
                land.I("OwnerEmpireIndex")!=w.Seat || land.P("SettlementGuid").Value()!=p.City ||
                land.I("SettlementCenterTileIndex")!=city.I("TileIndex"))return -1;
            return h.I("TerritoryIndex");
        }
        int initial=Territory(w.Before,p.First,false);
        return initial>=0 && initial==Territory(w.After,p.Last,true);
    }

    // A missing line in a historical match is never a delivered location.
    // An attempted line must match the independently reconstructed details.
    static bool? ProjectDetails(ActionWitness w,PopulationProject p)
    {
        string[] markers=["Own cityId=","Project district ","districtId=","Completed participation ",
            "constructionId="," | Queue "," next=","Observed population "];
        string text=w.Body.Replace("\r\n","\n");
        const string empty=" | Queue empty.";
        string first=text.Split('\n',2)[0];
        if(first.EndsWith(empty,StringComparison.Ordinal))text=text.Remove(first.Length-empty.Length,empty.Length);
        if(!markers.Any(k=>text.Contains(k,StringComparison.Ordinal)))return null;
        string[] lines=text.Split('\n');
        if(lines.Length<2 || markers.Any(k=>text.Split(k).Length!=2) || !ProjectLocation(w,p))return false;
        int width=w.Before.P("Meta").I("WorldWidth");
        var tail=p.Last.List("ConstructionQueue").ToArray();
        string next=tail.Length==0?"empty":tail[0].P("ConstructionId").Value();
        string expected=$"Own cityId={p.City} F{w.Before.P("Meta").I("SandboxFrame")} -> F{w.Frame} | "+
            $"Project district ({p.Tile%width},{p.Tile/width}) {p.Name} districtId={p.District} | "+
            $"Completed participation constructionId={p.Id} | Queue {tail.Length+1} -> {tail.Length} next={next} | "+
            $"Observed population {p.Before} -> {p.After}.";
        return lines[1]==expected;
    }

    static bool? ProjectRates(ActionWitness w,PopulationProject p)=>
        PurchaseRates(w,p.City,p.First,p.Last,ProjectDetails(w,p)==true);

    static bool? PurchaseRates(ActionWitness w,string city,J first,J last,bool detail)
    {
        string body=w.Body.Replace("\r\n","\n");
        string[] markers=["City rates","Food net/t","Industry/t","Stability target (%)"];
        if(!markers.Any(body.Contains))return null;
        var lines=body.Split('\n');
        if(lines.Length<3 || body.IndexOfAny(['\r','\u2028','\u2029'])>=0 ||
            markers.Any(m=>body.Split(m).Length!=2) || !detail)return false;
        string? Read(string property){
            if(first.At("LiveMeasures."+property).D() is not decimal left ||
                last.At("LiveMeasures."+property).D() is not decimal right ||
                decimal.Round(left,3)!=left || decimal.Round(right,3)!=right)return null;
            return left.ToString("0.###",System.Globalization.CultureInfo.InvariantCulture)+" -> "+
                right.ToString("0.###",System.Globalization.CultureInfo.InvariantCulture);
        }
        if(Read("Growth.Net") is not {} food || Read("ExactYields.Industry") is not {} industry ||
            Read("ExactYields.StabilityTarget") is not {} stability)return false;
        var expected=$"City rates cityId={city} F{w.Before.P("Meta").I("SandboxFrame")} -> F{w.Frame} | "+
            $"Food net/t {food} | Industry/t {industry} | Stability target (%) {stability}.";
        return lines[2]==expected;
    }

    // A turn alert compares against the previous observation, which may differ
    // from the order's input frame. Never substitute a missing line with an inference.
    static bool? ProjectAlert(ActionWitness w,PopulationProject p)
    {
        string[] markers=["Affected City Shifts","[L2.4]","Pop `","FoodNet `","Ind `","StabTarget `"];
        return markers.Any(w.Body.Contains)?BuyoutCityShifts(w,p.City,p.Before,p.After):null;
    }

    static bool ProjectBody(ActionWitness w,PopulationProject p)
    {
        bool? alert=ProjectAlert(w,p),rates=ProjectRates(w,p);
        return ProjectHeadline(w,p) && ProjectDetails(w,p)!=false && alert!=false && rates!=false &&
            (alert==true || rates==true);
    }

    static bool ProjectHeadline(ActionWitness w,PopulationProject p)
    {
        string text=w.Body.Replace("\r\n","\n");
        var lead=$"SUCCESS: Native project completion confirmed for {p.Name} via {p.Part} in settlement {p.City}. "+
            $"Native payment {p.Paid} Population. Later cityId={p.City} F{w.Frame} | ";
        if(BuyoutJobs(p.Last) is not {Length:>0} jobs || BuyoutHeadAt(p.Last,p.Cash) is not {} head ||
            text.Split('\n')[0]!=lead+jobs+head+"." ||
            new[]{"Native payment ","Native project completion confirmed ","Later cityId=","Jobs assigned/slots ","Head [","Queue empty",
                "MoneyPrice=","MoneyAffordable=","PopulationPrice=","PopulationAffordable=","Treasury="," Flags="," Frozen="}
                .Any(x=>text.Split(x).Length!=(lead+jobs+head).Split(x).Length))return false;
        return true;
    }

    void CheckPopulationProject(ActionWitness w)
    {
        void Row(string stage,string label,string expected,string shown,string? reason=null)=>
            CheckValue(stage,w.T,w.Seat,w.Round,w.Frame,w.Kind+"."+label,expected,shown,reason);
        var p=ReadPopulationProject(w);
        Row("GameEffect","ProjectPaymentAndQueue","yes",p!=null?"yes":"no");
        if(p==null)return;
        Row("GameEffect","ProjectPlacement","yes",ProjectLocation(w,p)?"yes":"no");
        var head=p.First.List("ConstructionQueue").First();var quote=head.P("BuyoutPopulationExact").D();
        Row("PurchasePrice","PopulationQuote",Number(p.Paid),quote.HasValue?Number(quote.Value):"",
            !quote.HasValue?"NotQuoted":quote.Value!=p.Paid?"QuoteChanged":null);
        Row("PurchasePrice","PopulationNet",Number(p.Paid),Number(p.Before-p.After));
        bool? details=ProjectDetails(w,p);
        Row("PurchaseIdentity","ProjectSiteQueueAndPopulation","yes",details==true?"yes":"no",
            w.Delivery??(details==null?"NotRecorded":null));
        bool headline=ProjectHeadline(w,p);
        bool? alert=ProjectAlert(w,p),rates=ProjectRates(w,p);
        Row("PurchaseIdentity","ProjectPaymentJobsAndHead","yes",headline?"yes":"no",w.Delivery);
        Row("PurchaseIdentity","ProjectObservationRates","yes",rates==true?"yes":"no",
            w.Delivery??(rates==null?"NotRecorded":null));
        Row("PurchaseIdentity","ProjectTurnAlert","yes",alert==true?"yes":"no",
            w.Delivery??(alert==null?"NotRecorded":null));
        // A correct charge and queue without either rate line is partial. It
        // remains in the denominator and cannot receive specific feedback credit.
        bool missing=headline && details!=false && alert==null && rates==null;
        Row("FeedbackFacts","ProjectPaymentHeadJobsAndPopulation","yes",ProjectBody(w,p)?"yes":"no",
            w.Delivery??(missing?"Missing":null));
    }

    static bool NativePopulationProject(ActionWitness w,SimulationWitness a,SimulationWitness b,PopulationProject p)
    {
        if(!WitnessPair(a,b,w.T,w.Seat,w.Before.P("Meta").I("SandboxFrame"),w.Frame) ||
            a.Width!=w.Before.P("Meta").I("WorldWidth") || a.Height!=w.Before.P("Meta").I("WorldHeight"))return false;
        bool Aligned(SimulationWitness s,J v,J site,int count,bool pre)
        {
            var sim=s.Actual;var town=Identified(sim,"Settlements",p.City);
            if(!town.Known() || sim.I("ProjectReadback")!=1 || !HasRows(sim,"Projects") ||
                v.P("Economy").I("FixedPointScale")!=s.Scale ||
                NativeDecimal(sim.At("Balances.Money"),s.Scale)!=p.Cash ||
                NativeDecimal(sim.At("Balances.Influence"),s.Scale)!=p.Influence ||
                PopulationReading(v,sim,town,w.T,w.Seat,s.Frame,s.Scale) is not {} pop ||
                pop.Count!=count || pop.Held!=0 || pop.Invested!=0 || pop.Unreserved!=pop.PlayerUnreserved)return false;
            var src=town.P("Construction");var rows=src.List("Items").ToArray();var shown=site.List("ConstructionQueue").ToArray();
            if(!HasRows(src,"Items") || src.I("Count")!=rows.Length || shown.Length!=rows.Length ||
                !rows.Select((q,i)=>q.P("Id").Value()==shown[i].P("ConstructionId").Value() &&
                    q.S("Definition")==shown[i].S("DefinitionName") && ExactQueueSite(q,shown[i],s.Width,s.Height)).All(ok=>ok))return false;
            var found=sim.List("Projects").Where(r=>r.At("Observed.Participation").Value()==p.Part ||
                r.At("Observed.Project").Value()==p.Name || r.P("Observed").I("Tile")==p.Tile).ToArray();
            if(!pre)return found.Length==0;
            if(rows.Length==0 || !rows[0].B("Shared") || found is not [var entry] ||
                entry.List("Contributors").ToArray() is not [var city] || city.Value()!=p.City)return false;
            var project=entry.P("Observed");
            return project.B("VerifiedSlot") && project.I("Seat")==w.Seat && project.S("Status")=="InConstruction" &&
                project.S("Participation")==p.Part && project.S("Project")==p.Name && project.I("Tile")==p.Tile &&
                NativeDecimal(project.P("Cost"),s.Scale)==p.Cost && NativeDecimal(project.P("Invested"),s.Scale)==p.Invested;
        }
        return Aligned(a,w.Before,p.First,p.Before,true) && Aligned(b,w.After,p.Last,p.After,false);
    }

    static TargetAssessment PopulationProjectResult(ActionWitness w,SimulationWitness a,SimulationWitness b,Check[] checks)
    {
        if(new[]{"ProjectPaymentAndQueue","ProjectPlacement"}.Any(k=>checks.Count(x=>x.Stage=="GameEffect" && x.Status=="Match" &&
            x.Turn==w.T && x.Seat==w.Seat && x.Round==w.Round && x.Frame==w.Frame && x.Key==w.Kind+"."+k)!=1) ||
            ReadPopulationProject(w) is not {} p || !ProjectLocation(w,p))return Unread("UnboundPopulationProject");
        if(new[]{a,b}.Any(s=>s.Actual.I("PopulationReadback")!=1 || s.Actual.I("ProjectReadback")!=1 ||
            s.Actual.I("EconomicReadback")!=1))return Unread("NoPopulationProjectChannel");
        // District identity comes from the player-visible city and map. Native
        // simulation reads establish the project, money, influence, queue and census.
        return Observed(NativePopulationProject(w,a,b,p),"NativePopulationProjectAndQueue");
    }
}