using System.Text;
using System.Text.Json;

namespace HumankindArena.Orchestrator.Llm;

internal sealed class ParsedAgyRequest
{
    public string Model { get; set; } = string.Empty;
    public int? MaxTokens { get; set; }
    public bool ParallelToolCalls { get; set; } = true;
    public string? ReasoningEffort { get; set; }
    public string MessagesRawJson { get; set; } = "[]";
    public string ToolsRawJson { get; set; } = "[]";
    public List<string> ActiveToolNames { get; set; } = new();
    public HashSet<string> ActiveToolSet { get; set; } = new(StringComparer.Ordinal);
}

internal sealed class AgyStreamOutcome
{
    public bool SawInitEvent { get; set; }
    public bool SawResultEvent { get; set; }
    public string ResultStatus { get; set; } = string.Empty;
    public string ConversationId { get; set; } = string.Empty;
    public string InitModel { get; set; } = string.Empty;
    public bool HasStructuredOutput { get; set; }
    public string StructuredOutputRawJson { get; set; } = string.Empty;
    public Dictionary<string, object>? Usage { get; set; }
    public bool ForbiddenStepDetected { get; set; }
    public string ForbiddenStepType { get; set; } = string.Empty;
    public double? TimeToFirstTokenMs { get; set; }
}

internal static class AgyCliProtocol
{
    private static readonly JsonSerializerOptions CompactJson = new() { WriteIndented = false };
    private static readonly string[] DenyRules =
        { "read_file(*)", "write_file(*)", "command(*)", "read_url(*)", "execute_url(*)", "download_url(*)", "mcp(*)" };

    public static string ResolveExecutablePath(string? overridePath)
    {
        if (!string.IsNullOrWhiteSpace(overridePath)) return overridePath.Trim();
        string? envPath = Environment.GetEnvironmentVariable("AGY_CLI_PATH");
        if (!string.IsNullOrWhiteSpace(envPath)) return envPath.Trim();
        // Use the explicit path or the installed command.
        return "agy";
    }

    public static bool ShouldPassEffortFlag(string model, string? reasoningEffort, out string normalizedEffort)
    {
        normalizedEffort = string.Empty;
        if (string.IsNullOrWhiteSpace(model) || string.IsNullOrWhiteSpace(reasoningEffort))
            return false;
        string m = model.Trim().ToLowerInvariant();
        if (m.EndsWith("-low", StringComparison.Ordinal) ||
            m.EndsWith("-medium", StringComparison.Ordinal) ||
            m.EndsWith("-high", StringComparison.Ordinal) ||
            m.EndsWith("-xhigh", StringComparison.Ordinal))
            return false;
        string e = reasoningEffort.Trim().ToLowerInvariant();
        if (e is "low" or "medium" or "high" or "xhigh")
        {
            normalizedEffort = e;
            return true;
        }
        return false;
    }

    public static string BuildSettingsJson()
    {
        var obj = new Dictionary<string, object>
        {
            ["agentMode"] = string.Empty,
            ["sharedServer"] = "off",
            ["allowNonWorkspaceAccess"] = false,
            ["enableTerminalSandbox"] = true,
            ["disableSlashCommands"] = true,
            ["notifications"] = false,
            ["showTips"] = false,
            ["showFeedbackSurvey"] = false,
            ["toolPermission"] = "strict",
            ["permissions"] = new Dictionary<string, object>
            {
                ["deny"] = DenyRules
            }
        };
        return JsonSerializer.Serialize(obj, CompactJson);
    }

    public static string BuildJsonSchemaJson(IReadOnlyList<string> activeToolNames, bool parallelToolCalls)
    {
        var nameSchema = new Dictionary<string, object> { ["type"] = "string" };
        if (activeToolNames.Count > 0)
            nameSchema["enum"] = activeToolNames;

        var toolCallsSchema = new Dictionary<string, object>
        {
            ["type"] = "array",
            ["items"] = new Dictionary<string, object>
            {
                ["type"] = "object",
                ["additionalProperties"] = false,
                ["required"] = new[] { "name", "arguments_json" },
                ["properties"] = new Dictionary<string, object>
                {
                    ["name"] = nameSchema,
                    ["arguments_json"] = new Dictionary<string, object> { ["type"] = "string" }
                }
            }
        };
        if (activeToolNames.Count == 0)
            toolCallsSchema["maxItems"] = 0;
        else if (!parallelToolCalls)
            toolCallsSchema["maxItems"] = 1;

        var schema = new Dictionary<string, object>
        {
            ["type"] = "object",
            ["additionalProperties"] = false,
            ["required"] = new[] { "assistant_message", "tool_calls" },
            ["properties"] = new Dictionary<string, object>
            {
                ["assistant_message"] = new Dictionary<string, object> { ["type"] = "string" },
                ["tool_calls"] = toolCallsSchema
            }
        };
        return JsonSerializer.Serialize(schema, CompactJson);
    }

