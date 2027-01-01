using System.Text.Json;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;
public static partial class ArchitectureUnitTests
{
    private static void TrialBoundaryPauseTests(Action<string,Action> run)
    {
        RecordingSpaceTests(run);
        BoundaryRecoveryTests(run);
        run("Crossover request hashes bind the exact first player input to both metadata artifacts",()=>
        {
            var temp=Directory.CreateTempSubdirectory("request20-");
            try
            {
                var rec=new MatchTelemetryRecorder(new(){RunsOutputDirectory=temp.FullName,EmpireCount=2});
                string raw="""{"model":"fixture","messages":[{"role":"user","content":"宫殿-private-question"}]}""";
                LlmCallAuditRecord Write(int seat,string payload)=>rec.RecordLlmCall(3,1,1,seat,
                    "Empire"+seat,"Culture",1,"system","synthetic",
                    new LlmStreamCallResult{RequestPayloadJson=payload,Succeeded=true},
                    new ParsedTurnDecision{ParseSucceeded=true},round:1,subPhaseIndex:1,
                    phaseKind:ActionAuditPhaseKind.Interactive);
                var first=Write(0,raw);
                string frame=Path.Combine(rec.RunDirectory,"turns","turn_0003","empire_0");
                string digest=Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(
                    File.ReadAllBytes(Path.Combine(frame,"call_01_request.json"))));
                string meta=File.ReadAllText(Path.Combine(frame,"call_01_meta.json"));
                string line=File.ReadLines(Path.Combine(rec.RunDirectory,"llm_calls.jsonl")).Single();
                Assert(first.RequestSha256==digest && new[]{meta,line}.All(s=>
                    !s.Contains("private-question") && JsonSerializer.Deserialize<LlmCallAuditRecord>(s)?.RequestSha256==digest),
                    "Unbound request or private output.");
                Assert(Write(1,raw+" ").RequestSha256!=digest,"Digest was computed on normalized text.");
                Assert(Write(0,"").RequestSha256==null,"Missing request gained an invented hash.");
            }
            finally{temp.Delete(true);}
        });
        run("Lifecycle10 a second turn becomes resumable only after its player opening is durably recorded",()=>
        {
            var temp=Directory.CreateTempSubdirectory("clock-");
            try
            {
                var config=new ArenaMatchConfig{RunsOutputDirectory=temp.FullName,EmpireCount=2};
                var rec=new MatchTelemetryRecorder(config);
                string folder=rec.RunDirectory;
                GameOverviewDto Frame(int turn,int frame)=>new(){GameId="test",LoadId="active",Turn=turn,
                    IsInGame=true,SandboxFrame=frame,EndGameStatus="NotEnded",Session=new(){PreparationId="prep"},
                    NumberOfMajorEmpires=2,MajorEmpires=[new(){EmpireIndex=0,IsAlive=true},new(){EmpireIndex=1}]};
                MatchManifestRecord Saved()=>JsonSerializer.Deserialize<MatchManifestRecord>(
                    File.ReadAllBytes(Path.Combine(folder,"match_manifest.json")))!;
                void Open(GameOverviewDto g)
                {
                    var v=FieldView(0);v.Meta.GameId=g.GameId;v.Meta.LoadId=g.LoadId;v.Meta.IsAlive=true;
                    v.Meta.Turn=g.ReadTurn();v.Meta.SandboxFrame=g.ReadFrame();
                    rec.RecordPlayerOpening(g,new Dictionary<int,EmpireCompleteHumanView>{{0,v}},
                        new(){BarrierEnabled=true,SandboxFrame=g.ReadFrame()+1},config,"prep");
                    rec.RecordEmpireHumanView(g.ReadTurn(),0,v);
                }
                var first=Frame(1,10);
                rec.UpdateGameMetadata(first);Open(first);
                rec.RecordTurnMetrics(1,1,first,0,0,0,Frame(1,15),Frame(2,20));
                Assert(Saved() is {FirstRecordedTurn:1,LastRecordedTurn:1,TotalTurnsCompleted:1},
                    "A next-turn observation consumed the untouched second turn.");
                var opening=Frame(2,21);
                Open(opening);
                rec.FinalizeRun("PausedProviderOutage","synthetic");
                var saved=Saved();
                Assert(saved is {FirstRecordedTurn:1,LastRecordedTurn:2,TotalTurnsCompleted:1,Status:"PausedProviderOutage"} &&
                    File.ReadLines(Path.Combine(folder,"turn_metrics.jsonl")).Count()==1,
                    $"Second opening could not pass the unmodified resume clock. Recorded={saved.LastRecordedTurn} completed={saved.TotalTurnsCompleted}");
                var later=Frame(2,27);
                MatchTelemetryRecorder.ValidateResume(folder,later);
                var original=TrialOpeningReceipt.Original(folder,saved,later,"prep",[0]);
                Assert(original.SandboxFrame==21 && later.SandboxFrame==27,"Resumed using a replacement opening.");
                bool rejected=false;
                try{Open(opening);}catch(InvalidDataException){rejected=true;}
                Assert(rejected,"Replay overwrote the same player opening.");
            }
            finally{temp.Delete(true);}
        });
        run("Lifecycle10 a clean between-turn pause still uses the preceding committed turn",()=>
        {
            var temp=Directory.CreateTempSubdirectory("clock-pause-");
            try
            {
                var config=new ArenaMatchConfig{RunsOutputDirectory=temp.FullName};
                var rec=new MatchTelemetryRecorder(config);
                string folder=rec.RunDirectory;
                var first=new GameOverviewDto{GameId="test",LoadId="active",Turn=1,IsInGame=true,SandboxFrame=10,EndGameStatus="NotEnded"};
                var next=new GameOverviewDto{GameId="test",LoadId="active",Turn=2,IsInGame=true,SandboxFrame=22,
                    EndGameStatus="NotEnded",Session=new(){PreparationId="prep"}};
                rec.UpdateGameMetadata(first);
                rec.RecordPlayerOpening(first,new Dictionary<int,EmpireCompleteHumanView>(),new(){BarrierEnabled=true},config,"prep");
                rec.RecordTurnMetrics(1,1,first,0,0,0,first,next);
                foreach(string name in new[]{"scenario_reference.json","llm_calls.jsonl","tool_calls.jsonl","action_audit.jsonl"})
                    File.WriteAllText(Path.Combine(folder,name),"{}");
                rec.PauseAtBoundary(new("prep",1,"hash"),next,1,new Dictionary<int,List<string>>(),
                    new Dictionary<int,IncomingDemandProjector>{{0,new()}});
                rec.FinalizeRun("Paused","synthetic");
                var saved=JsonSerializer.Deserialize<MatchManifestRecord>(File.ReadAllBytes(Path.Combine(folder,"match_manifest.json")))!;
                var pause=TrialBoundaryPause.Read(folder,saved,"prep",1,next,[0]);
                Assert(saved.LastRecordedTurn==1 && pause.NextTurn==2 && pause.NextFrame==22,"Unused boundary consumed.");
            }
            finally{temp.Delete(true);}
        });
        run("Between-turn recovery binds the untouched turn to the same completed journal exactly once",()=>
        {
            var tmp=Directory.CreateTempSubdirectory("turn-proof-");
            string path=tmp.FullName;
            try
            {
                var game=new GameOverviewDto{GameId="g",LoadId="l",Turn=2,SandboxFrame=201};
                var m=new MatchManifestRecord{RunId="run",Status="Paused",TotalTurnsCompleted=1,LastRecordedTurn=1};
                var row=new TurnMetricLine{Turn=1,Played=true,Following=new(2,199,"NotEnded",[])};
                Directory.CreateDirectory(Path.Combine(path,"operator_control"));
                foreach(string name in new[]{"scenario_reference.json","llm_calls.jsonl","tool_calls.jsonl",
                    "action_audit.jsonl","operator_control/turn_0001.json"})
                    File.WriteAllText(Path.Combine(path,name),"{}");
                File.WriteAllText(Path.Combine(path,"turn_metrics.jsonl"),JsonSerializer.Serialize(row));
                var pause=new TrialBoundaryPause("run","setup","g","l",2,199,[new(0,["private"],[]),new(1,[],[])],
                    TrialBoundaryPause.Receipts(path,2));
                string file=TrialBoundaryPause.FileName(path,2);
                Directory.CreateDirectory(Path.GetDirectoryName(file)!);
                File.WriteAllBytes(file,JsonSerializer.SerializeToUtf8Bytes(pause));
                m.BoundaryPauseSha256=TrialBoundaryPause.Digest(file);
                bool Check()
                {
                    try {return TrialBoundaryPause.Read(path,m,"setup",1,game,[0,1]).Memories[0].Rejections.Single()=="private";}
                    catch(InvalidDataException){return false;}
                }
                Assert(Check(),"Held boundary unavailable.");
                m.Status="Interrupted";Assert(!Check(),"Incomplete turn resumed at full quota.");m.Status="Paused";
                game.LoadId="copy";Assert(!Check(),"Copied save resumed.");game.LoadId="l";
                game.SandboxFrame=198;Assert(!Check(),"Stale clock accepted.");game.SandboxFrame=202;
                string journal=Path.Combine(path,"action_audit.jsonl");
                File.AppendAllText(journal," ");Assert(!Check(),"Journal modified.");File.WriteAllText(journal,"{}");
                string active=Path.Combine(path,"operator_control/turn_0002.json");
                File.WriteAllText(active,"{}");Assert(!Check(),"A new strategic turn had already started.");File.Delete(active);
                Assert(Check(),"Existing evidence lost.");
                bool cancelled=false;
                try { pause.Claim(path,new CancellationToken(true)); }
                catch (OperationCanceledException) { cancelled=true; }
                Assert(cancelled && !File.Exists(file+".claimed") && Check(),
                    "A cancelled request consumed the unused boundary.");
                pause.Claim(path);
                Assert(!Check(),"Previously consumed pause.");
                bool blocked=false;
                try{pause.Claim(path);}catch(IOException){blocked=true;}
                Assert(blocked,"Duplicate claim overwrote prior evidence.");
            }
            finally{tmp.Delete(true);}
        });
        run("Recovery preserves the opening frame, player archive and call counts despite a later live frame",()=>
        {
            var temp=Directory.CreateTempSubdirectory("metrics19-");
            try
            {
                var config=new ArenaMatchConfig{RunsOutputDirectory=temp.FullName};
                var rec=new MatchTelemetryRecorder(config);
                var view=FieldView(0);
                var first=new GameOverviewDto{GameId="game",LoadId="instance",IsInGame=true,SandboxFrame=51,Turn=9,
                    EndGameStatus="NotEnded",NumberOfMajorEmpires=2,MajorEmpires=[new(){EmpireIndex=0,IsAlive=true,FameExact=13},new(){EmpireIndex=1}]};
                view.Meta.GameId=first.GameId;view.Meta.LoadId=first.LoadId;view.Meta.Turn=9;view.Meta.SandboxFrame=51;
                rec.UpdateGameMetadata(first);
                rec.RecordPlayerOpening(first,new Dictionary<int,EmpireCompleteHumanView>{{0,view}},
                    new TurnBarrierStatusDto{SandboxFrame=52,BarrierEnabled=true,Config=new(),Empires=[]},config,"prep");
                rec.RecordEmpireHumanView(9,0,view);
                var saved=JsonSerializer.Deserialize<MatchManifestRecord>(File.ReadAllBytes(Path.Combine(rec.RunDirectory,"match_manifest.json")))!;
                var later=JsonSerializer.Deserialize<GameOverviewDto>(JsonSerializer.Serialize(first))!;
                later.SandboxFrame=104;later.MajorEmpires[0].FameExact=21;
                GameOverviewDto Restore()=>TrialOpeningReceipt.Original(rec.RunDirectory,saved,later,"prep",[0]);
                var opened=Restore();
                Assert(opened.SandboxFrame==51 && opened.MajorEmpires[0].FameExact==13 &&
                    later.SandboxFrame==104 && later.MajorEmpires[0].FameExact==21,"Resume replaced opening or live player readings.");
                rec.RestoreOpeningCounts(9,[new(){Turn=9,PromptChars=916,ContinuationTokens=44},new(){Turn=9,ContinuationTokens=33}]);
                rec.RecordTurnMetrics(9,0,opened,0,0,0,later);
                var measured=JsonSerializer.Deserialize<TurnMetricLine>(File.ReadLines(Path.Combine(rec.RunDirectory,"turn_metrics.jsonl")).Single())!;
                Assert(measured.OpeningFrame==51 && measured.BeforeRelease?.Frame==104 && measured.LlmCallCount==2 &&
                    measured.PromptChars==916 && measured.ContinuationTokens==77,"Earlier attempts were dropped or charged again.");
                later.LoadId="reloaded";
                bool rejected=false;
                try{Restore();}catch(InvalidDataException){rejected=true;}
                Assert(rejected,"Cross-load observation was accepted.");
            }
            finally{temp.Delete(true);}
        });
        run("Reloaded diplomatic notes remain bound to their sender and load",()=>
        {
            var history=new IncomingDemandProjector();
            var note=new IncomingDemandProjector.OutgoingProposalRecord(1,0,"ProposeAllianceTreaty",8,0,0,"Peace","");
            history.RestoreOwn(1,"g","l",9,[note]);
            Assert(history.CaptureOwn(1,"g","l").Single()==note && !history.CaptureOwn(0,"g","l").Any() &&
                !history.CaptureOwn(1,"g","other").Any(),"Private sent proposal moved to a different player.");
            foreach (var (seat,turn) in new[]{(0,9),(1,8)})
            {
                bool denied=false;
                try{new IncomingDemandProjector().RestoreOwn(seat,"g","l",turn,[note]);}catch(InvalidDataException){denied=true;}
                Assert(denied,"Restored another player's or future intent.");
            }
        });
    }
}
