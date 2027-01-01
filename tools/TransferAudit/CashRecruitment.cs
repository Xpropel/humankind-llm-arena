using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    // Only the cash purchase of a directly available land unit. Neither
    // training a queued unit nor a population buyout has this payment pair.
    sealed record CashRecruit(CashPurchase Price,J Offer,int Population,int Before,int After,decimal Influence,
        string Army,string Unit,int Tile,int X,int Y,decimal Movement,J Formation,bool Joined=false,int Reserved=0,int Invested=0);
    static bool IsUnitRecruitment(ActionWitness w)=>w.Kind=="buyout_available_construction" &&
        w.Parameters.S("currency")=="Money" && w.Primary.At("ObservedBuyout.CompletionPopulationInvestedExact").D() is >0 &&
        w.Primary.At("ObservedBuyout.DefinitionName").Value().StartsWith("LandUnit_",StringComparison.Ordinal);

    static CashRecruit? ReadCashRecruit(ActionWitness w)
    {
        if(!IsUnitRecruitment(w) || w.Primary.I("OutcomeKind")!=1 || !UniqueKeys(w.Primary.P("ObservedBuyout")) ||
            CashEvidence(w,w.Primary,true) is not {} c || c.Queued || c.Influence!=0 || c.Paid<=0 ||
            c.Before-c.After!=c.Paid || c.After<0 || w.Primary.At("ObservedBuyout.CompletionPopulationInvestedExact").D() is not decimal charge ||
            charge<=0 || charge>int.MaxValue || charge!=decimal.Truncate(charge))return null;
        var m=w.Before.P("Meta");var n=w.After.P("Meta");
        int width=m.I("WorldWidth"),height=m.I("WorldHeight"),tile=c.First.I("TileIndex");
        var offer=c.First.List("AvailableConstructions").Single(x=>x.S("DefinitionName")==c.Item);
        if(width<=0 || height<=0 || tile<0 || tile>=(long)width*height || !ExactSite(c.First,c.Last,width,height) ||
            !offer.B("IsAvailable") || m.I("SeatObservationSequence")<=0 || m.I("SeatObservationSequence")>=n.I("SeatObservationSequence") ||
            Stamp(m,"CapturedAtUtc") is not {} first || Stamp(n,"CapturedAtUtc") is not {} last || last<=first)return null;
        int Count(J city){
            var live=city.P("LiveMeasures");
            if(city.P("Population").D() is not decimal value || value<0 || value>16777215 || decimal.Truncate(value)!=value ||
                live.At("ExactYields.Population").D()!=value || city.P("QueuedPopulation").ValueKind!=JsonValueKind.Number ||
                !city.P("QueuedPopulation").TryGetInt32(out var held) || held<0 || held>value ||
                live.P("QueuedPopulation").D()!=held ||
                live.P("InvestedPopulation").D() is not decimal inv || inv<0 || inv>int.MaxValue || decimal.Truncate(inv)!=inv ||
                (held>0 || inv>0) && !city.List("ConstructionQueue").Any(row=>row.S("Category")=="Unit"))return -1;
            return (int)value;
        }
        int left=Count(c.First),right=Count(c.Last),reserved=c.First.I("QueuedPopulation");
        decimal? invLeft=c.First.At("LiveMeasures.InvestedPopulation").D(),invRight=c.Last.At("LiveMeasures.InvestedPopulation").D();
        if(reserved!=c.Last.I("QueuedPopulation") || invLeft==null || invLeft!=invRight ||
            c.First.List("ConstructionQueue").Zip(c.Last.List("ConstructionQueue")).Any(p=>
                p.First.S("Category")!=p.Second.S("Category")))return null;
        int invested=(int)invLeft.Value;
        decimal? Stock(J v){
            var e=v.P("Economy");var inf=NativeDecimal(e.P("InfluenceStockRaw"),e.I("FixedPointScale"));
            return inf==e.P("InfluenceStockExact").D()?inf:null;
        }
        if(left<0 || right<0 || left-right!=charge || Stock(w.Before) is not {} influence || Stock(w.After)!=influence)return null;
        bool Complete(J v){
            var meta=v.P("Meta");
            if(!meta.B("IsAlive") || meta.P("WorldSeed").Known() || !HasRows(v,"UnavailableSections") ||
                v.List("UnavailableSections").Any() || !v.P("Map").B("HexTilesIncluded") ||
                !HasRows(v.P("Military"),"OwnArmies"))return false;
            var all=v.P("Military").List("OwnArmies").ToArray();
            string[] ids=all.Select(a=>a.P("ArmyGuid").Value()).ToArray();
            var units=all.SelectMany(a=>a.List("Units")).Select(u=>u.P("UnitGuid").Value()).ToArray();
            return (ids.Length==0 || UniquePositive(ids)) && (units.Length==0 || UniquePositive(units)) &&
                all.All(a=>a.I("OwnerEmpireIndex")==w.Seat && a.P("OwnCondition").B("OwnRosterVerified") &&
                    HasRows(a,"Units") && a.I("UnitsTotalCount")==a.List("Units").Count());
        }
        if(!Complete(w.Before) || !Complete(w.After))return null;
        var before=w.Before.P("Military").List("OwnArmies").ToArray();
        var after=w.After.P("Military").List("OwnArmies").ToArray();
        var units0=before.SelectMany(a=>a.List("Units")).Select(u=>u.P("UnitGuid").Value()).ToHashSet();
        var ids0=before.Select(a=>a.P("ArmyGuid").Value()).ToHashSet();
        var added=after.SelectMany(a=>a.List("Units").Where(u=>!units0.Contains(u.P("UnitGuid").Value())).Select(u=>(Army:a,Unit:u))).Take(2).ToArray();
        if(added is not [(var army,var unit)])return null;
        int spawnTile=army.I("TileIndex");
        if(spawnTile<0 || spawnTile>=(long)width*height)return null;
        J preAnchor=c.First,postAnchor=c.Last;
        string? garrisonGuid=null;
        if(spawnTile!=tile){
            if(!HasRows(c.First,"Districts") || !HasRows(c.Last,"Districts") ||
               c.First.List("Districts").Where(d=>d.I("TileIndex")==spawnTile).Take(2).ToArray() is not [var d0] ||
               c.Last.List("Districts").Where(d=>d.I("TileIndex")==spawnTile).Take(2).ToArray() is not [var d1] ||
               !PositiveId(d0.P("DistrictGuid").Value()) || d0.P("DistrictGuid").Value()!=d1.P("DistrictGuid").Value() ||
               d0.S("DefinitionName")!="Extension_Base_Military" || d1.S("DefinitionName")!="Extension_Base_Military" ||
               d0.I("Column")!=spawnTile%width || d0.I("Row")!=spawnTile/width || !ExactSite(d0,d1,width,height))return null;
            garrisonGuid=d0.P("DistrictGuid").Value();
            preAnchor=d0;postAnchor=d1;
        }
        var site0=before.Where(x=>x.I("TileIndex")==spawnTile).ToArray();
        if(site0.Length>1 || after.Where(x=>x.I("TileIndex")==spawnTile).ToArray() is not [var atSite] ||
            atSite.P("ArmyGuid").Value()!=army.P("ArmyGuid").Value() ||
            !ExactSite(army,postAnchor,width,height) || army.At("OwnCondition.HasGoToAction").ValueKind!=JsonValueKind.False ||
            army.At("OwnCondition.IsLockedByBattle").ValueKind!=JsonValueKind.False)return null;
        string armyId=army.P("ArmyGuid").Value();bool joined=site0.Length==1;
        if(joined){
            var prior=site0[0];
            if(before.Length!=after.Length || prior.P("ArmyGuid").Value()!=armyId ||
                !ExactSite(prior,preAnchor,width,height) || !prior.List("Units").Any() ||
                prior.At("OwnCondition.HasGoToAction").ValueKind!=JsonValueKind.False ||
                prior.At("OwnCondition.IsLockedByBattle").ValueKind!=JsonValueKind.False ||
                prior.I("UnitsTotalCount")+1!=army.I("UnitsTotalCount"))return null;
        }else if(after.Length!=before.Length+1 || ids0.Contains(armyId) || army.I("UnitsTotalCount")!=1)return null;
        if(units0.Contains(armyId) || unit.S("DefinitionName")!=c.Item ||
            unit.P("MovementRatioExact").D() is not decimal movement || movement<0 || movement>1 ||
            unit.P("MovementRatio").ValueKind!=JsonValueKind.Number || !unit.P("MovementRatio").TryGetSingle(out var mp) ||
            mp!=(float)movement)return null;
        string unitId=unit.P("UnitGuid").Value();
        if(after.Any(a=>a.P("ArmyGuid").Value()==unitId))return null;
        string[] Roster(J a)=>a.List("Units").Where(u=>u.P("UnitGuid").Value()!=unitId)
            .Select(u=>u.P("UnitGuid").Value()+"/"+u.S("DefinitionName")).Order().ToArray();
        foreach(var a in before){
            if(after.Where(x=>x.P("ArmyGuid").Value()==a.P("ArmyGuid").Value()).ToArray() is not [var same] ||
                !Roster(a).SequenceEqual(Roster(same)))return null;
        }
        bool OwnedTerritory(J settlement,int terr)=>terr>=0 &&
            (settlement.I("MainTerritoryIndex")==terr || settlement.List("AttachedTerritoryIndices").Any(ti=>ti.D()==terr));
        bool Seen(J v,J settlement,string marker)=>v.P("Map").List("ExploredHexTiles")
            .Where(x=>x.I("TileIndex")==spawnTile || x.P("VisibleArmyGuid").Value()==armyId).Take(2).ToArray() is [var hex] &&
            hex.I("TileIndex")==spawnTile && ExactSite(hex,postAnchor,width,height) && hex.S("VisibilityState")=="LiveVisible" &&
            (garrisonGuid==null || hex.P("VisibleDistrictGuid").Value()==garrisonGuid && OwnedTerritory(settlement,hex.I("TerritoryIndex"))) &&
            hex.P("VisibleArmyGuid").D()!=null && hex.P("VisibleArmyGuid").Value()==marker;
        if(!Seen(w.Before,c.First,joined?armyId:"0") || !Seen(w.After,c.Last,armyId))return null;
        return new(c,offer,(int)charge,left,right,influence,armyId,unitId,spawnTile,spawnTile%width,spawnTile/width,movement,army,joined,reserved,invested);
    }

    static bool NativeRecruitment(ActionWitness w,CashRecruit purchase,SimulationWitness a,SimulationWitness b)
    {
        var c=purchase.Price;
        if(!WitnessPair(a,b,w.T,w.Seat,w.Before.P("Meta").I("SandboxFrame"),w.Frame) ||
            a.Width!=w.Before.P("Meta").I("WorldWidth") || a.Height!=w.Before.P("Meta").I("WorldHeight"))return false;
        bool Aligned(SimulationWitness s,J v,J city,int pop,decimal money,bool pre){
            var sim=s.Actual;var town=Identified(sim,"Settlements",c.City);
            var snapshot=s.Snapshot;var m=v.P("Meta");
            if(snapshot.S("Game")!=m.S("GameId") || snapshot.S("Load")!=m.S("LoadId") || snapshot.I("Turn")!=w.T ||
                snapshot.I("Frame")!=s.Frame || snapshot.I("One")!=s.Scale || s.Scale!=v.P("Economy").I("FixedPointScale") ||
                Stamp(snapshot,"Utc") is not {} sample || Stamp(m,"CapturedAtUtc") is not {} observed || sample>observed ||
                snapshot.List("Seats").Where(x=>x.I("Seat")==w.Seat).ToArray() is not [var raw] ||
                !raw.P("Simulation").Known() || raw.P("Simulation").GetRawText()!=sim.GetRawText() ||
                sim.I("TravelReadback")!=1 || !HasRows(sim,"Armies") || !HasRows(sim,"Travel") || !HasRows(raw,"OwnArmies") ||
                !town.Known() || NativeDecimal(sim.At("Balances.Money"),s.Scale)!=money ||
                NativeDecimal(sim.At("Balances.Influence"),s.Scale)!=purchase.Influence ||
                PopulationReading(v,sim,town,w.T,w.Seat,s.Frame,s.Scale) is not {} count ||
                count.Count!=pop || count.Held!=purchase.Reserved || count.Invested!=purchase.Invested || count.Spent!=purchase.Invested ||
                count.Unreserved!=pop-purchase.Reserved || count.PlayerUnreserved!=pop-purchase.Reserved)return false;
            var work=town.P("Construction");var items=work.List("Items").ToArray();var shown=city.List("ConstructionQueue").ToArray();
            if(!HasRows(work,"Items") || work.I("Count")!=items.Length || items.Length!=shown.Length ||
                !items.Select((q,i)=>q.P("Id").Value()==shown[i].P("ConstructionId").Value() &&
                    q.S("Definition")==shown[i].S("DefinitionName") && ExactQueueSite(q,shown[i],s.Width,s.Height)).All(ok=>ok))return false;
            var mil=v.P("Military");
            var roster=mil.List("OwnArmies").OrderBy(x=>x.P("ArmyGuid").Value()).ToArray();
            var ids=roster.Select(x=>x.P("ArmyGuid").Value()).Order().ToArray();
            if(!MergeRosterEntries(mil.P("OwnArmies"),"ArmyGuid",mil.P("OwnSquadrons"),"SquadronGuid",w.Seat,out var combined))return false;
            var allIds=combined.Select(x=>x.Id).Order().ToArray();
            bool Same(J parent,string label,string[] expected)=>parent.List(label).Select(x=>x.P("Id").Value()).Order().SequenceEqual(expected);
            if(!Same(sim,"Armies",allIds) || !(Same(sim,"Travel",allIds) || Same(sim,"Travel",ids)) || !Same(raw,"OwnArmies",allIds))return false;
            foreach(var army in roster){
                string id=army.P("ArmyGuid").Value();var observedArmy=Identified(sim,"Armies",id);
                var presented=Identified(raw,"OwnArmies",id);var travel=Identified(sim,"Travel",id);
                var expected=army.List("Units").Select(u=>u.P("UnitGuid").Value()).Order().ToArray();
                if(!observedArmy.Known() || !presented.Known() || !travel.Known() ||
                    !observedArmy.List("Units").Select(k=>k.Value()).Order().SequenceEqual(expected) ||
                    !presented.List("Members").Select(k=>k.P("Id").Value()).Order().SequenceEqual(expected) ||
                    !travel.List("Units").Select(k=>k.P("Id").Value()).Order().SequenceEqual(expected))return false;
                if(id!=purchase.Army)continue;
                if(purchase.Joined){
                    if(!ExactSite(observedArmy,army,s.Width,s.Height) || !TravelStamp(travel,army,w.Seat,s.Width,s.Height) ||
                        presented.I("TileIndex")!=purchase.Tile || expected.Length==0 ||
                        expected.Contains(purchase.Unit)==pre || army.List("Units").Any(row=>
                            string.IsNullOrEmpty(row.S("DefinitionName")) ||
                            Identified(presented,"Members",row.P("UnitGuid").Value()).S("Name")!=row.S("DefinitionName")))return false;
                    if(pre)continue;
                }
                var member=Identified(presented,"Members",purchase.Unit);var unit=Identified(travel,"Units",purchase.Unit);
                if(pre || !ExactSite(observedArmy,army,s.Width,s.Height) || !TravelStamp(travel,army,w.Seat,s.Width,s.Height) ||
                    presented.I("TileIndex")!=purchase.Tile || member.S("Name")!=c.Item ||
                    NativeDecimal(member.P("MovementRaw"),s.Scale)!=purchase.Movement ||
                    NativeDecimal(unit.P("Movement"),s.Scale)!=purchase.Movement || NativeDecimal(unit.P("Health"),s.Scale) is not decimal hp ||
                    hp<=0 || hp>1 || NativeDecimal(member.P("HealthRaw"),s.Scale)!=hp ||
                    army.List("Units").Single(x=>x.P("UnitGuid").Value()==purchase.Unit).P("HealthRatio").D()!=hp)return false;
            }
            return ids.Contains(purchase.Army)==(!pre || purchase.Joined);
        }
        return Aligned(a,w.Before,c.First,purchase.Before,c.Before,true) && Aligned(b,w.After,c.Last,purchase.After,c.After,false);
    }

    static bool? RecruitLine(ActionWitness w,CashRecruit r)
    {
        string prefix=r.Joined?"Added to existing own formation":"New own formation";
        string[] markers=["formation armyId="," | unitId="," | Observed population "," | Movement ratio "];
        var text=w.Body.Replace("\r\n","\n");string[] lines=text.Split('\n');
        if(markers.All(m=>!text.Contains(m,StringComparison.Ordinal)) &&
            !text.Contains("Queue reserved ",StringComparison.Ordinal) && !text.Contains("Unreserved population ",StringComparison.Ordinal))return null;
        string line=$"{prefix} armyId={r.Army} at ({r.X},{r.Y}) | unitId={r.Unit} {r.Price.Item}"+
            $" | Movement ratio {Number(r.Movement)} | Observed population {r.Before} -> {r.After}.";
        if(r.Reserved>0)line+=$" Queue reserved {r.Reserved} at both observations. Unreserved population {r.Before-r.Reserved} -> {r.After-r.Reserved}.";
        return lines.Length>=3 && lines[2]==line && markers.All(m=>text.Split(m).Length==2) &&
            new[]{"Queue reserved ","Unreserved population "}.All(m=>text.Split(m).Length==(r.Reserved==0?1:2));
    }

    static bool RecruitFeedback(ActionWitness w,CashRecruit r)
    {
        var c=r.Price;string text=w.Body.Replace("\r\n","\n");var lines=text.Split('\n');
        if(lines.Length<2 || BuyoutJobs(c.Last) is not {Length:>0} jobs || BuyoutHead(c) is not {} head ||
            RecruitLine(w,r)==false)return false;
        var lead=$"SUCCESS: Native completion confirmed for {c.Item} in settlement {c.City} using Money. "+
            $"Native payment {Number(c.Paid)} Money, 0 Influence. Completion payment {r.Population} Population. "+
            $"Later cityId={c.City} F{w.Frame} | {jobs}{head}.";
        var money=$"Own cityId={c.City} F{w.Before.P("Meta").I("SandboxFrame")} -> F{w.Frame} | "+
            $"Treasury {Number(c.Before)} -> {Number(c.After)} Money. Other changes may be included.";
        if(lines[0]!=lead || lines[1]!=money ||
            new[]{"Native completion confirmed","Native payment ","Completion payment ","Later cityId=","Jobs assigned/slots ",
                "Head [","Queue empty","MoneyPrice=","MoneyAffordable=","Treasury=","PopulationPrice=","PopulationAffordable=","Own cityId=","Treasury "}
                .Any(x=>text.Split(x).Length!=(lead+money).Split(x).Length))return false;
        if(lines.Where(x=>x.StartsWith("- **Updated this turn** ",StringComparison.Ordinal)).ToArray() is not [var update])return false;
        var pieces=update.Split([' ', ','],StringSplitOptions.RemoveEmptyEntries).Where(s=>s.StartsWith("Money=",StringComparison.Ordinal)).ToArray();
        return pieces.Length==1 && pieces[0]=="Money="+Number(c.After) && BuyoutCityShifts(w,c.City,r.Before,r.After);
    }
    void CheckUnitRecruitment(ActionWitness w)
    {
        void Row(string stage,string label,string expected,string shown,string? state=null)=>
            CheckValue(stage,w.T,w.Seat,w.Round,w.Frame,w.Kind+"."+label,expected,shown,state);
        var r=ReadCashRecruit(w);
        Row("GameEffect","RecruitChargeAndRoster","yes",r!=null?"yes":"no");
        if(r==null)return;
        var c=r.Price;
        void Cost(string key,decimal price,decimal? shown)=>Row("PurchasePrice",key,Number(price),
            shown.HasValue?Number(shown.Value):"",shown==null?"NotQuoted":shown!=price?"QuoteChanged":null);
        Cost("CashQuote",c.Paid,r.Offer.P("OrderMoneyBuyoutExact").D());
        Cost("PopulationAtCompletionQuote",r.Population,r.Offer.P("PopulationInstantExact").D());
        Cost("CashNet",c.Paid,c.Before-c.After);Cost("PopulationNet",r.Population,r.Before-r.After);
        var note=RecruitLine(w,r);
        Row("PurchaseIdentity","ArmyUnitPositionAndMovement","yes",note==true?"yes":"no",w.Delivery??(note==null?"NotRecorded":null));
        Row("FeedbackFacts","UnitPaymentCompletionCensusAndHead","yes",RecruitFeedback(w,r)?"yes":"no",w.Delivery);
    }
    static TargetAssessment UnitRecruitmentTarget(ActionWitness w,SimulationWitness a,SimulationWitness b,Check[] rows)
    {
        if(rows.Count(x=>x.Stage=="GameEffect" && x.Status=="Match" && x.Turn==w.T && x.Seat==w.Seat && x.Round==w.Round &&
            x.Frame==w.Frame && x.Key==w.Kind+".RecruitChargeAndRoster")!=1 ||
            ReadCashRecruit(w) is not {} support)return Unread("NoBoundDirectRecruit");
        if(new[]{a,b}.Any(s=>s.Actual.I("PopulationReadback")!=1 || s.Actual.I("TravelReadback")!=1 ||
            s.Actual.I("EconomicReadback")!=1 || !s.Snapshot.Known()))return Unread("NoJointRecruitmentChannel");
        return Observed(NativeRecruitment(w,support,a,b),support.Joined?
            "NativeCashCompletionPopulationAndAddedMember":"NativeCashCompletionPopulationAndNewArmy");
    }
}