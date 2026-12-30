using System;
using System.Collections.Generic;

namespace HumankindArena.Contracts
{
    // Operator metadata only. This is never part of EmpireCompleteHumanView.
    public sealed class BridgeModulesDto
    {
        public string Bridge {get;set;}
        public string Contracts {get;set;}
        public string Simulation {get;set;}
    }

    public sealed class BridgeHealthDto
    {
        // Host lifecycle only. This is never serialized into a player observation.
        public bool CanQuitFromMenu { get; set; }
        // Monotonic time since the Unity update loop last ran. Snapshot timestamps
        // can advance on the simulation thread even when the main window is hung.
        public long? MainThreadAgeMs { get; set; }
        public string Status { get; set; }
        public string PluginVersion { get; set; }
        public BridgeModulesDto Modules {get;set;}
        public string GameVersion { get; set; }
        public long UptimeSeconds { get; set; }
        public bool IsInGame { get; set; }
        public int? Turn { get; set; }
        public int? SandboxFrame { get; set; }
        public string SandboxState { get; set; }
        public int CachedEmpireCount { get; set; }
        public DateTimeOffset? LastSnapshotUtc { get; set; }
        public SpectatorConfigDto Spectator { get; set; }
        public RenderConfigDto Render { get; set; }
        public SessionStatusDto Session { get; set; }
        public TurnBarrierStatusDto TurnBarrier { get; set; }
    }

    // Operator observation, never embedded in a player turn prompt or used to decide an order.
    public sealed class FinalScoreboardDto
    {
        public string EndGameStatus {get;set;}
        public string DefinitionName {get;set;}
        public string TriggeredConditionType {get;set;}
        public int[] RankedEmpireIndexes {get;set;}
        public decimal?[] FinalFamePerEmpireIndex {get;set;}
    }

    public sealed class GameOverviewDto
    {
        public string PluginVersion { get; set; }
        public BridgeModulesDto Modules {get;set;}
        public bool IsInGame { get; set; }
        public string GameId { get; set; }
        public string LoadId { get; set; } = string.Empty;
        public int? Turn { get; set; }
        public int? SandboxFrame { get; set; }
        public string CurrentSandboxState { get; set; }
        public float? GameSpeedMultiplier { get; set; }
        public int? WorldWidth { get; set; }
        public int? WorldHeight { get; set; }
        public bool? WorldWrap { get; set; }
        public int? WorldSeed { get; set; }
        public int? NumberOfMajorEmpires { get; set; }
        public int? NumberOfMinorEmpires { get; set; }
        public int? LocalEmpireIndex {get;set;}
        public string EndGameStatus { get; set; }
        public FinalScoreboardDto FinalScoreboard {get;set;}
        public DateTimeOffset CapturedAtUtc { get; set; }
        public SpectatorConfigDto Spectator { get; set; }
        public RenderConfigDto Render { get; set; }
        public SessionStatusDto Session { get; set; }
        public List<EmpireSummaryDto> MajorEmpires { get; set; } = new List<EmpireSummaryDto>();
        public List<MinorEmpireSummaryDto> MinorEmpires { get; set; } = new List<MinorEmpireSummaryDto>();
    }

    public sealed class EmpireSummaryDto
    {
        public int EmpireIndex { get; set; }
        public string EmpireName { get; set; }
        public string PersonaName { get; set; }
        public bool IsAlive { get; set; }
        public bool IsControlledByHuman { get; set; }
        public bool? IsReady { get; set; }
        public bool? IsLockedByMandatories { get; set; }
        public bool? IsInBattle { get; set; }
        public int EraIndex { get; set; }
        public string CurrentFactionName { get; set; }
        public string CurrentFactionLocalizedName { get; set; }
        public string AffinityOrientation { get; set; }
        public float? Fame { get; set; }
        public decimal? FameExact { get; set; }
        public int? FameRank { get; set; }
        public int EraStarsCount { get; set; }
        public int EraStarsRequired { get; set; }
        public int CityCount { get; set; }
        public int CityCap { get; set; }
        public int TerritoryCount { get; set; }
        public int ArmyCount { get; set; }
        public int? SquadronCount { get; set; }
        public int? AircraftCount { get; set; }
        public bool FormationCountsVerified { get; set; }
        public float? CombatStrength { get; set; }
        public float? MoneyStock { get; set; }
        public decimal? MoneyStockExact { get; set; }
        public float? MoneyNet { get; set; }
        public decimal? MoneyNetExact { get; set; }
        public float? InfluenceStock { get; set; }
        public decimal? InfluenceStockExact { get; set; }
        public float? InfluenceNet { get; set; }
        public decimal? InfluenceNetExact { get; set; }
        public float? ResearchNet { get; set; }
        public decimal? ResearchNetExact { get; set; }
        public float? Stability { get; set; }
        public int ExploredTileCount { get; set; }
        public int VisibleTileCount { get; set; }
    }

    public sealed class MinorEmpireSummaryDto
    {
        public int EmpireIndex { get; set; }
        public string Name { get; set; }
        public bool IsAlive { get; set; }
        public string Status { get; set; }
        public int EraIndex { get; set; }
        public float? RemainingLifeTurns { get; set; }
        public decimal? RemainingLifeTurnsExact { get; set; }
        public bool? IsPeaceful { get; set; }
        public int SettlementCount { get; set; }
        public int ArmyCount { get; set; }
        public float? CombatStrength { get; set; }
    }

    public sealed class ContinentSummaryDto
    {
        public int ContinentIndex { get; set; }
        public string Name { get; set; } = string.Empty;
        public bool IsOcean { get; set; }
        public bool IsNewContinent { get; set; }
        public List<int> TerritoryIndices { get; set; } = new List<int>();
    }

    public sealed class SpectatorGodViewDto
    {
        public bool HexTilesIncluded {get;set;}
        public GameOverviewDto Overview { get; set; }
        public List<ContinentSummaryDto> AllContinents { get; set; } = new List<ContinentSummaryDto>();
        public List<TerritoryCompleteState> AllTerritories { get; set; } = new List<TerritoryCompleteState>();
        public List<HexTileCompleteState> AllGodHexTiles { get; set; } = new List<HexTileCompleteState>();
        public List<CuriosityDto> AllCuriosities { get; set; } = new List<CuriosityDto>();
        public List<EmpireCompleteHumanView> MajorEmpireViews { get; set; } = new List<EmpireCompleteHumanView>();
        public List<BattleCompleteState> AllActiveBattles { get; set; } = new List<BattleCompleteState>();
        public TurnBarrierStatusDto TurnBarrier { get; set; }
        public List<DiplomaticTelegramDto> AllTelegrams { get; set; } = new List<DiplomaticTelegramDto>();
        public List<string> DiagnosticsWarnings { get; set; } = new List<string>();
    }
}
