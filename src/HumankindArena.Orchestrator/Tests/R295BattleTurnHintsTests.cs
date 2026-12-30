using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunR295BattleTurnHints(Action<string,Action> run)
    {
        static EmpireCompleteHumanView Page(string phase="ContenderRound",int playing=1)
        {
            var v=TacticalView(1);
            v.Meta.IsAlive=true;
            v.Meta.BridgeVersion="0.6.20";
            v.Meta.SeatObservationSequence=8;
            v.Meta.CapturedAtUtc=DateTimeOffset.UnixEpoch;
            var b=v.Military.ActiveBattles.Single();
            b.EmpirePlayingIndex=playing;
            b.BattleState=b.ViewerTurn.BattleState=b.Report.SimulationBattleState=phase;
            b.ArenaSize=4;
            b.NativeBattleIndex=null;
            b.ViewerBattleSlot=0;
            b.ViewerTurn.RequireManualBattles=true;
            b.ViewerTurn.OwnContenderVerified=true;
            b.ViewerTurn.OwnGroupRole="Attacker";
            b.BattleUnits[0].OwnBattleUnitGuid=88;
            return v;
        }
        RunR295TacticalMenuTests(run,()=>Page());
        static ToolProcessOutcome NoCursor(EmpireCompleteHumanView v,string selection,int seat=1,int turn=127,string? page=null) =>
            LiveBattleCellPanel.ReadAsync(v,seat,turn,"battle:99:"+selection,page,
                (_,_)=>throw new InvalidOperationException("Unexpected cursor."),default,
                (_,_)=>throw new InvalidOperationException("Unexpected highlights."),
                (_,_)=>throw new InvalidOperationException("Unexpected batch.")).GetAwaiter().GetResult();

        run("R295 battle hints distinguish a finished unit from control of the round",()=>{
            var v=Page(playing:2);
            var b=v.Military.ActiveBattles.Single();
            var actor=b.Report.Units[0].ViewerTurn;
            actor.IsTurnFinished=true;
            actor.IsDeployedAndIdle=false;
            foreach(string key in new[]{"unit:88","unit:88:0:0","unit:88:around"})
            {
                var r=NoCursor(v,key);
                Assert(r.Succeeded==(key!="unit:88:around") && r.AuditedActions.Count==0 &&
                    r.Feedback.Contains("Unit finished this round.") && r.Feedback.Contains("No current unit input") &&
                    !r.Feedback.Contains("another unit") && !r.Feedback.Contains("end the round") &&
                    !TacticalRules.Options(b,1).Contains("end_round"),"Suggested an unavailable command on "+key);
            }
            b.EmpirePlayingIndex=1;
            var active=NoCursor(v,"unit:88:targets");
            Assert(!active.Succeeded && active.Feedback.Contains("reason=unit_finished") &&
                active.Feedback.Contains("another unit or end the round") && TacticalRules.Options(b,1).Contains("end_round"),
                "Lost the owner's end-round option.");
            b.ViewerTurn.ForceAIControl=true;
            Assert(!NoCursor(v,"unit:88").Feedback.Contains("end the round"),"Delegated control gave a manual instruction.");
        });

        run("R295 battle hints retain visible terrain edges without offering strategic orders in a reply",()=>{
            var v=Page();
            var t=v.Military.ActiveBattles.Single().ViewerTurn;
            t.VisibleArenaTiles.Add(3);
            t.VisibleReinforcementEdges=[1,1,3];
            const string key="battle:99:terrain";
            const string closed="Reinforcement orders are unavailable in this reply.";
            foreach(bool high in new[]{false,true})
            {
                string Normal()=>EnginePanelInspector.InspectPanel(v,"military",key,null,null,null,null,high);
                string normal=Normal();
                string reply=EnginePanelInspector.InspectReplyMilitary(v,key,high);
                static string Edges(string text)=>text.Split('\n').Single(x=>x.StartsWith("Visible reinforcement edges: ", StringComparison.Ordinal)).TrimEnd();
                Assert(Edges(normal)=="Visible reinforcement edges: (1,0)" && Edges(reply)==Edges(normal) &&
                    normal.Contains("move_reinforce") && normal.Contains("army_upkeep") && !normal.Contains(closed) &&
                    reply.Contains(closed) && !reply.Contains("move_reinforce") && !reply.Contains("army_upkeep") &&
                    reply.Contains("end_round") && Normal()==normal,"Terrain lost a visible edge, exposed fog or advertised an order.");
            }
            t.VisibleReinforcementEdges=[3];
            string hidden=EnginePanelInspector.InspectReplyMilitary(v,key,true);
            Assert(!hidden.Contains(closed) && !hidden.Contains("Visible reinforcement edges"),"Fog implied a visible edge.");
        });

        run("R295 battle hints stop combat queries while control is away or the game is acknowledging",()=>{
            foreach(bool ack in new[]{false,true})
            {
                var v=Page(ack ? "ContenderRoundAcknowledge" : "ContenderRound",ack ? -1 : 2);
                foreach(string key in new[]{"unit:88:moves","attacks:2,0","unit:88:2:0:approaches","unit:88:2,0:via:1,0"})
                {
                    var r=NoCursor(v,key);
                    Assert(!r.Succeeded && r.ErrorCode=="BattleCellUnavailable" && r.AuditedActions.Count==0 &&
                        r.Feedback.Contains("F332") && r.Feedback.Contains("reason=wrong_phase") &&
                        r.Feedback.Contains("BattleState="+v.Military.ActiveBattles[0].BattleState) &&
                        r.Feedback.Contains("ViewerRole=Attacker") && r.Feedback.Contains("No unit input now.") &&
                        r.Feedback.Contains("No ack is needed.")==ack && r.Feedback.Contains("Another participant is acting.")!=ack &&
                        r.Feedback.Contains("battle:99:roster after control changes") &&
                        r.Feedback.Contains("No preview requested. No order sent."),"Misleading wait hint on "+key);
                }
                Assert(NoCursor(v,"attacks:2:0").Feedback==NoCursor(v,"attacks:3:0").Feedback &&
                    NoCursor(v,"attacks:2:0",page:"2").Feedback.Contains("No unit input now.") &&
                    NoCursor(v,"unit:88:2:0:via:1:0").Feedback==NoCursor(v,"unit:88:3:0:via:1:0").Feedback,
                    "A phase notice distinguished a visible target from fog.");
                var targets=NoCursor(v,"unit:88:targets");
                Assert(targets.Feedback.Contains(ack ? "Unit previews are closed" : "No unit input now."),
                    "Lost the existing acknowledgement path or misread the acting seat.");
            }
        });

        run("R295 battle hints do not assert a wait on incomplete, unrelated or malformed input",()=>{
            foreach(Action<EmpireCompleteHumanView> change in new Action<EmpireCompleteHumanView>[]{
                v=>v.Meta.LoadId="",v=>v.Meta.SeatObservationSequence=null,v=>v.Meta.WorldSeed=1,
                v=>v.UnavailableSections.Add("Military"),v=>v.Military.ActiveBattles.Add(v.Military.ActiveBattles[0]),
                v=>v.Military.ActiveBattles[0].ViewerBattleSlot=null,
                v=>v.Military.ActiveBattles[0].ViewerTurn.OwnContenderVerified=false,
                v=>v.Military.ActiveBattles[0].ViewerTurn.ForceAIControl=true,
                v=>v.Military.ActiveBattles[0].Report.RoundCount=2,
                v=>v.Military.ActiveBattles[0].EmpirePlayingIndex=-1,
                v=>v.Military.ActiveBattles[0].Report.SimulationBattleState="Deployment"})
            {
                var v=Page(playing:2);
                change(v);
                Assert(!NoCursor(v,"unit:88:moves").Feedback.Contains("No unit input now."),"Unbound phase advice.");
            }
            var other=Page(playing:2);
            foreach(var r in new[]{NoCursor(other,"unit:88:moves",seat:2),NoCursor(other,"unit:88:moves",turn:126),
                NoCursor(other,"unit:88:moves",page:"bad"),NoCursor(other,"unit:0:moves"),NoCursor(other,"attacks:99:0"),
                NoCursor(other,"unit:88:2:0:via:1:99"),NoCursor(other,"unit:88:approaches")})
                Assert(!r.Succeeded && r.AuditedActions.Count==0 && !r.Feedback.Contains("No unit input now."),
                    "Invalid selection received phase advice.");
            var own=NoCursor(Page(),"unit:88:3:0:approaches");
            Assert(own.Feedback.Contains("reason=cell_not_visible") && !own.Feedback.Contains("wrong_phase"),
                "A hidden cell was mistaken for a change of control.");
        });

        run("R295 battle hints keep unconfirmed attack pages separate from other candidates",()=>{
            foreach(bool byUnit in new[]{false,true})
            {
                var v=Page();
                var b=v.Military.ActiveBattles.Single();
                for(int tile=4;tile<=11;tile++)
                {
                    v.Map.ExploredHexTiles.Add(new(){TileIndex=tile,Row=0,Column=tile,VisibilityState="LiveVisible"});
                    b.ViewerTurn.VisibleArenaTiles.Add(tile);
                    int owner=byUnit ? 2 : 1;
                    var u=new BattleReportUnitDto{EmpireIndex=owner,TileIndex=tile,Column=tile,Row=0,
                        BattleUnitState="Deployed",IsVisibleToViewer=true,DefinitionName="Example"};
                    if(!byUnit)
                    {
                        u.BattleUnitGuid=(ulong)(85+tile);
                        u.UnitGuid=(ulong)(185+tile);
                        u.CanAttack=true;
                        u.ViewerTurn=new(){IsTurnFinished=false,IsDeployedAndIdle=true};
                    }
                    b.Report.Units.Add(u);
                    b.BattleUnits.Add(new(){EmpireIndex=owner,TileIndex=tile,Column=tile,Row=0,State="Deployed",IsVisibleToViewer=true});
                }
                b.ArenaSize=12;
                v.Map.ExploredTileCount=12;
                v.Map.VisibleTileCount=11;
                int batches=0,singles=0;
                string key=byUnit ? "battle:99:unit:88:targets" : "battle:99:attacks:2:0";
                ToolProcessOutcome Read(string page,Action? change=null)=>LiveBattleCellPanel.ReadAsync(v,1,127,key,page,
                    (q,_)=>{
                        singles++;
                        Assert(byUnit ? q.Unit==88 && q.To==11 : q.Unit==96 && q.To==2,"Wrong second-page selection.");
                        return Task.FromResult<BattleCellResult?>(new(){Selection=q,Action=TacticalRules.Attack,
                            SandboxFrame=332,Succeeded=true});
                    },default,null,(requests,_)=>{
                        batches++;
                        Assert(requests.Count==8 && requests.All(q=>q.Viewer==1 && q.Unit!=96 && q.To!=11),"Off-page read.");
                        change?.Invoke();
                        return Task.FromResult<BattleCellResult?[]?>(new BattleCellResult?[requests.Count]);
                    }).GetAwaiter().GetResult();
                var first=Read("1");
                Assert(!first.Succeeded && first.ErrorCode=="BattleCellUnavailable" && first.AuditedActions.Count==0 &&
                    first.Feedback.Contains("reason=no_usable_cursor") && first.Feedback.Contains("page 1/2") &&
                    first.Feedback.Contains("page=2") && !first.Feedback.Contains("attack_unit") && batches==1 && singles==0,
                    "Unconfirmed page became an action or concealed the next page.");
                var next=Read("2");
                Assert(next.Succeeded && next.Feedback.Contains("attack_unit") && !next.Feedback.Contains("page=3") &&
                    next.AuditedActions.Count==0 && Read("3").ErrorCode=="InvalidPage" && batches==1 && singles==1,
                    "Explicit next page was blocked or prefetched.");
                Assert(!Read("1",()=>v.Meta.SeatObservationSequence++).Feedback.Contains("page=2"),"Stale page offer.");
                var changed=Read("1",()=>{
                    if(byUnit)b.ViewerTurn.VisibleArenaTiles.Remove(11);
                    else b.Report.Units.Last().CanAttack=false;
                });
                Assert(!changed.Feedback.Contains("page=2"),"A lost contact or unavailable actor kept the next page open.");
                var only=Read("1");
                Assert(!only.Succeeded && !only.Feedback.Contains("page=2") && only.Feedback.Contains("reason=no_usable_cursor") &&
                    batches==4 && singles==1,"No later candidates remained.");
            }
        });
    }
}
