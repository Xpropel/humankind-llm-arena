using System.Text.Json;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunBattleHighlights17Tests(Action<string,Action> Run)
    {
        static EmpireCompleteHumanView Frame()
        {
            var v=TacticalView(3);
            v.Meta.IsAlive=true;
            v.Military.ActiveBattles[0].ViewerTurn.OwnContenderVerified=true;
            return v;
        }

        static BattleTargetHighlights Read(BattleCellRequest request)
        {
            var q=JsonSerializer.Deserialize<BattleCellRequest>(JsonSerializer.Serialize(request))!;
            var cursor=new BattleCellResult{Succeeded=true,Selection=q,SandboxFrame=333};
            int center=q.From;
            if (q.To==-1)cursor.Reachable=[1];
            else if (q.To==1)
            {
                cursor.Action=TacticalRules.Move;cursor.Path=[0,1];center=1;
            }
            else if (q.PenultimateTileIndex.HasValue)
            {
                cursor.Action=TacticalRules.MoveAttack;cursor.Path=[0,1,2];center=1;
                cursor.PenultimateTileIndex=q.PenultimateTileIndex;
            }
            else cursor.Action=TacticalRules.Attack;
            return new(){Cursor=cursor,CursorFailureFlags=q.To<0?"CannotTargetYourself":"None",OriginTileIndex=center,Tiles=[2]};
        }
        static ToolProcessOutcome Show(EmpireCompleteHumanView v,string selector,Func<BattleCellRequest,BattleTargetHighlights?> read)=>
            LiveBattleCellPanel.ReadAsync(v,3,v.Meta.Turn,selector,null,
                (_,_)=>throw new Exception("Unexpected ordinary query."),default,
                (q,_)=>Task.FromResult(read(q))).GetAwaiter().GetResult();

        Run("T356 current-cell highlights accept exactly the native self-cursor marker and never mutate the unit",()=>
        {
            var v=Frame();
            var q=TacticalRules.Select(v,99,88,-1,"inspect")!;
            Assert(BattleHighlightChecks.CursorPermitsHighlights(q,0,true,"CannotTargetYourself") &&
                BattleHighlightChecks.CursorPermitsHighlights(q,0,true,"None") &&
                !BattleHighlightChecks.CursorPermitsHighlights(q,1,true,"CannotTargetYourself") &&
                !BattleHighlightChecks.CursorPermitsHighlights(q,0,false,"CannotTargetYourself") &&
                !BattleHighlightChecks.CursorPermitsHighlights(q,0,true,"CannotTargetYourself, Invalid"),
                "The exception must apply only to a read-only cursor at the acting unit.");
            var other=TacticalRules.Select(v,99,88,1,"inspect")!;
            Assert(!BattleHighlightChecks.CursorPermitsHighlights(other,1,true,"CannotTargetYourself"),
                "A destination inherited the origin-only exception.");
            var failed=Show(v,"battle:99:unit:88:around",_=>null);
            Assert(!failed.Succeeded && failed.Feedback.Contains("target list is unknown") &&
                failed.Feedback.Contains("battle:99:unit:88:targets"),failed.Feedback);
            var actor=v.Military.ActiveBattles.Single().Report.Units[0];
            actor.ViewerTurn.IsTurnFinished=true;
            var done=Show(v,"battle:99:unit:88:around",_=>throw new Exception("Finished actor dispatched."));
            Assert(!done.Succeeded && done.Feedback.Contains("finished") && done.Feedback.Contains("roster"),done.Feedback);
            var src=V065Code("src/HumankindLLMBridge/Orders/BattleTargetHighlights.cs");
            Assert(src.Contains("BattleHighlightChecks.CursorPermitsHighlights") &&
                src.Contains("action.ForcedActionFlagsAtPosition==BattleUnitActionFlags.Move") &&
                src.Contains("BattleObservation.Matches(after,contact,row.TargetGuid)"),"Missing native binding or visibility check.");
        });
        Run("Read-only around audit reports verified highlights, failure flags and no orders, never a target ID",()=>
        {
            var options=BattleReadAudit.Options.Parse(["--around","--seat","3","--battle","99","--unit","88"]);
            foreach (var status in new[]{"Verified","NotSelectable","FrameChanged","Unverified"})
            {
                int frames=0;
                Task<EmpireCompleteHumanView?> Capture(CancellationToken _)
                {
                    var v=Frame();
                    v.Meta.SandboxFrame=frames++==0 ? 332 : 334;
                    if(status=="NotSelectable" || status=="FrameChanged" && frames==2)
                        v.Military.ActiveBattles.Single().Report.Units[0].ViewerTurn.IsTurnFinished=true;
                    return Task.FromResult<EmpireCompleteHumanView?>(v);
                }
                using var text=new StringWriter();
                int code=BattleReadAudit.AroundAsync(options,Capture,(q,_)=>{
                    var reply=Read(q);
                    if(status=="Unverified")reply.CursorFailureFlags="CannotTargetYourself, Invalid";
                    return Task.FromResult<BattleTargetHighlights?>(reply);
                },text,default).GetAwaiter().GetResult();
                var doc=JsonSerializer.Deserialize<JsonElement>(text.ToString());
                Assert(doc.GetProperty("status").GetString()==status && (code==0)==(status=="Verified") &&
                    doc.GetProperty("orders").GetInt32()==0 && !text.ToString().Contains("TargetGuid"),text.ToString());
                if(status=="Verified")Assert(doc.GetProperty("highlights").GetInt32()==1 &&
                    doc.GetProperty("cursorFailureFlags").GetString()=="CannotTargetYourself" &&
                    doc.GetProperty("frames")[1].GetInt32()==333,text.ToString());
                else Assert(doc.GetProperty("highlights").ValueKind==JsonValueKind.Null,text.ToString());
            }
            try { BattleReadAudit.Options.Parse(["--seat","3","--battle","99","--around"]);throw new Exception("Missing own actor."); }
            catch (ArgumentException) { }
        });

        Run("Repeated battle prefixes are rejected before any preview without guessing an identity or repairing the input",()=>
        {
            var v=Frame();
            foreach (var selector in new[]{"battle:99:battle:99:unit:88:around","battle:99:Battle:123456:roster",
                "battle:99: unit :88: BATTLE :99:attacks:2:0"})
            {
                var result=Show(v,selector,_=>throw new Exception("Duplicate prefix dispatched."));
                Assert(!result.Succeeded && result.ErrorCode=="InvalidBattleSelector" && result.AuditedActions.Count==0 &&
                    result.Feedback.Contains("exactly one battle:<battleId> prefix") &&
                    result.Feedback.Contains("battle:<battleId>:unit:<battleUnitId>:around") &&
                    !result.Feedback.Contains("123456") && result.Feedback.Contains("No preview requested"),result.Feedback);
            }
        });

        Run("Battle target highlights follow the actual cursor path and return only observed cells",()=>
        {
            var v=Frame();
            foreach (var (selector,origin) in new[]{(":around",0),(":1:0:around",1),(":2:0:around",0),(":2:0:via:1:0:around",1)})
            {
                int reads=0;
                var result=Show(v,"battle:99:unit:88"+selector,q=>{ reads++;return Read(q); });
                Assert(reads==1 && result.Succeeded && result.AuditedActions.Count==0 &&
                    result.Feedback.Contains($"cursor preview from ({origin},0)") &&
                    result.Feedback.Contains("highlighted targets (2,0)") && !result.Feedback.Contains("battle_command") &&
                    !result.Feedback.Contains("TargetGuid"),result.Feedback);
            }
        });

        Run("Battle target highlights require a current acting participant and an own deployed unit",()=>
        {
            foreach (Action<EmpireCompleteHumanView> change in new Action<EmpireCompleteHumanView>[]{
                v=>v.Meta.EmpireIndex=1,v=>v.Meta.IsAlive=false,v=>v.Meta.LoadId="",
                v=>v.Military.ActiveBattles[0].ViewerTurn.OwnContenderVerified=null,
                v=>v.Military.ActiveBattles[0].EmpirePlayingIndex=0,v=>v.Military.ActiveBattles[0].IsFinished=true,
                v=>v.Military.ActiveBattles[0].ViewerTurn.PlayerControlEnabled=false,
                v=>v.Military.ActiveBattles[0].ViewerTurn.ForceAIControl=true,
                v=>v.Military.ActiveBattles[0].BattleState="Deployment",
                v=>v.Military.ActiveBattles[0].Report.Units[0].EmpireIndex=0,
                v=>v.Military.ActiveBattles[0].Report.Units[0].IsUndeployed=true,
                v=>v.Military.ActiveBattles[0].Report.Units[0].ViewerTurn.IsTurnFinished=true,
                v=>v.Military.ActiveBattles[0].Report.Units[0].ViewerTurn.IsDeployedAndIdle=false,
                v=>v.Map.ExploredHexTiles[1].VisibilityState="ExploredFogged"})
            {
                var v=Frame();change(v);
                Assert(!Show(v,"battle:99:unit:88:1:0:around",_=>throw new Exception("Out-of-scope query.")).Succeeded,
                    "Allowed an unbound battle preview.");
            }
            foreach (string bad in new[]{"battle:99:unit:88:3:0:around","battle:99:unit:88:1:around",
                "battle:99:unit:999:around","battle:99:unit:88:2:0:via:3:0:around","battle:99:unit:88:targets:around"})
                Assert(!Show(Frame(),bad,_=>throw new Exception("Malformed preview.")).Succeeded,"Malformed selector reached a player.");
        });

        Run("Battle highlights distinguish valid empty results from query failures and reject hidden, allied, stale and unrelated positions",()=>
        {
            var v=Frame();
            var emptyRes=Show(v,"battle:99:unit:88:1:0:around",q=>{ var a=Read(q); a.Tiles=[]; return a; });
            Assert(emptyRes.Succeeded && emptyRes.Feedback.Contains("Visible highlighted targets: none"),
                $"Zero visible targets (or all-masked) must succeed with an empty highlight list: {emptyRes.Feedback}");
            var failedRes=Show(v,"battle:99:unit:88:1:0:around",_=>null);
            Assert(!failedRes.Succeeded && failedRes.ErrorCode=="BattleCellUnavailable",
                "Query failure must return BattleCellUnavailable.");
            foreach (Action<BattleTargetHighlights> change in new Action<BattleTargetHighlights>[]{
                a=>a.Tiles=null!,a=>a.Tiles=[-1],a=>a.Tiles=[3],a=>a.Tiles=[0],a=>a.Tiles=[1],a=>a.Tiles=[2,2],
                a=>a.Tiles=[2,3],a=>a.OriginTileIndex=0,a=>a.Cursor.Selection.Viewer=1,
                a=>a.Cursor.Selection.Unit=77,a=>a.Cursor.Selection.BattleGuid=42,a=>a.Cursor.Selection.Round++,
                a=>a.Cursor.Selection.Turn++,a=>a.Cursor.Selection.BattleTurn++,a=>a.Cursor.Selection.GameId="old",
                a=>a.Cursor.Selection.LoadId="old",a=>a.Cursor.SandboxFrame=331,a=>a.Cursor.Path=[0,3,1],
                a=>a.Cursor.Succeeded=false,a=>a.Cursor.Forecast=new()})
            {
                var result=Show(v,"battle:99:unit:88:1:0:around",q=>{var a=Read(q);change(a);return a;});
                Assert(!result.Succeeded && !result.Feedback.Contains("(2,0)"),"Unconfirmed highlight returned.");
            }
            foreach (Action<EmpireCompleteHumanView> change in new Action<EmpireCompleteHumanView>[]{
                w=>w.Map.ExploredHexTiles[2].VisibilityState="ExploredFogged",
                w=>w.Military.ActiveBattles[0].Report.Units[1].IsVisibleToViewer=false,
                w=>w.Military.ActiveBattles[0].Report.Units[1].VisibleGroupRole="Attacker",
                w=>w.Military.ActiveBattles[0].BattleUnits[1].IsVisibleToViewer=false})
            {
                var w=Frame();change(w);
                Assert(!Show(w,"battle:99:unit:88:1:0:around",Read).Succeeded,"Unobserved or allied target shown.");
            }
        });

        Run("A battle highlight reads one scoped preview and never posts an action or alternate query",()=>
        {
            var v=Frame();
            var script=new ScriptedObservations();
            var q=TacticalRules.Select(v,99,88,1,"inspect")!;
            script.Add(Read(q));
            using var bridge=new BridgeApiClient(new HttpClient(script){BaseAddress=new Uri("http://test.invalid")});
            bridge.BindLiveMatch(new(){IsInGame=true,PluginVersion=v.Meta.BridgeVersion,GameId=v.Meta.GameId,LoadId=v.Meta.LoadId});
            bridge.BindPlayerTurn(v.Meta.Turn);
            var ctx=new ToolSessionContext(v.Meta.Turn,3,new ArenaMatchConfig(),bridge,null!,null!);
            var result=new InspectionAndMetaToolHandler().ExecuteAsync(ctx,new(){Id="read-only",Name="view_panel"},
                TurnToolCatalog.AllSpecs["view_panel"],new(){{"tab","military"},{"targetId","battle:99:unit:88:1:0:around"}},
                v,default).GetAwaiter().GetResult();
            Assert(result.Succeeded && result.AuditedActions.Count==0 &&
                script.Requests.SequenceEqual(new[]{"POST /api/v1/empires/3/battle-targets"}),result.Feedback);
            q.LoadId="other";
            Assert(bridge.TryBattleTargetsAsync(q,default).GetAwaiter().GetResult()==null && script.Requests.Count==1,
                "Foreign epoch reached the bridge.");
        });
    }
}
