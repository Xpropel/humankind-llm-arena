using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunVacantTileTests(Action<string,Action> run)
    {
        RunClosingCashTests(run);
        RunClosingProcessionTests(run);
        RunSameNameReplacementTests(run);
        const string item="Extension_Base_Luxury";
        EmpireCompleteHumanView Site(bool later)
        {
            var v=FieldView(0);var m=v.Meta;m.GameId="g";m.LoadId="l";m.EmpireIndex=0;m.Turn=9;
            m.WorldWidth=76;m.WorldHeight=43;m.SandboxFrame=later?69:66;m.SeatObservationSequence=later?27:26;
            v.UnavailableSections.Clear();
            var e=v.Economy;e.FixedPointScale=1000;e.InfluenceStockRaw=2500;e.InfluenceStockExact=2.5m;
            e.MoneyStockRaw=later?20000:34000;e.MoneyStockExact=later?20:34;
            e.Resources=[new(){Name="Luxury25",MapResourceName="Resource25",IsStrategic=false,IsDiscovered=true,IsExtractionUnlocked=true,
                ProducedAccessCount=later?1:0,TotalAccessCount=later?1:0,TotalAccessCountExact=later?1:0}];
            v.Settlements=[new(){SettlementGuid=746,TileIndex=2501,Status="City",Column=69,Row=32,ObservedConstructionQueueLength=later?1:2,
                ConstructionQueue=[new(){ConstructionId=43,QueueIndex=later?0:1,DefinitionName=item,
                    TargetTileIndex=2730,TargetColumn=70,TargetRow=35}],
                DepositDevelopmentOptions=[new(){DepositIndex=98,TileIndex=2579,Column=71,Row=33,TerritoryIndex=30,
                    ResourceName="Resource25",NormalizedResourceId="Luxury25",IsStrategic=false,ExtractorDefinitionName=item,
                    ExtractionUnlocked=true,AlreadyExtracted=later,IsPlacementValid=false,IsAvailable=false}],
                Districts=later?[new(){DistrictGuid=1079,DefinitionName=item,TileIndex=2579,Column=71,Row=33,InactiveFlags="None",ExtractResource=true}]:[]}];
            if(!later)v.Settlements[0].ConstructionQueue.Insert(0,new(){ConstructionId=42,QueueIndex=0,DefinitionName=item,
                TargetTileIndex=2579,TargetColumn=71,TargetRow=33});
            v.Map.HexTilesIncluded=true;
            v.Map.ExploredHexTiles=[new(){TileIndex=2579,Column=71,Row=33,TerritoryIndex=30,VisibilityState="LiveVisible",
                DistrictName=later?item:"",VisibleDistrictGuid=later?1079UL:null,ResourceDepositIndex=98,ResourceDepositName="Resource25"}];
            v.Map.ExploredTerritories=[new(){TerritoryIndex=30,OwnerEmpireIndex=0,SettlementGuid=746,SettlementCenterTileIndex=2501}];
            return v;
        }
        OwnBuyoutCompletionDto Proof()=>new(){ActionId="test",GameId="g",LoadId="l",ViewerEmpireIndex=0,Turn=9,SettlementGuid=746,
            ConstructionId=42,TileIndex=2579,DefinitionName=item,OrderType="OrderBuyoutConstructionAt",OrderCurrencyType="Money",
            HasBeenBuyWith="Money",MoneyPaidExact=14,HasBeenBoughtOut=true,Completed=true,FailureFlags="None"};
        string Read(EmpireCompleteHumanView a,EmpireCompleteHumanView b,OwnBuyoutCompletionDto p)=>
            ObservedQueuedDistrict.OnVacantTile(a,b,a.Settlements[0],b.Settlements[0],p);
        (EmpireCompleteHumanView A,EmpireCompleteHumanView B) Retained()
        {
            var a=Site(false);var b=Site(true);
            a.Meta.CapturedAtUtc=DateTimeOffset.UnixEpoch.AddDays(1);
            b.Meta.CapturedAtUtc=a.Meta.CapturedAtUtc.AddMilliseconds(70);
            a.Meta.WorldSeed=b.Meta.WorldSeed=null;
            a.Settlements[0].Districts.Add(new(){DistrictGuid=1079,TileIndex=2579,Column=71,Row=33,
                DefinitionName="Exploitation",DistrictType="Exploitation",InactiveFlags="None"});
            b.Settlements[0].Districts[0].DistrictType="Extension";
            return (a,b);
        }
        string Conversion(EmpireCompleteHumanView a,EmpireCompleteHumanView b,OwnBuyoutCompletionDto p)=>
            ObservedQueuedDistrict.OnExploitationTile(a,b,a.Settlements[0],b.Settlements[0],p);
        (EmpireCompleteHumanView A,EmpireCompleteHumanView B) FaithPair()
        {
            var (a,b)=Retained();
            foreach(var v in new[]{a,b}){
                bool after=ReferenceEquals(v,b);
                v.Meta.NumberOfMajorEmpires=4;v.Meta.EmpireGuid=21;v.Meta.BridgeVersion="0.6.20";v.Meta.IsAlive=true;
                var city=v.Settlements[0];city.MainTerritoryIndex=30;city.Yields.Faith=59;
                city.LiveMeasures=new(){ExactYields=new(){Faith=59},SumOfFaithInSettlement=after?60:59,
                    SumOfFaithInSettlementExact=after?60:59};
                var region=v.Map.ExploredTerritories[0];
                region.SettlementStatus="City";region.Claimed=true;region.IsOwnedByCity=true;
                v.Map.ExploredHexTiles.Add(new(){VisibilityState="LiveVisible",TileIndex=2501,Column=69,Row=32,TerritoryIndex=30});
                city.Districts[0].Yields=new(){Faith=0};
                city.Districts.Add(new(){DistrictGuid=1101,DefinitionName="Extension_Retained",TileIndex=2502,
                    Column=70,Row=32,Yields=new(){Faith=after?41:40}});
                city.Districts.Add(new(){DistrictGuid=1102,DefinitionName="Extension_Remaining",TileIndex=2503,
                    Column=71,Row=32,Yields=new(){Faith=19}});
            }
            return (a,b);
        }
        string Faith(EmpireCompleteHumanView a,EmpireCompleteHumanView b)=>
            global::HumankindArena.CliHost.EnginePanelInspector.CurrentBuyoutFaith(a,b,a.Settlements[0],b.Settlements[0],2579);
        run("SR37 retained conversion keeps city and listed faith readings separate",()=>{
            var (a,b)=FaithPair();
            const string expected="\nCity 746, concurrent readings only. F69 | Faith/t field=59 | City total=60 | Sum of 3 shown district rows=60. Recheck 746:overview.";
            Assert(Conversion(a,b,Proof()).Contains("Purchased constructionId=42 districtId=1079",StringComparison.Ordinal) &&
                Faith(a,b)==expected,"retained conversion");
            b.Settlements[0].Districts.Reverse();
            Assert(Faith(a,b)==expected,"tile and district identity");
            b.Settlements[0].Districts.Add(new(){DistrictGuid=1103,DefinitionName="Exploitation",TileIndex=2504,
                Column=72,Row=32,Yields=new(){Faith=0}});
            Assert(Faith(a,b)==expected.Replace("3 shown","4 shown"),"existing added-row path");
        });
        run("SR37 retained faith rejects another site, invalid clock and mixed rosters",()=>{
            for(int i=0;i<20;i++){
                var (a,b)=FaithPair();var town=b.Settlements[0];var rows=town.Districts;
                switch(i){
                    case 0: rows[0].DistrictGuid++;break;
                    case 1: rows[1].DistrictGuid=1201;break;
                    case 2: rows[1].TileIndex=2504;rows[1].Column=72;break;
                    case 3: rows[1].DefinitionName="Extension_Changed";break;
                    case 4: rows[0].Yields.Faith=1;rows[1].Yields.Faith=40;break;
                    case 5: rows[1].Yields.Faith=42;rows[2].Yields.Faith=18;break;
                    case 6: town.LiveMeasures.SumOfFaithInSettlement=61;town.LiveMeasures.SumOfFaithInSettlementExact=61;break;
                    case 7: a.Settlements[0].LiveMeasures.SumOfFaithInSettlementExact=57;break;
                    case 8: a.Map.ExploredHexTiles[1].VisibilityState="ExploredFogged";break;
                    case 9: b.Map.ExploredHexTiles[0].VisibilityState="ExploredFogged";break;
                    case 10: b.Meta.LoadId="other";break;
                    case 11: b.Meta.SeatObservationSequence=a.Meta.SeatObservationSequence;break;
                    case 12: b.Meta.CapturedAtUtc=a.Meta.CapturedAtUtc;break;
                    case 13: b.Meta.EmpireIndex=1;break;
                    case 14: a.Map.ExploredTerritories[0].Claimed=false;break;
                    case 15: b.Map.ExploredTerritories[0].IsOwnedByCity=null;break;
                    case 16: b.Map.ExploredHexTiles[0].VisibleDistrictGuid=42;break;
                    case 17: b.Map.ExploredHexTiles.Add(b.Map.ExploredHexTiles[0]);break;
                    case 18: rows[1].Yields.Faith=null;break;
                    case 19: rows[1].Yields.Faith=40;town.LiveMeasures.SumOfFaithInSettlement=59;
                        town.LiveMeasures.SumOfFaithInSettlementExact=59;break;
                }
                Assert(Faith(a,b)=="","retained faith mutation "+i);
            }
        });
        run("SR37 retained district ID reports the purchased and remaining same-name locations separately",()=>{
            var (a,b)=Retained();
            const string expected="District (71,33) now Extension_Base_Luxury | Purchased constructionId=42 districtId=1079"+
                " | Next constructionId=43 at (70,35)";
            Assert(Read(a,b,Proof())=="" && Conversion(a,b,Proof())==expected+
                " | Luxury25 produced access 0 -> 1, total access 0 -> 1","retained site");
            b.Economy.Resources[0].TotalAccessCountExact=2;
            Assert(Conversion(a,b,Proof())==expected,"resource mismatch");
            a.Settlements[0].ConstructionQueue[1].DefinitionName=b.Settlements[0].ConstructionQueue[0].DefinitionName="Other";
            Assert(Conversion(a,b,Proof())==expected.Split(" | Next")[0],"spurious next");
        });
        run("SR37 retained district ID needs two clocks, unique conversion, owner, overlay and exact queue",()=>{
            for(int i=0;i<29;i++){
                var (a,b)=Retained();var p=Proof();var first=a.Settlements[0];var last=b.Settlements[0];
                var prior=first.Districts[0];var now=last.Districts[0];var start=a.Map.ExploredHexTiles[0];
                switch(i){
                    case 0:prior.DistrictGuid++;break;
                    case 1:prior.DefinitionName="Extension";break;
                    case 2:prior.DistrictType="Extension";break;
                    case 3:prior.InactiveFlags="Inactive";break;
                    case 4:prior.ExtractResource=true;break;
                    case 5:prior.Column++;break;
                    case 6:first.Districts.Add(prior);break;
                    case 7:now.DistrictType="Exploitation";break;
                    case 8:now.InactiveFlags="Inactive";break;
                    case 9:last.Districts.Add(now);break;
                    case 10:start.VisibleDistrictGuid=1079;break;
                    case 11:start.DistrictName="Exploitation";break;
                    case 12:start.VisibilityState="ExploredFogged";break;
                    case 13:a.Map.ExploredTerritories[0].OwnerEmpireIndex=1;break;
                    case 14:b.Map.ExploredTerritories[0].SettlementGuid=7;break;
                    case 15:b.Meta.CapturedAtUtc=a.Meta.CapturedAtUtc;break;
                    case 16:b.Meta.SeatObservationSequence=a.Meta.SeatObservationSequence;break;
                    case 17:a.Meta.WorldSeed=1;break;
                    case 18:b.Meta.SandboxFrame=a.Meta.SandboxFrame;break;
                    case 19:last.ConstructionQueue[0].TargetRow++;break;
                    case 20:last.ConstructionQueue[0].ConstructionId=42;break;
                    case 21:p.ConstructionId=43;break;
                    case 22:p.SettlementGuid=6;break;
                    case 23:first.Districts.Clear();break;
                    case 24:first.Districts.Add(new(){DistrictGuid=1079,TileIndex=2550});break;
                    case 25:first.Districts.Add(new(){DistrictGuid=18,TileIndex=2579});break;
                    case 26:a.Meta.CapturedAtUtc=default;break;
                    case 27:a.UnavailableSections.Add("Map");break;
                    case 28:b.Map.ExploredHexTiles[0].VisibilityState="Detected";break;
                }
                Assert(Conversion(a,b,p)=="","unbound conversion "+i);
            }
        });
        run("SR37 vacant district distinguishes the same-name next head and measured access",()=>{
            const string wanted="District (71,33) now Extension_Base_Luxury | Purchased constructionId=42 districtId=1079"+
                " | Next constructionId=43 at (70,35) | Luxury25 produced access 0 -> 1, total access 0 -> 1";
            Assert(Read(Site(false),Site(true),Proof())==wanted,"asset identity");
            var a=Site(false);var b=Site(true);b.Economy.Resources[0].TotalAccessCountExact=2;
            Assert(Read(a,b,Proof())==wanted.Split(" | Luxury25")[0],"invented access");
            b=Site(true);a.Settlements[0].DepositDevelopmentOptions[0].DepositIndex++;
            Assert(!Read(a,b,Proof()).Contains("access"),"switched deposit");
        });
        run("SR37 vacant district requires two visible clocks, matching roster, queue and target",()=>{
            for(int i=0;i<20;i++){
                var a=Site(false);var b=Site(true);var p=Proof();
                var city=a.Settlements[0];var done=b.Settlements[0];
                var from=a.Map.ExploredHexTiles[0];var to=b.Map.ExploredHexTiles[0];
                switch(i){
                    case 0: from.VisibilityState="ExploredFogged";break;
                    case 1: from.DistrictName="Exploitation";break;
                    case 2: from.VisibleDistrictGuid=7;break;
                    case 3: a.Map.ExploredHexTiles.Add(from);break;
                    case 4: to.VisibleDistrictGuid=8;break;
                    case 5: done.Districts.Add(done.Districts[0]);break;
                    case 6: city.Districts.Add(done.Districts[0]);break;
                    case 7: p.ConstructionId=43;break;
                    case 8: a.Meta.LoadId="x";break;
                    case 9: b.Meta.SeatObservationSequence=26;break;
                    case 10: city.ConstructionQueue[1].TargetRow++;break;
                    case 11: done.ConstructionQueue[0].ConstructionId=42;break;
                    case 12: city.ConstructionQueue[0].TargetColumn--;break;
                    case 13: a.Map.ExploredTerritories[0].SettlementGuid=2;break;
                    case 14: b.Map.ExploredTerritories[0].OwnerEmpireIndex=2;break;
                    case 15: done.ObservedConstructionQueueLength=2;break;
                    case 16: a.UnavailableSections.Add("Map");break;
                    case 17: b.Meta.SandboxFrame=a.Meta.SandboxFrame;break;
                    case 18: b.Map.HexTilesIncluded=false;break;
                    case 19: to.VisibilityState="Detected";break;
                }
                Assert(Read(a,b,p)=="","unbound district "+i);
            }
        });
    }
}
