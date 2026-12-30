using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;

public static class Round13TacticalAndWakeUpDietTests
{
    private static readonly string BattlePinReportId = new('B', 64);
    private static readonly string StrikeReportId = new('S', 64);
    private static readonly string GiftReviewHex = new('A', 64);
    private static readonly string OsmosisOpaqueId = "osmosis:" + new string('a', 32);

    private static string FindRepoRoot()
    {
        foreach (string start in new[]
        {
            AppContext.BaseDirectory,
            Path.GetDirectoryName(typeof(Round13TacticalAndWakeUpDietTests).Assembly.Location) ?? string.Empty
        })
        {
            if (string.IsNullOrEmpty(start)) continue;
            for (var dir = new DirectoryInfo(start); dir != null; dir = dir.Parent)
            {
                if (File.Exists(Path.Combine(dir.FullName, "HumankindLLMArena.sln")) &&
                    Directory.Exists(Path.Combine(dir.FullName, "src")))
                    return dir.FullName;
            }
        }
        throw new DirectoryNotFoundException("Could not locate HumankindLLMArena.sln root from test base directory.");
    }

    private static ManualRepository LoadManuals() =>
        new(Path.Combine(FindRepoRoot(), "manuals"));

    private static EmpireCompleteHumanView BuildLateGameView(int seat = 0, int turn = 180, int width = 50, int height = 30)
    {
        var view = new EmpireCompleteHumanView
        {
            Meta = new TurnMetaAndVictoryState
            {
                EmpireIndex = seat,
                EmpireName = $"Empire{seat}",
                GameId = "round13-diet-game",
                LoadId = "round13-diet-load",
                Turn = turn,
                SandboxFrame = 420,
                CapturedAtUtc = DateTimeOffset.UnixEpoch.AddSeconds(420),
                IsAlive = true,
                IsReady = false,
                WorldWidth = width,
                WorldHeight = height,
                WorldWrap = true,
                NumberOfMajorEmpires = 4,
                BridgeVersion = "0.6.20",
                OwnFame = 8420f,
                OwnFameExact = 8420m,
                OwnFameRank = 1,
                KnownFameStandings = new List<FameStandingDto>
                {
                    new() { EmpireIndex = 0, EmpireName = "Empire0", CurrentFactionName = "Culture_Era6_Americans", EraIndex = 6, Fame = 8420f, FameExact = 8420m, Rank = 1, IsAlive = true, IsSelf = seat == 0 },
                    new() { EmpireIndex = 1, EmpireName = "Empire1", CurrentFactionName = "Culture_Era6_Germans", EraIndex = 6, Fame = 9100f, FameExact = 9100m, Rank = 0, IsAlive = true, IsSelf = seat == 1 },
                    new() { EmpireIndex = 2, EmpireName = "Empire2", CurrentFactionName = "Culture_Era6_Japanese", EraIndex = 6, Fame = 7600f, FameExact = 7600m, Rank = 2, IsAlive = true, IsSelf = seat == 2 },
                    new() { EmpireIndex = 3, EmpireName = "Empire3", CurrentFactionName = "Culture_Era6_Indians", EraIndex = 6, Fame = 6200f, FameExact = 6200m, Rank = 3, IsAlive = true, IsSelf = seat == 3 }
                }
            },
            EraAndCulture = new EraAndCultureState
            {
                CurrentEraIndex = 6,
                CurrentFactionName = "Culture_Era6_Americans",
                CurrentFactionLocalizedName = "Americans",
                AffinityOrientation = "Expansionist",
                EraStarsEarned = 14,
                EraStarsRequired = 7
            },
            Economy = new EconomyAndResourcesState
            {
                MoneyStock = 14250f,
                MoneyStockExact = 14250m,
                MoneyNet = 620f,
                MoneyNetExact = 620m,
                InfluenceStock = 3890f,
                InfluenceStockExact = 3890m,
                InfluenceNet = 215f,
                InfluenceNetExact = 215m,
                ResearchNet = 1480f,
                ResearchNetExact = 1480m,
                Stability = 92f,
                CityCap = 6,
                CityCountingTowardCap = 5,
                TotalPopulationAndUnitsExact = 145m,
                TotalUnitsCountExact = 32m
            },
            Technology = new TechnologyCompleteState(),
            CultureAndCivics = new CultureAndCivicsState
            {
                OsmosisListComplete = true,
                ActiveOsmosisEvents = new List<CulturalOsmosisDto>()
            },
            Religion = new ReligionCompleteState(),
            WondersAndProjects = new WondersAndProjectsState(),
            Diplomacy = new DiplomacyCompleteState
            {
                GrievanceViewerEmpireIndex = seat,
                ExpansionActive = true,
                NumberOfWars = 1,
                NumberOfAlliances = 0,
                MajorRelations = new List<MajorDiplomaticRelationDto>(),
                Demands = new List<DemandDto>(),
                PendingGifts = new List<GiftPropositionDto>(),
                SurrenderPropositions = new List<SurrenderPropositionDto>(),
                KnownMinorFactions = new List<MinorFactionRelationDto>()
            },
            Military = new MilitaryCompleteState
            {
                OwnArmies = new List<ArmyCompleteState>(),
                OwnSquadrons = new List<SquadronCompleteState>(),
                ActiveBattles = new List<BattleCompleteState>(),
                ActiveSieges = new List<SiegeSummaryDto>(),
                ReportAcknowledgements = new List<PendingReportAck>()
            },
            EventsAndNotifications = new EventsAndNotificationsState
            {
                NarrativeListComplete = true,
                HasPendingNarrativeChoice = false,
                NotificationCount = 0,
                NotificationsTruncated = false,
                UnreadableNotificationCount = 0,
                PendingNarrativeEvents = new List<NarrativeEventDto>(),
                RecentNotifications = new List<TurnNotificationDto>()
            },
            Map = new MapVisionState
            {
                HexTilesIncluded = true,
                ExploredTerritories = new List<TerritoryCompleteState>
                {
                    new() { TerritoryIndex = 1, Name = "Heartland", OwnerEmpireIndex = seat },
                    new() { TerritoryIndex = 2, Name = "Frontier", OwnerEmpireIndex = 1 },
                    new() { TerritoryIndex = 3, Name = "Highlands", OwnerEmpireIndex = 2 },
                    new() { TerritoryIndex = 4, Name = "UgaritReach", OwnerEmpireIndex = 4 }
                },
                ExploredHexTiles = new List<HexTileCompleteState>()
            },
            Settlements = new List<SettlementCompleteState>(),
            IncomingTelegrams = new List<DiplomaticTelegramDto>()
        };

        // Populate 5 rich late-game cities so AssembleWithReport produces a realistic large full-turn prompt.
        for (int c = 0; c < 5; c++)
        {
            ulong cityGuid = (ulong)(7000 + c);
            int col = 2 + c;
            int row = 2;
            int tileIdx = row * width + col;
            view.Map.ExploredHexTiles.Add(new HexTileCompleteState
            {
                TileIndex = tileIdx,
                Column = col,
                Row = row,
                TerritoryIndex = 1,
                VisibilityState = "LiveVisible",
                TerrainType = "TerrainType_Grassland",
                Elevation = 1,
                DistrictName = "Extension_Base_CityCenter"
            });

            var city = new SettlementCompleteState
            {
                SettlementGuid = cityGuid,
                Name = $"Metropolis_{c}",
                Status = "City",
                MainTerritoryIndex = 1,
                TileIndex = tileIdx,
                Column = col,
                Row = row,
                Population = 24,
                StabilityCurrent = 92f,
                StabilityTarget = 95f,
                CurrentPublicOrderState = "Jubilation",
                TargetPublicOrderState = "Jubilation",
                Districts = new List<DistrictCompleteState>(),
                ConstructionQueue = new List<QueuedConstructionDto>(),
                AvailableConstructions = new List<AvailableConstructionDto>()
            };

            for (int q = 0; q < 6; q++)
            {
                city.ConstructionQueue.Add(new QueuedConstructionDto
                {
                    QueueIndex = q,
                    ConstructionId = (ulong)(90000 + c * 100 + q),
                    DefinitionName = $"Infrastructure_Era6_IndustrialComplex_{q}",
                    LocalizedName = $"Industrial Complex Mark {q + 1}",
                    Category = "Infrastructure",
                    ProductionCost = 1800f + q * 250f,
                    ProductionCostExact = 1800m + q * 250m,
                    InvestedProduction = q == 0 ? 600f : 0f,
                    InvestedProductionExact = q == 0 ? 600m : 0m,
                    CurrentUiRemainingTurns = 2 + q
                });
            }
            for (int a = 0; a < 10; a++)
            {
                city.AvailableConstructions.Add(new AvailableConstructionDto
                {
                    DefinitionName = $"Extension_Era6_Quarter_{a}",
                    LocalizedName = $"Modern District Quarter {a + 1}",
                    Category = "District",
                    IsAvailable = true,
                    ProductionCost = 2100f + a * 120f,
                    ProductionCostExact = 2100m + a * 120m
                });
            }
            for (int d = 0; d < 12; d++)
            {
                city.Districts.Add(new DistrictCompleteState
                {
                    DistrictGuid = (ulong)(80000 + c * 100 + d),
                    DefinitionName = $"Extension_Base_ProductionQuarter_{d % 4}",
                    LocalizedName = $"Makers Quarter {d % 4}",
                    DistrictType = "Production",
                    Status = "Built",
                    Column = col,
                    Row = row,
                    TileIndex = tileIdx,
                    IsFortified = d < 4
                });
            }
            view.Settlements.Add(city);
        }

        // Add standing armies to enrich [L2.9] in the full prompt.
        for (int a = 0; a < 6; a++)
        {
            view.Military.OwnArmies.Add(new ArmyCompleteState
            {
                ArmyGuid = (ulong)(6100 + a),
                OwnerEmpireIndex = seat,
                TileIndex = 2 * width + 2 + (a % 5),
                Column = 2 + (a % 5),
                Row = 2,
                MovementSpeed = 6f,
                CombatStrength = 64f,
                Units = new List<UnitCompleteState>
                {
                    new() { UnitGuid = (ulong)(61000 + a * 10 + 1), DefinitionName = "LandUnit_Era6_Common_Tank", LocalizedName = "Tank", HealthRatio = 1f, CombatStrength = 64f }
                }
            });
        }

        return view;
    }

