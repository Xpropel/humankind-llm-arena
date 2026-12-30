using System.Globalization;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator.Tools;

public sealed partial class SimulationOrderToolHandler
{
    // Receipt-only fallback. The call site has already verified the move, ticket, actor and target.
    // MarchWindow deliberately does not record an automatic starting position as a sampled path.
    private static string ManualTransitPair(string feedback,GameActionCommandDto cmd,GameActionResultDto ticket,
        EmpireCompleteHumanView before,EmpireCompleteHumanView after,ulong id,int target,out bool warn)
    {
        warn=false;
        if(cmd.ActionType!="move_army" || before.Meta.BridgeVersion!="0.6.20" ||
            FieldIdentity.Army(before,id) is not {IsAutoExplore:true,GoToDestinationTileIndex:null,
                GoToDestinationTurn:null,OwnCondition.HasGoToAction:false} first ||
            FieldIdentity.Army(after,id) is not {IsAutoExplore:false,GoToDestinationTurn:>=0 and <int.MaxValue,
                OwnCondition.HasGoToAction:true} last ||
            first.TileIndex==last.TileIndex || last.TileIndex==target || last.GoToDestinationTileIndex!=target ||
            ticket.OutcomeKind is not (OrderOutcomeKind.PendingOrUnverified or OrderOutcomeKind.Applied) ||
            ticket.PathResultStatus!="Success" || ticket.ValidationReadings?.Any(x=>x==null || x.Accepted==false)==true ||
            cmd.Parameters.Count!=3 ||
            cmd.Parameters.Keys.Any(k=>k is not ("armyGuid" or "tileIndex" or "maxTurns")) ||
            !int.TryParse(cmd.Parameters.GetValueOrDefault("maxTurns"),NumberStyles.None,CultureInfo.InvariantCulture,out int turns) ||
            turns<=0 || turns.ToString(CultureInfo.InvariantCulture)!=cmd.Parameters["maxTurns"] ||
            before.Meta.CapturedAtUtc.Offset!=TimeSpan.Zero || after.Meta.CapturedAtUtc.Offset!=TimeSpan.Zero ||
            before.Meta.EmpireIndex>=before.Meta.NumberOfMajorEmpires ||
            before.Meta.NumberOfMajorEmpires!=after.Meta.NumberOfMajorEmpires ||
            string.IsNullOrEmpty(feedback) || feedback.IndexOfAny(['\r','\n'])>=0)return "";

        string line=FoundingMovement.ManualTransitLine(before,after,id,target);
        if(line.Length==0 || !Clear(before,first) || !Clear(after,last))return "";
        // Only append to the complete plain receipt. Concurrent economic changes, sea
        // warnings and compound action notes must keep their original text untouched.
        int w=before.Meta.WorldWidth;
        if(feedback.Contains(" | Observed changes during movement [",StringComparison.Ordinal) ||
            last.IsOnWater && last.CanLostAtSea || before.Map.ExploredTileCount<0 ||
            after.Map.ExploredTileCount<before.Map.ExploredTileCount || after.EraAndCulture==null ||
            after.Map.VisibleCollectibles==null || after.EraAndCulture.CurrentEraIndex<0 ||
            first.NativeBattleIndex!=null || last.NativeBattleIndex!=null ||
            first.ViewerBattleSlot!=null || last.ViewerBattleSlot!=null ||
            ticket.SubmittedTargetTile!=null || ticket.SubmittedTargetKind!=null ||
            ticket.SubmittedVisibleSettlement!=null || ticket.EngagementReceipt!=null ||
            EnginePanelInspector.RemainingMovement(first) is not float prior ||
            EnginePanelInspector.RemainingMovement(last) is not float remaining)return "";

        string transition=MarchExploreTransition(cmd,ticket,before,after);
        if(transition.Length==0)return "";
        string points=EnginePanelInspector.FormatArmyMpDisplay(remaining,last.MovementSpeed);
        if(first.MovementSpeed==last.MovementSpeed && prior>remaining)
            points+=FormattableString.Invariant($" [Observed MP {prior*last.MovementSpeed:0.###} -> {remaining*last.MovementSpeed:0.###}. ")+
                "Base terrain costs alone may differ from the actual path. Check map_route before movement.]";
        if(first.IsOnWater!=last.IsOnWater && remaining<=0.0001f)
            points+=last.IsOnWater?", Embarked Land->Water (non-Harbor embark consumes remaining turn MP)":
                ", Disembarked Water->Land (non-Harbor disembark consumes remaining turn MP)";
        int revealed=after.Map.ExploredTileCount-before.Map.ExploredTileCount;
        int pins=LiveMapDatabase.GetActionableVisibleCuriosities(after).Count;
        string goal=FormattableString.Invariant($"({target%w},{target/w})");
        string expected=FormattableString.Invariant($"Army `{id}` now at `({last.Column},{last.Row})` in Terr#{last.TerritoryIndex} (MP={points}, ")+
            FormattableString.Invariant($"MultiTurnGoTo=`{goal}`, NewlyRevealedHexes=`+{revealed}`, LiveCuriosityPins=`{pins}`) ")+
            $"Destination {goal} remains active. Arrival is unconfirmed. Read your army again before issuing another order."+transition;
        if(feedback!=expected)return "";

        if(FieldIdentity.Visible(after,last.TileIndex)?.VisibleArmyGuid==0)
        {
            if(!QualifyTransitPosition(before,after,id,target,feedback))return "";
            warn=true;
        }
        else if(!ClearTransitCell(before,first,false) || !ClearTransitCell(after,last,false))return "";
        return line;

        bool Clear(EmpireCompleteHumanView v,ArmyCompleteState own)
        {
            return own.OwnCondition?.CanFurtherGoToAction==false &&
                FreeRouteRoster(v,own)!=null && RouteDisclosure.CurrentCell(v,target) &&
                v.Map.ExploredHexTiles.Count(h=>h.Column==own.Column && h.Row==own.Row)==1 &&
                !v.Map.ExploredHexTiles.Any(h=>h.VisibleArmyGuid==id && h.TileIndex!=own.TileIndex);
        }
    }
}
