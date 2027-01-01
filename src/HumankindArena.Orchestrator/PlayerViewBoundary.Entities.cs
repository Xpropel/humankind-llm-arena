using HumankindArena.Contracts;
using HumankindArena.CliHost;

namespace HumankindArena.Orchestrator;

internal static partial class PlayerViewBoundary
{
    // Even in a friendly province a neighbor or the renderer's own resource
    // modifiers may be secret. Check the response independently of the Bridge.
    private static bool BaseYieldMatches(FimsDto? raw,FimsDto? cell) =>
        raw==null || cell!=null && raw.Food==cell.Food && raw.Industry==cell.Industry &&
            raw.Science==cell.Science && raw.Money==cell.Money && raw.Influence==cell.Influence &&
            raw.Faith==cell.Faith && raw.Stability==cell.Stability && raw.Pollution==cell.Pollution &&
            raw.StealthDetection==cell.StealthDetection;

    // EvaluateDistrictPlacementInternal writes ResourceDefinition.Name (Strategic02).
    // A map cell carries ResourceType (ResourceNN). The suffixes need not match.
    private static bool PlacementDepositMatches(string? name,HexTileCompleteState tile,EmpireCompleteHumanView? view)
    {
        if (string.IsNullOrEmpty(name) || tile.ResourceDepositName==name)return true;
        if (string.IsNullOrEmpty(tile.ResourceDepositName) || tile.ResourceDepositIndex<0 ||
            view?.Economy?.Resources==null)return false;
        var matches=view.Economy.Resources.Where(r=>ResourceLedger.Visible(view,r) &&
            (r.Name==name || r.MapResourceName==tile.ResourceDepositName)).Take(2).ToList();
        return matches.Count==1 && matches[0].Name==name && matches[0].MapResourceName==tile.ResourceDepositName;
    }

    // A real-time source row must also be an explored tile of the same own city.
    // Exact terrain equality prevents unfiltered POIs or a renderer modifier from entering the response.
    private static bool SafePlacementTerrain(DistrictPlacementOptionDto t,HexTileCompleteState origin,
        IReadOnlyDictionary<int,HexTileCompleteState> explored,EmpireCompleteHumanView? view,Dictionary<int,ulong>? cities)
    {
        var rows=t.ExploitationTiles;
        bool modern=t.ExploitationRuleFims!=null || rows?.Any(x=>x?.RawTerrain!=null ||
            x?.CurrentExploitFims!=null || x?.Providers!=null)==true;
        if(!modern)return true;
        if(view?.Meta==null || view.Meta.EmpireIndex<0 || view.Map?.ExploredTerritories==null ||
            rows==null || t.ExploitationGain!=null || origin.TileIndex!=t.TileIndex)return false;
        ulong? City(int territory)
        {
            if(cities!=null)return territory>=0 && cities.TryGetValue(territory,out var id) && id!=0 ? id : null;
            var zones=view.Map.ExploredTerritories.Where(z=>z!=null && z.TerritoryIndex==territory).Take(2).ToArray();
            return territory>=0 && zones.Length==1 && zones[0].OwnerEmpireIndex==view.Meta.EmpireIndex &&
                zones[0].SettlementGuid!=0 ? zones[0].SettlementGuid : null;
        }
        var city=City(origin.TerritoryIndex);
        bool SameSite(int at)=>at>=0 && explored.TryGetValue(at,out var cell) && ExploredSite(cell) &&
            cell.TileIndex==at && City(cell.TerritoryIndex)==city;
        bool Mask(EngineFlags? mask)=>mask?.EnumType=="FIMSFlags" && FormationButtonChecks.SafeFlags([mask]);
        if(!city.HasValue || t.ExploitationRuleFims!=null && !Mask(t.ExploitationRuleFims))return false;
        var tiles=new HashSet<int>();
        foreach(var r in rows)
        {
            if(r==null || !tiles.Add(r.TileIndex) || !SameSite(r.TileIndex) || r.RawTerrain==null ||
                !BaseYieldMatches(r.RawTerrain,explored[r.TileIndex].BaseFims) ||
                r.TerrainGains!=null || r.PreviousTerrainGains!=null)return false;
            if(!r.HasExploitationDistrict)
            {
                if(r.CurrentExploitFims!=null || r.Providers!=null)return false;
                continue;
            }
            if(!Mask(r.CurrentExploitFims) || r.Providers==null)return false;
            var providers=new HashSet<int>();
            foreach(var p in r.Providers)
                if(p?.TileIndex is not int at || !providers.Add(at) || !SameSite(at) ||
                    !Mask(p.ExploitedFims))return false;
        }
        return true;
    }

