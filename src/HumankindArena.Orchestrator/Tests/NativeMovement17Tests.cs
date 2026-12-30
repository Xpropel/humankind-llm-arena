using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunNativeMovement17Tests(Action<string,Action> Run)
    {
        static EmpireCompleteHumanView Position()
        {
            var view=FieldView();
            var source=view.Military.OwnArmies.Single();
            source.UnitsTotalCount=source.Units.Count;
            source.GoToDestinationTileIndex=2;
            source.Units[0].MovementRatio=0;
            source.Units[1].MovementRatio=0.00001f;
            view.Military.ArmyMaximumSize=1;
            view.Military.OwnArmies.Add(new(){OwnerEmpireIndex=1,ArmyGuid=44,TileIndex=1,
                Column=1,Row=0,IsOnWater=true,UnitsTotalCount=1,Units=[new(){UnitGuid=41}]});
            var tile=view.Map.ExploredHexTiles[1];
            tile.IsWater=true;
            tile.NodeFlags="Unknown";
            tile.Elevation=7;
            return view;
        }

        Run("Player movement and transfer choices reach the native validator once with no substituted order",()=>
        {
            var view=Position();
            void Declined(string tool,string action,Dictionary<string,string> args,Dictionary<string,string> expected)
            {
                var http=new ScriptedObservations();
                http.Add(new GameActionBatchResponse {Turn=127,EmpireIndex=1,TotalCommands=1,FailedCount=1,
                    Results=[new(){ActionId="selected",ActionType=action,OrderResponse="Invalid",
                        PostOrderResponse="Invalid",Message="Rejected at dispatch",EngineFailureFlags=["NativeFailure"]}]});
                http.Replies.Enqueue(new HttpResponseMessage(System.Net.HttpStatusCode.NotFound));
                using var bridge=new BridgeApiClient(new HttpClient(http){BaseAddress=new Uri("http://test.invalid")});
                var ctx=new ToolSessionContext(view.Meta.Turn,view.Meta.EmpireIndex,new ArenaMatchConfig(),bridge,null!,null!);
                var result=new SimulationOrderToolHandler().ExecuteAsync(ctx,new(){Id="selected",Name=tool},
                    TurnToolCatalog.AllSpecs[tool],args,view,default).GetAwaiter().GetResult();
                Assert(!result.Succeeded && result.ErrorCode=="Invalid" && result.Feedback.Contains("NativeFailure") &&
                    http.Requests.Count(r=>r.StartsWith("POST "))==1 && result.AuditedActions.Count==1,result.Feedback);
                var sent=result.AuditedActions.Single().Cmd;
                Assert(sent.ActionType==action && sent.Parameters.Count==expected.Count &&
                    expected.All(pair=>sent.Parameters.GetValueOrDefault(pair.Key)==pair.Value),
                    "The submitted action, route, unit order or receiver diverged from the player's choice.");
            }
            Declined("move_army","move_army",
                new(){{"armyId","33"},{"x","1"},{"y","0"},{"acceptFriendlyAtDestination","true"},
                    {"acceptHostileAtDestination","false"},{"maxTurns","3"},{"forcedPenultimateTile","0"}},
                new(){{"armyGuid","33"},{"tileIndex","1"},{"acceptFriendlyAtDestination","true"},
                    {"acceptHostileAtDestination","false"},{"maxTurns","3"},{"forcedPenultimateTile","0"}});
            Declined("move_army","move_army",
                new(){{"armyId","33"},{"x","2"},{"y","0"},{"maxTurns","4"},{"acceptHostileAtDestination","true"}},
                new(){{"armyGuid","33"},{"tileIndex","2"},{"maxTurns","4"},{"acceptHostileAtDestination","true"}});
            Declined("army_transfer","split_army",
                new(){{"armyId","33"},{"op","split"},{"units","31"},{"x","1"},{"y","0"}},
                new(){{"armyGuid","33"},{"unitGuids","31"},{"tileIndex","1"}});
            Declined("army_transfer","transfer_units",
                new(){{"armyId","33"},{"op","merge"},{"targetArmyId","44"},{"units","32,31"}},
                new(){{"sourceArmyGuid","33"},{"targetArmyGuid","44"},{"unitGuids","32,31"}});
        });

        Run("Native movement keeps the requested endpoint and validates forced waypoints in the acting seat",()=>
        {
            var v=Position();
            var order=new GameActionCommandDto{ActionType="move_army",
                Parameters=new(){{"armyGuid","33"},{"tileIndex","0"},{"maxTurns","1"}}};
            var p=order.Parameters;
            bool Accept()=>SimulationOrderToolHandler.ValidateAgainstLiveState(order,v)==null;
            Assert(Accept(),"A current-position destination was replaced by a local no-op decision.");
            p["tileIndex"]="119";
            Assert(Accept(),"Exploration through the player cursor requires only an in-bounds endpoint.");
            p["tileIndex"]="120";
            Assert(!Accept(),"Out-of-map endpoint accepted.");
            p["tileIndex"]="2";
            p["forcedPenultimateTile"]="3";
            Assert(!Accept(),"A fogged tile was accepted as a forced waypoint.");
            p["forcedPenultimateTile"]="1";
            Assert(Accept(),"A visible forced waypoint was hidden.");
            p["acceptFriendlyAtDestination"]="1";
            Assert(!Accept(),"A malformed route switch was converted.");
            p.Remove("acceptFriendlyAtDestination");
            p.Remove("maxTurns");
            Assert(!Accept(),"A movement limit was inferred.");
            p["maxTurns"]="2";
            v.Military.OwnArmies[0].OwnerEmpireIndex=3;
            Assert(!Accept(),"A foreign source was accepted.");
            v.Military.OwnArmies[0].OwnerEmpireIndex=1;
            v.Military.OwnArmies.Add(v.Military.OwnArmies[0]);
            Assert(!Accept(),"A duplicate actor was resolved arbitrarily.");
        });

        Run("Native split and merge require current unique membership, visibility and distinct own formations",()=>
        {
            var v=Position();
            var split=new Dictionary<string,string>{{"armyGuid","33"},{"unitGuids","31"},{"tileIndex","2"}};
            var merge=new Dictionary<string,string>{{"sourceArmyGuid","33"},{"unitGuids","31"},{"targetArmyGuid","44"}};
            bool Split()=>SimulationOrderToolHandler.ValidateSplitArmyPreflight(v,split)==null;
            bool Merge()=>SimulationOrderToolHandler.ValidateTransferUnitsPreflight(v,merge)==null;
            Assert(Split() && Merge(),"Estimated distance or a stack rule suppressed native validation.");
            foreach(string invalid in new[]{"","0","31,31","31,","31,,32","31,invalid","41","31,41"})
            {
                split["unitGuids"]=merge["unitGuids"]=invalid;
                Assert(!Split() && !Merge(),"Invalid selection reached the native order: "+invalid);
            }
            split["unitGuids"]=merge["unitGuids"]="31";
            split["tileIndex"]="3";
            Assert(!Split(),"A fogged split destination was accepted.");
            split["tileIndex"]="2";
            merge["targetArmyGuid"]="33";
            Assert(!Merge(),"Transfer to the source was allowed.");
            merge["targetArmyGuid"]="44";
            var dst=v.Military.OwnArmies[1];
            dst.OwnerEmpireIndex=3;
            Assert(!Merge(),"Foreign receiver accepted.");
            dst.OwnerEmpireIndex=1;
            dst.Units.Add(new(){UnitGuid=31});
            Assert(!Split() && !Merge(),"A unit simultaneously in two armies was selected.");
        });

        Run("Split and transfer receipts must account for both exact rosters, including dissolution of the source",()=>
        {
            foreach (bool split in new[]{true,false})
            {
                var before=Position();
                var after=Position();
                after.Meta.SandboxFrame++;
                var cmd=new GameActionCommandDto{ActionId="change",ActionType=split?"split_army":"transfer_units",
                    Parameters=split?new(){{"armyGuid","33"},{"unitGuids","31"},{"tileIndex","1"}}:
                        new(){{"sourceArmyGuid","33"},{"targetArmyGuid","44"},{"unitGuids","31"}}};
                var receipt=new GameActionResultDto{ActionId=cmd.ActionId,ActionType=cmd.ActionType,Succeeded=true,
                    OrderType=split?"OrderSplitArmy":"OrderTransferUnits",OrderResponse="Valid",PostOrderResponse="Valid",PostOrderResponseValue=1};
                OrderOutcomeKind Status()=>SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1,cmd,receipt,before,after).Outcome;
                var armies=after.Military.OwnArmies;
                var source=armies[0];
                if (split)armies.Add(new(){ArmyGuid=55,OwnerEmpireIndex=1,TileIndex=1,Column=1});
                foreach(var stack in before.Military.OwnArmies.Concat(armies))stack.OwnCondition=new(){OwnRosterVerified=true};
                var receiver=armies.Last();
                receiver.Units.Add(new(){UnitGuid=999});
                receiver.UnitsTotalCount=receiver.Units.Count;
                Assert(Status()==OrderOutcomeKind.PendingOrUnverified,"An unrelated recruitment proved transfer.");
                receiver.Units[^1].UnitGuid=31;
                Assert(Status()==OrderOutcomeKind.PendingOrUnverified,"A unit was simultaneously in both formations.");
                source.Units.RemoveAt(0);
                source.UnitsTotalCount=1;
                Assert(Status()==OrderOutcomeKind.Applied,"The complete requested transfer was not recognised.");
                receipt.ActionId="other";
                Assert(Status()==OrderOutcomeKind.PendingOrUnverified,"Another order's receipt proved this transfer.");
                receipt.ActionId=cmd.ActionId;
                receipt.PostOrderResponse=null;
                Assert(Status()==OrderOutcomeKind.PendingOrUnverified,"Missing native response was treated as valid.");
                receipt.PostOrderResponse="Valid";
                after.Meta.SandboxFrame--;
                Assert(Status()==OrderOutcomeKind.PendingOrUnverified,"A duplicate frame proved transfer.");
                after.Meta.SandboxFrame++;
                if (split)
                {
                    receiver.TileIndex=receiver.Column=2;
                    Assert(Status()==OrderOutcomeKind.PendingOrUnverified,"Another split position was accepted.");
                }
                else
                {
                    receiver.ArmyGuid=56;
                    Assert(Status()==OrderOutcomeKind.PendingOrUnverified,"A different receiving army was credited.");
                    receiver.ArmyGuid=44;
                    cmd.Parameters["unitGuids"]="31,32";
                    receiver.Units.Add(source.Units.Single());
                    receiver.UnitsTotalCount++;
                    armies.Remove(source);
                    Assert(Status()==OrderOutcomeKind.Applied,"Full transfer was lost when the source dissolved.");
                }
                receipt.Succeeded=false;
                Assert(Status()==OrderOutcomeKind.Failed,"Unrelated changes superseded an engine rejection.");
            }
        });
    }
}
