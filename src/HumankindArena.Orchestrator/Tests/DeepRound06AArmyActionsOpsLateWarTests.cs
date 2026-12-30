using System.Text;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    public static void RunDeepRound06ATests(Action<string, Action> run)
    {
        run("DeepR6A-1: army_actions resolves true ArmyActionType from slot index (never Count), formats pipe flags cleanly, and collapses identical unit profiles", () =>
        {
            string handlerCode = V065Code("src/HumankindLLMBridge/Orders/CombatAndAirPreviews.ArmyActions.cs");
            Assert(handlerCode.Contains("(ArmyActionType)a", StringComparison.Ordinal) &&
                   handlerCode.Contains("slotAction.ToString()", StringComparison.Ordinal) &&
                   handlerCode.Contains("ArmyActionType.Count", StringComparison.Ordinal) &&
                   !handlerCode.Contains("info.ArmyAction.ToString()", StringComparison.Ordinal) &&
                   handlerCode.Contains("PreallocateArmyUnitsActionRequest", StringComparison.Ordinal) &&
                   !handlerCode.Contains("LocalEmpire", StringComparison.OrdinalIgnoreCase) &&
                   !handlerCode.Contains("EffectMapper", StringComparison.Ordinal),
                "CombatAndAirPreviews.ArmyActions.cs must derive true ArmyActionType from slot index `a` (never sentinel Count from cleared info.ArmyAction).");

            string ordersDir = Path.Combine(TestProjectRoot, "src", "HumankindLLMBridge", "Orders");
            var combatPreviewFiles = Directory.GetFiles(ordersDir, "CombatAndAirPreviews*.cs")
                .OrderBy(p => p, StringComparer.OrdinalIgnoreCase)
                .Select(p => (Path.GetFileName(p), File.ReadAllText(p)))
                .ToList();
            var combatViolations = FindCrossPartialStaticInitViolations(combatPreviewFiles);
            Assert(combatViolations.Count == 0,
                $"Cross-partial static-init violation in CombatAndAirPreviews*.cs:\n{string.Join("\n", combatViolations)}");

            var view = BuildBaseEra1View();
            view.Meta.Turn = 356;
            view.Meta.SandboxFrame = 440;

            static List<ArmyUnitActionEntryDto> BuildTankActions(bool canHeal) => new()
            {
                new() { ActionName = "AttackArmy", ActionValue = 0, IsValid = true, FailureFlags = "None" },
                new() { ActionName = "Ransack", ActionValue = 2, IsValid = true, FailureFlags = "None" },
                new() { ActionName = "Bombard", ActionValue = 19, IsValid = false, FailureFlags = "ArmyLockedByBattle|DontHaveAbility" },
                new()
                {
                    ActionName = "HealUnits",
                    ActionValue = 13,
                    IsValid = canHeal,
                    FailureFlags = canHeal ? "None" : "ArmyLockedByBattle|FullLifeUnitCantBeHealed"
                },
                new() { ActionName = "Count", ActionValue = 33, IsValid = true, FailureFlags = "None" }
            };

            var resp = new ArmyUnitsActionResponseDto
            {
                Selection = new ArmyUnitsActionRequestDto { Viewer = 0, Turn = 356, ArmyGuid = 501UL },
                SandboxFrame = 441,
                Succeeded = true,
                RequestStatus = "Ok",
                ArmyGuid = 501UL,
                Units = new List<ArmyUnitActionsRowDto>
                {
                    new() { UnitGuid = 7001UL, DefinitionName = "Unit_Era6_MainBattleTank", LocalizedName = "Main Battle Tank", Actions = BuildTankActions(canHeal: false) },
                    new() { UnitGuid = 7002UL, DefinitionName = "Unit_Era6_MainBattleTank", LocalizedName = "Main Battle Tank", Actions = BuildTankActions(canHeal: false) },
                    new() { UnitGuid = 7003UL, DefinitionName = "Unit_Era6_MainBattleTank", LocalizedName = "Main Battle Tank", Actions = BuildTankActions(canHeal: false) },
                    new() { UnitGuid = 7004UL, DefinitionName = "Unit_Era6_MainBattleTank", LocalizedName = "Main Battle Tank", Actions = BuildTankActions(canHeal: true) },
                    new()
                    {
                        UnitGuid = 7005UL,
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

            string panel = EnginePanelInspector.FormatArmyActionsPanel(view, resp);
            Assert(!panel.Contains("Count", StringComparison.Ordinal) &&
                   panel.Contains("### 3x ", StringComparison.Ordinal) &&
                   panel.Contains("(`Unit_Era6_MainBattleTank`) (identical action profile; unitIds: `7001`, `7002`, `7003`)", StringComparison.Ordinal) &&
                   panel.Contains("Ready (2): [AttackArmy, Ransack]", StringComparison.Ordinal) &&
                   panel.Contains("Bombard(ArmyLockedByBattle, DontHaveAbility)", StringComparison.Ordinal) &&
                   panel.Contains("HealUnits(ArmyLockedByBattle, FullLifeUnitCantBeHealed)", StringComparison.Ordinal) &&
                   !panel.Contains("ArmyLockedByBattle|FullLifeUnitCantBeHealed", StringComparison.Ordinal) &&
                   panel.Contains("unitId=`7004`", StringComparison.Ordinal) &&
                   panel.Contains("Ready (3): [AttackArmy, Ransack, HealUnits]", StringComparison.Ordinal) &&
                   panel.Contains("unitId=`7005`", StringComparison.Ordinal) &&
                   panel.Contains("Ready (1): [Bombard]", StringComparison.Ordinal),
                $"FormatArmyActionsPanel must strip sentinel Count, format pipe flags cleanly, and collapse identical unit-type profiles while preserving distinct units:\n{panel}");

            // Legacy response with ONLY sentinel Count entries renders a clean unavailable notice rather than [Count, Count, ...].
            var legacyResp = new ArmyUnitsActionResponseDto
            {
                Selection = new ArmyUnitsActionRequestDto { Viewer = 0, Turn = 356, ArmyGuid = 501UL },
                SandboxFrame = 441,
                Succeeded = true,
                RequestStatus = "Ok",
                ArmyGuid = 501UL,
                Units = new List<ArmyUnitActionsRowDto>
                {
                    new()
                    {
                        UnitGuid = 7001UL,
                        DefinitionName = "Unit_Era6_MainBattleTank",
                        Actions = new List<ArmyUnitActionEntryDto>
                        {
                            new() { ActionName = "Count", ActionValue = 33, IsValid = true, FailureFlags = "None" },
                            new() { ActionName = "Count", ActionValue = 33, IsValid = true, FailureFlags = "None" }
                        }
                    }
                }
            };
            string legacyPanel = EnginePanelInspector.FormatArmyActionsPanel(view, legacyResp);
            Assert(!legacyPanel.Contains("[Count", StringComparison.Ordinal) &&
                   legacyPanel.Contains("legacy invalid sentinel", StringComparison.Ordinal),
                $"Legacy all-Count payload must never render [Count, Count, ...]:\n{legacyPanel}");
        });

        run("DeepR6A-2: military/operations T356-scale Bombard & StealTrade gating stays strictly <12KB, omits ordinary Tank/Rifleman armies with summary count, and preserves real specialists", () =>
        {
            string unitOpsCode = V065Source("src/HumankindLLMBridge/Extractors/UnitOperations.cs");
            string cpCode = V065Code("src/HumankindLLMBridge/Extractors/MilitaryAndCombatExtractor.CombatProps.cs");
            Assert(unitOpsCode.Contains("UnitTagAsAbility.Artillery", StringComparison.Ordinal) &&
                   unitOpsCode.Contains("UnitTagAsAbility.Interceptor", StringComparison.Ordinal) &&
                   unitOpsCode.Contains("hasBombardCap ? Read(\"NumberOfBombardPerTurn\") : null", StringComparison.Ordinal) &&
                   !unitOpsCode.Contains("rawBombard.Value > 0f || hasBombardCap", StringComparison.Ordinal),
                "UnitOperations.cs must gate NumberOfBombardPerTurn strictly on actual bombard/air/missile/nuclear ability tags.");
            Assert(cpCode.Contains("HasBombardCapabilityCp", StringComparison.Ordinal) &&
                   cpCode.Contains("UnitTagAsAbility.Artillery", StringComparison.Ordinal) &&
                   cpCode.Contains("UnitTagAsAbility.Diplomat", StringComparison.Ordinal) &&
                   cpCode.Contains("UnitTagAsAbility.Civilian", StringComparison.Ordinal) &&
                   !cpCode.Contains("LocalEmpire", StringComparison.OrdinalIgnoreCase) &&
                   !cpCode.Contains("EffectMapper", StringComparison.Ordinal),
                "MilitaryAndCombatExtractor.CombatProps.cs must gate bombard bonuses on bombard capability and gate StealTradePower off Diplomat/Civilian.");

            string extractorsDir = Path.Combine(TestProjectRoot, "src", "HumankindLLMBridge", "Extractors");
            var extractorFiles = Directory.GetFiles(extractorsDir, "MilitaryAndCombatExtractor*.cs")
                .Concat(new[] { Path.Combine(extractorsDir, "UnitOperations.cs") })
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(p => p, StringComparer.OrdinalIgnoreCase)
                .Select(p => (Path.GetFileName(p), File.ReadAllText(p)))
                .ToList();
            var extractorViolations = FindCrossPartialStaticInitViolations(extractorFiles);
            Assert(extractorViolations.Count == 0,
                $"Cross-partial static-init violation in extractors:\n{string.Join("\n", extractorViolations)}");

            var view = BuildBaseEra1View();
            view.Meta.Turn = 356;
            view.Military.OwnArmies.Clear();

            // 40 frontline Riflemen / Main Battle Tank armies (120 units) carrying base descriptor BombardPerTurn=1,
            // BombardCenter=+5, BombardSplash=-10, StealTradePower=1 (the exact T356 32KB bloat root cause).
            for (int i = 0; i < 40; i++)
            {
                var armyUnits = new List<UnitCompleteState>();
                for (int u = 0; u < 3; u++)
                {
                    armyUnits.Add(new UnitCompleteState
                    {
                        UnitGuid = (ulong)(20000 + i * 10 + u),
                        DefinitionName = (i + u) % 2 == 0 ? "Unit_Era6_MainBattleTank" : "Unit_Era5_Riflemen",
                        AttackRange = 1f,
                        HealthRatio = 1f,
                        MovementRatio = 1f,
                        LandSpeed = 6f,
                        OwnAbilityTags = new List<string>(),
                        Operations = new UnitOperationsDto { StrikeRadius = 0f, BombardPerTurn = 1f, HackingRadius = 1f },
                        OwnCondition = new OwnUnitConditionDto
                        {
                            BombardCenterStrengthBonus = 5f,
                            BombardSplashStrengthBonus = -10f,
                            StealTradePower = 1f,
                            StealthValue = 0f,
                            StealthMax = 0f,
                            StealthRegen = 0f
                        }
                    });
                }
                view.Military.OwnArmies.Add(new ArmyCompleteState
                {
                    ArmyGuid = (ulong)(10000 + i),
                    OwnerEmpireIndex = 0,
                    Column = 5 + (i % 15),
                    Row = 5 + (i / 15),
                    TileIndex = (5 + (i / 15)) * view.Meta.WorldWidth + (5 + (i % 15)),
                    IsLocked = false,
                    Units = armyUnits
                });
            }

            // 2 real Siege Howitzer artillery units, 1 Spy, 1 Privateer raider with non-baseline StealTradePower=3.
            view.Military.OwnArmies.Add(new ArmyCompleteState
            {
                ArmyGuid = 19001UL,
                OwnerEmpireIndex = 0,
                Column = 30,
                Row = 12,
                TileIndex = 12 * view.Meta.WorldWidth + 30,
                IsLocked = false,
                Units = new List<UnitCompleteState>
                {
                    new()
                    {
                        UnitGuid = 29001UL,
                        DefinitionName = "Unit_Era6_SiegeHowitzer",
                        AttackRange = 6f,
                        HealthRatio = 1f,
                        MovementRatio = 1f,
                        LandSpeed = 4f,
                        OwnAbilityTags = new List<string> { "Artillery", "MultiBombard" },
                        Operations = new UnitOperationsDto { BombardPerTurn = 1f },
                        OwnCondition = new OwnUnitConditionDto
                        {
                            BombardCenterStrengthBonus = 5f,
                            BombardSplashStrengthBonus = -10f,
                            StealTradePower = 1f
                        }
                    }
                }
            });
            view.Military.OwnArmies.Add(new ArmyCompleteState
            {
                ArmyGuid = 19002UL,
                OwnerEmpireIndex = 0,
                Column = 31,
                Row = 12,
                TileIndex = 12 * view.Meta.WorldWidth + 31,
                IsLocked = false,
                Units = new List<UnitCompleteState>
                {
                    new()
                    {
                        UnitGuid = 29002UL,
                        DefinitionName = "Unit_Era6_Spy",
                        AttackRange = 1f,
                        HealthRatio = 1f,
                        MovementRatio = 1f,
                        LandSpeed = 5f,
                        OwnAbilityTags = new List<string> { "Agent", "Stealth", "WatchCity", "TrackArmy" },
                        Operations = new UnitOperationsDto { HackingRadius = 2f },
                        OwnCondition = new OwnUnitConditionDto { StealthValue = 80f, StealthMax = 100f, StealthRegen = 20f, StealTradePower = 1f }
                    },
                    new()
                    {
                        UnitGuid = 29003UL,
                        DefinitionName = "Unit_Era4_Privateer",
                        AttackRange = 2f,
                        HealthRatio = 1f,
                        MovementRatio = 1f,
                        LandSpeed = 4f,
                        OwnAbilityTags = new List<string> { "RansackerBoost" },
                        OwnCondition = new OwnUnitConditionDto { StealTradePower = 3f }
                    }
                }
            });

            string opsPanel = EnginePanelInspector.InspectPanel(view, "military", "operations");
            Assert(opsPanel.Length < 12000 && opsPanel.Length < 3000,
                $"T356-scale military/operations with 40 frontline armies must stay strictly <12KB (len={opsPanel.Length}):\n{opsPanel}");
            Assert(!opsPanel.Contains("MainBattleTank", StringComparison.Ordinal) &&
                   !opsPanel.Contains("Riflemen", StringComparison.Ordinal) &&
                   !opsPanel.Contains("No special operation listed", StringComparison.Ordinal) &&
                   !opsPanel.Contains("StealTradePower=1", StringComparison.Ordinal) &&
                   !opsPanel.Contains("Stealth=0/0", StringComparison.Ordinal) &&
                   opsPanel.Contains("Omitted 40 standard combat armies with no special field operations", StringComparison.Ordinal),
                $"military/operations must omit ordinary Tank/Rifleman armies with summary count and zero baseline StealTradePower=1/Stealth=0/0 spam:\n{opsPanel}");
            Assert(opsPanel.Contains("unitId=29001", StringComparison.Ordinal) &&
                   opsPanel.Contains("BombardRange=6", StringComparison.Ordinal) &&
                   opsPanel.Contains("CapacityPerTurn=1", StringComparison.Ordinal) &&
                   opsPanel.Contains("BombardCenterBonus=+5", StringComparison.Ordinal) &&
                   opsPanel.Contains("BombardSplashBonus=-10", StringComparison.Ordinal) &&
                   opsPanel.Contains("unitId=29002", StringComparison.Ordinal) &&
                   opsPanel.Contains("HackingRadius=2", StringComparison.Ordinal) &&
                   opsPanel.Contains("Stealth=80/100", StringComparison.Ordinal) &&
                   opsPanel.Contains("unitId=29003", StringComparison.Ordinal) &&
                   opsPanel.Contains("StealTradePower=3", StringComparison.Ordinal),
                $"military/operations must preserve true Artillery bombard stats, Spy hacking/stealth, and boosted StealTradePower:\n{opsPanel}");

            // Single-army detail for a Tank army must also hide spurious bombard bonuses and baseline StealTradePower=1.
            string tankDetail = EnginePanelInspector.InspectPanel(view, "military", "10000");
            Assert(!tankDetail.Contains("BombardCenterBonus", StringComparison.Ordinal) &&
                   !tankDetail.Contains("BombardSplashBonus", StringComparison.Ordinal) &&
                   !tankDetail.Contains("StealTradePower=1", StringComparison.Ordinal),
                $"Single-army detail on MainBattleTank must not display spurious bombard bonuses or baseline StealTradePower=1:\n{tankDetail}");
        });

        run("DeepR6A-3: Realistic 10-city T356 military/late_war rolls up per-city fortifications strictly <12KB, supports late_war:fortifications, and groups 115 Supplied rows in late_war:statuses", () =>
        {
            var view = BuildBaseEra1View();
            view.Meta.Turn = 356;
            view.Meta.EmpireIndex = 0;
            view.Settlements.Clear();

            var survList = new List<SettlementSurveillanceDto>();
            var distList = new List<DistrictCombatDetailDto>();
            ulong nextDistGuid = 50000UL;
            for (int c = 1; c <= 10; c++)
            {
                ulong cityGuid = (ulong)(4000 + c);
                view.Settlements.Add(new SettlementCompleteState
                {
                    SettlementGuid = cityGuid,
                    Name = $"City_{c:00}",
                    Status = "City",
                    MainTerritoryIndex = c
                });
                survList.Add(new SettlementSurveillanceDto
                {
                    SettlementGuid = cityGuid,
                    IsManipulated = false,
                    CrisisActive = false,

                    MilitiaSizeMultiplierExact = 1m,
                    MilitiaVeterancyLevel = 0m,
                    StealthDetectionFactorBonusExact = 0m
                });

                // 10 identical intact fortified districts + 1 train station + 1 harbor + 3 baseline quarters per city = 150 districts total!
                for (int d = 0; d < 10; d++)
                {
                    distList.Add(new DistrictCombatDetailDto
                    {
                        SettlementGuid = cityGuid,
                        DistrictGuid = nextDistGuid++,
                        TileIndex = c * 100 + d,
                        FortificationHealthRatioExact = 1m,
                        FortificationBonusExact = 20m,
                        AntiAirCombatStrengthExact = 100m,
                        BombardmentDamageMultiplierExact = 0.75m,
                        HasTrainStation = false,
                        AllowsShipping = false,
                        IsHolySite = false,
                        FortificationHealthRegenExact = 0.5m,
                        IsOwnedByViewer = true,
                        DistrictStatus = "Normal",
                        InactiveFlags = "None"
                    });
                }
                distList.Add(new DistrictCombatDetailDto
                {
                    SettlementGuid = cityGuid,
                    DistrictGuid = nextDistGuid++,
                    TileIndex = c * 100 + 20,
                    FortificationHealthRatioExact = 1m,
                    FortificationBonusExact = 20m,
                    AntiAirCombatStrengthExact = 100m,
                    BombardmentDamageMultiplierExact = 0.75m,
                    HasTrainStation = true,
                    AllowsShipping = false,
                    IsHolySite = false,
                    FortificationHealthRegenExact = 0.5m,
                    IsOwnedByViewer = true,
                    DistrictStatus = "Normal",
                    InactiveFlags = "None"
                });
                distList.Add(new DistrictCombatDetailDto
                {
                    SettlementGuid = cityGuid,
                    DistrictGuid = nextDistGuid++,
                    TileIndex = c * 100 + 21,
                    FortificationHealthRatioExact = 1m,
                    FortificationBonusExact = 20m,
                    AntiAirCombatStrengthExact = 100m,
                    BombardmentDamageMultiplierExact = 0.75m,
                    HasTrainStation = false,
                    AllowsShipping = true,
                    IsHolySite = false,
                    FortificationHealthRegenExact = 0.5m,
                    IsOwnedByViewer = true,
                    DistrictStatus = "Normal",
                    InactiveFlags = "None"
                });
                for (int b = 0; b < 3; b++)
                {
                    distList.Add(new DistrictCombatDetailDto
                    {
                        SettlementGuid = cityGuid,
                        DistrictGuid = nextDistGuid++,
                        TileIndex = c * 100 + 40 + b,
                        FortificationHealthRatioExact = 0m,
                        FortificationBonusExact = 0m,
                        AntiAirCombatStrengthExact = 0m,
                        BombardmentDamageMultiplierExact = 1m,
                        HasTrainStation = false,
                        AllowsShipping = false,
                        IsHolySite = false,
                        IsOwnedByViewer = true,
                        DistrictStatus = "Normal",
                        InactiveFlags = "None"
                    });
                }
            }
            // Damaged/ransacked outlier on City_01 must still be surfaced explicitly!
            distList.Add(new DistrictCombatDetailDto
            {
                SettlementGuid = 4001UL,
                DistrictGuid = 59999UL,
                TileIndex = 199,
                FortificationHealthRatioExact = 0.45m,
                FortificationBonusExact = 20m,
                AntiAirCombatStrengthExact = 100m,
                BombardmentDamageMultiplierExact = 0.75m,
                HasTrainStation = false,
                AllowsShipping = false,
                IsHolySite = false,
                FortificationHealthRegenExact = 0.5m,
                IsOwnedByViewer = true,
                DistrictStatus = "Ransacked",
                InactiveFlags = "None"
            });

            // 115 repetitive "Supplied (permanent)" rows + 2 unique Spy Hunted rows.
            var statuses = new List<EntityActiveStatusesDto>(117);
            for (int i = 1; i <= 115; i++)
            {
                statuses.Add(new EntityActiveStatusesDto
                {
                    EntityGuid = (ulong)(9000 + i),
                    EntityKind = "Unit",
                    Statuses = new List<ActiveStatusDto>
                    {
                        new()
                        {
                            DefinitionName = "Status_Unit_StartedAlliedTerritory",
                            LocalizedName = "Supplied",
                            State = "Running",
                            RemainingTurns = int.MaxValue,
                            InitialDuration = int.MaxValue,
                            TurnWhenApplied = 120 + (i % 50)
                        }
                    }
                });
            }
            statuses.Add(new EntityActiveStatusesDto
            {
                EntityGuid = 7999UL,
                EntityKind = "Army",
                Statuses = new List<ActiveStatusDto>
                {
                    new() { DefinitionName = "Status_Army_SpyHunted", LocalizedName = "Spy Hunted", State = "Running", RemainingTurns = 2, InitialDuration = 4, TurnWhenApplied = 354 }
                }
            });

            var patrols = Enumerable.Range(1, 21).Select(t => new TerritoryAirPatrolDto
            {
                TerritoryIndex = t,
                PatrollingUnitCount = 2,
                OwnPatrollingUnitGuids = t <= 8 ? new List<ulong> { (ulong)(44580 + t) } : new List<ulong>(),
                ForeignPatrollingUnitCount = 0
            }).ToList();

            var stealthList = Enumerable.Range(1, 30).Select(i => new ArmyStealthDetailDto
            {
                ArmyGuid = (ulong)(7100 + i),
                UncoveredCauseFlags = "NoUnitsCanBeStealth",
                IsWatchingCity = false,
                IsDecoy = false,
                IsTrespassingFatal = false,
                SpyHuntedDamageRatioExact = 0m,
                IsSpyHuntedFatal = false,

            }).ToList();

            var unitList = Enumerable.Range(1, 50).Select(i => new UnitAttritionDetailDto
            {
                UnitGuid = (ulong)(8000 + i),
                OwnerCollectionGuid = (ulong)(7101 + (i % 20)),
                HitpointsExact = i <= 45 ? 100m : 70m,
                TrespassingDamageExact = 0m,
                LostAtSeaDamageExact = 0m,
                SpyHuntDamageExact = 0m,
                MoneyOnDisbandExact = 0m,
                IsStealthForBattle = false
            }).ToList();

            view.LateWarTelemetry = new LateWarTelemetryDto
            {
                ViewerEmpireIndex = 0,
                Turn = 356,
                SandboxFrame = 3560,
                OwnAirInfrastructure = new OwnAirInfrastructureDto { AirFieldsInProgressCount = 0 },
                TerritoryAirPatrols = patrols,
                OwnArmyStatuses = statuses,
                OwnArmyStealthDetails = stealthList,
                OwnUnitAttritionDetails = unitList,
                OwnSettlementSurveillance = survList,
                DistrictCombatDetails = distList
            };

            var compact = LiveLateTelemetryPanel.ReadLateTelemetry(view, "military", "late_war", null);
            Assert(compact.Succeeded &&
                   compact.Feedback.StartsWith("[Panel page 1/1]", StringComparison.Ordinal) &&
                   compact.Feedback.Length < 12000,
                $"Realistic 10-city T356 military/late_war must fit in 1 page strictly <12KB (actual len={compact.Feedback.Length}):\n{compact.Feedback}");
            Assert(compact.Feedback.Contains("City_01 (`settlementId=4001`)", StringComparison.Ordinal) &&
                   compact.Feedback.Contains("City_10 (`settlementId=4010`)", StringComparison.Ordinal) &&
                   compact.Feedback.Contains("10x (FortHP=`1`, FortBonus=`20`, AntiAir=`100`, BombardMult=`0.75`, Rail=`false`, Shipping=`false`, HolySite=`false`, FortRegen=`0.5`)", StringComparison.Ordinal) &&
                   compact.Feedback.Contains("Outlier District `59999` @ tile=`199`", StringComparison.Ordinal) &&
                   compact.Feedback.Contains("FortHP=`0.45`", StringComparison.Ordinal) &&
                   compact.Feedback.Contains("Status=`Ransacked`", StringComparison.Ordinal) &&
                   compact.Feedback.Contains("targetId=\"late_war:fortifications\"", StringComparison.Ordinal) &&
                   !compact.Feedback.Contains("District `50000`", StringComparison.Ordinal),
                $"Compact military/late_war must roll up identical per-city fortification tuples, flag damaged/ransacked outliers, and point to late_war:fortifications:\n{compact.Feedback}");

            // late_war:fortifications drill-down prints full per-district table verbatim.
            Assert(LiveLateTelemetryPanel.IsLateTelemetrySelector("military", "late_war:fortifications"),
                "late_war:fortifications must be recognized as a military late telemetry selector.");
            var fullFort = LiveLateTelemetryPanel.ReadLateTelemetry(view, "military", "late_war:fortifications", "1");
            Assert(fullFort.Succeeded &&
                   fullFort.Feedback.Contains("District `50000`", StringComparison.Ordinal) &&
                   fullFort.Feedback.Contains("District Fortification & Combat", StringComparison.Ordinal),
                $"late_war:fortifications drill-down must return full per-district rows:\n{fullFort.Feedback}");

            // late_war:statuses groups 115 identical "Supplied (permanent)" rows cleanly instead of 115 separate lines, while preserving every GUID.
            var fullStatuses = LiveLateTelemetryPanel.ReadLateTelemetry(view, "military", "late_war:statuses", null);
            int statusLines = fullStatuses.Feedback.Split('\n', StringSplitOptions.RemoveEmptyEntries).Length;
            Assert(fullStatuses.Succeeded &&
                   statusLines <= 10 &&
                   fullStatuses.Feedback.Contains("Supplied (permanent, State=Running)", StringComparison.Ordinal) &&
                   fullStatuses.Feedback.Contains("115 Units", StringComparison.Ordinal) &&
                   fullStatuses.Feedback.Contains("Unit `9001`", StringComparison.Ordinal) &&
                   fullStatuses.Feedback.Contains("Unit `9115`", StringComparison.Ordinal) &&
                   fullStatuses.Feedback.Contains("Army `7999`", StringComparison.Ordinal) &&
                   fullStatuses.Feedback.Contains("Spy Hunted", StringComparison.Ordinal),
                $"late_war:statuses must group 115 identical Supplied rows into 1 line instead of 115 redundant lines (lines={statusLines}):\n{fullStatuses.Feedback}");
        });

        run("DeepR6A-4: military/patrols resolves bare OwnUnits GUIDs to unit names/definitions + squadron/army/airfield associations with strict seat isolation", () =>
        {
            var view = BuildBaseEra1View();
            view.Meta.EmpireIndex = 0;
            view.Meta.Turn = 356;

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
                    new() { UnitGuid = 44594UL, DefinitionName = "AirUnit_Era6_Fighter", LocalizedName = "Fighter" }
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
                    new() { UnitGuid = 44601UL, DefinitionName = "AirUnit_Era6_Biplane", LocalizedName = "Carrier Fighter" }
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
            view.Military.OwnArmies[0].Units.Add(new UnitCompleteState
            {
                UnitGuid = 44700UL,
                DefinitionName = "NavalUnit_Era6_Cruiser",
                LocalizedName = "Cruiser"
            });

            view.LateWarTelemetry = new LateWarTelemetryDto
            {
                ViewerEmpireIndex = 0,
                Turn = 356,
                TerritoryAirPatrols = new List<TerritoryAirPatrolDto>
                {
                    new() { TerritoryIndex = 12, PatrollingUnitCount = 2, OwnPatrollingUnitGuids = new List<ulong> { 44583UL, 44594UL }, ForeignPatrollingUnitCount = 0 },
                    new() { TerritoryIndex = 13, PatrollingUnitCount = 2, OwnPatrollingUnitGuids = new List<ulong> { 44601UL, 44700UL }, ForeignPatrollingUnitCount = 1 },
                    new() { TerritoryIndex = 14, PatrollingUnitCount = 1, OwnPatrollingUnitGuids = new List<ulong> { 99999UL }, ForeignPatrollingUnitCount = 0 }
                }
            };

            var patrols = LiveLateTelemetryPanel.ReadLateTelemetry(view, "military", "patrols", null);
            Assert(patrols.Succeeded &&
                   patrols.Feedback.Contains("unitId=44583", StringComparison.Ordinal) &&
                   patrols.Feedback.Contains("AirUnit_Era6_JetFighter", StringComparison.Ordinal) &&
                   patrols.Feedback.Contains("squadronId=7700 @ (18,9), airfieldId=9901", StringComparison.Ordinal) &&
                   patrols.Feedback.Contains("unitId=44594", StringComparison.Ordinal) &&
                   patrols.Feedback.Contains("AirUnit_Era6_Fighter", StringComparison.Ordinal) &&
                   patrols.Feedback.Contains("squadronId=7701 @ (22,11), carrier armyId=5502", StringComparison.Ordinal) &&
                   patrols.Feedback.Contains("unitId=44700", StringComparison.Ordinal) &&
                   patrols.Feedback.Contains("armyId=501 @ (21,15)", StringComparison.Ordinal) &&
                   !patrols.Feedback.Contains("OwnUnits=[44583, 44594]", StringComparison.Ordinal) &&
                   !patrols.Feedback.Contains("SecretForeignPlane", StringComparison.Ordinal),
                $"military/patrols must resolve own patrolling unit GUIDs to human-readable unit names + squadron/army/airfield associations without leaking foreign units:\n{patrols.Feedback}");
        });

        run("DeepR6A-5: MilitaryRosterDetail collapses Locked+IsLockedByBattle -> Locked (InBattle), surfaces Upgrade Unavailable reasons, and ability_fx:<bad> emits explicit valid syntax + affinity guidance", () =>
        {
            var view = BuildBaseEra1View();
            view.Meta.Turn = 356;
            view.Meta.BridgeVersion = "0.6.17";
            view.Meta.GameId = "game-r6a";
            view.Meta.LoadId = "load-r6a";

            var army = view.Military.OwnArmies[0];
            army.IsLocked = true;
            army.OwnCondition = new OwnArmyConditionDto { IsLockedByBattle = true };
            army.UpgradeBudgetLimited = true;
            var u1 = army.Units[0];
            u1.HasUpgrade = true;
            u1.UpgradeDefinitionName = "Unit_Era6_MechanizedInfantry";
            u1.CanUpgradeNow = false;
            u1.UpgradeCostExact = 450m;
            u1.UpgradeFailureFlags = ""; // bare Unavailable without direct unit failure flag -> must infer from native army lock/budget flags!
            u1.HasUpgradeRightHere = false;

            string lockSummary = EnginePanelInspector.FormatOwnArmyLockSummary(view, army);
            Assert(lockSummary == "Locked (InBattle)",
                $"FormatOwnArmyLockSummary must collapse Locked=True + IsLockedByBattle=True into 'Locked (InBattle)', got: {lockSummary}");

            string detail = EnginePanelInspector.InspectPanel(view, "military", "501");
            Assert(detail.Contains("Lock=Locked (InBattle)", StringComparison.Ordinal) &&
                   !detail.Contains("BattleLock=True", StringComparison.Ordinal) &&
                   detail.Contains("UpgradeSelection=Unavailable (LockedByBattle, InsufficientMoney, UpgradeUnavailableAtPosition)", StringComparison.Ordinal),
                $"MilitaryRosterDetail must collapse duplicate battle lock and surface native lock/money/position reasons next to Unavailable:\n{detail}");

            // diplomacy/ability_fx:<bad> ExtraPreviewOutOfScope guidance.
            view.Diplomacy.AgreementCatalog=[new(){Category="DynamicGroup",Level=33,Ability="GameAbility"}];
            var badAffinity = LiveLateTelemetryPanel.ReadExtraPreviewAsync(
                view, 0, 356, "diplomacy", "ability_fx:agrarian_steal_pop", null, null, CancellationToken.None)
                .GetAwaiter().GetResult();
            Assert(!badAffinity.Succeeded &&
                   badAffinity.ErrorCode == "ExtraPreviewOutOfScope" &&
                   badAffinity.Feedback.Contains("diplomacy/ability_fx:<category>:<level|abilityName>", StringComparison.Ordinal) &&
                   badAffinity.Feedback.Contains("DynamicGroup", StringComparison.Ordinal) &&
                   badAffinity.Feedback.Contains("33=GameAbility", StringComparison.Ordinal) &&
                   badAffinity.Feedback.Contains("agrarian_steal_pop", StringComparison.Ordinal) &&
                   badAffinity.Feedback.Contains("cultures", StringComparison.Ordinal) &&
                   badAffinity.Feedback.Contains("use_affinity", StringComparison.Ordinal),
                $"diplomacy/ability_fx:<bad> must emit explicit valid syntax + cultures/use_affinity guidance:\n{badAffinity.Feedback}");

            var badLevel = LiveLateTelemetryPanel.ReadExtraPreviewAsync(
                view, 0, 356, "diplomacy", "ability_fx:Military:99", null, null, CancellationToken.None)
                .GetAwaiter().GetResult();
            Assert(!badLevel.Succeeded &&
                   badLevel.ErrorCode == "ExtraPreviewOutOfScope" &&
                   badLevel.Feedback.Contains("diplomacy/ability_fx:<category>:<level|abilityName>", StringComparison.Ordinal),
                $"Out-of-range ability_fx level must also emit explicit syntax guidance:\n{badLevel.Feedback}");
        });

        run("DeepR6A-6: Strict Round 6A file line caps (LateWarTelemetryPanels<=650, all others<=980) and zero LocalEmpire/EffectMapper in bridge files", () =>
        {
            (string Path, int Cap)[] owned =
            {
                ("src/HumankindLLMBridge/Orders/CombatAndAirPreviews.ArmyActions.cs", 980),
                ("src/HumankindLLMBridge/Extractors/UnitOperations.cs", 980),
                ("src/HumankindLLMBridge/Extractors/MilitaryAndCombatExtractor.CombatProps.cs", 980),
                ("src/HumankindArena.CliHost/Panels/FieldOperationsPanel.cs", 980),
                ("src/HumankindArena.CliHost/Panels/MilitaryAndDiplomacyPanels.ArmyActions.cs", 980),
                ("src/HumankindArena.CliHost/Panels/MilitaryRosterDetail.cs", 980),
                ("src/HumankindArena.CliHost/Panels/LateWarTelemetryPanels.cs", 650),
                ("src/HumankindArena.CliHost/Panels/LateWarTelemetryPanels.Compact.cs", 980),
                ("src/HumankindArena.CliHost/Panels/MilitaryAndDiplomacyPanels.Squadron.cs", 980),
                ("src/HumankindArena.Orchestrator/Tools/LiveLateTelemetryPanel.cs", 980),
                ("src/HumankindArena.Orchestrator/Tests/DeepRound06AArmyActionsOpsLateWarTests.cs", 980)
            };

            foreach (var (rel, cap) in owned)
            {
                Assert(V065FileExists(rel), $"Missing Round 6A file: {rel}");
                int lines = V065LineCount(rel);
                Assert(lines > 0 && lines <= cap, $"{rel} has {lines} lines (ceiling {cap}).");
            }

            foreach (string bridgeFile in new[]
                     {
                         "src/HumankindLLMBridge/Orders/CombatAndAirPreviews.ArmyActions.cs",
                         "src/HumankindLLMBridge/Extractors/UnitOperations.cs",
                         "src/HumankindLLMBridge/Extractors/MilitaryAndCombatExtractor.CombatProps.cs"
                     })
            {
                string code = V065Code(bridgeFile);
                Assert(!code.Contains("LocalEmpire", StringComparison.OrdinalIgnoreCase) &&
                       !code.Contains("EffectMapper", StringComparison.Ordinal) &&
                       !code.Contains("DefinitionInspector", StringComparison.Ordinal),
                    $"{bridgeFile} must contain ZERO LocalEmpire / EffectMapper / DefinitionInspector tokens.");
            }
        });
    }
}
