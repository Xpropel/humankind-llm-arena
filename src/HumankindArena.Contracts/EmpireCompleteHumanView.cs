using System;
using System.Collections.Generic;

namespace HumankindArena.Contracts
{
    /// <summary>
    /// Player-scoped snapshot. Some fields require specific engine states, may be unavailable
    /// on older bridges, or are queried separately through the player's inspection tools.
    /// The presence of a DTO property alone does not guarantee a usable data source.
    /// </summary>
    public sealed class EmpireCompleteHumanView
    {

        // Only this seat's currently renamable rows. Custom strings never act as selectors.
        public List<EntityRenameChoiceDto> RenameChoices { get; set; } = new List<EntityRenameChoiceDto>();

        // Domain 1: Meta, Turn, Victory & Mandatory Turn Blockers
        public TurnMetaAndVictoryState Meta { get; set; } = new TurnMetaAndVictoryState();

        // Domain 2: Era, Culture Evolution & Era Stars
        public EraAndCultureState EraAndCulture { get; set; } = new EraAndCultureState();

        // Domain 3: Treasury, Empire Yields, Pollution, Stockpiles & Resources
        public EconomyAndResourcesState Economy { get; set; } = new EconomyAndResourcesState();

        // Domain 4: Complete Settlements (Cities, Outposts, Settling Camps, Occupied Cities)
        public List<SettlementCompleteState> Settlements { get; set; } = new List<SettlementCompleteState>();

        // Domain 5: Complete Technology Tree & Queue
        public TechnologyCompleteState Technology { get; set; } = new TechnologyCompleteState();

        // Domain 6: Civics, Ideology & Cultural Influence
        public CultureAndCivicsState CultureAndCivics { get; set; } = new CultureAndCivicsState();

        // Domain 7: Religion & Tenets
        public ReligionCompleteState Religion { get; set; } = new ReligionCompleteState();

        // Domain 8: Complete Fog-of-War-Isolated Map (Territories + Full Explored Hex Tiles)
        public MapVisionState Map { get; set; } = new MapVisionState();

        // Domain 9: Military Forces (Own + Visible Foreign/Minor) & Active Battles
        public MilitaryCompleteState Military { get; set; } = new MilitaryCompleteState();

        // Domain 10: Diplomacy, War Support, Grievances, Demands, Trade & Independent Peoples
        public DiplomacyCompleteState Diplomacy { get; set; } = new DiplomacyCompleteState();

        // Domain 11: Cultural Wonders, Empire-Wide Constructions, National Projects & Deeds
        public WondersAndProjectsState WondersAndProjects { get; set; } = new WondersAndProjectsState();

        // Domain 12: Active Narrative Events, Notifications & History
        public EventsAndNotificationsState EventsAndNotifications { get; set; } = new EventsAndNotificationsState();

        // Cycle 3: Viewer-scoped mid/late-game telemetry (statuses, patrols, fortification, stealth, crises, climate, transit)
        public LateWarTelemetryDto LateWarTelemetry { get; set; }
        public LateSocietyEconomyTelemetryDto LateSocietyEconomy { get; set; }

        // Layer 3 & 4: Inter-LLM Diplomatic Telegrams (strictly FoW-filtered) & Self-Rewriting Scratchpad
        public List<DiplomaticTelegramDto> IncomingTelegrams { get; set; } = new List<DiplomaticTelegramDto>();
        public EmpireMemoryScratchpadDto MemoryScratchpad { get; set; } = new EmpireMemoryScratchpadDto();

        // Extraction diagnostics & timing metadata
        // Public section identifiers only. Exception details never belong in a prompt.
        public List<string> UnavailableSections { get; set; } = new List<string>();
        public double ExtractionDurationMs { get; set; }
        public List<string> DiagnosticsWarnings { get; set; } = new List<string>();

    }

    public sealed class TurnMetaAndVictoryState
    {
        public string BridgeVersion { get; set; } = string.Empty;
        public string GameId { get; set; }
        public string LoadId { get; set; } = string.Empty;
        public int Turn { get; set; }
        public int SandboxFrame { get; set; }
        public string SandboxStateName { get; set; }
        public float? GameSpeedMultiplier { get; set; }
        public int WorldWidth { get; set; }
        public int WorldHeight { get; set; }
        public bool WorldWrap { get; set; }
        public int? WorldSeed { get; set; }
        public DateTimeOffset CapturedAtUtc { get; set; }
        /// <summary>Monotonic Bridge observation sequence differentiating multiple captures at the same SandboxFrame (null on legacy archives).</summary>
        public long? ObservationSequence { get; set; }
        /// <summary>Per-(GameId, LoadId, EmpireIndex) monotonic seat-local observation sequence for player-facing freshness labels (null on legacy archives; never fall back to ObservationSequence).</summary>
        public long? SeatObservationSequence { get; set; }

