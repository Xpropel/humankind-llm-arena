using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator.Tools;

// Both rows project the same native UpgradeAgreementProposition. A reply may
// already have changed its status before our first frame after sending.
internal static class OutgoingAgreement
{
    internal static bool Matches(DiplomaticPropositionDto pending,DiplomaticPropositionDto native) =>
        pending.Category==native.Category && pending.Status==native.Status &&
        pending.TurnProposed==native.TurnProposed && pending.InitiatorEmpireIndex==native.InitiatorEmpireIndex &&
        pending.SignerEmpireIndex==native.SignerEmpireIndex &&
        pending.BribeExact==native.BribeExact && pending.Bribe==native.Bribe;

    internal static string? Status(TurnMetaAndVictoryState viewer,MajorDiplomaticRelationDto relation,
        string action,int turnSent)
    {
        int me=viewer.EmpireIndex, peer=relation.OtherEmpireIndex;
        if (turnSent<0 || turnSent>viewer.Turn || peer==me ||
            !DiplomaticViewerRules.KnowsMajor(viewer,peer) ||
            relation.Conflict!=null && !DiplomaticViewerRules.ConflictVisible(viewer,relation))return null;

        var native=relation.Conflict?.Agreement;
        var pending=relation.PendingAgreementProposition;
        var row=pending??native;
        if (row==null || row.InitiatorEmpireIndex!=me || row.TurnProposed!=turnSent ||
            string.IsNullOrWhiteSpace(row.Category) || row.Category=="None" ||
            action!="Propose"+row.Category+"Agreement" ||
            pending!=null && native!=null && !Matches(pending,native))return null;

        if (pending==null)
        {
            // A signature clears the proposal. A new level alone cannot tell us who signed.
            if (row.TurnRefused is int refused && (refused<turnSent || refused>viewer.Turn))return null;
            return row.SignerEmpireIndex==peer && row.Status is "Refused" or "Insulted" ? row.Status : null;
        }
        return row.Status switch
        {
            "Proposed" when row.SignerEmpireIndex==peer=>"Proposed",
            "Countered" when row.SignerEmpireIndex==me=>"Countered",
            _=>null
        };
    }
}
