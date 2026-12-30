using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;

public static class DeepRound11ABattleTerrainSiegeAndStrikeFixesTests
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

    private static EmpireCompleteHumanView BuildBaseView(int seat = 0, int turn = 356, int width = 50, int height = 40)
    {
        var view = new EmpireCompleteHumanView
        {
            Meta = new TurnMetaAndVictoryState
            {
                BridgeVersion = "0.6.17",
                GameId = "game-r11a",
                LoadId = "load-r11a",
                SandboxFrame = 4200,
                Turn = turn,
                WorldWidth = width,
                WorldHeight = height,
                WorldWrap = true,
                EmpireIndex = seat,
                EmpireName = $"Empire{seat}",
                NumberOfMajorEmpires = 4,
                IsAlive = true,
                KnownFameStandings = new List<FameStandingDto>
                {
                    new() { EmpireIndex = 0, EmpireName = "Turks", IsSelf = seat == 0, IsAlive = true },
                    new() { EmpireIndex = 1, EmpireName = "Japanese", IsSelf = seat == 1, IsAlive = true },
                    new() { EmpireIndex = 2, EmpireName = "Egyptians", IsSelf = seat == 2, IsAlive = true }
                }
            },
            EraAndCulture = new EraAndCultureState
            {
                CurrentEraIndex = 6,
                CurrentFactionName = "Civilization_Era6_Turks",
                CurrentFactionLocalizedName = "Turks"
            },
            Map = new MapVisionState
            {
                HexTilesIncluded = true,
                TotalWorldTiles = width * height
            }
        };
        return view;
    }

    public static void Run(Action<string, Action> runTest)
    {
        runTest("DeepR11A-1: BattlefieldFacts Siege round-match contract + battle:<id>:terrain deployment/arena/walls + pre-assault Siege vicinity fallback + false third-party wait banner suppressed", () =>
        {
            string repoRoot = FindRepoRoot();
            string bfSrc = File.ReadAllText(Path.Combine(repoRoot, "src", "HumankindLLMBridge", "Extractors", "BattlefieldFacts.cs"));
            Assert(bfSrc.Contains("BattlePhase.MatchesRound(battle.BattleState, live.CurrentRound, battle.CurrentRound)", StringComparison.Ordinal) &&
                   BattlePhase.MatchesRound(BattlePhase.StateSiege,-1,null) &&
                   BattlePhase.MatchesRound(BattlePhase.StateSiegeContinued,-1,null) &&
                   !BattlePhase.MatchesRound(BattlePhase.StateSiege,0,null),
                "Visible terrain and dispatch must identify the same siege preparation phase.");
            Assert(!bfSrc.Contains("LocalEmpire", StringComparison.Ordinal) &&
                   !bfSrc.Contains("EffectMapper", StringComparison.Ordinal),
                "BattlefieldFacts.cs must never reference LocalEmpire or EffectMapper.");

            // (a) Tactical Deployment battle: battle:<id>:terrain renders own deployment hexes, reinforcement edges, walls,
            //     and cleaned terrain names (TerrainType_ stripped), even when PlayerControlEnabled == false!
            var tacView = BuildBaseView(seat: 0, width: 20, height: 10);
            int t0 = 1 * 20 + 2; // (2,1)
            int t1 = 1 * 20 + 3; // (3,1)
            int t2 = 1 * 20 + 4; // (4,1)
            int fogTile = 1 * 20 + 5; // (5,1) ExploredFogged — must NEVER appear
            tacView.Map.ExploredTerritories.Add(new TerritoryCompleteState { TerritoryIndex = 7, OwnerEmpireIndex = 1 });
            tacView.Map.ExploredHexTiles.AddRange(new[]
            {
                new HexTileCompleteState { TileIndex = t0, Column = 2, Row = 1, TerritoryIndex = 7, TerrainType = "TerrainType_Grassland", Elevation = 2, VisibilityState = "LiveVisible" },
                new HexTileCompleteState { TileIndex = t1, Column = 3, Row = 1, TerritoryIndex = 7, TerrainType = "TerrainType_Forest", Elevation = 3, HasRiver = true, DistrictName = "Extension_Base_CityCenter", VisibilityState = "LiveVisible" },
                new HexTileCompleteState { TileIndex = t2, Column = 4, Row = 1, TerritoryIndex = 7, TerrainType = "TerrainType_Plain", Elevation = 1, VisibilityState = "LiveVisible" },
                new HexTileCompleteState { TileIndex = fogTile, Column = 5, Row = 1, TerritoryIndex = 7, TerrainType = "TerrainType_Mountain", Elevation = 5, VisibilityState = "ExploredFogged" }
            });
            var tacBattle = new BattleCompleteState
            {
                BattleGuid = 90101UL,
                BattleType = "Field",
                BattleState = "Deployment",
                CurrentRound = 0,
                MaximumRoundCount = 12,
                BattleTileIndex = t1,
                BattleColumn = 3,
                BattleRow = 1,
                AttackerEmpireIndex = 0,
                DefenderEmpireIndex = 1,
                ViewerTurn = new BattleViewerTurnDto
                {
                    EmpireIndex = 0,
                    BattleState = "Deployment",
                    ViewerRole = "Attacker",
                    OwnGroupRole = "Attacker",
                    OwnContenderVerified = true,
                    PlayerControlEnabled = false, // Must NOT fall through into eligibility/roster on :terrain!
                    ForceAIControl = false,
                    AutoDeploy = false,

                    VisibleArenaTiles = new List<int> { t0, t1, t2 },
                    ViewerDeploymentTiles = new List<int> { t0, t2 },
                    VisibleReinforcementEdges = new List<int> { t2, fogTile },
                    VisibleFortifications = new List<VisibleFortification>
                    {
                        new() { TileIndex = t1, EmpireIndex = 1, HealthRatio = 0.75f, VisibleGroupRole = "Defender" }
                    }
                },
                Report = new BattleReportDto
                {
                    Available = true,
                    RoundCount = 0,
                    WaitingForThirdPartyReinforcement = false,
                    Units = new List<BattleReportUnitDto>
                    {
                        new() { BattleUnitGuid = 5001UL, EmpireIndex = 0, TileIndex = t0, Column = 2, Row = 1, BattleUnitState = "Deployed", IsVisibleToViewer = true, DefinitionName = "Unit_Tank" }
                    }
                }
            };
            tacView.Military.ActiveBattles.Add(tacBattle);

            string tacTerrain = EnginePanelInspector.InspectPanel(tacView, "military", "battle:90101:terrain");
            Assert(tacTerrain.Contains("Own visible deployment area: (2,1) (4,1)", StringComparison.Ordinal),
                $"battle:<id>:terrain must render ViewerDeploymentTiles even when PlayerControlEnabled=false:\n{tacTerrain}");
            Assert(tacTerrain.Contains("Visible reinforcement edges: (4,1)", StringComparison.Ordinal) &&
                   !tacTerrain.Contains("(5,1)", StringComparison.Ordinal),
                $"battle:<id>:terrain must render live-visible reinforcement edges and exclude fogged edges:\n{tacTerrain}");
            Assert(tacTerrain.Contains($"Fortified district (3,1) | E1 | fortification {0.75f:P1}", StringComparison.Ordinal),
                $"battle:<id>:terrain must render visible fortifications:\n{tacTerrain}");
            Assert(tacTerrain.Contains("2/Grassland/2", StringComparison.Ordinal) &&
                   tacTerrain.Contains("3/Forest/3/river", StringComparison.Ordinal) &&
                   !tacTerrain.Contains("TerrainType_", StringComparison.Ordinal),
                $"battle:<id>:terrain must strip TerrainType_ prefix cleanly:\n{tacTerrain}");
            Assert(!tacTerrain.Contains("Phase eligibility:", StringComparison.Ordinal) &&
                   !tacTerrain.Contains("battleUnitId=5001", StringComparison.Ordinal),
                $"battle:<id>:terrain must never fall through into eligibility or roster when PlayerControlEnabled=false:\n{tacTerrain}");
            Assert(!tacTerrain.Contains("Third-party reinforcement wait", StringComparison.Ordinal) &&
                   !tacTerrain.Contains("stop_waiting_third_party=False", StringComparison.Ordinal),
                $"False third-party reinforcement wait banner must be suppressed when WaitingForThirdPartyReinforcement=false:\n{tacTerrain}");

            // Verify true third-party wait banner STILL renders when WaitingForThirdPartyReinforcement == true.
            tacBattle.Report.WaitingForThirdPartyReinforcement = true;

            string tacWait = EnginePanelInspector.InspectPanel(tacView, "military", "battle:90101:terrain");
            Assert(tacWait.Contains("Third-party reinforcement wait is active", StringComparison.Ordinal),
                $"Active third-party wait banner must still render when waiting/stoppable:\n{tacWait}");

            // (b) Pre-assault Siege (VisibleArenaTiles == null): emits explicit phase note + FoW-safe radius<=2 vicinity summary.
            var siegeView = BuildBaseView(seat: 0, width: 30, height: 20);
            int cityTile = 10 * 30 + 10;     // (10,10) center
            int adjTile = 10 * 30 + 11;      // (11,10) dist 1, live-visible
            int fogNearTile = 10 * 30 + 9;   // (9,10) dist 1, ExploredFogged — must NOT leak
            int farTile = 10 * 30 + 14;      // (14,10) dist 4, LiveVisible — outside radius<=2
            siegeView.Map.ExploredHexTiles.AddRange(new[]
            {
                new HexTileCompleteState { TileIndex = cityTile, Column = 10, Row = 10, TerrainType = "TerrainType_RockyField", Elevation = 3, HasRiver = true, DistrictName = "Extension_Base_CityCenter", VisibilityState = "LiveVisible" },
                new HexTileCompleteState { TileIndex = adjTile, Column = 11, Row = 10, TerrainType = "TerrainType_Forest", Elevation = 4, HigherThanNeighbours = true, VisibilityState = "LiveVisible" },
                new HexTileCompleteState { TileIndex = fogNearTile, Column = 9, Row = 10, TerrainType = "TerrainType_Marsh", Elevation = 1, VisibilityState = "ExploredFogged" },
                new HexTileCompleteState { TileIndex = farTile, Column = 14, Row = 10, TerrainType = "TerrainType_Desert", Elevation = 0, VisibilityState = "LiveVisible" }
            });
            siegeView.Military.ActiveBattles.Add(new BattleCompleteState
            {
                BattleGuid = 90202UL,
                BattleType = "Siege",
                BattleState = "Siege",
                CurrentRound = null,
                MaximumRoundCount = 18,
                BattleTileIndex = cityTile,
                BattleColumn = 10,
                BattleRow = 10,
                AttackerEmpireIndex = 0,
                DefenderEmpireIndex = 1,
                ViewerTurn = new BattleViewerTurnDto
                {
                    EmpireIndex = 0,
                    BattleState = "Siege",
                    ViewerRole = "Attacker",
                    OwnGroupRole = "Attacker",
                    OwnContenderVerified = true,
                    PlayerControlEnabled = true,
                    VisibleArenaTiles = null
                },
                Report = new BattleReportDto { Available = true, RoundCount = -1, Units = new List<BattleReportUnitDto>() }
            });
            siegeView.Military.ActiveSieges.Add(new SiegeSummaryDto
            {
                SiegeGuid = 90203UL,
                BattleGuid = 90202UL,
                SettlementGuid = 8801UL,
                SettlementName = "Memphis",
                SiegeState = "WaitTurn",
                TileIndex = cityTile,
                Column = 10,
                Row = 10,
                BesiegerEmpireIndex = 0,
                DefenderEmpireIndex = 1,
                ViewerRole = "Besieger",
                SettlementFortification = 140f,
                SettlementFortificationExact = 140m,
                FortificationLocalizedName = "Reinforced Ramparts",
                IsVisibleToViewer = true
            });

            string siegeTerrain = EnginePanelInspector.InspectPanel(siegeView, "military", "battle:90202:terrain");
            Assert(siegeTerrain.Contains("Pre-assault Siege phase: tactical arena & deployment edges form upon Assault/Sortie", StringComparison.Ordinal),
                $"Pre-assault Siege :terrain must emit explicit phase note:\n{siegeTerrain}");
            Assert(siegeTerrain.Contains("Live-visible vicinity terrain around (10,10)", StringComparison.Ordinal) &&
                   siegeTerrain.Contains("10/RockyField/3/river", StringComparison.Ordinal) &&
                   siegeTerrain.Contains("11/Forest/4/highground", StringComparison.Ordinal) &&
                   siegeTerrain.Contains("WallHP=`140`", StringComparison.Ordinal) &&
                   !siegeTerrain.Contains("TerrainType_", StringComparison.Ordinal) &&
                   !siegeTerrain.Contains("Marsh", StringComparison.Ordinal) &&
                   !siegeTerrain.Contains("Desert", StringComparison.Ordinal),
                $"Pre-assault Siege :terrain must show FoW-safe live-visible radius<=2 vicinity terrain without fogged or distant tiles:\n{siegeTerrain}");
        });

        runTest("DeepR11A-2: Unified Siege clarity — SiegeEngineNotAvailableAnymore, DefenderFatigue turns-to-cap, BuiltSiegeEngines, fresh SiegeData=Merged suppressed, CanHumanInstantResolve clarified", () =>
        {
            string repoRoot = FindRepoRoot();
            var view = BuildBaseView(seat: 0, width: 50, height: 40);
            int tile = 10 * 50 + 20;
            view.Settlements.Add(new SettlementCompleteState
            {
                SettlementGuid = 8801UL,
                Name = "Kyoto",
                Status = "City",
                Column = 20,
                Row = 10,
                TileIndex = tile,
                MainTerritoryIndex = 5
            });
            var siege = new SiegeSummaryDto
            {
                SiegeGuid = 45640UL,
                BattleGuid = 45641UL,
                SettlementGuid = 8801UL,
                SettlementName = "Kyoto",
                SiegeState = "WaitTurn",
                TileIndex = tile,
                Column = 20,
                Row = 10,
                BesiegerEmpireIndex = 0,
                DefenderEmpireIndex = 1,
                ViewerRole = "Besieger",
                SettlementFortification = 120f,
                SettlementFortificationExact = 120m,
                SiegeWorksStock = 0f,
                SiegeWorksMax = 0f,
                SiegeWorksNet = 6f,
                SiegeEnginesCount = 0,
                SiegeEngineFailureFlags = "SiegeEngineNotAvailableAnymore",
                CurrentMilitiaCount = 6,
                MilitiaMaximumSize = 6f,
                MilitiaFatigueStock = 25f,
                MilitiaFatigueMax = 100f,
                MilitiaFatigueNet = 25f,
                BesiegersCombatStrength = 2001f,
                BesiegersCombatStrengthExact = 2001m,
                DefendersCombatStrength = 409f,
                DefendersCombatStrengthExact = 409m,
                SiegeDataSource = "Merged",
                SiegeDataStale = false,
                CanLaunchAssault = true,
                CanLaunchSortie = false,
                WaitingForBesiegerFirstAction = false,
                IsVisibleToViewer = true
            };
            view.Settlements[0].ActiveSiege = siege;
            view.Military.ActiveSieges.Add(siege);

            var battle = new BattleCompleteState
            {
                BattleGuid = 45641UL,
                BattleType = "Siege",
                BattleState = "Siege",
                CurrentRound = null,
                MaximumRoundCount = 18,
                CanHumanInstantResolve = true,
                BattleTileIndex = tile,
                BattleColumn = 20,
                BattleRow = 10,
                AttackerEmpireIndex = 0,
                DefenderEmpireIndex = 1,
                ViewerTurn = new BattleViewerTurnDto
                {
                    EmpireIndex = 0,
                    BattleState = "Siege",
                    ViewerRole = "Attacker",
                    OwnGroupRole = "Attacker",
                    OwnContenderVerified = true,
                    PlayerControlEnabled = true,
                    RequireManualBattles = true
                },
                Report = new BattleReportDto { Available = true, RoundCount = -1, Units = new List<BattleReportUnitDto>() }
            };
            view.Military.ActiveBattles.Add(battle);

            string expectedWorks = "Works=0/0 (no on-site siege engine buildable — obsoleted by Artillery; waiting only builds Defender Fatigue)";
            string expectedFatigue = "DefenderFatigue=`25/100` (Drain=`25/t`, subtracted from stock, ~1t to militia loss)";

            string milSiegeLine = EnginePanelInspector.FormatSiegeLine(siege, view);
            string citySiegeTag = EnginePanelInspector.FormatSettlementSiegeTag(siege, view, view.Meta.WorldWidth);
            string mapSiegeTag = LiveMapDatabase.FormatActiveSiegeTag(siege, 0);
            string battlePanel = EnginePanelInspector.InspectPanel(view, "military", "battle:45641");
            string prompt = TurnPromptAssembler.Assemble(view, new ManualRepository(Path.Combine(repoRoot, "manuals")), matchMaxTurns: 600).PromptMarkdown;

            foreach (var (surface, text) in new[]
            {
                ("FormatSiegeLine", milSiegeLine),
                ("FormatSettlementSiegeTag", citySiegeTag),
                ("FormatActiveSiegeTag", mapSiegeTag),
                ("BattleTurnPanel", battlePanel),
                ("TurnPromptAssembler", prompt)
            })
            {
                Assert(text.Contains(expectedWorks, StringComparison.Ordinal),
                    $"{surface} must explain SiegeEngineNotAvailableAnymore when Works=0/0:\n{text}");
                Assert(text.Contains(expectedFatigue, StringComparison.Ordinal),
                    $"{surface} must render DefenderFatigue with exact IL drain and turns-to-militia-loss gloss:\n{text}");
                Assert(text.Contains("BuiltSiegeEngines=`0`", StringComparison.Ordinal),
                    $"{surface} must render BuiltSiegeEngines=`0`:\n{text}");
                Assert(!text.Contains("SiegeData=`Merged`", StringComparison.Ordinal),
                    $"{surface} must suppress fresh internal SiegeData=`Merged`:\n{text}");
            }

            // Stale provenance MUST still be printed!
            siege.SiegeDataSource = "L1";
            siege.SiegeDataStale = true;
            Assert(EnginePanelInspector.FormatSiegeLine(siege, view).Contains("SiegeData=`L1:STALE`", StringComparison.Ordinal) &&
                   LiveMapDatabase.FormatActiveSiegeTag(siege, 0).Contains("SiegeData=`L1:STALE`", StringComparison.Ordinal),
                "Stale siege provenance must still be rendered as SiegeData=`L1:STALE`.");

            // CanHumanInstantResolve=True clarification in Siege prep & manual-battles mode.
            string roundTag = EnginePanelInspector.FormatBattleRoundTag(battle);
            Assert(roundTag.Contains("CanHumanInstantResolve=`True`", StringComparison.Ordinal) &&
                   roundTag.Contains("Siege WaitTurn requires Assault/Sortie first", StringComparison.Ordinal) &&
                   roundTag.Contains("manual-battles policy", StringComparison.Ordinal),
                $"FormatBattleRoundTag must clarify CanHumanInstantResolve=True during Siege/manual mode:\n{roundTag}");
            Assert(battlePanel.Contains("Engine instant resolution=True, manual seats only=True", StringComparison.Ordinal) &&
                   battlePanel.Contains("Siege/WaitTurn requires Assault/Sortie first", StringComparison.Ordinal),
                $"BattleTurnPanel must clarify Engine instant resolution=True in Siege/manual mode:\n{battlePanel}");
        });

        runTest("DeepR11A-3: LiveStrikePanel accepts BOTH x:y and x,y separators, warns on OWN friendly-fire/collateral rows, and returns clear syntax error on bad format", () =>
        {
            var view = BuildBaseView(seat: 1, turn: 366, width: 40, height: 40);
            int sqTile = 10 * 40 + 10;
            int targetTile = 34 * 40 + 22; // (22,34)
            int ownTile = 34 * 40 + 23;    // (23,34) adjacent own army in blast splash
            view.Map.ExploredHexTiles.AddRange(new[]
            {
                new HexTileCompleteState { TileIndex = sqTile, Column = 10, Row = 10, TerrainType = "Plain", VisibilityState = "LiveVisible" },
                new HexTileCompleteState { TileIndex = targetTile, Column = 22, Row = 34, TerrainType = "Plain", VisibleArmyGuid = 50001UL, VisibilityState = "LiveVisible" },
                new HexTileCompleteState { TileIndex = ownTile, Column = 23, Row = 34, TerrainType = "Plain", VisibilityState = "LiveVisible" }
            });
            view.Military.OwnSquadrons.Add(new SquadronCompleteState
            {
                SquadronGuid = 43662UL,
                OwnerEmpireIndex = 1,
                TileIndex = sqTile,
                Column = 10,
                Row = 10,
                UnitCount = 1,
                OwnRosterVerified = true,
                Units = new List<UnitCompleteState>
                {
                    new() { UnitGuid = 43670UL, DefinitionName = "Unit_Fighter", OwnAbilityTags = new List<string> { "AirStrike" } }
                }
            });
            view.Military.OwnArmies.Add(new ArmyCompleteState
            {
                ArmyGuid = 44001UL,
                OwnerEmpireIndex = 1,
                Name = "Vanguard",
                TileIndex = ownTile,
                Column = 23,
                Row = 34,
                Units = new List<UnitCompleteState> { new() { UnitGuid = 44010UL, DefinitionName = "Unit_Tank" } }
            });
            view.Military.VisibleForeignArmies.Add(new ArmyCompleteState
            {
                ArmyGuid = 50001UL,
                OwnerEmpireIndex = 2,
                Name = "Hostile Guard",
                TileIndex = targetTile,
                Column = 22,
                Row = 34,
                IsInvisible = false
            });

            int calls = 0;
            bool includeOwnCollateral = false;
            Task<StrikeAnswer?> FakeInspect(StrikeSelection q, CancellationToken _)
            {
                calls++;
                var results = new List<BombardResultDto>
                {
                    new()
                    {
                        TargetEntityType = "Army",
                        TileIndex = targetTile,
                        EntityGuid = 50001UL,
                        EmpireIndex = 2,
                        EntityName = "Hostile Guard",
                        HealthDamageMinimum = 18m,
                        HealthDamageMaximum = 32m
                    }
                };
                if (includeOwnCollateral)
                {
                    results.Add(new BombardResultDto
                    {
                        TargetEntityType = "Army",
                        TileIndex = ownTile,
                        EntityGuid = 44001UL,
                        EmpireIndex = 1,
                        EntityName = "Vanguard",
                        HealthDamageMinimum = 10m,
                        HealthDamageMaximum = 15m
                    });
                }
                return Task.FromResult<StrikeAnswer?>(new StrikeAnswer
                {
                    Selection = q,
                    SandboxFrame = view.Meta.SandboxFrame,
                    Preview = new BombardPreviewDto
                    {
                        Available = true,
                        IsValid = true,
                        DamageActionType = "AirStrike",
                        AttackerEmpireIndex = 1,
                        DefenderEmpireIndex = 2,
                        CenterTileIndex = targetTile,
                        AttackerCombatStrength = 80m,
                        AttackerMinimumAttackRange = 12m,
                        Results = results
                    }
                });
            }

            // 1) 6-part colon syntax works and has NO friendly-fire warning when no OWN rows.
            var colonRes = LiveStrikePanel.ReadAsync(view, 1, 366, "bombard:air_strike:43662:43670:22:34", null, FakeInspect, CancellationToken.None).GetAwaiter().GetResult();
            Assert(colonRes.Succeeded && colonRes.Feedback.Contains("(22,34)", StringComparison.Ordinal) &&
                   !colonRes.Feedback.Contains("FRIENDLY FIRE / COLLATERAL", StringComparison.Ordinal),
                $"6-part bombard selector failed:\n{colonRes.Feedback}");

            // 2) 5-part comma x,y syntax ALSO works and triggers friendly-fire warning when OWN row is present!
            includeOwnCollateral = true;
            var commaRes = LiveStrikePanel.ReadAsync(view, 1, 366, "bombard:air_strike:43662:43670:22,34", null, FakeInspect, CancellationToken.None).GetAwaiter().GetResult();
            Assert(commaRes.Succeeded && commaRes.Feedback.Contains("(22,34)", StringComparison.Ordinal) &&
                   commaRes.Feedback.Contains("**WARNING [FRIENDLY FIRE / COLLATERAL]**: This bombardment affects your own army/district(s) listed as OWN below.", StringComparison.Ordinal) &&
                   commaRes.Feedback.Contains("- OWN Army [Vanguard] (23,34)", StringComparison.Ordinal),
                $"5-part comma bombard selector or friendly-fire warning failed:\n{commaRes.Feedback}");
            Assert(calls == 2, $"Expected exactly 2 inspect calls, got {calls}.");

            // 3) Genuinely malformed selector returns clear syntax error (NEVER blames an empty hex).
            var badRes = LiveStrikePanel.ReadAsync(view, 1, 366, "bombard:air_strike:43662:43670:22", null, FakeInspect, CancellationToken.None).GetAwaiter().GetResult();
            Assert(!badRes.Succeeded &&
                   badRes.ErrorCode == "InvalidBombardSelector" &&
                   badRes.Feedback.Contains("Expected bombard:<op>:<sourceId>:<unitIds>:<x>:<y> or :<x>,<y>", StringComparison.Ordinal) &&
                   !badRes.Feedback.Contains("empty hex", StringComparison.OrdinalIgnoreCase) &&
                   calls == 2,
                $"Malformed bombard selector must return syntax error instead of blaming an empty hex:\n{badRes.Feedback}");
        });

        runTest("DeepR11A-4: anti_air and stealth_breakdown omit BaseValue=None/empty/null while preserving meaningful BaseValue", () =>
        {
            var view = BuildBaseView(seat: 0, turn: 366, width: 20, height: 10);
            var aaReq = new NativeCombatQueryRequest
            {
                Viewer = 0,
                GameId = view.Meta.GameId,
                LoadId = view.Meta.LoadId,
                Turn = view.Meta.Turn,
                Kind = CombatPreviewChecks.AntiAirKind,
                TerritoryIndex = 12,
                EmpireIndex = 0
            };
            var aaResp = new NativeCombatQueryResponse
            {
                Selection = aaReq,
                SandboxFrame = view.Meta.SandboxFrame,
                Succeeded = true,
                RequestStatus = "Completed",
                AntiAir = new AntiAirStrengthPreviewDto
                {
                    EmpireIndex = 0,
                    TerritoryIndex = 12,
                    TotalAntiAirStrengthExact = 244m,
                    Lines = new List<CombatBreakdownLineDto>
                    {
                        new() { Line = "+244 Combat Strength against Air Units from Unit", GainExact = 244m, BaseValue = "None" },
                        new() { Line = "Empty base line", GainExact = 0m, BaseValue = "" },
                        new() { Line = "Null base line", GainExact = 10m, BaseValue = null }
                    }
                }
            };
            string aaText = NativeCombatPreviewPanels.Format(view, aaResp);
            Assert(aaText.Contains("- `+244` | +244 Combat Strength against Air Units from Unit", StringComparison.Ordinal) &&
                   aaText.Contains("- `0` | Empty base line", StringComparison.Ordinal) &&
                   aaText.Contains("- `+10` | Null base line", StringComparison.Ordinal) &&
                   !aaText.Contains("BaseValue=", StringComparison.Ordinal),
                $"anti_air must omit BaseValue when None/empty/null:\n{aaText}");

            // Meaningful BaseValue (e.g. Standard) MUST remain visible.
            var stealthReq = new NativeCombatQueryRequest
            {
                Viewer = 0,
                GameId = view.Meta.GameId,
                LoadId = view.Meta.LoadId,
                Turn = view.Meta.Turn,
                Kind = CombatPreviewChecks.TerritoryStealthBreakdownKind,
                TerritoryIndex = 12
            };
            var stealthResp = new NativeCombatQueryResponse
            {
                Selection = stealthReq,
                SandboxFrame = view.Meta.SandboxFrame,
                Succeeded = true,
                RequestStatus = "Completed",
                TerritoryStealthBreakdown = new TerritoryStealthBreakdownPreviewDto
                {
                    TerritoryIndex = 12,
                    Lines = new List<CombatBreakdownLineDto>
                    {
                        new() { Line = "Garrison Watch", GainExact = -2m, BaseValue = "Standard" },
                        new() { Line = "Neutral Sensor", GainExact = 0m, BaseValue = "None" }
                    }
                }
            };
            string stealthText = NativeCombatPreviewPanels.Format(view, stealthResp);
            Assert(stealthText.Contains("- `-2` | BaseValue=`Standard` | Garrison Watch", StringComparison.Ordinal) &&
                   stealthText.Contains("- `0` | Neutral Sensor", StringComparison.Ordinal) &&
                   !stealthText.Contains("BaseValue=`None`", StringComparison.Ordinal),
                $"Non-None BaseValue must be preserved while BaseValue=None is omitted:\n{stealthText}");
        });

        runTest("DeepR11A-5: PlayerPath diagnoses live-visible destination occupant/impassable/border blockers on Fail without leaking fog or stealth", () =>
        {
            var view = BuildBaseView(seat: 0, turn: 366, width: 40, height: 40);
            int originTile = 27 * 40 + 16; // (16,27)
            int destTile = 27 * 40 + 17;   // (17,27)
            var originHex = new HexTileCompleteState { TileIndex = originTile, Column = 16, Row = 27, TerritoryIndex = 10, TerrainType = "TerrainType_Plain", Elevation = 1, VisibilityState = "LiveVisible" };
            var destHex = new HexTileCompleteState { TileIndex = destTile, Column = 17, Row = 27, TerritoryIndex = 11, TerrainType = "TerrainType_Plain", Elevation = 1, VisibilityState = "LiveVisible" };
            view.Map.ExploredHexTiles.AddRange(new[] { originHex, destHex });
            view.Map.ExploredTerritories.Add(new TerritoryCompleteState { TerritoryIndex = 11, OwnerEmpireIndex = 2 });
            var army = new ArmyCompleteState { ArmyGuid = 45000UL, OwnerEmpireIndex = 0, TileIndex = originTile, Column = 16, Row = 27, CanMoveOnWater = false };
            view.Military.OwnArmies.Add(army);
            view.Military.VisibleForeignArmies.Add(new ArmyCompleteState
            {
                ArmyGuid = 45763UL,
                OwnerEmpireIndex = 2,
                TileIndex = destTile,
                Column = 17,
                Row = 27,
                IsInvisible = false
            });
            view.Diplomacy.MajorRelations.Add(new MajorDiplomaticRelationDto
            {
                OtherEmpireIndex = 2,
                DiplomaticState = "VassalToLiege",
                IsAtWar = false,
                ViewerAccess = new EmbassyAccessDto { ViewerEmpireIndex = 0, PartnerEmpireIndex = 2, CanCrossTerritory = false, CanCrossCity = false }
            });

            RoutePreviewResponseDto MakeFail() => new()
            {
                ViewerEmpireIndex = 0,
                ArmyGuid = army.ArmyGuid,
                OriginTileIndex = originTile,
                TargetTileIndex = destTile,
                Turn = view.Meta.Turn,
                LoadId = view.Meta.LoadId,
                RequestStatus = "Completed",
                PathResultStatus = "Fail",
                Succeeded = false,
                EffectiveOptions = new() { MaxTurns = 3 }
            };

            // (a) Non-hostile visible foreign army at destination.
            string foreignFail = LiveMapDatabase.FormatRoutePreview(view, army, 17, 27, MakeFail());
            Assert(foreignFail.Contains("Destination (17,27) is occupied by visible E2 armyId=45763", StringComparison.Ordinal) &&
                   foreignFail.Contains("State=VassalToLiege", StringComparison.Ordinal) &&
                   foreignFail.Contains("not at war", StringComparison.Ordinal) &&
                   !foreignFail.Contains("No specific blocker was reported.", StringComparison.Ordinal) &&
                   !foreignFail.Contains("closed borders block", StringComparison.Ordinal),
                $"PlayerPath Fail must diagnose visible non-hostile foreign army occupant:\n{foreignFail}");

            // (b) Stealthed foreign army (IsInvisible=true) must NEVER be leaked; territory CanCrossTerritory=False is diagnosed instead.
            view.Military.VisibleForeignArmies[0].IsInvisible = true;
            string stealthFail = LiveMapDatabase.FormatRoutePreview(view, army, 17, 27, MakeFail());
            Assert(!stealthFail.Contains("45763", StringComparison.Ordinal) &&
                   stealthFail.Contains("ViewerAccess.CanCrossTerritory=False", StringComparison.Ordinal) &&
                   !stealthFail.Contains("closed borders block", StringComparison.Ordinal),
                $"PlayerPath Fail must never leak stealthed armies and must report ViewerAccess.CanCrossTerritory=False:\n{stealthFail}");

            // (c) Impassable water terrain when CanMoveOnWater=false + own army occupant.
            view.Military.VisibleForeignArmies.Clear();
            view.Diplomacy.MajorRelations.Clear();
            destHex.IsWater = true;
            destHex.TerrainType = "TerrainType_Ocean";
            string waterFail = LiveMapDatabase.FormatRoutePreview(view, army, 17, 27, MakeFail());
            Assert(waterFail.Contains("Water (`Ocean`)", StringComparison.Ordinal) &&
                   waterFail.Contains("CanMoveOnWater=False", StringComparison.Ordinal),
                $"PlayerPath Fail must diagnose impassable water for land army:\n{waterFail}");

            // (d) Fogged destination remains strictly withheld (never inspects destination facts outside live sight).
            destHex.VisibilityState = "ExploredFogged";
            string fogFail = LiveMapDatabase.FormatRoutePreview(view, army, 17, 27, MakeFail());
            Assert(fogFail.Contains("Route withheld outside live sight", StringComparison.Ordinal) &&
                   !fogFail.Contains("Ocean", StringComparison.Ordinal),
                $"PlayerPath must withhold route diagnostics outside live sight:\n{fogFail}");
        });

        runTest("DeepR11A-6: Source hygiene, FoW contracts & strict line caps (<= 980) across all Round 11A files", () =>
        {
            string repoRoot = FindRepoRoot();
            string[] touchedFiles =
            {
                "src/HumankindLLMBridge/Extractors/BattlefieldFacts.cs",
                "src/HumankindArena.CliHost/Panels/BattleTurnPanel.cs",
                "src/HumankindArena.CliHost/Panels/TacticalPanel.cs",
                "src/HumankindArena.CliHost/Panels/BattlePositionAndTelemetry.cs",
                "src/HumankindArena.CliHost/Panels/Batch2PanelRendering.Siege.cs",
                "src/HumankindArena.CliHost/Panels/Batch2PanelRendering.cs",
                "src/HumankindArena.CliHost/Panels/V065RenderFacts.cs",
                "src/HumankindArena.CliHost/Prompts/Batch2PromptFormatters.cs",
                "src/HumankindArena.CliHost/Map/MapHexAndPinsLens.cs",
                "src/HumankindArena.CliHost/Map/PlayerPath.cs",
                "src/HumankindArena.CliHost/Panels/NativeCombatPreviewPanels.Extended.cs",
                "src/HumankindArena.Orchestrator/Tools/LiveStrikePanel.cs",
                "src/HumankindArena.Orchestrator/Tests/DeepRound11ABattleTerrainSiegeAndStrikeFixesTests.cs"
            };
            foreach (string rel in touchedFiles)
            {
                string full = Path.Combine(repoRoot, rel.Replace('/', Path.DirectorySeparatorChar));
                Assert(File.Exists(full), $"Expected touched file to exist: {rel}");
                int lineCount = File.ReadAllLines(full).Length;
                Assert(lineCount <= 980, $"File {rel} exceeded strict 980-line cap ({lineCount} lines).");
            }

            string playerPathSrc = File.ReadAllText(Path.Combine(repoRoot, "src", "HumankindArena.CliHost", "Map", "PlayerPath.cs"));
            Assert(playerPathSrc.Contains("FieldOperationRules.Visible(view, tile)", StringComparison.Ordinal) &&
                   playerPathSrc.Contains("fa.IsInvisible != true", StringComparison.Ordinal) &&
                   !playerPathSrc.Contains("closed borders block", StringComparison.Ordinal),
                "PlayerPath.cs must gate destination inspection behind FieldOperationRules.Visible and exclude stealthed armies.");
        });
    }
}