    internal static bool SafePlacementComponents(DistrictPlacementOptionDto t, HexTileCompleteState tile,
        IReadOnlyDictionary<int,HexTileCompleteState> explored,EmpireCompleteHumanView? view=null) =>
        PlacementComponents(t,tile,explored,view,null);
    private static bool PlacementComponents(DistrictPlacementOptionDto t, HexTileCompleteState tile,
        IReadOnlyDictionary<int,HexTileCompleteState> explored,EmpireCompleteHumanView? view,Dictionary<int,ulong>? cities) =>
        BaseYieldMatches(t.RawTileFims,tile.BaseFims) && SafePlacementTerrain(t,tile,explored,view,cities) &&
        t.OverallFims==null && t.SettlementGain==null &&
        t.FimsTier==null && t.PreviousFimsOnTile==null &&
        t.FimsOnTile==null && t.OverallLosses==null && t.OverallGains==null &&
        t.RelocationLoss==null && t.BreakdownEmpireGain==null && t.BreakdownSettlementGain==null &&
        (t.NativeExistingSiteFims==null || t.NativeNetDelta!=null) &&
        (!t.HasExactEngineBreakdown ||
         (t.BreakdownRequestStatus=="Completed" && t.BreakdownDistrictGain!=null)) &&
        ((t.SynergyOnDistrictGain==null && t.SynergyOnNeighbourGain==null) ||
         (t.BreakdownRequestStatus=="Completed" && t.BreakdownDistrictGain!=null)) &&
        (t.ExploitationTiles==null ||
         t.ExploitationTiles.All(c=>c!=null && explored.TryGetValue(c.TileIndex,out var expHex) && ExploredSite(expHex))) &&
        (t.ExploitationGain==null || t.ExploitationTiles!=null) &&
        PlacementDepositMatches(t.BonusResource,tile,view) &&
        (t.Synergies==null || t.Synergies.All(l=>l!=null && explored.TryGetValue(l.TileIndex,out var neighbor) &&
            neighbor.VisibilityState=="LiveVisible"));

    // Candidate rows can carry terrain yields and precise coordinates outside the map.
    // An omitted coordinate must not reappear in the total or in the truncation indicator.
    internal static bool HasSafeCityPlacements(EmpireCompleteHumanView view)
    {
        var own = view.Map.ExploredTerritories.Where(t => t.OwnerEmpireIndex == view.Meta.EmpireIndex)
            .ToLookup(t => t.SettlementGuid, t => t.TerritoryIndex);
        var live = view.Map.ExploredHexTiles.Where(ExploredSite).ToDictionary(t => t.TileIndex);
        if(view.Settlements.Count==0)return true;
        bool supported=SupportsLiveOrders(view.Meta.BridgeVersion);
        bool current=Version.TryParse(view.Meta.BridgeVersion,out var build) && build>=new Version(0,6,20);
        // Page-local only. A second row, even foreign or identical, disqualifies the territory for terrain evidence.
        var cities=new Dictionary<int,ulong>();
        foreach(var t in view.Map.ExploredTerritories)
            if(!cities.TryAdd(t.TerritoryIndex,t.OwnerEmpireIndex==view.Meta.EmpireIndex?t.SettlementGuid:0UL))
                cities[t.TerritoryIndex]=0;
        var sizes=new Dictionary<int,int>();
        foreach (var h in live.Values)
            sizes[h.TerritoryIndex] = sizes.TryGetValue(h.TerritoryIndex, out int count) ? count + 1 : 1;
        foreach (var s in view.Settlements)
        {
            var territories = own[s.SettlementGuid].ToHashSet();
            int max = 0;
            foreach (int territory in territories) if (sizes.TryGetValue(territory, out int size)) max += size;
            if (supported)
                foreach(var d in s.DepositDevelopmentOptions)
                    if (d==null || !live.TryGetValue(d.TileIndex,out var site) || !territories.Contains(site.TerritoryIndex) ||
                        d.Column!=site.Column || d.Row!=site.Row || d.TerritoryIndex!=site.TerritoryIndex ||
                        d.DepositIndex<0 || d.DepositIndex!=site.ResourceDepositIndex || string.IsNullOrEmpty(d.ResourceName) ||
                        d.ResourceName!=site.ResourceDepositName)return false;
            foreach (var ac in s.AvailableConstructions)
            {
                var rows = ac.ValidPlacementTiles;
                int? total = ac.ValidPlacementTilesTotalCount;
                if (supported && ac.IsArtificialWonder==true &&
                    (total>=0 || rows?.Count>0) && !EmpirePlacementSelection(view,s.SettlementGuid,ac.DefinitionName))
                    return false;
                if (rows==null || total < -1 || total>max) return false;
                if (current && (ac.ValidPlacementTilesLimit.HasValue || total<0))return false;
                if (total is not >=0)
                {
                    // Pre-0.6.20 archives used -1 with a false truncation flag for missing placement data.
                    if (rows.Count!=0 || ac.ValidPlacementTilesTruncated==true || ac.ValidPlacementTilesLimit>=0 ||
                        !string.IsNullOrWhiteSpace(ac.ValidPlacementTileOrder) ||
                        current && ac.ValidPlacementTilesTruncated.HasValue)return false;
                    continue;
                }
                if (rows.Count>total || (current || ac.ValidPlacementTilesTruncated.HasValue || rows.Count<total) &&
                    ac.ValidPlacementTilesTruncated!=(rows.Count<total) ||
                    current && (rows.Count!=total || ac.ValidPlacementTileOrder!="EngineTerritoryOrder"))return false;
                if (rows.Count == 0) continue;
                var seen = new HashSet<int>();
                foreach (var t in rows)
                    if (t == null || !seen.Add(t.TileIndex) || !live.TryGetValue(t.TileIndex, out var h) ||
                        t.Column != h.Column || t.Row != h.Row || h.TerritoryIndex != t.TerritoryIndex ||
                        !territories.Contains(h.TerritoryIndex) || supported &&
                            !PlacementComponents(t,h,live,view,cities)) return false;
            }
        }
        return true;
    }

