using HumankindArena.Contracts;

namespace HumankindArena.CliHost;

public static class WorkforcePolicy
{
    public static string Name(SettlementCompleteState city,bool legacy=true)
    {
        if(WorkplaceRanks.Expert(city))return "Expert";
        if(!string.IsNullOrWhiteSpace(city.PopulationAssignmentPolicyName))return city.PopulationAssignmentPolicyName.Trim();
        return legacy?city.AssignmentPolicyName?.Trim()??"":"";
    }

    public static List<string>? Order(SettlementCompleteState city)=>
        !string.IsNullOrEmpty(Name(city)) && !WorkplaceRanks.Expert(city) && WorkplaceRanks.Complete(city)
            ?null:city.WorkplacePriorityOrder;

    public static string PolicyLine(SettlementCompleteState city)
    {
        string name=Name(city);
        string list=Order(city) is {Count:>0} order?string.Join(" > ",order):"unknown";
        if(WorkplaceRanks.Expert(city))return $"Policy Expert | Priority {list}";
        if(WorkplaceRanks.Complete(city)){
            var weights=string.Join(", ",city.Workplaces.OrderByDescending(x=>x.AssignmentPriority)
                .Select(x=>x.WorkplaceType+"="+x.AssignmentPriority));
            return $"Policy {name} | Preset weights {weights}. The saved expert list is inactive.";
        }
        string current=name.Length==0?"unknown":name;
        return $"Policy {current} | Stored order {list}. Active weights unavailable.";
    }

    public static string Allocation(SettlementCompleteState city)
    {
        if(city.Status!="City")return "";
        const string rules="A worker transfer moves the selected residents and keeps the policy. Normal growth fills openings. "+
            "Changing policy reassigns the whole workforce. Losing population or slots can also move workers.";
        string? next=NextOpening(city);
        if(next!=null)return rules+" With the same slots and assignments, the next new resident goes to "+next+".";
        if(WorkplaceRanks.Complete(city) && !WorkplaceRanks.Expert(city))
            return rules+" The preset selects an open job with the lowest occupied fraction minus its weight.";
        return rules;
    }

    // Under Expert the four distinct native weights are 3,2,1,0. Every
    // non-full workplace has a fill fraction in [0,1), so the first open
    // workplace strictly wins. Do not extrapolate past a change of capacity.
    public static string? NextOpening(SettlementCompleteState city)
    {
        if(!WorkplaceRanks.Expert(city) || CityReadings.Workforce(city.Workplaces) is not {} totals ||
            city.LiveMeasures?.ExactYields?.Population is not decimal pop || pop!=totals.Assigned ||
            city.LiveMeasures.ExactYields.PopulationLimit is not decimal limit || limit>=int.MaxValue ||
            limit<pop+1 || city.UiInputs?.AssignedPopulation!=totals.Assigned || totals.Vacancies==0 ||
            city.Workplaces.Any(x=>x.AssignedPopulation>x.MaxSlots))return null;
        return city.Workplaces.Where(x=>x.AssignedPopulation<x.MaxSlots)
            .OrderByDescending(x=>x.AssignmentPriority).Select(x=>x.WorkplaceType).FirstOrDefault();
    }

    public static string Receipt(SettlementCompleteState city)
    {
        if(!WorkplaceRanks.Complete(city))return "";
        string next=NextOpening(city) is string job?" If nothing else changes, one new resident would take "+job+".":"";
        return " Assignment after order | "+PolicyLine(city).TrimEnd('.')+"."+next;
    }
}
