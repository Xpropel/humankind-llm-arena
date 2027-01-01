using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;
internal sealed partial class Trial
{
    readonly HashSet<(int,int,string,string)> undisclosedMoves=[];
    static bool NoPathDetail(J a)=>a.P("Succeeded").ValueKind==JsonValueKind.False &&
        a.P("IsTimeout").ValueKind==JsonValueKind.False && a.P("OrderType").ValueKind==JsonValueKind.String &&
        a.S("OrderType")=="" && a.S("OrderResponse")=="PlayerPathUnavailable" && a.S("Message")==MissingRoute &&
        new[]{"PathResultStatus","PostOrderResponse","PostOrderResponseValue","ValidationFrame","ValidationStatus",
            "ValidationReadings","EngineFailureFlags","FailureCode"}.All(k=>a.P(k).ValueKind==JsonValueKind.Null);
    static bool MoveEvidence(J a,J primary)=>a.S("ActionType")=="move_army" && a.S("Outcome")=="Rejected" &&
        a.S("ReceiptId")!="" && a.S("ActionId")!="" && NoPathDetail(a) && primary.I("OutcomeKind")==0 &&
        primary.S("ActionId")==a.S("ActionId") && primary.S("ActionType")=="move_army" && NoPathDetail(primary);
    bool NoRouteStatus(J a)=>IsUnconfirmedRoute(a) || a.S("ActionType")=="move_army" && a.S("Outcome")=="Rejected" &&
        NoPathDetail(a) && undisclosedMoves.Contains((a.I("Turn"),a.I("EmpireIndex"),a.S("ReceiptId"),a.S("ActionId")));

    // Keep the live caller and the synthetic block checks on the same routing decision.
    bool DispatchPlainGuide(J[] index,J first,J last,J tool,J order,J ticket,J before,J after,string body)
    {
        if(exactDeniedGuides.Contains(tool))return DeferDeniedGuide(tool,order,ticket,before,after,body);
        return DeniedMapIndex(index,first,last,order) &&
            StageDeniedMap(tool,order,ticket,before,after,body,clockedPlain:true);
    }

    void CheckDeclinedMove(J tool,J a,J primary,string body,string? delivery)
    {
        // A failed player read has no route verdict. Keep its evidence separate from
        // both the undisclosed-route contract and a native pathfinding failure.
        if(ReviewBusyPath(tool,a,primary,body,delivery,DecodeVerifiedView))return;
        CheckUndisclosedMove(tool,a,primary,body,delivery,ReadView);
    }

