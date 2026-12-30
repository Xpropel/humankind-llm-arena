using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;

internal static partial class Round19WarBattleLifecycle20Tests
{
    private static void RunBattleReceipt294Tests(Action<string,Action> run)
    {
        static GameActionResultDto Valid(GameActionCommandDto command,string order)=>new()
        {
            Succeeded=true,ActionId=command.ActionId,ActionType=command.ActionType,OrderType=order,
            OrderResponse="Valid",PostOrderResponse="Valid",PostOrderResponseValue=1
        };

        static void Check(string mode)
        {
            var before=BuildLifecycleBattleView(frame:500,isReady:true);
            var q=TacticalRules.Select(before,900UL,801UL,1,TacticalRules.Move)!;
            var cmd=new GameActionCommandDto{ActionId="movement",ActionType="battle_tactical",
                Parameters=TacticalGuard.Bind(q,TacticalRules.Move)};
            var ticket=Valid(cmd,"OrderBattleMove");
            ticket.ObservedBattleMove=new(){ActionId=cmd.ActionId,OrderType=ticket.OrderType,Selection=q,
                SelectionFrame=500,ObservedAtFrame=502,OwnUnitGuid=501UL,DestinationTile=1};
            bool same=mode=="same-turn";
            var after=BuildLifecycleBattleView(turn:same?40:41,frame:510,isReady:same);
            after.Military.ActiveBattles.Clear();
            var retained=BuildRetainedResult(before,900UL,80,"Attacker","Defeat","Elimination");
            if(same || mode=="carry")
                AddAftermath(after,900UL,80,40,"Attacker","Defeat","Elimination",
                    flags:same?"None":"UsedToBeDeletionLocked");
            else after.Military.RetainedBattleResults.Add(retained);

            switch(mode)
            {
                case "before-input":retained.ObservedAtFrame=499;break;
                case "at-input":retained.ObservedAtFrame=500;break;
                case "before-move":retained.ObservedAtFrame=501;break;
                case "at-move":retained.ObservedAtFrame=502;break;
                case "at-read":retained.ObservedAtFrame=510;break;
                case "future":retained.ObservedAtFrame=511;break;
                case "missing":retained.ObservedAtFrame=null;break;
                case "other-seat":retained.ViewerEmpireIndex=2;break;
                case "other-battle":retained.BattleGuid++;break;
                case "other-role":retained.OwnGroupRole="Defender";break;
                case "other-load":retained.LoadId="other";break;
                case "other-tick":ticket.ObservedBattleMove.ActionId="different";break;
                case "duplicate":after.Military.RetainedBattleResults.Add(
                    BuildRetainedResult(before,900UL,81,"Attacker","Victory","FlagCapture"));break;
            }
            bool expected=mode is "same-turn" or "carry" or "at-move" or "at-read" or "later";
            if(mode is "before-input" or "at-input" or "before-move")
                Assert(BattleResultHistory.Safe(after),"A readable cleanup row can still be too early.");
            if(!same)
            {
                var edge=SimulationOrderToolHandler.TryBoundaryEndRound(1,cmd,ticket,before,after);
                Assert(expected?edge?.Outcome==OrderOutcomeKind.Applied:edge==null,
                    "Unexpected cross-turn evidence for "+mode);
            }
            var result=SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1,cmd,ticket,before,after);
            Assert(expected
                ? result.Outcome==OrderOutcomeKind.Applied &&
                    result.Feedback.Contains("recorded your move_unit",StringComparison.Ordinal) &&
                    result.Feedback.Contains("and the battle closed.",StringComparison.Ordinal) &&
                    !result.Feedback.Contains("closing the battle",StringComparison.Ordinal)
                : result.Outcome==OrderOutcomeKind.PendingOrUnverified &&
                    !result.Feedback.Contains("battle closed",StringComparison.Ordinal),
                "Inconsistent movement and closure evidence for "+mode);
            Assert(ticket.Succeeded && ticket.PostOrderResponseValue==1,"An accepted order was rewritten.");
        }

        foreach(string mode in new[]{"same-turn","carry","before-input","at-input","before-move","at-move","later",
            "at-read","future","missing","other-seat","other-battle","other-role","other-load","other-tick","duplicate"})
            run("R294 receipt battle move "+mode,()=>Check(mode));

