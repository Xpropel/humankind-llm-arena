using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunPreviewOwner17Tests(Action<string,Action> Run)
    {
        static (EmpireCompleteHumanView View,BattlePreviewRequestDto Request,BattlePreviewDto Preview) Sample(int seat)
        {
            var v=FieldView(seat);
            var p=new BattlePreviewDto
            {
                ViewerEmpireIndex=seat,AttackerEmpireIndex=seat,AttackerArmyGuid=33,AttackerTileIndex=0,AttackerPositionTileIndex=0,
                Turn=v.Meta.Turn,LoadId=v.Meta.LoadId,GameId=v.Meta.GameId,ResultFrame=v.Meta.SandboxFrame,
                DefenderEmpireIndex=(seat+1)%4,DefenderGuid=500,DefenderKind="Army",BattleTileIndex=2,
                Succeeded=true,IsValid=true,EngineValid=true,IsFinished=false,RequestStatus="Completed",
                Attacker=new(){EmpireIndex=seat},Defender=new(){EmpireIndex=(seat+1)%4},
                CapturePoints={new(){TileIndex=1,Column=1,Row=0,OwnerEmpireIndex=seat,IsVisibleToViewer=true}}
            };
            var q=new BattlePreviewRequestDto {ArmyGuid=33,TargetArmyGuid=500,ExpectedTurn=v.Meta.Turn,
                ExpectedGameId=v.Meta.GameId,ExpectedLoadId=v.Meta.LoadId};
            return (v,q,p);
        }

        Run("Preview capture points preserve known owners and reject unknown or forged contacts for each seat",()=>
        {
            for (int seat=0;seat<4;seat++)
            {
                var (v,q,p)=Sample(seat);
                var cp=p.CapturePoints.Single();
                bool Accepted()=>PlayerViewBoundary.VisibleBattlePreview(v,q,p);
                Assert(Accepted(),"Own capture owner lost.");
                cp.OwnerEmpireIndex=(seat+1)%4;
                Assert(Accepted(),"Known major filtered.");
                cp.OwnerEmpireIndex=(seat+2)%4;
                Assert(!Accepted(),"Unmet major exposed.");
                cp.OwnerEmpireIndex=8;
                Assert(!Accepted(),"Unknown minor exposed.");
                v.Diplomacy.KnownMinorFactions.Add(new(){MinorEmpireIndex=8});
                Assert(Accepted(),"Known minor filtered.");
                v.Diplomacy.KnownMinorFactions.Add(new(){MinorEmpireIndex=8});
                Assert(!Accepted(),"Ambiguous minor accepted.");
                cp.OwnerEmpireIndex=-1;
                Assert(Accepted(),"Unknown owner discarded a visible capture point.");
                cp.OwnerEmpireIndex=-2;
                Assert(!Accepted(),"Unexpected sentinel accepted.");
            }
        });

        Run("Visible preview cells need real coordinates and no originator handle",()=>
        {
            var (v,q,p)=Sample(0);
            var cp=p.CapturePoints.Single();
            bool Accepted()=>PlayerViewBoundary.VisibleBattlePreview(v,q,p);
            cp.TileIndex=cp.Column=0;
            Assert(Accepted(),"Valid corner dropped.");
            cp.OriginatorGuid=8;cp.OriginatorEmpireIndex=0;
            Assert(!Accepted(),"Internal handle passed on a self-labelled row.");
            cp.OriginatorGuid=null;cp.OriginatorEmpireIndex=2;
            Assert(!Accepted(),"Another seat exposed as originator.");
            cp.OriginatorEmpireIndex=null;
            cp.Column=cp.Row=-1;
            Assert(!Accepted(),"Missing coordinates accepted.");
            cp.Column=v.Meta.WorldWidth;cp.Row=0;
            Assert(!Accepted(),"Out-of-bounds coordinate aliased the corner.");
            cp.TileIndex=cp.Column=3;
            Assert(!Accepted(),"Fogged capture point accepted.");
            var bridge=V065Code("src/HumankindLLMBridge/Orders/BattlePreviewOrders.cs");
            int start=bridge.IndexOf("private static bool TryPreviewCell(",StringComparison.Ordinal);
            int check=bridge.IndexOf("position.IsWorldPositionValid()",start,StringComparison.Ordinal);
            int conversion=bridge.IndexOf("position.ToTileIndex()",start,StringComparison.Ordinal);
            Assert(check>start && conversion>check && bridge.Contains("TryPreviewCell(worldSnap,point.Position") &&
                bridge.Contains("TryPreviewCell(worldSnap,battleArea[i]") &&
                bridge.Contains("x!=position.Column || y!=position.Row"),"Unchecked game coordinates.");
        });

        Run("Battle preview references use only their allocated slot and ambiguous selectors never echo raw handles",()=>
        {
            var bridge=V065Code("src/HumankindLLMBridge/Orders/BattlePreviewOrders.cs");
            int begin=bridge.IndexOf("private static bool TryResolveArmyInfo(",StringComparison.Ordinal);
            int end=bridge.IndexOf("private static BattlePreviewDto Fail(",begin,StringComparison.Ordinal);
            string pool=bridge[begin..end];
            Assert(pool.Contains("armyInfoIndex>=presentation.ArmyInfoCount") &&
                pool.Contains("presentation.ArmyInfos[armyInfoIndex]") && pool.Contains("direct.PoolAllocationIndex!=armyInfoIndex") &&
                !pool.Contains("for (") && !pool.Contains("foreach"),"Stale slots could supply reinforcements.");
            int start=bridge.IndexOf("if (foreignArmy!=null && TryFindDistrictAtTile",StringComparison.Ordinal);
            string ambiguity=bridge[start..bridge.IndexOf("if (foreignArmy != null)",start,StringComparison.Ordinal)];
            Assert(ambiguity.Contains("return RejectAmbiguousTarget(presentation,foreignArmy,occupied,tileIndex,out reason,out message);") &&
                !ambiguity.Contains("targetArmyId={") && !ambiguity.Contains("targetDistrictId={"),"Unchecked refusal branch.");
            ambiguity=V065Code("src/HumankindLLMBridge/Orders/BattlePreviewAmbiguity.cs");
            Assert(ambiguity.Contains("private static bool RejectAmbiguousTarget(") &&
                ambiguity.Contains("seen.VisibleDistrictGuid") && ambiguity.Contains("seen.VisibleArmyGuid") &&
                ambiguity.Contains("PreviewVisibility.MatchesArmy") && !ambiguity.Contains("targetArmyId={") &&
                !ambiguity.Contains("targetDistrictId={"),"Raw identities echoed into an early refusal.");
        });

        Run("Ambiguous reserve rows preserve other own queues and cannot claim an empty complete roster",()=>
        {
            var v=TacticalView();
            var b=v.Military.ActiveBattles.Single();
            foreach (ulong id in new ulong[]{101,102,103})
                b.Report.Units.Add(new(){BattleUnitGuid=id,UnitGuid=id+100,EmpireIndex=1,IsVisibleToViewer=true,
                    IsUndeployed=true,BattleUnitState="Reserve",ViewerTurn=new()});
            var t=b.ViewerTurn;
            t.OwnReserveQueuesComplete=true;
            Assert(!ReserveQueueChecks.Valid(b,1),"Missing queues reported as empty.");
            t.OwnReserves.Add(new(){Units={101,101}});
            t.OwnReserves.Add(new(){Units={102,103},Reorderable={102}});
            BattlefieldVisibility.Project(v);
            Assert(t.OwnReserveQueuesComplete==false && t.OwnReserves.Count==1 &&
                t.OwnReserves[0].Units.SequenceEqual(new ulong[]{102,103}) &&
                ReserveQueueChecks.Valid(b,1) && ReserveQueueChecks.Find(b,1,101)==null,
                "One malformed queue removed an unrelated queue.");
            var panel=EnginePanelInspector.InspectPanel(v,"military","battle:99:roster");
            Assert(panel.Contains("reserve queues are incomplete") && panel.Contains("1=102") &&
                panel.Contains("2=103") && !panel.Contains("1=101"),panel);
            t.OwnReserves.Add(new(){Units={101,102}});
            BattlefieldVisibility.Project(v);
            Assert(t.OwnReserves.Count==0 && t.OwnReserveQueuesComplete==false,"Shared member remained selectable.");
        });

        Run("Preview text retains an unknown controller without fallback labels or false neutrality",()=>
        {
            var (v,_,p)=Sample(1);
            var cp=p.CapturePoints.Single();
            string Text()=>InspectionAndMetaToolHandler.FormatBattlePreviewResult(v,v.Military.OwnArmies.Single(),p,33);
            cp.OwnerEmpireIndex=-1;
            Assert(Text().Contains("owner=unknown") && !Text().Contains("owner=None"),"Unobserved owner shown as neutral.");
            cp.OwnerEmpireIndex=98765;cp.OwnerGroup="PrivateRole";
            string line=Text();
            Assert(line.Contains("owner=unknown") && !line.Contains("98765") && !line.Contains("PrivateRole"),line);
        });
    }
}
