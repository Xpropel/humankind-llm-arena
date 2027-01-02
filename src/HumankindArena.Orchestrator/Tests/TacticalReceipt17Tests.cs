using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunTacticalReceipt17Tests(Action<string,Action> Run)
    {
        RunImpact11Tests(Run);
        RunNativeImpact11Tests(Run);
        RunLateReceiptTests(Run);
        RunBattleOutcome318Tests(Run);
        EndDeployment20Tests(Run);
        static EmpireCompleteHumanView Player(int round=1,int turn=92,int frame=380)
        {
            var v=TacticalView(0);
            v.Meta.Turn=turn;
            v.Meta.SandboxFrame=frame;
            v.Meta.IsReady=true;
            var b=v.Military.ActiveBattles.Single();
            b.BattleGuid=5048;
            b.CurrentRound=b.Report.RoundCount=round;
            b.MaximumRoundCount=6;
            b.ViewerTurn.OwnContenderVerified=true;
            b.ViewerTurn.CurrentTurn=turn-92;
            b.Report.OwnEndRoundCount=2;
            var actor=b.Report.Units[0];
            actor.BattleUnitGuid=5171;
            actor.ViewerTurn.AttackCount=1;
            actor.ViewerTurn.MoveAttackCount=0;
            return v;
        }

        static (GameActionCommandDto Command,GameActionResultDto Ticket) Request(EmpireCompleteHumanView v,
            string op=TacticalRules.EndRound,int? via=null)
        {
            bool end=op==TacticalRules.EndRound;
            var q=TacticalRules.Select(v,5048,end?0UL:5171UL,end?-1:2,op,0,via);
            var cmd=new GameActionCommandDto {ActionType="battle_tactical",ActionId="single",Parameters=TacticalRules.Bind(q,op)};
            return (cmd,new GameActionResultDto {ActionId=cmd.ActionId,ActionType=cmd.ActionType,Succeeded=true,
                OrderResponse="Valid",PostOrderResponse="Valid",ObservedEndRound=end?q:null,
                OrderType=end?"OrderBattleEndRound":op==TacticalRules.MoveAttack?"OrderBattleMoveAndAttack":"OrderBattleAttack"});
        }

        Run("Terminal report requires the primary visible target and the exact registered actor",()=>
        {
            var v=Player();
            var q=TacticalRules.Select(v,5048,5171,2,TacticalRules.MoveAttack,0,1)!;
            bool Native(ulong source=5171,ulong actor=5171,ulong unit=44,ulong target=91001,
                int origin=1,int tile=2,int owner=1,bool dead=true,decimal? hp=0)=>
                BattleDeathChecks.NativeMatch(q,1,44,91001,1,0,source,0,actor,unit,origin,owner,target,tile,dead,hp);
            Assert(Native(),"Exact primary target and owner rejected.");
            Assert(!Native(source:5172) && !Native(actor:5172) && !Native(unit:45),
                "A different friendly unit hit the same contact.");
            Assert(!Native(target:91002) && !Native(tile:3) && !Native(owner:2) && !Native(origin:0),
                "An area hit, target replacement or different approach supplied the receipt.");
            Assert(!Native(dead:false) && !Native(hp:0.01m) && !Native(hp:null),"Missing or conflicting death evidence.");
            q.Target="open";
            Assert(!Native(),"An unseen occupant was disclosed.");
        });

        static ObservedBattleDeath AttachDeath(EmpireCompleteHumanView v,GameActionCommandDto cmd,GameActionResultDto ticket)
        {
            var b=v.Military.ActiveBattles.Single();
            b.Report.Units[1].HealthRatio=0.25f;
            var q=TacticalRules.Resolve(v,cmd.Parameters);
            return ticket.ObservedTargetDeath=new ObservedBattleDeath { ActionId=cmd.ActionId,OrderType=ticket.OrderType,
                Selection=q,OwnUnitGuid=b.Report.Units[0].UnitGuid,AttackOrigin=q.PenultimateTileIndex??q.From,
                ObservedAtFrame=v.Meta.SandboxFrame+1,IsDead=true };
        }

        Run("A terminal native attack may close a battle in this frame or release a ready world turn",()=>
        {
            foreach (bool moving in new[]{false,true})
            {
                var a=Player();var z=Player(frame:382);
                a.Meta.BridgeVersion=z.Meta.BridgeVersion=ArenaRelease.Current;
                var (cmd,t)=Request(a,moving?TacticalRules.MoveAttack:TacticalRules.Attack,moving?1:null);
                z.Military.ActiveBattles.Clear();
                (OrderOutcomeKind Outcome,string Feedback) Read()=>SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(0,cmd,t,a,z);
                bool Applied()=>Read().Outcome==OrderOutcomeKind.Applied;
                Assert(!Applied(),"Disappearance inferred a death.");
                var proof=AttachDeath(a,cmd,t);
                Assert(Applied() && Read().Feedback.Contains("selected target's death"),Read().Feedback);
                z.Meta.Turn++;
                z.EventsAndNotifications.RecentNotifications.Add(new(){Summary="PRIVATE_NEW_TURN"});
                Assert(Applied() && !Read().Feedback.Contains("PRIVATE_NEW_TURN"),Read().Feedback);
                a.Meta.IsReady=false;Assert(!Applied(),"Premature turn transition.");
                a.Meta.IsReady=true;
                proof.ObservedAtFrame=379;Assert(!Applied(),"Prior round evidence.");
                proof.ObservedAtFrame=383;Assert(!Applied(),"Future receipt.");
                proof.ObservedAtFrame=381;proof.OwnUnitGuid++;Assert(!Applied(),"Different actor confirmed the event.");
                proof.OwnUnitGuid--;proof.Selection.LoadId="reload";Assert(!Applied(),"Replay leaked.");
                proof.Selection.LoadId="current";proof.ActionId="unrelated";Assert(!Applied(),"Unrelated receipt.");
                proof.ActionId=cmd.ActionId;proof.IsDead=null;Assert(!Applied(),"Missing native death flag.");
                proof.IsDead=true;proof.AttackOrigin=moving?0:1;Assert(!Applied(),"Wrong approach.");
                proof.AttackOrigin=moving?1:0;
                a.Military.ActiveBattles.Single().Report.Units[1].IsVisibleToViewer=false;
                Assert(!Applied(),"No visible contact at dispatch.");
                a.Military.ActiveBattles.Single().Report.Units[1].IsVisibleToViewer=true;
                Assert(Applied(),"Valid fixture was not restored.");
                t.ObservedTargetDeath=null;Assert(!Applied(),"Battle disappearance crossed the barrier.");
            }
        });

        Run("An observed target death may only accompany the exact tactical reply without any other receipt",()=>
        {
            var v=Player();
            var (cmd,t)=Request(v,TacticalRules.MoveAttack,1);
            var proof=AttachDeath(v,cmd,t);
            var request=new GameActionBatchRequest {ExpectedTurn=v.Meta.Turn,Commands=[cmd]};
            var response=new GameActionBatchResponse {EmpireIndex=0,Turn=v.Meta.Turn,TotalCommands=1,Results=[t]};
            bool Valid()=>PlayerViewBoundary.Matches(0,request,response);
            Assert(Valid(),"Expected receipt rejected.");
            proof.Selection.Viewer=1;Assert(!Valid(),"Wrong viewer.");
            proof.Selection.Viewer=0;proof.Selection.Turn++;Assert(!Valid(),"Wrong turn.");
            proof.Selection.Turn--;proof.Selection.Unit++;Assert(!Valid(),"Wrong actor.");
            proof.Selection.Unit--;proof.Selection.To++;Assert(!Valid(),"Wrong target.");
            proof.Selection.To--;proof.Selection.Round++;Assert(!Valid(),"Wrong round.");
            proof.Selection.Round--;proof.Selection.PenultimateTileIndex=null;Assert(!Valid(),"Lost approach.");
            proof.Selection.PenultimateTileIndex=1;t.IsTimeout=true;Assert(!Valid(),"Timeout.");
            t.IsTimeout=false;t.PostOrderResponse="Invalid";Assert(!Valid(),"Engine rejection.");
            t.PostOrderResponse="Valid";t.ObservedEndRound=new();Assert(!Valid(),"Conflicting receipt.");
            t.ObservedEndRound=null;t.OrderType="OrderBattleAttack";Assert(!Valid(),"Wrong order type.");
        });

        Run("T92 own move and attack registration alone cannot verify a disappearing contact",()=>
        {
            var before=Player();
            var after=Player(frame:383);
            var (cmd,t)=Request(before,TacticalRules.MoveAttack);
            var b=after.Military.ActiveBattles.Single();
            var actor=b.Report.Units[0];
            actor.TileIndex=actor.Column=1;
            b.BattleState=b.ViewerTurn.BattleState="ContenderRoundAcknowledge";
            b.BattleUnits.RemoveAt(1);
            b.Report.Units.RemoveAt(1);
            (OrderOutcomeKind Outcome,string Feedback) Read()=>SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(0,cmd,t,before,after);
            actor.CanAttack=false;
            Assert(Read().Outcome==OrderOutcomeKind.PendingOrUnverified,"Movement alone became an attack.");
            actor.ViewerTurn.MoveAttackCount++;
            var r=Read();
            Assert(r.Outcome==OrderOutcomeKind.PendingOrUnverified && r.Feedback.Contains("recorded your") &&
                r.Feedback.Contains("outcome is unverified") && r.Feedback.Contains("Do not resubmit automatically") &&
                !r.Feedback.Contains("target killed"),r.Feedback);
            actor.ViewerTurn.AttackCount++;
            Assert(Read().Outcome!=OrderOutcomeKind.Applied,"Mixed actions credited to the same ticket.");
            actor.ViewerTurn.AttackCount--;
            actor.ViewerTurn.MoveAttackCount++;
            Assert(Read().Outcome!=OrderOutcomeKind.Applied,"Two events confirmed one action.");
            actor.ViewerTurn.MoveAttackCount=1;
            actor.UnitGuid++;
            Assert(Read().Outcome!=OrderOutcomeKind.Applied,"Reused unit slot changed identity.");
        });

        Run("A registered attack survives a round reset while an explicit approach remains bound",()=>
        {
            var before=Player();
            var after=Player(2,frame:394);
            var (cmd,t)=Request(before,TacticalRules.MoveAttack,1);
            var b=after.Military.ActiveBattles.Single();
            b.EmpirePlayingIndex=1;
            var actor=b.Report.Units[0];
            actor.TileIndex=actor.Column=1;
            actor.ViewerTurn.MoveAttackCount=1;
            bool Applied()=>SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(0,cmd,t,before,after).Outcome==OrderOutcomeKind.Applied;
            before.Military.ActiveBattles.Single().Report.Units[1].HealthRatio=1;
            b.Report.Units[1].HealthRatio=0.5f;
            Assert(Applied(),"Fresh own attack lost on round reset.");
            b.Report.Units[1].DefinitionName="replacement";
            Assert(!Applied(),"Replacement contact accepted.");
            b.Report.Units[1].DefinitionName="target";
            actor.Column=actor.TileIndex=2;
            Assert(!Applied(),"Wrong approach accepted.");
            actor.Column=actor.TileIndex=1;
            after.Map.ExploredHexTiles[1].VisibilityState="ExploredFogged";
            Assert(!Applied(),"Lost approach sight accepted.");
        });

        Run("A direct attack requires the right native event, participant and target binding",()=>
        {
            var before=Player();
            var after=Player(frame:382);
            var (cmd,t)=Request(before,TacticalRules.Attack);
            var b=after.Military.ActiveBattles.Single();
            var actor=b.Report.Units[0];
            bool Applied()=>SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(0,cmd,t,before,after).Outcome==OrderOutcomeKind.Applied;
            actor.ViewerTurn.AttackCount++;
            Assert(!Applied(),"Unknown health became observed damage.");
            var target=b.Report.Units[1];
            before.Military.ActiveBattles.Single().Report.Units[1].HealthRatio=0.8f;
            foreach (float? health in new float?[]{null,0.8f,1,-1,float.NaN})
            {
                target.HealthRatio=health;
                var pending=SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(0,cmd,t,before,after);
                Assert(pending.Outcome==OrderOutcomeKind.PendingOrUnverified && pending.Feedback.Contains("recorded your") &&
                    pending.Feedback.Contains("Do not resubmit automatically"),pending.Feedback);
            }
            target.HealthRatio=0.5f;
            target.IsVisibleToViewer=false;
            Assert(!Applied(),"Hidden target change confirmed damage.");
            target.IsVisibleToViewer=true;
            Assert(Applied(),"Direct native event lost.");
            actor.ViewerTurn.MoveAttackCount=null;
            Assert(!Applied(),"Partial history.");
            actor.ViewerTurn.MoveAttackCount=0;
            t.ActionId="";
            Assert(!Applied(),"Missing ticket identity.");
            t.ActionId=cmd.ActionId;
            b.ViewerTurn.OwnContenderVerified=false;
            Assert(!Applied(),"Participant lost.");
            b.ViewerTurn.OwnContenderVerified=true;
            cmd.Parameters["target"]="visible:1:other";
            Assert(!Applied(),"Mismatched original target.");
        });

        Run("An end-round phase transition needs the matching manual native execution",()=>
        {
            var before=Player();
            var after=Player(frame:383);
            var (cmd,t)=Request(before);
            var b=after.Military.ActiveBattles.Single();
            bool Applied()=>SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(0,cmd,t,before,after).Outcome==OrderOutcomeKind.Applied;
            Assert(!Applied(),"No phase change.");
            b.BattleState=b.ViewerTurn.BattleState="ContenderRoundAcknowledge";
            Assert(!Applied(),"Stale event count.");
            b.Report.OwnEndRoundCount++;
            Assert(Applied(),"Native end and phase exit missing.");
            var q=t.ObservedEndRound;
            t.ObservedEndRound=null;
            Assert(!Applied(),"ForceNextState or a valid ticket became a manual receipt.");
            t.ObservedEndRound=q;
            t.ObservedEndRound.Viewer=1;
            Assert(!Applied(),"Other seat.");
            t.ObservedEndRound.Viewer=0;
            b.Report.OwnEndRoundCount++;
            Assert(!Applied(),"Multiple ends.");
            b.Report.OwnEndRoundCount--;
            b.ViewerTurn.ForceAIControl=true;
            Assert(!Applied(),"Delegated battle.");
        });

        Run("T92 to T93 a verified finish crosses one ready boundary without returning the new frame",()=>
        {
            var before=Player(2,92,410);
            var after=Player(3,93,506);
            var (cmd,t)=Request(before);
            var b=after.Military.ActiveBattles.Single();
            b.EmpirePlayingIndex=1;
            b.Report.OwnEndRoundCount++;
            (OrderOutcomeKind Outcome,string Feedback) Read()=>SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(0,cmd,t,before,after);
            var r=Read();
            Assert(r.Outcome==OrderOutcomeKind.Applied && r.Feedback=="Battle 5048 recorded your end_round for round 2.",r.Feedback);
            before.Meta.IsReady=false;
            Assert(Read().Outcome!=OrderOutcomeKind.Applied,"Unreleased barrier.");
            before.Meta.IsReady=true;
            after.Meta.LoadId="different";
            Assert(Read().Outcome!=OrderOutcomeKind.Applied,"Different save.");
            after.Meta.LoadId=before.Meta.LoadId;
            after.Meta.EmpireIndex=1;
            Assert(Read().Outcome!=OrderOutcomeKind.Applied,"Different player.");
            after.Meta.EmpireIndex=0;
            after.Meta.Turn++;
            Assert(Read().Outcome!=OrderOutcomeKind.Applied,"Skipped a world turn.");
            after.Meta.Turn--;
            after.Military.ActiveBattles.Add(b);
            Assert(Read().Outcome!=OrderOutcomeKind.Applied,"Duplicate battle.");
        });

        Run("T93 an absent battle confirms only an observed manual round end",()=>
        {
            var before=Player(5,93,675);
            var after=Player(5,93,676);
            var (cmd,t)=Request(before);
            after.Military.ActiveBattles.Clear();
            bool Applied()=>SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(0,cmd,t,before,after).Outcome==OrderOutcomeKind.Applied;
            Assert(Applied(),"Observed manual end lost on closure.");
            after.Meta.Turn=94;
            Assert(Applied(),"Observed final round expired.");
            var observed=t.ObservedEndRound;
            t.ObservedEndRound=null;
            Assert(!Applied(),"Absence alone.");
            t.ObservedEndRound=observed;
            t.ActionId="another";
            Assert(!Applied(),"Different request.");
            t.ActionId=cmd.ActionId;
            t.IsTimeout=true;
            Assert(!Applied(),"Timeout.");
            t.IsTimeout=false;
            t.PostOrderResponse="Invalid";
            Assert(!Applied(),"Rejected order.");
        });

        Run("Tactical receipt polling accepts only the current valid player selection",()=>
        {
            var before=Player();
            var after=Player();
            var (cmd,t)=Request(before,TacticalRules.MoveAttack);
            bool Wait()=>SimulationOrderToolHandler.AwaitTacticalReceipt(cmd,t,before,after);
            Assert(Wait(),"No retry on a stale frame.");
            after.Meta.SandboxFrame++;
            Assert(Wait(),"No retry during the selected phase.");
            var contact=after.Military.ActiveBattles.Single().Report.Units[1];
            contact.IsVisibleToViewer=false;
            Assert(!Wait(),"Continued polling after the selected contact disappeared.");
            contact.IsVisibleToViewer=true;
            contact.DefinitionName="different";
            Assert(!Wait(),"A replacement on the selected cell inherited the old receipt.");
            contact.DefinitionName="target";
            t.IsTimeout=true;
            Assert(!Wait(),"Timeout retried.");
            t.IsTimeout=false;
            t.OrderType="OrderBattleAttack";
            Assert(!Wait(),"Swapped attack type.");
            t.OrderType="OrderBattleMoveAndAttack";
            after.Military.ActiveBattles.Single().ViewerTurn.ForceAIControl=true;
            Assert(!Wait(),"Control changed.");
            after.Meta.Turn++;
            Assert(!Wait(),"Turn crossed.");
        });
    }
}