    // A territory-level record can carry current information even if its corresponding
    // map cell is correctly blank. Reject such records before any compact prompt or menu.
    private static bool HasSafeTerritoryObservations(EmpireCompleteHumanView view, HashSet<int> explored, HashSet<int> visible)
    {
        int viewer = view.Meta.EmpireIndex;
        var appeared = LiveMapDatabase.BuildAppearedResourceSet(view);
        var deposits=new Dictionary<int,HexTileCompleteState>();
        bool current=SupportsLiveOrders(view.Meta.BridgeVersion);
        if(current)
        {
            var ids=new HashSet<int>();
            foreach(var cell in view.Map.ExploredHexTiles)
            {
                if(cell.ResourceDepositIndex<0 && string.IsNullOrEmpty(cell.ResourceDepositName))
                {
                    if(cell.PoiName?.StartsWith("POI_ResourceDeposit",StringComparison.OrdinalIgnoreCase)==true ||
                        cell.LandmarkName?.StartsWith("POI_ResourceDeposit",StringComparison.OrdinalIgnoreCase)==true)
                        return false;
                    continue;
                }
                if(cell.ResourceDepositIndex<0 || !ids.Add(cell.ResourceDepositIndex) ||
                    !LiveMapDatabase.IsBoundMapResource(cell.ResourceDepositName,appeared) ||
                    !deposits.TryAdd(cell.TileIndex,cell))return false;
            }
        }
        bool requiresCenter = Version.TryParse(view.Meta.BridgeVersion, out var version) && version >= new Version(0, 6, 14);
        bool bindsStage = version != null && version >= new Version(0, 6, 20);
        foreach (var territory in view.Map.ExploredTerritories)
        {
            if (SupportsLiveOrders(view.Meta.BridgeVersion))
            {
                if (territory.OwnerEmpireIndex is int owner &&
                    (owner < -1 || (owner == -1 ? territory.Claimed == true :
                        territory.Claimed == false || !ViewerMapProjection.KnowsOwner(view, owner)))) return false;
                if (!(territory.OwnerEmpireIndex >= 0) && (territory.SettlementGuid != 0 ||
                    !string.IsNullOrEmpty(territory.SettlementName) || territory.SettlementCenterTileIndex >= 0))
                    return false;
            }
            bool owned = territory.OwnerEmpireIndex == viewer;
            if (!owned)
            {
                // A known border or visible administrative district alone cannot disclose
                // a foreign settlement's stage. An unnamed settlement can still be in sight.
                if (bindsStage && !string.IsNullOrEmpty(territory.SettlementStatus) &&
                    (territory.Claimed != true || !(territory.OwnerEmpireIndex >= 0) ||
                     territory.SettlementGuid == 0 || territory.SettlementCenterTileIndex < 0)) return false;
                if (territory.AdminCenterTileIndex >= 0 && !visible.Contains(territory.AdminCenterTileIndex)) return false;
                if ((territory.SettlementCenterTileIndex >= 0 || (requiresCenter &&
                    (territory.SettlementGuid != 0 || !string.IsNullOrEmpty(territory.SettlementName)))) &&
                    !visible.Contains(territory.SettlementCenterTileIndex)) return false;
            }
            foreach (var deposit in territory.ExploredResourceDeposits)
            {
                if (deposit == null || !explored.Contains(deposit.TileIndex) ||
                    deposit.TerritoryIndex != territory.TerritoryIndex || deposit.OwnerEmpireIndex != territory.OwnerEmpireIndex ||
                    deposit.Column != deposit.TileIndex % view.Meta.WorldWidth || deposit.Row != deposit.TileIndex / view.Meta.WorldWidth ||
                    !LiveMapDatabase.IsResourceRevealed(deposit.ResourceName, appeared)) return false;
                if (current && (deposit.ExtractorStateKnown!=deposit.HasExtractor.HasValue ||
                    !deposits.Remove(deposit.TileIndex,out var cell) || cell.TerritoryIndex!=territory.TerritoryIndex ||
                    cell.ResourceDepositIndex!=deposit.DepositIndex || cell.ResourceDepositName!=deposit.ResourceName))
                    return false;
                if (owned) continue;
                if (deposit.ProvidedAccessCount >= 0 || (!visible.Contains(deposit.TileIndex) &&
                    (deposit.ExtractorStateKnown || deposit.HasExtractor == true || deposit.IsRansacked.HasValue ||
                     !string.IsNullOrEmpty(deposit.DepositState)))) return false;
            }
        }
        return true;
    }

