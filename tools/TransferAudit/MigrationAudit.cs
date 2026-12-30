using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;
internal sealed partial class Trial
{
    const string MigrationId="agrarian_steal_pop";
    sealed record MigrationPoint(int Frame,int Scale,string Place,J City,decimal Influence,decimal Price,decimal Pop,
        int? Gain,decimal Food,int? Clock);

    static MigrationPoint? MigrationAt(J view,string place,int t,int seat,bool post)
    {
        var m=view.P("Meta");var e=view.P("Economy");var era=view.P("EraAndCulture");var menu=era.P("AffinityTargets");
        int f=m.I("SandboxFrame"),scale=e.I("FixedPointScale"),width=m.I("WorldWidth");
        if(seat<0 || t<1 || m.I("Turn")!=t || m.I("EmpireIndex")!=seat || seat>=m.I("NumberOfMajorEmpires") ||
            f<0 || !m.B("IsAlive") || !HasRows(view,"UnavailableSections") || view.List("UnavailableSections").Any() ||
            era.S("AffinityOrientation") is not ("Farmer" or "Agrarian") || menu.S("Ability")!=MigrationId ||
            menu.I("Turn")!=t || menu.I("ViewerEmpireIndex")!=seat || menu.I("SandboxFrame")!=f ||
            menu.List("Targets").Where(x=>x.P("TargetId").Value()==place).ToArray() is not [var q] ||
            q.P("CityOrderValid").ValueKind!=(post?JsonValueKind.False:JsonValueKind.True) ||
            q.P("InfluenceCost").D() is not decimal price || price<0 ||
            NativeDecimal(e.P("InfluenceStockRaw"),scale) is not decimal influence ||
            influence!=e.P("InfluenceStockExact").D() || influence!=e.P("InfluenceStock").D() ||
            view.List("Settlements").Where(x=>x.P("SettlementGuid").Value()==place).ToArray() is not [var city] ||
            city.S("Status")!="City" || width<=0 || m.I("WorldHeight")<=0 ||
            city.I("Column")<0 || city.I("Column")>=width || city.I("Row")<0 || city.I("Row")>=m.I("WorldHeight") ||
            city.I("TileIndex")!=city.I("Column")+(long)width*city.I("Row") || city.I("MainTerritoryIndex")<0 ||
            !view.P("Map").B("HexTilesIncluded") ||
            view.P("Map").List("ExploredHexTiles").Where(h=>h.I("TileIndex")==city.I("TileIndex")).ToArray() is not [var hex] ||
            hex.I("Column")!=city.I("Column") || hex.I("Row")!=city.I("Row") || hex.S("VisibilityState")!="LiveVisible" ||
            hex.I("TerritoryIndex")!=city.I("MainTerritoryIndex") ||
            city.At("LiveMeasures.ExactYields.Population").D() is not decimal pop || pop<0 || pop!=city.P("Population").D() ||
            city.At("LiveMeasures.Growth.Net").D() is not decimal net || net!=city.P("GrowthNet").D())return null;
        int? clock=q.P("CooldownTurns").Known()?q.I("CooldownTurns"):null;
        int? gain=q.P("PopulationGain").Known()?q.I("PopulationGain"):null;
        if(gain is <0 or int.MaxValue || clock is <0 or int.MaxValue ||
            (post?clock is not >0 || !q.S("FailureFlags").Split(',',StringSplitOptions.TrimEntries).Contains("ActionNotReady"):
                  clock is >0 || q.S("FailureFlags")!="None"))return null;
        return new(f,scale,place,city,influence,price,pop,gain,net,clock);
    }

