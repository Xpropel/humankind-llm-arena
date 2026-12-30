#nullable disable
using System;
using System.Collections.Generic;
using System.Linq;
using HumankindArena.Contracts;

namespace HumankindArena.PlayerScope
{
    // Identity, presence and disclosure checks. No movement model or action substitution.
    public static class ArmyCursorScope
    {
        private static bool HasCell(EmpireCompleteHumanView view,int tile) =>
            FieldIdentity.Visible(view,tile)!=null && view.Map.ExploredHexTiles.Count(h=>h?.TileIndex==tile)==1;

        public static bool ValidPenultimate(EmpireCompleteHumanView view,int targetTile,int? penultimate)
        {
            if(!penultimate.HasValue || penultimate.Value==-1)return true;
            int pen=penultimate.Value;
            if(pen<0 || pen==targetTile || view?.Meta==null || view.Map?.ExploredHexTiles==null)return false;
            int w=view.Meta.WorldWidth, h=view.Meta.WorldHeight;
            if(w<=0 || h<=0 || (long)pen>=(long)w*h)return false;
            return HasCell(view,pen) && EmpirePreviewChecks.HexTileDistance(pen,targetTile,w,view.Meta.WorldWrap)==1;
        }

        public static bool Bound(this ArmyCursorSelection q,EmpireCompleteHumanView view)
        {
            var a=q?.Source;
            if(a==null || view?.Meta==null || !view.Meta.IsAlive || view.UnavailableSections?.Count!=0 ||
                a.Air || !a.Matches(view) || FieldIdentity.Army(view,a.Formation)?.UnitsTotalCount!=a.Units.Length ||
                view.Map?.ExploredHexTiles==null || view.Map.ExploredHexTiles.Any(h=>h==null) ||
                !HasCell(view,a.Tile) || !q.Target.HasValue || !HasCell(view,q.Target.Value) || q.Target==a.Tile ||
                !ValidPenultimate(view,q.Target.Value,q.Penultimate) ||
                (q.Ranged.HasValue && q.Ranged.Value) ||
                !FormationButtonChecks.Identifier(q.Cursor) || q.SelectedUnits==null || q.SelectedUnits.Length==0 ||
                q.SelectedUnits.Distinct().Count()!=q.SelectedUnits.Length ||
                q.SelectedUnits.Any(id=>id==0 || !a.Units.Contains(id)))return false;
            var b=q.Receiver;
            return b==null || !b.Air && b.Formation!=a.Formation && b.Tile==q.Target &&
                b.FromFrame==a.FromFrame && b.Matches(view) &&
                FieldIdentity.Army(view,b.Formation)?.UnitsTotalCount==b.Units.Length && !b.Units.Intersect(a.Units).Any();
        }

        private static bool Same(FormationSelection x,FormationSelection y) =>
            x==null ? y==null : x.SameRoster(y) && x.FromFrame==y.FromFrame;

        public static bool Corresponds(this ArmyCursorSelection q,ArmyCursorSelection other) =>
            q?.Source!=null && other?.Source!=null && Same(q.Source,other.Source) && Same(q.Receiver,other.Receiver) &&
            q.Target==other.Target && q.Penultimate==other.Penultimate && q.Ranged==other.Ranged &&
            q.Cursor==other.Cursor && q.SelectedUnits!=null && other.SelectedUnits!=null &&
            q.SelectedUnits.SequenceEqual(other.SelectedUnits);

        private static bool Tokens(string names) => names!=null &&
            names.Split('|').All(n=>FormationButtonChecks.Identifier(n) &&
            n!="InvisibleArmy" && n!="HiddenArmy" && n!="TargetIsADecoy" && n!="CannotBombardAnAmbush" &&
            n!="IsDecoy" && n!="IsAmbush" && n!="CannotJoinAmbushBattle" && n!="InvisibleForBattle" &&
            n!="InvisibleForWorld");

        private static bool Masks(List<EngineFlags> parts,params string[] expected) =>
            parts!=null && parts.Count==expected.Length && FormationButtonChecks.SafeFlags(parts) &&
            parts.Select(p=>p.EnumType).SequenceEqual(expected) &&
            parts.All(p=>p.Names.Distinct().Count()==p.Names.Length);

        public static bool InScope(this ArmyCursorAnswer answer,ArmyCursorSelection q,EmpireCompleteHumanView view)
        {
            if(answer==null || !q.Bound(view) || !q.Corresponds(answer.Selection) ||
                !answer.Frame.HasValue || answer.Frame<q.Source.FromFrame || answer.RequestStatus!="Completed" ||
                !Tokens(answer.ForcedAction) || !Tokens(answer.ActionAtPosition) ||
                !FormationButtonChecks.Identifier(answer.PathResult) ||
                !Masks(answer.PathFailures,"PathArmyActionFailureFlags") ||
                !Masks(answer.Conditions,"PathArmyActionConditionFlags") ||
                !Masks(answer.ArmyFailures,"ArmyActionFailureFlags_Part1","ArmyActionFailureFlags_Part2") ||
                answer.Steps==null)return false;
            foreach(var step in answer.Steps)
                if(step==null || !step.Tile.HasValue || !HasCell(view,step.Tile.Value) ||
                    step.TurnIndex==null || !Tokens(step.Transition) ||
                    step.TransitionCost.HasValue!=step.TransitionCostRaw.HasValue)return false;
            return answer.PathResult!="Success" || answer.Steps.Count>0 &&
                answer.Steps[answer.Steps.Count-1].Tile==q.Target;
        }
    }
}
