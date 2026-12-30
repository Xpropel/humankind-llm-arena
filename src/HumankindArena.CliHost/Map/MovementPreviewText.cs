using System.Globalization;
using HumankindArena.Contracts;

namespace HumankindArena.CliHost;

// Format only steps which have passed the caller's seat and visibility checks.
// Identical FixedPoint values can be written by different native producers.
public static class MovementPreviewText
{
    public const string Guidance="Movement ratio is a share of a turn's movement allowance. Per-step MP spent is unavailable.";

    // Keep the engine's step clock separate from MaximumNumberOfTurns.
    // A preview can start with a future step when the formation is out of MP.
    internal static string RouteClock(RoutePreviewResponseDto answer,int turn)
    {
        if(!answer.Succeeded || answer.PathResultStatus!="Success" || answer.TerrainOnly || answer.TruncatedByUnexplored ||
            answer.RequestStatus!="Completed" || answer.AStarResultStatus!="Success" ||
            answer.EffectiveOptions?.ForcedPenultimateTile!=null || turn<=0 || answer.Steps is not {Count:>0} steps ||
            answer.TotalSteps!=steps.Count || answer.EffectiveOptions?.MaxTurns is not int horizon || horizon<=0 ||
            answer.Steps[^1]?.TurnIndex!=answer.TurnsRequired)return "";
        int last=1;
        foreach(var step in steps){
            if(step==null || step.TurnIndex<last || (long)turn+step.TurnIndex-1>int.MaxValue)
                return "Route timing is inconsistent. Check current movement before giving orders.";
            last=step.TurnIndex;
        }
        int first=steps[0].TurnIndex;
        string later=first>1?$" No step is shown for T{turn}. First projected step T{(long)turn+first-1}.":"";
        string cap=last>horizon?$" The final index exceeds maxTurns={horizon}.":"";
        return $"Step T1 is the current game turn ({turn}).{later} Projected arrival T{(long)turn+last-1}.{cap} "+
            "This preview sends no order. Check the army's actual position after moving.";
    }


    // This is a current map observation, never a cause or a prediction of
    // where either formation will be when a future step is attempted.
    internal static string CrossedFormation(EmpireCompleteHumanView v,ArmyCompleteState actor,RoutePreviewResponseDto path)
    {
        if(v?.Meta is not {IsAlive:true,WorldSeed:null,SeatObservationSequence:>0,EmpireIndex:>=0,Turn:>0,
            WorldWidth:>0,WorldHeight:>0,SandboxFrame:>=0} m || m.CapturedAtUtc==default ||
            string.IsNullOrWhiteSpace(m.GameId) || string.IsNullOrWhiteSpace(m.LoadId) || m.BridgeVersion!="0.6.20" ||
            v.UnavailableSections is not {Count:0} || actor==null || actor.ArmyGuid==0 ||
            !ReferenceEquals(FieldIdentity.Army(v,actor.ArmyGuid),actor) ||
            path is not {Succeeded:true,TerrainOnly:false,TruncatedByUnexplored:false,RequestStatus:"Completed",
                PathResultStatus:"Success",AStarResultStatus:"Success",UnexploredBoundaryTileIndex:<0,
                EffectiveOptions:{MaxTurns:>0,ForcedPenultimateTile:null},Steps:{Count:>=2},TurnsRequired:>1} ||
            path.LoadId!=m.LoadId || path.Turn!=m.Turn || path.ViewerEmpireIndex!=m.EmpireIndex ||
            path.ArmyGuid!=actor.ArmyGuid || path.OriginTileIndex!=actor.TileIndex || path.TargetTileIndex==actor.TileIndex ||
            path.Steps.Count!=path.TotalSteps || path.StepTileIndices?.Count!=path.TotalSteps ||
            path.StepTileIndices.Distinct().Count()!=path.TotalSteps || path.StepTileIndices.Contains(actor.TileIndex) ||
            path.StepTileIndices[^1]!=path.TargetTileIndex ||
            path.Steps[^1]?.TurnIndex!=path.TurnsRequired || (long)m.Turn+path.TurnsRequired-1>int.MaxValue ||
            path.Steps[0]?.TurnIndex!=1 || v.Military?.VisibleForeignArmies==null ||
            !RouteDisclosure.CurrentCell(v,actor.TileIndex) || FieldIdentity.Visible(v,actor.TileIndex)?.VisibleArmyGuid!=actor.ArmyGuid ||
            actor.Column!=actor.TileIndex%m.WorldWidth || actor.Row!=actor.TileIndex/m.WorldWidth)return "";
        int timing=1;
        for(int n=0;n<path.TotalSteps;n++){
            var s=path.Steps[n];
            if(!RouteDisclosure.PublicStep(s) || s.StepIndex!=n || s.TileIndex!=path.StepTileIndices[n] ||
                s.TurnIndex<timing || s.Column!=s.TileIndex%m.WorldWidth || s.Row!=s.TileIndex/m.WorldWidth)return "";
            timing=s.TurnIndex;
        }
        foreach(var s in path.Steps.TakeWhile(step=>step.TurnIndex==1)){
            var cell=FieldIdentity.Visible(v,s.TileIndex);
            if(cell==null || cell.VisibleArmyGuid==0)continue;
            var known=FieldIdentity.Army(v,cell.VisibleArmyGuid);
            if(known==null || known.ArmyGuid==actor.ArmyGuid || known.TileIndex!=s.TileIndex ||
                known.Column!=s.Column || known.Row!=s.Row || !RouteDisclosure.CurrentCell(v,s.TileIndex) ||
                v.Military.OwnArmies.Count(x=>x?.TileIndex==s.TileIndex)!=1 ||
                v.Military.VisibleForeignArmies.Any(x=>x?.TileIndex==s.TileIndex || x?.ArmyGuid==known.ArmyGuid))continue;
            var last=path.Steps[^1];
            return $"F{m.SandboxFrame} | Own army {known.ArmyGuid} currently at ({s.Column},{s.Row}) on this path. "+
                $"No tile is reserved. If another army moves first, recheck the route and stop ({last.Column},{last.Row}) before ordering.";
        }
        return "";
    }

