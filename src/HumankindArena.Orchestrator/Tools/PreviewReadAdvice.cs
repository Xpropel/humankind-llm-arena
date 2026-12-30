using ArmyActionTime = HumankindArena.CliHost.ArmyActionTime;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator.Tools;

// Render a read-only suggestion from the exact viewer snapshot. Never ask the bridge or infer a hidden failure.
internal static class PreviewReadAdvice
{
    private static bool Current(EmpireCompleteHumanView v) =>
        v?.Meta is {IsAlive:true,EmpireIndex:>=0,Turn:>0,WorldSeed:null,WorldWidth:>0,WorldHeight:>0,
            SandboxFrame:>=0,SeatObservationSequence:>0} m && m.CapturedAtUtc!=default &&
        PlayerViewBoundary.SupportsLiveOrders(m.BridgeVersion) && (long)m.WorldWidth*m.WorldHeight<=1_000_000 &&
        !string.IsNullOrWhiteSpace(m.GameId) && !string.IsNullOrWhiteSpace(m.LoadId) &&
        v.UnavailableSections is {Count:0} && v.Map?.HexTilesIncluded==true &&
        v.Map.ExploredHexTiles!=null && !v.Map.ExploredHexTiles.Any(h=>h==null) &&
        v.Military?.OwnArmies!=null && v.Military.VisibleForeignArmies!=null &&
        !v.Military.OwnArmies.Any(a=>a==null) && !v.Military.VisibleForeignArmies.Any(a=>a==null);

    private static bool Visible(EmpireCompleteHumanView v,ArmyCompleteState? a,int tile) =>
        a!=null && a.ArmyGuid!=0 && a.TileIndex==tile && RouteDisclosure.CurrentCell(v,tile) &&
        FieldIdentity.Visible(v,tile) is {} cell && cell.Column==a.Column && cell.Row==a.Row &&
        cell.VisibleArmyGuid==a.ArmyGuid && (a.OwnerEmpireIndex!=v.Meta.EmpireIndex ||
            a.OwnCondition?.OwnRosterVerified==true && a.Units!=null && a.UnitsTotalCount==a.Units.Count) &&
        v.Map.ExploredHexTiles.Count(h=>h.VisibilityState=="LiveVisible" && h.VisibleArmyGuid==a.ArmyGuid)==1 &&
        v.Military.OwnArmies.Concat(v.Military.VisibleForeignArmies)
            .Count(other=>other!=null && (other.ArmyGuid==a.ArmyGuid || other.TileIndex==tile))==1;

    // Freeze only facts used by this read-only hint. DTOs may change while the preview is in flight.
    internal sealed record StealRead(string Game,string Load,string Version,int Seat,int Turn,int Frame,long? Observation,
        DateTimeOffset Captured,int Round,int Width,int Height,bool Wrap,ulong Army,int Origin,string Members,
        int Target,int Territory,int? Via,bool? Ranged,string? RouteKey);

    internal static StealRead? StealInput(ToolSessionContext ctx,EmpireCompleteHumanView v,ArmyCursorSelection q)
    {
        if(ctx.InputClosed || ctx.LastRefreshFailed || ctx.AfterReady || !Current(v) ||
            ctx.EmpireIndex!=v.Meta.EmpireIndex || ctx.Turn!=v.Meta.Turn ||
            q is not {Cursor:"StealTerritory",Source:{} src,Receiver:null,Target:int tile,SelectedUnits:{Length:>0}} ||
            !ctx.Bridge.IsCurrentCursorScope(q) || src.FromFrame!=v.Meta.SandboxFrame || src.Units==null ||
            src.Units.Length!=q.SelectedUnits.Length || !q.Bound(v) ||
            !Visible(v,FieldIdentity.Army(v,src.Formation),src.Tile) ||
            !RouteDisclosure.CurrentCell(v,tile) || FieldIdentity.Visible(v,tile) is not {} h ||
            v.Map.ExploredTerritories==null || v.Map.ExploredTerritories.Any(t=>t==null) ||
            !CombatPreviewChecks.ExploredTerritory(v,h.TerritoryIndex) ||
            v.Military.OwnArmies.Any(a=>a.ArmyGuid!=src.Formation &&
                a.Units?.Any(u=>u?.UnitGuid is ulong id && src.Units.Contains(id))==true))return null;
        // A separate map_route search has no custom last step or occupancy overrides.
        var route=q.Penultimate is null or -1 && h.VisibleArmyGuid==0 &&
            !v.Military.OwnArmies.Concat(v.Military.VisibleForeignArmies).Any(a=>a.TileIndex==tile) &&
            FieldIdentity.Army(v,src.Formation) is {IsAutoExplore:false,IsRetreating:false,
                OwnCondition.HasGoToAction:false,GoToDestinationTileIndex:null,GoToDestinationTurn:null}
            ? OwnReadKey(v,src.Formation,src.Tile) : null;
        var m=v.Meta;
        return new(m.GameId,m.LoadId,m.BridgeVersion,m.EmpireIndex,m.Turn,m.SandboxFrame,m.SeatObservationSequence,
            m.CapturedAtUtc,ctx.CurrentRoundIndex,m.WorldWidth,m.WorldHeight,m.WorldWrap,src.Formation,src.Tile,
            string.Join(",",q.SelectedUnits),tile,h.TerritoryIndex,q.Penultimate,q.Ranged,route);
    }

