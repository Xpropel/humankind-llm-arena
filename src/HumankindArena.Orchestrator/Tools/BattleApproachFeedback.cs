using System.Globalization;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator.Tools;

// Keep the schema advice separate from a withheld result. Never infer an
// obstacle or echo a route flag when the game withholds the path.
internal static class BattleApproachFeedback
{
    public const string Help="Omit all route fields for a direct preview. maxTurns asks for a path first. " +
        "Choose acceptHostileAtDestination=true to allow a foreign army at the endpoint, including an ally. Omission uses the game cursor.";

    // Direct results and path results are separate. Use only the already published split fields.
    internal static bool SeparateDirectResult(BattlePreviewDto p) =>
        (p.DirectPreviewStatus,p.DirectEngineValid,p.DirectIsFinished) is
            ("Confirmed",true,false) or ("EngineInvalid",false,false) or ("Finished",_,true);

    internal static string? DirectAdvice(BattlePreviewDto p) => p.DirectPreviewStatus switch
    {
        "NotAdjacent" => "A direct preview requires adjacency. Recheck after positions change.",
        "EngineInvalid" or "Finished" => "Wait for a change before repeating this direct preview.",
        "Stale" or "NotVisible" or "Unavailable" => "Refresh the player view before another direct preview.",
        _ => null
    };

    internal static string Unconfirmed(BattlePreviewRequestDto q,BattlePreviewDto p)
    {
        if(p.UnavailableReason!="ApproachUnavailable" || p.Succeeded || p.IsValid || !string.IsNullOrEmpty(p.PathResultStatus) ||
           p.EngineValid.HasValue || p.IsFinished.HasValue || q.Approach is not {MaxTurns:>0} a ||
           q.ArmyGuid==0 || q.ExpectedTurn<1 || string.IsNullOrWhiteSpace(q.ExpectedGameId) ||
           string.IsNullOrWhiteSpace(q.ExpectedLoadId))return "";
        // A city selector requests the center. The bridge does not bind a
        // district or expose a route when this read fails. Give only the
        // selector semantics and the separate direct adjacency observation.
        if(q.TargetSettlementGuid!=0)
        {
            if(p.TargetSelector!="targetCityId" || p.ApproachPreviewStatus!="Unavailable" ||
               p.DirectPreviewStatus!="NotAdjacent" || p.AttackerIsAdjacent!=false ||
               p.DirectEngineValid.HasValue || p.DirectIsFinished.HasValue || p.EffectiveApproach!=null ||
               p.ApproachStatus!=FieldApproachStatus.Unknown || p.AttackerArmyGuid!=q.ArmyGuid ||
               p.AttackerEmpireIndex!=p.ViewerEmpireIndex ||
               p.DefenderSettlementGuid.HasValue && p.DefenderSettlementGuid!=q.TargetSettlementGuid ||
               !PlayerViewBoundary.Matches(p.ViewerEmpireIndex,q,p))return "";
            return "\nThe city selector targets the city center. A direct preview requires adjacency to that center. "+
                "Changing route options cannot change the army's current position. "+
                "Wait for a change in position or visibility before repeating this preview.";
        }
        if(q.TargetArmyGuid==0)return "";
        // Identical guidance for omitted, explicit and default endpoint options.
        // Neither a withheld path nor a missing result proves which settings were applied.
        if(p is {TargetSelector:"targetArmyId",ApproachPreviewStatus:"Unavailable",ApproachStatus:FieldApproachStatus.Unknown,
            DirectPreviewStatus:"NotAdjacent",AttackerIsAdjacent:false,DirectEngineValid:null,DirectIsFinished:null,
            EffectiveApproach:null,AttackerPositionTileIndex:null,DefenderKind:"Army"} &&
            p.ApproachFailureReason==p.UnavailableReason && !q.IncludeInstantForecast && q.TargetArmyGuid!=q.ArmyGuid &&
            p.AttackerArmyGuid==q.ArmyGuid && p.DefenderGuid==q.TargetArmyGuid &&
            p.AttackerEmpireIndex==p.ViewerEmpireIndex && p.DefenderEmpireIndex>=0 &&
            p.DefenderEmpireIndex!=p.ViewerEmpireIndex && PlayerViewBoundary.Matches(p.ViewerEmpireIndex,q,p))
            return "\nThe requested approach has no visible result. Neither a path nor a blocker is established. "+
                "Destination options are requests only. No applied route settings were reported. "+
                "A direct preview requires adjacency. Route options cannot move the army. "+
                "Recheck current positions and visibility. Wait for a change before repeating this preview.";
        if((p.DirectPreviewStatus!="NotAdjacent" || p.AttackerIsAdjacent!=false) && DirectAdvice(p) is string next)
            return "\nThe requested approach has no visible result. Neither a path nor a blocker is established. "+next;
        return "\nThe requested approach has no visible result. Neither a path nor a blocker is established. "+
            "An AttackArmy menu check does not validate a route. For an occupied destination, review the tool card option for allowing a foreign army at the endpoint. "+
            (p.DirectPreviewStatus=="NotAdjacent" && p.AttackerIsAdjacent==false
                ? "A direct preview requires adjacency. Omitting route fields here would still leave the army out of reach. "
                : "For a direct preview from your current position, omit all route fields. ")+
            "Keep the target visible and refresh the army position before another attempt.";
    }

