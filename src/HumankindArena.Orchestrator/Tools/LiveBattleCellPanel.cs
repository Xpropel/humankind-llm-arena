using System.Globalization;
using System.Text;
using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator.Tools;

internal static class LiveBattleCellPanel
{
    internal static string ObservedBattlePhaseContext(EmpireCompleteHumanView view, int seat, int turn, string[] parts)
    {
        if (view?.Meta == null || seat < 0 || view.Meta.EmpireIndex != seat || view.Meta.Turn != turn ||
            parts == null || parts.Length < 2 || !parts[0].Equals("battle", StringComparison.OrdinalIgnoreCase) ||
            !ulong.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out ulong battleId) || battleId == 0)
            return string.Empty;
        var battle = TacticalRules.Find(view, battleId);
        if (battle == null) return string.Empty;
        string state = string.IsNullOrWhiteSpace(battle.BattleState) ? "unknown" : battle.BattleState;
        string role = battle.ViewerTurn != null && battle.ViewerTurn.EmpireIndex == seat &&
            !string.IsNullOrWhiteSpace(battle.ViewerTurn.ViewerRole)
            ? battle.ViewerTurn.ViewerRole
            : "unknown";
        return $" Observed battle {battle.BattleGuid}: BattleState={state}, ViewerRole={role}.";
    }

    // The map prints cells as (x,y). Accept that explicit pair on the
    // read-only cursor as well as x:y. Never split a battle, unit or tile ID.
    private static bool ExpandMapPairs(ref string[] parts)
    {
        if (!parts.Any(x=>x.Contains(',')))return true;
        if (parts.Length<4 || !parts[0].Equals("battle",StringComparison.OrdinalIgnoreCase))return false;
        bool actors=parts[2].Equals("attacks",StringComparison.OrdinalIgnoreCase);
        if (!actors && !parts[2].Equals("unit",StringComparison.OrdinalIgnoreCase))return false;
        int first=actors?3:4;
        if (parts.Length<=first || parts.Take(first).Any(x=>x.Contains(',')))return false;
        var result=new List<string>(parts.Take(first));
        int i=first;
        bool Pair(string value)
        {
            string[] cell=value.Split(',',StringSplitOptions.TrimEntries);
            if (cell.Length!=2 || cell.Any(s=>s.Length==0 || s.Any(c=>c<'0'||c>'9') ||
                !int.TryParse(s,NumberStyles.None,CultureInfo.InvariantCulture,out _)))return false;
            result.AddRange(cell);
            return true;
        }
        if (!Pair(parts[i++]))return false;
        if (i<parts.Length && !actors)
        {
            string suffix=parts[i++];result.Add(suffix);
            if (suffix.Equals("via",StringComparison.OrdinalIgnoreCase))
            {
                if (i>=parts.Length || !Pair(parts[i++]))return false;
                if (i<parts.Length && parts[i].Equals("around",StringComparison.OrdinalIgnoreCase))result.Add(parts[i++]);
            }
            else if (!suffix.Equals("around",StringComparison.OrdinalIgnoreCase) &&
                     !suffix.Equals("approaches",StringComparison.OrdinalIgnoreCase))return false;
        }
        if (i!=parts.Length)return false;
        parts=result.ToArray();
        return true;
    }

    private static string? OwnHighlightBlock(EmpireCompleteHumanView v,int seat,int turn,ulong id,ulong actor)
    {
        if(seat<0 || v.Meta.EmpireIndex!=seat || v.Meta.Turn!=turn || v.Meta.SandboxFrame<0 || !v.Meta.IsAlive ||
            v.Meta.WorldSeed.HasValue || v.Meta.CapturedAtUtc==default || v.Meta.WorldWidth<=0 || v.Meta.WorldHeight<=0 ||
            v.Meta.SeatObservationSequence is not >0 || string.IsNullOrWhiteSpace(v.Meta.GameId) ||
            string.IsNullOrWhiteSpace(v.Meta.LoadId) || v.UnavailableSections is not {Count:0} ||
            TacticalRules.Find(v,id) is not {} b || b.BattleState!="ContenderRound" || !TacticalRules.IsOurPhase(b,seat) ||
            !BattleCellVisibility.Current(b,seat) || b.ViewerTurn?.OwnContenderVerified!=true || b.ViewerTurn.ForceAIControl!=false ||
            b.Report?.Units==null || b.Report.SimulationBattleState!=b.BattleState)return null;
        var own=b.Report.Units.Where(u=>u!=null && u.BattleUnitGuid==actor).Take(2).ToArray();
        if(own is not [var selected] || selected.EmpireIndex!=seat || !selected.IsVisibleToViewer ||
            selected.UnitGuid==0 || selected.IsDead || selected.ViewerTurn==null)return null;
        if(selected.BattleUnitState is "Reserve" or "Deploying" &&
            b.Report.Units.Count(u=>u!=null && u.IsVisibleToViewer && u.EmpireIndex==seat && u.UnitGuid==selected.UnitGuid)==1 &&
            ReserveQueueChecks.Find(b,seat,actor)!=null)return "(reason=reserve_queue)";
        return !selected.IsUndeployed && selected.BattleUnitState=="Deployed" &&
            selected.TileIndex>=0 && selected.TileIndex<(long)v.Meta.WorldWidth*v.Meta.WorldHeight &&
            selected.ViewerTurn.IsTurnFinished==true ? "(reason=unit_finished)":null;
    }

    // Combat lists require a combat round. The same actor can still have a
    // placement cursor during deployment. Do not issue a preview for a list.
    private static ToolProcessOutcome? DeploymentOnly(EmpireCompleteHumanView v,int seat,int turn,string[] parts)
    {
        bool moves=parts[4].Equals("moves",StringComparison.OrdinalIgnoreCase);
        if (v?.Meta==null || moves && v.Meta.BridgeVersion!="0.6.20")return null;
        if (!parts[0].Equals("battle",StringComparison.OrdinalIgnoreCase) ||
            !parts[2].Equals("unit",StringComparison.OrdinalIgnoreCase) ||
            !ulong.TryParse(parts[1],NumberStyles.None,CultureInfo.InvariantCulture,out ulong id) ||
            !ulong.TryParse(parts[3],NumberStyles.None,CultureInfo.InvariantCulture,out ulong actor) ||
            seat<0 || v.Meta.EmpireIndex!=seat || v.Meta.Turn!=turn || !v.Meta.IsAlive || v.Meta.WorldSeed.HasValue ||
            v.Meta.SandboxFrame<0 || v.Meta.SeatObservationSequence is not >0 || v.Meta.CapturedAtUtc==default ||
            v.UnavailableSections is not {Count:0} || TacticalRules.Find(v,id) is not {BattleState:"Deployment"} b ||
            !BattleCellVisibility.Current(b,seat) || !TacticalRules.IsOurPhase(b,seat) || b.ViewerTurn.AutoDeploy!=false ||
            moves && !BattleCellGuidance.BoundDeployment(v,b) ||
            TacticalRules.Select(v,id,actor,-1,"inspect") is not {} q || !TacticalRules.LiveCell(v,b,q.From) ||
            TacticalRules.UnitAt(b,q.From) is not {BattleUnitState:"Deployed"} own || own.UnitGuid==0 ||
            own.BattleUnitGuid!=actor || own.Column!=q.From%v.Meta.WorldWidth || own.Row!=q.From/v.Meta.WorldWidth)return null;
        if (moves && b.Report.Units.Count(u=>u.UnitGuid==own.UnitGuid)!=1)return null;
        if (DeploymentMenu.Missing(v,b,q.From) is {} reason)
            return new(false,$"ERROR [BattleCellUnavailable] Deployment: {reason} "+
                (moves ? "" : "(reason=deployment_only) Attacks require your combat round. ")+
                "Check the roster. No preview requested. No order sent.",new(),v,"BattleCellUnavailable","military");
        if (moves)
            return new(false,$"ERROR [BattleCellUnavailable] Deployment: use battle:{id}:unit:{actor} for placement. "+
                "No preview requested. No order sent.",new(),v,"BattleCellUnavailable","military");
        return new(false,$"ERROR [BattleCellUnavailable] Battle {id} is in Deployment. (reason=deployment_only) "+
            $"Use battle:{id}:unit:{actor} for this unit's placement options. "+
            "Attack highlights and targets require an eligible unit in your combat round. No preview requested. No order sent.",
            new(),v,"BattleCellUnavailable","military");
    }

    internal static async Task<ToolProcessOutcome> ReadAsync(EmpireCompleteHumanView view, int seat, int turn,
        string selector, string? page, Func<BattleCellRequest, CancellationToken, Task<BattleCellResult?>>? inspect, CancellationToken ct,
        Func<BattleCellRequest,CancellationToken,Task<BattleTargetHighlights?>>? highlights=null,
        Func<IReadOnlyList<BattleCellRequest>,CancellationToken,Task<BattleCellResult?[]?>>? inspectBatch=null)
    {
        const string key = "military";
        string[] parts = selector.Split(':', StringSplitOptions.TrimEntries);
        if (parts[0].Equals("battle",StringComparison.OrdinalIgnoreCase) &&
            parts.Skip(1).Any(p=>p.Equals("battle",StringComparison.OrdinalIgnoreCase)))
            return new(false,
                "ERROR [InvalidBattleSelector] The battle prefix occurs more than once in targetId. " +
                "Send one complete targetId with exactly one battle:<battleId> prefix. " +
                "For highlights use battle:<battleId>:unit:<battleUnitId>:around only during your ContenderRound. " +
                "For a single cell use battle:<battleId>:unit:<battleUnitId>:<x>:<y>. " +
                "Use IDs from your current military roster. No preview requested. No order sent.",
                new(),view,"InvalidBattleSelector",key);
        if (!ExpandMapPairs(ref parts) || parts.Length==5 &&
            parts[2].Equals("unit",StringComparison.OrdinalIgnoreCase) &&
            parts[4].Equals("approaches",StringComparison.OrdinalIgnoreCase))
            return new(false,"ERROR [InvalidBattleSelector] Give an explicit visible target cell. Use battle:<battleId>:attacks:<x>,<y> "+
                "or battle:<battleId>:unit:<unitId>:<x>,<y> followed by :approaches or :via:<x>,<y> if needed. "+
                "The x:y form also works. No preview requested. No order sent.",new(),view,"InvalidBattleSelector",key);
        string phaseContext = ObservedBattlePhaseContext(view, seat, turn, parts);
        string ContextReason()=>BattleCellGuidance.OutsideInput(view,seat,turn,parts)
            ? "(reason=wrong_phase)":"(reason=selection_unconfirmed)";
        ToolProcessOutcome Reject() => new(false,
            "ERROR [BattleCellUnavailable]: Refresh your participant battle. Use the current acting unit and a visible cell during deployment or your own round. " + ContextReason() +
            phaseContext + " No order sent.",
            new(), view, "BattleCellUnavailable", key);
        if(inspect!=null && BattleCellGuidance.RoundAcknowledgement(view,seat,turn,parts) is {} ack)return ack;
        if(inspect!=null && BattleCellGuidance.PausedList(view,seat,turn,parts,page) is {} paused)return paused;
        if(inspect!=null && BattleCellGuidance.WaitingForInput(view,seat,turn,parts,page) is {} wait)return wait;
        bool around=parts[^1].Equals("around",StringComparison.OrdinalIgnoreCase);
        if (parts.Length==5 && inspect!=null && (around && highlights!=null ||
            parts[4].Equals("targets",StringComparison.OrdinalIgnoreCase) ||
            parts[4].Equals("moves",StringComparison.OrdinalIgnoreCase) && (page==null || page.Trim()=="1")) &&
            DeploymentOnly(view,seat,turn,parts) is {} deployment)return deployment;
        if (around)
        {
            if (parts.Length is not (5 or 7 or 10) || highlights==null)return Reject();
            parts=parts[..^1];
        }
        if (parts.Length==5 && parts[4].Equals("moves",StringComparison.OrdinalIgnoreCase))
            return await LiveBattleMoves.ReadAsync(view,seat,turn,parts,page,inspect,ct,inspectBatch);
        if (parts.Length==5)
            return await LiveBattleChoices.ReadAsync(view,seat,turn,parts,page,inspect,ct,inspectBatch);
        if (inspect == null || seat < 0 || view.Meta.EmpireIndex != seat || view.Meta.Turn != turn ||
            parts.Length is not (4 or 6 or 7 or 9) || !parts[0].Equals("battle", StringComparison.OrdinalIgnoreCase) ||
            !parts[2].Equals("unit", StringComparison.OrdinalIgnoreCase) ||
            !ulong.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out ulong battle) ||
            !ulong.TryParse(parts[3], NumberStyles.None, CultureInfo.InvariantCulture, out ulong unit))
            return Reject();
        int width = view.Meta.WorldWidth, tile = -1;
        int? via = null;
        int? ParseCell(int start)
        {
            if (!int.TryParse(parts[start], NumberStyles.None, CultureInfo.InvariantCulture, out int x) || x >= width ||
                !int.TryParse(parts[start + 1], NumberStyles.None, CultureInfo.InvariantCulture, out int y) ||
                y >= view.Meta.WorldHeight || (long)y * width + x > int.MaxValue) return null;
            return y * width + x;
        }
        if (parts.Length >= 6)
        {
            if (ParseCell(4) is not int selected) return Reject();
            tile = selected;
            if (parts.Length==7)
            {
                if (!parts[6].Equals("approaches",StringComparison.OrdinalIgnoreCase))return Reject();
                return BattleCellGuidance.Denied(view,battle,unit,tile) ??
                    await LiveBattleApproaches.ReadAsync(view,seat,turn,battle,unit,tile,page,inspect,ct,inspectBatch);
            }
            if (parts.Length == 9)
            {
                if (!parts[6].Equals("via", StringComparison.OrdinalIgnoreCase) || ParseCell(7) is not int approach)
                    return Reject();
                via = approach;
            }
        }
        var request = TacticalRules.Select(view, battle, unit, tile, "inspect", 0, via);
        if (request==null && BattleCellGuidance.Denied(view,battle,unit,tile,via) is {} denied)return denied;
        if (around)
        {
            if (request==null || !BattleHighlightChecks.CanQuery(view,request))
            {
                string? aroundStatus=BattleObservation.Describe(view,battle,unit,tile);
                string why=aroundStatus ?? TacticalRules.SelectionProblem(view,battle,unit,tile,"inspect");
                string reason=tile<0 && aroundStatus!=null
                    ? OwnHighlightBlock(view,seat,turn,battle,unit) ?? ContextReason() : ContextReason();
                return new(false,$"ERROR [BattleCellUnavailable] {why} Highlights need your deployed, idle unit " +
                    $"in your current round. {reason} Do not repeat :around until the unit or phase changes. Check battle:{battle}:roster. No preview requested. No order sent.",
                    new(),view,"BattleCellUnavailable",key);
            }
            ct.ThrowIfCancellationRequested();
            var overlay=await highlights!(request,ct);
            ct.ThrowIfCancellationRequested();
            if (!BattleHighlightChecks.Safe(view,request,overlay))
                return new(false,$"No current visible target highlight confirmed for your unit {unit}. " +
                    $"The target list is unknown. (reason=highlight_unconfirmed) Do not repeat :around on this same frame; check battle:{battle}:unit:{unit}:targets or battle:{battle}:roster. No order sent.",
                    new(),view,"BattleCellUnavailable",key);
            string At(int pos)=>$"({pos%width},{pos/width})";
            string targetLine = overlay!.Tiles.Count == 0
                ? "Visible highlighted targets: none"
                : $"Visible highlighted targets {string.Join(" ", overlay.Tiles.Select(At))}";
            var cursor=overlay.Cursor;
            string route=request.To<0
                ? (cursor.Reachable.Count>0
                    ? $"Visible reachable cells {string.Join(" ",cursor.Reachable.Select(At))} | MoveCandidates only; inspect one cell to confirm Move/Swap/Attack.\n"
                    : "No visible destination returned. | MoveCandidates: none.\n")
                : cursor.Path.Count>0 ? "Selected path "+string.Join(" → ",cursor.Path.Select(At))+"\n" : "";
            string feedback=$"Battle {battle} | own battleUnitId={unit} | cursor preview from {At(overlay.OriginTileIndex)} | frame=F{cursor.SandboxFrame}\n"+
                targetLine + " | HighlightTargets only (Qualification=Hostile|EmptyTile); does NOT guarantee a legal cursor action on every cell.\n" + route +
                "SingleCellCursor: not queried by :around (call battle:" + battle + ":unit:" + unit + ":<x>:<y> for one cell). Read only.";
            if (request.To<0 && cursor.SandboxFrame==view.Meta.SandboxFrame &&
                BattleCellGuidance.Preview(view,battle,unit) is { Length:>0 } bands)feedback+="\n"+bands;
            if (!PanelPages.ReadSelection(feedback,page,out var outputText,false))return new(false,outputText,new(),view,"InvalidPage",key);
            return new(true,outputText,new(),view,TargetKey:key);
        }
        if (request==null && via.HasValue)
            return BattleCellGuidance.Unconfirmed(view,battle,unit,tile,via,true) ?? Reject();
        if (request==null && BattleObservation.Describe(view,battle,unit,tile) is { } status)
        {
            if (!PanelPages.ReadSelection(status,page,out var shown,false))return new(false,shown,new(),view,"InvalidPage",key);
            return new(true,shown,new(),view,TargetKey:key);
        }
        if (request == null)
        {
            if(BattleCellGuidance.Unconfirmed(view,battle,unit,tile,null,false) is {} failure)return failure;
            string problem = TacticalRules.SelectionProblem(view, battle, unit, tile, "inspect");
            string context = phaseContext.Length > 0 && !problem.Contains("BattleState=", StringComparison.Ordinal) ? phaseContext : "";
            return new(false, "ERROR [BattleCellUnavailable]: " + problem + context + " " + ContextReason() + " Do not repeat this same selector until state changes.", new(), view, "BattleCellUnavailable", key);
        }
        ct.ThrowIfCancellationRequested();
        // Preserve a separate read-only selection across the await. It cannot authorize an order.
        var at=view.Meta;
        var clock=(at.SandboxFrame,at.SeatObservationSequence,at.CapturedAtUtc,at.WorldWidth,at.WorldHeight,at.WorldWrap);
        bool deploymentInput=request.Phase=="Deployment";
        bool viaContact=via.HasValue && request.Target?.StartsWith("visible:",StringComparison.Ordinal)==true;
        var choice=viaContact && via is int selectedVia ? BattleCellGuidance.ViaChoice(view,seat,turn,battle,unit,tile,selectedVia,request) : null;
        var moving=tile>=0 && !via.HasValue && request.Target=="open" &&
            LiveBattleMoves.Actor(view,seat,turn,battle,unit)
            ? TacticalRules.Select(view,battle,unit,tile,TacticalRules.Move) : null;
        var answer = await inspect(request, ct);
        ct.ThrowIfCancellationRequested();
        if (answer == null || !TacticalRules.SafeAnswer(view, request, answer))
        {
            if(tile<0 && !deploymentInput)
            {
                bool bound=view.Meta is {} m &&
                    (m.SandboxFrame,m.SeatObservationSequence,m.CapturedAtUtc,m.WorldWidth,m.WorldHeight,m.WorldWrap)==clock &&
                    LiveBattleMoves.Actor(view,seat,turn,battle,unit) &&
                    TacticalRules.Same(request,TacticalRules.Select(view,battle,unit,-1,"inspect"));
                return new(false,"ERROR [BattleCellUnavailable] "+LiveBattleMoves.UnconfirmedRange(bound ? battle : null)+
                    " (reason=no_usable_cursor) No order sent.",new(),view,"BattleCellUnavailable",key);
            }
            var current=TacticalRules.Find(view,battle);
            bool ownOccupied=tile>=0 && TacticalRules.UnitAt(current,tile)?.EmpireIndex==seat;
            string message=ownOccupied
                ? "The selected cell contains your own unit. No legal swap was returned. Do not repeat this cell; inspect battle:" + battle + ":unit:" + unit + " for open destinations or pick another unit."
                : "The engine returned no usable cursor action. Do not repeat this same cell unless the unit moves or the phase changes.";
            string reason=BattleRestrictionDetail.Explain(view,request,answer);
            if (reason.Length>0)
            {
                // A verified negative decision is a successful cursor inspection.
                // No action is posted and no unknown failure is turned into an answer.
                string feedback=$"Battle {battle} | actor {unit} | visible cell ({tile%width},{tile/width}). " +
                    reason+" No attack offered. No order sent.";
                if (answer?.SandboxFrame==view.Meta.SandboxFrame && current!=null &&
                    TacticalRules.SightScope(view,current,tile) is {Length:>0} source)feedback+=" "+source;
                if (answer?.ActorRestriction is "NeedToMoveFirst" or "TooFar" or "OutOfRangeNoMove")
                    feedback+=$" Inspect battle:{battle}:unit:{unit} for current movement choices. Recheck after any move.";
                if (!PanelPages.ReadSelection(feedback,page,out var shown,false))return new(false,shown,new(),view,"InvalidPage",key);
                return new(true,shown,new(),view,TargetKey:key);
            }
            if (deploymentInput)
            {
                string? missing=view.Meta.BridgeVersion!="0.6.20" ? null :
                    current!=null && current.BattleState==request.Phase &&
                    (view.Meta.SandboxFrame,view.Meta.SeatObservationSequence,view.Meta.CapturedAtUtc,
                        view.Meta.WorldWidth,view.Meta.WorldHeight,view.Meta.WorldWrap)==clock &&
                    TacticalRules.Same(request,TacticalRules.Select(view,battle,unit,tile,"inspect",0,via))
                    ? DeploymentMenu.Missing(view,current,request.From) : $"Refresh battle:{battle}:roster before another selection.";
                string next=missing ?? (tile>=0 ? $"Check battle:{battle}:unit:{unit} for the placement area."
                    : $"Check battle:{battle}:roster before another selection.");
                return new(false,$"ERROR [BattleCellUnavailable] Deployment input F{clock.SandboxFrame}. "+
                    $"Placement cursor unconfirmed (reason=no_usable_cursor). {next} "+
                    "Attack previews require your combat round. No order sent.",new(),view,"BattleCellUnavailable",key);
            }
            if(viaContact && via is int attemptedVia)
                return BattleCellGuidance.ViaUnavailable(view,seat,turn,battle,unit,tile,attemptedVia,request,choice,
                    (view.Meta.SandboxFrame,view.Meta.SeatObservationSequence,view.Meta.CapturedAtUtc,
                        view.Meta.WorldWidth,view.Meta.WorldHeight,view.Meta.WorldWrap)==clock &&
                    (answer==null || answer.SandboxFrame==view.Meta.SandboxFrame && TacticalRules.Same(request,answer.Selection)));
            bool isVisibleFortification = tile >= 0 && current?.ViewerTurn?.VisibleFortifications != null &&
                current.ViewerTurn.VisibleFortifications.Any(w => w != null && w.EmpireIndex != seat && w.HealthRatio > 0 && w.TileIndex == tile && w.Visible(view, current));
            if (tile>=0 && (isVisibleFortification || TacticalRules.VisibleOpponents(view,current).Any(u=>u.TileIndex==tile)))
                message+=$" Check battle:{battle}:unit:{unit}:{tile%width}:{tile/width}:approaches for exact melee approaches or battle:{battle}:attacks:{tile%width}:{tile/width} for your other actors.";
            string cellTag = tile >= 0 ? $" cell=({tile % width},{tile / width})" : string.Empty;
            string seeHint = ownOccupied
                ? $"See battle:{battle}:roster."
                : $"This single-cell cursor is unconfirmed at F{view.Meta.SandboxFrame} (do not repeat this cell on this frame). Visible/highlighted/reachable lists do not guarantee a usable cursor for every tile. Next reads: battle:{battle}:unit:{unit} (move candidates), battle:{battle}:unit:{unit}:targets (opposing contacts), or battle:{battle}:roster (unit state); do not repeat battle:{battle}:unit:{unit}:around if already checked on this frame.";
            if (!ownOccupied && !isVisibleFortification && moving is {Target:"open"} &&
                (view.Meta.SandboxFrame,view.Meta.SeatObservationSequence,view.Meta.CapturedAtUtc,
                    view.Meta.WorldWidth,view.Meta.WorldHeight,view.Meta.WorldWrap)==clock &&
                TacticalRules.Same(request,moving) && LiveBattleMoves.Actor(view,seat,turn,battle,unit) &&
                TacticalRules.Same(moving,TacticalRules.Select(view,battle,unit,tile,TacticalRules.Move)))
                seeHint=FormattableString.Invariant($"For individually checked movement candidates try view_panel(tab=\"military\", targetId=\"battle:{battle}:unit:{unit}:moves\"). Read only. ")+seeHint;
            return new(false,$"ERROR [BattleCellUnavailable]:{cellTag} frame=F{view.Meta.SandboxFrame} {message} (reason=no_usable_cursor) {seeHint}",new(),view,"BattleCellUnavailable",key);
        }

        string Cell(int t) => $"({t % width},{t / width})";
        string round=request.Round<0?"":$" round {request.Round}";
        var text = new StringBuilder($"## Battle {battle} | E{seat} T{turn} | {request.Phase}{round}\n");
        text.AppendLine($"Own battleUnitId={unit} at {Cell(request.From)}");
        if (tile < 0)
        {
            string targets=HumankindArena.CliHost.EnginePanelInspector.BattleContacts(view,TacticalRules.Find(view,battle));
            if (targets.Length!=0)text.AppendLine(targets);
            if (answer.SandboxFrame==view.Meta.SandboxFrame && BattleCellGuidance.Preview(view,battle,unit) is { Length:>0 } bands)
                text.AppendLine(bands);
            bool emptyPlacement=deploymentInput && view.Meta.BridgeVersion=="0.6.20" && answer.Reachable.Count==0;
            if (!emptyPlacement)
                text.AppendLine(request.Phase=="Deployment"
                    ? "Visible deployment area. Some cells may be occupied. Inspect a destination to check for a move or swap."
                    : "Visible reachable cells per engine cursor. Check a specific destination before moving.");
            text.AppendLine(answer.Reachable.Count == 0 ? "No visible destination returned." :
                string.Join(" ", answer.Reachable.Select(Cell)));
            if (!emptyPlacement)text.AppendLine($"Inspect one cell via targetId=\"battle:{battle}:unit:{unit}:<x>:<y>\".");
            if(answer.Reachable.Count>0 && answer.SandboxFrame==view.Meta.SandboxFrame &&
                LiveBattleMoves.Actor(view,seat,turn,battle,unit))
                text.AppendLine($"Candidates only. Check up to {LiveBattleChoices.Size} open cells for exact moves via targetId=\"battle:{battle}:unit:{unit}:moves\", page=1.");
        }
        else
        {
            text.AppendLine($"At {Cell(tile)} the engine offers {answer.Action}." + (answer.Ranged ? " Ranged." : ""));
            if (answer.SandboxFrame==view.Meta.SandboxFrame && TacticalRules.Find(view,battle) is {} visibleBattle &&
                TacticalRules.SightScope(view,visibleBattle,tile) is {Length:>0} source)text.AppendLine(source);
            if (answer.Path.Count > 0) text.AppendLine("Path " + string.Join(" → ", answer.Path.Select(Cell)));
            if (answer.OutOfSight == false)
                text.AppendLine("The cursor returned OutOfSight=false for this attack. Use the plain cell for ranged previews. :approaches and :via check melee paths only.");
            if (answer.PenultimateTileIndex is int approach)
                text.AppendLine($"Engine approach {Cell(approach)} | penultimateTileIndex={approach}");
            if (answer.Forecast is { } f)
            {
                static string Value(float? v)=>LiveBattleChoices.Value(v);
                string kind = f.TargetIsFortification ? "fortification" : "target";
                text.AppendLine($"Engine estimate, selected pair only. Strength own {Value(f.OwnStrength)}, visible {kind} {Value(f.ContactStrength)}.");
                text.AppendLine($"Damage to {kind} {Value(f.DamageMin)}–{Value(f.DamageMax)}." +
                    (f.TargetIsFortification ? "" : f.ResponseMin.HasValue ?
                        $" Retaliation damage {Value(f.ResponseMin)}–{Value(f.ResponseMax)}." : " No retaliation estimate available."));
                void ShowBreakdown(string label, List<BattleStrengthLine>? lines)
                {
                    if (lines == null || lines.Count == 0) return;
                    text.AppendLine(label + " combat strength breakdown");
                    foreach (var row in lines)
                    {
                        string name = string.IsNullOrEmpty(row.OwnLabel) ? "" :
                            " " + System.Text.Json.JsonSerializer.Serialize(row.OwnLabel);
                        string gain = row.Gain?.ToString("+0.###;-0.###;0", CultureInfo.InvariantCulture) ?? "unknown";
                        text.AppendLine($"- {row.BaseValue} {gain}{name}");
                    }
                }
                ShowBreakdown("Own", f.OwnCombatStrengthBreakdown);
                ShowBreakdown("Visible " + kind, f.ContactCombatStrengthBreakdown);
            }
            else if (TacticalRules.AttackAction(answer.Action))
                text.AppendLine("Pair-specific damage unavailable. The cursor only confirms the selected action. "+LiveBattleChoices.ForecastSightRule);
            string approachArg = via.HasValue ? $",penultimateTileIndex={via.Value}" : "";
            text.AppendLine($"battle_command(battleId=\"{battle}\",battleUnitId=\"{unit}\",action=\"{answer.Action}\",x={tile%width},y={tile/width}{approachArg})");
        }
        text.AppendLine("Read only. A later change of phase, actor or target can invalidate this selection.");
        if (!PanelPages.ReadSelection(text.ToString(),page,out var output,false)) return new(false, output, new(), view, "InvalidPage", key);
        return new(true, output, new(), view, TargetKey: key);
    }
}
