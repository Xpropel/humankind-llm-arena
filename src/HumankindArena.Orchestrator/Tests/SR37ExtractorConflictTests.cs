using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunExtractorConflictTests(Action<string,Action> run)
    {
        SettlementCompleteState City()=>new(){Status="City",SettlementGuid=801,MainTerritoryIndex=27,AttachedTerritoryIndices=[38],
            ConstructionQueue=[],Districts=[],DepositDevelopmentOptions=[
                new(){TileIndex=1854,Column=30,Row=24,TerritoryIndex=38,IsInSettlementCatalog=true,CatalogMatchCount=1,
                    SimulationCatalogMatchCount=1,ResourceName="Resource25",ExtractorDefinitionName="Extractor",IsPlacementValid=true},
                new(){TileIndex=1855,Column=31,Row=24,TerritoryIndex=38,IsInSettlementCatalog=true,CatalogMatchCount=1,
                    SimulationCatalogMatchCount=1,ResourceName="Resource18",ExtractorDefinitionName="Extractor",IsPlacementValid=false,
                    IsAvailable=true,FailureFlags="None",PlacementFailureFlags="None"}]};
        AvailableConstructionDto Item()=>new(){DefinitionName="Extractor",IsPositionable=true,IsAvailable=true,
            ValidPlacementTiles=[new(){TileIndex=1854,Column=30,Row=24,TerritoryIndex=38},
                new(){TileIndex=1855,Column=31,Row=24,TerritoryIndex=38}]};
        run("SR37 extractor veto overrides the generic list for one city tile, keeping the native rows intact",()=>{
            var city=City();var entry=Item();
            var options=LiveMapDatabase.ResolvePureEngineValidPlacementOptions(city,entry,[],new(),76,null,true);
            Assert(options is [{TileIndex:1854}] && entry.ValidPlacementTiles.Count==2 &&
                ExtractorPlacementCheck.Notice(city,entry,76).Contains("for 1 listed") &&
                ExtractorPlacementCheck.Unconfirmed(city,"Extractor",1855,76)?.Contains("IsPlacementValid=false")==true,
                "site-specific negative");
            entry.ValidPlacementTileOrder="EngineEvaluation";
            city.DepositDevelopmentOptions[0].IsPlacementValid=false;
            Assert(LiveMapDatabase.ResolvePureEngineValidPlacementOptions(city,entry,[],new(),76,null,true).Count==0,
                "live generic district evaluation cannot grant a denied site");
            city.DepositDevelopmentOptions[1].IsPlacementValid=null;
            Assert(ExtractorPlacementCheck.Unconfirmed(city,"Extractor",1855,76)==null &&
                ExtractorPlacementCheck.Unconfirmed(city,"Different",1854,76)==null,"unknown and unrelated rules");
        });
        run("SR37 extractor veto does not attribute ambiguous deposit data to a specific resource",()=>{
            for(int i=0;i<8;i++){
                var city=City();var d=city.DepositDevelopmentOptions[1];
                switch(i){
                    case 0:d.CatalogMatchCount=2;break;
                    case 1:d.SimulationCatalogMatchCount=null;break;
                    case 2:d.ResourceName="";break;
                    case 3:d.Column=32;break;
                    case 4:d.Row=25;break;
                    case 5:d.IsInSettlementCatalog=false;break;
                    case 6:d.TerritoryIndex=6;break;
                    case 7:city.DepositDevelopmentOptions.Add(d);break;
                }
                Assert(ExtractorPlacementCheck.Unconfirmed(city,"Extractor",1855,76)?.Contains("records disagree")==true,"case "+i);
            }
        });
    }
}
