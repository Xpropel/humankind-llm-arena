using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunRejectedAttack312Tests(Action<string,Action> run)
    {
        const string message="Battle selection unavailable. Refresh your military panel and verify the phase, acting side, battle unit and visible cell.";
        const string prefix="ERROR [BridgeRejected] "+message;
        const string detail=" No native attack was posted. Cause unknown. No automatic retry. If still acting after refresh, check military targetId=battle:99:unit:88:2:0 before deciding.";
        const string action="synthetic-attack",tool="battle_command";
        const string arguments="""{"action":"attack_unit","battleId":"99","battleUnitId":"88","x":2,"y":0}""";
        static LlmToolCall Call()=>new(){Id=action,Name=tool,ArgumentsJson=arguments};
        static GameActionResultDto Rejection()=>new()
        {
            ActionId=action,ActionType="battle_tactical",OrderResponse="BridgeRejected",Message=message
        };
        static EmpireCompleteHumanView Page(bool refreshed,int seat=1)
        {
            var v=TacticalView(seat);
            var m=v.Meta;
            m.IsAlive=true;m.EmpireGuid=77;m.BridgeVersion="0.6.20";m.WorldSeed=null;
            m.CapturedAtUtc=DateTimeOffset.UnixEpoch.AddDays(2).AddSeconds(refreshed ? 1 : 0);
            m.SeatObservationSequence=refreshed ? 12 : 9;m.ObservationSequence=refreshed ? 32 : 29;
            var b=v.Military.ActiveBattles.Single();
            b.ViewerBattleSlot=0;b.ArenaSize=3;b.Report.SimulationBattleState=b.BattleState;
            b.ViewerTurn.RequireManualBattles=true;b.ViewerTurn.OwnGroupRole="Attacker";b.ViewerTurn.OwnContenderVerified=true;
            var actor=b.Report.Units[0];
            actor.ArmyGuid=71;actor.CanMove=false;
            actor.ViewerTurn.AttackRange=5;actor.ViewerTurn.VisionRange=3;
            b.BattleUnits[0].OwnBattleUnitGuid=actor.BattleUnitGuid;
            foreach(var unit in b.BattleUnits)
            {
                unit.State="Deployed";
                unit.DefinitionName=b.Report.Units.Single(r=>r.TileIndex==unit.TileIndex).DefinitionName;
            }
            return v;
        }
        static GameActionCommandDto Select(EmpireCompleteHumanView v,string op=TacticalRules.Attack)=>new()
        {
            ActionId=action,ActionType="battle_tactical",
            Parameters=TacticalRules.Bind(TacticalRules.Select(v,99,88,2,op)!,op)
        };
        static ToolSessionContext Context(int seat=1,int turn=127)=>new(turn,seat,new(){RequireManualBattles=true},null!,null!,null!);
        static string Read(EmpireCompleteHumanView a,EmpireCompleteHumanView b,GameActionCommandDto cmd,
            GameActionResultDto? reply=null,LlmToolCall? call=null,ToolSessionContext? context=null)=>
            SimulationOrderToolHandler.UnconfirmedBattleAttack(cmd,reply??Rejection(),a,context??Context(),call??Call(),
                new(b,null,null,null));

        // The same-frame refresh can justify a selector without unlocking another mutation.
        static void Pipeline(bool later,bool changed)
        {
            var a=Page(false);var b=Page(true);
            if(later)b.Meta.SandboxFrame++;
            if(changed)b.Military.ActiveBattles[0].EmpirePlayingIndex=2;
            foreach(var v in new[]{a,b})PlayerViewBoundary.Check(v,1,a.Meta.GameId,127);
            var wire=new ScriptedObservations();
            wire.Add(new GameActionBatchResponse{EmpireIndex=1,Turn=127,TotalCommands=1,FailedCount=1,Results=[Rejection()]});
            wire.Add(b);
            using var bridge=new BridgeApiClient(new HttpClient(wire){BaseAddress=new Uri("http://cursor.invalid/")});
            bridge.BindLiveMatch(new(){GameId=a.Meta.GameId,LoadId=a.Meta.LoadId,IsInGame=true,
                PluginVersion=a.Meta.BridgeVersion,Turn=127,NumberOfMajorEmpires=4});
            bridge.BindPlayerTurn(127);
            var ctx=new ToolSessionContext(127,1,new(){RequireManualBattles=true,MapDiskSyncMode="Disabled"},bridge,null!,null!);
            ctx.AfterReady=!later;
            var args=TurnToolCatalog.ParseArgumentsToStringMap(tool,arguments);
            var outcome=new SimulationOrderToolHandler().ExecuteAsync(ctx,Call(),TurnToolCatalog.AllSpecs[tool],args,a,default)
                .GetAwaiter().GetResult();
            var (cmd,ticket)=outcome.AuditedActions.Single();
            string expected=changed ? prefix : prefix+detail;
            Assert(!outcome.Succeeded && outcome.ErrorCode=="BridgeRejected" && outcome.Feedback==expected &&
                ticket.Message==message && ticket.OrderType=="" && ticket.PostOrderResponse==null &&
                ticket.OutcomeKind==OrderOutcomeKind.Failed && OrderAudit.Kind(ticket)==OrderAudit.Rejected &&
                OrderAudit.VerifiedActions([ticket])==0 && cmd.Parameters.Count==9 && cmd.Parameters["operation"]=="attack_unit",
                "Unexpected attack evidence, disposition or hint.");
            Assert(wire.Requests.SequenceEqual(new[]{"POST /api/v1/empires/1/actions",
                "GET /api/v1/empires/1/human-view?includeHexes=true&fresh=true"}) && wire.Replies.Count==0 &&
                !ctx.LastRefreshFailed && ctx.NeedsFreshViewBeforeNextMutation==!later,
                "Extra dispatch, inspection, retry or changed refresh policy.");
            var proof=ToolDeliveryProof.Capture(outcome.Feedback,1,127,a,outcome.UpdatedView,tool,arguments,action:action);
            Assert(proof is {InputFrame:332,InputObservation:9,ReturnedObservation:12} &&
                proof.ReturnedFrame==b.Meta.SandboxFrame && proof.HasFullBody(expected) && proof.HasFullBody(prefix)==changed &&
                !proof.HasFullBody(detail),"Only the complete refusal at its own clocks may match.");
        }
        run("R312 rejected attack uses one same-frame refresh and keeps the mutation guard",()=>Pipeline(false,false));
        run("R312 rejected attack keeps the original refusal alone after loss of control",()=>
        {
            Pipeline(true,false);
            Pipeline(true,true);
        });
        run("R312 rejected attack names only the selected own unit and visible cell on other seats",()=>
        {
            var a=Page(false,3);var b=Page(true,3);var cmd=Select(a);
            Assert(Read(a,b,cmd,context:Context(3))==detail,"The selector must follow the participant.");
            Assert(Read(a,b,cmd)=="" && Read(a,b,cmd,context:Context(3,128))=="","Seat or turn mismatch.");
            int inspections=0;
            var read=LiveBattleCellPanel.ReadAsync(b,3,127,"battle:99:unit:88:2:0",null,(q,_)=>
            {
                inspections++;
                Assert(TacticalRules.Same(q,TacticalRules.Resolve(a,cmd.Parameters)),"Different actor or cell.");
                return Task.FromResult<BattleCellResult?>(null);
            },default).GetAwaiter().GetResult();
            Assert(inspections==1 && read.AuditedActions.Count==0,"The suggested check must be available and read-only.");
        });
        run("R312 rejected attack requires the exact unposted failure with no other evidence",()=>
        {
            var a=Page(false);var b=Page(true);var cmd=Select(a);
            Action<GameActionResultDto>[] changes=[
                r=>r.ActionId="other",r=>r.ActionType="other",r=>r.OrderResponse="BattleCursorUnavailable",
                r=>r.Message+=" ",r=>r.IsTimeout=true,r=>r.Succeeded=true,r=>r.OutcomeKind=OrderOutcomeKind.PendingOrUnverified,
                r=>r.OrderType="OrderBattleAttack",r=>r.PostOrderResponse="Invalid",r=>r.PostOrderResponseValue=0,
                r=>r.FailureCode="unknown",r=>r.VerificationMessage="other",r=>r.PathResultStatus="Fail",
                r=>r.ValidationStatus="Invalid",r=>r.ValidationFrame=332,r=>r.ValidationReadings=[new()],
                r=>r.EngineFailureFlags=["OutOfSight"],r=>r.ObservedBattleMove=new(),r=>r.ObservedTargetDeath=new(),
                r=>r.ObservedTargetImpact=new(),r=>r.ObservedEndRound=new(),r=>r.ObservedEndDeployment=new(),
                r=>r.ObservedWallBreach=new(),r=>r.SubmittedTargetTile=2,r=>r.EngagementReceipt="other",
                r=>r.ObservedAirReport=new(),r=>r.ObservedBuyout=new(),r=>r.ObservedDisband=new(),
                r=>r.ObservedLicenseChange=new(),r=>r.ObservedPingAcknowledgement="other"
            ];
            for(int i=0;i<changes.Length;i++)
            {
                var ticket=Rejection();changes[i](ticket);
                Assert(Read(a,b,cmd,ticket)=="","Contradictory receipt "+i);
            }
        });
        run("R312 rejected attack binds all five tool arguments and all nine command fields",()=>
        {
            var a=Page(false);var b=Page(true);var cmd=Select(a);
            foreach(string key in cmd.Parameters.Keys)
            {
                var other=Select(a);other.Parameters[key]+="0";
                Assert(Read(a,b,other)=="","Mismatched order field "+key);
            }
            var extra=Select(a);extra.Parameters.Add("penultimateTileIndex","1");
            Assert(Read(a,b,extra)=="" && Read(a,b,Select(a,TacticalRules.MoveAttack))=="","A different attack route.");
            foreach(string text in new[]{arguments.Replace("99","98"),arguments.Replace("88","87"),
                arguments.Replace("attack_unit","move_attack"),arguments.Replace(":2",":1"),arguments.Replace(":0",":1"),
                arguments.Replace("}",",\"x\":2}"),arguments.Replace("}",",\"position\":1}"),arguments[..^1]})
            {
                var call=Call();call.ArgumentsJson=text;
                Assert(Read(a,b,cmd,call:call)=="","A different selection supplied an attack hint.");
            }
            var wrong=Call();wrong.Id="other";Assert(Read(a,b,cmd,call:wrong)=="","A different tool call.");
            wrong=Call();wrong.Name="attack";Assert(Read(a,b,cmd,call:wrong)=="","A different tool.");
        });
        run("R312 rejected attack rejects stale, incomplete or failed refreshes",()=>
        {
            var a=Page(false);var b=Page(true);var cmd=Select(a);var ctx=Context();
            string Hint(SimulationOrderToolHandler.LiveFailureRefresh? fresh)=>
                SimulationOrderToolHandler.UnconfirmedBattleAttack(cmd,Rejection(),a,ctx,Call(),fresh);
            Assert(Hint(null)=="" && Read(a,a,cmd)=="" && Hint(new(b,"stale","changed",null))=="","Unverified refresh.");
            ctx.MarkRefreshFailed();Assert(Hint(new(b,null,null,null))=="","Stale context.");
            Action<EmpireCompleteHumanView>[] changes=[
                v=>v.Meta.LoadId="other",v=>v.Meta.GameId="other",v=>v.Meta.EmpireGuid++,
                v=>v.Meta.BridgeVersion="0.6.19",v=>v.Meta.WorldWrap=!v.Meta.WorldWrap,v=>v.Meta.WorldSeed=1,
                v=>v.Meta.IsAlive=false,v=>v.Meta.NumberOfMajorEmpires++,v=>v.Meta.Turn++,v=>v.Meta.EmpireIndex++,
                v=>v.Meta.SandboxFrame--,v=>v.Meta.SeatObservationSequence=null,v=>v.Meta.SeatObservationSequence=9,
                v=>v.Meta.CapturedAtUtc=a.Meta.CapturedAtUtc,v=>v.Meta.CapturedAtUtc=default,
                v=>v.Meta.CapturedAtUtc=v.Meta.CapturedAtUtc.ToOffset(TimeSpan.FromHours(1)),
                v=>v.Map.HexTilesIncluded=false,v=>v.Map.TotalWorldTiles--,v=>v.UnavailableSections.Add("Military")
            ];
            for(int i=0;i<changes.Length;i++)
            {
                var page=Page(true);changes[i](page);
                Assert(Read(a,page,cmd)=="","Unbound return "+i);
            }
        });
        run("R312 rejected attack requires current control, a unique shooter and an anonymous visible contact in both views",()=>
        {
            Action<BattleCompleteState>[] changes=[
                b=>b.BattleGuid++,b=>b.IsFinished=true,b=>b.ViewerTurn.CurrentTurn++,b=>b.CurrentRound=b.Report.RoundCount=2,
                b=>b.Report.RoundCount=2,b=>b.BattleState="Deployment",b=>b.Report.SimulationBattleState="Confirmation",
                b=>b.EmpirePlayingIndex=2,b=>b.ViewerTurn.ForceAIControl=true,b=>b.ViewerTurn.RequireManualBattles=false,
                b=>b.ViewerTurn.OwnContenderVerified=null,b=>b.ViewerTurn.PlayerControlEnabled=false,
                b=>b.Report.Units[0].ViewerTurn.IsTurnFinished=true,b=>b.Report.Units[0].CanAttack=null,
                b=>b.Report.Units[0].CanAttack=false,b=>b.Report.Units[0].UnitGuid++,b=>b.Report.Units[0].ArmyGuid++,
                b=>b.BattleUnits[0].OwnBattleUnitGuid=null,b=>b.BattleUnits[1].OwnBattleUnitGuid=88,
                b=>b.Report.Units[0].Column++,b=>b.BattleUnits[0].TileIndex=1,b=>b.Report.Units[1].UnitGuid=1,
                b=>b.Report.Units[1].BattleUnitGuid=1,b=>b.Report.Units[1].ArmyGuid=1,
                b=>b.Report.Units[1].ViewerTurn=new(),b=>b.Report.Units[1].IsVisibleToViewer=false,
                b=>b.BattleUnits[1].IsVisibleToViewer=false,b=>b.BattleUnits[1].Column++,b=>b.BattleUnits[1].BattleSightOnly=true,
                b=>b.BattleUnits[1].DefinitionName=b.Report.Units[1].DefinitionName="other",
                b=>b.BattleUnits[1].DefinitionName="other",b=>b.ViewerTurn.VisibleArenaTiles.Remove(2),
                b=>b.ViewerTurn.VisibleArenaTiles.Add(2),b=>b.ViewerTurn.BattleSightOnly.Add(0),
                b=>b.BattleUnits.Add(b.BattleUnits[0]),b=>b.BattleUnits.Add(b.BattleUnits[1]),
                b=>b.Report.Units.Add(b.Report.Units[0]),b=>b.Report.Units.Add(b.Report.Units[1]),
                b=>b.Report.Units.Clear(),b=>b.BattleUnits.Clear()
            ];
            foreach(bool prior in new[]{false,true})
            {
                void Reject(Action<EmpireCompleteHumanView> change,string label)
                {
                    var a=Page(false);var b=Page(true);var cmd=Select(a);change(prior?a:b);
                    Assert(Read(a,b,cmd)=="",$"Invalid tactical evidence {label}, input={prior}");
                }
                Reject(v=>v.Military.ActiveBattles.Add(v.Military.ActiveBattles[0]),"duplicate battle");
                foreach(int tile in new[]{0,2})
                {
                    Reject(v=>v.Map.ExploredHexTiles[tile].VisibilityState="ExploredFogged","lost sight");
                    Reject(v=>v.Map.ExploredHexTiles.Add(v.Map.ExploredHexTiles[tile]),"duplicate hex");
                }
                for(int i=0;i<changes.Length;i++)Reject(v=>changes[i](v.Military.ActiveBattles[0]),"row "+i);
            }
        });
    }
}