    internal static bool Matches(int viewer, RoutePreviewRequestDto request, RoutePreviewResponseDto? response) =>
        viewer >= 0 && response?.ViewerEmpireIndex == viewer &&
        response.ArmyGuid == request.ArmyGuid && response.TargetTileIndex == request.TargetTileIndex &&
        (request.ExpectedTurn==null || response.Turn==request.ExpectedTurn) &&
        (request.LoadId==null || response.LoadId==request.LoadId) &&
        (!response.TerrainOnly || !response.Succeeded && response.StepTileIndices?.Count==0 &&
            response.Steps?.Count==0 && response.TotalSteps==0 && !response.TruncatedByUnexplored &&
            response.UnexploredBoundaryTileIndex<0 && response.RequestStatus==null && response.PathResultStatus==null &&
            response.AStarResultStatus==null && response.EffectiveOptions==null && response.TurnsRequired==null) &&
        (request.LoadId==null || !response.Succeeded || response.PathResultStatus=="Success" &&
            response.EffectiveOptions?.MaxTurns==request.Options?.MaxTurns && response.Steps?.Count>0 &&
            response.Steps.Count==response.TotalSteps && response.StepTileIndices!=null &&
            response.Steps[^1].TileIndex==request.TargetTileIndex &&
            response.StepTileIndices.SequenceEqual(response.Steps.Select(step=>step.TileIndex))) &&
        (request.ExpectedOriginTileIndex < 0 || response.OriginTileIndex == request.ExpectedOriginTileIndex ||
            // A destroyed army has no position. Preserve only the empty failure needed to refresh the roster.
            (!response.Succeeded && !response.TerrainOnly && response.OriginTileIndex == -1 &&
             response.Steps?.Count == 0 && response.StepTileIndices?.Count == 0 &&
             response.Message == $"Army {request.ArmyGuid} not found for Empire {viewer}."));

    // Verify the bridge's filtered counts and per-city hints against this seat's own observation.
    internal static bool EmpirePlacementSelection(EmpireCompleteHumanView view, ulong id, string name)
    {
        if (id==0 || string.IsNullOrWhiteSpace(name))return false;
        var cities=view.Settlements.Where(c=>c.SettlementGuid==id).Take(2).ToArray();
        if(cities.Length!=1)return false;
        var matches=cities[0].AvailableConstructions.Where(c=>c.DefinitionName==name).Take(2).ToArray();
        if(matches.Length!=1 || matches[0] is not {IsEmpireWideConstruction:true,IsPositionable:true} ||
            matches[0].ProviderEmpireIndex < -1 || matches[0].ProviderEmpireIndex>=0 &&
            matches[0].ProviderEmpireIndex!=view.Meta.EmpireIndex)return false;
        var cards=view.WondersAndProjects.ArtificialWonders.Where(w=>w.DefinitionName==name).Take(2).ToArray();
        if(cards.Length==0)return matches[0].IsArtificialWonder!=true;
        return cards.Length==1 && matches[0].IsArtificialWonder!=false && matches[0].IsAvailable &&
            cards[0] is {IsClaimedByViewer:true,Status:"Claimed",CanPlaceNow:true,PlacementCheckKnown:true,
                IsInConstruction:false, IsBuilt:false} &&
            cards[0].ClaimerEmpireIndex==view.Meta.EmpireIndex && cards[0].ClaimedByEmpireIndex==view.Meta.EmpireIndex;
    }

