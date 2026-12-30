using System.Globalization;
using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator.Tools;

public sealed partial class SimulationOrderToolHandler
{
    // Use only the selected army's old, already visible destination. Do
    // not inspect the cancelled route or infer any new information about it.
    private static string ObservedCancellation(GameActionCommandDto cmd,GameActionResultDto ticket,
        EmpireCompleteHumanView before,EmpireCompleteHumanView after,ArmyCompleteState a,ArmyCompleteState b)
    {
        var m=before.Meta;var n=after.Meta;int width=m.WorldWidth;
        if(cmd.Parameters.Count!=1 || ticket.PostOrderResponseValue!=1 || HasEngineFailureFlags(ticket) ||
            !string.IsNullOrEmpty(ticket.FailureCode) || m.BridgeVersion!="0.6.20" || !m.IsAlive || !n.IsAlive ||
            m.WorldSeed.HasValue || n.WorldSeed.HasValue || string.IsNullOrWhiteSpace(m.GameId) ||
            string.IsNullOrWhiteSpace(m.LoadId) || m.SeatObservationSequence is not >0 || n.SeatObservationSequence is not >0 ||
            m.SeatObservationSequence>=n.SeatObservationSequence || m.CapturedAtUtc==default || m.CapturedAtUtc>=n.CapturedAtUtc ||
            width<=0 || width!=n.WorldWidth || m.WorldHeight<=0 || m.WorldHeight!=n.WorldHeight ||
            a.GoToDestinationTileIndex is not int goal || goal<0 || goal>=(long)width*m.WorldHeight || goal==a.TileIndex ||
            b.GoToDestinationTileIndex.HasValue || b.GoToDestinationTurn.HasValue || b.OwnCondition?.CanFurtherGoToAction!=false ||
            a.ArmyGuid!=b.ArmyGuid || a.TileIndex!=b.TileIndex || a.UnitsTotalCount!=b.UnitsTotalCount)return "";
        bool Bound(EmpireCompleteHumanView v,ArmyCompleteState army){
            bool Visible(int tile)=>v.Map?.ExploredHexTiles is {} cells && cells.All(h=>h!=null) &&
                cells.Count(h=>h.TileIndex==tile)==1 && FieldIdentity.Visible(v,tile)!=null;
            return army.OwnCondition is {OwnRosterVerified:true,IsLockedByBattle:false} &&
                army.TileIndex>=0 && army.TileIndex<(long)width*m.WorldHeight &&
                army.Column==army.TileIndex%width && army.Row==army.TileIndex/width &&
                army.UnitsTotalCount>0 && army.Units?.Count==army.UnitsTotalCount &&
                army.Units.All(u=>u!=null && u.UnitGuid>0 && !string.IsNullOrWhiteSpace(u.DefinitionName) &&
                    u.MovementRatioExact is >=0 and <=1 && u.MovementRatio==(float)u.MovementRatioExact.Value) &&
                army.Units.Select(u=>u.UnitGuid).Distinct().Count()==army.Units.Count &&
                Visible(army.TileIndex) && Visible(goal) && FieldIdentity.Visible(v,army.TileIndex)?.VisibleArmyGuid==army.ArmyGuid;
        }
        if(!Bound(before,a) || !Bound(after,b) ||
            a.Units.Any(u=>!b.Units.Any(v=>v.UnitGuid==u.UnitGuid && u.DefinitionName==v.DefinitionName &&
                u.MovementRatioExact==v.MovementRatioExact)))return "";
        return $"\nRoute cleared for armyId={a.ArmyGuid} F{m.SandboxFrame} -> F{n.SandboxFrame} | "+
            $"Previous destination ({goal%width},{goal/width}) | Position unchanged ({b.Column},{b.Row}) | "+
            $"Movement ratios unchanged for {b.Units.Count} unit(s).";
    }

