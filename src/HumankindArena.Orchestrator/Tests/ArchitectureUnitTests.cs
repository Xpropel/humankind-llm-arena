using System.Text.Json;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

/// <summary>
/// Deterministic offline unit test suite verifying MandatoryDecisionService single-source-of-truth,
/// Round-10 soft-gate degradation, ActionAvailabilityEvaluator tool predicates, EmpireStrategicMemoryStore
/// soft caps &amp; chronicle deduplication, TurnPromptAssembler L1-L4 numbering &amp; arithmetic consistency,
/// UnrecoverableRejections tracking, and TurnToolCatalog schema compactness.
/// </summary>
public static partial class ArchitectureUnitTests
{
    private static readonly Lazy<string> TestCheckout = new(() =>
    {
        // A staged build can coexist with an older installation. The executable
        // and its manuals/source tests must come from the same checkout.
        for (var dir=new DirectoryInfo(AppContext.BaseDirectory);dir!=null;dir=dir.Parent)
            if (File.Exists(Path.Combine(dir.FullName,"HumankindLLMArena.sln")) &&
                Directory.Exists(Path.Combine(dir.FullName,"src")) && Directory.Exists(Path.Combine(dir.FullName,"manuals")))
                return dir.FullName;
        throw new DirectoryNotFoundException("Run unit-test from a build inside its source checkout.");
    });

    private static string TestProjectRoot => TestCheckout.Value;

