using J=System.Text.Json.JsonElement;
using System.Text.Json;
using static Source;

internal sealed partial class Trial
{
    // Two disjoint predicates: newly started, or moving to merge with an unchanged
    // receiver. This rule never establishes completion, payout or a completed merge.
    sealed record CursorMove(string Army,string Receiver,int Tile,bool Merge,J First,J Last,J Left,J Right)
    {
        public bool LocatedByOwnRoster {get;init;}
    }
    static bool CursorRule(ActionWitness w)=>w.Kind=="army_cursor_order" &&
        (w.Order=="OrderGoToAndRansack" && w.Parameters.S("cursor")=="Ransack" ||
         w.Order=="OrderGoToAndMerge" && w.Parameters.S("cursor")=="Transfer");
    static CursorMove? CursorChange(ActionWitness w)
    {
        if(!CursorRule(w))return null;
        var t=w.Primary;var p=w.Parameters;var q=w.Args;
        var a=w.Before.P("Meta");var b=w.After.P("Meta");
        int start=a.I("SandboxFrame"),width=a.I("WorldWidth"),height=a.I("WorldHeight");
        bool merge=w.Order=="OrderGoToAndMerge";
        string id=p.S("armyGuid"),to=p.S("targetArmyGuid");
        if(!SuccessfulOrder(t) || t.S("ActionId")=="" || t.S("ActionType")!=w.Kind || t.S("OrderType")!=w.Order ||
            t.S("PathResultStatus")!="Success" || start<0 || b.I("SandboxFrame")!=w.Frame || w.Frame<=start ||
            w.T<=0 || w.Seat<0 || width<1 || height<1 || (long)width*height>int.MaxValue ||
            new[]{"GameId","LoadId","BridgeVersion"}.Any(k=>string.IsNullOrWhiteSpace(a.S(k)) || a.S(k)!=b.S(k)) ||
            a.P("SeatObservationSequence").D() is not decimal seq || seq<1 || !(b.P("SeatObservationSequence").D()>seq) ||
            Stamp(a,"CapturedAtUtc") is not {} time || !(Stamp(b,"CapturedAtUtc")>time) ||
            !PositiveId(id) || !UniqueKeys(p) || !UniqueKeys(q) || p.ValueKind!=JsonValueKind.Object ||
            q.ValueKind!=JsonValueKind.Object || p.EnumerateObject().Count()!=(merge?10:8) ||
            q.EnumerateObject().Count()!=(merge?7:6) || q.S("armyId")!=id || p.S("fromFrame")!=start.ToString() ||
            p.S("cursor")!=q.S("cursor") || p.S("acceptConditions")!="None" || q.S("acceptConditions")!="None" ||
            q.I("x")<0 || q.I("x")>=width || q.I("y")<0 || q.I("y")>=height ||
            merge && (!PositiveId(to) || to==id || q.S("targetArmyId")!=to))return null;
        int tile=q.I("x")+q.I("y")*width;
        if(p.S("tileIndex")!=tile.ToString())return null;
        J Cell(J v){
            var cells=v.P("Map").List("ExploredHexTiles").Where(z=>z.I("TileIndex")==tile).ToArray();
            return cells is [var h] && h.S("VisibilityState")=="LiveVisible" &&
                h.I("Column")==tile%width && h.I("Row")==tile/width?h:default;
        }
        foreach(var v in new[]{w.Before,w.After}){
            var m=v.P("Meta");var mil=v.P("Military");
            if(m.I("Turn")!=w.T || m.I("EmpireIndex")!=w.Seat || !m.B("IsAlive") ||
                m.I("WorldWidth")!=width || m.I("WorldHeight")!=height ||
                !HasRows(v,"UnavailableSections") || v.List("UnavailableSections").Any() ||
                !v.P("Map").B("HexTilesIncluded") || !Cell(v).Known() ||
                !HasRows(mil,"OwnArmies") || !UniquePositive(mil.List("OwnArmies").Select(z=>z.P("ArmyGuid").Value())) ||
                !UniquePositive(mil.List("OwnArmies").SelectMany(z=>z.List("Units")).Select(u=>u.P("UnitGuid").Value())))return null;
        }
        J Actor(J v,string who)=>v.P("Military").List("OwnArmies").SingleOrDefault(z=>z.P("ArmyGuid").Value()==who);
        bool Kept(J first,J last,string csv){
            var ids=csv.Split(',');
            if(!UniquePositive(ids))return false;
            return new[]{first,last}.All(z=>KnownPosition(ArmyMark(z),width,height,w.Seat) && z.P("OwnCondition").B("OwnRosterVerified") &&
                z.I("UnitsTotalCount")==ids.Length && z.List("Units").Select(u=>u.P("UnitGuid").Value()).Order().SequenceEqual(ids.Order()));
        }
        var old=Actor(w.Before,id);var now=Actor(w.After,id);
        if(!Kept(old,now,p.S("observedRoster")) || p.S("unitGuids")!=p.S("observedRoster") || q.S("units")!=p.S("unitGuids") ||
            p.S("expectedOrigin")!=old.P("TileIndex").Value() || old.I("TileIndex")==tile || old.I("TileIndex")==now.I("TileIndex") ||
            old.S("State")!="Idle" || ArmyMark(old).Moving!=false || old.P("GoToDestinationTileIndex").ValueKind!=JsonValueKind.Null)
            return null;
        if(merge){
            var l=Actor(w.Before,to);var r=Actor(w.After,to);
            if(!Kept(l,r,p.S("targetRoster")) || !RouteRecorded(old,now,tile,w.Seat,width,height) || now.S("State")!="Idle" ||
                new[]{l,r}.Any(z=>z.I("TileIndex")!=tile || ArmyMark(z).Moving!=false ||
                    z.P("GoToDestinationTileIndex").ValueKind!=JsonValueKind.Null) ||
                new[]{w.Before,w.After}.Any(v=>Cell(v).P("VisibleArmyGuid").Value()!=to))return null;
            return new(id,to,tile,true,old,now,l,r);
        }
        if(now.S("State")!="Ransacking" || now.I("TileIndex")!=tile || ArmyMark(now).Moving!=false ||
            now.P("GoToDestinationTileIndex").ValueKind!=JsonValueKind.Null)return null;
        var before=w.Before.P("Military");var after=w.After.P("Military");
        if(new[]{before,after}.Any(m=>!HasRows(m,"ActiveRansacks") || !HasRows(m,"CompletedRansacks") ||
            m.List("ActiveRansacks").Concat(m.List("CompletedRansacks")).Any(z=>!PositiveId(z.P("ArmyGuid").Value())) ||
            m.List("CompletedRansacks").Any(z=>z.P("ArmyGuid").Value()==id && z.I("TileIndex")==tile && z.I("TurnCompleted")==w.T)) ||
            before.List("ActiveRansacks").Any(z=>z.P("ArmyGuid").Value()==id) ||
            after.List("ActiveRansacks").Where(z=>z.P("ArmyGuid").Value()==id).ToArray() is not [var op] ||
            op.I("ArmyEmpireIndex")!=w.Seat || op.I("TileIndex")!=tile || op.I("Column")!=tile%width || op.I("Row")!=tile/width ||
            op.I("InitialDuration")<1 || op.I("RemainingTurns")<1 || op.P("TurnCompleted").ValueKind!=JsonValueKind.Null)return null;
        if(op.S("TargetType")!="District" || !PositiveId(Cell(w.Before).P("VisibleDistrictGuid").Value()) ||
            Cell(w.Before).P("VisibleDistrictGuid").Value()!=Cell(w.After).P("VisibleDistrictGuid").Value() ||
            op.S("DistrictDefinitionName")=="" || new[]{w.Before,w.After}.Any(v=>Cell(v).S("DistrictName")!=op.S("DistrictDefinitionName")))return null;
        bool fromTile=Cell(w.After).P("VisibleArmyGuid").Value()==id;
        if(!fromTile && !RosterAtDistrict(w,id,tile,Cell(w.Before),Cell(w.After),old,now,op))return null;
        return new(id,"",tile,false,old,now,default,default){LocatedByOwnRoster=!fromTile};
    }