    // Route registration is separate from the action performed on arrival.
    private static (OrderOutcomeKind Outcome,string Feedback)? ArmyWorkReceipt(GameActionCommandDto cmd,
        GameActionResultDto ticket,EmpireCompleteHumanView before,EmpireCompleteHumanView after)
    {
        string? order=cmd.ActionType switch
        {
            "cancel_army_movement"=>"OrderCancelArmyMovement",
            "cut_forest"=>"OrderCutForest", "goto_and_cut_forest"=>"OrderGoToAndCutForest",
            "use_settler_ability"=>"OrderUseSettlerAbility", "goto_and_use_settler_ability"=>"OrderGoToAndUseSettlerAbility",
            _=>null
        };
        if(order==null)return null;
        var pending=(OrderOutcomeKind.PendingOrUnverified,
            $"The effect of `{cmd.ActionType}` has not been confirmed for the selected army and tile. Refresh before another order.");
        var p=cmd.Parameters;
        if(!BoundNativeChange(cmd,ticket,order,before,after) ||
            !ulong.TryParse(p.GetValueOrDefault("armyGuid"),NumberStyles.None,CultureInfo.InvariantCulture,out ulong id) ||
            FieldIdentity.Army(before,id) is not {} old)return pending;
        var army=FieldIdentity.Army(after,id);
        if(cmd.ActionType=="cancel_army_movement")
        {
            if(army==null || old.OwnCondition?.HasGoToAction!=true || army.OwnCondition?.HasGoToAction!=false ||
                army.GoToDestinationTileIndex is >=0 || old.TileIndex!=army.TileIndex)return pending;
            return (OrderOutcomeKind.Applied,$"Cancelled movement for Army `{id}`."+ObservedCancellation(cmd,ticket,before,after,old,army));
        }
        bool route=cmd.ActionType is "goto_and_use_settler_ability" or "goto_and_cut_forest";
        if(!int.TryParse(p.GetValueOrDefault("tileIndex"),NumberStyles.None,CultureInfo.InvariantCulture,out int tile) ||
            tile<0 || tile>=(long)before.Meta.WorldWidth*before.Meta.WorldHeight || (!route && old.TileIndex!=tile))return pending;
        var transit=(OrderOutcomeKind.PendingOrUnverified,
            $"Army `{id}` has a route to tile `{tile}`. Arrival and the requested action remain unconfirmed.");
        bool moving=route && army!=null && army.GoToDestinationTileIndex==tile && army.OwnCondition?.HasGoToAction==true &&
            (old.GoToDestinationTileIndex!=tile || old.OwnCondition?.HasGoToAction!=true || old.TileIndex!=army.TileIndex);
        if(cmd.ActionType is "cut_forest" or "goto_and_cut_forest")
        {
            if(army==null)return pending;
            if(army.TileIndex!=tile)return moving?transit:pending;
            bool stop=false;
            if(!route && !bool.TryParse(p.GetValueOrDefault("stop"),out stop))return pending;
            if(stop)
            {
                if(old.State!="CuttingForest" || army.State!="Idle")return pending;
                return (OrderOutcomeKind.Applied,$"Army `{id}` stopped cutting forest at tile `{tile}`.");
            }
            if(old.State=="CuttingForest" || string.IsNullOrWhiteSpace(old.State) ||
                army.State!="CuttingForest")return pending;
            return (OrderOutcomeKind.Applied,$"Army `{id}` started cutting forest at tile `{tile}`. Completion is not yet observed."+
                ObservedForestWork(cmd,ticket,before,after,old,army,tile,route));
        }

        if(!ulong.TryParse(p.GetValueOrDefault("unitGuid"),NumberStyles.None,CultureInfo.InvariantCulture,out ulong uid) ||
            uid==0 || old.Units.Count(u=>u.UnitGuid==uid)!=1)return pending;
        if(after.Military.OwnArmies.Any(a=>a.Units.Any(u=>u.UnitGuid==uid)))return moving?transit:pending;
        var matching=after.Settlements.Where(s=>s.TileIndex==tile && s.SettlementGuid!=0 && s.Status=="City").Take(2).ToList();
        if(matching.Count!=1)return pending;
        var founded=matching[0];
        // The native ability also upgrades a camp in place, preserving its GUID.
        var prior=before.Settlements.Where(s=>s.SettlementGuid==founded.SettlementGuid).Take(2).ToArray();
        if(prior.Length>1 || (prior.Length==1 && (prior[0].Status!="Camp" ||
            founded.MainTerritoryIndex<0 || prior[0].MainTerritoryIndex!=founded.MainTerritoryIndex)) ||
            before.Settlements.Any(s=>s.TileIndex==tile && s.Status=="City"))return pending;
        return (OrderOutcomeKind.Applied,$"Settler `{uid}` founded **{MapIdentity.Name(founded.Name,$"Settlement_{founded.SettlementGuid}")}** at tile `{tile}`.");
    }
}
