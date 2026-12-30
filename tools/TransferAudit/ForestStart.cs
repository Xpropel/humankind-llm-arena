using J=System.Text.Json.JsonElement;
using System.Text.Json;
using System.Globalization;
using static Source;

internal sealed partial class Trial
{
    // Only the transition into an active job on a still-forested target. Travel by
    // itself, cancellation, a predicted finish and the beneficiary are out of scope.
    sealed record ForestStep(CursorMove Actor,J Target,J Work,bool Walked);
    static bool ForestStartRule(ActionWitness w)=>
        w.Kind=="cut_forest" && w.Order=="OrderCutForest" && w.Args.S("op")=="cut_forest" &&
        w.Args.P("stop").ValueKind==JsonValueKind.False && w.Parameters.S("stop")=="false" ||
        w.Kind=="goto_and_cut_forest" && w.Order=="OrderGoToAndCutForest" && w.Args.S("op")=="move_cut_forest" &&
        w.Args.I("maxTurns")==1 && w.Parameters.S("maxTurns")=="1";

    static ForestStep? ForestChange(ActionWitness w)
    {
        var p=w.Parameters;var arg=w.Args;var r=w.Primary;
        var l=w.Before.P("Meta");var h=w.After.P("Meta");
        int width=l.I("WorldWidth"),height=l.I("WorldHeight"),count=l.I("NumberOfMajorEmpires");
        int x=arg.I("x"),y=arg.I("y");string id=arg.S("armyId");
        bool walked=w.Kind=="goto_and_cut_forest";
        if(!ForestStartRule(w) || !WholeObject(arg,5) || !WholeObject(p,3) ||
           !PositiveId(id) || p.S("armyGuid")!=id || width<=0 || height<=0 || (long)width*height>int.MaxValue ||
           x<0 || x>=width || y<0 || y>=height || p.S("tileIndex")!=(y*width+x).ToString(CultureInfo.InvariantCulture) ||
           !SuccessfulOrder(r) || !UniqueKeys(r) || r.S("ActionId")=="" || r.S("ActionType")!=w.Kind ||
           r.S("OrderType")!=w.Order || r.I("OutcomeKind")!=1 || r.P("EngagementReceipt").Known() ||
           (walked?r.S("PathResultStatus")!="Success":r.P("PathResultStatus").ValueKind!=JsonValueKind.Null) ||
           w.T<1 || w.Round<1 || w.Phase!=1 || w.Seat<0 || w.Seat>=count || count<2 || !IsReadyFlag(l,"WorldWrap") ||
           l.I("SandboxFrame")<0 || l.I("SandboxFrame")>=w.Frame || h.I("SandboxFrame")!=w.Frame ||
           l.I("SeatObservationSequence")<1 || h.I("SeatObservationSequence")<=l.I("SeatObservationSequence") ||
           !(Stamp(l,"CapturedAtUtc")<Stamp(h,"CapturedAtUtc")) || JoinedNumber(l.P("EmpireGuid"))=="" ||
           l.S("GameId")=="" || l.S("LoadId")=="" || l.S("BridgeVersion")=="" ||
           new[]{"GameId","LoadId","EmpireGuid","WorldWrap","BridgeVersion"}.Any(k=>!SameData(l.P(k),h.P(k))))return null;
        var first=JoinedOne(w.Before.P("Military"),"OwnArmies","ArmyGuid",id);
        var last=JoinedOne(w.After.P("Military"),"OwnArmies","ArmyGuid",id);
        int origin=first.I("TileIndex"),tile=y*width+x;
        if(origin<0 || origin>=width*height || (origin!=tile)!=walked || last.I("TileIndex")!=tile)return null;
        J prior=default,target=default;bool missingFlag=false;
        string[]? members=null;
        foreach(bool after in new[]{false,true}){
            var v=after?w.After:w.Before;var m=v.P("Meta");var map=v.P("Map");var army=after?last:first;
            var own=army.P("OwnCondition");var mil=v.P("Military");int pos=army.I("TileIndex");
            if(!UniqueKeys(m) || m.I("Turn")!=w.T || m.I("EmpireIndex")!=w.Seat || m.I("NumberOfMajorEmpires")!=count ||
               m.I("WorldWidth")!=width || m.I("WorldHeight")!=height || !m.B("IsAlive") || m.P("WorldSeed").Known() ||
               !HasRows(v,"UnavailableSections") || v.List("UnavailableSections").Any() || !map.B("HexTilesIncluded") ||
               !HasRows(mil,"VisibleForeignArmies") || !UniquePositive(mil.List("OwnArmies").Select(u=>JoinedNumber(u.P("ArmyGuid")))) ||
               !UniquePositive(mil.List("OwnArmies").SelectMany(u=>u.List("Units")).Select(u=>JoinedNumber(u.P("UnitGuid")))) ||
               !UniqueKeys(army) || !KnownPosition(ArmyMark(army),width,height,w.Seat) || !own.B("OwnRosterVerified") ||
               army.S("State")!=(after?"CuttingForest":"Idle") ||
               new[]{"IsLocked","IsRetreating","IsAutoExplore"}.Any(k=>!FieldFalse(army,k)) ||
               new[]{"IsLockedByBattle","HasGoToAction","CanFurtherGoToAction"}.Any(k=>!FieldFalse(own,k)) ||
               army.P("GoToDestinationTileIndex").ValueKind!=JsonValueKind.Null ||
               army.P("GoToDestinationTurn").ValueKind!=JsonValueKind.Null ||
               !after && own.P("CutForest").ValueKind!=JsonValueKind.Null)return null;
            var ids=army.List("Units").Select(u=>JoinedNumber(u.P("UnitGuid"))).Order().ToArray();
            if(ids.Length<1 || ids.Length!=army.I("UnitsTotalCount") || ids.Contains(id) ||
               members!=null && !members.SequenceEqual(ids) ||
               army.List("Units").Any(u=>u.P("MovementRatioExact").D() is not (>=0 and <=1)))return null;
            members=ids;
            foreach(int n in walked?new[]{origin,tile}:new[]{tile}){
                if(map.List("ExploredHexTiles").Where(k=>k.I("TileIndex")==n || k.I("Column")==n%width && k.I("Row")==n/width).Take(2).ToArray() is not [var cell] ||
                   !UniqueKeys(cell) || cell.I("TileIndex")!=n || cell.S("VisibilityState")!="LiveVisible" || cell.I("Column")!=n%width || cell.I("Row")!=n/width ||
                   mil.List("VisibleForeignArmies").Any(z=>z.I("TileIndex")==n || z.I("Column")==n%width && z.I("Row")==n/width) ||
                   mil.List("OwnArmies").Count(z=>z.I("TileIndex")==n || z.I("Column")==n%width && z.I("Row")==n/width)!=(n==pos?1:0))return null;
                if(n==tile){
                    if(cell.I("TerritoryIndex")<0 || cell.S("TerrainType") is not ("TerrainType_Forest" or "TerrainType_WoodLand"))return null;
                    if(after)target=cell;else prior=cell;
                }
                var flag=cell.P("VisibleArmyGuid");
                if(n==pos && JoinedNumber(flag)==id)continue;
                if(flag.ValueKind!=JsonValueKind.Number || flag.GetRawText()!="0")return null;
                if(n==pos){
                    if(!walked || !after)return null;
                    missingFlag=true;
                }
            }
            if(map.List("ExploredHexTiles").Count(k=>k.P("VisibleArmyGuid").Value()==id)!=(missingFlag?0:1))return null;
        }
        bool spent=false;
        foreach(var old in first.List("Units")){
            var now=JoinedOne(last,"Units","UnitGuid",JoinedNumber(old.P("UnitGuid")));
            var before=old.P("MovementRatioExact").D();var after=now.P("MovementRatioExact").D();
            if(before<=0 || after>before)return null;
            spent|=after<before;
        }
        if(spent!=walked)return null;
        var work=last.At("OwnCondition.CutForest");
        int scale=w.Before.P("Economy").I("FixedPointScale");
        bool Fixed(string key)=>work.P(key).D() is {} size && size>int.MinValue/(decimal)scale &&
            size<int.MaxValue/(decimal)scale && size*scale==decimal.Truncate(size*scale);
        if(scale<1 || w.After.P("Economy").I("FixedPointScale")!=scale ||
           !new[]{"Stock","GaugeSize","ProductionGain","SiegePointNet","PollutionGain"}.All(Fixed) ||
           prior.S("TerrainType")!=target.S("TerrainType") || prior.I("TerritoryIndex")!=target.I("TerritoryIndex") ||
           work.P("Stock").D()!=0 || work.P("GaugeSize").D() is not >0 ||
           work.I("RemainingTurns") is <=0 or int.MaxValue || work.P("ProductionGain").D() is not >=0 ||
           work.P("PollutionGain").D() is not >=0 || work.P("SiegePointNet").D()==null)return null;
        return new(new(id,"",tile,false,first,last,default,default){LocatedByOwnRoster=missingFlag},target,work,walked);
    }