    public static bool TryParseOpenAiRequest(string bodyJson, out ParsedAgyRequest parsed, out string errorMessage)
    {
        parsed = new ParsedAgyRequest();
        errorMessage = string.Empty;
        try
        {
            using var doc = JsonDocument.Parse(bodyJson);
            JsonElement root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                errorMessage = "Request body must be a JSON object.";
                return false;
            }
            if (!root.TryGetProperty("model", out var modelEl) || modelEl.ValueKind != JsonValueKind.String ||
                string.IsNullOrWhiteSpace(modelEl.GetString()))
            {
                errorMessage = "Request missing non-empty model string.";
                return false;
            }
            parsed.Model = modelEl.GetString()!;
            if (root.TryGetProperty("max_tokens", out var maxEl) && maxEl.ValueKind == JsonValueKind.Number && maxEl.TryGetInt32(out int mt))
                parsed.MaxTokens = mt;
            if (root.TryGetProperty("parallel_tool_calls", out var ptcEl) &&
                (ptcEl.ValueKind == JsonValueKind.True || ptcEl.ValueKind == JsonValueKind.False))
                parsed.ParallelToolCalls = ptcEl.GetBoolean();
            if (root.TryGetProperty("reasoning_effort", out var reEl) && reEl.ValueKind == JsonValueKind.String)
                parsed.ReasoningEffort = reEl.GetString();
            if (root.TryGetProperty("messages", out var msgsEl) && msgsEl.ValueKind == JsonValueKind.Array)
                parsed.MessagesRawJson = msgsEl.GetRawText();
            else
            {
                errorMessage = "Request missing messages array.";
                return false;
            }
            if (root.TryGetProperty("tools", out var toolsEl) && toolsEl.ValueKind == JsonValueKind.Array)
            {
                parsed.ToolsRawJson = toolsEl.GetRawText();
                foreach (JsonElement tool in toolsEl.EnumerateArray())
                {
                    if (tool.ValueKind == JsonValueKind.Object &&
                        tool.TryGetProperty("function", out var fnEl) && fnEl.ValueKind == JsonValueKind.Object &&
                        fnEl.TryGetProperty("name", out var nameEl) && nameEl.ValueKind == JsonValueKind.String)
                    {
                        string? name = nameEl.GetString();
                        if (!string.IsNullOrWhiteSpace(name) && parsed.ActiveToolSet.Add(name))
                            parsed.ActiveToolNames.Add(name);
                    }
                }
            }
            return true;
        }
        catch (JsonException ex)
        {
            errorMessage = "Invalid JSON request body: " + ex.GetType().Name;
            return false;
        }
    }

    public static string RenderPrompt(ParsedAgyRequest req)
    {
        var sb = new StringBuilder(Math.Min(req.MessagesRawJson.Length + req.ToolsRawJson.Length + 1024, 1_000_000));
        sb.AppendLine("You are acting strictly as a stateless OpenAI Chat Completions backend for Humankind LLM Arena.");
        sb.AppendLine("Do NOT attempt to call any filesystem, shell, web, MCP, or subagent tool.");
        sb.AppendLine("Respond exclusively via structured_output matching the provided JSON schema:");
        sb.AppendLine("- assistant_message: brief assistant text (empty string if none).");
        sb.AppendLine("- tool_calls: array of {\"name\":\"<active tool name>\",\"arguments_json\":\"<valid JSON object string>\"}.");
        if (req.ActiveToolNames.Count == 0)
            sb.AppendLine("- No tools are available this turn; tool_calls MUST be [].");
        else if (!req.ParallelToolCalls)
            sb.AppendLine("- parallel_tool_calls=false; tool_calls MUST contain at most 1 item.");
        sb.AppendLine();

        sb.AppendLine("=== CONVERSATION MESSAGES ===");
        using (var msgsDoc = JsonDocument.Parse(req.MessagesRawJson))
        {
            foreach (JsonElement m in msgsDoc.RootElement.EnumerateArray())
            {
                string role = m.TryGetProperty("role", out var rEl) && rEl.ValueKind == JsonValueKind.String
                    ? rEl.GetString()!.ToUpperInvariant()
                    : "UNKNOWN";
                sb.Append('[').Append(role);
                if (m.TryGetProperty("tool_call_id", out var idEl) && idEl.ValueKind == JsonValueKind.String)
                    sb.Append(" tool_call_id=").Append(idEl.GetString());
                sb.AppendLine("]");
                if (m.TryGetProperty("reasoning_content", out var rcEl) && rcEl.ValueKind == JsonValueKind.String &&
                    !string.IsNullOrEmpty(rcEl.GetString()))
                    sb.AppendLine("<reasoning>").AppendLine(rcEl.GetString()).AppendLine("</reasoning>");
                if (m.TryGetProperty("content", out var cEl) && cEl.ValueKind == JsonValueKind.String &&
                    !string.IsNullOrEmpty(cEl.GetString()))
                    sb.AppendLine(cEl.GetString());
                if (m.TryGetProperty("tool_calls", out var tcsEl) && tcsEl.ValueKind == JsonValueKind.Array)
                {
                    foreach (JsonElement tc in tcsEl.EnumerateArray())
                    {
                        string tcId = tc.TryGetProperty("id", out var tci) && tci.ValueKind == JsonValueKind.String ? tci.GetString()! : string.Empty;
                        if (tc.TryGetProperty("function", out var fn) && fn.ValueKind == JsonValueKind.Object)
                        {
                            string fnName = fn.TryGetProperty("name", out var fnn) && fnn.ValueKind == JsonValueKind.String ? fnn.GetString()! : string.Empty;
                            string fnArgs = fn.TryGetProperty("arguments", out var fna) && fna.ValueKind == JsonValueKind.String ? fna.GetString()! : "{}";
                            sb.Append("TOOL_CALL id=").Append(tcId).Append(" name=").Append(fnName).Append(" arguments=").AppendLine(fnArgs);
                        }
                    }
                }
                sb.AppendLine();
            }
        }

        if (req.ActiveToolNames.Count > 0)
        {
            sb.AppendLine("=== ACTIVE TOOLS (JSON SCHEMA) ===");
            sb.AppendLine(req.ToolsRawJson);
        }
        return sb.ToString();
    }

    public static string BuildStdinNdjsonLine(string prompt)
    {
        var envelope = new Dictionary<string, object>
        {
            ["event"] = "user",
            ["message"] = new Dictionary<string, object> { ["content"] = prompt }
        };
        return JsonSerializer.Serialize(envelope, CompactJson) + "\n";
    }

    public static void ApplyStreamJsonLine(string line, AgyStreamOutcome outcome, double elapsedMs)
    {
        if (string.IsNullOrWhiteSpace(line))
            return;
        using var doc = JsonDocument.Parse(line);
        JsonElement root = doc.RootElement;
        if (root.ValueKind != JsonValueKind.Object)
            return;
        OpenAiStreamingClient.VerifyAgyJson(root);
        string ev = GetString(root, "event");
        if (ev.Length == 0) ev = GetString(root, "type");

        if (string.Equals(ev, "init", StringComparison.OrdinalIgnoreCase))
        {
            if (outcome.SawInitEvent || outcome.SawResultEvent) throw new JsonException("Duplicate or late AGY init.");
            outcome.SawInitEvent = true;
            JsonElement initObj = UnwrapNested(root, "init");
            string convId = GetString(initObj, "conversation_id");
            if (convId.Length == 0) convId = GetString(root, "conversation_id");
            if (convId.Length > 0) outcome.ConversationId = convId;
            string initModel = GetString(initObj, "model");
            if (initModel.Length > 0) outcome.InitModel = initModel;
        }
        else if (string.Equals(ev, "step_update", StringComparison.OrdinalIgnoreCase))
        {
            JsonElement suObj = UnwrapNested(root, "step_update", "step", "data");
            string convId = GetString(suObj, "conversation_id");
            if (convId.Length == 0) convId = GetString(root, "conversation_id");
            if (convId.Length > 0 && outcome.ConversationId.Length == 0) outcome.ConversationId = convId;
            string stepType = GetString(suObj, "step_type");
            if (string.Equals(stepType, "agent_response", StringComparison.OrdinalIgnoreCase) && !outcome.TimeToFirstTokenMs.HasValue)
                outcome.TimeToFirstTokenMs = elapsedMs;
            bool hasToolInfo = HasNonNullProperty(suObj, "tool_info") || HasNonNullProperty(root, "tool_info");
            bool hasSubagentInfo = HasNonNullProperty(suObj, "subagent_info") || HasNonNullProperty(root, "subagent_info");
            string toolName = GetString(suObj, "tool_name");
            if (toolName.Length == 0) toolName = GetString(root, "tool_name");
            if (string.Equals(stepType, "tool", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(stepType, "subagent", StringComparison.OrdinalIgnoreCase) ||
                hasToolInfo || hasSubagentInfo || toolName.Length > 0)
            {
                outcome.ForbiddenStepDetected = true;
                outcome.ForbiddenStepType = stepType.Length > 0 ? stepType : (hasSubagentInfo ? "subagent" : "tool");
            }
        }
        else if (string.Equals(ev, "result", StringComparison.OrdinalIgnoreCase))
        {
            if (!outcome.TimeToFirstTokenMs.HasValue)
                outcome.TimeToFirstTokenMs = elapsedMs;
            if (outcome.SawResultEvent) throw new JsonException("Duplicate AGY result.");
            JsonElement resObj = UnwrapNested(root, "result");
            outcome.SawResultEvent = true;
            outcome.ResultStatus = GetString(resObj, "status");
            string convId = GetString(resObj, "conversation_id");
            if (convId.Length == 0) convId = GetString(root, "conversation_id");
            if (convId.Length > 0) outcome.ConversationId = convId;
            if (resObj.TryGetProperty("structured_output", out var soEl) && soEl.ValueKind == JsonValueKind.Object)
            {
                outcome.HasStructuredOutput = true;
                outcome.StructuredOutputRawJson = soEl.GetRawText();
            }
            if (resObj.TryGetProperty("usage", out var usageEl) && usageEl.ValueKind == JsonValueKind.Object)
                outcome.Usage = AgyUsageTranslation.Convert(usageEl);
        }
    }

    public static void ValidateAndBuildOpenAiResponse(
        ParsedAgyRequest req,
        AgyStreamOutcome outcome,
        out int httpStatus,
        out string responseJson)
    {
        if (outcome.ForbiddenStepDetected)
        { httpStatus = 502; responseJson = ErrorJson($"Forbidden AGY CLI step_type={outcome.ForbiddenStepType}"); return; }
        if (!outcome.SawResultEvent || !string.Equals(outcome.ResultStatus, "SUCCESS", StringComparison.Ordinal) || !outcome.HasStructuredOutput)
        { httpStatus = 502; responseJson = ErrorJson("AGY CLI did not emit a SUCCESS result with structured_output."); return; }

        string rawId = outcome.ConversationId.Replace("-", string.Empty, StringComparison.Ordinal);
        string callTag = rawId.Length >= 8 ? rawId.Substring(0, 8) : (rawId.Length > 0 ? rawId : Guid.NewGuid().ToString("N").Substring(0, 8));
        string assistantMessage = string.Empty;
        var outToolCalls = new List<Dictionary<string, object>>();
        try
        {
            using var soDoc = JsonDocument.Parse(outcome.StructuredOutputRawJson);
            JsonElement so = soDoc.RootElement;
            if (!so.TryGetProperty("assistant_message", out var amEl) || amEl.ValueKind is not (JsonValueKind.String or JsonValueKind.Null))
            { httpStatus = 502; responseJson = ErrorJson("structured_output missing assistant_message string."); return; }
            assistantMessage = amEl.ValueKind == JsonValueKind.String ? (amEl.GetString() ?? string.Empty) : string.Empty;
            if (!so.TryGetProperty("tool_calls", out var tcsEl) || tcsEl.ValueKind != JsonValueKind.Array)
            { httpStatus = 502; responseJson = ErrorJson("structured_output missing tool_calls array."); return; }
            int idx = 0;
            foreach (JsonElement tc in tcsEl.EnumerateArray())
            {
                if (tc.ValueKind != JsonValueKind.Object)
                { httpStatus = 502; responseJson = ErrorJson("structured_output tool_calls entry must be an object."); return; }
                string name = GetString(tc, "name");
                if (string.IsNullOrWhiteSpace(name) || !req.ActiveToolSet.Contains(name))
                { httpStatus = 502; responseJson = ErrorJson("structured_output returned unknown or disallowed tool name."); return; }
                if (!tc.TryGetProperty("arguments_json", out var argsStrEl) || argsStrEl.ValueKind != JsonValueKind.String)
                { httpStatus = 502; responseJson = ErrorJson("structured_output tool_call missing arguments_json string."); return; }
                string rawArgs = argsStrEl.GetString()!;
                string normalizedArgs;
                using (var argsDoc = JsonDocument.Parse(rawArgs))
                {
                    if (argsDoc.RootElement.ValueKind != JsonValueKind.Object)
                    { httpStatus = 502; responseJson = ErrorJson("structured_output arguments_json must parse to a JSON object."); return; }
                    OpenAiStreamingClient.VerifyAgyJson(argsDoc.RootElement);
                    normalizedArgs = argsDoc.RootElement.GetRawText();
                }
                outToolCalls.Add(new Dictionary<string, object>
                {
                    ["id"] = $"call_agy_{callTag}_{++idx}",
                    ["type"] = "function",
                    ["function"] = new Dictionary<string, object> { ["name"] = name, ["arguments"] = normalizedArgs }
                });
            }
            if (!req.ParallelToolCalls && outToolCalls.Count > 1)
            { httpStatus = 502; responseJson = ErrorJson("structured_output exceeded parallel_tool_calls=false limit."); return; }
        }
        catch (JsonException)
        {
            httpStatus = 502;
            responseJson = ErrorJson("structured_output contained invalid JSON.");
            return;
        }

        var message = new Dictionary<string, object?>
        {
            ["role"] = "assistant",
            ["content"] = assistantMessage
        };
        if (outToolCalls.Count > 0)
            message["tool_calls"] = outToolCalls;

        var envelope = new Dictionary<string, object>
        {
            ["id"] = outcome.ConversationId.Length > 0 ? outcome.ConversationId : ("agy-" + Guid.NewGuid().ToString("N")),
            ["object"] = "chat.completion",
            ["model"] = string.IsNullOrWhiteSpace(outcome.InitModel) ? string.Empty : outcome.InitModel,
            ["choices"] = new[]
            {
                new Dictionary<string, object>
                {
                    ["index"] = 0,
                    ["finish_reason"] = outToolCalls.Count > 0 ? "tool_calls" : "stop",
                    ["message"] = message
                }
            }
        };
        if (outcome.Usage is { Count: > 0 }) envelope["usage"] = outcome.Usage;
        httpStatus = 200;
        responseJson = JsonSerializer.Serialize(envelope, CompactJson);
    }

    private static string ErrorJson(string message) =>
        JsonSerializer.Serialize(new Dictionary<string, object>
        {
            ["error"] = new Dictionary<string, object>
            {
                ["message"] = message,
                ["type"] = "agy_cli_error"
            }
        }, CompactJson);

    private static JsonElement UnwrapNested(JsonElement root, params string[] keys)
    {
        foreach (string key in keys)
            if (root.TryGetProperty(key, out var sub) && sub.ValueKind == JsonValueKind.Object)
                return sub;
        return root;
    }

    private static bool HasNonNullProperty(JsonElement obj, string key) =>
        obj.TryGetProperty(key, out var el) && el.ValueKind is not (JsonValueKind.Null or JsonValueKind.Undefined);

    private static string GetString(JsonElement obj, string key) =>
        obj.TryGetProperty(key, out var el) && el.ValueKind == JsonValueKind.String
            ? (el.GetString() ?? string.Empty)
            : string.Empty;

}
