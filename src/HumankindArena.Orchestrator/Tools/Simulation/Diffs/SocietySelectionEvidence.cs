using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator.Tools;

public sealed partial class SimulationOrderToolHandler
{
    // Tier growth and a change of leader can also follow a simultaneous
    // decision by a different empire. Verify the specific choice made here.
    private static bool SocietySelectionConfirmed(GameActionCommandDto cmd,GameActionResultDto ticket,
        EmpireCompleteHumanView before,EmpireCompleteHumanView after)
    {
        if(!ticket.Succeeded || IsTimeoutResult(ticket) || after.UnavailableSections.Count!=0 ||
           after.Meta.SandboxFrame<=before.Meta.SandboxFrame)return false;
        if (HumankindArena.CliHost.ActionAvailabilityEvaluator.SupportsBridgeVersion(before,0,6,20) &&
            (string.IsNullOrWhiteSpace(ticket.OrderType) || !BoundNativeChange(cmd,ticket,ticket.OrderType,before,after)))return false;
        var p=cmd.Parameters;int seat=before.Meta.EmpireIndex;
        if(cmd.ActionType=="claim_wonder")
        {
            string? name=p.GetValueOrDefault("wonderName");
            if(string.IsNullOrWhiteSpace(name)||ticket.OrderType!="OrderClaimArtificialWonder")return false;
            var was=before.WondersAndProjects.ArtificialWonders.Where(x=>x.DefinitionName==name).Take(2).ToArray();
            var now=after.WondersAndProjects.ArtificialWonders.Where(x=>x.DefinitionName==name).Take(2).ToArray();
            return was.Length==1 && now.Length==1 && was[0].ClaimedByEmpireIndex is not >=0 &&
                now[0].ClaimedByEmpireIndex==seat && now[0].Status=="Claimed";
        }
        var a=before.Religion;var z=after.Religion;
        if(z==null || z.StateReligionIndex<0 || a==null)return false;
        if(cmd.ActionType=="change_state_religion" && before.Meta.BridgeVersion=="0.6.20")
            return ConfirmAdoption(cmd,ticket,before,after);
        if(cmd.ActionType=="change_state_religion")
            return ticket.OrderType=="OrderChangeReligion" && int.TryParse(p.GetValueOrDefault("religionIndex"),out int r) &&
                r>=0 && z.StateReligionIndex==r && a.StateReligionIndex!=r && a.KnownReligions.Count(k=>
                    k.ReligionIndex==r && k.ConversionKnown==true && k.CanConvertTo==true)==1;
        string? key=p.GetValueOrDefault("tenetName");
        if(string.IsNullOrWhiteSpace(key))return false;
        if(cmd.ActionType=="choose_religious_tenet" && a.StateReligionIndex<0 &&
            HumankindArena.CliHost.ActionAvailabilityEvaluator.SupportsBridgeVersion(before,0,6,20) &&
            (before.Meta.SeatObservationSequence is >0 || after.Meta.SeatObservationSequence is >0))
            return ticket.OrderType=="OrderCreateFirstReligion" && ConsistentNativeResult(ticket) && FoundingRecord(before,after,p);
        if(a.Tenets==null || z.KnownReligions==null || a.Tenets.Any(x=>x==null) || z.KnownReligions.Any(x=>x==null))return false;
        var option=a.Tenets.Where(t=>t.DefinitionName==key).Take(2).ToArray();
        var nowRel=z.KnownReligions.Where(r=>r.ReligionIndex==z.StateReligionIndex).Take(2).ToArray();
        if(option.Length!=1 || nowRel.Length!=1 || nowRel[0].AdoptedTenetNames?.Count(t=>t==key)!=1)return false;
        if (p.TryGetValue("orderKind",out var selected) && (selected!=ticket.OrderType ||
            p.GetValueOrDefault("expectedReligion")!=a.StateReligionIndex.ToString(System.Globalization.CultureInfo.InvariantCulture) ||
            p.GetValueOrDefault("expectedTier")!=option[0].TierIndex.ToString(System.Globalization.CultureInfo.InvariantCulture)))return false;
        if (p.TryGetValue("religionAffinity",out var affinity) && z.StateReligionAffinity!=affinity)return false;
        if(a.StateReligionIndex<0)
            return ticket.OrderType=="OrderCreateFirstReligion" && a.CanCreateFirstReligion==true &&
                option[0].TierIndex==0 && nowRel[0].LeaderEmpireIndex==seat;
        var wasRel=a.KnownReligions.Where(r=>r.ReligionIndex==a.StateReligionIndex).Take(2).ToArray();
        return ticket.OrderType=="OrderChooseNextTenet" && wasRel.Length==1 && wasRel[0].LeaderEmpireIndex==seat &&
            z.StateReligionIndex==a.StateReligionIndex && !wasRel[0].AdoptedTenetNames.Contains(key) &&
            option[0].TierIndex==wasRel[0].Tier+1 && nowRel[0].Tier==option[0].TierIndex;
    }
}
