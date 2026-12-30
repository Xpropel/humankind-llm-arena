using System.Globalization;
using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    // Army upkeep only. A quotation and a matching net balance change do not
    // establish that the engine debited each individual unit at that price.
    sealed record HealReading(string Army,string[] Units,decimal[] InitialHP,int Tile,
        int Scale,decimal Before,decimal After,decimal Quote);

    static HealReading? ReadArmyHeal(ActionWitness w)
    {
        var p=w.Parameters;var q=w.Args;var ticket=w.Primary;
        bool Keys(J obj,params string[] fields)=>obj.ValueKind==JsonValueKind.Object && UniqueKeys(obj) &&
            obj.EnumerateObject().Select(k=>k.Name).Order().SequenceEqual(fields.Order());
        if(w.Kind!="heal_units" || w.Order!="OrderHealUnits" ||
            ticket.S("ActionType")!=w.Kind || ticket.S("OrderType")!=w.Order || !SuccessfulOrder(ticket) ||
            ticket.P("OutcomeKind").Known() && ticket.I("OutcomeKind")!=1 ||
            !Keys(p,"entityGuid","unitGuids") || !Keys(q,"op","armyId","units") || q.S("op")!="heal")return null;
        var army=p.S("entityGuid");var ids=p.S("unitGuids").Split(',');
        if(!PositiveId(army) || ids.Length<1 || !UniquePositive(ids) || ids.Contains(army) ||
            q.P("armyId").Value()!=army || !q.S("units").Split(',',StringSplitOptions.TrimEntries).SequenceEqual(ids))return null;
        var b=w.Before;var f=w.After;var m=b.P("Meta");var n=f.P("Meta");
        int width=m.I("WorldWidth"),height=m.I("WorldHeight"),scale=b.P("Economy").I("FixedPointScale");
        if(w.T<=0 || w.Seat<0 || w.Round<1 || width<=0 || height<=0 || scale<=0 ||
            f.P("Economy").I("FixedPointScale")!=scale || m.I("SandboxFrame")<0 ||
            n.I("SandboxFrame")!=w.Frame || w.Frame<=m.I("SandboxFrame") ||
            m.I("SeatObservationSequence")<1 || m.I("SeatObservationSequence")>=n.I("SeatObservationSequence") ||
            Stamp(m,"CapturedAtUtc") is not {} left || Stamp(n,"CapturedAtUtc") is not {} right || left>=right ||
            new[]{"GameId","LoadId","BridgeVersion"}.Any(k=>string.IsNullOrWhiteSpace(m.S(k)) || m.S(k)!=n.S(k)))return null;
        J Formation(J v){
            var meta=v.P("Meta");var side=v.P("Military");var eco=v.P("Economy");
            if(!meta.B("IsAlive") || meta.P("WorldSeed").Known() || meta.I("Turn")!=w.T ||
                meta.I("EmpireIndex")!=w.Seat || meta.I("WorldWidth")!=width || meta.I("WorldHeight")!=height ||
                !HasRows(v,"UnavailableSections") || v.List("UnavailableSections").Any() || !HasRows(side,"OwnArmies") ||
                NativeDecimal(eco.P("MoneyStockRaw"),scale) is not decimal funds ||
                funds<0 || funds!=eco.P("MoneyStockExact").D())return default;
            var armies=side.List("OwnArmies").ToArray();
            if(!UniquePositive(armies.Select(a=>a.P("ArmyGuid").Value())) ||
                !UniquePositive(armies.SelectMany(a=>a.List("Units")).Select(u=>u.P("UnitGuid").Value())) ||
                armies.Any(a=>!HasRows(a,"Units") || a.I("UnitsTotalCount")!=a.List("Units").Count() ||
                    a.I("OwnerEmpireIndex")!=w.Seat || !a.P("OwnCondition").B("OwnRosterVerified")))return default;
            return armies.SingleOrDefault(a=>a.P("ArmyGuid").Value()==army);
        }
        var src=Formation(b);var dst=Formation(f);
        if(!src.Known() || !dst.Known() || !ExactSite(src,src,width,height) || !ExactSite(dst,src,width,height) ||
            dst.I("TileIndex")!=src.I("TileIndex") ||
            new[]{src,dst}.Any(a=>a.At("OwnCondition.IsLockedByBattle").ValueKind!=JsonValueKind.False))return null;
        var old=src.List("Units").ToDictionary(u=>u.P("UnitGuid").Value());
        var now=dst.List("Units").ToDictionary(u=>u.P("UnitGuid").Value());
        if(!old.Keys.Order().SequenceEqual(now.Keys.Order()) || ids.Any(id=>!old.ContainsKey(id)))return null;
        decimal total=0;
        foreach(var (id,first) in old){
            var last=now[id];
            if(first.S("DefinitionName")=="" || first.S("DefinitionName")!=last.S("DefinitionName") ||
                first.P("HealthRatio").D() is not decimal hp || hp<=0 || hp>1 ||
                last.P("HealthRatio").D() is not decimal end || end<=0 || end>1)return null;
            if(!ids.Contains(id)){if(hp!=end)return null;continue;}
            if(hp>=1 || end!=1 || !first.B("HealResourcesMet") || !first.B("CanHealNow") ||
                !first.B("HealCostKnown") || first.P("HealCostExact").D() is not decimal price ||
                price<=0 || price>=int.MaxValue || last.P("HealCostExact").D()!=0)return null;
            total+=price;
        }
        var quote=src.At("OwnCondition.HealQuote");
        var eligible=quote.List("ResourceEligibleUnitIds").Select(u=>u.Value()).ToArray();
        decimal before=b.At("Economy.MoneyStockExact").D()!.Value,after=f.At("Economy.MoneyStockExact").D()!.Value;
        if(!HasRows(quote,"ResourceEligibleUnitIds") || !UniquePositive(eligible) ||
            !quote.B("EnoughStrategicForOne") || !quote.B("EnoughMoney") ||
            !eligible.Order().SequenceEqual(ids.Order()) || quote.P("MoneyExact").D()!=total ||
            before-after!=total || before<total)return null;
        // Keep the request's order, even if the UI ranks eligible units differently.
        return new(army,ids,ids.Select(id=>old[id].P("HealthRatio").D()!.Value).ToArray(),
            src.I("TileIndex"),scale,before,after,total);
    }

    static string HealHeader(HealReading x)
    {
        string[] changes=x.Units.Select((id,i)=>FormattableString.Invariant(
            $"{id} HP {(float)x.InitialHP[i]*100:0.###}% → 100%")).ToArray();
        return "SUCCESS: Army "+x.Army+". Verified "+string.Join(", ",changes)+
            FormattableString.Invariant($". Treasury {x.Before:0.###} -> {x.After:0.###}.");
    }
    static bool HealFeedback(ActionWitness w,HealReading x)
    {
        if(w.Delivery!=null || x.Before!=decimal.Round(x.Before,3) || x.After!=decimal.Round(x.After,3) ||
            x.InitialHP.Any(p=>p!=decimal.Round(p,5)))return false;
        string body=ActionBody(w.Body,w.Before,w.After,w.Seat);
        var lines=body.Split('\n');
        if(lines.Length<2 || lines[0]!=HealHeader(x) || lines[1]!="- **Updated this turn** Money="+Number(x.After))
            return false;
        // Other simultaneous updates are outside this narrow order check.
        // They must not introduce another heal, a competing balance or a
        // second outcome. They cannot supply missing facts in the header.
        string[] prefixes={"- Buyout estimates F"+w.Frame+", each from "+Number(x.After)+" Money | ",
            "  - *Affected City Shifts vs previous observation "+(char)96+"[L2.4]"+(char)96+"*: ",
            "  - *Empire Macro Shift vs previous observation "+(char)96+"[L2.3]"+(char)96+"*: "};
        int previous=-1;
        foreach(string line in lines.Skip(2)){
            int k=Array.FindIndex(prefixes,p=>line.StartsWith(p,StringComparison.Ordinal));
            if(k<=previous || line.Length==prefixes[k].Length ||
                new[]{"SUCCESS:", "ERROR", "WARNING", "heal", "HP ", "Treasury", "Money=", "Verified",
                    "Army ", "payment", "charged", "refund"}.Any(s=>line.Contains(s,StringComparison.OrdinalIgnoreCase)))return false;
            previous=k;
        }
        return true;
    }
    void CheckArmyHeal(ActionWitness w)
    {
        var r=ReadArmyHeal(w);
        CheckValue("GameEffect",w.T,w.Seat,w.Round,w.Frame,"heal_units.SelectionHPAndNet",
            "verified",r==null?"":"verified",r==null?"Unverified":null);
        if(r==null)return;
        CheckValue("FeedbackFacts",w.T,w.Seat,w.Round,w.Frame,"heal_units.EachHPAndBalances",
            "verified",HealFeedback(w,r)?"verified":"different",w.Delivery);
    }


    static TargetAssessment HealTarget(ActionWitness w,SimulationWitness a,SimulationWitness b,Check[] rows)
    {
        if(rows.Count(z=>z.Turn==w.T && z.Seat==w.Seat && z.Round==w.Round && z.Frame==w.Frame &&
            z.Stage=="GameEffect" && z.Key=="heal_units.SelectionHPAndNet" && z.Status=="Match")!=1 ||
            ReadArmyHeal(w) is not {} x)return Unread("UnboundHealSelection");
        if(!WitnessPair(a,b,w.T,w.Seat,w.Before.P("Meta").I("SandboxFrame"),w.Frame) ||
            a.Scale!=x.Scale || a.Width!=w.Before.P("Meta").I("WorldWidth") ||
            a.Height!=w.Before.P("Meta").I("WorldHeight"))return Unread("NoScopedHealFrames");
        bool? Side(SimulationWitness s,J view,decimal money){
            var h=s.Snapshot;var sim=s.Actual;var meta=view.P("Meta");
            if(!h.Known() || h.I("DetailSchema")!=3 || h.I("Turn")!=w.T || h.I("Frame")!=s.Frame ||
                h.S("Game")!=meta.S("GameId") || h.S("Load")!=meta.S("LoadId") ||
                h.I("One")!=x.Scale || h.I("Tiles")!=(long)s.Width*s.Height ||
                Stamp(h,"BeganUtc") is not {} began || Stamp(h,"Utc") is not {} end || began>end ||
                Stamp(meta,"CapturedAtUtc") is not {} read || end>read ||
                h.List("Seats").Where(k=>k.I("Seat")==w.Seat).ToArray() is not [var seat] ||
                !seat.P("Simulation").Known() || seat.P("Simulation").GetRawText()!=sim.GetRawText() ||
                !Digest(sim.GetRawText()).Same(s.NativeSha256) ||
                sim.I("TravelReadback")!=1 || sim.I("EconomicReadback")!=1 ||
                !HasRows(sim,"Travel") || !HasRows(sim,"Armies") || !HasRows(seat,"OwnArmies") ||
                NativeDecimal(sim.At("Balances.Money"),x.Scale) is not decimal cash ||
                NativeDecimal(seat.P("MoneyStock"),x.Scale) is not decimal presented)return null;
            if(cash!=money || presented!=money)return false;
            var army=Identified(sim,"Armies",x.Army);var travel=Identified(sim,"Travel",x.Army);
            var shown=Identified(seat,"OwnArmies",x.Army);
            var player=view.P("Military").List("OwnArmies").Single(k=>k.P("ArmyGuid").Value()==x.Army);
            if(!army.Known() || !shown.Known() || !travel.Known() || !HasRows(shown,"Members") ||
                !HasRows(army,"Units") || !HasRows(travel,"Units"))return null;
            if(!ExactSite(army,player,s.Width,s.Height) || !TravelStamp(travel,player,w.Seat,s.Width,s.Height) ||
                shown.I("TileIndex")!=x.Tile)return false;
            var ids=player.List("Units").Select(k=>k.P("UnitGuid").Value()).Order().ToArray();
            if(!army.List("Units").Select(k=>k.Value()).Order().SequenceEqual(ids) ||
                !travel.List("Units").Select(k=>k.P("Id").Value()).Order().SequenceEqual(ids) ||
                !shown.List("Members").Select(k=>k.P("Id").Value()).Order().SequenceEqual(ids))return false;
            foreach(var unit in player.List("Units")){
                string id=unit.P("UnitGuid").Value();
                var refUnit=Identified(travel,"Units",id);var refMember=Identified(shown,"Members",id);
                var health=NativeDecimal(refUnit.P("Health"),x.Scale);
                if(health is not (>0 and <=1) || refMember.S("Name")=="" ||
                    NativeDecimal(refMember.P("HealthRaw"),x.Scale) is not decimal other)return null;
                if(other!=health || refMember.S("Name")!=unit.S("DefinitionName") ||
                    unit.P("HealthRatio").D()!=health ||
                    sim.List("Travel").SelectMany(g=>g.List("Units")).Count(k=>k.P("Id").Value()==id)!=1)return false;
            }
            return true;
        }
        var left=Side(a,w.Before,x.Before);var right=Side(b,w.After,x.After);
        if(left==false || right==false)return Observed(false,"HealTargetOrTreasuryConflict");
        if(!left.HasValue || !right.HasValue)return Unread("MissingHealUnitOrMoneyReading");
        return Observed(true,"SelectedUnitsRestoredAndTreasuryDelta");
    }
}
