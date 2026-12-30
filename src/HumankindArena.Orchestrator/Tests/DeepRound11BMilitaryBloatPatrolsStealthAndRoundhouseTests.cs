using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;

public static class DeepRound11BMilitaryBloatPatrolsStealthAndRoundhouseTests
{
    private static void Assert(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException(message);
    }

    private static int CountOccurrences(string text, string needle)
    {
        int count = 0, idx = 0;
        while ((idx = text.IndexOf(needle, idx, StringComparison.Ordinal)) >= 0)
        {
            count++;
            idx += needle.Length;
        }
        return count;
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

    private static EmpireCompleteHumanView BuildBaseView(int seat = 0) => new()
    {
        Meta = new TurnMetaAndVictoryState
        {
            BridgeVersion = "0.6.17",
            GameId = "game-r11b",
            LoadId = "load-r11b",
            SandboxFrame = 3660,
            Turn = 366,
            WorldWidth = 100,
            WorldHeight = 50,
            WorldWrap = true,
            EmpireIndex = seat,
            EmpireName = "Turks",
            NumberOfMajorEmpires = 4,
            IsAlive = true,
            OwnFame = 19200,
            FameLeaderboardEnabled = true,
            OwnFameRank = 1,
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
        Economy = new EconomyAndResourcesState
        {
            MoneyStock = 54000f,
            MoneyNet = 4200f,
            InfluenceStock = 18000f,
            InfluenceNet = 850f,
            ResearchNet = 3200f
        }
    };

    private static ArmyCompleteState MakeOwnArmy(ulong id, int col, int row, int terr, int unitCount = 4) => new()
    {
        ArmyGuid = id,
        OwnerEmpireIndex = 0,
        Column = col,
        Row = row,
        TileIndex = row * 100 + col,
        TerritoryIndex = terr,
        MovementSpeed = 8f,
        CombatStrength = 320f,
        CombatStrengthExact = 320m,
        HealthRatio = 1f,
        Upkeep = 60f,
        UpkeepExact = 60m,
        CanMoveOnWater = true,
        IsAutoExplore = false,
        GoToDestinationTileIndex = -1,
        GoToDestinationTurn = -1,
        IsLocked = false,
        OwnCondition = new OwnArmyConditionDto
        {
            IsLockedByBattle = false,
            AwakeState = "Awake",
            HasGoToAction = false,
            CanFurtherGoToAction = false
        },
        Units = Enumerable.Range(0, unitCount).Select(i => new UnitCompleteState
        {
            UnitGuid = id * 10UL + (ulong)i,
            DefinitionName = "LandUnit_Era6_Common_MediumTanks",
            LocalizedName = "Medium Tank",
            CombatStrength = 67f,
            CombatStrengthExact = 67m,
            HealthRatio = 1f,
            MovementRatio = 1f,
            MovementRatioExact = 1m,
            LandSpeed = 8f,
            NavalSpeed = 6f,
            VeterancyLevel = 1f,
            Upkeep = 15f,
            UpkeepExact = 15m
        }).ToList()
    };

    public static void Run(Action<string, Action> runTest)
    {
        runTest("DeepR11B-1: BuildBattleReportPanelLines collapses >=5 identical DirectJoin=False refusals, dedupes CanHumanInstantResolve & Siege prep Rounds, and keeps T356 military overview <14,000 chars", () =>
        {
            var view = BuildBaseView();
            view.Meta.Turn = 356;
            view.Military.TotalCombatStrength = 14800f;
            view.Military.ArmyMaximumSize = 8f;
            view.Military.GroundCombatStrength = 12200f;
            view.Military.NavalCombatStrength = 1400f;
            view.Military.AerialCombatStrength = 1200f;

            for (int a = 0; a < 27; a++)
                view.Military.OwnArmies.Add(MakeOwnArmy((ulong)(25000 + a), 10 + (a % 15), 10 + (a / 15), 1 + (a % 10), unitCount: 8));

            for (int f = 0; f < 18; f++)
            {
                view.Military.VisibleForeignArmies.Add(new ArmyCompleteState
                {
                    ArmyGuid = (ulong)(90000 + f),
                    OwnerEmpireIndex = f % 2 == 0 ? 1 : 2,
                    Column = 50 + (f % 10),
                    Row = 20 + (f / 10),
                    TerritoryIndex = 14 + (f % 5),
                    CombatStrength = 340f + f * 5f,
                    HealthRatio = 1f,
                    Domain = "Land",
                    CanBeAttackedByViewer = true,
                    IsAtWarWithViewer = f % 2 == 0,
                    IsAdjacentToViewerArmy = f == 0,
                    MinDistanceToOwnArmy = f == 0 ? 1 : 4 + (f % 6),
                    CanBeAttackPreviewTarget = f == 0 ? true : null,
                    Units = Enumerable.Range(0, 4).Select(k => new UnitCompleteState { UnitGuid = (ulong)(91000 + f * 10 + k) }).ToList()
                });
            }

            var battle = new BattleCompleteState
            {
                BattleGuid = 45641UL,
                BattleType = "Siege",
                BattleState = "Siege",
                IsFinished = false,
                CurrentRound = null,
                MaximumRoundCount = 18,
                CanHumanInstantResolve = true,
                BattleTileIndex = 1234,
                BattleColumn = 34,
                BattleRow = 12,
                AttackerEmpireIndex = 0,
                DefenderEmpireIndex = 1,
                ViewerTurn = new BattleViewerTurnDto
                {
                    EmpireIndex = 0,
                    CurrentTurn = 0,
                    BattleState = "Siege",
                    ViewerRole = "Attacker",
                    OwnGroupRole = "Attacker",
                    OwnContenderVerified = true,
                    PlayerControlEnabled = true,
                    CanContinueSiegeNow = true,
                    CanAbandonSiegeNow = true
                },
                Report = new BattleReportDto
                {
                    Available = true,
                    RoundCount = -1,
                    MaximumRoundPerTurn = 18,
                    SimulationBattleState = "Siege",
                    AttackerEmpireIndex = 0,
                    DefenderEmpireIndex = 1,
                    CanHumanInstantResolve = true
                }
            };

            // 22 identical public DirectJoin=False refusals (live T356 bloat cause) + 1 DirectJoin=True +
            // 1 destination-approach candidate + 1 concealed OccupiedPosition refusal + 1 foreign row.
            for (int i = 0; i < 22; i++)
            {
                battle.Reinforcements.Add(new BattleReinforcementDto
                {
                    ArmyGuid = (ulong)(5993 + i * 10),
                    TileIndex = 100 + i,
                    EmpireIndex = 0,
                    OwnCandidate = true,
                    IsVisibleToViewer = true,
                    DistanceToBattle = 8 + i,
                    CanJoinHere = false,
                    DestinationTileIndex = -1,
                    DirectJoinFailure = new EngineFlags
                    {
                        EnumType = "BattleReinforcementFailureFlags",
                        MaskHex = "0x1000",
                        Names = new[] { "CannotJoinInnerAreaOfBattle" }
                    }
                });
            }
            battle.Reinforcements.Add(new BattleReinforcementDto
            {
                ArmyGuid = 99001UL,
                TileIndex = 1233,
                EmpireIndex = 0,
                OwnCandidate = true,
                IsVisibleToViewer = true,
                DistanceToBattle = 2,
                CanJoinHere = true,
                DestinationTileIndex = -1
            });
            battle.Reinforcements.Add(new BattleReinforcementDto
            {
                ArmyGuid = 99002UL,
                TileIndex = 1232,
                EmpireIndex = 0,
                OwnCandidate = true,
                IsVisibleToViewer = true,
                DistanceToBattle = -1,
                CanJoinHere = false,
                DestinationTileIndex = -1,
                DirectJoinFailure = new EngineFlags
                {
                    EnumType = "BattleReinforcementFailureFlags",
                    MaskHex = "0x4",
                    Names = new[] { "OccupiedPosition" }
                }
            });
            battle.Reinforcements.Add(new BattleReinforcementDto
            {
                ArmyGuid = 99003UL,
                TileIndex = 1231,
                EmpireIndex = 0,
                OwnCandidate = true,
                IsVisibleToViewer = true,
                DistanceToBattle = 3,
                CanJoinHere = false,
                DestinationTileIndex = 1235,
                CanJoinAtDestination = true,
                DirectJoinFailure = new EngineFlags
                {
                    EnumType = "BattleReinforcementFailureFlags",
                    MaskHex = "0x1000",
                    Names = new[] { "CannotJoinInnerAreaOfBattle" }
                }
            });
            battle.Reinforcements.Add(new BattleReinforcementDto
            {
                ArmyGuid = 88888UL,
                TileIndex = 1236,
                EmpireIndex = 1,
                OwnCandidate = false,
                IsVisibleToViewer = true,
                CanJoin = true
            });
            view.Military.ActiveBattles.Add(battle);

            string overview = EnginePanelInspector.InspectPanel(view, "military", null);
            Assert(overview.Length < 14000,
                $"T356 military overview with 22 reinforcement refusals must stay strictly <14,000 chars (got {overview.Length}):\n{overview}");
            Assert(overview.Contains("22 armies cannot direct-join (`CannotJoinInnerAreaOfBattle`): [5993, 6003,", StringComparison.Ordinal) &&
                   !overview.Contains("armyId=`5993`(E0", StringComparison.Ordinal) &&
                   overview.Contains("armyId=`99001`(E0,Reinforcement,marker hex dist=2,DirectJoin=True)", StringComparison.Ordinal) &&
                   overview.Contains("armyId=`99003`(E0,Reinforcement,marker hex dist=3,DirectJoin=False CannotJoinInnerAreaOfBattle,JoinAtPosition=True)", StringComparison.Ordinal) &&
                   overview.Contains("armyId=`99002`(E0,Reinforcement,DirectJoin=False)", StringComparison.Ordinal) &&
                   !overview.Contains("OccupiedPosition", StringComparison.Ordinal) &&
                   !overview.Contains("88888", StringComparison.Ordinal),
                $"Must collapse >=5 identical public refusals, keep DirectJoin=True / DestinationTileIndex>=0 / concealed refusals verbatim without leaking OccupiedPosition or foreign candidates:\n{overview}");
            Assert(overview.Contains("Siege prep (MaxRoundPerTurn=`18`)", StringComparison.Ordinal) &&
                   !overview.Contains("Rounds=`Unknown`", StringComparison.Ordinal) &&
                   CountOccurrences(overview, "CanHumanInstantResolve=`True`") == 1,
                $"Siege prep battle report must omit contradictory Rounds=Unknown and avoid duplicating CanHumanInstantResolve=True:\n{overview}");

            // Disagreement between battle header and report CanHumanInstantResolve must still surface both values.
            battle.Report.CanHumanInstantResolve = false;
            string disagree = EnginePanelInspector.InspectPanel(view, "military", null);
            Assert(disagree.Contains("CanHumanInstantResolve=`True`", StringComparison.Ordinal) &&
                   disagree.Contains("CanHumanInstantResolve=`False`", StringComparison.Ordinal),
                $"Disagreeing Battle vs Report CanHumanInstantResolve must preserve both readings:\n{disagree}");

            // <5 identical refusal candidates remain verbatim inline; pre-tactical Unstack aligns with Round=`unknown/{max}` (pre-tactical).
            battle.BattleState = "Unstack";
            battle.Report.SimulationBattleState = "Unstack";
            battle.Reinforcements = battle.Reinforcements.Take(4).ToList();
            string smallPanel = EnginePanelInspector.InspectPanel(view, "military", null);
            Assert(smallPanel.Contains("armyId=`5993`(E0,Reinforcement,marker hex dist=8,DirectJoin=False CannotJoinInnerAreaOfBattle)", StringComparison.Ordinal) &&
                   smallPanel.Contains("armyId=`6023`(E0,Reinforcement,marker hex dist=11,DirectJoin=False CannotJoinInnerAreaOfBattle)", StringComparison.Ordinal) &&
                   !smallPanel.Contains("armies cannot direct-join", StringComparison.Ordinal) &&
                   smallPanel.Contains("Round=`unknown/18` (pre-tactical)", StringComparison.Ordinal),
                $"<5 refusals must stay inline verbatim and pre-tactical Unstack must unify round text:\n{smallPanel}");

            // Non-pre-tactical active round with unknown RoundCount preserves Rounds=`Unknown`.
            battle.BattleState = "ContenderRound";
            battle.Report.SimulationBattleState = "ContenderRound";
            string contenderUnknown = EnginePanelInspector.InspectPanel(view, "military", null);
            Assert(contenderUnknown.Contains("Rounds=`Unknown`", StringComparison.Ordinal),
                $"Non-pre-tactical unknown round count must preserve Rounds=`Unknown`:\n{contenderUnknown}");
        });

        runTest("DeepR11B-2: Compact military overview uses Atk=Unpreviewed for null pairs, clarifies third-party observer battles without battle:0, and renders FoW-safe Visible Roundhouse owner/territory/role", () =>
        {
            var view = BuildBaseView();
            for (int i = 0; i < 6; i++)
                view.Military.OwnArmies.Add(MakeOwnArmy((ulong)(25100 + i), 10 + i, 10, 1));

            // 4 foreign armies covering null (unpreviewed), blocked with reason, blocked without reason, and candidate.
            view.Military.VisibleForeignArmies.AddRange(new[]
            {
                new ArmyCompleteState
                {
                    ArmyGuid = 91001UL, OwnerEmpireIndex = 1, Column = 30, Row = 10, TerritoryIndex = 12,
                    CombatStrength = 400f, HealthRatio = 1f, Domain = "Land",
                    CanBeAttackedByViewer = true, IsAtWarWithViewer = true, IsAdjacentToViewerArmy = false,
                    MinDistanceToOwnArmy = 4, CanBeAttackPreviewTarget = null,
                    Units = new List<UnitCompleteState> { new() { UnitGuid = 91101UL } }
                },
                new ArmyCompleteState
                {
                    ArmyGuid = 91002UL, OwnerEmpireIndex = 1, Column = 31, Row = 10, TerritoryIndex = 12,
                    CombatStrength = 400f, HealthRatio = 1f, Domain = "Land",
                    CanBeAttackedByViewer = true, IsAtWarWithViewer = true, IsAdjacentToViewerArmy = false,
                    MinDistanceToOwnArmy = 5, CanBeAttackPreviewTarget = false, AttackPreviewUnavailableReason = "NotAdjacent",
                    Units = new List<UnitCompleteState> { new() { UnitGuid = 91102UL } }
                },
                new ArmyCompleteState
                {
                    ArmyGuid = 91003UL, OwnerEmpireIndex = 1, Column = 32, Row = 10, TerritoryIndex = 12,
                    CombatStrength = 400f, HealthRatio = 1f, Domain = "Land",
                    CanBeAttackedByViewer = true, IsAtWarWithViewer = true, IsAdjacentToViewerArmy = true,
                    MinDistanceToOwnArmy = 1, CanBeAttackPreviewTarget = true,
                    Units = new List<UnitCompleteState> { new() { UnitGuid = 91103UL } }
                },
                new ArmyCompleteState
                {
                    ArmyGuid = 91004UL, OwnerEmpireIndex = 1, Column = 33, Row = 10, TerritoryIndex = 12,
                    CombatStrength = 400f, HealthRatio = 1f, Domain = "Land",
                    CanBeAttackedByViewer = false, IsAtWarWithViewer = false, IsAdjacentToViewerArmy = false,
                    MinDistanceToOwnArmy = 6, CanBeAttackPreviewTarget = false, AttackPreviewUnavailableReason = "",
                    Units = new List<UnitCompleteState> { new() { UnitGuid = 91104UL } }
                }
            });

            // Third-party observer battle pin on live-visible tile (34,12) = 1234.
            view.Map.HexTilesIncluded = true;
            view.Map.ExploredHexTiles.Add(new HexTileCompleteState { TileIndex = 1234, Column = 34, Row = 12, TerritoryIndex = 12, VisibilityState = "LiveVisible" });
            view.Military.ActiveBattles.Add(new BattleCompleteState
            {
                BattleGuid = 0UL,
                ViewerBattleSlot = 0,
                ArenaSize = -1,
                BattleState = "ContenderRound",
                BattleTileIndex = 1234,
                BattleColumn = 34,
                BattleRow = 12,
                IsFinished = false
            });

            // Visible Roundhouses: known E2 (36,5)=536, own E0 (10,4)=410, unclaimed (12,4)=412, unmet E3 (14,4)=414, fogged (16,4)=416.
            var rhSpecs = new[]
            {
                (Tile: 536, Col: 36, Row: 5, Terr: 12, Owner: (int?)2, Vis: "LiveVisible"),
                (Tile: 410, Col: 10, Row: 4, Terr: 13, Owner: (int?)0, Vis: "LiveVisible"),
                (Tile: 412, Col: 12, Row: 4, Terr: 14, Owner: (int?)-1, Vis: "LiveVisible"),
                (Tile: 414, Col: 14, Row: 4, Terr: 15, Owner: (int?)3, Vis: "LiveVisible"),
                (Tile: 416, Col: 16, Row: 4, Terr: 16, Owner: (int?)1, Vis: "ExploredFogged")
            };
            foreach (var rh in rhSpecs)
            {
                view.Map.ExploredHexTiles.Add(new HexTileCompleteState
                {
                    TileIndex = rh.Tile, Column = rh.Col, Row = rh.Row, TerritoryIndex = rh.Terr, VisibilityState = rh.Vis
                });
                view.Map.ExploredTerritories.Add(new TerritoryCompleteState
                {
                    TerritoryIndex = rh.Terr, OwnerEmpireIndex = rh.Owner, RoundHouseIndex = 0
                });
                view.Military.VisibleStrikeSites.Add(new VisibleStrikeSite { Kind = "Roundhouse", TileIndex = rh.Tile });
            }

            string compactPanel = EnginePanelInspector.InspectPanel(view, "military", null);
            Assert(compactPanel.Contains("targetId=91001", StringComparison.Ordinal) &&
                   compactPanel.Contains("Atk=Unpreviewed(CanAtk=True,AtWar,Adj=False,d=4)", StringComparison.Ordinal) &&
                   compactPanel.Contains("Atk=BLOCKED(NotAdjacent,CanAtk=True,AtWar,Adj=False,d=5)", StringComparison.Ordinal) &&
                   compactPanel.Contains("Atk=CANDIDATE(CanAtk=True,AtWar,Adj=True,d=1)", StringComparison.Ordinal) &&
                   compactPanel.Contains("Atk=UNKNOWN(CanAtk=False,Adj=False,d=6)", StringComparison.Ordinal),
                $"Compact foreign preflight must distinguish Unpreviewed vs BLOCKED vs CANDIDATE vs UNKNOWN:\n{compactPanel}");

            Assert(compactPanel.Contains("Visible battle slot 0, ContenderRound, visible endpoint (34,12) — observer-only third-party battle; no battle:<id> tactical panel.", StringComparison.Ordinal) &&
                   !compactPanel.Contains("battle:0", StringComparison.Ordinal) &&
                   !compactPanel.Contains("battleId=0", StringComparison.Ordinal) &&
                   !compactPanel.Contains("ViewerBattleSlot", StringComparison.Ordinal),
                $"Observer third-party battle must clarify no battle:<id> tactical panel without emitting battle:0:\n{compactPanel}");

            Assert(compactPanel.Contains("- Visible Roundhouse (36,5) Terr#12 (Owner=E2; Trade Node — bombard/ransack disrupts trade routes)", StringComparison.Ordinal) &&
                   compactPanel.Contains("- Visible Roundhouse (10,4) Terr#13 (Owner=E0 (YOU); Trade Node — bombard/ransack disrupts trade routes)", StringComparison.Ordinal) &&
                   compactPanel.Contains("- Visible Roundhouse (12,4) Terr#14 (Unclaimed; Trade Node — bombard/ransack disrupts trade routes)", StringComparison.Ordinal) &&
                   compactPanel.Contains("- Visible Roundhouse (14,4) Terr#15 (Owner=Unknown; Trade Node — bombard/ransack disrupts trade routes)", StringComparison.Ordinal) &&
                   !compactPanel.Contains("Owner=E3", StringComparison.Ordinal) &&
                   !compactPanel.Contains("(16,4)", StringComparison.Ordinal),
                $"Visible Roundhouse must surface FoW-safe territory, owner, and Trade Node role without leaking unmet or fogged tiles:\n{compactPanel}");

            // Non-compact military overview (<6 own armies) preserves V065RenderFacts Atk=UNKNOWN parity.
            view.Military.OwnArmies = view.Military.OwnArmies.Take(1).ToList();
            view.Military.VisibleForeignArmies = view.Military.VisibleForeignArmies.Take(1).ToList();
            string nonCompact = EnginePanelInspector.InspectPanel(view, "military", null);
            Assert(nonCompact.Contains("Atk=UNKNOWN(", StringComparison.Ordinal),
                $"Non-compact military panel must keep V065RenderFacts Atk=UNKNOWN parity:\n{nonCompact}");
        });

        runTest("DeepR11B-3: Economy panel emits OwnManufactory=False/unknown instead of contradictory bare Wondrous=False when another empire owns the manufactory", () =>
        {
            var view = BuildBaseView();
            view.Economy.Resources = new List<EmpireResourceStateDto>
            {
                new()
                {
                    Name = "Luxury11", MapResourceName = "Resource11", LocalizedName = "Salt",
                    IsStrategic = false, HasAppeared = true, IsDiscovered = true, HaveGodAccess = false,
                    IsWondrous = false, WondrousOwnerEmpireIndex = 2,
                    WondrousDefinitionName = "Extension_Wondrous_Resource11",
                    IsResourceUnlocked = true, TotalAccessCount = 2f
                },
                new()
                {
                    Name = "Luxury16", MapResourceName = "Resource16", LocalizedName = "Dye",
                    IsStrategic = false, HasAppeared = true, IsDiscovered = true, HaveGodAccess = false,
                    IsWondrous = null, WondrousOwnerEmpireIndex = 2,
                    WondrousDefinitionName = "Extension_Wondrous_Resource16",
                    IsResourceUnlocked = true, TotalAccessCount = 1f
                },
                new()
                {
                    Name = "Luxury25", MapResourceName = "Resource25", LocalizedName = "Gemstone",
                    IsStrategic = false, HasAppeared = true, IsDiscovered = true, HaveGodAccess = false,
                    IsWondrous = true, WondrousOwnerEmpireIndex = 0,
                    WondrousDefinitionName = "Extension_Wondrous_Resource25",
                    IsResourceUnlocked = true, TotalAccessCount = 4f
                },
                new()
                {
                    Name = "Luxury13", MapResourceName = "Resource13", LocalizedName = "Coffee",
                    IsStrategic = false, HasAppeared = true, IsDiscovered = true, HaveGodAccess = false,
                    IsWondrous = false, WondrousOwnerEmpireIndex = -1,
                    WondrousDefinitionName = "Extension_Wondrous_Resource13",
                    IsResourceUnlocked = true, TotalAccessCount = 1f
                }
            };

            string panel = EnginePanelInspector.InspectPanel(view, "economy", null);
            string[] lines = panel.Split('\n');
            string saltLine = lines.Single(l => l.Contains("ResourceId=`Luxury11`", StringComparison.Ordinal));
            string dyeLine = lines.Single(l => l.Contains("ResourceId=`Luxury16`", StringComparison.Ordinal));
            string gemLine = lines.Single(l => l.Contains("ResourceId=`Luxury25`", StringComparison.Ordinal));
            string coffeeLine = lines.Single(l => l.Contains("ResourceId=`Luxury13`", StringComparison.Ordinal));

            Assert(saltLine.Contains("WondrousManufactory=`Owned by E2`", StringComparison.Ordinal) &&
                   saltLine.Contains("OwnManufactory=False", StringComparison.Ordinal) &&
                   !saltLine.Contains("Wondrous=False", StringComparison.Ordinal),
                $"Foreign-owned manufactory must emit OwnManufactory=False instead of contradictory Wondrous=False:\n{saltLine}");
            Assert(dyeLine.Contains("WondrousManufactory=`Owned by E2`", StringComparison.Ordinal) &&
                   dyeLine.Contains("OwnManufactory=unknown", StringComparison.Ordinal) &&
                   !dyeLine.Contains("Wondrous=unknown", StringComparison.Ordinal),
                $"Foreign-owned manufactory with null IsWondrous must emit OwnManufactory=unknown:\n{dyeLine}");
            Assert(gemLine.Contains("WondrousManufactory=`OWNED BY YOU`", StringComparison.Ordinal) &&
                   gemLine.Contains("| Wondrous, ResourceUnlocked=True", StringComparison.Ordinal),
                $"Self-owned wondrous manufactory must preserve Wondrous marker:\n{gemLine}");
            Assert(coffeeLine.Contains("Wondrous=False", StringComparison.Ordinal),
                $"Unowned luxury must preserve Wondrous=False:\n{coffeeLine}");
        });

        runTest("DeepR11B-4: Depleted stealth Commando armies (0/20) surface with TurnsToReplenish in military/late_war, military/stealth_intel, and military/operations with strict seat isolation", () =>
        {
            var view = BuildBaseView();

            var commandos = new ArmyCompleteState
            {
                ArmyGuid = 33412UL,
                OwnerEmpireIndex = 0,
                Column = 24,
                Row = 14,
                TileIndex = 1424,
                TerritoryIndex = 7,
                MovementSpeed = 8f,
                CombatStrength = 130f,
                HealthRatio = 1f,
                StealthValue = 0f,
                StealthMax = 20f,
                IsLocked = false,
                OwnCondition = new OwnArmyConditionDto
                {
                    IsLockedByBattle = false,
                    StealthRegen = 5f,
                    TurnsToReplenishStealth = 4,
                    StealthRegenFailures = "None"
                },
                Units = new List<UnitCompleteState>
                {
                    new()
                    {
                        UnitGuid = 334121UL,
                        DefinitionName = "LandUnit_Era6_Common_Commandos",
                        LocalizedName = "Commandos",
                        CombatStrength = 65f,
                        HealthRatio = 1f,
                        MovementRatio = 1f,
                        LandSpeed = 8f,
                        AttackRange = 4f,
                        OwnAbilityTags = new List<string> { "Stealth" },
                        OwnCondition = new OwnUnitConditionDto
                        {
                            StealthValue = 0f,
                            StealthMax = 20f,
                            StealthRegen = 5f,
                            HasPlacedDecoyThisTurn = false
                        }
                    }
                }
            };
            // Second depleted stealth army with native TurnsToReplenish=0 and absent from OwnArmyStealthDetails.
            var zeroReplenish = new ArmyCompleteState
            {
                ArmyGuid = 33413UL,
                OwnerEmpireIndex = 0,
                Column = 26,
                Row = 14,
                TileIndex = 1426,
                TerritoryIndex = 7,
                MovementSpeed = 8f,
                CombatStrength = 130f,
                HealthRatio = 1f,
                StealthValue = 0f,
                StealthMax = 20f,
                IsLocked = true,
                OwnCondition = new OwnArmyConditionDto
                {
                    IsLockedByBattle = true,
                    StealthRegen = 0f,
                    TurnsToReplenishStealth = 0,
                    StealthRegenFailures = "UnderDetection"
                },
                Units = new List<UnitCompleteState>
                {
                    new()
                    {
                        UnitGuid = 334131UL,
                        DefinitionName = "LandUnit_Era6_Common_Commandos",
                        LocalizedName = "Commandos",
                        CombatStrength = 65f,
                        HealthRatio = 1f,
                        MovementRatio = 1f,
                        LandSpeed = 8f,
                        AttackRange = 4f,
                        OwnAbilityTags = new List<string> { "Stealth" },
                        OwnCondition = new OwnUnitConditionDto
                        {
                            StealthValue = 0f,
                            StealthMax = 20f,
                            StealthRegen = 0f,
                            HasPlacedDecoyThisTurn = false
                        }
                    }
                }
            };
            // Full-stealth army (20/20, null TurnsToReplenish) stays baseline in late_war/stealth_intel.
            var fullStealth = new ArmyCompleteState
            {
                ArmyGuid = 33414UL,
                OwnerEmpireIndex = 0,
                Column = 28,
                Row = 14,
                TileIndex = 1428,
                TerritoryIndex = 7,
                MovementSpeed = 8f,
                CombatStrength = 130f,
                HealthRatio = 1f,
                StealthValue = 20f,
                StealthMax = 20f,
                IsLocked = false,
                OwnCondition = new OwnArmyConditionDto { StealthRegen = 5f, TurnsToReplenishStealth = null },
                Units = new List<UnitCompleteState>
                {
                    new()
                    {
                        UnitGuid = 334141UL,
                        DefinitionName = "LandUnit_Era6_Common_Commandos",
                        LocalizedName = "Commandos",
                        CombatStrength = 65f,
                        HealthRatio = 1f,
                        MovementRatio = 1f,
                        LandSpeed = 8f,
                        AttackRange = 4f,
                        OwnAbilityTags = new List<string> { "Stealth" },
                        OwnCondition = new OwnUnitConditionDto { StealthValue = 20f, StealthMax = 20f, StealthRegen = 5f, HasPlacedDecoyThisTurn = false }
                    }
                }
            };
            // Spoofed foreign army in OwnArmies must NEVER cross-reference or leak.
            var spoofForeign = new ArmyCompleteState
            {
                ArmyGuid = 99412UL,
                OwnerEmpireIndex = 2,
                Column = 40,
                Row = 20,
                TileIndex = 2040,
                TerritoryIndex = 19,
                StealthValue = 0f,
                StealthMax = 20f,
                OwnCondition = new OwnArmyConditionDto { TurnsToReplenishStealth = 9 },
                Units = new List<UnitCompleteState>
                {
                    new()
                    {
                        UnitGuid = 994121UL,
                        DefinitionName = "SecretForeignCommando",
                        OwnAbilityTags = new List<string> { "Stealth" },
                        OwnCondition = new OwnUnitConditionDto { StealthValue = 0f, StealthMax = 20f, StealthRegen = 5f }
                    }
                }
            };

            view.Military.OwnArmies.AddRange(new[] { commandos, zeroReplenish, fullStealth, spoofForeign });

            var stealthDetails = new List<ArmyStealthDetailDto>
            {
                new() { ArmyGuid = 33412UL, UncoveredCauseFlags = "None", IsWatchingCity = false, IsDecoy = false, },
                new() { ArmyGuid = 33414UL, UncoveredCauseFlags = "None", IsWatchingCity = false, IsDecoy = false, }
            };
            for (int i = 1; i <= 5; i++)
            {
                stealthDetails.Add(new ArmyStealthDetailDto
                {
                    ArmyGuid = (ulong)(7200 + i),
                    UncoveredCauseFlags = "NoUnitsCanBeStealth",
                    IsWatchingCity = false,
                    IsDecoy = false,

                });
            }

            view.LateWarTelemetry = new LateWarTelemetryDto
            {
                ViewerEmpireIndex = 0,
                Turn = 366,
                SandboxFrame = 3660,
                OwnArmyStealthDetails = stealthDetails
            };

            var lateWar = LiveLateTelemetryPanel.ReadLateTelemetry(view, "military", "late_war", null);
            Assert(lateWar.Succeeded &&
                   lateWar.Feedback.Contains("armyId=33412", StringComparison.Ordinal) &&
                   lateWar.Feedback.Contains("Stealth=0/20, TurnsToReplenish=4t", StringComparison.Ordinal) &&
                   lateWar.Feedback.Contains("armyId=33413", StringComparison.Ordinal) &&
                   lateWar.Feedback.Contains("Stealth=0/20, TurnsToReplenish=0t", StringComparison.Ordinal) &&
                   lateWar.Feedback.Contains("6 armies without highlighted activity", StringComparison.Ordinal) &&
                   !lateWar.Feedback.Contains("armyId=33414", StringComparison.Ordinal) &&
                   !lateWar.Feedback.Contains("99412", StringComparison.Ordinal),
                $"military/late_war must surface depleted stealth Commandos with TurnsToReplenish while folding full-stealth & isolating foreign armies:\n{lateWar.Feedback}");

            var stealthIntel = LiveLateTelemetryPanel.ReadLateTelemetry(view, "military", "stealth_intel", null);
            Assert(stealthIntel.Succeeded &&
                   stealthIntel.Feedback.Contains("armyId=33412", StringComparison.Ordinal) &&
                   stealthIntel.Feedback.Contains("Stealth=0/20, TurnsToReplenish=4t", StringComparison.Ordinal) &&
                   stealthIntel.Feedback.Contains("armyId=33413", StringComparison.Ordinal) &&
                   stealthIntel.Feedback.Contains("Stealth=0/20, TurnsToReplenish=0t", StringComparison.Ordinal) &&
                   !stealthIntel.Feedback.Contains("99412", StringComparison.Ordinal),
                $"military/stealth_intel must surface depleted stealth Commandos with TurnsToReplenish and strict seat isolation:\n{stealthIntel.Feedback}");

            string opsPanel = EnginePanelInspector.InspectPanel(view, "military", "operations");
            Assert(opsPanel.Contains("armyId=33412", StringComparison.Ordinal) &&
                   opsPanel.Contains("Stealth=0/20, Regen=5, TurnsToReplenish=4t, PlacedDecoy=False", StringComparison.Ordinal) &&
                   opsPanel.Contains("armyId=33413", StringComparison.Ordinal) &&
                   opsPanel.Contains("Stealth=0/20, Regen=0, TurnsToReplenish=0t, PlacedDecoy=False", StringComparison.Ordinal) &&
                   opsPanel.Contains("Stealth=20/20, Regen=5, PlacedDecoy=False", StringComparison.Ordinal) &&
                   !opsPanel.Contains("99412", StringComparison.Ordinal) &&
                   !opsPanel.Contains("SecretForeignCommando", StringComparison.Ordinal),
                $"FieldOperationsPanel must render TurnsToReplenish={{t}}t when present (incl. native 0t), omit when null, and enforce seat isolation:\n{opsPanel}");
        });

        runTest("DeepR11B-5: military/patrols groups repeated fighters across 24 territories (>50% bloat cut), surfaces up to 8 FoW-safe uncovered own/contested territories, and late_war compacts cleanly", () =>
        {
            var view = BuildBaseView();
            view.Military.OwnSquadrons.Add(new SquadronCompleteState
            {
                SquadronGuid = 7700UL,
                OwnerEmpireIndex = 0,
                Column = 18,
                Row = 9,
                OwnAirfieldDistrictGuid = 9901UL,
                Units = new List<UnitCompleteState>
                {
                    new() { UnitGuid = 44583UL, DefinitionName = "AirUnit_Era6_JetFighter", LocalizedName = "Jet Fighter" },
                    new() { UnitGuid = 44584UL, DefinitionName = "AirUnit_Era6_JetFighter", LocalizedName = "Jet Fighter" },
                    new() { UnitGuid = 44585UL, DefinitionName = "AirUnit_Era6_JetFighter", LocalizedName = "Jet Fighter" },
                    new() { UnitGuid = 44586UL, DefinitionName = "AirUnit_Era6_JetFighter", LocalizedName = "Jet Fighter" }
                }
            });
            view.Military.OwnSquadrons.Add(new SquadronCompleteState
            {
                SquadronGuid = 7701UL,
                OwnerEmpireIndex = 0,
                Column = 22,
                Row = 11,
                OwnCarrierArmyGuid = 5502UL,
                Units = new List<UnitCompleteState>
                {
                    new() { UnitGuid = 44591UL, DefinitionName = "AirUnit_Era6_Fighter", LocalizedName = "Fighter" },
                    new() { UnitGuid = 44592UL, DefinitionName = "AirUnit_Era6_Fighter", LocalizedName = "Fighter" }
                }
            });
            // Foreign squadron must NEVER resolve for viewer seat 0.
            view.Military.OwnSquadrons.Add(new SquadronCompleteState
            {
                SquadronGuid = 8800UL,
                OwnerEmpireIndex = 2,
                Column = 40,
                Row = 20,
                Units = new List<UnitCompleteState>
                {
                    new() { UnitGuid = 99999UL, DefinitionName = "SecretForeignPlane", LocalizedName = "Secret Foreign" }
                }
            });

            // 24 territory air patrols: Terr#1..10 repeat the same 4 Jet Fighters; Terr#11..18 repeat 2 Fighters;
            // Terr#19..21 have visible foreign patrols only; Terr#22..24 have FoW-unknown foreign counts.
            var patrols = new List<TerritoryAirPatrolDto>(24);
            for (int t = 1; t <= 10; t++)
            {
                patrols.Add(new TerritoryAirPatrolDto
                {
                    TerritoryIndex = t,
                    PatrollingUnitCount = 4,
                    OwnPatrollingUnitGuids = new List<ulong> { 44583UL, 44584UL, 44585UL, 44586UL },
                    ForeignPatrollingUnitCount = 0
                });
            }
            for (int t = 11; t <= 18; t++)
            {
                patrols.Add(new TerritoryAirPatrolDto
                {
                    TerritoryIndex = t,
                    PatrollingUnitCount = 2,
                    OwnPatrollingUnitGuids = new List<ulong> { 44591UL, 44592UL },
                    ForeignPatrollingUnitCount = 0
                });
            }
            for (int t = 19; t <= 21; t++)
            {
                patrols.Add(new TerritoryAirPatrolDto
                {
                    TerritoryIndex = t,
                    PatrollingUnitCount = t - 18,
                    OwnPatrollingUnitGuids = new List<ulong>(),
                    ForeignPatrollingUnitCount = t - 18
                });
            }
            for (int t = 22; t <= 24; t++)
            {
                patrols.Add(new TerritoryAirPatrolDto
                {
                    TerritoryIndex = t,
                    PatrollingUnitCount = null,
                    OwnPatrollingUnitGuids = new List<ulong>(),
                    ForeignPatrollingUnitCount = null
                });
            }

            // Explored territories: 6 uncovered own (Terr#30..35, with Terr#30 under hostile army attack!),
            // 5 uncovered contested non-own (Terr#19..21 foreign CAP, Terr#40 own army, Terr#41 visible at-war enemy),
            // plus 2 uncontested foreign (Terr#50 E2, Terr#51 unmet E3) and 1 Ocean (Terr#52) that must stay excluded.
            view.Map.ExploredTerritories.Add(new TerritoryCompleteState { TerritoryIndex = 1, OwnerEmpireIndex = 0, SettlementName = "CoveredCity" });
            for (int t = 30; t <= 35; t++)
                view.Map.ExploredTerritories.Add(new TerritoryCompleteState { TerritoryIndex = t, OwnerEmpireIndex = 0, SettlementName = t == 30 ? "Capital" : $"Outpost{t}" });
            for (int t = 19; t <= 21; t++)
                view.Map.ExploredTerritories.Add(new TerritoryCompleteState { TerritoryIndex = t, OwnerEmpireIndex = 1 });
            view.Map.ExploredTerritories.Add(new TerritoryCompleteState { TerritoryIndex = 40, OwnerEmpireIndex = 1 });
            view.Map.ExploredTerritories.Add(new TerritoryCompleteState { TerritoryIndex = 41, OwnerEmpireIndex = 1 });
            view.Map.ExploredTerritories.Add(new TerritoryCompleteState { TerritoryIndex = 50, OwnerEmpireIndex = 2 });
            view.Map.ExploredTerritories.Add(new TerritoryCompleteState { TerritoryIndex = 51, OwnerEmpireIndex = 3 });
            view.Map.ExploredTerritories.Add(new TerritoryCompleteState { TerritoryIndex = 52, OwnerEmpireIndex = -1, IsOcean = true });

            view.Military.OwnArmies.Add(MakeOwnArmy(25501UL, 15, 15, 40));
            view.Military.VisibleForeignArmies.Add(new ArmyCompleteState
            {
                ArmyGuid = 92001UL, OwnerEmpireIndex = 1, Column = 20, Row = 20, TerritoryIndex = 30, IsAtWarWithViewer = true
            });
            view.Military.VisibleForeignArmies.Add(new ArmyCompleteState
            {
                ArmyGuid = 92002UL, OwnerEmpireIndex = 1, Column = 22, Row = 20, TerritoryIndex = 41, IsAtWarWithViewer = true
            });
            view.Military.VisibleForeignArmies.Add(new ArmyCompleteState
            {
                ArmyGuid = 92003UL, OwnerEmpireIndex = 2, Column = 25, Row = 20, TerritoryIndex = 50, IsAtWarWithViewer = false
            });

            view.LateWarTelemetry = new LateWarTelemetryDto
            {
                ViewerEmpireIndex = 0,
                Turn = 366,
                SandboxFrame = 3660,
                OwnAirInfrastructure = new OwnAirInfrastructureDto { AirFieldsInProgressCount = 0 },
                TerritoryAirPatrols = patrols
            };

            var patrolPanel = LiveLateTelemetryPanel.ReadLateTelemetry(view, "military", "patrols", null);
            Assert(patrolPanel.Succeeded && patrolPanel.Feedback.Length < 2500,
                $"Grouped 24-territory T366 military/patrols must stay crisp (<2,500 chars vs ~6KB ungrouped; got {patrolPanel.Feedback.Length}):\n{patrolPanel.Feedback}");
            Assert(patrolPanel.Feedback.Contains("4x Jet Fighter (`AirUnit_Era6_JetFighter`) [squadronId=7700 @ (18,9), airfieldId=9901] (unitIds: 44583, 44584, 44585, 44586) -> 10 terrs: Terr#[1, 2, 3, 4, 5, 6, 7, 8, 9, 10]", StringComparison.Ordinal) &&
                   patrolPanel.Feedback.Contains("2x Fighter (`AirUnit_Era6_Fighter`) [squadronId=7701 @ (22,11), carrier armyId=5502] (unitIds: 44591, 44592) -> 8 terrs: Terr#[11, 12, 13, 14, 15, 16, 17, 18]", StringComparison.Ordinal) &&
                   patrolPanel.Feedback.Contains("Visible Foreign Patrols**: Terr#19(Foreign=1, Total=1), Terr#20(Foreign=2, Total=2), Terr#21(Foreign=3, Total=3)", StringComparison.Ordinal) &&
                   patrolPanel.Feedback.Contains("Foreign Patrol Count Unknown (FoW)**: Terr#[22, 23, 24]", StringComparison.Ordinal) &&
                   !patrolPanel.Feedback.Contains("SecretForeignPlane", StringComparison.Ordinal),
                $"Grouped military/patrols must deduplicate squadron units, preserve all unitIds/Terr#, preserve visible & FoW-unknown foreign counts, and isolate foreign squadrons:\n{patrolPanel.Feedback}");
            Assert(patrolPanel.Feedback.Contains("Uncovered Own/Contested Territories (0 own CAP)**: Terr#30 (Own: Capital, HostileArmy)", StringComparison.Ordinal) &&
                   patrolPanel.Feedback.Contains("Terr#40", StringComparison.Ordinal) &&
                   !patrolPanel.Feedback.Contains("(+3 more)", StringComparison.Ordinal) &&
                   !patrolPanel.Feedback.Contains("Terr#50", StringComparison.Ordinal) &&
                   !patrolPanel.Feedback.Contains("Terr#51", StringComparison.Ordinal) &&
                   !patrolPanel.Feedback.Contains("Terr#52", StringComparison.Ordinal) &&
                   !patrolPanel.Feedback.Contains("CoveredCity", StringComparison.Ordinal),
                $"Uncovered list must prioritize own contested territory, display all 11 uncovered territories without +3 more (cap raised to 24 in R12D), and exclude covered/uncontested-foreign/ocean territories:\n{patrolPanel.Feedback}");

            // Default military/late_war must still compact the grouped patrols block cleanly with zero orphan child lines.
            var lateWar = LiveLateTelemetryPanel.ReadLateTelemetry(view, "military", "late_war", null);
            Assert(lateWar.Succeeded &&
                   lateWar.Feedback.Contains("24 territories covered", StringComparison.Ordinal) &&
                   lateWar.Feedback.Contains("targetId=\"patrols\"", StringComparison.Ordinal) &&
                   !lateWar.Feedback.Contains("**Own CAP**", StringComparison.Ordinal) &&
                   !lateWar.Feedback.Contains("**Coverage Summary**", StringComparison.Ordinal) &&
                   !lateWar.Feedback.Contains("Uncovered Own/Contested", StringComparison.Ordinal),
                $"Default military/late_war must compact grouped air patrols without leaving orphan child bullets:\n{lateWar.Feedback}");
        });

        runTest("DeepR11B-6: Round 11B owned files stay strictly <= 980 lines with zero LocalEmpire references", () =>
        {
            string root = FindRepoRoot();
            string[] ownedFiles =
            {
                "src/HumankindArena.CliHost/Panels/MilitaryAndDiplomacyPanels.cs",
                "src/HumankindArena.CliHost/Panels/MilitaryAndDiplomacyPanels.Squadron.cs",
                "src/HumankindArena.CliHost/Panels/V065FollowupRenderFacts.cs",
                "src/HumankindArena.CliHost/Panels/LateWarTelemetryPanels.cs",
                "src/HumankindArena.CliHost/Panels/LateWarTelemetryPanels.Compact.cs",
                "src/HumankindArena.CliHost/Panels/FieldOperationsPanel.cs",
                "src/HumankindArena.Orchestrator/Tests/DeepRound11BMilitaryBloatPatrolsStealthAndRoundhouseTests.cs"
            };
            foreach (string relPath in ownedFiles)
            {
                string fullPath = Path.Combine(root, relPath.Replace('/', Path.DirectorySeparatorChar));
                Assert(File.Exists(fullPath), $"Round 11B owned file missing: {relPath}");
                string[] lines = File.ReadAllLines(fullPath);
                Assert(lines.Length > 0 && lines.Length <= 980,
                    $"Round 11B owned file {relPath} has {lines.Length} lines (limit <= 980).");
                if (!relPath.EndsWith("Tests.cs", StringComparison.Ordinal))
                {
                    string raw = string.Join("\n", lines);
                    Assert(!raw.Contains("LocalEmpire", StringComparison.OrdinalIgnoreCase),
                        $"Round 11B panel file {relPath} must contain zero LocalEmpire references.");
                }
            }
        });
    }
}
