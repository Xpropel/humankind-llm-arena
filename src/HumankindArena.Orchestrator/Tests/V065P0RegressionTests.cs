using System.Text.Json;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

/// <summary>
/// v0.6.5 (Wave C) P0 regression suite (tests #218-#232). Covers the five mandatory A/P0 fixes end to end
/// on the offline side: siege per-field merge rendering (participant / third party / legacy / provenance),
/// the heal fake-full-life fix (Bridge source contract + renderer consumption), wonder-placement view
/// enrichment (pure write-back + bounded async enrichment + cache fan-out), the local battle_preview
/// legality preflight (all machine-readable reasons + fail-open safety), engine FailureFlags consumption
/// (mapping/dedupe/guidance), and the v0.6.5 battles hard-lock predicate (dead attacker / third party can
/// always `end_turn`).
/// All tests are deterministic and game-engine-free. Bridge-side contracts that cannot be referenced from
/// the Orchestrator host (the plugin is a net472 assembly) are verified through comment-aware source scans
/// of the exact fix markers plus the Contracts-facing renderer behavior.
/// </summary>
public static partial class ArchitectureUnitTests
{
    private static void RunV065P0Tests(Action<string, Action> Run)
    {
        Run("218. V065 P0 DTO Fail-Closed Defaults: Siege/Heal/Battle-Preview/FailureFlags/P1 data mounts are unknown (-1/empty/false), never fabricated zeros", () =>
        {
            // ---- P0-1 siege: the new canonical size/source/stale fields default to unknown. ----
            var siege = new SiegeSummaryDto();
            Assert(siege.MilitiaMaximumSize == null,
                "SiegeSummaryDto.MilitiaMaximumSize must default to null (unknown), never a fabricated size.");
            Assert(siege.MilitiaFatigueMax == null,
                "SiegeSummaryDto.MilitiaFatigueMax must default to null (fatigue cap unknown; the extractor fills the engine constant).");
            Assert(siege.SiegeDataSource.Length == 0 && !siege.SiegeDataStale,
                "SiegeSummaryDto.SiegeDataSource must default to empty and SiegeDataStale=false.");
            Assert(siege.CurrentMilitiaCount == null && siege.MilitiaUnitsCount == null,
                "SiegeSummaryDto militia counters keep their fail-closed defaults.");

            // ---- P0-2 heal: reason/flags defaults empty (no fabricated FullLifeUnitCantBeHealed). ----
            var army = new ArmyCompleteState();
            Assert(army.HealFailureFlags.Length == 0 && army.HealFailureReason.Length == 0,
                "ArmyCompleteState heal diagnostics must default to empty (no fabricated full-life claim).");
            Assert(army.CanHealNow == null && army.HealCost == null,
                "ArmyCompleteState must default CanHealNow=null / HealCost=null until the engine proves otherwise.");

            // ---- P0-4 attack-preview targetability facts default fail-closed. ----
            Assert(army.IsAtWarWithViewer == null && army.IsAdjacentToViewerArmy == null &&
                   army.MinDistanceToOwnArmy == null && army.CanBeAttackPreviewTarget == null &&
                   army.AttackPreviewUnavailableReason == null && army.Domain.Length == 0,
                "ArmyCompleteState v0.6.5 attack-preflight facts must all default fail-closed.");
            Assert(army.MercenaryDurationInTurns == null && army.UnitsTotalCount == -1,
                "ArmyCompleteState v0.6.5 mercenary duration / unit total must default to null / -1.");
            Assert(army.AvailableUnitTags.Count == 0,
                "ArmyCompleteState.AvailableUnitTags must default to an empty list (own-army extraction fills it).");

            var military = new MilitaryCompleteState();
            Assert(military.OwnArmiesTotalCount == -1 && military.VisibleForeignArmiesTotalCount == -1 &&
                   military.ForeignArmyUnitsTotalCount == -1,
                "MilitaryCompleteState v0.6.5 list totals must default to -1 (unknown; renderers fall back to list counts).");

            // ---- P0-5 order FailureFlags contract. ----
            var actionResult = new GameActionResultDto();
            Assert(actionResult.EngineFailureFlags==null && actionResult.FailureCode==null && actionResult.ValidationReadings==null,
                "GameActionResultDto.EngineFailureFlags/FailureCode must remain unknown when no engine check exists.");
            Assert(actionResult.OutcomeKind == OrderOutcomeKind.Failed,
                "GameActionResultDto.OutcomeKind must stay fail-closed (Failed) at the v0.6.5 baseline.");

            // ---- P1 mounts: battle report / reinforcement / bombard preview absent by default. ----
            var battle = new BattleCompleteState();
            Assert(battle.Report == null && battle.Reinforcements.Count == 0 && battle.BombardPreview == null,
                "BattleCompleteState v0.6.5 Report/Reinforcements/BombardPreview must default to null/empty (unknown, never fabricated).");
            var report = new BattleReportDto();
            Assert(!report.Available && report.RoundCount == null && report.MaximumRoundPerTurn == null &&
                   report.Units.Count == 0 && report.ExternalSupports.Count == 0 && report.Warnings.Count == 0,
                "BattleReportDto must default fail-closed (Available=false, -1 counters, empty lists).");
            var reportUnit = new BattleReportUnitDto();
            Assert(reportUnit.EmpireIndex == -1 && reportUnit.HealthRatio == null && reportUnit.AttackDamage == null &&
                   reportUnit.UnitsKilled == null && reportUnit.DefinitionName.Length == 0 && !reportUnit.IsVisibleToViewer,
                "BattleReportUnitDto must default fail-closed (no client-side combat math, viewer visibility only).");
            var bombard = new BombardPreviewDto();
            Assert(!bombard.Available && !bombard.IsValid && bombard.AttackerCombatStrength == null &&
                   bombard.Results.Count == 0 && bombard.AntiAirSources.Count == 0,
                "BombardPreviewDto must default fail-closed.");

            // ---- P1 economy/empire mounts default unknown. ----
            var meta = new TurnMetaAndVictoryState();
            Assert(meta.EmpireInfo.CurrentAgentCount == null && meta.EmpireInfo.OverallAgentCount == null &&
                   meta.EmpireInfo.ResearchStock == null && meta.EmpireInfo.CapitalSettlementIndex == -1 &&
                   meta.EmpireInfo.ChangeCapitalRemainingCooldown == null &&
                   meta.EmpireInfo.AvailableSiegeUnits.Count == 0 && meta.EmpireInfo.CurrentTechnologyInfo == null &&
                   meta.EmpireInfo.EraStarCatchupInfos.Count == 0,
                "EmpireInfoExtraDto must default fail-closed (-1 / null / empty, never fabricated UI values).");
            var city = new SettlementCompleteState();
            Assert(city.CurrentProductionInvested == null && city.CurrentProductionStock == null &&
                   city.OwnDistrictsTotalCount == null,
                "SettlementCompleteState v0.6.5 production-invested / district totals keep fail-closed defaults.");
            var economy = new EconomyAndResourcesState();
            Assert(economy.MercenaryInfos.Count == 0,
                "EconomyAndResourcesState.MercenaryInfos must default to empty (never fabricated contracts).");
            var resource = new EmpireResourceStateDto();
            Assert(resource.IsWondrous==null && resource.HaveGodAccess==null &&
                   resource.ResourceFailureFlags==null && resource.UnlockInfo==null &&
                   resource.NeedToBeUnlocked==null && resource.IsResourceUnlocked==null,
                "EmpireResourceStateDto v0.6.5 availability/unlock surface must default fail-closed.");
            var mercenary = new MercenaryInfoDto();
            Assert(mercenary.MercenaryIndex == -1 && mercenary.RenterEmpireIndex == -1 &&
                   mercenary.LenderEmpireIndex == -1 && mercenary.NumberOfTurnRemaining == null &&
                   mercenary.TurnWhenRentingStarted == null && mercenary.BattleThirdPartyReinforcement == null,
                "MercenaryInfoDto must default fail-closed.");
            var collectible = new CuriosityDto();
            Assert(collectible.DefinitionName.Length == 0 && !collectible.IsVisible && !collectible.IsCollected,
                "CuriosityDto v0.6.5 canonical collectible fields must default empty/false.");
            var territory = new TerritoryCompleteState();
            Assert(territory.Claimed==null && territory.Patrolled==null && territory.PatrolledByEmpireBits==null &&
                   territory.AdminCenterTileIndex == -1 && territory.DemilitarizedByEmpireIndex == -1 &&
                   territory.RoundHouseIndex == -1,
                "TerritoryCompleteState v0.6.5 public status fields must default fail-closed.");
            var wonders = new WondersAndProjectsState();
            Assert(wonders.ClaimableWondersTotalCount == -1,
                "WondersAndProjectsState.ClaimableWondersTotalCount must default to -1 (unknown, not 0).");

            // ---- P1 technology / religion / diplomacy mounts default unknown. ----
            var tech = new TechnologyNodeDto();
            Assert(tech.ResearchCost == null && !tech.IsEraLocked && !tech.IsPrerequisiteLocked &&
                   tech.UnsatisfiedPrerequisites.Count == 0 && tech.UnlockedBy.Count == 0 &&
                   tech.UnlockedActions.Count == 0 && tech.UnlockedArmySlots.Count == 0,
                "TechnologyNodeDto v0.6.5 research/lock/unlock fields must default fail-closed.");
            var currentTech = new CurrentTechnologyInfoDto();
            Assert(currentTech.ResearchCost == null && currentTech.ResearchInvestedInPercent == null &&
                   currentTech.NumberOfRemainingResearchTurn == null && currentTech.TechnologyDefinitionName.Length == 0,
                "CurrentTechnologyInfoDto must default fail-closed.");
            var religion = new ReligionCompleteState();
            Assert(religion.FollowersCount == null && religion.InfluencedTerritoryCount == null &&
                   religion.NumberOfEmpires == null && religion.TenetTiers.Count == 0,
                "ReligionCompleteState v0.6.5 follower/territory/tenet-tier aggregates must default to unknown/empty.");
            var tenetTier = new TenetTierInfoDto();
            Assert(tenetTier.TierIndex == -1 && tenetTier.FollowersThreshold == null &&
                   tenetTier.NumberOfRemainingTenets == null && tenetTier.CanChoose == null &&
                   tenetTier.FailureFlags == null,
                "TenetTierInfoDto must default fail-closed.");
            var tenet = new TenetDto();
            Assert(tenet.PreviousTenetIndex == null && tenet.PreviousTenetName == null && tenet.OwnerReligionIndex == null &&
                   tenet.FollowersThreshold == null && tenet.RemainingTenets == null &&
                   tenet.ChooseFailureFlags == null,
                "TenetDto v0.6.5 prerequisite/threshold fields must default fail-closed.");
            var religionSummary = new ReligionSummaryDto();
            Assert(religionSummary.FounderEmpireIndex == null && religionSummary.LeaderEmpireIndex == null &&
                   religionSummary.InfluencedTerritoryCount == null && religionSummary.DioceseCount == null &&
                   religionSummary.NumberOfEmpires == null,
                "ReligionSummaryDto v0.6.5 per-religion influence/diocese/empire counts must default to null.");
            var relation = new MajorDiplomaticRelationDto();
            Assert(relation.LeverageActions.Count == 0 && relation.BribeCosts.Count == 0 &&
                   relation.GrievanceOpportunities.Count == 0 &&
                   relation.InstantMoraleGainByLeverageActionReduceWar == null &&
                   relation.RenounceGrievanceLeveragePoint == null,
                "MajorDiplomaticRelationDto embassy fields must default to empty or unknown.");
            var leverage = new LeverageActionDto();
            Assert(leverage.Name.Length == 0 && !leverage.IsAvailable && leverage.LeveragePointCost == null &&
                   leverage.DurationTurns == null && leverage.LastUsedTurn == -1 && leverage.CooldownRemainingTurns == null,
                "LeverageActionDto must default fail-closed.");
            var bribe = new BribeCostDto();
            Assert(bribe.CostKind.Length == 0 && bribe.Name.Length == 0 && bribe.Index == -1 && bribe.Cost == null,
                "BribeCostDto must default fail-closed.");
            var opportunity = new GrievanceOpportunityDto();
            Assert(opportunity.GrievanceIndex == -1 && opportunity.Cost == null && opportunity.CooldownTurns == null &&
                   opportunity.MoralGain == null && opportunity.LeveragePointGain == null && opportunity.NumberOfUsableGrievances == null,
                "GrievanceOpportunityDto must default fail-closed.");
            var gift = new GiftPropositionDto();
            Assert(gift.MoneyMax == null && gift.InfluenceMax == null && gift.MoneyMaxExact == null &&
                   gift.InfluenceMaxExact == null && gift.AvailableEntities.Count == 0,
                "GiftPropositionDto must leave unobserved limits unknown.");
            var giftEntity = new GiftEntityOptionDto();
            Assert(giftEntity.EntityName.Length == 0 && giftEntity.GiftType.Length == 0 && giftEntity.FailureFlags.Length == 0,
                "GiftEntityOptionDto v0.6.5 entity metadata must default empty.");

            // ---- P2 inspection mounts default unknown. ----
            var inspection = new DefinitionInspectionDto();
            Assert(inspection.EffectiveDurationTurns == null && inspection.GameSpeedMultiplier == null &&
                   inspection.SourceWarnings.Count == 0,
                "DefinitionInspectionDto v0.6.5 duration/game-speed/source warnings must default fail-closed.");
            var group = new DefinitionEffectGroupDto();
            Assert(group.ConditionIndex == -1 && group.ConditionHeader.Length == 0,
                "DefinitionEffectGroupDto v0.6.5 condition correlation must default to unknown.");
            var battleUnit = new BattleUnitDto();
            Assert(battleUnit.CombatHealthRatio == null && battleUnit.TotalHealth == null &&
                   battleUnit.AttackDamage == null && battleUnit.UnitsKilled == null && battleUnit.AntiAirCombatStrength == null && !battleUnit.IsDead,
                "BattleUnitDto v0.6.5 per-unit combat detail must default fail-closed.");
        });

        Run("219. V065 P0 Siege Per-Field Merge Render: participant shows Militia=count/MilitiaMaximumSize + Fatigue=stock/cap + provenance on prompt/panel/map (never swaps size and fatigue)", () =>
        {
            var siege = V065MakeSiege(BattleActionPolicy.ViewerRoleBesieger);
            var view = V065SiegeView(siege);

            string prompt = V065Prompt(view);
            Batch2AssertContains(prompt, "Militia=`4/5`", "prompt siege line must render the canonical militia count/size pair (v0.6.5 merge)");
            Batch2AssertContains(prompt, "Fatigue=`6/100`", "prompt siege line must render the fatigue cap (100) separately from the militia size (5)");
            Batch2AssertNotContains(prompt, "SiegeData=`Merged`", "fresh merged siege provenance must be suppressed to avoid internal noise");
            Batch2AssertContains(prompt, "FortificationImprovement=`Stone Walls`", "localized fortification improvement name must be rendered (not the raw definition)");
            Batch2AssertContains(prompt, "CanAssault=`True`", "participant prompt siege line keeps the actionable CanAssault flag");
            Batch2AssertContains(prompt, "BattleId=`770042`", "participant prompt siege line must route to siege_command via BattleId");
            Batch2AssertNotContains(prompt, "Militia=`4/100`", "militia size must never be rendered with the fatigue cap as denominator (old v0.6.4 bug)");
            Batch2AssertNotContains(prompt, "MilitiaFatigueMax", "raw engine field names must not leak into the prompt");

            string panel = V065Panel(view, "military");
            Batch2AssertContains(panel, "Militia=`4/5`", "view_panel(military) must share the same canonical militia tag as the prompt");
            Batch2AssertContains(panel, "Fatigue=`6/100`", "view_panel(military) must share the same canonical fatigue tag as the prompt");
            Batch2AssertNotContains(panel, "SiegeData=`Merged`", "fresh merged siege provenance must be suppressed in view_panel(military)");
            Batch2AssertContains(panel, "CanLaunchAssault=`True`", "view_panel(military) participant row keeps the engine action flags");
            Batch2AssertContains(panel, "Stone Walls", "view_panel(military) renders the localized fortification improvement");
            Batch2AssertNotContains(panel, "Militia=`4/100`", "view_panel(military) must not swap militia size and fatigue cap");

            // The map lens is the third surface: it must reuse the very same canonical vocabulary.
            string mapTag = LiveMapDatabase.FormatActiveSiegeTag(siege);
            Batch2AssertContains(mapTag, "Militia=`4/5`", "map_hex siege tag must reuse MilitiaMaximumSize, not the fatigue cap");
            Batch2AssertContains(mapTag, "Fatigue=`6/100`", "map_hex siege tag must render the fatigue cap separately (participant only)");
            Batch2AssertNotContains(mapTag, "SiegeData=`Merged`", "fresh merged siege provenance must be suppressed in map_hex siege tag");
            Batch2AssertContains(mapTag, "CanAssault=`true`", "map_hex participant tag keeps the engine action flags");
            Batch2AssertNotContains(mapTag, "Militia=`4/100`", "map_hex must not swap militia size and fatigue cap");
            Batch2AssertContains(V065Code("src/HumankindArena.CliHost/Map/MapHexAndPinsLens.cs"), "FormatActiveSiegeTag(",
                "map_hex must keep consuming the shared siege formatter (single vocabulary, no third hand-rolled line)");

            // Stale L1 fallback must be visible on every surface (ZeroRender sessions).
            var stale = V065MakeSiege(BattleActionPolicy.ViewerRoleDefender);
            stale.SiegeDataSource = "L1";
            stale.SiegeDataStale = true;
            Batch2AssertContains(V065Prompt(V065SiegeView(stale)), "SiegeData=`L1:STALE`",
                "prompt must flag an L1-fallback siege row as STALE instead of hiding the degraded provenance");
            Batch2AssertContains(LiveMapDatabase.FormatActiveSiegeTag(stale), "SiegeData=`L1:STALE`",
                "map_hex must flag an L1-fallback siege row as STALE");
        });

        Run("220. V065 P0 Siege Third-Party & Legacy Compatibility: visible third party gets the public summary only; legacy snapshots keep the old militia denominator without inventing a fatigue cap", () =>
        {
            // (a) Third party: public quantities (works/militia/strength/fortification) stay visible; every
            // participant-only action input is withheld and no participant field leaks into the prompt/panel/map.
            var third = V065MakeSiege(BattleActionPolicy.ViewerRoleThirdPartyVisible);
            third.BattleGuid = 0UL;
            third.ViewerBattleSlot = -1;
            var thirdView = V065SiegeView(third);
            string thirdPrompt = V065Prompt(thirdView);
            Batch2AssertContains(thirdPrompt, "Militia=`4/5`", "a visible third-party siege must still show the public militia size");
            Batch2AssertContains(thirdPrompt, "SiegeWorks=`40/100`", "a visible third-party siege must still show the public works stock/max");
            Batch2AssertNotContains(thirdPrompt, "CanAssault=", "third-party prompt rows must never expose participant action flags");
            Batch2AssertNotContains(thirdPrompt, "CanSortie=", "third-party prompt rows must never expose participant action flags");
            Batch2AssertNotContains(thirdPrompt, "SiegeEngineFailureFlags=", "third-party prompt rows must never expose participant engine flags");
            Batch2AssertNotContains(thirdPrompt, "BattleId=", "third-party prompt rows must never expose the siege battle GUID");
            string thirdPanel = V065Panel(thirdView, "military");
            Batch2AssertContains(thirdPanel, "ThirdPartyVisible (public summary)", "view_panel(military) must label the third-party role");
            Batch2AssertNotContains(thirdPanel, "CanLaunchAssault=", "view_panel third-party row must stay participant-only-free");
            Batch2AssertNotContains(thirdPanel, "CanLaunchSortie=", "view_panel third-party row must stay participant-only-free");
            string thirdMap = LiveMapDatabase.FormatActiveSiegeTag(third);
            Batch2AssertContains(thirdMap, "participant-only action inputs withheld", "map_hex third-party tag must state the FoW boundary");
            Batch2AssertNotContains(thirdMap, "CanAssault=", "map_hex third-party tag must never expose participant actions");
            Batch2AssertNotContains(thirdMap, "CanSortie=", "map_hex third-party tag must never expose participant actions");
            Batch2AssertNotContains(thirdMap, "EngineFailureFlags=", "map_hex third-party tag must never expose participant engine flags");

            // (b) Legacy Batch-2 snapshot (no v0.6.5 fields): the historical convention stored the militia
            // SIZE in MilitiaFatigueMax; the resolver must keep rendering that size as the denominator and
            // must NOT print it as a fatigue cap (no fabricated fatigue line).
            var legacy = V065MakeSiege(BattleActionPolicy.ViewerRoleBesieger, includeNewFields: false);
            string legacyPrompt = V065Prompt(V065SiegeView(legacy));
            Batch2AssertContains(legacyPrompt, "Militia=`4/8`", "legacy snapshot must keep rendering the militia size carried by MilitiaFatigueMax");
            Batch2AssertNotContains(legacyPrompt, "Fatigue=`6/8`", "legacy snapshot must never present the militia size as a fatigue cap");
            Batch2AssertNotContains(legacyPrompt, "SiegeData=", "legacy snapshot (empty SiegeDataSource) must stay byte-compatible (no provenance tag)");

            // (c) Engine sentinels (2,147,483.x FixedPoint max) must render Unknown, never as a huge number.
            var sentinel = V065MakeSiege(BattleActionPolicy.ViewerRoleDefender);
            sentinel.SettlementFortification = null; // NativeValue rejects the raw endpoint before Single conversion.
            sentinel.SiegeDataSource = "UI";
            string sentinelMap = LiveMapDatabase.FormatActiveSiegeTag(sentinel);
            Batch2AssertContains(sentinelMap, "Fortification=`Unknown`", "engine FixedPoint sentinels must render Unknown, never 2147483.8");
            Batch2AssertNotContains(sentinelMap, "2147483", "raw engine FixedPoint sentinel leaked into the map siege tag");
        });

        Run("221. V065 P0 Siege Merge Root-Cause Contract: Bridge merges UI+L1 per field, reads the real MilitiaMaximumSize and keeps the engine fatigue cap (source markers)", () =>
        {
            const string mergePath = "src/HumankindLLMBridge/Extractors/SiegeDataMerge.cs";
            Assert(V065FileExists(mergePath), "v0.6.5 must add the per-field siege merge helper SiegeDataMerge.cs");
            Assert(V065LineCount(mergePath) <= 1000, $"SiegeDataMerge.cs must stay modular (got {V065LineCount(mergePath)} lines).");
            string code = V065Code(mergePath);

            // Real L1 source + viewer-role-aware merge machinery.
            Batch2AssertContains(V065Source(mergePath), "Simulation.World.SiegeInfo", "the merge must read the L1 Simulation.World.SiegeInfo pool (UI frame is not authoritative)");
            Batch2AssertContains(code, "MergeSiegeFloat", "the merge must be per-field (not all-or-nothing UI preference)");
            Batch2AssertContains(code, "int? currentMilitiaCount = source?.CurrentMilitiaCount;", "integer counts come from the same bound siege");
            Batch2AssertContains(code, "IsSiegeMergeUiRowLooksZeroed", "the ZeroRender symptom (UI frame present, numbers zeroed) must be detected");
            Batch2AssertContains(code, "FindSiegeMergeL1Match", "UI rows must be matched to their L1 counterpart by stable identity");
            Batch2AssertContains(code, "SiegeMergeSourceMerged", "rows combining UI+L1 facts must report the Merged provenance");
            Batch2AssertContains(code, "SiegeDataSource", "the merged DTO must carry the data-source provenance");
            Batch2AssertContains(code, "SiegeDataStale", "the merged DTO must carry the stale flag");
            Batch2AssertContains(code, "uiFrameZeroed || !hasUi || uiRowLooksZeroed", "stale must be set on UI-zeroed / missing-UI / zeroed-row cases");

            // The two historically-confused quantities are now read from their own engine fields.
            Batch2AssertContains(code, "MilitiaMaximumSize", "the real engine militia maximum size must be read (live 5, not the fatigue cap)");
            Batch2AssertContains(code, "GetMaximumMilitiaFatigueStock",
                "the fatigue cap must query the native speed-scaled engine method, never the militia unit count");
            Batch2AssertContains(code, "DefaultGameSpeedMultiplier",
                "the fatigue cap must read the active game speed multiplier");
            Batch2AssertContains(code, "ComputeSpeedScaledMilitiaFatigueMax",
                "the fatigue cap fallback must use the speed-scaled helper rather than the static 100 constant");
            Batch2AssertContains(code, "MilitiaFatigueStock", "the militia fatigue stock must stay a separate merged quantity");
            Batch2AssertNotContains(code, "MilitiaFatigueMax = (float)currentMilitiaCount",
                "the v0.6.4 bug that mirrored the militia SIZE into MilitiaFatigueMax must never return");

            // Participant-only recomputation uses the engine's own predicates.
            Batch2AssertContains(code, "CanEmpireLaunchAssault", "participant CanLaunchAssault must be recomputed from the engine read-only predicate");
            Batch2AssertContains(code, "CanEmpireLaunchSortie", "participant CanLaunchSortie must be recomputed from the engine read-only predicate");
            Batch2AssertContains(code, "WaitingForBesiegerFirstAction", "participant waiting flag must be recomputed from the engine predicate");
            Batch2AssertContains(code, "participant ?", "L1 object-graph reads must stay participant-only (third party is viewer-safe)");

            // Called from the normal siege extraction path.
            string facts = V065Code("src/HumankindLLMBridge/Extractors/SiegeStateFacts.cs");
            Batch2AssertContains(facts, "ReadSiegeMergeL1Rows", "SiegeStateFacts must route through the new per-field merge (no legacy UI-first path left)");
            Batch2AssertContains(facts, "BuildSiegeMergeRow", "the extraction path must build rows through the merge helper");
            Batch2AssertContains(facts, "uiFrameZeroed", "the extraction path must detect the ZeroRender zeroed-UI-frame symptom");
        });

        Run("222. V065 P0 Heal Fake-Full-Life Fix: the engine EditableProperty health is read correctly, a damaged army never reaches '100% HP', and the renderer suppresses bogus full-life diagnostics", () =>
        {
            // Per-unit health comes from the current AI unit projection. The bridge
            // asks the native order validator rather than guessing HP from a field.
            string access = V065Code("src/HumankindLLMBridge/SandboxAccess.ArmyCare.cs");
            Batch2AssertContains(access, "ValidateOrderHealUnits", "healing must use the real order validator");
            Batch2AssertContains(access, "u.CanHealNow=ValidateCareOrder", "read each unit independently");
            Batch2AssertContains(access, "u.HealCostExact=NativeValue.ExactPrice", "a real zero must survive the price conversion");
            Batch2AssertNotContains(access, "AccessTools.Field(FiUnitHealthRatio.FieldType, Value)",
                "the broken field-based EditableProperty.Value reflection must be gone");
            string extractor = V065Code("src/HumankindLLMBridge/Extractors/MilitaryAndCombatExtractor.cs");
            Batch2AssertContains(extractor, "HealthRatio = NativeValue.Number(unit.HealthRatio)", "the roster must read actual per-unit HP");
            Batch2AssertNotContains(extractor, "HealthRatio = 1f", "missing HP must never be assigned full health");
            Batch2AssertContains(V065Code("src/HumankindLLMBridge/Extractors/SettlementLegalityFacts.cs"),
                "ReadArmyCare(viewerEmpire.EmpireIndex,army)", "read the selected seat's own order diagnostics");

            // (b) Renderer behavior: a visibly damaged army with the old bogus flag must not be shown as
            // full life; the humanized message must point at the real eligibility instead.
            var view = Batch2BaseView(0);
            var damaged = V065MakeArmy(501UL, 0, 21, 15, healthRatio: 0.55f, unitCount: 2);
            damaged.IsLocked = false;
            damaged.HealFailureFlags = "FullLifeUnitCantBeHealed";
            damaged.HealFailureReason = "FullLifeUnitCantBeHealed (all units already at 100% HP)";
            damaged.CanHealNow = false;
            damaged.HealCost = 25f;
            view.Military.OwnArmies.Clear();
            view.Military.OwnArmies.Add(damaged);
            view.Military.OwnArmyCount = 1;
            Assert(EnginePanelInspector.IsBridgeBrokenHealDiag(damaged),
                "the fixture must be recognized as the legacy broken full-life diagnostic (positive control).");
            string humanized = EnginePanelInspector.FormatHumanizedHealFailureReason(damaged, view, damaged.HealFailureReason);
            Batch2AssertNotContains(humanized, "all units already at 100% HP",
                "a damaged army must never be described as already at full HP");
            Batch2AssertContains(humanized, "ELIGIBLE in friendly Terr#3",
                "the humanized reason must point at the real friendly-territory heal eligibility");
            Batch2AssertContains(humanized, "5010:Unit 0(55%)", "the damaged-unit HP evidence must be surfaced (unit 5010 at 55%)");
            string healTag = EnginePanelInspector.FormatArmyHealStatusTag(damaged, view);
            Batch2AssertContains(healTag, "InstantHeal=", "the damaged army must carry an instant-heal status tag");
            Batch2AssertNotContains(healTag, "100% HP", "the heal status tag must never claim full life for a damaged army");
            Batch2AssertContains(healTag, "ELIGIBLE", "the broken diag on a damaged army must render as heal-eligible, not full-life");

            // Clean positive control: a full-life army must render no heal tag at all.
            var healthy = V065MakeArmy(502UL, 0, 22, 15, healthRatio: 1f, unitCount: 1);
            Assert(EnginePanelInspector.FormatArmyHealStatusTag(healthy, view).Length == 0,
                "a 100% HP army must not render a heal status tag (no noisy fake decisions).");
        });

        Run("223. V065 P0 Wonder Placement Enrichment: pure preview write-back is exact, fail-closed on rejection, bounded to <=8 claimable wonders/turn, cache fan-out is safe", () =>
        {
            WonderPlacementEnricher.ClearCacheForTesting();

            // (a) Pure write-back contract: only a genuinely succeeded preview with a known tile count writes.
            var wonder = V065MakeWonder("Extension_ArtificialWonder_Era3_AngkorWat", claimableNow: true);
            Assert(!WonderPlacementEnricher.ApplyPreviewResult(null, new WonderPlacementPreviewDto { Succeeded = true, ValidTileCount = 3 }),
                "null wonder must fail closed (false).");
            Assert(!WonderPlacementEnricher.ApplyPreviewResult(wonder, null),
                "null preview must fail closed (false).");
            Assert(!WonderPlacementEnricher.ApplyPreviewResult(wonder, new WonderPlacementPreviewDto { Succeeded = false, ValidTileCount = 3 }),
                "a failed preview must never write placement facts.");
            Assert(wonder.ValidPlacementSitesKnown == false && wonder.ValidPlacementSiteCount == null && wonder.ValidPlacementCityCount == null,
                "failed previews must leave the wonder at its fail-closed defaults.");
            Assert(!WonderPlacementEnricher.ApplyPreviewResult(wonder, new WonderPlacementPreviewDto { Succeeded = true, ValidTileCount = -1 }),
                "an unknown tile count (-1) must fail closed (never a fabricated 0).");
            Assert(wonder.ValidPlacementSitesKnown == false,
                "unknown tile count must leave ValidPlacementSitesKnown=false (not-evaluated is preserved).");

            var okPreview = new WonderPlacementPreviewDto
            {
                Succeeded = true,
                ValidTileCount = 3,
                PerSettlement = new List<WonderPlacementSiteDto>
                {
                    new() { SettlementGuid = 791UL, SettlementName = "Babylon", ValidTileCount = 0 },
                    new() { SettlementGuid = 792UL, SettlementName = "Akkad", ValidTileCount = 3 }
                }
            };
            Assert(WonderPlacementEnricher.ApplyPreviewResult(wonder, okPreview),
                "a succeeded preview with a known tile count must write back.");
            Assert(wonder.ValidPlacementSitesKnown==true && wonder.ValidPlacementSiteCount == 3 && wonder.ValidPlacementCityCount == 1,
                "write-back must set known=true, tile count=3 and the count of cities with >=1 valid site (1).");

            var noBreakdown = V065MakeWonder("Extension_ArtificialWonder_Era3_Petra", claimableNow: true);
            Assert(WonderPlacementEnricher.ApplyPreviewResult(noBreakdown, new WonderPlacementPreviewDto { Succeeded = true, ValidTileCount = 2 }),
                "a preview without a per-settlement breakdown still writes the known tile count.");
            Assert(noBreakdown.ValidPlacementSitesKnown==true && noBreakdown.ValidPlacementSiteCount == 2 && noBreakdown.ValidPlacementCityCount == null,
                "without a per-settlement breakdown a positive tile count cannot be attributed to a city => city count stays -1.");

            var zeroSites = V065MakeWonder("Extension_ArtificialWonder_Era3_Colosseum", claimableNow: true);
            Assert(WonderPlacementEnricher.ApplyPreviewResult(zeroSites, new WonderPlacementPreviewDto { Succeeded = true, ValidTileCount = 0 }),
                "a proven 0-site preview must be written (hard BLOCKED evidence, not 'unknown').");
            Assert(zeroSites.ValidPlacementSitesKnown==true && zeroSites.ValidPlacementSiteCount == 0 && zeroSites.ValidPlacementCityCount == 0,
                "0 valid sites => known 0 tiles and 0 valid cities (hard BLOCKED, never NotEvaluated).");

            // (b) Bounds/constants are part of the P0 fairness contract. v0.6.7 (O-H5): the per-call client timeout is
            // deliberately aligned ABOVE the Bridge wonder-preview queue budget (2500ms) instead of racing it, a
            // whole-turn budget bounds the enrichment pass, and a fleet-wide in-flight cap stops 4 empires starting a
            // turn together from flooding the single Unity main-thread order queue. The fail-fast breaker stays 2.
            Assert(WonderPlacementEnricher.MaxWondersPerTurn == 8,
                "at most 8 claimable wonders may be previewed per turn (fairness/action-budget parity).");
            Assert(WonderPlacementEnricher.PerCallTimeoutMs == 3_000 && WonderPlacementEnricher.TotalBudgetMs == 15_000 &&
                   WonderPlacementEnricher.MaxConcurrentPreviewRequests == 2 &&
                   WonderPlacementEnricher.FailFastAfterConsecutiveFailures == 2,
                $"the per-call timeout must be 3000ms (> bridge queue), the whole-turn budget 15000ms, the fleet-wide in-flight cap 2 and the fail-fast breaker 2 (got {WonderPlacementEnricher.PerCallTimeoutMs}/{WonderPlacementEnricher.TotalBudgetMs}/{WonderPlacementEnricher.MaxConcurrentPreviewRequests}/{WonderPlacementEnricher.FailFastAfterConsecutiveFailures}).");
            Assert(WonderPlacementEnricher.PerCallTimeoutMs > 2_500,
                "the client per-call timeout must exceed the Bridge's 2500ms wonder-preview queue budget (O-H5).");

            // (c) Enrichment is a bounded no-op when there is no bridge: fail-closed, never fabricated.
            var emptyView = Batch2BaseView(0);
            emptyView.WondersAndProjects.ArtificialWonders.Clear();
            var emptySummary = WonderPlacementEnricher.EnrichAsync(emptyView, null, 0, 12, null, CancellationToken.None).GetAwaiter().GetResult();
            Assert(emptySummary.ClaimableWonders == 0 && emptySummary.Evaluated == 0 && emptySummary.SkipReason == "NoWonders",
                $"a view without wonders must short-circuit as NoWonders (got {emptySummary.SkipReason}).");
            Assert(WonderPlacementEnricher.EnrichAsync(null, null, 0, 12, null, CancellationToken.None).GetAwaiter().GetResult().SkipReason == "NoWonders",
                "a null view must be tolerated and short-circuit as NoWonders (enrichment can never break a turn).");

            var claimableView = Batch2BaseView(0);
            claimableView.WondersAndProjects.ArtificialWonders.Clear();
            for (int i = 0; i < 10; i++)
                claimableView.WondersAndProjects.ArtificialWonders.Add(
                    V065MakeWonder($"Extension_ArtificialWonder_Era3_Claim{i:D2}", claimableNow: true));
            var noBridgeSummary = WonderPlacementEnricher.EnrichAsync(claimableView, null, 0, 12, null, CancellationToken.None).GetAwaiter().GetResult();
            Assert(noBridgeSummary.ClaimableWonders == 8,
                $"only the first {WonderPlacementEnricher.MaxWondersPerTurn} claimable wonders may be selected (got {noBridgeSummary.ClaimableWonders}).");
            Assert(noBridgeSummary.Evaluated == 0 && noBridgeSummary.Known == 0 && noBridgeSummary.Failed == 0 &&
                   noBridgeSummary.SkipReason == "NoBridge",
                "without a bridge client every wonder keeps Known=false and the summary reports NoBridge.");
            Assert(claimableView.WondersAndProjects.ArtificialWonders.All(w =>
                       w.ValidPlacementSitesKnown!=true && w.ValidPlacementSiteCount == null && w.ValidPlacementCityCount == null),
                "a no-bridge enrichment pass must not write any fabricated placement facts.");

            // (d) Cache fan-out without a preview pass returns 0 (no stale cross-turn data is applied).
            var cachedView = Batch2BaseView(0);
            cachedView.WondersAndProjects.ArtificialWonders.Clear();
            cachedView.WondersAndProjects.ArtificialWonders.Add(V065MakeWonder("Extension_ArtificialWonder_Era3_Cache", claimableNow: true));
            Assert(WonderPlacementEnricher.ApplyCachedResults(cachedView, 0, 12, null) == 0,
                "an empty per-turn cache must apply 0 results (never a cross-turn stale write).");
            Assert(WonderPlacementEnricher.ApplyCachedResults(null, 0, 12, null) == 0,
                "ApplyCachedResults must tolerate a null view (never throws).");

            // (e) Wiring: the Round-1 view preparation calls the enrichment and mid-turn refreshes re-apply the cache.
            string session = V065Code("src/HumankindArena.Orchestrator/EmpireTurnToolSession.cs");
            Batch2AssertContains(session, "WonderPlacementEnricher.EnrichAsync", "the turn session must enrich the view before the Round-1 prompt/panel assembly");
            Batch2AssertContains(session, "WonderPlacementEnricher.ApplyCachedResults", "mid-turn refreshed views must re-apply the per-turn placement cache");
            string enricher = V065Code("src/HumankindArena.Orchestrator/Tools/WonderPlacementEnricher.cs");
            Batch2AssertContains(enricher, "TryPreviewWonderPlacementAsync", "enrichment must use the existing read-only wonder-placement preview endpoint");
            Batch2AssertContains(enricher, "ValidPlacementSitesKnown", "enrichment must write the existing fail-closed placement DTO fields");
            Batch2AssertContains(V065Source("src/HumankindArena.Orchestrator/Tools/WonderPlacementEnricher.cs"), "never overwrites bridge-provided data", "enrichment must never overwrite trusted extractor data");
        });

        Run("224. Battle preview preflight checks only authority and observation, never simulated legality",()=>
        {
            foreach (int viewer in Enumerable.Range(0,4))
            {
                var view=FieldView(viewer);
                var own=view.Military.OwnArmies.Single(x=>x.ArmyGuid==33);
                var other=view.Military.VisibleForeignArmies.Single();
                var q=new BattlePreviewRequestDto{ArmyGuid=own.ArmyGuid,TargetArmyGuid=other.ArmyGuid};
                bool Reject()=>InspectionAndMetaToolHandler.TryPreflightBattlePreview(view,own,q).IsBlocked;
                foreach (var locked in new bool?[]{true,false,null})
                foreach (var domain in new[]{"Naval","Land","Unknown"})
                {
                    own.IsLocked=locked;other.IsLocked=locked;other.Domain=domain;
                    Assert(!Reject(),"The native validator decides current eligibility.");
                }
                q.TargetArmyGuid=own.ArmyGuid;Assert(Reject(),"Own army selected as opponent.");
                q.TargetArmyGuid=991;Assert(Reject(),"Unobserved foreign ID.");
                q.TargetArmyGuid=0;q.TargetTileIndex=3;Assert(Reject(),"Fogged cell.");
                q.TargetTileIndex=7;Assert(Reject(),"Unexplored cell.");
                q.TargetTileIndex=2;Assert(!Reject(),"Visible target.");
                own.OwnerEmpireIndex=(viewer+1)%4;Assert(Reject(),"Another seat's actor.");
            }
        });

        Run("225. Battle preview preserves the native bool and never launches a second request",()=>
        {
            string handler=V065Code("src/HumankindArena.Orchestrator/Tools/InspectionAndMetaToolHandler.cs");
            string request=V065Code("src/HumankindLLMBridge/Orders/BattlePreviewOrders.cs");
            int check=handler.IndexOf("TryPreflightBattlePreview(view, ownArmy, previewRequest)",StringComparison.Ordinal);
            int dispatch=handler.IndexOf("TryPreviewBattleAsync(",StringComparison.Ordinal);
            Assert(check>=0 && dispatch>check && handler.LastIndexOf("TryPreviewBattleAsync(",StringComparison.Ordinal)==dispatch &&
                !handler.Contains("TryRetryOuterDistrictPreviewAsync") && !request.Contains("BuildInvalidTargetHint") &&
                request.Contains("EngineValid=native.IsValid") && request.Contains("PlayerRequest.Read("),
                "No replacement, inferred rejection or duplicate dispatch.");
            var answer=new BattlePreviewDto{Message="RequestBattlePreview returned IsValid=false.",UnavailableReason="InvalidTarget"};
            var reason=InspectionAndMetaToolHandler.FormatBattlePreviewFailure(answer);
            Assert(reason.Text.Contains("IsValid=false") && !reason.Text.Contains("NotAtWar") &&
                !reason.Text.Contains("WaterLandMismatch"),"A reason absent from the engine was fabricated.");
        });

        Run("226. V065 P0 Order FailureFlags Consumption: engine flags echo is deduped/case-normalized, maps to concrete next steps per code, and integrates with the live queue echo", () =>
        {
            // (a) Fail-closed echo: nothing readable => no diagnostic noise.
            Assert(SimulationOrderToolHandler.FormatBridgeEngineFlagsEcho(null, "transfer_units", null).Length == 0,
                "null bridge result must produce no engine-flags echo.");
            Assert(SimulationOrderToolHandler.FormatBridgeEngineFlagsEcho(new GameActionResultDto(), "transfer_units", null).Length == 0,
                "an empty EngineFailureFlags/FailureCode result must produce no echo (fail-closed, no 'unknown' noise).");
            Assert(SimulationOrderToolHandler.FormatBridgeEngineFlagsEcho(
                    new GameActionResultDto { EngineFailureFlags = new List<string> { "None" } }, "transfer_units", null).Length == 0,
                "the engine 'None' pseudo-flag must be filtered out.");

            // (b) Dedupe + case-insensitive normalization + FailureCode echo.
            string dedup = SimulationOrderToolHandler.FormatBridgeEngineFlagsEcho(
                new GameActionResultDto
                {
                    FailureCode = "TargetArmyStackExceeded",
                    EngineFailureFlags = new List<string> { "TargetArmyStackExceeded", "targetarmystackexceeded", "TooManyUnitsSelected", " " }
                },
                "transfer_units", null);
            Batch2AssertContains(dedup, "FailureCode=TargetArmyStackExceeded", "the aggregate FailureCode must be echoed");
            Batch2AssertContains(dedup, "EngineFailureFlags=TargetArmyStackExceeded, TooManyUnitsSelected",
                "flags must be deduplicated case-insensitively and blank entries dropped");
            Batch2AssertContains(dedup, "NextStep=", "a mapped code must append one concrete next step");
            Batch2AssertContains(dedup.ToLowerInvariant(), "armymaximumsize", "TargetArmyStackExceeded guidance must mention the stack cap");

            // (c) Guidance table: each documented P0/P1 failure family has a concrete next step.
            (string Flags, string ExpectedFragment)[] guidanceCases =
            {
                ("BlockedByActiveBattle", "active battle/siege"),
                ("ConstructionInsideBattle", "active battle/siege"),
                ("QueueIndexInvalid", "current index"),
                ("InsufficientMoney", "not enough money"),
                ("NotEnoughPopulation", "population"),
                ("WaterLandTransferBlocked", "different domains"),
                ("NoWonderPlacement", "engine-valid"),
                ("WonderNotClaimed", "claim_wonder first"),
                ("WonderClaimedByOther", "another empire claimed"),
                ("ClaimedWonderNotPlaced", "start_shared"),
                ("WonderAlreadyBuilt", "already finished"),
                ("NoMovementPoints", "movement points"),
                ("NotOwned", "own army"),
                ("ScienceLock", "sciencemode"),
                ("ActionNotReady", "cooldown"),
                ("SettlementNotLive", "no longer exists")
            };
            foreach (var (flags, expected) in guidanceCases)
            {
                string echo = SimulationOrderToolHandler.FormatBridgeEngineFlagsEcho(
                    new GameActionResultDto { EngineFailureFlags = new List<string> { flags } }, "transfer_units", null);
                Assert(echo.Length > 0, $"failure flag `{flags}` must produce an engine-diagnostics echo.");
                Batch2AssertContains(echo.ToLowerInvariant(), expected,
                    $"failure flag `{flags}` must map to a concrete next step containing `{expected}`");
            }

            // (d) Integration: AppendEngineDiagnostics adds the bridge echo + the live queue echo exactly once.
            var view = Batch2BaseView(0);
            var cmd = new GameActionCommandDto
            {
                ActionType = "enqueue_construction",
                Parameters = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                {
                    ["settlementGuid"] = "791",
                    ["constructibleName"] = "District_MakersQuarter",
                    ["constructionIndex"] = "0"
                }
            };
            var bridgeResult = new GameActionResultDto
            {
                Succeeded = false,
                FailureCode = "BlockedByActiveBattle",
                EngineFailureFlags = new List<string> { "BlockedByActiveBattle", "blockedbyactivebattle" }
            };
            string integrated = SimulationOrderToolHandler.AppendEngineDiagnostics(cmd, "ERROR [OrderRejected]", view, ctx: null, bridgeResult: bridgeResult);
            Batch2AssertContains(integrated, "ERROR [OrderRejected]", "the original failure message must be preserved");
            Batch2AssertContains(integrated, "[EngineDiagnostics: FailureCode=BlockedByActiveBattle", "the engine flags echo must be appended");
            Batch2AssertContains(integrated, "EngineFailureFlags=BlockedByActiveBattle", "the engine flags must be deduped in the integration path");
            Batch2AssertContains(integrated, "[LiveQueueState:", "the live city-queue echo must be appended on a failed queue-family order");
            Batch2AssertContains(integrated, "City=Babylon", "the live queue echo must name the fresh City state");
            Assert(integrated.IndexOf("EngineFailureFlags=BlockedByActiveBattle", StringComparison.Ordinal) ==
                   integrated.LastIndexOf("EngineFailureFlags=BlockedByActiveBattle", StringComparison.Ordinal),
                "the engine-flags echo must never be appended twice for one failure.");

            // A successful/clean result must not be decorated with fake diagnostics.
            string clean = SimulationOrderToolHandler.AppendEngineDiagnostics(cmd, "OK", view, ctx: null, bridgeResult: new GameActionResultDto { Succeeded = true });
            Batch2AssertNotContains(clean, "[EngineDiagnostics:", "a clean result must not gain fabricated engine diagnostics");
            Batch2AssertContains(clean, "OK", "the original success message must be preserved");

            // (e) Wire contract: the new fields are part of the JSON payload consumed by the Orchestrator.
            string json = V065Json(new GameActionResultDto { FailureCode = "InsufficientFunds", EngineFailureFlags = new List<string> { "InsufficientFunds" } });
            Batch2AssertContains(json, "\"EngineFailureFlags\":[\"InsufficientFunds\"]", "EngineFailureFlags must serialize as a JSON array on the wire");
            Batch2AssertContains(json, "\"FailureCode\":\"InsufficientFunds\"", "FailureCode must serialize on the wire");
        });

        Run("227. V065 P0 battle_command Hard-Lock Solvability: third-party / provably-destroyed participant battles never produce an unsatisfiable hard lock, while real participant locks are kept", () =>
        {
            var view = V065BattleView(0);
            var ownArmy = view.Military.OwnArmies[0];

            BattleCompleteState MakeBattle(string state, int attacker, int defender, ulong attackerMain, ulong defenderMain, bool finished = false) => new()
            {
                BattleGuid = 770042UL,
                ViewerBattleSlot = 0,
                BattleState = state,
                AttackerEmpireIndex = attacker,
                AttackerConfirmationReady = state == "Confirmation" ? false : null,
                DefenderEmpireIndex = defender,
                AttackerMainArmyGuid = attackerMain,
                DefenderMainArmyGuid = defenderMain,
                IsFinished = finished,
                BattleTileIndex = 15 * 76 + 21,
                BattleColumn = 21,
                BattleRow = 15,
                BattleUnits = new List<BattleUnitDto>()
            };

            // (a) Third-party visible battles never hard-lock.
            var thirdParty = MakeBattle("Confirmation", 1, 2, 9001UL, 9002UL);
            Assert(!MandatoryDecisionService.BattleRequiresViewerCommandNow(view, thirdParty),
                "a visible third-party battle must never require a viewer battle_command.");
            view.Military.ActiveBattles = new List<BattleCompleteState> { thirdParty };
            Assert(MandatoryDecisionService.EvaluateAll(view).All(i => i.Category != "ActiveBattle"),
                "EvaluateAll must not produce an ActiveBattle hard lock for a third-party battle.");
            Assert(!MandatoryDecisionService.HasUnresolvedHardEngineLocks(view),
                "end_turn must stay reachable while only a third-party battle is active.");

            // (b) A real participant battle with living units keeps the hard lock (positive control).
            var live = MakeBattle("Confirmation", 0, 1, ownArmy.ArmyGuid, 9002UL);
            view.Military.ActiveBattles = new List<BattleCompleteState> { live };
            Assert(MandatoryDecisionService.BattleRequiresViewerCommandNow(view, live),
                "a participant battle in Confirmation with a living own main army must keep the hard lock.");
            var liveItems = MandatoryDecisionService.EvaluateAll(view).Where(i => i.Category == "ActiveBattle").ToList();
            Assert(liveItems.Count == 1 && liveItems[0].IsHardEngineLock,
                "EvaluateAll must produce exactly one hard ActiveBattle item for a real participant battle.");
            Batch2AssertContains(liveItems[0].ShortPromptLine, "battle_command(battleId=\"770042\"",
                "the hard-lock prompt line must route to battle_command with the battle GUID.");
            Assert(MandatoryDecisionService.GetBattleHardLockBattles(view).Count == 1,
                "GetBattleHardLockBattles must report the real participant battle.");
            Assert(MandatoryDecisionService.HasUnresolvedHardEngineLocks(view),
                "a real participant battle must keep end_turn blocked (never drop a genuine engine lock).");

            // (c) FB#4 deadlock: own main army destroyed (no living own units) => no unsatisfiable lock.
            var deadView = V065BattleView(0);
            deadView.Military.OwnArmies.Clear(); // the participating army is gone from the live snapshot
            var deadBattle = MakeBattle("Confirmation", 0, 1, 501UL, 9002UL);
            deadBattle.BattleUnits = new List<BattleUnitDto>
            {
                new() { EmpireIndex = 0, IsDead = true, IsVisibleToViewer = true, TileIndex = 15 * 76 + 21 },
                new() { EmpireIndex = 1, IsDead = false, IsVisibleToViewer = true, TileIndex = 15 * 76 + 22 }
            };
            deadView.Military.ActiveBattles = new List<BattleCompleteState> { deadBattle };
            Assert(!MandatoryDecisionService.ViewerHasKnownSurvivingBattleUnits(deadView, deadBattle),
                "an army whose visible own battle units are all dead must be recognized as destroyed.");
            Assert(!MandatoryDecisionService.BattleRequiresViewerCommandNow(deadView, deadBattle),
                "a participant battle whose own units are provably destroyed must not require a viewer battle_command.");
            Assert(MandatoryDecisionService.IsUnsatisfiableParticipantBattle(deadView, deadBattle),
                "the unsatisfiable participant battle must be classified explicitly (diagnostics/fairness audit).");
            Assert(MandatoryDecisionService.EvaluateAll(deadView).All(i => i.Category != "ActiveBattle"),
                "EvaluateAll must not produce an unsatisfiable ActiveBattle hard lock (FB#4 deadlock fix).");
            Assert(!MandatoryDecisionService.HasUnresolvedHardEngineLocks(deadView),
                "end_turn must be reachable when the only battle lock is unsatisfiable (engine resolves it at Turn End).");

            // (d) Missing unit evidence does not cancel a known outstanding request.
            var unknownBattle = MakeBattle("Confirmation", 0, 1, 0UL, 0UL);
            unknownBattle.ViewerBattleSlot = -1;
            Assert(MandatoryDecisionService.ViewerHasKnownSurvivingBattleUnits(view, unknownBattle),
                "without positive destruction evidence the viewer units must be treated as possibly alive.");
            Assert(MandatoryDecisionService.BattleRequiresViewerCommandNow(view, unknownBattle),
                "Explicitly pending confirmation remains required despite unknown unit status.");
            unknownBattle.AttackerConfirmationReady = null;
            Assert(!MandatoryDecisionService.BattleRequiresViewerCommandNow(view,unknownBattle),
                "An unknown confirmation state cannot create an obligation.");

            // (e) Multi-turn non-blocking states and finished battles.
            foreach (string passive in new[] { "Siege", "WaitingSandboxTurnBegin", "WaitForTurnBegin" })
            {
                var passiveBattle = MakeBattle(passive, 0, 1, 501UL, 9002UL);
                Assert(MandatoryDecisionService.IsMultiTurnNonBlockingBattleState(passive),
                    $"`{passive}` must be recognized as a multi-turn non-blocking battle state.");
                Assert(!MandatoryDecisionService.BattleRequiresViewerCommandNow(view, passiveBattle),
                    $"`{passive}` battles must not hard-lock end_turn.");
            }
            var finished = MakeBattle("Finished", 0, 1, 501UL, 9002UL, finished: true);
            Assert(!MandatoryDecisionService.BattleRequiresViewerCommandNow(view, finished),
                "Finished status alone never requires a command.");
            finished.BattleState="Result";
            finished.ViewerTurn=new() { EmpireIndex=0, BattleState="Result", OwnContenderVerified=true,
                CanAcknowledgeResultNow=true, HasAcknowledgedPhase=false };
            view.Military.ActiveBattles = new List<BattleCompleteState> { finished };
            Assert(MandatoryDecisionService.EvaluateAll(view).Any(i => i.Category == "ActiveBattle" && i.ShortPromptLine.Contains("Finished Battle")),
                "An outstanding player result must show the ack action.");
            finished.ViewerTurn.HasAcknowledgedPhase=true;
            Assert(!MandatoryDecisionService.BattleRequiresViewerCommandNow(view,finished),
                "The player cannot be asked to acknowledge a result twice.");

            // (f) Palette/hard-lock shared predicate: both sides consume the same function (single source of truth).
            string wakeUp = V065Code("src/HumankindArena.CliHost/MandatoryDecisionService.WakeUp.cs");
            Batch2AssertContains(wakeUp, "BattleRequiresViewerCommandNow", "the hard-lock predicate must be the shared single source of truth");
            string actions = V065Code("src/HumankindArena.CliHost/ActionAvailabilityEvaluator.cs");
            Batch2AssertContains(actions, "MandatoryDecisionService.GetBattleHardLockBattles",
                "the battle_command palette gate must consume the same hard-lock predicate as EvaluateAll.");
        });
    }
}
