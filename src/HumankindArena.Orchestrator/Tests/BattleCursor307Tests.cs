using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunBattleCursor307Tests(Action<string,Action> run)
    {
        const string tool="battle_command", action="synthetic-cursor", code="BattleCursorUnavailable";
        const string needsMove="NeedToMoveFirst", noSight="OutOfSight", exhausted="OutOfRoundMovement";
        const string moveHint=" No order sent. F332 move_attack at (2,0) requires movement first. If still acting, check battle:99:unit:88:moves.";
        const string sightHint=" No order sent. F332 attack_unit at (2,0) failed the line of sight check. If still acting, check battle:99:unit:88:targets.";
        const string oldHint=" No order sent. The F332 cursor check stopped before order creation. Battle 99 round 1, unit 88 lacked movement for this attack to (2,0). Check battle:99:roster for current options.";

        const string pathRefused="InvalidPath";
        const string pathHint=" No order sent. F332 move_unit to (1,0) failed the path check. Cause unknown. If still acting, check battle:99:unit:88:moves.";

        static EmpireCompleteHumanView Frame(bool moving)
        {
            var v=TacticalView();
            var m=v.Meta;
            m.IsAlive=true;m.EmpireGuid=77;m.BridgeVersion="0.6.20";m.WorldSeed=null;
            m.CapturedAtUtc=DateTimeOffset.UnixEpoch.AddDays(2);m.SeatObservationSequence=9;m.ObservationSequence=29;
            var b=v.Military.ActiveBattles.Single();
            b.ViewerBattleSlot=0;b.ArenaSize=3;b.Report.SimulationBattleState=b.BattleState;
            b.ViewerTurn.RequireManualBattles=true;b.ViewerTurn.OwnGroupRole="Attacker";b.ViewerTurn.OwnContenderVerified=true;
            var actor=b.Report.Units[0];
            actor.ArmyGuid=71;actor.CanMove=moving;
            actor.ViewerTurn.AttackRange=5;actor.ViewerTurn.VisionRange=3;
            b.BattleUnits[0].OwnBattleUnitGuid=actor.BattleUnitGuid;
            foreach(var unit in b.BattleUnits)
            {
                unit.State="Deployed";
                unit.DefinitionName=b.Report.Units.Single(r=>r.TileIndex==unit.TileIndex).DefinitionName;
            }
            return v;
        }
        static GameActionResultDto Refusal(string reason)
        {
            string hex=reason switch
            {
                needsMove=>"0x20000",noSight=>"0x4",exhausted=>"0x100000",pathRefused=>"0x40",
                _=>throw new ArgumentOutOfRangeException(nameof(reason))
            };
            return new(){ActionId=action,ActionType="battle_tactical",OrderResponse=code,Message=reason,
                EngineFailureFlags=[reason],ValidationFrame=332,ValidationReadings=[new(){
                    Source="RequestBattleUnitActionAt.ActionFailureFlags",
                    Masks=[new(){EnumType="BattleAttackFailureFlags",MaskHex=hex,Names=[reason]}]}]};
        }
        static GameActionCommandDto Select(EmpireCompleteHumanView v,string op)
        {
            var q=TacticalRules.Select(v,99,88,2,op)!;
            return new(){ActionId=action,ActionType="battle_tactical",Parameters=TacticalRules.Bind(q,op)};
        }
        static string Read(GameActionCommandDto cmd,GameActionResultDto ticket,EmpireCompleteHumanView v) =>
            SimulationOrderToolHandler.UnsentBattleCursor(cmd,ticket,v,1,127);

        const string pairHint=" No order sent. A visible contact does not guarantee this unit has line of sight. Cause unknown. If still acting, check battle:99:unit:88:targets.";
        static EmpireCompleteHumanView BattlePair()
        {
            var v=Frame(false);
            var b=v.Military.ActiveBattles.Single();
            foreach(var card in b.BattleUnits)
            {
                card.BattleSightOnly=true;
                b.ViewerTurn.VisibleArenaTiles.Remove(card.TileIndex);
                b.ViewerTurn.BattleSightOnly.Add(card.TileIndex);
                v.Map.ExploredHexTiles[card.TileIndex].VisibilityState="Detected";
            }
            v.Map.VisibleTileCount=1;v.Map.DetectedTileCount=2;
            return v;
        }

        run("R316 a checked shot with battle sight only keeps the refusal and its same-frame refresh",()=>
        {
            var before=BattlePair();var after=BattlePair();
            after.Meta.SeatObservationSequence=12;after.Meta.ObservationSequence=33;
            after.Meta.CapturedAtUtc=before.Meta.CapturedAtUtc.AddSeconds(1);
            foreach(var v in new[]{before,after})PlayerViewBoundary.Check(v,1,before.Meta.GameId,127);
            var wire=new ScriptedObservations();
            wire.Add(new GameActionBatchResponse{EmpireIndex=1,Turn=127,TotalCommands=1,FailedCount=1,Results=[Refusal(noSight)]});
            wire.Add(after);
            using var bridge=new BridgeApiClient(new HttpClient(wire){BaseAddress=new Uri("http://cursor.invalid/")});
            bridge.BindLiveMatch(new(){GameId=before.Meta.GameId,LoadId=before.Meta.LoadId,IsInGame=true,
                PluginVersion=before.Meta.BridgeVersion,Turn=127,NumberOfMajorEmpires=4});
            bridge.BindPlayerTurn(127);
            var ctx=new ToolSessionContext(127,1,new(){RequireManualBattles=true,MapDiskSyncMode="Disabled"},bridge,null!,null!);
            var call=new LlmToolCall{Id=action,Name=tool,
                ArgumentsJson="""{"battleId":"99","battleUnitId":"88","action":"attack_unit","x":2,"y":0}"""};
            var args=TurnToolCatalog.ParseArgumentsToStringMap(tool,call.ArgumentsJson);
            var result=new SimulationOrderToolHandler().ExecuteAsync(ctx,call,TurnToolCatalog.AllSpecs[tool],args,before,default)
                .GetAwaiter().GetResult();
            const string bare="ERROR [BattleCursorUnavailable] OutOfSight Engine validation [OutOfSight].";
            var (cmd,ticket)=result.AuditedActions.Single();
            var proof=ToolDeliveryProof.Capture(result.Feedback,1,127,before,result.UpdatedView,tool,call.ArgumentsJson,action:action);
            Assert(!result.Succeeded && result.ErrorCode==code && result.Feedback==bare+pairHint &&
                cmd.ActionType=="battle_tactical" && cmd.Parameters["operation"]==TacticalRules.Attack &&
                ticket.Message==noSight && ticket.PostOrderResponse==null && ticket.OrderType=="" &&
                OrderAudit.Kind(ticket)==OrderAudit.Rejected && OrderAudit.VerifiedActions([ticket])==0 &&
                proof is {InputFrame:332,ReturnedFrame:332,InputObservation:9,ReturnedObservation:12} &&
                proof.HasFullBody(bare+pairHint) && !proof.HasFullBody(bare) &&
                wire.Requests.SequenceEqual(new[]{"POST /api/v1/empires/1/actions",
                    "GET /api/v1/empires/1/human-view?includeHexes=true&fresh=true"}) && wire.Replies.Count==0 &&
                !ctx.LastRefreshFailed && ctx.NeedsFreshViewBeforeNextMutation,
                "A declined shot leaked a location, changed disposition or sent an additional request.");
        });
        run("R316 the suggested targets page checks the acting unit without offering the blocked shot",()=>
        {
            var v=BattlePair();
            string detail=Read(Select(v,TacticalRules.Attack),Refusal(noSight),v);
            Assert(detail==pairHint,"The receipt lost its scoped targets selector.");
            string selector=detail[(detail.IndexOf("battle:",StringComparison.Ordinal))..^1];
            var page=LiveBattleCellPanel.ReadAsync(v,1,127,selector,null,
                (q,_)=>Task.FromResult<BattleCellResult?>(new(){Selection=q,SandboxFrame=332,OutOfSight=true,
                    ActorRestriction=noSight,ActionFailureMask=Refusal(noSight).ValidationReadings[0].Masks[0]}),
                default).GetAwaiter().GetResult();
            Assert(page.Succeeded && page.AuditedActions.Count==0 && page.Feedback.Contains("(2,0) OutOfSight") &&
                !page.Feedback.Contains("(2,0) attack_unit"),"The selector was unusable or presented a rejected attack as available.");
        });
        run("R316 battle sight cannot substitute an incomplete pair, another action or an uncertain receipt",()=>
        {
            var v=BattlePair();var cmd=Select(v,TacticalRules.Attack);
            foreach(var edit in new Action<EmpireCompleteHumanView>[] {
                x=>x.Map.ExploredHexTiles[0].VisibilityState="LiveVisible",
                x=>x.Map.ExploredHexTiles[2].VisibilityState="ExploredFogged",
                x=>x.Map.ExploredHexTiles[2].VisibleArmyGuid=77,x=>x.Map.ExploredHexTiles[0].Column++,
                x=>x.Military.ActiveBattles[0].ViewerTurn.BattleSightOnly.Remove(0),
                x=>x.Military.ActiveBattles[0].ViewerTurn.BattleSightOnly.Add(2),
                x=>x.Military.ActiveBattles[0].ViewerTurn.VisibleArenaTiles.Add(2),
                x=>x.Military.ActiveBattles[0].BattleUnits[0].BattleSightOnly=false,
                x=>x.Military.ActiveBattles[0].BattleUnits[1].BattleSightOnly=false,
                x=>x.Military.ActiveBattles[0].Report.Units[1].BattleUnitGuid=90,
                x=>x.Military.ActiveBattles[0].Report.Units[1].CanMove=true,
                x=>x.Military.ActiveBattles[0].Report.Units[1].IsVisibleToViewer=false,
                x=>x.Military.ActiveBattles[0].ViewerTurn.RequireManualBattles=false,
                x=>x.Military.ActiveBattles[0].Report.Units[0].ViewerTurn.IsTurnFinished=true })
            {
                var other=BattlePair();edit(other);
                Assert(Read(cmd,Refusal(noSight),other)=="","A contradictory contact received a shot explanation.");
            }
            foreach(var edit in new Action<GameActionResultDto>[] {
                x=>x.PostOrderResponse="Valid",x=>x.OrderType="OrderBattleAttack",x=>x.IsTimeout=true,
                x=>x.ValidationFrame++,x=>x.ValidationReadings[0].Source="Other",
                x=>x.ValidationReadings[0].Masks[0].MaskHex="0x40",x=>x.EngineFailureFlags.Add(needsMove) })
            {
                var ticket=Refusal(noSight);edit(ticket);
                Assert(Read(cmd,ticket,v)=="","The shot explanation lacked the exact cursor refusal.");
            }
            cmd.Parameters["operation"]=TacticalRules.MoveAttack;
            Assert(Read(cmd,Refusal(noSight),v)=="" && Read(cmd,Refusal(needsMove),v)=="",
                "A moving attack acquired the shot explanation.");
        });

        // The POST reaches the Bridge. The cursor refusal occurs before the native
        // order constructor. A single refresh may already show a different actor.
        static void Pipeline(string reason,bool wrongFrame=false)
        {
            bool moving=reason!=noSight;
            bool path=reason==pathRefused;
            int x=path?1:2;
            string op=path?TacticalRules.Move:moving?TacticalRules.MoveAttack:TacticalRules.Attack;
            var before=Frame(moving);var after=Frame(moving);
            after.Meta.SeatObservationSequence=10;after.Meta.ObservationSequence=30;
            after.Meta.CapturedAtUtc=before.Meta.CapturedAtUtc.AddSeconds(1);
            if(!moving)
            {
                after.Meta.SandboxFrame++;
                after.Military.ActiveBattles.Single().EmpirePlayingIndex=2;
            }
            foreach(var v in new[]{before,after})PlayerViewBoundary.Check(v,1,before.Meta.GameId,127);
            var ticket=Refusal(reason);
            if(wrongFrame)ticket.ValidationFrame=path?after.Meta.SandboxFrame+1:after.Meta.SandboxFrame;
            var wire=new ScriptedObservations();
            wire.Add(new GameActionBatchResponse{EmpireIndex=1,Turn=127,TotalCommands=1,FailedCount=1,Results=[ticket]});
            wire.Add(after);
            using var bridge=new BridgeApiClient(new HttpClient(wire){BaseAddress=new Uri("http://cursor.invalid/")});
            bridge.BindLiveMatch(new(){GameId=before.Meta.GameId,LoadId=before.Meta.LoadId,IsInGame=true,
                PluginVersion=before.Meta.BridgeVersion,Turn=127,NumberOfMajorEmpires=4});
            bridge.BindPlayerTurn(127);
            var ctx=new ToolSessionContext(127,1,new(){RequireManualBattles=true,MapDiskSyncMode="Disabled"},bridge,null!,null!);
            ctx.AfterReady=reason!=exhausted;
            var call=new LlmToolCall{Id=action,Name=tool,ArgumentsJson=System.Text.Json.JsonSerializer.Serialize(
                new{battleId="99",battleUnitId="88",action=op,x,y=0})};
            var args=TurnToolCatalog.ParseArgumentsToStringMap(tool,call.ArgumentsJson);
            var outcome=new SimulationOrderToolHandler().ExecuteAsync(ctx,call,TurnToolCatalog.AllSpecs[tool],args,before,default)
                .GetAwaiter().GetResult();
            var (cmd,result)=outcome.AuditedActions.Single();
            string prefix=$"ERROR [{code}] {reason} Engine validation [{reason}].";
            string extra=wrongFrame ? "" : path ? pathHint : reason==noSight ? sightHint : reason==needsMove ? moveHint : oldHint;
            Assert(!outcome.Succeeded && outcome.ErrorCode==code && outcome.Feedback==prefix+extra &&
                result.Message==reason && result.OrderType=="" && result.PostOrderResponse==null &&
                result.PostOrderResponseValue==null && result.EngineFailureFlags.SequenceEqual(new[]{reason}) &&
                OrderAudit.Kind(result)==OrderAudit.Rejected && OrderAudit.VerifiedActions([result])==0,
                "The refusal, reason or disposition changed: "+reason);
            Assert(cmd.Parameters.Count==9 && cmd.Parameters["operation"]==op && cmd.Parameters["tileIndex"]==(path?"1":"2") &&
                wire.Requests.SequenceEqual(new[]{"POST /api/v1/empires/1/actions",
                    "GET /api/v1/empires/1/human-view?includeHexes=true&fresh=true"}) && wire.Replies.Count==0 &&
                !ctx.LastRefreshFailed && ctx.NeedsFreshViewBeforeNextMutation==moving,
                "Unexpected retry, preview, selection or refresh.");
            var proof=ToolDeliveryProof.Capture(outcome.Feedback,1,127,before,outcome.UpdatedView,tool,call.ArgumentsJson,action:action);
            Assert(proof is {InputFrame:332,InputObservation:9,ReturnedObservation:10} &&
                proof.ReturnedFrame==after.Meta.SandboxFrame && proof.HasFullBody(prefix+extra) &&
                proof.HasFullBody(prefix)==wrongFrame && !proof.HasFullBody(extra),
                "The signed body must keep the input clock, refusal and exact optional detail.");
        }
        static GameActionCommandDto OpenStep(EmpireCompleteHumanView v)
        {
            var q=TacticalRules.Select(v,99,88,1,TacticalRules.Move)!;
            return new(){ActionId=action,ActionType="battle_tactical",Parameters=TacticalRules.Bind(q,TacticalRules.Move)};
        }

        run("R312 a refused open step records a checked cursor and keeps the single refresh",()=>Pipeline(pathRefused));
        run("R312 a different validation frame cannot explain a step",()=>Pipeline(pathRefused,true));
        run("R312 a step explanation needs one scoped refusal without a native receipt",()=>
        {
            var v=Frame(true);
            var cmd=OpenStep(v);
            Assert(Read(cmd,Refusal(pathRefused),v)==pathHint && Read(cmd,Refusal(noSight),v)=="" &&
                Read(Select(v,TacticalRules.Attack),Refusal(pathRefused),v)=="","Wrong operation or mask.");
            foreach(var edit in new Action<GameActionResultDto>[]{
                t=>t.OrderType="OrderBattleMove",t=>t.PostOrderResponse="Valid",t=>t.PostOrderResponseValue=1,
                t=>t.ObservedBattleMove=new(),t=>t.ObservedTargetDeath=new(),t=>t.IsTimeout=true,
                t=>t.ValidationReadings[0].Masks[0].MaskHex="0x4",t=>t.ValidationReadings[0].Accepted=true,
                t=>t.Message="Invalid",t=>t.EngineFailureFlags.Add("InvalidPath"),t=>t.ActionId="other",
                t=>t.ValidationFrame=null,t=>t.OrderResponse="Timeout",t=>t.OutcomeKind=OrderOutcomeKind.PendingOrUnverified})
            {
                var t=Refusal(pathRefused);edit(t);
                Assert(Read(cmd,t,v)=="","Conflicting disposition received a path hint.");
            }
        });
        run("R312 a refused step never infers an obstruction, a contact or another seat's move",()=>
        {
            var cmd=OpenStep(Frame(true));var ticket=Refusal(pathRefused);
            foreach(var edit in new Action<EmpireCompleteHumanView>[]{
                v=>v.Meta.LoadId="",v=>v.Meta.SandboxFrame++,v=>v.Meta.EmpireGuid=0,
                v=>v.Map.TotalWorldTiles++,v=>v.Map.ExploredHexTiles[1].VisibilityState="ExploredFogged",
                v=>v.Map.ExploredHexTiles.Add(v.Map.ExploredHexTiles[1]),
                v=>v.Military.ActiveBattles[0].ViewerTurn.BattleSightOnly.Add(1),
                v=>v.Military.ActiveBattles[0].ViewerTurn.RequireManualBattles=false,
                v=>v.Military.ActiveBattles[0].EmpirePlayingIndex=2,
                v=>v.Military.ActiveBattles[0].BattleUnits[0].OwnBattleUnitGuid=98,
                v=>v.Military.ActiveBattles[0].BattleUnits.Add(new(){TileIndex=1}),
                v=>v.Military.ActiveBattles[0].Report.Units.Add(new(){TileIndex=1}),
                v=>v.Military.ActiveBattles[0].Report.Units[0].CanMove=false})
            {
                var v=Frame(true);edit(v);
                Assert(Read(cmd,ticket,v)=="","Unbound player step.");
            }
            foreach(string field in cmd.Parameters.Keys)
            {
                var v=Frame(true);var changed=OpenStep(v);changed.Parameters[field]="7";
                Assert(Read(changed,ticket,v)=="","Stale move selector: "+field);
            }
        });

        run("R307 battle cursor identifies a movement prerequisite without issuing a move",()=>
        {
            var v=Frame(true);
            var page=LiveBattleCellPanel.ReadAsync(v,1,127,"battle:99:unit:88:targets",null,
                (q,_)=>Task.FromResult<BattleCellResult?>(new(){Selection=q,SandboxFrame=332,
                    ActorRestriction=needsMove,ActionFailureMask=Refusal(needsMove).ValidationReadings[0].Masks[0]}),
                default).GetAwaiter().GetResult();
            Assert(page.Succeeded && page.AuditedActions.Count==0 &&
                page.Feedback.Contains("(2,0) NeedToMoveFirst") && !page.Feedback.Contains("(2,0) move_attack"),
                "A readable restriction row is not an offered attack.");
            Pipeline(needsMove);
            var cmd=Select(v,TacticalRules.MoveAttack);
            v.Military.ActiveBattles[0].Report.Units[0].CanMove=false;
            Assert(Read(cmd,Refusal(needsMove),v)=="","An unavailable move page was suggested.");
        });
        run("R307 battle cursor keeps the sight check at its input frame after movement ends",()=>
        {
            Pipeline(noSight);
            Pipeline(noSight,wrongFrame:true);
        });
        run("R307 battle cursor preserves the original movement-limit receipt",()=>Pipeline(exhausted));
        run("R307 battle cursor requires one exact typed pre-order refusal",()=>
        {
            foreach(var reason in new[]{needsMove,noSight})
            {
                var v=Frame(reason==needsMove);
                var cmd=Select(v,reason==needsMove?TacticalRules.MoveAttack:TacticalRules.Attack);
                foreach(var edit in new Action<GameActionResultDto>[]{
                    x=>x.ActionId="other",x=>x.ActionType="other",x=>x.OrderResponse="BridgeRejected",
                    x=>x.OrderType="OrderBattleAttack",x=>x.PostOrderResponse="Invalid",x=>x.PostOrderResponseValue=2,
                    x=>x.Succeeded=true,x=>x.IsTimeout=true,x=>x.OutcomeKind=OrderOutcomeKind.PendingOrUnverified,
                    x=>x.ValidationFrame=null,x=>x.ValidationFrame=331,x=>x.ValidationStatus="Rechecked",
                    x=>x.ObservedBattleMove=new(),x=>x.Message+=" ",x=>x.EngineFailureFlags.Add(reason),
                    x=>x.EngineFailureFlags=["Invalid"],x=>x.ValidationReadings.Add(x.ValidationReadings[0]),
                    x=>x.ValidationReadings[0].Source="Other",x=>x.ValidationReadings[0].Accepted=false,
                    x=>x.ValidationReadings[0].Masks[0].MaskHex="0x1",x=>x.ValidationReadings[0].Masks[0].Names=["Invalid"],
                    x=>x.ValidationReadings[0].Masks[0].EnumType="Other",
                    x=>x.ValidationReadings[0].Masks.Add(x.ValidationReadings[0].Masks[0])})
                {
                    var t=Refusal(reason);edit(t);
                    Assert(Read(cmd,t,v)=="","Unbound cursor evidence received a hint.");
                }
                var mixed=Refusal(reason);
                mixed.Message="OutOfSight, NeedToMoveFirst";mixed.EngineFailureFlags=[noSight,needsMove];
                mixed.ValidationReadings[0].Masks[0].Names=[noSight,needsMove];
                mixed.ValidationReadings[0].Masks[0].MaskHex="0x20004";
                Assert(Read(cmd,mixed,v)=="" && Read(cmd,Refusal(reason==needsMove?noSight:needsMove),v)=="",
                    "Mixed or cross-operation restrictions.");
            }
        });
        run("R307 battle cursor never substitutes a hidden cell, actor, phase or seat",()=>
        {
            foreach(var reason in new[]{needsMove,noSight})
            {
                bool moving=reason==needsMove;
                var v=Frame(moving);
                var cmd=Select(v,moving?TacticalRules.MoveAttack:TacticalRules.Attack);
                var t=Refusal(reason);
                Assert(Read(cmd,t,v)==(moving?moveHint:sightHint) &&
                    SimulationOrderToolHandler.UnsentBattleCursor(cmd,t,v,2,127)=="" &&
                    SimulationOrderToolHandler.UnsentBattleCursor(cmd,t,v,1,128)=="","Seat or turn mismatch.");
                foreach(var edit in new Action<EmpireCompleteHumanView>[]{
                    x=>x.Meta.GameId="",x=>x.Meta.LoadId="",x=>x.Meta.EmpireGuid=0,x=>x.Meta.WorldSeed=1,
                    x=>x.Meta.IsAlive=false,x=>x.Meta.SeatObservationSequence=null,x=>x.Meta.CapturedAtUtc=default,
                    x=>x.Meta.SandboxFrame++,x=>x.Meta.BridgeVersion="0.6.19",x=>x.UnavailableSections.Add("Military"),
                    x=>x.Map.ExploredHexTiles[2].VisibilityState="ExploredFogged",
                    x=>x.Map.ExploredHexTiles[0].VisibilityState="ExploredFogged",
                    x=>x.Map.ExploredHexTiles.Add(x.Map.ExploredHexTiles[2]),
                    x=>x.Military.ActiveBattles.Add(x.Military.ActiveBattles[0])})
                {
                    var other=Frame(moving);edit(other);
                    Assert(Read(cmd,t,other)=="","Missing or stale player evidence.");
                }
                foreach(var edit in new Action<BattleCompleteState>[]{
                    b=>b.EmpirePlayingIndex=2,b=>b.ViewerTurn.ForceAIControl=true,b=>b.ViewerTurn.OwnContenderVerified=null,
                    b=>b.IsFinished=true,b=>b.Report.RoundCount++,b=>b.ViewerTurn.CurrentTurn++,
                    b=>b.ViewerTurn.BattleSightOnly.Add(2),b=>b.ViewerTurn.VisibleArenaTiles.Remove(2),
                    b=>b.Report.Units[0].CanAttack=false,b=>b.Report.Units[0].ViewerTurn.IsTurnFinished=true,
                    b=>b.Report.Units[1].IsVisibleToViewer=false,b=>b.Report.Units[1].ArmyGuid=200,
                    b=>b.Report.Units.Add(b.Report.Units[0]),b=>b.Report.Units.Add(new(){UnitGuid=44}),
                    b=>b.BattleUnits[0].OwnBattleUnitGuid=90,b=>b.BattleUnits[1].DefinitionName="Different",
                    b=>b.BattleUnits[1].IsVisibleToViewer=false,b=>b.BattleUnits.Add(b.BattleUnits[1])})
                {
                    var other=Frame(moving);edit(other.Military.ActiveBattles[0]);
                    Assert(Read(cmd,t,other)=="","Conflicting actor, target, visibility or phase.");
                }
                foreach(string field in new[]{"battleGuid","round","battleTurn","battleUnitGuid","from","tileIndex","phase","target"})
                {
                    var altered=Select(v,cmd.Parameters["operation"]);altered.Parameters[field]="7";
                    Assert(Read(altered,t,v)=="","Crossed selector: "+field);
                }
                cmd.Parameters["penultimateTileIndex"]="1";
                Assert(Read(cmd,t,v)=="","A different approach inherited the selection.");
            }
        });
    }
}
