using HumankindArena.Contracts;
using HumankindArena.PlayerScope;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunR289AdjacentStepTests(Action<string,Action> run)
    {
        RunR295FogMoveMemory(run);
        const string fail="Direct adjacent step failed with native PathResultStatus=Fail (0 steps returned). No order sent.";
        const string missing="A complete player route could not be confirmed. No order sent.";
        const string constrained="Adjacent route search failed with native PathResultStatus=Fail (0 steps returned). No order sent.";
        const string hint=" Own army 641 at (1,0) on input F332. This failed step does not establish whether a detour is possible.";
        static (ToolSessionContext C,EmpireCompleteHumanView V,GameActionCommandDto Cmd,GameActionResultDto R) Sample()
        {
            var v=TacticalView(1);v.Military.ActiveBattles.Clear();
            v.Meta.BridgeVersion="0.6.20";v.Meta.EmpireGuid=7;v.Meta.IsAlive=true;v.Meta.IsReady=false;
            v.Meta.SeatObservationSequence=13;v.Meta.CapturedAtUtc=DateTimeOffset.UnixEpoch.AddMinutes(20);
            v.Military.OwnArmies=[new(){ArmyGuid=641,OwnerEmpireIndex=1,TileIndex=1,Column=1,Row=0,
                State="Idle",IsAutoExplore=false,IsLocked=false,MovementSpeed=4,UnitsTotalCount=1,
                OwnCondition=new(){OwnRosterVerified=true,IsLockedByBattle=false,HasGoToAction=false,CanFurtherGoToAction=false},
                Units=[new(){UnitGuid=642,HealthRatio=1,MovementRatio=0.5f}]}];
            v.Military.OwnArmyCount=v.Military.OwnArmiesTotalCount=1;
            v.Map.ExploredHexTiles[1].VisibleArmyGuid=641;
            var c=new ToolSessionContext(v.Meta.Turn,1,new(),null!,null!,null!){CurrentRoundIndex=2};
            var cmd=new GameActionCommandDto{ActionId="step",ActionType="move_army",
                Parameters=new(){["armyGuid"]="641",["tileIndex"]="0",["maxTurns"]="1"}};
            var r=new GameActionResultDto{ActionId="step",ActionType="move_army",OrderResponse="PlayerPathUnavailable",
                Succeeded=false,IsTimeout=false,OutcomeKind=OrderOutcomeKind.Failed,PathResultStatus="Fail",Message=fail};
            return (c,v,cmd,r);
        }
        run("R298 adjacent denial retains the native status for a constrained selection",()=>{
            foreach(var option in new[]{"forcedPenultimateTile","acceptDirectTransition"})
            {
                var (ctx,v,_,r)=Sample();
                // (0,1) on the offset second row borders both (1,0) and (0,0).
                v.Map.ExploredHexTiles.Add(new(){TileIndex=12,Column=0,Row=1,VisibilityState="LiveVisible"});
                v.Map.ExploredTileCount++;v.Map.VisibleTileCount++;
                var args=new Dictionary<string,string>{{"armyId","641"},{"x","0"},{"y","0"},{"maxTurns","1"},
                    {option,option=="forcedPenultimateTile"?"12":"false"}};
                var request=SimulationOrderToolHandler.TranslateToBridgeCommand("step","move_army",args,v).Cmd
                    ??throw new Exception("A legal movement selection was lost.");
                var cmd=CommandPreFlightSanitizer.SanitizeBatch(v,[request]).SanitizedCommands.Single();
                Assert(SimulationOrderToolHandler.ValidateAgainstLiveState(cmd,v)==null &&
                    cmd.Parameters.Count==4 && cmd.Parameters[option]==args[option] &&
                    cmd.Parameters["armyGuid"]=="641" && cmd.Parameters["tileIndex"]=="0","Selection changed.");
                Assert(PlayerRouteInput.Parse(cmd.Parameters,out var selected,out _),"Invalid route selection.");
                var actual=new RouteOptions{MaxTurns=1,AcceptDirectTransition=option=="forcedPenultimateTile",
                    ForcedPenultimateTile=option=="forcedPenultimateTile"?12:null};
                Assert(RouteDisclosure.SameOptions(selected!,actual),"Options were not echoed.");
                r.Message=RouteDisclosure.UnconfirmedPath(true,actual,r.PathResultStatus);
                string body="ERROR [PlayerPathUnavailable] "+r.Message+SimulationOrderToolHandler.PathFailureDetail(cmd,r,v);
                Assert(r.Message==constrained && body.Contains("Player path status Fail.") && body.Contains("range:641:1") &&
                    !body.Contains("Direct adjacent") && !body.Contains("missing path status") &&
                    PlainMoveRead.Capture(ctx,v,"step",cmd)==null && r.PathResultStatus=="Fail" &&
                    r.PostOrderResponse==null && OrderAudit.Kind(r)==OrderAudit.Rejected && OrderAudit.VerifiedActions([r])==0 &&
                    ToolDeliveryProof.Capture(body,1,v.Meta.Turn,v,v)?.HasFullBody(body)==true,"Wrong denial scope.");
                if(option=="forcedPenultimateTile")
                {
                    v.Map.ExploredHexTiles[^1].VisibilityState="ExploredFogged";
                    Assert(SimulationOrderToolHandler.ValidateAgainstLiveState(cmd,v)?.Contains("WaypointNotVisible")==true,
                        "A hidden approach was accepted.");
                    v.Map.ExploredHexTiles[^1].VisibilityState="LiveVisible";
                }
                v.Map.ExploredHexTiles[0].VisibilityState="ExploredFogged";
                Assert(SimulationOrderToolHandler.ValidateAgainstLiveState(cmd,v)?.Contains("EndpointNotVisible")==true,
                    "A conditional request could probe a hidden destination.");
            }
        });
        run("R298 adjacent wording requires the effective cursor setting and a failure verdict",()=>{
            var actual=new RouteOptions{MaxTurns=1};
            bool Label(string status="Fail")=>RouteDisclosure.DirectStepLabel(actual,status);
            Assert(!Label(),"An unknown cursor default allowed direct wording.");
            actual.AcceptDirectTransition=true;
            Assert(Label() && !Label("BadContext") && !Label("Success") && !Label("Unset"),"Wrong native verdict.");
            actual.ForcedPenultimateTile=0;
            Assert(!Label(),"A forced tile at index zero was treated as absent.");
            actual.AcceptDirectTransition=false;
            Assert(!Label(),"A forced approach with a disabled shortcut was described as direct.");
            actual.ForcedPenultimateTile=null;
            Assert(!Label(),"A disabled shortcut was described as direct.");
        });
        run("R298 the bridge chooses wording only after the existing disclosure gate",()=>{
            string code=V065Source("src/HumankindLLMBridge/Orders/MilitaryAndCombatOrdersRoutePreview.cs");
            int scope=code.IndexOf("bool directAdjFail=!visible && DirectAdjacentFailureVisible(",StringComparison.Ordinal);
            int verdict=code.IndexOf("if (visible || directAdjFail)activeCommand.PathResult=request.PathResultStatus.ToString();",StringComparison.Ordinal);
            int label=code.IndexOf("RouteDisclosure.UnconfirmedPath(directAdjFail,",StringComparison.Ordinal);
            int effective=code.IndexOf("directAdjFail ? EffectiveOptions(request) : null,activeCommand.PathResult)",StringComparison.Ordinal);
            Assert(scope>=0 && verdict>scope && label>verdict && effective>label,
                "The display guard changed disclosure or was bypassed.");
        });
        run("R298 invisible and unbound denials never borrow the public failure marker",()=>{
            var actual=new RouteOptions{MaxTurns=1,AcceptDirectTransition=true};
            Assert(RouteDisclosure.UnconfirmedPath(true,actual,"Fail")==fail,"The direct refusal changed.");
            foreach(bool direct in new[]{true,false})
            {
                actual.AcceptDirectTransition=direct;
                Assert(RouteDisclosure.UnconfirmedPath(false,actual,"Fail")==missing,"A hidden result revealed Fail.");
                foreach(string status in new[]{"","BadContext","Success","Unset","Waiting","6","fail"})
                    Assert(RouteDisclosure.UnconfirmedPath(true,actual,status)==missing,"Unknown status exposed as Fail.");
            }
            actual.MaxTurns=0;
            Assert(RouteDisclosure.UnconfirmedPath(true,actual,"Fail")==missing,"An invalid horizon supplied a verdict.");
            actual.MaxTurns=1;actual.ForcedPenultimateTile=-1;
            Assert(RouteDisclosure.UnconfirmedPath(true,actual,"Fail")==missing,"An invalid waypoint supplied a verdict.");
            actual.ForcedPenultimateTile=null;actual.AcceptDirectTransition=null;
            Assert(RouteDisclosure.UnconfirmedPath(true,actual,"Fail")==missing &&
                RouteDisclosure.UnconfirmedPath(true,null!,"Fail")==missing &&
                RouteDisclosure.UnconfirmedPath(false,null!,null!)==missing,"Missing options supplied a native reading.");
        });
        run("R298 move_reinforce keeps the public zero-step status and never claims admission",()=>{
            static bool PathOnly(string text)=>text.StartsWith("ERROR [PlayerPathUnavailable] ",StringComparison.Ordinal) &&
                text.Contains("PathResultStatus=Fail") && text.Contains("No order sent.") &&
                text.Contains("Battle admission was not tested.") && !text.Contains("SUCCESS:");
            foreach(string option in new[]{"forcedPenultimateTile","acceptDirectTransition"})
            {
                // This own candidate is outside the battle on tile 8. Tile 9 is a visible edge.
                // Tile 15 borders both tiles on this six-column map.
                var frame=new JoinRead288();
                var v=frame.Before;
                v.Map.ExploredHexTiles.Add(new(){TileIndex=15,Column=3,Row=2,VisibilityState="LiveVisible"});
                v.Map.TotalWorldTiles=24;v.Map.VisibleTileCount=3;v.Map.ExploredTileCount=3;
                var args=new Dictionary<string,string>{{"armyId","21"},{"battleId","55"},{"op","move_reinforce"},
                    {"x","3"},{"y","1"},{"maxTurns","1"},{option,option=="forcedPenultimateTile"?"15":"false"}};
                var actual=new RouteOptions{MaxTurns=1,AcceptDirectTransition=option=="forcedPenultimateTile",
                    ForcedPenultimateTile=option=="forcedPenultimateTile"?15:null};
                var local=new GameActionResultDto{ActionId="approach",ActionType="goto_and_join_battle",
                    OrderResponse="PlayerPathUnavailable",PathResultStatus="Fail",OutcomeKind=OrderOutcomeKind.Failed};
                local.Message=RouteDisclosure.UnconfirmedPath(true,actual,local.PathResultStatus);
                var http=new ScriptedObservations();
                http.Add(new GameActionBatchResponse{Turn=3,EmpireIndex=0,TotalCommands=1,FailedCount=1,Results=[local]});
                http.Replies.Enqueue(new HttpResponseMessage(System.Net.HttpStatusCode.NotFound));
                using var bridge=new BridgeApiClient(new HttpClient(http){BaseAddress=new Uri("http://test.invalid")});
                var ctx=new ToolSessionContext(3,0,new(),bridge,null!,null!);
                var result=new SimulationOrderToolHandler().ExecuteAsync(ctx,new(){Id="approach",Name="army_upkeep"},
                    TurnToolCatalog.AllSpecs["army_upkeep"],args,v,default).GetAwaiter().GetResult();
                // One in-memory bridge submission, no game order and no fallback join.
                var (cmd,reply)=result.AuditedActions.Single();
                Assert(http.Requests.Count(x=>x.StartsWith("POST ",StringComparison.Ordinal))==1 &&
                    cmd.ActionType==local.ActionType && cmd.Parameters["armyGuid"]=="21" && cmd.Parameters["battleGuid"]=="55" &&
                    cmd.Parameters["tileIndex"]=="9" && cmd.Parameters[option]==args[option] &&
                    PlayerRouteInput.Parse(cmd.Parameters,out var selected,out _) &&
                    RouteDisclosure.SameOptions(selected!,actual),"The selected approach changed before dispatch.");
                Assert(!result.Succeeded && result.ErrorCode==local.OrderResponse && reply.PathResultStatus=="Fail" &&
                    reply.OrderType=="" && reply.PostOrderResponse==null && reply.PostOrderResponseValue==null &&
                    !reply.IsTimeout && OrderAudit.Kind(reply)==OrderAudit.Rejected && OrderAudit.VerifiedActions([reply])==0,
                    "A failed path became a posted order.");
                // These case-sensitive tokens are also required by TransferAudit's PathOnly check.
                string body=result.Feedback;
                Assert(reply.Message==constrained && body.StartsWith("ERROR [PlayerPathUnavailable] "+constrained,StringComparison.Ordinal) &&
                    PathOnly(body) && !PathOnly(body.Replace(constrained,missing)) &&
                    body.Contains("range:21:1") && !body.Contains("Direct adjacent step") &&
                    ToolDeliveryProof.Capture(body,0,3,v,result.UpdatedView,"army_upkeep")?.HasFullBody(body)==true,
                    "The move-and-join receipt lost its public failure or claimed a direct step.");
            }
        });
        run("R289 adjacent step names this input without certifying a detour",()=>{
            var (ctx,v,cmd,r)=Sample();
            var read=PlainMoveRead.Capture(ctx,v,"step",cmd)??throw new Exception("No scoped input");
            string detail=SimulationOrderToolHandler.PathFailureDetail(cmd,r,v);
            string suffix=read.Hint(ctx,v,"step",cmd,r);
            string body="ERROR [PlayerPathUnavailable] "+r.Message+detail+suffix;
            Assert(suffix==hint && body.Contains("Pathfinding to (0,0) failed before an order was posted") &&
                body.Contains("range:641:1") && body.Contains("No order sent.") && !body.Contains("retry") &&
                !body.Contains("unreachable") && !body.Contains("map_route(") && !body.Contains("withheld"),"Adjacent denial lost its scope");
            Assert(ToolDeliveryProof.Capture(body,1,v.Meta.Turn,v,v)?.HasFullBody(body)==true &&
                cmd.Parameters.Count==3 && r.Message==fail && !r.Succeeded,"Signed original refusal changed");
        });
        run("R289 adjacent step is separate from a withheld route and stale origins",()=>{
            var (ctx,v,cmd,r)=Sample();
            var read=PlainMoveRead.Capture(ctx,v,"step",cmd)??throw new Exception("No scoped input");
            string Hint()=>read.Hint(ctx,v,"step",cmd,r);
            r.Message=missing;r.PathResultStatus=null;
            Assert(Hint().StartsWith(" Optional read-only map_route(",StringComparison.Ordinal) &&
                !Hint().Contains("failed step"),"Withheld route classified as a failed adjacent step");
            r.PathResultStatus="Fail";Assert(Hint()=="","Fail with another message");
            r.Message=fail;r.PathResultStatus=null;Assert(Hint()=="","Text alone supplied a verdict");
            r.PathResultStatus="Fail";r.IsTimeout=true;Assert(Hint()=="","Timeout");r.IsTimeout=false;
            r.PostOrderResponse="Valid";Assert(Hint()=="","Posted");r.PostOrderResponse=null;
            r.PostOrderResponseValue=1;Assert(Hint()=="","Native response");r.PostOrderResponseValue=null;
            r.OrderType="OrderGoTo";Assert(Hint()=="","Constructed order");r.OrderType="";
            r.OrderResponse="Invalid";Assert(Hint()=="","Different refusal");r.OrderResponse="PlayerPathUnavailable";
            r.OutcomeKind=OrderOutcomeKind.PendingOrUnverified;Assert(Hint()=="","Pending");
            r.OutcomeKind=OrderOutcomeKind.Failed;
            r.ValidationFrame=332;Assert(Hint()=="","Validation took place");r.ValidationFrame=null;
            r.ActionId="other";Assert(Hint()=="","Wrong order");r.ActionId="step";
            ctx.CurrentRoundIndex++;Assert(Hint()=="","Later round");ctx.CurrentRoundIndex--;
            ctx.ReplyOnlyGuidance=true;Assert(Hint()=="","Reply only");ctx.ReplyOnlyGuidance=false;
            ctx.NeedsFreshViewBeforeNextMutation=true;Assert(Hint()=="","Needs refresh");ctx.NeedsFreshViewBeforeNextMutation=false;
            v.Meta.SeatObservationSequence++;Assert(Hint()=="","Later read");v.Meta.SeatObservationSequence--;
            v.Meta.LoadId="second";Assert(Hint()=="","Reload");v.Meta.LoadId="current";
            var own=v.Military.OwnArmies[0];
            own.TileIndex=2;own.Column=2;v.Map.ExploredHexTiles[1].VisibleArmyGuid=0;v.Map.ExploredHexTiles[2].VisibleArmyGuid=641;
            Assert(Hint()=="","Changed origin on reused input");
            own.TileIndex=1;own.Column=1;v.Map.ExploredHexTiles[1].VisibleArmyGuid=641;v.Map.ExploredHexTiles[2].VisibleArmyGuid=0;
            v.Military.OwnArmies[0].Units[0].UnitGuid=643;Assert(Hint()=="","Changed member");
            v.Military.OwnArmies[0].Units[0].UnitGuid=642;
            v.Map.ExploredHexTiles[0].VisibilityState="ExploredFogged";Assert(Hint()=="","Changed sight");
            v.Map.ExploredHexTiles[0].VisibilityState="LiveVisible";
            Assert(Hint()==hint,"Restored baseline");
        });
        run("R289 adjacent step cannot borrow another selection or expand a hidden read",()=>{
            var (ctx,v,cmd,r)=Sample();
            string Hint()=>PlainMoveRead.Capture(ctx,v,"step",cmd)?.Hint(ctx,v,"step",cmd,r)??"";
            cmd.Parameters.Add("acceptDirectTransition","true");Assert(Hint()=="","Changed options");
            cmd.Parameters.Remove("acceptDirectTransition");
            cmd.Parameters["maxTurns"]="2";Assert(Hint()=="","Wrong horizon");cmd.Parameters["maxTurns"]="1";
            var a=v.Military.OwnArmies[0];
            a.TileIndex=2;a.Column=2;v.Map.ExploredHexTiles[1].VisibleArmyGuid=0;
            v.Map.ExploredHexTiles[2].VisibleArmyGuid=641;
            Assert(Hint()=="","Nonadjacent denial");
            a.TileIndex=1;a.Column=1;v.Map.ExploredHexTiles[1].VisibleArmyGuid=641;
            v.Map.ExploredHexTiles[2].VisibleArmyGuid=0;
            v.Map.ExploredHexTiles[0].VisibleArmyGuid=87;Assert(Hint()=="","Occupied target");
            v.Map.ExploredHexTiles[0].VisibleArmyGuid=0;
            v.Military.VisibleForeignArmies.Add(new(){ArmyGuid=87,OwnerEmpireIndex=2,TileIndex=0});
            Assert(Hint()=="","Foreign contact despite absent marker");v.Military.VisibleForeignArmies.Clear();
            a.OwnCondition.HasGoToAction=true;Assert(Hint()=="","Active route");a.OwnCondition.HasGoToAction=false;
            a.ViewerBattleSlot=0;Assert(Hint()=="","Battle slot");a.ViewerBattleSlot=null;
            a.IsRetreating=true;Assert(Hint()=="","Retreat");a.IsRetreating=false;
            a.OwnCondition.OwnRosterVerified=false;Assert(Hint()=="","Unverified roster");a.OwnCondition.OwnRosterVerified=true;
            v.Map.ExploredHexTiles.Add(v.Map.ExploredHexTiles[0]);Assert(Hint()=="","Duplicate destination");
            v.Map.ExploredHexTiles.RemoveAt(v.Map.ExploredHexTiles.Count-1);
            v.Meta.EmpireIndex=2;Assert(Hint()=="","Wrong viewer");v.Meta.EmpireIndex=1;
            v.Meta.BridgeVersion="0.6.19";Assert(Hint()=="","Legacy version");
        });
    }
}