    private static int AddHex(
        EmpireCompleteHumanView view,
        int col,
        int row,
        int territoryIndex,
        string visibility = "LiveVisible",
        string terrain = "TerrainType_Grassland",
        int elevation = 2,
        string? districtName = "Extension_Base_Garrison")
    {
        int tile = row * view.Meta.WorldWidth + col;
        view.Map.ExploredHexTiles.Add(new HexTileCompleteState
        {
            TileIndex = tile,
            Column = col,
            Row = row,
            TerritoryIndex = territoryIndex,
            VisibilityState = visibility,
            TerrainType = terrain,
            Elevation = elevation,
            DistrictName = districtName
        });
        return tile;
    }

    private static BattleCompleteState BuildSiegeBattleWith40IdenticalWalls(
        EmpireCompleteHumanView view,
        ulong battleGuid,
        out List<string> expectedSorted40Coords,
        out string foggedCoord)
    {
        int seat = view.Meta.EmpireIndex;
        int ownUnitTile = AddHex(view, 9, 10, 1, "LiveVisible", "TerrainType_Plain", 1, districtName: null);
        int ownWallTile = AddHex(view, 9, 11, 1, "LiveVisible", "TerrainType_Grassland", 2, districtName: "Extension_Base_Garrison");
        int minorWallTile = AddHex(view, 9, 12, 4, "LiveVisible", "TerrainType_Grassland", 2, districtName: "Extension_Base_CityCenter");
        int dmgWallA = AddHex(view, 18, 14, 2, "LiveVisible", "TerrainType_Grassland", 2, districtName: "Extension_Base_ProductionQuarter");
        int dmgWallB = AddHex(view, 18, 13, 2, "LiveVisible", "TerrainType_Grassland", 2, districtName: "Extension_Base_ProductionQuarter");
        int fogWallTile = AddHex(view, 25, 19, 2, "ExploredFogged", "TerrainType_Forest", 3, districtName: "Extension_Base_Garrison");
        foggedCoord = "(25,19)";

        view.Diplomacy.KnownMinorFactions.Add(new MinorFactionRelationDto
        {
            MinorEmpireIndex = 4,
            Name = "Ugarit",
            IsPeaceful = false
        });

        var arenaTiles = new List<int> { ownUnitTile, ownWallTile, minorWallTile, dmgWallA, dmgWallB, fogWallTile };
        var walls = new List<VisibleFortification>();

        // Create 40 identical intact hostile fortified districts on rows 10..14, cols 10..17, inserted in scrambled order.
        var intactTiles = new List<(int Col, int Row, int Tile)>();
        for (int r = 10; r < 15; r++)
        {
            for (int c = 10; c < 18; c++)
            {
                int t = AddHex(view, c, r, 2, "LiveVisible", "TerrainType_Grassland", 2, districtName: "Extension_Base_CityCenter");
                arenaTiles.Add(t);
                intactTiles.Add((c, r, t));
            }
        }
        expectedSorted40Coords = intactTiles
            .OrderBy(x => x.Row).ThenBy(x => x.Col)
            .Select(x => $"({x.Col},{x.Row})")
            .ToList();

        // Insert in reverse/interleaved order to prove deterministic sorting.
        for (int i = intactTiles.Count - 1; i >= 0; i -= 2)
            walls.Add(new VisibleFortification { TileIndex = intactTiles[i].Tile, EmpireIndex = 1, HealthRatio = 1.0f, VisibleGroupRole = "Defender" });
        for (int i = intactTiles.Count - 2; i >= 0; i -= 2)
            walls.Add(new VisibleFortification { TileIndex = intactTiles[i].Tile, EmpireIndex = 1, HealthRatio = 1.0f, VisibleGroupRole = "Defender" });

        // Distinct HP% (60.0%, 2 entries), distinct own district (90.0%, 1 entry), distinct Minor#4 (75.0%, 1 entry), and 1 fogged entry (must be hidden).
        walls.Add(new VisibleFortification { TileIndex = dmgWallA, EmpireIndex = 1, HealthRatio = 0.6f, VisibleGroupRole = "Defender" });
        walls.Add(new VisibleFortification { TileIndex = dmgWallB, EmpireIndex = 1, HealthRatio = 0.6f, VisibleGroupRole = "Defender" });
        walls.Add(new VisibleFortification { TileIndex = ownWallTile, EmpireIndex = seat, HealthRatio = 0.9f, VisibleGroupRole = "Attacker" });
        walls.Add(new VisibleFortification { TileIndex = minorWallTile, EmpireIndex = 4, HealthRatio = 0.75f, VisibleGroupRole = "Defender" });
        walls.Add(new VisibleFortification { TileIndex = fogWallTile, EmpireIndex = 1, HealthRatio = 1.0f, VisibleGroupRole = "Defender" });

        var battle = new BattleCompleteState
        {
            BattleGuid = battleGuid,
            BattleType = "Siege",
            BattleState = "ContenderRound",
            IsFinished = false,
            ArenaSize = arenaTiles.Count,
            CurrentRound = 3,
            MaximumRoundCount = 12,
            EmpirePlayingIndex = seat,
            AttackerEmpireIndex = seat,
            DefenderEmpireIndex = 1,
            BattleTileIndex = intactTiles[0].Tile,
            BattleColumn = 10,
            BattleRow = 10,
            BattleUnits = new List<BattleUnitDto>
            {
                new() { OwnBattleUnitGuid = 55001UL, EmpireIndex = seat, State = "Deployed", TileIndex = ownUnitTile, Column = 9, Row = 10, IsVisibleToViewer = true }
            },
            ViewerTurn = new BattleViewerTurnDto
            {
                EmpireIndex = seat,
                CurrentTurn = 1,
                BattleState = "ContenderRound",
                ViewerRole = "Attacker",
                OwnGroupRole = "Attacker",
                OwnContenderVerified = true,
                PlayerControlEnabled = true,
                RequireManualBattles = true,
                ForceAIControl = false,
                AutoDeploy = false,
                VisibleArenaTiles = arenaTiles,
                VisibleFortifications = walls
            },
            Report = new BattleReportDto
            {
                Available = true,
                SimulationBattleState = "ContenderRound",
                RoundCount = 3,
                MaximumRoundPerTurn = 3,
                AttackerEmpireIndex = seat,
                DefenderEmpireIndex = 1,
                Attacker = new BattleReportGroupDto { Role = "Attacker", LeaderEmpireIndex = seat },
                Defender = new BattleReportGroupDto { Role = "Defender", LeaderEmpireIndex = 1 },
                Units = new List<BattleReportUnitDto>
                {
                    new()
                    {
                        BattleUnitGuid = 55001UL,
                        UnitGuid = 61001UL,
                        ArmyGuid = 6100UL,
                        EmpireIndex = seat,
                        DefinitionName = "LandUnit_Era6_Common_Tank",
                        LocalizedName = "Tank",
                        BattleUnitState = "Deployed",
                        TileIndex = ownUnitTile,
                        Column = 9,
                        Row = 10,
                        HealthRatio = 1f,
                        CombatStrength = 64f,
                        CombatStrengthExact = 64m,
                        IsVisibleToViewer = true,
                        CanMove = true,
                        CanAttack = true,
                        ViewerTurn = new BattleViewerUnitTurnDto
                        {
                            IsTurnFinished = false,
                            IsDeployedAndIdle = true,
                            MovementRatio = 1f,
                            AttackRange = 4f,
                            VisionRange = 4f,
                            IsBreachUnit = true
                        }
                    }
                }
            }
        };
        view.Military.ActiveBattles.Add(battle);
        return battle;
    }

