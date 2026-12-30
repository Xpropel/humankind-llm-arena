using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;
internal sealed partial class Trial
{
    sealed record StopPoint(string Army,int Seat,int Tile,int X,int Y,decimal Speed,decimal Remaining,Dictionary<string,decimal> Fractions);
    sealed record ShortMarch(StopPoint First,StopPoint Last,int Start,int End,int Target,int Width,int Height,int Revealed);
    static StopPoint? StopPointAt(J actor,int seat,int width,int height){
        var marked=ArmyMark(actor);
        if(!KnownPosition(marked,width,height,seat) || !actor.At("OwnCondition.OwnRosterVerified").Known() ||
            !actor.P("OwnCondition").B("OwnRosterVerified") || !HasRows(actor,"Units") ||
            actor.P("MovementSpeed").D() is not decimal speed || speed<=0 || speed>int.MaxValue ||
            actor.P("IsLocked").ValueKind!=JsonValueKind.False || actor.P("IsAutoExplore").ValueKind!=JsonValueKind.False ||
            actor.At("OwnCondition.IsLockedByBattle").ValueKind!=JsonValueKind.False)return null;
        var ratios=new Dictionary<string,decimal>();
        foreach(var u in actor.List("Units")){
            string id=u.P("UnitGuid").Value();
            if(!PositiveId(id) || u.P("MovementRatioExact").D() is not decimal v || v<0 || v>1 ||
                u.P("MovementRatio").ValueKind!=JsonValueKind.Number || !u.P("MovementRatio").TryGetSingle(out var approx) ||
                (float)v!=approx || !ratios.TryAdd(id,v))return null;
        }
        if(ratios.Count==0 || ratios.Count!=actor.I("UnitsTotalCount"))return null;
        return new(marked.Id,seat,marked.Tile,marked.X,marked.Y,speed,speed*ratios.Values.Min(),ratios);
    }
    static ShortMarch? ShortTrip(J initial,J after,int seat,string id,int target){
        var a=initial.P("Meta");var b=after.P("Meta");
        int width=a.I("WorldWidth"),height=a.I("WorldHeight"),start=a.I("SandboxFrame"),end=b.I("SandboxFrame");
        J[] Actor(J v)=>v.At("Military.OwnArmies").ValueKind==JsonValueKind.Array?
            v.P("Military").List("OwnArmies").Where(z=>z.P("ArmyGuid").Value()==id).ToArray():[];
        if(start<0 || end<=start || width<=0 || height<=0 || width!=b.I("WorldWidth") || height!=b.I("WorldHeight") ||
            target<0 || target>=(long)width*height || a.I("EmpireIndex")!=seat || b.I("EmpireIndex")!=seat ||
            a.I("Turn")<1 || a.I("Turn")!=b.I("Turn") || a.S("GameId")=="" || a.S("GameId")!=b.S("GameId") ||
            a.S("LoadId")=="" || a.S("LoadId")!=b.S("LoadId") || a.S("BridgeVersion")=="" || a.S("BridgeVersion")!=b.S("BridgeVersion") ||
            a.P("SeatObservationSequence").D() is not decimal k || k<1 || !(b.P("SeatObservationSequence").D()>k) ||
            a.P("CapturedAtUtc").ValueKind!=JsonValueKind.String || b.P("CapturedAtUtc").ValueKind!=JsonValueKind.String ||
            !a.P("CapturedAtUtc").TryGetDateTimeOffset(out var t0) || !b.P("CapturedAtUtc").TryGetDateTimeOffset(out var t1) ||
            t0==default || t1<=t0 || Actor(initial) is not [var old] || Actor(after) is not [var current] ||
            StopPointAt(old,seat,width,height) is not {} first || StopPointAt(current,seat,width,height) is not {} last ||
            first.Tile==last.Tile || first.Tile==target || last.Tile==target || last.Remaining>=first.Remaining ||
            !first.Fractions.Keys.Order().SequenceEqual(last.Fractions.Keys.Order()) ||
            current.P("GoToDestinationTileIndex").ValueKind!=JsonValueKind.Null ||
            current.P("GoToDestinationTurn").ValueKind!=JsonValueKind.Null ||
            current.At("OwnCondition.HasGoToAction").ValueKind!=JsonValueKind.False ||
            current.At("OwnCondition.CanFurtherGoToAction").ValueKind!=JsonValueKind.False ||
            !IsReadyFlag(old.P("OwnCondition"),"HasGoToAction") ||
            (old.P("OwnCondition").B("HasGoToAction")?old.I("GoToDestinationTileIndex")!=target:
                old.P("GoToDestinationTileIndex").ValueKind!=JsonValueKind.Null))return null;
        HashSet<int>? Tiles(J v){
            var map=v.P("Map");var seen=new HashSet<int>();
            if(!map.B("HexTilesIncluded") || !HasRows(map,"ExploredHexTiles") ||
                !HasRows(v,"UnavailableSections") || v.List("UnavailableSections").Any())return null;
            foreach(var h in map.List("ExploredHexTiles")){
                int tile=h.I("TileIndex");
                if(tile<0 || tile>=(long)width*height || h.I("Column")!=tile%width || h.I("Row")!=tile/width ||
                    h.S("VisibilityState") is not ("LiveVisible" or "ExploredFogged" or "Detected") || !seen.Add(tile))return null;
            }
            return map.I("ExploredTileCount")==seen.Count?seen:null;
        }
        if(Tiles(initial) is not {} left || Tiles(after) is not {} right || !left.IsSubsetOf(right) ||
            !left.Contains(first.Tile) || !right.Contains(last.Tile))return null;
        return new(first,last,start,end,target,width,height,right.Count-left.Count);
    }
    static string StoppedText(ShortMarch trip,string body){
        var a=trip.First;var b=trip.Last;
        string core=$"SUCCESS: Army `{a.Army}` moved from `({a.X},{a.Y})` to `({b.X},{b.Y})` and stopped short of "+
            $"`({trip.Target%trip.Width},{trip.Target/trip.Width})` (movement spent; interruption cause unconfirmed). "+
            $"Inspect `map_hex(armyId=\"{a.Army}\")` before issuing the next order.";
        if(body==core)return "PositionOnly";
        string Amount(StopPoint z)=>Number(z.Remaining)+"/"+Number(z.Speed);
        string full=core+$" Observed MP F{trip.Start} {Amount(a)} -> F{trip.End} {Amount(b)}. No active GoTo route."+
            $" Map change across these observations (all sources) | NewlyRevealedHexes=`+{trip.Revealed}`.";
        return body==full?"Complete":"Different";
    }
    static bool NativeStop(ShortMarch trip,SimulationWitness a,SimulationWitness b,J first,J last){
        bool Verify(SimulationWitness s,StopPoint stop,J player){
            var raw=s.Actual;var travel=Identified(raw,"Travel",stop.Army);var town=Identified(raw,"Armies",stop.Army);
            if(raw.I("TravelReadback")!=1 || !travel.Known() || !town.Known() || TileOf(town,s)!=stop.Tile ||
                !TravelStamp(travel,player,s.Viewer,s.Width,s.Height) || !HasRows(town,"Units") || !HasRows(travel,"Units") ||
                !town.List("Units").Select(u=>u.Value()).Order().SequenceEqual(stop.Fractions.Keys.Order()))return false;
            var members=travel.List("Units").ToArray();
            return members.Length==stop.Fractions.Count && stop.Fractions.All(p=>
                members.Where(u=>u.P("Id").Value()==p.Key).ToArray() is [var unit] &&
                NativeDecimal(unit.P("Movement"),s.Scale)==p.Value);
        }
        return WitnessPair(a,b,a.Turn,trip.First.Seat,trip.Start,trip.End) && trip.Width==a.Width && trip.Height==a.Height &&
            Verify(a,trip.First,first) && Verify(b,trip.Last,last);
    }
    static void StopMarchControls(Action<bool,string> check,Func<J,Action<System.Text.Json.Nodes.JsonNode>,J> edit)
    {
        J Data(object d)=>JsonSerializer.SerializeToElement(d);
        J Sheet(bool done){
            var tile=new{TileIndex=879,Column=43,Row=11,VisibilityState="LiveVisible"};
            decimal mp=done?.2m:1m;
            return Data(new{Meta=new{GameId="g",LoadId="l",WorldWidth=76,WorldHeight=43,BridgeVersion="0.6.20",
                    Turn=14,EmpireIndex=2,SandboxFrame=done?330:298,SeatObservationSequence=done?119:93,
                    CapturedAtUtc=done?"2026-12-26T19:00:01Z":"2026-12-26T19:00:00Z"},UnavailableSections=Array.Empty<string>(),
                Military=new{OwnArmies=new[]{new{ArmyGuid=693,OwnerEmpireIndex=2,TileIndex=done?654:879,Column=done?46:43,Row=done?8:11,
                    GoToDestinationTileIndex=done?null:(int?)430,GoToDestinationTurn=done?null:(int?)2,
                    OwnCondition=new{OwnRosterVerified=true,IsLockedByBattle=false,HasGoToAction=!done,CanFurtherGoToAction=!done},
                    IsAutoExplore=false,IsLocked=false,MovementSpeed=5,UnitsTotalCount=2,
                    Units=new[]{new{UnitGuid=694,MovementRatioExact=mp,MovementRatio=mp},new{UnitGuid=733,MovementRatioExact=mp,MovementRatio=mp}}}}},
                Map=new{HexTilesIncluded=true,ExploredTileCount=done?2:1,
                    ExploredHexTiles=done?new[]{tile,tile with{Column=46,Row=8,TileIndex=654}}:new[]{tile}}});
        }
        var a=Sheet(false);var b=Sheet(true);
        var trip=ShortTrip(a,b,2,"693",430)!;
        check(trip is {Revealed:1,First.Remaining:5,Last.Remaining:1},"90.stopped");
        const string core="SUCCESS: Army `693` moved from `(43,11)` to `(46,8)` and stopped short of `(50,5)` "+
            "(movement spent; interruption cause unconfirmed). Inspect `map_hex(armyId=\"693\")` before issuing the next order.";
        var text=core+" Observed MP F298 5/5 -> F330 1/5. No active GoTo route. Map change across these observations (all sources) | NewlyRevealedHexes=`+1`.";
        check(StoppedText(trip,core)=="PositionOnly" && StoppedText(trip,text)=="Complete","90.historical-receipt");
        foreach(string marker in new[]{"693","43,11","46,8","50,5","stopped short","unconfirmed","F298","F330","5/5","1/5",
            "No active","all sources","+1"})
            check(StoppedText(trip,text.Replace(marker,"?"))=="Different","90.changed-"+marker);
        check(StoppedText(trip,text+"\nArrived.")=="Different" && StoppedText(trip,core+core)=="Different","90.duplicate");
        foreach(string k in new[]{"Turn","EmpireIndex","GameId","LoadId","CapturedAtUtc","SandboxFrame","WorldWidth","SeatObservationSequence"})
            check(ShortTrip(a,edit(b,n=>n["Meta"]!.AsObject().Remove(k)),2,"693",430)==null,"90.scope-"+k);
        foreach(string k in new[]{"ArmyGuid","OwnerEmpireIndex","Column","Row","TileIndex","Units","UnitsTotalCount",
            "MovementSpeed","OwnCondition","GoToDestinationTileIndex","GoToDestinationTurn","IsLocked","IsAutoExplore"})
            check(ShortTrip(a,edit(b,n=>n["Military"]!["OwnArmies"]![0]!.AsObject().Remove(k)),2,"693",430)==null,"90.actor-"+k);
        check(ShortTrip(a,edit(b,n=>n["Military"]!["OwnArmies"]![0]!["Units"]![1]!["UnitGuid"]=694),2,"693",430)==null &&
            ShortTrip(a,edit(b,n=>n["Military"]!["OwnArmies"]![0]!["Units"]![1]!["MovementRatioExact"]=0),2,"693",430)==null &&
            ShortTrip(a,edit(b,n=>n["Military"]!["OwnArmies"]![0]!["OwnCondition"]!["HasGoToAction"]=true),2,"693",430)==null,
            "90.changed-formation-or-route");
        check(ShortTrip(a,edit(b,n=>n["Map"]!["ExploredTileCount"]=1),2,"693",430)==null &&
            ShortTrip(a,edit(b,n=>n["Map"]!["ExploredHexTiles"]![0]!["Column"]=44),2,"693",430)==null &&
            ShortTrip(a,b,2,"693",654)==null,"90.map-or-arrival");
        SimulationWitness Native(bool done){
            int n=done?330:298,x=done?46:43,y=done?8:11,mp=done?200:1000;
            return new(14,2,n,76,43,1000,Data(new{Seat=2,Frame=n+1,TravelReadback=1,
                Travel=new[]{new{Id=693,Column=x,Row=y,Active=!done,Viewer=2,Destination=done?null:(int?)430,
                    Units=new[]{new{Id=733,Movement=mp},new{Id=694,Movement=mp}}}},
                Armies=new[]{new{Id=693,Column=x,Row=y,Units=new[]{694,733}}}}),"");
        }
        var left=Native(false);var right=Native(true);
        J Actor(J j)=>j.P("Military").List("OwnArmies").Single();
        bool Bound(J z)=>NativeStop(trip,left,right with{Actual=z},Actor(a),Actor(b));
        check(Bound(right.Actual),"90.independent-positions-and-per-unit-budget");
        check(!Bound(edit(right.Actual,n=>n["Travel"]![0]!["Units"]![0]!["Movement"]=230)) &&
            !Bound(edit(right.Actual,n=>n["Travel"]![0]!["Active"]=true)) &&
            !Bound(edit(right.Actual,n=>n["Armies"]![0]!["Units"]![1]=77)) &&
            !Bound(edit(right.Actual,n=>n["Seat"]=0)) && !Bound(edit(right.Actual,n=>n["Frame"]=333)),
            "90.wrong-actor-or-native-ratio");
    }
}