using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;

public static class DeepRound14DCulturesNotificationsFormulasAndTendencyTests
{
    private static void Assert(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException(message);
    }

    private static string FindRepoRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "HumankindLLMArena.sln")) &&
                Directory.Exists(Path.Combine(dir.FullName, "src")))
                return dir.FullName;
        }
        throw new DirectoryNotFoundException("Could not locate HumankindLLMArena.sln root from test base directory.");
    }

    private static EmpireCompleteHumanView BuildBaseView(int seat = 1, int turn = 147) =>
        new()
        {
            Meta = new TurnMetaAndVictoryState
            {
                BridgeVersion = "0.6.17",
                GameId = "game-r14d",
                LoadId = "load-r14d",
                SandboxFrame = 1470,
                Turn = turn,
                WorldWidth = 76,
                WorldHeight = 43,
                WorldWrap = true,
                EmpireIndex = seat,
                EmpireName = "Venetians",
                NumberOfMajorEmpires = 4,
                IsAlive = true,
                KnownFameStandings = new List<FameStandingDto>
                {
                    new() { EmpireIndex = 0, EmpireName = "Zhou", IsSelf = seat == 0, IsAlive = true },
                    new() { EmpireIndex = 1, EmpireName = "Venetians", IsSelf = seat == 1, IsAlive = true },
                    new() { EmpireIndex = 2, EmpireName = "Brazilians", IsSelf = seat == 2, IsAlive = true },
                    new() { EmpireIndex = 3, EmpireName = "Soviets", IsSelf = seat == 3, IsAlive = true }
                }
            },
            EraAndCulture = new EraAndCultureState
            {
                CurrentEraIndex = 4,
                CurrentFactionName = "Civilization_Era4_VenetianRepublic",
                CurrentFactionLocalizedName = "Venetians",
                AffinityOrientation = "Merchant",
                EraStarsEarned = 6,
                EraStarsRequired = 7,
                IsNextEraUnlocked = false
            },
            Economy = new EconomyAndResourcesState
            {
                MoneyStock = 5000f,
                MoneyStockExact = 5000m,
                InfluenceStock = 2000f,
                InfluenceStockExact = 2000m
            },
            Diplomacy = new DiplomacyCompleteState
            {
                GrievanceViewerEmpireIndex = seat,
                ExpansionActive = false
            }
        };

    private static TurnNotificationDto MakeStatusCancelNotice(
        int id,
        int observedAtTurn,
        string statusCategoryDefName,
        ulong cityGuid,
        string cityName,
        int tileIndex,
        ulong? initiatorGuid = null,
        string status = "Unread",
        int? firstSeenTurn = null,
        int? eventTurn = null)
    {
        int seenTurn = firstSeenTurn ?? observedAtTurn;
        var fields = new Dictionary<string, string>
        {
            ["CancelledStatusCategoryDefinitionName"] = statusCategoryDefName,
            ["AllEntitiesLocalizedType"] = ""
        };
        var payload = new Dictionary<string, object>
        {
            ["CancelledStatusCategoryDefinitionName"] = statusCategoryDefName,
            ["AllEntitiesLocalizedType"] = "",
            ["Entities"] = new[]
            {
                new { EntityGuid = cityGuid, EntityName = cityName, TileIndex = tileIndex }
            }
        };
        if (initiatorGuid.HasValue && initiatorGuid.Value != 0UL)
        {
            fields["NewlyAppliedInitiatorGUID"] = initiatorGuid.Value.ToString();
            payload["NewlyAppliedInitiatorGUID"] = initiatorGuid.Value;
        }
        return new TurnNotificationDto
        {
            NotificationId = id,
            ViewerEmpireIndex = 1,
            ObservedAtTurn = observedAtTurn,
            FirstSeenTurn = seenTurn,
            IsNewThisTurn = seenTurn == observedAtTurn,
            Turn = eventTurn,
            Category = "StatusCategoryCanceled",
            Priority = "Low",
            Status = status,
            PayloadComplete = true,
            Fields = fields,
            Payload = payload
        };
    }

    private static int CountOccurrences(string haystack, string needle)
    {
        int count = 0;
        int idx = 0;
        while ((idx = haystack.IndexOf(needle, idx, StringComparison.Ordinal)) >= 0)
        {
            count++;
            idx += needle.Length;
        }
        return count;
    }

    private static string ExtractSingleCancelledStatusLabel(EmpireCompleteHumanView baseView, TurnNotificationDto notice)
    {
        baseView.EventsAndNotifications.RecentNotifications = new List<TurnNotificationDto> { notice };
        baseView.EventsAndNotifications.NotificationCount = 1;
        baseView.EventsAndNotifications.NotificationsTruncated = false;
        string single = EnginePanelInspector.InspectPanel(baseView, "notifications", null);
        var match = Regex.Match(single, @"CancelledStatus=([^,\]]+)");
        Assert(match.Success, $"Single StatusCategoryCanceled row must contain CancelledStatus=<name>:\n{single}");
        return match.Groups[1].Value.Trim();
    }

    public static void Run(ref int passed, ref int failed)
    {
        int localPassed = passed;
        int localFailed = failed;
        Run((name, test) =>
        {
            try
            {
                test();
                localPassed++;
                Console.WriteLine($"  [PASS] {name}");
            }
            catch (Exception ex)
            {
                localFailed++;
                Console.WriteLine($"  [FAIL] {name} -> {ex.Message}\n{ex.StackTrace}");
            }
        });
        passed = localPassed;
        failed = localFailed;
    }

    public static void Run(Action<string, Action> runTest)
    {
        runTest("DeepR14D-1: Cultures suppresses ExtraThreshold when <= 0 (Era-7 FixedPoint overflow -796902) or IsFinalEraReached and labels positive non-final ExtraThreshold as Next-era L1 preview", () =>
        {
            // (a) Non-final Era 4: positive ExtraThreshold -> clearly labeled Next-era L1 preview;
            //     negative overflow (-796902) and zero (0) -> completely suppressed!
            var midView = BuildBaseView(seat: 1, turn: 147);
            midView.EraAndCulture.CurrentEraIndex = 4;
            midView.EraAndCulture.EraStarsEarned = 6;
            midView.EraAndCulture.EraStarsRequired = 7;
            midView.EraAndCulture.IsNextEraUnlocked = false;
            midView.EraAndCulture.EraStars = new List<EraStarDto>
            {
                new()
                {
                    DefinitionName = "Fame_EraStar_Builder", LocalizedName = "Builder Stars", Orientation = "Builder",
                    UnlockedLevel = 1, MaxLevel = 3, CurrentScore = 94f, CurrentScoreExact = 94m,
                    NextThreshold = 98f, NextThresholdExact = 98m,
                    ExtraThreshold = 126f, ExtraThresholdExact = 126m,
                    FameReward = 200f, FameRewardExact = 200m, FameRewardKnown = true
                },
                new()
                {
                    DefinitionName = "Fame_EraStar_Merchant", LocalizedName = "Merchant Stars", Orientation = "Merchant",
                    UnlockedLevel = 0, MaxLevel = 3, CurrentScore = 13945f, CurrentScoreExact = 13945m,
                    NextThreshold = 21239f, NextThresholdExact = 21239m,
                    ExtraThreshold = -796902f, ExtraThresholdExact = -796902m,
                    FameReward = 250f, FameRewardExact = 250m, FameRewardKnown = true
                },
                new()
                {
                    DefinitionName = "Fame_EraStar_Farmer", LocalizedName = "Agrarian Stars", Orientation = "Farmer",
                    UnlockedLevel = 0, MaxLevel = 3, CurrentScore = 71f, CurrentScoreExact = 71m,
                    NextThreshold = 95f, NextThresholdExact = 95m,
                    ExtraThreshold = 0f, ExtraThresholdExact = 0m,
                    FameReward = 100f, FameRewardExact = 100m, FameRewardKnown = true
                }
            };

            string midPanel = EnginePanelInspector.InspectPanel(midView, "cultures", null);
            Assert(midPanel.Contains("Next-era L1 preview: 126", StringComparison.Ordinal) &&
                   !midPanel.Contains("Engine extra threshold", StringComparison.Ordinal) &&
                   !midPanel.Contains("-796902", StringComparison.Ordinal) &&
                   !midPanel.Contains("Next-era L1 preview: 0", StringComparison.Ordinal),
                $"Non-final cultures panel must label positive ExtraThreshold as Next-era L1 preview and purge <=0/overflow values:\n{midPanel}");

            // (b) Final Era (Era 6, EraStarsRequired=0): suppress ExtraThreshold EVEN WHEN positive (no next era exists!) AND when overflowed (-796902)
            var finalEra6 = BuildBaseView(seat: 1, turn: 356);
            finalEra6.Meta.EndGameEraLimit = 6;
            finalEra6.EraAndCulture.CurrentEraIndex = 6;
            finalEra6.EraAndCulture.EraStarsEarned = 14;
            finalEra6.EraAndCulture.EraStarsRequired = 0;
            finalEra6.EraAndCulture.IsNextEraUnlocked = false;
            finalEra6.EraAndCulture.EraStars = new List<EraStarDto>
            {
                new()
                {
                    DefinitionName = "Fame_EraStar_Merchant", LocalizedName = "Merchant Stars", Orientation = "Merchant",
                    UnlockedLevel = 1, MaxLevel = 3, CurrentScore = 250000f, CurrentScoreExact = 250000m,
                    NextThreshold = 400000f, NextThresholdExact = 400000m,
                    ExtraThreshold = -796902f, ExtraThresholdExact = -796902m,
                    FameReward = 200f, FameRewardExact = 200m, FameRewardKnown = true
                },
                new()
                {
                    DefinitionName = "Fame_EraStar_Builder", LocalizedName = "Builder Stars", Orientation = "Builder",
                    UnlockedLevel = 1, MaxLevel = 3, CurrentScore = 180f, CurrentScoreExact = 180m,
                    NextThreshold = 210f, NextThresholdExact = 210m,
                    ExtraThreshold = 310f, ExtraThresholdExact = 310m,
                    FameReward = 200f, FameRewardExact = 200m, FameRewardKnown = true
                }
            };

            string finalPanel = EnginePanelInspector.InspectPanel(finalEra6, "cultures", null);
            Assert(finalPanel.Contains("14 earned (final era — no further era evolution)", StringComparison.Ordinal) &&
                   !finalPanel.Contains("-796902", StringComparison.Ordinal) &&
                   !finalPanel.Contains("Engine extra threshold", StringComparison.Ordinal) &&
                   !finalPanel.Contains("Next-era L1 preview", StringComparison.Ordinal),
                $"Final-era cultures panel must suppress ALL ExtraThreshold lines (both overflow and positive):\n{finalPanel}");

            // (c) Custom timeline final era (EndGameEraLimit=4, Era 4, EraStarsRequired=0) -> zero hardcoded Era 6 check!
            finalEra6.Meta.EndGameEraLimit = 4;
            finalEra6.EraAndCulture.CurrentEraIndex = 4;
            string customFinal = EnginePanelInspector.InspectPanel(finalEra6, "cultures", "stars");
            Assert(customFinal.Contains("14 earned (final era — no further era evolution)", StringComparison.Ordinal) &&
                   !customFinal.Contains("Next-era L1 preview", StringComparison.Ordinal) &&
                   !customFinal.Contains("-796902", StringComparison.Ordinal),
                $"Custom final Era 4 must suppress ExtraThreshold without hardcoding Era 6:\n{customFinal}");
        });

        runTest("DeepR14D-2: Cultures emits concise Next-Era Unlock Gap line naming the 1-3 closest unfinished Era Stars on live T147 (6/7), skipping maxed/locked/unobserved stars", () =>
        {
            var view = BuildBaseView(seat: 1, turn: 147);
            view.EraAndCulture.CurrentEraIndex = 4;
            view.EraAndCulture.EraStarsEarned = 6;
            view.EraAndCulture.EraStarsRequired = 7;
            view.EraAndCulture.IsNextEraUnlocked = false;
            view.EraAndCulture.EraStars = new List<EraStarDto>
            {
                new() { DefinitionName = "Fame_EraStar_Warmonger", Orientation = "Warmonger", UnlockedLevel = 1, MaxLevel = 3, CurrentScoreExact = 9m, NextThresholdExact = 12m, FameRewardExact = 200m, FameRewardKnown = true },
                new() { DefinitionName = "Fame_EraStar_Scientist", Orientation = "Scientist", UnlockedLevel = 3, MaxLevel = 3, CurrentScoreExact = 44m, NextThresholdExact = 45m, FameRewardExact = 0m, FameRewardKnown = true },
                new() { DefinitionName = "Fame_EraStar_Merchant", Orientation = "Merchant", UnlockedLevel = 0, MaxLevel = 3, CurrentScoreExact = 13945m, NextThresholdExact = 21239m, FameRewardExact = 250m, FameRewardKnown = true },
                new() { DefinitionName = "Fame_EraStar_Farmer", Orientation = "Farmer", UnlockedLevel = 0, MaxLevel = 3, CurrentScoreExact = 71m, NextThresholdExact = 95m, FameRewardExact = 100m, FameRewardKnown = true },
                new() { DefinitionName = "Fame_EraStar_Expansionist", Orientation = "Expansionist", UnlockedLevel = 0, MaxLevel = 3, CurrentScoreExact = 8m, NextThresholdExact = 9m, FameRewardExact = 100m, FameRewardKnown = true },
                new() { DefinitionName = "Fame_EraStar_Cultural", Orientation = "Cultural", UnlockedLevel = 1, MaxLevel = 3, CurrentScoreExact = 24388m, NextThresholdExact = 28276m, FameRewardExact = 200m, FameRewardKnown = true },
                new() { DefinitionName = "Fame_EraStar_Builder", Orientation = "Builder", UnlockedLevel = 1, MaxLevel = 3, CurrentScoreExact = 94m, NextThresholdExact = 98m, FameRewardExact = 200m, FameRewardKnown = true },
                // Locked near-threshold star and unobserved null-score star must be skipped!
                new() { DefinitionName = "Fame_EraStar_LockedTest", Orientation = "LockedCat", UnlockedLevel = 0, MaxLevel = 3, IsLocked = true, CurrentScoreExact = 99m, NextThresholdExact = 100m, FameRewardKnown = true },
                new() { DefinitionName = "Fame_EraStar_NullTest", Orientation = "UnobservedCat", UnlockedLevel = 0, MaxLevel = 3, CurrentScore = null, CurrentScoreExact = null, NextThresholdExact = 10m, FameRewardKnown = true }
            };

            string panel = EnginePanelInspector.InspectPanel(view, "cultures", null);
            const string expectedLine =
                "- **Next-Era Unlock Gap**: Need `1` more Era Star (`6/7`) for Era `5` — closest: Builder L2 (94/98, +4), Expansionist L1 (8/9, +1), Cultural L2 (24388/28276, +3888).";
            Assert(panel.Contains(expectedLine, StringComparison.Ordinal) &&
                   !panel.Contains("closest: Scientist", StringComparison.Ordinal) &&
                   !panel.Contains("LockedCat L1", StringComparison.Ordinal) &&
                   !panel.Contains("UnobservedCat L1", StringComparison.Ordinal),
                $"T147 6/7 cultures panel must emit exact closest 3 unfinished Era Stars.\nExpected line: {expectedLine}\nActual:\n{panel}");

            // Also works in compact targetId="stars" while staying compact
            string starsPanel = EnginePanelInspector.InspectPanel(view, "cultures", "stars");
            Assert(starsPanel.Contains(expectedLine, StringComparison.Ordinal),
                $"targetId='stars' must also include Next-Era Unlock Gap:\n{starsPanel}");

            // Suppressed once Stars >= StarsRequired OR IsNextEraUnlocked == true OR final era reached!
            view.EraAndCulture.EraStarsEarned = 7;
            Assert(!EnginePanelInspector.InspectPanel(view, "cultures", "stars").Contains("Next-Era Unlock Gap", StringComparison.Ordinal),
                "Next-Era Unlock Gap must be omitted when Stars >= StarsRequired.");

            view.EraAndCulture.EraStarsEarned = 6;
            view.EraAndCulture.IsNextEraUnlocked = true;
            Assert(!EnginePanelInspector.InspectPanel(view, "cultures", "stars").Contains("Next-Era Unlock Gap", StringComparison.Ordinal),
                "Next-Era Unlock Gap must be omitted when IsNextEraUnlocked == true.");

            view.EraAndCulture.IsNextEraUnlocked = false;
            view.EraAndCulture.EraStarsRequired = 0;
            view.Meta.EndGameEraLimit = 4;
            Assert(!EnginePanelInspector.InspectPanel(view, "cultures", "stars").Contains("Next-Era Unlock Gap", StringComparison.Ordinal),
                "Next-Era Unlock Gap must be omitted in the final era.");
        });

        runTest("DeepR14D-3: Notifications groups multiple distinct StatusCategoryCanceled ceremonies on the same settlement & turn into CancelledStatuses=[...] while preserving single ceremony, (×N) dupes, and Initiator=", () =>
        {
            var view = BuildBaseView(seat: 1, turn: 147);
            view.Settlements = new List<SettlementCompleteState>
            {
                new() { SettlementGuid = 818UL, Name = "Assur", Status = "City", MainTerritoryIndex = 12, Column = 48, Row = 28 },
                new() { SettlementGuid = 791UL, Name = "Hàojīng", Status = "City", MainTerritoryIndex = 34, Column = 43, Row = 18 }
            };

            // Dynamically read the humanized single-ceremony labels so this test is 100% deterministic with or without local game assets.
            string lblFood = ExtractSingleCancelledStatusLabel(view, MakeStatusCancelNotice(1, 147, "StatusCategory_City_RepeatableFood", 818UL, "Assur", 2176));
            string lblCulture = ExtractSingleCancelledStatusLabel(view, MakeStatusCancelNotice(2, 147, "StatusCategory_City_RepeatableCulture", 818UL, "Assur", 2176));
            string lblMoney = ExtractSingleCancelledStatusLabel(view, MakeStatusCancelNotice(3, 147, "StatusCategory_City_RepeatableMoney", 818UL, "Assur", 2176));
            string lblOrder = ExtractSingleCancelledStatusLabel(view, MakeStatusCancelNotice(4, 147, "StatusCategory_City_RepeatablePublicOrder", 818UL, "Assur", 2176));

            // (a) 4 distinct ceremonies on Assur T147 (with Food duplicated x2), PLUS 2 distinct ceremonies on Hàojīng T147 with Initiator=Hàojīng,
            //     PLUS 1 single ceremony on Assur on an earlier turn T145 (must stay single-row verbatim!).
            view.EventsAndNotifications.RecentNotifications = new List<TurnNotificationDto>
            {
                MakeStatusCancelNotice(101, 147, "StatusCategory_City_RepeatableFood", 818UL, "Assur", 2176),
                MakeStatusCancelNotice(102, 147, "StatusCategory_City_RepeatableFood", 818UL, "Assur", 2176),
                MakeStatusCancelNotice(103, 147, "StatusCategory_City_RepeatableCulture", 818UL, "Assur", 2176),
                MakeStatusCancelNotice(104, 147, "StatusCategory_City_RepeatableMoney", 818UL, "Assur", 2176),
                MakeStatusCancelNotice(105, 147, "StatusCategory_City_RepeatablePublicOrder", 818UL, "Assur", 2176),
                MakeStatusCancelNotice(201, 147, "StatusCategory_City_RepeatableFood", 791UL, "Hàojīng", 1411, initiatorGuid: 791UL),
                MakeStatusCancelNotice(202, 147, "StatusCategory_City_RepeatableCulture", 791UL, "Hàojīng", 1411, initiatorGuid: 791UL),
                MakeStatusCancelNotice(301, 147, "StatusCategory_City_RepeatableMoney", 818UL, "Assur", 2176, firstSeenTurn: 145)
            };
            view.EventsAndNotifications.NotificationCount = 8;
            view.EventsAndNotifications.NotificationsTruncated = false;

            string panel = EnginePanelInspector.InspectPanel(view, "notifications", null);

            var expectedAssurItems = new[] { lblFood, lblCulture, lblMoney, lblOrder }
                .OrderBy(x => x, StringComparer.OrdinalIgnoreCase)
                .Select(x => string.Equals(x, lblFood, StringComparison.OrdinalIgnoreCase) ? $"{x} (×2)" : x);
            string expectedAssurList = $"CancelledStatuses=[{string.Join(", ", expectedAssurItems)}]";

            var expectedHaojingItems = new[] { lblFood, lblCulture }
                .OrderBy(x => x, StringComparer.OrdinalIgnoreCase);
            string expectedHaojingList = $"CancelledStatuses=[{string.Join(", ", expectedHaojingItems)}], Initiator=Hàojīng (cityId=791)";

            Assert(panel.Contains(expectedAssurList, StringComparison.Ordinal),
                $"Same-city T147 distinct ceremonies on Assur must collapse into one CancelledStatuses=[...] preserving (×2) on duplicated ceremony.\nExpected: {expectedAssurList}\nActual:\n{panel}");
            Assert(panel.Contains(expectedHaojingList, StringComparison.Ordinal),
                $"Same-city T147 distinct ceremonies on Hàojīng must collapse and preserve Initiator=.\nExpected: {expectedHaojingList}\nActual:\n{panel}");
            Assert(panel.Contains($"- T145 | Other / StatusCategoryCanceled | Low | Unread | StatusCategoryCanceled [CancelledStatus={lblMoney}]", StringComparison.Ordinal),
                $"Single-ceremony T145 row on Assur must stay verbatim (not merged across turns and not pluralized):\n{panel}");
            Assert(CountOccurrences(panel, "EntityName=Assur") == 2 &&
                   CountOccurrences(panel, "EntityName=Hàojīng") == 1,
                $"Expected exactly 2 Assur entity lines (T147 grouped + T145 single) and 1 Hàojīng entity line (T147 grouped):\n{panel}");

            // (b) Exact-duplicate single ceremony (DeepR6C regression check): ONLY 1 distinct ceremony repeated x2 stays single CancelledStatus=... with trailing (×2)!
            view.EventsAndNotifications.RecentNotifications = new List<TurnNotificationDto>
            {
                MakeStatusCancelNotice(401, 147, "StatusCategory_City_RepeatableCulture", 791UL, "Hàojīng", 1411),
                MakeStatusCancelNotice(402, 147, "StatusCategory_City_RepeatableCulture", 791UL, "Hàojīng", 1411)
            };
            view.EventsAndNotifications.NotificationCount = 2;
            string dupSingle = EnginePanelInspector.InspectPanel(view, "notifications", null);
            Assert(dupSingle.Contains($"StatusCategoryCanceled [CancelledStatus={lblCulture}]", StringComparison.Ordinal) &&
                   dupSingle.Contains("(×2)", StringComparison.Ordinal) &&
                   !dupSingle.Contains("CancelledStatuses=[", StringComparison.Ordinal),
                $"Exact-duplicate single ceremony must stay verbatim with trailing (×2):\n{dupSingle}");
        });

        runTest("DeepR14D-4: IsTogetherWeRuleExpansionFormulaKey classifies live DLC formulas cleanly and rules/formulas tags them ONLY when ExpansionActive == false", () =>
        {
            string[] dlcKeys =
            {
                "Bribe_LeverageCost",
                "DiplomaticConsulatActionCost_LeverageReduceWarScore",
                "DiplomaticConsulatGain_LeverageRenounceGrievance",
                "ProductionCost_Consulat",
                "CrisisVote_UnsanctionedWarLeverageGain",
                "CivicVote_InfluenceCostToDiscard",
                "IdeologicalConsensus_InfluenceCostToContribute",
                "ActionCost_LeverageAction_LegacyTrait_Upgrade_Diplomat",
                "ArtificialWonderParticipationCompleted_Reward_Leverage",
                "Fame_EraStar_Diplomat_Base",
                "ArmyAction_ManipulateCity_ExperienceGain",
                "Congress_VoteThreshold",
                "Embassy_AgreementBonus",
                "Agent_InfiltrationRange"
            };
            foreach (string k in dlcKeys)
            {
                Assert(CurrentRulesPanel.IsTogetherWeRuleExpansionFormulaKey(k),
                    $"Expected Together We Rule DLC formula key `{k}` to classify true.");
            }

            string?[] baseKeys =
            {
                null, "", "   ",
                "SubmissionCost",
                "DeclareJustifiedWarMoralGain",
                "DeclareUnjustifiedWarMoralGain",
                "DiplomaticAction_LiegeTradeSharePercent",
                "EmpireAction_DiplomaticActionInfluenceCost",
                "EmpireAction_WarReparationsCost",
                "Fame_EraStar_Merchant_Base",
                "ArmyAction_HealUnitCost",
                "SettlementAction_ProductionBuyoutCost",
                "Technology_Era1_Tier1_Cost"
            };
            foreach (string? k in baseKeys)
            {
                Assert(!CurrentRulesPanel.IsTogetherWeRuleExpansionFormulaKey(k),
                    $"Base-game/empty formula key `{k ?? "<null>"}` must NOT classify as Together We Rule DLC.");
            }

            var view = BuildBaseView(seat: 1, turn: 147);
            var rules = new MatchRulesSnapshotDto
            {
                GameId = view.Meta.GameId,
                Formulas = new Dictionary<string, LiveRpnFormulaDto>
                {
                    ["Bribe_LeverageCost"] = new() { Key = "Bribe_LeverageCost", Category = "Diplomacy & War", InfixFormula = "50 * EraIndex" },
                    ["DiplomaticConsulatActionCost_LeverageReduceWarScore"] = new() { Key = "DiplomaticConsulatActionCost_LeverageReduceWarScore", Category = "Diplomacy & War", InfixFormula = "30" },
                    ["ActionCost_LeverageAction_LegacyTrait_Upgrade_Diplomat"] = new() { Key = "ActionCost_LeverageAction_LegacyTrait_Upgrade_Diplomat", Category = "Diplomacy & War", InfixFormula = "100" },
                    ["SubmissionCost"] = new() { Key = "SubmissionCost", Category = "Diplomacy & War", InfixFormula = "TerritoryCount * 25" }
                }
            };

            const string dlcTag = "[Together We Rule DLC — inactive in this match]";

            // (a) ExpansionActive == false -> DLC formulas get tagged, base SubmissionCost stays untagged
            view.Diplomacy.ExpansionActive = false;
            string disabledOut = CurrentRulesPanel.Format(view, rules, null, "formulas");
            Assert(disabledOut.Contains($"`Bribe_LeverageCost` = `50 * EraIndex` {dlcTag}", StringComparison.Ordinal) &&
                   disabledOut.Contains($"`DiplomaticConsulatActionCost_LeverageReduceWarScore` = `30` {dlcTag}", StringComparison.Ordinal) &&
                   disabledOut.Contains($"`ActionCost_LeverageAction_LegacyTrait_Upgrade_Diplomat` = `100` [culture-specific] {dlcTag}", StringComparison.Ordinal) &&
                   disabledOut.Contains("`SubmissionCost` = `TerritoryCount * 25`", StringComparison.Ordinal) &&
                   !disabledOut.Contains($"`SubmissionCost` = `TerritoryCount * 25` {dlcTag}", StringComparison.Ordinal),
                $"rules/formulas with ExpansionActive=false must tag DLC formulas only:\n{disabledOut}");

            // (b) ExpansionActive == true -> ZERO DLC-inactive tags!
            view.Diplomacy.ExpansionActive = true;
            string enabledOut = CurrentRulesPanel.Format(view, rules, null, "formulas");
            Assert(!enabledOut.Contains(dlcTag, StringComparison.Ordinal) &&
                   enabledOut.Contains("`Bribe_LeverageCost` = `50 * EraIndex`", StringComparison.Ordinal),
                $"rules/formulas with ExpansionActive=true must omit inactive DLC tags:\n{enabledOut}");

            // (c) ExpansionActive == null (unobserved) -> ZERO DLC-inactive tags (never assume disabled)!
            view.Diplomacy.ExpansionActive = null;
            string nullOut = CurrentRulesPanel.Format(view, rules, null, "formulas");
            Assert(!nullOut.Contains(dlcTag, StringComparison.Ordinal),
                $"rules/formulas with ExpansionActive=null must omit inactive DLC tags:\n{nullOut}");
        });

        runTest("DeepR14D-5: Bridge EmpireAndSocietyPreviews.Units.cs resolves IdeologicalAxisDefinition dynamically (zero hardcoding, net472/C#7.3 clean) and NativeEmpirePreviewPanels notes resolved axis alias", () =>
        {
            string root = FindRepoRoot();
            string unitsPath = Path.Combine(root, "src", "HumankindLLMBridge", "Orders", "EmpireAndSocietyPreviews.Units.cs");
            Assert(File.Exists(unitsPath), $"Missing Bridge file: {unitsPath}");
            string src = File.ReadAllText(unitsPath);

            Assert(src.Contains("ResolveIdeologicalAxisDefinition(", StringComparison.Ordinal) &&
                   src.Contains("IdeologicalAxisPrefix = \"IdeologicalAxis_\"", StringComparison.Ordinal) &&
                   src.Contains("db.TryGetValue(new StaticString(trimmed)", StringComparison.Ordinal) &&
                   src.Contains("db.TryGetValue(new StaticString(IdeologicalAxisPrefix + trimmed)", StringComparison.Ordinal) &&
                   src.Contains("db.GetValues()", StringComparison.Ordinal) &&
                   src.Contains("StripIdeologicalAxisPrefix(", StringComparison.Ordinal) &&
                   src.Contains("LocalizationResolver.Localize(entry.Name)", StringComparison.Ordinal) &&
                   !src.Contains("IsIdeologicalAxisStemMatch(", StringComparison.Ordinal) &&
                   src.Contains("if (exactCount == 1) return exactMatch;", StringComparison.Ordinal) &&
                   src.Contains("if (localizedCount == 1) return localizedMatch;", StringComparison.Ordinal) &&
                   !src.Contains("stemCount", StringComparison.Ordinal) && !src.Contains("isAxisActive = false", StringComparison.Ordinal),
                "EmpireAndSocietyPreviews.Units.cs must implement tiered, unambiguous dynamic IdeologicalAxisDefinition lookup against the live DB.");

            // Extract ResolveIdeologicalAxisDefinition body to verify zero hardcoded axis names & strict net472 C# 7.3 syntax!
            int startIdx = src.IndexOf("private const string IdeologicalAxisPrefix", StringComparison.Ordinal);
            int endIdx = src.IndexOf("private static NativeEmpireQueryResponse InspectMinorTendency", StringComparison.Ordinal);
            Assert(startIdx >= 0 && endIdx > startIdx, "Could not locate IdeologicalAxis helper block in EmpireAndSocietyPreviews.Units.cs.");
            string helperBlock = src[startIdx..endIdx];

            Assert(!helperBlock.Contains("Geopolitic", StringComparison.OrdinalIgnoreCase) &&
                   !helperBlock.Contains("Economy", StringComparison.OrdinalIgnoreCase) &&
                   !helperBlock.Contains("Economic", StringComparison.OrdinalIgnoreCase) &&
                   !helperBlock.Contains("Society", StringComparison.OrdinalIgnoreCase) &&
                   !helperBlock.Contains("Social", StringComparison.OrdinalIgnoreCase) &&
                   !helperBlock.Contains("Order", StringComparison.OrdinalIgnoreCase),
                "Dynamic IdeologicalAxisDefinition lookup must contain ZERO hardcoded axis names.");

            Assert(!src.Contains("EffectMapper", StringComparison.OrdinalIgnoreCase) &&
                   !src.Contains("LocalEmpire.", StringComparison.OrdinalIgnoreCase) &&
                   !src.Contains("Sandbox.LocalEmpire", StringComparison.OrdinalIgnoreCase) &&
                   !helperBlock.Contains("is not null", StringComparison.Ordinal) &&
                   !helperBlock.Contains("new()", StringComparison.Ordinal) &&
                   !helperBlock.Contains("..", StringComparison.Ordinal) &&
                   !helperBlock.Contains(".Contains(", StringComparison.Ordinal),
                "EmpireAndSocietyPreviews.Units.cs must obey Bridge net472 C# 7.3 syntax and zero EffectMapper/LocalEmpire-property rules.");

            // Verify NativeEmpirePreviewPanels.Extended.cs renders resolved axis alias cleanly and preserves 0/negative values!
            var view = BuildBaseView(seat: 1, turn: 147);
            view.Diplomacy.KnownMinorFactions.Add(new MinorFactionRelationDto
            {
                MinorEmpireIndex = 5,
                Name = "Tlaxcaltecs",
                Status = "Young",
                EraIndex = 4
            });

            var aliasReq = new NativeEmpireQueryRequest
            {
                Kind = EmpirePreviewChecks.MinorTendencyKind,
                MinorEmpireIndex = 5,
                AxisName = "Geopolitic"
            };
            var aliasResp = new NativeEmpireQueryResponse
            {
                Selection = aliasReq,
                SandboxFrame = 1470,
                Succeeded = true,
                RequestStatus = "Completed",
                MinorTendency = new MinorTendencyPreviewDto
                {
                    MinorEmpireIndex = 5,
                    AxisName = "IdeologicalAxis_Geopolitic",
                    IsAxisActive = true,
                    CurrentAxisValue = 0,
                    TargetAxisValue = -1,
                    LocalEmpireAxisValue = 2,
                    KnownInfluencingEmpires = new List<int> { 1, 2 }
                }
            };
            string renderedAlias = NativeEmpirePreviewPanels.Format(view, aliasResp);
            Assert(renderedAlias.Contains("`IdeologicalAxis_Geopolitic` (resolved from 'Geopolitic')", StringComparison.Ordinal) &&
                   renderedAlias.Contains("Current=`0`, Target=`-1`, LocalEmpire=`2`", StringComparison.Ordinal),
                $"FormatMinorTendency must show canonical axis with resolved-from note when alias was passed:\n{renderedAlias}");

            // Canonical input omits (resolved from ...)
            aliasReq.AxisName = "IdeologicalAxis_Geopolitic";
            string renderedCanonical = NativeEmpirePreviewPanels.Format(view, aliasResp);
            Assert(renderedCanonical.Contains("`IdeologicalAxis_Geopolitic` (Turn 147", StringComparison.Ordinal) &&
                   !renderedCanonical.Contains("resolved from", StringComparison.Ordinal),
                $"FormatMinorTendency must omit resolved-from note when canonical axis name was passed:\n{renderedCanonical}");
        });

        runTest("DeepR14D-6: Strict Round 14D line caps (CurrentRulesPanel.Sections<=890, CurrentRulesPanel<=900, NativeEmpirePreviewPanels.Extended<=900, others<=980) and placement hygiene", () =>
        {
            string root = FindRepoRoot();
            var caps = new (string RelPath, int MaxLines, bool CheckCliHygiene)[]
            {
                ("src/HumankindArena.CliHost/Panels/ProgressionAndSocietyPanels.cs", 980, true),
                ("src/HumankindArena.CliHost/Panels/EmpireAndNotificationPanels.cs", 980, true),
                ("src/HumankindArena.CliHost/Panels/CurrentRulesPanel.cs", 900, true),
                ("src/HumankindArena.CliHost/Panels/CurrentRulesPanel.Sections.cs", 890, true),
                ("src/HumankindLLMBridge/Orders/EmpireAndSocietyPreviews.Units.cs", 980, false),
                ("src/HumankindArena.CliHost/Panels/NativeEmpirePreviewPanels.Extended.cs", 900, false),
                ("src/HumankindArena.Orchestrator/Tests/DeepRound14DCulturesNotificationsFormulasAndTendencyTests.cs", 980, false)
            };

            foreach (var (relPath, maxLines, checkCliHygiene) in caps)
            {
                string full = Path.Combine(root, relPath.Replace('/', Path.DirectorySeparatorChar));
                Assert(File.Exists(full), $"Missing Round 14D owned file: {relPath}");
                string[] lines = File.ReadAllLines(full);
                Assert(lines.Length > 0 && lines.Length <= maxLines,
                    $"Round 14D owned file {relPath} has {lines.Length} lines (strict limit <= {maxLines}).");
                if (checkCliHygiene)
                {
                    string raw = string.Join("\n", lines);
                    Assert(!raw.Contains("LocalEmpire", StringComparison.OrdinalIgnoreCase) &&
                           !raw.Contains("EffectMapper", StringComparison.OrdinalIgnoreCase),
                        $"Round 14D CliHost file {relPath} must contain zero LocalEmpire or EffectMapper references.");
                }
            }

            string rulesMain = File.ReadAllText(Path.Combine(root, "src", "HumankindArena.CliHost", "Panels", "CurrentRulesPanel.cs"));
            string rulesSec = File.ReadAllText(Path.Combine(root, "src", "HumankindArena.CliHost", "Panels", "CurrentRulesPanel.Sections.cs"));
            Assert(rulesMain.Contains("public static bool IsTogetherWeRuleExpansionFormulaKey(", StringComparison.Ordinal) &&
                   !rulesSec.Contains("bool IsTogetherWeRuleExpansionFormulaKey(", StringComparison.Ordinal),
                "IsTogetherWeRuleExpansionFormulaKey helper definition must reside in CurrentRulesPanel.cs (not CurrentRulesPanel.Sections.cs).");
        });
    }
}
