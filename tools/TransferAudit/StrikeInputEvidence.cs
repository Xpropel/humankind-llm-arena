using System.Globalization;
using System.Text.Json;
using HumankindArena.Recording;
using J=System.Text.Json.JsonElement;
using K=System.Text.Json.JsonValueKind;
using static Source;

internal sealed partial class Trial
{
    // This is a local decision, not a posted order. Never pass the side page to
    // InspectPlayerPage, the native sampler, movement follow-ups or the scorecard.
    private sealed record StrikeEntry(int Turn,int Seat,int Sequence,int Slot,int Round,string Action,
        string ActionId,RetiredStamp Clock,string File,int Bytes,string Sha,ActionPageStorage Storage);

    static bool StrikeHexDigest(string value)=>value.Length==64 && value.All(char.IsAsciiHexDigitLower);

    static StrikeEntry? StrikeDeclaration(J tool,string gameId,string loadId)
    {
        var p=tool.P("PreflightInput");var observation=tool.P("Observation");var delivery=tool.P("Delivery");
        int t=tool.I("Turn"),e=tool.I("EmpireIndex"),s=tool.I("ProviderCallSequence"),slot=p.I("Slot"),r=tool.I("Round");
        string id=tool.S("ToolCallId"),op=p.S("ActionType"),hash=p.S("Sha256"),stored=p.S("StoredSha256");
        int bytes=p.I("Bytes"),packed=p.I("StoredBytes");
        if(t<=0 || e is <0 or >3 || s<=0 || r<=0 || slot is <0 or >63 || string.IsNullOrWhiteSpace(id) ||
           !DecisionKeys(tool) || !UniqueKeys(tool) || !WholeObject(p,9) || !DecisionKeys(p) || p.I("Schema")!=1 ||
           op is not ("air_strike" or "missile_strike" or "nuclear_strike") || tool.S("ToolName")!="air_command" ||
           !StrikeHexDigest(hash) || !StrikeHexDigest(stored) || bytes is <1 or >ActionPageCodec.MaxBytes ||
           packed<18 || packed>bytes+1024*1024 || tool.S("ArgumentsJson") is not {Length:>0 and <=8192} args ||
           ToolDigest(id,"air_command",args)!=p.S("ToolDigest") ||
           tool.S("ErrorCode")!="OperationUnavailable" || tool.I("OrderRows")!=1 ||
           !FieldFalse(tool,"Succeeded") || !FieldFalse(tool,"PendingVerification") ||
           tool.I("VerifiedActions")!=0 || !FieldFalse(tool,"IsEndTurnGate") ||
           !Guid.TryParseExact(tool.S("ReceiptId"),"N",out var key) || key==Guid.Empty ||
           !DecisionKeys(delivery) || delivery.I("Schema")!=1 || delivery.I("BodyChars")<=0 ||
           !UpperDigest(delivery.S("BodySha256")) ||
           CivicPanelClock(delivery,"Input") is not {} clock || CivicPanelClock(delivery,"Returned")!=clock ||
           DecisionUtc(delivery,"InputCapturedAtUtc")!=clock.Time ||
           DecisionUtc(delivery,"ReturnedCapturedAtUtc")!=clock.Time ||
           !DecisionKeys(observation) || observation.I("EmpireIndex")!=e || observation.I("Turn")!=t ||
           string.IsNullOrWhiteSpace(gameId) || string.IsNullOrWhiteSpace(loadId) ||
           observation.S("GameId")!=gameId || observation.S("LoadId")!=loadId ||
           observation.I("InputFrame")!=clock.Frame || observation.P("ReturnedFrame").Known() ||
           observation.P("Returned").Known() || observation.List("ActionIds").ToArray() is not [var action] ||
           action.ValueKind!=K.String || action.GetString()!=id ||
           !HasRows(observation.P("Input"),"UnavailableSections") ||
           observation.P("Input").List("UnavailableSections").Any())return null;
        string file=FormattableString.Invariant($"preflight/action_views/T{t:D4}_E{e}_C{s:D4}_S{slot:D2}.json.gz");
        if(p.S("RelativePath")!=file)return null;
        return new(t,e,s,slot,r,op,id,clock,file,bytes,hash,new(packed,stored));
    }

