using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunPatrolTests_179_Plus(Action<string, Action> Run)
    {
        Run("179. Patrol #96 (FB#12-#16 + FoW Plug): Revealed POI_ResourceDeposit Normalization, Unrevealed Future-Era Strategic Suppression, City Extractors, Camp AttachCost, Speed-Scaled Affinity Cooldown & Camp Affinity Guard", () =>
        {
            // (a) FB#12 & FB#14 + CRITICAL ANTI-CHEAT FoW PLUG:
            // Simulate Bridge v0.6.3 where ExploredResourceDeposits=[] and ResourceDepositName="", while PoiName
            // holds POI_ResourceDeposit01 (Horses, HasAppeared=True), POI_ResourceDeposit12 (Sage, HasAppeared=True),
            // POI_ResourceDeposit03 (Iron, HasAppeared=False), and POI_ResourceDeposit07 (Aluminium, HasAppeared=False).
            var v = BuildBaseEra1View();
            v.Meta.WorldWidth = 76;
            v.Meta.WorldHeight = 43;
            v.Economy.InfluenceStock = 10f;
            v.Economy.Resources = new List<EmpireResourceStateDto>
            {
                new() { Name = "Strategic01", LocalizedName = "Horses", IsStrategic = true, IsDiscovered = true, HasAppeared = true, IsExtractionUnlocked = true },
                new() { Name = "Strategic02", LocalizedName = "Copper", IsStrategic = true, IsDiscovered = true, HasAppeared = true, IsExtractionUnlocked = false },
                new() { Name = "Strategic03", LocalizedName = "Iron", IsStrategic = true, IsDiscovered = true, HasAppeared = false, IsExtractionUnlocked = false },
                new() { Name = "Strategic07", LocalizedName = "Aluminium", IsStrategic = true, IsDiscovered = true, HasAppeared = false, IsExtractionUnlocked = false },
                new() { Name = "Luxury12", LocalizedName = "Sage", IsStrategic = false, IsDiscovered = true, HasAppeared = true, IsExtractionUnlocked = true }
            };
            v.Settlements[0].SettlementGuid = 818UL;
            v.Settlements[0].Name = "Memphis";
            v.Settlements[0].MainTerritoryIndex = 40;
            v.Settlements[0].AttachedTerritoryIndices = new List<int> { 40 };
            v.Settlements[0].AttachableTerritories = new List<AttachableTerritoryDto>
            {
                new() { TerritoryIndex = 31, AttachCost = 12f, CanAttachNow = true, FailureFlags = "None" }
            };
            v.Settlements[0].AvailableConstructions = new List<AvailableConstructionDto>
            {
                new() { DefinitionName = "Extension_Base_Strategic01", LocalizedName = "Horse Ranch", Category = "ExtensionDistrict", IsAvailable = true, ProductionCost = 24f, ExactTurnsToBuild = 2 },
                new() { DefinitionName = "Extension_Base_Luxury", LocalizedName = "Artisans Quarter", Category = "ExtensionDistrict", IsAvailable = true, ProductionCost = 24f, ExactTurnsToBuild = 2 }
            };
            v.Settlements.Add(new SettlementCompleteState
            {
                SettlementGuid = 1020UL,
                Name = "Bunda",
                Status = "Camp",
                Column = 31,
                Row = 10,
                TileIndex = 10 * 76 + 31,
                MainTerritoryIndex = 31,
                AttachedTerritoryIndices = new List<int> { 31 },
                EvolveCityAction = new SettlementActionDto { ActionName = "EvolveToCity", IsAvailable = true, Cost = 80f, CurrencyType = "Influence", FailureFlags = "None" }
            });
            v.Map.ExploredTerritories = new List<TerritoryCompleteState>
            {
                new() { TerritoryIndex = 40, Name = "Eltanin", OwnerEmpireIndex = 0, SettlementGuid = 818UL, SettlementStatus = "City", IsOwnedByCity = true, ExploredRatio = 0.8f, TotalTileCount = 40 },
                new() { TerritoryIndex = 31, Name = "Bunda", OwnerEmpireIndex = 0, SettlementGuid = 1020UL, SettlementStatus = "Camp", ExploredRatio = 0.8f, TotalTileCount = 35 }
            };
            v.Map.ExploredHexTiles = new List<HexTileCompleteState>
            {
                new() { TileIndex = 28 * 76 + 51, Column = 51, Row = 28, TerritoryIndex = 40, MovementType = "Ground", NodeFlags = "Stoppable", PoiName = "POI_ResourceDeposit01", BaseFims = new FimsDto { Food = 1 } },
                new() { TileIndex = 30 * 76 + 52, Column = 52, Row = 30, TerritoryIndex = 40, MovementType = "Ground", NodeFlags = "Stoppable", PoiName = "POI_ResourceDeposit12", BaseFims = new FimsDto { Money = 1 } },
                new() { TileIndex = 31 * 76 + 51, Column = 51, Row = 31, TerritoryIndex = 40, MovementType = "Ground", NodeFlags = "Stoppable", PoiName = "POI_ResourceDeposit07", BaseFims = new FimsDto { Industry = 1 } }, // UNREVEALED Aluminium!
                new() { TileIndex = 9 * 76 + 31, Column = 31, Row = 9, TerritoryIndex = 31, MovementType = "Ground", NodeFlags = "Stoppable", PoiName = "POI_ResourceDeposit02", BaseFims = new FimsDto { Industry = 1 } }, // Revealed Copper (tech-locked)
                new() { TileIndex = 14 * 76 + 31, Column = 31, Row = 14, TerritoryIndex = 31, MovementType = "Ground", NodeFlags = "Stoppable", PoiName = "POI_ResourceDeposit03", BaseFims = new FimsDto { Industry = 1 } } // UNREVEALED Iron!
            };

            // (1) map_hex promotes revealed POI_ResourceDeposit01/12 to Deposit: AND strictly suppresses unrevealed POI_ResourceDeposit07/03!
            string hex40 = LiveMapDatabase.ExecuteMapHex(v, null, null, null, territoryId: 40);
            Assert(hex40.Contains("Deposit:Horses(Strategic01") && hex40.Contains("Deposit:Sage(Luxury12") &&
                   !hex40.Contains("POI_ResourceDeposit07") && !hex40.Contains("Aluminium") &&
                   !hex40.Contains("NaturalSite:"),
                $"Patrol #96 FoW plug: map_hex must emit revealed deposits as Deposit: and NEVER leak unrevealed Aluminium/POI_ResourceDeposit*. Got:\n{hex40}");

            // (2) FB#14: map_atlas and map_pins surface revealed Strategic + Luxury deposits and suppress unrevealed Iron/Aluminium!
            string atlas = LiveMapDatabase.ExecuteMapAtlas(v, "empire", null);
            Assert(atlas.Contains("Horses(Strategic01)@(51,28)[UNBUILT]") &&
                   atlas.Contains("Sage(Luxury12)@(52,30)[UNBUILT]") &&
                   atlas.Contains("Copper(Strategic02)@(31,9)[UNBUILT]") &&
                   !atlas.Contains("Iron") && !atlas.Contains("Aluminium") && !atlas.Contains("None discovered"),
                $"FB#14 map_atlas must surface revealed Strategic/Luxury deposits and suppress unrevealed Iron/Aluminium. Got:\n{atlas}");
            string pins = LiveMapDatabase.ExecuteMapPins(v, "strategics", null);
            Assert(pins.Contains("(51,28)") && pins.Contains("Strategic01") && pins.Contains("Strategic02") && !pins.Contains("Strategic03") && !pins.Contains("Strategic07"),
                $"FB#14 map_pins(strategics) must surface revealed Horses/Copper and suppress unrevealed Iron/Aluminium. Got:\n{pins}");

            // (3) FB#12: Memphis build catalog + compact summary + map_city surface Extension_Base_Strategic01 @(51,28) & Extension_Base_Luxury @(52,30)!
            string citiesPanel = EnginePanelInspector.InspectPanel(v, "cities", null);
            Assert(citiesPanel.Contains("Horse Ranch (`Extension_Base_Strategic01`)") && citiesPanel.Contains("(51,28)") &&
                   citiesPanel.Contains("Artisans Quarter (`Extension_Base_Luxury`)") && citiesPanel.Contains("(52,30)"),
                $"FB#12 view_panel(cities) must list unlocked Horse Ranch & Artisans Quarter extractors with their deposit coordinates. Got:\n{citiesPanel}");

            string badAliasPreview = LiveMapDatabase.ExecuteMapCity(v, "818", "Extension_Extractor_Horses");
            Assert(badAliasPreview.Contains("Extension_Base_Strategic01", StringComparison.Ordinal) &&
                   badAliasPreview.Contains("Extension_Base_Luxury", StringComparison.Ordinal),
                $"FB#12 map_city unknown extractor alias must hint real extractor DefinitionNames. Got:\n{badAliasPreview}");

            // (4) FB#13: Even when Influence=10 < AttachCost=12 (attach_outpost unmounted), [L2.4] and view_panel(cities) expose AttachCost=12!
            var manuals = new ManualRepository(Path.Combine(TestProjectRoot, "manuals"));
            var (prompt, _) = TurnPromptAssembler.Assemble(v, manuals, null, null, 0);
            Assert(prompt.Contains("Attach to Adjacent City") && prompt.Contains("AttachCost=`12` Inf") && prompt.Contains("need `+2` Inf") &&
                   citiesPanel.Contains("Adjacent Attachable Outposts") && citiesPanel.Contains("AttachCost=`12` Inf"),
                $"FB#13 [L2.4] and view_panel(cities) must surface AttachCost=12 on Camp & City even when unaffordable.\nPrompt snippet check failed.");

            // (5) FB#15 + T12 E1 Camp affinity guard: Fast speed CooldownDuration=5 replaces hardcoded 10-turn/20t, and Camp target 1020 returns AffinityTargetNotACity!
            v.Meta.GameSpeedMultiplier = 0.5f;
            v.EraAndCulture.AffinityOrientation = "Scientist";
            v.EraAndCulture.AffinityStatus = new Dictionary<string, string>
            {
                ["Orientation"] = "Scientist",
                ["Ability"] = "scientist_science_mode",
                ["IsToggledOn"] = "False",
                ["CooldownTurns"] = "0",
                ["CooldownDuration"] = "5",
                ["FailureFlags"] = "None",
                ["CityEligibility"] = "818:Ready"
            };
            var (fastPrompt, _) = TurnPromptAssembler.Assemble(v, manuals, null, null, 0);
            Assert(fastPrompt.Contains("`5`-turn cooldown AFTER deactivation", StringComparison.Ordinal) &&
                   !fastPrompt.Contains("up to `20`t total cycle", StringComparison.Ordinal) &&
                   !fastPrompt.Contains("full `10`-turn cooldown", StringComparison.Ordinal),
                $"FB#15 [L2.3] must reflect live Fast-speed CooldownDuration=5 instead of hardcoded 10-turn/20t.");

            string? campAffErr = Tools.SimulationOrderToolHandler.ValidateAgainstLiveState(new GameActionCommandDto
            {
                ActionType = "use_affinity_ability",
                Parameters = new Dictionary<string, string> { ["ability"] = "scientist_science_mode", ["settlementGuid"] = "1020" }
            }, v);
            Assert(campAffErr != null && campAffErr.Contains("AffinityTargetNotACity") && campAffErr.Contains("Status=Camp") && campAffErr.Contains("818"),
                $"FB#15 City-scoped affinity on Camp 1020 must return AffinityTargetNotACity listing eligible City 818. Got: {campAffErr}");

            string ch01 = manuals.ReadChapter("01")?.MarkdownContent ?? string.Empty;
            Assert(ch01.Contains("ActiveDurationMaximum") && ch01.Contains("CooldownDuration") &&
                ch01.Contains("game speed") && !ch01.Contains("5` turns at Fast `0.5x", StringComparison.OrdinalIgnoreCase),
                "FB#15 manual 01 must use the observed mode clocks and avoid a fixed number of turns.");
            var liveClock=BuildBaseEra1View();
            liveClock.Meta.BridgeVersion="0.6.17";
            liveClock.EraAndCulture.AffinityOrientation="Scientist";
            liveClock.EraAndCulture.AffinityTargets=new(){ViewerEmpireIndex=liveClock.Meta.EmpireIndex,
                Turn=liveClock.Meta.Turn,SandboxFrame=liveClock.Meta.SandboxFrame,Ability=AffinityChoices.Scientist,
                Targets=[new(){TargetId=liveClock.Settlements[0].SettlementGuid,ToggledOn=false,CooldownTurns=0,
                    FailureFlags="None",ActiveDurationMaximum=9,CooldownDuration=7}]};
            var (clockPrompt,_)=TurnPromptAssembler.Assemble(liveClock,manuals,matchMaxTurns:600);
            Assert(clockPrompt.Contains("maximum 9t") && clockPrompt.Contains("after switch-off 7t cooldown"),
                "FB#15 the current duration and cooldown can differ even for the same speed.");

            // (6) FB#16: FormatBattleTelemetryLine surfaces engaged main armies' Str/Units during Confirmation when visible!
            v.Military.OwnArmies[0].ArmyGuid = 703UL;
            v.Military.OwnArmies[0].CombatStrength = 13f;
            v.Military.VisibleForeignArmies.Add(new ArmyCompleteState
            {
                ArmyGuid = 1059UL, OwnerEmpireIndex = 72, CombatStrength = 14f, HealthRatio = 1f,
                Units = new List<UnitCompleteState> { new() { UnitGuid = 1060UL, DefinitionName = "Unit_Era0_Deer", CombatStrength = 14f, HealthRatio = 1f } }
            });
            var confBattle = new BattleCompleteState
            {
                BattleGuid = 1138UL, BattleState = "Confirmation", CurrentRound = -1, MaximumRoundCount = 3,
                AttackerEmpireIndex = 72, DefenderEmpireIndex = 3, AttackerMainArmyGuid = 1059UL, DefenderMainArmyGuid = 703UL
            };
            string batLine = EnginePanelInspector.FormatBattleTelemetryLine(confBattle, v);
            Assert(batLine.Contains("EngagedArmies=[Atk: Army 1059(Str=14, 1u:") && batLine.Contains("Def: Army 703(Str=13, 1u:"),
                $"FB#16 Confirmation battle telemetry must surface engaged armies' strength and units when visible. Got: {batLine}");
        });

        Run("180. Patrol #97 (FB#17-#24): map_hex Move=N Legend, NoUnits Heal Territory Diagnostics, Fast-Speed Narrative Status Durations, 0-MP Adjacent-Army GoTo Diagnostics, Post-Battle Surviving Foe Truth & FoW-Safe Partial Move Stop Note", () =>
        {
            var okRes = new GameActionResultDto { Succeeded = true, OrderResponse = "Valid" };

            // (a) FB#17: map_hex header note clarifies Move=N is base terrain cost and unit traits (Scouts/Nomads) may reduce rough-terrain cost.
            var vHex = BuildBaseEra1View();
            vHex.Meta.WorldWidth = 76;
            vHex.Meta.WorldHeight = 43;
            vHex.Map.ExploredHexTiles.Add(new HexTileCompleteState
            {
                TileIndex = 10 * 76 + 30, Column = 30, Row = 10, TerritoryIndex = 31,
                TerrainType = "TerrainType_Forest", MovementCost = 2, MovementType = "Ground", NodeFlags = "Stoppable"
            });
            string hexOut = LiveMapDatabase.ExecuteMapHex(vHex, x: 30, y: 10, armyId: null, territoryId: null, radius: 1);
            Assert(hexOut.Contains("`Move=N` is base terrain movement cost") && hexOut.Contains("Scouts/Nomads") && hexOut.Contains("map_route(armyId, x, y, maxTurns)"),
                $"FB#17 map_hex header must explain Move=N base terrain cost vs unit rough-terrain traits. Got:\n{hexOut}");

            // (b) FB#18 & FB#20: NoUnits on non-empty damaged Scout Army 703 in unclaimed Terr#45 translates to concrete territory/eligibility diagnostics across panel, [L2.9], pre-flight & failure echo.
            var vHeal = BuildBaseEra1View();
            vHeal.Meta.EmpireIndex = 3;
            vHeal.Economy.MoneyStock = 120f;
            vHeal.Map.ExploredTerritories.Add(new TerritoryCompleteState { TerritoryIndex = 45, Name = "Frontier", OwnerEmpireIndex = -1, ExploredRatio = 0.6f });
            var damagedScout = new ArmyCompleteState
            {
                ArmyGuid = 703UL, OwnerEmpireIndex = 3, Column = 40, Row = 31, TileIndex = 31 * 76 + 40, TerritoryIndex = 45,
                HealthRatio = 0.36f, CombatStrength = 13f, MovementSpeed = 4f,
                CanHealNow = false, HealCost = 0f, HealFailureReason = "NoUnits", HealFailureFlags = "NoUnits",
                Units = new List<UnitCompleteState>
                {
                    new() { UnitGuid = 704UL, DefinitionName = "LandUnit_Era1_Common_Scouts", LocalizedName = "Scouts", HealthRatio = 0.36f, MovementRatio = 1f, CombatStrength = 13f }
                }
            };
            vHeal.Military.OwnArmies = new List<ArmyCompleteState> { damagedScout };
            string milPanel = EnginePanelInspector.InspectPanel(vHeal, "military", null);
            Assert(milPanel.Contains("0 heal-eligible units here: Army stands in unclaimed Terr#45"),
                $"FB#18/#20 military panel must expand opaque NoUnits on damaged army in unclaimed Terr#45. Got:\n{milPanel}");
            var manuals97 = new ManualRepository(Path.Combine(TestProjectRoot, "manuals"));
            var (healPrompt, _) = TurnPromptAssembler.Assemble(vHeal, manuals97, null, null, 0);
            Assert(healPrompt.Contains("**Heal LOCKED** (flags=`NoUnits (0 heal-eligible units here: Army stands in unclaimed Terr#45"),
                $"FB#18/#20 [L2.9] Heal LOCKED diagnostic must explain unclaimed Terr#45 for NoUnits.");
            string? healPreErr = Tools.SimulationOrderToolHandler.ValidateAgainstLiveState(new GameActionCommandDto
            {
                ActionType = "heal_units",
                Parameters = new Dictionary<string, string> { ["entityGuid"] = "703" }
            }, vHeal);
            Assert(healPreErr != null && healPreErr.Contains("0 heal-eligible units here: Army stands in unclaimed Terr#45"),
                $"FB#18/#20 heal_units preflight must explain unclaimed Terr#45 instead of opaque NoUnits. Got: {healPreErr}");
            string healEcho = Tools.SimulationOrderToolHandler.FormatHealFailureEcho(new Dictionary<string, string> { ["armyGuid"] = "703" }, vHeal);
            Assert(healEcho.Contains("0 heal-eligible units here: Army stands in unclaimed Terr#45"),
                $"FB#18/#20 FormatHealFailureEcho must expand NoUnits. Got: {healEcho}");

            // Archived tooltip durations stay labeled. A recorded effect parameter overrides the static default.
            string recordedStatus = MandatoryDecisionService.ExpandNarrativeEffectToken(
                "Status:Status_City_Overproduction06 for 10t", "NarrativeEvent_Regular159");
            string nativeStatus = MandatoryDecisionService.ExpandNarrativeEffectToken(
                "Status:Status_City_Overproduction06 for 7t [duration=7]", "NarrativeEvent_Regular159");
            Assert(recordedStatus.Contains("for 10t") && !recordedStatus.Contains("base ×") &&
                   nativeStatus.Contains("for 7t [duration=7]") && !nativeStatus.Contains("for 10t"),
                $"FB#19/#22 A definition or speed estimate overwrote the observed duration. {recordedStatus} / {nativeStatus}");

            var vEvBefore = BuildBaseEra1View();
            vEvBefore.Meta.GameSpeedMultiplier = 0.5f;
            vEvBefore.EventsAndNotifications.PendingNarrativeEvents.Add(new NarrativeEventDto
            {
                EventGuid = 999UL, DefinitionName = "NarrativeEvent_Regular159", Title = "Civic Debate",
                Choices = new List<NarrativeChoiceDto>
                {
                    new() { ChoiceIndex = 0, Title = "Scribes", IsAvailable = true, EffectLines = new List<string> { "Status:Status_City_Overproduction06 for 10t" } }
                }
            });
            vEvBefore.CultureAndCivics.ActiveOsmosisEvents.Add(new CulturalOsmosisDto
            {
                PoolAllocationIndex = 0, OsmosisType = "CivicsShakedown", TerritoryIndex = 1, InfluencerEmpireIndex = 1, Details = "Civic choice"
            });
            var mandItems = MandatoryDecisionService.EvaluateAll(vEvBefore);
            string evPrompt = mandItems.First(i => i.Category == "NarrativeEvent").ShortPromptLine;
            string osmPrompt = mandItems.First(i => i.Category == "CulturalOsmosis").ShortPromptLine;
            Assert(evPrompt.Contains("for 10t") && !evPrompt.Contains("for 5t") && !evPrompt.Contains("base ×"),
                $"FB#19/#22 The prompt converted a raw duration by the match speed. {evPrompt}");
            Assert(osmPrompt.Contains("Effect duration unavailable") && !osmPrompt.Contains("-50") && !osmPrompt.Contains("5` turns"),
                $"FB#19/#22 A popup without a duration or penalty cannot establish either. {osmPrompt}");
            var vEvAfter = BuildBaseEra1View();
            vEvAfter.Meta.GameSpeedMultiplier = 0.5f;
            var (evOk, evDiffMsg) = Tools.SimulationOrderToolHandler.VerifySimulationStateDiff(
                0,
                new GameActionCommandDto { ActionType = "choose_narrative_event", Parameters = new Dictionary<string, string> { ["eventGuid"] = "999", ["choiceIndex"] = "0" } },
                okRes, vEvBefore, vEvAfter);
            Assert(evOk && evDiffMsg.Contains("for 10t") && !evDiffMsg.Contains("for 5t") && !evDiffMsg.Contains("base ×"),
                $"FB#19/#22 The receipt converted the old tooltip duration. {evDiffMsg}");

            // (d) FB#21: 0-MP Army 1354 @(30,11) failing to persist MultiTurnGoTo next to visible foreign Army 1051 @(31,11) reports exact 0.0 MP + adjacent army cause (never conflates with destination blocked); and >0 MP reports NOT 0 MP.
            var vMoveBefore = BuildBaseEra1View();
            vMoveBefore.Meta.WorldWidth = 76; vMoveBefore.Meta.WorldHeight = 43; vMoveBefore.Meta.WorldWrap = true;
            var a1354 = new ArmyCompleteState
            {
                ArmyGuid = 1354UL, OwnerEmpireIndex = 1, Column = 30, Row = 11, TileIndex = 11 * 76 + 30, TerritoryIndex = 31,
                MovementSpeed = 4f, GoToDestinationTileIndex = -1,
                Units = new List<UnitCompleteState> { new() { UnitGuid = 1353UL, MovementRatio = 0f, HealthRatio = 1f } }
            };
            vMoveBefore.Military.OwnArmies = new List<ArmyCompleteState> { a1354 };
            vMoveBefore.Military.VisibleForeignArmies.Add(new ArmyCompleteState
            {
                ArmyGuid = 1051UL, OwnerEmpireIndex = 4, Column = 31, Row = 11, TileIndex = 11 * 76 + 31, TerritoryIndex = 31, CombatStrength = 44f
            });
            var (mv0Ok, mv0Msg) = Tools.SimulationOrderToolHandler.VerifySimulationStateDiff(
                1,
                new GameActionCommandDto { ActionType = "move_army", Parameters = new Dictionary<string, string> { ["armyGuid"] = "1354", ["tileIndex"] = (10 * 76 + 32).ToString() } },
                okRes, vMoveBefore, vMoveBefore);
            Assert(!mv0Ok && mv0Msg.Contains("`0.0/4.0`") && mv0Msg.Contains("Army `1051`") && mv0Msg.Contains("ArmyGoToAction") && !mv0Msg.Contains("0 MP left or destination blocked"),
                $"FB#21 0-MP adjacent-army GoTo abort must surface exact 0.0 MP and adjacent ForeignArmy 1051 instead of generic string. Got: {mv0Msg}");

            a1354.Units[0].MovementRatio = 0.75f;
            var (mvPosOk, mvPosMsg) = Tools.SimulationOrderToolHandler.VerifySimulationStateDiff(
                1,
                new GameActionCommandDto { ActionType = "move_army", Parameters = new Dictionary<string, string> { ["armyGuid"] = "1354", ["tileIndex"] = (10 * 76 + 32).ToString() } },
                okRes, vMoveBefore, vMoveBefore);
            Assert(!mvPosOk && mvPosMsg.Contains("NOT 0 MP") && mvPosMsg.Contains("3.0/4.0"),
                $"FB#21 positive-MP stuck army must clearly state NOT 0 MP. Got: {mvPosMsg}");

            // (e) FB#23: Post-battle summary when Attacker (E72, Army 1256) WINS with 1/2 killed and disappears from sight MUST say SURVIVED (1/2 remaining), NEVER ELIMINATED/GONE!
            var batBefore = BuildBaseEra1View();
            batBefore.Meta.EmpireIndex = 1; batBefore.Meta.NumberOfMajorEmpires = 4;
            batBefore.Military.OwnArmies = new List<ArmyCompleteState>
            {
                new() { ArmyGuid = 697UL, OwnerEmpireIndex = 1, Column = 42, Row = 12, Units = new List<UnitCompleteState> { new() { UnitGuid = 752UL, HealthRatio = 1f } } }
            };
            batBefore.Military.VisibleForeignArmies.Add(new ArmyCompleteState
            {
                ArmyGuid = 1256UL, OwnerEmpireIndex = 72, Column = 42, Row = 13,
                Units = new List<UnitCompleteState> { new() { UnitGuid = 1257UL }, new() { UnitGuid = 1258UL } }
            });
            batBefore.Military.ActiveBattles.Add(new BattleCompleteState
            {
                BattleGuid = 1299UL, BattleState = "Confirmation", AttackerEmpireIndex = 72, DefenderEmpireIndex = 1,
                AttackerMainArmyGuid = 1256UL, DefenderMainArmyGuid = 697UL
            });
            var batAfter = BuildBaseEra1View();
            batAfter.Meta.EmpireIndex = 1; batAfter.Meta.NumberOfMajorEmpires = 4;
            batAfter.Military.OwnArmies.Clear(); // E1's scout 697 died, so E1 lost live vision of Army 1256
            batAfter.EventsAndNotifications.RecentNotifications.Add(new TurnNotificationDto
            {
                Category = "BattleAftermath",
                DataType = "BattleAftermathNotificationData",
                Fields = new Dictionary<string, string>
                {
                    ["BattleGUID"] = "1299",
                    ["VictoryType"] = "Extermination",
                    ["AttackerEmpireIndex"] = "72",
                    ["AttackerResult"] = "Victory",
                    ["AttackerUnits"] = "2",
                    ["AttackerDeadUnits"] = "1",
                    ["DefenderEmpireIndex"] = "1",
                    ["DefenderResult"] = "Defeat",
                    ["DefenderUnits"] = "1",
                    ["DefenderDeadUnits"] = "1"
                }
            });
            var (b23Ok, b23Msg) = Tools.SimulationOrderToolHandler.VerifySimulationStateDiff(
                1,
                new GameActionCommandDto { ActionType = "instant_resolve_battle", Parameters = new Dictionary<string, string> { ["battleGuid"] = "1299" } },
                okRes, batBefore, batAfter);
            Assert(b23Ok && b23Msg.Contains("Opposing Army `1256`: SURVIVED (`1/2` unit(s) remaining per battle report; currently out of live vision)") &&
                   !b23Msg.Contains("ELIMINATED/GONE") && !b23Msg.Contains("wildlife kills do not increment"),
                $"FB#23 post-battle summary must report SURVIVED (1/2 remaining) for victorious out-of-sight opposing army, NEVER ELIMINATED/GONE. Got: {b23Msg}");

            // (f) FB#24: Partial move_army stopping short of (26,22) at (24,29) with 4.0/5.0 MP left & MultiTurnGoTo=None reports current player observations without inferring a stop.
            var pBefore = BuildBaseEra1View();
            pBefore.Meta.WorldWidth = 76; pBefore.Meta.WorldHeight = 43; pBefore.Map.ExploredTileCount = 100;
            pBefore.Military.OwnArmies = new List<ArmyCompleteState>
            {
                new() { ArmyGuid = 1054UL, OwnerEmpireIndex = 2, Column = 25, Row = 29, TileIndex = 29 * 76 + 25, TerritoryIndex = 41, MovementSpeed = 5f, GoToDestinationTileIndex = -1, Units = new List<UnitCompleteState> { new() { UnitGuid = 1055UL, MovementRatio = 1f } } }
            };
            var pAfter = BuildBaseEra1View();
            pAfter.Meta.WorldWidth = 76; pAfter.Meta.WorldHeight = 43; pAfter.Map.ExploredTileCount = 109;
            pAfter.Military.OwnArmies = new List<ArmyCompleteState>
            {
                new() { ArmyGuid = 1054UL, OwnerEmpireIndex = 2, Column = 24, Row = 29, TileIndex = 29 * 76 + 24, TerritoryIndex = 41, MovementSpeed = 5f, GoToDestinationTileIndex = -1, Units = new List<UnitCompleteState> { new() { UnitGuid = 1055UL, MovementRatio = 0.8f } } }
            };
            var (p24Ok, p24Msg) = Tools.SimulationOrderToolHandler.VerifySimulationStateDiff(
                2,
                new GameActionCommandDto { ActionType = "move_army", Parameters = new Dictionary<string, string> { ["armyGuid"] = "1054", ["tileIndex"] = (22 * 76 + 26).ToString() } },
                okRes, pBefore, pAfter);
            Assert(p24Ok && p24Msg.Contains("current position differs from the selected destination (26,22)") &&
                   p24Msg.Contains("MultiTurnGoTo=`None`") && p24Msg.Contains("map_hex(armyId=\"1054\")") &&
                   !p24Msg.Contains("engine halted") && !p24Msg.Contains("re-issue"),
                $"FB#24 report the last position and inactive destination without guessing the cause. Got {p24Msg}");
        });

        Run("181. Patrol #98 (FB#25-#27): Revealed-Deposit Catalog Placement Count Consistency, Unresolved [TBD_EXOTIC] Placeholder Suppression (Egyptian Pyramid), and Already-Enacted NarrativeEvent_Civics_* Notification Labeling", () =>
        {
            // (a) FB#25: When Bridge v0.6.3 leaves ValidPlacementTilesTotalCount=0 on Artisans Quarter while CliHost deposit fallback resolves 1 legal hex (45,29), catalog must NOT print contradictory engineValidTotal=0 / emitted=0!
            var v25 = BuildBaseEra1View();
            v25.Meta.WorldWidth = 76; v25.Meta.WorldHeight = 43;
            v25.Economy.Resources = new List<EmpireResourceStateDto>
            {
                new() { Name = "Luxury12", LocalizedName = "Sage", IsStrategic = false, IsDiscovered = true, HasAppeared = true, IsExtractionUnlocked = true }
            };
            v25.Settlements[0].SettlementGuid = 1018UL;
            v25.Settlements[0].Name = "Thebes";
            v25.Settlements[0].MainTerritoryIndex = 46;
            v25.Settlements[0].AttachedTerritoryIndices = new List<int> { 46 };
            v25.Settlements[0].AvailableConstructions = new List<AvailableConstructionDto>
            {
                new()
                {
                    DefinitionName = "Extension_Base_Luxury", LocalizedName = "Artisans Quarter", Category = "ExtensionDistrict",
                    IsAvailable = true, ProductionCost = 45f, ExactTurnsToBuild = 2,
                    ValidPlacementTilesTotalCount = 0, ValidPlacementTilesTruncated = false, ValidPlacementTileOrder = "EngineTerritoryOrder",
                    ValidPlacementTiles = new List<DistrictPlacementOptionDto>()
                }
            };
            v25.Map.ExploredTerritories = new List<TerritoryCompleteState>
            {
                new() { TerritoryIndex = 46, Name = "ThebesTerr", OwnerEmpireIndex = 0, SettlementGuid = 1018UL, SettlementStatus = "City", IsOwnedByCity = true, ExploredRatio = 0.8f }
            };
            v25.Map.ExploredHexTiles = new List<HexTileCompleteState>
            {
                new() { TileIndex = 29 * 76 + 45, Column = 45, Row = 29, TerritoryIndex = 46, MovementType = "Ground", NodeFlags = "Stoppable", PoiName = "POI_ResourceDeposit12", BaseFims = new FimsDto { Money = 1 } }
            };
            string cities25 = EnginePanelInspector.InspectPanel(v25, "cities", null);
            Assert(cities25.Contains("(45,29)") &&
                   cities25.Contains("resolvedFromRevealedDeposits=`1`") &&
                   !cities25.Contains("engineValidTotal=`0`"),
                $"FB#25 fallback-resolved extractor hex must show resolvedFromRevealedDeposits=1 and NEVER contradictory engineValidTotal=0. Got:\n{cities25}");

            // (b) FB#26: Unresolved [TBD_EXOTIC] 'Gain X Fame' placeholder is filtered out on Egyptian Pyramid while real [TBD_EXOTIC] tooltips (Caravanserai, Canal Network) remain preserved!
            Assert(OfficialEnglishLocalization.IsUnresolvedTbdPlaceholder("[TBD_EXOTIC] Gain X Fame when changing Era") &&
                   OfficialEnglishLocalization.IsUnresolvedTbdPlaceholder("[TBD]") &&
                   !OfficialEnglishLocalization.IsUnresolvedTbdPlaceholder("[TBD_EXOTIC] Armies starting their Turn on the Caravanserai double their Movement points for that turn") &&
                   !OfficialEnglishLocalization.IsUnresolvedTbdPlaceholder("[TBD_EXOTIC] The Canal Network creates a River on its tile"),
                "FB#26 IsUnresolvedTbdPlaceholder must reject unresolved X/[TBD] stubs while preserving real exotic mechanics.");
            string? pyrDesc = OfficialEnglishLocalization.ResolveOfficialDescription("Extension_Era1_EgyptianKingdom", 240);
            Assert(pyrDesc == null || !pyrDesc.Contains("Gain X Fame", StringComparison.OrdinalIgnoreCase),
                $"FB#26 Egyptian Pyramid description must NEVER leak cut prototype placeholder 'Gain X Fame'. Got: {pyrDesc}");

            // (c) FB#27: NarrativeEvent_Civics_Religion02 notification when Civics_Religion02 is ALREADY ENACTED must NOT call it a pending Civic Unlock announcement!
            var v27 = BuildBaseEra1View();
            v27.CultureAndCivics.Civics.Add(new()
            {
                DefinitionName = "Civics_Religion02", LocalizedName = "Religious Tolerance",
                Status = "Enacted", ActiveChoiceName = "Civics_Religion02_Choice01", LocalizedActiveChoiceName = "Open-Minded"
            });
            v27.Meta.Turn = 19; // Match the notification's observation turn.
            v27.EventsAndNotifications.RecentNotifications.Add(new TurnNotificationDto
            {
                Turn = 19, Category = "NarrativeEvent", Flags = "UsedToBeDeletionLocked",
                Summary = "NarrativeEvent [NarrativeEventDefinitionName=NarrativeEvent_Civics_Religion02, EmpireIndex=0, Choice=0]",
                Fields = new Dictionary<string, string> { ["NarrativeEventDefinitionName"] = "NarrativeEvent_Civics_Religion02", ["Choice"] = "0" }
            });
            var manuals98 = new ManualRepository(Path.Combine(TestProjectRoot, "manuals"));
            var (prompt27, _) = TurnPromptAssembler.Assemble(v27, manuals98, null, null, 0);
            Assert(prompt27.Contains("Civic `Civics_Religion02` ALREADY ENACTED => Open-Minded (`Civics_Religion02_Choice01`)") &&
                   !prompt27.Contains("Civic Unlock announcement"),
                $"FB#27 Already-enacted Civic notification must label Civic as ALREADY ENACTED instead of Civic Unlock announcement.");
        });

        Run("182. Patrol #99 (FB#28-#31): Turn-Start MultiTurnGoTo Settle Poll, map_hex Own-Army LiveMP, HolySite Placement & Frozen Diagnostics, and Immediate Follow-Up Ambush Battle Alert", () =>
        {
            // (a) FB#28: TurnStartMovementSettler detects unlocked armies with active GoTo + MP > 1%, ignores locked / 0-MP / already-arrived armies.
            var v28 = BuildBaseEra1View();
            v28.Meta.WorldWidth = 76; v28.Meta.WorldHeight = 43;
            v28.Military.OwnArmies = new List<ArmyCompleteState>
            {
                new()
                {
                    ArmyGuid = 694UL, OwnerEmpireIndex = 0, Column = 12, Row = 18, TileIndex = 18 * 76 + 12,
                    MovementSpeed = 4f, CombatStrength = 26f, GoToDestinationTileIndex = 19 * 76 + 12, IsLocked = false,
                    Units = new List<UnitCompleteState> { new() { UnitGuid = 695UL, MovementRatio = 1f, HealthRatio = 1f } }
                }
            };
            Assert(Tools.TurnStartMovementSettler.HasPendingActiveAutoMove(v28),
                "FB#28 Unlocked army with active GoTo != current tile and 100% MP must trigger turn-start settle poll.");

            // Unlike old pass==0 immediate break, 3 consecutive unchanged ticks while stillPendingAutoMove MUST keep polling (~1.0s step timer tolerance),
            // and 4th unchanged tick cleanly bounds out; arriving (!stillPendingAutoMove) exits immediately!
            int unchanged = 0;
            Assert(Tools.TurnStartMovementSettler.ShouldContinueTurnStartSettlePoll(stillPendingAutoMove: true, anyChanged: false, passIndex: 0, ref unchanged),
                "FB#28 pass 0 unchanged while GoTo still pending must NOT break prematurely.");
            Assert(Tools.TurnStartMovementSettler.ShouldContinueTurnStartSettlePoll(stillPendingAutoMove: true, anyChanged: false, passIndex: 1, ref unchanged),
                "FB#28 pass 1 unchanged while GoTo still pending must continue waiting for engine step timer.");
            Assert(Tools.TurnStartMovementSettler.ShouldContinueTurnStartSettlePoll(stillPendingAutoMove: true, anyChanged: true, passIndex: 2, ref unchanged) && unchanged == 0,
                "FB#28 position/MP change must reset unchanged counter and continue settling.");
            Assert(!Tools.TurnStartMovementSettler.ShouldContinueTurnStartSettlePoll(stillPendingAutoMove: false, anyChanged: true, passIndex: 3, ref unchanged),
                "FB#28 once GoTo completes (!stillPendingAutoMove), settle loop must exit immediately with zero extra wait.");
            unchanged = 3;
            Assert(!Tools.TurnStartMovementSettler.ShouldContinueTurnStartSettlePoll(stillPendingAutoMove: true, anyChanged: false, passIndex: 4, ref unchanged),
                "FB#28 4th consecutive unchanged pass must cleanly exit (bounded wait).");

            // Settled / arrived army (GoTo = -1, MP = 3.0/4.0) returns HasPendingActiveAutoMove == false (0ms fast path!)
            v28.Military.OwnArmies[0].Column = 12;
            v28.Military.OwnArmies[0].Row = 19;
            v28.Military.OwnArmies[0].TileIndex = 19 * 76 + 12;
            v28.Military.OwnArmies[0].GoToDestinationTileIndex = -1;
            v28.Military.OwnArmies[0].Units[0].MovementRatio = 0.75f;
            Assert(!Tools.TurnStartMovementSettler.HasPendingActiveAutoMove(v28),
                "FB#28 Settled army with GoTo=-1 must exit fast path with zero extra polls.");

            // (b) FB#28: map_hex(armyId="694") surfaces live remaining MP & GoTo in both header and OwnArmy hex marker (strictly viewer-own, never foreign)!
            v28.Map.ExploredHexTiles.Add(new HexTileCompleteState
            {
                TileIndex = 19 * 76 + 12, Column = 12, Row = 19, TerritoryIndex = 37,
                TerrainType = "TerrainType_StoneField", MovementCost = 1, MovementType = "Ground", NodeFlags = "Stoppable"
            });
            string hex694 = LiveMapDatabase.ExecuteMapHex(v28, x: null, y: null, armyId: 694UL, territoryId: null, radius: 1);
            Assert(hex694.Contains("LiveMP=`3.0/4.0` (`75%`), GoTo=`None`") && hex694.Contains("OwnArmy:694(Str=26,MP=3.0/4.0)"),
                $"FB#28 map_hex(armyId) must surface live remaining MP & GoTo on own army header and tile marker. Got:\n{hex694}");

            // (c) FB#30. Use native project classification even when the name has no known prefix.
            var project = ExplicitQueueView();
            var startArgs = new Dictionary<string,string>
                { ["cityId"]="791", ["op"]="start_shared", ["item"]="Temple", ["x"]="1", ["y"]="1" };
            var work = Tools.EditableQueueToolHandler.MakeQueuePlan(project,"start",startArgs,false).Orders.Single();
            Assert(work.ActionType=="start_empire_wide_construction" && work.Parameters["tileIndex"]=="77",
                "FB#30 shared placement must be an explicit site order.");
            var row = project.Settlements[0].AvailableConstructions.Single(c=>c.DefinitionName=="Temple");
            row.IsAvailable = false;
            row.FullFailureFlags = "EmpireWideConstructionFrozen";
            try
            {
                Tools.EditableQueueToolHandler.MakeQueuePlan(project,"start",startArgs,false);
                throw new InvalidOperationException("A frozen project emitted a placement.");
            }
            catch (Tools.EditableQueueToolHandler.QueueInputException failure)
            {
                Assert(failure.Code=="ConstructibleLocked" && failure.Message.Contains(row.FullFailureFlags),
                    "FB#30 surface the engine's frozen flag exactly.");
            }

            // (d) FB#31: When Battle 1526 closes and a SECOND ambush Battle 1549 immediately re-locks Army 1354,
            // battle_command MUST NOT claim '(Armies Unlocked)' and MUST immediately emit [NEW ACTIVE BATTLE ALERT] for battleId=1549!
            var fb31Before = BuildBaseEra1View();
            fb31Before.Meta.EmpireIndex = 1;
            fb31Before.Military.OwnArmies = new List<ArmyCompleteState>
            {
                new() { ArmyGuid = 1354UL, OwnerEmpireIndex = 1, Column = 45, Row = 12, IsLocked = true, HealthRatio = 1f, Units = new List<UnitCompleteState> { new() { UnitGuid = 1353UL, HealthRatio = 1f } } }
            };
            fb31Before.Military.ActiveBattles.Add(new BattleCompleteState
            {
                BattleGuid = 1526UL, BattleState = "Confirmation", AttackerEmpireIndex = 72, DefenderEmpireIndex = 1,
                AttackerMainArmyGuid = 1518UL, DefenderMainArmyGuid = 1354UL, CanHumanInstantResolve = true
            });
            var fb31After = BuildBaseEra1View();
            fb31After.Meta.EmpireIndex = 1;
            fb31After.Military.OwnArmies = new List<ArmyCompleteState>
            {
                new() { ArmyGuid = 1354UL, OwnerEmpireIndex = 1, Column = 45, Row = 12, IsLocked = true, HealthRatio = 0.36f, Units = new List<UnitCompleteState> { new() { UnitGuid = 1353UL, HealthRatio = 0.36f } } }
            };
            fb31After.Military.ActiveBattles.Add(new BattleCompleteState
            {
                BattleGuid = 1549UL, BattleState = "Confirmation", AttackerEmpireIndex = 72, DefenderEmpireIndex = 1,
                AttackerMainArmyGuid = 1374UL, DefenderMainArmyGuid = 1354UL, CanHumanInstantResolve = true
            });
            var (b31Ok, b31Msg) = Tools.SimulationOrderToolHandler.VerifySimulationStateDiff(
                1,
                new GameActionCommandDto { ActionType = "instant_resolve_battle", Parameters = new Dictionary<string, string> { ["battleGuid"] = "1526" } },
                new GameActionResultDto { Succeeded = true, OrderResponse = "Valid" },
                fb31Before, fb31After);
            Assert(b31Ok &&
                   !b31Msg.Contains("(Armies Unlocked)") &&
                   b31Msg.Contains("STILL LOCKED in another active battle") &&
                   b31Msg.Contains("[NEW ACTIVE BATTLE ALERT]") &&
                   b31Msg.Contains("battleId=\"1549\""),
                $"FB#31 immediate follow-up ambush battle must suppress '(Armies Unlocked)' and emit [NEW ACTIVE BATTLE ALERT] for battleId=1549. Got:\n{b31Msg}");
        });

        Run("183. Patrol #100 (FB#32-#33): Retained Queued Fogged Garrison Preserved in op='replace', Non-Contradictory LiveVisible Candidate Filter, and Concrete EngineFailureFlags Warning", () =>
        {
            // (a) FB#33: A brand-new Garrison placement on ExploredFogged hex (43,29) MUST fail with FoggedTileRequiresLiveVision
            // and list ONLY truly LiveVisible hexes (47,27) — NEVER listing ExploredFogged hexes (43,29) or (48,28)!
            var v33 = BuildBaseEra1View();
            v33.Map.HexTilesIncluded = true;
            v33.Meta.WorldWidth = 76; v33.Meta.WorldHeight = 43;
            var thebes = v33.Settlements[0];
            thebes.SettlementGuid = 1009UL;
            thebes.Name = "Thebes";
            thebes.MainTerritoryIndex = 46;
            thebes.AttachedTerritoryIndices = new List<int> { 46 };
            int tileFogTarget = 29 * 76 + 43; // (43,29) ExploredFogged
            int tileFogOther = 28 * 76 + 48;  // (48,28) ExploredFogged
            int tileLiveVis = 27 * 76 + 47;   // (47,27) LiveVisible
            v33.Map.ExploredTerritories = new List<TerritoryCompleteState>
            {
                new() { TerritoryIndex = 46, Name = "ThebesTerr", OwnerEmpireIndex = 0, SettlementGuid = 1009UL, SettlementStatus = "City", IsOwnedByCity = true, ExploredRatio = 0.8f }
            };
            v33.Map.ExploredHexTiles = new List<HexTileCompleteState>
            {
                new() { TileIndex = tileFogTarget, Column = 43, Row = 29, TerritoryIndex = 46, VisibilityState = "ExploredFogged", MovementType = "Ground", NodeFlags = "Stoppable" },
                new() { TileIndex = tileFogOther, Column = 48, Row = 28, TerritoryIndex = 46, VisibilityState = "ExploredFogged", MovementType = "Ground", NodeFlags = "Stoppable" },
                new() { TileIndex = tileLiveVis, Column = 47, Row = 27, TerritoryIndex = 46, VisibilityState = "LiveVisible", MovementType = "Ground", NodeFlags = "Stoppable" }
            };
            thebes.AvailableConstructions = new List<AvailableConstructionDto>
            {
                new()
                {
                    DefinitionName = "Extension_Base_Military", LocalizedName = "Garrison", Category = "ExtensionDistrict",
                    IsAvailable = true, ProductionCost = 107f, IsPositionable = true, VisibilityConstraint="True", VisibilityStatus="Visible",
                    ValidPlacementTiles = new List<DistrictPlacementOptionDto>
                    {
                        new() { TileIndex = tileLiveVis, Column = 47, Row = 27, TerritoryIndex = 46 },
                        new() { TileIndex = tileFogTarget, Column = 43, Row = 29, TerritoryIndex = 46 },
                        new() { TileIndex = tileFogOther, Column = 48, Row = 28, TerritoryIndex = 46 }
                    }
                }
            };
            var handler = new Tools.EditableQueueToolHandler();
            var manuals100 = new ManualRepository(Path.Combine(TestProjectRoot, "manuals"));
            var cfg = new ArenaMatchConfig();
            var ctx = new Tools.ToolSessionContext(v33.Meta.Turn, v33.Meta.EmpireIndex, cfg, null!, manuals100, null!);
            var spec = TurnToolCatalog.AllSpecs["city_queue"];

            // Case 1: New placement (op="add") on ExploredFogged (43,29) -> FoggedTileRequiresLiveVision listing ONLY (47,27), NEVER (43,29) or (48,28)!
            var addFogCall = new LlmToolCall
            {
                Id = "t183_add", Name = "city_queue",
                ArgumentsJson = "{\"cityId\":\"1009\",\"op\":\"add\",\"items\":[{\"item\":\"Extension_Base_Military\",\"x\":43,\"y\":29}]}"
            };
            var addArgs = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["cityId"] = "1009",
                ["op"] = "add",
                ["items"] = "[{\"item\":\"Extension_Base_Military\",\"x\":43,\"y\":29}]"
            };
            var addOut = handler.ExecuteAsync(ctx, addFogCall, spec, addArgs, v33, CancellationToken.None).GetAwaiter().GetResult();
            Assert(!addOut.Succeeded &&
                   addOut.ErrorCode == "FoggedTileRequiresLiveVision" &&
                   addOut.Feedback.Contains("(43,29)") &&
                   addOut.Feedback.Contains("Valid `LiveVisible` hexes right now: (47,27)[Terr#46].") &&
                   !addOut.Feedback.Contains("(48,28)"),
                $"FB#33 FoggedTileRequiresLiveVision must list ONLY LiveVisible hexes and never the rejected/fogged hex. Got:\n{addOut.Feedback}");

            // Case 2. Unsupported operations leave the retained fogged row untouched.
            thebes.ConstructionQueue.Clear();
            thebes.ConstructionQueue.Add(new QueuedConstructionDto
            {
                QueueIndex = 0, DefinitionName = "Extension_Base_Military", LocalizedName = "Garrison",
                TargetTileIndex = tileFogTarget, TargetColumn = 43, TargetRow = 29, ProductionCost = 107f
            });
            var replaceRetainedCall = new LlmToolCall
            {
                Id = "t183_rpl", Name = "city_queue",
                ArgumentsJson = "{\"cityId\":\"1009\",\"op\":\"replace\",\"items\":[{\"item\":\"Extension_Base_Military\",\"x\":43,\"y\":29},{\"item\":\"Extension_Base_Military\",\"x\":48,\"y\":28}]}"
            };
            var rplArgs = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["cityId"] = "1009",
                ["op"] = "replace",
                ["items"] = "[{\"item\":\"Extension_Base_Military\",\"x\":43,\"y\":29},{\"item\":\"Extension_Base_Military\",\"x\":48,\"y\":28}]"
            };
            var rplOut = handler.ExecuteAsync(ctx, replaceRetainedCall, spec, rplArgs, v33, CancellationToken.None).GetAwaiter().GetResult();
            Assert(!rplOut.Succeeded && rplOut.ErrorCode=="InvalidArguments" && rplOut.AuditedActions.Count==0 &&
                   rplOut.Feedback.Contains("move") && thebes.ConstructionQueue.Single().TargetTileIndex==tileFogTarget,
                $"FB#33 legacy replacement must be rejected before altering retained fogged rows. Got {rplOut.Feedback}");

            string execution = File.ReadAllText(Path.Combine(TestProjectRoot, "src/HumankindArena.Orchestrator/Tools/Queues/QueueExecution.cs"));
            Assert(execution.Contains("result.EngineFailureFlags") && !execution.Contains("result.Message =") &&
                   !execution.Contains("result.OrderResponse =") && !execution.Contains("result.Succeeded ="),
                "FB#32 retain the engine flags and the original submission result.");
        });

        Run("184. Patrol #101 (FB#34-#35 + T29 E0 rent_mercenary_army): Wildlife vs Minor Faction BattlePreview Classification, Shared Project Money Buyout Sentinel Guard, and MercenaryRentLocked Pre-Flight", () =>
        {
            // The visible formation flag, not an English unit name, identifies wildlife.
            var v34 = BuildBaseEra1View();
            v34.Meta.EmpireIndex = 2;
            v34.Meta.NumberOfMajorEmpires = 4;
            var myArmy = new ArmyCompleteState { ArmyGuid = 700UL, OwnerEmpireIndex = 2, Column = 39, Row = 24, CombatStrength = 25f };
            v34.Military.OwnArmies = new List<ArmyCompleteState> { myArmy };
            var deerPreview = new BattlePreviewDto
            {
                Succeeded = true, IsValid = true, BattleTileIndex = 24 * 76 + 40, BattleColumn = 40, BattleRow = 24,
                DefenderKind = "Army", DefenderGuid = 1600UL,
                Attacker = new BattleGroupPreviewDto { EmpireIndex = 2, MainCombatStrength = 25f, Units = new List<BattlePreviewUnitDto> { new() { UnitDefinitionName = "LandUnit_Era1_Common_Warriors", LocalizedName = "Warriors", CombatStrength = 25f, HealthRatio = 1f } } },
                Defender = new BattleGroupPreviewDto { EmpireIndex = 72, MainCombatStrength = 16f, Units = new List<BattlePreviewUnitDto> { new() { UnitDefinitionName = "LandUnit_Era0_Common_Deers", LocalizedName = "Deer", CombatStrength = 16f, HealthRatio = 1f } } }
            };
            v34.Map.HexTilesIncluded=false;
            v34.Military.VisibleForeignArmies=[
                new(){ArmyGuid=1600UL,OwnerEmpireIndex=72,IsAnimal=true,IsMinorEmpireArmy=false},
                new(){ArmyGuid=1074UL,OwnerEmpireIndex=5,IsAnimal=false,IsMinorEmpireArmy=true}];
            string deerRendered = Tools.InspectionAndMetaToolHandler.FormatBattlePreviewResult(v34, myArmy, deerPreview, 700UL);
            Assert(deerRendered.Contains("Wildlife (Fauna #72") &&
                   !deerRendered.Contains("Warmonger Era Star credit") &&
                   !deerRendered.Contains("Hostile/Unmet Minor Faction"),
                "FB#34 wildlife was misidentified or a reward was invented.");

            var minorPreview = new BattlePreviewDto
            {
                Succeeded = true, IsValid = true, BattleTileIndex = 24 * 76 + 40, BattleColumn = 40, BattleRow = 24,
                DefenderKind = "Army", DefenderGuid = 1074UL,
                Attacker = deerPreview.Attacker,
                Defender = new BattleGroupPreviewDto { EmpireIndex = 5, MainCombatStrength = 37f, Units = new List<BattlePreviewUnitDto> { new() { UnitDefinitionName = "LandUnit_Era1_Common_Warriors", LocalizedName = "Warriors", CombatStrength = 37f, HealthRatio = 1f } } }
            };
            string minorRendered = Tools.InspectionAndMetaToolHandler.FormatBattlePreviewResult(v34, myArmy, minorPreview, 700UL);
            Assert(minorRendered.Contains("Independent People (Minor Faction)") &&
                   !minorRendered.Contains("kills count toward") && !minorRendered.Contains("Wildlife"),
                "A minor formation was mistaken for fauna or promised era-star credit.");

            // (b) FB#35: city_buyout(mode="money") on EmpireWideConstructionParticipation_* with sentinel BuyoutMoneyCost=2147483.6f
            // MUST return MoneyBuyoutNotAvailableForSharedProject and NEVER echo 2147484!
            var v35 = ExplicitQueueView();
            v35.Economy.MoneyStock = 300f;
            v35.Settlements[0].SettlementGuid = 999UL;
            v35.Settlements[0].Name = "La Venta";
            v35.Settlements[0].Population = 6f;
            v35.Settlements[0].ConstructionQueue = new List<QueuedConstructionDto>
            {
                new()
                {
                    QueueIndex = 0, DefinitionName = "EmpireWideConstructionParticipation_Extension_HolySite_Polytheism",
                    LocalizedName = "Stone Circle", BuyoutMoneyCost = 2147483.6f, BuyoutPopulationCost = 2f,
                    Category="EmpireWideConstructionParticipation",ConstructionId=222,
                    Presentation=new() { FailureFlags="None", InitialPopulationAffordable=true, MoneyAllowed=false, PopulationAllowed=true, PopulationAffordable=true, PopulationButtonVisible=true }
                }
            };
            string? buyErr = Tools.SimulationOrderToolHandler.ValidateAgainstLiveState(new GameActionCommandDto
            {
                ActionType = "buyout_construction",
                Parameters = new Dictionary<string, string> { ["settlementGuid"] = "999", ["constructionIndex"] = "0",
                    ["constructionId"]="222", ["currency"] = "Money" }
            }, v35);
            Assert(buyErr != null &&
                   buyErr.Contains("ERROR [MoneyBuyoutNotAvailableForSharedProject]") &&
                   buyErr.Contains("Population buyout (`mode=\"pop\"`) is available for `2` Pop") &&
                   !buyErr.Contains("2147484"),
                $"FB#35 shared project Money buyout must return MoneyBuyoutNotAvailableForSharedProject without leaking 2147484. Got: {buyErr}");

            var (purchaseError,purchase)=Tools.SimulationOrderToolHandler.TranslateToBridgeCommand("buy","city_buyout",
                new() { ["cityId"]="999",["index"]="0",["mode"]="pop" },v35);
            Assert(purchaseError==null && purchase?.Parameters["constructionId"]=="222" &&
                purchase.Parameters["currency"]=="Population" &&
                Tools.SimulationOrderToolHandler.ValidateAgainstLiveState(purchase,v35)==null,
                "The exact offered alternative must work only when explicitly selected.");
            var queuedRow=v35.Settlements.Single().ConstructionQueue.Single();
            queuedRow.ConstructionId=333;
            Assert(Tools.SimulationOrderToolHandler.ValidateAgainstLiveState(purchase!,v35)?.Contains("BuyoutRowChanged")==true,
                "A stale queue index bought another project.");

            // (c) T29 E0 rent_mercenary_army pre-flight: blocks CanRentNow=False cleanly with MercenaryCharter + EngineFailureFlags!
            var vRent = BuildBaseEra1View();
            vRent.Economy.MoneyStock = 175f;
            vRent.Diplomacy.KnownMinorFactions.Add(new MinorFactionRelationDto
            {
                MinorEmpireIndex = 5, Name = "Hurrians", CurrentPermission = "AllowInvestment",
                MyPatronageStock = 12f, TotalPatronage = 12f,
                EnactTreatyFailures = new List<string> { "OpenContact=None", "MercenaryCharter=MinorPatronizationNotHighEnough" },
                RentableArmies = new()
                {
                    new() { ArmyGuid = 1074UL, Column = 10, Row = 19, CombatStrength = 37f, UnitCount = 2, RentCost = 10f, CanRentNow = false, RentFailureFlags = "ActionLocked, NotEnoughMoney, ArmyLocked, TargetNotVisible" }
                }
            });
            string? rentErr = Tools.SimulationOrderToolHandler.ValidateAgainstLiveState(new GameActionCommandDto
            {
                ActionType = "rent_mercenary_army",
                Parameters = new Dictionary<string, string> { ["minorEmpireIndex"] = "5", ["armyGuid"] = "1074" }
            }, vRent);
            Assert(rentErr != null &&
                   rentErr.Contains("ERROR [MercenaryRentLocked]") &&
                   rentErr.Contains("MercenaryCharter") &&
                   rentErr.Contains("MinorPatronizationNotHighEnough") &&
                   rentErr.Contains("ActionLocked"),
                $"T29 E0 rent_mercenary_army pre-flight must return MercenaryRentLocked with MercenaryCharter requirement & flags. Got: {rentErr}");
        });

        Run("185. Patrol #102 (FB#36-#41): Unclaimed Ocean Atlas, L2.3 Cultures Pointer, Build Menu Free-Unqueued Counts, Peaceful Route Warning, 4-Level Patronage Clarity, and Stale RentArmyFailure Guard", () =>
        {
            // (a) FB#36: map_atlas(scope="unclaimed") excludes fully-explored water-only ocean territories and gives FoW-safe SettleCost=Unavailable on partially-explored water-only islands!
            var v36 = BuildBaseEra1View();
            v36.Meta.WorldWidth = 76; v36.Meta.WorldHeight = 40;
            v36.Map.ExploredTerritories = new List<TerritoryCompleteState>
            {
                new() { TerritoryIndex = 1, Name = "Dutharad", IsOcean = true, IsIsland = true, OwnerEmpireIndex = -1, AnyClaimableTile = false, SettleInfluenceCost = 22f, ExploredRatio = 0.62f, TotalTileCount = 66 },
                new() { TerritoryIndex = 2, Name = "OpenSea", IsOcean = true, IsIsland = false, OwnerEmpireIndex = -1, AnyClaimableTile = false, SettleInfluenceCost = 0f, ExploredRatio = 1.0f, TotalTileCount = 80 }
            };
            v36.Map.ExploredHexTiles = new List<HexTileCompleteState>
            {
                new() { TileIndex = 10 * 76 + 10, Column = 10, Row = 10, TerritoryIndex = 1, IsWater = true, TerrainType = "CoastalWater", VisibilityState = "Visible" },
                new() { TileIndex = 12 * 76 + 12, Column = 12, Row = 12, TerritoryIndex = 2, IsWater = true, TerrainType = "Ocean", VisibilityState = "Visible" }
            };
            string atlas = LiveMapDatabase.ExecuteMapAtlas(v36, "unclaimed", null);
            var waterAtlas=LiveMapDatabase.ExecuteMapAtlas(v36,"oceans",null);
            Assert(!atlas.Contains("Terr#1") && !atlas.Contains("Terr#2") &&
                   waterAtlas.Contains("Terr#1") && waterAtlas.Contains("Terr#2") &&
                   !waterAtlas.Contains("SettleCost") && !waterAtlas.Contains("Unsettleable"),
                "Two observed water cells must not reveal which area has hidden land.");

            // (b) FB#37: TurnPromptAssembler [L2.3] compaction pointer must reference BOTH cultures and economy tabs!
            string assemblerSrc = File.ReadAllText(Path.Combine(TestProjectRoot, "src/HumankindArena.CliHost/Prompts/TurnPromptAssembler.cs"));
            Assert(assemblerSrc.Contains("(\"L2.3\", l23Cap, \"`view_panel(tab=\\\"cultures\\\")` / `view_panel(tab=\\\"economy\\\")`\")"),
                "FB#37 TurnPromptAssembler [L2.3] compaction hint must point to view_panel(tab=\"cultures\") / view_panel(tab=\"economy\").");

            // (c) FB#38: view_panel(cities) build menu distinguishes free unqueued hexes from engineValidTotal when queued tiles reduce snapshot list!
            var v38 = BuildBaseEra1View();
            v38.Meta.WorldWidth = 76; v38.Meta.WorldHeight = 40;
            var memphis = v38.Settlements[0];
            memphis.Name = "Memphis";
            var placementOpts = new List<DistrictPlacementOptionDto>();
            v38.Map.ExploredHexTiles = new List<HexTileCompleteState>();
            for (int c = 40; c < 47; c++)
            {
                int ti = 20 * 76 + c;
                placementOpts.Add(new DistrictPlacementOptionDto { TileIndex = ti, Column = c, Row = 20, TerritoryIndex = memphis.MainTerritoryIndex });
                v38.Map.ExploredHexTiles.Add(new HexTileCompleteState { TileIndex = ti, Column = c, Row = 20, TerritoryIndex = memphis.MainTerritoryIndex, TerrainType = "Grassland", VisibilityState = "Visible" });
            }
            // Reserve 3 of the 7 valid tiles in Memphis's queue -> 4 free unqueued remain!
            for (int q = 0; q < 3; q++)
            {
                memphis.ConstructionQueue.Add(new QueuedConstructionDto { QueueIndex = q, DefinitionName = "Extension_Base_Industry", LocalizedName = "Makers Quarter", TargetTileIndex = placementOpts[q].TileIndex, TargetColumn = 40 + q, TargetRow = 20 });
            }
            memphis.AvailableConstructions = new List<AvailableConstructionDto>
            {
                new()
                {
                    DefinitionName = "Extension_Base_Food", LocalizedName = "Farmers Quarter", Category = "Extension",
                    IsAvailable = true, FailureFlags = "None", ProductionCost = 40f,
                    ValidPlacementTiles = placementOpts, ValidPlacementTilesTotalCount = 7, ValidPlacementTilesTruncated = false, ValidPlacementTilesLimit = 64
                }
            };
            string citiesPanel = EnginePanelInspector.InspectPanel(v38, "cities", null);
            Assert(citiesPanel.Contains("4 free unqueued") &&
                   citiesPanel.Contains("engineValidTotal=`7`") &&
                   citiesPanel.Contains("emitted=`7` truncated=False") &&
                   citiesPanel.Contains("freeUnqueuedShown=`4` (`3` already-queued/excluded from snapshot list)"),
                $"FB#38 view_panel(cities) must reconcile free unqueued count vs engineValidTotal when queue reserves valid hexes. Got:\n{citiesPanel}");

            // (d) FB#39: do not convert peaceful or unknown posture into a guaranteed outcome.
            var v39 = BuildBaseEra1View();
            v39.Meta.WorldWidth = 76; v39.Meta.WorldHeight = 40; v39.Meta.NumberOfMajorEmpires = 4;
            var scout = new ArmyCompleteState { ArmyGuid = 700UL, OwnerEmpireIndex = 0, Column = 10, Row = 10, TileIndex = 10 * 76 + 10, MovementSpeed = 4f, Units = new() { new() { MovementRatio = 1f } } };
            v39.Military.OwnArmies = new() { scout };
            int midTile = 10 * 76 + 11;
            int dstTile = 10 * 76 + 12;
            v39.Map.ExploredHexTiles = new()
            {
                new() { TileIndex = 10 * 76 + 10, Column = 10, Row = 10, VisibilityState = "Visible" },
                new() { TileIndex = midTile, Column = 11, Row = 10, VisibilityState = "Visible" },
                new() { TileIndex = dstTile, Column = 12, Row = 10, VisibilityState = "Visible" }
            };
            v39.Diplomacy.KnownMinorFactions = new()
            {
                new() { MinorEmpireIndex = 5, Name = "Scythians", IsPeaceful = true },
                new() { MinorEmpireIndex = 6, Name = "Raiders", IsPeaceful = false }
            };
            var routeDto = new RoutePreviewResponseDto
            {
                Succeeded = true, TotalSteps = 2, TurnsRequired = 0,
                Steps = new()
                {
                    new() { StepIndex = 1, TileIndex = midTile, Column = 11, Row = 10, TurnIndex = 0, EnterCostMp = 1f, RemainingMpAfter = 3f, IsExplored = true },
                    new() { StepIndex = 2, TileIndex = dstTile, Column = 12, Row = 10, TurnIndex = 0, EnterCostMp = 1f, RemainingMpAfter = 2f, IsExplored = true }
                }
            };
            v39.Military.VisibleForeignArmies = new() { new() { ArmyGuid = 1525UL, OwnerEmpireIndex = 5, Column = 11, Row = 10, TileIndex = midTile, CombatStrength = 25f } };
            string peacefulRoute = LiveMapDatabase.FormatRoutePreview(v39, scout, 12, 10, routeDto);
            Assert(peacefulRoute.Contains("[VISIBLE FOREIGN ARMY ON PATH]") && peacefulRoute.Contains("PeacefulMinor") &&
                   !peacefulRoute.Contains("trigger combat") && !peacefulRoute.Contains("at war with you"),
                "A visible peaceful minor was treated as hostile or guaranteed safe transit.");

            v39.Military.VisibleForeignArmies = new() { new() { ArmyGuid = 1526UL, OwnerEmpireIndex = 6, Column = 11, Row = 10, TileIndex = midTile, CombatStrength = 25f } };
            string hostileRoute = LiveMapDatabase.FormatRoutePreview(v39, scout, 12, 10, routeDto);
            Assert(hostileRoute.Contains("**[VISIBLE FOREIGN ARMY ON PATH]**") &&
                   hostileRoute.Contains("Peaceful=False") && !hostileRoute.Contains("triggers combat"),
                "The native nonpeaceful flag was lost or converted into a guaranteed attack.");
            v39.Diplomacy.KnownMinorFactions.Clear();
            string unknownRoute=LiveMapDatabase.FormatRoutePreview(v39,scout,12,10,routeDto);
            Assert(unknownRoute.Contains(",Unknown,Str=") && !unknownRoute.Contains("Unmet/Hostile") &&
                !unknownRoute.Contains("triggers combat") && !unknownRoute.Contains("no combat"),
                "An unconfirmed relationship was changed to either hostility or guaranteed peace.");

            // (e) FB#40 & FB#41: Patronage panel distinguishes Stock vs AllEmpiresPool + exact 4-level thresholds, AND
            // Mercenary rental suppresses Amplitude's latched stale AISnapshots RentArmyFailure when live prerequisites are satisfied!
            var v40 = BuildBaseEra1View();
            v40.Economy.MoneyStock = 128.7f;
            v40.Military.VisibleForeignArmies = new()
            {
                new() { ArmyGuid = 1074UL, OwnerEmpireIndex = 5, Column = 11, Row = 18, TileIndex = 18 * 76 + 11, CombatStrength = 37f, IsLocked = false, ViewerBattleSlot = -1 }
            };
            v40.Diplomacy.KnownMinorFactions = new()
            {
                new()
                {
                    MinorEmpireIndex = 5, Name = "Hurrians", IsPeaceful = false, Status = "Zenith", RemainingLifeTurns = 17f,
                    MyPatronageStock = 36f, TotalPatronage = 36f, MyPatronageNet = 6f, MyPatronageShare = 1.0f,
                    PatronageLevelApplied = 1, CurrentPermission = "RentArmy, NonAggression, AllowInvestment",
                    PatronageGroups = new() { new() { Level = 2, RequiredStock = 50, RequiredShare = 0.30f } },
                    LowMoneyPatronageCost = 6f, MediumMoneyPatronageCost = 12f, HighMoneyPatronageCost = 24f,
                    LowInfluencePatronageCost = 4f, MediumInfluencePatronageCost = 8f, HighInfluencePatronageCost = 16f,
                    RentableArmies = new()
                    {
                        new() { ArmyGuid = 1074UL, Column = 11, Row = 18, CombatStrength = 37f, UnitCount = 2, RentCost = 10f, CanRentNow = false, RentFailureFlags = "ActionLocked, NotEnoughMoney, ArmyLocked, TargetNotVisible | None" }
                    }
                }
            };
            string dipPanel = EnginePanelInspector.InspectPanel(v40, "minors", null);
            Assert(dipPanel.Contains("MyPatronageStock=`36` (AllEmpiresPool=`36` [sum of all empires' stocks, NOT a cap]") &&
                   dipPanel.Contains("NextLevel=2 requires MyPatronageStock>=50 & Share>=30%") &&
                   dipPanel.Contains("ongoing per-turn stream upkeep") &&
                   dipPanel.Contains("READY_LIVE_CHECK") &&
                   !dipPanel.Contains("Flags=ActionLocked, NotEnoughMoney"),
                $"FB#40/FB#41 diplomacy panel must clarify Stock vs AllEmpiresPool, next-level threshold, stream upkeep, and READY_LIVE_CHECK without latched stale flags. Got:\n{dipPanel}");

            // FB#41 pre-flight validator MUST allow OrderRentArmy through (returns null) when live permission/money/visibility/unlocked all pass despite latched CanRentNow=false!
            string? liveRentErr = Tools.SimulationOrderToolHandler.ValidateAgainstLiveState(new GameActionCommandDto
            {
                ActionType = "rent_mercenary_army",
                Parameters = new Dictionary<string, string> { ["minorEmpireIndex"] = "5", ["armyGuid"] = "1074" }
            }, v40);
            Assert(liveRentErr == null,
                $"FB#41 pre-flight validator MUST NOT block legal OrderRentArmy on latched stale AISnapshots CanRentNow=False when RentArmy + Money + LiveVisible + Unlocked all hold. Got: {liveRentErr}");

            // While a genuinely blocked army (e.g. IsDefenderArmy OR missing live vision) MUST still be cleanly blocked!
            v40.Military.VisibleForeignArmies.Clear();
            string? fogRentErr = Tools.SimulationOrderToolHandler.ValidateAgainstLiveState(new GameActionCommandDto
            {
                ActionType = "rent_mercenary_army",
                Parameters = new Dictionary<string, string> { ["minorEmpireIndex"] = "5", ["armyGuid"] = "1074" }
            }, v40);
            Assert(fogRentErr != null && fogRentErr.Contains("ERROR [MercenaryRentLocked]") && fogRentErr.Contains("TargetNotVisible"),
                $"FB#41 pre-flight validator must still block rent_mercenary_army cleanly when army is genuinely out of live vision. Got: {fogRentErr}");
        });
    }
}
