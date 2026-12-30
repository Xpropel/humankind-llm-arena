using System.Collections.Generic;

namespace HumankindArena.Contracts
{
    public sealed partial class MilitaryCompleteState
    {
        public float? TotalCombatStrength { get; set; }
        public float? GroundCombatStrength { get; set; }
        public float? NavalCombatStrength { get; set; }
        public float? AerialCombatStrength { get; set; }
        public float? ArmyMaximumSize { get; set; }
        public float? ArmyReinforcementCap { get; set; }
        public int OwnArmyCount { get; set; }
        public int VisibleForeignArmyCount { get; set; }

        // v0.6.5 (P1-8 render): true list totals before any renderer/extractor cap; -1 = unknown.
        [NativeSentinel("Non-native Bridge pre-cap own armies count sentinel (future int? v2 candidate; -1 = unknown, list may be capped).")]
        public int OwnArmiesTotalCount { get; set; } = -1;
        [NativeSentinel("Non-native Bridge pre-cap visible foreign armies count sentinel (future int? v2 candidate; -1 = unknown, list may be capped).")]
        public int VisibleForeignArmiesTotalCount { get; set; } = -1;
        [NativeSentinel("Non-native Bridge pre-cap visible foreign army units count sentinel (future int? v2 candidate; -1 = unknown).")]
        public int ForeignArmyUnitsTotalCount { get; set; } = -1;

        public List<ArmyCompleteState> OwnArmies { get; set; } = new List<ArmyCompleteState>();
        public List<ArmyCompleteState> VisibleForeignArmies { get; set; } = new List<ArmyCompleteState>();
        public List<BattleCompleteState> ActiveBattles { get; set; } = new List<BattleCompleteState>();

        /// <summary>
        /// Batch 2 (P0-B): global ActiveSieges from <c>GameSnapshot.PresentationData.SiegeInfo</c>,
        /// filtered by the Bridge to (a) sieges the viewer is besieger/defender of, full fields, and
        /// (b) sieges on a tile the viewer currently sees (third party, visible fields only).
        /// A siege on an unseen tile is dropped entirely — including its count.
        /// </summary>
        public List<SiegeSummaryDto> ActiveSieges { get; set; } = new List<SiegeSummaryDto>();
        // Era 5-6 Air Force, Strategic Strike Infrastructure & Active Overtime Map Ops
        public List<SquadronCompleteState> OwnSquadrons { get; set; } = new List<SquadronCompleteState>();
        public List<SquadronCompleteState> VisibleForeignSquadrons { get; set; } = new List<SquadronCompleteState>();
        public List<int> AirportTileIndices { get; set; } = new List<int>();
        public List<int> MissileSiloTileIndices { get; set; } = new List<int>();
        public List<int> TrainStationTileIndices { get; set; } = new List<int>();
        public float? AirportUseOilPrerequisite { get; set; }
        public List<VisibleStrikeSite> VisibleStrikeSites {get;set;}=new List<VisibleStrikeSite>();
        public List<PendingReportAck> ReportAcknowledgements {get;set;}=new List<PendingReportAck>();
        public List<OwnStrikeReport> OwnStrikeReports { get; set; } = new List<OwnStrikeReport>();
        public List<NuclearStrikeDto> ActiveNuclearStrikes { get; set; } = new List<NuclearStrikeDto>();
        public List<ActiveRansackDto> ActiveRansacks { get; set; } = new List<ActiveRansackDto>();
        /// <summary>Completed own operations still held in the live native pool. Never actionable.</summary>
        public List<ActiveRansackDto> CompletedRansacks { get; set; } = new List<ActiveRansackDto>();
        public List<ActiveInfiltrationDto> ActiveInfiltrations { get; set; } = new List<ActiveInfiltrationDto>();
        public List<ActiveTradeTheftDto> ActiveTradeThefts { get; set; } = new List<ActiveTradeTheftDto>();
    }
    /// <summary>
    /// Own-army position and status reported by the engine. Absent on legacy snapshots and foreign rows.
    /// Healing area is a positional fact, not proof that an instant heal order is legal.
    /// </summary>
    public sealed partial class OwnArmyConditionDto
    {
        public bool InHealingArea { get; set; }
        public bool CanTrespass { get; set; }
        public bool TrespassingDemilitarized { get; set; }
        public bool IsOutlaw { get; set; }
        public string BattleRole { get; set; } = string.Empty;
        // Only present when the live ArmyInfo slot matches this owner, army and tile.
        public string AwakeState { get; set; }
        public bool? HasGoToAction { get; set; }
        public bool? CanFurtherGoToAction { get; set; }
        public bool? IsLockedByBattle { get; set; }
        public float? HealthRegen { get; set; }
        public float? AttritionDamageRatio { get; set; }
        public float? TrespassingDamageRatio { get; set; }
        public float? StealthRegen { get; set; }
        public int? TurnsToReplenishStealth { get; set; }
        public int? TurnsToDepleteStealth { get; set; }
        public string StealthRegenFailures { get; set; } = string.Empty;
    }