    static bool StrikeRefusal(StrikeEntry item,J tool,J order)
    {
        return DecisionKeys(order) && UniqueKeys(order) && order.S("ToolCallId")==item.ActionId &&
            order.S("ReceiptId")==tool.S("ReceiptId") && order.S("ActionType")==item.Action &&
            order.S("ActionId")==item.ActionId && order.I("SubPhaseIndex")==1 && order.I("SubPhase")==item.Round && order.S("PhaseKind")=="Interactive" &&
            order.I("EmpireIndex")==item.Seat && order.I("Turn")==item.Turn && order.I("Round")==item.Round &&
            Preflight(order) && order.S("Outcome")=="Rejected" && order.S("OrderResponse")=="OperationUnavailable" &&
            FieldFalse(order,"Succeeded") && FieldFalse(order,"IsTimeout") &&
            !order.P("PostOrderResponse").Known() && !order.P("PostOrderResponseValue").Known() &&
            !order.P("ValidationFrame").Known() && !order.P("ValidationStatus").Known() &&
            !order.P("ObservedAirReport").Known() && !order.P("FailureCode").Known() &&
            (!order.P("EngineFailureFlags").Known() || HasRows(order,"EngineFailureFlags") && !order.List("EngineFailureFlags").Any()) &&
            (!order.P("ValidationReadings").Known() || HasRows(order,"ValidationReadings") && !order.List("ValidationReadings").Any());
    }

    // Verify the precise selection against the caller's own roster. A live tile
    // is not an authorization. An absent tile is never classified as fog.
    static string? StrikeCell(StrikeEntry item,J tool,J order,J view,int width,int height,ulong owner)
    {
        var meta=view.P("Meta");var map=view.P("Map");var military=view.P("Military");
        if(width<=0 || height<=0 || (long)width*height>1_000_000 || owner is 0 or ulong.MaxValue ||
           !DecisionKeys(view) || !DecisionKeys(meta) || !DecisionKeys(map) || !DecisionKeys(military) ||
           !meta.B("IsAlive") || meta.P("WorldSeed").Known() || meta.S("BridgeVersion")!="0.6.20" ||
           meta.I("WorldWidth")!=width || meta.I("WorldHeight")!=height || meta.I("Turn")!=item.Turn ||
           meta.I("EmpireIndex")!=item.Seat || RosterNumber(meta.P("EmpireGuid"))!=owner ||
           CivicPanelClock(meta,"")!=item.Clock || DecisionUtc(meta,"CapturedAtUtc")!=item.Clock.Time ||
           !HasRows(view,"UnavailableSections") || view.List("UnavailableSections").Any() ||
           !map.B("HexTilesIncluded") || !HasRows(map,"ExploredHexTiles") || map.I("TotalWorldTiles")!=width*height ||
           map.I("ExploredTileCount")!=map.P("ExploredHexTiles").GetArrayLength() ||
           map.I("ExploredTileCount")>width*height)return null;

        var args=Parse(tool.S("ArgumentsJson"));var p=order.P("Parameters");
        string units=args.S("units"),squad=args.S("squadronId"),unitKey=item.Action=="air_strike"?"unitGuids":"unitGuid";
        int x=args.I("x"),y=args.I("y");
        if(!WholeObject(args,5) || !DecisionKeys(args) || !WholeObject(p,3) || !DecisionKeys(p) ||
           args.S("op")!=item.Action || x<0 || x>=width || y<0 || y>=height ||
           args.P("x").GetRawText()!=x.ToString(CultureInfo.InvariantCulture) ||
           args.P("y").GetRawText()!=y.ToString(CultureInfo.InvariantCulture) ||
           !DecimalId(squad) || p.S("squadronGuid")!=squad || units.Length==0 || p.S(unitKey)!=units ||
           p.S("tileIndex")!=(y*width+x).ToString(CultureInfo.InvariantCulture))return null;
        var ids=units.Split(',');
        if(ids.Any(n=>!DecimalId(n)) || ids.Distinct().Count()!=ids.Length || unitKey=="unitGuid" && ids.Length!=1 ||
           military.List("OwnSquadrons").Where(f=>f.P("SquadronGuid").Value()==squad).Take(2).ToArray() is not [var formation] ||
           RosterNumber(formation.P("SquadronGuid"))==0 || !DecisionKeys(formation) ||
           formation.I("OwnerEmpireIndex")!=item.Seat || !formation.B("OwnRosterVerified") ||
           !HasRows(formation,"Units") || formation.I("UnitCount")!=formation.P("Units").GetArrayLength())return null;
        var members=new HashSet<string>(StringComparer.Ordinal);
        foreach(var unit in formation.List("Units")){
            var id=RosterNumber(unit.P("UnitGuid"));
            if(!DecisionKeys(unit) || id==0 || !members.Add(id.ToString(CultureInfo.InvariantCulture)))return null;
        }
        if(!members.IsSupersetOf(ids))return null;
        int tile=formation.I("TileIndex");
        if(tile<0 || tile>=width*height || tile==y*width+x || formation.I("Row")!=tile/width ||
           formation.I("Column")!=tile%width ||
           map.List("ExploredHexTiles").Where(h=>h.I("TileIndex")==tile ||
               h.I("Column")==tile%width && h.I("Row")==tile/width).Take(2).ToArray() is not [var origin] ||
           !DecisionKeys(origin) || origin.I("TileIndex")!=tile || origin.I("Column")!=tile%width ||
           origin.I("Row")!=tile/width || origin.S("VisibilityState")!="LiveVisible")return null;
        var selected=ids.ToHashSet(StringComparer.Ordinal);
        foreach(var other in military.List("OwnSquadrons")){
            if(other.Equals(formation))continue;
            if(!DecisionKeys(other) || !HasRows(other,"Units"))return null;
            foreach(var unit in other.List("Units"))
                if(!DecisionKeys(unit) || selected.Contains(unit.P("UnitGuid").Value()))return null;
        }
        if(map.List("ExploredHexTiles").Where(h=>h.I("TileIndex")==y*width+x || h.I("Column")==x && h.I("Row")==y)
            .Take(2).ToArray() is not [var cell] || !DecisionKeys(cell) || cell.I("TileIndex")!=y*width+x ||
            cell.I("Column")!=x || cell.I("Row")!=y)return null;
        return cell.S("VisibilityState") switch {
            "LiveVisible"=>"LiveVisible","ExploredFogged"=>"ExploredFogged","Detected"=>"Detected",_=>null
        };
    }

