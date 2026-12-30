using HumankindArena.Contracts;
using HumankindArena.CliHost;
namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunQueueScienceTests(Action<string,Action> run)
    {
        SettlementCompleteState Town()=>new(){Status="City",SettlementGuid=801,ScienceModeActive=true,CityFlags="ScienceMode",
            LiveMeasures=new(){ProductionNetAfterAffinityBonusesExact=33,ScienceNetAfterAffinityBonusesExact=80,
                ExactYields=new(){ProductionNetBeforeAffinityBonus=33,ScienceNetBeforeAffinityBonus=36,Industry=0,Money=11,Science=80}},
            ConstructionQueue=[new(){QueueIndex=0,ProductionCostExact=25,InvestedProductionExact=0},
                new(){QueueIndex=1,ProductionCostExact=15,InvestedProductionExact=0}]};
        run("SR37 construction during science diversion uses confirmed zero without removing queue controls",()=>{
            var v=FieldView(1);var c=Town();v.Settlements=[c];
            Assert(ConstructionQueueTiming.ExactCityRate(c)==0 && ConstructionQueueTiming.CityRate(c)==0 &&
                CityReadings.IndustryAfter(c)==33 && CityReadings.ScienceAfter(c)==80 && CityReadings.Money(c)==11,"source split");
            foreach(var x in c.ConstructionQueue){
                var row=ConstructionQueueTiming.For(x,c,v);
                Assert(row.Rate==0 && !row.Turns.HasValue && !row.Blocked,"false ETA or disabled queue");
            }
            c.LiveMeasures.ProductionNetAfterAffinityBonusesExact=null;
            Assert(ConstructionQueueTiming.ExactCityRate(c)==0,"missing modifier masked explicit zero");
            c.ScienceModeActive=false;c.CityFlags="None";c.LiveMeasures.ExactYields.Industry=33;
            Assert(ConstructionQueueTiming.ExactCityRate(c)==33 && ConstructionQueueTiming.For(c.ConstructionQueue[1],c,v).Turns==1,
                "reactivation");
        });
        run("SR37 construction during science diversion keeps unknown and contradictory inputs out of duration estimates",()=>{
            foreach(decimal? amount in new decimal?[]{null,1,33,-1}){
                var c=Town();c.LiveMeasures.ExactYields.Industry=amount;
                Assert(!ConstructionQueueTiming.ExactCityRate(c).HasValue &&
                    !ConstructionQueueTiming.For(c.ConstructionQueue[1],c,null).Turns.HasValue,"income "+amount);
            }
            var t=Town();t.IndustryModeActive=true;
            Assert(ConstructionQueueTiming.ExactCityRate(t)==null,"conflicting modes");
            t=Town();t.LiveMeasures.ExactYields=null;
            Assert(ConstructionQueueTiming.ExactCityRate(t)==null,"missing exact fields with science mode flag");
            t=Town();t.ScienceModeActive=false;
            Assert(ConstructionQueueTiming.ExactCityRate(t)==null,"conflicting science mode indicators");
            t=Town();t.CityFlags="Occupied, ScienceMode";
            Assert(ConstructionQueueTiming.ExactCityRate(t)==0,"mode flags");
            t.ScienceModeActive=false;t.CityFlags="IndustryMode";t.IndustryModeActive=true;
            t.LiveMeasures.ProductionNetAfterAffinityBonusesExact=100.001m;t.LiveMeasures.ExactYields.Industry=100.001m;
            Assert(ConstructionQueueTiming.ExactCityRate(t)==100.001m,"other ability");
        });
    }
}