using System.Text.Json;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunMovement11Tests(Action<string,Action> Run)
    {
        static ArmyCompleteState Stack(ulong id,int tile,params ulong[] members)=>new()
        {
            ArmyGuid=id,TileIndex=tile,Column=tile,Row=0,OwnerEmpireIndex=1,IsLocked=false,
            UnitsTotalCount=members.Length,Units=members.Select(n=>new UnitCompleteState{UnitGuid=n}).ToList(),
            OwnCondition=new(){OwnRosterVerified=true}
        };
        static EmpireCompleteHumanView View(int frame,params ArmyCompleteState[] armies)
        {
            var v=TacticalView();
            v.Meta.BridgeVersion=ArenaRelease.Current;
            v.Meta.SandboxFrame=frame;v.Meta.IsAlive=true;
            v.Military.ActiveBattles.Clear();
            v.Military.OwnArmies=armies.ToList();
            v.Military.OwnArmies.Add(Stack(987654,2,987655));
            v.Military.VisibleForeignArmies=[new(){OwnerEmpireIndex=2,ArmyGuid=988888}];
            return v;
        }
        static GameActionCommandDto Split()=>new(){ActionId="selected",ActionType="split_army",
            Parameters=new(){{"armyGuid","11"},{"unitGuids","2"},{"tileIndex","1"}}};
        static GameActionResultDto Ticket(GameActionCommandDto c)=>new(){ActionId=c.ActionId,ActionType=c.ActionType,
            OrderType=c.ActionType=="split_army"?"OrderSplitArmy":"OrderTransferUnits",
            OrderResponse="Valid",PostOrderResponse="Valid",PostOrderResponseValue=1,Succeeded=true};
        static PlayerOrderObservation? Journal(GameActionCommandDto c,EmpireCompleteHumanView a,EmpireCompleteHumanView b,
            GameActionResultDto? ticket=null)=>PlayerOrderObservation.Capture(1,127,a,
                new ToolProcessOutcome(false,"PRIVATE",[(c,ticket??Ticket(c))],b));
        static JsonElement? Transfer(JsonElement? slice)=>slice is {} row &&
            row.GetProperty("Selections") is {ValueKind:JsonValueKind.Array} choices &&
            choices[0].ValueKind==JsonValueKind.Object && choices[0].TryGetProperty("OwnTransfer",out var transfer)
            ? transfer : null;
        static string? Members(JsonElement? slice,string kind)=>Transfer(slice) is {} t &&
            t.GetProperty(kind) is {ValueKind:JsonValueKind.Object} side ? side.GetProperty("Members").GetRawText() : null;
        static (OrderOutcomeKind Outcome,string Feedback) Decide(GameActionCommandDto c,EmpireCompleteHumanView a,
            EmpireCompleteHumanView b,GameActionResultDto? ticket=null)=>
            SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1,c,ticket??Ticket(c),a,b);

        Run("Movement11 split journals preserve selected own rosters and exact changes only",()=>
        {
            var c=Split();c.Parameters["unitGuids"]="4,3,2";
            var a=View(22,Stack(11,0,4,1,2,3));
            var b=View(24,Stack(11,0,1),Stack(12,1,3,2,4));
            var j=Journal(c,a,b)!;
            var text=JsonSerializer.Serialize(j);
            Assert(j.InputFrame==22 && j.ReturnedFrame==24 && Members(j.Input,"Source")=="[4,1,2,3]" &&
                Members(j.Input,"Receiver")==null && Members(j.Returned,"Source")=="[1]" &&
                Members(j.Returned,"Receiver")=="[3,2,4]" && Transfer(j.Returned)?.GetProperty("ReceiverListedAtInput").GetBoolean()==false &&
                !text.Contains("PRIVATE") && !text.Contains("98765") && !text.Contains("988888") &&
                Decide(c,a,b).Outcome==OrderOutcomeKind.Applied,"Both selected rosters, exact arrival or privacy check failed.");
            b.Military.OwnSquadrons.Add(new(){OwnerEmpireIndex=1,SquadronGuid=60,Units=null});
            Assert(Decide(c,a,b).Outcome==OrderOutcomeKind.Applied &&
                Members(Journal(c,a,b)?.Returned,"Receiver")=="[3,2,4]","Unrelated air row suppressed exact transfer.");
        });
        Run("Movement11 extra members explain pending without asserting a cause or a completed split",()=>
        {
            var a=View(22,Stack(11,0,1,2));var b=View(24,Stack(11,0,1),Stack(12,1,2,3,4));var c=Split();
            var status=Decide(c,a,b);
            Assert(status.Outcome==OrderOutcomeKind.PendingOrUnverified && status.Feedback.Contains("army 12") &&
                status.Feedback.Contains("2 other unit") && status.Feedback.Contains("Do not resubmit") &&
                Members(Journal(c,a,b)?.Returned,"Receiver")=="[2,3,4]","An extra member was hidden or interpreted as an order effect.");
            var wrong=Ticket(c);wrong.ActionId="other";
            Assert(Journal(c,a,b,wrong)==null && !Decide(c,a,b,wrong).Feedback.Contains("army 12"),"Mismatched receipt.");
            var missing=Ticket(c);missing.PostOrderResponse=null;
            Assert(Decide(c,a,b,missing).Outcome==OrderOutcomeKind.PendingOrUnverified &&
                !Decide(c,a,b,missing).Feedback.Contains("army 12"),"Missing acknowledgement became a diagnosis.");
            var failed=Ticket(c);failed.Succeeded=false;
            Assert(Decide(c,a,b,failed).Outcome==OrderOutcomeKind.Failed,"A rejected order was promoted.");
        });
        Run("Movement11 no late, stale, crossed, obscured or unrelated receiver can complete the journal",()=>
        {
            var a=View(22,Stack(11,0,1,2));var c=Split();
            EmpireCompleteHumanView Moved()=>View(24,Stack(11,0,1),Stack(12,1,2,3,4));
            Assert(Members(Journal(c,a,Moved())?.Returned,"Receiver")=="[2,3,4]","Missing valid control.");
            foreach(Action<EmpireCompleteHumanView> change in new Action<EmpireCompleteHumanView>[] {
                v=>v.Meta.Turn++,v=>v.Meta.GameId="other",v=>v.Meta.LoadId="reloaded",v=>v.Meta.EmpireIndex=3,
                v=>v.Meta.WorldSeed=33,v=>v.Meta.SandboxFrame=22,v=>v.Meta.SandboxFrame=17,v=>v.Meta.IsAlive=false,
                v=>v.UnavailableSections.Add("Domain9.Military"),v=>v.Military.OwnArmies[1].OwnerEmpireIndex=2,
                v=>v.Military.OwnArmies[1].Units[0].UnitGuid=7,v=>v.Military.OwnArmies[1].UnitsTotalCount=4,
                v=>v.Military.OwnArmies[1].OwnCondition.OwnRosterVerified=false,
                v=>v.Military.OwnArmies[1].Column=2,v=>v.Military.OwnArmies.Add(Stack(13,2,2)),
                v=>v.Map.ExploredHexTiles[1].VisibilityState="ExploredFogged",v=>v.Map.ExploredHexTiles.Add(v.Map.ExploredHexTiles[1])
            })
            {
                var b=Moved();change(b);
                Assert(Members(Journal(c,a,b)?.Returned,"Receiver")==null && !Decide(c,a,b).Feedback.Contains("army 12"),
                    "Stale or mismatched receiver entered the evidence.");
            }
            var x=Moved();var other=Split();other.ActionId="second";
            var several=PlayerOrderObservation.Capture(1,127,a,new ToolProcessOutcome(false,"",[(c,Ticket(c)),(other,Ticket(other))],x));
            Assert(Transfer(several?.Input)==null && Transfer(several?.Returned)==null,"A batch became one ordered transition.");
        });
        Run("Movement11 exact and unverified rosters, explicit receivers and land-air aliases remain distinct",()=>
        {
            var a=View(22,Stack(11,0,1,2));var b=View(24,Stack(11,0,1),Stack(12,1,2));var c=Split();
            Assert(Decide(c,a,b).Outcome==OrderOutcomeKind.Applied,"Missing exact control.");
            b.Military.OwnArmies[1].OwnCondition.OwnRosterVerified=false;
            Assert(Decide(c,a,b).Outcome==OrderOutcomeKind.PendingOrUnverified && Members(Journal(c,a,b)?.Returned,"Receiver")==null,
                "Native inconsistent roster was accepted.");
            b.Military.OwnArmies[1].OwnCondition.OwnRosterVerified=true;
            b.Military.OwnSquadrons.Add(new(){SquadronGuid=777,OwnerEmpireIndex=1,Units=[new(){UnitGuid=2}]});
            Assert(Decide(c,a,b).Outcome==OrderOutcomeKind.PendingOrUnverified && Members(Journal(c,a,b)?.Returned,"Receiver")==null,
                "Unit had multiple parents.");
            b.Military.OwnSquadrons.Clear();a.Military.OwnArmies.Add(Stack(12,1,9));
            Assert(Decide(c,a,b).Outcome==OrderOutcomeKind.PendingOrUnverified &&
                Transfer(Journal(c,a,b)?.Returned)?.GetProperty("ReceiverListedAtInput").GetBoolean()==true,
                "Existing army labeled as a new formation.");
        });
        Run("Movement11 merge observes its exact receiver even when the source dissolves",()=>
        {
            var c=new GameActionCommandDto{ActionId="selected",ActionType="transfer_units",
                Parameters=new(){{"sourceArmyGuid","11"},{"targetArmyGuid","12"},{"unitGuids","2,1"}}};
            var a=View(22,Stack(11,0,1,2),Stack(12,1,8));var b=View(24,Stack(12,1,1,8,2));
            var j=Journal(c,a,b);
            Assert(Members(j?.Input,"Source")=="[1,2]" && Members(j?.Input,"Receiver")=="[8]" &&
                Members(j?.Returned,"Source")==null && Members(j?.Returned,"Receiver")=="[1,8,2]" &&
                Decide(c,a,b).Outcome==OrderOutcomeKind.Applied,"The selected merge was not observed.");
            b.Military.OwnArmies[0].ArmyGuid=13;
            Assert(Transfer(Journal(c,a,b)?.Returned)==null && Decide(c,a,b).Outcome==OrderOutcomeKind.PendingOrUnverified,
                "An unintended receiver was substituted.");
        });
        Run("Movement11 one split request waits for its exact roster and journals without an extra read",()=>
        {
            var a=View(22,Stack(11,0,1,2));var b=View(24,Stack(11,0,1),Stack(12,1,2));
            foreach(var v in new[]{a,b})
            {
                v.Military.VisibleForeignArmies.Clear();
                PlayerViewBoundary.Check(v,1,a.Meta.GameId,127);
            }
            var http=new ScriptedObservations();
            http.Add(new GameActionBatchResponse {Turn=127,EmpireIndex=1,TotalCommands=1,SucceededCount=1,
                Results=[Ticket(Split())]});
            http.Add(a);http.Add(b);
            using var bridge=new BridgeApiClient(new HttpClient(http){BaseAddress=new Uri("http://test.invalid")});
            bridge.BindLiveMatch(new(){IsInGame=true,PluginVersion=a.Meta.BridgeVersion,GameId=a.Meta.GameId,LoadId=a.Meta.LoadId});
            bridge.BindPlayerTurn(127);
            var ctx=new ToolSessionContext(127,1,new ArenaMatchConfig{MapDiskSyncMode="Disabled"},bridge,null!,null!);
            var result=new SimulationOrderToolHandler().ExecuteAsync(ctx,new(){Id="selected",Name="army_transfer"},
                TurnToolCatalog.AllSpecs["army_transfer"],new(){{"op","split"},{"armyId","11"},{"units","2"},{"x","1"},{"y","0"}},
                a,default).GetAwaiter().GetResult();
            var j=PlayerOrderObservation.Capture(1,127,a,result);
            Assert(result.Succeeded && result.AuditedActions.Single().Res.OutcomeKind==OrderOutcomeKind.Applied &&
                result.AuditedActions.Single().Cmd.ActionType=="split_army" && http.Requests.Count(r=>r.StartsWith("POST "))==1 &&
                http.Requests.Count(r=>r.StartsWith("GET "))==2 && j?.InputFrame==22 && j.ReturnedFrame==24 &&
                Members(j.Returned,"Receiver")=="[2]","Duplicate dispatch, extra read or missing new-frame observation.");
        });
        Run("Movement11 Move cursor distinguishes a proper subset in fog from a whole army request",()=>
        {
            var v=View(22,Stack(11,0,1,2,3,4));
            var p=new Dictionary<string,string>{{"cursor","Move"},{"units","2,3,4"},{"armyId","11"},
                {"x","3"},{"y","0"},{"penultimate","-1"},{"ranged","false"}};
            string? Read()=>ArmyCursorCommands.Read(p,v,false,out _);
            string err=Read()??"";
            Assert(err.Contains("CursorSelection") && err.Contains("proper subset") && err.Contains("live sight at (3,0)") &&
                !err.Contains("move_army"),"Misleading whole-army alternative for split selection.");
            v.Map.ExploredHexTiles[3].VisibleArmyGuid=555;
            v.Map.ExploredHexTiles[3].NodeFlags="PrivateRoad";
            Assert(err==Read(),"Hidden occupation or road changed the diagnostic.");
            p["x"]="1";
            Assert(ArmyCursorCommands.Read(p,v,false,out var selected)==null &&
                selected!.SelectedUnits.SequenceEqual(new ulong[]{2,3,4}) && selected.Target==1,"Changed visible destination.");
            p["units"]="1,2,3,4";
            Assert(Read()?.Contains("move_army")==true,"Missing whole-army distinction.");
            p["units"]="2,3,44";
            Assert(Read()?.Contains("proper subset")==false,"A foreign selection was declared proper.");
        });
        Run("Local route failures and native tickets have different provenance",()=>
        {
            var gate=V065Source("src/HumankindLLMBridge/Orders/OrderExecutor.Ownership.cs");
            var post=V065Source("src/HumankindLLMBridge/Orders/OrderExecutorCore.cs");
            Assert(gate.Contains("OrderResponse=\"PlayerPathUnavailable\"") && gate.Contains("OrderResponse = \"BridgeRejected\"") &&
                !gate.Contains("OrderResponse = \"Invalid\"") && post.Contains("PostOrderResponse = result.ToString()"),
                "Local check wrote a made-up Invalid ticket.");
            foreach(var file in new[]{"MilitaryAndCombatOrders.cs","SettlementAndEconomyOrders.cs"})
            {
                var code=V065Source("src/HumankindLLMBridge/Orders/"+file);
                Assert(code.Split("if (!TryOrderPath(").Length==code.Split("return PathUnavailable(").Length &&
                    code.Contains("return PathUnavailable("),"Untyped path failure.");
            }
        });
        Run("Movement11 route refusal uses displayed input terrain only and preserves the exact request",()=>
        {
            var v=View(22,Stack(11,0,1));
            string Refusal(string code="Invalid")
            {
                var http=new ScriptedObservations();
                http.Add(new GameActionBatchResponse {Turn=127,EmpireIndex=1,TotalCommands=1,FailedCount=1,
                    Results=[new(){ActionId="selected",ActionType="move_army",OrderResponse=code,
                        Message="A complete player route could not be confirmed. No order sent."}]});
                http.Replies.Enqueue(new HttpResponseMessage(System.Net.HttpStatusCode.NotFound));
                using var bridge=new BridgeApiClient(new HttpClient(http){BaseAddress=new Uri("http://test.invalid")});
                var ctx=new ToolSessionContext(127,1,new ArenaMatchConfig(),bridge,null!,null!);
                var result=new SimulationOrderToolHandler().ExecuteAsync(ctx,new(){Id="selected",Name="move_army"},
                    TurnToolCatalog.AllSpecs["move_army"],new(){{"armyId","11"},{"x","3"},{"y","0"},{"maxTurns","1"}},
                    v,default).GetAwaiter().GetResult();
                Assert(!result.Succeeded && result.ErrorCode==code && http.Requests.Count(r=>r.StartsWith("POST "))==1 &&
                    result.AuditedActions.Count==1 && result.AuditedActions[0].Cmd.Parameters is {Count:3} p &&
                    p["armyGuid"]=="11" && p["tileIndex"]=="3" && p["maxTurns"]=="1","Automatic movement or altered destination.");
                return result.Feedback;
            }
            string text=Refusal();
            string local=Refusal("PlayerPathUnavailable");
            Assert(local.Contains("[PlayerPathUnavailable]") && !local.Contains("Invalid") &&
                local.Contains("range:11:1") && local.Contains("(3,0) outside live sight"),
                "The local path result was presented as an engine rejection.");
            Assert(!Refusal("BridgeRejected").Contains("range:11:1"),"A different refusal was treated as a path observation.");
            Assert(text.Contains("No order sent.") && text.Contains("(3,0) outside live sight") && text.Contains("range:11:1"),text);
            v.Map.ExploredHexTiles[3].NodeFlags="PrivateRoad";
            Assert(Refusal()==text && Refusal("PlayerPathUnavailable")==local,"A hidden road changed a refusal.");
            v.Map.ExploredHexTiles.RemoveAt(3);
            Assert(!Refusal().Contains("(3,0) outside live sight"),"An unexplored cell was described as known.");
        });
    }
}
