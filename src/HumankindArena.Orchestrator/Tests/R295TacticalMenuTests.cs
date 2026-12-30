using System.Text.Json;
using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunR295TacticalMenuTests(Action<string,Action> run,Func<EmpireCompleteHumanView> fixture)
    {
        const string choice="Consider remaining units. A listed end_round needs no preview.";
        const string wake="Avoid pairing view_panel with end_round. This wake may close before results.";
        EmpireCompleteHumanView Page()
        {
            var v=fixture();
            v.Meta.EmpireGuid=73;
            v.Meta.EmpireName="Example";
            v.EraAndCulture.CurrentFactionName="Fixture";
            v.EraAndCulture.CurrentFactionLocalizedName="Example";
            foreach(var peer in v.Meta.KnownFameStandings)
            {
                peer.IsAlive=true;
                peer.EmpireName=peer.IsSelf ? "Example" : "Peer";
            }
            var b=v.Military.ActiveBattles.Single();
            b.ViewerTurn.AutoDeploy=false;
            b.Report.Units[0].ArmyGuid=54;
            return v;
        }
        static JsonElement Tool(EmpireCompleteHumanView v,bool reply,string name="battle_command")
        {
            var menu=EmpireTurnToolSession.PlayerPalette(v,new HashSet<string>(),manual:true,replies:reply);
            int at=menu.ActiveToolNames.IndexOf(name);
            return at<0 ? default : JsonSerializer.SerializeToElement(menu.OpenAiTools[at]).GetProperty("function");
        }
        static JsonElement Fields(JsonElement fn)=>fn.GetProperty("parameters").GetProperty("properties");
        static string[] Offered(JsonElement fn,string key)=>fn.ValueKind==JsonValueKind.Undefined ? [] :
            Fields(fn).GetProperty(key).GetProperty("enum").EnumerateArray().Select(x=>x.GetString()!).ToArray();
        static string Description(JsonElement fn)=>fn.ValueKind==JsonValueKind.Undefined?"":fn.GetProperty("description").GetString()!+
            " "+Fields(fn).GetProperty("action").GetProperty("description").GetString()!;
        static bool CanEnd(EmpireCompleteHumanView v,string id)=>
            EmpireTurnToolSession.CombatInputAllowed("battle_command",new(){{"battleId",id},{"action","end_round"}},v);
        static string Wake(EmpireCompleteHumanView v,bool high)=>
            TurnPromptAssembler.WakeUpReply(v,new ManualRepository(Path.Combine(TestProjectRoot,"manuals")),
                policy:high?PromptBudgetPolicy.HighCapacity1M70:PromptBudgetPolicy.Legacy80K)?.PromptMarkdown ?? "";

        run("R295 tactical menu keeps the player's end-round choice with or without eligible units",()=>
        {
            foreach(bool finished in new[]{true,false})
            foreach(bool reply in new[]{true,false})
            {
                var v=Page();
                var actor=v.Military.ActiveBattles[0].Report.Units[0];
                actor.ViewerTurn.IsTurnFinished=finished;actor.ViewerTurn.IsDeployedAndIdle=!finished;
                actor.CanAttack=!finished;actor.CanMove=!finished;
                var fn=Tool(v,reply);
                var actions=Offered(fn,"action");
                var text=Description(fn);
                Assert(CanEnd(v,"99") && actions.Contains("end_round") && actions.Contains("attack_unit")==!finished &&
                    actions.Contains("move_unit")==!finished && !actions.Contains("instant") &&
                    Fields(fn).GetProperty("enabled").GetProperty("enum").EnumerateArray().Single().ValueKind==JsonValueKind.False,
                    "The hint must leave manual controls and the current actor check intact.");
                Assert(text.Split(choice,StringSplitOptions.None).Length==2 && !text.Contains("Read target previews before") &&
                    text.Contains("battle:<battleId> full view") && text.Contains(":roster units/phase") &&
                    text.Contains(":targets combat contacts") && text.Contains(":unit:<battleUnitId>:<x>:<y>") &&
                    text.Contains("one battle_command per battle per response") && text.Contains("HaltedForRefresh") &&
                    text.Contains(wake)==reply && (reply || text.Contains("Do not queue :unit or :attacks") &&
                        text.Contains("ContenderRound and ActingSide=own") && text.Contains("Refresh after each order.")),
                    "Do not require previews to finish, skip unit choices, or promise a follow-up.");
                Assert(EmpireTurnToolSession.ManualInputNotice(v,1,127,true)==
                    "Manual input for E1 at T127 F332. Instant resolution and AI delegation are disabled.\n"+
                    "battleId=99, phase=ContenderRound. Inspect view_panel(tab=\"military\",targetId=\"battle:99\"). Use end_round to finish this phase.",
                    "Historical clock grammar changed.");
            }
        });

        run("R295 tactical menu scopes the choice to a listed battle as control changes",()=>
        {
            var v=Page();
            var one=v.Military.ActiveBattles[0];var two=Page().Military.ActiveBattles[0];
            two.BattleGuid=71;two.ViewerBattleSlot=1;two.EmpirePlayingIndex=2;
            two.Report.Units[0].ArmyGuid=52;two.Report.Units[0].BattleUnitGuid=77;two.BattleUnits[0].OwnBattleUnitGuid=77;two.Report.Units[0].UnitGuid=45;
            v.Military.ActiveBattles.Add(two);
            foreach(bool reply in new[]{false,true})
            {
                void Only(string own,string other)
                {
                    var fn=Tool(v,reply);
                    Assert(Offered(fn,"battleId").SequenceEqual(new[]{own}) && CanEnd(v,own) && !CanEnd(v,other) &&
                        Description(fn).Contains(choice),"Another battle inherited the acting side's command.");
                }
                one.EmpirePlayingIndex=1;two.EmpirePlayingIndex=2;Only("99","71");
                one.EmpirePlayingIndex=2;two.EmpirePlayingIndex=1;Only("71","99");
                two.EmpirePlayingIndex=2;
                var waiting=Tool(v,reply);
                Assert(!Offered(waiting,"action").Contains("end_round") && !Description(waiting).Contains(choice) &&
                    !CanEnd(v,"99") && !CanEnd(v,"71"),"No active side, no end-round offer.");
            }
            var deploy=Page();var b=deploy.Military.ActiveBattles[0];
            b.BattleState=b.ViewerTurn.BattleState=b.Report.SimulationBattleState="Deployment";
            b.ViewerTurn.DeploymentReady=false;
            foreach(bool reply in new[]{false,true})
            {
                var fn=Tool(deploy,reply);
                Assert(Offered(fn,"action").Contains("end_deployment") && !Description(fn).Contains(choice) &&
                    !CanEnd(deploy,"99"),"Deployment received combat guidance.");
            }
        });

        run("R295 tactical menu preserves low and high capacity wake dossiers and focused reads",()=>
        {
            foreach(bool high in new[]{false,true})
            {
                var v=Page();
                string prompt=Wake(v,high);
                Assert(prompt.Contains("## Battle 99") && prompt.Contains("ActingSide=own") &&
                    prompt.Contains("battle:99:roster") && prompt.Contains("`:targets` for contacts") &&
                    prompt.Contains("Full: `view_panel(tab=\"military\", targetId=\"battle:99\")") &&
                    prompt.Contains("A missing contact does not establish the outcome."),"Wake dossier or full panel path lost.");
                string Read(string suffix)=>EnginePanelInspector.InspectReplyMilitary(v,"battle:99"+suffix,high);
                string full=Read(""),roster=Read(":roster"),contacts=Read(":targets");
                Assert(full.Contains("Combat rules:") && roster.Contains("ActingSide=own") &&
                    contacts.Contains("Own battleUnitId list") && contacts.Length<roster.Length && roster.Length<full.Length,
                    "Focused views must not require a second full field to identify available actors.");
                var b=v.Military.ActiveBattles.Single();
                b.BattleState=b.Report.SimulationBattleState=b.ViewerTurn.BattleState="Deployment";
                b.ViewerTurn.DeploymentReady=false;
                string placement=Wake(v,high);
                Assert(placement.Contains("## Battle 99") && placement.Contains("battle:99:roster") &&
                    !placement.Contains("`:targets` for contacts"),"A deployment roster is not a combat preview.");
                b.ViewerTurn.EmpireIndex=2;
                Assert(Wake(v,high)=="","A misrouted roster supplied a player decision.");
            }
        });

        EmpireCompleteHumanView Pin(bool active=false)
        {
            var v=Page();
            if(!active)v.Military.ActiveBattles.Clear();
            var events=v.EventsAndNotifications;
            events.UnreadableNotificationCount=0;events.NotificationsTruncated=false;events.NotificationCount=1;
            events.RecentNotifications=[new(){DataType="BattleAftermathNotificationData",Category="BattleAftermath",
                NotificationId=37,FirstSeenTurn=127,ObservedAtTurn=127,ViewerEmpireIndex=1,IsNewThisTurn=true,
                Status="None",Flags="DeletionLock",Fields=new(){
                    ["BattleGUID"]="99",["AttackerEmpireIndex"]="1",["DefenderEmpireIndex"]="2",
                    ["NumberOfRounds"]="3",["WasSiege"]="false",["VictoryType"]="Retreat",
                    ["AttackerResult"]="Defeat",["AttackerUnits"]="4",["AttackerDeadUnits"]="1"}}];
            v.Military.ReportAcknowledgements=[new(){Viewer=1,Turn=127,ReportId=new string('B',64),
                ResultBattleGuid=99,Phase="None",Action=BattlePin.Action,OwnParticipationVerified=true}];
            return v;
        }
        run("R295 tactical menu separates result text from pin dismissal and strike counts",()=>
        {
            foreach(bool high in new[]{false,true})
            {
                var v=Pin();
                var id=v.Military.ReportAcknowledgements.Single().ReportId;
                string prompt=Wake(v,high),ids=EnginePanelInspector.InspectReplyMilitary(v,"reports",high);
                string result=EnginePanelInspector.InspectReplyMilitary(v,"battle:99",high);
                string summary=PlayerMissionReports.Summary(v);
                Assert(prompt.Contains("Dismiss pin only:") && prompt.Contains("Pin IDs:") &&
                    prompt.Contains("view_panel(tab=\"military\", targetId=\"reports\")") &&
                    prompt.Contains("acknowledge_report(reportId=\""+id+"\")") && prompt.Contains("Defeat (Retreat)") &&
                    prompt.Contains("Own result: military `battle:99`") &&
                    summary.Contains("Strike reports: 0 on file") && summary.Contains("Battle pins: 1.") &&
                    ids.Contains(id) && !ids.Contains("Defeat (Retreat)") && !result.Contains(id) &&
                    result.Contains("Defeat (Retreat)") && result.Contains("No active command."),
                    "A dismissal key is not a result, a battle command or a strike.");
                Assert(Offered(Tool(v,true,"acknowledge_report"),"reportId").SequenceEqual(new[]{id}) &&
                    !CanEnd(v,"99"),"Pin review changed authority.");
            }
        });
        run("R295 tactical menu withholds result pointers on unknown, active or unbound reports",()=>
        {
            foreach(string variant in new[]{"unknown","partial","active","stale","foreign","duplicated"})
            {
                var v=Pin(variant=="active");
                var n=v.EventsAndNotifications.RecentNotifications.Single();
                var pin=v.Military.ReportAcknowledgements.Single();
                switch(variant)
                {
                    case "unknown":n.Fields["VictoryType"]="None";break;
                    case "partial":n.Fields.Remove("AttackerUnits");break;
                    case "stale":pin.Turn--;break;
                    case "foreign":n.ViewerEmpireIndex=2;break;
                    case "duplicated":v.Military.ReportAcknowledgements.Add(pin);break;
                }
                string prompt=Wake(v,false);
                Assert(!prompt.Contains("Own result: military") && !prompt.Contains("Defeat (Retreat)") &&
                    prompt.Contains(pin.ReportId)==(variant is "unknown" or "partial" or "active") &&
                    (variant!="unknown" || prompt.Contains("outcome unconfirmed")),
                    "Unconfirmed or unrelated report attributed to this seat: "+variant);
            }
        });
    }
}