    static bool StrikeLedger(J source,J[] batch,J tool,StrikeEntry item,J order)
    {
        var digests=source.List("ReturnedToolDigests").Select(z=>z.Value()).ToArray();
        if(batch.Length is <1 or >64 || item.Slot>=batch.Length || digests.Length!=batch.Length ||
           !OneToOne(batch,digests) || !batch[item.Slot].Equals(tool) ||
           !UpperDigest(digests[item.Slot]) || tool.At("PreflightInput.ToolDigest").Value()!=digests[item.Slot] ||
           source.I("CallSequence")!=item.Sequence || source.I("Turn")!=item.Turn || source.I("EmpireIndex")!=item.Seat ||
           source.I("Round")!=item.Round || source.I("SubPhase")!=1 || source.I("SubPhaseIndex")!=1 || source.S("PhaseKind")!="Interactive" ||
           source.I("CallIndexWithinTurn")!=item.Round || !DecisionKeys(source) ||
           source.At("DecisionView.Turn").Value()!=item.Turn.ToString(CultureInfo.InvariantCulture) ||
           source.At("DecisionView.Seat").Value()!=item.Seat.ToString(CultureInfo.InvariantCulture) ||
           DecisionPoint(source.P("DecisionView")) is not {} decision || !DecisionOrdered(decision,item.Clock) ||
           decision==item.Clock || DecisionUtc(source,"TimestampUtc") is not {} sent || sent<=decision.Time ||
           sent>item.Clock.Time || source.P("TotalElapsedMs").D() is not decimal ms || ms<=0 ||
           (sent-decision.Time).Ticks/10000m-0.005m<ms ||
           DecisionUtc(tool,"TimestampUtc") is not {} done || done<sent || done<item.Clock.Time ||
           DecisionUtc(order,"TimestampUtc") is not {} applied || applied<sent || applied>done ||
           applied<item.Clock.Time || !StrikeRefusal(item,tool,order))return false;
        return true;
    }

    bool StrikeClock(J source,StrikeEntry item,DecisionImage opening)
    {
        if(DecisionPoint(source.P("DecisionView")) is not {} decision ||
           DecisionUtc(source,"TimestampUtc") is not {} sent ||
           !DecisionOrder(source,item.Sequence,item.Turn,item.Seat,decision,sent) ||
           opening.Clock is not {} start || !DecisionOrdered(start,decision))return false;
        var same=decisionImages.Where(x=>x.Seat==item.Seat && x.Turn==item.Turn).ToArray();
        foreach(var image in same){
            if(image.Clock is not {} at){
                if(image.Opening || image.Frame==item.Clock.Frame || image.Frame==decision.Frame)return false;
                continue;
            }
            if(image.Owner!=opening.Owner || !DecisionOrdered(at,decision) && !DecisionOrdered(decision,at) ||
               !DecisionOrdered(at,item.Clock) && !DecisionOrdered(item.Clock,at) ||
               at==item.Clock && !image.Digest.Same(item.Sha))return false;
        }
        return same.Where(x=>x.Clock!=null).GroupBy(x=>x.Clock)
            .All(g=>g.Select(x=>x.Digest).Distinct(StringComparer.OrdinalIgnoreCase).Take(2).Count()==1);
    }