    internal static bool WonderSitesInScope(EmpireCompleteHumanView view, WonderPlacementPreviewDto preview)
    {
        if (!SupportsLiveOrders(view.Meta.BridgeVersion))
            return preview.EngineFimsSortedTileIndices == null ||
                   (preview.ValidTileIndices != null && preview.EngineFimsSortedTileIndices.All(preview.ValidTileIndices.Contains)); // Archive replay has no live preview.
        if (!EmpirePlacementSelection(view,preview.SettlementGuid,preview.DefinitionName) ||
            preview.PerSettlement is not {Count:1} || preview.PerSettlement[0]?.SettlementGuid!=preview.SettlementGuid ||
            preview.EmpireIndex != view.Meta.EmpireIndex || !view.Map.HexTilesIncluded || !preview.Succeeded ||
            preview.LoadId!=view.Meta.LoadId || preview.Turn!=view.Meta.Turn || preview.ResultFrame==null ||
            preview.ResultFrame<view.Meta.SandboxFrame || preview.ValidTilesTruncated ||
            preview.PerSettlement == null || preview.ValidTiles == null || preview.ValidTileIndices == null ||
            preview.ValidTileCount is null or <0 || preview.ValidTiles.Count > preview.ValidTileCount ||
            preview.ValidTilesTruncated != (preview.ValidTiles.Count < preview.ValidTileCount)) return false;

        var cities = view.Settlements.ToDictionary(s => s.SettlementGuid);
        var tiles = view.Map.ExploredHexTiles.Where(ExploredSite).ToDictionary(t => t.TileIndex);
        var territories = view.Map.ExploredTerritories.Where(t => t.OwnerEmpireIndex == view.Meta.EmpireIndex)
            .ToDictionary(t => t.TerritoryIndex, t => t.SettlementGuid);
        var counts = new Dictionary<ulong, int>();
        var attributed = new HashSet<int>();
        long total = 0;
        foreach (var row in preview.PerSettlement)
        {
            if (row == null || !cities.ContainsKey(row.SettlementGuid) || row.ValidTileIndices == null ||
                row.ValidTileCount is not int valid || valid != row.ValidTileIndices.Count || !counts.TryAdd(row.SettlementGuid, valid) ||
                (preview.SettlementGuid != 0 && row.SettlementGuid != preview.SettlementGuid)) return false;
            total += valid;
            foreach (int i in row.ValidTileIndices)
                if (!attributed.Add(i) || !tiles.TryGetValue(i, out var tile) ||
                    !territories.TryGetValue(tile.TerritoryIndex, out ulong city) || city != row.SettlementGuid) return false;
        }
        if (total != preview.ValidTileCount || preview.ValidTileIndices.Count != preview.ValidTiles.Count) return false;
        var seen = new HashSet<int>();
        for (int i = 0; i < preview.ValidTiles.Count; ++i)
        {
            var t = preview.ValidTiles[i];
            if (t == null || t.TileIndex != preview.ValidTileIndices[i] || !seen.Add(t.TileIndex) ||
                !tiles.TryGetValue(t.TileIndex, out var tile) || tile.Column != t.Column || tile.Row != t.Row ||
                t.TerritoryIndex != tile.TerritoryIndex || !territories.TryGetValue(t.TerritoryIndex, out ulong city) ||
                !counts.ContainsKey(city) || --counts[city] < 0 || SupportsLiveOrders(view.Meta.BridgeVersion) &&
                    !SafePlacementComponents(t,tile,tiles,view)) return false;
        }
        return attributed.SetEquals(seen) && (SupportsLiveOrders(view.Meta.BridgeVersion)
            ? (preview.EngineFimsSortedTileIndices == null || preview.EngineFimsSortedTileIndices.Count == 0)
            : (preview.EngineFimsSortedTileIndices == null || preview.EngineFimsSortedTileIndices.All(seen.Contains)));
    }

    internal static bool Matches(int viewer, GameActionBatchRequest request, GameActionBatchResponse? reply)
    {
        if (viewer < 0 || reply?.EmpireIndex != viewer || reply.Results == null || request.Commands == null ||
            (request.ExpectedTurn.HasValue && reply.Turn != request.ExpectedTurn.Value) ||
            reply.TotalCommands != request.Commands.Count || reply.Results.Count != request.Commands.Count) return false;
        for (int i = 0; i < request.Commands.Count; i++)
        {
            var sent = request.Commands[i];
            var result = reply.Results[i];
            if (sent == null || result == null || result.ActionId != (string.IsNullOrEmpty(sent.ActionId) ? $"cmd-{i + 1}" : sent.ActionId)
                || !string.Equals(sent.ActionType?.Trim(), result.ActionType, StringComparison.OrdinalIgnoreCase)) return false;
            // Only the local reader may attach a verified intermediate-frame receipt.
            if (result.ObservedAirReport!=null)return false;
            if (result.ObservedEndDeployment!=null &&
                !DeploymentEndChecks.Bound(viewer,reply.Turn,sent,result))return false;
            if (result.ObservedTargetDeath!=null && !BattleDeathChecks.Bound(viewer,reply.Turn,sent,result))return false;
            if (result.ObservedPingAcknowledgement!=null &&
                (sent.ActionType!="acknowledge_map_ping" || sent.Parameters?.Count!=1 ||
                 sent.Parameters.GetValueOrDefault("reference")!=result.ObservedPingAcknowledgement ||
                 !PlayerPingScope.Opaque(result.ObservedPingAcknowledgement) || !result.Succeeded ||
                 result.IsTimeout || result.OrderType!="OrderAcknowledgePing" ||
                 result.PostOrderResponse!="Valid" || result.OrderResponse!="Valid"))return false;
            if (result.ObservedTargetImpact!=null && !BattleImpactChecks.Bound(viewer,reply.Turn,sent,result))return false;
            if (result.ObservedBattleMove!=null && !BattleMoveChecks.Bound(viewer,reply.Turn,sent,result))return false;
            if (result.ObservedWallBreach!=null && !WallBreachChecks.Bound(viewer,reply.Turn,sent,result))return false;
            if (result.ObservedLicenseChange!=null && !MatchesLicense(viewer,reply.Turn,sent,result))return false;
            if (result.ObservedDisband!=null && !MatchesDisband(viewer,reply.Turn,sent,result))return false;
            if(result.ObservedBuyout is { } purchase && (purchase.ViewerEmpireIndex!=viewer ||
                purchase.Turn!=reply.Turn || purchase.ActionId!=result.ActionId || purchase.OrderType!=result.OrderType ||
                !BuyoutPaymentGuard.Bound(sent,purchase) ||
                result.ActionType is not ("buyout_construction" or "buyout_available_construction") ||
                !ulong.TryParse(sent.Parameters.GetValueOrDefault("settlementGuid"),out var selected) ||
                selected==0 || selected!=purchase.SettlementGuid))return false;
        }
        return true;
    }

