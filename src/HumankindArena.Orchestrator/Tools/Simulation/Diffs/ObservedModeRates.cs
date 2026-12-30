using System.Globalization;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator.Tools;

public sealed partial class SimulationOrderToolHandler
{
    // Only in an already verified mode transition. Quote the two player
    // production flags separately from the actual production income.
    internal static string ProductionState(EmpireCompleteHumanView before,EmpireCompleteHumanView after,
        SettlementCompleteState first,SettlementCompleteState last,bool science,bool wasOn,bool isOn)
    {
        if(!science || first==null || last==null || first.MoneyModeActive || last.MoneyModeActive ||
            first.IsAbleToProduce==last.IsAbleToProduce || first.IsAbleToProduce==wasOn || last.IsAbleToProduce==isOn ||
            before?.Meta is not {IsAlive:true,WorldSeed:null,BridgeVersion:"0.6.20",SeatObservationSequence:>0} ||
            after?.Meta is not {IsAlive:true,WorldSeed:null,SeatObservationSequence:>0} ||
            first.ConstructionQueue==null || last.ConstructionQueue==null ||
            first.ObservedConstructionQueueLength!=first.ConstructionQueue.Count ||
            last.ObservedConstructionQueueLength!=last.ConstructionQueue.Count ||
            ObservedModeRates(before,after,first,last,science,wasOn,isOn).Length==0)return "";
        string state(bool flag)=>flag?"enabled":"disabled";
        return $" City production for {first.SettlementGuid}: {state(first.IsAbleToProduce)} at F{before.Meta.SandboxFrame} -> "+
            $"{state(last.IsAbleToProduce)} at F{after.Meta.SandboxFrame}. Check the current queue menu for new entries.";
    }

    // This is an observed interval. Other turn activity can also affect the empire's
    // net rates. Derive neither a conversion percentage nor a future total from it.
    internal static string ObservedModeRates(EmpireCompleteHumanView before,EmpireCompleteHumanView after,
        SettlementCompleteState first,SettlementCompleteState last,bool science,bool wasOn,bool isOn)
    {
        if(!PlayerViewBoundary.SameFrameScope(before,after) || !IdentifiedObservation(before) ||
            !PlayerViewBoundary.SupportsLiveOrders(before.Meta.BridgeVersion) ||
            before.Meta.BridgeVersion!=after.Meta.BridgeVersion || before.Meta.Turn<=0 ||
            before.Meta.SandboxFrame>=after.Meta.SandboxFrame || before.Meta.CapturedAtUtc==default ||
            before.Meta.CapturedAtUtc>=after.Meta.CapturedAtUtc || before.UnavailableSections is not {Count:0} ||
            after.UnavailableSections is not {Count:0} || wasOn==isOn ||
            before.Meta.SeatObservationSequence.HasValue!=after.Meta.SeatObservationSequence.HasValue ||
            before.Meta.SeatObservationSequence is <=0 || before.Meta.SeatObservationSequence>=after.Meta.SeatObservationSequence ||
            first?.SettlementGuid is not >0 || first.SettlementGuid!=last?.SettlementGuid ||
            first.TileIndex!=last.TileIndex || first.Column!=last.Column || first.Row!=last.Row ||
            first.MainTerritoryIndex!=last.MainTerritoryIndex || !Bound(before,first,wasOn) || !Bound(after,last,isOn))return "";
        static decimal? Number(decimal? value)=>value is >int.MinValue and <int.MaxValue ? value:null;
        // ProductionNetAfterAffinityBonuses still holds the modifier
        // result during ScienceMode. The AI snapshot publishes the actual
        // building rate in ProductionNet, sourced from ComputeProductionIncome.
        var production=QueueReading(last)-QueueReading(first);
        var research=Number(after.Economy?.ResearchNetExact)-Number(before.Economy?.ResearchNetExact);
        var money=Number(after.Economy?.MoneyNetExact)-Number(before.Economy?.MoneyNetExact);
        if(production==null || research==null || money==null)return "";
        string Amount(decimal n)=>n.ToString("+0.############################;-0.############################;0",CultureInfo.InvariantCulture);
        return $" Observed rates F{before.Meta.SandboxFrame} -> F{after.Meta.SandboxFrame} | city queue Industry {Amount(production.Value)} | "+
            $"empire Research {Amount(research.Value)}, Money {Amount(money.Value)} per turn. These are net changes across the whole interval.";

        static decimal? QueueReading(SettlementCompleteState city)
        {
            decimal? adjusted=Number(city.LiveMeasures?.ProductionNetAfterAffinityBonusesExact);
            decimal? queue=Number(city.LiveMeasures?.ExactYields?.Industry);
            if(!adjusted.HasValue || !queue.HasValue || queue!=(city.ScienceModeActive?0m:adjusted.Value))return null;
            return queue;
        }

        bool Bound(EmpireCompleteHumanView view,SettlementCompleteState city,bool state)
        {
            if(city.Status!="City" || view.Settlements?.Where(c=>c?.SettlementGuid==city.SettlementGuid).Take(2).ToArray()
                is not [var own] || !ReferenceEquals(own,city) || !AffinityChoices.Scoped(view))return false;
            var modes=view.EraAndCulture.AffinityTargets;
            return modes.Ability==(science?AffinityChoices.Scientist:AffinityChoices.Builder) &&
                modes.Targets.SingleOrDefault(x=>x.TargetId==city.SettlementGuid)?.ToggledOn==state &&
                (science?city.ScienceModeActive==state && !city.IndustryModeActive:
                    city.IndustryModeActive==state && !city.ScienceModeActive);
        }
    }
}