    internal static string StealHint(StealRead? input,ToolSessionContext ctx,EmpireCompleteHumanView v,
        ArmyCursorSelection q,Dictionary<string,string> args,ArmyCursorAnswer? result=null)
    {
        if(input==null || input!=StealInput(ctx,v,q) ||
            ArmyCursorCommands.Read(args,v,false,out var selected)!=null || !q.Corresponds(selected))return "";
        if(result!=null)
        {
            // Called only after Describe accepted this reply. A path and a cursor action have separate checks.
            if(result is not {ActionAtPosition:"StealTerritory",PathResult:"Success",
                PathFailures:[{Names:["CannotStealTarget"]}],Conditions:[{Names:[]}]} ||
                !result.InScope(q,v) || result.ForcedAction.Split('|').Count(s=>s==q.Cursor)!=1 ||
                result.ArmyFailures.Any(f=>f.Names.Length!=0))return "";
            return "Path found. CannotStealTarget blocks this previewed action. acceptConditions cannot override it. "+
                FormattableString.Invariant($"Recheck the F{input.Frame} input territory with view_panel(tab=\"military\", targetId=\"steal_target:{input.Army}:{input.Territory}\"). ")+
                FormattableString.Invariant($"Compare any visible StealableTile with ({input.Target%input.Width},{input.Target/input.Width}). Eligibility alone cannot authorize this action.");
        }
        string route=input.RouteKey==null ? "" : FormattableString.Invariant(
            $" For a separate one-turn search, read map_route(armyId=\"{input.Army}\", x={input.Target%input.Width}, y={input.Target/input.Width}, maxTurns=1). This checks movement only.");
        return FormattableString.Invariant($" StealTerritory input F{input.Frame}. Recheck map_hex(x={input.Target%input.Width}, y={input.Target/input.Width}). ")+
            FormattableString.Invariant($"view_panel(tab=\"military\", targetId=\"steal_target:{input.Army}:{input.Territory}\") checks territory eligibility only.")+
            " Compare any visible StealableTile with the requested hex. For current-tile affinity checks, read view_panel(tab=\"cultures\")."+
            " Route, order permission and failure cause remain unknown."+route;
    }

    internal static string SubsetMove(EmpireCompleteHumanView v,ArmyCursorSelection q,long? observation,DateTimeOffset captured)
    {
        if(!Current(v) || v.Meta.SeatObservationSequence!=observation || v.Meta.CapturedAtUtc!=captured ||
            q is not {Cursor:"Move",Source:{} src,Receiver:null,Target:int tile,SelectedUnits:{Length:>0}} ||
            src.FromFrame!=v.Meta.SandboxFrame || src.Units==null || q.SelectedUnits.Length>=src.Units.Length ||
            !q.Bound(v) || !Visible(v,FieldIdentity.Army(v,src.Formation),src.Tile) ||
            !RouteDisclosure.CurrentCell(v,tile) || q.Penultimate is >=0 && !RouteDisclosure.CurrentCell(v,q.Penultimate.Value) ||
            v.Map.ExploredTerritories==null || v.Map.ExploredTerritories.Any(t=>t==null) ||
            v.Map.ExploredTerritories.GroupBy(t=>t.TerritoryIndex).Any(g=>g.Count()!=1) ||
            v.Military.OwnArmies.Any(a=>a.ArmyGuid!=src.Formation &&
                a.Units?.Any(u=>u?.UnitGuid is ulong id && src.Units.Contains(id))==true))return "";
        string Cell(int i)=>FormattableString.Invariant($"map_hex(x={i%v.Meta.WorldWidth}, y={i/v.Meta.WorldWidth})");
        var via=q.Penultimate is int pen && pen>=0?", last-step origin "+Cell(pen):"";
        return FormattableString.Invariant($" Check units in view_panel(tab=\"military\", targetId=\"{src.Formation}\")")+
            ", destination "+Cell(tile)+via+". No path is confirmed for this subset. map_route checks the full army.";
    }