    internal static bool MatchesLicense(int viewer,int turn,GameActionCommandDto cmd,GameActionResultDto ticket)
    {
        if (cmd?.ActionType!="trade_resource" || ticket?.ObservedLicenseChange is not {} r || cmd.Parameters is not {Count:4} p ||
            turn<0 || viewer<0 || r.Turn!=turn || r.ViewerEmpireIndex!=viewer || r.OtherEmpireIndex is not >=0 ||
            r.OtherEmpireIndex==viewer || string.IsNullOrWhiteSpace(r.GameId) || string.IsNullOrWhiteSpace(r.LoadId) ||
            string.IsNullOrWhiteSpace(r.ActionId) || r.ActionId!=cmd.ActionId || r.ActionId!=ticket.ActionId ||
            ticket.ActionType!=cmd.ActionType || !ticket.Succeeded || ticket.IsTimeout ||
            ticket.OrderType!="OrderSetTradeResourceAccessCount" || ticket.OrderResponse!="Valid" ||
            ticket.PostOrderResponse!="Valid" || ticket.ObservedBuyout!=null || ticket.ObservedDisband!=null ||
            ticket.ObservedTargetImpact!=null || ticket.ObservedTargetDeath!=null || ticket.ObservedEndRound!=null ||
            ticket.ObservedBattleMove!=null || ticket.ObservedWallBreach!=null ||
            ticket.ObservedAirReport!=null || ticket.ObservedPingAcknowledgement!=null)return false;
        return r.PreviousPurchasedCount is >0 && r.PurchasedCount==0 &&
            !string.IsNullOrWhiteSpace(r.ResourceName) && !string.IsNullOrWhiteSpace(r.ResourceType) &&
            p.GetValueOrDefault("resourceType")==r.ResourceType && p.GetValueOrDefault("count")=="0" &&
            p.GetValueOrDefault("otherEmpireIndex")==r.OtherEmpireIndex.Value.ToString(System.Globalization.CultureInfo.InvariantCulture) &&
            r.ReviewedQuote is {Length:64} && p.GetValueOrDefault("quote")==r.ReviewedQuote;
    }

    internal static bool MatchesDisband(int viewer,int turn,GameActionCommandDto sent,GameActionResultDto ticket)
    {
        if (viewer<0 || turn<0 || sent?.Parameters==null || sent.ActionType is not ("disband_units" or "disband_air_units") ||
            string.IsNullOrWhiteSpace(sent.ActionId) || ticket?.ObservedDisband is not {} proof ||
            !ticket.Succeeded || ticket.IsTimeout || ticket.OrderResponse!="Valid" || ticket.PostOrderResponse!="Valid" ||
            ticket.ObservedBuyout!=null || ticket.ObservedEndRound!=null || ticket.ObservedTargetDeath!=null ||
            ticket.ObservedBattleMove!=null || ticket.ObservedWallBreach!=null ||
            ticket.ActionId!=sent.ActionId || ticket.ActionType!=sent.ActionType || proof.ActionId!=sent.ActionId ||
            proof.ViewerEmpireIndex!=viewer || proof.Turn!=turn || proof.OrderType!=ticket.OrderType ||
            string.IsNullOrWhiteSpace(proof.GameId) || string.IsNullOrWhiteSpace(proof.LoadId) ||
            proof.TileIndex is not >=0 || proof.UnitsBefore is not >0 ||
            proof.RemovedUnitGuids is not { Length:>0 } removed || removed.Length>proof.UnitsBefore ||
            removed.Contains(0UL) || removed.Distinct().Count()!=removed.Length)return false;
        bool air=sent.ActionType=="disband_air_units";
        var p=sent.Parameters;
        if (ticket.OrderType!="OrderDisbandUnits" || p.Count!=2 ||
            !ulong.TryParse(p.GetValueOrDefault(air?"squadronGuid":"entityGuid"),System.Globalization.NumberStyles.None,
                System.Globalization.CultureInfo.InvariantCulture,out var source) || source==0 ||
            !FieldIdentity.TryUnits(p.GetValueOrDefault("unitGuids"),out var ids) || !removed.SequenceEqual(ids))return false;
        bool cleared=removed.Length==proof.UnitsBefore;
        if (cleared ? proof.UnitsRemaining!=null : proof.UnitsRemaining!=proof.UnitsBefore-removed.Length)return false;
        if (air)return proof.ArmyGuid==0 && source==proof.SquadronGuid && proof.ReleaseType==null &&
            proof.SquadronEvent==(cleared?"SimulationEvent_SquadronDestroying":"SimulationEvent_SquadronSizeChanged");
        return source==proof.ArmyGuid && proof.SquadronGuid==null && proof.SquadronEvent==null &&
            (cleared ? proof.ReleaseType=="Disbanded" : proof.ReleaseType==null);
    }

