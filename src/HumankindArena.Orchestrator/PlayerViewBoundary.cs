using HumankindArena.Contracts;
using HumankindArena.CliHost;

namespace HumankindArena.Orchestrator;

/// <summary>
/// Check the identity carried by a reply before it can enter a prompt, the shared turn
/// projection, a player archive or a cache. Never include the rejected payload in an error.
/// </summary>
internal static partial class PlayerViewBoundary
{
    // Route and district replies started echoing the viewer in 0.6.10.
    internal static bool SupportsProtocol(string? version) =>
        Version.TryParse(version, out var v) && v >= new Version(0, 6, 10);

    // Archived v0.6.10 snapshots still have viewer-bound IDs. Live games need the new inputs
    // and the matching snapshot freshness contract before any order is submitted.
    internal static bool SupportsCurrentInputs(string? version) =>
        Version.TryParse(version, out var v) && v >= new Version(0, 6, 12);

    // The input fallback above also applies to archived data. Orders require lifecycle-aware snapshots.
    internal static bool SupportsLiveOrders(string? version) =>
        Version.TryParse(version, out var v) && v >= new Version(0, 6, 17);

    internal static bool HiddenWonderCard(ArtificialWonderDto? card)
    {
        if (card?.ClaimCheckKnown!=true || string.IsNullOrWhiteSpace(card.ClaimFailureFlags))return true;
        var bits=card.ClaimFailureFlags.Split([',','|',' '],StringSplitOptions.RemoveEmptyEntries);
        return bits.Length==0 || bits.Any(bit=>bit is "ArtificialWonderLockedByEra" or "Undefined" ||
            int.TryParse(bit,out _));
    }

    // Public identity and era progress remain usable when the scoreboard is
    // disabled. The game publishes final rankings through a separate end screen.
    internal static bool LeaderboardScope(TurnMetaAndVictoryState meta)
    {
        var rows=meta.KnownFameStandings;
        if(rows==null || rows.Any(x=>x==null || x.EmpireIndex<0 || x.EmpireIndex>=meta.NumberOfMajorEmpires ||
            x.IsSelf!=(x.EmpireIndex==meta.EmpireIndex)) ||
            rows.Select(x=>x.EmpireIndex).Distinct().Count()!=rows.Count)return false;
        if(meta.FameLeaderboardEnabled==true)return true;
        var facts=meta.EmpireInfo;
        return meta.OwnFameRank==null && facts?.RankSinceTurn==null && facts?.BaselineRank==null &&
            facts?.BaselineTurn==null && string.IsNullOrEmpty(facts?.FameTrend) &&
            rows.All(x=>!x.Rank.HasValue && (x.IsSelf || x.Fame==null && x.FameExact==null));
    }

    internal static void Check(EmpireCompleteHumanView? view, int viewer, string? gameId, int? turn = null)
    {
        if (viewer < 0 || view?.Meta is not { } m || m.EmpireIndex != viewer ||
            string.IsNullOrWhiteSpace(m.GameId) || (gameId != null && m.GameId != gameId) ||
            (turn.HasValue && turn.Value != m.Turn) || m.Turn < 0 ||
            !SupportsProtocol(m.BridgeVersion) || m.WorldWidth <= 0 || m.WorldHeight <= 0 ||
            SupportsLiveOrders(m.BridgeVersion) && (m.WorldSeed.HasValue || m.NumberOfMajorEmpires<=viewer || m.NumberOfMajorEmpires<=0) ||
            m.WorldSeed is not (null or 0) || view.Map == null || view.Military == null ||
            SupportsLiveOrders(m.BridgeVersion) && view.WondersAndProjects?.ArtificialWonders?.Any(HiddenWonderCard)==true ||
            view.Map.ExploredHexTiles?.Any(h => h == null ||
                string.Equals(h.VisibilityState, "GodOmniscient", StringComparison.OrdinalIgnoreCase)) == true ||
            view.Military.OwnArmies?.Any(a => a == null || a.OwnerEmpireIndex != viewer) == true ||
            view.Military.OwnSquadrons?.Any(a => a == null || a.OwnerEmpireIndex != viewer) == true ||
            m.KnownFameStandings?.Any(s => s == null || s.IsSelf != (s.EmpireIndex == viewer)) == true)
            throw new InvalidDataException($"Player snapshot identity or scope check failed for E{viewer}. Discarded.");

        if (Version.Parse(m.BridgeVersion)>=new Version(0,6,19) && !OwnNegotiations(view))
            throw new InvalidDataException("Invalid private negotiation reference for the selected seat.");
        if (!CityControlVisibility.Safe(view))
            throw new InvalidDataException("City control observations do not match the current player, frame or visible map.");
        // Placement coordinates are a separate selected-city response. A player snapshot
        // never carries empire-wide pre-claim counts or a cached site verdict.
        if (SupportsLiveOrders(m.BridgeVersion) && view.WondersAndProjects?.ArtificialWonders?.Any(w=>
            w==null || w.ValidPlacementSitesKnown==true ||
            Version.Parse(m.BridgeVersion)>=new Version(0,6,20) && w.ValidPlacementSitesKnown.HasValue ||
            w.ValidPlacementSiteCount.HasValue ||
            w.ValidPlacementCityCount.HasValue)==true)throw new InvalidDataException("Unexpected empire-wide placement preview in the player snapshot.");
        if (SupportsLiveOrders(m.BridgeVersion) && !LeaderboardScope(m))
            throw new InvalidDataException("Standings exceed the current player visibility setting.");
        if (!NarrativeScope.Scoped(view))
            throw new InvalidDataException("A narrative choice does not belong to the current player observation.");
        if (!PlayerPingScope.Scoped(view))
            throw new InvalidDataException("Map messages do not match this player view.");
        if (SupportsLiveOrders(m.BridgeVersion) && !SocietyVisibility.Matches(view))
            throw new InvalidDataException("Society information does not match this player's observation.");
        if (Version.Parse(m.BridgeVersion)>=new Version(0,6,19) &&
            !BattleNoticeBinding.Consistent(m,view.EventsAndNotifications?.RecentNotifications))
            throw new InvalidDataException("Battle outcome mismatched this player's received notifications.");
        if (view.EventsAndNotifications?.RecentNotifications?.Any(n=>n==null ||
            (n.ViewerEmpireIndex.HasValue || n.ObservedAtTurn.HasValue) &&
            (n.ViewerEmpireIndex!=viewer || n.ObservedAtTurn!=m.Turn || n.FirstSeenTurn<0 ||
             n.FirstSeenTurn>m.Turn || n.Turn>m.Turn || n.Turn<0 || n.IsNewThisTurn!=(n.FirstSeenTurn==m.Turn)))==true)
            throw new InvalidDataException("Notification does not match the requesting player or observation turn.");
        if (view.CultureAndCivics?.ActiveOsmosisEvents?.Any(os=>os?.Receiver is int seat && seat!=viewer)==true ||
            ActionAvailabilityEvaluator.SupportsBridgeVersion(view,0,6,19) && !PlayerEventIdentity.Scoped(view))
            throw new InvalidDataException("Osmosis events are not scoped to the selected player.");
        if (Version.Parse(m.BridgeVersion) >= new Version(0, 6, 13)) CheckCurrentVisibility(view, viewer);
    }

