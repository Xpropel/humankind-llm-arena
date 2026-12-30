using System.Globalization;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

internal sealed partial class PreparationOrder
{
    // A direct start and a one-turn move-and-cut are different explicit orders.
    // There is no target search, implicit stop, or alternative order on rejection.
    private bool IsFieldStart => Tool=="army_upkeep" && Args.GetValueOrDefault("op") is "cut_forest" or "ransack" or "move_cut_forest";
    internal sealed record FieldStart(ulong Army,int X,int Y,bool Cut,bool Move);
    internal FieldStart? ReadFieldStart()
    {
        if (!IsFieldStart || Args.Count!=5)return null;
        bool move=Args["op"]=="move_cut_forest";
        if ((move ? Args.GetValueOrDefault("maxTurns")!="1" || !PlayerRouteInput.Parse(Args,out _,out _) :
                    Args.GetValueOrDefault("stop")!="false") ||
            !ulong.TryParse(Args.GetValueOrDefault("armyId"),NumberStyles.None,CultureInfo.InvariantCulture,out var id) || id==0 ||
            !int.TryParse(Args.GetValueOrDefault("x"),NumberStyles.None,CultureInfo.InvariantCulture,out var x) ||
            !int.TryParse(Args.GetValueOrDefault("y"),NumberStyles.None,CultureInfo.InvariantCulture,out var y))return null;
        return new(id,x,y,move || Args["op"]=="cut_forest",move);
    }

    internal static void ValidateFieldSteps(ScenarioPlan plan)
    {
        var seen=new HashSet<(int,ulong)>();
        foreach (var step in plan.AtHandoff.Where(s=>s.IsFieldStart))
        {
            if (string.IsNullOrWhiteSpace(plan.SourceFile) || string.IsNullOrWhiteSpace(plan.SourceSha256) ||
                plan.NewGame!=null || step.ReadFieldStart() is not {} selection || !seen.Add((step.Seat,selection.Army)))
                throw new InvalidDataException("Opening field work requires a hash-checked save copy and one explicit start per selected army.");
        }
    }

    internal NativeCombatQueryRequest? FieldPreview(EmpireCompleteHumanView v)
    {
        if (ReadFieldStart() is not {} f || v.Meta.EmpireIndex!=Seat || !v.Meta.IsAlive || v.UnavailableSections?.Count!=0 ||
            Turn!=-1 && Turn!=v.Meta.Turn || f.X>=v.Meta.WorldWidth || f.Y>=v.Meta.WorldHeight ||
            (long)f.Y*v.Meta.WorldWidth+f.X>int.MaxValue)return null;
        int tile=f.Y*v.Meta.WorldWidth+f.X;
        if (!FieldSourceCurrent(v,f.Army,tile,f.Move) || !f.Cut &&
            !CombatPreviewChecks.ExploredTerritory(v,FieldIdentity.Visible(v,tile).TerritoryIndex))return null;
        return new NativeCombatQueryRequest
        {
            Viewer=Seat,GameId=v.Meta.GameId,LoadId=v.Meta.LoadId,Turn=v.Meta.Turn,ArmyGuid=f.Army,
            Kind=f.Cut ? CombatPreviewChecks.CutForestKind : CombatPreviewChecks.RansackTargetsKind,
            TerritoryIndex=f.Cut ? null : FieldIdentity.Visible(v,tile).TerritoryIndex
        };
    }

    internal static bool FieldSourceCurrent(EmpireCompleteHumanView v,ulong army,int tile,bool move) =>
        v.Meta.IsAlive && v.UnavailableSections?.Count==0 && FieldIdentity.Army(v,army) is {} a &&
        (a.TileIndex==tile)!=move && FieldIdentity.Visible(v,a.TileIndex) is {} origin &&
        a.Column==origin.Column && a.Row==origin.Row && a.State=="Idle" && a.IsLocked==false &&
        a.OwnCondition?.IsLockedByBattle==false && a.OwnCondition.HasGoToAction==false &&
        a.ViewerBattleSlot is not >=0 && FormationRoster.Select(v,false,army)!=null &&
        FieldIdentity.Visible(v,tile) is {} h && v.Map.ExploredHexTiles.Count(x=>x.TileIndex==tile)==1 &&
        (!move || h.VisibleArmyGuid is not >0) && !v.Military.ActiveRansacks.Any(r=>r.ArmyGuid==army);

    internal static bool SameFieldDestination(EmpireCompleteHumanView before,EmpireCompleteHumanView current,int tile) =>
        FieldIdentity.Visible(before,tile) is {} old && FieldIdentity.Visible(current,tile) is {} now &&
        old.TerritoryIndex==now.TerritoryIndex && old.TerrainType==now.TerrainType &&
        old.VisibleArmyGuid==now.VisibleArmyGuid && old.VisibleDistrictGuid==now.VisibleDistrictGuid &&
        old.DistrictName==now.DistrictName;

