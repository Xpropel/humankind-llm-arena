using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunHeldFieldStarts(Action<string,Action> Run)
    {
        static PreparationOrder Step(string op) => new(){Seat=1,Tool="army_upkeep",
            Args=new(){{"armyId","5"},{"op",op},{"x","0"},{"y","0"},{"stop","false"}}};
        static EmpireCompleteHumanView View()
        {
            var v=TacticalView();
            v.Meta.IsAlive=true;
            v.Meta.BridgeVersion=ArenaRelease.Current;
            v.Map.ExploredHexTiles[0].TerritoryIndex=4;
            v.Map.ExploredTerritories.Add(new(){TerritoryIndex=4,RoundHouseIndex=0});
            v.Military.VisibleStrikeSites.Add(new(){Kind="Roundhouse",TileIndex=0});
            v.Military.OwnArmies.Add(new(){OwnerEmpireIndex=1,ArmyGuid=5,TileIndex=0,Column=0,Row=0,State="Idle",
                IsLocked=false,OwnCondition=new(){HasGoToAction=false,IsLockedByBattle=false},Units={new(){UnitGuid=6}}});
            return v;
        }
        Run("T71 a joining unit cannot be grafted onto a stale formation or borrow another army's care quote",()=>
        {
            var v=View();
            var army=v.Military.OwnArmies.Single();
            army.ArmyGuid=3668;army.Units[0].UnitGuid=3667;army.UnitsTotalCount=1;
            bool? Match(params ulong[] ids)=>FormationRoster.CompareOwnRoster(1,army,ids);
            Assert(Match(3667)==true && Match(3518,3667)==false && Match(3518)==false &&
                Match(3667,3667)==false && FormationRoster.CompareOwnRoster(1,army,null)==null &&
                FormationRoster.CompareOwnRoster(3,army,[3667])==null,"Identity or source comparison failed.");
            army.OwnCondition.OwnRosterVerified=Match(3518,3667);
            Assert(army.Units.Count==1 && army.Units[0].UnitGuid==3667 && FormationRoster.Select(v,false,3668)==null,
                "A future unit appeared in the current selection.");
            var text=HumankindArena.CliHost.EnginePanelInspector.InspectPanel(v,"military","3668");
            Assert(text.Contains("roster changed") && !text.Contains("3518"),text);
            army.Units.Add(new(){UnitGuid=3518});
            Assert(Match(3518,3667)==null,"Stale count masked a partial list.");
            army.UnitsTotalCount=2;
            army.OwnCondition.OwnRosterVerified=Match(3518,3667);
            Assert(army.OwnCondition.OwnRosterVerified==true && FormationRoster.Select(v,false,3668)?.Units.Length==2,
                "A fresh complete roster did not recover.");
            army.Units[0].UnitGuid=null;
            Assert(Match(3518,3667)==null,"Missing identity became a real roster comparison.");
        });
        Run("T362 resolved operations stay separate from current work and only show the participant's actual results",()=>
        {
            var v=View();
            var m=v.Military;
            v.Meta.Turn=362;
            var row=new ActiveRansackDto{ArmyGuid=5,ArmyEmpireIndex=1,TurnCompleted=361,TileIndex=0,Row=0,Column=0,
                TargetType="RoundHouse",InitialDuration=2,RemainingTurns=1,MoneyRewardReceivedExact=0m,ScienceRewardReceivedExact=1.75m};
            m.CompletedRansacks.Add(row);
            m.ActiveRansacks.Add(row);
            BattlefieldVisibility.Project(v);
            string Panel()=>HumankindArena.CliHost.EnginePanelInspector.InspectPanel(v,"military","operations");
            Assert(!m.ActiveRansacks.Any() && m.CompletedRansacks.Count==1 &&
                !HumankindArena.CliHost.ActionAvailabilityEvaluator.IsAllocatedRansack(row),"Cleanup row was counted as ongoing.");
            string text=Panel();
            Assert(text.Contains("completed T361") && text.Contains("Received Money=0") && text.Contains("Science=1.75") &&
                text.Contains("Food=unknown") && !text.Contains("TurnsLeft=1/2"),text);
            row.TurnCompleted=363;
            Assert(!Panel().Contains("completed T363"),"Future completion.");
            row.TurnCompleted=361;row.ArmyEmpireIndex=2;
            Assert(!Panel().Contains("Received Money"),"Foreign benefit exposed.");
            row.ArmyEmpireIndex=1;
            v.Map.ExploredHexTiles[0].VisibilityState="ExploredFogged";
            BattlefieldVisibility.Project(v);
            Assert(!m.CompletedRansacks.Any(),"Fogged result survived.");
            var source=V065Code("src/HumankindLLMBridge/Extractors/MilitaryAndCombatExtractor.CombatProps.cs");
            Assert(source.Contains("if (!liveRansacks && uiGameData") &&
                source.Contains("else if (!liveInfiltrations && uiGameData") &&
                source.Contains("mil.CompletedRansacks.Add") && !source.Contains("dto.MoneyRewardReceivedExact ="),
                "A stale fallback may revive a completed operation or credit unearned rewards.");
        });
        Run("Trade theft binds one own active actor and an unambiguous tile",()=>
        {
            var v=View();var a=v.Military.OwnArmies.Single();
            Assert(!FieldIdentity.OwnTradeActor(v.Military,1,0),"Idle army exposed theft.");
            a.State="StealingTrade";
            Assert(FieldIdentity.OwnTradeActor(v.Military,1,0) && !FieldIdentity.OwnTradeActor(v.Military,2,0) &&
                !FieldIdentity.OwnTradeActor(v.Military,1,1),"Wrong tile or owner.");
            v.Military.OwnArmies.Add(a);
            Assert(!FieldIdentity.OwnTradeActor(v.Military,1,0),"Duplicate formation.");
        });
        Run("A held ransack starts once and a stop cannot take credit for natural completion",()=>
        {
            var idle=View();var working=View();var later=View();
            working.Meta.SandboxFrame++;later.Meta.SandboxFrame+=2;
            var a=working.Military.OwnArmies.Single();a.State="Ransacking";
            var row=new ActiveRansackDto{ArmyGuid=5,ArmyEmpireIndex=1,TileIndex=0,Column=0,Row=0,
                TargetType="RoundHouse",RemainingTurns=1,InitialDuration=2};
            working.Military.ActiveRansacks.Add(row);
            var cmd=new GameActionCommandDto{ActionId="operation",ActionType="ransack_tile",
                Parameters=new(){{"armyGuid","5"},{"tileIndex","0"},{"stop","false"}}};
            var ticket=new GameActionResultDto{ActionId=cmd.ActionId,ActionType=cmd.ActionType,
                OrderType="OrderRansack",Succeeded=true,OrderResponse="Valid",PostOrderResponse="Valid"};
            bool Applied(EmpireCompleteHumanView x,EmpireCompleteHumanView y)=>
                SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1,cmd,ticket,x,y).Outcome==OrderOutcomeKind.Applied;
            Assert(Applied(idle,working),"Start missing.");
            ticket.ActionId="other";
            Assert(!Applied(idle,working),"Other action ticket.");
            ticket.ActionId=cmd.ActionId;
            a.State="Idle";
            Assert(!Applied(idle,working),"Stale UI row credited.");
            a.State="Ransacking";
            cmd.Parameters["stop"]="true";
            Assert(SimulationOrderToolHandler.ValidateRansackTilePreflight(working,cmd.Parameters)==null &&
                Applied(working,later),"An active operation could not be stopped.");
            later.Military.CompletedRansacks.Add(new(){ArmyGuid=5,ArmyEmpireIndex=1,TileIndex=0,Column=0,Row=0,
                TargetType="RoundHouse",RemainingTurns=0,InitialDuration=2,TurnCompleted=later.Meta.Turn});
            Assert(!Applied(working,later),"Natural completion credited as stop.");
            cmd.Parameters["stop"]="false";
            Assert(Applied(idle,later),"Immediate observed completion was dropped.");
        });
        Run("Held field starts require a pinned save, explicit stop=false and an unambiguous actor and tile",()=>
        {
            foreach (string op in new[]{"cut_forest","ransack"})
            {
                var step=Step(op);
                Assert(step.IsValid(4,127),"Missing held field route.");
                step.Turn=127;
                Assert(!step.IsValid(4) && !step.IsValid(4,128),"Operation escaped the held handoff.");
                foreach (var (key,bad) in new[]{("x","-1"),("y"," 1"),("armyId","0"),("stop","true"),("stop","0"),("op","move_cut_forest")})
                {
                    var sample=Step(op);
                    sample.Args[key]=bad;
                    Assert(!sample.IsValid(4,127),"Invalid input allowed for "+key);
                }
                step.Args.Remove("stop");
                Assert(!step.IsValid(4,127),"Missing start choice.");
                var plan=new ScenarioPlan{AtHandoff=[Step(op)]};
                bool Valid()
                {
                    try { PreparationOrder.ValidateFieldSteps(plan);return true; }
                    catch(InvalidDataException){return false;}
                }
                Assert(!Valid(),"Unpinned source.");
                plan.SourceFile="branch.ctr";
                plan.SourceSha256=new string('A',64);
                Assert(Valid(),"Pinned source denied.");
                plan.AtHandoff.Add(Step(op));
                Assert(!Valid(),"Duplicate operation allowed.");
                var v=View();
                var current=Step(op);
                Assert(current.FieldPreview(v)!=null,"The (0,0) tile is legal.");
                v.Map.ExploredHexTiles[0].VisibilityState="ExploredFogged";
                Assert(current.FieldPreview(v)==null,"Fogged target accepted.");
                v.Map.ExploredHexTiles[0].VisibilityState="LiveVisible";
                v.Military.OwnArmies.Single().OwnerEmpireIndex=2;
                Assert(current.FieldPreview(v)==null,"Foreign actor accepted.");
            }
        });
        Run("An explicit held move_cut_forest requires its own same-turn route and legal destination",()=>
        {
            var step=new PreparationOrder {Seat=1,Tool="army_upkeep",
                Args=new() {{"op","move_cut_forest"},{"armyId","5"},{"x","1"},{"y","0"},{"maxTurns","1"}}};
            Assert(step.IsValid(4,127) && !step.IsValid(4),"Not restricted to the held save copy.");
            foreach(var bad in new[]{"2","0","1.5"," 1",""})
            {
                step.Args["maxTurns"]=bad;
                Assert(!step.IsValid(4,127),"Invalid horizon.");
            }
            step.Args.Remove("maxTurns");Assert(!step.IsValid(4,127),"Implicit horizon.");
            step.Args["maxTurns"]="1";step.Args["stop"]="false";
            Assert(!step.IsValid(4,127),"Accepted move plus stop.");
            step.Args.Remove("stop");
            var v=View();var current=View();current.Meta.SandboxFrame++;
            var q=step.FieldPreview(v)!;
            var request=step.FieldRoute(v);
            Assert(request is {ExpectedOriginTileIndex:0,TargetTileIndex:1,Options.MaxTurns:1},"Changed route request.");
            var path=new RoutePreviewResponseDto {ViewerEmpireIndex=1,ArmyGuid=5,OriginTileIndex=0,TargetTileIndex=1,
                LoadId=v.Meta.LoadId,Turn=v.Meta.Turn,TotalSteps=1,TurnsRequired=1,Succeeded=true,PathResultStatus="Success",
                EffectiveOptions=new(){MaxTurns=1},StepTileIndices=[1],
                Steps=[new(){TileIndex=1,StepIndex=0,Column=1,Row=0,TurnIndex=1,IsExplored=true}]};
            var preview=new NativeCombatQueryResponse {Selection=q,SandboxFrame=current.Meta.SandboxFrame,
                Succeeded=true,RequestStatus="Valid",CutForest=new(){ArmyGuid=5,ArmyFailureFlags="None",Targets=[
                    new(){TileIndex=0,Column=0,Row=0,FailureFlags="ActionProhibited",CanCut=false},
                    new(){TileIndex=1,Column=1,Row=0,FailureFlags="None",CanCut=true}]}};
            bool Valid()=>step.FieldApproved(v,current,q,preview,path);
            Assert(Valid() && !step.FieldApproved(v,current,q,preview),"Missing or wrong movement preview.");
            step.Args["x"]="0";Assert(step.FieldPreview(v)==null,"A direct start replaced movement.");
            step.Args["x"]="1";path.Steps[0].TurnIndex=2;Assert(!Valid(),"Next turn movement.");
            path.Steps[0].TurnIndex=1;path.LoadId="changed";Assert(!Valid(),"Replay.");
            path.LoadId=v.Meta.LoadId;path.TerrainOnly=true;Assert(!Valid(),"Hidden route.");
            path.TerrainOnly=false;current.Map.ExploredHexTiles[1].VisibilityState="ExploredFogged";
            Assert(!Valid(),"Target drift.");
            current.Map.ExploredHexTiles[1].VisibilityState="LiveVisible";preview.CutForest.Targets[1].FailureFlags="ActionProhibited";
            Assert(!Valid(),"Tile prohibition ignored.");
            preview.CutForest.Targets[1].FailureFlags="None";Assert(Valid(),"Legal selection lost.");
            var (error,cmd)=SimulationOrderToolHandler.TranslateToBridgeCommand("held",step.Tool,step.Args,current);
            Assert(error==null && cmd?.ActionType=="goto_and_cut_forest" &&
                cmd.Parameters["maxTurns"]=="1" && !cmd.Parameters.ContainsKey("stop"),error??"Changed command.");
            var ticket=new GameActionResultDto{Succeeded=true,ActionId="held",ActionType=cmd!.ActionType,
                OrderType="OrderGoToAndCutForest",OrderResponse="Valid",PostOrderResponse="Valid",OutcomeKind=OrderOutcomeKind.Applied};
            var after=View();after.Meta.SandboxFrame+=2;
            var result=new ToolProcessOutcome(true,"",[(cmd,ticket)],after);
            var actor=after.Military.OwnArmies.Single();
            bool Confirmed()=>step.SameFieldStart(current,"held",result);
            actor.State="CuttingForest";Assert(!Confirmed(),"Different tile.");
            actor.TileIndex=actor.Column=1;actor.State="Idle";Assert(!Confirmed(),"Arrival is not a start.");
            actor.State="CuttingForest";Assert(Confirmed(),"Confirmed move and start lost.");
            actor.Units[0].UnitGuid=77;Assert(!Confirmed(),"A new formation received credit.");
            actor.Units[0].UnitGuid=6;ticket.OrderType="OrderCutForest";Assert(!Confirmed(),"Wrong order type.");
        });
        Run("Held cut and ransack bind an exact native preview, one order and a fresh observed start",()=>
        {
            foreach (string op in new[]{"cut_forest","ransack"})
            {
                bool cut=op=="cut_forest";
                var step=Step(op);
                var before=View();
                var current=View();
                current.Meta.SandboxFrame++;
                var q=step.FieldPreview(before)!;
                var answer=new NativeCombatQueryResponse{Selection=q,SandboxFrame=current.Meta.SandboxFrame,
                    Succeeded=true,RequestStatus="Valid"};
                if(cut)answer.CutForest=new(){ArmyGuid=5,ArmyFailureFlags="None",Targets=[
                    new(){TileIndex=0,Column=0,Row=0,FailureFlags="None",CanCut=true}]};
                else answer.RansackTargets=new(){ArmyGuid=5,TerritoryIndex=4,Targets=[
                    new(){TileIndex=0,Column=0,Row=0,FailureFlags="None",TargetType="RoundHouse"}]};
                bool Accept()=>step.FieldApproved(before,current,q,answer);
                Assert(Accept(),"Missing exact preview for "+op);
                answer.SandboxFrame=before.Meta.SandboxFrame-1;
                Assert(!Accept(),"Stale preview.");
                answer.SandboxFrame=current.Meta.SandboxFrame;
                current.Military.OwnArmies.Single().Units.Single().UnitGuid=7;
                Assert(!Accept(),"Changed roster.");
                current.Military.OwnArmies.Single().Units.Single().UnitGuid=6;
                if(cut)
                {
                    answer.CutForest.Targets[0].CanCut=false;
                    Assert(!Accept(),"Unavailable tile.");
                    answer.CutForest.Targets[0].CanCut=true;
                    answer.CutForest.ArmyFailureFlags=null;
                    Assert(!Accept(),"Unknown army verdict.");
                    answer.CutForest.ArmyFailureFlags="None";
                }
                else
                {
                    current.Military.VisibleStrikeSites.Clear();
                    Assert(!Accept(),"Unconfirmed roundhouse.");
                    current.Military.VisibleStrikeSites.Add(new(){TileIndex=0,Kind="Roundhouse"});
                    answer.RansackTargets.Targets[0].FailureFlags="ActionLocked";
                    Assert(!Accept(),"Locked operation accepted.");
                    answer.RansackTargets.Targets[0].FailureFlags="None";
                }
                Assert(Accept(),"Exact selection drifted.");
                var (error,cmd)=SimulationOrderToolHandler.TranslateToBridgeCommand("held",step.Tool,step.Args,current);
                Assert(error==null && cmd!=null,error??"No command.");
                var ticket=new GameActionResultDto{Succeeded=true,ActionId="held",ActionType=cmd!.ActionType,
                    OrderType=cut?"OrderCutForest":"OrderRansack",OrderResponse="Valid",PostOrderResponse="Valid",
                    OutcomeKind=OrderOutcomeKind.Applied};
                var after=View();after.Meta.SandboxFrame+=2;
                var result=new ToolProcessOutcome(true,"",[(cmd,ticket)],after);
                bool Same()=>step.SameFieldStart(current,"held",result);
                Assert(!Same(),"Idle actor counted as started.");
                after.Military.OwnArmies.Single().State=cut?"CuttingForest":"Ransacking";
                if (!cut)after.Military.ActiveRansacks.Add(new(){ArmyGuid=5,ArmyEmpireIndex=1,TileIndex=0,Column=0,Row=0,
                    TargetType="RoundHouse",RemainingTurns=1,InitialDuration=2});
                Assert(Same(),"Lost exact action receipt for "+op);
                ticket.ActionId="other";
                Assert(!Same(),"Another ticket.");
                ticket.ActionId="held";cmd.Parameters["tileIndex"]="1";
                Assert(!Same(),"Different command tile.");
                cmd.Parameters["tileIndex"]="0";ticket.OutcomeKind=OrderOutcomeKind.PendingOrUnverified;
                Assert(!Same(),"Unverified result.");
            }
        });
    }
}
