using System.Globalization;
using System.Text;
using HumankindArena.Contracts;

namespace HumankindArena.CliHost;

public static partial class LiveMapDatabase
{
    // The live path service only emits engine observations. Older offline records have their own renderer.
    private static string FormatNativePath(EmpireCompleteHumanView view, ArmyCompleteState army,int x,int y,
        RoutePreviewResponseDto? answer) => RenderNativePath(view,army,x,y,answer,false);

    private static string RenderNativePath(EmpireCompleteHumanView view,ArmyCompleteState army,int x,int y,
        RoutePreviewResponseDto? answer,bool replyOnly)
    {
        const string missing="Route unavailable. Refresh this formation and destination.";
        var m=view.Meta;
        if (x<0 || y<0 || x>=m.WorldWidth || y>=m.WorldHeight || army.OwnerEmpireIndex!=m.EmpireIndex)return missing;
        if ((long)y*m.WorldWidth+x>int.MaxValue)return missing;
        int tile=y*m.WorldWidth+x;
        if (tile==army.TileIndex)return $"Army {army.ArmyGuid} is already at ({x},{y}). No route requested.";
        if (answer==null || answer.ViewerEmpireIndex!=m.EmpireIndex || answer.ArmyGuid!=army.ArmyGuid ||
            answer.TargetTileIndex!=tile || answer.OriginTileIndex!=army.TileIndex || answer.LoadId!=m.LoadId ||
            answer.Turn!=m.Turn || answer.Steps==null || answer.StepTileIndices==null || answer.TruncatedByUnexplored ||
            answer.Steps.Count!=answer.TotalSteps || answer.StepTileIndices.Count!=answer.TotalSteps)return missing;
        var destHex = FieldOperationRules.Visible(view, tile);
        // A terrain-only envelope contains no native path result. Render the
        // exact destination already known to this player, never a route under fog.
        if (answer.TerrainOnly && !answer.Succeeded && answer.ViewerEmpireIndex==m.EmpireIndex &&
            answer.ArmyGuid==army.ArmyGuid && answer.OriginTileIndex==army.TileIndex && answer.TargetTileIndex==tile &&
            answer.TotalSteps==0 && answer.UnexploredBoundaryTileIndex<0 && answer.TurnsRequired==null &&
            answer.PathResultStatus==null && answer.AStarResultStatus==null && answer.RequestStatus==null &&
            answer.EffectiveOptions==null && view.Map?.HexTilesIncluded==true &&
            FieldIdentity.Army(view,army.ArmyGuid)?.TileIndex==army.TileIndex)
        {
            var known=view.Map.ExploredHexTiles.Where(h=>h!=null && h.TileIndex==tile).Take(2).ToArray();
            if (known.Length==1 && known[0].Column==x && known[0].Row==y &&
                (known[0].VisibilityState=="ExploredFogged" || m.BridgeVersion=="0.6.20" && known[0].VisibilityState=="Detected") &&
                FormationButtonChecks.Identifier(known[0].TerrainType))
                return $"Route withheld outside live sight. Your explored map shows {known[0].TerrainType} at ({x},{y}). " +
                    "Travel time, path, costs and blockers are unknown. " +
                    "Check an existing GoTo in view_panel(tab=\"military\"). " +
                    (replyOnly
                        ? $"Read-only request with armyId={army.ArmyGuid}, x={x}, y={y} and an explicit maxTurns. Whole-army moves are unavailable in this reply. "
                        : $"For a new whole-army order use move_army with armyId={army.ArmyGuid}, x={x}, y={y} and an explicit maxTurns. The game must return a complete path to that cell. ") +
                    "No order sent.";
        }
        if (answer.RequestStatus is not (null or "Completed"))
            return answer.RequestStatus is "Stale" or "Timeout" or "Incomplete" or "DispatchUnavailable" or "RequestFailed"
                ? $"Route request {answer.RequestStatus}. No engine path verdict was confirmed." : missing;
        if (answer.TerrainOnly && destHex != null && RouteDisclosure.CurrentCell(view, tile))
        {
            var sbTerrain = new StringBuilder();
            bool originVisible = RouteDisclosure.CurrentCell(view, army.TileIndex);
            sbTerrain.Append(originVisible
                ? $"No confirmable LiveVisible route for Army {army.ArmyGuid} ({army.Column},{army.Row}) → ({x},{y}) "
                : $"No confirmable route for Army {army.ArmyGuid} ({army.Column},{army.Row}) → ({x},{y}) (origin outside live sight) ");
            sbTerrain.Append("(no steps or path status were disclosed). No order sent.");
            var terrainNotes = DescribeFailDestinationObservations(view, army, destHex, x, y, replyOnly);
            if (terrainNotes.Count > 0)
            {
                sbTerrain.AppendLine();
                sbTerrain.Append("Current map observations. ").Append(string.Join(". ", terrainNotes)).Append(". The path result remains unknown.");
            }
            return sbTerrain.ToString();
        }
        if (answer.TerrainOnly || destHex == null || !RouteDisclosure.CurrentCell(view,tile))
            return "Route withheld outside live sight. No current step cost, position or blocker is available.";
        for (int i=0;i<answer.Steps.Count;i++)
        {
            var step=answer.Steps[i];
            if (!RouteDisclosure.PublicStep(step) || step.StepIndex!=i || step.TileIndex!=answer.StepTileIndices[i] ||
                !RouteDisclosure.CurrentCell(view,step.TileIndex) || step.Column!=step.TileIndex%m.WorldWidth ||
                step.Row!=step.TileIndex/m.WorldWidth)return missing;
        }
        if (!FormationButtonChecks.Identifier(answer.PathResultStatus))
            return "No engine path status was returned. Refresh this formation and destination.";
        var sb=new StringBuilder($"## Army {army.ArmyGuid} · ({army.Column},{army.Row}) → ({x},{y})");
        sb.AppendLine();
        sb.AppendLine($"Player path status {answer.PathResultStatus}."+
            (answer.EffectiveOptions?.MaxTurns is int horizon ? $" Search horizon {horizon} turn(s)." : ""));
        if (answer.AStarResultStatus!=answer.PathResultStatus && FormationButtonChecks.Identifier(answer.AStarResultStatus))
            sb.AppendLine($"A* result {answer.AStarResultStatus}."+
                (answer.AStarResultStatus=="Success" && !answer.Succeeded ? " Search only. The player path status still applies." : ""));
        if (!answer.Succeeded || answer.PathResultStatus!="Success")
        {
            sb.Append("No complete route confirmed. No order sent.");
            if (answer.PathResultStatus == "6")
            {
                sb.AppendLine();
                sb.Append("Pre-search check returned PathResultStatus=6 (IL: when own IsTrespassing is active, the destination must satisfy detection bits rather than exploration bits alone; refresh visibility or check range:<armyId>:1).");
            }
            if (answer.PathResultStatus == "Fail")
            {
                var notes = DescribeFailDestinationObservations(view, army, destHex, x, y, replyOnly);
                if (notes.Count > 0)
                {
                    sb.AppendLine();
                    sb.Append("Current map observations. ").Append(string.Join(". ", notes)).Append(". The failure cause is unconfirmed.");
                }
                else
                {
                    sb.Append(" No specific blocker was reported.");
                }
            }
            else
            {
                var trespassHint = FormatOwnTrespassObservation(army);
                if (trespassHint.Length > 0)
                {
                    sb.AppendLine();
                    sb.Append(trespassHint);
                }
            }
            return sb.ToString();
        }
        if (answer.Steps.Count==0 || answer.Steps[^1].TileIndex!=tile || answer.Steps[^1].TurnIndex!=answer.TurnsRequired)
            return missing;
        sb.AppendLine($"Steps {answer.TotalSteps} · arrival turn index {answer.TurnsRequired}. {MovementPreviewText.Guidance}");
        string schedule=MovementPreviewText.RouteClock(answer,m.Turn);
        if(schedule.Length>0)sb.AppendLine(schedule);
        if (answer.RequestStatus=="Completed" && RouteDisclosure.CurrentCell(view,army.TileIndex) &&
            FieldIdentity.Army(view,army.ArmyGuid)?.TileIndex==army.TileIndex)
            sb.AppendLine(MovementPreviewText.ForeignEndpoint(view,army,answer) ??
                "This preview uses only currently visible tiles. move_army recalculates the route, so the steps and arrival time may change.");
        string seaSteps=RouteSeaStops.Format(view,army,answer);
        if(seaSteps.Length>0)sb.AppendLine(seaSteps);
        string crossing=MovementPreviewText.CrossedFormation(view,army,answer);
        if(crossing.Length>0)sb.AppendLine(crossing);
        if (answer.EffectiveOptions?.AcceptFriendlyAtDestination == true &&
            destHex.VisibilityState == "LiveVisible" && destHex.Column == x && destHex.Row == y)
        {
            var ownOccupant = view.Military?.OwnArmies?
                .Where(a => a != null && a.ArmyGuid != 0 && a.ArmyGuid != army.ArmyGuid &&
                    a.OwnerEmpireIndex == m.EmpireIndex && a.TileIndex == tile && a.Column == x && a.Row == y)
                .Take(2).ToArray();
            if (ownOccupant is [_] && destHex.VisibleArmyGuid==0 && OwnRouteMarkerGap(view,tile) is {} gap)
                sb.AppendLine($"- acceptFriendlyAtDestination=true affects pathfinding only. {gap}.");
            else if (ownOccupant is [var ownAtDest])
            {
                string distTag = FormationButtonChecks.Identifier(destHex.DistrictName) ? $" (district={destHex.DistrictName})" : string.Empty;
                sb.AppendLine($"- Note: acceptFriendlyAtDestination=true allowed pathfinding onto own armyId={ownAtDest.ArmyGuid} at ({x},{y}){distTag}, but native OrderGoTo rejects stopping on any tile occupied by another army (ArmyMap check runs before District/Settlement). " +
                    (replyOnly ? "Army transfers are unavailable in this reply."
                               : "Use army_transfer(op=\"merge\") or target an adjacent open hex."));
            }
        }
        for (int i=0;i<answer.Steps.Count;i++)
        {
            var step=answer.Steps[i];
            string cost=MovementPreviewText.RouteStep(answer,i);
            sb.AppendLine($"- T{step.TurnIndex} ({step.Column},{step.Row}) · {cost} · {step.TransitionFlags}");
        }
        return sb.ToString();
    }

