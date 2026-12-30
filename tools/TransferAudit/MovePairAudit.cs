using J=System.Text.Json.JsonElement;
using System.Text.Json;
using System.Globalization;
using static Source;

internal sealed partial class Trial
{
    // An order summary reports two own observations. It never creates a March
    // sample, a native proof, a travelled path, or an arrival at an active goal.
    sealed record MovePairFact(string Text,string Id,bool Active,string OldLabel,string At,string Goal);
    static MovePairFact? ReadMovePair(ActionWitness w)=>ReadMovePairValues(w,false);
    static MovePairFact? ReadMovePairValues(ActionWitness w,bool autoAtInput)
    {
        var a=w.Before.P("Meta");var b=w.After.P("Meta");int width=a.I("WorldWidth"),height=a.I("WorldHeight");
        string id=w.Parameters.S("armyGuid");var native=w.Primary;
        if(w.Kind!="move_army" || w.Order!="OrderGoTo" || w.T<1 || w.Seat<0 || w.Round<1 ||
            !UniqueKeys(native) || native.S("ActionId")=="" || native.S("ActionType")!=w.Kind || native.S("OrderType")!=w.Order ||
            native.I("OutcomeKind")!=1 || !SuccessfulOrder(native) || !MoveSelection(w.Args,w.Parameters,width,height) ||
            !int.TryParse(w.Parameters.S("tileIndex"),out int target) ||
            a.I("SandboxFrame")<0 || a.I("SandboxFrame")>=w.Frame || b.I("SandboxFrame")!=w.Frame ||
            a.I("SeatObservationSequence")<=0 || b.I("SeatObservationSequence")<=a.I("SeatObservationSequence") ||
            Stamp(a,"CapturedAtUtc") is not {} start || !(Stamp(b,"CapturedAtUtc")>start) ||
            !Version.TryParse(a.S("BridgeVersion"),out var version) || version<new Version(0,6,20) ||
            new[]{"GameId","LoadId","BridgeVersion"}.Any(k=>string.IsNullOrWhiteSpace(a.S(k)) || a.S(k)!=b.S(k)) ||
            !PositiveId(a.P("EmpireGuid").Value()) || !SameData(a.P("EmpireGuid"),b.P("EmpireGuid")) ||
            !IsReadyFlag(a,"WorldWrap") || !SameData(a.P("WorldWrap"),b.P("WorldWrap")))return null;
        bool Cell(J view,int tile)=>tile>=0 && tile<(long)width*height && view.P("Map").B("HexTilesIncluded") &&
            view.P("Map").List("ExploredHexTiles").All(h=>h.Known()) &&
            view.P("Map").List("ExploredHexTiles").Where(h=>h.I("TileIndex")==tile).Take(2).ToArray() is [var x] &&
            x.S("VisibilityState")=="LiveVisible" && x.I("Column")==tile%width && x.I("Row")==tile/width;
        (J Army,string Mp,string[] Units)? Endpoint(J v,bool automatic){
            var m=v.P("Meta");var all=v.P("Military").List("OwnArmies").ToArray();
            if(!m.B("IsAlive") || m.P("WorldSeed").Known() || m.I("EmpireIndex")!=w.Seat || m.I("Turn")!=w.T ||
                m.I("WorldWidth")!=width || m.I("WorldHeight")!=height || !HasRows(v,"UnavailableSections") ||
                v.List("UnavailableSections").Any() || all.Where(x=>x.P("ArmyGuid").Value()==id).ToArray() is not [var own] ||
                !KnownPosition(ArmyMark(own),width,height,w.Seat) || !Cell(v,own.I("TileIndex")) ||
                own.P("IsAutoExplore").ValueKind!=(automatic?JsonValueKind.True:JsonValueKind.False) || !own.P("OwnCondition").B("OwnRosterVerified") ||
                own.At("OwnCondition.IsLockedByBattle").ValueKind!=JsonValueKind.False ||
                !IsReadyFlag(own.P("OwnCondition"),"HasGoToAction") || own.P("MovementSpeed").D() is not decimal speed ||
                speed<=0 || speed>int.MaxValue || !HasRows(own,"Units"))return null;
            var units=own.List("Units").ToArray();
            var ids=units.Select(u=>u.P("UnitGuid").Value()).Order().ToArray();
            if(ids.Length==0 || ids.Length!=own.I("UnitsTotalCount") || !UniquePositive(ids) ||
                all.Any(k=>!k.Known() || k.P("ArmyGuid").Value()!=id &&
                    (!HasRows(k,"Units") || k.List("Units").Any(u=>ids.Contains(u.P("UnitGuid").Value())))))return null;
            decimal min=1;
            foreach(var u in units){
                if(u.P("MovementRatioExact").D() is not decimal v0 || v0 is <0 or >1 ||
                    u.P("MovementRatio").ValueKind!=JsonValueKind.Number || !u.P("MovementRatio").TryGetSingle(out var approx) ||
                    (float)v0!=approx)return null;
                min=Math.Min(min,v0);
            }
            string Plain(decimal n)=>n.ToString("0.############################",CultureInfo.InvariantCulture);
            return (own,Plain(min*speed)+"/"+Plain(speed),ids);
        }
        if(Endpoint(w.Before,autoAtInput) is not {} first || Endpoint(w.After,false) is not {} last ||
            !first.Units.SequenceEqual(last.Units))return null;
        var from=first.Army;var to=last.Army;
        int pos=from.I("TileIndex"),end=to.I("TileIndex"),old=from.I("GoToDestinationTileIndex");
        bool prior=from.P("OwnCondition").B("HasGoToAction"),active=to.P("OwnCondition").B("HasGoToAction");
        if(pos==target || !IsReadyFlag(to.P("OwnCondition"),"CanFurtherGoToAction") ||
            (prior?old<0 || old>=width*height || old==pos : from.P("GoToDestinationTileIndex").ValueKind!=JsonValueKind.Null))return null;
        bool forward=to.P("OwnCondition").B("CanFurtherGoToAction");
        if(active?!RouteRecorded(from,to,target,w.Seat,width,height) :
            !prior || old==target || end!=target || forward ||
            to.P("GoToDestinationTileIndex").ValueKind!=JsonValueKind.Null || to.P("GoToDestinationTurn").ValueKind!=JsonValueKind.Null)return null;
        string P(int tile)=>FormattableString.Invariant($"({tile%width},{tile/width})");
        string earlier=!prior?"no prior target":Cell(w.Before,old) && Cell(w.After,old)?"prior target "+P(old):"prior target withheld";
        string state=active?"active. Arrival unconfirmed. Continue action "+(forward?"available now.":"unavailable now."):"reached. No active route.";
        string text=FormattableString.Invariant($"Own order {id} | F{a.I("SandboxFrame")} {P(pos)} MP {first.Mp}, {earlier} | F{w.Frame} {P(end)} MP {last.Mp} | selected {P(target)} {state}");
        const string mark="Map marker unconfirmed at the reported position.";
        string verified=native.S("VerificationMessage");
        if(verified.Contains(mark,StringComparison.Ordinal) || w.Body.Contains(mark,StringComparison.Ordinal)){
            if(!active || !TransitMapGap(w,from,to) || verified.Split(mark).Length!=2 ||
               w.Body.Split(mark).Length!=2 || !verified.EndsWith("\n"+text+TransitMapNote,StringComparison.Ordinal) ||
               !w.Body.Contains("SUCCESS: "+verified,StringComparison.Ordinal))return null;
            text+=TransitMapNote;
        }
        return new(text,id,active,earlier,P(end),P(target));
    }
    static bool MovePairReceipt(ActionWitness w,J tool,MovePairFact pair)
    {
        var proof=tool.P("Delivery");var o=tool.P("Observation");
        var a=w.Before.P("Meta");var b=w.After.P("Meta");string id=w.Primary.S("ActionId");
        bool Same(J m,string name)=>proof.I(name+"Frame")==m.I("SandboxFrame") &&
            proof.I(name+"Observation")==m.I("SeatObservationSequence") && Stamp(proof,name+"CapturedAtUtc")==Stamp(m,"CapturedAtUtc") &&
            o.I(name+"Frame")==m.I("SandboxFrame") && HasRows(o.P(name),"UnavailableSections") && !o.P(name).List("UnavailableSections").Any();
        if(w.Delivery!=null || proof.I("MovePairVersion")!=1 || !UniqueKeys(tool) || tool.S("ToolName")!="move_army" ||
            tool.S("ToolCallId")!=id || string.IsNullOrWhiteSpace(tool.S("ReceiptId")) || tool.I("Turn")!=w.T ||
            tool.I("EmpireIndex")!=w.Seat || tool.I("Round")!=w.Round || tool.I("ProviderCallSequence")<=0 ||
            !tool.B("Succeeded") || tool.P("PendingVerification").ValueKind!=JsonValueKind.False ||
            tool.I("VerifiedActions")!=1 || tool.I("OrderRows")!=1 || tool.S("ArgumentsJson").Trim()!=w.Args.GetRawText() ||
            o.I("Turn")!=w.T || o.I("EmpireIndex")!=w.Seat || o.S("GameId")!=a.S("GameId") || o.S("LoadId")!=a.S("LoadId") ||
            o.List("ActionIds").ToArray() is not [var action] || action.ValueKind!=JsonValueKind.String || action.GetString()!=id ||
            !Same(a,"Input") || !Same(b,"Returned") || VerifiedBody(proof,w.Body)!=w.Body)return false;
        var effective=proof.P("OrderText").ValueKind==System.Text.Json.JsonValueKind.Undefined
            ?MovementReply(proof.P("MovementAlert"),w.Body,w.Primary.S("VerificationMessage")):BoundOrderBody(w,tool);
        if(effective==null)return false;
        if(pair.Active && effective==w.Body && effective.Contains("\n"+PlayerInboxBanner,StringComparison.Ordinal)){
            effective=StrictMoveNotice(w,tool,pair);
            if(effective==null)return false;
        }
        var lines=effective.Replace("\r\n","\n",StringComparison.Ordinal).Split('\n');
        if(lines.Length<2 || lines[^1]!=pair.Text || w.Body.Split("SUCCESS: ",StringSplitOptions.None).Length!=2 ||
            lines.Any(l=>l.StartsWith("ERROR",StringComparison.Ordinal)) || lines.Count(l=>l==pair.Text)!=1 ||
            w.Body.Split("Own order ",StringSplitOptions.None).Length!=2 || !lines[0].StartsWith($"SUCCESS: Army `{pair.Id}` ",StringComparison.Ordinal))return false;
        string top=lines[0];
        if(lines.Skip(1).Take(lines.Length-2).Any(l=>!l.StartsWith($"Observed army {pair.Id} positions in T{w.T} ",StringComparison.Ordinal) &&
            !l.StartsWith(SeaHeader,StringComparison.Ordinal) && !l.StartsWith("*[GoTo Note: ",StringComparison.Ordinal)))return false;
        int activeClaims=System.Text.RegularExpressions.Regex.Matches(w.Body,@"Destination \(\d+,\d+\) remains active\.",
            System.Text.RegularExpressions.RegexOptions.CultureInvariant,TimeSpan.FromSeconds(1)).Count;
        bool displaced=top.StartsWith($"SUCCESS: Army `{pair.Id}` now at ",StringComparison.Ordinal);
        if(activeClaims!=(pair.Active && displaced?1:0))return false;
        // The new observation cannot repair an incorrect original result.
        if(pair.Active){
            int width=a.I("WorldWidth"),height=a.I("WorldHeight");
            J Actor(J v)=>v.P("Military").List("OwnArmies").Single(x=>x.P("ArmyGuid").Value()==pair.Id);
            string warning=SeaHeader+" Active `MultiTurnGoTo="+pair.Goal+"` crosses ";
            string note="*[GoTo Note: Active `MultiTurnGoTo="+pair.Goal+"` reaches ";
            int banners=w.Body.Split(warning,StringSplitOptions.None).Length+w.Body.Split(note,StringSplitOptions.None).Length-2;
            var select=w.Body.Replace(warning,"",StringComparison.Ordinal).Replace(note,"",StringComparison.Ordinal);
            bool redirect=top.StartsWith($"SUCCESS: Army `{pair.Id}` redirected `MultiTurnGoTo` from ",StringComparison.Ordinal);
            if(!DeferredMessage(top,Actor(w.Before),Actor(w.After),width,height,w.Seat,int.Parse(w.Parameters.S("tileIndex"))) ||
                banners>1 || select.Split("MultiTurnGoTo=",StringSplitOptions.None).Length!=(redirect?1:2) ||
                new[]{"arrived","arrival confirmed","arrival is confirmed","reached.","no active route","stopped short"}
                    .Any(q=>w.Body.Contains(q,StringComparison.OrdinalIgnoreCase)))return false;
        }else if(!top.StartsWith($"SUCCESS: Army `{pair.Id}` now at `{pair.Goal}` in Terr#",StringComparison.Ordinal) ||
            w.Body.Split("MultiTurnGoTo=",StringSplitOptions.None).Length!=2 ||
            !top.Contains("MultiTurnGoTo=`None`",StringComparison.Ordinal) ||
            new[]{"remains active","arrival unconfirmed","arrival is unconfirmed","stopped short"}.Any(q=>w.Body.Contains(q,StringComparison.OrdinalIgnoreCase)))return false;
        return true;
    }
    void CheckMovePair(ActionWitness w,J tool)
    {
        bool declared=tool.At("Delivery.MovePairVersion").ValueKind!=JsonValueKind.Undefined;
        bool line=w.Body.Contains("Own order ",StringComparison.Ordinal);
        bool manual=ManualMoveClaim(w);
        if(!declared && !line && !manual)return;
        var fact=manual?ReadMovePairValues(w,true):ReadMovePair(w);
        if(fact==null && !line && !manual && tool.P("Delivery").I("MovePairVersion")==1)return;
        bool ok=fact!=null && MovePairReceipt(w,tool,fact) && (!manual || ManualMoveBound(w,tool,fact));
        CheckValue("FeedbackFacts",w.T,w.Seat,w.Round,w.Frame,"move_army.OwnOrderPair","verified",ok?"verified":"different",w.Delivery);
    }
}
