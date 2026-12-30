using HumankindArena.Contracts;
using HumankindArena.CliHost;

namespace HumankindArena.Orchestrator.Tools;

public sealed partial class SimulationOrderToolHandler
{
    private static (OrderOutcomeKind Outcome,string Feedback) StopOperationEvidence(
        GameActionCommandDto cmd,GameActionResultDto ticket,EmpireCompleteHumanView before,EmpireCompleteHumanView after)
    {
        var wait=(OrderOutcomeKind.PendingOrUnverified,"Operation end unverified. Inspect the current formation before resubmitting.");
        if(after.UnavailableSections.Count!=0 || after.Meta.SandboxFrame<=before.Meta.SandboxFrame ||
            !ulong.TryParse(cmd.Parameters.GetValueOrDefault("armyGuid"),out var id) || id==0 ||
            !int.TryParse(cmd.Parameters.GetValueOrDefault("expectedOrigin"),out int tile) || tile<0)return wait;
        var a=before.Military.OwnArmies.Find(x=>x.ArmyGuid==id);
        var b=after.Military.OwnArmies.Find(x=>x.ArmyGuid==id);
        if(a==null || b==null || a.OwnerEmpireIndex!=before.Meta.EmpireIndex || b.OwnerEmpireIndex!=a.OwnerEmpireIndex ||
            a.TileIndex!=tile || b.TileIndex!=tile || a.State!=cmd.Parameters.GetValueOrDefault("expectedState") ||
            string.IsNullOrWhiteSpace(a.State) || a.State=="Idle" || b.State!="Idle" || b.OvertimeRemainingTurns>0)return wait;
        return a.State=="StealingTerritory" && ticket.OrderType=="OrderToggleArmyStealTerritoryAction"
            ? (OrderOutcomeKind.Applied,$"armyId={id} ended {a.State} at ({b.Column},{b.Row}). State=Idle.") : wait;
    }

