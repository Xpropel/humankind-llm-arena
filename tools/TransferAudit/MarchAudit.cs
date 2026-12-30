using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    static string? MovementReply(J tag,string body,string verified){
        if(tag.ValueKind==JsonValueKind.Undefined)return body;
        int length=tag.I("Chars");
        if(tag.ValueKind!=JsonValueKind.Object || !UniqueKeys(tag) || tag.EnumerateObject().Count()!=2 ||
           tag.P("Chars").ValueKind!=JsonValueKind.Number || length is <5 or >8192 || length>=body.Length ||
           !UpperDigest(tag.S("Sha256")) || string.IsNullOrWhiteSpace(verified))return null;
        string prefix=body[..length],reply=body[length..];
        if(!NoticeWithoutMap(prefix) || !prefix.EndsWith("\n\n",StringComparison.Ordinal) ||
           !prefix[..^2].Split('\n').All(l=>l.StartsWith("- ",StringComparison.Ordinal) && l.Length>2) ||
           Digest(prefix)!=tag.S("Sha256") || new[]{"SUCCESS:","ERROR","Observed army ","Own order ","MultiTurnGoTo","Destination ("}
                .Any(t=>prefix.Contains(t,StringComparison.OrdinalIgnoreCase)) ||
           !reply.StartsWith("SUCCESS: "+verified.TrimEnd(),StringComparison.Ordinal) || reply.Split("SUCCESS: ").Length!=2)
            return null;
        return reply;
    }
    static void MovementNoticeControls(Action<bool,string> check){
        const string body="SUCCESS: Moved\nObserved army 123";
        const string header="- A player alert\n- New observations\n\n";
        J Tag(string prefix)=>JsonSerializer.SerializeToElement(new{Chars=prefix.Length,Sha256=Digest(prefix)});
        check(MovementReply(Tag(header),header+body,"Moved\nObserved army 123")==body,"movement alert binding");
        check(MovementReply(default,header+body,"Moved")==header+body,"preserve untagged alert");
        check(MovementReply(Tag(header),header+body,"Other")==null,"other receipt");
        check(MovementReply(Tag(header),header.Replace("New","Old")+body,"Moved")==null,"tampered alert");
        check(MovementReply(Tag(header),header+body+"\nSUCCESS: Other","Moved")==null,"second result");
        foreach(string fake in new[]{"","bad","- Event\n- Own order X","- Event\nInjected","- SUCCESS: Hidden","- error",
            "- [Map E1","- Movement\n- Observed army 123","- MultiTurnGoTo","- "+new string('x',8193)}){
            string prefix=fake+"\n\n";
            check(MovementReply(Tag(prefix),prefix+body,"Moved")==null,"bad movement prefix "+prefix.Length);
        }
    }
    static bool MoveSelection(J arg,J p,int width,int height)
    {
        if(arg.ValueKind!=JsonValueKind.Object || p.ValueKind!=JsonValueKind.Object || !UniqueKeys(arg) || !UniqueKeys(p) ||
            width<1 || height<1 || (long)width*height>int.MaxValue || !ApproachOptions(arg,p))return false;
        int x=arg.I("x"),y=arg.I("y");string id=arg.S("armyId");
        if(!PositiveId(id) || p.S("armyGuid")!=id || x<0 || y<0 || x>=width || y>=height ||
            p.S("tileIndex")!=(y*width+x).ToString() || arg.P("forcedPenultimateTile").Known() &&
            (arg.I("forcedPenultimateTile")>=width*height || arg.I("forcedPenultimateTile")==y*width+x))return false;
        bool Option(string k)=>k is "maxTurns" or "forcedPenultimateTile" or "acceptFriendlyAtDestination" or
            "acceptHostileAtDestination" or "oneStepBeforeDestinationMustBeStoppable" or
            "lastTransitionShouldNotEmbarkOrDisembark" or "acceptDirectTransition";
        return arg.EnumerateObject().All(a=>a.Name is "armyId" or "x" or "y" || Option(a.Name)) &&
            p.EnumerateObject().All(a=>a.Name is "armyGuid" or "tileIndex" || Option(a.Name)) &&
            p.EnumerateObject().All(a=>a.Name is "armyGuid" or "tileIndex" or "maxTurns" or "forcedPenultimateTile" ||
                a.Value.ValueKind==JsonValueKind.String && a.Value.GetString() is "True" or "False" or "true" or "false");
    }

    static string? MarchRoster(IEnumerable<J> units,string field)
    {
        var ids=units.Select(u=>u.P(field).Value()).ToArray();
        if(ids.Length==0 || !UniquePositive(ids) || ids.Any(i=>!ulong.TryParse(i,out _)))return null;
        return Digest(string.Join(",",ids.OrderBy(i=>ulong.Parse(i))));
    }

    // An endpoint proves the final position only. Each intermediate point
    // must have its own monotonic player clock and independent raw reading.
    static string? MarchReply(ActionWitness w,J tool)
    {
        var proof=tool.P("Delivery");
        var alert=proof.P("MovementAlert");
        int length=alert.I("Chars");
        if(length is >=5 and <=8192 && length<w.Body.Length &&
            w.Body.AsSpan(0,length).Contains("\n  - ",StringComparison.Ordinal))
            return BoundOrderBody(w,tool);
        return MovementReply(alert,w.Body,w.Primary.S("VerificationMessage"));
    }

    static bool MarchBody(ActionWitness w,J tool,J march)
    {
        var trace=tool.P("Delivery");var pre=w.Before.P("Meta");var post=w.After.P("Meta");
        int width=pre.I("WorldWidth"),height=pre.I("WorldHeight");
        string selection=tool.S("ArgumentsJson"),id=w.Parameters.S("armyGuid"),command=tool.S("ToolCallId");
        var points=march.List("Positions").ToArray();
        if(w.Delivery!=null || !UniqueKeys(trace) || !SuccessfulOrder(w.Primary) || command=="" ||
            command!=w.Primary.S("ActionId") || w.Primary.S("OrderType")!="OrderGoTo" ||
            w.Primary.S("ActionType")!="move_army" || w.Kind!="move_army" || w.Order!="OrderGoTo" ||
            tool.S("ToolName")!="move_army" || !tool.B("Succeeded") || tool.I("OrderRows")!=1 || !UniqueKeys(w.Args) ||
            selection.Trim()!=w.Args.GetRawText() || !MoveSelection(w.Args,w.Parameters,width,height) || points.Length is <2 or >12 ||
            march.I("Viewer")!=w.Seat || march.I("Turn")!=w.T || march.I("Width")!=width || march.I("Height")!=height ||
            march.P("Army").D()==null || march.P("Army").Value()!=id || march.I("Horizon")!=w.Args.I("maxTurns") ||
            march.I("Target").ToString()!=w.Parameters.S("tileIndex") || march.S("Selection")!=Digest(selection) ||
            march.S("Order")!=Digest(command) || march.S("Scope")!=Digest(Digest(pre.S("GameId"))+Digest(pre.S("LoadId"))) ||
            pre.S("GameId")=="" || pre.S("LoadId")=="" || post.S("GameId")!=pre.S("GameId") || post.S("LoadId")!=pre.S("LoadId") ||
            MarchReply(w,tool)?.StartsWith("SUCCESS: ",StringComparison.Ordinal)!=true || VerifiedBody(trace,w.Body)!=w.Body ||
            w.Body.Split("Observed army ").Length!=2 || w.Body.Split("steps between frames may be missing").Length!=2)return false;
        bool At(J view,J row,bool head){
            var m=view.P("Meta");int tile=row.I("Tile");string label=head?"Input":"Returned";
            return m.I("WorldWidth")==width && m.I("WorldHeight")==height && m.I("EmpireIndex")==w.Seat && m.I("Turn")==w.T &&
                m.I("SandboxFrame")==row.I("Frame") && m.P("SeatObservationSequence").D()==row.P("Observation").D() &&
                Stamp(m,"CapturedAtUtc")==Stamp(row,"CapturedAtUtc") && trace.I(label+"Frame")==row.I("Frame") &&
                Stamp(trace,label+"CapturedAtUtc")==Stamp(row,"CapturedAtUtc") && trace.P(label+"Observation").D()==row.P("Observation").D() &&
                view.P("Military").List("OwnArmies").Where(a=>a.P("ArmyGuid").Value()==id).ToArray() is [var army] &&
                army.I("OwnerEmpireIndex")==w.Seat && army.I("TileIndex")==tile && army.I("Column")==tile%width &&
                army.I("Row")==tile/width && MarchRoster(army.List("Units"),"UnitGuid")==march.S("Roster") &&
                (head || tile==march.I("Target") || army.I("GoToDestinationTileIndex")==march.I("Target") &&
                    army.At("OwnCondition.HasGoToAction").ValueKind==JsonValueKind.True);
        }
        if(!At(w.Before,points[0],true) || !At(w.After,points[^1],false) || points[^1].I("Frame")!=w.Frame ||
            points[0].I("Tile")==points[^1].I("Tile") || points[0].I("Tile")==march.I("Target"))return false;
        var cells=new List<string>();
        int previous=-1,oldCell=-1;long seq=0;DateTimeOffset start=default;
        foreach(var point in points){
            int tile=point.I("Tile"),frame=point.I("Frame");
            if(frame<=previous || tile<0 || tile>=width*height || oldCell==tile || oldCell==march.I("Target") ||
                point.P("Observation").ValueKind!=JsonValueKind.Number || !point.P("Observation").TryGetInt64(out long current) ||
                current<=seq || Stamp(point,"CapturedAtUtc") is not {} time || time<=start)return false;
            foreach(var v in new[]{w.Before,w.After}){
                if(!v.P("Map").B("HexTilesIncluded") ||
                    v.P("Map").List("ExploredHexTiles").Where(h=>h.I("TileIndex")==tile).ToArray() is not [var hex] ||
                    hex.S("VisibilityState")!="LiveVisible" || hex.I("Column")!=tile%width || hex.I("Row")!=tile/width)return false;
            }
            cells.Add($"F{frame} ({tile%width},{tile/width})");oldCell=tile;previous=frame;seq=current;start=time;
        }
        string expected=$"Observed army {id} positions in T{w.T} (sampled, steps between frames may be missing) "+
            string.Join(" -> ",cells)+".";
        return w.Body.Split('\n').Count(l=>l.TrimEnd('\r')==expected)==1;
    }

    static string ValidateMarchPoint(J sample,J march,J p)
    {
        int tile=p.I("Tile"),width=march.I("Width"),height=march.I("Height"),frame=p.I("Frame"),viewer=march.I("Viewer");
        string id=march.P("Army").Value();
        if(TravelVersion(sample)!=1 || width<1 || height<1 || viewer<0 || p.I("Frame")<0 || tile<0 ||
            tile>=(long)width*height || (long)width*height!=sample.I("Tiles") || sample.I("Turn")!=march.I("Turn") ||
            sample.I("Frame")!=frame || sample.List("Seats").Where(s=>s.I("Seat")==viewer).ToArray() is not [var seat] ||
            seat.P("Simulation") is not {ValueKind:JsonValueKind.Object} sim || sim.I("TravelReadback")!=1 ||
            sim.I("Seat")!=viewer || !PublishedAt(sim.I("Frame"),frame))return "NoScopedMarchReading";
        foreach(string field in new[]{"ExploredMask","VisibleMask"}){
            if(seat.P(field).ValueKind!=JsonValueKind.String || !seat.P(field).TryGetBytesFromBase64(out var mask) ||
                mask==null || tile/8>=mask.Length || (mask[tile/8] & (1<<(tile&7)))==0)return "NoVisiblePosition";
        }
        var ai=Identified(seat,"OwnArmies",id);var raw=Identified(sim,"Travel",id);
        if(!ai.Known() || !raw.Known() || raw.I("Viewer")!=viewer)return "MissingArmyReading";
        return ai.I("TileIndex")==tile && raw.I("Column")==tile%width && raw.I("Row")==tile/width &&
            MarchRoster(raw.List("Units"),"Id")==march.S("Roster")?"Match":"Mismatch";
    }
    void CheckMarch(ActionWitness w,J tool)
    {
        var march=tool.At("Delivery.March");
        if(!march.Known() && !w.Body.Contains("Observed army ",StringComparison.Ordinal)){
            CheckSeaForecast(w,tool,march,false);
            return;
        }
        bool valid=MarchBody(w,tool,march);
        if(!march.Known() && w.Body.Contains(SeaHeader,StringComparison.Ordinal))
            CheckValue("LegacyMarchEndpoints",w.T,w.Seat,w.Round,w.Frame,"Evidence","scoped","",LegacyMarchEndpointStatus(w,tool));
        CheckSeaForecast(w,tool,march,valid);
        CheckValue("FeedbackFacts",w.T,w.Seat,w.Round,w.Frame,"move_army.PositionReadings","yes",valid?"yes":"no",w.Delivery);
        if(!valid)return;
        foreach(var point in march.List("Positions")){
            int frame=point.I("Frame");
            string status=ReferenceFor(w.T,w.Seat,frame,Stamp(point,"CapturedAtUtc"),"Movement",out var sample)?
                ValidateMarchPoint(sample,march,point):"NoClockedWitness";
            CheckValue("MarchToPlayer",w.T,w.Seat,w.Round,frame,"PositionAndRoster","same",status=="Match"?"same":"unconfirmed",status);
        }
    }
}