    string? InspectStrikeInput(J tool,HashSet<string> collisions)
    {
        if(StrikeDeclaration(tool,game,load) is not {} item || collisions.Contains(item.File) ||
           m.S("PluginVersion")!="0.6.20" || m.I("NumberOfMajorEmpires")<=item.Seat ||
           !m.P("RedactedConfig").B("RequireModelDecisions") ||
           !ActionPageCodec.Packed(m))return null;
        string receipt=tool.S("ReceiptId");
        if(calls.Where(x=>x.I("CallSequence")==item.Sequence).Take(2).ToArray() is not [var source] ||
           !DecisionRequest(source,item.Sequence,item.Turn,item.Seat) ||
           tools.Count(x=>x.S("ReceiptId")==receipt)!=1 ||
           orders.Where(a=>a.S("ReceiptId")==receipt).Take(2).ToArray() is not [var order] ||
           SidecarsFor(order) is not [var hit] || !AlignExecution(order,hit.row,0,1,out var original) ||
           string.IsNullOrWhiteSpace(order.S("Message")) || original.S("Message")!=order.S("Message") ||
           views.Any(x=>x.I("Seat")==item.Seat && x.I("Turn")==item.Turn && x.S("ActionId")==item.ActionId) ||
           decisionImages.Where(w=>w.Opening && w.Seat==item.Seat && w.Turn==item.Turn && w.Clock!=null)
               .Take(2).ToArray() is not [var opened] ||
           !DecisionOrdered(opened.Clock!.Value,item.Clock))return null;
        var batch=tools.Where(x=>x.I("ProviderCallSequence")==item.Sequence).ToArray();
        if(!StrikeLedger(source,batch,tool,item,order) || !StrikeClock(source,item,opened) ||
           !CivicPanelMenu(source,Request(source),out var menu) ||
           !menu.Contains("air_command"))return null;
        // Closed, unlinked input only. There is no directory search or fallback
        // to a neighboring page if even one component of the evidence is absent.
        string physical=Child(item.File);
        if(Path.Exists(Child(item.File[..^3])))return null;
        var raw=ActionPageCodec.Read(physical,item.Storage,item.Bytes,item.Sha);
        using var doc=OpenVerifiedBody(raw,item.Sha);
        var view=doc.RootElement;
        ActionPageCodec.CheckIdentity(view,item.Seat,item.Turn,item.Clock.Frame,game,load);
        if(!UniqueViewKeys(view,true) || view.At("Meta.NumberOfMajorEmpires").D()!=m.I("NumberOfMajorEmpires") ||
           !HasRows(view,"DiagnosticsWarnings") || view.List("DiagnosticsWarnings").Any() ||
           !FieldFalse(view.P("Meta"),"IsReady") || !IsReadyFlag(m,"WorldWrap") ||
           !IsReadyFlag(view.P("Meta"),"WorldWrap") || m.B("WorldWrap")!=view.P("Meta").B("WorldWrap"))return null;
        return StrikeCell(item,tool,order,view,m.I("WorldWidth"),m.I("WorldHeight"),opened.Owner);
    }

    object WithPreflightInputs(object report)
    {
        if(PreflightReport() is not {} input)return report;
        var record=JsonSerializer.SerializeToNode(report)!.AsObject();
        record.Add("PreflightInputs",JsonSerializer.SerializeToNode(input));
        return record;
    }

    object? PreflightReport()
    {
        if(live || preparation || m.S("Status") is not ("Paused" or "Completed"))return null;
        var rows=tools.Where(t=>t.P("PreflightInput").Known()).ToArray();
        if(rows.Length==0)return null;
        var duplicates=rows.GroupBy(t=>t.At("PreflightInput.RelativePath").Value(),StringComparer.OrdinalIgnoreCase)
            .Where(g=>g.Count()!=1).Select(g=>g.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);
        int fog=0,detected=0,visible=0,unbound=0;
        foreach(var tool in rows){
            string? state=null;
            try{state=InspectStrikeInput(tool,duplicates);}
            catch(Exception ex) when(ex is ArgumentException or InvalidOperationException or IOException or
                InvalidDataException or UnauthorizedAccessException or JsonException or FormatException or OverflowException){
                // Account for the rejected artifact below. It is not evidence for another tool.
                state=null;
            }
            switch(state){
                case "ExploredFogged":fog++;break;
                case "Detected":detected++;break;
                case "LiveVisible":visible++;break;
                default:unbound++;break;
            }
        }
        return new{DiagnosticOnly=true,Declared=rows.Length,Matched=fog+detected+visible,Unbound=unbound,
            Coverage=StrikeInputCoverage(rows.Length),
            ExploredFogged=fog,Detected=detected,LiveVisible=visible,
            ExecutionCredit=0,DeliveryCredit=0,ScoreCredit=0,
            Scope="Visibility in the recorded player input for a local strike refusal. "+
                "This does not establish a cause, a valid target or delivery to the model. "+
                "No hidden occupant or native order can be inferred."};
    }
}
