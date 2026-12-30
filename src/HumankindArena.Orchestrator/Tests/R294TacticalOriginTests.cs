using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private sealed class R294OriginCase
    {
        public EmpireCompleteHumanView Before { get; }=Frame(false);
        public EmpireCompleteHumanView After { get; }=Frame(true);
        public BattleCompleteState Old=>Before.Military.ActiveBattles[0];
        public BattleCompleteState Next=>After.Military.ActiveBattles[0];
        public BattleReportUnitDto Actor=>Next.Report.Units[0];
        public BattleReportUnitDto Target=>Next.Report.Units[1];
        public GameActionCommandDto Command { get; }
        public GameActionResultDto Ticket { get; }
        public ObservedBattleImpact Hit=>Ticket.ObservedTargetImpact;

        public R294OriginCase()
        {
            var q=TacticalRules.Select(Before,99,88,2,TacticalRules.MoveAttack,0,1)
                ?? throw new InvalidOperationException("Missing synthetic selection.");
            Command=new(){ActionId="selected-attack",ActionType="battle_tactical",
                Parameters=TacticalRules.Bind(q,TacticalRules.MoveAttack)};
            Ticket=new(){ActionId=Command.ActionId,ActionType=Command.ActionType,OrderType="OrderBattleMoveAndAttack",
                Succeeded=true,OrderResponse="Valid",PostOrderResponse="Valid",PostOrderResponseValue=1,
                OutcomeKind=OrderOutcomeKind.PendingOrUnverified,ObservedTargetImpact=new(){
                    ActionId=Command.ActionId,OrderType="OrderBattleMoveAndAttack",Selection=q,OwnUnitGuid=44,
                    PriorAttackCount=0,PriorMoveAttackCount=0,AttackOrigin=1,OwnIsDead=false,
                    SelectionFrame=330,ObservedAtFrame=331,PrimaryAttackDamage=0.3m}};
        }

        public (OrderOutcomeKind Outcome,string Feedback) Check()=>
            SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(0,Command,Ticket,Before,After);

        private static EmpireCompleteHumanView Frame(bool returned)
        {
            var v=TacticalView(0);
            var m=v.Meta;
            m.IsAlive=true;
            m.EmpireGuid=21;
            m.BridgeVersion="0.6.20";
            m.SandboxFrame=returned?340:330;
            m.SeatObservationSequence=returned?7:3;
            m.CapturedAtUtc=DateTimeOffset.UnixEpoch.AddSeconds(m.SandboxFrame);
            v.Map.VisibleTileCount=2;
            var hex=v.Map.ExploredHexTiles[1];
            hex.VisibilityState=returned?"Detected":"ExploredFogged";
            hex.TerrainType="synthetic-terrain";
            var b=v.Military.ActiveBattles[0];
            var t=b.ViewerTurn;
            b.ArenaSize=4;
            b.CurrentRound=b.Report.RoundCount=0;
            b.Report.OwnEndRoundCount=0;
            t.BattleState=b.BattleState=b.Report.SimulationBattleState=returned?"ContenderRoundAcknowledge":"ContenderRound";
            t.OwnGroupRole="Attacker";
            t.OwnContenderVerified=t.RequireManualBattles=true;
            t.AutoDeploy=false;
            t.VisibleArenaTiles=[0,2];
            t.BattleSightOnly=[1];
            var own=b.Report.Units[0];
            own.ArmyGuid=71;
            own.ViewerTurn.CannotAttackUnits=false;
            own.ViewerTurn.IsTurnFinished=returned;
            own.ViewerTurn.IsDeployedAndIdle=!returned;
            own.ViewerTurn.AttackCount=0;
            own.ViewerTurn.MoveAttackCount=returned?1:0;
            own.HealthRatio=returned?0.9f:1f;
            own.CanAttack=own.CanMove=!returned;
            if(returned)own.TileIndex=own.Column=1;
            var target=b.Report.Units[1];
            target.HealthRatio=returned?0.5f:0.8f;
            target.VisibleGroupRole="Defender";
            for(int i=0;i<2;i++)
            {
                var row=b.Report.Units[i];
                var card=b.BattleUnits[i];
                card.Column=row.Column;
                card.TileIndex=row.TileIndex;
                card.State=row.BattleUnitState;
                card.DefinitionName=row.DefinitionName;
                card.CombatHealthRatio=row.HealthRatio;
            }
            b.BattleUnits[0].OwnBattleUnitGuid=own.BattleUnitGuid;
            b.BattleUnits[0].BattleSightOnly=returned;
            return v;
        }
    }

    private static void RunR294TacticalOriginTests(Action<string,Action> Run)
    {
        const string prefix="R294TacticalOrigin ";
        const string text="Battle 99 recorded your move_attack in round 0. "+
            "The selected contact's native damage ratio for this attack was 0.3. Check battle:99:roster for current actions."+
            "\nOwn observations F330 -> F340: battleUnitId=88 position (0,0) -> (1,0) HP 100% -> 90%. "+
            "Other actions may have occurred in this interval.";

        Run(prefix+"a retained own battle-only position verifies the impact without granting a cursor",()=>
        {
            var x=new R294OriginCase();
            Assert(TacticalRules.LiveCell(x.Before,x.Old,1) && !TacticalRules.LiveCell(x.After,x.Next,1) &&
                !TacticalRules.IsOurPhase(x.Next,0) && TacticalRules.Select(x.After,99,88,2,TacticalRules.MoveAttack,0,1)==null,
                "Incorrect phase boundary.");
            Assert(PlayerViewBoundary.Matches(0,new GameActionBatchRequest{ExpectedTurn=x.Before.Meta.Turn,Commands=[x.Command]},
                new GameActionBatchResponse{EmpireIndex=0,Turn=x.Before.Meta.Turn,TotalCommands=1,Results=[x.Ticket]}),
                "The synthetic native event is invalid.");
            var result=x.Check();
            Assert(result.Outcome==OrderOutcomeKind.Applied && result.Feedback==text,result.Feedback);
            Assert(!TacticalRules.LiveCell(x.After,x.Next,1) && !TacticalGuard.VisibleAttackTarget(x.After,x.Hit.Selection),
                "Receipt changed action visibility.");
        });
        Run(prefix+"same-frame receipt at the returned endpoint can be replayed with no terrain dependency",()=>
        {
            var x=new R294OriginCase();
            x.Hit.ObservedAtFrame=x.After.Meta.SandboxFrame;
            x.Ticket.OutcomeKind=OrderOutcomeKind.Applied;
            x.After.Map.ExploredHexTiles[1].TerrainType="";
            var result=x.Check();
            Assert(result.Outcome==OrderOutcomeKind.Applied && result.Feedback==text,result.Feedback);
        });
        Run(prefix+"the original world-visible branch still works without the new seat clock",()=>
        {
            var x=new R294OriginCase();
            x.Next.ViewerTurn.BattleSightOnly.Clear();
            x.Next.ViewerTurn.VisibleArenaTiles.Add(1);
            x.Next.BattleUnits[0].BattleSightOnly=false;
            x.After.Map.ExploredHexTiles[1].VisibilityState="LiveVisible";
            x.After.Map.VisibleTileCount=3;
            x.After.Meta.SeatObservationSequence=null;
            var result=x.Check();
            Assert(result.Outcome==OrderOutcomeKind.Applied && result.Feedback==text,result.Feedback);
        });

        void Reject(string name,Action<R294OriginCase> edit)=>Run(prefix+"rejects "+name,()=>
        {
            var x=new R294OriginCase();
            edit(x);
            var result=x.Check();
            Assert(result.Outcome!=OrderOutcomeKind.Applied &&
                !result.Feedback.Contains("native damage ratio",StringComparison.Ordinal) &&
                !result.Feedback.Contains("synthetic-terrain",StringComparison.Ordinal),name);
        });
        Reject("a different load",x=>x.After.Meta.LoadId="other");
        Reject("a different player",x=>x.After.Meta.EmpireIndex=1);
        Reject("a different player entity",x=>x.After.Meta.EmpireGuid++);
        Reject("the next player turn",x=>x.After.Meta.Turn++);
        Reject("missing seat observation",x=>x.Before.Meta.SeatObservationSequence=null);
        Reject("repeated seat observation",x=>x.After.Meta.SeatObservationSequence=x.Before.Meta.SeatObservationSequence);
        Reject("repeated time",x=>x.After.Meta.CapturedAtUtc=x.Before.Meta.CapturedAtUtc);
        Reject("non-UTC time",x=>x.After.Meta.CapturedAtUtc=x.After.Meta.CapturedAtUtc.ToOffset(TimeSpan.FromHours(1)));
        Reject("an earlier protocol",x=>x.Before.Meta.BridgeVersion=x.After.Meta.BridgeVersion="0.6.19");
        Reject("an earlier selection",x=>x.Hit.SelectionFrame--);
        Reject("a later selection",x=>x.Hit.SelectionFrame++);
        Reject("an event with no frame advance",x=>x.Hit.ObservedAtFrame=x.Hit.SelectionFrame);
        Reject("an event from a future frame",x=>x.Hit.ObservedAtFrame=x.After.Meta.SandboxFrame+1);
        Reject("the next battle turn",x=>x.Next.ViewerTurn.CurrentTurn++);
        Reject("the next battle round",x=>x.Next.CurrentRound=x.Next.Report.RoundCount=1);
        Reject("a stale report phase",x=>x.Next.Report.SimulationBattleState="ContenderRound");
        Reject("another side playing",x=>x.Next.EmpirePlayingIndex=1);
        Reject("a different group",x=>x.Next.ViewerTurn.OwnGroupRole="Defender");
        Reject("a new end-round event",x=>x.Next.Report.OwnEndRoundCount++);
        Reject("no end-round reading",x=>x.Old.Report.OwnEndRoundCount=null);
        Reject("an unverified participant",x=>x.Next.ViewerTurn.OwnContenderVerified=null);
        Reject("an automated battle",x=>x.Next.ViewerTurn.ForceAIControl=true);
        Reject("a missing manual selection",x=>x.Old.ViewerTurn.RequireManualBattles=false);
        Reject("automatic deployment",x=>x.Next.ViewerTurn.AutoDeploy=true);
        Reject("a partial report",x=>x.Next.Report.Warnings.Add("incomplete"));

        Reject("a missing native impact",x=>x.Ticket.ObservedTargetImpact=null!);
        Reject("a different native action",x=>x.Hit.ActionId="other");
        Reject("another native order",x=>x.Hit.OrderType="OrderBattleAttack");
        Reject("a non-Valid native value",x=>x.Ticket.PostOrderResponseValue=2);
        Reject("a timeout",x=>x.Ticket.IsTimeout=true);
        Reject("a failure code",x=>x.Ticket.FailureCode="failed");
        Reject("a second receipt",x=>x.Ticket.ObservedBattleMove=new());
        Reject("an unselected origin",x=>x.Hit.AttackOrigin=0);
        Reject("a conflicting selection",x=>x.Hit.Selection.PenultimateTileIndex=3);
        Reject("a different native unit",x=>x.Hit.OwnUnitGuid++);
        Reject("unknown survival",x=>x.Hit.OwnIsDead=null);
        Reject("a different prior count",x=>x.Hit.PriorMoveAttackCount++);
        Reject("a different registered event",x=>x.Actor.ViewerTurn.AttackCount++);
        Reject("no moving attack",x=>x.Actor.ViewerTurn.MoveAttackCount=0);
        Reject("two moving attacks",x=>x.Actor.ViewerTurn.MoveAttackCount=2);
        Reject("missing primary damage",x=>x.Hit.PrimaryAttackDamage=null);
        Reject("a different primary damage",x=>x.Hit.PrimaryAttackDamage=0.299m);
        Reject("the same displayed loss without matching public HP",x=>
            x.Target.HealthRatio=x.Next.BattleUnits[1].CombatHealthRatio=0.501f);

        Reject("a missing original sight bit",x=>x.Old.ViewerTurn.BattleSightOnly.Clear());
        Reject("a missing retained sight bit",x=>x.Next.ViewerTurn.BattleSightOnly.Clear());
        Reject("a repeated sight bit",x=>x.Next.ViewerTurn.BattleSightOnly.Add(1));
        Reject("two kinds of sight at the origin",x=>x.Next.ViewerTurn.VisibleArenaTiles.Add(1));
        Reject("a repeated world tile",x=>x.After.Map.ExploredHexTiles.Add(x.After.Map.ExploredHexTiles[1]));
        Reject("an unexplored world tile",x=>x.After.Map.ExploredHexTiles[1].VisibilityState="Unknown");
        Reject("a shifted world tile",x=>x.After.Map.ExploredHexTiles[1].Column++);
        Reject("an occupied approach before movement",x=>x.Old.BattleUnits.Add(new(){TileIndex=1}));
        Reject("a duplicate own card",x=>x.Next.BattleUnits.Add(x.Next.BattleUnits[0]));
        Reject("a missing own card",x=>x.Next.BattleUnits.RemoveAt(0));
        Reject("a different own marker",x=>x.Next.BattleUnits[0].OwnBattleUnitGuid++);
        Reject("a conflicting own sight flag",x=>x.Next.BattleUnits[0].BattleSightOnly=false);
        Reject("a different army",x=>x.Actor.ArmyGuid++);
        Reject("a different unit",x=>x.Actor.UnitGuid++);
        Reject("a different actor position",x=>x.Actor.Column=x.Actor.TileIndex=0);
        Reject("a duplicate actor",x=>x.Next.Report.Units.Add(x.Actor));
        Reject("an invisible actor",x=>x.Actor.IsVisibleToViewer=false);
        Reject("a target outside the arena",x=>x.Next.ViewerTurn.VisibleArenaTiles.Remove(2));
        Reject("a lost world contact",x=>x.After.Map.ExploredHexTiles[2].VisibilityState="Detected");
        Reject("a battle-only target",x=>x.Next.ViewerTurn.BattleSightOnly.Add(2));
        Reject("a conflicting target marker",x=>x.Next.BattleUnits[1].BattleSightOnly=true);
        Reject("a hidden target",x=>x.Target.IsVisibleToViewer=false);
        Reject("an ambiguous target",x=>x.Next.Report.Units.Add(x.Target));
        Reject("a foreign identifier",x=>x.Target.UnitGuid=77);
        Reject("a different contact",x=>x.Target.DefinitionName=x.Next.BattleUnits[1].DefinitionName="another");
        Reject("a different owner",x=>x.Target.EmpireIndex=x.Next.BattleUnits[1].EmpireIndex=3);
        Reject("a different target role",x=>x.Target.VisibleGroupRole="Attacker");
        Reject("an invalid target reading",x=>x.Target.HealthRatio=x.Next.BattleUnits[1].CombatHealthRatio=float.NaN);
    }
}