    private static string FormatOwnTrespassObservation(ArmyCompleteState army)
    {
        if (army.OwnCondition == null && !army.IsTrespassing)
            return string.Empty;
        string canTrespass = army.OwnCondition != null ? army.OwnCondition.CanTrespass.ToString() : "unknown";
        string demil = army.OwnCondition != null ? army.OwnCondition.TrespassingDemilitarized.ToString() : "unknown";
        return $"Own trespass flags: IsTrespassing={army.IsTrespassing}, CanTrespass={canTrespass}, TrespassingDemilitarized={demil}";
    }

    private static List<string> DescribeFailDestinationObservations(
        EmpireCompleteHumanView view,
        ArmyCompleteState army,
        HexTileCompleteState destHex,
        int x,
        int y,
        bool replyOnly)
    {
        var destNotes = new List<string>(4);
        var actorNotes = new List<string>(3);
        var adjNotes = new List<string>(4);
        var originNotes = new List<string>(2);
        var notes = new List<string>(8);
        int viewer = view.Meta.EmpireIndex;
        int tile = destHex.TileIndex;

        // Fail describes the search, not the obstacle. Use exact rows only.
        // Never infer access from the absence of a treaty, a named state or a
        // height threshold. Keep the engine's diplomatic and map facts separate.
        if (view.Map?.HexTilesIncluded!=true || view.Map.ExploredHexTiles?.Count(h=>h?.TileIndex==tile)!=1 ||
            destHex.VisibilityState!="LiveVisible" || destHex.Column!=x || destHex.Row!=y)return notes;
        static T? Unique<T>(IEnumerable<T>? source,Func<T,bool> match) where T:class =>
            source?.Where(v=>v!=null && match(v)).Take(2).ToArray() is [var row] ? row : null;
        MajorDiplomaticRelationDto? Embassy(int owner)=>owner>=0 && owner!=viewer ?
            Unique(view.Diplomacy?.MajorRelations,r=>r.OtherEmpireIndex==owner) : null;
        string Relation(int owner)
        {
            var relation=Embassy(owner);
            if (relation==null)return "";
            string? state=relation.Conflict?.EffectiveState;
            if (string.IsNullOrWhiteSpace(state))state=relation.DiplomaticState;
            string value=FormationButtonChecks.Identifier(state) ? $" State={state}" : "";
            if (relation.IsAtWar is bool war)value+=war ? " (at war)" : " (not at war)";
            return value;
        }
        bool Located(ArmyCompleteState a)=>a.ArmyGuid!=0 && a.TileIndex==tile && a.Column==x && a.Row==y;
        var foreign=Unique(view.Military?.VisibleForeignArmies,fa=>Located(fa) && fa.OwnerEmpireIndex>=0 &&
            fa.OwnerEmpireIndex!=viewer && fa.IsInvisible != true &&
            (destHex.VisibleArmyGuid==fa.ArmyGuid || destHex.VisibleArmyGuid==0 && fa.IsInvisible==false));
        if (foreign!=null)
            destNotes.Add($"Destination ({x},{y}) is occupied by visible E{foreign.OwnerEmpireIndex} armyId={foreign.ArmyGuid}"+
                Relation(foreign.OwnerEmpireIndex)+
                ". Omission uses the game cursor. acceptHostileAtDestination=true allows a foreign army at the search endpoint, including an ally. "+
                "This option does not prove a path or permit combat");
        var own=Unique(view.Military?.OwnArmies,a=>Located(a) && a.OwnerEmpireIndex==viewer && a.ArmyGuid!=army.ArmyGuid);
        if (own!=null)destNotes.Add(OwnRouteMarkerGap(view,tile) ??
            $"Destination ({x},{y}) is occupied by own armyId={own.ArmyGuid}");

        string terrain=FormationButtonChecks.Identifier(destHex.TerrainType) ? $" (`{StripPrefix(destHex.TerrainType,"TerrainType_")}`)" : "";
        if (destHex.IsWater)
            destNotes.Add($"Destination ({x},{y}) is Water{terrain} and armyId={army.ArmyGuid} reports CanMoveOnWater={army.CanMoveOnWater}");
        else if (string.Equals(army.SpawnType,"Maritime",StringComparison.Ordinal))
            destNotes.Add($"Destination ({x},{y}) is Land{terrain} and armyId={army.ArmyGuid} reports SpawnType={army.SpawnType}");
        if (!string.IsNullOrWhiteSpace(destHex.NodeFlags) &&
            destHex.NodeFlags.Split(',',StringSplitOptions.TrimEntries).All(FormationButtonChecks.Identifier))
            destNotes.Add($"NodeFlags={destHex.NodeFlags}");
        if (army.IsLocked == true)
            actorNotes.Add($"Army {army.ArmyGuid} reports IsLocked=True");
        if (army.Units is { Count: > 0 } units && units.All(u => u != null && u.MovementRatio == 0f))
            actorNotes.Add($"Army {army.ArmyGuid} reports 0 remaining movement this turn");
        var arenaBattle = Unique(view.Military?.ActiveBattles,b => b.BattleGuid!=0 && !b.IsFinished &&
            b.ViewerTurn?.EmpireIndex == viewer && (b.ViewerTurn.BattleState??"")== (b.BattleState??"") &&
            b.ViewerTurn.VisibleArenaTiles?.Contains(tile) == true);
        if (arenaBattle != null)
        {
            bool isReinforceEdge = arenaBattle.ViewerTurn?.VisibleReinforcementEdges?.Contains(tile) == true;
            string edgeSuffix = isReinforceEdge
                ? $" (listed reinforcement perimeter edge of battleId={arenaBattle.BattleGuid}; listing an edge does not prove a path. Admission is checked separately. " +
                    (replyOnly ? "Check range:<armyId>:<turns>. Reinforcement orders are unavailable in this reply.)"
                               : "Check range:<armyId>:<turns> for a visible edge listed as a stop before move_reinforce, or wait for a change. " +
                                 "Use army_upkeep(op=reinforce) only if DirectJoin=true at the current tile. Heed any position refusal)")
                : (arenaBattle.ViewerTurn?.VisibleReinforcementEdges != null
                    ? $" (interior arena tile of battleId={arenaBattle.BattleGuid}, not a listed reinforcement edge)"
                    : string.Empty);
            destNotes.Add($"Destination ({x},{y}) is inside a visible active battle arena{edgeSuffix}");
        }
        var origin=Unique(view.Map.ExploredHexTiles,h=>h.TileIndex==army.TileIndex);
        if (origin?.VisibilityState=="LiveVisible" && origin.Column==army.Column && origin.Row==army.Row)
        {
            if (Unique(origin.Neighbors,n=>n.TileIndex==tile && n.Column==x && n.Row==y) is {} edge)
            {
                if (edge.HasRidge==true)adjNotes.Add($"Observed ridge between ({army.Column},{army.Row}) and ({x},{y})");
                if (origin.Elevation!=destHex.Elevation)adjNotes.Add($"Elevation {origin.Elevation} → {destHex.Elevation}");
            }
            if (origin.Neighbors != null)
            {
                foreach (var n in origin.Neighbors)
                {
                    if (n == null || n.TileIndex < 0 || n.TileIndex == tile) continue;
                    var nHex = Unique(view.Map.ExploredHexTiles, h => h.TileIndex == n.TileIndex &&
                        h.VisibilityState == "LiveVisible" && h.Column == n.Column && h.Row == n.Row);
                    if (nHex == null) continue;
                    var adjForeign = Unique(view.Military?.VisibleForeignArmies, fa =>
                        fa.ArmyGuid != 0 && fa.TileIndex == n.TileIndex && fa.Column == n.Column && fa.Row == n.Row &&
                        fa.OwnerEmpireIndex >= 0 && fa.OwnerEmpireIndex != viewer && fa.IsInvisible != true &&
                        (nHex.VisibleArmyGuid == fa.ArmyGuid || (nHex.VisibleArmyGuid == 0 && fa.IsInvisible == false)));
                    if (adjForeign != null)
                        adjNotes.Add($"Visible E{adjForeign.OwnerEmpireIndex} armyId={adjForeign.ArmyGuid} occupies adjacent ({n.Column},{n.Row}) next to origin{Relation(adjForeign.OwnerEmpireIndex)}");
                }
            }
            if (origin.TerritoryIndex>=0 && origin.TerritoryIndex!=destHex.TerritoryIndex)
            {
                var origTerr=Unique(view.Map.ExploredTerritories,t=>t.TerritoryIndex==origin.TerritoryIndex);
                if (origTerr?.OwnerEmpireIndex is int origOwner && Embassy(origOwner)?.ViewerAccess is {} origAccess &&
                    origAccess.ViewerEmpireIndex==viewer && origAccess.PartnerEmpireIndex==origOwner)
                {
                    string accessNote = !origAccess.CanCrossTerritory
                        ? " (diplomatic border state only; engine checks destination territory and own IsTrespassing/CanTrespass flags — no exit-trap rule)"
                        : string.Empty;
                    originNotes.Add($"Origin territory E{origOwner} ViewerAccess.CanCrossTerritory={origAccess.CanCrossTerritory}{accessNote}");
                    if (!string.IsNullOrWhiteSpace(origin.DistrictName))
                        originNotes.Add($"Origin ViewerAccess.CanCrossCity={origAccess.CanCrossCity}");
                }
            }
        }
        var territory=destHex.TerritoryIndex<0 ? null :
            Unique(view.Map.ExploredTerritories,t=>t.TerritoryIndex==destHex.TerritoryIndex);
        if (territory?.OwnerEmpireIndex is int owner && Embassy(owner)?.ViewerAccess is {} access &&
            access.ViewerEmpireIndex==viewer && access.PartnerEmpireIndex==owner)
        {
            string accessNote = !access.CanCrossTerritory
                ? " (diplomatic border state only; own IsTrespassing/CanTrespass flags and EmpireDetectionBits apply for Expansionist trespass). This flag alone establishes neither passage nor a blocker"
                : string.Empty;
            destNotes.Add($"Destination territory E{owner} ViewerAccess.CanCrossTerritory={access.CanCrossTerritory}{accessNote}");
            if (!string.IsNullOrWhiteSpace(destHex.DistrictName))
                destNotes.Add($"ViewerAccess.CanCrossCity={access.CanCrossCity}");
        }
        if (originNotes.Count > 0 || destNotes.Any(n => n.Contains("ViewerAccess.CanCrossTerritory=False", StringComparison.Ordinal)))
        {
            string trespass = FormatOwnTrespassObservation(army);
            if (trespass.Length > 0) actorNotes.Add(trespass);
        }
        if (!(army.Units is { Count: > 0 } allUnits && allUnits.All(u => u != null && u.MovementRatio == 0f)) &&
            EnginePanelInspector.RemainingMovement(army) is float remMp && remMp > 0f)
        {
            string mpText = EnginePanelInspector.FormatArmyMpDisplay(remMp, army.MovementSpeed);
            if (mpText != "Unknown")
                actorNotes.Add($"Army {army.ArmyGuid} reports remaining MP={mpText} this turn (horizon/terrain cost not inferred)");
        }

        // Group Destination and Actor ahead of Origin context so direct occupancy/blockers are never buried behind ambient border status.
        if (destNotes.Count > 0)
        {
            destNotes[0] = "[Destination] " + destNotes[0];
            notes.AddRange(destNotes);
        }
        if (actorNotes.Count > 0)
        {
            actorNotes[0] = "[Actor] " + actorNotes[0];
            notes.AddRange(actorNotes);
        }
        if (adjNotes.Count > 0)
        {
            adjNotes[0] = "[Adjacent] " + adjNotes[0];
            notes.AddRange(adjNotes);
        }
        if (originNotes.Count > 0)
        {
            originNotes[0] = "[Origin context] " + originNotes[0];
            notes.AddRange(originNotes);
        }
        return notes;
    }
}
