using System.Globalization;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator.Tools;

public sealed partial class SimulationOrderToolHandler
{
    // State religion and the particular tier have to agree on both frames.
    // These figures are observations. No affordability or placement is inferred.
    internal static string NextTenetReading(GameActionCommandDto cmd,GameActionResultDto res,
        EmpireCompleteHumanView a,EmpireCompleteHumanView b)
    {
        const string order="OrderChooseNextTenet";
        if(!PlayerViewBoundary.SameFrameScope(a,b) || a.Meta.BridgeVersion!="0.6.20" ||
            a.Meta.BridgeVersion!=b.Meta.BridgeVersion || !a.Meta.IsAlive || !b.Meta.IsAlive ||
            a.Meta.WorldSeed.HasValue || b.Meta.WorldSeed.HasValue || a.Meta.Turn<=0 ||
            a.Meta.SeatObservationSequence is not >0 || b.Meta.SeatObservationSequence is not >0 ||
            a.Meta.SeatObservationSequence>=b.Meta.SeatObservationSequence ||
            a.Meta.CapturedAtUtc==default || a.Meta.CapturedAtUtc>=b.Meta.CapturedAtUtc ||
            !IdentifiedObservation(a) || !IdentifiedObservation(b) || a.Meta.SandboxFrame>=b.Meta.SandboxFrame ||
            a.UnavailableSections is not {Count:0} || b.UnavailableSections is not {Count:0} ||
            cmd is not {ActionType:"choose_religious_tenet",Parameters:{Count:4} p} ||
            p.GetValueOrDefault("orderKind")!=order || p.GetValueOrDefault("tenetName") is not {Length:>0} choice ||
            !BoundNativeChange(cmd,res,order,a,b) || !ConsistentNativeResult(res))return "";
        var x=a.Religion;var y=b.Religion;
        if(x is not {StateReligionIndex:>=0,CurrentTierIndex:>=0,NextTierFailureFlags:"None",TenetsExclusive:true} ||
            y is not {TenetsExclusive:true} || x.StateReligionIndex!=y.StateReligionIndex ||
            x.CurrentTierIndex>=x.MaxTenetTierIndex || x.MaxTenetTierIndex!=y.MaxTenetTierIndex ||
            y.CurrentTierIndex is not int tier || tier!=x.CurrentTierIndex+1 ||
            p.GetValueOrDefault("expectedReligion")!=x.StateReligionIndex.ToString(CultureInfo.InvariantCulture) ||
            p.GetValueOrDefault("expectedTier")!=tier.ToString(CultureInfo.InvariantCulture))return "";
        var id=x.StateReligionIndex;var seat=a.Meta.EmpireIndex;
        static bool Community(ReligionCompleteState r,int me,out string[] names){
            names=[];
            if(r.KnownReligions?.Where(q=>q?.ReligionIndex==r.StateReligionIndex).Take(2).ToArray() is not [var faith] ||
                faith.ReligionStatus!="Active" || faith.Tier!=r.CurrentTierIndex || faith.LeaderEmpireIndex!=me ||
                r.FollowersCount is not >=0 || r.StateReligionTotalFollowersCount is not >=0 ||
                r.FollowersCount>r.StateReligionTotalFollowersCount || faith.ViewerFollowers!=r.FollowersCount ||
                faith.FollowersCount!=r.StateReligionTotalFollowersCount || faith.AdoptedTenetNames==null)return false;
            names=faith.AdoptedTenetNames.ToArray();
            return names.Length==faith.Tier+1 && !names.Any(string.IsNullOrWhiteSpace) &&
                names.Distinct(StringComparer.OrdinalIgnoreCase).Count()==names.Length;
        }
        if(!Community(x,seat,out var old) || !Community(y,seat,out var now) ||
            !old.Append(choice).Order(StringComparer.Ordinal).SequenceEqual(now.Order(StringComparer.Ordinal)) ||
            x.Tenets?.Where(t=>string.Equals(t?.DefinitionName,choice,StringComparison.OrdinalIgnoreCase)).Take(2).ToArray()
                is not [{IsAvailable:true,OwnerReligionIndex:null} selected] ||
            y.Tenets?.Where(t=>string.Equals(t?.DefinitionName,choice,StringComparison.OrdinalIgnoreCase)).Take(2).ToArray()
                is not [{IsAvailable:false} adopted] || adopted.OwnerReligionIndex!=id ||
            selected.DefinitionName!=choice || adopted.DefinitionName!=choice || selected.TierIndex!=tier || adopted.TierIndex!=tier ||
            x.TenetTiers?.Where(t=>t?.TierIndex==tier).Take(2).ToArray() is not
                [{CanChoose:true,FailureFlags:"None",FollowersThreshold:int threshold} stage] || threshold<=0 ||
            y.TenetTiers?.Where(t=>t?.TierIndex==tier).Take(2).ToArray() is not [var latest] ||
            selected.FollowersThreshold!=threshold || adopted.FollowersThreshold!=threshold || latest.FollowersThreshold!=threshold ||
            selected.RemainingTenets is not >0 || stage.NumberOfRemainingTenets!=selected.RemainingTenets ||
            adopted.RemainingTenets!=selected.RemainingTenets-1 || latest.NumberOfRemainingTenets!=adopted.RemainingTenets ||
            x.StateReligionTotalFollowersCount<threshold)return "";
        string detail=FormattableString.Invariant($" Tier {tier-1} -> {tier}. Worldwide followers {x.StateReligionTotalFollowersCount} at choice, threshold {threshold}. F{b.Meta.SandboxFrame} followers {y.FollowersCount} local, {y.StateReligionTotalFollowersCount} worldwide.");
        if(x.StateReligionHolySiteCap is int previous && previous>=0 && y.StateReligionHolySiteCap is int cap && cap>=0 &&
            x.StateReligionHolySiteCount is int from && from>=0 && from<=previous &&
            y.StateReligionHolySiteCount is int count && count>=0 && count<=cap)
            detail+=FormattableString.Invariant($" Holy sites {from}/{previous} -> {count}/{cap}.");
        if(tier<y.MaxTenetTierIndex && y.NextTierFailureFlags=="NotEnoughFollowers" &&
            y.TenetTiers.Where(t=>t?.TierIndex==tier+1).Take(2).ToArray() is
                [{CanChoose:false,FailureFlags:"NotEnoughFollowers",FollowersThreshold:int next}] &&
            next>threshold && y.StateReligionTotalFollowersCount is int total && next>total)
            detail+=FormattableString.Invariant($" Tier {tier+1} requires {next} worldwide followers. Short by {next-total}.");
        return detail;
    }
}
