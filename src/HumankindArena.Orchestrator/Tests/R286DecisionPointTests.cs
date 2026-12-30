using System.Text.Json;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;
using Point=HumankindArena.Orchestrator.MatchTelemetryRecorder.DecisionPoint;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunDecisionPoint286Tests(Action<string,Action> run)
    {
        const int turn=17,seat=1;
        const long observation=4_294_967_300L;
        const string input="""{"model":"synthetic","messages":[{"role":"user","content":"test"}]}""";
        var at=new DateTimeOffset(2022,3,4,5,6,7,TimeSpan.Zero).AddTicks(13);
        static GameOverviewDto Overview()=>new(){PluginVersion="0.6.20",GameId="fixture-game",LoadId="fixture-load",
            Turn=turn,NumberOfMajorEmpires=4,WorldWidth=10,WorldHeight=8,WorldWrap=true,IsInGame=true};
        EmpireCompleteHumanView Page()=>new(){
            Meta=new(){GameId="fixture-game",LoadId="fixture-load",BridgeVersion="0.6.20",Turn=turn,EmpireIndex=seat,
                IsAlive=true,EmpireGuid=14,NumberOfMajorEmpires=4,WorldWidth=10,WorldHeight=8,WorldWrap=true,
                KnownFameStandings=[new(){EmpireIndex=seat,IsSelf=true}],SandboxFrame=76,
                SeatObservationSequence=observation,ObservationSequence=17,CapturedAtUtc=at},
            Map=new(){HexTilesIncluded=true,TotalWorldTiles=80}};
        static LlmStreamCallResult Reply(ArenaMatchConfig cfg)=>new(){
            RequestedModel=cfg.DefaultModelProfile.Model,ServedModel=cfg.DefaultModelProfile.Model,
            MaxOutputTokens=cfg.DefaultModelProfile.MaxOutputTokens,ReasoningEffort=cfg.DefaultModelProfile.ReasoningEffort,
            Succeeded=true,StreamRequested=false,HttpStatusCode=200,Attempts=1,WireMatches=true,
            FinishReason="tool_calls",RequestPayloadJson=input,
            ToolCalls=[new(){Id="take-1",Name="view_panel",ArgumentsJson="""{"tab":"military"}"""}]};
        static void InRecorder(Action<ArenaMatchConfig,MatchTelemetryRecorder,ToolSessionContext> body)
        {
            var root=Directory.CreateTempSubdirectory("decision286-");
            try
            {
                var cfg=new ArenaMatchConfig{RunsOutputDirectory=root.FullName,RunName="decision-clock",EmpireCount=4,
                    DefaultModelProfile=new(){ProviderName="fixture",Model="synthetic"}};
                var recorder=new MatchTelemetryRecorder(cfg);
                recorder.UpdateGameMetadata(Overview());
                var ctx=new ToolSessionContext(turn,seat,cfg,null!,null!,recorder){CurrentRoundIndex=1};
                body(cfg,recorder,ctx);
            }
            finally
            {
                if(root.Parent?.FullName!=Path.TrimEndingDirectorySeparator(Path.GetFullPath(Path.GetTempPath())) ||
                    !root.Name.StartsWith("decision286-",StringComparison.Ordinal) || root.LinkTarget!=null)
                    throw new InvalidDataException("Unexpected recording fixture directory.");
                root.Delete(true);
            }
        }
        static LlmCallAuditRecord Append(MatchTelemetryRecorder recorder,LlmStreamCallResult reply,int n,
            bool parsed=true,int phase=1)=>recorder.RecordLlmCall(turn,phase,n,seat,"E1","sample",1,"sys","test",
                reply,new ParsedTurnDecision{ParseSucceeded=parsed},round:1,subPhaseIndex:phase,
                phaseKind:phase==1?"Interactive":"WakeUp");

        run("R286 decision clock persists the selection before a refresh and stays off the wire",()=>InRecorder((cfg,rec,ctx)=>{
            var v=Page();
            var call=Reply(cfg);
            var wire=JsonSerializer.Serialize(call);
            call.DecisionCandidate=Point.Capture(ctx,v,v,1,false);
            Assert(call.DecisionCandidate!=null && JsonSerializer.Serialize(call)==wire,"Internal candidate exposed.");
            v.Meta.SandboxFrame++;
            v.Meta.SeatObservationSequence++;
            v.Meta.CapturedAtUtc=at.AddMilliseconds(100);
            var row=Append(rec,call,1);
            var stamp=new DecisionViewStamp(1,turn,seat,76,observation,at);
            Assert(row.DecisionView==stamp && row.RequestSha256==MarchReading.Digest(input) &&
                call.DecisionCandidate==null,"Wrong page, digest, or leaked candidate.");
            string dir=rec.EnsureTurnEmpireDirectory(turn,seat);
            var ledger=Path.Combine(rec.RunDirectory,"llm_calls.jsonl");
            Assert(File.ReadAllText(Path.Combine(dir,"call_01_request.json"))==input,"Changed provider request.");
            foreach(string json in new[]{File.ReadAllLines(ledger).Single(),File.ReadAllText(Path.Combine(dir,"call_01_meta.json"))})
            {
                using var doc=JsonDocument.Parse(json);
                var root=doc.RootElement;
                var raw=root.GetProperty("DecisionView");
                Assert(raw.EnumerateObject().Select(p=>p.Name).Order().SequenceEqual(
                    new[]{"CapturedAtUtc","Frame","Schema","Seat","SeatObservation","Turn"}.Order()) &&
                    raw.GetProperty("SeatObservation").GetInt64()==observation &&
                    raw.GetProperty("CapturedAtUtc").GetDateTimeOffset().EqualsExact(at) &&
                    LlmCallAuditRecord.ReadChecked(root).DecisionView==stamp,"Ledger shape or clock changed.");
            }
            Assert(Append(rec,call,2).DecisionView==null && !File.ReadAllLines(ledger)[1].Contains("\"DecisionView\""),
                "Another response inherited a clock.");
            var old=JsonSerializer.Deserialize<LlmCallAuditRecord>("{}")!;
            Assert(old.DecisionView==null && !JsonSerializer.Serialize(old).Contains("\"DecisionView\""),"Changed legacy row.");
        }));

        run("R286 decision page requires seat-local UTC, complete scope and fresh input",()=>InRecorder((cfg,rec,ctx)=>{
            var opening=Page();
            var v=Page();
            v.Meta.SeatObservationSequence++;v.Meta.CapturedAtUtc=at.AddTicks(1);
            Assert(Point.Capture(ctx,opening,v,1,false)!=null,"Later same-frame seat reading rejected.");
            foreach(var change in new Action<EmpireCompleteHumanView>[]{
                x=>x.Meta.BridgeVersion="0.6.19",x=>x.Meta.GameId=" ",x=>x.Meta.GameId="foreign",
                x=>x.Meta.LoadId="",x=>x.Meta.LoadId="reloaded",x=>x.Meta.EmpireIndex++,x=>x.Meta.Turn++,
                x=>x.Meta.SandboxFrame--,x=>x.Meta.SandboxFrame=-1,x=>x.Meta.EmpireGuid=0,x=>x.Meta.EmpireGuid++,
                x=>x.Meta.IsAlive=false,x=>x.Meta.WorldSeed=0,x=>x.Meta.WorldWrap=false,x=>x.Meta.NumberOfMajorEmpires++,
                x=>x.Meta.SeatObservationSequence=null,x=>x.Meta.SeatObservationSequence=0,
                x=>x.Meta.SeatObservationSequence--,x=>x.Meta.SeatObservationSequence++,x=>x.Meta.SandboxFrame++,x=>x.Meta.CapturedAtUtc=default,
                x=>x.Meta.CapturedAtUtc=at.ToOffset(TimeSpan.FromHours(1)),x=>x.Meta.CapturedAtUtc=DateTimeOffset.MaxValue,
                x=>x.Meta.MandatoryTurnBlockers=null!,x=>x.Diplomacy.SurrenderPropositions=null!,
                x=>x.UnavailableSections.Add("Domain4.Settlements"),x=>x.UnavailableSections=null!,
                x=>x.Map.HexTilesIncluded=false,x=>x.Map.ExploredTileCount++,x=>x.Map.TotalWorldTiles--,
                x=>x.DiagnosticsWarnings.Add("Missing explored tile metadata. Map is incomplete.")})
            {
                var broken=Page();change(broken);
                Assert(Point.Capture(ctx,opening,broken,1,false)==null,"Untrusted decision page accepted.");
            }
            var stale=new ToolSessionContext(turn,seat,cfg,null!,null!,rec){CurrentRoundIndex=1,NeedsFreshViewBeforeNextMutation=true};
            Assert(Point.Capture(stale,v,v,1,false)==null,"Refresh pending.");
            stale.MarkRefreshFailed();stale.NeedsFreshViewBeforeNextMutation=false;
            Assert(Point.Capture(stale,v,v,1,false)==null,"Refresh failed.");
            var blank=new MatchTelemetryRecorder(cfg,"unbound");
            var empty=new ToolSessionContext(turn,seat,cfg,null!,null!,blank){CurrentRoundIndex=1};
            Assert(Point.Capture(empty,v,v,1,false)==null,"Unbound manifest.");
            blank.UpdateGameMetadata(Overview());
            var foreign=Point.Capture(empty,v,v,1,false)??throw new InvalidDataException("No second recorder.");
            var reply=Reply(cfg);reply.DecisionCandidate=foreign;
            Assert(Append(rec,reply,1).DecisionView==null,"Clock crossed recorders.");
        }));

        run("R286 only a complete matching response can publish a clock",()=>InRecorder((cfg,rec,ctx)=>{
            var v=Page();
            Point Capture()=>Point.Capture(ctx,v,v,1,false)??throw new InvalidDataException("Missing synthetic clock.");
            int n=0;
            foreach(var change in new Action<LlmStreamCallResult>[]{
                r=>r.Succeeded=false,r=>r.WireMatches=false,r=>r.WireMatches=null,r=>r.ServedModel="wrong",
                r=>r.RequestPayloadJson=" ",r=>r.HttpStatusCode=500,r=>r.OutputCapExceeded=true,
                r=>r.FinishReason="length",r=>r.ToolCalls.Add(r.ToolCalls.Single()),r=>r.ToolCalls[0].Id=""})
            {
                var failed=Reply(cfg);failed.DecisionCandidate=Capture();change(failed);
                Assert(Append(rec,failed,++n).DecisionView==null,"Incomplete or contradictory call stamped.");
            }
            var bad=Reply(cfg);bad.DecisionCandidate=Capture();
            Assert(Append(rec,bad,++n,false).DecisionView==null,"Rejected parse stamped.");
            Assert(!File.ReadAllLines(Path.Combine(rec.RunDirectory,"llm_calls.jsonl")).Any(s=>s.Contains("\"DecisionView\"")),
                "Null field persisted on failed call.");
            var call=Reply(cfg);
            var row=Append(rec,call,++n);
            Assert(Capture().Finish(rec,row,call)!=null,"Clean audit rejected.");
            foreach(var change in new Action<LlmCallAuditRecord>[]{
                r=>r.Round++,r=>r.SubPhase++,r=>r.SubPhaseIndex++,r=>r.PhaseKind="WakeUp",r=>r.Turn++,r=>r.EmpireIndex++,
                r=>r.RequestSha256=null,r=>r.RequestSha256=new string('G',64),r=>r.RequestSha256=new string('A',63),
                r=>r.TimestampUtc=at.AddTicks(-1),r=>r.TimestampUtc=at.ToOffset(TimeSpan.FromHours(-1))})
            {
                var copy=JsonSerializer.Deserialize<LlmCallAuditRecord>(JsonSerializer.Serialize(row))!;
                change(copy);
                Assert(Capture().Finish(rec,copy,call)==null,"Mismatched receipt stamped.");
            }
            var prior=Overview();prior.Turn=turn-1;rec.UpdateGameMetadata(prior);
            var wake=Reply(cfg);wake.DecisionCandidate=Point.Capture(ctx,v,v,2,true);
            Assert(Append(rec,wake,81,phase:2).DecisionView?.SeatObservation==observation,"Wake or prior metrics rejected.");
            var pending=Capture();var changed=Overview();changed.LoadId="different";rec.UpdateGameMetadata(changed);
            Assert(Point.Capture(ctx,v,v,1,false)==null && pending.Finish(rec,row,call)==null,"Reload retained a clock.");
        }));
    }
}
