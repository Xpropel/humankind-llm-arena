using System.Text.Json;
using System.Text.Json.Nodes;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    // The DTO is deserialized exactly as on the wire. Builds without the
    // optional evidence field can run the identical behavioral controls.
    private static void RunImpact11Tests(Action<string,Action> Run)
    {
        RunR294TacticalOriginTests(Run);
        static EmpireCompleteHumanView Frame(bool returned,int prior=0,bool moving=false,bool ack=true)
        {
            var v=TacticalView(0);
            v.Meta.IsAlive=true;v.Meta.BridgeVersion=ArenaRelease.Current;v.Meta.SandboxFrame=returned?340:330;
            var b=v.Military.ActiveBattles[0];var t=b.ViewerTurn;
            b.BattleState=t.BattleState=b.Report.SimulationBattleState=
                returned && ack?"ContenderRoundAcknowledge":"ContenderRound";
            t.OwnGroupRole="Attacker";t.OwnContenderVerified=true;t.RequireManualBattles=true;
            b.Report.RoundCount=b.CurrentRound=prior;b.Report.OwnEndRoundCount=0;
            var u=b.Report.Units[0];
            u.ViewerTurn.CannotAttackUnits=false;
            u.ViewerTurn.IsTurnFinished=returned;
            u.ViewerTurn.AttackCount=moving?0:prior+(returned?1:0);
            u.ViewerTurn.MoveAttackCount=moving?prior+(returned?1:0):0;
            if (returned && moving)u.TileIndex=u.Column=1;
            b.Report.Units[1].HealthRatio=returned?0.5f:0.8f;
            if (returned && ack)
            {
                b.EmpirePlayingIndex=-1;b.Report.Units.RemoveAt(1);b.BattleUnits.RemoveAt(1);
                t.VisibleArenaTiles.Remove(2);v.Map.ExploredHexTiles[2].VisibilityState="ExploredFogged";
            }
            return v;
        }
        static GameActionCommandDto Command(EmpireCompleteHumanView v,bool moving=false)
        {
            var op=moving?TacticalRules.MoveAttack:TacticalRules.Attack;
            var q=TacticalRules.Select(v,99,88,2,op,0,moving?1:null)!;
            return new(){ActionId="one",ActionType="battle_tactical",Parameters=TacticalRules.Bind(q,op)};
        }
        static GameActionResultDto Ticket(EmpireCompleteHumanView v,GameActionCommandDto c,
            bool withProof=true,decimal? damage=0.3m,Action<JsonObject>? edit=null)
        {
            var q=TacticalRules.Resolve(v,c.Parameters)!;
            var u=v.Military.ActiveBattles[0].Report.Units[0];
            var type=q.PenultimateTileIndex.HasValue?"OrderBattleMoveAndAttack":"OrderBattleAttack";
            var proof=JsonSerializer.SerializeToNode(new {
                c.ActionId,OrderType=type,Selection=q,OwnUnitGuid=u.UnitGuid,AttackOrigin=q.PenultimateTileIndex??q.From,
                SelectionFrame=331,ObservedAtFrame=335,PrimaryAttackDamage=damage,
                PriorAttackCount=u.ViewerTurn.AttackCount,PriorMoveAttackCount=u.ViewerTurn.MoveAttackCount
            })!.AsObject();
            edit?.Invoke(proof);
            return JsonSerializer.Deserialize<GameActionResultDto>(JsonSerializer.Serialize(new {
                c.ActionId,c.ActionType,OrderType=type,OrderResponse="Valid",PostOrderResponse="Valid",
                Succeeded=true,ObservedTargetImpact=withProof?proof:null
            }))!;
        }
        static (OrderOutcomeKind Outcome,string Feedback) Judge(EmpireCompleteHumanView a,EmpireCompleteHumanView b,
            GameActionCommandDto c,GameActionResultDto r)=>SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(0,c,r,a,b);

        Run("Impact11 consecutive attacks across acknowledgement use the new own event and its own native result",()=>
        {
            for (int n=0;n<3;n++)
            {
                var a=Frame(false,n);var b=Frame(true,n);var c=Command(a);
                var r=Ticket(a,c,damage:0.127m);
                var verdict=Judge(a,b,c,r);
                Assert(verdict.Outcome==OrderOutcomeKind.Applied && verdict.Feedback.Contains("0.127") &&
                    !verdict.Feedback.Contains("target killed") && !verdict.Feedback.Contains("position"),verdict.Feedback);
                var older=Frame(false,n+1);
                Assert(Judge(older,Frame(true,n+1),Command(older),r).Outcome==OrderOutcomeKind.PendingOrUnverified,
                    "Previous round was counted again.");
            }
        });
        Run("Impact11 an action can finish this round without a verified target outcome",()=>
        {
            var a=Frame(false);var b=Frame(true);var c=Command(a);
            var result=Judge(a,b,c,Ticket(a,c,false));
            Assert(result.Outcome==OrderOutcomeKind.PendingOrUnverified && result.Feedback.Contains("recorded your") &&
                result.Feedback.Contains("Your unit finished this round.") && result.Feedback.Contains("target outcome is unverified") &&
                result.Feedback.Contains("Do not resubmit automatically"),result.Feedback);
            b.Military.ActiveBattles[0].Report.Units[0].ViewerTurn.IsTurnFinished=null;
            Assert(!Judge(a,b,c,Ticket(a,c,false)).Feedback.Contains("finished this round"),"Invented a spent round.");
        });
        Run("Impact11 another matching template and a lower health reading no longer certify a current attack",()=>
        {
            var a=Frame(false);var b=Frame(true,ack:false);var c=Command(a);
            var r=Ticket(a,c,false);
            Assert(Judge(a,b,c,r).Outcome==OrderOutcomeKind.PendingOrUnverified,
                "Unrelated health change at the same cell became the player's hit.");
            Assert(!SimulationOrderToolHandler.AwaitTacticalReceipt(c,r,a,b),"Polling cannot create an absent ticket.");
            b.Military.ActiveBattles[0].Report.Units[0].ViewerTurn.AttackCount=0;
            Assert(SimulationOrderToolHandler.AwaitTacticalReceipt(c,r,a,b),"A still pending own event was abandoned.");
            b.Military.ActiveBattles[0].Report.Units[0].ViewerTurn.AttackCount=1;
            a.Meta.BridgeVersion=b.Meta.BridgeVersion="0.6.17";
            Assert(Judge(a,b,c,r).Outcome==OrderOutcomeKind.Applied,"Legacy display behavior changed.");
        });
        Run("Impact11 zero is an actual primary reading and never an inferred missing value",()=>
        {
            var a=Frame(false);var b=Frame(true);var c=Command(a);
            var result=Judge(a,b,c,Ticket(a,c,damage:0m));
            Assert(result.Outcome==OrderOutcomeKind.Applied && result.Feedback.Contains("ratio for this attack was 0.") &&
                !result.Feedback.Contains("target killed"),result.Feedback);
            foreach(decimal? absent in new decimal?[]{null,-0.1m,0.8m,5m})
                Assert(Judge(a,b,c,Ticket(a,c,damage:absent)).Outcome==OrderOutcomeKind.PendingOrUnverified,
                    "Unknown or inconsistent native ratio was promoted.");
        });
        Run("Impact11 stale copies, reused IDs, mixed visual scopes and missing actor evidence cannot authenticate",()=>
        {
            var a=Frame(false,1);var c=Command(a);
            var r=Ticket(a,c);var b=Frame(true,1);
            Assert(Judge(a,b,c,r).Outcome==OrderOutcomeKind.Applied,"Missing control.");
            foreach(Action<JsonObject> edit in new Action<JsonObject>[] {
                x=>x["SelectionFrame"]=329,x=>x["ObservedAtFrame"]=341,x=>x["ObservedAtFrame"]=330,
                x=>x["PriorAttackCount"]=0,x=>x["PriorMoveAttackCount"]=1,x=>x["OwnUnitGuid"]=45,
                x=>x["Selection"]!["GameId"]="another",x=>x["Selection"]!["LoadId"]="another",
                x=>x["Selection"]!["Viewer"]=3,x=>x["Selection"]!["BattleTurn"]=1,
                x=>x["Selection"]!["Turn"]=128,x=>x["Selection"]!["Round"]=0,
                x=>x["Selection"]!["Target"]="visible:1:replacement",x=>x["AttackOrigin"]=1
            })Assert(Judge(a,b,c,Ticket(a,c,edit:edit)).Outcome!=OrderOutcomeKind.Applied,"Unrelated or stale proof.");
            foreach(Action<EmpireCompleteHumanView> edit in new Action<EmpireCompleteHumanView>[] {
                v=>v.Meta.SandboxFrame=330,v=>v.Meta.WorldSeed=123,v=>v.Meta.Turn++,v=>v.Meta.EmpireIndex=2,v=>v.Meta.LoadId="other",
                v=>v.Military.ActiveBattles[0].ViewerTurn.OwnContenderVerified=false,
                v=>v.Military.ActiveBattles[0].Report.SimulationBattleState="ContenderRound",
                v=>v.Military.ActiveBattles[0].ViewerTurn.ForceAIControl=true,
                v=>v.Military.ActiveBattles[0].Report.Units[0].ViewerTurn.AttackCount=1,
                v=>v.Military.ActiveBattles[0].Report.Units[0].ViewerTurn.AttackCount=3,
                v=>v.Military.ActiveBattles[0].Report.Units[0].ViewerTurn.MoveAttackCount=1,
                v=>v.Military.ActiveBattles[0].Report.Units[0].ViewerTurn.AttackCount=null,
                v=>v.Military.ActiveBattles[0].Report.Units[0].UnitGuid++,
                v=>v.Military.ActiveBattles[0].Report.Units[0].BattleUnitGuid++,
                v=>v.Military.ActiveBattles.Clear(),v=>v.UnavailableSections.Add("Domain9.Military")
            })
            {
                var z=Frame(true,1);edit(z);
                Assert(Judge(a,z,c,r).Outcome!=OrderOutcomeKind.Applied,"Mixed receipt or replacement actor.");
            }
            a.Military.ActiveBattles[0].Report.Units[1].IsVisibleToViewer=false;
            Assert(Judge(a,b,c,r).Outcome!=OrderOutcomeKind.Applied,"The original contact was never visible.");
        });
        Run("Impact11 result binding rejects contradictory receipts, timeouts and unselected approaches",()=>
        {
            var a=Frame(false,moving:true);var b=Frame(true,moving:true);var c=Command(a,true);
            bool Bound(GameActionResultDto r)=>PlayerViewBoundary.Matches(0,
                new GameActionBatchRequest{ExpectedTurn=a.Meta.Turn,Commands=[c]},
                new GameActionBatchResponse{EmpireIndex=0,Turn=a.Meta.Turn,TotalCommands=1,Results=[r]});
            var r=Ticket(a,c);
            Assert(Bound(r) && Judge(a,b,c,r).Outcome==OrderOutcomeKind.Applied,"Valid moving attack omitted.");
            foreach(Action<GameActionResultDto> edit in new Action<GameActionResultDto>[] {
                u=>u.ObservedEndRound=new(),u=>u.ObservedTargetDeath=new(),u=>u.ObservedBuyout=new(),
                u=>u.ObservedAirReport=new(),u=>u.ObservedDisband=new(),u=>u.EngagementReceipt="other",
                u=>u.OrderType="OrderBattleAttack",u=>u.PostOrderResponse=null,u=>u.IsTimeout=true,
                u=>u.ActionId="other",u=>u.Succeeded=false,u=>u.OrderResponse="Invalid"
            })
            {
                var changed=Ticket(a,c);edit(changed);
                Assert(!Bound(changed) && Judge(a,b,c,changed).Outcome!=OrderOutcomeKind.Applied,
                    "Incompatible outcome appeared valid.");
            }
            Assert(!Bound(Ticket(a,c,edit:x=>x["AttackOrigin"]=0)),"Selected approach lost.");
            b.Military.ActiveBattles[0].Report.Units[0].TileIndex=0;
            Assert(Judge(a,b,c,r).Outcome!=OrderOutcomeKind.Applied,"The unit never reached its approach.");
        });
    }
}
