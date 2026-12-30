using System.Reflection;
using System.Text;
using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    internal static void RunCycle3CLateWarTests(Action<string, Action> Run)
    {
        Run("Cycle3C-1: LateWarTelemetryModels pure DTOs have strictly null zero-defaults across every property", () =>
        {
            Type[] dtoTypes =
            {
                typeof(LateWarTelemetryDto),
                typeof(EntityActiveStatusesDto),
                typeof(TerritoryAirPatrolDto),
                typeof(DistrictCombatDetailDto),
                typeof(ResourceAccessDetailDto),
                typeof(OwnAirInfrastructureDto),
                typeof(UnitAttritionDetailDto),
                typeof(ArmyStealthDetailDto),
                typeof(SettlementSurveillanceDto),
                typeof(StealthIntelSightingDto),
                typeof(AgentCapSummaryDto),
                typeof(DiplomaticLogEntryDto),
                typeof(BilateralWarExhaustionDto)
            };

            foreach (Type dtoType in dtoTypes)
            {
                object instance = Activator.CreateInstance(dtoType)!;
                foreach (PropertyInfo prop in dtoType.GetProperties(BindingFlags.Public | BindingFlags.Instance))
                {
                    object? val = prop.GetValue(instance);
                    Assert(val == null,
                        $"Pure DTO {dtoType.Name}.{prop.Name} must default strictly to null (got {val}).");
                }
            }
        });

        Run("Cycle3C-2: LateWarTelemetryPanels formats entity statuses (sanitized), air patrols (FoW unknown vs 0), air infrastructure, agent cap, and redacted stealth intel", () =>
        {
            var data = new LateWarTelemetryDto
            {
                ViewerEmpireIndex = 2,
                Turn = 185,
                SandboxFrame = 910,
                EmpireOccupiedCityTerritoryCountExact = 3m,
                OwnArmyStatuses = new List<EntityActiveStatusesDto>
                {
                    new()
                    {
                        EntityGuid = 5001UL,
                        EntityKind = "Army",
                        Statuses = new List<ActiveStatusDto>
                        {
                            new()
                            {
                                DefinitionName = "Status_Army_SpyHunted",
                                LocalizedName = "%RawUnresolvedKey",
                                CategoryName = "Negative",
                                RemainingTurns = 2,
                                InitialDuration = 4,
                                TurnWhenApplied = 183,
                                State = "Active"
                            }
                        }
                    }
                },
                OwnAirInfrastructure = new OwnAirInfrastructureDto
                {
                    AirFieldsInProgressCount = 0,
                    AirFieldsInProgressTileIndices = new List<int>(),
                    UseAirportResourceAccess = new List<ResourceAccessDetailDto>
                    {
                        new()
                        {
                            Resource = "StrategicOil",
                            ResourceDefinitionName = "Resource_StrategicOil",
                            MinimalLevelAccessExact = 2m,
                            OptimalLevelAccessExact = 2m
                        }
                    }
                },
                TerritoryAirPatrols = new List<TerritoryAirPatrolDto>
                {
                    new()
                    {
                        TerritoryIndex = 12,
                        PatrollingUnitCount = 3,
                        OwnPatrollingUnitGuids = new List<ulong> { 901UL, 902UL },
                        ForeignPatrollingUnitCount = 1
                    },
                    new()
                    {
                        TerritoryIndex = 14,
                        PatrollingUnitCount = null,
                        OwnPatrollingUnitGuids = new List<ulong> { 903UL },
                        ForeignPatrollingUnitCount = null
                    }
                },
                OwnAgentCap = new AgentCapSummaryDto
                {
                    AgentHardCap = 4m,
                    AgentCountingTowardHardCap = 2m,
                    OverallQueuedAgent = 0m,
                    StealthDetectionGlobalBonusExact = 1.5m,
                    BonusSciencePerIntelCollectExact = 50m,
                    BonusInfluencePerIntelCollectExact = null,
                    BonusLeveragePerBattleWinWithoutLossExact = 5m,
                    LeverageActionCostMultiplierExact = 0.85m
                },
                OwnStealthIntelSightings = new List<StealthIntelSightingDto>
                {
                    new() { TileIndex = 410, Column = 10, Row = 5, EmpireIndex = 1 },
                    new() { TileIndex = 415, Column = 15, Row = 5, EmpireIndex = null }
                }
            };

            var sbStatus = new StringBuilder();
            LateWarTelemetryPanels.AppendEntityStatuses(sbStatus, data, 5001UL);
            string statusText = sbStatus.ToString();
            Assert(statusText.Contains("Active Statuses", StringComparison.Ordinal) &&
                   statusText.Contains("Army `5001`", StringComparison.Ordinal) &&
                   statusText.Contains("2/4t", StringComparison.Ordinal) &&
                   !statusText.Contains("%RawUnresolvedKey", StringComparison.Ordinal),
                $"Status panel must sanitize raw localization keys and format durations. Got:\n{statusText}");

            var sbAir = new StringBuilder();
            LateWarTelemetryPanels.AppendAirPatrolsAndInfrastructure(sbAir, data);
            string airText = sbAir.ToString();
            Assert(airText.Contains("AirFieldsInProgress=`0`", StringComparison.Ordinal) &&
                   airText.Contains("min=2, opt=2", StringComparison.Ordinal) &&
                   airText.Contains("Terr#12: Total=`3`, OwnUnits=[901, 902], ForeignCount=`1`", StringComparison.Ordinal) &&
                   airText.Contains("Terr#14: Total=`unknown`, OwnUnits=[903], ForeignCount=`unknown`", StringComparison.Ordinal),
                $"Air panel must preserve native 0 and fog-hidden null as unknown. Got:\n{airText}");

            var sbIntel = new StringBuilder();
            LateWarTelemetryPanels.AppendStealthIntelAndSurveillance(sbIntel, data);
            string intelText = sbIntel.ToString();
            Assert(intelText.Contains("HardCap=`4`, Counted=`2`, Queued=`0`, GlobalStealthDetectBonus=`1.5`", StringComparison.Ordinal) &&
                   intelText.Contains("SciPerIntel=`50`, InfPerIntel=`unknown`, LevPerFlawlessBattleWin=`5`, LevActionCostMult=`0.85`", StringComparison.Ordinal) &&
                   intelText.Contains("Occupied City Territories (Empire)**: `3`", StringComparison.Ordinal) &&
                   intelText.Contains("(10,5) tile=`410` | Empire=`E1`", StringComparison.Ordinal) &&
                   intelText.Contains("(15,5) tile=`415` | Empire=`unknown`", StringComparison.Ordinal),
                $"Intel panel must render agent caps, occupied territories, and redacted unmet empire as unknown. Got:\n{intelText}");
        });

        Run("Cycle3C-3: LateWarTelemetryPanels formats unit attrition and army stealth preserving 0/false vs null", () =>
        {
            var data = new LateWarTelemetryDto
            {
                OwnArmyStealthDetails = new List<ArmyStealthDetailDto>
                {
                    new()
                    {
                        ArmyGuid = 7001UL,
                        UncoveredCauseFlags = "StealthValueDepleted",
                        IsWatchingCity = true,
                        IsDecoy = false,
                        IsTrespassingFatal = false,
                        SpyHuntedDamageRatioExact = 0.25m,
                        IsSpyHuntedFatal = null,

                        QueuedPathTileIndices = new List<int> { 101, 102, 103 }
                    }
                },
                OwnUnitAttritionDetails = new List<UnitAttritionDetailDto>
                {
                    new()
                    {
                        UnitGuid = 8001UL,
                        OwnerCollectionGuid = 7001UL,
                        HitpointsExact = 100m,
                        TrespassingDamageExact = 0m,
                        LostAtSeaDamageExact = null,
                        SpyHuntDamageExact = 0.25m,
                        MoneyOnDisbandExact = 45.5m,
                        IsStealthForBattle = false,
                        HealResourceAccess = new List<ResourceAccessDetailDto>
                        {
                            new() { Resource = "StrategicIron", MinimalLevelAccessExact = 1m, OptimalLevelAccessExact = 2m }
                        }
                    }
                }
            };

            var sb = new StringBuilder();
            LateWarTelemetryPanels.AppendUnitAttritionAndArmyStealth(sb, data, 7001UL);
            string text = sb.ToString();
            Assert(text.Contains("Uncovered=`StealthValueDepleted`", StringComparison.Ordinal) &&
                   text.Contains("WatchingCity=`true`, Decoy=`false`, TrespassFatal=`false`", StringComparison.Ordinal) &&
                   text.Contains("SpyHuntDmgRatio=`0.25`, SpyHuntFatal=`unknown`", StringComparison.Ordinal) &&
                   !text.Contains("TrackedBy=", StringComparison.Ordinal) &&
                   text.Contains("QueuedPathTiles=[101->102->103]", StringComparison.Ordinal) &&
                   text.Contains("Unit `8001`: HP=`100`, TrespassDmg=`0`, LostAtSeaDmg=`unknown`, SpyHuntDmg=`0.25`, DisbandMoney=`45.5`, StealthForBattle=`false`", StringComparison.Ordinal) &&
                   text.Contains("HealResources=`StrategicIron(min=1, opt=2)`", StringComparison.Ordinal),
                $"Unit attrition & army stealth panel mismatch. Got:\n{text}");
        });

        Run("Cycle3C-4: LateWarTelemetryPanels formats settlement crisis/surveillance and district combat/fortification details", () =>
        {
            var data = new LateWarTelemetryDto
            {
                OwnSettlementSurveillance = new List<SettlementSurveillanceDto>
                {
                    new()
                    {
                        SettlementGuid = 3001UL,
                        IsManipulated = true,

                        CrisisActive = true,
                        CrisisTurnsBeforeNextMigration = 2,
                        CrisisMinorEmpireIndex = 6,
                        MilitiaSizeMultiplierExact = 1.25m,
                        MilitiaVeterancyLevel = 2m,
                        StealthDetectionFactorBonusExact = 0.5m,
                        OccupiedCityTerritoryCount = null
                    }
                },
                DistrictCombatDetails = new List<DistrictCombatDetailDto>
                {
                    new()
                    {
                        SettlementGuid = 3001UL,
                        DistrictGuid = 3101UL,
                        TileIndex = 220,
                        FortificationHealthRatioExact = 0.75m,
                        FortificationBonusExact = 6m,
                        AntiAirCombatStrengthExact = 48m,
                        BombardmentDamageMultiplierExact = 0.5m,
                        HasTrainStation = true,
                        AllowsShipping = false,
                        IsHolySite = true,
                        IsOwnedByViewer = true
                    },
                    new()
                    {
                        SettlementGuid = 9999UL,
                        DistrictGuid = 9101UL,
                        TileIndex = 330,
                        FortificationHealthRatioExact = null,
                        FortificationBonusExact = 4m,
                        AntiAirCombatStrengthExact = null,
                        BombardmentDamageMultiplierExact = null,
                        HasTrainStation = false,
                        AllowsShipping = true,
                        IsHolySite = false,
                        IsOwnedByViewer = false
                    }
                }
            };

            var sbOwn = new StringBuilder();
            LateWarTelemetryPanels.AppendSettlementCrisisAndFortification(sbOwn, data, 3001UL);
            string ownText = sbOwn.ToString();
            Assert(ownText.Contains("Manipulated=`true`, CrisisActive=`true`, NextMigration=`2t`, CrisisMinor=`E6`", StringComparison.Ordinal) &&
                   ownText.Contains("MilitiaSizeMult=`1.25`, MilitiaVeterancy=`2`, StealthDetectBonus=`0.5`", StringComparison.Ordinal) &&
                   ownText.Contains("District `3101` @ tile=`220` (Own=`true`): FortHP=`0.75`, FortBonus=`6`, AntiAir=`48`, BombardMult=`0.5`, Rail=`true`, Shipping=`false`, HolySite=`true`", StringComparison.Ordinal) &&
                   !ownText.Contains("9101", StringComparison.Ordinal),
                $"Settlement crisis & fortification panel mismatch. Got:\n{ownText}");

            var sbForeign = new StringBuilder();
            LateWarTelemetryPanels.AppendSettlementCrisisAndFortification(sbForeign, data, 9999UL);
            string foreignText = sbForeign.ToString();
            Assert(foreignText.Contains("District `9101` @ tile=`330` (Own=`false`): FortHP=`unknown`, FortBonus=`4`, AntiAir=`unknown`, BombardMult=`unknown`, Rail=`false`, Shipping=`true`, HolySite=`false`", StringComparison.Ordinal),
                $"Foreign visible district panel must show exact visible fields and unknown for nulls. Got:\n{foreignText}");
        });

        Run("Cycle3C-5: LateWarTelemetryPanels formats bilateral war exhaustion and chronological diplomatic logs (including negative timeout and redacted initiator)", () =>
        {
            var data = new LateWarTelemetryDto
            {
                DiplomaticExhaustionAndLogs = new List<BilateralWarExhaustionDto>
                {
                    new()
                    {
                        OtherEmpireIndex = 1,
                        NumberOfTurnsBeforeCanProposeAgain = -3,
                        AllOutWarTurnsAtZeroWarSupport = 4,
                        AllOutWarWhitePeaceRefusedCount = 1,
                        AllOutWarSurrenderRefusedCount = 0,
                        AllOutWarTurnsWithoutMoral = 5,
                        AllOutWarOtherTurnsWithoutMoral = 2,
                        AllOutWarMoralPenaltyExact = -6m,
                        AllOutWarStabilityPenaltyMultiplierExact = 1.5m,
                        WarScoreGlobalMultiplierExact = 1.2m,
                        RecentLogEntries = new List<DiplomaticLogEntryDto>
                        {
                            new()
                            {
                                TurnNumber = 180,
                                InitiatorEmpireIndex = 2,
                                LogEntryType = "DiplomaticTransaction",
                                InfluenceType = "None",
                                DiplomaticParameter = 10,
                                DiplomaticParameterName = "DeclareFormalWar",
                                SecondaryParameter = 0,
                                InitiatorMoralDeltaExact = -10m,
                                OtherMoralDeltaExact = 15m
                            },
                            new()
                            {
                                TurnNumber = 184,
                                InitiatorEmpireIndex = null,
                                LogEntryType = "InfluenceEvent",
                                InfluenceType = "BattleWon",
                                DiplomaticParameter = null,
                                DiplomaticParameterName = null,
                                SecondaryParameter = null,
                                InitiatorMoralDeltaExact = 5m,
                                OtherMoralDeltaExact = -5m
                            }
                        }
                    }
                }
            };

            var sb = new StringBuilder();
            LateWarTelemetryPanels.AppendDiplomaticExhaustionAndLogs(sb, data, 1);
            string text = sb.ToString();
            Assert(text.Contains("TurnsBeforeCanProposeAgain=`-3`, OwnWarScoreGlobalMult=`1.2`", StringComparison.Ordinal) &&
                   text.Contains("ZeroWSTurns=`4`, WhitePeaceRefused=`1`, SurrenderRefused=`0`, OwnNoMoralTurns=`5`, OtherNoMoralTurns=`2`, MoralPenalty=`-6`, StabilityPenaltyMult=`1.5`", StringComparison.Ordinal) &&
                   text.Contains("T180 E2: `DiplomaticTransaction`(`DeclareFormalWar`) MoralDelta=[Init=`-10`, Other=`+15`]", StringComparison.Ordinal) &&
                   text.Contains("T184 unknown: `InfluenceEvent`(`BattleWon`) MoralDelta=[Init=`+5`, Other=`-5`]", StringComparison.Ordinal),
                $"Diplomatic exhaustion & logs panel mismatch. Got:\n{text}");

            // Unmatched partner emits nothing.
            var sbEmpty = new StringBuilder();
            LateWarTelemetryPanels.AppendDiplomaticExhaustionAndLogs(sbEmpty, data, 3);
            Assert(sbEmpty.Length == 0, "Unmatched partner must not fabricate diplomacy exhaustion output.");
        });

        Run("Cycle3C-6: Source hygiene, FoW/seat-isolation guards, and modularity line ceilings across all Cycle 3C files", () =>
        {
            (string Path, int MaxLines)[] ownedFiles =
            {
                ("src/HumankindArena.Contracts/LateWarTelemetryModels.cs", 850),
                ("src/HumankindLLMBridge/Extractors/LateWarTelemetryExtractor.cs", 800),
                ("src/HumankindLLMBridge/Extractors/LateWarTelemetryExtractor.Diplomacy.cs", 800),
                ("src/HumankindArena.CliHost/Panels/LateWarTelemetryPanels.cs", 650),
                ("src/HumankindArena.Orchestrator/Tests/Cycle3CLateWarTests.cs", 450)
            };

            foreach (var (path, maxLines) in ownedFiles)
            {
                Assert(V065FileExists(path), $"Cycle 3C file must exist: {path}");
                int lines = V065LineCount(path);
                Assert(lines > 0 && lines <= maxLines,
                    $"Cycle 3C file {path} has {lines} lines (ceiling {maxLines}).");
            }

            string mainExt = V065Code("src/HumankindLLMBridge/Extractors/LateWarTelemetryExtractor.cs");
            string dipExt = V065Code("src/HumankindLLMBridge/Extractors/LateWarTelemetryExtractor.Diplomacy.cs");
            string bothExt = mainExt + "\n" + dipExt;

            string[] forbiddenInExtractors =
            {
                "LocalEmpire",
                "EffectMapper",
                "DefinitionInspector",
                "DefinitionEffectCache",
                "inspect_definition",
                "AllSettlementsWindowSnapshot",
                "ReligionUISnapshot",
                "DiplomaticSnapshot",
                "SettlementCursorSnapshot",
                "ArmyCursorSnapshot",
                "DiplomaticCursorSnapshot",
                "MinorPatronageSnapshot",
                "TechnologyScreenSnapshot",
                "CivilizationEvolutionsScreenSnapshot",
                "ArtificialWondersSnapshot",
                "OtherAmbassy"
            };
            foreach (string token in forbiddenInExtractors)
            {
                Assert(!bothExt.Contains(token, StringComparison.Ordinal),
                    $"LateWarTelemetryExtractor* must never reference `{token}`.");
            }

            Assert(mainExt.Contains("using Math = System.Math;", StringComparison.Ordinal) &&
                   dipExt.Contains("using Math = System.Math;", StringComparison.Ordinal),
                "Both Bridge extractor files must alias `using Math = System.Math;`.");

            Assert(mainExt.Contains("PoolAllocationIndex !=", StringComparison.Ordinal) &&
                   mainExt.Contains("IsPositionExploredFor", StringComparison.Ordinal) &&
                   mainExt.Contains("IsPositionVisibleFor", StringComparison.Ordinal) &&
                   mainExt.Contains("DiplomaticViewerRules.BoundContact", StringComparison.Ordinal) &&
                   dipExt.Contains("DiplomaticViewerRules.BoundContact", StringComparison.Ordinal) &&
                   dipExt.Contains("VerifyBilateralRelationPair", StringComparison.Ordinal) &&
                   dipExt.Contains("VerifyViewerAmbassy", StringComparison.Ordinal),
                "Extractors must enforce pool-slot, FoW, met-empire BoundContact, and bilateral pair verification.");
        });
    }
}