    public static int RunAll()
    {
        Console.WriteLine($"Test checkout {TestProjectRoot}");
        int passed = 0;
        var failures = new List<string>();

        void Run(string name, Action test)
        {
            try
            {
                test();
                passed++;
                Console.WriteLine($"  [PASS] {name}");
            }
            catch (Exception ex)
            {
                failures.Add($"{name}: {ex.Message}");
                Console.WriteLine($"  [FAIL] {name} -> {ex.Message}\n{ex.StackTrace}");
            }
        }

        Console.WriteLine("=== RUNNING ARCHITECTURE & GATEKEEPER UNIT TESTS ===");

        RunCoreArchitectureTests(Run);
        RunGameplayAndParityTests(Run);
        RunV050AndPatrolRegressionTests(Run);
        RunPatrolV051Tests(Run);
        RunBatch1BridgeSafetyTests(Run);
        RunBatch2BattleSiegeEndGameTests(Run);
        RunBatch2LegalityEconomyTests(Run);
        RunBatch2WondersFairnessE2ETests(Run);
        RunBatch3DefinitionInspectTests(Run);
        RunBatch3SpawnAndCultureTests(Run);
        RunBatch3PromptBudgetTests(Run);
        RunBatch3HygieneTests(Run);
        RunArchitectureHygieneTests(Run);
        RunV065P0Tests(Run);
        RunV065P1Tests(Run);
        RunV065P2Tests(Run);
        RunV065HygieneTests(Run);
        RunV065HotfixTests(Run);
        RunV067BridgeContractTests(Run);
        RunV067OrchestratorContractTests(Run);
        RunV067CliHardlockTests(Run);
        RunV068RegressionTests(Run);
        RunV069RegressionTests(Run);
        RunV069PatrolTests(Run);
        RunV069PatrolTestsPart2(Run);
        RunV069PatrolTestsPart3(Run);
        RunPlayerViewBoundaryTests(Run);
        Run("Map player-view parity", MapParityTests.Run);
        RunQueueTimingAndEndGameTests(Run);
        RunDefinitionViewerParityTests(Run);
        RunDemandVisibilityTests(Run);
        RunDiplomacyParityTests(Run);
        RunDiplomaticViewerParityTests(Run);
        RunExtractParityTests(Run);
        RunMapVisibilityTests(Run);
        RunPreviewParityTests(Run);
        RunLivePlayerAuditTests(Run);
        RunSnapshotLifetimeTests(Run);
        RunAffinityChoiceTests(Run);
        RunNeolithicProgressTests(Run);
        RunGrievanceLiveTests(Run);
        RunClaimObservation310Tests(Run);
        RunExactUnitInspectionTests(Run);
        RunSettlementAdminLiveTests(Run);
        RunTradeLiveTests(Run);
        RunPlayerFreshnessTests(Run);
        RunRouteReadHistory316Tests(Run);
        PlayerReader310Tests.Register(Run);
        OpeningPayload313Tests.Register(Run);
        RunObserverMemory314Tests(Run);
        RunSnapshotTileCoverage315Tests(Run);
        RunCampScope315Tests(Run);
        RunSocietyLiveStateTests(Run);
        RunSettlementLiveMeasureTests(Run);
        RunDynamicArmyInputsTests(Run);
        RunLiveEffectTests(Run);
        RunLiveBattleInterfaceTests(Run);
        RunDynamicMapInputTests(Run);
        RunPlayerPanelTests(Run);
        RunGiftEntityInterfaceTests(Run);
        RunTradeNetworkTests(Run);
        RunSettlementInputsTests(Run);
        RunMilitaryRosterCoverageTests(Run);
        RunPlayerEventDataTests(Run);
        RunResearchInterfaceTests(Run);
        RunDefinitionQueueParityTests(Run);
        RunMapRouteObservationTests(Run);
        RunProposalParityTests(Run);
        RunLiveBoundaryRegressionTests(Run);
        RunDynamicEconomyTests(Run);
        RunDynamicMilitaryTests(Run);
        RunTacticalPlayerTests(Run);
        RunFieldOperationTests(Run);
        RunScenarioAndProtocolTests(Run);
        RunProviderTransport17Tests(Run);
        RunBattleBudget17Tests(Run);
        RunMemoryEvents17Tests(Run);
        RunArmyCursor17Tests(Run);
        RunArmyCursorDiplomacyTests(Run);
        RunMobilization17Tests(Run);
        RunWarDiplomacyReaudit17Tests(Run);
        RunLedger17Tests(Run);
        RunTacticalReceipt17Tests(Run);
        RunEndRoundReport318Tests(Run);
        RunResearchPaths17Tests(Run);
        RunCultureReceipts17Tests(Run);
        RunMilitaryPreviewReceipt17Tests(Run);
        RunMapIdentity17Tests(Run);
        RunPlacementRefresh17Tests(Run);
        RunMapCityComponents296Tests(Run);
        RunPreviewOwner17Tests(Run);
        RunEnemyRouteParity277Tests(Run);
        RunResourceBinding17Tests(Run);
        RunDiplomacyIdentity17Tests(Run);
        RunQueueIdentity17Tests(Run);
        RunVisibilitySettings17Tests(Run);
        RunNationalProject17Tests(Run);
        RunConsulatePanel17Tests(Run);
        RunBattleVisibility17Tests(Run);
        RunBuyoutReceipt17Tests(Run);
        RunDisbandReceipt17Tests(Run);
        RunResearchFrame17Tests(Run);
        RunScienceVisibility17Tests(Run);
        RunDeedVisibility17Tests(Run);
        RunSpectatorBattle17Tests(Run);
        RunEmpireControl17Tests(Run);
        RunDispatchWindow17Tests(Run);
        RunCityOwnershipWait311Tests(Run);
        RunWorkerOwnershipWait318Tests(Run);
        RunWorkerAvailability318Tests(Run);
        RunR288RouteDispatchTests(Run);
        RunOrderObservation17Tests(Run);
        RunNativeJourneyTests(Run);
        RunResearchScenarioTests(Run);
        RunHandoffRegressionTests(Run);
        RunCityReceiptTests(Run);
        RunCatalogQuoteTests(Run);
        RunExactSelectionTests(Run);
        RunLiveOrderIntentTests(Run);
        RunMinorArmyOrderTests(Run);
        RunTerritoryOrderTests(Run);
        RunBilateralOrderTests(Run);
        HeldDecisionRouteTests(Run);
        RunHeldFreshInputTests(Run);
        HeldPermitTests(Run);
        HeldDecisionHistoryTests(Run);
        RunHeldRosterTests(Run);
        RunCongressTests(Run);
        RunInvestmentTests(Run);
        RunOccupationAndDemandTests(Run);
        RunConsulateTests(Run);
        RunOrderReceiptTests(Run);
        RunEngagementContradictions318Tests(Run);
        RunNegotiationTests(Run);
        RunDynamicDiplomacyTests(Run);
        RunPureSociety17Tests(Run);
        RunPureCity17Tests(Run);
        RunExplicitQueue17Tests(Run);
        RunPlacementBattle297Tests(Run);
        RunPureMap17Tests(Run);
        RunPureRunner17Tests(Run);
        RunHandoffSelection17Tests(Run);
        RunExactInvestor17Tests(Run);
        RunNativeMovement17Tests(Run);
        RunSeatDiagnostic17Tests(Run);
        RunCityReaudit17Tests(Run);
        RunMilitaryReaudit17Tests(Run);
        RunSocietyReaudit17Tests(Run);
        RunBoundaryReaudit17Tests(Run);
        RunReviewedDiplomacy17Tests(Run);
        RunLiveSocietyRulesTests(Run);
        RunEntityRename17Tests(Run);
        RunWarDiplomacyDetails17Tests(Run);
        RunPureForwarding17Tests(Run);
        RunCycle1PureForwardingTests(Run);
        RunCycle2FixesTests(Run);
        RunCycle3APurityAndFixesTests(Run);
        RunCycle3BMatchRulesTests(Run);
        RunCycle3CLateWarTests(Run);
        RunCycle3DLateSocietyTests(Run);
        RunCycle3EPureForwardingTests(Run);
        RunCycle4AMatchRulesPolishTests(Run);
        RunCycle4BLiveTelemetryFixesTests(Run);
        RunCycle4CPanelsAndMarkupTests(Run);
        RunCycle5AMatchRulesCacheAndCleanTests(Run);
        RunCycle5BPropertyAndStatusTests(Run);
        RunCycle6RealPanelPolishTests(Run);
        RunDeepRound01AirStealthDistrictTests(Run);
        RunDeepRound02SurrenderCongressTests(Run);
        RunDeepRound03PropertyFortificationTests(Run);
        RunDeepRound04LocksAndVerificationTests(Run);
        RunDeepRound02APropertyMapperTests(Run);
        RunDeepRound02BSelectorsAndCompactPanelsTests(Run);
        RunDeepRound02CEconomyCitiesPolishTests(Run);
        RunDeepRound02DInspectDefinitionTests(Run);
        RunDeepRound03ACombatBattleNuclearTests(Run);
        RunDeepRound03BDiplomacyWarGraphTests(Run);
        RunDeepRound03CTradeRoadsEconomicsTests(Run);
        RunDeepRound03DDistrictOverbuildAndPolishTests(Run);
        RunDeepRound04ALiveBugFixesTests(Run);
        RunDeepRound04BWondersCityDepositsTests(Run);
        RunDeepRound04CTechSocietyGrievancesTests(Run);
        RunDeepRound04DMinorsConsulateWarSupportTests(Run);
        RunDeepRound05ATests(Run);
        RunDeepRound05BTests(Run);
        RunDeepRound05CTests(Run);
        RunDeepRound05DTests(Run);
        RunDeepRound06ATests(Run);
        RunDeepRound06BTests(Run);
        RunDeepRound06CTests(Run);
        RunDeepRound06DTests(Run);
        RunDeepRound07ATests(Run);
        RunDeepRound07BTests(Run);
        RunDeepRound07CTests(Run);
        RunDeepRound07DTests(Run);
        RunDeepRound08ATests(Run);
        RunDeepRound08BTests(Run);
        RunDeepRound08CTests(Run);
        RunDeepRound08DTests(Run);
        RunDeepRound09ATests(Run);
        RunDeepRound09BTests(Run);
        RunDeepRound09CTests(Run);
        RunDeepRound09DTests(Run);
        DeepRound10ANativeBattleAreaAndStabilityCrisisTests.Run(Run);
        DeepRound10BEffectHygieneAndCatalogMarkupTests.Run(Run);
        DeepRound10CMilitaryOverviewAndAirBudgetTests.Run(Run);
        DeepRound10DTabsEconomyLuxuriesAndFormulasTests.Run(Run);
        DeepRound11ABattleTerrainSiegeAndStrikeFixesTests.Run(Run);
        DeepRound11BMilitaryBloatPatrolsStealthAndRoundhouseTests.Run(Run);
        DeepRound11CCitiesFoodMathFortCollapseAndPollutionTests.Run(Run);
        DeepRound11DLuxurySupremacyPollutionAndResearch92Tests.Run(Run);
        DeepRound12AEconomyBankruptcyUpkeepAndManufactoryTests.Run(Run);
        DeepRound12BCityCollapseOverbuildPollutionAndDepositEtaTests.Run(Run);
        DeepRound12CBuyoutCandidatesAndWorkforceYieldTests.Run(Run);
        DeepRound12DRound11ResidualBattlePatrolStealthStrikeTests.Run(Run);
        DeepRound13AWarSupportSurrenderVassalsTests.Run(Run);
        DeepRound13BExpansionLeverageGrievanceCostsTests.Run(Run);
        DeepRound13CCongressSphereNegotiationDemandsTests.Run(Run);
        DeepRound13DIndependentPeoplesRebelsTests.Run(Run);
        DeepRound14AEconomyCompactionDiplomacyMinorsHexTests.Run(Run);
        DeepRound14BWondersProgressFameAndDeedsLocalizationTests.Run(Run);
        DeepRound14CCivicsRealEffectsAndReligionTenetClarityTests.Run(Run);
        DeepRound14DCulturesNotificationsFormulasAndTendencyTests.Run(Run);
        DeepRound15ANationalProjectsAndSatelliteFixTests.Run(Run);
        DeepRound15BEndgameProximityVassalsAndPinnedFleetTests.Run(Run);
        DeepRound15CEconomyReconciliationRulesAndClimateTests.Run(Run);
        DeepRound15DWondersDedupSimPathsOutpostsAndWrapTests.Run(Run);
        DeepRound16AEmpireInfoParityAndTerritoryTagsTests.Run(Run);
        DeepRound16BEconomyBreakdownAndResourceTotalsTests.Run(Run);
        DeepRound16CUnrenderedDtoSurfacesTests.Run(Run);
        DeepRound16DDeadFieldAndMagicTableHygieneTests.Run(Run);
        DeepRound17ABridgeConcurrencyAndCacheTests.Run(Run);
        DeepRound17BStateDiffVerifierCoverageTests.Run(Run);
        DeepRound17CExecutionTimeoutAndCacheTests.Run(Run);
        DeepRound17DR16ResidualPanelGapsTests.Run(Run);
        DeepRound18ABattleTargetsAndMarkupTests.Run(Run);
        DeepRound18BEffectHumanizerAndLabelsTests.Run(Run);
        DeepRound18CNativePreviewAndWarScoreTests.Run(Run);
        DeepRound18DZeroHardcodingPurge3Tests.Run(Run);
        DeepRound19ATacticalPanelMinorLabelsTests.Run(Run);
        DeepRound19BHumanizeSimTagGameEffectsTests.Run(Run);
        DeepRound19CResourceInspectBothTypesHintTests.Run(Run);
        DeepRound19DTerritoryNamesInHexAndRosterTests.Run(Run);
        DeepRound20ARansackOwnerAndEmptyDistTests.Run(Run);
        DeepRound20BMapHexDistrictLocalizationTests.Run(Run);
        DeepRound20CUnclaimedAdminCenterSentinelTests.Run(Run);
        DeepRound20DResidualCivicSimTagsTests.Run(Run);
        RunCityPurchasePages20Tests(Run);
        RunDirectRepeatablePurchase313Tests(Run);
        RunConnectionOnlyTests(Run);
        RunBattlePin20Tests(Run);
        RunEraSelection20Tests(Run);
        RunCityInput20Tests(Run);
        RunWonderClaim20Tests(Run);
        RunExplorationState20Tests(Run);
        RunFinalExploreChangeTests(Run);
        RunMapPingTests(Run);
        TrialBoundaryPauseTests(Run);
        RunResourceSelectorTests(Run);
        RunOpeningProjectEvidenceTests(Run);
        ControlAudit19Tests(Run);
        NegotiationRef19Tests(Run);
        NativeCounters19Tests(Run);
        TerminalResult19Tests(Run);
        NativeNotification19Tests(Run);
        ToolJournal19Tests(Run);
        Audit18ProjectForwarding(Run);
        RunHolySitePlayerTests(Run);
        RunSpawnReceiptTests(Run);
        Audit18SiegeDispatch(Run);
        Audit18DepositTests(Run);
        Audit18OptionTests(Run);
        Audit18Visibility(Run);
        ReligionPopulation20Tests.Run(Run);
        PartialContactFairness20Tests.Run(Run);
        TradeDelivery20Tests.Run(Run);
        TelemetryAtomicity20Tests.Run(Run);
        TacticalFastCapture20Tests.Run(Run);
        GiftAndDemilitarize20Tests.Run(Run);
        StealthAndFieldOps20Tests.Run(Run);
        ZeroHardcodingPurge4Tests.Run(Run);
        StrikeAndBattleWait20Tests.Run(Run);
        ZeroRenderL1Accuracy20Tests.Run(Run);
        ThirdPartyBattleContender20Tests.Run(Run);
        WakeUpBattleAck20Tests.Run(Run);
        CitiesBuyoutAndDistrictL1Tests.Run(Run);
        SettlementAndExpansionL1Tests.Run(Run);
        NonLethalTacticalImpact20Tests.Run(Run);
        DiplomacyAndMinorL1Tests.Run(Run);
        Round08SocietyL1Tests.RunAll(Run, Assert);
        Round08MetaEraL1Tests.RunAll(Run, Assert);
        Round09MapTransitDepositsL1Tests.RunAll(Run, Assert);
        Round09LateWarAndPollutionL1Tests.RunAll(Run, Assert);
        Round10PlacementContention20Tests.RunAll(Run, Assert);
        Round11MilitaryL1Tests.RunAll(Run, Assert);
        Round11EndGameAndBarrierL1Tests.RunAll(Run, Assert);
        Round12FieldOpsAndPollingTests.RunAll(Run, Assert);
        Round12BlockersAndNotifyL1Tests.RunAll(Run, Assert);
        Round13CityPromptDietTests.RunAll(Run, Assert);
        Round13TacticalAndWakeUpDietTests.RunAll(Run, Assert);
        Round14PromptAndSchemaDietTests.RunAll(Run, Assert);
        Round14ContinuationCompactionTests.RunAll(Run, Assert);
        Round15NativeParityTests.Register(Run, Assert);
        Round15CliAndPathsTests.Register(Run, Assert);
        Round16LateWarFixesTests.Register(Run, Assert);
        Round17TacticalParity20Tests.Run(Run);
        Round17ReleaseAndPlacement20Tests.Register(Run, Assert);
        Round18BuyoutTechReligion20Tests.Run(Run);
        Round18TradeAndMinor20Tests.Register(Run, Assert);
        Round18FairnessGiftsPlatform20Tests.Register(Run);
        Round19WarBattleLifecycle20Tests.Run(Run);
        Round19ConcurrencyPlatform20Tests.Register(Run);
        Round19FairnessAndNotifications20Tests.Register(Run);
        Round20PollutionEffectsAndHardcoding20Tests.Register(Run);
        Round20MilitaryStealthAndReceipts20Tests.Run(Run);
        Round20FairnessEventsPrompt20Tests.Register(Run);
        Round20Block1ReconcilerTests.Register(Run);
        Round21MilitarySecurityAndCare20Tests.Run(Run);
        Round21EffectsPlacementAndPurity20Tests.Register(Run);
        Round21FairnessDiagnosticsPlatform20Tests.Register(Run);
        Round22BridgeSecurityConcurrency20Tests.Run(Run);
        Round22UxCompactionAndStability20Tests.Register(Run);
        Round22PlatformWebAndTrials20Tests.Register(Run);
        Round23BridgeContractsPlayerScope20Tests.Run(Run);
        Round23CliHostLegacyPurgeAndEra6Ux20Tests.Register(Run);
        Round23OrchestratorActionsAndPlatform20Tests.Register(Run);
        Round24BridgeSecurityConcurrencyL120Tests.Run(Run);
        Round24CliHostRulesPromptsAndUx20Tests.Run(Run);
        Round24OrchestratorWebAndPlatform20Tests.Register(Run);
        Round25BridgeSyncSecurity20Tests.Run(Run);
        Round25CliHostLegacyFixAndPanels20Tests.Run(Run);
        Round25OrchestratorPlatformSecurity20Tests.Register(Run);
        Round26BridgeSyncRpnAndQuarters20Tests.Run(Run);
        Round26CliHostDeepSeekUxAndManuals20Tests.Run(Run);
        Round26OrchestratorPlatformAndSecurity20Tests.Register(Run);
        Round27BridgeConcurrencyAndNativeData20Tests.Run(Run);
        Round27CliHostDeepSeekUxAndHygiene20Tests.Run(Run);
        Round27OrchestratorAndPlatform20Tests.Register(Run);
        Round28BridgeSecurityConcurrencyAndScope20Tests.Register(Run);
        Round28CliHostStabilityAirAndPrompt20Tests.Register(Run);
        Round28OrchestratorAndPlatform20Tests.Register(Run);
        Round29BridgeFoWStealthConcurrencyAndParity20Tests.Register(Run);
        Round29CliHostStabilityNotificationsMemory20Tests.Register(Run);
        Round29OrchestratorAndPlatform20Tests.Register(Run);
        Round30BridgePlacementAirSecurity20Tests.Register(Run);
        Round30CliHostTacticalMilitiaAndUx20Tests.Register(Run);
        Round30OrchestratorAndPlatform20Tests.Register(Run);
        Takeover31PanelTests.Register(Run);
        Takeover31NativeTests.Register(Run);
        Takeover32PlayerTrialTests.Register(Run);
        Takeover33DataIntegrityTests.Register(Run);
        RunTakeover33FairnessTests(Run);
        RegisterTakeover34NotificationRouteTests(Run, Assert);
        RunTakeover34RouteGapTests(Run);
        RunTakeover34AuditSafetyTests(Run);
        RunR38ScenarioUnknownGateTests(Run);
        RunTakeover38LateWarForwardingTests(Run);
        RunTakeover39DlcGateTests(Run);
        RunTakeover40ObserverIsolationTests(Run);
        RunTakeover40DefaultValueTests(Run);
        RunTakeover42NoInferredReceiptTests(Run);
        RunTakeover43NoManualDefaultsTests(Run);
        R45FailClosedToolTests.Register(Run);
        R45LobbyChoicesGuardTests.Register(Run);
        R46ModelWireAndHighCapacityBudgetTests.Register(Run);
        R47DynamicActionSchemaTests.Register(Run);
        RunR47MilitaryDynamicSchemaTests(Run);
        RunR48AtomicReceiptLedgerTests(Run);
        Run("EmpirePreviews17: all 19 native empire/city/society/units/resources preview selectors, FoW guards and formatters", EmpirePreviews17Tests.RunAll);
        Run("CombatPreviews17: all 18 native combat/air/stealth/raiding/espionage/cut-forest preview selectors, FoW guards and formatters", CombatPreviews17Tests.RunAll);
        RunR50BattleLaunchAssaultProofTests(Run);
        R50PropertyBreakdownProofTests.Register(Run);
        RunR50GiftProtocolIlResolutionTests(Run);
        RunR51MilitaryAndStealthRequestWiringTests(Run);
        R52EconomySocietyDiplomacyRequestWiringTests.Register(Run);
        RunR53RouteProofMatrixCompletenessTests(Run);
        RunMR02MilitaryP0FixesTests(Run);
        MR02ManualsAndCityCatalogTests.Run(Run);
        MR02PurityBudgetAndDiffTests.Register(Run);
        RunMR03MilitaryAndSessionSplitTests(Run);
        HumankindArena.Orchestrator.Tests.MR03LiveRulesAndSevenRequestsTests.Register(Run);
        MR03PurityMatrixAndGiftCapTests.Register(Run);
        MR04BattleAckShimAndTradeTheftTests.Register(Run);
        HumankindArena.Orchestrator.Tests.MR04ResearchTreeAndExtraPreviewErrorsTests.Register(Run);
        MR04MatrixUiOrdersAndPurityTests.Register(Run);
        MR05DynamicMilitarySchemaTests.Register(Run);
        MR05DynamicEconomyDiplomacySchemaTests.Register(Run);
        MR05SingleSourceEnumsAndManualsTests.Register(Run);
        MR06FallbackAuditAndBridgeMilTests.Register(Run);
        MR06OrchestratorMilFallbackTests.Register(Run);
        MR06CliHostMilFallbackAndAirLinesTests.Register(Run);
        MR07AckStatsFallbackGateAndBridgeTests.Register(Run);
        MR07OrchestratorEcoFallbackAndSplitTests.Register(Run);
        MR07CliHostWebDashboardAndObserverTests.Register(Run);
        MR08WarSurrenderBridgeTests.Register(Run);
        MR08SurrenderCliAndDiagnosticsTests.Register(Run);
        MR08WarAndSurrenderTests.Register(Run);
        MR09TacticalCombatBridgeTests.Register(Run);
        MR09TacticalPanelsAndExplainabilityTests.Register(Run);
        MR09TacticalManualsAndCurvesTests.Register(Run);
        MR10BattleAckToggleAndResetTests.Register(Run);
        MR10BattleReplayAndUxPolishTests.Register(Run);
        MR10ManualBattleClosedLoopTests.Register(Run);
        MR11SiegeAndResultAckGateTests.Register(Run);
        MR11SiegePanelsAndEvidenceTests.Register(Run);
        MR11SiegeManualsAndWatchTests.Register(Run);
        MR12OccupationAndBridgeCatchTests.Register(Run);
        MR12OccupationPanelsAndPreflightsTests.Register(Run);
        MR12OccupationLiberateRansackTests.Register(Run);
        MR13NavalAndBridgeCatchTests.Register(Run);
        MR13NavalPanelsAndFatigueTagTests.Register(Run);
        MR13NavalAndCoastalSiegeTests.Register(Run);
        MR14AirTheftAndPurityTests.Register(Run);
        MR14AirPanelsAndToolHintsTests.Register(Run);
        MR14AirManualsAndScenariosTests.Register(Run);
        MR15BridgeDlc6NuclearAndPurityTests.Register(Run);
        MR15SchemaDlc6WatchAndUxTests.Register(Run);
        MR15ManualsStealthAndScenariosTests.Register(Run);
        MR16MegacitiesToctouAndCatchBatch6Tests.Register(Run);
        MR16MegacityPanelsAndUxPolishTests.Register(Run);
        MR16PreflightsReceiptsManualsAndScenariosTests.Register(Run);
        MR17EconomyBuyoutB9AndCatchBatch7Tests.Register(Run);
        MR17EconomyPanelsB9LiveAndUxTests.Register(Run);
        MR17ValidatorsManualsAndScenariosTests.Register(Run);
        MR18WondersProjectsAndCatchBatch8Tests.Register(Run);
        MR18WondersPanelsAndUxPolishTests.Register(Run);
        MR18ProjectsManualsAndScenariosTests.Register(Run);
        MR19TradeB1B11B12AndCatchBatch9Tests.Register(Run);
        MR19TradePollutionPanelsAndUxTests.Register(Run);
        MR19TradeManualsObserverAndScenariosTests.Register(Run);
        MR20DiplomacySyncFixAndCatchBatch10Tests.Register(Run);
        MR20DiplomacyAndPollutionUxTests.Register(Run);
        MR20DiplomacyDiagnosticsReconcileAndScenariosTests.Register(Run);
        MR21SurrenderMinorsAndZeroMustPurgeTests.Register(Run);
        MR21SurrenderMinorAndUxPolishTests.Register(Run);
        MR21SurrenderDiagnosticsManualsAndScenariosTests.Register(Run);
        MR22SocietyCrisisAndSentinelBatch1Tests.Register(Run);
        MR22CongressAffinityAndOsmosisPanelsTests.Register(Run);
        MR22FlagSeparationOsmosisAndScenariosTests.Register(Run);
        MR23EraTransitionB5B10AndSentinelBatch2Tests.Register(Run);
        MR23EraPanelsOsmosisAndEraLimitTests.Register(Run);
        MR23CultureCancelTranscendAndScenariosTests.Register(Run);
        MR24EndGameBugsB3B4B6B7B8Q1AndSentinelBatch3Tests.Register(Run);
        MR24EndGamePanelsWatchAndTieBreakTests.Register(Run);
        MR24ObserverMinorFlagsAndScenariosTests.Register(Run);
        MR25SentinelBatch4FinalAndStrictGateTests.Register(Run);
        MR25WirePassBackAndPayloadDiagnosticsTests.Register(Run);
        MR25HighCapacityCompactionAndReasoningTests.Register(Run);
        MR26BridgeSplitAndMilitaryContextTests.Register(Run);
        MR26WatchOverlayAndCliSplitsTests.Register(Run);
        MR26ObserverContractAndTokenPerfTests.Register(Run);
        MR27Native411MatrixTests.Register(Run);
        MR27UxParityAndW4CoverageTests.Register(Run);
        MR27LateGameValidationAndScenariosTests.Register(Run);
        MR28ConfigAndModelReportTests.Register(Run);
        MR28FourSeatWarScenarioContractTests.Register(Run);
        MR28FourSeatAuditScriptTests.Register(Run);
        MR29PlacementRefreshAndPatchOnceTests.Register(Run);
        MR29BarrierLogAndWireAuditTests.Register(Run);
        MR29EndgameScenariosAndWireGateTests.Register(Run);
        MR29bBattleDispatchNoSyncDeadlockTests.Register(Run);
        MR30FinalBridgeAnd411RouteSealTests.Register(Run);
        MR30FinalPlayerScopeManualsAndUiSealTests.Register(Run);
        MR30FinalZeroFallbackAndPuritySealTests.Register(Run);
        SR01SocDiploTests.Register(Run);
        SR01EarlyProgressTests.Register(Run);
        SR01PromptSchemaTests.Register(Run);
        SR01CityEconTests.Register(Run);
        SR01UnifierTests.Register(Run);
        SR01MilTacticalTests.Register(Run);
        SR02CityEconTests.Register(Run);
        SR02PromptSchemaTests.Register(Run);
        SR02EarlyProgressTests.Register(Run);
        SR02SocDiploTests.Register(Run);
        SR02MilTacticalTests.Register(Run);
        SR02UnifierTests.Register(Run);
        SR03PromptSchemaTests.Register(Run);
        SR03EarlyProgressTests.Register(Run);
        SR03SocDiploTests.Register(Run);
        SR03CityEconTests.Register(Run);
        SR03MilTacticalTests.Register(Run);
        SR03UnifierTests.Register(Run);
        SR04EarlyProgressTests.Register(Run);
        SR04SocDiploTests.Register(Run);
        SR04MilTacticalTests.Register(Run);
        SR04CityEconTests.Register(Run);
        SR04PromptSchemaTests.Register(Run);
        SR04UnifierTests.Register(Run);
        SR05CityEconTests.Register(Run);
        SR05EarlyProgressTests.Register(Run);
        SR05MilTacticalTests.Register(Run);
        SR05SocDiploTests.Register(Run);
        SR05PromptSchemaTests.Register(Run);
        SR05UnifierTests.Register(Run);
        SR05MilAirOpsTests.Register(Run);
        SR05WondersCultureTests.Register(Run);
        SR05DiploMinorsTests.Register(Run);
        SR07SocDiploTests.Register(Run);
        SR07PromptSchemaTests.Register(Run);
        SR07CityEconTests.Register(Run);
        SR07WondersCultureTests.Register(Run);
        SR07MilAirOpsTests.Register(Run);
        RunPreviewVisibility314Tests(Run);
        RunMissilePreview318Tests(Run);
        SR07DiploMinorsTests.Register(Run);
        SR07EarlyProgressTests.Register(Run);
        SR07MilTacticalTests.Register(Run);
        SR07UnifierTests.Register(Run);
        SR08PromptSchemaTests.Register(Run);
        SR08DiploMinorsTests.Register(Run);
        SR08CityEconTests.Register(Run);
        SR08MilAirOpsTests.Register(Run);
        SR08SocDiploTests.Register(Run);
        SR08WondersCultureTests.Register(Run);
        SR08UnifierTests.Register(Run);
        SR08MilTacticalTests.Register(Run);
        SR08EarlyProgressTests.Register(Run);
        SR09PromptSchemaTests.Register(Run);
        SR09MilAirOpsTests.Register(Run);
        SR09DiploMinorsTests.Register(Run);
        SR09MilTacticalTests.Register(Run);
        SR09CityEconTests.Register(Run);
        SR09EarlyProgressTests.Register(Run);
        SR09SocDiploTests.Register(Run);
        SR09UnifierTests.Register(Run);
        SR09WondersCultureTests.Register(Run);
        SR10UnifierTests.Register(Run);
        SR10MilTacticalTests.Register(Run);
        SR10CityEconTests.Register(Run);
        SR10SocDiploTests.Register(Run);
        SR10EarlyProgressTests.Register(Run);
        SR10WondersCultureTests.Register(Run);
        SR10MilAirOpsTests.Register(Run);
        SR10PromptSchemaTests.Register(Run);
        SR10DiploMinorsTests.Register(Run);
        SR11CityEconTests.Register(Run);
        SR11DiploMinorsTests.Register(Run);
        SR11EarlyProgressTests.Register(Run);
        SR11MilAirOpsTests.Register(Run);
        SR11MilTacticalTests.Register(Run);
        SR11PromptSchemaTests.Register(Run);
        SR11SocDiploTests.Register(Run);
        SR11UnifierTests.Register(Run);
        SR11WondersCultureTests.Register(Run);
        SR12CityEconTests.Register(Run);
        SR12DiploMinorsTests.Register(Run);
        SR12EarlyProgressTests.Register(Run);
        SR12MilAirOpsTests.Register(Run);
        SR12MilTacticalTests.Register(Run);
        SR12PromptSchemaTests.Register(Run);
        SR12SocDiploTests.Register(Run);
        SR12UnifierTests.Register(Run);
        SR12WondersCultureTests.Register(Run);
        SR13CityEconTests.Register(Run);
        SR13EarlyProgressTests.Register(Run);
        SR13MilTacticalTests.Register(Run);
        SR13PromptSchemaTests.Register(Run);
        SR13SocDiploTests.Register(Run);
        SR13UnifierTests.Register(Run);
        SR13WondersCultureTests.Register(Run);
        SR14CityEconTests.Register(Run);
        SR15CityEconTests.Register(Run);
        SR15EarlyProgressTests.Register(Run);
        SR15MilTacticalTests.Register(Run);
        SR15PromptSchemaTests.Register(Run);
        SR15SocDiploTests.Register(Run);
        SR15UnifierTests.Register(Run);
        SR15WondersCultureTests.Register(Run);
        SR16CityEconTests.Register(Run);
        SR16ConsolidatedGameplayTests.Register(Run);
        SR16EarlyProgressTests.Register(Run);
        SR16MilTacticalTests.Register(Run);
        SR16PromptSchemaTests.Register(Run);
        SR16ReviewGameplayClosureTests.Register(Run);
        SR16ReviewUnifierClosureTests.Register(Run);
        SR16SocDiploTests.Register(Run);
        SR16WondersCultureTests.Register(Run);
        SR17CityEconTests.Register(Run);
        SR17ReviewGameplayTests.Register(Run);
        SR17UnifierTests.Register(Run);
        SR17WondersCultureTests.Register(Run);
        SR18AirLateWarTests.Register(Run);
        SR18AuditInTransitTests.Register(Run);
        SR18CityEconPatchTests.Register(Run);
        SR18CityEconTests.Register(Run);
        SR18CutoverPrepTests.Register(Run);
        SR18DiffParityTests.Register(Run);
        SR18DiploEraEngTests.Register(Run);
        SR18EarlyProgressTests.Register(Run);
        SR18FowSemanticFuzzTests.Register(Run);
        SR18MilTacticalPatchTests.Register(Run);
        SR18MilTacticalTests.Register(Run);
        SR18MinorNavalTests.Register(Run);
        SR18PromptSchemaTests.Register(Run);
        SR18R09A04CrossoverTests.Register(Run);
        SR18SocDiploTests.Register(Run);
        SR18UnifierTests.Register(Run);
        SR18WondersCultureTests.Register(Run);
        SR19AirLateWarTests.Register(Run);
        SR19CityEconPatchTests.Register(Run);
        SR19CityEconTests.Register(Run);
        SR19CutoverPrepTests.Register(Run);
        SR19DiploEraTests.Register(Run);
        SR19EarlyProgressTests.Register(Run);
        SR19FowPurityTests.Register(Run);
        SR19MilTacticalPatchTests.Register(Run);
        SR19MilTacticalTests.Register(Run);
        SR19MinorNavalTests.Register(Run);
        SR19PromptSchemaTests.Register(Run);
        SR19SocDiploTests.Register(Run);
        SR19UnifierTests.Register(Run);
        SR19WondersCultureTests.Register(Run);
        SR20AirLateWarTests.Register(Run);
        SR20Boundary70Tests.Register(Run);
        SR20CityEconPatchTests.Register(Run);
        SR20CityEconTests.Register(Run);
        SR20DiploEraTests.Register(Run);
        SR20FowPurityPatchTests.Register(Run);
        SR20MilTacticalPatchTests.Register(Run);
        SR20MilTacticalTests.Register(Run);
        SR20SocDiploTests.Register(Run);
        SR20WondersCultureTests.Register(Run);
        SR21AirLateWarTests.Register(Run);
        SR21CityEconTests.Register(Run);
        SR21DiploEraPatchTests.Register(Run);
        SR21FowPurityPatchTests.Register(Run);
        SR21MilTacticalPatchTests.Register(Run);
        SR21MilTacticalTests.Register(Run);
        SR21MinorNavalTests.Register(Run);
        SR21PromptSchemaTests.Register(Run);
        SR21SocDiploTests.Register(Run);
        SR21UnifierPatchTests.Register(Run);
        SR21WondersCultureTests.Register(Run);
        SR22CityEconPatchTests.Register(Run);
        SR22CutoverPrepTests.Register(Run);
        SR22DiploEraPatchTests.Register(Run);
        SR22EarlyProgressTests.Register(Run);
        SR22FowPurityPatchTests.Register(Run);
        SR22MilTacticalPatchTests.Register(Run);
        SR22UnifierPatchTests.Register(Run);
        SR22UnifierTests.Register(Run);
        SR23AirLateWarTests.Register(Run);
        SR23CityEconPatchTests.Register(Run);
        SR23CityEconTests.Register(Run);
        SR23CutoverPrepTests.Register(Run);
        SR23DiploEraPatchTests.Register(Run);
        SR23FowPurityPatchTests.Register(Run);
        SR23MilTacticalPatchTests.Register(Run);
        SR23MilTacticalTests.Register(Run);
        SR23MinorNavalTests.Register(Run);
        SR23PromptSchemaTests.Register(Run);
        SR23SocDiploTests.Register(Run);
        SR23WondersCultureTests.Register(Run);
        SR23r2CityCacheTests.Register(Run);
        SR23r2DiploAftermathTests.Register(Run);
        SR23r2FowPurityE01Tests.Register(Run);
        SR23r2MilTacticalTests.Register(Run);
        SR23r2UnifierTests.Register(Run);
        SR24AirLateWarTests.Register(Run);
        SR24CityEconPatchTests.Register(Run);
        SR24CityEconTests.Register(Run);
        SR24CutoverWiringTests.Register(Run);
        SR24DiploEraPatchTests.Register(Run);
        SR24EarlyProgressTests.Register(Run);
        SR24MilTacticalPatchTests.Register(Run);
        SR24MilTacticalTests.Register(Run);
        SR24MinorNavalTests.Register(Run);
        SR24PromptSchemaTests.Register(Run);
        SR24SocDiploTests.Register(Run);
        SR24UnifierTests.Register(Run);
        SR24WondersCultureTests.Register(Run);
        SR25AirLateWarTests.Register(Run);
        SR25CityEconPatchTests.Register(Run);
        SR25CityEconTests.Register(Run);
        SR25CutoverTests.Register(Run);
        SR25DiploEraPatchTests.Register(Run);
        SR25FowPurityPatchTests.Register(Run);
        SR25MilTacticalPatchTests.Register(Run);
        SR25MilTacticalTests.Register(Run);
        SR25MinorNavalTests.Register(Run);
        SR25SocDiploTests.Register(Run);
        SR25UnifierPatchTests.Register(Run);
        SR25UnifierTests.Register(Run);
        SR26CityEconPatchTests.Register(Run);
        SR26DiploEraPatchTests.Register(Run);
        SR26FowPurityPatchTests.Register(Run);
        SR26MilTacticalPatchTests.Register(Run);
        SR26UnifierPatchTests.Register(Run);
        SR26ZeroPythonGateTests.Register(Run);
        SR27CityEconPatchTests.Register(Run);
        SR27DiploEraPatchTests.Register(Run);
        SR27FowPurityPatchTests.Register(Run);
        SR27MilTacticalPatchTests.Register(Run);
        SR27UnifierPatchTests.Register(Run);
        SR28CityEconPatchTests.Register(Run);
        SR28UnifierPatchTests.Register(Run);
        SR28r2CityEconPatchTests.Register(Run);
        SR28r2DiploEraPatchTests.Register(Run);
        SR28r2FowPurityPatchTests.Register(Run);
        SR28r2MilTacticalPatchTests.Register(Run);
        SR28r2UnifierPatchTests.Register(Run);
        SR29CityEconPatchTests.Register(Run);
        SR29FowPurityPatchTests.Register(Run);
        SR29UnifierPatchTests.Register(Run);
        SR29r2CityEconPatchTests.Register(Run);
        SR29r2DiploEraPatchTests.Register(Run);
        SR29r2FowPurityPatchTests.Register(Run);
        SR29r2MilTacticalPatchTests.Register(Run);
        SR29r2UnifierPatchTests.Register(Run);
        SR30CityEconPatchTests.Register(Run);
        SR30FowPurityPatchTests.Register(Run);
        SR30MilTacticalPatchTests.Register(Run);
        SR31CityEconPatchTests.Register(Run);
        SR31FowPurityPatchTests.Register(Run);
        SR31MilTacticalPatchTests.Register(Run);
        SR31UnifierPatchTests.Register(Run);
        SR32CityEconScenarioTests.Register(Run);
        SR32FowPurityPatchTests.Register(Run);
        SR32IlDataflowT1Tests.Register(Run);
        SR32MilTacticalPatchTests.Register(Run);
        SR33CounterfactualFowTests.Register(Run);
        SR33DiploEraPatchTests.Register(Run);
        SR33ScenarioTests.Register(Run);
        SR33UnifierPdaTests.Register(Run);
        SR33UxFeedbackPatchTests.Register(Run);
        SR34DiploEraPatchTests.Register(Run);
        SR34FowPurityPatchTests.Register(Run);
        SR34MilTacticalPatchTests.Register(Run);
        SR34SR35ScenarioTests.Register(Run);
        SR35AgyCliProviderTests.Register(Run);
        SR37CodexRouteTests.Register(Run);
        SR37CodexExchangeNegativeTests.Register(Run);
        SR37CodexNoticeTests.Register(Run);
        SR36TransportTests.RegisterCodexLimit(Run);
        SR35FowPurityPatchTests.Register(Run);
        SR35PreMarathonTests.Register(Run);
        SR35UnifierTests.Register(Run);
        SR36TransportTests.Register(Run);
        SR36AdmissionTests.Register(Run);
        SR36CampInfluenceTests.Register(Run);
        RunSR36InterfaceTests(Run);
        SR36RouteLifetimeTests.Register(Run);
        SR36OccupiedCenterTests.Register(Run);
        RunSR37TransferTests(Run);

        Console.WriteLine($"=== UNIT TEST SUMMARY: {passed} PASSED, {failures.Count} FAILED ===");
        return failures.Count == 0 ? 0 : 1;
    }

