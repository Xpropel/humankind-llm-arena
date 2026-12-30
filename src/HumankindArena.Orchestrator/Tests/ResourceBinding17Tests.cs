using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunResourceBinding17Tests(Action<string,Action> Run)
    {
        static EmpireCompleteHumanView Frame()
        {
            var v=new EmpireCompleteHumanView();
            v.Meta=new(){GameId="resources",LoadId="test",EmpireIndex=0,Turn=252,BridgeVersion="0.6.17",
                NumberOfMajorEmpires=4,WorldWidth=10,WorldHeight=10,IsAlive=true,
                KnownFameStandings=[new(){EmpireIndex=0,IsSelf=true},new(){EmpireIndex=1}]};
            v.Economy.Resources=[new(){Name="Strategic02",MapResourceName="Resource41",IsStrategic=true,
                IsDiscovered=true,HasAppeared=true,HaveGodAccess=false}];
            v.Map.HexTilesIncluded=true;
            v.Map.TotalWorldTiles=100;
            v.Map.ExploredTileCount=1;
            v.Map.ExploredHexTiles=[new(){TileIndex=1,Column=1,TerritoryIndex=7,VisibilityState="ExploredFogged",
                ResourceDepositName="Resource41",ResourceDepositIndex=0,BorderDistance=-1,TerrainType="TerrainType_Grass"}];
            v.Map.ExploredTerritories=[new(){TerritoryIndex=7,Claimed=true,Name="Coast",ExploredRatio=0.2f,
                ExploredResourceDeposits=[new(){TileIndex=1,Column=1,TerritoryIndex=7,DepositIndex=0,
                    ResourceName="Resource41",IsStrategic=true}]}];
            return v;
        }
        static void Reject(EmpireCompleteHumanView v)
        {
            try { PlayerViewBoundary.Check(v,0,"resources"); }
            catch(InvalidDataException){return;}
            throw new InvalidOperationException("Unverified resource reached the player frame.");
        }

        Run("ResourceBinding17. A unique current mapping links ledger, map and POI without guessing the ordinary number",()=>
        {
            var v=Frame();
            PlayerViewBoundary.Check(v,0,"resources");
            var keys=LiveMapDatabase.BuildAppearedResourceSet(v);
            Assert(LiveMapDatabase.RevealedResourceId("POI_ResourceDeposit41",keys)=="Strategic02" &&
                LiveMapDatabase.RevealedResourceId("Resource41",keys)=="Strategic02" &&
                LiveMapDatabase.IsResourceRevealed("Strategic02",keys) &&
                !LiveMapDatabase.IsResourceRevealed("Resource02",keys) &&
                !LiveMapDatabase.IsResourceRevealed("POI_ResourceDeposit02",keys),"Suffix became visibility.");
            var tile=v.Map.ExploredHexTiles.Single();
            Assert(LiveMapDatabase.TryGetRevealedHexDeposit(tile,keys,out var name,out _,out int deposit) &&
                name=="Strategic02" && deposit==0,"Known fogged resource or genuine index zero dropped.");
            foreach(string text in new[]{LiveMapDatabase.ExecuteMapPins(v,"strategics",null),
                LiveMapDatabase.ExecuteMapAtlas(v,"all",null),LiveMapDatabase.ExecuteMapHex(v,1,0,null,null,0)})
                Assert(text.Contains("Strategic02"),"Wrong map display ID: "+text);
        });
        Run("ResourceBinding17. One-sided, undiscovered, god, duplicate and conflicting rows cannot grant coordinates",()=>
        {
            foreach(Action<EmpireResourceStateDto> change in new Action<EmpireResourceStateDto>[]{
                r=>r.IsDiscovered=false,r=>r.HasAppeared=false,r=>r.HaveGodAccess=true,r=>r.MapResourceName="",r=>r.Name=""})
            {
                var v=Frame();change(v.Economy.Resources[0]);Reject(v);
                Assert(!LiveMapDatabase.IsResourceRevealed("Resource41",LiveMapDatabase.BuildAppearedResourceSet(v)),
                    "Partial proof revealed resource.");
            }
            foreach(var pair in new[]{("Strategic02","Resource41"),("Strategic02","Resource42"),
                ("Strategic03","Resource41"),("Resource41","Resource42")})
            {
                var v=Frame();
                v.Economy.Resources.Add(new(){Name=pair.Item1,MapResourceName=pair.Item2,HasAppeared=true,IsDiscovered=true});
                Reject(v);
                Assert(!LiveMapDatabase.IsResourceRevealed("Resource41",LiveMapDatabase.BuildAppearedResourceSet(v)),
                    "An ambiguous binding chose the first row.");
            }
        });
        Run("ResourceBinding17. Territory and cell must agree on the native identity and deposit slot",()=>
        {
            var v=Frame();
            var tile=v.Map.ExploredHexTiles.Single();
            var territory=v.Map.ExploredTerritories.Single();
            territory.ExploredResourceDeposits.Single().DepositIndex=1;
            Reject(v);
            territory.ExploredResourceDeposits.Clear();
            tile.ResourceDepositName="Resource02";Reject(v);
            tile.ResourceDepositName="";Reject(v);
            tile.ResourceDepositIndex=-1;tile.PoiName="POI_ResourceDeposit02";Reject(v);
            tile.PoiName="";PlayerViewBoundary.Check(v,0,"resources");
        });
        Run("ResourceBinding17. A live offer must match its unique resource type before validating its quantity",()=>
        {
            var v=Frame();
            var partner=new TradePartnerStateDto{Offers=[new(){ResourceType="Resource41",ResourceName="Strategic02",
                PurchasedCount=1,AvailableCount=2}]};
            v.Diplomacy.MajorRelations=[new(){OtherEmpireIndex=1,ExternalTrade=partner}];
            string? Check()=>SimulationOrderToolHandler.ValidateAgainstLiveState(new(){ActionType="trade_resource",
                Parameters=new(){["otherEmpireIndex"]="1",["resourceType"]="Resource02",["count"]="1"}},v);
            Assert(Check()?.Contains("TradeOfferNotFound")==true,"Another partner resource was selected by its suffix.");
            partner.Offers.Add(new(){ResourceType="Resource02",ResourceName="Luxury23",PurchasedCount=1,AvailableCount=2});
            Assert(Check()?.Contains("TradeCountEqualsCurrent")==true,"Correct live offer was ignored.");
            partner.Offers.Add(partner.Offers[1]);
            Assert(Check()?.Contains("TradeOfferNotFound")==true,"Ambiguous partner offer accepted.");
        });
        Run("ResourceBinding17. Archived names remain readable, with no authority in a current frame",()=>
        {
            var v=Frame();v.Meta.BridgeVersion="0.6.16";
            var row=v.Economy.Resources[0];row.MapResourceName="";row.IsDiscovered=false;
            Assert(LiveMapDatabase.IsResourceRevealed("Resource02",LiveMapDatabase.BuildAppearedResourceSet(v)),
                "A historical name was lost.");
            v.Meta.BridgeVersion="0.6.17";
            Assert(!LiveMapDatabase.IsResourceRevealed("Resource02",LiveMapDatabase.BuildAppearedResourceSet(v)),
                "An old inferred name crossed into current visibility.");
        });
    }
}
