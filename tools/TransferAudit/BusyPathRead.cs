using System.Globalization;
using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    // The bridge could not finish or bind a player read. This does not establish
    // whether pathfinding ran, why it was busy or whether the destination is reachable.
    const string BusyPathMessage="Player path request AiSnapshotBusy (transient AI snapshot lock contention). Retry shortly. No order sent.";
    readonly HashSet<J> busyPathStops=[];

    bool BusyPathNotSent(J row)=>busyPathStops.Contains(row) && attemptLinks.TryGetValue(row,out var links) &&
        links is [{Slot:0,Count:1,State:"ExactToolBody"}];

    // The only added classification is a pre-order read failure. Do not award a
    // movement, a delivered map fact, an action receipt or a positive route.
    void FinishBusyPath(J tool,J row,bool ok)
    {
        if(ok)ok=busyPathStops.Add(row);
        CheckValue("MoveDenied",row.I("Turn"),row.I("EmpireIndex"),row.I("Round"),
            tool.P("Delivery").I("InputFrame"),"NoPost","1",ok?"1":"0");
    }

    static bool UnpostedReadTicket(J item,string message)=>
        UniqueKeys(item) && item.S("ActionType")=="move_army" && item.S("Message")==message &&
        item.S("OrderResponse")=="PlayerPathUnavailable" && item.P("OrderType").ValueKind==JsonValueKind.String &&
        item.S("OrderType")=="" && FieldFalse(item,"Succeeded") && FieldFalse(item,"IsTimeout") &&
        new[]{"PathResultStatus","PostOrderResponse","PostOrderResponseValue","ValidationFrame",
            "ValidationStatus","ValidationReadings","EngineFailureFlags","FailureCode","VerificationMessage"}
            .All(k=>item.P(k).ValueKind==JsonValueKind.Null) &&
        !item.EnumerateObject().Any(k=>k.Value.Known() && (k.Name.StartsWith("Observed",StringComparison.Ordinal) ||
            k.Name.StartsWith("Submitted",StringComparison.Ordinal) || k.Name=="EngagementReceipt"));

    // The input may predate the provider response. The pre-action archive write
    // follows that response and bounds the new read, not the original capture.
    bool BusyPathClock(J tool,J row,J first,J last,TransitEcho echo)
    {
        if(calls.Where(x=>x.I("CallSequence")==echo.Issued).Take(2).ToArray() is not [var sender] ||
           calls.Where(x=>x.I("CallSequence")==echo.Received).Take(2).ToArray() is not [var receiver] ||
           Stamp(sender,"TimestampUtc") is not {} issued || Stamp(receiver,"TimestampUtc") is not {} received ||
           Stamp(first,"TimestampUtc") is not {} pre || Stamp(last,"TimestampUtc") is not {} post ||
           Stamp(row,"TimestampUtc") is not {} logged || Stamp(tool,"TimestampUtc") is not {} completed ||
           Stamp(tool.P("Delivery"),"InputCapturedAtUtc") is not {} a ||
           Stamp(tool.P("Delivery"),"ReturnedCapturedAtUtc") is not {} b ||
           receiver.P("TotalElapsedMs").D() is not decimal ms || ms<=0)return false;
        return issued<pre && a<pre && pre<b && b<post && post<=logged && logged<=completed &&
            (received-completed).Ticks/10000m-0.005m>=ms;
    }

    static bool BoundReadBody(J row,J tool,J before,J after,string body,bool detected)
    {
        var d=tool.P("Delivery");var obs=tool.P("Observation");var p=row.P("Parameters");
        var a=before.P("Meta");var b=after.P("Meta");
        string id=p.S("armyGuid"),key=row.S("ActionId");
        int seat=row.I("EmpireIndex"),turn=row.I("Turn"),width=a.I("WorldWidth"),height=a.I("WorldHeight");
        if(!WholeObject(p,3) || !PositiveId(id) || id!=tool.S("TargetKey") ||
           tool.S("ArgumentsJson") is not {Length:>0 and <=8192} args || args.Contains('\\') ||
           width<1 || height<1 || (long)width*height>1_000_000 || seat is <0 or >3 ||
           d.I("MovePairVersion")!=1 || VerifiedBody(d,body)!=body ||
           new[]{"OrderText","ReadAlert","PanelAlert","MovementAlert","MapPage","ArmyPanel","ClosedBattle",
               "March","SeaForecast","Route","Range"}.Any(k=>d.P(k).Known()) ||
           !DraftCancellationClock(tool,before,after) ||
           a.S("GameId")=="" || a.S("LoadId")=="" || a.P("EmpireGuid").ValueKind!=JsonValueKind.Number ||
           !PositiveId(a.P("EmpireGuid").GetRawText()) || !IsReadyFlag(a,"WorldWrap") ||
           new[]{"EmpireGuid","WorldWidth","WorldHeight","WorldWrap"}.Any(k=>!SameData(a.P(k),b.P(k))) ||
           a.P("ObservationSequence").ValueKind!=JsonValueKind.Number ||
           b.P("ObservationSequence").ValueKind!=JsonValueKind.Number ||
           !a.P("ObservationSequence").TryGetInt64(out long o1) || o1<1 ||
           !b.P("ObservationSequence").TryGetInt64(out long o2) || o2<=o1 ||
           obs.I("EmpireIndex")!=seat || obs.I("Turn")!=turn || obs.List("ActionIds").ToArray() is not [var action] ||
           action.ValueKind!=JsonValueKind.String || action.Value()!=key)return false;
        J selection;
        try{selection=Parse(args);}catch(JsonException){return false;}
        int x=selection.I("x"),y=selection.I("y"),turns=selection.I("maxTurns");
        if(!WholeObject(selection,4) || selection.S("armyId")!=id || x<0 || x>=width || y<0 || y>=height ||
           turns<=0 || p.S("maxTurns")!=turns.ToString(CultureInfo.InvariantCulture) ||
           p.S("tileIndex")!=(y*width+x).ToString(CultureInfo.InvariantCulture))return false;

        // Both observation records and the signed clocks must agree. A later map
        // cannot establish which visibility label appeared on the original input.
        bool Endpoint(J v,string side,out J army)
        {
            army=default;
            var m=v.P("Meta");var forces=v.P("Military");var page=obs.P(side);
            var own=forces.List("OwnArmies").ToArray();
            if(m.S("GameId")!=obs.S("GameId") || m.S("LoadId")!=obs.S("LoadId") ||
               m.I("Turn")!=turn || m.I("EmpireIndex")!=seat || m.S("BridgeVersion")!="0.6.20" ||
               m.I("NumberOfMajorEmpires")!=4 || !m.B("IsAlive") || !FieldFalse(m,"IsReady") ||
               m.P("WorldSeed").Known() || !HasRows(v,"UnavailableSections") || v.List("UnavailableSections").Any() ||
               !HasRows(page,"UnavailableSections") || page.List("UnavailableSections").Any() ||
               m.I("SandboxFrame")!=obs.I(side+"Frame") || Stamp(m,"CapturedAtUtc") is not {} clock ||
               Stamp(d,side+"CapturedAtUtc")!=clock || forces.I("OwnArmyCount")!=own.Length ||
               forces.I("OwnArmiesTotalCount")!=own.Length || own.Any(z=>z.ValueKind!=JsonValueKind.Object) ||
               own.Where(z=>z.P("ArmyGuid").Value()==id).Take(2).ToArray() is not [var actor] ||
               actor.P("ArmyGuid").ValueKind!=JsonValueKind.Number || !KnownPosition(ArmyMark(actor),width,height,seat) ||
               actor.I("TileIndex")==y*width+x || !actor.P("OwnCondition").B("OwnRosterVerified") ||
               !HasRows(forces,"VisibleForeignArmies") ||
               forces.List("VisibleForeignArmies").Any(z=>z.P("ArmyGuid").Value()==id))return false;
            var members=actor.List("Units").Select(u=>u.P("UnitGuid")).ToArray();
            if(members.Length==0 || actor.I("UnitsTotalCount")!=members.Length ||
               members.Any(k=>k.ValueKind!=JsonValueKind.Number || !PositiveId(k.GetRawText())) ||
               members.Select(k=>k.GetRawText()).Distinct().Count()!=members.Length ||
               !DeniedSelection(obs,side,key,actor,actor))return false;
            army=actor;
            return true;
        }
        if(!Endpoint(before,"Input",out var first) || !Endpoint(after,"Returned",out var last) ||
           first.GetRawText()!=last.GetRawText())return false;
        if(detected)return DetectedMoveText(before,first,x,y,turns,body);
        return body=="ERROR [PlayerPathUnavailable] "+BusyPathMessage+
            FormattableString.Invariant($" You selected maxTurns={turns}. No path verdict confirmed. Refresh view_panel(tab=\"military\"). If still listed, check range:{id}:{turns} for visible candidates only. No automatic retry.");
    }

    // NativeReceipt has already selected and compared a single execution copy.
    // Recheck the exact message and null evidence on both projections: the general
    // alignment deliberately tolerates omissions in older records.
    bool ReviewBusyPath(J tool,J row,J primary,string body,string? delivery,
        Func<string,int,int,int,string,bool,J> decode)
    {
        if(row.S("OrderResponse")!="PlayerPathUnavailable" ||
           row.S("Message")!=BusyPathMessage && primary.S("Message")!=BusyPathMessage)return false;
        J View(J z)=>decode(z.S("RelativePath"),row.I("Turn"),row.I("EmpireIndex"),z.I("SandboxFrame"),z.S("Sha256"),false);
        if(!StageUnpostedRead(tool,row,primary,body,delivery,View,detected:false))FinishBusyPath(tool,row,false);
        return true;
    }

    // Share the anti-splice checks, never the message, visibility result or scoring lane.
    bool StageUnpostedRead(J tool,J row,J primary,string body,string? delivery,Func<J,J> view,bool detected)
    {
            string message=detected?MissingRoute:BusyPathMessage;
            string key=row.S("ReceiptId"),action=row.S("ActionId");
            int t=row.I("Turn"),seat=row.I("EmpireIndex");
            if(delivery!=null || !AttemptIds(row,tool,1,0,1) || !QueueReceiptKey(key) ||
               row.S("PhaseKind")!="Interactive" || row.I("SubPhase")!=row.I("Round") ||
               row.S("Outcome")!="Rejected" || Dispatched(row) || !UnpostedReadTicket(row,message) ||
               tool.S("ToolName")!="move_army" || tool.S("ToolCallId")!=action ||
               tool.S("ErrorCode")!="PlayerPathUnavailable" || !FieldFalse(tool,"Succeeded") ||
               tool.I("VerifiedActions")!=0 || !FieldFalse(tool,"PendingVerification") || !FieldFalse(tool,"IsEndTurnGate") ||
               !UnpostedReadTicket(primary,message) || primary.I("OutcomeKind")!=0 ||
               !attemptLinks.TryGetValue(row,out var links) || links is not [{Slot:0,Count:1,State:"ExactToolBody"} link] ||
               link.Call!=tool.I("ProviderCallSequence") || link.Digest!=Digest(key) ||
               !evidenceBySeat.TryGetValue((t,seat),out var reports) || reports[key].Take(2).ToArray() is not [var hit] ||
               !AlignExecution(row,hit.row,0,1,out var raw) || raw.GetRawText()!=primary.GetRawText() ||
               hit.row.P("Response").I("SucceededCount")!=0 || hit.row.P("Response").I("FailedCount")!=1 ||
               !FieldFalse(hit.row.P("Response"),"EmpireMarkedReady") ||
               orders.Count(z=>z.S("ReceiptId").Same(key) || z.I("Turn")==t && z.I("EmpireIndex")==seat &&
                   (z.S("ActionId")==action || z.S("ToolCallId")==action))!=1 ||
               tools.Count(z=>z.S("ReceiptId").Same(key) || z.I("Turn")==t && z.I("EmpireIndex")==seat &&
                   z.S("ToolCallId")==action)!=1 ||
               !transitEchoes.TryGetValue(tool,out var echo) || !echo.Immediate || echo.Issued!=link.Call ||
               echo.Received<=echo.Issued || echo.Round!=row.I("Round")+1 || echo.ReceiptSha!=link.Digest ||
               echo.ActionSha!=Digest(action) || tool.P("Observation").S("GameId")!=game ||
               tool.P("Observation").S("LoadId")!=load)return false;
            var pair=views.Where(x=>x.I("Turn")==t && x.I("Seat")==seat && x.S("ActionId")==action)
                .OrderBy(x=>x.I("Seq")).ToArray();
            var proof=tool.P("Delivery");
            if(pair is not [var first,var last] || !DeniedMapIndex(views,first,last,row) ||
               first.I("SandboxFrame")<0 || first.I("SandboxFrame")!=proof.I("InputFrame") ||
               last.I("SandboxFrame")!=proof.I("ReturnedFrame") || !BusyPathClock(tool,row,first,last,echo) ||
               pair.Any(z=>z.S("RelativePath")=="" || z.P("BatchId").Known() || z.P("BatchTotal").Known() ||
                   z.P("ItemIndex").Known() || z.P("Disposition").Known() || z.P("NativeOrder").Known() ||
                   z.P("AutoQueuedPrerequisites").Known()))return false;
            // A staged candidate still owes the exact tool slot and both provider checks.
            return BoundReadBody(row,tool,view(first),view(last),body,detected) &&
                deniedMapPairs.TryAdd(tool,new(echo,false,true,detected?null:row,detected));
    }
}
