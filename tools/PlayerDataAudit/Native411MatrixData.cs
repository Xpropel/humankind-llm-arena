using System;
using System.Collections.Generic;

internal static class Native411MatrixData
{
    public const string SchemaVersion = "v0.6.20-MR27";
    public const string GeneratedBy = "Native411MatrixBuilder.cs (legacy Build-Native411Matrix)";

    // E18: 5 internal-only ZeroRenderBattleAckShim orders (system-internal-or-passive, no player tool).
    // Combined with the 221 BridgeDirect routes (which already include the 6th shim class,
    // OrderBattleResultAcknowledge via bridge:acknowledge_battle_result), total direct constructors = 226.
    public static readonly HashSet<string> ZeroRenderAckInternalOnlyClasses = new(StringComparer.Ordinal)
    {
        "OrderBattleDeploymentAcknowledge",
        "OrderBattleEndUnstack",
        "OrderBattleRoundAcknowledge",
        "OrderBattleUnitActionClientAcknowledge",
        "OrderBattleUnstackAcknowledge",
    };

    public static readonly HashSet<string> ZeroRenderAckAllClasses = new(StringComparer.Ordinal)
    {
        "OrderBattleDeploymentAcknowledge",
        "OrderBattleEndUnstack",
        "OrderBattleResultAcknowledge",
        "OrderBattleRoundAcknowledge",
        "OrderBattleUnitActionClientAcknowledge",
        "OrderBattleUnstackAcknowledge",
    };

    public static readonly string[] StatusBucketOrder =
    {
        "engine-bug-blocked",
        "automation-test-only",
        "dev-cheat-debug-excluded",
        "dlc6-gated",
        "player-wired",
        "system-internal-or-passive",
    };

    public static readonly HashSet<string> PreflightDlc6LiveCandidates = new(StringComparer.Ordinal)
    {
        "OrderCreateArmyDecoy",
        "OrderInternationalAction",
        "OrderMakeConsulatAgreementAction",
        "OrderStartCivicVote",
        "OrderUseLeverageAction",
        "RequestInfiltrationActionsCandidates",
        "RequestInfiltrationEffects",
        "RequestStealthRegenNet",
        "StealthDetectionAtRequest",
        "StealthTerritoryDetectionDetailsRequest",
    };

    public static readonly HashSet<string> ExtraDlc6Tagged = new(StringComparer.Ordinal)
    {
        "EditorOrderAddOrRemoveLeveragePointStock",
        "EditorOrderSetArmyStealthValue",
        "EditorOrderSetSquadronStealthValue",
        "OrderStartCrisisVote",
        "RequestTerritoryStealthDetection",
    };

    public static readonly HashSet<string> DevOverlayExclusions = new(StringComparer.Ordinal)
    {
        "OrderCancelEmpireWideConstruction",
        "OrderStartCrisisVote",
    };

    public static readonly HashSet<string> DevClassifications = new(StringComparer.Ordinal)
    {
        "ArenaPolicyExcluded",
        "EditorOnly",
        "FoWUnsafeUnwired",
        "GodOrDebugCheat",
        "SessionOrHostOnly",
    };

    public static readonly Dictionary<string, string> RuntimeDlc6CodeGates = new(StringComparer.Ordinal)
    {
        { "OrderCreateArmyDecoy", "src/HumankindLLMBridge/Orders/MilitaryAndCombatOrders.cs:491,496" },
        { "OrderDemilitarizeTerritory", "src/HumankindLLMBridge/Orders/ConsulateOrders.cs:14,27,90" },
        { "OrderDisorganizeArmy", "src/HumankindLLMBridge/Orders/MilitaryAndCombatOrders.cs:481,486" },
        { "OrderDisruptDistrict", "src/HumankindLLMBridge/Orders/MilitaryAndCombatOrders.cs:443,448" },
        { "OrderExploitDistrict", "src/HumankindLLMBridge/Orders/MilitaryAndCombatOrders.cs:453,458" },
        { "OrderInternationalAction", "src/HumankindLLMBridge/Orders/CongressOrders.cs:13,23,38" },
        { "OrderMakeConsulatAgreementAction", "src/HumankindLLMBridge/Orders/ConsulateOrders.cs:14,27,83" },
        { "OrderManipulateCity", "src/HumankindLLMBridge/Orders/MilitaryAndCombatOrders.cs:433,438" },
        { "OrderStartCivicVote", "src/HumankindLLMBridge/Orders/CongressOrders.cs:13,23,33" },
        { "OrderTrackArmy", "src/HumankindLLMBridge/Orders/MilitaryAndCombatOrders.cs:471,476" },
        { "OrderUseLeverageAction", "src/HumankindLLMBridge/Orders/ConsulateOrders.cs:14,27,87" },
        { "OrderWatchCity", "src/HumankindLLMBridge/Orders/MilitaryAndCombatOrders.cs:423,428" },
        { "RequestSharedUnitsInfo", "src/HumankindLLMBridge/Orders/WarDiplomacyDetails.cs:409,477,494" },
    };

