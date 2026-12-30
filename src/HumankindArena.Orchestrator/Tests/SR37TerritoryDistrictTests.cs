using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunTerritoryDistrictTests(Action<string,Action> run)
    {
        const string name="Extension_Era1_Babylon";
        EmpireCompleteHumanView View()
        {
            var v=FieldView(1);var m=v.Meta;
            m.EmpireIndex=1;m.Turn=9;m.GameId="g";m.LoadId="load";m.SandboxFrame=22;
            m.BridgeVersion=ArenaRelease.Current;m.WorldWidth=76;m.WorldHeight=43;m.WorldSeed=null;
            v.UnavailableSections.Clear();
            v.Settlements=[new(){SettlementGuid=801,Status="City",IsAbleToProduce=true,TileIndex=2539,
                MainTerritoryIndex=39,AttachedTerritoryIndices=[39,34],
                Districts=[new(){DefinitionName=name,DistrictGuid=805,TileIndex=2540,Column=32,Row=33,
                    ConstructibleType="ExtensionDistrict",Unicity="OnePerTerritory",InactiveFlags="None"}],
                ConstructionQueue=[new(){QueueIndex=0,ConstructionId=51,DefinitionName=name,Category="ExtensionDistrict",
                    Unicity="OnePerTerritory",TargetTileIndex=2309,TargetColumn=29,TargetRow=30,FailureFlags="None"}]}];
            v.Map.HexTilesIncluded=true;
            v.Map.ExploredTerritories=[new(){TerritoryIndex=34,OwnerEmpireIndex=1,SettlementGuid=801,
                    SettlementStatus="City",SettlementCenterTileIndex=2539},
                new(){TerritoryIndex=39,OwnerEmpireIndex=1,SettlementGuid=801,SettlementStatus="City",SettlementCenterTileIndex=2539}];
            v.Map.ExploredHexTiles=[new(){TileIndex=2540,Column=32,Row=33,TerritoryIndex=39,VisibilityState="LiveVisible",
                    VisibleDistrictGuid=805,DistrictName=name},
                new(){TileIndex=2309,Column=29,Row=30,TerritoryIndex=34,VisibilityState="LiveVisible"}];
            return v;
        }
        string Read(EmpireCompleteHumanView v)=>LiveMapDatabase.MissingCatalogFacts(v,v.Settlements[0],name);
        run("SR37 district coverage binds active sites, queue order and the selected city",()=>{
            var v=View();var c=v.Settlements[0];
            string text=Read(v);
            Assert(text.Contains("F22 cityId=801 Extension_Era1_Babylon OnePerTerritory (2/2)") &&
                text.Contains("territory 34 queued at (29,30), queueIndex=0, constructionId=51") &&
                text.Contains("territory 39 built at (32,33), districtId=805") &&
                text.Contains("still pending") && !text.Contains("can build"),"missing partial proof "+text);
            c.ConstructionQueue[0].QueueIndex=1;
            c.ConstructionQueue.Insert(0,new(){QueueIndex=0,DefinitionName="Other",ConstructionId=60,TargetTileIndex=2308});
            Assert(Read(v).Contains("queueIndex=1, constructionId=51") && !Read(v).Contains("queueIndex=0, constructionId=51"),
                "retained stale queue index");
            c.ConstructionQueue.RemoveAt(1);
            Assert(Read(v).Contains("OnePerTerritory (1/2)") && !Read(v).Contains("territory 34 queued") &&
                Read(v).Contains("does not confirm a valid location"),"queued site treated as built");
            c.AvailableConstructions.Add(new(){DefinitionName=name,IsAvailable=true});
            Assert(!Read(v).Contains("OnePerTerritory"),"purported catalog gap after removal");
        });
        run("SR37 district coverage withholds ambiguous, hidden and stale rows",()=>{
            for(int i=0;i<19;i++)
            {
                var v=View();var c=v.Settlements[0];var q=c.ConstructionQueue[0];var d=c.Districts[0];
                switch(i)
                {
                    case 0: q.QueueIndex=3;break;
                    case 1: q.TargetColumn=30;break;
                    case 2: q.Unicity="OnePerCity";break;
                    case 3: q.FailureFlags="Unverified";break;
                    case 4: c.ConstructionQueue.Add(q);break;
                    case 5: d.Unicity=null;break;
                    case 6: c.Districts.Add(d);break;
                    case 7: d.Column=31;break;
                    case 8: v.Map.ExploredHexTiles[0].VisibleDistrictGuid=804;break;
                    case 9: v.Map.ExploredHexTiles[1].VisibilityState="ExploredFogged";break;
                    case 10: v.Map.ExploredTerritories[0].OwnerEmpireIndex=0;break;
                    case 11: v.Map.ExploredTerritories[1].SettlementGuid=802;break;
                    case 12: v.Map.ExploredTerritories[0].SettlementCenterTileIndex=2309;break;
                    case 13: v.Map.ExploredTerritories.Add(v.Map.ExploredTerritories[1]);break;
                    case 14: c.AttachedTerritoryIndices=[39];break;
                    case 15: v.Settlements.Add(c);break;
                    case 16: v.Meta.LoadId="";break;
                    case 17: v.UnavailableSections.Add("Domain4.Settlements");break;
                    case 18: v.Map.ExploredHexTiles[1].TerritoryIndex=39;break;
                }
                Assert(!Read(v).Contains("OnePerTerritory"),"exposed unverified placement "+i);
            }
        });
    }
}
