using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    public static void RunDeepRound08BTests(Action<string, Action> run)
    {
        run("DeepR8B-1: Siege WaitTurn battle panel fixes bogus Ranged tag on Tanks/APCs/Commandos, Round=0 Siege prep, BuiltSiegeEngines clarification, and Retreat/Surrender/Abandon guidance", () =>
        {
            var freshUnit = new BattleReportUnitDto();
            Assert(freshUnit.UnitClassName == null,
                "BattleReportUnitDto.UnitClassName must default strictly to null.");

            var view = BuildBaseEra1View();
            view.Meta.BridgeVersion = "0.6.17";
            view.Meta.EmpireIndex = 0;
            view.Meta.Turn = 356;
            view.Meta.WorldWidth = 100;
            view.Meta.WorldHeight = 50;
            view.Meta.KnownFameStandings = new List<FameStandingDto>
            {
                new() { EmpireIndex = 0, EmpireName = "Turks", IsSelf = true },
                new() { EmpireIndex = 1, EmpireName = "Japanese", IsSelf = false }
            };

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
                    CanRetreatNow = false,
                    CanSurrenderNow = true,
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
                    Units = new List<BattleReportUnitDto>
                    {
                        new()
                        {
                            BattleUnitGuid = 46001UL, UnitGuid = 46101UL, ArmyGuid = 45100UL, EmpireIndex = 0,
                            DefinitionName = "Unit_Era6_Common_MainBattleTank", LocalizedName = "Main Battle Tanks",
                            UnitClassName = "UnitClass_HeavyCavalry",
                            BattleUnitState = "BeforeBattle", IsUndeployed = true, IsVisibleToViewer = true,
                            HealthRatio = 1f, HealthMax = 100f, IsRangedUnit = true,
                            ViewerTurn = new BattleViewerUnitTurnDto { AttackRange = 4f, IgnoreLineOfSight = false, IsBreachUnit = false }
                        },
                        new()
                        {
                            BattleUnitGuid = 46002UL, UnitGuid = 46102UL, ArmyGuid = 45100UL, EmpireIndex = 0,
                            DefinitionName = "Unit_Era6_Common_ArmoredPersonnelCarrier", LocalizedName = "Armored Personnel Carrier",
                            UnitClassName = "UnitClass_HeavyCavalry",
                            BattleUnitState = "BeforeBattle", IsUndeployed = true, IsVisibleToViewer = true,
                            HealthRatio = 1f, HealthMax = 100f, IsRangedUnit = true,
                            ViewerTurn = new BattleViewerUnitTurnDto { AttackRange = 4f, IgnoreLineOfSight = false, IsBreachUnit = false }
                        },
                        new()
                        {
                            BattleUnitGuid = 46003UL, UnitGuid = 46103UL, ArmyGuid = 45100UL, EmpireIndex = 0,
                            DefinitionName = "Unit_Era6_Common_Commandos", LocalizedName = "Commandos",
                            UnitClassName = "UnitClass_Gunner",
                            BattleUnitState = "BeforeBattle", IsUndeployed = true, IsVisibleToViewer = true,
                            HealthRatio = 1f, HealthMax = 100f, IsRangedUnit = true,
                            ViewerTurn = new BattleViewerUnitTurnDto { AttackRange = 4f, IgnoreLineOfSight = false, IsBreachUnit = false }
                        },
                        new()
                        {
                            BattleUnitGuid = 46060UL, UnitGuid = 46160UL, ArmyGuid = 45100UL, EmpireIndex = 0,
                            DefinitionName = "Unit_Era5_Common_SiegeArtillery", LocalizedName = "Siege Artillery",
                            UnitClassName = "UnitClass_Siege",
                            BattleUnitState = "BeforeBattle", IsUndeployed = true, IsVisibleToViewer = true,
                            HealthRatio = 1f, HealthMax = 100f, IsRangedUnit = true,
                            ViewerTurn = new BattleViewerUnitTurnDto { AttackRange = 6f, IgnoreLineOfSight = true, IsBreachUnit = true }
                        },
                        new()
                        {
                            // Legacy row with no UnitClassName or AttackRange reading: must still avoid bare " Ranged".
                            BattleUnitGuid = 46099UL, UnitGuid = 46199UL, ArmyGuid = 45100UL, EmpireIndex = 0,
                            DefinitionName = "Unit_Legacy", LocalizedName = "Legacy Unit",
                            BattleUnitState = "BeforeBattle", IsUndeployed = true, IsVisibleToViewer = true,
                            HealthRatio = 1f, HealthMax = 100f, IsRangedUnit = true
                        }
                    }
                }
            };
            view.Military.ActiveBattles.Add(battle);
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
                SettlementFortificationExact = 85m,
                SiegeWorksStock = 0f,
                SiegeWorksNet = 12f,
                SiegeWorksMax = 40f,
                SiegeEnginesCount = 0,
                CurrentMilitiaCount = 6,
                MilitiaMaximumSize = 6f,
                BesiegersCombatStrength = 2001f,
                BesiegersCombatStrengthExact = 2001m,
                DefendersCombatStrength = 409f,
                DefendersCombatStrengthExact = 409m,
                SiegeDataSource = "L1",
                SiegeDataStale = false,
                IsVisibleToViewer = true
            });

            string rendered = EnginePanelInspector.InspectPanel(view, "military", "battle:45641");
            Assert(rendered.Contains("Round=not started (Siege prep / WaitTurn; max tactical rounds=18)", StringComparison.Ordinal) &&
                   !rendered.Contains("Round=`unknown/18`", StringComparison.Ordinal) &&
                   !rendered.Contains("Round=unknown/18", StringComparison.Ordinal),
                $"Siege WaitTurn must render Round=not started (Siege prep / WaitTurn; max tactical rounds=18) instead of unknown/18:\n{rendered}");
            Assert(rendered.Contains("BuiltSiegeEngines=`0` (from SiegeWorks; separate from army artillery units)", StringComparison.Ordinal),
                $"Siege header must clarify BuiltSiegeEngines=0 is constructed from SiegeWorks and separate from army artillery:\n{rendered}");
            Assert(rendered.Contains("Phase eligibility: Retreat=False Surrender=True", StringComparison.Ordinal) &&
                   rendered.Contains("siege_command(battleId=\"45641\", action=<continue|abandon>)", StringComparison.Ordinal) &&
                   !rendered.Contains("Round=0", StringComparison.Ordinal) &&
                   !rendered.Contains("action=\"sortie\"", StringComparison.Ordinal),
                $"Show actual besieger choices, not all roles or an invented round:\n{rendered}");
            Assert(!rendered.Contains(" Ranged Undeployed", StringComparison.Ordinal) &&
                   !rendered.Contains(" Ranged", StringComparison.Ordinal) &&
                   rendered.Contains("Class=HeavyCavalry Range=4 DirectFire Undeployed", StringComparison.Ordinal) &&
                   rendered.Contains("Class=Gunner Range=4 DirectFire Undeployed", StringComparison.Ordinal) &&
                   rendered.Contains("Class=Siege Range=6 IndirectFire Breach Undeployed", StringComparison.Ordinal) &&
                   rendered.Contains("Range>1 Undeployed", StringComparison.Ordinal),
                $"Modern units with AttackRange>1 must render true UnitClass/Range/fire mode instead of bogus Ranged tag:\n{rendered}");

            // Non-Siege states preserve exact native unknown / active round semantics.
            var unstack = new BattleCompleteState { BattleState = "Unstack", CurrentRound = -1, MaximumRoundCount = 5 };
            Assert(EnginePanelInspector.FormatBattleRoundTag(unstack) == "Round=`unknown/5`",
                $"Non-Siege Unstack with CurrentRound=-1 must keep unknown/5, got: {EnginePanelInspector.FormatBattleRoundTag(unstack)}");
            var active = new BattleCompleteState { BattleState = "ContenderRound", CurrentRound = 2, MaximumRoundCount = 10 };
            Assert(EnginePanelInspector.FormatBattleRoundTag(active) == "Round=`2/10`",
                $"Active ContenderRound must keep Round=`2/10`, got: {EnginePanelInspector.FormatBattleRoundTag(active)}");
        });

        run("DeepR8B-2: battle:<id>:targets during Siege/WaitTurn emits crisp compact header (<500 chars) instead of duplicating 2KB siege header", () =>
        {
            var view = BuildBaseEra1View();
            view.Meta.EmpireIndex = 0;
            view.Meta.Turn = 356;
            view.Meta.WorldWidth = 100;
            view.Meta.WorldHeight = 50;

            view.Military.ActiveBattles.Add(new BattleCompleteState
            {
                BattleGuid = 45641UL,
                BattleType = "Siege",
                BattleState = "Siege",
                CurrentRound = null,
                MaximumRoundCount = 18,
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
                    ForceAIControl = false,
                    AutoDeploy = false,
                    CanConfirmNow = false,
                    CanRequestInstantResolveNow = false,
                    CanContinueSiegeNow = true,
                    CanAbandonSiegeNow = true
                },
                Report = new BattleReportDto { Available = true, RoundCount = -1, SupportRosterAvailable = true }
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
                SiegeWorksMax = 40f,
                SiegeWorksNet = 10f,
                SiegeEnginesCount = 0,
                CurrentMilitiaCount = 6,
                MilitiaMaximumSize = 6f,
                SiegeDataSource = "L1",
                IsVisibleToViewer = true
            });

            string targets = EnginePanelInspector.InspectPanel(view, "military", "battle:45641:targets");
            Assert(targets.Length < 500,
                $"battle:45641:targets during Siege/WaitTurn must stay compact (<500 chars, got {targets.Length}):\n{targets}");
            Assert(targets.Contains("Kyoto", StringComparison.Ordinal) &&
                   targets.Contains("cityId=8801", StringComparison.Ordinal) &&
                   targets.Contains("Round=not started (Siege prep / WaitTurn; max tactical rounds=18)", StringComparison.Ordinal) &&
                   targets.Contains("No live tactical round targets exist yet in Siege/WaitTurn", StringComparison.Ordinal) &&
                   targets.Contains("siege_command(battleId=\"45641\"", StringComparison.Ordinal),
                $"battle:45641:targets must show compact siege summary and siege_command guidance:\n{targets}");
            Assert(!targets.Contains("SiegeWorks=", StringComparison.Ordinal) &&
                   !targets.Contains("WallHP=", StringComparison.Ordinal) &&
                   !targets.Contains("Game validators |", StringComparison.Ordinal) &&
                   !targets.Contains("Own AI control=", StringComparison.Ordinal),
                $"battle:45641:targets must NOT dump the full 2KB siege header / validator block:\n{targets}");

            // Seat isolation: non-participant viewer E2 must be rejected.
            view.Meta.EmpireIndex = 2;
            string foreignTargets = EnginePanelInspector.InspectPanel(view, "military", "battle:45641:targets");
            Assert(foreignTargets.Contains("No matching participant battle", StringComparison.Ordinal),
                $"Non-participant viewer must be denied battle:targets:\n{foreignTargets}");
        });

        run("DeepR8B-3: squadron:<id> and T356-scale military/air collapse identical aircraft units, keep damaged/patrolling distinct, and stay <12KB", () =>
        {
            var view = BuildBaseEra1View();
            view.Meta.EmpireIndex = 0;
            view.Meta.Turn = 356;
            view.Meta.WorldWidth = 100;
            view.Meta.WorldHeight = 50;
            view.Economy.MoneyStock = 25000f;
            view.Settlements.Clear();
            view.Military.OwnSquadrons.Clear();
            view.Technology.AllTechnologies.Clear();

            // Squadron 43662: 7 identical Multirole Fighters + 1 damaged + 1 patrolling.
            var sqUnits = new List<UnitCompleteState>();
            for (int i = 0; i < 7; i++)
            {
                sqUnits.Add(new UnitCompleteState
                {
                    UnitGuid = (ulong)(43663 + i),
                    DefinitionName = "AirUnit_Era6_Common_MultiRoleFighters",
                    LocalizedName = "Multirole Fighter",
                    HealthRatio = 1f,
                    MovementRatio = 1f,
                    MovementRatioExact = 1m,
                    CombatStrength = 77f,
                    CombatStrengthExact = 77m,
                    AttackRange = 20f,
                    VisionRange = 10f,
                    Upkeep = 15f,
                    UpkeepExact = 15m,
                    VeterancyLevel = 0f,
                    Experience = 0f,
                    IsPatrolling = false,
                    OwnAbilityTags = new List<string> { "AirStrike", "Interceptor" },
                    Operations = new UnitOperationsDto { FlightState = "Idle", StrikeRadius = 2f, BombardPerTurn = 1f, HealthRegen = 0.1f }
                });
            }
            sqUnits.Add(new UnitCompleteState
            {
                UnitGuid = 43670UL,
                DefinitionName = "AirUnit_Era6_Common_MultiRoleFighters",
                LocalizedName = "Multirole Fighter",
                HealthRatio = 0.6f,
                MovementRatio = 1f,
                MovementRatioExact = 1m,
                CombatStrength = 77f,
                CombatStrengthExact = 77m,
                AttackRange = 20f,
                VisionRange = 10f,
                Upkeep = 15f,
                UpkeepExact = 15m,
                VeterancyLevel = 0f,
                Experience = 0f,
                IsPatrolling = false,
                OwnAbilityTags = new List<string> { "AirStrike", "Interceptor" },
                Operations = new UnitOperationsDto { FlightState = "Idle", StrikeRadius = 2f, BombardPerTurn = 1f, HealthRegen = 0.1f }
            });
            sqUnits.Add(new UnitCompleteState
            {
                UnitGuid = 43671UL,
                DefinitionName = "AirUnit_Era6_Common_MultiRoleFighters",
                LocalizedName = "Multirole Fighter",
                HealthRatio = 1f,
                MovementRatio = 1f,
                MovementRatioExact = 1m,
                CombatStrength = 77f,
                CombatStrengthExact = 77m,
                AttackRange = 20f,
                VisionRange = 10f,
                Upkeep = 15f,
                UpkeepExact = 15m,
                VeterancyLevel = 0f,
                Experience = 0f,
                IsPatrolling = true,
                OwnAbilityTags = new List<string> { "AirStrike", "Interceptor" },
                Operations = new UnitOperationsDto { FlightState = "Patrolling", StrikeRadius = 2f, BombardPerTurn = 1f, HealthRegen = 0.1f }
            });

            view.Military.OwnSquadrons.Add(new SquadronCompleteState
            {
                SquadronGuid = 43662UL,
                OwnerEmpireIndex = 0,
                Column = 44,
                Row = 19,
                TileIndex = 19 * 100 + 44,
                SquadronState = "Idle",
                LeaderUnitDefinitionName = "AirUnit_Era6_Common_MultiRoleFighters",
                UnitCount = sqUnits.Count,
                OwnRosterVerified = true,
                IsLockedByBattle = false,
                IsLockedByAirStrike = false,
                CombatStrength = 77f,
                CombatStrengthExact = 77m,
                AttackRange = 20f,
                HealthRatio = 0.95f,
                MovementRatio = 1f,
                MovementRatioExact = 1m,
                Upkeep = 135f,
                UpkeepExact = 135m,
                Units = sqUnits
            });

            string sqPanel = EnginePanelInspector.InspectPanel(view, "military", "squadron:43662");
            Assert(sqPanel.Contains("- 7x ", StringComparison.Ordinal) &&
                   sqPanel.Contains("[unitIds: 43663, 43664, 43665, 43666, 43667, 43668, 43669]", StringComparison.Ordinal) &&
                   sqPanel.Contains("- unitId=43670 ", StringComparison.Ordinal) &&
                   sqPanel.Contains("HP=60%", StringComparison.Ordinal) &&
                   sqPanel.Contains("- unitId=43671 ", StringComparison.Ordinal) &&
                   sqPanel.Contains("Patrol=True", StringComparison.Ordinal) &&
                   !sqPanel.Contains("- unitId=43663 ", StringComparison.Ordinal),
                $"squadron:43662 must collapse 7 identical fighters into 1 row while keeping damaged/patrolling separate:\n{sqPanel}");

            // Add T356 scale: 5 more squadrons (25 more aircraft), 8 completed air techs, 3 silos, 4 airports, 8 cities x 8 air builds.
            view.Military.MissileSiloTileIndices.AddRange(new[] { 19 * 100 + 44, 9 * 100 + 69, 9 * 100 + 72 });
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
            for (int s = 0; s < 5; s++)
            {
                var members = Enumerable.Range(0, 5).Select(u => new UnitCompleteState
                {
                    UnitGuid = (ulong)(44000 + s * 10 + u),
                    DefinitionName = "AirUnit_Era6_Common_StealthBomber",
                    LocalizedName = "Stealth Bomber",
                    HealthRatio = 1f,
                    MovementRatio = 1f,
                    CombatStrength = 82f,
                    AttackRange = 24f,
                    VisionRange = 10f,
                    Upkeep = 20f,
                    VeterancyLevel = 0f,
                    Experience = 0f,
                    IsPatrolling = false,
                    OwnAbilityTags = new List<string> { "AirStrike" },
                    Operations = new UnitOperationsDto { FlightState = "Idle", StrikeRadius = 2f, BombardPerTurn = 1f }
                }).ToList();
                view.Military.OwnSquadrons.Add(new SquadronCompleteState
                {
                    SquadronGuid = (ulong)(43700 + s),
                    OwnerEmpireIndex = 0,
                    Column = 10 + s * 10,
                    Row = 10 + s * 2,
                    TileIndex = (10 + s * 2) * 100 + (10 + s * 10),
                    SquadronState = "Idle",
                    UnitCount = members.Count,
                    OwnRosterVerified = true,
                    IsLockedByBattle = false,
                    IsLockedByAirStrike = false,
                    CombatStrength = 82f,
                    AttackRange = 24f,
                    HealthRatio = 1f,
                    MovementRatio = 1f,
                    Upkeep = 100f,
                    Units = members
                });
            }
            for (int c = 0; c < 8; c++)
            {
                int airportTile = c < 4 ? view.Military.AirportTileIndices[c] : -1;
                var city = new SettlementCompleteState
                {
                    SettlementGuid = (ulong)(800 + c),
                    Name = $"City_{c}",
                    Status = "City",
                    UnitSpawnSlots = airportTile >= 0
                        ? new List<UnitSpawnSlotDto> { new() { UnitSpawnType = "Air", HasSpawnPoint = true, TileIndex = airportTile } }
                        : new List<UnitSpawnSlotDto>(),
                    AvailableConstructions = new List<AvailableConstructionDto>
                    {
                        new() { DefinitionName = "Extension_Base_Airport", Category = "Air", IsPositionable = true, IsAvailable = true, ProductionCost = 900f, ValidPlacementTilesTotalCount = 4 },
                        new() { DefinitionName = "Extension_Base_MissileSilo", Category = "Missile", IsPositionable = true, IsAvailable = true, ProductionCost = 1100f, ValidPlacementTilesTotalCount = 3 },
                        new() { DefinitionName = "AirUnit_Era6_Common_MultiRoleFighters", Category = "AirUnit", IsPositionable = false, IsAvailable = airportTile >= 0, FailureFlags = airportTile >= 0 ? "None" : "NoAirSpawnPointAvailable", ProductionCost = 1600f, ExactTurnsToBuild = 1 },
                        new() { DefinitionName = "AirUnit_Era6_Common_StealthBomber", Category = "AirUnit", IsPositionable = false, IsAvailable = airportTile >= 0, FailureFlags = airportTile >= 0 ? "None" : "NoAirSpawnPointAvailable", ProductionCost = 2000f, ExactTurnsToBuild = 2 },
                        new() { DefinitionName = "AirUnit_Era6_Common_JetFighter", Category = "AirUnit", IsPositionable = false, IsAvailable = airportTile >= 0, FailureFlags = airportTile >= 0 ? "None" : "NoAirSpawnPointAvailable", ProductionCost = 1200f, ExactTurnsToBuild = 1 },
                        new() { DefinitionName = "AirUnit_Era6_Common_StrategicBomber", Category = "AirUnit", IsPositionable = false, IsAvailable = airportTile >= 0, FailureFlags = airportTile >= 0 ? "None" : "NoAirSpawnPointAvailable", ProductionCost = 1500f, ExactTurnsToBuild = 1 },
                        new() { DefinitionName = "AirUnit_Era6_Common_CruiseMissile", Category = "Missile", IsPositionable = false, IsAvailable = false, FailureFlags = "NoMissileSpawnPointAvailable", ProductionCost = 1000f, ExactTurnsToBuild = 1 },
                        new() { DefinitionName = "AirUnit_Era6_Common_ThermonuclearMissile", Category = "Missile", IsPositionable = false, IsAvailable = false, FailureFlags = "NoMissileSpawnPointAvailable", ProductionCost = 2400f, ExactTurnsToBuild = 2 }
                    }
                };
                view.Settlements.Add(city);
            }

            string airPanel = EnginePanelInspector.InspectPanel(view, "military", "air");
            Assert(airPanel.Length < 12000,
                $"T356-scale military/air (8 cities, 6 squadrons / 34 aircraft, 8 techs) must stay strictly <12KB (len={airPanel.Length}):\n{airPanel}");
            Assert(airPanel.Contains("- 7x ", StringComparison.Ordinal) &&
                   airPanel.Contains("- 5x ", StringComparison.Ordinal) &&
                   airPanel.Contains("Completed (8):", StringComparison.Ordinal) &&
                   airPanel.Contains("Blocked NoMissileSpawnPointAvailable", StringComparison.Ordinal),
                $"T356 military/air must preserve collapsed squadrons, completed tech summary, and spawn diagnostics:\n{airPanel}");
        });

        run("DeepR8B-4: nuclear:<squadronId> explains UnitAbility_NuclearStrike on SelectionDontHaveAbility and lists live viewer MissileSiloTileIndices with seat isolation", () =>
        {
            var view = BuildBaseEra1View();
            view.Meta.EmpireIndex = 0;
            view.Meta.Turn = 356;
            view.Meta.WorldWidth = 100;
            view.Meta.WorldHeight = 50;
            view.Military.MissileSiloTileIndices.AddRange(new[] { 19 * 100 + 44, 9 * 100 + 69, 9 * 100 + 72 });
            view.Military.OwnSquadrons.Add(new SquadronCompleteState
            {
                SquadronGuid = 43662UL,
                OwnerEmpireIndex = 0,
                Column = 44,
                Row = 19,
                TileIndex = 19 * 100 + 44,
                UnitCount = 1,
                OwnRosterVerified = true,
                Units = new List<UnitCompleteState>
                {
                    new() { UnitGuid = 43663UL, DefinitionName = "AirUnit_Era6_Common_MultiRoleFighters", OwnAbilityTags = new List<string> { "AirStrike" } }
                }
            });
            view.Military.OwnSquadrons.Add(new SquadronCompleteState
            {
                SquadronGuid = 49001UL,
                OwnerEmpireIndex = 0,
                Column = 69,
                Row = 9,
                TileIndex = 9 * 100 + 69,
                UnitCount = 1,
                OwnRosterVerified = true,
                Units = new List<UnitCompleteState>
                {
                    new() { UnitGuid = 49002UL, DefinitionName = "AirUnit_Era6_Common_ThermonuclearMissile", OwnAbilityTags = new List<string> { "NuclearStrike" } }
                }
            });
            // Foreign squadron illegally sitting in list must NEVER leak into viewer's guidance.
            view.Military.OwnSquadrons.Add(new SquadronCompleteState
            {
                SquadronGuid = 99999UL,
                OwnerEmpireIndex = 2,
                Column = 72,
                Row = 9,
                TileIndex = 9 * 100 + 72,
                UnitCount = 1,
                OwnRosterVerified = true,
                Units = new List<UnitCompleteState>
                {
                    new() { UnitGuid = 99998UL, DefinitionName = "SecretForeignNuke", OwnAbilityTags = new List<string> { "NuclearStrike" } }
                }
            });

            var noAbilityResp = new NativeCombatQueryResponse
            {
                Selection = new NativeCombatQueryRequest { Viewer = 0, Turn = 356, Kind = CombatPreviewChecks.NuclearReadinessKind, SquadronGuid = 43662UL },
                SandboxFrame = 900,
                Succeeded = true,
                RequestStatus = "Ok",
                NuclearReadiness = new NuclearReadinessPreviewDto
                {
                    SquadronGuid = 43662UL,
                    Units = new List<NuclearReadinessUnitDto>
                    {
                        new() { UnitGuid = 43663UL, CanLaunch = false, FailureFlags = "SelectionDontHaveAbility" }
                    }
                }
            };
            string formatted = NativeCombatPreviewPanels.Format(view, noAbilityResp);
            Assert(formatted.Contains("### Nuclear Capability & Silo Guidance", StringComparison.Ordinal) &&
                   formatted.Contains("UnitAbility_NuclearStrike", StringComparison.Ordinal) &&
                   formatted.Contains("Own Missile Silos (3):", StringComparison.Ordinal) &&
                   formatted.Contains("(44,19) [squadronId=43662(1u)]", StringComparison.Ordinal) &&
                   formatted.Contains("(69,9) [squadronId=49001(1u)]", StringComparison.Ordinal) &&
                   formatted.Contains("(72,9) [empty]", StringComparison.Ordinal) &&
                   formatted.Contains("squadronId=49001 @ (69,9) [unitIds: 49002]", StringComparison.Ordinal) &&
                   !formatted.Contains("99999", StringComparison.Ordinal) &&
                   !formatted.Contains("99998", StringComparison.Ordinal),
                $"nuclear:<id> SelectionDontHaveAbility guidance must explain UnitAbility_NuclearStrike and list viewer silos without leaking foreign squadrons:\n{formatted}");

            // Ready nuclear unit (FailureFlags=None) must NOT emit missing-ability guidance.
            var readyResp = new NativeCombatQueryResponse
            {
                Selection = new NativeCombatQueryRequest { Viewer = 0, Turn = 356, Kind = CombatPreviewChecks.NuclearReadinessKind, SquadronGuid = 49001UL },
                SandboxFrame = 900,
                Succeeded = true,
                RequestStatus = "Ok",
                NuclearReadiness = new NuclearReadinessPreviewDto
                {
                    SquadronGuid = 49001UL,
                    Units = new List<NuclearReadinessUnitDto>
                    {
                        new() { UnitGuid = 49002UL, CanLaunch = true, FailureFlags = "None" }
                    }
                }
            };
            string readyFormatted = NativeCombatPreviewPanels.Format(view, readyResp);
            Assert(!readyFormatted.Contains("Nuclear Capability & Silo Guidance", StringComparison.Ordinal),
                $"Ready nuclear unit must not emit missing-ability guidance:\n{readyFormatted}");
        });

        run("DeepR8B-5: AirProduction cross-references NoMissileSpawnPointAvailable and NoAirSpawnPointAvailable against live viewer silos/airports and occupying squadrons", () =>
        {
            var view = BuildBaseEra1View();
            view.Meta.EmpireIndex = 0;
            view.Meta.Turn = 356;
            view.Meta.WorldWidth = 100;
            view.Meta.WorldHeight = 50;
            view.Settlements.Clear();
            view.Military.OwnSquadrons.Clear();
            view.Technology.AllTechnologies.Clear();

            int siloA = 19 * 100 + 44; // (44,19) in Assur, occupied by own squadron 44001
            int siloB = 9 * 100 + 69;  // (69,9) outside both cities
            int siloC = 9 * 100 + 72;  // (72,9) occupied by foreign squadron (must NOT leak!)
            view.Military.MissileSiloTileIndices.AddRange(new[] { siloA, siloB, siloC });

            view.Military.OwnSquadrons.Add(new SquadronCompleteState
            {
                SquadronGuid = 44001UL, OwnerEmpireIndex = 0, Column = 44, Row = 19, TileIndex = siloA,
                UnitCount = 1, OwnRosterVerified = true,
                Units = new List<UnitCompleteState> { new() { UnitGuid = 44002UL, DefinitionName = "AirUnit_Era6_Common_CruiseMissile" } }
            });
            view.Military.OwnSquadrons.Add(new SquadronCompleteState
            {
                SquadronGuid = 88888UL, OwnerEmpireIndex = 3, Column = 72, Row = 9, TileIndex = siloC,
                UnitCount = 4, OwnRosterVerified = true
            });

            view.Settlements.Add(new SettlementCompleteState
            {
                SettlementGuid = 818UL,
                Name = "Assur",
                Status = "City",
                Districts = new List<DistrictCompleteState>
                {
                    new() { DistrictGuid = 9101UL, DefinitionName = "Extension_Base_MissileSilo", TileIndex = siloA, Status = "Normal" }
                },
                AvailableConstructions = new List<AvailableConstructionDto>
                {
                    new() { DefinitionName = "AirUnit_Era6_Common_CruiseMissile", Category = "Missile", IsPositionable = false, IsAvailable = false, FailureFlags = "NoMissileSpawnPointAvailable", ProductionCost = 1000f }
                }
            });
            view.Settlements.Add(new SettlementCompleteState
            {
                SettlementGuid = 819UL,
                Name = "Nineveh",
                Status = "City",
                AvailableConstructions = new List<AvailableConstructionDto>
                {
                    new() { DefinitionName = "AirUnit_Era6_Common_ThermonuclearMissile", Category = "Missile", IsPositionable = false, IsAvailable = false, FailureFlags = "NoMissileSpawnPointAvailable", ProductionCost = 2400f },
                    new() { DefinitionName = "AirUnit_Era6_Common_MultiRoleFighters", Category = "AirUnit", IsPositionable = false, IsAvailable = false, FailureFlags = "NoAirSpawnPointAvailable", ProductionCost = 1600f }
                }
            });

            string airPanel = EnginePanelInspector.InspectPanel(view, "military", "air");
            Assert(airPanel.Contains("1/3 empire missile silos in city: (44,19)[occupied by squadronId=44001(1u)]; +2 outside city — in-city spawn occupied", StringComparison.Ordinal),
                $"City with occupied silo must report in-city occupying squadron:\n{airPanel}");
            Assert(airPanel.Contains("3 empire missile silos at (44,19)[occ sq=44001(1u); Assur], (69,9), (72,9) — none in this city's territory", StringComparison.Ordinal),
                $"City without silos must cross-reference empire silos and show they are outside this city:\n{airPanel}");
            Assert(airPanel.Contains("Blocked NoAirSpawnPointAvailable (0 empire airfields/airports built)", StringComparison.Ordinal),
                $"City blocked on air spawn with 0 empire airfields must state 0 built:\n{airPanel}");
            Assert(!airPanel.Contains("88888", StringComparison.Ordinal),
                $"AirProduction must never leak foreign-owned squadrons on silo tiles:\n{airPanel}");
        });

        run("DeepR8B-6: Round 8B Bridge/Panel contracts stay <= 980 lines with zero LocalEmpire, EffectMapper, or cross-partial static-init violations", () =>
        {
            string milExtRaw = V065Source("src/HumankindLLMBridge/Extractors/MilitaryAndCombatExtractor.cs");
            string milExtCode = StripCSharpComments(milExtRaw);
            Assert(milExtCode.Contains("PopulateBattleReportUnitClasses", StringComparison.Ordinal) &&
                   milExtCode.Contains("UnitClassName", StringComparison.Ordinal) &&
                   milExtCode.Contains("Databases.GetDatabase<UnitDefinition>(false)", StringComparison.Ordinal),
                "MilitaryAndCombatExtractor.cs must forward live UnitDefinition.UnitClassName onto viewer-visible BattleReportUnitDto rows.");
            Assert(!milExtCode.Contains("LocalEmpire", StringComparison.OrdinalIgnoreCase) &&
                   !milExtCode.Contains("EffectMapper", StringComparison.Ordinal),
                "MilitaryAndCombatExtractor.cs must contain ZERO LocalEmpire or EffectMapper code references.");

            int milLines = V065LineCount("src/HumankindLLMBridge/Extractors/MilitaryAndCombatExtractor.cs");
            Assert(milLines > 0 && milLines <= 970,
                $"MilitaryAndCombatExtractor.cs has {milLines} lines (Round 8B cap <= 970).");

            string extractorsDir = Path.Combine(TestProjectRoot, "src", "HumankindLLMBridge", "Extractors");
            var extractorPartials = Directory.GetFiles(extractorsDir, "MilitaryAndCombatExtractor*.cs")
                .OrderBy(p => p, StringComparer.OrdinalIgnoreCase)
                .Select(p => (Path.GetFileName(p), File.ReadAllText(p)))
                .ToList();
            var violations = FindCrossPartialStaticInitViolations(extractorPartials);
            Assert(violations.Count == 0,
                $"Cross-partial static-init violations found in MilitaryAndCombatExtractor*.cs: {string.Join("; ", violations)}");

            string[] ownedFiles =
            {
                "src/HumankindArena.Contracts/BattleReportModels.cs",
                "src/HumankindLLMBridge/Extractors/MilitaryAndCombatExtractor.cs",
                "src/HumankindArena.CliHost/Panels/BattlePositionAndTelemetry.cs",
                "src/HumankindArena.CliHost/Panels/BattleTurnPanel.cs",
                "src/HumankindArena.CliHost/Panels/FieldOperationsPanel.cs",
                "src/HumankindArena.CliHost/Panels/MilitaryAndDiplomacyPanels.Squadron.cs",
                "src/HumankindArena.CliHost/Panels/AirProduction.cs",
                "src/HumankindArena.CliHost/Panels/NativeCombatPreviewPanels.Extended.cs",
                "src/HumankindArena.Orchestrator/Tests/DeepRound08BBattleSiegeAirNuclearTests.cs"
            };
            foreach (string path in ownedFiles)
            {
                Assert(V065FileExists(path), $"Round 8B file missing: {path}");
                int lines = V065LineCount(path);
                Assert(lines > 0 && lines <= 980, $"Round 8B file {path} has {lines} lines (limit <= 980).");
            }
        });
    }
}
