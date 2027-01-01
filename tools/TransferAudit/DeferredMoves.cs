using J=System.Text.Json.JsonElement;
using System.Text.Json;
using System.Text.RegularExpressions;
using static Source;

internal sealed partial class Trial
{
    sealed record ArmyOpening(int Frame,int Width,int Height,string ViewHash,ArmyEnd[] Rows,J[] Published);
    sealed record ArmyEnd(string Id,int Viewer,int Tile,int X,int Y,int To,bool? Moving);
    readonly Dictionary<(int Turn,int Seat),ArmyOpening> armyOpenings=[];
    static ArmyEnd ArmyMark(J row)=>new(row.P("ArmyGuid").Value(),row.I("OwnerEmpireIndex"),
        row.I("TileIndex"),row.I("Column"),row.I("Row"),row.I("GoToDestinationTileIndex"),
        IsReadyFlag(row.P("OwnCondition"),"HasGoToAction")?row.At("OwnCondition.HasGoToAction").ValueKind==JsonValueKind.True:null);
    void NoteArmyOpening(J view,int t,int seat,int frame,string hash)
    {
        var side=view.P("Military");
        if(!HasRows(side,"OwnArmies"))return;
        // Cloning a child of an already cloned view can keep the whole document alive.
        // Detach the array once, preserving the exact JSON for every published row.
        var roster=side.P("OwnArmies");
        var published=roster.GetArrayLength()==0?Array.Empty<J>():Parse(roster.GetRawText()).EnumerateArray().ToArray();
        armyOpenings.Add((t,seat),new(frame,view.P("Meta").I("WorldWidth"),view.P("Meta").I("WorldHeight"),
            hash,published.Select(ArmyMark).ToArray(),published));
    }
    static bool KnownPosition(ArmyEnd row,int width,int height,int seat)=>width>0 && height>0 && seat>=0 &&
        PositiveId(row.Id) && row.Viewer==seat && row.X>=0 && row.Y>=0 && row.X<width && row.Y<height &&
        row.Tile==(long)row.Y*width+row.X;

    static bool RouteRecorded(J first,J now,int target,int seat,int width,int height)
    {
        var left=ArmyMark(first);var right=ArmyMark(now);
        return target>=0 && target<(long)width*height && left.Id==right.Id && KnownPosition(left,width,height,seat) &&
            KnownPosition(right,width,height,seat) && right.Moving==true && right.To==target && right.Tile!=target &&
            (left.Tile!=right.Tile || left.To!=target);
    }

