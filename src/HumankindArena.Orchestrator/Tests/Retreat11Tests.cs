using System.Globalization;
using System.Text.Json;
using HumankindArena.Contracts;
using HumankindArena.CliHost;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void Retreat11Tests(Action<string,Action> run)
    {
        static EmpireCompleteHumanView Frame(int seat,int frame,bool attacking=false)
        {
            var view=TacticalView(seat);
            var b=view.Military.ActiveBattles.Single();
            var t=b.ViewerTurn;
            view.Meta.BridgeVersion=ArenaRelease.Current;
            view.Meta.IsAlive=true;view.Meta.IsReady=false;
            view.Meta.SandboxFrame=frame;view.Meta.Turn=39;
            b.BattleGuid=2078;b.BattleType="Normal";
            b.BattleState=t.BattleState=b.Report.SimulationBattleState="Confirmation";
            b.CurrentRound=b.Report.RoundCount=-1;
            t.ViewerRole=t.OwnGroupRole=attacking?"Attacker":"Defender";
            b.AttackerEmpireIndex=b.Report.AttackerEmpireIndex=attacking?seat:(seat+1)%4;
            b.DefenderEmpireIndex=b.Report.DefenderEmpireIndex=attacking?(seat+1)%4:seat;
            t.OwnContenderVerified=true;t.RequireManualBattles=true;
            t.CanRetreatNow=true;t.OwnConfirmationReady=false;t.DeploymentReady=false;
            var data=view.EventsAndNotifications;
            data.NotificationCount=data.UnreadableNotificationCount=0;data.NotificationsTruncated=false;
            view.Military.OwnArmies.Add(new(){ArmyGuid=1480,OwnerEmpireIndex=seat,TileIndex=2160,IsRetreating=false});
            return view;
        }
        static GameActionCommandDto Command(EmpireCompleteHumanView a)=>
            SimulationOrderToolHandler.TranslateToBridgeCommand("withdraw-1","battle_command",
                new(){{"battleId","2078"},{"action","retreat"}},a).Cmd!;
        static GameActionResultDto Ticket()=>new(){ActionId="withdraw-1",ActionType="retreat_battle",
            OrderType="OrderBattleRetreat",Succeeded=true,OrderResponse="Valid",PostOrderResponse="Valid",
            PostOrderResponseValue=1,Message="private-receipt"};
        static void Put(TurnNotificationDto n,string key,object value)
        {
            n.Payload[key]=value;n.Fields[key]=Convert.ToString(value,CultureInfo.InvariantCulture)!;
        }
        static TurnNotificationDto Notice(EmpireCompleteHumanView a,EmpireCompleteHumanView z,
            int id=72,bool visibleOpponent=false)
        {
            var b=a.Military.ActiveBattles.Single();
            string role=b.ViewerTurn.OwnGroupRole;
            int me=a.Meta.EmpireIndex;
            var n=new TurnNotificationDto{Category="BattleAftermath",DataType="BattleAftermathNotificationData",
                ViewerEmpireIndex=me,NotificationId=id,ObservedAtTurn=39,FirstSeenTurn=39,IsNewThisTurn=true,
                PayloadComplete=false,Summary="private-heading"};
            Put(n,"BattleGUID",b.BattleGuid);Put(n,"VictoryType","Retreat");
            Put(n,"NumberOfRounds",0);Put(n,"WasAmbush",false);Put(n,"WasSiege",false);
            Put(n,role+"EmpireIndex",me);Put(n,role+"Result","Defeat");
            Put(n,role+"Units",1);Put(n,role+"DeadUnits",0);
            if (visibleOpponent)Put(n,role=="Attacker"?"DefenderEmpireIndex":"AttackerEmpireIndex",(me+1)%4);
            z.EventsAndNotifications.RecentNotifications.Add(n);
            z.EventsAndNotifications.NotificationCount=z.EventsAndNotifications.RecentNotifications.Count;
            return n;
        }
        static (OrderOutcomeKind Outcome,string Feedback) Verify(EmpireCompleteHumanView a,EmpireCompleteHumanView z,
            GameActionResultDto? ticket=null,GameActionCommandDto? cmd=null)=>
            SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(a.Meta.EmpireIndex,cmd??Command(a),ticket??Ticket(),a,z);
        static PlayerOrderObservation? Journal(EmpireCompleteHumanView a,EmpireCompleteHumanView z,
            GameActionResultDto? ticket=null,GameActionCommandDto? cmd=null)=>
            PlayerOrderObservation.Capture(a.Meta.EmpireIndex,39,a,new(true,"private-message",[(cmd??Command(a),ticket??Ticket())],z));
        static bool Result(PlayerOrderObservation? row)=>row?.Returned is {} j &&
            j.GetProperty("Selections").ValueKind==JsonValueKind.Array &&
            j.GetProperty("Selections")[0].ValueKind==JsonValueKind.Object &&
            j.GetProperty("Selections")[0].TryGetProperty("OwnRetreatResult",out _);
        static (TurnNotificationDto loss,TurnNotificationDto report) Delivered(EmpireCompleteHumanView a,
            EmpireCompleteHumanView z)
        {
            z.Military.ActiveBattles.Clear();
            int me=a.Meta.EmpireIndex,peer=(me+1)%4;
            var lost=new TurnNotificationDto{Category="BattleLost",DataType="BattleLostNotificationData",
                ViewerEmpireIndex=me,NotificationId=71,ObservedAtTurn=39,FirstSeenTurn=39,
                IsNewThisTurn=true,PayloadComplete=false,Summary="private-verdict"};
            Put(lost,"IsSiege",false);Put(lost,"IsAmbush",false);Put(lost,"IsRetreat",true);
            Put(lost,"OtherEmpireIndex",peer);Put(lost,"MoralLoss",1);
            var rows=z.EventsAndNotifications.RecentNotifications;
            rows.Add(lost);
            var note=Notice(a,z,visibleOpponent:true);
            BattleNoticeBinding.Attach(z.Meta,rows,[new(me,peer,lost.NotificationId,2078)]);
            Assert(note.ParticipantVerdictNotificationId==71,"Missing native loss linkage in fixture.");
            return (lost,note);
        }
        GroupWithdrawal277Tests(run,seat=>
        {
            var a=Frame(seat,99);var z=Frame(seat,105);
            Delivered(a,z);
            return (a,z,Command(a),Ticket());
        });
        run("Retreat20 a fresh directly linked major loss and own report still prove the same withdrawal",()=>
        {
            foreach(int seat in Enumerable.Range(0,4))
            foreach(bool attacking in new[]{true,false})
            foreach(bool wire in new[]{true,false})
            {
                var a=Frame(seat,6737,attacking);var z=Frame(seat,6759,attacking);
                var pair=Delivered(a,z);
                // The engine casts a nonzero fixed-point loss to Int32 for the banner.
                if(!attacking)Put(pair.loss,"MoralLoss",0);
                if(wire)z=JsonSerializer.Deserialize<EmpireCompleteHumanView>(JsonSerializer.Serialize(z))!;
                var check=Verify(a,z);var journal=Journal(a,z);
                Assert(check.Outcome==OrderOutcomeKind.Applied && Result(journal),
                    "A verified native loss wrongly blocked an independent own retreat report.");
                var proof=journal!.Returned!.Value.GetProperty("Selections")[0].GetProperty("OwnRetreatResult");
                Assert(proof.GetProperty("NotificationId").GetInt32()==72 && !new[]{"private-","MoralLoss",
                    "OtherEmpireIndex","ParticipantVerdictNotificationId"}.Any((check.Feedback+proof.GetRawText()).Contains),
                    "The banner must not replace the report or export peer data.");
            }
        });
        run("Retreat20 a victory, surrender or other viewer cannot lend a banner to a withdrawal",()=>
        {
            foreach(Action<TurnNotificationDto,TurnNotificationDto> damage in new Action<TurnNotificationDto,TurnNotificationDto>[]{
                (b,n)=>b.ViewerEmpireIndex=1,(b,n)=>b.ObservedAtTurn=38,(b,n)=>b.FirstSeenTurn=38,
                (b,n)=>b.IsNewThisTurn=false,(b,n)=>b.Turn=38,(b,n)=>b.NotificationId=73,
                (b,n)=>n.ParticipantVerdictNotificationId=70,(b,n)=>b.DataType="BattleWonNotificationData",
                (b,n)=>{b.Category="BattleWon";b.DataType="BattleWonNotificationData";},
                (b,n)=>Put(b,"OtherEmpireIndex",2),(b,n)=>Put(b,"IsRetreat",false),
                (b,n)=>Put(b,"IsSiege",true),(b,n)=>Put(b,"IsAmbush",true),
                (b,n)=>b.Payload["OtherEmpireIndex"]=2,(b,n)=>b.Payload["IsSiege"]=true,
                (b,n)=>b.Payload["IsAmbush"]=true,(b,n)=>b.Payload["IsRetreat"]="True",
                (b,n)=>b.Fields.Remove("IsRetreat"),(b,n)=>b.Payload.Remove("MoralLoss"),
                (b,n)=>b.Fields["MoralLoss"]="2",(b,n)=>Put(b,"BattleGUID",2078UL),
                (b,n)=>Put(n,"VictoryType","Surrender"),(b,n)=>Put(n,"DefenderResult","Draw"),
                (b,n)=>Put(n,"BattleGUID",2020UL),(b,n)=>Put(n,"AttackerEmpireIndex",2),
                (b,n)=>{n.Fields.Remove("AttackerEmpireIndex");n.Payload.Remove("AttackerEmpireIndex");}})
            {
                var a=Frame(0,6737);var z=Frame(0,6759);
                var pair=Delivered(a,z);damage(pair.loss,pair.report);
                Assert(Verify(a,z).Outcome==OrderOutcomeKind.PendingOrUnverified && !Result(Journal(a,z)),
                    "Unmatched or contradictory paired notifications.");
            }
        });
        run("Retreat20 linked results reject reused ids, crossed loads, missing contacts and minor factions",()=>
        {
            for(int i=0;i<13;i++)
            {
                var a=Frame(0,6737);var z=Frame(0,6759);var (b,n)=Delivered(a,z);
                var rows=z.EventsAndNotifications.RecentNotifications;
                switch(i)
                {
                    case 0:a.EventsAndNotifications.RecentNotifications.Add(b);a.EventsAndNotifications.NotificationCount=1;break;
                    case 1:rows.Add(b);break;
                    case 2:rows.Add(n);break;
                    case 3:var old=Notice(a,z,73,true);Put(old,"BattleGUID",2200UL);
                        old.ParticipantVerdictNotificationId=71;break;
                    case 4:z.Meta.KnownFameStandings.Clear();break;
                    case 5:a.Meta.KnownFameStandings.Clear();break;
                    case 6:z.Meta.LoadId="new";break;
                    case 7:a.Meta.NumberOfMajorEmpires=3;break;
                    case 8:z.Meta.KnownFameStandings.Add(new(){EmpireIndex=1});break;
                    case 9:rows.Remove(b);break;
                    case 11:z.Meta.KnownFameStandings.Single(r=>r.EmpireIndex==1).IsSelf=true;break;
                    case 12:a.Meta.BridgeVersion=z.Meta.BridgeVersion="0.6.19";break;
                    case 10:
                        a.Military.ActiveBattles[0].AttackerEmpireIndex=5;
                        Put(b,"OtherEmpireIndex",5);Put(n,"AttackerEmpireIndex",5);break;
                }
                z.EventsAndNotifications.NotificationCount=rows.Count;
                var cmd=Command(a);
                Assert(cmd!=null && Verify(a,z,cmd:cmd).Outcome==OrderOutcomeKind.PendingOrUnverified &&
                    !Result(Journal(a,z,cmd:cmd)),"Unbound peer, seat or link #"+i);
            }
        });
        run("Retreat11 same-turn player notice proves withdrawal when the opponent was withheld",()=>
        {
            foreach(int seat in Enumerable.Range(0,4))
            foreach(bool attacking in new[]{true,false})
            foreach(bool visible in new[]{true,false})
            {
                var a=Frame(seat,6737,attacking);var z=Frame(seat,6759,attacking);
                z.Military.ActiveBattles.Clear();Notice(a,z,visibleOpponent:visible);
                z=JsonSerializer.Deserialize<EmpireCompleteHumanView>(JsonSerializer.Serialize(z))!;
                var check=Verify(a,z);
                Assert(check.Outcome==OrderOutcomeKind.Applied && check.Feedback.Contains("Defeat") &&
                    check.Feedback.Contains("Retreat") && check.Feedback.Contains("2078") && !check.Feedback.Contains("private-"),check.Feedback);
            }
        });
        run("Retreat11 journal keeps the observed own outcome separate from both hidden and known opponents",()=>
        {
            foreach(bool visible in new[]{true,false})
            {
                var a=Frame(0,6737);var z=Frame(0,6759);z.Military.ActiveBattles[0].BattleGuid=2128;
                var n=Notice(a,z,visibleOpponent:visible);
                var j=Journal(a,z)!;
                Assert(Result(j),"Missing the returned own report.");
                var r=j.Returned!.Value.GetProperty("Selections")[0].GetProperty("OwnRetreatResult");
                Assert(r.GetProperty("ObservedAtTurn").GetInt32()==39 && r.GetProperty("SeenInFrame").GetInt32()==6759 &&
                    r.GetProperty("OwnGroupRole").GetString()=="Defender" && r.GetProperty("GroupResult").GetString()=="Defeat" &&
                    r.GetProperty("VictoryType").GetString()=="Retreat" && r.GetProperty("NumberOfRounds").GetInt32()==0 &&
                    r.GetProperty("BattleGuid").GetUInt64()==2078 && r.GetProperty("NotificationId").GetInt32()==72,
                    "The result drifted to another selection.");
                string s=JsonSerializer.Serialize(j);
                Assert(!new[]{"AttackerEmpireIndex","DefenderEmpireIndex","private-","2128","1480"}.Any(s.Contains),
                    "Exported unrelated or private data.");
                Put(n,"NumberOfRounds",2);Assert(JsonSerializer.Serialize(j)==s,"Mutable journal.");
            }
        });
        run("Retreat11 no return, another battle, a moving army and a later retained report do not confirm a ticket",()=>
        {
            var a=Frame(0,6737);var z=Frame(0,6759);
            void Pending()=>Assert(Verify(a,z).Outcome==OrderOutcomeKind.PendingOrUnverified && !Result(Journal(a,z)),
                "A missing same-turn notice became a result.");
            z.Military.ActiveBattles.Clear();Pending();
            z.Military.ActiveBattles.Add(Frame(0,6759).Military.ActiveBattles[0]);
            z.Military.ActiveBattles[0].BattleGuid=2128;Pending();
            var army=z.Military.OwnArmies.Single();army.TileIndex=2542;army.IsRetreating=true;Pending();
            z.Military.RetainedBattleResults=[new(){GameId=z.Meta.GameId,LoadId=z.Meta.LoadId,ViewerEmpireIndex=0,
                ObservedAtTurn=39,ObservedAtFrame=6910,BattleGuid=2078,OwnGroupRole="Defender",GroupResult="Defeat",
                VictoryType="Retreat",NumberOfRounds=0,NumberOfOwnUnits=1}];
            z.Meta.Turn=40;z.Meta.SandboxFrame=6971;Pending();
            Notice(a,z);Pending();
        });
        run("Retreat11 malformed, duplicated, stale or contradictory aftermath evidence stays unverified",()=>
        {
            var a=Frame(0,6737);
            foreach(Action<TurnNotificationDto> alter in new Action<TurnNotificationDto>[]{
                n=>n.ViewerEmpireIndex=1,n=>n.ObservedAtTurn=38,n=>n.FirstSeenTurn=38,n=>n.IsNewThisTurn=false,
                n=>n.Turn=38,n=>n.ParticipantVerdictNotificationId=1,n=>Put(n,"WasSiege",true),
                n=>n.Category="BattleWon",n=>n.DataType="BattleWonNotificationData",
                n=>Put(n,"BattleGUID",2128UL),n=>Put(n,"VictoryType","Annihilation"),n=>Put(n,"DefenderResult","Victory"),
                n=>Put(n,"DefenderEmpireIndex",1),n=>Put(n,"AttackerEmpireIndex",3),n=>Put(n,"AttackerResult","Victory"),
                n=>Put(n,"NumberOfRounds",1),n=>Put(n,"WasAmbush",true),n=>Put(n,"DefenderDeadUnits",2),
                n=>n.Payload["DefenderResult"]="Victory",n=>n.Payload["BattleGUID"]=2128UL,n=>n.Payload.Remove("WasSiege"),
                n=>n.Fields.Remove("VictoryType"),n=>n.Payload["NumberOfRounds"]="0"})
            {
                var z=Frame(0,6759);z.Military.ActiveBattles.Clear();
                alter(Notice(a,z,visibleOpponent:true));
                Assert(Verify(a,z).Outcome!=OrderOutcomeKind.Applied && !Result(Journal(a,z)),"Malformed report.");
            }
            foreach(int i in Enumerable.Range(0,10))
            {
                a=Frame(0,6737);
                var z=Frame(0,6759);z.Military.ActiveBattles.Clear();Notice(a,z,visibleOpponent:true);
                switch(i)
                {
                    case 0:Notice(a,z,73);break;
                    case 1:Notice(a,z);break;
                    case 2:Notice(a,a,50);break;
                    case 3:Put(Notice(a,a),"BattleGUID",123UL);break;
                    case 4:z.EventsAndNotifications.NotificationsTruncated=true;break;
                    case 5:a.EventsAndNotifications.UnreadableNotificationCount=1;break;
                    case 6:z.EventsAndNotifications.NotificationCount=2;break;
                    case 7:z.Meta.LoadId="changed";break;
                    case 8:z.Meta.SandboxFrame=a.Meta.SandboxFrame;break;
                    case 9:a.UnavailableSections.Add("EventsAndNotifications");break;
                }
                Assert(Verify(a,z).Outcome!=OrderOutcomeKind.Applied && !Result(Journal(a,z)),"Other frame or duplicate #"+i);
            }
        });
        run("Retreat11 only the submitted command with a complete original receipt can bind the result",()=>
        {
            var a=Frame(0,6737);var z=Frame(0,6759);z.Military.ActiveBattles.Clear();
            Notice(a,z,visibleOpponent:true);
            foreach(Action<GameActionResultDto> alter in new Action<GameActionResultDto>[]{
                t=>t.ActionId="previous",t=>t.ActionType="confirm_battle",t=>t.OrderType="OrderBattleConfirm",
                t=>t.OrderResponse="Invalid",t=>t.PostOrderResponse=null,t=>t.PostOrderResponse="Fail",
                t=>t.PostOrderResponseValue=null,t=>t.PostOrderResponseValue=0,t=>t.IsTimeout=true,
                t=>t.FailureCode="NotAllowed",t=>t.EngagementReceipt="unrelated",t=>t.Succeeded=false})
            {
                var ticket=Ticket();alter(ticket);
                Assert(Verify(a,z,ticket).Outcome!=OrderOutcomeKind.Applied && !Result(Journal(a,z,ticket)),"Invalid receipt.");
            }
            var cmd=Command(a);cmd.Parameters["enabled"]="true";
            Assert(Verify(a,z,cmd:cmd).Outcome!=OrderOutcomeKind.Applied && !Result(Journal(a,z,cmd:cmd)),"Unexpected arguments.");
        });
        run("Retreat11 starting a retreat is separate from confirming the final outcome",()=>
        {
            foreach(bool mid in new[]{true,false})
            {
                var a=Frame(0,6737);var z=Frame(0,6759);
                var b=a.Military.ActiveBattles.Single();var next=z.Military.ActiveBattles.Single();
                if(mid)
                {
                    b.BattleState=b.ViewerTurn.BattleState=next.BattleState=next.ViewerTurn.BattleState="ContenderRound";
                    b.CurrentRound=next.CurrentRound=1;
                    b.ViewerTurn.OwnRetreatInProgress=false;next.ViewerTurn.OwnRetreatInProgress=true;
                }
                else next.BattleState=next.ViewerTurn.BattleState="DefenderRetreat";
                var check=Verify(a,z);var row=Journal(a,z)!;
                Assert(check.Outcome==OrderOutcomeKind.Applied && check.Feedback.Contains("started withdrawing") &&
                    check.Feedback.Contains("unverified") && !Result(row),"Started retreat treated as a final result.");
                if(mid)Assert(row.Returned!.Value.GetProperty("Selections")[0].GetProperty("OwnBattle")
                    .GetProperty("OwnRetreatInProgress").GetBoolean(),"Dropped live retreat progress.");
                next.ViewerTurn.OwnContenderVerified=false;
                Assert(Verify(a,z).Outcome!=OrderOutcomeKind.Applied,"Unverified participant.");
                next.ViewerTurn.OwnContenderVerified=true;
                if(mid)b.ViewerTurn.OwnRetreatInProgress=true;
                else b.ViewerTurn.OwnConfirmationReady=true;
                Assert(Verify(a,z).Outcome!=OrderOutcomeKind.Applied,"Evidence already true on input.");
            }
        });
        run("R278 retreat requires a side-specific observation even after ready",()=>
        {
            foreach(bool attacker in new[]{false,true})
            foreach(string phase in new[]{"AttackerRetreat","DefenderRetreat","Result","ResultAcknowledge"})
            {
                var a=Frame(0,6737,attacker);var z=Frame(0,6759,attacker);
                var command=Command(a);var next=z.Military.ActiveBattles.Single();
                next.BattleState=next.ViewerTurn.BattleState=next.Report.SimulationBattleState=phase;
                bool own=phase==(attacker?"AttackerRetreat":"DefenderRetreat");
                var reading=Verify(a,z,cmd:command);
                Assert(reading.Outcome==(own?OrderOutcomeKind.Applied:OrderOutcomeKind.PendingOrUnverified) &&
                    reading.Feedback.Contains("started withdrawing",StringComparison.Ordinal)==own &&
                    !Result(Journal(a,z,cmd:command)),"A phase became a closed report or confirmed the other side.");
                a.Meta.IsReady=true;z.Meta.Turn++;
                var boundary=SimulationOrderToolHandler.TryBoundaryEndRound(0,command,Ticket(),a,z);
                Assert(own?boundary?.Outcome==OrderOutcomeKind.Applied &&
                    boundary.Value.Feedback.Contains("unverified",StringComparison.Ordinal):boundary==null,
                    "Carried a result screen or the other side's withdrawal across turns.");
            }
        });
        // Keep valid history visible even when it cannot be assigned to this command.
        static void CheckRetainedFrame(int? delta,bool readable,bool confirmed)
        {
            foreach(bool attacking in new[]{false,true})
            {
                var a=Frame(0,40,attacking);var z=Frame(0,46,attacking);
                var cmd=Command(a);var ticket=Ticket();var battle=a.Military.ActiveBattles.Single();
                a.Meta.IsReady=true;z.Meta.Turn++;z.Military.ActiveBattles.Clear();
                var retained=new RetainedBattleResult
                {
                    GameId=a.Meta.GameId,LoadId=a.Meta.LoadId,ViewerEmpireIndex=0,NotificationId=7,
                    ObservedAtTurn=a.Meta.Turn,ObservedAtFrame=a.Meta.SandboxFrame+delta,BattleGuid=battle.BattleGuid,
                    OwnGroupRole=battle.ViewerTurn.OwnGroupRole,GroupResult="Defeat",VictoryType="Retreat",
                    WasSiege=false,WasAmbush=false,NumberOfRounds=0,NumberOfOwnUnits=1
                };
                z.Military.RetainedBattleResults.Add(retained);
                Assert(HumankindArena.PlayerScope.BattleResultHistory.Safe(z)==readable,
                    "Unexpected archive visibility at the retention boundary.");
                var edge=SimulationOrderToolHandler.TryBoundaryEndRound(0,cmd,ticket,a,z);
                var result=Verify(a,z,ticket,cmd);
                Assert(confirmed
                    ? edge?.Outcome==OrderOutcomeKind.Applied && result.Outcome==OrderOutcomeKind.Applied &&
                      result.Feedback.Contains("confirms withdrawal",StringComparison.Ordinal)
                    : edge==null && result.Outcome==OrderOutcomeKind.PendingOrUnverified &&
                      !result.Feedback.Contains("confirms withdrawal",StringComparison.Ordinal),
                    "Wrong cross-turn retreat disposition for retained frame offset "+delta);
                Assert(z.Military.RetainedBattleResults.Single()==retained && ticket.Succeeded &&
                    ticket.PostOrderResponseValue==1,"Readback changed the archive or the accepted ticket.");
            }
        }
        run("R286 retained retreat before the command input stays unverified",()=>CheckRetainedFrame(-1,true,false));
        run("R286 retained retreat tied with the command input stays unverified",()=>CheckRetainedFrame(0,true,false));
        run("R286 retained retreat permits the first later frame and inclusive result frame",()=>
        {
            CheckRetainedFrame(1,true,true);
            CheckRetainedFrame(6,true,true);
            CheckRetainedFrame(7,false,false);
            CheckRetainedFrame(null,false,false);
        });
        run("R286 a carried own notification can still confirm retreat without an archived frame",()=>
        {
            var a=Frame(0,40);var z=Frame(0,46);var cmd=Command(a);
            a.Meta.IsReady=true;z.Meta.Turn++;z.Military.ActiveBattles.Clear();
            var note=Notice(a,z,visibleOpponent:true);
            note.Turn=note.FirstSeenTurn=a.Meta.Turn;
            note.ObservedAtTurn=z.Meta.Turn;note.IsNewThisTurn=false;note.Flags="UsedToBeDeletionLocked";
            Assert(z.Military.RetainedBattleResults.Count==0 &&
                Verify(a,z,Ticket(),cmd).Outcome==OrderOutcomeKind.Applied,"Lost the independent carried notice.");
        });
        run("R278 a result screen without an own withdrawal report stays pending until the bound result",()=>
        {
            var a=Frame(0,6737);var z=Frame(0,6759);
            var command=Command(a);var ticket=Ticket();
            var next=z.Military.ActiveBattles.Single();
            next.BattleState=next.ViewerTurn.BattleState=next.Report.SimulationBattleState="Result";
            next.CurrentRound=next.Report.RoundCount=1;
            // The naval flag is not a result-phase signal, even if a stale value is supplied.
            next.ViewerTurn.OwnRetreatInProgress=true;
            Assert(Verify(a,z,ticket,command).Outcome==OrderOutcomeKind.PendingOrUnverified,
                "Round advance or stale flag became a withdrawal.");
            var closed=Frame(0,6763);closed.Military.ActiveBattles.Clear();
            var n=Notice(a,closed);
            Put(n,"VictoryType","Surrender");
            Assert(Verify(a,closed,ticket,command).Outcome==OrderOutcomeKind.PendingOrUnverified,
                "A surrender was reported as retreat.");
            Put(n,"VictoryType","Retreat");
            var result=Verify(a,closed,ticket,command);
            Assert(result.Outcome==OrderOutcomeKind.Applied &&
                result.Feedback.Contains("[Stage=AftermathConfirmed;",StringComparison.Ordinal) &&
                Result(Journal(a,closed,ticket,command)),"Lost a matching later own retreat report.");
        });
        run("Retreat11 input authority, phase and own group must remain attributable to this seat",()=>
        {
            foreach(Action<BattleCompleteState> alter in new Action<BattleCompleteState>[]{
                b=>b.ViewerTurn.PlayerControlEnabled=false,b=>b.ViewerTurn.OwnContenderVerified=null,
                b=>b.ViewerTurn.ViewerRole="Reinforcement",b=>b.ViewerTurn.OwnGroupRole="Attacker",
                b=>b.ViewerTurn.OwnConfirmationReady=true,b=>b.ViewerTurn.CanRetreatNow=null,
                b=>b.ViewerTurn.OwnRetreatInProgress=true,b=>b.IsFinished=true,b=>b.CurrentRound=null,
                b=>b.ViewerTurn.CurrentTurn=-1,b=>b.ViewerTurn.BattleState="Deployment",
                b=>b.ViewerTurn.EmpireIndex=1,b=>b.DefenderEmpireIndex=2,b=>b.AttackerEmpireIndex=0})
            {
                var a=Frame(0,6737);var z=Frame(0,6759);z.Military.ActiveBattles.Clear();
                Notice(a,z);var cmd=Command(a);
                alter(a.Military.ActiveBattles.Single());
                Assert(Verify(a,z,cmd:cmd).Outcome!=OrderOutcomeKind.Applied && !Result(Journal(a,z,cmd:cmd)),
                    "Ambiguous old participant.");
            }
            var v=Frame(0,6737);var b=v.Military.ActiveBattles.Single();
            b.BattleType="Siege";b.ViewerTurn.OwnGroupRole="Attacker";
            var after=Frame(0,6759);after.Military.ActiveBattles.Clear();
            var notice=Notice(v,after,visibleOpponent:true);Put(notice,"WasSiege",true);
            Assert(Verify(v,after).Outcome==OrderOutcomeKind.Applied && Result(Journal(v,after)),
                "The original side must be used when a sortie reverses tactical roles.");
        });
        run("Retreat11 one order observes first an empty frame, then this player's battle report",()=>
        {
            var a=Frame(0,6737);var empty=Frame(0,6759);var z=Frame(0,6763);
            empty.Military.ActiveBattles.Clear();z.Military.ActiveBattles.Clear();
            a.Military.ActiveBattles.Single().DefenderRetreatFailures="None";
            Notice(a,z);
            foreach(var v in new[]{empty,z})PlayerViewBoundary.Check(v,0,a.Meta.GameId,39);
            var http=new ScriptedObservations();
            http.Add(new GameActionBatchResponse{EmpireIndex=0,Turn=39,TotalCommands=1,SucceededCount=1,Results=[Ticket()]});
            http.Add(empty);http.Add(z);
            using var bridge=new BridgeApiClient(new HttpClient(http){BaseAddress=new Uri("http://replay.invalid/")});
            bridge.BindLiveMatch(new(){GameId=a.Meta.GameId,LoadId=a.Meta.LoadId,IsInGame=true,Turn=39,
                PluginVersion=a.Meta.BridgeVersion});
            bridge.BindPlayerTurn(39);
            var ctx=new ToolSessionContext(39,0,new(){RequireManualBattles=true,MapDiskSyncMode="Disabled"},bridge,null!,null!);
            using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(4));
            var result=new SimulationOrderToolHandler().ExecuteAsync(ctx,new(){Id="withdraw-1",Name="battle_command"},
                TurnToolCatalog.AllSpecs["battle_command"],new(){{"battleId","2078"},{"action","retreat"}},a,timeout.Token)
                .GetAwaiter().GetResult();
            var row=PlayerOrderObservation.Capture(0,39,a,result);
            Assert(result.Succeeded && result.AuditedActions.Single().Res.OutcomeKind==OrderOutcomeKind.Applied &&
                http.Requests.Count(r=>r.StartsWith("POST "))==1 && http.Requests.Count(r=>r.StartsWith("GET "))==2 &&
                row?.InputFrame==6737 && row.ReturnedFrame==6763 && Result(row),
                "Missing the newer frame or unexpected dispatch. "+result.ErrorCode+" count="+http.Requests.Count);
        });
    }
}
