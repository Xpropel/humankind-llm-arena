using System.Text.Json;

namespace HumankindArena.Orchestrator;

// Narrow exception for a protected continuation that never reached an HTTP handler.
// The caller still checks phase, exact build, live branch, full history, remaining
// rounds, and absence of any dispatch for this call. It never replays the request.
internal static class LocalInputLimit
{
    internal static bool Proven(LlmCallAuditRecord r,LlmEndpointProfile profile)
    {
        if(r is not {Succeeded:false,ParseSucceeded:false,StreamRequested:false,WireMatches:false,
            FinalTransportStage:"BudgetPreflight",HttpStatusCode:0,Attempts:0,Round:>1,CallSequence:>0,
            SubPhaseIndex:1,PhaseKind:"Interactive",CommandCount:0,ResponseChars:0,ReasoningChars:0,SseChunkCount:0,
            PromptTokens:null,CompletionTokens:null,ReasoningTokens:null,CachedTokens:null,TotalTokens:null,
            PromptUsageReported:false,CompletionUsageReported:false,UsageReported:false,ReasoningUsageReported:false,
            CacheUsageReported:false,OutputCapExceeded:null,ProviderUsage:null,AgyWrite:null,CodexWrite:null,
            ParallelToolCallsWireSent:null,PriorHttpStatuses:{Length:0},PriorConnectionFailures:{Count:0},
            ReturnedToolDigests:{Length:0},BudgetMode:"EqualBudgetResearch"} ||
            r.PriorRetries is {Count:>0} || r.Round!=r.CallIndexWithinTurn || r.RequestedModel!=profile.Model ||
            r.ReasoningEffort!=profile.ReasoningEffort || r.MaxOutputTokens!=profile.MaxOutputTokens ||
            !string.IsNullOrEmpty(r.RequestSha256) || !string.IsNullOrEmpty(r.ServedModel) ||
            !string.IsNullOrEmpty(r.RequestId) || !string.IsNullOrEmpty(r.FinishReason) ||
            r.BudgetCheck is not {Enforced:true,ActualInput:null,PostflightViolation:null,
                PreflightViolation:"EstimatedInputCapExceeded" or "EstimatedContextExceeded" or "CodexInputTooLong",
                InputLimit:>0,ContextWindow:>0,OutputReserve:>0,CandidateUtf8Bytes:>0} b ||
            r.ErrorMessage!=b.PreflightViolation || b.WireCompaction?.Applied==true ||
            b.InputLimit!=r.EffectiveInputBudgetTokens || b.InputLimit!=r.EffectiveInputTokenCap ||
            b.ContextWindow!=r.ConfiguredContextWindowTokens || b.OutputReserve!=r.EffectiveOutputReserveTokens ||
            b.OutputReserve<profile.MaxOutputTokens || b.OutputReserve>=b.ContextWindow ||
            profile.IsAgyCli()!=b.AgyPromptAndSchemaBytes.HasValue || profile.IsCodexCli()!=b.CodexInputBytes.HasValue ||
            profile.IsCodexCli()!=b.CodexInputCharacters.HasValue || b.CodexInputCharacters is <=0 ||
            b.CodexInputCharacters>b.CandidateUtf8Bytes || b.CodexInputBytes is <=0 or >int.MaxValue ||
            b.AgyPromptAndSchemaBytes is <=0 or >int.MaxValue)return false;
        long bytes=b.AgyPromptAndSchemaBytes is long agy ? Math.Max(b.CandidateUtf8Bytes,agy) : b.CandidateUtf8Bytes;
        if(b.CodexInputBytes is long localBytes)bytes=Math.Max(bytes,localBytes);
        long expected=(long)Math.Ceiling(bytes/PromptContextBudgetConfig.ConservativeCharsPerToken);
        string reason=b.CodexInputCharacters>Llm.CodexSeat.InputCharacterLimit?"CodexInputTooLong":
            expected>b.InputLimit?"EstimatedInputCapExceeded":
            expected+b.OutputReserve>b.ContextWindow?"EstimatedContextExceeded":"";
        return b.EstimatedInputTokens==expected && reason==b.PreflightViolation;
    }

    internal static bool FilesMatch(string directory,LlmCallAuditRecord row,string ledgerLine)
    {
        if(row.EmpireIndex<0 || row.Turn<=0 || row.Round<2 || row.Round!=row.CallIndexWithinTurn)return false;
        string part=Path.Combine(directory,"turns");
        static bool Plain(string name)=>!File.GetAttributes(name).HasFlag(FileAttributes.ReparsePoint);
        if(!Plain(part) || !Plain(part=Path.Combine(part,$"turn_{row.Turn:D4}")) ||
            !Plain(part=Path.Combine(part,$"empire_{row.EmpireIndex}")))return false;
        string prefix=Path.Combine(part,$"call_{row.Round:D2}_");
        foreach(string file in new[]{"request.json","response.txt","reasoning.md"}){
            var info=new FileInfo(prefix+file);
            if(!info.Exists || info.Length!=0 || !Plain(info.FullName))return false;
        }
        string meta=prefix+"meta.json";
        if(!File.Exists(meta) || !Plain(meta) ||
            Directory.EnumerateFileSystemEntries(part,$"call_{row.Round:D2}_raw_response*").Any())return false;
        using var saved=JsonDocument.Parse(File.ReadAllBytes(meta));
        using var line=JsonDocument.Parse(ledgerLine);
        OpenAiStreamingClient.VerifyAgyJson(saved.RootElement);
        OpenAiStreamingClient.VerifyAgyJson(line.RootElement);
        return JsonSerializer.Serialize(saved.RootElement)==JsonSerializer.Serialize(line.RootElement) &&
            JsonSerializer.Serialize(saved.RootElement.Deserialize<LlmCallAuditRecord>())==JsonSerializer.Serialize(row);
    }

    internal static string Advisory(RequestBudgetCheck? previous)
    {
        if(previous is not {Enforced:true,PreflightViolation:null,PostflightViolation:null,InputLimit:>0,
            ContextWindow:>0,EstimatedInputTokens:>0,ActualInput:>0})return "";
        long cap=Math.Min(previous.InputLimit.Value,previous.ContextWindow.Value-(long)previous.OutputReserve);
        if(cap<=0 || previous.EstimatedInputTokens>cap || previous.EstimatedInputTokens*10<cap*7)return "";
        return " The previous request used at least 70% of the local input estimate limit. Earlier reasoning and tool history count toward this limit. Prioritize outstanding decisions, keep follow-ups focused, and use end_turn when ready. A long session can pause before you use every response.";
    }
}
