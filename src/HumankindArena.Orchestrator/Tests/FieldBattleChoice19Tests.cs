using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunFieldBattleChoice19Tests(Action<string,Action> Run)
    {
        static EmpireCompleteHumanView Frame(int frame=332)
        {
            var v=FieldView();
            v.Meta.BridgeVersion=ArenaRelease.Current;
            v.Meta.IsAlive=true;
            v.Meta.SandboxFrame=frame;
            return v;
        }
        static PreparationOrder Decide(string action)=>new(){Seat=1,Tool="battle_command",
            Args=new(){{"battleId","99"},{"action",action}}};
        static PreparationOrder Engage()=>new(){Seat=1,Tool="attack",Args=new()
        {
            {"armyId","33"},{"targetId","500"},{"mode","direct"},{"x","2"},{"y","0"},{"useInstantResolve","false"}
        }};
        static GameActionResultDto Receipt(GameActionCommandDto cmd,string type)=>new(){
            ActionId=cmd.ActionId,ActionType=cmd.ActionType,OrderType=type,Succeeded=true,OrderResponse="Valid",
            PostOrderResponse="Valid",OutcomeKind=OrderOutcomeKind.Applied
        };
        static BattleCompleteState FieldBattle()=>new()
        {
            BattleGuid=99,BattleState="Confirmation",IsAmbush=false,IsFinished=false,
            AttackerEmpireIndex=2,DefenderEmpireIndex=1,CanHumanInstantResolve=true,AttackerMainArmyGuid=500,
            DefenderMainArmyGuid=33,ViewerTurn=new()
            {
                BattleState="Confirmation",EmpireIndex=1,ViewerRole="Defender",OwnGroupRole="Defender",
                OwnContenderVerified=true,PlayerControlEnabled=true,ForceAIControl=false,OwnConfirmationReady=false,
                CanRetreatNow=true,CanRequestInstantResolveNow=true,CanConfirmNow=true
            }
        };

        Run("A retreat or instant decision is one explicit operator trial with no model handoff",()=>
        {
            foreach(string action in new[]{"retreat","instant","attack"})
            {
                var s=action=="attack"?Engage():Decide(action);
                if (action=="attack")s.Args["useInstantResolve"]="true";
                var plan=new ScenarioPlan{SeatCount=4,TargetTurn=127,SourceTurn=127,SourceTitle="trial",
                    SourceFile="trial.ctr",SourceSha256=new string('A',64),AtHandoff=[s]};
                bool Allowed(bool playerRun=false)
                {
                    try {plan.Validate();PreparationOrder.ValidateFieldChoices(plan,playerRun);return true;}
                    catch(InvalidDataException){return false;}
                }
                Assert(s.IsValid(4,127,plan) && !s.IsValid(4,127) && !s.IsValid(4) && Allowed() && !Allowed(true),"Check operator isolation for "+action);
                plan.AtHandoff.Add(Decide("confirm"));Assert(!Allowed(),"Implicit second choice.");
                plan.AtHandoff.RemoveAt(1);
                plan.SourceFile=plan.SourceSha256=null;Assert(!Allowed(),"Non-isolated trial.");
                if (action=="attack")
                {
                    s.Args["useInstantResolve"]="false";
                    Assert(Allowed(true),"A plain attack was treated as an automated battle.");
                }
                else
                {
                    s.Args.Remove("battleId");Assert(!s.IsValid(4,127),"Battle inferred.");
                }
            }
        });

        Run("T147 field confirmation requires a fresh own participant control and the selected native button",()=>
        {
            var v=Frame();
            var b=FieldBattle();
            v.Military.ActiveBattles=[b];
            bool Retreat()=>Decide("retreat").CanChooseFieldBattle(v);
            bool Instant()=>Decide("instant").CanChooseFieldBattle(v);
            Assert(Retreat() && Instant(),"Positive defender window.");
            var q=b.ViewerTurn;
            q.RequireManualBattles=true;Assert(!Instant() && Retreat(),"Manual battles enabled resolution or erased retreat.");
            q.RequireManualBattles=false;q.CanRetreatNow=null;Assert(!Retreat(),"Missing native retreat eligibility.");
            q.CanRetreatNow=true;q.CanRequestInstantResolveNow=null;Assert(!Instant(),"Missing instant eligibility.");
            q.CanRequestInstantResolveNow=true;q.OwnConfirmationReady=true;Assert(!Instant() && !Retreat(),"Already confirmed.");
            q.OwnConfirmationReady=false;q.PlayerControlEnabled=false;Assert(!Instant() && !Retreat(),"Native control.");
            q.PlayerControlEnabled=true;q.OwnContenderVerified=false;Assert(!Instant() && !Retreat(),"Unverified seat.");
            q.OwnContenderVerified=true;b.IsAmbush=true;Assert(!Retreat(),"Ambush.");
            b.IsAmbush=false;v.Military.ActiveSieges=[new(){BattleGuid=99}];
            Assert(!Retreat() && !Instant(),"Siege counted as a field trial.");
            v.Military.ActiveSieges.Clear();b.DefenderEmpireIndex=3;q.ViewerRole="Reinforcement";
            Assert(!Retreat() && !Instant(),"Reinforcement took a leader choice.");
        });

        Run("A cast confirmation closes this seat's retreat menu even when the raw native validator still returns true",()=>
        {
            var a=Frame();var z=Frame(335);
            var b=FieldBattle();var n=FieldBattle();
            b.CurrentRound=n.CurrentRound=-1;
            a.Military.ActiveBattles=[b];z.Military.ActiveBattles=[n];
            var q=new NativeCombatQueryRequest{Kind=CombatPreviewChecks.RetreatKind,Viewer=1,BattleGuid=99,
                Turn=a.Meta.Turn,GameId=a.Meta.GameId,LoadId=a.Meta.LoadId};
            var raw=new NativeCombatQueryResponse{Selection=q,SandboxFrame=333,RequestStatus="Completed",Succeeded=true,
                Retreat=new(){BattleGuid=99,CanRetreat=true,FailureFlags="None"}};
            bool Safe()=>CombatPreviewChecks.SafeResponse(a,z,q,raw);
            bool Allowed()=>EmpireTurnToolSession.CombatInputAllowed("battle_command",Decide("retreat").Args,a);
            Assert(Safe() && Allowed(),"An unconfirmed defender lost a verified button.");
            n.ViewerTurn.OwnConfirmationReady=true;
            Assert(!Safe(),"A cursor crossed the confirmation vote.");
            b.ViewerTurn.OwnConfirmationReady=true;
            Assert(!Allowed() && !BattleViewerProjection.RetreatVisible(b,1),"Retreat remained after a confirmation.");
            var blocked=LiveCombatPreviewPanel.ReadAsync(a,1,a.Meta.Turn,"military","battle:99:retreat",null,
                (_,_,_)=>throw new Exception("Stale preview reached the game."),default).GetAwaiter().GetResult();
            Assert(!blocked.Succeeded && blocked.Feedback.Contains("confirmation is recorded"),blocked.Feedback);
            BattleViewerProjection.BindWithdrawalOptions(b,1,true,false);
            Assert(b.ViewerTurn.CanRetreatNow==null,"A hidden positive result leaked through the action panel.");
            b.ViewerTurn.OwnConfirmationReady=null;b.DefenderConfirmationReady=null;
            Assert(!BattleViewerProjection.RetreatVisible(b,1),"An unknown vote became an uncast vote.");
            b.DefenderConfirmationReady=true;b.ViewerTurn.OwnConfirmationReady=false;
            Assert(!BattleViewerProjection.RetreatVisible(b,1),"Conflicting role and contender votes.");
            b.BattleState=b.ViewerTurn.BattleState=n.BattleState=n.ViewerTurn.BattleState="ContenderRound";
            b.EmpirePlayingIndex=n.EmpirePlayingIndex=1;b.CurrentRound=n.CurrentRound=3;
            b.ViewerTurn.CurrentTurn=n.ViewerTurn.CurrentTurn=1;
            b.ViewerTurn.OwnConfirmationReady=true;
            BattleViewerProjection.BindWithdrawalOptions(b,1,true,false);
            Assert(Safe() && Allowed(),"The current native naval round lost its independent withdrawal decision.");
            n.CurrentRound++;Assert(!Safe(),"A different tactical round inherited the old cursor.");
            n.CurrentRound--;n.EmpirePlayingIndex=7;Assert(!Safe(),"A minor's turn inherited a player cursor.");
            BattleViewerProjection.BindWithdrawalOptions(b,1,false,false);
            Assert(!Allowed(),"Native disallow was ignored.");
            Assert(V065Code("src/HumankindLLMBridge/Orders/PlayerBattleOrders.cs").Contains("CurrentRetreatWindow(b,facts.LiveBattle,viewer)") &&
                V065Code("src/HumankindLLMBridge/Orders/CombatAndAirPreviews.cs").Contains("CurrentRetreatWindow(chosen,facts.LiveBattle,viewer)") &&
                V065Code("src/HumankindLLMBridge/Extractors/BattleTurnFacts.cs").Contains("ReadViewerReady(battle,_confirmationReady,viewer)==false"),
                "Final native withdrawal recheck missing.");
        });

        Run("A field choice cannot be inferred from closure, a different seat or a sibling battle",()=>
        {
            var a=Frame();var z=Frame(334);
            a.Military.ActiveBattles=[FieldBattle()];
            a.Military.ActiveBattles[0].ViewerTurn.CurrentTurn=0;
            a.Military.ActiveBattles[0].CurrentRound=-1;
            foreach(var view in new[]{a,z})
            {
                view.EventsAndNotifications.NotificationCount=view.EventsAndNotifications.UnreadableNotificationCount=0;
                view.EventsAndNotifications.NotificationsTruncated=false;
            }
            var note=new TurnNotificationDto{Category="BattleAftermath",DataType="BattleAftermathNotificationData",
                NotificationId=26,ViewerEmpireIndex=1,ObservedAtTurn=127,FirstSeenTurn=127,IsNewThisTurn=true,
                Payload=new(){{"BattleGUID",99UL},{"WasSiege",false},{"WasAmbush",false},{"NumberOfRounds",0},
                    {"AttackerEmpireIndex",2},{"DefenderEmpireIndex",1},{"DefenderResult","Defeat"},
                    {"DefenderUnits",3},{"DefenderDeadUnits",0},{"VictoryType","Retreat"}}};
            foreach(var field in note.Payload)
                note.Fields[field.Key]=Convert.ToString(field.Value,System.Globalization.CultureInfo.InvariantCulture)!;
            foreach(var s in new[]{Decide("retreat"),Decide("instant")})
            {
                var cmd=SimulationOrderToolHandler.TranslateToBridgeCommand("operator-1",s.Tool,s.Args,a).Cmd!;
                var ticket=Receipt(cmd,s.FieldChoice=="retreat"?"OrderBattleRetreat":"OrderBattleSetInstantResolve");
                ticket.PostOrderResponseValue=1;
                note.ViewerEmpireIndex=1;
                bool Verified()=>s.SameFieldChoice(a,"operator-1",new(true,"",[(cmd,ticket)],z));
                z.EventsAndNotifications.NotificationCount=0;z.EventsAndNotifications.RecentNotifications.Clear();Assert(!Verified(),"Disappearance alone.");
                z.EventsAndNotifications.NotificationCount=1;z.EventsAndNotifications.RecentNotifications=[note];Assert(Verified(),"No own result for "+s.FieldChoice);
                note.Fields["BattleGUID"]="123";note.Payload["BattleGUID"]=123UL;
                Assert(!Verified(),"Swapped field battle.");note.Fields["BattleGUID"]="99";note.Payload["BattleGUID"]=99UL;
                note.ViewerEmpireIndex=2;Assert(!Verified(),"Another participant.");note.ViewerEmpireIndex=1;
                z.Meta.LoadId="old";Assert(!Verified(),"Different session.");z.Meta.LoadId=a.Meta.LoadId;
                ticket.ActionId="operator-2";Assert(!Verified(),"A different ticket.");
            }
        });

        Run("A held field engagement needs the same actor, target and submission in a new battle or immediate aftermath",()=>
        {
            var a=Frame();var z=Frame(335);
            var s=Engage();
            var cmd=SimulationOrderToolHandler.TranslateToBridgeCommand("operator-1",s.Tool,s.Args,a).Cmd!;
            var t=Receipt(cmd,"OrderCreateBattle");
            t.SubmittedTargetKind="Army";t.SubmittedTargetTile=2;t.EngagementReceipt=Guid.NewGuid().ToString("N");
            bool OK()=>s.SameEngagement(a,"operator-1",new(true,"",[(cmd,t)],z));
            var note=EndNote(1,2);note.EngagementReceipt=t.EngagementReceipt;
            z.EventsAndNotifications.RecentNotifications=[note];
            Assert(OK(),"A matched rapid result was dropped because the battle already closed.");
            t.SubmittedTargetTile=1;Assert(!OK(),"Wrong target tile.");t.SubmittedTargetTile=2;
            t.ActionType="goto_and_create_battle";Assert(!OK(),"Different command.");t.ActionType=cmd.ActionType;
            t.PostOrderResponse="Invalid";Assert(!OK(),"Rejected native ticket.");t.PostOrderResponse="Valid";
            z.Meta.Turn++;Assert(!OK(),"Cross-turn result.");z.Meta.Turn--;
            var b=new BattleCompleteState{BattleGuid=77,BattleState="Confirmation",AttackerEmpireIndex=1,
                DefenderEmpireIndex=2,AttackerMainArmyGuid=33,DefenderMainArmyGuid=500,IsAmbush=false,
                ViewerTurn=new(){EmpireIndex=1,BattleState="Confirmation"}};
            z.EventsAndNotifications.RecentNotifications.Clear();
            z.Military.ActiveBattles=[b];Assert(!OK(),"No receipt on the new row.");
            b.OwnEngagementReceipt=t.EngagementReceipt;Assert(OK(),"Matched current battle dropped.");
            b.DefenderMainArmyGuid=0;Assert(OK(),"A disappearing target must not force its identifier back into sight.");
            a.Military.ActiveBattles=[b];Assert(!OK(),"A pre-existing receipt was reused.");
            a.Military.ActiveBattles.Clear();
            b.AttackerMainArmyGuid=34;Assert(!OK(),"Another attacking army.");
            z.Military.OwnArmies[0].GoToDestinationTileIndex=2;
            s.Args.Remove("useInstantResolve");s.Args["mode"]="move";s.Args["maxTurns"]="1";
            cmd=SimulationOrderToolHandler.TranslateToBridgeCommand("operator-1",s.Tool,s.Args,a).Cmd!;
            t.ActionType=cmd.ActionType;t.OrderType="OrderGoToAndCreateBattle";
            Assert(!OK(),"A queued approach and an unrelated battle were accepted.");
        });
    }
}