    internal static bool OwnNegotiations(EmpireCompleteHumanView v)
    {
        if (!DemandIdentity.Scoped(v) || !ClaimNoticeGuard.Scoped(v) ||
            v.Diplomacy.MajorRelations?.Any(x=>x==null || !TradeBinding.ScopedPreviews(x.ExternalTrade))!=false ||
            v.Diplomacy.KnownMinorFactions?.Any(x=>x!=null && !TradeBinding.ScopedPreviews(x.ExternalTrade))==true)
            return false;
        var terms=v.Diplomacy?.SurrenderPropositions;
        if (terms==null || terms.Count==0)return true;
        var seen=new HashSet<string>(StringComparer.Ordinal);
        return terms.All(p=>SurrenderBinding.IsPrivateOffer(p) && seen.Add(p.OfferReference) &&
            p.WinnerEmpireIndex!=p.LoserEmpireIndex && (p.WinnerEmpireIndex==v.Meta.EmpireIndex || p.LoserEmpireIndex==v.Meta.EmpireIndex) &&
            DiplomaticViewerRules.CanReadSurrender(v.Meta.EmpireIndex,p.WinnerEmpireIndex,p.LoserEmpireIndex,p.EmpireToFill,p.Status));
    }

    internal static bool CatalogMatches(EmpireCompleteHumanView v)
    {
        if(v.Settlements==null || v.Economy?.Resources==null)return false;
        foreach(var city in v.Settlements)
        {
            if(city?.AvailableConstructions==null)return false;
            foreach(var row in city.AvailableConstructions)
            {
                if(row?.RequiredResources==null || row.ProviderEmpireIndex< -1 ||
                    row.ProviderEmpireIndex>=0 && !DiplomaticViewerRules.KnowsMajor(v.Meta,row.ProviderEmpireIndex))return false;
                foreach(var need in row.RequiredResources)
                {
                    var own=ConstructionResources.Match(v.Economy.Resources,need);
                    if(own==null || need.IsStrategic!=own.IsStrategic || need.ResourceDefinitionName!=own.Name ||
                        need.MinimalLevelAccess is float min && !float.IsFinite(min) ||
                        need.OptimalLevelAccess is float opt && !float.IsFinite(opt))return false;
                }
            }
        }
        return true;
    }

