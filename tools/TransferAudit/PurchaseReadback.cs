using System.Text.Json;
using System.Text.RegularExpressions;
using J=System.Text.Json.JsonElement;
using static Source;
internal sealed partial class Trial
{
    // Exact money purchases observed in both the processor and city view.
    // Population, project and completion-time charges need other rules.
    sealed record CashPurchase(string City,string Construction,string Item,bool Queued,int? Tile,
        decimal Paid,decimal? Influence,decimal Before,decimal After,J First,J Last);
    static decimal? PlayerCash(J view)
    {
        var e=view.P("Economy");
        var exact=NativeDecimal(e.P("MoneyStockRaw"),e.I("FixedPointScale"));
        return exact.HasValue && exact==e.P("MoneyStockExact").D() ? exact:null;
    }

    // The translator can use name, index or both. When the same district
    // occurs twice, only an explicit matching index or unique site binds it.
    static bool CashSelection(J arg,J command,J[] rows,string name,string id,int? tile)
    {
        if(rows.Length==0 || !UniqueKeys(arg) || !UniqueKeys(command) || arg.ValueKind!=JsonValueKind.Object ||
            command.ValueKind!=JsonValueKind.Object || command.EnumerateObject().Count()!=4 ||
            arg.EnumerateObject().Any(x=>x.Name is not ("cityId" or "mode" or "available" or "index" or "item" or "x" or "y")) ||
            arg.P("available").ValueKind is not (JsonValueKind.Undefined or JsonValueKind.False) ||
            command.S("constructionIndex")!="0" || command.S("constructionId")!=id || !PositiveId(id))return false;
        var head=rows[0];
        if(head.S("DefinitionName")!=name || head.P("ConstructionId").Value()!=id || head.I("QueueIndex")!=0 ||
            head.I("TargetTileIndex")!=(tile??-1))return false;
        bool Explicit(string key)=>arg.P(key).ValueKind!=JsonValueKind.Undefined;
        bool numbered=Explicit("index"),described=Explicit("item"),positioned=Explicit("x")||Explicit("y");
        if(numbered && arg.I("index")!=0)return false;
        if(!described)return numbered && !positioned;
        string text=arg.S("item").Trim();
        if(string.IsNullOrEmpty(text) || positioned && (tile==null || arg.I("x")<0 || arg.I("y")<0))return false;
        bool Matches(J q)=> (q.S("DefinitionName").Equals(text,StringComparison.OrdinalIgnoreCase) ||
                q.S("LocalizedName").Equals(text,StringComparison.OrdinalIgnoreCase)) &&
            (!positioned || q.I("TargetColumn")==arg.I("x") && q.I("TargetRow")==arg.I("y"));
        return Matches(head) && (numbered || rows.Count(Matches)==1);
    }

    static CashPurchase? CashEvidence(ActionWitness w,J ticket,bool recruited=false) =>
        ReadCashOrder(w,ticket,recruited,false);

