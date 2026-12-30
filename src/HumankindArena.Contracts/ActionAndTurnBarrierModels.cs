using System;
using System.Collections.Generic;

namespace HumankindArena.Contracts
{
    public sealed class GameActionCommandDto
    {
        public string ActionId { get; set; } = string.Empty;
        public string ActionType { get; set; } = string.Empty;
        public Dictionary<string, string> Parameters { get; set; } = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
    }

    public sealed class GameActionBatchRequest
    {
        public int? ExpectedTurn { get; set; }
        public List<GameActionCommandDto> Commands { get; set; } = new List<GameActionCommandDto>();
    }

    /// <summary>Original empire-wide event fields. The participation row identity
    /// stays separate from this parent project and its payment.</summary>
    public sealed class OwnProjectBuyoutDto
    {
        public string DefinitionName {get;set;}
        public string Status {get;set;}
        public string BuyOutType {get;set;}
        public string FailureFlags {get;set;}
        public decimal? PopulationBoughtOutPaidExact {get;set;}
    }

    /// <summary>One viewer-owned construction observed at the native completion
    /// callback inside this order. No unit identity or payment is inferred.</summary>
    public sealed class OwnBuyoutCompletionDto
    {
        public string ActionId {get;set;}
        public string GameId {get;set;}
        public string LoadId {get;set;}
        public int? ViewerEmpireIndex {get;set;}
        public int? Turn {get;set;}
        public ulong SettlementGuid {get;set;}
        public ulong ConstructionId {get;set;}
        public string DefinitionName {get;set;}
        public int? TileIndex {get;set;}
        public string OrderType {get;set;}
        public string OrderCurrencyType {get;set;}
        // The shared-project processor does not mark the local queue row complete.
        // Its completion has separate evidence. Never synthesize the four local fields.
        public OwnProjectBuyoutDto Project {get;set;}
        public string HasBeenBuyWith {get;set;}
        // Arguments observed at the actual Pay / InvestPopulation call and
        // confirmed against that department's balance across that call alone.
        // Null is unavailable or inapplicable. It is never a quoted amount.
        public decimal? MoneyPaidExact {get;set;}
        public decimal? InfluencePaidExact {get;set;}
        public int? PopulationInvested {get;set;}
        // Completion-time charges observed inside OnConstructionCompleted (after BuyoutConstruction marks the row):
        // e.g. unit PopulationCost via InvestPopulation and shared/allied MoneyCompletionCost via Treasury.Pay.
        public decimal? CompletionMoneyPaidExact {get;set;}
        public decimal? CompletionPopulationInvestedExact {get;set;}
        public bool? HasBeenBoughtOut {get;set;}
        public bool? Completed {get;set;}
        public string FailureFlags {get;set;}
    }

    /// <summary>Units verified as removed from this seat by the exact native
    /// order processor. Ground and air formations have distinct native events.</summary>
    public sealed class OwnDisbandReceiptDto
    {
        public string ActionId {get;set;}
        public string OrderType {get;set;}
        public string GameId {get;set;}
        public string LoadId {get;set;}
        public int? ViewerEmpireIndex {get;set;}
        public int? Turn {get;set;}
        public ulong ArmyGuid {get;set;}
        public ulong? SquadronGuid {get;set;}
        public string SquadronEvent {get;set;}
        public int? TileIndex {get;set;}
        public ulong[] RemovedUnitGuids {get;set;}
        public int? UnitsBefore {get;set;}
        public int? UnitsRemaining {get;set;}
        public string ReleaseType {get;set;}
    }

    /// <summary>One own deployment end, scoped to the actual order and
    /// newly appended report event. No foreign readiness or roster.</summary>
    public sealed class ObservedDeploymentEnd
    {
        public string ActionId {get;set;}
        public BattleCellRequest Selection {get;set;}
        public int? SelectionFrame {get;set;}
        public int? ObservedAtFrame {get;set;}
        public string OwnGroupRole {get;set;}
        public string EventType {get;set;}
        public int? EmpireIndex {get;set;}
        public bool? DeploymentReady {get;set;}
    }

    public sealed class GameActionResultDto
    {
        public string ActionId { get; set; } = string.Empty;
        public string ActionType { get; set; } = string.Empty;
        public bool Succeeded { get; set; }
        public string OrderType { get; set; } = string.Empty;
        // Compatibility disposition used by the host. For a native verdict use
        // PostOrderResponse and its exact value only. Bridge refusals are local.
        public string OrderResponse { get; set; } = string.Empty;
        // Populated only for a completed PostOrderTicket. Local checks and timeouts have no engine response.
        public string PostOrderResponse { get; set; }
        public byte? PostOrderResponseValue { get; set; }
        public string Message { get; set; } = string.Empty;
        public double DurationMs { get; set; }
        public double? RoundTripMs { get; set; }
        public string VerificationMessage {get;set;}