    private static bool TradeReceiptsMatch(EmpireCompleteHumanView v)
    {
        if (v.Diplomacy?.MajorRelations==null)return false;
        foreach(var item in v.Economy.Resources)
        {
            if (item.WondrousOwnerEmpireIndex is int owner && owner >= 0 &&
                (!item.HasAppeared || !item.IsDiscovered || !DiplomaticViewerRules.KnowsMajor(v.Meta,owner)))
                return false;
            if (item.Receipt == null) continue;
            foreach (var rows in new[]{ item.Receipt.AccessesFromCities, item.Receipt.AccessesFromOutposts })
                if (rows?.Any(x => x == null || x.SettlementGuid == 0 ||
                    v.Settlements?.Exists(c => c != null && c.SettlementGuid == x.SettlementGuid) != true) == true)
                    return false;
        }
        var sums=new Dictionary<string,long>(StringComparer.Ordinal);
        var nativeSums=new Dictionary<(string Name,string Type),decimal>();
        var peerCounts=new Dictionary<int,int>();
        foreach(var peer in v.Diplomacy.MajorRelations)
            if (peer!=null)peerCounts[peer.OtherEmpireIndex]=peerCounts.GetValueOrDefault(peer.OtherEmpireIndex)+1;
        if (v.Diplomacy.KnownMinorFactions!=null)
            foreach(var minor in v.Diplomacy.KnownMinorFactions)
                if (minor!=null)peerCounts[minor.MinorEmpireIndex]=peerCounts.GetValueOrDefault(minor.MinorEmpireIndex)+1;
        bool CheckPartnerTrade(int partnerId,bool knownPeer,TradePartnerStateDto? externalTrade)
        {
            if (externalTrade==null)return true;
            bool uniquePeer=peerCounts.TryGetValue(partnerId,out int peerCount) && peerCount==1;
            if (externalTrade.HasSharedResourcesDescriptor.HasValue && (!knownPeer || !uniquePeer))
                return false;
            if (externalTrade.Offers==null)return true;
            var offerCounts=new Dictionary<(string Name,string Type),int>();
            foreach(var x in externalTrade.Offers)
                if (x!=null && !string.IsNullOrWhiteSpace(x.ResourceName) && !string.IsNullOrWhiteSpace(x.ResourceType))
                {
                    var key=(x.ResourceName,x.ResourceType);
                    offerCounts[key]=(offerCounts.TryGetValue(key,out int prevOfferCount)?prevOfferCount:0)+1;
                }
            foreach(var x in externalTrade.Offers)
            {
                if (x==null)continue;
                bool hasNew=x.ValidAccesses!=null || x.FrozenAccesses!=null ||
                    x.NativeDeliveredAccessCount.HasValue || x.IsSharedExchange.HasValue ||
                    !string.IsNullOrWhiteSpace(x.ExchangeRoadStatus);
                if (hasNew)
                {
                    if (x.ReceivedCount.HasValue || !knownPeer || !uniquePeer ||
                        string.IsNullOrWhiteSpace(x.ResourceName) ||
                        string.IsNullOrWhiteSpace(x.ResourceType) ||
                        !offerCounts.TryGetValue((x.ResourceName,x.ResourceType),out int offerCount) || offerCount!=1 ||
                        x.ValidAccesses?.Contains(null!)==true || x.FrozenAccesses?.Contains(null!)==true ||
                        (x.IsSharedExchange==false && x.SharedCount!=0) ||
                        (externalTrade.HasSharedResourcesDescriptor is bool ps &&
                         x.IsSharedExchange is bool xs && ps!=xs))
                        return false;
                    var matched=v.Economy.Resources.Where(r=>r.Name==x.ResourceName &&
                        r.MapResourceName==x.ResourceType && r.Receipt!=null).Take(2).ToList();
                    if (matched.Count!=1)return false;
                    if (x.NativeDeliveredAccessCount is decimal d)
                    {
                        if (d<0m ||
                            ((x.ExchangeRoadStatus is "Suspended" or "Destroyed" or "None") && d!=0m) ||
                            (x.FrozenAccesses?.Count>0 && (x.ValidAccesses==null || x.ValidAccesses.Count==0) && d!=0m))
                            return false;
                        var key=(x.ResourceName,x.ResourceType);
                        decimal prior=nativeSums.GetValueOrDefault(key);
                        decimal cap=matched[0].Receipt!.Foreign;
                        if (d>cap || prior>cap-d)return false;
                        nativeSums[key]=prior+d;
                    }
                }
                if (x.ReceivedCount is not int n)continue;
                if (!knownPeer || !uniquePeer ||
                    x.PurchasedCount<=0 || n<0 || n>x.PurchasedCount || string.IsNullOrWhiteSpace(x.ResourceName) ||
                    x.SharedCount!=0 || (externalTrade.RoadStatus!="Active" &&
                        (externalTrade.RoadStatus!="Suspended" || n!=0)))return false;
                long sum=sums.GetValueOrDefault(x.ResourceName)+n;
                var receipt=v.Economy.Resources.FirstOrDefault(r=>r.Name==x.ResourceName)?.Receipt;
                if (receipt==null || sum>receipt.Foreign)return false;
                sums[x.ResourceName]=sum;
            }
            return true;
        }
        foreach(var peer in v.Diplomacy.MajorRelations)
        {
            if (peer==null)continue;
            bool knownPeer=peer.OtherEmpireIndex!=v.Meta.EmpireIndex &&
                DiplomaticViewerRules.KnowsMajor(v.Meta,peer.OtherEmpireIndex);
            if (!CheckPartnerTrade(peer.OtherEmpireIndex,knownPeer,peer.ExternalTrade))return false;
        }
        if (v.Diplomacy.KnownMinorFactions!=null)
            foreach(var minor in v.Diplomacy.KnownMinorFactions)
            {
                if (minor==null)continue;
                bool knownPeer=minor.MinorEmpireIndex!=v.Meta.EmpireIndex &&
                    DiplomaticViewerRules.KnowsMinor(v,minor.MinorEmpireIndex);
                if (!CheckPartnerTrade(minor.MinorEmpireIndex,knownPeer,minor.ExternalTrade))return false;
            }
        return true;
    }

