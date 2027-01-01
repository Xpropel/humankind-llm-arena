using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunR313SettlerPathTests(Action<string,Action> run)
    {
        const string action="goto_and_use_settler_ability";
        const string original=" Player path status Fail. Search horizon 3 turn(s).";
        const string hint="\nFounding was not tested. Optional map_route(armyId=\"81\",x=0,y=0,maxTurns=3) checks visible routes only. No automatic retry.";
        static EmpireCompleteHumanView Page()
        {
            var v=TacticalView(2);
            v.Meta.BridgeVersion="0.6.20";v.Meta.IsAlive=true;v.Meta.IsReady=false;
            v.Meta.EmpireGuid=8;v.Meta.Turn=9;v.Meta.SandboxFrame=42;
            v.Meta.SeatObservationSequence=12;v.Meta.CapturedAtUtc=DateTimeOffset.UnixEpoch.AddMinutes(5);
            v.Military.ActiveBattles.Clear();
            v.Military.OwnArmies=[new(){ArmyGuid=81,OwnerEmpireIndex=2,TileIndex=1,Column=1,Row=0,
                State="Idle",IsLocked=false,AvailableUnitTags=["Settler:AtLeastOne"],UnitsTotalCount=1,
                OwnCondition=new(){OwnRosterVerified=true,IsLockedByBattle=false},
                Units=[new(){UnitGuid=82,DefinitionName="Settler",HealthRatio=1,MovementRatio=1}]}];
            v.Military.OwnArmyCount=v.Military.OwnArmiesTotalCount=1;
            v.Map.ExploredHexTiles[1].VisibleArmyGuid=81;
            return v;
        }
        static Dictionary<string,string> Args()=>new()
        {
            ["op"]="move_settler_found",["armyId"]="81",["units"]="82",["x"]="0",["y"]="0",["maxTurns"]="3"
        };
        static GameActionResultDto Declined(bool direct=false)=>new()
        {
            ActionId="site",ActionType=action,OrderResponse="PlayerPathUnavailable",PathResultStatus="Fail",
            OutcomeKind=OrderOutcomeKind.Failed,
            Message=RouteDisclosure.UnconfirmedPath(true,new(){MaxTurns=3,AcceptDirectTransition=direct},"Fail")
        };
        static GameActionCommandDto Command(EmpireCompleteHumanView v)=>
            SimulationOrderToolHandler.TranslateToBridgeCommand("site","army_upkeep",Args(),v).Cmd
            ??throw new Exception("The settler selection could not be translated.");

        run("R313 settler path advice preserves the rejection and issues no second order or path request",()=>
        {
            var v=Page();
            var r=Declined();
            var http=new ScriptedObservations();
            http.Add(new GameActionBatchResponse{Turn=9,EmpireIndex=2,TotalCommands=1,FailedCount=1,Results=[r]});
            http.Replies.Enqueue(new HttpResponseMessage(System.Net.HttpStatusCode.NotFound));
            using var bridge=new BridgeApiClient(new HttpClient(http){BaseAddress=new Uri("http://test.invalid")});
            var ctx=new ToolSessionContext(9,2,new(),bridge,null!,null!);
            var outcome=new SimulationOrderToolHandler().ExecuteAsync(ctx,new(){Id="site",Name="army_upkeep"},
                TurnToolCatalog.AllSpecs["army_upkeep"],Args(),v,default).GetAwaiter().GetResult();
            var (cmd,reply)=outcome.AuditedActions.Single();
            string first="ERROR [PlayerPathUnavailable] "+r.Message+original;
            Assert(cmd.ActionType==action && cmd.Parameters.Count==4 && cmd.Parameters["armyGuid"]=="81" &&
                cmd.Parameters["unitGuid"]=="82" && cmd.Parameters["tileIndex"]=="0" && cmd.Parameters["maxTurns"]=="3" &&
                http.Requests.Count(q=>q.StartsWith("POST ",StringComparison.Ordinal))==1 &&
                !http.Requests.Any(q=>q.Contains("route",StringComparison.OrdinalIgnoreCase)),
                "The original order or request count changed.");
            Assert(!outcome.Succeeded && outcome.ErrorCode==r.OrderResponse && reply.Message==r.Message &&
                reply.PathResultStatus=="Fail" && reply.OrderType=="" && reply.PostOrderResponse==null &&
                OrderAudit.Kind(reply)==OrderAudit.Rejected && OrderAudit.VerifiedActions([reply])==0 &&
                outcome.Feedback==first+hint && outcome.Feedback.Split('\n')[0]==first &&
                ToolDeliveryProof.Capture(outcome.Feedback,2,9,v,outcome.UpdatedView,"army_upkeep") is {} proof &&
                proof.HasFullBody(first+hint) && !proof.HasFullBody(first),
                "A path-only denial changed the verdict, first line or signed body.");
        });
        run("R313 settler advice stays with the chosen endpoint and horizon",()=>
        {
            var v=Page();var cmd=Command(v);var r=Declined(true);
            string first=SimulationOrderToolHandler.PathFailureDetail(cmd,r,v);
            Assert(first==original+hint && r.Message.StartsWith("Direct adjacent step failed",StringComparison.Ordinal),
                "A direct step was relabeled.");
            var args=Args();args["x"]="2";args["maxTurns"]="2";
            var next=SimulationOrderToolHandler.TranslateToBridgeCommand("later","army_upkeep",args,v).Cmd!;
            var accepted=new GameActionResultDto{ActionId="later",ActionType=action,Succeeded=true,
                OrderType="OrderGoToAndUseSettlerAbility",OrderResponse="Valid",PostOrderResponse="Valid",
                PostOrderResponseValue=1,PathResultStatus="Success",OutcomeKind=OrderOutcomeKind.Applied};
            Assert(next.Parameters["tileIndex"]=="2" && next.Parameters["maxTurns"]=="2" &&
                !SimulationOrderToolHandler.PathFailureDetail(next,accepted,v).Contains("map_route") &&
                SimulationOrderToolHandler.PathFailureDetail(next,r,v)==" Player path status Fail. Search horizon 2 turn(s)." &&
                first==SimulationOrderToolHandler.PathFailureDetail(cmd,r,v),
                "A later selection borrowed or changed the earlier hint.");
        });
        run("R313 settler advice cannot infer hidden tiles, uncertain members or route options",()=>
        {
            void Reject(Action<EmpireCompleteHumanView,GameActionCommandDto> edit)
            {
                var v=Page();var c=Command(v);edit(v,c);
                Assert(SimulationOrderToolHandler.PathFailureDetail(c,Declined(),v)==original,
                    "Unbound selection received route advice.");
            }
            foreach(int tile in new[]{0,1})
            {
                foreach(string sight in new[]{"Detected","ExploredFogged",""})
                    Reject((v,_)=>v.Map.ExploredHexTiles[tile].VisibilityState=sight);
                Reject((v,_)=>v.Map.ExploredHexTiles[tile].Row++);
                Reject((v,_)=>{v.Map.ExploredHexTiles.Add(v.Map.ExploredHexTiles[tile]);v.Map.ExploredTileCount++;});
            }
            Reject((v,_)=>v.Meta.BridgeVersion="0.6.19");
            Reject((v,_)=>v.Meta.EmpireIndex=1);
            Reject((v,_)=>v.Meta.LoadId="");
            Reject((v,_)=>v.Meta.SeatObservationSequence=null);
            Reject((v,_)=>v.UnavailableSections.Add("Domain8.Map"));
            Reject((v,_)=>v.Map.HexTilesIncluded=false);
            Reject((v,_)=>v.Military.OwnArmies[0].AvailableUnitTags.Clear());
            Reject((v,_)=>v.Military.OwnArmies[0].OwnCondition.OwnRosterVerified=false);
            Reject((v,_)=>v.Military.OwnArmies[0].UnitsTotalCount++);
            Reject((v,_)=>v.Military.OwnArmies.Add(new(){ArmyGuid=87,OwnerEmpireIndex=2,Units=[new(){UnitGuid=82}]}));
            Reject((v,_)=>v.Military.OwnArmies.Add(v.Military.OwnArmies[0]));
            Reject((_,c)=>c.Parameters["tileIndex"]="1");
            Reject((_,c)=>c.Parameters["unitGuid"]="83");
            Reject((_,c)=>c.Parameters["acceptDirectTransition"]="false");
            Reject((_,c)=>c.Parameters["armyGuid"]="081");
        });
        run("R313 only a bound public adjacent search failure can describe the untested founding action",()=>
        {
            var v=Page();var cmd=Command(v);
            void Reject(Action<GameActionResultDto> edit)
            {
                var r=Declined();edit(r);
                string detail=SimulationOrderToolHandler.PathFailureDetail(cmd,r,v);
                Assert(!detail.Contains("map_route") && !detail.Contains("Founding") && !detail.Contains('\n'),
                    "An incompatible receipt received a settler hint.");
            }
            Reject(r=>r.ActionId="other");
            Reject(r=>r.ActionType="move_army");
            Reject(r=>r.OrderType="OrderGoToAndUseSettlerAbility");
            Reject(r=>r.OrderResponse="Invalid");
            Reject(r=>r.PostOrderResponse="Invalid");
            Reject(r=>r.PostOrderResponseValue=0);
            Reject(r=>r.PathResultStatus=null);
            Reject(r=>r.Message=RouteDisclosure.UnconfirmedPath(false,null!,"Fail"));
            Reject(r=>r.Message+=" appended");
            Reject(r=>r.ValidationReadings=[]);
            Reject(r=>r.EngineFailureFlags=["Other"]);
            Reject(r=>r.SubmittedTargetTile=0);
            Reject(r=>r.IsTimeout=true);
            Reject(r=>r.OutcomeKind=OrderOutcomeKind.PendingOrUnverified);
            Reject(r=>r.Succeeded=true);
            cmd.ActionType="goto_and_cut_forest";
            var other=Declined();other.ActionType=cmd.ActionType;
            Assert(SimulationOrderToolHandler.PathFailureDetail(cmd,other,v)==original,"Unrelated path text changed.");
        });
        run("R313 only an explicit ready settler action qualifies the per-unit menu",()=>
        {
            var v=Page();
            var q=new ArmyUnitsActionRequestDto{Viewer=2,GameId=v.Meta.GameId,LoadId=v.Meta.LoadId,Turn=9,
                ArmyGuid=81,TargetTileIndex=0};
            var entry=new ArmyUnitActionEntryDto{ActionName="FoundCityWithSettler",IsValid=true,FailureFlags="None"};
            var reply=new ArmyUnitsActionResponseDto{Selection=q,SandboxFrame=42,RequestStatus="Completed",
                Succeeded=true,ArmyGuid=81,TargetTileIndex=0,TargetColumn=0,TargetRow=0,
                Units=[new(){UnitGuid=82,DefinitionName="Settler",Actions=[entry]}]};
            string Menu()=>EnginePanelInspector.FormatArmyActionsPanel(v,reply);
            const string note="FoundCityWithSettler Ready does not confirm a route.";
            const string legacy="for army-wide target/cost legality";
            Assert(ArmyActionsGuard.SafeResponse(v,v,q,reply) && Menu().Contains("Ready (1): [FoundCityWithSettler]") &&
                Menu().Contains(note) && Menu().Contains("Native RequestArmyUnitsAction checks each unit.") &&
                Menu().Contains("checks the current site.") && !Menu().Contains(legacy),
                "Ready was treated as route or remote placement approval.");
            entry.IsValid=false;entry.FailureFlags="DontHaveAbility";
            Assert(Menu().Contains(legacy) && !Menu().Contains(note),"A blocked action was labeled ready.");
            entry.IsValid=null;entry.FailureFlags=null;
            Assert(Menu().Contains(legacy) && !Menu().Contains(note),"An unknown action was labeled ready.");
            entry.IsValid=true;entry.FailureFlags="None";entry.ActionValue=33;
            Assert(!Menu().Contains(note),"The sentinel created an action.");
            entry.ActionValue=0;entry.ActionName="FoundCity";
            Assert(Menu().Contains(legacy) && !Menu().Contains(note),"A general city button became a settler check.");
            entry.ActionName="FoundCityWithSettler";v.Meta.BridgeVersion="0.6.19";
            Assert(Menu().Contains(legacy) && !Menu().Contains(note),"Historical menu text changed.");
        });
    }
}
