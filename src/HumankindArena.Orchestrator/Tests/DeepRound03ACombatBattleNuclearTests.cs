using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    internal static void RunDeepRound03ACombatBattleNuclearTests(Action<string, Action> Run)
    {
        Run("Audit18.05 Native presentation callbacks and timer actions are not player commands",()=>{
            var v=BuildBaseEra1View();v.Meta.BridgeVersion="0.6.17";
            var schema=System.Text.Json.JsonSerializer.Serialize(TurnToolCatalog.AllSpecs["battle_command"].OpenAiDefinition);
            foreach(var op in new[]{"end_unstack","stop_waiting_third_party","swap_deploying_unit"})
            {
                var args=new Dictionary<string,string>{{"action",op},{"battleId","7001"}};
                Assert(!schema.Contains(op) && !EmpireTurnToolSession.CombatInputAllowed("battle_command",args,v) &&
                    SimulationOrderToolHandler.TranslateToBridgeCommand("test","battle_command",args,v).Cmd==null,
                    "Internal operation reached dispatch: "+op);
            }
            Assert(schema.Contains("swap_units") && schema.Contains("reorder_reserve") && schema.Contains("deploy_reserve") &&
                !schema.Contains("reserveUnitId"),"Lost ordinary cursor or reserve operations.");
            foreach(var f in new[]{"Orders/TacticalOrders.cs","Orders/PlayerBattleOrders.cs","Extractors/OwnBattleEligibility.cs"})
            {
                var src=V065Code("src/HumankindLLMBridge/"+f);
                Assert(!src.Contains("LocalEmpire") && !src.Contains("OrderBattleSwapDeployingUnit") &&
                    !src.Contains("OrderBattleEndUnstack") && !src.Contains("OrderBattleStopWaitingForThirdPartyReinforcement"),
                    "Unscoped player operation in "+f);
            }
        });

        Run("DeepRound03A-2: BattleTurnPanel renders IsAmbush, unstack/third-party eligibility, own war support, besieged city identity, and siege targets guidance", () =>
        {
            var view = BuildBaseEra1View();
            view.Meta.EmpireIndex = 0;
            view.Meta.Turn = 110;
            view.Meta.WorldWidth = 20;
            view.Meta.WorldHeight = 15;
            view.Diplomacy.MajorRelations.Add(new MajorDiplomaticRelationDto
            {
                OtherEmpireIndex = 1,
                OtherEmpireName = "Carthage",
                DiplomaticState = "War"
            });
            view.Diplomacy.MajorRelations.Add(new MajorDiplomaticRelationDto
            {
                OtherEmpireIndex = 2,
                OtherEmpireName = "Babylonians",
                DiplomaticState = "Peace"
            });

            // 2a: Ambush + Unstack + Third-party reinforcement wait + War support by units (including native 0m)
            view.Military.ActiveBattles.Add(new BattleCompleteState
            {
                BattleGuid = 7001UL,
                BattleType = "Land",
                BattleState = "Unstack",
                IsFinished = false,
                IsAmbush = true,
                CurrentRound = 0,
                MaximumRoundCount = 3,
                AttackerEmpireIndex = 0,
                DefenderEmpireIndex = 1,
                BattleTileIndex = 45,
                BattleColumn = 5,
                BattleRow = 2,
                ViewerTurn = new BattleViewerTurnDto
                {
                    EmpireIndex = 0,
                    CurrentTurn = 1,
                    BattleState = "Unstack",
                    ViewerRole = "Attacker",
                    OwnGroupRole = "Attacker",
                    OwnContenderVerified = true,
                    UnstackReady = false,
                    ForceAIControl = false,
                    AutoDeploy = false,


                    OwnWarSupportWonByUnitsExact = 12.5m,
                    OwnWarSupportLossByUnitsExact = 0m
                },
                Report = new BattleReportDto
                {
                    Available = true,
                    RoundCount = 0,
                    IsAmbush = true,
                    WaitingForThirdPartyReinforcement = true,
                    Units = new List<BattleReportUnitDto>()
                }
            });

            string ambushRendered = EnginePanelInspector.InspectPanel(view, "military", "battle:7001");
            Assert(ambushRendered.Contains("IsAmbush=True", StringComparison.Ordinal),
                $"Expected IsAmbush=True in BattleTurnPanel:\n{ambushRendered}");
            Assert(ambushRendered.Contains("Third-party reinforcement wait is active") &&
                    !ambushRendered.Contains("stop_waiting_third_party") && !ambushRendered.Contains("end_unstack"),
                "Keep the waiting state, never advertise an internal write.");
            Assert(ambushRendered.Contains("Won=`12.5`", StringComparison.Ordinal) &&
                   ambushRendered.Contains("Loss=`0`", StringComparison.Ordinal),
                $"Expected OwnWarSupportWonByUnitsExact=12.5 and native Loss=0 in BattleTurnPanel:\n{ambushRendered}");

            // Verify native IsAmbush=false is rendered distinctly from null
            view.Military.ActiveBattles[0].IsAmbush = false;
            view.Military.ActiveBattles[0].Report!.IsAmbush = false;
            string nonAmbushRendered = EnginePanelInspector.InspectPanel(view, "military", "battle:7001");
            Assert(nonAmbushRendered.Contains("IsAmbush=False", StringComparison.Ordinal),
                $"Expected IsAmbush=False to render distinctly from null:\n{nonAmbushRendered}");

            // 2b: Live R2 defect (qwen4-max #4) — Siege participant battle:<id> header + battle:<id>:targets guidance
            view.Military.ActiveBattles.Add(new BattleCompleteState
            {
                BattleGuid = 7002UL,
                BattleType = "Siege",
                BattleState = "Siege",
                IsFinished = false,
                IsAmbush = false,
                CurrentRound = 0,
                MaximumRoundCount = 3,
                AttackerEmpireIndex = 0,
                DefenderEmpireIndex = 1,
                BattleTileIndex = 66,
                BattleColumn = 6,
                BattleRow = 3,
                ViewerTurn = new BattleViewerTurnDto
                {
                    EmpireIndex = 0,
                    CurrentTurn = 1,
                    BattleState = "Siege",
                    ViewerRole = "Attacker",
                    OwnGroupRole = "Attacker",
                    OwnContenderVerified = true,
                    PlayerControlEnabled = true,
                    ForceAIControl = false,
                    AutoDeploy = false,
                    CanContinueSiegeNow = true,
                    CanAbandonSiegeNow = true
                },
                Report = new BattleReportDto
                {
                    Available = true,
                    RoundCount = 0,
                    Units = new List<BattleReportUnitDto>()
                }
            });
            view.Military.ActiveSieges.Add(new SiegeSummaryDto
            {
                SiegeGuid = 7102UL,
                BattleGuid = 7002UL,
                SettlementGuid = 8801UL,
                SettlementName = "Babylon",
                SiegeState = "WaitTurn",
                TileIndex = 66,
                Column = 6,
                Row = 3,
                BesiegerEmpireIndex = 0,
                DefenderEmpireIndex = 1,
                OriginalOwnerEmpireIndex = 2,
                ViewerRole = "Besieger",
                SettlementFortification = 120f,
                SettlementFortificationExact = 120m,
                FortificationImprovementDefinitionName = "CityDefense_StoneWalls",
                FortificationLocalizedName = "Stone Walls",
                SiegeWorksStock = 25f,
                SiegeWorksNet = 10f,
                SiegeWorksMax = 50f,
                SiegeEnginesCount = 2,
                CurrentMilitiaCount = 4,
                MilitiaMaximumSize = 6f,
                MilitiaDefinitionName = "Unit_Levy",
                MilitiaLocalizedName = "Levy",
                MilitiaFatigueStock = 12f,
                MilitiaFatigueNet = 4f,
                MilitiaFatigueMax = 30f,
                BesiegersCombatStrength = 140f,
                BesiegersCombatStrengthExact = 140m,
                DefendersCombatStrength = 95f,
                DefendersCombatStrengthExact = 95m,
                DefendingArmyGuids = new List<ulong> { 901UL },
                SiegeDataSource = "L1",
                SiegeDataStale = false,
                IsVisibleToViewer = true
            });

            string siegeBattleRendered = EnginePanelInspector.InspectPanel(view, "military", "battle:7002");
            Assert(siegeBattleRendered.Contains("Babylon", StringComparison.Ordinal) &&
                   siegeBattleRendered.Contains("cityId=8801", StringComparison.Ordinal) &&
                   siegeBattleRendered.Contains("Owner=", StringComparison.Ordinal) &&
                   siegeBattleRendered.Contains("OriginalOwner=", StringComparison.Ordinal) &&
                   siegeBattleRendered.Contains("Stone Walls", StringComparison.Ordinal) &&
                   siegeBattleRendered.Contains("WallHP=`120`", StringComparison.Ordinal) &&
                   siegeBattleRendered.Contains("SiegeWorks=`25/50`", StringComparison.Ordinal) &&
                   siegeBattleRendered.Contains("+10/t", StringComparison.Ordinal) &&
                   siegeBattleRendered.Contains("Militia=`4/6`", StringComparison.Ordinal) &&
                   siegeBattleRendered.Contains("GarrisonArmies=[901]", StringComparison.Ordinal),
                $"Siege battle header must display besieged city identity, fortification, wall HP, siege works/turn, and garrison/militia:\n{siegeBattleRendered}");

            string siegeTargetsRendered = EnginePanelInspector.InspectPanel(view, "military", "battle:7002:targets");
            Assert(siegeTargetsRendered.Contains("Babylon", StringComparison.Ordinal) &&
                   siegeTargetsRendered.Contains("cityId=8801", StringComparison.Ordinal) &&
                   siegeTargetsRendered.Contains("No live tactical round targets exist yet", StringComparison.Ordinal) &&
                   siegeTargetsRendered.Contains("WaitTurn", StringComparison.Ordinal) &&
                   siegeTargetsRendered.Contains("siege_command(battleId=\"7002\"", StringComparison.Ordinal),
                $"Siege battle:<id>:targets must explain WaitTurn/siege phase and point to siege_command:\n{siegeTargetsRendered}");
        });

        Run("DeepRound03A-3: Nuclear readiness selector/FoW/formatter, NuclearStrikeDto L1 fields, and OwnStrikeReports rendering", () =>
        {
            var freshNuke = new NuclearStrikeDto();
            Assert(freshNuke.OwnLauncherUnitGuid == null &&
                   freshNuke.IsFirst == null &&
                   freshNuke.IsFirstCapital == null &&
                   freshNuke.IsCanceled == null,
                "NuclearStrikeDto L1 fields must default strictly to null.");

            var freshReport = new OwnStrikeReport();
            Assert(freshReport.WasInDogfight == null &&
                   freshReport.OwnHealthLostExact == null &&
                   freshReport.OwnCombatStrengthLostExact == null &&
                   freshReport.OwnLostCitiesCount == null &&
                   freshReport.OwnLostTerritoriesCount == null &&
                   freshReport.OwnLostTradeRoadsCount == null,
                "OwnStrikeReport enriched fields must default strictly to null.");

            var view = BuildBaseEra1View();
            view.Meta.EmpireIndex = 0;
            view.Meta.Turn = 260;
            view.Meta.GameId = "game-r3a";
            view.Meta.LoadId = "load-r3a";
            view.Meta.SandboxFrame = 500;
            view.Meta.WorldWidth = 10;
            view.Meta.WorldHeight = 10;
            view.Map.HexTilesIncluded = true;
            view.Map.ExploredHexTiles.Add(new HexTileCompleteState
            {
                TileIndex = 24,
                Column = 4,
                Row = 2,
                TerritoryIndex = 1,
                VisibilityState = "LiveVisible"
            });
            view.Map.ExploredHexTiles.Add(new HexTileCompleteState
            {
                TileIndex = 35,
                Column = 5,
                Row = 3,
                TerritoryIndex = 2,
                VisibilityState = "ExploredFog"
            });

            view.Military.OwnSquadrons.Add(new SquadronCompleteState
            {
                SquadronGuid = 9001UL,
                OwnerEmpireIndex = 0,
                Name = "Silo Alpha",
                Column = 1,
                Row = 1,
                TileIndex = 11,
                TerritoryIndex = 0,
                SquadronState = "Idle",
                UnitCount = 2,
                OwnRosterVerified = true,
                Units = new List<UnitCompleteState>
                {
                    new()
                    {
                        UnitGuid = 9011UL,
                        DefinitionName = "Unit_ThermonuclearMissile",
                        LocalizedName = "Thermonuclear Missile",
                        OwnAbilityTags = new List<string> { "NuclearMissile" }
                    },
                    new()
                    {
                        UnitGuid = 9012UL,
                        DefinitionName = "Unit_JetFighter",
                        LocalizedName = "Jet Fighter",
                        OwnAbilityTags = new List<string> { "AirStrike" }
                    }
                }
            });

            // Selector parsing
            Assert(LiveCombatPreviewPanel.TryParseSelector("military", "nuclear:9001", view, out var qSqOnly) &&
                   qSqOnly != null && qSqOnly.Kind == CombatPreviewChecks.NuclearReadinessKind &&
                   qSqOnly.SquadronGuid == 9001UL && !qSqOnly.TileIndex.HasValue,
                "Expected nuclear:<squadronId> selector to parse.");
            Assert(LiveCombatPreviewPanel.TryParseSelector("military", "nuclear:9001:4,2", view, out var qWithTile) &&
                   qWithTile != null && qWithTile.Kind == CombatPreviewChecks.NuclearReadinessKind &&
                   qWithTile.SquadronGuid == 9001UL && qWithTile.TileIndex == 24,
                "Expected nuclear:<squadronId>:<x>,<y> selector to resolve tileIndex=24.");
            Assert(!LiveCombatPreviewPanel.TryParseSelector("military", "nuclear:0", view, out _) &&
                   !LiveCombatPreviewPanel.TryParseSelector("military", "nuclear:9001:4,2:extra", view, out _) &&
                   !LiveCombatPreviewPanel.TryParseSelector("territories", "nuclear:9001", view, out _),
                "Malformed or wrong-tab nuclear selectors must fail closed.");

            // BridgeGuard FoW & ownership checks
            qWithTile!.Viewer = 0;
            qWithTile.Turn = 260;
            qWithTile.GameId = "game-r3a";
            qWithTile.LoadId = "load-r3a";
            var okResp = new NativeCombatQueryResponse
            {
                Selection = qWithTile,
                SandboxFrame = 500,
                Succeeded = true,
                RequestStatus = "Ok",
                NuclearReadiness = new NuclearReadinessPreviewDto
                {
                    SquadronGuid = 9001UL,
                    Units = new List<NuclearReadinessUnitDto>
                    {
                        new() { UnitGuid = 9011UL, FailureFlags = "None", CanLaunch = true },
                        new() { UnitGuid = 9012UL, FailureFlags = "SelectionDontHaveAbility", CanLaunch = false }
                    },
                    TargetTileIndex = 24,
                    TargetColumn = 4,
                    TargetRow = 2,
                    TargetExists = true,
                    TargetFailureFlags = "None",
                    CanStrikeTarget = true
                }
            };
            Assert(CombatPreviewChecks.SafeResponse(view, view, qWithTile, okResp),
                "Valid live-visible nuclear readiness preview must pass SafeResponse.");

            // Fogged tile (tile 35 is ExploredFog, not LiveVisible) must be rejected!
            var fogReq = new NativeCombatQueryRequest
            {
                Viewer = 0, Turn = 260, GameId = "game-r3a", LoadId = "load-r3a",
                Kind = CombatPreviewChecks.NuclearReadinessKind,
                SquadronGuid = 9001UL,
                TileIndex = 35
            };
            var fogResp = new NativeCombatQueryResponse
            {
                Selection = fogReq,
                SandboxFrame = 500,
                Succeeded = true,
                RequestStatus = "Ok",
                NuclearReadiness = new NuclearReadinessPreviewDto
                {
                    SquadronGuid = 9001UL,
                    Units = new List<NuclearReadinessUnitDto>
                    {
                        new() { UnitGuid = 9011UL, FailureFlags = "None", CanLaunch = true }
                    },
                    TargetTileIndex = 35,
                    TargetColumn = 5,
                    TargetRow = 3,
                    TargetExists = true,
                    TargetFailureFlags = "None",
                    CanStrikeTarget = true
                }
            };
            Assert(!CombatPreviewChecks.SafeResponse(view, view, fogReq, fogResp),
                "Fogged target tile must fail CombatPreviewChecks.SafeResponse.");

            // Formatter output
            string formattedPreview = NativeCombatPreviewPanels.Format(view, okResp);
            Assert(formattedPreview.Contains("## Nuclear Readiness Preview", StringComparison.Ordinal) &&
                   formattedPreview.Contains("SquadronGuid: `9001`", StringComparison.Ordinal) &&
                   formattedPreview.Contains("unitId=`9011` | CanLaunch=`true` | FailureFlags=`None`", StringComparison.Ordinal) &&
                   formattedPreview.Contains("unitId=`9012` | CanLaunch=`false` | FailureFlags=`SelectionDontHaveAbility`", StringComparison.Ordinal) &&
                   formattedPreview.Contains("TargetExists: `true` | CanStrikeTarget: `true`", StringComparison.Ordinal) &&
                   formattedPreview.Contains("TargetFailureFlags: `None`", StringComparison.Ordinal),
                $"Nuclear readiness preview formatting mismatch:\n{formattedPreview}");

            // Active nuclear strikes (own + foreign) & OwnStrikeReports rendering in MilitaryAndDiplomacyPanels.Squadron.cs
            view.Military.ActiveNuclearStrikes.Add(new NuclearStrikeDto
            {
                InstigatorEmpireIndex = 0,
                TargetEmpireIndex = 1,
                TargetTileIndex = 24,
                TargetColumn = 4,
                TargetRow = 2,
                Radius = 3,
                TurnLaunched = 260,
                TurnToTrigger = 261,
                OwnLauncherUnitGuid = 9011UL,
                IsFirst = true,
                IsFirstCapital = false,
                IsCanceled = false
            });
            view.Military.ActiveNuclearStrikes.Add(new NuclearStrikeDto
            {
                InstigatorEmpireIndex = 1,
                TargetEmpireIndex = 0,
                TargetTileIndex = 24,
                TargetColumn = 4,
                TargetRow = 2,
                Radius = 2,
                TurnLaunched = 260,
                TurnToTrigger = 261,
                OwnLauncherUnitGuid = 77777UL, // Malformed foreign launcher GUID must NEVER render!
                IsFirst = false,
                IsFirstCapital = true,
                IsCanceled = true
            });
            view.Military.OwnStrikeReports.Add(new OwnStrikeReport
            {
                Viewer = 0,
                Action = "AirStrike",
                AsInitiator = true,
                TileIndex = 24,
                OwnFormation = 9001UL,
                OwnUnitIds = new List<ulong> { 9012UL },
                OwnAirLosses = 0,
                WasInDogfight = true,
                OwnHealthLostExact = 15.5m,
                OwnCombatStrengthLostExact = 0m,
                OwnWarSupportGainExact = 4m
            });
            view.Military.OwnStrikeReports.Add(new OwnStrikeReport
            {
                Viewer = 0,
                Action = "NuclearStrike",
                AsInitiator = false,
                TileIndex = 24,
                OwnLandLosses = 2,
                OwnNavalLosses = 0,
                OwnAirLosses = 1,
                OwnDistrictLosses = 5,
                WasInDogfight = false,
                OwnHealthLostExact = 80m,
                OwnCombatStrengthLostExact = 42.25m,
                OwnLostCitiesCount = 1,
                OwnLostTerritoriesCount = 0,
                OwnLostTradeRoadsCount = 3,
                OwnWarSupportGainExact = -10m
            });
            // Fogged report (tile 35 is ExploredFog) must be excluded!
            view.Military.OwnStrikeReports.Add(new OwnStrikeReport
            {
                Viewer = 0,
                Action = "MissileStrike",
                AsInitiator = false,
                TileIndex = 35,
                OwnLandLosses = 9,
                OwnNavalLosses = 0,
                OwnAirLosses = 0,
                OwnDistrictLosses = 9,
                OwnLostCitiesCount = 7
            });

            string airPanel = EnginePanelInspector.InspectPanel(view, "military", "air");
            Assert(airPanel.Contains("### Active Nuclear Strikes", StringComparison.Ordinal) &&
                   airPanel.Contains("OwnLauncherUnitId=`9011`", StringComparison.Ordinal) &&
                   !airPanel.Contains("77777", StringComparison.Ordinal) &&
                   airPanel.Contains("IsFirst=`True`", StringComparison.Ordinal) &&
                   airPanel.Contains("IsFirstCapital=`False`", StringComparison.Ordinal) &&
                   airPanel.Contains("IsCanceled=`False`", StringComparison.Ordinal) &&
                   airPanel.Contains("IsCanceled=`True`", StringComparison.Ordinal),
                $"Air panel must render active nuclear strikes with viewer-only OwnLauncherUnitId and L1 flags:\n{airPanel}");
            Assert(airPanel.Contains("### Own Strike Reports", StringComparison.Ordinal) &&
                   airPanel.Contains("WasInDogfight=`True`", StringComparison.Ordinal) &&
                   airPanel.Contains("WasInDogfight=`False`", StringComparison.Ordinal) &&
                   airPanel.Contains("OwnHealthLost=`15.5`", StringComparison.Ordinal) &&
                   airPanel.Contains("OwnCombatStrengthLost=`0`", StringComparison.Ordinal) &&
                   airPanel.Contains("OwnHealthLost=`80`", StringComparison.Ordinal) &&
                   airPanel.Contains("OwnCombatStrengthLost=`42.25`", StringComparison.Ordinal) &&
                   airPanel.Contains("OwnLostCities=`1`", StringComparison.Ordinal) &&
                   airPanel.Contains("OwnLostTerritories=`0`", StringComparison.Ordinal) &&
                   airPanel.Contains("OwnLostTradeRoads=`3`", StringComparison.Ordinal) &&
                   !airPanel.Contains("OwnLostCities=`7`", StringComparison.Ordinal),
                $"Air panel must render enriched OwnStrikeReports and exclude fogged tiles:\n{airPanel}");

            // Bridge nuclear & strike report source hygiene
            string nukePrevCode = V065Code("src/HumankindLLMBridge/Orders/CombatAndAirPreviews.Nuclear.cs");
            string nukePrevRaw = V065Source("src/HumankindLLMBridge/Orders/CombatAndAirPreviews.Nuclear.cs");
            string milExtCode = V065Code("src/HumankindLLMBridge/Extractors/MilitaryAndCombatExtractor.cs");
            string milExtRaw = V065Source("src/HumankindLLMBridge/Extractors/MilitaryAndCombatExtractor.cs");
            string strikeRepCode = V065Code("src/HumankindLLMBridge/Extractors/OwnStrikeReports.cs");
            string strikeRepRaw = V065Source("src/HumankindLLMBridge/Extractors/OwnStrikeReports.cs");
            Assert(!nukePrevCode.Contains("LocalEmpire", StringComparison.Ordinal) &&
                   !milExtCode.Contains("LocalEmpire", StringComparison.Ordinal) &&
                   !strikeRepCode.Contains("LocalEmpire", StringComparison.Ordinal),
                "Nuclear/strike bridge sources must never reference LocalEmpire.");
            Assert(nukePrevRaw.Contains("\"FillNuclearFailuresPerUnit\"", StringComparison.Ordinal) &&
                   nukePrevRaw.Contains("\"GetNuclearFailureFlags\"", StringComparison.Ordinal) &&
                   nukePrevRaw.Contains("game.IsPositionExploredFor(tile, viewer)", StringComparison.Ordinal) &&
                   nukePrevRaw.Contains("game.IsPositionVisibleFor(tile, viewer)", StringComparison.Ordinal),
                "CombatAndAirPreviews.Nuclear.cs must bind FillNuclearFailuresPerUnit and GetNuclearFailureFlags with live FoW gates.");
            Assert(milExtRaw.Contains("\"NuclearStrikeInfo\"", StringComparison.Ordinal) &&
                   milExtRaw.Contains("\"NuclearStrikeCanceled\"", StringComparison.Ordinal) &&
                   milExtRaw.Contains("OwnLauncherUnitGuid = isOwnInstigator && ns.UnitGUID != 0UL ? (ulong?)ns.UnitGUID : null", StringComparison.Ordinal),
                "MilitaryAndCombatExtractor.cs must merge L1 World.NuclearStrikeInfo + AirStrike.NuclearStrikeCanceled and gate OwnLauncherUnitGuid strictly to viewer instigator.");
            Assert(strikeRepRaw.Contains("StrikerTotalHealthLost", StringComparison.Ordinal) &&
                   strikeRepRaw.Contains("StrikerTotalCombatStrengthLost", StringComparison.Ordinal) &&
                   strikeRepRaw.Contains("TargetLostCombatStrength", StringComparison.Ordinal) &&
                   strikeRepRaw.Contains("TargetLostCitiesCount", StringComparison.Ordinal) &&
                   strikeRepRaw.Contains("TargetLostTerritoriesCount", StringComparison.Ordinal) &&
                   strikeRepRaw.Contains("TargetLostTradeRoadsCount", StringComparison.Ordinal) &&
                   strikeRepRaw.Contains("WasInDogfight", StringComparison.Ordinal),
                "OwnStrikeReports.cs must extract all enriched BombardmentAftermathInfo fields.");
        });

        Run("DeepRound03A-4: All Round 3A owned files stay within <= 980 lines", () =>
        {
            string[] ownedFiles =
            {
                "src/HumankindArena.Contracts/BattleReportModels.cs",
                "src/HumankindArena.Contracts/NuclearAndStrikeModels.cs",
                "src/HumankindArena.Contracts/NativeCombatPreviewModels.Extended.cs",
                "src/PlayerScope/BridgeGuard/CombatPreviewChecks.cs",
                "src/PlayerScope/BridgeGuard/CombatPreviewChecks.Extended.cs",
                "src/HumankindLLMBridge/Orders/TacticalOrders.cs",
                "src/HumankindLLMBridge/Orders/PlayerBattleOrders.cs",
                "src/HumankindLLMBridge/Orders/CombatAndAirPreviews.cs",
                "src/HumankindLLMBridge/Orders/CombatAndAirPreviews.Nuclear.cs",
                "src/HumankindLLMBridge/Extractors/OwnBattleEligibility.cs",
                "src/HumankindLLMBridge/Extractors/BattleTurnFacts.cs",
                "src/HumankindLLMBridge/Extractors/MilitaryAndCombatExtractor.cs",
                "src/HumankindLLMBridge/Extractors/OwnStrikeReports.cs",
                "src/HumankindArena.CliHost/Panels/BattleTurnPanel.cs",
                "src/HumankindArena.CliHost/Panels/MilitaryAndDiplomacyPanels.Squadron.cs",
                "src/HumankindArena.CliHost/Panels/NativeCombatPreviewPanels.cs",
                "src/HumankindArena.CliHost/Panels/NativeCombatPreviewPanels.Extended.cs",
                "src/HumankindArena.Orchestrator/Tools/LiveCombatPreviewPanel.cs",
                "src/HumankindArena.Orchestrator/Tests/DeepRound03ACombatBattleNuclearTests.cs"
            };

            foreach (string path in ownedFiles)
            {
                Assert(V065FileExists(path), $"Owned file missing: {path}");
                int lines = V065LineCount(path);
                Assert(lines > 0 && lines <= 980, $"File {path} has {lines} lines (limit 980).");
            }
        });
    }
}