        run("R294 receipt battle confirmation has no move stamp but requires a later cleanup frame",()=>{
            var before=BuildLifecycleBattleView(frame:500,phase:"Confirmation",round:-1,isReady:true);
            var cmd=new GameActionCommandDto{ActionId="confirm",ActionType="confirm_battle",
                Parameters=new(){{"battleGuid","900"}}};
            var ticket=Valid(cmd,"OrderBattleConfirmation");
            var after=BuildLifecycleBattleView(turn:41,frame:510);
            after.Military.ActiveBattles.Clear();
            var retained=BuildRetainedResult(before,900UL,80,"Attacker","Victory","Elimination");
            after.Military.RetainedBattleResults.Add(retained);
            foreach(int frame in new[]{499,500,501,510,511})
            {
                retained.ObservedAtFrame=frame;
                var edge=SimulationOrderToolHandler.TryBoundaryEndRound(1,cmd,ticket,before,after);
                Assert(frame is 501 or 510 ? edge?.Outcome==OrderOutcomeKind.Applied : edge==null,
                    "Wrong confirmation disposition at the cleanup frame boundary.");
            }
        });

        foreach(bool deploying in new[]{false,true})
        {
            var op=deploying?TacticalRules.EndPlacement:TacticalRules.Breach;
            run("R294 receipt battle cleanup timing for "+op,()=>{
                var before=BuildLifecycleBattleView(frame:500,phase:deploying?"Deployment":"ContenderRound",
                    round:deploying?0:1,isReady:true,includeWall:!deploying);
                var q=TacticalRules.Select(before,900UL,deploying?0UL:801UL,deploying?-1:4,op)!;
                var cmd=new GameActionCommandDto{ActionId="phase",ActionType="battle_tactical",
                    Parameters=TacticalGuard.Bind(q,op)};
                var ticket=Valid(cmd,deploying?"OrderBattleEndDeployment":"OrderBattleAttack");
                if(deploying)
                    ticket.ObservedEndDeployment=new(){ActionId=cmd.ActionId,Selection=q,
                        SelectionFrame=500,ObservedAtFrame=502,OwnGroupRole="Attacker",
                        EventType="EndDeployment",EmpireIndex=1,DeploymentReady=true};
                else
                    ticket.ObservedWallBreach=new(){ActionId=cmd.ActionId,OrderType=ticket.OrderType,
                        Selection=q,SelectionFrame=500,ObservedAtFrame=502,OwnUnitGuid=501UL,AttackOrigin=0,
                        TargetTile=4,FortificationDamage=0.35m,FortificationHealthAfter=0.25f,OwnIsDead=false};
                var after=BuildLifecycleBattleView(turn:41,frame:510);
                after.Military.ActiveBattles.Clear();
                var retained=BuildRetainedResult(before,900UL,82,"Attacker","Victory","Elimination");
                after.Military.RetainedBattleResults.Add(retained);
                retained.ObservedAtFrame=501;
                Assert(SimulationOrderToolHandler.TryBoundaryEndRound(1,cmd,ticket,before,after)==null,
                    "A cleanup preceding a witnessed action was credited.");
                retained.ObservedAtFrame=502;
                Assert(SimulationOrderToolHandler.TryBoundaryEndRound(1,cmd,ticket,before,after)?.Outcome==OrderOutcomeKind.Applied,
                    "A cleanup at the witnessed action frame was lost.");
            });
        }

        run("R294 receipt battle self-loss cannot be paired with a result earlier than the impact",()=>{
            var before=BuildLifecycleBattleView(frame:500,isReady:true);
            var q=TacticalRules.Select(before,900UL,801UL,2,TacticalRules.Attack)!;
            var cmd=new GameActionCommandDto{ActionId="attack",ActionType="battle_tactical",
                Parameters=TacticalGuard.Bind(q,TacticalRules.Attack)};
            var ticket=Valid(cmd,"OrderBattleAttack");
            ticket.ObservedTargetImpact=new(){ActionId=cmd.ActionId,OrderType=ticket.OrderType,
                Selection=q,SelectionFrame=500,ObservedAtFrame=502,OwnUnitGuid=501UL,AttackOrigin=0,
                PriorAttackCount=0,PriorMoveAttackCount=0,PrimaryAttackDamage=0.2m,OwnIsDead=true};
            var after=BuildLifecycleBattleView(turn:41,frame:510);
            after.Military.ActiveBattles.Clear();
            var retained=BuildRetainedResult(before,900UL,81,"Attacker","Defeat","Elimination");
            after.Military.RetainedBattleResults.Add(retained);
            retained.ObservedAtFrame=501;
            Assert(SimulationOrderToolHandler.TryBoundaryEndRound(1,cmd,ticket,before,after)==null,
                "A cleanup preceding the impact was credited.");
            retained.ObservedAtFrame=502;
            Assert(SimulationOrderToolHandler.TryBoundaryEndRound(1,cmd,ticket,before,after)?.Outcome==OrderOutcomeKind.Applied,
                "A later cleanup at the observed impact frame was lost.");
        });
    }
}
