using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunLaterMoveCursor317Tests(Action<string,Action> run)
    {
        const string action="synthetic-refusal", tool="battle_command", code="BattleCursorUnavailable";
        const string bare="ERROR [BattleCursorUnavailable] InvalidPath Engine validation [InvalidPath].";
        const string later="\nNo order sent. Order input F332, cursor result F335. If still acting, refresh battle:99:unit:88:moves.";
        const string prior=" No order sent. F332 move_unit to (1,0) failed the path check. Cause unknown. If still acting, check battle:99:unit:88:moves.";
        static EmpireCompleteHumanView Page(bool after=false)
        {
            var v=TacticalView();
            var m=v.Meta;
            m.IsAlive=true;m.EmpireGuid=77;m.BridgeVersion="0.6.20";m.WorldSeed=null;
            m.SandboxFrame=after?335:332;m.CapturedAtUtc=DateTimeOffset.UnixEpoch.AddSeconds(after?61:60);
            m.SeatObservationSequence=after?13:9;m.ObservationSequence=after?33:29;
            var b=v.Military.ActiveBattles.Single();
            b.ViewerBattleSlot=0;b.ArenaSize=3;b.Report.SimulationBattleState=b.BattleState;
            b.ViewerTurn.RequireManualBattles=true;b.ViewerTurn.OwnGroupRole="Attacker";b.ViewerTurn.OwnContenderVerified=true;
            b.Report.Units[0].ArmyGuid=71;b.Report.Units[0].CanMove=true;
            b.BattleUnits[0].OwnBattleUnitGuid=b.Report.Units[0].BattleUnitGuid;
            foreach(var u in b.BattleUnits)
            {
                u.State="Deployed";
                u.DefinitionName=b.Report.Units.Single(r=>r.TileIndex==u.TileIndex).DefinitionName;
            }
            return v;
        }

        static LlmToolCall Call() => new(){Id=action,Name=tool,
            ArgumentsJson="""{"battleId":"99","battleUnitId":"88","action":"move_unit","x":1,"y":0}"""};
        static GameActionResultDto Refusal() => new()
        {
            ActionId=action,ActionType="battle_tactical",OrderResponse=code,Message="InvalidPath",
            ValidationFrame=335,EngineFailureFlags=["InvalidPath"],
            ValidationReadings=[new(){Source="RequestBattleUnitActionAt.ActionFailureFlags",
                Masks=[new(){EnumType="BattleAttackFailureFlags",MaskHex="0x40",Names=["InvalidPath"]}]}]
        };
        static GameActionCommandDto Command(EmpireCompleteHumanView v) => new()
        {
            ActionId=action,ActionType="battle_tactical",
            Parameters=TacticalRules.Bind(TacticalRules.Select(v,99,88,1,TacticalRules.Move)!,TacticalRules.Move)
        };
        static ToolSessionContext Context(BridgeApiClient bridge) =>
            new(127,1,new(){RequireManualBattles=true,MapDiskSyncMode="Disabled"},bridge,null!,null!);

        foreach (int check in new[]{332,334,335,336})
            run($"LaterMoveCursor317 exact clock at {check} preserves disposition and one refresh",()=>
            {
                var before=Page();var after=Page(true);var ticket=Refusal();ticket.ValidationFrame=check;
                foreach(var v in new[]{before,after})PlayerViewBoundary.Check(v,1,before.Meta.GameId,127);
                var wire=new ScriptedObservations();
                wire.Add(new GameActionBatchResponse{EmpireIndex=1,Turn=127,TotalCommands=1,FailedCount=1,Results=[ticket]});
                wire.Add(after);
                using var bridge=new BridgeApiClient(new HttpClient(wire){BaseAddress=new Uri("http://cursor.invalid/")});
                bridge.BindLiveMatch(new(){GameId=before.Meta.GameId,LoadId=before.Meta.LoadId,IsInGame=true,
                    PluginVersion=before.Meta.BridgeVersion,Turn=127,NumberOfMajorEmpires=4});
                bridge.BindPlayerTurn(127);
                var ctx=Context(bridge);var call=Call();
                var outcome=new SimulationOrderToolHandler().ExecuteAsync(ctx,call,TurnToolCatalog.AllSpecs[tool],
                    TurnToolCatalog.ParseArgumentsToStringMap(tool,call.ArgumentsJson),before,default).GetAwaiter().GetResult();
                string expected=bare+(check==332?prior:check==335?later:"");
                var (sent,result)=outcome.AuditedActions.Single();
                Assert(!outcome.Succeeded && outcome.ErrorCode==code && outcome.Feedback==expected &&
                    result.OrderType=="" && result.PostOrderResponse==null && result.PostOrderResponseValue==null &&
                    result.Message=="InvalidPath" && result.ValidationFrame==check &&
                    OrderAudit.Kind(result)==OrderAudit.Rejected && OrderAudit.VerifiedActions([result])==0 &&
                    sent.Parameters.Count==9 && sent.Parameters["tileIndex"]=="1" &&
                    wire.Requests.SequenceEqual(new[]{"POST /api/v1/empires/1/actions",
                        "GET /api/v1/empires/1/human-view?includeHexes=true&fresh=true"}) &&
                    wire.Replies.Count==0 && !ctx.LastRefreshFailed,"Disposition, request count or prompt changed.");
                if(check==335)
                {
                    ctx.RecordToolOutcomeForRejectionFeedback(tool,"selected",false,code,outcome.Feedback);
                    Assert(ctx.CollectTopUnrecoverableRejections() is [var summary] &&
                        summary.EndsWith(bare,StringComparison.Ordinal),
                        "A dated cursor result leaked into the next turn.");
                }
                var proof=ToolDeliveryProof.Capture(outcome.Feedback,1,127,before,outcome.UpdatedView,tool,call.ArgumentsJson,action:action);
                Assert(proof is {InputFrame:332,ReturnedFrame:335,InputObservation:9,ReturnedObservation:13} &&
                    proof.HasFullBody(expected) && proof.HasFullBody(bare)==(check is 334 or 336) &&
                    SimulationOrderToolHandler.UnsentBattleCursor(sent,result,before,1,127)==(check==332?prior:""),
                    "The earlier selection and later check were treated as one frame.");
            });

        void Probe(string label,Action<EmpireCompleteHumanView>? post=null,Action<EmpireCompleteHumanView>? pre=null,
            Action<GameActionResultDto>? ticket=null,Action<GameActionCommandDto>? command=null,
            Action<LlmToolCall>? call=null,Action<ToolSessionContext>? session=null,string expected="")
        {
            run("LaterMoveCursor317 "+label,()=>
            {
                var v=Page();var b=Page(true);var c=Command(v);var r=Refusal();var t=Call();var ctx=Context(null!);
                pre?.Invoke(v);post?.Invoke(b);ticket?.Invoke(r);command?.Invoke(c);call?.Invoke(t);session?.Invoke(ctx);
                var seen=new SimulationOrderToolHandler.LiveFailureRefresh(b,null,null,null);
                Assert(SimulationOrderToolHandler.LaterMoveCursor(c,r,v,ctx,t,seen)==expected &&
                    SimulationOrderToolHandler.LaterMoveCursor(c,r,v,ctx,t,null)=="" &&
                    SimulationOrderToolHandler.LaterMoveCursor(c,r,v,ctx,t,seen with {EchoSuffix="changed"})=="",
                    "A missing or contradictory observation explained the move: "+label);
            });
        }
        static BattleCompleteState Battle(EmpireCompleteHumanView v) => v.Military.ActiveBattles[0];
        Probe("complete pair",expected:later);
        Probe("acting after ready",session:c=>{c.AfterReady=true;c.ReplyOnlyGuidance=true;},expected:later);
        Probe("selection frame",ticket:t=>t.ValidationFrame=332);
        Probe("later mismatch",ticket:t=>t.ValidationFrame=334);
        Probe("no validation stamp",ticket:t=>t.ValidationFrame=null);
        Probe("no refresh",session:c=>c.MarkRefreshFailed());
        Probe("other seat",v=>v.Meta.EmpireIndex=2);
        Probe("other turn",v=>v.Meta.Turn++);
        Probe("other owner",v=>v.Meta.EmpireGuid++);
        Probe("other load",v=>v.Meta.LoadId="different");
        Probe("earlier global clock",v=>v.Meta.ObservationSequence=28);
        Probe("missing global clock",pre:v=>v.Meta.ObservationSequence=null);
        Probe("local clock repeated",v=>v.Meta.SeatObservationSequence=9);
        Probe("stale time",v=>v.Meta.CapturedAtUtc=DateTimeOffset.UnixEpoch.AddSeconds(60));
        Probe("offset",v=>v.Meta.CapturedAtUtc=v.Meta.CapturedAtUtc.ToOffset(TimeSpan.FromHours(1)));
        Probe("missing data",pre:v=>v.UnavailableSections.Add("Domain9.Military"));
        Probe("unknown version",v=>v.Meta.BridgeVersion="0.6.19");
        Probe("old slot",v=>Battle(v).ViewerBattleSlot=1);
        Probe("native allocation",pre:v=>Battle(v).NativeBattleIndex=1);
        Probe("ambiguous slot",v=>v.Military.ActiveBattles.Add(new(){ViewerBattleSlot=0,BattleGuid=100}));
        Probe("reused battle",v=>v.Military.ActiveBattles.Add(Battle(v)));
        Probe("other contender",v=>Battle(v).EmpirePlayingIndex=2);
        Probe("lost control",v=>Battle(v).ViewerTurn.PlayerControlEnabled=false);
        Probe("automation",pre:v=>Battle(v).ViewerTurn.ForceAIControl=true);
        Probe("new round",v=>{Battle(v).CurrentRound=2;Battle(v).Report.RoundCount=2;});
        Probe("new battle turn",v=>Battle(v).ViewerTurn.CurrentTurn++);
        Probe("unit changed",v=>Battle(v).Report.Units[0].UnitGuid++);
        Probe("army changed",pre:v=>Battle(v).Report.Units[0].ArmyGuid++);
        Probe("unbound physical identity",v=>Battle(v).Report.Units[0].UnitGuid=0);
        Probe("card changed",v=>Battle(v).BattleUnits[0].OwnBattleUnitGuid=77);
        Probe("not actionable",v=>Battle(v).Report.Units[0].CanMove=false);
        Probe("duplicated identity",pre:v=>Battle(v).Report.Units[1].UnitGuid=44);
        Probe("position changed",v=>Battle(v).Report.Units[0].TileIndex=2);
        Probe("target obscured",pre:v=>v.Map.ExploredHexTiles[1].VisibilityState="ExploredFogged");
        Probe("ambiguous arena",v=>Battle(v).ViewerTurn.VisibleArenaTiles.Add(1));
        Probe("battle-only cell",pre:v=>Battle(v).ViewerTurn.BattleSightOnly.Add(0));
        Probe("reported occupant",v=>Battle(v).Report.Units.Add(new(){TileIndex=1}));
        Probe("visible occupant",pre:v=>Battle(v).BattleUnits.Add(new(){TileIndex=1}));
        Probe("world marker",v=>v.Map.ExploredHexTiles[1].VisibleArmyGuid=10);
        Probe("native order",ticket:t=>t.OrderType="OrderBattleMove");
        Probe("native response",ticket:t=>t.PostOrderResponse="Invalid");
        Probe("native value",ticket:t=>t.PostOrderResponseValue=2);
        Probe("observed movement",ticket:t=>t.ObservedBattleMove=new());
        Probe("other action",ticket:t=>t.ActionId="other");
        Probe("pending",ticket:t=>t.OutcomeKind=OrderOutcomeKind.PendingOrUnverified);
        Probe("extra flag",ticket:t=>t.EngineFailureFlags.Add("InvalidPath"));
        Probe("extra reading",ticket:t=>t.ValidationReadings.Add(t.ValidationReadings[0]));
        Probe("extra mask",ticket:t=>t.ValidationReadings[0].Masks.Add(t.ValidationReadings[0].Masks[0]));
        Probe("different source",ticket:t=>t.ValidationReadings[0].Source="Other");
        Probe("mask mismatch",ticket:t=>t.ValidationReadings[0].Masks[0].MaskHex="0x4");
        Probe("wrong operation",command:c=>c.Parameters["operation"]=TacticalRules.Attack);
        Probe("wrong selection",command:c=>c.Parameters["battleUnitGuid"]="089");
        Probe("other call",call:c=>c.Id="other");
        Probe("unbound input",call:c=>c.ArgumentsJson="{}");
        Probe("wrong destination",call:c=>c.ArgumentsJson=c.ArgumentsJson.Replace("\"x\":1","\"x\":2"));
        Probe("duplicate coordinate",call:c=>c.ArgumentsJson=c.ArgumentsJson.Replace("\"x\":1","\"x\":1,\"x\":1"));
        Probe("invalid json",call:c=>c.ArgumentsJson="{");
    }
}
