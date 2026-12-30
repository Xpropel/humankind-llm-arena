using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    // Keep one observation per map_route invocation. Never substitute this
    // table for a route, its native solver result, or a movement outcome.
    readonly List<string> routeReceiptTypes=[];
    object RouteReceiptSummary()=>new{
        Tools=routeReceiptTypes.Count,
        Classes=routeReceiptTypes.GroupBy(v=>v).ToDictionary(g=>g.Key,g=>g.Count())
    };
    void RecordRouteType(J tool,string body,string? delivery,int fromCheck)
    {
        if(tool.S("ToolName")!="map_route" || !tool.B("Succeeded"))return;
        int turn=tool.I("Turn"),seat=tool.I("EmpireIndex"),frame=tool.P("Delivery").I("InputFrame");
        var evidence=checks.Skip(fromCheck).Where(c=>c.Stage is "RouteToPlayer" or "RouteInput").ToArray();
        J native=default;
        if(revisions.TryGetValue((turn,frame),out var group)){
            int index=RevisionFor(group,Stamp(tool.P("Delivery"),"InputCapturedAtUtc"));
            if(index>=0 && group[index].List("Seats").Where(s=>s.I("Seat")==seat).Take(2).ToArray() is [var paired])native=paired;
        }
        string state=RouteType(tool,body,delivery,evidence,native,m.I("WorldWidth"),m.I("WorldHeight"));
        routeReceiptTypes.Add(state);
    }
    const string RangeNotice="Read-only check for visible stops at your chosen horizon: ";
    static string RouteRangeHint(string actor,int horizon)=>RangeNotice+
        $"view_panel(tab=\"military\", targetId=\"range:{actor}:{horizon}\")."+
        " Range does not confirm a route to the target or permission to establish an outpost.";
    static string RouteType(J tool,string body,string? delivery,Check[] facts,J seat,int width,int height)
    {
        var d=tool.P("Delivery");var route=d.P("Route");
        int t=tool.I("Turn"),who=tool.I("EmpireIndex"),r=tool.I("Round"),f=d.I("InputFrame");
        if(delivery is "Pending" or "LastBatch" or "TurnClosed" or "WakeBoundary" or "RetiredView")return delivery;
        if(delivery!=null || d.I("ReturnedFrame")!=f || f<0 || VerifiedBody(d,body)!=body ||
           tool.S("ToolName")!="map_route" || !tool.B("Succeeded") || tool.I("OrderRows")!=0 ||
           !UniqueKeys(d) || t<1 || who<0 || r<1)return "UnboundDelivery";
        if(facts.Any(c=>c.Turn!=t || c.Seat!=who || c.Round!=r || c.Frame!=f) ||
            !facts.Any(c=>c.Stage=="RouteInput") || facts.Any(c=>c.Stage=="RouteInput" && c.Status!="Match") ||
            seat.I("Seat")!=who || width<=0 || height<=0 || (long)width*height>1_000_000)return "UnboundInput";
        bool Fact(string stage,string key,string status="Match")=>
            facts.Count(c=>c.Stage==stage && c.Key==key && c.Status==status)==1;
        bool HasInput(params string[] keys)=>keys.All(k=>Fact("RouteInput","map_route."+k));
        var args=Parse(tool.S("ArgumentsJson"));string actor=args.P("armyId").Value();
        int x=args.I("x"),y=args.I("y"),horizon=args.I("maxTurns");
        if(x<0 || x>=width || y<0 || y>=height || horizon<=0 || !UniqueKeys(args) || !PositiveId(actor) ||
            seat.List("OwnArmies").Where(a=>a.P("Id").Value()==actor).ToArray() is not [var own])return "UnboundInput";
        int target=width*y+x,origin=own.I("TileIndex");
        if(origin<0 || origin>=width*height || seat.P("ExploredMask").ValueKind!=JsonValueKind.String ||
            seat.P("VisibleMask").ValueKind!=JsonValueKind.String ||
            !seat.P("ExploredMask").TryGetBytesFromBase64(out var explored) || explored==null ||
            !seat.P("VisibleMask").TryGetBytesFromBase64(out var visible) || visible==null ||
            visible.Length!=(width*height+7)/8 || visible.Length!=explored.Length)return "UnboundInput";
        bool Bit(byte[] mask,int k)=>(mask[k/8] & (1<<(k%8)))!=0;
        for(int i=0;i<visible.Length;i++)if((visible[i]&~explored[i])!=0)return "UnboundInput";
        if(Enumerable.Range(width*height,visible.Length*8-width*height).Any(k=>Bit(explored,k)))return "UnboundInput";
        bool live=Bit(visible,target),known=Bit(explored,target);
        if(RouteReadCore(tool,body) is not string answer ||
           d.P("RouteAlert").Known() && !Fact("RouteToPlayer","AlertBoundary"))return "UnboundDelivery";
        body=answer;
        string[] lines=body.Replace("\r\n","\n").Split('\n');
        var hints=lines.Where(s=>s.Contains(RangeNotice,StringComparison.Ordinal)).ToArray();
        if(hints.Length>1 || hints.Length==1 && hints[0]!=RouteRangeHint(actor,horizon))return "RangeHintConflict";
        string first=lines[0];
        bool old=first.Contains("returned 0 steps/Fail",StringComparison.Ordinal);
        bool claimsPath=body.Contains("Player path status ",StringComparison.OrdinalIgnoreCase) ||
            body.Contains("arrival turn index",StringComparison.OrdinalIgnoreCase) ||
            body.Contains("Projected arrival T",StringComparison.OrdinalIgnoreCase) ||
            lines.Any(l=>l.StartsWith("- T",StringComparison.Ordinal));
        if(route.Known()){
            if(!Fact("RouteToPlayer","Scope") || route.I("Width")!=width || route.I("Height")!=height ||
                route.I("Origin")!=origin || route.I("Destination")!=target || !live || !known ||
                route.P("Army").Value()!=actor || route.I("Horizon")!=horizon ||
                !HasInput("Army","Origin","RequestedTarget"))return "UnboundInput";
            if(route.S("State")=="NoDisclosedPath" && old && HasInput("DisclosesSteps"))
                return "UnsupportedFailureWording";
            if(!Fact("RouteToPlayer","PublishedSteps"))return "PublicationConflict";
            if(route.S("State")=="Confirmed" && HasInput("VisiblePath","PathEnd","StepOrder","StepCount","Horizon"))
                return "ConfirmedSteps";
            if(route.S("State")=="NoDisclosedPath" && HasInput("DisclosesSteps") && !claimsPath)
                return "VisibleNoVerdict";
            if(route.S("State")=="Fail" && HasInput("DisclosesSteps"))return "ExplicitFail";
            return "PublicationConflict";
        }
        if(!Fact("RouteToPlayer","Receipt","NoPreviewEvidence"))return "UnboundDelivery";
        if(first=="Route withheld outside live sight. No current step cost, position or blocker is available." &&
            !live && !known && HasInput("DisclosesSteps") && lines.Length==1)return "UnseenNoDetails";
        if(first.StartsWith("Route withheld outside live sight. Your explored map shows ",StringComparison.Ordinal) &&
            !live && known && HasInput("DisclosesSteps","ExploredFog","Army","RequestedTarget","TerrainBinding",
                "Terrain","TerrainOnly") && lines.Length==1+hints.Length && !claimsPath)return "ExploredTerrainOnly";
        if(HasInput("Stationary","Army","Origin","RequestedTarget") && origin==target)return "AtOrigin";
        if(old && HasInput("Army","Origin","RequestedTarget","DisclosesSteps"))return "UnsupportedFailureWording";
        if(d.P("Route").ValueKind==JsonValueKind.Undefined && live && known &&
            HasInput("Army","Origin","RequestedTarget","VisiblePath","PathEnd","StepOrder","StepCount","Horizon"))
            return "LegacyStepsNoRouteRecord";
        return "NeedsReview";
    }
}
