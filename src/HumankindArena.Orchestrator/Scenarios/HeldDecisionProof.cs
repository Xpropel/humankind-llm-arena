using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator;

internal sealed partial class HeldDecisionPermit
{
    internal static bool CertificateMatches(ReadOnlySpan<byte> raw, string certificate) =>
        raw.Length is > 0 and < 32768 && Hex(certificate) &&
        Convert.ToHexString(SHA256.HashData(raw)) == certificate;

    // Other seats can append a successful call out of sequence. TrialPauseBindings
    // still verifies unique contiguous keys and increasing order for each seat.
    internal static bool TerminalBound(long key, long row, long last) =>
        key > 0 && key <= last && row > 0 && row <= last && (row == last) == (key == last);

    internal static Evidence Read(string path,string certificate)
    {
        var file = new FileInfo(path);
        Must(file.Exists && (file.Attributes & FileAttributes.ReparsePoint) == 0, "review path");
        using var input = file.Open(FileMode.Open, FileAccess.Read, FileShare.Read);
        Must(input.Length is > 0 and < 32768, "review size");
        var raw = new byte[(int)input.Length];
        input.ReadExactly(raw);
        Must(input.ReadByte() == -1 && CertificateMatches(raw, certificate), "review bytes");
        using var doc=JsonDocument.Parse(raw);
        var keys=doc.RootElement.EnumerateObject().Select(p=>p.Name).ToArray();
        Must(keys.Length==keys.Distinct(StringComparer.OrdinalIgnoreCase).Count() &&
            keys.Order().SequenceEqual(typeof(Evidence).GetProperties().Select(p=>p.Name).Order()),"review fields");
        var e=JsonSerializer.Deserialize<Evidence>(raw)!;
        Must(e.Version==1 && e.UsageUncertain && e.NewDecisionOnly && e.NoResearchCredit &&
            e.FailedAt.Offset==TimeSpan.Zero && e.FailedAt!=default && e.FailedAt<DateTimeOffset.UtcNow && e.Sequence>1 &&
            e.Frame>0 && e.Turn>0 && e.Round>1 && e.Seat>=0 && e.PriorObservation>0 &&
            Hex(e.RequestHash) && Hex(e.PriorArchiveSha) && Hex(e.InventorySha) && Hex(e.Proof) &&
            Guid.TryParseExact(e.OldHost,"N",out _) && e.Directory==Path.GetFullPath(e.Directory) &&
            e.Directory==Path.TrimEndingDirectorySeparator(e.Directory) && Path.GetFileName(e.Directory)==e.Run &&
            !string.IsNullOrWhiteSpace(e.Game) && !string.IsNullOrWhiteSpace(e.Load),"review conditions");
        Verify(e.Config,e.ConfigSha);
        Verify(e.Handoff,e.ReportSha);
        Verify(typeof(ArenaMatchRunner).Assembly.Location,e.HostSha);
        Verify(typeof(ManualRepository).Assembly.Location,e.ClientSha);
        Verify(typeof(GameOverviewDto).Assembly.Location,e.ContractsSha);
        return e;
    }

    internal void RequireCurrent(GameOverviewDto g, TurnBarrierStatusDto b, ArenaMatchConfig cfg, TrialReplies replies)
    {
        Must(g.EndGameStatus == "NotEnded" && g.FinalScoreboard == null &&
            g.GameId == grant.Game && g.LoadId == grant.Load && g.Turn == grant.Turn &&
            target.Matches(TrialBuild.Require(g.Modules)) &&
            HeldRoster.Eligible(g, b, cfg.EmpireCount, Seat, grant.Frame, replies.Seats) &&
            replies.Matches(g, b, cfg), "current player roster and active frame");
    }

