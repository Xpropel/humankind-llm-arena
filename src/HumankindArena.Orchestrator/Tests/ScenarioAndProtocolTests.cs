using System.Text.Json;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunScenarioAndProtocolTests(Action<string,Action> Run)
    {
        RunOperatorSiegeAuditTests(Run);
        Run("Scenario staging requires an exact title, a new nonce and a bounded one-use operator plan", () =>
        {
            long now=DateTime.UtcNow.Ticks;
            string id=Guid.NewGuid().ToString("N");
            var p=new ScenarioPlan{SeatCount=4, SourceTitle="auto-save 1590",SourceTurn=231,TargetTurn=300,CheckpointTitle="控制组 T300",
                Stocks={new(){Seat=1,Money=1250,Influence=0}},
                BeforeHandoff={new(){Turn=244,Seat=0,Tool="advance_era",Args=new(){{"culture","sample"},{"defer","false"}}}}};
            p.Validate();
            var spec=p.Setup(id,now);
            Assert(spec.Matches(id,p.SourceTitle,231,now) && !spec.Matches(id,p.SourceTitle,230,now) &&
                !spec.Matches(id,"other",231,now) && !spec.Matches(Guid.NewGuid().ToString("N"),p.SourceTitle,231,now) &&
                !spec.Matches(id,p.SourceTitle,231,now+TimeSpan.TicksPerHour),"Stale or misbound preparation.");
            spec.Stocks.Add(new(){Seat=1,Money=1});
            Assert(!spec.Matches(id,p.SourceTitle,231,now),"Duplicate balance edits.");
            foreach (string title in new[]{"","../save","A/B","CON","quick-save","AUTO-SAVE 1590","old.ctr","A:Z","foo\u0000"})
                Assert(!ExperimentFiles.IsNewSaveTitle(title),"Unsafe save name.");
            Assert(!ExperimentFiles.ValidId("../test") && !ExperimentFiles.ValidId(Guid.Empty.ToString("N")),"Unsafe operator path.");
        });
        Run("Operator preparation excludes cheat knobs and cannot become a player tool", () =>
        {
            Assert(TurnToolCatalog.AllSpecs.Keys.All(k=>!k.Contains("scenario") && !k.Contains("set_money") &&
                !k.Contains("spectator") && !k.Contains("load_save") && !k.Contains("barrier")), "Operator role visible.");
            foreach (string name in new[]{"save_game","send_message","edit","set_money","session/load-save","god-view","end_turn","attack"})
                Assert(!new PreparationOrder{Turn=19,Seat=1,Tool=name,Args=new(){{"foo","1"}}}.IsValid(4),"Unexpected operator step.");
            bool rejected=false;
            try {JsonSerializer.Deserialize<ScenarioPlan>("{\"WorldSeed\":7,\"GodMode\":true}",ScenarioPlan.Options);}
            catch(JsonException){rejected=true;}
            Assert(rejected,"Unknown plan keys ignored.");
            var p=new ScenarioPlan{SeatCount=4,SourceTitle="Test",SourceTurn=8,TargetTurn=9,
                BeforeHandoff={new(){Seat=1,Turn=9,Tool="advance_era",Args=new(){{"culture","a"},{"defer","false"}}}}};
            try {p.Validate(); throw new Exception("Allowed strategic step after handoff.");}
            catch(InvalidDataException){ }
        });
        Run("Scenario conditions inspect actual resource access and culture and fail before handing over on discrepancies", () =>
        {
            var frames=Enumerable.Range(0,4).ToDictionary(i=>i,FieldView);
            foreach (var v in frames.Values) v.Meta.IsAlive=true;
            var mine=frames[1];mine.EraAndCulture.CurrentFactionName="Example";mine.EraAndCulture.CurrentEraIndex=6;
            mine.Economy.MoneyStock=777;
            mine.Economy.Resources.Add(new(){Name="Strategic07",IsDiscovered=true,HasAppeared=true,TotalAccessCount=3});
            var p=new ScenarioPlan{SeatCount=4,SourceTitle="fixed",SourceTurn=127,TargetTurn=127,
                Stocks={new(){Seat=1,Money=777}},Require={new(){Seat=1,Alive=true,Era=6,Culture="Example",
                    MinOwnSquadrons=2,ExactAccess=new(){{"Strategic07",3}},RequiredUnitAbilities=["AirStrike"]}}};
            p.Validate();
            mine.Economy.CityCounts=new(){ViewerEmpireIndex=mine.Meta.EmpireIndex,Turn=mine.Meta.Turn,
                SandboxFrame=mine.Meta.SandboxFrame,CityCount=0,OccupiedCityCount=2,ArmyCount=1};
            mine.Meta.EliminationCountdown=4;
            string digest=ScenarioPlan.Fingerprint(frames);
            p.ExpectedFingerprint=digest;
            Assert(!p.Check(frames).Any(),"Valid conditions failed.");
            foreach(var v in frames.Values) { v.Meta.LoadId="newLoad"; v.Meta.SandboxFrame++; }
            mine.Economy.CityCounts.SandboxFrame=mine.Meta.SandboxFrame;
            Assert(ScenarioPlan.Fingerprint(frames)==digest,"Fingerprint depends on load/frame.");
            mine.Economy.CityCounts.OccupiedCityCount=1;
            Assert(ScenarioPlan.Fingerprint(frames)!=digest,"Occupation was discarded with the timestamp.");
            mine.Economy.CityCounts.OccupiedCityCount=2;
            mine.Meta.EliminationCountdown=0;
            Assert(ScenarioPlan.Fingerprint(frames)!=digest,"Timer change hidden.");
            mine.Meta.EliminationCountdown=4;
            mine.Economy.CityCounts.CityCount=null;
            Assert(ScenarioPlan.Fingerprint(frames)!=digest,"Unknown city count became zero.");
            mine.Economy.CityCounts.CityCount=0;
            mine.Economy.Resources[0].TotalAccessCount--;
            Assert(p.Check(frames).Count()==2,"Missing resource/fingerprint detection.");
            mine.Economy.MoneyStock--;mine.EraAndCulture.CurrentEraIndex=5;
            Assert(p.Check(frames).Count()==4,"Mismatched stock and era accepted.");
        });
        Run("A missing balance cannot satisfy an explicit experiment threshold, even zero", () =>
        {
            var frames=Enumerable.Range(0,4).ToDictionary(i=>i,FieldView);
            var plan=new ScenarioPlan{SeatCount=4,SourceTitle="actual",SourceTurn=127,TargetTurn=127,
                Require={new(){Seat=1,MinMoney=0,MinInfluence=0}}};
            var e=frames[1].Economy;
            e.MoneyStock=e.InfluenceStock=null;
            e.MoneyStockExact=e.InfluenceStockExact=null;
            Assert(plan.Check(frames).Any(),"Missing stock accepted for a handoff.");
            var absent=ScenarioPlan.Fingerprint(frames);
            e.MoneyStock=e.InfluenceStock=0;
            Assert(!plan.Check(frames).Any() && absent!=ScenarioPlan.Fingerprint(frames),
                "Real zero was not distinguished from missing stock.");
        });
        Run("Four players must start in one frame, seat list and load with no prior ready order", () =>
        {
            var g=new GameOverviewDto{Turn=127,GameId="unit-test",LoadId="current",SandboxFrame=332,WorldWidth=12,
                WorldHeight=10,NumberOfMajorEmpires=4,Spectator=new(){AllAiAutoPlay=true}};
            int[] seats=[0,1,2,3];
            var v=seats.Select(FieldView).ToArray();
            Assert(PlayerFrameBatch.SameCapture(g,seats,v),"Valid group lost.");
            v[2].Meta.CapturedAtUtc = g.CapturedAtUtc.AddTicks(1);
            Assert(!PlayerFrameBatch.SameCapture(g,seats,v),"Different publications on one paused frame.");
            v[2].Meta.CapturedAtUtc = g.CapturedAtUtc;
            var probes=seats.Select(FieldView).ToArray();
            foreach (var seat in probes) seat.Map.HexTilesIncluded=false;
            Assert(!PlayerFrameBatch.SameCapture(g,seats,probes,false), "Thin reply must not contain tiles.");
            foreach (var seat in probes) seat.Map.ExploredHexTiles.Clear();
            Assert(!PlayerFrameBatch.SameCapture(g,seats,probes) && PlayerFrameBatch.SameCapture(g,seats,probes,false),
                "A thin host probe cannot substitute for a full observation.");
            v[3].Meta.SandboxFrame++;
            Assert(!PlayerFrameBatch.SameCapture(g,seats,v),"Mixed frame.");
            v[3].Meta.SandboxFrame--;v[3].Meta.EmpireIndex=2;
            Assert(!PlayerFrameBatch.SameCapture(g,seats,v),"Duplicate seat.");
            var held=new TurnBarrierStatusDto{GameId="unit-test",LoadId="current",SandboxFrame=332,Turn=127,BarrierEnabled=true,
                Config=new(){Enabled=true,LlmControlledEmpireIndices=new(seats),EnableTacticalBattles=true,
                    AutoDelegateActiveBattlesOnEndTurn=false,HoldTurnUntilLlmReady=true,SuppressNativeAiBrainOnLlmEmpires=true}};
            foreach(int i in seats)
            {
                g.MajorEmpires.Add(new(){EmpireIndex=i,IsAlive=true,IsReady=false});
                held.Empires.Add(new(){EmpireIndex=i,IsAlive=true,IsLlmControlled=true,IsEngineReady=false});
            }
            ScenarioRunner.RequireBarrier(held,g,seats);
            var cfg=new ArenaMatchConfig{PlayerSeats=[3,1]};
            Assert(cfg.SelectPlayerSeats(g).SequenceEqual(new[]{1,3}),"Player rotation failed.");
            held.Empires[2].IsEngineReady=true;
            try {ScenarioRunner.RequireBarrier(held,g,seats);throw new Exception("AI played before handoff.");}
            catch(InvalidOperationException){ }
        });
        Run("An operator outcome can only pause its own exact future turn and never swap loads",()=>
        {
            string id=Guid.NewGuid().ToString("N");
            var stop=new ExperimentStop{Id=id,StartTurn=300,StopTurn=302,GameId="game",LoadId="first",SeatCount=4};
            bool Match()=>stop.Matches(id,"game","first",300,4);
            Assert(Match() && !stop.Matches(id,"game","second",300,4) && !stop.Matches(id,"game","first",300,3) &&
                !stop.Matches(id,"game","first",301,4) && !stop.Matches(id,"other","first",300,4),"Scope.");
            stop.StopTurn=300;Assert(!Match(),"Initial turn replayed.");
            var prep=new ArenaMatchRunner.Handoff(id,300,new string('A',64));
            var state=new SessionStatusDto{PreparationId=id,PreparationTurn=300,PreparationStopTurn=302,PreparationState="Held"};
            Assert(ScenarioOutcome.AtBoundary(state,prep,302,false) && !ScenarioOutcome.AtBoundary(state,prep,302,true),"Early result.");
            state.PreparationResultHeld=true;
            Assert(ScenarioOutcome.AtBoundary(state,prep,302,true) && !ScenarioOutcome.AtBoundary(state,prep,301,true) &&
                !ScenarioOutcome.AtBoundary(state,prep,302,false),"Wrong finish.");
            state.PreparationState="Released";
            Assert(!ScenarioOutcome.AtBoundary(state,prep,302,true),"Released.");
        });
        Run("Official DeepSeek reasoning stays intact across all tool rounds, including plain text assistant replies", () =>
        {
            var p=new LlmEndpointProfile{BaseUrl="https://api.deepseek.com",Model="deepseek-flash",
                ReasoningEffort="max",MaxOutputTokens=393216,Temperature=.7};
            var chat=new List<LlmChatMessage>{new(){Role="system"},new(){Role="user"},
                new(){Role="assistant",ReasoningContent=new string('a',90001),Content="test"},
                new(){Role="user",Content="continue"},new(){Role="assistant",ReasoningContent="ok",
                    ToolCalls=new(){new(){Id="id",Name="view_panel"}}}};
            var stats=ContinuationPromptBudget.MeasureIntact(chat);
            string body=OpenAiStreamingClient.BuildChatCompletionsPayloadJson(p,chat,true,[new{}],"auto",false);
            using var json=JsonDocument.Parse(body);
            var root=json.RootElement;
            Assert(stats.Chars>=90001 && root.GetProperty("messages")[2].GetProperty("reasoning_content").GetString()?.Length==90001 &&
                root.GetProperty("messages")[4].GetProperty("reasoning_content").GetString()=="ok" &&
                !root.GetProperty("stream").GetBoolean() && !root.TryGetProperty("stream_options",out _) &&
                root.GetProperty("reasoning_effort").GetString()=="max" && root.GetProperty("max_tokens").GetInt32()==393216 &&
                !root.TryGetProperty("temperature",out _) && root.GetProperty("thinking").GetProperty("type").GetString()=="enabled",
                "Official request contract changed.");
            foreach (string url in new[]{"http://api.deepseek.com","https://api.deepseek.com.invalid","https://other.test/","https://api.deepseek.com/test"})
            {p.BaseUrl=url;Assert(!p.IsOfficialDeepSeek(),"Custom endpoint misidentified.");}
            Assert(ArenaMatchConfig.RedactSecret("sample-secret-never-used")=="****","Partial credential in report.");
        });
        Run("Relay profiles keep the requested model protocol separate from the official credential",()=>
        {
            var p=new LlmEndpointProfile{BaseUrl="https://relay.example.invalid/v1",Model="deepseek-v4.1-flash-1017",
                ReasoningEffort="max",MaxOutputTokens=393216};
            JsonElement Payload() => JsonSerializer.Deserialize<JsonElement>(OpenAiStreamingClient.BuildChatCompletionsPayloadJson(
                p,[new(){Role="assistant",Content="test",ReasoningContent="prior"}],true,[new{}],"auto",false));
            var deep=Payload();
            Assert(!p.IsOfficialDeepSeek() && p.IsXsRelay() && p.DeepSeekTools() && p.PreserveToolHistory() &&
                !deep.GetProperty("stream").GetBoolean() && !deep.TryGetProperty("stream_options",out _) &&
                deep.GetProperty("thinking").GetProperty("type").GetString()=="enabled" &&
                deep.GetProperty("messages")[0].GetProperty("reasoning_content").GetString()=="prior" &&
                !deep.TryGetProperty("enable_thinking",out _),"Relay tool history changed.");
            p.Model="qwen4-max";p.MaxOutputTokens=262144;p.ReasoningEffort="xhigh";p.ThinkingBudget=262144;
            var qwen=Payload();
            Assert(p.QwenTools() && !p.DeepSeekTools() && p.PreserveToolHistory() &&
                !qwen.GetProperty("stream").GetBoolean() && !qwen.TryGetProperty("stream_options",out _) &&
                qwen.GetProperty("max_tokens").GetInt32()==262144 &&
                qwen.GetProperty("reasoning_effort").GetString()=="xhigh" &&
                qwen.GetProperty("enable_thinking").GetBoolean() && qwen.GetProperty("thinking_budget").GetInt32()==262144 &&
                !qwen.TryGetProperty("thinking",out _),"Qwen thinking request lost its selected fields.");
            foreach (var other in new[]{"https://relay.example.invalid.other/v1","http://relay.example.invalid/v1",
                "https://relay.example.invalid/v1/test","https://relay.example.invalid:8443/v1","https://api.deepseek.com"})
            {
                p.BaseUrl=other;
                Assert(!p.IsXsRelay(),"Relay key could flow to another host.");
            }
        });
        Run("Player reply is restricted to the pending battle and keeps no opportunity for unrelated orders", () =>
        {
            var v=TacticalView();
            var palette=PlayerReplyScope.Filter(TurnToolCatalog.EvaluateDynamicPalette(v,new HashSet<string>()),v);
            Assert(palette.ActiveToolNames.Contains("battle_command") && palette.ActiveToolNames.Contains("end_turn") &&
                !palette.ActiveToolNames.Contains("move_army") && !palette.ActiveToolNames.Contains("research_queue"),
                "Wrong response tools.");
            var spec=TurnToolCatalog.AllSpecs["battle_command"];
            Assert(PlayerReplyScope.Allows(spec,new(){{"battleId","99"}},v) &&
                !PlayerReplyScope.Allows(spec,new(){{"battleId","999"}},v) &&
                !PlayerReplyScope.Allows(TurnToolCatalog.AllSpecs["city_queue"],new(),v),"Reaction changed unrelated entities.");
            v.Military.ActiveBattles[0].EmpirePlayingIndex=2;
            Assert(!PlayerReplyScope.Allows(spec,new(){{"battleId","99"}},v),"Out-of-phase order.");
        });
        Run("Simultaneous battle receipts need the exact new actor and visible target", () =>
        {
            var v=FieldView();var w=FieldView();w.Meta.SandboxFrame++;
            var cmd=new GameActionCommandDto{ActionType="attack_target",
                Parameters=new(){{"attackerArmyGuid","33"},{"targetGuid","500"},{"targetTileIndex","2"}}};
            bool Applied()=>SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1,cmd,new(){Succeeded=true,OrderType="OrderCreateBattle",OrderResponse="Valid",PostOrderResponse="Valid",SubmittedTargetTile=2,SubmittedTargetKind="Army"},v,w).Outcome==OrderOutcomeKind.Applied;
            w.Military.VisibleForeignArmies.Clear();
            Assert(!Applied(),"Loss of sight was treated as victory.");
            var b=TacticalView().Military.ActiveBattles[0];
            w.Military.ActiveBattles.Add(b);
            b.AttackerMainArmyGuid=33;b.DefenderMainArmyGuid=789;
            Assert(!Applied(),"Another target.");
            b.AttackerMainArmyGuid=88;b.DefenderMainArmyGuid=500;
            Assert(!Applied(),"Another actor.");
            b.AttackerMainArmyGuid=33;
            Assert(Applied(),"Matching engagement lost.");
            v.Military.ActiveBattles.Add(b);
            Assert(!Applied(),"Reused previous battle.");
        });
        Run("Turn 213 replay regression keeps a single battlefield coordinate and a non-selectable hidden city", () =>
        {
            var v=TacticalView();
            var b=v.Military.ActiveBattles[0];b.BattleTileIndex=1;b.BattleColumn=1;b.BattleRow=0;
            b.CurrentRound=-1;b.MaximumRoundCount=5;b.BattleState=b.ViewerTurn.BattleState="Unstack";
            b.CanHumanInstantResolve=true;
            BattlefieldVisibility.Project(v);
            Assert(b.CanHumanInstantResolve==true && !EnginePanelInspector.FormatBattleRoundTag(b).Contains("-1") &&
                MandatoryDecisionService.ResolveBattleCoordTag(b,v).Contains("(1,0)") &&
                MandatoryDecisionService.ResolveBattleCoordTag(b,v)==EnginePanelInspector.FormatBattleCoordTag(b,v),
                "First visible unit overrode the battlefield.");
            var siege=new SiegeSummaryDto {ViewerRole="Besieger",BesiegerEmpireIndex=1,BattleGuid=99,TileIndex=-1,Column=-1,Row=-1};
            string row=EnginePanelInspector.FormatSiegeLine(siege,v);
            Assert(!row.Contains("cityId=0") && !row.Contains("(-1,-1)"),"Unselectable sentinel identifier or coordinate.");
        });
        Run("An actual resource unlock overrides names and era tables and may be unavailable", () =>
        {
            var v=FieldView();
            var r=new EmpireResourceStateDto{Name="Strategic07",IsStrategic=true,UnlockInfo="TechnologyDefinition|Technology_Mod_9|"};
            v.Economy.Resources.Add(r);
            v.Technology.AllTechnologies.Add(new(){DefinitionName="Technology_Era6_01",ExactUnlocks=new(){"X (Strategic070)"}});
            var tech=new TechnologyNodeDto{DefinitionName="Technology_Mod_9"};
            v.Technology.AllTechnologies.Add(tech);
            Assert(PlayerUnlockFacts.Extractor(v,"Extension_Base_Strategic07",r)==tech,"Live unlock not used.");
            r.UnlockInfo="";
            Assert(PlayerUnlockFacts.Extractor(v,"Extension_Base_Strategic07",r)==null,"Fabricated extraction technology.");
        });
        Run("Air production distinguishes sites, unavailable aircraft, active spawns and busy formations", () =>
        {
            var v=FieldView();
            v.Technology.AllTechnologies.Add(new(){DefinitionName="Tech_1",IsInQueue=true,State="Available",
                UnlockedConstructibles=new(){"AirUnit_Test"},InvestedScience=4,Cost=10});
            v.Settlements.Add(new(){SettlementGuid=123,Status="City",Name="City",
                UnitSpawnSlots={new(){UnitSpawnType="Air",HasSpawnPoint=true,TileIndex=0}},
                AvailableConstructions={new(){DefinitionName="Extension_Base_Airfield",IsAvailable=true,ValidPlacementTilesTotalCount=0},
                    new(){DefinitionName="AirUnit_Test",IsAvailable=false,FailureFlags="NoAirSpawnPointAvailable"}}});
            var text=EnginePanelInspector.InspectPanel(v,"military","air");
            Assert(text.Contains("Air (0,0)") && text.Contains("Queued 4/10") && text.Contains("no confirmed build site") &&
                text.Contains("Blocked NoAirSpawnPointAvailable"),"Air production collapsed readiness states.");
        });
    }
}
