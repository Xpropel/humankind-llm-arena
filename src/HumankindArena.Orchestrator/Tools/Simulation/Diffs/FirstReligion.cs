using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator.Tools;

public sealed partial class SimulationOrderToolHandler
{
    // Validate the founded tier against both order metadata and the resulting
    // list. A newly active state religion alone does not identify the tenet.
    internal static bool FoundingRecord(EmpireCompleteHumanView before,EmpireCompleteHumanView after,
        Dictionary<string,string> p)
    {
        if(before?.Religion is not {StateReligionIndex:-1,CanCreateFirstReligion:true,Tenets:{} choices} ||
            after?.Religion is not {StateReligionIndex:>=0,CurrentTierIndex:0,KnownReligions:{} religions} next ||
            before.Meta?.SeatObservationSequence is not >0 || after.Meta?.SeatObservationSequence is not >0 ||
            before.Meta.SeatObservationSequence>=after.Meta.SeatObservationSequence || before.Meta.EmpireIndex<0 ||
            before.Meta.SandboxFrame>=after.Meta.SandboxFrame || before.UnavailableSections?.Count!=0 ||
            after.UnavailableSections?.Count!=0 || !IdentifiedObservation(before) || !IdentifiedObservation(after) ||
            !PlayerViewBoundary.SameFrameScope(before,after) || before.Meta.BridgeVersion!=after.Meta.BridgeVersion ||
            p is not {Count:4} || p.GetValueOrDefault("orderKind")!="OrderCreateFirstReligion" ||
            p.GetValueOrDefault("expectedReligion")!="-1" || p.GetValueOrDefault("expectedTier")!="0" ||
            !p.TryGetValue("tenetName",out var key) || string.IsNullOrWhiteSpace(key) ||
            choices.Any(x=>x==null) || choices.Where(x=>string.Equals(x.DefinitionName,key,StringComparison.OrdinalIgnoreCase))
                .Take(2).ToArray() is not [var option] || option.DefinitionName!=key ||
            !ActionAvailabilityEvaluator.IsTenetCandidate(option,0) || religions.Any(x=>x==null) ||
            religions.Where(x=>x.ReligionIndex==next.StateReligionIndex).Take(2).ToArray() is not [var active] ||
            active.LeaderEmpireIndex!=before.Meta.EmpireIndex || active.Tier!=0 || active.ReligionStatus!="Active" ||
            active.AdoptedTenetNames is not {Count:>0} names || names.Any(string.IsNullOrWhiteSpace) ||
            names.Distinct(StringComparer.OrdinalIgnoreCase).Count()!=names.Count || !names.Contains(key) ||
            before.Religion.KnownReligions is not {} old ||
            old.Any(x=>x==null || x.ReligionIndex==next.StateReligionIndex && x.ReligionStatus=="Active"))return false;
        return true;
    }

    internal static string FoundingReadback(EmpireCompleteHumanView before,EmpireCompleteHumanView after)
    {
        string at="",flow="";
        if(before.Economy is {TotalCitiesPopulation:>=0,TotalArmiesPopulation:>=0,TotalPopulationAndUnitsExact:decimal total} e &&
            before.Religion.FirstReligionPopulationThreshold is int minimum && minimum>0 && total>=minimum &&
            (decimal)e.TotalCitiesPopulation+e.TotalArmiesPopulation==total)
            at=FormattableString.Invariant($" Founding check F{before.Meta.SandboxFrame}. Cities {e.TotalCitiesPopulation} + units {e.TotalArmiesPopulation} = {total:G29}, population threshold {minimum}.");
        if(before.Economy?.FaithTotalExact is decimal prior && after.Economy?.FaithTotalExact is decimal now && prior>=0 && now>=0)
            flow=FormattableString.Invariant($" Observed empire Faith {prior:G29} -> {now:G29}/t.");
        return at+flow+NextFaithStep(after);
    }
    internal static string NextFaithStep(EmpireCompleteHumanView view)
    {
        if(view?.Religion is not {StateReligionIndex:>=0,CurrentTierIndex:0,KnownReligions:{} rows,TenetTiers:{} tiers} r ||
            rows.Any(x=>x==null) || tiers.Any(x=>x==null) || view.Meta?.SeatObservationSequence is not >0 ||
            rows.Where(x=>x.ReligionIndex==r.StateReligionIndex).Take(2).ToArray() is not [var row] ||
            row.ReligionStatus!="Active" || row.Tier!=0 || row.LeaderEmpireIndex!=view.Meta.EmpireIndex ||
            row.FollowersCount is not int total || total<0 || r.StateReligionTotalFollowersCount!=total ||
            row.ViewerFollowers is not int local || local<0 || local>total || r.FollowersCount!=local ||
            tiers.Where(t=>t.TierIndex==1).Take(2).ToArray() is not [var candidate] || candidate.CanChoose!=false ||
            candidate.FollowersThreshold is not int threshold || threshold<=total || threshold>=int.MaxValue ||
            candidate.FailureFlags!="NotEnoughFollowers" || r.NextTierFailureFlags!=candidate.FailureFlags)return "";
        string facts=LiveSocietyReadout.TenetReadings(view);
        if(facts.Length==0)return "";
        return $" Next tier check. {facts} NotEnoughFollowers. Short by {threshold-total} religion-wide. The catalogue may still list tenets.";
    }
}
