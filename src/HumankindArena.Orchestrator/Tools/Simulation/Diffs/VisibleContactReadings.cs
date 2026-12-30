using System.Globalization;
using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator.Tools;

public sealed partial class SimulationOrderToolHandler
{
    // Only called after a specific non-lethal impact has passed MatchesActor.
    // A public tag is not a unit identity. This compares two authorized views
    // at the selected tile, never the result of subtracting a predicted hit.
    private static string VisibleContactReadings(EmpireCompleteHumanView before,EmpireCompleteHumanView after,
        BattleCellRequest q,BattleCompleteState prior,BattleCompleteState current)
    {
        if(q.To<0 || q.Target?.StartsWith("visible:",StringComparison.Ordinal)!=true ||
            q.Phase!="ContenderRound" || !PlayerViewBoundary.SameFrameScope(before,after) ||
            before.Meta.BridgeVersion!=after.Meta.BridgeVersion || after.Meta.SandboxFrame<=before.Meta.SandboxFrame ||
            !ActionAvailabilityEvaluator.SupportsBridgeVersion(before,0,6,20) || before.Meta.WorldWidth<=0 ||
            before.Meta.WorldWidth!=after.Meta.WorldWidth || before.Meta.WorldHeight!=after.Meta.WorldHeight ||
            q.To>=(long)before.Meta.WorldWidth*before.Meta.WorldHeight)return "";
        string? Reading(EmpireCompleteHumanView v,BattleCompleteState b)
        {
            if(v.Meta.EmpireIndex!=q.Viewer || v.Meta.GameId!=q.GameId || v.Meta.LoadId!=q.LoadId ||
                v.Meta.Turn!=q.Turn || v.Meta.WorldSeed.HasValue || v.UnavailableSections?.Count!=0 ||
                v.Military?.ActiveBattles?.Count(z=>z?.BattleGuid==q.BattleGuid)!=1 ||
                b.BattleGuid!=q.BattleGuid || b.CurrentRound!=q.Round || b.IsFinished || b.BattleState!=q.Phase ||
                b.ViewerTurn?.CurrentTurn!=q.BattleTurn || !BattleCellVisibility.Current(b,q.Viewer) ||
                b.ViewerTurn.PlayerControlEnabled!=true || b.ViewerTurn.ForceAIControl!=false ||
                b.BattleUnits==null || b.Report?.Units==null || v.Map?.ExploredHexTiles==null ||
                b.ViewerTurn.VisibleArenaTiles==null || b.ViewerTurn.BattleSightOnly?.Count(x=>x==q.To)>1 ||
                b.ViewerTurn.VisibleArenaTiles.Count(x=>x==q.To)>1 || b.Report.Units.Any(u=>u==null) ||
                b.BattleUnits.Any(u=>u==null) || v.Map.ExploredHexTiles.Any(h=>h==null) ||
                v.Map.ExploredHexTiles.Count(h=>h.TileIndex==q.To)>1 ||
                b.BattleUnits.Where(u=>u.TileIndex==q.To && u.IsVisibleToViewer && !u.IsDead).Take(2).ToArray() is not [var active] ||
                active.Column!=q.To%v.Meta.WorldWidth || active.Row!=q.To/v.Meta.WorldWidth ||
                !TacticalGuard.VisibleAttackTarget(v,q))return null;
            var cell=TacticalGuard.UnitAt(b,q.To);
            if(cell is not {BattleUnitGuid:0,UnitGuid:0,ArmyGuid:0,ViewerTurn:null,HealthRatio:>0 and <=1} ||
                cell.EmpireIndex!=active.EmpireIndex || string.IsNullOrWhiteSpace(cell.DefinitionName) ||
                TacticalGuard.ContactTag(cell.EmpireIndex,cell.DefinitionName)!=q.Target)return null;
            // Match the shortest invariant Single spelling used by the player view.
            // Decimal parsing can silently round or underflow a tiny positive ratio.
            float ratio=cell.HealthRatio.Value;
            if(CityReadings.Value(null,ratio) is not decimal exact || exact is <=0m or >1m ||
                !float.TryParse(exact.ToString("G29",CultureInfo.InvariantCulture),NumberStyles.Float,
                    CultureInfo.InvariantCulture,out float readBack) || readBack!=ratio)return null;
            return (exact*100m).ToString("G29",CultureInfo.InvariantCulture)+"%";
        }
        if(Reading(before,prior) is not string first || Reading(after,current) is not string last)return "";
        int width=before.Meta.WorldWidth;
        return $"Visible HP at ({q.To%width},{q.To/width}) was {first} at F{before.Meta.SandboxFrame} "+
            $"and {last} at F{after.Meta.SandboxFrame}. The tile may hold a different unit. ";
    }
}
