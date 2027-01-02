using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunBattleSight318Tests(Action<string,Action> run)
    {
        const string action="test-sight", tool="battle_command", code="BattleCursorUnavailable";
        const string bare="ERROR [BattleCursorUnavailable] OutOfSight Engine validation [OutOfSight].";
        const string hint="\nNo order sent. Seeing the target in battle does not establish this unit's line of sight. If still acting, check battle:99:unit:88:targets.";
        const string arguments="""{"action":"attack_unit","battleId":"99","battleUnitId":"88","x":2,"y":0}""";
        static LlmToolCall Call()=>new(){Id=action,Name=tool,ArgumentsJson=arguments};
        static BattleCompleteState Battle(EmpireCompleteHumanView v)=>v.Military.ActiveBattles.Single();
        static EmpireCompleteHumanView Page(bool refreshed=false)
        {
            var v=TacticalView();
            var m=v.Meta;
            m.IsAlive=true;m.EmpireGuid=77;m.BridgeVersion="0.6.20";m.WorldSeed=null;
            m.CapturedAtUtc=DateTimeOffset.UnixEpoch.AddDays(2).AddSeconds(refreshed?1:0);
            m.SeatObservationSequence=refreshed?12:9;m.ObservationSequence=refreshed?33:29;
            var b=Battle(v);
            b.ViewerBattleSlot=0;b.ArenaSize=3;b.Report.SimulationBattleState=b.BattleState;
            b.ViewerTurn.RequireManualBattles=true;b.ViewerTurn.OwnGroupRole="Attacker";b.ViewerTurn.OwnContenderVerified=true;
            var actor=b.Report.Units[0];
            actor.ArmyGuid=71;actor.CanMove=false;actor.ViewerTurn.AttackRange=5;actor.ViewerTurn.VisionRange=3;
            b.BattleUnits[0].OwnBattleUnitGuid=actor.BattleUnitGuid;
            foreach (var u in b.BattleUnits)
            {
                u.State="Deployed";u.BattleSightOnly=true;
                u.DefinitionName=b.Report.Units.Single(r=>r.TileIndex==u.TileIndex).DefinitionName;
                b.ViewerTurn.VisibleArenaTiles.Remove(u.TileIndex);
                b.ViewerTurn.BattleSightOnly.Add(u.TileIndex);
                v.Map.ExploredHexTiles[u.TileIndex].VisibilityState=u.EmpireIndex==1?"Detected":"ExploredFogged";
            }
            v.Map.VisibleTileCount=1;v.Map.DetectedTileCount=1;
            return v;
        }
        static void MakeLive(EmpireCompleteHumanView v,int tile)
        {
            var b=Battle(v);
            b.ViewerTurn.BattleSightOnly.Remove(tile);
            b.ViewerTurn.VisibleArenaTiles.Add(tile);
            b.BattleUnits.Single(u=>u.TileIndex==tile).BattleSightOnly=false;
            var cell=v.Map.ExploredHexTiles.Single(h=>h.TileIndex==tile);
            cell.VisibilityState="LiveVisible";
            cell.BattleUnitIndex=null;
            v.Map.VisibleTileCount++;
            if(tile==0)v.Map.DetectedTileCount=0;
        }
        static void LiveTarget(EmpireCompleteHumanView v)=>MakeLive(v,2);
        static GameActionResultDto Ticket()=>new()
        {
            ActionId=action,ActionType="battle_tactical",OrderResponse=code,Message="OutOfSight",ValidationFrame=332,
            EngineFailureFlags=["OutOfSight"],ValidationReadings=[new()
            {
                Source="RequestBattleUnitActionAt.ActionFailureFlags",
                Masks=[new(){EnumType="BattleAttackFailureFlags",MaskHex="0x4",Names=["OutOfSight"]}]
            }]
        };
        static GameActionCommandDto Command(EmpireCompleteHumanView v)=>new()
        {
            ActionId=action,ActionType="battle_tactical",
            Parameters=TacticalRules.Bind(TacticalRules.Select(v,99,88,2,TacticalRules.Attack)!,TacticalRules.Attack)
        };
        static ToolSessionContext Context(BridgeApiClient bridge)=>new(127,1,
            new(){RequireManualBattles=true,MapDiskSyncMode="Disabled"},bridge,null!,null!){CurrentRoundIndex=3};

        const string existing=" No order sent. F332 attack_unit at (2,0) failed the line of sight check. If still acting, check battle:99:unit:88:targets.";
        foreach (string mode in new[]{"interactive","wake","later","lost control","read error",
            "live target","wake live target","visible pair","target layer changed"})
            run("BattleSight318 dispatch "+mode,()=>Dispatch(mode));

        run("BattleSight318 rejection history is scoped by the real tool key and seat",()=>
        {
            var (ctx,result)=Dispatch("interactive");
            var other=new ToolSessionContext(127,2,new(){RequireManualBattles=true},null!,null!,null!);
            string expected=$"[{code} @ {tool}] "+bare;
            Assert(result.TargetKey=="" && ctx.CollectTopUnrecoverableRejections().Single()==expected &&
                other.CollectTopUnrecoverableRejections().Count==0,"The refusal leaked across seats or used an invented key.");
            other.RecordToolOutcomeForRejectionFeedback(tool,result.TargetKey,false,code,"different seat");
            ctx.RecordToolOutcomeForRejectionFeedback("view_panel","military",false,"BattleCellUnavailable","different read");
            Assert(ctx.CollectTopUnrecoverableRejections().Count==2,"The tool refusal replaced a different scope.");
            ctx.RecordToolOutcomeForRejectionFeedback(tool,result.TargetKey,true,"","");
            Assert(ctx.CollectTopUnrecoverableRejections().Single()=="[BattleCellUnavailable @ view_panel(military)] different read" &&
                other.CollectTopUnrecoverableRejections().Single()==$"[{code} @ {tool}] different seat",
                "A successful battle tool cleared another tool or seat.");
        });

        (ToolSessionContext Session,ToolProcessOutcome Result) Dispatch(string mode)
        {
            var before=Page();var after=Page(true);var call=Call();
            if(mode is "live target" or "wake live target" or "visible pair")LiveTarget(before);
            if(mode is "live target" or "wake live target" or "visible pair" or "target layer changed")LiveTarget(after);
            if(mode=="visible pair"){MakeLive(before,0);MakeLive(after,0);}
            if(mode=="later")after.Meta.SandboxFrame++;
            if(mode=="lost control")Battle(after).EmpirePlayingIndex=2;
            foreach(var v in new[]{before,after})PlayerViewBoundary.Check(v,1,before.Meta.GameId,127);
            var wire=new ScriptedObservations();
            wire.Add(new GameActionBatchResponse{EmpireIndex=1,Turn=127,TotalCommands=1,FailedCount=1,Results=[Ticket()]});
            if(mode=="read error")wire.Replies.Enqueue(new HttpResponseMessage(System.Net.HttpStatusCode.NotFound));
            else wire.Add(after);
            using var bridge=new BridgeApiClient(new HttpClient(wire){BaseAddress=new Uri("http://cursor.invalid/")});
            bridge.BindLiveMatch(new(){GameId=before.Meta.GameId,LoadId=before.Meta.LoadId,IsInGame=true,
                PluginVersion=before.Meta.BridgeVersion,Turn=127,NumberOfMajorEmpires=4});
            bridge.BindPlayerTurn(127);
            var ctx=Context(bridge);
            bool wake=mode is "wake" or "wake live target";
            ctx.ReplyOnlyGuidance=ctx.AfterReady=wake;
            using var scope=new InterruptedTool(ctx,call,3,wake?2:1,wake?"WakeUp":"Interactive",7);
            bool fresh=true;
            ToolProcessOutcome result;
            try
            {
                result=new SimulationOrderToolHandler().ExecuteAsync(ctx,call,TurnToolCatalog.AllSpecs[tool],
                    TurnToolCatalog.ParseArgumentsToStringMap(tool,arguments),before,default).GetAwaiter().GetResult();
                result=EmpireTurnToolSession.FinalizeSequentialToolView(ctx,false,before,result,ref fresh).Outcome;
            }
            finally { scope.Completed(); }
            var (cmd,r)=result.AuditedActions.Single();
            bool explained=mode is "interactive" or "wake" or "live target" or "wake live target";
            string single=mode=="visible pair"?existing:"";
            string expected=bare+(explained?hint:single);
            Assert(wire.Requests.SequenceEqual(new[]{"POST /api/v1/empires/1/actions",
                "GET /api/v1/empires/1/human-view?includeHexes=true&fresh=true"}) && wire.Replies.Count==0 &&
                ctx.LastRefreshFailed==(mode=="read error") && ctx.NeedsFreshViewBeforeNextMutation==(mode!="later") &&
                fresh==(mode=="later"),"Changed dispatch, refresh count or mutation guard.");
            Assert(!result.Succeeded && result.ErrorCode==code && result.Feedback==expected &&
                cmd.ActionId==action && cmd.ActionType=="battle_tactical" && cmd.Parameters.Count==9 &&
                cmd.Parameters["operation"]==TacticalRules.Attack && cmd.Parameters["tileIndex"]=="2" &&
                r.ActionId==action && r.Message=="OutOfSight" && r.OrderType=="" && r.ValidationFrame==332 &&
                r.PostOrderResponse==null && r.PostOrderResponseValue==null && r.VerificationMessage==null &&
                OrderAudit.Kind(r)==OrderAudit.Rejected && OrderAudit.VerifiedActions([r])==0 &&
                SimulationOrderToolHandler.UnsentBattleCursor(cmd,r,before,1,127)==single,
                "Changed receipt or promoted a single page. "+result.Feedback);
            if(explained)
            {
                var proof=ToolDeliveryProof.Capture(result.Feedback,1,127,before,result.UpdatedView,tool,arguments,action:action);
                Assert(proof is {InputFrame:332,ReturnedFrame:332,InputObservation:9,ReturnedObservation:12} &&
                    proof.HasFullBody(expected) && !proof.HasFullBody(bare) && !proof.HasFullBody(hint),
                    "The signed body did not bind the complete refusal.");
                ctx.RecordToolOutcomeForRejectionFeedback(tool,result.TargetKey,result.Succeeded,result.ErrorCode,result.Feedback);
                Assert(result.TargetKey=="" && ctx.CollectTopUnrecoverableRejections().Single()==$"[{code} @ {tool}] "+bare,
                    "A stale selector entered next-turn rejection history.");
            }
            return (ctx,result);
        }

        foreach(bool live in new[]{false,true})
        run($"BattleSight318 the target selector does not offer a blocked attack, live={live}",()=>
        {
            var v=Page(true);
            if(live)LiveTarget(v);
            string selector=hint[(hint.IndexOf("battle:",StringComparison.Ordinal))..^1];
            int calls=0;
            Task<BattleCellResult?> Inspect(BattleCellRequest q,CancellationToken ct)
            {
                Assert(++calls==1 && !ct.IsCancellationRequested && q is
                    {Viewer:1,GameId:"unit-test",LoadId:"current",Turn:127,Phase:"ContenderRound",BattleGuid:99,
                     BattleTurn:0,Round:1,Unit:88,From:0,To:2,Target:"visible:2:target",
                     ReservePosition:0,PenultimateTileIndex:null} && TacticalRules.VisibleAttackTarget(v,q),
                    "The preview requested a different viewer, actor, contact or battle round.");
                return Task.FromResult<BattleCellResult?>(new(){Selection=q,SandboxFrame=332,OutOfSight=true,
                    ActorRestriction="OutOfSight",ActionFailureMask=Ticket().ValidationReadings[0].Masks[0]});
            }
            var result=LiveBattleCellPanel.ReadAsync(v,1,127,selector,null,Inspect,default).GetAwaiter().GetResult();
            var rows=result.Feedback.Split('\n').Select(s=>s.TrimEnd('\r')).Where(s=>s.Contains(" → (")).ToArray();
            Assert(selector=="battle:99:unit:88:targets" && calls==1 && result.Succeeded && result.TargetKey=="military" &&
                result.AuditedActions.Count==0 && rows is ["88 → (2,0) OutOfSight"] &&
                !result.Feedback.Contains("attack_unit") && !result.Feedback.Contains("move_attack"),
                "The target selector was unavailable, expanded the selection or offered a blocked attack.");
        });

        run("BattleSight318 two independent shots on the same target and frame cannot share receipts",()=>
        {
            var ctx=Context(null!);
            var previous=Page();
            LiveTarget(previous);MakeLive(previous,0);
            var first=Command(previous);var old=Ticket();
            using(var prior=new InterruptedTool(ctx,Call(),3,1,"Interactive",7))
            {
                try
                {
                    prior.Dispatched(first);prior.Received(first,old);
                    Assert(SimulationOrderToolHandler.UnsentBattleCursor(first,old,previous,1,127)==existing,
                        "Both visible endpoints lost the original explanation.");
                }
                finally { prior.Completed(); }
            }
            var before=Page();var after=Page(true);
            foreach(var page in new[]{before,after})
            {
                LiveTarget(page);
                Battle(page).Report.Units[0].BattleUnitGuid=89;
                Battle(page).Report.Units[0].UnitGuid=45;
                Battle(page).Report.Units[0].ArmyGuid=72;
                Battle(page).BattleUnits[0].OwnBattleUnitGuid=89;
            }
            var call=Call();call.Id="another-shot";call.ArgumentsJson=arguments.Replace("88","89");
            var cmd=new GameActionCommandDto{ActionId=call.Id,ActionType="battle_tactical",
                Parameters=TacticalRules.Bind(TacticalRules.Select(before,99,89,2,TacticalRules.Attack)!,TacticalRules.Attack)};
            var ticket=Ticket();ticket.ActionId=call.Id;
            var seen=new SimulationOrderToolHandler.LiveFailureRefresh(after,null,null,null);
            using var current=new InterruptedTool(ctx,call,3,1,"Interactive",7);
            try
            {
                current.Dispatched(cmd);current.Received(cmd,ticket);
                Assert(SimulationOrderToolHandler.BattleSightRefusal(cmd,ticket,before,ctx,call,seen)==hint.Replace("88","89") &&
                    SimulationOrderToolHandler.BattleSightRefusal(cmd,old,before,ctx,call,seen)=="" &&
                    SimulationOrderToolHandler.BattleSightRefusal(first,old,previous,ctx,Call(),seen)=="" &&
                    SimulationOrderToolHandler.BattleSightRefusal(cmd,ticket,previous,ctx,call,seen)=="",
                    "The second shot reused the first actor or receipt.");
            }
            finally { current.Completed(); }
        });

        void Probe(string label,Action<EmpireCompleteHumanView>? post=null,Action<EmpireCompleteHumanView>? pre=null,
            Action<GameActionResultDto>? ticket=null,Action<GameActionCommandDto>? command=null,
            Action<LlmToolCall>? call=null,Action<ToolSessionContext>? session=null,string expected="",bool live=false)
        {
            run("BattleSight318 "+label,()=>
            {
                var a=Page();var b=Page(true);
                if(live){LiveTarget(a);LiveTarget(b);}
                var c=Command(a);var r=Ticket();var t=Call();var ctx=Context(null!);
                pre?.Invoke(a);post?.Invoke(b);call?.Invoke(t);
                var seen=new SimulationOrderToolHandler.LiveFailureRefresh(b,null,null,null);
                string Read(SimulationOrderToolHandler.LiveFailureRefresh? observation) =>
                    SimulationOrderToolHandler.BattleSightRefusal(c,r,a,ctx,t,observation);
                Assert(Read(seen)=="","A tool outside the active provider scope acquired a hint.");
                using var scope=new InterruptedTool(ctx,t,3,1,"Interactive",7);
                try
                {
                    scope.Dispatched(c);
                    scope.Received(c,r);
                    ticket?.Invoke(r);command?.Invoke(c);session?.Invoke(ctx);
                    Assert(Read(seen)==expected && Read(null)=="" &&
                        Read(seen with {EarlyError="changed"})=="" && Read(seen with {ErrorCode="changed"})=="" &&
                        Read(seen with {EchoSuffix="changed"})=="","Missing or conflicting evidence for "+label);
                }
                finally { scope.Completed(); }
                Assert(Read(seen)=="","A completed scope supplied an explanation.");
            });
        }

        run("BattleSight318 the tool must own exactly one command and the received ticket",()=>
        {
            var a=Page();var b=Page(true);var c=Command(a);var r=Ticket();var t=Call();var ctx=Context(null!);
            var seen=new SimulationOrderToolHandler.LiveFailureRefresh(b,null,null,null);
            string Read(GameActionCommandDto command,GameActionResultDto result) =>
                SimulationOrderToolHandler.BattleSightRefusal(command,result,a,ctx,t,seen);
            using var scope=new InterruptedTool(ctx,t,3,1,"Interactive",7);
            try
            {
                scope.Dispatched(c);
                Assert(Read(c,r)=="","An unreceived ticket was credited.");
                scope.Received(c,r);
                Assert(Read(c,r)==hint && Read(Command(a),r)=="" && Read(c,Ticket())=="",
                    "An unbound but identical command or result was accepted.");
                t.ArgumentsJson=arguments+" ";
                Assert(Read(c,r)=="","Tool arguments changed within the scope.");
                t.ArgumentsJson=arguments;
                scope.Dispatched(Command(a));
                Assert(Read(c,r)=="","An ambiguous second dispatch inherited the first refusal.");
            }
            finally { scope.Completed(); }
        });

        Probe("both authenticated pages",expected:hint);
        Probe("both pages show the live target",live:true,expected:hint);
        Probe("world contact gained",post:LiveTarget);
        Probe("world contact lost",pre:LiveTarget);
        Probe("both endpoints visible belong to the original path",v=>MakeLive(v,0),v=>MakeLive(v,0),live:true);
        Probe("reversed mixed visibility",v=>MakeLive(v,0),v=>MakeLive(v,0));
        Probe("world layer lacks a target tile",v=>Battle(v).ViewerTurn.VisibleArenaTiles.Remove(2),live:true);
        Probe("duplicated live target",pre:v=>Battle(v).ViewerTurn.VisibleArenaTiles.Add(2),live:true);
        Probe("live target on both sight lists",v=>Battle(v).ViewerTurn.BattleSightOnly.Add(2),live:true);
        Probe("live target has a battle-only card",v=>Battle(v).BattleUnits[1].BattleSightOnly=true,live:true);
        Probe("live actor lacks a tactical card",pre:v=>Battle(v).BattleUnits[0].BattleSightOnly=false,live:true);
        Probe("live target with a fog label",v=>v.Map.ExploredHexTiles[2].VisibilityState="ExploredFogged",live:true);
        Probe("live target with a detection label",pre:v=>v.Map.ExploredHexTiles[2].VisibilityState="Detected",live:true);
        Probe("live target with an identity",v=>Battle(v).Report.Units[1].ArmyGuid=5,live:true);
        Probe("live target with a command state",pre:v=>Battle(v).Report.Units[1].CanMove=true,live:true);
        Probe("live target with a world army",v=>v.Map.ExploredHexTiles[2].VisibleArmyGuid=12,live:true);
        Probe("live target with a world squadron",pre:v=>v.Map.ExploredHexTiles[2].VisibleSquadronGuid=12,live:true);
        Probe("live target with a world district",v=>v.Map.ExploredHexTiles[2].VisibleDistrictGuid=12,live:true);
        Probe("live target with a resource",v=>v.Map.ExploredHexTiles[2].ResourceDepositName="test",live:true);
        Probe("live target with duplicate world rows",v=>{v.Map.ExploredHexTiles.Add(v.Map.ExploredHexTiles[2]);v.Map.ExploredTileCount++;},live:true);
        Probe("live target from a later page",v=>v.Meta.SandboxFrame++,live:true);
        Probe("live target on a prior tool",call:t=>t.Id="earlier",live:true);
        Probe("guard already armed after same-frame read",session:c=>c.NeedsFreshViewBeforeNextMutation=true,expected:hint);
        Probe("manual input disabled",session:c=>c.Config.RequireManualBattles=false);
        Probe("failed refresh",session:c=>c.MarkRefreshFailed());
        Probe("other active round",session:c=>c.CurrentRoundIndex++);
        Probe("mismatched reply mode",session:c=>c.ReplyOnlyGuidance=true);
        Probe("wrong game",v=>v.Meta.GameId="other");
        Probe("wrong load",v=>v.Meta.LoadId="other");
        Probe("wrong empire",v=>v.Meta.EmpireGuid++);
        Probe("other viewer",v=>v.Meta.EmpireIndex=2);
        Probe("other turn",v=>v.Meta.Turn++);
        Probe("prior frame",pre:v=>v.Meta.SandboxFrame--);
        Probe("different validation clock",ticket:t=>t.ValidationFrame++);
        Probe("equal local clock",v=>v.Meta.SeatObservationSequence=9);
        Probe("stale global clock",v=>v.Meta.ObservationSequence=28);
        Probe("no global clock",pre:v=>v.Meta.ObservationSequence=null);
        Probe("repeated timestamp",v=>v.Meta.CapturedAtUtc=DateTimeOffset.UnixEpoch.AddDays(2));
        Probe("nonzero offset",v=>v.Meta.CapturedAtUtc=v.Meta.CapturedAtUtc.ToOffset(TimeSpan.FromHours(1)));
        Probe("old version",pre:v=>v.Meta.BridgeVersion="0.6.19");
        Probe("inactive empire",v=>v.Meta.IsAlive=false);
        Probe("unavailable section",v=>v.UnavailableSections.Add("Military"));
        Probe("missing arena visibility",v=>Battle(v).ViewerTurn.BattleSightOnly.Remove(2));
        Probe("ambiguous battle sight",pre:v=>Battle(v).ViewerTurn.BattleSightOnly.Add(2));
        Probe("visible on both layers",v=>Battle(v).ViewerTurn.VisibleArenaTiles.Add(2));
        Probe("repeated card",v=>Battle(v).BattleUnits.Add(Battle(v).BattleUnits[1]));
        Probe("repeated report",pre:v=>Battle(v).Report.Units.Add(Battle(v).Report.Units[1]));
        Probe("another battle at this slot",v=>v.Military.ActiveBattles.Add(new(){BattleGuid=100,ViewerBattleSlot=0}));
        Probe("native slot",v=>Battle(v).NativeBattleIndex=1);
        Probe("stale slot",pre:v=>Battle(v).ViewerBattleSlot=1);
        Probe("opposing turn",v=>Battle(v).EmpirePlayingIndex=2);
        Probe("phase changed",v=>Battle(v).BattleState="ContenderRoundAcknowledge");
        Probe("different battle turn",pre:v=>Battle(v).ViewerTurn.CurrentTurn++);
        Probe("round advanced",v=>{Battle(v).CurrentRound=2;Battle(v).Report.RoundCount=2;});
        Probe("lost control",v=>Battle(v).ViewerTurn.ForceAIControl=true);
        Probe("not our contender",v=>Battle(v).ViewerTurn.OwnContenderVerified=false);
        Probe("actor replaced",v=>Battle(v).Report.Units[0].UnitGuid++);
        Probe("army replaced",pre:v=>Battle(v).Report.Units[0].ArmyGuid++);
        Probe("acting unit finished",v=>Battle(v).Report.Units[0].ViewerTurn.IsTurnFinished=true);
        Probe("actor card mismatch",v=>Battle(v).BattleUnits[0].OwnBattleUnitGuid=77);
        Probe("visible foreign identity",v=>Battle(v).Report.Units[1].UnitGuid=77);
        Probe("foreign capability",v=>Battle(v).Report.Units[1].CanAttack=false);
        Probe("foreign control state",pre:v=>Battle(v).Report.Units[1].ViewerTurn=new());
        Probe("contact concealed",v=>Battle(v).Report.Units[1].IsVisibleToViewer=false);
        Probe("contact lost",pre:v=>Battle(v).BattleUnits[1].IsDead=true);
        Probe("another contact",v=>{Battle(v).BattleUnits[1].DefinitionName="other";Battle(v).Report.Units[1].DefinitionName="other";});
        Probe("missing battle-only marker",v=>Battle(v).BattleUnits[1].BattleSightOnly=false);
        Probe("world-visible origin",v=>v.Map.ExploredHexTiles[0].VisibilityState="LiveVisible");
        Probe("both world tiles fogged",pre:v=>v.Map.ExploredHexTiles[0].VisibilityState="ExploredFogged");
        Probe("different returned world label",v=>v.Map.ExploredHexTiles[2].VisibilityState="Detected");
        Probe("duplicated world row",v=>{v.Map.ExploredHexTiles.Add(v.Map.ExploredHexTiles[2]);v.Map.ExploredTileCount++;});
        Probe("wrong coordinates",pre:v=>v.Map.ExploredHexTiles[0].Column++);
        Probe("army marker",v=>v.Map.ExploredHexTiles[2].VisibleArmyGuid=71);
        Probe("squadron marker",pre:v=>v.Map.ExploredHexTiles[0].VisibleSquadronGuid=71);
        Probe("district marker",v=>v.Map.ExploredHexTiles[2].VisibleDistrictGuid=71);
        Probe("district label",v=>v.Map.ExploredHexTiles[2].DistrictName="test");
        Probe("deposit label",v=>v.Map.ExploredHexTiles[0].ResourceDepositName="test");
        Probe("deposit index",v=>v.Map.ExploredHexTiles[2].ResourceDepositIndex=0);
        Probe("world battle slot",v=>v.Map.ExploredHexTiles[0].BattleUnitIndex=0);
        Probe("collectible",v=>v.Map.ExploredHexTiles[2].CollectibleIndex=0);
        Probe("native order",ticket:r=>r.OrderType="OrderBattleAttack");
        Probe("post response",ticket:r=>r.PostOrderResponse="Invalid");
        Probe("post code",ticket:r=>r.PostOrderResponseValue=2);
        Probe("observed impact",ticket:r=>r.ObservedTargetImpact=new());
        Probe("pending",ticket:r=>r.OutcomeKind=OrderOutcomeKind.PendingOrUnverified);
        Probe("timeout",ticket:r=>r.IsTimeout=true);
        Probe("wrong receipt",ticket:r=>r.ActionId="other");
        Probe("wrong operation",command:c=>c.Parameters["operation"]=TacticalRules.MoveAttack);
        Probe("wrong selection",command:c=>c.Parameters["battleUnitGuid"]="77");
        Probe("different cursor source",ticket:r=>r.ValidationReadings[0].Source="other");
        Probe("wrong mask",ticket:r=>r.ValidationReadings[0].Masks[0].MaskHex="0x40");
        Probe("second failure",ticket:r=>r.EngineFailureFlags.Add("InvalidPath"));
        Probe("second report",ticket:r=>r.ValidationReadings.Add(r.ValidationReadings[0]));
        Probe("other tool",call:t=>t.Name="view_panel");
        Probe("other tool id",call:t=>t.Id="other");
        Probe("wrong arguments",call:t=>t.ArgumentsJson=arguments.Replace("attack_unit","move_attack"));
        Probe("wrong actor",call:t=>t.ArgumentsJson=arguments.Replace("88","77"));
        Probe("wrong tile",call:t=>t.ArgumentsJson=arguments.Replace("\"x\":2","\"x\":1"));
        Probe("string coordinate",call:t=>t.ArgumentsJson=arguments.Replace("\"x\":2","\"x\":\"2\""));
        Probe("duplicate coordinate",call:t=>t.ArgumentsJson=arguments.Replace("\"x\":2","\"x\":2,\"x\":2"));
        Probe("invalid arguments",call:t=>t.ArgumentsJson="{");
    }
}
