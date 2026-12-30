using System.Text.Json;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunHandoffRegressionTests(Action<string,Action> Run)
    {
        Run("XS recovery requires an explicit official-only profile and cannot change seat, length or permissions",()=>
        {
            var previous=new ArenaMatchConfig{PlayerSeats=[0,2],MaxTurns=93,RequireManualBattles=true,
                DefaultModelProfile=new(){BaseUrl="https://relay.example.invalid/v1",Model="qwen4-max",ApiKey="****"}};
            var cfg=previous.CreateRedactedClone();
            cfg.DefaultModelProfile=new(){BaseUrl="https://api.deepseek.com",Model="deepseek-flash",
                MaxOutputTokens=393216,ReasoningEffort="max",ApiKey="test"};
            bool Valid()=>TrialReplies.SameControlsForFallback(previous,cfg);
            Assert(!Valid(),"Unrequested fallback.");cfg.ResumeOnOfficialDeepSeek=true;
            Assert(Valid(),"Official fallback with identical player controls was lost.");
            cfg.PlayerSeats=[2,0];Assert(!Valid(),"Switched participants.");cfg.PlayerSeats=[0,2];
            cfg.MaxTurns++;Assert(!Valid(),"New turn allowance.");cfg.MaxTurns--;
            cfg.RequireManualBattles=false;Assert(!Valid(),"Automated battle.");cfg.RequireManualBattles=true;
            cfg.DefaultModelProfile.BaseUrl="https://api.deepseek.com.other";
            Assert(!Valid(),"Wrong endpoint.");
        });

        Run("T92 relay interruption preserves the seat, original turn and quota. Ambiguous calls cannot continue",()=>
        {
            var model=new LlmEndpointProfile{Model="qwen4-max",ReasoningEffort="xhigh",MaxOutputTokens=262144};
            var call=new LlmCallAuditRecord{Round=28,EmpireIndex=0,Turn=92,PhaseKind="Interactive",SubPhaseIndex=1,
                HttpStatusCode=503,RequestedModel=model.Model,ReasoningEffort=model.ReasoningEffort,MaxOutputTokens=model.MaxOutputTokens};
            bool Ok()=>TrialReplies.Recoverable(call,55,model);
            Assert(Ok() && !TrialReplies.Recoverable(call,28,model),"An outage renewed the response budget.");
            call.HttpStatusCode=429;Assert(Ok(),"Rate-limited request was not held.");
            call.HttpStatusCode=403;Assert(!Ok(),"Authorization cannot be retried as a transient outage.");
            call.HttpStatusCode=503;call.CommandCount=1;Assert(!Ok(),"Uncertain command.");
            call.CommandCount=0;call.SseChunkCount=1;Assert(!Ok(),"Partial stream.");
            call.SseChunkCount=0;call.CompletionTokens=1;Assert(!Ok(),"Partial completion.");
            call.CompletionTokens=0;call.PhaseKind="WakeUp";Assert(!Ok(),"Reply phase cannot reopen strategy.");
            call.PhaseKind="Interactive";call.RequestedModel="different";Assert(!Ok(),"Provider switch.");
            var row=new ToolCallAuditLine{Turn=92,EmpireIndex=0,Round=27,ToolName="view_panel",Succeeded=true};
            var pause=new TrialReplies.ProviderPause(0,92,28,[row]);
            Assert(pause.Valid(0,92,55) && !pause.Valid(2,92,55) && !pause.Valid(0,93,55) &&
                !pause.Valid(0,92,28),"Another seat, turn or exhausted budget.");
            row.Round=28;Assert(!pause.Valid(0,92,55),"Last attempt already had a tool call.");
            row.Round=27;row.IsEndTurnGate=true;Assert(!pause.Valid(0,92,55),"A completed round reopened.");
        });
        Run("Current religion choices require a new named entry. Another tenet or tier cannot satisfy the order",()=>
        {
            var a=FieldView();var z=FieldView();z.Meta.SandboxFrame++;
            var cmd=new GameActionCommandDto{ActionType="choose_religious_tenet",Parameters=new(){{"tenetName","Choice"}}};
            var ticket=new GameActionResultDto{Succeeded=true,OrderType="OrderCreateFirstReligion"};
            a.Religion.StateReligionIndex=-1;a.Religion.CanCreateFirstReligion=true;
            a.Religion.Tenets.Add(new(){DefinitionName="Choice",TierIndex=0,IsAvailable=true});
            z.Religion.StateReligionIndex=5;
            var r=new ReligionSummaryDto{ReligionIndex=5,LeaderEmpireIndex=1,AdoptedTenetNames={"Other"}};
            z.Religion.KnownReligions.Add(r);
            bool Applied()=>SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1,cmd,ticket,a,z).Outcome==OrderOutcomeKind.Applied;
            Assert(!Applied(),"Another empire's newly founded religion.");
            r.AdoptedTenetNames.Add("Choice");Assert(Applied(),"Founding not recognized.");
            a.Religion.StateReligionIndex=5;
            a.Religion.KnownReligions.Add(new(){ReligionIndex=5,LeaderEmpireIndex=1,Tier=0});
            ticket.OrderType="OrderChooseNextTenet";r.Tier=1;a.Religion.Tenets[0].TierIndex=1;
            Assert(Applied(),"New tenet lost.");
            r.AdoptedTenetNames.Remove("Choice");Assert(!Applied(),"Tier change alone.");
            a.Religion.KnownReligions[0].AdoptedTenetNames.Add("Choice");
            r.AdoptedTenetNames.Add("Choice");Assert(!Applied(),"Old choice counted twice.");
        });
        Run("Map and queue use loaded placement and visibility rules. No synthetic yield or score",()=>
        {
            var v=FieldView();var s=new SettlementCompleteState{SettlementGuid=99,Status="City",MainTerritoryIndex=9,AttachedTerritoryIndices={10}};
            var map=v.Map.ExploredHexTiles.ToDictionary(t=>t.TileIndex);
            foreach(var h in map.Values)h.TerritoryIndex=10;
            var c=new AvailableConstructionDto{DefinitionName="Extension_Base_Military",Category="District",
                IsPositionable=true,VisibilityConstraint="Any",VisibilityStatus="Visible",Unicity="OnePerTerritory",
                AllowsBoroughExtension=true};
            c.ValidPlacementTiles.Add(new(){TileIndex=3,Column=3,TerritoryIndex=10});
            c.ValidPlacementTiles.Add(new(){TileIndex=2,Column=2,TerritoryIndex=10});
            s.AvailableConstructions.Add(c);
            s.Districts.Add(new(){TileIndex=1,Column=1,DefinitionName=c.DefinitionName,Unicity=c.Unicity});
            int Count()=>LiveMapDatabase.ResolvePureEngineValidPlacementOptions(s,c,new(),map,12).Count;
            Assert(Count()==0 && HumanTooltipCalculator.OnePerTerritory(c),"Native unicity ignored.");
            c.Unicity="Any";
            Assert(Count()==2 && !HumanTooltipCalculator.LiveVision(c),"Garrison name overrode live policy.");
            c.VisibilityConstraint="True";
            Assert(Count()==1 && HumanTooltipCalculator.LiveVision(c),"Current sight restriction ignored.");
            c.DefinitionName="Extension_Era6_Test";c.IsPositionable=false;
            Assert(!EnginePanelInspector.RequiresMapHex(c) && !HumanTooltipCalculator.OnePerTerritory(c),"Name-based classification.");
            c.IsPositionable=true;
            Assert(EnginePanelInspector.RequiresMapHex(c) && HumanTooltipCalculator.Rules(c).Contains("AllowsBoroughExtension=True"),
                "Lost active rule.");
            List<PlacementTooltipPreview> Tiles()=>HumanTooltipCalculator.RankDistrictPlacementTiles(s,c,map,12,10,false);
            Assert(Tiles().Count==0,"Synthetic tile values were produced.");
            c.ValidPlacementTiles[1].HasExactEngineBreakdown=true;
            c.ValidPlacementTiles[1].OverallFims=new(){Food=2.25f,Stability=-3.5f};
            var r=Tiles().Single();
            Assert(r.NetFood==2.25f && r.StabilityDelta==-3.5f && r.CompositeScore==null && r.ResultingStabilityTarget==null,
                "Placement score manufactured.");
        });
        Run("City inspectors preserve owned explored sites and observed zero but drop foreign sites",()=>
        {
            var v=TacticalView();
            var s=new SettlementCompleteState{SettlementGuid=8,Name="Lab",Status="City",Population=6,HasAirport=true,
                RaiseReservistAction=new(){PopulationCost=7,IsAvailable=true},FoundationTurn=12,OwnDistrictsTotalCount=3};
            v.Settlements.Add(s);
            v.Map.ExploredTerritories.Add(new(){TerritoryIndex=14,SettlementGuid=8,OwnerEmpireIndex=1});
            foreach(var h in v.Map.ExploredHexTiles)h.TerritoryIndex=14;
            for(int i=1;i<4;i++)
                s.Districts.Add(new(){TileIndex=i,Column=i,DistrictType="Extension",DefinitionName="TestSite"+i,
                    HealthRatio=i==1?.697f:1f,RansackHealthRatio=1,PublicOrderNet=i==1?0:null,PollutionNet=i==1?-2:null});
            string Read(string id)=>EnginePanelInspector.InspectPanel(v,"cities",id);
            string panel=Read("8:sites");
            Assert(panel.Contains("TestSite1") && panel.Contains("TestSite2") && panel.Contains("69.7%") &&
                panel.Contains("order=0") && panel.Contains("order=?") && panel.Contains("pollution=-2") &&
                panel.Contains("TestSite3") && !Read("unknown:sites").Contains("TestSite1"),
                "Unknown, hidden and damaged districts conflated.");
            Assert(!Read("8:damage").Contains("TestSite2") && Read("8:damage").Contains("TestSite1"),
                "Unchanged site listed as damaged.");
            v.Map.ExploredTerritories.Last().OwnerEmpireIndex=2;
            Assert(!Read("8:sites").Contains("TestSite1"),"Foreign site leaked.");
            Assert(!Read("8:actions").Contains("militarist_raise_militia"),"Ability offered to another affinity.");
            v.EraAndCulture.AffinityOrientation="Militarist";
            Assert(Read("8:actions").Contains("insufficient population") && Read("8:actions").Contains("7 Population"),
                "City-specific cost not reported.");
            s.CityFlags="Captured";
            Assert(!Read("8:actions").Contains("militarist_raise_militia"),"Order suggested in a captured city.");
        });
        Run("T300 an already released late reply expires only on T301 of the same live seat",()=>
        {
            var a=TacticalView();var z=TacticalView();z.Meta.Turn++;z.Meta.SandboxFrame++;
            bool Valid()=>PlayerViewBoundary.NextTurnAfterReady(a,z,1,127,true);
            Assert(Valid() && !PlayerViewBoundary.SameFrameScope(a,z),"Next-turn view treated as a normal refresh.");
            Assert(!PlayerViewBoundary.NextTurnAfterReady(a,z,1,127,false),"Allowed expiry before barrier release.");
            z.Meta.EmpireIndex=2;Assert(!Valid(),"Different seat.");z.Meta.EmpireIndex=1;
            z.Meta.Turn++;Assert(!Valid(),"Skipped a turn.");z.Meta.Turn-=2;Assert(!Valid(),"Same turn.");z.Meta.Turn++;
            z.Meta.LoadId="other";Assert(!Valid(),"Different load.");z.Meta.LoadId=a.Meta.LoadId;
            z.Meta.GameId="other";Assert(!Valid(),"Different game.");z.Meta.GameId=a.Meta.GameId;
            z.Meta.WorldWrap=!z.Meta.WorldWrap;Assert(!Valid(),"Different topology.");z.Meta.WorldWrap=a.Meta.WorldWrap;
            z.Meta.SandboxFrame--;Assert(!Valid(),"Old frame.");z.Meta.SandboxFrame++;
            z.Map.HexTilesIncluded=false;Assert(!Valid(),"Compact view.");
        });
        Run("T300 wonder placement verifies its exact new site and checks any engine-added funding row",()=>
        {
            var a=FieldView();var z=FieldView();z.Meta.SandboxFrame++;
            const string name="Extension_ArtificialWonder_Era4_SaintBasilsCathedral";
            const string row="Extension_ArtificialWonderParticipation_Era4_SaintBasilsCathedral";
            foreach(var v in new[]{a,z})
            {
                v.Map.HexTilesIncluded=true;
                v.Map.ExploredHexTiles.Single(h=>h.TileIndex==1).TerritoryIndex=3;
                v.Map.ExploredTerritories=[new(){TerritoryIndex=3,OwnerEmpireIndex=1,SettlementGuid=4409}];
                v.Settlements.Add(new(){SettlementGuid=4409,Status="City",AttachedTerritoryIndices=[3],
                    ConstructionQueue={new(){DefinitionName="Repeatable_PublicOrder",TargetTileIndex=-1,ConstructionId=2729,QueueIndex=0}}});
                v.WondersAndProjects.ArtificialWonders.Add(new(){DefinitionName=name,ParticipationDefinitionName=row,
                    Status="Claimed",ClaimedByEmpireIndex=1,BuiltTileIndex=-1});
            }
            var b=z.WondersAndProjects.ArtificialWonders.Single();
            b.Status="InConstruction";b.IsInConstruction=true;b.BuiltTileIndex=1;b.Column=1;b.Row=0;b.PlacementSettlementGuid=4409;
            var work=new EmpireWideConstructionDto{DefinitionName=name,ParticipationDefinitionName=row,
                IsAllocated=true,Status="InConstruction",EmpireIndex=1,TileIndex=1};
            z.WondersAndProjects.EmpireWideConstructions.Add(work);
            var queue=z.Settlements.Single().ConstructionQueue;
            var cmd=new GameActionCommandDto{ActionType="start_empire_wide_construction",Parameters=new(){
                {"constructibleName",name},{"settlementGuid","4409"},{"tileIndex","1"}}};
            bool Match()=>EditableQueueToolHandler.MatchesQueueEdit(a,z,[cmd],false);
            Assert(Match(),"A verified site is sufficient when the engine adds no participation.");
            work.ParticipatingSettlementGuids.Add(4409);
            queue[0].QueueIndex=1;
            queue.Add(new(){ConstructionId=2846,DefinitionName=row,TargetTileIndex=-1,QueueIndex=0});
            Assert(Match(),"Missing head insertion of the participation row.");
            work.TileIndex=2;Assert(!Match(),"Other tile.");work.TileIndex=1;
            work.EmpireIndex=2;Assert(!Match(),"Other faction.");work.EmpireIndex=1;
            b.PlacementSettlementGuid=50;Assert(!Match(),"Other city.");b.PlacementSettlementGuid=4409;
            queue[0].ConstructionId=20;Assert(!Match(),"Concurrent queue modification.");queue[0].ConstructionId=2729;
            queue[1].DefinitionName="other";Assert(!Match(),"Other project.");queue[1].DefinitionName=row;
            work.ParticipatingSettlementGuids.Clear();Assert(!Match(),"No backing by this city.");
        });
        Run("Player instructions use this save's rules, live tool quotas and tactical selectors",()=>
        {
            var v=TacticalView();
            v.Meta.EndGame=new();
            Assert(LlmResponseParser.PlayerRules(v)==null,"Missing rules were fabricated.");
            var end=v.Meta.EndGame;
            end.DefinitionName="EndGameDefinition_LastHumanStanding";
            Assert(LlmResponseParser.PlayerRules(v)==end.DefinitionName,"Fallback missing.");
            end.ActiveDefinitionName="EndGameDefinition_TurnLimit";
            string prompt=LlmResponseParser.BuildToolCallingSystemPrompt(1,"Example",0,4,LlmResponseParser.PlayerRules(v));
            int calls=TurnToolCatalog.AllSpecs["read_manual"].MaxCallsPerTurn;
            Assert(!prompt.Contains("Last Human Standing") && prompt.Contains($"max {calls}/turn") &&
                prompt.Contains("battle:<battleId>:targets") && prompt.Contains("battle:<battleId>:roster"),
                "Loaded match instructions stale.");
        });
        Run("A final blocked end can use mandatory replies, never a second strategic budget",()=>
        {
            var c=new ArenaMatchConfig{PlayerRoundsPerTurn=32,RequireModelDecisions=true};
            var r=new EmpireTurnSessionResult{TotalRounds=32,PromptTokens=100,FinalEndBlockedByLiveDecision=true};
            bool Reply()=>ArenaMatchRunner.CanFinishInReplyPhase(c,r);
            Assert(Reply(),"Live pending end ignored.");
            r.CalledEndTurnCleanly=true;Assert(!Reply(),"An accepted end was retried.");r.CalledEndTurnCleanly=false;
            r.ProviderFailed=true;Assert(!Reply(),"A provider failure became an order.");r.ProviderFailed=false;
            r.TotalRounds=30;Assert(!Reply(),"Added ordinary turn rounds.");r.TotalRounds=32;
            c.MaxSubPhasesPerTurn=1;Assert(!Reply(),"Disabled reply phase reopened.");
            var gate=new ToolCallAuditLine{ToolName="end_turn",Round=32,IsEndTurnGate=true,ErrorCode="MandatoryDecisionsPending",
                GateBlockingCategories={"ActiveBattle:32714"}};
            Assert(TrialReplies.IsPendingEnd(gate,32),"Battle gate unrecognized.");
            gate.GateBlockingCategories.Add("UnassignedUnits:7");
            Assert(!TrialReplies.IsPendingEnd(gate,32),"Soft gate resumed as combat.");
            gate.GateBlockingCategories.Clear();gate.ErrorCode="SnapshotUnavailable";
            Assert(!TrialReplies.IsPendingEnd(gate,32),"Unverified view renewed a turn.");
        });
        Run("The next acting side can appear during the last barrier pass without renewing its budget",()=>
        {
            bool Retry(int spent,int limit,bool allowed,string sig,string? tried,int prev) =>
                ArenaMatchRunner.MayRecheckLateInput(spent,limit,allowed,sig,tried,prev);
            Assert(Retry(1,20,true,"E2 round 2",null,-1),"A newly acting side was stranded.");
            Assert(!Retry(1,20,true,"E2 round 2","E2 round 2",-1),"Repeated the same request.");
            Assert(!Retry(1,20,true,"E2 round 2",null,1),"Polled without progress.");
            Assert(!Retry(20,20,true,"E2 round 2",null,19),"Reopened expired budget.");
            Assert(!Retry(5,20,false,"E2 round 2",null,4),"Regular budget extended.");
        });
        Run("Trial replies require the same held players, manual controls, result reservation and session",()=>
        {
            string id=Guid.NewGuid().ToString("N");
            var c=new ArenaMatchConfig{MaxTurns=273,PlayerSeats=new[]{0,3},RequireManualBattles=true};
            var g=new GameOverviewDto{GameId="a",LoadId="b",IsInGame=true,SandboxFrame=50,Turn=273,
                NumberOfMajorEmpires=4,CurrentSandboxState="SandboxState_TurnMain",Spectator=new(){AllAiAutoPlay=true},
                Session=new(){PreparationId=id,PreparationState="Held",PreparationTurn=273,PreparationStopTurn=274}};
            var barrier=new TurnBarrierStatusDto{BarrierEnabled=true,Turn=273,GameId="a",LoadId="b",SandboxFrame=50,Config=new(){Enabled=true,EnableTacticalBattles=true,
                HoldTurnUntilLlmReady=true,SuppressNativeAiBrainOnLlmEmpires=true,
                RequireManualBattles=true,AutoDelegateActiveBattlesOnEndTurn=false,LlmControlledEmpireIndices={0,3}}};
            for(int i=0;i<4;i++)
            {
                bool pc=i==0||i==3;
                g.MajorEmpires.Add(new(){EmpireIndex=i,IsAlive=true,IsReady=!pc});
                barrier.Empires.Add(new(){EmpireIndex=i,IsAlive=true,IsLlmControlled=pc,IsEngineReady=!pc});
            }
            var blocked=new TrialReplies(273,new[]{0,3},new[]{0},0,0,0,"a","b",id,273,274,42);
            bool Matches()=>blocked.Matches(g,barrier,c);
            Assert(Matches(),"Native empires may have finished their turn.");
            var living=blocked with {Seats=[0]};
            g.MajorEmpires[3].IsAlive=false;
            Assert(!living.Matches(g,barrier,c) && !ArenaMatchRunner.ConfirmedElimination(g,barrier,273,3),"One death signal bypassed a living seat.");
            barrier.Empires[3].IsAlive=false;
            Assert(living.Matches(g,barrier,c) && ArenaMatchRunner.ConfirmedElimination(g,barrier,273,3) &&
                !(living with {Pending=[3]}).Matches(g,barrier,c) && !Matches(),"Eliminated seat called or survivors blocked.");
            c.PlayerSeats=[0];Assert(!living.Matches(g,barrier,c),"Original controllers changed.");c.PlayerSeats=[0,3];
            barrier.LoadId="copy";Assert(!living.Matches(g,barrier,c) && !ArenaMatchRunner.ConfirmedElimination(g,barrier,273,3),"Other load.");barrier.LoadId="b";
            barrier.SandboxFrame=49;Assert(!living.Matches(g,barrier,c) && !ArenaMatchRunner.ConfirmedElimination(g,barrier,273,3),"Stale barrier.");
            barrier.SandboxFrame=50;g.MajorEmpires[3].IsAlive=true;barrier.Empires[3].IsAlive=true;
            var outage=blocked with {Pending=[],Interrupted=new(){{0,new(0,273,1,[])}}};
            Assert(outage.Matches(g,barrier,c) && !(outage with {Pending=[0]}).Matches(g,barrier,c) &&
                !(outage with {Waves=1}).Matches(g,barrier,c),"Provider recovery restored another phase.");
            var continued=blocked with {Waves=1,Pending=Array.Empty<int>()};
            Assert(continued.Matches(g,barrier,c) && !(continued with {Waves=0}).Matches(g,barrier,c) &&
                !(continued with {Waves=ArenaMatchRunner.ReplyAllowance(c)}).Matches(g,barrier,c) &&
                !(blocked with {Waves=1}).Matches(g,barrier,c),"Lost, invented or overlapping phase allowance.");
            g.LoadId="later";Assert(!Matches(),"Different load.");g.LoadId="b";
            barrier.Empires[0].HasSubmittedEndTurnForCurrentTurn=true;Assert(!Matches(),"Released empire.");
            barrier.Empires[0].HasSubmittedEndTurnForCurrentTurn=false;
            barrier.Config.RequireManualBattles=false;Assert(!Matches(),"Manual control changed.");
            barrier.Config.RequireManualBattles=true;g.Session.PreparationResultHeld=true;Assert(!Matches(),"Result resumed.");
        });
        Run("Identical snapshots of transitional combat cannot satisfy a scenario fingerprint",()=>
        {
            var v=TacticalView();
            var group=new Dictionary<int,EmpireCompleteHumanView>{{1,v}};
            var battle=v.Military.ActiveBattles.Single();
            Assert(!ScenarioRunner.InAutomaticBattlePhase(group),"Own round stalled.");
            battle.BattleState="ContenderRoundAcknowledge";
            Assert(ScenarioRunner.InAutomaticBattlePhase(group),"Repeated acknowledgement reported as stable.");
            battle.BattleState="ContenderRound";battle.EmpirePlayingIndex=9;
            Assert(ScenarioRunner.InAutomaticBattlePhase(group),"Native minor AI action counted as player handoff.");
            battle.BattleState="WaitingSandboxTurnBegin";
            Assert(!ScenarioRunner.InAutomaticBattlePhase(group),"A world turn was required to advance a held turn.");
            battle.BattleState="DeploymentAcknowledge";battle.ViewerTurn=null;
            Assert(!ScenarioRunner.InAutomaticBattlePhase(group),"Observer incorrectly blocks handoff.");
        });
        Run("Phase-specific tool schemas distinguish a pending battle transition from a result",()=>
        {
            var v=TacticalView();
            var b=v.Military.ActiveBattles.Single();
            b.ViewerTurn.RequireManualBattles=true;
            string Schema()
            {
                var p=TurnToolCatalog.EvaluateDynamicPalette(v,new HashSet<string>());
                EmpireTurnToolSession.OnlyManualBattleInput(p);
                EmpireTurnToolSession.CurrentCombatInput(p,v,false);
                var index=p.ActiveToolNames.IndexOf("battle_command");
                return index<0 ? "" : JsonSerializer.Serialize(p.OpenAiTools[index]);
            }
            string live=Schema();
            bool Allowed(string id,string action)=>EmpireTurnToolSession.CombatInputAllowed("battle_command",
                new(){{"battleId",id},{"action",action}},v);
            Assert(Allowed("99","end_round") && !Allowed("90","end_round") && !Allowed("99","ack") &&
                !Allowed("99","stop_waiting_third_party"),"Wrong participant action.");
            Assert(live.Contains("end_round") && live.Contains("\"99\"") && !live.Contains("\"ack\"") &&
                !live.Contains("end_deployment"),"Actions from other phases offered.");
            b.BattleState=b.ViewerTurn.BattleState="ContenderRoundAcknowledge";
            Assert(Schema()=="" && BattleActionPolicy.IsAutomaticAcknowledgement(b.BattleState),
                "Engine transition confused with player acknowledgement.");
            b.BattleState=b.ViewerTurn.BattleState="Result";b.IsFinished=true;b.ViewerTurn.HasAcknowledgedPhase=false;b.ViewerTurn.CanAcknowledgeResultNow=true;
            Assert(Allowed("99","ack") && !Allowed("99","end_round"),"A stale action crossed a phase boundary.");
            Assert(Schema().Contains("\"ack\"") && !BattleActionPolicy.IsAutomaticAcknowledgement(b.BattleState),"Result dismissal lost.");
        });
        Run("Discard is limited to the current local all-AI preparation and its lifetime",()=>
        {
            string id=Guid.NewGuid().ToString("N");
            var live=new SessionStatusDto {SandboxStarted=true,RuntimeState="RuntimeState_InGame",Turn=301,
                PreparationTurn=300,PreparationId=id,PreparationState="Held"};
            bool Valid()=>MenuExitPolicy.CanDiscard(live,id,true,true);
            Assert(Valid() && !MenuExitPolicy.CanDiscard(live,id,false,true) &&
                !MenuExitPolicy.CanDiscard(live,id,true,false) && !MenuExitPolicy.CanDiscard(live,Guid.NewGuid().ToString("N"),true,true),
                "Unsafe operator discard.");
            live.LoadingScreenVisible=true;Assert(!Valid(),"Discard during load.");
            live.LoadingScreenVisible=false;live.PreparationState="Released";Assert(!Valid(),"Released session discarded.");
        });
        Run("Participant cursor failures omit all evidence of unseen blockers or an unverified selection",()=>
        {
            var v=TacticalView();
            var q=TacticalRules.Select(v,99,88,2,"inspect");
            var error=new BattleCellResult {Selection=q,SandboxFrame=v.Meta.SandboxFrame,ActorRestriction="NeedToMoveFirst"};
            string Hint()=>TacticalRules.ExplainRestriction(v,q,error);
            Assert(Hint().Contains("separate movement"),"Visible action feedback missing.");
            error.ActorRestriction="BlockedByNeighbour";Assert(Hint()=="","Hidden neighbour revealed.");
            error.ActorRestriction="TooFar";v.Military.ActiveBattles[0].Report.Units.Last().IsVisibleToViewer=false;
            Assert(Hint()=="","Hidden target status leaked.");
        });
        Run("A held report can start only that exact game, turn, and preparation with explicit player options",()=>
        {
            string id=Guid.NewGuid().ToString("N");
            var plan=new ScenarioPlan{SeatCount=4,SourceTitle="Start",SourceTurn=300,TargetTurn=300,Players=new(){Seats=[0,2],Turns=2}};
            plan.Validate();
            var doc=JsonSerializer.SerializeToElement(new{Schema=2,FingerprintVersion=OpeningDecisions.Version,PreparationId=id,Plan=plan,GameId="A",LoadId="B",
                ConditionsMet=true,Failures=Array.Empty<string>(),Turn=300,Fingerprint=new string('7',64)});
            var report=PreparedBranch.FromReport(doc);
            var game=new GameOverviewDto{Turn=300,IsInGame=true,GameId="A",LoadId="B",CurrentSandboxState="SandboxState_TurnMain",
                EndGameStatus="NotEnded",Spectator=new(){AllAiAutoPlay=true},
                Session=new(){PreparationId=id,PreparationTurn=300,PreparationState="Held"}};
            Assert(report.Matches(game),"Valid held report not matched.");
            var modules=new BridgeModulesDto { Bridge=Guid.NewGuid().ToString("N"), Simulation=Guid.NewGuid().ToString("N"),
                Contracts=typeof(GameOverviewDto).Assembly.ManifestModule.ModuleVersionId.ToString("N") };
            bool Allowed(PreparedBranch candidate)
            {
                try { candidate.RequireBuild(modules);return true; } catch(InvalidDataException){ return false; }
            }
            var build=TrialBuild.Require(modules);
            Assert(!Allowed(report) && Allowed(report with {Build=build}) &&
                !Allowed(report with {Build=build with {Client=Guid.NewGuid().ToString("N")}}) &&
                !Allowed(report with {Build=build with {Host=Guid.NewGuid().ToString("N")}}) &&
                !Allowed(report with {Build=build with {ManualsSha256=new string('A',64)}}),"Handoff not pinned to current binaries and manuals.");
            var old=JsonSerializer.Deserialize<TrialBuild>(JsonSerializer.Serialize(build))!;
            modules.Bridge=Guid.NewGuid().ToString("N");
            Assert(!Allowed(report with {Build=old}), "A different plugin build was accepted.");
            game.LoadId="C";Assert(!report.Matches(game),"Same source reloaded.");
            game.LoadId="B";game.Turn++;Assert(!report.Matches(game),"Previous turn accepted.");
            foreach (int[] seats in new[]{Array.Empty<int>(),new[]{2,2},new[]{-1},new[]{4}})
            {
                plan.Players.Seats=seats;
                try {plan.Validate();throw new Exception("Invalid player list.");} catch (InvalidDataException){}
            }
        });
        Run("Experiment balances accept signed thousandths within the native fixed point range only",()=>
        {
            Assert(ExperimentFiles.ValidStock(-16488.629m,1000) && ExperimentFiles.ValidStock(136939.92m,1000) &&
                ExperimentFiles.ValidStock(0m,1000) && !ExperimentFiles.ValidStock(0.0009m,1000) &&
                !ExperimentFiles.ValidStock(-2147484m,1000) && !ExperimentFiles.ValidStock(2147484m,1000),"Balance range.");
            Assert(ExperimentFiles.ValidStock(0.0009m,10000) && !ExperimentFiles.ValidStock(0.0009m,0),
                "Scenario validation must use the game's reported scale.");
            var p=new ScenarioPlan{SeatCount=4,SourceTitle="Start",SourceTurn=127,TargetTurn=127,
                Stocks={new(){Seat=0,Money=-16488.629m,Influence=136939.92m}},
                Require={new(){Seat=0,ExactMoney=-16488.629m}}};
            p.Validate();
            var group=Enumerable.Range(0,4).ToDictionary(i=>i,FieldView);
            group[0].Economy.MoneyStock=-16488.629f;group[0].Economy.InfluenceStock=136939.92f;
            Assert(!p.Check(group).Any(),"Player stock check lost precision.");
        });
        Run("Turn telemetry distinguishes action effects, the following world turn and the end screen",()=>
        {
            GameOverviewDto Read(int t,int f,int armies)=>new(){GameId="a",LoadId="b",IsInGame=true,
                CurrentSandboxState="SandboxState_TurnMain",EndGameStatus="NotEnded",SandboxFrame=f,Turn=t,
                MajorEmpires={new(){EmpireIndex=2,ArmyCount=armies}}};
            var start=Read(300,1,11);var last=Read(300,5,2);var after=Read(301,9,3);
            Assert(TurnObservation.Capture(start,last,false)!.Empires[0].ArmyCount==2 &&
                TurnObservation.Capture(start,after,true)!.Empires[0].ArmyCount==3,"Stale overview used.");
            try {TurnObservation.Capture(start,last,true);throw new Exception("No transition.");}
            catch(InvalidDataException){}
            last.EndGameStatus="EndGame";
            Assert(TurnObservation.Capture(start,last,true)!.Turn==300,"Final clock lost.");
            after.LoadId="elsewhere";
            try {TurnObservation.Capture(start,after,true);throw new Exception("Cross-session metric.");}
            catch(InvalidDataException){}
        });
        Run("Handoff accepts typed costs and orders but never schedules era resolution on the handoff turn",()=>
        {
            var options=ScenarioPlan.Options;
            var plan=JsonSerializer.Deserialize<ScenarioPlan>("""
              {"SourceTitle":"Baseline","SourceTurn":18,"TargetTurn":18,"SeatCount":4,
               "Stocks":[{"Seat":0,"Money":500}],
               "AtHandoff":[{"Seat":0,"Tool":"trade_buy","Args":{"op":"buy","empireId":2,"resource":"Strategic01","count":2}},
                            {"Seat":0,"Tool":"city_queue","Args":{"cityId":"3","op":"add","items":[{"item":"example"}]}}],
               "Require":[{"Seat":0,"ExactMoney":427.5,"ExactAccess":{"Strategic01":2}}]}
              """,options)!;
            plan.Validate();
            var steps=plan.AtHandoff;
            Assert(steps[0].Args["count"]=="2" && steps[1].Args["items"].Contains("example"),"Argument conversion.");
            var again=JsonSerializer.Deserialize<ScenarioPlan>(JsonSerializer.Serialize(plan,options),options)!;
            again.Validate();
            var players=Enumerable.Range(0,4).ToDictionary(i=>i,FieldView);
            foreach(var v in players.Values)v.Meta.Turn=18;
            var e=players[0].Economy;
            e.MoneyStock=500;
            Assert(!plan.Check(players,true).Any() && plan.Check(players).Count()==2,"Pre- and post-order balances conflated.");
            e.MoneyStock=427.5f;
            e.Resources.Add(new(){Name="Strategic01",TotalAccessCount=2,IsDiscovered=true,HasAppeared=true});
            Assert(!plan.Check(players).Any() && plan.Check(players,true).Count()==1,"Final license missing.");
            steps.Add(new(){Seat=0,Tool="advance_era",Args=new(){{"culture","example"}}});
            try { plan.Validate();throw new Exception("Late era choice."); }catch (InvalidDataException){}
        });
        Run("Opening engagements must be participant inputs on visible coordinates at the target turn",()=>
        {
            var order=new PreparationOrder{Seat=1,Tool="attack",Args=new(){{"armyId","22"},{"x","0"},{"y","1"},{"targetId","5555"},{"mode","direct"},{"useInstantResolve","false"}}};
            Assert(order.IsValid(4,100) && !order.IsValid(4),"A permitted opening was not scoped to its turn.");
            order.Args.Remove("targetId");
            Assert(!order.IsValid(4,100),"Unbound ID accepted.");
            order.Args["targetId"]="5555";order.Turn=99;
            Assert(!order.IsValid(4,100),"Wrong open turn.");
            foreach (string text in new[]{"{\"a\":1,\"a\":2}","{\"a\":null}","{\"x\":{}}","{\"x\":[4]}"})
                try
                {
                    JsonSerializer.Deserialize<PreparationOrder>("{\"Args\":"+text+"}",ScenarioPlan.Options);
                    throw new Exception("Malformed input accepted.");
                }
                catch(JsonException){}
        });
        Run("Starting conditions cover current tactical role, completed science, active civic and queued technology",()=>
        {
            var players=Enumerable.Range(0,4).ToDictionary(i=>i,TacticalView);
            var v=players[1];
            var p=new ScenarioPlan {SeatCount=4,SourceTitle="Initial",SourceTurn=127,TargetTurn=127,
                Require={new(){Seat=1,BattlePhase="ContenderRound",BattleRound=1,ActingInBattle=true,
                    ActiveCivicChoices=["LawA"],QueuedTechnologies=["TechA"],CompletedTechnologies=["TechB"]}}};
            p.Validate();
            Assert(p.Check(players).Count()==3,"Missing checks.");
            v.Technology.Queue.Add(new(){DefinitionName="TechA"});
            v.Technology.AllTechnologies.Add(new(){DefinitionName="TechB",State="Completed"});
            v.CultureAndCivics.Civics.Add(new(){DefinitionName="Law",ActiveChoiceName="LawA"});
            Assert(!p.Check(players).Any(),"Real conditions rejected.");
            v.Military.ActiveBattles[0].EmpirePlayingIndex=2;
            Assert(p.Check(players).Single().Contains("tactical input"),"Other actor matched.");
        });
        Run("Scenario comparisons include aircraft state, active queue, licenses and seen combat, independent of capture frame",()=>
        {
            var a=Enumerable.Range(0,4).ToDictionary(i=>i,FieldView);
            var v=a[2];string Initial()=>ScenarioPlan.Fingerprint(a);
            string start=Initial();v.Meta.SandboxFrame+=5;v.Meta.LoadId="new";
            Assert(Initial()==start,"Simulation frame included.");
            foreach (var edit in new Action[]{()=>v.Military.OwnSquadrons[0].Units[0].MovementRatio=0,
                ()=>v.Settlements.Add(new(){SettlementGuid=3}),()=>v.Settlements[0].ConstructionQueue.Add(new(){DefinitionName="A"}),
                ()=>v.Diplomacy.MajorRelations.Add(new(){OtherEmpireIndex=0,ExternalTrade=new(){Offers={new(){ResourceType="Test",PurchasedCount=1}}}}),
                ()=>v.Diplomacy.MajorRelations[0].ExternalTrade.Offers[0].PurchasedCount++,
                ()=>v.Technology.Queue.Add(new(){DefinitionName="Test"})})
            { edit();string next=Initial();Assert(next!=start,"Changed starting state ignored.");start=next; }
        });
        Run("Manual combat removes delegation and instant options without changing any other player's catalog",()=>
        {
            var v=TacticalView();
            var b=v.Military.ActiveBattles[0];b.BattleState=b.ViewerTurn.BattleState="Confirmation";
            b.CanHumanInstantResolve=true;b.AttackerConfirmationReady=false;b.ViewerTurn.CanConfirmNow=true;
            b.ViewerTurn.CanRequestInstantResolveNow=true;b.ViewerTurn.OwnContenderVerified=true;b.ViewerTurn.CanSetAiControlNow=true;
            string Schema(DynamicToolPaletteSnapshot p)=>JsonSerializer.Serialize(p.OpenAiTools[p.ActiveToolNames.IndexOf("battle_command")]);
            var normal=TurnToolCatalog.EvaluateDynamicPalette(v,new HashSet<string>());
            var manual=TurnToolCatalog.EvaluateDynamicPalette(v,new HashSet<string>());
            EmpireTurnToolSession.OnlyManualBattleInput(manual);
            Assert(!Schema(manual).Contains("\"instant\"") && Schema(manual).Contains("\"enum\":[false]") &&
                Schema(normal).Contains("\"instant\"") && Schema(normal).Contains("\"ai\""),"Shared catalog was edited.");
            b.ViewerTurn.RequireManualBattles=true;
            var actions=BattleActionPolicy.Evaluate(b,1,true).AllowedBattleCommands;
            Assert(actions.Contains("confirm") && !actions.Contains("ai") && !actions.Contains("instant"),"Presentation and dispatch disagree.");
        });
        Run("A failed experiment is recorded without credentials and cannot serve as an approved handoff",()=>
        {
            var id=Guid.NewGuid().ToString("N");
            string file=Path.Combine(Path.GetTempPath(),id+".operator.json");
            var p=new ScenarioPlan{SeatCount=4,SourceTitle="Start",SourceTurn=110,TargetTurn=111};
            try
            {
                ScenarioRunner.SaveFailure(file,id,p,DateTimeOffset.UtcNow,"OpeningOrders",new InvalidDataException("private message"));
                string text=File.ReadAllText(file);
                using var doc=JsonDocument.Parse(text);
                var root=doc.RootElement;
                Assert(root.GetProperty("ModelCalls").GetInt32()==0 && root.GetProperty("FailedStage").GetString()=="OpeningOrders" &&
                    !root.GetProperty("ConditionsMet").GetBoolean() && !text.Contains("private message"),"Failure record missing or unsafe.");
                try {PreparedBranch.FromReport(root); throw new Exception("Failed record accepted.");}catch(InvalidDataException){}
                ScenarioRunner.SaveFailure(file,id,p,DateTimeOffset.UtcNow,"Other",new TimeoutException());
                Assert(File.ReadAllText(file)==text,"An existing report was replaced.");
            }
            finally{if(File.Exists(file))File.Delete(file);}
        });
        Run("Only fully written frames are published, stale attempts never replace an existing observation",()=>
        {
            string root=Path.Combine(Path.GetTempPath(),Guid.NewGuid().ToString("N"));
            try
            {
                var players=new Dictionary<int,EmpireCompleteHumanView>{{0,FieldView(0)},{1,FieldView(1)}};
                byte[] note=System.Text.Encoding.UTF8.GetBytes("{\"Turn\":273}");
                OpeningArchive.PublishFiles(root,273,players,"observation.json",note);
                string dest=OpeningArchive.Target(root,273);
                Assert(Directory.GetDirectories(Path.Combine(root,"turns")).SequenceEqual([dest]),"Archive contains pending frames.");
                Assert(File.Exists(Path.Combine(dest,"empire_1","human_view.json.gz")),"Second seat missing.");
                try {OpeningArchive.PublishFiles(root,273,players,"observation.json",[1]);throw new Exception("Duplicate frame accepted.");}
                catch(IOException){}
                Assert(File.ReadAllBytes(Path.Combine(dest,"observation.json")).SequenceEqual(note),"Existing observation replaced.");
                OpeningArchive.PublishFiles(root,273,players,"observation.json",note,388);
                Assert(Directory.GetDirectories(Path.Combine(root,"phases")).Length==1 &&
                    !Directory.EnumerateFileSystemEntries(Path.Combine(root,".incoming")).Any(),"Partial data published.");
            }
            finally{if(Directory.Exists(root))Directory.Delete(root,true);}
        });
        Run("Scenario trade purchases check seller and original license count before setting a total",()=>
        {
            var v=FieldView(0);
            var order=new PreparationOrder{Seat=0,Tool="trade_buy",ExpectedPurchased=1,
                Args=new(){{"empireId","1"},{"op","buy"},{"resource","Strategic03"},{"count","2"}}};
            v.Diplomacy.MajorRelations=[new(){OtherEmpireIndex=1,ExternalTrade=new(){Offers=[
                new(){ResourceName="Strategic03",PurchasedCount=1,AvailableCount=63}]}}];
            Assert(order.IsValid(4,300) && order.MatchesTrade(v),"Cannot add to one purchased license.");
            v.Diplomacy.MajorRelations[0].ExternalTrade.Offers[0].PurchasedCount=2;
            Assert(!order.MatchesTrade(v),"Changed count accepted.");
            order.Args["count"]="1";Assert(!order.IsValid(4,300),"No-op or reduction accepted.");
            order.ExpectedPurchased=2;
            Assert(!order.IsValid(4,300),"An increase changed direction.");
            order.Args["op"]="reduce";
            var offer=v.Diplomacy.MajorRelations[0].ExternalTrade.Offers[0];
            offer.DecreaseTradeFailures="OnGoingCrisis";
            Assert(order.IsValid(4,300) && !order.MatchesTrade(v),"Blocked reduction offered.");
            offer.DecreaseTradeFailures="None";
            Assert(order.MatchesTrade(v),"Current reduction missing.");
            order.ExpectedReceived=3;Assert(!order.IsValid(4,300),"More deliveries than licenses accepted.");
            order.ExpectedReceived=2;Assert(!order.MatchesTrade(v),"Unknown receipt treated as delivered.");
            offer.ReceivedCount=1;Assert(!order.MatchesTrade(v),"A partially delivered license changed the treatment.");
            offer.ReceivedCount=2;Assert(order.MatchesTrade(v),"A pinned delivery no longer matches.");
            order.Args["count"]="0";
            Assert(order.IsValid(4,300) && order.MatchesTrade(v),"Explicit zero in the native trade selector was lost.");
            order.Args.Remove("count");order.Args["op"]="cancel";
            Assert(!order.IsValid(4,300),"Unreviewed AI cancellation was accepted.");
            order.Args["op"]="reduce";order.Args["count"]="0";
            order.Args["resource"]="Strategic03,Strategic04";
            Assert(!order.IsValid(4,300),"A pinned quote became a bulk cancellation.");
        });
        Run("Alliance, vassalage and peace are distinct. Starting map positions and city effects are compared.",()=>
        {
            var rows=Enumerable.Range(0,4).ToDictionary(i=>i,FieldView);
            var v=rows[0];var r=new MajorDiplomaticRelationDto{OtherEmpireIndex=1,DiplomaticState="Alliance",IsAtWar=false};
            v.Diplomacy.MajorRelations=[r];
            var p=new ScenarioPlan{SeatCount=4,SourceTitle="Initial",SourceTurn=127,TargetTurn=127,
                Require=[new(){Seat=0,AtPeaceWith=[1]}]};
            p.Validate();
            Assert(p.Check(rows).Any(),"Alliance interpreted as peace.");
            r.DiplomaticState="VassalToExternal";Assert(p.Check(rows).Any(),"Vassal state interpreted as peace.");
            r.DiplomaticState="Peace";Assert(!p.Check(rows).Any(),"Peace rejected.");
            v.Map.ExploredHexTiles=[new(){TileIndex=12,VisibilityState="LiveVisible"}];
            string start=ScenarioPlan.Fingerprint(rows);
            v.Map.ExploredHexTiles[0].TileIndex=21;string changed=ScenarioPlan.Fingerprint(rows);
            Assert(start!=changed,"Equal counts masked a different map.");
            v.Settlements=[new(){Status="City",Population=4}];
            string before=ScenarioPlan.Fingerprint(rows);
            p.Require[0].ActiveCityStatuses=["Festival"];
            Assert(p.Check(rows).Any(),"Missing status ignored.");
            v.Settlements[0].ActiveStatuses.Add(new(){DefinitionName="Festival",InitialDuration=5,RemainingTurns=4});
            Assert(!p.Check(rows).Any() && before!=ScenarioPlan.Fingerprint(rows),"New city status ignored.");
        });
        Run("Verified order counts separate metadata, readiness, unverified tickets and queue members",()=>
        {
            GameActionResultDto Record(string response,OrderOutcomeKind kind=OrderOutcomeKind.Applied)=>
                new(){OrderResponse=response,OutcomeKind=kind,Succeeded=true};
            var ready=Record("BarrierReleased");ready.ActionType="end_turn";
            var pending=Record("Valid",OrderOutcomeKind.PendingOrUnverified);
            var memory=Record("NotGameOrder");var direct=Record("VerifiedInSandbox");
            Assert(OrderAudit.Kind(memory)==OrderAudit.Meta && OrderAudit.Kind(ready)==OrderAudit.Ready &&
                OrderAudit.Kind(pending)==OrderAudit.Pending && OrderAudit.VerifiedActions(
                    [pending,memory,ready,direct,Record("VerifiedQueueBatch"),Record("VerifiedQueueBatch")])==2,"Acceptance counted as verified.");
        });
    }
}