        // Batch 1 (P0-A): three-state outcome so a Timeout / unverified order is never reported as a hard failure.
        public OrderOutcomeKind OutcomeKind { get; set; } = OrderOutcomeKind.Failed;
        public bool IsTimeout { get; set; }
        public string EngagementReceipt {get;set;}
        /// <summary>Exact own selection whose native handler appended EndEmpireRound. Null if unobserved.</summary>
        public BattleCellRequest ObservedEndRound {get;set;}
        public ObservedDeploymentEnd ObservedEndDeployment {get;set;}
        public ObservedBattleDeath ObservedTargetDeath {get;set;}
        public ObservedBattleImpact ObservedTargetImpact {get;set;}
        public ObservedBattleMove ObservedBattleMove {get;set;}
        public ObservedWallBreach ObservedWallBreach {get;set;}
        /// <summary>Own acknowledged map message, bound to a live allocation and this seat.</summary>
        public string ObservedPingAcknowledgement {get;set;}
        public ObservedAirMission ObservedAirReport {get;set;}
        public OwnBuyoutCompletionDto ObservedBuyout {get;set;}
        public OwnDisbandReceiptDto ObservedDisband {get;set;}
        /// <summary>Exact observed reduction of this buyer's previously held license to zero.</summary>
        public OwnLicenseChangeDto ObservedLicenseChange {get;set;}
        /// <summary>Target at dispatch, bound to this player's order. No later position is read.</summary>
        public int? SubmittedTargetTile {get;set;}
        public string SubmittedTargetKind {get;set;}
        public ulong? SubmittedVisibleSettlement {get;set;}
        public string PathResultStatus {get;set;}

        // Null means the ticket or a safe native check supplied no flag observation.
        public List<string> EngineFailureFlags {get;set;}
        public List<OrderValidationReading> ValidationReadings {get;set;}
        public int? ValidationFrame {get;set;}
        public string ValidationStatus {get;set;}
        public string FailureCode {get;set;}
    }

    public sealed class OrderValidationReading
    {
        public string Source {get;set;}
        public bool? Accepted {get;set;}
        public ulong? OwnUnitId {get;set;}
        // -1 is the native local provider. Null means no unique provider was observed.
        public int? ProviderEmpireIndex {get;set;}
        public List<EngineFlags> Masks {get;set;}
        public EngineFlags Conditions {get;set;}
        public CampPlacementPriceDto CampPrice {get;set;}
    }

    public sealed class GameActionBatchResponse
    {
        [NativeSentinel("Unset/invalid actor empire index sentinel (-1 = unknown/unbound).")]
        public int EmpireIndex { get; set; } = -1;
        public int Turn { get; set; }
        public int TotalCommands { get; set; }
        public int SucceededCount { get; set; }
        public int FailedCount { get; set; }
        public bool EmpireMarkedReady { get; set; }
        public List<GameActionResultDto> Results { get; set; } = new List<GameActionResultDto>();
    }

    public sealed class TurnBarrierConfigDto
    {
        public bool Enabled { get; set; }
        public List<int> LlmControlledEmpireIndices { get; set; } = new List<int>();
        public bool HoldTurnUntilLlmReady {get;set;}
        public bool SuppressNativeAiBrainOnLlmEmpires {get;set;}
        public bool EnableTacticalBattles { get; set; }
        public bool RequireManualBattles {get;set;}
        public bool AutoDelegateActiveBattlesOnEndTurn {get;set;}
    }

    public sealed class TurnBarrierConfigUpdateRequest
    {
        public bool? Enabled { get; set; }
        public List<int> LlmControlledEmpireIndices { get; set; }
        public bool? HoldTurnUntilLlmReady { get; set; }
        public bool? SuppressNativeAiBrainOnLlmEmpires { get; set; }
        public bool? EnableTacticalBattles { get; set; }
        public bool? RequireManualBattles {get;set;}
        public bool? AutoDelegateActiveBattlesOnEndTurn { get; set; }
    }

