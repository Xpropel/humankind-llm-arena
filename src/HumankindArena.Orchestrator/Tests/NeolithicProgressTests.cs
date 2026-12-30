using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunNeolithicProgressTests(Action<string, Action> Run)
    {
        Run("Current era stars join only the same live allocation and exact compressed viewer score", () =>
        {
            var row=(name:"Builder",orientation:"Industry",levels:3,level:1,score:90001,target:123000);
            Assert(ViewerEraStars.SameRow(4,4,row,row),"An allocated current row was lost.");
            Assert(!ViewerEraStars.SameRow(4,-1,row,row) && !ViewerEraStars.SameRow(4,3,row,row) &&
                !ViewerEraStars.SameRow(4,4,row,row with {score=90000}) &&
                !ViewerEraStars.SameRow(4,4,row,row with {level=2}) &&
                !ViewerEraStars.SameRow(4,4,row,row with {target=123001}) &&
                !ViewerEraStars.SameRow(4,4,row,row with {name="Science"}) &&
                !ViewerEraStars.SameRow(4,4,row,row with {orientation="Other"}),
                "A released, reused or mismatched row supplied current rewards.");
            int[] turns={0,164,178,191,-1,int.MaxValue};
            Assert(ViewerEraStars.EarnedTurn(turns,0,1,0)==0 && ViewerEraStars.EarnedTurn(turns,3,4,201)==191 &&
                ViewerEraStars.EarnedTurn(turns,3,3,201)==null && ViewerEraStars.EarnedTurn(turns,3,4,190)==null &&
                ViewerEraStars.EarnedTurn(turns,4,5,201)==null && ViewerEraStars.EarnedTurn(turns,6,7,201)==null,
                "A padded or unearned turn reached the viewer, or a true turn zero was discarded.");
        });
        Run("Only historical recordings may show the internal next occurrence baseline", () =>
        {
            var v=Batch2BaseView(1);
            v.Meta.BridgeVersion="0.6.19";
            v.EraAndCulture=new()
            {
                CurrentEraIndex=4, EraStarsRequired=7, EraStarsEarned=6, IsNextEraUnlocked=false,
                EraStars=new(){new(){DefinitionName="FactionSpecificStar",Orientation="Builder",UnlockedLevel=1,
                    MaxLevel=3, CurrentScoreExact=94m,NextThresholdExact=98m,ExtraThresholdExact=126m}}
            };
            string panel=EnginePanelInspector.InspectPanel(v,"cultures","stars");
            Assert(panel.Contains("94 / 98") && panel.Contains("next occurrence") && panel.Contains("126") &&
                !panel.Contains("Next-era L1 preview") && !panel.Contains("(LOCKED)"),
                "An occurrence baseline was presented as a guaranteed level target or a missing lock was populated.");
            v.Meta.BridgeVersion="0.6.20";
            panel=EnginePanelInspector.InspectPanel(v,"cultures","stars");
            var star=v.EraAndCulture.EraStars[0];
            Assert(panel.Contains("94 / 98") && !panel.Contains("126") && !panel.Contains("next occurrence") &&
                !SocietyVisibility.Matches(v),"An internal future threshold reached the current player.");
            star.ExtraThresholdExact=null;
            star.ExtraThreshold=0;
            Assert(!SocietyVisibility.Matches(v),"An internal default zero passed as a real future evaluation.");
            star.ExtraThreshold=null;
            star.IsLocked=false;
            Assert(!SocietyVisibility.Matches(v),"An unobserved lock bit passed for the current viewer.");
            star.IsLocked=null;
            Assert(SocietyVisibility.Matches(v),"The genuine next threshold was lost.");
            v.Meta.BridgeVersion="0.6.19";
            star.ExtraThresholdExact=126m;
            v.EraAndCulture.EraStars[0].UnlockedLevel=3;
            Assert(!EnginePanelInspector.InspectPanel(v,"cultures","stars").Contains("next occurrence"),
                "A completed category continued to show a later target.");
        });

        Run("Neolithic objectives and earned rewards follow player state, including missing rewards and zero Fame", () =>
        {
            var v = Batch2BaseView(1);
            v.Meta.Turn = 12;
            v.EraAndCulture = new()
            {
                CurrentEraIndex = 0, EraStarsRequired = 4, EraStarsEarned = 1, CurrentFactionName = "Tribe",
                HasNextFactionCatalog = true,
                EraStars = new()
                {
                    new() { DefinitionName = "Foo", LocalizedName = "First objective", Orientation = "Farmer",
                        UnlockedLevel = 1, MaxLevel = 2, CurrentScore = 6, NextThreshold = 14, AllThresholds = new() { 6, 14 },
                        FameRewardKnown = true, FameReward = 137, CurrentRewardBeforeFameBonus = 91,
                        EarnedTiers = new() { new() { Level = 1, UnlockTurn = 7, UnlockedReward = 61 },
                            new() { Level = 2, UnlockTurn = 14, UnlockedReward = 987 } } },
                    new() { DefinitionName = "Bar", LocalizedName = "Second objective", Orientation = "Scientist",
                        MaxLevel = 2, CurrentScore = 0, NextThreshold = 19, FameRewardKnown = false }
                }
            };
            string panel = EnginePanelInspector.InspectPanel(v, "cultures", "stars");
            foreach (string token in new[] { "remaining `3`", "6 / 14", "Next Reward `+137`", "Before Fame bonus: 91",
                "L1 (T7, target 6, reward 61 Fame)", "Next Reward `unknown`" })
                Batch2AssertContains(panel, token, "Live opening objectives");
            Assert(!panel.Contains("987") && !panel.Contains("Next Reward `+0`") && !panel.Contains("5/10/10"),
                "Future, unknown or example values leaked into current objectives.");
            v.EraAndCulture.EraStars[1].FameRewardKnown = true;
            v.EraAndCulture.EraStars[1].FameReward = 0f;
            Assert(EnginePanelInspector.InspectPanel(v, "cultures", "stars").Contains("Next Reward `+0`"),
                "A real zero Fame tier is different from an unreadable reward.");
        });

        Run("Neolithic legacy choices use only the current viewer's pending narrative event", () =>
        {
            var v = Batch2BaseView(2);
            v.EraAndCulture.CurrentEraIndex = 0;
            v.EraAndCulture.NeedsPrehistoricTraitChoice = true;
            v.EventsAndNotifications.PendingNarrativeEvents = new();
            string partial = EnginePanelInspector.InspectPanel(v, "cultures", "options");
            Assert(partial.Contains("Prehistoric trait") && !partial.Contains("resolve_event") && !partial.Contains("choice=`"),
                "A flag alone cannot supply a choice.");
            v.EventsAndNotifications.PendingNarrativeEvents.Add(new()
            {
                EventGuid = 123, DefinitionName = "CustomLegacy", Title = "A legacy",
                Choices = new()
                {
                    new() { ChoiceIndex = 8, Title = "Present", IsAvailable = true, EffectLines = new() { "LegacyTrait:LegacyTrait_Era0_Food" } },
                    new() { ChoiceIndex = 2, Title = "Unavailable", IsAvailable = false, FailureFlags = "UnavailableNow",
                        EffectLines = new() { "LegacyTrait:LegacyTrait_Era0_Science" } }
                }
            });
            string panel = EnginePanelInspector.InspectPanel(v, "cultures", null);
            foreach (string token in new[] { "resolve_event", "eventId=`123`", "choice=`8` [available]", "choice=`2` [locked UnavailableNow]", "LegacyTrait_Era0_Food" })
                Batch2AssertContains(panel, token, "Opening narrative trait");
            v.EventsAndNotifications.PendingNarrativeEvents.Clear();
            v.EraAndCulture.NeedsPrehistoricTraitChoice = false;
            Assert(!EnginePanelInspector.InspectPanel(v, "cultures", null).Contains("eventId=`123`"), "Resolved legacy event persisted.");
        });

        Run("Era gate, reservation and immediate selection use the same viewer candidate list", () =>
        {
            var v = Batch2BaseView(0);
            v.EraAndCulture = new()
            {
                CurrentEraIndex = 0, CurrentFactionName = "Tribe", IsNextEraUnlocked = true,
                EraStarsEarned = 2, EraStarsRequired = 2, HasNextFactionCatalog = true,
                NextEraCultureOptions = new() { new() { FactionName = "A", IsAvailable = false, Status = "LockedByOthers" } }
            };
            string? Validate(string action, string target = "") =>
                SimulationOrderToolHandler.ValidateAgainstLiveState(new() { ActionType = action, Parameters = new() { ["factionName"] = target } }, v);
            bool Mounted() => ActionAvailabilityEvaluator.EvaluateToolAvailability("advance_era", v).IsAvailable;
            Assert(!Mounted() && Validate("transcend_culture") != null && Validate("adopt_culture") != null,
                "Having enough stars alone does not expose a culture or allow transcendence.");
            v.EraAndCulture.NextEraCultureOptions[0].IsAvailable = true;
            Assert(Mounted() && Validate("adopt_culture", "A") == null && Validate("evolve_culture", "A") == null &&
                !EnginePanelInspector.InspectPanel(v, "cultures", null).Contains("Transcendence Option"),
                "A new culture should be available, without advertising an unlisted current tribe.");
            v.EraAndCulture.NextEraCultureOptions.Add(new() { FactionName = "Tribe", IsAvailable = true });
            Assert(Validate("transcend_culture") == null && Validate("adopt_culture") == null, "Listed current culture was rejected.");
            v.EraAndCulture.HasChosenNextFaction = true;
            v.EraAndCulture.NextFactionChoice = new() { IsChosen = true, NextFactionName = "A", CanConfirm = true, CanCancel = true };
            Assert(!Mounted() && Validate("transcend_culture") != null && Validate("evolve_culture", "A") != null,
                "Immediate paths must not overwrite a pending reservation.");
        });

        Run("Population threshold is a displayed game rule, the current founding flag controls the action", () =>
        {
            var v = Batch2BaseView(0);
            v.EraAndCulture.CurrentEraIndex = 1;
            v.Economy.TotalCitiesPopulation = 14;
            v.Economy.TotalArmiesPopulation = 0;
            v.Religion = new() { FirstReligionPopulationThreshold = 13, CanCreateFirstReligion = false,
                Tenets = new() { new() { DefinitionName = "TestFaith", TierIndex = 0, IsAvailable = true } } };
            string panel = EnginePanelInspector.InspectPanel(v, "religion", null);
            Assert(panel.Contains("14/13") && !panel.Contains("14/10") && !panel.Contains("SELECTABLE NOW"),
                "Population alone should not override a scenario veto.");
            v.Religion.CanCreateFirstReligion = true;
            Assert(ActionAvailabilityEvaluator.EvaluateToolAvailability("pick_tenet", v).IsAvailable,
                "The updated viewer flag must enable a valid founding choice.");
        });

        Run("Mid-turn era progress follows objective identity when snapshots reorder pools", () =>
        {
            var before = Batch2BaseView(0);
            var after = Batch2BaseView(0);
            EraStarDto Star(string id, float value) => new() { DefinitionName = id, CurrentScore = value, MaxLevel = 1, NextThreshold = 13 };
            before.EraAndCulture.EraStars = new() { Star("Hunt", 4), Star("Study", 11) };
            after.EraAndCulture.EraStars = new() { Star("Study", 11), Star("Hunt", 5) };
            string line = SimulationOrderToolHandler.FormatMidTurnEraStarProgressDelta(before, after) ?? "";
            Assert(line.Contains("4 -> 5/13") && !line.Contains("Study"), "Reordered objectives created a fake delta.");
        });
    }
}
