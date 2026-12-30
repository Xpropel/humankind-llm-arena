using HumankindArena.Contracts;

namespace HumankindArena.CliHost;

public static partial class EnginePanelInspector
{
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
