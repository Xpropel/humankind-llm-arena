using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunUpgradeReadings276(Action<string,Action> run)
    {
        const string faith=" At F55 the city's district faith field is 0. The 2 shown district rows sum to 9."+
            " The separate city total is 9. The field and rows differ. Refresh the city before using this rate.";
        const string lag=" At F55 the new city shows population 5. Your listed city populations sum to 174, but the empire field shows 169. Refresh before using the total.";
        const string normal=" F52 to F55, settlement 4723 population 2 (camp) to 5 (city). City population across your empire 169 to 174, excluding camps.";
        static EmpireCompleteHumanView View(bool after)
        {
            int f=after?55:52;
            var v=FieldView(2);
            v.Meta.IsAlive=true;v.Meta.EmpireGuid=16;v.Meta.Turn=55;v.Meta.BridgeVersion="0.6.20";
            v.Meta.WorldSeed=null;v.Meta.SandboxFrame=f;v.Meta.SeatObservationSequence=after?40:39;
            v.Meta.ObservationSequence=100+f;v.Meta.CapturedAtUtc=DateTimeOffset.UnixEpoch.AddSeconds(f);
            v.UnavailableSections=[];v.Economy.FixedPointScale=1000;v.Economy.TotalCitiesPopulation=169;
            v.Economy.CityCounts=new(){Turn=55,ViewerEmpireIndex=2,SandboxFrame=f,SettlementCount=2,CityCount=after?2:1};
            v.Settlements=[];v.Map.ExploredTerritories=[];v.Map.ExploredHexTiles=[];
            foreach(int i in new[]{0,1})
            {
                string state=i==0 && !after?"Camp":"City";int n=i==1?169:after?5:2;
                ulong id=i==0?4723UL:736UL;
                v.Settlements.Add(new(){SettlementGuid=id,TileIndex=i,Column=i,Row=0,MainTerritoryIndex=i,Status=state,
                    Population=n,AttachedTerritoryIndices=[i],Yields=new(){Faith=0},
                    LiveMeasures=new(){ExactYields=new(){Population=n,Faith=0},SumOfFaithInSettlementExact=9m,SumOfFaithInSettlement=9},
                    Districts=[new(){DistrictGuid=10,TileIndex=0,Column=0,Row=0,Yields=new(){Faith=4}},
                               new(){DistrictGuid=12,TileIndex=2,Column=2,Row=0,Yields=new(){Faith=5}}]});
                v.Map.ExploredTerritories.Add(new(){TerritoryIndex=i,OwnerEmpireIndex=2,SettlementGuid=id,
                    SettlementCenterTileIndex=i,SettlementStatus=state,IsOwnedByCity=i!=0,Claimed=true});
                v.Map.ExploredHexTiles.Add(new(){TileIndex=i,Column=i,Row=0,TerritoryIndex=i,VisibilityState="LiveVisible"});
            }
            v.Settlements[1].Districts=[];
            return v;
        }
        static string Render(EmpireCompleteHumanView a,EmpireCompleteHumanView b)=>
            SimulationOrderToolHandler.UpgradeResidents(a,b,a.Settlements[0],b.Settlements[0]);
        run("R276. A stale empire population counter does not hide a split in the new city's own readings",()=>
        {
            var a=View(false);var b=View(true);
            Assert(Render(a,b)==faith+lag,"Lost the two separate observations.");
            b.Map.ExploredTerritories[0].IsOwnedByCity=true;
            Assert(Render(a,b)==faith+lag,"The map type flag was mistaken for the owner.");
            b.Economy.TotalCitiesPopulation=174;
            Assert(Render(a,b)==normal+faith,"The previously complete reading changed.");
            b.Settlements[0].LiveMeasures.ExactYields.Faith=9;
            b.Settlements[0].Yields.Faith=9;
            Assert(Render(a,b)==normal+" This city's net faith from districts at F55 is 9.","Equal values should not trigger a disagreement.");
            b.Economy.TotalCitiesPopulation=169;
            Assert(Render(a,b)==lag,"An unsupported single-field note was added.");
        });
        run("R276. Only the target with two owned observations may report the conversion",()=>
        {
            foreach(Action<EmpireCompleteHumanView> mutate in new Action<EmpireCompleteHumanView>[]{
                v=>v.Meta.LoadId+="x",v=>v.Meta.GameId+="x",v=>v.Meta.EmpireIndex++,v=>v.Meta.EmpireGuid++,
                v=>v.Meta.ObservationSequence=152,v=>v.Meta.SeatObservationSequence=39,
                v=>v.Meta.SandboxFrame=52,v=>v.Meta.CapturedAtUtc=DateTimeOffset.UnixEpoch.AddSeconds(52),
                v=>v.Meta.Turn++,v=>v.Meta.WorldWidth++,v=>v.Meta.IsAlive=false,v=>v.UnavailableSections.Add("Map"),
                v=>v.Settlements[0].Status="Evolving",v=>v.Settlements[1].SettlementGuid=4723,
                v=>v.Settlements[0].TileIndex=2,v=>v.Settlements[0].MainTerritoryIndex=1,
                v=>v.Map.ExploredTerritories[0].OwnerEmpireIndex=1,v=>v.Map.ExploredTerritories[0].SettlementGuid=945,
                v=>v.Map.ExploredTerritories.Add(v.Map.ExploredTerritories[0]),
                v=>v.Map.ExploredHexTiles[0].VisibilityState="Detected",v=>v.Economy.FixedPointScale=100,
                v=>v.Settlements[0].AttachedTerritoryIndices.Add(0)})
            {
                var a=View(false);var b=View(true);mutate(b);
                Assert(Render(a,b)=="","Another scope received a city note.");
            }
        });
        run("R276. Unknown, unrelated or ambiguous population readings never become an attributed change",()=>
        {
            foreach(Action<EmpireCompleteHumanView> mutate in new Action<EmpireCompleteHumanView>[]{
                v=>v.Economy.TotalCitiesPopulation=0,v=>v.Economy.TotalCitiesPopulation=170,
                v=>v.Economy.CityCounts.SettlementCount=1,v=>v.Economy.CityCounts.ViewerEmpireIndex=0,
                v=>v.Economy.CityCounts.CityCount=1,v=>v.Economy.CityCounts.CityCount=null,
                v=>v.Settlements.RemoveAt(1),
                v=>v.Economy.CityCounts.SandboxFrame=54,v=>v.Settlements[1].Population=170,
                v=>v.Settlements[1].LiveMeasures.ExactYields.Population=170,
                v=>v.Settlements[0].LiveMeasures.ExactYields.Population=null,
                v=>v.Settlements[1].Status="Evolving",v=>v.Map.ExploredTerritories[1].OwnerEmpireIndex=0,
                v=>v.Settlements[1].AttachedTerritoryIndices.Add(0),v=>v.Settlements[0].LiveMeasures.ExactYields.Population=5.1m})
            {
                var a=View(false);var b=View(true);mutate(b);
                Assert(Render(a,b)==faith,"The local split must survive an unrelated population conflict.");
            }
        });
        run("R276. Unknowns are not zero and a city total is independent of listed district rows",()=>
        {
            var a=View(false);var b=View(true);
            b.Settlements[0].LiveMeasures.SumOfFaithInSettlementExact=null;
            Assert(Render(a,b)==faith.Replace(" The separate city total is 9.","")+lag,"Missing aggregate synthesized.");
            b.Settlements[0].LiveMeasures.SumOfFaithInSettlementExact=0;b.Settlements[0].LiveMeasures.SumOfFaithInSettlement=0;
            Assert(Render(a,b)==faith.Replace("total is 9.","total is 0.")+lag,"Lost a measured zero.");
            foreach(Action<SettlementCompleteState> mutate in new Action<SettlementCompleteState>[]{
                s=>s.Yields.Faith=null,s=>s.Yields.Faith=1,s=>s.LiveMeasures.ExactYields.Faith=null,
                s=>s.Districts[1].Yields.Faith=null,s=>s.Districts[1].Yields.Faith=-1,
                s=>s.Districts[1].Yields.Faith=float.NaN,s=>s.Districts[1].Yields.Faith=.0001f,
                s=>s.Districts[1].DistrictGuid=10,s=>s.Districts[1].TileIndex=0,s=>s.Districts[1].Column=4,
                s=>s.Districts[1].DistrictGuid=0,s=>s.Districts.Clear()})
            {
                b=View(true);mutate(b.Settlements[0]);
                Assert(Render(a,b)==lag,"Missing or conflicting measurements gave a split.");
            }
        });
    }
}
