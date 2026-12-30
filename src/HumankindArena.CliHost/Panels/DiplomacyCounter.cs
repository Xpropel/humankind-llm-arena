using HumankindArena.Contracts;

namespace HumankindArena.CliHost;

public static partial class EnginePanelInspector
{
    // Proposed carries a possible counter price even when the reply button is disabled.
    // Keep that price separate from the currently available signature and from any debit.
    internal static string AgreementPriceClause(EmpireCompleteHumanView view, MajorDiplomaticRelationDto r,
        DiplomaticPropositionDto offer)
    {
        var m = view.Meta;
        bool signer = offer.SignerEmpireIndex == m.EmpireIndex;
        string original = FormatPropositionMoneyClause(offer.Status, offer.Bribe, signer,
            !string.Equals(offer.Status, "Countered", StringComparison.OrdinalIgnoreCase), offer.BribeExact);
        if (!signer || m is not {BridgeVersion:"0.6.20", IsAlive:true, WorldSeed:null, EmpireGuid:>0, SeatObservationSequence:>0} ||
            m.CapturedAtUtc == default || view.Diplomacy?.GrievanceViewerEmpireIndex != m.EmpireIndex ||
            m.KnownFameStandings?.Where(x => x?.EmpireIndex == r.OtherEmpireIndex).Take(2).ToArray()
                is not [{IsAlive:true, IsSelf:false}] ||
            !ReferenceEquals(offer, r.PendingAgreementProposition) || offer.Status != "Proposed" ||
            offer.InitiatorEmpireIndex != r.OtherEmpireIndex || offer.TurnRefused != null ||
            offer.BribeExact is not decimal price || price <= 0m || offer.Bribe is not > 0f ||
            !BalanceReading.Consistent(offer.Bribe, price) || r.Conflict?.Agreement == null ||
            r.Conflict.RelationState != r.DiplomaticState ||
            r.AvailableActions?.Where(x => string.Equals(x?.Action?.Trim(), "CounterAgreement",
                StringComparison.OrdinalIgnoreCase)).Take(2).ToArray() is not [{Action:"CounterAgreement"} button] ||
            button.IsAvailable && button.CanAfford || string.IsNullOrWhiteSpace(button.FailureFlags) ||
            button.IsAvailable != (button.FailureFlags == "None") ||
            PendingAgreementLevel.Read(view, r) is not {Status:"Proposed"} ||
            r.AvailableActions.Any(x => (x.Action is "SignAgreement" or "CounterAgreement") &&
                (x.MoneyCost.HasValue || x.MoneyCostExact.HasValue))) return original;

        return FormattableString.Invariant($"0 Money transfer on Sign. Counter unavailable now. E{r.OtherEmpireIndex} would pay you `{price:G29}` Money only by signing a counter.");
    }

    // The signer and initiator can both be the peer. Require the same slot in the conflict
    // report before attributing that state to a returned counter in the condensed view.
    internal static bool CounterAwaitingPeer(EmpireCompleteHumanView view,MajorDiplomaticRelationDto r,bool treaty)
    {
        var m=view.Meta;
        int peer=r.OtherEmpireIndex;
        if(m is not {IsAlive:true,BridgeVersion:"0.6.20",EmpireIndex:>=0,WorldSeed:null,Turn:>0} ||
            peer<0 || peer==m.EmpireIndex || peer>=m.NumberOfMajorEmpires || m.EmpireIndex>=m.NumberOfMajorEmpires ||
            view.UnavailableSections is not {Count:0} || view.Diplomacy?.GrievanceViewerEmpireIndex!=m.EmpireIndex ||
            view.Diplomacy.MajorRelations?.Where(x=>x?.OtherEmpireIndex==peer).Take(2).ToArray() is not [var same] ||
            !ReferenceEquals(same,r) || r.OtherIsAlive!=true || r.IsFullyKnown!=true ||
            m.KnownFameStandings?.Where(x=>x?.EmpireIndex==peer).Take(2).ToArray() is not [{IsAlive:true,IsSelf:false}] ||
            !DiplomaticViewerRules.ConflictVisible(m,r) || DiplomaticViewerRules.PartialContact(r) ||
            r.Conflict?.RelationState!=r.DiplomaticState || r.Conflict?.EffectiveState!=r.DiplomaticState)return false;
        if(!treaty)return ReturnedAgreementCounter(view,r)!=null;
        return r.DiplomaticState=="Peace" && r.IsAtWar==false &&
            r.PendingTreatyPropositions is [{TreatyType:"Alliance",PropositionStatus:"Countered"} t] &&
            r.Conflict?.Treaty is {Category:"Alliance",Status:"Countered",TurnRefused:null} p &&
            t.TurnProposed>=0 && t.TurnProposed<=m.Turn && t.InitiatorEmpireIndex==peer && t.SignerEmpireIndex==peer &&
            p.InitiatorEmpireIndex==peer && p.SignerEmpireIndex==peer && p.TurnProposed==t.TurnProposed &&
            t.BribeExact is decimal price && price>=0 && p.BribeExact==price && p.Bribe==t.Bribe &&
            BalanceReading.Consistent(t.Bribe,price);
    }

    // In a returned counter both native fields name the original proposer.
    private static string? ReturnedAgreementCounter(EmpireCompleteHumanView view,MajorDiplomaticRelationDto r)
    {
        var m=view?.Meta;
        var p=r?.PendingAgreementProposition;
        if (m==null || !m.IsAlive || m.WorldSeed.HasValue || m.EmpireIndex<0 || m.EmpireIndex>=m.NumberOfMajorEmpires || r==null ||
            r.OtherEmpireIndex<0 || r.OtherEmpireIndex==m.EmpireIndex || r.OtherEmpireIndex>=m.NumberOfMajorEmpires ||
            r.OtherIsAlive!=true || r.IsFullyKnown!=true || !DiplomaticViewerRules.ConflictVisible(m,r) ||
            p is not {Status:"Countered"} || p.SignerEmpireIndex!=r.OtherEmpireIndex ||
            p.InitiatorEmpireIndex!=r.OtherEmpireIndex || p.TurnProposed<0 || p.TurnProposed>m.Turn ||
            p.TurnRefused!=null || p.Category is not ("Information" or "Military" or "Cultural" or "Economical") ||
            r.Conflict?.Agreement is not {Status:"Countered"} other || other.Category!=p.Category ||
            other.SignerEmpireIndex!=p.SignerEmpireIndex || other.InitiatorEmpireIndex!=p.InitiatorEmpireIndex ||
            other.TurnProposed!=p.TurnProposed || other.TurnRefused!=null ||
            p.BribeExact is not decimal price || price<0 || other.BribeExact!=price ||
            !BalanceReading.Consistent(p.Bribe,price) || !BalanceReading.Consistent(other.Bribe,price))return null;
        return $" => **[OUTBOUND COUNTER — Awaiting Empire #{r.OtherEmpireIndex}'s response]** "+
            "The original proposer is the next signer. Your counter is pending. No signature or payment is confirmed.";
    }
}
