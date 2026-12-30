using HumankindArena.Contracts;

namespace HumankindArena.CliHost;

public static partial class EnginePanelInspector
{
    private static readonly string[] AgreementTracks=["Economical","Military","Information","Cultural"];
    private static bool KnownLevel(string? s)=>!string.IsNullOrWhiteSpace(s) && s is not ("Unknown" or "Count");

    private static bool IsAgreementBreak(string? action) => action is "BreakCulturalAgreement" or
        "BreakEconomicalAgreement" or "BreakInformationAgreement" or "BreakMilitaryAgreement";

    public static string CurrentAgreementHint(EmpireCompleteHumanView v,MajorDiplomaticRelationDto r,string action,bool compact=false)
    {
        bool breaking = IsAgreementBreak(action);
        if (!breaking && !ActionAvailabilityEvaluator.SupportsBridgeVersion(v,0,6,16))
            return FormatAgreementActionEffectHint(action,r.ActiveAgreements);
        string? track=AgreementTracks.FirstOrDefault(name=>(breaking ? "Break" : "Propose")+name+"Agreement"==action);
        if (track==null)return "";
        string? current=r.CurrentLevels?.Level(track), next=r.NextLevels?.Level(track), cap=r.MaximumLevels?.Level(track);
        var details=new List<string>();
        if (KnownLevel(current))details.Add($"Now=`{current}`");
        if (breaking)
        {
            if (!compact) details.Add("Level after break unreported. Recheck the agreement after execution.");
        }
        else if (r.AvailableActions.Any(x=>x.Action==action && x.IsAvailable && x.CanAfford && x.FailureFlags is "None" or "") &&
            KnownLevel(next) && next!=current && current!=cap)details.Add($"Next=`{next}`");
        if (KnownLevel(cap))details.Add($"Limit=`{cap}`");
        if (!breaking)
        {
            var access=DiplomaticViewerRules.ReadViewerAccess(v.Meta,r);
            if (access!=null && access.ProposalTimeoutEndTurn>v.Meta.Turn)
                details.Add($"OverrideCooldown=`T{access.ProposalTimeoutEndTurn}` (1 pending agreement/pair — send at most 1 Propose*Agreement per empireId per turn/batch; overriding before expiry incurs dynamic override Inf quote)");
            else
                details.Add("1 pending agreement/pair — send at most 1 Propose*Agreement per empireId per turn/batch (a 2nd call hits AnswerAgreementFirst + dynamic override Inf quote)");
        }
        return details.Count==0?(compact?"":", upgrade level unavailable"):", "+string.Join(", ",details);
    }

    public static string AgreementLimit(EmpireCompleteHumanView v,MajorDiplomaticRelationDto r,string action)
    {
        string? track=AgreementTracks.FirstOrDefault(name=>"Propose"+name+"Agreement"==action);
        if (track==null)return " Review this partner's current diplomacy panel.";
        string info=CurrentAgreementHint(v,r,action);
        string note=r.IsAtWar==true || r.DiplomaticState=="War" ? "The two sides are at war." :
            KnownLevel(r.CurrentLevels?.Level(track)) && r.CurrentLevels?.Level(track)==r.MaximumLevels?.Level(track)
                ? "The current diplomatic state permits no higher level on this track." :
                "This proposal is currently unavailable.";
        var actions=r.AvailableActions.Where(a=>ActionAvailabilityEvaluator.IsHumanActionableDiplomaticOption(v,r,a))
            .Select(a=>a.Action).Distinct().ToList();
        string options=actions.Count==0?"":$" Current options with E{r.OtherEmpireIndex} [{string.Join(", ",actions)}].";
        return $" {note} {track}, state={r.DiplomaticState}{info}.{options}";
    }

    internal static string AgreementLevels(MajorDiplomaticRelationDto r)
    {
        if (r.CurrentLevels==null || r.MaximumLevels==null)return "";
        var levels=new List<string>();
        foreach(string name in AgreementTracks)
        {
            string current=r.CurrentLevels.Level(name),cap=r.MaximumLevels.Level(name);
            if (KnownLevel(current) && KnownLevel(cap))levels.Add($"{name} {current} / {cap}");
        }
        return levels.Count==0?"":"- Agreement levels (current / state limit) · "+string.Join(", ",levels);
    }

    internal static string FormatLockedProposalsLine(EmpireCompleteHumanView view, MajorDiplomaticRelationDto r)
    {
        var lockedProp = r.AvailableActions
            .Where(a => !a.IsAvailable && a.Action.StartsWith("Propose", StringComparison.OrdinalIgnoreCase) &&
                (a.FailureFlags.Contains("NotEnoughInfluence", StringComparison.OrdinalIgnoreCase) ||
                 a.FailureFlags.Contains("AnswerAgreementFirst", StringComparison.OrdinalIgnoreCase) ||
                 a.FailureFlags.Contains("AnswerPropositionFirst", StringComparison.OrdinalIgnoreCase) ||
                 !a.CanAfford))
            .ToList();
        if (lockedProp.Count == 0) return string.Empty;
        string yourInf = DiplomacyNumbers.Amount(view.Economy?.InfluenceStockExact, view.Economy?.InfluenceStock, true);
        int? cdEnd = DiplomaticViewerRules.ReadViewerAccess(view.Meta, r)?.ProposalTimeoutEndTurn;
        return "- **Locked Diplomatic Proposals**: " + string.Join("; ", lockedProp.Select(a =>
        {
            string gloss = a.FailureFlags.Contains("AnswerAgreementFirst", StringComparison.OrdinalIgnoreCase)
                ? " [1 pending bilateral agreement proposal per empire pair]"
                : (a.FailureFlags.Contains("NotEnoughInfluence", StringComparison.OrdinalIgnoreCase) && cdEnd is int endTurn && endTurn > view.Meta.Turn
                    ? $" [override Inf cost active until T{endTurn}]" : string.Empty);
            return $"`{a.Action}`(InfCost=`{DiplomacyNumbers.Amount(a.InfluenceCostExact, a.InfluenceCost)}`, YourInf=`{yourInf}`, Flags=`{a.FailureFlags}`){gloss}";
        }));
    }
}