        [NativeSentinel("Native invalid empire index sentinel (-1 = unknown seat).")]
        public int EmpireIndex { get; set; } = -1;
        public int NumberOfMajorEmpires { get; set; }
        public ulong EmpireGuid { get; set; }
        public string EmpireName { get; set; }
        public string PersonaName { get; set; }
        public string PrimaryColor { get; set; }
        public string Difficulty { get; set; }
        public bool IsAlive { get; set; }
        public bool IsControlledByHuman { get; set; }
        public bool? IsReady { get; set; }
        public bool? IsLockedByMandatories { get; set; }
        public bool? IsInBattle { get; set; }
        public bool? IsInRevolution { get; set; }
        /// <summary>Viewer's current None/InRevolution/PostRevolution phase. Empty when unknown.</summary>
        public string RevolutionState { get; set; } = string.Empty;
        public int? EliminationCountdown { get; set; }
        /// <summary>Native <c>MajorEmpire.IsEliminationCountdownActive</c> (null when unavailable).</summary>
        public bool? IsEliminationCountdownActive { get; set; }
        /// <summary>Native <c>GameSpeedDefinition.EliminationCountdownDuration</c> for the current match speed (null when unavailable).</summary>
        public int? EliminationCountdownDuration { get; set; }
        /// <summary>Native <c>MajorEmpire.MiscFlags</c> bit <c>EmpireMiscFlags.HasAlreadyFoundACity</c> (null when unavailable).</summary>
        public bool? HasAlreadyFoundACity { get; set; }
        /// <summary>Native <c>DepartmentOfForeignAffairs.IsAtAllOutWar(MajorEmpire)</c> (null when unavailable).</summary>
        public bool? IsAtAllOutWar { get; set; }
        /// <summary>Native <c>ScenarioController.IsEliminationCountdownAllowed(MajorEmpire)</c> (null when unavailable).</summary>
        public bool? IsEliminationCountdownAllowed { get; set; }
        public string EmpireEndGameStatus { get; set; }
        public string GlobalEndGameStatus { get; set; }
        public int? EndGameEraLimit { get; set; }

        /// <summary>
        /// Batch 2 (P0-B): engine end-game rules/status (allowed global EndGameSnapshot + read-only L1
        /// EndGameController + L4 condition definitions). Rule switches are <c>IsEnabled</c>; final
        /// rankings/FinalFame are only populated once <c>EndGameStatus == "EndGame"</c>.
        /// </summary>
        public EndGameStatusDto EndGame { get; set; } = new EndGameStatusDto();

        /// <summary>
        /// v0.6.5 (P1-6 / SRC-050): viewer-owned EmpireInfo UI facts (agents, siege unit, army unit
        /// slot unlocks, current research, resource access counts, capital, stability, revolution,
        /// era-star catch-up). Read from the allowed global <c>GameSnapshot.Data.EmpireInfo</c> for the
        /// viewer's own empire only; never foreign data. Fail-closed: -1 / empty / false = unknown.
        /// </summary>
        public EmpireInfoExtraDto EmpireInfo { get; set; } = new EmpireInfoExtraDto();

        /// <summary>
        /// Batch 2 (P0-B): viewer-empire action locks (<c>MajorEmpire.ActionFailureFlags</c>); only
        /// blocked actions are listed, empty list = no known blocks / not extracted. Never foreign data.
        /// </summary>
        public List<BlockedEmpireActionDto> BlockedEmpireActions { get; set; } = new List<BlockedEmpireActionDto>();

        public int? ExplorationBits { get; set; }
        public int? VisibilityBits { get; set; }
        public int? DetectionBits { get; set; }

        public float? OwnFame { get; set; }
        public decimal? OwnFameExact { get; set; }
        /// <summary>Current game option. No live ranks or peer scores when off or unavailable.</summary>
        public bool? FameLeaderboardEnabled { get; set; }
        public int? OwnFameRank { get; set; }
        public float? FameGainBonus { get; set; }
        public List<FameStandingDto> KnownFameStandings { get; set; } = new List<FameStandingDto>();
        public List<MandatoryBlockerDto> MandatoryTurnBlockers { get; set; } = new List<MandatoryBlockerDto>();
    }

    public sealed class FameStandingDto
    {
        public int EmpireIndex { get; set; }
        public string EmpireName { get; set; }
        public string PersonaName { get; set; }
        public string CurrentFactionName { get; set; }
        public int EraIndex { get; set; }
        [NativeSentinel("Non-native unpopulated era star count sentinel (-1 = unavailable; wire-compat, native count >= 0).")]
        public int EraStarsCount { get; set; } = -1;
        [NativeSentinel("Non-native unpopulated era star requirement sentinel (-1 = unavailable; wire-compat, consumers check > 0).")]
        public int EraStarsRequired { get; set; } = -1;
        public float? Fame { get; set; }
        public decimal? FameExact { get; set; }
        public int? Rank { get; set; }
        public bool IsAlive { get; set; }
        public bool IsSelf { get; set; }
    }

    public sealed class MandatoryBlockerDto
    {
        public string Category { get; set; }
        public string ReferenceId { get; set; }
        public string Description { get; set; }
    }
}
