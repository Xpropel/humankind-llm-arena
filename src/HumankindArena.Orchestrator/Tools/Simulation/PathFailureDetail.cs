using System.Globalization;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator.Tools;

public sealed partial class SimulationOrderToolHandler
{
    // Speak only about the coverage of this specific input. A later view
    // may reveal the requested point after a different order.
    private static string NonLiveRouteCell(EmpireCompleteHumanView? v,GameActionCommandDto cmd,
        GameActionResultDto reply,ulong army)
    {
        if(reply.OrderResponse!="PlayerPathUnavailable" ||
            reply.Message!="A complete player route could not be confirmed. No order sent." ||
            !string.IsNullOrEmpty(reply.FailureCode) || HasEngineFailureFlags(reply) ||
            string.IsNullOrWhiteSpace(cmd.ActionId) || reply.ActionId!=cmd.ActionId || reply.ActionType!=cmd.ActionType ||
            v?.Meta is not {IsAlive:true,WorldSeed:null,WorldWidth:>0,WorldHeight:>0,SeatObservationSequence:>0} m ||
            m.Turn<=0 || m.EmpireIndex<0 || m.SandboxFrame<0 || string.IsNullOrWhiteSpace(m.GameId) ||
            string.IsNullOrWhiteSpace(m.LoadId) || v.UnavailableSections is not {Count:0} ||
            !HumankindArena.CliHost.ActionAvailabilityEvaluator.SupportsBridgeVersion(v,0,6,20) ||
            v.Map is not {HexTilesIncluded:true,ExploredHexTiles:{Count:>0} cells} map ||
            map.TotalWorldTiles!=(long)m.WorldWidth*m.WorldHeight || map.ExploredTileCount!=cells.Count ||
            !int.TryParse(cmd.Parameters?.GetValueOrDefault("tileIndex"),NumberStyles.None,CultureInfo.InvariantCulture,out int target) ||
            target<0 || target>=map.TotalWorldTiles || FieldIdentity.Army(v,army) is not {} own ||
            own.TileIndex<0 || own.TileIndex>=map.TotalWorldTiles || own.Column!=own.TileIndex%m.WorldWidth ||
            own.Row!=own.TileIndex/m.WorldWidth)return "";
        var seen=new HashSet<int>();int visible=0,detected=0;
        foreach(var cell in cells){
            if(cell==null || cell.TileIndex<0 || cell.TileIndex>=map.TotalWorldTiles || !seen.Add(cell.TileIndex) ||
                cell.Column!=cell.TileIndex%m.WorldWidth || cell.Row!=cell.TileIndex/m.WorldWidth ||
                cell.VisibilityState is not ("LiveVisible" or "ExploredFogged" or "Detected"))return "";
            if(cell.VisibilityState=="LiveVisible")visible++;
            if(cell.VisibilityState=="Detected")detected++;
        }
        // The detector mask can overlap live vision. The native exporter
        // labels overlapping rows LiveVisible, while both counters include them.
        if(visible!=map.VisibleTileCount ||
            (map.DetectedTileCount is int total && (total<detected || total>visible+detected)) ||
            FieldIdentity.Visible(v,own.TileIndex) is not {} origin)return "";
        if(seen.Contains(target))
        {
            // Detection is an input label. Never inspect the tile's terrain, occupants or movement flags here.
            if(m is not {BridgeVersion:"0.6.20",EmpireGuid:>0,IsReady:false,ObservationSequence:>0} ||
               m.EmpireIndex>=m.NumberOfMajorEmpires || m.CapturedAtUtc==default || m.CapturedAtUtc.Offset!=TimeSpan.Zero ||
               map.DetectedTileCount is not >0 || target==own.TileIndex || origin.VisibleArmyGuid!=army ||
               own.OwnCondition?.OwnRosterVerified!=true ||
               !cells.Any(c=>c.TileIndex==target && c.VisibilityState=="Detected") ||
               cmd.Parameters is not {Count:3} p || p.GetValueOrDefault("armyGuid")!=army.ToString(CultureInfo.InvariantCulture) ||
               p.GetValueOrDefault("tileIndex")!=target.ToString(CultureInfo.InvariantCulture) ||
               !int.TryParse(p.GetValueOrDefault("maxTurns"),NumberStyles.None,CultureInfo.InvariantCulture,out int horizon) ||
               horizon<=0 || p["maxTurns"]!=horizon.ToString(CultureInfo.InvariantCulture) ||
               reply is not {OrderType:"",FailureCode:null,ValidationFrame:null,ValidationStatus:null,
                   ValidationReadings:null,EngineFailureFlags:null,SubmittedTargetTile:null,SubmittedTargetKind:null,
                   SubmittedVisibleSettlement:null,EngagementReceipt:null,VerificationMessage:null})return "";
            return FormattableString.Invariant($" Own army {army} at ({own.Column},{own.Row}) on input F{m.SandboxFrame}. Your input map marked ({target%m.WorldWidth},{target/m.WorldWidth}) Detected, outside live sight.");
        }
        return $" Own army {army} at ({own.Column},{own.Row}) on input F{m.SandboxFrame}."+
            $" Requested ({target%m.WorldWidth},{target/m.WorldWidth}) is absent from this input's explored cells."+
            " No terrain or occupancy is confirmed there.";
    }

