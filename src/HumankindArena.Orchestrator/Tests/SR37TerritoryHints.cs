using HumankindArena.Contracts;
using HumankindArena.CliHost;
using HumankindArena.Orchestrator.Tools;
namespace HumankindArena.Orchestrator;
public static partial class ArchitectureUnitTests
{
    private static void RunSR37TerritoryHints(Action<string,Action> run)
    {
        static EmpireCompleteHumanView Field()
        {
            var v=new EmpireCompleteHumanView{Meta=new(){EmpireIndex=3,Turn=94,SandboxFrame=147,WorldWidth=76,WorldHeight=50,
                GameId="trial",LoadId="foreign-center",IsAlive=true,BridgeVersion=ArenaRelease.Current},
                Map=new(){HexTilesIncluded=true,ExploredHexTiles=[new(){TileIndex=2506,Column=74,Row=32,TerritoryIndex=30,VisibilityState="LiveVisible"}]},
                Military=new(){OwnArmies=[new(){ArmyGuid=3636,OwnerEmpireIndex=3,TileIndex=2506,Column=74,Row=32,
                    UnitsTotalCount=1,Units=[new(){UnitGuid=3635,MovementRatio=1f}]}]}};
            v.EraAndCulture.AffinityOrientation="Warmonger";
            v.EraAndCulture.AffinityTargets=new(){Ability="militarist_raise_militia",ViewerEmpireIndex=3,Turn=94,SandboxFrame=147,Targets=[]};
            return v;
        }
        static string Refusal(EmpireCompleteHumanView v)
        {
            var msg=ArmyCursorCommands.Read(new Dictionary<string,string>{{"armyId","3636"},{"units","3635"},
                {"cursor","StealTerritory"},{"x","74"},{"y","32"}},v,false,out var send);
            Assert(send==null && msg!=null && msg.Contains("already occupies (74,32)") && msg.Contains("No order sent."),msg??"Cursor sent");
            return msg!;
        }
        static string Preview(EmpireCompleteHumanView v,int? frame,bool found)=>NativeCombatPreviewPanels.Format(v,new(){
            SandboxFrame=frame,Succeeded=true,RequestStatus="Completed",Selection=new(){Kind="steal_target",ArmyGuid=3636,TerritoryIndex=30},
            StealTarget=new(){ArmyGuid=3636,TerritoryIndex=30,HasStealableTarget=found,StealableTileIndex=found?2506:null,
                Column=found?74:null,Row=found?32:null}});
        run("SR37-12 current tile rejection never suggests activating a different empire affinity",()=>
        {
            var v=Field();
            foreach(string text in new[]{Refusal(v),Preview(v,147,true)})
                Assert(text.Contains("militarist_raise_militia") && text.Contains("expansionist_annex") &&
                    text.Contains("different") && !text.Contains("use_affinity(") && !text.Contains("otherwise select"),text);
            v.EraAndCulture.AffinityOrientation="Expansionist";v.EraAndCulture.AffinityTargets.Ability="expansionist_annex";
            v.Military.OwnArmies[0].State="StealingTerritory";
            v.EraAndCulture.AffinityTargets.Targets=[new(){TargetId=3636,Annexing=true,FailureFlags="None"}];
            var warning=Refusal(v);
            Assert(warning.Contains("cancel") && !warning.Contains("militarist_raise_militia") && !warning.Contains("use_affinity("),warning);
        });
        run("SR37-12 expansionist cursor suggests a neighboring center only with current visible evidence",()=>
        {
            var v=Field();v.Meta.NumberOfMajorEmpires=4;
            v.Meta.KnownFameStandings.Add(new(){EmpireIndex=1});v.Meta.KnownFameStandings.Add(new(){EmpireIndex=3,IsSelf=true});
            v.EraAndCulture.AffinityOrientation="Expansionist";v.EraAndCulture.AffinityTargets.Ability="expansionist_annex";
            v.EraAndCulture.AffinityTargets.Targets=[new(){TargetId=3636,Annexing=false,FailureFlags="NoTargetAround"}];
            v.Map.ExploredHexTiles[0].Neighbors.Add(new(){TileIndex=2507});
            v.Map.ExploredHexTiles.Add(new(){TileIndex=2507,Column=75,Row=32,TerritoryIndex=31,DistrictName="Outpost",VisibilityState="LiveVisible"});
            v.Map.ExploredTerritories.Add(new(){TerritoryIndex=31,SettlementStatus="Camp",SettlementCenterTileIndex=2507,OwnerEmpireIndex=1});
            const string hint="adjacent foreign district";
            string read=Refusal(v);Assert(read.Contains(hint),read);
            v.Map.ExploredHexTiles[1].VisibilityState="ExploredFogged";Assert(!Refusal(v).Contains(hint),"Fogged target.");
            v.Map.ExploredHexTiles[1].VisibilityState="LiveVisible";v.Map.ExploredTerritories[0].OwnerEmpireIndex=3;
            Assert(!Refusal(v).Contains(hint),"Domestic center.");
        });
        run("SR37-12 stale, incomplete or conflicting culture data cannot name the present affinity",()=>
        {
            foreach(var change in new Action<AffinityChoiceSet>[] {a=>a.ViewerEmpireIndex=1,a=>a.Turn=93,
                a=>a.SandboxFrame=142,a=>a.Ability="forged",a=>a.Targets=[new(){TargetId=999}]})
            {
                var v=Field();change(v.EraAndCulture.AffinityTargets);
                var label=Refusal(v);
                Assert(!label.Contains("militarist_raise_militia") && !label.Contains("forged") &&
                    label.Contains("steal_target/actions:army reports territory eligibility only"),label);
            }
        });
        run("SR37-12 cross-frame preview labels distinguish later native queries and withhold mismatched affinity",()=>
        {
            var v=Field();
            foreach(int? frame in new int?[]{144,150,null})
            {
                string text=Preview(v,frame,true);
                Assert(!text.Contains("militarist_raise_militia") && !text.Contains("for the current frame") &&
                    (!frame.HasValue || text.Contains("ViewFrame=F147") && text.Contains("PreviewFrame=F"+frame)),text);
            }
            Assert(!Preview(v,147,true).Contains("different frames") && Preview(v,150,false).Contains("hidden vs absent"),
                "Native preview clock or visibility.");
        });
    }
}
