using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunPlayerEventDataTests(Action<string, Action> Run)
    {
        Run("Events panel shares non-contiguous choices, locks and target with the mandatory gate", () =>
        {
            var v = Batch2BaseView(2);
            v.EventsAndNotifications.PendingNarrativeEvents = new()
            {
                new()
                {
                    EventGuid = 861, DefinitionName = "Arena_Event_Test", Title = "Choice", TriggerTurn = 7,
                    Description = "Pending", Choices = new()
                    {
                        new() { ChoiceIndex = 1, Title = "A", Description = "A", IsAvailable = true, EffectLines = new() { "Money +15" } },
                        new() { ChoiceIndex = 4, Title = "B", Description = "B", IsAvailable = false,
                            FailureFlags = "Disabled", IdeologyEffectSummary = "Liberty +1" }
                    }
                }
            };
            string panel = EnginePanelInspector.InspectPanel(v, "events", null);
            string prompt = MandatoryDecisionService.EvaluateAll(v).Single(i => i.Category == "NarrativeEvent").DetailedGatePrompt;
            Assert(panel.Contains(prompt) && panel.Contains("triggered T7") && panel.Contains("choice=\"4\"") &&
                   panel.Contains("Locked:Disabled") && panel.Contains("Money +15") && panel.Contains("Liberty +1"),
                   $"Incomplete choice detail or mismatched gate: {panel}");
        });

        Run("Receiver sees the actual city, per-option osmosis blockers, costs and science boost", () =>
        {
            var v = Batch2BaseView(2);
            v.Settlements = new() { new() { SettlementGuid = 47, Name = "Argo", MainTerritoryIndex = 12 } };
            v.CultureAndCivics.ActiveOsmosisEvents = new()
            {
                new() { PoolAllocationIndex = 0, InfluencerEmpireIndex = 2, Details = "Outgoing", OsmosisType = "TechnologyForSale" },
                new() { PoolAllocationIndex = 7, InfluencerEmpireIndex = 0, Details = "Item=Technology_Era2_01", OsmosisType = "TechnologyForSale",
                    SettlementGuid = 47, TerritoryIndex = 12, AcceptMoneyCost = 334, AcceptFailureFlags = "NotEnoughMoney",
                    DiscardFailureFlags = "None", DiscardInfluenceCost = 5, DiscardScienceBoost = 11, DiscardTriggeringGrievanceType = "None" }
            };
            string panel = EnginePanelInspector.InspectPanel(v, "events", null);
            foreach (string part in new[] { "osmosis:1", "cityId=\"47\"", "334 Money", "blocked (NotEnoughMoney)", "discard=available", "5 Influence", "+11 Science" })
                Batch2AssertContains(panel, part, "Osmosis receiver terms");
            Assert(!panel.Contains("Outgoing") && !panel.Contains("grievance=None"), "Must not show self offers or non-existent grievances.");
        });

        Run("State religion uses current thresholds, distinguishes conversion duration and remaining turns, and limits affinity to listed choices", () =>
        {
            var v = Batch2BaseView(2);
            v.EraAndCulture.CurrentEraIndex = 2;
            v.Settlements = new() { new() { SettlementGuid = 45, Name = "Port", MainTerritoryIndex = 12 } };
            v.Religion = new()
            {
                StateReligionIndex = 4, StateReligionHolySiteCap = 3, StateReligionAffinity = "CurrentFaith",
                KnownReligions = new()
                {
                    new() { ReligionIndex = 4, LeaderEmpireIndex = 2, Tier = 1, FollowersCount = 45, Name = "Faith" },
                    new() { ReligionIndex = 2, LeaderEmpireIndex = 1, Name = "Other" }
                },
                AvailableReligionAffinityNames = new() { "NewFaith" },
                TenetTiers = new() { new() { TierIndex = 2, FollowersThreshold = 45, CanChoose = true } },
                Tenets = new() { new() { TierIndex = 2, DefinitionName = "ReligionTenet_Tier2_Test", OwnerReligionIndex = -1, IsAvailable = true } },
                TerritoryReligiousSpheres = new()
                {
                    new() { TerritoryIndex = 12, DominantIndex = 4, ConversionDurationTurns = 8, TurnsBeforeConversion = 2, ContestantBeliefIndex = 2 },
                    new() { TerritoryIndex = 44, DominantIndex = 4, TurnsBeforeConversion = 19 }
                }
            };
            string panel = EnginePanelInspector.InspectPanel(v, "religion", null);
            foreach (string part in new[] { "Tier 2 (`45` followers)", "Remaining=2t", "Duration=8t", "Contender=Rel#2", "CurrentFaith", "NewFaith", "holy site cap `3`" })
                Batch2AssertContains(panel, part, "Religion data");
            Assert(!panel.Contains("Remaining=19t") && !panel.Contains("`65` followers"), "Foreign countdown or wrong default threshold.");
            var args = new Dictionary<string,string> { ["tenet"] = "ReligionTenet_Tier2_Test", ["religionAffinity"] = "newfaith" };
            var result = SimulationOrderToolHandler.TranslateToBridgeCommand("choice", "pick_tenet", args, v);
            Assert(result.Cmd?.Parameters.GetValueOrDefault("religionAffinity") == "NewFaith", $"Affinity was lost or not canonicalized: {result.Error}");
            args["religionAffinity"] = "Other";
            Assert(SimulationOrderToolHandler.TranslateToBridgeCommand("choice", "pick_tenet", args, v).Cmd == null, "Unknown affinity accepted.");
            v.Religion.KnownReligions[0].LeaderEmpireIndex = 0;
            Assert(!EnginePanelInspector.InspectPanel(v, "religion", null).Contains("NewFaith"), "Follower saw leader's available affinities.");
        });
    }
}
