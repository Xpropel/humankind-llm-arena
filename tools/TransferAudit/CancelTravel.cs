using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    sealed record RouteCancellation(string Army,int Start,int Width,int Tile,int Destination,J Previous,J Current,string[] Units);
    static RouteCancellation? ReadCancellation(ActionWitness w)
    {
        if(w.Kind!="cancel_army_movement" || w.Order!="OrderCancelArmyMovement" ||
            !WholeObject(w.Args,2) || !WholeObject(w.Parameters,1) || w.Args.S("op")!="cancel_move")return null;
        return StationaryRouteEnd(w,false);
    }

    // A stationary change of destination is not necessarily a cancellation
    // order. Direct founding can end a route while spending remaining MP.
    static RouteCancellation? StationaryRouteEnd(ActionWitness w,bool founding)
    {
        var m=w.Before.P("Meta");var n=w.After.P("Meta");var t=w.Primary;var arg=w.Args;var p=w.Parameters;
        int width=m.I("WorldWidth"),height=m.I("WorldHeight"),start=m.I("SandboxFrame");
        string id=p.S("armyGuid");
        if(!SuccessfulOrder(t) || t.I("OutcomeKind")!=1 || t.S("ActionId")=="" || t.S("ActionType")!=w.Kind ||
            t.S("OrderType")!=w.Order || !PositiveId(id) || arg.P("armyId").Value()!=id || w.T<=0 || w.Seat<0 || w.Round<=0 ||
            start<0 || n.I("SandboxFrame")!=w.Frame || start>=w.Frame ||
            width<=0 || height<=0 || (long)width*height>1000000 || width!=n.I("WorldWidth") || height!=n.I("WorldHeight") ||
            m.S("GameId")=="" || m.S("LoadId")=="" || m.S("GameId")!=n.S("GameId") || m.S("LoadId")!=n.S("LoadId") ||
            m.I("SeatObservationSequence")<=0 || m.I("SeatObservationSequence")>=n.I("SeatObservationSequence") ||
            Stamp(m,"CapturedAtUtc") is not {} begin || Stamp(n,"CapturedAtUtc") is not {} end || begin>=end)return null;
        J Actor(J v)
        {
            var meta=v.P("Meta");
            if(meta.I("Turn")!=w.T || meta.I("EmpireIndex")!=w.Seat || !meta.B("IsAlive") || meta.P("WorldSeed").Known() ||
                !HasRows(v,"UnavailableSections") || v.List("UnavailableSections").Any() ||
                v.P("Military").List("OwnArmies").Where(x=>x.P("ArmyGuid").Value()==id).Take(2).ToArray() is not [var army] ||
                army.I("OwnerEmpireIndex")!=w.Seat || !army.P("OwnCondition").B("OwnRosterVerified") ||
                army.At("OwnCondition.IsLockedByBattle").ValueKind!=JsonValueKind.False ||
                !ExactSite(army,army,width,height) || !HasRows(army,"Units") ||
                army.I("UnitsTotalCount")!=army.List("Units").Count() || army.I("UnitsTotalCount")<=0)return default;
            return army;
        }
        var from=Actor(w.Before);var to=Actor(w.After);int prior=from.I("GoToDestinationTileIndex");
        if(!from.Known() || !to.Known() || from.I("TileIndex")!=to.I("TileIndex") ||
            prior<0 || prior>=width*height || prior==from.I("TileIndex") ||
            !from.P("OwnCondition").B("HasGoToAction") || to.At("OwnCondition.HasGoToAction").ValueKind!=JsonValueKind.False ||
            to.At("OwnCondition.CanFurtherGoToAction").ValueKind!=JsonValueKind.False ||
            to.P("GoToDestinationTileIndex").ValueKind!=JsonValueKind.Null ||
            to.P("GoToDestinationTurn").ValueKind!=JsonValueKind.Null)return null;
        string[] MemberIds(J army)=>army.List("Units").Select(x=>x.P("UnitGuid").Value()).Order().ToArray();
        var ids=MemberIds(from);
        if(!UniquePositive(ids) || !ids.SequenceEqual(MemberIds(to)))return null;
        foreach(string key in ids){
            J Unit(J army)=>army.List("Units").Single(u=>u.P("UnitGuid").Value()==key);
            var earlier=Unit(from);var subsequent=Unit(to);
            if(!MemoryName(earlier.S("DefinitionName")) || earlier.S("DefinitionName")!=subsequent.S("DefinitionName") ||
                earlier.P("MovementRatioExact").D() is not decimal ratio || ratio<0 || ratio>1 ||
                subsequent.P("MovementRatioExact").D()!=(founding?0:ratio) ||
                new[]{earlier,subsequent}.Any(u=>u.P("MovementRatio").ValueKind!=JsonValueKind.Number ||
                    !u.P("MovementRatio").TryGetSingle(out float display) || display!=(float)u.P("MovementRatioExact").D()!.Value))return null;
        }
        return new(id,start,width,from.I("TileIndex"),prior,from,to,ids);
    }

    static bool NativeCancellation(ActionWitness w,RouteCancellation c,SimulationWitness a,SimulationWitness b)
    {
        if(!WitnessPair(a,b,w.T,w.Seat,c.Start,w.Frame) || a.Width!=c.Width || a.Height!=w.Before.P("Meta").I("WorldHeight"))return false;
        bool Fits(SimulationWitness sample,J own,bool prior){
            var sim=sample.Actual;
            var actor=Identified(sim,"Armies",c.Army);var route=Identified(sim,"Travel",c.Army);
            if(!actor.Known() || !route.Known() || sim.I("TravelReadback")!=1 ||
                !ExactSite(actor,own,sample.Width,sample.Height) || !TravelStamp(route,own,w.Seat,sample.Width,sample.Height) ||
                !actor.List("Units").Select(x=>x.Value()).Order().SequenceEqual(c.Units) ||
                !route.List("Units").Select(x=>x.P("Id").Value()).Order().SequenceEqual(c.Units) ||
                (prior?route.I("Destination")!=c.Destination:route.P("FinalNodeTurn").ValueKind!=JsonValueKind.Null ||
                    route.P("ActionStart").ValueKind!=JsonValueKind.Null))return false;
            foreach(var u in own.List("Units")){
                var member=Identified(route,"Units",u.P("UnitGuid").Value());
                if(NativeDecimal(member.P("Movement"),sample.Scale)!=u.P("MovementRatioExact").D() ||
                    NativeDecimal(member.P("Health"),sample.Scale) is not decimal hp || hp<0 || hp>1 ||
                    u.P("HealthRatio").ValueKind!=JsonValueKind.Number ||
                    !u.P("HealthRatio").TryGetSingle(out var health) || health!=(float)hp)return false;
            }
            return true;
        }
        return Fits(a,c.Previous,true) && Fits(b,c.Current,false);
    }

    static bool? CancellationText(ActionWitness w,RouteCancellation c)
    {
        string lead="SUCCESS: Cancelled movement for Army "+(char)96+c.Army+(char)96+".";
        var rows=w.Body.Replace("\r\n","\n").Split('\n');
        if(rows[0]!=lead || w.Body.Split("Cancelled movement for Army ").Length!=2)return false;
        string[] markers=["Route cleared for armyId="," | Previous destination "," | Position unchanged "," | Movement ratios unchanged "];
        if(!markers.Any(k=>w.Body.Contains(k,StringComparison.Ordinal)))return null;
        string expected=$"Route cleared for armyId={c.Army} F{c.Start} -> F{w.Frame} | Previous destination "+
            $"({c.Destination%c.Width},{c.Destination/c.Width}) | Position unchanged ({c.Tile%c.Width},{c.Tile/c.Width})"+
            $" | Movement ratios unchanged for {c.Units.Length} unit(s).";
        return rows.Length>=2 && rows[1]==expected && markers.All(k=>w.Body.Split(k).Length==2);
    }
    void CheckCancellation(ActionWitness w)
    {
        var c=ReadCancellation(w);
        CheckValue("GameEffect",w.T,w.Seat,w.Round,w.Frame,w.Kind+".RouteClearedAndStationary","bound",c==null?"different":"bound");
        if(c==null)return;
        var detail=CancellationText(w,c);
        CheckValue("RouteCancellation",w.T,w.Seat,w.Round,w.Frame,"DestinationPositionAndMovement","bound",
            detail==true?"bound":"different",w.Delivery??(detail==null?"NotRecorded":null));
        CheckValue("FeedbackFacts",w.T,w.Seat,w.Round,w.Frame,w.Kind+".CancelledArmy","bound",detail==false?"different":"bound",w.Delivery);
    }
    static TargetAssessment CancellationTarget(ActionWitness w,SimulationWitness a,SimulationWitness b,Check[] rows)
    {
        if(rows.Count(x=>x.Stage=="GameEffect" && x.Status=="Match" && x.Turn==w.T && x.Seat==w.Seat &&
            x.Round==w.Round && x.Frame==w.Frame && x.Key==w.Kind+".RouteClearedAndStationary")!=1 ||
            ReadCancellation(w) is not {} c)return Unread("UnboundCancellation");
        if(a.Actual.I("TravelReadback")!=1 || b.Actual.I("TravelReadback")!=1)return Unread("NoNativeTravelReadback");
        return Observed(NativeCancellation(w,c,a,b),"NativeDestinationClearedPositionAndMovement");
    }
}