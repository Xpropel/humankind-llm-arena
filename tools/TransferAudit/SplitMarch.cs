using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    // A single selected unit can split off and already be marching when control returns.
    // A signed route is not evidence of arrival, occupation or collection.
    sealed record SplitLeg(string Source,string NewArmy,string Unit,int Start,int Present,int Target,bool Marker);
    static bool SplitRequested(ActionWitness w)=>w.Kind=="army_cursor_order" && w.Order=="OrderSplitAndGoTo" &&
        w.Parameters.S("cursor")=="Move" && w.Args.S("cursor")=="Move" && PositiveId(w.Args.S("units"));
    static string ArmyNumber(J a)=>a.P("ArmyGuid").Value();
    static string SoldierNumber(J u)=>u.P("UnitGuid").Value();
    static J SplitCell(J view,int tile){
        var m=view.P("Meta");
        int width=m.I("WorldWidth"),height=m.I("WorldHeight");
        if(width<=0 || height<=0 || tile<0 || tile>=(long)width*height ||
            view.P("Map").List("ExploredHexTiles").Where(x=>x.I("TileIndex")==tile).Take(2).ToArray() is not [var cell] ||
            cell.S("VisibilityState")!="LiveVisible" || cell.I("Column")!=tile%width || cell.I("Row")!=tile/width ||
            cell.P("VisibleArmyGuid").ValueKind!=JsonValueKind.Number)return default;
        return cell;
    }
    static bool SplitGrid(J view,int tile,string id,bool emptyAllowed=false){
        var cell=SplitCell(view,tile);
        string marker=cell.P("VisibleArmyGuid").Value();
        if(id=="0")return marker=="0";
        int occurrences=view.P("Map").List("ExploredHexTiles").Count(h=>h.S("VisibilityState")=="LiveVisible" &&
            h.P("VisibleArmyGuid").Value()==id);
        return marker==id && occurrences==1 || emptyAllowed && marker=="0" && occurrences==0;
    }
    static bool SplitScope(J view,int t,int e){
        var meta=view.P("Meta");var mil=view.P("Military");
        if(!meta.B("IsAlive") || meta.P("WorldSeed").Known() || !PositiveId(meta.P("EmpireGuid").Value()) ||
            meta.I("Turn")!=t || meta.I("EmpireIndex")!=e || t<=0 || e<0 ||
            meta.I("SandboxFrame")<0 || meta.P("SeatObservationSequence").D() is not >0 ||
            meta.I("WorldWidth")<=0 || meta.I("WorldHeight")<=0 || (long)meta.I("WorldWidth")*meta.I("WorldHeight")>int.MaxValue ||
            Stamp(meta,"CapturedAtUtc") is not {} when || when==default || meta.S("BridgeVersion")!="0.6.20" ||
            string.IsNullOrWhiteSpace(meta.S("GameId")) || string.IsNullOrWhiteSpace(meta.S("LoadId")) ||
            !HasRows(view,"UnavailableSections") || view.List("UnavailableSections").Any() ||
            !view.P("Map").B("HexTilesIncluded") || !HasRows(view.P("Map"),"ExploredHexTiles") ||
            !HasRows(mil,"OwnArmies") || !HasRows(mil,"VisibleForeignArmies") ||
            !HasRows(mil,"OwnSquadrons") || mil.List("OwnSquadrons").Any())return false;
        var seen=new HashSet<string>(StringComparer.Ordinal);
        foreach(var army in mil.List("OwnArmies")){
            string id=ArmyNumber(army);
            if(!PositiveId(id) || !seen.Add(id) || army.I("OwnerEmpireIndex")!=e ||
                army.At("OwnCondition.OwnRosterVerified").ValueKind!=JsonValueKind.True ||
                !ExactSite(army,army,meta.I("WorldWidth"),meta.I("WorldHeight")) ||
                !HasRows(army,"Units") || army.I("UnitsTotalCount")<=0 || army.I("UnitsTotalCount")!=army.List("Units").Count())return false;
            foreach(var unit in army.List("Units"))
                if(!PositiveId(SoldierNumber(unit)) || !seen.Add(SoldierNumber(unit)) ||
                   string.IsNullOrWhiteSpace(unit.S("DefinitionName")))return false;
        }
        return seen.Count>0;
    }
    static bool SplitClocks(J first,J last)=>SplitMetaClocks(first.P("Meta"),last.P("Meta"));
    static bool SplitMetaClocks(J a,J b){
        return a.I("SandboxFrame")<b.I("SandboxFrame") && a.P("SeatObservationSequence").D()<b.P("SeatObservationSequence").D() &&
            Stamp(a,"CapturedAtUtc")<Stamp(b,"CapturedAtUtc") &&
            new[]{"GameId","LoadId","BridgeVersion","EmpireGuid","WorldHeight","WorldWidth","WorldWrap"}.All(k=>
                a.P(k).Known() && a.P(k).Value()==b.P(k).Value());
    }
    static bool SplitIdle(J army,int? destination=null){
        var condition=army.P("OwnCondition");
        return army.S("State")=="Idle" &&
            new[]{"IsAutoExplore","IsLocked","IsRetreating"}.All(k=>army.P(k).ValueKind==JsonValueKind.False) &&
            condition.P("IsLockedByBattle").ValueKind==JsonValueKind.False &&
            condition.P("CanFurtherGoToAction").ValueKind==JsonValueKind.False &&
            condition.P("HasGoToAction").ValueKind==(destination.HasValue?JsonValueKind.True:JsonValueKind.False) &&
            (destination.HasValue?army.I("GoToDestinationTileIndex")==destination:
                army.P("GoToDestinationTileIndex").ValueKind==JsonValueKind.Null);
    }
    static SplitLeg? ReadSplitLeg(ActionWitness w){
        var a=w.Before;var b=w.After;var p=w.Parameters;var q=w.Args;var ticket=w.Primary;
        if(!SplitRequested(w) || !SuccessfulOrder(ticket) || ticket.S("ActionType")!=w.Kind ||
           ticket.S("OrderType")!=w.Order || ticket.S("ActionId")=="" || ticket.S("PathResultStatus")!="Success" ||
           !UniqueKeys(p) || !UniqueKeys(q) || p.ValueKind!=JsonValueKind.Object || q.ValueKind!=JsonValueKind.Object ||
           p.EnumerateObject().Count()!=8 || q.EnumerateObject().Count()!=6 ||
           !SplitScope(a,w.T,w.Seat) || !SplitScope(b,w.T,w.Seat) || !SplitClocks(a,b) ||
           w.Frame!=b.P("Meta").I("SandboxFrame"))return null;
        var m=a.P("Meta");int width=m.I("WorldWidth"),height=m.I("WorldHeight");
        string parent=q.S("armyId"),unit=q.S("units");
        if(!PositiveId(parent) || parent!=p.S("armyGuid") || unit!=p.S("unitGuids") ||
            p.S("fromFrame")!=m.I("SandboxFrame").ToString() ||
            p.S("acceptConditions")!="None" || q.S("acceptConditions")!="None" ||
            q.P("x").ValueKind!=JsonValueKind.Number || q.P("y").ValueKind!=JsonValueKind.Number ||
            q.I("x")<0 || q.I("y")<0 || q.I("x")>=width || q.I("y")>=height)return null;
        int dest=q.I("x")+q.I("y")*width;
        var prev=a.P("Military").List("OwnArmies").ToDictionary(ArmyNumber,StringComparer.Ordinal);
        var post=b.P("Military").List("OwnArmies").ToDictionary(ArmyNumber,StringComparer.Ordinal);
        if(p.S("tileIndex")!=dest.ToString() || !prev.TryGetValue(parent,out var old) || !SplitIdle(old) ||
            !post.TryGetValue(parent,out var left) || !SplitIdle(left) || post.Count!=prev.Count+1 ||
            post.Keys.Except(prev.Keys).Take(2).ToArray() is not [var spawned])return null;
        J fresh=post[spawned];int start=old.I("TileIndex"),at=fresh.I("TileIndex");
        if(!SplitIdle(fresh,dest) || old.I("UnitsTotalCount")<2 || left.I("TileIndex")!=start ||
            start==dest || at==start || at==dest || p.S("expectedOrigin")!=start.ToString() ||
            fresh.List("Units").ToArray() is not [var soldier] || SoldierNumber(soldier)!=unit ||
            old.List("Units").Where(u=>SoldierNumber(u)==unit).ToArray() is not [var prior] ||
            soldier.S("DefinitionName")!=prior.S("DefinitionName") ||
            prior.P("MovementRatioExact").D() is not decimal mp || mp<=0 || mp>1 ||
            soldier.P("MovementRatioExact").D() is not decimal now || now<0 || now>=mp ||
            string.Join(",",old.List("Units").Select(SoldierNumber))!=p.S("observedRoster"))return null;
        foreach(var (id,army) in prev){
            if(!post.TryGetValue(id,out var match))return null;
            var members=army.List("Units").Where(u=>SoldierNumber(u)!=unit).OrderBy(SoldierNumber).ToArray();
            var remaining=match.List("Units").OrderBy(SoldierNumber).ToArray();
            if(members.Length!=remaining.Length || !members.Zip(remaining).All(z=>SoldierNumber(z.First)==SoldierNumber(z.Second) &&
                z.First.S("DefinitionName")==z.Second.S("DefinitionName")))return null;
        }
        foreach(var v in new[]{a,b}){
            var mil=v.P("Military");
            if(!SplitGrid(v,start,parent) || !SplitGrid(v,dest,"0") ||
               mil.List("VisibleForeignArmies").Any(x=>x.ValueKind!=JsonValueKind.Object || ArmyNumber(x)==parent ||
                   ArmyNumber(x)==spawned || x.I("TileIndex")==start || x.I("TileIndex")==dest || x.I("TileIndex")==at) ||
               mil.List("OwnArmies").Any(x=>x.I("TileIndex")==dest || x.I("TileIndex")==start && ArmyNumber(x)!=parent ||
                    x.I("TileIndex")==at && ArmyNumber(x)!=spawned))return null;
        }
        if(!SplitGrid(a,at,"0") || !SplitGrid(b,at,spawned,true))return null;
        return new(parent,spawned,unit,start,at,dest,SplitGrid(b,at,spawned));
    }

    static string? SplitBody(ActionWitness w,J tool,SplitLeg leg){
        if(w.Delivery!=null || VerifiedBody(tool.P("Delivery"),w.Body) is not string body)return null;
        string old=$"OrderSplitAndGoTo confirmed. New army {leg.NewArmy} is moving to tile {leg.Target}.";
        string prefix=$"\nF{w.Frame} unit {leg.Unit} left {leg.Source}. ";
        string expanded=old+prefix+(leg.Marker?
            $"Army {leg.NewArmy} in transit at tile {leg.Present}. It cannot use continue_routes now. Check military next turn.":
            $"Roster shows army {leg.NewArmy} in transit at tile {leg.Present}. No map marker. Recheck military next turn.");
        string message=w.Primary.S("VerificationMessage");
        if(body!="SUCCESS: "+message)return null;
        return message==old?"RouteOnly":message==expanded && body.Length<=200?
            (leg.Marker?"ObservedRouteAndMarker":"ObservedRouteWithoutFlag"):null;
    }
    void CheckSplitLeg(ActionWitness w,J action,J tool,int ordinal,int count){
        var leg=OwnSingleActionBound(w,action,tool,ordinal,count,w.Kind) && CursorEcho(w,tool)?ReadSplitLeg(w):null;
        CheckValue("GameEffect",w.T,w.Seat,w.Round,w.Frame,"SplitAndMarch","bound",leg==null?"":"bound",
            leg==null?"UnboundSplit":"InTransit");
        if(leg==null)return;
        string? word=SplitBody(w,tool,leg);
        CheckValue("FeedbackFacts",w.T,w.Seat,w.Round,w.Frame,"SplitRouteAndNewRoster","bound",word==null?"":"bound",
            w.Delivery??(word==null?"UnboundSplitText":null));
    }
    // Compare the player roster to Simulation rather than a projection that can still list
    // the original unsplit formation. No future view can satisfy a missing clock here.
    static bool? SplitSimulation(SimulationWitness witness,J view,int target,int intermediate){
        var m=view.P("Meta");var sample=witness.Snapshot;var sim=witness.Actual;
        int seat=witness.Viewer,width=witness.Width,height=witness.Height;
        if(!SplitScope(view,witness.Turn,seat) || width!=m.I("WorldWidth") || height!=m.I("WorldHeight") ||
            target<0 || target>=(long)width*height || intermediate<0 || intermediate>=(long)width*height ||
            sample.I("Tiles")!=(long)width*height || sample.I("DetailSchema")!=3 || sample.I("Revision")<0 ||
            sample.I("One")!=witness.Scale || witness.Scale<=0 || sample.I("Turn")!=witness.Turn ||
            sample.I("Frame")!=witness.Frame || witness.Frame!=m.I("SandboxFrame") ||
            sim.I("Seat")!=seat || !PublishedAt(sim.I("Frame"),witness.Frame) ||
            sample.S("Game")!=m.S("GameId") || sample.S("Load")!=m.S("LoadId") ||
            Stamp(sample,"BeganUtc") is not {} begin || Stamp(sample,"Utc") is not {} end ||
            begin>end || !(end<=Stamp(m,"CapturedAtUtc")) || sample.I("TravelReadback")!=1 || sim.I("TravelReadback")!=1 ||
            sample.List("Seats").Where(x=>x.I("Seat")==seat).Take(2).ToArray() is not [var own] ||
            own.P("Simulation").ValueKind!=JsonValueKind.Object || sim.ValueKind!=JsonValueKind.Object ||
            Digest(own.P("Simulation").GetRawText())!=witness.NativeSha256 || Digest(sim.GetRawText())!=witness.NativeSha256 ||
            !UniqueKeys(sim) || !HasRows(sim,"Travel") || !HasRows(sim,"Armies"))return null;
        var roster=view.P("Military").List("OwnArmies").ToArray();
        foreach(string key in new[]{"ExploredMask","VisibleMask"}){
            if(own.P(key).ValueKind!=JsonValueKind.String || !own.P(key).TryGetBytesFromBase64(out var mask) ||
                mask.Length!=((long)width*height+7)/8)return null;
            foreach(int i in new[]{target,intermediate})
                if((mask[i>>3]&(1<<(i&7)))==0)return null;
        }
        foreach(string key in new[]{"Armies","Travel"}){
            var ids=sim.List(key).Select(x=>x.P("Id").Value()).ToArray();
            if(!UniquePositive(ids))return null;
            if(!ids.Order().SequenceEqual(roster.Select(ArmyNumber).Order()))return false;
        }
        foreach(var shown in roster){
            string id=ArmyNumber(shown);
            var formation=Identified(sim,"Armies",id);var travel=Identified(sim,"Travel",id);
            if(!HasRows(formation,"Units") || !HasRows(travel,"Units") ||
               string.IsNullOrEmpty(formation.S("State")) || string.IsNullOrEmpty(shown.S("State")) ||
               !IsReadyFlag(travel,"Active") || MissingTravelEndpoint(travel))return null;
            string[] members=shown.List("Units").Select(SoldierNumber).Order().ToArray();
            if(TileOf(formation,witness)!=shown.I("TileIndex") || formation.S("State")!=shown.S("State") ||
                !members.SequenceEqual(formation.List("Units").Select(u=>u.Value()).Order()) ||
                !members.SequenceEqual(travel.List("Units").Select(u=>u.P("Id").Value()).Order()) ||
                !TravelStamp(travel,shown,seat,width,height))return false;
            foreach(var u in shown.List("Units")){
                if(u.P("MovementRatioExact").D() is not decimal mp || mp is <0 or >1 ||
                    NativeDecimal(Identified(travel,"Units",SoldierNumber(u)).P("Movement"),witness.Scale) is not decimal raw)return null;
                if(raw!=mp)return false;
            }
        }
        return true;
    }
    static TargetAssessment SplitTarget(ActionWitness w,SimulationWitness a,SimulationWitness b,Check[] proof){
        if(ReadSplitLeg(w) is not {} leg || !WitnessPair(a,b,w.T,w.Seat,w.Before.P("Meta").I("SandboxFrame"),w.Frame) ||
            proof.Count(k=>k.Stage=="GameEffect" && k.Key=="SplitAndMarch" && k.Status=="InTransit" &&
                k.Turn==w.T && k.Seat==w.Seat && k.Round==w.Round && k.Frame==w.Frame)!=1 ||
            !(Stamp(a.Snapshot,"Utc")<Stamp(b.Snapshot,"BeganUtc")))return Unread("UnboundSplitLeg");
        bool? first=SplitSimulation(a,w.Before,leg.Target,leg.Start), last=SplitSimulation(b,w.After,leg.Target,leg.Present);
        if(first==false || last==false)return Observed(false,"SplitRosterOrTravel");
        if(first==null || last==null)return Unread("SplitSimulationIncomplete");
        return new("InTransit",leg.Marker?"ConfirmedSplitAndMarch":"ConfirmedSplitAndMarchWithoutMapFlag");
    }
}