    internal static string? Ransack(EmpireCompleteHumanView v,ArmyCursorSelection q)
    {
        if (!Current(v) || q is not {Cursor:"Ransack",Source:{} src,Receiver:null,Target:int tile} ||
            src.FromFrame!=v.Meta.SandboxFrame || q.Penultimate is not (null or -1) || src.Units==null ||
            !q.Bound(v) || q.SelectedUnits.Length!=src.Units.Length ||
            FieldIdentity.Army(v,src.Formation) is not {} army || !Visible(v,army,src.Tile) ||
            !RouteDisclosure.CurrentCell(v,tile) || FieldIdentity.Visible(v,tile) is not
                {VisibleArmyGuid:0,VisibleDistrictGuid:>0} h || string.IsNullOrWhiteSpace(h.DistrictName) ||
            !CombatPreviewChecks.ExploredTerritory(v,h.TerritoryIndex) ||
            v.Military.OwnArmies.Any(a=>a!=army && a.Units?.Any(u=>u?.UnitGuid is ulong id && src.Units.Contains(id))==true) ||
            v.Military.OwnArmies.Concat(v.Military.VisibleForeignArmies).Any(a=>a.TileIndex==tile) ||
            v.Map.ExploredHexTiles.Count(x=>x.VisibilityState=="LiveVisible" && x.VisibleDistrictGuid==h.VisibleDistrictGuid)!=1)
            return null;

        // The visible speeds give context only. An unavailable cursor has no verified failure reason.
        string note=army.IsOnWater && army.Domain=="Water" && FieldIdentity.Visible(v,src.Tile)?.IsWater==true &&
            !h.IsWater && h.MovementType=="Ground" && army.Units.All(u=>u.IsEmbarked==false &&
                u.LandSpeed==0 && u.NavalSpeed is >0 and <float.PositiveInfinity)
            ? " The destination is land. Your units show 0 land speed and positive naval speed." : "";
        return note+FormattableString.Invariant($" For visible district candidates in the F{v.Meta.SandboxFrame} territory, try view_panel(tab=\"military\", targetId=\"ransack:{src.Formation}:{h.TerritoryIndex}\"). For unit actions at the tile, try view_panel(tab=\"military\", targetId=\"army_actions:{src.Formation}:{h.Column},{h.Row}\").")+
            " These read-only checks cannot confirm a route or the reason for the missing cursor.";
    }

    internal static string Transfer(EmpireCompleteHumanView v,ArmyCursorSelection q)
    {
        if (!Current(v) || q is not {Cursor:"Transfer",Source:{} src,Receiver:{} dst,Target:int tile} ||
            src.FromFrame!=v.Meta.SandboxFrame || q.Penultimate is not (null or -1) ||
            src.Units==null || dst.Units==null || !q.Bound(v) || q.SelectedUnits.Length!=src.Units.Length ||
            !Visible(v,FieldIdentity.Army(v,src.Formation),src.Tile) ||
            !Visible(v,FieldIdentity.Army(v,dst.Formation),tile))return "";
        // The cursor has no user-specified route horizon. State the one-turn diagnostic explicitly.
        return FormattableString.Invariant($" Check one turn of whole-army movement in your F{v.Meta.SandboxFrame} view with map_route(armyId=\"{src.Formation}\", x={tile%v.Meta.WorldWidth}, y={tile/v.Meta.WorldWidth}, maxTurns=1, acceptFriendlyAtDestination=true).")+
            " This read-only check cannot confirm a transfer. Recheck both armies before another preview.";
    }

