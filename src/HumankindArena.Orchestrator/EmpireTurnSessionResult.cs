namespace HumankindArena.Orchestrator;

public sealed class EmpireTurnSessionResult
{
    public int EmpireIndex { get; init; }
    public int TotalRounds { get; set; }
    public int PromptTokens { get; set; }
    public int CompletionTokens { get; set; }
    public int ReasoningTokens { get; set; }
    public int VerifiedSucceededActions { get; set; }
    public int FailedToolAttempts { get; set; }
    public int SkippedPassiveBattleWaitPolls { get; set; }
    public bool ProviderFailed { get; set; }
    internal RelayRetryHold? RetryHold {get;set;}
    public int? ProviderFailureHttpStatus { get; set; }
    public string? ProviderFailureStage { get; set; }
    public int ProviderFailureAttempts { get; set; }
    public bool ReplyExpired { get; set; }
    internal int? InactiveFrame {get;set;}
    public bool CalledEndTurnCleanly { get; set; }
    public bool FinalEndBlockedByLiveDecision { get; set; }
    public bool ManualBattleAtLimit {get;set;}
    public bool TacticalContinuationAtLimit { get; set; }
    internal TrialReplies.TacticalContinuationReceipt? TacticalReceipt { get; set; }
    public bool ClosingReplyAtLimit {get;set;}
    public bool ClosingReviewRequired {get;set;}
    internal FinalResponseFacts FinalFacts {get;}=new();
    public bool OpenDraftAtLimit {get;set;}
    public bool UsedSoftGateDegradation { get; set; }

    // Set only by the successful terminal gate for the current response.
    public string? EndTurnCallId { get; set; }
    public string TurnSummary { get; set; } = string.Empty;
    public List<string> UnrecoverableRejections { get; } = new();
}
