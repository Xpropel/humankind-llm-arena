using HumankindArena.Contracts;
using System.Globalization;
namespace HumankindArena.Orchestrator.Tools;

public sealed partial class SimulationOrderToolHandler
{
    // Adoption switches the active religion. Its followers may already
    // have been present in this empire before the order was sent.
    internal static bool ConfirmAdoption(GameActionCommandDto cmd,GameActionResultDto result,
        EmpireCompleteHumanView before,EmpireCompleteHumanView after)
    {
        if(cmd is not {ActionType:"change_state_religion",Parameters:{Count:1} p} ||
           !int.TryParse(p.GetValueOrDefault("religionIndex"),NumberStyles.None,CultureInfo.InvariantCulture,out int target) ||
           target<0 || p["religionIndex"]!=target.ToString(CultureInfo.InvariantCulture) ||
           before.Meta.BridgeVersion!="0.6.20" || before.Meta.EmpireIndex<0 || before.Meta.Turn<1 ||
           !before.Meta.IsAlive || !after.Meta.IsAlive || before.Meta.WorldSeed.HasValue || after.Meta.WorldSeed.HasValue ||
           before.Meta.SeatObservationSequence is not >0 || after.Meta.SeatObservationSequence is not >0 ||
           before.Meta.SeatObservationSequence>=after.Meta.SeatObservationSequence || before.Meta.CapturedAtUtc==default ||
           before.Meta.CapturedAtUtc>=after.Meta.CapturedAtUtc || !IdentifiedObservation(before) || !IdentifiedObservation(after) ||
           !BoundNativeChange(cmd,result,"OrderChangeReligion",before,after) || !ConsistentNativeResult(result) ||
           before.Religion is not {KnownReligions:{} listed} prior || prior.StateReligionIndex==target ||
           after.Religion?.StateReligionIndex!=target || listed.Any(x=>x==null) ||
           listed.Where(x=>x.ReligionIndex==target).Take(2).ToArray() is not [var offered])return false;
        return offered.ConversionKnown==true && offered.CanConvertTo==true &&
            offered.CanBeStateReligion!=false && offered.ConvertFailureFlags is null or "" or "None";
    }

    internal static string AdoptionDetails(GameActionCommandDto cmd,GameActionResultDto result,
        EmpireCompleteHumanView before,EmpireCompleteHumanView after)
    {
        if(!ConfirmAdoption(cmd,result,before,after))return "";
        var a=before.Religion;var b=after.Religion;int target=b.StateReligionIndex;
        var old=a.KnownReligions.Single(row=>row.ReligionIndex==target);
        if(a.StateReligionIndex<0 || b.KnownReligions==null || b.KnownReligions.Any(x=>x==null) ||
           b.KnownReligions.Where(x=>x.ReligionIndex==target).Take(2).ToArray() is not [var now] ||
           b.CurrentTierIndex is not >=0 || b.FollowersCount is not >=0 || b.StateReligionTotalFollowersCount is not >=0 ||
           b.StateReligionTotalFollowersCount<b.FollowersCount || now.ReligionStatus!="Active" ||
           string.IsNullOrWhiteSpace(b.StateReligionName) || now.Name!=b.StateReligionName || old.Name!=now.Name ||
           now.Tier!=b.CurrentTierIndex || now.ViewerFollowers!=b.FollowersCount ||
           now.FollowersCount!=b.StateReligionTotalFollowersCount || now.ConversionKnown!=true || now.CanConvertTo!=false ||
           now.ConvertFailureFlags!="AlreadyStateReligion")return "";
        string text=FormattableString.Invariant($" State religion {a.StateReligionIndex} -> {target}. F{after.Meta.SandboxFrame} religion {target}, tier {now.Tier}, followers {now.ViewerFollowers} local and {now.FollowersCount} worldwide.");
        if(old.ReligionStatus=="Active" && old.ViewerFollowers==now.ViewerFollowers && old.FollowersCount==now.FollowersCount)
            text+=" Both counts for this religion were the same before adoption.";
        return text;
    }
}