    static bool CursorEcho(ActionWitness w,J tool)=>BoundArmyObservation(w,tool,w.Kind);
    static bool BoundArmyObservation(ActionWitness w,J tool,string expectedTool)
    {
        var d=tool.P("Delivery");var o=tool.P("Observation");var a=w.Before.P("Meta");var b=w.After.P("Meta");
        string id=w.Primary.S("ActionId");
        bool Bound(string side,J m)=>o.I(side+"Frame")==m.I("SandboxFrame") && d.I(side+"Frame")==m.I("SandboxFrame") &&
            d.P(side+"Observation").D()==m.P("SeatObservationSequence").D() &&
            Stamp(d,side+"CapturedAtUtc")==Stamp(m,"CapturedAtUtc") && HasRows(o.P(side),"UnavailableSections") &&
            !o.P(side).List("UnavailableSections").Any();
        // The historical Selections entries are null. They supply no additional state.
        return tool.S("ToolName")==expectedTool && tool.I("Turn")==w.T && tool.I("Round")==w.Round && tool.I("EmpireIndex")==w.Seat &&
            tool.S("ToolCallId")==id && id!="" && tool.S("ReceiptId")!="" && tool.B("Succeeded") &&
            tool.I("VerifiedActions")==1 && tool.I("OrderRows")==1 && tool.P("PendingVerification").ValueKind==JsonValueKind.False &&
            tool.S("ArgumentsJson").Trim()==w.Args.GetRawText() && o.I("Turn")==w.T && o.I("EmpireIndex")==w.Seat &&
            o.S("GameId")==a.S("GameId") && o.S("LoadId")==a.S("LoadId") &&
            o.List("ActionIds").Select(x=>x.Value()).ToArray() is [var link] && link==id && Bound("Input",a) && Bound("Returned",b);
    }
    static bool CursorWords(CursorMove action,string body)
    {
        if(action.Merge)return body==$"SUCCESS: OrderGoToAndMerge confirmed. Army {action.Army} is moving to merge into army {action.Receiver} at tile {action.Tile}.";
        return body==$"SUCCESS: OrderGoToAndRansack confirmed. Found a new Ransack operation at tile {action.Tile}." ||
            body==$"SUCCESS: OrderGoToAndRansack confirmed. Army {action.Army} started ransacking at tile {action.Tile}. Completion and rewards are unconfirmed.";
    }
    void CheckCursorMove(ActionWitness w,J tool)
    {
        var action=CursorChange(w);
        bool valid=action!=null && CursorEcho(w,tool);
        CheckValue("GameEffect",w.T,w.Seat,w.Round,w.Frame,"BoundCursorMovement","bound",valid?"bound":"",
            !valid?"UnboundCursor":action!.Merge?"InTransit":null);
        if(!valid)return;
        if(action!.LocatedByOwnRoster)
            CheckValue("RansackPosition",w.T,w.Seat,w.Round,w.Frame,"TileArmyReference","own-roster","no-handle","OwnRosterAndCurrentOperation");
        bool match=w.Delivery==null && VerifiedBody(tool.P("Delivery"),w.Body) is {} body && CursorWords(action!,body);
        CheckValue("FeedbackFacts",w.T,w.Seat,w.Round,w.Frame,action!.Merge?"MergeRouteOnly":"RansackStartOnTile",
            "observed",match?"observed":"different",w.Delivery);
    }