    internal RoutePreviewRequestDto? FieldRoute(EmpireCompleteHumanView v)
    {
        if (ReadFieldStart() is not {Move:true} f || FieldPreview(v)==null ||
            FieldIdentity.Army(v,f.Army) is not {} source || !PlayerRouteInput.Parse(Args,out var options,out _))return null;
        return new RoutePreviewRequestDto {ArmyGuid=f.Army,LoadId=v.Meta.LoadId,ExpectedTurn=v.Meta.Turn,
            ExpectedOriginTileIndex=source.TileIndex,TargetTileIndex=f.Y*v.Meta.WorldWidth+f.X,Options=options};
    }

    private bool FieldRouteApproved(EmpireCompleteHumanView before,EmpireCompleteHumanView current,RoutePreviewResponseDto? route) =>
        FieldRoute(before) is {} query && SameTurnFieldRoute(before,current,query,route);

    internal static bool SameTurnFieldRoute(EmpireCompleteHumanView before,EmpireCompleteHumanView current,
        RoutePreviewRequestDto query,RoutePreviewResponseDto? route)
    {
        // Both native pathfinders number the current turn as 1. FillAvailableCutForest
        // queries only that horizon. The operator must explicitly select the same one.
        if (!PlayerViewBoundary.SameFrameScope(before,current) || query.LoadId!=before.Meta.LoadId ||
            query.ExpectedTurn!=before.Meta.Turn || query.Options?.MaxTurns!=1 ||
            query.ExpectedOriginTileIndex!=FieldIdentity.Army(before,query.ArmyGuid)?.TileIndex ||
            query.ExpectedOriginTileIndex!=FieldIdentity.Army(current,query.ArmyGuid)?.TileIndex ||
            route?.Succeeded!=true || route.TerrainOnly ||
            route.TruncatedByUnexplored || route.UnexploredBoundaryTileIndex>=0 || route.TurnsRequired!=query.Options.MaxTurns ||
            route.Steps==null || route.Steps.Any(x=>x==null) || !PlayerViewBoundary.Matches(before.Meta.EmpireIndex,query,route))return false;
        var seen=new HashSet<int>();
        for (int i=0;i<route.Steps.Count;i++)
        {
            var step=route.Steps[i];
            if (step.StepIndex!=i || !step.IsExplored || step.TurnIndex!=query.Options.MaxTurns ||
                !seen.Add(step.TileIndex) || FieldIdentity.Visible(before,step.TileIndex) is not {} old ||
                FieldIdentity.Visible(current,step.TileIndex) is not {} now || old.Column!=step.Column || old.Row!=step.Row ||
                now.Column!=step.Column || now.Row!=step.Row || old.TerrainType!=now.TerrainType)return false;
        }
        return true;
    }

    internal bool FieldApproved(EmpireCompleteHumanView before,EmpireCompleteHumanView current,
        NativeCombatQueryRequest request,NativeCombatQueryResponse? response,RoutePreviewResponseDto? route=null)
    {
        if (ReadFieldStart() is not {} f || !PlayerViewBoundary.SameFrameScope(before,current) ||
            before.Meta.BridgeVersion!=current.Meta.BridgeVersion || !CombatPreviewChecks.SameRequest(request,FieldPreview(before)) ||
            !CombatPreviewChecks.SameRequest(request,FieldPreview(current)) || response?.Succeeded!=true || response.SandboxFrame>current.Meta.SandboxFrame ||
            !CombatPreviewChecks.SafeResponse(before,current,request,response))return false;
        var source=FormationRoster.Select(before,false,f.Army);
        if (source==null || !source.Matches(current) ||
            (f.Move ? !FieldRouteApproved(before,current,route) : route!=null))return false;
        int tile=f.Y*before.Meta.WorldWidth+f.X;
        if (!SameFieldDestination(before,current,tile))return false;
        var now=FieldIdentity.Visible(current,tile);
        if (f.Cut)
        {
            var cut=response.CutForest;
            var rows=cut?.Targets?.Where(t=>t.TileIndex==tile).Take(2).ToArray();
            return cut?.ArmyFailureFlags=="None" && rows?.Length==1 && rows[0].Column==f.X && rows[0].Row==f.Y &&
                rows[0].FailureFlags=="None" && rows[0].CanCut==true;
        }
        var candidates=response.RansackTargets?.Targets?.Where(t=>t.TileIndex==tile).Take(2).ToArray();
        if (candidates?.Length!=1)return false;
        var selected=candidates[0];
        if (selected.Column!=f.X || selected.Row!=f.Y || selected.FailureFlags!="None" ||
            string.IsNullOrWhiteSpace(selected.TargetType) || selected.TargetType is "None" or "Invalid")return false;
        if (selected.TargetType=="RoundHouse")
            return StrikePreviewRules.ObservedSite(before,tile)?.Kind=="Roundhouse" &&
                StrikePreviewRules.ObservedSite(current,tile)?.Kind=="Roundhouse";
        return selected.TargetEmpireIndex is int owner && owner>=0 && owner!=Seat &&
            CombatPreviewChecks.KnowsAnyEmpire(before,owner) && CombatPreviewChecks.KnowsAnyEmpire(current,owner) &&
            !string.IsNullOrWhiteSpace(now.DistrictName) && now.DistrictName==selected.DistrictDefinitionName;
    }

