using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator;

public static class DeepRound14BWondersProgressFameAndDeedsLocalizationTests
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

    private static EmpireCompleteHumanView BuildBaseView(int seat = 0, int turn = 180) =>
        new()
        {
            Meta = new TurnMetaAndVictoryState
            {
                BridgeVersion = "0.6.17",
                GameId = "game-r14b",
                LoadId = "load-r14b",
                SandboxFrame = 2400,
                Turn = turn,
                WorldWidth = 76,
                WorldHeight = 43,
                WorldWrap = true,
                EmpireIndex = seat,
                EmpireName = "Zhou",
                NumberOfMajorEmpires = 4,
                IsAlive = true
            },
            EraAndCulture = new EraAndCultureState
            {
                CurrentEraIndex = 4,
                CurrentFactionName = "Civilization_Era4_MingChina",
                CurrentFactionLocalizedName = "Ming"
            },
            Economy = new EconomyAndResourcesState
            {
                InfluenceStock = 2400f,
                InfluenceStockExact = 2400m
            },
            Settlements = new List<SettlementCompleteState>
            {
                new()
                {
                    SettlementGuid = 1001UL,
                    Name = "Parisius",
                    Status = "City",
                    IsAbleToProduce = true,
                    Yields = new FimsDto { Industry = 90f }
                },
                new()
                {
                    SettlementGuid = 1002UL,
                    Name = "Hàojīng",
                    Status = "City",
                    IsAbleToProduce = true,
                    Yields = new FimsDto { Industry = 180f }
                }
            },
            WondersAndProjects = new WondersAndProjectsState
            {
                ClaimInfluenceExact = 500m,
                WonderClaimInfluenceThreshold = 500f,
                CompetitiveDeedsObserved = true,
                CompetitiveDeedsEnabled = true
            }
        };

    public static void Run(ref int passed, ref int failed)
    {
        int localPassed = 0;
        int localFailed = 0;
        Run((name, test) =>
        {
            try
            {
                test();
                localPassed++;
                Console.WriteLine($"  [PASS] {name}");
            }
            catch (Exception ex)
            {
                localFailed++;
                Console.WriteLine($"  [FAIL] {name} -> {ex.Message}\n{ex.StackTrace}");
            }
        });
        passed += localPassed;
        failed += localFailed;
    }

    public static void Run(Action<string, Action> runTest)
    {
        runTest("DeepR14B-1: Built own & foreign wonders emit Fame tag when observed and omit it cleanly when null (cross-seat parity + DeepRound05C protection)", () =>
        {
            var v = BuildBaseView(seat: 0);
            v.WondersAndProjects.ClaimAnyWonderFailures = "AllArtificialWondersAlreadyClaimed";
            v.WondersAndProjects.ClaimableWondersTotalCount = 0;
            v.WondersAndProjects.ArtificialWonders = new List<ArtificialWonderDto>
            {
                new()
                {
                    DefinitionName = "Extension_ArtificialWonder_Era1_Pyramids",
                    LocalizedName = "Pyramids of Giza",
                    EraIndex = 1,
                    Status = "Built",
                    IsBuilt = true,
                    ClaimedByEmpireIndex = 0,
                    IsClaimedByViewer = true,
                    FameOnFirstCompletion = 100f,
                    FameSource = "FirstOwnerAddFame",
                    EffectLines = new List<string> { "+20 Stability, -25% District Industry Cost" }
                },
                new()
                {
                    DefinitionName = "Extension_ArtificialWonder_Era1_Stonehenge",
                    LocalizedName = "Stonehenge",
                    EraIndex = 1,
                    Status = "Built",
                    IsBuilt = true,
                    ClaimedByEmpireIndex = 0,
                    IsClaimedByViewer = true,
                    FameOnFirstCompletion = null,
                    FameReward = null,
                    EffectLines = new List<string> { "+20 Stability, +10 Faith" }
                },
                new()
                {
                    DefinitionName = "Extension_ArtificialWonder_Era2_Colossus",
                    LocalizedName = "Colossus of Rhodes",
                    EraIndex = 2,
                    Status = "Built",
                    IsBuilt = true,
                    ClaimedByEmpireIndex = 2,
                    IsClaimedByViewer = false,
                    FameOnFirstCompletion = 100f,
                    FameSource = "FirstOwnerAddFame",
                    EffectLines = new List<string> { "+20 Stability, +15 Money" }
                }
            };

            string panel = EnginePanelInspector.InspectPanel(v, "wonders", null);
            string ownWithFame = panel.Split('\n').FirstOrDefault(l => l.Contains("Pyramids of Giza")) ?? string.Empty;
            string ownNullFame = panel.Split('\n').FirstOrDefault(l => l.Contains("Stonehenge")) ?? string.Empty;
            string foreignWithFame = panel.Split('\n').FirstOrDefault(l => l.Contains("Colossus of Rhodes")) ?? string.Empty;

            Assert(ownWithFame.Contains("(Era 1) | **`+100` Fame** | Claimed by Empire #0 (`Built`) | +20 Stability, -25% District Industry Cost", StringComparison.Ordinal),
                $"Own built wonder with structured Fame must render Fame tag symmetrically with foreign built wonders:\n{ownWithFame}");
            Assert(foreignWithFame.Contains("(Era 2) | **`+100` Fame** | Claimed by Empire #2 (`Built`)", StringComparison.Ordinal),
                $"Foreign built wonder must keep its Fame tag:\n{foreignWithFame}");
            Assert(ownNullFame.Contains("(Era 1) | Claimed by Empire #0 (`Built`) | +20 Stability, +10 Faith", StringComparison.Ordinal) &&
                   !ownNullFame.Contains("Fame", StringComparison.Ordinal),
                $"Built wonder with null ResolveWonderFameValue must omit Fame tag entirely (never emit fake/zero/Unknown Fame):\n{ownNullFame}");
        });

        runTest("DeepR14B-2: TruncateWonderTextAtWordBoundary cuts at clause boundaries ('; ' / ', ') and rewinds dangling '+1' tokens; built wonders use widened 280-char cap", () =>
        {
            string clauseList = "Holy Site; +20 Stability, +10 Faith, +1 Faith on adjacent Districts, +1 Influence per Territory, +1 Science per Researcher";
            string cutAtClause = EnginePanelInspector.TruncateWonderTextAtWordBoundary(clauseList, 42);
            Assert(cutAtClause == "Holy Site; +20 Stability, +10 Faith...",
                $"Must cut cleanly at ', ' clause boundary instead of dangling '+1...'. Got: '{cutAtClause}'");

            string semicolonList = "Acts as a Holy Site; +20 Stability on City; +10 Faith per adjacent Mountain; +2 Industry on every District";
            string cutAtSemi = EnginePanelInspector.TruncateWonderTextAtWordBoundary(semicolonList, 82);
            Assert(cutAtSemi == "Acts as a Holy Site; +20 Stability on City; +10 Faith per adjacent Mountain...",
                $"Must cut cleanly at '; ' clause boundary instead of '+2...'. Got: '{cutAtSemi}'");

            string proseWithSign = "Grants +20 Stability on City and +1 Faith per adjacent District across the empire";
            string cutProse = EnginePanelInspector.TruncateWonderTextAtWordBoundary(proseWithSign, 38);
            Assert(!cutProse.EndsWith("+1...", StringComparison.Ordinal) &&
                   !cutProse.EndsWith("and...", StringComparison.Ordinal) &&
                   cutProse == "Grants +20 Stability on City...",
                $"Must rewind dangling '+1' and connector words when no comma/semicolon exists. Got: '{cutProse}'");

            // Widened 280-char built wonder description preserves a ~220-char multi-clause bonus without truncation.
            var v = BuildBaseView(seat: 0);
            string longEffect = "Counts as a Holy Site; +20 Stability on City, +10 Faith on City, +1 Faith per Follower on State Religion, +2 Influence per Territory on Empire, +10% Science on City during Golden Age, +1 Industry on Makers Quarter";
            Assert(longEffect.Length > 180 && longEffect.Length < 260, $"Expected 180 < len < 260, got {longEffect.Length}.");
            v.WondersAndProjects.ArtificialWonders.Add(new ArtificialWonderDto
            {
                DefinitionName = "Extension_ArtificialWonder_Era3_AngkorWat",
                LocalizedName = "Angkor Wat",
                EraIndex = 3,
                Status = "Built",
                IsBuilt = true,
                ClaimedByEmpireIndex = 0,
                IsClaimedByViewer = true,
                FameOnFirstCompletion = 100f,
                EffectLines = new List<string> { longEffect }
            });
            string panel = EnginePanelInspector.InspectPanel(v, "wonders", null);
            Assert(panel.Contains(longEffect, StringComparison.Ordinal),
                $"Built wonder with {longEffect.Length}-char effect summary must render completely without premature 180-char truncation:\n{panel}");
        });

        runTest("DeepR14B-3: ClaimAny=LOCKED clarifies it blocks claiming a 2nd Wonder only when viewer has an active claimed/in-construction Wonder", () =>
        {
            var vActive = BuildBaseView(seat: 0);
            vActive.WondersAndProjects.ClaimAnyWonderFailures = "OtherArtificialWonderInConstruction";
            vActive.WondersAndProjects.ArtificialWonders.Add(new ArtificialWonderDto
            {
                DefinitionName = "Extension_ArtificialWonder_Era4_TajMahal",
                LocalizedName = "Taj Mahal",
                EraIndex = 4,
                Status = "Claimed",
                ClaimedByEmpireIndex = 0,
                ClaimerEmpireIndex = 0,
                IsClaimedByViewer = true,
                CanPlaceNow = true,
                CanUnclaimNow = true
            });
            string activePanel = EnginePanelInspector.InspectPanel(vActive, "wonders", null);
            string headerActive = activePanel.Split('\n')[0];
            Assert(headerActive.Contains("ClaimAny=LOCKED(`OtherArtificialWonderInConstruction`) (blocks claiming a 2nd Wonder only — does NOT block placing, funding, or unclaiming your active claimed Wonder below)", StringComparison.Ordinal),
                $"Header must clarify ClaimAny=LOCKED scope when viewer has an active claimed Wonder:\n{headerActive}");

            // Without ownBlockingWonder, do NOT emit the 2nd-wonder note.
            var vNone = BuildBaseView(seat: 0);
            vNone.Economy.InfluenceStock = 100f;
            vNone.Economy.InfluenceStockExact = 100m;
            vNone.WondersAndProjects.ClaimAnyWonderFailures = "NotEnoughWonderCulturalStock";
            string nonePanel = EnginePanelInspector.InspectPanel(vNone, "wonders", null);
            string headerNone = nonePanel.Split('\n')[0];
            Assert(headerNone.Contains("ClaimAny=LOCKED(`NotEnoughWonderCulturalStock`)", StringComparison.Ordinal) &&
                   !headerNone.Contains("blocks claiming a 2nd Wonder only", StringComparison.Ordinal),
                $"Header must omit 2nd-wonder note when viewer has no own blocking Wonder:\n{headerNone}");
        });

        runTest("DeepR14B-4: Wonder in-progress distinguishes PlacedIn= vs Participants, omits empty queue ETA slot, keeps PausedBehind/pooled ETA clean, and eliminates doubled '..'", () =>
        {
            var v = BuildBaseView(seat: 0);
            v.WondersAndProjects.ClaimAnyWonderFailures = "OtherArtificialWonderInConstruction";
            // Placed in Parisius (1001), actively funded by Hàojīng (1002) at queue [0].
            v.Settlements[1].ConstructionQueue.Add(new QueuedConstructionDto
            {
                QueueIndex = 0,
                DefinitionName = "Extension_ArtificialWonderParticipation_Era4_TajMahal",
                LocalizedName = "Taj Mahal",
                ProductionCost = 2147484f
            });
            v.WondersAndProjects.ArtificialWonders.Add(new ArtificialWonderDto
            {
                DefinitionName = "Extension_ArtificialWonder_Era4_TajMahal",
                LocalizedName = "Taj Mahal",
                EraIndex = 4,
                Status = "InConstruction",
                IsInConstruction = true,
                ClaimedByEmpireIndex = 0,
                ClaimerEmpireIndex = 0,
                IsClaimedByViewer = true,
                FameOnFirstCompletion = 100f,
                FameSource = "FirstOwnerAddFame",
                EngineProductionCost = 2400f,
                EngineProductionCostExact = 2400m,
                IsEngineProductionCostExact = true,
                ProductionCostSource = "L1Ewc",
                ProgressPercent = 40,
                RemainingTurns = 8,
                PlacementSettlementGuid = 1001UL,
                PlacementSettlementName = "Parisius"
            });
            v.WondersAndProjects.EmpireWideConstructions.Add(new EmpireWideConstructionDto
            {
                DefinitionName = "Extension_ArtificialWonder_Era4_TajMahal",
                LocalizedName = "Taj Mahal",
                ParticipationDefinitionName = "Extension_ArtificialWonderParticipation_Era4_TajMahal",
                EmpireIndex = 0,
                TileIndex = 10 * 76 + 15,
                Cost = 2400f,
                CostExact = 2400m,
                Invested = 960f,
                InvestedExact = 960m,
                ProgressPercent = 40,
                RawProductionTimer = 8,
                RemainingTurns = 8,
                ProductionGainPerTurn = 180f,
                ProductionTimeState = "Finite",
                IsFrozen = false,
                CanCancelNow = false,
                Status = "InConstruction",
                IsAllocated = true,
                PoolAllocationIndex = 1,
                ParticipantsObserved = true,
                ParticipatingSettlementGuids = new List<ulong> { 1002UL },
                FailureFlags = "None"
            });
            // Foreign EWC row must never leak PlacedIn= or participants.
            v.WondersAndProjects.EmpireWideConstructions.Add(new EmpireWideConstructionDto
            {
                DefinitionName = "Extension_ArtificialWonder_Era3_AngkorWat",
                LocalizedName = "Angkor Wat",
                EmpireIndex = 2,
                TileIndex = 20 * 76 + 30,
                IsAllocated = true,
                VisibleSiteOnly = true,
                Status = null
            });

            string panel = EnginePanelInspector.InspectPanel(v, "wonders", null);
            string activeHeaderLine = panel.Split('\n').FirstOrDefault(l => l.Contains("Your Active Claimed Wonder")) ?? string.Empty;
            string progressLine = panel.Split('\n').FirstOrDefault(l => l.Contains("Your Wonder Build Progress")) ?? string.Empty;
            string ewcLine = panel.Split('\n').FirstOrDefault(l => l.Contains("Active Shared / Wonder Constructions") == false && l.Contains("Owner=E0")) ?? string.Empty;
            string foreignEwcLine = panel.Split('\n').FirstOrDefault(l => l.Contains("Owner=E2")) ?? string.Empty;

            Assert(!activeHeaderLine.Contains("..", StringComparison.Ordinal),
                $"Active InConstruction wonder header line must never contain doubled '..':\n{activeHeaderLine}");
            Assert(progressLine.Contains("PlacedIn=`Parisius`", StringComparison.Ordinal) &&
                   !progressLine.Contains("Settlement=`Parisius`", StringComparison.Ordinal),
                $"Wonder build progress must label placement city as PlacedIn=`Parisius`, not bare Settlement=:\n{progressLine}");
            Assert(ewcLine.Contains("PlacedIn=`Parisius`", StringComparison.Ordinal) &&
                   ewcLine.Contains("Participants=[Hàojīng]", StringComparison.Ordinal) &&
                   !ewcLine.Contains("queue ETA Estimated", StringComparison.Ordinal) &&
                   !ewcLine.Contains("..", StringComparison.Ordinal),
                $"Own EWC with RawProductionTimer must show PlacedIn=`Parisius` alongside Participants=[Hàojīng] and omit empty '(queue ETA Estimated: , ...)':\n{ewcLine}");
            Assert(!foreignEwcLine.Contains("PlacedIn=", StringComparison.Ordinal) &&
                   !foreignEwcLine.Contains("Participants=", StringComparison.Ordinal),
                $"Foreign EWC row must stay FoW-safe and never emit PlacedIn= or Participants=:\n{foreignEwcLine}");

            // Add Parisius paused behind [0] -> PausedBehind[0] is still surfaced cleanly without "(queue ETA Estimated:".
            v.Settlements[0].ConstructionQueue.Add(new QueuedConstructionDto { QueueIndex = 0, DefinitionName = "Infrastructure_Granary" });
            v.Settlements[0].ConstructionQueue.Add(new QueuedConstructionDto { QueueIndex = 1, DefinitionName = "Extension_ArtificialWonderParticipation_Era4_TajMahal" });
            string pausedPanel = EnginePanelInspector.InspectPanel(v, "wonders", null);
            string pausedEwcLine = pausedPanel.Split('\n').FirstOrDefault(l => l.Contains("Owner=E0")) ?? string.Empty;
            Assert(pausedEwcLine.Contains("(PausedBehind[0]=[Parisius(@[1], 0/t until head)])", StringComparison.Ordinal) &&
                   !pausedEwcLine.Contains("queue ETA Estimated", StringComparison.Ordinal),
                $"PausedBehind[0] should surface cleanly without an empty 'queue ETA Estimated:' prefix:\n{pausedEwcLine}");

            // When RawProductionTimer is absent and pooled ETA exists, render '(queue ETA Estimated: ActiveAt[0]=... (~Nt pooled))' with NO leading comma!
            v.WondersAndProjects.EmpireWideConstructions[0].RawProductionTimer = null;
            v.WondersAndProjects.EmpireWideConstructions[0].RemainingTurns = null;
            v.WondersAndProjects.EmpireWideConstructions[0].ProductionTimeState = null;
            string pooledPanel = EnginePanelInspector.InspectPanel(v, "wonders", null);
            string pooledEwcLine = pooledPanel.Split('\n').FirstOrDefault(l => l.Contains("Owner=E0")) ?? string.Empty;
            Assert(pooledEwcLine.Contains("(queue ETA Estimated: ActiveAt[0]=[Hàojīng(+180.0/t) => Combined=+180.0 Ind/t] (~8t pooled)", StringComparison.Ordinal) &&
                   !pooledEwcLine.Contains("queue ETA Estimated: ,", StringComparison.Ordinal),
                $"Pooled queue ETA must never have a stray leading comma after 'Estimated: ':\n{pooledEwcLine}");
        });

        runTest("DeepR14B-5: FormatWonderCostTag maps internal L1Ewc to LiveEmpireCost while preserving EngineDefCost and suppressing stale Built L1Ewc", () =>
        {
            var liveWonder = new ArtificialWonderDto
            {
                DefinitionName = "Extension_ArtificialWonder_Era4_BigBen",
                Status = "InConstruction",
                IsInConstruction = true,
                EngineProductionCost = 2400f,
                EngineProductionCostExact = 2400m,
                IsEngineProductionCostExact = true,
                ProductionCostSource = "L1Ewc"
            };
            string liveTag = EnginePanelInspector.FormatWonderCostTag(liveWonder);
            Assert(liveTag.Contains("Cost=`2400` Ind", StringComparison.Ordinal) &&
                   liveTag.Contains("CostSource=`LiveEmpireCost`", StringComparison.Ordinal) &&
                   !liveTag.Contains("L1Ewc", StringComparison.Ordinal),
                $"Internal L1Ewc provenance must render as LiveEmpireCost, never raw L1Ewc. Got: {liveTag}");

            var defWonder = new ArtificialWonderDto
            {
                DefinitionName = "Extension_ArtificialWonder_Era3_AngkorWat",
                Status = "Unclaimed",
                EngineProductionCost = 1200f,
                EngineProductionCostExact = 1200m,
                IsEngineProductionCostExact = true,
                ProductionCostSource = "EngineDefCost"
            };
            string defTag = EnginePanelInspector.FormatWonderCostTag(defWonder);
            Assert(defTag.Contains("Cost=`1200` Ind", StringComparison.Ordinal) &&
                   defTag.Contains("CostSource=`EngineDefCost`", StringComparison.Ordinal),
                $"EngineDefCost provenance must remain intact. Got: {defTag}");

            var builtStale = new ArtificialWonderDto
            {
                DefinitionName = "Extension_ArtificialWonder_Era1_Stonehenge",
                Status = "Built",
                IsBuilt = true,
                EngineProductionCost = 1400f,
                IsEngineProductionCostExact = true,
                ProductionCostSource = "L1Ewc"
            };
            Assert(EnginePanelInspector.FormatWonderCostTag(builtStale).Length == 0,
                "Built wonder with stale L1Ewc cost must continue to be suppressed.");
        });

        runTest("DeepR14B-6: LocalizationCore & CompetitiveDeedPanel resolve Repeatable_Science (Symposium), ProjectFamily_SpaceRace (Interplanetary Expedition), and {0} Pioneer deeds cleanly with FoW safety", () =>
        {
            bool bundleLoaded = !string.IsNullOrEmpty(
                OfficialEnglishLocalization.TryResolveExactEnKey("%NationalProjectFamily_SpaceRaceTitle"));

            var v = BuildBaseView(seat: 0);
            v.Technology.AllTechnologies.Add(new TechnologyNodeDto
            {
                DefinitionName = "Technology_Era5_10",
                LocalizedName = "Electricity",
                EraIndex = 5,
                State = "Locked"
            });
            v.WondersAndProjects.CompetitiveDeeds = new List<CompetitiveDeedDto>
            {
                new()
                {
                    ViewerEmpireIndex = 0,
                    DefinitionName = "Fame_CompetitiveDeed_NationalProjectCompleted",
                    DeedType = "PerNationalProject",
                    ElementName = "ProjectFamily_SpaceRace",
                    IsSpecified = true,
                    CanBeWonByViewer = true,
                    FameReward = 100f
                },
                new()
                {
                    ViewerEmpireIndex = 0,
                    DefinitionName = "Fame_CompetitiveDeed_RepeatableCompleted_ScienceExperiment",
                    DeedType = "PerRepeatable",
                    ElementName = "Repeatable_Science",
                    IsSpecified = true,
                    CanBeWonByViewer = true,
                    FameReward = 50f
                },
                new()
                {
                    ViewerEmpireIndex = 0,
                    DefinitionName = "Fame_CompetitiveDeed_NaturalWonderDiscovered",
                    DeedType = "PerNaturalWonder",
                    MapTargetName = "NaturalWonder_MountEverest",
                    IsSpecified = true,
                    CanBeWonByViewer = true,
                    FameReward = 50f
                },
                new()
                {
                    ViewerEmpireIndex = 0,
                    DefinitionName = "Fame_CompetitiveDeed_NationalProjectCompleted",
                    LocalizedName = "{0} Pioneer",
                    DeedType = "PerNationalProject",
                    ElementName = null,
                    IsSpecified = false,
                    GroupedUntilWon = true,
                    CanBeWonByViewer = true,
                    FameReward = 100f
                },
                new()
                {
                    ViewerEmpireIndex = 0,
                    DefinitionName = "Fame_CompetitiveDeed_ContinentMapped",
                    LocalizedName = "Ptolemy",
                    DeedType = "PerContinent",
                    MapTargetName = "Orbis",
                    IsSpecified = true,
                    CanBeWonByViewer = true,
                    FameReward = 150f
                }
            };

            string deedsPanel = EnginePanelInspector.InspectPanel(v, "deeds", null);

            // Preserve raw target ID tokens required by PatrolTests_62_68 and never emit unresolved "{0}" placeholders!
            Assert(deedsPanel.Contains("Project family ProjectFamily_SpaceRace", StringComparison.Ordinal) &&
                   deedsPanel.Contains("Repeatable target Repeatable_Science", StringComparison.Ordinal) &&
                   deedsPanel.Contains("- Ptolemy |", StringComparison.Ordinal) &&
                   deedsPanel.Contains("Target Orbis", StringComparison.Ordinal) &&
                   !deedsPanel.Contains("{0}", StringComparison.Ordinal),
                $"Deeds panel must preserve PatrolTests_62_68/76_81 target tokens and never leak literal '{{0}}':\n{deedsPanel}");

            // Unspecified/grouped card must fall back cleanly without leaking hidden target or literal "{0}".
            string groupedLine = deedsPanel.Split('\n').FirstOrDefault(l => l.Contains("Grouped target")) ?? string.Empty;
            Assert(groupedLine.Contains("Fame achievement [Fame_CompetitiveDeed_NationalProjectCompleted]", StringComparison.Ordinal) &&
                   !groupedLine.Contains("{0}", StringComparison.Ordinal),
                $"Grouped/unspecified deed with '{{0}}' template must fall back cleanly without unresolved placeholder:\n{groupedLine}");

            if (bundleLoaded)
            {
                Assert(OfficialEnglishLocalization.ResolveOfficialTitle("Repeatable_Science") == "Symposium",
                    $"Repeatable_Science must resolve to Symposium via %ConstructibleInfrastructure_Repeatable_ScienceTitle; got '{OfficialEnglishLocalization.ResolveOfficialTitle("Repeatable_Science")}'.");
                Assert(OfficialEnglishLocalization.ResolveOfficialTitle("Repeatable_Food") == "Feast",
                    $"Repeatable_Food must resolve to Feast; got '{OfficialEnglishLocalization.ResolveOfficialTitle("Repeatable_Food")}'.");
                Assert(OfficialEnglishLocalization.ResolveOfficialTitle("ProjectFamily_SpaceRace") == "Interplanetary Expedition",
                    $"ProjectFamily_SpaceRace must resolve to Interplanetary Expedition via %NationalProjectFamily_SpaceRaceTitle; got '{OfficialEnglishLocalization.ResolveOfficialTitle("ProjectFamily_SpaceRace")}'.");
                Assert(OfficialEnglishLocalization.ResolveOfficialTitle("ProjectFamily_NuclearTest") == "Nuclear Weapons Test",
                    $"ProjectFamily_NuclearTest must resolve to Nuclear Weapons Test; got '{OfficialEnglishLocalization.ResolveOfficialTitle("ProjectFamily_NuclearTest")}'.");

                Assert(deedsPanel.Contains("- Interplanetary Expedition Pioneer |", StringComparison.Ordinal) &&
                       deedsPanel.Contains("Project family ProjectFamily_SpaceRace (`Interplanetary Expedition`)", StringComparison.Ordinal) &&
                       deedsPanel.Contains("Complete all levels of Interplanetary Expedition.", StringComparison.Ordinal),
                    $"SpaceRace deed must format '{{0}} Pioneer' and SpecificDescription cleanly:\n{deedsPanel}");
                Assert(deedsPanel.Contains("- Symposium Pioneer |", StringComparison.Ordinal) &&
                       deedsPanel.Contains("Repeatable target Repeatable_Science (`Symposium`)", StringComparison.Ordinal) &&
                       deedsPanel.Contains("Complete a Symposium.", StringComparison.Ordinal),
                    $"Repeatable_Science deed must format '{{0}} Pioneer' and SpecificDescription cleanly:\n{deedsPanel}");
                Assert(deedsPanel.Contains("- Wonderful Mount Everest |", StringComparison.Ordinal) &&
                       deedsPanel.Contains("Target NaturalWonder_MountEverest (`Mount Everest`)", StringComparison.Ordinal) &&
                       deedsPanel.Contains("Be the first to discover Mount Everest.", StringComparison.Ordinal),
                    $"NaturalWonderDiscovered specified deed must format 'Wonderful {{0}}' and target title cleanly:\n{deedsPanel}");
            }
        });

        runTest("DeepR14B-7: Strict line caps (<= 980) and zero LocalEmpire/EffectMapper across all Round 14B owned files", () =>
        {
            string root = FindRepoRoot();
            var owned = new (string RelPath, int MaxLines, bool CheckHygiene)[]
            {
                ("src/HumankindArena.CliHost/Panels/WondersAndDeedsPanels.cs", 980, true),
                ("src/HumankindArena.CliHost/Panels/Batch2PanelRendering.cs", 980, true),
                ("src/HumankindArena.CliHost/Panels/CompetitiveDeedPanel.cs", 980, true),
                ("src/HumankindArena.CliHost/Localization/LocalizationCore.cs", 980, true),
                ("src/HumankindArena.Orchestrator/Tests/DeepRound14BWondersProgressFameAndDeedsLocalizationTests.cs", 980, false)
            };
            foreach (var (relPath, maxLines, checkHygiene) in owned)
            {
                string fullPath = Path.Combine(root, relPath.Replace('/', Path.DirectorySeparatorChar));
                Assert(File.Exists(fullPath), $"Missing Round 14B file: {relPath}");
                string[] lines = File.ReadAllLines(fullPath);
                Assert(lines.Length > 0 && lines.Length <= maxLines,
                    $"{relPath} has {lines.Length} lines (cap {maxLines}).");
                if (checkHygiene)
                {
                    string text = string.Join("\n", lines);
                    Assert(!text.Contains("LocalEmpire", StringComparison.OrdinalIgnoreCase) &&
                           !text.Contains("EffectMapper", StringComparison.OrdinalIgnoreCase),
                        $"Production file {relPath} must contain zero LocalEmpire or EffectMapper references.");
                }
            }
        });
    }
}
