using System.Globalization;
using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    // The optional selector is advice on a refused move. It is not a route result.
    // Keep the original terminal sentence for legacy, fog and retreat receipts.
    static bool HasPlainMoveGuide(string body)=>body.Contains("Optional read-only map_route",StringComparison.OrdinalIgnoreCase) ||
        body.Contains("It cannot authorize a move.",StringComparison.OrdinalIgnoreCase);

    readonly HashSet<J> exactDeniedGuides=[];
    readonly List<(int Turn,int Seat,int Round,int Frame,int Source,int Receiver)> pendingDeniedGuides=[];

    void RecordDeniedGuide(J tool,J source,J receiver,J[] stream,J next,J[] issued,string body,J sent=default)
    {
        if(issued.Length==0 || tool.S("ErrorCode")!="PlayerPathUnavailable" || !HasPlainMoveGuide(body) ||
           source.I("SubPhaseIndex")!=1 || receiver.I("SubPhaseIndex")!=1 ||
           ArmyAdviceReceiver(source,receiver,stream,next,issued,tool,body)!=receiver.I("CallSequence") ||
           receiver.I("CallSequence")<=source.I("CallSequence"))return;

        // Bind the final slot to the sender, even if both the ledger and echo were reordered.
        // Only that slot can owe an advisory. A bare reply must not bypass it by losing the whole suffix.
        if(source.S("RequestedModel")==RelayModel && !body.Contains(DeniedMapIntro,StringComparison.Ordinal) &&
           !body.Contains(DeniedMapStop,StringComparison.Ordinal) &&
           (source.P("BudgetCheck").B("Enforced") || tool.At("Delivery.MovePairVersion").Known())){
            var hashes=source.List("ReturnedToolDigests").Select(x=>x.Value());
            if(!hashes.SequenceEqual(issued.Select(x=>ToolDigest(x.S("ToolCallId"),x.S("ToolName"),x.S("ArgumentsJson"))),
                StringComparer.OrdinalIgnoreCase))return;
            if(issued[^1].Equals(tool) && (!source.P("BudgetCheck").B("Enforced") ||
                DeniedClockBody(source,sent,"")!=""))return;
        }
        exactDeniedGuides.Add(tool);
    }

    // Called only after the host action, native ticket, pair of views and army
    // coordinates are bound by CheckDeclinedMove. Recheck the actual input map.
    static bool PlainMoveGuideText(J tool,J order,J primary,J before,J after,string body)
    {
        var a=before.P("Meta");var b=after.P("Meta");var obs=tool.P("Observation");var d=tool.P("Delivery");
        var arg=Parse(tool.S("ArgumentsJson"));var p=order.P("Parameters");
        int seat=tool.I("EmpireIndex"),turn=tool.I("Turn"),width=a.I("WorldWidth"),height=a.I("WorldHeight");
        int x=arg.I("x"),y=arg.I("y"),turns=arg.I("maxTurns");
        string id=arg.S("armyId");
        bool Snapshot(J v,string side){
            var m=v.P("Meta");
            return m.I("EmpireIndex")==seat && m.I("Turn")==turn && m.B("IsAlive") &&
                !m.P("WorldSeed").Known() && m.I("WorldWidth")==width && m.I("WorldHeight")==height &&
                m.S("GameId")==obs.S("GameId") && m.S("LoadId")==obs.S("LoadId") &&
                m.I("SandboxFrame")==obs.I(side+"Frame") && m.I("SandboxFrame")>=0 &&
                HasRows(v,"UnavailableSections") && !v.List("UnavailableSections").Any() &&
                HasRows(obs.P(side),"UnavailableSections") && !obs.P(side).List("UnavailableSections").Any();
        }
        if(!MoveEvidence(order,primary) || Dispatched(order) || !AttemptIds(order,tool,1,0,1) ||
           tool.S("ToolName")!="move_army" || tool.S("ToolCallId")!=order.S("ActionId") ||
           tool.S("ErrorCode")!="PlayerPathUnavailable" || tool.P("Succeeded").ValueKind!=JsonValueKind.False ||
           tool.I("VerifiedActions")!=0 || tool.P("PendingVerification").ValueKind!=JsonValueKind.False ||
           tool.P("IsEndTurnGate").ValueKind!=JsonValueKind.False || primary.P("SubmittedTargetTile").Known() ||
           order.P("SubmittedTargetTile").Known() || d.P("MovementAlert").Known() || d.P("OrderText").Known() ||
           d.P("PanelAlert").Known() || d.P("ReadAlert").Known() || VerifiedBody(d,body)!=body ||
           obs.I("Turn")!=turn || obs.I("EmpireIndex")!=seat || string.IsNullOrWhiteSpace(obs.S("GameId")) ||
           string.IsNullOrWhiteSpace(obs.S("LoadId")) || obs.List("ActionIds").ToArray() is not [var action] ||
           action.ValueKind!=JsonValueKind.String || action.Value()!=order.S("ActionId") ||
           !DraftCancellationClock(tool,before,after) || !Snapshot(before,"Input") || !Snapshot(after,"Returned") ||
           a.S("BridgeVersion")!=b.S("BridgeVersion") || !Version.TryParse(a.S("BridgeVersion"),out var version) ||
           version<new Version(0,6,20) || !PositiveId(a.P("EmpireGuid").Value()) || a.P("EmpireGuid").Value()!=b.P("EmpireGuid").Value() ||
           seat>=a.I("NumberOfMajorEmpires") || a.I("NumberOfMajorEmpires")!=b.I("NumberOfMajorEmpires") ||
           width<=0 || height<=0 || (long)width*height>1_000_000 || !WholeObject(arg,4) || !WholeObject(p,3) ||
           !PositiveId(id) || p.S("armyGuid")!=id || turns<=0 || p.S("maxTurns")!=turns.ToString(CultureInfo.InvariantCulture) ||
           x<0 || x>=width || y<0 || y>=height || p.S("tileIndex")!=(y*width+x).ToString(CultureInfo.InvariantCulture))return false;

        var military=before.P("Military");var map=before.P("Map");int tile=y*width+x;
        var own=military.List("OwnArmies").ToArray();var foreign=military.List("VisibleForeignArmies").ToArray();
        var cells=map.List("ExploredHexTiles").ToArray();
        if(!map.B("HexTilesIncluded") || !HasRows(military,"VisibleForeignArmies") ||
           own.Concat(foreign).Concat(cells).Any(q=>q.ValueKind!=JsonValueKind.Object) ||
           own.Where(q=>q.P("ArmyGuid").Value()==id).ToArray() is not [var actor] ||
           !KnownPosition(ArmyMark(actor),width,height,seat) || actor.S("State")!="Idle" ||
           new[]{"IsLocked","IsAutoExplore","IsRetreating"}.Any(k=>actor.P(k).ValueKind!=JsonValueKind.False) ||
           actor.At("OwnCondition.IsLockedByBattle").ValueKind!=JsonValueKind.False ||
           actor.At("OwnCondition.OwnRosterVerified").ValueKind!=JsonValueKind.True ||
           new[]{"UpgradeFailureFlags","HealFailureFlags"}.Any(k=>actor.S(k).Contains("ArmyLockedByBattle",StringComparison.Ordinal)) ||
           new[]{"ViewerBattleSlot","GoToDestinationTileIndex"}.Any(k=>actor.P(k).Known() && actor.P(k).D() is not <0))return false;
        var members=actor.List("Units").Select(q=>q.P("UnitGuid")).ToArray();
        int from=actor.I("TileIndex");
        if(from==tile || members.Length==0 || members.Length!=actor.I("UnitsTotalCount") ||
           members.Any(g=>g.ValueKind!=JsonValueKind.Number || !PositiveId(g.GetRawText())) ||
           members.Select(g=>g.Value()).Distinct().Count()!=members.Length ||
           own.Concat(foreign).Count(z=>z.P("ArmyGuid").Value()==id || z.I("TileIndex")==from)!=1 ||
           own.Any(z=>z.I("TileIndex")==tile) ||
           cells.Where(z=>z.I("TileIndex")==from).ToArray() is not [var origin] ||
           origin.S("VisibilityState")!="LiveVisible" || origin.I("Column")!=from%width || origin.I("Row")!=from/width ||
           origin.P("VisibleArmyGuid").ValueKind!=JsonValueKind.Number || origin.P("VisibleArmyGuid").Value()!=id ||
           cells.Count(z=>z.S("VisibilityState")=="LiveVisible" && z.P("VisibleArmyGuid").Value()==id)!=1 ||
           cells.Where(z=>z.I("TileIndex")==tile).ToArray() is not [var dest] ||
           dest.I("Column")!=x || dest.I("Row")!=y || dest.S("VisibilityState")!="LiveVisible" ||
           dest.P("VisibleArmyGuid").D()!=0)return false;

        // The body is always rebuilt. No substring of the reported observations is trusted.
        string lead=$"ERROR [PlayerPathUnavailable] {MissingRoute} You selected maxTurns={turns}."+
            $" Own army {id} at ({from%width},{from/width}) on input F{a.I("SandboxFrame")}."+
            $" Both origin and destination ({x},{y}) are LiveVisible; path result was withheld (exact cause unconfirmed).";
        string end=$" Check range:{id}:{turns} for visible waypoints. The missing path status does not establish a blocker or travel time. "+
            "Only you can choose a new destination or search horizon. No automatic retry."+
            FormattableString.Invariant(
            $" Optional read-only map_route(armyId=\"{id}\",x={x},y={y},maxTurns={turns}) searches only current live sight. It cannot authorize a move.");
        if(ReviewedMapDenial(before,actor,tile,arg,p,body))
            return DeniedMapText(tool,order,primary,before,after,actor,origin,dest,lead,end,body);
        return body==lead+end && (!d.P("MovePairVersion").Known() ||
            PlainDenialEvidence(tool,order,primary,before,after,actor,origin,dest));
    }

    bool DeferDeniedGuide(J tool,J order,J primary,J before,J after,string body)
    {
        if(!exactDeniedGuides.Remove(tool) || !transitEchoes.TryGetValue(tool,out var echo) ||
           !echo.Immediate || echo.Issued!=tool.I("ProviderCallSequence") || echo.Received<=echo.Issued ||
           echo.Round!=tool.I("Round")+1 || echo.ActionSha!=Digest(tool.S("ToolCallId")) ||
           echo.ReceiptSha!=Digest(tool.S("ReceiptId")) || !PlainMoveGuideText(tool,order,primary,before,after,body))return false;
        pendingDeniedGuides.Add((tool.I("Turn"),tool.I("EmpireIndex"),tool.I("Round"),
            tool.P("Delivery").I("InputFrame"),echo.Issued,echo.Received));
        return true;
    }

    void CompleteDeniedGuides()
    {
        foreach(var q in pendingDeniedGuides){
            bool ok=transitProviders.Contains(q.Source) && transitProviders.Contains(q.Receiver);
            void Note(string key)=>CheckValue("MoveDeniedFeedback",q.Turn,q.Seat,q.Round,q.Frame,key,"1",ok?"1":"0",
                ok?null:"Unbound");
            Note("NoPost");if(ok){Note("Input");Note("Live");}
        }
        CompleteDeniedMaps();
        exactDeniedGuides.Clear();pendingDeniedGuides.Clear();
    }
}
