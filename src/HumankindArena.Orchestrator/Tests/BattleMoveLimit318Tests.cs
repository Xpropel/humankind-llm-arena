using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunBattleMoveLimit318Tests(Action<string,Action> run)
    {
        const string action="test-move-limit", tool="battle_command", code="BattleCursorUnavailable";
        const string reason="OutOfRoundMovement";
        const string bare="ERROR [BattleCursorUnavailable] OutOfRoundMovement Engine validation [OutOfRoundMovement].";
        const string hint="\nNo order sent. Not enough movement left this round for that step. If still acting, check battle:99:unit:88:moves.";
        const string arguments="""{"action":"move_unit","battleId":"99","battleUnitId":"88","x":1,"y":0}""";
        static LlmToolCall Call()=>new(){Id=action,Name=tool,ArgumentsJson=arguments};
        static BattleCompleteState Battle(EmpireCompleteHumanView v)=>v.Military.ActiveBattles.Single();

        static void Detect(EmpireCompleteHumanView v,int tile)
        {
            var b=Battle(v);
            b.ViewerTurn.VisibleArenaTiles.Remove(tile);
            b.ViewerTurn.BattleSightOnly.Add(tile);
            if(tile==0)b.BattleUnits[0].BattleSightOnly=true;
            v.Map.ExploredHexTiles[tile].VisibilityState="Detected";
            v.Map.VisibleTileCount--;v.Map.DetectedTileCount++;
        }

        static EmpireCompleteHumanView Page(bool detected=false,bool refreshed=false)
        {
            var v=TacticalView();
            var m=v.Meta;
            m.IsAlive=true;m.EmpireGuid=77;m.BridgeVersion="0.6.20";m.WorldSeed=null;
            m.CapturedAtUtc=DateTimeOffset.UnixEpoch.AddDays(2).AddSeconds(refreshed?1:0);
            m.SeatObservationSequence=refreshed?12:9;m.ObservationSequence=refreshed?33:29;
            var b=Battle(v);
            b.ViewerBattleSlot=0;b.ArenaSize=3;b.Report.SimulationBattleState=b.BattleState;
            b.ViewerTurn.RequireManualBattles=true;b.ViewerTurn.OwnGroupRole="Attacker";b.ViewerTurn.OwnContenderVerified=true;
            b.Report.Units[0].ArmyGuid=71;
            b.BattleUnits[0].OwnBattleUnitGuid=b.Report.Units[0].BattleUnitGuid;
            foreach (var u in b.BattleUnits)
            {
                u.State="Deployed";
                u.DefinitionName=b.Report.Units.Single(r=>r.TileIndex==u.TileIndex).DefinitionName;
            }
            v.Map.ExploredHexTiles[0].BattleUnitIndex=v.Map.ExploredHexTiles[1].BattleUnitIndex=null;
            v.Map.DetectedTileCount=0;
            if(detected){Detect(v,0);Detect(v,1);}
            return v;
        }

        static GameActionResultDto Ticket(string flag=reason,string mask="0x100000")=>new()
        {
            ActionId=action,ActionType="battle_tactical",OrderResponse=code,Message=flag,ValidationFrame=332,
            EngineFailureFlags=[flag],ValidationReadings=[new()
            {
                Source="RequestBattleUnitActionAt.ActionFailureFlags",
                Masks=[new(){EnumType="BattleAttackFailureFlags",MaskHex=mask,Names=[flag]}]
            }]
        };
        static GameActionCommandDto Command(EmpireCompleteHumanView v)=>new()
        {
            ActionId=action,ActionType="battle_tactical",
            Parameters=TacticalRules.Bind(TacticalRules.Select(v,99,88,1,TacticalRules.Move)!,TacticalRules.Move)
        };
        static ToolSessionContext Context(BridgeApiClient bridge)=>new(127,1,
            new(){RequireManualBattles=true,MapDiskSyncMode="Disabled"},bridge,null!,null!){CurrentRoundIndex=3};

        foreach(string mode in new[]{"live","detected","wake","wake detected","layer change","later","read error","lost control"})
        run("BattleMoveLimit318 dispatch "+mode,()=>
        {
            bool detected=mode is "detected" or "wake detected";
            var before=Page(detected);var after=Page(detected || mode=="layer change",true);var call=Call();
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
            bool wake=mode is "wake" or "wake detected";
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
            bool explained=mode is "live" or "detected" or "wake" or "wake detected";
            string expected=bare+(explained?hint:"");
            Assert(wire.Requests.SequenceEqual(new[]{"POST /api/v1/empires/1/actions",
                "GET /api/v1/empires/1/human-view?includeHexes=true&fresh=true"}) && wire.Replies.Count==0 &&
                ctx.LastRefreshFailed==(mode=="read error") && ctx.NeedsFreshViewBeforeNextMutation==(mode!="later") &&
                fresh==(mode=="later"),"Changed dispatch, refresh count or mutation guard.");
            Assert(!result.Succeeded && result.ErrorCode==code && result.Feedback==expected &&
                cmd.ActionId==action && cmd.ActionType=="battle_tactical" && cmd.Parameters.Count==9 &&
                cmd.Parameters["operation"]==TacticalRules.Move && cmd.Parameters["tileIndex"]=="1" &&
                r.ActionId==action && r.Message==reason && r.OrderType=="" && r.ValidationFrame==332 &&
                r.PostOrderResponse==null && r.PostOrderResponseValue==null && r.VerificationMessage==null &&
                OrderAudit.Kind(r)==OrderAudit.Rejected && OrderAudit.VerifiedActions([r])==0 &&
                SimulationOrderToolHandler.UnsentBattleCursor(cmd,r,before,1,127)=="",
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
        });

        foreach(bool detected in new[]{false,true})
        run($"BattleMoveLimit318 moves reads one range and one destination, detected={detected}",()=>
        {
            var v=Page(detected,true);
            string selector=hint[(hint.IndexOf("battle:",StringComparison.Ordinal))..^1];
            int calls=0;
            Task<BattleCellResult?> Inspect(BattleCellRequest q,CancellationToken ct)
            {
                calls++;
                Assert(!ct.IsCancellationRequested && q is
                    {Viewer:1,GameId:"unit-test",LoadId:"current",Turn:127,Phase:"ContenderRound",BattleGuid:99,
                     BattleTurn:0,Round:1,Unit:88,From:0,ReservePosition:0,PenultimateTileIndex:null} &&
                    (calls==1 && q is {To:-1,Target:""} || calls==2 && q is {To:1,Target:"open"}),
                    "The preview requested another selection, participant or round.");
                if(calls==1)return Task.FromResult<BattleCellResult?>(new()
                    {Selection=q,SandboxFrame=332,Succeeded=true,Reachable=[1]});
                return Task.FromResult<BattleCellResult?>(new(){Selection=q,SandboxFrame=332,
                    ActorRestriction=reason,ActionFailureMask=Ticket().ValidationReadings[0].Masks[0]});
            }
            var result=LiveBattleCellPanel.ReadAsync(v,1,127,selector,null,Inspect,default).GetAwaiter().GetResult();
            var rows=result.Feedback.Split('\n').Select(s=>s.TrimEnd('\r')).Where(s=>s.StartsWith('(')).ToArray();
            Assert(selector=="battle:99:unit:88:moves" && calls==2 && !result.Succeeded && result.TargetKey=="military" &&
                result.ErrorCode=="BattleCellUnavailable" && result.AuditedActions.Count==0 && rows is ["(1,0) unconfirmed"] &&
                result.Feedback.Contains("(reason=no_usable_cursor)") && result.Feedback.Contains("Confirmed moves 0/1") &&
                !result.Feedback.Contains("move_unit"),"A candidate cell was treated as an executable move.");
        });

        run("BattleMoveLimit318 single-page semantics for move attacks and refused paths stay distinct",()=>
        {
            var v=Page();var c=Command(v);var r=Ticket();
            var invalid=Ticket("InvalidPath","0x40");
            const string prior=" No order sent. F332 move_unit to (1,0) failed the path check. Cause unknown. If still acting, check battle:99:unit:88:moves.";
            Assert(SimulationOrderToolHandler.UnsentBattleCursor(c,r,v,1,127)=="" &&
                SimulationOrderToolHandler.UnsentBattleCursor(c,invalid,v,1,127)==prior,
                "The move changed a single-page refusal.");
            c.Parameters=TacticalRules.Bind(TacticalRules.Select(v,99,88,2,TacticalRules.MoveAttack)!,TacticalRules.MoveAttack);
            const string previous=" No order sent. The F332 cursor check stopped before order creation. Battle 99 round 1, unit 88 lacked movement for this attack to (2,0). Check battle:99:roster for current options.";
            Assert(SimulationOrderToolHandler.UnsentBattleCursor(c,r,v,1,127)==previous &&
                SimulationOrderToolHandler.UnsentBattleCursor(c,invalid,v,1,127)=="",
                "Move attacks no longer have the original response.");
        });

        void Probe(string label,Action<EmpireCompleteHumanView>? post=null,Action<EmpireCompleteHumanView>? pre=null,
            Action<GameActionResultDto>? ticket=null,Action<GameActionCommandDto>? command=null,
            Action<LlmToolCall>? call=null,Action<ToolSessionContext>? session=null,string expected="",bool detected=false)
        {
            run("BattleMoveLimit318 "+label,()=>
            {
                var a=Page(detected);var b=Page(detected,true);
                var c=Command(a);var r=Ticket();var t=Call();var ctx=Context(null!);
                pre?.Invoke(a);post?.Invoke(b);call?.Invoke(t);
                var seen=new SimulationOrderToolHandler.LiveFailureRefresh(b,null,null,null);
                string Read(SimulationOrderToolHandler.LiveFailureRefresh? observation) =>
                    SimulationOrderToolHandler.RoundMoveRefusal(c,r,a,ctx,t,observation);
                Assert(Read(seen)=="","A tool outside the active provider scope acquired a hint.");
                using var scope=new InterruptedTool(ctx,t,3,1,"Interactive",7);
                try
                {
                    scope.Dispatched(c);
                    scope.Received(c,r);
                    ticket?.Invoke(r);command?.Invoke(c);session?.Invoke(ctx);
                    Assert(Read(seen)==expected && Read(null)=="" &&
                        SimulationOrderToolHandler.BattleSightRefusal(c,r,a,ctx,t,seen)=="" &&
                        SimulationOrderToolHandler.LaterMoveCursor(c,r,a,ctx,t,seen)=="" &&
                        Read(seen with {EarlyError="changed"})=="" && Read(seen with {ErrorCode="changed"})=="" &&
                        Read(seen with {EchoSuffix="changed"})=="","Missing or conflicting evidence for "+label);
                }
                finally { scope.Completed(); }
                Assert(Read(seen)=="","A completed scope supplied an explanation.");
            });
        }

        run("BattleMoveLimit318 only one dispatched command may own the cursor refusal",()=>
        {
            var a=Page();var b=Page(false,true);var c=Command(a);var r=Ticket();var call=Call();var ctx=Context(null!);
            var seen=new SimulationOrderToolHandler.LiveFailureRefresh(b,null,null,null);
            string Read(GameActionCommandDto cmd,GameActionResultDto ticket) =>
                SimulationOrderToolHandler.RoundMoveRefusal(cmd,ticket,a,ctx,call,seen);
            using var scope=new InterruptedTool(ctx,call,3,1,"Interactive",7);
            try
            {
                scope.Dispatched(c);
                Assert(Read(c,r)=="","An unreceived ticket was credited.");
                scope.Received(c,r);
                Assert(Read(c,r)==hint && Read(Command(a),r)=="" && Read(c,Ticket())=="" &&
                    Read(c,Ticket("InvalidPath","0x40"))=="","A different move or failure inherited an explanation.");
                scope.Dispatched(Command(a));
                Assert(Read(c,r)=="","Multiple commands were treated as a single move.");
            }
            finally { scope.Completed(); }
        });

        Probe("live pair",expected:hint);
        Probe("detected pair",detected:true,expected:hint);
        Probe("guard already armed",session:c=>c.NeedsFreshViewBeforeNextMutation=true,expected:hint);
        Probe("live origin only",post:v=>Detect(v,1),pre:v=>Detect(v,1));
        Probe("live destination only",post:v=>Detect(v,0),pre:v=>Detect(v,0));
        Probe("changed layer",pre:v=>{Detect(v,0);Detect(v,1);});
        Probe("world label changed",v=>v.Map.ExploredHexTiles[1].VisibilityState="Detected");
        Probe("fogged destination",v=>v.Map.ExploredHexTiles[1].VisibilityState="ExploredFogged",detected:true);
        Probe("overlapping sight",v=>Battle(v).ViewerTurn.VisibleArenaTiles.Add(0),detected:true);
        Probe("missing battle-only cell",pre:v=>Battle(v).ViewerTurn.BattleSightOnly.Remove(1),detected:true);
        Probe("duplicate live cell",v=>Battle(v).ViewerTurn.VisibleArenaTiles.Add(1));
        Probe("duplicate tactical cell",v=>Battle(v).ViewerTurn.BattleSightOnly.Add(1),detected:true);
        Probe("duplicate world cell",v=>{v.Map.ExploredHexTiles.Add(v.Map.ExploredHexTiles[1]);v.Map.ExploredTileCount++;});
        Probe("incorrect tactical card layer",pre:v=>Battle(v).BattleUnits[0].BattleSightOnly=false,detected:true);
        Probe("incorrect live card layer",v=>Battle(v).BattleUnits[0].BattleSightOnly=true);
        Probe("actor slot changed",v=>Battle(v).BattleUnits[0].OwnBattleUnitGuid=90);
        Probe("duplicate actor card",v=>Battle(v).BattleUnits.Add(Battle(v).BattleUnits[0]));
        Probe("duplicate actor report",v=>Battle(v).Report.Units.Add(Battle(v).Report.Units[0]),detected:true);
        Probe("actor moved",v=>Battle(v).Report.Units[0].TileIndex=1);
        Probe("actor identity changed",pre:v=>Battle(v).Report.Units[0].UnitGuid++);
        Probe("army identity changed",v=>Battle(v).Report.Units[0].ArmyGuid++,detected:true);
        Probe("actor cannot move",pre:v=>Battle(v).Report.Units[0].CanMove=false);
        Probe("actor finished",v=>Battle(v).Report.Units[0].ViewerTurn.IsTurnFinished=true,detected:true);
        Probe("actor busy",v=>Battle(v).Report.Units[0].ViewerTurn.IsDeployedAndIdle=false);
        Probe("actor not deployed",v=>Battle(v).Report.Units[0].BattleUnitState="Deploying");
        Probe("actor dead",v=>Battle(v).Report.Units[0].IsDead=true);
        Probe("destination card",v=>Battle(v).BattleUnits.Add(new(){TileIndex=1,IsVisibleToViewer=true}));
        Probe("destination report",pre:v=>Battle(v).Report.Units.Add(new(){TileIndex=1}),detected:true);
        Probe("dead card on destination",v=>Battle(v).BattleUnits.Add(new(){TileIndex=1,IsDead=true}),detected:true);
        Probe("dead report on destination",v=>Battle(v).Report.Units.Add(new(){TileIndex=1,IsDead=true}));
        Probe("army marker",v=>v.Map.ExploredHexTiles[1].VisibleArmyGuid=90);
        Probe("squadron marker",pre:v=>v.Map.ExploredHexTiles[1].VisibleSquadronGuid=90,detected:true);
        Probe("district marker",v=>v.Map.ExploredHexTiles[1].VisibleDistrictGuid=90,detected:true);
        Probe("battle slot marker",v=>v.Map.ExploredHexTiles[1].BattleUnitIndex=0);
        Probe("origin resource",v=>v.Map.ExploredHexTiles[0].ResourceDepositIndex=0,detected:true);
        Probe("different load",v=>v.Meta.LoadId="other");
        Probe("different seat",v=>v.Meta.EmpireIndex=2);
        Probe("stale frame",pre:v=>v.Meta.SandboxFrame--);
        Probe("stale validation",ticket:r=>r.ValidationFrame--);
        Probe("later validation",ticket:r=>r.ValidationFrame++);
        Probe("stale seat clock",v=>v.Meta.SeatObservationSequence=9);
        Probe("stale global clock",v=>v.Meta.ObservationSequence=29);
        Probe("stale timestamp",v=>v.Meta.CapturedAtUtc=DateTimeOffset.UnixEpoch.AddDays(2));
        Probe("wrong slot",v=>Battle(v).ViewerBattleSlot=1);
        Probe("other battle turn",v=>Battle(v).ViewerTurn.CurrentTurn++);
        Probe("other round",v=>{Battle(v).CurrentRound=2;Battle(v).Report.RoundCount=2;});
        Probe("manual control lost",v=>Battle(v).ViewerTurn.ForceAIControl=true,detected:true);
        Probe("not our turn",v=>Battle(v).EmpirePlayingIndex=2);
        Probe("refresh failed",session:c=>c.MarkRefreshFailed());
        Probe("inactive seat",v=>v.Meta.IsAlive=false);
        Probe("different provider round",session:c=>c.CurrentRoundIndex++);
        Probe("different tool",call:t=>t.Name="view_panel");
        Probe("different tool id",call:t=>t.Id="other");
        Probe("different original actor",call:t=>t.ArgumentsJson=arguments.Replace("88","77"));
        Probe("different original battle",call:t=>t.ArgumentsJson=arguments.Replace("99","77"));
        Probe("different original action",call:t=>t.ArgumentsJson=arguments.Replace("move_unit","move_attack"));
        Probe("different destination",call:t=>t.ArgumentsJson=arguments.Replace("\"x\":1","\"x\":2"));
        Probe("string coordinate",call:t=>t.ArgumentsJson=arguments.Replace("\"x\":1","\"x\":\"1\""));
        Probe("duplicate coordinate",call:t=>t.ArgumentsJson=arguments.Replace("\"y\":0","\"y\":0,\"y\":0"));
        Probe("submission from another cell",command:c=>c.Parameters["from"]="1");
        Probe("different command target",command:c=>c.Parameters["target"]="visible:2:target");
        Probe("different command operation",command:c=>c.Parameters["operation"]=TacticalRules.MoveAttack);
        Probe("different receipt",ticket:r=>r.ActionId="other");
        Probe("native order constructed",ticket:r=>r.OrderType="OrderBattleMove");
        Probe("native post status",ticket:r=>r.PostOrderResponse="Invalid");
        Probe("native post code",ticket:r=>r.PostOrderResponseValue=2);
        Probe("observed movement",ticket:r=>r.ObservedBattleMove=new());
        Probe("pending",ticket:r=>r.OutcomeKind=OrderOutcomeKind.PendingOrUnverified);
        Probe("timeout",ticket:r=>r.IsTimeout=true);
        Probe("different valid restriction",ticket:r=>
        {
            var other=Ticket("InvalidPath","0x40");
            r.Message=other.Message;r.EngineFailureFlags=other.EngineFailureFlags;r.ValidationReadings=other.ValidationReadings;
        });
        Probe("different source",ticket:r=>r.ValidationReadings[0].Source="other");
        Probe("wrong mask",ticket:r=>r.ValidationReadings[0].Masks[0].MaskHex="0x40");
        Probe("second failure",ticket:r=>r.EngineFailureFlags.Add("InvalidPath"));
        Probe("second validation",ticket:r=>r.ValidationReadings.Add(r.ValidationReadings[0]));
    }
}
