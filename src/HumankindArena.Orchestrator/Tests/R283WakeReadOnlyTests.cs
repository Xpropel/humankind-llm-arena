using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunWakeReadOnly283(Action<string,Action> run)
    {
        static EmpireCompleteHumanView Page()
        {
            var v=FieldView(2);var m=v.Meta;
            m.IsAlive=true;m.WorldSeed=null;m.BridgeVersion="0.6.20";m.EmpireGuid=102;
            m.CapturedAtUtc=DateTimeOffset.UnixEpoch.AddMinutes(10);m.SeatObservationSequence=10;
            m.KnownFameStandings=[new(){EmpireIndex=2,IsAlive=true,IsSelf=true},new(){EmpireIndex=1,IsAlive=true}];
            v.Military.VisibleForeignArmies.Clear();v.Map.ExploredHexTiles[2].VisibleArmyGuid=0;
            v.Map.ExploredHexTiles[0].VisibleArmyGuid=33;
            var a=v.Military.OwnArmies.Single();a.MovementSpeed=6;a.UnitsTotalCount=a.Units.Count;
            a.Units.ForEach(u=>{u.MovementRatio=1;u.MovementRatioExact=1;});
            var r=new MajorDiplomaticRelationDto{OtherEmpireIndex=1,OtherIsAlive=true,IsFullyKnown=true,
                DiplomaticState="War",IsAtWar=true,WarInitiatorEmpireIndex=1,WarStartingTurn=55,TurnWhenStateBegun=55,
                Conflict=new(){ViewerEmpireIndex=2,PartnerEmpireIndex=1,RelationState="War",EffectiveState="War",
                    Treaty=new(){Category="EndWar",Status="Proposed",InitiatorEmpireIndex=1,SignerEmpireIndex=2,TurnProposed=m.Turn}}};
            r.PendingTreatyPropositions.Add(new(){TreatyType="EndWar",PropositionStatus="Proposed",
                InitiatorEmpireIndex=1,SignerEmpireIndex=2,TurnProposed=m.Turn});
            foreach(string action in new[]{"SignTreaty","IgnoreTreaty"})
                r.AvailableActions.Add(new(){Action=action,IsAvailable=true,CanAfford=true,FailureFlags="None",
                    DestinationState=action=="SignTreaty"?"Peace":"War"});
            v.Diplomacy.NumberOfWars=1;v.Diplomacy.GrievanceViewerEmpireIndex=2;v.Diplomacy.MajorRelations=[r];
            return v;
        }

        static BattleCompleteState Arena(EmpireCompleteHumanView v)
        {
            var b=TacticalView(2).Military.ActiveBattles.Single();
            b.ViewerTurn.OwnContenderVerified=true;b.ViewerTurn.OwnGroupRole="Attacker";
            b.ViewerTurn.VisibleArenaTiles=[0,1,2];b.ViewerTurn.VisibleReinforcementEdges=[1];
            b.Reinforcements=[new(){ArmyGuid=33,TileIndex=0,EmpireIndex=2,OwnCandidate=true,IsVisibleToViewer=true,
                CanJoinHere=true,PositionJoinAllowed=true,OrderCheckFrame=332,PositionJoinCheckFrame=332},
                new(){ArmyGuid=7654321,EmpireIndex=1,IsVisibleToViewer=false}];
            v.Military.ActiveBattles.Add(b);
            return b;
        }

        static ToolProcessOutcome Read(EmpireCompleteHumanView v,bool wake,string name,string args,
            object? sample=null,bool ready=false,int seat=2)
        {
            var stub=new ScriptedObservations();
            if(sample!=null)stub.Add(sample);
            using var client=new BridgeApiClient(new HttpClient(stub){BaseAddress=new Uri("http://read.invalid")});
            var m=v.Meta;
            client.BindLiveMatch(new GameOverviewDto{IsInGame=true,GameId=m.GameId,LoadId=m.LoadId,
                Turn=m.Turn,PluginVersion=m.BridgeVersion});
            client.BindPlayerTurn(m.Turn);
            var ctx=new ToolSessionContext(m.Turn,seat,new(),client,null!,null!){ReplyOnlyGuidance=wake,AfterReady=ready};
            var call=new LlmToolCall{Id="read",Name=name,ArgumentsJson=args};
            var result=new InspectionAndMetaToolHandler().ExecuteAsync(ctx,call,TurnToolCatalog.AllSpecs[name],
                TurnToolCatalog.ParseArgumentsToStringMap(name,args),v,default).GetAwaiter().GetResult();
            Assert(result.AuditedActions.Count==0 && (sample==null?stub.Requests.Count==0:
                stub.Requests.Count==1 && stub.Requests[0].EndsWith(name=="map_route"?"/route-preview":"/movement-range")),
                "A read substituted another request or issued an order.");
            return result;
        }

        static RoutePreviewResponseDto Terrain(int target)=>new(){ViewerEmpireIndex=2,Turn=127,LoadId="current",
            OriginTileIndex=0,ArmyGuid=33,TargetTileIndex=target,TerrainOnly=true,Message="PrivateRoad"};
        const string closed="Reinforcement orders are unavailable in this reply.";
        const string toEdge="""{"armyId":"33","x":1,"y":0,"maxTurns":2}""";

        run("R284 Boolean preview refusal and military reads keep a battle lock without offering closed reinforcement",()=>{
            var v=Page();var m=v.Meta;var actor=v.Military.OwnArmies.Single();
            actor.IsLocked=true;actor.OwnCondition=new(){OwnRosterVerified=true,IsLockedByBattle=true};
            v.Military.VisibleForeignArmies.Add(new(){ArmyGuid=500,OwnerEmpireIndex=1,TileIndex=1,Column=1,Row=0});
            v.Map.ExploredHexTiles[1].VisibleArmyGuid=500;
            Assert(MandatoryDecisionService.EvaluateSameTurnWakeUpItems(v).Any(i=>i.Category=="DiplomaticProposal") &&
                !PlayerReplyScope.Allows(TurnToolCatalog.AllSpecs["army_upkeep"],new(),v),"Expected a restricted reply.");
            const string request="""{"armyId":"33","targetArmyId":"500"}""";
            var refusal=new BattlePreviewDto{GameId=m.GameId,LoadId=m.LoadId,Turn=m.Turn,ResultFrame=m.SandboxFrame,
                ViewerEmpireIndex=2,AttackerEmpireIndex=2,AttackerArmyGuid=33,AttackerTileIndex=0,AttackerPositionTileIndex=0,
                AttackerIsAdjacent=true,DefenderEmpireIndex=1,DefenderKind="Army",DefenderGuid=500,
                BattleTileIndex=1,BattleColumn=1,BattleRow=0,TargetSelector="targetArmyId",RequestStatus="Completed",
                Succeeded=true,IsValid=false,EngineValid=false,IsFinished=false,
                DirectPreviewStatus="EngineInvalid",ApproachPreviewStatus="Omitted"};
            string Failed(bool wake,bool ready=false)
            {
                var r=ReadWakePreview283(v,request,refusal,wake,ready);
                Assert(!r.Succeeded && r.ErrorCode=="BattlePreviewUnavailable" && r.Feedback.Contains("IsValid=false") &&
                    r.Feedback.Contains("[DirectEngagementPreview] Status=EngineInvalid"),"Lost the Boolean refusal.");
                return r.Feedback;
            }
            const string normalHint="army_upkeep(op=\"reinforce\"/\"move_reinforce\")";
            const string scope="No active battle under your control is confirmed.";
            static bool Safe(string s)=>s.Contains("IsLockedByBattle=true") &&
                !s.Contains("army_upkeep") && !s.Contains("move_reinforce") && !s.Contains("siege_command");
            string normal=Failed(false),reply=Failed(true);
            Assert(normal.Contains(normalHint) && normal==Failed(false) && reply==Failed(true,true) &&
                reply.Contains(scope) && reply.Contains(closed) && Safe(reply) && reply.Length<normal.Length &&
                reply[reply.IndexOf("[DirectEngagementPreview]",StringComparison.Ordinal)..]==
                    normal[normal.IndexOf("[DirectEngagementPreview]",StringComparison.Ordinal)..],"Lock summary changed verdict or advertised an order.");
            foreach(var args in new[]{"""{"tab":"military"}""","""{"tab":"military","targetId":"33"}"""}){
                string Panel(bool wake)=>Read(v,wake,"view_panel",args).Feedback;
                string previous=Panel(false),current=Panel(true);
                Assert(previous.Contains(normalHint) && previous==Panel(false) && Safe(current) &&
                    current.Contains(scope) && current.Split(closed).Length==2,"Closed roster or control hint escaped.");
            }
            actor.OwnCondition.IsLockedByBattle=null;
            Assert(!Failed(true).Contains(closed),"A generic lock was treated as a battle lock.");
            actor.IsLocked=false;actor.OwnCondition.IsLockedByBattle=false;
            v.Military.OwnArmies.Add(new(){ArmyGuid=44,OwnerEmpireIndex=2,TileIndex=2,Column=2,IsLocked=true,
                OwnCondition=new(){IsLockedByBattle=true}});
            v.Map.ExploredHexTiles[2].VisibleArmyGuid=44;
            string other=Failed(true);
            Assert(Safe(other) && other.Contains(closed) && other.Contains("Your armyId=33 has IsLocked=False"),
                "A different army's lock was assigned to the selected army.");
            foreach(var args in new[]{"""{"tab":"military"}""","""{"tab":"military","targetId":"33"}"""}){
                var current=Read(v,true,"view_panel",args);
                Assert(current.Succeeded && Safe(current.Feedback) && current.Feedback.Contains(scope) &&
                    current.Feedback.Split(closed).Length==2 &&
                    Read(v,false,"view_panel",args).Feedback.Contains(normalHint),
                    "A separate army's battle lock changed panel permissions.");
            }
            Arena(v);
            string participant=Failed(true);
            Assert(!participant.Contains(scope) && !participant.Contains(closed),"A participant became an observer.");
        });

        run("R283 a treaty reply can inspect an explored goal without recommending an unavailable move",()=>{
            var v=Page();
            Assert(MandatoryDecisionService.EvaluateSameTurnWakeUpItems(v).Any(i=>i.IsHardEngineLock &&
                i.Category=="DiplomaticProposal" && i.ReferenceId.StartsWith("1:Treaty:")),"Missing incoming offer.");
            var names=EmpireTurnToolSession.PlayerPalette(v,new HashSet<string>(),manual:true,replies:true).ActiveToolNames;
            foreach(var name in new[]{"map_route","view_panel","move_army","army_upkeep","army_transfer","agent_action"})
            {
                bool available=name is "map_route" or "view_panel";
                Assert(names.Contains(name)==available &&
                    PlayerReplyScope.Allows(TurnToolCatalog.AllSpecs[name],new(),v)==available,"Scope "+name);
            }
            const string args="""{"armyId":"33","x":3,"y":0,"maxTurns":2}""";
            v.Map.ExploredHexTiles[3].TerrainType="TerrainType_RockyField";
            var a=Terrain(3);
            string normal=Read(v,false,"map_route",args,a).Feedback;
            Assert(normal.Contains("use move_army with armyId=33"),"Ordinary exploration guidance changed.");
            foreach(bool ready in new[]{false,true})
            {
                var result=Read(v,true,"map_route",args,a,ready);
                var text=result.Feedback;
                Assert(result.Succeeded && result.Route==null && text.Contains("TerrainType_RockyField at (3,0)") &&
                    text.Contains("path, costs and blockers are unknown") && text.Contains("No order sent.") &&
                    text.Contains("Whole-army moves are unavailable in this reply.") && text.Contains("range:33:2") &&
                    !text.Contains("move_army") && !text.Contains("PrivateRoad") && text.Length<=normal.Length,
                    "Terrain-only guidance, evidence or budget changed.");
                var proof=ToolDeliveryProof.Capture(text,2,127,v,v,"map_route",args);
                Assert(proof?.HasFullBody(text)==true && !proof.HasFullBody(normal),"Different guidance reused a signature.");
            }
            Assert(Read(v,false,"map_route",args,a).Feedback==normal,"Reply state escaped the read.");
            v.Map.ExploredHexTiles[0].VisibleArmyGuid=0;
            Assert(!Read(v,true,"map_route",args,a).Feedback.Contains("range:33:2"),"Missing actor marker.");
            a.LoadId="other";
            var bad=Read(v,true,"map_route",args,a);
            Assert(!bad.Succeeded && !bad.Feedback.Contains("PrivateRoad") && !bad.Feedback.Contains("RockyField"),
                "A mismatched load became a player reading.");
        });

        run("R283 visible edge remains observable when a wake cannot order reinforcement",()=>{
            var v=Page();var b=Arena(v);
            foreach(bool terrain in new[]{true,false})
            {
                var a=Terrain(1);
                if(!terrain)
                {
                    a.TerrainOnly=false;a.RequestStatus="Completed";a.PathResultStatus="Fail";
                    a.EffectiveOptions=new(){MaxTurns=2};
                }
                string normal=Read(v,false,"map_route",toEdge,a).Feedback;
                string text=Read(v,true,"map_route",toEdge,a).Feedback;
                Assert(normal.Contains("Use army_upkeep(op=reinforce)") && text.Contains("perimeter edge of battleId=99") &&
                    text.Contains(closed) && !text.Contains("army_upkeep") && !text.Contains("move_reinforce") &&
                    !text.Contains("7654321") && text.Length<=normal.Length &&
                    text.Contains("Check range:<armyId>:<turns>.") && !text.Contains("permission to establish an outpost"),
                    "Edge preview advised an order, lost its range hint or hid the edge.");
            }
            b.ViewerTurn.EmpireIndex=1;
            string mixed=Read(v,true,"map_route",toEdge,Terrain(1)).Feedback;
            Assert(!mixed.Contains("battleId=99") && !mixed.Contains(closed),"Another seat supplied the edge.");
        });

        run("R283 a path to a friendly army remains distinct from a legal merge in a wake",()=>{
            var v=Page();
            v.Map.ExploredHexTiles[1].VisibleArmyGuid=34;
            v.Military.OwnArmies.Add(new(){OwnerEmpireIndex=2,ArmyGuid=34,TileIndex=1,Column=1,Row=0});
            const string args="""{"armyId":"33","x":1,"y":0,"maxTurns":2,"acceptFriendlyAtDestination":true}""";
            var a=new RoutePreviewResponseDto{ViewerEmpireIndex=2,Turn=127,LoadId="current",OriginTileIndex=0,
                ArmyGuid=33,TargetTileIndex=1,Succeeded=true,RequestStatus="Completed",PathResultStatus="Success",
                AStarResultStatus="Success",EffectiveOptions=new(){MaxTurns=2,AcceptFriendlyAtDestination=true},
                TotalSteps=1,TurnsRequired=1,StepTileIndices=[1],Steps=[new(){TileIndex=1,Column=1,Row=0,StepIndex=0,
                    TurnIndex=1,IsExplored=true,TransitionFlags="None",TransitionCost=.5m,TransitionCostRaw=500}]};
            var before=Read(v,false,"map_route",args,a);var after=Read(v,true,"map_route",args,a);
            Assert(before.Feedback.Contains("Use army_transfer") && !after.Feedback.Contains("army_transfer") &&
                after.Feedback.Contains("Army transfers are unavailable in this reply.") &&
                after.Feedback.Contains("OrderGoTo rejects stopping") && after.Feedback.Contains("armyId=34") &&
                before.Route?.State=="Confirmed" && after.Route?.State=="Confirmed","Lost the path or recommended a merge.");
        });

        run("R283 range keeps the visible edge, order check and position check in a wake",()=>{
            var v=Page();var b=Arena(v);
            var q=MovementSearch.TrySelect(v,33,1,out _)!;
            var r=new MovementRange{Selection=q,RequestStatus="Completed",PathResultStatus="Success",
                SandboxFrame=v.Meta.SandboxFrame,VisibleStops=[1]};
            const string args="""{"tab":"military","targetId":"range:33:1"}""";
            string Show(bool wake)=>Read(v,wake,"view_panel",args,r).Feedback;
            string normal=Show(false),text=Show(true);
            Assert(normal.Contains("Direct option army_upkeep") && normal.Contains("move_reinforce") &&
                text.Contains("Visible edges also in this range (1,0)") && text.Contains("DirectJoin=True") &&
                text.Contains("PositionCheck(RequestJoinBattleAvailability)=Allowed") && text.Contains("Joined=NotConfirmed") &&
                text.Contains(closed) && !text.Contains("army_upkeep") && !text.Contains("move_reinforce") &&
                !text.Contains("7654321") && normal==Show(false),"Visible controls or endpoint data changed.");
            r.VisibleStops=[];
            b.Reinforcements[0].PositionJoinAllowed=false;
            string empty=Show(true);
            Assert(empty.Contains("No visible battle edge") && empty.Contains("Blocked:Unknown") &&
                !empty.Contains("use DirectJoin") && !empty.Contains("army_upkeep"),"Blocked direct join recommended.");
            r.SandboxFrame++;
            string later=Show(true);
            Assert(later.Contains("Refresh the current battle") && later.Contains("F332") && later.Contains("F333") &&
                !later.Contains("army_upkeep"),"Range and control frames collapsed.");
        });

        run("R283 military overview and formation keep current GoTo flags without continuation or cancellation commands",()=>{
            var v=Page();var a=v.Military.OwnArmies.Single();
            a.Flags="AtHighSea";a.IsOnWater=a.CanLostAtSea=true;a.IsLostAtSea=false;
            a.GoToDestinationTileIndex=2;a.GoToDestinationTurn=1;
            a.OwnCondition=new(){OwnRosterVerified=true,IsLockedByBattle=false};
            const string all="""{"tab":"military"}""",one="""{"tab":"military","targetId":"33"}""";
            string Show(bool wake,string args)=>Read(v,wake,"view_panel",args).Feedback;
            foreach(bool? active in new bool?[]{true,false,null})
            foreach(bool? further in new bool?[]{true,false,null})
            {
                a.OwnCondition.HasGoToAction=active;a.OwnCondition.CanFurtherGoToAction=further;
                string normal=Show(false,all),overview=Show(true,all),single=Show(true,one);
                bool batch=active==true && further==true;
                Assert(normal.Contains("op=\"continue_routes\"")==batch && normal.Contains("cancel_move")== (active==true)
                    && normal==Show(false,all),"Ordinary route controls changed.");
                Assert(overview.Contains("CanFurtherGoToAction=True for 33.")==batch &&
                    !single.Contains("CanFurtherGoToAction=True for 33."),"Batch membership changed.");
                foreach (var body in new[]{overview,single})
                    Assert(!body.Contains("op=\"continue_routes\"") && !body.Contains("cancel_move") &&
                        !body.Contains("Continuation available now.") && body.Contains("ON_DEEP_WATER") &&
                        body.Contains("Route orders are unavailable in this reply.")==(active==true) &&
                        body.Contains("route status unknown")== (active==null),"Deep-water warning lost or authorization implied.");
            }
        });

        run("R283 specialist facts and preview selectors survive without stop or bombardment orders",()=>{
            var v=Page();v.Diplomacy.ExpansionActive=true;
            v.Military.OwnArmies[0].State="StealingTrade";
            v.Military.ActiveTradeThefts.Add(new(){StealerEmpireIndex=2,ArmyGuid=33,TileIndex=0,
                Column=0,Row=0,AllocationVerified=true,IsStealing=true,SetupRemainingTurns=0});
            const string args="""{"tab":"military","targetId":"operations"}""";
            string Show(bool wake)=>Read(v,wake,"view_panel",args).Feedback;
            string normal=Show(false),text=Show(true);
            Assert(normal.Contains("Stop: agent_action") && normal.Contains("Use agent_action with armyId") &&
                normal.Contains("Use army_upkeep with op=artillery_strike") && normal==Show(false),
                "Ordinary specialist guidance changed.");
            Assert(text.Contains("stealing_trade:army:33") && text.Contains("Phase=Stealing (setup complete)") &&
                text.Contains("bombard:artillery_strike") && text.Contains("army_actions:<armyId>") &&
                !text.Contains("agent_action(") && !text.Contains("Use agent_action") && !text.Contains("army_upkeep") &&
                text.Length<normal.Length,"Wake suggested a strategic order or removed a read.");
            v.Military.ActiveTradeThefts[0].StealerEmpireIndex=1;
            Assert(!Show(true).Contains("stealing_trade:army:33"),"Other seat contributed a stop or preview.");
        });

        run("R283 static military battle reads keep admission facts without offering strategic orders",()=>{
            var v=Page();var b=Arena(v);b.Reinforcements[0].PositionJoinAllowed=false;
            const string args="""{"tab":"military","targetId":"battle:99"}""";
            string Show(bool wake)=>Read(v,wake,"view_panel",args).Feedback;
            string normal=Show(false),text=Show(true);
            Assert(normal.Contains("Use army_upkeep(op=reinforce") && normal==Show(false) &&
                text.Contains(closed) && !text.Contains("army_upkeep") && !text.Contains("move_reinforce") &&
                text.Contains("OrderCheck(ValidateOrderJoinBattle)=True@F332") &&
                text.Contains("PositionCheck(RequestJoinBattleAvailability)=Blocked:Unknown@F332") &&
                text.Contains("Joined=NotConfirmed") && !text.Contains("7654321"),"Battle panel lost facts or suggested orders.");
            Assert(!Read(v,true,"view_panel",args,seat:0).Succeeded,"Other viewer.");
            const string missing="""{"tab":"military","targetId":"battle:99999"}""";
            string gap=Read(v,true,"view_panel",missing).Feedback;
            Assert(gap.Contains("No matching participant battle") && !gap.Contains("army_upkeep") &&
                !gap.Contains("7654321"),"Missing battle suggested a join.");
            v.Military.ActiveBattles=[new(){BattleGuid=99,BattleState="ContenderRound",BattleType=null,
                BattleTileIndex=1,BattleColumn=1,BattleRow=0,ArenaSize=-1,
                AttackerEmpireIndex=-1,DefenderEmpireIndex=-1,EmpirePlayingIndex=-1,
                ViewerTurn=new(){EmpireIndex=2,BattleState="ContenderRound",ViewerRole="AllyReinforcementCandidate",
                    OwnContenderVerified=false,OwnGroupRole="Attacker",PlayerControlEnabled=false,CurrentTurn=-1,
                    VisibleArenaTiles=[1,2],VisibleReinforcementEdges=[1]}}];
            var ally=Show(true);
            const string all="""{"tab":"military"}""";
            string general=Read(v,true,"view_panel",all).Feedback;
            Assert(Read(v,false,"view_panel",all).Feedback.Contains("or use `army_upkeep") &&
                general.Contains("battle:99:join:") && general.Contains(closed) && !general.Contains("or use `army_upkeep"),
                "The military overview and the ally card disagree.");
            Assert(Show(false).Contains("or use `army_upkeep") && ally.Contains("not yet a participant") &&
                ally.Contains("battle:99:join:") && ally.Contains(closed) && !ally.Contains("army_upkeep"),
                "An ally candidate was treated as an available order.");
        });
    }
}
