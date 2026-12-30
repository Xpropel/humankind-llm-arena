namespace HumankindArena.Orchestrator;

public sealed class LlmToolCall
{
    public string Id { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string ArgumentsJson { get; set; } = "{}";
}

public sealed class LlmChatMessage
{
    [System.Text.Json.Serialization.JsonIgnore]
    internal ToolDeliveryProof.FirstPanelFailure? FirstError { get; init; }
    public string Role { get; set; } = "user";
    public string? Content { get; set; } = string.Empty;
    public string? ReasoningContent { get; set; }
    // Per-message host state only. Quoted labels and deserialized text are not delivery evidence.
    [System.Text.Json.Serialization.JsonIgnore]
    internal (int At, string Line)? HostClock { get; set; }
    [System.Text.Json.Serialization.JsonIgnore]
    internal string? HostLimit { get; set; }
    public List<LlmToolCall>? ToolCalls { get; set; }
    public string? ToolCallId { get; set; }
    public string? Name { get; set; }
}