    public sealed partial class ArmyCompleteState
    {
        public ulong ArmyGuid { get; set; }
        public int OwnerEmpireIndex { get; set; }
        public string Name { get; set; }
        public int Column { get; set; }
        public int Row { get; set; }
        public int TileIndex { get; set; }
        public int TerritoryIndex { get; set; }
        public string State { get; set; }
        public string Flags { get; set; }
        public float? CombatStrength { get; set; }
        public decimal? CombatStrengthExact { get; set; }
        public float? HealthRatio { get; set; }
        public float? MovementSpeed { get; set; }
        public float? AttackRange { get; set; }
        public float? Upkeep { get; set; }
        public decimal? UpkeepExact { get; set; }
        public float? StealthValue { get; set; }
        public float? StealthMax { get; set; }
        public float? StealthDetection { get; set; }
        public bool? IsLocked { get; set; }
        public bool? IsAutoExplore { get; set; }
        public bool IsOnWater { get; set; }
        public bool CanMoveOnWater { get; set; }
        public bool CanLostAtSea { get; set; }
        public string SpawnType { get; set; } = string.Empty;
        public bool IsNomadic { get; set; }
        // v0.6.9 (#2 / FB#2): Neolithic nomadic army growth bar (strictly own nomadic armies; -1 = unknown / non-nomadic / foreign).
        public float? NomadicGrowthStock { get; set; }
        public float? NomadicGrowthLimit { get; set; }
        public bool IsMercenary { get; set; }
        public bool IsTrespassing { get; set; }
        public OwnArmyConditionDto OwnCondition { get; set; }
        public bool IsRetreating { get; set; }
        public bool? IsInvisible { get; set; }
        public bool IsDiplomat { get; set; }
        public bool HasDiplomat { get; set; }
        public bool? IsIntelGatherer { get; set; }
        public bool IsSquadronOnAirfield { get; set; }
        public ulong? AircraftCarrierArmyGuid { get; set; }
        /// <summary>Global allocation index, exposed only in a host-only snapshot.</summary>
        public int? NativeBattleIndex { get; set; }
        /// <summary>Index into this viewer’s ActiveBattles. No relation to the global allocation order.</summary>
        public int? ViewerBattleSlot { get; set; }
        public int? TurnsBeforeDyingInDeepWater { get; set; }
        public bool? IsLostAtSea { get; set; }
        public bool? IsLostAtSeaFatal { get; set; }
        public float? LostAtSeaDamageRatio { get; set; }
        public int? GoToDestinationTileIndex { get; set; }
        public int? GoToDestinationTurn { get; set; }
        public string ActiveOvertimeAction { get; set; }
        public int? OvertimeRemainingTurns { get; set; }
        public int? OvertimeTurnsEstimatedAtStart { get; set; }
        /// <summary>Target army’s current empire-level attack authorization. No specific attacker or route is implied.</summary>
        public bool? CanBeAttackedByViewer { get; set; }
        public bool? CanHealNow { get; set; }
        public float? HealCost { get; set; }
        public decimal? HealCostExact {get;set;}
        public List<EngineFlags> HealMasks {get;set;}
        public List<EngineFlags> UpgradeMasks {get;set;}
        public bool? HealCostKnown { get; set; }
        public string HealFailureReason { get; set; } = string.Empty;

        // Batch 2 (P0-B): real engine upgrade/heal legality (own armies only; desensitized for foreign).
        // Flags strings are engine enum names ("None" / bit names); empty = engine flags unavailable.
        public bool? CanUpgradeAnyNow { get; set; }
        public int? UpgradeReadyUnitCount { get; set; }
        public int? UpgradeCandidateUnitCount { get; set; }

