using System.Globalization;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator.Tools;

public sealed partial class SimulationOrderToolHandler
{
    // A setting can change without canceling a pre-existing destination. This observation
    // never implies that a path is traversable or that a follow-up order should be sent.
    private static string ExistingExploreRoute(int seat,GameActionCommandDto cmd,GameActionResultDto ticket,
        EmpireCompleteHumanView before,EmpireCompleteHumanView after,string feedback)
    {
        if(!feedback.EndsWith(" This confirms the setting only. Check movement separately.",StringComparison.Ordinal) ||
            before.Meta.BridgeVersion!="0.6.20" || after.Meta.BridgeVersion!=before.Meta.BridgeVersion ||
            seat<0 || seat!=before.Meta.EmpireIndex || seat!=after.Meta.EmpireIndex ||
            before.Meta.EmpireGuid==0 || before.Meta.EmpireGuid!=after.Meta.EmpireGuid ||
            before.Meta.CapturedAtUtc.Offset!=TimeSpan.Zero || after.Meta.CapturedAtUtc.Offset!=TimeSpan.Zero ||
            !before.Meta.IsAlive || !after.Meta.IsAlive || before.Meta.WorldSeed.HasValue || after.Meta.WorldSeed.HasValue ||
            before.Meta.WorldWrap!=after.Meta.WorldWrap || before.Meta.NumberOfMajorEmpires!=after.Meta.NumberOfMajorEmpires ||
            seat>=before.Meta.NumberOfMajorEmpires || CheckExploreReceipt(cmd,ticket,before,after)!=null ||
            cmd.Parameters.GetValueOrDefault("enabled")!="true" ||
            !ulong.TryParse(cmd.Parameters.GetValueOrDefault("armyGuid"),NumberStyles.None,CultureInfo.InvariantCulture,out ulong id) ||
            FieldIdentity.Army(before,id) is not {IsAutoExplore:false,GoToDestinationTileIndex:int goal,
                GoToDestinationTurn:>=0 and <int.MaxValue} a ||
            FieldIdentity.Army(after,id) is not {IsAutoExplore:true} b ||
            b.GoToDestinationTileIndex!=goal || a.GoToDestinationTurn!=b.GoToDestinationTurn ||
            a.TileIndex!=b.TileIndex || a.TileIndex==goal || a.TerritoryIndex!=b.TerritoryIndex)return "";

        int width=before.Meta.WorldWidth;
        if(goal<0 || goal>=(long)width*before.Meta.WorldHeight ||
            Read(before,a) is not {} first || Read(after,b) is not {} last || !first.SetEquals(last))return "";
        return FormattableString.Invariant($" Existing destination ({goal%width},{goal/width}) remains active in both readings. Check the route before ordering another move.");

        HashSet<ulong>? Read(EmpireCompleteHumanView page,ArmyCompleteState actor)
        {
            if(actor.OwnCondition is not {HasGoToAction:true,CanFurtherGoToAction:true} ||
                !RouteDisclosure.CurrentCell(page,goal) || !RouteDisclosure.CurrentCell(page,actor.TileIndex) ||
                FieldIdentity.Visible(page,goal) is not {} cell || cell.Column!=goal%width || cell.Row!=goal/width ||
                page.Map.ExploredHexTiles.Count(h=>h.Column==cell.Column && h.Row==cell.Row)!=1 ||
                page.Map.ExploredHexTiles.Count(h=>h.Column==actor.Column && h.Row==actor.Row)!=1 ||
                FreeRouteRoster(page,actor) is not {} members || !ClearTransitCell(page,actor,false))return null;
            return members;
        }
    }
}
