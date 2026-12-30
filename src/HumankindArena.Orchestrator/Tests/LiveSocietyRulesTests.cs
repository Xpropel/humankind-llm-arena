using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunLiveSocietyRulesTests(Action<string, Action> Run)
    {
        Run("Scenario-defined axis boundaries replace fixed poles, and an unknown or locked ruler grants no effect", () =>
        {
            var v = BuildBaseEra1View();
            var cc = v.CultureAndCivics;
            cc.AxesUnlocked = true;
            cc.CombinationUnlocked = true;
            cc.ActiveCombination = "Combination_X";
            var axis = new IdeologicalAxisDto
            {
                AxisName = "Example", LocalizedAxisName = "Example", IsActive = true, OrientationName = "Centre",
                Value = 7, SectionIndex = 0, Sections = new()
                {
                    new() { Orientation = "First", SectionIndex = 0, Minimum = -20, Maximum = -5 },
                    new() { Orientation = "Centre", SectionIndex = 0, Minimum = -4, Maximum = 8 },
                    new() { Orientation = "Last", SectionIndex = 0, Minimum = 9, Maximum = 21 }
                }
            };
            cc.IdeologicalAxes.Add(axis);
            string Panel() => EnginePanelInspector.InspectPanel(v, "civics", null);
            Assert(Panel().Contains("higher at 9 (+2)") && Panel().Contains("lower at -5 (-12)") &&
                Panel().Contains("Combination_X") && !Panel().Contains("Extreme"), "Scale did not follow the scenario.");
            axis.Value = 8;
            Assert(Panel().Contains("higher at 9 (+1)"), "In-turn shift was not re-evaluated.");
            axis.Sections.Clear();
            Assert(Panel().Contains("thresholds unavailable") && !Panel().Contains("ActiveBonus"), "Guessed axis.");
            cc.AxesUnlocked = false;
            Assert(Panel().Contains("locked for this empire") && !Panel().Contains("Combination_X"), "Locked ideology leaked.");
        });
        Run("Religion distinguishes a shared rule, unknown eligibility, local zeroes and public totals", () =>
        {
            var v = BuildBaseEra1View();
            v.Religion.TenetsExclusive = false;
            v.Religion.AtheistReligionIndex = 8;
            var r = new ReligionSummaryDto { Name = "Example", ReligionIndex = 1, FollowersCount = 40, Tier = -1,
                ViewerFollowers = 0, ViewerHolySites = 2, ViewerInfluencedTerritories = 1, ConversionKnown = false };
            v.Religion.KnownReligions.Add(r);
            string Panel() => EnginePanelInspector.InspectPanel(v, "religion", null);
            Assert(Panel().Contains("exclusive after founding: False") && Panel().Contains("In your empire: followers=0") &&
                Panel().Contains("CanAdopt=`Unknown`") && !Panel().Contains("Empire #-1") &&
                !LiveSocietyReadout.IsAtheism(v.Religion, r), "Unknown leader became atheism or unknown became zero.");
            r.ViewerFollowers = 3;
            r.ConversionKnown = true;
            Assert(Panel().Contains("CanAdopt=`Unknown`"),"An absent adoption outcome became false.");
            r.CanConvertTo = false;
            Assert(Panel().Contains("In your empire: followers=3") && Panel().Contains("CanAdopt=`False`"),
                "Changed values not reflected.");
        });
        Run("Rules panel tracks a changed speed, civic price, era threshold and known zero", () =>
        {
            var v = BuildBaseEra1View();
            v.Meta.GameSpeedMultiplier = 0.5f;
            v.EraAndCulture.EraStarsRequired = 11;
            v.CultureAndCivics.EnactCivicInfluenceCost = 87.25f;
            v.Religion.FirstReligionPopulationThreshold = 18;
            v.Meta.EndGame.Conditions.Add(new() { TypeName = "SecretCondition", IsEnabled = true, IsHidden = true });
            string Rules() => EnginePanelInspector.InspectPanel(v, "rules", null);
            Assert(Rules().Contains("required 11") && Rules().Contains("Enact 87.25") &&
                Rules().Contains("multiplier 0.5") && Rules().Contains("population threshold 18") &&
                !Rules().Contains("SecretCondition"), "Rule fields came from a default or an undisclosed rule.");
            v.CultureAndCivics.EnactCivicInfluenceCost = 0;
            Assert(Rules().Contains("Enact 0,"), "Real zero became an unknown price.");
            v.UnavailableSections.Add("Economy");
            Assert(!Rules().Contains("Enact 0,"), "Unavailable became free.");
        });
        Run("Long manuals are fully retrievable through the actual read_manual handler", () =>
        {
            var h = new InspectionAndMetaToolHandler();
            var manuals = Batch2Manuals();
            var v = BuildBaseEra1View();
            var ctx = new ToolSessionContext(12, 0, new(), null!, manuals, null!);
            string all = manuals.ReadChapter("02")!.MarkdownContent.Trim();
            var restored = new System.Text.StringBuilder();
            for (int i = 1; i <= 6; ++i)
            {
                var read = h.ExecuteAsync(ctx, new(), TurnToolCatalog.AllSpecs["read_manual"],
                    new() { ["topic"] = "02", ["page"] = i.ToString() }, v, default).GetAwaiter().GetResult();
                int nl = read.Feedback.IndexOf('\n');
                Assert(read.Succeeded && nl > 0 && read.Feedback.StartsWith("[Manual page"), "Invalid manual page.");
                restored.Append(read.Feedback[(nl + 1)..]);
                if (!read.Feedback[..nl].Contains("next page=")) break;
            }
            Assert(all.Length > 16000 && all == restored.ToString(), "A long manual lost text.");
        });
        Run("Research stock deltas require two real observations, including a real zero", () =>
        {
            var v = BuildBaseEra1View();
            var w = BuildBaseEra1View();
            v.Technology.CurrentResearchStock = -1;
            w.Technology.CurrentResearchStock = 12;
            Assert(SimulationOrderToolHandler.ObservedScienceStockDelta(v, w) == null, "Missing stock created research.");
            v.Technology.CurrentResearchStock = 0;
            Assert(SimulationOrderToolHandler.ObservedScienceStockDelta(v, w) == 12, "A real zero was dropped.");
        });
    }
}
