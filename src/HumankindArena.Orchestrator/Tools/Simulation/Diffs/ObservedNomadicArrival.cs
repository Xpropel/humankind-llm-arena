using System.Globalization;
using System.Text.Json;
using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator.Tools;

public sealed partial class SimulationOrderToolHandler
{
    // The requested action is the movement of specific selected units. A newly
    // observed pickup can coexist with new members. Never ascribe their origin,
    // count or value to the pickup. Never accept a superset on its own.
    private static string? ObservedNomadicArrival(EmpireCompleteHumanView before,EmpireCompleteHumanView after,
        ulong source,ulong[] selected,int tile)
    {
        int seat=before.Meta.EmpireIndex;
        if(selected.Length==0 || selected.Distinct().Count()!=selected.Length ||
            !IdentifiedObservation(before) || !PlayerViewBoundary.SameFrameScope(before,after) ||
            before.Meta.SandboxFrame>=after.Meta.SandboxFrame || before.Meta.WorldWidth!=after.Meta.WorldWidth ||
            before.Meta.WorldHeight!=after.Meta.WorldHeight || before.Meta.WorldWrap!=after.Meta.WorldWrap ||
            before.EraAndCulture.CurrentEraIndex!=0 || after.EraAndCulture.CurrentEraIndex!=0 ||
            !ViewerUnitFacts.TryLocate(after,selected[0],out var receiver,out _))return null;
        var origin=FieldOperationRules.Army(before,source);
        var rest=FieldOperationRules.Army(after,source);
        if(origin==null || rest==null || receiver.ArmyGuid==source || receiver.ArmyGuid==0 ||
            !origin.IsNomadic || !rest.IsNomadic || !receiver.IsNomadic ||
            receiver.OwnerEmpireIndex!=seat || receiver.TileIndex!=tile || origin.TileIndex==tile ||
            receiver.IsLocked!=false || receiver.IsRetreating!=false || receiver.State!="Idle" ||
            receiver.GoToDestinationTileIndex.HasValue || rest.TileIndex!=origin.TileIndex ||
            receiver.Units.Count<=selected.Length || origin.UnitsTotalCount<=selected.Length ||
            rest.UnitsTotalCount!=origin.UnitsTotalCount-selected.Length ||
            !MovementCellsMatch(before.Meta,after.Meta,origin,rest,tile) ||
            !MovementCellsMatch(after.Meta,after.Meta,receiver,receiver,tile) ||
            before.Military.OwnArmies.Any(x=>x==null || x.ArmyGuid==receiver.ArmyGuid || x.TileIndex==tile))return null;
        bool Clear(EmpireCompleteHumanView v,ArmyCompleteState a)
        {
            if(a.OwnerEmpireIndex!=seat || a.OwnCondition?.OwnRosterVerified!=true ||
                a.Units==null || a.Units.Count!=a.UnitsTotalCount || a.Units.Count==0 ||
                a.Units.Any(u=>u?.UnitGuid is not ulong id || id==0 ||
                    !ViewerUnitFacts.TryLocate(v,id,out var owner,out _) || owner!=a))return false;
            var cell=FieldOperationRules.Visible(v,a.TileIndex);
            return cell!=null && cell.VisibleArmyGuid==a.ArmyGuid && cell.Column==a.Column && cell.Row==a.Row &&
                cell.TerritoryIndex==a.TerritoryIndex && a.TerritoryIndex>=0;
        }
        if(!Clear(before,origin) || !Clear(after,rest) || !Clear(after,receiver))return null;
        if(new[]{before,after}.Any(v=>v.Military.OwnSquadrons==null ||
            v.Military.OwnSquadrons.Any(s=>s==null || s.SquadronGuid==receiver.ArmyGuid || s.SquadronGuid==source ||
                s.Units==null || s.Units.Any(u=>u==null || u.UnitGuid is not ulong id ||
                    origin.Units.Concat(receiver.Units).Any(member=>member.UnitGuid==id)))))return null;
        var wanted=selected.ToHashSet();
        var observed=receiver.Units.Select(u=>u.UnitGuid!.Value).ToHashSet();
        if(!observed.IsSupersetOf(wanted) || !VerifiedNomadicGrowthExtras(before,receiver,observed,wanted))return null;
        string? definition=null;
        foreach(var u in origin.Units)
        {
            ulong id=u.UnitGuid!.Value;
            if(!ViewerUnitFacts.TryLocate(after,id,out var army,out var current) ||
                army!=(wanted.Contains(id)?receiver:rest) || string.IsNullOrWhiteSpace(u.DefinitionName) ||
                current.DefinitionName!=u.DefinitionName)return null;
            if(wanted.Contains(id))definition??=u.DefinitionName;
        }
        if(definition==null || receiver.Units.Any(u=>u.DefinitionName!=definition))return null;
        var prior=FieldOperationRules.Visible(before,tile);
        var now=FieldOperationRules.Visible(after,tile);
        if(prior==null || now==null || prior.VisibleArmyGuid!=0 || prior.Column!=receiver.Column || prior.Row!=receiver.Row ||
            prior.TerritoryIndex!=receiver.TerritoryIndex || prior.CollectibleIndex<0 || now.CollectibleIndex!=-1 ||
            before.Map.VisibleCollectibles==null || after.Map.VisibleCollectibles==null)return null;
        var sites=before.Map.VisibleCollectibles.Where(x=>x!=null &&
            (x.TileIndex==tile || x.CollectibleIndex==prior.CollectibleIndex)).ToArray();
        if(sites.Length!=1 || after.Map.VisibleCollectibles.Any(x=>x==null ||
            x.TileIndex==tile || x.CollectibleIndex==prior.CollectibleIndex))return null;
        var item=sites[0];
        if(item.TileIndex!=tile || item.Column!=prior.Column || item.Row!=prior.Row ||
            item.CollectibleIndex!=prior.CollectibleIndex || item.TerritoryIndex!=prior.TerritoryIndex ||
            item.DetectedThroughFog || item.IsCollected || !item.IsVisible || item.IsAvailableToCollect!=true ||
            item.DefinitionName!=item.CollectibleType ||
            item.DefinitionName?.StartsWith("Curiosity_Era0_Nomadic_Food",StringComparison.Ordinal)!=true ||
            !FreshCollection(before,after,item,receiver.ArmyGuid))return null;
        return $"OrderSplitAndGoTo confirmed. Selected unit(s) {string.Join(",",selected)} arrived in new army "+
            $"{receiver.ArmyGuid} at ({receiver.Column},{receiver.Row}), tile {tile}. Army {source} retains {rest.Units.Count} unit(s). "+
            $"The destination now shows {receiver.Units.Count-selected.Length} additional unit(s). A new pickup notice matches this army and tile.";
    }