    internal static string PathFailureDetail(GameActionCommandDto cmd,GameActionResultDto result,EmpireCompleteHumanView? view=null)
    {
        if (cmd.ActionType=="goto_and_join_battle" && !result.Succeeded && !result.IsTimeout &&
            result.PostOrderResponse==null && result.PostOrderResponseValue==null && string.IsNullOrEmpty(result.OrderType) &&
            result.OutcomeKind==OrderOutcomeKind.Failed && result.PathResultStatus==null &&
            result.OrderResponse is "PlayerPathUnavailable" or "Invalid" &&
            int.TryParse(cmd.Parameters?.GetValueOrDefault("maxTurns"),NumberStyles.None,CultureInfo.InvariantCulture,out int joinHorizon) && joinHorizon>0 &&
            ulong.TryParse(cmd.Parameters?.GetValueOrDefault("armyGuid"),NumberStyles.None,CultureInfo.InvariantCulture,out var joinArmy) && joinArmy>0)
        {
            string scope=result.OrderResponse=="PlayerPathUnavailable" && !string.IsNullOrWhiteSpace(cmd.ActionId) &&
                result.ActionId==cmd.ActionId && result.ActionType==cmd.ActionType &&
                result.Message=="A complete player route could not be confirmed. No order sent."
                    ? "No route status was disclosed. No battle order was posted. " : "";
            return $" You selected maxTurns={joinHorizon} for move_reinforce. {scope}Please check range:{joinArmy}:{joinHorizon} before retrying move_reinforce, and use army_upkeep(op=\"reinforce\") only if DirectJoin=true. No automatic retry.";
        }
        if (cmd.ActionType=="goto_and_create_battle" && !result.Succeeded && !result.IsTimeout &&
            result.PostOrderResponse==null && result.PostOrderResponseValue==null && string.IsNullOrEmpty(result.OrderType) &&
            result.OutcomeKind==OrderOutcomeKind.Failed && result.PathResultStatus==null &&
            result.OrderResponse is "PlayerPathUnavailable" or "Invalid" &&
            int.TryParse(cmd.Parameters?.GetValueOrDefault("maxTurns"),NumberStyles.None,CultureInfo.InvariantCulture,out int atkHorizon) && atkHorizon>0)
        {
            string atkHostileHint = cmd.Parameters?.ContainsKey("acceptHostileAtDestination") == true
                ? ""
                : " Omitting acceptHostileAtDestination uses the game cursor default. acceptHostileAtDestination=true allows a foreign army at the path endpoint. Check battle_preview before changing options.";
            return $" You selected maxTurns={atkHorizon} for attack(mode=\"move\").{atkHostileHint} The missing path status does not establish a blocker or combat verdict. No automatic retry.";
        }
        if (cmd.ActionType=="move_army" && !result.Succeeded && !result.IsTimeout &&
            result.PostOrderResponse==null && result.PostOrderResponseValue==null && string.IsNullOrEmpty(result.OrderType) &&
            result.OutcomeKind==OrderOutcomeKind.Failed && result.PathResultStatus==null &&
            result.OrderResponse is "PlayerPathUnavailable" or "Invalid" &&
            int.TryParse(cmd.Parameters?.GetValueOrDefault("maxTurns"),NumberStyles.None,CultureInfo.InvariantCulture,out int horizon) && horizon>0 &&
            ulong.TryParse(cmd.Parameters?.GetValueOrDefault("armyGuid"),NumberStyles.None,CultureInfo.InvariantCulture,out var army) && army>0)
        {
            // QueryPlayerPath can fail before a request exists or while checking the reply.
            // Preserve the bridge's reason. Neither case supplies a hidden route or an obstacle.
            const string refresh="Refresh this army and its destination.";
            if (view?.Meta is {BridgeVersion:"0.6.20",IsAlive:true,WorldSeed:null} &&
                result is {OrderResponse:"PlayerPathUnavailable",ActionType:"move_army",ValidationFrame:null,
                    ValidationStatus:null,ValidationReadings:null,EngineFailureFlags:null,FailureCode:null,
                    SubmittedTargetTile:null,SubmittedTargetKind:null,SubmittedVisibleSettlement:null,
                    EngagementReceipt:null,VerificationMessage:null} &&
                !string.IsNullOrWhiteSpace(cmd.ActionId) && cmd.ActionId==result.ActionId &&
                result.Message is refresh or "Incomplete player route. No order sent." or
                    "Player path request AiSnapshotBusy (transient AI snapshot lock contention). Retry shortly. No order sent." or
                    "Player path request Unavailable. No order sent." or "Player path request DispatchUnavailable. No order sent." or
                    "Player path request Stale. No order sent." or "Player path request Timeout. No order sent." or
                    "Player path request RequestFailed. No order sent.")
            {
                string unsent=result.Message==refresh?" No order sent.":"";
                return $"{unsent} You selected maxTurns={horizon}. No path verdict confirmed. "+
                    $"Refresh view_panel(tab=\"military\"). If still listed, check range:{army}:{horizon} for visible candidates only. No automatic retry.";
            }
            string scope="";
            if (view?.Meta is {IsAlive:true,WorldSeed:null,WorldWidth:>0,WorldHeight:>0} m &&
                view.UnavailableSections is {Count:0} && view.Map is {HexTilesIncluded:true} &&
                view.Map.ExploredHexTiles is {} known && !string.IsNullOrWhiteSpace(cmd.ActionId) &&
                FieldIdentity.Army(view,army) is {} actor && cmd.ActionId==result.ActionId && cmd.ActionType==result.ActionType &&
                int.TryParse(cmd.Parameters?.GetValueOrDefault("tileIndex"),NumberStyles.None,CultureInfo.InvariantCulture,out int tile) &&
                tile>=0 && tile<(long)m.WorldWidth*m.WorldHeight &&
                known.Where(h=>h!=null && h.TileIndex==tile).Take(2).ToArray() is [var destCell] &&
                destCell.Column==tile%m.WorldWidth && destCell.Row==tile/m.WorldWidth)
            {
                if (destCell.VisibilityState=="ExploredFogged")
                    scope=$" Your input map showed ({destCell.Column},{destCell.Row}) outside live sight (`OutsideLiveSight`).";
                else if (destCell.VisibilityState=="LiveVisible")
                    scope=DescribeLiveVisibleUnconfirmedPath(view,actor,destCell);
                if (scope.Length>0 && m.SandboxFrame>=0 && !string.IsNullOrWhiteSpace(m.GameId) &&
                    !string.IsNullOrWhiteSpace(m.LoadId) && actor.Column>=0 && actor.Column<m.WorldWidth &&
                    actor.Row>=0 && actor.Row<m.WorldHeight && actor.TileIndex==(long)actor.Row*m.WorldWidth+actor.Column)
                    scope=$" Own army {army} at ({actor.Column},{actor.Row}) on input F{m.SandboxFrame}."+scope;
            }
            if(scope.Length==0)scope=NonLiveRouteCell(view,cmd,result,army);
            if(!HasEngineFailureFlags(result))scope+=SelectedApproachAdvice.Declined(view,cmd,result);
            return $" You selected maxTurns={horizon}."+scope+
                $" Check range:{army}:{horizon} for visible waypoints. The missing path status does not establish a blocker or travel time. " +
                "Only you can choose a new destination or search horizon. No automatic retry.";
        }
        if (!FormationButtonChecks.Identifier(result.PathResultStatus))return "";
        string status=$"Player path status {result.PathResultStatus}.";
        string text=result.Message?.Contains(status,StringComparison.OrdinalIgnoreCase)==true ? "" : " "+status;
        var p=cmd.Parameters;
        if (p==null || !int.TryParse(p.GetValueOrDefault("maxTurns"),NumberStyles.None,
            CultureInfo.InvariantCulture,out int turns) || turns<=0)return text;
        text+=$" Search horizon {turns} turn(s).";
        if (cmd.ActionType=="goto_and_use_settler_ability" && result.PathResultStatus=="Fail")
            return text+SettlerPathHint(cmd,result,view,turns);
        if (cmd.ActionType=="move_army" && result.PathResultStatus=="Fail" &&
            !result.Succeeded && !result.IsTimeout && result.OutcomeKind==OrderOutcomeKind.Failed &&
            result.OrderResponse is "PlayerPathUnavailable" or "Invalid" && string.IsNullOrEmpty(result.OrderType) &&
            result.PostOrderResponse==null && result.PostOrderResponseValue==null &&
            !string.IsNullOrWhiteSpace(cmd.ActionId) && cmd.ActionId==result.ActionId && cmd.ActionType==result.ActionType &&
            ulong.TryParse(p.GetValueOrDefault("armyGuid"),NumberStyles.None,CultureInfo.InvariantCulture,out var source) &&
            source>0 && view?.Meta is {IsAlive:true,WorldSeed:null,WorldWidth:>0,WorldHeight:>0} meta &&
            view.UnavailableSections is {Count:0} && FieldIdentity.Army(view,source) is {} failActor &&
            int.TryParse(p.GetValueOrDefault("tileIndex"),NumberStyles.None,CultureInfo.InvariantCulture,out int dest) &&
            dest>=0 && dest<(long)meta.WorldWidth*meta.WorldHeight && view.Map?.HexTilesIncluded==true &&
            view.Map.ExploredHexTiles?.Where(h=>h?.TileIndex==dest).Take(2).ToArray() is [{VisibilityState:"LiveVisible"} h] &&
            h.Column==dest%meta.WorldWidth && h.Row==dest/meta.WorldWidth)
        {
            var obs=CollectLiveVisiblePathObservations(view,failActor,h,out _);
            text+=obs.Count>0
                ? $" Pathfinding to ({h.Column},{h.Row}) failed before an order was posted ({string.Join("; ",obs)}). The cause is unconfirmed. Check military targetId=range:{source}:{turns} for visible stops. Choose any new request explicitly."
                : $" Pathfinding to ({h.Column},{h.Row}) failed before an order was posted. The cause is unknown. Check military targetId=range:{source}:{turns} for visible stops. Choose any new request explicitly.";
        }
        if (result.PathResultStatus=="6")
            text+=" Pre-search check returned PathResultStatus=6 (IL: when own IsTrespassing is active, the destination requires detection bits rather than exploration bits alone; refresh visibility or check range:<armyId>:<turns>).";
        if (result.PathResultStatus=="Fail" && cmd.ActionType=="goto_and_join_battle" &&
            ulong.TryParse(p.GetValueOrDefault("armyGuid"),NumberStyles.None,CultureInfo.InvariantCulture,out var id) && id>0)
            text+=$" This was a path result. Battle admission was not tested. Check range:{id}:{turns} for visible edges and the direct join reading.";
        if (result.PathResultStatus=="Fail" && cmd.ActionType=="goto_and_create_battle" &&
            ulong.TryParse(p.GetValueOrDefault("attackerArmyGuid") ?? p.GetValueOrDefault("armyGuid"),NumberStyles.None,CultureInfo.InvariantCulture,out var atkId) && atkId>0)
        {
            string hostileHint = p.ContainsKey("acceptHostileAtDestination")
                ? ""
                : " Omitting acceptHostileAtDestination uses the game cursor default. acceptHostileAtDestination=true allows a foreign army at the path endpoint. Check battle_preview before changing options.";
            text+=$" This was a path result for attack(mode=\"move\"). Combat admission was not tested.{hostileHint} Check range:{atkId}:{turns} for visible stops.";
        }
        return text;
    }

