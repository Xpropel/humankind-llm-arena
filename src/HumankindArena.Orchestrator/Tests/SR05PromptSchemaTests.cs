using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json.Nodes;
using System.Threading;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;

/// <summary>
/// SR-05 tests for R09 per-seat reserve-aware prompt policy wiring (EmpireTurnToolSession / PlayerTrial /
/// PromptBudgetPolicy), R08 unknown/zero/partial/complete military roster rendering, and HighCapacity
/// ActionAvailabilityEvaluator reason unclipping.
/// </summary>
public static class SR05PromptSchemaTests
{
    public static void Register(Action<string, Action> run)
    {
        run("SR05-1 (R09): ResolvePromptPolicy honors explicit output, per-seat MaxOutputTokens, schema, and serialized tool reserves", () =>
        {
            Assert(EmpireTurnToolSession.ResolvePromptPolicy(null, null) == PromptBudgetPolicy.Legacy80K,
                "Null ContextBudget must return Legacy80K.");

            var disabled = new PromptContextBudgetConfig { EnableHighCapacityPromptBudget = false };
            Assert(EmpireTurnToolSession.ResolvePromptPolicy(disabled, new LlmEndpointProfile { MaxOutputTokens = 262_144 }) == PromptBudgetPolicy.Legacy80K,
                "Disabled HighCapacity budget must return Legacy80K.");

            var stdCfg = new PromptContextBudgetConfig();
            var deepseek = new LlmEndpointProfile { MaxOutputTokens = 393_216 };
            var qwen = new LlmEndpointProfile { MaxOutputTokens = 262_144 };
            var pDeep = EmpireTurnToolSession.ResolvePromptPolicy(stdCfg, deepseek);
            var pQwen = EmpireTurnToolSession.ResolvePromptPolicy(stdCfg, qwen);
            Assert(pDeep == PromptBudgetPolicy.HighCapacity1M70 && pQwen == PromptBudgetPolicy.HighCapacity1M70,
                "Standard 1M/0.70 DeepSeek and Qwen profiles must resolve to HighCapacity1M70.");

            // Higher explicit OutputReserveTokens must tighten the resolved policy (not ignore via 3-arg overload).
            var tightCfg = new PromptContextBudgetConfig
            {
                ContextWindowTokens = 1_000_000,
                TargetContextUtilizationRatio = 0.70,
                OutputReserveTokens = 550_000,
                SystemAndToolSchemaReserveTokens = 50_000,
                EnableHighCapacityPromptBudget = true
            };
            var pTightCfg = EmpireTurnToolSession.ResolvePromptPolicy(tightCfg, qwen);
            Assert(pTightCfg.IsHighCapacity &&
                   PromptBudgetPolicy.ComputeEffectiveInputTokens(1_000_000, 0.70, true, 550_000, 50_000) == 400_000 &&
                   pTightCfg.TargetUserPromptChars < PromptBudgetPolicy.HighCapacity1M70.TargetUserPromptChars &&
                   pTightCfg.ContinuationHardBudgetChars < PromptBudgetPolicy.HighCapacity1M70.ContinuationHardBudgetChars,
                $"Explicit reserves (550k+50k) must scale below HighCapacity1M70 (got target={pTightCfg.TargetUserPromptChars}).");

            // Per-seat MaxOutputTokens larger than OutputReserveTokens must dominate reserve calculation.
            var hugeOutSeat = new LlmEndpointProfile { MaxOutputTokens = 650_000 };
            var pHugeOut = EmpireTurnToolSession.ResolvePromptPolicy(stdCfg, hugeOutSeat);
            Assert(pHugeOut.IsHighCapacity && pHugeOut.TargetUserPromptChars < pTightCfg.TargetUserPromptChars,
                $"Seat MaxOutputTokens=650k must shrink budget below 550k config reserve (got {pHugeOut.TargetUserPromptChars} vs {pTightCfg.TargetUserPromptChars}).");

            // Serialized system+tool schema overhead exceeding configured reserve must shrink the policy.
            var overhead = EmpireTurnToolSession.MeasureSystemAndToolOverhead(
                new string('s', 4_000),
                new List<object> { new { type = "function", name = "big_tool", description = new string('d', 300_000) } });
            Assert(overhead.SystemChars == 4_000 && overhead.ToolSchemaChars > 300_000 && overhead.EstimatedSystemAndToolTokens > 100_000,
                $"Unexpected serialized overhead measurement: {overhead}");
            var pSchemaClamped = EmpireTurnToolSession.ResolvePromptPolicy(stdCfg, deepseek, overhead.EstimatedSystemAndToolTokens);
            Assert(pSchemaClamped.IsHighCapacity && pSchemaClamped.TargetUserPromptChars < PromptBudgetPolicy.HighCapacity1M70.TargetUserPromptChars,
                "Oversized serialized tool schema must clamp effective prompt budget below HighCapacity1M70.");

            string tag = EmpireTurnToolSession.FormatSerializedRequestBudgetTag(
                overhead.SystemChars, overhead.ToolSchemaChars, 12_345, 23_456, 393_216, pSchemaClamped);
            Assert(tag.Contains("sys=4000c", StringComparison.Ordinal) &&
                   tag.Contains("outRes=393216t", StringComparison.Ordinal) &&
                   tag.Contains($"cap={pSchemaClamped.ContinuationHardBudgetChars}c", StringComparison.Ordinal),
                $"Budget tag missing exact serialized telemetry: {tag}");
        });

        run("SR05-2 (R09): EmpireTurnToolSession and PlayerTrial eliminate 3-arg FromContextWindow and AssembleWithReport scales cleanly", () =>
        {
            string root = FindRepoRoot();
            string sessionSrc = File.ReadAllText(Path.Combine(root, "src/HumankindArena.Orchestrator/EmpireTurnToolSession.cs"), Encoding.UTF8);
            string trialSrc = File.ReadAllText(Path.Combine(root, "src/HumankindArena.Orchestrator/Scenarios/PlayerTrial.cs"), Encoding.UTF8);
            Assert(!sessionSrc.Contains("FromContextWindow(cb.ContextWindowTokens, cb.TargetContextUtilizationRatio, cb.EnableHighCapacityPromptBudget)", StringComparison.Ordinal) &&
                   sessionSrc.Contains("outputReserve,", StringComparison.Ordinal) &&
                   sessionSrc.Contains("schemaReserve);", StringComparison.Ordinal) &&
                   sessionSrc.Contains("ResolvePromptPolicy(cb, profile, initialSchemaTokens)", StringComparison.Ordinal) &&
                   sessionSrc.Contains("MeasureSystemAndToolOverhead(sysPrompt, initialPalette.OpenAiTools)", StringComparison.Ordinal) &&
                   sessionSrc.Contains("roundPolicy.ContinuationHardBudgetChars", StringComparison.Ordinal),
                "EmpireTurnToolSession.cs must route policy & continuation strictly through 5-arg ResolvePromptPolicy with serialized tool overhead.");
            Assert(!trialSrc.Contains("FromContextWindow(", StringComparison.Ordinal) &&
                   trialSrc.Contains("EmpireTurnToolSession.ResolvePromptPolicy(cfg.ContextBudget, profile, actualSchemaTokens)", StringComparison.Ordinal) &&
                   trialSrc.Contains("EmpireTurnToolSession.MeasureSystemAndToolOverhead(scope, tools)", StringComparison.Ordinal),
                "PlayerTrial.cs must route policy strictly through EmpireTurnToolSession.ResolvePromptPolicy with serialized tool overhead.");

            var view = BuildBaseView();
            for (int i = 0; i < 6; i++)
            {
                view.Settlements.Add(new SettlementCompleteState
                {
                    SettlementGuid = 8000UL + (ulong)i,
                    Name = $"City_{i}",
                    Status = "City",
                    MainTerritoryIndex = i,
                    Column = 10 + i,
                    Row = 10 + i,
                    Population = 8
                });
            }
            view.IncomingTelegrams = Enumerable.Range(1, 15).Select(i => new DiplomaticTelegramDto
            {
                MailboxEmpireIndex = 0,
                MailboxLoadId = "sr05-test-load",
                TelegramId = i,
                Turn = view.Meta.Turn,
                SenderEmpireIndex = 1,
                RecipientEmpireIndex = 0,
                Message = $"Strategic diplomatic dispatch number {i} covering border guarantees and trade terms."
            }).ToList();
            view.Diplomacy.MajorRelations.Add(new MajorDiplomaticRelationDto
            {
                OtherEmpireIndex = 1,
                IsFullyKnown = true,
                OtherIsAlive = true,
                DiplomaticState = "Peace"
            });

            var manuals = new ManualRepository();
            var (legacyPrompt, _, legacyReport) = TurnPromptAssembler.AssembleWithReport(view, manuals, PromptBudgetPolicy.Legacy80K);
            var (highPrompt, _, highReport) = TurnPromptAssembler.AssembleWithReport(view, manuals, PromptBudgetPolicy.HighCapacity1M70);
            Assert(legacyReport.SoftBudgetCharsOverride == null &&
                   legacyReport.EffectiveSoftBudgetChars == PromptBudget.SoftBudgetChars &&
                   highReport.SoftBudgetCharsOverride == PromptBudgetPolicy.HighCapacity1M70.SoftBudgetChars &&
                   highReport.EffectiveSoftBudgetChars == PromptBudgetPolicy.HighCapacity1M70.SoftBudgetChars &&
                   highPrompt.Contains("dispatch number 1 ", StringComparison.Ordinal) &&
                   highPrompt.Contains("dispatch number 15 ", StringComparison.Ordinal) &&
                   highPrompt.Length >= legacyPrompt.Length,
                $"HighCapacity AssembleWithReport must carry full 15 diplomatic messages and HighCapacity report overrides (hi={highPrompt.Length}, lo={legacyPrompt.Length}).");
        });

        run("SR05-3 (R08): MilitaryAndDiplomacyPromptSection distinguishes unknown, zero, partial, and complete military counts", () =>
        {
            var manuals = new ManualRepository();

            // 1. Unknown foreign unit total with default empty Units list -> NEVER prints 0!
            var unknownView = BuildBaseView();
            unknownView.Military.VisibleForeignArmiesTotalCount = 1;
            unknownView.Military.ForeignArmyUnitsTotalCount = -1;
            unknownView.Military.VisibleForeignArmies.Add(new ArmyCompleteState
            {
                ArmyGuid = 5001UL,
                OwnerEmpireIndex = 1,
                Column = 5,
                Row = 5,
                UnitsTotalCount = -1,
                Units = new List<UnitCompleteState>()
            });
            unknownView.Military.OwnSquadrons.Add(new SquadronCompleteState
            {
                SquadronGuid = 6001UL,
                OwnerEmpireIndex = 0,
                Column = 4,
                Row = 4,
                SquadronState = "Idle",
                UnitCount = -1,
                OwnRosterVerified = false,
                Units = new List<UnitCompleteState>()
            });
            string unknownPrompt = TurnPromptAssembler.AssembleWithReport(unknownView, manuals, PromptBudgetPolicy.HighCapacity1M70).PromptMarkdown;
            Assert(unknownPrompt.Contains("ForeignUnits=`unknown`", StringComparison.Ordinal) &&
                   unknownPrompt.Contains("foreign units total=unknown", StringComparison.Ordinal) &&
                   unknownPrompt.Contains("(n=unknown)", StringComparison.Ordinal) &&
                   unknownPrompt.Contains("Units=`unknown` [unverified]", StringComparison.Ordinal),
                $"Unknown military counts leaked zero or omitted unverified tag:\n{unknownPrompt}");

            // 2. Unknown global total with 2 observed foreign units -> unknown (observed=2)
            var obsOnlyView = BuildBaseView();
            obsOnlyView.Military.VisibleForeignArmiesTotalCount = 1;
            obsOnlyView.Military.ForeignArmyUnitsTotalCount = -1;
            obsOnlyView.Military.VisibleForeignArmies.Add(new ArmyCompleteState
            {
                ArmyGuid = 5002UL,
                OwnerEmpireIndex = 1,
                Column = 5,
                Row = 5,
                UnitsTotalCount = -1,
                Units = new List<UnitCompleteState>
                {
                    new UnitCompleteState { DefinitionName = "Archer" },
                    new UnitCompleteState { DefinitionName = "Warrior" }
                }
            });
            string obsOnlyPrompt = TurnPromptAssembler.AssembleWithReport(obsOnlyView, manuals, PromptBudgetPolicy.HighCapacity1M70).PromptMarkdown;
            Assert(obsOnlyPrompt.Contains("ForeignUnits=`unknown` (observed=`2`)", StringComparison.Ordinal) &&
                   obsOnlyPrompt.Contains("foreign units total=unknown (observed=2)", StringComparison.Ordinal) &&
                   obsOnlyPrompt.Contains("(observed=2, total=unknown)", StringComparison.Ordinal),
                $"Observed-only foreign army must not claim exact total=2:\n{obsOnlyPrompt}");

            // 3. Active visible foreign army with UnitsTotalCount=0 and 0 observed rows reports unknown (R08), while exact squadron UnitCount=0 stays 0
            var zeroView = BuildBaseView();
            zeroView.Military.VisibleForeignArmiesTotalCount = 1;
            zeroView.Military.ForeignArmyUnitsTotalCount = 0;
            zeroView.Military.VisibleForeignArmies.Add(new ArmyCompleteState
            {
                ArmyGuid = 5003UL,
                OwnerEmpireIndex = 1,
                Column = 5,
                Row = 5,
                UnitsTotalCount = 0,
                Units = new List<UnitCompleteState>()
            });
            zeroView.Military.OwnSquadrons.Add(new SquadronCompleteState
            {
                SquadronGuid = 6003UL,
                OwnerEmpireIndex = 0,
                Column = 4,
                Row = 4,
                SquadronState = "Idle",
                UnitCount = 0,
                Units = new List<UnitCompleteState>()
            });
            string zeroPrompt = TurnPromptAssembler.AssembleWithReport(zeroView, manuals, PromptBudgetPolicy.HighCapacity1M70).PromptMarkdown;
            Assert(zeroPrompt.Contains("ForeignUnits=`unknown`", StringComparison.Ordinal) &&
                   zeroPrompt.Contains("foreign units total=unknown", StringComparison.Ordinal) &&
                   !zeroPrompt.Contains("foreign units total=0", StringComparison.Ordinal) &&
                   !zeroPrompt.Contains("(n=0)", StringComparison.Ordinal) &&
                   zeroPrompt.Contains("(n=unknown)", StringComparison.Ordinal) &&
                   zeroPrompt.Contains("Units=`0`", StringComparison.Ordinal),
                $"R08: Active visible foreign army with 0 total / 0 rows must report unknown (never 0), while squadron UnitCount=0 stays 0:\n{zeroPrompt}");

            // 4. Partial roster (native 4 airframes with 1 observed; native 5 foreign units with 2 observed) vs complete
            var partialView = BuildBaseView();
            partialView.Military.VisibleForeignArmiesTotalCount = 1;
            partialView.Military.ForeignArmyUnitsTotalCount = 5;
            partialView.Military.VisibleForeignArmies.Add(new ArmyCompleteState
            {
                ArmyGuid = 5004UL,
                OwnerEmpireIndex = 1,
                Column = 5,
                Row = 5,
                UnitsTotalCount = 5,
                Units = new List<UnitCompleteState>
                {
                    new UnitCompleteState { DefinitionName = "Archer" },
                    new UnitCompleteState { DefinitionName = "Warrior" }
                }
            });
            partialView.Military.OwnSquadrons.Add(new SquadronCompleteState
            {
                SquadronGuid = 6004UL,
                OwnerEmpireIndex = 0,
                Column = 4,
                Row = 4,
                SquadronState = "Idle",
                UnitCount = 4,
                Units = new List<UnitCompleteState>
                {
                    new UnitCompleteState { DefinitionName = "Fighter", IsPatrolling = true }
                }
            });
            string partialPrompt = TurnPromptAssembler.AssembleWithReport(partialView, manuals, PromptBudgetPolicy.HighCapacity1M70).PromptMarkdown;
            Assert(partialPrompt.Contains("ForeignUnits=`5` (observed=`2/5`)", StringComparison.Ordinal) &&
                   partialPrompt.Contains("foreign units total=5 (observed=2/5)", StringComparison.Ordinal) &&
                   partialPrompt.Contains("(n=5)", StringComparison.Ordinal) &&
                   partialPrompt.Contains("Units=`4 (observed=1/4)`", StringComparison.Ordinal),
                $"Partial military rosters must report native total alongside observed count:\n{partialPrompt}");
        });

        run("SR05-4: ActionAvailabilityEvaluatorForPolicy preserves legacy caps and unclips affinity/tech reasons under HighCapacity", () =>
        {
            var affView = BuildBaseView();
            affView.EraAndCulture.CurrentEraIndex = 2;
            affView.EraAndCulture.AffinityOrientation = "Builder";
            for (int i = 1; i <= 5; i++)
            {
                affView.Settlements.Add(new SettlementCompleteState
                {
                    SettlementGuid = (ulong)(900 + i),
                    Name = $"AffCity_{i}",
                    Status = "City"
                });
            }
            affView.EraAndCulture.AffinityTargets = new AffinityChoiceSet
            {
                ViewerEmpireIndex = 0,
                Turn = affView.Meta.Turn,
                SandboxFrame = affView.Meta.SandboxFrame,
                Ability = AffinityChoices.Builder,
                Targets = Enumerable.Range(1, 5).Select(i => new AffinityChoice
                {
                    TargetId = (ulong)(900 + i),
                    FailureFlags = $"Reason{i}",
                    CooldownTurns = 0,
                    CityOrderValid = false
                }).ToList()
            };
            var (_, affLegacy) = ActionAvailabilityEvaluator.EvaluateToolAvailability("use_affinity", affView);
            var (_, affHigh) = ActionAvailabilityEvaluator.EvaluateToolAvailabilityForPolicy("use_affinity", affView, PromptBudgetPolicy.HighCapacity1M70);
            Assert(affLegacy.Contains("Reason3", StringComparison.Ordinal) && !affLegacy.Contains("Reason4", StringComparison.Ordinal) &&
                   affHigh.Contains("Reason4", StringComparison.Ordinal) && affHigh.Contains("Reason5", StringComparison.Ordinal),
                $"Affinity reason clipping mismatch: legacy={affLegacy} high={affHigh}");

            var techView = BuildBaseView();
            techView.Meta.BridgeVersion = "0.6.16";
            techView.EraAndCulture.CurrentEraIndex = 2;
            techView.Technology.AllTechnologies.Add(new TechnologyNodeDto
            {
                DefinitionName = "TechTarget",
                State = "LockedByTechnology",
                IsPrerequisiteLocked = true,
                UnsatisfiedPrerequisites = new List<string> { "Prereq1", "Prereq2", "Prereq3", "Prereq4" }
            });
            var (_, techLegacy) = ActionAvailabilityEvaluator.EvaluateToolAvailability("research_queue", techView);
            var (_, techHigh) = ActionAvailabilityEvaluator.EvaluateToolAvailabilityForPolicy("research_queue", techView, PromptBudgetPolicy.HighCapacity1M70);
            Assert(techLegacy.Contains("Prereq2", StringComparison.Ordinal) && !techLegacy.Contains("Prereq3", StringComparison.Ordinal) &&
                   techHigh.Contains("Prereq3", StringComparison.Ordinal) && techHigh.Contains("Prereq4", StringComparison.Ordinal),
                $"Research prerequisite clipping mismatch: legacy={techLegacy} high={techHigh}");
        });

        run("SR05-5: All SR-05 prompt/schema modified and created files stay within line caps", () =>
        {
            string root = FindRepoRoot();
            foreach (var (rel, maxLines) in new (string Path, int Max)[]
            {
                ("src/HumankindArena.CliHost/Prompts/PromptBudget.Policy.cs", 970),
                ("src/HumankindArena.Orchestrator/EmpireTurnToolSession.cs", 970),
                ("src/HumankindArena.Orchestrator/Scenarios/PlayerTrial.cs", 970),
                ("src/HumankindArena.CliHost/Prompts/Sections/MilitaryAndDiplomacyPromptSection.cs", 970),
                ("src/HumankindArena.CliHost/ActionAvailabilityEvaluator.cs", 970),
                ("src/HumankindArena.Orchestrator/Tools/InspectionAndMetaToolHandler.ViewPanel.cs", 970),
                ("src/HumankindArena.CliHost/Panels/PanelInspectorCore.cs", 970),
                ("src/HumankindArena.CliHost/Prompts/PromptCompaction.cs", 970),
                ("src/HumankindArena.Orchestrator/Tools/Catalog/DynamicActionSchemaPersonalizer.Military.cs", 970),
                ("src/HumankindArena.Orchestrator/Tests/SR05PromptSchemaTests.cs", 1_000)
            })
            {
                string full = Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar));
                string text = File.ReadAllText(full, Encoding.UTF8);
                int count = text.Split('\n').Length - (text.EndsWith("\n", StringComparison.Ordinal) ? 1 : 0);
                Assert(count > 0 && count <= maxLines, $"{rel} has {count} lines (cap {maxLines}).");
            }
        });

        run("SR05-6 (R09 end-to-end): view_panel handler forwards HighCapacity via ResolvePromptPolicy for 35/35 reinforcements and 5/5 air sites/placements", () =>
        {
            string root = FindRepoRoot();
            string viewPanelSrc = File.ReadAllText(Path.Combine(root, "src/HumankindArena.Orchestrator/Tools/InspectionAndMetaToolHandler.ViewPanel.cs"), Encoding.UTF8);
            string inspectorSrc = File.ReadAllText(Path.Combine(root, "src/HumankindArena.CliHost/Panels/PanelInspectorCore.cs"), Encoding.UTF8);
            Assert(!viewPanelSrc.Contains("FromContextWindow(", StringComparison.Ordinal) &&
                   viewPanelSrc.Contains("EmpireTurnToolSession.ResolvePromptPolicy(cb, profile).IsHighCapacity", StringComparison.Ordinal) &&
                   viewPanelSrc.Contains("panelMatchRules, panelLiveRules, highCapacity: true)", StringComparison.Ordinal) &&
                   viewPanelSrc.Contains("panelMatchRules, panelLiveRules);", StringComparison.Ordinal) &&
                   inspectorSrc.Contains("RenderMilitaryPanel(view, targetId, highCapacity: highCapacity)", StringComparison.Ordinal),
                "ViewPanel.cs and PanelInspectorCore.cs must route 5-arg ResolvePromptPolicy and highCapacity to all tabs including military.");

            var airView = BuildBaseView();
            airView.Meta.WorldWidth = 20;
            airView.Meta.WorldHeight = 10;
            airView.Map.HexTilesIncluded = true;
            airView.Map.TotalWorldTiles = 200;
            airView.Military.AirportTileIndices = Enumerable.Range(15, 5).ToList();
            var airCity = new SettlementCompleteState { SettlementGuid = 341UL, Name = "AirPort", Status = "City" };
            airCity.AvailableConstructions.Add(new AvailableConstructionDto
            {
                DefinitionName = "AirUnit_Fighter", Category = "Air", IsAvailable = false, IsPositionable = false,
                FailureFlags = "NoAirSpawnPointAvailable", FullFailureFlags = "NoAirSpawnPointAvailable"
            });
            airCity.AvailableConstructions.Add(new AvailableConstructionDto
            {
                DefinitionName = "Extension_Base_Airfield", Category = "Air", IsAvailable = true, IsPositionable = true,
                ValidPlacementTilesTotalCount = 5,
                ValidPlacementTiles = Enumerable.Range(1, 5)
                    .Select(i => new DistrictPlacementOptionDto { TileIndex = 40 + i, Column = i, Row = 2 })
                    .ToList()
            });
            airView.Settlements.Add(airCity);

            var battleView = BuildBaseView();
            battleView.Meta.WorldWidth = 20;
            battleView.Meta.WorldHeight = 10;
            battleView.Map.HexTilesIncluded = true;
            battleView.Map.TotalWorldTiles = 200;
            var battle = new BattleCompleteState
            {
                BattleGuid = 812UL, AttackerEmpireIndex = 0, DefenderEmpireIndex = 1,
                BattleState = BattleActionPolicy.StateConfirmation, BattleTileIndex = 6, BattleColumn = 6, BattleRow = 0,
                ViewerTurn = new BattleViewerTurnDto
                {
                    EmpireIndex = 0, ViewerRole = "Attacker", OwnGroupRole = "Attacker",
                    OwnContenderVerified = true, BattleState = BattleActionPolicy.StateConfirmation
                },
                Report = new BattleReportDto { Available = true },
                Reinforcements = new List<BattleReinforcementDto>()
            };
            foreach (int i in Enumerable.Range(1, 35))
            {
                ulong id = (ulong)(3000 + i);
                battleView.Military.OwnArmies.Add(new ArmyCompleteState { ArmyGuid = id, OwnerEmpireIndex = 0, TileIndex = i });
                battle.Reinforcements.Add(new BattleReinforcementDto
                {
                    ArmyGuid = id, EmpireIndex = 0, TileIndex = i, OwnCandidate = true,
                    CanJoinHere = false, IsVisibleToViewer = true,
                    DirectJoinFailure = new EngineFlags { EnumType = "BattleReinforcementFailureFlags", MaskHex = "0x1", Names = new[] { "InvalidPosition" } }
                });
            }
            battleView.Military.ActiveBattles.Add(battle);

            int AirSitesOnFailureLine(string s)
            {
                string failLine = s.Split('\n').FirstOrDefault(l => l.Contains("NoAirSpawnPointAvailable", StringComparison.Ordinal)) ?? string.Empty;
                return Enumerable.Range(15, 5).Count(i => failLine.Contains($"({i},0)", StringComparison.Ordinal));
            }
            int AirPlacements(string s) => Enumerable.Range(1, 5).Count(i => s.Contains($"({i},2)", StringComparison.Ordinal));
            int CountBattleIds(string s) => Enumerable.Range(3001, 35).Count(id => s.Contains(id.ToString(), StringComparison.Ordinal));

            string tempRoot = Path.Combine(Path.GetTempPath(), "sr05_vp_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempRoot);
            try
            {
                string CallViewPanel(EmpireCompleteHumanView v, string targetId, bool enableHighCap)
                {
                    var cfg = new ArenaMatchConfig
                    {
                        RunName = enableHighCap ? "sr05_hi" : "sr05_lo",
                        RunsOutputDirectory = tempRoot,
                        ContextBudget = new PromptContextBudgetConfig { EnableHighCapacityPromptBudget = enableHighCap }
                    };
                    var rec = new MatchTelemetryRecorder(cfg);
                    var manuals = new ManualRepository();
                    var ctx = new ToolSessionContext(v.Meta.Turn, v.Meta.EmpireIndex, cfg, null!, manuals, rec);
                    var handler = new InspectionAndMetaToolHandler();
                    var spec = TurnToolCatalog.AllSpecs["view_panel"];
                    var call = new LlmToolCall { Id = "vp1", Name = "view_panel", ArgumentsJson = "{}" };
                    var args = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["tab"] = "military", ["targetId"] = targetId };
                    var outcome = handler.ExecuteAsync(ctx, call, spec, args, v, CancellationToken.None).GetAwaiter().GetResult();
                    Assert(outcome.Succeeded, $"view_panel(military,{targetId}) failed: {outcome.Feedback}");
                    return outcome.Feedback;
                }

                string airLo = CallViewPanel(airView, "air", enableHighCap: false);
                string airHi = CallViewPanel(airView, "air", enableHighCap: true);
                Assert(AirSitesOnFailureLine(airLo) == 3 && AirPlacements(airLo) == 3 && airLo.Contains("+2 more", StringComparison.Ordinal),
                    $"Legacy view_panel(military, air) must cap at 3/5:\n{airLo}");
                Assert(AirSitesOnFailureLine(airHi) == 5 && AirPlacements(airHi) == 5 && !airHi.Contains("+2 more", StringComparison.Ordinal),
                    $"HighCapacity view_panel(military, air) must expose 5/5 airfields & placements:\n{airHi}");

                string batLo = CallViewPanel(battleView, "battle:812", enableHighCap: false);
                string batHi = CallViewPanel(battleView, "battle:812", enableHighCap: true);
                Assert(CountBattleIds(batLo) == 30 && batLo.Contains("(+5 more)", StringComparison.Ordinal),
                    $"Legacy view_panel(military, battle:812) must cap at 30/35:\n{batLo}");
                Assert(CountBattleIds(batHi) == 35 && !batHi.Contains("(+5 more)", StringComparison.Ordinal),
                    $"HighCapacity view_panel(military, battle:812) must expose 35/35 reinforcement IDs:\n{batHi}");
            }
            finally
            {
                if (Directory.Exists(tempRoot))
                    Directory.Delete(tempRoot, recursive: true);
            }
        });

        run("SR05-7 (R08): PromptCompaction and MilitaryAndDiplomacyPromptSection report unknown (never 0) for empty foreign list with -1 counts", () =>
        {
            var manuals = new ManualRepository();

            var negTotal = BuildBaseView();
            negTotal.Military.VisibleForeignArmiesTotalCount = -1;
            negTotal.Military.VisibleForeignArmyCount = 0;
            negTotal.Military.ForeignArmyUnitsTotalCount = -1;
            string spatialNegTotal = TurnPromptAssembler.BuildCompactSpatialIndexForPrompt(negTotal, 0);
            string promptNegTotal = TurnPromptAssembler.AssembleWithReport(negTotal, manuals, PromptBudgetPolicy.HighCapacity1M70).PromptMarkdown;
            Assert(spatialNegTotal.Contains("VisibleForeign=`unknown`", StringComparison.Ordinal) &&
                   promptNegTotal.Contains("VisibleForeign=`unknown`", StringComparison.Ordinal) &&
                   promptNegTotal.Contains("ForeignUnits=`unknown`", StringComparison.Ordinal),
                $"VisibleForeignArmiesTotalCount=-1 must never show 0:\n{spatialNegTotal}\n{promptNegTotal}");

            var negCount = BuildBaseView();
            negCount.Military.VisibleForeignArmiesTotalCount = 0;
            negCount.Military.VisibleForeignArmyCount = -1;
            negCount.Military.ForeignArmyUnitsTotalCount = -1;
            string spatialNegCount = TurnPromptAssembler.BuildCompactSpatialIndexForPrompt(negCount, 0);
            Assert(spatialNegCount.Contains("VisibleForeign=`unknown`", StringComparison.Ordinal),
                $"VisibleForeignArmyCount=-1 must never show 0:\n{spatialNegCount}");

            var trueZero = BuildBaseView();
            trueZero.Military.VisibleForeignArmiesTotalCount = 0;
            trueZero.Military.VisibleForeignArmyCount = 0;
            trueZero.Military.ForeignArmyUnitsTotalCount = 0;
            string spatialZero = TurnPromptAssembler.BuildCompactSpatialIndexForPrompt(trueZero, 0);
            Assert(spatialZero.Contains("VisibleForeign=`0`", StringComparison.Ordinal),
                $"True zero foreign armies must stay 0:\n{spatialZero}");
        });

        run("SR05-8: DynamicActionSchemaPersonalizer surfaces explicit visible approaches coord example for tactical battles (prevents InvalidBattleSelector)", () =>
        {
            var view = BuildBaseView();
            view.Meta.WorldWidth = 20;
            view.Meta.WorldHeight = 10;
            view.Military.ActiveBattles.Add(new BattleCompleteState
            {
                BattleGuid = 8888UL,
                BattleState = BattleActionPolicy.StateDeployment,
                IsFinished = false,
                AttackerEmpireIndex = 0,
                DefenderEmpireIndex = 1,
                ViewerTurn = new BattleViewerTurnDto
                {
                    EmpireIndex = 0,
                    BattleState = BattleActionPolicy.StateDeployment,
                    ViewerRole = "Attacker",
                    OwnGroupRole = "Attacker",
                    OwnContenderVerified = true,
                    CanSetAiControlNow = true,
                    PlayerControlEnabled = true,
                    VisibleArenaTiles = new List<int> { 7 * 20 + 12, 8 * 20 + 12 }
                },
                BattleUnits = new List<BattleUnitDto>
                {
                    new BattleUnitDto { EmpireIndex = 0, IsVisibleToViewer = true, OwnBattleUnitGuid = 4401UL, TileIndex = 7 * 20 + 12, Column = 12, Row = 7 },
                    new BattleUnitDto { EmpireIndex = 1, IsVisibleToViewer = true, TileIndex = 8 * 20 + 12, Column = 12, Row = 8 }
                }
            });

            var parameters = new JsonObject
            {
                ["type"] = "object",
                ["properties"] = new JsonObject
                {
                    ["battleId"] = new JsonObject { ["type"] = "string" },
                    ["action"] = new JsonObject { ["type"] = "string", ["enum"] = new JsonArray("end_deployment", "ai"), ["description"] = "static" }
                }
            };
            DynamicActionSchemaPersonalizer.EnrichMilitarySchema("battle_command", parameters, view);
            string desc = parameters["properties"]!["action"]!["description"]!.GetValue<string>();
            Assert(desc.Contains("battle:8888:unit:4401:12,8:approaches", StringComparison.Ordinal) &&
                   desc.Contains("InvalidBattleSelector", StringComparison.Ordinal),
                $"Expected explicit visible :approaches example in tactical battle_command schema:\n{desc}");
        });
    }

    private static EmpireCompleteHumanView BuildBaseView() => new EmpireCompleteHumanView
    {
        Meta = new TurnMetaAndVictoryState
        {
            EmpireIndex = 0,
            Turn = 120,
            SandboxFrame = 1000,
            IsAlive = true,
            LoadId = "sr05-test-load",
            BridgeVersion = "0.6.20",
            NumberOfMajorEmpires = 4,
            KnownFameStandings = new List<FameStandingDto>
            {
                new FameStandingDto { EmpireIndex = 0 },
                new FameStandingDto { EmpireIndex = 1 }
            }
        },
        EraAndCulture = new EraAndCultureState
        {
            CurrentEraIndex = 3,
            CurrentFactionName = "TestFaction"
        },
        Economy = new EconomyAndResourcesState(),
        Military = new MilitaryCompleteState(),
        Diplomacy = new DiplomacyCompleteState(),
        Technology = new TechnologyCompleteState(),
        CultureAndCivics = new CultureAndCivicsState(),
        Settlements = new List<SettlementCompleteState>()
    };

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "HumankindLLMArena.sln")))
                return dir.FullName;
            dir = dir.Parent;
        }
        throw new InvalidOperationException($"Could not locate HumankindLLMArena.sln above {AppContext.BaseDirectory}.");
    }

    private static void Assert(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException("ASSERTION FAILED: " + message);
    }
}
