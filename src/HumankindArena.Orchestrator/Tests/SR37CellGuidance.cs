using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunSR37CellGuidance(Action<string,Action> run)
    {
        RunR295BattleTurnHints(run);
        static EmpireCompleteHumanView Fresh()
        {
            var v=TacticalView(2);v.Meta.IsAlive=true;v.Meta.BridgeVersion=ArenaRelease.Current;
            var b=v.Military.ActiveBattles.Single();
            b.ViewerTurn.OwnContenderVerified=true;b.ViewerTurn.OwnGroupRole="Attacker";
            b.ArenaSize=11;b.Report.SimulationBattleState=b.BattleState;
            b.ViewerTurn.VisibleArenaTiles.Add(3);
            b.ViewerTurn.BattleSightOnly=[4,5,7,12];
            return v;
        }
        static ToolProcessOutcome Read(EmpireCompleteHumanView v,string target,int seat=2,int turn=127)=>
            LiveBattleCellPanel.ReadAsync(v,seat,turn,"battle:99:"+target,null,
                (_,_)=>throw new Exception("No native cursor expected"),default,
                (_,_)=>throw new Exception("No highlight expected")).GetAwaiter().GetResult();
        run("R293 sight separates the world map from target detection on both terrain pages",()=>{
            var v=Fresh();
            foreach (string id in new[]{"battle:99","battle:99:terrain"})
            {
                string page=HumankindArena.CliHost.EnginePanelInspector.InspectPanel(v,"military",id);
                Assert(page.Contains("World map terrain only.") && page.Contains("Unit detection") &&
                    !page.Contains("3/Plain"),"Missing terrain scope or exposed fog on "+id);
            }
        });
        run("R293 sight keeps a failed selection separate from a verified contact",()=>{
            var v=Fresh();
            v.Military.ActiveBattles.Single().BattleUnits.Add(
                new(){EmpireIndex=3,TileIndex=1,Column=1,Row=0,IsVisibleToViewer=true});
            var r=Read(v,"unit:88:1:0");
            Assert(!r.Succeeded && r.AuditedActions.Count==0 && r.Feedback.Contains("selection_unconfirmed") &&
                !r.Feedback.Contains("This cell is in sight") && !r.Feedback.Contains("occupied") &&
                r.Feedback.Contains("battle:99:targets") && r.Feedback.Contains("No order sent."),r.Feedback);
        });
        run("SR37 cursor rejection preserves a current acting window and never guesses occupancy",()=>{
            var v=Fresh();var b=v.Military.ActiveBattles.Single();
            b.BattleUnits.Add(new(){EmpireIndex=3,TileIndex=1,Column=1,Row=0,IsVisibleToViewer=true});
            foreach(string selector in new[]{"unit:88:1:0","unit:88:1,0","unit:88:1:0:approaches","unit:88:1:0:via:2:0"}){
                var r=Read(v,selector);
                Assert(!r.Succeeded && r.ErrorCode=="BattleCellUnavailable" && r.AuditedActions.Count==0 &&
                    r.Feedback.Contains("reason=selection_unconfirmed") && r.Feedback.Contains("Your side has input.") &&
                    r.Feedback.Contains("(1,0)") && r.Feedback.Contains("F332") && r.Feedback.Contains("No order sent.") &&
                    !r.Feedback.Contains("wrong_phase") && !r.Feedback.Contains("occupied") && !r.Feedback.Contains("attackerId") &&
                    !r.Feedback.Contains("Plain"),selector+" "+r.Feedback);
            }
            var around=Read(v,"unit:88:1:0:around");
            Assert(!around.Succeeded && !around.Feedback.Contains("wrong_phase"),around.Feedback);
            Assert(Read(v,"attacks:1:0").Feedback.Contains("reason=no_visible_contact"),"drafted a target");
        });
        run("SR37 round acknowledgement closes both single cells and unit targets for the same observation",()=>{
            var v=Fresh();var b=v.Military.ActiveBattles.Single();
            v.Meta.SeatObservationSequence=4;
            v.Meta.CapturedAtUtc=DateTime.UtcNow;
            b.BattleState=b.Report.SimulationBattleState=b.ViewerTurn.BattleState=BattlePhase.StateContenderRoundAcknowledge;
            foreach(var q in new[]{"unit:88:targets","unit:88:1:0","unit:88:1,0"}){
                var r=Read(v,q);
                Assert(!r.Succeeded && r.ErrorCode=="BattleCellUnavailable" && r.Feedback.Contains("reason=wrong_phase") &&
                    r.Feedback.Contains("BattleState=ContenderRoundAcknowledge") && r.Feedback.Contains("battle:99:roster") &&
                    r.Feedback.Contains("Unit previews are closed") && r.Feedback.Contains("No order sent."),"unbound acknowledgement");
            }
            bool Advice(string q,int seat=2,int turn=127)=>BattleCellGuidance.RoundAcknowledgement(v,seat,turn,("battle:99:"+q).Split(':'))!=null;
            Assert(!Advice("unit:0:targets") && !Advice("unit:10000:targets") && !Advice("unit:88:0:999999") &&
                !Advice("unit:88:targets",1) && !Advice("unit:88:targets",turn:126) && !Advice("unit:88:moves"),"leaked selector");
            b.ViewerTurn.OwnContenderVerified=false;
            Assert(!Advice("unit:88:targets"),"missing contender");
            b.ViewerTurn.OwnContenderVerified=true;
            b.Report.SimulationBattleState=BattlePhase.StateContenderRound;
            Assert(!Advice("unit:88:targets"),"cross-phase report");
            b.Report.SimulationBattleState=b.BattleState;
            v.Military.ActiveBattles.Add(b);
            Assert(!Advice("unit:88:targets"),"duplicate battle");
        });
        run("SR37 cursor rejection distinguishes inactive rounds from incomplete or invalid selections",()=>{
            var v=Fresh();var b=v.Military.ActiveBattles.Single();
            string Unit(string selector)=>Read(v,selector).Feedback;
            Assert(!Unit("unit:100:2:0").Contains("wrong_phase") && !Unit("unit:100:targets").Contains("wrong_phase") &&
                !Unit("unit:88:50:0").Contains("wrong_phase"),"active round mislabeled");
            b.EmpirePlayingIndex=3;
            Assert(Unit("unit:88:targets").Contains("reason=wrong_phase") &&
                Unit("unit:88:1:0:around").Contains("reason=wrong_phase"),"missed opposing round");
            b.ViewerTurn.OwnContenderVerified=false;
            Assert(!Unit("unit:88:targets").Contains("wrong_phase") &&
                !Unit("unit:88:1:0").Contains("Your side has input."),"role unknown");
            v=Fresh();v.Meta.LoadId="";
            Assert(!Unit("unit:0:targets").Contains("wrong_phase"),"missing load");
            v=Fresh();v.UnavailableSections.Add("Battle");
            Assert(!Unit("unit:0:targets").Contains("wrong_phase"),"incomplete battle");
            Assert(!Read(v,"unit:88:1:0",1).Feedback.Contains("Your side has input."),"seat switched");
        });
        run("SR37-12 a fogged or unobserved target never means a wrong phase during an active tactical input",()=>
        {
            var v=Fresh();
            foreach(var target in new[]{"unit:88:3:0","unit:88:3,0","unit:88:3,0:around","unit:88:3:0:approaches",
                "unit:88:3:0:via:1:0","unit:88:2:0:via:3:0","unit:88:6:0","attacks:3:0"})
            {
                var r=Read(v,target);
                Assert(!r.Succeeded && r.ErrorCode=="BattleCellUnavailable" && r.AuditedActions.Count==0 &&
                    r.Feedback.Contains("reason=cell_not_visible") && !r.Feedback.Contains("reason=wrong_phase") &&
                    r.Feedback.Contains("No order sent") && r.Feedback.Contains("F332") &&
                    r.Feedback.Contains("y0 x0-2,4-5,7") && r.Feedback.Contains("y1 x0") &&
                    !r.Feedback.Contains("x0-7") && !r.Feedback.Contains("Plain"),target+" "+r.Feedback);
            }
            var miss=Read(v,"attacks:1:0");
            Assert(miss.Feedback.Contains("reason=no_visible_contact") && !miss.Feedback.Contains("wrong_phase"),miss.Feedback);
            Assert(Read(v,"unit:88:2:0:via:3:0").Feedback.Contains("approach") &&
                !Read(v,"unit:88:3:0").Feedback.Contains("battle_command("),"Wrong selector or action.");
        });
        run("SR37-12 strategic LiveVisible can coexist with missing battlefield sight",()=>
        {
            var v=Fresh();
            v.Map.ExploredHexTiles.Add(new(){TileIndex=6,Column=6,Row=0,VisibilityState="LiveVisible"});
            v.Map.ExploredTileCount++;v.Map.VisibleTileCount++;
            var r=Read(v,"unit:88:6:0");
            Assert(!r.Succeeded && r.AuditedActions.Count==0 && r.Feedback.Contains("Strategic map F332 is LiveVisible") &&
                r.Feedback.Contains("battlefield sight is unconfirmed") && !r.Feedback.Contains("not LiveVisible") &&
                r.Feedback.Contains("reason=cell_not_visible") && r.Feedback.Contains("No preview requested."),r.Feedback);
            string command=TacticalRules.SelectionProblem(v,99,88,6,TacticalRules.Move);
            Assert(command.Contains("Strategic map F332 is LiveVisible") && command.Contains("never substitute another target automatically"),command);
            v.Map.ExploredHexTiles.Last().VisibilityState="Detected";
            Assert(!Read(v,"unit:88:6:0").Feedback.Contains("is LiveVisible"),"Detected mistaken for strategic sight.");
            v.Map.ExploredHexTiles.Last().VisibilityState="LiveVisible";
            v.Map.ExploredHexTiles.Add(v.Map.ExploredHexTiles.Last());
            Assert(!Read(v,"unit:88:6:0").Feedback.Contains("is LiveVisible"),"Duplicated grid row.");
        });
        run("SR37-12 battle-only sight never upgrades a strategic observation",()=>
        {
            var v=Fresh();var b=v.Military.ActiveBattles.Single();
            v.Map.ExploredHexTiles.Add(new(){Column=4,Row=0,TileIndex=4,VisibilityState="Detected"});
            var s=TacticalRules.SightScope(v,b,4);
            Assert(s.Contains("Battle-only sight at F332") && s.Contains("no strategic map visibility") &&
                TacticalRules.LiveCell(v,b,4) && FieldIdentity.Visible(v,4)==null && v.Map.ExploredHexTiles.Last().VisibilityState=="Detected",s);
            b.ViewerTurn.OwnContenderVerified=false;
            Assert(TacticalRules.SightScope(v,b,4)=="","Outside own report.");
        });
        run("SR37-12 tactical rejection labels must agree with each native failure bit",()=>
        {
            var v=Fresh();
            var q=TacticalRules.Select(v,99,88,2,"inspect");
            Assert(q!=null,"Selection required.");
            string Why(string hex,params string[] reasons)=>TacticalRules.ExplainRestriction(v,q,new(){
                Selection=q,SandboxFrame=332,ActorRestriction=string.Join(", ",reasons),
                ActionFailureMask=new(){EnumType="BattleAttackFailureFlags",MaskHex=hex,Names=reasons}});
            Assert(Why("0x40","InvalidPath").Contains("No valid tactical path") &&
                Why("0x100000","OutOfRoundMovement").Contains("remaining tactical movement") &&
                Why("0x100040","InvalidPath","OutOfRoundMovement").Contains("InvalidPath"),"Correct native flags lost.");
            Assert(Why("0x8","InvalidPath")=="" && Why("0x4","OutOfRoundMovement")=="" &&
                Why("0x100040","InvalidPath")=="" && Why("0x40","InvalidPath","OutOfRoundMovement")=="" &&
                Why("0x40","Invented")=="" && Why("0x80000040","InvalidPath")=="" &&
                Why("0x40","InvalidPath","InvalidPath")=="","Mismatched labels were displayed as engine reasons.");
        });
        run("SR37-12 cursor reasons keep observed unit allowance separate from hidden costs",()=>
        {
            var v=Fresh();var b=v.Military.ActiveBattles.Single();var u=b.Report.Units.Single(x=>x.EmpireIndex==2);
            u.ViewerTurn.MovementRatio=1f;u.ViewerTurn.LandSpeed=6;
            var from=v.Map.ExploredHexTiles[0];var target=v.Map.ExploredHexTiles[2];
            from.Elevation=7;target.Elevation=5;target.DistrictName="Extension_Base_Luxury";
            from.Neighbors.Add(new(){TileIndex=2,Column=2,Row=0});target.Neighbors.Add(new(){TileIndex=0,Column=0,Row=0});
            b.VisibleTileTerrainTags=[new(){TileIndex=2,RawTileTypeFlags=12,Tags=["Forest","City"]}];
            b.ViewerTurn.VisibleFortifications=[new(){TileIndex=2,EmpireIndex=3,HealthRatio=1f,VisibleGroupRole="Defender"}];
            var q=TacticalRules.Select(v,99,88,2,"inspect");
            var a=new BattleCellResult{Selection=q,SandboxFrame=332,ActorRestriction="OutOfRoundMovement",
                ActionFailureMask=new(){EnumType="BattleAttackFailureFlags",MaskHex="0x100000",Names=["OutOfRoundMovement"]}};
            string Show()=>BattleRestrictionDetail.Explain(v,q,a);
            string known=Show();
            Assert(known.Contains("MovementRatio=1") && known.Contains("LandSpeed=6") && known.Contains("adjacent") &&
                known.Contains("7 -> 5") && known.Contains("Forest/City") && known.Contains("visible fortification") &&
                known.Contains("exact cost and cause are unknown") && !known.Contains("MP=6") && !known.Contains("nearest"),known);
            target.DistrictName="";Assert(!Show().Contains("visible fortification"),"No visible district.");
            target.DistrictName="Extension_Base_Luxury";
            b.VisibleTileTerrainTags[0].Tags=["FAKE"];
            Assert(!Show().Contains("FAKE") && !Show().Contains("Forest"),"Contradictory terrain tags.");
            target.Neighbors.Clear();Assert(!Show().Contains("adjacent"),"One-sided adjacency.");
            target.Neighbors.Add(new(){TileIndex=0,Column=0,Row=0});target.VisibilityState="Detected";
            b.ViewerTurn.VisibleArenaTiles.Remove(2);b.ViewerTurn.BattleSightOnly.Add(2);
            Assert(!Show().Contains("adjacent") && !Show().Contains("elevation") && !Show().Contains("fortification"),
                "Battle-only sight cannot disclose world data.");
            u.ViewerTurn.MovementRatio=float.NaN;u.ViewerTurn.LandSpeed=-1;
            Assert(!Show().Contains("MovementRatio=") && !Show().Contains("LandSpeed="),"Invalid unit telemetry.");
            a.ActionFailureMask.MaskHex="0x4";Assert(Show()=="","A stale reason escaped.");
        });
        run("SR37-12 cursor data from another frame does not borrow current unit stats",()=>
        {
            var v=Fresh();var b=v.Military.ActiveBattles.Single();
            b.Report.Units[0].ViewerTurn.MovementRatio=1;
            var q=TacticalRules.Select(v,99,88,2,"inspect");
            var a=new BattleCellResult{Selection=q,SandboxFrame=333,ActorRestriction="InvalidPath",
                ActionFailureMask=new(){EnumType="BattleAttackFailureFlags",MaskHex="0x40",Names=["InvalidPath"]}};
            string shown=BattleRestrictionDetail.Explain(v,q,a);
            Assert(shown.Contains("F332") && shown.Contains("cursor F333") && !shown.Contains("MovementRatio="),shown);
            a.SandboxFrame=332;b.Report.Units.Add(b.Report.Units[0]);
            Assert(!BattleRestrictionDetail.Explain(v,q,a).Contains("MovementRatio="),"Duplicated actor.");
        });
        run("SR37-12 tactical visible cells require the current player, phase, report and actor",()=>
        {
            static void Withhold(EmpireCompleteHumanView v,int seat=2,int turn=127)
            {
                var r=Read(v,"unit:88:3:0",seat,turn);
                Assert(!r.Succeeded && !r.Feedback.Contains("reason=cell_not_visible") &&
                    !r.Feedback.Contains("y0 x") && r.AuditedActions.Count==0,r.Feedback);
            }
            Withhold(Fresh(),3);Withhold(Fresh(),2,126);
            foreach(var mutate in new Action<BattleCompleteState>[]{
                b=>b.ViewerTurn.EmpireIndex=1,b=>b.EmpirePlayingIndex=1,b=>b.ViewerTurn.OwnContenderVerified=false,
                b=>b.Report.RoundCount=2,b=>b.Report.SimulationBattleState="Deployment",b=>b.IsFinished=true,
                b=>b.Report.Units[0].ViewerTurn.IsTurnFinished=true,b=>b.Report.Units[0].IsVisibleToViewer=false,
                b=>b.Report.Units[0].EmpireIndex=1,b=>b.Report.Units.Add(b.Report.Units[0])})
            {
                var v=Fresh();mutate(v.Military.ActiveBattles.Single());Withhold(v);
            }
            var changed=Fresh();changed.Map.HexTilesIncluded=false;Withhold(changed);
            changed=Fresh();changed.Meta.LoadId="";Withhold(changed);
        });
        run("SR37-12 visibility-only hints on a unit preview distinguish battle sight from a reachable cell",()=>
        {
            var v=Fresh();
            var seen=0;
            var r=LiveBattleCellPanel.ReadAsync(v,2,127,"battle:99:unit:88",null,
                (q,_)=>{seen++;return Task.FromResult<BattleCellResult?>(new(){Succeeded=true,Selection=q,SandboxFrame=332,Reachable=[1]});},
                default).GetAwaiter().GetResult();
            Assert(r.Succeeded && seen==1 && r.Feedback.Contains("y0 x0-2,4-5,7") &&
                r.Feedback.Contains("Sight only") && r.Feedback.Contains("world map or battlefield") &&
                r.Feedback.Contains("Visible reachable cells per engine cursor.") &&
                r.Feedback.Contains("(1,0)") && !r.Feedback.Contains("(4,0)"),r.Feedback);
        });
    }
}