        /// <summary>True when at least one upgrade is affordable but the whole set is not.</summary>
        public bool? UpgradeBudgetLimited { get; set; }

        /// <summary>Money cost of the entire set before the treasury limit. -1 = unknown.</summary>
        public float? UpgradeTotalCost { get; set; }

        /// <summary>Engine <c>ArmyActionFailureFlags</c> names for upgrade; empty = unknown/none.</summary>
        public string UpgradeFailureFlags { get; set; } = string.Empty;

        /// <summary>Engine <c>ArmyActionFailureFlags</c> names for heal; empty = unknown/none.</summary>
        public string HealFailureFlags { get; set; } = string.Empty;

        /// <summary>True when <c>HasUpgradeUnitAbilityAt(armyTile)</c> (upgrade-right position).</summary>
        public bool? HasUpgradeRightHere { get; set; }

        public List<string> AvailableUnitTags { get; set; } = new List<string>();

        public List<UnitCompleteState> Units { get; set; } = new List<UnitCompleteState>();

        // v0.6.5 (P0-4 / SRC-006): viewer-relative attack-preview targetability facts, filled for
        // VISIBLE FOREIGN armies (own armies keep the fail-closed defaults). These are preflight facts
        // only - the battle_preview tool must still ask the engine; a false value is never proof a
        // battle is impossible.
        public bool? IsAtWarWithViewer { get; set; }
        public bool? IsAdjacentToViewerArmy { get; set; }

        /// <summary>Minimum hex distance from any viewer-owned army; -1 = unknown.</summary>
        public int? MinDistanceToOwnArmy { get; set; }

        /// <summary>Unpopulated per-army on v0.6.17 (always <c>null</c>): attack-preview eligibility is pair-specific and requires explicit <c>battle_preview</c>; kept for legacy archive/binary compatibility.</summary>
        public bool? CanBeAttackPreviewTarget { get; set; }

        /// <summary>Unpopulated per-army on v0.6.17 (always empty). The live value is null. Only an explicit pair-specific <c>battle_preview</c> can report blockers.</summary>
        public string AttackPreviewUnavailableReason { get; set; }

        /// <summary>Current surface from AI.Army.IsOnWater (Land or Water).
        /// This is not a movement class or a verdict on attacking across a shoreline.</summary>
        public string Domain { get; set; } = string.Empty;

        /// <summary>
        /// v0.6.5 (P1-6 / SRC-011): engine <c>ArmyInfo.MercenaryDurationInTurns</c>; -1 = not a
        /// mercenary / unknown. Mercenary contracts also surface via <see cref="EconomyAndResourcesState.MercenaryInfos"/>.
        /// </summary>
        public int? MercenaryDurationInTurns { get; set; }

        /// <summary>v0.6.5 (P1-8 render): true unit count; -1 = unknown (the Units list may be capped).</summary>
        [NativeSentinel("Non-native Bridge pre-cap army unit count sentinel (future int? v2 candidate; -1 = unknown, Units list may be capped).")]
        public int UnitsTotalCount { get; set; } = -1;
    }

    public sealed partial class DiplomacyCompleteState
    {
        public int NumberOfWars { get; set; }
        public int NumberOfAlliances { get; set; }
        [NativeSentinel("Native invalid liege empire index sentinel (-1 = no liege/unknown).")]
        public int LiegeEmpireIndex { get; set; } = -1;
        public bool HasConsulate { get; set; }
        public bool? ExpansionActive { get; set; }
        public DemilitarizationState Demilitarization { get; set; }
        public List<int> VassalEmpireIndices { get; set; } = new List<int>();
        public List<int> OwnDiplomaticBadges { get; set; } = new List<int>();
        public DiplomaticReputation OwnReputation { get; set; }

