using System.Net;
using System.Text.Json;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private sealed class ScriptedObservations : HttpMessageHandler
    {
        public readonly Queue<HttpResponseMessage> Replies = new();
        public readonly List<string> Requests = new();

        public void Add(object dto) => Replies.Enqueue(new HttpResponseMessage(HttpStatusCode.OK)
            { Content = new StringContent(JsonSerializer.Serialize(dto)) });
        public void Miss() => Replies.Enqueue(new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            string path = request.RequestUri!.PathAndQuery;
            Requests.Add($"{request.Method} {path}");
            if (request.Method == HttpMethod.Get &&
                (path.Equals("/api/v1/match-rules", StringComparison.OrdinalIgnoreCase) ||
                 path.EndsWith("/live-rules", StringComparison.OrdinalIgnoreCase)))
            {
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
            }
            return Task.FromResult(Replies.Dequeue());
        }
    }

    private static void RunPlayerFreshnessTests(Action<string, Action> Run)
    {
        RunRosterUnavailable308Tests(Run);
        RunWorkerSelection318Tests(Run);
        RunParallelRead316(Run);
        static EmpireCompleteHumanView Frame(int tick, int money)
        {
            var view = new EmpireCompleteHumanView();
            var m = view.Meta;
            m.GameId = "test-match";
            m.Turn = 12;
            m.EmpireIndex = 1;
            m.NumberOfMajorEmpires = 4;
            m.BridgeVersion = "0.6.12";
            m.SandboxFrame = tick;
            m.WorldWidth = 20;
            m.WorldHeight = 20;
            m.KnownFameStandings.Add(new() { EmpireIndex = 1, IsSelf = true, EmpireName = "Me" });
            m.KnownFameStandings.Add(new() { EmpireIndex = 3, EmpireName = "Met", EraStarsCount = tick, EraStarsRequired = 8 });
            view.Map.HexTilesIncluded = true;
            view.Economy.MoneyStock = money;
            view.EraAndCulture.EraStarsEarned = tick;
            view.EraAndCulture.EraStarsRequired = 9;
            return view;
        }

        Run("A busy cold world may retry a fresh overview only, with a bounded count and a stable load", () =>
        {
            static BridgeApiClient Client(ScriptedObservations replies) => new(
                new HttpClient(replies) { BaseAddress = new Uri("http://test.invalid") });
            static GameOverviewDto Ready(string load) => new()
                { GameId="save", LoadId=load, PluginVersion="0.6.17", IsInGame=true, Turn=300 };
            var a = new ScriptedObservations();
            a.Miss(); a.Miss(); a.Add(Ready("a"));
            using var client = Client(a);
            client.BindLiveMatch(Ready("a"));
            var first = client.GetOverviewAsync(true,default).GetAwaiter().GetResult();
            Assert(first.Turn==300 && a.Requests.Count==3 &&
                a.Requests.All(x=>x=="GET /api/v1/game/overview?fresh=true"), "Never downgrade fresh reads.");
            a.Miss(); a.Add(Ready("b"));
            try { client.GetOverviewAsync(true,default).GetAwaiter().GetResult(); throw new Exception("Wrong load accepted."); }
            catch (InvalidDataException) { }
            a.Miss(); a.Miss(); a.Miss(); a.Add(Ready("a"));
            try { client.GetOverviewAsync(true,default).GetAwaiter().GetResult(); throw new Exception("Busy retry exceeded."); }
            catch (HttpRequestException ex) when (ex.StatusCode==HttpStatusCode.ServiceUnavailable) { }
            Assert(a.Replies.Count==1, "Exactly three busy attempts.");
            var b = new ScriptedObservations();
            using var once = Client(b);
            b.Miss(); b.Miss(); b.Add(Ready("a"));
            try { once.GetOverviewAsync(false,default).GetAwaiter().GetResult(); throw new Exception("Cache read retried."); }
            catch (HttpRequestException) { }
            try { once.ExecuteActionsAsync(0,new GameActionBatchRequest(),default).GetAwaiter().GetResult();
                throw new Exception("An uncertain order must fail."); }
            catch (HttpRequestException) { }
            Assert(b.Requests.Count==2 && b.Requests[1].StartsWith("POST ") && b.Replies.Count==1, "Order replay.");
        });

        Run("Read-only movement can retry a busy snapshot once, without crossing a stale selection",()=>
        {
            var script=new ScriptedObservations();
            using var client=new BridgeApiClient(new HttpClient(script){BaseAddress=new Uri("http://test.invalid")});
            var view=FieldView();
            var m=view.Meta;
            client.BindLiveMatch(new GameOverviewDto{IsInGame=true,GameId=m.GameId,LoadId=m.LoadId,
                Turn=m.Turn,PluginVersion=m.BridgeVersion});
            client.BindPlayerTurn(m.Turn);
            var q=MovementSearch.Select(view,33,2)!;
            var good=new MovementRange{Selection=q,RequestStatus="Completed",PathResultStatus="Success",
                SandboxFrame=m.SandboxFrame,VisibleStops=[1]};
            script.Miss();script.Add(good);
            Assert(client.TryMovementRangeAsync(q,default).GetAwaiter().GetResult()?.VisibleStops.SequenceEqual(new[]{1})==true &&
                script.Requests.Count==2 && script.Requests.Distinct().Count()==1,"Busy read changed request.");
            script.Replies.Enqueue(new HttpResponseMessage(HttpStatusCode.Conflict));
            script.Add(good);
            Assert(client.TryMovementRangeAsync(q,default).GetAwaiter().GetResult()==null && script.Replies.Count==1,
                "Conflict was retried.");
            int seen=0;
            ToolProcessOutcome Query(string reason)=>Tools.LiveMovementPanel.ReadAsync(view,m.EmpireIndex,m.Turn,"range:33:2",null,
                (s,_)=>Task.FromResult<MovementRange?>(++seen==1 ? new MovementRange{Selection=q,SandboxFrame=m.SandboxFrame,
                    RequestStatus=reason}:good),default).GetAwaiter().GetResult();
            Assert(Query("DispatchUnavailable").Succeeded && seen==2,"No recovery after busy pre-dispatch check.");
            seen=0;
            Assert(!Query("Stale").Succeeded && seen==1,"Stale range resubmitted.");
        });

        Run("Peacetime reads, definitions and actions see a fresh observation. Manual-only reads stay local", () =>
        {
            var v = Frame(1, 7);
            foreach (var name in EmpireTurnToolSession.ParallelSafeReadOnlyTools)
                Assert(EmpireTurnToolSession.ShouldRefreshLiveViewBeforeReadOnlyGroup(v, new[] { new LlmToolCall { Name = name } })
                    == (name != "read_manual"), "Unexpected refresh plan for " + name);
            Assert(EmpireTurnToolSession.NeedsFreshHexes(new[] { new LlmToolCall { Name = "view_panel" } }),
                "A panel may read settlement placement, army occupancy or territory visibility.");
        });

        Run("A real HTTP client rechecks only a failed observation and refuses frame regression or missing map", () =>
        {
            var script = new ScriptedObservations();
            using var http = new HttpClient(script) { BaseAddress = new Uri("http://test.invalid") };
            var bridge = new BridgeApiClient(http);
            bridge.BindMatch("test-match");
            var ctx = new ToolSessionContext(12, 1, new(), bridge, null!, null!,
                new Dictionary<int, (int, int)> { [0] = (99, 1), [3] = (1, 10) });
            var before = Frame(1, 250);
            ctx.SeedMidTurnAlertBaseline(before);
            EmpireCompleteHumanView Refresh(EmpireCompleteHumanView v) =>
                ctx.RefreshViewAfterMutationAsync(v, true, false, CancellationToken.None, 0).GetAwaiter().GetResult();
            script.Miss();
            script.Add(Frame(2, 0));
            var live = Refresh(before);
            Assert(!ctx.LastRefreshFailed && !ReferenceEquals(before, live) && live.Economy.MoneyStock == 0 &&
                   ctx.PublicFameEraStars![3] == (2, 8) && ctx.PublicFameEraStars[1] == (2, 9) &&
                   !ctx.PublicFameEraStars.ContainsKey(0), "Reads must replace previous public counters without adding unseen seats.");
            string alert = ctx.BuildSimultaneousMidTurnAlertIfChanged(live);
            Assert(alert.Contains("Money=0") && alert.Contains("Stars=2/9") &&
                !ctx.BuildSimultaneousMidTurnAlertIfChanged(live).Contains("Updated this turn"), "Emit real changes exactly once.");
            script.Add(Frame(1, 900));
            Assert(ReferenceEquals(Refresh(live), live) && ctx.LastRefreshFailed, "Rejected older frame must not overwrite stocks.");
            var partial = Frame(3, 321);
            partial.Map.HexTilesIncluded = false;
            script.Add(partial);
            Assert(ReferenceEquals(Refresh(live), live) && ctx.LastRefreshFailed, "Full-map requests must never consume a prior map.");
            script.Miss();
            script.Miss();
            Assert(ReferenceEquals(Refresh(live), live) && ctx.LastRefreshFailed && script.Requests.Count == 6 &&
                script.Requests.All(r => r == "GET /api/v1/empires/1/human-view?includeHexes=true&fresh=true"), "Retry reads only.");
        });

        Run("A live wonder displays its native conditions and never prefetches sites before the claim", () =>
        {
            var script = new ScriptedObservations();
            using var http = new HttpClient(script) { BaseAddress = new Uri("http://test.invalid") };
            using var bridge = new BridgeApiClient(http);
            var v = Frame(2,100);
            v.Meta.BridgeVersion="0.6.17";
            var card=new ArtificialWonderDto{DefinitionName="UnclaimedCard",CanClaimNow=true,
                PlacementRulesKnown=true,Prerequisites=new(){Terrain="Forbidden",TerrainTypes=["CoastalWater"]},
                PlacementRequirements="Native placement text",SpecialEffectsText="Native special effect"};
            v.WondersAndProjects.ArtificialWonders=[card];
            var summary=WonderPlacementEnricher.EnrichAsync(v,bridge,1,12,"caseA",default).GetAwaiter().GetResult();
            Assert(summary.Evaluated==0 && card.ValidPlacementSitesKnown!=true && script.Requests.Count==0 &&
                WonderPlacementEnricher.ApplyCachedResults(v,1,12,"caseA")==0,"A claim triggered a site query.");
            string rules=ActionAvailabilityEvaluator.FormatWonderEngineRequirements(card);
            Assert(rules.Contains("Native placement text") && rules.Contains("Forbidden") &&
                !rules.Contains("Requires Coastal"),"A translated label replaced or inverted the structured rule.");
        });

        Run("Archived wonder placement caches follow the queue, identities and buildings", () =>
        {
            var script = new ScriptedObservations();
            using var http = new HttpClient(script) { BaseAddress = new Uri("http://test.invalid") };
            var bridge = new BridgeApiClient(http);
            WonderPlacementEnricher.ClearCacheForTesting();
            var v = Frame(2, 100);
            v.Meta.BridgeVersion="0.6.16";
            v.Meta.LoadId="same-turn";
            v.Map.ExploredTerritories.Add(new(){TerritoryIndex=3,SettlementGuid=105,OwnerEmpireIndex=1});
            for(int i=10;i<14;i++)v.Map.ExploredHexTiles.Add(new(){TileIndex=i,Column=i,Row=0,
                TerritoryIndex=3,VisibilityState="LiveVisible"});
            var city = new SettlementCompleteState { SettlementGuid = 105, Status = "City", AttachedTerritoryIndices = new() { 3, 7 } };
            v.Settlements.Add(city);
            var w = new ArtificialWonderDto { DefinitionName = "TestWonder", CanClaimNow = true };
            v.WondersAndProjects.ArtificialWonders.Add(w);
            void Measure(int tiles)
            {
                var ids=Enumerable.Range(10,tiles).ToList();
                script.Add(new WonderPlacementPreviewDto { Succeeded = true, EmpireIndex = 1, DefinitionName = "TestWonder",
                    Turn=v.Meta.Turn,LoadId=v.Meta.LoadId,ResultFrame=v.Meta.SandboxFrame,
                    ValidTilesTruncated=false,ValidTileCount=tiles,ValidTileIndices=ids,EngineFimsSortedTileIndices=null,
                    ValidTiles=ids.Select(i=>new DistrictPlacementOptionDto { TileIndex=i,Column=i,Row=0,TerritoryIndex=3 }).ToList(),
                    PerSettlement=[new(){SettlementGuid=105,ValidTileCount=tiles,ValidTileIndices=ids}] });
                int count = script.Requests.Count;
                WonderPlacementEnricher.EnrichAsync(v, bridge, 1, 12, "caseA", CancellationToken.None).GetAwaiter().GetResult();
                Assert(script.Requests.Count == count + 1 && w.ValidPlacementSitesKnown==true && w.ValidPlacementSiteCount == tiles,
                    "Re-evaluate each changed placement and replace an old zero-site verdict.");
            }
            Measure(1);
            v.Meta.SandboxFrame++;
            city.AttachedTerritoryIndices.Reverse();
            WonderPlacementEnricher.ApplyCachedResults(v, 1, 12, "caseA");
            Assert(w.ValidPlacementSitesKnown==true, "No invalidation for order or frame alone.");
            city.ConstructionQueue.Add(new() { DefinitionName = "Market", TargetTileIndex = 19 });
            Measure(0);
            city.ConstructionQueue[0].TargetTileIndex = 4;
            Measure(2);
            city.AttachedTerritoryIndices[0] = 11;
            Measure(4);
            city.Districts.Add(new() { TileIndex = 4, DefinitionName = "Market" });
            Measure(1);
            v.Meta.GameId = "another-match";
            Measure(0);
            WonderPlacementEnricher.ClearCacheForTesting();
        });

        Run("Liberation and city records forget previous owners outside the current contact list",()=>
        {
            var v=Frame(1,100);
            var city=new SettlementCompleteState{Status="City",OriginalEmpireIndex=3};
            city.SettlementActionSummaries.Add(new(){OperationName="liberate"});
            v.Settlements.Add(city);
            VisibleSettlementTargets.Bind(v);
            Assert(city.SettlementActionSummaries[0].TargetEmpireIndex==3,"Missing known former owner.");
            v.Meta.KnownFameStandings.RemoveAll(s=>s.EmpireIndex==3);
            VisibleSettlementTargets.Bind(v);
            Assert(city.OriginalEmpireIndex==-1 && city.SettlementActionSummaries[0].TargetEmpireIndex==-1 &&
                new SettlementCompleteState().OriginalEmpireIndex==-1,"Undisclosed previous owner retained.");
        });

        Run("Settlement buyout summaries join live territory, cost and known owners only", () =>
        {
            var v = Frame(1, 100);
            var city = new SettlementCompleteState { SettlementGuid = 8, Status = "City", OriginalEmpireIndex = 1 };
            v.Settlements.Add(city);
            city.PurchasableTerritories.Add(new() { TerritoryIndex = 20, TargetEmpireIndex=0, CanBuyNow = true, Cost = 4 });
            city.PurchasableTerritories.Add(new() { TerritoryIndex = 21, TargetEmpireIndex=3, CanBuyNow = true, Cost = 50 });
            city.SettlementActionSummaries.Add(new() { OperationName = "buy_territory" });
            v.Map.ExploredTerritories.Add(new() { TerritoryIndex = 20, OwnerEmpireIndex = 0 });
            v.Map.ExploredTerritories.Add(new() { TerritoryIndex = 21, OwnerEmpireIndex = 3 });
            VisibleSettlementTargets.Bind(v);
            var target = city.PurchasableTerritories.Single();
            Assert(target.TerritoryIndex == 21 && target.TargetEmpireIndex == 3 && target.Cost == 50 &&
                city.SettlementActionSummaries.Count == 0, "Only known, explored buyouts are actionable.");
            v.Map.ExploredTerritories.Clear();
            VisibleSettlementTargets.Bind(v);
            Assert(city.PurchasableTerritories.Count == 0, "Missing owner must clear the quote.");
        });

        Run("Rule values advance without inferring triggers. A disabled or hidden rule has no progress", () =>
        {
            var v = Frame(2, 100);
            var end = v.Meta.EndGame;
            end.TurnLimit = 147;
            end.Conditions.Add(new() { TypeName = "TurnLimit", IsEnabled = true, TurnLimit = 300 });
            end.Conditions.Add(new() { TypeName = "EraLimit", IsEnabled = true, EraLimit = 4, EraStarLevelThresholdByCategory = 2 });
            end.Conditions.Add(new() { TypeName = "Pollution", IsEnabled = true });
            v.Economy.PollutionEnabled = true;
            v.Economy.GlobalPollutionStock = 231;
            v.Economy.GlobalEndGamePollutionThreshold = 600;
            EndGameViewerProgress.UpdateVisibleCounters(v);
            var panel = EnginePanelInspector.FormatEndGameStatusLine(v);
            Assert(panel.Contains("Turn=12/147") && panel.Contains("OwnStars=2") && panel.Contains("StarLevelPerCategory=2") &&
                panel.Contains("GlobalPollution=231/600"), "Do not substitute static era or pollution thresholds.");
            v.Meta.Turn++;
            end.Conditions[1].IsHidden = true;
            end.Conditions[2].IsEnabled = false;
            EndGameViewerProgress.UpdateVisibleCounters(v);
            Assert(end.Conditions[0].ProgressText == "Turn=13/147" && end.Conditions.Skip(1).All(r => r.ProgressText.Length == 0) &&
                !end.Conditions.Any(r => r.IsMetKnown || r.IsMet.HasValue || r.IsTriggered == true), "No inference of rule satisfaction.");
        });
    }

    private static void RunParallelRead316(Action<string,Action> run)
    {
        static EmpireCompleteHumanView Page(int frame, int sequence, bool war)
        {
            var v = new EmpireCompleteHumanView();
            v.Meta = new() { GameId="test-match", LoadId="load", BridgeVersion="0.6.20",
                Turn=12, EmpireIndex=1, EmpireGuid=51, NumberOfMajorEmpires=4, IsAlive=true,
                WorldWidth=4, WorldHeight=4, SandboxFrame=frame, SeatObservationSequence=sequence,
                CapturedAtUtc=DateTimeOffset.UnixEpoch.AddSeconds(sequence),
                KnownFameStandings=[new(){EmpireIndex=1, IsAlive=true, IsSelf=true},new(){EmpireIndex=2, IsAlive=war}] };
            v.Diplomacy.MajorRelations=[new(){OtherEmpireIndex=2, IsFullyKnown=true, OtherIsAlive=war,
                IsAtWar=war, DiplomaticState=war?"War":"PartialyEliminated"}];
            v.EventsAndNotifications=new(){NotificationCount=0, UnreadableNotificationCount=0, NotificationsTruncated=false};
            return v;
        }
        static ToolSessionContext Context() => new(12,1,new ArenaMatchConfig(),null!,null!,null!);

        const string attribution="- [Game notification] E1 eliminated E2.";
        static EmpireCompleteHumanView Received(int frame,int sequence,bool war)
        {
            var v=Page(frame,sequence,war);
            v.EventsAndNotifications.NotificationCount=1;
            v.EventsAndNotifications.RecentNotifications.Add(new(){NotificationId=17,ViewerEmpireIndex=1,
                ObservedAtTurn=12,FirstSeenTurn=12,IsNewThisTurn=true,Status="None",Flags="NarratorRead",
                Channel="Empire",Category="EmpireHasBeenEliminated",DataType="EmpireHasBeenEliminatedNotificationData",
                PayloadComplete=true,Fields={{"EliminatedEmpireIndex","2"},{"EliminationInitiator","1"}},
                Payload={{"EliminatedEmpireIndex",2},{"EliminationInitiator",1}}});
            return v;
        }
        static string ReadGroup(ToolSessionContext ctx,EmpireCompleteHumanView start,params EmpireCompleteHumanView[] pages)
        {
            var batch=pages.Select((v,i)=>(Tc:new LlmToolCall{Id=$"read-{i}",Name="view_panel"},
                Outcome:new ToolProcessOutcome(true,$"body-{i}",new(),v),ElapsedMs:(double)i)).ToArray();
            var alerts=new System.Text.StringBuilder();
            int next=0;
            var last=EmpireTurnToolSession.ApplyParallelReadResultsAsync(ctx,start,batch,"",alerts,
                (call,result,elapsed,input)=>{
                    Assert(ReferenceEquals(input,start) && ReferenceEquals(call,batch[next].Tc) && elapsed==next &&
                        ReferenceEquals(result.UpdatedView,pages[next]) && result.Feedback.Split('\n')[0]==$"body-{next}" &&
                        result.AuditedActions.Count==0,"A parallel inbox check rewrote the original tool pair.");
                    next++;
                },(_,_)=>Task.CompletedTask,default).GetAwaiter().GetResult();
            Assert(next==pages.Length && ReferenceEquals(last,pages.MaxBy(v=>v.Meta.SeatObservationSequence)),
                "A receipt was lost or the player view regressed.");
            return alerts.ToString();
        }
        run("ParallelRead316 an ordered refresh attributes only the original new notification",()=>
        {
            var start=Page(12,7,true);var first=Received(13,8,false);var second=Received(14,9,false);
            foreach(var pages in new[]{new[]{first},new[]{start,first,start},new[]{first,second},
                        new[]{Page(13,8,true),start,second}})
            {
                var ctx=Context();ctx.SeedMidTurnAlertBaseline(start);
                string text=ReadGroup(ctx,start,pages);
                Assert(text.Contains("[War status changed] E2") && text.Split(attribution,StringSplitOptions.None).Length==2,
                    "The inspection advanced the inbox ahead of a valid ordered read.");
            }
        });
        run("ParallelRead316 a skipped intermediate page cannot transfer an elimination to a different receipt",()=>
        {
            var start=Page(12,7,true);
            foreach(var older in new[]{Received(13,8,true),Received(14,8,true),Page(13,8,true)})
            {
                if(older.EventsAndNotifications.NotificationCount==0)older.EventsAndNotifications.NotificationsTruncated=true;
                var ctx=Context();ctx.SeedMidTurnAlertBaseline(start);
                string text=ReadGroup(ctx,start,Received(14,9,false),older);
                Assert(text.Contains("[War status changed] E2") && !text.Contains(attribution) && !text.Contains("now at war"),
                    "An intermediate read was ignored when assigning the elimination.");
            }
            var group=Context();group.SeedMidTurnAlertBaseline(start);
            var combined=ReadGroup(group,start,Page(14,9,true),Page(13,8,true),Received(15,10,false));
            Assert(combined.Contains("[War status changed] E2") && !combined.Contains(attribution),
                "An out-of-order group credited its final read.");
        });
        run("ParallelRead316 the next ordered group can resume but cannot reuse an omitted inbox ID",()=>
        {
            foreach(bool alreadySeen in new[]{false,true})
            {
                var start=Page(12,7,true);var newest=Page(14,9,true);
                var ctx=Context();ctx.SeedMidTurnAlertBaseline(start);
                ReadGroup(ctx,start,newest,alreadySeen?Received(13,8,true):Page(13,8,true));
                string text=ReadGroup(ctx,newest,Received(15,10,false));
                Assert(text.Contains("[War status changed] E2") && text.Contains(attribution)!=alreadySeen,
                    "The new complete baseline was lost or a previously seen ID became fresh.");
            }
        });

        foreach (bool sameFrame in new[]{false,true})
        run("ParallelRead316 reverse refresh order preserves each receipt and "+(sameFrame?"seat sequence":"frame"),()=>
        {
            var source=Page(12,7,true);
            var newer=Page(14,9,false);
            var earlier=Page(sameFrame?14:13,8,true);
            var ctx=Context();
            ctx.SeedMidTurnAlertBaseline(source);
            var first=new LlmToolCall{Id="p", Name="view_panel"};
            var second=new LlmToolCall{Id="q", Name="map_route"};
            var one=new ToolProcessOutcome(true,"first",new(),newer);
            var two=new ToolProcessOutcome(false,"second",new(),earlier,"ArmyDestroyedSinceTurnStart");
            var alerts=new System.Text.StringBuilder();
            var promoted=new List<EmpireCompleteHumanView>();
            var rows=new List<(LlmToolCall Call,ToolProcessOutcome Result,double Time,EmpireCompleteHumanView? Input)>();
            var result=EmpireTurnToolSession.ApplyParallelReadResultsAsync(ctx,source,
                [(first,one,8),(second,two,2)],"- Before both reads",alerts,
                (call,outcome,time,input)=>rows.Add((call,outcome,time,input)),
                (v,_)=>{promoted.Add(v);return Task.CompletedTask;},default).GetAwaiter().GetResult();
            Assert(ReferenceEquals(result,newer) && promoted.SequenceEqual(new[]{newer}) &&
                alerts.ToString().Contains("[War status changed] E2") && !alerts.ToString().Contains("now at war") &&
                ctx.BuildSimultaneousMidTurnAlertIfChanged(Page(15,10,false))=="",
                "An earlier observation reopened the war or replaced the latest player view.");
            Assert(rows.Count==2 && rows[0].Call==first && rows[1].Call==second &&
                rows[0].Time==8 && rows[1].Time==2 && rows.All(x=>ReferenceEquals(x.Input,source)) &&
                ReferenceEquals(rows[0].Result.UpdatedView,newer) && ReferenceEquals(rows[1].Result,two) &&
                rows[0].Result.Feedback.StartsWith("- Before both reads\n\nfirst\n- [War status changed] E2") &&
                rows[0].Result.ReadAlert!=null && rows[0].Result.TurnAlert!=null &&
                one.Feedback=="first" && two.Feedback=="second" && rows.All(x=>x.Result.AuditedActions.Count==0),
                "A parallel read changed tool order, input scope, individual observations or alert framing.");
        });

        run("ParallelRead316 only newer observations from this player session advance the baseline",()=>
        {
            var ctx=Context();var current=Page(14,8,true);
            bool Advance(EmpireCompleteHumanView next)=>EmpireTurnToolSession.AdvancesParallelView(ctx,current,next);
            Assert(Advance(Page(14,9,true)) && Advance(Page(15,12,true)) && !Advance(Page(14,8,false)) &&
                !Advance(Page(14,7,false)) && !Advance(Page(13,9,false)) && !Advance(Page(15,7,false)),
                "The frame and player clock disagreed or a fresh same-frame read was discarded.");
            foreach(var edit in new Action<TurnMetaAndVictoryState>[] {
                m=>m.GameId="other",m=>m.LoadId="other",m=>m.EmpireIndex=2,m=>m.EmpireGuid++,
                m=>m.Turn++,m=>m.WorldWidth++,m=>m.WorldHeight++,m=>m.WorldWrap=!m.WorldWrap,
                m=>m.BridgeVersion="0.6.19",m=>m.NumberOfMajorEmpires++,m=>m.IsAlive=false,
                m=>m.SeatObservationSequence=null,m=>m.CapturedAtUtc=current.Meta.CapturedAtUtc })
            {
                var next=Page(15,9,false);edit(next.Meta);
                Assert(!Advance(next),"A different player scope or stale observation advanced the baseline.");
            }
            var later=Page(15,9,false);
            current.Meta.LoadId=later.Meta.LoadId="";
            Assert(!Advance(later),"A live session lost its load identity.");
            current.Meta.BridgeVersion=later.Meta.BridgeVersion="0.6.12";
            current.Meta.SeatObservationSequence=later.Meta.SeatObservationSequence=null;
            current.Meta.CapturedAtUtc=later.Meta.CapturedAtUtc=default;
            Assert(Advance(later),"An older recording with a later frame lost its original refresh.");
            later.Meta.SandboxFrame=current.Meta.SandboxFrame;
            Assert(!Advance(later),"An unclocked tie replaced the previous observation.");
        });
    }
}
