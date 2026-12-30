using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;
internal sealed partial class Trial
{
    static RouteCancellation? FounderRoute(ActionWitness w)
    {
        if(w.Kind!="found_outpost" || w.Order is not ("OrderArmySettle" or "OrderArmyConvertToCity") ||
            !WholeObject(w.Args,5) || !WholeObject(w.Parameters,3) || w.Args.S("mode")!="direct" ||
            !IsReadyFlag(w.Args,"convertIntoCity") || w.Args.B("convertIntoCity")!=(w.Order=="OrderArmyConvertToCity") ||
            w.Parameters.S("convertIntoCity")!=(w.Args.B("convertIntoCity")?"true":"false") ||
            StationaryRouteEnd(w,true) is not {} c || c.Tile.ToString()!=w.Parameters.S("tileIndex") ||
            w.Args.I("x")!=c.Tile%c.Width || w.Args.I("y")!=c.Tile/c.Width ||
            c.Previous.P("IsAutoExplore").ValueKind!=JsonValueKind.False ||
            c.Current.P("IsAutoExplore").ValueKind!=JsonValueKind.False ||
            !HasRows(w.Before,"Settlements") || !HasRows(w.After,"Settlements") ||
            w.After.List("Settlements").Where(t=>t.I("TileIndex")==c.Tile).ToArray() is not [var place] ||
            place.I("Column")!=w.Args.I("x") || place.I("Row")!=w.Args.I("y") ||
            (w.Args.B("convertIntoCity")?place.S("Status")!="City":place.S("Status") is not ("Camp" or "BeingSettled")) ||
            !PositiveId(place.P("SettlementGuid").Value()) || w.After.List("Settlements")
                .Count(s=>s.P("SettlementGuid").Value()==place.P("SettlementGuid").Value())!=1 ||
            w.Before.List("Settlements").Any(s=>s.I("TileIndex")==c.Tile ||
                s.P("SettlementGuid").Value()==place.P("SettlementGuid").Value()))return null;
        bool Seen(J view,int tile)=>view.P("Map").B("HexTilesIncluded") &&
            view.P("Map").List("ExploredHexTiles").Where(x=>x.I("TileIndex")==tile).Take(2).ToArray() is [var h] &&
            h.S("VisibilityState")=="LiveVisible" && h.I("Column")==tile%c.Width && h.I("Row")==tile/c.Width &&
            (tile!=c.Tile || h.P("VisibleArmyGuid").Value()==c.Army);
        return Seen(w.Before,c.Tile) && Seen(w.After,c.Tile) && Seen(w.Before,c.Destination) && Seen(w.After,c.Destination)?c:null;
    }
    static bool? FounderLine(ActionWitness w,RouteCancellation? c)
    {
        string[] required=["Previous destination ","No active route at F"," remains at ("];
        if(!required.Any(s=>w.Body.Contains(s,StringComparison.Ordinal)))return null;
        if(c==null || required.Any(s=>w.Body.Split(s).Length!=2) ||
            c.Previous.P("MovementSpeed").D() is not decimal a || a<=0 || a>int.MaxValue ||
            c.Current.P("MovementSpeed").D() is not decimal b || b<=0 || b>int.MaxValue)return false;
        decimal initial=a*c.Previous.List("Units").Min(u=>u.P("MovementRatioExact").D()!.Value);
        var prefix=$" Observed army {c.Army} MP {Number(initial)}/{Number(a)} -> 0/{Number(b)} (F{c.Start} to F{w.Frame}). "+
            $"All remaining units have 0 MP ({c.Units.Length}/{c.Units.Length}).";
        var text=$" Previous destination ({c.Destination%c.Width},{c.Destination/c.Width}) active at F{c.Start}."+
            $" No active route at F{w.Frame}. Army {c.Army} remains at ({c.Tile%c.Width},{c.Tile/c.Width}).";
        return w.Body.Split(" Observed army ").Length==2 &&
            w.Body.Replace("\r\n","\n").Split('\n').Count(line=>line.EndsWith(prefix+text,StringComparison.Ordinal))==1;
    }
    void CheckFormerRoute(ActionWitness w,J pre,J post)
    {
        var c=FounderRoute(w);var text=FounderLine(w,c);
        if(c==null && text==null)return;
        void Detail(string stage,string key,bool ok,string? state=null)=>CheckValue(stage,w.T,w.Seat,w.Round,w.Frame,key,
            "bound",ok?"bound":"different",state);
        bool available=c!=null && directByView.ContainsKey(pre.S("Sha256")) && directByView.ContainsKey(post.S("Sha256"));
        bool native=available && NativeCancellation(w,c!,directByView[pre.S("Sha256")],directByView[post.S("Sha256")]);
        Detail("FoundingRoute","LocationRosterAndRoute",native,available?null:"Unavailable");
        Detail("FoundingRoute","Delivered",text==true,w.Delivery??(text==null?"NotRecorded":null));
        if(text.HasValue)Detail("FeedbackFacts",w.Kind+".FormerRoute",text==true,w.Delivery);
    }
}