    void CheckUndisclosedMove(J tool,J a,J primary,string body,string? delivery,
        Func<string,int,int,int,string,bool,J> read)
    {
        if(a.S("OrderResponse")!="PlayerPathUnavailable" || a.P("PathResultStatus").Known())return;
        int t=a.I("Turn"),e=a.I("EmpireIndex"),r=a.I("Round");
        var p=a.P("Parameters");var arg=Parse(tool.S("ArgumentsJson"));var proof=tool.P("Delivery");
        int start=proof.I("InputFrame"),end=proof.I("ReturnedFrame");
        void Fact(string kind,bool ok,bool message=false,string? no=null)=>CheckValue(message?"MoveDeniedFeedback":"MoveDenied",
            t,e,r,start,kind,"1",ok?"1":"0",message?delivery??no:no);
        if(!primary.Known()){Fact("NoPost",false,false,"NoPrimaryReceipt");return;}
        bool denied=MoveEvidence(a,primary) && !Dispatched(a) && tool.I("OrderRows")==1 && tool.I("VerifiedActions")==0 &&
            tool.S("ErrorCode")=="PlayerPathUnavailable" && tool.P("Succeeded").ValueKind==JsonValueKind.False &&
            tool.S("ReceiptId")==a.S("ReceiptId") && tool.S("ToolCallId")==a.S("ToolCallId") &&
            orders.Count(o=>o.I("Turn")==t && o.I("EmpireIndex")==e && o.S("ActionId")==a.S("ActionId"))==1;
        Fact("NoPost",denied);
        if(!denied)return;
        undisclosedMoves.Add((t,e,a.S("ReceiptId"),a.S("ActionId")));
        string id=p.S("armyGuid");
        var pair=views.Where(x=>x.I("Turn")==t && x.I("Seat")==e && x.S("ActionId")==a.S("ActionId") &&
            x.S("ActionType")=="move_army" && x.S("ToolName")=="move_army").OrderBy(x=>x.I("Seq")).ToArray();
        if(pair is not [var first,var last] || first.S("Stage")!="pre_action" || last.S("Stage")!="post_reject" ||
            first.I("Seq")>=last.I("Seq") || first.I("SandboxFrame")!=start || last.I("SandboxFrame")!=end ||
            start<0 || end<start){Fact("Frames",false,false,"Unbound");return;}
        J Read(J x)=>read(x.S("RelativePath"),t,e,x.I("SandboxFrame"),x.S("Sha256"),false);
        var b=Read(first);var f=Read(last);
        int w=b.P("Meta").I("WorldWidth"),h=b.P("Meta").I("WorldHeight");
        int x=arg.I("x"),y=arg.I("y"),horizon=arg.I("maxTurns");
        bool selected=PositiveId(id) && arg.P("armyId").Value()==id && x>=0 && y>=0 && x<w && y<h &&
            w==f.P("Meta").I("WorldWidth") && h==f.P("Meta").I("WorldHeight") && horizon>0 &&
            horizon.ToString()==p.S("maxTurns") && ((long)y*w+x).ToString()==p.S("tileIndex");
        Fact("Selected",selected);if(!selected)return;
        J[] Own(J v)=>v.P("Military").List("OwnArmies").Where(o=>o.P("ArmyGuid").Value()==id).ToArray();
        if(Own(b) is not [var actor] || Own(f) is not [var now] || !KnownPosition(ArmyMark(actor),w,h,e) ||
            !KnownPosition(ArmyMark(now),w,h,e)){Fact("Actor",false,false,"Unbound");return;}
        bool stable=ArmyMark(actor)==ArmyMark(now);
        Fact("PositionAndRoute",stable,false,stable?null:"ConcurrentChange");
        // Do not pass the detection label through the historical live-map prefix
        // matcher. Only the signed input can support it. No map is decoded twice.
        if(body.Contains(" Your input map marked ",StringComparison.Ordinal)){
            J Page(J entry)=>entry.Equals(first)?b:entry.Equals(last)?f:default;
            if(!stable || !StageUnpostedRead(tool,a,primary,body,delivery,Page,detected:true))
                Fact("Detected",false,true);
            return;
        }
        string header=$"ERROR [PlayerPathUnavailable] {MissingRoute} You selected maxTurns={horizon}.";
        string guide=$" Check range:{id}:{horizon} for visible waypoints. The missing path status does not establish a blocker or travel time. "+
            "Only you can choose a new destination or search horizon. No automatic retry.";
        string coreBody=delivery==null && body.StartsWith(Notice,StringComparison.Ordinal) && !HasPlainMoveGuide(body)
            ? ActionBody(body,b,f,e,allowErrorPrefix:true)
            : body;
        if(ReviewedMapDenial(b,actor,x+w*y,arg,p,coreBody)){
            if(delivery!=null || !stable || !DeniedMapIndex(views,first,last,a) ||
               !StageDeniedMap(tool,a,primary,b,f,body))Fact("NoPost",false,true);
            return;
        }
        if(HasPlainMoveGuide(body)){
            // A clock belongs to the host, outside the signed response. The full
            // adjacent block must authenticate it before delivery can count.
            if(delivery!=null || !stable || !DispatchPlainGuide(views,first,last,tool,a,primary,b,f,body))
                Fact("NoPost",false,true);
            return;
        }
        bool intact=coreBody.StartsWith(header,StringComparison.Ordinal) && coreBody.EndsWith(guide,StringComparison.Ordinal) &&
            !coreBody.Contains("PathResultStatus=Fail") && !coreBody.Contains("SUCCESS:") && !coreBody.Contains("Player path status");
        Fact("NoPost",intact,true);
        if(!intact || delivery!=null)return;
        string scope=coreBody[header.Length..^guide.Length];
        if(scope.StartsWith(" Own army ",StringComparison.Ordinal)){
            string pos=$" Own army {id} at ({actor.I("Column")},{actor.I("Row")}) on input F{start}.";
            bool valid=scope.StartsWith(pos,StringComparison.Ordinal);Fact("Input",valid,true);
            if(!valid)return;
            scope=scope[pos.Length..];
        }
        J[] Cell(int tile)=>b.P("Map").List("ExploredHexTiles").Where(m=>m.I("TileIndex")==tile).ToArray();
        if(Cell(x+w*y) is not [var dest] || dest.I("Column")!=x || dest.I("Row")!=y || scope==""){
            Fact("Visibility",false,true,"NotReported");return;
        }
        if(dest.S("VisibilityState")=="ExploredFogged"){
            Fact("Fog",scope==$" Your input map showed ({x},{y}) outside live sight (`OutsideLiveSight`).",true);return;
        }
        bool live=Cell(actor.I("TileIndex")) is [var origin] && origin.S("VisibilityState")=="LiveVisible" &&
            origin.I("Column")==actor.I("Column") && origin.I("Row")==actor.I("Row");
        string label=live?$" Both origin and destination ({x},{y}) are LiveVisible":$" Destination ({x},{y}) is LiveVisible";
        Fact("Live",dest.S("VisibilityState")=="LiveVisible" && scope.StartsWith(label,StringComparison.Ordinal) &&
            scope.Contains("exact cause unconfirmed") && !scope.Contains("OutsideLiveSight"),true);
        if(scope.Contains("interior arena tile of battleId=")){
            string battle=Match(scope,@"interior arena tile of battleId=([1-9]\d*)\b");
            var matches=b.P("Military").List("ActiveBattles").Where(z=>z.P("BattleGuid").Value()==battle &&
                z.At("ViewerTurn.EmpireIndex").D()==e && z.P("IsFinished").ValueKind==JsonValueKind.False).ToArray();
            Fact("Interior",PositiveId(battle) && matches is [var fight] &&
                fight.P("ViewerTurn").List("VisibleArenaTiles").Any(k=>k.D()==x+w*y) &&
                HasRows(fight.P("ViewerTurn"),"VisibleReinforcementEdges") &&
                !fight.P("ViewerTurn").List("VisibleReinforcementEdges").Any(k=>k.D()==x+w*y),true);
        }
    }

