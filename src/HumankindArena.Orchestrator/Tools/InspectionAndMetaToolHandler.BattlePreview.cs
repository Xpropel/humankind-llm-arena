using System.Globalization;
using System.Text;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator.Tools;

public sealed partial class InspectionAndMetaToolHandler
{
    /// <summary>
    /// Maps a fail-closed bridge <see cref="BattlePreviewDto"/> to the spec-mandated ERROR tags
    /// (<c>BattlePreviewUnavailable</c> / <c>BattlePreviewTimedOut</c> / <c>BattlePreviewNotAdjacent</c> /
    /// <c>BattlePreviewNotVisible</c>). Never reports a failed preview as a success.
    /// </summary>
    internal static (string ErrorCode, string Text) FormatBattlePreviewFailure(BattlePreviewDto preview,
        bool includeEligibility = true, bool restrictedHint = false)
    {
        if (preview.Succeeded && !preview.IsValid && preview.EngineValid==false && preview.IsFinished==false)
            return ("BattlePreviewUnavailable","ERROR [BattlePreviewUnavailable] RequestBattlePreview returned IsValid=false and IsFinished=false. " +
                (preview.RequestStatus=="Completed" ? "The request completed. IsFinished=false means the battle was not marked finished. No result is pending. " : "") +
                "The game supplied no rejection reason. No order was sent. Do not repeat this same preview until position, locks, or diplomacy change." +
                " (ProcessBattlePreviewRequest sets IsValid=false when DepartmentOfBattles.CheckBattleCombinations rejects the pairing.)" +
                (string.IsNullOrEmpty(preview.PathResultStatus)?"":$" PathResultStatus={preview.PathResultStatus}.") +
                (includeEligibility ? FormatBattleCreationEligibilitySplit(preview) : string.Empty));
        string reason = preview.UnavailableReason ?? string.Empty;
        string errorCode;
        string headline;
        string nextSteps;
        string message = string.IsNullOrWhiteSpace(preview.Message) ? "battle preview unavailable." : preview.Message;
        switch (reason)
        {
            case "DispatchUnavailable":
            case "AiSnapshotBusy":
                errorCode = "BattlePreviewDispatchUnavailable";
                headline = "ERROR [BattlePreviewDispatchUnavailable]";
                nextSteps = "Read unavailable. No combat or path failure can be inferred from this status. Refresh the player view before another attempt.";
                break;
            case "ApproachUnavailable":
                errorCode = "BattlePreviewUnavailable";
                headline = "ERROR [BattlePreviewUnavailable]";
                nextSteps = "The current view establishes neither a route nor a blocker. Check the army position and target visibility.";
                break;
            case "ApproachFail" when preview.PathResultStatus=="Fail":
                errorCode = "BattlePreviewUnavailable";
                headline = "ERROR [BattlePreviewUnavailable]";
                nextSteps = "Check map_route with your selected army and visible destination. " +
                    (BattleApproachFeedback.DirectAdvice(preview) ?? "Omit all route fields for a direct preview.");
                break;
            case "TimedOut":
                errorCode = "BattlePreviewTimedOut";
                headline = "ERROR [BattlePreviewTimedOut]";
                nextSteps = "the engine request did not complete in time; retry the same call on a later round. No data was fabricated.";
                break;
            case "NeedAdjacentFirst":
                errorCode = "BattlePreviewNotAdjacent";
                headline = "ERROR [BattlePreviewNotAdjacent]";
                if (restrictedHint)
                {
                    message = "A direct preview requires an adjacent target.";
                    nextSteps = "Check current positions. Strategic movement is unavailable in this reply. " +
                                BattleOrderRules.RangeNote;
                    break;
                }
                nextSteps = "Preview requires an ADJACENT target. Use `map_route`/`move_army` to an open neighboring hex. " +
                            (preview.Message?.Contains("AttackRange", StringComparison.Ordinal) == true ? "" : BattleOrderRules.RangeNote);
                break;
            case "UnderFog":
            case "NotVisible":
                errorCode = "BattlePreviewNotVisible";
                headline = "ERROR [BattlePreviewNotVisible]";
                if (restrictedHint)
                {
                    message = "Battle preview withheld. No target details are available.";
                    nextSteps = "Check the current military view. Only visible targets can be previewed. " +
                                "Strategic movement is unavailable in this reply.";
                    break;
                }
                nextSteps = "the target is not currently visible to your empire; explore/scout or move a unit into vision range first, " +
                            "then retry. Fog-of-war information is never disclosed by this tool.";
                break;
            case "NotOwnArmy":
                errorCode = "BattlePreviewUnavailable";
                headline = "ERROR [BattlePreviewUnavailable]";
                nextSteps = "pass an `armyId` listed in your own armies (`view_panel(tab=\"military\")` / `map_hex`).";
                break;
            case "SandboxUnavailable":
                errorCode = "BattlePreviewUnavailable";
                headline = "ERROR [BattlePreviewUnavailable]";
                nextSteps = "the bridge/game sandbox is not ready; retry on a later round.";
                break;
            default:
                errorCode = "BattlePreviewUnavailable";
                headline = "ERROR [BattlePreviewUnavailable]";
                nextSteps = (preview.Message?.Contains("No army with GUID", StringComparison.OrdinalIgnoreCase) ?? false)
                    ? "in simultaneous-turn multiplayer, that enemy army may have just been destroyed, retreated, or merged in a mid-turn battle — call `view_panel(tab=\"military\")` or `map_hex` to refresh live visible enemies."
                    : "verify the target with `map_hex`/`view_panel(tab=\"military\")` and retry.";
                break;
        }

        var sb = new StringBuilder();
        sb.AppendLine($"{headline}: {message}");
        if (!preview.Succeeded && reason.StartsWith("Approach",StringComparison.Ordinal) && preview.EngineValid==null)
            sb.AppendLine($"- UnavailableReason=`{reason}`. " + (BattleApproachFeedback.SeparateDirectResult(preview)
                ? "No combat verdict for the requested approach. See the separate direct check."
                : "No combat verdict was returned."));
        else sb.AppendLine($"- UnavailableReason=`{(string.IsNullOrEmpty(reason) ? "Unknown" : reason)}` (Succeeded={preview.Succeeded}, IsValid={preview.IsValid}).");
        sb.AppendLine("- READ-ONLY: NO order was dispatched and no attack semantics were changed.");
        sb.AppendLine($"- Next steps: {nextSteps}");
        return (errorCode, sb.ToString().TrimEnd());
    }

