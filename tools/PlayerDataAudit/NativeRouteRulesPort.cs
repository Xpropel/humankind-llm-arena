using System;
using System.Collections.Generic;

/// <summary>
/// C# port of tools/PlayerDataAudit/native_route_rules.py (Block III):
/// operator-only provenance findings for the game build pinned by native_route_sources.json.
/// Nothing in this class is an allowlist, and neither Bridge nor player runtime imports it.
/// </summary>
public static class NativeRouteRulesPort
{
    public static readonly HashSet<string> GodOnly = new(StringComparer.Ordinal)
    {
        "OrderAddNextNomadicUnit", "OrderBattleInstantResolve", "OrderChangeGodPublicOrder", "OrderChangeUnitsXP",
        "OrderCompleteAvailableConstruction", "OrderForceMinorLifeTime", "OrderForcePatronageStock", "OrderGainInfluence",
        "OrderGainMoney", "OrderGiveVisionAtPosition", "OrderModifyIdeologicalAxis"
    };

    public static readonly IReadOnlyDictionary<string, (string Path, string Why)> Mixed =
        new Dictionary<string, (string Path, string Why)>(StringComparer.Ordinal)
        {
            ["OrderDisbandUnits"] = ("Disband selected units", "ArmyScreen_UnitActions and SquadronScreen_UnitActions use StartSendingDisbandOrder. Bind the acting seat's selected units. Review whole formations separately."),
            ["OrderEmpireReady"] = ("end_turn", "EndTurnButton_LeftClick and TryEndTurn submit the decision. A culture change completion callback cannot confirm the player's choice."),
            ["OrderEnqueueConstructible"] = ("city_queue", "Standard city, resource and placement actions use this order. The DefaultCursor.SpawnArmy branch is restricted."),
            ["OrderUseCulturalAffinity"] = ("use_affinity", "The territory cursor requires exploration by this seat and a valid current selection."),
            ["OrderChangeMovementRatio"] = ("None", "Both refresh sites require debug state. The conditions at Refresh 015D and InternalRefresh 0040 exclude ordinary play."),
            ["OrderCompleteEmpireWideConstruction"] = ("None", "The button that calls SendCompleteConstructibleOrder checks GodMode. Normal participation, construction and withdrawal use other orders.")
        };

