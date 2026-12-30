using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    internal static void RunCycle3EPureForwardingTests(Action<string, Action> Run)
    {
        Run("Cycle3E-1: Nuclear Strikes, Active Ransacks, Active Infiltrations & Air Summary survive severe militarySubBudget compaction in [L2.9]", () =>
        {
            var manuals = new ManualRepository(Path.Combine(TestProjectRoot, "manuals"));
            var v = BuildBaseEra1View();
            v.Meta.BridgeVersion = "0.6.17";
            v.Meta.Turn = 240;
            v.EraAndCulture.CurrentEraIndex = 6;
            v.Military.OwnArmies.Clear();
            for (int i = 0; i < 28; i++)
            {
                v.Military.OwnArmies.Add(new ArmyCompleteState
                {
                    ArmyGuid = 5000UL + (ulong)i,
                    OwnerEmpireIndex = 0,
                    Column = 10 + (i % 20),
                    Row = 10 + (i / 20),
                    TileIndex = (10 + (i / 20)) * v.Meta.WorldWidth + (10 + (i % 20)),
                    TerritoryIndex = 3,
                    IsLocked = false,
                    MovementSpeed = 6f,
                    CombatStrength = 180f,
                    Units = new List<UnitCompleteState>
                    {
                        new() { UnitGuid = 9000UL + (ulong)i, DefinitionName = "Unit_Era6_Tank", LocalizedName = "Tank", CombatStrength = 60f, HealthRatio = 1f, MovementRatio = 1f }
                    }
                });
            }
            for (int i = 0; i < 16; i++)
            {
                v.Military.VisibleForeignArmies.Add(new ArmyCompleteState
                {
                    ArmyGuid = 8000UL + (ulong)i,
                    OwnerEmpireIndex = 1,
                    Column = 35 + (i % 15),
                    Row = 15 + (i / 15),
                    TileIndex = (15 + (i / 15)) * v.Meta.WorldWidth + (35 + (i % 15)),
                    TerritoryIndex = 7,
                    CombatStrength = 160f,
                    HealthRatio = 1f,
                    Units = new List<UnitCompleteState>
                    {
                        new() { UnitGuid = 9500UL + (ulong)i, DefinitionName = "Unit_Era6_LineInfantry", LocalizedName = "Riflemen", CombatStrength = 55f, HealthRatio = 1f }
                    }
                });
            }
            v.Military.ActiveNuclearStrikes.Add(new NuclearStrikeDto
            {
                InstigatorEmpireIndex = 1,
                TargetEmpireIndex = 0,
                TargetTileIndex = 15 * v.Meta.WorldWidth + 20,
                TargetColumn = 20,
                TargetRow = 15,
                Radius = 3,
                TurnLaunched = 239,
                TurnToTrigger = 241
            });
            v.Military.ActiveRansacks.Add(new ActiveRansackDto
            {
                ArmyGuid = 8001UL,
                ArmyEmpireIndex = 1,
                TargetEmpireIndex = 0,
                TileIndex = 15 * v.Meta.WorldWidth + 21,
                Column = 21,
                Row = 15,
                DistrictDefinitionName = "Extension_Base_Industry",
                InitialDuration = 3,
                RemainingTurns = 2
            });
            v.Military.ActiveInfiltrations.Add(new ActiveInfiltrationDto
            {
                ArmyGuid = 5001UL,
                ArmyEmpireIndex = 0,
                TargetEmpireIndex = 1,
                TileIndex = 16 * v.Meta.WorldWidth + 36,
                Column = 36,
                Row = 16,
                InfiltrationType = "WatchCity",
                InfiltrationTurnsRemaining = 1,
                EffectTurnsRemaining = 5
            });
            v.Military.OwnSquadrons.Add(new SquadronCompleteState
            {
                SquadronGuid = 7701UL,
                OwnerEmpireIndex = 0,
                Column = 20,
                Row = 15,
                SquadronState = "Idle",
                CombatStrength = 85f,
                AttackRange = 14f,
                MovementRatio = 1f,
                UnitCount = 2
            });
            v.Military.AirportTileIndices.Add(15 * v.Meta.WorldWidth + 20);

            var (prompt, _, _) = TurnPromptAssembler.AssembleWithReport(v, manuals);
            Assert(prompt.Contains("[NUCLEAR STRIKE IN PROGRESS]", StringComparison.Ordinal) &&
                   prompt.Contains("E1 -> E0 @ (20,15)", StringComparison.Ordinal) &&
                   prompt.Contains("**Active Ransacks**", StringComparison.Ordinal) &&
                   prompt.Contains("**Own Active Infiltrations (`agent_action`)**", StringComparison.Ordinal) &&
                   prompt.Contains("**Air Force & Strategic Infrastructure (`air_command`)**", StringComparison.Ordinal),
                "Nuclear strikes, active ransacks, active infiltrations, and air summary must be hoisted above armies so militarySubBudget clipping never drops them.");
            Assert(prompt.Contains("(+4 more in `view_panel(tab=\"military\")`)", StringComparison.Ordinal),
                "Compact spatial index must explicitly report (+N more in view_panel(tab=\"military\")) when >12 foreign armies are visible.");
            Assert(prompt.Contains("multi-turn approach via `maxTurns`", StringComparison.Ordinal) &&
                   !prompt.Contains("v1 only adjacent targets", StringComparison.Ordinal),
                "CoreAndEconomyPromptSection must advertise maxTurns multi-turn battle_preview instead of stale 'v1 only adjacent targets'.");
        });

        Run("Cycle3E-2: Unclaimed territories and paginated view_panel renderers never silently truncate, and BattleReport links roster + on-demand bombard preview", () =>
        {
            var manuals = new ManualRepository(Path.Combine(TestProjectRoot, "manuals"));
            var v = BuildBaseEra1View();
            v.Meta.BridgeVersion = "0.6.17";
            v.Map.ExploredTerritories.Clear();
            for (int t = 1; t <= 11; t++)
            {
                v.Map.ExploredTerritories.Add(new TerritoryCompleteState
                {
                    TerritoryIndex = t,
                    Name = $"Wilds_{t}",
                    OwnerEmpireIndex = -1,
                    SettlementStatus = "None",
                    AnyClaimableTile = true,
                    SettleInfluenceCost = 10f * t,
                    ExploredRatio = 0.5f,
                    VisualCenterColumn = 5 + t,
                    VisualCenterRow = 5
                });
                v.Map.ExploredHexTiles.Add(new(){TileIndex=t,Column=t,TerritoryIndex=t,VisibilityState="LiveVisible"});
            }
            var (prompt, _) = TurnPromptAssembler.Assemble(v, manuals);
            Assert(prompt.Contains("(+3 more in `map_atlas`)", StringComparison.Ordinal) ||
                   prompt.Contains("(+7 more in `map_atlas`)", StringComparison.Ordinal),
                "Prompt unclaimed land summary must disclose (+N more in map_atlas) when capped.");

            // Damaged districts >8 are not silently dropped in cities panel alerts.
            var city = v.Settlements[0];
            for (int d = 0; d < 10; d++)
            {
                city.Districts.Add(new DistrictCompleteState
                {
                    DistrictGuid = 300UL + (ulong)d,
                    DefinitionName = "Extension_Base_Food",
                    LocalizedName = $"Quarter_{d}",
                    DistrictType = "Extension",
                    Column = 20 + d,
                    Row = 15,
                    TileIndex = 15 * v.Meta.WorldWidth + 20 + d,
                    HealthRatio = 0.5f
                });
            }
            string alertLine = EnginePanelInspector.FormatDistrictStatusAlertLine(city);
            Assert(alertLine.Contains("Quarter_0", StringComparison.Ordinal) &&
                   alertLine.Contains("Quarter_9", StringComparison.Ordinal),
                "FormatDistrictStatusAlertLine must not silently drop damaged districts past index 8.");

            // BattleReport links battle:<id>:roster and points to on-demand bombard preview instead of stale NotAvailable(async).
            v.Military.ActiveBattles.Add(new BattleCompleteState
            {
                BattleGuid = 99123UL,
                AttackerEmpireIndex = 0,
                DefenderEmpireIndex = 1,
                BattleState = "Deployment",
                Report = new BattleReportDto
                {
                    Available = true,
                    RoundCount = 1,
                    AttackerEmpireIndex = 0,
                    DefenderEmpireIndex = 1,
                    Units = Enumerable.Range(0, 10).Select(i => new BattleReportUnitDto
                    {
                        UnitGuid = 4000UL + (ulong)i,
                        EmpireIndex = 0,
                        DefinitionName = $"Unit_Era2_Sword_{i}",
                        HealthRatio = 0.8f,
                        IsVisibleToViewer = true
                    }).ToList()
                },
                Reinforcements = Enumerable.Range(0, 5).Select(i => new BattleReinforcementDto
                {
                    ArmyGuid = 6000UL + (ulong)i,
                    EmpireIndex = 0,
                    DistanceToBattle = i + 1,
                    CanJoin = true,
                    IsVisibleToViewer = true
                }).ToList()
            });
            string milPanel = EnginePanelInspector.InspectPanel(v, "military", null);
            Assert(milPanel.Contains("battle:99123:roster", StringComparison.Ordinal) &&
                   milPanel.Contains("bombard:<op>:<ownFormationId>:<unitId(s)>:<x>:<y>", StringComparison.Ordinal) &&
                   !milPanel.Contains("Bombard preview not available", StringComparison.Ordinal) &&
                   !milPanel.Contains("NotAvailable(async)", StringComparison.Ordinal) &&
                   milPanel.Contains("armyId=`6004`", StringComparison.Ordinal),
                $"Military panel must link battle roster, point to on-demand bombard preview, and show all reinforcements.\nPanel:\n{milPanel}");
        });

        Run("Cycle3E-3: Manuals scrub fixed 100-Food box contradiction, keep charter within 14,960..15,580 chars, and keep every manual line <= 900 chars", () =>
        {
            string manualDir = Path.Combine(TestProjectRoot, "manuals");
            string[] files = Directory.GetFiles(manualDir, "*.md").OrderBy(f => f, StringComparer.Ordinal).ToArray();
            Assert(files.Length == 7, $"Expected 7 manual chapters, found {files.Length}.");

            foreach (string path in files)
            {
                string[] lines = File.ReadAllLines(path);
                int maxLen = lines.Length == 0 ? 0 : lines.Max(l => l.Length);
                Assert(maxLen <= 900, $"{Path.GetFileName(path)} exceeded 900 chars/line (max={maxLen}).");
            }

            string m00 = File.ReadAllText(Path.Combine(manualDir, "00_core_rules_charter.md"));
            string m02 = File.ReadAllText(Path.Combine(manualDir, "02_settlements_districts_and_economy.md"));
            string m06 = File.ReadAllText(Path.Combine(manualDir, "06_action_tools_and_protocol_reference.md"));

            Assert(m00.Length is >= 14_960 and <= 15_580,
                $"manuals/00_core_rules_charter.md must stay strictly within 14,960..15,580 chars (got {m00.Length}).");
            Assert(m02.Length > 16_000,
                $"manuals/02 must stay > 16,000 chars (got {m02.Length}).");
            Assert(!m02.Contains("fixed 100-Food box", StringComparison.OrdinalIgnoreCase) &&
                   !m02.Contains("fixed `100`-Food box", StringComparison.OrdinalIgnoreCase) &&
                   m02.Contains("GrowthLimit", StringComparison.Ordinal) &&
                   m02.Contains("view_panel(tab=\"rules\", targetId=\"stability_revolution\")", StringComparison.Ordinal),
                "manuals/02 must remove the 'fixed 100-Food box' contradiction and point to live GrowthLimit & rules panel.");
            Assert(!m06.Contains("Bombard preview not available", StringComparison.OrdinalIgnoreCase) &&
                   m06.Contains("bombard:<air_strike|artillery_strike|missile_strike>", StringComparison.Ordinal) &&
                   m06.Contains("view_panel(tab=\"rules\"", StringComparison.Ordinal),
                "manuals/06 must replace stale bombard note with live bombard preview and rules panel selectors.");
        });

        Run("Cycle3E-4: Live ReligionAndCivicsPanels never fabricates '50% EnactCost' or hardcoded Civics_Religion01..05 claims, and panels expose native preview footers", () =>
        {
            var v = BuildBaseEra1View();
            v.Meta.BridgeVersion = "0.6.17";
            v.CultureAndCivics.Civics = new List<CivicStateDto>
            {
                new()
                {
                    DefinitionName = "Civics_Religion01",
                    LocalizedName = "Religious Rites",
                    Status = "Enacted",
                    ActiveChoiceName = "Civics_Religion01_Choice01",
                    LocalizedActiveChoiceName = "Communal Rites",
                    IsReversible = true,
                    CancelFailureFlags = "None",
                    ForbiddenCivic = "Civics_Religion06"
                },
                new()
                {
                    DefinitionName = "Civics_Religion06",
                    LocalizedName = "Irreligion",
                    Status = "Available",
                    CanEnactNow = true,
                    IsReversible = false,
                    Choices = new List<CivicChoiceDto>
                    {
                        new() { ChoiceIndex = 0, Name = "Civics_Religion06_Choice01", LocalizedName = "Secularism" },
                        new() { ChoiceIndex = 1, Name = "Civics_Religion06_Choice02", LocalizedName = "State Atheism" }
                    }
                }
            };
            string civPanel = EnginePanelInspector.InspectPanel(v, "civics", null);
            Assert(!civPanel.Contains("50%` EnactCost", StringComparison.Ordinal) &&
                   !civPanel.Contains("50% EnactCost", StringComparison.Ordinal) &&
                   !civPanel.Contains("AUTO-CANCELS 1 ENACTED RELIGIOUS CIVIC", StringComparison.Ordinal) &&
                   civPanel.Contains("[IRREVERSIBLE", StringComparison.Ordinal) &&
                   civPanel.Contains("Conflicts with enacted civic(s)", StringComparison.Ordinal),
                $"Live civics panel must rely on native IsReversible/ForbiddenCivic and never emit hardcoded 50% EnactCost.\nPanel:\n{civPanel}");

            string citiesPanel = EnginePanelInspector.InspectPanel(v, "cities", null);
            string relPanel = EnginePanelInspector.InspectPanel(v, "religion", null);
            string dipPanel = EnginePanelInspector.InspectPanel(v, "diplomacy", null);
            string econPanel = EnginePanelInspector.InspectPanel(v, "economy", null);
            Assert(citiesPanel.Contains(":outputs:", StringComparison.Ordinal) &&
                   relPanel.Contains("details:<religionId>", StringComparison.Ordinal) &&
                   dipPanel.Contains(":warscore", StringComparison.Ordinal) &&
                   econPanel.Contains("trade_node:<terrIdx>", StringComparison.Ordinal),
                "Paginated cities/religion/diplomacy/economy panels must include contextual native preview footer hints.");
        });

        Run("Cycle3E-5: Live SettlementPanels reads native workplace slots or points to live outputs preview without hardcoded 5-district guessing, and Settler/Influence checks use native fields", () =>
        {
            var liveCity = new SettlementCompleteState
            {
                SettlementGuid = 791,
                Name = "Babylon",
                Status = "City",
                BuiltInfrastructuresObserved = true,
                OwnDistrictsTotalCount = 2,
                Workplaces = new List<WorkplaceSlotDto>
                {
                    new() { WorkplaceType = "Food", AssignedPopulation = 6, MaxSlots = 6, GainPerPopulation = 10f },
                    new() { WorkplaceType = "Science", AssignedPopulation = 4, MaxSlots = 4, GainPerPopulation = 12f }
                },
                Districts = new List<DistrictCompleteState>
                {
                    new() { DefinitionName = "Extension_Base_Food", LocalizedName = "Farmers Quarter", DistrictType = "Extension", AllowsBoroughExtension = true, TileIndex = 101, Column = 21, Row = 15, Yields = new FimsDto { Food = 10f } },
                    new() { DefinitionName = "Extension_Era1_Babylon_EQ", LocalizedName = "Astronomy House", DistrictType = "Extension", AllowsBoroughExtension = true, TileIndex = 102, Column = 22, Row = 15, Yields = new FimsDto { Science = 15f } }
                },
                AvailableConstructions = new List<AvailableConstructionDto>
                {
                    new()
                    {
                        DefinitionName = "Extension_Era1_Babylon_EQ",
                        ImmediateCityGainLines = new List<PropertyBreakdownLineDto>
                        {
                            new() { Label = "ScienceWorkplaceNumberOfSlots", Gain = 2f }
                        }
                    }
                }
            };
            // Live district WITHOUT native slot DTO entry must NOT fabricate [LosesSlots:+1 Food]; directs to live preview instead.
            string foodOver = EnginePanelInspector.FormatQueuedOverbuildTag(liveCity, new QueuedConstructionDto { DefinitionName = "Extension_Base_Science", TargetTileIndex = 101 });
            Assert(!foodOver.Contains("[LosesSlots:+1 Food]", StringComparison.Ordinal) &&
                   foodOver.Contains("791:outputs:", StringComparison.Ordinal),
                $"Live settlement overbuild without native slot data must not fabricate hardcoded 5-district slots. Got: {foodOver}");

            // Emblematic Quarter WITH native ImmediateCityGainLines reports native slot count and FULL displacement accurately.
            string eqOver = EnginePanelInspector.FormatQueuedOverbuildTag(liveCity, new QueuedConstructionDto { DefinitionName = "Extension_Base_Industry", TargetTileIndex = 102 });
            Assert(eqOver.Contains("[LosesSlots:+2 Sci]", StringComparison.Ordinal) &&
                   eqOver.Contains("Science 4/4 FULL", StringComparison.Ordinal),
                $"Live Emblematic Quarter with native slot gains must surface native slot loss & full-slot displacement. Got: {eqOver}");

            // BalanceReading.Influence exact precision in found_outpost check (P2-5).
            var vInf = BuildBaseEra1View();
            vInf.Meta.BridgeVersion = "0.6.17";
            vInf.Economy.InfluenceStock = 20f;
            vInf.Economy.InfluenceStockExact = 19.99m;
            vInf.Military.OwnArmies.Add(new ArmyCompleteState
            {
                ArmyGuid = 501UL, OwnerEmpireIndex = 0, Column = 5, Row = 5, TileIndex = 5, TerritoryIndex = 9, IsLocked = false,
                Units = new List<UnitCompleteState> { new() { UnitGuid = 601UL, DefinitionName = "Unit_Era1_Scout", MovementRatio = 1f } }
            });
            vInf.Map.ExploredTerritories.Add(new TerritoryCompleteState
            {
                TerritoryIndex = 9, OwnerEmpireIndex = -1, SettlementStatus = "None", AnyClaimableTile = true, SettleInfluenceCost = 20f
            });
            vInf.Map.ExploredHexTiles.Add(new(){TileIndex=5,Column=5,TerritoryIndex=9,VisibilityState="LiveVisible"});
            var (canFound, foundReason) = ActionAvailabilityEvaluator.EvaluateToolAvailability("found_outpost", vInf);
            Assert(canFound && !foundReason.Contains("InsufficientInfluence", StringComparison.Ordinal),
                $"A regional estimate must not preempt a site-specific check. Got: canFound={canFound}, reason={foundReason}");
        });
    }
}
