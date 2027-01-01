using System.Globalization;
using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    // A start on the army's current tile. Do not infer a march, stop, completion,
    // payout or destruction of the underlying district from this predicate.
    static bool StartRaidRule(ActionWitness w)=>w.Kind=="ransack_tile" && w.Order=="OrderRansack" &&
        w.Args.S("op")=="ransack" && w.Args.P("stop").ValueKind==JsonValueKind.False && w.Parameters.S("stop")=="false";

    static CursorMove? StationaryRaid(ActionWitness w)
    {
        if(!StartRaidRule(w))return null;
        var cmd=w.Parameters;var args=w.Args;var ticket=w.Primary;
        var a=w.Before.P("Meta");var b=w.After.P("Meta");
        int width=a.I("WorldWidth"),height=a.I("WorldHeight"),x=args.I("x"),y=args.I("y");
        int majors=a.I("NumberOfMajorEmpires");
        string id=cmd.S("armyGuid");
        if(!SuccessfulOrder(ticket) || ticket.I("OutcomeKind")!=1 || ticket.S("ActionId")=="" ||
           ticket.S("ActionType")!=w.Kind || ticket.S("OrderType")!=w.Order || !UniqueKeys(ticket) ||
           args.ValueKind!=JsonValueKind.Object || cmd.ValueKind!=JsonValueKind.Object || !UniqueKeys(cmd) || !UniqueKeys(args) ||
           args.EnumerateObject().Count()!=5 || cmd.EnumerateObject().Count()!=3 || !PositiveId(id) || args.S("armyId")!=id ||
           w.Seat<0 || w.Seat>=majors || w.T<=0 || w.Round<=0 || width<=0 || height<=0 || (long)width*height>int.MaxValue ||
           x<0 || x>=width || y<0 || y>=height || a.I("SandboxFrame")<0 || b.I("SandboxFrame")!=w.Frame ||
           w.Frame<=a.I("SandboxFrame") || a.P("SeatObservationSequence").D() is not decimal sequence || sequence<=0 ||
           !(b.P("SeatObservationSequence").D()>sequence) || !(Stamp(a,"CapturedAtUtc")<Stamp(b,"CapturedAtUtc")) ||
           !PositiveId(a.P("EmpireGuid").Value()) || a.P("EmpireGuid").Value()!=b.P("EmpireGuid").Value() ||
           new[]{"GameId","LoadId","BridgeVersion"}.Any(k=>string.IsNullOrWhiteSpace(a.S(k)) || a.S(k)!=b.S(k)))return null;
        int tile=x+y*width;
        if(cmd.S("tileIndex")!=tile.ToString(CultureInfo.InvariantCulture))return null;
        J old=default,now=default;
        string? district=null,definition=null;int territory=-1,owner=-1;
        string[]? roster=null;
        foreach(bool second in new[]{false,true}){
            var v=second?w.After:w.Before;var m=v.P("Meta");var mil=v.P("Military");var map=v.P("Map");
            if(!UniqueKeys(m) || m.I("Turn")!=w.T || m.I("EmpireIndex")!=w.Seat || m.I("WorldWidth")!=width ||
               m.I("WorldHeight")!=height || m.I("NumberOfMajorEmpires")!=majors || m.S("BridgeVersion")!="0.6.20" ||
               m.P("WorldSeed").ValueKind!=JsonValueKind.Null || m.P("WorldWrap").ValueKind!=a.P("WorldWrap").ValueKind ||
               m.P("WorldWrap").ValueKind is not (JsonValueKind.True or JsonValueKind.False) || !m.B("IsAlive") ||
               !HasRows(v,"UnavailableSections") || v.List("UnavailableSections").Any() || !map.B("HexTilesIncluded") ||
               map.List("ExploredHexTiles").Where(h=>h.I("TileIndex")==tile).ToArray() is not [var cell] ||
               !UniqueKeys(cell) || cell.S("VisibilityState")!="LiveVisible" || cell.I("Column")!=x || cell.I("Row")!=y ||
               cell.P("VisibleArmyGuid").Value()!=id || !PositiveId(cell.P("VisibleDistrictGuid").Value()) ||
               cell.P("VisibleDistrictGuid").Value()==id || string.IsNullOrWhiteSpace(cell.S("DistrictName")) ||
               cell.I("TerritoryIndex")<0 || map.List("ExploredTerritories").Where(r=>r.I("TerritoryIndex")==cell.I("TerritoryIndex"))
                 .ToArray() is not [var area] || !UniqueKeys(area) || area.I("OwnerEmpireIndex")<0 ||
               area.I("OwnerEmpireIndex")>=majors || area.I("OwnerEmpireIndex")==w.Seat)return null;
            if(!second){
                district=cell.P("VisibleDistrictGuid").Value();definition=cell.S("DistrictName");
                territory=cell.I("TerritoryIndex");owner=area.I("OwnerEmpireIndex");
            }
            if(cell.I("TerritoryIndex")!=territory || area.I("OwnerEmpireIndex")!=owner ||
               cell.P("VisibleDistrictGuid").Value()!=district || cell.S("DistrictName")!=definition ||
               map.List("ExploredHexTiles").Count(h=>h.P("VisibleDistrictGuid").Value()==district)!=1 ||
               !HasRows(mil,"VisibleForeignArmies") || mil.List("VisibleForeignArmies").Any(z=>z.I("TileIndex")==tile) ||
               !HasRows(mil,"OwnArmies") || !UniquePositive(mil.List("OwnArmies").Select(z=>z.P("ArmyGuid").Value())) ||
               !UniquePositive(mil.List("OwnArmies").SelectMany(z=>z.List("Units")).Select(u=>u.P("UnitGuid").Value())) ||
               mil.List("OwnArmies").Where(z=>z.I("TileIndex")==tile).ToArray() is not [var actor] ||
               !UniqueKeys(actor) || actor.P("ArmyGuid").Value()!=id || !KnownPosition(ArmyMark(actor),width,height,w.Seat) ||
               actor.S("State")!=(second?"Ransacking":"Idle") || ArmyMark(actor).Moving!=false ||
               actor.P("GoToDestinationTileIndex").ValueKind!=JsonValueKind.Null ||
               actor.At("OwnCondition.IsLockedByBattle").ValueKind!=JsonValueKind.False ||
               actor.At("OwnCondition.OwnRosterVerified").ValueKind!=JsonValueKind.True)return null;
            var ids=actor.List("Units").Select(k=>k.P("UnitGuid").Value()).Order().ToArray();
            if(ids.Length==0 || ids.Length!=actor.I("UnitsTotalCount") || !UniquePositive(ids) ||
               roster!=null && !roster.SequenceEqual(ids))return null;
            roster=ids;
            if(!HasRows(mil,"ActiveRansacks") || !HasRows(mil,"CompletedRansacks") ||
               mil.List("ActiveRansacks").Concat(mil.List("CompletedRansacks")).Any(z=>!PositiveId(z.P("ArmyGuid").Value())) ||
               mil.List("CompletedRansacks").Any(z=>z.P("ArmyGuid").Value()==id && z.I("TileIndex")==tile))return null;
            var operations=mil.List("ActiveRansacks").Where(z=>z.P("ArmyGuid").Value()==id || z.I("TileIndex")==tile).ToArray();
            if(!second){
                if(operations.Length!=0)return null;
                old=actor;
                continue;
            }
            if(operations is not [var op] || !UniqueKeys(op) || op.P("ArmyGuid").Value()!=id || op.I("ArmyEmpireIndex")!=w.Seat ||
               op.I("TileIndex")!=tile || op.I("Column")!=x || op.I("Row")!=y || op.I("TargetEmpireIndex")!=owner ||
               op.S("TargetType")!="District" || op.S("DistrictDefinitionName")!=definition ||
               op.P("IsAdministrativeCenter").ValueKind is not (JsonValueKind.True or JsonValueKind.False) ||
               op.I("InitialDuration")<=0 || op.I("RemainingTurns")!=op.I("InitialDuration") ||
               op.P("TurnCompleted").ValueKind!=JsonValueKind.Null ||
               new[]{"Science","Food","Money","Fame","Influence","Population"}
                   .Any(k=>op.P(k+"RewardReceivedExact").ValueKind!=JsonValueKind.Null))return null;
            now=actor;
        }
        return new(id,"",tile,false,old,now,default,default);
    }

    void CheckStationaryRaid(ActionWitness w,J tool)
    {
        var action=StationaryRaid(w);
        bool valid=action!=null && UniqueKeys(tool) && tool.I("ProviderCallSequence")>0 && BoundArmyObservation(w,tool,"army_upkeep");
        CheckValue("GameEffect",w.T,w.Seat,w.Round,w.Frame,"StationaryRansackStart","bound",valid?"bound":"",
            valid?null:"UnboundStationaryRansack");
        if(!valid)return;
        string note=$"Army {action!.Army} started ransacking at tile {action.Tile}. Completion has not been observed.";
        bool exact=w.Delivery==null && w.Primary.S("VerificationMessage")==note &&
            VerifiedBody(tool.P("Delivery"),w.Body)==w.Body && ActionBody(w.Body,w.Before,w.After,w.Seat)=="SUCCESS: "+note;
        CheckValue("FeedbackFacts",w.T,w.Seat,w.Round,w.Frame,"StationaryRansackNotice","observed",exact?"observed":"different",w.Delivery);
    }

    static TargetAssessment StationaryRaidTarget(ActionWitness w,SimulationWitness a,SimulationWitness b,Check[] proof)
    {
        if(StationaryRaid(w) is not {} action || !WitnessPair(a,b,w.T,w.Seat,w.Before.P("Meta").I("SandboxFrame"),w.Frame) ||
           proof.Count(q=>q.Stage=="GameEffect" && q.Key=="StationaryRansackStart" && q.Turn==w.T && q.Seat==w.Seat &&
               q.Round==w.Round && q.Frame==w.Frame && q.Status=="Match")!=1)return Unread("UnboundStationaryRansack");
        return ObservedArmyTarget(w,a,b,action);
    }
}