    static bool DetectedMoveText(J input,J army,int x,int y,int horizon,string body)
    {
        var m=input.P("Meta");var map=input.P("Map");
        int width=m.I("WorldWidth"),height=m.I("WorldHeight"),from=army.I("TileIndex");
        int total=map.I("TotalWorldTiles"),target=y*width+x;
        // ReadView already verified the page hash and unique keys for every nested object.
        if(!map.B("HexTilesIncluded") || total!=width*height || !HasRows(map,"ExploredHexTiles") ||
           map.I("DetectedTileCount")<=0)return false;
        var seen=new HashSet<int>();int visible=0,detected=0;
        bool goal=false,origin=false;
        string id=army.P("ArmyGuid").Value();
        foreach(var cell in map.List("ExploredHexTiles")){
            int tile=cell.I("TileIndex");
            if(tile<0 || tile>=total || !seen.Add(tile) || cell.I("Column")!=tile%width || cell.I("Row")!=tile/width)return false;
            switch(cell.S("VisibilityState")){
                case "LiveVisible": visible++;break;
                case "Detected": detected++;break;
                case "ExploredFogged": break;
                default:return false;
            }
            if(tile==target)goal=UniqueKeys(cell) && cell.S("VisibilityState")=="Detected";
            if(tile==from)origin=UniqueKeys(cell) && cell.S("VisibilityState")=="LiveVisible" &&
                cell.P("VisibleArmyGuid").ValueKind==JsonValueKind.Number && cell.P("VisibleArmyGuid").Value()==id;
        }
        if(!origin || !goal || seen.Count!=map.I("ExploredTileCount") || visible!=map.I("VisibleTileCount") ||
           detected>map.I("DetectedTileCount") || map.I("DetectedTileCount")>visible+detected)return false;
        return body=="ERROR [PlayerPathUnavailable] "+MissingRoute+
            $" You selected maxTurns={horizon}. Own army {id} at ({from%width},{from/width}) on input F{m.I("SandboxFrame")}."+
            $" Your input map marked ({x},{y}) Detected, outside live sight."+
            $" Check range:{id}:{horizon} for visible waypoints. The missing path status does not establish a blocker or travel time. "+
            "Only you can choose a new destination or search horizon. No automatic retry.";
    }
}
