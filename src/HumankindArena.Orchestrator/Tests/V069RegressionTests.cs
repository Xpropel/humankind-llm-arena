using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunV069RegressionTests(Action<string, Action> Run)
    {
        Run("289. V069 FB#8: Mid-Turn ActiveBattle Alert + Telemetry Card on Newly Mounted battle_command + Single Read-Only Pre-Refresh + Own Confirmation and Visible Preview Scope + [L2.9] All-Locked & Foreign Locked=True", () =>
        {
            const int W = 76;
            int Idx(int c, int r) => r * W + c;

            // (a) Turn-start snapshot: NO active battle yet, unlocked own army & visible foreign army
            var before = BuildBaseEra1View();
            before.Meta.BridgeVersion = "0.6.9";
            before.Meta.EmpireIndex = 0;
            before.Meta.Turn = 14;
            before.Military.OwnArmies = new List<ArmyCompleteState>
            {
                new()
                {
                    ArmyGuid = 700UL, OwnerEmpireIndex = 0, Column = 30, Row = 18, TileIndex = Idx(30, 18),
                    TerritoryIndex = 12, MovementSpeed = 4f, CombatStrength = 45f, IsLocked = false, ViewerBattleSlot = -1,
                    Units = new List<UnitCompleteState>
                    {
                        new() { UnitGuid = 701UL, DefinitionName = "LandUnit_Era1_Common_Scouts", LocalizedName = "Scouts", CombatStrength = 15f, HealthRatio = 1f, MovementRatio = 1f },
                        new() { UnitGuid = 702UL, DefinitionName = "LandUnit_Era1_Common_Warriors", LocalizedName = "Warriors", CombatStrength = 30f, HealthRatio = 1f, MovementRatio = 1f }
                    }
                }
            };
            before.Military.VisibleForeignArmies = new List<ArmyCompleteState>
            {
                new()
                {
                    ArmyGuid = 800UL, OwnerEmpireIndex = 2, Column = 31, Row = 18, TileIndex = Idx(31, 18),
                    TerritoryIndex = 12, CombatStrength = 38f, HealthRatio = 0.9f, IsLocked = false, ViewerBattleSlot = -1,
                    Units = new List<UnitCompleteState>
                    {
                        new() { UnitGuid = 801UL, DefinitionName = "LandUnit_Era1_Common_Warriors", LocalizedName = "Warriors", CombatStrength = 38f, HealthRatio = 0.9f }
                    }
                }
            };

            var ctx = new ToolSessionContext(14, 0, new ArenaMatchConfig(), null!, null!, null!);
            ctx.SeedMidTurnAlertBaseline(before);

            // (b) Mid-turn simultaneous battle erupts (State=Confirmation, both armies now Locked=True)
            var after = BuildBaseEra1View();
            after.Meta.BridgeVersion = "0.6.9";
            after.Meta.EmpireIndex = 0;
            after.Meta.Turn = 14;
            after.Military.OwnArmies = new List<ArmyCompleteState>
            {
                new()
                {
                    ArmyGuid = 700UL, OwnerEmpireIndex = 0, Column = 30, Row = 18, TileIndex = Idx(30, 18),
                    TerritoryIndex = 12, MovementSpeed = 4f, CombatStrength = 45f, IsLocked = true, ViewerBattleSlot = 0,
                    Units = new List<UnitCompleteState>
                    {
                        new() { UnitGuid = 701UL, DefinitionName = "LandUnit_Era1_Common_Scouts", LocalizedName = "Scouts", CombatStrength = 15f, HealthRatio = 1f, MovementRatio = 1f },
                        new() { UnitGuid = 702UL, DefinitionName = "LandUnit_Era1_Common_Warriors", LocalizedName = "Warriors", CombatStrength = 30f, HealthRatio = 1f, MovementRatio = 1f }
                    }
                }
            };
            after.Military.VisibleForeignArmies = new List<ArmyCompleteState>
            {
                new()
                {
                    ArmyGuid = 800UL, OwnerEmpireIndex = 2, Column = 31, Row = 18, TileIndex = Idx(31, 18),
                    TerritoryIndex = 12, CombatStrength = 38f, HealthRatio = 0.9f, IsLocked = true, ViewerBattleSlot = 0,
                    Units = new List<UnitCompleteState>
                    {
                        new() { UnitGuid = 801UL, DefinitionName = "LandUnit_Era1_Common_Warriors", LocalizedName = "Warriors", CombatStrength = 38f, HealthRatio = 0.9f }
                    }
                }
            };
            var battle = new BattleCompleteState
            {
                BattleGuid = 9901UL,
                ViewerBattleSlot = 0,
                BattleType = "Standard",
                BattleState = "Confirmation",
                IsFinished = false,
                CurrentRound = 0,
                MaximumRoundCount = 6,
                AttackerEmpireIndex = 2,
                DefenderEmpireIndex = 0,
                AttackerMainArmyGuid = 800UL,
                DefenderMainArmyGuid = 700UL,
                AttackerConfirmationReady = true,
                DefenderConfirmationReady = false,
                CanHumanInstantResolve = true,
                AttackerRetreatFailures = "ForeignOnlyFlag",
                DefenderRetreatFailures = "None"
            };
            after.Military.ActiveBattles = new List<BattleCompleteState> { battle };

            // 1. Mid-turn simultaneous battle eruption emits [LIVE SIMULTANEOUS-TURN ACTIVE BATTLE ALERT] with full telemetry
            string alert = ctx.BuildSimultaneousMidTurnAlertIfChanged(after);
            Assert(alert.Contains("[LIVE SIMULTANEOUS-TURN ACTIVE BATTLE ALERT]", StringComparison.Ordinal) &&
                   alert.Contains("battleId=\"9901\"", StringComparison.Ordinal) &&
                   alert.Contains("State=`Confirmation`", StringComparison.Ordinal) &&
                   alert.Contains("CanHumanInstantResolve=`True`", StringComparison.Ordinal) &&
                   alert.Contains("YourConfirmReady=`False`", StringComparison.Ordinal) &&
                   !alert.Contains("ConfirmReady=(Atk=", StringComparison.Ordinal) &&
                   alert.Contains("battle_command", StringComparison.Ordinal),
                $"FB#8: mid-turn battle eruption must emit full simultaneous battle alert + telemetry. Got:\n{alert}");
            // Idempotent when state hasn't changed
            Assert(string.IsNullOrEmpty(ctx.BuildSimultaneousMidTurnAlertIfChanged(after)),
                "FB#8: identical battle state on subsequent check must not re-fire duplicate alert.");

            // 2. FormatNewlyMountedToolsNotice appends [HARD LOCK] + telemetry card when battle_command newly mounts without prior alert
            var prevPal = TurnToolCatalog.EvaluateDynamicPalette(before, new HashSet<string>());
            var nextPal = TurnToolCatalog.EvaluateDynamicPalette(after, new HashSet<string>());
            string? mountNoticeNoAlert = EmpireTurnToolSession.FormatNewlyMountedToolsNotice(prevPal, nextPal, after, alreadyEmittedRoundAlerts: string.Empty);
            Assert(!string.IsNullOrEmpty(mountNoticeNoAlert) &&
                   mountNoticeNoAlert.Contains("`battle_command`", StringComparison.Ordinal) &&
                   mountNoticeNoAlert.Contains("[HARD LOCK | Active Battle]", StringComparison.Ordinal) &&
                   mountNoticeNoAlert.Contains("battleId=\"9901\"", StringComparison.Ordinal) &&
                   mountNoticeNoAlert.Contains("CanHumanInstantResolve=`True`", StringComparison.Ordinal),
                $"FB#8: newly mounted battle_command must carry full [HARD LOCK] + telemetry card. Got:\n{mountNoticeNoAlert}");
            // Deduplicates when round alert already reported battleId="9901"
            string? mountNoticeDedup = EmpireTurnToolSession.FormatNewlyMountedToolsNotice(prevPal, nextPal, after, alreadyEmittedRoundAlerts: alert);
            Assert(!string.IsNullOrEmpty(mountNoticeDedup) &&
                   !mountNoticeDedup.Contains("[HARD LOCK | Active Battle]", StringComparison.Ordinal),
                $"FB#8: FormatNewlyMountedToolsNotice must avoid duplicating battle card already emitted by midTurnAlert. Got:\n{mountNoticeDedup}");

            // 3. Single read-only tool call (view_panel / battle_preview) qualifies for pre-read live refresh
            var singleMilitaryRead = new List<LlmToolCall> { new() { Id = "r1", Name = "view_panel", ArgumentsJson = "{\"tab\":\"military\"}" } };
            var singlePreviewRead = new List<LlmToolCall> { new() { Id = "r2", Name = "battle_preview", ArgumentsJson = "{\"armyId\":\"700\",\"targetArmyId\":\"800\"}" } };
            Assert(EmpireTurnToolSession.IsAllReadOnlyExecutionGroup(singleMilitaryRead) &&
                   EmpireTurnToolSession.ShouldRefreshLiveViewBeforeReadOnlyGroup(before, singleMilitaryRead),
                "FB#8: single view_panel(military) call with visible foreign armies must trigger pre-read live refresh.");
            Assert(EmpireTurnToolSession.IsAllReadOnlyExecutionGroup(singlePreviewRead) &&
                   EmpireTurnToolSession.ShouldRefreshLiveViewBeforeReadOnlyGroup(before, singlePreviewRead),
                "FB#8: single battle_preview call with visible foreign armies must trigger pre-read live refresh.");

            // 4. Even archived rows carrying both sides' flags may display only this player's response.
            string panel = EnginePanelInspector.InspectPanel(after, "military", null);
            Assert(panel.Contains("YourConfirmReady=`False`") && panel.Contains("YourRetreatFlags=`None`") &&
                !panel.Contains("ForeignOnlyFlag") && !panel.Contains("ConfirmReady=(Atk="),
                "Archived confirmation or withdrawal data crossed seats.");
            var locks = MandatoryDecisionService.EvaluateAll(after);
            var battleLock = locks.First(x => x.Category == "ActiveBattle");
            Assert(battleLock.DetailedGatePrompt.Contains("Telemetry:", StringComparison.Ordinal) &&
                   battleLock.DetailedGatePrompt.Contains("YourConfirmReady=`False`", StringComparison.Ordinal) &&
                   battleLock.DetailedGatePrompt.Contains("CanHumanInstantResolve=`True`", StringComparison.Ordinal),
                $"FB#8: MandatoryDecisionService DetailedGatePrompt must embed FormatBattleTelemetryLine. Got:\n{battleLock.DetailedGatePrompt}");

            // The local filter checks ownership and sight. Only the game evaluates this army's lock.
            var preview = new BattlePreviewRequestDto { ArmyGuid = 700UL, TargetArmyGuid = 800UL };
            var own = after.Military.OwnArmies[0];
            Assert(!InspectionAndMetaToolHandler.TryPreflightBattlePreview(after,own,preview).IsBlocked,
                "A visible target must reach the engine even when the army is locked.");
            var visible = after.Military.VisibleForeignArmies;
            after.Military.VisibleForeignArmies = new();
            var hidden = InspectionAndMetaToolHandler.TryPreflightBattlePreview(after,own,preview);
            Assert(hidden.IsBlocked && hidden.ErrorCode == "BattlePreviewNotVisible" &&
                !EnginePanelInspector.FormatBattleTelemetryLine(battle,after).Contains("800"),
                "A stale army ID was exposed or accepted after sight was lost.");
            after.Military.VisibleForeignArmies = visible;

            // 5. [L2.9] prompt: all-locked own armies must NOT falsely claim 'All unlocked armies currently have 0.0 MP', and foreign army prints Locked=True
            var (l29Prompt, _) = TurnPromptAssembler.Assemble(after, new ManualRepository(Path.Combine(V065RepoRoot, "manuals")));
            Assert(!l29Prompt.Contains("All unlocked armies currently have `0.0` MP", StringComparison.Ordinal) &&
                   l29Prompt.Contains("All own armies are currently `Locked=True`", StringComparison.Ordinal),
                $"FB#8: [L2.9] with all own armies locked must report Locked=True (not 0.0 MP).");
            Assert(l29Prompt.Contains("targetId=\"800\"", StringComparison.Ordinal) &&
                   l29Prompt.Contains(", Locked=True", StringComparison.Ordinal),
                $"FB#8: [L2.9] VisibleForeignArmies row must append `, Locked=True` when fa.IsLocked is true.");
        });

        Run("290. V069 FB#9: Non-Merchant City Deposits Route via QUEUE_IN_CITY + city_queue (No develop_deposit Mount/InfTotal/READY), While Merchant City & Non-Merchant Camp Keep develop_deposit", () =>
        {
            const int W = 76;
            int Idx(int c, int r) => r * W + c;

            EmpireCompleteHumanView MakeDepositView(string settlementStatus, string affinityOrientation)
            {
                var v = BuildBaseEra1View();
                v.Meta.BridgeVersion = "0.6.9";
                v.EraAndCulture.AffinityOrientation = affinityOrientation;
                v.Economy.InfluenceStock = 100f;
                v.Settlements = new List<SettlementCompleteState>
                {
                    new()
                    {
                        SettlementGuid = 844UL,
                        Name = "Memphis",
                        Status = settlementStatus,
                        IsCapital = settlementStatus == "City",
                        IsAbleToProduce = settlementStatus == "City",
                        Column = 61,
                        Row = 26,
                        TileIndex = Idx(61, 26),
                        MainTerritoryIndex = 33,
                        AttachedTerritoryIndices = new List<int> { 33 },
                        AvailableConstructions = new List<AvailableConstructionDto>
                        {
                            new()
                            {
                                DefinitionName = "Extension_Base_Luxury",
                                LocalizedName = "Artisans Quarter",
                                Category = "District",
                                ProductionCost = 50f,
                                IsAvailable = true,
                                FailureFlags = "None"
                            },
                            new()
                            {
                                DefinitionName = "Extension_Base_Strategic01",
                                LocalizedName = "Copper Mine",
                                Category = "District",
                                ProductionCost = 65f,
                                IsAvailable = true,
                                FailureFlags = "None"
                            }
                        },
                        DepositDevelopmentOptions = new List<DepositDevelopmentOptionDto>
                        {
                            new()
                            {
                                DepositIndex = 11, TileIndex = Idx(62, 26), Column = 62, Row = 26, TerritoryIndex = 33,
                                ResourceName = "Resource14", NormalizedResourceId = "Luxury14", LocalizedResourceName = "Tea",
                                ExtractorDefinitionName = "Extension_Base_Luxury",
                                IsAvailable = true, ExtractionUnlocked = true, CanDevelopNow = true,
                                InfluenceInstantCost = 30f, InfluenceBuyoutCost = 87f, InfluenceTotalCost = 117f,
                                RecommendedAction = "develop_deposit(x=62,y=26)"
                            },
                            new()
                            {
                                DepositIndex = 12, TileIndex = Idx(63, 26), Column = 63, Row = 26, TerritoryIndex = 33,
                                ResourceName = "Resource01", NormalizedResourceId = "Strategic01", LocalizedResourceName = "Copper",
                                ExtractorDefinitionName = "Extension_Base_Strategic01",
                                IsAvailable = true, ExtractionUnlocked = true, CanDevelopNow = false,
                                BlockReason = "InsufficientInfluence",
                                InfluenceInstantCost = 40f, InfluenceBuyoutCost = 100f, InfluenceTotalCost = 140f,
                                RecommendedAction = "develop_deposit(x=63,y=26)"
                            },
                            new()
                            {
                                DepositIndex = 13, TileIndex = Idx(64, 26), Column = 64, Row = 26, TerritoryIndex = 33,
                                ResourceName = "Resource03", NormalizedResourceId = "Strategic03", LocalizedResourceName = "Iron",
                                ExtractorDefinitionName = "Extension_Base_Strategic03",
                                IsAvailable = false, ExtractionUnlocked = false, CanDevelopNow = false,
                                BlockReason = "TechLocked", FullFailureFlags = "MissingTechnology",
                                RecommendedAction = "research Ironworking"
                            }
                        }
                    }
                };
                v.Map.ExploredTerritories = new List<TerritoryCompleteState>
                {
                    new() { TerritoryIndex = 33, Name = "Memphis", OwnerEmpireIndex = 0, SettlementGuid = 844UL, SettlementStatus = settlementStatus }
                };
                v.Map.ExploredHexTiles = new List<HexTileCompleteState>
                {
                    new() { TileIndex = Idx(61, 26), Column = 61, Row = 26, TerritoryIndex = 33, VisibilityState = "LiveVisible", TerrainType = "TerrainType_Prairie", NodeFlags = "CanGoThrough, Stoppable" },
                    new() { TileIndex = Idx(62, 26), Column = 62, Row = 26, TerritoryIndex = 33, VisibilityState = "LiveVisible", TerrainType = "TerrainType_Prairie", NodeFlags = "CanGoThrough, Stoppable" }
                };
                return v;
            }

            foreach (string status in new[]{"City","Camp"})
            foreach (string affinity in new[]{"Merchant","Builder"})
            {
                var v=MakeDepositView(status,affinity);
                v.Meta.BridgeVersion="0.6.17";
                var rows=v.Settlements.Single(c=>c.SettlementGuid==844).DepositDevelopmentOptions;
                foreach (var d in rows) { d.CanDevelopNow=null;d.BlockReason=null;d.RecommendedAction=null;d.IsInSettlementCatalog=true; }
                rows[0].CanBuyWithMoney=false;rows[0].CanBuyWithInfluence=true;
                rows[1].CanBuyWithMoney=true;rows[1].CanBuyWithInfluence=false;
                rows[1].MoneyTotalExact=0m;
                Assert(ActionAvailabilityEvaluator.EvaluateToolAvailability("develop_deposit",v).IsAvailable,"Own deposit tool unavailable.");
                string detail=EnginePanelInspector.FormatDepositDevelopmentOptionsLines(v.Settlements[0],v);
                Assert(detail.Contains("Money=yes total=0") && detail.Contains("Influence=no") &&
                    detail.Contains("Extension_Base_Luxury") && detail.Contains("Extension_Base_Strategic01"),
                    $"The {affinity} {status} view must carry both currency options and exact names. {detail}");
                var display=EnginePanelInspector.InspectPanel(v,"cities","844");
                Assert(display.Contains("Extension_Base_Luxury") && display.Contains("Extension_Base_Strategic01"),
                    "The cities view dropped a listed extractor.");
                string prompt=TurnPromptAssembler.Assemble(v,new ManualRepository(Path.Combine(V065RepoRoot,"manuals"))).Item1;
                Assert(prompt.Contains("develop_deposit") && !prompt.Contains("develop_deposit(x=62,y=26)"),
                    "Prompt must not choose a settlement, currency or affinity automatically.");
                var args=new Dictionary<string,string>{{"x","62"},{"y","26"},{"op","buyout"},{"cityId","844"},
                    {"item","Extension_Base_Luxury"},{"currency","Influence"}};
                var purchase=SimulationOrderToolHandler.TranslateToBridgeCommand("p","develop_deposit",args,v);
                Assert(purchase.Cmd?.ActionType=="buyout_available_construction" &&
                    purchase.Cmd.Parameters["currency"]=="Influence","An affinity replaced the requested purchase.");
                args.Remove("currency");
                Assert(SimulationOrderToolHandler.TranslateToBridgeCommand("p","develop_deposit",args,v).Cmd==null,
                    "A payment currency was guessed.");
            }
        });

        Run("291. V069 #2: Own Nomadic TribeFood Rendering (12/20) Across [L2.3], Economy, Military & [L2.9], Legacy -1f Fallback, and Zero Foreign TribeFood Leak", () =>
        {
            var neo = BuildBaseEra1View();
            neo.Meta.BridgeVersion = "0.6.9";
            neo.Meta.Turn = 3;
            neo.Meta.GameSpeedMultiplier = 0.5f;
            neo.EraAndCulture.CurrentEraIndex = 0;
            neo.EraAndCulture.CurrentFactionName = "Civilization_Era0_DefaultTribe";
            neo.EraAndCulture.CurrentFactionLocalizedName = "Neolithic Tribe";
            neo.EraAndCulture.AffinityOrientation = string.Empty;
            neo.Settlements.Clear();
            neo.Economy.CityCountingTowardCap = 0;
            neo.Military.OwnArmies = new List<ArmyCompleteState>
            {
                new()
                {
                    ArmyGuid = 708UL, OwnerEmpireIndex = 0, Column = 21, Row = 15, TileIndex = 15 * 76 + 21,
                    TerritoryIndex = 3, MovementSpeed = 4f, CombatStrength = 10f, IsNomadic = true,
                    NomadicGrowthStock = 12f, NomadicGrowthLimit = 20f,
                    Units = new List<UnitCompleteState>
                    {
                        new() { UnitGuid = 709UL, DefinitionName = "LandUnit_Era0_Tribe", LocalizedName = "Tribe", CombatStrength = 10f, HealthRatio = 1f, MovementRatio = 1f }
                    }
                }
            };
            neo.Military.VisibleForeignArmies = new List<ArmyCompleteState>
            {
                new()
                {
                    ArmyGuid = 909UL, OwnerEmpireIndex = 1, Column = 22, Row = 15, TileIndex = 15 * 76 + 22,
                    TerritoryIndex = 3, CombatStrength = 10f, HealthRatio = 1f, IsNomadic = true,
                    NomadicGrowthStock = 18f, NomadicGrowthLimit = 20f,
                    Units = new List<UnitCompleteState>
                    {
                        new() { UnitGuid = 910UL, DefinitionName = "LandUnit_Era0_Tribe", LocalizedName = "Tribe", CombatStrength = 10f, HealthRatio = 1f }
                    }
                }
            };

            var (prompt, _) = TurnPromptAssembler.Assemble(neo, new ManualRepository(Path.Combine(V065RepoRoot, "manuals")));
            string econPanel = EnginePanelInspector.InspectPanel(neo, "economy", null);
            string milPanel = EnginePanelInspector.InspectPanel(neo, "military", null);

            Assert(prompt.Contains("TribeFood=12/20", StringComparison.Ordinal) &&
                   prompt.Contains("TribeFood=`12/20`", StringComparison.Ordinal),
                $"V069 #2: Era 0 prompt ([L2.3] & [L2.9]) must render own nomadic TribeFood 12/20.");
            Assert(econPanel.Contains("Era 0 Neolithic Food Note", StringComparison.Ordinal) &&
                   econPanel.Contains("TribeFood=12/20", StringComparison.Ordinal),
                $"V069 #2: Era 0 economy panel must display live own nomadic TribeFood 12/20. Got:\n{econPanel}");
            Assert(milPanel.Contains("TribeFood=`12/20`", StringComparison.Ordinal),
                $"V069 #2: military panel must display own nomadic TribeFood=`12/20`. Got:\n{milPanel}");

            // Strict anti-cheat FoW guard: foreign army MUST NEVER expose TribeFood (18/20) on any surface!
            Assert(!prompt.Contains("18/20", StringComparison.Ordinal) &&
                   !econPanel.Contains("18/20", StringComparison.Ordinal) &&
                   !milPanel.Contains("18/20", StringComparison.Ordinal),
                "V069 #2 Anti-Cheat: foreign nomadic army NomadicGrowthStock (18/20) must NEVER render on any panel or prompt!");

            // Legacy / unpopulated (-1f) fallback still degrades cleanly without printing negative numbers
            neo.Military.OwnArmies[0].NomadicGrowthStock = -1f;
            neo.Military.OwnArmies[0].NomadicGrowthLimit = -1f;
            var (legacyPrompt, _) = TurnPromptAssembler.Assemble(neo, new ManualRepository(Path.Combine(V065RepoRoot, "manuals")));
            string legacyEcon = EnginePanelInspector.InspectPanel(neo, "economy", null);
            string legacyMil = EnginePanelInspector.InspectPanel(neo, "military", null);
            Assert(!legacyPrompt.Contains("TribeFood=", StringComparison.Ordinal) &&
                   !legacyMil.Contains("TribeFood=", StringComparison.Ordinal) &&
                   legacyEcon.Contains("Era 0 Neolithic Food Note", StringComparison.Ordinal) &&
                   !legacyEcon.Contains("-1/", StringComparison.Ordinal),
                "V069 #2: -1f NomadicGrowthStock/Limit must degrade gracefully without printing TribeFood or -1.");
        });

        Run("292. Visible wildlife and rewards stay separate at every era and in the manual", () =>
        {
            var myArmy = new ArmyCompleteState { ArmyGuid = 703UL, OwnerEmpireIndex = 3, Column = 65, Row = 27, CombatStrength = 10f };
            var deerPreview = new BattlePreviewDto
            {
                Succeeded = true, IsValid = true, BattleTileIndex = 28 * 76 + 66, BattleColumn = 66, BattleRow = 28,
                DefenderKind = "Army", DefenderGuid = 765UL,
                Attacker = new BattleGroupPreviewDto
                {
                    EmpireIndex = 3, MainCombatStrength = 10f,
                    Units = new List<BattlePreviewUnitDto> { new() { UnitDefinitionName = "LandUnit_Era0_Common_Tribesmen", LocalizedName = "Tribe", CombatStrength = 10f, HealthRatio = 1f } }
                },
                Defender = new BattleGroupPreviewDto
                {
                    EmpireIndex = 72, MainCombatStrength = 8f,
                    Units = new List<BattlePreviewUnitDto> { new() { UnitDefinitionName = "LandUnit_Era0_Common_Deers", LocalizedName = "Deer", CombatStrength = 8f, HealthRatio = 1f } }
                }
            };

            foreach(int era in new[]{0,1,5})
            {
                var v=BuildBaseEra1View();
                v.Meta.BridgeVersion=ArenaRelease.Current; v.Meta.EmpireIndex=3;v.Meta.NumberOfMajorEmpires=4;
                v.EraAndCulture.CurrentEraIndex=era;
                v.Military.OwnArmies=[myArmy]; v.Map.HexTilesIncluded=false;
                var contact=new ArmyCompleteState{ArmyGuid=765UL,OwnerEmpireIndex=72,
                    Units=[new(){DefinitionName="LandUnit_Era0_Common_Deers"}]};
                v.Military.VisibleForeignArmies=[contact];
                string Read()=>InspectionAndMetaToolHandler.FormatBattlePreviewResult(v,myArmy,deerPreview,703UL);
                string unknown=Read();
                Assert(!unknown.Contains("Wildlife") && !unknown.Contains("Independent People") && !unknown.Contains("Hostile/Unmet"),
                    "An English suffix or outlying numeric owner slot manufactured a classification.");
                contact.IsAnimal=false; contact.IsMinorEmpireArmy=false;
                Assert(!Read().Contains("Wildlife"),"The native negative was ignored.");
                contact.IsAnimal=true; contact.Units[0].DefinitionName="Mod_Creature";
                deerPreview.Defender!.Units[0].UnitDefinitionName="Mod_Creature";
                string result=Read();
                Assert(result.Contains("Visible target · Wildlife (IsAnimal=True)") &&
                    !result.Contains("grants unit XP") && !result.Contains("TribeFood") &&
                    !result.Contains("Hunter Star") && !result.Contains("Warmonger Era Star credit"),
                    "A visible wildlife flag was lost or an unobserved reward was predicted.");
                contact.ArmyGuid++;
                Assert(!Read().Contains("IsAnimal=True"),"A different formation supplied an action-specific flag.");
                contact.ArmyGuid=765;
                contact.OwnerEmpireIndex=71;
                Assert(!Read().Contains("IsAnimal=True"),"The incorrect owner supplied the wildlife tag.");
                contact.OwnerEmpireIndex=72;
                v.Military.VisibleForeignArmies.Add(contact);
                Assert(!Read().Contains("IsAnimal=True"),"An ambiguous contact was used for an action.");
                v.Military.VisibleForeignArmies.RemoveAt(1);
                v.Map.HexTilesIncluded=true;v.Map.ExploredHexTiles.Clear();
                Assert(!Read().Contains("IsAnimal=True"),"A missing map contact supplied the action tag.");
            }
            string m03 = File.ReadAllText(Path.Combine(V065RepoRoot, "manuals", "03_military_movement_and_combat_commander.md"));
            Assert(m03.Contains("A battle preview provides no guaranteed XP") && !m03.Contains("wildlife grants unit XP only"),
                "The manual promised awards that were never in the preview.");
        });

        Run("293. Match 6 Patrol #3 / Patrol #139 (FB#2): city_queue Stray XML/Angle-Bracket Markup (<item>Extension_Base_Luxury) Rejects with InvalidArguments (Not UnknownConstructible) While Clean DefinitionName & items[] Pass", () =>
        {
            var cqSpec = TurnToolCatalog.AllSpecs["city_queue"];
            var view = BuildBaseEra1View();
            view.Meta.EmpireIndex = 1;
            view.Meta.Turn = 11;
            view.Meta.WorldWidth = 76;
            view.Meta.WorldHeight = 43;
            view.Meta.BridgeVersion = "0.6.9";
            view.Settlements = new List<SettlementCompleteState>
            {
                new()
                {
                    SettlementGuid = 815UL,
                    Name = "Memphis",
                    Status = "City",
                    IsAbleToProduce = true,
                    MainTerritoryIndex = 28,
                    AttachedTerritoryIndices = new List<int> { 28 },
                    AvailableConstructions = new List<AvailableConstructionDto>
                    {
                        new()
                        {
                            DefinitionName = "Extension_Base_Luxury",
                            LocalizedName = "Artisans Quarter",
                            Category = "District",
                            ProductionCost = 45f,
                            IsAvailable = true,
                            FailureFlags = "None",
                            ValidPlacementTiles = new List<DistrictPlacementOptionDto>
                            {
                                new() { TileIndex = 13 * 76 + 44, Column = 44, Row = 13, TerritoryIndex = 28, HasExactEngineBreakdown = true }
                            }
                        }
                    }
                }
            };
            view.Map.ExploredTerritories = new List<TerritoryCompleteState>
            {
                new() { TerritoryIndex = 28, Name = "Memphis", OwnerEmpireIndex = 1, SettlementGuid = 815UL, SettlementStatus = "City" }
            };
            view.Map.ExploredHexTiles = new List<HexTileCompleteState>
            {
                new() { TileIndex = 13 * 76 + 44, Column = 44, Row = 13, TerritoryIndex = 28, VisibilityState = "LiveVisible", TerrainType = "TerrainType_Prairie", NodeFlags = "CanGoThrough, Stoppable" }
            };

            var handler = new EditableQueueToolHandler();
            var ctx = new ToolSessionContext(11, 1, new ArenaMatchConfig(), null!, null!, null!);

            // Exact malformed raw payload from Match 6 Turn 11 E1 Round 3 (minimax-m4):
            // {"cityId": "815", "item": "<item>Extension_Base_Luxury", "x": 44, "y": 13, "op": "add"}
            var xmlScalarOut = handler.ExecuteAsync(
                ctx,
                new LlmToolCall { Id = "c_xml1", Name = "city_queue", ArgumentsJson = "{}" },
                cqSpec,
                new Dictionary<string, string>
                {
                    ["cityId"] = "815",
                    ["op"] = "add",
                    ["item"] = "<item>Extension_Base_Luxury",
                    ["x"] = "44",
                    ["y"] = "13"
                },
                view,
                CancellationToken.None).GetAwaiter().GetResult();
            Assert(!xmlScalarOut.Succeeded &&
                   xmlScalarOut.ErrorCode == "InvalidArguments" &&
                   !xmlScalarOut.Feedback.Contains("UnknownConstructible", StringComparison.Ordinal) &&
                   xmlScalarOut.Feedback.Contains("XML/angle-bracket markup", StringComparison.Ordinal) &&
                   xmlScalarOut.Feedback.Contains("<item>Extension_Base_Luxury", StringComparison.Ordinal),
                $"FB#2: stray XML tag `<item>Extension_Base_Luxury` in scalar `item` must fail with InvalidArguments, NOT UnknownConstructible. Got ({xmlScalarOut.ErrorCode}): {xmlScalarOut.Feedback}");

            // Same XML markup inside `items[]` object or string must also fail with InvalidArguments (symmetric across all shapes)
            var xmlArrObjOut = handler.ExecuteAsync(
                ctx,
                new LlmToolCall { Id = "c_xml2", Name = "city_queue", ArgumentsJson = "{}" },
                cqSpec,
                new Dictionary<string, string>
                {
                    ["cityId"] = "815",
                    ["op"] = "add",
                    ["items"] = "[{\"item\":\"<item>Extension_Base_Luxury\",\"x\":44,\"y\":13}]"
                },
                view,
                CancellationToken.None).GetAwaiter().GetResult();
            Assert(!xmlArrObjOut.Succeeded && xmlArrObjOut.ErrorCode == "InvalidArguments",
                $"FB#2: stray XML tag inside `items[0].item` must fail with InvalidArguments. Got ({xmlArrObjOut.ErrorCode}): {xmlArrObjOut.Feedback}");

            // Clean `Extension_Base_Luxury` (both scalar and `items[]`) parses cleanly & reaches placement validation (MissingCoordinates when x,y omitted)
            var cleanScalarOut = handler.ExecuteAsync(
                ctx,
                new LlmToolCall { Id = "c_ok_s", Name = "city_queue", ArgumentsJson = "{}" },
                cqSpec,
                new Dictionary<string, string> { ["cityId"] = "815", ["op"] = "add", ["item"] = "Extension_Base_Luxury" },
                view,
                CancellationToken.None).GetAwaiter().GetResult();
            Assert(cleanScalarOut.ErrorCode == "MissingCoordinates",
                $"FB#2: clean DefinitionName `Extension_Base_Luxury` must pass parser (expected MissingCoordinates without x,y, got {cleanScalarOut.ErrorCode}): {cleanScalarOut.Feedback}");

            var cleanArrOut = handler.ExecuteAsync(
                ctx,
                new LlmToolCall { Id = "c_ok_a", Name = "city_queue", ArgumentsJson = "{}" },
                cqSpec,
                new Dictionary<string, string> { ["cityId"] = "815", ["op"] = "add", ["items"] = "[{\"item\":\"Extension_Base_Luxury\"}]" },
                view,
                CancellationToken.None).GetAwaiter().GetResult();
            Assert(cleanArrOut.ErrorCode == "MissingCoordinates",
                $"FB#2: clean `items=[{{\"item\":\"Extension_Base_Luxury\"}}]` must pass parser (expected MissingCoordinates without x,y, got {cleanArrOut.ErrorCode}): {cleanArrOut.Feedback}");
        });

        Run("294. V069 Patrol #141 (FB#3): Humanize AffinityActionFailureFlags.NotEnoughWonderCulturalStock as InsufficientInfluence across [L2.3], cultures panel, tool gate, and validator", () =>
        {
            // Exact Match 6 Turn 17 Empire 0 (Harappans) snapshot: InfluenceStock=31 < InfluenceCost=32
            var view = BuildBaseEra1View();
            view.Meta.BridgeVersion = "0.6.9";
            view.Meta.Turn = 17;
            view.Meta.EmpireIndex = 0;
            view.Economy.InfluenceStock = 31f;
            view.Economy.InfluenceNet = 27f;
            view.EraAndCulture.CurrentEraIndex = 1;
            view.EraAndCulture.CurrentFactionName = "Civilization_Era1_HarappanCivilization";
            view.EraAndCulture.CurrentFactionLocalizedName = "Harappans";
            view.EraAndCulture.AffinityOrientation = "Farmer";
            view.EraAndCulture.AffinityStatus = new Dictionary<string, string>
            {
                ["Orientation"] = "Farmer",
                ["Ability"] = "agrarian_steal_pop (Greener Pastures)",
                ["CooldownTurns"] = "0",
                ["InfluenceCost"] = "32",
                ["FailureFlags"] = "NoCitySelected",
                ["CityEligibility"] = "824:NotEnoughWonderCulturalStock"
            };
            view.Settlements = new List<SettlementCompleteState>
            {
                new() { SettlementGuid = 824UL, Name = "Harappa", Status = "City", MainTerritoryIndex = 43, Population = 7 }
            };

            var (avail17, reason17) = ActionAvailabilityEvaluator.EvaluateToolAvailability("use_affinity", view);
            Assert(!avail17 &&
                   reason17.Contains("NoEligibleAffinityCityTarget", StringComparison.Ordinal) &&
                   reason17.Contains("InsufficientInfluence(31/32 Inf", StringComparison.Ordinal) &&
                   reason17.Contains("raw=NotEnoughWonderCulturalStock", StringComparison.Ordinal),
                $"FB#3: use_affinity gate must humanize NotEnoughWonderCulturalStock to InsufficientInfluence(31/32 Inf). Got avail={avail17}, reason={reason17}");

            var (prompt17, _) = TurnPromptAssembler.Assemble(view, new ManualRepository(Path.Combine(TestProjectRoot, "manuals")));
            Assert(prompt17.Contains("824:InsufficientInfluence(31/32 Inf; raw=NotEnoughWonderCulturalStock)", StringComparison.Ordinal) &&
                   prompt17.Contains("Harappa(cityId=824):InsufficientInfluence(31/32 Inf; raw=NotEnoughWonderCulturalStock)", StringComparison.Ordinal),
                $"FB#3: [L2.3] must humanize NotEnoughWonderCulturalStock in both CityEligibility and Target Legality. Prompt excerpt missing humanized flag.");

            string cultPanel = EnginePanelInspector.InspectPanel(view, "cultures", null);
            Assert(cultPanel.Contains("Harappa(cityId=824):InsufficientInfluence(31/32 Inf; raw=NotEnoughWonderCulturalStock)", StringComparison.Ordinal),
                $"FB#3: view_panel(cultures) must humanize NotEnoughWonderCulturalStock. Got:\n{cultPanel}");

            var affCmd = new GameActionCommandDto
            {
                ActionId = "aff_fb3",
                ActionType = "use_affinity_ability",
                Parameters = new Dictionary<string, string>
                {
                    ["ability"] = "agrarian_steal_pop",
                    ["settlementGuid"] = "824"
                }
            };
            string? valErr = SimulationOrderToolHandler.ValidateAgainstLiveState(affCmd, view);
            Assert(valErr != null &&
                   valErr.Contains("InsufficientInfluence(needs 32 Inf vs your stock 31 Inf", StringComparison.Ordinal) &&
                   valErr.Contains("NOT a Cultural Wonder requirement", StringComparison.Ordinal) &&
                   valErr.Contains("BEFORE adjacent stealable population (`NoPopulationToSteal`)", StringComparison.Ordinal),
                $"FB#3: validator must explain InsufficientInfluence & check order before NoPopulationToSteal. Got: {valErr}");

            // Exact Turn 20 Empire 0 state (InfluenceStock=62.5 >= InfluenceCost=35 -> 824:Ready)
            view.Meta.Turn = 20;
            view.Economy.InfluenceStock = 62.5f;
            view.EraAndCulture.AffinityStatus["InfluenceCost"] = "35";
            view.EraAndCulture.AffinityStatus["CityEligibility"] = "824:Ready";
            var (avail20, _) = ActionAvailabilityEvaluator.EvaluateToolAvailability("use_affinity", view);
            string target20 = EnginePanelInspector.FormatAffinityTargetAvailability(view);
            Assert(avail20 && target20.Contains("Harappa(cityId=824):READY", StringComparison.Ordinal),
                $"FB#3: once Influence is sufficient and CityEligibility=824:Ready, use_affinity must mount and show READY. Got avail={avail20}, target={target20}");
        });

        Run("295. V069 Patrol #141 (FB#4): IL-Verified 4-Track WrongEscalationStatus Diagnostics + FormatAgreementActionEffectHint + [L2.9] Non-Actionable Filtering", () =>
        {
            // Exact Match 6 Turn 20 Empire 0 -> Empire 3 (Babylonians) snapshot:
            // State=Peace, ActiveAgreements='Skirmish, ForbidNewTrade, ClosedBorder, ShareMaps'
            var view = BuildBaseEra1View();
            view.Meta.BridgeVersion = "0.6.9";
            view.Meta.Turn = 20;
            view.Meta.EmpireIndex = 0;
            var rel3 = new MajorDiplomaticRelationDto
            {
                OtherEmpireIndex = 3,
                OtherEmpireName = "Babylonians",
                OtherFactionName = "Civilization_Era1_Babylon",
                OtherEraIndex = 1,
                DiplomaticState = "Peace",
                TurnWhenStateBegun = 19,
                MyWarSupport = 50f,
                TheirWarSupport = 50f,
                ActiveAgreements = "Skirmish, ForbidNewTrade, ClosedBorder, ShareMaps",
                AvailableActions = new List<DiplomaticActionOptionDto>
                {
                    new() { Action = "DeclareSurpriseWar", IsAvailable = true, CanAfford = true, FailureFlags = "None", DestinationState = "War" },
                    new() { Action = "ProposeAllianceTreaty", IsAvailable = true, CanAfford = true, FailureFlags = "None", DestinationState = "Peace" },
                    new() { Action = "ProposeEconomicalAgreement", IsAvailable = true, CanAfford = true, FailureFlags = "None", DestinationState = "Peace" },
                    new() { Action = "ProposeInformationAgreement", IsAvailable = false, CanAfford = true, FailureFlags = "WrongEscalationStatus", DestinationState = "Peace" },
                    new() { Action = "ProposeCulturalAgreement", IsAvailable = true, CanAfford = true, FailureFlags = "None", DestinationState = "Peace" },
                    new() { Action = "ProposeMilitaryAgreement", IsAvailable = true, CanAfford = true, FailureFlags = "None", DestinationState = "Peace" },
                    new() { Action = "BreakInformationAgreement", IsAvailable = true, CanAfford = true, FailureFlags = "None", DestinationState = "Peace" }
                }
            };
            view.Diplomacy.MajorRelations = new List<MajorDiplomaticRelationDto> { rel3 };

            // (a) [L2.9] and diplomacy panel must NOT list ProposeInformationAgreement as actionable (only BreakInformationAgreement etc.)
            var (prompt20, _) = TurnPromptAssembler.Assemble(view, new ManualRepository(Path.Combine(TestProjectRoot, "manuals")));
            string dipPanel20 = EnginePanelInspector.InspectPanel(view, "diplomacy", "3");
            Assert(!prompt20.Contains("`ProposeInformationAgreement`", StringComparison.Ordinal) &&
                   prompt20.Contains("`BreakInformationAgreement`", StringComparison.Ordinal) &&
                   !dipPanel20.Contains("`ProposeInformationAgreement`", StringComparison.Ordinal) &&
                   dipPanel20.Contains("`BreakInformationAgreement`", StringComparison.Ordinal),
                $"FB#4: unavailable ProposeInformationAgreement must NEVER appear in [L2.9] or diplomacy panel actionable list.");

            // (b) Validator explains WrongEscalationStatus for Information track (Peace max = ShareMaps; ShareVision->ScientificAgreement requires Alliance)
            string? infoErr = SimulationOrderToolHandler.ValidateAgainstLiveState(new GameActionCommandDto
            {
                ActionId = "dip_info",
                ActionType = "diplomatic_action",
                Parameters = new Dictionary<string, string> { ["otherEmpireIndex"] = "3", ["action"] = "ProposeInformationAgreement" }
            }, view);
            Assert(infoErr != null &&
                   infoErr.Contains("WrongEscalationStatus", StringComparison.Ordinal) &&
                   infoErr.Contains("ShareCapitalPosition -> ShareMaps", StringComparison.Ordinal) &&
                   infoErr.Contains("ShareVision -> ScientificAgreement", StringComparison.Ordinal) &&
                   infoErr.Contains("ProposeAllianceTreaty", StringComparison.Ordinal) &&
                   infoErr.Contains("BreakInformationAgreement", StringComparison.Ordinal),
                $"FB#4: WrongEscalationStatus on ProposeInformationAgreement must explain Peace/Alliance ladder and actionable alternatives. Got: {infoErr}");

            // (c) Validator also explains WrongEscalationStatus for Cultural, Military, and Economical tracks
            rel3.ActiveAgreements = "NonAggression, AllResourceTrade, OpenBorder, ShareMaps";
            rel3.AvailableActions.Add(new DiplomaticActionOptionDto { Action = "ProposeCulturalAgreement", IsAvailable = false, CanAfford = true, FailureFlags = "WrongEscalationStatus" });
            rel3.AvailableActions.RemoveAll(a => a.Action == "ProposeCulturalAgreement" && a.IsAvailable);
            rel3.AvailableActions.RemoveAll(a => a.Action == "ProposeMilitaryAgreement" && a.IsAvailable);
            rel3.AvailableActions.Add(new DiplomaticActionOptionDto { Action = "ProposeMilitaryAgreement", IsAvailable = false, CanAfford = true, FailureFlags = "WrongEscalationStatus" });
            rel3.AvailableActions.RemoveAll(a => a.Action == "ProposeEconomicalAgreement" && a.IsAvailable);
            rel3.AvailableActions.Add(new DiplomaticActionOptionDto { Action = "ProposeEconomicalAgreement", IsAvailable = false, CanAfford = true, FailureFlags = "WrongEscalationStatus" });

            string? cultErr = SimulationOrderToolHandler.ValidateAgainstLiveState(new GameActionCommandDto
            {
                ActionId = "dip_cult",
                ActionType = "diplomatic_action",
                Parameters = new Dictionary<string, string> { ["otherEmpireIndex"] = "3", ["action"] = "ProposeCulturalAgreement" }
            }, view);
            string? milErr = SimulationOrderToolHandler.ValidateAgainstLiveState(new GameActionCommandDto
            {
                ActionId = "dip_mil",
                ActionType = "diplomatic_action",
                Parameters = new Dictionary<string, string> { ["otherEmpireIndex"] = "3", ["action"] = "ProposeMilitaryAgreement" }
            }, view);
            string? ecoErr = SimulationOrderToolHandler.ValidateAgainstLiveState(new GameActionCommandDto
            {
                ActionId = "dip_eco",
                ActionType = "diplomatic_action",
                Parameters = new Dictionary<string, string> { ["otherEmpireIndex"] = "3", ["action"] = "ProposeEconomicalAgreement" }
            }, view);

            Assert(cultErr != null && cultErr.Contains("ClosedBorder -> OpenBorder", StringComparison.Ordinal) && cultErr.Contains("EnterCity -> CulturalAgreement", StringComparison.Ordinal),
                $"FB#4: Cultural WrongEscalationStatus must show exact IL ladder. Got: {cultErr}");
            Assert(milErr != null && milErr.Contains("Skirmish -> NonAggression", StringComparison.Ordinal) && milErr.Contains("JoinBattle -> AllowHealingAndUpgrade -> ShareStealthOperation", StringComparison.Ordinal),
                $"FB#4: Military WrongEscalationStatus must show exact IL ladder. Got: {milErr}");
            Assert(ecoErr != null && ecoErr.Contains("ForbidNewTrade -> LuxuryTrade -> AllResourceTrade", StringComparison.Ordinal) && ecoErr.Contains("CheapTrade -> FreeTrade", StringComparison.Ordinal),
                $"FB#4: Economical WrongEscalationStatus must show exact IL ladder. Got: {ecoErr}");

            // (d) FormatAgreementActionEffectHint matches IL Alliance upgrades accurately
            Assert(EnginePanelInspector.FormatAgreementActionEffectHint("ProposeInformationAgreement", "ShareVision").Contains("ScientificAgreement", StringComparison.Ordinal) &&
                   EnginePanelInspector.FormatAgreementActionEffectHint("ProposeEconomicalAgreement", "CheapTrade").Contains("FreeTrade", StringComparison.Ordinal) &&
                   EnginePanelInspector.FormatAgreementActionEffectHint("ProposeCulturalAgreement", "EnterCity").Contains("CulturalAgreement", StringComparison.Ordinal) &&
                   EnginePanelInspector.FormatAgreementActionEffectHint("ProposeMilitaryAgreement", "JoinBattle").Contains("AllowHealingAndUpgrade", StringComparison.Ordinal) &&
                   EnginePanelInspector.FormatAgreementActionEffectHint("ProposeMilitaryAgreement", "AllowHealingAndUpgrade").Contains("ShareStealthOperation", StringComparison.Ordinal),
                "FB#4: FormatAgreementActionEffectHint must match IL-verified Peace/Alliance upgrade steps.");
        });

        Run("296. V069 Patrol #142 (FB#5): map_route Annotates Visible Foreign (Peace vs AtWar) & Own Army Occupancy Across Explored Steps, Destination, and BFS Fallback With Zero FoW Leak", () =>
        {
            const int W = 76;
            int Idx(int c, int r) => r * W + c;

            var view = BuildBaseEra1View();
            view.Meta.BridgeVersion = "0.6.9";
            view.Meta.Turn = 22;
            view.Meta.EmpireIndex = 1;
            view.Meta.WorldWidth = W;
            view.Meta.WorldHeight = 44;
            view.Military.ArmyMaximumSize = 4f;

            var army697 = new ArmyCompleteState
            {
                ArmyGuid = 697UL, OwnerEmpireIndex = 1, Column = 39, Row = 23, TileIndex = Idx(39, 23),
                MovementSpeed = 4f, CombatStrength = 26f,
                Units = new List<UnitCompleteState> { new() { UnitGuid = 698UL, MovementRatio = 0.25f } }
            };
            var ownArmy705 = new ArmyCompleteState
            {
                ArmyGuid = 705UL, OwnerEmpireIndex = 1, Column = 38, Row = 25, TileIndex = Idx(38, 25),
                MovementSpeed = 4f, CombatStrength = 14f,
                Units = new List<UnitCompleteState> { new() { UnitGuid = 706UL, MovementRatio = 1f } }
            };
            view.Military.OwnArmies = new List<ArmyCompleteState> { army697, ownArmy705 };

            var foreign700 = new ArmyCompleteState
            {
                ArmyGuid = 700UL, OwnerEmpireIndex = 2, Column = 39, Row = 26, TileIndex = Idx(39, 26),
                CombatStrength = 39f,
                Units = new List<UnitCompleteState>
                {
                    new() { UnitGuid = 701UL }, new() { UnitGuid = 876UL }, new() { UnitGuid = 897UL }
                }
            };
            view.Military.VisibleForeignArmies = new List<ArmyCompleteState> { foreign700 };

            var rel2 = new MajorDiplomaticRelationDto
            {
                OtherEmpireIndex = 2, OtherEmpireName = "Olmecs", DiplomaticState = "Peace", IsAtWar = false,
                ActiveAgreements = "Skirmish, LuxuryTrade, ClosedBorder, ShareMaps"
            };
            view.Diplomacy.MajorRelations = new List<MajorDiplomaticRelationDto> { rel2 };

            var routeCoords = new[] { (39, 23), (39, 24), (39, 25), (39, 26), (38, 25), (37, 25) };
            view.Map.ExploredHexTiles = routeCoords.Select(pt => new HexTileCompleteState
            {
                TileIndex = Idx(pt.Item1, pt.Item2), Column = pt.Item1, Row = pt.Item2,
                TerritoryIndex = 33, VisibilityState = "LiveVisible", TerrainType = "TerrainType_Prairie",
                Elevation = 4, MovementCost = 1f, NodeFlags = "CanGoThrough, Stoppable"
            }).ToList();

            var exploredPreview = new RoutePreviewResponseDto
            {
                Succeeded = true, ArmyGuid = 697UL, OriginTileIndex = Idx(39, 23), TargetTileIndex = Idx(37, 25),
                TotalSteps = 3, TurnsRequired = 2,
                Steps = new List<RouteStepDto>
                {
                    new() { StepIndex = 1, TileIndex = Idx(39, 26), Column = 39, Row = 26, TurnIndex = 2, EnterCostMp = 1f, RemainingMpAfter = 3f, IsExplored = true },
                    new() { StepIndex = 2, TileIndex = Idx(38, 25), Column = 38, Row = 25, TurnIndex = 2, EnterCostMp = 1f, RemainingMpAfter = 2f, IsExplored = true },
                    new() { StepIndex = 3, TileIndex = Idx(37, 25), Column = 37, Row = 25, TurnIndex = 2, EnterCostMp = 1f, RemainingMpAfter = 1f, IsExplored = true }
                }
            };

            // (a) Live engine preview: Peace intermediate foreign army + intermediate own army both annotated
            string peaceOut = LiveMapDatabase.FormatRoutePreview(view, army697, 37, 25, exploredPreview);
            Assert(peaceOut.Contains("INTERSECTS VISIBLE FOREIGN ARMY ON ROUTE", StringComparison.Ordinal) &&
                   peaceOut.Contains("[VisibleForeignArmy:700(", StringComparison.Ordinal) &&
                   peaceOut.Contains(",Peace,Str=39;intermediate—check movement and attack permissions separately)]", StringComparison.Ordinal) &&
                   !peaceOut.Contains("triggers combat") && !peaceOut.Contains("no combat") &&
                   peaceOut.Contains("[VISIBLE FOREIGN ARMY ON PATH]", StringComparison.Ordinal) &&
                   peaceOut.Contains("[OCCUPIED:OwnArmy:705(Str=14,Units=1;intermediate—pass-through only, cannot stack/stop)]", StringComparison.Ordinal) &&
                   peaceOut.Contains("**[OWN ARMY ON PATH]**", StringComparison.Ordinal),
                $"FB#5: live map_route must annotate Peace foreign army and own army on intermediate steps. Got:\n{peaceOut}");

            // (b) An observed war is relevant. It does not prove an encounter will occur.
            rel2.DiplomaticState = "War";
            rel2.IsAtWar = true;
            string warOut = LiveMapDatabase.FormatRoutePreview(view, army697, 37, 25, exploredPreview);
            Assert(warOut.Contains(",AtWar,Str=39;intermediate—at war)]", StringComparison.Ordinal) &&
                   warOut.Contains("**[VISIBLE FOREIGN ARMY ON PATH]**", StringComparison.Ordinal) &&
                   warOut.Contains("At least one owner is at war with you.") && !warOut.Contains("triggers combat", StringComparison.Ordinal),
                $"FB#5: A war must be labeled without predicting an encounter. Got:\n{warOut}");

            // (c) Destination occupied by ANOTHER OWN ARMY is caught even when live enginePreview != null
            string ownDestOut = LiveMapDatabase.FormatRoutePreview(view, army697, 38, 25, exploredPreview);
            Assert(ownDestOut.Contains("OCCUPIED BY OWN ARMY", StringComparison.Ordinal) &&
                   ownDestOut.Contains("Army `705`", StringComparison.Ordinal),
                $"FB#5: own army on destination must block preview even when enginePreview != null. Got:\n{ownDestOut}");

            // (d) Local BFS fallback (enginePreview == null) also annotates visible foreign & own intermediate armies
            rel2.DiplomaticState = "Peace";
            rel2.IsAtWar = false;
            foreign700.Column = 39;
            foreign700.Row = 24;
            foreign700.TileIndex = Idx(39, 24);
            string bfsOut = LiveMapDatabase.FormatRoutePreview(view, army697, 37, 25, null);
            Assert(bfsOut.Contains("[VisibleForeignArmy:700(", StringComparison.Ordinal) &&
                   bfsOut.Contains("INTERSECTS VISIBLE FOREIGN ARMY ON ROUTE", StringComparison.Ordinal) &&
                   bfsOut.Contains("[OCCUPIED:OwnArmy:705", StringComparison.Ordinal) &&
                   bfsOut.Contains("**[OWN ARMY ON PATH]**", StringComparison.Ordinal),
                $"FB#5: BFS fallback must annotate both visible foreign and own armies on path. Got:\n{bfsOut}");

            // (e) Zero FoW leak: when foreign army is NOT in VisibleForeignArmies (moved away or under fog),
            // map_route emits NO fabricated foreign-army tag even if hex (39,26) is ExploredFogged!
            view.Military.VisibleForeignArmies.Clear();
            view.Military.OwnArmies.Remove(ownArmy705);
            view.Map.ExploredHexTiles.First(h => h.TileIndex == Idx(39, 26)).VisibilityState = "ExploredFogged";
            string clearOut = LiveMapDatabase.FormatRoutePreview(view, army697, 37, 25, exploredPreview);
            Assert(!clearOut.Contains("VisibleForeignArmy", StringComparison.Ordinal) &&
                   !clearOut.Contains("OCCUPIED:OwnArmy", StringComparison.Ordinal) &&
                   !clearOut.Contains("INTERSECTS VISIBLE FOREIGN ARMY", StringComparison.Ordinal),
                $"FB#5: when no visible foreign/own army occupies route steps, map_route must emit zero fabricated occupancy tags. Got:\n{clearOut}");
        });
    }
}