    static bool MigrationPair(ActionWitness w,out MigrationPoint a,out MigrationPoint b)
    {
        a=b=null!;J param=w.Parameters,arg=w.Args,ticket=w.Primary;
        string id=param.S("settlementGuid");
        var x=w.Before.P("Meta");var y=w.After.P("Meta");
        if(w.Kind!="use_affinity_ability" || w.Order!="OrderStealPopulationWithFarmerAffinity" ||
            !SuccessfulOrder(ticket) || ticket.S("OrderType")!=w.Order || ticket.S("ActionType")!=w.Kind || ticket.S("ActionId")=="" ||
            !PositiveId(id) || arg.P("cityId").Value()!=id || param.S("ability")!=MigrationId || arg.S("ability")!=MigrationId ||
            !UniqueKeys(arg) || !UniqueKeys(param) || param.EnumerateObject().Count()!=2 || arg.EnumerateObject().Count()!=2 ||
            new[]{"GameId","LoadId","BridgeVersion"}.Any(k=>string.IsNullOrWhiteSpace(x.S(k)) || x.S(k)!=y.S(k)) ||
            new[]{"WorldWidth","WorldHeight","NumberOfMajorEmpires"}.Any(k=>x.I(k)<=0 || x.I(k)!=y.I(k)) ||
            x.P("SeatObservationSequence").D() is not decimal seq || seq<=0 || !(y.P("SeatObservationSequence").D()>seq) ||
            MigrationAt(w.Before,id,w.T,w.Seat,false) is not {} first || MigrationAt(w.After,id,w.T,w.Seat,true) is not {} last ||
            first.Frame>=w.Frame || last.Frame!=w.Frame || first.Scale!=last.Scale || first.City.I("TileIndex")!=last.City.I("TileIndex") ||
            first.Influence<first.Price || first.Influence-last.Influence!=first.Price || last.Pop<=first.Pop ||
            first.Gain is int change && last.Pop-first.Pop!=change)return false;
        a=first;b=last;return true;
    }

    static bool? MigrationBody(string body,MigrationPoint a,MigrationPoint b)
    {
        string front=$"SUCCESS: {MigrationId} (cityId={a.Place}) | Population {Number(a.Pop)} → {Number(b.Pop)} | "+
            $"Influence {Number(a.Influence)} → {Number(b.Influence)} | Net food ";
        string suffix=$" | CooldownRemaining={b.Clock}t";
        string quoted=a.Gain is int increase?$"+{increase} Population, ":"";
        string head=body.Split('\n')[0].TrimEnd('\r');
        if(new[]{"SUCCESS: ",MigrationId," | Population "," | Influence "," | Net food "," | CooldownRemaining="}
            .Any(k=>body.Split(k).Length!=2) || body.Split(" | Preview ").Length!=head.Split(" | Preview ").Length)return false;
        // The old first line reported the resulting rate. An independent
        // city summary can additionally contain the earlier food rate.
        if(head==front+Number(b.Food)+"/t"+suffix)return null;
        return head==front+$"{Number(a.Food)} → {Number(b.Food)}/t | Preview {quoted}cost {Number(a.Price)} Influence"+
            $" | F{a.Frame} -> F{b.Frame} observed net changes."+suffix;
    }

    void CheckMigration(ActionWitness w)
    {
        bool found=MigrationPair(w,out var a,out var b);
        CheckValue("GameEffect",w.T,w.Seat,w.Round,w.Frame,"MigrationCityAndPayment","yes",found?"yes":"no",found?null:"UnboundMigration");
        if(!found)return;
        var result=MigrationBody(w.Body,a,b);
        CheckValue("FeedbackFacts",w.T,w.Seat,w.Round,w.Frame,"MigrationPopulationFundsFoodAndClock","exact",
            result!=false?"exact":"different",w.Delivery);
        CheckValue("MigrationPreview",w.T,w.Seat,w.Round,w.Frame,"QuotedGainPriceAndFrames","yes",result==true?"yes":"no",
            w.Delivery??(result==null?"NoInlineQuote":null));
    }

    static TargetAssessment MigrationTarget(ActionWitness w,SimulationWitness a,SimulationWitness b)
    {
        if(!MigrationPair(w,out var first,out var last) || !WitnessPair(a,b,w.T,w.Seat,first.Frame,last.Frame) ||
            first.Scale!=a.Scale || a.Width!=w.Before.At("Meta.WorldWidth").D() || a.Height!=w.Before.At("Meta.WorldHeight").D())
            return Unread("NoBoundMigration");
        if(a.Actual.I("EconomicReadback")!=1 || b.Actual.I("EconomicReadback")!=1)return Unread("NoEconomyChannel");
        bool Verify(SimulationWitness s,MigrationPoint city){
            J town=Identified(s.Actual,"Settlements",city.Place);
            return town.S("Status")=="City" && ExactSite(town,city.City,s.Width,s.Height) &&
                NativeDecimal(s.Actual.At("Balances.Influence"),s.Scale)==city.Influence &&
                NativeDecimal(town.At("Output.Population"),s.Scale)==city.Pop &&
                NativeDecimal(town.At("Output.Growth"),s.Scale)==city.Food;
        }
        return Observed(Verify(a,first) && Verify(b,last),"MigrationCityPopulationGrowthAndInfluence");
    }
}
