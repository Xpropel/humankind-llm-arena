using System.Net;
using System.Text;
using System.Text.Json;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private sealed class Round05BStubHandler : HttpMessageHandler
    {
        private readonly Func<HttpRequestMessage, string, HttpResponseMessage> _respond;
        public int Calls { get; private set; }
        public string? LastPath { get; private set; }

        public Round05BStubHandler(Func<HttpRequestMessage, string, HttpResponseMessage> respond) => _respond = respond;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Calls++;
            LastPath = request.RequestUri?.AbsolutePath;
            string body = request.Content == null ? string.Empty : await request.Content.ReadAsStringAsync(cancellationToken);
            return _respond(request, body);
        }
    }

    public static void RunDeepRound05BTests(Action<string, Action> run)
    {
        RunArmyCard289(run);
        run("DeepR5B-1: RequestArmyUnitsAction (army_unit_actions) selector, BridgeApiClient scope/FoW validation, FormatArmyActionsPanel, and zero cross-partial static-init", () =>
        {
            string handlerSrc = V065Source("src/HumankindLLMBridge/Orders/CombatAndAirPreviews.ArmyActions.cs");
            string handlerCode = V065Code("src/HumankindLLMBridge/Orders/CombatAndAirPreviews.ArmyActions.cs");
            string httpCode = V065Code("src/HumankindLLMBridge/BridgeHttpServer.cs");
            string clientCode = V065Code("src/HumankindArena.Orchestrator/BridgeApiClient.cs");

            Assert(handlerCode.Contains("RequestArmyUnitsAction", StringComparison.Ordinal) &&
                   handlerCode.Contains("InspectArmyUnitsAction", StringComparison.Ordinal) &&
                   handlerCode.Contains("PreallocateArmyUnitsActionRequest", StringComparison.Ordinal) &&
                   !handlerCode.Contains("LocalEmpire", StringComparison.OrdinalIgnoreCase) &&
                   !handlerCode.Contains("EffectMapper", StringComparison.Ordinal),
                "CombatAndAirPreviews.ArmyActions.cs must wire RequestArmyUnitsAction with pre-allocation and zero LocalEmpire/EffectMapper.");
            Assert(httpCode.Contains("army-unit-actions", StringComparison.Ordinal) &&
                   httpCode.Contains("InspectArmyUnitsAction", StringComparison.Ordinal),
                "BridgeHttpServer.cs must route POST /api/v1/empires/{id}/army-unit-actions.");
            Assert(clientCode.Contains("TryArmyUnitsActionAsync", StringComparison.Ordinal) &&
                   clientCode.Contains("army-unit-actions", StringComparison.Ordinal),
                "BridgeApiClient.cs must expose TryArmyUnitsActionAsync.");

            // Zero cross-partial static-init dependencies across CombatAndAirPreviews*.cs and MilitaryAndCombatExtractor*.cs.
            string ordersDir = Path.Combine(TestProjectRoot, "src", "HumankindLLMBridge", "Orders");
            var combatPreviewFiles = Directory.GetFiles(ordersDir, "CombatAndAirPreviews*.cs")
                .OrderBy(p => p, StringComparer.OrdinalIgnoreCase)
                .Select(p => (Path.GetFileName(p), File.ReadAllText(p)))
                .ToList();
            var combatViolations = FindCrossPartialStaticInitViolations(combatPreviewFiles);
            Assert(combatViolations.Count == 0,
                $"Cross-partial static-init violation in CombatAndAirPreviews*.cs:\n{string.Join("\n", combatViolations)}");

            string extractorsDir = Path.Combine(TestProjectRoot, "src", "HumankindLLMBridge", "Extractors");
            var extractorFiles = Directory.GetFiles(extractorsDir, "MilitaryAndCombatExtractor*.cs")
                .OrderBy(p => p, StringComparer.OrdinalIgnoreCase)
                .Select(p => (Path.GetFileName(p), File.ReadAllText(p)))
                .ToList();
            var extractorViolations = FindCrossPartialStaticInitViolations(extractorFiles);
            Assert(extractorViolations.Count == 0,
                $"Cross-partial static-init violation in MilitaryAndCombatExtractor*.cs:\n{string.Join("\n", extractorViolations)}");

            // Selector parser tests.
            var view = BuildBaseEra1View();
            view.Meta.GameId = "game-r5b";
            view.Meta.LoadId = "load-r5b";
            view.Meta.SandboxFrame = 120;
            view.Map.HexTilesIncluded = true;
            int visTile = 15 * view.Meta.WorldWidth + 22;
            int fogTile = 15 * view.Meta.WorldWidth + 23;
            view.Map.ExploredHexTiles = new List<HexTileCompleteState>
            {
                new() { TileIndex = visTile, Column = 22, Row = 15, VisibilityState = "LiveVisible" },
                new() { TileIndex = fogTile, Column = 23, Row = 15, VisibilityState = "ExploredFogged" }
            };
            view.Military.OwnArmies[0].Units.Add(new UnitCompleteState
            {
                UnitGuid = 602UL,
                DefinitionName = "Unit_Era6_SiegeHowitzer",
                LocalizedName = "Siege Artillery",
                CombatStrength = 52f,
                HealthRatio = 1f,
                MovementRatio = 1f
            });

            Assert(EnginePanelInspector.TryParseArmyActionsSelector("army_actions:501", view, out ulong parsedArmy, out int? parsedTile) &&
                   parsedArmy == 501UL && !parsedTile.HasValue,
                "TryParseArmyActionsSelector must parse army_actions:<armyId>.");
            Assert(EnginePanelInspector.TryParseArmyActionsSelector("army_actions:501:22,15", view, out parsedArmy, out parsedTile) &&
                   parsedArmy == 501UL && parsedTile == visTile,
                "TryParseArmyActionsSelector must parse army_actions:<armyId>:<x>,<y>.");
            Assert(EnginePanelInspector.TryParseArmyActionsSelector($"army_actions:501:{visTile}", view, out parsedArmy, out parsedTile) &&
                   parsedArmy == 501UL && parsedTile == visTile,
                "TryParseArmyActionsSelector must parse army_actions:<armyId>:<tileIndex>.");
            Assert(!EnginePanelInspector.TryParseArmyActionsSelector("army_actions:0", view, out _, out _) &&
                   !EnginePanelInspector.TryParseArmyActionsSelector("army_actions:abc", view, out _, out _) &&
                   !EnginePanelInspector.TryParseArmyActionsSelector("army_actions:501:999,999", view, out _, out _),
                "TryParseArmyActionsSelector must reject zero/non-numeric/out-of-bounds selectors.");

            // BridgeApiClient round-trip + seat/FoW/roster validation.
            ArmyUnitsActionResponseDto? scriptedReply = null;
            var stub = new Round05BStubHandler((reqMsg, rawBody) =>
            {
                var json = JsonSerializer.Serialize(scriptedReply);
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(json, Encoding.UTF8, "application/json")
                };
            });
            using var client = new BridgeApiClient(new HttpClient(stub) { BaseAddress = new Uri("http://127.0.0.1:18765") });
            client.BindLiveMatch(new GameOverviewDto
            {
                IsInGame = true,
                GameId = "game-r5b",
                LoadId = "load-r5b",
                PluginVersion = "0.6.17",
                Turn = 12
            });
            client.BindPlayerTurn(12);

            var validReq = new ArmyUnitsActionRequestDto
            {
                Viewer = 0,
                GameId = "game-r5b",
                LoadId = "load-r5b",
                Turn = 12,
                ArmyGuid = 501UL,
                TargetTileIndex = visTile
            };
            scriptedReply = new ArmyUnitsActionResponseDto
            {
                Selection = validReq,
                SandboxFrame = 121,
                Succeeded = true,
                RequestStatus = "Ok",
                ArmyGuid = 501UL,
                TargetTileIndex = visTile,
                TargetColumn = 22,
                TargetRow = 15,
                Units = new List<ArmyUnitActionsRowDto>
                {
                    new()
                    {
                        UnitGuid = 601UL,
                        DefinitionName = "Unit_Era1_Scout",
                        LocalizedName = "Scout",
                        Actions = new List<ArmyUnitActionEntryDto>
                        {
                            new() { ActionName = "Ransack", ActionValue = 2, IsValid = true, FailureFlags = "None" },
                            new() { ActionName = "CreateCamp", ActionValue = 6, IsValid = true, FailureFlags = "None" },
                            new() { ActionName = "Bombard", ActionValue = 19, IsValid = false, FailureFlags = "DontHaveAbility" }
                        }
                    },
                    new()
                    {
                        UnitGuid = 602UL,
                        DefinitionName = "Unit_Era6_SiegeHowitzer",
                        LocalizedName = "Siege Artillery",
                        Actions = new List<ArmyUnitActionEntryDto>
                        {
                            new() { ActionName = "Bombard", ActionValue = 19, IsValid = true, FailureFlags = "None" },
                            new() { ActionName = "HealUnits", ActionValue = 13, IsValid = false, FailureFlags = "FullLifeUnitCantBeHealed" }
                        }
                    }
                }
            };

            var okReply = client.TryArmyUnitsActionAsync(validReq, view, CancellationToken.None).GetAwaiter().GetResult();
            Assert(okReply != null && okReply.Succeeded && stub.Calls == 1 &&
                   stub.LastPath == "/api/v1/empires/0/army-unit-actions",
                "TryArmyUnitsActionAsync must succeed for a verified own army and visible target tile.");

            // Reject foreign army and fogged tile BEFORE sending HTTP.
            int callsBefore = stub.Calls;
            var foreignReq = new ArmyUnitsActionRequestDto { Viewer = 0, GameId = "game-r5b", LoadId = "load-r5b", Turn = 12, ArmyGuid = 9999UL };
            var fogReq = new ArmyUnitsActionRequestDto { Viewer = 0, GameId = "game-r5b", LoadId = "load-r5b", Turn = 12, ArmyGuid = 501UL, TargetTileIndex = fogTile };
            Assert(client.TryArmyUnitsActionAsync(foreignReq, view, CancellationToken.None).GetAwaiter().GetResult() == null &&
                   client.TryArmyUnitsActionAsync(fogReq, view, CancellationToken.None).GetAwaiter().GetResult() == null &&
                   stub.Calls == callsBefore,
                "TryArmyUnitsActionAsync must fail-closed locally on foreign army or fogged target tile without issuing HTTP.");

            // Reject response containing a foreign unit GUID not in own army.
            scriptedReply.Units[0].UnitGuid = 77777UL;
            Assert(client.TryArmyUnitsActionAsync(validReq, view, CancellationToken.None).GetAwaiter().GetResult() == null,
                "TryArmyUnitsActionAsync must discard responses containing foreign/unowned unit GUIDs.");
            scriptedReply.Units[0].UnitGuid = 601UL;

            // Formatter rendering check.
            string panel = EnginePanelInspector.FormatArmyActionsPanel(view, okReply!);
            Assert(panel.Contains("## Mixed-Army Per-Unit Actions | E0 T12 F121", StringComparison.Ordinal) &&
                   panel.Contains("unitId=`601`", StringComparison.Ordinal) &&
                   panel.Contains("Ready (2): [Ransack, CreateCamp]", StringComparison.Ordinal) &&
                   panel.Contains("Bombard(DontHaveAbility)", StringComparison.Ordinal) &&
                   panel.Contains("unitId=`602`", StringComparison.Ordinal) &&
                   panel.Contains("Ready (1): [Bombard]", StringComparison.Ordinal) &&
                   panel.Contains("HealUnits(FullLifeUnitCantBeHealed)", StringComparison.Ordinal) &&
                   panel.Contains("Native RequestArmyUnitsAction", StringComparison.Ordinal),
                $"FormatArmyActionsPanel must clearly render per-unit Ready & Blocked actions for mixed armies:\n{panel}");

            string unavail = EnginePanelInspector.FormatArmyActionsPanel(view, new ArmyUnitsActionResponseDto
            {
                Selection = validReq,
                Succeeded = false,
                RequestStatus = "OutOfScope"
            });
            Assert(unavail.Contains("Unavailable", StringComparison.Ordinal) && unavail.Contains("OutOfScope", StringComparison.Ordinal),
                "FormatArmyActionsPanel must clearly render unavailable status.");
            _ = handlerSrc;
        });

        run("DeepR5B-2: Own combat & mobility properties (SiegeWorksNet, Bombard bonuses, Ambush/District, Rail/Ocean mults, Ransack/StealTrade, NavalTransport, ActionDoneInBattleFlags) + foreign desensitization", () =>
        {
            string cpCode = V065Code("src/HumankindLLMBridge/Extractors/MilitaryAndCombatExtractor.CombatProps.cs");
            foreach (string token in new[]
                     {
                         "SiegeWorksNet", "BombardCenterStrengthBonus", "BombardSplashStrengthBonus",
                         "AmbushBonusCombatStrength", "DistrictCombatStrengthBonus",
                         "RailSpeedMultiplier", "OceanSpeedMultiplier",
                         "RansackDurationReduction", "StealTradePower",
                         "ActionDoneInBattleFlags", "LandSpeed", "NavalSpeed",
                         "NavalTransportDefinition", "BestNavalTransportDefinition"
                     })
            {
                Assert(cpCode.Contains(token, StringComparison.Ordinal),
                    $"MilitaryAndCombatExtractor.CombatProps.cs must bind IL-verified property `{token}`.");
            }
            Assert(!cpCode.Contains("LocalEmpire", StringComparison.OrdinalIgnoreCase) &&
                   !cpCode.Contains("EffectMapper", StringComparison.Ordinal) &&
                   !cpCode.Contains("DefinitionInspector", StringComparison.Ordinal),
                "MilitaryAndCombatExtractor.CombatProps.cs must have ZERO LocalEmpire or EffectMapper/DefinitionInspector tokens.");

            var view = BuildBaseEra1View();
            view.Military.OwnBestNavalTransportDefinitionName = "Unit_NavalTransport_Era5_SteamTransport";
            var army = view.Military.OwnArmies[0];
            army.OwnCondition = new OwnArmyConditionDto
            {
                SiegeWorksNet = 8f,
                SiegeWorksNetExact = 8m,
                LandSpeed = 4f,
                NavalSpeed = 6f,
                NavalTransportDefinitionName = "Unit_NavalTransport_Era5_SteamTransport",
                RoadSpeedMultiplier = 1f, // baseline 1x -> omitted
                RailSpeedMultiplier = 3f,
                OceanSpeedMultiplier = 1.5f,
                RansackDurationReduction = 1f,
                StealTradePower = 2f
            };
            var unit = army.Units[0];
            unit.OwnCondition = new OwnUnitConditionDto
            {
                SiegeWorksNet = 4f,
                SiegeWorksNetExact = 4m,
                BombardCenterStrengthBonus = 5f,
                BombardSplashStrengthBonus = -2f,
                AmbushBonusCombatStrength = 4f,
                DistrictCombatStrengthBonus = 3f,
                RoadSpeedMultiplier = 1f,
                RailSpeedMultiplier = 3f,
                OceanSpeedMultiplier = 1.5f,
                StealTradePower = 2f,
                NavalTransportDefinitionName = "Unit_NavalTransport_Era5_SteamTransport"
            };

            string armyPanel = EnginePanelInspector.InspectPanel(view, "military", "501");
            Assert(armyPanel.Contains("Combat/Mobility:", StringComparison.Ordinal) &&
                   armyPanel.Contains("SiegeWorksNet=+8/t", StringComparison.Ordinal) &&
                   armyPanel.Contains("LandSpeed=4", StringComparison.Ordinal) &&
                   armyPanel.Contains("NavalSpeed=6", StringComparison.Ordinal) &&
                   armyPanel.Contains("RailSpeedMult=3x", StringComparison.Ordinal) &&
                   armyPanel.Contains("OceanSpeedMult=1.5x", StringComparison.Ordinal) &&
                   armyPanel.Contains("RansackDurationReduction=+1", StringComparison.Ordinal) &&
                   armyPanel.Contains("StealTradePower=2", StringComparison.Ordinal) &&
                   armyPanel.Contains("Unit_NavalTransport_Era5_SteamTransport", StringComparison.Ordinal) &&
                   !armyPanel.Contains("RoadSpeedMult=1x", StringComparison.Ordinal),
                $"Own army detail must render non-default combat/mobility props and omit baseline 1x multipliers:\n{armyPanel}");

            Assert(armyPanel.Contains("CombatProps:", StringComparison.Ordinal) &&
                   armyPanel.Contains("BombardCenterBonus=+5", StringComparison.Ordinal) &&
                   armyPanel.Contains("BombardSplashBonus=-2", StringComparison.Ordinal) &&
                   armyPanel.Contains("AmbushBonus=+4", StringComparison.Ordinal) &&
                   armyPanel.Contains("DistrictBonus=+3", StringComparison.Ordinal),
                $"Own unit detail must render non-zero combat bonuses including negative splash modifiers:\n{armyPanel}");

            // BattleUnit ActionDoneInBattleFlags: shown ONLY for viewer's own battle unit, never foreign.
            view.Military.ActiveBattles.Add(new BattleCompleteState
            {
                BattleGuid = 9100UL,
                AttackerEmpireIndex = 0,
                DefenderEmpireIndex = 1,
                BattleType = "Normal",
                BattleState = "ContenderRound",
                BattleUnits = new List<BattleUnitDto>
                {
                    new() { OwnBattleUnitGuid = 9101UL, EmpireIndex = 0, State = "Deployed", IsVisibleToViewer = true, OwnActionDoneInBattleFlags = "HasMoved|HasAttacked" },
                    new() { OwnBattleUnitGuid = 9102UL, EmpireIndex = 1, State = "Deployed", IsVisibleToViewer = true, OwnActionDoneInBattleFlags = "HasKilled" }
                }
            });
            string overview = EnginePanelInspector.InspectPanel(view, "military", null);
            Assert(overview.Contains("BestNavalTransport=", StringComparison.Ordinal) &&
                   overview.Contains("OwnBattleActionFlags=[bu=9101:HasMoved|HasAttacked]", StringComparison.Ordinal) &&
                   !overview.Contains("bu=9102", StringComparison.Ordinal),
                $"Military overview must display OwnBestNavalTransport and own-only ActionDoneInBattleFlags:\n{overview}");

            // Foreign desensitization must strip OwnCondition (all private combat/mobility props) to null.
            HumankindLLMBridge.ForeignArmyDesensitizer.Sanitize(army);
            Assert(army.OwnCondition == null && army.Units[0].OwnCondition == null,
                "ForeignArmyDesensitizer must clear OwnCondition on foreign armies and units.");
        });

        run("DeepR5B-3: Active RansackInfo rewards/war-support/trade-routes & InfiltrationInfo.InfiltrationGains render in dedicated panel and FieldOperationsPanel", () =>
        {
            var view = BuildBaseEra1View();
            view.Meta.Turn = 180;
            view.Military.ActiveRansacks.Add(new ActiveRansackDto
            {
                ArmyGuid = 501UL,
                ArmyEmpireIndex = 0,
                TargetEmpireIndex = 2,
                TileIndex = 15 * view.Meta.WorldWidth + 24,
                Column = 24,
                Row = 15,
                TargetType = "District",
                DistrictDefinitionName = "Extension_Base_Science",
                IsAdministrativeCenter = true,
                RemainingTurns = 2,
                InitialDuration = 4,
                HealthRatioExact = 0.6m,
                ExtraHealthRatioExact = 0.15m,
                MoneyRewardEstimated = new RewardsRangePreviewDto { MinExact = 120m, MaxExact = 180m },
                ScienceRewardEstimated = new RewardsRangePreviewDto { MinExact = 45m, MaxExact = 45m },
                PopulationRewardEstimated = new PopulationRewardPreviewDto { MinExact = 1m, MaxExact = 1m, DestinationSettlementGuid = 791UL },
                DiplomaticMoralGainForInitiatorExact = 5m,
                DiplomaticMoralGainForTargetExact = -8m,
                AffectedTradeRouteCount = 2,
                AffectedTradeRoutes = new List<AffectedTradeRouteDto>
                {
                    new() { ResourceOwnerEmpireIndex = 2, DestinationEmpireIndex = 1 },
                    new() { ResourceOwnerEmpireIndex = null, DestinationEmpireIndex = 2 }
                }
            });
            view.Military.ActiveInfiltrations.Add(new ActiveInfiltrationDto
            {
                ArmyGuid = 501UL,
                OwnUnitGuid = 601UL,
                ArmyEmpireIndex = 0,
                TargetEmpireIndex = 2,
                TargetGuid = 0,
                TileIndex = 15 * view.Meta.WorldWidth + 25,
                Column = 25,
                Row = 15,
                InfiltrationType = "ExploitDistrict",
                InfiltrationTurnsRemaining = 1,
                InfiltrationTurnsTotal = 3,
                EffectTurnsRemaining = 5,
                EffectTurnsTotal = 5,
                IsFinished = false,
                Gains = new InfiltrationGainsDto
                {
                    MoneyExact = 25m,
                    ScienceExact = 12m,
                    ResourceAccess = "Resource03",
                    ResourceAccessCount = 2,
                    LeverageGain = 15,
                    LeverageAgainstEmpireIndex = 2
                }
            });

            string dedicated = EnginePanelInspector.FormatRansacksAndInfiltrationsPanel(view);
            Assert(dedicated.Contains("## Active Ransacks, Infiltrations & Trade Thefts | E0 T180", StringComparison.Ordinal) &&
                   dedicated.Contains("[AdminCenter]", StringComparison.Ordinal) &&
                   dedicated.Contains("Money=120-180", StringComparison.Ordinal) &&
                   dedicated.Contains("Sci=45", StringComparison.Ordinal) &&
                   dedicated.Contains("Pop=1", StringComparison.Ordinal) &&
                   dedicated.Contains("WarSupport(Init=+5,Tgt=-8)", StringComparison.Ordinal) &&
                   dedicated.Contains("SeveredTradeRoutes=2", StringComparison.Ordinal) &&
                   dedicated.Contains("PopRewardDestinationSettlement=`791`", StringComparison.Ordinal) &&
                   dedicated.Contains("AffectedTradeRoutePairs: [E2->E1, E?->E2]", StringComparison.Ordinal) &&
                   dedicated.Contains("unitId=`601`", StringComparison.Ordinal) &&
                   dedicated.Contains("SetupLeft=`1/3`t", StringComparison.Ordinal) &&
                   dedicated.Contains("EffectLeft=`5/5`t", StringComparison.Ordinal) &&
                   dedicated.Contains("Money=+25", StringComparison.Ordinal) &&
                   dedicated.Contains("Sci=+12", StringComparison.Ordinal) &&
                   dedicated.Contains("Resource=Resource03x2", StringComparison.Ordinal) &&
                   dedicated.Contains("Leverage=+15 vs E2", StringComparison.Ordinal),
                $"FormatRansacksAndInfiltrationsPanel must render full rewards, war-support, severed trade routes, and InfiltrationGains:\n{dedicated}");

            // Same panel reachable via military targetId="ransack", "ransacks", "infiltrations".
            Assert(EnginePanelInspector.InspectPanel(view, "military", "ransack") == dedicated &&
                   EnginePanelInspector.InspectPanel(view, "military", "ransacks") == dedicated &&
                   EnginePanelInspector.InspectPanel(view, "military", "infiltrations") == dedicated,
                "view_panel(tab=military) must route ransack / ransacks / infiltrations to FormatRansacksAndInfiltrationsPanel.");

            // FieldOperationsPanel also surfaces concise ransack/infiltration details.
            string ops = EnginePanelInspector.InspectPanel(view, "military", "operations");
            Assert(ops.Contains("Money=120-180", StringComparison.Ordinal) &&
                   ops.Contains("SeveredTradeRoutes=2", StringComparison.Ordinal) &&
                   ops.Contains("Leverage=+15 vs E2", StringComparison.Ordinal) &&
                   ops.Contains("SetupLeft=1/3", StringComparison.Ordinal),
                $"FieldOperationsPanel must surface concise ransack rewards & infiltration gains:\n{ops}");
        });

        run("DeepR5B-4: Fixes ALL 4 live R4 military/operations & military routing bugs (no bogus Riflemen spam, no HackingRadius=1 on Tanks, no Radius=0 on Siege Howitzers, UnknownMilitarySelector)", () =>
        {
            string unitOpsCode = V065Code("src/HumankindLLMBridge/Extractors/UnitOperations.cs");
            Assert(unitOpsCode.Contains("UnitTagAsAbility.TrackArmy", StringComparison.Ordinal) &&
                   unitOpsCode.Contains("UnitTagAsAbility.DisorganizeArmy", StringComparison.Ordinal) &&
                   unitOpsCode.Contains("UnitTagAsAbility.NuclearStrike", StringComparison.Ordinal) &&
                   unitOpsCode.Contains("DefAbilityBits", StringComparison.Ordinal),
                "UnitOperations.cs must gate HackingRadius on TrackArmy/DisorganizeArmy/Agent and StrikeRadius on NuclearStrike/>0.");

            var view = BuildBaseEra1View();
            view.Meta.Turn = 356;
            view.Military.OwnArmies.Clear();

            // 25 regular Riflemen/Tank armies carrying legacy baseline Operations (StrikeRadius=0, BombardPerTurn=0, HackingRadius=1).
            for (int i = 0; i < 25; i++)
            {
                view.Military.OwnArmies.Add(new ArmyCompleteState
                {
                    ArmyGuid = (ulong)(7000 + i),
                    OwnerEmpireIndex = 0,
                    Column = 10 + (i % 10),
                    Row = 10 + (i / 10),
                    TileIndex = (10 + (i / 10)) * view.Meta.WorldWidth + (10 + (i % 10)),
                    IsLocked = false,
                    Units = new List<UnitCompleteState>
                    {
                        new()
                        {
                            UnitGuid = (ulong)(8000 + i),
                            DefinitionName = i % 2 == 0 ? "Unit_Era5_Riflemen" : "Unit_Era6_MainBattleTank",
                            AttackRange = 1f,
                            HealthRatio = 1f,
                            MovementRatio = 1f,
                            LandSpeed = 4f,
                            OwnAbilityTags = new List<string>(),
                            Operations = new UnitOperationsDto { StrikeRadius = 0f, BombardPerTurn = 0f, HackingRadius = 1f }
                        }
                    }
                });
            }

            // 1 Siege Howitzer (Artillery, AttackRange=6, StrikeRadius=0, BombardPerTurn=1, HackingRadius=1 from legacy snapshot).
            view.Military.OwnArmies.Add(new ArmyCompleteState
            {
                ArmyGuid = 7501UL,
                OwnerEmpireIndex = 0,
                Column = 20,
                Row = 15,
                TileIndex = 15 * view.Meta.WorldWidth + 20,
                IsLocked = false,
                Units = new List<UnitCompleteState>
                {
                    new()
                    {
                        UnitGuid = 8501UL,
                        DefinitionName = "Unit_Era6_SiegeHowitzer",
                        AttackRange = 6f,
                        HealthRatio = 1f,
                        MovementRatio = 1f,
                        LandSpeed = 4f,
                        OwnAbilityTags = new List<string> { "Artillery", "MultiBombard" },
                        Operations = new UnitOperationsDto { StrikeRadius = 0f, BombardPerTurn = 1f, HackingRadius = 1f },
                        OwnCondition = new OwnUnitConditionDto { BombardCenterStrengthBonus = 4f }
                    }
                }
            });

            // 1 real Spy/Agent unit (TrackArmy + Stealth, HackingRadius=2).
            view.Military.OwnArmies.Add(new ArmyCompleteState
            {
                ArmyGuid = 7502UL,
                OwnerEmpireIndex = 0,
                Column = 21,
                Row = 15,
                TileIndex = 15 * view.Meta.WorldWidth + 21,
                IsLocked = false,
                Units = new List<UnitCompleteState>
                {
                    new()
                    {
                        UnitGuid = 8502UL,
                        DefinitionName = "Unit_Era6_Spy",
                        AttackRange = 1f,
                        HealthRatio = 1f,
                        MovementRatio = 1f,
                        LandSpeed = 5f,
                        OwnAbilityTags = new List<string> { "Agent", "Stealth", "WatchCity", "TrackArmy" },
                        Operations = new UnitOperationsDto { HackingRadius = 2f }
                    }
                }
            });

            string opsPanel = EnginePanelInspector.InspectPanel(view, "military", "operations");

            // Bug 1: NONE of the 25 regular Riflemen/Tank armies appear; NO "Abilities=[No special operation listed]" spam!
            Assert(!opsPanel.Contains("No special operation listed", StringComparison.Ordinal) &&
                   !opsPanel.Contains("armyId=7000", StringComparison.Ordinal) &&
                   !opsPanel.Contains("armyId=7024", StringComparison.Ordinal),
                $"Bug 1: Regular Riflemen/Tank armies must NOT appear as 'No special operation listed' in military/operations:\n{opsPanel}");

            // Bug 2: No HackingRadius=1 on Riflemen/Tanks/Howitzers; real Spy shows HackingRadius=2!
            Assert(!opsPanel.Contains("HackingRadius=1", StringComparison.Ordinal) &&
                   opsPanel.Contains("HackingRadius=2", StringComparison.Ordinal),
                $"Bug 2: HackingRadius must only render for TrackArmy/DisorganizeArmy/Agent units (never Riflemen/Tanks/Howitzers):\n{opsPanel}");

            // Bug 3: Siege Howitzer renders BombardRange=6, CapacityPerTurn=1, MultiBombard, BombardCenterBonus=+4 — NEVER Radius=0!
            Assert(!opsPanel.Contains("Radius=0", StringComparison.Ordinal) &&
                   opsPanel.Contains("unitId=8501", StringComparison.Ordinal) &&
                   opsPanel.Contains("artillery_strike", StringComparison.Ordinal) &&
                   opsPanel.Contains("MultiBombard", StringComparison.Ordinal) &&
                   opsPanel.Contains("BombardRange=6", StringComparison.Ordinal) &&
                   opsPanel.Contains("CapacityPerTurn=1", StringComparison.Ordinal) &&
                   opsPanel.Contains("BombardCenterBonus=+4", StringComparison.Ordinal),
                $"Bug 3: Siege Howitzer must display true BombardRange=6 and CapacityPerTurn=1 instead of Radius=0:\n{opsPanel}");

            // Bug 4: Static selector classification & UnknownMilitarySelector error message.
            Assert(EnginePanelInspector.IsRecognizedStaticMilitarySelector("operations") &&
                   EnginePanelInspector.IsRecognizedStaticMilitarySelector("ransack") &&
                   EnginePanelInspector.IsRecognizedStaticMilitarySelector("ransacks") &&
                   EnginePanelInspector.IsRecognizedStaticMilitarySelector("infiltrations") &&
                   EnginePanelInspector.IsRecognizedStaticMilitarySelector("air") &&
                   EnginePanelInspector.IsRecognizedStaticMilitarySelector("501") &&
                   EnginePanelInspector.IsRecognizedStaticMilitarySelector("battle:99") &&
                   !EnginePanelInspector.IsRecognizedStaticMilitarySelector("nonexistent_tab") &&
                   !EnginePanelInspector.IsRecognizedStaticMilitarySelector("foobar"),
                "IsRecognizedStaticMilitarySelector must distinguish valid static military selectors from unknown strings.");

            string unknownErr = EnginePanelInspector.FormatUnknownMilitarySelectorError("bogus");
            Assert(unknownErr.StartsWith("ERROR [UnknownMilitarySelector]:", StringComparison.Ordinal) &&
                   unknownErr.Contains("army_actions:<armyId>", StringComparison.Ordinal) &&
                   unknownErr.Contains("ransack", StringComparison.Ordinal) &&
                   unknownErr.Contains("operations", StringComparison.Ordinal) &&
                   unknownErr.Contains("late_war", StringComparison.Ordinal) &&
                   unknownErr.Contains("nuclear:<squadronId>", StringComparison.Ordinal),
                $"FormatUnknownMilitarySelectorError must emit explicit UnknownMilitarySelector listing valid selectors:\n{unknownErr}");
        });

        run("DeepR5B-5: All Round 5B exclusive files stay strictly <= 980 lines with zero EffectMapper/LocalEmpire leaks in Extractors/Orders", () =>
        {
            (string Path, int MaxLines)[] caps =
            {
                ("src/HumankindArena.Contracts/ArmyUnitActionAndCombatModels.cs", 980),
                ("src/HumankindLLMBridge/Extractors/MilitaryAndCombatExtractor.cs", 970),
                ("src/HumankindLLMBridge/Extractors/MilitaryAndCombatExtractor.CombatProps.cs", 980),
                ("src/HumankindLLMBridge/Extractors/UnitOperations.cs", 980),
                ("src/HumankindLLMBridge/Orders/CombatAndAirPreviews.ArmyActions.cs", 980),
                ("src/HumankindLLMBridge/BridgeHttpServer.cs", 980),
                ("src/HumankindArena.Orchestrator/BridgeApiClient.cs", 980),
                ("src/HumankindArena.CliHost/Panels/FieldOperationsPanel.cs", 980),
                ("src/HumankindArena.CliHost/Panels/MilitaryRosterDetail.cs", 980),
                ("src/HumankindArena.CliHost/Panels/MilitaryAndDiplomacyPanels.cs", 980),
                ("src/HumankindArena.CliHost/Panels/MilitaryAndDiplomacyPanels.ArmyActions.cs", 980),
                ("src/HumankindArena.Orchestrator/Tests/DeepRound05BMixedArmyOpsCombatTests.cs", 980)
            };

            foreach (var (rel, cap) in caps)
            {
                Assert(V065FileExists(rel), $"Missing Round 5B file: {rel}");
                int lines = V065LineCount(rel);
                Assert(lines > 0 && lines <= cap, $"{rel} has {lines} lines (ceiling {cap}).");
            }
        });
    }
}
