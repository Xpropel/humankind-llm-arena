using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    // Old receipts can have a complete two-endpoint observation immediately
    // followed by a sea alert on the same line. This diagnostic never creates
    // a MarchReading, proves the remaining path, or upgrades FeedbackFacts.
    string LegacyMarchEndpointStatus(ActionWitness w,J tool)
    {
        var d=tool.P("Delivery");var p=w.Parameters;
        string army=p.S("armyGuid");var pre=w.Before.P("Meta");var post=w.After.P("Meta");
        int width=pre.I("WorldWidth"),height=pre.I("WorldHeight");
        if(d.P("March").Known() || d.P("SeaForecast").Known() || w.Delivery!=null ||
            VerifiedBody(d,w.Body)!=w.Body || !w.Body.StartsWith("SUCCESS: ",StringComparison.Ordinal) ||
            tool.S("ToolName")!="move_army" || w.Kind!="move_army" || w.Order!="OrderGoTo" ||
            tool.I("Turn")!=w.T || tool.I("EmpireIndex")!=w.Seat || tool.I("Round")!=w.Round ||
            !tool.B("Succeeded") || tool.I("OrderRows")!=1 || tool.I("VerifiedActions")!=1 ||
            !SuccessfulOrder(w.Primary) || w.Primary.S("ActionId")!=tool.S("ToolCallId") ||
            w.Primary.S("ActionId")=="" || w.Primary.S("ActionType")!=w.Kind || w.Primary.S("OrderType")!=w.Order ||
            !MoveSelection(w.Args,p,width,height) || tool.S("ArgumentsJson").Trim()!=w.Args.GetRawText() ||
            !int.TryParse(p.S("tileIndex"),out var target) || !PositiveId(army) ||
            pre.S("GameId")=="" || pre.S("LoadId")=="" || pre.S("GameId")!=post.S("GameId") ||
            pre.S("LoadId")!=post.S("LoadId") || post.I("SandboxFrame")!=w.Frame ||
            pre.I("SandboxFrame")>=w.Frame || pre.I("SeatObservationSequence")>=post.I("SeatObservationSequence") ||
            Stamp(pre,"CapturedAtUtc") is not {} t1 || Stamp(post,"CapturedAtUtc") is not {} t2 || t1>=t2)
            return "Unbound";
        J Actor(J frame,string label){
            var m=frame.P("Meta");
            if(m.I("WorldWidth")!=width || m.I("WorldHeight")!=height || m.I("Turn")!=w.T ||
                m.I("EmpireIndex")!=w.Seat || m.I("SeatObservationSequence")<1 ||
                m.I("SandboxFrame")!=d.I(label+"Frame") || m.I("SeatObservationSequence")!=d.I(label+"Observation") ||
                Stamp(m,"CapturedAtUtc")!=Stamp(d,label+"CapturedAtUtc") || !HasRows(frame,"UnavailableSections") ||
                frame.List("UnavailableSections").Any() || !frame.P("Map").B("HexTilesIncluded"))return default;
            var rows=frame.P("Military").List("OwnArmies").Where(a=>a.P("ArmyGuid").Value()==army).ToArray();
            return rows is [var single]?single:default;
        }
        var a=Actor(w.Before,"Input");var b=Actor(w.After,"Returned");
        string? roster=MarchRoster(a.List("Units"),"UnitGuid");
        if(!a.Known() || !b.Known() || roster==null || roster!=MarchRoster(b.List("Units"),"UnitGuid") ||
            !RouteRecorded(a,b,target,w.Seat,width,height) || a.I("TileIndex")==b.I("TileIndex") ||
            a.I("TileIndex")==target || !b.B("CanLostAtSea"))return "Unbound";
        foreach(var v in new[]{w.Before,w.After})
            foreach(var x in new[]{a,b}){
                var tiles=v.P("Map").List("ExploredHexTiles").Where(y=>y.I("TileIndex")==x.I("TileIndex")).ToArray();
                if(tiles is not [var cell] || cell.S("VisibilityState")!="LiveVisible" ||
                    cell.I("Column")!=x.I("Column") || cell.I("Row")!=x.I("Row"))return "UnknownVisibility";
            }
        string Point(J m,J actor)=>$"F{m.I("SandboxFrame")} ({actor.I("Column")},{actor.I("Row")})";
        string exact=$"Observed army {army} positions in T{w.T} (sampled, steps between frames may be missing) "+
            Point(pre,a)+" -> "+Point(post,b)+".";
        string warning=SeaHeader+" Active "+(char)96+"MultiTurnGoTo="+
            $"({target%width},{target/width})"+(char)96+" crosses ";
        var lines=w.Body.Replace("\r\n","\n").Split('\n');
        if(w.Body.Split("Observed army ").Length!=2 || w.Body.Split(SeaHeader).Length!=2 ||
            w.Body.Split("steps between frames may be missing").Length!=2 ||
            lines.Count(s=>s.StartsWith(exact+" "+warning,StringComparison.Ordinal) &&
                s.EndsWith("]**",StringComparison.Ordinal))!=1)return "OtherLayout";
        // Only the player's two observed frames are checked. No intermediate
        // clock or roster is synthesized from a later view or another army.
        foreach(var (meta,actor) in new[]{(pre,a),(post,b)}){
            int frame=meta.I("SandboxFrame"),tile=actor.I("TileIndex");
            if(!revisions.TryGetValue((w.T,frame),out var group))return "NoNativeClock";
            int slot=RevisionFor(group,Stamp(meta,"CapturedAtUtc"));
            if(slot<0)return "NoNativeClock";
            var sample=group[slot];
            if(sample.S("Game")!=meta.S("GameId") || sample.S("Load")!=meta.S("LoadId") ||
                TravelVersion(sample)!=1 || sample.I("Tiles")!=(long)width*height ||
                sample.List("Seats").Where(x=>x.I("Seat")==w.Seat).ToArray() is not [var seat])
                return "NoNativeClock";
            var sim=seat.P("Simulation");
            var ai=Identified(seat,"OwnArmies",army);var travel=Identified(sim,"Travel",army);
            if(sim.I("TravelReadback")!=1 || sim.I("Seat")!=w.Seat || !PublishedAt(sim.I("Frame"),frame) ||
                !ai.Known() || !travel.Known())return "MissingNativeArmy";
            foreach(string field in new[]{"ExploredMask","VisibleMask"})
                if(seat.P(field).ValueKind!=JsonValueKind.String || !seat.P(field).TryGetBytesFromBase64(out var mask) ||
                    mask==null || tile/8>=mask.Length || (mask[tile/8] & (1<<(tile&7)))==0)return "UnknownVisibility";
            if(ai.I("TileIndex")!=tile || travel.I("Viewer")!=w.Seat || !ExactSite(travel,actor,width,height) ||
                MarchRoster(travel.List("Units"),"Id")!=roster)return "Conflict";
        }
        return "EndpointsOnly";
    }
}