    private static void AddBattlePin(EmpireCompleteHumanView view, ulong battleGuid, int notificationId, string reportId)
    {
        int seat = view.Meta.EmpireIndex;
        int turn = view.Meta.Turn;
        view.EventsAndNotifications.RecentNotifications.Add(new TurnNotificationDto
        {
            Category = "BattleAftermath",
            DataType = "BattleAftermathNotificationData",
            ViewerEmpireIndex = seat,
            ObservedAtTurn = turn,
            FirstSeenTurn = turn,
            IsNewThisTurn = true,
            Status = "None",
            Flags = "DeletionLock",
            NotificationId = notificationId,
            Fields = new Dictionary<string, string>
            {
                ["BattleGUID"] = battleGuid.ToString(CultureInfo.InvariantCulture),
                ["AttackerEmpireIndex"] = seat.ToString(CultureInfo.InvariantCulture),
                ["AttackerResult"] = "Victory"
            }
        });
        view.EventsAndNotifications.NotificationCount = view.EventsAndNotifications.RecentNotifications.Count;
        view.Military.ReportAcknowledgements.Add(new PendingReportAck
        {
            Viewer = seat,
            Turn = turn,
            ResultBattleGuid = battleGuid,
            ReportId = reportId,
            Action = BattlePin.Action,
            Phase = "None",
            OwnParticipationVerified = true
        });
    }