    public static readonly Dictionary<string, string[]> RouteBugIds = new(StringComparer.Ordinal)
    {
        { "OrderBuyAllTradeResourceAccesses", new[] { "B1" } },
        { "OrderChangeFaction", new[] { "B5" } },
        { "OrderClearBoughtResourceAccesses", new[] { "B2" } },
        { "OrderSetTradeResourceAccessCount", new[] { "B12" } },
    };

    public static readonly Dictionary<string, string> RouteBugNotes = new(StringComparer.Ordinal)
    {
        { "OrderBuyAllTradeResourceAccesses", "Live and guarded; Bug B1 buy-all category quirk tagged." },
        { "OrderChangeFaction", "Live and guarded; Bug B5 era culture reservation/transcend quirk tagged." },
        { "OrderClearBoughtResourceAccesses", "Blocked by Bug B2 (32-bit shift bug); use explicit reduce via OrderSetTradeResourceAccessCount." },
        { "OrderSetTradeResourceAccessCount", "Live and guarded; Bug B12 0% refund on license reduction tagged." },
    };

    public static readonly Dictionary<int, string> Systems = new()
    {
        { 1, "Neolithic / Era / Culture" },
        { 2, "Settlements / Districts / Merge / Detach" },
        { 3, "Construction / Wonders / Shared Projects" },
        { 4, "Economy / Trade / B1-B2-B12" },
        { 5, "Technology / Cultural Osmosis" },
        { 6, "Civics / Religion" },
        { 7, "Diplomacy / Treaties / Grievances / International Crisis" },
        { 8, "Surrender / War Support" },
        { 9, "Minor Empires / Mercenaries" },
        { 10, "DLC6 Congress / Consulate / Espionage" },
        { 11, "Field Military / Air / Missile / Nuclear / Stealth" },
        { 12, "Tactical Manual Battle / Siege / Sortie / ZeroRender Ack" },
        { 13, "EndGame / Pollution / FinalScoreboard" },
    };