        public List<MajorDiplomaticRelationDto> MajorRelations { get; set; } = new List<MajorDiplomaticRelationDto>();
        /// <summary>Viewer responsible for the current grievance pool. -1 for pre-scope snapshots.</summary>
        [NativeSentinel("Unset grievance viewer empire index sentinel (-1 = unknown/unbound).")]
        public int GrievanceViewerEmpireIndex { get; set; } = -1;
        public List<GrievanceDto> Grievances { get; set; } = new List<GrievanceDto>();
        public List<DemandDto> Demands { get; set; } = new List<DemandDto>();
        public List<SurrenderPropositionDto> SurrenderPropositions { get; set; } = new List<SurrenderPropositionDto>();
        public List<GiftPropositionDto> PendingGifts { get; set; } = new List<GiftPropositionDto>();
        // Null in old snapshots or if the game did not supply a trade snapshot.
        public ViewerTradeNetworkDto TradeNetwork { get; set; }
        public List<MinorFactionRelationDto> KnownMinorFactions { get; set; } = new List<MinorFactionRelationDto>();
        public InternationalVoteStateDto InternationalCongress { get; set; } = new InternationalVoteStateDto();
    }

    public sealed partial class MajorDiplomaticRelationDto
    {
        public int OtherEmpireIndex { get; set; }
        public string OtherEmpireName { get; set; }
        public string OtherPersonaName { get; set; }
        public string OtherFactionName { get; set; }
        // A known embassy can briefly lack its peer entity. Era zero and an eliminated
        // empire are real observations, distinct from an unresolved peer.
        public int? OtherEraIndex { get; set; }
        public bool? OtherIsAlive { get; set; }
        /// <summary>Native IsFullyKnown for this directed embassy. A known one-way contact is false.</summary>
        public bool? IsFullyKnown { get; set; }

        public string DiplomaticState { get; set; }
        public int? TurnWhenStateBegun { get; set; }
        public EmbassyConflictDto Conflict { get; set; }
        // Absent for archived snapshots. False and zero are legitimate synchronized readings.
        public EmbassyAccessDto ViewerAccess { get; set; }
        public DiplomaticReputation PublicReputation { get; set; }
        public string ActiveAgreements { get; set; }
        public AgreementLevelsDto CurrentLevels { get; set; }
        public AgreementLevelsDto MaximumLevels { get; set; }
        public AgreementLevelsDto NextLevels { get; set; }
        public string HighestAllowedAgreements { get; set; }
        public float? MyWarSupport { get; set; }
        public bool? TheirWarSupportKnown { get; set; }
        // Direct, Linked, Unavailable, Transition, or None. Empty only on older recordings.
        public string WarScoreStatus { get; set; } = string.Empty;
        public float? TheirWarSupport { get; set; }
        public float? MyWarScore { get; set; }
        public float? TheirWarScore { get; set; }
        public float? MyLeverageStock { get; set; }
        public decimal? MyLeverageStockExact { get; set; }
        [NativeSentinel("Native invalid war starting turn sentinel (-1 = not at war/unknown).")]
        public int WarStartingTurn { get; set; } = -1;
        [NativeSentinel("Native invalid war initiator empire index sentinel (-1 = not at war/unknown).")]
        public int WarInitiatorEmpireIndex { get; set; } = -1;
        public string WarFlags { get; set; }

        // Batch 1 (P0-A): full War Support surface (AI.Data.DiplomaticEmbassy) + current-war War Score.
        // War start turn: reuse the pre-existing WarStartingTurn field above (same semantics, no duplicate).
        public float? WarSupportMaximum { get; set; }
        public float? WarSupportDeltaOverTime { get; set; }
        public float? WarSupportDeltaInstant { get; set; }
        public float? WarSupportMultiplier { get; set; }
        public float? WarSupportThresholdToDeclareFormalWar { get; set; }
        public decimal? CurrentInstantMoraleDelta { get; set; }
        public float? TurnsBeforeOutOfWarSupport { get; set; }
        public float? DeclareFormalWarMoralThreshold { get; set; }
        public decimal? DeclareSurpriseWarMoralThreshold { get; set; }
        /// <summary>This embassy's effective state, including vassal wars. Null if unavailable.</summary>
        public bool? IsAtWar { get; set; }
        public float? MyCurrentWarScore { get; set; }
        public float? TheirCurrentWarScore { get; set; }
        public decimal? MyCurrentWarScoreExact { get; set; }
        public decimal? TheirCurrentWarScoreExact { get; set; }
        public decimal? MySavedWarScoreFromPreviousConflictExact { get; set; }
        public decimal? TheirSavedWarScoreFromPreviousConflictExact { get; set; }

