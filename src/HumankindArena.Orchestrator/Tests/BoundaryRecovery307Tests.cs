using System.Text.Json;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void BoundaryRecoveryTests(Action<string,Action> run)
    {
        run("R307 recovery requires the current load, controller, manual hook, and a live clock", () =>
        {
            var game = new GameOverviewDto { IsInGame=true,GameId="g",LoadId="l",Turn=2,SandboxFrame=21 };
            var barrier = new TurnBarrierStatusDto { BarrierEnabled=true,GameId="g",LoadId="l",Turn=2,SandboxFrame=22,
                Config=new(){Enabled=true,RequireManualBattles=true,EnableTacticalBattles=true,
                    AutoDelegateActiveBattlesOnEndTurn=false},ManualBattleWait=new(){HookBound=true,Enabled=true} };
            bool Current() => ArenaMatchRunner.HasBoundaryAuthority(game,barrier,true);
            Assert(Current(),"A later, bound control reading was rejected.");
            barrier.ManualBattleWait.HookBound=false;
            Assert(!Current(),"A missing manual hook was accepted.");
            barrier.ManualBattleWait.HookBound=true;
            barrier.ManualBattleWait.Enabled=false;
            Assert(!Current(),"Disabled manual battle control was accepted.");
            barrier.ManualBattleWait.Enabled=true;
            barrier.SandboxFrame=20;
            Assert(!Current(),"A stale control reading was accepted.");
            barrier.SandboxFrame=21;
            barrier.LoadId="copy";
            Assert(!Current(),"A control reading from a copy was accepted.");
            barrier.LoadId="l";
            barrier.SandboxFrame=null;
            Assert(!Current(),"Unknown control time was accepted.");
        });

        foreach (string fault in new[] { "page", "index and pages", "edited index", "telegram", "late change",
            "control", "cancellation", "low space", "deferred receipt", "feedback",
            "continuation path", "continuation history", "next control", "next turn", "late page loss",
            "late page growth", "late orphan", "late continuation path" })
        {
            run("R307 recovery leaves the boundary available after failed validation of " + fault, () =>
            {
                var temp = Directory.CreateTempSubdirectory("recovery-");
                try { CheckRecoveryAttempt(temp.FullName,fault); }
                finally { temp.Delete(true); }
            });
        }
    }

    private static void CheckRecoveryAttempt(string root,string fault)
    {
        var config=new ArenaMatchConfig{RunsOutputDirectory=root};
        var rec=new MatchTelemetryRecorder(config);
        string dir=rec.RunDirectory;
        string FileIn(string name) => Path.Combine(dir,name);
        var first=new GameOverviewDto{GameId="test",LoadId="active",Turn=1,IsInGame=true,SandboxFrame=11,EndGameStatus="NotEnded"};
        var next=new GameOverviewDto{GameId="test",LoadId="active",Turn=2,IsInGame=true,SandboxFrame=21,
            EndGameStatus="NotEnded",Session=new(){PreparationId="prep"}};
        rec.UpdateGameMetadata(first);
        rec.RecordPlayerOpening(first,new Dictionary<int,EmpireCompleteHumanView>(),new(){BarrierEnabled=true},config,"prep");
        rec.RecordActionView(1,0,"view_panel","test","pre_action",new EmpireCompleteHumanView
            {Meta=new(){GameId="test",LoadId="active",Turn=1,EmpireIndex=0,SandboxFrame=11}},"action");
        rec.RecordTurnMetrics(1,1,first,0,0,0,first,next);
        foreach(string name in new[]{"scenario_reference.json","llm_calls.jsonl","tool_calls.jsonl","action_audit.jsonl"})
            File.WriteAllText(FileIn(name),"");
        string journal=FileIn("trial_continuations.jsonl");
        const string previous="{\"Mode\":\"BetweenTurns\",\"Turn\":1}\n";
        if (fault=="continuation history") File.WriteAllText(journal,previous);
        rec.PauseAtBoundary(new("prep",1,"hash"),next,1,new Dictionary<int,List<string>>(),
            new Dictionary<int,IncomingDemandProjector>{{0,new()}});
        rec.FinalizeRun("Paused","synthetic");
        string manifest=FileIn("match_manifest.json");
        string signature=TrialBoundaryPause.Digest(manifest);
        var saved=JsonSerializer.Deserialize<MatchManifestRecord>(File.ReadAllBytes(manifest))!;
        var pause=TrialBoundaryPause.Read(dir,saved,"prep",1,next,[0]);
        string claim=TrialBoundaryPause.FileName(dir,2)+".claimed";
        string page=Directory.GetFiles(FileIn("action_views"),"*.json").Single();
        string index=FileIn("action_view_index.jsonl");
        byte[] raw=File.ReadAllBytes(page), rows=File.ReadAllBytes(index);
        string mail=FileIn("diplomacy_telegrams.jsonl");
        string feedback=FileIn("bridge_feedback.jsonl");
        string deferred=FileIn("deferred_settlement_receipts.jsonl");
        string turn=FileIn("turns/turn_0002");
        string control=FileIn("operator_control/turn_0002.json");
        string orphan=FileIn("action_views/extra.json");
        switch (fault)
        {
            case "continuation history": File.Delete(journal); break;
            case "continuation path": Directory.CreateDirectory(journal); break;
            case "next turn": File.WriteAllText(turn,"blocked"); break;
            case "next control": Directory.CreateDirectory(control); break;
            case "page": File.Delete(page); break;
            case "index and pages": File.Delete(page); File.Delete(index); break;
            case "edited index": File.AppendAllText(index,"\n"); break;
            case "telegram": File.WriteAllText(mail,"unfinished"); break;
            case "feedback": File.WriteAllText(feedback,"{}\n"); break;
            case "deferred receipt": File.WriteAllText(deferred,"{}\n"); break;
        }

        using var cancellation = new CancellationTokenSource();
        Task Verify(CancellationToken token)
        {
            if (fault=="control") throw new InvalidDataException("Synthetic loss of authority.");
            if (fault=="late continuation path") Directory.CreateDirectory(journal);
            if (fault=="late page loss") File.Delete(page);
            if (fault=="late page growth") File.AppendAllText(page," ");
            if (fault=="late orphan") File.WriteAllText(orphan,"{}");
            if (fault=="late change") File.AppendAllText(index,"\n");
            if (fault=="cancellation") cancellation.Cancel();
            return Task.CompletedTask;
        }
        bool low = fault=="low space";
        MatchTelemetryRecorder Resume(Func<CancellationToken,Task> check,CancellationToken ct) =>
            MatchTelemetryRecorder.ContinueBoundaryAsync(config,dir,pause,check,ct,
                _=>new RecordingSpace.Capacity(low ? 1 : 60 * RecordingSpace.GiB,120 * RecordingSpace.GiB))
                .GetAwaiter().GetResult();
        bool failed=false;
        try { Resume(Verify,cancellation.Token); }
        catch (InvalidDataException) when(fault is not ("cancellation" or "low space")) { failed=true; }
        catch (InvalidOperationException ex) when (low && ex.Message.StartsWith("Low recording space.",StringComparison.Ordinal)) { failed=true; }
        catch (OperationCanceledException) when(fault=="cancellation") { failed=true; }
        Assert(failed && !File.Exists(claim) && TrialBoundaryPause.Digest(manifest)==signature,
            "A failed recovery consumed the boundary or rewrote the original manifest.");

        File.WriteAllBytes(page,raw);
        File.WriteAllBytes(index,rows);
        foreach (string path in new[]{mail,feedback,deferred,turn,orphan}) if (File.Exists(path)) File.Delete(path);
        foreach (string path in new[]{journal,control}) if (Directory.Exists(path)) Directory.Delete(path);
        if (fault=="continuation history") File.WriteAllText(journal,previous);
        low=false;
        var resumed=Resume(_=>Task.CompletedTask,CancellationToken.None);
        Assert(File.Exists(claim) && resumed.RunId==rec.RunId && resumed.ManifestFlushCount==1,
            "The repaired recording could not be continued exactly once.");
        bool repeated=false;
        try { Resume(_=>Task.CompletedTask,CancellationToken.None); }
        catch (InvalidDataException) { repeated=true; }
        Assert(repeated,"The same recovery was published again.");
    }
}
