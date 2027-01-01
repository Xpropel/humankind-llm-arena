using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;
internal sealed partial class Trial
{
    sealed record StopPoint(string Army,int Seat,int Tile,int X,int Y,decimal Speed,decimal Remaining,Dictionary<string,decimal> Fractions);
    sealed record ShortMarch(StopPoint First,StopPoint Last,int Start,int End,int Target,int Width,int Height,int Revealed,string DestBlockerNote="");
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
        string destNote=StoppedDestinationNote(after,current,seat,target,width);
        return new(first,last,start,end,target,width,height,right.Count-left.Count,destNote);
    }
    static string StoppedDestinationNote(J after,J actor,int seat,int target,int width)
    {
        if(!after.P("Map").B("HexTilesIncluded"))return "";
        int tx=target%width,ty=target/width;
        var destMatch=after.P("Map").List("ExploredHexTiles")
            .Where(h=>h.I("TileIndex")==target && h.I("Column")==tx && h.I("Row")==ty && h.S("VisibilityState")=="LiveVisible")
            .Take(2).ToArray();
        if(destMatch is not [var dest])return "";
        var destNotes=new List<string>();
        string name=dest.S("DistrictName");
        var local=HasRows(after,"Settlements")
            ? after.List("Settlements").SelectMany(s=>s.List("Districts")).Where(d=>d.I("TileIndex")==target).Take(2).ToArray()
            : [];
        var mil=after.P("Military");
        var fort=HasRows(mil,"ActiveBattles")
            ? mil.List("ActiveBattles").Where(b=>b.P("ViewerTurn").List("VisibleFortifications").Any(f=>f.I("TileIndex")==target)).Take(2).ToArray()
            : [];
        var defence=new List<string>();
        if(name!="")defence.Add("visible district: "+name);
        if(local is [var site] && site.I("Column")==tx && site.I("Row")==ty && IsReadyFlag(site,"IsFortified") && (name=="" || site.S("DefinitionName")==name))
            defence.Add($"native IsFortified={site.B("IsFortified")}");
        else if(local.Length==0 && fort is [var wall] && wall.P("IsFinished").ValueKind==JsonValueKind.False && wall.At("ViewerTurn.EmpireIndex").D()==seat)
            defence.Add("visible battle fortification present");
        else if(local.Length==0 && fort.Length==0 && name!="")
            defence.Add("district wall/fortification state not exposed here. A district alone does not confirm a combat target. battle_preview is read-only. attack requests combat");
        if(defence.Count>0)destNotes.Add(string.Join("; ",defence));
        if(IsReadyFlag(dest,"IsWater") && IsReadyFlag(actor,"CanMoveOnWater")){
            if(dest.B("IsWater") && !actor.B("CanMoveOnWater"))
                destNotes.Add($"destination is Water and armyId={actor.P("ArmyGuid").Value()} reports CanMoveOnWater=False");
            else if(!dest.B("IsWater") && actor.S("SpawnType")=="Maritime")
                destNotes.Add($"destination is Land and armyId={actor.P("ArmyGuid").Value()} reports SpawnType=Maritime");
        }
        if(HasRows(mil,"ActiveBattles")){
            var arenaBattles=mil.List("ActiveBattles").Where(b=>b.P("BattleGuid").D() is >0 && b.P("IsFinished").ValueKind==JsonValueKind.False &&
                b.At("ViewerTurn.EmpireIndex").D()==seat && b.At("ViewerTurn.BattleState").Value()==b.S("BattleState") &&
                b.P("ViewerTurn").List("VisibleArenaTiles").Any(t=>t.D()==target)).Take(2).ToArray();
            if(arenaBattles is [var ab]){
                string bid=ab.P("BattleGuid").Value();
                bool hasEdges=HasRows(ab.P("ViewerTurn"),"VisibleReinforcementEdges");
                bool isEdge=hasEdges && ab.P("ViewerTurn").List("VisibleReinforcementEdges").Any(t=>t.D()==target);
                string suffix=isEdge
                    ? $" (listed reinforcement perimeter edge of battleId={bid}; map_route may report this edge blocked. Admission is checked separately. If this edge returned PlayerPathUnavailable, do not repeat move_reinforce without a new route. Use army_upkeep(op=reinforce) only if DirectJoin=true)"
                    : hasEdges ? $" (interior arena tile of battleId={bid}, not a listed reinforcement edge)" : "";
                destNotes.Add($"destination ({tx},{ty}) is inside a visible active battle arena{suffix}");
            }
        }
        if(HasRows(after.P("Map"),"ExploredTerritories") && dest.I("TerritoryIndex")>=0 &&
           after.P("Map").List("ExploredTerritories").Where(t=>t.I("TerritoryIndex")==dest.I("TerritoryIndex")).Take(2).ToArray() is [var terr] &&
           terr.P("OwnerEmpireIndex").ValueKind==JsonValueKind.Number && terr.P("OwnerEmpireIndex").TryGetInt32(out int owner) &&
           owner>=0 && owner!=seat &&
           after.P("Diplomacy").List("MajorRelations").Where(r=>r.I("OtherEmpireIndex")==owner).Take(2).ToArray() is [var peer] &&
           peer.P("ViewerAccess") is var acc && acc.I("ViewerEmpireIndex")==seat && acc.I("PartnerEmpireIndex")==owner &&
           IsReadyFlag(acc,"CanCrossTerritory") && IsReadyFlag(acc,"CanCrossCity")){
            string cav=!acc.B("CanCrossTerritory")
                ? " (diplomatic border state only; own IsTrespassing/CanTrespass flags and EmpireDetectionBits apply for Expansionist trespass)"
                : "";
            destNotes.Add($"Destination territory E{owner} ViewerAccess.CanCrossTerritory={acc.B("CanCrossTerritory")}{cav}");
            if(!string.IsNullOrWhiteSpace(name))destNotes.Add($"Destination ViewerAccess.CanCrossCity={acc.B("CanCrossCity")}");
        }
        if(destNotes.Count>0)destNotes[0]="[Destination] "+destNotes[0];
        if(dest.P("NodeFlags").ValueKind==JsonValueKind.String &&
           !dest.S("NodeFlags").Contains("Stoppable",StringComparison.OrdinalIgnoreCase))
            destNotes.Add("destination terrain is non-stoppable/impassable");
        return destNotes.Count>0 ? $" | Visible destination observations for ({tx},{ty}): {string.Join("; ",destNotes)}" : "";
    }
    static string StoppedText(ShortMarch trip,string body){
        var a=trip.First;var b=trip.Last;
        string cause=trip.DestBlockerNote.Length>0
            ? "movement spent; see visible destination observations below"
            : "movement spent; interruption cause unconfirmed";
        string core=$"SUCCESS: Army `{a.Army}` moved from `({a.X},{a.Y})` to `({b.X},{b.Y})` and stopped short of "+
            $"`({trip.Target%trip.Width},{trip.Target/trip.Width})` ({cause}). "+
            $"Inspect `map_hex(armyId=\"{a.Army}\")` before issuing the next order.{trip.DestBlockerNote}";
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