    // Enforce the same boundary on the real prompt path and in the host's live audit.
    // Never turn a suspect reply into a partial response that reveals which tile was rejected.
    internal static bool ScopedLateWar(EmpireCompleteHumanView view)
    {
        if (view.LateSocietyEconomy is {} late && (late.ViewerEmpireIndex!=view.Meta.EmpireIndex ||
            late.Turn!=view.Meta.Turn || late.SandboxFrame!=view.Meta.SandboxFrame))return false;
        if (view.LateSocietyEconomy?.ClimateAndTimeline?.MetEmpirePonctualPollutions is {} counters)
        {
            var labels=new HashSet<string>(StringComparer.Ordinal);
            foreach (var item in counters)
                if (item is null || item.EmpireIndex!=view.Meta.EmpireIndex || item.Turn!=view.Meta.Turn ||
                    !item.PollutionAmountExact.HasValue || string.IsNullOrWhiteSpace(item.SourceName) ||
                    !labels.Add(item.SourceName))return false;
        }
        if (!LateMapVisibility.Scoped(view))return false;
        var data=view.LateWarTelemetry;
        if(data==null)return true;
        if(data.ViewerEmpireIndex!=view.Meta.EmpireIndex || data.Turn!=view.Meta.Turn ||
           data.SandboxFrame!=view.Meta.SandboxFrame)return false;
        if (data.DiplomaticExhaustionAndLogs!=null)
        {
            var peers=new HashSet<int>();
            foreach (var relation in data.DiplomaticExhaustionAndLogs)
            {
                if (relation?.OtherEmpireIndex is not int peer || !peers.Add(peer) || peer==view.Meta.EmpireIndex ||
                    !DiplomaticViewerRules.KnowsMajor(view.Meta,peer))return false;
                if (relation.RecentLogEntries?.Any(entry=>entry==null || entry.TurnNumber>view.Meta.Turn ||
                    entry.InitiatorEmpireIndex is int sender && sender!=view.Meta.EmpireIndex && sender!=peer)==true)return false;
            }
        }
        return true;
    }

    private static void CheckCurrentVisibility(EmpireCompleteHumanView view, int viewer)
    {
        static InvalidDataException Invalid(string? reason = null) =>
            new(reason == null ? "Player visibility check failed. Discarded." : $"Player visibility check failed ({reason}). Discarded.");
        if (SupportsLiveOrders(view.Meta.BridgeVersion) &&
            (view.Economy?.Resources==null || view.Economy.Resources.Any(r=>r==null || r.HaveGodAccess==true ||
                 r.TotalAccessCountExact.HasValue && (!r.HasAppeared || !r.IsDiscovered ||
                     r.TotalAccessCountExact<0 || (float?)r.TotalAccessCountExact!=r.TotalAccessCount) ||
                 r.WorldTotalDepositsCount.HasValue && ResourceLedger.WorldAccess(view,r)==null ||
                 !ResourceLedger.ScopedPrerequisites(view,r) ||
                 r.Receipt!=null && (!r.HasAppeared || !r.IsDiscovered || !r.Receipt.Fits(r.TotalAccessCount))) ||
             !MercenaryScope.Valid(view) || !TradeReceiptsMatch(view) || !CatalogMatches(view) ||
             !BalanceReading.Consistent(view.Economy.MoneyStock,view.Economy.MoneyStockExact,view.Economy.MoneyStockRaw,view.Economy.FixedPointScale) ||
             !BalanceReading.Consistent(view.Economy.InfluenceStock,view.Economy.InfluenceStockExact,view.Economy.InfluenceStockRaw,view.Economy.FixedPointScale)))throw Invalid();
        if (SupportsLiveOrders(view.Meta.BridgeVersion) && view.Diplomacy?.InternationalCongress is { } vote &&
            (vote.SnapshotKnown || vote.Options?.Count>0 || vote.ActiveCivicVote!=null || vote.ActiveCivicVoteIndex>=0 ||
             vote.ActiveCrisisVotes?.Count>0 || vote.IdeologicalConsensuses?.Count>0) &&
            (!CongressRules.Scoped(view.Meta,vote) || !VoteBinding.ScopedIdentities(view.Meta,vote)))throw Invalid();
        if (SupportsLiveOrders(view.Meta.BridgeVersion) && view.Map.HexTilesIncluded &&
            view.EraAndCulture?.PowerInvestor!=null && !PowerInvestorRules.Scoped(view))throw Invalid();
        if (view.EraAndCulture?.AffinityTargets!=null && !AffinityChoices.Scoped(view))throw Invalid();
        if (SupportsLiveOrders(view.Meta.BridgeVersion) && !ConsulateChoice.Scoped(view))throw Invalid();
        if (SupportsLiveOrders(view.Meta.BridgeVersion) && !ResearchVisibility.Scoped(view))throw Invalid();
        if (!EntityRename.Scoped(view) || !ScopedLateWar(view)) throw Invalid();
        if (SupportsLiveOrders(view.Meta.BridgeVersion) && !view.Map.HexTilesIncluded && !DeedVisibility.Scoped(view))throw Invalid();
        if (DiplomaticViewerRules.HasPrivateDiplomacyRows(view) ||
            (view.MemoryScratchpad is { EmpireIndex: >= 0 } pad && (pad.EmpireIndex != viewer || pad.UpdatedTurn > view.Meta.Turn)) ||
            !DiplomaticMailbox.Scoped(view))
            throw Invalid();
        var map = view.Map;
        if (!map.HexTilesIncluded)
        {
            if (map.ExploredHexTiles?.Count > 0 || SupportsLiveOrders(view.Meta.BridgeVersion) &&
                !PublicBattleMarker.CompactSafe(view)) throw Invalid();
            return; // No geometry in host-only probes. Model observations always request the full map.
        }
        if (map.ExploredHexTiles == null || map.ExploredTerritories == null ||
            map.ExploredTileCount != map.ExploredHexTiles.Count) throw Invalid();
        var own = map.ExploredTerritories.Where(t => t.OwnerEmpireIndex == viewer).Select(t => t.TerritoryIndex).ToHashSet();
        var explored = new HashSet<int>();
        var visible = new HashSet<int>();
        foreach (var tile in map.ExploredHexTiles)
        {
            if (tile.TileIndex < 0 || tile.TileIndex >= map.TotalWorldTiles || !explored.Add(tile.TileIndex) ||
                tile.VisibleDistrictGuid.HasValue && (tile.VisibilityState!="LiveVisible" || tile.VisibleDistrictGuid==0 ||
                    string.IsNullOrEmpty(tile.DistrictName)) ||
                tile.BattleUnitIndex is not (null or -1) || tile.Column != tile.TileIndex % view.Meta.WorldWidth ||
                tile.Row != tile.TileIndex / view.Meta.WorldWidth) throw Invalid();
            if (tile.VisibilityState == "LiveVisible")
            {
                visible.Add(tile.TileIndex);
                continue;
            }
            if (tile.VisibilityState is not ("ExploredFogged" or "Detected") ||
                tile.VisibleArmyGuid != 0 || tile.VisibleSquadronGuid != 0 || tile.CollectibleIndex >= 0) throw Invalid();
            if (!own.Contains(tile.TerritoryIndex) &&
                (!string.IsNullOrEmpty(tile.DistrictName) || (SupportsLiveOrders(view.Meta.BridgeVersion) ? tile.MovementCost!=null : tile.MovementCost>0) || tile.BorderDistance >= 0 ||
                 (tile.NodeFlags?.Contains("MovingOnRoad", StringComparison.OrdinalIgnoreCase) ?? false) ||
                 (tile.NodeFlags?.Contains("MovingOnRail", StringComparison.OrdinalIgnoreCase) ?? false))) throw Invalid();
        }
        if (SupportsLiveOrders(view.Meta.BridgeVersion) &&
            !ViewerMapProjection.SafeTerrainEdges(view,explored,Version.Parse(view.Meta.BridgeVersion)>=new Version(0,6,19)))throw Invalid();
        if (Version.Parse(view.Meta.BridgeVersion) >= new Version(0, 6, 15) && !HasSafeProjects(view, visible)) throw Invalid();
        if (SupportsLiveOrders(view.Meta.BridgeVersion))
        {
            if (!BattleScope.IsSafe(view, visible, out string battleReason))
                throw Invalid(battleReason);
            if (!HasSafeOperations(view, visible, out string opsReason))
                throw Invalid(opsReason);
        }
        if (!HasSafeTerritoryObservations(view, explored, visible) ||
            (Version.Parse(view.Meta.BridgeVersion) >= new Version(0, 6, 14) && !HasSafeCityPlacements(view))) throw Invalid();
        if (visible.Count != map.VisibleTileCount ||
            view.Military.VisibleForeignArmies.Any(a => a.OwnerEmpireIndex == viewer || !visible.Contains(a.TileIndex)) ||
            view.Military.VisibleForeignSquadrons.Any(a => a.OwnerEmpireIndex == viewer || !visible.Contains(a.TileIndex)))
            throw Invalid();
    }

