using System.Text.Json;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

// Separate operator action. The original scenario resume command and its
// decision about an ambiguous send are intentionally left unchanged.
internal static class HeldDecisionCommand
{
    internal static async Task<int> Run(string[] args,CancellationToken ct)
    {
        if(args.Length!=3 || args[0] is not ("inspect" or "start-new-input"))
            throw new ArgumentException("held-decision (inspect|start-new-input) <review> <digest>");
        bool write=args[0]=="start-new-input";
        var info=HeldDecisionPermit.Read(args[1],args[2]);
        using var handoffRead=File.Open(info.Handoff, FileMode.Open, FileAccess.Read, FileShare.Read);
        using var configRead=File.Open(info.Config, FileMode.Open, FileAccess.Read, FileShare.Read);
        HeldDecisionPermit.Verify(info.Handoff,info.ReportSha);
        HeldDecisionPermit.Verify(info.Config,info.ConfigSha);
        using var report=ScenarioPlan.Read(info.Handoff);
        var branch=PreparedBranch.FromReport(report.RootElement);
        var cfg=ArenaMatchConfig.LoadFromFile(info.Config);
        var plan=branch.Plan;
        plan.Validate();
        PreparationOrder.ValidateFieldChoices(plan,playerRun:true);
        if(cfg.ResumeOnOfficialDeepSeek || plan.Players is not {} players ||
           cfg.PlayerSeats!=null && !players.Seats.Order().SequenceEqual(cfg.PlayerSeats.Order()) ||
           !players.Seats.Order().SequenceEqual(Enumerable.Range(0,plan.SeatCount)) ||
           !players.ManualBattles || players.Turns<=0 || plan.NewGame!=null ||
           !string.Equals(cfg.BridgeBaseUrl.TrimEnd('/'),ScenarioRunner.Local,StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Held player policy mismatch.");
        cfg.PlayerSeats=players.Seats;
        cfg.RequireManualBattles=true;
        cfg.MaxTurns=checked(plan.TargetTurn+players.Turns)-1;
        cfg.EmpireCount=plan.SeatCount;
        cfg.RequireModelDecisions=true;
        cfg.EnableTacticalBattles=true;
        cfg.AutoSaveEveryNTurns=0;
        if(write && cfg.MissingPlayerCredential(players.Seats))
            throw new InvalidDataException("Private model access missing.");
        RecordingSpace.Require(info.Directory);
        using var bridge=new BridgeApiClient(ScenarioRunner.Local);
        var health=await bridge.TryGetHealthAsync(ct);
        if(health?.PluginVersion!=ArenaRelease.Current || !health.IsInGame ||
            !PlayerViewBoundary.SupportsLiveOrders(health.PluginVersion))
            throw new InvalidDataException("Expected the existing protected game.");
        var live=await bridge.ReadControllerOverviewAsync(ct);
        bridge.BindLiveMatch(live);
        var state=await bridge.GetTurnBarrierStatusAsync(ct);
        var permit=HeldDecisionPermit.Bind(info,args[2],branch,cfg,live,state);
        Console.WriteLine("Verified the recorded host, replacement host, unchanged client and complete action chain.");
        var replies=TrialReplies.LoadHeldDecision(info.Directory,branch,live,state,cfg,permit);
        Console.WriteLine($"Verified T{replies.Turn} with {replies.Seats.Length} living seats and {replies.Interrupted.Count} lost decision. No new budget.");
        if(!write)
        {
            using var localOnly=new OpenAiStreamingClient();
            var inspector=new ArenaMatchRunner(cfg,bridge,localOnly,new ManualRepository())
            {
                Prepared=new ArenaMatchRunner.Handoff(branch.Id,branch.Turn,branch.Digest),
                Replies=replies,HeldAdvance=permit,Reentry=branch.Reentry
            };
            await inspector.VerifyHeldInputAsync(live,info.Directory,ct);
            Console.WriteLine("Fresh player clock and current register verified.");
            MatchTelemetryRecorder.InspectHeld(cfg,info.Directory,ct);
            permit.ConfirmParent();
            var g=await bridge.ReadControllerOverviewAsync(ct);
            permit.RequireCurrent(g,await bridge.GetTurnBarrierStatusAsync(ct),cfg,replies);
            ct.ThrowIfCancellationRequested();
            Console.WriteLine("Full recording restored read-only. No model call, order or claim.");
            return 0;
        }
        ct.ThrowIfCancellationRequested();
        using var lease=new FileStream(Path.Combine(info.Directory,"reply.lock"),FileMode.OpenOrCreate,
            FileAccess.ReadWrite,FileShare.None);
        var latest=await bridge.ReadControllerOverviewAsync(ct);
        using var llm=new OpenAiStreamingClient();
        var runner=new ArenaMatchRunner(cfg,bridge,llm,new ManualRepository())
        {
            Prepared=new ArenaMatchRunner.Handoff(branch.Id,branch.Turn,branch.Digest),
            Replies=replies,HeldAdvance=permit,Reentry=branch.Reentry
        };
        permit.RequireCurrent(latest,await bridge.GetTurnBarrierStatusAsync(ct),cfg,replies);
        await runner.VerifyHeldInputAsync(latest,info.Directory,ct);
        string run=await runner.RunMatchAsync(30,true,ct,resumeRunDirectory:info.Directory);
        var m=JsonSerializer.Deserialize<MatchManifestRecord>(ManifestFile.ReadText(Path.Combine(run,"match_manifest.json")));
        return m?.Status=="Completed"?0:2;
    }
}

public sealed partial class MatchTelemetryRecorder
{
    // Inspection restores an existing run without publishing it or consuming a boundary.
    private static void RequireHeldInspection(bool resuming, MatchManifestRecord? loaded,
        TrialBoundaryPause? boundary, Action<MatchTelemetryRecorder>? publishOfficial)
    {
        if (!resuming || loaded == null || boundary != null || publishOfficial != null)
            throw new InvalidDataException("Inspection requires an existing recorder.");
    }

    internal static void InspectHeld(ArenaMatchConfig config, string existing, CancellationToken ct)
    {
        var recorder = RestoreHeld(config, existing, ct);
        recorder.CheckRestoredPages(ct);
        recorder.RequireCurrentActionViewIndex();
    }

    private static MatchTelemetryRecorder RestoreHeld(ArenaMatchConfig config, string existing, CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(existing);
        ct.ThrowIfCancellationRequested();
        return new MatchTelemetryRecorder(config, "", existing, null, ct, inspectOnly: true);
    }

    // Under reply.lock, restore once, retaining the original paused manifest.
    // Only a fresh control check after restoring all pages can consume a claim.
    internal static async Task<MatchTelemetryRecorder> ContinueHeldAsync(ArenaMatchConfig config,
        HeldDecisionPermit permit, Func<CancellationToken, Task> verify,
        Func<CancellationToken, Task> recheck, CancellationToken ct)
    {
        var recorder = RestoreHeld(config, permit.RunDirectory, ct);
        permit.ConfirmParent();
        string before = recorder.RecoveryDigest();
        await verify(ct);
        ct.ThrowIfCancellationRequested();
        RecordingSpace.Require(permit.RunDirectory);
        recorder.CheckRestoredPages(ct);
        recorder.RequireCurrentActionViewIndex();
        if (recorder.RecoveryDigest() != before)
            throw new InvalidDataException("Held recording changed during the final control check.");
        // Packed page checks can involve a full physical scan. Read the
        // register again after those checks without requesting another page.
        await ClaimAfterRecheckAsync(recheck, permit.Claim, ct);
        recorder.PublishRecorder(true);
        return recorder;
    }

    internal static async Task ClaimAfterRecheckAsync(Func<CancellationToken, Task> recheck,
        Action<CancellationToken> claim, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        await recheck(ct);
        ct.ThrowIfCancellationRequested();
        claim(ct);
    }
}