    // Freeze only an already published own operation. Path availability, the reason and the
    // defender's options cannot establish it. Do not carry a mutable DTO across the bridge await.
    internal sealed record AnnexInput(string Game,string Load,int Seat,ulong Empire,int Turn,int Frame,
        long? Observation,DateTimeOffset Captured,int Width,int Height,bool Wrap,int Seats,int Round,
        ulong Army,int Tile,int Territory,string Members,ArmyActionTime.Pin Pin,ulong Other,int Owner,int Target,
        (int? Turns,int? Via,bool? Friendly,bool? Hostile,bool? Stop,bool? Coast,bool? Direct) Asked)
    {
        internal string? Advice(ToolSessionContext ctx,EmpireCompleteHumanView v,
            BattlePreviewRequestDto q,BattlePreviewDto p)
        {
            if(p is not {Succeeded:false,IsValid:false,UnavailableReason:"ApproachUnavailable",
                ApproachFailureReason:"ApproachUnavailable",ApproachPreviewStatus:"Unavailable",
                ApproachStatus:FieldApproachStatus.Unknown,DirectPreviewStatus:"NotAdjacent",AttackerIsAdjacent:false,
                EngineValid:null,IsFinished:null,DirectEngineValid:null,DirectIsFinished:null,DirectOrderAllowed:null,
                ResultFrame:null,AttackerPositionTileIndex:null,EffectiveApproach:null,PathResultStatus:null,
                TargetSelector:"targetArmyId",DefenderKind:"Army",DefenderSettlementGuid:null} ||
                Width<=0 || Height<=0 || p.AttackerArmyGuid!=Army || p.AttackerEmpireIndex!=Seat || p.AttackerTileIndex!=Tile ||
                p.DefenderGuid!=Other || p.DefenderEmpireIndex!=Owner || p.BattleTileIndex!=Target ||
                p.BattleColumn!=Target%Width || p.BattleRow!=Target/Width ||
                !PlayerViewBoundary.Matches(Seat,q,p) || this!=CaptureAnnex(ctx,v,q))return null;

            // The origin is the request input, not a result clock. Keep both split blocks intact.
            string text=FormattableString.Invariant(
                $"\nInput T{Turn} E{Seat} F{Frame} SeatObsSeq={Observation}. Your armyId={Army} was annexing. Repeating expansionist_annex requests a stop.")+
                " The reason for this unavailable preview is unknown. No path, blocker or applied settings confirmed."+
                " A direct preview requires adjacency. Recheck position and visibility after a change.";
            return text.Length<=BattleApproachFeedback.Unconfirmed(q,p).Length ? text : null;
        }
    }

