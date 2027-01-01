using System.Globalization;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator.Tools;

public sealed partial class SimulationOrderToolHandler
{
    // Only describe the two player readings. Even matching positions with full MP
    // cannot prove cancellation, interception or what happened between samples.
    private static string? StationaryMoveDetail(GameActionCommandDto cmd,GameActionResultDto ticket,
        EmpireCompleteHumanView before,EmpireCompleteHumanView after,
        ArmyCompleteState first,ArmyCompleteState last,int target)
    {
        var a=before.Meta;var b=after.Meta;
        var invariant=CultureInfo.InvariantCulture;
        if(first.TileIndex!=last.TileIndex || first.TileIndex==target ||
            first.GoToDestinationTileIndex!=null || last.GoToDestinationTileIndex!=null ||
            cmd is not {ActionType:"move_army",Parameters:{Count:3} p} ||
            p.Keys.Any(k=>k is not ("armyGuid" or "tileIndex" or "maxTurns")) ||
            p["armyGuid"]!=first.ArmyGuid.ToString(invariant) || p["tileIndex"]!=target.ToString(invariant) ||
            !int.TryParse(p["maxTurns"],NumberStyles.None,invariant,out int turns) ||
            turns<1 || turns.ToString(invariant)!=p["maxTurns"] ||
            // Order acceptance and the two visible positions do not require a disclosed route.
            ticket is not {OutcomeKind:OrderOutcomeKind.PendingOrUnverified,PathResultStatus:null or "Success",
                ValidationStatus:null,ValidationReadings:null,ValidationFrame:null,FailureCode:null,
                SubmittedTargetTile:null,SubmittedTargetKind:null,SubmittedVisibleSettlement:null,EngagementReceipt:null} ||
            !BoundNativeChange(cmd,ticket,"OrderGoTo",before,after) || !ConsistentNativeResult(ticket) ||
            a.BridgeVersion!="0.6.20" || !IdentifiedObservation(before) || a.Turn<1 ||
            !a.IsAlive || !b.IsAlive || a.WorldSeed!=null || b.WorldSeed!=null ||
            a.EmpireGuid==0 || a.EmpireGuid!=b.EmpireGuid || a.EmpireIndex>=a.NumberOfMajorEmpires ||
            a.NumberOfMajorEmpires!=b.NumberOfMajorEmpires || a.SeatObservationSequence is not >0 ||
            !(b.SeatObservationSequence>a.SeatObservationSequence) || a.CapturedAtUtc==default ||
            a.ObservationSequence is <=0 || a.ObservationSequence.HasValue!=b.ObservationSequence.HasValue ||
            b.ObservationSequence<=a.ObservationSequence ||
            a.CapturedAtUtc.Offset!=TimeSpan.Zero || b.CapturedAtUtc.Offset!=TimeSpan.Zero ||
            b.CapturedAtUtc<=a.CapturedAtUtc || !MovementCellsMatch(a,b,first,last,target) ||
            first.TerritoryIndex<0 || first.TerritoryIndex!=last.TerritoryIndex ||
            first.MovementSpeed is not float speed || !float.IsFinite(speed) || speed<=0 || speed!=last.MovementSpeed ||
            Read(before,first) is not {} members || Read(after,last) is not {} current || !members.SetEquals(current))
            return null;

        // The next opening limits the entire reminder, including its army scope, to 180
        // characters. Keep the PendingMoveBrief prefix stable. The full receipt can span lines.
        const string verdict=PendingMoveVerdict+" ";
        string id=first.ArmyGuid.ToString(invariant);
        string goal=FormattableString.Invariant($"({target%a.WorldWidth},{target/a.WorldWidth})");
        int remaining=180-$"[{OrderAudit.Pending} @ move_army({id})] WARNING [{OrderAudit.Pending}] ".Length-verdict.Length;
        string label=$"Army {id} target {goal}.";
        string detail="";
        if(label.Length>remaining)
        {
            label=$"Army target {goal}.";
            detail=$"Army {id}. ";
            if(label.Length>remaining)
            {
                label=$"Army goal #{target.ToString(invariant)}.";
                detail=$"Army {id} target {goal}. ";
            }
        }
        // Coordinates identify the request only. Never inspect the target cell.
        string units=members.Count==1?"1 unit":members.Count.ToString(invariant)+" units";
        return verdict+label+"\n"+detail+
            FormattableString.Invariant($"Input maxTurns={turns}. F{a.SandboxFrame} and F{b.SandboxFrame} both showed ({first.Column},{first.Row}) [tile {first.TileIndex}], idle on land. ")+
            FormattableString.Invariant($"Same roster ({units}), full MP {speed:R}/{speed:R}, none embarked. ")+
            "GoTo off, no listed destination, continue unavailable, no battle lock. Cause unknown. "+
            FormattableString.Invariant($"Recheck view_panel(tab=\"military\",targetId=\"{first.ArmyGuid}\").");

        static HashSet<ulong>? Read(EmpireCompleteHumanView view,ArmyCompleteState army)
        {
            if(army is not {Domain:"Land",IsOnWater:false,IsAutoExplore:false,GoToDestinationTurn:null,
                    NativeBattleIndex:null,ViewerBattleSlot:null,OwnCondition:{HasGoToAction:false,CanFurtherGoToAction:false}} ||
                !string.IsNullOrEmpty(army.OwnCondition.BattleRole) ||
                FieldIdentity.Army(view,army.ArmyGuid)!=army ||
                FreeRouteRoster(view,army) is not {} ids ||
                army.Units.Any(u=>u is not {MovementRatioExact:1m,MovementRatio:1f,IsEmbarked:false}) ||
                !RouteDisclosure.CurrentCell(view,army.TileIndex) ||
                FieldIdentity.Visible(view,army.TileIndex) is not {IsWater:false} cell ||
                cell.TerritoryIndex!=army.TerritoryIndex || !ClearTransitCell(view,army,false))return null;
            return ids;
        }
    }
}