    internal static bool Matches(int viewer,BattlePreviewRequestDto q,BattlePreviewDto p)
    {
        if (p.EffectiveApproach is not {} actual)
        {
            // An early refusal can omit the attacker. A reported seat, including zero,
            // or army must agree with the request. Completed previews have a stricter check.
            if (p.Succeeded)return true;
            return (p.AttackerArmyGuid==0 || p.AttackerArmyGuid==q.ArmyGuid) &&
                (p.AttackerEmpireIndex==-1 || p.AttackerEmpireIndex==viewer);
        }
        if (q.Approach is not {MaxTurns:>0} asked || actual.MaxTurns!=asked.MaxTurns ||
            actual.AcceptHostileAtDestination==null || actual.ForcedPenultimateTile!=asked.ForcedPenultimateTile ||
            p.AttackerArmyGuid!=q.ArmyGuid || p.AttackerEmpireIndex!=viewer || p.AttackerTileIndex<0 ||
            p.DefenderGuid==0 || p.DefenderEmpireIndex<0 || p.DefenderEmpireIndex==viewer || p.BattleTileIndex<0 ||
            p.PathResultStatus is not ("Success" or "Fail") ||
            q.TargetArmyGuid!=0 && (p.DefenderKind!="Army" || p.DefenderGuid!=q.TargetArmyGuid) ||
            q.TargetDistrictGuid!=0 && (p.DefenderKind is not ("District" or "MainBorough") || p.DefenderGuid!=q.TargetDistrictGuid) ||
            q.TargetGuid!=0 && p.DefenderGuid!=q.TargetGuid ||
            q.TargetTileIndex>=0 && p.BattleTileIndex!=q.TargetTileIndex ||
            q.TargetSettlementGuid!=0 && (p.DefenderKind!="MainBorough" || p.DefenderSettlementGuid!=q.TargetSettlementGuid))
            return false;
        if (p.PathResultStatus=="Fail" && (p.Succeeded || p.IsValid || p.EngineValid!=null || p.IsFinished!=null ||
            p.ApproachStatus!=FieldApproachStatus.NoPath || p.RequestStatus!="Completed" || p.UnavailableReason!="ApproachFail"))
            return false;
        static bool Equal(bool? choice,bool? applied)=>!choice.HasValue || choice==applied;
        return Equal(asked.AcceptHostileAtDestination,actual.AcceptHostileAtDestination) &&
            Equal(asked.AcceptFriendlyAtDestination,actual.AcceptFriendlyAtDestination) &&
            Equal(asked.AcceptDirectTransition,actual.AcceptDirectTransition) &&
            Equal(asked.OneStepBeforeDestinationMustBeStoppable,actual.OneStepBeforeDestinationMustBeStoppable) &&
            Equal(asked.LastTransitionShouldNotEmbarkOrDisembark,actual.LastTransitionShouldNotEmbarkOrDisembark);
    }