    internal static AnnexInput? CaptureAnnex(ToolSessionContext ctx,EmpireCompleteHumanView v,BattlePreviewRequestDto q)
    {
        if(q?.Approach is not {MaxTurns:>0} o || o.ForcedPenultimateTile is <0 || q.ArmyGuid==0 || q.TargetArmyGuid==0 ||
            q.ArmyGuid==q.TargetArmyGuid || q.TargetGuid!=0 || q.TargetDistrictGuid!=0 ||
            q.TargetSettlementGuid!=0 || q.TargetTileIndex!=-1 || q.IncludeInstantForecast ||
            ctx.InputClosed || ctx.LastRefreshFailed || ctx.AfterReady ||
            v?.Meta is not {BridgeVersion:"0.6.20",EmpireGuid:>0} m || m.IsReady==true ||
            m.EmpireIndex!=ctx.EmpireIndex || m.Turn!=ctx.Turn || m.EmpireIndex>=m.NumberOfMajorEmpires ||
            q.ExpectedTurn!=m.Turn || q.ExpectedLoadId!=m.LoadId || q.ExpectedGameId!=m.GameId ||
            FieldIdentity.Army(v,q.ArmyGuid) is not {State:"StealingTerritory",IsLocked:false,IsRetreating:false} own ||
            own.OwnCondition is not {OwnRosterVerified:true} condition || condition.IsLockedByBattle==true ||
            condition.HasGoToAction==true || condition.CanFurtherGoToAction==true ||
            own.GoToDestinationTileIndex!=null || own.GoToDestinationTurn!=null ||
            own.ViewerBattleSlot>=0 || own.NativeBattleIndex>=0 || own.IsAutoExplore==true ||
            own.Units is not {Count:>0} || own.Units.Any(u=>u?.UnitGuid is not >0) ||
            !Current(v) || !Visible(v,own,own.TileIndex) ||
            FieldIdentity.Visible(v,own.TileIndex)?.TerritoryIndex!=own.TerritoryIndex ||
            ArmyActionTime.OwnAnnexation(v,own) is not {Left:>0} pin ||
            v.Map.ExploredTerritories==null || v.Map.ExploredTerritories.Any(t=>t==null) ||
            v.Map.ExploredTerritories.Count(t=>t.TerritoryIndex==own.TerritoryIndex)!=1 ||
            v.EraAndCulture?.AffinityTargets is not {Ability:AffinityChoices.Expansionist} table ||
            !AffinityChoices.Scoped(v) ||
            !table.Targets.Any(t=>t.TargetId==q.ArmyGuid && t.Annexing==true && t.TerritoryActionTurns==null) ||
            v.Military.VisibleForeignArmies.Where(a=>a.ArmyGuid==q.TargetArmyGuid).Take(2).ToArray() is not [var enemy] ||
            enemy.OwnerEmpireIndex<0 || enemy.OwnerEmpireIndex==m.EmpireIndex || enemy.IsInvisible==true ||
            enemy.TileIndex==own.TileIndex || !Visible(v,enemy,enemy.TileIndex))return null;

        var members=new System.Collections.Generic.HashSet<ulong>();
        foreach(var unit in own.Units)
            if(unit?.UnitGuid is not ulong unitId || unitId==0 || !members.Add(unitId))return null;
        if(v.Military.OwnArmies.Any(a=>a!=own &&
            a.Units?.Any(u=>u?.UnitGuid is ulong id && members.Contains(id))==true))return null;
        return new(m.GameId,m.LoadId,m.EmpireIndex,m.EmpireGuid,m.Turn,m.SandboxFrame,m.SeatObservationSequence,
            m.CapturedAtUtc,m.WorldWidth,m.WorldHeight,m.WorldWrap,m.NumberOfMajorEmpires,ctx.CurrentRoundIndex,
            q.ArmyGuid,own.TileIndex,own.TerritoryIndex,string.Join(",",members.OrderBy(id=>id)),pin,
            enemy.ArmyGuid,enemy.OwnerEmpireIndex,enemy.TileIndex,
            (o.MaxTurns,o.ForcedPenultimateTile,o.AcceptFriendlyAtDestination,o.AcceptHostileAtDestination,
             o.OneStepBeforeDestinationMustBeStoppable,o.LastTransitionShouldNotEmbarkOrDisembark,o.AcceptDirectTransition));
    }

    // Only an optional selector for a separate player read. A one-turn range
    // is independent of all selected (or withheld) path options.
    internal static string? OwnReadKey(EmpireCompleteHumanView v,ulong id,int tile)
    {
        if(!Current(v) || v.Meta.EmpireGuid==0 || v.Meta.EmpireIndex>=v.Meta.NumberOfMajorEmpires ||
            FieldIdentity.Army(v,id) is not {IsLocked:false,State:"Idle",OwnCondition.IsLockedByBattle:false} own ||
            own.UpgradeFailureFlags?.Contains("ArmyLockedByBattle",StringComparison.Ordinal)==true ||
            own.HealFailureFlags?.Contains("ArmyLockedByBattle",StringComparison.Ordinal)==true ||
            own.ViewerBattleSlot is >=0 || !Visible(v,own,tile) ||
            MovementSearch.TrySelect(v,id,1,out _) is not {} read || read.Origin!=tile)return null;
        return FormattableString.Invariant($"{v.Meta.EmpireGuid}/{v.Meta.NumberOfMajorEmpires}/{read.Roster}");
    }

    internal static string RangeRead(ulong id)=>FormattableString.Invariant(
        $"Read-only movement check for this turn: view_panel(tab=\"military\", targetId=\"range:{id}:1\"). Visible stops alone cannot confirm a route or attack.");