    internal static bool Matches(int viewer, DistrictPlacementPreviewRequestDto request, DistrictPlacementPreviewResponseDto? response) =>
        viewer >= 0 && response?.ViewerEmpireIndex == viewer &&
        response.SettlementGuid == request.SettlementGuid && response.DistrictDefinitionName == request.DistrictDefinitionName &&
        response.BreakdownColumn==request.BreakdownColumn && response.BreakdownRow==request.BreakdownRow &&
        (response.Succeeded
            ? response.RequestStatus is null or "Completed" && request.Scope?.Valid(viewer)==true &&
              request.Scope.Same(response.Scope) && response.ResultFrame>=request.Scope.Frame
            : response.RequestStatus!="Completed" && response.ValidTiles is {Count:0} &&
              response.SnapshotOnlyTiles==null &&
              response.EngineFimsSortedTileIndices is {Count:0} && response.Boroughs==null &&
              (request.Scope==null ? response.Scope==null && response.RequestStatus==null :
               request.Scope.Valid(viewer) && request.Scope.Same(response.Scope)));

    internal static bool Matches(int viewer,BattlePreviewRequestDto request,BattlePreviewDto? response)
    {
        if (request==null || response==null || viewer<0 || response.ViewerEmpireIndex!=viewer ||
            request.ExpectedTurn<0 || request.ExpectedTurn!=response.Turn ||
            string.IsNullOrEmpty(request.ExpectedGameId) || request.ExpectedGameId!=response.GameId ||
            string.IsNullOrEmpty(request.ExpectedLoadId) || request.ExpectedLoadId!=response.LoadId ||
            response.BattleCreationAllowed.HasValue && !response.DirectOrderAllowed.HasValue ||
            response.AttackDiplomaticAbility.HasValue && response.BattleCreationAllowed!=true ||
            response.DirectOrderAllowed==true && (response.BattleCreationAllowed==false || response.AttackDiplomaticAbility==false) ||
            response.DirectOrderAllowed==false && response.AttackDiplomaticAbility==true ||
            response.DirectOrderAllowed.HasValue && (!response.Succeeded || !response.IsValid || request.Approach!=null ||
                response.AttackerPositionTileIndex!=response.AttackerTileIndex ||
                response.DefenderKind!="Army" && response.DefenderSettlementGuid is not >0) ||
            response.InstantForecast!=null || request.ArmyGuid==0 || request.TargetTileIndex< -1 ||
            (request.TargetArmyGuid!=0?1:0)+(request.TargetDistrictGuid!=0?1:0)+(request.TargetGuid!=0?1:0)+
            (request.TargetSettlementGuid!=0?1:0)+(request.TargetTileIndex>=0?1:0)!=1)return false;
        if (!Tools.BattleApproachFeedback.Matches(viewer,request,response))return false;
        if (!response.Succeeded)return response.Attacker==null && response.Defender==null && !response.IsValid;
        if (response.AttackerEmpireIndex!=viewer || response.AttackerArmyGuid!=request.ArmyGuid ||
            response.ResultFrame==null || response.RequestStatus!="Completed" || response.DefenderGuid==0 ||
            response.DefenderEmpireIndex==viewer || response.BattleTileIndex<0 ||
            request.TargetTileIndex>=0 && request.TargetTileIndex!=response.BattleTileIndex ||
            request.TargetArmyGuid!=0 && (request.TargetArmyGuid!=response.DefenderGuid || response.DefenderKind!="Army") ||
            request.TargetDistrictGuid!=0 && (request.TargetDistrictGuid!=response.DefenderGuid ||
                response.DefenderKind is not ("District" or "MainBorough")) ||
            request.TargetSettlementGuid!=0 && (request.TargetSettlementGuid!=response.DefenderSettlementGuid ||
                response.DefenderKind!="MainBorough") ||
            request.TargetGuid!=0 && request.TargetGuid!=response.DefenderGuid)return false;
        return response.IsValid ? response.EngineValid==true && response.IsFinished==false &&
            response.Attacker?.EmpireIndex==viewer && response.Defender?.EmpireIndex==response.DefenderEmpireIndex
            : response.Attacker==null && response.Defender==null && (response.EngineValid==false || response.IsFinished==true);
    }