    static CashPurchase? ReadCashOrder(ActionWitness w,J ticket,bool recruited,bool directDistrict)
    {
        var p=w.Parameters;var arg=w.Args;var tag=ticket.P("ObservedBuyout");
        var first=w.Before.P("Meta");var last=w.After.P("Meta");
        string place=p.S("settlementGuid"),id=tag.P("ConstructionId").Value(),name=tag.S("DefinitionName");
        bool queued=w.Kind=="buyout_construction";
        if(recruited && (queued || tag.P("CompletionPopulationInvestedExact").D() is not >0) ||
            !queued && w.Kind!="buyout_available_construction" ||
            w.Order!=(queued?"OrderBuyoutConstructionAt":"OrderBuyoutAvailableConstruction") ||
            !SuccessfulOrder(ticket) || ticket.S("OrderType")!=w.Order || ticket.S("ActionType")!=w.Kind ||
            ticket.S("ActionId")=="" || tag.S("ActionId")!=ticket.S("ActionId") || tag.S("OrderType")!=w.Order ||
            !PositiveId(place) || !PositiveId(id) || !MemoryName(name) || tag.P("SettlementGuid").Value()!=place ||
            arg.P("cityId").Value()!=place || arg.S("mode")!="money" || p.S("currency")!="Money" ||
            tag.S("HasBeenBuyWith")!="Money" || tag.S("OrderCurrencyType")!="Money" || !tag.B("Completed") ||
            !tag.B("HasBeenBoughtOut") || tag.S("FailureFlags")!="None" || tag.P("Project").Known() ||
            tag.P("MoneyPaidExact").D() is not decimal paid || paid<0 || paid>int.MaxValue ||
            tag.P("InfluencePaidExact").Known() && tag.P("InfluencePaidExact").D()!=0 ||
            tag.P("PopulationInvested").Known() || !recruited && tag.P("CompletionPopulationInvestedExact").Known() ||
            tag.P("CompletionMoneyPaidExact").Known())return null;
        if(tag.S("GameId")=="" || tag.S("LoadId")=="" || w.T<=0 || w.Seat<0 ||
            tag.I("ViewerEmpireIndex")!=w.Seat || tag.I("Turn")!=w.T ||
            first.I("SandboxFrame")<0 || last.I("SandboxFrame")!=w.Frame || first.I("SandboxFrame")>=w.Frame ||
            new[]{first,last}.Any(x=>x.I("EmpireIndex")!=w.Seat || x.I("Turn")!=w.T ||
                x.S("GameId")!=tag.S("GameId") || x.S("LoadId")!=tag.S("LoadId")) ||
            first.I("WorldWidth")!=last.I("WorldWidth") || first.I("WorldHeight")!=last.I("WorldHeight") ||
            PlayerCash(w.Before) is not decimal before || PlayerCash(w.After) is not decimal after)return null;
        J[] City(J v)=>v.List("Settlements").Where(c=>c.P("SettlementGuid").Value()==place).ToArray();
        if(City(w.Before) is not [var old] || City(w.After) is not [var now] ||
            old.S("Status")!="City" || now.S("Status")!="City" || old.I("TileIndex")<0 || old.I("TileIndex")!=now.I("TileIndex"))return null;
        var a=OrderedState(w.Before,w.T,w.Seat,place);var b=OrderedState(w.After,w.T,w.Seat,place);
        if(a==null || b==null || b.Rows.Any(x=>x.P("ConstructionId").Value()==id))return null;
        var kept=a.Rows.Skip(queued?1:0).ToArray();
        if(kept.Length!=b.Rows.Length || !kept.Zip(b.Rows).All(pair=>SameQueueItem(pair.First,pair.Second,false)))return null;
        int? tile=tag.P("TileIndex").Known()?tag.I("TileIndex"):null;
        if(directDistrict){
            if(queued || recruited || tile is not >=0 || a.Binding!=b.Binding ||
               a.Rows.Any(x=>x.P("ConstructionId").Value()==id || x.I("TargetTileIndex")==tile) ||
               a.Rows.Zip(b.Rows).Any(z=>z.First.S("Category")!=z.Second.S("Category")))return null;
            return new(place,id,name,false,tile,paid,tag.P("InfluencePaidExact").D(),before,after,old,now);
        }
        if(tile<0 || p.P("tileIndex").Known())return null;
        if(queued){
            if(!CashSelection(arg,p,a.Rows,name,id,tile))return null;
        }else if(tile.HasValue || !UniqueKeys(p) || !UniqueKeys(arg) || p.ValueKind!=JsonValueKind.Object ||
            arg.ValueKind!=JsonValueKind.Object || p.EnumerateObject().Count()!=3 || arg.EnumerateObject().Count()!=4 ||
            !arg.B("available") || p.S("constructibleName")!=name ||
            arg.S("item")!=name || a.Rows.Any(x=>x.P("ConstructionId").Value()==id) ||
            old.List("AvailableConstructions").Where(x=>x.S("DefinitionName")==name).ToArray() is not [var choice] ||
            choice.P("IsPositionable").ValueKind!=JsonValueKind.False || choice.S("Category")!=(recruited?"Unit":"SettlementImprovement"))return null;
        return new(place,id,name,queued,tile,paid,tag.P("InfluencePaidExact").D(),before,after,old,now);
    }

    static bool VisiblePurchase(CashPurchase c,J view,J prior=default)
    {
        if(c.Tile is int tile){
            var meta=view.P("Meta");int width=meta.I("WorldWidth");
            if(width<=0 || tile<0 || tile>=(long)width*meta.I("WorldHeight") || !view.P("Map").B("HexTilesIncluded"))return false;
            bool At(J x)=>x.I("TileIndex")==tile && x.I("Column")==tile%width && x.I("Row")==tile/width;
            var old=c.First.List("Districts").Where(x=>x.I("TileIndex")==tile).ToArray();
            var district=c.Last.List("Districts").Where(x=>x.I("TileIndex")==tile).ToArray();
            var hex=view.P("Map").List("ExploredHexTiles").Where(x=>x.I("TileIndex")==tile).ToArray();
            return district is [var dest] && At(dest) && dest.S("DefinitionName")==c.Item &&
               PositiveId(dest.P("DistrictGuid").Value()) && hex is [var cell] && At(cell) &&
               cell.S("VisibilityState")=="LiveVisible" && cell.S("DistrictName")==c.Item &&
               cell.P("VisibleDistrictGuid").Value()==dest.P("DistrictGuid").Value() &&
               (old is [var from] && At(from) && from.S("DefinitionName")!="" && from.S("DefinitionName")!=c.Item ||
                old.Length==0 && VacantPurchase(c,prior,view,cell,dest));
        }
        bool Has(J site)=>site.B("BuiltInfrastructuresObserved") && HasRows(site,"BuiltInfrastructures");
        if(!Has(c.First) || !Has(c.Last))return false;
        string[] Buildings(J s)=>s.List("BuiltInfrastructures").Select(x=>x.S("DefinitionName")).Order(StringComparer.Ordinal).ToArray();
        var a=Buildings(c.First);var b=Buildings(c.Last);
        return !a.Contains(c.Item) && b.Count(v=>v==c.Item)==1 && b.Where(v=>v!=c.Item).SequenceEqual(a);
    }
}
