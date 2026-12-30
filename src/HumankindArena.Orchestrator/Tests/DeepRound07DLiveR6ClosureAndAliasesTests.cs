using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    public static void RunDeepRound07DTests(Action<string, Action> run)
    {
        run("DeepR7D-1: DefinitionInspectionSession accepts verified unitAbility, grievance, and terrain alias resolutions and rejects unrelated cards", () =>
        {
            var view = BuildBaseEra1View();
            view.Meta.BridgeVersion = "0.6.17";
            view.Meta.EmpireIndex = 1;
            view.Meta.Turn = 356;
            view.Meta.SandboxFrame = 1500;
            view.Meta.GameId = "t356-r7d";
            view.Meta.LoadId = "definition-test";

            DefinitionInspectionDto MakeCard(string type, string resolvedDef, string localized, string? tagLine = null)
            {
                var dto = new DefinitionInspectionDto
                {
                    Succeeded = true,
                    ViewerEmpireIndex = 1,
                    Turn = 356,
                    SandboxFrame = 1500,
                    GameId = "t356-r7d", LoadId = view.Meta.LoadId,
                    Source = DefinitionInspectionCodes.SourceEngine,
                    DefinitionType = type,
                    DefinitionName = resolvedDef,
                    LocalizedName = localized
                };
                if (!string.IsNullOrEmpty(tagLine))
                {
                    dto.Groups.Add(new DefinitionEffectGroupDto
                    {
                        Context = "UnitAbility",
                        SimpleEffectLines = { tagLine }
                    });
                }
                return dto;
            }

            // unitAbility aliases (live R6 DeepSeek repros + TagAsAbility + UnitSpecialty localized title)
            var artilleryCard = MakeCard("unitAbility", "UnitAbility_Artillery", "Artillery", "TagAsAbility: Artillery");
            var breachCard = MakeCard("unitAbility", "UnitAbility_CanAttackFortification", "Siege", "TagAsAbility: CanBreach");
            var multiBombardCard = MakeCard("unitAbility", "UnitAbility_MultiBombardPerTurn", "Multi-Bombard", "TagAsAbility: MultiBombard");
            var missileCard = MakeCard("unitAbility", "UnitAbility_Prototype_Missile", "Missile", "TagAsAbility: MissileStrike");
            var decoyCard = MakeCard("unitAbility", "UnitAbility_ArmyDecoy", "Decoy", "TagAsAbility: ArmyDecoy");
            var bombardSpecialty = MakeCard("unitAbility", "UnitSpecialty_Bombard_Level1", "Bombard");

            Assert(DefinitionInspectionSession.MatchesRequest(new() { DefinitionType = "unitAbility", DefinitionName = "artillery_strike" }, artilleryCard, view) &&
                   DefinitionInspectionSession.MatchesRequest(new() { DefinitionType = "unitAbility", DefinitionName = "ArtilleryStrike" }, artilleryCard, view) &&
                   DefinitionInspectionSession.MatchesRequest(new() { DefinitionType = "unitAbility", DefinitionName = "UnitAbility_ArtilleryStrike" }, artilleryCard, view) &&
                   DefinitionInspectionSession.MatchesRequest(new() { DefinitionType = "unitAbility", DefinitionName = "CanBreach" }, breachCard, view) &&
                   DefinitionInspectionSession.MatchesRequest(new() { DefinitionType = "unitAbility", DefinitionName = "can_breach" }, breachCard, view) &&
                   DefinitionInspectionSession.MatchesRequest(new() { DefinitionType = "unitAbility", DefinitionName = "MultiBombard" }, multiBombardCard, view) &&
                   DefinitionInspectionSession.MatchesRequest(new() { DefinitionType = "unitAbility", DefinitionName = "missile_strike" }, missileCard, view) &&
                   DefinitionInspectionSession.MatchesRequest(new() { DefinitionType = "unitAbility", DefinitionName = "decoy" }, decoyCard, view) &&
                   DefinitionInspectionSession.MatchesRequest(new() { DefinitionType = "unitAbility", DefinitionName = "create_army_decoy" }, decoyCard, view) &&
                   DefinitionInspectionSession.MatchesRequest(new() { DefinitionType = "unitAbility", DefinitionName = "Bombard" }, bombardSpecialty, view) &&
                   !DefinitionInspectionSession.MatchesRequest(new() { DefinitionType = "unitAbility", DefinitionName = "artillery_strike" }, breachCard, view) &&
                   !DefinitionInspectionSession.MatchesRequest(new() { DefinitionType = "unitAbility", DefinitionName = "Stealth" }, artilleryCard, view),
                "unitAbility session alias matching must accept verified alias/TagAsAbility/title matches and reject unrelated abilities.");

            // grievance aliases (live R6 DeepSeek repro: Grievance_NotJoiningWar + snake_case + localized title)
            var notJoiningCard = MakeCard("grievance", "NotJoiningWar", "At Peace with my Enemy");
            var borderCard = MakeCard("grievance", "BorderFriction", "Claimed a Territory on our Border");
            Assert(DefinitionInspectionSession.MatchesRequest(new() { DefinitionType = "grievance", DefinitionName = "Grievance_NotJoiningWar" }, notJoiningCard, view) &&
                   DefinitionInspectionSession.MatchesRequest(new() { DefinitionType = "grievance", DefinitionName = "GrievanceType_NotJoiningWar" }, notJoiningCard, view) &&
                   DefinitionInspectionSession.MatchesRequest(new() { DefinitionType = "grievance", DefinitionName = "DiplomaticGrievanceTypeNotJoiningWar" }, notJoiningCard, view) &&
                   DefinitionInspectionSession.MatchesRequest(new() { DefinitionType = "grievance", DefinitionName = "not_joining_war" }, notJoiningCard, view) &&
                   DefinitionInspectionSession.MatchesRequest(new() { DefinitionType = "grievance", DefinitionName = "At Peace with my Enemy" }, notJoiningCard, view) &&
                   !DefinitionInspectionSession.MatchesRequest(new() { DefinitionType = "grievance", DefinitionName = "Grievance_NotJoiningWar" }, borderCard, view),
                "grievance session alias matching must accept Grievance_*/snake_case/localized title aliases and reject unrelated grievances.");

            // terrain aliases (live R6 DeepSeek repro: Terrain_Forest + RockyForest + WoodLand + NaturalModifier POI)
            var forestCard = MakeCard("terrain", "TerrainType_Forest", "Forest");
            var rockyForestCard = MakeCard("terrain", "TerrainType_RockyForest", "Rocky forest");
            var woodlandCard = MakeCard("terrain", "TerrainType_WoodLand", "Woodland");
            var oasisCard = MakeCard("terrain", "POI_NaturalModifier01", "Oasis");
            var prairieCard = MakeCard("terrain", "TerrainType_Prairie", "Prairie");
            Assert(DefinitionInspectionSession.MatchesRequest(new() { DefinitionType = "terrain", DefinitionName = "Terrain_Forest" }, forestCard, view) &&
                   DefinitionInspectionSession.MatchesRequest(new() { DefinitionType = "terrain", DefinitionName = "Forest" }, forestCard, view) &&
                   DefinitionInspectionSession.MatchesRequest(new() { DefinitionType = "terrain", DefinitionName = "rocky_forest" }, rockyForestCard, view) &&
                   DefinitionInspectionSession.MatchesRequest(new() { DefinitionType = "terrain", DefinitionName = "Terrain_Woodland" }, woodlandCard, view) &&
                   DefinitionInspectionSession.MatchesRequest(new() { DefinitionType = "terrain", DefinitionName = "NaturalModifier01" }, oasisCard, view) &&
                   DefinitionInspectionSession.MatchesRequest(new() { DefinitionType = "terrain", DefinitionName = "Oasis" }, oasisCard, view) &&
                   !DefinitionInspectionSession.MatchesRequest(new() { DefinitionType = "terrain", DefinitionName = "Terrain_Forest" }, prairieCard, view),
                "terrain session alias matching must accept Terrain_*/snake_case/NaturalModifier/localized aliases and reject unrelated terrains.");
        });

        run("DeepR7D-2: military/operations collapses identical specialist units per army, keeps distinct units separate, and stays <10KB at T356 scale", () =>
        {
            var view = BuildBaseEra1View();
            view.Meta.Turn = 356;
            view.Meta.EmpireIndex = 0;
            view.Military.OwnArmies.Clear();

            // 30 standard combat armies (omitted) + 20 stacked specialist armies (4x identical units each = 80 specialist units)
            for (int i = 0; i < 30; i++)
            {
                view.Military.OwnArmies.Add(new ArmyCompleteState
                {
                    ArmyGuid = (ulong)(11000 + i), OwnerEmpireIndex = 0, Column = i % 20, Row = 2,
                    TileIndex = 2 * view.Meta.WorldWidth + (i % 20), IsLocked = false,
                    Units = { new UnitCompleteState { UnitGuid = (ulong)(21000 + i), DefinitionName = "Unit_Era6_MainBattleTank", HealthRatio = 1f, MovementRatio = 1f, OwnAbilityTags = new() } }
                });
            }

            // Army 19001: 4 identical Siege Howitzers + 1 Howitzer with 50% movement (must stay separate!)
            var howitzers = new List<UnitCompleteState>();
            for (int u = 0; u < 4; u++)
            {
                howitzers.Add(new UnitCompleteState
                {
                    UnitGuid = (ulong)(30001 + u), DefinitionName = "LandUnit_Era5_Common_SiegeHowitzers",
                    AttackRange = 6f, HealthRatio = 1f, MovementRatio = 1f, LandSpeed = 4f,
                    OwnAbilityTags = new() { "Artillery", "MultiBombard", "CanBreach" },
                    Operations = new UnitOperationsDto { BombardPerTurn = 1f },
                    OwnCondition = new OwnUnitConditionDto { BombardCenterStrengthBonus = 5f, BombardSplashStrengthBonus = -10f }
                });
            }
            howitzers.Add(new UnitCompleteState
            {
                UnitGuid = 30099UL, DefinitionName = "LandUnit_Era5_Common_SiegeHowitzers",
                AttackRange = 6f, HealthRatio = 1f, MovementRatio = 0.5f, LandSpeed = 4f,
                OwnAbilityTags = new() { "Artillery", "MultiBombard", "CanBreach" },
                Operations = new UnitOperationsDto { BombardPerTurn = 1f },
                OwnCondition = new OwnUnitConditionDto { BombardCenterStrengthBonus = 5f, BombardSplashStrengthBonus = -10f }
            });
            view.Military.OwnArmies.Add(new ArmyCompleteState
            {
                ArmyGuid = 19001UL, OwnerEmpireIndex = 0, Column = 12, Row = 10,
                TileIndex = 10 * view.Meta.WorldWidth + 12, IsLocked = false, Units = howitzers
            });

            // 19 more T356 specialist armies (Missile Cruisers & Stealth Spies, 4 identical units each = 76 more units)
            for (int a = 0; a < 19; a++)
            {
                bool isFleet = a % 2 == 0;
                var units = new List<UnitCompleteState>();
                for (int u = 0; u < 4; u++)
                {
                    units.Add(isFleet
                        ? new UnitCompleteState
                        {
                            UnitGuid = (ulong)(31000 + a * 10 + u), DefinitionName = "NavalUnit_Era6_Common_MissileCruisers",
                            AttackRange = 5f, HealthRatio = 1f, MovementRatio = 1f, LandSpeed = 8f,
                            OwnAbilityTags = new() { "Artillery", "ScreeningShip" },
                            Operations = new UnitOperationsDto { BombardPerTurn = 1f }
                        }
                        : new UnitCompleteState
                        {
                            UnitGuid = (ulong)(31000 + a * 10 + u), DefinitionName = "LandUnit_Era6_Common_SpecialForces",
                            AttackRange = 2f, HealthRatio = 1f, MovementRatio = 1f, LandSpeed = 6f,
                            OwnAbilityTags = new() { "Agent", "Stealth", "WatchCity", "TrackArmy", "ArmyDecoy" },
                            Operations = new UnitOperationsDto { HackingRadius = 2f },
                            OwnCondition = new OwnUnitConditionDto { StealthValue = 100f, StealthMax = 100f, StealthRegen = 20f, HasPlacedDecoyThisTurn = false }
                        });
                }
                view.Military.OwnArmies.Add(new ArmyCompleteState
                {
                    ArmyGuid = (ulong)(19100 + a), OwnerEmpireIndex = 0, Column = 15 + (a % 10), Row = 12 + (a / 10),
                    TileIndex = (12 + (a / 10)) * view.Meta.WorldWidth + 15 + (a % 10), IsLocked = false, Units = units
                });
            }

            string opsPanel = EnginePanelInspector.InspectPanel(view, "military", "operations");
            Assert(opsPanel.Length < 10000,
                $"T356-scale military/operations with 20 stacked specialist armies (81 specialist units) must stay strictly <10KB (len={opsPanel.Length}):\n{opsPanel}");
            Assert(opsPanel.Contains("- 4x LandUnit_Era5_Common_SiegeHowitzers (unitIds: 30001, 30002, 30003, 30004)", StringComparison.Ordinal) &&
                   opsPanel.Contains("- unitId=30099 LandUnit_Era5_Common_SiegeHowitzers", StringComparison.Ordinal) &&
                   opsPanel.Contains("- 4x NavalUnit_Era6_Common_MissileCruisers (unitIds: 31000, 31001, 31002, 31003)", StringComparison.Ordinal) &&
                   opsPanel.Contains("- 4x LandUnit_Era6_Common_SpecialForces (unitIds: 31010, 31011, 31012, 31013)", StringComparison.Ordinal) &&
                   opsPanel.Contains("Omitted 30 standard combat armies", StringComparison.Ordinal),
                $"military/operations must collapse identical stacked specialists while preserving every unitId and distinct units:\n{opsPanel}");
        });

        run("DeepR7D-3: economy/late_society summarizes 91-link transit graph into 1 line (<10KB) while keeping economy/transit complete and <6 fixtures verbatim", () =>
        {
            var view = BuildBaseEra1View();
            view.Meta.Turn = 356;
            view.Meta.EmpireIndex = 0;
            view.Map.ExploredTerritories = Enumerable.Range(0, 60)
                .Select(i => new TerritoryCompleteState { TerritoryIndex = i, Name = $"Territory_{i:00}" })
                .ToList();

            var links91 = new List<TransitLineDto>(91);
            for (int i = 0; i < 91; i++)
            {
                bool failed = i >= 70;
                string kind = (i % 4) switch { 0 => "Trainline", 1 => "PrimaryLandTransit", 2 => "SeaRoute", _ => "AirRoute" };
                links91.Add(new TransitLineDto
                {
                    TransitKind = kind,
                    LeftTerritoryIndex = i % 50,
                    RightTerritoryIndex = (i + 1) % 50,
                    LeftEndpointTileIndex = 100 + i,
                    RightEndpointTileIndex = 200 + i,
                    TurnNumberAtFirstActivation = failed ? null : 200 + i,
                    NumberOfTradeRoad = failed ? null : 2,
                    TransitConnexionFlags = "SameEmpire",
                    PathResultStatus = failed ? "Fail" : "Success",
                    PathStepCount = failed ? null : 5
                });
            }

            view.LateSocietyEconomy = new LateSocietyEconomyTelemetryDto
            {
                ViewerEmpireIndex = 0, Turn = 356, SandboxFrame = 900,
                ExploredTransitLinks = links91
            };

            string lateSoc = LateSocietyEconomyPanels.FormatLateTelemetry(view, view.LateSocietyEconomy);
            Assert(lateSoc.Length < 4000 &&
                   lateSoc.Contains("### Explored Transit Links (91)", StringComparison.Ordinal) &&
                   lateSoc.Contains("91 total (70 active, 21 failed;", StringComparison.Ordinal) &&
                   lateSoc.Contains("view_panel(tab=\"economy\", targetId=\"transit\")", StringComparison.Ordinal) &&
                   !lateSoc.Contains("Steps=`5`", StringComparison.Ordinal),
                $"economy/late_society must summarize 91-link transit graph instead of dumping every link:\n{lateSoc}");

            // Dedicated economy/transit view remains complete with all active links + collapsed failed pairs.
            string fullTransit = LateSocietyEconomyPanels.FormatTransitNetwork(view, links91);
            Assert(fullTransit.Contains("**[Trainline]", StringComparison.Ordinal) &&
                   fullTransit.Contains("Steps=`5`", StringComparison.Ordinal) &&
                   fullTransit.Contains("Failed/unreachable transit pairs (21)", StringComparison.Ordinal),
                $"economy/transit must remain untouched and complete:\n{fullTransit}");
        });

        run("DeepR7D-4: cities/<cityId>:actions derives concrete live status for revolution and unclaim_wonder with strict seat isolation", () =>
        {
            var view = BuildBaseEra1View();
            view.Meta.EmpireIndex = 0;
            view.Meta.Turn = 356;
            view.Meta.RevolutionState = "None";
            view.Economy.RevolutionPointStock = 0f;
            view.Economy.RevolutionPointNet = 0f;
            view.WondersAndProjects = new WondersAndProjectsState
            {
                ClaimableWondersTotalCount = 0,
                ArtificialWonders = new List<ArtificialWonderDto>
                {
                    new() { DefinitionName = "Extension_ArtificialWonder_Era1_Pyramids", Status = "Built", IsBuilt = true, ClaimerEmpireIndex = 0, ClaimedByEmpireIndex = 0, IsClaimedByViewer = true },
                    new() { DefinitionName = "Extension_ArtificialWonder_Era5_EiffelTower", Status = "Claimed", IsBuilt = false, ClaimerEmpireIndex = 2, ClaimedByEmpireIndex = 2, IsClaimedByViewer = false, UnclaimAvailabilityKnown = true, CanUnclaimNow = true }
                }
            };
            view.Settlements = new List<SettlementCompleteState>
            {
                new()
                {
                    SettlementGuid = 818, Name = "Assur", Status = "City", Population = 147,
                    StabilityCurrent = 100f, CurrentPublicOrderState = "Jubilation",
                    SettlementActionSummaries = new List<SettlementActionSummaryDto>
                    {
                        new() { OperationName = "revolution", ActionName = "RevolutionState" },
                        new() { OperationName = "unclaim_wonder", ActionName = "UnclaimArtificialWonder" }
                    }
                }
            };

            // Live calm empire + 0 own claimed unbuilt wonders (foreign claimed wonder MUST be ignored).
            string calmActions = EnginePanelInspector.InspectPanel(view, "cities", "818:actions");
            Assert(calmActions.Contains("- revolution | inactive (RevolutionStock=0, RevolutionNet=0/t, Stability=100%, Order=Jubilation) | read-only status (no resource cost)", StringComparison.Ordinal) &&
                   calmActions.Contains("- unclaim_wonder | unavailable (0 claimed unbuilt wonders) | no resource cost", StringComparison.Ordinal) &&
                   !calmActions.Contains("EiffelTower", StringComparison.Ordinal),
                $"Calm live 818:actions must render concrete revolution & unclaim_wonder statuses without leaking foreign wonders:\n{calmActions}");

            // Escalating revolution + viewer's own claimed unbuilt wonder ready to unclaim.
            view.Economy.RevolutionPointStock = 42f;
            view.Economy.RevolutionPointNet = 8f;
            view.Settlements[0].StabilityCurrent = 18f;
            view.Settlements[0].CurrentPublicOrderState = "Unrest";
            view.WondersAndProjects.ArtificialWonders.Add(new ArtificialWonderDto
            {
                DefinitionName = "Extension_ArtificialWonder_Era6_SydneyOperaHouse",
                Status = "Claimed", IsBuilt = false,
                ClaimerEmpireIndex = 0, ClaimedByEmpireIndex = 0, IsClaimedByViewer = true,
                UnclaimAvailabilityKnown = true, CanUnclaimNow = true
            });
            string activeActions = EnginePanelInspector.InspectPanel(view, "cities", "818:actions");
            Assert(activeActions.Contains("- revolution | ACTIVE / escalating (RevolutionStock=42, RevolutionNet=+8/t, Stability=18%, Order=Unrest)", StringComparison.Ordinal) &&
                   activeActions.Contains("- unclaim_wonder | available (1 claimed unbuilt wonder(s): Extension_ArtificialWonder_Era6_SydneyOperaHouse) | no resource cost", StringComparison.Ordinal),
                $"Escalating revolution and claimable own wonder must render concrete active/available states:\n{activeActions}");

            // Claimed wonder already InConstruction (CanUnclaimNow=false) -> unavailable with reason.
            view.WondersAndProjects.ArtificialWonders[^1].Status = "InConstruction";
            view.WondersAndProjects.ArtificialWonders[^1].CanUnclaimNow = false;
            view.WondersAndProjects.ArtificialWonders[^1].UnclaimFailureFlags = "AlreadyInConstruction";
            string blockedWonder = EnginePanelInspector.InspectPanel(view, "cities", "818:actions");
            Assert(blockedWonder.Contains("- unclaim_wonder | unavailable (1 claimed unbuilt wonder(s), none unclaimable: Extension_ArtificialWonder_Era6_SydneyOperaHouse [InConstruction, AlreadyInConstruction])", StringComparison.Ordinal),
                $"InConstruction claimed wonder must show unavailable with exact reason:\n{blockedWonder}");
        });

        run("DeepR7D-5: cities/<cityId>:workforce emits starvation-vacancy crisis note with live GrowthNet, Food open slots, policy, and levers without false alarms", () =>
        {
            var view = BuildBaseEra1View();
            view.Settlements = new List<SettlementCompleteState>
            {
                new()
                {
                    SettlementGuid = 818, Name = "Assur", Status = "City",
                    Population = 147, PopulationLimit = 173,
                    GrowthNet = -240.087f,
                    PopulationAssignmentPolicyName = "Balanced",
                    WorkplacePriorityOrder = new List<string> { "Industry", "Food", "Money", "Science" },
                    Workplaces = new List<WorkplaceSlotDto>
                    {
                        new() { WorkplaceType = "Food", AssignedPopulation = 57, MaxSlots = 60, GainPerPopulation = 10 },
                        new() { WorkplaceType = "Industry", AssignedPopulation = 50, MaxSlots = 50, GainPerPopulation = 10 },
                        new() { WorkplaceType = "Money", AssignedPopulation = 36, MaxSlots = 36, GainPerPopulation = 10 },
                        new() { WorkplaceType = "Science", AssignedPopulation = 4, MaxSlots = 27, GainPerPopulation = 10 }
                    }
                }
            };

            string starvingOpen = EnginePanelInspector.InspectPanel(view, "cities", "818:workforce");
            Assert(starvingOpen.Contains("Starvation Crisis Note", StringComparison.Ordinal) &&
                   starvingOpen.Contains("-240.087/t", StringComparison.Ordinal) &&
                   starvingOpen.Contains("`Food` Open=`3`", StringComparison.Ordinal) &&
                   starvingOpen.Contains("Policy=`Balanced`", StringComparison.Ordinal) &&
                   starvingOpen.Contains("city_workers", StringComparison.Ordinal) &&
                   starvingOpen.Contains("city_admin(op=\"policy\"", StringComparison.Ordinal),
                $"Starving city with open Food slots must emit actionable Starvation Crisis Note:\n{starvingOpen}");

            // Even with Food slots full (Open=0), starving city under non-Food policy still emits policy lever note.
            view.Settlements[0].Workplaces[0].AssignedPopulation = 60;
            string starvingFullBalanced = EnginePanelInspector.InspectPanel(view, "cities", "818:workforce");
            Assert(starvingFullBalanced.Contains("Starvation Crisis Note", StringComparison.Ordinal) &&
                   starvingFullBalanced.Contains("`Food` Open=`0`", StringComparison.Ordinal) &&
                   starvingFullBalanced.Contains("not Food-focused", StringComparison.Ordinal) &&
                   starvingFullBalanced.Contains("city_admin(op=\"policy\"", StringComparison.Ordinal),
                $"Starving city with full Food slots under non-Food policy must still surface policy lever:\n{starvingFullBalanced}");

            // Food-focused policy with Food Open=0 -> no spurious crisis rebalance lever.
            view.Settlements[0].PopulationAssignmentPolicyName = "FoodPriority";
            view.Settlements[0].WorkplacePriorityOrder = new List<string> { "Food", "Industry", "Money", "Science" };
            string starvingFullFoodPolicy = EnginePanelInspector.InspectPanel(view, "cities", "818:workforce");
            Assert(!starvingFullFoodPolicy.Contains("Starvation Crisis Note", StringComparison.Ordinal),
                $"Already Food-focused city with 0 open Food slots must not emit redundant rebalance note:\n{starvingFullFoodPolicy}");

            // Healthy city (GrowthNet >= 0) -> never emits starvation note.
            view.Settlements[0].GrowthNet = 24f;
            view.Settlements[0].PopulationAssignmentPolicyName = "Balanced";
            view.Settlements[0].Workplaces[0].AssignedPopulation = 50;
            string healthy = EnginePanelInspector.InspectPanel(view, "cities", "818:workforce");
            Assert(!healthy.Contains("Starvation Crisis Note", StringComparison.Ordinal),
                $"Healthy city with positive GrowthNet must never emit Starvation Crisis Note:\n{healthy}");
        });

        run("DeepR7D-6: Bridge DefinitionInspector.Aliases.cs & .Extended.cs source contracts — dynamic DB lookups, zero EffectMapper/LocalEmpire, zero cross-partial static-init deps", () =>
        {
            string aliasesRaw = V065Source("src/HumankindLLMBridge/DefinitionInspector.Aliases.cs");
            string aliasesCode = StripCSharpComments(aliasesRaw);
            string extRaw = V065Source("src/HumankindLLMBridge/DefinitionInspector.Extended.cs");
            string extCode = StripCSharpComments(extRaw);

            foreach (string token in new[]
                     {
                         "FindUnitAbilityDynamic",
                         "FindBattleAbilityDynamic",
                         "TryResolveUnitSpecialtyDynamic",
                         "BuildUnitAbilityNotFoundMessage",
                         "FindTerrainTypeDynamic",
                         "FindBiomeDynamic",
                         "TryResolveNaturalModifierPoi",
                         "BuildTerrainNotFoundMessage",
                         "TryResolveGrievanceTypeDynamic",
                         "BuildGrievanceNotFoundMessage",
                         "Databases.GetDatabase<UnitAbility>(false)",
                         "Databases.GetDatabase<UnitSpecialty>(false)",
                         "Databases.GetDatabase<TerrainTypeDefinition>(false)",
                         "Databases.GetDatabase<PointOfInterestDefinition>(false)",
                         "DiplomaticGrievanceType"
                     })
            {
                Assert(aliasesCode.Contains(token, StringComparison.Ordinal),
                    $"DefinitionInspector.Aliases.cs must contain `{token}`.");
            }

            Assert(extCode.Contains("FindUnitAbilityDynamic(", StringComparison.Ordinal) &&
                   extCode.Contains("FindTerrainTypeDynamic(", StringComparison.Ordinal) &&
                   extCode.Contains("TryResolveGrievanceTypeDynamic(", StringComparison.Ordinal) &&
                   extCode.Contains("TryResolveNaturalModifierPoi(", StringComparison.Ordinal),
                "DefinitionInspector.Extended.cs must delegate unitAbility, terrain, and grievance resolution to DefinitionInspector.Aliases.cs.");

            Assert(!aliasesRaw.Contains("EffectMapper", StringComparison.Ordinal) &&
                   !aliasesRaw.Contains("LocalEmpire", StringComparison.OrdinalIgnoreCase) &&
                   !extRaw.Contains("EffectMapper", StringComparison.Ordinal) &&
                   !extRaw.Contains("LocalEmpire", StringComparison.OrdinalIgnoreCase),
                "DefinitionInspector.Aliases.cs and .Extended.cs must contain ZERO EffectMapper or LocalEmpire references.");

            string bridgeDir = Path.Combine(TestProjectRoot, "src", "HumankindLLMBridge");
            var defInspectorPartials = Directory.GetFiles(bridgeDir, "DefinitionInspector*.cs")
                .OrderBy(p => p, StringComparer.OrdinalIgnoreCase)
                .Select(p => (Path.GetFileName(p), File.ReadAllText(p)))
                .ToList();
            var violations = FindCrossPartialStaticInitViolations(defInspectorPartials);
            Assert(violations.Count == 0,
                $"Cross-partial static-init violation across DefinitionInspector*.cs:\n{string.Join("\n", violations)}");
        });

        run("DeepR7D-7: Strict Round 7D file line caps (LateSocietyEconomyPanels<=600, SettlementPanels<=970, DefinitionInspector<=850, all others<=980)", () =>
        {
            (string RelPath, int Cap)[] caps =
            {
                ("src/HumankindLLMBridge/DefinitionInspector.cs", 850),
                ("src/HumankindLLMBridge/DefinitionInspector.Extended.cs", 980),
                ("src/HumankindLLMBridge/DefinitionInspector.Aliases.cs", 980),
                ("src/HumankindArena.Orchestrator/Tools/DefinitionInspectionSession.cs", 980),
                ("src/HumankindArena.CliHost/Panels/FieldOperationsPanel.cs", 980),
                ("src/HumankindArena.CliHost/Panels/LateSocietyEconomyPanels.cs", 600),
                ("src/HumankindArena.CliHost/Panels/SettlementPanels.cs", 970),
                ("src/HumankindArena.CliHost/Panels/SettlementOperations.cs", 980),
                ("src/HumankindArena.Orchestrator/Tests/DeepRound07DLiveR6ClosureAndAliasesTests.cs", 980)
            };

            foreach (var (rel, cap) in caps)
            {
                Assert(V065FileExists(rel), $"Missing Round 7D file: {rel}");
                int lines = V065LineCount(rel);
                Assert(lines > 0 && lines <= cap, $"{rel} has {lines} lines (cap {cap}).");
            }
        });
    }
}