    internal static string Effective(BattlePreviewDto p,RouteOptions? selected=null)
    {
        if (p.EffectiveApproach is not {MaxTurns:>0,AcceptHostileAtDestination:bool allow} options)return "";
        string source=selected==null?"":selected.AcceptHostileAtDestination.HasValue?" (explicit)":" (game cursor)";
        return "maxTurns="+options.MaxTurns.Value.ToString(CultureInfo.InvariantCulture)+
            $", acceptHostileAtDestination={allow}{source}";
    }

    internal static string? Failure(EmpireCompleteHumanView view,BattlePreviewRequestDto q,BattlePreviewDto p)
    {
        if (p.UnavailableReason!="ApproachFail" || p.PathResultStatus!="Fail" || p.EffectiveApproach==null ||
            !PlayerViewBoundary.Matches(view.Meta.EmpireIndex,q,p))return null;
        const string head="ERROR [BattlePreviewUnavailable] ApproachFail · PathResultStatus=Fail · ";
        string text=head+Effective(p,q.Approach)+(SeparateDirectResult(p)
            ? ". No combat verdict for the requested approach. No order sent." : ". No combat verdict. No order sent.");
        if (view.Meta.GameId!=q.ExpectedGameId || view.Meta.LoadId!=q.ExpectedLoadId ||
            view.Meta.Turn!=q.ExpectedTurn || view.Meta.WorldSeed.HasValue || view.UnavailableSections?.Count!=0 ||
            view.Map?.HexTilesIncluded!=true || view.Map.ExploredHexTiles==null ||
            FieldIdentity.Army(view,q.ArmyGuid)?.TileIndex!=p.AttackerTileIndex ||
            FieldIdentity.Visible(view,p.AttackerTileIndex)==null ||
            FieldIdentity.Visible(view,p.BattleTileIndex) is not {} cell || cell.Column!=p.BattleColumn ||
            cell.Row!=p.BattleRow)
            return text;
        string fortBlocker=SimulationOrderToolHandler.FormatVisibleFortificationBlocker(cell,view);
        if (p.DefenderKind is "District" or "MainBorough")
            return fortBlocker.Length>0
                ? text+$"\nTarget hex observation: {fortBlocker}. Path failure cause is unconfirmed"+
                    (DirectAdvice(p) is string next ? ". "+next : "; omit route fields for a direct preview from an adjacent tile.")
                : text;
        if (p.DefenderKind!="Army" ||
            FieldIdentity.VisibleForeignArmy(view,p.BattleTileIndex) is not {} target || target.IsInvisible==true ||
            target.ArmyGuid!=p.DefenderGuid || target.OwnerEmpireIndex!=p.DefenderEmpireIndex)
            return text;
        string option=q.Approach?.ForcedPenultimateTile.HasValue==true
            ? "The flag above belongs to the request. The game separately checks a forced final approach."
            : p.EffectiveApproach.AcceptHostileAtDestination==true
              ? "The request already allowed a foreign army at the endpoint. This cannot grant diplomatic or city access."
              : "This option excluded a foreign army at the endpoint, including an ally. Select true only to allow one.";
        string cause=fortBlocker.Length>0
            ? $" {fortBlocker}. Path failure cause is unconfirmed. "
            : " No specific blocker was identified. ";
        return text+"\n"+option+cause+
            (DirectAdvice(p) ?? "For a direct preview from the current position, omit all route fields.")+" "+
            "For movement, check map_route with the same target and your chosen options.";
    }
}
