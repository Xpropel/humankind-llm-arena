using HumankindArena.Contracts;
using HumankindArena.PlayerScope;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunExtractorObservationChecks(Action<string,Action> run)
    {
        const string item="Extension_Base_Luxury";
        EmpireCompleteHumanView Site(bool later)
        {
            var v=FieldView(3);var m=v.Meta;m.GameId="g";m.LoadId="l";m.EmpireIndex=3;m.Turn=6;
            m.WorldWidth=76;m.WorldHeight=48;m.SandboxFrame=later?1067:1064;m.SeatObservationSequence=later?298:297;
            v.UnavailableSections.Clear();
            var e=v.Economy;e.FixedPointScale=1000;e.InfluenceStockRaw=later?9000:18000;e.InfluenceStockExact=later?9:18;
            e.MoneyStockRaw=12000;e.MoneyStockExact=12;
            e.Resources=[new(){Name="Luxury16",MapResourceName="Resource16",IsStrategic=false,IsDiscovered=true,IsExtractionUnlocked=true,
                ProducedAccessCount=later?3:0,TotalAccessCount=later?3:0,TotalAccessCountExact=later?3:0}];
            v.Settlements=[new(){SettlementGuid=926,TileIndex=1189,Status="Camp",Column=49,Row=15,
                DepositDevelopmentOptions=[new(){DepositIndex=43,TileIndex=1337,Column=45,Row=17,TerritoryIndex=45,
                    ResourceName="Resource16",NormalizedResourceId="Luxury16",IsStrategic=false,ExtractorDefinitionName=item,
                    ExtractionUnlocked=true,IsInSettlementCatalog=true,CatalogMatchCount=1,SimulationCatalogMatchCount=1,
                    IsAvailable=true,IsPlacementValid=!later,FailureFlags="None",FullFailureFlags="None",PlacementFailureFlags="None",
                    AlreadyExtracted=later,InfluenceInstantCost=0,InfluenceBuyoutCost=9,InfluenceTotalCost=9,InfluenceTotalExact=9,
                    MoneyInstantCost=0,MoneyBuyoutCost=33,MoneyTotalCost=33,MoneyTotalExact=33,PopulationInstantCost=0,PopulationCost=1,
                    CanAffordInfluence=true,CanAffordMoney=false,CanAffordPopulation=false,
                    CanBuyWithMoney=false,CanBuyWithInfluence=true,CanBuyWithPopulation=false}],
                Districts=later?[new(){DistrictGuid=933,DefinitionName=item,TileIndex=1337,Column=45,Row=17,InactiveFlags="None",ExtractResource=true}]:[]}];
            v.Map.HexTilesIncluded=true;
            v.Map.ExploredHexTiles=[new(){TileIndex=1337,Column=45,Row=17,TerritoryIndex=45,VisibilityState=later?"LiveVisible":"ExploredFogged",
                DistrictName=later?item:"",VisibleDistrictGuid=later?933UL:null,ResourceDepositIndex=43,ResourceDepositName="Resource16"}];
            v.Map.ExploredTerritories=[new(){TerritoryIndex=45,OwnerEmpireIndex=3,SettlementGuid=926,SettlementCenterTileIndex=1189}];
            return v;
        }
        GameActionCommandDto Submit()=>new(){ActionType="buyout_available_construction",ActionId="test",
            Parameters=new(){["settlementGuid"]="926",["tileIndex"]="1337",["constructibleName"]=item,["currency"]="Influence",
                ["review"]=OutpostPurchase.Review(3,6,926,Site(false).Settlements[0].DepositDevelopmentOptions[0],"Influence")}};
        OwnBuyoutCompletionDto Proof()=>new(){ActionId="test",GameId="g",LoadId="l",ViewerEmpireIndex=3,Turn=6,SettlementGuid=926,
            ConstructionId=34,TileIndex=1337,DefinitionName=item,OrderType="OrderBuyoutAvailableConstruction",OrderCurrencyType="Influence",
            HasBeenBuyWith="Influence",MoneyPaidExact=0,InfluencePaidExact=9,HasBeenBoughtOut=true,Completed=true,FailureFlags="None"};
        run("SR37 extractor receipt separates the chosen tile from its camp and the resource balance from the payment",()=>
        {
            var after=Site(true);var before=Site(false);var command=Submit();var receipt=Proof();
            var note=ObservedExtractor.Detail(command,receipt,before,after);
            Assert(note==" Observed Luxury16 at (45,17) districtId=933. F1064 -> F1067 produced access 0 -> 3, "+
                "total access 0 -> 3. Empire balances (all changes) Influence 18 -> 9, Money 12 -> 12.","Wrong site or funds.");
            after.Economy.InfluenceStockRaw=11000;after.Economy.InfluenceStockExact=11;
            after.Economy.Resources[0].TotalAccessCount=5;after.Economy.Resources[0].TotalAccessCountExact=5;
            note=ObservedExtractor.Detail(command,receipt,before,after);
            Assert(note.Contains("produced access 0 -> 3, total access 0 -> 5") && note.Contains("Influence 18 -> 11") &&
                !note.Contains("payment") && receipt.InfluencePaidExact==9,"Conflated totals and local payment.");
        });
        run("SR37 extractor receipt rejects missing fields, duplicate records, stale frames and non-visible facilities",()=>
        {
            foreach(var bad in new Action<EmpireCompleteHumanView>[]{
                v=>v.Meta.EmpireIndex=2,v=>v.Meta.SandboxFrame=1064,v=>v.Meta.LoadId="copy",v=>v.Meta.SeatObservationSequence=null,
                v=>v.Map.ExploredHexTiles[0].VisibilityState="ExploredFogged",v=>v.Map.ExploredHexTiles[0].VisibleDistrictGuid=123,
                v=>v.Map.ExploredHexTiles[0].ResourceDepositName="Resource03",v=>v.Map.ExploredTerritories[0].OwnerEmpireIndex=2,
                v=>v.Settlements[0].DepositDevelopmentOptions[0].AlreadyExtracted=false,
                v=>v.Settlements[0].Districts[0].InactiveFlags="Unknown",v=>v.Settlements[0].Districts[0].ExtractResource=null,
                v=>v.Settlements[0].Districts.Add(v.Settlements[0].Districts[0]),
                v=>v.Economy.Resources.Add(v.Economy.Resources[0]),v=>v.Economy.Resources[0].ProducedAccessCount=null,
                v=>v.Economy.Resources[0].TotalAccessCount=5,v=>v.Economy.MoneyStockRaw=null,v=>v.Economy.InfluenceStockRaw=8999})
            {var post=Site(true);bad(post);Assert(ObservedExtractor.Detail(Submit(),Proof(),Site(false),post)=="","Invalid site promoted.");}
            foreach(var bad in new Action<OwnBuyoutCompletionDto>[]{
                p=>p.SettlementGuid=757,p=>p.ActionId="other",p=>p.MoneyPaidExact=null,p=>p.Completed=false,
                p=>p.TileIndex=1338,p=>p.OrderCurrencyType="Money",p=>p.ViewerEmpireIndex=2,p=>p.Turn=7})
            {var ticket=Proof();bad(ticket);Assert(ObservedExtractor.Detail(Submit(),ticket,Site(false),Site(true))=="","Wrong receipt.");}
            var cmd=Submit();cmd.Parameters["review"]="old";
            Assert(ObservedExtractor.Detail(cmd,Proof(),Site(false),Site(true))=="","Stale review.");
        });
    }
}
