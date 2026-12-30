using HumankindArena.CliHost;
using HumankindArena.Contracts;
using System.Globalization;

namespace HumankindArena.Orchestrator.Tools;

public sealed partial class EditableQueueToolHandler
{
    // Bind the selected row to its old and new positions. A removal can leave
    // an empty queue, in which case a final timeline alone loses the identity.
    internal static string? ObservedCityEdit(EmpireCompleteHumanView before,EmpireCompleteHumanView after,
        GameActionCommandDto edit)
    {
        if(edit.ActionType is not ("reorder_construction" or "remove_construction") || edit.Parameters is not {} p ||
            before?.Meta==null || after?.Meta==null || !ActionAvailabilityEvaluator.SupportsBridgeVersion(before,0,6,20) ||
            before.Meta.BridgeVersion!=after.Meta.BridgeVersion || before.Meta.Turn<=0 ||
            before.Meta.SandboxFrame<0 || before.Meta.CapturedAtUtc==default || before.Meta.CapturedAtUtc>=after.Meta.CapturedAtUtc ||
            before.Meta.SeatObservationSequence is not >0 || after.Meta.SeatObservationSequence is not >0 ||
            before.Meta.SeatObservationSequence>=after.Meta.SeatObservationSequence ||
            !ulong.TryParse(p.GetValueOrDefault("settlementGuid"),NumberStyles.None,CultureInfo.InvariantCulture,out var id) ||
            !ConstructionLocations(before,after,id) || !MatchesQueueEdit(before,after,[edit],false))return null;
        var old=before.Settlements.Single(c=>c.SettlementGuid==id);
        var current=after.Settlements.Single(c=>c.SettlementGuid==id);
        if(old.Status!="City" || current.Status!=old.Status ||
            old.ObservedConstructionQueueLength!=old.ConstructionQueue.Count ||
            current.ObservedConstructionQueueLength!=current.ConstructionQueue.Count)return null;
        bool removed=edit.ActionType=="remove_construction";
        if(!int.TryParse(p.GetValueOrDefault(removed?"constructionIndex":"fromIndex"),NumberStyles.None,
            CultureInfo.InvariantCulture,out var from))return null;
        var prior=old.ConstructionQueue.SingleOrDefault(r=>r.QueueIndex==from);
        if(prior==null || prior.DefinitionName.Length>160 ||
            !prior.DefinitionName.All(c=>char.IsAsciiLetterOrDigit(c)||c=='_'))return null;
        var survivor=current.ConstructionQueue.SingleOrDefault(r=>r.ConstructionId==prior.ConstructionId);
        string detail;
        if(removed && survivor==null)detail=$"removed from [{from}]";
        else if(!removed && survivor!=null && survivor.DefinitionName==prior.DefinitionName &&
            survivor.TargetTileIndex==prior.TargetTileIndex && survivor.QueueIndex!=from &&
            survivor.QueueIndex.ToString(CultureInfo.InvariantCulture)==p.GetValueOrDefault("toIndex"))
            detail=$"moved [{from}] -> [{survivor.QueueIndex}]";
        else return null;
        string target=prior.TargetTileIndex<0?"":$" @ ({prior.TargetColumn},{prior.TargetRow})";
        return $"City queue edit | city {id} | {prior.DefinitionName}{target} | row {prior.ConstructionId} | {detail} | F{before.Meta.SandboxFrame} -> F{after.Meta.SandboxFrame}";
    }
}