    public sealed class TurnBarrierEmpireStateDto
    {
        public int EmpireIndex { get; set; }
        public string EmpireName { get; set; } = string.Empty;
        public bool IsAlive { get; set; }
        public bool IsLlmControlled { get; set; }
        public bool HasSubmittedEndTurnForCurrentTurn { get; set; }
        public bool? IsEngineReady { get; set; }
        // The UI reports a lock, not a count of causes. Retained for existing recordings.
        public int? MandatoryBlockerCount { get; set; }
        public bool? IsLockedByMandatories { get; set; }
        public long BlockedOrderEmpireReadyCount { get; set; }
        public long SuppressedAiBrainRunCount { get; set; }
    }

    // Host-only observations scoped to one loaded game. No participant
    // identifiers, private order details or battle locations are exposed here.
    public sealed class ManualBattleWaitStatusDto
    {
        public bool HookBound { get; set; }
        public bool Enabled { get; set; }
        public long Checks { get; set; }
        public long WaitPasses { get; set; }
        public long Windows { get; set; }
        public long Released { get; set; }
        public long ReadFailures { get; set; }
        public long ObservedForcedReleases { get; set; }
        public bool? WaitingAtLastCheck { get; set; }
        public int? LastCheckedTurn { get; set; }
    }

    public sealed class TurnBarrierStatusDto
    {
        public string GameId { get; set; }
        public string LoadId { get; set; }
        public int? SandboxFrame { get; set; }
        public int? Turn { get; set; }
        public bool BarrierEnabled { get; set; }
        public bool? SnapshotReadable { get; set; }
        public string SnapshotUnavailableReason { get; set; }
        public ManualBattleWaitStatusDto ManualBattleWait {get;set;}
        public bool AllLlmEmpiresReady { get; set; }
        public PreArmTurnBarrierProofDto PreArmProof { get; set; }
        public TurnBarrierConfigDto Config { get; set; } = new TurnBarrierConfigDto();
        public List<TurnBarrierEmpireStateDto> Empires { get; set; } = new List<TurnBarrierEmpireStateDto>();
    }

    public sealed class DiplomaticTelegramDto
    {
        // A delivered copy belongs only to this mailbox and this load. The
        // independent spectator journal carries no player mailbox authority.
        public int? MailboxEmpireIndex { get; set; }
        public string MailboxLoadId { get; set; }
        public long TelegramId { get; set; }
        public int Turn { get; set; }
        public DateTimeOffset CreatedAtUtc { get; set; }
        public int SenderEmpireIndex { get; set; }
        public string SenderEmpireName { get; set; } = string.Empty;
        [NativeSentinel("Telegram recipient empire index sentinel (-1 = broadcast/unknown).")]
        public int RecipientEmpireIndex { get; set; } = -1;
        public bool IsPublicBroadcast { get; set; }
        public string Subject { get; set; } = string.Empty;
        public string Message { get; set; } = string.Empty;
    }

    public sealed class SendTelegramRequest
    {
        [NativeSentinel("Unset sender empire index sentinel (-1 = unknown/unbound).")]
        public int SenderEmpireIndex { get; set; } = -1;
        // Broadcast requires an explicit -1. A missing field must never publish private text.
        public int? RecipientEmpireIndex { get; set; }
        public string Subject { get; set; } = string.Empty;
        public string Message { get; set; } = string.Empty;
    }

    public sealed class TelegramFeedDto
    {
        // Feed provenance only. A player message ID is local to its mailbox.
        // The separate observer sequence is never a player selection key.
        public string GameId { get; set; }
        public string LoadId { get; set; }
        public string Audience { get; set; }
        public int? SinceTurn { get; set; }
        public int? NumberOfMajorEmpires { get; set; }
        public int? Turn { get; set; }
        public int? ViewerEmpireIndex { get; set; }
        public int? TotalCount { get; set; }
        public List<DiplomaticTelegramDto> Telegrams { get; set; } = new List<DiplomaticTelegramDto>();
    }

    public sealed class EmpireMemoryScratchpadDto
    {
        [NativeSentinel("Unset scratchpad owner empire index sentinel (-1 = unknown/unbound).")]
        public int EmpireIndex { get; set; } = -1;
        public int UpdatedTurn { get; set; }
        public string StrategicGoals { get; set; } = string.Empty;
        public string GrudgeAndPromiseLedger { get; set; } = string.Empty;
        public List<string> RecentTurnNotes { get; set; } = new List<string>();
    }

    public sealed class UpdateScratchpadRequest
    {
        public string StrategicGoals { get; set; }
        public string GrudgeAndPromiseLedger { get; set; }
        public string TurnNote { get; set; }
    }