    static bool DeferredMessage(string body,J prior,J now,int width,int height,int seat,int tile)
    {
        if(!RouteRecorded(prior,now,tile,seat,width,height))return false;
        var row=ArmyMark(now);
        string at=$"({row.X},{row.Y})",to=$"({tile%width},{tile/width})";
        if(now.I("TerritoryIndex")<0)return false;
        string prefix=$"Army `{row.Id}` ";
        string value=body.StartsWith("SUCCESS: ",StringComparison.Ordinal)?body[9..]:body;
        if(!value.StartsWith(prefix,StringComparison.Ordinal))return false;
        string here=$"`{at}` in Terr#{now.I("TerritoryIndex")}";
        int old=prior.I("GoToDestinationTileIndex");
        bool Once(string token)=>value.Split(token,StringSplitOptions.None).Length==2;
        // The sea warning's two template references name the issuing army.
        // Their presence does not establish a measured March or SeaForecast.
        string head=value.Split('\n')[0].TrimEnd('\r');
        if(head.Contains(SeaHeader,StringComparison.Ordinal)){
            string advice=$"). Preview the route with `map_route(armyId=\"{row.Id}\", x={tile%width}, y={tile/width}, maxTurns=<positive integer>)`. "+
                $"A preview sends no order. To request cancellation use `army_upkeep(op=\"cancel_move\", armyId=\"{row.Id}\")`.]**";
            if(!now.B("CanLostAtSea") || !Once(SeaHeader) || !head.Contains(SeaHeader+" Active `MultiTurnGoTo="+to+"` crosses ",StringComparison.Ordinal) ||
               !head.EndsWith(advice,StringComparison.Ordinal))return false;
            head=head[..^advice.Length];
        }
        // A current deep-water cell can also carry one cancellation example.
        if(head.Contains("armyId=",StringComparison.Ordinal)){
            int turns=now.I("TurnsBeforeDyingInDeepWater");
            string timer=turns is >0 and <int.MaxValue?$" (`DeepWaterTurnsLeft={turns}`)":"";
            string next=now.At("OwnCondition.CanFurtherGoToAction").ValueKind switch{
                JsonValueKind.True=>"Continuation available now.",JsonValueKind.False=>"Continuation unavailable now.",
                _=>"Current continuation unknown."
            };
            string tag=$", **ON_DEEP_WATER (`AtHighSea`)**, CanLostAtSea=`True`{timer} [Active `MultiTurnGoTo`. {next} "+
                $"Movement may spend refreshed MP. Check at turn start. To stop this route use `army_upkeep(op=\"cancel_move\", armyId=\"{row.Id}\")`.]";
            if(!now.B("IsOnWater") || !now.B("CanLostAtSea") || now.B("IsLostAtSea") || !Once(tag) ||
               !head.Contains(tag,StringComparison.Ordinal))return false;
            head=head.Replace(tag,"",StringComparison.Ordinal);
        }
        if(prior.I("TileIndex")!=row.Tile && (!Once("Destination (") || !Once("MultiTurnGoTo=`")) ||
           !Once("Army `") || value.Contains("Own routes F",StringComparison.Ordinal) ||
           Regex.IsMatch(head.Replace("for army "+row.Id+" (","(",StringComparison.Ordinal),
               @"\b[Aa]rmy(?:Id=| +[0-9])",RegexOptions.CultureInvariant,TimeSpan.FromSeconds(1)) ||
           new[]{"destination reached.","route ended.","arrived","arrival confirmed","arrival is confirmed","no active route","stopped short"}
               .Any(q=>value.Contains(q,StringComparison.OrdinalIgnoreCase)) ||
           value.Split('\n').Any(l=>l.Contains("Observed army ",StringComparison.Ordinal) &&
             !l.StartsWith($"Observed army {row.Id} positions in T",StringComparison.Ordinal)))return false;
        string hereBound=Regex.Escape(here)+@"(?=[ )\.,]|$)";
        if(prior.I("TileIndex")!=row.Tile)
            return value.StartsWith(prefix+"now at "+here+" ",StringComparison.Ordinal) &&
                Once("MultiTurnGoTo=`"+to+"`") && Once("Destination "+to+" remains active. Arrival is unconfirmed.");
        if(old>=(long)width*height)return false;
        string select=old<0?$"queued `MultiTurnGoTo={to}`":
            $"redirected `MultiTurnGoTo` from `({old%width},{old/width})` -> `{to}`";
        bool historical=value.StartsWith(prefix+select+" for next turn (`0` hexes moved this turn",StringComparison.Ordinal);
        bool current=value.StartsWith(prefix+select+". No displacement observed for this order. Current MP=",StringComparison.Ordinal) &&
            Once("Arrival is unconfirmed. Check the army next turn.");
        return (historical || current) && Once("Army remains at ") &&
            Regex.IsMatch(value,"Army remains at "+hereBound,RegexOptions.CultureInvariant,TimeSpan.FromSeconds(1)) &&
            !value.Contains("now at ",StringComparison.Ordinal);
    }

    // An intervention is a later selection, not evidence that it succeeded.
    // Null blocks linkage without assigning an ambiguous group to this army.
    static bool? DeferredIntervention(IEnumerable<J> following,int turn,int seat,string army)
    {
        static string[] Tokens(J value)
        {
            if(value.ValueKind==JsonValueKind.String)return value.GetString()!.Split(',');
            if(value.ValueKind!=JsonValueKind.Array || value.GetArrayLength()==0)return [];
            var kind=value[0].ValueKind;
            if(kind is not (JsonValueKind.Number or JsonValueKind.String) ||
               value.EnumerateArray().Any(x=>x.ValueKind!=kind))return [];
            // Keep exact decimal spelling, including UInt64 IDs beyond double precision.
            return value.EnumerateArray().Select(x=>kind==JsonValueKind.Number?x.GetRawText():x.GetString()!).ToArray();
        }
        static bool Origin(string value)=>int.TryParse(value,System.Globalization.NumberStyles.None,
            System.Globalization.CultureInfo.InvariantCulture,out int n) && n>=0 &&
            n.ToString(System.Globalization.CultureInfo.InvariantCulture)==value;

        bool? found=false;
        foreach(var later in following){
            if(later.I("EmpireIndex")!=seat || later.I("Turn")!=turn ||
               later.S("Outcome") is not ("Applied" or "PendingOrUnverified"))continue;
            var p=later.P("Parameters");
            if(new[]{"armyGuid","attackerArmyGuid","sourceArmyGuid","targetArmyGuid"}.Any(k=>p.P(k).Value()==army))
                return true;
            bool action=later.S("ActionType")=="further_actions",order=later.S("OrderType")=="OrderFurtherActions";
            var group=p.P("armyIds");
            if(!action && !order && group.ValueKind==JsonValueKind.Undefined)continue;
            if(!action || !order || !UniqueKeys(later) || !PositiveId(army)){found=null;continue;}
            var ids=Tokens(group);
            if(ids.Length==0 || !UniquePositive(ids)){found=null;continue;}
            if(ids.Contains(army,StringComparer.Ordinal))return true;
            // A truncated list of other armies cannot clear an earlier uncertainty.
            var origins=Tokens(p.P("origins"));
            if(p.EnumerateObject().Count()!=2 || origins.Length!=ids.Length || !origins.All(Origin))found=null;
        }
        return found;
    }

