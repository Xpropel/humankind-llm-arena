using System.Text.Json;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private sealed class ClosedBattleReplay318(EmpireCompleteHumanView next) : HttpMessageHandler
    {
        internal int Posts, Reads;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken ct)
        {
            static HttpResponseMessage Reply(object value) =>
                new() { Content=new StringContent(JsonSerializer.Serialize(value)) };
            if (request.Method==HttpMethod.Post)
            {
                var body=await request.Content!.ReadAsStringAsync(ct);
                var batch=JsonSerializer.Deserialize<GameActionBatchRequest>(body)!;
                var cmd=batch.Commands.Single();
                Assert(++Posts==1 && request.RequestUri!.AbsolutePath=="/api/v1/empires/1/actions" &&
                    batch.ExpectedTurn==127 && cmd.ActionId=="last-input" && cmd.ActionType=="battle_tactical" &&
                    cmd.Parameters["operation"]==TacticalRules.EndUnit && cmd.Parameters["battleGuid"]=="99",
                    "Unexpected tactical dispatch.");
                return Reply(new GameActionBatchResponse
                {
                    EmpireIndex=1,Turn=127,TotalCommands=1,SucceededCount=1,
                    Results=[new(){ActionId=cmd.ActionId,ActionType=cmd.ActionType,Succeeded=true,
                        OrderType="OrderBattleEndUnitRound",OrderResponse="Valid",PostOrderResponse="Valid",
                        PostOrderResponseValue=1}]
                });
            }
            Assert(++Reads==1 && Posts==1 && request.Method==HttpMethod.Get &&
                request.RequestUri!.AbsolutePath=="/api/v1/empires/1/human-view","Unexpected receipt read.");
            return Reply(next);
        }
    }

    private static void RunBattleOutcome318Tests(Action<string,Action> run)
    {
        static EmpireCompleteHumanView Input()
        {
            var view=TacticalView(1);
            view.Meta.BridgeVersion=ArenaRelease.Current;
            view.Meta.IsAlive=true;
            view.Meta.IsReady=true;
            var b=view.Military.ActiveBattles.Single();
            b.BattleType="Siege";
            b.ViewerBattleSlot=0;
            b.ViewerTurn.OwnGroupRole="Attacker";
            b.ViewerTurn.OwnContenderVerified=true;
            b.ViewerTurn.RequireManualBattles=true;
            b.Report.Units[0].ArmyGuid=401;
            b.Report.Units[0].ViewerTurn.EndUnitOrderCount=0;
            return view;
        }

        static EmpireCompleteHumanView Closed(string result,string kind)
        {
            var view=Input();
            view.Military.ActiveBattles.Clear();
            var m=view.Meta;
            m.EmpireName="NEXT_TURN_ONLY";
            m.Turn=128;
            m.SandboxFrame=334;
            m.IsReady=false;
            var history=new BattleResultHistory();
            history.Observe(m.GameId,m.LoadId,1,127,333,[new()
            {
                GameId=m.GameId,LoadId=m.LoadId,ViewerEmpireIndex=1,NotificationId=26,BattleGuid=99,
                ObservedAtTurn=127,ObservedAtFrame=333,OwnGroupRole="Attacker",WasSiege=true,WasAmbush=false,
                GroupResult=result,VictoryType=kind,NumberOfRounds=1,NumberOfOwnUnits=1
            }]);
            view.Military.RetainedBattleResults=history.Read(m,m.LoadId);
            Assert(view.Military.RetainedBattleResults.Count==1 && BattleResultHistory.Safe(view),
                "An otherwise valid single-seat archive was dropped.");
            return view;
        }

        run("BattleOutcome318 a ready end_unit can close a battle without confirming Draw",()=>
        {
            var before=Input();
            var next=Closed("Draw","None");
            var args=new Dictionary<string,string>{{"action","end_unit"},{"battleId","99"},{"battleUnitId","88"}};
            var spec=TurnToolCatalog.AllSpecs["battle_command"];
            Assert(PlayerReplyScope.Allows(spec,args,before),"The fixture must be an actionable battle wake-up.");
            var replay=new ClosedBattleReplay318(next);
            using var bridge=new BridgeApiClient(new HttpClient(replay){BaseAddress=new Uri("http://replay.invalid/")});
            bridge.BindLiveMatch(new(){GameId=before.Meta.GameId,LoadId=before.Meta.LoadId,IsInGame=true,Turn=127,
                PluginVersion=before.Meta.BridgeVersion});
            bridge.BindPlayerTurn(127);
            var ctx=new ToolSessionContext(127,1,new(){RequireManualBattles=true,MapDiskSyncMode="Disabled"},
                bridge,null!,null!){AfterReady=true,ReplyOnlyGuidance=true};
            var outcome=new SimulationOrderToolHandler().ExecuteAsync(ctx,new(){Name="battle_command",Id="last-input"},
                spec,args,before,default).GetAwaiter().GetResult();
            var ticket=outcome.AuditedActions.Single().Res;
            var obs=PlayerOrderObservation.Capture(1,127,before,outcome);
            Assert(replay.Posts==1 && replay.Reads==1 && ctx.TurnAdvanced && ctx.LastRefreshFailed &&
                ReferenceEquals(before,outcome.UpdatedView) && obs!=null && obs.Returned==null && obs.ReturnedFrame==null &&
                !outcome.Feedback.Contains("NEXT_TURN_ONLY"),"A later player view crossed the turn boundary.");
            Assert(outcome.Succeeded && ticket.OutcomeKind==OrderOutcomeKind.Applied &&
                ticket.VerificationMessage is string receipt && receipt.Contains("recorded your end_unit") &&
                receipt.Contains("and the battle closed.") && receipt.Contains("closed | outcome unconfirmed,") &&
                !receipt.Contains("Draw (None)") && outcome.Feedback.StartsWith("SUCCESS: "+receipt,StringComparison.Ordinal),
                "A verified order lost its receipt or acquired a verdict. "+outcome.Feedback);
        });

        foreach (var (result,kind,confirmed) in new[]
        {
            ("Draw","None",false), ("Victory","None",false), ("Defeat","None",false),
            ("Victory","SiegeContinued",false), ("Victory","siegecontinued",false),
            ("None","Extermination",false), ("Unknown","Attrition",false),
            ("Victory","Extermination",true), ("Defeat","Surrender",true),
            ("Defeat","Retreat",true), ("Draw","Attrition",true), ("Victory","FlagCapture",false),
            ("Victory","NoContest",false), ("Defeat","NoContest",false), ("Draw","NoContest",false),
            ("None","NoContest",false), ("Victory","Elimination",false), ("Draw","RoundLimit",false),
            ("Victory","Unknown",false), ("Victory","extermination",false), ("Victory","Retreat_0",false),
            ("Victory","NoContestX",false), ("victory","Extermination",false)
        })
        {
            run($"BattleOutcome318 archived verdict and closure stay distinct for {result}/{kind}",()=>
            {
                var before=Input();
                var battle=before.Military.ActiveBattles.Single();
                var after=Closed(result,kind);
                string panel=EnginePanelInspector.InspectPanel(after,"military","battle:99");
                string label=confirmed?$"{result} ({kind})":kind=="NoContest"?
                    "outcome unconfirmed (native type NoContest)":"outcome unconfirmed";
                string detail=kind=="None"?$"outcome unconfirmed (native {result}, None)":label;
                Assert(panel.Contains("closed | "+detail+", role=") && panel.Contains("Historical report."),panel);
                Assert(SimulationOrderToolHandler.HasClosedBattleResult(before,after,battle,out string summary) &&
                    summary==$"Battle 99 closed | {label}, rounds=1, siege=True, observed T127.",summary);
                Assert(SimulationOrderToolHandler.HasClosedBattleResult(before,after,battle,out string exact,
                    requiredGroupResult:result,requireSiege:true)==confirmed &&
                    exact==(confirmed?summary:string.Empty),"A result filter consumed an ambiguous report.");
                Assert(SimulationOrderToolHandler.HasClosedBattleResult(before,after,battle,out _,
                    requiredVictoryType:kind)==confirmed,"A resolution filter consumed an ambiguous report.");
                Assert(!SimulationOrderToolHandler.HasClosedBattleResult(before,after,battle,out _,eventFrame:334),
                    "A stale archive preceded the witnessed event.");
            });
        }

        static TurnNotificationDto Report(EmpireCompleteHumanView view,string result,string kind)
        {
            var n=EndNote(1,2);
            n.ViewerEmpireIndex=1;
            n.ObservedAtTurn=view.Meta.Turn;
            n.Fields["AttackerResult"]=result;
            n.Fields["VictoryType"]=kind;
            n.Fields["WasSiege"]="True";
            n.Fields["WasAmbush"]="False";
            if (view.Meta.Turn==128)
            {
                n.IsNewThisTurn=false;
                n.Flags="UsedToBeDeletionLocked";
            }
            view.EventsAndNotifications.RecentNotifications.Add(n);
            return n;
        }

        run("BattleOutcome318 malformed archive and inbox tokens do not supply an outcome",()=>
        {
            var before=Input();
            var old=before.Military.ActiveBattles.Single();
            foreach (var token in new[]{""," "," Extermination","Extermination ","NoContest!","Retreat|Surrender","1","_Victory"})
            {
                var next=Closed("Victory","Extermination");
                var archived=next.Military.RetainedBattleResults.Single();
                archived.VictoryType=token;
                Assert(!BattleResultHistory.Safe(next) &&
                    !SimulationOrderToolHandler.HasClosedBattleResult(before,next,old,out _),
                    "Invalid archive tokens bypassed the history guard.");
                archived.VictoryType="Attrition";
                archived.GroupResult=token;
                Assert(!BattleResultHistory.Safe(next) &&
                    !SimulationOrderToolHandler.HasClosedBattleResult(before,next,old,out _),
                    "An invalid group result was accepted.");
                var after=Input();
                after.Military.ActiveBattles.Clear();
                var note=Report(after,"Victory",token);
                var live=ParticipantAftermath.Recent(after).SingleOrDefault();
                Assert((live==null || live.Result=="Unconfirmed" && live.Summary.Contains("closed | outcome unconfirmed,")) &&
                    !SimulationOrderToolHandler.HasClosedBattleResult(before,after,old,out _,requiredGroupResult:"Victory"),
                    "A malformed resolution promoted a live verdict.");
                note.Fields["AttackerResult"]=token;
                note.Fields["VictoryType"]="Attrition";
                Assert(!ParticipantAftermath.Recent(after).Any(),"A malformed result bypassed the inbox guard.");
            }
        });

        run("BattleOutcome318 NoContest preserves a uniquely bound engagement event without a win",()=>
        {
            var before=FieldView();
            var after=FieldView();
            after.Meta.SandboxFrame++;
            var cmd=new GameActionCommandDto{ActionType="attack_target",
                Parameters=new(){{"attackerArmyGuid","33"},{"targetGuid","500"},{"targetTileIndex","2"}}};
            var ticket=new GameActionResultDto{Succeeded=true,OrderResponse="Valid",PostOrderResponse="Valid",
                SubmittedTargetTile=2,SubmittedTargetKind="Army",OrderType="OrderCreateBattle",
                EngagementReceipt=Guid.NewGuid().ToString("N")};
            var n=EndNote(1,2);
            n.Fields["VictoryType"]="NoContest";
            after.EventsAndNotifications.RecentNotifications.Add(n);
            var missing=SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1,cmd,ticket,before,after);
            Assert(missing.Outcome!=OrderOutcomeKind.Applied,"A report without the engagement receipt attributed an action.");
            n.EngagementReceipt=ticket.EngagementReceipt;
            var bound=SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1,cmd,ticket,before,after);
            Assert(bound.Outcome==OrderOutcomeKind.Applied && bound.Feedback.Contains("closed before refresh.") &&
                bound.Feedback.Contains("closed | outcome unconfirmed (native type NoContest),") &&
                !bound.Feedback.Contains("Victory") && !bound.Feedback.Contains("Defeat") && !bound.Feedback.Contains("Draw"),
                "A bound engagement event was lost or promoted to a verdict. "+bound.Feedback);
        });

        run("BattleOutcome318 pending and dismissed report pins do not depend on victory",()=>
        {
            var after=Input();
            after.Military.ActiveBattles.Clear();
            var n=Report(after,"Victory","NoContest");
            n.Status=n.Flags="None";
            after.EventsAndNotifications.NotificationCount=1;
            after.EventsAndNotifications.UnreadableNotificationCount=0;
            after.EventsAndNotifications.NotificationsTruncated=false;
            after.Military.ReportAcknowledgements.Add(new()
            {
                ReportId="battle-pin-99",Action=BattlePin.Action,Viewer=1,Turn=127,Phase="None",
                ResultBattleGuid=99,OwnParticipationVerified=true
            });
            Assert(BattlePin.Active(after).Single()==n && ParticipantAftermath.Recent(after).Single().Result=="Unconfirmed",
                "A pending report pin required a verified winner.");
            n.Status="Dismissed";
            Assert(BattlePin.Active(after).Count==0,"A dismissed notification stayed active.");
        });

        foreach (bool carried in new[]{false,true})
        {
            run($"BattleOutcome318 only bound banners resolve a native None report, carried={carried}",()=>
            {
                var before=Input();
                var old=before.Military.ActiveBattles.Single();
                var after=Input();
                after.Military.ActiveBattles.Clear();
                if (carried) after.Meta.Turn++;
                after.Meta.SandboxFrame=334;
                var n=Report(after,"Draw","None");
                var notes=after.EventsAndNotifications.RecentNotifications;
                var banner=new TurnNotificationDto
                {
                    NotificationId=22,ViewerEmpireIndex=1,ObservedAtTurn=after.Meta.Turn,
                    FirstSeenTurn=127,IsNewThisTurn=!carried,Category="BattleWon",DataType="BattleWonNotificationData",
                    Fields={{"OtherEmpireIndex","2"},{"IsAmbush","False"},{"IsSiege","True"}}
                };
                notes.Insert(0,banner);
                bool Win()=>SimulationOrderToolHandler.HasClosedBattleResult(before,after,old,out _,
                    requiredGroupResult:"Victory",requireSiege:true);
                Assert(!Win() && SimulationOrderToolHandler.HasClosedBattleResult(before,after,old,out string text) &&
                    text.Contains("closed | outcome unconfirmed,"),"An unrelated banner determined the outcome.");
                BattleNoticeBinding.Attach(after.Meta,notes,[new(1,2,22,99)]);
                Assert(Win() && ParticipantAftermath.Recent(after).Single().VerdictNotice==22,
                    "The linked battle banner did not resolve the native None result.");
                foreach (string kind in new[]{"NoContest","Elimination","FlagCapture","RoundLimit","Unknown","SiegeContinued"})
                {
                    n.Fields["VictoryType"]=kind;
                    n.Fields["AttackerResult"]="Victory";
                    var row=ParticipantAftermath.Recent(after).Single();
                    string expected=kind=="NoContest"?"outcome unconfirmed (native type NoContest)":"outcome unconfirmed";
                    Assert(!Win() && row.Result=="Unconfirmed" && row.VerdictNotice==null &&
                        !SimulationOrderToolHandler.HasClosedBattleResult(before,after,old,out _,requiredVictoryType:kind) &&
                        SimulationOrderToolHandler.HasClosedBattleResult(before,after,old,out string closed) &&
                        closed.Contains("closed | "+expected+",") && !closed.Contains("Victory") &&
                        !closed.Contains("MUST_NOT_RENDER"),"A banner resolved a non-None type or raw data escaped.");
                }
                n.Fields["VictoryType"]="None";
                n.Fields["AttackerResult"]="Draw";
                banner.Fields["OtherEmpireIndex"]="3";
                Assert(!Win(),"A banner for another opponent determined the outcome.");
            });
        }

        run("BattleOutcome318 a transfer notice cannot promote an ambiguous archive to an assault victory",()=>
        {
            var before=Input();
            var b=before.Military.ActiveBattles.Single();
            b.BattleState=b.ViewerTurn.BattleState="Siege";
            b.CurrentRound=null;
            before.Military.ActiveSieges.Add(new()
            {
                BattleGuid=99,SiegeGuid=400,SettlementGuid=6001,TileIndex=23,SiegeState="WaitTurn",
                BesiegerEmpireIndex=1,DefenderEmpireIndex=2,ViewerRole="Besieger",IsVisibleToViewer=true,CanLaunchAssault=true
            });
            var after=Closed("Victory","Extermination");
            after.Settlements.Add(new(){SettlementGuid=6001,Status="City",TileIndex=23});
            after.EventsAndNotifications.RecentNotifications.Add(new()
            {
                NotificationId=28,Category="CityOwnerChanged",DataType="CityOwnerChangedNotificationData",
                Turn=127,ObservedAtTurn=128,FirstSeenTurn=127,IsNewThisTurn=false,ViewerEmpireIndex=1,
                Fields={{"CityGUID","6001"},{"NewEmpireIndex","1"},{"TileIndex","23"}}
            });
            var cmd=new GameActionCommandDto{ActionId="assault",ActionType="manage_siege",
                Parameters=new(){{"battleGuid","99"},{"decision","assault"}}};
            var ticket=new GameActionResultDto{ActionId=cmd.ActionId,ActionType=cmd.ActionType,Succeeded=true,
                OrderType="OrderBattleLaunchCityAssault",OrderResponse="Valid",PostOrderResponse="Valid",PostOrderResponseValue=1};
            // Exercise the verifier directly. This tool is outside the reply-only wake-up menu.
            var known=SimulationOrderToolHandler.TryBoundaryEndRound(1,cmd,ticket,before,after);
            Assert(known?.Outcome==OrderOutcomeKind.Applied && known.Value.Feedback.Contains("assault captured city 6001."),
                "The corroborated assault was lost.");
            foreach (string kind in new[]{"None","NoContest","Elimination","Unknown","SiegeContinued","Extermination "})
            {
                after.Military.RetainedBattleResults.Single().VictoryType=kind;
                Assert(SimulationOrderToolHandler.TryBoundaryEndRound(1,cmd,ticket,before,after)==null,
                    "A city notification promoted "+kind+" to a verified assault.");
            }
        });
    }
}
