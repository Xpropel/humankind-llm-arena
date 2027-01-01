using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using HumankindArena.Contracts;
using HumankindArena.CliHost;

namespace HumankindArena.Orchestrator;

// The original call remains a failed, potentially billable send. This grant
// only covers one different decision made after the recorded loss.
internal sealed partial class HeldDecisionPermit
{
    internal sealed record Evidence(int Version,string Directory,string Config,string Handoff,
        string ConfigSha,string ReportSha,string ManifestSha,string CallsSha,string ToolsSha,
        string OrdersSha,string IndexSha,string PriorArchiveSha,string InventorySha,
        string HostSha,string OldHost,string ClientSha,string ContractsSha,string Proof,
        string Game,string Load,string Run,int Turn,int Frame,int Seat,int Round,long Sequence,
        long PriorObservation,DateTimeOffset FailedAt,string RequestHash,bool UsageUncertain,
        bool NewDecisionOnly,bool NoResearchCredit);

    private readonly Evidence grant;
    private readonly string certificate;
    private readonly TrialBuild source, target;
    private int checkedRow, active, consumed;
    internal int Turn => grant.Turn;
    internal int Seat => grant.Seat;
    internal int Round => grant.Round;
    internal long CallSequence => grant.Sequence;
    internal string RequestSha256 => grant.RequestHash;
    internal string GameId => grant.Game;
    internal string LoadId => grant.Load;
    internal DateTimeOffset FailedAtUtc => grant.FailedAt;
    internal string RunDirectory => grant.Directory;
    private HeldDecisionPermit(Evidence e,string certificate,TrialBuild source,TrialBuild target)
    {
        grant=e;this.certificate=certificate;this.source=source;this.target=target;
    }

    private static void Must(bool valid,string check)
    {
        if(!valid)throw new InvalidDataException("A new decision was not authorized. Check "+check+".");
    }

    internal static bool Hex(string? s)=>s is {Length:64} && s.All(char.IsAsciiHexDigit);
    private static string Digest(string path)
    {
        var file=new FileInfo(path);
        Must(file.Exists && file.LinkTarget==null && (file.Attributes&FileAttributes.ReparsePoint)==0,
            "input file");
        using var stream=file.Open(FileMode.Open,FileAccess.Read,FileShare.Read);
        return Convert.ToHexString(SHA256.HashData(stream));
    }
    internal static void Verify(string path,string sha)
    {
        Must(Hex(sha)&&Digest(path)==sha,"evidence digest");
    }

    private string Receipt(string name)=>Path.Combine(RunDirectory,name);
    internal static bool PlainLoss(LlmCallAuditRecord a,int limit,LlmEndpointProfile p)
    {
        return a.CallSequence>1 && a.Turn>0 && a.EmpireIndex>=0 && a.Round>1 && a.Round<limit &&
            a.PhaseKind=="Interactive" && a.SubPhaseIndex==1 && a.SubPhase==1 &&
            a.Round==a.CallIndexWithinTurn && !a.Succeeded && !a.UsageReported &&
            !a.PromptUsageReported && !a.CompletionUsageReported && !a.CacheUsageReported &&
            !a.ReasoningUsageReported && a.ProviderUsage==null && a.DecisionView==null &&
            a.FinalTransportStage=="AmbiguousPostSend" && a.HttpStatusCode==0 &&
            a.Attempts==1 && a.TransportTraceVersion==1 &&
            a.PriorHttpStatuses is {Length:0} && a.PriorRetries is {Count:0} &&
            a.PriorConnectionFailures is {Count:1} details &&
            details.TryGetValue(1,out var hint) && hint=="PostSendTransportReset [ResponseEnded]" &&
            a.TimestampUtc!=default && a.TimestampUtc.Offset==TimeSpan.Zero &&
            a.RetryNotBeforeUtc==null && a.StreamRequested==false && a.WireMatches==false &&
            a.PromptTokens==null && a.CompletionTokens==null && a.ReasoningTokens==null &&
            a.CachedTokens==null && a.TotalTokens==null && a.SseChunkCount==0 &&
            a.ReasoningChars==0 && a.ResponseChars==0 && !a.ParseSucceeded &&
            a.CommandCount==0 && a.ReturnedToolDigests is not {Length:>0} && a.ConsultedTopics is not {Count:>0} &&
            a.OutputCapExceeded!=true && string.IsNullOrEmpty(a.FinishReason) && !string.IsNullOrWhiteSpace(a.ErrorMessage) &&
            a.BudgetCheck is {Enforced:true,PreflightViolation:null,PostflightViolation:null} &&
            Hex(a.RequestSha256) && a.CodexUnclosed==null && a.CodexWrite==null && a.CodexNotices==null &&
            a.TotalElapsedMs>0 && double.IsFinite(a.TotalElapsedMs) &&
            !p.IsCodexCli() && a.RequestedModel==p.Model && a.ReasoningEffort==p.ReasoningEffort &&
            a.MaxOutputTokens==p.MaxOutputTokens && string.IsNullOrEmpty(a.ServedModel) &&
            !TrialReplies.Recoverable(a,limit,p);
    }

    internal bool ConsumeFailedRow(LlmCallAuditRecord failed,int limit,LlmEndpointProfile profile)
    {
        if(failed.CallSequence!=CallSequence || failed.Turn!=Turn || failed.EmpireIndex!=Seat ||
           failed.Round!=Round || failed.TimestampUtc!=FailedAtUtc || failed.RequestSha256!=RequestSha256 ||
           !PlainLoss(failed,limit,profile))return false;
        return Interlocked.CompareExchange(ref checkedRow,1,0)==0;
    }

