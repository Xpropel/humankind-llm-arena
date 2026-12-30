using J=System.Text.Json.JsonElement;
using System.Text.Json;
using System.Text.RegularExpressions;
using static Source;

internal sealed partial class Trial
{
    // The origin, selection and rendered steps are checked independently of
    // later movement. A route may be ready without a movement order.
    void CheckPublishedPath(J tool,string body,string? delivery)
    {
        if(tool.S("ToolName")!="map_route" || !tool.B("Succeeded"))return;
        int turn=tool.I("Turn"),viewer=tool.I("EmpireIndex"),round=tool.I("Round");
        var trace=tool.P("Delivery");int frame=trace.I("InputFrame");
        var page=trace.P("Route");
        void Report(string name,bool valid,string? reason=null)=>CheckValue("RouteToPlayer",turn,viewer,round,frame,
            name,"bound",valid?"bound":"different",reason);
        if(delivery!=null){Report("Receipt",false,delivery);return;}
        string? answer=RouteReadCore(tool,body);
        if(answer==null){Report("AlertBoundary",false);return;}
        if(trace.P("RouteAlert").Known())Report("AlertBoundary",true);
        if(!page.Known()){
            Report("Receipt",false,"NoPreviewEvidence");return;
        }
        string json=tool.S("ArgumentsJson");
        var args=Parse(json);
        bool scope=UniqueKeys(args) && frame>=0 && frame==trace.I("ReturnedFrame") && VerifiedBody(trace,body)==body &&
            page.S("Scope")==Digest(Digest(game)+Digest(load)) && page.I("Turn")==turn && page.I("Viewer")==viewer &&
            page.I("Frame")==frame && page.S("ArgumentsSha256")==Digest(json);
        Report("Scope",scope);if(!scope)return;
        Report("PublishedSteps",PublishedPath(page,args,answer));
    }

    static bool PublishedPath(J page,J args,string body)
    {
        int w=page.I("Width"),h=page.I("Height"),from=page.I("Origin"),dest=page.I("Destination");
        int horizon=page.I("Horizon"),t=page.I("Turn");
        string actor=page.P("Army").Value(),state=page.S("State");
        if(w<1 || h<1 || t<1 || (long)w*h>1_000_000 || from<0 || from>=w*h || dest<0 || dest>=w*h || from==dest ||
            horizon<=0 || horizon!=args.I("maxTurns") || !PositiveId(actor) || actor!=args.P("armyId").Value() ||
            args.I("x")!=dest%w || args.I("y")!=dest/w || !HasRows(page,"Steps") ||
            !IsReadyFlag(page,"AStar") || !IsReadyFlag(page,"Direct") || page.B("AStar") && page.B("Direct"))return false;
        string left=$"({from%w},{from/w})",right=$"({dest%w},{dest/w})";
        string selection=$"Army {actor} · {left} → {right}";
        var lines=body.Split('\n').Select(x=>x.TrimEnd('\r')).ToArray();
        var printed=lines.Where(x=>x.StartsWith("- T",StringComparison.Ordinal) &&
            Regex.IsMatch(x,@"^- T[+-]?\d+ \(",RegexOptions.CultureInvariant,TimeSpan.FromSeconds(1))).ToArray();
        var steps=page.List("Steps").ToArray();
        if(steps.Length!=printed.Length || steps.Length>8192)return false;
        if(state=="NoDisclosedPath"){
            string withheld=$"No confirmable LiveVisible route for Army {actor} {left} → {right} (no steps or path status were disclosed). No order sent.";
            return steps.Length==0 && !page.B("AStar") && !page.B("Direct") && !page.P("Via").Known() &&
                lines[0]==withheld && lines.Count(l=>l.StartsWith("No confirmable ",StringComparison.Ordinal))==1 &&
                !body.Contains("returned 0 steps",StringComparison.OrdinalIgnoreCase) &&
                !body.Contains("path status Fail",StringComparison.OrdinalIgnoreCase) &&
                !body.Contains("arrival turn index",StringComparison.Ordinal);
        }
        if(lines.Count(x=>x=="## "+selection)!=1 || lines.Count(x=>x.StartsWith("## Army ",StringComparison.Ordinal))!=1)return false;
        string quote=$"Player path status {(state=="Confirmed"?"Success":"Fail")}. Search horizon {horizon} turn(s).";
        if(lines.Count(x=>x==quote)!=1)return false;
        if(state=="Fail")return steps.Length==0 && !page.P("Via").Known() && body.Contains("No complete route confirmed. No order sent.") &&
            !body.Contains("arrival turn index",StringComparison.Ordinal);
        if(state!="Confirmed" || steps.Length==0 || steps[^1].I("Tile")!=dest)return false;
        int via=page.I("Via");
        if(page.P("Via").Known() && (via<0 || args.I("forcedPenultimateTile")!=via ||
            (steps.Length==1 ? via!=from || page.B("Direct") : steps[^2].I("Tile")!=via)) ||
            !page.P("Via").Known() && args.P("forcedPenultimateTile").Known())return false;
        if(via>=0 && steps.Length==1 && (!UniqueKeys(page) || lines.Any(s=>
            s.StartsWith("A* result ",StringComparison.Ordinal) || s.Contains("Projected arrival T",StringComparison.Ordinal))))return false;
        // Only a real A* prefix and its appended step can establish the two cost units.
        bool joined=via>=0 && steps.Length>=2 && steps[^2].I("Index")==steps[^1].I("Index");
        int index=1;
        for(int i=0;i<steps.Length;i++){
            var leg=steps[i];
            int tile=leg.I("Tile"),turn=leg.I("Index");
            if(tile<0 || tile>=w*h || turn<index || !IsReadyFlag(leg,"NativeScale"))return false;
            index=turn;
            string value="cost unknown";
            if(leg.P("Cost").D() is decimal cost){
                string amount=Number(cost);
                bool specific=leg.B("NativeScale");
                bool raw=page.B("Direct") && via<0 && steps.Length==1 ||
                    page.B("AStar") && joined && i==steps.Length-1;
                bool ratio=page.B("AStar") && (via<0 || joined);
                value=raw && specific?"transition cost before speed scaling "+amount:
                    ratio && specific?"movement ratio "+amount:"native cost "+amount+" (unit unknown)";
            }else if(leg.B("NativeScale") || leg.P("Cost").ValueKind!=JsonValueKind.Null)return false;
            string marker=$"- T{turn} ({tile%w},{tile/w}) · {value} · ";
            if(!printed[i].StartsWith(marker,StringComparison.Ordinal) || printed[i].Length<=marker.Length ||
                Digest(printed[i][marker.Length..])!=leg.S("FlagsDigest"))return false;
        }
        if(lines.Count(x=>x.StartsWith($"Steps {steps.Length} · arrival turn index {index}. ",StringComparison.Ordinal))!=1)return false;
        if(page.B("AStar") && via<0 && (long)t+index-1<=int.MaxValue){
            int first=steps[0].I("Index");
            string later=first>1?$" No step is shown for T{t}. First projected step T{(long)t+first-1}.":"";
            string limit=index>horizon?$" The final index exceeds maxTurns={horizon}.":"";
            string expected=$"Step T1 is the current game turn ({t}).{later} Projected arrival T{(long)t+index-1}.{limit} "+
                "This preview sends no order. Check the army's actual position after moving.";
            if(lines.Count(x=>x==expected)!=1 || lines.Count(x=>x.Contains("Projected arrival T"))!=1)return false;
        }
        return true;
    }
}
