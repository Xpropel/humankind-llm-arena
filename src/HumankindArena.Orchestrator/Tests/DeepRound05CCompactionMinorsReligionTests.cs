using System.Text;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    public static void RunDeepRound05CTests(Action<string, Action> run)
    {
        run("DeepR5C-1: military/late_war compacts T356 50-unit attrition & deduplicates common HealResources strictly <12KB while preserving every damaged/attrition/disband-outlier unit", () =>
        {
            var view = BuildBaseEra1View();
            view.Meta.Turn = 356;
            view.Meta.EmpireIndex = 0;

            static List<ResourceAccessDetailDto> CommonModernHeal() => new()
            {
                new() { Resource = "Strategic04", ResourceDefinitionName = "Oil (Strategic04)", MinimalLevelAccessExact = 2m, OptimalLevelAccessExact = 4m },
                new() { Resource = "Strategic05", ResourceDefinitionName = "Aluminum (Strategic05)", MinimalLevelAccessExact = 2m, OptimalLevelAccessExact = 4m },
                new() { Resource = "Strategic06", ResourceDefinitionName = "Uranium (Strategic06)", MinimalLevelAccessExact = 1m, OptimalLevelAccessExact = 2m }
            };
            static List<ResourceAccessDetailDto> IronOnlyHeal() => new()
            {
                new() { Resource = "Strategic01", ResourceDefinitionName = "Iron (Strategic01)", MinimalLevelAccessExact = 1m, OptimalLevelAccessExact = 2m }
            };

            var patrols = new List<TerritoryAirPatrolDto>();
            for (int t = 1; t <= 21; t++)
            {
                patrols.Add(new TerritoryAirPatrolDto
                {
                    TerritoryIndex = t,
                    PatrollingUnitCount = 2,
                    OwnPatrollingUnitGuids = t <= 8 ? new List<ulong> { (ulong)(900 + t) } : new List<ulong>(),
                    ForeignPatrollingUnitCount = 0
                });
            }

            var stealthList = new List<ArmyStealthDetailDto>();
            for (int i = 1; i <= 30; i++)
            {
                stealthList.Add(new ArmyStealthDetailDto
                {
                    ArmyGuid = (ulong)(7100 + i),
                    UncoveredCauseFlags = i % 2 == 0 ? "NoUnitsCanBeStealth" : "SomeUnitsCannotBeStealth",
                    IsWatchingCity = false,
                    IsDecoy = false,
                    IsTrespassingFatal = false,
                    SpyHuntedDamageRatioExact = 0m,
                    IsSpyHuntedFatal = false,

                });
            }
            stealthList.Add(new ArmyStealthDetailDto
            {
                ArmyGuid = 7901UL,
                UncoveredCauseFlags = "StealthValueDepleted",
                IsWatchingCity = true,
                IsDecoy = false,
                IsTrespassingFatal = false,
                SpyHuntedDamageRatioExact = 0.25m,
                IsSpyHuntedFatal = false,

            });

            // 50 units: 42 baseline (incl. 15 undamaged StealthForBattle=true with DisbandMoney=0) +
            // 5 damaged + 1 trespassing + 1 spy-hunted with distinct Iron heal + 1 non-zero disband outlier.
            var unitList = new List<UnitAttritionDetailDto>(50);
            for (int i = 1; i <= 42; i++)
            {
                unitList.Add(new UnitAttritionDetailDto
                {
                    UnitGuid = (ulong)(8000 + i),
                    OwnerCollectionGuid = (ulong)(7101 + (i % 20)),
                    HitpointsExact = 100m,
                    TrespassingDamageExact = 0m,
                    LostAtSeaDamageExact = 0m,
                    SpyHuntDamageExact = 0m,
                    MoneyOnDisbandExact = 0m,
                    IsStealthForBattle = i <= 15,
                    HealResourceAccess = CommonModernHeal()
                });
            }
            for (int i = 1; i <= 5; i++)
            {
                unitList.Add(new UnitAttritionDetailDto
                {
                    UnitGuid = (ulong)(8500 + i),
                    OwnerCollectionGuid = (ulong)(7100 + i),
                    HitpointsExact = 60m + i * 5m,
                    TrespassingDamageExact = 0m,
                    LostAtSeaDamageExact = 0m,
                    SpyHuntDamageExact = 0m,
                    MoneyOnDisbandExact = 0m,
                    IsStealthForBattle = false,
                    HealResourceAccess = CommonModernHeal()
                });
            }
            unitList.Add(new UnitAttritionDetailDto
            {
                UnitGuid = 8601UL,
                OwnerCollectionGuid = 7901UL,
                HitpointsExact = 100m,
                TrespassingDamageExact = 12m,
                LostAtSeaDamageExact = 0m,
                SpyHuntDamageExact = 0m,
                MoneyOnDisbandExact = 0m,
                IsStealthForBattle = true,
                HealResourceAccess = CommonModernHeal()
            });
            unitList.Add(new UnitAttritionDetailDto
            {
                UnitGuid = 8602UL,
                OwnerCollectionGuid = 7901UL,
                HitpointsExact = 85m,
                TrespassingDamageExact = 0m,
                LostAtSeaDamageExact = 0m,
                SpyHuntDamageExact = 15m,
                MoneyOnDisbandExact = 0m,
                IsStealthForBattle = true,
                HealResourceAccess = IronOnlyHeal()
            });
            unitList.Add(new UnitAttritionDetailDto
            {
                UnitGuid = 8603UL,
                OwnerCollectionGuid = 7101UL,
                HitpointsExact = 100m,
                TrespassingDamageExact = 0m,
                LostAtSeaDamageExact = 0m,
                SpyHuntDamageExact = 0m,
                MoneyOnDisbandExact = 60m,
                IsStealthForBattle = false,
                HealResourceAccess = CommonModernHeal()
            });

            view.LateWarTelemetry = new LateWarTelemetryDto
            {
                ViewerEmpireIndex = 0,
                Turn = 356,
                SandboxFrame = 3560,
                OwnAirInfrastructure = new OwnAirInfrastructureDto { AirFieldsInProgressCount = 0 },
                TerritoryAirPatrols = patrols,
                OwnArmyStealthDetails = stealthList,
                OwnUnitAttritionDetails = unitList
            };

            var compact = LiveLateTelemetryPanel.ReadLateTelemetry(view, "military", "late_war", null);
            string expectedCommon = "Oil (Strategic04)(min=2, opt=4); Aluminum (Strategic05)(min=2, opt=4); Uranium (Strategic06)(min=1, opt=2)";
            Assert(compact.Succeeded &&
                   compact.Feedback.StartsWith("[Panel page 1/1]", StringComparison.Ordinal) &&
                   compact.Feedback.Length < 12000,
                $"50-unit T356 military/late_war must fit in 1 page strictly <12KB; len={compact.Feedback.Length}:\n{compact.Feedback}");
            Assert(CountOccurrences(compact.Feedback, expectedCommon) == 1 &&
                   compact.Feedback.Contains("**Common HealResources**", StringComparison.Ordinal) &&
                   compact.Feedback.Contains("HealResources=`Iron (Strategic01)(min=1, opt=2)`", StringComparison.Ordinal),
                $"Common 3-resource HealResources must appear ONCE in legend header and differing Iron heal inline:\n{compact.Feedback}");
            Assert(compact.Feedback.Contains("42 undamaged zero-attrition units (incl. 15 StealthForBattle=true; TrespassDmg=0, LostAtSeaDmg=0, SpyHuntDmg=0, DisbandMoney=0)", StringComparison.Ordinal) &&
                   !compact.Feedback.Contains("Unit `8001`", StringComparison.Ordinal) &&
                   !compact.Feedback.Contains("Unit `8042`", StringComparison.Ordinal) &&
                   compact.Feedback.Contains("Unit `8501`", StringComparison.Ordinal) &&
                   compact.Feedback.Contains("Unit `8505`", StringComparison.Ordinal) &&
                   compact.Feedback.Contains("Unit `8601`: HP=`100`, TrespassDmg=`12`", StringComparison.Ordinal) &&
                   compact.Feedback.Contains("Unit `8602`: HP=`85`, TrespassDmg=`0`, LostAtSeaDmg=`0`, SpyHuntDmg=`15`", StringComparison.Ordinal) &&
                   compact.Feedback.Contains("Unit `8603`: HP=`100`, TrespassDmg=`0`, LostAtSeaDmg=`0`, SpyHuntDmg=`0`, DisbandMoney=`60`", StringComparison.Ordinal),
                $"Undamaged zero-attrition baseline units must roll up cleanly while keeping all damaged/attrition/disband-outlier units verbatim:\n{compact.Feedback}");

            // Dedicated late_war:attrition keeps all 50 units while deduplicating common HealResources into 1 legend header!
            var fullAttr = LiveLateTelemetryPanel.ReadLateTelemetry(view, "military", "late_war:attrition", null);
            Assert(fullAttr.Succeeded &&
                   fullAttr.Feedback.Contains("Unit `8001`", StringComparison.Ordinal) &&
                   fullAttr.Feedback.Contains("Unit `8042`", StringComparison.Ordinal) &&
                   CountOccurrences(fullAttr.Feedback, expectedCommon) == 1,
                $"late_war:attrition must list all 50 units while deduplicating common HealResources:\n{fullAttr.Feedback}");
        });

        run("DeepR5C-2: WarDiplomacyDetailPanels strips rich-text & [Turn] markup cleanly and displays MoraleDeltaMultiplier during direct war including neutral x1", () =>
        {
            var v = BuildBaseEra1View();
            v.Meta.EmpireIndex = 0;
            v.Meta.Turn = 356;
            v.Meta.SandboxFrame = 99;
            v.Meta.BridgeVersion = "0.6.17";
            var rel = new MajorDiplomaticRelationDto
            {
                OtherEmpireIndex = 2,
                OtherEmpireName = "Rival",
                OtherIsAlive = true,
                IsFullyKnown = true,
                DiplomaticState = "War",
                IsAtWar = true
            };
            var detail = new DiplomaticDetailResponse
            {
                SandboxFrame = 99,
                MyMorale = new MoraleSideBreakdownDto
                {
                    EmpireIndex = 0,
                    OpponentEmpireIndex = 2,
                    MoraleExact = 80m,
                    MaxMoraleExact = 100m,
                    DefaultMoraleExact = 50m,
                    BonusDefaultMoraleFromAffinityExact = 0m,
                    DeltaOverTimeTotalExact = -2m,
                    OverTimeLines = new List<MoraleDeltaLineDto>
                    {
                        new() { InfluenceCode = "WarExhaustion", Occurrences = 1, ValueExact = -2m, Label = "War Exhaustion per [Turn]" }
                    },
                    DeltaInstantTotalExact = 25m,
                    InstantLines = new List<MoraleDeltaLineDto>
                    {
                        new() { InfluenceCode = "WarStarts", Occurrences = 1, ValueExact = 25m, Label = "from <b><c=FFFFFF>1</c></b>" }
                    },
                    MoraleDeltaMultiplierExact = 1m
                },
                TheirMorale = new MoraleSideBreakdownDto
                {
                    EmpireIndex = 2,
                    OpponentEmpireIndex = 0,
                    MoraleExact = 45m,
                    MaxMoraleExact = 100m,
                    DefaultMoraleExact = 50m,
                    BonusDefaultMoraleFromAffinityExact = 0m,
                    DeltaOverTimeTotalExact = -4m,
                    OverTimeLines = new List<MoraleDeltaLineDto>
                    {
                        new() { InfluenceCode = "OccupiedCity", Occurrences = 1, ValueExact = -4m, Label = "from <color=#FF5555>Occupied City</color> [Morale]" }
                    },
                    DeltaInstantTotalExact = 0m,
                    MoraleDeltaMultiplierExact = 2m
                }
            };

            string panel = WarDiplomacyDetailPanels.FormatMoraleBreakdownPanel(v, rel, detail);
            Assert(!panel.Contains("\\u003C", StringComparison.OrdinalIgnoreCase) &&
                   !panel.Contains("\\u003E", StringComparison.OrdinalIgnoreCase) &&
                   !panel.Contains("\\u005B", StringComparison.OrdinalIgnoreCase) &&
                   !panel.Contains("\\u005D", StringComparison.OrdinalIgnoreCase) &&
                   !panel.Contains("<b>", StringComparison.Ordinal) &&
                   !panel.Contains("<c=FFFFFF>", StringComparison.Ordinal) &&
                   !panel.Contains("<color=", StringComparison.Ordinal) &&
                   !panel.Contains("[Turn]", StringComparison.Ordinal) &&
                   panel.Contains("`+25` `WarStarts` x1: from 1", StringComparison.Ordinal) &&
                   panel.Contains("`-2` `WarExhaustion` x1: War Exhaustion per Turn", StringComparison.Ordinal) &&
                   panel.Contains("from Occupied City War Support", StringComparison.Ordinal),
                $"Morale breakdown panel must strip all rich-text tags and decode [Turn]/[Morale] without JSON escaping:\n{panel}");
            Assert(panel.Contains("No-Demands War-Support Multiplier (`MoraleDeltaMultiplier`): `x1` (neutral", StringComparison.Ordinal) &&
                   panel.Contains("**No-Demands War-Support Scaling (`MoraleDeltaMultiplier`)**: `x2` applies to negative net delta", StringComparison.Ordinal),
                $"Morale breakdown panel must display MoraleDeltaMultiplier during active war for both x1 neutral and non-1 scaling:\n{panel}");

            // At Peace, war-only MoraleDeltaMultiplier must NOT render.
            rel.DiplomaticState = "Peace";
            rel.IsAtWar = false;
            string peacePanel = WarDiplomacyDetailPanels.FormatMoraleBreakdownPanel(v, rel, detail);
            Assert(!peacePanel.Contains("MoraleDeltaMultiplier", StringComparison.Ordinal),
                $"MoraleDeltaMultiplier must stay hidden at Peace:\n{peacePanel}");
        });

        run("DeepR5C-3: Fixes all 3 live T147 Minors bugs — descending KnownPatrons rank 1..N, zero-treaty ActiveTreatyYields suppression, and FormatMinorsOnlyPanel without major diplomacy bloat", () =>
        {
            var v = BuildBaseEra1View();
            v.Meta.EmpireIndex = 0;
            v.Meta.Turn = 147;
            v.Meta.BridgeVersion = "0.6.17";
            v.Diplomacy.MajorRelations.Add(new MajorDiplomaticRelationDto
            {
                OtherEmpireIndex = 2,
                OtherEmpireName = "MajorRivalShouldStayHidden",
                OtherIsAlive = true,
                IsFullyKnown = true,
                DiplomaticState = "War",
                IsAtWar = true
            });

            // Minor 1: inverted live T147 leaderboard -> must render descending (#1=542, #2=404, #3=YOU/E0=204, #4=E2=204), with enacted TradingCharter.
            var minorActive = new MinorFactionRelationDto
            {
                MinorEmpireIndex = 5,
                Name = "Minoans",
                Status = "Zenith",
                EraIndex = 3,
                IsPeaceful = true,
                CurrentPermission = "AllowInvestment, TradeResources",
                EnactedTreatiesKnown = true,
                EnactedTreatiesCount = 2,
                EnactedTreaties = new List<string> { "OpenContact", "TradingCharter" },
                KnownPatronLeaderboard = new List<MinorPatronRankDto>
                {
                    new() { Rank = 1, EmpireIndex = 2, IsViewer = false, PatronageStockExact = 204m, PatronageNetExact = 4m, PatronageLevelApplied = 1 },
                    new() { Rank = 2, EmpireIndex = 0, IsViewer = true, PatronageStockExact = 204m, PatronageNetExact = 4m, PatronageLevelApplied = 1 },
                    new() { Rank = 3, EmpireIndex = 3, IsViewer = false, PatronageStockExact = 404m, PatronageNetExact = 4m, PatronageLevelApplied = 1 },
                    new() { Rank = 4, EmpireIndex = 1, IsViewer = false, PatronageStockExact = 542m, PatronageNetExact = 8m, PatronageLevelApplied = 2 }
                },
                ActiveTreatyYields = new MinorActiveTreatyYieldsDto
                {
                    MoneyGainForMajorExact = 8m,
                    TradingPatronageBonusExact = 2m,
                    RentArmyPatronageBonusExact = 2m
                }
            };

            // Minor 2: Tlaxcaltecs hostile city-less minor with 0 treaties, single viewer entry with bogus Rank=2, and stale base bonuses.
            var minorHostile = new MinorFactionRelationDto
            {
                MinorEmpireIndex = 6,
                Name = "Tlaxcaltecs",
                Status = "Young",
                EraIndex = 3,
                IsPeaceful = false,
                CurrentPermission = "None",
                PatronizeFailures = "NoCity",
                EnactedTreatiesKnown = true,
                EnactedTreatiesCount = 0,
                EnactedTreaties = new List<string>(),
                KnownPatronLeaderboard = new List<MinorPatronRankDto>
                {
                    new() { Rank = 2, EmpireIndex = 0, IsViewer = true, PatronageStockExact = 0m, PatronageNetExact = 0m, PatronageLevelApplied = 0 }
                },
                ActiveTreatyYields = new MinorActiveTreatyYieldsDto
                {
                    TradingPatronageBonusExact = 2m,
                    RentArmyPatronageBonusExact = 2m
                }
            };

            v.Diplomacy.KnownMinorFactions.Add(minorActive);
            v.Diplomacy.KnownMinorFactions.Add(minorHostile);

            string activeDetail = EnginePanelInspector.FormatMinorPatronagePanelDetail(minorActive, 300f, 300m);
            Assert(activeDetail.Contains("KnownPatrons=[#1:E1(Stock=542), #2:E3(Stock=404), #3:YOU(Stock=204,Net=+4/t,L1), #4:E2(Stock=204)]", StringComparison.Ordinal) &&
                   !activeDetail.Contains("E1(Stock=542,Net=", StringComparison.Ordinal) &&
                   !activeDetail.Contains("E3(Stock=404,Net=", StringComparison.Ordinal) &&
                   !activeDetail.Contains("E2(Stock=204,Net=", StringComparison.Ordinal) &&
                   activeDetail.Contains("ActiveTreatyYields=[Money=+8, TradePatronageBonus=+2]", StringComparison.Ordinal) &&
                   !activeDetail.Contains("RentPatronageBonus", StringComparison.Ordinal),
                $"KnownPatrons must sort descending (Stock desc, EmpireIndex asc) with zero competitor Net/Level leak and emit only genuinely permitted treaty yields:\n{activeDetail}");

            string hostileDetail = EnginePanelInspector.FormatMinorPatronagePanelDetail(minorHostile, 300f, 300m);
            Assert(hostileDetail.Contains("PatronizeFailures=NoCity", StringComparison.Ordinal) &&
                   !hostileDetail.Contains("KnownPatrons=[#1:YOU(Stock=0,Net=0/t,L0)]", StringComparison.Ordinal) &&
                   !hostileDetail.Contains("#2:YOU", StringComparison.Ordinal) &&
                   !hostileDetail.Contains("ActiveTreatyYields", StringComparison.Ordinal),
                $"0-treaty NoCity hostile minor must suppress phantom zero-pool KnownPatrons and bogus ActiveTreatyYields:\n{hostileDetail}");

            string minorsOnly = EnginePanelInspector.FormatMinorsOnlyPanel(v);
            Assert(minorsOnly.Contains("## Independent Peoples (`minor_action`)", StringComparison.Ordinal) &&
                   minorsOnly.Contains("minorId=5", StringComparison.Ordinal) &&
                   minorsOnly.Contains("minorId=6", StringComparison.Ordinal) &&
                   minorsOnly.Contains("KnownPatrons=[#1:E1(Stock=542", StringComparison.Ordinal) &&
                   !minorsOnly.Contains("MajorRivalShouldStayHidden", StringComparison.Ordinal),
                $"FormatMinorsOnlyPanel must render ONLY Independent Peoples without dumping Major Diplomacy:\n{minorsOnly}");
        });

        run("DeepR5C-4: WondersAndDeedsPanels compacts own & foreign Built wonders without flavor/placement noise, deduplicates header ClaimAny=LOCKED, and humanizes TerrainType_*", () =>
        {
            var v = Batch2BaseView(0);
            v.Meta.BridgeVersion = "0.6.17";
            v.Economy.InfluenceStock = 100f;
            v.Economy.InfluenceStockExact = 100m;
            v.WondersAndProjects.ClaimInfluenceExact = 500m;
            v.WondersAndProjects.WonderClaimInfluenceThreshold = 500f;
            v.WondersAndProjects.ClaimAnyWonderFailures = "NotEnoughWonderCulturalStock";
            v.WondersAndProjects.ClaimableWondersTotalCount = 0;

            v.WondersAndProjects.ArtificialWonders = new List<ArtificialWonderDto>
            {
                new()
                {
                    DefinitionName = "Extension_ArtificialWonder_Era1_Pyramids",
                    LocalizedName = "Pyramids of Giza",
                    EraIndex = 1,
                    Status = "Built",
                    IsBuilt = true,
                    ClaimedByEmpireIndex = 0,
                    IsClaimedByViewer = true,
                    PlacementRulesKnown = false,
                    PlacementRequirements = "Placement requirements unavailable",
                    EffectLines = new List<string> { "+20 Stability, -25% District Industry Cost (A testament to human will and ancient architectural glory.)" }
                },
                new()
                {
                    DefinitionName = "Extension_ArtificialWonder_Era2_Colossus",
                    LocalizedName = "Colossus of Rhodes",
                    EraIndex = 2,
                    Status = "Built",
                    IsBuilt = true,
                    ClaimedByEmpireIndex = 2,
                    IsClaimedByViewer = false,
                    PlacementRequirements = "Must be placed on TerrainType_Ocean",
                    EffectLines = new List<string> { "+20 Stability, +15 Money (Towering over the harbor to awe distant sailors.)" }
                },
                new()
                {
                    DefinitionName = "Extension_ArtificialWonder_Era3_MachuPicchu",
                    LocalizedName = "Machu Picchu",
                    EraIndex = 3,
                    Status = "Unclaimed",
                    ClaimedByEmpireIndex = -1,
                    CanClaimNow = false,
                    ClaimCheckKnown = true,
                    ClaimFailureFlags = "NotEnoughWonderCulturalStock",
                    PlacementRulesKnown = true,
                    Prerequisites = new WonderPrerequisitesDto
                    {
                        Terrain = "Authorized",
                        TerrainTypes = new[] { "TerrainType_Mountain", "TerrainType_Ocean" }
                    },
                    EffectLines = new List<string> { "+20 Stability, +50% Food shared" }
                },
                new()
                {
                    DefinitionName = "Extension_ArtificialWonder_Era3_AngkorWat",
                    LocalizedName = "Angkor Wat",
                    EraIndex = 3,
                    Status = "Unclaimed",
                    ClaimedByEmpireIndex = -1,
                    CanClaimNow = false,
                    ClaimCheckKnown = true,
                    ClaimFailureFlags = "NotEnoughWonderCulturalStock",
                    PlacementRulesKnown = true,
                    TerrainRequirementSummary = "Authorized terrain: TerrainType_CoastalWater",
                    EffectLines = new List<string> { "+20 Stability, +1 Faith per Population" }
                }
            };

            string panel = EnginePanelInspector.InspectPanel(v, "wonders", null);
            Assert(panel.Contains("Pyramids of Giza (`Extension_ArtificialWonder_Era1_Pyramids`) (Era 1) | Claimed by Empire #0 (`Built`) | +20 Stability, -25% District Industry Cost", StringComparison.Ordinal) &&
                   panel.Contains("Colossus of Rhodes (`Extension_ArtificialWonder_Era2_Colossus`) (Era 2) | Claimed by Empire #2 (`Built`) | +20 Stability, +15 Money", StringComparison.Ordinal) &&
                   !panel.Contains("A testament to human will", StringComparison.Ordinal) &&
                   !panel.Contains("Towering over the harbor", StringComparison.Ordinal) &&
                   !panel.Contains("Placement requirements unavailable", StringComparison.Ordinal),
                $"Built wonders (own & foreign) must render crisp 1-liners with flavor & placement disclaimers stripped:\n{panel}");
            Assert(CountOccurrences(panel, "ClaimAny=LOCKED(`NotEnoughWonderCulturalStock`)") == 1,
                $"ClaimAny=LOCKED(...) must appear ONCE in the panel header and not repeat per unclaimed row:\n{panel}");
            Assert(!panel.Contains("TerrainType_", StringComparison.Ordinal) &&
                   panel.Contains("Terrain=Authorized [Mountain, Ocean]", StringComparison.Ordinal) &&
                   panel.Contains("CoastalWater", StringComparison.Ordinal),
                $"Unclaimed wonders must keep full placement details with TerrainType_ prefix cleanly humanized:\n{panel}");
        });

        run("DeepR5C-5: Research panels prioritize the native culture-specific constructible and preserve distinct non-constructible effects", () =>
        {
            var v = TacticalView(1);
            v.Meta.Turn = 147;
            v.Meta.BridgeVersion = "0.6.17";
            v.EraAndCulture.CurrentEraIndex = 3;
            v.Technology = new TechnologyCompleteState
            {
                CompletedCount = 20,
                AvailableCount = 2,
                QueueObserved = true,
                QueueSource = ResearchVisibility.Department,
                QueueViewerEmpireIndex = 1,
                ResearchNet = 250f,
                ResearchNetExact = 250m,
                Queue = new List<QueuedTechnologyDto>
                {
                    new() { QueueIndex = 0, DefinitionName = "Technology_Era3_Feudalism", LocalizedName = "Feudalism", Cost = 1000f, CostExact = 1000m, InvestedScience = 250f, InvestedScienceExact = 250m }
                },
                AllTechnologies = new List<TechnologyNodeDto>
                {
                    new()
                    {
                        DefinitionName = "Technology_Era3_Feudalism",
                        LocalizedName = "Feudalism",
                        EraIndex = 3,
                        State = "Available",
                        IsInQueue = true,
                        Cost = 1000f,
                        CostExact = 1000m,
                        InvestedScience = 250f,
                        InvestedScienceExact = 250m,
                        NativeUnlocks = new List<TechnologyUnlockDto>
                        {
                            new() { UnlockType = "Constructible", UnlockElementName = "LandUnit_Era3_Common_Pikemen", UnlockCategory = "Military" }
                        },
                        PublicEffects = new List<NarrativeEffectDto>
                        {
                            new() { Kind = "SimulationEventEffect_UnlockConstructible", DefinitionNames = new List<string> { "LandUnit_Era3_Common_Pikemen" } },
                            new() { Kind = "SimulationEventEffect_UnlockConstructible", DefinitionNames = new List<string> { "LandUnit_Era3_Common_Pikemen", "LandUnit_Era3_Unique_Halberdier" } },
                            new() { Kind = "SimulationEventEffect_ApplyDescriptor", DefinitionNames = new List<string> { "Effect_Tech_Feudalism" }, LocalizedDescription = "+1 Food on Farmers Quarter" }
                        }
                    },
                    new()
                    {
                        DefinitionName = "Technology_Era3_Chivalry",
                        LocalizedName = "Chivalry",
                        EraIndex = 3,
                        State = "Available",
                        IsInQueue = false,
                        Cost = 1200f,
                        CostExact = 1200m,
                        InvestedScience = 0f,
                        InvestedScienceExact = 0m,
                        NativeUnlocks = null,
                        ExactUnlocks = new List<string> { "Knights (LandUnit_Era3_Common_Knights)" },
                        DefinitionEffects = new List<string>
                        {
                            "UnlockConstructible:LandUnit_Era3_Common_Knights",
                            "Descriptor:Effect_Tech_Chivalry_Extra"
                        }
                    }
                }
            };

            string overview = EnginePanelInspector.InspectPanel(v, "research", null);
            string era3 = EnginePanelInspector.InspectPanel(v, "research", "era:3");

            foreach (string rendered in new[] { overview, era3 })
            {
                Assert(rendered.Contains("LandUnit_Era3_Common_Pikemen", StringComparison.Ordinal) &&
                       !rendered.Contains("UnlockConstructible:LandUnit_Era3_Common_Pikemen", StringComparison.Ordinal) &&
                       !rendered.Contains("LandUnit_Era3_Unique_Halberdier", StringComparison.Ordinal) &&
                       rendered.Contains("Descriptor:Effect_Tech_Feudalism +1 Food on Farmers Quarter", StringComparison.Ordinal) &&
                       rendered.Contains("Knights (LandUnit_Era3_Common_Knights)", StringComparison.Ordinal) &&
                       !rendered.Contains("UnlockConstructible:LandUnit_Era3_Common_Knights", StringComparison.Ordinal) &&
                       rendered.Contains("Descriptor:Effect_Tech_Chivalry_Extra", StringComparison.Ordinal),
                    $"The native card must not be expanded with a variant absent from its own grants:\n{rendered}");
            }
        });

        run("DeepR5C-6: ReligionAndCivicsPanels eliminates nonsense 1288/10 pop cap on founded religions, reconciles Holy Sites (10 vs 11 vs 6), and preserves CoreArchitecture 8/10 gating", () =>
        {
            var v = BuildBaseEra1View();
            v.Meta.Turn = 356;
            v.Meta.BridgeVersion = "0.6.17";
            v.Economy.TotalCitiesPopulation = 1200;
            v.Economy.TotalArmiesPopulation = 88;
            v.Military.OwnArmies = new List<ArmyCompleteState>
            {
                new()
                {
                    ArmyGuid = 5001UL,
                    Units = Enumerable.Range(1, 88).Select(i => new UnitCompleteState { UnitGuid = (ulong)(6000 + i) }).ToList()
                }
            };
            v.Settlements = new List<SettlementCompleteState>
            {
                new()
                {
                    SettlementGuid = 1001UL,
                    Name = "Babylon",
                    Status = "City",
                    Districts = Enumerable.Range(1, 6).Select(i => new DistrictCompleteState
                    {
                        DefinitionName = "Extension_HolySite_Obelisk",
                        LocalizedName = "Obelisk of the Gods",
                        Column = 10 + i,
                        Row = 5
                    }).ToList()
                }
            };
            v.Religion = new ReligionCompleteState
            {
                StateReligionIndex = 1,
                StateReligionName = "Sun Faith",
                FirstReligionPopulationThreshold = 10,
                StateReligionHolySiteCount = 10,
                StateReligionHolySiteCap = 6,
                EmpireDioceseCount = 12,
                KnownReligions = new List<ReligionSummaryDto>
                {
                    new()
                    {
                        ReligionIndex = 1,
                        Name = "Sun Faith",
                        LeaderEmpireIndex = 0,
                        Tier = 4,
                        FollowersCount = 980,
                        HolySitesCount = 11,
                        ViewerHolySites = 10,
                        ConversionKnown = true,
                        CanConvertTo = false,
                        ConvertFailureFlags = "AlreadyStateReligion"
                    }
                }
            };

            string foundedPanel = EnginePanelInspector.InspectPanel(v, "religion", null);
            Assert(!foundedPanel.Contains("1288/10", StringComparison.Ordinal) &&
                   foundedPanel.Contains("`1288` (Pantheon founded; founding threshold: 10)", StringComparison.Ordinal) &&
                   foundedPanel.Contains("YourStateRelBuilt=`10`, ReligionTotalBuilt=`11`, RegularBuildCap=`6`, YourPhysicalDistricts=`6`", StringComparison.Ordinal) &&
                   foundedPanel.Contains("Wonder Holy Sites", StringComparison.Ordinal) &&
                   foundedPanel.Contains("holy site cap `6`", StringComparison.Ordinal) &&
                   foundedPanel.Contains("HolySites=`11` (religion total)", StringComparison.Ordinal),
                $"Founded religion panel must avoid 1288/10 and cleanly reconcile 10 vs 11 vs 6 Holy Sites:\n{foundedPanel}");

            // Unfounded below threshold keeps 8/10; unfounded >= threshold shows met cleanly.
            var unfounded = BuildBaseEra1View();
            unfounded.Meta.BridgeVersion = "0.6.17";
            unfounded.Military.OwnArmies = new List<ArmyCompleteState>
            {
                new()
                {
                    ArmyGuid = 5002UL,
                    Units = Enumerable.Range(1, 3).Select(i => new UnitCompleteState { UnitGuid = (ulong)(6500 + i) }).ToList()
                }
            };
            unfounded.Economy.TotalCitiesPopulation = 5;
            unfounded.Economy.TotalArmiesPopulation = 3;
            unfounded.Religion.StateReligionIndex = -1;
            unfounded.Religion.FirstReligionPopulationThreshold = 10;
            string belowPanel = EnginePanelInspector.InspectPanel(unfounded, "religion", null);
            Assert(belowPanel.Contains("`8/10`", StringComparison.Ordinal),
                $"Unfounded below-threshold header should show 8/10:\n{belowPanel}");

            unfounded.Economy.TotalCitiesPopulation = 12;
            string metPanel = EnginePanelInspector.InspectPanel(unfounded, "religion", null);
            Assert(!metPanel.Contains("15/10", StringComparison.Ordinal) &&
                   metPanel.Contains("`15` (founding threshold met: 10)", StringComparison.Ordinal),
                $"Unfounded above-threshold header should not print 15/10:\n{metPanel}");
        });

        run("DeepR5C-7: Bridge source contracts & strict line caps (LateWarTelemetryPanels<=650, Minor<=975, all others<=980, zero LocalEmpire/EffectMapper)", () =>
        {
            string minorsSrc = V065Code("src/HumankindLLMBridge/Extractors/DiplomacyAndMinorExtractor.Minors.cs");
            string warDetailsSrc = V065Code("src/HumankindLLMBridge/Orders/WarDiplomacyDetails.cs");

            Assert(minorsSrc.Contains("entries.Sort(", StringComparison.Ordinal) &&
                   minorsSrc.Contains("entries[i].Rank = i + 1", StringComparison.Ordinal) &&
                   minorsSrc.Contains("hasEnactedTreaties", StringComparison.Ordinal) &&
                   minorsSrc.Contains("MinorPermission.AllowInvestment", StringComparison.Ordinal) &&
                   minorsSrc.Contains("MinorPermission.TradeResources", StringComparison.Ordinal) &&
                   minorsSrc.Contains("MinorPermission.RentArmy", StringComparison.Ordinal),
                "DiplomacyAndMinorExtractor.Minors.cs must sort KnownPatronLeaderboard descending with 1..N ranks and gate ActiveTreatyYields on enacted treaties/permissions.");

            Assert(warDetailsSrc.Contains("CleanMoraleLabel", StringComparison.Ordinal) &&
                   warDetailsSrc.Contains("TryReadEmbassyMoraleMultiplier", StringComparison.Ordinal),
                "WarDiplomacyDetails.cs must sanitize morale labels and populate MoraleDeltaMultiplierExact with embassy fallback.");

            string[] forbidden = { "LocalEmpire", "EffectMapper", "MinorPatronageSnapshot", "DiplomaticSnapshot", "DiplomaticCursorSnapshot" };
            foreach (var (name, src) in new[] { ("DiplomacyAndMinorExtractor.Minors.cs", minorsSrc), ("WarDiplomacyDetails.cs", warDetailsSrc) })
            {
                foreach (string tok in forbidden)
                    Assert(!src.Contains(tok, StringComparison.Ordinal), $"{name} must NEVER contain `{tok}`.");
            }

            (string Path, int MaxLines)[] owned =
            {
                ("src/HumankindArena.CliHost/Panels/LateWarTelemetryPanels.cs", 650),
                ("src/HumankindArena.CliHost/Panels/LateWarTelemetryPanels.Compact.cs", 980),
                ("src/HumankindLLMBridge/Orders/WarDiplomacyDetails.cs", 980),
                ("src/HumankindArena.CliHost/Panels/WarDiplomacyDetailPanels.cs", 980),
                ("src/HumankindLLMBridge/Extractors/DiplomacyAndMinorExtractor.Minors.cs", 980),
                ("src/HumankindArena.CliHost/Panels/MilitaryAndDiplomacyPanels.Minor.cs", 975),
                ("src/HumankindArena.CliHost/Panels/WondersAndDeedsPanels.cs", 980),
                ("src/HumankindArena.CliHost/Panels/ProgressionAndSocietyPanels.cs", 980),
                ("src/HumankindArena.CliHost/Panels/ResearchTreePanel.cs", 980),
                ("src/HumankindArena.CliHost/Panels/ReligionAndCivicsPanels.cs", 980),
                ("src/HumankindArena.Orchestrator/Tests/DeepRound05CCompactionMinorsReligionTests.cs", 980)
            };
            foreach (var (path, cap) in owned)
            {
                Assert(V065FileExists(path), $"Missing Round 5C file: {path}");
                int lines = V065LineCount(path);
                Assert(lines > 0 && lines <= cap, $"{path} has {lines} lines (cap {cap}).");
            }
        });
    }
}
