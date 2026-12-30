using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunFinalEra285(Action<string, Action> run)
    {
        run("R285 final era: the disclosed zero requirement is distinct from an absent or positive threshold", () =>
        {
            var v = BuildBaseEra1View();
            v.Meta.Turn = 97;
            v.Meta.BridgeVersion = "0.6.20";
            v.EraAndCulture.CurrentEraIndex = 4;
            v.EraAndCulture.EraStarsEarned = 3;
            v.EraAndCulture.EraStarsRequired = 0;
            v.EraAndCulture.IsNextEraUnlocked = false;
            v.Meta.EndGameEraLimit = 4;
            v.Meta.EndGame = new EndGameStatusDto
            {
                Conditions = [new() { TypeName="EraLimit", IsEnabled=true, IsHidden=false, EraLimit=4 }]
            };
            v.EraAndCulture.NextEraCultureOptions.Clear();
            string Status()
            {
                var (text, _) = TurnPromptAssembler.Assemble(v, new ManualRepository());
                return text.Split('\n').Single(s => s.StartsWith("- **Culture & Era Status**:", StringComparison.Ordinal));
            }
            const string tag = " | EraStarsRequired=`0`";
            string line = Status();
            Assert(line.Contains("EraStars=`3 earned (final era — no further era evolution)`" + tag) &&
                line.IndexOf(tag, StringComparison.Ordinal) == line.LastIndexOf(tag, StringComparison.Ordinal) &&
                !line.Contains("3/0"), "Final progress lost the exact threshold or became an impossible ratio.");
            v.Meta.BridgeVersion = "0.6.17";
            Assert(!Status().Contains(tag), "Changed an earlier bridge presentation.");
            v.Meta.BridgeVersion = "0.6.20";
            v.EraAndCulture.IsNextEraUnlocked = null;
            Assert(!Status().Contains(tag), "Missing unlock evidence was read as locked.");
            v.EraAndCulture.IsNextEraUnlocked = false;
            v.EraAndCulture.EraStarsEarned = -1;
            Assert(!Status().Contains(tag) && Status().Contains("EraStars=`unknown`"), "An unknown total became a final count.");
            v.EraAndCulture.EraStarsEarned = 3;
            v.EraAndCulture.IsNextEraUnlocked = true;
            Assert(!Status().Contains(tag), "A contradictory unlock acquired a threshold claim.");
            v.EraAndCulture.IsNextEraUnlocked = false;
            v.LateSocietyEconomy = new() { ClimateAndTimeline = new() { EndingEraIndex=4 } };
            v.EraAndCulture.EraStarsRequired = 7;
            Assert(!Status().Contains(tag), "A positive threshold became zero.");
            v.EraAndCulture.EraStarsRequired = 0;
            v.LateSocietyEconomy.ClimateAndTimeline.EndingEraIndex = null;
            v.Meta.EndGame.Conditions[0].IsHidden = true;
            Assert(!Status().Contains(tag), "A hidden ending established a public zero requirement.");
        });
    }
}