    public static readonly Dictionary<string, int> ExplicitSystemOverrides = new(StringComparer.Ordinal)
    {
        { "EditorOrderCreateAnimalGroupAt", 9 },
        { "EditorOrderForceAlliance", 7 },
        { "EditorOrderForceGainMoral", 8 },
        { "EditorOrderForcePeace", 8 },
        { "EditorOrderForceVassalToLiege", 7 },
        { "EditorOrderForceWar", 7 },
        { "EditorOrderMeetEverybody", 7 },
        { "EditorOrderRemoveAnimalGroup", 9 },
        { "EditorOrderResetRaiseReservistCooldown", 2 },
        { "EditorOrderResetStealPopulationCooldown", 2 },
        { "EditorOrderSetExploration", 11 },
        { "OrderAcknowledgeNarratorSentence", 13 },
        { "OrderAcknowledgePing", 11 },
        { "OrderAcknowledgeTransactions", 13 },
        { "OrderAirStrikeResultAcknowledge", 11 },
        { "OrderAirStrikeStartAcknowledge", 11 },
        { "OrderArmyConvertToCity", 2 },
        { "OrderArmySettle", 2 },
        { "OrderArtilleryStrike", 11 },
        { "OrderArtilleryStrikeResultAcknowledge", 11 },
        { "OrderArtilleryStrikeStartAcknowledge", 11 },
        { "OrderBattleSurrender", 12 },
        { "OrderBoostCulturalEconomicGain", 1 },
        { "OrderBuyNeighbourTerritoryWithMoney", 4 },
        { "OrderCancelAction", 11 },
        { "OrderCancelEmpireAction", 13 },
        { "OrderChangeArchetypes", 1 },
        { "OrderChangeBiases", 1 },
        { "OrderChangeCameraSequenceState", 13 },
        { "OrderChangeDumpBreakOnNetworkDesynchronization", 13 },
        { "OrderChangeEntityAwakeState", 13 },
        { "OrderChangeGameOption", 13 },
        { "OrderChangeGodPublicOrder", 2 },
        { "OrderChangeNotificationFlags", 13 },
        { "OrderContinueGameAfterEndGame", 13 },
        { "OrderContinueGotoAction", 11 },
        { "OrderCreateAirStrike", 11 },
        { "OrderCreateEmpireAction", 13 },
        { "OrderCreatePingAt", 11 },
        { "OrderDeclareAnyWar", 7 },
        { "OrderDemilitarizeTerritory", 10 },
        { "OrderDestroyPing", 11 },
        { "OrderDiscoverWorld", 11 },
        { "OrderDisorganizeArmy", 10 },
        { "OrderDisruptDistrict", 10 },
        { "OrderEmpireLockedByMandatories", 13 },
        { "OrderEmpireReady", 13 },
        { "OrderEmpireResign", 13 },
        { "OrderEnableFogOfWar", 11 },
        { "OrderExploitDistrict", 10 },
        { "OrderFlyTo", 11 },
        { "OrderForceEndGame", 13 },
        { "OrderForceFinishTurn", 13 },
        { "OrderForcePeace", 8 },
        { "OrderForceVassalToLiege", 7 },
        { "OrderForceWar", 7 },
        { "OrderFurtherActions", 11 },
        { "OrderGiveVisionAtPosition", 11 },
        { "OrderGoTo", 11 },
        { "OrderGoToAndDisruptDistrict", 10 },
        { "OrderGoToAndExploitDistrict", 10 },
        { "OrderGoToAndManipulateCity", 10 },
        { "OrderGoToAndSettle", 2 },
        { "OrderGoToAndStealTerritory", 11 },
        { "OrderGoToAndStealTrade", 4 },
        { "OrderGoToAndUseSettlerAbility", 2 },
        { "OrderGoToAndWatchCity", 10 },
        { "OrderMakeNarrativeEventChoice", 1 },
        { "OrderManipulateCity", 10 },
        { "OrderMinorBuildConstructible", 9 },
        { "OrderMissileStrike", 11 },
        { "OrderNuclearStrike", 11 },
        { "OrderRemoveExplorationAt", 11 },
        { "OrderRenameSimulationEntity", 2 },
        { "OrderSetControlledByHuman", 13 },
        { "OrderSettlementLaunchInquisition", 6 },
        { "OrderSettlementStartProcession", 6 },
        { "OrderSplitAndFlyTo", 11 },
        { "OrderSplitAndGoTo", 11 },
        { "OrderStartEndGameCameraSequence", 13 },
        { "OrderStealTerritory", 11 },
        { "OrderStealTrade", 4 },
        { "OrderToggleArmyStealTerritoryAction", 11 },
        { "OrderToggleIndustryModeAt", 2 },
        { "OrderTrackArmy", 10 },
        { "OrderUseSettlerAbility", 2 },
        { "OrderWaitForOrderReplication", 13 },
        { "OrderWatchCity", 10 },
        { "RequestAllTechnologies", 5 },
        { "RequestChangeVisibilityStatus", 13 },
        { "RequestColorPaletteUpdate", 13 },
        { "RequestControlBannerSocietyTooltip", 1 },
        { "RequestDump", 13 },
        { "RequestExportScenario", 13 },
        { "RequestForceNetworkDesynchronization", 13 },
        { "RequestLeechTargetsOnTerritory", 11 },
        { "RequestManipulatedStatusEffects", 10 },
        { "RequestNarrativeEventChoiceIdeologyEffects", 6 },
        { "RequestNarrativeEventDetails", 1 },
        { "RequestNarrativeEventLocalizedStringParameters", 1 },
        { "RequestNetworkDesynchronizationReport", 13 },
        { "RequestOrderStatisticsReset", 13 },
        { "RequestPollutionTerritoryBreakdown", 13 },
        { "RequestPropertyBreakdownEvaluation", 13 },
        { "RequestRansackTargetsOnTerritory", 11 },
        { "RequestRansackTradeNodePreview", 4 },
        { "RequestReachableTiles", 11 },
        { "RequestSharedUnitsInfo", 10 },
        { "RequestSimulationEventEffectsEvaluation", 1 },
        { "RequestSimulationEventEffectsMultipleEvaluations", 1 },
        { "RequestStatusInfosEffectsEvaluation", 1 },
        { "RequestStatusInfosEffectsPreview", 1 },
        { "RequestStealTargetOnTerritory", 11 },
        { "RequestStealingTradeBreakdown", 4 },
        { "RequestUnlockEmpireBonusEffectEvaluation", 1 },
        { "SelectEntityForDebuggerRequest", 13 },
    };
}