    // A successful ticket alone cannot identify the affected city or territory.
    // Keep the target, costs and own roster tied to a later frame of this turn.
    private static (OrderOutcomeKind Outcome,string Feedback) AffinityEvidence(
        GameActionCommandDto cmd,GameActionResultDto ticket,EmpireCompleteHumanView before,EmpireCompleteHumanView after)
    {
        var wait=(OrderOutcomeKind.PendingOrUnverified,"The selected affinity target has no verified change yet. Check view_panel(tab=\"cultures\") before another order.");
        var ability=cmd.Parameters.GetValueOrDefault("ability")??"";
        var q=AffinityChoices.Selected(before,ability,cmd.Parameters);
        if(q==null || !AffinityChoices.Ready(q) || after.UnavailableSections.Count!=0 ||
            after.Meta.SandboxFrame<=before.Meta.SandboxFrame || !AffinityChoices.Scoped(after) ||
            after.EraAndCulture.AffinityTargets.Ability!=ability)return wait;
        var again=AffinityChoices.Selected(after,ability,cmd.Parameters);
        var old=before.Economy;
        var now=after.Economy;
        string reference=$"{AffinityChoices.Param(ability)}={q.TargetId}";
        string cooldown=again?.CooldownTurns is int turns && again.ToggledOn!=true?$" | CooldownRemaining={turns}t":"";
        (OrderOutcomeKind,string) Applied(string details)=>
            (OrderOutcomeKind.Applied,$"{ability} ({reference}) | {details}{cooldown}");
        if(ability==AffinityChoices.Expansionist)
        {
            if(ticket.OrderType!="OrderToggleArmyStealTerritoryAction")return wait;
            var a=before.Military.OwnArmies.Find(x=>x.ArmyGuid==q.TargetId);
            var b=after.Military.OwnArmies.Find(x=>x.ArmyGuid==q.TargetId);
            if(a==null || b==null || a.TileIndex!=b.TileIndex || a.OwnerEmpireIndex!=b.OwnerEmpireIndex ||
                a.State!=cmd.Parameters.GetValueOrDefault("expectedState") ||
                !int.TryParse(cmd.Parameters.GetValueOrDefault("expectedOrigin"),out var selected) || a.TileIndex!=selected ||
                (a.State=="StealingTerritory"?b.State!="Idle":b.State!="StealingTerritory"))return wait;
            string clock=ArmyActionTime.OwnAnnexation(after,b) is { } pin ? $" {pin.Display}." : "";
            return Applied($"Own formation at ({b.Column},{b.Row}) changed state {a.State} → {b.State}."+clock);
        }
        if(ability==AffinityChoices.Cultural)
        {
            // Another order can change both stocks in the same turn. Bind the quote,
            // original command and exact native response before using a balance delta.
            if(!BoundNativeChange(cmd,ticket,"OrderUseCulturalAffinity",before,after) ||
                !ConsistentNativeResult(ticket) || !IdentifiedObservation(before) ||
                cmd.Parameters.Count!=2 || q.CooldownTurns!=0 || again?.CooldownTurns is not >0 ||
                q.MoneyCost is not decimal price || price<0 || old==null || now==null ||
                old.FixedPointScale!=now.FixedPointScale)return wait;
            static bool Consistent(EconomyAndResourcesState x)=>
                BalanceReading.Consistent(x.MoneyStock,x.MoneyStockExact,x.MoneyStockRaw,x.FixedPointScale) &&
                BalanceReading.Consistent(x.InfluenceStock,x.InfluenceStockExact,x.InfluenceStockRaw,x.FixedPointScale);
            if(!Consistent(old) || !Consistent(now) ||
                BalanceReading.Money(old) is not decimal mb || BalanceReading.Money(now) is not decimal ma ||
                BalanceReading.Influence(old) is not decimal ib || BalanceReading.Influence(now) is not decimal ia)return wait;
            var firstCulture=before.Map.ExploredTerritories.Single(t=>t?.TerritoryIndex==(int)q.TargetId).DominantCultureEmpireIndex;
            var lastCulture=after.Map.ExploredTerritories.Single(t=>t?.TerritoryIndex==(int)q.TargetId).DominantCultureEmpireIndex;
            bool converted=firstCulture>=0 && firstCulture!=before.Meta.EmpireIndex && lastCulture==before.Meta.EmpireIndex;
            if(mb-ma!=price || !(ia>ib || converted))return wait;
            return Applied(FormattableString.Invariant($"Cultural Blitz | Influence {ib:G29} → {ia:G29} | Money {mb:G29} → {ma:G29} | QuotedMoneyCost={price:G29}")+
                CulturalActionGuide.Observation(before,after,q.TargetId));
        }
        if(ability==AffinityChoices.Farmer)
            return MigrationChange(cmd,ticket,before,after,q,again) is {} gain?Applied(gain):wait;
        var first=before.Settlements.Find(c=>c.SettlementGuid==q.TargetId);
        var last=after.Settlements.Find(c=>c.SettlementGuid==q.TargetId);
        if(first?.Status!="City" || last?.Status!="City" || again==null)return wait;
        string pop=$"Population {CityReadings.Text(CityReadings.Population(first))} → {CityReadings.Text(CityReadings.Population(last))}";
        if(ability==AffinityChoices.Militarist)
        {
            if(ticket.OrderType!="OrderRaiseSettlementReservistArmy")return wait;
            if(!(again.CooldownTurns>0))
                return (OrderOutcomeKind.PendingOrUnverified,$"{ability} ({reference}) levy unverified: CooldownNotActivated (CooldownTurns={again.CooldownTurns?.ToString()??"?"}).");
            if(q.PopulationCost is not decimal cost || cost<0)
                return (OrderOutcomeKind.PendingOrUnverified,$"{ability} ({reference}) levy unverified: quoted PopulationCost unavailable.");
            var popBefore=CityReadings.Population(first);
            var popAfter=CityReadings.Population(last);
            decimal? popSpent=popBefore-popAfter;
            if(popSpent!=cost)
                return (OrderOutcomeKind.PendingOrUnverified,$"{ability} ({reference}) levy unverified: PopulationDeltaMismatch (expected -{cost:0.###}, observed {popBefore?.ToString("0.###")??"?"} -> {popAfter?.ToString("0.###")??"?"}).");
            if(q.InfluenceCost>0 && !(BalanceReading.Influence(now)<BalanceReading.Influence(old)))
                return (OrderOutcomeKind.PendingOrUnverified,$"{ability} ({reference}) levy unverified: InfluenceCost={q.InfluenceCost:0.###} not reflected in stock.");
            if(q.MoneyCost>0 && !(BalanceReading.Money(now)<BalanceReading.Money(old)))
                return (OrderOutcomeKind.PendingOrUnverified,$"{ability} ({reference}) levy unverified: MoneyCost={q.MoneyCost:0.###} not reflected in stock.");
            var raised=after.Military.OwnArmies.Where(a=>a.ArmyGuid!=0 && a.OwnerEmpireIndex==before.Meta.EmpireIndex &&
                before.Military.OwnArmies.All(b=>b.ArmyGuid!=a.ArmyGuid)).Take(2).ToList();
            if(raised.Count!=1)
                return (OrderOutcomeKind.PendingOrUnverified,$"{ability} ({reference}) levy unverified: SpawnedArmyCount={raised.Count} (expected 1); {pop} (levyCost={cost:0.###}).");
            var unit=raised[0];
            decimal? str=unit.CombatStrengthExact ?? CityReadings.Value(null,unit.CombatStrength);
            return Applied($"Iron Reserves | {pop} (levyCost={cost:0.###}, delta=-{popSpent:0.###}) | New own armyId={unit.ArmyGuid} at ({unit.Column},{unit.Row}) with {unit.Units.Count} units (Str={CityReadings.Text(str)}).");
        }
        if(ability!=AffinityChoices.Builder && ability!=AffinityChoices.Scientist)return wait;
        bool science=ability==AffinityChoices.Scientist;
        if(!PlayerViewBoundary.SameFrameScope(before,after) ||
            before.Settlements.Count(c=>c?.SettlementGuid==q.TargetId)!=1 ||
            after.Settlements.Count(c=>c?.SettlementGuid==q.TargetId)!=1 ||
            ticket.OrderType!=(science?"OrderToggleScienceModeAt":"OrderToggleIndustryModeAt") ||
            q.ToggledOn==null || again.ToggledOn==null || q.ToggledOn==again.ToggledOn)return wait;
        if(ActionAvailabilityEvaluator.SupportsBridgeVersion(before,0,6,20) &&
            !BoundCityToggle(cmd,ticket,before,after,first,last,science,q.ToggledOn.Value,again.ToggledOn.Value))return wait;
        string cdPost = again.CooldownDuration is int cd ? $" | post-off cooldown {cd}t" : string.Empty;
        string mode = again.ToggledOn == true
            ? $"ON | remaining {again.ActiveTurnsRemaining?.ToString() ?? "?"}t | minimum lock left {again.MinActiveLockTurns?.ToString() ?? "?"}t{cdPost}"
            : $"OFF{cdPost}";
        string Pair(decimal? a, decimal? b) => $"{CityReadings.Text(a)} -> {CityReadings.Text(b)}";
        decimal? indBefore0 = CityReadings.Value(first.LiveMeasures?.ExactYields?.ProductionNetBeforeAffinityBonus, first.ProductionNetBeforeAffinityBonus);
        decimal? indBefore1 = CityReadings.Value(last.LiveMeasures?.ExactYields?.ProductionNetBeforeAffinityBonus, last.ProductionNetBeforeAffinityBonus);
        decimal? sciBefore0 = CityReadings.Value(first.LiveMeasures?.ExactYields?.ScienceNetBeforeAffinityBonus, first.ScienceNetBeforeAffinityBonus);
        decimal? sciBefore1 = CityReadings.Value(last.LiveMeasures?.ExactYields?.ScienceNetBeforeAffinityBonus, last.ScienceNetBeforeAffinityBonus);
        decimal? empSci0 = CityReadings.Value(old.ResearchNetExact, old.ResearchNet);
        decimal? empSci1 = CityReadings.Value(now.ResearchNetExact, now.ResearchNet);
        decimal? empMon0 = CityReadings.Value(old.MoneyNetExact, old.MoneyNet);
        decimal? empMon1 = CityReadings.Value(now.MoneyNetExact, now.MoneyNet);
        string interval=ObservedModeRates(before,after,first,last,science,q.ToggledOn.Value,again.ToggledOn.Value);
        string input=interval.Length>0
            ? $"Queue input {Pair(first.LiveMeasures!.ExactYields!.Industry,last.LiveMeasures!.ExactYields!.Industry)}"
            : "Queue input change unverified";
        return Applied(
            $"ModeState={mode} | City per turn: {input}, "+
            $"City Science {Pair(CityReadings.Science(first),CityReadings.Science(last))}, City Money {Pair(CityReadings.Money(first),CityReadings.Money(last))} | "+
            $"City modifiers by frame: Ind {CityReadings.Text(indBefore0)}->{CityReadings.Text(CityReadings.IndustryAfter(first))} then {CityReadings.Text(indBefore1)}->{CityReadings.Text(CityReadings.IndustryAfter(last))}, "+
            $"Sci {CityReadings.Text(sciBefore0)}->{CityReadings.Text(CityReadings.ScienceAfter(first))} then {CityReadings.Text(sciBefore1)}->{CityReadings.Text(CityReadings.ScienceAfter(last))} | "+
            $"Empire net/turn: Research {Pair(empSci0,empSci1)}, Money {Pair(empMon0,empMon1)}."+interval+
            " Use queue input for construction and empire net for the budget."+
            (interval.Length==0?"":ProductionState(before,after,first,last,science,q.ToggledOn.Value,again.ToggledOn.Value)));
    }
}
