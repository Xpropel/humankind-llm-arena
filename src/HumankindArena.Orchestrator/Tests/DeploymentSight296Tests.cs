using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void DeploymentSight296Tests(Action<string,Action> run)
    {
        const string prefix="ERROR [BattleCellUnavailable] Battle 99 Deployment F332. SeatObsSeq=12. Selected target (6,0). ";
        const string unknown="Outside currently confirmed battlefield sight (OutOfSight/not LiveVisible). ";
        const string strategic="Strategic map F332 is LiveVisible here. Current battlefield sight is unconfirmed. ";
        const string stop="Do not repeat the same selector until the view changes. No preview requested. No order sent.";
        const string bands="Sight only F332, inclusive x per y (world map or battlefield). Check contacts and moves separately. y0 x0-3";
        const string hint="for your visible deployment area.";

        static EmpireCompleteHumanView Page(bool mapOnly=false)
        {
            var v=TacticalView();
            v.Meta.IsAlive=true;v.Meta.BridgeVersion="0.6.20";v.Meta.WorldSeed=null;
            v.Meta.SeatObservationSequence=12;v.Meta.CapturedAtUtc=DateTimeOffset.UnixEpoch;
            var b=v.Military.ActiveBattles.Single();var t=b.ViewerTurn;
            b.NativeBattleIndex=null;b.ViewerBattleSlot=0;b.ArenaSize=4;
            b.BattleState=t.BattleState=b.Report.SimulationBattleState="Deployment";
            b.CurrentRound=b.Report.RoundCount=-1;
            b.AttackerEmpireIndex=b.Report.AttackerEmpireIndex=2;
            b.DefenderEmpireIndex=b.Report.DefenderEmpireIndex=1;
            t.ViewerRole=t.OwnGroupRole="Defender";t.OwnContenderVerified=true;
            t.RequireManualBattles=true;t.AutoDeploy=false;t.DeploymentReady=false;
            t.ViewerDeploymentTiles=[0,1,3];t.BattleSightOnly=[3];
            b.Report.Units.RemoveAt(1);
            b.Report.Units.Add(new(){EmpireIndex=1,BattleUnitGuid=89,UnitGuid=45,TileIndex=3,Column=3,Row=0,
                BattleUnitState="Deployed",IsVisibleToViewer=true,DefinitionName="test",ViewerTurn=new()});
            b.BattleUnits.Clear();
            if (mapOnly)
            {
                v.Map.ExploredHexTiles.Add(new(){TileIndex=6,Column=6,Row=0,VisibilityState="LiveVisible"});
                v.Map.ExploredTileCount++;v.Map.VisibleTileCount++;
            }
            return v;
        }

        static ToolProcessOutcome Denied(EmpireCompleteHumanView v,string target="battle:99:unit:88:6:0",
            int seat=1,int turn=127)=>LiveBattleCellPanel.ReadAsync(v,seat,turn,target,null,
                (_,_)=>throw new InvalidOperationException("Unconfirmed sight must not request a preview."),
                default).GetAwaiter().GetResult();

        run("R296 deployment sight keeps the selected cell and scope without repeating sight bands",()=>{
            foreach(bool mapOnly in new[]{false,true})
            foreach(int actor in new[]{88,89})
            {
                var v=Page(mapOnly);
                string unit=$"battle:99:unit:{actor}";
                var r=Denied(v,unit+":6:0");
                Assert(!r.Succeeded && r.ErrorCode=="BattleCellUnavailable" && r.AuditedActions.Count==0 &&
                    r.Feedback==prefix+(mapOnly?strategic:unknown)+$"(reason=cell_not_visible) Check {unit} {hint} "+
                    "Inspect a listed cell for a move or swap. Sight alone does not confirm placement. "+stop,
                    "Wrong scope, actor, clock or deployment advice.");
                var second=Denied(v,unit+":7,0");
                Assert(!second.Succeeded && second.Feedback.Contains("Selected target (7,0). "+unknown) &&
                    !second.Feedback.Contains("(6,0)") && !second.Feedback.Contains("y0 x"),
                    "One refusal was reused for another requested cell.");
            }
        });
        run("R296 deployment sight leads to a single area read and preserves separate move and swap checks",()=>{
            var v=Page();int reads=0;
            const string key="battle:99:unit:88";
            Assert(Denied(v).Feedback.Contains("Check "+key+" "+hint),"Missing unit-only selector.");
            ToolProcessOutcome Read(string suffix)=>LiveBattleCellPanel.ReadAsync(v,1,127,key+suffix,null,(q,_)=>{
                reads++;
                Assert(q.BattleGuid==99 && q.Unit==88 && q.From==0 && q.Viewer==1 && q.Phase=="Deployment",
                    "Different placement actor or phase.");
                var result=new BattleCellResult{Selection=q,Succeeded=true,SandboxFrame=332};
                if(q.To==-1)result.Reachable=[1,3];
                else if(q.To==1){result.Action=TacticalRules.Move;result.Path=[0,1];}
                else if(q.To==3)result.Action=TacticalRules.Swap;
                else throw new InvalidOperationException("Unexpected cursor destination.");
                return Task.FromResult<BattleCellResult?>(result);
            },default).GetAwaiter().GetResult();
            var area=Read("");
            Assert(reads==1 && area.Succeeded && area.AuditedActions.Count==0 &&
                area.Feedback.Contains("Visible deployment area.") && area.Feedback.Contains("(1,0) (3,0)") &&
                !area.Feedback.Contains("battle_command(") && TacticalRules.Select(v,99,88,2,TacticalRules.Move)==null,
                "A sight band became permission to place a unit.");
            var move=Read(":1:0");var swap=Read(":3:0");
            Assert(reads==3 && move.Succeeded && swap.Succeeded && move.AuditedActions.Count==0 && swap.AuditedActions.Count==0 &&
                move.Feedback.Contains("the engine offers "+TacticalRules.Move) &&
                swap.Feedback.Contains("the engine offers "+TacticalRules.Swap) &&
                swap.Feedback.Contains("Battle-only sight") && v.Map.ExploredHexTiles[3].VisibilityState=="ExploredFogged",
                "A valid preview was blocked or upgraded strategic visibility.");
        });
        run("R296 deployment sight preserves legacy fallback and requires current own placement evidence",()=>{
            var old=Page();old.Meta.BridgeVersion="0.6.17";
            Assert(Denied(old).Feedback==prefix+unknown+
                "(reason=cell_not_visible) Check battle:99:unit:88 for move candidates. "+stop+"\n"+bands,
                "Previous protocol feedback changed.");
            for(int i=0;i<14;i++)
            {
                var v=Page();var b=v.Military.ActiveBattles[0];var u=b.Report.Units[0];
                switch(i)
                {
                    case 0:v.Meta.SeatObservationSequence=null;break;
                    case 1:v.Meta.CapturedAtUtc=default;break;
                    case 2:b.ViewerBattleSlot=1;break;
                    case 3:b.Report.Warnings.Add(BattleReportReadings.PartialRoster);break;
                    case 4:b.ViewerTurn.AutoDeploy=true;break;
                    case 5:b.ViewerTurn.ViewerDeploymentTiles=null;break;
                    case 6:b.ViewerTurn.ViewerDeploymentTiles=[];break;
                    case 7:u.Column=1;break;
                    case 8:u.UnitGuid=0;break;
                    case 9:b.Report.Units[1].UnitGuid=u.UnitGuid;break;
                    case 10:v.Map.ExploredHexTiles[0].VisibilityState="ExploredFogged";break;
                    case 11:b.ViewerTurn.OwnContenderVerified=false;break;
                    case 12:b.ViewerTurn.DeploymentReady=true;break;
                    case 13:u.EmpireIndex=2;break;
                }
                Assert(!Denied(v).Feedback.Contains(hint),"Unbound placement advice "+i);
            }
            Assert(!Denied(Page(),seat:2).Feedback.Contains(hint) && !Denied(Page(),turn:128).Feedback.Contains(hint),
                "Placement suggestion crossed seat or turn.");
        });
        run("R296 deployment sight leaves via and combat refusals on their original paths",()=>{
            var v=Page();var b=v.Military.ActiveBattles[0];
            var via=Denied(v,"battle:99:unit:88:1:0:via:6:0");
            Assert(via.Feedback.Contains("Selected approach (6,0).") && !via.Feedback.Contains(hint) &&
                via.Feedback.EndsWith(bands,StringComparison.Ordinal),"A via selection became a placement read.");
            b.BattleState=b.ViewerTurn.BattleState=b.Report.SimulationBattleState="ContenderRound";
            b.CurrentRound=b.Report.RoundCount=1;
            var combat=Denied(v);
            Assert(!combat.Succeeded && combat.Feedback.Contains("An earlier preview, including deployment,") &&
                combat.Feedback.Contains("Check battle:99:unit:88 for move candidates. "+stop+"\n"+bands) &&
                !combat.Feedback.Contains(hint),"Combat sight recovery changed.");
        });
    }
}
