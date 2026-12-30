using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator.Tools;

public sealed partial class SimulationOrderToolHandler
{
    // Own mine readback is allowed through fog. It says nothing about other occupants.
    // Called only from OwnInvestorReadings, after both sites and the receipt match.
    private static bool OwnFoggedDepositReadings(EmpireCompleteHumanView before,EmpireCompleteHumanView after,
        ResourceDepositDto first,ResourceDepositDto last,InvestmentQuoteDto quote,ulong city,
        string ledger,decimal produced,decimal increase,decimal accessDelta,decimal spent)
    {
        if(!PowerInvestorRules.Ready(before,quote) || !Version.TryParse(before.Meta.BridgeVersion,out var v) ||
           v<new Version(0,6,20) || before.Meta.SeatObservationSequence is not >0 ||
           before.Meta.SandboxFrame>=after.Meta.SandboxFrame || !after.Meta.IsAlive ||
           before.Meta.EmpireIndex<0 || before.Meta.NumberOfMajorEmpires!=after.Meta.NumberOfMajorEmpires ||
           before.Economy.FixedPointScale!=1000 || before.Economy.MoneyStockExact!=after.Economy.MoneyStockExact ||
           quote.InfluenceCostExact is not >0 || spent!=quote.InfluenceCostExact ||
           quote.InfluenceCost!=(float)spent || decimal.Truncate(spent*1000)!=spent*1000 ||
           quote.MoneyGain!=null || quote.MoneyGainExact!=null || quote.OwnerMoneyGain!=null || quote.OwnerMoneyGainExact!=null ||
           quote.TradeRoads!=null || quote.TradeRoadsExact!=null || quote.PatronageGain!=null || quote.PatronageGainExact!=null ||
           quote.LifetimeGain!=null || quote.LifetimeGainExact!=null ||
           produced<=0 || increase is <=0 or >=int.MaxValue || increase!=accessDelta ||
           first.ProvidedAccessCount!=increase || last.ProvidedAccessCount!=increase ||
           first.Column!=last.Column || first.Row!=last.Row || first.TileIndex!=last.TileIndex ||
           before.EraAndCulture.PowerInvestor.InfluenceCostExact!=spent || after.EraAndCulture.PowerInvestor.InfluenceCostExact!=spent ||
           before.EraAndCulture.PowerInvestor.InfluenceCost!=(float)spent || after.EraAndCulture.PowerInvestor.InfluenceCost!=(float)spent)
            return false;

        (int Center,int Main,int[] Links,(ulong Id,int Value)[] Parts)? Read(
            EmpireCompleteHumanView view,ResourceDepositDto deposit,bool built)
        {
            var towns=view.Settlements;
            var area=view.Map.ExploredTerritories.Single(t=>t.TerritoryIndex==deposit.TerritoryIndex);
            var home=towns.Single(t=>t.SettlementGuid==city);
            var meter=view.Economy.Resources.Single(r=>r.Name==ledger);
            if(area.IsOwnedByCity!=true || home.Status!="City" || home.TileIndex==deposit.TileIndex ||
               home.Column<0 || home.Row<0 || home.Column>=view.Meta.WorldWidth || home.Row>=view.Meta.WorldHeight ||
               home.TileIndex!=home.Column+(long)home.Row*view.Meta.WorldWidth ||
               towns.Any(t=>t.SettlementGuid==0 || t.AttachedTerritoryIndices==null ||
                   t!=home && (t.MainTerritoryIndex==deposit.TerritoryIndex || t.AttachedTerritoryIndices.Contains(deposit.TerritoryIndex)) ||
                   t.DepositDevelopmentOptions==null || t.DepositDevelopmentOptions.Any(q=>q==null)) ||
               towns.Select(t=>t.SettlementGuid).Distinct().Count()!=towns.Count ||
               home.AttachedTerritoryIndices is not {Count:>0} links || links.Any(i=>i<0) ||
               links.Distinct().Count()!=links.Count || !links.Contains(home.MainTerritoryIndex) || !links.Contains(deposit.TerritoryIndex) ||
               !deposit.ExtractorStateKnown || !deposit.IsStrategic || deposit.DepositState!="None" ||
               towns.SelectMany(t=>t.DepositDevelopmentOptions).Where(d=>d.TileIndex==deposit.TileIndex ||
                   d.DepositIndex==deposit.DepositIndex || d.Column==deposit.Column && d.Row==deposit.Row).Take(2).ToArray() is not [var option] ||
               !home.DepositDevelopmentOptions.Contains(option) || option.TileIndex!=deposit.TileIndex ||
               option.Column!=deposit.Column || option.Row!=deposit.Row || option.TerritoryIndex!=deposit.TerritoryIndex ||
               option.DepositIndex!=deposit.DepositIndex || option.AlreadyExtracted!=built || option.ExtractionUnlocked!=true ||
               option.IsStrategic!=true || option.NormalizedResourceId!=ledger || option.ResourceName!=deposit.ResourceName ||
               option.ExtractorDefinitionName!="Extension_Base_"+ledger ||
               built && !home.Districts.Any(d=>d.TileIndex==deposit.TileIndex && d.DefinitionName==option.ExtractorDefinitionName &&
                   d.ExtractorResourceName==ledger) ||
               meter.Receipt is not {} r || r.Cities<=0 || r.Outposts!=0 || r.Foreign!=0 || r.Spy!=0 || r.Leech!=0 ||
               r.UnlockedBonusAccess!=0 || r.GameDifficultyAccess!=0 || r.AccessesFromOutposts is not {Count:0} ||
               r.Cities!=meter.ProducedAccessCount || r.Cities!=meter.TotalAccessCountExact ||
               r.AccessesFromCities is not {Count:>0} cities ||
               cities.Any(x=>x is not {Frozen:false,LeechedResources:0,Value:>0,SettlementGuid:>0} ||
                   !towns.Any(t=>t.SettlementGuid==x.SettlementGuid && t.Status=="City")) ||
               cities.Sum(x=>(long)x.Value)!=r.Cities)return null;
            return (home.TileIndex,home.MainTerritoryIndex,links.Order().ToArray(),
                cities.Select(x=>(x.SettlementGuid,x.Value)).Order().ToArray());
        }
        return Read(before,first,false) is {} a && Read(after,last,true) is {} b &&
            a.Center==b.Center && a.Main==b.Main && a.Links.SequenceEqual(b.Links) &&
            a.Parts.Append((city,(int)increase)).Order().SequenceEqual(b.Parts);
    }
}