    private static bool FreshCollection(EmpireCompleteHumanView before,EmpireCompleteHumanView after,CuriosityDto item,ulong receiver)
    {
        var old=before.EventsAndNotifications?.RecentNotifications;
        var visible=after.EventsAndNotifications?.RecentNotifications;
        if(old==null || visible==null || old.Any(x=>x==null) || visible.Any(x=>x==null))return false;
        var rows=visible.Where(x=>x.DataType=="CuriosityCollectedNotificationData" && x.NotificationId>0 &&
            x.IsNewThisTurn && x.ViewerEmpireIndex==after.Meta.EmpireIndex && x.FirstSeenTurn==after.Meta.Turn &&
            x.ObservedAtTurn==after.Meta.Turn && (!x.Turn.HasValue || x.Turn==after.Meta.Turn) &&
            old.All(prev=>prev.NotificationId!=x.NotificationId) && x.Fields!=null && x.Payload!=null).ToArray();
        // The published payload is partial. Use only the three observed keys to
        // corroborate visible collection, never to infer unspecified rewards.
        if(rows.Length!=1 || visible.Count(x=>x.NotificationId==rows[0].NotificationId)!=1)return false;
        var row=rows[0];
        bool Pair(string key,string value)
        {
            if(!row.Fields.TryGetValue(key,out var display) || display!=value ||
                !row.Payload.TryGetValue(key,out var raw) || raw==null)return false;
            var json=raw is JsonElement element?element:JsonSerializer.SerializeToElement(raw);
            return key=="CuriosityDefinitionName" ? json.ValueKind==JsonValueKind.String && json.GetString()==value :
                json.ValueKind==JsonValueKind.Number && json.TryGetUInt64(out var n) &&
                n.ToString(CultureInfo.InvariantCulture)==value;
        }
        return Pair("ArmyGUID",receiver.ToString(CultureInfo.InvariantCulture)) &&
            Pair("TileIndex",item.TileIndex.ToString(CultureInfo.InvariantCulture)) && Pair("CuriosityDefinitionName",item.DefinitionName);
    }
}
