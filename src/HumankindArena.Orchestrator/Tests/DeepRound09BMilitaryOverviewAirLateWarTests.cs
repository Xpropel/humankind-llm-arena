using System.Text;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    public static void RunDeepRound09BTests(Action<string, Action> run)
    {
        run("DeepR9B-1: T356 10-city military/air hoists Empire Air & Missile Spawn Sites and Common Resource Access to stay strictly <12KB while preserving local occupied-silo diagnostics and seat isolation", () =>
        {
            var view = BuildBaseEra1View();
            view.Meta.BridgeVersion = "0.6.17";
            view.Meta.EmpireIndex = 0;
            view.Meta.Turn = 356;
            view.Meta.WorldWidth = 100;
            view.Meta.WorldHeight = 50;
            view.Economy.MoneyStock = 54000f;
            view.Economy.Resources.Clear();
            view.Economy.Resources.AddRange(new[]
            {
                new EmpireResourceStateDto { Name = "Strategic05", MapResourceName = "Resource_Oil", LocalizedName = "Oil", HasAppeared = true, IsDiscovered = true, IsStrategic = true, TotalAccessCount = 29f },
                new EmpireResourceStateDto { Name = "Strategic06", MapResourceName = "Resource_Aluminium", LocalizedName = "Aluminium", HasAppeared = true, IsDiscovered = true, IsStrategic = true, TotalAccessCount = 16f },
                new EmpireResourceStateDto { Name = "Strategic07", MapResourceName = "Resource_Uranium", LocalizedName = "Uranium", HasAppeared = true, IsDiscovered = true, IsStrategic = true, TotalAccessCount = 12f },
                new EmpireResourceStateDto { Name = "Strategic04", MapResourceName = "Resource_Coal", LocalizedName = "Coal", HasAppeared = true, IsDiscovered = true, IsStrategic = true, TotalAccessCount = 5f }
            });
            view.Settlements.Clear();
            view.Military.OwnSquadrons.Clear();
            view.Technology.AllTechnologies.Clear();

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
            var reqUniqueCoal = new List<ResourceRequirementDto>
            {
                new() { ResourceName = "Resource_Coal", ResourceDefinitionName = "Strategic04", MinimalLevelAccess = 1f, OptimalLevelAccess = 2f }
            };

            int siloHaojing = 19 * 100 + 44;  // (44,19) in Haojing, occupied by own sq 42456 (1u)
            int siloCarth1 = 9 * 100 + 69;    // (69,9) in Carthage, occupied by own sq 42350 (8u)
            int siloCarth2 = 9 * 100 + 72;    // (72,9) in Carthage, empty (foreign sq sits here in spoof test!)
            view.Military.MissileSiloTileIndices.AddRange(new[] { siloHaojing, siloCarth1, siloCarth2 });
            view.Military.AirportTileIndices.AddRange(new[] { 10 * 100 + 10, 12 * 100 + 20, 14 * 100 + 30, 16 * 100 + 40 });

            for (int t = 0; t < 8; t++)
            {
                view.Technology.AllTechnologies.Add(new TechnologyNodeDto
                {
                    DefinitionName = $"Technology_Era6_Air_{t}",
                    LocalizedName = $"Air Tech {t}",
                    EraIndex = 6,
                    State = "Completed",
                    UnlockedConstructibles = new List<string> { "AirUnit_Era6_Common_MultiRoleFighters", "Extension_Base_Airport" }
                });
            }

            // 6 viewer-owned squadrons (34 aircraft total) + 1 spoofed foreign squadron that MUST NOT leak.
            static UnitCompleteState MakePlane(ulong id, string def, string loc) => new()
            {
                UnitGuid = id, DefinitionName = def, LocalizedName = loc,
                HealthRatio = 1f, MovementRatio = 1f, MovementRatioExact = 1m,
                CombatStrength = 77f, CombatStrengthExact = 77m, AttackRange = 20f, VisionRange = 10f,
                Upkeep = 15f, UpkeepExact = 15m, VeterancyLevel = 0f, Experience = 0f, IsPatrolling = false,
                OwnAbilityTags = new List<string> { "AirStrike", "Interceptor" },
                Operations = new UnitOperationsDto { FlightState = "Idle", StrikeRadius = 2f, BombardPerTurn = 1f }
            };

            view.Military.OwnSquadrons.Add(new SquadronCompleteState
            {
                SquadronGuid = 42456UL, OwnerEmpireIndex = 0, Column = 44, Row = 19, TileIndex = siloHaojing,
                SquadronState = "Idle", UnitCount = 1, OwnRosterVerified = true, IsLockedByBattle = false, IsLockedByAirStrike = false,
                CombatStrength = 90f, AttackRange = 24f, HealthRatio = 1f, MovementRatio = 1f, Upkeep = 20f,
                Units = new List<UnitCompleteState> { MakePlane(42457UL, "AirUnit_Era6_Common_CruiseMissile", "Cruise Missile") }
            });
            view.Military.OwnSquadrons.Add(new SquadronCompleteState
            {
                SquadronGuid = 42350UL, OwnerEmpireIndex = 0, Column = 69, Row = 9, TileIndex = siloCarth1,
                SquadronState = "Idle", UnitCount = 8, OwnRosterVerified = true, IsLockedByBattle = false, IsLockedByAirStrike = false,
                CombatStrength = 90f, AttackRange = 24f, HealthRatio = 1f, MovementRatio = 1f, Upkeep = 160f,
                Units = Enumerable.Range(0, 8).Select(i => MakePlane((ulong)(42351 + i), "AirUnit_Era6_Common_CruiseMissile", "Cruise Missile")).ToList()
            });
            for (int s = 0; s < 4; s++)
            {
                int tile = view.Military.AirportTileIndices[s];
                var planes = Enumerable.Range(0, 6).Select(i =>
                    MakePlane((ulong)(43000 + s * 10 + i), "AirUnit_Era6_Common_MultiRoleFighters", "Multirole Fighter")).ToList();
                view.Military.OwnSquadrons.Add(new SquadronCompleteState
                {
                    SquadronGuid = (ulong)(43600 + s), OwnerEmpireIndex = 0, Column = tile % 100, Row = tile / 100, TileIndex = tile,
                    SquadronState = "Idle", UnitCount = planes.Count, OwnRosterVerified = true, IsLockedByBattle = false, IsLockedByAirStrike = false,
                    CombatStrength = 77f, AttackRange = 20f, HealthRatio = 1f, MovementRatio = 1f, Upkeep = 90f,
                    Units = planes
                });
            }
            // Foreign squadron illegally present in OwnSquadrons must NEVER leak into spawn-site summary.
            view.Military.OwnSquadrons.Add(new SquadronCompleteState
            {
                SquadronGuid = 99991UL, OwnerEmpireIndex = 3, Column = 72, Row = 9, TileIndex = siloCarth2,
                UnitCount = 3, OwnRosterVerified = true
            });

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
                if (c == 0) // Haojing owns occupied silo (44,19) -> blocked on occupied in-city silo
                {
                    districts.Add(new DistrictCompleteState { DistrictGuid = 7201UL, DefinitionName = "Extension_Base_MissileSilo", TileIndex = siloHaojing, Status = "Normal" });
                }
                else if (c == 1) // Carthage owns both (69,9) and empty (72,9) -> missile spawn active!
                {
                    districts.Add(new DistrictCompleteState { DistrictGuid = 7202UL, DefinitionName = "Extension_Base_MissileSilo", TileIndex = siloCarth1, Status = "Normal" });
                    districts.Add(new DistrictCompleteState { DistrictGuid = 7203UL, DefinitionName = "Extension_Base_MissileSilo", TileIndex = siloCarth2, Status = "Normal" });
                    slots.Add(new UnitSpawnSlotDto { UnitSpawnType = "Missile", HasSpawnPoint = true, TileIndex = siloCarth2 });
                }

                bool canBuildMissile = c == 1;
                bool missileBlocked = c == 0 || (c >= 2 && c <= 6); // 1 occupied-silo city + 5 no-silo missile-blocked cities
                var offers = new List<AvailableConstructionDto>
                {
                    new() { DefinitionName = "Extension_Base_Airport", Category = "Air", IsPositionable = true, IsAvailable = true, ProductionCost = 900f, ValidPlacementTilesTotalCount = 4, RequiredResources = reqOil, CanBeBoughtOutWithMoney = true, BuyoutWithMoneyCost = 1800f },
                    new() { DefinitionName = "Extension_Base_MissileSilo", Category = "Missile", IsPositionable = true, IsAvailable = true, ProductionCost = 1100f, ValidPlacementTilesTotalCount = 3, RequiredResources = reqOil, CanBeBoughtOutWithMoney = true, BuyoutWithMoneyCost = 2200f },
                    new() { DefinitionName = "AirUnit_Era6_Common_MultiRoleFighters", Category = "AirUnit", IsPositionable = false, IsAvailable = airportTile >= 0, FailureFlags = airportTile >= 0 ? "None" : "NoAirSpawnPointAvailable", ProductionCost = 1600f, ExactTurnsToBuild = 1, RequiredResources = reqOilAlum, CanBeBoughtOutWithMoney = true, BuyoutWithMoneyCost = 3200f },
                    new() { DefinitionName = "AirUnit_Era6_Common_StealthBomber", Category = "AirUnit", IsPositionable = false, IsAvailable = airportTile >= 0, FailureFlags = airportTile >= 0 ? "None" : "NoAirSpawnPointAvailable", ProductionCost = 2000f, ExactTurnsToBuild = 2, RequiredResources = reqOilAlum, CanBeBoughtOutWithMoney = true, BuyoutWithMoneyCost = 4000f },
                    new() { DefinitionName = "AirUnit_Era6_Common_JetFighter", Category = "AirUnit", IsPositionable = false, IsAvailable = airportTile >= 0, FailureFlags = airportTile >= 0 ? "None" : "NoAirSpawnPointAvailable", ProductionCost = 1200f, ExactTurnsToBuild = 1, RequiredResources = reqOilAlum, CanBeBoughtOutWithMoney = true, BuyoutWithMoneyCost = 2400f },
                    new() { DefinitionName = "AirUnit_Era6_Common_StrategicBomber", Category = "AirUnit", IsPositionable = false, IsAvailable = airportTile >= 0, FailureFlags = airportTile >= 0 ? "None" : "NoAirSpawnPointAvailable", ProductionCost = 1500f, ExactTurnsToBuild = 1, RequiredResources = reqOilAlum, CanBeBoughtOutWithMoney = true, BuyoutWithMoneyCost = 3000f }
                };
                if (canBuildMissile || missileBlocked)
                {
                    offers.Add(new AvailableConstructionDto { DefinitionName = "AirUnit_Era6_Common_CruiseMissile", Category = "Missile", IsPositionable = false, IsAvailable = canBuildMissile, FailureFlags = canBuildMissile ? "None" : "NoMissileSpawnPointAvailable", ProductionCost = 1000f, ExactTurnsToBuild = 1, RequiredResources = reqOilAlum, CanBeBoughtOutWithMoney = true, BuyoutWithMoneyCost = 2000f });
                    offers.Add(new AvailableConstructionDto { DefinitionName = "AirUnit_Era6_Common_ThermonuclearMissile", Category = "Missile", IsPositionable = false, IsAvailable = canBuildMissile, FailureFlags = canBuildMissile ? "None" : "NoMissileSpawnPointAvailable", ProductionCost = 2400f, ExactTurnsToBuild = 2, RequiredResources = reqOilAlumUra, CanBeBoughtOutWithMoney = true, BuyoutWithMoneyCost = 4800f });
                }
                if (c == 9) // Unique 1-city air unit with distinct Coal requirement -> must stay inline!
                {
                    offers.Add(new AvailableConstructionDto { DefinitionName = "AirUnit_Era5_Unique_Zeppelin", Category = "AirUnit", IsPositionable = false, IsAvailable = false, FailureFlags = "NoAirSpawnPointAvailable", ProductionCost = 800f, ExactTurnsToBuild = 1, RequiredResources = reqUniqueCoal });
                }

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
                $"Realistic 10-city T356 military/air with 6 squadrons (33 aircraft) and full Strategic Resource reqs must stay strictly <12,000 chars (got {airPanel.Length}):\n{airPanel}");
            Assert(airPanel.Contains("### Empire Air & Missile Spawn Sites", StringComparison.Ordinal) &&
                   airPanel.Contains("- Missile Silos (3): (44,19)[occ sq=42456(1u); Haojing], (69,9)[occ sq=42350(8u); Carthage], (72,9)[Carthage]", StringComparison.Ordinal) &&
                   airPanel.Contains("- Airfields/Airports (4):", StringComparison.Ordinal) &&
                   !airPanel.Contains("99991", StringComparison.Ordinal),
                $"Multi-city military/air must hoist Empire Air & Missile Spawn Sites once with occupancy & city names without leaking foreign squadrons:\n{airPanel}");
            Assert(airPanel.Contains("0 silos in city (NoMissileSpawnPointAvailable)", StringComparison.Ordinal) &&
                   airPanel.Contains("1/3 empire missile silos in city: (44,19)[occupied by squadronId=42456(1u)]; +2 outside city — in-city spawn occupied", StringComparison.Ordinal) &&
                   !airPanel.Contains("none in this city's territory", StringComparison.Ordinal),
                $"Per-city missile blocks must use unified 0-silo wording instead of repeating the 180-char empire list 5x, while preserving local occupied-silo details:\n{airPanel}");
            Assert(airPanel.Contains("Common Resource Access (have/min/optimal)", StringComparison.Ordinal) &&
                   airPanel.Contains("Oil 29/1/6, Aluminium 16/1/14", StringComparison.Ordinal) &&
                   airPanel.Contains("Oil 29/1/6, Aluminium 16/1/14, Uranium 12/1/2", StringComparison.Ordinal) &&
                   !airPanel.Contains("Req (have/min/optimal)", StringComparison.Ordinal) &&
                   airPanel.Contains("Req Coal 5/1/2", StringComparison.Ordinal),
                $"Common Resource Access must deduplicate repeated resource requirements across cities while keeping unique 1-city requirements inline:\n{airPanel}");
        });

        run("DeepR9B-2: Small (<4 cities) military/air preserves verbatim per-city spawn diagnostics and inline Req (have/min/optimal) without hoisting", () =>
        {
            var view = BuildBaseEra1View();
            view.Meta.EmpireIndex = 0;
            view.Meta.Turn = 356;
            view.Meta.WorldWidth = 100;
            view.Meta.WorldHeight = 50;
            view.Economy.Resources.Clear();
            view.Economy.Resources.Add(new EmpireResourceStateDto
            {
                Name = "Strategic05", MapResourceName = "Resource_Oil", LocalizedName = "Oil",
                HasAppeared = true, IsDiscovered = true, IsStrategic = true, TotalAccessCount = 29f
            });
            view.Settlements.Clear();
            view.Military.OwnSquadrons.Clear();
            view.Technology.AllTechnologies.Clear();
            int siloA = 19 * 100 + 44;
            view.Military.MissileSiloTileIndices.Add(siloA);

            var reqOil = new List<ResourceRequirementDto>
            {
                new() { ResourceName = "Resource_Oil", ResourceDefinitionName = "Strategic05", MinimalLevelAccess = 1f, OptimalLevelAccess = 6f }
            };
            view.Settlements.Add(new SettlementCompleteState
            {
                SettlementGuid = 818UL, Name = "Assur", Status = "City",
                Districts = new List<DistrictCompleteState> { new() { DistrictGuid = 9101UL, DefinitionName = "Extension_Base_MissileSilo", TileIndex = siloA, Status = "Normal" } },
                AvailableConstructions = new List<AvailableConstructionDto>
                {
                    new() { DefinitionName = "AirUnit_Era6_Common_CruiseMissile", Category = "Missile", IsPositionable = false, IsAvailable = true, ProductionCost = 1000f, RequiredResources = reqOil }
                }
            });
            view.Settlements.Add(new SettlementCompleteState
            {
                SettlementGuid = 819UL, Name = "Nineveh", Status = "City",
                AvailableConstructions = new List<AvailableConstructionDto>
                {
                    new() { DefinitionName = "AirUnit_Era6_Common_CruiseMissile", Category = "Missile", IsPositionable = false, IsAvailable = false, FailureFlags = "NoMissileSpawnPointAvailable", ProductionCost = 1000f, RequiredResources = reqOil }
                }
            });

            string airPanel = EnginePanelInspector.InspectPanel(view, "military", "air");
            Assert(!airPanel.Contains("### Empire Air & Missile Spawn Sites", StringComparison.Ordinal) &&
                   !airPanel.Contains("Common Resource Access", StringComparison.Ordinal) &&
                   airPanel.Contains("1 empire missile silo at (44,19)[Assur] — none in this city's territory", StringComparison.Ordinal) &&
                   airPanel.Contains("Req (have/min/optimal) Oil 29/1/6", StringComparison.Ordinal),
                $"Small (<4 cities) military/air must preserve full verbatim per-city hints and inline Req headers:\n{airPanel}");
        });

        run("DeepR9B-3: 27-army T356 military overview compacts unit rosters + battle-locked upgrades strictly <15KB on 1 page while military/<armyId> keeps full per-unit detail", () =>
        {
            var view = BuildBaseEra1View();
            view.Meta.BridgeVersion = "0.6.17";
            view.Meta.EmpireIndex = 0;
            view.Meta.Turn = 356;
            view.Meta.WorldWidth = 100;
            view.Meta.WorldHeight = 50;
            view.Military.OwnArmies.Clear();
            view.Military.OwnSquadrons.Clear();
            view.Military.VisibleForeignArmies.Clear();
            view.Military.ActiveBattles.Clear();
            view.Military.ActiveSieges.Clear();
            view.Military.TotalCombatStrength = 14800f;
            view.Military.ArmyMaximumSize = 8f;
            view.Military.GroundCombatStrength = 12200f;
            view.Military.NavalCombatStrength = 1400f;
            view.Military.AerialCombatStrength = 1200f;

            ulong nextUnitId = 26000UL;
            for (int a = 0; a < 27; a++)
            {
                bool lockedByBattleFlag = a < 8;
                bool lockedByUnitFlagsOnly = a is 8 or 9;
                bool hasDamaged = a % 4 == 0;
                bool readyUpgrade = a is 10 or 11;
                bool posBlockedUpgrade = a is >= 12 and < 18;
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
                                : (lockedByUnitFlagsOnly ? "ArmyLockedByBattle"
                                    : (posBlockedUpgrade ? "UpgradeUnavailableAtPosition" : string.Empty)),
                            HasUpgradeRightHere = posBlockedUpgrade ? false : true,
                            CanHealNow = dmg ? false : null,
                            HealCost = dmg ? 150f : 0f,
                            HealCostExact = dmg ? 150m : null,
                            HealCostKnown = dmg ? true : null,
                            HealFailureFlags = dmg && lockedByBattleFlag ? "ArmyLockedByBattle" : (dmg ? "PositionNotValid" : string.Empty)
                        });
                    }
                }

                bool armyHasUpgrades = lockedByBattleFlag || lockedByUnitFlagsOnly || readyUpgrade || posBlockedUpgrade;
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
                    HealthRatio = hasDamaged ? 0.91f : 1f,
                    Upkeep = 120f,
                    UpkeepExact = 120m,
                    CanMoveOnWater = true,
                    IsAutoExplore = false,
                    GoToDestinationTileIndex = -1,
                    GoToDestinationTurn = -1,
                    IsLocked = lockedByBattleFlag,
                    OwnCondition = new OwnArmyConditionDto { IsLockedByBattle = lockedByBattleFlag ? true : (lockedByUnitFlagsOnly ? null : false) },
                    Units = units
                });
            }

            // Add 6 own squadrons (34 aircraft) + 6 visible foreign armies + 1 active battle for realistic T356 load.
            view.Military.AirportTileIndices.AddRange(new[] { 1010, 1220, 1430, 1640 });
            view.Military.MissileSiloTileIndices.AddRange(new[] { 1944, 969, 972 });
            for (int s = 0; s < 6; s++)
            {
                var planes = Enumerable.Range(0, s == 0 ? 9 : 5).Select(i => new UnitCompleteState
                {
                    UnitGuid = (ulong)(43000 + s * 10 + i),
                    DefinitionName = "AirUnit_Era6_Common_MultiRoleFighters",
                    LocalizedName = "Multirole Fighter",
                    CombatStrength = 77f, CombatStrengthExact = 77m,
                    HealthRatio = (s == 0 && i == 0) ? 0.7f : 1f,
                    AttackRange = 20f,
                    IsPatrolling = s == 0 && i == 1
                }).ToList();
                view.Military.OwnSquadrons.Add(new SquadronCompleteState
                {
                    SquadronGuid = (ulong)(43600 + s), OwnerEmpireIndex = 0, Column = 20 + s * 4, Row = 12, TerritoryIndex = 3,
                    SquadronState = "Idle", CombatStrength = 77f, AttackRange = 20f, MovementRatio = 1f, MovementRatioExact = 1m,
                    UnitCount = planes.Count, OwnRosterVerified = true, Units = planes
                });
            }
            for (int f = 0; f < 6; f++)
            {
                view.Military.VisibleForeignArmies.Add(new ArmyCompleteState
                {
                    ArmyGuid = (ulong)(90000 + f), OwnerEmpireIndex = 1, Column = 50 + f, Row = 20, TerritoryIndex = 14,
                    CombatStrength = 340f, HealthRatio = 1f, Domain = "Land",
                    Units = Enumerable.Range(0, 4).Select(k => new UnitCompleteState { UnitGuid = (ulong)(91000 + f * 10 + k) }).ToList()
                });
            }

            string overview = EnginePanelInspector.InspectPanel(view, "military", null);
            Assert(overview.Length < 15000,
                $"Realistic 27-army + 6-squadron + 6-foreign-army T356 military overview must fit strictly <15,000 chars on 1 single page (actual len={overview.Length}):\n{overview}");
            Assert(overview.Contains("*Inspect per-unit IDs/stats/upgrades via `military/<armyId>`", StringComparison.Ordinal) &&
                   overview.Contains("Units=8 [4x Medium Tank, 2x Rifles, 1x Anti-Tank Gun, 1x Siege Artillery; 2 damaged]", StringComparison.Ordinal) &&
                   overview.Contains("Units=8 [4x Medium Tank, 2x Rifles, 1x Anti-Tank Gun, 1x Siege Artillery]", StringComparison.Ordinal) &&
                   !overview.Contains("Units: [`26000`:", StringComparison.Ordinal),
                $"Compact 27-army overview must collapse inline unit rosters to crisp composition summaries with damaged counts and top drill-down hint:\n{overview}");
            Assert(overview.Contains("Upgrade=LockedByBattle (4 units)", StringComparison.Ordinal) &&
                   overview.Contains("InstantHeal=LockedByBattle (2 units)", StringComparison.Ordinal) &&
                   overview.Contains("Upgrade=Ready (4 units, Cost=4800 Money)", StringComparison.Ordinal) &&
                   overview.Contains("Upgrade=Unavailable (UpgradeUnavailableAtPosition) (4 units, Cost=4800 Money)", StringComparison.Ordinal) &&
                   !overview.Contains("Upgrade=`Per unit ·", StringComparison.Ordinal),
                $"Compact 27-army overview must collapse battle-locked & multi-unit upgrade/heal lists cleanly:\n{overview}");
            Assert(overview.Contains("Units=9 [9x Multirole Fighter; 1 damaged; 1 patrolling]", StringComparison.Ordinal),
                $"Compact overview must also collapse multi-aircraft squadron unit lists cleanly:\n{overview}");

            // Focused single-army drill-down military/<armyId> MUST preserve full per-unit roster, IDs, stats & Per-unit care!
            string focused = EnginePanelInspector.InspectPanel(view, "military", "25000");
            Assert(focused.Contains("Units: [`26000`:", StringComparison.Ordinal) &&
                   focused.Contains("Upgrade=`Per unit ·", StringComparison.Ordinal) &&
                   focused.Contains("### Unit details", StringComparison.Ordinal),
                $"Focused military/<armyId> must preserve full per-unit IDs, stats, and Per-unit upgrade details:\n{focused}");
        });

        run("DeepR9B-4: Small (<6 armies) military overview preserves full inline unit rosters and Per-unit upgrade rows verbatim", () =>
        {
            var view = BuildBaseEra1View();
            view.Meta.BridgeVersion = "0.6.17";
            view.Meta.EmpireIndex = 0;
            view.Meta.Turn = 40;
            view.Military.OwnArmies.Clear();

            for (int a = 0; a < 5; a++)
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
                    IsLocked = a == 0,
                    OwnCondition = new OwnArmyConditionDto { IsLockedByBattle = a == 0 },
                    Units = new List<UnitCompleteState>
                    {
                        new()
                        {
                            UnitGuid = (ulong)(6000 + a * 2), DefinitionName = "Unit_Era2_Swordsmen", LocalizedName = "Swordsmen",
                            CombatStrength = 30f, HealthRatio = 1f, MovementRatio = 1f, LandSpeed = 4f,
                            HasUpgrade = true, UpgradeDefinitionName = "Unit_Era3_Halberdiers", CanUpgradeNow = false,
                            UpgradeCostExact = 250m, UpgradeFailureFlags = a == 0 ? "ArmyLockedByBattle" : "InsufficientMoney"
                        },
                        new()
                        {
                            UnitGuid = (ulong)(6001 + a * 2), DefinitionName = "Unit_Era2_Archers", LocalizedName = "Archers",
                            CombatStrength = 25f, HealthRatio = 1f, MovementRatio = 1f, LandSpeed = 4f
                        }
                    }
                });
            }

            string smallOverview = EnginePanelInspector.InspectPanel(view, "military", null);
            Assert(smallOverview.Contains("Units: [`6000`:", StringComparison.Ordinal) &&
                   smallOverview.Contains("Upgrade=`Per unit · 6000 → Unit_Era3_Halberdiers", StringComparison.Ordinal) &&
                   !smallOverview.Contains("Upgrade=LockedByBattle (", StringComparison.Ordinal),
                $"Small (<6 armies) military overview must stay 100% verbatim for existing Patrol/DynamicMilitary/V069 tests:\n{smallOverview}");
        });

        run("DeepR9B-5: military/late_war names grouped own fortification districts (up to 4 + '+K more'), preserves <12KB T356 budget, handles CJK/long wonder names, and stays backward-compatible without built districts", () =>
        {
            var view = BuildBaseEra1View();
            view.Meta.Turn = 356;
            view.Meta.EmpireIndex = 0;
            view.Settlements.Clear();

            var survList = new List<SettlementSurveillanceDto>();
            var distList = new List<DistrictCombatDetailDto>();

            // City 1: Assur with 3 Holy Sites (incl. CJK localized Holy Site + long Wonder title), 6 AA=100 fortified districts, 2 AA=60 districts, 1 ransacked outlier.
            var assurBuilt = new List<DistrictCompleteState>
            {
                new() { DistrictGuid = 1453UL, DefinitionName = "Extension_Base_HolySite", LocalizedName = "Holy Site", TileIndex = 101 },
                new() { DistrictGuid = 2476UL, DefinitionName = "Extension_Base_HolySite", LocalizedName = "圣地", TileIndex = 102 },
                new() { DistrictGuid = 8956UL, DefinitionName = "Extension_Wonder_LadyMaryOfZion", LocalizedName = "Church of Our Lady Mary of Zion", TileIndex = 103 },
                new() { DistrictGuid = 3001UL, DefinitionName = "Extension_Base_Garrison", LocalizedName = "Garrison", TileIndex = 104 },
                new() { DistrictGuid = 3002UL, DefinitionName = "Extension_Base_Garrison", LocalizedName = "Garrison", TileIndex = 105 },
                new() { DistrictGuid = 3003UL, DefinitionName = "Extension_Base_MainPlaza", LocalizedName = "Main Plaza", TileIndex = 106 },
                new() { DistrictGuid = 3004UL, DefinitionName = "Extension_Base_Citadel", LocalizedName = "Citadel", TileIndex = 107 },
                new() { DistrictGuid = 3005UL, DefinitionName = "Extension_Base_Garrison", LocalizedName = "Garrison", TileIndex = 108 },
                new() { DistrictGuid = 3006UL, DefinitionName = "Extension_Base_Garrison", LocalizedName = "Garrison", TileIndex = 109 },
                new() { DistrictGuid = 3101UL, DefinitionName = "Extension_Base_Airfield", LocalizedName = "Airfield", TileIndex = 110 },
                new() { DistrictGuid = 3102UL, DefinitionName = "Extension_Base_MissileSilo", LocalizedName = "Missile Silo", TileIndex = 111 },
                new() { DistrictGuid = 3999UL, DefinitionName = "Extension_Base_Garrison", LocalizedName = "Garrison", TileIndex = 112 }
            };
            view.Settlements.Add(new SettlementCompleteState { SettlementGuid = 4001UL, Name = "Assur", Status = "City", MainTerritoryIndex = 1, Districts = assurBuilt });
            survList.Add(new SettlementSurveillanceDto { SettlementGuid = 4001UL, IsManipulated = false, CrisisActive = false, });

            foreach (ulong holyId in new[] { 1453UL, 2476UL, 8956UL })
            {
                distList.Add(new DistrictCombatDetailDto
                {
                    SettlementGuid = 4001UL, DistrictGuid = holyId, TileIndex = 101,
                    FortificationHealthRatioExact = 1m, FortificationBonusExact = 0m, AntiAirCombatStrengthExact = 0m,
                    BombardmentDamageMultiplierExact = 1m, HasTrainStation = false, AllowsShipping = false, IsHolySite = true,
                    IsOwnedByViewer = true, DistrictStatus = "Normal", InactiveFlags = "None"
                });
            }
            for (ulong id = 3001UL; id <= 3006UL; id++)
            {
                distList.Add(new DistrictCombatDetailDto
                {
                    SettlementGuid = 4001UL, DistrictGuid = id, TileIndex = (int)(104 + (id - 3001UL)),
                    FortificationHealthRatioExact = 1m, FortificationBonusExact = 20m, AntiAirCombatStrengthExact = 100m,
                    BombardmentDamageMultiplierExact = 0.75m, HasTrainStation = false, AllowsShipping = false, IsHolySite = false,
                    FortificationHealthRegenExact = 0.5m, IsOwnedByViewer = true, DistrictStatus = "Normal", InactiveFlags = "None"
                });
            }
            foreach (ulong aa60Id in new[] { 3101UL, 3102UL })
            {
                distList.Add(new DistrictCombatDetailDto
                {
                    SettlementGuid = 4001UL, DistrictGuid = aa60Id, TileIndex = 110,
                    FortificationHealthRatioExact = 1m, FortificationBonusExact = 10m, AntiAirCombatStrengthExact = 60m,
                    BombardmentDamageMultiplierExact = 0.85m, HasTrainStation = false, AllowsShipping = false, IsHolySite = false,
                    IsOwnedByViewer = true, DistrictStatus = "Normal", InactiveFlags = "None"
                });
            }
            distList.Add(new DistrictCombatDetailDto
            {
                SettlementGuid = 4001UL, DistrictGuid = 3999UL, TileIndex = 112,
                FortificationHealthRatioExact = 0.45m, FortificationBonusExact = 20m, AntiAirCombatStrengthExact = 100m,
                BombardmentDamageMultiplierExact = 0.75m, HasTrainStation = false, AllowsShipping = false, IsHolySite = false,
                IsOwnedByViewer = true, DistrictStatus = "Ransacked", InactiveFlags = "None"
            });

            // Cities 2..9: 8 more named cities x 12 districts each; City 10 has NO built Districts list (backward-compat test!).
            ulong nextGuid = 50000UL;
            for (int c = 2; c <= 10; c++)
            {
                ulong cityGuid = (ulong)(4000 + c);
                var built = new List<DistrictCompleteState>();
                for (int d = 0; d < 10; d++)
                {
                    ulong dg = nextGuid++;
                    if (c <= 9)
                        built.Add(new DistrictCompleteState { DistrictGuid = dg, DefinitionName = "Extension_Base_Garrison", LocalizedName = "Garrison", TileIndex = c * 100 + d });
                    distList.Add(new DistrictCombatDetailDto
                    {
                        SettlementGuid = cityGuid, DistrictGuid = dg, TileIndex = c * 100 + d,
                        FortificationHealthRatioExact = 1m, FortificationBonusExact = 20m, AntiAirCombatStrengthExact = 100m,
                        BombardmentDamageMultiplierExact = 0.75m, HasTrainStation = false, AllowsShipping = false, IsHolySite = false,
                        FortificationHealthRegenExact = 0.5m, IsOwnedByViewer = true, DistrictStatus = "Normal", InactiveFlags = "None"
                    });
                }
                for (int b = 0; b < 3; b++)
                {
                    distList.Add(new DistrictCombatDetailDto
                    {
                        SettlementGuid = cityGuid, DistrictGuid = nextGuid++, TileIndex = c * 100 + 30 + b,
                        FortificationHealthRatioExact = 0m, FortificationBonusExact = 0m, AntiAirCombatStrengthExact = 0m,
                        BombardmentDamageMultiplierExact = 1m, HasTrainStation = false, AllowsShipping = false, IsHolySite = false,
                        IsOwnedByViewer = true, DistrictStatus = "Normal", InactiveFlags = "None"
                    });
                }
                view.Settlements.Add(new SettlementCompleteState { SettlementGuid = cityGuid, Name = $"City_{c:00}", Status = "City", MainTerritoryIndex = c, Districts = built });
                survList.Add(new SettlementSurveillanceDto { SettlementGuid = cityGuid, IsManipulated = false, CrisisActive = false, });
            }

            view.LateWarTelemetry = new LateWarTelemetryDto
            {
                ViewerEmpireIndex = 0,
                Turn = 356,
                SandboxFrame = 3560,
                OwnAirInfrastructure = new OwnAirInfrastructureDto { AirFieldsInProgressCount = 0 },
                TerritoryAirPatrols = Enumerable.Range(1, 20).Select(t => new TerritoryAirPatrolDto
                {
                    TerritoryIndex = t, PatrollingUnitCount = 1, OwnPatrollingUnitGuids = t <= 6 ? new List<ulong> { (ulong)(44580 + t) } : new List<ulong>(), ForeignPatrollingUnitCount = 0
                }).ToList(),
                OwnArmyStealthDetails = Enumerable.Range(1, 27).Select(i => new ArmyStealthDetailDto
                {
                    ArmyGuid = (ulong)(7100 + i), UncoveredCauseFlags = "NoUnitsCanBeStealth", IsWatchingCity = false, IsDecoy = false,
                }).ToList(),
                OwnUnitAttritionDetails = Enumerable.Range(1, 40).Select(i => new UnitAttritionDetailDto
                {
                    UnitGuid = (ulong)(8000 + i), OwnerCollectionGuid = (ulong)(7101 + (i % 15)), HitpointsExact = i <= 37 ? 100m : 72m,
                    TrespassingDamageExact = 0m, LostAtSeaDamageExact = 0m, SpyHuntDamageExact = 0m, MoneyOnDisbandExact = 0m, IsStealthForBattle = false
                }).ToList(),
                OwnSettlementSurveillance = survList,
                DistrictCombatDetails = distList
            };

            var compact = LiveLateTelemetryPanel.ReadLateTelemetry(view, "military", "late_war", null);
            Assert(compact.Succeeded &&
                   compact.Feedback.StartsWith("[Panel page 1/1]", StringComparison.Ordinal) &&
                   compact.Feedback.Length < 12000,
                $"10-city T356 military/late_war with named district groups must fit 1 page strictly <12,000 chars (len={compact.Feedback.Length}):\n{compact.Feedback}");
            Assert(compact.Feedback.Contains("3x [", StringComparison.Ordinal) &&
                   compact.Feedback.Contains("(1453)", StringComparison.Ordinal) &&
                   compact.Feedback.Contains("(2476)", StringComparison.Ordinal) &&
                   compact.Feedback.Contains("LadyMaryOfZion(8956)] (FortHP=`1`, FortBonus=`0`, AntiAir=`0`, BombardMult=`1`, Rail=`false`, Shipping=`false`, HolySite=`true`)", StringComparison.Ordinal) &&
                   !compact.Feedback.Contains("圣地", StringComparison.Ordinal),
                $"Assur HolySite group must surface all 3 district short names+IDs without leaking CJK or overly long titles:\n{compact.Feedback}");
            Assert(compact.Feedback.Contains("6x [Garrison(3001), Garrison(3002), ", StringComparison.Ordinal) &&
                   compact.Feedback.Contains("(3003), ", StringComparison.Ordinal) &&
                   compact.Feedback.Contains("(3004), +2 more] (FortHP=`1`, FortBonus=`20`, AntiAir=`100`", StringComparison.Ordinal) &&
                   !compact.Feedback.Contains("(3005)", StringComparison.Ordinal) &&
                   !compact.Feedback.Contains("(3006)", StringComparison.Ordinal) &&
                   compact.Feedback.Contains("2x [", StringComparison.Ordinal) &&
                   compact.Feedback.Contains("(3101), Missile Silo(3102)] (FortHP=`1`, FortBonus=`10`, AntiAir=`60`", StringComparison.Ordinal) &&
                   compact.Feedback.Contains("Outlier District `3999` @ tile=`112` [Garrison]:", StringComparison.Ordinal),
                $"Grouped rows must cap at 4 names + '+K more', distinguish AntiAir=60 vs 100 districts, and label outlier districts:\n{compact.Feedback}");
            Assert(compact.Feedback.Contains("City_10 (`settlementId=4010`), 10 fortified/special): 10x (FortHP=`1`, FortBonus=`20`, AntiAir=`100`", StringComparison.Ordinal),
                $"City without populated Settlements.Districts must remain backward-compatible with bare '10x (FortHP=...)' format:\n{compact.Feedback}");
        });

        run("DeepR9B-6: Round 9B owned files stay <= 980 lines with zero LocalEmpire references", () =>
        {
            string[] ownedFiles =
            {
                "src/HumankindArena.CliHost/Panels/AirProduction.cs",
                "src/HumankindArena.CliHost/Panels/MilitaryAndDiplomacyPanels.cs",
                "src/HumankindArena.CliHost/Panels/LateWarTelemetryPanels.Compact.cs",
                "src/HumankindArena.Orchestrator/Tests/DeepRound09BMilitaryOverviewAirLateWarTests.cs"
            };
            foreach (string path in ownedFiles)
            {
                Assert(V065FileExists(path), $"Round 9B file missing: {path}");
                int lines = V065LineCount(path);
                Assert(lines > 0 && lines <= 980, $"Round 9B file {path} has {lines} lines (limit <= 980).");
                if (!path.EndsWith("Tests.cs", StringComparison.Ordinal))
                {
                    string code = V065Code(path);
                    Assert(!code.Contains("LocalEmpire", StringComparison.OrdinalIgnoreCase),
                        $"Round 9B panel file {path} must contain ZERO LocalEmpire references.");
                }
            }
        });
    }
}
