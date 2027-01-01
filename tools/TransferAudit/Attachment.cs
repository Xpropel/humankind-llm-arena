using System.Text.Json;
using System.Globalization;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    sealed record AttachmentLink(string City,string Camp,int Area,int CityTile,int CampTile,int Width,
        string Currency,decimal Cost,int[] Prior,int[] Later);

    static bool Areas(J source,string key,out int[] ids)
    {
        ids=[];
        if(!HasRows(source,key))return false;
        var result=new HashSet<int>();
        foreach(var item in source.List(key)){
            if(item.ValueKind!=JsonValueKind.Number || !item.TryGetInt32(out int id) || id<0 || !result.Add(id))return false;
        }
        if(result.Count==0)return false;
        ids=result.Order().ToArray();
        return true;
    }

    static AttachmentLink? ReadAttachment(ActionWitness w)
    {
        var (t,e,_,_,frame,kind,order,p,arg,b,f,_,_)=w;
        string city=p.S("citySettlementGuid"),camp=p.S("campSettlementGuid"),currency=p.S("currency");
        int width=b.P("Meta").I("WorldWidth"),height=b.P("Meta").I("WorldHeight");
        var older=b.P("Meta");var newer=f.P("Meta");
        if(kind!="attach_territory_to_city" || order!="OrderAttachTerritoryToCity" || !PositiveId(city) || !PositiveId(camp) ||
            city==camp || p.ValueKind!=JsonValueKind.Object || arg.ValueKind!=JsonValueKind.Object || !UniqueKeys(p) || !UniqueKeys(arg) ||
            p.EnumerateObject().Count()!=5 || arg.EnumerateObject().Count()!=2 ||
            arg.S("cityId")!=city || arg.S("outpostId")!=camp || currency is not ("Influence" or "Money") ||
            !int.TryParse(p.S("territoryIndex"),NumberStyles.None,CultureInfo.InvariantCulture,out int area) ||
            area<0 || p.S("territoryIndex")!=area.ToString(CultureInfo.InvariantCulture) ||
            DecimalOf(p.S("cost")) is not decimal cost || cost<0 || Number(cost)!=p.S("cost") ||
            t<1 || e<0 || width<1 || height<1 || newer.I("WorldWidth")!=width || newer.I("WorldHeight")!=height ||
            older.S("GameId")=="" || older.S("LoadId")=="" || older.S("GameId")!=newer.S("GameId") ||
            older.S("LoadId")!=newer.S("LoadId") || older.I("SandboxFrame")<0 ||
            older.I("SandboxFrame")>=frame || newer.I("SandboxFrame")!=frame ||
            new[]{b,f}.Any(v=>v.P("Meta").I("Turn")!=t || v.P("Meta").I("EmpireIndex")!=e ||
                !HasRows(v,"UnavailableSections") || v.List("UnavailableSections").Any() ||
                !HasRows(v,"Settlements") || !UniquePositive(v.List("Settlements").Select(x=>x.P("SettlementGuid").Value()))))return null;
        J Site(J v,string id)=>v.List("Settlements").SingleOrDefault(x=>x.P("SettlementGuid").Value()==id);
        var old=Site(b,city);var current=Site(f,city);var original=Site(b,camp);
        int ct=old.I("TileIndex"),at=original.I("TileIndex"),home=old.I("MainTerritoryIndex");
        if(ct==at || home<0 || area==home || current.I("MainTerritoryIndex")!=home || old.S("Status")!="City" ||
            current.S("Status")!="City" || original.S("Status")!="Camp" || original.I("MainTerritoryIndex")!=area ||
            current.I("TileIndex")!=ct || Site(f,camp).Known() ||
            !Areas(old,"AttachedTerritoryIndices",out var prior) || !Areas(current,"AttachedTerritoryIndices",out var later) ||
            !Areas(original,"AttachedTerritoryIndices",out var areas) || !areas.SequenceEqual([area]) ||
            !prior.Contains(home) || prior.Contains(area) || !prior.Append(area).Order().SequenceEqual(later) ||
            f.List("Settlements").Any(s=>s.I("TileIndex")==at || s.P("SettlementGuid").Value()!=city &&
                (s.I("MainTerritoryIndex")==area || s.List("AttachedTerritoryIndices").Any(x=>x.D()==area))))return null;
        bool Cell(J x,int tile)=>tile>=0 && tile<(long)width*height && x.I("Column")==tile%width && x.I("Row")==tile/width;
        bool Region(J v,int id,string holder,int center,int admin,bool owned)
        {
            var map=v.P("Map");
            return map.B("HexTilesIncluded") &&
                map.List("ExploredTerritories").Where(i=>i.I("TerritoryIndex")==id).ToArray() is [var r] &&
                r.I("OwnerEmpireIndex")==e && r.P("SettlementGuid").Value()==holder && r.I("SettlementCenterTileIndex")==center &&
                r.S("SettlementStatus")== (owned?"City":"Camp") && r.I("AdminCenterTileIndex")==admin &&
                r.P("IsOwnedByCity").ValueKind==(owned?JsonValueKind.True:JsonValueKind.False) &&
                map.List("ExploredHexTiles").Where(h=>h.I("TileIndex")==admin).ToArray() is [var hex] &&
                Cell(hex,admin) && hex.I("TerritoryIndex")==id && hex.S("VisibilityState")=="LiveVisible";
        }
        if(!Cell(old,ct) || !Cell(current,ct) || !Cell(original,at) ||
            !Region(b,home,city,ct,ct,true) || !Region(f,home,city,ct,ct,true) ||
            !Region(b,area,camp,at,at,false) || !Region(f,area,city,ct,at,true) ||
            old.List("AttachableTerritories").Where(x=>x.I("TerritoryIndex")==area ||
                x.P("CampSettlementGuid").Value()==camp).ToArray() is not [var offer] ||
            offer.P("CampSettlementGuid").Value()!=camp || offer.I("TerritoryIndex")!=area ||
            !offer.B("CanAttachNow") || offer.S("AttachCurrency")!=currency ||
            offer.S("FailureFlags") is not ("" or "None") || offer.P("AttachCostExact").D()!=cost ||
            offer.P("AttachCost").D()!=cost || b.At("Economy."+currency+"StockExact").D() is not decimal available ||
            cost>0 && available<cost)return null;
        return new(city,camp,area,ct,at,width,currency,cost,prior,later);
    }

    static bool AttachmentFeedback(ActionWitness w,AttachmentLink row)
    {
        string text=ActionBody(w.Body,w.Before,w.After,w.Seat);
        if(text=="")return false;
        if(text.StartsWith("SUCCESS: ",StringComparison.Ordinal))text=text[9..];
        var a=w.Before;var b=w.After;
        string head=$"Outpost {row.Camp} in territory {row.Area} joined city {row.City}. ";
        string? Stability(J v)=>v.List("Settlements").Single(x=>x.P("SettlementGuid").Value()==row.City)
            .P("StabilityTarget").D()?.ToString("0.###",CultureInfo.InvariantCulture);
        string? Balance(J v,string kind)=>v.At("Economy."+kind+"StockExact").D()?.ToString("0.0###########################",CultureInfo.InvariantCulture);
        if(Stability(a)==null || Stability(b)==null || new[]{a,b}.Any(v=>Balance(v,"Money")==null || Balance(v,"Influence")==null))
            return false;
        string prefix=head+$"Stability target {Stability(a)} -> {Stability(b)}. "+
            $"Influence {Balance(a,"Influence")} -> {Balance(b,"Influence")}, "+
            $"Money {Balance(a,"Money")} -> {Balance(b,"Money")} (all balance changes).";
        if(!text.StartsWith(prefix,StringComparison.Ordinal) || text.Split(head).Length!=2)return false;
        string line=$" Attachment quote F{a.P("Meta").I("SandboxFrame")} was {Number(row.Cost)} {row.Currency}. "+
            $"At F{w.Frame} the administrative center is ({row.CampTile%row.Width},{row.CampTile/row.Width}), "+
            $"city center ({row.CityTile%row.Width},{row.CityTile/row.Width}).";
        string rest=text[prefix.Length..];
        if(rest.StartsWith(line,StringComparison.Ordinal))rest=rest[line.Length..];
        return !rest.Contains("Attachment quote",StringComparison.OrdinalIgnoreCase) &&
            !rest.Contains("administrative center is",StringComparison.OrdinalIgnoreCase) &&
            (rest=="" || rest.StartsWith(" Later cityId="+row.City+" F",StringComparison.Ordinal) || rest.StartsWith("\n- **[",StringComparison.Ordinal));
    }

    static TargetAssessment AttachedRegion(ActionWitness w,SimulationWitness a,SimulationWitness b)
    {
        var link=ReadAttachment(w);
        if(link==null || !WitnessPair(a,b,w.T,w.Seat,w.Before.P("Meta").I("SandboxFrame"),w.Frame) ||
            a.Width!=link.Width || a.Height!=w.Before.P("Meta").I("WorldHeight"))return Unread("AttachmentBinding");
        static bool Roster(J x)=>x.I("EconomicReadback")==1 && HasRows(x,"Settlements") &&
            UniquePositive(x.List("Settlements").Select(s=>s.P("Id").Value()));
        if(!Roster(a.Actual) || !Roster(b.Actual))return Unread("NoAttachmentRoster");
        var left=Identified(a.Actual,"Settlements",link.City);
        var right=Identified(b.Actual,"Settlements",link.City);
        var camp=Identified(a.Actual,"Settlements",link.Camp);
        if(left.S("Status")!="City" || right.S("Status")!="City" || camp.S("Status")!="Camp" ||
            TileOf(left,a)!=link.CityTile || TileOf(right,b)!=link.CityTile || TileOf(camp,a)!=link.CampTile ||
            b.Actual.List("Settlements").Any(s=>s.P("Id").Value()==link.Camp || TileOf(s,b)==link.CampTile))
            return Observed(false,"AttachmentRoster");
        foreach(string key in new[]{"Influence","Money"}){
            decimal? Balance(J sim)=>sim.At("Balances."+key).D()/a.Scale;
            if(Balance(a.Actual) is not decimal x || Balance(b.Actual) is not decimal y)
                return Unread("AttachmentBalanceMissing");
            if(x!=w.Before.At("Economy."+key+"StockExact").D() || y!=w.After.At("Economy."+key+"StockExact").D())
                return Observed(false,"AttachmentBalance");
        }
        if(a.Actual.I("RegionReadback")!=1 || b.Actual.I("RegionReadback")!=1)
            return new("ContextOnly","RosterAndBalancesWithoutRegion");
        if(!Areas(left.P("Land"),"Territories",out var prior) || !Areas(right.P("Land"),"Territories",out var later) ||
            !Areas(camp.P("Land"),"Territories",out var origin) ||
            new[]{left,right,camp}.Any(s=>!s.P("Land").B("ReverseLinks")))return Unread("NoReverseRegionProof");
        return Observed(prior.SequenceEqual(link.Prior) && later.SequenceEqual(link.Later) && origin.SequenceEqual([link.Area]),
            "CityAndFormerCampRegion");
    }

    void CheckAttachment(ActionWitness w,J tool)
    {
        var link=ReadAttachment(w);
        CheckValue("GameEffect",w.T,w.Seat,w.Round,w.Frame,w.Kind+".QuoteAndRegion","bound",link!=null?"bound":"conflict");
        CheckValue("FeedbackFacts",w.T,w.Seat,w.Round,w.Frame,w.Kind+".SettlementAndBalances","bound",
            link!=null && (AttachmentFeedback(w,link) || AttachmentWithUpdates(w,tool,link))?"bound":"conflict",w.Delivery);
    }
}
