using HumankindArena.Contracts;
using Sim=HumankindArena.Orchestrator.Tools.SimulationOrderToolHandler;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunApproachConflict286(Action<string,Action> run,
        Func<Action<EmpireCompleteHumanView,EmpireCompleteHumanView,GameActionResultDto>?,(OrderOutcomeKind Outcome,string Feedback)> repeat)
    {
        const string token="02468ace02468ace02468ace02468ace";
        const string queued="Approach queued for army 2768. Combat has not been verified.";
        const string safe="Do not resend. Requested approach and combat unverified. Check the military panel.";
        const string accepted="Attack order accepted. "+safe;
        const string defender="Your army is listed as locked and as the main defender.";

        static void Set(EmpireCompleteHumanView before,EmpireCompleteHumanView after,GameActionResultDto ticket,string mode)
        {
            ticket.EngagementReceipt=token;ticket.PathResultStatus="Success";
            var first=before.Military.OwnArmies.Single();var own=after.Military.OwnArmies.Single();
            before.Meta.KnownFameStandings.Add(new(){EmpireIndex=2});
            after.Meta.KnownFameStandings.Add(new(){EmpireIndex=2});
            first.Units.Single().DefinitionName=own.Units.Single().DefinitionName="TestUnit";
            first.GoToDestinationTileIndex=null;first.OwnCondition.HasGoToAction=false;
            own.OwnCondition.HasGoToAction=null;own.OwnCondition.IsLockedByBattle=null;
            own.OwnCondition.CanFurtherGoToAction=null;
            if(mode=="no-battle")return;
            own.IsLocked=true;
            if(mode=="generic")return;
            own.ViewerBattleSlot=0;own.OwnCondition.BattleRole="MainParticipant";
            var fight=new BattleCompleteState{BattleGuid=880,ViewerBattleSlot=0,BattleType="Normal",IsAmbush=false,
                BattleState="Confirmation",CurrentRound=-1,AttackerEmpireIndex=1,DefenderEmpireIndex=0,
                DefenderMainArmyGuid=2768,DefenderConfirmationReady=false,
                ViewerTurn=new(){EmpireIndex=0,CurrentTurn=0,ViewerRole="Defender",OwnGroupRole="Defender",
                    BattleState="Confirmation",PlayerControlEnabled=true,RequireManualBattles=true,
                    ForceAIControl=false,OwnContenderVerified=true,OwnConfirmationReady=false,CanConfirmNow=true},
                Report=new(){Available=true,SimulationBattleState="Confirmation",RoundCount=-1,
                    AttackerEmpireIndex=1,DefenderEmpireIndex=0,DefenderTileIndex=1,
                    Units=[new(){EmpireIndex=0,ArmyGuid=2768,UnitGuid=771,BattleUnitGuid=9001,
                        DefinitionName="TestUnit",BattleUnitState="BeforeBattle",IsVisibleToViewer=true,IsUndeployed=true}]}};
            after.Military.ActiveBattles.Add(fight);
            var unit=fight.Report.Units.Single();var turn=fight.ViewerTurn;
            switch(mode){
                case "defense":
                    Assert(BattleScope.IsSafe(after,[0,1,2]),"Unusable synthetic defense view.");
                    break;
                case "other":
                    own.IsLocked=false;own.ViewerBattleSlot=null;own.OwnCondition.BattleRole="";
                    fight.DefenderMainArmyGuid=unit.ArmyGuid=44;unit.UnitGuid=772;
                    after.Military.OwnArmies.Add(new(){ArmyGuid=44,OwnerEmpireIndex=0,TileIndex=0,IsLocked=true,
                        ViewerBattleSlot=0,UnitsTotalCount=1,Units=[new(){UnitGuid=772}]});
                    after.Military.OwnArmyCount=after.Military.OwnArmiesTotalCount=2;
                    after.Map.ExploredHexTiles[0].VisibleArmyGuid=44;fight.Report.DefenderTileIndex=0;
                    break;
                case "exact":
                    fight.BattleGuid=881;fight.DefenderMainArmyGuid=2707;fight.AttackerMainArmyGuid=2768;
                    fight.AttackerEmpireIndex=fight.Report.AttackerEmpireIndex=0;
                    fight.DefenderEmpireIndex=fight.Report.DefenderEmpireIndex=2;
                    turn.ViewerRole=turn.OwnGroupRole="Attacker";fight.OwnEngagementReceipt=token;
                    fight.DefenderConfirmationReady=null;fight.AttackerConfirmationReady=false;
                    fight.Report.AttackerTileIndex=1;fight.Report.DefenderTileIndex=2;
                    Assert(BattleScope.IsSafe(after,[0,1,2]),"Unusable synthetic attack view.");
                    break;
                case "lost":
                    after.Military.VisibleForeignArmies.Clear();
                    after.Map.ExploredHexTiles[2].VisibleArmyGuid=0;
                    after.Map.ExploredHexTiles[2].VisibilityState="ExploredFogged";
                    break;
                case "newer":before.Meta.BridgeVersion=after.Meta.BridgeVersion="0.6.21";break;
                case "old":before.Meta.BridgeVersion=after.Meta.BridgeVersion="0.6.19";break;
                case "row-only":own.IsLocked=false;own.ViewerBattleSlot=null;own.OwnCondition.BattleRole="";break;
                case "army-slot":own.ViewerBattleSlot=null;break;
                case "battle-slot":fight.ViewerBattleSlot=null;break;
                case "range":own.ViewerBattleSlot=1;break;
                case "duplicate":after.Military.ActiveBattles.Add(fight);break;
                case "role":own.OwnCondition.BattleRole="";break;
                case "owner":turn.EmpireIndex=1;break;
                case "group":turn.OwnGroupRole="Attacker";break;
                case "proof":turn.OwnContenderVerified=null;break;
                case "ready":fight.DefenderConfirmationReady=true;break;
                case "own-role":turn.ViewerRole="Attacker";break;
                case "mixed-receipt":fight.OwnEngagementReceipt="abcdefabcdefabcdefabcdefabcdefab";break;
                case "report":fight.Report.Available=false;break;
                case "row":fight.Report.Units.Clear();break;
                case "hidden":unit.IsVisibleToViewer=false;break;
                case "member":unit.UnitGuid=772;break;
                case "duplicate-unit":fight.Report.Units.Add(new(){EmpireIndex=0,UnitGuid=882,ArmyGuid=55,
                    IsVisibleToViewer=true,BattleUnitGuid=unit.BattleUnitGuid});break;
                case "reformed":own.Units.Single().UnitGuid=unit.UnitGuid=772;break;
                case "alias":after.Military.OwnArmies.Add(new(){ArmyGuid=46,OwnerEmpireIndex=0,Units=[new(){UnitGuid=771}]});
                    after.Military.OwnArmyCount=after.Military.OwnArmiesTotalCount=2;break;
                case "upgraded":own.Units.Single().DefinitionName=unit.DefinitionName="OtherUnit";break;
                case "unit-kind":unit.DefinitionName="OtherUnit";break;
                case "air-alias":after.Military.OwnSquadrons.Add(new(){SquadronGuid=55,Units=[new(){UnitGuid=771}]});break;
                case "roster":own.OwnCondition.OwnRosterVerified=null;break;
                case "count":own.UnitsTotalCount=2;break;
                case "post":ticket.PostOrderResponseValue=null;break;
                case "failure":ticket.EngineFailureFlags=["Blocked"];break;
                case "clock":after.Meta.CapturedAtUtc=before.Meta.CapturedAtUtc;break;
                case "seq":after.Meta.SeatObservationSequence=before.Meta.SeatObservationSequence;break;
                case "lock":own.OwnCondition.IsLockedByBattle=true;break;
                case "off":own.OwnCondition.HasGoToAction=false;break;
                case "dispatch":ticket.PostOrderResponse="Rejected";break;
                case "load":after.Meta.LoadId="other";break;
                case "path":ticket.PathResultStatus="Fail";break;
            }
        }
        (OrderOutcomeKind Outcome,string Feedback) Read(string mode)=>repeat((b,f,t)=>Set(b,f,t,mode));
        run("R286 missing route flags do not verify approach during a new defense by the selected army",()=>{
            var r=Read("defense");
            Assert(r.Outcome==OrderOutcomeKind.PendingOrUnverified && r.Feedback.StartsWith(accepted+"\n"+defender) &&
                r.Feedback.Contains("[NEW ACTIVE BATTLE ALERT]") && !r.Feedback.Contains(queued) &&
                !r.Feedback.Contains("Route active.") && !r.Feedback.Contains("retrying") &&
                !r.Feedback.Contains("2707") && !r.Feedback.Contains(token) &&
                Read("lost")==r,"Defending was interpreted as approaching, or target visibility leaked.");
        });
        run("R286 keep unrelated battles, generic locks, compact and exact engagement paths",()=>{
            foreach(string mode in new[]{"no-battle","generic","other","old","newer"}){
                var r=Read(mode);
                Assert(r.Outcome==OrderOutcomeKind.Applied && r.Feedback.StartsWith(queued) &&
                    !r.Feedback.Contains("Route active.") && !r.Feedback.Contains(defender),"Changed "+mode);
            }
            var exact=Read("exact");
            Assert(exact.Outcome==OrderOutcomeKind.Applied && exact.Feedback.StartsWith("Engagement verified for army 2768") &&
                !exact.Feedback.Contains(queued) && !exact.Feedback.Contains(token),"Exact attack lost precedence.");
        });
        run("R286 incomplete evidence never identifies the defender or upgrades a ticket",()=>{
            foreach(string mode in new[]{"row-only","army-slot","battle-slot","range","duplicate","role","owner","group",
                "proof","ready","own-role","mixed-receipt","report","row","hidden","member","duplicate-unit","reformed","alias",
                "upgraded","unit-kind","air-alias","roster","count","post","failure","clock","seq"}){
                var r=Read(mode);
                string first=mode is "post" or "failure" or "clock" or "seq"?safe:accepted;
                Assert(r.Outcome==OrderOutcomeKind.PendingOrUnverified && r.Feedback.Split('\n')[0]==first &&
                    !r.Feedback.Contains(defender) && !r.Feedback.Contains(queued),"Overclaim in "+mode);
            }
            foreach(string mode in new[]{"lock","off","dispatch","load","path"}){
                var r=Read(mode);
                Assert(r.Outcome==OrderOutcomeKind.PendingOrUnverified && !r.Feedback.Contains(defender) &&
                    !r.Feedback.Contains(queued) && !r.Feedback.Contains(accepted),"Prior veto lost in "+mode);
            }
        });
        run("R286 reuse the existing read-only poll and stop at its limit or an exact attack",()=>{
            (EmpireCompleteHumanView Before,EmpireCompleteHumanView After,GameActionResultDto Ticket) Pair(string mode)
            {
                (EmpireCompleteHumanView,EmpireCompleteHumanView,GameActionResultDto)? sample=null;
                repeat((b,f,ticket)=>{ Set(b,f,ticket,mode);sample=(b,f,ticket); });
                return sample??throw new InvalidOperationException("No approach fixture.");
            }
            var (start,defense,t)=Pair("defense");
            var exact=Pair("exact").After;
            exact.Meta.SandboxFrame++;exact.Meta.SeatObservationSequence++;
            exact.Meta.CapturedAtUtc=exact.Meta.CapturedAtUtc.AddSeconds(1);
            var cmd=new GameActionCommandDto{ActionId=t.ActionId,ActionType=t.ActionType,
                Parameters=new(){["attackerArmyGuid"]="2768",["targetGuid"]="2707",["maxTurns"]="2"}};
            foreach(var mode in new[]{"still","resolved","stop"}){
                int reads=0;
                var next=Sim.PollNextFrameOrderAsync(0,cmd,t,start,defense,(_,_)=>{
                    reads++;
                    return Task.FromResult(mode=="resolved"?exact:defense);
                },()=>mode=="stop",CancellationToken.None).GetAwaiter().GetResult();
                Assert(reads==(mode=="resolved"?1:mode=="stop"?0:2) &&
                    ReferenceEquals(next,mode=="resolved"?exact:defense),"Unexpected read count in "+mode);
            }
        });

        run("R286 deployment and combat cannot resurrect a stale approach after a defensive lock",()=>{
            foreach(string stage in new[]{"Deployment","DeploymentAcknowledge","ContenderRound"})
            {
                var result=repeat((b,f,ticket)=>{
                    Set(b,f,ticket,"defense");var current=f.Military.ActiveBattles.Single();
                    current.BattleState=current.ViewerTurn!.BattleState=current.Report!.SimulationBattleState=stage;
                    current.DefenderConfirmationReady=null;
                });
                Assert(result.Outcome==OrderOutcomeKind.PendingOrUnverified &&
                    !result.Feedback.Contains(queued) && result.Feedback.Contains("Do not resend"),
                    "The previous destination became a verified attack path during a new defense.");
            }
        });
    }
}