    private static bool FailOp(out string reason, string code)
    {
        reason = code;
        return false;
    }

    internal static bool HasSafeOperations(EmpireCompleteHumanView view, HashSet<int> visible) =>
        HasSafeOperations(view, visible, out _);

    internal static bool HasSafeOperations(EmpireCompleteHumanView view, HashSet<int> visible, out string reason)
    {
        reason = string.Empty;
        var m=view.Military;
        int me=view.Meta.EmpireIndex;
        // A live tile still cannot disclose a formation outside the observed roster.
        bool Contact(ulong id, int owner, int tile, int column, int row) => id != 0 && owner >= 0 &&
            owner != me && visible.Contains(tile) && view.Meta.WorldWidth > 0 &&
            column == tile % view.Meta.WorldWidth && row == tile / view.Meta.WorldWidth;
        if (m.VisibleForeignArmies.Any(a => a == null || !Contact(a.ArmyGuid, a.OwnerEmpireIndex, a.TileIndex, a.Column, a.Row)) ||
            m.VisibleForeignSquadrons.Any(a => a == null || !Contact(a.SquadronGuid, a.OwnerEmpireIndex, a.TileIndex, a.Column, a.Row)))
            return FailOp(out reason, "HasSafeOperations.ForeignContact");
        var land = m.OwnArmies.Concat(m.VisibleForeignArmies).ToList();
        var air = m.OwnSquadrons.Concat(m.VisibleForeignSquadrons).ToList();
        foreach (var tile in view.Map.ExploredHexTiles)
            if (tile.VisibleArmyGuid != 0 && (!visible.Contains(tile.TileIndex) ||
                    !land.Exists(a => a.ArmyGuid == tile.VisibleArmyGuid && a.TileIndex == tile.TileIndex)) ||
                tile.VisibleSquadronGuid != 0 && (!visible.Contains(tile.TileIndex) ||
                    !air.Exists(a => a.SquadronGuid == tile.VisibleSquadronGuid && a.TileIndex == tile.TileIndex)))
                return FailOp(out reason, "HasSafeOperations.TileUnitLink");
        foreach (var region in view.Map.ExploredTerritories)
            if (region.VisibleArmyGuids == null || region.VisibleArmyGuids.Any(id => id == 0 ||
                    !land.Exists(a => a.ArmyGuid == id && a.TerritoryIndex == region.TerritoryIndex)))
                return FailOp(out reason, "HasSafeOperations.TerritoryArmyLink");
        static bool Public(UnitCompleteState u) => u != null && u.UnitGuid==null && u.PopCost==null && u.Operations==null &&
            u.OwnAbilityTags==null && u.OwnCondition==null && u.IsPatrolling==null && u.MovementRatio==null && u.MovementRatioExact==null && u.Experience==null && u.VeterancyLevel==null &&
            u.HasUpgrade==null && u.CanUpgradeNow==null && u.CanHealNow==null && u.Upkeep==null && u.UpkeepExact==null &&
            u.HealCost==null && u.HealCostKnown==null && u.UpgradeCost==null && u.HasUpgradeRightHere==null &&
            u.HealCostExact==null && u.UpgradeCostExact==null && u.HealResourcesMet==null &&
            u.UpgradeResourcesMet==null && u.HealMasks==null && u.UpgradeMasks==null &&
            string.IsNullOrEmpty(u.UpgradeDefinitionName) && string.IsNullOrEmpty(u.UpgradeRequirementsFor) &&
            u.UpgradeRequirements?.Count is not > 0 && string.IsNullOrEmpty(u.UpgradeFailureFlags) &&
            string.IsNullOrEmpty(u.UpgradeBlockedReason) && string.IsNullOrEmpty(u.HealFailureFlags);
        if (m.VisibleStrikeSites==null || m.VisibleStrikeSites.Any(s=>s==null || !visible.Contains(s.TileIndex) ||
            StrikePreviewRules.ObservedSite(view,s.TileIndex)!=s))
            return FailOp(out reason, "HasSafeOperations.VisibleStrikeSites");
        if (m.OwnArmies.Any(a=>!FormationQuoteScope.Safe(view,a)))
            return FailOp(out reason, "HasSafeOperations.FormationQuote");
        if (!BattleResultHistory.Safe(view))
            return FailOp(out reason, "HasSafeOperations.BattleResultHistory");
        if (m.ReportAcknowledgements==null || m.ReportAcknowledgements.Any(a=>!FieldOperationRules.CurrentAck(view,a)) ||
            m.ReportAcknowledgements.Select(a=>a.ReportId).Distinct().Count()!=m.ReportAcknowledgements.Count ||
            m.ReportAcknowledgements.Where(a=>a.ResultBattleGuid.HasValue).GroupBy(a=>a.ResultBattleGuid).Any(g=>g.Count()!=1))
            return FailOp(out reason, "HasSafeOperations.ReportAcknowledgements");
        if (m.OwnStrikeReports == null || m.OwnStrikeReports.Any(r => !FieldOperationRules.SafeReport(r,me) ||
                r.SourceReportId!=null && !FieldIdentity.PublishedForViewer(view,r) ||
                !visible.Contains(r.TileIndex)))
            return FailOp(out reason, "HasSafeOperations.OwnStrikeReports");
        if (m.ActiveInfiltrations.Any(i => i==null || i.ArmyEmpireIndex!=me || i.TargetGuid is >0 ||
                i.TargetEmpireIndex is int target && !CombatPreviewChecks.KnowsAnyEmpire(view,target) ||
                i.Gains?.LeverageAgainstEmpireIndex is int peer && peer!=i.TargetEmpireIndex))
            return FailOp(out reason, "HasSafeOperations.ActiveInfiltrations");
        if (m.ActiveTradeThefts.Any(t => t.StealerEmpireIndex!=me))
            return FailOp(out reason, "HasSafeOperations.ActiveTradeThefts");
        if (m.ActiveNuclearStrikes.Any(n => !view.Map.ExploredHexTiles.Any(h=>h.TileIndex==n.TargetTileIndex &&
                h.Column==n.TargetColumn && h.Row==n.TargetRow) ||
                n.InstigatorEmpireIndex!=me && n.TargetEmpireIndex!=me && !visible.Contains(n.TargetTileIndex)))
            return FailOp(out reason, "HasSafeOperations.ActiveNuclearStrikes");
        if (m.CompletedRansacks==null || m.CompletedRansacks.Any(r=>!FieldIdentity.OwnRansackResult(view,r)) ||
            m.CompletedRansacks.GroupBy(r=>(r.ArmyGuid,r.TileIndex,r.TurnCompleted)).Any(g=>g.Count()!=1))
            return FailOp(out reason, "HasSafeOperations.CompletedRansacks");
        if (m.ActiveRansacks.Any(r=>r==null || r.TurnCompleted.HasValue) ||
            m.ActiveRansacks.Any(r => r.ArmyEmpireIndex!=me && (!visible.Contains(r.TileIndex) ||
                !m.VisibleForeignArmies.Exists(a => a.ArmyGuid==r.ArmyGuid && a.TileIndex==r.TileIndex))))
            return FailOp(out reason, "HasSafeOperations.ActiveRansacks");
        if (m.VisibleForeignArmies.Any(a=>a.Units==null || a.Units.Any(u=>!Public(u)) ||
                !string.IsNullOrEmpty(a.ActiveOvertimeAction) || a.OvertimeRemainingTurns!=null || a.Upkeep!=null || a.UpkeepExact!=null ||
                a.GoToDestinationTileIndex!=null || a.GoToDestinationTurn!=null || a.OvertimeTurnsEstimatedAtStart!=null ||
                !string.IsNullOrEmpty(a.State) || !string.IsNullOrEmpty(a.Flags) || a.IsIntelGatherer!=null ||
                a.StealthValue!=null || a.StealthMax!=null || a.StealthDetection!=null || a.IsInvisible!=null ||
                a.IsLostAtSea!=null || a.IsLostAtSeaFatal!=null || a.TurnsBeforeDyingInDeepWater!=null ||
                a.LostAtSeaDamageRatio!=null || a.AircraftCarrierArmyGuid!=null || a.MercenaryDurationInTurns!=null ||
                a.NomadicGrowthStock!=null || a.NomadicGrowthLimit!=null || a.AvailableUnitTags?.Count>0 ||
                a.CanUpgradeAnyNow!=null || a.UpgradeReadyUnitCount!=null || a.UpgradeCandidateUnitCount!=null ||
                a.UpgradeBudgetLimited!=null || a.UpgradeTotalCost!=null || a.HasUpgradeRightHere!=null ||
                a.CanHealNow!=null || a.HealCostKnown!=null || a.HealCost!=null || !string.IsNullOrEmpty(a.HealFailureReason) ||
                !string.IsNullOrEmpty(a.UpgradeFailureFlags) || !string.IsNullOrEmpty(a.HealFailureFlags) ||
                a.IsLocked!=null || a.IsAutoExplore!=null || a.OwnCondition!=null || a.HealMasks!=null ||
                a.UpgradeMasks!=null || a.HealCostExact!=null))
            return FailOp(out reason, "HasSafeOperations.ForeignArmyLeak");
        if (m.VisibleForeignSquadrons.Any(a=>a.Units==null || a.Units.Any(u=>!Public(u)) ||
                a.OwnCarrierArmyGuid!=null || a.OwnRosterVerified!=null || a.OwnHealthRegen!=null ||
                a.OwnStealthValueExact!=null || a.OwnStealthMaxExact!=null || a.OwnStealthRegenExact!=null ||
                a.OwnTurnsToReplenishStealth!=null || a.OwnTurnsToDepleteStealth!=null || a.OwnStealthRegenFailures!=null ||
                a.OwnUncoveredCauseFlags!=null || a.OwnAirfieldDistrictGuid!=null || a.OwnAirfieldStatus!=null ||
                a.OwnAirfieldInactiveFlags!=null || a.OwnPatrolQueuedUnitGuids!=null || a.OwnAwakeState!=null || a.OwnSquadronType!=null || a.CanFlyWholeSquadronNow!=null || a.OwnPatrolCoveredTerritoryIndices!=null ||
                a.OwnStealthDetection!=null || a.IsInvisible!=null || a.IsLockedByBattle!=null || a.IsLockedByAirStrike!=null ||
                !string.IsNullOrEmpty(a.SquadronState) || a.MovementRatio!=null || a.MovementRatioExact!=null || a.Upkeep!=null || a.UpkeepExact!=null))
            return FailOp(out reason, "HasSafeOperations.ForeignSquadronLeak");
        foreach (var peer in view.Diplomacy.KnownMinorFactions)
        {
            if (peer.CampRequests==null || peer.CampRequests.Any(q=>!MinorArmyRules.Bound(view,peer.MinorEmpireIndex,q)) ||
                peer.CampRequests.Select(q=>q.ArmyGuid).Distinct().Count()!=peer.CampRequests.Count)
                return FailOp(out reason, "HasSafeOperations.CampRequests");
        }
        var ids=new HashSet<ulong>();
        foreach (var s in m.OwnSquadrons)
        {
            if (s.SquadronGuid==0 || !ids.Add(s.SquadronGuid) ||
                s.OwnCarrierArmyGuid is ulong parent && FieldOperationRules.Army(view,parent)?.TileIndex!=s.TileIndex ||
                s.OwnRosterVerified==true && (s.UnitCount<=0 || s.UnitCount!=s.Units.Count ||
                    s.Units.Any(u=>u.UnitGuid==null || u.UnitGuid==0) || s.Units.Select(u=>u.UnitGuid).Distinct().Count()!=s.UnitCount))
                return FailOp(out reason, "HasSafeOperations.OwnSquadron");
        }
        return true;
    }

