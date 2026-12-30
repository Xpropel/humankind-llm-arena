using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator;

public static class DeepRound15CEconomyReconciliationRulesAndClimateTests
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

    private static EmpireCompleteHumanView BuildBaseView(int seat = 1, int turn = 420) =>
        new()
        {
            Meta = new TurnMetaAndVictoryState
            {
                BridgeVersion = "0.6.17",
                GameId = "game-r15c",
                LoadId = "load-r15c",
                SandboxFrame = 4200,
                Turn = turn,
                WorldWidth = 76,
                WorldHeight = 43,
                WorldWrap = true,
                EmpireIndex = seat,
                EmpireName = "Swedes",
                NumberOfMajorEmpires = 4,
                IsAlive = true,
                KnownFameStandings = new List<FameStandingDto>
                {
                    new() { EmpireIndex = 0, EmpireName = "Egyptians", IsSelf = seat == 0, IsAlive = true },
                    new() { EmpireIndex = 1, EmpireName = "Swedes", IsSelf = seat == 1, IsAlive = true },
                    new() { EmpireIndex = 2, EmpireName = "Brazilians", IsSelf = seat == 2, IsAlive = true },
                    new() { EmpireIndex = 3, EmpireName = "Soviets", IsSelf = seat == 3, IsAlive = true }
                }
            },
            EraAndCulture = new EraAndCultureState
            {
                CurrentEraIndex = 6,
                CurrentFactionName = "Civilization_Era6_Sweden",
                CurrentFactionLocalizedName = "Swedes",
                AffinityOrientation = "Scientist",
                EraStarsEarned = 12,
                EraStarsRequired = 0,
                IsNextEraUnlocked = false
            },
            Economy = new EconomyAndResourcesState
            {
                MoneyStock = 50000f,
                MoneyStockExact = 50000m,
                MoneyNet = 4280f,
                MoneyNetExact = 4280m,
                InfluenceStock = 12000f,
                InfluenceNet = 450f,
                ResearchNet = 9800f,
                Stability = 92f,
                CityCountingTowardCap = 5,
                CityCap = 7
            },
            Settlements = new List<SettlementCompleteState>
            {
                new()
                {
                    SettlementGuid = 1001UL,
                    Name = "Stockholm",
                    Status = "City",
                    Yields = new FimsDto { Money = 12000f, Pollution = 40f }
                },
                new()
                {
                    SettlementGuid = 1002UL,
                    Name = "Uppsala",
                    Status = "City",
                    Yields = new FimsDto { Money = 8000f, Pollution = 25f }
                }
            }
        };

    private static MatchRulesSnapshotDto BuildBaseRules(string gameId = "game-r15c") =>
        new()
        {
            GameId = gameId,
            DatabaseRevision = 99,
            GameSpeed = new GameSpeedRulesDto
            {
                DefinitionName = "GameSpeed_Fast",
                LocalizedName = "Fast",
                DefaultGameSpeedMultiplier = 0.67m,
                ProductionCostMultiplier = 0.67m,
                TechnologyCostMultiplier = 0.67m,
                GrowthGainMultiplier = 1.5m,
                EndGameTurnLimitMultiplier = 0.67f,
                CalendarSpeedFactor = 1.5f,
                RevolutionReferenceName = "Revolution_Fast",
                PollutionDefinitionName = "PollutionDefinition_Fast"
            },
            EndGame = new EndGameRulesDto
            {
                DefinitionName = "EndGameDefinition_LastHumanStanding",
                IsEndless = false,
                TurnLimit = null,
                BlockContinueGame = false,
                Conditions = new List<EndGameConditionRuleDto>
                {
                    new() { DefinitionName = "EndGameCondition_AllPlayerVassalized", TypeName = "AllPlayerVassalized", IsEnabled = true },
                    new() { DefinitionName = "EndGameCondition_EmpireEliminated", TypeName = "EmpireEliminated", IsEnabled = true },
                    new() { DefinitionName = "EndGameCondition_Pollution", TypeName = "Pollution", IsEnabled = false }
                }
            },
            PollutionAndClimate = new PollutionAndClimateRulesDto
            {
                PollutionDefinitionName = "PollutionDefinition_Disabled",
                IsPollutionDisabled = true,
                WorldSizeFactorExact = 1.5m,
                BaseEndGamePollutionThresholdExact = 20000m,
                EffectiveEndGamePollutionThresholdExact = 30000m
            }
        };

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
        runTest("DeepR15C-1: Tag_Empire_Major [Add] negative army upkeep reconciles to MoneyNet without +16370 double-count while positive Tag_Empire_Major [Add] stays in otherModifierLines", () =>
        {
            var view = BuildBaseView();
            // Live T420 shape: Settlements=+20000, UnitCollectionUpkeepExact=-16370, TradeUpkeepExact=100,
            // Percent=+500, LegacyTrait=+200, positive Tag_Empire_Major [Add]=+50 -> MoneyNet = 20000 - 16370 - 100 + 500 + 200 + 50 = 4280.
            view.Economy.MoneyNet = 4280f;
            view.Economy.MoneyNetExact = 4280m;
            view.Economy.UnitCollectionUpkeep = -16370f;
            view.Economy.UnitCollectionUpkeepExact = -16370m;
            view.Economy.TradeUpkeep = 100f;
            view.Economy.TradeUpkeepExact = 100m;
            view.Economy.MoneyBreakdown = new List<PropertyBreakdownLineDto>
            {
                new() { Label = "Settlement", SourceType = "Settlement", Operation = "Add", Gain = 12000f, GainExact = 12000m },
                new() { Label = "Settlement", SourceType = "Settlement", Operation = "Add", Gain = 8000f, GainExact = 8000m },
                new() { Label = "Tag_Empire_Major", DescriptorName = "Tag_Empire_Major", SourceType = "MajorEmpire", Operation = "Add", Gain = -16370f, GainExact = -16370m },
                new() { Label = "Tag_Empire_Major", DescriptorName = "Tag_Empire_Major", SourceType = "MajorEmpire", Operation = "Sub", Gain = -100f, GainExact = -100m },
                new() { Label = "Effect_EmpireBonus_TradeMoney", DescriptorName = "Effect_EmpireBonus_TradeMoney", SourceType = "MajorEmpire", Operation = "Percent", Gain = 500f, GainExact = 500m },
                new() { Label = "Effect_LegacyTrait_Era3_GhanaEmpire", DescriptorName = "Effect_LegacyTrait_Era3_GhanaEmpire", SourceType = "MajorEmpire", Operation = "Add", Gain = 200f, GainExact = 200m },
                new() { Label = "Tag_Empire_Major", DescriptorName = "Tag_Empire_Major", SourceType = "MajorEmpire", Operation = "Add", Gain = 50f, GainExact = 50m }
            };

            string panel = EnginePanelInspector.InspectPanel(view, "economy", null);
            string ledger = panel.Split('\n').Single(l => l.Contains("**Empire Money Ledger Breakdown**", StringComparison.Ordinal));
            Assert(ledger.Contains("UnitemizedDifference=`+750.0/t`", StringComparison.Ordinal) &&
                   ledger.Contains("[[Percent] modifier sum=`+500` across 1 modifier(s)]", StringComparison.Ordinal) &&
                   ledger.Contains("[Non-settlement non-[Percent] modifier sum=`+250` across 2 modifier(s):", StringComparison.Ordinal) &&
                   ledger.Contains("Effect_LegacyTrait_Era3_GhanaEmpire", StringComparison.Ordinal) &&
                   ledger.Contains("`+200`", StringComparison.Ordinal) &&
                   ledger.Contains("Tag_Empire_Major [Add]: `+50`", StringComparison.Ordinal) &&
                   ledger.Contains("; reconciles to MoneyNet]", StringComparison.Ordinal) &&
                   !ledger.Contains("remaining unexplained=+16370", StringComparison.Ordinal) &&
                   !ledger.Contains("remaining unexplained=", StringComparison.Ordinal),
                $"Negative Tag_Empire_Major [Add] (-16370) must reconcile cleanly to MoneyNet while keeping positive Tag_Empire_Major [Add] (+50):\n{ledger}");

            // Percent-only (otherModifierLines.Count == 0) with negative Tag_Empire_Major [Add] also reconciles cleanly with zero remaining delta.
            view.Economy.MoneyBreakdown.RemoveRange(5, 2);
            view.Economy.MoneyNet = 4030f;
            view.Economy.MoneyNetExact = 4030m;
            string percentOnly = EnginePanelInspector.InspectPanel(view, "economy", null);
            string percentLedger = percentOnly.Split('\n').Single(l => l.Contains("**Empire Money Ledger Breakdown**", StringComparison.Ordinal));
            Assert(percentLedger.Contains("[[Percent] modifier sum=`+500` across 1 modifier(s)]", StringComparison.Ordinal) &&
                   !percentLedger.Contains("Remaining non-[Percent] delta=", StringComparison.Ordinal) &&
                   !percentLedger.Contains("remaining unexplained=", StringComparison.Ordinal),
                $"Percent-only ledger with negative Tag_Empire_Major [Add] must not emit bogus remaining delta:\n{percentLedger}");

            // DeepRound12A compatibility: pure [Sub] upkeep gap keeps exact "Tag_Empire_Major [Sub]" wording;
            // pure negative [Add] upkeep gap reports "Tag_Empire_Major [Add]" accurately.
            view.Economy.UnitCollectionUpkeep = 20000f;
            view.Economy.UnitCollectionUpkeepExact = 20000m;
            view.Economy.TradeUpkeep = 100f;
            view.Economy.TradeUpkeepExact = 100m;
            view.Economy.MoneyNet = 16500f;
            view.Economy.MoneyNetExact = 16500m;
            view.Economy.MoneyBreakdown = new List<PropertyBreakdownLineDto>
            {
                new() { Label = "Settlement", SourceType = "Settlement", Operation = "Add", Gain = 20000f, GainExact = 20000m },
                new() { Label = "Tag_Empire_Major", DescriptorName = "Tag_Empire_Major", SourceType = "MajorEmpire", Operation = "Sub", Gain = -4200f, GainExact = -4200m },
                new() { Label = "Effect_EmpireBonus_TradeMoney", DescriptorName = "Effect_EmpireBonus_TradeMoney", SourceType = "MajorEmpire", Operation = "Percent", Gain = 500f, GainExact = 500m },
                new() { Label = "Effect_LegacyTrait_Era3_GhanaEmpire", DescriptorName = "Effect_LegacyTrait_Era3_GhanaEmpire", SourceType = "MajorEmpire", Operation = "Add", Gain = 200f, GainExact = 200m }
            };
            string subGap = EnginePanelInspector.InspectPanel(view, "economy", null);
            Assert(subGap.Contains("; Tag_Empire_Major [Sub] vs recorded army+trade upkeep delta=`+15900/t`]", StringComparison.Ordinal),
                $"Pure [Sub] upkeep delta wording must remain 100% compatible with DeepRound12A:\n{subGap}");

            view.Economy.MoneyBreakdown[1].Operation = "Add";
            string addGap = EnginePanelInspector.InspectPanel(view, "economy", null);
            Assert(addGap.Contains("; Tag_Empire_Major [Add] vs recorded army+trade upkeep delta=`+15900/t`]", StringComparison.Ordinal),
                $"Pure negative [Add] upkeep delta must label [Add] accurately:\n{addGap}");
        });

        runTest("LateSupply11: raw own emissions on a disabled world and stale climate flags remain distinct",()=>
        {
            var v=BuildBaseView();v.Meta.BridgeVersion=ArenaRelease.Current;
            var e=v.Economy;
            e.PollutionEnabled=false;e.GlobalPollutionStock=4021;e.GlobalPollutionStockExact=4021;
            e.GlobalPollutionNet=160;e.GlobalPollutionNetExact=160;
            e.EmpirePollutionStock=null;e.EmpirePollutionStockExact=null;
            e.EmpirePollutionNet=-3.125f;e.EmpirePollutionNetExact=-3.125m;
            v.LateSocietyEconomy=new(){ViewerEmpireIndex=v.Meta.EmpireIndex,Turn=v.Meta.Turn,
                SandboxFrame=v.Meta.SandboxFrame,ClimateAndTimeline=new(){IsPollutionDisabled=true}};
            string Display()=>EnginePanelInspector.InspectPanel(v,"economy",null);
            var text=Display();
            Assert(text.Contains("WorldNet=+160.0/t") && text.Contains("OwnNet=-3.125/t") &&
                text.Contains("OwnStock=unknown") && text.Contains("does NOT trigger endgame") &&
                !text.Contains("no gameplay effect"),"Lost an observed sign, guessed an absent amount, or inferred a penalty.");
            e.PollutionEnabled=true;v.LateSocietyEconomy.SandboxFrame++;
            Assert(!Display().Contains("Pollution Disabled in this match"),"Stale climate flag survived.");
        });

        runTest("DeepR15C-2: Disabled pollution clarifies inert counter in EconomyAndTradePanels (94360.4/30000 + 0/3200 compat) and LateSocietyEconomyPanels.FormatClimateAndTimeline", () =>
        {
            var view = BuildBaseView();
            view.Economy.PollutionEnabled = false;
            view.Economy.GlobalPollutionStock = 94360.4f;
            view.Economy.GlobalPollutionStockExact = 94360.4m;
            view.Economy.GlobalPollutionNet = 312.5f;
            view.Economy.GlobalPollutionNetExact = 312.5m;
            view.Economy.GlobalEndGamePollutionThreshold = 30000f;
            view.Economy.GlobalEndGamePollutionThresholdExact = 30000m;
            view.Economy.GlobalLowPollutionThreshold = 15000f;
            view.Economy.TopPolluterEmpireIndex = 0;
            view.LateSocietyEconomy = new LateSocietyEconomyTelemetryDto
            {
                ViewerEmpireIndex = 1,
                Turn = 420,
                SandboxFrame = 4200,
                ClimateAndTimeline = new ClimateAndTimelineDto
                {
                    TimelineDefinitionName = "Timeline_Default",
                    StartingEraIndex = 0,
                    EndingEraIndex = 6,
                    GlobalEraIndex = 6,
                    IsPollutionDisabled = true,
                    HasWorldPollutionStarted = false,
                    AtmospherePollutionLevel = 0,
                    HighestAtmospherePollutionLevelApplied = 0,
                    AtmosphericPollutionStatusCategoryName = "None",
                    WorldAtmospherePollutionStockExact = 94360.4m,
                    WorldAtmospherePollutionNetExact = 312.5m,
                    AtmosphereWorldSizeFactorExact = 1.5m,
                    EndGamePollutionThresholdExact = 30000m
                }
            };

            string econDisabled = EnginePanelInspector.InspectPanel(view, "economy", null);
            string[] pollLines = econDisabled.Split('\n')
                .Where(l => l.Contains("Pollution", StringComparison.OrdinalIgnoreCase) &&
                            !l.Contains("Late-Game Society & Economy", StringComparison.Ordinal))
                .ToArray();
            Assert(pollLines.Length == 1 &&
                   pollLines[0].Contains("Global=`94360.4/30000` (Pollution Disabled in this match) — does NOT trigger endgame. WorldNet=+312.5/t", StringComparison.Ordinal) &&
                   pollLines[0].Contains("OwnNet=", StringComparison.Ordinal) &&
                   !pollLines[0].Contains("no gameplay effect", StringComparison.Ordinal) &&
                   !econDisabled.Contains("LowThreshold=", StringComparison.Ordinal) &&
                   !econDisabled.Contains("*Pollution Mechanics*", StringComparison.Ordinal),
                $"Live T420 disabled pollution must clarify inert counter on a single line:\n{econDisabled}");

            // DeepRound04B & DeepRound11D substring compatibility for 0/3200.
            view.Economy.GlobalPollutionStock = 0f;
            view.Economy.GlobalPollutionStockExact = 0m;
            view.Economy.GlobalEndGamePollutionThreshold = 3200f;
            view.Economy.GlobalEndGamePollutionThresholdExact = 3200m;
            string compatDisabled = EnginePanelInspector.InspectPanel(view, "economy", null);
            Assert(compatDisabled.Contains("Global=`0/3200` (Pollution Disabled in this match)", StringComparison.Ordinal) &&
                   compatDisabled.Contains("does NOT trigger endgame. WorldNet=+312.5/t", StringComparison.Ordinal) &&
                   !compatDisabled.Contains("no gameplay effect", StringComparison.Ordinal),
                $"0/3200 disabled pollution must remain 100% compatible with DeepRound04B/DeepRound11D:\n{compatDisabled}");

            // LateSocietyEconomyPanels.FormatClimateAndTimeline disabled vs active/unknown.
            string climateDisabled = LateSocietyEconomyPanels.FormatClimateAndTimeline(view, view.LateSocietyEconomy.ClimateAndTimeline);
            Assert(climateDisabled.Contains("Disabled=`true`", StringComparison.Ordinal) &&
                   climateDisabled.Contains("Stock=`94360.4`, Net=`+312.5`, WorldSizeFactor=`1.5`, EndGameThreshold=`30000` (inactive — Pollution disabled in this match; does NOT trigger endgame)", StringComparison.Ordinal),
                $"FormatClimateAndTimeline must mark Stock/Net/EndGameThreshold inactive when IsPollutionDisabled==true:\n{climateDisabled}");

            view.LateSocietyEconomy.ClimateAndTimeline.IsPollutionDisabled = false;
            string climateEnabled = LateSocietyEconomyPanels.FormatClimateAndTimeline(view, view.LateSocietyEconomy.ClimateAndTimeline);
            Assert(!climateEnabled.Contains("inactive — Pollution disabled", StringComparison.Ordinal),
                $"Active pollution must not emit disabled climate note:\n{climateEnabled}");

            view.LateSocietyEconomy.ClimateAndTimeline.IsPollutionDisabled = null;
            string climateUnknown = LateSocietyEconomyPanels.FormatClimateAndTimeline(view, view.LateSocietyEconomy.ClimateAndTimeline);
            Assert(climateUnknown.Contains("Disabled=`unknown`", StringComparison.Ordinal) &&
                   !climateUnknown.Contains("inactive — Pollution disabled", StringComparison.Ordinal),
                $"Unobserved IsPollutionDisabled=null must stay unknown without emitting disabled note:\n{climateUnknown}");

            // Active pollution in economy panel does not emit disabled/inert banner.
            view.Economy.PollutionEnabled = true;
            view.LateSocietyEconomy.ClimateAndTimeline.IsPollutionDisabled = false;
            string econEnabled = EnginePanelInspector.InspectPanel(view, "economy", null);
            Assert(!econEnabled.Contains("Pollution Disabled in this match", StringComparison.Ordinal) &&
                   !econEnabled.Contains("inert counter", StringComparison.Ordinal),
                $"Enabled pollution in economy panel must not emit disabled banner:\n{econEnabled}");
        });

        runTest("DeepR15C-3: Project bonuses preserve zeros, unknowns and exact family counters without name rules", () =>
        {
            var view = BuildBaseView();
            view.WondersAndProjects.NationalProjects = new List<NationalProjectDto>
            {
                new()
                {
                    Guid = 7701UL,
                    Family = "NationalProjectFamily_SatelliteLaunch",
                    EmpireIndex = 1,
                    Level = 3,
                    IterationCount = 3,
                    IsOwnEmpire = true
                },
                new()
                {
                    Guid = 7702UL,
                    Family = "NationalProject_Forest",
                    EmpireIndex = 1,
                    Level = 0,
                    IterationCount = 0,
                    IsOwnEmpire = true
                }
            };

            var bonuses = new List<NationalProjectBonusDto>
            {
                // A family iteration count and zero successful iterations are compatible.
                new()
                {
                    ProjectGuid = 7701UL,
                    DefinitionName = "Extension_NationalProject_SatelliteLaunch_Level3",
                    NationalProjectFamily = "NationalProjectFamily_SatelliteLaunch",
                    SuccessfulIterations = 0,
                    SuccessfulIterationsExact = 0m,
                    BonusMoneyNetExact = 0m,
                    BonusScienceNetExact = 0m
                },
                // A genuine zero history counter must survive.
                new()
                {
                    ProjectGuid = 7702UL,
                    DefinitionName = "NationalProject_Forest_Level1",
                    NationalProjectFamily = "NationalProject_Forest",
                    SuccessfulIterations = 0,
                    SuccessfulIterationsExact = 0m,
                    BonusMoneyNetExact = 0m,
                    BonusScienceNetExact = 0m
                },
                // Names alone give no evidence about the meaning of a zero.
                new()
                {
                    ProjectGuid = 7703UL,
                    DefinitionName = "NationalProject_MarsColony",
                    NationalProjectFamily = "SpaceProgram",
                    SuccessfulIterations = 0,
                    SuccessfulIterationsExact = 0m,
                    BonusMoneyNetExact = 0m,
                    BonusScienceNetExact = 0m
                },
                // Unknown (null) counters on non-SpaceLaunch -> MUST NOT conflate null with 0.
                new()
                {
                    ProjectGuid = 7704UL,
                    DefinitionName = "NationalProject_NuclearProgram",
                    NationalProjectFamily = "NationalProjectFamily_Nuclear",
                    SuccessfulIterations = null,
                    SuccessfulIterationsExact = null,
                    BonusMoneyNetExact = 0m,
                    BonusScienceNetExact = 0m
                }
            };

            string rendered = LateSocietyEconomyPanels.FormatNationalProjectBonuses(view, bonuses);
            string[] rows = rendered.Split('\n');
            string satRow = rows.Single(r => r.Contains("projectGuid=7701", StringComparison.Ordinal));
            string wipRow = rows.Single(r => r.Contains("projectGuid=7702", StringComparison.Ordinal));
            string spaceRow = rows.Single(r => r.Contains("projectGuid=7703", StringComparison.Ordinal));
            string nullRow = rows.Single(r => r.Contains("projectGuid=7704", StringComparison.Ordinal));

            Assert(satRow.Contains("FamilyIterations=3") && satRow.Contains("SuccessfulIterations=`0`") &&
                wipRow.Contains("FamilyIterations=0") && !spaceRow.Contains("FamilyIterations=") &&
                !nullRow.Contains("SuccessfulIterations=`0`") && !rendered.Contains("Effect_EmpireBonus_"),
                "The renderer conflated two counters or invented an effect from a project name.");
            string Independent()=>LateSocietyEconomyPanels.FormatNationalProjectBonuses(view,[bonuses[0]]);
            view.WondersAndProjects.NationalProjects[0].EmpireIndex=2;
            Assert(!Independent().Contains("FamilyIterations="),"A foreign history reached the bonus row.");
            view.WondersAndProjects.NationalProjects[0].EmpireIndex=1;
            view.WondersAndProjects.NationalProjects[0].Guid=7777;
            Assert(!Independent().Contains("FamilyIterations="),"A different project shared the same family.");
            view.WondersAndProjects.NationalProjects.Clear();
            Assert(!Independent().Contains("FamilyIterations=") && !Independent().Contains("MajorEmpire"),
                "Missing project history was guessed.");
        });

        runTest("DeepR15C-4: CurrentRulesPanel speed_endgame reconciles overridden PollutionDefinition and contradicting lobby GameOption_* rows while keeping active options untagged", () =>
        {
            var view = BuildBaseView();
            view.Diplomacy.ExpansionActive = false;
            var rules = BuildBaseRules();
            rules.VisibleSessionOptions = new Dictionary<string, string>
            {
                ["GameOption_GameSpeed"] = "GameSpeed_Fast",
                ["GameOption_Pollution"] = "Default",
                ["GameOption_PollutionEnabled"] = "False",
                ["GameOption_EndGameConditionsActivation"] = "",
                ["GameOption_InternationalEnabled"] = "True"
            };

            string panel = CurrentRulesPanel.Format(view, rules, null, "speed_endgame");
            Assert(panel.Contains("PollutionDefinition: PollutionDefinition_Fast (overridden -> PollutionDefinition_Disabled)", StringComparison.Ordinal) &&
                   panel.Contains("- GameOption_Pollution = Default [inactive — overridden by GameOption_PollutionEnabled=False]", StringComparison.Ordinal) &&
                   panel.Contains("- GameOption_PollutionEnabled = False", StringComparison.Ordinal) &&
                   !panel.Contains("GameOption_PollutionEnabled = False [inactive", StringComparison.Ordinal) &&
                   panel.Contains("- GameOption_EndGameConditionsActivation = (preset defaults — see active ActivationSwitches above)", StringComparison.Ordinal) &&
                   panel.Contains("- GameOption_InternationalEnabled = True [inactive — Together We Rule DLC not enabled in this match]", StringComparison.Ordinal),
                $"speed_endgame must reconcile PollutionDefinition and contradicting lobby GameOption_* rows:\n{panel}");

            // Already PollutionDefinition_Disabled must not duplicate (overridden -> ...).
            rules.GameSpeed!.PollutionDefinitionName = "PollutionDefinition_Disabled";
            string alreadyDisabled = CurrentRulesPanel.Format(view, rules, null, "speed_endgame");
            Assert(alreadyDisabled.Contains("PollutionDefinition: PollutionDefinition_Disabled", StringComparison.Ordinal) &&
                   !alreadyDisabled.Contains("PollutionDefinition_Disabled (overridden", StringComparison.Ordinal),
                $"PollutionDefinition_Disabled must not append redundant override tag:\n{alreadyDisabled}");

            // Active controls: when pollution enabled, TWR active, and EndGameConditionsActivation populated -> zero override/inactive tags.
            rules.GameSpeed.PollutionDefinitionName = "PollutionDefinition_Fast";
            rules.PollutionAndClimate!.IsPollutionDisabled = false;
            rules.VisibleSessionOptions["GameOption_EndGameConditionsActivation"] = "CustomConditionA";
            view.Diplomacy.ExpansionActive = true;
            string activePanel = CurrentRulesPanel.Format(view, rules, null, "speed_endgame");
            Assert(activePanel.Contains("PollutionDefinition: PollutionDefinition_Fast", StringComparison.Ordinal) &&
                   !activePanel.Contains("(overridden -> PollutionDefinition_Disabled)", StringComparison.Ordinal) &&
                   activePanel.Contains("- GameOption_Pollution = Default", StringComparison.Ordinal) &&
                   !activePanel.Contains("[inactive — overridden by GameOption_PollutionEnabled=False]", StringComparison.Ordinal) &&
                   activePanel.Contains("- GameOption_EndGameConditionsActivation = CustomConditionA", StringComparison.Ordinal) &&
                   !activePanel.Contains("preset defaults", StringComparison.Ordinal) &&
                   activePanel.Contains("- GameOption_InternationalEnabled = True", StringComparison.Ordinal) &&
                   !activePanel.Contains("[inactive — Together We Rule DLC not enabled in this match]", StringComparison.Ordinal),
                $"Enabled/active rules must remain completely untagged:\n{activePanel}");

            // Unobserved ExpansionActive=null and GameOption_InternationalEnabled=False must also stay untagged.
            view.Diplomacy.ExpansionActive = null;
            Assert(CurrentRulesPanel.FormatSessionOptionReconciliationNote(view, rules, "GameOption_InternationalEnabled", "True") == string.Empty,
                "ExpansionActive=null must never fabricate Together We Rule inactive tag.");
            view.Diplomacy.ExpansionActive = false;
            Assert(CurrentRulesPanel.FormatSessionOptionReconciliationNote(view, rules, "GameOption_InternationalEnabled", "False") == string.Empty,
                "GameOption_InternationalEnabled=False must not emit contradiction tag.");
        });

        runTest("DeepR15C-5: Strict Round 15C file line caps (EconomyAndTradePanels<=980, LateSocietyEconomyPanels<=600, CurrentRulesPanel.Sections<=890, CurrentRulesPanel<=900), helper placement, and zero LocalEmpire/EffectMapper", () =>
        {
            string root = FindRepoRoot();
            var owned = new (string RelPath, int MaxLines, bool CheckCliHygiene)[]
            {
                ("src/HumankindArena.CliHost/Panels/EconomyAndTradePanels.cs", 980, true),
                ("src/HumankindArena.CliHost/Panels/LateSocietyEconomyPanels.cs", 600, true),
                ("src/HumankindArena.CliHost/Panels/LateSocietyEconomyPanels.Helpers.cs", 200, true),
                ("src/HumankindArena.CliHost/Panels/CurrentRulesPanel.cs", 900, true),
                ("src/HumankindArena.CliHost/Panels/CurrentRulesPanel.Sections.cs", 890, true),
                ("src/HumankindArena.Orchestrator/Tests/DeepRound15CEconomyReconciliationRulesAndClimateTests.cs", 980, false)
            };

            foreach (var (relPath, maxLines, checkCliHygiene) in owned)
            {
                string full = Path.Combine(root, relPath.Replace('/', Path.DirectorySeparatorChar));
                Assert(File.Exists(full), $"Missing Round 15C owned file: {relPath}");
                string[] lines = File.ReadAllLines(full);
                Assert(lines.Length > 0 && lines.Length <= maxLines,
                    $"Round 15C file {relPath} has {lines.Length} lines (strict limit <= {maxLines}).");
                if (checkCliHygiene)
                {
                    string raw = string.Join("\n", lines);
                    Assert(!raw.Contains("LocalEmpire", StringComparison.OrdinalIgnoreCase) &&
                           !raw.Contains("EffectMapper", StringComparison.OrdinalIgnoreCase),
                        $"Round 15C CliHost file {relPath} must contain zero LocalEmpire or EffectMapper references.");
                }
            }

            string rulesMain = File.ReadAllText(Path.Combine(root, "src", "HumankindArena.CliHost", "Panels", "CurrentRulesPanel.cs"));
            string rulesSec = File.ReadAllText(Path.Combine(root, "src", "HumankindArena.CliHost", "Panels", "CurrentRulesPanel.Sections.cs"));
            Assert(rulesMain.Contains("FormatSessionOptionReconciliationNote(", StringComparison.Ordinal) &&
                   rulesMain.Contains("FormatGameSpeedPollutionDefinition(", StringComparison.Ordinal) &&
                   !rulesSec.Contains("string FormatSessionOptionReconciliationNote(", StringComparison.Ordinal) &&
                   !rulesSec.Contains("string FormatGameSpeedPollutionDefinition(", StringComparison.Ordinal),
                "Session option and PollutionDefinition reconciliation helpers must reside in CurrentRulesPanel.cs (not CurrentRulesPanel.Sections.cs).");
        });
    }
}
