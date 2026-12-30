using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using HumankindArena.Contracts;

namespace HumankindArena.OverlayHud;

public enum EmpireLivePhase
{
    Waiting,
    Thinking,
    Executing,
    Ready,
    Error,
    Eliminated
}

public sealed class EmpireLiveStatusRow
{
    public int EmpireIndex { get; init; }
    public string FactionDisplay { get; init; } = string.Empty;
    public int EraIndex { get; init; }
    public float? Fame { get; init; }
    public int? FameRank { get; init; }
    public int EraStarsCount { get; init; }
    public int EraStarsRequired { get; init; }
    public int CityCount { get; init; }
    public int CityCap { get; init; }
    public int TerritoryCount { get; init; }
    public int ArmyCount { get; init; }
    public float? MoneyStock { get; init; }
    public float? MoneyNet { get; init; }
    public float? InfluenceStock { get; init; }
    public float? InfluenceNet { get; init; }
    public float? ResearchNet { get; init; }
    public float? Stability { get; init; }
    public bool IsAlive { get; init; } = true;
    public bool? IsInBattle { get; init; }

    public EmpireLivePhase Phase { get; init; }
    public string PhaseText { get; init; } = string.Empty;
    public string LatestSummary { get; init; } = string.Empty;
    public int? LatestSummaryTurn { get; init; }
    public int? LatestReasoningTokens { get; init; }
    public double? LatestLatencySec { get; init; }
    public int LatestCommandCount { get; init; }
    public int FailedActionCount { get; init; }
}

public sealed class OperationFeedItem
{
    public DateTimeOffset TimestampUtc { get; init; }
    public int Turn { get; init; }
    public int EmpireIndex { get; init; }
    public string ActionType { get; init; } = string.Empty;
    public string CategoryTag { get; init; } = string.Empty;
    public Color CategoryColor { get; init; }
    public string Description { get; init; } = string.Empty;
    public ActionOutcomeKind Outcome { get; init; }
    public string OutcomeLabel { get; init; } = string.Empty;
}

public sealed class LlmCallHistoryEntry
{
    public long CallSequence { get; init; }
    public DateTimeOffset TimestampUtc { get; init; }
    public int Turn { get; init; }
    public int SubPhase { get; init; }
    public int CallIndexWithinTurn { get; init; }
    public int EmpireIndex { get; init; }
    public string EmpireName { get; init; } = string.Empty;
    public string FactionName { get; init; } = string.Empty;
    public int EraIndex { get; init; }
    public bool Succeeded { get; init; }
    public int HttpStatusCode { get; init; }
    public string ErrorMessage { get; init; } = string.Empty;
    public string RequestedModel { get; init; } = string.Empty;
    public string ReasoningEffort { get; init; } = string.Empty;
    public int PromptTokens { get; init; }
    public int CompletionTokens { get; init; }
    public int ReasoningTokens { get; init; }
    public int CachedTokens { get; init; }
    public double TotalElapsedMs { get; init; }
    public bool ParseSucceeded { get; init; }
    public string ParseError { get; init; } = string.Empty;
    public string TurnSummary { get; init; } = string.Empty;
    public List<string> ConsultedTopics { get; init; } = new();
    public int CommandCount { get; init; }
    public int Layer1CharterTokens { get; init; }
    public int Layer2StateAndFeedTokens { get; init; }
    public int Layer3DiplomacyAndNotesTokens { get; init; }
    public int Layer4MemoryAndActionsTokens { get; init; }
    public int EstimatedBasePromptTokens { get; init; }
    public int ActiveToolCount { get; init; }
    public List<string> ActiveTools { get; init; } = new();
    public int ExcludedToolCount { get; init; }
    public string RelativePromptPath { get; init; } = string.Empty;
    public string RelativeReasoningPath { get; init; } = string.Empty;
    public string RelativeResponsePath { get; init; } = string.Empty;
}

public sealed class AuditedActionHistoryEntry
{
    public DateTimeOffset TimestampUtc { get; init; }
    public int Turn { get; init; }
    public int SubPhase { get; init; }
    public int EmpireIndex { get; init; }
    public string ActionId { get; init; } = string.Empty;
    public string ActionType { get; init; } = string.Empty;
    public Dictionary<string, string> Parameters { get; init; } = new(StringComparer.OrdinalIgnoreCase);
    public bool Succeeded { get; init; }
    public string OrderType { get; init; } = string.Empty;
    public string OrderResponse { get; init; } = string.Empty;
    public double DurationMs { get; init; }
    public string Message { get; init; } = string.Empty;
    public ActionOutcomeKind Outcome { get; init; }
    public string OutcomeLabel { get; init; } = string.Empty;
    public string FormattedDescription { get; init; } = string.Empty;
    public string CategoryTag { get; init; } = string.Empty;
    public Color CategoryColor { get; init; }
}

public sealed class OverlaySnapshot
{
    public DateTimeOffset CapturedAtUtc { get; init; } = DateTimeOffset.UtcNow;
    public bool BridgeConnected { get; init; }
    public bool IsInGame { get; init; }
    public string RuntimeState { get; init; } = "Connecting...";
    public int CurrentTurn { get; init; }
    public int MaxTurns { get; init; } = 150;
    public string RenderMode { get; init; } = "Unknown";
    public string VisionMode { get; init; } = "Default";
    public int? VisionEmpireIndex { get; init; }
    public string EndGameStatus { get; init; } = string.Empty;
    public bool TurnBarrierEnabled { get; init; }

    public string ActiveRunId { get; init; } = string.Empty;
    public string ActiveRunDirectory { get; init; } = string.Empty;
    public string ModelName { get; init; } = string.Empty;
    public string ReasoningEffort { get; init; } = string.Empty;
    public long TotalLlmCalls { get; init; }
    public long TotalPromptTokens { get; init; }
    public long TotalCompletionTokens { get; init; }
    public long TotalReasoningTokens { get; init; }
    public long TotalCommandsExecuted { get; init; }
    public int TotalRealFailures { get; init; }
    public double CurrentTurnElapsedSec { get; init; }
    public long DataRevision { get; init; }

    public List<EmpireLiveStatusRow> Empires { get; init; } = new();
    public List<OperationFeedItem> RecentOperations { get; init; } = new();
}