    internal static bool HasSafeProjects(EmpireCompleteHumanView view, HashSet<int> visible)
    {
        var meta = view.Meta;
        bool current=Version.TryParse(meta.BridgeVersion,out var release) && release>=new Version(0,6,20);
        bool Known(int? owner) => !owner.HasValue || !current && owner==-1 || DiplomaticViewerRules.KnowsMajor(meta,owner.Value);
        var state = view.WondersAndProjects;
        if (state?.EmpireWideConstructions == null || state.ArtificialWonders == null || state.CompetitiveDeeds == null ||
            !NationalProjectReadings.Scoped(view))return false;
        foreach (var row in state.EmpireWideConstructions)
        {
            if (row.EmpireIndex == meta.EmpireIndex) continue;
            if (!ProjectViewerRules.VisibleSite(meta, row.EmpireIndex, row.TileIndex, visible.Contains) ||
                !(row.VisibleSiteOnly==true && row.Status==null ||
                  row.VisibleSiteOnly==null && row.Status=="Visible") || row.PresentationFailureFlags!=null ||
                row.ProjectReference!=null || row.Cost.HasValue || row.InvestedResource.HasValue || row.Invested.HasValue ||
                row.CostExact.HasValue || row.InvestedExact.HasValue || row.ProductionInvestedRatio.HasValue ||
                row.InvestedPercent.HasValue || row.ProgressPercent.HasValue || row.ProductionGainPerTurn.HasValue || row.ProductionGainPerTurnExact.HasValue ||
                row.ProductionGainRatio.HasValue || row.RawProductionTimer.HasValue ||
                row.NumberOfRemainingProductionTurns.HasValue || row.ProductionTimeState!=null ||
                row.RemainingTurns.HasValue || row.IsFrozen.HasValue || row.CanCancelNow.HasValue || row.ParticipantsObserved.HasValue || row.PoolAllocationIndex >= 0 ||
                !string.IsNullOrEmpty(row.FailureFlags) || row.ParticipatingSettlementGuids.Count > 0) return false;
        }
        foreach (var row in state.ArtificialWonders)
        {
            if (row==null || current && (row.ClaimerEmpireIndex!=row.ClaimedByEmpireIndex ||
                row.IsClaimedByViewer!=(row.ClaimerEmpireIndex==meta.EmpireIndex) ||
                row.CanPlaceNow.HasValue!=(row.PlacementCheckKnown==true) ||
                row.PlacementCheckKnown==false ||
                row.Status=="Unclaimed" && (row.ClaimerEmpireIndex.HasValue || row.CurrentEmpireIndex.HasValue ||
                    row.IsBuilt || row.IsInConstruction) ||
                row.CanClaimNow && (row.Status!="Unclaimed" || row.ClaimCheckKnown!=true ||
                    row.ClaimFailureFlags!="None")))return false;
            if (!Known(row.ClaimerEmpireIndex) || !Known(row.ClaimedByEmpireIndex) || !Known(row.CurrentEmpireIndex))
                return false;
            int? owner = row.CurrentEmpireIndex is not >=0 && !row.IsBuilt ? row.ClaimerEmpireIndex : row.CurrentEmpireIndex;
            if (owner == meta.EmpireIndex) continue;
            if (ProjectViewerRules.HasPrivateProgress(row) || row.ProductionCostSource=="L1Ewc" ||
                row.EmpireWideConstructionIndex >= 0 || row.PlacementSettlementGuid != 0 ||
                !string.IsNullOrEmpty(row.PlacementSettlementName)) return false;
            if (row.BuiltTileIndex >= 0 && !ProjectViewerRules.VisibleSite(meta, owner, row.BuiltTileIndex, visible.Contains))
                return false;
            if (row.Row < 0 && row.Column < 0) continue;
            if (row.Row < 0 || row.Column < 0 || row.Row >= meta.WorldHeight || row.Column >= meta.WorldWidth) return false;
            long tile = (long)row.Row * meta.WorldWidth + row.Column;
            if (tile > int.MaxValue || (row.BuiltTileIndex >= 0 && tile != row.BuiltTileIndex) ||
                !ProjectViewerRules.VisibleSite(meta, owner, (int)tile, visible.Contains)) return false;
        }
        return DeedVisibility.Scoped(view);
    }

