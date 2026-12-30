using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    public static void RunDeepRound09DTests(Action<string, Action> run)
    {
        RunFinalEra285(run);
        run("DeepR9D-1: TurnPromptAssembler purges hardcoded >=7 Era Stars & Era 6 21-Era-Star EndGameApproaching and reads live CityReadings exact measures", () =>
        {
            var manuals = new ManualRepository();

            // (a) UnlockedFactionEvolutionReminder reads live EraStarsRequired (never hardcoded >= 7)
            var v9 = BuildBaseEra1View();
            v9.Meta.Turn = 80;
            v9.EraAndCulture.EraStarsRequired = 9;
            v9.EventsAndNotifications.RecentNotifications = new List<TurnNotificationDto>
            {
                new() { NotificationId = 901, Turn = 80, Category = "UnlockedFactionEvolutionReminder", Summary = "UnlockedFactionEvolutionReminder" }
            };
            var (p9, _) = TurnPromptAssembler.Assemble(v9, manuals);
            Assert(p9.Contains("`>= 9` Era Stars are earned", StringComparison.Ordinal) &&
                   !p9.Contains("`>= 7` Era Stars", StringComparison.Ordinal),
                $"UnlockedFactionEvolutionReminder must reflect live EraStarsRequired=9.\n{p9}");

            v9.EraAndCulture.EraStarsRequired = 0;
            var (p0, _) = TurnPromptAssembler.Assemble(v9, manuals);
            Assert(p0.Contains("Informational reminder that required Era Stars are earned", StringComparison.Ordinal) &&
                   !p0.Contains("`>= 7` Era Stars", StringComparison.Ordinal),
                $"UnlockedFactionEvolutionReminder must not fabricate >=7 when EraStarsRequired is 0.\n{p0}");

            // (b) EndGameApproaching(EraLimit) reads live EndGame.Conditions / EndGameEraLimit (never hardcoded Era 6 21-Era-Star)
            var vEra = BuildBaseEra1View();
            vEra.Meta.Turn = 150;
            vEra.Meta.EndGameEraLimit = 4;
            vEra.Meta.EndGame = new EndGameStatusDto
            {
                Conditions = new List<EndGameConditionDto>
                {
                    new() { TypeName = "EraLimit", IsEnabled = true, IsHidden = false, EraLimit = 4, EraStarLevelThresholdByCategory = 2 }
                }
            };
            vEra.EventsAndNotifications.RecentNotifications = new List<TurnNotificationDto>
            {
                new()
                {
                    NotificationId = 902, Turn = 150, Category = "EndGameApproaching",
                    Summary = "EndGameApproaching [EndGameCause=EraLimit]",
                    Fields = new Dictionary<string, string> { ["EndGameCause"] = "EraLimit" }
                }
            };
            var (pEra, _) = TurnPromptAssembler.Assemble(vEra, manuals);
            Assert(pEra.Contains("approaching Era 4 (all Era Star categories at L2) End-Game limit", StringComparison.Ordinal) &&
                   !pEra.Contains("Era 6 21-Era-Star", StringComparison.Ordinal),
                $"EndGameApproaching(EraLimit) must use live Era 4 L2 condition, never hardcoded Era 6 21-Era-Star.\n{pEra}");

            vEra.Meta.EndGameEraLimit = 0;
            vEra.Meta.EndGame.Conditions.Clear();
            var (pEraUnknown, _) = TurnPromptAssembler.Assemble(vEra, manuals);
            Assert(pEraUnknown.Contains("approaching the match End-Game limit", StringComparison.Ordinal) &&
                   !pEraUnknown.Contains("Era 6 21-Era-Star", StringComparison.Ordinal),
                $"EndGameApproaching(EraLimit) without live limit must stay generic.\n{pEraUnknown}");

            // (c) CityCrisis & PopulationGain prefer live ExactYields / Growth.Net over stale float values
            var vCity = BuildBaseEra1View();
            vCity.Meta.Turn = 60;
            vCity.Settlements[0].SettlementGuid = 791;
            vCity.Settlements[0].StabilityCurrent = 12f;
            vCity.Settlements[0].StabilityTarget = 18f;
            vCity.Settlements[0].GrowthNet = 5f;
            vCity.Settlements[0].LiveMeasures = new SettlementLiveMeasuresDto
            {
                ExactYields = new CityYieldsExactDto { StabilityCurrent = 22m, StabilityTarget = 35m },
                Growth = new CityGrowthDto { Net = -4.5m }
            };
            vCity.EventsAndNotifications.RecentNotifications = new List<TurnNotificationDto>
            {
                new() { NotificationId = 903, Turn = 60, Category = "CityCrisis", Summary = "CityCrisis", Fields = new Dictionary<string, string> { ["CityGUID"] = "791" } },
                new() { NotificationId = 904, Turn = 60, Category = "PopulationGain", Summary = "PopulationGain SettlementGUID=791", Fields = new Dictionary<string, string> { ["SettlementGUID"] = "791" } }
            };
            var (pCity, _) = TurnPromptAssembler.Assemble(vCity, manuals);
            Assert(pCity.Contains("Stability=`22%->35%`", StringComparison.Ordinal) &&
                   pCity.Contains("Current `EngineNetFoodGrowth` is `-4.5/t`", StringComparison.Ordinal),
                $"CityCrisis and PopulationGain must use live ExactYields and Growth.Net.\n{pCity}");
        });

        run("DeepR9D-2: CoreAndEconomyPromptSection purges stale Bridge v0.6.9 prose, marks disabled Pollution & custom Final Era, and guards MaxLevel==0 stars", () =>
        {
            var manuals = new ManualRepository();

            // (a) Live v0.6.17 Era 0 view without per-army GrowthStock must NOT say "scheduled for Bridge v0.6.9"
            var neoLive = BuildBaseEra1View();
            neoLive.Meta.BridgeVersion = "0.6.17";
            neoLive.Meta.Turn = 3;
            neoLive.EraAndCulture.CurrentEraIndex = 0;
            neoLive.EraAndCulture.EraStarsRequired = 1;
            neoLive.Settlements.Clear();
            var (neoLivePrompt, _) = TurnPromptAssembler.Assemble(neoLive, manuals);
            Assert(neoLivePrompt.Contains("no per-army GrowthStock currently reported", StringComparison.Ordinal) &&
                   !neoLivePrompt.Contains("scheduled for Bridge v0.6.9", StringComparison.Ordinal),
                $"Live v0.6.17 Era 0 prompt must not emit stale Bridge v0.6.9 roadmap prose.\n{neoLivePrompt}");

            // (b) Custom Final Era 4 (non-Era-6) suppresses CatchUp and clarifies final era; PollutionEnabled=false is explicitly tagged;
            //     EndGameEraLimit derives from EndGame.Conditions when Meta.EndGameEraLimit==0; MaxLevel==0 is not labeled MAXED.
            var finalView = BuildBaseEra1View();
            finalView.Meta.BridgeVersion = "0.6.17";
            finalView.Meta.Turn = 220;
            finalView.Meta.EndGameEraLimit = 0;
            finalView.Meta.EndGame = new EndGameStatusDto
            {
                Conditions = new List<EndGameConditionDto>
                {
                    new() { TypeName = "EraLimit", IsEnabled = true, IsHidden = false, EraLimit = 4 }
                }
            };
            finalView.Economy.PollutionEnabled = false;
            finalView.EraAndCulture.CurrentEraIndex = 4;
            finalView.EraAndCulture.EraStarsEarned = 14;
            finalView.EraAndCulture.EraStarsRequired = 0;
            finalView.EraAndCulture.IsNextEraUnlocked = false;
            finalView.EraAndCulture.NextEraCultureOptions.Clear();
            finalView.EraAndCulture.EraStars = new List<EraStarDto>
            {
                new() { DefinitionName = "Fame_EraStar_Builder", Orientation = "Builder", UnlockedLevel = 0, MaxLevel = 0, CurrentScore = 10f, NextThreshold = 20f }
            };
            var (finalPrompt, _) = TurnPromptAssembler.Assemble(finalView, manuals);
            Assert(finalPrompt.Contains("EndGameEraLimit=`Era 4`", StringComparison.Ordinal) &&
                   finalPrompt.Contains("[DISABLED in this match]", StringComparison.Ordinal) &&
                   finalPrompt.Contains("14 earned (final era — no further era evolution)", StringComparison.Ordinal) &&
                   !finalPrompt.Contains("CatchUp=", StringComparison.Ordinal) &&
                   !finalPrompt.Contains("MAXED", StringComparison.Ordinal),
                $"CoreAndEconomyPromptSection final-era/pollution/MaxLevel checks failed.\n{finalPrompt}");
        });

        run("DeepR9D-3: MandatoryDecisionService & WakeUp purge hardcoded Era>=1 research gate, prefer Gift exact amounts, enforce Osmosis failure flags, and guard unobserved Congress TurnEnd", () =>
        {
            // (a) Custom Era 0 live v0.6.17 scenario with Available tech & empty queue produces IdleResearchQueue advisory
            var era0View = BuildBaseEra1View();
            era0View.Meta.BridgeVersion = "0.6.17";
            era0View.EraAndCulture.CurrentEraIndex = 0;
            era0View.Technology.QueueObserved = true;
            era0View.Technology.Queue.Clear();
            era0View.Technology.AllTechnologies = new List<TechnologyNodeDto>
            {
                new() { DefinitionName = "Tech_Custom_Era0", State = "Available", IsInQueue = false }
            };
            var era0Items = MandatoryDecisionService.EvaluateAll(era0View);
            Assert(era0Items.Any(i => i.Category == "IdleResearchQueue" && i.IsAdvisoryOnly),
                "Custom Era 0 live v0.6.17 scenario with Available tech must emit IdleResearchQueue advisory.");

            // (b) PendingGift with exact decimal MoneyExact (legacy float 0) & Osmosis with explicit AcceptFailureFlags
            var v = BuildBaseEra1View();
            v.Meta.BridgeVersion = "0.6.17";
            v.Meta.EmpireIndex = 0;
            v.Meta.Turn = 50;
            v.Meta.KnownFameStandings = new List<FameStandingDto>
            {
                new() { EmpireIndex = 0, IsSelf = true, IsAlive = true, EmpireName = "Babylonians" },
                new() { EmpireIndex = 1, IsAlive = true, EmpireName = "Egyptians" },
                new() { EmpireIndex = 2, IsAlive = true, EmpireName = "Zhou" },
                new() { EmpireIndex = 3, IsAlive = true, EmpireName = "Harappans" }
            };
            v.Diplomacy.PendingGifts = new List<GiftPropositionDto>
            {
                new()
                {
                    GiftPropositionIndex = 3, InitiatorEmpireIndex = 1, OtherEmpireIndex = 0,
                    IsInitiator = false, Status = "Proposed",
                    MoneyCurrent = 0f, MoneyExact = 250m, InfluenceCurrent = 0f, InfluenceExact = 0m
                }
            };
            v.CultureAndCivics.ActiveOsmosisEvents = new List<CulturalOsmosisDto>
            {
                new()
                {
                    PoolAllocationIndex = 0, Receiver = 0, InfluencerEmpireIndex = 1, TerritoryIndex = 3,
                    IsChoice = true, PlayerEventId = "osm:0:3",
                    OsmosisType = "TechnologyForSale", ItemName = "Technology_Era1_Carpentry",
                    AcceptMoneyCostExact = 999m, AcceptFailureFlags = "NotEnoughMoney",
                    DiscardScienceBoostExact = 45m, DiscardFailureFlags = "None"
                }
            };
            var items = MandatoryDecisionService.EvaluateAll(v);
            var gift = items.FirstOrDefault(i => i.Category == "DiplomaticGift");
            var osm = items.FirstOrDefault(i => i.Category == "CulturalOsmosis");
            Assert(gift != null && gift.ShortPromptLine.Contains("Money=`250`", StringComparison.Ordinal) &&
                   !gift.ShortPromptLine.Contains("Influence=", StringComparison.Ordinal),
                $"Gift hard-lock must prefer native MoneyExact/InfluenceExact. Got: {gift?.ShortPromptLine}");
            Assert(osm != null &&
                   osm.ShortPromptLine.Contains("purchase=blocked (NotEnoughMoney)", StringComparison.Ordinal) &&
                   osm.ShortPromptLine.Contains("choice=\"discard\"", StringComparison.Ordinal) &&
                   !osm.ShortPromptLine.Contains("\"purchase\"", StringComparison.Ordinal),
                $"Osmosis hard-lock must honor explicit AcceptFailureFlags and omit blocked purchase. Got: {osm?.ShortPromptLine}");

            // (c) Congress notices must not fabricate Ends T0 / 0t left when TurnEnd <= 0
            v.Diplomacy.InternationalCongress = new InternationalVoteStateDto
            {
                SnapshotKnown = true, ViewerEmpireIndex = 0,
                IsCivicVoteUnlocked = true, AnyActiveCivicVote = true, ActiveCivicVoteIndex = 0,
                IsCrisisVoteUnlocked = true, ActiveCrisisVotesCount = 2,
                ActiveCivicVote = new InternationalCivicVoteDto
                {
                    CivicName = "Civics_Economy01", State = "Active", TurnBegin = 48, TurnEnd = 0,
                    MyBallotKnown = true, MyChoiceIndex = -1
                },
                ActiveCrisisVotes = new List<InternationalCrisisVoteDto>
                {
                    new() { PoolAllocationIndex = 2, State = "Active", DeclaratorEmpireIndex = 1, TargetedEmpireIndex = 2, TurnBegin = 49, TurnEnd = 0, MyBallotKnown = true, MySidedEmpireIndex = -1 },
                    new() { PoolAllocationIndex = 3, State = "Active", DeclaratorEmpireIndex = 1, TargetedEmpireIndex = 3, TurnBegin = 49, TurnEnd = 55, MyBallotKnown = true, MySidedEmpireIndex = -1 }
                },
                Options = new List<CongressOptionDto>
                {
                    new() { ViewerEmpireIndex = 0, Action = "VoteForCivicChoiceIndex", Definition = "Civics_Economy01", Choice = 0, ChoiceName = "Civics_Economy01_Choice01", Flags = "None" },
                    new() { ViewerEmpireIndex = 0, Action = "SideWithCrisisDeclarator", CrisisId = 2, Flags = "None" },
                    new() { ViewerEmpireIndex = 0, Action = "SideWithCrisisDeclarator", CrisisId = 3, Flags = "None" }
                }
            };
            var notices = MandatoryDecisionService.EvaluateMultiTurnDeferrableNotices(v);
            string joined = string.Join("\n", notices);
            Assert(joined.Contains("Civics_Economy01` (end turn unknown, not yet voted)", StringComparison.Ordinal) &&
                   joined.Contains("crisisId=2` (E1 vs E2, end turn unknown, not yet voted)", StringComparison.Ordinal) &&
                   joined.Contains("crisisId=3` (E1 vs E3, Ends T55, `5`t left, not yet voted)", StringComparison.Ordinal) &&
                   !joined.Contains("Ends T0", StringComparison.Ordinal),
                $"Congress notices must never fabricate Ends T0 when TurnEnd is unobserved.\n{joined}");
        });

        run("DeepR9D-4: LocalizationCore purges mid-word truncation, hardcoded (10t), hardcoded 1..8/11..39 resource ranges, hardcoded ideology/civic tables on live DTOs, and Settlement CJK fallback", () =>
        {
            // (a) Word-boundary truncation never slices words or leaves dangling punctuation
            string trunc = OfficialEnglishLocalization.TruncateAtWordBoundary(
                "+2 Food on each City (Seasoned food adds flavor, but salt's great taste endures)", 66);
            Assert(trunc.Length <= 66 && trunc.EndsWith("...", StringComparison.Ordinal) &&
                   !trunc.EndsWith("grea...", StringComparison.Ordinal) &&
                   !trunc.EndsWith(",...", StringComparison.Ordinal),
                $"TruncateAtWordBoundary sliced mid-word or left dangling punctuation: '{trunc}'");
            Assert(OfficialEnglishLocalization.TruncateAtWordBoundary("Hello", 3) == "Hel",
                "TruncateAtWordBoundary must handle maxChars <= 3 safely.");

            // (b) Repeatable status duration reads live StatusDurationByName (never fabricates 10t)
            var customDur = new Dictionary<string, (int, bool)>(StringComparer.OrdinalIgnoreCase)
            {
                ["Status_City_RepeatableFood"] = (15, false),
                ["Status_City_RepeatableCulture"] = (8, true)
            };
            Assert(OfficialEnglishLocalization.FormatRepeatableStatusDurationTag(customDur, "Status_City_RepeatableFood") == " (15t) [Normal-speed base; scaled by GameSpeed]" &&
                   OfficialEnglishLocalization.FormatRepeatableStatusDurationTag(customDur, "Status_City_RepeatableCulture") == " (8t) [fixed duration]" &&
                   OfficialEnglishLocalization.FormatRepeatableStatusDurationTag(customDur, "Status_City_Unknown") == " [duration unknown; scaled by GameSpeed]",
                "FormatRepeatableStatusDurationTag must use live table durations and never fabricate (10t).");

            // (c) NormalizeInternalResourceId uses live dictionary classification (not hardcoded 1..8 / 11..39)
            var modDict = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["%Luxury05Title"] = "Amber",
                ["%Strategic19Title"] = "Titanium",
                ["%Luxury105Title"] = "Starlight"
            };
            Assert(OfficialEnglishLocalization.NormalizeInternalResourceId("Resource05", modDict) == "Luxury05" &&
                   OfficialEnglishLocalization.NormalizeInternalResourceId("POI_ResourceDeposit19", modDict) == "Strategic19" &&
                   OfficialEnglishLocalization.NormalizeInternalResourceId("Resource105", modDict) == "Luxury105" &&
                   OfficialEnglishLocalization.NormalizeInternalResourceId("Resource99", modDict) == "Resource99" &&
                   OfficialEnglishLocalization.NormalizeInternalResourceId("Resource01", new Dictionary<string, string>(), allowLegacyRangeFallback: false) == "Resource01",
                "NormalizeInternalResourceId must respect live localization table instead of hardcoded 1..8/11..39 ranges.");

            // (d) Live IdeologicalAxisDto section-driven tier & suffix (custom 7-band scale + unavailable empty list)
            var customAxis = new IdeologicalAxisDto
            {
                AxisName = "IdeologicalAxis_Custom", Value = -13,
                Sections = new List<IdeologySectionDto>
                {
                    new() { Minimum = -15, Maximum = -11, PublicDescriptors = new() { "Effect_EmpireBonus_Ideology_Custom_Left03" } },
                    new() { Minimum = -10, Maximum = -6 },
                    new() { Minimum = -5, Maximum = -2 },
                    new() { Minimum = -1, Maximum = 1 },
                    new() { Minimum = 2, Maximum = 5 },
                    new() { Minimum = 6, Maximum = 10 },
                    new() { Minimum = 11, Maximum = 15 }
                }
            };
            Assert(OfficialEnglishLocalization.ComputeIdeologyTier(customAxis) == 3 &&
                   OfficialEnglishLocalization.ResolveIdeologySectionSuffix(customAxis) == "Left03",
                "Live IdeologicalAxisDto must derive tier=3 and Left03 from custom 7-band Sections.");
            customAxis.Value = 12;
            Assert(OfficialEnglishLocalization.ComputeIdeologyTier(customAxis) == 3 &&
                   OfficialEnglishLocalization.ResolveIdeologySectionSuffix(customAxis) == "Right03",
                "Live IdeologicalAxisDto without descriptor suffix must compute Right03 from live band offset.");
            var emptyLiveAxis = new IdeologicalAxisDto { Value = -9, Sections = new List<IdeologySectionDto>() };
            Assert(OfficialEnglishLocalization.ComputeIdeologyTier(emptyLiveAxis) == null &&
                   OfficialEnglishLocalization.ResolveIdeologySectionSuffix(emptyLiveAxis) == null,
                "Empty live Sections list (scale unavailable) must return null rather than falling back to hardcoded thresholds.");

            // (e) Live GetDependentChildCivicDefinitions reads RequiredCivic / RequiredChoices instead of hardcoded table
            var liveCivics = new List<CivicStateDto>
            {
                new() { DefinitionName = "Civics_ModParent", IsReversible = true, ActiveChoiceName = "Civics_ModParent_Choice01" },
                new() { DefinitionName = "Civics_ModChild", IsReversible = true, RequiredCivic = "Civics_ModParent", RequiredChoices = new() { "Civics_ModParent_Choice01" } },
                new() { DefinitionName = "Civics_Government02", IsReversible = true, ActiveChoiceName = "Civics_Government02_Choice01" }
            };
            var modChildren = OfficialEnglishLocalization.GetDependentChildCivicDefinitions(liveCivics, "Civics_ModParent", "Civics_ModParent_Choice01");
            var noLegacyLeak = OfficialEnglishLocalization.GetDependentChildCivicDefinitions(liveCivics, "Civics_Government02", "Civics_Government02_Choice01");
            Assert(modChildren.Count == 1 && modChildren[0] == "Civics_ModChild" && noLegacyLeak.Count == 0,
                "Live GetDependentChildCivicDefinitions must read live RequiredCivic/RequiredChoices without legacy table bleed.");

            // (f) Unmapped pure-CJK string falls back to "Unknown", never "Settlement"
            string unmapped = OfficialEnglishLocalization.ToPureEnglishName("未知未映射词条测试");
            Assert(unmapped == "Unknown", $"Unmapped CJK fallback must be 'Unknown', got '{unmapped}'.");
        });

        run("DeepR9D-5: CurrentRulesPanel fixes Live R8 rules/formulas ([DEPRECATED] tagging & default hiding, [culture-specific] tagging, honest raw *0 RPN) and SubmissionCostRpn dedup", () =>
        {
            var view = BuildBaseEra1View();
            view.Meta.Turn = 356;
            view.Meta.GameId = "g-r9d-rules";
            var rules = new MatchRulesSnapshotDto
            {
                GameId = "g-r9d-rules",
                DiplomacyAndWarScore = new DiplomacyAndWarScoreRulesDto
                {
                    IsVassalizationDisabled = false,
                    AllOutWarPenaltyNotificationReminderCycle = 5,
                    SubmissionCostRpnName = "SubmissionCost"
                },
                Formulas = new Dictionary<string, LiveRpnFormulaDto>
                {
                    ["SubmissionCost"] = new()
                    {
                        Key = "SubmissionCost", Category = "Diplomacy & War",
                        InfixFormula = "(Target.CityTerritoryCount + VassalCityTerritoryCount + Target.OccupiedCityTerritoryCount) * 25 / 2"
                    },
                    ["DiplomaticConsulatActionCost_LeverageBringIssueToTheWorldOrganisation_Deprecated"] = new()
                    {
                        Key = "DiplomaticConsulatActionCost_LeverageBringIssueToTheWorldOrganisation_Deprecated",
                        Category = "Diplomacy & War",
                        InfixFormula = "50 + Era * 10"
                    },
                    ["UnitCost_Era4_Swiss_Reislaufer"] = new()
                    {
                        Key = "UnitCost_Era4_Swiss_Reislaufer", Category = "Combat & Units",
                        InfixFormula = "120 + UnitCount * 15"
                    },
                    ["ProductionCostModifier_Unit_Era4_Swiss_Reislaufer"] = new()
                    {
                        Key = "ProductionCostModifier_Unit_Era4_Swiss_Reislaufer", Category = "Combat & Units",
                        InfixFormula = "0.5"
                    },
                    ["GettingRansackedByMonsterMoralGain"] = new()
                    {
                        Key = "GettingRansackedByMonsterMoralGain", Category = "Diplomacy & War",
                        InfixFormula = "-3 + MonsterLevel * 0"
                    },
                    ["TechnologyCost_Era4_Tier2"] = new()
                    {
                        Key = "TechnologyCost_Era4_Tier2", Category = "Era Stars & Tech",
                        InfixFormula = "1400 * TechnologyCostMultiplier"
                    }
                }
            };

            // (a) Default unfiltered rules/formulas excludes _Deprecated from list & counts, notes hidden count,
            //     tags culture-specific RPNs, and preserves raw engine RPN (-3 + MonsterLevel * 0) verbatim.
            string all = CurrentRulesPanel.Format(view, rules, null, "formulas");
            Assert(all.Contains("Showing 5 of 5 live engine RPN formulas (1 deprecated formula(s) hidden by default", StringComparison.Ordinal) &&
                   !all.Contains("LeverageBringIssueToTheWorldOrganisation_Deprecated", StringComparison.Ordinal) &&
                   all.Contains("Combat & Units (2, 2 culture-specific)", StringComparison.Ordinal) &&
                   all.Contains("`UnitCost_Era4_Swiss_Reislaufer` = `120 + UnitCount * 15` [culture-specific]", StringComparison.Ordinal) &&
                   all.Contains("`ProductionCostModifier_Unit_Era4_Swiss_Reislaufer` = `0.5` [culture-specific]", StringComparison.Ordinal) &&
                   all.Contains("`GettingRansackedByMonsterMoralGain` = `-3 + MonsterLevel * 0`", StringComparison.Ordinal) &&
                   !all.Contains("`GettingRansackedByMonsterMoralGain` = `-3 + MonsterLevel * 0` [culture-specific]", StringComparison.Ordinal) &&
                   !all.Contains("`TechnologyCost_Era4_Tier2` = `1400 * TechnologyCostMultiplier` [culture-specific]", StringComparison.Ordinal),
                $"Unfiltered rules/formulas failed deprecated hiding, culture-specific tagging, or raw *0 preservation:\n{all}");

            // (b) Searching formulas:deprecated or formulas:LeverageBringIssue surfaces it explicitly tagged [DEPRECATED]
            string depSearch = CurrentRulesPanel.Format(view, rules, null, "formulas:deprecated");
            string nameSearch = CurrentRulesPanel.Format(view, rules, null, "formulas:LeverageBringIssue");
            Assert(depSearch.Contains("`DiplomaticConsulatActionCost_LeverageBringIssueToTheWorldOrganisation_Deprecated` = `50 + Era * 10` [DEPRECATED]", StringComparison.Ordinal) &&
                   nameSearch.Contains("[DEPRECATED]", StringComparison.Ordinal) &&
                   depSearch.Contains("1 [DEPRECATED]", StringComparison.Ordinal),
                $"Filtered deprecated search must tag [DEPRECATED].\n{depSearch}");

            // (c) Searching formulas:culture-specific returns only culture-specific entries
            string csSearch = CurrentRulesPanel.Format(view, rules, null, "formulas:culture-specific");
            Assert(csSearch.Contains("UnitCost_Era4_Swiss_Reislaufer", StringComparison.Ordinal) &&
                   csSearch.Contains("ProductionCostModifier_Unit_Era4_Swiss_Reislaufer", StringComparison.Ordinal) &&
                   !csSearch.Contains("TechnologyCost_Era4_Tier2", StringComparison.Ordinal),
                $"Filtered culture-specific search mismatch:\n{csSearch}");

            // (d) rules/diplomacy renders SubmissionCostRpn once and deduplicates repeated prefix / self-named key
            string diplo = CurrentRulesPanel.Format(view, rules, null, "diplomacy");
            int subCount = diplo.Split("SubmissionCostRpn:", StringSplitOptions.None).Length - 1;
            Assert(subCount == 1 &&
                   diplo.Contains("SubmissionCostRpn: SubmissionCost = (Target.CityTerritoryCount + VassalCityTerritoryCount + Target.OccupiedCityTerritoryCount) * 25 / 2", StringComparison.Ordinal),
                $"rules/diplomacy must render SubmissionCostRpn exactly once:\n{diplo}");
            var dupMap = new Dictionary<string, LiveRpnFormulaDto>
            {
                ["SubmissionCost"] = new() { Key = "SubmissionCost", InfixFormula = "SubmissionCost = X * 2" },
                ["SubmissionCostRpn"] = new() { Key = "SubmissionCostRpn", InfixFormula = "Y * 3" }
            };
            Assert(CurrentRulesPanel.FormatSubmissionCostRpn("SubmissionCost", dupMap) == "SubmissionCost = X * 2" &&
                   CurrentRulesPanel.FormatSubmissionCostRpn("SubmissionCostRpn", dupMap) == "Y * 3",
                "FormatSubmissionCostRpn must strip duplicated prefix and self-named label repetition.");
        });

        run("DeepR9D-6: Source hygiene & strict file line caps across all Round 9D files (CurrentRulesPanel.Sections.cs <= 900, all others <= 980)", () =>
        {
            string assembler = V065Code("src/HumankindArena.CliHost/Prompts/TurnPromptAssembler.cs");
            string locCore = V065Code("src/HumankindArena.CliHost/Localization/LocalizationCore.cs");
            string rulesSec = V065Code("src/HumankindArena.CliHost/Panels/CurrentRulesPanel.Sections.cs");

            Assert(!assembler.Contains("Era 6 21-Era-Star", StringComparison.Ordinal) &&
                   !assembler.Contains("`>= 7` Era Stars", StringComparison.Ordinal),
                "TurnPromptAssembler.cs must not contain hardcoded Era 6 21-Era-Star or >=7 Era Stars.");
            Assert(!locCore.Contains("`{statusKey}` (10t)", StringComparison.Ordinal) &&
                   locCore.Contains("TruncateAtWordBoundary(", StringComparison.Ordinal),
                "LocalizationCore.cs must not hardcode (10t) Repeatable duration and must truncate at word boundaries.");
            Assert(!rulesSec.Contains("LocalEmpire", StringComparison.Ordinal) &&
                   rulesSec.Contains("IsDeprecatedFormulaKey", StringComparison.Ordinal) &&
                   rulesSec.Contains("IsCultureSpecificFormulaKey", StringComparison.Ordinal),
                "CurrentRulesPanel.Sections.cs must be free of LocalEmpire and implement deprecated/culture-specific classification.");

            foreach (var (relPath, cap) in new[]
            {
                ("src/HumankindArena.CliHost/Prompts/TurnPromptAssembler.cs", 980),
                ("src/HumankindArena.CliHost/Prompts/Sections/CoreAndEconomyPromptSection.cs", 980),
                ("src/HumankindArena.CliHost/MandatoryDecisionService.cs", 980),
                ("src/HumankindArena.CliHost/MandatoryDecisionService.WakeUp.cs", 980),
                ("src/HumankindArena.CliHost/Localization/LocalizationCore.cs", 980),
                ("src/HumankindArena.CliHost/Panels/CurrentRulesPanel.Sections.cs", 900),
                ("src/HumankindArena.Orchestrator/Tests/DeepRound09DZeroHardcodingPurge2Tests.cs", 980)
            })
            {
                Assert(V065FileExists(relPath), $"Missing Round 9D file: {relPath}");
                int lines = V065LineCount(relPath);
                Assert(lines > 0 && lines <= cap, $"Round 9D file {relPath} exceeds line cap {cap} ({lines} lines).");
            }
        });

        run("R44-P1: Missing era/culture and osmosis identity stay unavailable", () =>
        {
            var missingEra = BuildBaseEra1View();
            missingEra.EraAndCulture = null!;
            string echo = SimulationOrderToolHandler.FormatCultureTransitionFailureEcho(
                "adopt_culture", new Dictionary<string, string>(), missingEra);
            Assert(echo.Contains("EraStars=unknown/unknown", StringComparison.Ordinal) &&
                   echo.Contains("AvailableCultures=unknown", StringComparison.Ordinal) &&
                   !echo.Contains("EraStars=0/0", StringComparison.Ordinal),
                $"Missing EraAndCulture must remain unknown in the failure diagnostic, not 0/0:\n{echo}");

            string source = V065Code("src/HumankindLLMBridge/Extractors/SocietyWondersEventsExtractor.cs");
            Assert(!source.Contains("SettlementGuid = city?.SettlementGuid ?? 0", StringComparison.Ordinal) &&
                   !source.Contains("TerritoryIndex = city?.MainTerritoryIndex ?? -1", StringComparison.Ordinal) &&
                   source.Contains("if (city == null)", StringComparison.Ordinal) &&
                   source.Contains("OsmosisListComplete=false", StringComparison.Ordinal),
                "Osmosis rows without a resolved native city must be marked incomplete and never emit 0/-1 identity fallbacks.");
        });
    }
}
