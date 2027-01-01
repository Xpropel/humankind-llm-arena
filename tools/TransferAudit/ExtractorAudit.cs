using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    // The same order is used for a money purchase in the city menu and an
    // extractor selected by site. Rebuild the latter's typed review from
    // the sole matching site, including zero-valued quoted components.
    static string DepositReview(J d,int seat,int turn,string place,string currency)
    {
        string Flag(string key)=>d.P(key).ValueKind switch{JsonValueKind.True=>"True",JsonValueKind.False=>"False",_=>""};
        string[] amounts=["InfluenceInstantCost","InfluenceBuyoutCost","MoneyInstantCost","MoneyBuyoutCost",
            "PopulationCost","PopulationInstantCost","InfluenceTotalCost","MoneyTotalCost"];
        var fields=new List<string>{seat.ToString(),turn.ToString(),place,d.P("TileIndex").Value(),
            d.P("DepositIndex").Value(),d.P("TerritoryIndex").Value(),d.S("ResourceName"),d.S("ExtractorDefinitionName"),currency,
            Flag("AlreadyExtracted"),Flag("CanBuyWithInfluence"),Flag("CanBuyWithMoney"),Flag("CanBuyWithPopulation")};
        foreach(var name in amounts)fields.Add(FloatTag(d.P(name)));
        fields.AddRange([PriceTag(d.P("InfluenceTotalExact")),PriceTag(d.P("MoneyTotalExact")),
            d.P("CatalogMatchCount").Value(),d.P("SimulationCatalogMatchCount").Value(),Flag("IsPlacementValid"),
            Flag("CanAffordInfluence"),Flag("CanAffordMoney"),Flag("CanAffordPopulation")]);
        var q=d.P("PurchaseChecks");
        if(q.Known()){
            if(q.ValueKind!=JsonValueKind.Object || !UniqueKeys(q))return "";
            fields.Add("ui1");
            fields.Add(q.S("SettlementStatus"));
            foreach(string key in new[]{"Captured","MoneyOrder","InfluenceOrder","PopulationOrder","MoneyChannel","InfluenceChannel","PopulationChannel"}){
                if(q.P(key).ValueKind is not (JsonValueKind.True or JsonValueKind.False or JsonValueKind.Null))return "";
                fields.Add(q.P(key).ValueKind switch{JsonValueKind.True=>"True",JsonValueKind.False=>"False",_=>""});
            }
        }
        return Digest(string.Join("|",fields));
    }

    sealed record ResourceSite(J Home,J Deposit,string Facility,decimal Own,decimal Total,decimal Money,decimal Influence);
    sealed record AppliedSite(string Place,int Tile,int X,int Y,string Resource,string Item,decimal PaidCash,
        decimal PaidInfluence,ResourceSite Initial,ResourceSite Last,string Currency);
    static ResourceSite? CheckSite(J v,int viewer,string place,int tile,int x,int y,string item,bool expect,bool alreadyQueued=false)
    {
        var m=v.P("Meta");var economy=v.P("Economy");var map=v.P("Map");
        int width=m.I("WorldWidth"),height=m.I("WorldHeight");
        if(x<0 || x>=width || y<0 || y>=height || tile!=x+(long)y*width || !map.B("HexTilesIncluded") ||
            !HasRows(v,"UnavailableSections") || v.List("UnavailableSections").Any() ||
            v.List("Settlements").Where(c=>c.P("SettlementGuid").Value()==place).Take(2).ToArray() is not [var home] ||
            home.S("Status") is not ("Camp" or "City") || !HasRows(home,"Districts") ||
            home.List("DepositDevelopmentOptions").Where(d=>d.I("TileIndex")==tile).Take(2).ToArray() is not [var site] ||
            site.I("Column")!=x || site.I("Row")!=y || site.I("DepositIndex")<0 || site.I("TerritoryIndex")<0 ||
            home.List("DepositDevelopmentOptions").Count(d=>d.I("DepositIndex")==site.I("DepositIndex"))!=1 ||
            site.P("AlreadyExtracted").ValueKind!=(expect?JsonValueKind.True:JsonValueKind.False) ||
            site.S("ExtractorDefinitionName")!=item || !site.B("ExtractionUnlocked") ||
            site.P("IsStrategic").ValueKind is not (JsonValueKind.True or JsonValueKind.False))return null;
        string name=site.S("NormalizedResourceId"),raw=site.S("ResourceName");
        if(name.Length is <1 or >64 || !name.All(char.IsAsciiLetterOrDigit) ||
            !name.StartsWith(site.B("IsStrategic")?"Strategic":"Luxury",StringComparison.Ordinal) || string.IsNullOrWhiteSpace(raw) ||
            map.List("ExploredTerritories").Where(t=>t.I("TerritoryIndex")==site.I("TerritoryIndex")).Take(2).ToArray() is not [var territory] ||
            territory.I("OwnerEmpireIndex")!=viewer || territory.P("SettlementGuid").Value()!=place ||
            territory.I("SettlementCenterTileIndex")!=home.I("TileIndex") ||
            map.List("ExploredHexTiles").Where(h=>h.I("TileIndex")==tile).Take(2).ToArray() is not [var cell] ||
            cell.I("Column")!=x || cell.I("Row")!=y || cell.I("TerritoryIndex")!=site.I("TerritoryIndex") ||
            cell.I("ResourceDepositIndex")!=site.I("DepositIndex") || cell.S("ResourceDepositName")!=raw ||
            cell.S("VisibilityState") is not ("LiveVisible" or "ExploredFogged") ||
            economy.List("Resources").Where(r=>r.S("Name")==name || r.S("MapResourceName")==raw).Take(2).ToArray() is not [var resource] ||
            resource.S("Name")!=name || resource.S("MapResourceName")!=raw || !resource.B("IsDiscovered") ||
            resource.P("IsStrategic").ValueKind!=site.P("IsStrategic").ValueKind || !resource.B("IsExtractionUnlocked") ||
            resource.P("ProducedAccessCount").D() is not decimal own || own<0 ||
            resource.P("TotalAccessCountExact").D() is not decimal total || total<0 || total!=resource.P("TotalAccessCount").D() ||
            PlayerCash(v) is not decimal money ||
            NativeDecimal(economy.P("InfluenceStockRaw"),economy.I("FixedPointScale")) is not decimal influence ||
            influence!=economy.P("InfluenceStockExact").D())return null;
        string guid=cell.P("VisibleDistrictGuid").Value();
        if(!expect){
            if(home.List("Districts").Any(d=>d.I("TileIndex")==tile && d.B("ExtractResource")))return null;
            // Already-queued construction cannot be placed again. Keep the full
            // placement checks for every direct purchase.
            if(!alreadyQueued && (!site.B("IsAvailable") || !site.B("IsPlacementValid") || site.I("CatalogMatchCount")!=1 ||
                site.I("SimulationCatalogMatchCount")!=1 || !site.B("IsInSettlementCatalog") ||
                new[]{"FailureFlags","FullFailureFlags","PlacementFailureFlags"}.Any(k=>site.S(k)!="None")))return null;
        }else if(cell.S("VisibilityState")!="LiveVisible" || cell.S("DistrictName")!=item || !PositiveId(guid) ||
                home.List("Districts").Where(d=>d.I("TileIndex")==tile || d.P("DistrictGuid").Value()==guid).Take(2).ToArray() is not [var built] ||
                built.P("DistrictGuid").Value()!=guid || built.I("TileIndex")!=tile || built.I("Column")!=x || built.I("Row")!=y ||
                built.S("DefinitionName")!=item || built.S("InactiveFlags")!="None" || !built.B("ExtractResource") ||
                built.S("ExtractorResourceName") is {Length:>0} on && on!=name && on!=raw)return null;
        return new(home,site,guid,own,total,money,influence);
    }

    static AppliedSite? ExtractorOrder(ActionWitness w,bool cityMenu=false)
    {
        var arg=w.Args;var p=w.Parameters;var a=w.Before.P("Meta");var b=w.After.P("Meta");
        var reply=w.Primary;var buy=reply.P("ObservedBuyout");string place=p.S("settlementGuid"),item=p.S("constructibleName");
        string currency=p.S("currency");int tile=buy.I("TileIndex"),x=arg.I("x"),y=arg.I("y");
        if(w.Kind!="buyout_available_construction" || w.Order!="OrderBuyoutAvailableConstruction" || !SuccessfulOrder(reply) ||
            w.T<1 || w.Seat<0 || !MemoryName(item) || !PositiveId(place) || currency is not ("Influence" or "Money") ||
            arg.ValueKind!=JsonValueKind.Object || p.ValueKind!=JsonValueKind.Object || !UniqueKeys(p) || !UniqueKeys(arg) ||
            arg.EnumerateObject().Count()!=6 || p.EnumerateObject().Count()!=5 ||
            (cityMenu ? !ReviewedCityChoice(arg,place,currency) :
                arg.S("cityId")!=place || arg.S("op")!="buyout" || arg.S("currency")!=currency) ||
            arg.S("item")!=item || x<0 || y<0 ||
            p.S("tileIndex")!=tile.ToString() || reply.S("ActionId")=="" || reply.S("ActionId")!=buy.S("ActionId") ||
            reply.S("ActionType")!=w.Kind || reply.S("OrderType")!=w.Order || buy.S("OrderType")!=w.Order ||
            buy.P("SettlementGuid").Value()!=place || !PositiveId(buy.P("ConstructionId").Value()) ||
            buy.S("DefinitionName")!=item || buy.S("OrderCurrencyType")!=currency || buy.S("HasBeenBuyWith")!=currency ||
            !buy.B("HasBeenBoughtOut") || !buy.B("Completed") || buy.S("FailureFlags")!="None" ||
            buy.P("MoneyPaidExact").D() is not decimal cash || cash<0 || buy.P("InfluencePaidExact").D() is not decimal paid || paid<0 ||
            new[]{"CompletionPopulationInvestedExact","CompletionMoneyPaidExact","Project","PopulationInvested"}.Any(k=>buy.P(k).Known()) ||
            buy.I("Turn")!=w.T || buy.I("ViewerEmpireIndex")!=w.Seat || buy.S("GameId")=="" || buy.S("LoadId")=="" ||
            new[]{a,b}.Any(m=>m.I("Turn")!=w.T || m.I("EmpireIndex")!=w.Seat || m.S("GameId")!=buy.S("GameId") ||
                m.S("LoadId")!=buy.S("LoadId") || m.I("WorldWidth")!=a.I("WorldWidth") || m.I("WorldHeight")!=a.I("WorldHeight")) ||
            a.I("SandboxFrame")<0 || a.I("SandboxFrame")>=w.Frame || b.I("SandboxFrame")!=w.Frame ||
            a.P("SeatObservationSequence").D() is not decimal seq || seq<=0 || !(b.P("SeatObservationSequence").D()>seq) ||
            w.Before.At("Economy.FixedPointScale").D()!=w.After.At("Economy.FixedPointScale").D() ||
            CheckSite(w.Before,w.Seat,place,tile,x,y,item,false) is not {} old ||
            CheckSite(w.After,w.Seat,place,tile,x,y,item,true) is not {} now ||
            old.Home.S("Status")!=now.Home.S("Status") || old.Home.I("TileIndex")!=now.Home.I("TileIndex") ||
            new[]{"NormalizedResourceId","ResourceName","DepositIndex","TerritoryIndex"}.Any(k=>old.Deposit.P(k).Value()!=now.Deposit.P(k).Value()) ||
            old.Deposit.P("PurchaseChecks").Known() && (old.Deposit.At("PurchaseChecks.SettlementStatus").Value()!=old.Home.S("Status") ||
                !old.Deposit.P("PurchaseChecks").B(currency+"Order") ||
                !old.Deposit.P("PurchaseChecks").B(currency+"Channel")) ||
            currency=="Money" && old.Home.S("Status")=="Camp" ||
            !old.Deposit.B("CanBuyWith"+currency) || !old.Deposit.B("CanAfford"+currency) ||
            !p.S("review").Same(DepositReview(old.Deposit,w.Seat,w.T,place,currency)))return null;
        return new(place,tile,x,y,old.Deposit.S("NormalizedResourceId"),item,cash,paid,old,now,currency);
    }

    static string ExtractorNote(AppliedSite c,int first,int last)=>
        $" Observed {c.Resource} at ({c.X},{c.Y}) districtId={c.Last.Facility}. "+
        $"F{first} -> F{last} produced access {Number(c.Initial.Own)} -> {Number(c.Last.Own)}, "+
        $"total access {Number(c.Initial.Total)} -> {Number(c.Last.Total)}. Empire balances (all changes) "+
        $"Influence {Number(c.Initial.Influence)} -> {Number(c.Last.Influence)}, Money {Number(c.Initial.Money)} -> {Number(c.Last.Money)}.";
    static string ExtractorPayment(AppliedSite c)=>
        $"SUCCESS: Native completion confirmed for {c.Item} in settlement {c.Place} using {c.Currency}. "+
        $"Native payment {Number(c.PaidCash)} Money, {Number(c.PaidInfluence)} Influence.";
    static bool? ExtractorReport(AppliedSite c,string body,int first,int last)
    {
        var line=body.Split('\n',2)[0].TrimEnd('\r');var lead=ExtractorPayment(c);
        if(body.Split("Native completion confirmed ").Length!=2 || body.Split("Native payment ").Length!=2 ||
            body.Split("produced access ").Length!=line.Split("produced access ").Length)return false;
        if(line==lead)return null;
        return line==lead+ExtractorNote(c,first,last);
    }

    // A city can report both a resource receipt and a detailed cash
    // receipt. Verify their shared body only after binding the site.
    static bool CityExtractorReceipt(AppliedSite c,string construction,string body,int first,int last)
    {
        if(first<0 || last<=first || !PositiveId(construction) || c.Currency!="Money" ||
            c.Initial.Home.S("Status")!="City" || c.Last.Home.S("Status")!="City" ||
            c.Initial.Home.P("SettlementGuid").Value()!=c.Place || c.Last.Home.P("SettlementGuid").Value()!=c.Place ||
            !HasRows(c.Last.Home,"Workplaces") || !HasRows(c.Initial.Home,"Districts") || !HasRows(c.Last.Home,"Districts") ||
            c.Last.Home.List("Districts").Where(x=>x.I("TileIndex")==c.Tile || x.P("DistrictGuid").Value()==c.Last.Facility)
                .ToArray() is not [var built] ||
            built.P("DistrictGuid").Value()!=c.Last.Facility || built.I("TileIndex")!=c.Tile || built.S("DefinitionName")!=c.Item ||
            built.I("Column")!=c.X || built.I("Row")!=c.Y || !built.B("ExtractResource") || built.S("InactiveFlags")!="None")return false;
        string lead=ExtractorPayment(c),note=ExtractorNote(c,first,last);
        if(!body.StartsWith(lead+note+" Later cityId=",StringComparison.Ordinal) ||
            new[]{"produced access ","total access ","Empire balances (all changes) ","districtId="," Observed "}
                .Any(t=>body.Split(t).Length!=2))return false;
        // Remove only the one separately verified middle passage. Require
        // the exact order, all job assignments, the full head and both balances.
        string money=body.Remove(lead.Length,note.Length);
        var payment=new CashPurchase(c.Place,construction,c.Item,false,c.Tile,c.PaidCash,c.PaidInfluence,
            c.Initial.Money,c.Last.Money,c.Initial.Home,c.Last.Home);
        if(!PurchaseText(money,payment,last))return false;
        var prior=c.Initial.Home.List("Districts").Where(x=>x.I("TileIndex")==c.Tile).ToArray();
        if(prior.Length==0)return OnlyTreasury(money,payment,first,last);
        return prior is [var old] && old.I("Column")==c.X && old.I("Row")==c.Y &&
            old.S("DefinitionName")!="" && old.S("DefinitionName")!=c.Item && BuyoutDetail(money,payment,first,last)==true;
    }

    void CheckExtractor(ActionWitness w)
    {
        var x=ExtractorOrder(w);
        CheckValue("GameEffect",w.T,w.Seat,w.Round,w.Frame,"ExtractorSite","verified",x!=null?"verified":"",x==null?"UnboundDeposit":null);
        if(x==null)return;
        bool net=x.Initial.Money-x.Last.Money==x.PaidCash && x.Initial.Influence-x.Last.Influence==x.PaidInfluence;
        CheckValue("ExtractorCost",w.T,w.Seat,w.Round,w.Frame,"BothBalances","paid",net?"paid":"other",net?null:"SeparateNetChange");
        int first=w.Before.P("Meta").I("SandboxFrame");
        bool prefixOk=ExtractorBattleAlertPrefix(w,w.Body,out var coreBody);
        bool? value=prefixOk?ExtractorReport(x,coreBody,first,w.Frame):false;
        if(x.Currency=="Money" && x.Last.Home.S("Status")=="City" && w.Body.Contains("Later cityId=",StringComparison.Ordinal)){
            var id=w.Primary.At("ObservedBuyout.ConstructionId").Value();
            value=prefixOk && CityExtractorReceipt(x,id,coreBody,first,w.Frame);
            CheckValue("CityExtractorDetail",w.T,w.Seat,w.Round,w.Frame,"SiteJobHeadAndLedger",
                "yes",value==true?"yes":"no",w.Delivery);
        }
        CheckValue("FeedbackFacts",w.T,w.Seat,w.Round,w.Frame,"ExtractorAndPayment","yes",value!=false?"yes":"no",w.Delivery);
        CheckValue("ExtractorFeedback",w.T,w.Seat,w.Round,w.Frame,"SiteAndAccess","yes",value==true?"yes":"no",
            w.Delivery??(value==null?"PaymentOnly":null));
    }

    static TargetAssessment ExtractorResult(ActionWitness w,SimulationWitness a,SimulationWitness b,Check[] evidence)
    {
        if(evidence.Any(x=>x.Stage=="GameEffect" && x.Key==CityExtractorKey))
            return ReviewedExtractorResult(w,a,b,evidence);
        if(evidence.Count(x=>x.Stage=="GameEffect" && x.Key=="ExtractorSite" && x.Status=="Match" &&
            x.Seat==w.Seat && x.Turn==w.T && x.Round==w.Round && x.Frame==w.Frame)!=1 ||
            ExtractorOrder(w) is not {} c)return Unread("NoBoundExtractor");
        if(a.Actual.I("EconomicReadback")!=1 || b.Actual.I("EconomicReadback")!=1)return Unread("NoEconomyChannel");
        bool Pair(SimulationWitness s,ResourceSite site){
            var camp=Identified(s.Actual,"Settlements",c.Place);
            return camp.Known() && camp.S("Status")==site.Home.S("Status") && ExactSite(camp,site.Home,s.Width,s.Height) &&
                NativeDecimal(s.Actual.At("Balances.Influence"),s.Scale)==site.Influence &&
                NativeDecimal(s.Actual.At("Balances.Money"),s.Scale)==site.Money;
        }
        if(!Pair(a,c.Initial) || !Pair(b,c.Last))return Observed(false,"ExtractorSettlementOrFunds");
        if(c.Initial.Money-c.Last.Money!=c.PaidCash || c.Initial.Influence-c.Last.Influence!=c.PaidInfluence)
            return new("ContextOnly","DifferentExtractorNetCharge");
        return ConfirmExtractor(a,b,c,w.Before,w.After);
    }
}