        // Batch 1 (P0-A): treaty propositions from emb.Relation.Treaty (Simulation.TreatyInfo + PropositionInfo).
        public List<PendingTreatyPropositionDto> PendingTreatyPropositions { get; set; } = new List<PendingTreatyPropositionDto>();

        public DiplomaticPropositionDto PendingAgreementProposition { get; set; }
        /// <summary>Legacy archive compatibility only (unpopulated by live v0.6.17 Bridge; live trade and demand state use <see cref="ExternalTrade"/> and <see cref="DiplomacyCompleteState.Demands"/>).</summary>
        public DemandPaymentDto IncomingPayment { get; set; }
        public List<DiplomaticActionOptionDto> AvailableActions { get; set; } = new List<DiplomaticActionOptionDto>();
        public OwnGiftDraftDto GiftDraft {get;set;}
        public List<GiftEntityOptionDto> GiftCandidates { get; set; } = new List<GiftEntityOptionDto>();
        /// <summary>Legacy archive compatibility only (left <c>null</c> by live v0.6.17 Bridge); live offers are structured in <see cref="ExternalTrade"/>.</summary>
        public List<string> TradeResourcesSummary { get; set; }
        public TradePartnerStateDto ExternalTrade { get; set; }
        public List<ConsulateAgreementDto> ConsulateAgreements { get; set; } = new List<ConsulateAgreementDto>();
        public ConsulatePropositionDto PendingConsulateProposition { get; set; }
        // Native influence quotes. The human panel and the order processor ask
        // different DiplomaticAction slots. Null means that source was unavailable.
        public decimal? ConsulatePanelProposeInfluence { get; set; }
        public decimal? ConsulateOrderProposeInfluence { get; set; }
        // Viewer-embassy failure matrix, including disabled and non-button cells.
        public List<ConsulateOption> ConsulateOptions { get; set; } = new List<ConsulateOption>();

        // v0.6.5 (P1-2 / SRC-020/021): viewer-embassy leverage / bribe / grievance-opportunity
        // surface (the human diplomacy screen the viewer already sees). Empty = none / not extracted;
        // never populated from foreign embassy data.
        // Current viewer embassy, independently of per-action history and effect duration.
        public bool? LeverageUsedThisTurn { get; set; }
        public List<LeverageActionDto> LeverageActions { get; set; } = new List<LeverageActionDto>();
        public List<BribeCostDto> BribeCosts { get; set; } = new List<BribeCostDto>();
        public List<GrievanceOpportunityDto> GrievanceOpportunities { get; set; } = new List<GrievanceOpportunityDto>();

        /// <summary>
        /// Engine <c>DiplomaticEmbassy.InstantMoraleGainByLeverageActionReduceWar</c> (morale/war-support
        /// reduction available by spending leverage). Unknown is null, including when -1 is a valid reduction.
        /// </summary>
        public float? InstantMoraleGainByLeverageActionReduceWar { get; set; }

        /// <summary>
        /// Engine <c>DiplomaticEmbassy.RenounceGrievanceLeveragePoint</c> (leverage points gained by
        /// renouncing a grievance). Missing amounts are null.
        /// </summary>
        public float? RenounceGrievanceLeveragePoint { get; set; }
        public decimal? RenounceGrievanceLeveragePointExact { get; set; }
    }

