using System.Text.Json;
using System.Globalization;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    // Only the merchant's own newly built strategic extractor. Existing facilities,
    // investments in other empires and construction buyouts have different evidence.
    sealed record InvestorSite(J Home,string Place,string District,string Item,string Resource,string Ledger,
        int Territory,int Tile,int Deposit,int X,int Y,int Uses,decimal Price,decimal Money,decimal Influence,
        decimal Produced,decimal Access);
    sealed record InvestorChange(InvestorSite Before,InvestorSite After);

    // Both translators use PopulateDepositInvestmentParams. Keep each tool's exact selector.
    static string? InvestorTool(ActionWitness w){
        var a=w.Args;
        if(w.Kind!="invest_resource_deposit" || w.Order!="OrderResourceDepositInvestmentBuyout" ||
            w.Parameters.S("buyout")!="true" || a.ValueKind!=JsonValueKind.Object || !UniqueKeys(a) ||
            a.EnumerateObject().Count()!=3 || a.I("x")<0 || a.I("y")<0)return null;
        return a.S("op")=="invest" ? "develop_deposit" :
            a.S("ability")=="merchant_power_investor" ? "use_affinity" : null;
    }
    static bool InvestorAction(ActionWitness w)=>InvestorTool(w)!=null;

    // Bind the requested order class. A missing meter uses F?, never D0.
    static string InvestorReview(J meter,J q,bool build=true){
        static string V(J r,string key)=>r.P(key+"Exact").D() is decimal amount
            ?"D"+Number(amount):"F"+FloatTag(r.P(key));
        return Digest(string.Join("|",meter.I("ViewerEmpireIndex"),meter.I("Turn"),meter.I("CompletedInvestments"),
            meter.S("FailureFlags"),V(meter,"Stock"),V(meter,"Threshold"),V(meter,"InfluenceCost"),
            q.I("OwnerEmpireIndex"),q.I("DepositIndex"),q.I("TileIndex"),q.S("Resource"),q.S("Outcome"),
            V(q,"InfluenceCost"),V(q,"MoneyGain"),V(q,"OwnerMoneyGain"),V(q,"TradeRoads"),V(q,"LifetimeGain"),
            V(q,"PatronageGain"),q.S("FailureFlags"),q.S("AffinityFlags"),build.ToString()));
    }

    static InvestorSite? InvestorEndpoint(ActionWitness w,J v,bool built)=>InvestorEndpointAt(w,v,built,false);
    static InvestorSite? InvestorEndpointAt(ActionWitness w,J v,bool built,bool ownFoggedInput){
        var m=v.P("Meta");var map=v.P("Map");var e=v.P("Economy");var era=v.P("EraAndCulture");var meter=era.P("PowerInvestor");
        int x=w.Args.I("x"),y=w.Args.I("y"),width=m.I("WorldWidth"),height=m.I("WorldHeight"),scale=e.I("FixedPointScale");
        bool Flag(J j,string k,bool b)=>j.P(k).ValueKind==(b?JsonValueKind.True:JsonValueKind.False);
        bool Identity(J j,string k)=>j.P(k).ValueKind==JsonValueKind.Number && j.P(k).TryGetUInt64(out var n) && n>0;
        bool InRange(decimal value)=>value>=0 && value<int.MaxValue/(decimal)scale && decimal.Truncate(value*scale)==value*scale;
        if(!UniqueKeys(v) || m.I("Turn")!=w.T || m.I("EmpireIndex")!=w.Seat || !m.B("IsAlive") ||
            !Identity(m,"EmpireGuid") || w.Seat<0 || w.Seat>=m.I("NumberOfMajorEmpires") || m.P("WorldSeed").Known() ||
            width<1 || height<1 || (long)width*height>int.MaxValue || x<0 || y<0 || x>=width || y>=height ||
            !HasRows(v,"UnavailableSections") || v.List("UnavailableSections").Any() || !map.B("HexTilesIncluded") ||
            !HasRows(v,"Settlements") || !HasRows(map,"ExploredTerritories") || !HasRows(map,"ExploredHexTiles") ||
            !HasRows(e,"Resources") || scale<=0 || !Price39(e,"MoneyStock",out var cash) || PlayerCash(v)!=cash ||
            !Price39(e,"InfluenceStock",out var influence) || NativeDecimal(e.P("InfluenceStockRaw"),scale)!=influence ||
            era.S("AffinityOrientation")!="Merchant" || meter.I("ViewerEmpireIndex")!=w.Seat || meter.I("Turn")!=w.T ||
            meter.I("CompletedInvestments") is <0 or int.MaxValue || !HasRows(meter,"Deposits") ||
            !Price39(meter,"InfluenceCost",out var price) || price<=0 || !InRange(price) ||
            !Price39(meter,"Threshold",out var threshold) || threshold<=0 || !InRange(threshold))return null;
        int tile=y*width+x;
        if(w.Parameters.S("tileIndex")!=tile.ToString(CultureInfo.InvariantCulture) ||
            map.List("ExploredHexTiles").Where(h=>h.I("TileIndex")==tile || h.I("Column")==x && h.I("Row")==y)
                .Take(2).ToArray() is not [var hex] || hex.I("TileIndex")!=tile || !ExactSite(hex,hex,width,height) ||
            hex.S("VisibilityState")!=(ownFoggedInput && !built?"ExploredFogged":"LiveVisible") || hex.I("TerritoryIndex")<0 || hex.I("ResourceDepositIndex")<0)return null;
        int territory=hex.I("TerritoryIndex"),deposit=hex.I("ResourceDepositIndex");
        string resource=hex.S("ResourceDepositName");
        var land=map.List("ExploredTerritories").ToArray();
        bool Here(J r)=>r.I("TileIndex")==tile || r.I("DepositIndex")==deposit || r.I("Column")==x && r.I("Row")==y;
        if(!MemoryName(resource) || w.Parameters.S("depositIndex")!=deposit.ToString(CultureInfo.InvariantCulture) ||
            map.List("ExploredHexTiles").Count(h=>h.I("ResourceDepositIndex")==deposit)!=1 ||
            land.Where(t=>t.I("TerritoryIndex")==territory).Take(2).ToArray() is not [var t] || t.I("OwnerEmpireIndex")!=w.Seat ||
            !Identity(t,"SettlementGuid") || t.S("SettlementStatus") is not ("City" or "Camp") ||
            land.SelectMany(r=>r.List("ExploredResourceDeposits")).Count(Here)!=1 ||
            t.List("ExploredResourceDeposits").Where(Here).Take(2).ToArray() is not [var d] ||
            d.I("TerritoryIndex")!=territory || d.I("OwnerEmpireIndex")!=w.Seat || d.I("DepositIndex")!=deposit ||
            !ExactSite(hex,d,width,height) || d.S("ResourceName")!=resource || !d.B("ExtractorStateKnown") ||
            !Flag(d,"HasExtractor",built) || !Flag(d,"IsRansacked",false))return null;
        string place=t.P("SettlementGuid").Value();
        var towns=v.List("Settlements").ToArray();
        if(towns.Where(z=>z.P("SettlementGuid").Value()==place).Take(2).ToArray() is not [var home] ||
            home.S("Status")!=t.S("SettlementStatus") || !ExactSite(home,home,width,height) || home.I("TileIndex")!=t.I("SettlementCenterTileIndex") ||
            towns.Any(z=>!HasRows(z,"Districts") || !HasRows(z,"DepositDevelopmentOptions")) ||
            towns.SelectMany(z=>z.List("DepositDevelopmentOptions")).Count(Here)!=1 ||
            home.List("DepositDevelopmentOptions").Where(Here).Take(2).ToArray() is not [var option] ||
            option.S("ResourceName")!=resource || option.I("TerritoryIndex")!=territory || option.I("DepositIndex")!=deposit ||
            !ExactSite(hex,option,width,height) || !Flag(option,"AlreadyExtracted",built) || !option.B("IsStrategic") ||
            !option.B("ExtractionUnlocked"))return null;
        string ledger=option.S("NormalizedResourceId"),item=option.S("ExtractorDefinitionName");
        if(!MemoryName(ledger) || !ledger.StartsWith("Strategic",StringComparison.Ordinal) || !MemoryName(item) ||
            e.List("Resources").Where(u=>u.S("Name")==ledger || u.S("MapResourceName")==resource).Take(2).ToArray() is not [var row] ||
            row.S("Name")!=ledger || row.S("MapResourceName")!=resource || !row.B("HasAppeared") || !row.B("IsDiscovered") ||
            !row.B("IsStrategic") || !row.B("IsExtractionUnlocked") || row.P("ProducedAccessCount").D() is not decimal own ||
            row.P("TotalAccessCountExact").D() is not decimal total || !InRange(own) || !InRange(total) ||
            row.P("TotalAccessCount").D()!=total)return null;
        bool SameCell(J r)=>r.I("TileIndex")==tile || r.I("Column")==x && r.I("Row")==y;
        var districts=towns.SelectMany(z=>z.List("Districts")).ToArray();
        string district=hex.P("VisibleDistrictGuid").Value();
        if(!built){
            if(district!="" || hex.P("VisibleDistrictGuid").ValueKind!=JsonValueKind.Null ||
                hex.P("DistrictName").ValueKind!=JsonValueKind.String || hex.S("DistrictName")!="" ||
                home.S("Status")=="City" && districts.Any(SameCell) || meter.S("FailureFlags")!="None" || price>influence ||
                (meter.P("StockExact").Known() || meter.P("Stock").Known()) && !Price39(meter,"Stock",out _) ||
                meter.List("Deposits").Any(r=>r.I("ViewerEmpireIndex")!=w.Seat || r.I("TileIndex")<0 || r.I("DepositIndex")<0) ||
                new[]{"TileIndex","DepositIndex"}.Any(k=>meter.List("Deposits").GroupBy(r=>r.I(k)).Any(g=>g.Count()!=1)) ||
                meter.List("Deposits").Where(Here).Take(2).ToArray() is not [var q] || q.I("TileIndex")!=tile ||
                q.I("DepositIndex")!=deposit || q.I("OwnerEmpireIndex")!=w.Seat || q.S("Resource")!=resource ||
                q.S("FailureFlags")!="None" || q.S("AffinityFlags")!="None" || q.S("Outcome")!="BuildExtractorForMe" ||
                !Price39(q,"InfluenceCost",out var amount) || amount!=price ||
                new[]{"MoneyGain","OwnerMoneyGain","TradeRoads","PatronageGain","LifetimeGain"}.Any(k=>q.P(k).Known() || q.P(k+"Exact").Known()) ||
                w.Parameters.S("review")!=InvestorReview(meter,q))return null;
        }else{
            if(!Identity(hex,"VisibleDistrictGuid") || hex.S("DistrictName")!=item ||
                meter.S("FailureFlags")!="ActionNotReady" || meter.List("Deposits").Any() || !Price39(meter,"Stock",out var stock) || stock!=0 ||
                map.List("ExploredHexTiles").Count(h=>h.P("VisibleDistrictGuid").Value()==district)!=1 ||
                districts.Count(r=>SameCell(r) || r.P("DistrictGuid").Value()==district)!=1 ||
                home.List("Districts").Where(SameCell).Take(2).ToArray() is not [var made] ||
                !Identity(made,"DistrictGuid") || made.P("DistrictGuid").Value()!=district || !ExactSite(hex,made,width,height) ||
                !made.B("ExtractResource") || made.S("DefinitionName")!=item || made.S("InactiveFlags")!="None" ||
                made.P("IsOwnedByCity").Known() && !made.B("IsOwnedByCity") ||
                made.S("ExtractorResourceName") is {Length:>0} code && code!=resource && code!=ledger)return null;
        }
        return new(home,place,district,item,resource,ledger,territory,tile,deposit,x,y,meter.I("CompletedInvestments"),price,cash,influence,own,total);
    }

    static InvestorChange? ReadInvestor(ActionWitness w)=>ReadInvestorPair(w,false);
    static InvestorChange? ReadInvestorPair(ActionWitness w,bool ownFoggedInput){
        var a=w.Before.P("Meta");var b=w.After.P("Meta");var p=w.Parameters;var arg=w.Args;var ticket=w.Primary;
        if(!InvestorAction(w) || w.T<=0 || !UniqueKeys(p) || !UniqueKeys(arg) || !UniqueKeys(ticket) ||
            p.ValueKind!=JsonValueKind.Object || arg.ValueKind!=JsonValueKind.Object ||
            p.EnumerateObject().Count()!=4 || arg.EnumerateObject().Count()!=3 || !SuccessfulOrder(ticket) ||
            ticket.S("OrderType")!=w.Order || ticket.S("ActionType")!=w.Kind || ticket.S("ActionId")=="" || ticket.I("OutcomeKind")!=1 ||
            ticket.EnumerateObject().Any(k=>k.Value.Known() && (k.Name.StartsWith("Observed",StringComparison.Ordinal) ||
                k.Name=="EngagementReceipt")) || new[]{"GameId","LoadId","BridgeVersion"}.Any(k=>a.S(k)=="" || a.S(k)!=b.S(k)) ||
            new[]{"WorldWidth","WorldHeight","NumberOfMajorEmpires","EmpireGuid","WorldWrap"}.Any(k=>!SameData(a.P(k),b.P(k))) ||
            !IsReadyFlag(a,"WorldWrap") || a.I("SeatObservationSequence")<=0 || a.I("SeatObservationSequence")>=b.I("SeatObservationSequence") ||
            a.I("SandboxFrame")<0 || a.I("SandboxFrame")>=w.Frame || b.I("SandboxFrame")!=w.Frame ||
            Stamp(a,"CapturedAtUtc") is not {} first || Stamp(b,"CapturedAtUtc") is not {} last || first>=last ||
            w.Before.P("Economy").I("FixedPointScale")!=w.After.P("Economy").I("FixedPointScale") ||
            InvestorEndpointAt(w,w.Before,false,ownFoggedInput) is not {} old || InvestorEndpoint(w,w.After,true) is not {} now ||
            old.Place!=now.Place || old.Home.S("Status")!=now.Home.S("Status") || old.Home.I("TileIndex")!=now.Home.I("TileIndex") || old.Item!=now.Item ||
            old.Territory!=now.Territory || old.Deposit!=now.Deposit || old.Resource!=now.Resource || old.Ledger!=now.Ledger ||
            old.Uses+1!=now.Uses || old.Price!=now.Price ||
            !SameData(w.Before.At("EraAndCulture.PowerInvestor.ThresholdExact"),w.After.At("EraAndCulture.PowerInvestor.ThresholdExact")) ||
            (old.Home.S("Status")=="Camp" ? !InvestorCampPair(w,old,now) :
                w.Before.List("Settlements").SelectMany(z=>z.List("Districts")).Any(d=>d.P("DistrictGuid").Value()==now.District)) ||
            w.Before.P("Map").List("ExploredHexTiles").Any(h=>h.P("VisibleDistrictGuid").Value()==now.District))return null;
        return new(old,now);
    }
}