    internal static bool VisibleBattlePreview(EmpireCompleteHumanView view,BattlePreviewRequestDto request,BattlePreviewDto p)
    {
        int seat=view.Meta.EmpireIndex;
        if (!Matches(seat,request,p) || !p.IsValid || view.Meta.LoadId!=p.LoadId || view.Meta.Turn!=p.Turn ||
            view.Meta.GameId!=p.GameId || p.ResultFrame<view.Meta.SandboxFrame || !view.Map.HexTilesIncluded ||
            view.Military.OwnArmies.Count(a=>a.ArmyGuid==request.ArmyGuid && a.TileIndex==p.AttackerTileIndex)!=1)return false;
        var seen=view.Map.ExploredHexTiles.Where(h=>h.VisibilityState=="LiveVisible").Select(h=>h.TileIndex).ToHashSet();
        int width=view.Meta.WorldWidth;
        bool Cell(int tile,int x,int y) => width>0 && tile>=0 && seen.Contains(tile) &&
            (x==-1 && y==-1 || x==tile%width && y==tile/width);
        bool Army(ulong id,int owner,int tile)=>seen.Contains(tile) && PreviewVisibility.MatchesArmy(view,id,owner,tile);
        bool SafeRef(BattlePreviewArmyRefDto a)=>a!=null && a.IsVisibleToViewer && Cell(a.TileIndex,a.Column,a.Row) &&
            Army(a.ArmyGuid,a.EmpireIndex,a.TileIndex);
        bool Group(BattleGroupPreviewDto g,bool attacking)
        {
            if (g.Units==null || g.UnitCount.HasValue && g.UnitCount!=g.Units.Count ||
                g.ReinforcementCombatStrength.HasValue || g.MainArmyInfoIndex.HasValue ||
                g.ReinforcementArmyInfoIndexes?.Count!=0 || g.PotentialThirdPartyArmyInfoIndexes?.Count!=0 ||
                g.ReinforcementArmies==null || !g.ReinforcementArmies.All(SafeRef) ||
                g.ReinforcementArmies.Select(a=>a.ArmyGuid).Distinct().Count()!=g.ReinforcementArmies.Count ||
                g.PotentialThirdPartyArmies==null || !g.PotentialThirdPartyArmies.All(SafeRef)) return false;
            foreach (var u in g.Units)
            {
                if (u==null || !u.IsVisibleToViewer || u.EmpireIndex<0 ||
                    !string.IsNullOrEmpty(u.GroupRole) && u.GroupRole!=(attacking?"Attacker":"Defender"))return false;
                bool own=u.EmpireIndex==seat;
                bool militia=u.IsSettlementMilitia==true;
                bool unplaced=u.TileIndex==-1 && u.Column==-1 && u.Row==-1;
                if (!Cell(u.TileIndex,u.Column,u.Row) && !((own || militia) && unplaced))return false;
                if (militia)
                {
                    if (attacking || own || u.EmpireIndex!=p.DefenderEmpireIndex || u.ArmyGuid!=0 ||
                        u.UnitGuid.HasValue || string.IsNullOrWhiteSpace(u.UnitDefinitionName) ||
                        !PreviewVisibility.VisibleMilitiaSite(view,p))return false;
                    continue;
                }
                if (u.ArmyGuid==0 || !attacking && own || u.UnitGuid is ulong id &&
                    (!own || !PreviewVisibility.KnownUnit(FieldOperationRules.Army(view,u.ArmyGuid),id,u.UnitDefinitionName)))
                    return false;
                bool main=u.EmpireIndex==g.EmpireIndex && (attacking ? u.ArmyGuid==request.ArmyGuid :
                    (p.DefenderKind!="Army" || u.ArmyGuid==p.DefenderGuid) && Army(u.ArmyGuid,u.EmpireIndex,p.BattleTileIndex));
                if (!main && !PreviewVisibility.ConfirmedReinforcement(view,g,u.ArmyGuid,u.EmpireIndex))return false;
            }
            return true;
        }
        return p.AttackerPositionTileIndex is int origin && seen.Contains(origin) &&
            Army(request.ArmyGuid,seat,p.AttackerTileIndex) && Cell(p.BattleTileIndex,p.BattleColumn,p.BattleRow) &&
            (request.Approach==null?origin==p.AttackerTileIndex:p.ApproachStatus==FieldApproachStatus.PathFound &&
                p.PathResultStatus=="Success" && (request.Approach.ForcedPenultimateTile==null ||
                    request.Approach.ForcedPenultimateTile==origin)) &&
            (p.DefenderKind=="Army" ? Army(p.DefenderGuid,p.DefenderEmpireIndex,p.BattleTileIndex) :
                p.DefenderKind is "District" or "MainBorough") &&
            (!p.DefenderSettlementGuid.HasValue || view.Map.ExploredTerritories.Any(t=>
                t.SettlementGuid==p.DefenderSettlementGuid && t.OwnerEmpireIndex==p.DefenderEmpireIndex &&
                seen.Contains(t.SettlementCenterTileIndex))) &&
            Group(p.Attacker,true) && Group(p.Defender,false) && p.BattleAreaTileIndices?.All(seen.Contains)==true &&
            p.CapturePoints?.All(t=>t!=null && t.IsVisibleToViewer && t.Column>=0 && t.Row>=0 &&
                Cell(t.TileIndex,t.Column,t.Row) && !t.OriginatorGuid.HasValue && !t.OriginatorEmpireIndex.HasValue &&
                (t.OwnerEmpireIndex==-1 || PreviewVisibility.KnownCaptureOwner(view,t.OwnerEmpireIndex)))==true &&
            p.ViewerDeploymentTiles?.All(seen.Contains)!=false && p.Reinforcements?.All(SafeRef)==true &&
            p.LockedArmies?.All(SafeRef)!=false;
    }
}
