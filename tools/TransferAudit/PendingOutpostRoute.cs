using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    sealed record TravelToSite(J Order,J Response,J Tool,string Body,string? Delivery);
    sealed record ActiveSiteRoute(string Army,int Target,int Previous,int From,int At,string[] Units,string Reply,J LastActor);
    readonly List<TravelToSite> unsatisfiedSites=[];
    readonly List<object> siteJourneyRows=[];

    static string[] Travellers149(J side)=>side.List("Units").Select(z=>z.P("UnitGuid").Value()).Order().ToArray();
    static J Participant149(J view,string id)=>view.P("Military").List("OwnArmies")
        .Where(z=>z.P("ArmyGuid").Value()==id).Take(2).ToArray() is [var row]?row:default;

    static ActiveSiteRoute? SiteRoute(ActionWitness w)
    {
        var p=w.Parameters;var q=w.Args;var a=w.Before.P("Meta");var b=w.After.P("Meta");
        string id=p.S("armyGuid");int width=a.I("WorldWidth"),height=a.I("WorldHeight");
        if(w.Kind!="goto_and_settle" || w.Order!="OrderGoToAndSettle" || !SuccessfulOrder(w.Primary) ||
            w.Primary.S("ActionType")!=w.Kind || w.Primary.S("OrderType")!=w.Order || w.Primary.I("OutcomeKind")!=2 ||
            !PositiveId(id) || q.P("armyId").Value()!=id || q.S("mode")!="move" || !WholeObject(p,4) || !WholeObject(q,6) ||
            q.I("maxTurns")<1 || q.I("maxTurns").ToString()!=p.S("maxTurns") ||
            q.P("convertIntoCity").ValueKind!=JsonValueKind.False || p.S("convertIntoCity")!="false" ||
            width<=0 || height<=0 || width*(long)height>int.MaxValue || q.I("x")<0 || q.I("y")<0 ||
            q.I("x")>=width || q.I("y")>=height || a.I("SandboxFrame")<0 || b.I("SandboxFrame")!=w.Frame ||
            a.I("SandboxFrame")>=w.Frame || a.I("SeatObservationSequence")<1 || a.I("SeatObservationSequence")>=b.I("SeatObservationSequence") ||
            a.P("CapturedAtUtc") is not {ValueKind:JsonValueKind.String} one || !one.TryGetDateTimeOffset(out var firstAt) ||
            b.P("CapturedAtUtc") is not {ValueKind:JsonValueKind.String} two || !two.TryGetDateTimeOffset(out var lastAt) || lastAt<=firstAt ||
            a.S("GameId")=="" || a.S("GameId")!=b.S("GameId") || a.S("LoadId")=="" || a.S("LoadId")!=b.S("LoadId"))return null;
        int target=q.I("y")*width+q.I("x");
        if(p.S("tileIndex")!=target.ToString())return null;
        var prior=Participant149(w.Before,id);var current=Participant149(w.After,id);
        if(!prior.Known() || !current.Known() || !RouteRecorded(prior,current,target,w.Seat,width,height))return null;
        var units=Travellers149(prior);
        if(units.Length<1 || !UniquePositive(units) || !units.SequenceEqual(Travellers149(current)))return null;
        string Position(J view,J army){
            var meta=view.P("Meta");int tile=army.I("TileIndex");
            if(meta.I("WorldWidth")!=width || meta.I("WorldHeight")!=height || !meta.B("IsAlive") ||
                meta.I("Turn")!=w.T || meta.I("EmpireIndex")!=w.Seat || meta.P("WorldSeed").Known() ||
                !HasRows(view,"UnavailableSections") || view.List("UnavailableSections").Any() ||
                !HasRows(view,"Settlements") || view.List("Settlements").Any(s=>s.I("TileIndex")<0 || s.I("TileIndex")==target) ||
                army.At("OwnCondition.IsLockedByBattle").ValueKind!=JsonValueKind.False || army.B("IsAutoExplore") ||
                !army.P("OwnCondition").B("OwnRosterVerified") || army.I("UnitsTotalCount")!=units.Length ||
                army.P("MovementSpeed").D() is not decimal speed || speed<=0 || speed>int.MaxValue ||
                view.P("Military").List("OwnArmies").Any(other=>other.P("ArmyGuid").Value()!=id && Travellers149(other).Intersect(units).Any()))return "";
            decimal slowest=1;
            foreach(var u in army.List("Units")){
                if(u.P("MovementRatioExact").D() is not decimal ratio || ratio<0 || ratio>1 ||
                    u.P("MovementRatio").ValueKind!=JsonValueKind.Number || !u.P("MovementRatio").TryGetSingle(out var shown) ||
                    shown!=(float)ratio)return "";
                slowest=Math.Min(slowest,ratio);
            }
            return $"F{meta.I("SandboxFrame")} ({tile%width},{tile/width}) MP {Number(slowest*speed)}/{Number(speed)}";
        }
        string left=Position(w.Before,prior),right=Position(w.After,current);
        if(left=="" || right=="" || !IsReadyFlag(prior.P("OwnCondition"),"HasGoToAction") ||
            !IsReadyFlag(current.P("OwnCondition"),"CanFurtherGoToAction"))return null;
        int earlier=prior.I("GoToDestinationTileIndex");
        bool active=prior.P("OwnCondition").B("HasGoToAction");
        if(active?(earlier<0 || earlier==target || earlier>=width*height):prior.P("GoToDestinationTileIndex").ValueKind!=JsonValueKind.Null)return null;
        string selected=active?"New target":"Target";
        string resume=current.P("OwnCondition").B("CanFurtherGoToAction")?"available":"unavailable";
        string note=$"WARNING [PendingOrUnverified] [RouteCommittedInTransit] Army {id} has a route to tile {target}. "+
            $"Arrival and settlement remain unconfirmed. Check progress before another order. Observed {left} -> {right}. "+
            $"{selected} ({target%width},{target/width}) remains active. Route continuation currently {resume}.";
        return new(id,target,earlier,prior.I("TileIndex"),current.I("TileIndex"),units,note,current);
    }

    static bool RouteToSiteReadback(ActionWitness w,ActiveSiteRoute edge,SimulationWitness a,SimulationWitness b)
    {
        if(!WitnessPair(a,b,w.T,w.Seat,w.Before.P("Meta").I("SandboxFrame"),w.Frame) ||
            a.Width!=w.Before.P("Meta").I("WorldWidth") || a.Height!=w.Before.P("Meta").I("WorldHeight"))return false;
        var from=Participant149(w.Before,edge.Army);
        if(IndependentRoute(a.Actual,b.Actual,from,edge.LastActor,edge.Army,w.Seat,a.Width,a.Height,edge.Target)!="ConfirmedRouteOnly")return false;
        foreach(var pair in new[]{(s:a,actor:from),(s:b,actor:edge.LastActor)}){
            var s=pair.s;var raw=s.Actual;var own=Identified(raw,"Armies",edge.Army);var route=Identified(raw,"Travel",edge.Army);
            if(raw.I("EconomicReadback")!=1 || !HasRows(raw,"Settlements") ||
                raw.List("Settlements").Any(k=>TileOf(k,s)<0 || TileOf(k,s)==edge.Target) ||
                TileOf(own,s)!=pair.actor.I("TileIndex") ||
                !own.List("Units").Select(z=>z.Value()).Order().SequenceEqual(edge.Units) ||
                !route.List("Units").Select(z=>z.P("Id").Value()).Order().SequenceEqual(edge.Units))return false;
            foreach(var unit in route.List("Units")){
                var member=pair.actor.List("Units").Single(u=>u.P("UnitGuid").Value()==unit.P("Id").Value());
                if(NativeDecimal(unit.P("Movement"),s.Scale)!=member.P("MovementRatioExact").D())return false;
            }
        }
        return true;
    }
    void RetainSiteRoute(J tool,J a,J result,string body,string? delivery)
    {
        if(a.S("Outcome")=="PendingOrUnverified" && a.S("ActionType")=="goto_and_settle" &&
            a.S("OrderType")=="OrderGoToAndSettle" && tool.S("ToolName")=="found_outpost")
            unsatisfiedSites.Add(new(a,result,tool,body,delivery));
    }

    // Link only a unique pending action to its existing attempt and tool
    // evidence. A pending echo is not a failed warning or a completed site.
    sealed record SiteRouteTrace(int Round,int Phase,string ActionSha,string ReceiptSha,
        string ToolReturn,string WarningStatus);
    SiteRouteTrace? TraceSiteWarning(TravelToSite row,bool returned)
    {
        var a=row.Order;var tool=row.Tool;int phase=a.I("SubPhaseIndex");
        string id=a.S("ActionId");
        if(!AttemptIds(a,tool,phase,0,1) || a.S("Outcome")!="PendingOrUnverified" ||
            a.S("ActionType")!="goto_and_settle" || tool.S("ToolName")!="found_outpost" ||
            orders.Count(x=>x.I("Turn")==a.I("Turn") && x.I("EmpireIndex")==a.I("EmpireIndex") &&
                x.S("ActionId")==id)!=1 || !attemptLinks.TryGetValue(a,out var links) ||
            links is not [var link] || link.Call!=tool.I("ProviderCallSequence") || link.Slot!=0 ||
            link.Count!=1 || link.Digest!=Digest(tool.S("ReceiptId")) ||
            link.State!=AttemptReturn(tool.P("Delivery"),row.Body,row.Delivery))return null;
        string warning=link.State=="ExactToolBody" ? returned?"Match":"DetailUnverified" : link.State;
        return new(a.I("Round"),phase,Digest(id),link.Digest,link.State,warning);
    }

    // New guidance is a receipt for the existing pending movement only.
    // In particular, no status name in the guidance establishes a new site.
    static bool SiteWarningBody(ActionWitness w,J tool,ActiveSiteRoute edge)
    {
        var proof=tool.P("Delivery");
        if(w.Delivery!=null || proof.I("BodyChars")!=w.Body.Length || !Digest(w.Body).Same(proof.S("BodySha256")))return false;
        string main=w.Primary.S("VerificationMessage");
        if(w.Body.TrimEnd('\r','\n')==edge.Reply)
            return !main.Contains("Do not repeat found_outpost while this route is active.",StringComparison.Ordinal);
        var m=w.After.P("Meta");int width=m.I("WorldWidth");string id=w.Primary.S("ActionId");
        if(width<=0 || id=="" || tool.S("ToolCallId")!=id || tool.S("ToolName")!="found_outpost" ||
           tool.I("Turn")!=w.T || tool.I("EmpireIndex")!=w.Seat || tool.I("Round")!=w.Round ||
           tool.P("PendingVerification").ValueKind!=JsonValueKind.True || tool.I("VerifiedActions")!=0 ||
           tool.I("OrderRows")!=1 || tool.S("ErrorCode")!="PendingOrUnverified" ||
           tool.P("Succeeded").ValueKind!=JsonValueKind.False || w.Primary.S("PathResultStatus")!="Success" ||
           VerifiedBody(proof,w.Body)!=w.Body || CivicPanelClock(proof,"Input") is not {} earlier ||
           CivicPanelClock(proof,"Returned") is not {} later || CivicPanelClock(w.Before.P("Meta"),"")!=earlier ||
           CivicPanelClock(m,"")!=later || w.After.List("Settlements").Any(s=>
               s.S("Name").Trim().Equals("outposts",StringComparison.OrdinalIgnoreCase)))return false;
        foreach(var v in new[]{w.Before,w.After}){
            var actor=Participant149(v,edge.Army);var map=v.P("Map");
            bool Live(int tile,out J cell){
                J[] hits=map.List("ExploredHexTiles").Where(c=>c.I("TileIndex")==tile).Take(2).ToArray();
                cell=hits.Length==1?hits[0]:default;
                return cell.S("VisibilityState")=="LiveVisible" && cell.I("Column")==tile%width && cell.I("Row")==tile/width;
            }
            if(new[]{"IsAutoExplore","IsLocked","IsRetreating"}.Any(k=>actor.P(k).ValueKind!=JsonValueKind.False) ||
               !map.B("HexTilesIncluded") || !Live(actor.I("TileIndex"),out var origin) || !Live(edge.Target,out _) ||
               origin.P("VisibleArmyGuid").ValueKind!=JsonValueKind.Number || origin.P("VisibleArmyGuid").Value()!=edge.Army)return false;
        }
        string suffix=FormattableString.Invariant($" No own site observed there at F{w.Frame}. Do not repeat found_outpost while this route is active. Check position in view_panel(tab=\"military\",targetId=\"{edge.Army}\"). Look for ({edge.Target%width},{edge.Target/width}) in view_panel(tab=\"cities\",targetId=\"outposts\"). BeingSettled means construction is in progress. Camp marks a completed outpost.");
        return w.Body==edge.Reply+suffix && w.Body=="WARNING [PendingOrUnverified] "+main;
    }

    void ReviewSiteRoutes()
    {
        foreach(var row in unsatisfiedSites){
            var a=row.Order;var tool=row.Tool;var d=tool.P("Delivery");
            string id=a.S("ActionId");
            int t=a.I("Turn"),seat=a.I("EmpireIndex"),r=a.I("Round"),seq=tool.I("ProviderCallSequence");
            var pair=views.Where(v=>v.I("Turn")==t && v.I("Seat")==seat && v.S("ActionId")==id &&
                v.S("ActionType")=="goto_and_settle" && v.S("ToolName")=="found_outpost").OrderBy(k=>k.I("Seq")).ToArray();
            if(id=="" || seq<=0 || !SuccessfulOrder(a) || !SuccessfulOrder(row.Response) || tool.I("OrderRows")!=1 ||
                tool.B("Succeeded") || tool.I("VerifiedActions")!=0 || tool.S("ErrorCode")!="PendingOrUnverified" ||
                row.Response.S("ActionId")!=id || pair is not [var first,var last] || first.S("Stage")!="pre_action" ||
                last.S("Stage")!="post_verify" || first.I("Seq")>=last.I("Seq") ||
                d.I("InputFrame")!=first.I("SandboxFrame") || d.I("ReturnedFrame")!=last.I("SandboxFrame")){
                CheckValue("PendingSiteRoute",t,seat,r,-1,"Origin","bound","","Unbound");continue;
            }
            J Read(J v)=>ReadView(v.S("RelativePath"),v.I("Turn"),seat,v.I("SandboxFrame"),v.S("Sha256"),false);
            var w=new ActionWitness(t,seat,a.I("SubPhaseIndex"),r,last.I("SandboxFrame"),a.S("ActionType"),a.S("OrderType"),
                a.P("Parameters"),Parse(tool.S("ArgumentsJson")),Read(first),Read(last),row.Body,row.Delivery){Primary=row.Response};
            if(SiteRoute(w) is not {} route || d.I("InputObservation")!=w.Before.P("Meta").I("SeatObservationSequence") ||
                d.I("ReturnedObservation")!=w.After.P("Meta").I("SeatObservationSequence")){
                CheckValue("PendingSiteRoute",t,seat,r,w.Frame,"IntentAndMovement","bound","","Unavailable");continue;
            }
            bool returned=SiteWarningBody(w,tool,route);
            bool direct=directByView.TryGetValue(first.S("Sha256"),out var begin) &&
                directByView.TryGetValue(last.S("Sha256"),out var end) && RouteToSiteReadback(w,route,begin,end);
            void Fact(string k,bool supported,string? why=null)=>CheckValue("PendingSiteRoute",t,seat,r,w.Frame,k,
                "bound",supported?"bound":"",supported?null:why??"Unavailable");
            Fact("IntentAndMovement",true);Fact("RouteWithoutSettlement",direct);Fact("WarningAndDestination",returned,row.Delivery);
            bool Touch(J item)=>item.I("EmpireIndex")==seat && item.S("Outcome") is "Applied" or "PendingOrUnverified" &&
                new[]{"armyGuid","attackerArmyGuid","sourceArmyGuid","targetArmyGuid"}.Any(k=>item.P("Parameters").P(k).Value()==route.Army);
            var next=orders.SkipWhile(z=>!z.Equals(a)).Skip(1).FirstOrDefault(Touch);
            bool match=false,cancel=false,told=false;int nextSeq=-1;string? openingDigest=null;
            if(direct && next.S("ActionType")=="cancel_army_movement" && next.I("Turn")==t+1 &&
                armyOpenings.TryGetValue((t+1,seat),out var start) && start.Frame>w.Frame &&
                start.Published.Where(x=>x.P("ArmyGuid").Value()==route.Army).ToArray() is [var unit] &&
                unit.I("GoToDestinationTileIndex")==route.Target && Travellers149(unit).SequenceEqual(route.Units) &&
                directByView.TryGetValue(start.ViewHash,out var opened) && opened.Turn==t+1 && opened.Viewer==seat &&
                opened.Frame==start.Frame && opened.Width==start.Width && opened.Height==start.Height &&
                TravelStamp(Identified(opened.Actual,"Travel",route.Army),unit,seat,start.Width,start.Height) &&
                opened.Actual.I("EconomicReadback")==1 && HasRows(opened.Actual,"Settlements") &&
                opened.Actual.List("Settlements").All(k=>TileOf(k,opened)>=0 && TileOf(k,opened)!=route.Target)){
                match=true;openingDigest=start.ViewHash;
                if(byAction.TryGetValue((t+1,seat,next.S("ActionId")),out var tracked) && tracked is [var outcome] &&
                    outcome.Acknowledged=="Match" && outcome.State=="Match" && outcome.InputFrame>=start.Frame && outcome.Sequence>seq &&
                    outcome.Action=="cancel_army_movement" && outcome.NativePaired && directTargets.Where(z=>ReferenceEquals(z.Order,outcome))
                    .Select(z=>z.Evidence).ToArray() is [{State:"Match",Evidence:"NativeDestinationClearedPositionAndMovement",Pre:{} before,Post:{} after}] &&
                    directByView.TryGetValue(before,out var l) && directByView.TryGetValue(after,out var h) &&
                    WitnessPair(l,h,t+1,seat,outcome.InputFrame,outcome.Frame)){
                    bool prior=true;
                    foreach(var sample in new[]{l,h}){
                        var travel=Identified(sample.Actual,"Travel",route.Army);
                        if(travel.I("Viewer")!=seat || !IsReadyFlag(travel,"Active") || travel.B("Active")!=prior ||
                            prior && travel.I("Destination")!=route.Target || !prior && travel.P("Destination").ValueKind!=JsonValueKind.Null ||
                            !travel.List("Units").Select(n=>n.P("Id").Value()).Order().SequenceEqual(route.Units) ||
                            !HasRows(sample.Actual,"Settlements") || sample.Actual.List("Settlements").Any(z=>TileOf(z,sample)<0 || TileOf(z,sample)==route.Target)){
                            match=false;break;
                        }
                        prior=false;
                    }
                    if(match){cancel=true;nextSeq=outcome.Sequence;told=FullyReturned(outcome);}
                }
            }
            string status=cancel?"CancelledAtNextTurn":match?"SameTargetAtOpening":"NoBoundCancellation";
            if(cancel){Fact("TargetClearedAtNextTurn",true);Fact("CancelReplyDelivered",told);}
            siteJourneyRows.Add(new{Turn=t,Seat=seat,Sequence=seq,route.Army,route.Previous,route.Target,route.From,route.At,
                Frames=new[]{first.I("SandboxFrame"),w.Frame},Immediate="PendingOrUnverified",DirectRoute=direct,
                WarningDelivered=returned,Opening=openingDigest,Later=status,CancelSequence=nextSeq,CancelDelivered=told,
                Trace=TraceSiteWarning(row,returned)});
            if(direct && directByView.TryGetValue(last.S("Sha256"),out var baseSample))
                ReviewSiteFollowup(row,route,baseSample,returned);
        }
    }
}
