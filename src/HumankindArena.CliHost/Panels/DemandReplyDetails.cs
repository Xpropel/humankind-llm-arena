using HumankindArena.Contracts;

namespace HumankindArena.CliHost;

public static partial class EnginePanelInspector
{
    internal static string PaymentReading(DemandPaymentDto pay)
    {
        string debt=pay.WouldEnterOrIncreaseDebt?" Debt allowed. The engine can deduct the full amount even when stock is insufficient.":"";
        string extra=pay.IncludesOtherTerms?" Review the other terms too.":"";
        return FormattableString.Invariant($"Accepting this bundle charges {pay.MoneyDueOnAcceptance:G29} Money · {pay.Grievances} grievance(s) · stock {pay.CurrentStock:G29} → {pay.AfterMoneyTerms:G29} before other changes.")+debt+extra;
    }

    // The embassy may show more actions than the current same-turn reply permits.
    internal static bool WakeDemandResponse(EmpireCompleteHumanView view, MajorDiplomaticRelationDto rel, string action) =>
        action is "AcceptDemands" or "RefuseDemands" && view.Meta.IsAlive && rel.OtherIsAlive==true &&
        !DiplomaticViewerRules.PartialContact(rel) && view.Diplomacy.MajorRelations?.Count(x=>x?.OtherEmpireIndex==rel.OtherEmpireIndex)==1 &&
        view.Meta.MandatoryTurnBlockers?.Any(b => string.Equals(b?.Category,"EnforcedDemand",StringComparison.OrdinalIgnoreCase) &&
            int.TryParse(b?.ReferenceId,out int peer) && peer==rel.OtherEmpireIndex)==true &&
        rel.AvailableActions?.Where(a => string.Equals(a?.Action,action,StringComparison.OrdinalIgnoreCase)).Take(2).ToArray()
            is [var button] && button.Action==action && IsDemandActionReady(rel,button,view) &&
        DemandBundle.Review(view.Meta,view.Diplomacy.Demands,rel.OtherEmpireIndex,action)!="";

    private static string DemandStateForReply(EmpireCompleteHumanView view,MajorDiplomaticRelationDto rel,
        string action,bool replyOnly)
    {
        string observed = DemandOptionState(rel,action,view);
        return replyOnly && observed == "available" && !WakeDemandResponse(view,rel,action)
            ? "outside this reply" : observed;
    }
}