    // The bridge returns these public zero-step failures before constructing the order.
    // Keep the original first line. Only repeat a selection from this player's input.
    private static string SettlerPathHint(GameActionCommandDto cmd,GameActionResultDto r,
        EmpireCompleteHumanView? v,int turns)
    {
        if (r is not {Succeeded:false,IsTimeout:false,OutcomeKind:OrderOutcomeKind.Failed,
            OrderResponse:"PlayerPathUnavailable",OrderType:"",PostOrderResponse:null,PostOrderResponseValue:null,
            FailureCode:null,ValidationFrame:null,ValidationStatus:null,ValidationReadings:null,EngineFailureFlags:null,
            VerificationMessage:null,SubmittedTargetTile:null,SubmittedTargetKind:null,SubmittedVisibleSettlement:null,
            EngagementReceipt:null,ObservedTargetImpact:null,ObservedTargetDeath:null,ObservedBattleMove:null,
            ObservedEndRound:null,ObservedEndDeployment:null,ObservedWallBreach:null,ObservedAirReport:null,
            ObservedDisband:null,ObservedLicenseChange:null,ObservedPingAcknowledgement:null,ObservedBuyout:null} ||
            r.Message is not ("Adjacent route search failed with native PathResultStatus=Fail (0 steps returned). No order sent." or
                "Direct adjacent step failed with native PathResultStatus=Fail (0 steps returned). No order sent.") ||
            string.IsNullOrWhiteSpace(cmd.ActionId) || cmd.ActionId!=r.ActionId || cmd.ActionType!=r.ActionType ||
            cmd.Parameters is not {Count:4} p || p.Keys.Any(k=>k is not ("armyGuid" or "unitGuid" or "tileIndex" or "maxTurns")) ||
            v?.Meta is not {BridgeVersion:"0.6.20",Turn:>0,EmpireIndex:>=0,EmpireGuid:>0,IsAlive:true,WorldSeed:null,
                SeatObservationSequence:>0,WorldWidth:>0,WorldHeight:>0} m ||
            !IdentifiedObservation(v) || m.CapturedAtUtc==default || m.CapturedAtUtc.Offset!=TimeSpan.Zero ||
            m.EmpireIndex>=m.NumberOfMajorEmpires || v.UnavailableSections is not {Count:0} ||
            v.Map is not {HexTilesIncluded:true,ExploredHexTiles:{} cells} map ||
            map.TotalWorldTiles!=(long)m.WorldWidth*m.WorldHeight || map.TotalWorldTiles>1000000 ||
            cells.Count!=map.ExploredTileCount)return "";

        var inv=CultureInfo.InvariantCulture;
        if (!ulong.TryParse(p["armyGuid"],NumberStyles.None,inv,out var id) || id.ToString(inv)!=p["armyGuid"] ||
            !ulong.TryParse(p["unitGuid"],NumberStyles.None,inv,out var unit) || unit.ToString(inv)!=p["unitGuid"] ||
            !int.TryParse(p["tileIndex"],NumberStyles.None,inv,out int tile) || tile.ToString(inv)!=p["tileIndex"] ||
            tile<0 || tile>=map.TotalWorldTiles || p["maxTurns"]!=turns.ToString(inv) ||
            FieldIdentity.Army(v,id) is not {IsLocked:false,AvailableUnitTags:{} tags} actor ||
            !tags.Any(t=>t?.StartsWith("Settler:",StringComparison.OrdinalIgnoreCase)==true) ||
            SettlerSelectionIssue(v,actor,p,false)!=null || actor.TileIndex==tile ||
            actor.Column!=actor.TileIndex%m.WorldWidth || actor.Row!=actor.TileIndex/m.WorldWidth)return "";
        int x=tile%m.WorldWidth,y=tile/m.WorldWidth;
        bool Visible(int index,int col,int row)=>cells.Where(c=>c==null || c.TileIndex==index ||
            c.Column==col && c.Row==row).Take(2).ToArray() is [{VisibilityState:"LiveVisible"} h] &&
            h.TileIndex==index && h.Column==col && h.Row==row;
        if (!Visible(actor.TileIndex,actor.Column,actor.Row) || !Visible(tile,x,y) ||
            HumankindArena.CliHost.LiveMapDatabase.EstimateWrappedHexDistance(
                actor.Column,actor.Row,x,y,m.WorldWidth,m.WorldWrap)!=1)return "";
        return FormattableString.Invariant($"\nFounding was not tested. Optional map_route(armyId=\"{id}\",x={x},y={y},maxTurns={turns}) checks visible routes only. No automatic retry.");
    }

