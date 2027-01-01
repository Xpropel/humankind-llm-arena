using System.Globalization;
using System.Text;
using System.Text.Json;
using HumankindArena.Contracts;

namespace HumankindArena.CliHost;

public static partial class LiveMapDatabase
{
    // =========================================================================
    // 5. Sub-Tool 2: map_city (3-Tier City Spatial Footprint & Engine Placement Breakdown)
    // =========================================================================
    public const int DefaultMapCityPlacementPageSize = 24;
    private const string SharedQueueProgressNote = "- Shared participation. Progress refers to the project total. Count it once across cities. This city's cumulative contribution is unknown.";

    internal static bool QueueMenuRestriction(string? flags) =>
        flags?.Split([',','|'],StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .Any(f=>f.Equals("ConstructionOnValidTiles",StringComparison.OrdinalIgnoreCase) ||
                    f.Equals("UniqueConstructibleInConstruction",StringComparison.OrdinalIgnoreCase))==true;

    // Null preserves the existing explicit blocked label. Missing flags and a
    // clear flag mask say nothing about whether a queued row will complete.
    private static string? MapQueueRead(EmpireCompleteHumanView view,QueuedConstructionDto row)
    {
        string flags=string.IsNullOrWhiteSpace(row.FailureFlags)?"?":row.FailureFlags;
        if(row.Presentation?.Frozen==true)return $"QueueFlags={flags} UI Frozen=True";
        return flags=="?" || flags.Equals("None",StringComparison.OrdinalIgnoreCase)
            ? "QueueFlags="+flags : QueueSiteStatus(view,row);
    }

    public static int ResolvePlacementPageSize(int totalItems, int? explicitPageSize = null, bool highCapacity = false)
    {
        if (explicitPageSize is int ps && ps > 0)
            return ps;
        if (highCapacity)
            return Math.Max(DefaultMapCityPlacementPageSize, Math.Max(1, totalItems));
        return DefaultMapCityPlacementPageSize;
    }

    public static string ExecuteMapCity(EmpireCompleteHumanView view, string? cityOrTerrId, string? previewItem, bool compact = false, bool freeOnly = false, CityPlacement? live = null, int page=1) =>
        ExecuteMapCity(view, cityOrTerrId, previewItem, compact, freeOnly, live, page, pageSize: null, highCapacity: false);

    public static string ExecuteMapCity(EmpireCompleteHumanView view, string? cityOrTerrId, string? previewItem, bool compact, bool freeOnly, CityPlacement? live, int page, int? pageSize, bool highCapacity = false)
    {
        var m = view.Meta;
        bool showedPage=page==1;
        var appearedSet = BuildAppearedResourceSet(view);
        var hexMap = BuildHexLookup(view);
        bool? investorScope = null;

        var (ownSettlement, foreignTerr, ambiguous) = ResolveMapCity(view, cityOrTerrId);
        if (ambiguous) return MapIdentity.Ambiguous;

        var sb = new StringBuilder(8192);

        if (ownSettlement != null)
        {
            if (!string.IsNullOrWhiteSpace(previewItem) && NationalProjectReadings.OwnFamily(view,previewItem.Trim()))
                return "ERROR: A national project family has no placement cursor. Inspect this family and choose an exact city catalogue definition.";
            string sName = MapIdentity.Name(ownSettlement.Name, $"Settlement_{ownSettlement.SettlementGuid}");
            var terrSet = GetSettlementTerritorySet(ownSettlement);
            var ownedTerrDtos = view.Map.ExploredTerritories.Where(t => terrSet.Contains(t.TerritoryIndex)).ToList();
            var settlementExploredHexes = hexMap.Values.Where(h => terrSet.Contains(h.TerritoryIndex)).ToList();
            var urbanExtensions = ownSettlement.Districts
                .Where(d => string.Equals(d.DistrictType, "Extension", StringComparison.OrdinalIgnoreCase))
                .OrderBy(d => d.TileIndex)
                .ToList();
            var exploitationHalo = ownSettlement.Districts
                .Where(d => string.Equals(d.DistrictType, "Exploitation", StringComparison.OrdinalIgnoreCase))
                .ToList();
            var queuedSites = ownSettlement.ConstructionQueue
                .Where(q => q.TargetTileIndex >= 0)
                .ToList();

            var occupiedTiles = urbanExtensions.Select(d => d.TileIndex)
                .Concat(exploitationHalo.Select(d => d.TileIndex))
                .Concat(queuedSites.Select(q => q.TargetTileIndex))
                .ToHashSet();

            var untouchedLandHexes = settlementExploredHexes
                .Where(h => !h.IsWater && !occupiedTiles.Contains(h.TileIndex) && !string.Equals(h.MovementType, "Mountain", StringComparison.OrdinalIgnoreCase))
                .ToList();

            if (compact && !string.IsNullOrWhiteSpace(previewItem))
            {
                sb.AppendLine($"## Compact Placement Preview —{sName} (`cityId={ownSettlement.SettlementGuid}`, Status=`{ownSettlement.Status}`, Terrs=`[{string.Join(",", terrSet)}]`)");
            }
            else
            {
                sb.AppendLine($"## 3-Tier Spatial Footprint —{sName} (`cityId={ownSettlement.SettlementGuid}`, Status=`{ownSettlement.Status}`{(ownSettlement.IsCapital ? ", CAPITAL" : "")})");
                sb.AppendLine($"### Tier 1: Sovereign Territorial Jurisdiction");
                sb.AppendLine($"- **Controlled Territories ({terrSet.Count})**: Main=`Terr#{ownSettlement.MainTerritoryIndex}`, All=`[{string.Join(", ", ownedTerrDtos.Select(t => $"Terr#{t.TerritoryIndex} {MapIdentity.Name(t.Name)} ({settlementExploredHexes.Count(h=>h.TerritoryIndex==t.TerritoryIndex)} observed hexes{(KnownCulture(view,t.DominantCultureEmpireIndex) ? $", CultureDom=E{t.DominantCultureEmpireIndex}" : "")})"))}]`");
                sb.AppendLine($"- **Observed jurisdiction**: `{settlementExploredHexes.Count}` hexes");
                if (string.IsNullOrWhiteSpace(previewItem) && MapOrderNotes.Captured(view,ownSettlement) is {Length:>0} notice)
                    sb.AppendLine(notice);
                string terrainFeatSummary = FormatCityTerrainFeatureSummary(ownSettlement, settlementExploredHexes);
                if (!string.IsNullOrEmpty(terrainFeatSummary))
                    sb.AppendLine($"- **Explored Terrain Features in Jurisdiction (Visual Map Parity)**: {terrainFeatSummary}");

                sb.AppendLine($"### Tier 2: Built Urban Sprawl (`{urbanExtensions.Count}` Built Quarters, `{queuedSites.Count}` Queued Map Sites)");
                if (string.Equals(ownSettlement.Status, "BeingSettled", StringComparison.OrdinalIgnoreCase))
                {
                    string etaPart = SettlingQueueEstimate.Read(view,ownSettlement) is {} estimate
                        ? $" **SettlingProgress**: `{estimate.Progress}` Ind (**`{estimate.Duration}` turn(s) remaining**, estimate only)."
                        : string.Empty;
                    sb.AppendLine($"- _Settling Status Note (`BeingSettled`).{etaPart} Camp completion unconfirmed. Recheck status and action eligibility._");
                }
                foreach (var d in urbanExtensions)
                {
                    sb.AppendLine(FormatMapCityBuiltQuarterRow(view, ownSettlement, d, hexMap));
                }
                if (ownSettlement.ConstructionQueue.Count > 0) sb.AppendLine("- " + ConstructionQueueTiming.Legend);
                string battleBlockBanner = FormatMapCityBattleBlockBanner(view, ownSettlement);
                if (battleBlockBanner.Length > 0) sb.AppendLine(battleBlockBanner);
                foreach (var q in ownSettlement.ConstructionQueue)
                {
                    var timing = ConstructionQueueTiming.For(q, ownSettlement, view);
                    string qLabel = OfficialEnglishLocalization.FormatDefinitionLabel(q.LocalizedName, q.DefinitionName);
                    string siteTag = q.TargetTileIndex >= 0 ? $"`({q.TargetColumn},{q.TargetRow})`" : "`[City-Wide / Non-Map]`";
                    string qValidity = MapQueueRead(view,q) is string facts ? $" | {facts}" :
                        $" | Status=`QueuedBlocked[{q.FailureFlags}]`";
                    string? qFx = q.TargetTileIndex < 0 ? ResolveMapCityEffectDescription(view, q.DefinitionName, 140) : null;
                    sb.AppendLine($"- {siteTag} **[QUEUED #{q.QueueIndex}] {qLabel}**{qValidity} | Progress `{timing.Progress}` Ind (~`{timing.Duration}` turns for this row{timing.PooledTag()}){timing.Observation}{timing.ParticipationNote(view,ownSettlement,q)}{(string.IsNullOrWhiteSpace(qFx) ? "" : $" | Effect: {qFx}")}");
                }

                sb.AppendLine($"### Tier 3: Active Exploitation Halo vs. Untouched Territory Land");
                sb.AppendLine($"- **Actively Exploited Halo Hexes**: `{exploitationHalo.Count}` hexes harvested around built Quarters | **Untouched Walkable Land Hexes**: `{untouchedLandHexes.Count}` hexes not yet reached by any Quarter");

                var urbanExtensionTiles = urbanExtensions.Select(d => d.TileIndex).ToHashSet();
                var unbuiltDeposits = ownedTerrDtos
                    .SelectMany(t => CollectRevealedTerritoryDeposits(view, t, appearedSet, hexMap))
                    .Where(d => UnextractedDeposit(view, d, urbanExtensionTiles.Contains(d.TileIndex)))
                    .ToList();
                if (unbuiltDeposits.Count > 0)
                {
                    sb.AppendLine("- **Unbuilt Discovered Resource Deposits in Jurisdiction**: " + string.Join("; ", unbuiltDeposits.Select(d =>
                    {
                        string rId = RevealedResourceId(d.ResourceName, appearedSet);
                        string rTitle = OfficialEnglishLocalization.ResolveOfficialTitle(rId, d.LocalizedResourceName) ?? rId;
                        var sites=ownSettlement.DepositDevelopmentOptions?.Where(option=>option.TileIndex==d.TileIndex &&
                            option.DepositIndex==d.DepositIndex && option.TerritoryIndex==d.TerritoryIndex &&
                            RevealedResourceId(option.ResourceName,appearedSet)==rId).Take(2).ToList();
                        string? extDef=sites?.Count==1 ? sites[0].ExtractorDefinitionName : null;
                        if(appearedSet is not PlayerResourceKeys && string.IsNullOrEmpty(extDef))
                            extDef=rId.StartsWith("Strategic",StringComparison.OrdinalIgnoreCase)?$"Extension_Base_{rId}":"Extension_Base_Luxury";
                        string extractor=string.IsNullOrEmpty(extDef)?"":$", extractor `{extDef}`";
                        return $"{rTitle} (`{rId}`) @ **({d.Column},{d.Row})** [Terr#{d.TerritoryIndex}{DepositStateTag(view, d, hexMap, ref investorScope)}{extractor}]";
                    })));
                }
            }

            // Batch 2 (P0-B) + v0.6.9 (FB#9): per-deposit diagnostics for own camps/cities (viewer-own only;
            // non-Merchant Cities route via city_queue with IndustryCost; Camps & Merchant use develop_deposit).
            if (ownSettlement.DepositDevelopmentOptions != null &&
                ownSettlement.DepositDevelopmentOptions.Count > 0 &&
                !(compact && !string.IsNullOrWhiteSpace(previewItem)))
            {
                AppendMapCityDepositSection(sb, ownSettlement, view, m.WorldWidth);
            }

            // Optional Unmodified Engine Placement Breakdown for previewItem
            if (!string.IsNullOrWhiteSpace(previewItem))
            {
                var ac=CityPlacement.ResolveDefinition(ownSettlement,previewItem.Trim(),out bool multiple);
                if (multiple)return "ERROR: Ambiguous catalogue entry. Use one unique DefinitionName for this city.";
                if(live?.Current(view,ownSettlement,ac)!=true && NoDistrictMetadata(view,ac))
                {
                    string terraNote = string.Equals(ac?.Category, "Terraformation", StringComparison.OrdinalIgnoreCase)
                        ? $" `{ac!.DefinitionName}` is a Terraformation constructible (not an ExtensionDistrict), so `RequestDistrictPlacementEvaluation` / `map_city` has no district placement grid; query native explored-only tiles via `view_panel(tab=\"cities\", targetId=\"{ownSettlement.SettlementGuid}:terraformation:{ac.DefinitionName}\")` (`RequestTerraformationPlacementEvaluation`) or check `view_panel(tab=\"cities\", targetId=\"{ownSettlement.SettlementGuid}:catalog\")`."
                        : " The menu entry has no district placement data.";
                    return "ERROR [PlacementUnverified] NoDistrictMetadata." + terraNote + " " + DistrictMenu(view, ownSettlement);
                }
                if(live?.Current(view,ownSettlement,ac)==true)ac=live.Build;
                else live=null;
                sb.AppendLine();
                if (ActionAvailabilityEvaluator.SupportsBridgeVersion(view,0,6,17) && live==null)
                {
                    var cards=view.WondersAndProjects.ArtificialWonders.Where(w=>
                        string.Equals(w.DefinitionName,ac?.DefinitionName??previewItem.Trim(),StringComparison.OrdinalIgnoreCase))
                        .Take(2).ToArray();
                    if (cards.Length==1 && !cards[0].IsInConstruction && !cards[0].IsBuilt)
                    {
                        var card=cards[0];
                        if (!showedPage) return "ERROR [InvalidPage] This wonder card has one page. Omit page or use page=1.";
                        ExplainWonderCard(sb,view,ownSettlement,card,cityOrTerrId,previewItem,compact);
                        sb.AppendLine($"### {card.DefinitionName} · {card.Status}");
                        sb.AppendLine("- Placement · "+ActionAvailabilityEvaluator.FormatWonderEngineRequirements(card));
                        if (!string.IsNullOrWhiteSpace(card.SpecialEffectsText))sb.AppendLine("- "+card.SpecialEffectsText);
                        if (!string.IsNullOrWhiteSpace(card.ClaimFailureFlags))sb.AppendLine("- Claim flags · "+card.ClaimFailureFlags);
                        sb.AppendLine(card.IsClaimedByViewer
                            ? "No current placement list was verified for this city."
                            : "A city placement list requires your own claim.");
                        return sb.ToString().TrimEnd();
                    }
                }
                if (ActionAvailabilityEvaluator.SupportsBridgeVersion(view,0,6,19) &&
                    ownSettlement.Status=="City" && ownSettlement.SettlementGuid!=0 &&
                    EnginePanelInspector.StartsProject(ac) && ac!.ProviderEmpireIndex>=-1 &&
                    (ac.ProviderEmpireIndex<0 || ac.ProviderEmpireIndex==m.EmpireIndex) &&
                    (ac.IsArtificialWonder!=true || live!=null))
                    sb.AppendLine($"- Project site operation `city_queue(cityId=\"{ownSettlement.SettlementGuid}\", op=\"start_shared\", item=\"{ac.DefinitionName}\", x, y)`. "+
                        "Choose confirmed coordinates. Contributing production is a separate order.");
                if (!string.IsNullOrWhiteSpace(ac?.PlacementRequirements))
                    sb.AppendLine("- Placement · "+ac.PlacementRequirements);
                if (ac == null)
                {
                    string reqTrim = previewItem.Trim();
                    string reqParent = OfficialEnglishLocalization.ResolveParentEmpireWideDefinitionName(reqTrim);
                    var matchingActiveEwc = view.WondersAndProjects.EmpireWideConstructions.FirstOrDefault(ew =>
                        ew.EmpireIndex == m.EmpireIndex &&
                        ew.Cost >= 0f &&
                        !string.Equals(ew.Status, "Finished", StringComparison.OrdinalIgnoreCase) &&
                        (ew.DefinitionName.Equals(reqParent, StringComparison.OrdinalIgnoreCase) ||
                         ew.DefinitionName.Equals(reqTrim, StringComparison.OrdinalIgnoreCase) ||
                         (OfficialEnglishLocalization.ResolveOfficialTitle(ew.DefinitionName, ew.LocalizedName) ?? string.Empty).Equals(reqTrim, StringComparison.OrdinalIgnoreCase)));
                    var matchingWonder = view.WondersAndProjects.ArtificialWonders.FirstOrDefault(w =>
                        w.DefinitionName.Equals(reqParent, StringComparison.OrdinalIgnoreCase) ||
                        w.DefinitionName.Equals(reqTrim, StringComparison.OrdinalIgnoreCase) ||
                        (OfficialEnglishLocalization.ResolveOfficialTitle(w.DefinitionName, w.LocalizedName) ?? string.Empty).Equals(reqTrim, StringComparison.OrdinalIgnoreCase));

                    if (matchingActiveEwc != null)
                    {
                        bool currentWonder=m.BridgeVersion=="0.6.20" && (matchingActiveEwc.IsArtificialWonder ?? (matchingWonder!=null));
                        if(showedPage && currentWonder && (!reqTrim.Equals(matchingActiveEwc.DefinitionName,StringComparison.OrdinalIgnoreCase) || !SharedQueueRead.SingleParent(view,matchingActiveEwc)))
                            return sb.AppendLine("- Shared project identity unconfirmed. Recheck view_panel(tab=\"wonders\").").ToString().TrimEnd();
                        int ewcX = m.WorldWidth > 0 ? matchingActiveEwc.TileIndex % m.WorldWidth : 0;
                        int ewcY = m.WorldWidth > 0 ? matchingActiveEwc.TileIndex / m.WorldWidth : 0;
                        string partDef = matchingActiveEwc.ParticipationDefinitionName;
                        string? wDesc = ResolveMapCityEffectDescription(view, matchingActiveEwc.DefinitionName, 220);
                        sb.AppendLine($"### Shared Wonder / Holy Site Already Placed —{OfficialEnglishLocalization.FormatDefinitionLabel(matchingActiveEwc.LocalizedName, matchingActiveEwc.DefinitionName)} @ `({ewcX},{ewcY})`");
                        // v0.6.7 (C-H4/B-H6): own row → canonical engine Invested amount; unknown stays Unknown.
                        string sharedProgress=ConstructionDuration.ProjectProgress(matchingActiveEwc);
                        sb.AppendLine($"- **Shared Progress**: `{sharedProgress}` Ind (`Status={matchingActiveEwc.Status}`) —already placed on the map! No new placement hex is needed.");
                        // Batch 2 (P0-B): engine shared-project progress (own rows carry it; foreign rows stay -1/empty).
                        var ewcProgressParts = new List<string>(6);
                        if (matchingActiveEwc.ProgressLabel() is string progress)
                            ewcProgressParts.Add(progress);
                        if (matchingActiveEwc.TimerState()=="NoFiniteEstimate" || matchingActiveEwc.RemainingTurns==int.MaxValue)
                            ewcProgressParts.Add("RemainingTurns=`no finite ETA`");
                        else if (matchingActiveEwc.TimerState()=="Frozen" || matchingActiveEwc.RemainingTurns == -2)
                            ewcProgressParts.Add("RemainingTurns=`FROZEN`");
                        else if (matchingActiveEwc.RemainingTurns >= 0)
                            ewcProgressParts.Add($"RemainingTurns=`{matchingActiveEwc.RemainingTurns}`");
                        if (matchingActiveEwc.ProductionGainPerTurn >= 0f)
                            ewcProgressParts.Add($"GainPerTurn=`{matchingActiveEwc.ProductionGainPerTurn:0.0##}` Ind");
                        if (matchingActiveEwc.IsFrozen==true)
                            ewcProgressParts.Add("IsFrozen=`true`");
                        if (!string.IsNullOrWhiteSpace(matchingActiveEwc.FailureFlags) &&
                            !matchingActiveEwc.FailureFlags.Equals("None", StringComparison.OrdinalIgnoreCase))
                            ewcProgressParts.Add($"FailureFlags=`{matchingActiveEwc.FailureFlags}`");
                        if (matchingActiveEwc.ParticipatingSettlementGuids != null && matchingActiveEwc.ParticipatingSettlementGuids.Count > 0)
                        {
                            var participantNames = matchingActiveEwc.ParticipatingSettlementGuids
                                .Select(g => view.Settlements.FirstOrDefault(x => x.SettlementGuid == g))
                                .Where(x => x != null)
                                .Select(x => MapIdentity.Name(x!.Name, $"Settlement_{x.SettlementGuid}"))
                                .ToList();
                            string participants = participantNames.Count > 0
                                ? string.Join(", ", participantNames)
                                : string.Join(",", matchingActiveEwc.ParticipatingSettlementGuids);
                            ewcProgressParts.Add($"ParticipatingCities=`{participants}`");
                        }
                        if (ewcProgressParts.Count > 0)
                            sb.AppendLine($"- **Engine Shared-Project Progress**: {string.Join(" | ", ewcProgressParts)}");
                        if(currentWonder && SharedQueueRead.Detail(view,matchingActiveEwc,ownSettlement,compact) is {Length:>0} detail)
                            sb.AppendLine(detail);
                        else if (!currentWonder && !string.IsNullOrWhiteSpace(partDef) && matchingActiveEwc.ParticipatingSettlementGuids?.Contains(ownSettlement.SettlementGuid) == false)
                            sb.AppendLine($"- **How to Contribute Industry from {sName}**: Call `city_queue(cityId=\"{ownSettlement.SettlementGuid}\", op=\"shared\", item=\"{partDef}\")` (omit `x`,`y`).");
                        if (!string.IsNullOrWhiteSpace(wDesc))
                            sb.AppendLine($"- **Official Engine Effect**: {wDesc}");
                    }
                    else if (matchingWonder != null)
                    {
                        string fameText = EnginePanelInspector.ResolveWonderFameValue(matchingWonder) is float amount
                            ? $"+{amount:0.###}" : "Unknown";
                        string placeHint = OfficialEnglishLocalization.ResolveWonderPlacementHint(matchingWonder);
                        string? wDesc = EnginePanelInspector.ResolveWonderEffectDescription(matchingWonder, 220, bridgePopulatedAny: view.WondersAndProjects.ArtificialWonders.Any(w => w?.EffectLines is { Count: > 0 }), allowLegacyDb: !ActionAvailabilityEvaluator.SupportsBridgeVersion(view, 0, 6, 20));
                        string flags = matchingWonder.ClaimFailureFlags ?? string.Empty;
                        // v0.6.7 (C-M5): a claimable wonder whose engine placement pre-check is a KNOWN 0 is
                        // NOT claimable this turn (`claim_wonder` is pruned) — the reference card must say that
                        // instead of printing "CLAIMABLE NOW" next to the 0-site WARNING (self-contradiction).
                        bool placementBlockedNow = !ActionAvailabilityEvaluator.SupportsBridgeVersion(view,0,6,17) && matchingWonder.CanClaimNow &&
                                                   matchingWonder.ValidPlacementSitesKnown==true &&
                                                   matchingWonder.ValidPlacementSiteCount <= 0;
                        var ownBlocker = view.WondersAndProjects.ArtificialWonders.FirstOrDefault(w =>
                            w.ClaimedByEmpireIndex == m.EmpireIndex &&
                            !string.Equals(w.Status, "Built", StringComparison.OrdinalIgnoreCase) &&
                            !string.Equals(w.Status, "Destroyed", StringComparison.OrdinalIgnoreCase));
                        string reasonCode = matchingWonder.ClaimedByEmpireIndex == m.EmpireIndex && matchingWonder.Status.Equals("InConstruction", StringComparison.OrdinalIgnoreCase)
                            ? "AlreadyPlacedInConstruction"
                            : (matchingWonder.ClaimedByEmpireIndex >= 0
                                ? $"AlreadyClaimedByEmpire(E{matchingWonder.ClaimedByEmpireIndex})"
                                : (placementBlockedNow
                                    ? "NoValidWonderPlacementSite(ValidPlacementSiteCount=0)"
                                    : (flags.Contains("LockedByEra", StringComparison.OrdinalIgnoreCase)
                                        ? "LockedByEra"
                                        : (flags.Contains("OtherArtificialWonder", StringComparison.OrdinalIgnoreCase) && ownBlocker != null
                                            ? $"ClaimedWonderBlocksAllClaims(BlockingWonder={ownBlocker.DefinitionName}[{ownBlocker.Status}])"
                                            : (matchingWonder.CanClaimNow ? "UnclaimedClaimableNow" : $"Unclaimed({flags})")))));
                        var (wIndCost, wIsExactCost) = OfficialEnglishLocalization.ResolveWonderIndustryCost(matchingWonder);
                        string wCostSegment = wIndCost.HasValue
                            ? (wIsExactCost
                                ? $" | **Industry Cost**: `{wIndCost:0.###}` Ind"
                                : $" | **Base Industry Cost**: `{wIndCost:0.###}` Ind (Normal-speed Era base before Empire `%` cost modifiers & GameSpeed)")
                            : string.Empty;
                        string wonderStatusText = matchingWonder.ClaimedByEmpireIndex >= 0
                            ? $"Claimed by E{matchingWonder.ClaimedByEmpireIndex} ({matchingWonder.Status})"
                            : (placementBlockedNow
                                ? "Unclaimed — PLACEMENT BLOCKED (0 engine-valid placement sites; claim_wonder hidden this turn)"
                                : (matchingWonder.CanClaimNow ? "Unclaimed —CLAIMABLE NOW" : $"Unclaimed ({flags})"));
                        sb.AppendLine($"### Cultural Wonder Reference (Pre-Claim Info) —{OfficialEnglishLocalization.FormatDefinitionLabel(matchingWonder.LocalizedName, matchingWonder.DefinitionName)} (Era {ActionAvailabilityEvaluator.ResolveWonderEraIndex(matchingWonder)})");
                        sb.AppendLine($"- **Catalog Reason**: `{reasonCode}` | **Fame on Completion**: **`{fameText}` Fame**{wCostSegment} | **Status**: `{wonderStatusText}`");
                        if (ownBlocker != null && (flags.Contains("OtherArtificialWonder", StringComparison.OrdinalIgnoreCase) || ownBlocker.DefinitionName.Equals(matchingWonder.DefinitionName, StringComparison.OrdinalIgnoreCase)))
                        {
                            sb.AppendLine($"- **Own Active Wonder Blocker**. `{ownBlocker.DefinitionName}` (`Status={ownBlocker.Status}`). Check your active projects and participation in `view_panel(tab=\"wonders\")`.");
                        }
                        sb.AppendLine($"- **Placement Prerequisite**: {placeHint}");
                        if (ActionAvailabilityEvaluator.SupportsBridgeVersion(view,0,6,17))
                        {
                            if (!string.IsNullOrWhiteSpace(matchingWonder.SpecialEffectsText))
                                sb.AppendLine("- "+matchingWonder.SpecialEffectsText);
                            sb.AppendLine("No current placement list was verified for this city.");
                            return sb.ToString().TrimEnd();
                        }
                        // Historical placement previews.
                        // ValidPlacementSiteCount is filled by the read-only engine wonder-placement pre-check;
                        // -1 / NotEvaluated never fabricates a count. Structured L4 requirements replace the
                        // legacy name→terrain heuristic as the authoritative engine summary.
                        sb.AppendLine($"- **Engine Placement Sites**: {ActionAvailabilityEvaluator.FormatWonderPlacementPreviewTag(matchingWonder, view)}");
                        string wonderEngineReq = ActionAvailabilityEvaluator.FormatWonderEngineRequirements(matchingWonder);
                        if (!string.IsNullOrWhiteSpace(wonderEngineReq))
                            sb.AppendLine($"- **Engine Placement Requirements (L4 structured)**: {wonderEngineReq}");
                        if (matchingWonder.ValidPlacementSitesKnown==true && matchingWonder.ValidPlacementSiteCount <= 0 && matchingWonder.CanClaimNow)
                            sb.AppendLine("- **WARNING (`NoValidWonderPlacementSite`)**: the engine preview reports **0** valid placement sites. Check the separate claim flags before committing Influence.");
                        if (!string.IsNullOrWhiteSpace(flags) && !flags.Equals("None", StringComparison.OrdinalIgnoreCase))
                            sb.AppendLine($"- **Claim Blockers (engine flags)**: `{flags}`");
                        if (matchingWonder.CanPlaceNow==true)
                            sb.AppendLine($"- **Placement Entry (already claimed by YOU)**: this wonder is claimed but not yet placed — choose a hex and call `city_queue(cityId=\"{ownSettlement.SettlementGuid}\", op=\"start_shared\", item=\"{matchingWonder.DefinitionName}\", x, y)` (no extra claim/Influence). Check live valid hexes via `map_city(previewItem=\"{matchingWonder.DefinitionName}\")` after the claim refresh.");
                        string preClaimScan = highCapacity
                            ? BuildPreClaimWonderTerrainCheck(ownSettlement, matchingWonder, GetSettlementTerritorySet(ownSettlement), hexMap, appearedSet, m, maxFreeSamples: null, maxAltSamples: null, highCapacity: true)
                            : BuildPreClaimWonderTerrainCheck(ownSettlement, matchingWonder, GetSettlementTerritorySet(ownSettlement), hexMap, appearedSet, m);
                        if (!string.IsNullOrWhiteSpace(preClaimScan))
                            sb.AppendLine($"- **Own-Territory Terrain Check (Visual Map Parity)**: {preClaimScan}");
                        string empireEligibleCities = WonderPlacementSiteRegistry.FormatMapCityEligibleCitiesLineForPolicy(
                            view, ownSettlement, matchingWonder, preClaimScan, hexMap, appearedSet,
                            highCapacity ? PromptBudgetPolicy.HighCapacity1M70 : PromptBudgetPolicy.Legacy80K);
                        if (!string.IsNullOrWhiteSpace(empireEligibleCities))
                            sb.AppendLine($"- **Empire-Wide Eligible Own City & Candidate Site(s) (Pre-Claim)**: {empireEligibleCities}");
                        if (!string.IsNullOrWhiteSpace(wDesc))
                            sb.AppendLine($"- **Official Engine Effect**: {wDesc}");
                        sb.AppendLine("- *Note*: Per HUMANKIND UI rules, exact engine-highlighted hex candidates appear in `map_city` after claiming via `claim_wonder`; use the Own-Territory Terrain Check above to verify matching terrain exists before spending Influence.");
                    }
                    else
                    {
                        var queuedMatch = ownSettlement.ConstructionQueue.FirstOrDefault(q =>
                            q.DefinitionName.Equals(previewItem, StringComparison.OrdinalIgnoreCase) ||
                            string.Equals(OfficialEnglishLocalization.ResolveOfficialTitle(q.DefinitionName, q.LocalizedName), previewItem, StringComparison.OrdinalIgnoreCase));
                        var builtInfraMatch = queuedMatch == null
                            ? ownSettlement.BuiltInfrastructures.FirstOrDefault(bi =>
                                bi.DefinitionName.Equals(previewItem, StringComparison.OrdinalIgnoreCase) ||
                                string.Equals(OfficialEnglishLocalization.ResolveOfficialTitle(bi.DefinitionName, bi.LocalizedName), previewItem, StringComparison.OrdinalIgnoreCase))
                            : null;
                        if (queuedMatch != null)
                        {
                            string qCoord = queuedMatch.TargetTileIndex >= 0 ? $" @ ({queuedMatch.TargetColumn},{queuedMatch.TargetRow})" : " [City-Wide]";
                            var timing = ConstructionQueueTiming.For(queuedMatch, ownSettlement, view);
                            string? qDesc = ResolveMapCityEffectDescription(view, queuedMatch.DefinitionName, 220);
                            string buyMoneyStr = BuyoutLedger.HasMoneyPrice(queuedMatch, view)
                                ? $"`{BuyoutLedger.MoneyAmount(queuedMatch):0.###}` Money"
                                : "N/A";
                            string buyPopStr = BuyoutLedger.HasPopulationPrice(queuedMatch)
                                ? $"`{BuyoutLedger.PopulationAmount(queuedMatch):0.###}` Pop"
                                : "N/A";
                            sb.AppendLine($"### Queued City Construction Preview —{OfficialEnglishLocalization.FormatDefinitionLabel(queuedMatch.LocalizedName, queuedMatch.DefinitionName)} (Already Queued in {sName} at `[#{queuedMatch.QueueIndex}]`{qCoord})");
                            string queueEta=timing.WithheldProjectEstimate ? "(no finite project ETA)" :
                                $"(**~`{timing.Duration}` turn(s)** at {(timing.HasTailTimers ? "city rate " : "")}`{CityReadings.SignedRate(timing.Rate)}` Ind/t){(timing.HasTailTimers ? "" : timing.Observation)}";
                            sb.AppendLine($"- **Progress & Cost**: `{timing.Progress}` Ind {queueEta} | **MoneyBuyout**: {buyMoneyStr} | **PopBuyout**: {buyPopStr}{BuyoutLedger.Influence(queuedMatch,BalanceReading.Influence(view.Economy))}{(queuedMatch.QueueIndex==0 ? BuyoutAsOf.Stamp(view,ownSettlement,queuedMatch) : BuyoutAsOf.QueueAvailability(view,ownSettlement,queuedMatch))}{BuyoutLedger.PanelProgress(view,ownSettlement,queuedMatch,timing,out bool linked)}");
                            if (!timing.IsShared || !string.IsNullOrWhiteSpace(qDesc))
                                sb.AppendLine($"- **Official Engine Effect**: {(string.IsNullOrWhiteSpace(qDesc) ? "City-wide permanent modifier / queued construction." : qDesc)}");
                            if (timing.IsShared){
                                if(linked)sb.AppendLine(SharedQueueProgressNote);
                            }
                            else if (queuedMatch.TargetTileIndex < 0)
                                sb.AppendLine("- **Note**: Non-positionable Infrastructures leave `AvailableConstructions` once queued (only 1 copy can be built per City) —omit `x`,`y` when queueing/editing.");
                        }
                        else if (builtInfraMatch != null)
                        {
                            string? bDesc = ResolveMapCityEffectDescription(view, builtInfraMatch.DefinitionName, 220);
                            sb.AppendLine($"### Built Infrastructure Reference —{OfficialEnglishLocalization.FormatDefinitionLabel(builtInfraMatch.LocalizedName, builtInfraMatch.DefinitionName)} (Already Built in {sName})");
                            sb.AppendLine($"- **Official Engine Effect**: {(string.IsNullOrWhiteSpace(bDesc) ? "Permanent city-wide infrastructure already active in this City." : bDesc)}");
                        }
                        else
                        {
                            if (ActionAvailabilityEvaluator.SupportsBridgeVersion(view,0,6,19))
                                return "ERROR [PlacementUnverified] NoCatalogMatch. No matching city menu entry. "+
                                    DistrictMenu(view,ownSettlement,missingEntry:true)+
                                    MissingCatalogFacts(view,ownSettlement,previewItem);
                            string reqItem = previewItem.Trim();
                            string? refDesc = ResolveMapCityEffectDescription(view, reqItem, 220);
                            string? refTitle = OfficialEnglishLocalization.ResolveOfficialTitle(reqItem);
                            string catalogReason = ResolveMissingCatalogReason(view, ownSettlement, reqItem, null, refTitle, refDesc);
                            sb.AppendLine($"### Placement Preview for `{reqItem}` (`CatalogReason={catalogReason}`). This definition is missing from {sName}'s current menu. Check the city's exact build list and technology unlocks.");
                            if (!string.IsNullOrWhiteSpace(refDesc))
                                sb.AppendLine($"- **Official Engine Effect Reference**: {refDesc}");
                        }
                    }
                }
                else if (!ac.IsAvailable && !(live?.Current(view,ownSettlement,ac)==true && ac.IsPositionable==true))
                {
                    if (ac.Category=="NationalProject")
                    {
                        var quote=CatalogQuote.Preview(view,ac);
                        if (quote.Length>0)sb.AppendLine(quote);
                        string? effect=ResolveMapCityEffectDescription(view, ac.DefinitionName, 240, ac);
                        if (!string.IsNullOrWhiteSpace(effect))sb.AppendLine(effect);
                        sb.AppendLine(EnginePanelInspector.NationalProjectPlacement(view,ac,ownSettlement.SettlementGuid));
                        sb.AppendLine("This city reports the stage unavailable. No site has been selected.");
                        string crossCity = FormatNationalProjectCrossCityDiagnostics(view, ownSettlement, ac, 0);
                        if (crossCity.Length > 0) sb.AppendLine(crossCity);
                        return sb.ToString().TrimEnd();
                    }
                    string lockedPreview=CatalogQuote.Preview(view,ac);
                    if(lockedPreview!="")sb.AppendLine(lockedPreview);
                    string? lockedDesc = ResolveMapCityEffectDescription(view, ac.DefinitionName, 240, ac);
                    var existingQueuedAll = ownSettlement.ConstructionQueue
                        .Where(q => !string.IsNullOrWhiteSpace(ac.DefinitionName) && q.DefinitionName==ac.DefinitionName)
                        .ToList();
                    if (existingQueuedAll.Count>0 && QueueMenuRestriction(ac.FailureFlags))
                    {
                        string queuedSummary;
                        if (existingQueuedAll.Count == 1)
                        {
                            var q0 = existingQueuedAll[0];
                            string qCoord0 = q0.TargetTileIndex >= 0 ? $"({q0.TargetColumn},{q0.TargetRow})" : "[City-Wide]";
                            queuedSummary = $"Already Queued at `[QUEUED #{q0.QueueIndex}] {qCoord0}` (`{ConstructionQueueTiming.For(q0, ownSettlement, view).Progress}` Ind)";
                        }
                        else
                        {
                            string allCoords = string.Join(", ", existingQueuedAll.Select(q =>
                                $"`[QUEUED #{q.QueueIndex}] {(q.TargetTileIndex >= 0 ? $"({q.TargetColumn},{q.TargetRow})" : "[City-Wide]")}` (`{ConstructionQueueTiming.For(q, ownSettlement, view).Progress}` Ind)"));
                            queuedSummary = $"Already Queued ({existingQueuedAll.Count} copies): {allCoords}";
                        }
                        string statusTail = $"New copy unavailable in this menu (`{ac.FailureFlags}`)";
                        sb.AppendLine($"### Placement Preview for {OfficialEnglishLocalization.FormatDefinitionLabel(ac.LocalizedName, ac.DefinitionName)}: {queuedSummary} —{statusTail}.");
                        if (existingQueuedAll.Any(q=>ConstructionQueueTiming.IsParticipation(q,view)))
                            sb.AppendLine(SharedQueueProgressNote);
                        if (!string.IsNullOrWhiteSpace(lockedDesc))
                            sb.AppendLine($"- **Official Engine Effect**: {lockedDesc}");
                        if (!ActionAvailabilityEvaluator.SupportsBridgeVersion(view, 0, 6, 17) &&
                            ac.DefinitionName.Equals("Extension_Base_NaturalReserve", StringComparison.OrdinalIgnoreCase))
                            sb.AppendLine("- **Natural Reserve Placement Rule (`POI_NaturalModifier01..18`)**: `Nature Reserve` (`Extension_Base_NaturalReserve`) has `Unicity=Any` (no per-City or per-Territory copy cap), but can **ONLY** be placed on **Natural Modifier POI** hexes (e.g., Hot Springs, Coral Reefs, Caves, Geysers, Marshlands, Crater Lakes —land or water; ordinary Forest/Woodland/coastal hexes are NOT eligible).");
                        foreach (var queued in existingQueuedAll)
                        {
                            string flags=string.IsNullOrWhiteSpace(queued.FailureFlags)?"unknown":queued.FailureFlags;
                            sb.AppendLine($"- Queue #{queued.QueueIndex} | FailureFlags={flags} | Frozen={queued.Presentation?.Frozen.ToString()??"unknown"}");
                        }
                        sb.AppendLine("- Catalog flags concern new copies. Completion of queued rows is unconfirmed.");
                    }
                    else
                    {
                        string lockExtra = (ac.FailureFlags?.Contains("NotEnoughLuxuryResources", StringComparison.OrdinalIgnoreCase) ?? false)
                            ? EnginePanelInspector.FormatWondrousSupremacyLockNote(ac.DefinitionName, view)
                            : string.Empty;
                        sb.AppendLine($"### Placement Preview for {OfficialEnglishLocalization.FormatDefinitionLabel(ac.LocalizedName, ac.DefinitionName)}: Currently Locked (`{ac.FailureFlags??"unknown"}`{lockExtra}).");
                        if (!string.IsNullOrWhiteSpace(lockedDesc))
                            sb.AppendLine($"- **Official Engine Effect**: {lockedDesc}");
                    }
                }
                else if (ac.IsPositionable==false && CatalogBuyoutInputs.IsSharedParticipation(ac) &&
                    ActionAvailabilityEvaluator.SupportsBridgeVersion(view,0,6,20))
                    AppendSharedParticipation(sb,view,ownSettlement,ac);
                else if (!EnginePanelInspector.RequiresMapHex(ac))
                    AppendCityWideCatalogEntry(sb, view, ownSettlement, ac);
                else
                {
                    var sameDefQueued = queuedSites.Where(q => string.Equals(q.DefinitionName,ac.DefinitionName,StringComparison.OrdinalIgnoreCase)).ToList();
                    if(!ac.IsAvailable)sb.AppendLine($"- Catalog unavailable ({ac.FailureFlags??"unknown"}). Preview only." +
                        (CatalogBuyoutInputs.HasFailureFlag(ac,"ConstructionInsideBattle")
                            ? " Sites and prices do not authorize queuing or direct buyout. Recheck this item when the battle flag clears." : ""));
                    string placementPreview=FormatPlacementCatalogPreview(view,ac,sameDefQueued);
                    if(placementPreview!="")sb.AppendLine(placementPreview);
                    bool requiresLiveVis = HumanTooltipCalculator.LiveVision(ac);
                    int fogExcludedCount = 0;
                    if (requiresLiveVis && ac.ValidPlacementTiles != null)
                    {
                        var queuedTileSetForFog = ownSettlement.ConstructionQueue
                            .Where(q => q.TargetTileIndex >= 0)
                            .Select(q => q.TargetTileIndex)
                            .ToHashSet();
                        fogExcludedCount = ac.ValidPlacementTiles.Count(t =>
                            !queuedTileSetForFog.Contains(t.TileIndex) &&
                            hexMap.TryGetValue(t.TileIndex, out var fhx) &&
                            string.Equals(NormalizeHexVisibilityState(fhx.VisibilityState), "ExploredFogged", StringComparison.OrdinalIgnoreCase));
                    }
                    bool live0620 = ActionAvailabilityEvaluator.SupportsBridgeVersion(view, 0, 6, 20);
                    var validOptions = ResolvePureEngineValidPlacementOptions(ownSettlement, ac, ownedTerrDtos, hexMap, m.WorldWidth, appearedSet, live0620);
                    string turns = ConstructionQueueTiming.CatalogTime(ac, ConstructionQueueTiming.ExactCityRate(ownSettlement));
                    string? distDesc = ResolveMapCityEffectDescription(view, ac.DefinitionName, 240, ac);
                    var ownBuiltExtByTile = ownSettlement.Districts
                        .Where(d => string.Equals(d.DistrictType, "Extension", StringComparison.OrdinalIgnoreCase) && d.TileIndex >= 0)
                        .GroupBy(d => d.TileIndex)
                        .ToDictionary(g => g.Key, g => g.First());
                    int replacesBuiltCount = validOptions.Count(opt => ownBuiltExtByTile.ContainsKey(opt.TileIndex));
                    int freeHexCount = validOptions.Count - replacesBuiltCount;
                    var ownRuinTileSet = ownSettlement.Districts
                        .Where(d => d.TileIndex >= 0 &&
                                    (string.Equals(d.DefinitionName, "Ruin", StringComparison.OrdinalIgnoreCase) ||
                                     string.Equals(d.DistrictType, "Ruin", StringComparison.OrdinalIgnoreCase)))
                        .Select(d => d.TileIndex)
                        .ToHashSet();
                    int ruinCandidateCount = validOptions.Count(opt => ownRuinTileSet.Contains(opt.TileIndex));
                    string ruinCostNote = ruinCandidateCount > 0
                        ? $" [{ruinCandidateCount} ruin site(s). Listed cost is for the item. See EngineBuildTime for site-specific timing.]"
                        : string.Empty;
                    string freeFilterTag = freeOnly
                        ? (freeHexCount == 0
                            ? " | Filter=`freeOnly=true`, CandidatesShownAfterFilter=`0`"
                            : " | Filter=`freeOnly=true`")
                        : string.Empty;
                    string fogExclHdr = fogExcludedCount > 0 ? $" | ExcludedFogged=`{fogExcludedCount}`" : string.Empty;
                    string queuedExclHdr = queuedSites.Count > 0
                        ? $" | AlreadyQueuedMapSites=`{queuedSites.Count}` ({sameDefQueued.Count} same-type)" +
                            (validOptions.Count == 0 ? "" : $" [excluded from Additional TotalValidHexes above{(sameDefQueued.Count > 0 ? $"; TotalInclQueuedSameType=`{validOptions.Count + sameDefQueued.Count}`" : "")}]")
                        : string.Empty;
                    // Batch 2 (P0-B) + Patrol #116 (FB#110): true engine total / truncation / ordering from Bridge;
                    // when freeOnly=true & FreeHexes=0, clarify EngineUnfilteredTotal represents overbuild hexes only.
                    string placementCountTag = string.Empty;
                    if (ac.Category=="NationalProject")
                        placementCountTag=", CatalogueSites=`"+(ac.ValidPlacementTilesTotalCount>=0 ?
                            ac.ValidPlacementTilesTotalCount.Value.ToString(CultureInfo.InvariantCulture):"unknown")+"`";
                    else if (ac.ValidPlacementTilesTotalCount >= 0)
                    {
                        string limitTag = ac.ValidPlacementTilesLimit >= 0 ? $", Limit=`{ac.ValidPlacementTilesLimit}`" : string.Empty;
                        string orderTag = string.IsNullOrWhiteSpace(ac.ValidPlacementTileOrder) ? string.Empty : $", ListOrder=`{ac.ValidPlacementTileOrder}`";
                        string engTotalLabel = (freeOnly && freeHexCount == 0 && replacesBuiltCount > 0 &&
                            ac.ValidPlacementTilesTotalCount == replacesBuiltCount && ac.ValidPlacementTilesTruncated != true)
                            ? $"EngineUnfilteredTotal=`{ac.ValidPlacementTilesTotalCount}` (all ReplacesBuilt overbuilds; 0 Free hexes)"
                            : $"EngineTotal=`{ac.ValidPlacementTilesTotalCount}`";
                        placementCountTag = $", {engTotalLabel}, Truncated=`{(ac.ValidPlacementTilesTruncated is bool cut ? cut ? "true" : "false" : "unknown")}`{limitTag}{orderTag}";
                    }
                    string newCopyHdr = sameDefQueued.Count > 0 ? $"New copy (0 Ind invested; excludes queued #{sameDefQueued.Min(q => q.QueueIndex)} remaining cost/buyout): " : string.Empty;
                    string frameTag = m.SandboxFrame >= 0 ? m.SandboxFrame.ToString(CultureInfo.InvariantCulture) : "unknown";
                    string obsSeqTag = m.SeatObservationSequence is long seatObsSeq ? $", SeatObsSeq=`{seatObsSeq}`" : string.Empty;
                    string freshTag = $" | Turn=`{m.Turn}`, Frame=`{frameTag}`{obsSeqTag}";
                    sb.AppendLine($"### Engine Valid Placement Hexes for {OfficialEnglishLocalization.FormatDefinitionLabel(ac.LocalizedName, ac.DefinitionName)} ({newCopyHdr}Cost=`{ConstructionQueueTiming.CatalogCost(ac)}` Ind{ruinCostNote}, `{turns}` turns, TotalValidHexes=`{validOptions.Count}` | FreeHexes=`{freeHexCount}`, ReplacesBuiltHexes=`{replacesBuiltCount}`{queuedExclHdr}{fogExclHdr}{freeFilterTag}{placementCountTag}{freshTag})");
                    string siteWarning=ExtractorPlacementCheck.Notice(ownSettlement,ac,m.WorldWidth);
                    if(siteWarning.Length!=0)sb.AppendLine("- "+siteWarning);
                    if (ac.Category=="NationalProject" && ac.ValidPlacementTilesTruncated==true)
                        sb.AppendLine("- The city project list is partial. Missing locations remain unconfirmed.");
                    else if (ac.ValidPlacementTilesTruncated==true)
                    {
                        int returnedPlacementCount = ac.ValidPlacementTiles != null ? ac.ValidPlacementTiles.Count : 0;
                        sb.AppendLine($"- **Placement List Truncated (snapshot payload cap; showing `{returnedPlacementCount}` of `{ac.ValidPlacementTilesTotalCount}` engine-valid tiles)**: order=`{(string.IsNullOrWhiteSpace(ac.ValidPlacementTileOrder) ? "unknown" : ac.ValidPlacementTileOrder)}`. A hex missing from the list is **NOT** proven illegal — the engine remains the final authority. Re-run `map_city(cityId=\"{ownSettlement.SettlementGuid}\", previewItem=\"{ac.DefinitionName}\")` to hydrate the full engine list (`EngineFimsSorted`) before concluding a hex is unavailable.");
                    }
                    else if (!string.IsNullOrWhiteSpace(ac.ValidPlacementTileOrder) &&
                             ac.ValidPlacementTileOrder.Equals("EngineFimsSorted", StringComparison.OrdinalIgnoreCase))
                    {
                        sb.AppendLine("- **Placement List Order**: `EngineFimsSorted` — live engine placement evaluation; candidates below follow the engine's own FIMS ranking (same order as the human placement pin).");
                    }
                    if (!string.IsNullOrWhiteSpace(distDesc))
                        sb.AppendLine($"- **Official District Effect**: {distDesc}");
                    bool recorded= !ActionAvailabilityEvaluator.SupportsBridgeVersion(view,0,6,17);
                    if (!recorded)
                    {
                        sb.AppendLine("- TileRawEndowment includes native terrain, rivers and revealed points of interest only. It excludes city and empire effects.");
                        sb.AppendLine("- Select a site with x and y to inspect its own district contribution. Shared desktop totals and rankings cannot be verified for this seat.");
                    }
                    else
                    {
                        if (ac.DefinitionName.StartsWith("Extension_ArtificialWonder_", StringComparison.OrdinalIgnoreCase) ||
                            ac.DefinitionName.StartsWith("Extension_HolySite_", StringComparison.OrdinalIgnoreCase) ||
                            ac.DefinitionName.StartsWith("Extension_NationalProject_", StringComparison.OrdinalIgnoreCase))
                        {
                            sb.AppendLine("- **Placement Preview Scope (`EngineNetDelta`)**: `EngineNetDelta` shows **local hex & adjacency placement-pin yields only** — empire-wide/global Wonder or Project modifiers (such as per-Population or all-Cities effects) are NOT folded into `EngineNetDelta`; inspect `Official District Effect` above, `view_panel(tab=\"wonders\")`, or `inspect_definition` for full empire-wide effects.");
                        }
                        sb.AppendLine("- **Yield Keys (`EngineNetDelta` / `LiveOut`)**: `F`=Food, `I`=Industry, `M`=Money, `S`=Science, `Inf`=Influence, `Fa`=Faith, `Stab`=Stability");
                        bool anyRawTileOnly = validOptions.Any(o => !HasUsableEngineBreakdown(o));
                        if (anyRawTileOnly)
                        {
                            sb.AppendLine("- **RawTileFims Semantics**: `TileRawEndowment:[...]` = **bare terrain FIMS** including rivers and revealed points of interest, excluding empire and city effects, for this candidate hex (`DistrictPlacementOptionDto.RawTileFims`, raw tile endowment) — it is **NOT** the net placement gain. `EngineNetDelta` appears only after live engine placement hydration (call `map_city` with this `previewItem`); never treat `RawTileFims` as a predicted net yield.");
                        }
                    }
                    if (sameDefQueued.Count > 0)
                    {
                        string qStatusList = string.Join(", ", sameDefQueued.Select(q =>
                        {
                            string qSt = MapQueueRead(view,q) ?? $"QueuedBlocked[{q.FailureFlags}]";
                            return $"`[#{q.QueueIndex}]@({q.TargetColumn},{q.TargetRow})={qSt}`";
                        }));
                        sb.AppendLine($"- **Already Queued `{ac.DefinitionName}` Sites (`{sameDefQueued.Count}`, excluded from additional candidates above)**: {qStatusList}");
                    }
                    if(ac.IsPositionable.HasValue)
                    {
                        sb.AppendLine(HumanTooltipCalculator.Rules(ac));
                        if (ac.IsPositionable == true && !string.Equals(ac.Category, "NationalProject", StringComparison.OrdinalIgnoreCase))
                            sb.AppendLine("- **Enqueue Validation Note**: Native `ValidateOrderEnqueueConstructible` returns a bare bool (checking queue cap, position requirement, buyout-only, `ConstructibleHelper.IsValid`, and instant costs). `DistrictPlacementPolicies` flags (such as `AtLeast5FimsDistrictsNeighbours` / `NoPublicOrderDistrictNeighbour`) are AI hints, NOT hard placement blockers — if enqueueing a listed free hex fails, refresh `map_city` and check `ConstructionInsideBattle`, instant cost, or tile validity.");
                    }
                    else if (recorded)
                        sb.AppendLine("- Placement definition unavailable. Check the current engine preview for eligible cells. `Borough.CanBeExtended` depends on the group's contributing districts. A replacement can remove the last contributor. `EngineNetDelta` includes the replaced yields. Recheck displaced workers and current rules after completion.");
                    if (recorded)sb.AppendLine("- Placement Rules | Queued sites are listed separately. SameDistrictAlreadyBuilt blocks a same-type replacement. When reported, EngineNetDelta is the authoritative total net City change at preview time (local hex and adjacency yields, including replaced yields, excluding empire-wide/global modifiers). Check worker displacement separately.");
                    if (fogExcludedCount > 0)
                    {
                        sb.AppendLine($"- **Live Vision Prerequisite (`TileVisibilityPrerequisite=Visible`)**: Excluded `{fogExcludedCount}` `ExploredFogged` hex(es) because {OfficialEnglishLocalization.FormatDefinitionLabel(ac.LocalizedName, ac.DefinitionName)} cannot be placed in Fog of War —move a unit nearby to illuminate fogged territory tiles.");
                    }
                    else if (requiresLiveVis)
                    {
                        sb.AppendLine($"- **Placement Snapshot Freshness (`TileVisibilityPrerequisite=Visible`)**: Evaluated at `Turn={m.Turn}`, `Frame={frameTag}`{obsSeqTag}; upstream may already omit `ExploredFogged` hexes (`ExcludedFogged=0` here does not guarantee fogged tiles do not exist). Re-run `map_city(cityId=\"{ownSettlement.SettlementGuid}\", previewItem=\"{ac.DefinitionName}\")` after moving units to refresh live visibility.");
                    }
                    if (HumanTooltipCalculator.OnePerTerritory(ac, view))
                    {
                        sb.AppendLine($"- **1-Per-Territory Cap (`OnePerTerritory`)**: {OfficialEnglishLocalization.FormatDefinitionLabel(ac.LocalizedName, ac.DefinitionName)} allows at most **1 built or queued copy per Territory** (territories already containing a built or queued copy are excluded below; check each candidate's `Terr#N` tag).");
                    }
                    if (!ActionAvailabilityEvaluator.SupportsBridgeVersion(view, 0, 6, 17) &&
                        ac.DefinitionName.Equals("Extension_Base_NaturalReserve", StringComparison.OrdinalIgnoreCase))
                    {
                        sb.AppendLine("- **Natural Reserve Placement Rule (`POI_NaturalModifier01..18`)**: `Nature Reserve` (`Extension_Base_NaturalReserve`) has `Unicity=Any` (no per-City or per-Territory copy cap), but can **ONLY** be placed on **Natural Modifier POI** hexes (e.g., Hot Springs, Coral Reefs, Caves, Geysers, Marshlands, Crater Lakes —land or water; ordinary Forest/Woodland/coastal hexes are NOT eligible).");
                    }
                    if (ac.DefinitionName.StartsWith("Extension_NationalProject_", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(ac.Category, "NationalProject", StringComparison.OrdinalIgnoreCase))
                    {
                        sb.AppendLine("- **National Project Exclusion Radius (`CheckRadius`)**. Only this city's project candidates are shown. Check the current availability and failure flags separately.");
                        var link=EnginePanelInspector.NationalProjectPlacement(view,ac,ownSettlement.SettlementGuid);
                        if (link.Length>0)sb.AppendLine(link);
                    }
                    if (ac.Category=="NationalProject" && validOptions.Count==0)
                    {
                        sb.AppendLine("- No matching project sites in this observation. The native city flags are shown separately.");
                        string crossCity = FormatNationalProjectCrossCityDiagnostics(view, ownSettlement, ac, validOptions.Count);
                        if (crossCity.Length > 0) sb.AppendLine(crossCity);
                    }
                    else if (validOptions.Count == 0)
                    {
                        ExplainEmptySites(sb,ac,live!=null,live0620,queuedSites.Count);
                    }
                    else if (freeHexCount == 0 && replacesBuiltCount > 0)
                    {
                        string freeOnlyPointer = freeOnly
                            ? $" (`freeOnly=true` hid all `{replacesBuiltCount}` `ReplacesBuilt` overbuild candidate(s) —re-run `map_city(cityId=\"{ownSettlement.SettlementGuid}\", previewItem=\"{ac.DefinitionName}\", compact=true, freeOnly=false)` to inspect them; `{validOptions.Count}` additional + `{sameDefQueued.Count}` queued = `{validOptions.Count + sameDefQueued.Count}` total.)"
                            : string.Empty;
                        sb.AppendLine($"- **No Free (Empty) Hexes Available**: All `{replacesBuiltCount}` valid candidate(s) replace an existing built district (`ReplacesBuilt:...` —queueing on any of them destroys the existing quarter upon completion).{freeOnlyPointer}");
                    }
                    var orderedOptions = validOptions
                        .Where(opt => !freeOnly || !ownBuiltExtByTile.ContainsKey(opt.TileIndex));
                    int n=freeOnly?freeHexCount:validOptions.Count;
                    var extra=live?.SnapshotOnlyTiles;
                    int maxListCount=Math.Max(n,extra != null ? extra.Count : 0);
                    int size=ResolvePlacementPageSize(maxListCount,pageSize,highCapacity);
                    int pages=Math.Max(1,(int)(((long)maxListCount+size-1L)/size));
                    if(page<1||page>pages)return $"ERROR [InvalidPage] These placement filters have {pages} page(s).";
                    showedPage=true;
                    var impact=BoroughImpact.Read(view,ownSettlement,live);
                    if(!string.IsNullOrWhiteSpace(impact?.Rule))sb.AppendLine("- "+impact.Rule);
                    if(live==null && ac.ValidPlacementTileOrder!="EngineFimsSorted" && ac.ValidPlacementTileOrder!="EngineEvaluation")
                        sb.AppendLine("- Placement snapshot only. Missing replacement sites are inconclusive.");
                    if(pages>1)sb.AppendLine($"- Placement page {page}/{pages}"+(page<pages?$" | next page={page+1}":""));
                    var pageOptions = orderedOptions.Skip((page-1)*size).Take(size).ToList();
                    bool pollDisabled = pageOptions.Count > 0 && EnginePanelInspector.IsPollutionDisabledInMatch(view);
                    var components = live != null && m.BridgeVersion == "0.6.20"
                        ? PlacementListComponents(sb, pageOptions, live.Selected, pollDisabled, compact, hexMap) : null;
                    if(extra is {Count:>0})AppendSnapshotSites(sb,extra,page,size,requiresLiveVis,hexMap,ownedTerrDtos,m.EmpireIndex,ownSettlement.SettlementGuid);
                    int? boroughSiteCap=highCapacity ? (int?)null : BoroughImpact.DefaultSoleNeighborSampleLimit;
                    if(live?.Selected is {} marked && ownBuiltExtByTile.ContainsKey(marked.TileIndex) && impact!=null)
                        sb.AppendLine("- Selected replacement · "+impact.Describe(marked.TileIndex,boroughSiteCap,highCapacity));
                    if (pageOptions.Any(o => ownBuiltExtByTile.ContainsKey(o.TileIndex) || HasOverbuildLossData(o)))
                        sb.AppendLine("- " + OverbuildSignClarityNote);
                    var shortKeys=PlacementValueKeys(sb,view,ownSettlement,live,highCapacity,pageOptions,hexMap,ownBuiltExtByTile,ownRuinTileSet);
                    for (int index = 0; index < pageOptions.Count; index++)
                    {
                        var opt = pageOptions[index];
                        hexMap.TryGetValue(opt.TileIndex, out var oh);
                        string terrTag = oh != null ? StripPrefix(oh.TerrainType, "TerrainType_") + (NormalizeHasRiver(oh) ? "+River" : "") : "Hex";
                        string visTag = oh != null ? $", {NormalizeHexVisibilityState(oh.VisibilityState)}" : string.Empty;
                        string replaceTag = string.Empty;
                        if (ownBuiltExtByTile.TryGetValue(opt.TileIndex, out var exBuilt))
                        {
                            string slots = ReplacementWorkplaces(ownSettlement, exBuilt.DefinitionName, live0620);
                            string occupiedSiloTag = FormatAirfieldOccupiedSiloWarning(view, ac.DefinitionName, exBuilt);
                            replaceTag = $", ReplacesBuilt:{OfficialEnglishLocalization.ResolveOfficialTitle(exBuilt.DefinitionName, exBuilt.LocalizedName) ?? exBuilt.DefinitionName}(LiveOut:{FormatFimsCompact(exBuilt.Yields)}){slots}{occupiedSiloTag}";
                            if (impact!=null)replaceTag+=" | "+impact.Describe(opt.TileIndex,boroughSiteCap,highCapacity);
                            else if(exBuilt.AllowsBoroughExtension==true && ac.AllowsBoroughExtension==false)
                                replaceTag+=" | Removes one extending district · whole borough unknown";
                        }
                        else if (ownRuinTileSet.Contains(opt.TileIndex))
                        {
                            replaceTag = ", Ruin";
                        }
                        bool hasUsableEngineBreakdown = HasUsableEngineBreakdown(opt);
                        bool hasSeatSafeComponents = !hasUsableEngineBreakdown && HasSeatSafeComponentBreakdown(opt);
                        string engineData = hasUsableEngineBreakdown
                            ? $"EngineNetDelta: [{FormatFimsWithStability(opt.SettlementGain, alwaysShowStability: true)}] (Exploit:[{FormatFimsWithStability(opt.ExploitationGain)}], Synergy:[{FormatFimsWithStability(opt.SynergyOnDistrictGain)} + {FormatFimsWithStability(opt.SynergyOnNeighbourGain)}])"
                            : (hasSeatSafeComponents
                                ? FormatSeatSafeComponentBreakdown(opt, compact: false)
                                : (opt.NativeNetDelta != null
                                    ? PlacementValues(opt, oh?.BaseFims, shortKeys?[index] == true)
                                    : $"TileRawEndowment: [{FormatFimsCompact(opt.RawTileFims ?? oh?.BaseFims)}]"));
                        // Batch 2 (P0-B) exact engine breakdown pieces (hydrated placement preview only):
                        // ReplacedTileLoss = ValidTile.PreviousFimsOnTile; NewDistrictFims = ValidTile.FimsOnTile.
                        if (!compact && opt.RelocationLoss == null && opt.BreakdownDistrictGain == null)
                            engineData += components?[index] ?? PlacementComponents(opt, pollDisabled);
                        else if (compact && opt.RelocationLoss == null && (opt.BreakdownDistrictGain == null || hasSeatSafeComponents) && HasOverbuildLossData(opt, pollDisabled))
                        {
                            string lostMetrics = FormatOverbuildLossMetrics(opt, pollDisabled);
                            if (!string.IsNullOrEmpty(lostMetrics))
                                engineData += $" | OverbuildLoss:[{lostMetrics}]";
                        }
                        if (opt.BuildTime >= 0)
                            engineData += shortKeys?[index] == true ? $" | t={opt.BuildTime:0.###}" : $" | EngineBuildTime:{opt.BuildTime:0.###}";
                        else if (ownRuinTileSet.Contains(opt.TileIndex))
                            engineData += " | EngineBuildTime:Unknown";
                        var extras = new List<string>(5);
                        if (hasUsableEngineBreakdown)
                        {
                            if (opt.PreviousFimsOnTile != null)
                                extras.Add($"ReplacedTileLoss:[{FormatFimsCompact(opt.PreviousFimsOnTile)}]");
                            if (opt.FimsOnTile != null)
                                extras.Add($"NewDistrictFims:[{FormatFimsCompact(opt.FimsOnTile)}]");
                            if (opt.OverallGains != null && opt.OverallLosses != null)
                                extras.Add($"Gains:[{FormatFimsWithStability(opt.OverallGains)}], Losses:[{FormatFimsWithStability(opt.OverallLosses)}]");
                            if (opt.FimsTier >= 0)
                                extras.Add($"Tier:{opt.FimsTier}");
                        }
                        if (IsResourceRevealed(opt.BonusResource, appearedSet))
                            extras.Add($"Resource:{opt.BonusResource}");
                        string engineDataExtra = extras.Count > 0 ? $" | {string.Join(", ", extras)}" : string.Empty;
                        sb.AppendLine($"- `({opt.Column},{opt.Row})` [Terr#{opt.TerritoryIndex}, {terrTag}{visTag}{replaceTag}] => {engineData}{engineDataExtra}");
                    }
                }
            }

            return showedPage?sb.ToString().TrimEnd():"ERROR [InvalidPage] Supply a listed district in this settlement.";
        }

        if (foreignTerr != null)
        {
            string tName = MapIdentity.Name(foreignTerr.Name, $"Territory_{foreignTerr.TerritoryIndex}");
            var terrHexes = hexMap.Values.Where(h => h.TerritoryIndex == foreignTerr.TerritoryIndex).ToList();
            var liveHexes = terrHexes.Where(h => IsLiveHexState(h.VisibilityState)).ToList();
            var visibleBuilt = liveHexes.Where(h => !string.IsNullOrEmpty(h.DistrictName)).ToList();
            bool exposeForeignGuid = ForeignCenterObserved(view,foreignTerr,hexMap);
            string sName = exposeForeignGuid ? MapIdentity.Name(foreignTerr.SettlementName, "Unknown") : "Unknown";
            bool isForeignCity = foreignTerr.IsOwnedByCity == true ||
                                 string.Equals(foreignTerr.SettlementStatus, "City", StringComparison.OrdinalIgnoreCase);
            string foreignIdTag = exposeForeignGuid
                ? $", {(isForeignCity ? "cityId" : "settlementId")}={foreignTerr.SettlementGuid}"
                : string.Empty;

            sb.AppendLine($"## Explored {(foreignTerr.OwnerEmpireIndex >= 0 && foreignTerr.OwnerEmpireIndex != m.EmpireIndex ? "Foreign/Minor " : "")}Territory Footprint —Terr#{foreignTerr.TerritoryIndex} `{tName}` (Owner={MapIdentity.Owner(foreignTerr)}, Settlement=`{sName}` [{MapIdentity.Status(foreignTerr)}{foreignIdTag}])");
            sb.AppendLine($"- **Observed territory cells**: `{terrHexes.Count}` | LiveVisible=`{liveHexes.Count}` | Visible built cells=`{visibleBuilt.Count}`");
            if (ActionAvailabilityEvaluator.SupportsBridgeVersion(view, 0, 6, 20))
                AppendTerritorySight(sb, view, foreignTerr, visibleBuilt, exposeForeignGuid && isForeignCity);
            else if (exposeForeignGuid && isForeignCity)
            {
                var mainPlazaHex = visibleBuilt.FirstOrDefault(h =>
                    string.Equals(h.DistrictName, "Extension_Base_CityCenter", StringComparison.OrdinalIgnoreCase));
                string plazaPart = mainPlazaHex != null
                    ? $", Main Plaza `({mainPlazaHex.Column},{mainPlazaHex.Row})` [`{mainPlazaHex.VisibilityState}`]"
                    : " (no Main Plaza in current sight)";
                sb.AppendLine($"- **Combat Target Reference**: `cityId={foreignTerr.SettlementGuid}`{plazaPart} — when adjacent to a `LiveVisible` built district hex, call `battle_preview(armyId, targetCityId=\"{foreignTerr.SettlementGuid}\")` or `battle_preview(armyId, targetX=<x>, targetY=<y>)`. Use the returned visible DefenderGuid as targetId for `attack`. Supply mode=direct with useInstantResolve or mode=move with maxTurns.");
            }
            else if (isForeignCity && foreignTerr.OwnerEmpireIndex >= 0 && foreignTerr.OwnerEmpireIndex != m.EmpireIndex && visibleBuilt.Any(h => h.VisibleArmyGuid == 0 &&
                !h.DistrictName.Contains("AdministrativeCenter", StringComparison.OrdinalIgnoreCase)))
            {
                sb.AppendLine("- City center outside current sight. For a visible unoccupied district, use battle_preview(armyId, targetX=<x>, targetY=<y>). The engine checks eligibility.");
            }
            sb.AppendLine($"- **Observed Districts on LiveVisible Hexes ({visibleBuilt.Count})**: " +
                (visibleBuilt.Count > 0
                    ? string.Join("; ", visibleBuilt.Select(h => $"({h.Column},{h.Row}): {OfficialEnglishLocalization.FormatDefinitionLabel(null, h.DistrictName)} [{h.VisibilityState}]"))
                    : "None in sight. Districts under fog are unknown."));
            return sb.ToString().TrimEnd();
        }

        string siege=string.IsNullOrWhiteSpace(previewItem) && live==null && page==1
            ? SiegePanelForUnresolvedCity(view,cityOrTerrId) : "";
        return "ERROR: No own settlement or explored territory matched."+siege+" Your settlements: " +
               string.Join(", ", view.Settlements.Select(s => $"{MapIdentity.Name(s.Name)}(cityId={s.SettlementGuid}, Terr#{s.MainTerritoryIndex})"));
    }

    private static string FormatMapCityBattleBlockBanner(EmpireCompleteHumanView view, SettlementCompleteState settlement)
    {
        string coreBanner = EnginePanelInspector.FormatQueueConstructionInsideBattleBanner(settlement, view);
        if (coreBanner.Length == 0) return string.Empty;
        var joinParts = new List<string>();
        var seenEmpires = new HashSet<int>();
        if (view.Military?.ActiveBattles != null && view.Diplomacy?.MajorRelations != null)
        {
            foreach (var b in view.Military.ActiveBattles)
            {
                if (b == null || b.IsFinished || b.BattleGuid == 0) continue;
                foreach (int side in new[] { b.AttackerEmpireIndex, b.DefenderEmpireIndex })
                {
                    if (side < 0 || side == view.Meta.EmpireIndex || !seenEmpires.Add(side)) continue;
                    var rel = view.Diplomacy.MajorRelations.FirstOrDefault(r => r != null && r.OtherEmpireIndex == side);
                    if (rel?.ViewerAccess != null)
                        joinParts.Add($"E{side}: JoinBattle={rel.ViewerAccess.CanJoinBattle}");
                }
            }
        }
        string joinSuffix = joinParts.Count > 0
            ? $" Diplomatic access: {string.Join(", ", joinParts)}."
            : string.Empty;
        return coreBanner + joinSuffix + " Non-map items can also carry `ConstructionInsideBattle`. Check each entry in the current city catalog before queuing.";
    }

    private static string FormatNationalProjectCrossCityDiagnostics(
        EmpireCompleteHumanView view, SettlementCompleteState ownCity, AvailableConstructionDto ac, int localValidCount)
    {
        if (view?.Settlements == null || ac == null || string.IsNullOrWhiteSpace(ac.DefinitionName)) return string.Empty;
        var def = view.WondersAndProjects?.NationalProjectDefinitions?
            .FirstOrDefault(d => d != null && string.Equals(d.DefinitionName, ac.DefinitionName, StringComparison.Ordinal));
        var otherWithSites = new List<string>();
        int otherAvailZero = 0;
        foreach (var s in view.Settlements)
        {
            if (s == null || s.SettlementGuid == ownCity.SettlementGuid || s.AvailableConstructions == null) continue;
            var match = s.AvailableConstructions.FirstOrDefault(c => c != null &&
                string.Equals(c.Category, "NationalProject", StringComparison.Ordinal) &&
                string.Equals(c.DefinitionName, ac.DefinitionName, StringComparison.Ordinal));
            if (match == null || !match.IsAvailable) continue;
            if (match.ValidPlacementTilesTotalCount > 0)
                otherWithSites.Add($"{MapIdentity.Name(s.Name)}(cityId={s.SettlementGuid}, sites={match.ValidPlacementTilesTotalCount})");
            else if (match.ValidPlacementTilesTotalCount == 0) otherAvailZero++;
        }
        string totalLabel = ac.ValidPlacementTilesTotalCount >= 0 ? ac.ValidPlacementTilesTotalCount.Value.ToString(CultureInfo.InvariantCulture) : "unknown";
        string orderLabel = string.IsNullOrWhiteSpace(ac.ValidPlacementTileOrder) ? "unknown" : ac.ValidPlacementTileOrder;
        string truncLabel = ac.ValidPlacementTilesTruncated is bool tr ? (tr ? "true" : "false") : "unknown";
        string radiusPart = def?.ExclusionRadius is int er && er >= 0 ? $", ExclusionRadius={er}" : string.Empty;
        string lockPart = def?.LockOnCompletion == true ? ", LockOnCompletion=True" : string.Empty;
        var activeOwnNps = view.WondersAndProjects?.EmpireWideConstructions?
            .Where(e => e != null && e.EmpireIndex == view.Meta.EmpireIndex && e.IsArtificialWonder != true &&
                        string.Equals(e.Status, "InConstruction", StringComparison.OrdinalIgnoreCase) &&
                        !string.IsNullOrWhiteSpace(e.DefinitionName) &&
                        view.WondersAndProjects.NationalProjectDefinitions.Any(d => d != null && string.Equals(d.DefinitionName, e.DefinitionName, StringComparison.OrdinalIgnoreCase)))
            .Select(e => e.DefinitionName!)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray() ?? Array.Empty<string>();
        string activeLockPart = activeOwnNps.Length > 0
            ? $" Active own National Project `InConstruction`: {string.Join(", ", activeOwnNps)} (blocks starting another National Project)."
            : string.Empty;
        string flagsLabel = !string.IsNullOrWhiteSpace(ac.FullFailureFlags) && ac.FullFailureFlags != "None"
            ? ac.FullFailureFlags : (string.IsNullOrWhiteSpace(ac.FailureFlags) ? "unknown" : ac.FailureFlags);
        string crossPart = otherWithSites.Count > 0
            ? $"Other own cities reporting >0 sites: {string.Join(", ", otherWithSites)}."
            : "0 own cities report >0 sites in this observation" + (otherAvailZero > 0 ? $" ({otherAvailZero} other available city/cities also report 0)" : string.Empty) + ".";
        string unlockDiag = $" Inspect exact flags via `inspect_definition(definitionType=\"unlock_fail:{ac.DefinitionName}:{ownCity.SettlementGuid}\")`.";
        string sightDiag = NationalProjectDiagnostics.FormatExclusionRadiusAndSightNote(view, ownCity, def);
        string sightSuffix = sightDiag.Length > 0 ? " " + sightDiag : string.Empty;
        if (ac.IsAvailable && localValidCount == 0)
            return $"- **Project Site Gap**: This city reports `IsAvailable=True` (`FailureFlags={flagsLabel}`), yet `CatalogueSites={totalLabel}` (order=`{orderLabel}`, truncated=`{truncLabel}`{radiusPart}{lockPart}). Native project enumeration can return 0 tiles despite catalog availability — verify terrain/coastal rules and exclusion radius before `city_queue(op=\"start_shared\")`.{sightSuffix}{activeLockPart} {crossPart}{unlockDiag}";
        return otherWithSites.Count > 0 ? $"- **Other Eligible Own Cities**: {crossPart}{activeLockPart}" : $"- **Cross-City Project Sites**: {crossPart}{activeLockPart}";
    }

    // NOTE (Batch 2 P0-B): ResolveMissingCatalogReason(...) moved to the partial file
    // MapCityLens.CatalogReason.cs to keep every Map/ source below the 1,000-line hygiene cap.
}
