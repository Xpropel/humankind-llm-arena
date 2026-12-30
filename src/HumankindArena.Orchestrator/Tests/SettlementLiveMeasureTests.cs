using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunSettlementLiveMeasureTests(Action<string, Action> Run)
    {
        RunProcessionFieldRead275(Run);
        Run("R281.Units. Keep a measured upkeep and distinguish missing, zero and positive counts",()=>{
            var v=BuildBaseEra1View();
            v.Meta.BridgeVersion="0.6.20";v.Meta.NumberOfMajorEmpires=4;
            var city=v.Settlements[0];
            city.LiveMeasures=new(){MilitaryConsumption=2,MilitaryConsumptionExact=2m};
            city.GrowthNet=10;city.FoodProduced=32;city.PopulationConsumption=20;
            void Check(decimal? units,string expected,int projected)
            {
                v.Economy.TotalUnitsCountExact=units;
                v.Economy.TotalArmiesPopulation=projected;
                var panel=EnginePanelInspector.InspectPanel(v,"cities","791");
                // The modern charter is the in-memory digest. No manuals or run directory.
                var prompt=TurnPromptAssembler.Assemble(v,null!).PromptMarkdown;
                string key="ArmyFoodUpkeep=`-2.0` (EmpireArmiesPop=`"+expected+"`)";
                Assert(panel.Contains(key) && prompt.Contains(key),"Missing standing-unit source became a numeric claim.");
                Assert(panel.Contains("Empire Army Food Upkeep Note")== (expected=="4"),"An unmeasured army count triggered the header.");
            }
            Check(null,"?",0);Check(null,"?",11);Check(0m,"0",11);Check(4m,"4",11);
            Check(-1m,"?",3);Check(0.25m,"?",3);Check(int.MaxValue,"?",3);
            v.UnavailableSections.Add("Domain3.Economy");Check(4m,"?",0);
            Assert(EnginePanelInspector.ResolveLiveArmiesPopulation(v)==0 &&
                EnginePanelInspector.FormatFoodReconciliationSuffix(city,4)==", ArmyFoodUpkeep=`-2.0` (EmpireArmiesPop=`4`)",
                "The public compatibility formatter and old count resolver are still available.");
        });
        Run("SR37 Faith distinguishes a delayed city field, the listed rows and the city total",()=>{
            var v=BuildBaseEra1View();var c=v.Settlements[0];
            c.Status="City";c.SettlementGuid=801;c.OwnDistrictsTotalCount=1;
            c.LiveMeasures=new(){ExactYields=new(){Faith=3m},SumOfFaithInSettlementExact=12m};
            c.Yields.Faith=3;
            c.Districts=[new(){DistrictGuid=6,TileIndex=4,Column=4,Row=0,Yields=new(){Faith=3}},
                new(){DistrictGuid=7,TileIndex=5,Column=5,Row=0,Yields=new(){Faith=6}}];
            string Panel()=>EnginePanelInspector.InspectPanel(v,"cities","801");
            var first=Panel();
            Assert(first.Contains("Faith=`+12/t` (city total), FaithNetFromDistricts=`+3/t` (city field)") &&
                first.Contains("shown district rows (2) sum=`+9/t`") && first.Contains("City field differs"),"Asynchronous meters.");
            c.LiveMeasures.ExactYields.Faith=9m;c.Yields.Faith=9;
            Assert(Panel().Contains("sum=`+9/t`") && !Panel().Contains("City field differs"),"Recovered meters.");
            c.Districts[1].DistrictGuid=6;
            Assert(!Panel().Contains("shown district rows"),"Repeated district.");
            c.Districts[1].DistrictGuid=7;c.Districts[1].Yields.Faith=null;
            Assert(!Panel().Contains("shown district rows"),"Missing district value.");
            c.Districts[1].Yields.Faith=0;c.Districts[0].Yields.Faith=0;
            Assert(Panel().Contains("shown district rows (2) sum=`0/t`"),"Observed zero.");
        });
        Run("Live settlement measures follow end-turn stock and viewer-owned city followers", () =>
        {
            var v = BuildBaseEra1View();
            var city = v.Settlements[0];
            city.SettlementGuid = 411;
            city.Status = "City";
            city.GrowthStock = 45f;
            city.GrowthLimit = 62f;
            city.GrowthNet = 100f;
            city.Yields.Faith = 3f;
            city.StabilityCurrent = 35f;
            city.CurrentPublicOrderState = "Unrest";
            city.IsInCrisis = true;
            v.Economy.PublicOrderCrisisThreshold = 37f;
            v.Economy.PublicOrderEcstaticThreshold = 78f;
            v.Religion.StateReligionIndex = 5;
            v.Religion.KnownReligions = new() { new() { ReligionIndex = 5, FollowersCount = 0 } };
            Assert(EnginePanelInspector.FormatProcessionZeroFollowerWarning(v, city, false) == "",
                "An empire-wide count must not fill a missing city count.");
            city.LiveMeasures = new SettlementLiveMeasuresDto
            {
                GrowthGainOrLoss = 0, GrowthGain = 5, GrowthLoss = 0,
                FollowerCount = 7, NonFollowerCount = 1, SumOfFaithInSettlement = 21,
                PublicOrderGain = -3, PublicOrderMaximum = 85, MilitaryConsumption = 4
            };
            string Panel() => EnginePanelInspector.InspectPanel(v, "cities", "411");
            var first = Panel();
            Assert(first.Contains("Box `45/62`") && first.Contains("StockDelta=`+5/t`") &&
                first.Contains("~`4`t to +1 Pop") && first.Contains("StateReligionFollowers=`7`") &&
                first.Contains("Faith=`+21/t`") && first.Contains("FaithNetFromDistricts=`+3/t`") &&
                first.Contains("Current change (points/t)=-3") && first.Contains("ArmyFoodUpkeep=`-4.0`") &&
                first.Contains("Unrest") && EnginePanelInspector.FormatProcessionZeroFollowerWarning(v, city, false) == "",
                $"Measured city food, stability and religion must reach the player panel independently of raw food or empire totals. Got {first}");
            city.LiveMeasures.GrowthGain = 0;
            city.LiveMeasures.GrowthLoss = -9;
            city.LiveMeasures.FollowerCount = 0;
            city.LiveMeasures.SumOfFaithInSettlement = 0;
            string second = Panel();
            Assert(second.Contains("~`6`t to `-1` Pop loss") && second.Contains("wraps GrowthStock `+62`") &&
                second.Contains("Faith=`0/t`") && !second.Contains("Followers=`7`") &&
                EnginePanelInspector.FormatProcessionZeroFollowerWarning(v, city, true).Contains("0 State Religion Followers"),
                "A new frame must clear prior values and exact zero stock must survive one more turn.");
            city.LiveMeasures.GrowthLoss = 0;
            string paused = Panel();
            Assert(paused.Contains("StockDelta=`0/t`") && !paused.Contains("t to +1 Pop") && !paused.Contains("t to `-1` Pop"),
                "A measured zero stock change must override an apparent food surplus.");
            city.StabilityTarget = 85f;
            city.StabilityBreakdown = new()
            {
                new() { Label = "Settlement", Gain = 32 },
                new() { Label = "District", Gain = 61 },
                new() { Label = "ClampMax", Gain = -8 }
            };
            var (header, entries) = EnginePanelInspector.FormatStabilityBreakdownWithUncapped(city);
            Assert(header.Contains("Uncapped=`93%`") && header.Contains("buffer above 85% cap") &&
                   entries.Contains("SettlementBase: `+32`") && entries.Contains("CapClamp_85%: `-8`"),
                "A city with non-standard base and ceiling must preserve the engine's clamp and gains.");
            city.LiveMeasures = null;
            city.StabilityBreakdown = new() { new() { Label = "Settlement", Gain = 13 } };
            Assert(EnginePanelInspector.FormatStabilityBreakdownWithUncapped(city).UncappedHeader.Contains("unavailable"),
                "An older merged modifier does not identify the pre-clamp value.");
        });
    }
}
