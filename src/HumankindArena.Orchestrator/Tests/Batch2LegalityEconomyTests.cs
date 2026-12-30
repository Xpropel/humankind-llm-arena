using System.Globalization;
using System.Text.Json;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

/// <summary>
/// Batch 2 (P0-B) regression suite part 2 (Tests #144-#146):
/// RawTileFims rename + true placement counts / city_queue truncation false-negative fix, unified
/// legality/failure diagnostics (constructions, deposits, 13 city-admin ops, blocked empire actions,
/// upgrade/heal, technology prerequisites) and the static targeting/schema contracts (battle policy,
/// canonical diplomacy enum, use_affinity target mapping, city_admin item semantics, develop_deposit DTO gate).
/// </summary>
public static partial class ArchitectureUnitTests
{
    private static void RunBatch2LegalityEconomyTests(Action<string, Action> Run)
    {
        Run("144. Batch2 RawTileFims & Placement Counts: Zero Legacy Rename Residue, >64 Truncation Rendering & city_queue Out-Of-List False-Negative Fix", () =>
        {
            // The legacy field name is assembled at runtime so this test file can never match itself in the scan.
            string legacyGainField = "Estimated" + "Gain";

            // (a) Repo-wide: the misleading legacy field name has zero residue in ANY src C# file (code or comment).
            var allSourceFiles = Batch2SourceFiles(new[] { "src" }, excludeTests: false);
            Assert(allSourceFiles.Count >= 100, $"Source scan expected at least 100 src/*.cs files, found {allSourceFiles.Count} (path resolution problem?).");
            var legacyResidue = allSourceFiles
                .Where(path => File.ReadAllText(path).Contains(legacyGainField, StringComparison.Ordinal))
                .Select(Path.GetFileName)
                .ToList();
            Assert(legacyResidue.Count == 0,
                $"The legacy placement-gain field name must be fully renamed to RawTileFims. Residue: {string.Join(", ", legacyResidue)}");

            // (b) DTO: exactly one JSON field, raw terrain FIMS (not net gain), everything else fail-closed.
            var placement = new DistrictPlacementOptionDto
            {
                TileIndex = 1455,
                Column = 55,
                Row = 14,
                TerritoryIndex = 12,
                RawTileFims = new FimsDto { Food = 2f, Industry = 3f, Money = 1f, Science = 1f },
                FimsTier = 2,
                BuildTime = 3f,
                BonusResource = "Resource03"
            };
            string placementJson = Batch2Serialize(placement);
            Batch2AssertContains(placementJson, "\"RawTileFims\"", "Serialized placement DTO must carry RawTileFims.");
            Batch2AssertNotContains(placementJson, legacyGainField, "Serialized placement DTO must not carry the legacy field name.");
            Assert(typeof(DistrictPlacementOptionDto).GetProperty("RawTileFims") != null,
                "DistrictPlacementOptionDto must expose the RawTileFims property.");
            Assert(typeof(DistrictPlacementOptionDto).GetProperty(legacyGainField) == null,
                "DistrictPlacementOptionDto must not retain a legacy alias property.");

            var placementDefaults = new DistrictPlacementOptionDto();
            Assert(placementDefaults.RawTileFims == null && placementDefaults.HasExactEngineBreakdown == false &&
                   placementDefaults.SettlementGain == null && placementDefaults.ExploitationGain == null &&
                   placementDefaults.OverallFims == null && placementDefaults.PreviousFimsOnTile == null &&
                   placementDefaults.FimsOnTile == null && placementDefaults.OverallGains == null && placementDefaults.OverallLosses == null,
                "Every placement FIMS field must default null (unknown net delta is never fabricated).");
            Assert(placementDefaults.FimsTier == null && placementDefaults.BuildTime == null && placementDefaults.BuildTimeExact == null &&
                   placementDefaults.ExploitationTiles == null && placementDefaults.Synergies == null && placementDefaults.BonusResource.Length == 0,
                "Placement times and unqueried component lists are unknown. No bonus resource is implied.");

            var emptyAction=new SettlementActionSummaryDto();
            var recorded=new SettlementActionSummaryDto{TargetGuid=117,TargetTerritoryIndex=0};
            var roundTrip=System.Text.Json.JsonSerializer.Deserialize<SettlementActionSummaryDto>(
                System.Text.Json.JsonSerializer.Serialize(recorded))!;
            Assert(emptyAction.TargetGuid==null && emptyAction.TargetTerritoryIndex==null &&
                roundTrip.TargetTerritoryIndex==0 && roundTrip.TargetGuid==117 && new CurrentTechnologyInfoDto().UnlockInfo==null,
                "An unspecified summary target or obsolete research string array counted as game data.");
            var constructionDefaults = new AvailableConstructionDto();
            Assert(constructionDefaults.ValidPlacementTilesTotalCount == null && constructionDefaults.ValidPlacementTilesTruncated == null &&
                   constructionDefaults.ValidPlacementTilesLimit == null && constructionDefaults.ValidPlacementTileOrder == null,
                "AvailableConstructionDto must default placement totals/truncation to unknown (no fabricated count).");
            Assert(constructionDefaults.FullFailureFlags.Length == 0 && constructionDefaults.RequiredResources.Count == 0 &&
                   constructionDefaults.MinimalPopulation == null && constructionDefaults.CanBeBoughtOutWithMoney == null &&
                   constructionDefaults.CanBeBoughtOutWithInfluence == null && constructionDefaults.CanBeBoughtOutWithPopulation == null && constructionDefaults.InfluenceTotalCost == null &&
                   constructionDefaults.InfluenceBuyoutCost == null,
                "AvailableConstructionDto Batch 2 legality fields must default fail-closed.");

            // (c) >64 engine-valid tiles: show the true total + capped emitted list, and state that "not in list" is not illegal.
            var big = Batch2MakeConstruction(totalCount: 120, emittedCount: 64, truncated: true);
            string bigTag = EnginePanelInspector.FormatPlacementCountsTag(big);
            foreach (string token in new[]
                     {
                         "engineValidTotal=`120`", "emitted=`64` truncated=True", "list cap `64`", "NOT-in-list is NOT illegal",
                         "order=`EngineTerritoryOrder`", "call `map_city`"
                     })
                Batch2AssertContains(bigTag, token, ">64 placement-counts tag");
            var small = Batch2MakeConstruction(totalCount: 5, emittedCount: 5, truncated: false);
            string smallTag = EnginePanelInspector.FormatPlacementCountsTag(small);
            Batch2AssertContains(smallTag, "engineValidTotal=`5`", "non-truncated placement total");
            Batch2AssertContains(smallTag, "truncated=False", "non-truncated placement flag");
            Batch2AssertNotContains(smallTag, "NOT-in-list is NOT illegal", "a complete list needs no truncation warning.");
            Assert(EnginePanelInspector.FormatPlacementCountsTag(new AvailableConstructionDto()).Length == 0,
                "Unknown placement totals must render nothing (fail closed).");

            // (d) city_queue out-of-list false-negative fix: a truncated display list is NOT a legality authority.
            Assert(!EditableQueueToolHandler.IsPlacementListAuthoritativeForLegality(big),
                "A truncated snapshot list without live engine breakdowns must NOT be treated as authoritative.");
            Assert(EditableQueueToolHandler.IsPlacementListAuthoritativeForLegality(small),
                "A non-truncated placement list is authoritative.");
            Assert(!EditableQueueToolHandler.IsPlacementListAuthoritativeForLegality(null),
                "A missing construction cannot authorize a placement list.");
            var hydrated = Batch2MakeConstruction(totalCount: 120, emittedCount: 64, truncated: true);
            hydrated.ValidPlacementTiles[0].HasExactEngineBreakdown = true;
            Assert(!EditableQueueToolHandler.IsPlacementListAuthoritativeForLegality(hydrated),
                "One exact evaluation cannot prove the other missing sites.");

            Assert(EditableQueueToolHandler.GetTruePlacementCount(big) == 120, "True placement count must prefer the engine total (120).");
            Assert(EditableQueueToolHandler.GetTruePlacementCount(small) == 5, "True placement count must match a complete list (5).");
            Assert(EditableQueueToolHandler.GetTruePlacementCount(new AvailableConstructionDto
            {
                ValidPlacementTilesTotalCount = -1,
                ValidPlacementTiles = { new DistrictPlacementOptionDto(), new DistrictPlacementOptionDto() }
            }) == null, "Emitted rows are not a native total.");
            Assert(EditableQueueToolHandler.GetTruePlacementCount(null) == null, "Unknown list was counted as zero.");

            string coverage = EditableQueueToolHandler.FormatPlacementListCoverageNote(big);
            foreach (string token in new[]
                     {
                         "NOT a legality proof for out-of-list hexes", "engine reports 120 valid placement tile(s)",
                         "truncated to 64", "showing 64", "inspect all candidates", "map_city"
                     })
                Batch2AssertContains(coverage, token, "truncated placement coverage note");
            string hydratedCoverage = EditableQueueToolHandler.FormatPlacementListCoverageNote(hydrated);
            Batch2AssertContains(hydratedCoverage, "truncated to 64", "One evaluated location cannot hydrate every tile.");
            Assert(EditableQueueToolHandler.FormatPlacementListCoverageNote(small).Length == 0,
                "A complete list needs no coverage note.");

            var city = Batch2BaseView(0).Settlements[0];
            var candidates = big.ValidPlacementTiles.Take(3).ToList();
            string summary = EditableQueueToolHandler.FormatValidPlacementCandidatesSummary(city, big.DefinitionName, candidates, maxShow: 10, constructible: big);
            Batch2AssertContains(summary, "Valid candidates (`3` total", "candidate summary total");
            Batch2AssertContains(summary, "NOT a legality proof", "candidate summary must carry the truncation caveat");
            string summaryComplete = EditableQueueToolHandler.FormatValidPlacementCandidatesSummary(city, small.DefinitionName, small.ValidPlacementTiles.Take(2).ToList(), maxShow: 10, constructible: small);
            Batch2AssertNotContains(summaryComplete, "NOT a legality proof", "a complete candidate list must not claim truncation.");

            // Query the live placement list before rejecting an out-of-list site.
            string queueHandlerPath = Path.Combine(Batch2RepoRoot, "src", "HumankindArena.Orchestrator", "Tools", "Queues", "CityQueueWonderPlacement.cs");
            string queueHandlerCode = StripCSharpComments(File.ReadAllText(queueHandlerPath));
            foreach (string marker in new[] { "ReadCityPreview(view,city,item", "live.Build.ValidPlacementTiles", "valid.Count(SameSite) != 1" })
                Batch2AssertContains(queueHandlerCode, marker, $"Missing placement confirmation step {marker}.");
        });

        Run("145. Batch2 Legality Diagnostics: Construction Legality Tags, Deposits READY/LOCKED/ALREADY, 13 City-Admin Ops, Blocked-Action Flags, Upgrade/Heal & Technology Prerequisites", () =>
        {
            // (a) AvailableConstruction legality: raw engine flags + resource prerequisites + min pop + Influence total.
            var construction = Batch2MakeConstruction(totalCount: 2, emittedCount: 2, truncated: false);
            string legality = EnginePanelInspector.FormatAvailableConstructionLegalityTag(construction);
            Batch2AssertContains(legality, "EngineFlags=`ActionLocked|MissingTechnology`", "construction FullFailureFlags must surface raw engine flags");
            Batch2AssertContains(legality, "Req=[Iron,Resource_Luxury]", "construction resource prerequisites");
            Batch2AssertContains(legality, "MinPop=`5`", "construction minimal population prerequisite");
            Batch2AssertContains(legality, "InfTotal=`120`", "construction Influence total cost");
            var cleanConstruction = new AvailableConstructionDto { FailureFlags = "None", FullFailureFlags = "None" };
            Assert(EnginePanelInspector.FormatAvailableConstructionLegalityTag(cleanConstruction).Length == 0,
                "A clean construction with no extra legality data must render no tag (legacy row stays byte-identical).");
            Assert(EnginePanelInspector.FormatAvailableConstructionLegalityTag(null).Length == 0,
                "Null construction must render no legality tag.");

            // (b) develop_deposit per-deposit diagnostics on an Outpost Camp: READY / LOCKED(reason) / ALREADY, capped at 6 rows.
            // (v0.6.9 FB#9: non-Merchant Cities route deposits through city_queue instead of develop_deposit — see Test #290.)
            var city = Batch2BaseView(0).Settlements[0];
            city.Status = "Camp";
            city.DepositDevelopmentOptions.Clear();
            city.DepositDevelopmentOptions.Add(Batch2MakeDepositOption(true, false, 55, 14,
                recommended: "develop_deposit(x=55,y=14)"));
            city.DepositDevelopmentOptions.Add(Batch2MakeDepositOption(false, false, 60, 12,
                blockReason: "TechLocked", fullFlags: "MissingTechnology", recommended: "research Technology_Era1_02",
                extractor: "Extension_Base_Strategic03", resourceLabel: "Saltpeter"));
            city.DepositDevelopmentOptions.Add(Batch2MakeDepositOption(false, true, 70, 10,
                extractor: "Extension_Base_Luxury", resourceLabel: "Silk"));
            for (int i = 0; i < 4; i++)
            {
                city.DepositDevelopmentOptions.Add(Batch2MakeDepositOption(false, false, 80 + i, 20,
                    blockReason: "SettlementBesieged", extractor: "Extension_Base_Luxury", resourceLabel: $"Resource{i}"));
            }
            var row=city.DepositDevelopmentOptions[0];
            row.CanDevelopNow=null;row.CanBuyWithInfluence=true;row.CanBuyWithMoney=false;
            row.InfluenceTotalExact=80.125m;row.MoneyTotalExact=0m;
            string depositPanel=EnginePanelInspector.FormatDepositDevelopmentOptionsLines(city);
            foreach (var fact in new[]{"Deposit Development","(55,14)","(60,12)","(70,10)","Extension_Base_Luxury",
                "Influence=yes total=80.125","Money=no total=0","Population=?","MissingTechnology","extracted=yes"})
                Batch2AssertContains(depositPanel,fact,"Per-currency native readings and exact tile identity.");
            Assert(!depositPanel.Contains("research Technology_Era1_02") && !depositPanel.Contains("more in map_city"),
                "Do not invent a player action or silently cap a settlement's deposit list.");
            var shortList=EnginePanelInspector.FormatDepositDevelopmentOptionsLines(city,maxRows:2);
            Assert(shortList.Contains("5 more in map_city") && !shortList.Contains("(70,10)"),
                "An explicit display limit must say how to find the remaining rows.");
            var depositDefaults = new DepositDevelopmentOptionDto();
            Assert(depositDefaults.CanDevelopNow==null && depositDefaults.BlockReason==null && depositDefaults.DepositIndex==-1 &&
                   depositDefaults.TileIndex==-1 && depositDefaults.InfluenceTotalCost==null && depositDefaults.RecommendedAction==null &&
                   depositDefaults.FullFailureFlags==null && depositDefaults.AlreadyExtracted==null &&
                   depositDefaults.CanBuyWithInfluence==null && depositDefaults.CanBuyWithMoney==null && depositDefaults.CanBuyWithPopulation==null,
                "Missing deposit costs, flags, availability and occupancy are unknown.");
            Assert(EnginePanelInspector.FormatDepositDevelopmentOptionsLines(new SettlementCompleteState()).Length == 0,
                "A settlement without deposit diagnostics must render nothing (legacy snapshot compatibility).");

            // (c) [L2.4] prompt: both legality surfaces are rendered only when the extractor populated them.
            var promptView = Batch2BaseView(0);
            promptView.Settlements[0].Status = "Camp";
            promptView.Settlements[0].DepositDevelopmentOptions = city.DepositDevelopmentOptions;
            promptView.Settlements[0].SettlementActionSummaries.Add(Batch2MakeSummary("procession", true, moneyCost: 50f));
            string prompt = Batch2Prompt(promptView);
            Batch2AssertContains(prompt, "- **Deposit Development** (develop_deposit op=buyout or invest)",
                "[L2.4] prompt must render the per-deposit diagnostics line");
            Batch2AssertContains(prompt, "- **City Admin ops (`city_admin` — engine per-op legality; unknown rows omitted)**:",
                "[L2.4] prompt must render the city_admin availability line");

            // (d) 13 city_admin ops: READY / LOCKED(flags+cooldown) / policy / revolution / buy_territory global lock.
            var adminCity = Batch2BaseView(0).Settlements[0];
            var adminView = Batch2BaseView(0);
            adminCity.SettlementActionSummaries.Clear();
            string[] cityAdminOps = { "procession", "inquisition", "banish", "sacrifice", "merge_city", "buy_territory",
                                      "liberate", "change_capital", "unclaim_wonder", "policy", "revolution" };
            adminCity.SettlementActionSummaries.Add(Batch2MakeSummary("procession", true, moneyCost: 50f));
            adminCity.SettlementActionSummaries.Add(Batch2MakeSummary("inquisition", false, failureFlags: "ActionNotReady",
                remainingCooldown: 2, cooldownDuration: 3));
            adminCity.SettlementActionSummaries.Add(Batch2MakeSummary("revolution", false, toggledOn: false, itemName: "None"));
            adminCity.SettlementActionSummaries.Add(Batch2MakeSummary("policy", false, itemName: "Policy_Balanced"));
            adminCity.SettlementActionSummaries.Add(Batch2MakeSummary("buy_territory", false, failureFlags: "ActionLocked"));
            foreach (string op in cityAdminOps)
            {
                if (op == "unclaim_wonder") continue;
                if (adminCity.SettlementActionSummaries.Any(s => s.OperationName == op)) continue;
                adminCity.SettlementActionSummaries.Add(Batch2MakeSummary(op, true));
            }
            adminCity.SettlementActionSummaries.Add(Batch2MakeSummary("unclaim_wonder", false));
            adminCity.SettlementActionSummaries.Add(Batch2MakeSummary("cancel_project", false));
            adminCity.SettlementActionSummaries.Add(Batch2MakeSummary("cancel_camp", false));
            Assert(adminCity.SettlementActionSummaries.Count == 13,
                "Include both retired actions to test historical rows.");
            adminView.Meta.BlockedEmpireActions.Add(new BlockedEmpireActionDto
            {
                ActionTypeName = "BuyNeighbourSettlementWithMoney",
                FailureFlags = "ActionNotUnlocked"
            });
            string adminLine = EnginePanelInspector.FormatCityAdminActionSummaryLine(adminCity, adminView);
            Batch2AssertContains(adminLine, "City Admin Op Availability", "city-admin op summary header");
            foreach (string op in cityAdminOps)
                Batch2AssertContains(adminLine, $"{op}=", $"city-admin summary must cover `{op}`.");
            Batch2AssertContains(adminLine, "procession=READY(Money=50)", "city-admin READY cost rendering");
            Batch2AssertContains(adminLine, "inquisition=LOCKED(`ActionNotReady`, cooldown=2/3t)", "city-admin LOCKED flags+cooldown rendering");
            Batch2AssertContains(adminLine, "policy=Current=`Policy_Balanced`", "city-admin policy current value");
            Batch2AssertContains(adminLine, "revolution=State=`None`", "city-admin revolution state");
            Batch2AssertContains(adminLine, "unclaim_wonder=unknown (no own claimed Wonder)", "city-admin unclaim fail-closed cross-reference");
            Assert(!adminLine.Contains("cancel_project") && !adminLine.Contains("cancel_camp"),
                "Historical summaries advertised a command without a player entry.");
            Batch2AssertContains(adminLine, "buy_territory=LOCKED(`ActionLocked`)", "city-admin buy_territory engine flags");
            Batch2AssertContains(adminLine,
                "[empireAction `BuyNeighbourSettlementWithMoney`=ActionNotUnlocked — global unlock, NOT a price shortfall]",
                "city-admin buy_territory global empire-action lock must be distinguished from a price problem");
            Assert(EnginePanelInspector.FormatCityAdminActionSummaryLine(new SettlementCompleteState(), adminView).Length == 0,
                "A city without op summaries must render nothing.");

            // (e) buy_territory prompt diagnostics: locked-global vs per-territory availability.
            var buyLockedView = Batch2BaseView(0);
            buyLockedView.Settlements[0].PurchasableTerritories.Add(new BuyTerritoryOptionDto
            {
                TerritoryIndex = 19,
                CanBuyNow = false,
                FailureFlags = "ActionLocked",
                Cost = 180f
            });
            string buyLockedPrompt = Batch2Prompt(buyLockedView);
            string buyLockedLine = Batch2LineContaining(buyLockedPrompt, "- **buy_territory**");            Assert(buyLockedLine.Length > 0, "[L2.4] must render the buy_territory diagnostics line.");
            Batch2AssertContains(buyLockedLine, "**LOCKED**", "locked buy_territory must be explicit");
            Batch2AssertContains(buyLockedLine, "NOT a Money/Influence price shortfall", "locked buy_territory is a global unlock, not a price shortfall");
            Batch2AssertContains(buyLockedLine, "Terr#19", "locked buy_territory candidate territory list");

            var buyOpenView = Batch2BaseView(0);
            buyOpenView.Settlements[0].PurchasableTerritories.Add(new BuyTerritoryOptionDto
            {
                TerritoryIndex = 19,
                CanBuyNow = true,
                Cost = 180f
            });
            string openPrompt = Batch2Prompt(buyOpenView);
            string buyOpenLine = Batch2LineContaining(openPrompt, "- **buy_territory**");
            Batch2AssertContains(buyOpenLine, "Terr#19(CanBuy=`True`, Cost=`180` Money)", "open buy_territory candidate rendering");
            Batch2AssertNotContains(buyOpenLine, "**LOCKED**", "an affordable buy_territory must not be reported as locked.");

            var buyGlobalLockView = Batch2BaseView(0);
            buyGlobalLockView.Settlements[0].PurchasableTerritories.Add(new BuyTerritoryOptionDto
            {
                TerritoryIndex = 21,
                CanBuyNow = false,
                FailureFlags = "NotEnoughMoney",
                Cost = 400f
            });
            buyGlobalLockView.Meta.BlockedEmpireActions.Add(new BlockedEmpireActionDto
            {
                ActionTypeName = "BuyNeighbourSettlementWithMoney",
                FailureFlags = "ActionNotUnlocked"
            });
            string globalLockLine = Batch2LineContaining(Batch2Prompt(buyGlobalLockView), "- **buy_territory**");
            Batch2AssertContains(globalLockLine, "**LOCKED** (`BuyNeighbourSettlementWithMoney` = `ActionNotUnlocked`",
                "an empire-level buy lock must dominate the per-territory price flags.");

            // (f) Upgrade/heal diagnostics: optimistic legacy CanUpgradeNow vs engine-proven CanUpgradeAnyNow.
            var readyArmy = Batch2MakeUpgradeArmy(ready: true);
            string readyTag = EnginePanelInspector.FormatArmyUpgradeStatusTag(readyArmy);
            Batch2AssertContains(readyTag, "Upgrade=READY (2/3 units, TotalCost=`120` Money)", "army upgrade READY tag");
            var lockedArmy = Batch2MakeUpgradeArmy(ready: false);
            lockedArmy.UpgradeReadyUnitCount = 0;
            lockedArmy.UpgradeCandidateUnitCount = 2;
            string lockedTag = EnginePanelInspector.FormatArmyUpgradeStatusTag(lockedArmy);
            Batch2AssertContains(lockedTag, "Upgrade=LOCKED(`NotEnoughMoney`", "army upgrade LOCKED engine flags");
            Batch2AssertContains(lockedTag, "Cost=`90` Money", "army upgrade LOCKED real total cost");
            Assert(EnginePanelInspector.FormatArmyUpgradeStatusTag(new ArmyCompleteState()).Length == 0,
                "A legacy army without Batch 2 upgrade diagnostics must add no tag (byte-compatible rendering).");

            Batch2AssertContains(EnginePanelInspector.FormatUnitUpgradeBlockedTag(lockedArmy.Units[0], compact: false),
                "**UpgradeBlocked=`NotEnoughVeterancyLevel`**", "unit upgrade blocked tag");
            var noUpgradeUnit = new UnitCompleteState { HasUpgrade = true, CanUpgradeNow = false, UpgradeFailureFlags = "NoUpgradeAvailable" };
            Assert(EnginePanelInspector.FormatUnitUpgradeBlockedTag(noUpgradeUnit, compact: true).Length == 0,
                "A unit with no further upgrade target must not be marked blocked.");

            // (g) [L2.9] prompt: engine-proven READY vs LOCKED upgrade and a blocked heal, only for own armies.
            var readyPromptView = Batch2BaseView(0);
            readyPromptView.Military.OwnArmies.Clear();
            readyPromptView.Military.OwnArmies.Add(readyArmy);
            string readyPrompt = Batch2Prompt(readyPromptView);
            string readyDiagLine = Batch2LineContaining(readyPrompt, "**Upgrade / Heal Diagnostics (`army_upkeep`)**");
            Assert(readyDiagLine.Length > 0, "[L2.9] must render upgrade diagnostics when the engine proves a real decision.");
            Batch2AssertContains(readyDiagLine, "**Upgrade READY (2/3 unit(s))**", "[L2.9] upgrade READY rendering");
            Batch2AssertContains(readyDiagLine, "TotalCost=`120` Money", "[L2.9] upgrade total cost");
            Batch2AssertContains(readyDiagLine, "`army_upkeep(op=\"upgrade\")`", "[L2.9] upgrade next-step tool hint");

            var lockedPromptView = Batch2BaseView(0);
            lockedPromptView.Military.OwnArmies.Clear();
            lockedPromptView.Military.OwnArmies.Add(lockedArmy);
            string lockedPrompt = Batch2Prompt(lockedPromptView);
            string lockedDiagLine = Batch2LineContaining(lockedPrompt, "**Upgrade / Heal Diagnostics (`army_upkeep`)**");
            Assert(lockedDiagLine.Length > 0, "[L2.9] must render the blocked upgrade/heal diagnostics.");
            Batch2AssertContains(lockedDiagLine, "**Upgrade LOCKED**", "[L2.9] upgrade LOCKED rendering");
            Batch2AssertContains(lockedDiagLine, "candidates=`2`", "[L2.9] upgrade candidate count");
            Batch2AssertContains(lockedDiagLine, "flags=`NotEnoughMoney`", "[L2.9] upgrade engine blocker flags");
            Batch2AssertContains(lockedDiagLine, "**Heal LOCKED** (flags=`HealBlocked`)", "[L2.9] heal blocked flags");

            // (h) Unified blocked-empire-action flags echo on a definitive bridge rejection.
            var blockedView = Batch2BaseView(0);
            blockedView.Meta.BlockedEmpireActions.Add(new BlockedEmpireActionDto
            {
                ActionTypeName = "BuyNeighbourSettlementWithMoney",
                FailureFlags = "ActionLocked|ActionProhibited"
            });
            var buyCmd = new GameActionCommandDto
            {
                ActionId = "blocked-1",
                ActionType = "buy_neighbour_territory",
                Parameters = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                {
                    ["settlementGuid"] = "791",
                    ["territoryIndex"] = "19"
                }
            };
            string enhanced = SimulationOrderToolHandler.AppendEngineDiagnostics(buyCmd, "ERROR [Rejected]: bridge rejected", blockedView);
            Batch2AssertContains(enhanced,
                " [EngineDiagnostics: Action=BuyNeighbourSettlementWithMoney, FailureFlags=ActionLocked|ActionProhibited]",
                "definitive rejection must echo the viewer-empire ActionFailureFlags");
            Assert(SimulationOrderToolHandler.MapEngineActionType("buyout_construction",
                    new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["currency"] = "Population" }) == "BuyoutWithPopulation",
                "buyout_construction must map to BuyoutWithPopulation for blocked-action flags.");
            Assert(SimulationOrderToolHandler.MapEngineActionType("buyout_construction",
                    new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["currency"] = "Money" }) == "BuyoutWithMoney",
                "buyout_construction must map to BuyoutWithMoney for blocked-action flags.");
            Assert(SimulationOrderToolHandler.MapEngineActionType("unknown_bridge_action", new Dictionary<string, string>()) == null,
                "Unmapped bridge actions must not fabricate an engine action type.");

            var upgradeView = Batch2BaseView(0);
            upgradeView.Military.OwnArmies.Clear();
            upgradeView.Military.OwnArmies.Add(lockedArmy);
            var upgradeCmd = new GameActionCommandDto
            {
                ActionId = "upgrade-1",
                ActionType = "upgrade_units",
                Parameters = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["armyGuid"] = "501" }
            };
            string upgradeEcho = SimulationOrderToolHandler.AppendEngineDiagnostics(upgradeCmd, "ERROR [Rejected]: upgrade failed", upgradeView);
            Batch2AssertContains(upgradeEcho, "[ArmyUpgrade: CanUpgradeAnyNow=False, Ready=0/2, HasUpgradeRightHere=True, TotalCost=90",
                "upgrade rejection must echo engine-proven CanUpgradeAnyNow vs ready-unit counts and real total cost");
            Batch2AssertContains(upgradeEcho, "FailureFlags=NotEnoughMoney", "upgrade rejection must echo the engine failure flags");
            Batch2AssertContains(upgradeEcho, "601:NotEnoughVeterancyLevel", "upgrade rejection must echo per-unit blockers");

