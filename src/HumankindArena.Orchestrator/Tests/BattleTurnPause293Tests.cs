using System.Reflection;
using System.Text.Json;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void BattleTurnPause293Tests(Action<string,Action> run)
    {
        const string pause = "WaitingSandboxTurnBegin";
        const string inactive = "No `battle_command` available (paused until next turn). This battle does not block end_turn.";
        const string fallback = "ERROR [BattleCellUnavailable] Use a current deployed, movable unit during your own round. "+
            "Refresh the battle roster. No preview requested. No order sent.";

        static EmpireCompleteHumanView Page(string phase="WaitingSandboxTurnBegin", bool defender=false)
        {
            var v=TacticalView();
            v.Meta.BridgeVersion="0.6.20";
            v.Meta.EmpireGuid=73;
            v.Meta.EmpireName="Example";
            v.Meta.IsAlive=true;
            v.Meta.SeatObservationSequence=5;
            v.Meta.CapturedAtUtc=DateTimeOffset.UnixEpoch.AddSeconds(12);
            v.EraAndCulture.CurrentFactionName="Fixture";
            v.EraAndCulture.CurrentFactionLocalizedName="Example";
            foreach(var standing in v.Meta.KnownFameStandings)
            {
                standing.IsAlive=true;
                standing.EmpireName=standing.IsSelf ? "Example" : "Peer";
            }
            var b=v.Military.ActiveBattles.Single();
            var t=b.ViewerTurn;
            b.ViewerBattleSlot=0;
            b.BattleState=t.BattleState=b.Report.SimulationBattleState=phase;
            b.CanHumanInstantResolve=true;
            b.BattleUnits[0].OwnBattleUnitGuid=88;
            b.BattleUnits[0].OwnActionDoneInBattleFlags="HasMoved";
            b.Report.Units[0].ArmyGuid=54;
            t.RequireManualBattles=true;
            t.OwnContenderVerified=true;
            t.OwnGroupRole="Attacker";
            t.CanSetAiControlNow=t.CanSetAutoDeployNow=true;
            t.AutoDeploy=false;
            if (defender)
            {
                b.AttackerEmpireIndex=b.Report.AttackerEmpireIndex=2;
                b.DefenderEmpireIndex=b.Report.DefenderEmpireIndex=1;
                t.ViewerRole=t.OwnGroupRole="Defender";
            }
            return v;
        }

        static string Routing(EmpireCompleteHumanView v) =>
            EnginePanelInspector.FormatBattleCommandRoutingHint(v.Military.ActiveBattles[0],v);

        static string Hud(EmpireCompleteHumanView v)
        {
            var hud=typeof(TurnPromptAssembler).GetMethod("BuildLayer2ComprehensiveHudState",
                BindingFlags.NonPublic|BindingFlags.Static)!;
            return (string)hud.Invoke(null,[v,null,0,null,null,null,PromptVerbosity.Full,null,null])!;
        }

        static ToolProcessOutcome Read(EmpireCompleteHumanView v,string key="battle:99:unit:88:moves",
            int seat=1,int turn=127,string? page=null) =>
            LiveBattleCellPanel.ReadAsync(v,seat,turn,key,page,
                (_,_)=>throw new InvalidOperationException("Unexpected cursor."),default,
                (_,_)=>throw new InvalidOperationException("Unexpected highlights."),
                (_,_)=>throw new InvalidOperationException("Unexpected cursor batch.")).GetAwaiter().GetResult();

        static string[] Menu(EmpireCompleteHumanView v,bool replies)
        {
            var p=EmpireTurnToolSession.PlayerPalette(v,new HashSet<string>(),manual:true,replies:replies);
            int at=p.ActiveToolNames.IndexOf("battle_command");
            return at<0 ? [] : JsonSerializer.SerializeToElement(p.OpenAiTools[at])
                .GetProperty("function").GetProperty("parameters").GetProperty("properties")
                .GetProperty("battleId").GetProperty("enum").EnumerateArray().Select(x=>x.GetString()!).ToArray();
        }

        // Stop at the existing rejection boundary. There is no client or dispatch.
        static ToolProcessOutcome Refusal(EmpireCompleteHumanView v,string action="end_round",
            int seat=1,int turn=127,string id="99")
        {
            var session=new EmpireTurnToolSession(turn,seat,new(){MapDiskSyncMode="Disabled",RequireManualBattles=true},
                null!,null!,null!,null!);
            var call=new LlmToolCall{Id="example-call",Name="battle_command",
                ArgumentsJson=JsonSerializer.Serialize(new {battleId=id,action})};
            object?[] args=[call,v,null,null,null,null];
            var method=typeof(EmpireTurnToolSession).GetMethod("TryReserveNonTerminalToolDispatch",
                BindingFlags.Instance|BindingFlags.NonPublic)!;
            Assert(method.Invoke(session,args) is false && args[4]==null &&
                args[5] is ToolProcessOutcome {Succeeded:false,ErrorCode:"BattleSelectionUnavailable",AuditedActions.Count:0},
                "Unexpected reservation or changed refusal.");
            return (ToolProcessOutcome)args[5]!;
        }

        run("R293 paused battle keeps the player's facts and matches the actual menu",()=>{
            foreach(bool defender in new[]{false,true})
            {
                var v=Page(defender:defender);
                var b=v.Military.ActiveBattles.Single();
                Assert(!MandatoryDecisionService.BattleRequiresViewerCommandNow(v,b) &&
                    !MandatoryDecisionService.EvaluateSameTurnWakeUpItems(v).Any(d=>d.Category=="ActiveBattle") &&
                    !BattleActionPolicy.Evaluate(b,1,true).CanIssueAnyCommand() &&
                    Menu(v,false).Length==0 && Menu(v,true).Length==0 && Routing(v)==inactive,
                    "A pause produced a decision, button or wake.");
                string hud=Hud(v);
                Assert(hud.Contains("Paused battle (recheck next turn)") &&
                    !hud.Contains("Active Battle Telemetry (`battle_command`)"),"The opening still implies an order.");
                foreach(bool reply in new[]{false,true})
                {
                    string Panel(string? key)=>reply ? EnginePanelInspector.InspectReplyMilitary(v,key,false) :
                        EnginePanelInspector.InspectPanel(v,"military",key);
                    string overview=Panel(null);
                    Assert(overview.Contains("### Active Battles (your battles paused)") && overview.Contains("bu=88:HasMoved") &&
                        overview.Contains("battle:99:roster") && overview.Contains(inactive) &&
                        !overview.Contains("Own unit turns in") && !overview.Contains("roster and cursor"),
                        "Missing history or stale action advice.");
                    foreach(string key in new[]{"battle:99","battle:99:roster","battle:99:targets"})
                    {
                        string panel=Panel(key);
                        Assert(panel.Contains(inactive) && panel.Contains("State="+pause) && panel.Contains("No toggle offered.") &&
                            !panel.Contains("ManualBattleExperiment") && !panel.Contains("ActingSide=own") &&
                            !panel.Contains("fight manually") && !panel.Contains("Focused views battle:99:targets") &&
                            !panel.Contains("action=end_round"),"Misleading paused panel "+key);
                    }
                }
                string card=EnginePanelInspector.TryRenderOwnBattleUnitInspection(v,88)!;
                string militia=EnginePanelInspector.TryRenderOwnVirtualBattleArmyInspection(v,54)!;
                Assert(card.Contains("HasMoved") && card.Contains("no unit input") && !card.Contains("current cursor") &&
                    militia.Contains("No strategic orders") && !militia.Contains("command member units"),
                    "Unit history or militia status was presented as a command.");
            }
        });

        run("R293 paused battle rejects only closed lists and preserves read-only observations",()=>{
            var v=Page();
            var b=v.Military.ActiveBattles.Single();
            b.BattleUnits.Clear();
            foreach(string key in new[]{"moves","targets"})
            {
                var result=Read(v,"battle:99:unit:88:"+key,page:"1");
                Assert(!result.Succeeded && result.ErrorCode=="BattleCellUnavailable" && result.TargetKey=="military" &&
                    ReferenceEquals(v,result.UpdatedView) && result.AuditedActions.Count==0 &&
                    result.Feedback.Contains("(reason=wrong_phase) T127 battle 99 paused until next turn.") &&
                    result.Feedback.EndsWith("No preview requested. No order sent.",StringComparison.Ordinal) &&
                    (key=="moves" ? result.Feedback.Length<=fallback.Length : result.Feedback.Contains("ViewerRole=Attacker")),
                    "Mislabelled or overlong rejection for "+key);
            }
            var status=Read(v,"battle:99:unit:88");
            Assert(status.Succeeded && status.Feedback.Contains("Read only.") && status.Feedback.Contains("own battleUnitId=88") &&
                status.AuditedActions.Count==0,"A legitimate status read was blocked.");
            b.BattleGuid=ulong.MaxValue;
            v.Meta.Turn=int.MaxValue;
            var large=Read(v,$"battle:{b.BattleGuid}:unit:88:moves",turn:int.MaxValue);
            Assert(large.Feedback.Contains("paused until next turn") && large.Feedback.Length<=fallback.Length,
                "Large IDs exceeded the previous move refusal length.");
        });

        run("R293 paused battle requires the same verified live participant and compatible clocks",()=>{
            for (int i=0;i<24;i++)
            {
                var v=Page();
                var b=v.Military.ActiveBattles[0];
                switch(i)
                {
                    case 0:v.Meta.GameId="";break;
                    case 1:v.Meta.LoadId="";break;
                    case 2:v.Meta.BridgeVersion="0.6.17";break;
                    case 3:v.Meta.SeatObservationSequence=null;v.Meta.ObservationSequence=9;break;
                    case 4:v.Meta.CapturedAtUtc=default;break;
                    case 5:v.Meta.IsAlive=false;break;
                    case 6:v.Meta.WorldSeed=7;break;
                    case 7:v.UnavailableSections.Add("Domain9.Military");break;
                    case 8:b.NativeBattleIndex=0;break;
                    case 9:b.ViewerBattleSlot=null;break;
                    case 10:b.ViewerBattleSlot=1;break;
                    case 11:b.ViewerTurn.EmpireIndex=2;break;
                    case 12:b.ViewerTurn.OwnContenderVerified=null;break;
                    case 13:b.ViewerTurn.ViewerRole="Defender";break;
                    case 14:b.ViewerTurn.BattleState="ContenderRound";break;
                    case 15:b.Report.SimulationBattleState="WaitingStrike";break;
                    case 16:b.Report.RoundCount=2;break;
                    case 17:b.Report.Available=false;break;
                    case 18:b.IsFinished=true;break;
                    case 19:b.ViewerTurn.PlayerControlEnabled=false;break;
                    case 20:v.Military.ActiveBattles.Add(b);break;
                    case 21:v.Meta.MandatoryTurnBlockers.Add(new(){Category="ActiveBattle",ReferenceId="99"});break;
                    case 22:v.Military.ActiveBattles.Add(new(){BattleGuid=72,ViewerBattleSlot=0});break;
                    case 23:b.ViewerTurn.CanAcknowledgeResultNow=true;break;
                }
                Assert(!Routing(v).Contains("paused until next turn") && Read(v).Feedback==fallback,
                    "Unverified battle labelled as paused "+i);
            }
        });

        run("R293 paused battle never validates an unknown, ambiguous or foreign actor",()=>{
            var v=Page();
            Assert(Read(v,turn:126).Feedback==fallback && Read(v,seat:2).Feedback==fallback &&
                Read(v,page:"bad").Feedback==fallback && Read(v,"battle:99:unit:44:moves").Feedback==fallback &&
                Read(v,"battle:71:unit:88:moves").Feedback==fallback &&
                Read(v,"battle:99:unit:88:approaches").ErrorCode=="InvalidBattleSelector",
                "A different clock or invalid selector received guidance.");
            for (int i=0;i<7;i++)
            {
                v=Page();
                var r=v.Military.ActiveBattles[0].Report;
                var u=r.Units[0];
                switch(i)
                {
                    case 0:u.IsDead=true;break;
                    case 1:u.UnitGuid=0;break;
                    case 2:r.Units.Add(u);break;
                    case 3:u.IsVisibleToViewer=false;break;
                    case 4:u.EmpireIndex=2;break;
                    case 5:r.Warnings.Add(BattleReportReadings.PartialRoster);break;
                    case 6:r.Units.Add(new(){EmpireIndex=1,UnitGuid=44,BattleUnitGuid=90});break;
                }
                Assert(Read(v).Feedback==fallback &&
                    Read(v,"battle:99:unit:88:targets").Feedback.Contains("(reason=selection_unconfirmed)"),
                    "Wrong actor received a specific reason "+i);
            }
        });

        run("R293 paused battle explains rejected commands without reopening dispatch",()=>{
            var v=Page();
            foreach(string action in new[]{"end_round","confirm","ack","retreat"})
            {
                var result=Refusal(v,action);
                Assert(result.Feedback.Contains("T127 battle 99. Paused until next turn.") &&
                    result.Feedback.EndsWith("No order sent.",StringComparison.Ordinal) && ReferenceEquals(v,result.UpdatedView),
                    "Wrong dispatch feedback for "+action);
            }
            foreach(var (action,code) in new[]{("confirm_battle","BattleActionNotAllowed"),
                ("retreat_battle","BattleActionNotAllowed"),("acknowledge_battle_result","BattleNotFinished")})
            {
                string? result=SimulationOrderToolHandler.ValidateBattleActionPreflight(v,new(){{"battleGuid","99"}},action);
                Assert(result!=null && result.StartsWith("ERROR ["+code+"]",StringComparison.Ordinal) &&
                    result.Contains("This battle does not block end_turn.") && !result.Contains("WaitingForOpponent"),
                    "Preflight changed authorization or suggests opponent input.");
            }
            foreach(var other in new[]{Refusal(v,seat:2),Refusal(v,turn:126),Refusal(v,id:"88"),Refusal(v,"unknown")})
                Assert(other.Feedback=="ERROR [BattleSelectionUnavailable] Refresh the current actions for that battle.",
                    "An unrelated refusal inherited the pause.");
        });

        run("R293 paused battle is local even against an unidentified opponent or beside another active battle",()=>{
            var v=Page();
            var b=v.Military.ActiveBattles[0];
            b.DefenderEmpireIndex=b.Report.DefenderEmpireIndex=-1;
            b.Report.Units.RemoveAt(1);
            b.BattleUnits.RemoveAt(1);
            string before=Read(v).Feedback;
            Assert(Routing(v)==inactive && before.Contains("paused until next turn") && !before.Contains("opponent"),
                "A masked opponent blocked own phase guidance.");
            b.DefenderEmpireIndex=b.Report.DefenderEmpireIndex=7;
            b.DefenderIsWildlife=true;
            Assert(Routing(v)==inactive && Read(v).Feedback==before,"Opponent identity affected the phase message.");

            var active=Page("ContenderRound").Military.ActiveBattles[0];
            active.ViewerBattleSlot=1;active.BattleGuid=71;
            active.BattleUnits[0].OwnBattleUnitGuid=active.Report.Units[0].BattleUnitGuid=77;
            active.Report.Units[0].UnitGuid=47;
            v.Military.ActiveBattles.Add(active);
            v.Meta.MandatoryTurnBlockers.Add(new(){Category="ActiveBattle",ReferenceId="71"});
            foreach(bool reply in new[]{false,true})
                Assert(Menu(v,reply).SequenceEqual(new[]{"71"}),"Actions lost or attributed to the paused battle.");
            Assert(Routing(v)==inactive && MandatoryDecisionService.BattleRequiresViewerCommandNow(v,active) &&
                !MandatoryDecisionService.BattleRequiresViewerCommandNow(v,b) &&
                EmpireTurnToolSession.CombatInputAllowed("battle_command",new(){{"battleId","71"},{"action","end_round"}},v) &&
                !EmpireTurnToolSession.CombatInputAllowed("battle_command",new(){{"battleId","99"},{"action","end_round"}},v) &&
                EnginePanelInspector.InspectPanel(v,"military","battle:71:roster").Contains("ActingSide=own"),
                "Another battle's current decision changed.");
        });

        run("R293 paused battle preserves strike waits, old clients and optional controls",()=>{
            var strike=Page("WaitingStrike");
            var old=Page();old.Meta.BridgeVersion="0.6.19";
            foreach(var v in new[]{old,strike})
            {
                Assert(Routing(v)=="No `battle_command` available (ManualBattleExperiment)." &&
                    Read(v).Feedback==fallback && !Refusal(v).Feedback.Contains("Paused until"),
                    "Another wait or historical version changed.");
            }
            foreach(bool ai in new[]{true,false})
            {
                var v=Page();
                var t=v.Military.ActiveBattles[0].ViewerTurn;
                if(ai)t.ForceAIControl=true;else t.AutoDeploy=true;
                string option=ai ? "ai" : "auto_deploy";
                Assert(Routing(v).Contains("action=<"+option+">") && Menu(v,false).SequenceEqual(new[]{"99"}) &&
                    Menu(v,true).Length==0 && EmpireTurnToolSession.CombatInputAllowed("battle_command",
                    new(){{"battleId","99"},{"action",option},{"enabled","false"}},v),
                    "A legitimate optional setting disappeared or was advertised as mandatory.");
            }
        });

        run("R293 paused battle uses a fresh view after turn advance and retains history markers",()=>{
            var earlier=Page();
            string first=EnginePanelInspector.InspectPanel(earlier,"military","battle:99:roster");
            var msg=new LlmChatMessage{Role="tool",Name="view_panel",
                Content=EmpireTurnToolSession.FramePlayerPanel(new(){Name="view_panel",
                    ArgumentsJson="""{"tab":"military","targetId":"battle:99:roster"}"""},earlier,first)};
            var latest=Page();
            latest.Meta.SandboxFrame++;
            latest.Meta.SeatObservationSequence++;
            latest.Meta.CapturedAtUtc=latest.Meta.CapturedAtUtc.AddSeconds(1);
            EmpireTurnToolSession.SupersedeTacticalPanels([msg],latest);
            Assert(msg.Content!.StartsWith("[Superseded ",StringComparison.Ordinal) &&
                msg.Content.Contains("Previous battle command status (paused until next turn)") && !msg.Content.Contains(inactive),
                "Prior panel was left as current advice.");
            var next=Page("ContenderRound");
            next.Meta.Turn++;
            next.Meta.SandboxFrame+=2;
            next.Meta.SeatObservationSequence+=2;
            next.Meta.CapturedAtUtc=latest.Meta.CapturedAtUtc.AddSeconds(1);
            next.Military.ActiveBattles[0].ViewerTurn.CurrentTurn++;
            Assert(Menu(next,false).SequenceEqual(new[]{"99"}) && Routing(next).Contains("end_round") &&
                !Routing(next).Contains("paused") && Routing(earlier)==inactive,"Pause leaked into the next observation.");
        });
    }
}
