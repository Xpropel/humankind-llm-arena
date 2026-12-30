using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunPrivateDepositLabelTests(Action<string,Action> run)
    {
        const int first=87399361,second=98504627;
        static EmpireCompleteHumanView Sample(int id,bool built=false)
        {
            var v=Batch2BaseView(0);
            v.Meta.GameId="world";v.Meta.LoadId="seat";v.Meta.EmpireIndex=0;
            v.Meta.BridgeVersion=ArenaRelease.Current;v.Meta.Turn=50;v.Meta.SandboxFrame=8529;
            v.Meta.WorldWidth=76;v.Meta.WorldHeight=43;
            v.Map.HexTilesIncluded=true;v.Map.ExploredTileCount=1;v.Map.TotalWorldTiles=76*43;
            v.Economy.Resources=[new(){Name="Strategic03",MapResourceName="Resource03",
                HasAppeared=true,IsDiscovered=true,IsStrategic=true}];
            v.Map.ExploredHexTiles=[new(){TileIndex=2314,Column=34,Row=30,TerritoryIndex=35,
                VisibilityState="LiveVisible",ResourceDepositIndex=id,ResourceDepositName="Resource03",
                NodeFlags="Stoppable",TerrainType="TerrainType_Grass"}];
            v.Map.ExploredTerritories=[new(){TerritoryIndex=35,SettlementGuid=776,OwnerEmpireIndex=0,
                IsOwnedByCity=true,Claimed=true,SettlementStatus="City",ExploredResourceDeposits=[new(){
                    TileIndex=2314,Column=34,Row=30,DepositIndex=id,TerritoryIndex=35,ResourceName="Resource03",
                    IsStrategic=true,OwnerEmpireIndex=0,ExtractorStateKnown=true,HasExtractor=built}]}];
            v.Settlements=[new(){Status="City",Name="Town",SettlementGuid=776,MainTerritoryIndex=35,
                ConstructionQueue=[],ObservedConstructionQueueLength=0,DepositDevelopmentOptions=[new(){
                    TileIndex=2314,Column=34,Row=30,DepositIndex=id,TerritoryIndex=35,ResourceName="Resource03",
                    IsStrategic=true,AlreadyExtracted=built,CanBuyWithMoney=!built,IsPlacementValid=!built,
                    MoneyTotalExact=66,ExtractorDefinitionName="Extension_Base_Strategic03",
                    CatalogMatchCount=1,SimulationCatalogMatchCount=1}]}];
            return v;
        }
        static string[] Render(EmpireCompleteHumanView v)
        {
            var city=v.Settlements[0];
            return [
                LiveMapDatabase.ExecuteMapHex(v,34,30,null,null,0),LiveMapDatabase.ExecuteMapPins(v,"deposits",null),
                LiveMapDatabase.ExecuteMapAtlas(v,"all",null),LiveMapDatabase.ExecuteMapCity(v,"776",null),
                EnginePanelInspector.FormatDepositDevelopmentOptionsLines(city,v),
                EnginePanelInspector.InspectPanel(v,"cities","776"),
                EnginePanelInspector.InspectPanel(v,"economy",null),
                TurnPromptAssembler.Assemble(v,new ManualRepository(Path.Combine(TestProjectRoot,"manuals"))).Item1
            ];
        }
        run("Purchase50: visible resource rows use coordinates while the native pool slot stays inside the binder",()=>
        {
            foreach(bool built in new[]{false,true})
            {
                var before=Sample(first,built);var after=Sample(second,built);
                var rows=Render(before);
                Assert(rows[0].Contains("Deposit:") && rows[1].Contains("(34,30)") && rows[2].Contains("(34,30)") &&
                    rows[3].Contains("Deposit Development") && rows[4].Contains("cityId=776"),
                    "The location or an entire deposit surface disappeared.");
                Assert(rows.SequenceEqual(Render(after)) && rows.All(t=>!t.Contains(first.ToString()) &&
                    !t.Contains("depId=") && !t.Contains("depositId=")),"A pool change was visible in the prompt or an inspection.");
                var a=before.Settlements[0].DepositDevelopmentOptions[0];
                var b=after.Settlements[0].DepositDevelopmentOptions[0];
                Assert(a.DepositIndex==first && before.Map.ExploredHexTiles[0].ResourceDepositIndex==first &&
                    OutpostPurchase.Review(0,50,776,a,"Money")!=OutpostPurchase.Review(0,50,776,b,"Money"),
                    "Rendering changed the deposit binding or detached it from the reviewed selection.");
            }
        });
        run("Purchase50: current and unknown live releases suppress the global slot while old archives retain their format",()=>
        {
            var v=Sample(first);
            string Pins()=>LiveMapDatabase.ExecuteMapPins(v,"deposits",null);
            foreach(string version in new[]{"0.6.19","0.6.20","0.6.21","","broken"})
            {
                v.Meta.BridgeVersion=version;
                Assert(!Pins().Contains(first.ToString()),"A live load fell back to old labels.");
            }
            v.Meta.BridgeVersion="0.6.17";
            Assert(Pins().Contains("depId="+first),"Old map replay changed.");
            v.Meta.BridgeVersion=ArenaRelease.Current;v.Economy.Resources[0].HasAppeared=false;
            Assert(!Pins().Contains("(34,30)") && !LiveMapDatabase.ExecuteMapHex(v,34,30,null,null,0).Contains("Deposit:"),
                "A hidden resource became visible.");
        });
    }
}
