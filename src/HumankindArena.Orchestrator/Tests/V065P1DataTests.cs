using System.Text;
using System.Text.Json;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

/// <summary>
/// v0.6.5 (Wave C) P1 regression suite (tests #228-#243). Covers the B-group data-interface fixes that are
/// verifiable offline: technology lock/cost/unlock diagnostics, war-score / war-support rendering, diplomacy
/// leverage/bribe/grievance/gift DTO surface + extractor fill contract, religion follower/scaling/tenet-tier
/// surface, economy production-stock / EmpireInfoExtra / collectible / mercenary / resource mounts, battle
/// report / reinforcement / bombard-preview DTO + extractor contract, the renderer truncation vocabulary
/// (+N more / totals / claimable-first wonders), upgrade READY/LOCKED aggregation, the l10n/sentinel renderer
/// fallback, the 80K continuation-context budget (determinism + critical-line preservation), the 14-round cap
/// notice, telemetry UTF-8-no-BOM + new observability fields, and the unchanged 80K base-prompt line.
/// All deterministic and game-engine-free; extractor-side fills that cannot be referenced from the
/// Orchestrator host are verified through comment-aware source markers of the exact fix facts.
/// </summary>
public static partial class ArchitectureUnitTests
{
    private static void RunV065P1Tests(Action<string, Action> Run)
    {
        Run("228. V065 P1 Technology Surface: research cost / era-lock / prerequisite diagnostics / reverse unlock map are rendered from the DTO and the extractor fills them from L1", () =>
        {
            var view = Batch2BaseView(0);
            view.Technology.AllTechnologies = new List<TechnologyNodeDto>
            {
                new()
                {
                    DefinitionName = "Technology_Era2_Philosophy",
                    EraIndex = 2,
                    State = "LockedByEra",
                    Cost = 380f,
                    ResearchCost = 380f,
                    IsEraLocked = true
                },
                new()
                {
                    DefinitionName = "Technology_Era2_CodeOfLaws",
                    EraIndex = 2,
                    State = "LockedByTechnology",
                    Cost = 390f,
                    ResearchCost = 390f,
                    IsPrerequisiteLocked = true,
                    Prerequisites = new List<string> { "Technology_Era2_Philosophy" },
                    UnsatisfiedPrerequisites = new List<string> { "Technology_Era2_Philosophy" }
                },
                new()
                {
                    DefinitionName = "Technology_Era2_ImperialPower",
                    EraIndex = 2,
                    State = "Available",
                    Cost = 460f,
                    ResearchCost = 460f,
                    UnlockedBy = new List<string> { "BuyoutWithInfluence" },
                    UnlockedActions = new List<string> { "ProposeTradeAgreement" },
                    UnlockedArmySlots = new List<string> { "ArmyUnitSlot_Era2" }
                }
            };
            string prompt = V065Prompt(view);
            Batch2AssertContains(prompt, "Technology Prerequisites & Unlocks", "the [L2.5] prompt must render the engine prerequisite/unlock diagnostics block");
            Batch2AssertContains(prompt, "ResearchCost=`390` Sci", "the engine ResearchCost (not the base Cost) must be rendered for a locked technology");
            Batch2AssertContains(prompt, "Req=[", "the unsatisfied prerequisite list must be rendered");
            Batch2AssertContains(prompt, "LockedByTechnology", "the engine lock state must be echoed");
            Batch2AssertContains(prompt, "UnlocksActions=[", "the reverse unlock map (UnlockedActions / UnlockedArmySlots) must be rendered for available technologies");
            Batch2AssertContains(prompt, "ProposeTradeAgreement", "the engine unlocked action name must be rendered");
            Batch2AssertContains(prompt, "ArmyUnitSlot_Era2", "the engine army-unit-slot unlock must be rendered");
            Assert(prompt.Contains("Req=[", StringComparison.Ordinal),
                "the unsatisfied prerequisite list must be named, not just counted.");

            // A fail-closed node with no cost / no lock info must not fabricate a value.
            var sparse = Batch2BaseView(0);
            sparse.Technology.AllTechnologies = new List<TechnologyNodeDto>
            {
                new() { DefinitionName = "Technology_Era3_Unknown", EraIndex = 3, State = "LockedByTechnology", Cost = null, ResearchCost = null }
            };
            string sparsePrompt = V065Prompt(sparse);
            Batch2AssertNotContains(sparsePrompt, "ResearchCost=`0` Sci", "an unknown research cost must never render as a fabricated 0 Sci");

            // Extractor fill contract (Bridge): the L1 tech node / EmpireInfo current-research facts are consumed.
            string facts = V065Code("src/HumankindLLMBridge/Extractors/EmpireInfoFacts.cs");
            Batch2AssertContains(facts, "ResearchCost", "the extractor must fill the engine research cost from L1/AI technology info");
            Batch2AssertContains(facts, "node.IsEraLocked", "the extractor must map TechnologyStates.LockedByEra to IsEraLocked");
            Batch2AssertContains(facts, "ReadPlayerScience(view,me.EmpireIndex)", "the extractor must read the viewer's native prerequisites");
            Assert(!facts.Contains("UnsatisfiedPrerequisites.Add"),"Incomplete alternative paths were labelled mandatory.");
            Batch2AssertContains(facts, "CurrentTechnologyInfo", "the extractor must fill the viewer's current research info from EmpireInfo");
            Batch2AssertContains(facts, "ResearchStock", "the extractor must fill the authoritative research stock (legacy sink mirrored)");
        });

        Run("229. V065 P1 War Score & War Support Render: hot-war My/Their WarScore + CurrentWarScore + WarSupportDeltaInstant render on prompt and diplomacy panel (never fabricated 0)", () =>
        {
            var view = Batch2BaseView(0);
            var relation = V065MakeRelation(1, atWar: true);
            relation.MyWarScore = 35f;
            relation.TheirWarScore = 20f;
            relation.MyCurrentWarScore = 120f;
            relation.TheirCurrentWarScore = 80f;
            relation.TurnsBeforeOutOfWarSupport = 4f;
            view.Diplomacy.MajorRelations = new List<MajorDiplomaticRelationDto> { relation };

            string prompt = V065Prompt(view);
            Batch2AssertContains(prompt, "WarScore=`35/20`", "the [L2.9] prompt must render the viewer/other war score from the extracted DTO");
            Batch2AssertContains(prompt, "Mine=`60` / Theirs=`45`", "the [L2.9] prompt must render the two-way war support values");
            Batch2AssertNotContains(prompt, "WarScore=`0/0`", "a hot war with extracted scores must never render a fabricated 0/0");

            string panel = V065Panel(view, "diplomacy");
            Batch2AssertContains(panel, "War Support Detail", "the diplomacy panel must render the dedicated war-support block");
            Batch2AssertContains(panel, "CurrentWarScore=`120/80`", "the diplomacy panel must render the current war score quartet");
            Batch2AssertContains(panel, "DeltaInstant=`-3.0`", "the diplomacy panel must render the instant war-support delta");
            Batch2AssertContains(panel, "DeltaOverTime=`-1.5/t`", "the diplomacy panel must render the per-turn war-support delta");
            Batch2AssertContains(panel, "TurnsBeforeOutOfWarSupport=`4`", "the diplomacy panel must render the out-of-war-support countdown");

            // Contract note: both war-score pair representations are part of the v0.6.5 diplomacy surface.
            Assert(typeof(MajorDiplomaticRelationDto).GetProperty("MyCurrentWarScore") != null &&
                   typeof(MajorDiplomaticRelationDto).GetProperty("TheirCurrentWarScore") != null &&
                   typeof(MajorDiplomaticRelationDto).GetProperty("WarSupportDeltaInstant") != null,
                "the v0.6.5 war-score quartet / instant war-support delta DTO fields must exist for the extractor to fill.");
        });

        Run("230. V065 P1 Diplomacy Leverage/Bribe/Grievance/Gift Surface: DTOs are present & fail-closed and the extractor fills them from the viewer's own embassy only", () =>
        {
            // Fill a full surface exactly as the extractor would and prove the JSON wire shape is stable.
            var relation = V065MakeRelation(2, atWar: false);
            relation.LeverageActions.Add(new LeverageActionDto
            {
                Name = "ReduceWarSupport",
                IsAvailable = true,
                LeveragePointCost = 2f,
                Value = 10f,
                AppliedStatusName = "Status_WarWeariness",
                DurationTurns = 3,
                LastUsedTurn = 8,
                CooldownRemainingTurns = 1
            });
            relation.BribeCosts.Add(new BribeCostDto { CostKind = "TreatyType", Name = "Alliance", Index = 3, Cost = 420f });
            relation.GrievanceOpportunities.Add(new GrievanceOpportunityDto
            {
                GrievanceIndex = 5,
                GrievanceType = "BorderSkirmish",
                Category = "Territorial",
                Action = "CreateDemand",
                IsAvailable = true,
                Cost = 1f,
                CooldownTurns = 0,
                MoralGain = 8f,
                OtherMoralGain = -8f,
                NumberOfUsableGrievances = 1
            });
            string json = V065Json(relation);
            Batch2AssertContains(json, "\"LeverageActions\":[", "the leverage surface must serialize as a list on the wire");
            Batch2AssertContains(json, "\"BribeCosts\":[", "the bribe-cost surface must serialize as a list on the wire");
            Batch2AssertContains(json, "\"GrievanceOpportunities\":[", "the grievance-opportunity surface must serialize as a list on the wire");
            Batch2AssertContains(json, "\"CostKind\":\"TreatyType\"", "the bribe row must carry its source-array kind");

            var gift = new GiftPropositionDto { MoneyMax = 500f, InfluenceMax = 120f };
            gift.AvailableEntities.Add(new GiftEntityOptionDto
            {
                EntityGuid = 123UL,
                EntityName = "Babylon",
                GiftType = "Settlement",
                IsIncluded = true,
                FailureFlags = "None"
            });
            string giftJson = V065Json(gift);
            Batch2AssertContains(giftJson, "\"MoneyMax\":500", "GiftPropositionDto.MoneyMax must serialize (v0.6.5 gift metadata)");
            Batch2AssertContains(giftJson, "\"InfluenceMax\":120", "GiftPropositionDto.InfluenceMax must serialize");
            Batch2AssertContains(giftJson, "\"EntityName\":\"Babylon\"", "GiftEntityOptionDto.EntityName must serialize");
            Batch2AssertContains(giftJson, "\"GiftType\":\"Settlement\"", "GiftEntityOptionDto.GiftType must serialize");

            // Extractor fill contract: viewer-embassy leverage/bribe/grievance only (fail-closed, never foreign).
            string facts = V065Code("src/HumankindLLMBridge/Extractors/DiplomacyRelationFacts.cs");
            Batch2AssertContains(facts, "FillLeverageActions", "the extractor must fill the viewer-embassy leverage actions");
            Batch2AssertContains(facts, "FillBribeCosts", "the extractor must fill the bribe costs");
            Batch2AssertContains(facts, "FillGrievanceOpportunities", "the extractor must fill the actionable grievance opportunities");
            Batch2AssertContains(facts, "LeverageActions", "the fill must write MajorDiplomaticRelationDto.LeverageActions");
            Batch2AssertContains(facts, "BribeCosts", "the fill must write MajorDiplomaticRelationDto.BribeCosts");
            Batch2AssertContains(facts, "RenounceGrievanceLeveragePoint", "the renounce-grievance leverage points must be extracted");
            var gifts=V065Code("src/HumankindLLMBridge/Extractors/GiftCandidates.cs");
            Batch2AssertContains(gifts, "new GiftPropositionDto", "the extractor must read a current bilateral gift");
            Batch2AssertContains(gifts, "GiftBinding.Posted(view.Meta,posted)", "a current gift requires a seat-bound signature");
            Assert(!gifts.Contains("GiftPropositionIndex=") && !gifts.Contains("MoneyMax=") && !gifts.Contains("InfluenceMax="),
                "Published gifts must keep the native allocator slot private and expose no editor limits.");
        });

        Run("231. V065 P1 Religion Scale & Tenet Tiers: follower/holy-site/territory aggregates + tier thresholds fill the DTO surface, and the religion panel renders the known-religion scale", () =>
        {
            var view = Batch2BaseView(0);
            view.Religion = new ReligionCompleteState
            {
                StateReligionIndex = 0,
                StateReligionName = "Religion0",
                StateReligionHolySiteCount = 3,
                EmpireDioceseCount = 2,
                FollowersCount = 42,
                InfluencedTerritoryCount = 6,
                NumberOfEmpires = 4,
                TenetTiers = new List<TenetTierInfoDto>
                {
                    new() { TierIndex = 0, TierDefinitionName = "Tier0", FollowersThreshold = 0, NumberOfTenets = 2, NumberOfRemainingTenets = 0, CanChoose = false, FailureFlags = "TierFull" },
                    new() { TierIndex = 1, TierDefinitionName = "Tier1", FollowersThreshold = 25, NumberOfTenets = 2, NumberOfRemainingTenets = 2, CanChoose = true }
                },
                KnownReligions = new List<ReligionSummaryDto>
                {
                    new()
                    {
                        ReligionIndex = 0, Name = "Religion0", FounderEmpireIndex = 0, LeaderEmpireIndex = 0,
                        FollowersCount = 42, HolySitesCount = 3, Tier = 3,
                        InfluencedTerritoryCount = 6, DioceseCount = 2, NumberOfEmpires = 4,
                        AdoptedTenetNames = new List<string> { "ReligionTenet_Tier1_Test" }
                    },
                    new()
                    {
                        ReligionIndex = 3, Name = "Religion 3", FounderEmpireIndex = 1, LeaderEmpireIndex = 1,
                        FollowersCount = 20, HolySitesCount = 1, Tier = 2,
                        InfluencedTerritoryCount = 2, DioceseCount = 1, NumberOfEmpires = 2
                    }
                },
                Tenets = new List<TenetDto>
                {
                    new() { DefinitionName = "ReligionTenet_Tier0_Test", LocalizedName = "Tier0 Test", TierIndex = 0, OwnerReligionIndex = 0, IsAvailable = false, PreviousTenetIndex = -1, FollowersThreshold = 0, RemainingTenets = 0 },
                    new() { DefinitionName = "ReligionTenet_Tier1_Test", LocalizedName = "Tier1 Test", TierIndex = 1, OwnerReligionIndex = -1, IsAvailable = true, PreviousTenetIndex = 0, PreviousTenetName = "ReligionTenet_Tier0_Test", FollowersThreshold = 25, RemainingTenets = 2 }
                }
            };
            string panel = V065Panel(view, "religion");
            Batch2AssertContains(panel, "Followers=`42`", "the religion panel must render the extracted follower count");
            Batch2AssertContains(panel, "HolySites=`3`", "the religion panel must render the extracted holy-site count");
            Batch2AssertContains(panel, "Tier=`3`", "the religion panel must render the religion tier");
            Batch2AssertContains(panel, "religionId=3", "every known religion row (including a raw `Religion 3` name) must be listed");
            Batch2AssertContains(panel, "All Religious Tenets", "the religion panel must render the tenet tier structure");

            // Wire contract: the new religion/tenet-tier facts round-trip for the extractor and consumers.
            string religionJson = V065Json(view.Religion);
            Batch2AssertContains(religionJson, "\"TenetTiers\":[", "ReligionCompleteState.TenetTiers must serialize as a list");
            Batch2AssertContains(religionJson, "\"FollowersThreshold\":25", "the tenet tier follower threshold must serialize");
            Batch2AssertContains(religionJson, "\"NumberOfRemainingTenets\":2", "the remaining tenet picks must serialize");
            Batch2AssertContains(religionJson, "\"PreviousTenetIndex\":0", "legacy tenet fields must round-trip");
            Batch2AssertContains(religionJson, "\"InfluencedTerritoryCount\":6", "the religion-wide influenced territory count must serialize");
            Batch2AssertContains(religionJson, "\"NumberOfEmpires\":4", "the religion-wide empire count must serialize");

            // Extractor fill contract (viewer-visible/public religion aggregates only).
            string facts = V065Code("src/HumankindLLMBridge/Extractors/ReligionTenetFacts.cs");
            Batch2AssertContains(facts, "FillTenetTiers", "the extractor must fill ReligionCompleteState.TenetTiers");
            Batch2AssertContains(facts, "FollowersThreshold", "the tenet tier follower threshold must be extracted");
            Batch2AssertContains(facts, "NumberOfRemainingTenets", "the remaining tenet picks must be extracted");
            Batch2AssertNotContains(facts, "PreviousTenetIndex", "do not read the obsolete tenet save field");
            view.Meta.BridgeVersion="0.6.17";
            Batch2AssertNotContains(V065Panel(view, "religion"), "PrevTenet=", "old data cannot establish a current prerequisite");
            Batch2AssertContains(facts, "ReligionEmpireInfoPerEmpirePerReligion", "the per-empire religion scale source must be the L1 religion snapshot");
            Batch2AssertContains(facts, "InfluencedTerritoriesCount", "the influenced-territory count must be extracted");
            Batch2AssertContains(facts, "NumberOfEmpires", "the religion-wide empire count must be extracted");
            Batch2AssertContains(V065Code("src/HumankindLLMBridge/Extractors/SocietyWondersEventsExtractor.cs"),
                "ReligionTenetFacts.FillTenetTiers", "the religion extraction path must call the new tenet-tier fill");
        });

        Run("232. V065 P1 Economy & Empire UI Data: production stock/invested, EmpireInfoExtra, collectible, territory, mercenary and resource availability mounts are present, rendered where consumed, and filled from the viewer-own snapshots", () =>
        {
            // (a) Production stock is rendered in [L2.4] (the v0.6.4 bug read the wrong engine field => 0).
            var view = Batch2BaseView(0);
            view.Settlements[0].CurrentProductionStock = 2284.4f;
            view.Settlements[0].CurrentProductionInvested = 2284.401m;
            string prompt = V065Prompt(view);
            Batch2AssertContains(prompt, "Reserve=`2284.4`, QueueHeadInvested=`2284.401`", "the city block must render the real production stock (never the old constant 0)");
            Assert(view.Settlements[0].CurrentProductionInvested == 2284.401m,
                "the extracted production-invested value must be preserved on the DTO for prompts/panels.");

            // (b) The viewer-own EmpireInfo UI facts are present on Meta and round-trip on the wire.
            var metaView = Batch2BaseView(0);
            metaView.Meta.EmpireInfo = new EmpireInfoExtraDto
            {
                CurrentAgentCount = 2f,
                OverallAgentCount = 5f,
                ResearchStock = 420f,
                StrategicResourceAccessCount = 3f,
                LuxuryResourceAccessCount = 4f,
                CapitalSettlementIndex = 0,
                ChangeCapitalRemainingCooldown = 2,
                EmpireStability = 78f,
                RevolutionTimer = -1f,
                CurrentTechnologyInfo = new CurrentTechnologyInfoDto
                {
                    TechnologyDefinitionName = "Technology_Era2_CodeOfLaws",
                    TechnologyState = "InProgress",
                    ResearchCost = 390f,
                    ResearchInvestedInPercent = 0.5f,
                    NumberOfRemainingResearchTurn = 3,
                    TechnologyEraIndex = 2
                }
            };
            metaView.Meta.EmpireInfo.AvailableSiegeUnits.Add(new EmpireAvailableSiegeUnitDto
            {
                UnitDefinitionName = "Unit_Era2_SiegeRam",
                LocalizedName = "Siege Ram",
                Cost = 260f
            });
            metaView.Meta.EmpireInfo.ArmyUnitSlotUnlockInfos.Add(new EmpireArmyUnitSlotUnlockDto
            {
                EraIndex = 3,
                UnlockedByDatatableElementType = "Technology",
                UnlockedByDatatableElementName = "Technology_Era3_StandingArmy"
            });
            string metaJson = V065Json(metaView.Meta.EmpireInfo);
            Batch2AssertContains(metaJson, "\"CurrentAgentCount\":2", "EmpireInfoExtraDto.CurrentAgentCount must serialize");
            Batch2AssertContains(metaJson, "\"AvailableSiegeUnits\":[", "EmpireInfoExtraDto.AvailableSiegeUnits must serialize as a list");
            Batch2AssertContains(metaJson, "\"CurrentTechnologyInfo\":{", "EmpireInfoExtraDto.CurrentTechnologyInfo must serialize");
            Batch2AssertContains(metaJson, "\"ResearchStock\":420", "EmpireInfoExtraDto.ResearchStock must serialize");

            // (c) Mercenary / collectible / territory / resource mounts round-trip.
            var economy = new EconomyAndResourcesState();
            economy.MercenaryInfos.Add(new MercenaryInfoDto
            {
                MercenaryIndex = 1,
                ArmyGuid = 9001UL,
                RenterEmpireIndex = 0,
                LenderEmpireIndex = 2,
                NumberOfTurnRemaining = 7,
                BattleThirdPartyReinforcement = true
            });
            string mercJson = V065Json(economy.MercenaryInfos);
            Batch2AssertContains(mercJson, "\"NumberOfTurnRemaining\":7", "MercenaryInfoDto contract duration must serialize (the army row also mirrors MercenaryDurationInTurns)");
            var army = new ArmyCompleteState { MercenaryDurationInTurns = 7 };
            Assert(army.MercenaryDurationInTurns == 7, "ArmyCompleteState.MercenaryDurationInTurns must carry the contract length.");
            var curiosity = new CuriosityDto { DefinitionName = "Curiosity_Science", CollectibleType = "Curiosity_Science", IsVisible = true, IsCollected = false, Column = 12, Row = 9 };
            string curJson = V065Json(curiosity);
            Batch2AssertContains(curJson, "\"DefinitionName\":\"Curiosity_Science\"", "the canonical collectible definition name must serialize");
            Batch2AssertContains(curJson, "\"IsVisible\":true", "the per-viewer collectible visibility bit must serialize");
            var territory = new TerritoryCompleteState
            {
                TerritoryIndex = 5, Claimed = true, Patrolled = true, PatrolledByEmpireBits = 3,
                AdminCenterTileIndex = 900, DemilitarizedByEmpireIndex = -1, RoundHouseIndex = 2
            };
            string terrJson = V065Json(territory);
            Batch2AssertContains(terrJson, "\"Claimed\":true", "the territory public status must serialize");
            Batch2AssertContains(terrJson, "\"RoundHouseIndex\":2", "the round-house index must serialize");
            var resource = new EmpireResourceStateDto
            {
                Name = "Luxury11", IsStrategic = false, IsWondrous = true, HaveGodAccess = true,
                ResourceFailureFlags = "NotEnoughAccess", UnlockInfo = "Technology|Technology_Era3_Test|", NeedToBeUnlocked = true
            };
            string resJson = V065Json(resource);
            Batch2AssertContains(resJson, "\"IsWondrous\":true", "the resource availability surface must serialize");
            Batch2AssertContains(resJson, "\"UnlockInfo\":\"Technology", "the resource unlock info must serialize");

            // (d) Extractor fill contract for the viewer-own snapshots (never foreign data).
            string empireFacts = V065Code("src/HumankindLLMBridge/Extractors/EmpireInfoFacts.cs");
            Batch2AssertContains(empireFacts, "PopulateEmpireInfoExtraFacts", "the extractor must fill the EmpireInfoExtraDto mount");
            Batch2AssertContains(empireFacts, "AvailableSiegeUnits", "the available siege unit UI data must be extracted");
            Batch2AssertContains(empireFacts, "ArmyUnitSlotUnlockInfos", "the army-unit-slot unlock info must be extracted");
            Batch2AssertContains(V065Code("src/HumankindLLMBridge/Extractors/EmpireInfoFacts.cs"), "NativeValue.Price(uiTech.ResearchCost)", "engine FixedPoint cost/stock sentinels must be normalized before output");
            Batch2AssertContains(V065Code("src/HumankindLLMBridge/Extractors/MapAndSettlementLiveDataHelpers.cs"),
                "MercenaryInfo", "the mercenary contract rows must be extracted from the allowed GameSnapshot pool");
            string mapExtractor = V065Code("src/HumankindLLMBridge/Extractors/MapAndSettlementExtractor.cs");
            Batch2AssertContains(mapExtractor, "ExtractVisibleCollectiblesFromUiSnapshot", "the visible-collectible surface must be filled from the viewer-filtered UI pool");
            Batch2AssertContains(V065Source("src/HumankindLLMBridge/Extractors/MapAndSettlementExtractor.cs"), "CollectibleInfo",
                "the collectible source pool must be the allowed global collectible snapshot");
            Batch2AssertContains(V065Code("src/HumankindLLMBridge/Extractors/MapAndSettlementExtractor.cs"),
                "CurrentProductionInvested", "the settlement extractor must fill the new production-invested DTO field");
            Batch2AssertContains(V065Source("src/HumankindLLMBridge/Extractors/MapAndSettlementExtractor.cs"),
                "CurrentResourceStock", "the settlement extractor must document/avoid the wrong legacy CurrentResourceStock source");
            Batch2AssertContains(mapExtractor, "reserve >= 0 && reserve < (float)FixedPoint.MaxValue",
                "the synchronized production stock must filter unavailable Single values at the source");
            Batch2AssertContains(V065Code("src/HumankindLLMBridge/NativeValue.cs"), "x.Raw!=int.MaxValue && x.Raw!=int.MinValue",
                "FixedPoint inputs must filter both engine endpoints before float conversion");
        });

        Run("233. V065 P1 Battle Reports / Unit Tags / Reinforcements / Bombard: DTO mounts exist fail-closed and the extractor fills own tags + participant reports while bombard preview stays an explicit unknown", () =>
        {
            // (a) Own-army ability tags are extracted for own armies only.
            var army = V065MakeArmy(501UL, 0, 21, 15);
            army.AvailableUnitTags.AddRange(new[] { "UnitAbility_Charge", "UnitAbility_RangedAttack" });
            string armyJson = V065Json(army);
            Batch2AssertContains(armyJson, "\"AvailableUnitTags\":[", "AvailableUnitTags must serialize as a list");
            Batch2AssertContains(armyJson, "UnitAbility_Charge", "the own-army ability tags must be representable");

            // (b) Battle report mount round-trips with per-unit viewer-only combat detail.
            var battle = new BattleCompleteState { BattleGuid = 770042UL, ViewerBattleSlot = 0 };
            battle.Report = new BattleReportDto
            {
                Available = true,
                RoundCount = 3,
                AttackerEmpireIndex = 0,
                DefenderEmpireIndex = 1,
                SiegeInfoIndex = -1,
                Attacker = new BattleReportGroupDto { Role = "Attacker", LeaderEmpireIndex = 0, ArmyGuid = 501UL },
                Defender = new BattleReportGroupDto { Role = "Defender", LeaderEmpireIndex = 1, ArmyGuid = 7001UL }
            };
            battle.Report.Units.Add(new BattleReportUnitDto
            {
                BattleUnitGuid = 1UL, UnitGuid = 601UL, ArmyGuid = 501UL, EmpireIndex = 0,
                DefinitionName = "Unit_Era2_Warrior", HealthRatio = 0.6f, AttackDamage = 22f,
                UnitsKilled = 0.5f, IsDead = false, IsVisibleToViewer = true
            });
            battle.Reinforcements.Add(new BattleReinforcementDto { ArmyGuid = 9001UL, EmpireIndex = 0, DistanceToBattle = 2, CanJoin = true, IsVisibleToViewer = true });
            string battleJson = V065Json(battle);
            Batch2AssertContains(battleJson, "\"Report\":{", "BattleCompleteState.Report must serialize");
            Batch2AssertContains(battleJson, "\"Reinforcements\":[", "BattleCompleteState.Reinforcements must serialize");
            Batch2AssertContains(battleJson, "\"UnitsKilled\":0.5", "engine kill attribution must round-trip unchanged (never re-computed)");
            Batch2AssertContains(battleJson, "\"IsVisibleToViewer\":true", "the viewer-visibility boundary must be part of the per-unit row");

            // (c) Extractor contract: viewer-participant reports only, own-army tags only, bombard preview explicitly unknown.
            string facts = V065Code("src/HumankindLLMBridge/Extractors/BattleReportFacts.cs");
            Batch2AssertContains(facts, "BattleReport", "the extractor must fill the engine battle report");
            Batch2AssertContains(facts, "BuildBattleReportDto", "the battle-report builder must exist");
            Batch2AssertContains(facts, "FillBattleReinforcements", "reinforcements must be filled from the battle-brain/group data");
            Batch2AssertContains(facts, "PopulateOwnArmyAvailableUnitTags", "the own-army unit-tag extraction must be implemented for own armies");
            Batch2AssertContains(facts, "UnitTagAsAbilityAvailability", "the authoritative engine unit-tag array must be the source");
            string preview=V065Code("src/HumankindLLMBridge/Orders/StrikePreview.cs");
            Batch2AssertContains(preview,"new RequestBombardPreview","Target previews require a native request.");
            Batch2AssertContains(preview,"StrikePreviewRules.Safe(fresh,input,reply)","Every preview must match the current player and visible target.");
            Batch2AssertNotContains(facts, "new BombardPreviewDto", "the extractor must not fabricate a bombard preview object from nothing");
            string military = V065Code("src/HumankindLLMBridge/Extractors/MilitaryAndCombatExtractor.cs");
            Batch2AssertContains(military, "PopulateOwnArmyAvailableUnitTags", "the military extractor must populate own-army tags");
            Batch2AssertContains(military, "EnrichViewerBattleFacts", "the military extractor must attach the battle-report/reinforcement facts");
        });

        Run("234. V065 P1 Render Truncation & Totals: foreign/own rosters and unit caps print an explicit +N more with the true total (never a silent tail-trim)", () =>
        {
            var view = Batch2BaseView(0);
            view.Military.OwnArmies.Clear();
            view.Military.OwnArmies.Add(V065MakeArmy(501UL, 0, 21, 15, name: "OwnArmy501"));
            view.Military.OwnArmyCount = 1;
            view.Military.OwnArmiesTotalCount = 30; // true order of battle larger than the DTO list
            view.Military.VisibleForeignArmies.Clear();
            int armyCount = 15;
            for (int i = 0; i < armyCount; i++)
            {
                var foreign = V065MakeArmy(7000UL + (ulong)i, 1 + i % 3, 25 + i % 8, 10 + i % 6, unitCount: 2, name: $"Foreign{i}");
                foreign.UnitsTotalCount = 9; // the extracted unit list is capped at 2 of 9
                foreign.CombatStrength = 40f + i;
                foreign.HealthRatio = 0.75f;
                foreign.IsAtWarWithViewer = true;
                foreign.Domain = "Land";
                view.Military.VisibleForeignArmies.Add(foreign);
            }
            view.Military.VisibleForeignArmyCount = armyCount;
            view.Military.VisibleForeignArmiesTotalCount = 50;
            view.Military.ForeignArmyUnitsTotalCount = 50 * 9;

            string prompt = V065Prompt(view);
            Batch2AssertContains(prompt, "OwnArmies=`1/30`", "the military header must show SHOWN/total (v0.6.7 C-M10) — never total/shown");
            Batch2AssertContains(prompt, "total=50", "the foreign roster must print the true visible-foreign total (list may be capped)");
            Batch2AssertContains(prompt, "more visible foreign army(ies)", "omitted foreign armies must be counted explicitly (never a silent tail-trim)");
            Batch2AssertContains(prompt, "foreign units total=", "the foreign unit total must be printed even when per-row unit lists are capped");
            Batch2AssertContains(prompt, "+7 more", "a capped per-army unit list must print the omitted unit count");
            Batch2AssertContains(prompt, "(n=9)", "the per-army true unit total must be printed next to the capped list");

            // (b) The military panel keeps the same foreign-army section (shared prompt/panel vocabulary).
            string panel = V065Panel(view, "military");
            Batch2AssertContains(panel, "Visible Foreign / Minor Armies", "the military panel must keep the foreign-army section");
        });

        Run("235. V065 P1 Wonders Claimable-First & Placement Gate: claimable rows never fall out of the capped [L2.8] list, true claimable total is printed, and the palette gate distinguishes NotEvaluated / BLOCKED / outside-list / no-claimable", () =>
        {
            var view = Batch2BaseView(0);
            var wonders = new List<ArtificialWonderDto>();
            // 8 own completed wonders first (the live E0 BigBen regression shape) ...
            for (int i = 0; i < 8; i++)
            {
                var completed = V065MakeWonder($"Extension_ArtificialWonder_Era3_Done{i:D2}", claimableNow: false);
                completed.LocalizedName = $"Done Wonder {i}";
                completed.Status = "Built";
                completed.ClaimedByEmpireIndex = 0;
                wonders.Add(completed);
            }
            // ... then the only claimable rows (one placement-READY, one hard 0-site BLOCKED).
            var ready = V065MakeWonder("Extension_ArtificialWonder_Era3_BigBen", claimableNow: true, sitesKnown: true, siteCount: 2, cityCount: 1);
            ready.LocalizedName = "Big Ben";
            wonders.Add(ready);
            var blocked = V065MakeWonder("Extension_ArtificialWonder_Era3_Claimable0", claimableNow: true, sitesKnown: true, siteCount: 0, cityCount: 0);
            blocked.LocalizedName = "Site-less Wonder";
            wonders.Add(blocked);
            view.WondersAndProjects.ArtificialWonders = wonders;
            view.WondersAndProjects.ClaimableWondersTotalCount = 2;
            view.WondersAndProjects.WonderClaimInfluenceThreshold = 1000f;
            view.Economy.InfluenceStock = 5000f;

            string prompt = V065Prompt(view);
            Batch2AssertContains(prompt, "ClaimableNow=2", "the [L2.8] header must print the TRUE claimable total");
            Batch2AssertContains(prompt, "**CLAIMABLE NOW (`claim_wonder`; placement READY 2 site(s))**", "a claimable wonder with known valid sites must render as CLAIMABLE NOW");
            Batch2AssertContains(prompt, "PLACEMENT BLOCKED — 0 engine-valid placement sites", "a claimable wonder with a proven 0 site count must render as hard BLOCKED, not CLAIMABLE");
            Batch2AssertContains(prompt, "Big Ben", "the claimable wonder must survive the row cap (claimable-first ordering)");
            Batch2AssertContains(prompt, "ClaimableNow total=`2`", "the omitted-row line must keep the true claimable total");
            int bigBenAt = prompt.IndexOf("Big Ben", StringComparison.Ordinal);
            int firstDoneAt = prompt.IndexOf("Done Wonder 0", StringComparison.Ordinal);
            Assert(bigBenAt >= 0 && firstDoneAt >= 0 && bigBenAt < firstDoneAt,
                "claimable wonder rows must be ordered BEFORE own completed wonders inside the capped list.");

            string panel = V065Panel(view, "wonders");
            Batch2AssertContains(panel, "ClaimableNow=2", "the wonders panel must print the same true claimable total");

            // (b) Palette pre-check truth table (claim_wonder tool visibility).
            var knownZero = Batch2BaseView(0);
            knownZero.WondersAndProjects.ArtificialWonders = new List<ArtificialWonderDto>
            {
                V065MakeWonder("Extension_ArtificialWonder_Era3_Zero", claimableNow: true, sitesKnown: true, siteCount: 0, cityCount: 0)
            };
            knownZero.WondersAndProjects.WonderClaimInfluenceThreshold = 10f;
            knownZero.Economy.InfluenceStock = 500f;
            var zeroGate = ActionAvailabilityEvaluator.EvaluateToolAvailability("claim_wonder", knownZero);
            Assert(!zeroGate.IsAvailable && zeroGate.Reason.StartsWith("NoClaimableWonderWithValidPlacementSite", StringComparison.Ordinal),
                $"a claimable wonder with known 0 sites must hide claim_wonder with the engine evidence (got {zeroGate.Reason}).");

            var notEvaluated = Batch2BaseView(0);
            var notEvaluatedGate = ActionAvailabilityEvaluator.EvaluateToolAvailability("claim_wonder", notEvaluated);
            Assert(!notEvaluatedGate.IsAvailable && notEvaluatedGate.Reason == "NoClaimableWonderNow",
                "without any claimable wonder the palette must report NoClaimableWonderNow.");

            var outsideList = Batch2BaseView(0);
            outsideList.WondersAndProjects.ArtificialWonders.Clear();
            outsideList.WondersAndProjects.ClaimableWondersTotalCount = 3;
            var outsideGate = ActionAvailabilityEvaluator.EvaluateToolAvailability("claim_wonder", outsideList);
            Assert(outsideGate.IsAvailable && outsideGate.Reason.StartsWith("ClaimableWonderOutsideRenderedList", StringComparison.Ordinal),
                $"a capped-away claimable wonder must keep the tool mounted with an explicit outside-list reason (got {outsideGate.Reason}).");

            var readyGate = ActionAvailabilityEvaluator.EvaluateToolAvailability("claim_wonder", view);
            Assert(readyGate.IsAvailable && readyGate.Reason == "Ready",
                $"a claimable wonder with valid sites and enough Influence must mount claim_wonder as Ready (got {readyGate.Reason}).");

            var poor = Batch2BaseView(0);
            var poorWonder = V065MakeWonder("Extension_ArtificialWonder_Era3_Poor", claimableNow: true, sitesKnown: true, siteCount: 1, cityCount: 1);
            poor.WondersAndProjects.ArtificialWonders = new List<ArtificialWonderDto> { poorWonder };
            poor.WondersAndProjects.WonderClaimInfluenceThreshold = 5000f;
            poor.Economy.InfluenceStock = 10f;
            var poorGate = ActionAvailabilityEvaluator.EvaluateToolAvailability("claim_wonder", poor);
            Assert(!poorGate.IsAvailable && poorGate.Reason.StartsWith("InsufficientInfluence", StringComparison.Ordinal),
                $"insufficient Influence must hide claim_wonder with the numeric reason (got {poorGate.Reason}).");

            // (c) Renderer contract markers: the prompt/panel must consume the true total + placement evidence.
            string wondersPromptCode = V065Code("src/HumankindArena.CliHost/Prompts/Sections/SocietyAndWondersPromptSection.cs");
            Batch2AssertContains(wondersPromptCode, "ClaimableWondersTotalCount", "the prompt must consume the true claimable total");
            Batch2AssertContains(wondersPromptCode, "CLAIMABLE NOW", "the prompt must keep the CLAIMABLE NOW vocabulary");
            Batch2AssertContains(wondersPromptCode, "NotEvaluated", "the prompt must state NotEvaluated when the placement pre-check has not run");
            Batch2AssertContains(V065Code("src/HumankindArena.CliHost/ActionAvailabilityEvaluator.cs"),
                "NoClaimableWonderWithValidPlacementSite", "the palette gate must consume the placement-site pre-check evidence");
            Batch2AssertContains(V065Code("src/HumankindArena.CliHost/ActionAvailabilityEvaluator.cs"),
                "ClaimableWonderOutsideRenderedList", "the palette gate must survive an extractor-capped wonder list");
        });

        Run("236. V065 P1 Upgrade Aggregation: prompt and panel render the SAME READY/LOCKED upgrade facts (engine flags first, per-unit blockers joined) and never fabricate NoUpgradeAvailable", () =>
        {
            var view = Batch2BaseView(0);
            view.Military.OwnArmies.Clear();

            var readyArmy = V065MakeArmy(501UL, 0, 21, 15, unitCount: 3);
            readyArmy.CanUpgradeAnyNow = true;
            readyArmy.UpgradeCandidateUnitCount = 3;
            readyArmy.UpgradeReadyUnitCount = 2;
            readyArmy.UpgradeTotalCost = 120f;
            readyArmy.HasUpgradeRightHere = true;
            readyArmy.UpgradeFailureFlags = "None";
            for (int i = 0; i < 3; i++)
            {
                var unit = readyArmy.Units[i];
                unit.HasUpgrade = true;
                unit.CanUpgradeNow = i < 2;
                unit.UpgradeDefinitionName = "Unit_Era2_Upgraded";
                unit.UpgradeCost = 40f;
            }
            view.Military.OwnArmies.Add(readyArmy);
            view.Military.OwnArmyCount = 1;
            string readyPrompt = V065Prompt(view);
            Batch2AssertContains(readyPrompt, "Upgrade READY (2/3 unit(s))", "the [L2.9] prompt must aggregate the engine ready/candidate counts");
            Batch2AssertContains(readyPrompt, "TotalCost=`120` Money", "the aggregated engine upgrade cost must be rendered");
            string readyPanel = V065Panel(view, "military");
            Batch2AssertContains(readyPanel, "Upgrade=READY (2/3 units", "the military panel must render the same READY aggregation");

            var lockedView = Batch2BaseView(0);
            lockedView.Military.OwnArmies.Clear();
            var lockedArmy = V065MakeArmy(502UL, 0, 22, 15);
            lockedArmy.CanUpgradeAnyNow = false;
            lockedArmy.UpgradeCandidateUnitCount = 2;
            lockedArmy.UpgradeReadyUnitCount = 0;
            lockedArmy.UpgradeTotalCost = 90f;
            lockedArmy.HasUpgradeRightHere = true;
            lockedArmy.UpgradeFailureFlags = "NotEnoughMoney";
            for (int i = 0; i < lockedArmy.Units.Count; i++)
            {
                lockedArmy.Units[i].HasUpgrade = true;
                lockedArmy.Units[i].CanUpgradeNow = false;
                lockedArmy.Units[i].UpgradeDefinitionName = "Unit_Era2_Upgraded";
            }
            lockedView.Military.OwnArmies.Add(lockedArmy);
            lockedView.Military.OwnArmyCount = 1;
            string lockedPrompt = V065Prompt(lockedView);
            Batch2AssertContains(lockedPrompt, "Upgrade LOCKED", "a blocked upgrade decision must render as LOCKED (never silently dropped)");
            Batch2AssertContains(lockedPrompt, "NotEnoughMoney", "the engine blocker flag must be rendered");
            string lockedPanel = V065Panel(lockedView, "military");
            Batch2AssertContains(lockedPanel, "Upgrade=LOCKED", "the military panel must render the same LOCKED aggregation");
            Batch2AssertContains(lockedPanel, "NotEnoughMoney", "the panel must share the same engine blocker source");

            // The pseudo-flag NoUpgradeAvailable only means "no further upgrade target" — never a blocker row.
            var pseudo = V065MakeArmy(503UL, 0, 23, 15);
            pseudo.Units[0].HasUpgrade = true;
            pseudo.Units[0].CanUpgradeNow = false;
            pseudo.Units[0].UpgradeFailureFlags = "NoUpgradeAvailable";
            pseudo.Units[0].UpgradeBlockedReason = "NoUpgradeAvailable";
            Assert(EnginePanelInspector.FormatArmyUpgradeStatusTag(pseudo).Length == 0,
                "the military upgrade tag must stay empty when the only evidence is the NoUpgradeAvailable pseudo-flag.");
            var pseudoView = Batch2BaseView(0);
            pseudoView.Military.OwnArmies.Clear();
            pseudoView.Military.OwnArmies.Add(pseudo);
            pseudoView.Military.OwnArmyCount = 1;
            string pseudoPrompt = V065Prompt(pseudoView);
            Batch2AssertNotContains(pseudoPrompt, "NoUpgradeAvailable", "the prompt must never fabricate a NoUpgradeAvailable upgrade blocker row");
            Batch2AssertNotContains(pseudoPrompt, "Upgrade LOCKED", "a unit without an upgrade path must not generate a fake LOCKED upgrade row");
        });

        Run("237. V065 P1 l10n / Sentinel Renderer Fallback: unresolved localization, missing amounts and valid large numbers stay distinct on both prompt and panels", () =>
        {
            var dirty = Batch2BaseView(0);
            dirty.Economy.MoneyStock = null;
            dirty.Economy.MoneyStockExact = null;
            dirty.Economy.MoneyStockRaw = null;
            var foreign = V065AddForeignArmy(dirty, 7001UL, 1, 25, 15, domain: "%Ocean4Title", atWar: true);
            foreign.Units[0].LocalizedName = "%UnitNameTitle";
            string prompt = V065Prompt(dirty);
            Batch2AssertContains(prompt, "stock unavailable", "Unavailable raw amounts have no numeric stock.");
            Batch2AssertNotContains(prompt, "%Ocean4Title", "a raw localization key must never reach the model prompt");
            Batch2AssertNotContains(prompt, "%UnitNameTitle", "a raw unit localization key must never reach the model prompt");
            Batch2AssertContains(prompt, "Renderer fallback", "the prompt must append the renderer-fallback warning when it replaced anything");
            Batch2AssertContains(prompt, "Unknown", "the unresolved values must render as Unknown (never a fabricated number)");

            string panel = V065Panel(dirty, "economy");
            Batch2AssertContains(panel, "Stock=`unknown`", "Missing money must not appear as a zero.");
            Batch2AssertNotContains(panel, "2147484", "No unavailable FixedPoint amount in the ledger.");
            var large=Batch2BaseView(0);
            large.Economy.FixedPointScale=1000;
            large.Economy.MoneyStockRaw=int.MaxValue-1;
            large.Economy.MoneyStockExact=2147483.646m;
            large.Economy.MoneyStock=(float)large.Economy.MoneyStockExact.Value;
            foreach (var line in new[]{V065Prompt(large),V065Panel(large,"economy")})
                Batch2AssertContains(line, "2147483.646", "A valid high balance was mistaken for a sentinel.");
            const string real="armyId=821474836473 own=-2147483.646 visible=2147484 position=2147483647";
            Assert(HumankindArena.Orchestrator.Tools.InspectionAndMetaToolHandler.SanitizeWithWarning(real)==real &&
                EnginePanelInspector.SanitizePlayerText(real)==real,"IDs and amounts must never be rewritten by regex.");

            // Clean control: no fallback warning is fabricated when nothing had to be replaced.
            string clean = V065Prompt(Batch2BaseView(0));
            Batch2AssertNotContains(clean, "Renderer fallback", "a clean view must not gain a fabricated fallback warning");

            // Extractor-side normalization contract: the economy/map extractors normalize before output too.
            Batch2AssertContains(V065Code("src/HumankindLLMBridge/Extractors/EmpireInfoFacts.cs"), "NativeValue.Price(uiTech.ResearchCost)",
                "the EmpireInfo facts must document/implement the FixedPoint sentinel normalization");
            Batch2AssertContains(V065Code("src/HumankindLLMBridge/Extractors/MapAndSettlementLiveDataHelpers.cs"), "NormalizeMovementCost(FixedPoint cost) => NativeValue.Price(cost)",
                "the map/settlement helpers must normalize the engine impassable sentinel");
            Batch2AssertContains(V065Code("src/HumankindLLMBridge/Extractors/MetaEraEconomyExtractor.cs"), "LocalizationResolver",
                "the economy extractor must resolve localized names before output");
            Batch2AssertContains(V065Code("src/HumankindArena.CliHost/Prompts/TurnPromptAssembler.cs"), "SanitizeWithWarning",
                "the prompt assembler must apply the last-line renderer fallback");
            Batch2AssertContains(V065Code("src/HumankindArena.CliHost/Panels/PanelInspectorCore.cs"), "SanitizeWithWarning",
                "every view_panel output must apply the last-line renderer fallback");
        });

        Run("238. V065 P1 Continuation Prompt Budget: >80K continuation context is deterministically compacted to <=80K while preserving errors, tool-call pairing and recent context", () =>
        {
            Assert(ContinuationPromptBudget.BudgetChars == 80_000,
                "the continuation-only context budget must be 80,000 chars (the live v0.6.4 measured up to 252,847).");
            Assert(ContinuationPromptBudget.RecentToolResultsKeptFull == 6,
                "the newest 6 tool results must be the preserved window (deterministic policy).");
            Assert(PromptBudget.TargetUserPromptChars == 80_000,
                "the Round-1 base prompt budget must stay unchanged at 80,000 chars (no cross-budget drift).");

            List<LlmChatMessage> BuildOverBudgetMessages()
            {
                var messages = new List<LlmChatMessage>
                {
                    new() { Role = "system", Content = new string('S', 400) },
                    new() { Role = "user", Content = new string('U', 800) }
                };
                for (int i = 0; i < 24; i++)
                {
                    messages.Add(new LlmChatMessage
                    {
                        Role = "assistant",
                        Content = i == 23 ? "final assistant text" : null,
                        ReasoningContent = i == 23 ? new string('R', 500) : new string('R', 2_500),
                        ToolCalls = new List<LlmToolCall>
                        {
                            new() { Id = $"call_{i}", Name = "view_panel", ArgumentsJson = "{\"tab\":\"cities\"}" }
                        }
                    });
                    string content = (i == 0 ? "ERROR [QueueLocked]: construction blocked by an active battle\n" : string.Empty)
                                     + $"row-{i}: " + new string('T', 9_500);
                    messages.Add(new LlmChatMessage { Role = "tool", ToolCallId = $"call_{i}", Name = "view_panel", Content = content });
                }
                return messages;
            }

            var first = BuildOverBudgetMessages();
            int firstCount = first.Count;
            var firstMetrics = ContinuationPromptBudget.Apply(first);
            Assert(firstMetrics.RawChars > 80_000,
                $"the fixture must exceed the continuation budget before compaction (raw={firstMetrics.RawChars}).");
            Assert(firstMetrics.Chars <= 80_000,
                $"the continuation context must be compacted to <=80,000 chars (got {firstMetrics.Chars}).");
            Assert(firstMetrics.CompactedEntries > 0 && firstMetrics.SavedChars > 0,
                "the budget metrics must report the compacted entries and the saved chars.");
            Assert(first.Count == firstCount, "compaction must never delete messages (tool-call pairing must stay protocol-valid).");
            Assert(first.Count(m => m.Role == "tool") == 24, "every tool result message must remain present after compaction.");
            string concatenated = string.Join("\n", first.Where(m => m.Role == "tool").Select(m => m.Content ?? string.Empty));
            Batch2AssertContains(concatenated, "ERROR [QueueLocked]", "decision-critical ERROR lines must always survive compaction");
            Batch2AssertContains(concatenated, "in-turn continuation budget", "compacted tool results must point back to the 80K budget and a re-query");
            Batch2AssertContains(concatenated, "re-run", "compacted results must tell the model how to re-query the full payload");
            Assert(first[0].Content == new string('S', 400) && first[1].Content!.Length == 800,
                "the system message and the Round-1 user prompt must never be compacted by the continuation budget.");

            // Determinism: identical input => identical output bytes and metrics (fairness across empires/models).
            var second = BuildOverBudgetMessages();
            var secondMetrics = ContinuationPromptBudget.Apply(second);
            Assert(firstMetrics.RawChars == secondMetrics.RawChars && firstMetrics.Chars == secondMetrics.Chars &&
                   firstMetrics.CompactedEntries == secondMetrics.CompactedEntries,
                "the continuation budget must be deterministic for identical input (same raw/chars/compacted).");
            for (int i = 0; i < first.Count; i++)
            {
                Assert((first[i].Content ?? string.Empty) == (second[i].Content ?? string.Empty),
                    $"continuation compaction must be byte-deterministic (message {i} diverged).");
                Assert((first[i].ReasoningContent ?? string.Empty) == (second[i].ReasoningContent ?? string.Empty),
                    $"continuation reasoning compaction must be byte-deterministic (message {i} diverged).");
            }

            // Under-budget input is a strict no-op.
            var small = new List<LlmChatMessage>
            {
                new() { Role = "system", Content = "system" },
                new() { Role = "user", Content = "user prompt" },
                new() { Role = "assistant", Content = "thinking", ToolCalls = new List<LlmToolCall> { new() { Id = "1", Name = "view_panel", ArgumentsJson = "{}" } } },
                new() { Role = "tool", ToolCallId = "1", Name = "view_panel", Content = "small payload" }
            };
            var smallMetrics = ContinuationPromptBudget.Apply(small);
            Assert(smallMetrics.RawChars == smallMetrics.Chars && smallMetrics.CompactedEntries == 0,
                "an under-budget continuation context must be returned untouched (no needless compaction).");
            var shortMessages = new List<LlmChatMessage> { new() { Role = "system", Content = "s" }, new() { Role = "user", Content = "u" } };
            var shortMetrics = ContinuationPromptBudget.Apply(shortMessages);
            Assert(shortMetrics.RawChars == 0 && shortMetrics.Chars == 0 && shortMetrics.CompactedEntries == 0,
                "a message list without continuation history must report zero metrics.");
            Assert(ContinuationPromptBudget.Apply(null).Chars == 0, "a null message list must be tolerated (never throws).");

            // Source wiring: the session applies the budget before every LLM call and records the metrics.
            string session = V065Code("src/HumankindArena.Orchestrator/EmpireTurnToolSession.cs");
            Batch2AssertContains(session, "ContinuationPromptBudget.Apply(messages)", "the turn session must budget the continuation context before each call");
            Batch2AssertContains(session, "continuationChars: continuationMetrics.Chars", "the continuation metrics must be recorded in telemetry");
            Batch2AssertContains(session, "continuationRawChars: continuationMetrics.RawChars", "the pre-budget continuation size must be recorded too");
        });

        Run("239. V065 P1 Continuation Summary & 14-Round Cap Notice: tool-result summaries keep error lines + a re-query pointer, and the last two rounds inject the input budget notice deterministically", () =>
        {
            // (a) Deterministic tool-result summary contract.
            var sb = new StringBuilder();
            for (int i = 0; i < 60; i++)
                sb.Append("city-row-").Append(i).Append(": ").Append(new string('x', 160)).Append('\n');
            sb.Append("ERROR [BlockedByActiveBattle]: the city queue is frozen\n");
            sb.Append("FAILED to enqueue: constructionIndex=7\n");
            sb.Append("REJECTED: not enough Population\n");
            string summary = ContinuationPromptBudget.BuildToolSummary(sb.ToString(), 900, "view_panel");
            Assert(summary.Length <= 1_200, $"a 900-char tool-result summary must stay near its cap (got {summary.Length}).");
            Batch2AssertContains(summary, "ERROR [BlockedByActiveBattle]", "critical ERROR lines must survive a tool-result compaction");
            Batch2AssertContains(summary, "REJECTED", "critical REJECTED lines must survive a tool-result compaction");
            Batch2AssertContains(summary, "compacted from", "the summary must state that the payload was compacted");
            Batch2AssertContains(summary, "re-run `view_panel`", "the summary must give the exact re-query pointer");
            Assert(ContinuationPromptBudget.BuildToolSummary(string.Empty, 900, "view_panel").Length == 0,
                "an empty tool result must summarize to an empty string (no fabricated content).");
            string oneLine = ContinuationPromptBudget.BuildToolSummary(new string('y', 5000), 300, "map_hex");
            Assert(oneLine.Length <= 500, $"a single oversized line must be bounded by the cap (got {oneLine.Length}).");
            Batch2AssertContains(oneLine, "re-run `map_hex`", "the re-query pointer must name the exact tool");
            var metrics = new ContinuationPromptBudget.BudgetMetrics(10_000, 7_000, 1_750, 3);
            Assert(metrics.SavedChars == 3_000, $"BudgetMetrics.SavedChars must be RawChars-Chars (got {metrics.SavedChars}).");
            Batch2AssertContains(metrics.ToLogLine(), "budgeted=", "the budget metrics log line must be machine-greppable");

            // (b) 14-round cap notice: the model gets an explicit input budget signal in the last two rounds,
            // with the exact same text/rule for every empire and model (no model-specific special cases).
            Assert(EmpireTurnToolSession.BuildRoundCapNoticeText(1, 14, isWakeUpSubPhase: false) == null,
                "no round-cap notice may be injected while more than two rounds remain.");
            Assert(EmpireTurnToolSession.BuildRoundCapNoticeText(12, 14, isWakeUpSubPhase: false) == null,
                "round 12 of 14 still has three rounds left => no cap notice.");
            string notice13 = EmpireTurnToolSession.BuildRoundCapNoticeText(13, 14, isWakeUpSubPhase: false) ?? string.Empty;
            string notice14 = EmpireTurnToolSession.BuildRoundCapNoticeText(14, 14, isWakeUpSubPhase: false) ?? string.Empty;
            Assert(notice13.Length > 0 && notice14.Length > 0,
                "rounds 13 and 14 of the 14-round cap must inject the input budget notice.");
            Batch2AssertContains(notice13, "TURN INPUT NOTICE", "round 13 must state the remaining input budget");
            Batch2AssertContains(notice13, "2 tool-calling rounds remain", "round 13 must state the exact remaining rounds");
            Batch2AssertContains(notice13, "end_turn", "the notice must instruct the model to call end_turn");
            Batch2AssertContains(notice14, "FINAL ROUND", "the last round must be labelled FINAL ROUND");
            Batch2AssertContains(notice14, "14", "the last-round notice must state the configured cap");
            Assert(notice13 == (EmpireTurnToolSession.BuildRoundCapNoticeText(13, 14, isWakeUpSubPhase: false) ?? string.Empty),
                "the cap notice must be deterministic (identical text on every rebuild).");
            string wake3 = EmpireTurnToolSession.BuildRoundCapNoticeText(3, 4, isWakeUpSubPhase: true) ?? string.Empty;
            string wake4 = EmpireTurnToolSession.BuildRoundCapNoticeText(4, 4, isWakeUpSubPhase: true) ?? string.Empty;
            Assert(wake3.Length > 0 && wake4.Length > 0,
                "a wake-up session capped at 4 rounds must inject the same notice in its last two rounds.");
            Batch2AssertContains(wake3, "wake-up session", "the wake-up sub-phase notice must name its own scope");
            Assert(EmpireTurnToolSession.BuildRoundCapNoticeText(0, 14, false) == null &&
                   EmpireTurnToolSession.BuildRoundCapNoticeText(15, 14, false) == null &&
                   EmpireTurnToolSession.BuildRoundCapNoticeText(1, 0, false) == null,
                "out-of-range round/cap combinations must return no notice.");

            // The legacy metrics reader stays compatible, while live sessions retain unresolved player input.
            string session = V065Code("src/HumankindArena.Orchestrator/EmpireTurnToolSession.cs");
            Batch2AssertContains(session, "InjectRoundCapNoticeIfNeeded", "the session must inject the cap notice before the LLM call");
            Batch2AssertContains(session, "progress.Complete", "the seat progress must include the budget outcome");
            Batch2AssertNotContains(session, "RecordTurnAutoFinalized", "a round cap must not be counted as a player decision");
        });

        Run("240. V065 P1 Telemetry Integrity: JSONL files are UTF-8 WITHOUT BOM (first record parseable), and llm_calls/turn_metrics carry the new guard/prompt/continuation/auto-finalize fields", () =>
        {
            string tempRoot = Path.Combine(Path.GetTempPath(), $"hk_v065_telemetry_{Guid.NewGuid():N}");
            try
            {
                Directory.CreateDirectory(tempRoot);
                var config = new ArenaMatchConfig { RunName = "v065_telemetry_selftest", RunsOutputDirectory = tempRoot };
                var recorder = new MatchTelemetryRecorder(config);
                try
                {
                    recorder.RecordTurnAutoFinalized(3, 0, 14);
                    recorder.RecordTurnAutoFinalized(3, 1, 14);
                    recorder.RecordLlmCall(
                        3, subPhase: 1, callIndexWithinTurn: 1, empireIndex: 0,
                        empireName: "Empire0", factionName: "Faction_Era1_Test", eraIndex: 1,
                        systemPrompt: "system prompt", userPromptMarkdown: "user prompt",
                        callResult: new LlmStreamCallResult { Succeeded = true, PromptTokens = 100, CompletionTokens = 20 },
                        parsed: new ParsedTurnDecision { ParseSucceeded = true },
                        guardLevel: 2, promptChars: 4_500, continuationChars: 1_234,
                        continuationRawChars: 9_999, continuationTokens: 321,
                        round: 1, subPhaseIndex: 1, phaseKind: ActionAuditPhaseKind.Interactive);
                    var overview = new GameOverviewDto
                    {
                        GameId = "telemetry-test",
                        Turn = 3,
                        NumberOfMajorEmpires = 4,
                        MajorEmpires = new List<EmpireSummaryDto>
                        {
                            new() { EmpireIndex = 0, EmpireName = "Empire0", Fame = 100f, IsAlive = true }
                        }
                    };
                    recorder.RecordTurnMetrics(3, 1_234.5, overview, 100, 20, 5);
                    recorder.FinalizeRun("Completed", "v065 telemetry selftest");
                }
                finally
                {
                    // No Dispose contract; the recorder is crash-safe by design (every record is flushed).
                }

                // (a) No file may start with a UTF-8 BOM: the previous Encoding.UTF8 first-write dropped record #1.
                foreach (string path in new[]
                         {
                             Path.Combine(recorder.RunDirectory, "match_manifest.json"),
                             Path.Combine(recorder.RunDirectory, "llm_calls.jsonl"),
                             Path.Combine(recorder.RunDirectory, "turn_metrics.jsonl")
                         })
                {
                    Assert(File.Exists(path), $"the telemetry recorder must write {Path.GetFileName(path)}");
                    byte[] head = File.ReadAllBytes(path).Take(3).ToArray();
                    Assert(head.Length < 3 || !(head[0] == 0xEF && head[1] == 0xBB && head[2] == 0xBF),
                        $"{Path.GetFileName(path)} must be UTF-8 WITHOUT BOM (strict JSONL consumers silently drop the first record otherwise).");
                }

                // (b) The first JSONL record of every file parses (the exact regression this fix addresses).
                var llmCalls = V065ReadJsonl(Path.Combine(recorder.RunDirectory, "llm_calls.jsonl"));
                var turnMetrics = V065ReadJsonl(Path.Combine(recorder.RunDirectory, "turn_metrics.jsonl"));
                Assert(llmCalls.Count == 1, $"the first llm_calls record must be parseable (got {llmCalls.Count}).");
                Assert(turnMetrics.Count == 1, $"the first turn_metrics record must be parseable (got {turnMetrics.Count}).");

                // (c) New observability fields are present in llm_calls.jsonl.
                var call = llmCalls[0];
                Assert(call.GetProperty("GuardLevel").GetInt32() == 2, "llm_calls must record GuardLevel.");
                Assert(call.GetProperty("PromptChars").GetInt32() == 4_500, "llm_calls must record the base PromptChars.");
                Assert(call.GetProperty("ContinuationChars").GetInt32() == 1_234, "llm_calls must record the post-budget ContinuationChars.");
                Assert(call.GetProperty("ContinuationRawChars").GetInt32() == 9_999, "llm_calls must record the raw continuation size.");
                Assert(call.GetProperty("ContinuationTokens").GetInt32() == 321, "llm_calls must record the continuation token estimate.");
                Assert(call.GetProperty("Round").GetInt32() == 1 && call.GetProperty("SubPhaseIndex").GetInt32() == 1,
                    "llm_calls must expose the unambiguous Round/SubPhaseIndex fields.");
                Assert(call.GetProperty("PhaseKind").GetString() == ActionAuditPhaseKind.Interactive,
                    "llm_calls must expose the explicit PhaseKind (not only the legacy composite SubPhase).");

                // (d) turn_metrics aggregates the continuation budget and the round-cap fairness rows.
                var metrics = turnMetrics[0];
                Assert(metrics.GetProperty("GuardLevel").GetInt32() == 2, "turn_metrics must aggregate GuardLevel.");
                Assert(metrics.GetProperty("PromptChars").GetInt32() == 4_500, "turn_metrics must aggregate PromptChars.");
                Assert(metrics.GetProperty("ContinuationChars").GetInt32() == 1_234, "turn_metrics must aggregate ContinuationChars.");
                Assert(metrics.GetProperty("ContinuationTokens").GetInt32() == 321, "turn_metrics must aggregate ContinuationTokens.");
                Assert(metrics.GetProperty("RoundCapAutoFinalizedSessions").GetInt32() == 2,
                    "turn_metrics must count the round-cap auto-finalized sessions (fairness audit).");
                var cappedEmpires = metrics.GetProperty("RoundCapAutoFinalizedEmpires").EnumerateArray().Select(e => e.GetInt32()).ToList();
                Assert(cappedEmpires.Count == 2 && cappedEmpires.Contains(0) && cappedEmpires.Contains(1),
                    "turn_metrics must list every round-cap auto-finalized empire index.");

                // (e) Source contract: the no-BOM encoder is shared by the atomic and append-only writers.
                string code = V065Code("src/HumankindArena.Orchestrator/MatchTelemetryRecorder.cs");
                Batch2AssertContains(code, "Utf8NoBom", "the recorder must use one shared UTF-8-no-BOM encoder");
                Batch2AssertContains(code, "AppendAllText(path, line, Utf8NoBom)", "JSONL appends must use the no-BOM encoder");
                string writer = V065Code("src/HumankindArena.Orchestrator/MatchTelemetryRecorder.ToolCompletion.cs");
                Batch2AssertContains(writer, "WriteAllText(temp, content, Utf8NoBom)", "atomic text writes must use the no-BOM encoder");
                Batch2AssertContains(writer, "File.Move(temp, path, true)", "publish only a complete text checkpoint");
            }
            finally
            {
                V065DeleteDirectoryBestEffort(tempRoot);
            }
        });

        Run("241. V065 P1 Telemetry Phase Semantics: legacy SubPhase magic values decode to explicit phase kinds, and the new audit fields stay wire-compatible", () =>
        {
            Assert(MatchTelemetryRecorder.InferPhaseKindFromLegacySubPhase(99) == ActionAuditPhaseKind.BarrierRelease,
                "legacy SubPhase=99 must decode to BarrierRelease.");
            Assert(MatchTelemetryRecorder.InferPhaseKindFromLegacySubPhase(95) == ActionAuditPhaseKind.BarrierRetry,
                "legacy SubPhase=95 must decode to BarrierRetry.");
            Assert(MatchTelemetryRecorder.InferPhaseKindFromLegacySubPhase(90) == ActionAuditPhaseKind.LockFallback,
                "legacy SubPhase=90 must decode to LockFallback.");
            Assert(MatchTelemetryRecorder.InferPhaseKindFromLegacySubPhase(7) == ActionAuditPhaseKind.TurnSession,
                "a legacy interactive composite must decode to TurnSession.");
            Assert(MatchTelemetryRecorder.InferPhaseKindFromLegacySubPhase(0) == ActionAuditPhaseKind.Unknown,
                "an unresolved legacy SubPhase=0 must decode to Unknown.");

            int subPhaseIndex = -1;
            int round = -1;
            MatchTelemetryRecorder.InferLegacyInteractiveSubPhase(61, ref subPhaseIndex, ref round);
            Assert(subPhaseIndex == 4 && round == 1,
                $"legacy composite SubPhase=61 must decode to subPhaseIndex=4, round=1 (got {subPhaseIndex}/{round}).");
            subPhaseIndex = 1;
            round = 2;
            MatchTelemetryRecorder.InferLegacyInteractiveSubPhase(61, ref subPhaseIndex, ref round);
            Assert(subPhaseIndex == 1 && round == 2,
                "explicit Round/SubPhaseIndex values must never be overwritten by legacy decoding.");
            subPhaseIndex = -1;
            round = -1;
            MatchTelemetryRecorder.InferLegacyInteractiveSubPhase(99, ref subPhaseIndex, ref round);
            Assert(subPhaseIndex == -1 && round == -1,
                "barrier/fallback magic sub-phases must stay out of the interactive composite decoding path.");

            // Wire compatibility: the new fields serialize without removing the legacy SubPhase field.
            var line = new ActionAuditLine
            {
                Turn = 5, SubPhase = 61, Round = 2, SubPhaseIndex = 4, PhaseKind = ActionAuditPhaseKind.WakeUp,
                EmpireIndex = 1, ActionType = "enqueue_construction", Succeeded = true
            };
            string json = V065Json(line);
            Batch2AssertContains(json, "\"SubPhase\":61", "the legacy numeric SubPhase field must remain for old consumers");
            Batch2AssertContains(json, "\"Round\":2", "the new Round field must serialize");
            Batch2AssertContains(json, "\"SubPhaseIndex\":4", "the new SubPhaseIndex field must serialize");
            Batch2AssertContains(json, "\"PhaseKind\":\"WakeUp\"", "the explicit PhaseKind must serialize as a stable string");
            Assert(ActionAuditPhaseKind.Interactive == "Interactive" && ActionAuditPhaseKind.WakeUp == "WakeUp" &&
                   ActionAuditPhaseKind.BarrierRelease == "BarrierRelease" && ActionAuditPhaseKind.BarrierRetry == "BarrierRetry" &&
                   ActionAuditPhaseKind.LockFallback == "LockFallback" && ActionAuditPhaseKind.TurnSession == "TurnSession",
                "the PhaseKind wire strings must stay stable (JSONL string-stable contract).");
        });

        Run("242. V065 P1 Base Prompt Budget & Interactive Fairness: the Round-1 user prompt stays <=80,000 chars for the worst-case long game and the continuation budget never touches it", () =>
        {
            Assert(PromptBudget.TargetUserPromptChars == 80_000 && PromptBudget.SoftBudgetChars == 78_000,
                "the base [L1..L4] prompt acceptance/soft lines must stay 80,000 / 78,000 chars.");
            var longGame = Batch3LongGameView(0);
            longGame.Meta.BridgeVersion = "0.6.5";
            string prompt = V065Prompt(longGame);
            Assert(prompt.Length > 0 && prompt.Length <= PromptBudget.TargetUserPromptChars,
                $"the worst-case long-game Round-1 prompt must stay within 80,000 chars (got {prompt.Length}).");
            var report = PromptBudget.Measure(prompt);
            Assert(report.TotalChars == prompt.Length && report.WithinTarget,
                "the measured prompt report must agree with the hard 80K target.");
            Batch2AssertContains(prompt, "## [L2.1]", "the mandatory-decision layer must remain present at the hard line");
            Batch2AssertContains(prompt, "## [L4]", "the memory layer must remain present at the hard line");

            // The continuation budget is applied to the tool-call history only; the base prompt is built first
            // and independently (source-level proof of the two-budget split).
            string session = V065Code("src/HumankindArena.Orchestrator/EmpireTurnToolSession.cs");
            int userPromptBuild = session.IndexOf("userPrompt", StringComparison.Ordinal);
            int continuationApply = session.IndexOf("ContinuationPromptBudget.Apply(messages)", StringComparison.Ordinal);
            Assert(userPromptBuild >= 0 && continuationApply > userPromptBuild,
                "the Round-1 user prompt must be assembled before the continuation budget runs (separate budgets).");
            Batch2AssertContains(session, "promptChars: assembledPrompt.Length",
                "the base prompt size must be recorded separately from the continuation size.");
        });
    }
}