    internal static string FormatVisibleFortificationBlocker(HexTileCompleteState? liveHex) =>
        FormatVisibleFortificationBlocker(liveHex, view: null);

    internal static string FormatVisibleFortificationBlocker(HexTileCompleteState? liveHex, EmpireCompleteHumanView? view)
    {
        if (liveHex==null || liveHex.VisibilityState!="LiveVisible")return "";
        var parts=new List<string>(3);
        if (!string.IsNullOrWhiteSpace(liveHex.DistrictName) && FormationButtonChecks.Identifier(liveHex.DistrictName))
            parts.Add($"visible district: {liveHex.DistrictName}");
        if (view!=null)
        {
            var ownMatches=view.Settlements?
                .Where(s=>s?.Districts!=null)
                .SelectMany(s=>s.Districts)
                .Where(d=>d!=null && d.TileIndex==liveHex.TileIndex && d.Column==liveHex.Column && d.Row==liveHex.Row)
                .Take(2)
                .ToArray();
            if (ownMatches is [var dist])
                parts.Add(dist.IsFortified ? "native IsFortified=True" : "native IsFortified=False");
            else if (view.Military?.ActiveBattles?.Any(b=>b?.ViewerTurn?.VisibleFortifications?.Any(vf=>vf!=null && vf.TileIndex==liveHex.TileIndex)==true)==true)
                parts.Add("visible battle fortification present");
        }
        var tags=new List<string>(3);
        string nf=liveHex.NodeFlags ?? "";
        if (nf.IndexOf("ClimbWall",StringComparison.OrdinalIgnoreCase)>=0)
            tags.Add("ClimbWall");
        if (nf.IndexOf("CannotClimbFortification",StringComparison.OrdinalIgnoreCase)>=0)
            tags.Add("CannotClimbFortification");
        if (nf.IndexOf("CannotCrossHostileFortifications",StringComparison.OrdinalIgnoreCase)>=0)
            tags.Add("CannotCrossHostileFortifications");
        if (tags.Count>0)
            parts.Add("visible destination flags: "+string.Join("|",tags));
        return string.Join("; ",parts);
    }

