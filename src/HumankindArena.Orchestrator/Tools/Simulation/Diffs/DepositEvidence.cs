using HumankindArena.Contracts;
using HumankindArena.CliHost;

namespace HumankindArena.Orchestrator.Tools;

public sealed partial class SimulationOrderToolHandler
{
    // Only the merchant's own new strategic facility. No site capacity is treated as active access.
    private static string OwnInvestorReadings(GameActionCommandDto cmd,GameActionResultDto ticket,InvestmentQuoteDto quote,
        ResourceDepositDto site,EmpireCompleteHumanView before,EmpireCompleteHumanView after)
    {
        var a=before.Meta;var b=after.Meta;
        if(quote.Outcome!="BuildExtractorForMe" || quote.OwnerEmpireIndex!=a.EmpireIndex ||
            ticket.IsTimeout || ticket.PostOrderResponse!="Valid" || ticket.PostOrderResponseValue!=1 ||
            ticket.OrderResponse!="Valid" || !string.IsNullOrEmpty(ticket.FailureCode) || ticket.EngineFailureFlags is {Count:>0} ||
            string.IsNullOrWhiteSpace(cmd.ActionId) || cmd.ActionId!=ticket.ActionId ||
            cmd.ActionType!="invest_resource_deposit" || ticket.ActionType!=cmd.ActionType ||
            !a.IsAlive || !b.IsAlive || a.EmpireGuid==0 || a.EmpireGuid!=b.EmpireGuid || a.Turn<=0 ||
            string.IsNullOrWhiteSpace(a.GameId) || string.IsNullOrWhiteSpace(a.LoadId) ||
            a.WorldSeed!=null || b.WorldSeed!=null || a.BridgeVersion!=b.BridgeVersion ||
            !PlayerViewBoundary.SupportsLiveOrders(a.BridgeVersion) || a.SandboxFrame<0 ||
            a.SeatObservationSequence is not >0 || !(b.SeatObservationSequence>a.SeatObservationSequence) ||
            a.CapturedAtUtc==default || b.CapturedAtUtc<=a.CapturedAtUtc || a.WorldWidth<=0 || a.WorldHeight<=0 ||
            a.NumberOfMajorEmpires!=b.NumberOfMajorEmpires || a.NumberOfMajorEmpires<=a.EmpireIndex ||
            before.Economy?.FixedPointScale is not int scale || scale<=0 || after.Economy?.FixedPointScale!=scale ||
            site.ResourceName is not {Length:10} code || !code.StartsWith("Resource",StringComparison.Ordinal) ||
            !code[8..].All(char.IsAsciiDigit) || PowerInvestorRules.Deposit(before,site.TileIndex) is not {} prior ||
            prior.TerritoryIndex!=site.TerritoryIndex || site.TerritoryIndex<0)return "";
        if(before.Map?.ExploredHexTiles is not {} beforeTiles)return "";
        bool fogged=beforeTiles.Any(h=>h?.TileIndex==prior.TileIndex && h.VisibilityState=="ExploredFogged");
        string name="Strategic"+code[8..];
        bool Exact(decimal? n,float? f,int? raw)=>raw is >=0 and <int.MaxValue && n==raw.Value/(decimal)scale && f==(float)n;
        bool Value(decimal? n)=>n is >=0 && n<int.MaxValue/(decimal)scale && n*scale==decimal.Truncate(n.Value*scale);
        (ulong City,ulong? Id,decimal Influence,decimal Produced,decimal Total,ulong? CampSlot,int Center,
            string? Definition,(ulong Place,int Amount)[]? PriorCities)? Read(EmpireCompleteHumanView v,ResourceDepositDto d,bool built)
        {
            var e=v.Economy;
            if(d.DepositIndex!=site.DepositIndex || d.OwnerEmpireIndex!=a.EmpireIndex || d.ResourceName!=code ||
                d.IsRansacked!=false || d.HasExtractor!=built || !Exact(e.InfluenceStockExact,e.InfluenceStock,e.InfluenceStockRaw) ||
                !Exact(e.MoneyStockExact,e.MoneyStock,e.MoneyStockRaw) || v.Map?.HexTilesIncluded!=true ||
                v.Map.ExploredHexTiles==null || v.Map.ExploredHexTiles.Any(h=>h==null) ||
                v.Map.ExploredHexTiles.Where(h=>h.TileIndex==d.TileIndex || h.ResourceDepositIndex==d.DepositIndex ||
                    h.Column==d.Column && h.Row==d.Row).Take(2).ToArray() is not [var h] ||
                h.TileIndex!=d.TileIndex || h.VisibilityState!=(fogged && !built?"ExploredFogged":"LiveVisible") || h.Column!=d.Column || h.Row!=d.Row ||
                h.ResourceDepositIndex!=d.DepositIndex || h.ResourceDepositName!=code || h.TerritoryIndex!=d.TerritoryIndex ||
                v.Map.ExploredTerritories==null || v.Map.ExploredTerritories.Any(t=>t==null) ||
                v.Map.ExploredTerritories.Where(t=>t.TerritoryIndex==d.TerritoryIndex).Take(2).ToArray() is not [var area] ||
                v.Map.ExploredTerritories.Where(t=>t.ExploredResourceDeposits!=null)
                    .SelectMany(t=>t.ExploredResourceDeposits).Count(t=>t!=null && (t.TileIndex==d.TileIndex ||
                        t.DepositIndex==d.DepositIndex || t.Column==d.Column && t.Row==d.Row))!=1 ||
                area.SettlementGuid==0 || area.OwnerEmpireIndex!=a.EmpireIndex || area.SettlementStatus is not ("City" or "Camp") ||
                v.Settlements==null || v.Settlements.Any(s=>s?.Districts==null || s.Districts.Any(t=>t==null)) ||
                v.Settlements.Where(s=>s.SettlementGuid==area.SettlementGuid).Take(2).ToArray() is not [var home] ||
                home.Status!=area.SettlementStatus || home.TileIndex!=area.SettlementCenterTileIndex ||
                e.Resources==null || e.Resources.Any(u=>u==null) ||
                e.Resources.Where(u=>string.Equals(u.Name,name,StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(u.MapResourceName,code,StringComparison.OrdinalIgnoreCase)).Take(2).ToArray() is not [var row] ||
                row.Name!=name || row.MapResourceName!=code || !row.HasAppeared || !row.IsDiscovered || !row.IsStrategic ||
                row.HaveGodAccess!=false || row.IsExtractionUnlocked!=true || !Value(row.ProducedAccessCount) ||
                row.TotalAccessCountExact is not decimal total || !Value(total) || row.TotalAccessCount!=(float)total)return null;
            var hits=v.Settlements.SelectMany(s=>s.Districts).Where(t=>t.TileIndex==d.TileIndex ||
                t.Column==d.Column && t.Row==d.Row || t.DistrictGuid==h.VisibleDistrictGuid).Take(2).ToArray();
            bool camp=home.Status=="Camp";
            if(built ? h.VisibleDistrictGuid is not >0 || hits is not [var made] || made.DistrictGuid!=h.VisibleDistrictGuid ||
                !home.Districts.Contains(made) || made.TileIndex!=d.TileIndex || made.Column!=d.Column || made.Row!=d.Row ||
                made.ExtractResource!=true || made.InactiveFlags!="None" || string.IsNullOrWhiteSpace(made.DefinitionName) ||
                made.ExtractorResourceName is {Length:>0} on && on!=code && on!=name ||
                made.DefinitionName!=h.DistrictName || v.Map.ExploredHexTiles.Count(t=>t.VisibleDistrictGuid==made.DistrictGuid)!=1
                : h.VisibleDistrictGuid!=null || h.DistrictName!="" || !camp && hits.Length!=0)return null;
            (ulong Place,int Amount)[]? cities=null;string? definition=null;
            if(camp){
                if(area.IsOwnedByCity!=false || hits.Length>1 ||
                    CampInvestorSources(v,home,d,row,built,hits.SingleOrDefault(),name) is not {} current)return null;
                cities=current;
                definition=home.DepositDevelopmentOptions.Single(x=>x.TileIndex==d.TileIndex).ExtractorDefinitionName;
            }
            return (home.SettlementGuid,h.VisibleDistrictGuid,e.InfluenceStockExact!.Value,
                row.ProducedAccessCount!.Value,total,camp?hits.SingleOrDefault()?.DistrictGuid:null,home.TileIndex,definition,cities);
        }
        if(Read(before,prior,false) is not {} l || Read(after,site,true) is not {} r || l.City!=r.City || l.Id!=null || r.Id is not >0 ||
            (l.PriorCities==null)!=(r.PriorCities==null) || !l.CampSlot.HasValue &&
            before.Settlements.SelectMany(s=>s.Districts).Any(d=>d.DistrictGuid==r.Id) ||
            beforeTiles.Any(h=>h?.VisibleDistrictGuid==r.Id))return "";
        string label=FormattableString.Invariant($" Own city {r.City}, extractor {r.Id}.");
        string count="";
        if(fogged){
            if(l.PriorCities!=null || r.PriorCities!=null || l.Center!=r.Center ||
               !OwnFoggedDepositReadings(before,after,prior,site,quote,r.City,name,l.Produced,
                   r.Produced-l.Produced,r.Total-l.Total,l.Influence-r.Influence) ||
               (count=CityInvestorAfterUse(before,after)).Length==0)return "";
            label=FormattableString.Invariant($" At F{a.SandboxFrame} the tile was fogged. Your deposit showed no extractor.")+label;
        }
        else if(r.CampSlot.HasValue){
            bool added=!l.CampSlot.HasValue;
            if((added?!AddedCampExtractor(before,after,r.City,r.Id.Value,name,r.Definition):l.CampSlot!=r.Id) ||
               r.CampSlot!=r.Id || l.Center!=r.Center || l.Definition!=r.Definition ||
               l.PriorCities==null || r.PriorCities==null || !l.PriorCities.SequenceEqual(r.PriorCities) ||
               !PowerInvestorRules.Ready(before,quote) || quote.InfluenceCostExact is not decimal cost || cost<=0 ||
               quote.MoneyGain!=null || quote.MoneyGainExact!=null || quote.OwnerMoneyGain!=null || quote.OwnerMoneyGainExact!=null ||
               quote.TradeRoads!=null || quote.TradeRoadsExact!=null || quote.PatronageGain!=null || quote.PatronageGainExact!=null ||
               quote.LifetimeGain!=null || quote.LifetimeGainExact!=null ||
               l.Influence-r.Influence!=cost || before.Economy.MoneyStockExact!=after.Economy.MoneyStockExact ||
               prior.ProvidedAccessCount!=site.ProvidedAccessCount || r.Produced-l.Produced!=site.ProvidedAccessCount ||
               r.Total-l.Total!=site.ProvidedAccessCount || before.EraAndCulture.PowerInvestor.StockExact is not decimal stock ||
               stock<=0 || stock!=before.EraAndCulture.PowerInvestor.ThresholdExact ||
               after.EraAndCulture.PowerInvestor is not {StockExact:0,FailureFlags:"ActionNotReady",Deposits:{Count:0}} meter ||
               meter.ThresholdExact!=stock || meter.InfluenceCostExact!=cost)return "";
            if(added){
                label=FormattableString.Invariant($" Own camp {r.City}, extractor {r.Id} now listed. Camp source 0->{site.ProvidedAccessCount}.");
                count=CampTerritoryReading(before,after,name,l.Produced,r.Produced);
            }else label=FormattableString.Invariant($" Own camp {r.City}, district {r.Id} changed from Exploitation to extractor. Camp source 0->{site.ProvidedAccessCount}.");
        }
        else if (quote.InfluenceCostExact is decimal price && price>0 && l.Influence-r.Influence==price &&
            before.Economy.MoneyStockExact==after.Economy.MoneyStockExact && r.Produced>l.Produced &&
            r.Produced-l.Produced==r.Total-l.Total)
            count=CityInvestorAfterUse(before,after);
        return label+FormattableString.Invariant($" Net readings F{a.SandboxFrame}->F{b.SandboxFrame}. ")+
            FormattableString.Invariant($"Influence stock {l.Influence:G29}->{r.Influence:G29}. {name} produced access {l.Produced:G29}->{r.Produced:G29}, total access {l.Total:G29}->{r.Total:G29}.")+count;
    }

    // Only the verified city-build path calls this. A global readiness flag belongs
    // to the returned player frame; it predicts neither the next turn nor cooldown length.
    private static string CityInvestorAfterUse(EmpireCompleteHumanView before,EmpireCompleteHumanView after)
    {
        if (!PlayerViewBoundary.SameFrameScope(before,after) || !PowerInvestorRules.Scoped(before) ||
            !PowerInvestorRules.Scoped(after) || before.UnavailableSections?.Count!=0 || after.UnavailableSections?.Count!=0 ||
            before.Meta.SandboxFrame<0 || after.Meta.SandboxFrame<=before.Meta.SandboxFrame ||
            before.Meta.SeatObservationSequence is not >0 || !(after.Meta.SeatObservationSequence>before.Meta.SeatObservationSequence) ||
            before.Meta.CapturedAtUtc==default || after.Meta.CapturedAtUtc<=before.Meta.CapturedAtUtc ||
            before.EraAndCulture.AffinityOrientation!="Merchant" || after.EraAndCulture.AffinityOrientation!="Merchant" ||
            before.EraAndCulture.PowerInvestor is not {FailureFlags:"None",CompletedInvestments:>=0,Deposits:{Count:>0},
                StockExact:>0m,ThresholdExact:>0m} a ||
            after.EraAndCulture.PowerInvestor is not {FailureFlags:"ActionNotReady",Deposits:{Count:0},StockExact:0m,Stock:0f} b ||
            (long?)a.CompletedInvestments+1!=b.CompletedInvestments || a.StockExact!=a.ThresholdExact ||
            a.Stock!=(float)a.StockExact.Value || a.Threshold!=(float)a.ThresholdExact.Value ||
            b.ThresholdExact!=a.ThresholdExact || b.Threshold!=a.Threshold ||
            before.Economy?.FixedPointScale is not int scale || scale<=0 || scale!=after.Economy?.FixedPointScale ||
            a.ThresholdExact>=int.MaxValue/(decimal)scale || decimal.Truncate(a.ThresholdExact.Value*scale)!=a.ThresholdExact.Value*scale)return "";
        return FormattableString.Invariant($" F{after.Meta.SandboxFrame} Power Investor meter 0/{a.ThresholdExact:G29} (ActionNotReady). No tile is ready. Recheck before investing again.");
    }

    // The district list can be capped. Prove a new entry in the visible
    // camp roster, never when a GUID was allocated.
    private static bool AddedCampExtractor(EmpireCompleteHumanView before,EmpireCompleteHumanView after,
        ulong camp,ulong id,string ledger,string? definition)
    {
        var old=before.Settlements.Single(t=>t.SettlementGuid==camp);
        var now=after.Settlements.Single(t=>t.SettlementGuid==camp);
        if(old.Status!="Camp" || now.Status!="Camp" || id==0 || definition!="Extension_Base_"+ledger ||
           old.ExtensionDistrictsCount is <=0 or int.MaxValue || now.ExtensionDistrictsCount!=old.ExtensionDistrictsCount+1 ||
           now.Districts.Count!=old.Districts.Count+1)return false;
        var m=before.Meta;
        foreach(var home in new[]{old,now}){
            var ids=new HashSet<ulong>();var tiles=new HashSet<int>();
            foreach(var row in home.Districts){
                if(row.DistrictGuid==0 || !ids.Add(row.DistrictGuid) || !tiles.Add(row.TileIndex) ||
                   string.IsNullOrWhiteSpace(row.DefinitionName) || row.Column<0 || row.Column>=m.WorldWidth ||
                   row.Row<0 || row.Row>=m.WorldHeight || row.TileIndex!=(long)row.Row*m.WorldWidth+row.Column)return false;
            }
        }
        foreach(var prior in old.Districts)
            if(prior.DistrictGuid==id || now.Districts.FirstOrDefault(d=>d.DistrictGuid==prior.DistrictGuid) is not {} current ||
               prior.TileIndex!=current.TileIndex || prior.DefinitionName!=current.DefinitionName ||
               prior.ExtractResource!=current.ExtractResource)return false;
        return true;
    }

    // The territory counter and the production ledger are different readings.
    private static string CampTerritoryReading(EmpireCompleteHumanView before,EmpireCompleteHumanView after,
        string name,decimal first,decimal last)
    {
        var a=before.Economy.Resources.Single(r=>r.Name==name);
        var b=after.Economy.Resources.Single(r=>r.Name==name);
        return a.ExtractedInOwnTerritories is int count && a.DepositsInOwnTerritories is int units &&
            count>=0 && count==first && count<last && last<=units && units<int.MaxValue &&
            b.ExtractedInOwnTerritories==count && b.DepositsInOwnTerritories==units
            ?FormattableString.Invariant($" Separate AI territory reading {count}/{units} access units."):"";
    }

    // The own district roster may retain its ID when an Exploitation becomes
    // an extractor. Compare the visible per-site receipts without collapsing
    // two equal contributions from the same city.
    private static (ulong Place,int Amount)[]? CampInvestorSources(EmpireCompleteHumanView v,
        SettlementCompleteState home,ResourceDepositDto d,EmpireResourceStateDto row,bool built,
        DistrictCompleteState? slot,string ledger)
    {
        if(home.Column<0 || home.Row<0 || home.Column>=v.Meta.WorldWidth || home.Row>=v.Meta.WorldHeight ||
           home.TileIndex!=home.Column+(long)home.Row*v.Meta.WorldWidth || home.TileIndex==d.TileIndex ||
           home.MainTerritoryIndex!=d.TerritoryIndex || home.AttachedTerritoryIndices is not {Count:>0} links ||
           links.Any(x=>x<0) || links.Distinct().Count()!=links.Count || !links.Contains(d.TerritoryIndex) ||
           v.Settlements.Any(t=>t!=home && t.AttachedTerritoryIndices?.Contains(d.TerritoryIndex)==true) ||
           !d.IsStrategic || !d.ExtractorStateKnown || d.DepositState!="None" || d.ProvidedAccessCount is not >0 ||
           (slot==null?built:slot.DistrictGuid==0 || slot.TileIndex!=d.TileIndex || slot.Column!=d.Column || slot.Row!=d.Row ||
           slot.InactiveFlags!="None" || !home.Districts.Contains(slot) ||
           v.Settlements.SelectMany(s=>s.Districts).Count(x=>x.DistrictGuid==slot.DistrictGuid)!=1 ||
           (built ? slot.ExtractResource!=true || slot.ExtractorResourceName!=ledger || slot.DefinitionName=="Exploitation" :
            slot.DefinitionName!="Exploitation" || slot.ExtractResource.HasValue || slot.ExtractorResourceName!=null)) ||
           v.Settlements.Any(t=>t.DepositDevelopmentOptions==null || t.DepositDevelopmentOptions.Any(q=>q==null)) ||
           v.Settlements.SelectMany(t=>t.DepositDevelopmentOptions).Where(q=>q.TileIndex==d.TileIndex ||
               q.DepositIndex==d.DepositIndex || q.Column==d.Column && q.Row==d.Row).Take(2).ToArray() is not [var option] ||
           !home.DepositDevelopmentOptions.Contains(option) || option.TileIndex!=d.TileIndex || option.Column!=d.Column ||
           option.Row!=d.Row || option.TerritoryIndex!=d.TerritoryIndex || option.DepositIndex!=d.DepositIndex ||
           option.AlreadyExtracted!=built || option.ExtractionUnlocked!=true || option.IsStrategic!=true ||
           option.NormalizedResourceId!=ledger || option.ResourceName!=d.ResourceName ||
           string.IsNullOrWhiteSpace(option.ExtractorDefinitionName) || built && option.ExtractorDefinitionName!=slot?.DefinitionName ||
           row.Receipt is not {} r || r.Cities<=0 || r.Outposts!=(built?d.ProvidedAccessCount.Value:0) ||
           r.Foreign!=0 || r.Spy!=0 || r.Leech!=0 || r.UnlockedBonusAccess!=0 || r.GameDifficultyAccess!=0 ||
           row.ProducedAccessCount!=(long)r.Cities+r.Outposts || row.ProducedAccessCount!=row.TotalAccessCountExact ||
           r.AccessesFromCities is not {Count:>0} cities || r.AccessesFromOutposts==null)return null;
        bool Valid(SettlementResourceSourceDto line)=>line is {Frozen:false,LeechedResources:0,Value:>0,SettlementGuid:>0};
        if(cities.Any(line=>!Valid(line) || line.SettlementGuid==home.SettlementGuid ||
              v.Settlements.Where(t=>t.SettlementGuid==line.SettlementGuid).Take(2).ToArray() is not [var town] ||
              town.Status!="City") || cities.Sum(x=>(long)x.Value)!=r.Cities ||
           (!built?r.AccessesFromOutposts.Count!=0:r.AccessesFromOutposts.ToArray() is not [var post] ||
              !Valid(post) || post.SettlementGuid!=home.SettlementGuid || post.Value!=r.Outposts))return null;
        return cities.Select(x=>(x.SettlementGuid,x.Value)).OrderBy(x=>x.SettlementGuid).ThenBy(x=>x.Value).ToArray();
    }

    private static (OrderOutcomeKind Outcome,string Feedback) DepositEvidence(GameActionCommandDto cmd,GameActionResultDto ticket,
        EmpireCompleteHumanView before,EmpireCompleteHumanView after)
    {
        if (!ticket.Succeeded)return (OrderOutcomeKind.Failed,FormatHardFailure(cmd,ticket));
        var wait=(OrderOutcomeKind.PendingOrUnverified,"The selected deposit has no matching receipt yet. Check the tile and your affinity before another order.");
        if (after.Meta.SandboxFrame<=before.Meta.SandboxFrame || before.UnavailableSections?.Count!=0 ||
            after.UnavailableSections?.Count!=0)return wait;
        var q=PowerInvestorRules.Match(before,cmd.Parameters);
        if (q==null || !PlayerViewBoundary.SameFrameScope(before,after) || !PowerInvestorRules.Scoped(after))return wait;
        bool build=PowerInvestorRules.Builds(q.Outcome);
        if (ticket.OrderType!=(build?"OrderResourceDepositInvestmentBuyout":"OrderResourceDepositInvestment"))return wait;
        var current=PowerInvestorRules.Deposit(after,q.TileIndex);
        var state=after.EraAndCulture.PowerInvestor;
        if (current==null || current.DepositIndex!=q.DepositIndex || current.OwnerEmpireIndex!=q.OwnerEmpireIndex ||
            current.ResourceName!=q.Resource || before.EraAndCulture?.PowerInvestor?.CompletedInvestments is not int oldUses ||
            state.CompletedInvestments is not int newUses || oldUses<0 || (long)newUses-oldUses!=1 ||
            !current.ExtractorStateKnown || current.HasExtractor != true)return wait;
        var a=before.Meta;var b=after.Meta;
        // Modern receipts bind to one confirmed ticket and two successive observations of the same seat.
        if (a.BridgeVersion!=b.BridgeVersion || Version.TryParse(a.BridgeVersion,out var version) &&
            version>=new Version(0,6,20) && (!IdentifiedObservation(before) || !a.IsAlive || !b.IsAlive ||
                a.EmpireGuid==0 || a.EmpireGuid!=b.EmpireGuid || a.NumberOfMajorEmpires!=b.NumberOfMajorEmpires ||
                a.SeatObservationSequence is not >0 || !(b.SeatObservationSequence>a.SeatObservationSequence) ||
                a.CapturedAtUtc==default || b.CapturedAtUtc<=a.CapturedAtUtc || ticket.IsTimeout ||
                ticket.OrderResponse!="Valid" || ticket.PostOrderResponse!="Valid" || !ConsistentNativeResult(ticket) ||
                string.IsNullOrWhiteSpace(cmd.ActionId) || ticket.ActionId!=cmd.ActionId || ticket.ActionType!=cmd.ActionType ||
                cmd.Parameters.Count!=4 || current.TerritoryIndex<0 ||
                PowerInvestorRules.Deposit(before,q.TileIndex)?.TerritoryIndex!=current.TerritoryIndex))return wait;
        string effect=build?"Extractor now visible":"Investment in existing extractor recorded";
        if (build && current.OwnerEmpireIndex==after.Meta.EmpireIndex &&
            (after.Map?.HexTilesIncluded!=true ||
             after.Map.ExploredHexTiles?.Where(h=>h?.TileIndex==current.TileIndex).Take(2).ToArray() is not [var cell] ||
             cell.VisibilityState!="LiveVisible" || cell.VisibleDistrictGuid is not >0 ||
             cell.ResourceDepositIndex!=current.DepositIndex || cell.ResourceDepositName!=current.ResourceName ||
             cell.TerritoryIndex!=current.TerritoryIndex || cell.Column!=current.Column || cell.Row!=current.Row))
            effect="Own deposit now reports an extractor";
        var moneyBefore=DiplomacyNumbers.Read(before.Economy?.MoneyStockExact,before.Economy?.MoneyStock,true);
        var moneyAfter=DiplomacyNumbers.Read(after.Economy?.MoneyStockExact,after.Economy?.MoneyStock,true);
        string change=(moneyAfter-moneyBefore)?.ToString("G29",System.Globalization.CultureInfo.InvariantCulture) ?? "unknown";
        return (OrderOutcomeKind.Applied,$"{effect} at ({current.Column},{current.Row}) · {q.Outcome} · "+
            $"use #{newUses} · quoted {DiplomacyNumbers.Amount(q.InfluenceCostExact,q.InfluenceCost)} Influence"+
            $"{InvestmentPanel.Benefits(q)}. Observed net Money change {change}."+
            OwnInvestorReadings(cmd,ticket,q,current,before,after));
    }
}
