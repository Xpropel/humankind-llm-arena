using System.Text.Json;
using System.Globalization;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    const string CulturalBlitz="aesthete_culture_bomb";
    sealed record CulturalPoint(int Frame,int Region,string Settlement,string Status,int Dominant,
        decimal Cost,decimal Money,decimal Influence,int Cooldown,J City,int Scale);
    static CulturalPoint? CulturalReading(J v,int turn,int seat,int territory)
    {
        J m=v.P("Meta"),e=v.P("Economy"),era=v.P("EraAndCulture"),menu=era.P("AffinityTargets"),map=v.P("Map");
        int frame=m.I("SandboxFrame"),width=m.I("WorldWidth"),height=m.I("WorldHeight"),scale=e.I("FixedPointScale");
        if(frame<0 || !m.B("IsAlive") || m.I("Turn")!=turn || m.I("EmpireIndex")!=seat || seat<0 ||
            seat>=m.I("NumberOfMajorEmpires") || turn<1 || !HasRows(v,"UnavailableSections") || v.List("UnavailableSections").Any() ||
            era.S("AffinityOrientation")!="Cultural" || menu.S("Ability")!=CulturalBlitz || menu.I("ViewerEmpireIndex")!=seat ||
            menu.I("Turn")!=turn || menu.I("SandboxFrame")!=frame || !HasRows(menu,"Targets") ||
            PlayerCash(v) is not decimal cash || NativeDecimal(e.P("InfluenceStockRaw"),scale) is not decimal influence ||
            influence!=e.P("InfluenceStockExact").D() || !map.B("HexTilesIncluded"))return null;
        var seen=new HashSet<int>();
        foreach(var t in menu.List("Targets")){
            int id=t.I("TargetId");
            if(id<0 || !seen.Add(id) || map.List("ExploredTerritories").Where(x=>x.I("TerritoryIndex")==id).Take(2).ToArray() is not [var own] ||
                own.I("OwnerEmpireIndex")!=seat || !PositiveId(own.P("SettlementGuid").Value()))return null;
        }
        if(!seen.Contains(territory))return null;
        J q=menu.List("Targets").Single(t=>t.I("TargetId")==territory);
        int cd=q.I("CooldownTurns");
        J land=map.List("ExploredTerritories").Single(x=>x.I("TerritoryIndex")==territory);
        string idText=land.P("SettlementGuid").Value();
        if(cd<0 || cd==int.MaxValue || menu.List("Targets").Any(t=>t.I("CooldownTurns")!=cd) ||
            q.P("MoneyCost").D() is not decimal price || price<0 || q.P("CityOrderValid").Known() ||
            land.P("DominantCultureEmpireIndex").ValueKind!=JsonValueKind.Number ||
            !land.P("DominantCultureEmpireIndex").TryGetInt32(out var dominant) || dominant< -1 || dominant>=m.I("NumberOfMajorEmpires") ||
            v.List("Settlements").Where(s=>s.P("SettlementGuid").Value()==idText).Take(2).ToArray() is not [var city] ||
            city.S("Status") is not ("Camp" or "City") || city.S("Status")!=land.S("SettlementStatus") ||
            !ExactSite(city,city,width,height) || city.I("TileIndex")!=land.I("SettlementCenterTileIndex") ||
            (cd==0 ? q.S("FailureFlags")!="None" || price>cash :
                !q.S("FailureFlags").Split(',',StringSplitOptions.TrimEntries).Contains("ActionNotReady")))return null;
        return new(frame,territory,idText,land.S("SettlementStatus"),dominant,price,cash,influence,cd,city,scale);
    }

    static bool CulturalTransition(ActionWitness w,out CulturalPoint a,out CulturalPoint b)
    {
        a=b=null!;var p=w.Parameters;var arg=w.Args;
        if(w.Kind!="use_affinity_ability" || w.Order!="OrderUseCulturalAffinity" || !SuccessfulOrder(w.Primary) ||
            w.Primary.S("ActionType")!=w.Kind || w.Primary.S("OrderType")!=w.Order ||
            p.ValueKind!=JsonValueKind.Object || arg.ValueKind!=JsonValueKind.Object || !UniqueKeys(arg) || !UniqueKeys(p) ||
            p.EnumerateObject().Count()!=2 || arg.EnumerateObject().Count()!=2 ||
            p.S("ability")!=CulturalBlitz || arg.S("ability")!=CulturalBlitz ||
            !int.TryParse(p.S("territoryIndex"),NumberStyles.None,CultureInfo.InvariantCulture,out int site) || site<0 ||
            site.ToString(CultureInfo.InvariantCulture)!=p.S("territoryIndex") || arg.P("territoryId").Value()!=p.S("territoryIndex"))return false;
        J x=w.Before.P("Meta"),y=w.After.P("Meta");
        if(new[]{"GameId","LoadId","BridgeVersion"}.Any(k=>string.IsNullOrWhiteSpace(x.S(k)) || x.S(k)!=y.S(k)) ||
            new[]{"WorldWidth","WorldHeight","NumberOfMajorEmpires"}.Any(k=>x.I(k)<=0 || x.I(k)!=y.I(k)) ||
            x.I("SeatObservationSequence")<=0 || y.I("SeatObservationSequence")<=x.I("SeatObservationSequence") ||
            CulturalReading(w.Before,w.T,w.Seat,site) is not {} l || CulturalReading(w.After,w.T,w.Seat,site) is not {} f ||
            l.Frame>=f.Frame || f.Frame!=w.Frame || l.Scale!=f.Scale || l.Settlement!=f.Settlement || l.Status!=f.Status ||
            l.City.I("TileIndex")!=f.City.I("TileIndex") || l.Cooldown!=0 || f.Cooldown<=0 || l.Money-f.Money!=l.Cost ||
            f.Dominant!=w.Seat || !(f.Influence>l.Influence || l.Dominant>=0 && l.Dominant!=w.Seat))return false;
        a=l;b=f;return true;
    }

    static string BlitzNumbers(CulturalPoint a,CulturalPoint b)=>
        FormattableString.Invariant($"SUCCESS: {CulturalBlitz} (territoryId={a.Region}) | Cultural Blitz | Influence {a.Influence:G29} → {b.Influence:G29} | Money {a.Money:G29} → {b.Money:G29} | QuotedMoneyCost={a.Cost:G29}");
    static string BlitzCulture(CulturalPoint a,CulturalPoint b,string origin)=>
        $" | Territory {a.Region} dominant culture F{a.Frame} {origin} -> F{b.Frame} yours. Influence and Money show the observed net changes.";
    static bool? CulturalFeedback(ActionWitness w,CulturalPoint a,CulturalPoint b)
    {
        string body=w.Body.Replace("\r\n","\n");
        var head=body.Split('\n',2)[0];
        string line=BlitzNumbers(a,b),tail=$" | CooldownRemaining={b.Cooldown}t";
        if(new[]{"SUCCESS: ",CulturalBlitz,"Cultural Blitz |","QuotedMoneyCost=","CooldownRemaining="}
            .Any(k=>body.Split(k,StringSplitOptions.None).Length!=2) ||
            body.Split("dominant culture F",StringSplitOptions.None).Length!=head.Split("dominant culture F",StringSplitOptions.None).Length)return false;
        if(head==line+tail)return null;
        string origin=a.Dominant==w.Seat?"yours":a.Dominant>=0 &&
            w.Before.P("Meta").List("KnownFameStandings").Any(x=>x.I("EmpireIndex")==a.Dominant)?"another known empire":"unreported";
        return head==line+BlitzCulture(a,b,origin)+tail;
    }
    void CheckBlitz(ActionWitness w)
    {
        bool found=CulturalTransition(w,out var a,out var b);
        CheckValue("GameEffect",w.T,w.Seat,w.Round,w.Frame,"CulturalTerritoryAndStocks","yes",found?"yes":"no",found?null:"UnboundCulturalChange");
        if(!found)return;
        var value=CulturalFeedback(w,a,b);
        CheckValue("FeedbackFacts",w.T,w.Seat,w.Round,w.Frame,"CulturalCostBalanceAndCooldown","exact",value!=false?"exact":"different",w.Delivery);
        CheckValue("CulturalFeedback",w.T,w.Seat,w.Round,w.Frame,"TerritoryDominance","exact",value==true?"exact":"absent",
            w.Delivery??(value==null?"BalancesOnly":null));
    }

    static TargetAssessment BlitzTarget(ActionWitness w,SimulationWitness a,SimulationWitness b)
    {
        if(!CulturalTransition(w,out var x,out var y) || !WitnessPair(a,b,w.T,w.Seat,x.Frame,y.Frame))return Unread("NoCulturalPair");
        if(a.Actual.I("EconomicReadback")!=1 || b.Actual.I("EconomicReadback")!=1)return Unread("NoEconomyChannel");
        bool Match(SimulationWitness s,CulturalPoint c)
        {
            J site=Identified(s.Actual,"Settlements",c.Settlement);
            return site.S("Status")==c.Status && s.Scale==c.Scale && ExactSite(site,c.City,s.Width,s.Height) &&
                NativeDecimal(s.Actual.At("Balances.Influence"),s.Scale)==c.Influence &&
                NativeDecimal(s.Actual.At("Balances.Money"),s.Scale)==c.Money;
        }
        if(!Match(a,x) || !Match(b,y))return Observed(false,"CulturalSettlementOrBalances");
        return DominancePair(w,a,b,x,y);
    }
}