    public static void RunAll(Action<string, Action> Run, Action<bool, string> Assert)
    {
        foreach (var shape in new[] { "one", "many", "terrain", "plain" })
        Run("R283 wake battle checks remain visible, strategic orders stay closed " + shape, () =>
        {
            var v = BuildLateGameView(); var manuals = LoadManuals();
            var b = BuildSiegeBattleWith40IdenticalWalls(v, 91409UL, out _, out string fog);
            v.Meta.MandatoryTurnBlockers.Add(new() { Category = "ActiveBattle", ReferenceId = "91409" });
            var a = v.Military.OwnArmies[1]; var t = b.ViewerTurn;
            t.VisibleReinforcementEdges = t.VisibleArenaTiles.Take(shape == "many" ? 20 : shape == "plain" ? 0 : 1).ToList();
            bool rows = shape is "one" or "many";
            if (rows)
            {
                b.Reinforcements.Add(new() { OwnCandidate = true, IsVisibleToViewer = true, EmpireIndex = 0,
                    ArmyGuid = a.ArmyGuid, TileIndex = a.TileIndex, CanJoinHere = true, OrderCheckFrame = 420,
                    PositionJoinAllowed = false, PositionJoinCheckFrame = 420 });
                b.Reinforcements.Add(new() { ArmyGuid = 7654321, EmpireIndex = 1, IsVisibleToViewer = false });
            }
            string Panel() => EnginePanelInspector.InspectPanel(v, "military", "battle:91409", null, null, null, null, true);
            string normal = Panel(); const string closed = "Reinforcement orders are unavailable in this reply.";
            Assert(!normal.Contains(closed) && normal.Contains("Use army_upkeep(op=reinforce") == rows &&
                normal.Contains("only if DirectJoin=true") == (shape == "terrain"), "Ordinary panel control");
            foreach (var policy in new PromptBudgetPolicy?[] { null, PromptBudgetPolicy.HighCapacity1M70 })
            foreach (var text in new[] { TurnPromptAssembler.WakeUpReply(v, manuals, policy:policy)?.PromptMarkdown,
                TurnPromptAssembler.TacticalReply(v, manuals, policy)?.PromptMarkdown })
            {
                int at = text?.IndexOf("## Battle 91409", StringComparison.Ordinal) ?? -1;
                Assert(at >= 0, "Missing reply panel"); string panel = text![at..];
                Assert(!panel.Contains("army_upkeep") && !panel.Contains("move_reinforce") && panel.Contains("battle_command") &&
                    !panel.Contains(fog) && !panel.Contains("7654321") && panel.Contains(closed) == (rows || shape == "terrain" && policy != null),
                    "Reply offered a strategic action, lost a tactical option or disclosed a hidden row");
                Assert(!rows || panel.Contains("OrderCheck(ValidateOrderJoinBattle)=True@F420") &&
                    panel.Contains("PositionCheck(RequestJoinBattleAvailability)=Blocked:Unknown@F420") &&
                    panel.Contains("Joined=NotConfirmed") && panel.Contains("Visible reinforcement edges"), "Lost admission evidence");
            }
            Assert(Panel() == normal, "Reply mode leaked to a later strategic panel");
        });

        Run("Round13-B1: OPT 3.2 TacticalPanel groups 40 identical fortified districts with deterministic coords, >=5,000 char savings, distinct entries preserved, and FoW intact", () =>
        {
            var view = BuildLateGameView(seat: 0, turn: 180);
            BuildSiegeBattleWith40IdenticalWalls(view, 91301UL, out var expected40Coords, out string foggedCoord);

            string expectedGroupedCoords = string.Join(" ", expected40Coords);
            string expectedGroupedLine =
                $"Fortified districts (x40) | E1 | fortification {1.0f:P1}. Original group=Defender, current side=Defender. Inspect with a Breach=True unit. Only the cursor confirms an action. Coords: {expectedGroupedCoords}";

            // Compute exact ungrouped baseline for those 40 identical districts.
            int ungrouped40Chars = expected40Coords.Sum(c =>
                $"Fortified district {c} | E1 | fortification {1.0f:P1}. Original group=Defender, current side=Defender. Inspect with a Breach=True unit. Only the cursor confirms an action.\n".Length);
            int grouped40Chars = expectedGroupedLine.Length + 1;
            int savedChars = ungrouped40Chars - grouped40Chars;
            Assert(savedChars >= 5_000,
                $"OPT 3.2 grouping 40 identical fortified districts must save >= 5,000 chars vs ungrouped (saved={savedChars}, ungrouped={ungrouped40Chars}, grouped={grouped40Chars}).");

            foreach (string sel in new[] { "battle:91301", "battle:91301:terrain" })
            {
                string rendered = EnginePanelInspector.InspectPanel(view, "military", sel);
                Assert(rendered.Contains(expectedGroupedLine, StringComparison.Ordinal),
                    $"{sel} must emit one compact grouped line with all 40 deterministically sorted coordinates:\n{rendered}");
                foreach (string coord in expected40Coords)
                {
                    Assert(rendered.Contains(coord, StringComparison.Ordinal),
                        $"{sel} dropped fortified district coordinate {coord}.");
                }
                Assert(rendered.Contains($"Fortified districts (x2) | E1 | fortification {0.6f:P1}. Original group=Defender, current side=Defender. Inspect with a Breach=True unit. Only the cursor confirms an action. Coords: (18,13) (18,14)", StringComparison.Ordinal),
                    $"{sel} must keep distinct damaged HP% (60.0%) in a separate grouped line with sorted coords:\n{rendered}");
                Assert(rendered.Contains($"Fortified district (9,11) | E0 | fortification {0.9f:P1}. Original group=Attacker, current side=Attacker. Own district.", StringComparison.Ordinal),
                    $"{sel} must preserve exact singular format for count==1 own fortified district:\n{rendered}");
                Assert(rendered.Contains($"Fortified district (9,12) | Minor#4(Ugarit) | fortification {0.75f:P1}. Original group=Defender, current side=Defender. Inspect with a Breach=True unit. Only the cursor confirms an action.", StringComparison.Ordinal),
                    $"{sel} must preserve exact singular format and Minor# label for count==1 minor fortified district:\n{rendered}");
                Assert(!rendered.Contains(foggedCoord, StringComparison.Ordinal),
                    $"{sel} leaked fogged fortified district coordinate {foggedCoord} (FoW violation).");
            }
        });

        Run("Round13-B2: OPT 3.3 WakeUpReply produces compact focused prompts for non-battle wake-ups (DiplomacyOffer, EnforcedDemand, NarrativeEvent, Osmosis, CultureConfirmation, BattleReportAck)", () =>
        {
            var manuals = LoadManuals();

            // (a) DiplomacyOffer + EnforcedDemand + Incoming Gift + Telegram
            var dipView = BuildLateGameView(seat: 0, turn: 180);
            dipView.Diplomacy.MajorRelations.Add(new MajorDiplomaticRelationDto
            {
                OtherEmpireIndex = 1,
                OtherEmpireName = "Empire1",
                OtherFactionName = "Culture_Era6_Germans",
                OtherEraIndex = 6,
                OtherIsAlive = true,
                IsFullyKnown = true,
                DiplomaticState = "Peace",
                IsAtWar = false,
                MyWarSupport = 42f,
                TheirWarSupport = 58f,
                TheirWarSupportKnown = true,
                ActiveAgreements = "OpenBorders",
                PendingAgreementProposition = new DiplomaticPropositionDto
                {
                    Category = "TradeAllResources",
                    Status = "Countered",
                    InitiatorEmpireIndex = 1,
                    SignerEmpireIndex = 0,
                    TurnProposed = 180,
                    Bribe = 250f,
                    BribeExact = 250m
                },
                PendingTreatyPropositions = new List<PendingTreatyPropositionDto>
                {
                    new()
                    {
                        TreatyType = "Alliance",
                        PropositionStatus = "Proposed",
                        InitiatorEmpireIndex = 1,
                        SignerEmpireIndex = 0,
                        TurnProposed = 180,
                        Bribe = 0f,
                        BribeExact = 0m
                    }
                },
                AvailableActions = new List<DiplomaticActionOptionDto>
                {
                    new() { Action = "SignAgreement", IsAvailable = true, CanAfford = true, FailureFlags = "None", MoneyCost = 250f, MoneyCostExact = 250m },
                    new() { Action = "IgnoreAgreement", IsAvailable = true, CanAfford = true, FailureFlags = "None" },
                    new() { Action = "SignTreaty", IsAvailable = true, CanAfford = true, FailureFlags = "None" },
                    new() { Action = "IgnoreTreaty", IsAvailable = true, CanAfford = true, FailureFlags = "None" },
                    new() { Action = "AcceptDemands", IsAvailable = true, CanAfford = true, FailureFlags = "None" },
                    new() { Action = "RefuseDemands", IsAvailable = true, CanAfford = true, FailureFlags = "None" },
                    new() { Action = "AcceptGift", IsAvailable = true, CanAfford = true, FailureFlags = "None" },
                    new() { Action = "RefuseGift", IsAvailable = true, CanAfford = true, FailureFlags = "None" }
                }
            });
            dipView.Meta.MandatoryTurnBlockers.Add(new MandatoryBlockerDto
            {
                Category = "EnforcedDemand",
                ReferenceId = "1",
                Description = "Pending enforced diplomatic demand with empire 1."
            });
            dipView.Diplomacy.Demands.Add(new DemandDto
            {
                Index = 14,
                InitiatorEmpireIndex = 1,
                TargetEmpireIndex = 0,
                GrievanceType = "OppressingMyPeople",
                Status = "Enforced",
                TargetGainType = "Money",
                MoneyValue = 600f,
                MoneyValueExact = 600m,
                GrievanceCount = 1,
                TurnCreated = 179
            });
            dipView.Diplomacy.PendingGifts.Add(new GiftPropositionDto
            {
                Review = GiftReviewHex,
                InitiatorEmpireIndex = 1,
                OtherEmpireIndex = 0,
                Status = "Proposed",
                ProposedAtTurn = 180,
                IsInitiator = false,
                MoneyCurrent = 300f,
                MoneyExact = 300m,
                InfluenceCurrent = 0f,
                InfluenceExact = 0m,
                AvailableEntities = new List<GiftEntityOptionDto>
                {
                    new() { EntityGuid = 44556UL, EntityName = "FrontierOutpost", GiftType = "Territory", IsIncluded = true, FailureFlags = "None" }
                }
            });
            dipView.IncomingTelegrams.Add(new DiplomaticTelegramDto
            {
                MailboxEmpireIndex = 0,
                MailboxLoadId = "round13-diet-load",
                TelegramId = 1,
                Turn = 180,
                SenderEmpireIndex = 1,
                RecipientEmpireIndex = 0,
                IsPublicBroadcast = false,
                Subject = "Trade terms",
                Message = "Sign our trade agreement and we withdraw border pressure."
            });

            Assert(TurnPromptAssembler.TacticalReply(dipView, manuals) == null,
                "Legacy TacticalReply must still return null for diplomacy-only wake-ups.");

            var fullDip = TurnPromptAssembler.AssembleWithReport(dipView, manuals);
            var wakeDip = TurnPromptAssembler.WakeUpReply(dipView, manuals);
            Assert(wakeDip.HasValue, "WakeUpReply must succeed for DiplomacyOffer + EnforcedDemand + Gift wake-up.");
            string dipPrompt = wakeDip!.Value.PromptMarkdown;
            Assert(dipPrompt.Length < 15_000 && dipPrompt.Length * 2 < fullDip.PromptMarkdown.Length,
                $"Diplomacy WakeUpReply must be compact (<15K and <50% of full prompt). Got wake={dipPrompt.Length:N0}, full={fullDip.PromptMarkdown.Length:N0}.");
            Assert(dipPrompt.Contains("TradeAllResources", StringComparison.Ordinal) &&
                   dipPrompt.Contains("250", StringComparison.Ordinal) &&
                   dipPrompt.Contains("Alliance", StringComparison.Ordinal) &&
                   dipPrompt.Contains("Enforced Demand", StringComparison.Ordinal) &&
                   dipPrompt.Contains("OppressingMyPeople", StringComparison.Ordinal) &&
                   dipPrompt.Contains("600", StringComparison.Ordinal) &&
                   dipPrompt.Contains("giftEntityId=44556", StringComparison.Ordinal) &&
                   dipPrompt.Contains("Trade terms", StringComparison.Ordinal) &&
                   dipPrompt.Contains("view_panel(tab=\"diplomacy\", targetId=\"1\")", StringComparison.Ordinal) &&
                   !dipPrompt.Contains("## [L2.4]", StringComparison.Ordinal) &&
                   !dipPrompt.Contains("## [L4]", StringComparison.Ordinal),
                $"Diplomacy WakeUpReply must preserve every offer/demand/gift/message ID & term while omitting unrelated strategy layers:\n{dipPrompt}");

            // (b) NarrativeEvent + CulturalOsmosis + CultureConfirmation
            var evView = BuildLateGameView(seat: 0, turn: 180);
            evView.EventsAndNotifications.HasPendingNarrativeChoice = true;
            evView.Meta.MandatoryTurnBlockers.Add(new MandatoryBlockerDto
            {
                Category = "NarrativeEvent",
                ReferenceId = "pending_narrative",
                Description = "One or more narrative events require a choice."
            });
            evView.EventsAndNotifications.PendingNarrativeEvents.Add(new NarrativeEventDto
            {
                EventGuid = 88101UL,
                DefinitionName = "NarrativeEvent_Era6_TestCrisis",
                Title = "Industrial Strikes",
                Description = "Factory workers demand shorter hours.",
                TriggerTurn = 180,
                ViewerEmpireIndex = 0,
                ObservedAtTurn = 180,
                ObservedLoadId = "round13-diet-load",
                TargetEntityGuid = 7000UL,
                TargetColumn = 2,
                TargetRow = 2,
                Choices = new List<NarrativeChoiceDto>
                {
                    new() { ChoiceIndex = 0, Title = "Negotiate", Description = "Raise wages.", IsAvailable = true, FailureFlags = "None" },
                    new() { ChoiceIndex = 1, Title = "Suppress", Description = "Send troops.", IsAvailable = true, FailureFlags = "None" }
                }
            });
            evView.CultureAndCivics.ActiveOsmosisEvents.Add(new CulturalOsmosisDto
            {
                IsChoice = true,
                PlayerEventId = OsmosisOpaqueId,
                OsmosisType = "CivicsShakedown",
                Receiver = 0,
                InfluencerEmpireIndex = 1,
                SettlementGuid = 7000UL,
                TerritoryIndex = 1,
                ItemName = "Civic_PressFreedom",
                CivicChoiceName = "Choice_FreePress",
                PurchaseOrderValid = true,
                DiscardOrderValid = true,
                AcceptMoneyCostExact = 420m,
                DiscardInfluenceCostExact = 110m
            });
            evView.EraAndCulture.HasChosenNextFaction = true;
            evView.EraAndCulture.IsNextFactionConfirmed = false;
            evView.EraAndCulture.NextFactionName = "Culture_Era6_Australians";
            evView.EraAndCulture.NextFactionChoice = new NextFactionChoiceDto
            {
                NextFactionName = "Culture_Era6_Australians",
                NextFactionDisplayName = "Australians",
                IsChosen = true,
                IsConfirmed = false,
                CanConfirm = true,
                CanCancel = true
            };

            var fullEv = TurnPromptAssembler.AssembleWithReport(evView, manuals);
            var wakeEv = TurnPromptAssembler.WakeUpReply(evView, manuals);
            Assert(wakeEv.HasValue, "WakeUpReply must succeed for NarrativeEvent + CulturalOsmosis + CultureConfirmation.");
            string evPrompt = wakeEv!.Value.PromptMarkdown;
            Assert(evPrompt.Length < 12_000 && evPrompt.Length * 2 < fullEv.PromptMarkdown.Length,
                $"Event/Osmosis/Culture WakeUpReply must be compact (<12K and <50% of full prompt). Got wake={evPrompt.Length:N0}, full={fullEv.PromptMarkdown.Length:N0}.");
            Assert(evPrompt.Contains("eventId=\"88101\"", StringComparison.Ordinal) &&
                   evPrompt.Contains("choice=\"0\"", StringComparison.Ordinal) &&
                   evPrompt.Contains("choice=\"1\"", StringComparison.Ordinal) &&
                   evPrompt.Contains($"eventId=\"{OsmosisOpaqueId}\"", StringComparison.Ordinal) &&
                   evPrompt.Contains("420", StringComparison.Ordinal) &&
                   evPrompt.Contains("110", StringComparison.Ordinal) &&
                   evPrompt.Contains("Culture_Era6_Australians", StringComparison.Ordinal) &&
                   evPrompt.Contains("view_panel(tab=\"events\")", StringComparison.Ordinal) &&
                   evPrompt.Contains("view_panel(tab=\"cultures\"", StringComparison.Ordinal) &&
                   !evPrompt.Contains("ReferenceId=`pending_narrative`", StringComparison.Ordinal),
                $"Event/Osmosis/Culture WakeUpReply must keep every actionable ID/choice/cost and deduplicate coarse pending_narrative blocker:\n{evPrompt}");

            // (c) BattleReportAck (BattlePin.Action only, excluding strike reports) + FinalConfirmation
            var pinView = BuildLateGameView(seat: 0, turn: 180);
            AddBattlePin(pinView, 91377UL, 501, BattlePinReportId);
            pinView.Military.ReportAcknowledgements.Add(new PendingReportAck
            {
                Viewer = 0,
                Turn = 180,
                TileIndex = 2 * 50 + 2,
                ReportId = StrikeReportId,
                Action = "ack_bombardment",
                Phase = "ArtilleryStrike",
                OwnParticipationVerified = true
            });

            var wakePin = TurnPromptAssembler.WakeUpReply(pinView, manuals);
            Assert(wakePin.HasValue, "WakeUpReply must succeed for pending BattlePin.Action report acknowledgement.");
            string pinPrompt = wakePin!.Value.PromptMarkdown;
            Assert(pinPrompt.Length < 10_000 &&
                   pinPrompt.Contains($"acknowledge_report(reportId=\"{BattlePinReportId}\")", StringComparison.Ordinal) &&
                   pinPrompt.Contains("91377", StringComparison.Ordinal) &&
                   pinPrompt.Contains("view_panel(tab=\"military\", targetId=\"reports\")", StringComparison.Ordinal) &&
                   !pinPrompt.Contains(StrikeReportId, StringComparison.Ordinal),
                $"BattleReportAck WakeUpReply must include BattlePin reportId and exclude unrelated strike reports:\n{pinPrompt}");

            // Empty wake-up view returns null unless requireFinalConfirmation=true.
            var clearView = BuildLateGameView(seat: 0, turn: 180);
            Assert(TurnPromptAssembler.WakeUpReply(clearView, manuals, requireFinalConfirmation: false) == null,
                "WakeUpReply must return null when no wake-up blockers or battle pins exist and requireFinalConfirmation=false.");
            var closingPrompt = TurnPromptAssembler.WakeUpReply(clearView, manuals, requireFinalConfirmation: true);
            Assert(closingPrompt.HasValue && closingPrompt.Value.PromptMarkdown.Length < 8_000 &&
                   closingPrompt.Value.PromptMarkdown.Contains("FinalConfirmation", StringComparison.Ordinal),
                "WakeUpReply(requireFinalConfirmation: true) must produce a compact closing prompt.");
        });

        Run("Round13-B3: OPT 3.3 WakeUpReply handles mixed ActiveBattle + Diplomacy + BattleReportAck and non-tactical Confirmation/Result battle phases compactly", () =>
        {
            var manuals = LoadManuals();
            var mixed = BuildLateGameView(seat: 0, turn: 180);
            BuildSiegeBattleWith40IdenticalWalls(mixed, 91355UL, out _, out _);
            mixed.Meta.MandatoryTurnBlockers.Add(new MandatoryBlockerDto { Category = "ActiveBattle", ReferenceId = "91355" });
            mixed.Diplomacy.MajorRelations.Add(new MajorDiplomaticRelationDto
            {
                OtherEmpireIndex = 2,
                OtherEmpireName = "Empire2",
                OtherFactionName = "Culture_Era6_Japanese",
                OtherEraIndex = 6,
                OtherIsAlive = true,
                IsFullyKnown = true,
                DiplomaticState = "Peace",
                IsAtWar = false,
                MyWarSupport = 50f,
                TheirWarSupport = 45f,
                TheirWarSupportKnown = true,
                PendingAgreementProposition = new DiplomaticPropositionDto
                {
                    Category = "OpenBorders",
                    Status = "Proposed",
                    InitiatorEmpireIndex = 2,
                    SignerEmpireIndex = 0,
                    TurnProposed = 180,
                    Bribe = 0f,
                    BribeExact = 0m
                },
                AvailableActions = new List<DiplomaticActionOptionDto>
                {
                    new() { Action = "SignAgreement", IsAvailable = true, CanAfford = true, FailureFlags = "None" },
                    new() { Action = "IgnoreAgreement", IsAvailable = true, CanAfford = true, FailureFlags = "None" }
                }
            });
            AddBattlePin(mixed, 91340UL, 601, BattlePinReportId);

            Assert(TurnPromptAssembler.TacticalReply(mixed, manuals) == null,
                "Legacy TacticalReply must return null for mixed ActiveBattle + Diplomacy wake-ups.");

            var fullMixed = TurnPromptAssembler.AssembleWithReport(mixed, manuals);
            var wakeMixed = TurnPromptAssembler.WakeUpReply(mixed, manuals);
            Assert(wakeMixed.HasValue, "WakeUpReply must succeed for mixed ActiveBattle + Diplomacy + BattleReportAck.");
            string mp = wakeMixed!.Value.PromptMarkdown;
            Assert(mp.Length < 15_000 && mp.Length * 2 < fullMixed.PromptMarkdown.Length,
                $"Mixed wake-up prompt (with 40 grouped fortified districts + diplomacy + battle pin) must stay <15K and <50% of full prompt. Got wake={mp.Length:N0}, full={fullMixed.PromptMarkdown.Length:N0}.");
            Assert(mp.Contains("## Battle 91355", StringComparison.Ordinal) &&
                   mp.Contains("Fortified districts (x40)", StringComparison.Ordinal) &&
                   mp.Contains("battleUnitId=55001", StringComparison.Ordinal) &&
                   mp.Contains("Empire #2", StringComparison.Ordinal) &&
                   mp.Contains("OpenBorders", StringComparison.Ordinal) &&
                   mp.Contains($"acknowledge_report(reportId=\"{BattlePinReportId}\")", StringComparison.Ordinal) &&
                   mp.Contains("91340", StringComparison.Ordinal),
                $"Mixed WakeUpReply lost battle, diplomacy, or battle-pin actionable details:\n{mp}");

            // Non-tactical battle phases (Confirmation & ResultAcknowledge) without a live unit report must also use compact WakeUpReply.
            var confView = BuildLateGameView(seat: 0, turn: 180);
            confView.Military.ActiveBattles.Add(new BattleCompleteState
            {
                BattleGuid = 91388UL,
                BattleType = "Normal",
                BattleState = "Confirmation",
                IsFinished = false,
                AttackerEmpireIndex = 1,
                DefenderEmpireIndex = 0,
                AttackerConfirmationReady = true,
                DefenderConfirmationReady = false,
                ViewerTurn = new BattleViewerTurnDto
                {
                    EmpireIndex = 0,
                    BattleState = "Confirmation",
                    ViewerRole = "Defender",
                    OwnGroupRole = "Defender",
                    OwnContenderVerified = true,
                    OwnConfirmationReady = false,
                    CanConfirmNow = true,
                    ForceAIControl = false,
                    RequireManualBattles = false
                }
            });
            var wakeConf = TurnPromptAssembler.WakeUpReply(confView, manuals);
            Assert(wakeConf.HasValue && wakeConf.Value.PromptMarkdown.Length < 12_000 &&
                   wakeConf.Value.PromptMarkdown.Contains("## Battle 91388", StringComparison.Ordinal) &&
                   wakeConf.Value.PromptMarkdown.Contains("battle_command", StringComparison.Ordinal),
                "WakeUpReply must compactly render Confirmation-phase battle wake-ups even when RequireManualBattles=false and Report is null.");

            var ackView = BuildLateGameView(seat: 0, turn: 180);
            ackView.Military.ActiveBattles.Add(new BattleCompleteState
            {
                BattleGuid = 91389UL,
                BattleType = "Normal",
                BattleState = "ResultAcknowledge",
                IsFinished = true,
                AttackerEmpireIndex = 0,
                DefenderEmpireIndex = 1,
                ViewerTurn = new BattleViewerTurnDto
                {
                    EmpireIndex = 0,
                    BattleState = "ResultAcknowledge",
                    ViewerRole = "Attacker",
                    OwnGroupRole = "Attacker",
                    OwnContenderVerified = true,
                    CanAcknowledgeResultNow = true,
                    HasAcknowledgedPhase = false,
                    NativeResultPresentationActive = false,
                    RequireManualBattles = true
                }
            });
            var wakeAck = TurnPromptAssembler.WakeUpReply(ackView, manuals);
            Assert(wakeAck.HasValue && wakeAck.Value.PromptMarkdown.Length < 12_000 &&
                   wakeAck.Value.PromptMarkdown.Contains("## Battle 91389", StringComparison.Ordinal) &&
                   wakeAck.Value.PromptMarkdown.Contains("action=\"ack\"", StringComparison.Ordinal),
                "WakeUpReply must compactly render ResultAcknowledge battle wake-ups.");
        });

        Run("Round13-B4: Backward compatibility of TacticalReply, fail-closed guards on incomplete/foreign views, source hygiene, and strict line caps (<= 970)", () =>
        {
            var manuals = LoadManuals();
            var view = BuildLateGameView(seat: 0, turn: 180);
            var battle = BuildSiegeBattleWith40IdenticalWalls(view, 91399UL, out _, out _);
            view.Meta.MandatoryTurnBlockers.Add(new MandatoryBlockerDto { Category = "ActiveBattle", ReferenceId = "91399" });

            var legacyReply = TurnPromptAssembler.TacticalReply(view, manuals);
            var wakeReply = TurnPromptAssembler.WakeUpReply(view, manuals);
            Assert(legacyReply.HasValue && wakeReply.HasValue,
                "Both legacy TacticalReply and generalized WakeUpReply must succeed on a valid battle-only manual wake-up.");
            Assert(legacyReply!.Value.PromptMarkdown.Contains("## Battle 91399", StringComparison.Ordinal) &&
                   legacyReply.Value.PromptMarkdown.Contains("LAYER 1: DETERMINISTIC MECHANICS REFERENCE", StringComparison.Ordinal) &&
                   !legacyReply.Value.PromptMarkdown.Contains("## [L3]", StringComparison.Ordinal),
                "Legacy TacticalReply lost required battle header, charter, or L3 exclusion.");
            Assert(wakeReply!.Value.PromptMarkdown.Length < legacyReply.Value.PromptMarkdown.Length,
                $"Generalized WakeUpReply ({wakeReply.Value.PromptMarkdown.Length:N0}) should be leaner than legacy full-charter TacticalReply ({legacyReply.Value.PromptMarkdown.Length:N0}).");

            // Fail-closed checks: observer seat, missing live tactical report, unavailable section, missing hexes, eliminated empire.
            battle.ViewerTurn.EmpireIndex = 2;
            Assert(TurnPromptAssembler.TacticalReply(view, manuals) == null && TurnPromptAssembler.WakeUpReply(view, manuals) == null,
                "Foreign ViewerTurn.EmpireIndex must fail closed on both TacticalReply and WakeUpReply.");
            battle.ViewerTurn.EmpireIndex = 0;

            battle.Report.Available = false;
            Assert(TurnPromptAssembler.TacticalReply(view, manuals) == null && TurnPromptAssembler.WakeUpReply(view, manuals) == null,
                "Missing live tactical report during IsOurPhase must fail closed on both TacticalReply and WakeUpReply.");
            battle.Report.Available = true;

            view.UnavailableSections.Add("Domain10.Diplomacy");
            Assert(TurnPromptAssembler.TacticalReply(view, manuals) == null && TurnPromptAssembler.WakeUpReply(view, manuals) == null,
                "UnavailableSections must fail closed on both TacticalReply and WakeUpReply.");
            view.UnavailableSections.Clear();

            view.Map.HexTilesIncluded = false;
            Assert(TurnPromptAssembler.TacticalReply(view, manuals) == null && TurnPromptAssembler.WakeUpReply(view, manuals) == null,
                "HexTilesIncluded=false must fail closed on both TacticalReply and WakeUpReply.");
            view.Map.HexTilesIncluded = true;

            view.Meta.IsAlive = false;
            Assert(TurnPromptAssembler.TacticalReply(view, manuals) == null && TurnPromptAssembler.WakeUpReply(view, manuals) == null,
                "Eliminated empire must fail closed on both TacticalReply and WakeUpReply.");

            // Strict line-cap ceilings & source hygiene checks across Track B owned files.
            string root = FindRepoRoot();
            var lineCaps = new (string RelPath, int MaxLines, bool CheckDeterminismAndHygiene)[]
            {
                ("src/HumankindArena.CliHost/Panels/TacticalPanel.cs", 970, true),
                ("src/HumankindArena.CliHost/Prompts/TacticalReplyPrompt.cs", 970, true),
                ("src/HumankindArena.Orchestrator/Tests/Round13TacticalAndWakeUpDietTests.cs", 970, false),
                ("src/HumankindArena.Orchestrator/EmpireTurnToolSession.cs", 998, false)
            };

            foreach (var (relPath, maxLines, checkHygiene) in lineCaps)
            {
                string fullPath = Path.Combine(root, relPath.Replace('/', Path.DirectorySeparatorChar));
                Assert(File.Exists(fullPath), $"Missing Track B owned file: {relPath}");
                string[] lines = File.ReadAllLines(fullPath);
                Assert(lines.Length > 0 && lines.Length <= maxLines,
                    $"File {relPath} has {lines.Length} lines (strict cap <= {maxLines}).");
                if (checkHygiene)
                {
                    string raw = string.Join("\n", lines);
                    Assert(!raw.Contains("LocalEmpire", StringComparison.OrdinalIgnoreCase) &&
                           !raw.Contains("EffectMapper", StringComparison.OrdinalIgnoreCase) &&
                           !raw.Contains("DateTime.Now", StringComparison.Ordinal) &&
                           !raw.Contains("DateTime.UtcNow", StringComparison.Ordinal) &&
                           !raw.Contains("Guid.NewGuid", StringComparison.Ordinal) &&
                           !raw.Contains("new Random", StringComparison.Ordinal) &&
                           !raw.Contains("Environment.TickCount", StringComparison.Ordinal),
                        $"Production file {relPath} violated hygiene or determinism guards.");
                }
            }

            string tacticalSrc = File.ReadAllText(Path.Combine(root, "src", "HumankindArena.CliHost", "Panels", "TacticalPanel.cs"));
            Assert(tacticalSrc.Contains("V065FollowupRenderFacts.FormatBattleReportActorLabel(view, wall.EmpireIndex)", StringComparison.Ordinal),
                "TacticalPanel.cs must retain V065FollowupRenderFacts.FormatBattleReportActorLabel(view, wall.EmpireIndex).");

            string sessionSrc = File.ReadAllText(Path.Combine(root, "src", "HumankindArena.Orchestrator", "EmpireTurnToolSession.cs"));
            Assert(sessionSrc.Contains("TurnPromptAssembler.WakeUpReply(", StringComparison.Ordinal),
                "EmpireTurnToolSession.cs must wire TurnPromptAssembler.WakeUpReply for same-turn wake-up waves.");
        });
    }
}
