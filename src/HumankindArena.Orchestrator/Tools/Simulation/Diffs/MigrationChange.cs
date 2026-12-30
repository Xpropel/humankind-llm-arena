using HumankindArena.Contracts;
using HumankindArena.CliHost;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator.Tools;

public sealed partial class SimulationOrderToolHandler
{
    // City selection is authoritative. The generic empire tooltip can report
    // NoCitySelected for an otherwise valid action. A missing cooldown on the
    // initial city is not a numeric zero.
    private static string? MigrationChange(GameActionCommandDto cmd,GameActionResultDto ticket,
        EmpireCompleteHumanView before,EmpireCompleteHumanView after,AffinityChoice quote,AffinityChoice? later)
    {
        if(!BoundNativeChange(cmd,ticket,"OrderStealPopulationWithFarmerAffinity",before,after) ||
            !IdentifiedObservation(before) || !ConsistentNativeResult(ticket) || cmd.Parameters.Count!=2 ||
            quote.TargetId==0 || quote.CityOrderValid!=true || quote.InfluenceCost is not decimal price || price<0 ||
            later?.TargetId!=quote.TargetId || later.CooldownTurns is not >0 || later.CityOrderValid!=false ||
            !(later.FailureFlags??"").Split(',',StringSplitOptions.TrimEntries).Contains("ActionNotReady") ||
            before.Meta.SeatObservationSequence is not >0 || after.Meta.SeatObservationSequence is not >0 ||
            before.Meta.SeatObservationSequence>=after.Meta.SeatObservationSequence ||
            before.Meta.WorldWidth!=after.Meta.WorldWidth || before.Meta.WorldHeight!=after.Meta.WorldHeight ||
            before.Settlements?.Where(x=>x?.SettlementGuid==quote.TargetId).Take(2).ToArray() is not [{Status:"City"} a] ||
            after.Settlements?.Where(x=>x?.SettlementGuid==quote.TargetId).Take(2).ToArray() is not [{Status:"City"} b] ||
            a.TileIndex!=b.TileIndex || !SiteObservation(before,a) || !SiteObservation(after,b) ||
            before.Economy?.FixedPointScale!=after.Economy?.FixedPointScale)return null;
        static decimal? Funds(EconomyAndResourcesState? e)=>e is {FixedPointScale:>0,InfluenceStockRaw:not null,InfluenceStockExact:not null} &&
            BalanceReading.Consistent(e.InfluenceStock,e.InfluenceStockExact,e.InfluenceStockRaw,e.FixedPointScale)
                ? e.InfluenceStockExact:null;
        static decimal? Pop(SettlementCompleteState town)=>town.LiveMeasures?.ExactYields?.Population is decimal n &&
            n>=0 && n<int.MaxValue && town.Population==(float)n ? n:null;
        if(Funds(before.Economy) is not decimal x || Funds(after.Economy) is not decimal y || x<price || x-y!=price ||
            Pop(a) is not decimal n || Pop(b) is not decimal m || m<=n ||
            quote.PopulationGain is {} estimate && m-n!=estimate)return null;
        string projection=quote.PopulationGain is {} gain?FormattableString.Invariant($"+{gain:G29} Population, "):"";
        string food=CityReadings.Growth(a) is decimal f && CityReadings.Growth(b) is decimal g &&
            a.LiveMeasures?.Growth?.Net==f && b.LiveMeasures?.Growth?.Net==g && a.GrowthNet==(float)f && b.GrowthNet==(float)g
            ? FormattableString.Invariant($" | Net food {f:G29} → {g:G29}/t"):"";
        return FormattableString.Invariant($"Population {n:G29} → {m:G29} | Influence {x:G29} → {y:G29}")+food+
            FormattableString.Invariant($" | Preview {projection}cost {price:G29} Influence | F{before.Meta.SandboxFrame} -> F{after.Meta.SandboxFrame} observed net changes.");
    }
}
