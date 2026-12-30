using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    public static void RunDeepRound06CTests(Action<string, Action> run)
    {
        run("DeepR6C-1: notifications panel deduplicates spam with ×N, humanizes StatusCategory & FoW-safe empire/territory IDs, suppresses false unavailable suffix, emits one header timing note, and elevates DiplomaticStateChanged to High priority", () =>
        {
            var v = BuildBaseEra1View();
            v.Meta.EmpireIndex = 0;
            v.Meta.EmpireName = "Zhou";
            v.Meta.Turn = 356;
            v.Meta.WorldWidth = 76;
            v.Meta.BridgeVersion = "0.6.17";
            v.Meta.NumberOfMajorEmpires = 6;
            v.Meta.KnownFameStandings = new List<FameStandingDto>
            {
                new() { EmpireIndex = 0, IsSelf = true, EmpireName = "Zhou" },
                new() { EmpireIndex = 3, IsSelf = false, EmpireName = "Soviets", CurrentFactionName = "Civilization_Era6_Soviets" }
            };
            v.Diplomacy.MajorRelations = new List<MajorDiplomaticRelationDto>
            {
                new()
                {
                    OtherEmpireIndex = 3,
                    OtherEmpireName = "Soviets",
                    OtherFactionName = "Civilization_Era6_Soviets",
                    OtherIsAlive = true,
                    IsFullyKnown = true,
                    DiplomaticState = "War",
                    IsAtWar = true
                }
            };
            v.Settlements = new List<SettlementCompleteState>
            {
                new()
                {
                    SettlementGuid = 791UL,
                    Name = "Hàojīng",
                    Status = "City",
                    MainTerritoryIndex = 34,
                    AttachedTerritoryIndices = new List<int> { 34 },
                    Column = 10,
                    Row = 5
                }
            };
            v.Map.ExploredTerritories = new List<TerritoryCompleteState>
            {
                new()
                {
                    TerritoryIndex = 34,
                    Name = "Wèi",
                    OwnerEmpireIndex = 0,
                    SettlementGuid = 791UL,
                    SettlementName = "Hàojīng"
                }
            };

            TurnNotificationDto MakeCancelNotice(int id) => new()
            {
                NotificationId = id,
                ViewerEmpireIndex = 0,
                ObservedAtTurn = 356,
                FirstSeenTurn = 356,
                IsNewThisTurn = true,
                Turn = null,
                Category = "StatusCategoryCanceled",
                Priority = "Low",
                Status = "Unread",
                PayloadComplete = false,
                Fields = new Dictionary<string, string>
                {
                    ["CancelledStatusCategoryDefinitionName"] = "StatusCategory_City_RepeatableCulture",
                    ["AllEntitiesLocalizedType"] = ""
                },
                Payload = new Dictionary<string, object>
                {
                    ["CancelledStatusCategoryDefinitionName"] = "StatusCategory_City_RepeatableCulture",
                    ["AllEntitiesLocalizedType"] = "",
                    ["Entities"] = new[]
                    {
                        new { EntityGuid = 791UL, EntityName = "Hàojīng", TileIndex = 152 }
                    }
                }
            };

            var diploWar = new TurnNotificationDto
            {
                NotificationId = 101,
                ViewerEmpireIndex = 0,
                ObservedAtTurn = 356,
                FirstSeenTurn = 356,
                IsNewThisTurn = true,
                Turn = null,
                Category = "DiplomaticStateChanged",
                Priority = "Low",
                Status = "Unread",
                PayloadComplete = true,
                Fields = new Dictionary<string, string>
                {
                    ["OtherEmpireIndex"] = "3",
                    ["PreviousState"] = "Peace",
                    ["CurrentState"] = "War"
                },
                Payload = new Dictionary<string, object>
                {
                    ["OtherEmpireIndex"] = 3,
                    ["PreviousState"] = "Peace",
                    ["CurrentState"] = "War"
                }
            };

            var unmetDiplo = new TurnNotificationDto
            {
                NotificationId = 102,
                ViewerEmpireIndex = 0,
                ObservedAtTurn = 356,
                FirstSeenTurn = 356,
                IsNewThisTurn = true,
                Turn = null,
                Category = "DiplomaticStateChanged",
                Priority = "Low",
                Status = "Unread",
                PayloadComplete = true,
                Fields = new Dictionary<string, string>
                {
                    ["OtherEmpireIndex"] = "5",
                    ["PreviousState"] = "Peace",
                    ["CurrentState"] = "Alliance"
                },
                Payload = new Dictionary<string, object>
                {
                    ["OtherEmpireIndex"] = 5,
                    ["PreviousState"] = "Peace",
                    ["CurrentState"] = "Alliance"
                }
            };

            var terrExplored = new TurnNotificationDto
            {
                NotificationId = 103,
                ViewerEmpireIndex = 0,
                ObservedAtTurn = 356,
                FirstSeenTurn = 356,
                IsNewThisTurn = true,
                Turn = null,
                Category = "CultureConversionStarted",
                Priority = "Low",
                Status = "Unread",
                PayloadComplete = false,
                Fields = new Dictionary<string, string>
                {
                    ["TerritoryIndex"] = "34",
                    ["NumberOfTurnBeforeConversion"] = "4"
                },
                Payload = new Dictionary<string, object>
                {
                    ["TerritoryIndex"] = 34,
                    ["NumberOfTurnBeforeConversion"] = 4
                }
            };

            var terrUnexplored = new TurnNotificationDto
            {
                NotificationId = 104,
                ViewerEmpireIndex = 0,
                ObservedAtTurn = 356,
                FirstSeenTurn = 356,
                IsNewThisTurn = true,
                Turn = null,
                Category = "CultureConversionStarted",
                Priority = "Low",
                Status = "Unread",
                PayloadComplete = false,
                Fields = new Dictionary<string, string>
                {
                    ["TerritoryIndex"] = "99",
                    ["NumberOfTurnBeforeConversion"] = "6"
                },
                Payload = new Dictionary<string, object>
                {
                    ["TerritoryIndex"] = 99,
                    ["NumberOfTurnBeforeConversion"] = 6
                }
            };

            var opaqueNotice = new TurnNotificationDto
            {
                NotificationId = 105,
                ViewerEmpireIndex = 0,
                ObservedAtTurn = 356,
                FirstSeenTurn = 356,
                IsNewThisTurn = true,
                Turn = null,
                Category = "OpaqueEngineNotice",
                Priority = "Low",
                Status = "Unread",
                PayloadComplete = false
            };

            var distinctTurnNotice = new TurnNotificationDto
            {
                NotificationId = 106,
                ViewerEmpireIndex = 0,
                ObservedAtTurn = 356,
                FirstSeenTurn = 354,
                IsNewThisTurn = false,
                Turn = 352,
                Category = "NarrativeEvent",
                Priority = "Medium",
                Status = "Read",
                PayloadComplete = true,
                Fields = new Dictionary<string, string>
                {
                    ["NarrativeEventDefinitionName"] = "NarrativeEvent_Demo"
                }
            };

            // Intentionally put DiplomaticStateChanged BEFORE the two StatusCategoryCanceled notices so raw
            // Reverse() order would bury War underneath ceremonies unless priority elevation sorts it first.
            v.EventsAndNotifications.NotificationCount = 8;
            v.EventsAndNotifications.NotificationsTruncated = false;
            v.EventsAndNotifications.RecentNotifications = new List<TurnNotificationDto>
            {
                distinctTurnNotice,
                opaqueNotice,
                diploWar,
                unmetDiplo,
                terrExplored,
                terrUnexplored,
                MakeCancelNotice(201),
                MakeCancelNotice(202)
            };

            string panel = EnginePanelInspector.InspectPanel(v, "notifications", null);

            // (a) Duplicate identical StatusCategoryCanceled collapsed into 1 row with (×2)
            Assert(panel.Contains("(×2)", StringComparison.Ordinal) &&
                   CountOccurrences(panel, "EntityName=Hàojīng") == 1,
                $"Duplicate StatusCategoryCanceled rows must deduplicate into one row with (×2):\n{panel}");

            // (b) Raw keys & numeric IDs humanized cleanly + strictly FoW-safe
            Assert(!panel.Contains("StatusCategory_City_RepeatableCulture", StringComparison.Ordinal) &&
                   panel.Contains("OtherEmpire=E3 Soviets", StringComparison.Ordinal) &&
                   !panel.Contains("OtherEmpireIndex=3", StringComparison.Ordinal) &&
                   panel.Contains("OtherEmpire=Unknown Empire", StringComparison.Ordinal) &&
                   panel.Contains("Territory=Terr#34 (Wèi, city Hàojīng, E0 Zhou (You))", StringComparison.Ordinal) &&
                   panel.Contains("TerritoryIndex=99", StringComparison.Ordinal),
                $"Raw StatusCategory / OtherEmpireIndex / TerritoryIndex enrichment or FoW safety failed:\n{panel}");

            // (c) False "Some details are unavailable." suppressed on populated rows, kept ONLY on genuinely opaque row
            Assert(CountOccurrences(panel, "Some details are unavailable.") == 1,
                $"Only genuinely opaque/dropped payload should emit 'Some details are unavailable.' (got {CountOccurrences(panel, "Some details are unavailable.")}):\n{panel}");

            // (d) Single header timing note; zero repetitive per-row "Observed T356, event turn unknown, first seen T356."; distinct event turn still annotated
            Assert(CountOccurrences(panel, "Timing note: Observed T356;") == 1 &&
                   panel.Contains("event turn unknown", StringComparison.Ordinal) &&
                   !panel.Contains("Observed T356, event turn unknown, first seen T356.", StringComparison.Ordinal) &&
                   panel.Contains("[event turn 352, first seen T354, observed T356]", StringComparison.Ordinal),
                $"Notification timing header / per-row distinct turn annotation mismatch:\n{panel}");

            // (e) DiplomaticStateChanged elevated to High and sorted ABOVE StatusCategoryCanceled on the same turn
            int idxWar = panel.IndexOf("DiplomacyAndWorldNews / DiplomaticStateChanged | High |", StringComparison.Ordinal);
            int idxCancel = panel.IndexOf("Other / StatusCategoryCanceled | Low |", StringComparison.Ordinal);
            Assert(idxWar >= 0 && idxCancel > idxWar,
                $"DiplomaticStateChanged must be elevated to High and sorted above Low StatusCategoryCanceled on T356 (idxWar={idxWar}, idxCancel={idxCancel}):\n{panel}");
        });

        run("DeepR6C-2: religion panel resolves ReligionName08 affinity and ALL AdoptedTenets localized names, strips Tag_ prefixes, and never truncates tenet effects mid-token", () =>
        {
            var v = BuildBaseEra1View();
            v.Meta.Turn = 356;
            v.Meta.BridgeVersion = "0.6.17";
            v.Religion = new ReligionCompleteState
            {
                StateReligionIndex = 1,
                StateReligionName = "Buddhism",
                StateReligionAffinity = "ReligionName08",
                CurrentTierIndex = 2,
                StateReligionHolySiteCap = 4,
                KnownReligions = new List<ReligionSummaryDto>
                {
                    new()
                    {
                        ReligionIndex = 1,
                        Name = "Buddhism",
                        LeaderEmpireIndex = 0,
                        Tier = 2,
                        FollowersCount = 120,
                        HolySitesCount = 3,
                        AdoptedTenetNames = new List<string>
                        {
                            "ReligionTenet_Tier0_Tenet01",
                            "ReligionTenet_Tier1_Tenet03",
                            "ReligionTenet_Tier2_Tenet01",
                            "ReligionTenet_Tier2_CustomTest"
                        }
                    }
                },
                Tenets = new List<TenetDto>
                {
                    new() { DefinitionName = "ReligionTenet_Tier0_Tenet01", LocalizedName = "Polytheism", TierIndex = 0, OwnerReligionIndex = 1, IsAvailable = false },
                    new() { DefinitionName = "ReligionTenet_Tier1_Tenet03", LocalizedName = "Seek Wisdom", TierIndex = 1, OwnerReligionIndex = 1, IsAvailable = false },
                    new() { DefinitionName = "ReligionTenet_Tier2_Tenet01", LocalizedName = "Give Alms", TierIndex = 2, OwnerReligionIndex = 1, IsAvailable = false },
                    new() { DefinitionName = "ReligionTenet_Tier2_CustomTest", LocalizedName = "Feed the Poor", TierIndex = 2, OwnerReligionIndex = 1, IsAvailable = false }
                }
            };

            string panel = EnginePanelInspector.InspectPanel(v, "religion", null);
            Assert(!panel.Contains("Current religion affinity `ReligionName08`", StringComparison.Ordinal) &&
                   panel.Contains("Current religion affinity `", StringComparison.Ordinal) &&
                   panel.Contains("AdoptedTenets=[Polytheism (`ReligionTenet_Tier0_Tenet01`), ", StringComparison.Ordinal) &&
                   panel.Contains("(`ReligionTenet_Tier1_Tenet03`)", StringComparison.Ordinal) &&
                   !panel.Contains(", `ReligionTenet_Tier1_Tenet03`", StringComparison.Ordinal) &&
                   panel.Contains("(`ReligionTenet_Tier2_Tenet01`)", StringComparison.Ordinal) &&
                   !panel.Contains(", `ReligionTenet_Tier2_Tenet01`", StringComparison.Ordinal) &&
                   panel.Contains("Feed the Poor (`ReligionTenet_Tier2_CustomTest`)", StringComparison.Ordinal),
                $"Religion panel must resolve ReligionName08 affinity and localized names for Tier 0/1/2 AdoptedTenets:\n{panel}");

            // When religion name is only a placeholder ("Religion 1"), raw ReligionName08 still falls back cleanly without dumping raw key
            v.Religion.StateReligionName = "Religion 1";
            v.Religion.KnownReligions[0].Name = "Religion 1";
            string fallbackPanel = EnginePanelInspector.InspectPanel(v, "religion", null);
            Assert(!fallbackPanel.Contains("Current religion affinity `ReligionName08`", StringComparison.Ordinal),
                $"Placeholder religion must not emit raw `ReligionName08` affinity key:\n{fallbackPanel}");

            // Non-raw custom affinity stays intact
            v.Religion.StateReligionAffinity = "CurrentFaith";
            Assert(EnginePanelInspector.InspectPanel(v, "religion", null).Contains("Current religion affinity `CurrentFaith`", StringComparison.Ordinal),
                "Clean non-raw affinity names must be preserved verbatim.");

            // Tenet effect cleanup: Tag_ stripped, lore parenthetical stripped, mechanical parens kept, zero mid-token truncation
            string rawEffect = "+2 Faith on Holy Site (Tag_Diocese_StateReligion); +1 Influence per adjacent District (Tag_Diocese) (A venerable ancient tradition passed down across generations.)";
            string? cleanedFull = EnginePanelInspector.FormatCleanTenetDescription(rawEffect, 360);
            Assert(cleanedFull != null &&
                   !cleanedFull.Contains("Tag_", StringComparison.Ordinal) &&
                   cleanedFull.Contains("(Diocese State Religion)", StringComparison.Ordinal) &&
                   cleanedFull.Contains("(Diocese)", StringComparison.Ordinal) &&
                   !cleanedFull.Contains("venerable ancient tradition", StringComparison.Ordinal),
                $"Clean tenet description must strip Tag_ and flavor lore while preserving full mechanical conditions. Got: `{cleanedFull}`");

            // Even under tight truncation, never slice mid-word or leave an unclosed parenthesis like "(Dioc…"
            string longEffect = "+3 Faith on each Holy Site (Tag_Diocese_StateReligion); +2 Science on each Research Quarter (Tag_Diocese_StateReligion); +1 Stability on each Makers Quarter (Tag_Diocese)";
            string? truncated = EnginePanelInspector.FormatCleanTenetDescription(longEffect, 72);
            Assert(truncated != null &&
                   !truncated.Contains("Tag_", StringComparison.Ordinal) &&
                   !truncated.Contains("(Dioce…", StringComparison.Ordinal) &&
                   truncated.Count(c => c == '(') == truncated.Count(c => c == ')'),
                $"Truncated tenet description must never slice mid-token or leave unclosed parens. Got: `{truncated}`");
        });

        run("DeepR6C-3: cultures panel formats 3/3 (MAX; Score=...) unambiguously and renders exact use_affinity usage guidance per orientation", () =>
        {
            var v = BuildBaseEra1View();
            v.Meta.Turn = 356;
            v.EraAndCulture.CurrentEraIndex = 6;
            v.EraAndCulture.CurrentFactionName = "Civilization_Era6_Brazilians";
            v.EraAndCulture.CurrentFactionLocalizedName = "Brazilians";
            v.EraAndCulture.AffinityOrientation = "Agrarian";
            v.EraAndCulture.EraStarsEarned = 14;
            v.EraAndCulture.EraStarsRequired = 0;
            v.EraAndCulture.EraStars = new List<EraStarDto>
            {
                new() { DefinitionName = "Fame_EraStar_Era6_Merchant", LocalizedName = "Merchant Star", Orientation = "Merchant", UnlockedLevel = 3, MaxLevel = 3, CurrentScore = 1238064, NextThreshold = 85484, FameReward = 0 },
                new() { DefinitionName = "Fame_EraStar_Era6_Agrarian", LocalizedName = "Agrarian Star", Orientation = "Agrarian", UnlockedLevel = 0, MaxLevel = 3, CurrentScore = 50, NextThreshold = 85484, FameReward = 150 },
                new() { DefinitionName = "Fame_EraStar_Era6_Builder", LocalizedName = "Builder Star", Orientation = "Builder", UnlockedLevel = 1, MaxLevel = 3, IsLocked = true, CurrentScore = 42, NextThreshold = 60, FameReward = 200 }
            };

            string agrarianPanel = EnginePanelInspector.InspectPanel(v, "cultures", null);
            Assert(agrarianPanel.Contains("Merchant 3/3 (MAX; Score=1238064)", StringComparison.Ordinal) &&
                   !agrarianPanel.Contains("3/3(MAX:", StringComparison.Ordinal) &&
                   agrarianPanel.Contains("Builder 1/3 (LOCKED; Score=42)", StringComparison.Ordinal) &&
                   agrarianPanel.Contains("use_affinity(ability=\"agrarian_steal_pop\", cityId=<own cityId>)", StringComparison.Ordinal) &&
                   agrarianPanel.Contains("not `diplomacy/ability_fx`", StringComparison.Ordinal),
                $"Cultures panel must format MAX/LOCKED scores cleanly and emit exact Agrarian use_affinity guidance:\n{agrarianPanel}");

            v.EraAndCulture.AffinityOrientation = "Aesthete";
            string aesthetePanel = EnginePanelInspector.InspectPanel(v, "cultures", "stars");
            Assert(aesthetePanel.Contains("use_affinity(ability=\"aesthete_culture_bomb\", territoryId=<own integer territoryId>)", StringComparison.Ordinal),
                $"Aesthete cultures panel must guide territoryId parameter:\n{aesthetePanel}");

            v.EraAndCulture.AffinityOrientation = "Expansionist";
            string expPanel = EnginePanelInspector.InspectPanel(v, "cultures", "stars");
            Assert(expPanel.Contains("use_affinity(ability=\"expansionist_annex\", armyId=<own armyId on foreign Outpost/AdminCenter>)", StringComparison.Ordinal),
                $"Expansionist cultures panel must guide armyId parameter:\n{expPanel}");

            v.EraAndCulture.AffinityOrientation = "Merchant";
            string merchPanel = EnginePanelInspector.InspectPanel(v, "cultures", "stars");
            Assert(merchPanel.Contains("use_affinity(ability=\"merchant_power_investor\", x=<int>, y=<int>)", StringComparison.Ordinal) &&
                   merchPanel.Contains("targetId=\"investments\"", StringComparison.Ordinal),
                $"Merchant cultures panel must guide x,y and investments preview:\n{merchPanel}");
        });

        run("DeepR6C-4: rules/eras_stars shows ONLY the active GameDifficulty row with inactive-preset omission note, falling back cleanly when active difficulty is unknown", () =>
        {
            var v = BuildBaseEra1View();
            v.Meta.GameId = "game-r6c-diff";
            var rules = BuildSampleMatchRules("game-r6c-diff");
            rules.VisibleSessionOptions = new Dictionary<string, string> { ["GameOption_GameDifficulty"] = "GameDifficulty_Nation" };
            rules.TimelineAndEras!.GameDifficulties = new List<GameDifficultyRuleDto>
            {
                new() { DefinitionName = "GameDifficulty_Hamlet", GameDifficulty = "Hamlet", GameDifficultyType = "Easy", HumanDescriptorNames = new() { "Effect_EmpireBonus_GameDifficulty_Hamlet" } },
                new() { DefinitionName = "GameDifficulty_Town", GameDifficulty = "Town", GameDifficultyType = "Easy", HumanDescriptorNames = new() { "Effect_EmpireBonus_GameDifficulty_Town" } },
                new() { DefinitionName = "GameDifficulty_Metropolis", GameDifficulty = "Metropolis", GameDifficultyType = "Normal", HumanDescriptorNames = new() { "Effect_EmpireBonus_GameDifficulty_Metropolis" } },
                new() { DefinitionName = "GameDifficulty_Nation", GameDifficulty = "Nation", GameDifficultyType = "Normal", AiDescriptorNames = new() { "Effect_EmpireBonus_GameDifficulty_Nation" } },
                new() { DefinitionName = "GameDifficulty_Empire", GameDifficulty = "Empire", GameDifficultyType = "Hard", AiDescriptorNames = new() { "Effect_EmpireBonus_GameDifficulty_Empire" } },
                new() { DefinitionName = "GameDifficulty_Civilization", GameDifficulty = "Civilization", GameDifficultyType = "Hard", AiDescriptorNames = new() { "Effect_EmpireBonus_GameDifficulty_Civilization" } },
                new() { DefinitionName = "GameDifficulty_Humankind", GameDifficulty = "Humankind", GameDifficultyType = "Hard", AiDescriptorNames = new() { "Effect_EmpireBonus_GameDifficulty_Humankind" } }
            };

            string nationPanel = CurrentRulesPanel.Format(v, rules, null, "era_stars");
            Assert(nationPanel.Contains("GameDifficulty_Nation (Nation, Normal)", StringComparison.Ordinal) &&
                   nationPanel.Contains("(6 inactive difficulty presets omitted; active match difficulty: Nation)", StringComparison.Ordinal) &&
                   !nationPanel.Contains("GameDifficulty_Hamlet", StringComparison.Ordinal) &&
                   !nationPanel.Contains("GameDifficulty_Humankind", StringComparison.Ordinal),
                $"eras_stars must show ONLY active Nation difficulty and note 6 omitted presets:\n{nationPanel}");

            // Fallback to view.Meta.Difficulty when VisibleSessionOptions lacks difficulty key
            rules.VisibleSessionOptions.Clear();
            v.Meta.Difficulty = "Empire";
            string empirePanel = CurrentRulesPanel.Format(v, rules, null, "eras_stars");
            Assert(empirePanel.Contains("GameDifficulty_Empire (Empire, Hard)", StringComparison.Ordinal) &&
                   empirePanel.Contains("(6 inactive difficulty presets omitted; active match difficulty: Empire)", StringComparison.Ordinal) &&
                   !empirePanel.Contains("GameDifficulty_Nation", StringComparison.Ordinal),
                $"eras_stars must resolve active difficulty from view.Meta.Difficulty when VisibleSessionOptions omits it:\n{empirePanel}");

            // Unknown active difficulty: fail-safe shows all presets without guessing a default
            v.Meta.Difficulty = string.Empty;
            string unknownPanel = CurrentRulesPanel.Format(v, rules, null, "eras_stars");
            Assert(unknownPanel.Contains("GameDifficulty_Hamlet", StringComparison.Ordinal) &&
                   unknownPanel.Contains("GameDifficulty_Humankind", StringComparison.Ordinal) &&
                   !unknownPanel.Contains("inactive difficulty preset", StringComparison.Ordinal),
                $"When active difficulty is unknown, eras_stars must preserve all presets without fabricating a default:\n{unknownPanel}");
        });

        run("DeepR6C-5: economy panel rolls up duplicate anonymous Settlement [Add] rows with ControlledCityYieldSum cross-reference and cites [Percent] modifier sum in UnitemizedDifference", () =>
        {
            var v = BuildBaseEra1View();
            v.Economy.MoneyNet = 1750f;
            v.Economy.UnitCollectionUpkeep = 50f;
            v.Economy.TradeUpkeep = 0f;
            v.Settlements = new List<SettlementCompleteState>
            {
                new() { SettlementGuid = 101UL, Name = "Alpha", Status = "City", Yields = new FimsDto { Money = 400f } },
                new() { SettlementGuid = 102UL, Name = "Beta", Status = "City", Yields = new FimsDto { Money = 500f } },
                new() { SettlementGuid = 103UL, Name = "Gamma", Status = "City", Yields = new FimsDto { Money = 300f } }
            };
            v.Economy.MoneyBreakdown = new List<PropertyBreakdownLineDto>
            {
                new() { Label = "Settlement", SourceType = "Settlement", Operation = "Add", Gain = 400f, GainExact = 400m },
                new() { Label = "Settlement", SourceType = "Settlement", Operation = "Add", Gain = 500f, GainExact = 500m },
                new() { Label = "Settlement", SourceType = "Settlement", Operation = "Add", Gain = 300f, GainExact = 300m },
                new() { Label = "Effect_ArtificialWonder_Era2_StatueOfZeus", Operation = "Percent", Gain = 535.139f, GainExact = 535.139m },
                new() { Label = "Effect_EmpireBonus_TradeMoney", Operation = "Percent", Gain = 64.861f, GainExact = 64.861m }
            };

            string econ = EnginePanelInspector.InspectPanel(v, "economy", null);
            Assert(econ.Contains("Settlement [Add] (x3 settlements, matches ControlledCityYieldSum): `+1200`", StringComparison.Ordinal) &&
                   !econ.Contains("Settlement [Add]: `+400`", StringComparison.Ordinal) &&
                   !econ.Contains("Settlement [Add]: `+500`", StringComparison.Ordinal) &&
                   econ.Contains("UnitemizedDifference=`+600.0/t` (net minus settlement modifiers plus recorded upkeeps; includes un-itemized [Percent] / empire-level scaling) [[Percent] modifier sum=`+600` across 2 modifier(s)]", StringComparison.Ordinal),
                $"Economy panel must roll up multiple anonymous Settlement [Add] rows and cite exact [Percent] sum:\n{econ}");

            // Diverging ControlledCityYieldSum + unknown [Percent] modifier preserved distinctly
            v.Settlements[2].Yields.Money = 450f;
            v.Economy.MoneyBreakdown.Add(new PropertyBreakdownLineDto { Label = "UnknownPercentBonus", Operation = "Percent", Gain = null, GainExact = null });
            v.Economy.MoneyBreakdown.Add(new PropertyBreakdownLineDto { Label = "Settlement", SourceType = "Settlement", Operation = "Add", Gain = null, GainExact = null });

            string diverged = EnginePanelInspector.InspectPanel(v, "economy", null);
            Assert(diverged.Contains("Settlement [Add] (x3 settlements; ControlledCityYieldSum=`+1350`): `+1200`", StringComparison.Ordinal) &&
                   diverged.Contains("Settlement [Add]: `unknown`", StringComparison.Ordinal),
                $"Diverged ControlledCityYieldSum and unknown Settlement [Add] must stay explicit:\n{diverged}");

            // Remove unknown Settlement [Add] so income is computable and verify unknown [Percent] modifier is tracked cleanly
            v.Economy.MoneyBreakdown.RemoveAt(v.Economy.MoneyBreakdown.Count - 1);
            string partialPct = EnginePanelInspector.InspectPanel(v, "economy", null);
            Assert(partialPct.Contains("[[Percent] modifier sum=`+600` across 3 modifier(s), +1 unknown]", StringComparison.Ordinal),
                $"Unknown [Percent] modifier must be annotated distinctly rather than coerced to 0:\n{partialPct}");
        });

        run("DeepR6C-6: Round 6C files stay strictly within line ceilings (CurrentRulesPanel.Sections<=900, all others<=980)", () =>
        {
            (string Path, int Cap)[] owned =
            {
                ("src/HumankindArena.CliHost/Panels/EmpireAndNotificationPanels.cs", 980),
                ("src/HumankindArena.CliHost/Panels/NotificationReadout.cs", 980),
                ("src/HumankindArena.CliHost/Panels/ReligionAndCivicsPanels.cs", 980),
                ("src/HumankindArena.CliHost/Panels/ProgressionAndSocietyPanels.cs", 980),
                ("src/HumankindArena.CliHost/Panels/Batch3SpawnAndCultureRendering.cs", 980),
                ("src/HumankindArena.CliHost/Panels/CurrentRulesPanel.Sections.cs", 900),
                ("src/HumankindArena.CliHost/Panels/EconomyAndTradePanels.cs", 980),
                ("src/HumankindArena.Orchestrator/Tests/DeepRound06CNotificationsAndRawKeysTests.cs", 980)
            };
            foreach (var (path, cap) in owned)
            {
                Assert(V065FileExists(path), $"Missing Round 6C file: {path}");
                int lines = V065LineCount(path);
                Assert(lines > 0 && lines <= cap, $"{path} has {lines} lines (cap {cap}).");
            }
        });
    }
}