    internal static bool ExploredSite(HexTileCompleteState? tile) =>
        tile?.VisibilityState is "LiveVisible" or "ExploredFogged" or "Detected";

    // The host overview contains all seats. Supply only rows already present on this player's leaderboard.
    internal static Dictionary<int, (int EraStarsCount, int EraStarsRequired)> KnownStars(
        EmpireCompleteHumanView view, IReadOnlyDictionary<int, (int EraStarsCount, int EraStarsRequired)> standings) =>
        standings.Where(pair => DiplomaticViewerRules.KnowsMajor(view.Meta, pair.Key))
                 .ToDictionary(pair => pair.Key, pair => pair.Value);

    // An already-ready player can still be asked to respond to late combat.
    // A clean transition to exactly the next turn expires that reply. The new
    // snapshot must never be merged or returned to the old tool session.
    internal static bool NextTurnAfterReady(EmpireCompleteHumanView? before,EmpireCompleteHumanView? after,
        int seat,int turn,bool afterReady) =>
        afterReady && seat>=0 && turn>=0 && turn<int.MaxValue && before?.Meta is {} a && after?.Meta is {} b &&
        a.EmpireIndex==seat && b.EmpireIndex==seat && a.Turn==turn && b.Turn==turn+1 &&
        !string.IsNullOrEmpty(a.GameId) && b.GameId==a.GameId && !string.IsNullOrEmpty(a.LoadId) && b.LoadId==a.LoadId &&
        a.WorldWidth>0 && a.WorldWidth==b.WorldWidth && a.WorldHeight>0 && a.WorldHeight==b.WorldHeight &&
        a.WorldWrap==b.WorldWrap && a.NumberOfMajorEmpires==b.NumberOfMajorEmpires && seat<a.NumberOfMajorEmpires &&
        b.SandboxFrame>a.SandboxFrame && SupportsLiveOrders(a.BridgeVersion) && a.BridgeVersion==b.BridgeVersion &&
        after.Map?.HexTilesIncluded==true && after.UnavailableSections?.Count==0;

