using System.Reflection;
using System.Text.Json;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static EmpireCompleteHumanView DeploymentPage311(List<int>? tiles,int seat=1,int step=0)
    {
        var v=TacticalView(seat);
        var m=v.Meta;
        m.IsAlive=true;m.EmpireGuid=73;m.EmpireName="Example";
        m.BridgeVersion="0.6.20";m.WorldSeed=null;
        m.SeatObservationSequence=12+step;
        m.SandboxFrame+=step;
        m.CapturedAtUtc=DateTimeOffset.UnixEpoch.AddSeconds(12+step);
        v.EraAndCulture.CurrentFactionName="Fixture";
        v.EraAndCulture.CurrentFactionLocalizedName="Example";
        foreach(var e in m.KnownFameStandings)
        {
            e.IsAlive=true;
            e.EmpireName=e.IsSelf?"Example":"Peer";
        }
        var b=v.Military.ActiveBattles.Single();
        var t=b.ViewerTurn;
        b.NativeBattleIndex=null;b.ViewerBattleSlot=0;b.ArenaSize=4;
        b.BattleState=t.BattleState=b.Report.SimulationBattleState="Deployment";
        b.CurrentRound=b.Report.RoundCount=-1;
        t.ViewerRole=t.OwnGroupRole="Attacker";t.OwnContenderVerified=true;
        t.RequireManualBattles=true;t.AutoDeploy=false;t.DeploymentReady=false;
        t.ViewerDeploymentTiles=tiles;t.BattleSightOnly=[3];
        b.Report.Units.RemoveAt(1);
        b.Report.Units[0].ArmyGuid=54;
        b.BattleUnits.RemoveAt(1);
        b.BattleUnits[0].OwnBattleUnitGuid=88;
        return v;
    }

    private static DynamicToolPaletteSnapshot DeploymentPalette311(EmpireCompleteHumanView v,bool reply=true)=>
        EmpireTurnToolSession.PlayerPalette(v,new HashSet<string>(),manual:true,replies:reply);

    private static void RunDeploymentMenu311Tests(Action<string,Action> run)
    {
        const string move=TacticalRules.Move,swap=TacticalRules.Swap,end=TacticalRules.EndPlacement;
        static bool Can(EmpireCompleteHumanView v,string op,string id="99")=>
            EmpireTurnToolSession.CombatInputAllowed("battle_command",new(){{"battleId",id},{"action",op}},v);
        static (string[] Actions,string Description) Menu(EmpireCompleteHumanView v,bool reply)
        {
            var p=DeploymentPalette311(v,reply);
            int index=p.ActiveToolNames.IndexOf("battle_command");
            Assert(index>=0,"The whole battle tool disappeared.");
            var action=JsonSerializer.SerializeToElement(p.OpenAiTools[index]).GetProperty("function")
                .GetProperty("parameters").GetProperty("properties").GetProperty("action");
            return (action.GetProperty("enum").EnumerateArray().Select(x=>x.GetString()!).ToArray(),
                action.GetProperty("description").GetString()!);
        }
        static ToolProcessOutcome NoPreview(EmpireCompleteHumanView v,string suffix)=>
            LiveBattleCellPanel.ReadAsync(v,1,127,"battle:99:unit:88"+suffix,null,
                (_,_)=>throw new InvalidOperationException("Unexpected preview."),default,
                (_,_)=>throw new InvalidOperationException("Unexpected highlights."),
                (_,_)=>throw new InvalidOperationException("Unexpected batch.")).GetAwaiter().GetResult();
        static string Panel(EmpireCompleteHumanView v,string suffix)=>
            EnginePanelInspector.InspectPanel(v,"military","battle:99"+suffix);

        run("R311 deployment menu distinguishes unknown and empty areas while preserving the phase lock",()=>{
            foreach(bool missing in new[]{true,false})
            {
                var v=DeploymentPage311(missing ? null : []);
                string reason=missing?"Deployment area unavailable.":"No visible deployment cells listed.";
                var gate=MandatoryDecisionService.EvaluateSameTurnWakeUpItems(v).Single(x=>x.Category=="ActiveBattle");
                Assert(gate.IsHardEngineLock && MandatoryDecisionService.HasUnresolvedHardEngineLocks(v) &&
                    gate.ShortPromptLine.Contains(reason) && gate.ShortPromptLine.Contains(end) &&
                    !gate.ShortPromptLine.Contains(move) && !gate.ShortPromptLine.Contains(swap),
                    "The mandatory phase must retain only the supported responses.");
                foreach(bool reply in new[]{true,false})
                {
                    var menu=Menu(v,reply);
                    Assert(menu.Actions.Contains(end) && !menu.Actions.Contains(move) && !menu.Actions.Contains(swap) &&
                        !menu.Description.Contains(move) && !menu.Description.Contains(swap) &&
                        !Can(v,move) && !Can(v,swap) && Can(v,end) && !Can(v,TacticalRules.EndRound),
                        "The command list or the per-battle check still offered an absent area.");
                }
                foreach(string suffix in new[]{"",":terrain",":roster"})
                {
                    string panel=Panel(v,suffix);
                    Assert(panel.Contains(reason) && panel.Contains(end) && !panel.Contains(move) && !panel.Contains(swap) &&
                        !panel.Contains("Can move or reposition") && !panel.Contains("for your area.") &&
                        (suffix==":terrain" || panel.Contains("battleUnitId=88")),"Lost the unit or advertised a placement.");
                }
                Assert(TacticalRules.Select(v,99,88,-1,"inspect")!=null &&
                    TacticalRules.Select(v,99,0,-1,end)!=null && TacticalRules.Select(v,99,88,1,move)==null,
                    "A read or a phase decision was revoked, or a destination was invented.");
            }
        });

        run("R311 deployment menu keeps the signed routing protocol and pre-0.6.20 output",()=>{
            var v=DeploymentPage311(null);var b=v.Military.ActiveBattles.Single();var u=b.Report.Units.Single();
            string old=EnginePanelInspector.FormatBattleCommandRoutingHint(b,v);
            Assert(old.Contains(move) && old.Contains(swap) && old.Contains(end) &&
                TacticalRules.CanSelect(b,u,1,move) && TacticalRules.Options(b,1).Contains(swap) &&
                !Panel(v,"").Contains(move),"Protocol and current destination guidance were conflated.");
            b.ViewerTurn.ViewerDeploymentTiles=[0,1];
            Assert(EnginePanelInspector.FormatBattleCommandRoutingHint(b,v)==old && Panel(v,"").Contains(old),
                "The established receipt path changed.");
            b.ViewerTurn.ViewerDeploymentTiles=null;
            v.Meta.BridgeVersion="0.6.19";
            Assert(EnginePanelInspector.FormatBattleCommandRoutingHint(b,v)==old && Panel(v,"").Contains(old) &&
                DeploymentMenu.Missing(v,b)==null,"Legacy rendering was changed.");
        });

        run("R311 deployment menu retains independent reserve reordering and regular combat",()=>{
            var v=DeploymentPage311([]);var b=v.Military.ActiveBattles.Single();
            b.ViewerTurn.OwnReserves=[new(){Units=[101,102],Reorderable=[101,102],EntryAvailable=null}];
            foreach(ulong id in new ulong[]{101,102})
                b.Report.Units.Add(new(){BattleUnitGuid=id,UnitGuid=id+50,EmpireIndex=1,IsVisibleToViewer=true,
                    IsUndeployed=true,BattleUnitState="Reserve",ViewerTurn=new()});
            Assert(Can(v,TacticalRules.Reorder) && Can(v,end) && !Can(v,move) &&
                TacticalRules.Select(v,99,101,-1,TacticalRules.Reorder,2)!=null,"Reserve control disappeared.");
            v=DeploymentPage311(null);b=v.Military.ActiveBattles.Single();
            b.BattleState=b.ViewerTurn.BattleState=b.Report.SimulationBattleState="ContenderRound";
            b.CurrentRound=b.Report.RoundCount=1;
            Assert(Can(v,move) && Can(v,TacticalRules.EndRound) && !Can(v,end) &&
                Menu(v,true).Actions.Contains(move) && Panel(v,":roster").Contains("Can move or reposition") &&
                DeploymentMenu.Missing(v,b)==null,"A combat round was filtered using the deployment area.");
        });

        run("R311 deployment menu keeps the area local to the battle and actor including battle-only sight",()=>{
            var v=DeploymentPage311([0]);var b=v.Military.ActiveBattles.Single();
            Assert(!Can(v,move) && !Can(v,swap) && !Panel(v,":roster").Contains("Can move or reposition"),
                "An actor's current tile became a destination.");
            b.ViewerTurn.ViewerDeploymentTiles=[3];
            Assert(Can(v,move) && TacticalRules.Select(v,99,88,3,move)!=null &&
                v.Map.ExploredHexTiles[3].VisibilityState=="ExploredFogged","Lost a legitimate tactical-only destination.");
            b.Report.Units.Add(new(){EmpireIndex=1,BattleUnitGuid=89,UnitGuid=45,TileIndex=3,Column=3,Row=0,
                BattleUnitState="Deployed",IsVisibleToViewer=true,DefinitionName="test",ViewerTurn=new()});
            string row=Panel(v,":roster").Split('\n').Single(l=>l.Contains("Can move or reposition"));
            Assert(row.Contains("88@") && !row.Contains("89@") && Can(v,swap) && TacticalRules.Select(v,99,88,3,swap)!=null &&
                TacticalRules.Select(v,99,88,3,move)==null,"The second unit inherited a destination or became an empty tile.");
            var other=DeploymentPage311(null).Military.ActiveBattles.Single();
            other.BattleGuid=71;other.ViewerBattleSlot=1;
            other.Report.Units[0].BattleUnitGuid=77;other.Report.Units[0].UnitGuid=46;
            other.BattleUnits[0].OwnBattleUnitGuid=77;
            v.Military.ActiveBattles.Add(other);
            foreach(bool reply in new[]{true,false})
            {
                var menu=Menu(v,reply);
                Assert(menu.Actions.Contains(move) && menu.Description.Contains("71 end_deployment.") &&
                    Can(v,move) && !Can(v,move,"71") && Can(v,end,"71"),"A union authorized the wrong battle.");
            }
        });

        run("R311 deployment menu keeps empty previews read-only and stops circular cell advice",()=>{
            foreach(bool missing in new[]{false,true})
            {
                var v=DeploymentPage311(missing ? null : []);
                string reason=missing?"Deployment area unavailable.":"No visible deployment cells listed.";
                foreach(string suffix in new[]{":targets",":around",":moves",":6:0"})
                {
                    var denied=NoPreview(v,suffix);
                    Assert(!denied.Succeeded && denied.ErrorCode=="BattleCellUnavailable" && denied.AuditedActions.Count==0 &&
                        denied.Feedback.Contains(reason) && denied.Feedback.Contains("No order sent.") &&
                        !denied.Feedback.Contains("for placement") && !denied.Feedback.Contains("for move candidates"),
                        "A refusal requested another unbound placement read.");
                }
                int reads=0;
                var area=LiveBattleCellPanel.ReadAsync(v,1,127,"battle:99:unit:88",null,(q,_)=>{
                    reads++;
                    return Task.FromResult<BattleCellResult?>(missing ? null :
                        new(){Selection=q,Succeeded=true,SandboxFrame=332,Reachable=[]});
                },default).GetAwaiter().GetResult();
                Assert(reads==1 && area.Succeeded==!missing && area.AuditedActions.Count==0 &&
                    area.Feedback.Contains(missing ? reason : "No visible destination returned.") &&
                    !area.Feedback.Contains("Inspect one cell") && !area.Feedback.Contains("Inspect a destination"),
                    "A missing cursor became a success, or an empty read suggested a cell.");
            }
        });

        run("R311 deployment menu preserves rejection and current failure echoes without suggesting impossible actions",()=>{
            var v=DeploymentPage311(null);
            var session=new EmpireTurnToolSession(127,1,new(){MapDiskSyncMode="Disabled",RequireManualBattles=true},
                null!,null!,null!,null!);
            var call=new LlmToolCall{Id="fixture-call",Name="battle_command",
                ArgumentsJson=JsonSerializer.Serialize(new {battleId="99",action=move,battleUnitId="88",x=1,y=0})};
            object?[] args=[call,v,null,null,null,null];
            var method=typeof(EmpireTurnToolSession).GetMethod("TryReserveNonTerminalToolDispatch",
                BindingFlags.Instance|BindingFlags.NonPublic)!;
            Assert(method.Invoke(session,args) is false && args[4]==null &&
                args[5] is ToolProcessOutcome {Succeeded:false,ErrorCode:"BattleSelectionUnavailable",AuditedActions.Count:0},
                "Unavailable placement reached dispatch.");
            var query=new Dictionary<string,string>{{"battleGuid","99"},{"operation",move}};
            foreach(string echo in new[]{SimulationOrderToolHandler.FormatBattleTacticalFailureEcho(query,v),
                SimulationOrderToolHandler.FormatBattleFailureFallbackEcho("confirm_battle",query,v)})
                Assert(echo.Contains("AllowedBattle=[end_deployment]") && !echo.Contains("AllowedBattle=[move_unit"),
                    "Rejected input advertised an impossible action.");
            string message=DeploymentMenu.SelectionProblem(v,99,88,1,move);
            Assert(message.Contains("Deployment area unavailable.") && message.Contains("SeatObsSeq=12, Frame=F332") &&
                DeploymentMenu.SelectionProblem(v,99,88,6,move)==TacticalRules.SelectionProblem(v,99,88,6,move) &&
                DeploymentMenu.SelectionProblem(v,99,999,1,move)==TacticalRules.SelectionProblem(v,99,999,1,move),
                "An unbound actor received a placement diagnosis.");
        });
    }
}