    object DeferredMoves()
    {
        var report=new List<object>();
        var pending=outcomes.Where(x=>x.Action=="move_army" && x.State=="InTransit").ToArray();
        foreach(var x in pending){
            var at=tools.Where(t=>t.I("Turn")==x.Turn && t.I("EmpireIndex")==x.Seat && t.I("Round")==x.Round &&
                t.I("ProviderCallSequence")==x.Sequence && t.S("ToolName")==x.Tool).ToArray();
            var pairs=orders.Where(r=>r.I("Turn")==x.Turn && r.I("EmpireIndex")==x.Seat && r.S("ActionType")==x.Action &&
                r.I("Round")==x.Round && at.Count(tool=>tool.S("ReceiptId")==r.S("ReceiptId"))==1 &&
                views.Count(k=>k.I("Turn")==x.Turn && k.I("Seat")==x.Seat && k.S("ActionId")==r.S("ActionId") &&
                    k.S("Stage")=="post_settle" && k.I("SandboxFrame")==x.Frame)==1).ToArray();
            if(pairs is not [var order] || x.Acknowledged!="Match" || !SuccessfulOrder(order) ||
                !int.TryParse(order.At("Parameters.tileIndex").Value(),out var requested)){
                report.Add(new{x.Turn,x.Seat,x.Round,x.Frame,Status="UnboundOrder"});continue;
            }
            string id=order.At("Parameters.armyGuid").Value();
            bool? intervening=DeferredIntervention(orders.SkipWhile(r=>!r.Equals(order)).Skip(1),x.Turn,x.Seat,id);
            string status=live?"WaitingForNextOpening":"NoNextOpening";
            bool? same=null;OpeningJourney? journey=null;LaterReissue? reissue=null;
            int? observedTile=null;bool? currentRoute=null;
            bool later=armyOpenings.TryGetValue((x.Turn+1,x.Seat),out var start);
            if(later && start!=null){
                var active=start.Rows.Where(a=>a.Id==id).ToArray();
                if(active is [var own] && KnownPosition(own,start.Width,start.Height,x.Seat) &&
                    requested>=0 && requested<(long)start.Width*start.Height && start.Frame>x.Frame){
                    observedTile=own.Tile;currentRoute=own.Moving.HasValue?own.Moving==true && own.To==requested:null;
                    status=intervening==true?"InterveningOrder":intervening==null?"UnboundContinuationGroup":
                        own.Tile==requested?"AtRequestedTile":currentRoute==true?"RouteStillActive":"ElsewhereOrRouteChanged";
                    if(directByView.TryGetValue(start.ViewHash,out var proof) && proof.Frame==start.Frame &&
                        proof.Turn==x.Turn+1 && proof.Viewer==x.Seat && proof.Width==start.Width && proof.Height==start.Height){
                        var native=Identified(proof.Actual,"Armies",id);
                        if(native.Known())same=TileOf(native,proof)==own.Tile;
                        if(intervening==false){
                            journey=AtNextOpening(x,id,requested,start,proof);
                            reissue=ReissuedTarget(x,order,id,requested,start,journey);
                        }
                    }
                }else status=active.Length==0?"ArmyNotPublished":"UnboundOpening";
            }
            report.Add(new{x.Turn,x.Seat,x.Round,x.Frame,Army=id,RequestedTile=requested,Immediate="InTransit",
                SpecificReceipt=FullyReturned(x) || DetailedNext(x),Intervening=intervening,NextFrame=start?.Frame,
                OperatorFollowup=later || intervening!=false?null:AfterSegment(x,id,requested),
                NextViewSha256=start?.ViewHash,NextTile=observedTile,SameRoute=currentRoute,SameSimulationPosition=same,OpeningJourney=journey,Reissue=reissue,Status=status});
        }
        return new{Scope="Next player opening and operator readings are separate. A later position cannot prove immediate arrival or causal attribution.",Count=pending.Length,Rows=report};
    }
}
