using System.Text.Json;
using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunSettlementInputsTests(Action<string, Action> Run)
    {
        Run("Workforce shows job capacity and gains on one city's short page", () =>
        {
            var view = Batch2BaseView(1);
            var s = view.Settlements.Single();
            // T115, E0, Harappa. 42 population, all 38 jobs occupied.
            s.Population = 42;
            s.Workplaces = new()
            {
                new() { WorkplaceType = "Food", MaxSlots = 15, AssignedPopulation = 15, GainPerPopulation = 8 },
                new() { WorkplaceType = "Industry", MaxSlots = 12, AssignedPopulation = 12, GainPerPopulation = 6 },
                new() { WorkplaceType = "Money", MaxSlots = 6, AssignedPopulation = 6, GainPerPopulation = 6 },
                new() { WorkplaceType = "Science", MaxSlots = 5, AssignedPopulation = 5, GainPerPopulation = 6 }
            };
            string Panel(string id) => EnginePanelInspector.InspectPanel(view, "cities", id + ":workforce");
            string name = s.SettlementGuid.ToString();
            var text = Panel(name);
            Assert(text.Contains("Assigned=38 | Idle=4 | Vacancies=0 | Idle fitting open slots=0") &&
                   text.Contains("Food 15/15 | Open=0 | Per worker=8 | Base=120") &&
                   !text.Contains("Trade roads=") && !text.Contains("Build Catalog"), text);
            s.Workplaces[0].MaxSlots = 17;
            Assert(Panel(name).Contains("Idle fitting open slots=2"), "Open slots bound assignable idle population.");
            s.UiInputs = new() { AssignedPopulation = 37 };
            Assert(Panel(name).Contains("Idle and assignable counts unknown"), "A UI discrepancy needs reconciliation.");
            s.UiInputs = null;
            s.Workplaces.RemoveAt(0);
            Assert(Panel(name).Contains("Idle and assignable counts unknown"), "Truncation cannot invent idle citizens.");
            Assert(!Panel("UnknownCityId").Contains("Industry 12/12"), "Missing targets must not expand to every settlement.");
        });

        Run("Own settlement UI values survive serialization and distinguish inactive mode from zero duration", () =>
        {
            var view = Batch2BaseView(1);
            var s = view.Settlements.Single();
            s.Status = "City";
            s.ScienceModeActive = true;
            s.ProductionNetBeforeAffinityBonus = 41.5f;
            s.ScienceNetBeforeAffinityBonus = 30;
            s.MaxPopulationGainedPerTurn = 1;
            s.UiInputs = new()
            {
                AssignedPopulation = 5, TradeRoadCount = 0, ExtensionDistrictsInConstructionCount = 2,
                DistanceWithCapital = 11, AffinityModeRemainingActiveDuration = 0,
                FortificationImprovementDefinitionName = "FixtureWall", CanAbsorbAnyCitiesFailures = "FixtureAbsorb",
                CanBeAttachedToAnyCityFailures = "NotForCity"
            };
            view.Settlements[0] = JsonSerializer.Deserialize<SettlementCompleteState>(JsonSerializer.Serialize(s))!;
            string target = s.SettlementGuid + ":workforce";
            var text = EnginePanelInspector.InspectPanel(view, "cities", target);
            foreach (var item in new[] { "Trade roads=0", "Capital distance=11", "Remaining turns=0",
                "Science before affinity=30", "Maximum population gained per turn=1", "Extensions in construction=2",
                "FixtureWall", "FixtureAbsorb" })
                Assert(text.Contains(item), "Missing " + item + " in " + text);
            Assert(!text.Contains("NotForCity"), text);
            Assert(Batch2Prompt(view).Contains("Science before affinity=30"), "Turn also shows the pre-conversion rate.");
            view.Settlements[0].ScienceModeActive = false;
            view.Settlements[0].IndustryModeActive = false;
            view.Settlements[0].MoneyModeActive = false;
            Assert(!EnginePanelInspector.InspectPanel(view, "cities", target).Contains("Remaining turns="), "Inactive mode.");
        });

        Run("Settlement counts use the empire UI rather than inferring occupation from the city cap", () =>
        {
            var view = Batch2BaseView(1);
            view.Economy.CityCountingTowardCap = 3;
            view.Economy.CityCounts = new()
            {
                SettlementCount = 7, CityCount = 3, CityInConstructionCount = 2, OccupiedCityCount = 0, CapturedCityCount = 1
            };
            foreach (var text in new[] { EnginePanelInspector.InspectPanel(view, "economy", null), Batch2Prompt(view) })
            {
                Assert(text.Contains("UI controlled cities=3, settlements=7, in construction=2, occupied home=0, captured foreign=1"), text);
                Assert(!text.Contains("WarOccupiedCitiesStillCounted="), "A city cap gap cannot overwrite UI counts.");
            }
        });
    }
}
