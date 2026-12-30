using System.Text.Json;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private sealed class LastInputReplay(EmpireCompleteHumanView before,int busy,bool withProof) : HttpMessageHandler
    {
        internal int Posts,Reads;
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage message,CancellationToken ct)
        {
            static HttpResponseMessage Reply(object data)=>new(){Content=new StringContent(JsonSerializer.Serialize(data))};
            if(message.Method==HttpMethod.Post)
            {
                Posts++;
                var request=JsonSerializer.Deserialize<GameActionBatchRequest>(await message.Content!.ReadAsStringAsync(ct))!;
                var cmd=request.Commands.Single();
                Assert(message.RequestUri!.AbsolutePath=="/api/v1/empires/1/actions" && cmd.ActionId=="manual" &&
                    cmd.ActionType=="battle_tactical" && request.ExpectedTurn==127,"Unexpected order.");
                var op=cmd.Parameters["operation"];
                var q=TacticalRules.Resolve(before,cmd.Parameters)!;
                var t=new GameActionResultDto{ActionType=cmd.ActionType,ActionId=cmd.ActionId,
                    Succeeded=true,OrderResponse="Valid",PostOrderResponse="Valid",
                    OrderType=op==TacticalRules.EndRound?"OrderBattleEndRound":"OrderBattleAttack"};
                if(withProof)
                {
                    if(op==TacticalRules.EndRound)t.ObservedEndRound=q;
                    else t.ObservedTargetDeath=new(){ActionId=cmd.ActionId,OrderType=t.OrderType,Selection=q,
                        OwnUnitGuid=44,AttackOrigin=q.From,ObservedAtFrame=333,IsDead=true};
                }
                return Reply(new GameActionBatchResponse{EmpireIndex=1,Turn=127,TotalCommands=1,SucceededCount=1,Results=[t]});
            }
            Assert(message.Method==HttpMethod.Get && message.RequestUri!.AbsolutePath=="/api/v1/empires/1/human-view",
                "Unexpected read.");
            if(++Reads<=busy)return new(System.Net.HttpStatusCode.NotFound);
            var after=new EmpireCompleteHumanView
            {
                Meta=new(){GameId=before.Meta.GameId,LoadId=before.Meta.LoadId,EmpireIndex=1,IsAlive=true,
                    WorldWidth=before.Meta.WorldWidth,WorldHeight=before.Meta.WorldHeight,Turn=128,SandboxFrame=334,
                    NumberOfMajorEmpires=before.Meta.NumberOfMajorEmpires,BridgeVersion=before.Meta.BridgeVersion,
                    EmpireName="PRIVATE_NEXT_TURN",WorldWrap=before.Meta.WorldWrap},
                Map=new(){HexTilesIncluded=true}
            };
            return Reply(after);
        }
    }

    private static void RunLateReceiptTests(Action<string,Action> run)
    {
        static void Replay(string op,int busy,bool proof,bool ready=true)
        {
            var v=TacticalView(1);
            v.Meta.BridgeVersion=ArenaRelease.Current;
            v.Meta.IsReady=ready;v.Meta.IsAlive=true;
            var b=v.Military.ActiveBattles[0];
            b.ViewerTurn.OwnContenderVerified=true;
            b.ViewerTurn.OwnGroupRole="Attacker";
            b.ViewerTurn.RequireManualBattles=true;
            b.Report.Units[1].HealthRatio=.5f;
            var feed=new LastInputReplay(v,busy,proof);
            using var bridge=new BridgeApiClient(new HttpClient(feed){BaseAddress=new Uri("http://replay.invalid/")});
            bridge.BindLiveMatch(new(){GameId=v.Meta.GameId,LoadId=v.Meta.LoadId,IsInGame=true,Turn=127,
                PluginVersion=v.Meta.BridgeVersion});
            bridge.BindPlayerTurn(127);
            var ctx=new ToolSessionContext(127,1,new(){RequireManualBattles=true,MapDiskSyncMode="Disabled"},
                bridge,null!,null!){AfterReady=true};
            var args=new Dictionary<string,string>{{"action",op},{"battleId","99"}};
            if(op==TacticalRules.Attack){args["battleUnitId"]="88";args["x"]="2";args["y"]="0";}
            var outcome=new SimulationOrderToolHandler().ExecuteAsync(ctx,new(){Id="manual",Name="battle_command"},
                TurnToolCatalog.AllSpecs["battle_command"],args,v,default).GetAwaiter().GetResult();
            Assert(feed.Posts==1 && feed.Reads==busy+1 && ctx.TurnAdvanced && ctx.LastRefreshFailed &&
                ReferenceEquals(v,outcome.UpdatedView) && !outcome.Feedback.Contains("PRIVATE_NEXT_TURN"),
                "Wrong dispatch count or a next-turn snapshot reached a previous turn. "+outcome.ErrorCode);
            var ticket=outcome.AuditedActions.Single().Res;
            Assert(ticket.OutcomeKind==(proof && ready?OrderOutcomeKind.Applied:OrderOutcomeKind.PendingOrUnverified) &&
                outcome.Succeeded==(proof && ready),"Receipt lost or invented at poll "+feed.Reads+": "+ticket.OutcomeKind);
            var obs=PlayerOrderObservation.Capture(1,127,v,outcome);
            Assert(obs!=null && obs.ReturnedFrame==null && obs.Returned==null,"Fictitious same-turn post-view.");
        }
        run("Lifecycle10 early end_round on the first read still requires the original ticket",()=>
            Replay(TacticalRules.EndRound,0,true));
        run("Lifecycle10 end_round on first verification retry uses the same guarded receipt",()=>
            Replay(TacticalRules.EndRound,1,true));
        run("Lifecycle10 exact native death on second verification retry retains actor and scope",()=>
            Replay(TacticalRules.Attack,2,true));
        run("Lifecycle10 a cross-turn attack without a death receipt remains pending",()=>
            Replay(TacticalRules.Attack,1,false));
        run("Lifecycle10 a ticket cannot attest to a boundary before this player is ready",()=>
            Replay(TacticalRules.EndRound,1,true,false));
    }
}
