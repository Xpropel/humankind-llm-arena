using System.Text.Json;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunCombatWaitEvidenceTests(Action<string,Action> run)
    {
        static GameOverviewDto View(int turn,int frame)=>new()
        {
            IsInGame=true,GameId="game",LoadId="load",Turn=turn,SandboxFrame=frame,
            NumberOfMajorEmpires=2,EndGameStatus="NotEnded",
            MajorEmpires=[new(){EmpireIndex=0,IsAlive=true},new(){EmpireIndex=1,IsAlive=true}]
        };
        static TurnBarrierStatusDto Guard()=>new()
        {
            GameId="game",LoadId="load",Turn=10,SandboxFrame=104,
            Config=new(){RequireManualBattles=true,LlmControlledEmpireIndices=[0,1]},
            Empires=[new(){EmpireIndex=0,EmpireName="PRIVATE_SEAT"}],
            ManualBattleWait=new(){HookBound=true,Enabled=true,Checks=9,WaitPasses=5,Windows=2,
                Released=2,WaitingAtLastCheck=false,ReadFailures=1,ObservedForcedReleases=1,LastCheckedTurn=9}
        };
        run("Wait evidence copies the existing register without seats, scope strings or implicit zeroes",()=>
        {
            var game=View(10,100);
            var state=Guard();
            var saved=CombatWaitEvidence.Capture(game,state)!;
            state.ManualBattleWait.Checks=90;
            Assert(saved is {Checks:9,WaitPasses:5,Released:2,Windows:2,ReadFailures:1,
                ObservedForcedReleases:1,Turn:10,BarrierFrame:104,LastCheckedTurn:9},"Lost or relabelled wait counts.");
            string json=JsonSerializer.Serialize(saved);
            Assert(!new[]{"PRIVATE_SEAT","Empire","GameId","LoadId","battleGuid"}.Any(json.Contains),"Cross-seat payload.");
            state.ManualBattleWait=new(){HookBound=false,Enabled=false};
            Assert(CombatWaitEvidence.Capture(game,state) is {Checks:0,HookBound:false,Enabled:false,
                WaitingAtLastCheck:null,LastCheckedTurn:null},"Missing checks or disabled hook were invented.");
            state.LoadId="new";Assert(CombatWaitEvidence.Capture(game,state)==null,"New load.");
            state.LoadId="load";state.GameId="new";Assert(CombatWaitEvidence.Capture(game,state)==null,"New game.");
            state.GameId="game";state.Turn++;Assert(CombatWaitEvidence.Capture(game,state)==null,"New turn.");
            state.Turn--;state.SandboxFrame=80;Assert(CombatWaitEvidence.Capture(game,state)==null,"Stale register.");
            state.SandboxFrame=104;state.ManualBattleWait.LastCheckedTurn=11;
            Assert(CombatWaitEvidence.Capture(game,state)==null,"Future check.");
            state.ManualBattleWait=null!;
            Assert(CombatWaitEvidence.Capture(game,state)==null,"Missing evidence was replaced.");
        });

        run("Wait evidence is attached once at the matching readiness boundary, never copied into a later turn",()=>
        {
            var temp=Directory.CreateTempSubdirectory("combat-wait-");
            try
            {
                var rec=new MatchTelemetryRecorder(new ArenaMatchConfig{RunsOutputDirectory=temp.FullName});
                var first=View(10,90);var before=View(10,100);var next=View(11,140);
                rec.UpdateGameMetadata(first);
                rec.ObserveReadyWait(before,Guard());
                rec.RecordTurnMetrics(10,0,first,0,0,0,before,next);
                rec.RecordTurnMetrics(11,0,next,0,0,0,View(11,156),View(12,173));
                var lines=File.ReadAllLines(Path.Combine(rec.RunDirectory,"turn_metrics.jsonl"));
                var a=JsonSerializer.Deserialize<TurnMetricLine>(lines[0])!;
                Assert(a.BeforeReadyWait is {Turn:10,BarrierFrame:104,ObservedForcedReleases:1} &&
                    a.BeforeRelease?.Frame==100 && a.Following?.Frame==140,"Wrong clock or lost register.");
                Assert(!lines[1].Contains("BeforeReadyWait") &&
                    JsonSerializer.Deserialize<TurnMetricLine>(lines[1])!.BeforeReadyWait==null,"Reused sample.");
                Assert(JsonSerializer.Deserialize<TurnMetricLine>("{}")!.BeforeReadyWait==null,"Old archive broke.");
            }
            finally {temp.Delete(true);}
        });

        run("Wait evidence at a held experiment result reuses an existing sample and leaves the native podium alone",()=>
        {
            byte[] report=JsonSerializer.SerializeToUtf8Bytes(new{Mode="PlayerResult",Turn=10,SandboxFrame=100});
            var state=Guard();var frame=View(10,100);
            var output=CombatWaitEvidence.AppendHeldResult(report,frame,state);
            using var doc=JsonDocument.Parse(output);
            var root=doc.RootElement;
            Assert(root.GetProperty("Mode").GetString()=="PlayerResult" &&
                root.GetProperty("HeldResultWait").GetProperty("BarrierFrame").GetInt32()==104 &&
                !root.GetRawText().Contains("PRIVATE_SEAT"),"Held sample drifted or included a private record.");
            Assert(ReferenceEquals(report,CombatWaitEvidence.AppendHeldResult(report,frame,null)),
                "Missing final register was invented.");
            state.LoadId="other";
            Assert(ReferenceEquals(report,CombatWaitEvidence.AppendHeldResult(report,frame,state)),
                "Unrelated held result.");
            Assert(!V065Code("src/HumankindArena.Orchestrator/MatchTelemetryRecorder.Result.cs")
                .Contains("CombatWaitEvidence"),"The native scoreboard was treated as a control sample.");
        });
    }
}
