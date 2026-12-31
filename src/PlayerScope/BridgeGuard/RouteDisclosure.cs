#nullable disable
using System.Linq;
using HumankindArena.Contracts;

namespace HumankindArena.PlayerScope
{
    // The unrestricted destination choice is separate from inspecting the
    // route and from testing optional endpoint conditions.
    public static class RouteDisclosure
    {
        public static bool EndpointOptions(RouteOptions o) => o!=null &&
            (o.ForcedPenultimateTile.HasValue || o.AcceptFriendlyAtDestination.HasValue ||
             o.AcceptHostileAtDestination.HasValue || o.OneStepBeforeDestinationMustBeStoppable.HasValue ||
             o.LastTransitionShouldNotEmbarkOrDisembark.HasValue || o.AcceptDirectTransition.HasValue);

        public static bool CurrentCell(EmpireCompleteHumanView v,int tile) =>
            v?.Map?.HexTilesIncluded==true && v.Map.ExploredHexTiles!=null &&
            !v.Map.ExploredHexTiles.Any(h=>h==null) && v.Map.ExploredHexTiles.Count(h=>h.TileIndex==tile)==1 &&
            FieldIdentity.Visible(v,tile)!=null;

        public static bool SameOptions(RouteOptions selected,RouteOptions actual)
        {
            if (selected==null || actual==null || !(selected.MaxTurns>0) || selected.MaxTurns!=actual.MaxTurns)return false;
            bool Matches(bool? x,bool? y)=>!x.HasValue || x==y;
            return selected.ForcedPenultimateTile==actual.ForcedPenultimateTile &&
                Matches(selected.AcceptFriendlyAtDestination,actual.AcceptFriendlyAtDestination) &&
                Matches(selected.AcceptHostileAtDestination,actual.AcceptHostileAtDestination) &&
                Matches(selected.OneStepBeforeDestinationMustBeStoppable,actual.OneStepBeforeDestinationMustBeStoppable) &&
                Matches(selected.LastTransitionShouldNotEmbarkOrDisembark,actual.LastTransitionShouldNotEmbarkOrDisembark) &&
                Matches(selected.AcceptDirectTransition,actual.AcceptDirectTransition);
        }

        // Wording only. The caller separately proves visibility, adjacency and zero returned steps.
        // A forced approach or disabled shortcut cannot establish failure of the direct step.
        public static bool DirectStepLabel(RouteOptions effective,string status) =>
            status=="Fail" && effective is {AcceptDirectTransition:true,ForcedPenultimateTile:null};

        // Keep the public failure marker even when the requested approach excludes a direct step.
        // Never publish a status from the request unless the caller proved an adjacent zero-step failure.
        public static string UnconfirmedPath(bool publicAdjacentZero,RouteOptions effective,string status)
        {
            if (!publicAdjacentZero || status!="Fail" ||
                effective is not {MaxTurns:>0,AcceptDirectTransition:not null} || effective.ForcedPenultimateTile<0)
                return "A complete player route could not be confirmed. No order sent.";
            return DirectStepLabel(effective,status)
                ? "Direct adjacent step failed with native PathResultStatus=Fail (0 steps returned). No order sent."
                : "Adjacent route search failed with native PathResultStatus=Fail (0 steps returned). No order sent.";
        }

        private static bool PublicFlags(string flags) => flags!=null && flags.Split('|').All(s=>
            FormationButtonChecks.Identifier(s) && !FormationButtonChecks.IsSensitiveFlagName(s) &&
            s is not ("UnderFogOfWar" or "OpponentOnTile" or "BattleOnTile" or "EnemyCityOnTile" or "EnemyOnTile" or "AllyOnTile"));

        public static bool PublicStep(RouteStepDto step) => step!=null && step.TileIndex>=0 && step.IsExplored &&
            PublicFlags(step.TransitionFlags) && (step.DestinationFlags==null || PublicFlags(step.DestinationFlags));

        public static bool Bound(RoutePreviewRequestDto q,RoutePreviewResponseDto a)
        {
            if (a.Steps==null || a.StepTileIndices==null || a.TotalSteps!=a.Steps.Count ||
                a.TotalSteps!=a.StepTileIndices.Count || a.TruncatedByUnexplored || a.UnexploredBoundaryTileIndex>=0)return false;
            if (!a.Succeeded && (a.TotalSteps!=0 || a.TurnsRequired.HasValue))return false;
            if (a.RequestStatus!="Completed")
                return !a.Succeeded && a.EffectiveOptions==null && a.PathResultStatus==null && a.AStarResultStatus==null;
            if (!SameOptions(q.Options,a.EffectiveOptions) || !FormationButtonChecks.Identifier(a.PathResultStatus))return false;
            if (!a.Succeeded)return true;
            if (a.TotalSteps<=0 || !a.TurnsRequired.HasValue || a.Steps[a.TotalSteps-1]?.TurnIndex!=a.TurnsRequired)return false;
            for(int i=0;i<a.TotalSteps;i++)
                if (!PublicStep(a.Steps[i]) || a.Steps[i].StepIndex!=i || a.Steps[i].TileIndex!=a.StepTileIndices[i])return false;
            // The option echo describes the request. Check the actual approach used by the path.
            if (q.Options.ForcedPenultimateTile is int via &&
                (via<0 || q.ExpectedOriginTileIndex<0 || a.OriginTileIndex!=q.ExpectedOriginTileIndex ||
                 (a.TotalSteps==1 ? a.OriginTileIndex : a.Steps[a.TotalSteps-2].TileIndex)!=via))return false;
            return true;
        }
    }
}
