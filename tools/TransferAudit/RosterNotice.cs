using System.Globalization;
using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    // The old position need not still be visible. This proof does not read it
    // from the final map, reconstruct the series or award clocked arrival credit.
    static string? RosterOnlyNotice(ActionWitness w,J tool,TargetAssessment? target,Check[] facts)
    {
        var delivery=tool.P("Delivery");var ticket=w.Primary;
        if(target is not ({State:"Unavailable",Evidence:"NoScopedSimulationPair"} or {State:"Match",Evidence:"ArmyArrival"}) ||
           target.Pre is not {Length:64} || target.Post is not {Length:64} || target.Pre.Same(target.Post) ||
           !target.Pre.All(char.IsAsciiHexDigit) || !target.Post.All(char.IsAsciiHexDigit) || w.T<1 || w.Round<1 || w.Phase!=1 || w.Seat<0 ||
           w.Kind!="move_army" || w.Order!="OrderGoTo" || w.Delivery!=null || !SuccessfulOrder(ticket) ||
           !UniqueKeys(ticket) || ticket.S("ActionType")!=w.Kind || ticket.S("OrderType")!=w.Order ||
           ticket.I("OutcomeKind")!=1 || ticket.S("PathResultStatus")!="Success" ||
           !WholeObject(w.Args,4) || !WholeObject(w.Parameters,3) || w.Args.I("maxTurns")!=1 ||
           !UniqueKeys(tool) || !BoundArmyObservation(w,tool,"move_army") || !QueueReceiptKey(tool.S("ReceiptId")) ||
           tool.I("ProviderCallSequence")<1 || !FieldFalse(tool,"IsEndTurnGate") || tool.S("ErrorCode")!="" ||
           delivery.I("MovePairVersion")!=1 || new[]{"March","SeaForecast","OrderText","MovementAlert"}.Any(k=>delivery.P(k).Known()) ||
           VerifiedBody(delivery,w.Body)!=w.Body || w.Body!="SUCCESS: "+ticket.S("VerificationMessage") ||
           tool.S("StateDiffSummary")!=FirstAlertLine(w.Body) || w.Body.IndexOfAny(['\r','\n'])>=0 ||
           ArrivalCaution(w) is not {} gap)return null;
        // MatchTelemetryRecorder records lowercase hex. Compare both full
        // view byte digests again, independent of their textual casing.
        if(!target.Pre.Same(Digest(w.Before.GetRawText())) || !target.Post.Same(Digest(w.After.GetRawText())))return null;
        bool Matched(string stage,string key,int frame)=>facts.Where(q=>q.Stage==stage && q.Key==key &&
            q.Turn==w.T && q.Seat==w.Seat && q.Round==w.Round && q.Frame==frame).Take(2).ToArray() is [{Status:"Match"}];
        if(!Matched("ExecutionPair","move_army",w.Frame) || !Matched("ActionFrames","move_army",w.Frame) ||
           !Matched("OrderReceipt","move_army",-1) || !Matched("OrderReceipt","move_army.Execution",w.Frame) ||
           new[]{"Intent","Position"}.Any(k=>!Matched("GameEffect","move_army."+k,w.Frame)) ||
           new[]{"Army","Position","ExploredDelta"}.Any(k=>!Matched("FeedbackFacts","move_army."+k,w.Frame)) ||
           facts.Any(c=>c.Stage=="MarchToPlayer" || c.Key is "move_army.PositionReadings" or "move_army.OwnOrderPair" ||
              c.Stage is "GameEffect" or "FeedbackFacts" && c.Status!="Match"))return null;
        string id=w.Args.S("armyId");int tile=w.After.P("Meta").I("WorldWidth")*w.Args.I("y")+w.Args.I("x");
        var prior=w.Before.P("Military");var first=JoinedOne(prior,"OwnArmies","ArmyGuid",id);
        var last=JoinedOne(w.After.P("Military"),"OwnArmies","ArmyGuid",id);
        int from=first.I("TileIndex");var map=w.Before.P("Map");
        if(!HasRows(prior,"VisibleForeignArmies") || !HasRows(prior,"OwnSquadrons") ||
           prior.List("OwnArmies").Count(a=>a.I("TileIndex")==from || a.I("TileIndex")==tile)!=1 ||
           prior.List("VisibleForeignArmies").Any(a=>!a.Known() || a.I("TileIndex")==from || a.I("TileIndex")==tile ||
              a.P("ArmyGuid").Value()==id) || !map.B("HexTilesIncluded") || map.List("ExploredHexTiles").Any(x=>!x.Known()) ||
           map.List("ExploredHexTiles").Count(h=>h.S("VisibilityState")=="LiveVisible" && h.P("VisibleArmyGuid").Value()==id)!=1 ||
           map.List("ExploredHexTiles").Where(h=>h.I("TileIndex")==from).Take(2).ToArray() is not [var start] ||
           start.S("VisibilityState")!="LiveVisible" || start.I("Column")!=first.I("Column") || start.I("Row")!=first.I("Row") ||
           JoinedNumber(start.P("VisibleArmyGuid"))!=id ||
           w.After.P("Map").List("ExploredHexTiles").Where(h=>h.I("TileIndex")==tile).Take(2).ToArray() is not [var end] ||
           map.List("ExploredHexTiles").Where(h=>h.I("TileIndex")==tile).Take(2).ToArray() is not [var dest] ||
           dest.S("VisibilityState")!="LiveVisible" || dest.I("Column")!=last.I("Column") || dest.I("Row")!=last.I("Row") ||
           dest.I("VisibleArmyGuid")!=0 || last.I("TerritoryIndex")<0 || end.I("TerritoryIndex")!=last.I("TerritoryIndex") ||
           dest.I("TerritoryIndex")!=last.I("TerritoryIndex"))return null;
        bool Ready(J army,out float ratio){
            ratio=0;
            return army.S("State")=="Idle" && FieldFalse(army,"IsLocked") && FieldFalse(army,"IsRetreating") &&
                FieldFalse(army.P("OwnCondition"),"HasGoToAction") && FieldFalse(army.P("OwnCondition"),"CanFurtherGoToAction") &&
                army.P("GoToDestinationTurn").ValueKind==JsonValueKind.Null &&
                army.P("GoToDestinationTileIndex").ValueKind==JsonValueKind.Null &&
                army.List("Units").ToArray() is [var u] && u.P("MovementRatioExact").D() is decimal exact && exact is >=0 and <=1 &&
                u.P("MovementRatio").ValueKind==JsonValueKind.Number && u.P("MovementRatio").TryGetSingle(out ratio) && ratio==(float)exact;
        }
        if(!Ready(first,out var old) || !Ready(last,out var now) || old<=now ||
           first.P("MovementSpeed").ValueKind!=JsonValueKind.Number || !first.P("MovementSpeed").TryGetSingle(out var speed) ||
           !float.IsFinite(speed) || speed<=0 || last.P("MovementSpeed").D()!=first.P("MovementSpeed").D() ||
           (now>0 && now*speed<.05f))return null;
        var uid=first.List("Units").Single().P("UnitGuid").Value();
        bool Other(J a)=>!HasRows(a,"Units") || a.List("Units").Any(z=>!z.Known() || z.P("UnitGuid").Value()==uid);
        if(prior.List("OwnArmies").Any(a=>a.P("ArmyGuid").Value()!=id && Other(a)) ||
           prior.List("OwnSquadrons").Any(Other))return null;

        // Re-render the public movement amounts. The existing effects rule
        // checks exploration. A pin count is parsed only for line separation.
        int seen=w.Before.P("Map").I("ExploredTileCount"),latest=w.After.P("Map").I("ExploredTileCount");
        if(seen<0 || latest<0)return null;
        float percent=now*100f;
        string share=percent.ToString("F0",CultureInfo.InvariantCulture);
        if(now>0 && now<1 && share is "0" or "100")share=percent.ToString("G6",CultureInfo.InvariantCulture);
        string expected=FormattableString.Invariant($"SUCCESS: Army `{id}` now at `({last.I("Column")},{last.I("Row")})` in Terr#{last.I("TerritoryIndex")} (MP=`{now*speed:0.0}/{speed:0.0}` (`{share}%`) [Observed MP {old*speed:0.###} -> {now*speed:0.###}. ")+
            "Base terrain costs alone may differ from the actual path. Check map_route before movement.], MultiTurnGoTo=`None`, "+
            FormattableString.Invariant($"NewlyRevealedHexes=`+{Math.Max(0,latest-seen)}`, LiveCuriosityPins=`");
        if(!w.Body.StartsWith(expected,StringComparison.Ordinal))return null;
        int at=w.Body.IndexOf("`).",expected.Length,StringComparison.Ordinal);
        if(at<0 || !int.TryParse(w.Body.AsSpan(expected.Length,at-expected.Length),NumberStyles.None,CultureInfo.InvariantCulture,out int pins) ||
           pins.ToString(CultureInfo.InvariantCulture)!=w.Body[expected.Length..at])return null;
        string suffix=w.Body[(at+3)..];
        return suffix==""?"RosterOnlyCautionAbsent":suffix==" "+gap?"RosterOnlyCautionDelivered":null;
    }
}
