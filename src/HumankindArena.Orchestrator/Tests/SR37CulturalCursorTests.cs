using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunCulturalCursorChecks(Action<string,Action> run)
    {
        EmpireCompleteHumanView Quoted()
        {
            var v=FieldView(0);var m=v.Meta;
            m.GameId="g";m.LoadId="l";m.EmpireIndex=0;m.NumberOfMajorEmpires=4;m.Turn=7;
            m.SandboxFrame=1272;m.IsAlive=true;m.WorldWidth=76;m.WorldHeight=40;m.BridgeVersion=ArenaRelease.Current;
            v.UnavailableSections.Clear();
            v.EraAndCulture.AffinityOrientation="Cultural";
            v.Map.HexTilesIncluded=true;
            v.Settlements=[new(){SettlementGuid=966,Status="Camp",TileIndex=2432,Column=0,Row=32}];
            v.Map.ExploredTerritories=[new(){TerritoryIndex=29,OwnerEmpireIndex=0,SettlementGuid=966,SettlementStatus="Camp",
                SettlementCenterTileIndex=2432,AdminCenterTileIndex=2432,DominantCultureEmpireIndex=-1}];
            v.Map.ExploredHexTiles=[new(){TileIndex=2432,Column=0,Row=32,TerritoryIndex=29,VisibilityState="LiveVisible"}];
            v.Economy.FixedPointScale=1000;v.Economy.MoneyStock=11;v.Economy.MoneyStockExact=11;v.Economy.MoneyStockRaw=11000;
            v.EraAndCulture.AffinityTargets=new(){ViewerEmpireIndex=0,Turn=7,SandboxFrame=1272,
                Ability="aesthete_culture_bomb",Targets=[new(){TargetId=29,MoneyCost=10,CooldownTurns=0,FailureFlags="None",
                    CulturalPreview=new(){Viewer=0,Turn=7,Frame=1272,GameId="g",LoadId="l",Territory=29,Settlement=966,
                        QuotedMoney=10,RawGain=6125,Scale=1000,InfluenceGain=6.125M}}]};
            return v;
        }
        AffinityChoice First(EmpireCompleteHumanView v)=>v.EraAndCulture.AffinityTargets.Targets[0];
        run("SR37 culture cursor presents the exact ready option separately from actual effects",()=>{
            var v=Quoted();
            string Panel()=>AffinityChoicePanel.Render(v,int.MaxValue);
            var (request,answer,code)=DefinitionInspectFormatter.BuildInspectionRequest(new(){
                ["definitionName"]="aesthete_culture_bomb",["definitionType"]="unitAbility"},v);
            const string projected="cursor estimate +6.125 Influence";
            Assert(Panel().Contains("territoryId=29 / ready / 10 Money / "+projected) &&
                request==null && code=="DefinitionTypeMismatch" && answer!.Contains("10 Money ("+projected+")") &&
                answer.Contains("sent no order"),"The cursor quote was lost or acted on.");
            var p=First(v).CulturalPreview;
            p.RawGain=0;p.InfluenceGain=0;
            Assert(Panel().Contains("cursor estimate +0 Influence"),"An exact zero was dropped.");
            First(v).CulturalPreview=null;
            Assert(!Panel().Contains("cursor estimate") && Panel().Contains("territoryId=29 / ready / 10 Money"),"Unknown became zero.");
        });
        run("SR37 culture cursor rejects stale, invisible, inconsistent, or non-cultural quotes",()=>{
            foreach(var mutate in new Action<CulturalInfluencePreview>[]{
                p=>p.GameId="other",p=>p.LoadId="other",p=>p.Viewer=null,p=>p.Viewer=1,p=>p.Turn=8,p=>p.Frame=1273,
                p=>p.Territory=30,p=>p.Settlement=746,p=>p.RawGain=6124,p=>p.RawGain=null,p=>p.Scale=0,p=>p.Scale=100,
                p=>p.InfluenceGain=null,p=>p.QuotedMoney=9,p=>{p.InfluenceGain=-1;p.RawGain=-1000;},
                p=>{p.InfluenceGain=int.MaxValue/1000M;p.RawGain=int.MaxValue;}})
            {
                var v=Quoted();var q=First(v);mutate(q.CulturalPreview);
                Assert(CulturalActionGuide.Estimate(v,q)==null,"A different quote leaked.");
            }
            foreach(var mutate in new Action<EmpireCompleteHumanView>[]{
                v=>v.Meta.IsAlive=false,v=>v.Meta.EmpireIndex=1,v=>v.UnavailableSections.Add("Map"),
                v=>v.EraAndCulture.AffinityOrientation="Builder",v=>v.Map.HexTilesIncluded=false,
                v=>v.Map.ExploredTerritories[0].OwnerEmpireIndex=2,v=>v.Settlements[0].SettlementGuid=746,
                v=>v.Map.ExploredHexTiles[0].VisibilityState="ExploredFogged",v=>v.Map.ExploredHexTiles[0].Column=1,
                v=>v.Map.ExploredHexTiles.Add(v.Map.ExploredHexTiles[0]),v=>v.Map.ExploredTerritories[0].SettlementCenterTileIndex=1,
                v=>First(v).CooldownTurns=2,v=>First(v).FailureFlags="ActionNotReady",v=>First(v).MoneyCost=null,
                v=>v.Economy.MoneyStockRaw=10000,v=>{v.Economy.MoneyStock=8;v.Economy.MoneyStockRaw=8000;v.Economy.MoneyStockExact=8;}})
            {
                var v=Quoted();mutate(v);
                Assert(CulturalActionGuide.Estimate(v,First(v))==null,"An unusable quote leaked.");
            }
        });
        run("SR37 culture cursor uses the native sync thread and restores its scratch parameter",()=>{
            var dir=new DirectoryInfo(Environment.CurrentDirectory);
            while(dir!=null && !File.Exists(Path.Combine(dir.FullName,"HumankindLLMArena.sln")))dir=dir.Parent;
            if(dir==null){
                dir=new DirectoryInfo(AppContext.BaseDirectory);
                while(dir!=null && !File.Exists(Path.Combine(dir.FullName,"HumankindLLMArena.sln")))dir=dir.Parent;
            }
            if(dir==null)throw new DirectoryNotFoundException("Missing solution.");
            string read(string file)=>File.ReadAllText(Path.Combine(dir.FullName,"src","HumankindLLMBridge",file));
            string preview=read("SandboxAccess.CulturalPreview.cs");
            string access=read("SandboxAccess.cs");
            string route=access.Substring(access.IndexOf("internal static bool TryGetCulturalAffinityDiagnostics(",StringComparison.Ordinal));
            int check=route.IndexOf("SnapshotSyncHook.TryExecuteOnSandboxSyncThread(",StringComparison.Ordinal);
            int call=route.IndexOf("preview=ReadCulturalPreview(",StringComparison.Ordinal);
            int exit=route.IndexOf("}, out bool ran)",StringComparison.Ordinal);
            Assert(check>=0 && call>check && exit>call &&
                preview.Contains("GetCulturalAffinityInfluenceGain") && preview.Contains("!SnapshotSyncHook.IsOnSandboxSyncThread") &&
                preview.Contains("finally{slots[0]=saved;}") && !preview.Contains("AdjacentTerritories") &&
                !preview.Contains("PostOrder(") && !preview.Contains("InfluencerBeliefIndex"),"Unsafe cultural forecast.");
        });
    }
}