    private void ConfirmJournals()
    {
        Verify(Receipt("llm_calls.jsonl"),grant.CallsSha);
        Verify(Receipt("tool_calls.jsonl"),grant.ToolsSha);
        Verify(Receipt("action_audit.jsonl"),grant.OrdersSha);
        Verify(Receipt("action_view_index.jsonl"),grant.IndexSha);
        Must(!Path.Exists(Receipt("provider_changes.jsonl")),"unchanged provider");
    }

    internal void ConfirmParent()
    {
        // Archive and inventory identities refer to external operator checks.
        // These inputs are reopened by the host and must still match at claim.
        Verify(grant.Config,grant.ConfigSha);
        Verify(grant.Handoff,grant.ReportSha);
        Verify(Receipt("match_manifest.json"),grant.ManifestSha);
        ConfirmJournals();
        Must(FreeDestinations(RunDirectory), "unused operator decision");
    }

    internal static bool FreeDestinations(string directory)
    {
        string[] reserved = ["held_decision_claim.json", "held_decision_send.json", "trial_continuations.jsonl"];
        return !reserved.Any(name => Path.Exists(Path.Combine(directory, name))) &&
            !Directory.EnumerateFileSystemEntries(directory).Any(entry =>
                reserved.Contains(Path.GetFileName(entry), StringComparer.OrdinalIgnoreCase));
    }

    private static void RecordOnce(string file,object value)
    {
        byte[] raw=JsonSerializer.SerializeToUtf8Bytes(value);
        using(var stream=new FileStream(file,FileMode.CreateNew,FileAccess.Write,FileShare.None))
        {
            stream.Write(raw);
            stream.Flush(true);
        }
        Verify(file,Convert.ToHexString(SHA256.HashData(raw)));
    }
    private string? claimHash;
    internal void Claim(CancellationToken ct)
    {
        Must(checkedRow==1 && Interlocked.CompareExchange(ref active,1,0)==0,"single loss");
        ConfirmParent();
        ct.ThrowIfCancellationRequested();
        string file=Receipt("held_decision_claim.json");
        RecordOnce(file,new {Schema=1,Time=DateTimeOffset.UtcNow,Action="AbandonUnansweredSend",
            grant.Game,grant.Load,grant.Run,Turn,Seat,Round,CallSequence,RequestSha256,grant.ManifestSha,
            grant.CallsSha,grant.PriorArchiveSha,grant.InventorySha,CertificateSha256=certificate,
            SourceBuild=source,ControllerBuild=target,UsageUnknown=true,MatchedTrial=false,
            ResumeAt=Round+1,ResearchCredit=0});
        claimHash=Digest(file);
    }

    internal static bool Shifted(string? oldHash,string? newHash,DecisionViewStamp point,
        int turn,int seat,int frame,long observation,DateTimeOffset lost)
    {
        return Hex(oldHash) && Hex(newHash) && !string.Equals(oldHash,newHash,StringComparison.OrdinalIgnoreCase)
            && point is {Schema:1} && point.Seat==seat && point.Turn==turn && point.Frame>=frame &&
            point.SeatObservation>observation && point.CapturedAtUtc>lost;
    }
    internal void CommitSend(string newRequestSha256,DecisionViewStamp point)
    {
        Must(active==1 && claimHash!=null && checkedRow==1 && Shifted(RequestSha256,newRequestSha256,point,
            Turn,Seat,grant.Frame,grant.PriorObservation,FailedAtUtc) &&
            Interlocked.CompareExchange(ref consumed,1,0)==0,"fresh decision");
        Verify(Receipt("held_decision_claim.json"),claimHash!);
        ConfirmJournals();
        var m=JsonSerializer.Deserialize<MatchManifestRecord>(ManifestFile.ReadText(Receipt("match_manifest.json")));
        Must(m!=null && m.GameId==GameId && m.LastLoadId==LoadId && m.RunId==grant.Run &&
            m.Status=="Running" && m.LastRecordedTurn==Turn && m.TotalLlmCalls==CallSequence &&
            !m.ConfirmedGameEnd && m.GameResult==null && m.PendingOrders==0 &&
            m.Build is {} stamp && source.Matches(new TrialBuild(stamp.Game,stamp.Contracts,stamp.Host,
                stamp.Client,stamp.ManualsSha256)),
            "unmodified call count");
        // The manifest identifies the original host. Only the append-only
        // continuation and the claim identify the new controller.
        using var note = JsonDocument.Parse(File.ReadLines(Receipt("trial_continuations.jsonl")).Single());
        var change = note.RootElement;
        Must(change.GetProperty("Turn").GetInt32() == Turn &&
            change.GetProperty("ResumeFrame").GetInt32() == grant.Frame &&
            change.GetProperty("GameId").GetString() == GameId && change.GetProperty("LoadId").GetString() == LoadId &&
            target.Matches(change.GetProperty("Build").Deserialize<TrialBuild>()), "controller transition");
        RecordOnce(Receipt("held_decision_send.json"),new {Schema=1,Time=DateTimeOffset.UtcNow,
            ClaimSha256=claimHash,Turn,Seat,Round=Round+1,NextSequence=CallSequence+1,
            PriorFailedSequence=CallSequence,PriorUsageUnknown=true,NewRequestSha256=newRequestSha256,
            NewView=point,State="AuthorizedBeforeSend",ResearchCredit=0});
    }
}
