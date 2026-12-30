using System.Reflection;
using System.Text;
using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    internal static void RunDeepRound01AirStealthDistrictTests(Action<string, Action> Run)
    {
        Run("DeepRound01-1: LateWarTelemetryExtractor.ExtractTerritoryAirPatrols gates foreign patrols on StealthAncillary.IsCollectionInvisible and live visibility", () =>
        {
            string src = V065Code("src/HumankindLLMBridge/Extractors/LateWarTelemetryExtractor.cs");
            string rawSrc = V065Source("src/HumankindLLMBridge/Extractors/LateWarTelemetryExtractor.cs");
            Assert(!src.Contains("LocalEmpire", StringComparison.Ordinal),
                "LateWarTelemetryExtractor.cs must never reference LocalEmpire.");
            Assert(rawSrc.Contains("SimType(\"StealthAncillary\")", StringComparison.Ordinal) &&
                   rawSrc.Contains("\"IsCollectionInvisible\"", StringComparison.Ordinal) &&
                   rawSrc.Contains("Field(UnitCollectionSimType, \"WorldPosition\")", StringComparison.Ordinal),
                "LateWarTelemetryExtractor.cs must bind StealthAncillary.IsCollectionInvisible and UnitCollection.WorldPosition.");

            int start = rawSrc.LastIndexOf("private static List<TerritoryAirPatrolDto> ExtractTerritoryAirPatrols(", StringComparison.Ordinal);
            Assert(start >= 0, "ExtractTerritoryAirPatrols method not found.");
            int end = rawSrc.IndexOf("ExtractDistrictCombatDetails(", start, StringComparison.Ordinal);
            Assert(end > start, "ExtractTerritoryAirPatrols end boundary not found.");
            string body = rawSrc[start..end];

            Assert(body.Contains("ShouldCountForeignAirPatroller(canObservePatroller, ReadForeignCollectionInvisible(col, simMe))", StringComparison.Ordinal) &&
                   body.Contains("MiIsCollectionInvisible.Invoke(null, new[] { col, simMe }) as bool?", StringComparison.Ordinal) &&
                   body.Contains("BuildFullyLiveVisibleTerritories(", StringComparison.Ordinal) &&
                   body.Contains("IsForeignPatrolCollectionTileVisible(", StringComparison.Ordinal) &&
                   body.Contains("ForeignPatrollingUnitCount = exposeForeignCount ? (int?)visibleForeignCount : null", StringComparison.Ordinal) &&
                   body.Contains("PatrollingUnitCount = exposeForeignCount ? (int?)(ownGuids.Count + visibleForeignCount) : null", StringComparison.Ordinal),
                "ExtractTerritoryAirPatrols must gate foreign patrols on full-territory LiveVisible or patroller-tile LiveVisible + StealthAncillary.IsCollectionInvisible (never merely AdminCenterTileIndex) and keep PatrollingUnitCount == own + visibleForeign.");
        });

        Run("DeepRound01-2: SquadronDetailsModels own-only properties default strictly to null and MilitaryAndCombatExtractor gates them strictly on isOwnSq", () =>
        {
            var fresh = new SquadronCompleteState();
            string[] ownProps =
            {
                nameof(SquadronCompleteState.OwnStealthValueExact),
                nameof(SquadronCompleteState.OwnStealthMaxExact),
                nameof(SquadronCompleteState.OwnStealthRegenExact),
                nameof(SquadronCompleteState.OwnTurnsToReplenishStealth),
                nameof(SquadronCompleteState.OwnTurnsToDepleteStealth),
                nameof(SquadronCompleteState.OwnStealthRegenFailures),
                nameof(SquadronCompleteState.OwnUncoveredCauseFlags),
                nameof(SquadronCompleteState.OwnAirfieldDistrictGuid),
                nameof(SquadronCompleteState.OwnAirfieldStatus),
                nameof(SquadronCompleteState.OwnAirfieldInactiveFlags),
                nameof(SquadronCompleteState.OwnPatrolQueuedUnitGuids),
                nameof(SquadronCompleteState.OwnAwakeState)
            };
            foreach (string propName in ownProps)
            {
                PropertyInfo? prop = typeof(SquadronCompleteState).GetProperty(propName, BindingFlags.Public | BindingFlags.Instance);
                Assert(prop != null, $"SquadronCompleteState.{propName} property missing.");
                Assert(prop!.GetValue(fresh) == null, $"SquadronCompleteState.{propName} must default strictly to null.");
            }

            string extSrc = V065Code("src/HumankindLLMBridge/Extractors/MilitaryAndCombatExtractor.cs");
            string rawExtSrc = V065Source("src/HumankindLLMBridge/Extractors/MilitaryAndCombatExtractor.cs");
            Assert(!extSrc.Contains("LocalEmpire", StringComparison.Ordinal),
                "MilitaryAndCombatExtractor.cs must never reference LocalEmpire.");
            Assert(rawExtSrc.Contains("OwnStealthValueExact = isOwnSq ? NativeValue.Exact(sq.StealthValue) : null", StringComparison.Ordinal) &&
                   rawExtSrc.Contains("OwnStealthMaxExact = isOwnSq ? NativeValue.Exact(sq.StealthMax) : null", StringComparison.Ordinal) &&
                   rawExtSrc.Contains("OwnStealthRegenExact = isOwnSq ? NativeValue.Exact(sq.StealthRegen) : null", StringComparison.Ordinal) &&
                   rawExtSrc.Contains("OwnTurnsToReplenishStealth = isOwnSq ? NativeValue.FiniteTurns(sq.NumberOfTurnBeforeStealthReplenished) : null", StringComparison.Ordinal) &&
                   rawExtSrc.Contains("OwnTurnsToDepleteStealth = isOwnSq ? NativeValue.FiniteTurns(sq.NumberOfTurnBeforeStealthDepleted) : null", StringComparison.Ordinal) &&
                   rawExtSrc.Contains("OwnStealthRegenFailures = isOwnSq ? NativeFlags.Describe(sq.StealthRegenFailureFlags) : null", StringComparison.Ordinal) &&
                   rawExtSrc.Contains("OwnUncoveredCauseFlags = isOwnSq ? NativeFlags.Describe(sq.StealthUnitCollectionUncoveredCauseFailureFlags) : null", StringComparison.Ordinal) &&
                   rawExtSrc.Contains("OwnAwakeState = isOwnSq && Enum.IsDefined(typeof(AwakeState), sq.AwakeState)", StringComparison.Ordinal) &&
                   rawExtSrc.Contains("\"AirfieldDistrict\"", StringComparison.Ordinal) &&
                   rawExtSrc.Contains("\"UnitToPatrolEndTurn\"", StringComparison.Ordinal) &&
                   rawExtSrc.Contains("ReadOwnSquadronSimDetails(me.EmpireIndex, sqDto, roster, gameSnap);", StringComparison.Ordinal),
                "MilitaryAndCombatExtractor.cs must populate all own squadron stealth/airfield/patrol-queue/awake fields strictly when isOwnSq is true.");
        });

        Run("DeepRound01-3: MilitaryAndDiplomacyPanels renders own squadron stealth, disrupted airfield warning, patrol queue, Army AttackRange, and BattleExternalSupport EntityName/HealthRatio", () =>
        {
            var view = BuildBaseEra1View();
            view.Meta.EmpireIndex = 0;
            view.Meta.Turn = 240;
            view.Meta.WorldWidth = 30;
            view.Meta.WorldHeight = 20;

            view.Military.OwnArmies.Add(new ArmyCompleteState
            {
                ArmyGuid = 601UL,
                OwnerEmpireIndex = 0,
                Name = "1st Artillery",
                Column = 5,
                Row = 3,
                TileIndex = 95,
                TerritoryIndex = 2,
                CombatStrength = 58f,
                CombatStrengthExact = 58m,
                MovementSpeed = 4f,
                AttackRange = 6f,
                Upkeep = 12f,
                UpkeepExact = 12m,
                IsLocked = false,
                IsAutoExplore = false,
                Units = new List<UnitCompleteState>
                {
                    new() { UnitGuid = 6011UL, DefinitionName = "Unit_Artillery", CombatStrength = 58f, HealthRatio = 1f, MovementRatio = 1f }
                }
            });
            view.Military.OwnArmies.Add(new ArmyCompleteState
            {
                ArmyGuid = 602UL,
                OwnerEmpireIndex = 0,
                Name = "Melee Guard",
                Column = 6,
                Row = 3,
                TileIndex = 96,
                TerritoryIndex = 2,
                CombatStrength = 40f,
                CombatStrengthExact = 40m,
                MovementSpeed = 4f,
                AttackRange = 0f,
                Upkeep = 8f,
                UpkeepExact = 8m,
                IsLocked = false,
                IsAutoExplore = false,
                Units = new List<UnitCompleteState>
                {
                    new() { UnitGuid = 6021UL, DefinitionName = "Unit_Infantry", CombatStrength = 40f, HealthRatio = 1f, MovementRatio = 1f }
                }
            });
            view.Military.VisibleForeignArmies.Add(new ArmyCompleteState
            {
                ArmyGuid = 701UL,
                OwnerEmpireIndex = 1,
                Name = "Enemy Battery",
                Column = 8,
                Row = 3,
                TileIndex = 98,
                TerritoryIndex = 4,
                CombatStrength = 52f,
                CombatStrengthExact = 52m,
                HealthRatio = 0.8f,
                AttackRange = 5f,
                Domain = "Land",
                Units = new List<UnitCompleteState>
                {
                    new() { DefinitionName = "Unit_Artillery", CombatStrength = 52f, HealthRatio = 0.8f }
                }
            });

            view.Military.OwnSquadrons.Add(new SquadronCompleteState
            {
                SquadronGuid = 801UL,
                OwnerEmpireIndex = 0,
                Name = "Nighthawk Wing",
                Column = 5,
                Row = 3,
                TileIndex = 95,
                TerritoryIndex = 2,
                SquadronState = "Idle",
                OwnRosterVerified = true,
                UnitCount = 2,
                CombatStrength = 80f,
                CombatStrengthExact = 80m,
                AttackRange = 14f,
                HealthRatio = 0.9f,
                MovementRatio = 1f,
                MovementRatioExact = 1m,
                IsLockedByBattle = false,
                IsLockedByAirStrike = false,
                OwnStealthValueExact = 0m,
                OwnStealthMaxExact = 100m,
                OwnStealthRegenExact = -15m,
                OwnTurnsToReplenishStealth = 0,
                OwnTurnsToDepleteStealth = 3,
                OwnStealthRegenFailures = "UnderDetection",
                OwnUncoveredCauseFlags = "StealthValueDepleted",
                OwnAirfieldDistrictGuid = 4501UL,
                OwnAirfieldStatus = "Inactive",
                OwnAirfieldInactiveFlags = "Disrupted",
                OwnPatrolQueuedUnitGuids = new List<ulong> { 8011UL, 8012UL },
                OwnAwakeState = "Sleep",
                Units = new List<UnitCompleteState>
                {
                    new() { UnitGuid = 8011UL, DefinitionName = "Unit_StealthFighter", CombatStrength = 80f, HealthRatio = 0.9f, MovementRatio = 1f, AttackRange = 14f, IsPatrolling = false },
                    new() { UnitGuid = 8012UL, DefinitionName = "Unit_StealthFighter", CombatStrength = 80f, HealthRatio = 0.9f, MovementRatio = 1f, AttackRange = 14f, IsPatrolling = false }
                }
            });

            // Foreign squadron must NEVER render own-only telemetry even if polluted defensively.
            view.Military.VisibleForeignSquadrons.Add(new SquadronCompleteState
            {
                SquadronGuid = 901UL,
                OwnerEmpireIndex = 1,
                Name = "Foreign Air Wing",
                Column = 10,
                Row = 3,
                TileIndex = 100,
                TerritoryIndex = 4,
                UnitCount = 1,
                CombatStrength = 60f,
                CombatStrengthExact = 60m,
                OwnAirfieldStatus = "SecretForeignStatus",
                OwnStealthRegenFailures = "SecretForeignFlag"
            });

            view.Military.ActiveBattles.Add(new BattleCompleteState
            {
                BattleGuid = 950UL,
                BattleType = "Ground",
                BattleState = "ContenderRound",
                IsFinished = false,
                AttackerEmpireIndex = 0,
                DefenderEmpireIndex = 1,
                CurrentRound = 2,
                MaximumRoundCount = 6,
                Report = new BattleReportDto
                {
                    Available = true,
                    SupportRosterAvailable = true,
                    SupportRosterComplete = true,
                    AttackerEmpireIndex = 0,
                    DefenderEmpireIndex = 1,
                    RoundCount = 2,
                    ExternalSupports = new List<BattleExternalSupportDto>
                    {
                        new()
                        {
                            EmpireIndex = 0,
                            EntityGuid = 801UL,
                            EntityName = "Nighthawk Wing",
                            TileIndex = 95,
                            UnitCount = 2,
                            CombatStrength = 80f,
                            CombatStrengthExact = 80m,
                            HealthRatio = 0.85f,
                            SupportType = "AirStrike",
                            IsSquadron = true,
                            IsVisibleToViewer = true
                        },
                        new()
                        {
                            EmpireIndex = 0,
                            EntityGuid = 601UL,
                            EntityName = "1st Artillery",
                            TileIndex = 95,
                            UnitCount = 1,
                            CombatStrength = 58f,
                            CombatStrengthExact = 58m,
                            HealthRatio = 0f,
                            SupportType = "ArtilleryStrike",
                            IsSquadron = false,
                            IsVisibleToViewer = true
                        },
                        new()
                        {
                            EmpireIndex = 1,
                            EntityGuid = 999UL,
                            EntityName = "Foreign Secret Support",
                            TileIndex = 98,
                            HealthRatio = 1f,
                            SupportType = "AirStrike",
                            IsSquadron = true,
                            IsVisibleToViewer = true
                        }
                    }
                }
            });

            string milPanel = EnginePanelInspector.InspectPanel(view, "military", null);
            Assert(milPanel.Contains("armyId=601", StringComparison.Ordinal) &&
                   milPanel.Contains("Str=`58`, Range=`6`", StringComparison.Ordinal) &&
                   milPanel.Contains("targetId=701", StringComparison.Ordinal) &&
                   milPanel.Contains("Str=`52`, Range=`5`", StringComparison.Ordinal),
                $"Expected AttackRange > 0 to render on own and visible foreign armies:\n{milPanel}");
            Assert(!milPanel.Contains("Str=`40`, Range=", StringComparison.Ordinal),
                $"Expected AttackRange == 0 to be omitted on melee army:\n{milPanel}");

            Assert(milPanel.Contains("Squadron Telemetry", StringComparison.Ordinal) &&
                   milPanel.Contains("Awake=`Sleep`", StringComparison.Ordinal) &&
                   milPanel.Contains("Airfield=`districtId=4501` **[AIRFIELD IMPAIRED: Status=`Inactive`, Inactive=`Disrupted`]**", StringComparison.Ordinal) &&
                   milPanel.Contains("PatrolEndTurnQueue=[8011, 8012]", StringComparison.Ordinal) &&
                   milPanel.Contains("Stealth=`0/100`, StealthRegen=`-15`, TurnsToReplenish=`0`, TurnsToDeplete=`3`, RegenFailures=`UnderDetection`, Uncovered=`StealthValueDepleted`", StringComparison.Ordinal),
                $"Expected full own-squadron stealth, disrupted airfield warning, patrol queue, and awake state:\n{milPanel}");
            Assert(!milPanel.Contains("SecretForeignStatus", StringComparison.Ordinal) &&
                   !milPanel.Contains("SecretForeignFlag", StringComparison.Ordinal),
                $"Foreign squadron must never render own-only telemetry:\n{milPanel}");

            Assert(milPanel.Contains("External Support Details", StringComparison.Ordinal) &&
                   milPanel.Contains("AirStrike squadronId=801 Name=\"Nighthawk Wing\" (HP=85%)", StringComparison.Ordinal) &&
                   milPanel.Contains("ArtilleryStrike armyId=601 Name=\"1st Artillery\" (HP=0%)", StringComparison.Ordinal) &&
                   !milPanel.Contains("Foreign Secret Support", StringComparison.Ordinal),
                $"Expected visible own BattleExternalSupport EntityName & HealthRatio (preserving 0%) and exclusion of foreign supports:\n{milPanel}");

            string sqPanel = EnginePanelInspector.InspectPanel(view, "military", "squadron:801");
            Assert(sqPanel.Contains("AIRFIELD IMPAIRED", StringComparison.Ordinal) &&
                   sqPanel.Contains("PatrolEndTurnQueue=[8011, 8012]", StringComparison.Ordinal) &&
                   sqPanel.Contains("Stealth=`0/100`", StringComparison.Ordinal),
                $"Focused squadron:801 panel must also include own-squadron stealth/airfield/patrol telemetry:\n{sqPanel}");
        });

        Run("DeepRound01-4: DistrictCombatDetailDto FortificationHealthRegenExact, DistrictStatus, InactiveFlags rendering & Cycle6-2 unfortified-farm exclusion intact", () =>
        {
            var fresh = new DistrictCombatDetailDto();
            Assert(fresh.FortificationHealthRegenExact == null &&
                   fresh.DistrictStatus == null &&
                   fresh.InactiveFlags == null,
                "DistrictCombatDetailDto new properties must default strictly to null.");

            var data = new LateWarTelemetryDto
            {
                DistrictCombatDetails = new List<DistrictCombatDetailDto>
                {
                    new()
                    {
                        SettlementGuid = 4100UL,
                        DistrictGuid = 4101UL,
                        TileIndex = 120,
                        FortificationHealthRatioExact = 0.5m,
                        FortificationHealthRegenExact = 0.25m,
                        FortificationBonusExact = 8m,
                        AntiAirCombatStrengthExact = 45m,
                        BombardmentDamageMultiplierExact = 0.75m,
                        HasTrainStation = false,
                        AllowsShipping = false,
                        IsHolySite = false,
                        IsOwnedByViewer = true,
                        DistrictStatus = "Damaged",
                        InactiveFlags = "CityBesieged|Disrupted"
                    },
                    new()
                    {
                        SettlementGuid = 4100UL,
                        DistrictGuid = 4102UL,
                        TileIndex = 121,
                        FortificationHealthRatioExact = 1m,
                        FortificationHealthRegenExact = 0m,
                        FortificationBonusExact = 6m,
                        AntiAirCombatStrengthExact = 0m,
                        BombardmentDamageMultiplierExact = 1m,
                        HasTrainStation = true,
                        AllowsShipping = false,
                        IsHolySite = false,
                        IsOwnedByViewer = true,
                        DistrictStatus = "Normal",
                        InactiveFlags = "None"
                    },
                    new()
                    {
                        SettlementGuid = 4100UL,
                        DistrictGuid = 4103UL,
                        TileIndex = 122,
                        FortificationHealthRatioExact = 0m,
                        FortificationHealthRegenExact = null,
                        FortificationBonusExact = 0m,
                        AntiAirCombatStrengthExact = 0m,
                        BombardmentDamageMultiplierExact = 1m,
                        HasTrainStation = false,
                        AllowsShipping = false,
                        IsHolySite = false,
                        IsOwnedByViewer = true,
                        DistrictStatus = "None",
                        InactiveFlags = "None"
                    }
                }
            };

            var sb = new StringBuilder();
            LateWarTelemetryPanels.AppendSettlementCrisisAndFortification(sb, data, 4100UL);
            string rendered = sb.ToString();

            Assert(rendered.Contains("District `4101` @ tile=`120` (Own=`true`): FortHP=`0.5`, FortBonus=`8`, AntiAir=`45`, BombardMult=`0.75`, Rail=`false`, Shipping=`false`, HolySite=`false`, FortRegen=`0.25`, Status=`Damaged`, Inactive=`CityBesieged|Disrupted`", StringComparison.Ordinal),
                $"Expected damaged/disrupted district to render FortRegen, Status, and Inactive:\n{rendered}");
            Assert(rendered.Contains("District `4102` @ tile=`121` (Own=`true`): FortHP=`1`, FortBonus=`6`, AntiAir=`0`, BombardMult=`1`, Rail=`true`, Shipping=`false`, HolySite=`false`, FortRegen=`0`", StringComparison.Ordinal) &&
                   !rendered.Contains("Status=`Normal`", StringComparison.Ordinal) &&
                   !rendered.Contains("Status=`None`", StringComparison.Ordinal) &&
                   !rendered.Contains("Inactive=`None`", StringComparison.Ordinal),
                $"Expected Normal/None status and None inactive flags to be omitted while preserving native FortRegen=0:\n{rendered}");
            Assert(rendered.Contains("District `4103` @ tile=`122` (Own=`true`): FortHP=`0`, FortBonus=`0`, AntiAir=`0`, BombardMult=`1`, Rail=`false`, Shipping=`false`, HolySite=`false`", StringComparison.Ordinal) &&
                   !rendered.Contains("District `4103` @ tile=`122` (Own=`true`): FortHP=`0`, FortBonus=`0`, AntiAir=`0`, BombardMult=`1`, Rail=`false`, Shipping=`false`, HolySite=`false`, FortRegen=", StringComparison.Ordinal),
                $"Expected null FortRegen to stay omitted:\n{rendered}");

            string extSrc = V065Source("src/HumankindLLMBridge/Extractors/LateWarTelemetryExtractor.cs");
            Assert(!extSrc.Contains("Field(DistrictSimType, \"HealthRegen\")", StringComparison.Ordinal) &&
                   extSrc.Contains("Field(DistrictSimType, \"DistrictStatus\")", StringComparison.Ordinal) &&
                   extSrc.Contains("Field(DistrictSimType, \"InactiveFlags\")", StringComparison.Ordinal) &&
                   extSrc.Contains("fortHealthExact.Value > 0m && fortHealthExact.Value < 1m", StringComparison.Ordinal) &&
                   extSrc.Contains("di.DistrictType == DistrictTypes.Extension", StringComparison.Ordinal) &&
                   !extSrc.Contains("FortificationHealthRegenExact =", StringComparison.Ordinal) &&
                   extSrc.Contains("DistrictStatus = NativeFlags.Describe(distStatus)", StringComparison.Ordinal) &&
                   extSrc.Contains("InactiveFlags = NativeFlags.Describe(inactiveFlags)", StringComparison.Ordinal),
                "LateWarTelemetryExtractor.cs must avoid substituting district health for fortification recovery while preserving status and inactive flags while preserving Cycle6-2 unfortified-farm exclusion.");
        });

        Run("DeepRound01-5: All Round 1 Wave 1 owned files respect <= 980 modular line ceilings and existing Cycle3C caps", () =>
        {
            (string Path, int MaxLines)[] files =
            {
                ("src/HumankindArena.Contracts/SquadronDetailsModels.cs", 980),
                ("src/HumankindArena.Contracts/LateWarTelemetryModels.cs", 850),
                ("src/HumankindLLMBridge/Extractors/LateWarTelemetryExtractor.cs", 800),
                ("src/HumankindLLMBridge/Extractors/MilitaryAndCombatExtractor.cs", 980),
                ("src/HumankindArena.CliHost/Panels/LateWarTelemetryPanels.cs", 650),
                ("src/HumankindArena.CliHost/Panels/MilitaryAndDiplomacyPanels.cs", 980),
                ("src/HumankindArena.CliHost/Panels/MilitaryAndDiplomacyPanels.Squadron.cs", 980),
                ("src/HumankindArena.Orchestrator/Tests/DeepRound01AirStealthDistrictTests.cs", 980)
            };

            foreach (var (path, maxLines) in files)
            {
                Assert(V065FileExists(path), $"Owned file missing: {path}");
                int lines = V065LineCount(path);
                Assert(lines > 0 && lines <= maxLines, $"File {path} has {lines} lines (limit {maxLines}).");
            }
        });
    }
}
