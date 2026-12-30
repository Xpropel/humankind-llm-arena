using System.Globalization;
using System.Text.Json;

namespace HumankindArena.Orchestrator.Llm;

// Optional private diagnostic. Never an input to accounting, player data,
// recovery or provider validation. Called only after the ordinary recording lock.
internal static class CodexDeadlineWriter
{
    static bool Eligible(LlmCallAuditRecord r,CodexDeadlineData d)
    {
        if(r is not {Succeeded:false,ParseSucceeded:false,Attempts:1,TransportTraceVersion:1,HttpStatusCode:0,
            FinalTransportStage:"CodexTimeout",ErrorMessage:"CodexTimeout",StreamRequested:false,WireMatches:false,
            RequestedModel:CodexSeat.Model,ReasoningEffort:"max",MaxOutputTokens:CodexSeat.LocalOutputLimit,
            ServedModel:"",RequestId:"",FinishReason:"",PriorRetries:{Count:0},PriorHttpStatuses:{Length:0},
            PriorConnectionFailures:{Count:0},RetryNotBeforeUtc:null,PromptTokens:null,CompletionTokens:null,
            ReasoningTokens:null,CachedTokens:null,TotalTokens:null,UsageReported:false,PromptUsageReported:false,
            CompletionUsageReported:false,ReasoningUsageReported:false,CacheUsageReported:false,ProviderUsage:null,
            CommandCount:0,ResponseChars:0,ReasoningChars:0,SseChunkCount:0,ReturnedToolDigests:{Length:0},
            ConsultedTopics:{Count:0},CodexWrite:null,CodexNotices:null,CodexUnclosed:null,AgyWrite:null,
            TtftMs:null,OutputCapExceeded:null,Turn:>0,EmpireIndex:>=0 and <4,CallIndexWithinTurn:>0,CallSequence:>0} ||
            !double.IsFinite(r.TotalElapsedMs) || d is not {Schema:1,ElapsedMs:>=0,StageMs:>=0,
                AcceptedEvents:>=0 and <=262144,RetryNotices:>=0 and <=4,LastEventMs:>=-1} ||
            d.ElapsedMs>r.TotalElapsedMs+1 || d.StageMs>d.ElapsedMs || d.LastEventMs>d.ElapsedMs ||
            !Enum.IsDefined(d.Stage) || (d.LastEventMs<0)!=(d.AcceptedEvents==0) ||
            d.CloseOnlyObserved && (int)d.Stage is not (>=9 and <=11))return false;
        long last=-1;bool absent=false;
        foreach(long stamp in new[]{d.StartedMs,d.TurnWriteMs,d.TurnFlushedMs,d.TurnBoundMs,d.InputEchoMs,
            d.FirstAnswerMs,d.AnswerClosedMs,d.UsageEventMs,d.TerminalMs}){
            if(stamp==-1){absent=true;continue;}
            if(absent || stamp<0 || stamp<last || stamp>d.ElapsedMs)return false;
            last=stamp;
        }
        int phase=(int)d.Stage;
        return (phase>=3)==(d.StartedMs>=0) && (phase>=5)==(d.TurnWriteMs>=0) &&
            (phase>=6)==(d.TurnFlushedMs>=0) && (phase>=8)==(d.TerminalMs>=0) &&
            (phase<11 || d.LocalExitObserved) && (!d.LocalExitObserved || phase>=3) &&
            (d.LastEventMs<0 || d.StartedMs>=0 && d.LastEventMs>=d.StartedMs) &&
            (d.InputEchoMs<0 || d.InputEchoMs<=d.LastEventMs) &&
            (d.TerminalMs<0 || d.TerminalMs==d.LastEventMs) && (d.RetryNotices==0 || d.InputEchoMs>=0);
    }

    internal static bool TryCommit(string run,string directory,string prefix,LlmCallAuditRecord r,CodexDeadlineData value)
    {
        try{
            if(!Eligible(r,value) || !Path.IsPathFullyQualified(run) || !Path.IsPathFullyQualified(directory) ||
               prefix!="call_"+r.CallIndexWithinTurn.ToString("D2",CultureInfo.InvariantCulture))return false;
            string expected=Path.Combine(Path.GetFullPath(run),"turns",
                "turn_"+r.Turn.ToString("D4",CultureInfo.InvariantCulture),"empire_"+r.EmpireIndex.ToString(CultureInfo.InvariantCulture));
            if(directory!=expected || Path.GetFullPath(directory)!=expected)return false;
            for(DirectoryInfo? dir=new(directory);dir!=null;dir=dir.Parent)
                if(!dir.Exists || (dir.Attributes&FileAttributes.ReparsePoint)!=0)return false;
            string meta=Path.Combine(expected,prefix+"_meta.json");
            if(!File.Exists(meta) || (File.GetAttributes(meta)&FileAttributes.ReparsePoint)!=0)return false;
            // A missing, truncated or stale sidecar has no meaning. Never
            // overwrite, retry, remove, or recover a file. No new directories.
            byte[] bytes=JsonSerializer.SerializeToUtf8Bytes(value);
            if(bytes.Length>1024)return false;
            using var stream=new FileStream(Path.Combine(expected,prefix+"_codex_deadline.json"),
                FileMode.CreateNew,FileAccess.Write,FileShare.None);
            stream.Write(bytes);stream.WriteByte((byte)'\n');
            return true;
        }catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or ArgumentException or
            InvalidOperationException or NotSupportedException or JsonException or System.Security.SecurityException){
            System.Diagnostics.Trace.TraceWarning("The optional Codex timeout diagnostic could not be saved.");
            return false;
        }
    }
}
