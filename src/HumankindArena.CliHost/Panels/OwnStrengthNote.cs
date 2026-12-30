using HumankindArena.Contracts;

namespace HumankindArena.CliHost;

public static partial class EnginePanelInspector
{
    // TotalCombatStrength and the unit roster can refresh separately within
    // one sandbox frame. Keep the published field and label a second reading
    // only when every listed army and its members yield the same subtotal.
    public static string OwnStrengthNote(EmpireCompleteHumanView? view)
    {
        if (view?.Meta is not { IsAlive:true, EmpireIndex:>=0, WorldSeed:null, Turn:>0,
                SandboxFrame:>=0, SeatObservationSequence:>0 } m ||
            m.CapturedAtUtc==default || m.EmpireIndex>=m.NumberOfMajorEmpires ||
            string.IsNullOrWhiteSpace(m.GameId) || string.IsNullOrWhiteSpace(m.LoadId) ||
            !ActionAvailabilityEvaluator.SupportsBridgeVersion(view,0,6,20) || view.UnavailableSections is not {Count:0} ||
            view.Military is not { OwnArmies:{Count:>0} armies, OwnSquadrons:{Count:0} } mil ||
            mil.OwnArmiesTotalCount!=armies.Count || mil.OwnArmyCount!=armies.Count ||
            mil.TotalCombatStrength is not float total || total is not (>=0 and <=10000000) ||
            mil.AerialCombatStrength!=0)
            return string.Empty;

        // With a naval component, keep the published breakdown intact.
        // Never derive a unit's domain from its location or transport.
        bool mixed=mil.NavalCombatStrength is >0;
        if(mixed)
        {
            if(m.EmpireGuid==0 || mil.GroundCombatStrength is not float ground ||
                mil.NavalCombatStrength is not float naval ||
                ground is not (>0 and <=10000000) || naval is not (>0 and <=10000000) ||
                ground!=MathF.Truncate(ground) || naval!=MathF.Truncate(naval) || ground+naval!=total)
                return string.Empty;
        }
        else if(mil.NavalCombatStrength!=0 || mil.GroundCombatStrength!=total)
            return string.Empty;

        var groups=new HashSet<ulong>();
        var members=new HashSet<ulong>();
        decimal sum=0;
        foreach (var army in armies)
        {
            if (army is not { ArmyGuid:>0, Units:{Count:>0} rows, OwnCondition:{OwnRosterVerified:true} } ||
                army.OwnerEmpireIndex!=m.EmpireIndex || !groups.Add(army.ArmyGuid) ||
                army.UnitsTotalCount!=rows.Count || army.CombatStrengthExact is not decimal group ||
                group is <0 or >10000000 || army.CombatStrength!=(float)group)
                return string.Empty;
            decimal subtotal=0;
            foreach (var u in rows)
            {
                if (u?.UnitGuid is not ulong id || id==0 || !members.Add(id) ||
                    u.CombatStrengthExact is not decimal value || value is <0 or >10000000 ||
                    u.CombatStrength!=(float)value)
                    return string.Empty;
                subtotal+=value;
            }
            if (subtotal!=group) return string.Empty;
            sum+=group;
        }
        if ((float)sum==total || Math.Abs((decimal)total-sum)<0.001m) return string.Empty;
        if(mixed)
            return Environment.NewLine+FormattableString.Invariant(
                $"F{m.SandboxFrame} observation {m.SeatObservationSequence} reports {total:G} total strength. The {armies.Count} listed armies sum to {sum:G29}, as do their {members.Count} units. Cause unknown. Recheck the military panel.");
        return Environment.NewLine+FormattableString.Invariant(
            $"At F{m.SandboxFrame} observation {m.SeatObservationSequence} the game reports {total:G} total strength. Summing the {armies.Count} listed armies gives {sum:G29}. Summing their {members.Count} units gives the same figure. Recheck the military panel before relying on the total.");
    }
}
