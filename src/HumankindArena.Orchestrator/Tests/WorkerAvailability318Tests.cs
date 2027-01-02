using System.Text.Json;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using Sim = HumankindArena.Orchestrator.Tools.SimulationOrderToolHandler;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunWorkerAvailability318Tests(Action<string, Action> run)
    {
        const string tool = "city_workers";
        const string none = "NoWorkplaceSlots";
        const string blocked = "NoValidSameCityWorkerTransfer";

        static SettlementCompleteState City(ulong id) => new()
        {
            SettlementGuid = id, Name = "City", Status = "City", CityFlags = "None",
            TileIndex = (int)(id - 701), Column = (int)(id - 701), Row = 0,
            Population = 1, PopulationLimit = 2, UiInputs = new() { AssignedPopulation = 1 },
            Workplaces =
            [
                new() { WorkplaceType = "Food", AssignedPopulation = 1, MaxSlots = 1 },
                new() { WorkplaceType = "Industry", AssignedPopulation = 0, MaxSlots = 1 },
                new() { WorkplaceType = "Money", AssignedPopulation = 0, MaxSlots = 0 },
                new() { WorkplaceType = "Science", AssignedPopulation = 0, MaxSlots = 0 }
            ]
        };

        static EmpireCompleteHumanView Page(params SettlementCompleteState[] settlements)
        {
            var view = TacticalView();
            view.Meta.BridgeVersion = "0.6.20";
            view.Meta.IsAlive = true;
            view.Military.ActiveBattles.Clear();
            view.Settlements = [.. settlements];
            return view;
        }

        static string Menu(EmpireCompleteHumanView view, string? excluded = null)
        {
            var palette = EmpireTurnToolSession.PlayerPalette(view, new HashSet<string>(), manual: false, replies: false);
            int index = palette.ActiveToolNames.IndexOf(tool);
            if (excluded != null)
            {
                Assert(index < 0 && palette.ExcludedToolsWithReason.TryGetValue(tool, out var reason) && reason == excluded,
                    "The worker menu was offered or excluded for the wrong reason.");
                return string.Empty;
            }
            Assert(index >= 0 && !palette.ExcludedToolsWithReason.ContainsKey(tool), "The worker menu was lost.");
            var fn = JsonSerializer.SerializeToNode(palette.OpenAiTools[index])!["function"]!;
            Assert(fn["name"]!.GetValue<string>() == tool, "The worker menu and its definition diverged.");
            return fn["parameters"]!["properties"]!["job"]!["description"]!.GetValue<string>();
        }

        run("R318 worker availability tolerates missing settlements at the worker predicate", () =>
        {
            var view = Page();
            view.Settlements = null!;
            Assert(ActionAvailabilityEvaluator.EvaluateToolAvailability(tool, view) == (false, none),
                "A missing settlement table provided workplace capacity.");
            view.Settlements = [null!];
            Assert(ActionAvailabilityEvaluator.EvaluateToolAvailability(tool, view) == (false, none),
                "An absent settlement provided workplace capacity.");
            var gap = City(701);
            gap.Workplaces = null!;
            view.Settlements.Add(gap);
            Assert(ActionAvailabilityEvaluator.EvaluateToolAvailability(tool, view) == (false, none),
                "An absent settlement or workplace table was dereferenced during fallback.");
            view.Settlements.Add(City(702));
            Assert(ActionAvailabilityEvaluator.EvaluateToolAvailability(tool, view) == (true, "HasWorkplaceSlots"),
                "A missing settlement hid a valid city.");
        });

        run("R318 worker palette never borrows capacity from a camp or a blocked sibling", () =>
        {
            var city = City(701);
            var camp = City(702);
            camp.Status = "Camp";
            Menu(Page(camp), none);
            city.Workplaces = null!;
            Menu(Page(city), none);
            Menu(Page(camp, city), none);
            city.Workplaces = [];
            Menu(Page(city, camp), none);
            city.Workplaces = [null!, null!, null!, null!];
            Menu(Page(city, camp), none);
            var full = City(703);
            full.Workplaces[1].MaxSlots = 0;
            Menu(Page(full, city), none);
        });

        run("R318 worker palette keeps partial city evidence without inventing a transfer limit", () =>
        {
            var city = City(701);
            city.Workplaces[0] = null!;
            string note = Menu(Page(city));
            Assert(note.Contains("701(occ=?, vac=?, maxMov=?)", StringComparison.Ordinal) &&
                   !note.Contains("food>industry", StringComparison.Ordinal),
                "A missing row supplied a transfer or a numeric limit.");
            city = City(701);
            city.Workplaces[0].MaxSlots = null;
            Assert(Menu(Page(city)).Contains("701(occ=?, vac=?, maxMov=?)", StringComparison.Ordinal),
                "The partial-capacity menu lost its unknown limit.");
            var partial = City(701);
            partial.Workplaces[1].AssignedPopulation = null;
            string partialNote = Menu(Page(partial));
            Assert(partialNote.Contains("701(occ=?, vac=?, maxMov=?)", StringComparison.Ordinal) &&
                   !partialNote.Contains("food>industry", StringComparison.Ordinal),
                "A missing assignment became an empty job or a numeric transfer budget.");
            partial.Workplaces[0].MaxSlots = null;
            Assert(Menu(Page(partial)).Contains("701(occ=?, vac=?, maxMov=?)", StringComparison.Ordinal),
                "Partial capacity and a separate unknown headcount supplied a total.");
            city.Workplaces[1].MaxSlots = float.PositiveInfinity;
            Assert(ActionAvailabilityEvaluator.EvaluateToolAvailability(tool, Page(city)) == (false, none),
                "Nonfinite capacity alone exposed the worker menu.");
        });

        run("R318 worker palette preserves known transfers beside a missing workplace table in either order", () =>
        {
            var gap = City(701);
            gap.Workplaces = null!;
            var valid = City(702);
            foreach (var view in new[] { Page(gap, valid), Page(valid, gap) })
            {
                string note = Menu(view);
                Assert(note.Contains("701(occ=?, vac=?, maxMov=?)", StringComparison.Ordinal) &&
                       note.Contains("702(occ=1/2, vac=1, maxMov=1, food>industry<=1)", StringComparison.Ordinal),
                    "A missing workplace table changed a different city's measured limits.");
            }
        });

        run("R318 worker palette keeps complete city and occupation exclusions", () =>
        {
            var city = City(701);
            city.CityFlags = "Captured";
            Menu(Page(city), blocked);
            city.CityFlags = "None";
            city.Workplaces[1].MaxSlots = 0;
            Menu(Page(city), blocked);
            city.Workplaces[0].MaxSlots = null;
            Menu(Page(city), none);
            city.Workplaces[2].MaxSlots = 1;
            Assert(Menu(Page(city)).Contains("701(occ=?, vac=?, maxMov=?)", StringComparison.Ordinal),
                "A city with its own observed capacity must keep the partial menu.");
        });

        run("R318 worker palette excludes known headcount conflicts but preserves missing observations", () =>
        {
            var city = City(701);
            foreach (int count in new[] { -1, int.MinValue, 0, 2 })
            {
                city.UiInputs.AssignedPopulation = count;
                Menu(Page(city), blocked);
            }
            city.UiInputs = null!;
            Assert(Menu(Page(city)).Contains("701(occ=1/2, vac=1, maxMov=1, food>industry<=1)", StringComparison.Ordinal),
                "An absent UI reading was treated as a conflict.");
            city.UiInputs = new() { AssignedPopulation = 2 };
            city.Workplaces.RemoveAt(3);
            Assert(Menu(Page(city)).Contains("701(occ=?, vac=?, maxMov=?)", StringComparison.Ordinal),
                "A partial roster was compared with the entire city's headcount.");
            city.UiInputs.AssignedPopulation = -1;
            Menu(Page(city), blocked);
        });

        run("R318 worker palette and live validation agree on the healthy sibling in either order", () =>
        {
            var conflict = City(701);
            var healthy = City(702);
            foreach (int count in new[] { -1, 0, 2 })
            foreach (var view in new[] { Page(conflict, healthy), Page(healthy, conflict) })
            {
                conflict.UiInputs.AssignedPopulation = count;
                string note = Menu(view);
                Assert(note.Contains("701(occ=?, vac=?, maxMov=?)", StringComparison.Ordinal) &&
                       note.Contains("702(occ=1/2, vac=1, maxMov=1, food>industry<=1)", StringComparison.Ordinal) &&
                       !note.Contains("701(Food", StringComparison.Ordinal),
                    "A conflicting city supplied a transfer or removed a valid sibling.");
                foreach (string id in new[] { "701", "702" })
                {
                    var (error, command) = Sim.TranslateToBridgeCommand("move-" + id, tool,
                        new() { ["cityId"] = id, ["job"] = "food", ["toJob"] = "industry", ["delta"] = "1" }, view);
                    Assert(error == null && command != null && command.Parameters["settlementGuid"] == id,
                        "The selected city changed during translation.");
                    string? reason = Sim.ValidateAgainstLiveState(command!, view);
                    Assert(id == "702" ? reason == null : reason?.Contains("[WorkforceUnavailable]", StringComparison.Ordinal) == true,
                        "The worker menu and the live preflight disagreed on a confirmed headcount.");
                }
            }
        });

        run("R318 worker palette requires one unambiguous selectable city per identity", () =>
        {
            var invalid = City(701);
            invalid.SettlementGuid = 0;
            Menu(Page(invalid), none);
            invalid.SettlementGuid = 701;
            invalid.Status = "city";
            Menu(Page(invalid), none);
            var duplicate = City(702);
            duplicate.SettlementGuid = 701;
            foreach (var status in new[] { "City", "Camp" })
            {
                duplicate.Status = status;
                Menu(Page(City(701), duplicate), none);
                Menu(Page(duplicate, City(701)), none);
                var note = Menu(Page(duplicate, City(703), City(701)));
                Assert(note.Contains("701(occ=?, vac=?, maxMov=?)", StringComparison.Ordinal) &&
                       note.Contains("703(occ=1/2, vac=1, maxMov=1, food>industry<=1)", StringComparison.Ordinal),
                    "A duplicate city ID hid the valid city or supplied a transfer.");
            }
        });
    }
}
