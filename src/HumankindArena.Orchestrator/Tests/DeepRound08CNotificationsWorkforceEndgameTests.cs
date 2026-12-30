using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    public static void RunDeepRound08CTests(Action<string, Action> run)
    {
        run("DeepR8C-1: Notification event-turn extraction uses only IL-verified native turn fields, preserves unknown turns, and obeys Bridge hygiene", () =>
        {
            string extRaw = V065Source("src/HumankindLLMBridge/TurnNotificationExtractor.cs");
            string payloadRaw = V065Source("src/HumankindLLMBridge/NotificationPayload.cs");
            string payloadCode = StripCSharpComments(payloadRaw);

            Assert(!extRaw.Contains("LocalEmpire", StringComparison.OrdinalIgnoreCase) &&
                   !extRaw.Contains("EffectMapper", StringComparison.Ordinal) &&
                   !payloadRaw.Contains("LocalEmpire", StringComparison.OrdinalIgnoreCase) &&
                   !payloadRaw.Contains("EffectMapper", StringComparison.Ordinal) &&
                   !payloadRaw.Contains("DefinitionInspector", StringComparison.Ordinal),
                "TurnNotificationExtractor.cs and NotificationPayload.cs must contain ZERO LocalEmpire, EffectMapper, or DefinitionInspector references.");

            Assert(payloadRaw.Contains("RecordEventTurn(n.TurnWhenLastTriggered,\"TurnWhenLastTriggered\")", StringComparison.Ordinal) &&
                   payloadCode.Contains("Civic(x.InternationalCivicVoteInfo,true)", StringComparison.Ordinal) &&
                   payloadCode.Contains("Civic(y.InternationalCivicVoteInfo,false)", StringComparison.Ordinal) &&
                   payloadCode.Contains("Crisis(z.InternationalCrisisVoteInfo,true)", StringComparison.Ordinal) &&
                   payloadCode.Contains("Crisis(w.InternationalCrisisVoteInfo,false)", StringComparison.Ordinal) &&
                   payloadCode.Contains("Consensus(a.InternationalIdeologicalConsensusInfo,false)", StringComparison.Ordinal) &&
                   payloadCode.Contains("Consensus(b.InternationalIdeologicalConsensusInfo,true)", StringComparison.Ordinal) &&
                   payloadRaw.Contains("RecordEventTurn(vote.TurnBegin,\"TurnBegin\")", StringComparison.Ordinal) &&
                   payloadRaw.Contains("RecordEventTurn(c.UnlockTurn,\"UnlockTurn\")", StringComparison.Ordinal) &&
                   payloadRaw.Contains("RecordEventTurn(deed.ViewerWinningTurn.Value,\"CompetitiveDeedWinningTurn\")", StringComparison.Ordinal),
                "NotificationPayload.cs must extract real engine event turns ONLY on IL-verified started/unlocked/triggered/won payloads and never on EndingSoon/Changed.");

            // Panel renders real event turn + TurnSource while keeping unknown turns explicitly unknown.
            var v = BuildBaseEra1View();
            v.Meta.EmpireIndex = 0;
            v.Meta.Turn = 356;
            v.Meta.BridgeVersion = "0.6.17";
            v.EventsAndNotifications.NotificationCount = 2;
            v.EventsAndNotifications.NotificationsTruncated = false;
            v.EventsAndNotifications.RecentNotifications = new List<TurnNotificationDto>
            {
                new()
                {
                    NotificationId = 501, ViewerEmpireIndex = 0, ObservedAtTurn = 356, FirstSeenTurn = 356, IsNewThisTurn = true,
                    Turn = 350, TurnSource = "TurnBegin",
                    Category = "InternationalCivicVoteStarted", Priority = "Medium", Status = "Unread", PayloadComplete = true,
                    Fields = new() { ["CivicName"] = "Civic_PressFreedom", ["TurnBegin"] = "350", ["TurnEnd"] = "355" }
                },
                new()
                {
                    NotificationId = 502, ViewerEmpireIndex = 0, ObservedAtTurn = 356, FirstSeenTurn = 356, IsNewThisTurn = true,
                    Turn = null, TurnSource = null,
                    Category = "TechnologyCompleted", Priority = "Low", Status = "Unread", PayloadComplete = true,
                    Fields = new() { ["TechnologyDefinitionName"] = "Technology_Era6_Fusion" }
                }
            };

            string panel = EnginePanelInspector.InspectPanel(v, "notifications", null);
            Assert(panel.Contains("[event turn 350 via TurnBegin]", StringComparison.Ordinal) &&
                   panel.Contains("event turn unknown", StringComparison.Ordinal) &&
                   !panel.Contains("Technology_Era6_Fusion] [event turn", StringComparison.Ordinal),
                $"Notifications panel must annotate real native event turn+source and keep turnless notices unannotated:\n{panel}");
        });

        run("DeepR8C-2: StatusCategoryCanceled clarifies Public Ceremony (Repeatable*) replacement/cancellation vs natural timer expiry and resolves own initiator", () =>
        {
            var v = BuildBaseEra1View();
            v.Meta.EmpireIndex = 0;
            v.Meta.EmpireName = "Zhou";
            v.Meta.Turn = 356;
            v.Meta.BridgeVersion = "0.6.17";
            v.Settlements = new List<SettlementCompleteState>
            {
                new()
                {
                    SettlementGuid = 791UL, Name = "Hàojīng", Status = "City", MainTerritoryIndex = 34, Column = 10, Row = 5,
                    ActiveStatuses = new List<ActiveStatusDto>
                    {
                        new()
                        {
                            DefinitionName = "Status_City_RepeatableCulture",
                            LocalizedName = "Cultural Festival",
                            CategoryName = "StatusCategory_City_RepeatableCulture",
                            RemainingTurns = 4,
                            InitialDuration = 5,
                            TurnWhenApplied = 355,
                            State = "Active"
                        }
                    }
                },
                new()
                {
                    SettlementGuid = 818UL, Name = "Assur", Status = "City", MainTerritoryIndex = 12, Column = 21, Row = 19,
                    ActiveStatuses = new List<ActiveStatusDto>()
                }
            };

            var activeReplaced = new TurnNotificationDto
            {
                NotificationId = 601, ViewerEmpireIndex = 0, ObservedAtTurn = 356, FirstSeenTurn = 356, IsNewThisTurn = true,
                Category = "StatusCategoryCanceled", Priority = "Low", Status = "Unread", PayloadComplete = true,
                Fields = new()
                {
                    ["CancelledStatusCategoryDefinitionName"] = "StatusCategory_City_RepeatableCulture",
                    ["NewlyAppliedInitiatorGUID"] = "791"
                },
                Payload = new()
                {
                    ["CancelledStatusCategoryDefinitionName"] = "StatusCategory_City_RepeatableCulture",
                    ["NewlyAppliedInitiatorGUID"] = 791UL,
                    ["Entities"] = new[] { new { EntityGuid = 791UL, EntityName = "Hàojīng", TileIndex = 390 } }
                }
            };

            var inactiveCanceled = new TurnNotificationDto
            {
                NotificationId = 602, ViewerEmpireIndex = 0, ObservedAtTurn = 356, FirstSeenTurn = 356, IsNewThisTurn = true,
                Category = "StatusCategoryCanceled", Priority = "Low", Status = "Unread", PayloadComplete = true,
                Fields = new()
                {
                    ["CancelledStatusCategoryDefinitionName"] = "StatusCategory_City_RepeatableMoney"
                },
                Payload = new()
                {
                    ["CancelledStatusCategoryDefinitionName"] = "StatusCategory_City_RepeatableMoney",
                    ["Entities"] = new[] { new { EntityGuid = 818UL, EntityName = "Assur", TileIndex = 1465 } }
                }
            };

            v.EventsAndNotifications.NotificationCount = 2;
            v.EventsAndNotifications.NotificationsTruncated = false;
            v.EventsAndNotifications.RecentNotifications = new List<TurnNotificationDto> { activeReplaced, inactiveCanceled };

            string panel = EnginePanelInspector.InspectPanel(v, "notifications", null);
            Assert(panel.Contains("Initiator=Hàojīng (cityId=791)", StringComparison.Ordinal) &&
                   panel.Contains("Public Ceremony replaced/restarted (active on Hàojīng:", StringComparison.Ordinal) &&
                   panel.Contains("4t left; natural timer expiry does not fire StatusCategoryCanceled)", StringComparison.Ordinal) &&
                   panel.Contains("Public Ceremony canceled/replaced (currently inactive on Assur; natural timer expiry does not fire StatusCategoryCanceled)", StringComparison.Ordinal),
                $"StatusCategoryCanceled must distinguish active replacement vs inactive cancellation and resolve own initiator:\n{panel}");
        });

        run("DeepR8C-3: OpponentMoraleLow & YourMoraleLow cross-reference MajorRelations for live WarSupport and LowWarSupportAlertThreshold with strict FoW & zero preservation", () =>
        {
            var v = BuildBaseEra1View();
            v.Meta.EmpireIndex = 0;
            v.Meta.Turn = 356;
            v.Meta.BridgeVersion = "0.6.17";
            v.Meta.KnownFameStandings = new List<FameStandingDto>
            {
                new() { EmpireIndex = 0, IsSelf = true, EmpireName = "Zhou" },
                new() { EmpireIndex = 3, IsSelf = false, EmpireName = "Soviets", CurrentFactionName = "Civilization_Era6_Soviets" },
                new() { EmpireIndex = 4, IsSelf = false, EmpireName = "Swedes", CurrentFactionName = "Civilization_Era6_Swedes" }
            };
            v.Diplomacy.MajorRelations = new List<MajorDiplomaticRelationDto>
            {
                new()
                {
                    OtherEmpireIndex = 3, OtherEmpireName = "Soviets", OtherFactionName = "Civilization_Era6_Soviets",
                    IsFullyKnown = true, TheirWarSupportKnown = true,
                    MyWarSupport = 18f, TheirWarSupport = 0f,
                    WarSupportMaximum = 100f, TheirWarSupportMaximumExact = 100m,
                    LowMoralNotificationThresholdExact = 25m
                },
                new()
                {
                    OtherEmpireIndex = 4, OtherEmpireName = "Swedes", OtherFactionName = "Civilization_Era6_Swedes",
                    IsFullyKnown = false, TheirWarSupportKnown = true,
                    TheirWarSupport = 10f, TheirWarSupportMaximumExact = 100m,
                    LowMoralNotificationThresholdExact = 25m
                }
            };

            v.EventsAndNotifications.NotificationCount = 4;
            v.EventsAndNotifications.NotificationsTruncated = false;
            v.EventsAndNotifications.RecentNotifications = new List<TurnNotificationDto>
            {
                new()
                {
                    NotificationId = 701, ViewerEmpireIndex = 0, ObservedAtTurn = 356, FirstSeenTurn = 356, IsNewThisTurn = true,
                    Category = "OpponentMoraleLow", Priority = "Medium", Status = "Unread", PayloadComplete = true,
                    Fields = new() { ["OtherEmpireIndex"] = "3", ["MoralAmount"] = "0" }
                },
                new()
                {
                    NotificationId = 702, ViewerEmpireIndex = 0, ObservedAtTurn = 356, FirstSeenTurn = 356, IsNewThisTurn = true,
                    Category = "OpponentMoraleLow", Priority = "Medium", Status = "Unread", PayloadComplete = true,
                    Fields = new() { ["OtherEmpireIndex"] = "4", ["MoralAmount"] = "10" }
                },
                new()
                {
                    NotificationId = 703, ViewerEmpireIndex = 0, ObservedAtTurn = 356, FirstSeenTurn = 356, IsNewThisTurn = true,
                    Category = "OpponentMoraleLow", Priority = "Medium", Status = "Unread", PayloadComplete = true,
                    Fields = new() { ["OtherEmpireIndex"] = "5", ["MoralAmount"] = "15" }
                },
                new()
                {
                    NotificationId = 704, ViewerEmpireIndex = 0, ObservedAtTurn = 356, FirstSeenTurn = 356, IsNewThisTurn = true,
                    Category = "YourMoraleLow", Priority = "Medium", Status = "Unread", PayloadComplete = true,
                    Fields = new() { ["OtherEmpireIndex"] = "3", ["MoralAmount"] = "18" }
                }
            };

            string panel = EnginePanelInspector.InspectPanel(v, "notifications", null);
            Assert(panel.Contains("(live TheirWarSupport=0/100)", StringComparison.Ordinal) &&
                   panel.Contains("(live MyWarSupport=18/100, alert threshold=25)", StringComparison.Ordinal) &&
                   !panel.Contains("TheirWarSupport=10/100", StringComparison.Ordinal) &&
                   panel.Contains("OtherEmpire=E4 Swedes, MoralAmount=10]", StringComparison.Ordinal) &&
                   !panel.Contains("MoralAmount=10] (alert threshold", StringComparison.Ordinal) &&
                   panel.Contains("OtherEmpire=Unknown Empire, MoralAmount=15]", StringComparison.Ordinal),
                $"OpponentMoraleLow / YourMoraleLow enrichment or FoW gating failed:\n{panel}");

            // An unavailable partner cap stays absent even with a valid, different local cap.
            v.Diplomacy.MajorRelations[0].TheirWarSupportMaximumExact = null;
            v.Diplomacy.MajorRelations[0].WarSupportMaximum = 127f;
            string noMaxPanel = EnginePanelInspector.InspectPanel(v, "notifications", null);
            Assert(noMaxPanel.Contains("(live TheirWarSupport=0)", StringComparison.Ordinal) &&
                   noMaxPanel.Contains("(live MyWarSupport=18/127, alert threshold=25)", StringComparison.Ordinal) &&
                   !noMaxPanel.Contains("TheirWarSupport=0/", StringComparison.Ordinal),
                $"Missing WarSupportMaximum must not fabricate /100:\n{noMaxPanel}");
        });

        run("Native warnings. A missing, duplicate or eliminated partner cannot contribute a live reading", () =>
        {
            var v = BuildBaseEra1View();
            v.Meta.GameId="demo"; v.Meta.BridgeVersion=ArenaRelease.Current;
            v.Meta.EmpireIndex=0; v.Meta.Turn=7; v.Meta.NumberOfMajorEmpires=4;
            v.Meta.KnownFameStandings=[new(){EmpireIndex=0,IsSelf=true}, new(){EmpireIndex=1,IsAlive=true}];
            var r=new MajorDiplomaticRelationDto {OtherEmpireIndex=1,OtherIsAlive=true,IsFullyKnown=true,
                TheirWarSupportKnown=true,TheirWarSupport=4,TheirWarSupportMaximumExact=51m,
                WarSupportMaximum=127f,LowMoralNotificationThresholdExact=38m};
            v.Diplomacy.MajorRelations=[r];
            v.EventsAndNotifications.RecentNotifications=[new(){ViewerEmpireIndex=0,NotificationId=0,
                ObservedAtTurn=7,FirstSeenTurn=7,IsNewThisTurn=true,Category="OpponentMoraleLow",
                Fields=new(){["OtherEmpireIndex"]="1",["MoralAmount"]="12"}}];
            string Panel()=>EnginePanelInspector.InspectPanel(v,"notifications",null);
            Assert(Panel().Contains("MoralAmount=12") && Panel().Contains("TheirWarSupport=4/51") &&
                !Panel().Contains("alert threshold"), "The two sides' readings were conflated.");
            r.OtherIsAlive=false;
            Assert(!Panel().Contains("TheirWarSupport") && Panel().Contains("MoralAmount=12"),"Death lost history or kept a live gauge.");
            r.OtherIsAlive=true;r.TheirWarSupportKnown=null;
            Assert(!Panel().Contains("TheirWarSupport"),"An unverified gauge was displayed.");
            r.TheirWarSupportKnown=true;v.Diplomacy.MajorRelations.Add(r);
            Assert(!Panel().Contains("TheirWarSupport"),"A duplicate partner made the first reading authoritative.");
        });

        run("DeepR8C-4: GrievanceAvailable resolves TileIndex to FoW-safe Territory + owning City/Empire while withholding unexplored/unmet secrets", () =>
        {
            var v = BuildBaseEra1View();
            v.Meta.EmpireIndex = 0;
            v.Meta.EmpireName = "Zhou";
            v.Meta.Turn = 356;
            v.Meta.WorldWidth = 76;
            v.Meta.BridgeVersion = "0.6.17";
            v.Meta.KnownFameStandings = new List<FameStandingDto>
            {
                new() { EmpireIndex = 0, IsSelf = true, EmpireName = "Zhou" },
                new() { EmpireIndex = 3, IsSelf = false, EmpireName = "Soviets", CurrentFactionName = "Civilization_Era6_Soviets" }
            };
            v.Settlements = new List<SettlementCompleteState>
            {
                new() { SettlementGuid = 818UL, Name = "Assur", Status = "City", MainTerritoryIndex = 12, Column = 21, Row = 19, TileIndex = 1465 }
            };
            v.Map.ExploredHexTiles = new List<HexTileCompleteState>
            {
                new() { TileIndex = 1465, Column = 21, Row = 19, TerritoryIndex = 12, VisibilityState = "LiveVisible" },
                new() { TileIndex = 1540, Column = 20, Row = 20, TerritoryIndex = 42, VisibilityState = "ExploredFog" },
                new() { TileIndex = 1620, Column = 24, Row = 21, TerritoryIndex = 43, VisibilityState = "ExploredFog" }
            };
            v.Map.ExploredTerritories = new List<TerritoryCompleteState>
            {
                new() { TerritoryIndex = 12, Name = "Akkad", OwnerEmpireIndex = 0, SettlementGuid = 818UL, SettlementName = "Assur" },
                new() { TerritoryIndex = 42, Name = "Moskva", OwnerEmpireIndex = 3, SettlementName = "Moscow" },
                new() { TerritoryIndex = 43, Name = "Borderlands", OwnerEmpireIndex = 5, SettlementName = "SecretCapital" }
            };

            v.EventsAndNotifications.NotificationCount = 4;
            v.EventsAndNotifications.NotificationsTruncated = false;
            v.EventsAndNotifications.RecentNotifications = new List<TurnNotificationDto>
            {
                new()
                {
                    NotificationId = 801, ViewerEmpireIndex = 0, ObservedAtTurn = 356, FirstSeenTurn = 356, IsNewThisTurn = true,
                    Category = "GrievanceAvailable", Priority = "Medium", Status = "Unread", PayloadComplete = true,
                    Fields = new() { ["OtherEmpireIndex"] = "3", ["GrievanceType"] = "Trespassing", ["GrievanceIndex"] = "7", ["TileIndex"] = "1465" }
                },
                new()
                {
                    NotificationId = 802, ViewerEmpireIndex = 0, ObservedAtTurn = 356, FirstSeenTurn = 356, IsNewThisTurn = true,
                    Category = "GrievanceAvailable", Priority = "Medium", Status = "Unread", PayloadComplete = true,
                    Fields = new() { ["OtherEmpireIndex"] = "3", ["GrievanceType"] = "BorderFriction", ["GrievanceIndex"] = "8", ["TileIndex"] = "1540" }
                },
                new()
                {
                    NotificationId = 803, ViewerEmpireIndex = 0, ObservedAtTurn = 356, FirstSeenTurn = 356, IsNewThisTurn = true,
                    Category = "GrievanceAvailable", Priority = "Medium", Status = "Unread", PayloadComplete = true,
                    Fields = new() { ["OtherEmpireIndex"] = "3", ["GrievanceType"] = "OppressingMyFaith", ["GrievanceIndex"] = "9", ["TileIndex"] = "1620" }
                },
                new()
                {
                    NotificationId = 804, ViewerEmpireIndex = 0, ObservedAtTurn = 356, FirstSeenTurn = 356, IsNewThisTurn = true,
                    Category = "GrievanceAvailable", Priority = "Medium", Status = "Unread", PayloadComplete = true,
                    Fields = new() { ["OtherEmpireIndex"] = "3", ["GrievanceType"] = "Trespassing", ["GrievanceIndex"] = "10", ["TileIndex"] = "2999" }
                }
            };

            string panel = EnginePanelInspector.InspectPanel(v, "notifications", null);
            Assert(panel.Contains("-> Hex `(21,19)` [Terr#12 (Akkad, city Assur, E0 Zhou (You))]", StringComparison.Ordinal) &&
                   panel.Contains("-> Hex `(20,20)` [Terr#42 (Moskva, city Moscow, E3 Soviets)]", StringComparison.Ordinal) &&
                   panel.Contains("-> Hex `(24,21)` [Terr#43 (Borderlands, Unknown Empire)]", StringComparison.Ordinal) &&
                   !panel.Contains("SecretCapital", StringComparison.Ordinal) &&
                   panel.Contains("TileIndex=2999] -> Hex `(35,39)`", StringComparison.Ordinal) &&
                   !panel.Contains("`(35,39)` [Terr#", StringComparison.Ordinal),
                $"GrievanceAvailable TileIndex territory/city/owner resolution or FoW masking failed:\n{panel}");
        });

        run("DeepR8C-5: Live R7 cities/818:workforce emits concrete Starvation Crisis line even when Food slots are FULL (17/17 Open=0) under Food-focused policy", () =>
        {
            var view = BuildBaseEra1View();
            view.Settlements = new List<SettlementCompleteState>
            {
                new()
                {
                    SettlementGuid = 818, Name = "Assur", Status = "City",
                    Population = 107, PopulationLimit = 133,
                    GrowthNet = -240.087f,
                    PopulationAssignmentPolicyName = "FoodPriority",
                    WorkplacePriorityOrder = new List<string> { "Food", "Industry", "Money", "Science" },
                    Workplaces = new List<WorkplaceSlotDto>
                    {
                        new() { WorkplaceType = "Food", AssignedPopulation = 17, MaxSlots = 17, GainPerPopulation = 10 },
                        new() { WorkplaceType = "Industry", AssignedPopulation = 50, MaxSlots = 53, GainPerPopulation = 10 },
                        new() { WorkplaceType = "Money", AssignedPopulation = 36, MaxSlots = 36, GainPerPopulation = 10 },
                        new() { WorkplaceType = "Science", AssignedPopulation = 4, MaxSlots = 27, GainPerPopulation = 10 }
                    }
                }
            };

            // Live R7 exact repro: Food slots FULL (17/17; Open=0) AND Food-priority policy!
            string fullFoodPriority = EnginePanelInspector.InspectPanel(view, "cities", "818:workforce");
            Assert(fullFoodPriority.Contains("Starvation Crisis (Food Slots FULL)", StringComparison.Ordinal) &&
                   !fullFoodPriority.Contains("Starvation Crisis Note", StringComparison.Ordinal) &&
                   fullFoodPriority.Contains("-240.087/t", StringComparison.Ordinal) &&
                   fullFoodPriority.Contains("Food slots FULL (17/17; `Food` Open=`0`)", StringComparison.Ordinal) &&
                   fullFoodPriority.Contains("non-Food vacancies=`26`", StringComparison.Ordinal) &&
                   fullFoodPriority.Contains("Science Open=23", StringComparison.Ordinal) &&
                   fullFoodPriority.Contains("worker reallocation cannot add Farmers", StringComparison.Ordinal) &&
                   fullFoodPriority.Contains("Farmers Quarters/Food Infra/Trade", StringComparison.Ordinal),
                $"Live R7 starving city with FULL Food slots under FoodPriority must emit concrete Starvation Crisis (Food Slots FULL) guidance:\n{fullFoodPriority}");

            // Non-Food policy with Food slots FULL still emits Starvation Crisis Note + FULL explanation + policy lever (DeepR7D-5 compatible).
            view.Settlements[0].PopulationAssignmentPolicyName = "Balanced";
            view.Settlements[0].WorkplacePriorityOrder = new List<string> { "Industry", "Food", "Money", "Science" };
            string fullBalanced = EnginePanelInspector.InspectPanel(view, "cities", "818:workforce");
            Assert(fullBalanced.Contains("Starvation Crisis Note", StringComparison.Ordinal) &&
                   fullBalanced.Contains("Food slots FULL (17/17; `Food` Open=`0`)", StringComparison.Ordinal) &&
                   fullBalanced.Contains("not Food-focused", StringComparison.Ordinal) &&
                   fullBalanced.Contains("city_admin(op=\"policy\"", StringComparison.Ordinal) &&
                   fullBalanced.Contains("worker reallocation cannot add Farmers", StringComparison.Ordinal),
                $"Starving city with FULL Food slots under Balanced policy must emit both FULL explanation and policy lever:\n{fullBalanced}");

            // Healthy city -> zero starvation crisis output.
            view.Settlements[0].GrowthNet = 12.5f;
            string healthy = EnginePanelInspector.InspectPanel(view, "cities", "818:workforce");
            Assert(!healthy.Contains("Starvation Crisis", StringComparison.Ordinal),
                $"Healthy city must never emit any Starvation Crisis line:\n{healthy}");
        });

        run("DeepR8C-6: rules/endgame (speed_endgame) clarifies disabled/absent TurnLimit instead of unknown and compacts static world-gen GameOption_* bloat", () =>
        {
            var view = BuildBaseEra1View();
            view.Meta.GameId = "game-r8c-endgame";
            var rules = BuildSampleMatchRules("game-r8c-endgame");

            // Case 1: Live T356 EndGameDefinition_LastHumanStanding (no TurnLimit condition in Conditions, TurnLimit=null)
            rules.EndGame = new EndGameRulesDto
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
            };
            rules.VisibleSessionOptions = new Dictionary<string, string>
            {
                // Active gameplay rules
                ["GameOption_GameSpeed"] = "GameSpeed_Normal",
                ["GameOption_GameDifficulty"] = "GameDifficulty_Nation",
                ["GameOption_EndGameConditions"] = "EndGameDefinition_LastHumanStanding",
                ["GameOption_PollutionEnabled"] = "False",
                ["GameOption_MaximumMinorFactor"] = "Low",
                ["GameOption_BattleTimerEnabled"] = "False",
                ["GameOption_TurnTimerType"] = "None",
                ["GameOption_VassalizationEnabled"] = "True",
            };

            string lhsPanel = CurrentRulesPanel.Format(view, rules, null, "endgame");
            Assert(lhsPanel.Contains("TurnLimit: none (TurnLimit end-game condition is disabled in this match)", StringComparison.Ordinal) &&
                   !lhsPanel.Contains("TurnLimit: unknown", StringComparison.Ordinal) &&
                   lhsPanel.Contains("GameOption_GameSpeed = GameSpeed_Normal", StringComparison.Ordinal) &&
                   lhsPanel.Contains("GameOption_PollutionEnabled = False", StringComparison.Ordinal) &&
                   lhsPanel.Contains("GameOption_MaximumMinorFactor = Low", StringComparison.Ordinal) &&
                   lhsPanel.Contains("GameOption_BattleTimerEnabled = False", StringComparison.Ordinal) &&
                   !lhsPanel.Contains("Map-generation options omitted", StringComparison.Ordinal) &&
                   !lhsPanel.Contains("GameOption_Seed =", StringComparison.Ordinal) &&
                   !lhsPanel.Contains("GameOption_WorldAspectRatio =", StringComparison.Ordinal) &&
                   !lhsPanel.Contains("GameOption_LakeOdds =", StringComparison.Ordinal),
                $"LastHumanStanding rules/endgame must show disabled TurnLimit and omit map-gen data:\n{lhsPanel}");

            // Case 2: TurnLimit condition explicitly disabled (IsEnabled=false)
            rules.EndGame.DefinitionName = "EndGameDefinition_Custom";
            rules.EndGame.Conditions.Add(new EndGameConditionRuleDto { DefinitionName = "EndGameCondition_TurnLimit", TypeName = "TurnLimit", IsEnabled = false, TurnLimit = 300 });
            string disabledTl = CurrentRulesPanel.Format(view, rules, null, "speed_endgame");
            Assert(disabledTl.Contains("TurnLimit: none (TurnLimit end-game condition is disabled in this match)", StringComparison.Ordinal),
                $"Explicitly disabled EndGameCondition_TurnLimit must render disabled message:\n{disabledTl}");

            // Case 3: TurnLimit enabled with speed-scaled effective limit (450 = base 300 x 1.5)
            rules.EndGame.TurnLimit = 450;
            rules.EndGame.Conditions[^1].IsEnabled = true;
            rules.GameSpeed!.EndGameTurnLimitMultiplier = 1.5f;
            string scaledTl = CurrentRulesPanel.Format(view, rules, null, "speed_endgame");
            Assert(scaledTl.Contains("TurnLimit: 450 (base 300 x 1.5 speed multiplier)", StringComparison.Ordinal),
                $"Enabled speed-scaled TurnLimit must display live effective limit with base & multiplier:\n{scaledTl}");

            // Case 4: Truly unobserved EndGame (empty Conditions, TurnLimit=null, IsEndless=null) -> stays unknown (no fabrication)
            rules.EndGame = new EndGameRulesDto { DefinitionName = null, IsEndless = null, TurnLimit = null };
            string unknownTl = CurrentRulesPanel.Format(view, rules, null, "speed_endgame");
            Assert(unknownTl.Contains("TurnLimit: unknown", StringComparison.Ordinal),
                $"Genuinely unobserved EndGame rules must remain TurnLimit: unknown:\n{unknownTl}");
        });

        run("DeepR8C-7: Strict Round 8C file line caps (CurrentRulesPanel.Sections<=900, SettlementPanels<=970, all others<=980) and zero cross-partial static-init deps", () =>
        {
            (string RelPath, int Cap)[] caps =
            {
                ("src/HumankindLLMBridge/TurnNotificationExtractor.cs", 980),
                ("src/HumankindLLMBridge/NotificationPayload.cs", 980),
                ("src/HumankindLLMBridge/NotificationTimelineCache.cs", 980),
                ("src/HumankindArena.CliHost/Panels/NotificationReadout.cs", 980),
                ("src/HumankindArena.CliHost/Panels/EmpireAndNotificationPanels.cs", 980),
                ("src/HumankindArena.CliHost/Panels/SettlementPanels.cs", 970),
                ("src/HumankindArena.CliHost/Panels/CurrentRulesPanel.Sections.cs", 900),
                ("src/HumankindArena.Orchestrator/Tests/DeepRound08CNotificationsWorkforceEndgameTests.cs", 980)
            };

            foreach (var (rel, cap) in caps)
            {
                Assert(V065FileExists(rel), $"Missing Round 8C file: {rel}");
                int lines = V065LineCount(rel);
                Assert(lines > 0 && lines <= cap, $"{rel} has {lines} lines (cap {cap}).");
            }

            string panelsDir = Path.Combine(TestProjectRoot, "src", "HumankindArena.CliHost", "Panels");
            var rulesPartials = Directory.GetFiles(panelsDir, "CurrentRulesPanel*.cs")
                .OrderBy(p => p, StringComparer.OrdinalIgnoreCase)
                .Select(p => (Path.GetFileName(p), File.ReadAllText(p)))
                .ToList();
            var violations = FindCrossPartialStaticInitViolations(rulesPartials);
            Assert(violations.Count == 0,
                $"Cross-partial static-init violation across CurrentRulesPanel*.cs:\n{string.Join("\n", violations)}");
        });
    }
}
