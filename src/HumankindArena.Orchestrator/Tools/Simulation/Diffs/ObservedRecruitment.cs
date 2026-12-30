using System.Globalization;
using HumankindArena.Contracts;
using HumankindArena.CliHost;
namespace HumankindArena.Orchestrator.Tools;

public sealed partial class SimulationOrderToolHandler
{
    // This is a comparison of owner-visible rosters. The processor
    // proves the purchase, but does not name the new army or unit.
    private static string ObservedRecruitment(GameActionCommandDto cmd,GameActionResultDto ticket,
        EmpireCompleteHumanView before,EmpireCompleteHumanView after,SettlementCompleteState initial,SettlementCompleteState latest)
    {
        var m=before.Meta;var n=after.Meta;
        if(cmd.ActionType!="buyout_available_construction" || cmd.Parameters.Count!=3 ||
            ticket.ObservedBuyout is not {Project:null,TileIndex:null,PopulationInvested:null,MoneyPaidExact:>0m,
                CompletionMoneyPaidExact:null,InfluencePaidExact:0m,CompletionPopulationInvestedExact:>0m} proof ||
            ticket.PostOrderResponseValue!=1 || HasEngineFailureFlags(ticket) || !string.IsNullOrEmpty(ticket.FailureCode) ||
            !BoundNativeChange(cmd,ticket,"OrderBuyoutAvailableConstruction",before,after) ||
            !BuyoutPaymentGuard.Bound(cmd,proof) || m.BridgeVersion!="0.6.20" || !m.IsAlive || !n.IsAlive ||
            m.WorldSeed.HasValue || n.WorldSeed.HasValue || m.SeatObservationSequence is not >0 ||
            n.SeatObservationSequence is not >0 || m.SeatObservationSequence>=n.SeatObservationSequence ||
            m.CapturedAtUtc==default || m.CapturedAtUtc>=n.CapturedAtUtc || m.WorldWidth<=0 || m.WorldHeight<=0 ||
            n.WorldWidth!=m.WorldWidth || n.WorldHeight!=m.WorldHeight || m.EmpireIndex<0 ||
            !proof.DefinitionName.StartsWith("LandUnit_",StringComparison.Ordinal) ||
            cmd.Parameters.GetValueOrDefault("constructibleName")!=proof.DefinitionName ||
            cmd.Parameters.GetValueOrDefault("currency")!="Money" ||
            cmd.Parameters.GetValueOrDefault("settlementGuid")!=proof.SettlementGuid.ToString(CultureInfo.InvariantCulture) ||
            initial.AvailableConstructions?.Where(q=>q?.DefinitionName==proof.DefinitionName).Take(2).ToArray()
                is not [{Category:"Unit",IsPositionable:false,IsAvailable:true}])return "";
        int site=initial.TileIndex;
        if(site<0 || site>=(long)m.WorldWidth*m.WorldHeight || initial.Column!=site%m.WorldWidth || initial.Row!=site/m.WorldWidth ||
            latest.Column!=initial.Column || latest.Row!=initial.Row || latest.TileIndex!=site ||
            initial.ConstructionQueue is not {} prior || latest.ConstructionQueue is not {} next ||
            prior.Count!=next.Count || prior.Any(q=>q==null || q.ConstructionId==0 || q.ConstructionId==proof.ConstructionId) ||
            prior.Select(q=>q.ConstructionId).Distinct().Count()!=prior.Count)return "";
        for(int i=0;i<prior.Count;i++){
            var p=prior[i];var q=next[i];
            if(q==null || q.QueueIndex!=i || p.QueueIndex!=i || q.ConstructionId!=p.ConstructionId ||
                p.DefinitionName!=q.DefinitionName || p.Category!=q.Category || p.TargetTileIndex!=q.TargetTileIndex ||
                p.TargetColumn!=q.TargetColumn || p.TargetRow!=q.TargetRow)return "";
        }
        static bool Funds(EconomyAndResourcesState? e)=>e is {MoneyStockRaw:not null,MoneyStockExact:not null,
            InfluenceStockRaw:not null,InfluenceStockExact:not null,FixedPointScale:>0} &&
            BalanceReading.Consistent(e.MoneyStock,e.MoneyStockExact,e.MoneyStockRaw,e.FixedPointScale) &&
            BalanceReading.Consistent(e.InfluenceStock,e.InfluenceStockExact,e.InfluenceStockRaw,e.FixedPointScale);
        static int? Residents(SettlementCompleteState c)=>c.LiveMeasures?.ExactYields?.Population is decimal k &&
            k>=0 && k<=16777215 && decimal.Truncate(k)==k && (float)k==c.Population &&
            c.QueuedPopulation is int held && held>=0 && held<=k && c.LiveMeasures.QueuedPopulation==held &&
            c.LiveMeasures.InvestedPopulation==0?(int)k:null;
        // A direct purchase can recruit the same type as an outstanding queue item.
        // Compare the full queue by construction ID and only subtract an unchanged reservation.
        if(initial.QueuedPopulation is not int reserved || latest.QueuedPopulation!=reserved ||
            reserved>0 && (prior.Count==0 || initial.ObservedConstructionQueueLength!=prior.Count ||
                latest.ObservedConstructionQueueLength!=next.Count || !prior.Any(q=>q.Category=="Unit")))return "";
        if(!Funds(before.Economy) || !Funds(after.Economy) || before.Economy.FixedPointScale!=after.Economy.FixedPointScale ||
            before.Economy.InfluenceStockExact!=after.Economy.InfluenceStockExact ||
            !BuyoutPaymentGuard.Settled(before.Economy.MoneyStockExact,after.Economy.MoneyStockExact,proof.MoneyPaidExact) ||
            Residents(initial) is not int left || Residents(latest) is not int right ||
            left-right!=proof.CompletionPopulationInvestedExact)return "";
        static bool Complete(EmpireCompleteHumanView v){
            if(v.Military?.OwnArmies is not {} list || v.Map?.ExploredHexTiles is not {} cells || cells.Any(h=>h==null) ||
                list.Any(a=>a==null || a.ArmyGuid==0 || a.OwnerEmpireIndex!=v.Meta.EmpireIndex ||
                    a.OwnCondition?.OwnRosterVerified!=true || a.Units==null || a.Units.Count!=a.UnitsTotalCount ||
                    a.Units.Any(u=>u==null || u.UnitGuid is not >0 || string.IsNullOrWhiteSpace(u.DefinitionName))))return false;
            var units=list.SelectMany(a=>a.Units).Select(u=>u.UnitGuid).ToArray();
            return list.Select(a=>a.ArmyGuid).Distinct().Count()==list.Count && units.Distinct().Count()==units.Length;
        }
        if(!Complete(before) || !Complete(after))return "";
        var a0=before.Military.OwnArmies;var a1=after.Military.OwnArmies;
        var old=a0.ToDictionary(a=>a.ArmyGuid);
        var sameIds=a1.Count==a0.Count && a1.All(a=>old.ContainsKey(a.ArmyGuid));
        bool Marked(EmpireCompleteHumanView v,ulong marker)=>v.Map.ExploredHexTiles
            .Count(h=>h.TileIndex==site || (marker!=0 && h.VisibleArmyGuid==marker))==1 &&
            FieldIdentity.Visible(v,site)?.VisibleArmyGuid==marker;
        var onSite=a0.Where(a=>a.TileIndex==site).ToArray();
        if(onSite.Length>1)return "";
        ulong previousMarker=onSite.Length==0?0:onSite[0].ArmyGuid;
        if(!Marked(before,previousMarker))return "";
        var origin=onSite.SingleOrDefault();
        bool SameMembers(ArmyCompleteState army)=>old.TryGetValue(army.ArmyGuid,out var priorArmy) &&
            priorArmy.Units.Count==army.Units.Count && priorArmy.Units.Select(u=>(u.UnitGuid,u.DefinitionName)).ToHashSet()
                .SetEquals(army.Units.Select(u=>(u.UnitGuid,u.DefinitionName)));
        // Payment may be visible before the roster synchronizes, including on
        // a stationary frame. Ask for a fresh view only if we lack a new unit.
        if(sameIds && a1.All(SameMembers) && a1.All(a=>a.TileIndex==old[a.ArmyGuid].TileIndex) &&
            Marked(after,previousMarker))return UnconfirmedRoster;

        if(a1.Where(a=>a.TileIndex==site).Take(2).ToArray() is not [var formation] ||
            formation.Column!=initial.Column || formation.Row!=initial.Row ||
            formation.OwnCondition is not {IsLockedByBattle:false,HasGoToAction:false} ||
            !Marked(after,formation.ArmyGuid) || a1.Any(a=>a.ArmyGuid!=formation.ArmyGuid && !SameMembers(a)))return "";
        bool joining=origin!=null;
        if(origin!=null){
            if(!sameIds || origin.ArmyGuid!=formation.ArmyGuid || origin.Units.Count==0 ||
                origin.Column!=formation.Column || origin.Row!=formation.Row ||
                origin.OwnCondition is not {IsLockedByBattle:false,HasGoToAction:false} ||
                formation.Units.Count!=origin.Units.Count+1 ||
                !origin.Units.Select(u=>(u.UnitGuid,u.DefinitionName)).ToHashSet()
                    .IsSubsetOf(formation.Units.Select(u=>(u.UnitGuid,u.DefinitionName))))return "";
        }else if(a1.Count!=old.Count+1 || old.ContainsKey(formation.ArmyGuid) || formation.Units.Count!=1 ||
            before.Map.ExploredHexTiles.Any(h=>h.VisibleArmyGuid==formation.ArmyGuid))return "";
        var existing=a0.SelectMany(a=>a.Units).Select(u=>u.UnitGuid).ToHashSet();
        if(formation.Units.Where(u=>!existing.Contains(u.UnitGuid)).Take(2).ToArray() is not [var unit] ||
            unit.DefinitionName!=proof.DefinitionName || a1.Any(a=>a.ArmyGuid==unit.UnitGuid) ||
            existing.Contains(formation.ArmyGuid) ||
            unit.MovementRatioExact is not decimal ratio || ratio<0 || ratio>1 || unit.MovementRatio!=(float)ratio)return "";
        string label=joining?"Added to existing own formation":"New own formation";
        return $"\n{label} armyId={formation.ArmyGuid} at ({formation.Column},{formation.Row}) | "+
            $"unitId={unit.UnitGuid} {unit.DefinitionName} | Movement ratio {ratio.ToString("G29",CultureInfo.InvariantCulture)} | "+
            $"Observed population {left} -> {right}." + (reserved==0 ? "" :
                $" Queue reserved {reserved} at both observations. Unreserved population {left-reserved} -> {right-reserved}.");
    }
}