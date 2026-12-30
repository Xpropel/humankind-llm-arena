using HumankindArena.Contracts;

namespace HumankindArena.CliHost;

// The game's general action bit can be true even when the player's treasury
// cannot pay. Keep the actual flags, all currencies and the cooldown separate.
public sealed record CityActionQuote(string Costs,string Failure,string Detail,string TimedEffect,string Warning)
{
    public static bool Timed(string op)=>op is "procession" or "inquisition" or "banish" or "sacrifice";

    public static SettlementActionDto? For(SettlementCompleteState s,string op)=>op switch
    {
        "procession"=>s.ProcessionAction,
        "inquisition"=>s.InquisitionAction,
        "banish"=>s.BanishAction,
        "sacrifice"=>s.SacrificeAction,
        _=>null
    };

    public static CityActionQuote? Read(EmpireCompleteHumanView? v,SettlementCompleteState? s,string op)
    {
        if (s==null || !Timed(op))return null;
        var a=For(s,op);
        var other=s.SettlementActionSummaries?.FirstOrDefault(t=>t?.OperationName==op);
        if (a==null && other==null)return null;
        decimal? Amount(string unit, decimal? direct, decimal? summary)
        {
            if (direct.HasValue) return direct;
            if (summary.HasValue) return summary;
            string currency=a?.CurrencyType??other?.CurrencyType??"";
            if (!string.Equals(unit,currency,StringComparison.OrdinalIgnoreCase) &&
                !(unit=="Influence" && currency=="Culture")) return null;
            return ConstructionDuration.ObservedAmount(a?.CostExact, a?.Cost) ??
                ConstructionDuration.ObservedAmount(other?.CostExact, other?.Cost);
        }
        var money=Amount("Money", ConstructionDuration.ObservedAmount(a?.MoneyCostExact, a?.MoneyCost),
            ConstructionDuration.ObservedAmount(other?.MoneyCostExact, other?.MoneyCost));
        var pop=Amount("Population", ConstructionDuration.ObservedAmount(a?.PopulationCostExact, a?.PopulationCost),
            ConstructionDuration.ObservedAmount(other?.PopulationCostExact, other?.PopulationCost));
        var inf=Amount("Influence", ConstructionDuration.ObservedAmount(a?.InfluenceCostExact, a?.InfluenceCost),
            ConstructionDuration.ObservedAmount(other?.InfluenceCostExact, other?.InfluenceCost));
        var costs=new List<string>();
        if (money>0)costs.Add($"{money:0.###} Money");
        if (inf>0)costs.Add($"{inf:0.###} Influence");
        if (pop>0)costs.Add($"{pop:0.###} Population");
        int? cd=a?.RemainingCooldown ?? other?.RemainingCooldown;
        string code="",detail="";
        if (cd>0) {code="ActionNotReady";detail=$"cooldown {cd} turns";}
        else if (money > 0 && BalanceReading.Money(v?.Economy) is decimal funds && money > funds)
        {code="InsufficientMoney";detail=$"Treasury currently has `{funds:0.###}` Money";}
        else if (inf > 0 && BalanceReading.Influence(v?.Economy) is decimal influence && inf > influence)
        {code="InsufficientInfluence";detail=$"Influence stock is `{influence:0.###}`";}
        else if (pop > 0 && CityReadings.Population(s) < pop)
        {code="InsufficientPopulation";detail=$"City population is `{CityReadings.Text(CityReadings.Population(s))}`";}
        string status=a?.StatusDefinitionName??other?.StatusDefinitionName??"";
        string? statusTitle=string.IsNullOrWhiteSpace(status)?null:OfficialEnglishLocalization.ResolveOfficialTitle(status);
        string statusDisplay=!string.IsNullOrWhiteSpace(statusTitle) &&
            !string.Equals(statusTitle,status,StringComparison.OrdinalIgnoreCase) &&
            !statusTitle.StartsWith("Status_",StringComparison.OrdinalIgnoreCase)
            ? statusTitle.Trim()
            : status;
        var duration=a?.EffectDurationTurns;
        string effect=string.IsNullOrWhiteSpace(status)?"":$"Status=`{statusDisplay}`"+
            (a?.EffectIsPermanent==true ? " (Forever)" : duration switch { int.MaxValue => " (Forever)", 0 => " (engine duration 0)",
                > 0 => $" ({duration}t)", _ => " (duration unknown)" })+
            $" · inspect_definition(definitionType=\"status\", definitionName=\"{status}\")";
        string warning=a?.WarningFlags??other?.WarningFlags??"";
        if (string.IsNullOrWhiteSpace(warning) || warning is "None" or "0")warning="";
        if (costs.Count == 0)
        {
            if (money == 0 && inf == 0 && pop == 0) costs.Add("cost 0");
            else
            {
                if (money == 0) costs.Add("0 Money");
                if (inf == 0) costs.Add("0 Influence");
                if (pop == 0) costs.Add("0 Population");
            }
        }
        return new(costs.Count>0?string.Join(" + ",costs):"cost unavailable",code,detail,effect,warning);
    }

    public static bool Ready(EmpireCompleteHumanView v,SettlementCompleteState s,string op)=>
        For(s,op)?.IsAvailable==true && Read(v,s,op)?.Failure=="";
}
