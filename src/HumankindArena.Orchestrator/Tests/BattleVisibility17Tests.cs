using HumankindArena.Contracts;
using HumankindArena.CliHost;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunBattleVisibility17Tests(Action<string,Action> Run)
    {
        const int viewer=2;
        EmpireCompleteHumanView Sample()
        {
            var v=TacticalView(viewer);
            var b=v.Military.ActiveBattles.Single();
            var t=b.ViewerTurn;
            t.OwnContenderVerified=true;
            t.OwnGroupRole="Attacker";
            b.Report.SimulationBattleState=b.BattleState;
            b.ArenaSize=10;
            t.BattleSightOnly=[3,4,5,6,7,8,9];
            t.BattleSightCapturePoints=[new(){TileIndex=3,Column=3,Row=0,OwnerEmpireIndex=3,
                OwnerGroup="Defender",IsVisibleToViewer=true}];
            t.VisibleCapturePoints.Add(new(){TileIndex=0,Column=0,Row=0,OwnerEmpireIndex=2,
                OwnerGroup="Attacker",IsVisibleToViewer=true});
            BattlefieldVisibility.Project(v);
            return v;
        }
        static bool Safe(EmpireCompleteHumanView v)=>BattleScope.IsSafe(v,[0,1,2]);

        Run("Battle report exploration bounds the visible and detected tile prefixes for exactly one seat",()=>
        {
            HashSet<int> Read(int[] cells,int[] bits,int length,Func<int,bool>? known=null)=>
                BattleCellVisibility.ReadPrefix(viewer,4,12,length,cells,bits,known);
            // Tile 0 is a genuine observation. Tile 1 was already explored in the
            // world. 2 was only explored by E1. 3 is outside the active prefix.
            var explored=Read([0,1,2,3],[4,2,2,4],3,tile=>tile==1);
            var visible=Read([0,1,2,3],[4,6,4,4],4);
            var detected=Read([0,1,2,3],[2,4,4,4],4);
            visible.IntersectWith(explored);
            detected.IntersectWith(visible);
            Assert(visible.SetEquals([0,1]) && detected.SetEquals([1]),"A foreign mask or stale tile survived.");
            Assert(Read([0,0],[2,4],2).Count==0 && Read([0,0],[4,2],2).SetEquals([0]) &&
                Read([0,0],[4,2],2,_=>true).Count==0,"Duplicate rows broadened sight.");
            Assert(Read([],[],0).Count==0 && Read([0],[4],2)==null && Read([0],[],1)==null &&
                Read([0],[4],-1)==null && Read([-1,12],[4,4],2).Count==0 &&
                BattleCellVisibility.ReadPrefix(viewer,6,12,1,[0],[4])==null &&
                BattleCellVisibility.ReadPrefix(viewer,2,12,1,[0],[4])==null &&
                BattleCellVisibility.ReadPrefix(32,1,12,1,[0],[1])==null,
                "Unknown, corrupt, foreign and empty native prefixes were conflated.");
        });

        Run("Tactical capture pins stay separate from strategic tiles, terrain, fortifications and army targeting",()=>
        {
            var v=Sample();var b=v.Military.ActiveBattles.Single();var t=b.ViewerTurn;
            var fog=v.Map.ExploredHexTiles.Single(h=>h.TileIndex==3);
            fog.TerrainType="SecretTerrain";fog.DistrictName="SecretBuilding";
            t.VisibleFortifications.Add(new(){TileIndex=3,EmpireIndex=3,VisibleGroupRole="Defender",HealthRatio=.8f});
            BattlefieldVisibility.Project(v);
            string panel=EnginePanelInspector.InspectPanel(v,"military","battle:99");
            Assert(Safe(v) && t.BattleSightOnly.Count==7 && t.VisibleArenaTiles.SequenceEqual([0,1,2]) &&
                t.VisibleCapturePoints.Single().TileIndex==0 && t.BattleSightCapturePoints.Single().TileIndex==3 &&
                panel.Contains("Capture point (3,0) | Owner group Defender E3 | battlefield sight only") &&
                panel.Contains("Capture point (0,0) | Owner group Attacker E2") && !panel.Contains("Secret") &&
                t.VisibleFortifications.Count==0 && fog.VisibilityState=="ExploredFogged" &&
                FieldIdentity.Visible(v,3)==null && TacticalGuard.LiveCell(v,b,3) &&
                v.Map.VisibleTileCount==3 && v.Map.ExploredHexTiles.Count==4,panel);
            t.BattleSightCapturePoints=null;
            Assert(Safe(v) && EnginePanelInspector.InspectPanel(v,"military","battle:99").Contains("Capture point data unavailable"),
                "An unavailable list was silently displayed as an empty list.");
            t.BattleSightCapturePoints=[];
            Assert(Safe(v) && !EnginePanelInspector.InspectPanel(v,"military","battle:99").Contains("Capture point data unavailable"),
                "A verified empty native list became unavailable.");
        });

        Run("Changing the viewer, active battle or round expires a tactical capture and cursor",()=>
        {
            void Check(Action<BattleCompleteState> change)
            {
                var v=Sample();var b=v.Military.ActiveBattles.Single();var t=b.ViewerTurn;
                change(b);
                Assert(!Safe(v) && !TacticalGuard.LiveCell(v,b,3),"Stale tactical observation was accepted.");
                BattlefieldVisibility.Project(v);
                Assert(t.BattleSightCapturePoints==null && t.BattleSightOnly.Count==0,
                    "An expired participant kept a capture point.");
            }
            Check(b=>b.ViewerTurn.EmpireIndex=3);
            Check(b=>b.ViewerTurn.OwnContenderVerified=null);
            Check(b=>b.ViewerTurn.OwnGroupRole=null);
            Check(b=>b.ViewerTurn.CurrentTurn=-1);
            Check(b=>b.Report.SimulationBattleState="Deployment");
            Check(b=>b.Report.RoundCount++);
            Check(b=>b.IsFinished=true);
            Check(b=>b.Report.Available=false);
            Check(b=>b.BattleGuid=0);
            Check(b=>b.BattleState=b.ViewerTurn.BattleState=b.Report.SimulationBattleState="ResultAcknowledge");
            var v=Sample();var b=v.Military.ActiveBattles.Single();
            b.BattleState=b.ViewerTurn.BattleState=b.Report.SimulationBattleState="ContenderRoundAcknowledge";
            Assert(Safe(v) && !TacticalGuard.LiveCell(v,b,3),"Resolving round granted a command.");
            b.BattleState=b.ViewerTurn.BattleState=b.Report.SimulationBattleState="Deployment";
            b.CurrentRound=b.Report.RoundCount=-1;
            BattlefieldVisibility.Project(v);
            Assert(Safe(v) && b.ViewerTurn.BattleSightCapturePoints.Count==1 &&
                b.BattleUnits.All(u=>u.EmpireIndex==viewer),"Deployment concealed its own objective or disclosed an opponent.");
        });

        Run("Tactical capture coordinates, owners, duplicates and originators are checked at both boundaries",()=>
        {
            void Check(Action<BattleViewerTurnDto,BattleCapturePointDto> change)
            {
                var v=Sample();var b=v.Military.ActiveBattles.Single();var t=b.ViewerTurn;
                change(t,t.BattleSightCapturePoints.Single());
                Assert(!Safe(v),"Malformed capture payload was accepted.");
                BattlefieldVisibility.Project(v);
                Assert(Safe(v) && t.BattleSightCapturePoints.Count==0,"Invalid capture survived the projection.");
            }
            Check((_,p)=>p.OriginatorGuid=1);
            Check((_,p)=>p.OriginatorEmpireIndex=0);
            Check((_,p)=>p.IsVisibleToViewer=false);
            Check((_,p)=>p.Column=4);
            Check((_,p)=>p.Row=1);
            Check((_,p)=>p.TileIndex=p.Column=10);
            Check((_,p)=>p.TileIndex=p.Column=0);
            Check((t,p)=>t.BattleSightCapturePoints.Add(p));
            foreach (int unknown in new[]{0,99})
            {
                var v=Sample();var t=v.Military.ActiveBattles.Single().ViewerTurn;
                var p=t.BattleSightCapturePoints.Single();
                p.OwnerEmpireIndex=unknown;
                Assert(!Safe(v),"Unmet major or minor identity was accepted.");
                BattlefieldVisibility.Project(v);
                Assert(Safe(v) && p.OwnerEmpireIndex==-1 && p.OwnerGroup==null,"Unknown owner still identified.");
            }
            var seat=Sample();var turn=seat.Military.ActiveBattles.Single().ViewerTurn;
            turn.VisibleCapturePoints.Add(turn.BattleSightCapturePoints.Single());
            Assert(!Safe(seat),"Tactical objective was also treated as strategic.");
        });
    }
}
