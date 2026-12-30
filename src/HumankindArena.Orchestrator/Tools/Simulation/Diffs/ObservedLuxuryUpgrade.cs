using System.Globalization;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator.Tools;

public sealed partial class SimulationOrderToolHandler
{
    // Optional identity line after payment confirmation. The existing extractor
    // must remain the same visible district. Do not infer extra supply or fame.
    private static string ObservedLuxuryUpgrade(GameActionCommandDto cmd,GameActionResultDto ticket,
        EmpireCompleteHumanView before,EmpireCompleteHumanView after,SettlementCompleteState old,SettlementCompleteState now)
    {
        const string basic="Extension_Base_Luxury",prefix="Extension_Wondrous_",order="OrderBuyoutAvailableConstruction";
        if(cmd.ActionType!="buyout_available_construction" || cmd.Parameters is not {Count:4} p ||
           ticket.ObservedBuyout is not {OrderType:order,Project:null,ConstructionId:>0,SettlementGuid:>0,
               DefinitionName:string name,TileIndex:int tile,Completed:true,HasBeenBoughtOut:true,FailureFlags:"None",
               OrderCurrencyType:"Money",HasBeenBuyWith:"Money",MoneyPaidExact:>0m,InfluencePaidExact:0m,
               CompletionMoneyPaidExact:null,CompletionPopulationInvestedExact:null,PopulationInvested:null} paid ||
           !name.StartsWith(prefix,StringComparison.Ordinal) || !ConsistentNativeResult(ticket) ||
           !BoundNativeChange(cmd,ticket,order,before,after) || !BuyoutPaymentGuard.Bound(cmd,paid) ||
           cmd.ActionId!=paid.ActionId || p.GetValueOrDefault("currency")!="Money" || p.GetValueOrDefault("constructibleName")!=name ||
           p.GetValueOrDefault("settlementGuid")!=paid.SettlementGuid.ToString(CultureInfo.InvariantCulture) ||
           p.GetValueOrDefault("tileIndex")!=tile.ToString(CultureInfo.InvariantCulture) ||
           before.Meta is not {BridgeVersion:"0.6.20",WorldWidth:>0,WorldHeight:>0,EmpireGuid:>0,SeatObservationSequence:>0} m ||
           (long)m.WorldWidth*m.WorldHeight>int.MaxValue || m.CapturedAtUtc==default || m.CapturedAtUtc>=after.Meta.CapturedAtUtc ||
           after.Meta.SeatObservationSequence is not long next || next<=m.SeatObservationSequence || m.EmpireGuid!=after.Meta.EmpireGuid ||
           !HasCompleteBuyoutView(before,paid.SettlementGuid,out var initial,out _) || !ReferenceEquals(old,initial) ||
           !HasCompleteBuyoutView(after,paid.SettlementGuid,out var latest,out _) || !ReferenceEquals(now,latest) ||
           old.TileIndex!=now.TileIndex || old.MainTerritoryIndex!=now.MainTerritoryIndex ||
           old.AvailableConstructions?.Any(a=>a==null)!=false ||
           old.AvailableConstructions.Where(a=>name.Equals(a.DefinitionName,StringComparison.OrdinalIgnoreCase)).Take(2).ToArray()
               is not [{Category:"ExtensionDistrict",IsAvailable:true,IsSharedParticipation:false,IsPositionable:true,
                        FailureFlags:"None",FullFailureFlags:"None",ProviderEmpireIndex:-1,CanAffordMoneyBuyout:true,
                        IsWondrous:true,ExtractResource:true,ExtractorPoiConstraint:"Authorized",MoneyInstantExact:0m,
                        RequiredResources:[{IsStrategic:false,MinimalLevelAccess:float minimum} need],
                        ValidPlacementTilesTruncated:false,ValidPlacementTiles:{} tiles} offer] ||
           now.AvailableConstructions?.Any(a=>a==null || name.Equals(a.DefinitionName,StringComparison.OrdinalIgnoreCase))!=false ||
           offer.DefinitionName!=name || offer.CanBeBoughtOutWithMoney==false || offer.OrderMoneyBuyoutExact!=paid.MoneyPaidExact ||
           offer.BuyoutMoneyExact!=paid.MoneyPaidExact || offer.ValidPlacementTilesTotalCount!=tiles.Count ||
           tiles.Any(t=>t==null || !At(t.TileIndex,t.Column,t.Row,m)) || tiles.Select(t=>t.TileIndex).Distinct().Count()!=tiles.Count ||
           tiles.Where(t=>t.TileIndex==tile).Take(2).ToArray() is not [{OverbuiltDistrictDefinitionName:null} chosen] ||
           chosen.Showable==false || chosen.TerritoryIndex<0)return "";
        string key=name[prefix.Length..];
        if(key.Length!=10 || !key.StartsWith("Resource",StringComparison.Ordinal) || !key[8..].All(char.IsAsciiDigit) ||
           !(minimum>0 && minimum<int.MaxValue) || minimum!=(int)minimum || need.OptimalLevelAccess!=minimum)return "";
        string ledger="Luxury"+key[8..];
        if(need.ResourceName!=key || need.ResourceDefinitionName!=ledger || offer.ExtractorResourceName!=ledger)return "";
        static bool At(int i,int x,int y,TurnMetaAndVictoryState m)=>i>=0 && i<(long)m.WorldWidth*m.WorldHeight &&
            x==i%m.WorldWidth && y==i/m.WorldWidth;
        bool Here(int i,int x,int y)=>i==tile || x==chosen.Column && y==chosen.Row;
        (ulong Id,int Deposit,decimal Produced,decimal Total)? End(EmpireCompleteHumanView v,SettlementCompleteState city,bool upgraded)
        {
            string def=upgraded?name:basic;
            if(v.Meta is not {IsAlive:true,WorldSeed:null,Turn:>0,EmpireIndex:>=0} t || t.EmpireIndex>=t.NumberOfMajorEmpires ||
               t.GameId!=paid.GameId || t.LoadId!=paid.LoadId || t.Turn!=paid.Turn || t.EmpireIndex!=paid.ViewerEmpireIndex ||
               string.IsNullOrWhiteSpace(t.GameId) || string.IsNullOrWhiteSpace(t.LoadId) ||
               city is not {CityFlags:"None",Status:"City",IsAbleToProduce:true} || !At(city.TileIndex,city.Column,city.Row,m) ||
               city.AttachedTerritoryIndices?.Count(a=>a==chosen.TerritoryIndex)!=1 ||
               !RouteDisclosure.CurrentCell(v,tile) ||
               FieldIdentity.Visible(v,tile) is not {VisibleDistrictGuid:ulong guid,ResourceDepositIndex:>=0} hex ||
               guid==0 || hex.ResourceDepositName!=key || hex.TerritoryIndex!=chosen.TerritoryIndex || hex.DistrictName!=def ||
               v.Map.ExploredHexTiles.Count(x=>Here(x.TileIndex,x.Column,x.Row) || x.VisibleDistrictGuid==guid ||
                   x.ResourceDepositIndex==hex.ResourceDepositIndex)!=1 ||
               v.Map.ExploredTerritories?.Where(l=>l?.TerritoryIndex==hex.TerritoryIndex).Take(2).ToArray() is not [var land] ||
               land.OwnerEmpireIndex!=t.EmpireIndex || land.IsOwnedByCity!=true || land.SettlementStatus!="City" ||
               land.SettlementGuid!=city.SettlementGuid || land.SettlementCenterTileIndex!=city.TileIndex ||
               v.Settlements.Count(s=>s.TileIndex==city.TileIndex)!=1 ||
               v.Settlements.Any(s=>Here(s.TileIndex,s.Column,s.Row)||s.Districts==null||s.Districts.Any(d=>d==null)) ||
               v.Settlements.SelectMany(s=>s.Districts).Count(d=>d.DistrictGuid==guid || Here(d.TileIndex,d.Column,d.Row))!=1 ||
               city.Districts.Where(d=>d.DistrictGuid==guid).Take(2).ToArray() is not
                  [{DistrictType:"Extension",ConstructibleType:"ExtensionDistrict",Status:"None",InactiveFlags:"None",ExtractResource:true} district] ||
               district.TileIndex!=tile || district.Column!=chosen.Column || district.Row!=chosen.Row ||
               district.DefinitionName!=def || district.IsWondrous!=upgraded ||
               (upgraded ? district.ExtractorPoiConstraint!="Authorized" || district.ExtractorResourceName!=ledger :
                   district.ExtractorPoiConstraint!="AnyLuxuryDeposit" || district.ExtractorResourceName!=null) ||
               city.DepositDevelopmentOptions?.Where(d=>d==null || Here(d.TileIndex,d.Column,d.Row) ||
                   d.DepositIndex==hex.ResourceDepositIndex).Take(2).ToArray() is not
                  [{IsStrategic:false,AlreadyExtracted:true,ExtractorDefinitionName:basic} deposit] ||
               deposit.DepositIndex!=hex.ResourceDepositIndex || deposit.ResourceName!=key || deposit.NormalizedResourceId!=ledger ||
               deposit.TileIndex!=tile || deposit.Column!=chosen.Column || deposit.Row!=chosen.Row ||
               deposit.TerritoryIndex!=chosen.TerritoryIndex ||
               v.Economy?.Resources?.Where(r=>r==null || r.Name==ledger || r.MapResourceName==key || r.WondrousDefinitionName==name)
                   .Take(2).ToArray() is not [{IsStrategic:false,HaveGodAccess:false,ProducedAccessCount:decimal prod,
                       TotalAccessCountExact:decimal total} good] || !ResourceLedger.Visible(v,good) || ResourceLedger.Access(good)!=total ||
               good.MapResourceName!=key || good.Name!=ledger || good.WondrousDefinitionName!=name || prod<=0 ||
               total<(int)minimum || decimal.Round(total,3)!=total || decimal.Round(prod,3)!=prod)return null;
            return (guid,hex.ResourceDepositIndex,prod,total);
        }
        static bool Account(EconomyAndResourcesState? e)=>e is {FixedPointScale:>0,MoneyStockRaw:not null,
            InfluenceStockRaw:not null,MoneyStockExact:not null,InfluenceStockExact:not null} &&
            BalanceReading.Consistent(e.MoneyStock,e.MoneyStockExact,e.MoneyStockRaw,e.FixedPointScale) &&
            BalanceReading.Consistent(e.InfluenceStock,e.InfluenceStockExact,e.InfluenceStockRaw,e.FixedPointScale);
        if(!Account(before.Economy) || !Account(after.Economy) || before.Economy.FixedPointScale!=after.Economy.FixedPointScale ||
           after.Economy.MoneyStockExact<0 || !BuyoutPaymentGuard.Settled(before.Economy.MoneyStockExact,after.Economy.MoneyStockExact,paid.MoneyPaidExact) ||
           before.Economy.InfluenceStockExact!=after.Economy.InfluenceStockExact || End(before,old,false) is not {} prior ||
           End(after,now,true) is not {} result || prior!=result)return "";
        var left=old.ConstructionQueue;var right=now.ConstructionQueue;
        if(left.Count!=old.ObservedConstructionQueueLength || right.Count!=now.ObservedConstructionQueueLength ||
           left.Count!=right.Count || left.Select(q=>q.ConstructionId).Distinct().Count()!=left.Count)return "";
        for(int i=0;i<left.Count;i++){
            var a=left[i];var b=right[i];
            if(a.QueueIndex!=i || b.QueueIndex!=i || a.ConstructionId==0 || a.ConstructionId==paid.ConstructionId ||
               a.ConstructionId!=b.ConstructionId || string.IsNullOrWhiteSpace(a.DefinitionName) ||
               a.DefinitionName!=b.DefinitionName || a.Category!=b.Category || a.TargetTileIndex==tile ||
               a.TargetTileIndex!=b.TargetTileIndex || a.TargetColumn!=b.TargetColumn || a.TargetRow!=b.TargetRow ||
               (a.TargetTileIndex==-1 ? a.TargetColumn!=-1 || a.TargetRow!=-1 : !At(a.TargetTileIndex,a.TargetColumn,a.TargetRow,m)))return "";
        }
        return FormattableString.Invariant($"District ({chosen.Column},{chosen.Row}) | Direct constructionId={paid.ConstructionId} districtId={result.Id} | Upgraded {basic} -> {name} | {key} produced access {prior.Produced:G29} -> {result.Produced:G29}, total access {prior.Total:G29} -> {result.Total:G29}");
    }
}
