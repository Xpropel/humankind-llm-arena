using System.Text.Json;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunDisbandReceipt17Tests(Action<string,Action> Run)
    {
        RunAirDisband17Tests(Run);

        static EmpireCompleteHumanView Frame(ulong army,params ulong[] members)
        {
            var v=FieldView(3);
            v.Meta.Turn=252;
            v.Meta.IsAlive=true;
            v.Military.OwnArmies.Clear();
            if (members.Length!=0)
                v.Military.OwnArmies.Add(new(){ArmyGuid=army,OwnerEmpireIndex=3,TileIndex=0,IsLocked=false,
                    UnitsTotalCount=members.Length,Units=members.Select(u=>new UnitCompleteState
                        {UnitGuid=u,HealthRatio=1,DefinitionName="Own"}).ToList()});
            return v;
        }

        static GameActionCommandDto Selection(EmpireCompleteHumanView v,string? units)
        {
            var args=new Dictionary<string,string>{{"op",units==null?"disband_all":"disband"},
                {"armyId",v.Military.OwnArmies.Single().ArmyGuid.ToString()}};
            if (units!=null)args["units"]=units;
            return SimulationOrderToolHandler.TranslateToBridgeCommand("one-issue","army_upkeep",args,v).Cmd!;
        }

        static GameActionResultDto Observation(EmpireCompleteHumanView v,GameActionCommandDto cmd,params ulong[] removed)
        {
            var army=v.Military.OwnArmies.Single();
            string order=cmd.ActionType=="disband_units"?"OrderDisbandUnits":"OrderDisbandArmy";
            bool released=removed.Length==army.Units.Count;
            return new(){Succeeded=true,ActionId=cmd.ActionId,ActionType=cmd.ActionType,OrderResponse="Valid",
                PostOrderResponse="Valid",OrderType=order,ObservedDisband=new(){ViewerEmpireIndex=3,Turn=252,
                    ActionId=cmd.ActionId,OrderType=order,GameId=v.Meta.GameId,LoadId=v.Meta.LoadId,ArmyGuid=army.ArmyGuid,
                    RemovedUnitGuids=removed,TileIndex=army.TileIndex,UnitsBefore=army.Units.Count,
                    UnitsRemaining=released?null:army.Units.Count-removed.Length,ReleaseType=released?"Disbanded":null}};
        }
        static OrderOutcomeKind Result(EmpireCompleteHumanView v,EmpireCompleteHumanView z,
            GameActionCommandDto cmd,GameActionResultDto ticket)=>
            SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(3,cmd,ticket,v,z).Outcome;

        Run("Disband receipt validates T252 singleton selections only with a new matching release and fresh roster",()=>
        {
            foreach (var (army,unit) in new (ulong,ulong)[]{(9721,6213),(13029,13028),(24602,24601),(24999,24998)})
            {
                var v=Frame(army,unit);var z=Frame(army);z.Meta.SandboxFrame++;
                var cmd=Selection(v,unit.ToString());
                var ticket=Observation(v,cmd,unit);
                Assert(cmd.ActionType=="disband_units" && cmd.Parameters["entityGuid"]==army.ToString() &&
                    cmd.Parameters["unitGuids"]==unit.ToString() && ticket.OrderType=="OrderDisbandUnits" &&
                    Result(v,z,cmd,ticket)==OrderOutcomeKind.Applied,"A singleton became an implicit whole-army order.");
                ticket.ObservedDisband=null;
                z.Economy.MoneyStock=90000;
                Assert(Result(v,z,cmd,ticket)==OrderOutcomeKind.PendingOrUnverified,
                    "The original missing post-frame, acceptance, disappearance or money alone proved removal.");
            }
        });

        Run("Disband requires explicit IDs and distinguishes complete and partial selections",()=>
        {
            const ulong large=9007199254740993UL;
            var v=Frame(33,31,large,32);
            Assert(Selection(v,null)==null,"A whole-army request bypassed explicit unit selection.");
            foreach (string units in new string[]{$"32,{large},31",$"{large},31"})
            {
                var cmd=Selection(v,units);bool partial=units==$"{large},31";
                var z=partial?Frame(33,32):Frame(33);z.Meta.SandboxFrame++;
                var ticket=Observation(v,cmd,partial?[large,31]:[32,large,31]);
                var wire=JsonSerializer.Deserialize<GameActionResultDto>(JsonSerializer.Serialize(ticket))!;
                Assert(wire.ObservedDisband.RemovedUnitGuids.Contains(large) &&
                    wire.OrderType=="OrderDisbandUnits" &&
                    Result(v,z,cmd,wire)==OrderOutcomeKind.Applied,"The original order type or exact IDs were lost.");
                wire.ObservedDisband.ReleaseType=partial?"Disbanded":null;
                Assert(Result(v,z,cmd,wire)==OrderOutcomeKind.PendingOrUnverified,"Wrong source lifecycle was accepted.");
            }
        });

        Run("A missing, transferred, incomplete or duplicate source roster cannot verify a disband",()=>
        {
            var v=Frame(33,31,32);
            var cmd=Selection(v,"31");var receipt=Observation(v,cmd,31);
            void Reject(Action<EmpireCompleteHumanView> change)
            {
                var z=Frame(33,32);z.Meta.SandboxFrame++;
                change(z);
                Assert(Result(v,z,cmd,receipt)==OrderOutcomeKind.PendingOrUnverified,"Unbound roster verified removal.");
            }
            Reject(z=>z.Meta.SandboxFrame--);
            Reject(z=>z.Meta.Turn++);
            Reject(z=>z.Meta.EmpireIndex=2);
            Reject(z=>z.Meta.GameId="other");
            Reject(z=>z.Meta.LoadId="other");
            Reject(z=>z.UnavailableSections.Add("Domain9.Military"));
            Reject(z=>z.Military.OwnArmies.Clear());
            Reject(z=>z.Military.OwnArmies[0].UnitsTotalCount=2);
            Reject(z=>z.Military.OwnArmies[0].TileIndex=1);
            Reject(z=>z.Military.OwnArmies[0].Units[0].UnitGuid=313);
            Reject(z=>z.Military.OwnArmies.Add(Frame(34,31).Military.OwnArmies[0]));
            Reject(z=>z.Military.OwnArmies.Add(Frame(34,32).Military.OwnArmies[0]));
            Reject(z=>z.Military.OwnSquadrons[0].Units[0].UnitGuid=31);
            var gone=Frame(33);gone.Meta.SandboxFrame++;
            var all=Selection(v,"31,32");var full=Observation(v,all,31,32);
            gone.Military.OwnArmies.Add(Frame(33,55).Military.OwnArmies[0]);
            Assert(Result(v,gone,all,full)==OrderOutcomeKind.PendingOrUnverified,"Released source was still present.");
            gone.Military.OwnArmies.Clear();
            v.Military.OwnArmies.Add(Frame(34,32).Military.OwnArmies[0]);
            Assert(Result(v,gone,all,full)==OrderOutcomeKind.PendingOrUnverified,"Duplicate pre-order member.");
        });

        Run("Disband receipt is bound to the action, exact order, seat, epoch, selected IDs and release cause",()=>
        {
            var v=Frame(33,31,32);var z=Frame(33);z.Meta.SandboxFrame++;
            var cmd=Selection(v,"32,31");
            var req=new GameActionBatchRequest{ExpectedTurn=252,Commands=[cmd]};
            bool Bound(GameActionResultDto ticket)=>PlayerViewBoundary.Matches(3,req,new GameActionBatchResponse{
                Turn=252,EmpireIndex=3,TotalCommands=1,SucceededCount=1,Results=[ticket]});
            Assert(Bound(Observation(v,cmd,32,31)),"Matching ticket rejected.");
            foreach (Action<OwnDisbandReceiptDto> change in new Action<OwnDisbandReceiptDto>[]{
                r=>r.ActionId="other",r=>r.OrderType="OrderDisbandArmy",r=>r.ViewerEmpireIndex=2,r=>r.Turn++,
                r=>r.GameId=null,r=>r.LoadId=null,r=>r.ArmyGuid=34,r=>r.TileIndex=null,r=>r.UnitsBefore=null,
                r=>r.UnitsBefore=3,r=>r.RemovedUnitGuids=[31,32],r=>r.RemovedUnitGuids=[32,32],
                r=>r.RemovedUnitGuids=[31],r=>r.RemovedUnitGuids=null,r=>r.UnitsRemaining=0,
                r=>r.ReleaseType="Transfered",r=>r.ReleaseType="LostAtSea",r=>r.SquadronGuid=33,
                r=>r.SquadronEvent="SimulationEvent_SquadronDestroying"})
            {
                var t=Observation(v,cmd,32,31);change(t.ObservedDisband);
                Assert(!Bound(t) && Result(v,z,cmd,t)==OrderOutcomeKind.PendingOrUnverified,"Mismatched receipt passed.");
            }
            foreach (Action<GameActionResultDto> change in new Action<GameActionResultDto>[]{
                t=>t.ActionId="other",t=>t.ActionType="disband_army",t=>t.OrderType="OrderDisbandArmy",
                t=>t.IsTimeout=true,t=>t.OrderResponse="Timeout",t=>t.PostOrderResponse="Invalid",t=>t.Succeeded=false,
                t=>t.ObservedBuyout=new(),t=>t.ObservedEndRound=new()})
            {
                var t=Observation(v,cmd,32,31);change(t);
                Assert(!Bound(t) && Result(v,z,cmd,t)!=OrderOutcomeKind.Applied,"Conflicting or rejected ticket confirmed.");
            }
            var wrong=Observation(v,cmd,32,31);wrong.ObservedDisband.TileIndex=8;
            Assert(Result(v,z,cmd,wrong)==OrderOutcomeKind.PendingOrUnverified,"Wrong source position.");
            var whole=Selection(v,"31,32");
            Assert(Result(v,z,whole,Observation(v,whole,31,33))==OrderOutcomeKind.PendingOrUnverified,
                "An unrelated all-army roster passed.");
        });

        Run("One explicit unit disband waits for a fresh own roster and never issues a second order",()=>
        {
            var v=Frame(9721,6213);var z=Frame(9721);z.Meta.SandboxFrame++;
            foreach (var frame in new[]{v,z})
            {
                frame.Military.OwnSquadrons.Clear();
                frame.Military.VisibleForeignArmies.Clear();
                frame.Map.ExploredHexTiles[2].VisibleArmyGuid=0;
                PlayerViewBoundary.Check(frame,3,v.Meta.GameId,252);
            }
            var cmd=Selection(v,"6213");
            var script=new ScriptedObservations();
            script.Add(new GameActionBatchResponse{EmpireIndex=3,Turn=252,TotalCommands=1,SucceededCount=1,
                Results=[Observation(v,cmd,6213)]});
            script.Add(v);script.Add(z);
            using var bridge=new BridgeApiClient(new HttpClient(script){BaseAddress=new Uri("http://test.invalid")});
            bridge.BindLiveMatch(new(){IsInGame=true,PluginVersion=v.Meta.BridgeVersion,GameId=v.Meta.GameId,LoadId=v.Meta.LoadId});
            bridge.BindPlayerTurn(252);
            var ctx=new ToolSessionContext(252,3,new ArenaMatchConfig(),bridge,null!,null!);
            var result=new SimulationOrderToolHandler().ExecuteAsync(ctx,new(){Id=cmd.ActionId,Name="army_upkeep"},
                TurnToolCatalog.AllSpecs["army_upkeep"],new(){{"op","disband"},{"armyId","9721"},{"units","6213"}},
                v,default).GetAwaiter().GetResult();
            Assert(result.Succeeded && result.AuditedActions.Single().Res.OutcomeKind==OrderOutcomeKind.Applied &&
                result.AuditedActions.Single().Cmd.ActionType=="disband_units" &&
                script.Requests.Count(r=>r.StartsWith("POST "))==1 && script.Requests.Count(r=>r.StartsWith("GET "))==2,
                result.Feedback);
        });

        Run("An action reply from a different match or load cannot be reused or retransmitted",()=>
        {
            var v=Frame(33,31);var cmd=Selection(v,"31");
            foreach(bool wrongGame in new[]{false,true})
            {
                var t=Observation(v,cmd,31);
                if (wrongGame)t.ObservedDisband.GameId="other";else t.ObservedDisband.LoadId="other";
                var script=new ScriptedObservations();
                script.Add(new GameActionBatchResponse{EmpireIndex=3,Turn=252,TotalCommands=1,SucceededCount=1,Results=[t]});
                using var bridge=new BridgeApiClient(new HttpClient(script){BaseAddress=new Uri("http://test.invalid")});
                bridge.BindLiveMatch(new(){IsInGame=true,PluginVersion=v.Meta.BridgeVersion,GameId=v.Meta.GameId,LoadId=v.Meta.LoadId});
                bridge.BindPlayerTurn(252);
                bool discarded=false;
                try { bridge.ExecuteActionsAsync(3,new(){Commands=[cmd],ExpectedTurn=252},default).GetAwaiter().GetResult(); }
                catch(InvalidDataException){ discarded=true; }
                Assert(discarded && script.Requests.Count(r=>r.StartsWith("POST "))==1,"Cross-match receipt or retry.");
            }
        });
    }
}
