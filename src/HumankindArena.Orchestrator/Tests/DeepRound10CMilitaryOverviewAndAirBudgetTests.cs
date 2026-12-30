using System.Text.RegularExpressions;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;

public static class DeepRound10CMilitaryOverviewAndAirBudgetTests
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

    private static EmpireCompleteHumanView BuildT356BaseView() => new()
    {
        Meta = new TurnMetaAndVictoryState
        {
            BridgeVersion = "0.6.17",
            GameId = "game-r10c",
            LoadId = "load-r10c",
            SandboxFrame = 3560,
            Turn = 356,
            WorldWidth = 100,
            WorldHeight = 50,
            WorldWrap = true,
            EmpireIndex = 0,
            EmpireName = "Turks",
            IsAlive = true,
            OwnFame = 18500,
            FameLeaderboardEnabled = true,
            OwnFameRank = 1,
            KnownFameStandings = new List<FameStandingDto>
            {
                new() { EmpireIndex = 0, EmpireName = "Turks", IsSelf = true, IsAlive = true },
                new() { EmpireIndex = 1, EmpireName = "Japanese", IsSelf = false, IsAlive = true },
                new() { EmpireIndex = 2, EmpireName = "Egyptians", IsSelf = false, IsAlive = true }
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
            ResearchNet = 3200f,
            Resources = new List<EmpireResourceStateDto>
            {
                new() { Name = "Strategic05", MapResourceName = "Resource_Oil", LocalizedName = "Oil", HasAppeared = true, IsDiscovered = true, IsStrategic = true, TotalAccessCount = 29f },
                new() { Name = "Strategic06", MapResourceName = "Resource_Aluminium", LocalizedName = "Aluminium", HasAppeared = true, IsDiscovered = true, IsStrategic = true, TotalAccessCount = 16f },
                new() { Name = "Strategic07", MapResourceName = "Resource_Uranium", LocalizedName = "Uranium", HasAppeared = true, IsDiscovered = true, IsStrategic = true, TotalAccessCount = 12f }
            }
        }
    };

    private static UnitCompleteState MakePlane(ulong id, string def, string loc, float hp = 1f, bool patrolling = false) => new()
    {
        UnitGuid = id,
        DefinitionName = def,
        LocalizedName = loc,
        HealthRatio = hp,
        MovementRatio = 1f,
        MovementRatioExact = 1m,
        CombatStrength = 77f,
        CombatStrengthExact = 77m,
        AntiAirCombatStrength = 77f,
        AntiAirCombatStrengthExact = 77m,
        AttackRange = 20f,
        VisionRange = 10f,
        Upkeep = 15f,
        UpkeepExact = 15m,
        VeterancyLevel = 0f,
        Experience = 0f,
        IsPatrolling = patrolling,
        OwnAbilityTags = new List<string> { "AirStrike", "Interceptor" },
        Operations = new UnitOperationsDto { FlightState = patrolling ? "Patrolling" : "Idle", StrikeRadius = 2f, BombardPerTurn = 1f, HealthRegen = 0.1f }
    };

    public static void Run(Action<string, Action> runTest)
    {
        runTest("DeepR10C-1: 27-army + 6-squadron + 20-foreign-army + active-battle + active-siege T356 military overview stays strictly <15,000 chars, hoists Active Battles & Active Sieges above Own Armies, and omits idle defaults while preserving non-default & null flags", () =>
        {
            var view = BuildT356BaseView();
            view.Military.TotalCombatStrength = 14800f;
            view.Military.ArmyMaximumSize = 8f;
            view.Military.GroundCombatStrength = 12200f;
            view.Military.NavalCombatStrength = 1400f;
            view.Military.AerialCombatStrength = 1200f;
            view.Military.OwnBestNavalTransportDefinitionName = "NavalUnit_Era6_Common_TransportShip";

            ulong nextUnitId = 26000UL;
            for (int a = 0; a < 27; a++)
            {
                bool lockedByBattle = a < 6;
                bool hasDamaged = a % 5 == 0;
                bool readyUpgrade = a is 6 or 7;
                bool posBlockedUpgrade = a is >= 8 and < 14;
                bool autoExploreArmy = a == 15;
                bool sleepingGoToArmy = a == 16;
                bool unknownReadinessArmy = a == 17;

                var units = new List<UnitCompleteState>(8);
                void AddUnits(int count, string def, string loc, bool hasUpgrade, float str, int damageFirst = 0)
                {
                    for (int k = 0; k < count; k++)
                    {
                        bool dmg = k < damageFirst;
                        units.Add(new UnitCompleteState
                        {
                            UnitGuid = nextUnitId++,
                            DefinitionName = def,
                            LocalizedName = loc,
                            CombatStrength = str,
                            CombatStrengthExact = (decimal)str,
                            HealthRatio = dmg ? 0.65f : 1f,
                            MovementRatio = 1f,
                            MovementRatioExact = 1m,
                            LandSpeed = 8f,
                            NavalSpeed = 6f,
                            VeterancyLevel = 2f,
                            Upkeep = 15f,
                            UpkeepExact = 15m,
                            HasUpgrade = hasUpgrade,
                            UpgradeDefinitionName = hasUpgrade ? "LandUnit_Era6_Common_MainBattleTanks" : null,
                            CanUpgradeNow = hasUpgrade && readyUpgrade,
                            UpgradeCost = hasUpgrade ? 1200f : 0f,
                            UpgradeCostExact = hasUpgrade ? 1200m : null,
                            UpgradeResourcesMet = hasUpgrade ? true : null,
                            UpgradeFailureFlags = !hasUpgrade ? "NoUpgradeAvailable"
                                : (lockedByBattle ? "ArmyLockedByBattle"
                                    : (posBlockedUpgrade ? "UpgradeUnavailableAtPosition" : string.Empty)),
                            HasUpgradeRightHere = posBlockedUpgrade ? false : true,
                            CanHealNow = dmg ? false : null,
                            HealCost = dmg ? 150f : 0f,
                            HealCostExact = dmg ? 150m : null,
                            HealCostKnown = dmg ? true : null,
                            HealFailureFlags = dmg && lockedByBattle ? "ArmyLockedByBattle" : (dmg ? "PositionNotValid" : string.Empty)
                        });
                    }
                }

                bool armyHasUpgrades = lockedByBattle || readyUpgrade || posBlockedUpgrade;
                AddUnits(4, "LandUnit_Era6_Common_MediumTanks", "Medium Tank", armyHasUpgrades, 67f, hasDamaged ? 2 : 0);
                AddUnits(2, "LandUnit_Era6_Common_Riflemen", "Rifles", false, 58f);
                AddUnits(1, "LandUnit_Era6_Common_AntiTankGun", "Anti-Tank Gun", false, 62f);
                AddUnits(1, "LandUnit_Era5_Common_SiegeArtillery", "Siege Artillery", false, 60f);

                view.Military.OwnArmies.Add(new ArmyCompleteState
                {
                    ArmyGuid = (ulong)(25000 + a),
                    OwnerEmpireIndex = 0,
                    Column = 10 + (a % 15),
                    Row = 10 + (a / 15),
                    TileIndex = (10 + (a / 15)) * 100 + (10 + (a % 15)),
                    TerritoryIndex = 1 + (a % 10),
                    MovementSpeed = 8f,
                    CombatStrength = 510f,
                    CombatStrengthExact = 510m,
                    AttackRange = a % 3 == 0 ? 6f : 0f,
                    HealthRatio = hasDamaged ? 0.91f : 1f,
                    Upkeep = 120f,
                    UpkeepExact = 120m,
                    CanMoveOnWater = true,
                    IsAutoExplore = unknownReadinessArmy ? null : autoExploreArmy,
                    GoToDestinationTileIndex = sleepingGoToArmy ? 22 * 100 + 35 : -1,
                    GoToDestinationTurn = sleepingGoToArmy ? 358 : -1,
                    IsLocked = lockedByBattle,
                    OwnCondition = new OwnArmyConditionDto
                    {
                        IsLockedByBattle = lockedByBattle,
                        AwakeState = unknownReadinessArmy ? null : (sleepingGoToArmy ? "Sleep" : "Awake"),
                        HasGoToAction = unknownReadinessArmy ? null : sleepingGoToArmy,
                        CanFurtherGoToAction = unknownReadinessArmy ? null : sleepingGoToArmy
                    },
                    Units = units
                });
            }

            // 6 own squadrons (34 aircraft) with full telemetry: 5 normal awake, 1 impaired + stealthed.
            view.Military.AirportTileIndices.AddRange(new[] { 1010, 1220, 1430, 1640 });
            view.Military.MissileSiloTileIndices.AddRange(new[] { 1944, 969, 972 });
            view.Military.TrainStationTileIndices.AddRange(new[] { 1011, 1221, 1431, 1641, 1851 });
            for (int s = 0; s < 6; s++)
            {
                var planes = Enumerable.Range(0, s == 0 ? 9 : 5).Select(i =>
                    MakePlane((ulong)(43000 + s * 10 + i), "AirUnit_Era6_Common_MultiRoleFighters", "Multirole Fighter",
                        hp: (s == 0 && i == 0) ? 0.7f : 1f, patrolling: s == 0 && i == 1)).ToList();
                view.Military.OwnSquadrons.Add(new SquadronCompleteState
                {
                    SquadronGuid = (ulong)(43600 + s),
                    OwnerEmpireIndex = 0,
                    Column = 20 + s * 4,
                    Row = 12,
                    TerritoryIndex = 3,
                    SquadronState = "Idle",
                    CombatStrength = 77f,
                    AttackRange = 20f,
                    MovementRatio = 1f,
                    MovementRatioExact = 1m,
                    UnitCount = planes.Count,
                    OwnRosterVerified = true,
                    OwnAwakeState = s == 5 ? "Sleep" : "Awake",
                    OwnAirfieldDistrictGuid = (ulong)(7100 + s),
                    OwnAirfieldStatus = s == 5 ? "Inactive" : "Normal",
                    OwnAirfieldInactiveFlags = s == 5 ? "Disrupted" : "None",
                    OwnStealthValueExact = s == 5 ? 40m : null,
                    OwnStealthMaxExact = s == 5 ? 100m : null,
                    OwnStealthRegenExact = s == 5 ? -10m : null,
                    Units = planes
                });
            }

            // 20 visible foreign armies with full preflight metadata.
            for (int f = 0; f < 20; f++)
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
                    CanBeAttackPreviewTarget = f == 0,
                    AttackPreviewUnavailableReason = f == 0 ? string.Empty : "NotAdjacent",
                    Units = Enumerable.Range(0, 4).Select(k => new UnitCompleteState { UnitGuid = (ulong)(91000 + f * 10 + k) }).ToList()
                });
            }

            // 1 active siege battle + 1 active siege (with 12 visible battle units to verify compact battle cap too).
            var battleUnits = Enumerable.Range(0, 12).Select(i => new BattleUnitDto
            {
                OwnBattleUnitGuid = i < 6 ? (ulong)(55000 + i) : 0UL,
                EmpireIndex = i < 6 ? 0 : 1,
                TileIndex = 1230 + i,
                Column = 30 + i,
                Row = 12,
                State = "Deployed",
                IsVisibleToViewer = true
            }).ToList();
            view.Military.ActiveBattles.Add(new BattleCompleteState
            {
                BattleGuid = 45641UL,
                BattleType = "Siege",
                BattleState = "Siege",
                IsFinished = false,
                CurrentRound = null,
                MaximumRoundCount = 18,
                BattleTileIndex = 1234,
                BattleColumn = 34,
                BattleRow = 12,
                AttackerEmpireIndex = 0,
                DefenderEmpireIndex = 1,
                BattleUnits = battleUnits,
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
            });
            view.Military.ActiveSieges.Add(new SiegeSummaryDto
            {
                SiegeGuid = 45640UL,
                BattleGuid = 45641UL,
                SettlementGuid = 8801UL,
                SettlementName = "Kyoto",
                SiegeState = "WaitTurn",
                TileIndex = 1234,
                Column = 34,
                Row = 12,
                BesiegerEmpireIndex = 0,
                DefenderEmpireIndex = 1,
                ViewerRole = "Besieger",
                SettlementFortification = 85f,
                SiegeWorksStock = 20f,
                SiegeWorksNet = 10f,
                SiegeWorksMax = 40f,
                SiegeEnginesCount = 0,
                CurrentMilitiaCount = 6,
                MilitiaMaximumSize = 6f,
                BesiegersCombatStrength = 2001f,
                DefendersCombatStrength = 409f,
                SiegeDataSource = "L1",
                IsVisibleToViewer = true
            });

            string overview = EnginePanelInspector.InspectPanel(view, "military", null);
            Assert(overview.Length < 15000,
                $"Full T356 27-army + 6-squadron + 20-foreign-army + battle + siege overview must stay strictly <15,000 chars (got {overview.Length}):\n{overview}");

            int idxBattles = overview.IndexOf("### Active Battles", StringComparison.Ordinal);
            int idxSieges = overview.IndexOf("### Active Sieges", StringComparison.Ordinal);
            int idxOwnArmies = overview.IndexOf("### Own Armies", StringComparison.Ordinal);
            Assert(idxBattles > 0 && idxSieges > idxBattles && idxOwnArmies > idxSieges,
                $"Active Battles ({idxBattles}) and Active Sieges ({idxSieges}) must be hoisted BEFORE Own Armies ({idxOwnArmies}):\n{overview}");

            const string expectedLegend = "(Compact rows omit only confirmed inactive route and auto-explore flags and confirmed Awake. Missing readings are marked unknown.)";
            Assert(overview.Contains(expectedLegend, StringComparison.Ordinal),
                $"Compact 27-army overview must include the idle-defaults legend:\n{overview}");

            // Every army line after the legend must omit idle defaults while preserving non-default & null flags.
            string afterLegend = overview[(overview.IndexOf(expectedLegend, StringComparison.Ordinal) + expectedLegend.Length)..];
            Assert(!afterLegend.Contains("AutoExplore=False", StringComparison.Ordinal) &&
                   !afterLegend.Contains("MultiTurnGoTo=None", StringComparison.Ordinal) &&
                   !afterLegend.Contains("AwakeState=Awake", StringComparison.Ordinal) &&
                   !afterLegend.Contains("HasGoToAction=False", StringComparison.Ordinal) &&
                   !afterLegend.Contains("CanFurtherGoToAction=False", StringComparison.Ordinal),
                $"Idle default flags must be omitted from individual army rows after the legend:\n{afterLegend}");

            Assert(afterLegend.Contains("armyId=25015", StringComparison.Ordinal) &&
                   afterLegend.Contains("AutoExplore=True", StringComparison.Ordinal) &&
                   afterLegend.Contains("armyId=25016", StringComparison.Ordinal) &&
                   afterLegend.Contains("MultiTurnGoTo=(35,22) [DestinationTurn=358]", StringComparison.Ordinal) &&
                   afterLegend.Contains("AwakeState=Sleep, HasGoToAction=True, CanFurtherGoToAction=True", StringComparison.Ordinal) &&
                   afterLegend.Contains("armyId=25017", StringComparison.Ordinal) &&
                   afterLegend.Contains("AutoExplore=Unknown", StringComparison.Ordinal) &&
                   afterLegend.Contains("AwakeState=unknown, HasGoToAction=unknown, CanFurtherGoToAction=unknown", StringComparison.Ordinal) &&
                   afterLegend.Contains("Locked (InBattle)", StringComparison.Ordinal),
                $"Non-default AutoExplore/MultiTurnGoTo/AwakeState/GoTo flags, null/unknown readings, and locks must be preserved:\n{afterLegend}");

            // Verify 100% of all 27 own armies, 6 squadrons, and 20 foreign armies are present, plus impaired squadron telemetry.
            for (int a = 0; a < 27; a++)
                Assert(overview.Contains($"armyId={25000 + a}", StringComparison.Ordinal), $"Missing own armyId={25000 + a}.");
            for (int s = 0; s < 6; s++)
                Assert(overview.Contains($"squadronId={43600 + s}", StringComparison.Ordinal), $"Missing own squadronId={43600 + s}.");
            for (int f = 0; f < 20; f++)
                Assert(overview.Contains($"targetId={90000 + f}", StringComparison.Ordinal), $"Missing foreign targetId={90000 + f}.");
            Assert(!overview.Contains("Awake=`Awake`", StringComparison.Ordinal) &&
                   !overview.Contains("(Status=`Normal`, Inactive=`None`)", StringComparison.Ordinal) &&
                   overview.Contains("Awake=`Sleep`", StringComparison.Ordinal) &&
                   overview.Contains("AIRFIELD IMPAIRED: Status=`Inactive`, Inactive=`Disrupted`", StringComparison.Ordinal) &&
                   overview.Contains("Stealth=`40/100`", StringComparison.Ordinal),
                $"Compact overview must omit normal awake/airfield defaults while keeping impaired & stealthed squadron telemetry:\n{overview}");
        });

        runTest("DeepR10C-2: ArmyReadinessOptions.Visible stays unchanged while VisibleCompact omits idle defaults and preserves non-default and null/unknown readings", () =>
        {
            var legacy = new ArmyCompleteState { ArmyGuid = 1UL, OwnCondition = null };
            const string missing=", AwakeState=unknown, HasGoToAction=unknown, CanFurtherGoToAction=unknown";
            Assert(ArmyReadinessOptions.Visible(legacy)==missing && ArmyReadinessOptions.VisibleCompact(legacy)==missing &&
                ArmyReadinessOptions.Destination(legacy,100,50)=="Unknown",
                "A missing readiness section cannot imply an idle army.");

            var idle = new ArmyCompleteState
            {
                ArmyGuid = 2UL,
                OwnCondition = new OwnArmyConditionDto { AwakeState = "Awake", HasGoToAction = false, CanFurtherGoToAction = false }
            };
            Assert(ArmyReadinessOptions.Visible(idle) == ", AwakeState=Awake, HasGoToAction=False, CanFurtherGoToAction=False",
                $"Visible must remain unchanged for backwards compatibility, got: {ArmyReadinessOptions.Visible(idle)}");
            Assert(ArmyReadinessOptions.VisibleCompact(idle) == "",
                $"VisibleCompact must omit all three idle defaults, got: {ArmyReadinessOptions.VisibleCompact(idle)}");

            var nonDefault = new ArmyCompleteState
            {
                ArmyGuid = 3UL,
                OwnCondition = new OwnArmyConditionDto { AwakeState = "SleepUntilHealed", HasGoToAction = true, CanFurtherGoToAction = false }
            };
            Assert(ArmyReadinessOptions.VisibleCompact(nonDefault) == ", AwakeState=SleepUntilHealed, HasGoToAction=True",
                $"VisibleCompact must emit only non-default values, got: {ArmyReadinessOptions.VisibleCompact(nonDefault)}");

            var nullReadings = new ArmyCompleteState
            {
                ArmyGuid = 4UL,
                OwnCondition = new OwnArmyConditionDto { AwakeState = null, HasGoToAction = null, CanFurtherGoToAction = null }
            };
            Assert(ArmyReadinessOptions.VisibleCompact(nullReadings) == ", AwakeState=unknown, HasGoToAction=unknown, CanFurtherGoToAction=unknown",
                $"VisibleCompact must never mask null readings as idle defaults, got: {ArmyReadinessOptions.VisibleCompact(nullReadings)}");
        });

        runTest("DeepR10C-3: Small (<6 armies) military overview preserves full verbatim rows while hoisting Active Battles above Own Armies, and focused military/<armyId> stays clean", () =>
        {
            var view = BuildT356BaseView();
            view.Meta.Turn = 40;
            for (int a = 0; a < 3; a++)
            {
                view.Military.OwnArmies.Add(new ArmyCompleteState
                {
                    ArmyGuid = (ulong)(500 + a),
                    OwnerEmpireIndex = 0,
                    Column = 10 + a,
                    Row = 10,
                    TerritoryIndex = 1,
                    MovementSpeed = 4f,
                    CombatStrength = 60f,
                    HealthRatio = 1f,
                    Upkeep = 10f,
                    IsAutoExplore = false,
                    GoToDestinationTileIndex = -1,
                    GoToDestinationTurn = -1,
                    IsLocked = false,
                    OwnCondition = new OwnArmyConditionDto { AwakeState = "Awake", HasGoToAction = false, CanFurtherGoToAction = false, IsLockedByBattle = false },
                    Units = new List<UnitCompleteState>
                    {
                        new() { UnitGuid = (ulong)(6000 + a), DefinitionName = "Unit_Era2_Swordsmen", LocalizedName = "Swordsmen", CombatStrength = 30f, HealthRatio = 1f, MovementRatio = 1f, LandSpeed = 4f }
                    }
                });
            }
            view.Military.ActiveBattles.Add(new BattleCompleteState
            {
                BattleGuid = 9901UL,
                BattleType = "Normal",
                BattleState = "ContenderRound",
                CurrentRound = 1,
                MaximumRoundCount = 6,
                BattleTileIndex = 1012,
                BattleColumn = 12,
                BattleRow = 10,
                AttackerEmpireIndex = 0,
                DefenderEmpireIndex = 1
            });

            string small = EnginePanelInspector.InspectPanel(view, "military", null);
            int idxBattles = small.IndexOf("### Active Battles", StringComparison.Ordinal);
            int idxOwnArmies = small.IndexOf("### Own Armies", StringComparison.Ordinal);
            Assert(idxBattles > 0 && idxOwnArmies > idxBattles,
                $"Small overview must also hoist Active Battles before Own Armies:\n{small}");
            Assert(small.Contains("- **Own Army `armyId=500`**", StringComparison.Ordinal) &&
                   small.Contains("AutoExplore=`False`, MultiTurnGoTo=`None`, AwakeState=Awake, HasGoToAction=False, CanFurtherGoToAction=False", StringComparison.Ordinal) &&
                   small.Contains("Units: [`6000`:", StringComparison.Ordinal) &&
                   !small.Contains("Idle defaults omitted:", StringComparison.Ordinal),
                $"Small (<6 armies) overview must keep full verbatim lines without idle-defaults legend:\n{small}");

            string focused = EnginePanelInspector.InspectPanel(view, "military", "500");
            Assert(!focused.Contains("### Active Battles", StringComparison.Ordinal) &&
                   !focused.Contains("### Own Armies", StringComparison.Ordinal) &&
                   focused.Contains("- **Own Army `armyId=500`**", StringComparison.Ordinal) &&
                   focused.Contains("### Unit details", StringComparison.Ordinal),
                $"Focused military/<armyId> must not hoist battles/armies headings and must keep full unit details:\n{focused}");
        });

        runTest("DeepR10C-4: Realistic 10-city + 6-squadron T356 military/air stays strictly <12,000 chars, uses BuildableSites= (never bare Sites=), collapses zero-site facilities, and deduplicates spawn coordinates", () =>
        {
            var view = BuildT356BaseView();
            view.Military.AirportUseOilPrerequisite = 1f;
            int siloHaojing = 19 * 100 + 44;
            int siloCarth1 = 9 * 100 + 69;
            int siloCarth2 = 9 * 100 + 72;
            view.Military.MissileSiloTileIndices.AddRange(new[] { siloHaojing, siloCarth1, siloCarth2 });
            view.Military.AirportTileIndices.AddRange(new[] { 10 * 100 + 10, 12 * 100 + 20, 14 * 100 + 30, 16 * 100 + 40 });
            view.Military.TrainStationTileIndices.AddRange(new[] { 1011, 1221, 1431, 1641, 1851, 2061, 2271, 2481 });

            var reqOil = new List<ResourceRequirementDto>
            {
                new() { ResourceName = "Resource_Oil", ResourceDefinitionName = "Strategic05", MinimalLevelAccess = 1f, OptimalLevelAccess = 6f }
            };
            var reqOilAlum = new List<ResourceRequirementDto>
            {
                new() { ResourceName = "Resource_Oil", ResourceDefinitionName = "Strategic05", MinimalLevelAccess = 1f, OptimalLevelAccess = 6f },
                new() { ResourceName = "Resource_Aluminium", ResourceDefinitionName = "Strategic06", MinimalLevelAccess = 1f, OptimalLevelAccess = 14f }
            };
            var reqOilAlumUra = new List<ResourceRequirementDto>
            {
                new() { ResourceName = "Resource_Oil", ResourceDefinitionName = "Strategic05", MinimalLevelAccess = 1f, OptimalLevelAccess = 6f },
                new() { ResourceName = "Resource_Aluminium", ResourceDefinitionName = "Strategic06", MinimalLevelAccess = 1f, OptimalLevelAccess = 14f },
                new() { ResourceName = "Resource_Uranium", ResourceDefinitionName = "Strategic07", MinimalLevelAccess = 1f, OptimalLevelAccess = 2f }
            };

            for (int t = 0; t < 8; t++)
            {
                view.Technology.AllTechnologies.Add(new TechnologyNodeDto
                {
                    DefinitionName = $"Technology_Era6_Air_{t}",
                    LocalizedName = $"Air Tech {t}",
                    EraIndex = 6,
                    State = "Completed",
                    UnlockedConstructibles = new List<string> { "AirUnit_Era6_Common_MultiRoleFighters", "Extension_Base_Airport", "Extension_Base_MissileSilo" }
                });
            }

            // 6 viewer-owned squadrons (34 aircraft) with realistic live telemetry fields populated.
            view.Military.OwnSquadrons.Add(new SquadronCompleteState
            {
                SquadronGuid = 42456UL, OwnerEmpireIndex = 0, Column = 44, Row = 19, TileIndex = siloHaojing,
                SquadronState = "Idle", LeaderUnitDefinitionName = "AirUnit_Era6_Common_CruiseMissile",
                UnitCount = 1, OwnRosterVerified = true, IsLockedByBattle = false, IsLockedByAirStrike = false,
                IsInvisible = false, CombatStrength = 90f, AttackRange = 24f, HealthRatio = 1f, MovementRatio = 1f, Upkeep = 20f,
                OwnAwakeState = "Awake", OwnAirfieldDistrictGuid = 7201UL, OwnAirfieldStatus = "Normal", OwnAirfieldInactiveFlags = "None",
                Units = new List<UnitCompleteState> { MakePlane(42457UL, "AirUnit_Era6_Common_CruiseMissile", "Cruise Missile") }
            });
            view.Military.OwnSquadrons.Add(new SquadronCompleteState
            {
                SquadronGuid = 42350UL, OwnerEmpireIndex = 0, Column = 69, Row = 9, TileIndex = siloCarth1,
                SquadronState = "Idle", LeaderUnitDefinitionName = "AirUnit_Era6_Common_CruiseMissile",
                UnitCount = 8, OwnRosterVerified = true, IsLockedByBattle = false, IsLockedByAirStrike = false,
                IsInvisible = false, CombatStrength = 90f, AttackRange = 24f, HealthRatio = 1f, MovementRatio = 1f, Upkeep = 160f,
                OwnAwakeState = "Awake", OwnAirfieldDistrictGuid = 7202UL, OwnAirfieldStatus = "Normal", OwnAirfieldInactiveFlags = "None",
                Units = Enumerable.Range(0, 8).Select(i => MakePlane((ulong)(42351 + i), "AirUnit_Era6_Common_CruiseMissile", "Cruise Missile")).ToList()
            });
            for (int s = 0; s < 4; s++)
            {
                int tile = view.Military.AirportTileIndices[s];
                var planes = Enumerable.Range(0, 6).Select(i =>
                    MakePlane((ulong)(43000 + s * 10 + i), "AirUnit_Era6_Common_MultiRoleFighters", "Multirole Fighter",
                        hp: (s == 3 && i == 0) ? 0.55f : 1f, patrolling: s == 3 && i == 1)).ToList();
                view.Military.OwnSquadrons.Add(new SquadronCompleteState
                {
                    SquadronGuid = (ulong)(43600 + s), OwnerEmpireIndex = 0, Column = tile % 100, Row = tile / 100, TileIndex = tile,
                    SquadronState = "Idle", LeaderUnitDefinitionName = "AirUnit_Era6_Common_MultiRoleFighters",
                    UnitCount = planes.Count, OwnRosterVerified = true, IsLockedByBattle = false, IsLockedByAirStrike = false,
                    IsInvisible = s == 3, CombatStrength = 77f, AttackRange = 20f, HealthRatio = s == 3 ? 0.92f : 1f, MovementRatio = 1f, Upkeep = 90f,
                    OwnAwakeState = s == 3 ? "Sleep" : "Awake",
                    OwnAirfieldDistrictGuid = (ulong)(7100 + s),
                    OwnAirfieldStatus = s == 3 ? "Inactive" : "Normal",
                    OwnAirfieldInactiveFlags = s == 3 ? "Disrupted" : "None",
                    OwnStealthValueExact = s == 3 ? 65m : null,
                    OwnStealthMaxExact = s == 3 ? 100m : null,
                    OwnStealthRegenExact = s == 3 ? 5m : null,
                    Units = planes
                });
            }

            string[] cityNames = { "Haojing", "Carthage", "Assur", "Nineveh", "Babylon", "Susa", "Persepolis", "Memphis", "Thebes", "Ur" };
            for (int c = 0; c < 10; c++)
            {
                int airportTile = c < 4 ? view.Military.AirportTileIndices[c] : -1;
                var districts = new List<DistrictCompleteState>();
                var slots = new List<UnitSpawnSlotDto>();
                if (airportTile >= 0)
                {
                    districts.Add(new DistrictCompleteState { DistrictGuid = (ulong)(7100 + c), DefinitionName = "Extension_Base_Airport", TileIndex = airportTile, Status = "Normal" });
                    slots.Add(new UnitSpawnSlotDto { UnitSpawnType = "Air", HasSpawnPoint = true, TileIndex = airportTile });
                }
                if (c == 0)
                    districts.Add(new DistrictCompleteState { DistrictGuid = 7201UL, DefinitionName = "Extension_Base_MissileSilo", TileIndex = siloHaojing, Status = "Normal" });
                else if (c == 1)
                {
                    districts.Add(new DistrictCompleteState { DistrictGuid = 7202UL, DefinitionName = "Extension_Base_MissileSilo", TileIndex = siloCarth1, Status = "Normal" });
                    districts.Add(new DistrictCompleteState { DistrictGuid = 7203UL, DefinitionName = "Extension_Base_MissileSilo", TileIndex = siloCarth2, Status = "Normal" });
                    slots.Add(new UnitSpawnSlotDto { UnitSpawnType = "Missile", HasSpawnPoint = true, TileIndex = siloCarth2 });
                }

                // City 0 has 14 buildable silo hexes + 8 buildable airport hexes; cities 1..9 have empty snapshot placement lists.
                var siloSites = c == 0
                    ? new List<DistrictPlacementOptionDto>
                    {
                        new() { TileIndex = 20 * 100 + 45, Column = 45, Row = 20 },
                        new() { TileIndex = 20 * 100 + 46, Column = 46, Row = 20 }
                    }
                    : new List<DistrictPlacementOptionDto>();
                var airportSites = c == 0
                    ? new List<DistrictPlacementOptionDto>
                    {
                        new() { TileIndex = 21 * 100 + 45, Column = 45, Row = 21 }
                    }
                    : new List<DistrictPlacementOptionDto>();

                bool canBuildMissile = c == 1;
                var offers = new List<AvailableConstructionDto>
                {
                    new() { DefinitionName = "Extension_Base_Airfield", Category = "Air", IsPositionable = true, IsAvailable = true, ProductionCost = 600f, ValidPlacementTilesTotalCount = 0, RequiredResources = reqOil, CanBeBoughtOutWithMoney = true, BuyoutWithMoneyCost = 1200f },
                    new() { DefinitionName = "Extension_Base_Airport", Category = "Air", IsPositionable = true, IsAvailable = true, ProductionCost = 900f, ValidPlacementTilesTotalCount = c == 0 ? 8 : 0, ValidPlacementTiles = airportSites, RequiredResources = reqOil, CanBeBoughtOutWithMoney = true, BuyoutWithMoneyCost = 1800f },
                    new() { DefinitionName = "Extension_Base_MissileSilo", Category = "Missile", IsPositionable = true, IsAvailable = true, ProductionCost = 1100f, ValidPlacementTilesTotalCount = c == 0 ? 14 : 0, ValidPlacementTiles = siloSites, RequiredResources = reqOil, CanBeBoughtOutWithMoney = true, BuyoutWithMoneyCost = 2200f },
                    new() { DefinitionName = "AirUnit_Era6_Common_MultiRoleFighters", Category = "AirUnit", IsPositionable = false, IsAvailable = airportTile >= 0, FailureFlags = airportTile >= 0 ? "None" : "NoAirSpawnPointAvailable", ProductionCost = 1600f, ExactTurnsToBuild = 1, RequiredResources = reqOilAlum, CanBeBoughtOutWithMoney = true, BuyoutWithMoneyCost = 3200f },
                    new() { DefinitionName = "AirUnit_Era6_Common_StealthBomber", Category = "AirUnit", IsPositionable = false, IsAvailable = airportTile >= 0, FailureFlags = airportTile >= 0 ? "None" : "NoAirSpawnPointAvailable", ProductionCost = 2000f, ExactTurnsToBuild = 2, RequiredResources = reqOilAlum, CanBeBoughtOutWithMoney = true, BuyoutWithMoneyCost = 4000f },
                    new() { DefinitionName = "AirUnit_Era6_Common_JetFighter", Category = "AirUnit", IsPositionable = false, IsAvailable = airportTile >= 0, FailureFlags = airportTile >= 0 ? "None" : "NoAirSpawnPointAvailable", ProductionCost = 1200f, ExactTurnsToBuild = 1, RequiredResources = reqOilAlum, CanBeBoughtOutWithMoney = true, BuyoutWithMoneyCost = 2400f },
                    new() { DefinitionName = "AirUnit_Era6_Common_StrategicBomber", Category = "AirUnit", IsPositionable = false, IsAvailable = airportTile >= 0, FailureFlags = airportTile >= 0 ? "None" : "NoAirSpawnPointAvailable", ProductionCost = 1500f, ExactTurnsToBuild = 1, RequiredResources = reqOilAlum, CanBeBoughtOutWithMoney = true, BuyoutWithMoneyCost = 3000f },
                    new() { DefinitionName = "AirUnit_Era6_Common_CruiseMissile", Category = "Missile", IsPositionable = false, IsAvailable = canBuildMissile, FailureFlags = canBuildMissile ? "None" : "NoMissileSpawnPointAvailable", ProductionCost = 1000f, ExactTurnsToBuild = 1, RequiredResources = reqOilAlum, CanBeBoughtOutWithMoney = true, BuyoutWithMoneyCost = 2000f },
                    new() { DefinitionName = "AirUnit_Era6_Common_ThermonuclearMissile", Category = "Missile", IsPositionable = false, IsAvailable = canBuildMissile, FailureFlags = canBuildMissile ? "None" : "NoMissileSpawnPointAvailable", ProductionCost = 2400f, ExactTurnsToBuild = 2, RequiredResources = reqOilAlumUra, CanBeBoughtOutWithMoney = true, BuyoutWithMoneyCost = 4800f }
                };

                view.Settlements.Add(new SettlementCompleteState
                {
                    SettlementGuid = (ulong)(800 + c),
                    Name = cityNames[c],
                    Status = "City",
                    Districts = districts,
                    UnitSpawnSlots = slots,
                    AvailableConstructions = offers
                });
            }

            string airPanel = EnginePanelInspector.InspectPanel(view, "military", "air");
            Assert(airPanel.Length < 12000,
                $"Realistic 10-city + 6-squadron T356 military/air must stay strictly <12,000 chars (got {airPanel.Length}):\n{airPanel}");

            // BuildableSites= wording fix (zero ambiguous bare Sites=).
            Assert(airPanel.Contains("BuildableSites=14", StringComparison.Ordinal) &&
                   airPanel.Contains("BuildableSites=8", StringComparison.Ordinal) &&
                   !Regex.IsMatch(airPanel, @"(?<!Buildable)Sites=\d+"),
                $"military/air must label placeable hex counts as BuildableSites= instead of ambiguous bare Sites=:\n{airPanel}");

            // Zero-site facilities collapsed cleanly onto one line per city.
            Assert(airPanel.Contains("0 valid placement tiles for new/additional build in this city:", StringComparison.Ordinal) &&
                   !airPanel.Contains("Unlocked, no snapshot site", StringComparison.Ordinal),
                $"Multi-city military/air must collapse confirmed zero-site facilities into a single '0 valid placement tiles for new/additional build in this city:' line:\n{airPanel}");

            // Spawn coordinates deduplicated: no duplicate top-level Airfields and airports / Silos lines when hoisted.
            Assert(!airPanel.Contains("Airfields and airports ", StringComparison.Ordinal) &&
                   !airPanel.Contains("Silos (44,19)", StringComparison.Ordinal) &&
                   airPanel.Contains("Airport oil prerequisite=1 | Train stations:", StringComparison.Ordinal) &&
                   airPanel.Contains("### Empire Air & Missile Spawn Sites", StringComparison.Ordinal) &&
                   airPanel.Contains("Blocked NoAirSpawnPointAvailable (0 built airfields in this city)", StringComparison.Ordinal) &&
                   airPanel.Contains("0 silos in city (NoMissileSpawnPointAvailable)", StringComparison.Ordinal),
                $"Hoisted multi-city military/air must deduplicate global spawn coordinates and tighten repeated zero-site blockers:\n{airPanel}");

            // Command footer compressed while keeping all valid commands & params.
            foreach (string token in new[] { "air_command", "squadronId", "units", "patrol", "enabled=true|false", "split", "merge", "targetSquadronId", "air_strike", "missile_strike", "disband", "fly_to", "bombard:<op>:<squadronId>:<unitIds>:<x>:<y>" })
                Assert(airPanel.Contains(token, StringComparison.Ordinal), $"Compressed air_command footer lost required token '{token}':\n{airPanel}");

            // Damaged, patrolling, impaired, stealthed squadron telemetry preserved while unimpaired defaults omitted.
            Assert(!airPanel.Contains("Awake=`Awake`", StringComparison.Ordinal) &&
                   !airPanel.Contains("(Status=`Normal`, Inactive=`None`)", StringComparison.Ordinal) &&
                   !airPanel.Contains("Own concealment flag=False", StringComparison.Ordinal) &&
                   airPanel.Contains("Own concealment flag=True", StringComparison.Ordinal) &&
                   airPanel.Contains("Awake=`Sleep`", StringComparison.Ordinal) &&
                   airPanel.Contains("AIRFIELD IMPAIRED: Status=`Inactive`, Inactive=`Disrupted`", StringComparison.Ordinal) &&
                   airPanel.Contains("Stealth=`65/100`", StringComparison.Ordinal) &&
                   airPanel.Contains("HP=55%", StringComparison.Ordinal) &&
                   airPanel.Contains("Patrol=True", StringComparison.Ordinal),
                $"Multi-squadron military/air must omit default unimpaired telemetry while preserving damaged/patrolling/stealthed/impaired telemetry:\n{airPanel}");
        });

        runTest("DeepR10C-5: Squadron telemetry preserves unknown airfield status, focused squadron:<id> keeps full verbatim telemetry, and foreign squadrons stay strictly seat-isolated", () =>
        {
            var view = BuildT356BaseView();
            view.Military.OwnSquadrons.Add(new SquadronCompleteState
            {
                SquadronGuid = 8101UL, OwnerEmpireIndex = 0, Column = 10, Row = 10, TileIndex = 1010,
                SquadronState = "Idle", LeaderUnitDefinitionName = "AirUnit_Era6_Common_MultiRoleFighters",
                UnitCount = 1, OwnRosterVerified = true, IsLockedByBattle = false, IsLockedByAirStrike = false,
                IsInvisible = false, CombatStrength = 77f, AttackRange = 20f, HealthRatio = 1f, MovementRatio = 1f, Upkeep = 15f,
                OwnAwakeState = "Awake", OwnAirfieldDistrictGuid = 9101UL, OwnAirfieldStatus = "Normal", OwnAirfieldInactiveFlags = "None",
                Units = new List<UnitCompleteState> { MakePlane(8102UL, "AirUnit_Era6_Common_MultiRoleFighters", "Multirole Fighter") }
            });
            view.Military.OwnSquadrons.Add(new SquadronCompleteState
            {
                SquadronGuid = 8201UL, OwnerEmpireIndex = 0, Column = 20, Row = 12, TileIndex = 1220,
                SquadronState = "Idle", LeaderUnitDefinitionName = "AirUnit_Era6_Common_MultiRoleFighters",
                UnitCount = 1, OwnRosterVerified = true, IsLockedByBattle = false, IsLockedByAirStrike = false,
                IsInvisible = false, CombatStrength = 77f, AttackRange = 20f, HealthRatio = 1f, MovementRatio = 1f, Upkeep = 15f,
                OwnAwakeState = "Awake", OwnAirfieldDistrictGuid = 9201UL, OwnAirfieldStatus = null, OwnAirfieldInactiveFlags = null,
                Units = new List<UnitCompleteState> { MakePlane(8202UL, "AirUnit_Era6_Common_MultiRoleFighters", "Multirole Fighter") }
            });
            // Spoofed foreign squadron in OwnSquadrons must never appear.
            view.Military.OwnSquadrons.Add(new SquadronCompleteState
            {
                SquadronGuid = 99997UL, OwnerEmpireIndex = 2, Column = 30, Row = 14, TileIndex = 1430,
                UnitCount = 2, OwnRosterVerified = true, OwnAwakeState = "Sleep", OwnAirfieldStatus = "SecretForeignImpairment"
            });

            string airMulti = EnginePanelInspector.InspectPanel(view, "military", "air");
            Assert(airMulti.Contains("- `squadronId=8101`: Airfield=`districtId=9101`", StringComparison.Ordinal) &&
                   !airMulti.Contains("districtId=9101` (Status=`Normal`", StringComparison.Ordinal) &&
                   airMulti.Contains("- `squadronId=8201`: Airfield=`districtId=9201` (Status=`unknown`, Inactive=`unknown`)", StringComparison.Ordinal) &&
                   !airMulti.Contains("99997", StringComparison.Ordinal) &&
                   !airMulti.Contains("SecretForeignImpairment", StringComparison.Ordinal),
                $"Multi-squadron telemetry must omit explicit Normal/None, preserve null->unknown airfield status, and enforce seat isolation:\n{airMulti}");

            string focusedSq = EnginePanelInspector.InspectPanel(view, "military", "squadron:8101");
            Assert(focusedSq.Contains("Formation HP=100%", StringComparison.Ordinal) &&
                   focusedSq.Contains("Own concealment flag=False", StringComparison.Ordinal) &&
                   focusedSq.Contains("Awake=`Awake`", StringComparison.Ordinal) &&
                   focusedSq.Contains("Airfield=`districtId=9101` (Status=`Normal`, Inactive=`None`)", StringComparison.Ordinal) &&
                   focusedSq.Contains("air_command op=disband squadronId=8101", StringComparison.Ordinal),
                $"Focused squadron:<id> must preserve full verbatim telemetry and order templates:\n{focusedSq}");
        });

        runTest("DeepR10C-6: Round 10C owned files respect strict line caps (<=980 / <=100), zero LocalEmpire refs, and no ambiguous bare Sites= format", () =>
        {
            string root = FindRepoRoot();
            (string RelPath, int MaxLines)[] owned =
            {
                ("src/HumankindArena.CliHost/Panels/MilitaryAndDiplomacyPanels.cs", 980),
                ("src/HumankindArena.CliHost/Panels/MilitaryAndDiplomacyPanels.Squadron.cs", 980),
                ("src/HumankindArena.CliHost/Panels/AirProduction.cs", 980),
                ("src/HumankindArena.CliHost/Panels/FieldOperationsPanel.cs", 980),
                ("src/PlayerScope/PlayerRules/ArmyReadinessOptions.cs", 100),
                ("src/HumankindArena.Orchestrator/Tests/DeepRound10CMilitaryOverviewAndAirBudgetTests.cs", 980)
            };

            foreach (var (relPath, maxLines) in owned)
            {
                string fullPath = Path.Combine(root, relPath.Replace('/', Path.DirectorySeparatorChar));
                Assert(File.Exists(fullPath), $"Round 10C owned file missing: {relPath}");
                string[] lines = File.ReadAllLines(fullPath);
                Assert(lines.Length > 0 && lines.Length <= maxLines,
                    $"Round 10C file {relPath} has {lines.Length} lines (limit <= {maxLines}).");
                if (!relPath.EndsWith("Tests.cs", StringComparison.Ordinal))
                {
                    string raw = string.Join("\n", lines);
                    Assert(!raw.Contains("LocalEmpire", StringComparison.OrdinalIgnoreCase),
                        $"Round 10C production file {relPath} must not reference LocalEmpire.");
                }
            }

            string airProdSrc = File.ReadAllText(Path.Combine(root, "src", "HumankindArena.CliHost", "Panels", "AirProduction.cs"));
            Assert(airProdSrc.Contains("BuildableSites=", StringComparison.Ordinal) &&
                   !airProdSrc.Contains("$\"Sites=", StringComparison.Ordinal),
                "AirProduction.cs must use BuildableSites= and contain no bare $\"Sites= format.");
        });
    }
}