    public sealed partial class MinorFactionRelationDto
    {
        public int MinorEmpireIndex { get; set; }
        public string Name { get; set; }
        public string Status { get; set; }
        public int EraIndex { get; set; }
        public bool? IsPeaceful { get; set; }
        public float? RemainingLifeTurns { get; set; }
        public decimal? RemainingLifeTurnsExact { get; set; }
        public int? DeclineThresholdTurns { get; set; }
        public int? PatronageLevelForScore { get; set; }
        public List<MinorPatronageGroupDto> PatronageGroups { get; set; } = new List<MinorPatronageGroupDto>();
        public bool EnactedTreatiesKnown { get; set; }
        public bool? LiveTreatyQuotes { get; set; }
        public List<string> EnactedTreaties { get; set; } = new List<string>();
        public float? MyPatronageStock { get; set; }
        public decimal? MyPatronageStockExact { get; set; }
        public float? MyPatronageNet { get; set; }
        public decimal? MyPatronageNetExact { get; set; }
        public float? MyPatronageShare { get; set; }
        public decimal? MyPatronageShareExact { get; set; }
        public float? TotalPatronage { get; set; }
        public decimal? TotalPatronageExact { get; set; }
        public bool? SameReligion { get; set; }
        public bool? InInfluenceZone { get; set; }
        public string CurrentPermission { get; set; }
        public string PatronizeFailures { get; set; }
        public int? EnactedTreatiesCount { get; set; }
        public List<MinorInvestmentTierDto> InvestmentTiers { get; set; } = new List<MinorInvestmentTierDto>();
        // Batch 1 (P0-A): patronage investment levels/costs + enact-treaty failure/cost per treaty.
        public int? MoneyInvestmentLevel { get; set; }
        public int? InfluenceInvestmentLevel { get; set; }
        public int? MoneyInvestmentTurnBegin { get; set; }
        public int? InfluenceInvestmentTurnBegin { get; set; }
        public int? PatronageLevelApplied { get; set; }
        public float? LowMoneyPatronageCost { get; set; }
        public float? MediumMoneyPatronageCost { get; set; }
        public float? HighMoneyPatronageCost { get; set; }
        public float? LowInfluencePatronageCost { get; set; }
        public float? MediumInfluencePatronageCost { get; set; }
        public float? HighInfluencePatronageCost { get; set; }
        public List<string> EnactTreatyFailures { get; set; } = new List<string>();
        /// <summary>Parallel with EnactTreatyFailures. Null indicates an absent quote, zero is an engine cost.</summary>
        public List<float?> EnactTreatyCosts { get; set; } = new List<float?>();
        public List<decimal?> EnactTreatyCostsExact { get; set; } = new List<decimal?>();
        public List<int> TerritoryIndices { get; set; } = new List<int>();
        /// <summary>Minor-faction camp requests; note <see cref="CampRequestDto.OfferedCampGuids"/> is unpopulated on v0.6.17 (absent on native requests where the player selects the camp).</summary>
        public List<CampRequestDto> CampRequests { get; set; } = new List<CampRequestDto>();
        public List<RentableMercenaryArmyDto> RentableArmies { get; set; } = new List<RentableMercenaryArmyDto>();
        /// <summary>Viewer-scoped external trade market with this met Independent People (null when uncontacted/hidden/unavailable).</summary>
        public TradePartnerStateDto ExternalTrade { get; set; }
    }

    public sealed class InternationalVoteStateDto
    {
        // A blank/older snapshot is different from a loaded, locked Congress.
        public bool SnapshotKnown { get; set; }
        public bool? CivicVoteDataComplete { get; set; }
        public bool? CrisisDataComplete { get; set; }
        public bool? ConsensusDataComplete { get; set; }
        [NativeSentinel("Unset congress vote viewer empire index sentinel (-1 = unknown/unbound).")]
        public int ViewerEmpireIndex { get; set; } = -1;
        /// <summary>Viewer Congress control rows; note <see cref="CongressOptionDto.DeclarationAffordable"/> and <see cref="CongressOptionDto.DeclarationFlags"/> are unpopulated (<c>null</c>) on v0.6.17 (kept for wire/archive compatibility).</summary>
        public List<CongressOptionDto> Options { get; set; } = new List<CongressOptionDto>();
        public bool IsCivicVoteUnlocked { get; set; }
        public bool AnyActiveCivicVote { get; set; }
        // Historical archives only. The current ballot is identified by its public civic and session.
        public int? ActiveCivicVoteIndex { get; set; }
        [NativeSentinel("Native invalid next congress session leader empire index sentinel (-1 = none/unknown).")]
        public int NextSessionLeaderEmpireIndex { get; set; } = -1;
        [NativeSentinel("Native invalid next congress session start turn sentinel (-1 = none/unknown).")]
        public int NextSessionTurnBegin { get; set; } = -1;
        public int NumberOfProposableCivics { get; set; }
        public bool IsCrisisVoteUnlocked { get; set; }
        public int ActiveCrisisVotesCount { get; set; }
        public bool IsIdeologicalConsensusUnlocked { get; set; }
        public InternationalCivicVoteDto ActiveCivicVote { get; set; }
        public List<InternationalCrisisVoteDto> ActiveCrisisVotes { get; set; } = new List<InternationalCrisisVoteDto>();
        public List<IdeologicalConsensusDto> IdeologicalConsensuses { get; set; } = new List<IdeologicalConsensusDto>();
    }
}