    static TargetAssessment CursorTarget(ActionWitness w,SimulationWitness a,SimulationWitness b,Check[] proof)
    {
        if(CursorChange(w) is not {} c || !WitnessPair(a,b,w.T,w.Seat,w.Before.P("Meta").I("SandboxFrame"),w.Frame) ||
            proof.Count(k=>k.Stage=="GameEffect" && k.Key=="BoundCursorMovement" && k.Turn==w.T && k.Seat==w.Seat &&
                k.Round==w.Round && k.Frame==w.Frame && k.Status==(c.Merge?"InTransit":"Match"))!=1)
            return Unread("UnboundCursorMovement");
        return ObservedArmyTarget(w,a,b,c);
    }
    // The caller establishes the action separately. These raw clock, visibility,
    // formation and per-member checks apply equally to an army already on site.
    static TargetAssessment ObservedArmyTarget(ActionWitness w,SimulationWitness a,SimulationWitness b,CursorMove c)
    {
        if(ArmyTargetIssue(w,a,b,c) is {} issue)return issue;
        return c.Merge?new("InTransit","MergeRouteReceiverUnchanged"):Observed(true,c.LocatedByOwnRoster?"RansackActorAndTileNoMapHandle":"ArmyAtTileStartedRansacking");
    }
    static TargetAssessment? ArmyTargetIssue(ActionWitness w,SimulationWitness a,SimulationWitness b,CursorMove c)
    {
        bool? Read(SimulationWitness s,J view,J actor,J recipient){
            var m=view.P("Meta");var row=s.Snapshot;
            if(s.Width!=m.I("WorldWidth") || s.Height!=m.I("WorldHeight") || row.I("Tiles")!=(long)s.Width*s.Height ||
                row.I("DetailSchema")!=3 || row.I("Revision")<0 || row.I("Turn")!=w.T || row.I("Frame")!=s.Frame ||
                row.I("One")!=s.Scale || row.S("Game")!=m.S("GameId") || row.S("Load")!=m.S("LoadId") ||
                Stamp(row,"BeganUtc") is not {} begin || Stamp(row,"Utc") is not {} end || begin>end ||
                !(end<=Stamp(m,"CapturedAtUtc")) || row.I("TravelReadback")!=1 || s.Actual.I("TravelReadback")!=1 ||
                row.List("Seats").Where(k=>k.I("Seat")==w.Seat).ToArray() is not [var own] ||
                own.P("Simulation").ValueKind!=JsonValueKind.Object || Digest(own.P("Simulation").GetRawText())!=s.NativeSha256 ||
                Digest(s.Actual.GetRawText())!=s.NativeSha256)return null;
            foreach(string key in new[]{"ExploredMask","VisibleMask"})
                if(own.P(key).ValueKind!=JsonValueKind.String || !own.P(key).TryGetBytesFromBase64(out var mask) ||
                    mask.Length!=((long)s.Width*s.Height+7)/8 || (mask[c.Tile>>3]&(1<<(c.Tile&7)))==0)return null;
            foreach(var unit in c.Merge?new[]{actor,recipient}:new[]{actor}){
                string id=unit.P("ArmyGuid").Value();
                var army=Identified(s.Actual,"Armies",id);var route=Identified(s.Actual,"Travel",id);var outer=Identified(own,"OwnArmies",id);
                if(!HasRows(army,"Units") || !HasRows(route,"Units") || !HasRows(outer,"Members") ||
                    army.S("State")=="" || outer.S("State")=="" || unit.S("State")=="" || MissingTravelEndpoint(route))return null;
                var ids=unit.List("Units").Select(z=>z.P("UnitGuid").Value()).Order().ToArray();
                if(TileOf(army,s)!=unit.I("TileIndex") || outer.I("TileIndex")!=unit.I("TileIndex") ||
                    army.S("State")!=unit.S("State") || outer.S("State")!=unit.S("State") ||
                    !TravelStamp(route,unit,w.Seat,s.Width,s.Height) || !ids.SequenceEqual(army.List("Units").Select(z=>z.Value()).Order()) ||
                    !ids.SequenceEqual(route.List("Units").Select(z=>z.P("Id").Value()).Order()) ||
                    !ids.SequenceEqual(outer.List("Members").Select(z=>z.P("Id").Value()).Order()))return false;
                foreach(var u in unit.List("Units")){
                    string uid=u.P("UnitGuid").Value();
                    if(u.P("MovementRatioExact").D() is not decimal mp || mp<0 || mp>1 ||
                        NativeDecimal(Identified(route,"Units",uid).P("Movement"),s.Scale) is not decimal raw ||
                        NativeDecimal(Identified(outer,"Members",uid).P("MovementRaw"),s.Scale) is not decimal published)return null;
                    if(mp!=raw || mp!=published)return false;
                }
            }
            return true;
        }
        if(!(Stamp(a.Snapshot,"Utc")<Stamp(b.Snapshot,"BeganUtc")))return Unread("CursorClock");
        var first=Read(a,w.Before,c.First,c.Left);var last=Read(b,w.After,c.Last,c.Right);
        if(first==null || last==null)return Unread("MissingCursorState");
        if(first!=true || last!=true)return Observed(false,"CursorArmyAndTile");
        return null;
    }
}
