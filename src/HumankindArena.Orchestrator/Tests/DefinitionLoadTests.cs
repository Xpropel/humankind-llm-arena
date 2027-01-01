using System.Net;
using System.Text.Json;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void BindDefinitionTest(BridgeApiClient client, TurnMetaAndVictoryState meta)
    {
        client.BindLiveMatch(new GameOverviewDto { IsInGame = true, PluginVersion = ArenaRelease.Current,
            GameId = meta.GameId, LoadId = meta.LoadId });
        client.BindPlayerTurn(meta.Turn);
    }

    private sealed class DefinitionReplyHandler : HttpMessageHandler
    {
        internal int Calls;
        internal bool Pinned;
        internal required TurnMetaAndVictoryState Meta;
        internal required Func<Task<DefinitionInspectionDto>> Response;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            Calls++;
            Pinned = request.Headers.GetValues("X-Arena-Session").Single() == Meta.LoadId &&
                request.Headers.GetValues("X-Arena-Game").Single() == Meta.GameId &&
                request.Headers.GetValues("X-Arena-Turn").Single() == Meta.Turn.ToString();
            return new HttpResponseMessage(HttpStatusCode.OK) {
                Content = new StringContent(JsonSerializer.Serialize(await Response())) };
        }
    }

    private static void RunDefinitionLoadTests(Action<string, Action> Run)
    {
        RunDeficitDefinition312Tests(Run);
        RunInspectionPump277Tests(Run);
        RunInspectionDispatch278Tests(Run);
        Run("Definitions. A reload at the same turn and frame is a distinct viewer context even for cache hits", () =>
        {
            foreach (int actor in Enumerable.Range(0,4))
            {
                var v = CivicComparisonView();
                v.Meta.EmpireIndex = actor;
                v.Meta.SandboxFrame = 80;
                var m = v.Meta;
                var first = new MatchSnapshotLifetime(m.GameId);
                var second = new MatchSnapshotLifetime(m.GameId);
                m.LoadId = first.LoadId;
                var row = CivicCard(v, "Civics_Justice01_Choice01");
                var query = new DefinitionInspectionRequestDto { DefinitionType = row.DefinitionType,
                    DefinitionName = row.DefinitionName, ChoiceName = row.ChoiceName };
                bool Same() => DefinitionInspectionSession.MatchesRequest(query, row, v);
                foreach (bool cached in new[]{ true, false })
                {
                    row.CacheHit = cached;
                    row.LoadId = m.LoadId = first.LoadId;
                    row.SandboxFrame = m.SandboxFrame;
                    Assert(Same(), "Current result was lost.");
                    row.SandboxFrame++;
                    Assert(Same(), "A newer frame within this turn should remain readable.");
                    m.LoadId = second.LoadId;
                    Assert(!Same(), "A reload shared a public definition result.");
                    row.LoadId = second.LoadId;
                    Assert(Same(), "The reloaded viewer cannot read its own returned card.");
                    row.ViewerEmpireIndex = (actor + 1) % 4;
                    Assert(!Same(), "A foreign viewer's result was accepted.");
                    row.ViewerEmpireIndex = actor;
                    row.SandboxFrame = m.SandboxFrame - 1;
                    Assert(!Same(), "Older frame was accepted.");
                }
                row.SandboxFrame = m.SandboxFrame;
                row.LoadId = null;
                Assert(!Same(), "Unbound archive data entered a live card.");
                m.LoadId = "";
                Assert(!Same(), "Two missing load tokens became proof of identity.");
                var saved = JsonSerializer.Deserialize<DefinitionInspectionDto>("""{"DefinitionName":"prior"}""");
                Assert(saved?.DefinitionName == "prior" && saved.LoadId == null, "An old reply failed deserialization.");
                Assert(!new DefinitionReadScope(actor, m.GameId, " ", m.Turn, m.SandboxFrame).Bound &&
                    !new DefinitionReadScope(actor, m.GameId, first.LoadId, m.Turn, -1).Bound &&
                    first.LoadId != second.LoadId && first.CacheKey != second.CacheKey && first.LoadId != first.CacheKey,
                    "An invalid load or a reused cache partition became a current identity.");
            }
        });

        Run("Definitions. Transport pins the exact load and ignores delayed, missing and wrong-seat replies", () =>
        {
            var v = CivicComparisonView();
            v.Meta.SandboxFrame = 7;
            var m = v.Meta;
            var reply = CivicCard(v, "Civics_Justice01_Choice02");
            var script = new DefinitionReplyHandler { Meta = m, Response = () => Task.FromResult(reply) };
            using var bridge = new BridgeApiClient(new HttpClient(script) { BaseAddress = new Uri("http://test.invalid") });
            var req = new DefinitionInspectionRequestDto { DefinitionType = reply.DefinitionType,
                DefinitionName = reply.DefinitionName, ChoiceName = reply.ChoiceName };
            Task<DefinitionInspectionDto?> Fetch() => bridge.TryInspectDefinitionAsync(m.EmpireIndex, req, CancellationToken.None);
            Assert(Fetch().GetAwaiter().GetResult() == null && script.Calls == 0, "Unbound request reached a player endpoint.");
            BindDefinitionTest(bridge,m);
            Assert(Fetch().GetAwaiter().GetResult()?.LoadId == m.LoadId && script.Pinned && script.Calls == 1,
                "The live player request lost its game, load or turn.");
            foreach (var change in new Action<DefinitionInspectionDto>[] {
                x => x.LoadId = null, x => x.LoadId = "new", x => x.GameId = "other", x => x.Turn++,
                x => x.ViewerEmpireIndex = 0, x => x.SandboxFrame = -1 })
            {
                reply = CivicCard(v,req.ChoiceName);
                change(reply);
                Assert(Fetch().GetAwaiter().GetResult() == null, "Mismatched HTTP card survived the transport checks.");
            }
            var suspended = new TaskCompletionSource<DefinitionInspectionDto>(TaskCreationOptions.RunContinuationsAsynchronously);
            script.Response = () => suspended.Task;
            var pending = Fetch();
            Assert(!pending.IsCompleted, "No delayed request was in flight.");
            bridge.BindPlayerTurn(m.Turn+1);
            suspended.SetResult(CivicCard(v,req.ChoiceName));
            Assert(pending.GetAwaiter().GetResult() == null, "In-flight card passed after a turn change.");
        });

        Run("Definitions. An in-flight comparison cannot join cards from a replaced game, load or viewer", () =>
        {
            foreach (var change in new Action<TurnMetaAndVictoryState>[] {
                m => m.GameId += "-other", m => m.LoadId += "-reload", m => m.EmpireIndex--, m => m.Turn++, m => m.SandboxFrame-- })
            {
                var view = CivicComparisonView();
                view.Meta.SandboxFrame = 90;
                var q = new DefinitionInspectionRequestDto { DefinitionType = "civic", DefinitionName = "Civics_Justice01" };
                int calls = 0;
                var outcome = DefinitionInspectionSession.TryCompareCivicAsync(q, view, "test", (_, child, _) =>
                {
                    if (++calls == 2) change(view.Meta);
                    var card = CivicCard(view, child.ChoiceName);
                    card.Groups[0].SimpleEffectLines.Add("prior-branch");
                    return Task.FromResult<DefinitionInspectionDto?>(card);
                }, CancellationToken.None).GetAwaiter().GetResult();
                Assert(calls == 2 && outcome is { Succeeded: false, ErrorCode: "DefinitionInspectUnavailable" } &&
                    !outcome.Feedback.Contains("prior-branch") && !outcome.Feedback.Contains("effect for"),
                    "Old effects escaped after a context swap.");
            }
        });

        Run("Definitions20. Ceremony effects and availability keep the selected city and their own frames", () =>
        {
            foreach (var seat in Enumerable.Range(0,4))
            {
                var view=CivicComparisonView();
                view.Meta.EmpireIndex=seat;
                view.Meta.Turn=72;
                view.Meta.SandboxFrame=91;
                view.Meta.BridgeVersion=ArenaRelease.Current;
                view.Settlements.Clear();
                const string unique="UniqueConstructibleInConstruction";
                foreach (var id in new ulong[]{732,1350})
                {
                    var city=new SettlementCompleteState { SettlementGuid=id };
                    for (int i=0;i<24;i++) city.AvailableConstructions.Add(new() { DefinitionName="other_"+i });
                    city.AvailableConstructions.Add(new() { Category="Repeatable", DefinitionName="Repeatable_Food",
                        IsAvailable=id==732, FailureFlags=id==732?"None":unique, FullFailureFlags=id==732?"None":unique,
                        ProviderEmpireIndex=-1, IsPositionable=false });
                    view.Settlements.Add(city);
                }
                foreach (var id in new[]{"732","1350"})
                {
                    var (req,error,_)=DefinitionInspectFormatter.BuildInspectionRequest(new() {
                        ["definitionType"]="constructible",["definitionName"]="Repeatable_Food",["contextCityId"]=id },view);
                    Assert(req!=null && error==null && req.ContextCityId==id,"Valid context was lost.");
                    var reply=new DefinitionInspectionDto {
                        GameId=view.Meta.GameId,LoadId=view.Meta.LoadId,ViewerEmpireIndex=seat,Turn=72,SandboxFrame=93,
                        DefinitionType=req!.DefinitionType,DefinitionName=req.DefinitionName,ContextCityId=id,
                        Succeeded=true,Source="Engine",Groups={new(){SimpleEffectLines={"Synthetic native line"}}}
                    };
                    var wire=new DefinitionReplyHandler { Meta=view.Meta,Response=()=>Task.FromResult(reply) };
                    using var bridge=new BridgeApiClient(new HttpClient(wire){BaseAddress=new Uri("http://test.invalid")});
                    BindDefinitionTest(bridge,view.Meta);
                    var card=bridge.TryInspectDefinitionAsync(seat,req,CancellationToken.None).GetAwaiter().GetResult();
                    Assert(wire.Pinned && card!=null && DefinitionInspectionSession.MatchesRequest(req,card,view),"Unbound card.");
                    var direct=DefinitionInspectFormatter.FormatResult(card!,view,false);
                    var menu=LiveEffectPanel.ReadAsync(view,seat,"cities","effects:"+id+":Repeatable_Food",
                        null,bridge.TryInspectDefinitionAsync,CancellationToken.None).GetAwaiter().GetResult();
                    Assert(wire.Calls==2 && menu.Succeeded,"A direct query or menu lost its native request.");
                    foreach (string text in new[]{direct,menu.Feedback})
                        Assert(text.Contains("City "+id+" menu at frame 91") && text.Contains("IsAvailable="+(id=="732")) &&
                            text.Contains("Synthetic native line") && text.Contains(unique)==(id=="1350") &&
                            !text.Contains("menu at frame 93") && !text.Contains("tile placement"),"Crossed city or frame.");
                    reply.ContextCityId=id=="732"?"1350":"732";
                    Assert(!DefinitionInspectionSession.MatchesRequest(req,reply,view),"Different city accepted.");
                    reply.ContextCityId=id;
                    reply.SandboxFrame=90;
                    Assert(!DefinitionInspectionSession.MatchesRequest(req,reply,view),"Older frame accepted.");
                }
            }
        });

        Run("Definitions20. New inspection frames use a live bound sample while the overview is invalidated", () =>
        {
            var route=V065Code("src/HumankindLLMBridge/BridgeHttpServer.cs");
            var load=V065Code("src/HumankindLLMBridge/DefinitionInspector.Load.cs");
            var inspector=V065Code("src/HumankindLLMBridge/DefinitionInspector.cs");
            Assert(route.Contains("DefinitionInspector.TryBegin(") && !route.Contains("definitionTurn, SnapshotSyncHook.LastFrame") &&
                load.Contains("live.SandboxFrame") && load.Contains("!Current(sample)") &&
                load.Contains("sample.Frame < SnapshotSyncHook.LastFrame") &&
                inspector.Contains("!ReferenceEquals(prepared.Ceremony") && inspector.Contains("!ViewerOwnsSettlement(viewer, prepared.ContextCityGuid)"),
                "The frame floor, live ownership or final ceremony identity check is missing.");
        });

        Run("Definitions. Cache hits, no-operation results and queued requests have load checks", () =>
        {
            var inspector=V065Code("src/HumankindLLMBridge/DefinitionInspector.cs");
            var entry=V065Code("src/HumankindLLMBridge/DefinitionInspector.Load.cs");
            var batch=V065Code("src/HumankindLLMBridge/EffectMapperAccess.cs");
            int hit=inspector.IndexOf("if (prepare.CacheHit)",StringComparison.Ordinal);
            int preserve=inspector.IndexOf("dto.CacheHit = true",StringComparison.Ordinal);
            int match=inspector.IndexOf("!scope.Accepts(dto)",StringComparison.Ordinal);
            int skip=inspector.IndexOf("prepared.Operations.Count == 0",StringComparison.Ordinal);
            int guard=batch.IndexOf("!stillCurrent()",StringComparison.Ordinal);
            int dispatch=batch.IndexOf("spec.Create()",StringComparison.Ordinal);
            Assert(entry.Contains("return Expired(scope)") && entry.Contains("var empty = Envelope(scope)") &&
                inspector.Contains("prepare.LoadId != dto.LoadId") && inspector.Contains("SnapshotSyncHook.MatchesLoad(result.LoadId)") &&
                hit >= 0 && preserve > hit && inspector[hit..preserve].Contains("CheckLiveScope") &&
                match >= 0 && skip > match && guard >= 0 && dispatch > guard &&
                inspector.Contains("empireIndex.ToString(CultureInfo.InvariantCulture)") &&
                inspector.Contains("result.Turn.ToString(CultureInfo.InvariantCulture)") &&
                inspector.Contains("result.Frame.ToString(CultureInfo.InvariantCulture)"),
                "A read path became insensitive to its load, frame or viewer.");
        });
    }
}