    // FormatNativePath has checked the selection, all step tiles, flags and the last index.
    // Only the input view can establish occupancy. Route answers have no observation frame.
    internal static string? ForeignEndpoint(EmpireCompleteHumanView v,ArmyCompleteState actor,RoutePreviewResponseDto path)
    {
        if(v?.Meta is not {IsAlive:true,WorldSeed:null,SeatObservationSequence:>0,EmpireIndex:>=0,Turn:>0,
            BridgeVersion:"0.6.20",WorldWidth:>0,WorldHeight:>0,SandboxFrame:>=0} m ||
            m.EmpireIndex>=m.NumberOfMajorEmpires || m.CapturedAtUtc==default || m.EmpireGuid==0 || m.IsReady==true ||
            string.IsNullOrWhiteSpace(m.GameId) || string.IsNullOrWhiteSpace(m.LoadId) ||
            v.UnavailableSections is not {Count:0} ||
            (long)m.WorldWidth*m.WorldHeight>1_000_000 ||
            v.Military is not {OwnArmies:not null,VisibleForeignArmies:not null,ActiveBattles.Count:0} military ||
            actor is not {ArmyGuid:>0,IsLocked:false,IsRetreating:false,IsAutoExplore:false,ViewerBattleSlot:null,
                OwnCondition:{OwnRosterVerified:true,IsLockedByBattle:false},Units.Count:>0} ||
            actor.UnitsTotalCount!=actor.Units.Count || actor.Units.Any(u=>u==null || u.UnitGuid==0) ||
            actor.Units.Select(u=>u.UnitGuid).Distinct().Count()!=actor.Units.Count ||
            !ReferenceEquals(FieldIdentity.Army(v,actor.ArmyGuid),actor) ||
            path is not {Succeeded:true,TerrainOnly:false,TruncatedByUnexplored:false,RequestStatus:"Completed",
                PathResultStatus:"Success",AStarResultStatus:"Success",UnexploredBoundaryTileIndex:<0,
                EffectiveOptions:{MaxTurns:>0,ForcedPenultimateTile:null,AcceptHostileAtDestination:true},
                TotalSteps:>0 and <=8192,TurnsRequired:>0} ||
            path.LoadId!=m.LoadId || path.Turn!=m.Turn || path.ViewerEmpireIndex!=m.EmpireIndex ||
            path.ArmyGuid!=actor.ArmyGuid || path.OriginTileIndex!=actor.TileIndex || path.TargetTileIndex==actor.TileIndex ||
            path.Steps?.Count!=path.TotalSteps || path.StepTileIndices?.Count!=path.TotalSteps ||
            path.StepTileIndices[^1]!=path.TargetTileIndex || path.Steps[^1]?.TurnIndex!=path.TurnsRequired ||
            path.StepTileIndices.Distinct().Count()!=path.TotalSteps || path.StepTileIndices.Contains(actor.TileIndex) ||
            (long)m.Turn+path.TurnsRequired-1>int.MaxValue || !RouteDisclosure.CurrentCell(v,actor.TileIndex) ||
            !RouteDisclosure.CurrentCell(v,path.TargetTileIndex) ||
            FieldIdentity.VisibleForeignArmy(v,path.TargetTileIndex) is not {} other || other.IsInvisible==true ||
            other.OwnerEmpireIndex>=m.NumberOfMajorEmpires || other.ViewerBattleSlot!=null ||
            !Unique(actor) || !Unique(other))return null;
        int prior=1;
        for(int i=0;i<path.TotalSteps;i++){
            var step=path.Steps[i];
            if(step==null || step.TileIndex!=path.StepTileIndices[i] || step.TurnIndex<prior)return null;
            prior=step.TurnIndex;
        }
        return FormattableString.Invariant($"Input F{m.SandboxFrame}: foreign army at goal. Visible path only. move_army replans. Stop/attack unverified. See battle_preview.");

        bool Unique(ArmyCompleteState a) =>
            FieldIdentity.Visible(v,a.TileIndex) is {} h && h.Column==a.Column && h.Row==a.Row &&
            h.VisibleArmyGuid==a.ArmyGuid &&
            v.Map.ExploredHexTiles.Count(x=>x.VisibilityState=="LiveVisible" && x.VisibleArmyGuid==a.ArmyGuid)==1 &&
            military.OwnArmies.Concat(military.VisibleForeignArmies)
                .Count(x=>x==null || x.ArmyGuid==a.ArmyGuid || x.TileIndex==a.TileIndex)==1;
    }

