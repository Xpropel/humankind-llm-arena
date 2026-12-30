using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    internal static void RunDeepRound04CTechSocietyGrievancesTests(Action<string, Action> Run)
    {
        Run("DeepR4C-1: ResearchTreePanel & ProgressionAndSocietyPanels render ExactUnlocks, UnsatisfiedPrerequisites, UnlockedArmySlots, TurnsRemainingEstimate, AvailableCount, and explicit empty-available diagnosis", () =>
        {
            // (a) Locked remaining technology (e.g. Technology_Era6_26) is explicitly diagnosed instead of a silent dead end.
            var vLocked = TacticalView(1);
            vLocked.Meta.Turn = 356;
            vLocked.Meta.BridgeVersion = "0.6.17";
            vLocked.EraAndCulture.CurrentEraIndex = 6;
            vLocked.Technology = new TechnologyCompleteState
            {
                CompletedCount = 92,
                AvailableCount = 0,
                QueueObserved = true,
                QueueSource = ResearchVisibility.Department,
                QueueViewerEmpireIndex = 1,
                ResearchStockSource = ResearchVisibility.Department + ".CurrentResourceStock",
                ResearchStockExact = 0m,
                CurrentResearchStock = 0f,
                ResearchNetExact = 2500m,
                ResearchNet = 2500f,
                QueueConstraints = new(),
                AllTechnologies = new()
                {
                    new()
                    {
                        DefinitionName = "Technology_Era6_25",
                        LocalizedName = "Fusion Reactor",
                        EraIndex = 6,
                        State = "Completed",
                        IsInQueue = false,
                        Cost = 10000f,
                        CostExact = 10000m,
                        InvestedScience = 10000f,
                        InvestedScienceExact = 10000m
                    },
                    new()
                    {
                        DefinitionName = "Technology_Era6_26",
                        LocalizedName = "Exoplanet Program",
                        EraIndex = 6,
                        State = "LockedByTechnology",
                        IsInQueue = false,
                        Cost = 15000f,
                        CostExact = 15000m,
                        InvestedScience = 0f,
                        InvestedScienceExact = 0m,
                        TurnsRemainingEstimate = 6f,
                        Prerequisites = new() { "Technology_Era6_24" },
                        UnsatisfiedPrerequisites = new() { "Technology_Era6_24" },
                        PrerequisiteSatisfied = false,
                        ExactUnlocks = new() { "Mars Mission (NationalProject_Space04)" },
                        UnlockedArmySlots = new() { "ArmySlot_Era6 (+1 ArmyMaximumSize)" }
                    }
                }
            };

            string researchOverview = EnginePanelInspector.InspectPanel(vLocked, "research", null);
            Assert(researchOverview.Contains("Available=`0`", StringComparison.Ordinal) &&
                   researchOverview.Contains("Locked technologies remaining (1)", StringComparison.Ordinal) &&
                   researchOverview.Contains("Technology_Era6_26", StringComparison.Ordinal) &&
                   researchOverview.Contains("missing prereqs: Technology_Era6_24", StringComparison.Ordinal) &&
                   !researchOverview.Contains("No additional available technology is listed in this observation.", StringComparison.Ordinal),
                $"Research overview must diagnose locked remaining tech instead of silent dead end.\n{researchOverview}");

            string era6Tree = EnginePanelInspector.InspectPanel(vLocked, "research", "era:6");
            Assert(era6Tree.Contains("Completed=92, Available=0", StringComparison.Ordinal) &&
                   era6Tree.Contains("Locked technologies remaining (1)", StringComparison.Ordinal) &&
                   era6Tree.Contains("ETA ~6t", StringComparison.Ordinal) &&
                   era6Tree.Contains("Unsatisfied prerequisites (any 1 needed)", StringComparison.Ordinal) &&
                   era6Tree.Contains("Mars Mission (NationalProject_Space04)", StringComparison.Ordinal) &&
                   era6Tree.Contains("Army slot: ArmySlot_Era6 (+1 ArmyMaximumSize)", StringComparison.Ordinal),
                $"Research era:6 panel must render AvailableCount, TurnsRemainingEstimate, ExactUnlocks, UnlockedArmySlots, and UnsatisfiedPrerequisites.\n{era6Tree}");

            // (b) When all technologies are completed, both overview and era:6 state "All technologies researched".
            vLocked.Technology.AllTechnologies[1].State = "Completed";
            vLocked.Technology.AllTechnologies[1].UnsatisfiedPrerequisites.Clear();
            vLocked.Technology.CompletedCount = 93;
            string allDoneOverview = EnginePanelInspector.InspectPanel(vLocked, "research", null);
            string allDoneEra6 = EnginePanelInspector.InspectPanel(vLocked, "research", "era:6");
            Assert(allDoneOverview.Contains("All technologies researched (2/2 completed", StringComparison.Ordinal) &&
                   allDoneEra6.Contains("All technologies researched (2/2 completed)", StringComparison.Ordinal),
                $"End-of-tree diagnosis must explicitly state all technologies researched.\nOverview:\n{allDoneOverview}\nEra6:\n{allDoneEra6}");
        });

        Run("DeepR4C-2: Civics single-legend dedup, Status=Unknown clarity, Irreligion EmpireMiscFlags label, Cultures EmblematicUnits, SpyingOsmosis, final-era stars, and compacted affinity cooldown", () =>
        {
            var v = BuildBaseEra1View();
            v.Meta.Turn = 356;
            v.Meta.BridgeVersion = "0.6.17";
            v.Meta.EndGameEraLimit = 6;
            v.EraAndCulture.CurrentEraIndex = 6;
            v.EraAndCulture.EraStarsEarned = 21;
            v.EraAndCulture.EraStarsRequired = 0;
            v.EraAndCulture.IsNextEraUnlocked = false;
            v.EraAndCulture.AffinityOrientation = "Farmer";
            v.Settlements = new()
            {
                new() { SettlementGuid = 101, Name = "Alpha", Status = "City", Population = 12f },
                new() { SettlementGuid = 102, Name = "Beta", Status = "City", Population = 9f },
                new() { SettlementGuid = 103, Name = "Gamma", Status = "City", Population = 8f }
            };
            v.EraAndCulture.AffinityTargets = new AffinityChoiceSet
            {
                ViewerEmpireIndex = v.Meta.EmpireIndex,
                Turn = v.Meta.Turn,
                SandboxFrame = v.Meta.SandboxFrame,
                Ability = AffinityChoices.Farmer,
                Targets = new()
                {
                    new() { TargetId = 101, FailureFlags = "ActionNotReady", CooldownTurns = 2, InfluenceCost = 150m },
                    new() { TargetId = 102, FailureFlags = "ActionNotReady", CooldownTurns = 2, InfluenceCost = 150m },
                    new() { TargetId = 103, FailureFlags = "ActionNotReady", CooldownTurns = 2, InfluenceCost = 150m }
                }
            };
            v.EraAndCulture.NextEraCultureOptions = new()
            {
                new()
                {
                    FactionName = "Faction_Era6_Test",
                    LocalizedName = "Test Culture",
                    Orientation = "Scientist",
                    EraIndex = 6,
                    Status = "Unlocked",
                    IsAvailable = true,
                    EmblematicUnits = new()
                    {
                        new() { DefinitionName = "Unit_Era6_Special", LocalizedName = "Vanguard", StaticDescription = "Elite rapid unit" }
                    }
                }
            };
            v.CultureAndCivics.ActiveOsmosisEvents = new()
            {
                new()
                {
                    PoolAllocationIndex = 0,
                    Receiver = v.Meta.EmpireIndex,
                    InfluencerEmpireIndex = 2,
                    TerritoryIndex = 14,
                    OsmosisType = "TechnologyForSale",
                    ItemName = "Technology_Era6_10",
                    SpyingOsmosis = true,
                    Details = "Item=Technology_Era6_10, Origin=SpyingOsmosis"
                },
                new()
                {
                    PoolAllocationIndex = 1,
                    Receiver = v.Meta.EmpireIndex,
                    InfluencerEmpireIndex = -1,
                    TerritoryIndex = 15,
                    OsmosisType = "CivicsShakedown",
                    ItemName = "Civics_Army04",
                    SpyingOsmosis = false
                }
            };

            string culturesPanel = EnginePanelInspector.InspectPanel(v, "cultures", null);
            Assert(culturesPanel.Contains("21 earned (final era — no further era evolution)", StringComparison.Ordinal) &&
                   !culturesPanel.Contains("no threshold listed", StringComparison.Ordinal) &&
                   culturesPanel.Contains("Emblematic Unit **Vanguard** [`Unit_Era6_Special`] · Elite rapid unit", StringComparison.Ordinal) &&
                   culturesPanel.Contains("[SPY OSMOSIS]", StringComparison.Ordinal) &&
                   culturesPanel.Contains("[Organic Osmosis]", StringComparison.Ordinal) &&
                   culturesPanel.Contains("RemainingCooldownTurns=`2t` (next ready Turn `T358`", StringComparison.Ordinal) &&
                   !culturesPanel.Contains("cooldown 2t", StringComparison.Ordinal),
                $"Cultures panel must render final-era stars, EmblematicUnits, SpyingOsmosis, and compacted cooldown diagnosis.\n{culturesPanel}");

            // Civics panel: emit static-summary disclaimer ONCE (not repeated 10x) & clarify CivicStatuses.Unknown.
            // Include synthetic pure-ideology civics alongside real Civics_Army01..05 (whose real binary cost/unlock
            // effects now resolve from mercurydatabases.assetbundle in Round 14C) so single-legend dedup stays tested.
            v.CultureAndCivics.Civics = new();
            for (int i = 1; i <= 5; i++)
            {
                v.CultureAndCivics.Civics.Add(new CivicStateDto
                {
                    DefinitionName = $"Civics_Army0{i}",
                    LocalizedName = $"Military Law {i}",
                    Status = i == 4 ? "Unknown" : "Available",
                    ActivateFailureFlags = i == 4 ? "MustBeAvailable" : "None",
                    CanEnactNow = i != 4,
                    Choices = new()
                    {
                        new() { ChoiceIndex = 0, Name = $"Civics_Army0{i}_Choice01", LocalizedName = "Option A", ShiftAxis = "Order", LocalizedShiftAxis = "Order", ShiftDelta = 3, IdeologicalShift = "Order +3" },
                        new() { ChoiceIndex = 1, Name = $"Civics_Army0{i}_Choice02", LocalizedName = "Option B", ShiftAxis = "Order", LocalizedShiftAxis = "Order", ShiftDelta = -3, IdeologicalShift = "Order -3" }
                    }
                });
            }
            for (int s = 1; s <= 3; s++)
            {
                v.CultureAndCivics.Civics.Add(new CivicStateDto
                {
                    DefinitionName = $"Civics_SyntheticFlavor0{s}",
                    LocalizedName = $"Synthetic Custom {s}",
                    Status = "Available",
                    ActivateFailureFlags = "None",
                    CanEnactNow = true,
                    Choices = new()
                    {
                        new() { ChoiceIndex = 0, Name = $"Civics_SyntheticFlavor0{s}_Choice01", LocalizedName = "Custom A", ShiftAxis = "Order", LocalizedShiftAxis = "Order", ShiftDelta = 3, IdeologicalShift = "Order +3" },
                        new() { ChoiceIndex = 1, Name = $"Civics_SyntheticFlavor0{s}_Choice02", LocalizedName = "Custom B", ShiftAxis = "Order", LocalizedShiftAxis = "Order", ShiftDelta = -3, IdeologicalShift = "Order -3" }
                    }
                });
            }
            string civicsPanel = EnginePanelInspector.InspectPanel(v, "civics", null);
            int legendOccurrences = civicsPanel.Split("show static flavor/ideology only").Length - 1;
            Assert(legendOccurrences == 1 &&
                   !civicsPanel.Contains("Static summary shows flavor/ideology only", StringComparison.Ordinal) &&
                   civicsPanel.Contains("Status=NotYetTriggered (native CivicStatuses.Unknown", StringComparison.Ordinal) &&
                   !civicsPanel.Contains("Status=Unknown [MustBeAvailable]", StringComparison.Ordinal),
                $"Civics panel must emit flavor/ideology legend once and resolve CivicStatuses.Unknown cleanly.\n{civicsPanel}");

            // Religion panel: no hardcoded Civics_Religion06 when lock comes from EmpireMiscFlags (even on legacy bridge version).
            var relView = BuildBaseEra1View();
            relView.Religion.IsAtheist = true;
            relView.Religion.StateReligionIndex = 1;
            string relPanel = EnginePanelInspector.InspectPanel(relView, "religion", null);
            Assert(relPanel.Contains("Irreligion Lock (`EmpireMiscFlags` ->", StringComparison.Ordinal) &&
                   !relPanel.Contains("`Civics_Religion06`", StringComparison.Ordinal),
                $"Religion panel must not hardcode Civics_Religion06 when lock comes from EmpireMiscFlags.\n{relPanel}");
        });

        Run("DeepR4C-3: Idle OpenGift draft collapses 38 candidates into 1 line, DemandResponses renders ConversionGainExact, and GrievanceExtendedModels defaults & renders cleanly", () =>
        {
            var gDefaults = new GrievanceDto();
            Assert(gDefaults.RemainingTurns == null &&
                   gDefaults.IsCurrentlyValid == null &&
                   gDefaults.ObsoleteGainExact == null &&
                   gDefaults.OriginalOffenderEmpireIndex == null &&
                   gDefaults.OriginalVictimEmpireIndex == null &&
                   gDefaults.TileIndex == null &&
                   gDefaults.Column == null &&
                   gDefaults.Row == null,
                "GrievanceDto extended properties must all default to null.");

            var v = NegotiationView();
            v.Meta.BridgeVersion = "0.6.17";
            v.Meta.Turn = 220;
            v.Meta.IsAlive = true;
            foreach (var st in v.Meta.KnownFameStandings) st.IsAlive = true;
            v.Settlements = new();
            v.Military.OwnArmies = new();
            var rel = v.Diplomacy.MajorRelations.Single(r => r.OtherEmpireIndex == 2);
            rel.OtherIsAlive = true;
            rel.AvailableActions.Add(new() { Action = "StartToFillGiftProposition", IsAvailable = true, CanAfford = true, FailureFlags = "None" });
            rel.GiftDraft = null;
            rel.GiftCandidates = new();
            for (ulong c = 1; c <= 10; c++)
            {
                v.Settlements.Add(new() { SettlementGuid = 1000 + c, Status = "City", Name = $"City{c}" });
                rel.GiftCandidates.Add(new() { EntityGuid = 1000 + c, GiftType = "City", IsIncluded = false, FailureFlags = "None" });
            }
            for (ulong a = 1; a <= 28; a++)
            {
                v.Military.OwnArmies.Add(new() { ArmyGuid = 2000 + a, OwnerEmpireIndex = 1 });
                rel.GiftCandidates.Add(new() { EntityGuid = 2000 + a, GiftType = "Army", IsIncluded = false, FailureFlags = "None" });
            }
            v.Diplomacy.GrievanceViewerEmpireIndex = 1;
            v.Diplomacy.Grievances = new()
            {
                new()
                {
                    Index = 7,
                    AggrievedEmpireIndex = 1,
                    OffenderEmpireIndex = 2,
                    GrievanceType = "StoleMyPopulation",
                    Status = "Active",
                    TargetGainType = "Money",
                    MoneyValue = 400f,
                    MoneyValueExact = 400m,
                    TurnCreated = 215,
                    MaxDuration = 10,
                    RemainingTurns = 5,
                    IsCurrentlyValid = false,
                    ObsoleteGainExact = 125.5m,
                    OriginalOffenderEmpireIndex = 3,
                    OriginalVictimEmpireIndex = 1,
                    TileIndex = 42,
                    Column = 12,
                    Row = 3
                }
            };
            v.Diplomacy.Demands = new()
            {
                new()
                {
                    Index = 0,
                    InitiatorEmpireIndex = 2,
                    TargetEmpireIndex = 1,
                    GrievanceType = "StoleMyPopulation",
                    Status = "Invalid",
                    TargetGainType = "Money",
                    MoneyValue = 400f,
                    MoneyValueExact = 400m,
                    GrievanceCount = 1,
                    ConversionGain = 125.5f,
                    ConversionGainExact = 125.5m,
                    WarScoreCost = 10f,
                    WarScoreCostExact = 10m,
                    TurnCreated = 216
                }
            };

            string dipPanel = EnginePanelInspector.InspectPanel(v, "diplomacy", null);
            Assert(dipPanel.Contains("OpenGift draft idle for E2 (0 included; 10 cities, 28 armies eligible via diplomacy gift tool).", StringComparison.Ordinal) &&
                   !dipPanel.Contains("giftEntityId=1001", StringComparison.Ordinal) &&
                   !dipPanel.Contains("giftEntityId=2028", StringComparison.Ordinal),
                $"Idle OpenGift draft must collapse 38 candidate lines into 1 summary line.\n{dipPanel}");

            Assert(!dipPanel.Contains("RemainingTurns=`5`", StringComparison.Ordinal) && dipPanel.Contains("MaxDuration=") &&
                   dipPanel.Contains("GainValid=`False`", StringComparison.Ordinal) &&
                   dipPanel.Contains("ObsoleteGain=`125.5` Money", StringComparison.Ordinal) &&
                   dipPanel.Contains("OrigOffender=E3", StringComparison.Ordinal) &&
                   dipPanel.Contains("Loc=(12,3)", StringComparison.Ordinal) &&
                   dipPanel.Contains("ConversionGain=`125.5` Money", StringComparison.Ordinal) &&
                   dipPanel.Contains("WarScoreCost=`10`", StringComparison.Ordinal),
                $"Diplomacy panel must render grievance extended fields and Demand ConversionGainExact / WarScoreCost.\n{dipPanel}");
        });

        Run("DeepR4C-4: Source contracts verify FoW gating, IL-verified bindings, zero LocalEmpire/EffectMapper, and <=980-line caps", () =>
        {
            string socExt = V065Code("src/HumankindLLMBridge/Extractors/SocietyWondersEventsExtractor.cs");
            string sciPre = V065Code("src/HumankindLLMBridge/Extractors/SciencePrerequisites.cs");
            string relTenet = V065Code("src/HumankindLLMBridge/Extractors/ReligionTenetFacts.cs");
            string metaExt = V065Code("src/HumankindLLMBridge/Extractors/MetaEraEconomyExtractor.cs");
            string dipExt = V065Code("src/HumankindLLMBridge/Extractors/DiplomacyAndMinorExtractor.cs");

            Assert(!socExt.Contains("node.UnsatisfiedPrerequisites.Add", StringComparison.Ordinal) &&
                   sciPre.Contains("ResearchVisibility.RecordPrerequisite(n,ok)", StringComparison.Ordinal) &&
                   sciPre.Contains("ScienceAccess.Prerequisite.Invoke", StringComparison.Ordinal) &&
                   socExt.Contains("IdeologicalShift = shiftText", StringComparison.Ordinal) &&
                   socExt.Contains("FormatOsmosisDetails(osm)", StringComparison.Ordinal) &&
                   socExt.Contains("row.Amount=axis.Delta", StringComparison.Ordinal) &&
                   socExt.Contains("dto.Effects.Add(row)", StringComparison.Ordinal) &&
                   !socExt.Contains("dto.IdeologyEffectSummary", StringComparison.Ordinal) &&
                   !socExt.Contains("dto.EffectLines", StringComparison.Ordinal) &&
                   !socExt.Contains("dataSnap.Constructibles", StringComparison.Ordinal) &&
                   !socExt.Contains("exactUnlocksByTechDef", StringComparison.Ordinal),
                "Read the native prerequisite result and preserve ideology and osmosis projections without global constructible leaks.");

            Assert(sciPre.Contains("ExactUnlocks", StringComparison.Ordinal) &&
                   sciPre.Contains("ArmyUnitSlotUnlockInfo", StringComparison.Ordinal) &&
                   sciPre.Contains("UnlockedArmySlots", StringComparison.Ordinal) &&
                   sciPre.Contains("TurnsRemainingEstimate", StringComparison.Ordinal),
                "SciencePrerequisites must wire viewer-scoped ExactUnlocks, UnlockedArmySlots, and native TurnsRemainingEstimate.");

            Assert(!relTenet.Contains("PreviousTenetIndex", StringComparison.Ordinal) &&
                   !metaExt.Contains("PendingSinceTurn =", StringComparison.Ordinal) &&
                   !dipExt.Contains(".ReceivedCount =", StringComparison.Ordinal),
                "Legacy/boundary invariants on ReligionTenetFacts, MetaEraEconomyExtractor, and DiplomacyAndMinorExtractor must remain intact.");

            Assert(dipExt.Contains("FillDiplomaticGrievancesValidityArray", StringComparison.Ordinal) &&
                   dipExt.Contains("ComputeObsoleteGain", StringComparison.Ordinal) &&
                   dipExt.Contains("Array.Empty<bool>()") && dipExt.Contains("flags.Length==infos.Length") &&
                   !dipExt.Contains("PopulateDemandWarScoreCosts") && !dipExt.Contains("DemandWarCost") &&
                   !dipExt.Contains("RemainingTurns = g.") &&
                   dipExt.Contains("IsPositionExploredFor", StringComparison.Ordinal) &&
                   dipExt.Contains("DiplomaticViewerRules.KnowsMajor(view.Meta, g.OriginalOffenderIndex)", StringComparison.Ordinal) &&
                   dipExt.Contains("DiplomaticViewerRules.KnowsMajor(view.Meta, g.OriginalVictimIndex)", StringComparison.Ordinal),
                "DiplomacyAndMinorExtractor must bind IL-verified grievance/demand helpers with strict FoW gating.");

            foreach (var (name, src) in new[]
            {
                ("SocietyWondersEventsExtractor.cs", socExt),
                ("SciencePrerequisites.cs", sciPre),
                ("ReligionTenetFacts.cs", relTenet),
                ("MetaEraEconomyExtractor.cs", metaExt),
                ("DiplomacyAndMinorExtractor.cs", dipExt)
            })
            {
                Assert(!src.Contains("LocalEmpire", StringComparison.Ordinal) &&
                       !src.Contains("EffectMapper", StringComparison.Ordinal),
                    $"{name} must NEVER reference LocalEmpire or EffectMapper.");
            }

            string[] ownedFiles =
            {
                "src/HumankindArena.Contracts/GrievanceExtendedModels.cs",
                "src/HumankindLLMBridge/Extractors/SocietyWondersEventsExtractor.cs",
                "src/HumankindLLMBridge/Extractors/SciencePrerequisites.cs",
                "src/HumankindLLMBridge/Extractors/ReligionTenetFacts.cs",
                "src/HumankindLLMBridge/Extractors/MetaEraEconomyExtractor.cs",
                "src/HumankindLLMBridge/Extractors/DiplomacyAndMinorExtractor.cs",
                "src/HumankindArena.CliHost/Panels/ResearchTreePanel.cs",
                "src/HumankindArena.CliHost/Panels/ResearchQueueTiming.cs",
                "src/HumankindArena.CliHost/Panels/ProgressionAndSocietyPanels.cs",
                "src/HumankindArena.CliHost/Panels/ReligionAndCivicsPanels.cs",
                "src/HumankindArena.CliHost/Panels/DemandResponses.cs",
                "src/HumankindArena.CliHost/Panels/MilitaryAndDiplomacyPanels.cs",
                "src/HumankindArena.Orchestrator/Tests/DeepRound04CTechSocietyGrievancesTests.cs"
            };
            foreach (string relPath in ownedFiles)
            {
                Assert(V065FileExists(relPath), $"Expected Round 4C file missing: {relPath}");
                int lines = V065LineCount(relPath);
                Assert(lines > 0 && lines <= 980, $"Round 4C file {relPath} exceeds 980-line cap ({lines} lines).");
            }
        });
    }
}