    // The player may have issued the preview from an older frame of the same turn.
    // If necessary read one current player observation, without repeating the preview or issuing an order.
    internal static async Task<string> PreviewRefusalContext(EmpireCompleteHumanView view,
        BattlePreviewRequestDto request,BattlePreviewDto preview,
        Func<CancellationToken,Task<EmpireCompleteHumanView?>> refresh,CancellationToken ct,bool replyOnly=false)
    {
        if(view?.Meta==null || view.Meta.SandboxFrame<0 || view.Meta.WorldSeed!=null)return "";
        int me=view.Meta.EmpireIndex;
        var initial=view.Meta;
        var stamp=(initial.GameId,initial.LoadId,initial.Turn,initial.EmpireIndex,initial.SandboxFrame,
            initial.EmpireGuid,initial.WorldSeed,initial.IsAlive,initial.NumberOfMajorEmpires,
            initial.BridgeVersion,initial.WorldWidth,initial.WorldHeight,initial.WorldWrap,initial.SeatObservationSequence,initial.CapturedAtUtc);
        if (!preview.Succeeded || preview.IsValid || preview.EngineValid!=false || preview.IsFinished!=false ||
            !PlayerViewBoundary.Matches(me,request,preview) || preview.GameId!=view.Meta.GameId ||
            preview.LoadId!=view.Meta.LoadId || preview.Turn!=view.Meta.Turn ||
            preview.ResultFrame is not int frame || frame<0)return "";
        // Bind the fallback to the original request before refresh. Never use a rejected view.
        bool cross=frame>initial.SandboxFrame;
        string clocks=cross ? FormattableString.Invariant($"\nTool input T{initial.Turn} E{me} F{initial.SandboxFrame}. Preview result F{frame}. This read leaves the session view unchanged. Check each panel's frame before acting.") : "";
        string inputNote=clocks+OwnArmyOnlyRefusalNote(view, request, preview);
        if (frame<view.Meta.SandboxFrame)
            return inputNote;
        const string unavailable=" Refresh the military panel for current player observations.";
        var live=view;
        // Do not turn a mutated routed request into a direct suggestion across the refresh.
        var directInput=(request.Approach==null && !request.IncludeInstantForecast,request.TargetTileIndex,
            request.TargetArmyGuid,preview.TargetSelector,preview.AttackerPositionTileIndex,preview.BattleColumn,preview.BattleRow);
        var target=(request.ArmyGuid,preview.AttackerTileIndex,preview.DefenderKind,preview.DefenderGuid,
            preview.DefenderEmpireIndex,preview.DefenderSettlementGuid,preview.BattleTileIndex,preview.AttackerIsAdjacent);
        if (cross)
        {
            try { live=await refresh(ct); }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested) { return inputNote + unavailable; }
            catch (Exception ex) when (ex is HttpRequestException or InvalidDataException or System.Text.Json.JsonException)
            { return inputNote + unavailable; }
        }
        // The refresh callback can reuse a mutable view. Recheck the original
        // identifiers and the read clocks before reporting current observations.
        if (view.Meta is not {} m || (m.GameId,m.LoadId,m.Turn,m.EmpireIndex,m.SandboxFrame,
                m.EmpireGuid,m.WorldSeed,m.IsAlive,m.NumberOfMajorEmpires,m.BridgeVersion,
                m.WorldWidth,m.WorldHeight,m.WorldWrap,m.SeatObservationSequence,m.CapturedAtUtc)!=stamp ||
            live==null || !PlayerViewBoundary.SameFrameScope(view,live) || live.Meta.SandboxFrame<frame ||
            live.Meta.WorldSeed!=null || live.Meta.BridgeVersion!=view.Meta.BridgeVersion ||
            live.UnavailableSections?.Count!=0 || live.Map?.HexTilesIncluded!=true ||
            live.Map.ExploredHexTiles==null || live.Map.ExploredHexTiles.Any(h=>h==null) ||
            live.Military?.OwnArmies==null || live.Military.OwnArmies.Any(a=>a==null) ||
            live.Military.ActiveBattles==null || live.Military.ActiveBattles.Any(b=>b==null) ||
            live.Military.VisibleForeignArmies==null || live.Military.VisibleForeignArmies.Any(a=>a==null) ||
            cross && (ReferenceEquals(live,view) || preview.ResultFrame!=frame || !PlayerViewBoundary.Matches(me,request,preview) ||
                preview.GameId!=m.GameId || preview.LoadId!=m.LoadId || preview.Turn!=m.Turn ||
                !preview.Succeeded || preview.IsValid || preview.EngineValid!=false || preview.IsFinished!=false ||
                (request.ArmyGuid,preview.AttackerTileIndex,preview.DefenderKind,preview.DefenderGuid,
                    preview.DefenderEmpireIndex,preview.DefenderSettlementGuid,preview.BattleTileIndex,preview.AttackerIsAdjacent)!=target ||
                m.EmpireGuid!=live.Meta.EmpireGuid || m.NumberOfMajorEmpires!=live.Meta.NumberOfMajorEmpires ||
                m.IsAlive!=live.Meta.IsAlive || ActionAvailabilityEvaluator.SupportsBridgeVersion(view,0,6,20) &&
                    (!m.IsAlive || m.EmpireGuid==0 || m.SeatObservationSequence is not >0 || m.CapturedAtUtc==default) ||
                m.SeatObservationSequence>0 && !(live.Meta.SeatObservationSequence>m.SeatObservationSequence) ||
                m.CapturedAtUtc!=default && live.Meta.CapturedAtUtc<=m.CapturedAtUtc))
            return inputNote + unavailable;
        var own=live.Military.OwnArmies.Where(a=>a.ArmyGuid==request.ArmyGuid).Take(2).ToArray();
        if (own.Length!=1 || own[0].OwnerEmpireIndex!=me || own[0].TileIndex!=preview.AttackerTileIndex ||
            own[0].Units==null || own[0].Units.Any(u=>u==null) ||
            live.Map.ExploredHexTiles.Count(h=>h.TileIndex==own[0].TileIndex)!=1 ||
            FieldIdentity.Visible(live,own[0].TileIndex) is not { } origin ||
            origin.Column!=own[0].Column || origin.Row!=own[0].Row)return clocks+unavailable;
        var facts=new List<string>();
        var actor=own[0];
        string locked=actor.IsLocked?.ToString() ?? "unknown";
        facts.Add($"Your armyId={actor.ArmyGuid} has IsLocked={locked}{EnginePanelInspector.OwnBattleLock(live,actor)}."+
            CurrentEngagement(live,actor));
        float? mpRatio=EnginePanelInspector.RemainingMovement(actor);
        string mpDisplay=EnginePanelInspector.FormatArmyMpDisplay(mpRatio,actor.MovementSpeed);
        if (mpDisplay!="Unknown")
            facts.Add($"Your armyId={actor.ArmyGuid} has MP={mpDisplay}"+
                (mpRatio==0f?" (0.0 MP remaining to approach; verify direct adjacency separately).":"."));
        else if (mpRatio==0f)
            facts.Add($"Your armyId={actor.ArmyGuid} has MP=0.0 (max speed unknown; 0.0 MP remaining to approach).");
        bool verifiedTargetVisible = false;
        if (preview.DefenderKind=="Army")
        {
            var targets=live.Military.VisibleForeignArmies.Where(a=>a.ArmyGuid==preview.DefenderGuid).Take(2).ToArray();
            if (targets.Length==1 && targets[0].OwnerEmpireIndex==preview.DefenderEmpireIndex &&
                targets[0].TileIndex==preview.BattleTileIndex && RefreshedRefusalTarget(live,preview,targets[0],!cross))
            {
                verifiedTargetVisible = true;
                string link=EnginePanelInspector.ForeignBattleLink(live,targets[0]);
                if (link.Length>0)facts.Add($"Visible targetArmyId={targets[0].ArmyGuid}{link}.");
            }
        }
        else if (IsSettlementOrDistrictDefenderKind(preview.DefenderKind) &&
            preview.BattleTileIndex >= 0 && FieldIdentity.Visible(live, preview.BattleTileIndex) != null &&
            (!cross || RefreshedRefusalTarget(live,preview,null)))
        {
            verifiedTargetVisible = true;
        }
        // A later observation can report its own locks and battle controls. Never attach
        // the preview's adjacency or target-dependent advice to a different frame.
        if (!cross || live.Meta.SandboxFrame==frame && verifiedTargetVisible)
        {
            AppendVisiblePreviewRefusalHints(facts, live, origin, preview, verifiedTargetVisible,
                !cross && request.Approach==null && !request.IncludeInstantForecast && request.TargetArmyGuid==preview.DefenderGuid);
            string advice=PreviewReadAdvice.Matchup(live,request,preview);
            if (advice.Length>0)facts.Add(advice);
        }
        if(directInput==(true,request.TargetTileIndex,request.TargetArmyGuid,preview.TargetSelector,
            preview.AttackerPositionTileIndex,preview.BattleColumn,preview.BattleRow))
        {
            string read=PreviewReadAdvice.DirectRead(live,request,preview,verifiedTargetVisible,mpRatio);
            if(read.Length>0)facts.Add(read);
        }
        string summary=EnginePanelInspector.BattleControlSummary(live,replyOnly);
        if (summary.Length>0)facts.Add(summary);
        string queues=EnginePanelInspector.QueueBattleLocks(live,actor.TileIndex);
        if (queues.Length>0)facts.Add(queues);
        return clocks+$"\nYour observations at frame {live.Meta.SandboxFrame} (preview frame {frame}) are separate from the engine verdict. "+
            string.Join(" ",facts);
    }

    private static bool RefreshedRefusalTarget(EmpireCompleteHumanView v,BattlePreviewDto p,ArmyCompleteState? target,bool inputMap=false)
    {
        int tile=p.BattleTileIndex;
        if (!RouteDisclosure.CurrentCell(v,tile) || FieldIdentity.Visible(v,tile) is not {} h ||
            // Older same-frame displays can omit both coordinates. They still need the live marker
            // and matching roster location. Never use this allowance for a refreshed target.
            (p.BattleColumn!=-1 || p.BattleRow!=-1 || !inputMap && ActionAvailabilityEvaluator.SupportsBridgeVersion(v,0,6,20)) &&
                (p.BattleColumn!=h.Column || p.BattleRow!=h.Row))return false;
        if (target!=null)
            return FieldIdentity.VisibleForeignArmy(v,tile)==target && target.IsInvisible!=true &&
                target.Column==h.Column && target.Row==h.Row &&
                v.Map.ExploredHexTiles.Count(x=>x.VisibilityState=="LiveVisible" && x.VisibleArmyGuid==target.ArmyGuid)==1 &&
                v.Military.OwnArmies.Concat(v.Military.VisibleForeignArmies)
                    .Count(a=>a.ArmyGuid==target.ArmyGuid || a.TileIndex==tile)==1;
        return h.VisibleDistrictGuid==p.DefenderGuid && h.TerritoryIndex>=0 &&
            v.Map.ExploredHexTiles.Count(x=>x.VisibilityState=="LiveVisible" && x.VisibleDistrictGuid==p.DefenderGuid)==1 &&
            v.Map.ExploredTerritories?.Count(t=>t!=null && t.TerritoryIndex==h.TerritoryIndex)==1 &&
            PreviewVisibility.VisibleMilitiaSite(v,p);
    }

    private static string OwnArmyOnlyRefusalNote(EmpireCompleteHumanView view,
        BattlePreviewRequestDto request, BattlePreviewDto preview)
    {
        // PreviewRefusalContext already bound the seat, game, load, turn, request and target.
        if (view.Meta is not {IsAlive:true,WorldSeed:null,SandboxFrame:>=0} m ||
            string.IsNullOrWhiteSpace(m.GameId) || string.IsNullOrWhiteSpace(m.LoadId) ||
            view.UnavailableSections?.Count!=0 || view.Map?.ExploredHexTiles==null ||
            FieldIdentity.Army(view,request.ArmyGuid) is not {} actor ||
            actor.TileIndex!=preview.AttackerTileIndex || actor.Units==null || actor.Units.Any(u=>u==null) ||
            view.Map.ExploredHexTiles.Any(h=>h==null) || view.Map.ExploredHexTiles.Count(h=>h.TileIndex==actor.TileIndex)!=1 ||
            FieldIdentity.Visible(view,actor.TileIndex) is not {} cell ||
            cell.Column!=actor.Column || cell.Row!=actor.Row)
            return string.Empty;
        string locked = actor.IsLocked?.ToString() ?? "unknown";
        float? mpRatio = EnginePanelInspector.RemainingMovement(actor);
        string mpDisplay = EnginePanelInspector.FormatArmyMpDisplay(mpRatio, actor.MovementSpeed);
        string mpPart = mpDisplay != "Unknown" ? $"MP={mpDisplay}" : (mpRatio == 0f ? "MP=0.0" : "MP=unknown");
        return FormattableString.Invariant($"\nOwn-army observation from the input snapshot T{m.Turn} E{m.EmpireIndex} F{m.SandboxFrame} (preview F{preview.ResultFrame}). armyId={actor.ArmyGuid} has IsLocked={locked}, {mpPart}. Input frame only.");
    }

    private static bool DistinctPreviewTargets(EmpireCompleteHumanView v,HexTileCompleteState origin,
        HexTileCompleteState destination,BattlePreviewDto p) =>
        p is {TargetSelector:"targetArmyId",DirectPreviewStatus:"EngineInvalid",ApproachPreviewStatus:"Omitted",
            DirectEngineValid:null,DirectIsFinished:null,EffectiveApproach:null,PathResultStatus:null} &&
        p.ResultFrame==v.Meta.SandboxFrame && p.AttackerPositionTileIndex==p.AttackerTileIndex &&
        v.Meta.EmpireGuid!=0 && v.Meta.IsReady!=true && p.DefenderSettlementGuid==null &&
        p.BattleColumn==destination.Column && p.BattleRow==destination.Row &&
        destination.VisibleDistrictGuid!=p.AttackerArmyGuid && FieldIdentity.VisibleForeignArmy(v,p.BattleTileIndex) is {ViewerBattleSlot:null} &&
        string.IsNullOrEmpty(p.UnavailableReason) && string.IsNullOrEmpty(p.ApproachFailureReason) &&
        origin.VisibleArmyGuid==p.AttackerArmyGuid && origin.TileIndex!=destination.TileIndex &&
        v.Military.ActiveBattles.Count==0 && FieldIdentity.Army(v,p.AttackerArmyGuid) is
            {IsLocked:false,ViewerBattleSlot:null,OwnCondition:{OwnRosterVerified:true,IsLockedByBattle:false},Units.Count:>0} actor &&
        actor.UnitsTotalCount==actor.Units.Count && actor.Units.All(u=>u.UnitGuid!=0) &&
        actor.Units.Select(u=>u.UnitGuid).Distinct().Count()==actor.Units.Count &&
        v.Map.ExploredHexTiles.Count(h=>h.VisibilityState=="LiveVisible" && h.VisibleArmyGuid==p.AttackerArmyGuid)==1 &&
        !v.Military.VisibleForeignArmies.Any(a=>a.ArmyGuid==p.AttackerArmyGuid || a.TileIndex==origin.TileIndex) &&
        v.Military.OwnArmies.Count(a=>a.TileIndex==origin.TileIndex)==1 &&
        v.Map.ExploredTerritories?.Count(t=>t!=null && t.TerritoryIndex==destination.TerritoryIndex &&
            t.OwnerEmpireIndex==p.DefenderEmpireIndex)==1 &&
        LiveMapDatabase.VisiblePreviewChoices(v,destination.TileIndex).Length>0;

    private static void AppendVisiblePreviewRefusalHints(
        List<string> facts, EmpireCompleteHumanView live, HexTileCompleteState origin,
        BattlePreviewDto preview, bool verifiedTargetVisible, bool directArmyRead)
    {
        if (!verifiedTargetVisible)
            return;
        if (preview.AttackerIsAdjacent == false)
        {
            if (preview.BattleTileIndex >= 0 && origin.TileIndex == preview.BattleTileIndex)
                facts.Add("Attacker is on the same tile as target (distance == 0; AttackerIsAdjacent=False). This does not establish eligibility for any other action.");
            else
                facts.Add("Target is not adjacent (AttackerIsAdjacent=False; direct battle creation requires distance == 1).");
        }
        var tgtHex = preview.BattleTileIndex >= 0 ? FieldIdentity.Visible(live, preview.BattleTileIndex) : null;
        if (tgtHex != null)
        {
            if (origin.IsWater != tgtHex.IsWater)
                facts.Add($"Visible domain mismatch: attacker is on {(origin.IsWater ? "Water" : "Land")} while target tile ({tgtHex.Column},{tgtHex.Row}) is on {(tgtHex.IsWater ? "Water" : "Land")}.");
            if (preview.DefenderKind == "Army" && FormationButtonChecks.Identifier(tgtHex.DistrictName))
            {
                // A map label is an observation. The engine returned a Boolean, not a rejection code.
                if (directArmyRead && DistinctPreviewTargets(live,origin,tgtHex,preview))
                    facts.Add("The army and district share a tile. Coordinates can be ambiguous. For battle_preview, select targetArmyId or targetDistrictId alone. Cause unknown.");
                else if (tgtHex.DistrictName.StartsWith("Extension_",StringComparison.Ordinal) &&
                    !tgtHex.DistrictName.Contains("CampCenter",StringComparison.OrdinalIgnoreCase))
                    facts.Add($"The map suggests the visible target army stands inside built district '{tgtHex.DistrictName}' at ({tgtHex.Column},{tgtHex.Row}). The refusal cause is unknown.");
            }
            else if (preview.DefenderKind == "District" && !string.IsNullOrWhiteSpace(tgtHex.DistrictName) &&
                (tgtHex.DistrictName.Contains("AdministrativeCenter", StringComparison.OrdinalIgnoreCase) ||
                 tgtHex.DistrictName.Contains("CampCenter", StringComparison.OrdinalIgnoreCase)))
                facts.Add($"Visible district '{tgtHex.DistrictName}' at ({tgtHex.Column},{tgtHex.Row}) is an Administrative Center / Outpost Camp (not a walled City MainBorough).");
        }
        if (live.Diplomacy?.MajorRelations != null && preview.DefenderEmpireIndex >= 0)
        {
            var rel = live.Diplomacy.MajorRelations.FirstOrDefault(r => r != null && r.OtherEmpireIndex == preview.DefenderEmpireIndex);
            if (rel != null && !EnginePanelInspector.IsRelationAtWar(rel))
            {
                string nonAgg = !string.IsNullOrWhiteSpace(rel.ActiveAgreements) &&
                    rel.ActiveAgreements.Contains("NonAggression", StringComparison.OrdinalIgnoreCase)
                    ? " (NonAggression active)" : string.Empty;
                facts.Add($"Diplomatic state with Empire #{preview.DefenderEmpireIndex} is {rel.DiplomaticState}{nonAgg} (direct attack requires War unless permitted by game rules).");
            }
        }
    }

    /// <summary>
    /// Patrol #121 (FB#128) + Patrol #124 (FB#8): Extracts the built district GUID `(guid=N)` emitted by Bridge v0.6.4
    /// when <c>DepartmentOfBattles.CheckBattleCombinations</c> rejects targeting an enemy army standing inside a
    /// built City/MainBorough district.
    /// </summary>
    internal static bool TryExtractStandingDistrictGuid(string? message, out ulong guid)
    {
        guid = 0UL;
        if (string.IsNullOrWhiteSpace(message)) return false;
        int idx = message.IndexOf("(guid=", StringComparison.OrdinalIgnoreCase);
        if (idx < 0) return false;
        int start = idx + 6;
        int end = message.IndexOf(')', start);
        if (end <= start) return false;
        return ulong.TryParse(message.Substring(start, end - start).Trim(), out guid) && guid > 0UL;
    }

    /// <summary>
    /// Patrol #133 (FB#35): Extracts the built district definition name (e.g. <c>Extension_Base_Food</c>) from
    /// Bridge v0.6.4's <c>built district '...' (guid=...)</c> message so redirected previews cite the exact district.
    /// </summary>
    internal static string TryExtractStandingDistrictName(string? message)
    {
        if (string.IsNullOrWhiteSpace(message)) return string.Empty;
        const string marker = "built district '";
        int idx = message.IndexOf(marker, StringComparison.OrdinalIgnoreCase);
        if (idx < 0) return string.Empty;
        int start = idx + marker.Length;
        int end = message.IndexOf('\'', start);
        if (end <= start) return string.Empty;
        return message.Substring(start, end - start).Trim();
    }

    /// <summary>
    /// Patrol #160 (FB#23): Resolves `targetCityId` from numeric settlement/district GUID, coordinate pair
    /// `"x,y"` / `"(x,y)"` (e.g. `"20,33"` -> <see cref="BattlePreviewRequestDto.TargetTileIndex"/>, still
    /// subject to full FoW preflight & Bridge visibility checks), or a unique already-explored foreign City
    /// name (strictly gated by <see cref="LiveMapDatabase.ShouldExposeForeignTerritorySettlementGuid"/>).
    /// </summary>
    // A hidden center does not establish a link to a visible district. In that case show the
    // same nearby choices for any unresolved ID. A list of coordinates is not an attack order.
    internal static List<HexTileCompleteState> VisibleDistrictChoices(EmpireCompleteHumanView view,
        ArmyCompleteState ownArmy, ulong cityId, out bool knownCity)
    {
        var known = view.Map.ExploredTerritories?
            .Where(t => t.OwnerEmpireIndex >= 0 && t.OwnerEmpireIndex != view.Meta.EmpireIndex &&
                        t.SettlementGuid == cityId &&
                        LiveMapDatabase.ShouldExposeForeignTerritorySettlementGuid(view,t))
            .Select(t => t.TerritoryIndex).ToHashSet() ?? new HashSet<int>();
        knownCity = known.Count != 0;
        var foreign = view.Map.ExploredTerritories?
            .Where(t => t.OwnerEmpireIndex >= 0 && t.OwnerEmpireIndex != view.Meta.EmpireIndex)
            .Select(t => t.TerritoryIndex).ToHashSet() ?? new HashSet<int>();
        var allowed = knownCity ? known : foreign;
        int width = Math.Max(1, view.Meta.WorldWidth);
        return (view.Map.ExploredHexTiles ?? new List<HexTileCompleteState>())
            .Where(hex => allowed.Contains(hex.TerritoryIndex) && IsLiveVisibleHex(hex) &&
                          !string.IsNullOrWhiteSpace(hex.DistrictName) &&
                          !IsAdministrativeCenterDistrict(hex.DistrictName) &&
                          !hex.DistrictName.Contains("CampCenter", StringComparison.OrdinalIgnoreCase) &&
                          hex.VisibleArmyGuid == 0UL &&
                          !view.Military.VisibleForeignArmies.Any(a => a.TileIndex == hex.TileIndex) &&
                          LiveMapDatabase.EstimateWrappedHexDistance(ownArmy.Column, ownArmy.Row, hex.Column, hex.Row,
                              width, view.Meta.WorldWrap) == 1)
            .OrderBy(hex => hex.TileIndex).ToList();
    }

    internal static string FormatVisibleDistrictChoices(IReadOnlyList<HexTileCompleteState> choices)
    {
        if (choices.Count == 0) return string.Empty;
        var coordinates = choices.Select(hex => $"({hex.Column},{hex.Row})");
        return $" Nearby visible district coordinates: {string.Join(", ", coordinates)}. " +
               "Choose an explicit tile via `battle_preview(armyId, targetX, targetY)`. " +
               "No alternate target has been ordered.";
    }

    internal static bool IsSameCityDistrictPreview(BattlePreviewDto? preview, ulong cityId, int tile) =>
        cityId != 0UL && tile >= 0 && preview is { Succeeded: true, IsValid: true, DefenderGuid: > 0 } &&
        preview.DefenderSettlementGuid == cityId && preview.BattleTileIndex == tile &&
        IsSettlementOrDistrictDefenderKind(preview.DefenderKind);

    internal static string FormatBattlePreviewInvalidTargetDiagnostics(
        EmpireCompleteHumanView view,
        ulong attackerArmyGuid,
        BattlePreviewRequestDto req,
        string? bridgeMessage = null,
        string? unavailableReason = null)
    {
        var hints = new List<string>(4);
        var liveAttacker = view.Military.OwnArmies.FirstOrDefault(a => a.ArmyGuid == attackerArmyGuid);
        if (liveAttacker == null)
        {
            hints.Add($"Own Army `{attackerArmyGuid}` no longer exists in live state (destroyed/removed mid-turn in simultaneous play).");
            return "LiveDiagnostics: " + string.Join(" ", hints);
        }
        if (liveAttacker.IsLocked==true || liveAttacker.ViewerBattleSlot >= 0)
        {
            var ab = view.Military.ActiveBattles.FirstOrDefault(b => b.ViewerBattleSlot == liveAttacker.ViewerBattleSlot && !b.IsFinished);
            string bRef = ab != null ? $"battleId=`{ab.BattleGuid}` (`State={ab.BattleState}`)" : $"BattleIndex={liveAttacker.ViewerBattleSlot}";
            hints.Add($"Own Army `{attackerArmyGuid}` is currently LOCKED in active combat ({bRef}).");
        }
        float? minMp = HumankindArena.CliHost.EnginePanelInspector.RemainingMovement(liveAttacker) * liveAttacker.MovementSpeed;
        if (minMp<=0f && liveAttacker.Units.Count>0 && liveAttacker.Units.All(u=>u.HasMovementReading()))
            hints.Add($"Own Army `{attackerArmyGuid}` has `0.0` MP remaining.");

        ArmyCompleteState? liveTargetArmy = req.TargetArmyGuid > 0UL
            ? view.Military.VisibleForeignArmies.FirstOrDefault(a => a.ArmyGuid == req.TargetArmyGuid)
            : null;
        if (req.TargetArmyGuid > 0UL && liveTargetArmy == null)
        {
            hints.Add($"Target Army `{req.TargetArmyGuid}` is no longer visible in live state (moved into fog, retreated, merged, or destroyed mid-turn).");
        }
        else if (liveTargetArmy != null && (liveTargetArmy.IsLocked==true || liveTargetArmy.ViewerBattleSlot >= 0))
        {
            hints.Add($"Target Army `{req.TargetArmyGuid}` is currently LOCKED in an active battle/siege (BattleIndex={liveTargetArmy.ViewerBattleSlot}).");
        }

        int targetTile = liveTargetArmy != null && liveTargetArmy.TileIndex >= 0
            ? liveTargetArmy.TileIndex
            : req.TargetTileIndex;
        var attHex = view.Map.ExploredHexTiles?.FirstOrDefault(h => h.TileIndex == liveAttacker.TileIndex);
        var tgtHex = targetTile >= 0 ? view.Map.ExploredHexTiles?.FirstOrDefault(h => h.TileIndex == targetTile) : null;

        if (tgtHex != null && !string.IsNullOrWhiteSpace(tgtHex.DistrictName))
        {
            bool hasStandingDistGuid = TryExtractStandingDistrictGuid(bridgeMessage, out ulong standingDistGuid);
            bool alreadyTriedCoords = req.TargetArmyGuid == 0UL && req.TargetTileIndex >= 0 && req.TargetTileIndex == tgtHex.TileIndex;
            bool isAdminOrCamp = tgtHex.DistrictName.Contains("AdministrativeCenter", StringComparison.OrdinalIgnoreCase) ||
                                 tgtHex.DistrictName.Contains("CampCenter", StringComparison.OrdinalIgnoreCase);
            bool domainMismatchExplains =
                string.Equals(unavailableReason, "WaterLandMismatch", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(unavailableReason, "EmbarkedTarget", StringComparison.OrdinalIgnoreCase) ||
                (!hasStandingDistGuid && attHex != null && attHex.IsWater != tgtHex.IsWater);
            if (!domainMismatchExplains && (req.TargetArmyGuid > 0UL || hasStandingDistGuid))
            {
                var tgtTerr = view.Map.ExploredTerritories?.FirstOrDefault(t => t != null && t.TerritoryIndex == tgtHex.TerritoryIndex);
                bool hasKnownForeignCityId = LiveMapDatabase.ShouldExposeForeignTerritorySettlementGuid(view,tgtTerr);
                string cityIdHint = hasKnownForeignCityId
                    ? $"`targetCityId=\"{tgtTerr!.SettlementGuid}\"`"
                    : "`targetCityId=\"<cityId>\"`";
                string nextSelector = hasStandingDistGuid
                    ? $"`battle_preview(armyId=\"{attackerArmyGuid}\", targetCityId=\"{standingDistGuid}\")`"
                    : (alreadyTriedCoords
                        ? (hasKnownForeignCityId
                            ? $"`battle_preview(armyId=\"{attackerArmyGuid}\", targetCityId=\"{tgtTerr!.SettlementGuid}\")`"
                            : $"`battle_preview(armyId=\"{attackerArmyGuid}\", targetCityId=\"<settlementOrDistrictGuid>\")`")
                        : $"`battle_preview(armyId=\"{attackerArmyGuid}\", targetX={tgtHex.Column}, targetY={tgtHex.Row})` or {cityIdHint}");
                hints.Add($"Target @ ({tgtHex.Column},{tgtHex.Row}) stands inside a built City/Borough District (`{tgtHex.DistrictName}`, Terr#{tgtHex.TerritoryIndex}) — per HUMANKIND engine rules (`DepartmentOfBattles.CheckBattleCombinations`), attacking/previewing an army directly by `targetArmyId` is rejected while it stands inside its own City's MainBorough/fortified District; target the City/District GUID instead via {nextSelector}.");
            }
            else if (liveTargetArmy == null && isAdminOrCamp)
            {
                hints.Add($"District `{tgtHex.DistrictName}` @ ({tgtHex.Column},{tgtHex.Row}) Terr#{tgtHex.TerritoryIndex} is an unwalled attached-territory Administrative Center / Outpost Camp with no garrisoned army — HUMANKIND forbids `battle_preview`/`attack` on unoccupied Administrative Centers or Camps (only walled City Main Plazas, fortified Garrisons, or occupied tiles can be battled); move onto it via `move_army` and pillage via `army_upkeep(op=\"ransack\")`.");
            }
        }
        if (attHex != null && tgtHex != null)
        {
            if (attHex.IsWater != tgtHex.IsWater)
            {
                string attDom = attHex.IsWater ? $"Water (`{attHex.MovementType}`, IsOnWater=`{liveAttacker.IsOnWater}`)" : $"Land (`{attHex.TerrainType}`)";
                string tgtDom = tgtHex.IsWater ? $"Water (`{tgtHex.MovementType}`)" : $"Land (`{tgtHex.TerrainType}`)";
                hints.Add($"Water/Land domain mismatch: Attacker Army `{attackerArmyGuid}` @ ({attHex.Column},{attHex.Row}) is on {attDom} while Target @ ({tgtHex.Column},{tgtHex.Row}) is on {tgtDom} — in HUMANKIND, embarked land transports / standard naval stacks on Water cannot initiate direct melee attacks against armies standing on Land (disembark onto an adjacent Land hex first; conversely, land armies cannot melee ships on Water).");
            }
            int dElev = Math.Abs(attHex.Elevation - tgtHex.Elevation);
            if (LiveMapDatabase.IsSteepElevationCliff(attHex, tgtHex))
                hints.Add($"Sheer elevation cliff between ({attHex.Column},{attHex.Row}) Elev={attHex.Elevation} and ({tgtHex.Column},{tgtHex.Row}) Elev={tgtHex.Elevation} (|ΔElev|={dElev} >= 2 blocks melee crossing).");
            else if (LiveMapDatabase.IsExploredEdgeBlockedByCliffOrRidge(attHex, tgtHex))
                hints.Add($"Impassable ridge/cliff edge separates ({attHex.Column},{attHex.Row}) from ({tgtHex.Column},{tgtHex.Row}).");
        }
        if (liveTargetArmy != null)
        {
            var rel = view.Diplomacy.MajorRelations.FirstOrDefault(r => r.OtherEmpireIndex == liveTargetArmy.OwnerEmpireIndex);
            if (rel != null && !EnginePanelInspector.IsRelationAtWar(rel))
            {
                bool nonAgg = rel.ActiveAgreements.Contains("NonAggression", StringComparison.OrdinalIgnoreCase);
                if (nonAgg || (tgtHex != null && !string.IsNullOrWhiteSpace(tgtHex.DistrictName)))
                    hints.Add($"Diplomatic relation with Empire #{liveTargetArmy.OwnerEmpireIndex} is `State={rel.DiplomaticState}` (`ActiveAgreements={rel.ActiveAgreements}` — attacking a City or under NonAggression requires War).");
            }
        }
        return hints.Count > 0
            ? "LiveDiagnostics: " + string.Join(" ", hints) + " "
            : "Verify target via `map_hex` and `view_panel(tab=\"military\")` (check live locks, built City districts, War state, and elevation cliffs). ";
    }

    private static bool IsSettlementOrDistrictDefenderKind(string? kind)
    {
        if (string.IsNullOrWhiteSpace(kind)) return false;
        return kind.Equals("MainBorough", StringComparison.OrdinalIgnoreCase) ||
               kind.Equals("District", StringComparison.OrdinalIgnoreCase) ||
               kind.Equals("Settlement", StringComparison.OrdinalIgnoreCase) ||
               kind.Contains("Borough", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Renders a successful (engine-valid, viewer-filtered) battle preview as compact markdown.</summary>
    internal static string FormatBattlePreviewResult(
        EmpireCompleteHumanView view,
        ArmyCompleteState army,
        BattlePreviewDto preview,
        ulong armyId,
        ulong requestedArmyGuid = 0UL,
        string? resolvedFromDistrictMessage = null,
        bool replyOnly = false)
    {
        var sb = new StringBuilder(2048);
        int worldWidth = Math.Max(1, view.Meta.WorldWidth);
        string targetCoord = preview.BattleTileIndex >= 0
            ? $"({preview.BattleColumn},{preview.BattleRow})"
            : "unknown";
        string kind = string.IsNullOrEmpty(preview.DefenderKind) ? "target" : preview.DefenderKind;
        bool isCityDistrictBattle = IsSettlementOrDistrictDefenderKind(kind);

        sb.AppendLine($"## Battle Preview (READ-ONLY, no order dispatched): Army `{armyId}` @({army.Column},{army.Row}) -> " +
                      $"{kind} `{preview.DefenderGuid}` @{targetCoord}");

        // Patrol #133 (FB#35): When targetArmyId was auto-resolved via Patrol #124 into the enclosing City MainBorough
        // (because HUMANKIND CheckBattleCombinations unconditionally forbids standalone field attacks against an army
        // standing on its own City's MainBorough), explicitly disclose the redirect so the player never mistakes a
        // City Siege/Assault preview for an isolated field-army skirmish!
        if (requestedArmyGuid > 0UL && preview.DefenderGuid != 0UL && preview.DefenderGuid != requestedArmyGuid)
        {
            string standingDist = TryExtractStandingDistrictName(resolvedFromDistrictMessage);
            if (string.IsNullOrEmpty(standingDist) && preview.BattleTileIndex >= 0)
            {
                standingDist = view.Map.ExploredHexTiles?
                    .FirstOrDefault(h => h.TileIndex == preview.BattleTileIndex)?.DistrictName ?? string.Empty;
            }
            string distTag = string.IsNullOrEmpty(standingDist) ? "built City MainBorough district" : $"built City MainBorough district `{standingDist}`";
            sb.AppendLine($"- **[TARGET REDIRECT — STANDALONE ARMY ATTACK IMPOSSIBLE HERE]**: You requested `targetArmyId=\"{requestedArmyGuid}\"`, but HUMANKIND's engine (`DepartmentOfBattles.CheckBattleCombinations`) **forbids** initiating a standalone field battle against an enemy army while it stands inside its own City's {distTag} @{targetCoord}. Any attack on @{targetCoord} **MUST** initiate a **City Siege / MainBorough Assault** against `{kind} {preview.DefenderGuid}` (engaging City Militia as the main Defender, with Army `{requestedArmyGuid}` joining as a Defender Reinforcement). Do **NOT** call `attack(armyId=\"{armyId}\", targetId=\"{preview.DefenderGuid}\")` unless you intend to besiege/assault the City.");
        }

        if (isCityDistrictBattle)
        {
            if (preview.DefenderGuid!=0 && view.Military.VisibleForeignArmies.Any(a=>a.TileIndex==preview.BattleTileIndex))
                sb.AppendLine($"- A field army and a district share this visible cell. This siege concerns district `targetId=\"{preview.DefenderGuid}\"`. Coordinates alone are ambiguous.");
            if (preview.DefenderSettlementGuid > 0)
                sb.AppendLine($"- Visible city `{preview.DefenderSettlementGuid}`. This preview concerns district `{preview.DefenderGuid}` @{targetCoord}.");
            sb.AppendLine($"- **Battle Scope**: **CITY / MAINBOROUGH SIEGE-ASSAULT** (`DefenderKind={kind}`, `DefenderGuid={preview.DefenderGuid}`). The rows below cover the visible defenses and reinforcements.");
        }
        else if (string.Equals(kind, "Army", StringComparison.OrdinalIgnoreCase))
        {
            sb.AppendLine($"- **Battle Scope**: **FIELD ARMY BATTLE** (`DefenderKind=Army`, `DefenderGuid={preview.DefenderGuid}`).");
        }

        sb.AppendLine(preview.DirectOrderAllowed switch {
            true => "- Native direct order check passed at the current position. No order sent.",
            false => "- Native direct order check failed at the current position. No order sent.",
            null => "- Direct attack order = UNVERIFIED. No order sent."
        });
        if(preview.BattleCreationAllowed is bool creation)
            sb.AppendLine($"- Native ValidateBattleCreation={creation}.");
        if(preview.AttackDiplomaticAbility is bool permission)
            sb.AppendLine($"- Native HasAttackDiplomaticAbility={permission} for this target."+
                (permission?"":" Your current diplomatic state does not permit this direct attack."));
        sb.AppendLine(preview.DirectOrderAllowed==false
            ? "- The engine returned a battle preview despite the failed order check. This is a hypothetical matchup."
            : "- Engine check: **VALID battle combination** for preview only.");
        sb.AppendLine($"- Origin tile={preview.AttackerPositionTileIndex?.ToString()??"?"} " +
            $"PathResultStatus={preview.PathResultStatus??"not requested"} frame={preview.ResultFrame}");
        if (preview.ApproachStatus==FieldApproachStatus.PathFound &&
            BattleApproachFeedback.Effective(preview) is {Length:>0} effective)
            sb.AppendLine("- Native approach options "+effective+".");
        if (preview.LockedArmies is { Count:>0 })
            sb.AppendLine("- Visible locked armies "+string.Join(", ",preview.LockedArmies.Select(a=>a.ArmyGuid)));
        if (EnginePanelInspector.IsArmyBusyWithActiveOvertimeAction(army, view))
        {
            string detail=ArmyActionTime.NativeRemaining(army) is int left ? $" (`{left}`t remaining)"
                : ArmyActionTime.OwnAnnexation(view,army) is { } pin ? $" ({pin.Display})" : "";
            string input=preview.ResultFrame==view.Meta.SandboxFrame ? "" : $"Input view F{view.Meta.SandboxFrame} only. ";
            sb.AppendLine($"- **[ATTACKER BUSY / OVERTIME ACTION WARNING]** {input}Army `{armyId}` has `State={army.State}`{detail}. Inspect the current action and the native attack check before issuing an order.");
        }
        AppendBattleGroup(sb, "Attacker", preview.Attacker, view);
        bool defenderIsWildlife = preview.DefenderKind=="Army" &&
            IsWildlifeBattleGroup(view,preview.Defender,preview.DefenderGuid);
        AppendBattleGroup(sb, "Defender", preview.Defender, view, defenderIsWildlife);
        if (defenderIsWildlife)
            sb.AppendLine("- Visible target · Wildlife (IsAnimal=True). This preview supplies no reward estimate.");
        else if (preview.Defender!=null && OfficialEnglishLocalization.IsIndependentMinorEmpireIndex(view,preview.Defender.EmpireIndex))
            sb.AppendLine("- Target owner · Independent People (Minor Faction).");

        if (preview.Reinforcements is { Count: > 0 })
        {
            var tokens = preview.Reinforcements.Select(a =>
                $"`{a.ArmyGuid}` owner={SafeEmpireLabel(view, a.EmpireIndex)} @({a.Column},{a.Row}) " +
                $"Str={PreviewNumber(a.CombatStrength,a.CombatStrengthExact)} units={a.UnitCount?.ToString()??"unknown"} ({a.Role})");
            sb.AppendLine($"- Reinforcement armies (viewer-visible): {string.Join("; ", tokens)}");
        }
        else
        {
            sb.AppendLine("- No reinforcement armies visible to your seat.");
        }

        if (preview.CapturePoints is { Count: > 0 })
        {
            var tokens = preview.CapturePoints.Select(cp =>
                $"({cp.Column},{cp.Row}) owner={(PreviewVisibility.KnownCaptureOwner(view,cp.OwnerEmpireIndex)
                    ? SafeEmpireLabel(view,cp.OwnerEmpireIndex) : "unknown")}" +
                (string.IsNullOrWhiteSpace(cp.OwnerGroup) || cp.OwnerEmpireIndex>=0 &&
                    !PreviewVisibility.KnownCaptureOwner(view,cp.OwnerEmpireIndex) ? "" : $" role={cp.OwnerGroup}"));
            sb.AppendLine($"- Capture points (visible): {string.Join("; ", tokens)}");
        }
        else
        {
            sb.AppendLine("- Capture points (visible): none inside your current vision.");
        }

        string battleArenaLine = FormatBattleAreaSummaryLine(preview);
        if (!string.IsNullOrEmpty(battleArenaLine))
            sb.AppendLine(battleArenaLine);

        if (preview.BattleAreaTileIndices is { Count: > 0 })
        {
            var tokens = preview.BattleAreaTileIndices.Select(t => $"({t % worldWidth},{t / worldWidth})");
            sb.AppendLine($"- Battle area (visible subset): {string.Join(" ", tokens)}");
        }

        if (preview.ViewerEmpireIndex == view.Meta.EmpireIndex && preview.AttackerEmpireIndex == view.Meta.EmpireIndex &&
            preview.ViewerDeploymentTiles is { Count: > 0 })
            sb.AppendLine("- Own visible deployment area (preview): " +
                string.Join(" ", preview.ViewerDeploymentTiles.Select(tile => $"({tile % worldWidth},{tile / worldWidth})")));

        if (preview.Modifiers is { Count: > 0 })
        {
            foreach (var mod in preview.Modifiers)
                sb.AppendLine($"- Modifier ({mod.GroupRole}, source={mod.Source}): {mod.Label} = {FormatNumber(mod.Value)}");
        }
        else
        {
            sb.AppendLine("- Combat-strength modifiers: not exposed by the engine preview (no viewer-safe breakdown; " +
                          "client-side estimation is disabled by the arena fairness rules).");
        }

        sb.AppendLine("- Instant-resolve forecast: **NOT exposed** — the exact instant-battle prediction is an engine " +
                      "AI-brain-only API that no human UI shows (human-UI parity rule); `InstantForecast` stays null.");
        sb.AppendLine("- This call is read-only: NO order was dispatched, and it does not change `attack` order semantics.");
        if (preview.ApproachStatus == FieldApproachStatus.NoPath)
        {
            sb.AppendLine($"- No fallback route for Army `{armyId}` to target `{preview.DefenderGuid}`. " +
                          "Direct combat remains unverified. Check the visible terrain and unit domains with `map_hex` " +
                          "before choosing a different approach or target.");
            return sb.ToString().TrimEnd();
        }
        // Matchup and approach previews do not authorize a direct order.
        if (preview.DirectOrderAllowed == false || preview.BattleCreationAllowed == false ||
            preview.ApproachPreviewStatus == "Confirmed" || preview.ApproachStatus == FieldApproachStatus.PathFound)
            return sb.ToString().TrimEnd();
        if (preview.DirectOrderAllowed != true)
        {
            if (isCityDistrictBattle)
                sb.AppendLine("- If you intend to initiate this **City Siege / MainBorough Assault**, verify the selected district and current attack eligibility first.");
            return sb.ToString().TrimEnd();
        }
        if (replyOnly)
        {
            sb.AppendLine("- Starting a new battle is unavailable in this reply.");
            return sb.ToString().TrimEnd();
        }
        string fightIntent = isCityDistrictBattle
            ? "If you intend to initiate this **City Siege / MainBorough Assault**, call `attack` with "
            : "If you decide to fight, call `attack` with ";
        sb.AppendLine($"- {fightIntent}`armyId={armyId}` and `targetId={preview.DefenderGuid}`.");
        sb.AppendLine("- Use `mode=direct` with an explicit `useInstantResolve` boolean. Manual sessions require false.");
        sb.AppendLine("- A movement attack is unchecked. Its separate `mode=move` syntax takes positive `maxTurns` and route options. Omit `useInstantResolve`.");
        return sb.ToString().TrimEnd();
    }

    internal static string FormatBattleAreaSummaryLine(BattlePreviewDto? preview)
    {
        if (preview == null) return string.Empty;
        bool hasCounts = preview.BattleAreaTileCount.HasValue ||
                         preview.BattleAreaExploredTileCount.HasValue ||
                         preview.AttackerDeploymentTileCount.HasValue ||
                         preview.DefenderDeploymentTileCount.HasValue;
        bool hasTerrain = !string.IsNullOrWhiteSpace(preview.BattleAreaTerrainSummary);
        if (!hasCounts && !hasTerrain) return string.Empty;

        var parts = new List<string>(2);
        string totalPart = preview.BattleAreaTileCount.HasValue
            ? $"{preview.BattleAreaTileCount.Value.ToString(CultureInfo.InvariantCulture)} hexes"
            : "hex count unknown";
        var details = new List<string>(2);
        if (preview.BattleAreaExploredTileCount.HasValue)
        {
            string exp = $"{preview.BattleAreaExploredTileCount.Value.ToString(CultureInfo.InvariantCulture)} explored";
            if (preview.BattleAreaTileCount.HasValue &&
                preview.BattleAreaExploredTileCount.Value < preview.BattleAreaTileCount.Value)
            {
                int unexplored = preview.BattleAreaTileCount.Value - preview.BattleAreaExploredTileCount.Value;
                exp += $", {unexplored.ToString(CultureInfo.InvariantCulture)} unexplored omitted";
            }
            details.Add(exp);
        }
        if (preview.AttackerDeploymentTileCount.HasValue || preview.DefenderDeploymentTileCount.HasValue)
        {
            string att = preview.AttackerDeploymentTileCount?.ToString(CultureInfo.InvariantCulture) ?? "unknown";
            string def = preview.DefenderDeploymentTileCount?.ToString(CultureInfo.InvariantCulture) ?? "unknown";
            details.Add($"Attacker deploy={att}, Defender deploy={def}");
        }
        parts.Add(details.Count > 0 ? $"{totalPart} ({string.Join("; ", details)})" : totalPart);
        if (hasTerrain)
            parts.Add($"Terrain: {preview.BattleAreaTerrainSummary!.Trim()}");
        return $"- Battle Arena: {string.Join(" | ", parts)}";
    }

    private static bool IsWildlifeBattleGroup(
        EmpireCompleteHumanView view,
        BattleGroupPreviewDto? group,
        ulong targetArmyGuid)
    {
        if (group==null || targetArmyGuid==0 || group.EmpireIndex<0 ||
            group.EmpireIndex==view.Meta.EmpireIndex || group.EmpireIndex<view.Meta.NumberOfMajorEmpires)return false;
        var contacts=view.Military?.VisibleForeignArmies?.Where(a=>a!=null && a.ArmyGuid==targetArmyGuid).Take(2).ToArray();
        if (contacts is not [var row] || row.OwnerEmpireIndex!=group.EmpireIndex ||
            !OfficialEnglishLocalization.IsWildlifeArmy(row))return false;
        return view.Map?.HexTilesIncluded!=true || ReferenceEquals(row,FieldIdentity.VisibleForeignArmy(view,row.TileIndex));
    }

    private static void AppendBattleGroup(
        StringBuilder sb,
        string role,
        BattleGroupPreviewDto? group,
        EmpireCompleteHumanView view,
        bool isWildlife = false)
    {
        if (group == null)
        {
            sb.AppendLine($"- {role}: no engine group data was produced (battle combination was invalid).");
            return;
        }
        string empireLabel = isWildlife && group.EmpireIndex >= 0
            ? $"Wildlife (Fauna #{group.EmpireIndex})"
            : SafeEmpireLabel(view, group.EmpireIndex);
        string count=group.UnitCount?.ToString(CultureInfo.InvariantCulture) ??
            (group.Units.Count>0 ? group.Units.Count.ToString(CultureInfo.InvariantCulture) : "unknown");
        sb.AppendLine($"- {role} [owner={empireLabel}] · MainStr=`{PreviewNumber(group.MainCombatStrength,group.MainCombatStrengthExact)}`, " +
                      $"VisibleReinforcementStr=`{VisibleReinforcementStrength(group)}`, VisibleUnits=`{count}`");

        if (group.Units is { Count: > 0 })
        {
            var unitTokens = group.Units.Select(u =>
                (u.IsSettlementMilitia==true ? "Settlement militia " :
                    u.EmpireIndex>=0 && u.EmpireIndex!=group.EmpireIndex ? "Reinforcement "+SafeEmpireLabel(view,u.EmpireIndex)+" " : "") +
                $"`{u.UnitDefinitionName}`" +
                (string.IsNullOrEmpty(u.LocalizedName) || u.LocalizedName == u.UnitDefinitionName ? string.Empty : $" ({u.LocalizedName})") +
                $" HP={(u.HealthRatio >= 0f ? (u.HealthRatio.Value * 100f).ToString("0.###", CultureInfo.InvariantCulture) + "%" : "?")}" +
                $" Str={PreviewNumber(u.CombatStrength,u.CombatStrengthExact)}" +
                (u.TileIndex >= 0 && u.Column>=0 && u.Row>=0 ? $" @({u.Column},{u.Row})" : string.Empty));
            sb.AppendLine($"  - Units (viewer-visible): {string.Join("; ", unitTokens)}");
        }
        else
        {
            sb.AppendLine(group.UnitCount==0 ? "  - No units visible in this group." : "  - Unit roster unavailable.");
        }

        if (group.PotentialThirdPartyArmies is { Count: > 0 })
        {
            var thirdParty = group.PotentialThirdPartyArmies.Select(a =>
                $"`{a.ArmyGuid}` owner={SafeEmpireLabel(view, a.EmpireIndex)} @({a.Column},{a.Row})");
            sb.AppendLine($"  - Potential third-party armies (viewer-visible): {string.Join("; ", thirdParty)}");
        }
    }

    private static string SafeEmpireLabel(EmpireCompleteHumanView view, int empireIndex)
    {
        if (empireIndex < 0) return "unknown";
        try
        {
            string label = OfficialEnglishLocalization.FormatEmpireActorLabel(view, empireIndex);
            return string.IsNullOrWhiteSpace(label) ? $"E{empireIndex}" : label;
        }
        catch
        {
            return $"E{empireIndex}";
        }
    }

    private static string PreviewNumber(float? display,decimal? exact) =>
        exact?.ToString("0.###",CultureInfo.InvariantCulture) ?? FormatNumber(display);

    // BattlePreviewPin sums only the player's visible formations. Never consult
    // a native all-armies total, including when the visible list is empty.
    private static string VisibleReinforcementStrength(BattleGroupPreviewDto group)
    {
        if (group.ReinforcementArmies==null) return "unknown";
        decimal total=0;
        var seen=new HashSet<ulong>();
        foreach (var row in group.ReinforcementArmies)
        {
            if (row==null || !row.IsVisibleToViewer || row.ArmyGuid==0 || !seen.Add(row.ArmyGuid) ||
                row.CombatStrengthExact is not decimal strength || strength<0 || strength>decimal.MaxValue-total)
                return "unknown";
            total+=strength;
        }
        return total.ToString("0.###",CultureInfo.InvariantCulture);
    }

    private static string FormatNumber(float? value)
    {
        return value?.ToString("R",CultureInfo.InvariantCulture)??"unknown";
    }

    private static BattleCompleteState? FindLockedArmyBattle(EmpireCompleteHumanView view, ArmyCompleteState army)
    {
        if (view?.Military?.ActiveBattles == null || army == null) return null;
        if (army.ViewerBattleSlot >= 0)
        {
            var byIdx = view.Military.ActiveBattles.FirstOrDefault(b => b != null && b.ViewerBattleSlot == army.ViewerBattleSlot && !b.IsFinished);
            if (byIdx != null) return byIdx;
        }
        return view.Military.ActiveBattles.FirstOrDefault(b =>
            b != null && !b.IsFinished &&
            (b.AttackerMainArmyGuid == army.ArmyGuid || b.DefenderMainArmyGuid == army.ArmyGuid));
    }

    private static string DescribeArmyLock(EmpireCompleteHumanView view, ArmyCompleteState army)
    {
        var battle = FindLockedArmyBattle(view, army);
        if (battle == null)
            return $"BattleIndex={army.ViewerBattleSlot}";
        string telemetry = EnginePanelInspector.FormatBattleTelemetryLine(battle, view);
        string reportSuffix = EnginePanelInspector.FormatBattleReportPromptSuffix(battle, view.Meta.EmpireIndex);
        return $"{telemetry}, CanHumanInstantResolve=`{battle.CanHumanInstantResolve}`{reportSuffix}";
    }

    private static string FormatArmyLockNextStep(EmpireCompleteHumanView view, ArmyCompleteState army)
    {
        var battle = FindLockedArmyBattle(view, army);
        if (battle != null)
        {
            var decision = EnginePanelInspector.EvaluateLiveBattleDecision(battle, view.Meta.EmpireIndex, siegeCommandAvailable: true);
            if (decision.AllowedBattleCommands.Count > 0)
            {
                string acts = string.Join(" | ", decision.AllowedBattleCommands.Select(a => $"\"{a}\""));
                return $"resolve active battle `battleId=\"{battle.BattleGuid}\"` first via `battle_command(battleId=\"{battle.BattleGuid}\", action={acts})`, then re-run battle_preview.";
            }
        }
        return "resolve the ongoing battle first (`battle_command`/`siege_command`, or wait for it to finish), then re-run battle_preview.";
    }
}
