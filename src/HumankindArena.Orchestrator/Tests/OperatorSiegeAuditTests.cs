using System.Text.Json;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunOperatorSiegeAuditTests(Action<string,Action> Run)
    {
        string nonce=Guid.NewGuid().ToString("N");
        GameOverviewDto Held()=>new()
        {
            IsInGame=true,Turn=37,SandboxFrame=70,GameId="game",LoadId="load",NumberOfMajorEmpires=4,
            Session=new(){PreparationState="Held",PreparationId=nonce,PreparationTurn=37}
        };
        ScenarioPlan Plan(string mode="surrender")=>new()
        {
            SeatCount=4,SourceTitle="sample",SourceTurn=37,TargetTurn=37,AtHandoff=[
                new(){Seat=2,Tool="siege_command",Args=new(){{"battleId","995"},{"action",mode}}}]
        };
        static EmpireCompleteHumanView Own()
        {
            var v=FieldView(2);
            v.Meta.GameId="game";v.Meta.LoadId="load";v.Meta.Turn=37;v.Meta.IsAlive=true;v.Meta.SandboxFrame=80;
            v.EventsAndNotifications=new EventsAndNotificationsState {NotificationCount=1,NotificationsTruncated=false,
                UnreadableNotificationCount=0,RecentNotifications=[new() {NotificationId=34,ViewerEmpireIndex=2,
                    ObservedAtTurn=37,FirstSeenTurn=37,IsNewThisTurn=true,Category="BattleLost",
                    DataType="BattleLostNotificationData",Fields={{"IsSiege","True"},{"IsAmbush","False"},{"IsRetreat","True"}},
                    Payload={{"IsSiege",JsonSerializer.SerializeToElement(true)},{"IsAmbush",JsonSerializer.SerializeToElement(false)},
                        {"IsRetreat",JsonSerializer.SerializeToElement(true)}}}]};
            return v;
        }
        ExperimentSiege Result(bool abandon=false)=>new()
        {
            PreparationId=nonce,GameId="game",LoadId="load",Turn=37,EmpireIndex=2,ActionId="operator-1",BattleGuid=995,
            OrderType=abandon?"OrderBattleAbandonSiege":"OrderBattleSurrender",OwnGroupRole=abandon?"Attacker":"Defender",
            OwnResult="Defeat",VictoryType="Surrender",BattleState="Finished",EntryFrame=71,FinishFrame=73,NotificationId=34
        };

        Run("OperatorSiege20 no PatchAll dependency or unguarded evidence when the optional observer fails",()=>
        {
            var plugin=V065Code("src/HumankindLLMBridge/Plugin.cs");
            var hook=V065Code("src/HumankindLLMBridge/OperatorSiegeHooks.cs");
            var witness=V065Code("src/HumankindLLMBridge/OperatorSiegeWitness.cs");
            int resolve=hook.IndexOf("var targets=ResolveTargets()",StringComparison.Ordinal);
            int first=hook.IndexOf("owner.Patch(",StringComparison.Ordinal);
            int last=hook.LastIndexOf("owner.Patch(",StringComparison.Ordinal);
            int disabled=hook.IndexOf("ready=false",StringComparison.Ordinal);
            Assert(plugin.Contains("try { siegeReady=OperatorSiegeHooks.Install(); }") &&
                plugin.Contains("OperatorSiegeHooks.Uninstall()") && !hook.Contains("[HarmonyPatch") &&
                resolve>=0 && first>resolve && last>first && hook.IndexOf("ready=true",StringComparison.Ordinal)>last &&
                disabled>=0 && hook.IndexOf("owner?.UnpatchSelf()",StringComparison.Ordinal)>disabled &&
                hook.Contains("catch (Exception) { Uninstall();return false; }") &&
                witness.Contains("if (!OperatorSiegeHooks.Ready ||") && witness.Contains("Alive() => OperatorSiegeHooks.Ready &&") &&
                V065Code("tools/BindingVerifier/Program.cs").Contains("VerifyOperatorSiege(pluginMod,readerParams)") &&
                V065Code("tools/RuntimeBindingCheck/HarmonyWindow.cs").Contains("CheckSiege(plugin,sim)") &&
                V065Code("tools/PlayerDataAudit/PluginBoundary.cs").Contains("OperatorSiegeHooks"),
                "The operator observer bypasses standalone install, evidence or verification guards.");
        });

        Run("OperatorSiege20 no ordinary client, player trial, automatic phase or other preparation can opt in",()=>
        {
            Assert(OperatorSiegeAudit.ForRecording(true,nonce,Plan(),Held())!=null,"Missing eligible recording.");
            Assert(OperatorSiegeAudit.ForRecording(false,nonce,Plan(),Held())==null,"Ordinary trial got a recorder.");
            Assert(OperatorSiegeAudit.ForRecording(true,Guid.NewGuid().ToString("N"),Plan(),Held())==null,"Other preparation.");
            foreach (var mode in new[]{"retreat","continue","assault","sortie","Surrender"})
                Assert(OperatorSiegeAudit.ForRecording(true,nonce,Plan(mode),Held())==null,"Wrong action.");
            foreach (Action<ScenarioPlan> change in new Action<ScenarioPlan>[] {
                p=>p.Players=new(),p=>p.BeforeHandoff.Add(new()),p=>p.Stocks.Add(new()),p=>p.SourceTurn--,
                p=>p.AtHandoff[0].Args["target"]="other",p=>p.AtHandoff[0].Seat=-1,
                p=>p.AtHandoff.Add(p.AtHandoff[0]),p=>p.AtHandoff[0].Args["battleId"]="0",
                p=>p.AtHandoff[0].Args["battleId"]="0995",p=>p.CheckpointTitle="replacement"})
            {
                var plan=Plan();change(plan);
                Assert(OperatorSiegeAudit.ForRecording(true,nonce,plan,Held())==null,"An ineligible plan invited a witness.");
            }
            foreach (Action<GameOverviewDto> change in new Action<GameOverviewDto>[] {
                g=>g.Turn++,g=>g.NumberOfMajorEmpires=3,g=>g.IsInGame=false,g=>g.LoadId="",
                g=>g.Session.PreparationState="OperatorInput",g=>g.Session.PreparationStopTurn=40,
                g=>g.Session.PreparationResultHeld=true,g=>g.Session.PreparationTurn++})
            {
                var frame=Held();change(frame);
                Assert(OperatorSiegeAudit.ForRecording(true,nonce,Plan(),frame)==null,"A stale frame was eligible.");
            }
        });

        Run("OperatorSiege20 an invitation is limited to one exact command and never becomes a player DTO",()=>
        {
            GameActionBatchRequest Input()=>new(){ExpectedTurn=37,Commands=[new() {ActionId="operator-1",ActionType="manage_siege",
                Parameters={{"battleGuid","995"},{"decision","surrender"}}}]};
            bool Selected(GameActionBatchRequest q)=>SiegeExperimentFiles.Selection(q,37,out _,out _,out _);
            Assert(Selected(Input()),"Expected single selection.");
            foreach (Action<GameActionBatchRequest> change in new Action<GameActionBatchRequest>[] {
                q=>q.ExpectedTurn++,q=>q.Commands.Add(q.Commands[0]),q=>q.Commands[0].ActionId="operator-01",
                q=>q.Commands[0].ActionType="battle_surrender",q=>q.Commands[0].Parameters["battleGuid"]="0995",
                q=>q.Commands[0].Parameters["other"]="x",q=>q.Commands[0].Parameters["decision"]="retreat"})
            {
                var input=Input();change(input);Assert(!Selected(input),"Malformed command accepted.");
            }
            foreach (var t in new[]{typeof(GameActionCommandDto),typeof(GameActionResultDto),typeof(EmpireCompleteHumanView)})
                Assert(t.GetProperties().All(p=>p.PropertyType!=typeof(ExperimentSiege) &&
                    !p.Name.Contains("SiegeResolution")),"Archive-only data crossed a player DTO.");
        });

        Run("OperatorSiege20 the same actor needs the exact original loss and a final closure reading",()=>
        {
            foreach(bool abandon in new[]{false,true})
            {
                var witness=OperatorSiegeAudit.ForRecording(true,nonce,Plan(abandon?"abandon":"surrender"),Held())!;
                Assert(witness.Bound(Result(abandon),Own()),"An own delivered receipt failed.");
                Assert(!witness.Bound(Result(!abandon),Own()),"The two losing leaders were interchanged.");
                foreach (Action<ExperimentSiege> change in new Action<ExperimentSiege>[] {
                    r=>r.VictoryType="Retreat",r=>r.VictoryType="None",r=>r.OwnResult="Victory",r=>r.BattleState="Siege",
                    r=>r.EmpireIndex++,r=>r.LoadId="other",r=>r.GameId="other",r=>r.Turn++,r=>r.ActionId="operator-2",
                    r=>r.BattleGuid++,r=>r.PreparationId="other",r=>r.EntryFrame=79,r=>r.EntryFrame=69,r=>r.FinishFrame=81,
                    r=>r.NotificationId++,r=>r.NotificationId=null,r=>r.FinishFrame=null})
                {
                    var result=Result(abandon);change(result);Assert(!witness.Bound(result,Own()),"Mismatched proof.");
                }
            }
        });

        Run("OperatorSiege20 a missing, hidden, stale or mismatched banner leaves the result unconfirmed",()=>
        {
            var witness=OperatorSiegeAudit.ForRecording(true,nonce,Plan(),Held())!;
            foreach (Action<EmpireCompleteHumanView> change in new Action<EmpireCompleteHumanView>[] {
                v=>v.Meta.EmpireIndex=1,v=>v.Meta.LoadId="other",v=>v.Meta.IsAlive=false,v=>v.Meta.Turn++,
                v=>v.UnavailableSections.Add("Domain12.Events"),v=>v.EventsAndNotifications.NotificationsTruncated=true,
                v=>v.EventsAndNotifications.RecentNotifications.Clear(),
                v=>v.EventsAndNotifications.RecentNotifications[0].ObservedAtTurn--,
                v=>v.EventsAndNotifications.RecentNotifications[0].Turn=36,
                v=>v.EventsAndNotifications.RecentNotifications[0].ViewerEmpireIndex=1,
                v=>v.EventsAndNotifications.RecentNotifications[0].Fields["IsRetreat"]="False",
                v=>v.EventsAndNotifications.RecentNotifications[0].Payload["IsSiege"]=JsonSerializer.SerializeToElement(false),
                v=>v.EventsAndNotifications.RecentNotifications[0].DataType="BattleWonNotificationData",
                v=>v.Military.ActiveBattles.Add(new(){BattleGuid=995}),
                v=>v.Military.ActiveSieges.Add(new(){BattleGuid=995}),
                v=>v.Military.RetainedBattleResults.Add(new(){BattleGuid=995})})
            {
                var v=Own();change(v);
                Assert(!witness.Bound(Result(),v),"Partial or contradictory delivery qualified.");
            }
        });
    }
}