            // (i) Technology prerequisites / State / reverse unlock map / engine research cost ([L2.5]).
            var techView = Batch2BaseView(0);
            techView.Technology.Queue.Clear();
            techView.Technology.AllTechnologies.Clear();
            techView.Technology.AllTechnologies.Add(new TechnologyNodeDto
            {
                DefinitionName = "Technology_Era2_Philosophy",
                EraIndex = 2,
                State = "LockedByEra",
                Cost = 380f,
                ResearchCost = 380f
            });
            techView.Technology.AllTechnologies.Add(new TechnologyNodeDto
            {
                DefinitionName = "Technology_Era2_OrganizedWarfare",
                EraIndex = 2,
                State = "LockedByTechnology",
                Prerequisites = { "Technology_Era2_Philosophy" },
                Cost = 460f,
                ResearchCost = 460f
            });
            techView.Technology.AllTechnologies.Add(new TechnologyNodeDto
            {
                DefinitionName = "Technology_Era2_ImperialPower",
                EraIndex = 2,
                State = "Available",
                Cost = 300f,
                UnlockedBy = { "BuyoutWithInfluence" },
                UnlockedActions = { "ProposeTrade" }
            });
            string techPrompt = Batch2Prompt(techView);
            string techLine = Batch2LineContaining(techPrompt, "- **Technology Prerequisites & Unlocks (engine facts; requirement chain + reverse unlock map)**");
            Assert(techLine.Length > 0, "[L2.5] must render engine technology prerequisite/state/unlock diagnostics.");
            Batch2AssertContains(techLine, "State=`LockedByTechnology`", "[L2.5] technology engine state");
            Batch2AssertContains(techLine, "Req=[", "[L2.5] unsatisfied prerequisite chain");
            Batch2AssertContains(techLine, "ResearchCost=`460` Sci", "[L2.5] engine research cost");
            Batch2AssertContains(techLine, "UnlocksActions=[", "[L2.5] reverse unlock map");
            Batch2AssertContains(techLine, "BuyoutWithInfluence", "[L2.5] unlocked action name");
            string techPanel = EnginePanelInspector.InspectPanel(techView, "research", null);
            Batch2AssertContains(techPanel, "Requires: [", "research panel must list locked-technology prerequisite names");
            var techDefaults = new TechnologyNodeDto();
            Assert(techDefaults.Prerequisites.Count == 0 && techDefaults.UnlockedBy.Count == 0 &&
                   techDefaults.UnlockedActions.Count == 0 && techDefaults.ResearchCost == null && techDefaults.Cost == null && techDefaults.InvestedScience == null &&
                   string.IsNullOrEmpty(techDefaults.State),
                "TechnologyNodeDto must default prerequisites/unlocks empty, ResearchCost unknown and State unknown.");
        });

        Run("146. Batch2 Targeting & Static Schema: BattleActionPolicy 22-State Matrix, Canonical Diplomacy Enum, use_affinity Target Contract, city_admin Item Semantics & develop_deposit DTO Gate", () =>
        {
            // (a) BattleActionPolicy: 22 engine states, participant-only commands, no guessed action.
            Assert(BattleActionPolicy.AllBattleStates.Count == 22,
                $"BattleActionPolicy must model exactly 22 engine BattleState values (got {BattleActionPolicy.AllBattleStates.Count}).");
            Assert(BattleActionPolicy.AllBattleCommands.Count == 7 && BattleActionPolicy.AllSiegeCommands.Count == 5,
                "BattleActionPolicy must expose 7 battle_command and 5 siege_command canonical actions.");
            foreach (string state in BattleActionPolicy.AllBattleStates)
            {
                Assert(BattleActionPolicy.IsKnownBattleState(state), $"`{state}` must be a known battle state.");
                Assert(BattleActionPolicy.NormalizeStateName(state.ToUpperInvariant()) == state,
                    $"Battle state normalization must be case-insensitive for `{state}`.");
            }
            Assert(!BattleActionPolicy.IsKnownBattleState("Bogus") && !BattleActionPolicy.IsKnownBattleState(""),
                "Unknown/empty battle states must not be treated as known.");
            Assert(BattleActionPolicy.ResolveBattleStateGroup("Confirmation") == "Confirmation" &&
                   BattleActionPolicy.ResolveBattleStateGroup("Siege") == "Siege" &&
                   BattleActionPolicy.ResolveBattleStateGroup("Deployment") == "Deployment" &&
                   BattleActionPolicy.ResolveBattleStateGroup("Finished") == "Finished" &&
                   BattleActionPolicy.ResolveBattleStateGroup("Bogus") == "Unknown",
                "Battle-state coarse grouping must stay stable for renderers/tests.");

            BattleCompleteState MakeBattle(string state, bool finished = false, bool instant = false,
                string attackerRetreat = "", string defenderRetreat = "")
            {
                return new BattleCompleteState
                {
                    BattleGuid = 770042UL,
                    ViewerBattleSlot = 0,
                    BattleType = "Standard",
                    BattleState = state,
                    IsFinished = finished,
                    CurrentRound = 2,
                    MaximumRoundCount = 10,
                    AttackerEmpireIndex = 0,
                    DefenderEmpireIndex = 1,
                    CanHumanInstantResolve = instant,
                    AttackerRetreatFailures = attackerRetreat,
                    DefenderRetreatFailures = defenderRetreat
                };
            }

            var missingBattle = BattleActionPolicy.Evaluate((BattleCompleteState?)null!, 0, false);
            Assert(missingBattle.ReasonTag == "MissingBattle" && !missingBattle.CanIssueAnyCommand(), "A missing battle must fail closed (MissingBattle).");
            Assert(BattleActionPolicy.Evaluate(MakeBattle("Confirmation"), -1, false).ReasonTag == "UnknownViewer",
                "An unknown viewer index must never receive battle commands.");
            var outsider = BattleActionPolicy.Evaluate(MakeBattle("Confirmation"), 2, false);
            Assert(outsider.ReasonTag == "NotParticipant" && !outsider.CanIssueAnyCommand() && outsider.AllowedBattleCommands.Count == 0,
                "A non-participating empire must receive no battle commands.");

            BattleCompleteState Live(string state,int me)
            {
                var b=MakeBattle(state,instant:true);
                b.AttackerConfirmationReady=b.DefenderConfirmationReady=false;
                b.ViewerTurn=new()
                {
                    EmpireIndex=me,BattleState=state,OwnContenderVerified=true,
                    OwnConfirmationReady=false,OwnGroupRole=me==0?"Attacker":"Defender",
                    CanConfirmNow=state=="Confirmation",CanRequestInstantResolveNow=state=="Confirmation",
                    CanRetreatNow=state is "Confirmation" or "ContenderRound",CanSurrenderNow=state=="Siege" && me==1,
                    CanSetAiControlNow=true,CanSetAutoDeployNow=true,PlayerControlEnabled=true,
                    HasAcknowledgedPhase=false,CanAcknowledgeResultNow=state=="ResultAcknowledge",
                    ViewerRole=me==0?"Attacker":"Defender"
                };
                return b;
            }
            var confirmation=BattleActionPolicy.Evaluate(Live("Confirmation",0),0,true);
            foreach (var key in new[]{"instant","confirm","ai","auto_deploy","retreat"})
                Assert(BattleActionPolicy.IsBattleCommandAllowed(confirmation,key),$"Missing native {key}.");
            Assert(!BattleActionPolicy.IsBattleCommandAllowed(confirmation,"surrender") &&
                BattleActionPolicy.IsBattleCommandAllowed(confirmation,"CONFIRM") &&
                !BattleActionPolicy.IsBattleCommandAllowed(confirmation,"ack") && confirmation.RecommendedAction=="",
                "Do not choose the player's confirmation, surrender or dismiss a premature result.");
            foreach (string state in BattleActionPolicy.AllBattleStates)
            {
                foreach (var me in new[]{0,1})
                {
                    var b=Live(state,me);
                    var decision=BattleActionPolicy.Evaluate(b,me,true);
                    bool Allowed(string s)=>BattleActionPolicy.IsBattleCommandAllowed(decision,s);
                    Assert(Allowed("surrender")== (me==1 && state=="Siege"),$"Wrong surrender role in {state}.");
                    Assert(Allowed("instant")== (state=="Confirmation") && Allowed("confirm")== (state=="Confirmation"),
                        $"Wrong confirmation phase in {state}.");
                    Assert(Allowed("ack")== (state=="ResultAcknowledge"),$"Wrong result phase in {state}.");
                    Assert(!Allowed("retreat") || state is "Confirmation" or "ContenderRound","Withdrawal in a transition.");
                    b.ViewerTurn.EmpireIndex=2;
                    Assert(!BattleActionPolicy.Evaluate(b,me,true).CanIssueAnyCommand(),"Different seat's battle became actionable.");
                }
            }
            var locked=Live("Confirmation",0);
            locked.ViewerTurn.CanRetreatNow=false;locked.AttackerRetreatFailures="ArmyLocked";
            var lockedRetreat=BattleActionPolicy.Evaluate(locked,0,true);
            Assert(!lockedRetreat.CanRetreat && !BattleActionPolicy.IsBattleCommandAllowed(lockedRetreat,"retreat") &&
                lockedRetreat.RetreatLockFailure=="ArmyLocked","Live failure was discarded.");
            locked.CanHumanInstantResolve=null;
            Assert(!BattleActionPolicy.IsBattleCommandAllowed(BattleActionPolicy.Evaluate(locked,0,true),"instant"),
                "An unknown native permission cannot enable instant resolution.");
            var defender=Live("Siege",1);
            defender.ViewerTurn.CurrentTurn=0;
            defender.ViewerTurn.WantsToContinueSiege=false;
            var sg=new SiegeSummaryDto{SiegeGuid=770043,WaitingForBesiegerFirstAction=true,
                BattleGuid=defender.BattleGuid,ViewerRole="Defender",DefenderEmpireIndex=1,
                BesiegerEmpireIndex=0,CanLaunchSortie=true,CanLaunchAssault=true};
            var siege=BattleActionPolicy.ForActiveSiege(sg,defender,1);
            Assert(siege.AllowedSiegeCommands.Contains("sortie") && siege.AllowedSiegeCommands.Contains("surrender") &&
                !siege.AllowedSiegeCommands.Contains("continue") && !siege.AllowedSiegeCommands.Contains("assault"),
                "An unknown continue flag cannot become a siege command.");
            defender.ViewerTurn.CanContinueSiegeNow=true;
            Assert(BattleActionPolicy.ForActiveSiege(sg,defender,1).AllowedSiegeCommands.Contains("continue"),
                "The native permission should apply in the open first-action window.");
            sg.SiegeDataStale=true;
            Assert(!BattleActionPolicy.ForActiveSiege(sg,defender,1).CanIssueAnyCommand(),"Stale siege.");
            Assert(BattleActionPolicy.GetAllowedSiegeCommands("SiegeContinued","Besieger",true,true).Count==0 &&
                BattleActionPolicy.GetAllowedSiegeCommands("Siege","ThirdPartyVisible",true,true).Count==0,
                "Pending transition or observer command.");
            Assert(!BattleActionPolicy.IsBattleCommandAllowed(null!, "instant"), "A null decision must not allow any action.");
            Assert(!BattleActionPolicy.IsBattleCommandAllowed(confirmation, "  "), "A blank action must not be allowed.");
            Assert(BattleActionPolicy.GetBattleCommandDisallowReason(confirmation, "not_a_command") == "UnknownAction",
                "An unknown action must report UnknownAction (never silently accepted).");
            Assert(BattleActionPolicy.GetBattleCommandDisallowReason(null!, "instant") == "MissingDecision",
                "A null decision must report MissingDecision.");
            Assert(BattleActionPolicy.FormatEcho(null!) == "BattleAction: <unavailable>",
                "A missing decision echo must be explicit, never a fabricated success.");
            string battleEcho = BattleActionPolicy.FormatEcho(confirmation, MakeBattle("Confirmation"));
            Batch2AssertContains(battleEcho, "battleId=770042", "battle echo must include the battle id");
            Batch2AssertContains(battleEcho, "Round=2/10", "battle echo must include the live round telemetry");
            Assert(BattleActionPolicy.IsNoneOrEmpty(null) && BattleActionPolicy.IsNoneOrEmpty("") &&
                   BattleActionPolicy.IsNoneOrEmpty(" None ") && !BattleActionPolicy.IsNoneOrEmpty("ArmyLocked"),
                "Failure-flags 'None'/empty detection must be exact.");

            // (b) Generic diplomacy excludes the consulate quote slot. A proposal
            // requires OrderMakeConsulatAgreementAction with an explicit agreement.
            var canonicalActions = DiplomacyActionCanonicalizer.CanonicalActions;
            Assert(canonicalActions.Length==38 && !canonicalActions.Contains("ProposeConsulatAgreement") &&
                canonicalActions.Contains("ProposeCulturalAgreement"), "Incorrect generic diplomacy action set.");
            Assert(canonicalActions.Distinct(StringComparer.OrdinalIgnoreCase).Count() == canonicalActions.Length,
                "Canonical diplomacy enum must not contain duplicates.");
            foreach (string action in canonicalActions)
            {
                Assert(action.Length > 0 && !action.Any(char.IsDigit), $"Canonical diplomacy action `{action}` must be a non-empty name (no numeric ordinal).");
                Assert(!SimulationOrderToolHandler.IsForbiddenCheatDiplomaticAction(action), $"Cheat action `{action}` must never appear in the static enum.");
                Assert(!action.StartsWith("StartToFill", StringComparison.OrdinalIgnoreCase) &&
                       !action.StartsWith("Cancel", StringComparison.OrdinalIgnoreCase),
                    $"UI multi-step internal `{action}` must never appear in the static enum.");
            }
            var diplomacySpec = TurnToolCatalog.AllSpecs["diplomacy"];
            var diplomacyEnumElement = JsonSerializer.SerializeToElement(diplomacySpec.OpenAiDefinition)
                .GetProperty("function").GetProperty("parameters").GetProperty("properties").GetProperty("action").GetProperty("enum");
            var schemaActions = diplomacyEnumElement.EnumerateArray().Select(e => e.GetString() ?? string.Empty).ToList();
            Assert(schemaActions.SequenceEqual(canonicalActions.Concat(new[] {"OpenGift","SetGiftAmount","SetGiftEntity","CancelGift"})),
                "Expose the canonical action list and the four viewer-bound editor controls.");
            string toolDefsPath = Path.Combine(Batch2RepoRoot, "src", "HumankindArena.Orchestrator", "Tools", "Catalog", "DiplomacyAndSocietyToolDefs.cs");
            string toolDefsSource = StripCSharpComments(File.ReadAllText(toolDefsPath));
            Batch2AssertContains(toolDefsSource, "DiplomacyActionCanonicalizer.CanonicalActions",
                "The tool schema must source its enum from the canonicalizer (single source of truth).");
            foreach (string forbidden in new[] { "ForceWhitePeace", "FirstMeet", "DeclareForcedWar", "StartToFill" })
                Batch2AssertNotContains(toolDefsSource, forbidden, $"The static tool defs must not hard-code the forbidden diplomacy value `{forbidden}`.");

            Assert(DiplomacyActionCanonicalizer.Resolve("DeclareWar").Route == DiplomacyActionCanonicalizer.Route.Canonical &&
                   DiplomacyActionCanonicalizer.Resolve("DeclareWar").Action == "DeclareFormalWar",
                "Legacy alias DeclareWar must normalize to DeclareFormalWar.");
            Assert(DiplomacyActionCanonicalizer.Resolve("declareformalwar").Action == "DeclareFormalWar",
                "Canonical resolution must preserve the engine's exact spelling.");
            Assert(DiplomacyActionCanonicalizer.Resolve("ProposeGift").Route == DiplomacyActionCanonicalizer.Route.ConfigureGift &&
                   DiplomacyActionCanonicalizer.Resolve("ProposeGift").Action == "propose" &&
                   DiplomacyActionCanonicalizer.Resolve("ProposeGift").Payload == "configure_gift",
                "Gift actions must route to configure_gift.");
            Assert(DiplomacyActionCanonicalizer.Resolve("CancelGiftProposition").Route == DiplomacyActionCanonicalizer.Route.ConfigureGift,
                "The gift-cancel UI step must route to configure_gift, never dispatch directly.");
            Assert(DiplomacyActionCanonicalizer.Resolve("StartToFillGiftProposition").Route == DiplomacyActionCanonicalizer.Route.Rejected &&
                   DiplomacyActionCanonicalizer.Resolve("StartToFillGiftProposition").Error.Contains("InternalDiplomaticStep", StringComparison.Ordinal),
                "UI multi-step internals must be rejected with a targeted fix-it error.");
            Assert(DiplomacyActionCanonicalizer.Resolve("12").Route == DiplomacyActionCanonicalizer.Route.Rejected &&
                   DiplomacyActionCanonicalizer.Resolve("12").Error.Contains("numeric enum ordinal", StringComparison.Ordinal),
                "Numeric enum ordinals must be rejected.");
            Assert(DiplomacyActionCanonicalizer.Resolve("ForceWhitePeace").Route == DiplomacyActionCanonicalizer.Route.Rejected &&
                   DiplomacyActionCanonicalizer.Resolve("ForceWhitePeace").Error.Contains("AntiCheatRejected", StringComparison.Ordinal),
                "Cheat/debug diplomacy actions must be rejected.");
            Assert(DiplomacyActionCanonicalizer.Resolve("").Route == DiplomacyActionCanonicalizer.Route.Rejected &&
                   DiplomacyActionCanonicalizer.Resolve("").Error.Contains("MissingAction", StringComparison.Ordinal),
                "A missing diplomacy action must be rejected explicitly.");
            Assert(DiplomacyActionCanonicalizer.Resolve("Demand").Route == DiplomacyActionCanonicalizer.Route.Rejected &&
                   DiplomacyActionCanonicalizer.Resolve("Demand").Error.Contains("grievance", StringComparison.Ordinal),
                "A demand-like non-action must point at the grievance tool.");
            Assert(DiplomacyActionCanonicalizer.Resolve("DeclareFormalWr").Route == DiplomacyActionCanonicalizer.Route.Rejected &&
                   DiplomacyActionCanonicalizer.Resolve("DeclareFormalWr").Error.Contains("Did you mean `DeclareFormalWar`", StringComparison.Ordinal),
                "A near-miss diplomacy action must get a closest-candidate fix-it suggestion.");
            Assert(DiplomacyActionCanonicalizer.IsForbiddenCheat("ForceSignWhitePeace") &&
                   !DiplomacyActionCanonicalizer.IsForbiddenCheat("DeclareFormalWar") &&
                   !DiplomacyActionCanonicalizer.IsCanonical("ForceWhitePeace"),
                "The cheat predicate must only flag forbidden engine debug actions.");

            // (c) use_affinity: static schema (no `enabled` toggle) + one fixed target parameter per ability.
            var affinitySpec = TurnToolCatalog.AllSpecs["use_affinity"];
            Assert(!affinitySpec.ParameterNames.Contains("enabled"),
                "use_affinity must not add an `enabled` parameter (static schema contract).");
            foreach (string parameter in new[] { "ability", "cityId", "territoryId", "armyId", "x", "y" })
                Assert(affinitySpec.ParameterNames.Contains(parameter), $"use_affinity must keep the flat target parameter `{parameter}`.");
            Assert(SimulationOrderToolHandler.AffinityAbilityKeys.Count == 7, "Exactly 7 Culture Affinity abilities must be supported.");

            Dictionary<string, string> Args(params (string Key, string Value)[] pairs)
            {
                var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                foreach (var pair in pairs) map[pair.Key] = pair.Value;
                return map;
            }

            (string? Error, GameActionCommandDto? Cmd) Translate(EmpireCompleteHumanView v, string tool, Dictionary<string, string> args)
                => SimulationOrderToolHandler.TranslateToBridgeCommand("call-1", tool, args, v);

            var affinityView = Batch2BaseView(0);
            affinityView.EraAndCulture.AffinityOrientation = "Scientist";
            var agrarian = Translate(affinityView, "use_affinity", Args(("ability", "agrarian_steal_pop"), ("cityId", "791")));
            Assert(agrarian.Error == null && agrarian.Cmd != null && agrarian.Cmd.ActionType == "use_affinity_ability" &&
                   agrarian.Cmd.Parameters["settlementGuid"] == "791" && agrarian.Cmd.Parameters["ability"] == "agrarian_steal_pop",
                "agrarian_steal_pop must map to use_affinity_ability(settlementGuid).");
            var agrarianWrong = Translate(affinityView, "use_affinity", Args(("ability", "agrarian_steal_pop"), ("territoryId", "5")));
            Assert(agrarianWrong.Cmd == null && agrarianWrong.Error!.Contains("WrongAffinityTargetParam", StringComparison.Ordinal) &&
                   agrarianWrong.Error.Contains("cityId", StringComparison.Ordinal),
                "agrarian_steal_pop with territoryId must be hard-rejected and name the required `cityId`.");
            var aesthete = Translate(affinityView, "use_affinity", Args(("ability", "aesthete_culture_bomb"), ("territoryId", "5")));
            Assert(aesthete.Error == null && aesthete.Cmd != null && aesthete.Cmd.Parameters["territoryIndex"] == "5",
                "aesthete_culture_bomb must map to territoryIndex.");
            var aestheteWrong = Translate(affinityView, "use_affinity", Args(("ability", "aesthete_culture_bomb"), ("cityId", "791")));
            Assert(aestheteWrong.Cmd == null && aestheteWrong.Error!.Contains("WrongAffinityTargetParam", StringComparison.Ordinal) &&
                   aestheteWrong.Error.Contains("territoryId", StringComparison.Ordinal),
                "aesthete_culture_bomb with cityId must be hard-rejected and name the required `territoryId`.");
            var expansionist = Translate(affinityView, "use_affinity", Args(("ability", "expansionist_annex"), ("armyId", "501")));
            Assert(expansionist.Error == null && expansionist.Cmd != null && expansionist.Cmd.Parameters["armyGuid"] == "501",
                "expansionist_annex must map to armyGuid.");
            var expansionistExtra = Translate(affinityView, "use_affinity", Args(("ability", "expansionist_annex"), ("armyId", "501"), ("cityId", "791")));
            Assert(expansionistExtra.Cmd == null && expansionistExtra.Error!.Contains("WrongAffinityTargetParam", StringComparison.Ordinal),
                "Extra target parameters must be rejected instead of being silently ignored.");
            var merchantView = Batch2BaseView(0);
            merchantView.EraAndCulture.AffinityOrientation = "Merchant";
            var merchant = Translate(merchantView, "use_affinity", Args(("ability", "merchant_power_investor"), ("x", "55"), ("y", "14")));
            Assert(merchant.Cmd==null && merchant.Error!=null,
                "Merchant affinity alone must not manufacture an investment quote.");
            var merchantWrong = Translate(merchantView, "use_affinity", Args(("ability", "merchant_power_investor"), ("cityId", "791"), ("x", "55"), ("y", "14")));
            Assert(merchantWrong.Cmd == null && merchantWrong.Error!.Contains("WrongAffinityTargetParam", StringComparison.Ordinal) &&
                   merchantWrong.Error.Contains("cityId", StringComparison.Ordinal),
                "merchant_power_investor must reject extra cityId target parameters.");
            Assert(Translate(affinityView, "use_affinity", Args(("ability", "bogus_ability"))).Error!.Contains("UnknownAffinityAbility", StringComparison.Ordinal),
                "An unknown affinity ability must be rejected explicitly.");
            Assert(Translate(affinityView, "use_affinity", Args()).Error!.Contains("MissingAffinityAbility", StringComparison.Ordinal),
                "A missing affinity ability must be rejected explicitly.");

            // The game changes revolution state automatically. Only normal administration actions are exposed.
            var cityAdminEnumElement = JsonSerializer.SerializeToElement(TurnToolCatalog.AllSpecs["city_admin"].OpenAiDefinition)
                .GetProperty("function").GetProperty("parameters").GetProperty("properties").GetProperty("op").GetProperty("enum");
            Assert(SimulationOrderToolHandler.CityAdminOps.Count == 11 && SimulationOrderToolHandler.CityAdminOps.Distinct().Count() == 11 &&
                   cityAdminEnumElement.EnumerateArray().Select(x => x.GetString()).SequenceEqual(SimulationOrderToolHandler.CityAdminOps) &&
                   !SimulationOrderToolHandler.CityAdminOps.Any(op=>op is "revolution" or "cancel_camp" or "cancel_project"),
                "The player operations must exclude direct revolution changes and non-player cancellation orders.");
            var adminView = Batch2BaseView(0);
            foreach (var state in new[] { "", "InRevolution", "PostRevolution", "start", "end" })
                Assert(Translate(adminView, "city_admin", Args(("op", "revolution"), ("item", state))).Cmd == null,
                    "No state or alias can force a revolution transition.");

            Assert(Translate(adminView, "city_admin", Args(("op", "unclaim_wonder"))).Error!
                    .Contains("MissingWonderItem", StringComparison.Ordinal),
                "city_admin(op=unclaim_wonder) without `item` must be rejected.");
            var unclaim = Translate(adminView, "city_admin", Args(("op", "unclaim_wonder"), ("item", "Extension_ArtificialWonder_Era3_AngkorWat")));
            Assert(unclaim.Error == null && unclaim.Cmd!.ActionType == "unclaim_wonder" &&
                   unclaim.Cmd.Parameters["wonderName"] == "Extension_ArtificialWonder_Era3_AngkorWat",
                "city_admin(op=unclaim_wonder) must pass the Wonder DefinitionName as wonderName.");
            foreach (var retired in new[]{"cancel_project","cancel_camp"})
            {
                var rejected=Translate(adminView, "city_admin", Args(("op", retired),("item","Extension_HolySite_Zoroastrism")));
                Assert(rejected.Cmd==null && rejected.Error!=null,"Unsupported cancellation accepted.");
            }
            Assert(Translate(adminView, "city_admin", Args(("op", "policy"), ("cityId", "791"))).Error!
                    .Contains("MissingPolicyTarget", StringComparison.Ordinal),
                "city_admin(op=policy) without item/priorityOrder must be rejected.");
            var policy = Translate(adminView, "city_admin", Args(("op", "policy"), ("cityId", "791"), ("item", "Policy_Balanced")));
            Assert(policy.Error == null && policy.Cmd!.ActionType == "set_assignment_policy" && policy.Cmd.Parameters["policyName"] == "Policy_Balanced",
                "city_admin(op=policy, item=...) must set an assignment policy definition.");
            var priority = Translate(adminView, "city_admin", Args(("op", "policy"), ("cityId", "791"), ("priorityOrder", "food, industry, science, money")));
            Assert(priority.Error == null && priority.Cmd!.Parameters["priorityOrder"] == "Food,Industry,Science,Money",
                "city_admin(op=policy, priorityOrder=...) must normalize the full 4-workplace permutation.");
            Assert(Translate(adminView, "city_admin", Args(("op", "policy"), ("cityId", "791"), ("item", "X"), ("priorityOrder", "Food,Industry,Science,Money"))).Error!
                    .Contains("AmbiguousPolicyTarget", StringComparison.Ordinal),
                "Passing both policy item and priorityOrder must be rejected as ambiguous.");

            // (e) develop_deposit: the DTO verdict gates dispatch (never send an order the engine already blocks).
            var depositCamp = new SettlementCompleteState
            {
                SettlementGuid = 500202UL,
                Name = "Corinth Outpost",
                Status = "Camp",
                IsCapital = false,
                MainTerritoryIndex = 19,
                Column = 55,
                Row = 14,
                TileIndex = 14 * 76 + 55
            };
            depositCamp.DepositDevelopmentOptions.Add(new DepositDevelopmentOptionDto
            {
                DepositIndex = 17,
                TileIndex = 14 * 76 + 55,
                Column = 55,
                Row = 14,
                TerritoryIndex = 19,
                ResourceName = "Resource17",
                NormalizedResourceId = "Strategic03",
                LocalizedResourceName = "Saltpeter",
                IsStrategic = true,
                ExtractorDefinitionName = "Extension_Base_Strategic03",
                CanDevelopNow = false,
                BlockReason = "TechLocked",
                FullFailureFlags = "MissingTechnology",
                RecommendedAction = "research Technology_Era1_02"
            });
            var depositView = Batch2BaseView(0);
            depositView.Meta.BridgeVersion = "0.6.0";
            depositView.Settlements.Clear();
            depositView.Settlements.Add(depositCamp);
            depositView.Meta.BridgeVersion="0.6.17";
            var selected=depositCamp.DepositDevelopmentOptions[0];
            selected.CanDevelopNow=null;selected.CanBuyWithMoney=true;selected.CanBuyWithInfluence=false;
            selected.InfluenceTotalExact=65.125m;selected.MoneyTotalExact=54.25m;
            var buy=Args(("op","buyout"),("cityId","500202"),("item",selected.ExtractorDefinitionName),("x","55"),("y","14"));
            Assert(Translate(depositView,"develop_deposit",buy).Cmd==null,"Implicit currency.");
            foreach (var status in new[]{"City","Camp"})
            foreach (var currency in new[]{"Influence","Money","Population"})
            {
                depositCamp.Status=status;buy["currency"]=currency;
                var parsed=Translate(depositView,"develop_deposit",buy);
                Assert(parsed.Cmd?.ActionType=="buyout_available_construction" && parsed.Cmd.Parameters["currency"]==currency &&
                    OutpostPurchase.Match(depositView,parsed.Cmd.Parameters,out var seat)==selected && seat==500202,
                    $"Changed {status} {currency} purchase intent. {parsed.Error}");
                var parameters=parsed.Cmd!.Parameters;
                selected.MoneyTotalExact+=0.001m;
                Assert(OutpostPurchase.Match(depositView,parameters,out _)==null,"Changed quote accepted.");
                selected.MoneyTotalExact-=0.001m;
                parameters["currency"]=currency=="Money"?"Influence":"Money";
                Assert(OutpostPurchase.Match(depositView,parameters,out _)==null,"Quote reused with another currency.");
            }
            foreach (var key in buy.Keys)
            {
                var missing=new Dictionary<string,string>(buy);missing.Remove(key);
                Assert(Translate(depositView,"develop_deposit",missing).Cmd==null,$"Inferred missing {key}.");
            }
            buy["currency"]="Gold";Assert(Translate(depositView,"develop_deposit",buy).Cmd==null,"Unknown currency guessed.");
            buy["currency"]="Money";buy["cityId"]="500203";
            Assert(Translate(depositView,"develop_deposit",buy).Cmd==null,"Changed settlement.");
            buy["cityId"]="500202";selected.ExtractorDefinitionName="";
            Assert(Translate(depositView,"develop_deposit",buy).Cmd==null,"Guessed extractor from resource.");
        });
    }
}
