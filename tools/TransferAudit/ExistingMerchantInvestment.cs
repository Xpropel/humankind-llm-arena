using System.Globalization;
using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    // Player-visible investment in one existing luxury extractor. This is not
    // a purchase, a construction witness or a statement about another treasury.
    sealed record MerchantPoint(int Tile,int Deposit,int Territory,int Holder,string District,string Resource,
        decimal Money,decimal Influence,int Uses,decimal Cost,decimal Threshold,J Quote);

    static bool ExternalInvestment(ActionWitness w)=>w.Kind=="invest_resource_deposit" &&
        w.Order=="OrderResourceDepositInvestment" && w.Parameters.S("buyout")=="false" &&
        w.Args.S("ability")=="merchant_power_investor" && w.Before.At("EraAndCulture.PowerInvestor").List("Deposits")
            .Any(q=>q.S("Outcome")=="InvestInOtherMajorExtractor" && q.P("TileIndex").Value()==w.Parameters.S("tileIndex"));

    static MerchantPoint? ReadMerchantPoint(ActionWitness w,J v,bool finished)
    {
        var m=v.P("Meta");var map=v.P("Map");var e=v.P("Economy");var era=v.P("EraAndCulture");var meter=era.P("PowerInvestor");
        int width=m.I("WorldWidth"),height=m.I("WorldHeight"),x=w.Args.I("x"),y=w.Args.I("y"),scale=e.I("FixedPointScale");
        bool Measure(J row,string key,out decimal value)=>Price39(row,key,out value) &&
            value<int.MaxValue/(decimal)scale && value*scale==decimal.Truncate(value*scale);
        if(!UniqueKeys(v) || m.I("EmpireIndex")!=w.Seat || w.Seat<0 || w.Seat>=m.I("NumberOfMajorEmpires") ||
            m.I("Turn")!=w.T || w.T<1 || m.P("WorldSeed").Known() || !m.B("IsAlive") ||
            m.P("EmpireGuid").ValueKind!=JsonValueKind.Number || !PositiveId(m.P("EmpireGuid").Value()) ||
            !HasRows(v,"UnavailableSections") || v.List("UnavailableSections").Any() ||
            width<=0 || height<=0 || (long)width*height>int.MaxValue || x<0 || x>=width || y<0 || y>=height ||
            !map.B("HexTilesIncluded") || !HasRows(map,"ExploredHexTiles") || !HasRows(map,"ExploredTerritories") ||
            scale<=0 || !Measure(e,"MoneyStock",out var cash) || cash!=PlayerCash(v) ||
            !Measure(e,"InfluenceStock",out var influence) || NativeDecimal(e.P("InfluenceStockRaw"),scale)!=influence ||
            era.S("AffinityOrientation")!="Merchant" || meter.I("ViewerEmpireIndex")!=w.Seat || meter.I("Turn")!=w.T ||
            meter.I("CompletedInvestments") is <0 or int.MaxValue || !HasRows(meter,"Deposits") ||
            !Measure(meter,"Stock",out var stock) || !Measure(meter,"Threshold",out var threshold) || threshold<=0 ||
            !Measure(meter,"InfluenceCost",out var price) || price<=0 || stock!=(finished?0:threshold) ||
            meter.S("FailureFlags")!=(finished?"ActionNotReady":"None"))return null;

        int tile=y*width+x;
        bool Here(J r)=>r.I("TileIndex")==tile || r.I("Column")==x && r.I("Row")==y;
        if(w.Parameters.S("tileIndex")!=tile.ToString(CultureInfo.InvariantCulture) ||
            map.List("ExploredHexTiles").Where(Here).Take(2).ToArray() is not [var h] || h.I("TileIndex")!=tile ||
            !ExactSite(h,h,width,height) || h.S("VisibilityState")!="LiveVisible" || h.I("TerritoryIndex")<0 ||
            h.S("DistrictName")!="Extension_Base_Luxury" || h.P("VisibleDistrictGuid").ValueKind!=JsonValueKind.Number ||
            !PositiveId(h.P("VisibleDistrictGuid").Value()) || h.I("ResourceDepositIndex")<0)return null;
        int deposit=h.I("ResourceDepositIndex"),ter=h.I("TerritoryIndex");string district=h.P("VisibleDistrictGuid").Value();
        var lands=map.List("ExploredTerritories");
        if(w.Parameters.S("depositIndex")!=deposit.ToString(CultureInfo.InvariantCulture) ||
            map.List("ExploredHexTiles").Count(r=>r.I("ResourceDepositIndex")==deposit ||
                r.P("VisibleDistrictGuid").Value()==district)!=1 ||
            lands.Where(r=>r.I("TerritoryIndex")==ter).Take(2).ToArray() is not [var land] || land.S("SettlementStatus")!="City" ||
            lands.SelectMany(l=>l.List("ExploredResourceDeposits")).Where(d=>Here(d)||d.I("DepositIndex")==deposit)
                .Take(2).ToArray() is not [var point] || point.I("TileIndex")!=tile || point.I("TerritoryIndex")!=ter ||
            point.I("DepositIndex")!=deposit || !ExactSite(h,point,width,height) || point.I("OwnerEmpireIndex")!=land.I("OwnerEmpireIndex") ||
            point.P("IsStrategic").ValueKind!=JsonValueKind.False || !point.B("ExtractorStateKnown") ||
            !point.B("HasExtractor") || point.P("IsRansacked").ValueKind!=JsonValueKind.False)return null;
        int owner=point.I("OwnerEmpireIndex");string key=point.S("ResourceName");
        if(owner<0 || owner==w.Seat || owner>=m.I("NumberOfMajorEmpires") ||
            m.List("KnownFameStandings").Count(row=>row.I("EmpireIndex")==owner)!=1 ||
            key.Length!=10 || !key.StartsWith("Resource",StringComparison.Ordinal) || !key[8..].All(char.IsAsciiDigit) ||
            h.S("ResourceDepositName")!=key || h.P("OwnerEmpireIndex").Known() && h.I("OwnerEmpireIndex")!=owner ||
            e.List("Resources").Where(row=>row.S("MapResourceName")==key).Take(2).ToArray() is not [var good] ||
            !good.B("HasAppeared") || !good.B("IsDiscovered") || good.B("HaveGodAccess") ||
            good.P("IsStrategic").ValueKind!=JsonValueKind.False)return null;

        J q=default;
        var offers=meter.List("Deposits").ToArray();
        if(finished){
            if(offers.Length!=0)return null;
        }else{
            if(price>influence || offers.Any(z=>z.I("ViewerEmpireIndex")!=w.Seat || z.I("TileIndex")<0 ||
                z.I("TileIndex")>=(long)width*height || z.I("DepositIndex")<0) ||
                new[]{"TileIndex","DepositIndex"}.Any(k=>offers.Select(z=>z.I(k)).Distinct().Count()!=offers.Length) ||
                offers.Where(z=>z.I("TileIndex")==tile || z.I("DepositIndex")==deposit).Take(2).ToArray() is not [var selected])return null;
            q=selected;
            if(q.I("TileIndex")!=tile || q.I("DepositIndex")!=deposit || q.I("OwnerEmpireIndex")!=owner ||
                q.S("Resource")!=key || q.S("Outcome")!="InvestInOtherMajorExtractor" || q.S("FailureFlags")!="None" ||
                q.S("AffinityFlags")!="None" || !Measure(q,"InfluenceCost",out var cost) || cost!=price ||
                !Measure(q,"MoneyGain",out var gain) || gain<=0 || !Measure(q,"OwnerMoneyGain",out _) ||
                !Measure(q,"TradeRoads",out _) || new[]{"LifetimeGain","PatronageGain"}.Any(k=>q.P(k).Known() || q.P(k+"Exact").Known()) ||
                w.Parameters.S("review")!=InvestorReview(meter,q,false))return null;
        }
        return new(tile,deposit,ter,owner,district,key,cash,influence,meter.I("CompletedInvestments"),price,threshold,q);
    }

    static (MerchantPoint A,MerchantPoint B)? MerchantReadings(ActionWitness w,J order,J tool,int slot,int count)
    {
        var a=w.Before.P("Meta");var b=w.After.P("Meta");var t=w.Primary;
        if(!ExternalInvestment(w) || !OwnSingleActionBound(w,order,tool,slot,count,"use_affinity") ||
            tool.S("ToolCallId")!=order.S("ActionId") || !DraftCancellationClock(tool,w.Before,w.After) ||
            !SuccessfulOrder(order) || !SuccessfulOrder(t) || !UniqueKeys(t) || !UniqueKeys(w.Parameters) || !UniqueKeys(w.Args) ||
            w.Args.ValueKind!=JsonValueKind.Object || w.Parameters.ValueKind!=JsonValueKind.Object ||
            w.Args.EnumerateObject().Count()!=3 || w.Parameters.EnumerateObject().Count()!=4 ||
            t.S("OrderType")!=w.Order || t.S("ActionType")!=w.Kind || t.I("OutcomeKind")!=1 ||
            t.EnumerateObject().Any(k=>k.Value.Known() && (k.Name.StartsWith("Observed",StringComparison.Ordinal) ||
                k.Name=="EngagementReceipt")) || a.S("BridgeVersion")!="0.6.20" ||
            new[]{"GameId","LoadId","BridgeVersion"}.Any(k=>string.IsNullOrWhiteSpace(a.S(k)) || a.S(k)!=b.S(k)) ||
            new[]{"WorldWidth","WorldHeight","WorldWrap","NumberOfMajorEmpires","EmpireGuid"}.Any(k=>!SameData(a.P(k),b.P(k))) ||
            !IsReadyFlag(a,"WorldWrap") || a.I("SandboxFrame")<0 || b.I("SandboxFrame")!=w.Frame ||
            w.Before.P("Economy").I("FixedPointScale")!=w.After.P("Economy").I("FixedPointScale") ||
            ReadMerchantPoint(w,w.Before,false) is not {} old || ReadMerchantPoint(w,w.After,true) is not {} now ||
            old.Tile!=now.Tile || old.Deposit!=now.Deposit || old.Territory!=now.Territory || old.Holder!=now.Holder ||
            old.Resource!=now.Resource || old.District!=now.District || old.Cost!=now.Cost || old.Threshold!=now.Threshold ||
            old.Uses+1!=now.Uses || old.Influence-now.Influence!=old.Cost ||
            now.Money-old.Money!=old.Quote.P("MoneyGainExact").D())return null;
        return (old,now);
    }

    // The owner's field in this line is the investor-visible quotation only.
    // No owner view, simulation balance, settlement income or transfer is read.
    static bool MerchantFeedback(ActionWitness w,J tool,MerchantPoint a,MerchantPoint b)
    {
        if(w.Delivery!=null || VerifiedBody(tool.P("Delivery"),w.Body)!=w.Body ||
            !HasRows(w.After,"Settlements") || w.After.List("Settlements").Any(s=>
                s.P("OwnerEmpireIndex").Known() && s.I("OwnerEmpireIndex")!=w.Seat) ||
            FoodForecast(w,b.Money) is not {Length:>0} forecast)return false;
        string Show(string key,bool signed){
            decimal n=a.Quote.P(key+"Exact").D()!.Value;return (signed && n>0?"+":"")+Number(n);
        }
        string message=FormattableString.Invariant($"Investment in existing extractor recorded at ({w.Args.I("x")},{w.Args.I("y")}) · InvestInOtherMajorExtractor · use #{b.Uses} · quoted {a.Cost:G29} Influence")+
            $" · own Money {Show("MoneyGain",true)} · resource owner Money {Show("OwnerMoneyGain",true)} · trade roads {Show("TradeRoads",false)}"+
            $". Observed net Money change {Number(b.Money-a.Money)}.";
        string update="- **Updated this turn** Money="+Number(b.Money)+", Influence="+Number(b.Influence);
        return w.Primary.S("VerificationMessage")==message && w.Body=="SUCCESS: "+message+"\n"+update+"\n"+forecast;
    }

    void CheckExternalInvestment(ActionWitness w,J row,J tool,int slot,int count)
    {
        var seen=MerchantReadings(w,row,tool,slot,count);
        CheckValue("GameEffect",w.T,w.Seat,w.Round,w.Frame,"PowerInvestor.VisibleInvestmentAndOwnBalances",
            "bound",seen!=null?"bound":"",seen==null?"UnboundVisibleInvestment":null);
        if(seen is not {} pair)return;
        bool delivered=MerchantFeedback(w,tool,pair.A,pair.B);
        CheckValue("FeedbackFacts",w.T,w.Seat,w.Round,w.Frame,"PowerInvestor.ExistingSiteOwnQuoteAndBalances",
            "exact",delivered?"exact":"",w.Delivery??(delivered?null:"UnboundInvestmentText"));
    }
}