    internal static string DirectRead(EmpireCompleteHumanView v,BattlePreviewRequestDto q,
        BattlePreviewDto p,bool confirmedVisible,float? ratio)
    {
        if(q is not {Approach:null,IncludeInstantForecast:false} ||
            p is not {Succeeded:true,IsValid:false,EngineValid:false,IsFinished:false,RequestStatus:"Completed",
                DirectPreviewStatus:"EngineInvalid",ApproachPreviewStatus:"Omitted",EffectiveApproach:null,
                DirectEngineValid:null,DirectIsFinished:null,PathResultStatus:null} ||
            !string.IsNullOrEmpty(p.UnavailableReason) || !string.IsNullOrEmpty(p.ApproachFailureReason) ||
            !Current(v) || p.ResultFrame!=v.Meta.SandboxFrame || p.GameId!=v.Meta.GameId || p.LoadId!=v.Meta.LoadId ||
            p.Turn!=v.Meta.Turn || !PlayerViewBoundary.Matches(v.Meta.EmpireIndex,q,p) ||
            p.AttackerPositionTileIndex!=p.AttackerTileIndex ||
            OwnReadKey(v,q.ArmyGuid,p.AttackerTileIndex)==null)return "";
        if(ratio==0f && q.TargetTileIndex>=0 && p.TargetSelector=="targetX/Y")
            return FormattableString.Invariant($"Read-only unit checks: view_panel(tab=\"military\", targetId=\"army_actions:{q.ArmyGuid}\"). Zero MP is a movement reading. The refusal cause is unknown.");
        if(!confirmedVisible || ratio is not (>0 and <=1) || p.AttackerIsAdjacent!=false || p.BattleTileIndex==p.AttackerTileIndex ||
            q.TargetArmyGuid==0 || p.TargetSelector!="targetArmyId" ||
            FieldIdentity.VisibleForeignArmy(v,p.BattleTileIndex) is not {} target || target.IsInvisible==true ||
            target.ArmyGuid!=q.TargetArmyGuid || target.OwnerEmpireIndex!=p.DefenderEmpireIndex ||
            target.Column!=p.BattleColumn || target.Row!=p.BattleRow || !Visible(v,target,p.BattleTileIndex))return "";
        return RangeRead(q.ArmyGuid);
    }

    internal static string Matchup(EmpireCompleteHumanView v,BattlePreviewRequestDto q,BattlePreviewDto p)
    {
        if (!Current(v) || q?.Approach?.MaxTurns is not int turns || turns<=0 || q.TargetArmyGuid==0 ||
            p is not {Succeeded:true,IsValid:false,EngineValid:false,IsFinished:false,RequestStatus:"Completed",
                ApproachStatus:FieldApproachStatus.PathFound,ApproachPreviewStatus:"Confirmed",PathResultStatus:"Success",
                DirectPreviewStatus:"EngineInvalid",TargetSelector:"targetArmyId",EffectiveApproach:not null} ||
            p.DirectEngineValid.HasValue || p.DirectIsFinished.HasValue ||
            !string.IsNullOrEmpty(p.UnavailableReason) || !string.IsNullOrEmpty(p.ApproachFailureReason) ||
            p.ResultFrame!=v.Meta.SandboxFrame || p.GameId!=v.Meta.GameId || p.LoadId!=v.Meta.LoadId ||
            p.Turn!=v.Meta.Turn || !PlayerViewBoundary.Matches(v.Meta.EmpireIndex,q,p) ||
            p.AttackerPositionTileIndex is not int approach || !RouteDisclosure.CurrentCell(v,approach) ||
            approach==p.BattleTileIndex || q.Approach.ForcedPenultimateTile is int via && via!=approach ||
            !Visible(v,FieldIdentity.Army(v,q.ArmyGuid),p.AttackerTileIndex) ||
            FieldIdentity.VisibleForeignArmy(v,p.BattleTileIndex) is not {} target || target.IsInvisible==true ||
            target.OwnerEmpireIndex!=p.DefenderEmpireIndex || target.ArmyGuid!=q.TargetArmyGuid ||
            target.Column!=p.BattleColumn || target.Row!=p.BattleRow || !Visible(v,target,p.BattleTileIndex) ||
            MovementSearch.TrySelect(v,q.ArmyGuid,turns,out _) is not {} move || move.Origin!=p.AttackerTileIndex)return "";
        return FormattableString.Invariant($"Inspect visible stops with view_panel(tab=\"military\", targetId=\"range:{q.ArmyGuid}:{turns}\").")+
            " This read-only range uses your chosen horizon and cannot confirm an attack.";
    }
}
