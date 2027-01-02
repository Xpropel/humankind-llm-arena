using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunEngagementContradictions318Tests(Action<string,Action> run)
    {
        static void Verify(string target,string edit,bool applied,string result="Victory",string kind="NoContest")
        {
            const string here="(2,0#2)", elsewhere="(1,0#1)";
            string token=new('C',32);
            bool field=target=="Army",siege=target=="MainBorough";
            var before=FieldView();
            var after=FieldView();
            after.Meta.SandboxFrame++;
            foreach (var page in new[]{before,after})
            {
                page.Meta.BridgeVersion=ArenaRelease.Current;
                page.Meta.IsAlive=true;
                if (field)continue;
                page.Military.VisibleForeignArmies.Clear();
                var hex=page.Map.ExploredHexTiles[2];
                hex.VisibleArmyGuid=0;
                hex.VisibleDistrictGuid=900;
                hex.TerritoryIndex=12;
                hex.DistrictName=siege?"Extension_MainBorough":"Extension_Base_Food";
                page.Map.ExploredTerritories.Add(new(){TerritoryIndex=12,OwnerEmpireIndex=2,SettlementGuid=901});
            }
            var cmd=new GameActionCommandDto{ActionType="create_battle",ActionId="test",
                Parameters=new(){{"attackerArmyGuid","33"},{"targetGuid",field?"500":"900"},{"targetTileIndex","2"}}};
            var ticket=new GameActionResultDto
            {
                ActionType=cmd.ActionType,ActionId=cmd.ActionId,Succeeded=true,OrderType="OrderCreateBattle",
                OrderResponse="Valid",PostOrderResponse="Valid",PostOrderResponseValue=1,
                SubmittedTargetTile=2,SubmittedTargetKind=target,EngagementReceipt=token
            };
            if (siege)ticket.SubmittedVisibleSettlement=901;
            var report=EndNote(1,2);
            report.ObservedAtTurn=127;
            report.ViewerEmpireIndex=1;
            report.EngagementReceipt=token;
            report.Fields["OwnGroupRole"]="Attacker";
            report.Fields["AttackerResult"]=result;
            report.Fields["VictoryType"]=kind;
            report.Fields["WasAmbush"]="False";
            report.Fields["WasSiege"]=siege?"True":"False";
            string category=result=="Defeat"?"BattleLost":"BattleWon";
            var banner=new TurnNotificationDto
            {
                NotificationId=22,Turn=127,ObservedAtTurn=127,FirstSeenTurn=127,ViewerEmpireIndex=1,IsNewThisTurn=true,
                Category=category,DataType=category+"NotificationData",
                Fields={{"OtherEmpireIndex","2"},{"BattlePosition",here},{"IsSiege",report.Fields["WasSiege"]},{"IsAmbush","False"}}
            };
            var notes=after.EventsAndNotifications.RecentNotifications;
            if (edit!="absent")notes.Add(banner);
            notes.Add(report);
            switch (edit)
            {
                case "absent": case "matching": break;
                case "ambush": banner.Fields["IsAmbush"]="True";break;
                case "wrong peer": banner.Fields["OtherEmpireIndex"]="3";break;
                case "wrong site": banner.Fields["BattlePosition"]=elsewhere;break;
                case "wrong siege": banner.Fields["IsSiege"]=siege?"False":"True";break;
                case "other event":
                    banner.Fields["OtherEmpireIndex"]="3";
                    banner.Fields["BattlePosition"]=elsewhere;
                    break;
                case "prior":
                    banner.Fields["BattlePosition"]=elsewhere;
                    before.EventsAndNotifications.RecentNotifications.Add(banner);
                    before.EventsAndNotifications.NotificationCount=1;
                    break;
                case "linked": case "linked wrong site": case "linked no receipt": case "invalid link":
                    BattleNoticeBinding.Attach(after.Meta,notes,[new(1,2,22,99)]);
                    Assert(report.ParticipantVerdictNotificationId==22,"The fixture did not bind a native notice.");
                    if (edit=="linked wrong site")banner.Fields["BattlePosition"]=elsewhere;
                    if (edit=="linked no receipt")ticket.EngagementReceipt=report.EngagementReceipt=null;
                    if (edit=="invalid link")banner.Fields["OtherEmpireIndex"]="3";
                    break;
                case "other battle":
                    banner.Fields["BattlePosition"]=elsewhere;
                    var other=new TurnNotificationDto
                    {
                        NotificationId=24,Turn=127,ObservedAtTurn=127,FirstSeenTurn=127,ViewerEmpireIndex=1,IsNewThisTurn=true,
                        Category="BattleAftermath",DataType="BattleAftermathNotificationData",
                        Fields={{"BattleGUID","100"},{"AttackerEmpireIndex","2"},{"DefenderEmpireIndex","1"},
                            {"WasSiege",report.Fields["WasSiege"]},{"WasAmbush","False"},{"NumberOfRounds","1"},
                            {"OwnGroupRole","Defender"},{"DefenderResult",result},{"DefenderUnits","1"},
                            {"DefenderDeadUnits","0"},{"VictoryType","Attrition"}}
                    };
                    notes.Insert(1,other);
                    BattleNoticeBinding.Attach(after.Meta,notes,[new(1,2,22,100)]);
                    Assert(other.ParticipantVerdictNotificationId==22,"Missing independent battle binding.");
                    break;
                case "no receipt": ticket.EngagementReceipt=report.EngagementReceipt=null;break;
                case "bad token": ticket.EngagementReceipt=new string('D',32);break;
                case "duplicate banner":
                    notes.Add(new(){NotificationId=25,Turn=127,ObservedAtTurn=127,FirstSeenTurn=127,
                        ViewerEmpireIndex=1,IsNewThisTurn=true,Category=category,DataType=banner.DataType,
                        Fields=new(banner.Fields)});
                    break;
                default: throw new ArgumentException("Unknown evidence mutation.");
            }
            after.EventsAndNotifications.NotificationCount=notes.Count;
            var check=SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1,cmd,ticket,before,after);
            Assert(check.Outcome==(applied?OrderOutcomeKind.Applied:OrderOutcomeKind.PendingOrUnverified) &&
                (!applied || check.Feedback.Contains("closed | outcome unconfirmed",StringComparison.Ordinal)) &&
                !new[]{"Victory","Defeat","Draw","MUST_NOT_RENDER",token,here,elsewhere}.Any(check.Feedback.Contains),
                $"Unexpected engagement attribution for {target}, {result}/{kind}, {edit}.");
        }

        foreach (string target in new[]{"Army","District","MainBorough"})
        {
            run($"R318 {target} conflicting banners cannot validate an ambiguous result",()=>{
                foreach (string result in new[]{"Victory","Defeat"})
                foreach (string edit in new[]{"wrong siege","wrong peer","wrong site","ambush","linked wrong site","invalid link"})
                    Verify(target,edit,false,result);
                Verify(target,"wrong siege",false,"Victory","Unknown");
                Verify(target,"wrong peer",false,"Defeat","SiegeContinued");
                if (target!="Army")Verify(target,"duplicate banner",false);
            });
            run($"R318 {target} independent engagement evidence neither needs nor establishes a winner",()=>{
                foreach (string edit in new[]{"absent","matching","linked","other event","prior","other battle"})
                    Verify(target,edit,true);
                Verify(target,"linked",true,"Defeat");
                Verify(target,"matching",true,"Draw");
                Verify(target,"absent",true,"Victory","None");
                Verify(target,"no receipt",false);
                Verify(target,"linked no receipt",false);
                Verify(target,"bad token",false);
            });
        }
    }
}