    private static void Assert(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException(message);
    }

    private static EmpireCompleteHumanView BuildBaseEra1View() => new()
    {
        Meta = new TurnMetaAndVictoryState
        {
            Turn = 12,
            WorldWidth = 76,
            WorldHeight = 43,
            WorldWrap = true,
            EmpireIndex = 0,
            EmpireName = "Babylonians",
            IsAlive = true,
            OwnFame = 420,
            FameLeaderboardEnabled = true,
            OwnFameRank = 1
        },
        EraAndCulture = new EraAndCultureState
        {
            CurrentEraIndex = 1,
            CurrentFactionName = "Civilization_Era1_Babylon",
            CurrentFactionLocalizedName = "Babylonians",
            EraStarsEarned = 2,
            EraStarsRequired = 7
        },
        Economy = new EconomyAndResourcesState
        {
            MoneyStock = 120,
            MoneyNet = 15,
            InfluenceStock = 80,
            InfluenceNet = 12,
            ResearchNet = 25,
            CityCap = 2,
            CityCountingTowardCap = 1
        },
        Settlements = new List<SettlementCompleteState>
        {
            new()
            {
                SettlementGuid = 791,
                Name = "Babylon",
                Status = "City",
                IsCapital = true,
                IsAbleToProduce = true,
                Column = 20,
                Row = 15,
                MainTerritoryIndex = 3,
                AttachedTerritoryIndices = new List<int> { 3 },
                Population = 5,
                PopulationLimit = 10,
                GrowthStock = 40,
                GrowthLimit = 100,
                GrowthNet = 12,
                FoodProduced = 32,
                PopulationConsumption = 20,
                StabilityCurrent = 75,
                StabilityTarget = 75,
                CurrentPublicOrderState = "Settled",
                TargetPublicOrderState = "Settled",
                Yields = new FimsDto { Food = 32, Industry = 28, Money = 14, Science = 25 },
                ConstructionQueue = new List<QueuedConstructionDto>
                {
                    new() { QueueIndex = 0, DefinitionName = "Unit_Era1_Warrior", ProductionCost = 90, InvestedProduction = 30, TurnsRemainingEstimate = 3 }
                }
            }
        },
        Technology = new TechnologyCompleteState
        {
            ResearchNet = 25,
            Queue = new List<QueuedTechnologyDto>
            {
                new() { QueueIndex = 0, DefinitionName = "Technology_Era1_Calendar", Cost = 100, InvestedScience = 25, TurnsRemainingEstimate = 3 },
                new() { QueueIndex = 1, DefinitionName = "Technology_Era1_Domestication", Cost = 100, InvestedScience = 0, TurnsRemainingEstimate = 4 }
            },
            AllTechnologies = new List<TechnologyNodeDto>
            {
                new() { DefinitionName = "Technology_Era1_Calendar", State = "Available", IsInQueue = true, Cost = 100 },
                new() { DefinitionName = "Technology_Era1_Domestication", State = "Available", IsInQueue = true, Cost = 100 },
                new() { DefinitionName = "Technology_Era1_Carpentry", State = "Available", IsInQueue = false, Cost = 100 }
            }
        },
        Military = new MilitaryCompleteState
        {
            OwnArmyCount = 1,
            OwnArmies = new List<ArmyCompleteState>
            {
                new()
                {
                    ArmyGuid = 501,
                    Column = 21,
                    Row = 15,
                    TileIndex = 15 * 76 + 21,
                    TerritoryIndex = 3,
                    MovementSpeed = 4,
                    CombatStrength = 15,
                    HealthRatio = 1f,
                    Units = new List<UnitCompleteState>
                    {
                        new() { UnitGuid = 601, DefinitionName = "Unit_Era1_Scout", CombatStrength = 15, HealthRatio = 1f, MovementRatio = 1f }
                    }
                }
            }
        }
    };
}