    public static readonly IReadOnlyDictionary<string, string> Auto =
        new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["OrderAcknowledgeNarratorSentence"] = "PresentationNarratorController.OnUpdate 013E records narration playback. Its handler removes the queue entry.",
            ["OrderAcknowledgeTransactions"] = "PresentationAvatarController.CheckAgainstDialog 0068 advances the diplomatic dialogue. Resource purchases and sales are separate.",
            ["OrderBattleDeploymentAcknowledge"] = "Presentation acknowledges event 24. Players finish deployment with OrderBattleEndDeployment.",
            ["OrderBattleEndUnstack"] = "OnUnstackShowEnded marks the main army ready when the unstack animation ends.",
            ["OrderBattleRoundAcknowledge"] = "Presentation acknowledges event 43. Players end a tactical round with OrderBattleEndRound.",
            ["OrderBattleUnitActionAcknowledge"] = "A listener remains for event 53. No direct producer is confirmed in this build. Do not count a tactical effect.",
            ["OrderBattleUnitActionClientAcknowledge"] = "Playback completion or reload synchronization requires the exact session and action. Never impersonate a network participant.",
            ["OrderBattleUnstackAcknowledge"] = "Presentation acknowledges event 20. Players have no command to end unstacking.",
            ["OrderChangeCameraSequenceState"] = "CameraSequenceExecuter.StartSequence and StopSequence synchronize playback.",
            ["OrderChangeNotificationFlags"] = "Curiosity, treaty and narration paths set their own flags. Arbitrary bitmask writes are prohibited.",
            ["OrderEmpireLockedByMandatories"] = "EndTurnWindow.Refresh 016C–01A2 checks outstanding decisions. Native validation always passes. Do not set the lock or force the player's turn to end."
        };

    public static readonly IReadOnlyDictionary<string, string> Restricted =
        new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["OrderAddUnitToArmy"] = "An upstream GodMode check restricts DefaultCursor.SpawnArmy.",
            ["OrderAddUnitToSquadron"] = "An upstream GodMode check restricts DefaultCursor.SpawnArmy.",
            ["OrderBattleUnitSetHealth"] = "BattleUnitCursor.UpdateCheats is a debug method.",
            ["OrderChangeMovementRatio"] = Mixed["OrderChangeMovementRatio"].Why,
            ["OrderCompleteConstructionAt"] = "The button that calls SendCompleteConstructibleOrder checks GodMode. Players must use a valid buyout.",
            ["OrderCompleteEmpireWideConstruction"] = Mixed["OrderCompleteEmpireWideConstruction"].Why,
            ["OrderForceDistrictAffinity"] = "FloatingWindow_DistrictPainter switches the DistrictPainterCursor.",
            ["OrderForceGainEraStarScore"] = "A debug button calls EraStarsUtils. Do not grant Era Stars.",
            ["OrderGiveGodResource"] = "ResourceItem.DebugButton handles clicks and middle clicks. Direct resource grants are prohibited.",
            ["OrderSpawnArmy"] = "A restricted branch of DefaultCursor.OnClick at 0006 calls SpawnArmyIfNeeded.",
            ["OrderSpawnSquadron"] = "A restricted branch of DefaultCursor.OnClick at 0006 calls SpawnArmyIfNeeded.",
            ["OrderTutorialMinorArmyFreeze"] = "ArmyPinTutorialAnchorHandler controls the tutorial anchor."
        };

    public static readonly IReadOnlyDictionary<string, string> Session =
        new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["OrderChangeGameOption"] = "The host manages global options. A single seat cannot change shared trial settings.",
            ["OrderContinueGameAfterEndGame"] = "EndGameWindow.ContinueGame runs after the game declares its result. Preserve that boundary.",
            ["OrderEmpireResign"] = "The pause or exit menu can confirm resignation. Research seats cannot withdraw this way."
        };

    public static readonly IReadOnlyDictionary<string, string> Receipts =
        new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["OrderBattleResultAcknowledge"] = "Presentation normally handles event 47 automatically. Keep the existing acknowledgement only when the game still requires player input.",
            ["OrderAirStrikeStartAcknowledge"] = "PresentationAirStrike playback load or preparation callback.",
            ["OrderAirStrikeResultAcknowledge"] = "PresentationAirStrike result or impact callback.",
            ["OrderArtilleryStrikeStartAcknowledge"] = "PresentationArtilleryStrike playback load callback.",
            ["OrderArtilleryStrikeResultAcknowledge"] = "PresentationArtilleryStrike result or impact callback."
        };

    public static readonly IReadOnlyDictionary<string, (string Path, string Why)> Equivalents =
        new Dictionary<string, (string Path, string Why)>(StringComparer.Ordinal)
        {
            ["OrderDeclareAnyWar"] = ("diplomacy", "The cursor dialog may prefer surprise war, then formal war. Require an explicit DeclareSurpriseWar or DeclareFormalWar choice."),
            ["OrderClearBoughtResourceAccesses"] = ("trade_buy", "The AI clears a bitset in bulk. A player chooses one seller and resource and explicitly requests reduce with count=0 via OrderSetTradeResourceAccessCount."),
            ["OrderClearTechnologyQueue"] = ("research_queue", "No clear-all button found. The player selects a queue index for remove. The game handles dependencies."),
            ["OrderChangeWorkplacePopulation"] = ("city_workers", "The AI assigns absolute counts. The player panel uses OrderMoveWorkplacePopulation with a source, destination and worker count."),
            ["OrderBuyoutConstructionByGuid"] = ("city_buyout", "The AI buys by GUID. Players use OrderBuyoutConstructionAt for the queue head at their own quoted price."),
            ["OrderBuyoutConstructionWithPopulationByGuid"] = ("city_buyout", "The AI buys by GUID. Players use OrderBuyoutConstructionWithPopulationAt for population buyouts."),
            ["OrderRemoveAllConstructions"] = ("city_queue", "No standard clear-all action found. Use OrderRemoveConstructionAt on the selected row. Do not clear the queue in bulk."),
            ["OrderRemoveConstructionByGuid"] = ("city_queue", "The AI removes items by GUID. Players select the exact queue row."),
            ["OrderDisbandArmy"] = ("army_upkeep", "Test automation can disband an entire army. Send OrderDisbandUnits only for an explicit selection of units."),
            ["OrderDisbandSquadron"] = ("air_command", "A developer window can disband a squadron. Restrict OrderDisbandUnits to the acting seat's verified unit list."),
            ["OrderSetPatronageInvestmentLevels"] = ("minor_action", "The AI sets both investment levels at once. The player panel uses OrderPatronizeMinorEmpire for one currency at a time."),
            ["OrderStartCrisisVote"] = ("diplomacy", "The developer window can start a vote directly. Players must first use DeclareInternationalCrisis and meet the bilateral prerequisites."),
            ["OrderChangeSurrenderMoneyState"] = ("surrender_terms", "The AI can toggle individual reparations. The player interface displays the calculated result and lets players select other terms separately."),
            ["OrderCancelEmpireWideConstruction"] = ("city_queue", "The developer window destroys the entire project. Players can only withdraw a selected city's participation."),
            ["OrderCancelArmyAction"] = ("army_action", "An interop helper does not establish a general cancel button. Use the stop control for each action.")
        };

    public static readonly IReadOnlyDictionary<string, (string Path, string Why)> Manual =
        new Dictionary<string, (string Path, string Why)>(StringComparer.Ordinal)
        {
            ["OrderFurtherActions"] = ("Continue this seat's routes", "MandatoryFurtherableArmies.Activate 000B resumes movement. ArmyReadiness binds eligible armies and starting positions. This does not submit end_turn."),
            ["OrderCancelChangeFaction"] = ("culture_transition", "SendCancelOrder and a card initialization helper both create this order. Only the explicit cancel control is available to players."),
            ["OrderBattleConfirmation"] = ("battle_command confirm", "During Confirmation, the acting seat confirms participation and records its manual control preference."),
            ["OrderBattleSetInstantResolve"] = ("battle_command instant", "During Confirmation this records a seat's preference for instant resolution. It cannot force resolution and is prohibited in manual trials."),
            ["OrderBattleEndRound"] = ("battle_command end_round", "This ends the acting seat's tactical round. Presentation acknowledgements are separate."),
            ["OrderBattleEndDeployment"] = ("battle_command end_deployment", "Submit this seat's deployment during its deployment window."),
            ["OrderAcknowledgeBombardmentAftermath"] = ("acknowledge_report", "Manual DismissPin 0079 applies only to a specific report received by this seat."),
            ["OrderCreatePingAt"] = ("map_ping", "PingCursor.OnClick requires an explored target and the game's recipient checks."),
            ["OrderAcknowledgePing"] = ("map_ping", "PingPin_StackItem.DismissButton_Click acknowledges only pings received by this seat."),
            ["OrderDestroyPing"] = ("map_ping", "PingPin_StackItem.DismissButton_Click withdraws only this seat's own ping."),
            ["OrderSetTradeResourceAccessCount"] = ("trade_buy", "TradePopup.ConfirmButton_LeftClick sets an explicit new total for a single resource."),
            ["OrderBuyAllTradeResourceAccesses"] = ("trade_buy", "Players choose the category explicitly with BuyAllLuxuriesToggle or BuyAllStrategicsToggle."),
            ["OrderEnqueueTechnology"] = ("research_queue add / top", "TechnologyItem_Switch in TechnologyScreen or TechnologyWindow."),
            ["OrderMoveTechnologyInQueue"] = ("research_queue move", "Specify the source and destination in the same queue. The game adjusts related entries."),
            ["OrderRemoveTechnologyAt"] = ("research_queue remove", "TechnologyScreen.TechnologyItem_Switch 006C removes a row from this seat's queue."),
            ["OrderRemoveTechnologyByName"] = ("Bridge remove_technology", "TechnologyWindow.TechnologyItem_Switch 00B9 does not establish a model tool for removing technologies by name."),
            ["OrderMakeNarrativeEventChoice"] = ("resolve_event", "The seat must have received the event and the chosen option must still be available. Notification edits are prohibited.")
        };

    public static readonly HashSet<string> SystemInternal = new(StringComparer.Ordinal)
    {
        "OrderBattleForceNextState", "OrderBattleStopWaitingForThirdPartyReinforcement",
        "OrderBattleUnitActionServerAcknowledge", "OrderCancelAction", "OrderContinueGotoAction",
        "OrderForceFinishTurn", "OrderSetControlledByHuman", "OrderWaitForOrderReplication"
    };

    public static readonly IReadOnlyDictionary<string, (string Tag, string Path, string Why)> Requests =
        new Dictionary<string, (string Tag, string Path, string Why)>(StringComparer.Ordinal)
        {
            ["RequestBattleUnitActionAt"] = ("Seat-bound evaluation", "Registered tactical requests only", "EvaluateBattleUnitActionAt 0024 reads the desktop seat. BattleQueryViewer checks the same request object, battle, unit, tile, turn and load. Never reuse an unmatched result."),
            ["RequestWarScoreBreakdown"] = ("Bilateral evaluation", "Direct belligerents only", "UI.TryBindRequest 005B supplies desktop context. SimulationEvaluator.Evaluate 0006 and 0012 read MyEmpireIndex and OtherEmpireIndex. WarDiplomacyDetails binds both empires."),
            ["RequestBattleReload"] = ("Reload changes game state", "Never use as a query", "A native timeout or debug action can trigger ProcessBattleReloadRequest. It can resend client acknowledgements at 00AB and 00D0, then clear reports and reload the state machine at 00ED–00FE."),
            ["RequestAllTechnologies"] = ("Existing seat-specific reading", "Research panel", "SocietyWondersEventsExtractor reads this seat's AllTechnologies. SciencePrerequisites and ScienceQueueFacts supply prerequisites and queue data. Full UI parity is unverified."),
            ["RequestNarrativeEventLocalizedStringParameters"] = ("Existing seat-specific reading", "Event details", "InspectNarrativeEvent reads localized parameters for the selected event. No separate constructor site found."),
            ["RequestConstructibleEffectEvaluation"] = ("Indirect effect mapping", "Definition inspector", "EffectMapperAccess.CreateConstructibleSpec calls GetConstructibleEffects."),
            ["RequestSimulationEventEffectsEvaluation"] = ("Indirect effect mapping", "Definition inspector", "EffectMapperAccess.CreateSimulationEventSpec calls GetSimulationEventEffectsEvaluation."),
            ["RequestStatusInfosEffectsPreview"] = ("Indirect effect mapping", "Definition inspector", "Count EffectMapperAccess.CreateStatusPreviewSpec separately from RequestStatusInfosEffectsEvaluation."),
            ["RequestUnlockEmpireBonusEffectEvaluation"] = ("Indirect effect mapping", "Definition inspector", "EffectMapperAccess binds GetUnlockEmpireBonusEffects."),
            ["RequestWorldPositionEvaluation"] = ("Unsafe for individual seats", "No general position queries", "SimulationEvaluator.Evaluate 0021 and 0339 read the desktop empire. NativeExtrasPreviews blocks this request."),
            ["RequestBattleWorldPositionEvaluation"] = ("Unsafe for individual seats", "No general position queries", "SimulationEvaluator.Evaluate 0021 reads the desktop empire. NativeExtrasPreviews blocks this request."),
            ["RequestChangeVisibilityStatus"] = ("Rendering", "Native rendering only", "TileInfoToConstHexBufferProvider.SendVisibilityRequestIFN provides no evidence for a standalone player query."),
            ["RequestNewWorld"] = ("Rendering", "Native rendering only", "The name TileInfoToConstHexBufferProvider.SendRequestIFN establishes neither game creation nor permission to query the world."),
            ["RequestLoadGameSaveDescriptor"] = ("Session and saves", "Host only", "Save list metadata is unavailable to participating seats."),
            ["RequestLoadLastAutoSave"] = ("Session and saves", "Native synchronization only", "EndTurnWindow_SyncLight.OnResync changes the loaded session."),
            ["RequestSave"] = ("Session and saves", "Host only", "GameManager.SaveGame writes a save file."),
            ["RequestColorPaletteUpdate"] = ("Session and saves", "Native settings only", "SaveColors updates player settings outside strategic play."),
            ["RequestInstantBattleResultPrediction"] = ("Built-in AI", "Unavailable", "Only AI prediction was found. Keep RequestInstantBattleResult separate and do not substitute this request."),
            ["RequestControlBannerSocietyTooltip"] = ("Existing seat-specific reading", "Society panel and tooltips", "ControlBannerSocietyTooltipBrick 0011 and the society dialog Refresh 0041 use this seat. CultureManager.FillTerritoryInfluencedCountByEmpireIndex 003F and ProcessRequestControlBannerSocietyTooltip 0030 read InfluencerBeliefIndex. AI.Synchronize 016C copies the count to CulturallyControlledTerritoryCount. Check the scenario and button conditions."),
            ["RequestResourceEffectEvaluation"] = ("Unsafe for individual seats", "No general resource evaluation", "SimulationEvaluator.Evaluate 0005 uses the desktop empire. Offset 01C5 includes global resource totals. Do not forward the raw result."),
            ["RequestSimulationEventEffectsMultipleEvaluations"] = ("Seat-bound evaluation", "cultures / legacy_current", "EmpireScreen_LegacyTraitItem.BindLegacyTraits 00E9–0106 handles multiple items only. Require this seat's full visible menu of earned traits for the current era. Allow only descriptors and cost branches without dynamic callbacks. Preserve native titles, effects and order."),
            ["RequestTerritoryStealthDetection"] = ("Unverified route withdrawn", "No itemized breakdown", "StealthTerritoryDetectionTooltipBrick.Bind 001E creates a request. The territory pin supplies only ITerritoryIndexProvider. The additional tooltip interface is unverified. Historical replay still recognizes this route."),
            ["StealthTerritoryDetectionDetailsRequest"] = ("Native territory pin details", "territories / stealth", "Check era availability, exploration and a selectable center for this seat. Use the two native panel formats. Skip duplicate viewer rows, zero enemy values and entries with unverified identities."),
            ["StealthDetectionAtRequest"] = ("Unverified tooltip", "Review required", "TileStealthDetectionAsyncOperation involves tile visibility. A constructor alone cannot authorize a detection query."),
            ["RequestDump"] = ("Diagnostics or editing", "Unavailable", "Diagnosis, debugging, resets and exports do not establish player decisions."),
            ["RequestExportScenario"] = ("Diagnostics or editing", "Unavailable", "Diagnosis, debugging, resets and exports do not establish player decisions."),
            ["RequestForceNetworkDesynchronization"] = ("Diagnostics or editing", "Unavailable", "Diagnosis, debugging, resets and exports do not establish player decisions."),
            ["RequestNetworkDesynchronizationReport"] = ("Diagnostics or editing", "Unavailable", "Diagnosis, debugging, resets and exports do not establish player decisions."),
            ["RequestOrderStatisticsReset"] = ("Diagnostics or editing", "Unavailable", "Diagnosis, debugging, resets and exports do not establish player decisions."),
            ["SelectEntityForDebuggerRequest"] = ("Diagnostics or editing", "Unavailable", "Diagnosis, debugging, resets and exports do not establish player decisions."),
            ["RequestBattleAttackFailureFlags"] = ("Related preview", "Tactical preview", "The seat's tactical cursor already uses RequestBattleActionPreview. Field equivalence is unverified."),
            ["RequestBattleAttackInfo"] = ("Related preview", "Tactical preview", "The seat's tactical cursor already uses RequestBattleActionPreview. Field equivalence is unverified."),
            ["RequestBattleMoveAndAttackFailureFlags"] = ("Related preview", "Tactical preview", "The seat's tactical cursor already uses RequestBattleActionPreview. Field equivalence is unverified."),
            ["RequestRansackPreview"] = ("Related preview", "Ransack preview", "Specific targets and trade nodes have preview paths. A general substitute is unverified."),
            ["RequestSettlementStartingPackageEffectsEvaluation"] = ("Unsafe for individual seats", "Direct evaluation prohibited", "SimulationEvaluator.Evaluate 0011 reads the desktop empire. Do not infer starting buildings from another seat's city abilities."),
            ["RequestDiplomaticAbility"] = ("No direct constructor", "Review required", "A handler exists. This request is distinct from RequestDiplomaticAbilityEffectEvaluation.")
        };
}
