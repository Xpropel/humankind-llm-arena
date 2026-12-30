using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;
public static partial class ArchitectureUnitTests
{
    private static void RunStealthLayer52Tests(Action<string,Action> run)
    {
        static EmpireCompleteHumanView Sample(int frame=101)
        {
            var v=Batch2BaseView(0);var m=v.Meta;
            m.BridgeVersion=ArenaRelease.Current;m.WorldWidth=20;m.WorldHeight=10;
            m.WorldSeed=null;m.IsAlive=true;m.GameId="pin";m.LoadId="session";m.Turn=61;m.SandboxFrame=frame;m.EmpireGuid=205;
            m.KnownFameStandings=[new(){EmpireIndex=0,IsSelf=true},new(){EmpireIndex=1},new(){EmpireIndex=2}];
            v.EraAndCulture.CurrentEraIndex=2;v.EraAndCulture.CurrentEraName="Era";
            v.Map.HexTilesIncluded=true;
            v.Map.ExploredTerritories=[
                new(){TerritoryIndex=3,Claimed=false,OwnerEmpireIndex=-1,AdminCenterTileIndex=-1},
                new(){TerritoryIndex=4,Claimed=true,OwnerEmpireIndex=1,AdminCenterTileIndex=44,SettlementGuid=9},
                new(){TerritoryIndex=5,Claimed=true,OwnerEmpireIndex=0,AdminCenterTileIndex=45,SettlementGuid=10}];
            v.Map.ExploredHexTiles=[
                new(){TerritoryIndex=3,TileIndex=31,Column=11,Row=1,VisibilityState="ExploredFogged"},
                new(){TerritoryIndex=4,TileIndex=44,Column=4,Row=2,VisibilityState="LiveVisible",VisibleDistrictGuid=202},
                new(){TerritoryIndex=5,TileIndex=45,Column=5,Row=2,VisibilityState="ExploredFogged"}];
            return v;
        }
        static NativeCombatQueryRequest Request(int index=4)=>new(){
            Kind=CombatPreviewChecks.TerritoryStealthKind,Viewer=0,GameId="pin",LoadId="session",Turn=61,TerritoryIndex=index};
        static NativeCombatQueryResponse Result(NativeCombatQueryRequest q)=>new(){
            Selection=q,Succeeded=true,RequestStatus="Completed",SandboxFrame=102,
            TerritoryStealth=new(){TerritoryIndex=q.TerritoryIndex!.Value,
                EmpireDetectionDisplay="0",HostileDetectionDisplay="13",DetectionDisplaySource="FormatUtils.FormatMilitaryStat",
                HostileDetectionKnownEmpireIndex=1,KnownEmpireDetections=[
                    new(){EmpireIndex=1,DetectionDisplay="12",DetectionDisplaySource="FormatUtils.FormatAmount"}]}};
        run("Stealth52: map pin requires actual targeting evidence for this seat",()=>
        {
            var v=Sample();bool Can(int area=4)=>CombatPreviewChecks.StealthPin(v,area)!=null;
            Assert(Can() && Can(3) && Can(5) && !Can(9),"Lost an eligible tile or allowed an unexplored region.");
            v.Map.ExploredHexTiles[1].VisibilityState="ExploredFogged";Assert(!Can(),"Hidden foreign center.");
            v=Sample();v.Map.ExploredHexTiles[1].VisibleDistrictGuid=null;Assert(!Can(),"No foreign center.");
            v=Sample();v.Map.ExploredTerritories[1].AdminCenterTileIndex=-1;Assert(!Can(),"Unobserved center.");
            v=Sample();v.Map.ExploredHexTiles.Add(v.Map.ExploredHexTiles[1]);Assert(!Can(),"Ambiguous cell.");
            v=Sample();v.Meta.KnownFameStandings.Clear();Assert(!Can(),"Unknown participant.");
            v=Sample();v.Map.ExploredHexTiles[0].Column=4;Assert(!Can(3),"Invalid tile position.");
            v=Sample();v.Map.ExploredTerritories[0].Claimed=null;Assert(!Can(3),"Unknown pin type.");
            v=Sample();v.Meta.WorldSeed=25;Assert(!Can(3),"Observer data.");
            v=Sample();v.EraAndCulture.CurrentEraName="";Assert(!Can(3),"No confirmed native era.");
        });
        run("Stealth52: protect non-public values, identities, incompatible pins and stale providers",()=>
        {
            var v=Sample();var w=Sample(102);var q=Request();var r=Result(q);
            bool Safe()=>CombatPreviewChecks.SafeResponse(v,w,q,r);
            Assert(Safe(),"A normal detection tooltip was refused.");
            r.TerritoryStealth.HostileDetectionExact=12.625m;
            Assert(!Safe() && !NativeCombatPreviewPanels.Format(v,r).Contains("12.625"),"Raw hostile precision.");
            r=Result(q);r.TerritoryStealth.EmpireDetectionExact=0;Assert(!Safe(),"Raw UI-only value.");
            r=Result(q);r.TerritoryStealth.KnownEmpireDetections[0].DetectionExact=12.625m;Assert(!Safe(),"Raw peer.");
            r=Result(q);r.TerritoryStealth.HostileDetectionKnownEmpireIndex=2;Assert(!Safe(),"Absent provider.");
            r=Result(q);r.TerritoryStealth.KnownEmpireDetections[0].DetectionDisplaySource="";Assert(!Safe(),"No formatter.");
            r=Result(q);r.TerritoryStealth.HostileDetectionKnownEmpireIndex=null;Assert(Safe(),"Anonymous aggregate.");
            r.TerritoryStealth.KnownEmpireDetections[0].EmpireIndex=0;Assert(!Safe(),"Self in foreign series.");
            r.TerritoryStealth.KnownEmpireDetections[0].EmpireIndex=3;Assert(!Safe(),"Unmet identity.");
            r=Result(q);w.Map.ExploredHexTiles[1].VisibleDistrictGuid=203;Assert(!Safe(),"Replaced center.");
            w=Sample(102);w.Meta.EmpireGuid++;Assert(!Safe(),"Replaced player.");
            w=Sample(102);w.EraAndCulture.CurrentEraIndex++;Assert(!Safe(),"Era changed while the request ran.");
        });
        run("Stealth52: display uses both native labels and never dispatches an unbound breakdown",()=>
        {
            var v=Sample();int calls=0;
            Task<NativeCombatQueryResponse?> Call(NativeCombatQueryRequest q,EmpireCompleteHumanView _,CancellationToken ct)
            {calls++;return Task.FromResult<NativeCombatQueryResponse?>(Result(q));}
            ToolProcessOutcome Read(string sel)=>LiveCombatPreviewPanel.ReadAsync(v,0,61,"territories",sel,null,Call,
                CancellationToken.None).GetAwaiter().GetResult();
            var old=Read("stealth_breakdown:4");var absent=Read("stealth:9");
            Assert(calls==0 && old.ErrorCode=="CombatPreviewOutOfScope" && !absent.Succeeded,"Unbound selection dispatched.");
            var ok=Read("stealth:4");
            Assert(calls==1 && ok.Succeeded && ok.Feedback.Contains("Your detection (UI): 0") &&
                ok.Feedback.Contains("Hostile detection (UI): 13") && ok.Feedback.Contains("E1 detection (UI): 12") &&
                !ok.Feedback.Contains("Exact"),"The native labels were lost or combined.");
            var q=Request();q.Kind=CombatPreviewChecks.TerritoryStealthBreakdownKind;
            var r=new NativeCombatQueryResponse{Selection=q,Succeeded=true,RequestStatus="Completed",SandboxFrame=102,
                TerritoryStealthBreakdown=new(){TerritoryIndex=4,Lines=[new(){Line="Private",GainExact=12.625m}]}};
            Assert(!CombatPreviewChecks.SafeResponse(v,v,q,r) && !NativeCombatPreviewPanels.Format(v,r).Contains("Private"),
                "An injected breakdown reached a current player.");
            v.Meta.BridgeVersion="0.6.17";
            Assert(CombatPreviewChecks.SafeResponse(v,v,q,r) && NativeCombatPreviewPanels.Format(v,r).Contains("Private"),
                "A historical recorded panel was lost.");
        });
    }
}
