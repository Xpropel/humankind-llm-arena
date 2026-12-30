using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator.Tools;

// DiplomaticRelationHelper.ProposeTreaty maps both crisis actions to
// TreatyType.EndCrisis. Pending and terminal records come from the same
// viewer-side CurrentTreatyInfo, with the signer reversed only on a counter.
internal static class OutgoingTreaty
{
    internal static string? Kind(string action)=>action switch
    {
        "ProposeAllianceTreaty"=>"Alliance",
        "ProposeEndWarTreaty"=>"EndWar",
        "ProposeEndCrisisTreaty" or "ProposeEndRebellionTreaty"=>"EndCrisis",
        _=>null
    };

    internal static string? Status(TurnMetaAndVictoryState viewer,MajorDiplomaticRelationDto relation,
        string action,int turnSent)
    {
        int me=viewer.EmpireIndex, peer=relation.OtherEmpireIndex;
        var category=Kind(action);
        var pending=relation.PendingTreatyPropositions;
        var conflict=relation.Conflict;
        if (category==null || turnSent<0 || turnSent>viewer.Turn || peer==me || pending==null ||
            !DiplomaticViewerRules.KnowsMajor(viewer,peer) ||
            conflict!=null && (!DiplomaticViewerRules.ConflictVisible(viewer,relation) ||
                conflict.TurnWhenLastTreatyProposed is int last && last!=turnSent))return null;

        var native=conflict?.Treaty;
        if (native!=null && (native.Category!=category || native.InitiatorEmpireIndex!=me ||
            native.TurnProposed!=turnSent))return null;
        if (pending.Count==0)
        {
            // IgnoreTreaty and InsultTreaty preserve the original signer.
            // SignTreaty clears the slot. A change in relation alone cannot
            // attribute it to this exact proposal.
            return native?.SignerEmpireIndex==peer && native.Status is "Refused" or "Insulted"
                ? native.Status : null;
        }
        if (pending.Count!=1 || pending[0] is not {} row || row.TreatyType!=category ||
            row.InitiatorEmpireIndex!=me || row.TurnProposed!=turnSent ||
            native!=null && (row.SignerEmpireIndex!=native.SignerEmpireIndex ||
                row.PropositionStatus!=native.Status || row.BribeExact!=native.BribeExact || row.Bribe!=native.Bribe))return null;
        return row.PropositionStatus switch
        {
            "Proposed" when row.SignerEmpireIndex==peer=>"Proposed",
            "Countered" when row.SignerEmpireIndex==me=>"Countered",
            _=>null
        };
    }
}
