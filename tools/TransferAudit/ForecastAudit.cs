using System.Globalization;
using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    const string SeaHeader="**[DEEP WATER / LOST_AT_SEA GOTO WARNING:";
    static string? SeaRiskWords(J army)
    {
        if(!army.B("CanLostAtSea") || !HasRows(army,"Units") || !army.List("Units").Any() ||
            army.List("Units").Any(x=>!IsReadyFlag(x,"IsEmbarked")))return null;
        string subject=army.List("Units").Any(x=>x.B("IsEmbarked"))?"Current transport":"Current roster";
        int countdown=army.I("TurnsBeforeDyingInDeepWater");
        if(army.P("TurnsBeforeDyingInDeepWater").Known() && countdown<0)return null;
        string text=subject+" reports CanLostAtSea=True";
        if(countdown is >0 and <int.MaxValue)text+=$", engine deep-water countdown={countdown}t remaining";
        var risk=army.P("LostAtSeaDamageRatio");
        if(risk.Known()){
            if(risk.ValueKind!=JsonValueKind.Number || !risk.TryGetSingle(out float damage) || !float.IsFinite(damage) || damage<0)return null;
            if(damage>0)text+=", attrition="+(damage*100f).ToString("0.##",CultureInfo.InvariantCulture)+"% max-HP per turn when LostAtSea";
        }
        return text;
    }
    static bool ForecastCells(J after,J march,J proof,string body)
    {
        var path=proof.P("Preview");var m=after.P("Meta");
        int width=m.I("WorldWidth"),height=m.I("WorldHeight"),viewer=m.I("EmpireIndex"),turn=m.I("Turn");
        string id=path.P("Army").Value();int end=path.I("Destination"),origin=path.I("Origin");
        var last=march.List("Positions").LastOrDefault();
        if(width<=0 || height<=0 || (long)width*height>1000000 || viewer<0 || turn<=0 || m.I("SandboxFrame")<0 ||
            !m.B("IsAlive") || m.P("WorldSeed").Known() || m.S("GameId")=="" || m.S("LoadId")=="" ||
            !HasRows(after,"UnavailableSections") || after.List("UnavailableSections").Any() || !UniqueKeys(proof) ||
            path.ValueKind!=JsonValueKind.Object || proof.S("PathSha256")!=Digest(JsonSerializer.Serialize(path)) ||
            proof.P("Observation").ValueKind!=JsonValueKind.Number || !proof.P("Observation").TryGetInt64(out long observation) ||
            observation<=0 || observation!=m.P("SeatObservationSequence").D() ||
            Stamp(proof,"CapturedAtUtc") is not {} stamp || stamp!=Stamp(m,"CapturedAtUtc") || stamp!=Stamp(last,"CapturedAtUtc") ||
            last.P("Observation").D()!=observation || last.I("Frame")!=m.I("SandboxFrame") || last.I("Tile")!=origin ||
            proof.S("Order")!=march.S("Order") || proof.S("Order").Length!=64 ||
            path.S("ArgumentsSha256")!=march.S("Selection") || march.S("Selection").Length!=64 ||
            path.I("Frame")!=m.I("SandboxFrame") || path.I("Turn")!=turn || path.I("Viewer")!=viewer ||
            path.S("Scope")!=Digest(Digest(m.S("GameId"))+Digest(m.S("LoadId"))) || path.S("Scope")!=march.S("Scope") ||
            path.I("Width")!=width || path.I("Height")!=height || path.I("Horizon")!=march.I("Horizon") ||
            path.I("Horizon")<=0 || end!=march.I("Target") || end==origin || origin<0 || end<0 || origin>=width*height || end>=width*height ||
            path.S("State")!="Confirmed" || !IsReadyFlag(path,"AStar") || !IsReadyFlag(path,"Direct") ||
            path.B("AStar") && path.B("Direct") || path.P("Army").D()==null || !PositiveId(id) || id!=march.P("Army").Value() ||
            after.P("Military").List("OwnArmies").Where(x=>x.P("ArmyGuid").Value()==id).Take(2).ToArray() is not [var actor] ||
            actor.I("TileIndex")!=origin || actor.I("OwnerEmpireIndex")!=viewer || actor.I("GoToDestinationTileIndex")!=end ||
            !actor.P("OwnCondition").B("HasGoToAction") || SeaRiskWords(actor) is not {} risk || !after.P("Map").B("HexTilesIncluded"))return false;
        var cells=after.P("Map").List("ExploredHexTiles").ToLookup(x=>x.I("TileIndex"));
        J Hex(int ti)=>ti>=0 && ti<width*height && cells[ti].ToArray() is [var cell] && cell.I("Column")==ti%width &&
            cell.I("Row")==ti/width && cell.S("VisibilityState")=="LiveVisible"?cell:default;
        var steps=path.List("Steps").ToArray();var deep=new List<int>();int clock=1;
        if(!Hex(origin).Known() || steps.Length is 0 or >8192 || steps[^1].I("Tile")!=end ||
            path.P("Via").Known() && (steps.Length<2 || steps[^2].I("Tile")!=path.I("Via")))return false;
        foreach(var step in steps){
            int tile=step.I("Tile");var hex=Hex(tile);
            if(!hex.Known() || !IsReadyFlag(hex,"IsWater") || step.I("Index")<clock || !IsReadyFlag(step,"NativeScale") ||
                step.S("FlagsDigest").Length!=64 || !step.S("FlagsDigest").All(char.IsAsciiHexDigit) ||
                (step.B("NativeScale") || step.P("Cost").Known()) && step.P("Cost").D()==null)return false;
            clock=step.I("Index");
            if(hex.B("IsWater") && (hex.S("MovementType").Contains("DeepWater",StringComparison.OrdinalIgnoreCase) ||
                hex.S("TerrainType").Contains("Ocean",StringComparison.OrdinalIgnoreCase)) && !deep.Contains(tile))deep.Add(tile);
        }
        if(deep.Count==0 || !proof.List("DeepTiles").Select(x=>x.D()).SequenceEqual(deep.Select(x=>(decimal?)x)))return false;
        string sample=string.Join(", ",deep.Take(5).Select(x=>$"({x%width},{x/width})"))+(deep.Count>5?", ...":"");
        int col=end%width,row=end/width;
        string expected=SeaHeader+$" Active @MultiTurnGoTo=({col},{row})@ crosses @{deep.Count}@ explored @DeepWater@ hex(es) [{sample}] "+
            $"while @CanLostAtSea=True@. Ending a turn on @DeepWater@ can put this army at risk of @LostAtSea@ damage ({risk}). "+
            $"Preview the route with @map_route(armyId=\"{id}\", x={col}, y={row}, maxTurns=<positive integer>)@. "+
            $"A preview sends no order. To request cancellation use @army_upkeep(op=\"cancel_move\", armyId=\"{id}\")@.]**";
        expected=expected.Replace('@',(char)96);
        string[] lines=body.Replace("\r\n","\n").Split('\n');
        int line=Array.FindIndex(lines,x=>x.StartsWith("Observed army "+id+" positions in T"+turn+" ",StringComparison.Ordinal));
        return line>=0 && line+1<lines.Length && lines[line+1]==expected && body.Split(SeaHeader,StringSplitOptions.None).Length==2 &&
            proof.S("BannerSha256")==Digest(expected);
    }

    void CheckSeaForecast(ActionWitness w,J tool,J march,bool measured)
    {
        var proof=tool.At("Delivery.SeaForecast");
        if(!proof.Known()){
            if(w.Body.Contains(SeaHeader,StringComparison.Ordinal))
                CheckValue("SeaForecast",w.T,w.Seat,w.Round,w.Frame,"Evidence","observed","","NotRecorded");
            return;
        }
        bool recorded=measured && w.Args.P("forcedPenultimateTile").D()==proof.At("Preview.Via").D() &&
            (!proof.P("Preview").B("Direct") || w.Args.B("acceptDirectTransition")) &&
            ForecastCells(w.After,march,proof,w.Body);
        CheckValue("SeaForecast",w.T,w.Seat,w.Round,w.Frame,"RemainingPath","same",recorded?"same":"different",w.Delivery);
        CheckValue("FeedbackFacts",w.T,w.Seat,w.Round,w.Frame,"move_army.SeaWarning","bound",recorded?"bound":"different",w.Delivery);
    }
}