    private async Task<EmpireCompleteHumanView> ReviewFieldAsync(BridgeApiClient bridge,EmpireCompleteHumanView view,CancellationToken ct)
    {
        var request=FieldPreview(view) ?? throw new InvalidDataException(
            "Select an idle own army and an explicit visible field tile matching the selected operation. No order sent.");
        var path=FieldRoute(view);
        var route=path==null?null:await bridge.TryPreviewArmyRouteAsync(Seat,path,ct);
        var answer=await bridge.TryCombatPreviewAsync(request,view,ct);
        var current=await bridge.GetEmpireHumanViewAsync(Seat,true,true,ct);
        if (current==null || !FieldApproved(view,current,request,answer,route))
        {
            string reason="";
            if (current!=null && ReadFieldStart() is {Cut:true} f &&
                CombatPreviewChecks.SafeResponse(view,current,request,answer) && answer?.CutForest is {} cut)
            {
                int tile=f.Y*view.Meta.WorldWidth+f.X;
                var targets=cut.Targets.Where(t=>t.TileIndex==tile).Take(2).ToArray();
                string flags=targets.Length==1?targets[0].FailureFlags??"unavailable":"unavailable";
                reason=$" Army flags {cut.ArmyFailureFlags??"unavailable"}, selected tile flags {flags}.";
                if (f.Move && !FieldRouteApproved(view,current,route))reason+=" No verified same-turn visible route.";
            }
            throw new InvalidDataException("The game did not confirm this exact field selection."+reason+" No order sent.");
        }
        return current;
    }

    internal bool SameFieldStart(EmpireCompleteHumanView before,string callId,ToolProcessOutcome outcome)
    {
        if (ReadFieldStart() is not {} f || FieldPreview(before)==null || string.IsNullOrWhiteSpace(callId) ||
            !outcome.Succeeded || outcome.AuditedActions.Count!=1)return false;
        var after=outcome.UpdatedView;
        var (cmd,ticket)=outcome.AuditedActions[0];
        int tile=f.Y*before.Meta.WorldWidth+f.X;
        if (!PlayerViewBoundary.SameFrameScope(before,after) || after.Meta.BridgeVersion!=before.Meta.BridgeVersion ||
            after.UnavailableSections?.Count!=0 || after.Meta.SandboxFrame<=before.Meta.SandboxFrame ||
            FieldIdentity.Visible(after,tile)==null || FormationRoster.Select(before,false,f.Army) is not {} original ||
            FormationRoster.Select(after,false,f.Army) is not {} moved || !original.Units.SequenceEqual(moved.Units) ||
            FieldIdentity.Army(after,f.Army) is not {} actor || actor.TileIndex!=tile || actor.Column!=f.X || actor.Row!=f.Y ||
            cmd.ActionId!=callId || cmd.ActionType!=(f.Move?"goto_and_cut_forest":f.Cut?"cut_forest":"ransack_tile") ||
            cmd.Parameters.Count!=3 || (f.Move ? cmd.Parameters.GetValueOrDefault("maxTurns")!=Args["maxTurns"] :
                cmd.Parameters.GetValueOrDefault("stop")!="false") ||
            cmd.Parameters.GetValueOrDefault("armyGuid")!=Args["armyId"] ||
            cmd.Parameters.GetValueOrDefault("tileIndex")!=tile.ToString(CultureInfo.InvariantCulture) ||
            !ticket.Succeeded || ticket.IsTimeout || ticket.OutcomeKind!=OrderOutcomeKind.Applied ||
            ticket.ActionId!=callId || ticket.ActionType!=cmd.ActionType || ticket.OrderResponse!="Valid" ||
            ticket.PostOrderResponse!="Valid" || ticket.OrderType!=(f.Move?"OrderGoToAndCutForest":f.Cut?"OrderCutForest":"OrderRansack"))return false;
        if (f.Cut)return actor.State=="CuttingForest";
        var active=after.Military.ActiveRansacks.Where(r=>r.ArmyGuid==f.Army).Take(2).ToArray();
        return actor.State=="Ransacking" && active.Length==1 && active[0].ArmyEmpireIndex==Seat &&
            active[0].TileIndex==tile && active[0].Column==f.X && active[0].Row==f.Y &&
            ActionAvailabilityEvaluator.IsAllocatedRansack(active[0]);
    }
}
