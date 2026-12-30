using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    sealed record PreviewOriginPoint(string Army,int X,int Y);
    // Only this new city-specific line needs the full route-argument contract.
    static bool OriginRequest(J a) => a.ValueKind==JsonValueKind.Object && UniqueKeys(a) &&
        PositiveId(a.S("armyId")) && PositiveId(a.S("targetCityId")) && a.I("maxTurns")>0 &&
        a.EnumerateObject().All(q=>q.Name switch {
            "armyId" or "targetCityId" or "maxTurns"=>true,
            "forcedPenultimateTile"=>a.I(q.Name)>=0,
            "acceptFriendlyAtDestination" or "acceptHostileAtDestination" or
            "oneStepBeforeDestinationMustBeStoppable" or "lastTransitionShouldNotEmbarkOrDisembark" or
            "acceptDirectTransition"=>IsReadyFlag(a,q.Name),
            _=>false
        });

    // Parse only a full extra line in the city-specific withheld response.
    // The caller still checks the entire remainder and the original body hash.
    static bool SplitOrigin(J tool,ref string body,out PreviewOriginPoint? actor)
    {
        actor=null;
        if(!body.Contains(" | Own army ",StringComparison.Ordinal))return true;
        var d=tool.P("Delivery");var a=Parse(tool.S("ArgumentsJson"));
        var lines=body.Split('\n');string id=a.P("armyId").Value();
        bool hint=lines.Length==10;
        if(lines.Length is not (9 or 10) || !OriginRequest(a) || !UniqueKeys(d) || d.I("Schema")!=1 ||
           tool.I("ProviderCallSequence")<=0 || string.IsNullOrWhiteSpace(tool.S("ToolCallId")) ||
           tool.I("VerifiedActions")!=0 || tool.P("PendingVerification").ValueKind!=JsonValueKind.False ||
           tool.P("IsEndTurnGate").ValueKind!=JsonValueKind.False ||
           !d.P("PanelAlert").Known() && tool.S("StateDiffSummary")!=FirstAlertLine(lines[0]) ||
           !lines[4].StartsWith("The city selector targets the city center. ",StringComparison.Ordinal) ||
           !lines[hint?7:6].StartsWith("[DirectEngagementPreview] Status=NotAdjacent ",StringComparison.Ordinal))return false;
        // Bind this optional, fixed read-only line to the same owned army.
        // The selector does not prove range, path, or a follow-up order.
        if(hint && lines[6]!=$"Read-only movement check for this turn: view_panel(tab=\"military\", targetId=\"range:{id}:1\"). Visible stops alone cannot confirm a route or attack.")return false;
        string prefix=FormattableString.Invariant(
            $"Input T{tool.I("Turn")} E{tool.I("EmpireIndex")} F{d.I("InputFrame")} | Own army {id} at ");
        if(!lines[5].StartsWith(prefix,StringComparison.Ordinal))return false;
        var match=Regex.Match(lines[5][prefix.Length..],
            @"\A\((0|[1-9][0-9]{0,5}),(0|[1-9][0-9]{0,5})\)\. Route remains unconfirmed\.\z",
            RegexOptions.CultureInvariant,TimeSpan.FromSeconds(1));
        if(!match.Success)return false;
        actor=new(id,int.Parse(match.Groups[1].Value,CultureInfo.InvariantCulture),
            int.Parse(match.Groups[2].Value,CultureInfo.InvariantCulture));
        if((actor.X+1L)*(actor.Y+1L)>1_000_000)return false;
        body=string.Join('\n',lines.Where((_,i)=>i!=5 && (!hint || i!=6)));
        return true;
    }

    // The native records verify the viewer's army position only. They do not
    // independently establish the destination, path visibility or adjacency.
    static string CheckOriginNative(J sample,PreviewOriginPoint p,int t,int e,int f,int width,int height)
    {
        if(width<=0 || height<=0 || (long)width*height>1_000_000 || sample.I("Tiles")!=width*height ||
           sample.I("Turn")!=t || sample.I("Frame")!=f || sample.List("Seats").Where(x=>x.I("Seat")==e)
            .Take(2).ToArray() is not [var own])return "Unbound";
        if(p.X<0 || p.Y<0 || p.X>=width || p.Y>=height)return "PositionConflict";
        int index=p.Y*width+p.X;
        foreach(string key in new[]{"ExploredMask","VisibleMask"}){
            var value=own.P(key);
            if(value.ValueKind!=JsonValueKind.String || !value.TryGetBytesFromBase64(out var bits) ||
               bits==null || bits.Length!=(width*height+7)/8 ||
               (bits[index/8] & (1<<(index%8)))==0)return "NoVisiblePosition";
        }
        var sim=own.P("Simulation");
        if(sim.I("Seat")!=e || sim.I("TravelReadback")!=1 || !PublishedAt(sim.I("Frame"),f) ||
           own.List("OwnArmies").Where(z=>z.P("Id").Value()==p.Army).Take(2).ToArray() is not [var army] ||
           sim.List("Travel").Where(z=>z.P("Id").Value()==p.Army).Take(2).ToArray() is not [var raw] ||
           raw.I("Viewer")!=e || !UniqueKeys(army) || !UniqueKeys(raw))return "MissingPosition";
        if(army.I("TileIndex")!=index || raw.I("Column")!=p.X || raw.I("Row")!=p.Y)return "PositionConflict";
        if(own.List("OwnArmies").Count(a=>a.I("TileIndex")==index)!=1 ||
            sim.List("Travel").Count(a=>a.I("Column")==p.X && a.I("Row")==p.Y)!=1)return "AmbiguousPosition";
        return "Match";
    }

    void VerifyOriginPosition(J tool,PreviewOriginPoint p)
    {
        var d=tool.P("Delivery");
        int t=tool.I("Turn"),e=tool.I("EmpireIndex"),r=tool.I("Round"),f=d.I("InputFrame");
        void Fact(string key,string result)=>CheckValue("PreviewOwnPosition",t,e,r,f,key,"same",
            result=="Match"?"same":result,result is "Match" or "PositionConflict"?null:result);
        if(Stamp(d,"InputCapturedAtUtc") is not {} at)return;
        var player=CatalogView(t,e,f,d.I("InputObservation"),at);
        int w=m.I("WorldWidth"),h=m.I("WorldHeight");
        string state=player.Status;
        if(state=="ExactView"){
            var view=player.View;var meta=view.P("Meta");var side=view.P("Military");
            bool same=meta.I("WorldWidth")==w && meta.I("WorldHeight")==h && w>0 && h>0 &&
                (long)w*h<=1_000_000 && p.X>=0 && p.X<w && p.Y>=0 && p.Y<h &&
                meta.S("GameId")==game && meta.S("LoadId")==load && meta.I("Turn")==t &&
                meta.I("EmpireIndex")==e && meta.I("SandboxFrame")==f && meta.B("IsAlive") &&
                meta.S("BridgeVersion")=="0.6.20" && meta.P("WorldSeed").ValueKind==JsonValueKind.Null &&
                HasRows(view,"UnavailableSections") && !view.List("UnavailableSections").Any() &&
                side.List("OwnArmies").Where(x=>x.P("ArmyGuid").Value()==p.Army).Take(2).ToArray() is [var actor] &&
                !side.List("OwnArmies").Any(x=>x.ValueKind!=JsonValueKind.Object ||
                    x.P("ArmyGuid").Value()!=p.Army && x.I("TileIndex")==p.Y*w+p.X) &&
                HasRows(side,"VisibleForeignArmies") && !side.List("VisibleForeignArmies").Any(x=>
                    x.ValueKind!=JsonValueKind.Object || x.P("ArmyGuid").Value()==p.Army || x.I("TileIndex")==p.Y*w+p.X) &&
                !view.P("Map").List("ExploredHexTiles").Any(x=>x.ValueKind!=JsonValueKind.Object) &&
                actor.I("OwnerEmpireIndex")==e && actor.I("TileIndex")==p.Y*w+p.X &&
                actor.I("Column")==p.X && actor.I("Row")==p.Y &&
                view.P("Map").B("HexTilesIncluded") &&
                view.P("Map").List("ExploredHexTiles").Where(z=>z.I("TileIndex")==actor.I("TileIndex") ||
                    z.P("VisibleArmyGuid").Value()==p.Army).Take(2).ToArray() is [var cell] &&
                cell.S("VisibilityState")=="LiveVisible" && cell.P("VisibleArmyGuid").Value()==p.Army &&
                cell.I("TileIndex")==actor.I("TileIndex") && cell.I("Column")==p.X && cell.I("Row")==p.Y;
            state=same?"Match":"PositionConflict";
        }
        Fact("ExactInputView",state);
        string result="NoNativeSource";
        if(referenceToken!=null){
            bool has=ReferenceAt(t,e,f,at,"PreviewOwnPosition",out var snapshot,out var basis);
            result=has && basis=="AsOf" && snapshot.S("Game")==game && snapshot.S("Load")==load && TravelVersion(snapshot)==1?
                CheckOriginNative(snapshot,p,t,e,f,w,h):basis=="AsOf"?"NoTravelChannel":basis;
        }
        Fact("OwnArmyAndSimulation",result);
    }
}