    static string ForestText(ForestStep s)=>
        $"Army `{s.Actor.Army}` started cutting forest at tile `{s.Actor.Tile}`. Completion is not yet observed.";

    static string ForestDetails(ActionWitness w,ForestStep step)
    {
        string Value(string key)=>step.Work.P(key).D()!.Value.ToString("G29",CultureInfo.InvariantCulture);
        string marker=step.Actor.LocatedByOwnRoster?$"Own roster at tile {step.Actor.Tile}. Map flag absent. ":"";
        return $"\nF{w.Frame} | {marker}Forest work 0/{Value("GaugeSize")}, estimated turns left {step.Work.I("RemainingTurns")}. "+
            $"Listed production gain {Value("ProductionGain")} is a forecast. No city credit verified. "+
            $"Recheck view_panel(tab=\"military\",targetId=\"{step.Actor.Army}\") before reissuing.";
    }

    static bool ForestDelivery(ActionWitness w,J tool,ForestStep step)
    {
        string first=ForestText(step),text=w.Primary.S("VerificationMessage");
        return w.Delivery==null && (text==first || text==first+ForestDetails(w,step)) &&
            w.Body=="SUCCESS: "+text && VerifiedBody(tool.P("Delivery"),w.Body)==w.Body;
    }

    static bool ForestLink(ActionWitness w,J tool)=>UniqueKeys(tool) && tool.I("ProviderCallSequence")>0 &&
        tool.S("ErrorCode")=="" && BoundArmyObservation(w,tool,"army_upkeep");

    void CheckForestStart(ActionWitness w,J tool)
    {
        var step=ForestChange(w);
        bool bound=step!=null && ForestLink(w,tool);
        CheckValue("GameEffect",w.T,w.Seat,w.Round,w.Frame,"StartCuttingForest","bound",bound?"bound":"",
            bound?null:"UnboundForestStart");
        if(!bound)return;
        CheckValue("FeedbackFacts",w.T,w.Seat,w.Round,w.Frame,"ForestStartCompletionUnconfirmed",
            "observed",ForestDelivery(w,tool,step!)?"observed":"different",w.Delivery);
    }
}
