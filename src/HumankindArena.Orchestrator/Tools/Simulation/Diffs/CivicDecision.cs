using System.Globalization;
using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator.Tools;

public sealed partial class SimulationOrderToolHandler
{
    // Validate the choice the player was offered. The enacted row may no
    // longer list choices. A populated but different list is contradictory.
    private static bool CivicDecision(int seat,EmpireCompleteHumanView before,EmpireCompleteHumanView after,
        CivicStateDto original,CivicStateDto current,Dictionary<string,string> p,GameActionResultDto ticket,out string terms)
    {
        terms="";
        if(before.Meta.EmpireIndex!=seat || after.Meta.EmpireIndex!=seat || !ValidCivicSelection(original,current,p))return false;
        var a=before.Meta;var b=after.Meta;
        bool audited=a.SeatObservationSequence is >0 || b.SeatObservationSequence is >0;
        if(audited && (a.SeatObservationSequence is not >0 || b.SeatObservationSequence is not >0 ||
            b.SeatObservationSequence<=a.SeatObservationSequence || !ConsistentNativeResult(ticket) ||
            !IdentifiedObservation(before) || !IdentifiedObservation(after)))return false;
        if(audited && before.CultureAndCivics is {CanAffordEnactCivic:true,EnactCivicInfluenceCostExact:decimal quote} &&
            original.CanEnactNow && original.ActivateFailureFlags=="None" && quote>=0 &&
            before.Economy.InfluenceStockExact is decimal stock && stock>=quote &&
            after.Economy.InfluenceStockExact is decimal left && left>=0)
        {
            string match=stock-left==quote?"agrees with the net decrease":"differs from the net decrease";
            if(stock-left==quote)terms=UnchangedCivicLimit(before,after,original,current,p);
            terms+=FormattableString.Invariant($" | Selected choiceIndex={p["choiceIndex"]}, pre-order quote {quote:G29} Influence, balance {stock:G29} -> {left:G29}. Quote {match}.");
        }
        return true;
    }

    internal static bool ValidCivicSelection(CivicStateDto first,CivicStateDto last,Dictionary<string,string> command)
    {
        if(first==null || last==null || command is not {Count:2} ||
            !command.TryGetValue("civicName",out var name) || string.IsNullOrWhiteSpace(name) ||
            first.DefinitionName!=name || last.DefinitionName!=name || first.Status!="Available" || last.Status!="Enacted" ||
            !string.IsNullOrWhiteSpace(first.ActiveChoiceName) || string.IsNullOrWhiteSpace(last.ActiveChoiceName) ||
            !command.TryGetValue("choiceIndex",out var raw) ||
            !int.TryParse(raw,NumberStyles.None,CultureInfo.InvariantCulture,out int requested) ||
            requested<0 || requested.ToString(CultureInfo.InvariantCulture)!=raw)return false;
        bool Selected(CivicStateDto row)=>
            row.Choices is {Count:>0} choices && choices.All(x=>x!=null && !string.IsNullOrWhiteSpace(x.Name) && x.ChoiceIndex>=0) &&
            choices.Select(x=>x.Name).Distinct(StringComparer.OrdinalIgnoreCase).Count()==choices.Count &&
            choices.Select(x=>x.ChoiceIndex).Distinct().Count()==choices.Count &&
            choices.Any(x=>x.ChoiceIndex==requested && x.Name==last.ActiveChoiceName);
        return Selected(first) && (last.Choices is null or {Count:0} || Selected(last));
    }
}