    private void VerifyHistory(MatchManifestRecord m,ArenaMatchConfig cfg)
    {
        long seq=0;LlmCallAuditRecord? last=null,previous=null;
        foreach(var line in File.ReadLines(Receipt("llm_calls.jsonl")))
        {
            var a=JsonSerializer.Deserialize<LlmCallAuditRecord>(line)!;
            Must(TerminalBound(a.CallSequence,++seq,CallSequence) && (seq==CallSequence ||
                a.Succeeded && a.HttpStatusCode==200 && a.WireMatches==true && a.ParseSucceeded &&
                a.TransportTraceVersion==1 && a.PriorConnectionFailures.Count==0 &&
                a.PriorRetries!=null && a.PriorRetries.All(r=>r.Reason==RetryReason.HttpStatus) &&
                a.Attempts==a.PriorHttpStatuses.Length+1 && AttemptAccounting.PriorConsistent(a,true)),"previous calls");
            if(seq<CallSequence && a.EmpireIndex==Seat && a.Turn==Turn)previous=a;
            last=a;
        }
        Must(seq==m.TotalLlmCalls && seq==CallSequence && last!=null && last.TimestampUtc==FailedAtUtc &&
            last.RequestSha256==RequestSha256 && last.EmpireIndex==Seat && last.Turn==Turn && last.Round==Round &&
            previous?.Round==Round-1 && previous.DecisionView is {Schema:1} view &&
            view.Turn==Turn && view.Seat==Seat && view.Frame<=grant.Frame &&
            view.SeatObservation==grant.PriorObservation && view.CapturedAtUtc<FailedAtUtc &&
            PlainLoss(last,cfg.PlayerRoundsPerTurn,cfg.ResolveProfileForEmpire(Seat)),"loss and prior reading");
        string folder=Path.Combine(RunDirectory,"turns",$"turn_{Turn:D4}",$"empire_{Seat}");
        string prefix=Path.Combine(folder,$"call_{Round:D2}");
        Must(Path.Combine(RunDirectory,last!.RelativePromptPath!)==prefix+"_prompt.md" &&
            Path.Combine(RunDirectory,last.RelativeResponsePath!)==prefix+"_response.txt" &&
            Path.Combine(RunDirectory,last.RelativeReasoningPath!)==prefix+"_reasoning.md" &&
            new FileInfo(prefix+"_response.txt").Length==0 && new FileInfo(prefix+"_reasoning.md").Length==0 &&
            !File.Exists(Path.Combine(folder,"session_complete.marker")),"empty local reply");
        Verify(prefix+"_request.json",RequestSha256);
        long ledger=0;
        var chain=MatchTelemetryRecorder.ActionAuditGenesisHash;
        foreach(var line in File.ReadLines(Receipt("action_audit.jsonl")))
        {
            using var doc=JsonDocument.Parse(line,new JsonDocumentOptions{MaxDepth=100});
            var item=doc.RootElement;
            string digest=MatchTelemetryRecorder.ComputeCanonicalActionAuditHash(Encoding.UTF8.GetBytes(line),"Hash");
            Must(item.GetProperty("Hash").GetString()==digest && item.GetProperty("PrevHash").GetString()==chain,
                "complete action chain");
            chain=digest;
            ++ledger;
            if(item.GetProperty("Turn").GetInt32()==Turn)
                Must(item.GetProperty("OrderType").GetString()!="OrderEmpireReady" &&
                    (item.GetProperty("EmpireIndex").GetInt32()!=Seat || item.GetProperty("Round").GetInt32()<Round),
                    "no release or effect");
        }
        Must(ledger==m.TotalCommandsExecuted,"order count");
        foreach(var line in File.ReadLines(Receipt("tool_calls.jsonl")))
        {
            using var doc=JsonDocument.Parse(line);
            var item=doc.RootElement;
            Must(item.GetProperty("ProviderCallSequence").GetInt64()<CallSequence &&
                (item.GetProperty("Turn").GetInt32()!=Turn || item.GetProperty("EmpireIndex").GetInt32()!=Seat ||
                item.GetProperty("Round").GetInt32()<Round),"no returned tool");
        }
    }

    internal static HeldDecisionPermit Bind(Evidence e,string token,PreparedBranch branch,ArenaMatchConfig cfg,
        GameOverviewDto g,TurnBarrierStatusDto b)
    {
        Must(branch.Game==e.Game && branch.Load==e.Load && branch.Build!=null &&
            g.GameId==e.Game && g.LoadId==e.Load && g.Turn==e.Turn && g.SandboxFrame==e.Frame &&
            g.CurrentSandboxState=="SandboxState_TurnMain" && g.EndGameStatus=="NotEnded" &&
            b.GameId==e.Game && b.LoadId==e.Load && b.Turn==e.Turn && b.SandboxFrame==e.Frame &&
            b.SnapshotReadable==true && HeldRoster.Eligible(g,b,cfg.EmpireCount,e.Seat,e.Frame,null),
            "held session");
        var source=branch.Build!;
        var target=TrialBuild.Require(g.Modules);
        // A host-only migration is explicitly marked as a different build. The
        // legacy trial entry point cannot authorize this change or this failure.
        Must(source.Host==e.OldHost && target.Host!=source.Host && source.Matches(source) &&
            TrialBuild.SameGame(source.Game,target.Game) && source.Contracts==target.Contracts &&
            source.Client==target.Client && source.ManualsSha256==target.ManualsSha256,"module continuity");
        var p=new HeldDecisionPermit(e,token,source,target);
        p.ConfirmParent();
        var m=JsonSerializer.Deserialize<MatchManifestRecord>(ManifestFile.ReadText(p.Receipt("match_manifest.json")))!;
        Must(m.Status=="PausedForPlayerInput" && !m.ConfirmedGameEnd && m.GameResult==null &&
            m.TotalLlmCalls==e.Sequence && m.LastRecordedTurn==e.Turn && m.RunId==e.Run && m.GameId==e.Game &&
            m.LastLoadId==e.Load && m.PendingOrders==0 && m.SameTurnIndexSchema==1 &&
            m.SameTurnIndexRows>0 && Hex(m.SameTurnIndexSha256) && m.Build is {} old &&
            new TrialBuild(old.Game,old.Contracts,old.Host,old.Client,old.ManualsSha256).Matches(source) &&
            m.ToolCatalogSha256==MatchTelemetryRecorder.ComputeToolCatalogSha256() &&
            m.SystemPromptSha256==MatchTelemetryRecorder.ComputeSystemPromptTemplateSha256(cfg),
            "matched opening, journals and tools");
        p.VerifyHistory(m,cfg);
        MatchTelemetryRecorder.ValidateResume(e.Directory,g,cfg);
        return p;
    }
}