    private static string DescribeLiveVisibleUnconfirmedPath(
        EmpireCompleteHumanView view,
        ArmyCompleteState actor,
        HexTileCompleteState destCell)
    {
        var notes=CollectLiveVisiblePathObservations(view,actor,destCell,out bool originLive);
        string header=originLive
            ? $" Both origin and destination ({destCell.Column},{destCell.Row}) are LiveVisible; path result was withheld (exact cause unconfirmed)."
            : $" Destination ({destCell.Column},{destCell.Row}) is LiveVisible (origin outside live sight); path result was withheld (exact cause unconfirmed).";
        return notes.Count>0
            ? header+$" Current map observations: {string.Join("; ",notes)}."
            : header;
    }

    // Strictly already viewer-visible observations on LiveVisible tiles only (R26):
    // never reveals hidden fog steps, hidden/stealthed armies, or causal ZoC verdicts.
    private static List<string> CollectLiveVisiblePathObservations(
        EmpireCompleteHumanView view,
        ArmyCompleteState actor,
        HexTileCompleteState destCell,
        out bool originLive)
    {
        var known=view.Map?.ExploredHexTiles;
        static T? Unique<T>(IEnumerable<T>? source,Func<T,bool> match) where T:class =>
            source?.Where(v=>v!=null && match(v)).Take(2).ToArray() is [var row] ? row : null;
        var origin=Unique(known,h=>h.TileIndex==actor.TileIndex);
        if (origin?.VisibilityState!="LiveVisible" || origin.Column!=actor.Column || origin.Row!=actor.Row)
            origin=null;
        originLive=origin!=null;
        int viewer=view.Meta.EmpireIndex;
        int tile=destCell.TileIndex;
        var destNotes=new List<string>(4);
        var actorNotes=new List<string>(3);
        var adjNotes=new List<string>(4);
        var originNotes=new List<string>(2);
        var notes=new List<string>(8);
        string fort=FormatVisibleFortificationBlocker(destCell,view);
        if (fort.Length>0)
        {
            bool unlistedDistrict=!string.IsNullOrWhiteSpace(destCell.DistrictName) &&
                FormationButtonChecks.Identifier(destCell.DistrictName) &&
                !fort.Contains("native IsFortified=",StringComparison.Ordinal) &&
                !fort.Contains("visible battle fortification present",StringComparison.Ordinal);
            destNotes.Add(unlistedDistrict
                ? fort+"; district wall/fortification state not exposed here. A district alone does not confirm a combat target. battle_preview is read-only. attack requests combat"
                : fort);
        }
        if (destCell.IsWater && !actor.CanMoveOnWater)
            destNotes.Add($"destination is Water and armyId={actor.ArmyGuid} reports CanMoveOnWater={actor.CanMoveOnWater}");
        else if (!destCell.IsWater && string.Equals(actor.SpawnType,"Maritime",StringComparison.Ordinal))
            destNotes.Add($"destination is Land and armyId={actor.ArmyGuid} reports SpawnType={actor.SpawnType}");
        if (actor.IsLocked==true)
            actorNotes.Add($"armyId={actor.ArmyGuid} reports IsLocked=True");
        if (actor.Units is {Count:>0} units && units.All(u=>u!=null && u.MovementRatio==0f))
            actorNotes.Add($"armyId={actor.ArmyGuid} reports 0 remaining movement this turn");
        var arenaBattle=Unique(view.Military?.ActiveBattles,b=>b.BattleGuid!=0 && !b.IsFinished &&
            b.ViewerTurn?.EmpireIndex==viewer && (b.ViewerTurn.BattleState??"")== (b.BattleState??"") &&
            b.ViewerTurn.VisibleArenaTiles?.Contains(tile)==true);
        if (arenaBattle!=null)
        {
            bool isReinforceEdge=arenaBattle.ViewerTurn?.VisibleReinforcementEdges?.Contains(tile)==true;
            string edgeSuffix=isReinforceEdge
                ? $" (listed reinforcement perimeter edge of battleId={arenaBattle.BattleGuid}; map_route may report this edge blocked. Admission is checked separately. If this edge returned PlayerPathUnavailable, do not repeat move_reinforce without a new route. Use army_upkeep(op=reinforce) only if DirectJoin=true)"
                : (arenaBattle.ViewerTurn?.VisibleReinforcementEdges!=null
                    ? $" (interior arena tile of battleId={arenaBattle.BattleGuid}, not a listed reinforcement edge)"
                    : string.Empty);
            destNotes.Add($"destination ({destCell.Column},{destCell.Row}) is inside a visible active battle arena{edgeSuffix}");
        }
        bool Located(ArmyCompleteState a)=>a.ArmyGuid!=0 && a.TileIndex==tile && a.Column==destCell.Column && a.Row==destCell.Row;
        var foreign=Unique(view.Military?.VisibleForeignArmies,fa=>Located(fa) && fa.OwnerEmpireIndex>=0 &&
            fa.OwnerEmpireIndex!=viewer && fa.IsInvisible!=true &&
            (destCell.VisibleArmyGuid==fa.ArmyGuid || (destCell.VisibleArmyGuid==0 && fa.IsInvisible==false)));
        if (foreign!=null)
            destNotes.Add($"destination occupied by visible E{foreign.OwnerEmpireIndex} armyId={foreign.ArmyGuid}");
        var own=Unique(view.Military?.OwnArmies,a=>Located(a) && a.OwnerEmpireIndex==viewer && a.ArmyGuid!=actor.ArmyGuid);
        if (own!=null)
            destNotes.Add(HumankindArena.CliHost.LiveMapDatabase.OwnRouteMarkerGap(view,tile) ??
                $"destination occupied by own armyId={own.ArmyGuid}");
        if (origin?.Neighbors!=null)
        {
            if (Unique(origin.Neighbors,n=>n.TileIndex==tile && n.Column==destCell.Column && n.Row==destCell.Row) is {} edge)
            {
                if (edge.HasRidge==true)adjNotes.Add($"observed ridge between ({actor.Column},{actor.Row}) and ({destCell.Column},{destCell.Row})");
                if (origin.Elevation!=destCell.Elevation)adjNotes.Add($"elevation {origin.Elevation} → {destCell.Elevation}");
            }
            foreach (var n in origin.Neighbors)
            {
                if (n==null || n.TileIndex<0 || n.TileIndex==tile)continue;
                var nHex=Unique(known,h=>h.TileIndex==n.TileIndex && h.VisibilityState=="LiveVisible" &&
                    h.Column==n.Column && h.Row==n.Row);
                if (nHex==null)continue;
                var adjForeign=Unique(view.Military?.VisibleForeignArmies,fa=>
                    fa.ArmyGuid!=0 && fa.TileIndex==n.TileIndex && fa.Column==n.Column && fa.Row==n.Row &&
                    fa.OwnerEmpireIndex>=0 && fa.OwnerEmpireIndex!=viewer && fa.IsInvisible!=true &&
                    (nHex.VisibleArmyGuid==fa.ArmyGuid || (nHex.VisibleArmyGuid==0 && fa.IsInvisible==false)));
                if (adjForeign!=null)
                    adjNotes.Add($"visible E{adjForeign.OwnerEmpireIndex} armyId={adjForeign.ArmyGuid} occupies adjacent ({n.Column},{n.Row}) next to origin");
            }
        }
        void AddTerritoryAccess(HexTileCompleteState hex,string role,List<string> target)
        {
            if (hex.TerritoryIndex<0)return;
            var terr=Unique(view.Map?.ExploredTerritories,t=>t.TerritoryIndex==hex.TerritoryIndex);
            if (terr?.OwnerEmpireIndex is int owner && owner>=0 && owner!=viewer &&
                Unique(view.Diplomacy?.MajorRelations,r=>r.OtherEmpireIndex==owner)?.ViewerAccess is {} access &&
                access.ViewerEmpireIndex==viewer && access.PartnerEmpireIndex==owner)
            {
                string accessNote=!access.CanCrossTerritory
                    ? role=="Origin"
                        ? " (diplomatic border state only; engine checks destination territory and own IsTrespassing/CanTrespass flags — no exit-trap rule)"
                        : " (diplomatic border state only; own IsTrespassing/CanTrespass flags and EmpireDetectionBits apply for Expansionist trespass)"
                    : string.Empty;
                target.Add($"{role} territory E{owner} ViewerAccess.CanCrossTerritory={access.CanCrossTerritory}{accessNote}");
                if (!string.IsNullOrWhiteSpace(hex.DistrictName))
                    target.Add($"{role} ViewerAccess.CanCrossCity={access.CanCrossCity}");
            }
        }
        if (origin!=null && origin.TerritoryIndex!=destCell.TerritoryIndex)
            AddTerritoryAccess(origin,"Origin",originNotes);
        AddTerritoryAccess(destCell,"Destination",destNotes);
        if ((originNotes.Count>0 || destNotes.Any(n=>n.Contains("ViewerAccess.CanCrossTerritory=False",StringComparison.Ordinal))) &&
            (actor.OwnCondition!=null || actor.IsTrespassing))
        {
            string canT=actor.OwnCondition!=null ? actor.OwnCondition.CanTrespass.ToString() : "unknown";
            string demil=actor.OwnCondition!=null ? actor.OwnCondition.TrespassingDemilitarized.ToString() : "unknown";
            actorNotes.Add($"own trespass flags: IsTrespassing={actor.IsTrespassing}, CanTrespass={canT}, TrespassingDemilitarized={demil}");
        }
        if (destNotes.Count>0) { destNotes[0]="[Destination] "+destNotes[0]; notes.AddRange(destNotes); }
        if (actorNotes.Count>0) { actorNotes[0]="[Actor] "+actorNotes[0]; notes.AddRange(actorNotes); }
        if (adjNotes.Count>0) { adjNotes[0]="[Adjacent] "+adjNotes[0]; notes.AddRange(adjNotes); }
        if (originNotes.Count>0) { originNotes[0]="[Origin context] "+originNotes[0]; notes.AddRange(originNotes); }
        return notes;
    }
}