    /// <summary>Player cursor parameters only. Omitted options are read from the game's current cursor parameters.</summary>
    public sealed class RouteOptions
    {
        public int? MaxTurns {get;set;}
        public int? ForcedPenultimateTile {get;set;}
        public bool? AcceptFriendlyAtDestination {get;set;}
        public bool? AcceptHostileAtDestination {get;set;}
        public bool? OneStepBeforeDestinationMustBeStoppable {get;set;}
        public bool? LastTransitionShouldNotEmbarkOrDisembark {get;set;}
        public bool? AcceptDirectTransition {get;set;}
    }

    public sealed class RoutePreviewRequestDto
    {
        public string LoadId {get;set;}
        public int? ExpectedTurn {get;set;}
        public RouteOptions Options {get;set;}
        public ulong ArmyGuid { get; set; }
        [NativeSentinel("Unset expected origin tile index sentinel (-1 = unspecified/unavailable).")]
        public int ExpectedOriginTileIndex { get; set; } = -1;
        [NativeSentinel("Unset target tile index sentinel (-1 = unspecified/unavailable).")]
        public int TargetTileIndex { get; set; } = -1;
    }

    public sealed class RoutePreviewResponseDto
    {
        public string LoadId {get;set;}
        public int? Turn {get;set;}
        public RouteOptions EffectiveOptions {get;set;}
        public string RequestStatus {get;set;}
        public string PathResultStatus {get;set;}
        public string AStarResultStatus {get;set;}
        [NativeSentinel("Unset viewer empire index sentinel (-1 = unknown/unbound).")]
        public int ViewerEmpireIndex { get; set; } = -1;
        public bool Succeeded { get; set; }
        public ulong ArmyGuid { get; set; }
        [NativeSentinel("Native invalid origin tile index sentinel (-1 = unavailable).")]
        public int OriginTileIndex { get; set; } = -1;
        [NativeSentinel("Native invalid target tile index sentinel (-1 = unavailable).")]
        public int TargetTileIndex { get; set; } = -1;
        public int TotalSteps { get; set; }
        public int? TurnsRequired { get; set; }
        public List<int> StepTileIndices { get; set; } = new List<int>();
        public string Message { get; set; } = string.Empty;

        // Batch 1 (P0-A): per-step route detail for the viewer only; truncated at the fog-of-war frontier.
        public List<RouteStepDto> Steps { get; set; } = new List<RouteStepDto>();
        public bool TruncatedByUnexplored { get; set; }
        /// <summary>Only the player's known terrain may be used. No current route costs under fog.</summary>
        public bool TerrainOnly { get; set; }
        [NativeSentinel("Native invalid or absent unexplored boundary tile index sentinel (-1 = none/unknown).")]
        public int UnexploredBoundaryTileIndex { get; set; } = -1;
    }

    /// <summary>
    /// One step of a previewed army route. Only steps inside the viewer's explored fog are populated;
    /// unexplored steps are never emitted and <see cref="RoutePreviewResponseDto.UnexploredBoundaryTileIndex"/>
    /// marks the last explored tile on the frontier.
    /// </summary>
    public sealed class RouteStepDto
    {
        public int StepIndex { get; set; }
        [NativeSentinel("Native invalid route step tile index sentinel (-1 = unavailable).")]
        public int TileIndex { get; set; } = -1;
        public int Column { get; set; }
        public int Row { get; set; }
        public int TurnIndex { get; set; }
        public decimal? TransitionCost {get;set;}
        public int? TransitionCostRaw {get;set;}
        public string TransitionFlags {get;set;}
        public string DestinationFlags {get;set;}
        // Read-only compatibility with archived paths. The game returns no remaining MP per step.
        public float? EnterCostMp { get; set; }
        public float? RemainingMpAfter { get; set; }
        public bool? ConsumesRemainingMovement { get; set; }
        public bool? RequiresFullMovement { get; set; }
        public bool? CrossesRiver { get; set; }
        public bool IsEmbarkation { get; set; }
        public bool IsExplored { get; set; }
    }

    public sealed class BridgeFeedbackRecordDto
    {
        public long FeedbackId { get; set; }
        public DateTimeOffset TimestampUtc { get; set; }
        public int Turn { get; set; }
        public int EmpireIndex { get; set; }
        public string FactionName { get; set; } = string.Empty;
        public int RoundIndex { get; set; }
        public string Type { get; set; } = string.Empty;
        public string Severity { get; set; } = string.Empty;
        public string Target { get; set; } = string.Empty;
        public string Issue { get; set; } = string.Empty;
        public string Suggestion { get; set; } = string.Empty;
        public string LastToolContext { get; set; } = string.Empty;
    }
}
