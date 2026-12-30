using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    // Diagnostic only. Never strip the qualifier before auditing the original
    // movement, and never add this result to checks, outcomes or receipt sets.
    const string GapAnchor="Own roster places army ";
    const string GapCaution="but the visible tile has no army marker. Occupancy is unconfirmed. ";
    const string GapRefresh="Refresh the military panel and inspect these coordinates with map_hex before targeting.";
    sealed record ArrivalMarkerRow(int Turn,int Seat,int Round,int Call,int Frame,bool InTicket,bool InBody,string Position,string Notice);
    readonly List<ArrivalMarkerRow> arrivalMarkers=[];

    // A literal numeric zero on one live cell is a statement about an own
    // map marker only. It does not describe a free tile or a targetable army.
    static string? ArrivalCaution(ActionWitness w)
    {
        var a=w.Before.P("Meta");var b=w.After.P("Meta");
        int width=a.I("WorldWidth"),height=a.I("WorldHeight");string id=w.Parameters.S("armyGuid");
        if(width<=0 || height<=0 || (long)width*height>1_000_000 || !MoveSelection(w.Args,w.Parameters,width,height) ||
            !int.TryParse(w.Parameters.S("tileIndex"),out int tile) || a.I("SandboxFrame")<0 ||
            a.I("SandboxFrame")>=w.Frame || b.I("SandboxFrame")!=w.Frame ||
            a.I("SeatObservationSequence")<1 || b.I("SeatObservationSequence")<=a.I("SeatObservationSequence") ||
            Stamp(a,"CapturedAtUtc") is not {} issued || !(Stamp(b,"CapturedAtUtc")>issued) ||
            !PositiveId(a.P("EmpireGuid").Value()) || !SameData(a.P("EmpireGuid"),b.P("EmpireGuid")) ||
            !IsReadyFlag(a,"WorldWrap") || !SameData(a.P("WorldWrap"),b.P("WorldWrap")) ||
            new[]{"GameId","LoadId"}.Any(k=>string.IsNullOrWhiteSpace(a.S(k)) || a.S(k)!=b.S(k)))return null;
        J Own(J v){
            var m=v.P("Meta");
            return m.I("EmpireIndex")==w.Seat && m.I("Turn")==w.T && m.B("IsAlive") && m.S("BridgeVersion")=="0.6.20" &&
                m.I("WorldWidth")==width && m.I("WorldHeight")==height && m.P("WorldSeed").ValueKind==JsonValueKind.Null &&
                HasRows(v,"UnavailableSections") && !v.List("UnavailableSections").Any() &&
                v.P("Military").List("OwnArmies").Where(x=>x.P("ArmyGuid").Value()==id).Take(2).ToArray() is [var own] &&
                KnownPosition(ArmyMark(own),width,height,w.Seat) && own.At("OwnCondition.OwnRosterVerified").ValueKind==JsonValueKind.True &&
                own.At("OwnCondition.IsLockedByBattle").ValueKind==JsonValueKind.False &&
                own.P("IsAutoExplore").ValueKind==JsonValueKind.False && HasRows(own,"Units") &&
                own.I("UnitsTotalCount")==own.List("Units").Count()?own:default;
        }
        var start=Own(w.Before);var end=Own(w.After);var side=w.After.P("Military");var map=w.After.P("Map");
        if(!start.Known() || !end.Known() || start.I("TileIndex")==tile || end.I("TileIndex")!=tile ||
            !IsReadyFlag(start.P("OwnCondition"),"HasGoToAction") ||
            end.At("OwnCondition.HasGoToAction").ValueKind!=JsonValueKind.False ||
            end.At("OwnCondition.CanFurtherGoToAction").ValueKind!=JsonValueKind.False ||
            end.P("GoToDestinationTileIndex").ValueKind!=JsonValueKind.Null || end.P("GoToDestinationTurn").ValueKind!=JsonValueKind.Null ||
            end.P("IsRetreating").ValueKind!=JsonValueKind.False || end.S("State") is "" or "Ransacking" ||
            MarchRoster(end.List("Units"),"UnitGuid") is not {} roster || MarchRoster(start.List("Units"),"UnitGuid")!=roster ||
            !HasRows(side,"VisibleForeignArmies") || !HasRows(side,"OwnSquadrons") ||
            side.List("VisibleForeignArmies").Any(x=>!x.Known() || x.P("ArmyGuid").Value()==id || x.I("TileIndex")==tile) ||
            !map.B("HexTilesIncluded") || map.List("ExploredHexTiles").Any(x=>!x.Known() ||
                x.S("VisibilityState")=="LiveVisible" && x.P("VisibleArmyGuid").Value()==id) ||
            map.List("ExploredHexTiles").Where(x=>x.I("TileIndex")==tile).Take(2).ToArray() is not [var cell] ||
            cell.S("VisibilityState")!="LiveVisible" || cell.I("Column")!=tile%width || cell.I("Row")!=tile/width ||
            cell.P("VisibleArmyGuid").ValueKind!=JsonValueKind.Number ||
            !cell.P("VisibleArmyGuid").TryGetUInt64(out ulong shown) || shown!=0)return null;
        var members=end.List("Units").Select(u=>u.P("UnitGuid").Value()).ToHashSet();
        bool Clash(J army)=>!HasRows(army,"Units") || army.List("Units").Any(u=>
            !PositiveId(u.P("UnitGuid").Value()) || members.Contains(u.P("UnitGuid").Value()));
        if(side.List("OwnArmies").Any(k=>k.P("ArmyGuid").Value()!=id && (k.I("TileIndex")==tile || Clash(k))) ||
            side.List("OwnSquadrons").Any(Clash))return null;
        return FormattableString.Invariant($"F{w.Frame} | {GapAnchor}{id} at ({tile%width},{tile/width}), {GapCaution}{GapRefresh}");
    }

    static bool GapEvidence(ActionWitness w,J tool,TargetAssessment? actual,Check[] facts)
    {
        var d=tool.P("Delivery");var march=d.P("March");var o=tool.P("Observation");var b=w.Before.P("Meta");
        string command=w.Primary.S("ActionId");
        bool One(string stage,string key,int frame)=>facts.Where(c=>c.Stage==stage && c.Key==key && c.Frame==frame &&
            c.Turn==w.T && c.Seat==w.Seat && c.Round==(stage=="NativeClock"?0:w.Round)).ToArray() is [{Status:"Match"}];
        if(w.Delivery!=null || w.Kind!="move_army" || w.Order!="OrderGoTo" || w.Primary.I("OutcomeKind")!=1 ||
            actual is not {State:"Match",Evidence:"ArmyArrival",Pre:{Length:64},Post:{Length:64},NativeBefore:{Length:64},NativeAfter:{Length:64}} ||
            actual.Pre==actual.Post || actual.NativeBefore==actual.NativeAfter || !UniqueKeys(tool) || !QueueReceiptKey(tool.S("ReceiptId")) ||
            tool.I("ProviderCallSequence")<=0 || tool.I("Turn")!=w.T || tool.I("EmpireIndex")!=w.Seat || tool.I("Round")!=w.Round ||
            tool.I("VerifiedActions")!=1 || tool.P("PendingVerification").ValueKind!=JsonValueKind.False ||
            tool.P("IsEndTurnGate").ValueKind!=JsonValueKind.False || tool.S("ErrorCode")!="" ||
            o.I("Turn")!=w.T || o.I("EmpireIndex")!=w.Seat || o.S("GameId")!=b.S("GameId") || o.S("LoadId")!=b.S("LoadId") ||
            o.I("InputFrame")!=b.I("SandboxFrame") || o.I("ReturnedFrame")!=w.Frame ||
            new[]{"Input","Returned"}.Any(s=>!HasRows(o.P(s),"UnavailableSections") || o.P(s).List("UnavailableSections").Any()) ||
            o.List("ActionIds").ToArray() is not [var action] || action.ValueKind!=JsonValueKind.String || action.Value()!=command ||
            d.I("MovePairVersion")!=1 || d.P("SeaForecast").Known() || !MarchBody(w,tool,march) ||
            !One("OrderReceipt",w.Kind,-1) || !One("ActionFrames",w.Kind,w.Frame) || !One("ExecutionPair",w.Kind,w.Frame) ||
            !One("OrderReceipt",w.Kind+".Execution",w.Frame) ||
            new[]{"Intent","Position"}.Any(k=>!One("GameEffect","move_army."+k,w.Frame)) ||
            new[]{"Army","Position","PositionReadings"}.Any(k=>!One("FeedbackFacts","move_army."+k,w.Frame)) ||
            facts.Any(c=>c.Stage is "FeedbackFacts" or "GameEffect" or "MarchToPlayer" && c.Status!="Match"))return false;
        var points=march.List("Positions").ToArray();
        if(points[^1].I("Tile")!=march.I("Target") || facts.Count(c=>c.Stage=="MarchToPlayer")!=points.Length ||
            points.Any(p=>!One("MarchToPlayer","PositionAndRoster",p.I("Frame")) || !One("NativeClock","Movement",p.I("Frame"))))return false;
        var pair=ReadMovePair(w);
        var from=w.Before.P("Military").List("OwnArmies").First(x=>x.P("ArmyGuid").Value()==w.Parameters.S("armyGuid"));
        bool prior=from.P("OwnCondition").B("HasGoToAction");
        bool redirected=prior && from.I("GoToDestinationTileIndex")!=march.I("Target");
        if(prior?from.I("GoToDestinationTileIndex")<0:from.P("GoToDestinationTileIndex").ValueKind!=JsonValueKind.Null)return false;
        return redirected?pair is {Active:false} && MovePairReceipt(w,tool,pair) && One("FeedbackFacts","move_army.OwnOrderPair",w.Frame):
            pair==null && !w.Body.Contains("Own order ",StringComparison.Ordinal) && !facts.Any(c=>c.Key=="move_army.OwnOrderPair");
    }

    static bool GapOnArrivalLine(ActionWitness w,J tool,string expected)
    {
        var proof=tool.P("Delivery");string verified=w.Primary.S("VerificationMessage");
        // The caller has already verified the movement. Keep this parser safe
        // when used independently on a re-rendered receipt as well.
        if(w.Delivery!=null || !UniqueKeys(tool) || !UniqueKeys(proof) || VerifiedBody(proof,w.Body)!=w.Body)return false;
        var core=proof.P("OrderText").ValueKind==JsonValueKind.Undefined?
            MovementReply(proof.P("MovementAlert"),w.Body,verified):BoundOrderBody(w,tool);
        bool Once(string s){
            int i=w.Body.IndexOf(s,StringComparison.OrdinalIgnoreCase);
            return i>=0 && i==w.Body.LastIndexOf(s,StringComparison.OrdinalIgnoreCase);
        }
        if(core==null || core!="SUCCESS: "+verified || tool.S("StateDiffSummary")!=FirstAlertLine(w.Body) ||
            new[]{GapAnchor,"visible tile has no army marker","Occupancy ",GapRefresh,
                "SUCCESS: ","MultiTurnGoTo="}.Any(k=>!Once(k)))return false;
        string id=w.Parameters.S("armyGuid");
        var army=w.After.P("Military").List("OwnArmies").Single(x=>x.P("ArmyGuid").Value()==id);
        if(army.I("TerritoryIndex")<0)return false;
        string prefix=FormattableString.Invariant($"SUCCESS: Army {(char)96}{id}{(char)96} now at {(char)96}({w.Args.I("x")},{w.Args.I("y")}){(char)96} in Terr#{army.I("TerritoryIndex")} (MP=");
        var lines=core.Split('\n');
        return lines.Length==(ReadMovePair(w)==null?2:3) && !core.Contains('\r') &&
            lines[0].StartsWith(prefix,StringComparison.Ordinal) && lines[0].EndsWith(". "+expected,StringComparison.Ordinal) &&
            lines[0].Contains(", NewlyRevealedHexes=\u0060+",StringComparison.Ordinal) &&
            lines[0].Contains(", LiveCuriosityPins=\u0060",StringComparison.Ordinal) &&
            lines[0].Contains("MultiTurnGoTo=\u0060None\u0060",StringComparison.Ordinal) &&
            lines[1].StartsWith("Observed army ",StringComparison.Ordinal) &&
            !new[]{"remains active","arrival unconfirmed","arrival is unconfirmed","stopped short","ERROR [","WARNING ["}
                .Any(q=>core.Contains(q,StringComparison.OrdinalIgnoreCase));
    }

    void NoteArrivalMarker(ActionWitness w,J tool,TargetAssessment? target,int start)
    {
        static bool Claim(string s)=>s.Contains(GapAnchor,StringComparison.OrdinalIgnoreCase) ||
            s.Contains("visible tile has no army marker",StringComparison.OrdinalIgnoreCase) ||
            s.Contains("Occupancy is unconfirmed",StringComparison.OrdinalIgnoreCase);
        bool printed=Claim(w.Body),recorded=Claim(w.Primary.S("VerificationMessage"));
        if(!tool.At("Delivery.March").Known() && RosterOnlyNotice(w,tool,target,checks.Skip(start).ToArray()) is {} endpoint)
        {
            arrivalMarkers.Add(new(w.T,w.Seat,w.Round,tool.I("ProviderCallSequence"),w.Frame,recorded,printed,
                "VisibleZeroWithOwnRoster",endpoint));
            return;
        }
        if(!printed && !recorded && target?.Evidence!="ArmyArrival")return;
        string? expected=ArrivalCaution(w);
        string state=w.Delivery!=null?"NoBoundReceipt":expected==null?(printed || recorded?"UnboundGap":"NoGapEstablished"):
            !GapEvidence(w,tool,target,checks.Skip(start).ToArray())?"UnverifiedMovement":
            !printed && !recorded?"NoticeAbsent":printed && recorded && GapOnArrivalLine(w,tool,expected)?"ExactNotice":"ConflictingNotice";
        arrivalMarkers.Add(new(w.T,w.Seat,w.Round,tool.I("ProviderCallSequence"),w.Frame,recorded,printed,
            expected==null?"Unbound":"VisibleZeroWithOwnRoster",state));
    }
}