    private enum Unit { Unknown, MovementRatio, BeforeSpeed }
    private static string Label(decimal? value,int? raw,Unit unit)
    {
        if (!value.HasValue)return "cost unknown";
        string text=value.Value.ToString("G29",CultureInfo.InvariantCulture);
        return (raw.HasValue ? unit : Unit.Unknown) switch
        {
            Unit.MovementRatio=>"movement ratio "+text,
            Unit.BeforeSpeed=>"transition cost before speed scaling "+text,
            _=>"native cost "+text+" (unit unknown)"
        };
    }

    // The supported world action cursor uses the regular FindPath overload
    // only with PenultimateTileIndex < 0. Failed paths have no unit guarantee.
    public static string CursorStep(ArmyCursorAnswer answer,ArmyCursorStep step) =>
        Label(step.TransitionCost,step.TransitionCostRaw,
            answer is {RequestStatus:"Completed",PathResult:"Success",Selection.Penultimate:-1}
                ? Unit.MovementRatio : Unit.Unknown);

    public static string RouteStep(RoutePreviewResponseDto answer,int index)
    {
        var step=answer.Steps[index];
        return Label(step.TransitionCost,step.TransitionCostRaw,Source(answer,index));
    }

    private static Unit Source(RoutePreviewResponseDto answer,int index)
    {
        if (!answer.Succeeded || answer.TerrainOnly || answer.RequestStatus!="Completed" ||
            answer.PathResultStatus!="Success" || answer.EffectiveOptions is not {MaxTurns:>0} options ||
            answer.TotalSteps!=answer.Steps.Count || !answer.Steps[index].IsExplored)return Unit.Unknown;
        // PathfindManager.Process(RequestPathfindAsync) calls Clear(), then
        // appends the direct evaluation. Never infer this from a missing code.
        if (answer.AStarResultStatus=="Unset" && options.AcceptDirectTransition==true &&
            options.ForcedPenultimateTile==null && answer.TotalSteps==1)return Unit.BeforeSpeed;
        if (answer.AStarResultStatus!="Success")return Unit.Unknown;
        if (options.ForcedPenultimateTile is int via)
        {
            // A forced ending appends one direct transition to the A* prefix.
            if (via<0 || answer.TotalSteps<2 || answer.Steps[^2]?.TileIndex!=via ||
                answer.Steps[^1]?.TurnIndex!=answer.Steps[^2].TurnIndex)return Unit.Unknown;
            if (index==answer.TotalSteps-1)return Unit.BeforeSpeed;
        }
        return Unit.MovementRatio;
    }
}