    // An absent legacy GUID proves neither identity nor a mismatch. The turn
    // boundary and loss-of-control checks retain their own dispositions.
    internal static bool LiveOwnerConflict(EmpireCompleteHumanView? before,EmpireCompleteHumanView? after) =>
        before?.Meta is {IsAlive:true,EmpireGuid:>0} a && after?.Meta is {IsAlive:true,EmpireGuid:>0} b &&
        a.EmpireGuid!=b.EmpireGuid && !string.IsNullOrWhiteSpace(a.GameId) && !string.IsNullOrWhiteSpace(a.LoadId) &&
        SameFrameCoordinates(before,after) && SupportsLiveOrders(a.BridgeVersion) && SupportsLiveOrders(b.BridgeVersion);

    internal static bool SameFrameScope(EmpireCompleteHumanView? before, EmpireCompleteHumanView? after) =>
        SameFrameCoordinates(before,after) && !LiveOwnerConflict(before,after);

    private static bool SameFrameCoordinates(EmpireCompleteHumanView? before, EmpireCompleteHumanView? after)
    {
        return before?.Meta is { } a && after?.Meta is { } b &&
               a.EmpireIndex >= 0 && a.EmpireIndex == b.EmpireIndex &&
               a.Turn == b.Turn && a.GameId == b.GameId && a.LoadId == b.LoadId &&
               a.WorldWidth == b.WorldWidth && a.WorldHeight == b.WorldHeight && a.WorldWrap == b.WorldWrap;
    }
}
