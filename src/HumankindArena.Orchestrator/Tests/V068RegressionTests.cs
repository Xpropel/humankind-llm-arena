using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunV068RegressionTests(Action<string, Action> Run)
    {
        Run("277. V068 B-H1/B-H2/B-H3 Bridge Pool & FoW Contracts: NarrativeEvent/NuclearStrike/EWC pool guards, foreign EWC amounts and production masked, attached-territory FoW, army-granularity stealth & player-view protocol", () =>
        {
            string plugin = File.ReadAllText(Path.Combine(V065RepoRoot, "src/HumankindLLMBridge/Plugin.cs"));
            string version=System.Xml.Linq.XDocument.Load(Path.Combine(V065RepoRoot,"Directory.Build.props"))
                .Descendants("ArenaReleaseVersion").Single().Value;
            Assert(version==ArenaRelease.Current && plugin.Contains("PluginVersion = ArenaRelease.Current;") &&
                PlayerViewBoundary.SupportsProtocol(version),"Inconsistent built release and plugin version.");

            string eventsExtractor = V065Code("src/HumankindLLMBridge/Extractors/SocietyWondersEventsExtractor.cs");
            Batch2AssertContains(eventsExtractor, "info.PoolAllocationIndex < 0", "V068 H1: ExtractDomain12Events must skip freed NarrativeEventInfo pool slots");

            string orderCore = V065Code("src/HumankindLLMBridge/Orders/OrderExecutorCore.cs");
            Batch2AssertContains(orderCore, "info.PoolAllocationIndex < 0", "V068 H1: ResolveNarrativeEventGuid must skip freed NarrativeEventInfo pool slots");
            int orderCoreLines = File.ReadAllLines(Path.Combine(V065RepoRoot, "src/HumankindLLMBridge/Orders/OrderExecutorCore.cs")).Length;
            Assert(orderCoreLines is > 0 and <= 1000, $"V068: OrderExecutorCore.cs must stay within 1000 lines (got {orderCoreLines}).");

            string milExtractor = V065Code("src/HumankindLLMBridge/Extractors/MilitaryAndCombatExtractor.cs");
            Batch2AssertContains(milExtractor, "ns.PoolAllocationIndex != i", "V068 H2: ActiveNuclearStrikes must skip freed or mismatched NuclearStrikeInfo pool slots");

            string wondersExt = V065Code("src/HumankindLLMBridge/Extractors/SocietyWondersEventsExtractor.WondersProjects.cs");
            Batch2AssertContains(wondersExt, "ewc.PoolAllocationIndex < 0", "V068 H2: WorldSnapshot EWC fallback must skip freed pool slots");
            Batch2AssertContains(wondersExt, "EmpireWideConstructionStatuses.Cancelled", "V068 H2: WorldSnapshot EWC fallback must skip Cancelled EWCs");

            Batch2AssertContains(wondersExt, "Cost = own ? NativeValue.Price(info.Cost) : null",
                "V068 H2: the viewer must never receive another player's UI production cost.");
            Batch2AssertContains(wondersExt, "CostExact = empireIndex == viewerEmpireIndex ? NativeValue.ExactPrice(ewc.Cost) : null",
                "V068 H2: the AI fallback must never expose another player's exact cost.");
            var absent = new EmpireWideConstructionDto();
            Assert(absent.Cost == null && absent.CostExact == null && absent.Invested == null &&
                absent.InvestedResource == null && absent.InvestedExact == null && absent.ProgressPercent == null &&
                absent.ProductionGainPerTurn == null && absent.ProductionGainRatio == null && absent.RemainingTurns == null,
                "A hidden project must not imply zero investment or a zero-turn completion.");

            string mapExt = V065Code("src/HumankindLLMBridge/Extractors/MapAndSettlementExtractor.cs");
            Batch2AssertContains(mapExt, "IsPositionExploredFor(adminTile, viewerIndex)", "V068 H3: AdminCenterTileIndex must gate on the territory's own adminTile");
            Batch2AssertContains(mapExt, "IsPositionVisibleFor(adminTile, viewerIndex)", "V068 H3: PatrolledByEmpireBits must gate on live vision");

            string battleRep = V065Code("src/HumankindLLMBridge/Extractors/BattleReportFacts.cs");
            Batch2AssertContains(battleRep, "CollectInvisibleForeignArmyGuids", "V068 H3: battle report stealth must filter at army granularity");

            string viewerFacts = V065Code("src/HumankindLLMBridge/Extractors/MilitaryBattleViewerFacts.cs");
            Assert(!viewerFacts.Contains("state == SimBattleUnitState.BeforeBattle", StringComparison.Ordinal),
                "V068 H3: BeforeBattle must not be marked OnField in MilitaryBattleViewerFacts.");

            string progOrders = V065Code("src/HumankindLLMBridge/Orders/ProgressionAndEventsOrders.cs");
            Assert(!progOrders.Contains("participate_shared_project", StringComparison.Ordinal),
                "V068 H7: ProgressionAndEventsOrders must not teach nonexistent tool participate_shared_project.");
        });

        Run("278. V068 H4/O-M2 RoundCapNotice Chronology & Compaction Survival: targets messages[^1] after budget compaction and survives CriticalMarkers", () =>
        {
            var messages = new List<LlmChatMessage>
            {
                new() { Role = "system", Content = "sys" },
                new() { Role = "user", Content = "turn start" },
                new() { Role = "assistant", ToolCalls = new List<LlmToolCall> { new() { Id = "c1", Name = "view_panel", ArgumentsJson = "{}" } } },
                new() { Role = "tool", ToolCallId = "c1", Name = "view_panel", Content = "round 12 tool output" },
                new() { Role = "assistant", Content = "plain text round 13" },
                new() { Role = "user", Content = "You did not invoke any tool." }
            };
            EmpireTurnToolSession.InjectRoundCapNoticeIfNeeded(messages, round: 14, maxRounds: 14, isWakeUpSubPhase: false);
            Assert(messages.Count == 6, "V068 H4: must append in-place without adding a consecutive user message.");
            Assert(!messages[3].Content!.Contains("[RoundCapNotice:14/14]", StringComparison.Ordinal),
                "V068 H4: must NOT inject Round 14 notice back in time into Round 12 tool message.");
            Assert(messages[5].Content!.Contains("[RoundCapNotice:14/14]", StringComparison.Ordinal),
                "V068 H4: must inject Round 14 notice onto messages[^1] (the trailing user message).");

            // Compaction preserves RoundCapNotice / FINAL ROUND lines on subsequent rounds.
            string hugeTool = new string('x', 90_000) + "\n[RoundCapNotice:13/14]\nFINAL ROUND APPROACHING: finish end_turn now.";
            string summary = ContinuationPromptBudget.BuildToolSummary(hugeTool, 600, "view_panel");
            Assert(summary.Contains("[RoundCapNotice:13/14]", StringComparison.Ordinal),
                "V068 H4: BuildToolSummary must preserve RoundCapNotice lines under compaction.");

            // BuildToolSummary never inflates short payloads.
            string shortPayload = new string('a', 175);
            Assert(ContinuationPromptBudget.BuildToolSummary(shortPayload, 160, "view_panel") == shortPayload,
                "V068 M4: BuildToolSummary must never inflate short tool outputs beyond original length.");
        });

        Run("279. V068 H5/M4 WonderEnricher Budget & Multi-Field Argument Compaction: 15s budget, territory-ID signature, and multi-field JSON convergence", () =>
        {
            Assert(WonderPlacementEnricher.TotalBudgetMs == 15_000,
                $"V068 H5: TotalBudgetMs must be 15_000 (got {WonderPlacementEnricher.TotalBudgetMs}).");

            // Multi-field save_notes payload converges cleanly without stalling.
            string multiFieldJson = "{\"strategicPlan\":\"" + new string('A', 400) +
                "\",\"cityPlan\":\"" + new string('B', 400) +
                "\",\"militaryPlan\":\"" + new string('C', 400) +
                "\",\"diplomacyPlan\":\"" + new string('D', 400) + "\"}";
            Assert(ContinuationArgumentCompaction.TryCompressArgumentsJson(multiFieldJson, out string shrunk) &&
                   shrunk.Length < multiFieldJson.Length,
                "V068 M4: multi-field JSON must compress cleanly on first pass.");
            Assert(shrunk.Contains("…[elided]", StringComparison.Ordinal),
                "V068 M4: compact elision marker must be used.");
        });

        Run("280. V068 H6/H7/M7 BattlePreview Ownership, Claimed Wonder Diagnostics & CleanMarkup: own-district skirmish passes, claim_wonder uses `wonder`, `< 30% and > 5` intact", () =>
        {
            // Neutral enemy army trespassing on YOUR OWN city district must NOT be blocked as enemy's protected city.
            var view = BuildBaseEra1View();
            view.Meta.EmpireIndex = 0;
            view.Diplomacy.MajorRelations.Add(new MajorDiplomaticRelationDto
            {
                OtherEmpireIndex = 1, OtherEmpireName = "Rival", DiplomaticState = "Peace", IsAtWar = false
            });
            view.Map.ExploredTerritories.Add(new TerritoryCompleteState { TerritoryIndex = 10, OwnerEmpireIndex = 0 });
            view.Map.ExploredHexTiles.Add(new HexTileCompleteState
            {
                TileIndex = 100, Column = 24, Row = 1, TerritoryIndex = 10,
                VisibilityState = "LiveVisible", DistrictName = "Extension_Base_Food", VisibleArmyGuid = 9001UL
            });
            var ownArmy = new ArmyCompleteState
            {
                ArmyGuid = 101UL, TileIndex = 101, Column = 25, Row = 1,
                Units = new List<UnitCompleteState> { new() { UnitGuid = 1UL, MovementRatio = 1f, AttackRange = 1f } }
            };
            view.Military.OwnArmies.Add(ownArmy);
            view.Military.VisibleForeignArmies.Add(new ArmyCompleteState
            {
                ArmyGuid = 9001UL, OwnerEmpireIndex = 1, TileIndex = 100, Column = 24, Row = 1,
                Units = new List<UnitCompleteState> { new() { UnitGuid = 2UL } }
            });
            var preflight = InspectionAndMetaToolHandler.TryPreflightBattlePreview(
                view, ownArmy, new BattlePreviewRequestDto { ArmyGuid = 101UL, TargetArmyGuid = 9001UL });
            Assert(!preflight.IsBlocked,
                $"V068 H6: neutral army trespassing on viewer's OWN district must NOT be blocked (got {preflight.ErrorCode}: {preflight.Message}).");

            // CityQueueWonderDiagnostics uses `claim_wonder(wonder=...)`, never `claim_wonder(item=...)`.
            string wonderDiag = V065Code("src/HumankindArena.Orchestrator/Tools/Queues/CityQueueWonderDiagnostics.cs");
            Assert(!wonderDiag.Contains("claim_wonder(item=", StringComparison.Ordinal),
                "V068 H7: CityQueueWonderDiagnostics must teach claim_wonder(wonder=...), not item=.");
            Batch2AssertContains(wonderDiag, "claim_wonder(wonder=", "V068 H7: CityQueueWonderDiagnostics must use wonder parameter");

            // CleanMarkup preserves mathematical comparisons `< 30% and > 5`.
            string cleaned = DefinitionInspectFormatter.CleanMarkup("<b>Stability</b> < 30% and Pop > 5 [FoodColored]");
            Assert(cleaned.Contains("< 30% and Pop > 5", StringComparison.Ordinal),
                $"V068 O-L1: CleanMarkup must preserve comparison operators (got: {cleaned}).");
            Assert(!cleaned.Contains("<b>", StringComparison.Ordinal), "V068 O-L1: HTML tags must still be stripped.");
        });

        Run("281. V068 H8 Tenet Gating & ResolveCurrentTenetTier: respects engine CanChoose=false and infers tier from TenetTiers", () =>
        {
            var view = BuildBaseEra1View();
            view.Religion.StateReligionIndex = 3;
            view.Religion.KnownReligions.Add(new ReligionSummaryDto { ReligionIndex = 3, LeaderEmpireIndex = 0, Tier = 0, FollowersCount = 100 });
            view.Religion.TenetTiers.Add(new TenetTierInfoDto { TierIndex = 0, CanChoose = false, FailureFlags = "TenetTierUnavailable", FollowersThreshold = 0, NumberOfRemainingTenets = 0 });
            view.Religion.TenetTiers.Add(new TenetTierInfoDto { TierIndex = 1, CanChoose = false, FailureFlags = "NotEnoughFollowers", FollowersThreshold = 150, NumberOfRemainingTenets = 4 });
            view.Religion.Tenets.Add(new TenetDto { TierIndex = 1, DefinitionName = "Tenet_T1_A", IsAvailable = true, OwnerReligionIndex = -1 });

            var (avail, reason) = ActionAvailabilityEvaluator.EvaluateToolAvailability("pick_tenet", view);
            Assert(!avail && reason.Contains("NotEnoughFollowers", StringComparison.Ordinal),
                $"V068 H8: pick_tenet must honor engine CanChoose=false (got avail={avail}, reason={reason}).");

            // Even when KnownReligions lags at Tier=-1, ResolveCurrentTenetTier infers Tier 0 from TenetTiers Tier 1.
            view.Religion.KnownReligions[0].Tier = -1;
            int inferred = ActionAvailabilityEvaluator.ResolveCurrentTenetTier(view.Religion);
            Assert(inferred == 0, $"V068 H8: ResolveCurrentTenetTier must infer 0 when Tier 1 is the next tier (got {inferred}).");
        });

        Run("282. V068 H9/M5 Tactical Battle Allowed Actions, Third-Party Siege Guard, Claim-Wonder Order & Defender Wait", () =>
        {
            // Unstack tactical battle must NOT advertise illegal "instant" or "retreat".
            var view = V065BattleView(0);
            view.Military.ActiveBattles = new List<BattleCompleteState>
            {
                new()
                {
                    BattleGuid = 9901UL, ViewerBattleSlot = 0, BattleState = "Unstack",
                    AttackerEmpireIndex = 0, DefenderEmpireIndex = 1,
                    AttackerMainArmyGuid = 501UL, CanHumanInstantResolve = true,
                    AttackerRetreatFailures = "None"
                }
            };
            var battleLock = MandatoryDecisionService.EvaluateAll(view).First(i => i.Category == "ActiveBattle");
            Assert(battleLock.IsHardEngineLock, "V068 H9: Unstack battle must hard-lock.");
            Assert(!battleLock.ShortPromptLine.Contains("\"instant\"", StringComparison.Ordinal) &&
                   !battleLock.ShortPromptLine.Contains("\"retreat\"", StringComparison.Ordinal),
                $"V068 H9: Unstack hard lock must not advertise illegal instant/retreat: {battleLock.ShortPromptLine}");

            // Third-party observer of passive SiegeContinued must NOT be told to call siege_command.
            var obsView = V065BattleView(0);
            obsView.Military.ActiveBattles = new List<BattleCompleteState>
            {
                new()
                {
                    BattleGuid = 9902UL, ViewerBattleSlot = 0, BattleType = "Siege", BattleState = "SiegeContinued",
                    AttackerEmpireIndex = 1, DefenderEmpireIndex = 2
                }
            };
            var obsNotices = MandatoryDecisionService.EvaluateMultiTurnDeferrableNotices(obsView);
            Assert(!obsNotices.Any(n => n.Contains("siege_command", StringComparison.Ordinal)),
                "V068 H9: third-party siege observer must never be instructed to call siege_command.");

            // Defender during WaitingForBesiegerFirstAction has `continue` suppressed by 5-arg EvaluateSiege.
            var defPolicy = BattleActionPolicy.EvaluateSiege(
                BattleActionPolicy.StateSiege, BattleActionPolicy.ViewerRoleDefender,
                canLaunchAssault: false, canLaunchSortie: false, waitingForBesiegerFirstAction: true);
            Assert(defPolicy.AllowedSiegeCommands.Count == 0 &&
                   string.Equals(defPolicy.ReasonTag, "WaitingForBesiegerFirstAction", StringComparison.Ordinal),
                $"V068 H9: Defender waiting for besieger first action must not recommend continue (got {string.Join(",", defPolicy.AllowedSiegeCommands)} / {defPolicy.ReasonTag}).");

            // claim_wonder checks Influence BEFORE ClaimableWonderOutsideRenderedList.
            var infView = BuildBaseEra1View();
            infView.Economy.InfluenceStock = 10f;
            infView.WondersAndProjects.WonderClaimInfluenceThreshold = 250f;
            infView.WondersAndProjects.ClaimableWondersTotalCount = 2;
            var (cwAvail, cwReason) = ActionAvailabilityEvaluator.EvaluateToolAvailability("claim_wonder", infView);
            Assert(!cwAvail && cwReason.Contains("InsufficientInfluence", StringComparison.Ordinal),
                $"V068 M5: claim_wonder must enforce Influence threshold even when ClaimableWondersTotalCount > rendered (got avail={cwAvail}, reason={cwReason}).");
        });

        Run("283. V068 M5/M6/Manuals: BattleCommand Excludes Passive Siege, Non-Actionable Curiosities Visible When Actionable=0, & Clean Manuals", () =>
        {
            var siegeView = V065BattleView(0);
            siegeView.Military.ActiveBattles = new List<BattleCompleteState>
            {
                new()
                {
                    BattleGuid = 9903UL, ViewerBattleSlot = 0, BattleType = "Siege", BattleState = "SiegeContinued",
                    AttackerEmpireIndex = 0, DefenderEmpireIndex = 1
                }
            };
            var (bcAvail, _) = ActionAvailabilityEvaluator.EvaluateToolAvailability("battle_command", siegeView);
            Assert(!bcAvail, "V068 M5: battle_command must NOT mount for passive SiegeContinued.");

            // map_pins(curiosities) still shows non-actionable curiosities when actionable count == 0.
            var curView = BuildBaseEra1View();
            curView.Map.VisibleCollectibles.Add(new CuriosityDto
            {
                DefinitionName = "Collectible_Era3_Ruins", TileIndex = 80, Column = 4, Row = 1,
                IsVisible = true, IsAvailableToCollect = false, IsCollected = false
            });
            string curOut = LiveMapDatabase.ExecuteMapPins(curView, "curiosities", null, null, null, null, null);
            Assert(curOut.Contains("Collectible_Era3_Ruins", StringComparison.Ordinal),
                $"V068 M6: map_pins(curiosities) must still show non-actionable curiosities when actionable count is 0 (got: {curOut}).");

            // Manuals hygiene: no participate_shared_project in manual 02, no IDamageableEntity in manual 03.
            string m02 = File.ReadAllText(Path.Combine(V065RepoRoot, "manuals", "02_settlements_districts_and_economy.md"));
            Assert(!m02.Contains("participate_shared_project", StringComparison.Ordinal),
                "V068 H7: manuals/02 must not reference nonexistent tool participate_shared_project.");
            string m03 = File.ReadAllText(Path.Combine(V065RepoRoot, "manuals", "03_military_movement_and_combat_commander.md"));
            Assert(!m03.Contains("IDamageableEntity.GetHealthRatio", StringComparison.Ordinal),
                "V068 L: manuals/03 must not cite IDamageableEntity.GetHealthRatio.");
        });

        Run("284. V068 Suite Hygiene & M3 Parallel Refresh Safety: HealStateInconsistent fail-open & PreserveExploredHexesIfOmitted non-mutating", () =>
        {
            var prevView = BuildBaseEra1View();
            var sharedHex = new HexTileCompleteState { TileIndex = 100, Column = 24, Row = 1, VisibleArmyGuid = 111UL };
            prevView.Map.ExploredHexTiles.Add(sharedHex);
            var freshView = BuildBaseEra1View();
            freshView.Military.VisibleForeignArmies.Add(new ArmyCompleteState { ArmyGuid = 222UL, TileIndex = 100 });

            ToolSessionContext.PreserveExploredHexesIfOmitted(prevView, freshView);
            Assert(sharedHex.VisibleArmyGuid == 111UL,
                "V068 M3: PreserveExploredHexesIfOmitted must NOT mutate shared previous HexTileCompleteState in-place.");
            Assert(freshView.Map.ExploredHexTiles.Count == 1 && freshView.Map.ExploredHexTiles[0].VisibleArmyGuid == 222UL,
                "V068 M3: freshView must receive updated cloned VisibleArmyGuid.");

            // LegalityPreflights fails open on HealStateInconsistent for damaged friendly army.
            var healView = BuildBaseEra1View();
            healView.Map.ExploredTerritories.Add(new TerritoryCompleteState { TerritoryIndex = 1, OwnerEmpireIndex = 0 });
            healView.Map.ExploredHexTiles.Add(new HexTileCompleteState { TileIndex = 50, TerritoryIndex = 1 });
            healView.Military.OwnArmies.Add(new ArmyCompleteState
            {
                ArmyGuid = 500UL, TileIndex = 50, TerritoryIndex = 1, CanHealNow = false,
                HealFailureReason = "HealStateInconsistent (aggregate < 100%)",
                Units = new List<UnitCompleteState> { new() { UnitGuid = 1UL, HealthRatio = 0.6f } }
            });
            string? healErr = SimulationOrderToolHandler.ValidateHealUnitsPreflight(
                healView, new Dictionary<string, string> { ["armyGuid"] = "500" });
            Assert(healErr == null, $"V068 M7: HealStateInconsistent on friendly damaged army must fail-open to Sandbox (got: {healErr}).");
        });

        Run("285. Match 5 Patrol #1 / Patrol #134 (FB#1 & FB#2): Era 0 Neolithic Star Labels/Metrics ([L2.3] & cultures panel), Speed-Scaled Rule & Honest Era 0 Tribe Food Note", () =>
        {
            var neoView = BuildBaseEra1View();
            neoView.Meta.Turn = 2;
            neoView.Meta.GameSpeedMultiplier = 0.5f;
            neoView.EraAndCulture.CurrentEraIndex = 0;
            neoView.EraAndCulture.CurrentFactionName = "Civilization_Era0_DefaultTribe";
            neoView.EraAndCulture.CurrentFactionLocalizedName = "Neolithic Tribe";
            neoView.EraAndCulture.AffinityOrientation = string.Empty;
            neoView.EraAndCulture.EraStarsEarned = 0;
            neoView.EraAndCulture.EraStarsRequired = 1;
            neoView.EraAndCulture.IsNextEraUnlocked = false;
            neoView.Settlements.Clear();
            neoView.Economy.CityCountingTowardCap = 0;
            neoView.EraAndCulture.EraStars = new List<EraStarDto>
            {
                new() { DefinitionName = "Fame_EraStar_Prehistoric_Growth", LocalizedName = "Growth Star", Orientation = "Farmer", UnlockedLevel = 0, MaxLevel = 1, CurrentScore = 1f, NextThreshold = 3f, AllThresholds = new() { 3f }, FameReward = 100f },
                new() { DefinitionName = "Fame_EraStar_Prehistoric_Knowledge", LocalizedName = "Knowledge Star", Orientation = "Scientist", UnlockedLevel = 0, MaxLevel = 1, CurrentScore = 0f, NextThreshold = 5f, AllThresholds = new() { 5f }, FameReward = 100f },
                new() { DefinitionName = "Fame_EraStar_Prehistoric_Military", LocalizedName = "Hunter Star", Orientation = "Warmonger", UnlockedLevel = 0, MaxLevel = 1, CurrentScore = 0f, NextThreshold = 3f, AllThresholds = new() { 3f }, FameReward = 100f }
            };

            // (a) FB#1: [L2.3] displays real Neolithic star names + exact metrics (Knowledge Curiosities — NOT tech) & GameSpeed scaling
            var (neoPrompt, _) = TurnPromptAssembler.Assemble(neoView, new ManualRepository(Path.Combine(V065RepoRoot, "manuals")));
            int l23Start = neoPrompt.IndexOf("## [L2.3]", StringComparison.Ordinal);
            int l24Start = neoPrompt.IndexOf("## [L2.4]", StringComparison.Ordinal);
            Assert(l23Start >= 0 && l24Start > l23Start, "FB#1 Era 0 prompt must contain [L2.3]..[L2.4].");
            string l23Section = neoPrompt.Substring(l23Start, l24Start - l23Start);
            Assert(l23Section.Contains("Neolithic Era Stars", StringComparison.Ordinal) &&
                   l23Section.Contains("GameSpeedMultiplier=0.5x", StringComparison.Ordinal) &&
                   l23Section.Contains("Growth Star [`Farmer` / Tribe Pop", StringComparison.Ordinal) &&
                   l23Section.Contains("Knowledge Star [`Scientist` / Knowledge Curiosities collected — NOT technologies]", StringComparison.Ordinal) &&
                   l23Section.Contains("Hunter Star [`Warmonger` / Animals hunted / units defeated]", StringComparison.Ordinal) &&
                   !l23Section.Contains("- **Era Star Categories**", StringComparison.Ordinal) &&
                   !l23Section.Contains("AccumulateIfPositive(MoneyNet)", StringComparison.Ordinal),
                $"FB#1 Era 0 [L2.3] must render Neolithic star names/metrics & GameSpeed=0.5x without Era 1+ Merchant boilerplate. Got:\n{l23Section}");

            // (b) FB#1: view_panel(tab="cultures") renders Era 0 Neolithic Rule + metric tags
            string culturesPanel = EnginePanelInspector.InspectPanel(neoView, "cultures", null);
            Assert(culturesPanel.Contains("Era 0 Neolithic Rule", StringComparison.Ordinal) &&
                   culturesPanel.Contains("Knowledge Curiosities collected", StringComparison.Ordinal) &&
                   culturesPanel.Contains("[Metric: Tribe Pop", StringComparison.Ordinal) &&
                   culturesPanel.Contains("[Metric: Knowledge Curiosities collected — NOT technologies]", StringComparison.Ordinal) &&
                   culturesPanel.Contains("[Metric: Animals hunted / units defeated]", StringComparison.Ordinal),
                $"FB#1 Era 0 cultures panel must explain Neolithic stars & Knowledge Curiosities metric. Got:\n{culturesPanel}");

            // (c) FB#2: Era 0 [L2.3] & view_panel(tab="economy") honestly surface per-army Tribe Food / v0.6.9 note (no fabricated FoodStock)
            Assert(neoPrompt.Contains("Neolithic Tribe Food: accumulates per nomadic army", StringComparison.Ordinal) &&
                   neoPrompt.Contains("Bridge v0.6.9", StringComparison.Ordinal),
                $"FB#2 Era 0 [L2.3] must include transparent Neolithic Tribe Food note.");
            string econPanel = EnginePanelInspector.InspectPanel(neoView, "economy", null);
            Assert(econPanel.Contains("Era 0 Neolithic Food Note", StringComparison.Ordinal) &&
                   econPanel.Contains("Army.GrowthStock", StringComparison.Ordinal),
                $"FB#2 Era 0 economy panel must explain per-army GrowthStock status honestly. Got:\n{econPanel}");

            // (d) Manual 01 documents Era 0 orientation mapping & stays within <=900 chars/line
            string m01 = File.ReadAllText(Path.Combine(V065RepoRoot, "manuals", "01_neolithic_and_era_evolution.md"));
            Assert(m01.Contains("Knowledge Star** (`Scientist` orientation = Neolithic Knowledge Curiosities", StringComparison.Ordinal) &&
                   m01.Contains("Army.GrowthStock", StringComparison.Ordinal),
                "FB#1/#2 manuals/01 must map Era 0 Knowledge Star (Scientist) to Curiosities and document per-Army GrowthStock.");

            // (e) Era 1+ regression guard: Era 0 Neolithic prose must NOT leak into Era 1+ panels/prompts
            var era1View = BuildBaseEra1View();
            string era1Econ = EnginePanelInspector.InspectPanel(era1View, "economy", null);
            string era1Cult = EnginePanelInspector.InspectPanel(era1View, "cultures", null);
            Assert(!era1Econ.Contains("Era 0 Neolithic Food Note", StringComparison.Ordinal) &&
                   !era1Cult.Contains("Era 0 Neolithic Rule", StringComparison.Ordinal),
                "Era 0 Neolithic notices must not appear in Era 1+ panels.");
        });

        Run("286. Match 5 Patrol #2 / Patrol #135 (FB#3): Symmetric [!CLIFF] Across Odd/Even Rows & Bridge v0.6.8 Mountain RidgeBitmask + Zero Cloud FoW Leak", () =>
        {
            const int W = 76;
            int Idx(int c, int r) => r * W + c;

            var v = BuildBaseEra1View();
            v.Meta.WorldWidth = W;
            v.Meta.WorldHeight = 43;
            v.Meta.WorldWrap = true;
            v.Map.ExploredTerritories = new List<TerritoryCompleteState>
            {
                new() { TerritoryIndex = 41, OwnerEmpireIndex = -1, AnyClaimableTile = true, SettleInfluenceCost = 3f },
                new() { TerritoryIndex = 46, OwnerEmpireIndex = -1, AnyClaimableTile = true, SettleInfluenceCost = 3f }
            };

            // Reproduce BOTH:
            // (1) Odd/even elevation cliff pair: (39,11) [odd, Elev=5] NW <-> (39,12) [even, Elev=7] SE
            // (2) Real Bridge v0.6.8 shifted TileInfo.HasRidge mountain pairs from Match 5 T4 E3:
            //     - (40,19) [Mountain, Elev=7, RidgeBitmask=41] has Bridge raw E:(41,19) HasRidge=true & bogus NE:(41,20)[CLOUD] HasRidge=true
            //     - (41,19) [RockyField, Elev=6, RidgeBitmask=0] has Bridge raw W:(40,19) HasRidge=false
            //     - (39,18) [Mountain, Elev=7, RidgeBitmask=3] E-> (40,18) [Mountain, Elev=7, RidgeBitmask=21] W-> (raw asymmetric!)
            // (3) Non-mountain one-sided synthetic HasRidge=true between (38,11) and (38,12) (both RidgeBitmask=0, |ΔElev|=1)
            v.Map.ExploredHexTiles = new List<HexTileCompleteState>
            {
                new()
                {
                    TileIndex = Idx(39, 11), Column = 39, Row = 11, TerritoryIndex = 41, Elevation = 5, RidgeBitmask = 0,
                    TerrainType = "TerrainType_WoodLand", MovementType = "Ground", MovementCost = 1f, NodeFlags = "CanGoThrough, Stoppable",
                    VisibilityState = "ExploredFogged", BaseFims = new FimsDto { Industry = 1 },
                    Neighbors = new List<HexNeighborEdgeDto>
                    {
                        new() { Direction = "NW", TileIndex = Idx(39, 12), Column = 39, Row = 12, HasRidge = false },
                        new() { Direction = "W",  TileIndex = Idx(38, 11), Column = 38, Row = 11, HasRidge = false },
                        new() { Direction = "SW", TileIndex = Idx(39, 10), Column = 39, Row = 10, HasRidge = true, CrossesRiver = true } // Unexplored cloud!
                    }
                },
                new()
                {
                    TileIndex = Idx(39, 12), Column = 39, Row = 12, TerritoryIndex = 41, Elevation = 7, RidgeBitmask = 0,
                    TerrainType = "TerrainType_StoneField", MovementType = "Ground", MovementCost = 1f, NodeFlags = "CanGoThrough, Stoppable",
                    VisibilityState = "ExploredFogged", BaseFims = new FimsDto { Industry = 1 },
                    Neighbors = new List<HexNeighborEdgeDto>
                    {
                        new() { Direction = "SE", TileIndex = Idx(39, 11), Column = 39, Row = 11, HasRidge = false },
                        new() { Direction = "W",  TileIndex = Idx(38, 12), Column = 38, Row = 12, HasRidge = false }
                    }
                },
                new()
                {
                    TileIndex = Idx(38, 11), Column = 38, Row = 11, TerritoryIndex = 41, Elevation = 6, RidgeBitmask = 0,
                    TerrainType = "TerrainType_Prairie", MovementType = "Ground", MovementCost = 1f, NodeFlags = "CanGoThrough, Stoppable",
                    VisibilityState = "ExploredFogged", BaseFims = new FimsDto { Food = 2 },
                    Neighbors = new List<HexNeighborEdgeDto>
                    {
                        new() { Direction = "E",  TileIndex = Idx(39, 11), Column = 39, Row = 11, HasRidge = false },
                        new() { Direction = "NW", TileIndex = Idx(38, 12), Column = 38, Row = 12, HasRidge = true } // One-sided synthetic non-mountain flag
                    }
                },
                new()
                {
                    TileIndex = Idx(38, 12), Column = 38, Row = 12, TerritoryIndex = 41, Elevation = 7, RidgeBitmask = 0,
                    TerrainType = "TerrainType_StoneField", MovementType = "Ground", MovementCost = 1f, NodeFlags = "CanGoThrough, Stoppable",
                    VisibilityState = "ExploredFogged", BaseFims = new FimsDto { Industry = 1 },
                    Neighbors = new List<HexNeighborEdgeDto>
                    {
                        new() { Direction = "E",  TileIndex = Idx(39, 12), Column = 39, Row = 12, HasRidge = false },
                        new() { Direction = "SE", TileIndex = Idx(38, 11), Column = 38, Row = 11, HasRidge = false } // Reverse side false -> must symmetrize!
                    }
                },
                new()
                {
                    TileIndex = Idx(39, 18), Column = 39, Row = 18, TerritoryIndex = 46, Elevation = 7, RidgeBitmask = 3,
                    TerrainType = "TerrainType_Mountain", MovementType = "Mountain", MovementCost = -1f, NodeFlags = "None",
                    VisibilityState = "ExploredFogged", BaseFims = new FimsDto { Industry = 3 },
                    Neighbors = new List<HexNeighborEdgeDto>
                    {
                        new() { Direction = "E", TileIndex = Idx(40, 18), Column = 40, Row = 18, HasRidge = true }
                    }
                },
                new()
                {
                    TileIndex = Idx(40, 18), Column = 40, Row = 18, TerritoryIndex = 46, Elevation = 7, RidgeBitmask = 21,
                    TerrainType = "TerrainType_Mountain", MovementType = "Mountain", MovementCost = -1f, NodeFlags = "None",
                    VisibilityState = "ExploredFogged", BaseFims = new FimsDto { Industry = 3 },
                    Neighbors = new List<HexNeighborEdgeDto>
                    {
                        new() { Direction = "W",  TileIndex = Idx(39, 18), Column = 39, Row = 18, HasRidge = false },
                        new() { Direction = "NE", TileIndex = Idx(40, 19), Column = 40, Row = 19, HasRidge = false }
                    }
                },
                new()
                {
                    TileIndex = Idx(40, 19), Column = 40, Row = 19, TerritoryIndex = 46, Elevation = 7, RidgeBitmask = 41,
                    TerrainType = "TerrainType_Mountain", MovementType = "Mountain", MovementCost = -1f, NodeFlags = "None",
                    VisibilityState = "ExploredFogged", BaseFims = new FimsDto { Industry = 3 },
                    Neighbors = new List<HexNeighborEdgeDto>
                    {
                        new() { Direction = "E",  TileIndex = Idx(41, 19), Column = 41, Row = 19, HasRidge = true },
                        new() { Direction = "NE", TileIndex = Idx(41, 20), Column = 41, Row = 20, HasRidge = true }, // Unexplored cloud! Must render [CLOUD], NEVER [!CLIFF]
                        new() { Direction = "SW", TileIndex = Idx(40, 18), Column = 40, Row = 18, HasRidge = false }
                    }
                },
                new()
                {
                    TileIndex = Idx(41, 19), Column = 41, Row = 19, TerritoryIndex = 46, Elevation = 6, RidgeBitmask = 0,
                    TerrainType = "TerrainType_RockyField", MovementType = "Ground", MovementCost = 1f, NodeFlags = "CanGoThrough, Stoppable",
                    VisibilityState = "ExploredFogged", BaseFims = new FimsDto { Industry = 2 },
                    Neighbors = new List<HexNeighborEdgeDto>
                    {
                        new() { Direction = "W",  TileIndex = Idx(40, 19), Column = 40, Row = 19, HasRidge = false },
                        new() { Direction = "NW", TileIndex = Idx(41, 20), Column = 41, Row = 20, HasRidge = false }
                    }
                }
            };

            string elevOut = LiveMapDatabase.ExecuteMapHex(v, 39, 11, null, null, 2);
            Assert(elevOut.Contains("always symmetric on both endpoints when both hexes are explored", StringComparison.Ordinal) &&
                   elevOut.Contains("intentionally directional", StringComparison.Ordinal),
                $"FB#3 map_hex legend must clarify symmetric [!CLIFF] vs directional [RIVER]. Got:\n{elevOut}");
            string line3911 = elevOut.Split('\n').First(l => l.Contains("**(39,11)**", StringComparison.Ordinal));
            string line3912 = elevOut.Split('\n').First(l => l.Contains("**(39,12)**", StringComparison.Ordinal));
            string line3811 = elevOut.Split('\n').First(l => l.Contains("**(38,11)**", StringComparison.Ordinal));
            string line3812 = elevOut.Split('\n').First(l => l.Contains("**(38,12)**", StringComparison.Ordinal));
            Assert(line3911.Contains("NW:(39,12)[!CLIFF]", StringComparison.Ordinal) &&
                   line3912.Contains("SE:(39,11)[!CLIFF]", StringComparison.Ordinal),
                $"FB#3 odd/even elevation cliff (39,11)<->(39,12) must be symmetric on both endpoints.\n39,11: {line3911}\n39,12: {line3912}");
            Assert(line3911.Contains("SW:(39,10)[CLOUD]", StringComparison.Ordinal) &&
                   !line3911.Contains("SW:(39,10)[RIVER]", StringComparison.Ordinal) &&
                   !line3911.Contains("SW:(39,10)[!CLIFF]", StringComparison.Ordinal),
                $"FB#3 FoW guard: unexplored cloud neighbor (39,10) must ALWAYS render [CLOUD] and NEVER [!CLIFF] or [RIVER]. Got:\n{line3911}");
            Assert(line3811.Contains("NW:(38,12)[!CLIFF]", StringComparison.Ordinal) &&
                   line3812.Contains("SE:(38,11)[!CLIFF]", StringComparison.Ordinal),
                $"FB#3 one-sided non-mountain HasRidge must symmetrize across both explored endpoints.\n38,11: {line3811}\n38,12: {line3812}");

            string mtnOut = LiveMapDatabase.ExecuteMapHex(v, 40, 19, null, null, 2);
            string line3918 = mtnOut.Split('\n').First(l => l.Contains("**(39,18)**", StringComparison.Ordinal));
            string line4018 = mtnOut.Split('\n').First(l => l.Contains("**(40,18)**", StringComparison.Ordinal));
            string line4019 = mtnOut.Split('\n').First(l => l.Contains("**(40,19)**", StringComparison.Ordinal));
            string line4119 = mtnOut.Split('\n').First(l => l.Contains("**(41,19)**", StringComparison.Ordinal));
            Assert(line4019.Contains("E:(41,19)[!CLIFF]", StringComparison.Ordinal) &&
                   line4119.Contains("W:(40,19)[!CLIFF]", StringComparison.Ordinal) &&
                   line3918.Contains("E:(40,18)[!CLIFF]", StringComparison.Ordinal) &&
                   line4018.Contains("W:(39,18)[!CLIFF]", StringComparison.Ordinal) &&
                   line4019.Contains("SW:(40,18)[!CLIFF]", StringComparison.Ordinal) &&
                   line4018.Contains("NE:(40,19)[!CLIFF]", StringComparison.Ordinal),
                $"FB#3 Mountain RidgeBitmask pairs must emit symmetric [!CLIFF] on both explored sides.\n39,18: {line3918}\n40,18: {line4018}\n40,19: {line4019}\n41,19: {line4119}");
            Assert(line4019.Contains("NE:(41,20)[CLOUD]", StringComparison.Ordinal) &&
                   !line4019.Contains("NE:(41,20)[!CLIFF]", StringComparison.Ordinal),
                $"FB#3 FoW guard: Mountain RidgeBitmask must NEVER mask unexplored cloud NE:(41,20) with [!CLIFF]. Got:\n{line4019}");

            // Fallback path (Neighbors empty): odd/even symmetry & mountain symmetry + FoW cloud safety
            foreach (var hx in v.Map.ExploredHexTiles) hx.Neighbors.Clear();
            string fbMtnOut = LiveMapDatabase.ExecuteMapHex(v, 40, 19, null, null, 1);
            string fb4019 = fbMtnOut.Split('\n').First(l => l.Contains("**(40,19)**", StringComparison.Ordinal));
            string fb4119 = fbMtnOut.Split('\n').First(l => l.Contains("**(41,19)**", StringComparison.Ordinal));
            Assert(fb4019.Contains("E:(41,19)[!CLIFF]", StringComparison.Ordinal) &&
                   fb4119.Contains("W:(40,19)[!CLIFF]", StringComparison.Ordinal) &&
                   fb4019.Contains("NE:(41,20)[CLOUD]", StringComparison.Ordinal) &&
                   !fb4019.Contains("NE:(41,20)[!CLIFF]", StringComparison.Ordinal),
                $"FB#3 fallback neighbor synthesis must preserve symmetric mountain [!CLIFF] and [CLOUD] FoW safety.\n40,19: {fb4019}\n41,19: {fb4119}");
        });

        Run("287. Match 5 Patrol #3 (FB#4): city_queue malformed JSON object/array in scalar item or items[] rejects with InvalidArguments (not UnknownConstructible) & schema documents single-item + items[]", () =>
        {
            var cqSpec = TurnToolCatalog.AllSpecs["city_queue"];
            Assert(cqSpec.ShortDescription.Contains("item(+x,y)", StringComparison.OrdinalIgnoreCase) &&
                   cqSpec.ShortDescription.Contains("items=[", StringComparison.OrdinalIgnoreCase),
                $"FB#4: city_queue description must explicitly document both single-item and items[] shapes. Got: {cqSpec.ShortDescription}");

            var view = BuildBaseEra1View();
            view.Meta.EmpireIndex = 1;
            view.Meta.Turn = 9;
            view.Meta.WorldWidth = 76;
            view.Meta.WorldHeight = 40;
            view.Meta.WorldWrap = true;
            view.Meta.BridgeVersion = "0.6.8";
            view.Settlements = new List<SettlementCompleteState>
            {
                new()
                {
                    SettlementGuid = 764UL,
                    Name = "Harappa",
                    Status = "City",
                    IsAbleToProduce = true,
                    MainTerritoryIndex = 28,
                    AttachedTerritoryIndices = new List<int> { 28 },
                    AvailableConstructions = new List<AvailableConstructionDto>
                    {
                        new()
                        {
                            DefinitionName = "Extension_Base_Industry",
                            LocalizedName = "Makers Quarter",
                            Category = "District",
                            IsAvailable = true,
                            FailureFlags = "None",
                            ValidPlacementTiles = new List<DistrictPlacementOptionDto>
                            {
                                new() { TileIndex = 10 * 76 + 61, Column = 61, Row = 10, TerritoryIndex = 28, HasExactEngineBreakdown = true }
                            }
                        }
                    }
                }
            };
            view.Map.ExploredTerritories = new List<TerritoryCompleteState>
            {
                new() { TerritoryIndex = 28, Name = "Harappa", OwnerEmpireIndex = 1, SettlementGuid = 764UL, SettlementStatus = "City" }
            };
            view.Map.ExploredHexTiles = new List<HexTileCompleteState>
            {
                new() { TileIndex = 10 * 76 + 61, Column = 61, Row = 10, TerritoryIndex = 28, VisibilityState = "LiveVisible", TerrainType = "TerrainType_Prairie", NodeFlags = "CanGoThrough, Stoppable" }
            };

            var handler = new EditableQueueToolHandler();
            var ctx = new ToolSessionContext(9, 1, new ArenaMatchConfig(), null!, null!, null!);

            // Exact malformed call from Match 5 Turn 9 E1 (minimax-m4): nested object inside scalar `item`
            var badScalarOutcome = handler.ExecuteAsync(
                ctx,
                new LlmToolCall { Id = "c_bad1", Name = "city_queue", ArgumentsJson = "{}" },
                cqSpec,
                new Dictionary<string, string>
                {
                    ["cityId"] = "764",
                    ["item"] = "{\"item\":[\"Extension_Base_Industry\",\"61\",\"10\"],\"op\":\"add\"}"
                },
                view,
                CancellationToken.None).GetAwaiter().GetResult();
            Assert(!badScalarOutcome.Succeeded &&
                   badScalarOutcome.ErrorCode == "InvalidArguments" &&
                   !badScalarOutcome.Feedback.Contains("UnknownConstructible", StringComparison.Ordinal) &&
                   badScalarOutcome.Feedback.Contains("items=[", StringComparison.Ordinal),
                $"FB#4: nested JSON object in `item` must fail with InvalidArguments, not UnknownConstructible. Got ({badScalarOutcome.ErrorCode}): {badScalarOutcome.Feedback}");

            // Malformed `items` array with non-string `"item"` property
            var badArrayOutcome = handler.ExecuteAsync(
                ctx,
                new LlmToolCall { Id = "c_bad2", Name = "city_queue", ArgumentsJson = "{}" },
                cqSpec,
                new Dictionary<string, string>
                {
                    ["cityId"] = "764",
                    ["op"] = "add",
                    ["items"] = "[{\"item\":[\"Extension_Base_Industry\",\"61\",\"10\"]}]"
                },
                view,
                CancellationToken.None).GetAwaiter().GetResult();
            Assert(!badArrayOutcome.Succeeded &&
                   badArrayOutcome.ErrorCode == "InvalidArguments",
                $"FB#4: malformed `items[]` entry must fail with InvalidArguments. Got ({badArrayOutcome.ErrorCode}): {badArrayOutcome.Feedback}");

            // Valid single-item shape AND valid `items[]` shape both pass argument parsing (reaching missing-coords on a district without x,y, NEVER InvalidArguments)
            var okSingleParse = handler.ExecuteAsync(
                ctx,
                new LlmToolCall { Id = "c_ok1", Name = "city_queue", ArgumentsJson = "{}" },
                cqSpec,
                new Dictionary<string, string>
                {
                    ["cityId"] = "764",
                    ["op"] = "add",
                    ["item"] = "Extension_Base_Industry"
                },
                view,
                CancellationToken.None).GetAwaiter().GetResult();
            Assert(okSingleParse.ErrorCode == "MissingCoordinates",
                $"FB#4: valid single-item `item` must pass parser and reach placement check (MissingCoordinates). Got ({okSingleParse.ErrorCode}): {okSingleParse.Feedback}");

            var okArrayParse = handler.ExecuteAsync(
                ctx,
                new LlmToolCall { Id = "c_ok2", Name = "city_queue", ArgumentsJson = "{}" },
                cqSpec,
                new Dictionary<string, string>
                {
                    ["cityId"] = "764",
                    ["op"] = "add",
                    ["items"] = "[{\"item\":\"Extension_Base_Industry\"}]"
                },
                view,
                CancellationToken.None).GetAwaiter().GetResult();
            Assert(okArrayParse.ErrorCode == "MissingCoordinates",
                $"FB#4: valid `items[]` entry must pass parser and reach placement check (MissingCoordinates). Got ({okArrayParse.ErrorCode}): {okArrayParse.Feedback}");
        });

        Run("288. Match 5 Patrol #3 (FB#5/#6/#7): Anti-Cheat BaseFims Science FoW plug for unrevealed strategic deposits, settler_found DontHaveSettlerAbility preflight & found_outpost rejection diagnostics", () =>
        {
            const int W = 76;
            int Idx(int c, int r) => r * W + c;

            var view = BuildBaseEra1View();
            view.Meta.EmpireIndex = 3;
            view.Meta.Turn = 10;
            view.Meta.WorldWidth = W;
            view.Meta.WorldHeight = 40;
            view.Meta.WorldWrap = true;
            view.Meta.BridgeVersion = "0.6.8";
            view.EraAndCulture.CurrentEraIndex = 1;
            view.Economy.InfluenceStock = 34f;
            view.Economy.Resources = new List<EmpireResourceStateDto>
            {
                new() { Name = "Resource01", LocalizedName = "Copper", IsStrategic = true, HasAppeared = true }
            };
            view.Military.OwnArmies = new List<ArmyCompleteState>
            {
                new()
                {
                    ArmyGuid = 708UL,
                    OwnerEmpireIndex = 3,
                    Column = 43,
                    Row = 21,
                    TileIndex = Idx(43, 21),
                    TerritoryIndex = 44,
                    MovementSpeed = 4f,
                    AvailableUnitTags = new List<string> { "CannotTargetSeafaring:EveryUnit" },
                    Units = new List<UnitCompleteState>
                    {
                        new() { UnitGuid = 709UL, DefinitionName = "LandUnit_Era1_Common_Scouts", MovementRatio = 0.5f, LandSpeed = 4f }
                    }
                },
                new()
                {
                    ArmyGuid = 999UL,
                    OwnerEmpireIndex = 3,
                    Column = 44,
                    Row = 22,
                    TileIndex = Idx(44, 22),
                    TerritoryIndex = 44,
                    MovementSpeed = 4f,
                    AvailableUnitTags = new List<string> { "Settler:AtLeastOne" },
                    Units = new List<UnitCompleteState>
                    {
                        new() { UnitGuid = 1001UL, DefinitionName = "LandUnit_Era4_Common_Settler", MovementRatio = 1f, LandSpeed = 4f }
                    }
                }
            };
            view.Map.ExploredTerritories = new List<TerritoryCompleteState>
            {
                new() { TerritoryIndex = 44, Name = "Menkib", OwnerEmpireIndex = -1, AnyClaimableTile = true, SettleInfluenceCost = 31f },
                new() { TerritoryIndex = 42, Name = "Babylon", OwnerEmpireIndex = 0, SettlementGuid = 821UL, SettlementStatus = "City" }
            };
            view.Map.ExploredHexTiles = new List<HexTileCompleteState>
            {
                // (43,21) & (43,22): Unrevealed future-era strategic deposits leaking BaseFims.Science=2 from AI.WorldSnapshot
                new() { TileIndex = Idx(43, 21), Column = 43, Row = 21, TerritoryIndex = 44, VisibilityState = "LiveVisible", TerrainType = "TerrainType_WoodLand", Elevation = 5, MovementType = "Ground", NodeFlags = "CanGoThrough, Stoppable", BaseFims = new FimsDto { Industry = 1f, Science = 2f } },
                new() { TileIndex = Idx(43, 22), Column = 43, Row = 22, TerritoryIndex = 44, VisibilityState = "LiveVisible", TerrainType = "TerrainType_Forest", Elevation = 4, MovementType = "Ground", NodeFlags = "CanGoThrough, Stoppable", BaseFims = new FimsDto { Industry = 2f, Science = 2f } },
                // Normal blank sibling tiles in Terr#44 (Science=0)
                new() { TileIndex = Idx(44, 22), Column = 44, Row = 22, TerritoryIndex = 44, VisibilityState = "LiveVisible", TerrainType = "TerrainType_Forest", Elevation = 4, MovementType = "Ground", NodeFlags = "CanGoThrough, Stoppable", BaseFims = new FimsDto { Industry = 2f, Science = 0f } },
                new() { TileIndex = Idx(44, 23), Column = 44, Row = 23, TerritoryIndex = 44, VisibilityState = "LiveVisible", TerrainType = "TerrainType_WoodLand", Elevation = 4, MovementType = "Ground", NodeFlags = "CanGoThrough, Stoppable", BaseFims = new FimsDto { Industry = 1f, Science = 0f } },
                // (42,21): REVEALED Copper deposit -> must preserve S:2
                new() { TileIndex = Idx(42, 21), Column = 42, Row = 21, TerritoryIndex = 44, VisibilityState = "LiveVisible", TerrainType = "TerrainType_WoodLand", Elevation = 4, MovementType = "Ground", NodeFlags = "CanGoThrough, Stoppable", ResourceDepositName = "Resource01", PoiName = "POI_ResourceDeposit01", BaseFims = new FimsDto { Industry = 1f, Science = 2f } },
                // (44,21): Natural Wonder -> must preserve S:2
                new() { TileIndex = Idx(44, 21), Column = 44, Row = 21, TerritoryIndex = 44, VisibilityState = "LiveVisible", TerrainType = "TerrainType_WoodLand", Elevation = 4, MovementType = "Ground", NodeFlags = "CanGoThrough, Stoppable", NaturalWonderName = "NaturalWonder_LakeBaikal", BaseFims = new FimsDto { Food = 1f, Science = 2f } },
                // Claimed Terr#42 where ALL Forest tiles have +2 Science from a city infrastructure -> must preserve S:2
                new() { TileIndex = Idx(40, 21), Column = 40, Row = 21, TerritoryIndex = 42, VisibilityState = "LiveVisible", TerrainType = "TerrainType_Forest", Elevation = 4, MovementType = "Ground", NodeFlags = "CanGoThrough, Stoppable", BaseFims = new FimsDto { Industry = 2f, Science = 2f } },
                new() { TileIndex = Idx(41, 21), Column = 41, Row = 21, TerritoryIndex = 42, VisibilityState = "LiveVisible", TerrainType = "TerrainType_Forest", Elevation = 4, MovementType = "Ground", NodeFlags = "CanGoThrough, Stoppable", BaseFims = new FimsDto { Industry = 2f, Science = 2f } }
            };

            view.Map.ExploredHexTiles[0].Neighbors = new()
            {
                new() { Direction = "W", TileIndex = Idx(42, 21), Column = 42, Row = 21, IsExploitable = true },
                new() { Direction = "E", TileIndex = Idx(44, 21), Column = 44, Row = 21, IsExploitable = true },
                new() { Direction = "NW", TileIndex = Idx(43, 22), Column = 43, Row = 22, IsExploitable = true },
                new() { Direction = "NE", TileIndex = Idx(44, 22), Column = 44, Row = 22, IsExploitable = true }
            };
            string hexOut = LiveMapDatabase.ExecuteMapHex(view, 43, 21, null, null, 3);
            string line4321 = hexOut.Split('\n').First(l => l.Contains("**(43,21)**", StringComparison.Ordinal));
            string line4322 = hexOut.Split('\n').First(l => l.Contains("**(43,22)**", StringComparison.Ordinal));
            string line4221 = hexOut.Split('\n').First(l => l.Contains("**(42,21)**", StringComparison.Ordinal));
            string line4421 = hexOut.Split('\n').First(l => l.Contains("**(44,21)**", StringComparison.Ordinal));
            string line4021 = hexOut.Split('\n').First(l => l.Contains("**(40,21)**", StringComparison.Ordinal));

            Assert(line4321.Contains("Base:[I:+1]", StringComparison.Ordinal) && !line4321.Contains("Base:[I:+1, S:+2]", StringComparison.Ordinal),
                $"FB#5/#6 Anti-Cheat FoW Plug: unrevealed deposit (43,21) must strip leaked BaseFims S:+2. Got:\n{line4321}");
            Assert(line4322.Contains("Base:[I:+2]", StringComparison.Ordinal) && !line4322.Contains("Base:[I:+2, S:+2]", StringComparison.Ordinal),
                $"FB#5/#6 Anti-Cheat FoW Plug: unrevealed deposit (43,22) must strip leaked BaseFims S:+2. Got:\n{line4322}");
            // 7HexOutpostSum on (43,21) includes revealed Copper (42,21) (+2 S) and NW (44,21) (+2 S) = S:+4, NOT S:+8 (which would include leaked (43,21) & (43,22))!
            Assert(line4321.Contains("S:+4", StringComparison.Ordinal) && !line4321.Contains("S:+8", StringComparison.Ordinal) && !line4321.Contains("S:+6", StringComparison.Ordinal),
                $"FB#5/#6 Anti-Cheat FoW Plug: 7HexOutpostSum must include revealed Copper+NW (S:+4) and exclude unrevealed deposit leaks on (43,21)/(43,22). Got:\n{line4321}");
            Assert(line4221.Contains("Base:[I:+1, S:+2]", StringComparison.Ordinal),
                $"FB#5/#6: revealed Copper deposit (42,21) must preserve legitimate Base:[I:+1, S:+2]. Got:\n{line4221}");
            Assert(line4421.Contains("Base:[F:+1, S:+2]", StringComparison.Ordinal),
                $"FB#5/#6: Natural Wonder (44,21) must preserve legitimate Base:[F:+1, S:+2]. Got:\n{line4421}");
            Assert(line4021.Contains("Base:[I:+2, S:+2]", StringComparison.Ordinal),
                $"FB#5/#6: territory-wide Forest Science bonus in claimed Terr#42 must preserve Base:[I:+2, S:+2]. Got:\n{line4021}");

            // 2. settler_found preflight: reject Scouts with DontHaveSettlerAbility, allow genuine Settler-tag army
            var scoutSettlerCmd = new GameActionCommandDto
            {
                ActionType = "use_settler_ability",
                Parameters = new Dictionary<string, string> { ["armyGuid"] = "708", ["tileIndex"] = Idx(43, 21).ToString() }
            };
            string? scoutErr = SimulationOrderToolHandler.ValidateAgainstLiveState(scoutSettlerCmd, view);
            Assert(scoutErr != null &&
                   scoutErr.Contains("ERROR [DontHaveSettlerAbility]", StringComparison.Ordinal) &&
                   scoutErr.Contains("found_outpost", StringComparison.Ordinal),
                $"FB#5/#6: settler_found on Era 1 Scouts must reject with DontHaveSettlerAbility and direct to found_outpost. Got: {scoutErr}");

            var realSettlerCmd = new GameActionCommandDto
            {
                ActionType = "use_settler_ability",
                Parameters = new Dictionary<string, string> { ["armyGuid"] = "999", ["tileIndex"] = Idx(44, 22).ToString() }
            };
            string? realSettlerErr = SimulationOrderToolHandler.ValidateAgainstLiveState(realSettlerCmd, view);
            Assert(realSettlerErr == null,
                $"FB#5/#6: settler_found on genuine Settler-tag army must pass preflight. Got: {realSettlerErr}");

            // 3. found_outpost opaque Invalid enrichment: live context + Scouts confirmation + alternative land hexes (zero FoW leak!)
            var settleCmd = new GameActionCommandDto
            {
                ActionType = "found_outpost",
                Parameters = new Dictionary<string, string> { ["armyGuid"] = "708", ["tileIndex"] = Idx(43, 21).ToString() }
            };
            string enhanced = SimulationOrderToolHandler.EnhanceBridgeError(
                settleCmd,
                "Order OrderArmySettle returned Invalid: engine rejected the order.",
                view);
            Assert(enhanced.Contains("LiveSettleContext:", StringComparison.Ordinal) &&
                   enhanced.Contains("including Scouts", StringComparison.Ordinal) &&
                   enhanced.Contains("tile-specific", StringComparison.Ordinal) &&
                   enhanced.Contains("(44,22)", StringComparison.Ordinal) &&
                   !enhanced.Contains("Iron", StringComparison.OrdinalIgnoreCase) &&
                   !enhanced.Contains("Uranium", StringComparison.OrdinalIgnoreCase),
                $"FB#5/#6: found_outpost Invalid enrichment must surface live context, Scouts rule, tile-specific note, and FoW-safe alt hexes. Got:\n{enhanced}");
        });
    }
}
