using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunSocietyLiveStateTests(Action<string, Action> Run)
    {
        Run("Society: live founding flag overrides population and holy sites, including custom tenet IDs", () =>
        {
            var v = Batch2BaseView(2);
            v.EraAndCulture.CurrentEraIndex = 1;
            v.Economy.TotalCitiesPopulation = 59;
            v.Religion = new()
            {
                CanCreateFirstReligion = false, StateReligionHolySiteCount = 1,
                Tenets = new() { new() { TierIndex = 0, DefinitionName = "MyCustomPantheon", IsAvailable = true } }
            };
            Assert(!ActionAvailabilityEvaluator.EvaluateToolAvailability("pick_tenet", v).IsAvailable,
                "Blocked founding flag ignored for a populous empire.");
            string panel = EnginePanelInspector.InspectPanel(v, "religion", null);
            Assert(panel.Contains("CanCreateFirstReligion=False") && !panel.Contains("/10") && !panel.Contains("SELECTABLE NOW"),
                "Founding panel should report the game's actual founding bit.");
            v.Economy.TotalCitiesPopulation = v.Economy.TotalArmiesPopulation = 0;
            v.Religion.StateReligionHolySiteCount = 0;
            v.Religion.CanCreateFirstReligion = true;
            var cmd = SimulationOrderToolHandler.TranslateToBridgeCommand("p", "pick_tenet", new() { ["tenet"] = "mycustompantheon" }, v);
            Assert(cmd.Cmd?.Parameters.GetValueOrDefault("tenetName") == "MyCustomPantheon",
                $"Eligible founding did not route the listed tier 0 choice. {cmd.Error}");
        });

        Run("Society: extra tiers, blocked sibling tenets, and changing conversion permissions", () =>
        {
            var v = Batch2BaseView(2);
            v.EraAndCulture.CurrentEraIndex = 2;
            v.Religion = new()
            {
                StateReligionIndex = 0, MaxTenetTierIndex = 5, CanCreateFirstReligion = false,
                KnownReligions = new()
                {
                    new() { ReligionIndex = 0, LeaderEmpireIndex = 2, Tier = 4, FollowersCount = 33, Name = "A" },
                    new() { ReligionIndex = 1, LeaderEmpireIndex = 1, CanConvertTo = false, Name = "B" }
                },
                TenetTiers = new() { new() { TierIndex = 5, CanChoose = true, FollowersThreshold = 33, NumberOfRemainingTenets = 1 } },
                Tenets = new()
                {
                    new() { TierIndex = 4, IsAvailable = true, DefinitionName = "Past" },
                    new() { TierIndex = 5, IsAvailable = true, DefinitionName = "Blocked", ChooseFailureFlags = "TenetLockedByReligion" },
                    new() { TierIndex = 5, IsAvailable = true, DefinitionName = "Available", FollowersThreshold = 33 }
                }
            };
            bool Pick(string id) => SimulationOrderToolHandler.TranslateToBridgeCommand("p", "pick_tenet", new() { ["tenet"] = id }, v).Cmd != null;
            bool Convert() => SimulationOrderToolHandler.TranslateToBridgeCommand("p", "adopt_religion", new() { ["religionId"] = "1" }, v).Cmd != null;
            Assert(Pick("Available") && !Pick("Past") && !Pick("Blocked") && !Pick("Unlisted"),
                "Generic tier availability must not authorize another choice.");
            Assert(!Convert(), "Non-convertible religion accepted.");
            v.Religion.KnownReligions[1].CanConvertTo = true;
            Assert(Convert(), "Live conversion opportunity not routed.");
            v.Religion.IsSecular = true;
            Assert(!Convert() && !Pick("Available"), "Live religious lock did not override stale choice flags.");
            v.Religion.IsSecular = false;
            v.Religion.IsAtheist = false;
            v.Religion.TenetTiers[0].CanChoose = false;
            Assert(!Pick("Available"), "A tier veto without diagnostic flags must still block.");
            v.Religion.TenetTiers.Clear();
            Assert(ActionAvailabilityEvaluator.ResolveTenetTierFollowerThreshold(v.Religion, 5) == 33 &&
                ActionAvailabilityEvaluator.ResolveTenetTierFollowerThreshold(v.Religion, 2) < 0,
                "Per-tenet fallback must not fabricate unknown tier thresholds.");
        });

        Run("Society: live civic affordability, actual choice indices and dependent reversibility", () =>
        {
            var v = Batch2BaseView(0);
            var cc = v.CultureAndCivics;
            var law = new CivicStateDto { DefinitionName = "Parent", CanEnactNow = true, IsReversible = false,
                Choices = new() { new() { ChoiceIndex = 7, Name = "Opt" } } };
            cc.Civics = new() { law };
            cc.EnactCivicInfluenceCost = 50;
            v.Economy.InfluenceStock = 500;
            var command = new GameActionCommandDto { ActionId = "test", ActionType = "activate_civic",
                Parameters = new() { ["civicName"] = "Parent", ["choiceIndex"] = "7" } };
            cc.CanAffordEnactCivic = false;
            Assert(!ActionAvailabilityEvaluator.EvaluateToolAvailability("enact_civic", v).IsAvailable &&
                SimulationOrderToolHandler.ValidateAgainstLiveState(command, v) != null, "Live affordability veto ignored.");
            cc.CanAffordEnactCivic = true;
            Assert(SimulationOrderToolHandler.ValidateAgainstLiveState(command, v) == null, "A valid non-contiguous choice was rejected.");
            command.Parameters["choiceIndex"] = "0";
            Assert(SimulationOrderToolHandler.ValidateAgainstLiveState(command, v) != null, "Unlisted civic choice accepted.");
            law.ActiveChoiceName = "Opt";
            cc.CanAffordCancelCivic = true;
            Assert(!ActionAvailabilityEvaluator.EvaluateToolAvailability("repeal_civic", v).IsAvailable, "Irreversible modded civic accepted.");
            law.IsReversible = true;
            var child = new CivicStateDto { DefinitionName = "Child", ActiveChoiceName = "Y", IsReversible = false,
                RequiredCivic = "Parent", RequiredChoices = new() { "Opt" } };
            cc.Civics.Add(child);
            Assert(!ActionAvailabilityEvaluator.EvaluateToolAvailability("repeal_civic", v).IsAvailable, "Required parent was repealable.");
            child.RequiredChoices[0] = "Different";
            Assert(ActionAvailabilityEvaluator.EvaluateToolAvailability("repeal_civic", v).IsAvailable, "Unrelated choice blocked repeal.");
        });

        Run("Culture 19: validators, timeline and all player prompts describe the same reservation", () =>
        {
            Assert(ViewerCultureChoiceTimeline.Matches(false,"",false) && ViewerCultureChoiceTimeline.Matches(true,"Fresh",false) &&
                ViewerCultureChoiceTimeline.Matches(true,"Fresh",true) && !ViewerCultureChoiceTimeline.Matches(false,"Fresh",false) &&
                !ViewerCultureChoiceTimeline.Matches(false,"",true) && !ViewerCultureChoiceTimeline.Matches(true,"",false) &&
                !ViewerCultureChoiceTimeline.Matches(true,"Fresh",null) && !ViewerCultureChoiceTimeline.Matches(false,null!,false),
                "A partial or temporally inconsistent choice became a current reservation.");
            var v=Batch3PendingCultureView(confirmed:false);
            v.Meta.BridgeVersion="0.6.19";
            v.Meta.Turn=106;
            var c=v.EraAndCulture.NextFactionChoice;
            c.FailureFlags="PendingChoiceDetailsUnavailable";
            c.UnlockRequirement="FinalEra";
            c.PendingSinceTurn=3;
            c.FirstObservedPendingTurn=104;
            c.CanConfirm=null;
            const string cancel="culture_transition(op=\"cancel\", target=\"Culture_Era3_A\")";
            var gate=MandatoryDecisionService.TryBuildCultureConfirmationItem(v)?.DetailedGatePrompt;
            var palette=ActionAvailabilityEvaluator.EvaluateCultureTransitionAvailability(v);
            var panels=new[]{EnginePanelInspector.InspectPanel(v,"cities",null),
                EnginePanelInspector.InspectPanel(v,"cultures",null),gate??""};
            Assert(palette.IsAvailable && palette.Reason.Contains("ops=cancel") &&
                panels.All(s=>s.Contains(cancel) && !s.Contains("culture_transition(op=\"confirm\"")) &&
                panels.Append(palette.Reason).All(s=>s.Contains("FirstObservedPendingTurn") &&
                    !s.Contains("PendingSinceTurn") && !s.Contains("FinalEra") && !s.Contains("PendingChoiceDetailsUnavailable")),
                "Legacy fields changed a live reservation or invalid/missing-target action was suggested.");
            var missing=Batch3CultureCommand("cancel_culture_change");
            Assert(SimulationOrderToolHandler.ValidateAgainstLiveState(missing,v)?.Contains("PendingCultureRequired")==true &&
                !missing.Parameters.ContainsKey("expectedCulture") &&
                SimulationOrderToolHandler.ValidateAgainstLiveState(Batch3CultureCommand("confirm_culture_change",
                    ("expectedCulture","Culture_Era3_A")),v)?.Contains("CultureUnavailable")==true,
                "Validation guessed the missing reservation ID or enabled an unreadable button.");
            c.FirstObservedPendingTurn=107;
            Assert(LiveSocietyReadout.ObservedCultureTurn(v)==null,"Future first-seen turn rendered.");
            c.CanCancel=false;
            Assert(!ActionAvailabilityEvaluator.EvaluateCultureTransitionAvailability(v).IsAvailable &&
                MandatoryDecisionService.TryBuildCultureConfirmationItem(v)==null,
                "An unreachable confirmation tool was hard-locked.");
            c.CanConfirm=true;
            c.NextFactionName="Stale";
            Assert(!ActionAvailabilityEvaluator.HasPendingUnconfirmedCultureChoice(v),
                "Conflicting reservation IDs authorized the wrong button.");
            string src=V065Code("src/HumankindLLMBridge/Extractors/MetaEraEconomyExtractor.cs");
            Assert(!src.Contains("choiceFailureFlags") && !src.Contains("unlockRequirement") &&
                src.Contains("ViewerCultureChoiceTimeline.Matches") && src.Contains("FirstObservedPendingTurn = observed"),
                "Synthetic reservation flags or era text returned to the bridge.");
        });

        Run("Society: first-seen culture reservation is isolated by viewer and reset on cancellation, rollback or new game", () =>
        {
            var t = new ViewerCultureChoiceTimeline();
            Assert(t.Observe("a", 0, 1, "A", 4) == 4 && t.Observe("a", 1, 1, "A", 6) == 6 &&
                t.Observe("a", 0, 1, "A", 7) == 4, "Reservations shared across empires or drifted each turn.");
            Assert(t.Observe("a", 0, 1, "A", 5) == 5 && t.Observe("a", 0, 1, "", 6) == -1 &&
                t.Observe("a", 0, 1, "A", 8) == 8 && t.Observe("b", 0, 1, "A", 9) == 9 &&
                t.Observe("b", 0, 2, "A", 10) == 10, "Stale reservation carried across different choices.");
            var v = Batch2BaseView(0);
            v.EraAndCulture.HasChosenNextFaction = true;
            v.EraAndCulture.NextFactionChoice = new() { IsChosen = true, FailureFlags = "PendingChoiceDetailsUnavailable" };
            Assert(!ActionAvailabilityEvaluator.HasPendingUnconfirmedCultureChoice(v), "Incomplete choice triggered an unactionable hard lock.");
        });
    }
}
