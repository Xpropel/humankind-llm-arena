using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;
public static partial class ArchitectureUnitTests
{
    private static void RunAntiAirPin52Tests(Action<string,Action> run)
    {
        static EmpireCompleteHumanView Sample(bool own=false,int frame=110)
        {
            var v=Batch2BaseView(0);var m=v.Meta;
            m.BridgeVersion=ArenaRelease.Current;m.WorldWidth=20;m.WorldHeight=10;
            m.WorldSeed=null;m.IsAlive=true;m.GameId="pin";m.LoadId="session";m.Turn=59;m.SandboxFrame=frame;
            m.KnownFameStandings=[new(){EmpireIndex=0,IsSelf=true},new(){EmpireIndex=1},new(){EmpireIndex=2}];
            int owner=own?0:1;
            v.Map.HexTilesIncluded=true;
            v.Map.ExploredTerritories=[
                new(){TerritoryIndex=3,Claimed=true,OwnerEmpireIndex=owner,SettlementGuid=101,SettlementStatus="City",
                    SettlementCenterTileIndex=31,AdminCenterTileIndex=31,TotalTileCount=1},
                new(){TerritoryIndex=4,Claimed=true,OwnerEmpireIndex=owner,SettlementGuid=101,SettlementStatus="City",
                    SettlementCenterTileIndex=31,AdminCenterTileIndex=44,TotalTileCount=own?null:2}];
            v.Map.ExploredHexTiles=[
                new(){TerritoryIndex=3,TileIndex=31,Column=11,Row=1,VisibilityState="LiveVisible"},
                new(){TerritoryIndex=4,TileIndex=44,Column=4,Row=2,VisibilityState=own?"ExploredFogged":"LiveVisible",
                    DistrictName="Center",VisibleDistrictGuid=own?null:201},
                new(){TerritoryIndex=4,TileIndex=45,Column=5,Row=2,VisibilityState="LiveVisible"}];
            v.Settlements=own?[new(){SettlementGuid=101,TileIndex=31,Status="City",MainTerritoryIndex=3,
                AttachedTerritoryIndices=[4],Districts=[new(){DistrictGuid=201,TileIndex=44,Column=4,Row=2,
                    DefinitionName="Center",IsAdministrative=true}]}]:[];
            return v;
        }
        static NativeCombatQueryRequest Request(int? owner)=>new(){Kind=CombatPreviewChecks.AntiAirKind,
            Viewer=0,GameId="pin",LoadId="session",Turn=59,EmpireIndex=owner,TerritoryIndex=4};
        static NativeCombatQueryResponse Result(NativeCombatQueryRequest q)=>new(){
            Succeeded=true,Selection=q,RequestStatus="Completed",SandboxFrame=111,
            AntiAir=new(){EmpireIndex=q.EmpireIndex??0,TerritoryIndex=4,SelectedDistrictGuid=201,
                SelectedSettlementGuid=101,SelectedAdminTileIndex=44,
                TotalAntiAirStrengthExact=q.EmpireIndex is null or 0?12.625m:null,
                TotalDisplay=q.EmpireIndex==1?"12":null,TotalDisplaySource=q.EmpireIndex==1?"FormatUtils.FormatAmount":null,
                Lines=[new(){Line="+12 from units",GainExact=q.EmpireIndex==1?null:12.625m}]}};
        run("Air52: an administrative pin targets the observed owner and never an unrelated army",()=>
        {
            var v=Sample();
            bool Can(int seat=1,int area=4)=>CombatPreviewChecks.CanInspectAntiAir(v,seat,area);
            Assert(Can() && !Can(2) && !Can(0) && !Can(1,3),"The target was not scoped to an attached center.");
            v.Map.ExploredTerritories[1].TotalTileCount=null;
            Assert(!Can(),"Missing whole-territory evidence, as in the restricted d55 host.");
            v=Sample();v.Map.ExploredTerritories[0].OwnerEmpireIndex=2;Assert(!Can(),"Mismatched main city.");
            v=Sample();v.Map.ExploredTerritories[1].SettlementStatus="Camp";Assert(!Can(),"Outpost.");
            v=Sample();v.Map.ExploredHexTiles[2].VisibilityState="ExploredFogged";Assert(!Can(),"Partial sight.");
            v=Sample();v.Map.ExploredHexTiles[0].VisibilityState="Detected";Assert(!Can(),"Unconfirmed main city.");
            v=Sample();v.Map.ExploredHexTiles[1].VisibleDistrictGuid=null;Assert(!Can(),"Unconfirmed foreign pin.");
            v=Sample();v.Meta.KnownFameStandings.Clear();Assert(!Can(),"Unmet owner.");
            v=Sample(true);Assert(Can(0),"Own explored administrative district was hidden.");
            v.Settlements[0].AttachedTerritoryIndices.Clear();Assert(!Can(0),"Detached center.");
        });
        run("Air52: cross-frame center changes, excess precision and hidden breakdown data never reach the player",()=>
        {
            var before=Sample();var after=Sample(false,111);var req=Request(1);var result=Result(req);
            bool Safe()=>CombatPreviewChecks.SafeResponse(before,after,req,result);
            Assert(Safe(),"A matched public tooltip was lost.");
            result.AntiAir.TotalAntiAirStrengthExact=12.625m;Assert(!Safe(),"Raw foreign aggregate.");
            result=Result(req);result.AntiAir.Lines[0].GainExact=0;Assert(!Safe(),"Raw foreign group.");
            result=Result(req);result.AntiAir.Lines[0].BaseValue="Other";Assert(!Safe(),"Extra line metadata.");
            result=Result(req);result.AntiAir.TotalDisplaySource="unknown";Assert(!Safe(),"Wrong formatter.");
            result=Result(req);result.AntiAir.SelectedAdminTileIndex=31;Assert(!Safe(),"Mismatched center.");
            result=Result(req);result.AntiAir.SelectedDistrictGuid=999;Assert(!Safe(),"Mismatched district.");
            result=Result(req);after.Map.ExploredHexTiles[1].VisibleDistrictGuid=230;
            Assert(CombatPreviewChecks.CanInspectAntiAir(after,1,4) && !Safe(),"Retargeted district.");
            after=Sample(false,111);after.Map.ExploredTerritories[1].OwnerEmpireIndex=2;
            Assert(!Safe(),"Owner changed.");
            before=Sample(true);after=Sample(true,111);req=Request(null);result=Result(req);
            Assert(Safe(),"Exact own aggregate was lost.");
            result.AntiAir.TotalAntiAirStrengthExact=0;Assert(!Safe(),"A hidden zero became a positive tooltip.");
        });
        run("Air52: foreign status is read only from the pin's displayed text",()=>
        {
            var v=Sample();int calls=0;
            Task<NativeCombatQueryResponse?> Call(NativeCombatQueryRequest q,EmpireCompleteHumanView _,CancellationToken ct)
            {calls++;return Task.FromResult<NativeCombatQueryResponse?>(Result(q));}
            ToolProcessOutcome Read(string sel)=>LiveCombatPreviewPanel.ReadAsync(v,0,59,"military",sel,null,Call,
                CancellationToken.None).GetAwaiter().GetResult();
            var other=Read("anti_air:4:2");var implied=Read("anti_air:4");
            Assert(calls==0 && other.ErrorCode=="CombatPreviewOutOfScope" && other.Feedback==implied.Feedback,
                "A mismatched owner was guessed or dispatched.");
            var ok=Read("anti_air:4:1");
            Assert(ok.Succeeded && calls==1 && ok.Feedback.Contains("Pin total 12") &&
                ok.Feedback.Contains("+12 from units") && !ok.Feedback.Contains("12.625") &&
                !ok.Feedback.Contains("201"),"Raw values or private binding identifiers reached the panel.");
            v=Sample(true);var own=Read("anti_air:4");
            Assert(own.Succeeded && calls==2 && own.Feedback.Contains("12.625"),"Own pin request was blocked.");
        });
    }
}
