using System.Text;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;

public static class DeepRound11DLuxurySupremacyPollutionAndResearch92Tests
{
    public static void Run(Action<string, Action> runTest)
    {
        runTest("DeepR11D-1: Zero-world-access map luxury never fabricates Supremacy=0/1 or Required share=50%, passes live PlayerViewBoundary, and fails closed under FoW", () =>
        {
            var view = MakeBaseView(empireIndex: 1, turn: 356);
            var ambergris = new EmpireResourceStateDto
            {
                Name = "Luxury29",
                MapResourceName = "Resource29",
                LocalizedName = "Ambergris",
                IsStrategic = false,
                HasAppeared = true,
                IsDiscovered = true,
                HaveGodAccess = false,
                IsExtractionUnlocked = true,
                TotalAccessCount = 0f,
                TotalAccessCountExact = 0m,
                ProducedAccessCount = 0m,
                WondrousDefinitionName = "Extension_Wondrous_Resource29",
                WondrousTechnologyName = "Technology_Era5_Patronage",
                WondrousTechnologyKnown = true,
                WondrousTechnologyResearched = true,
                ResourceDepositSupremacyRatio = 0.5f,
                ResourceDepositSupremacyRatioExact = 0.5m,
                HasResourceSupremacy = false,
                WorldTotalDepositsCount = 0,
                NativeSupremacyRequiredCount = null,
                SupremacyRequiredCount = null,
                WondrousOwnerEmpireIndex = null
            };
            var obsidian = new EmpireResourceStateDto
            {
                Name = "Luxury17",
                MapResourceName = "Resource17",
                LocalizedName = "Obsidian",
                IsStrategic = false,
                HasAppeared = true,
                IsDiscovered = true,
                HaveGodAccess = false,
                IsExtractionUnlocked = true,
                TotalAccessCount = 0f,
                TotalAccessCountExact = 0m,
                ProducedAccessCount = 0m,
                WondrousDefinitionName = "Extension_Wondrous_Resource17",
                WondrousTechnologyName = "Technology_Era5_Patronage",
                WondrousTechnologyKnown = true,
                WondrousTechnologyResearched = true,
                ResourceDepositSupremacyRatio = 0.5f,
                ResourceDepositSupremacyRatioExact = 0.5m,
                HasResourceSupremacy = false,
                WorldTotalDepositsCount = 0,
                NativeSupremacyRequiredCount = null,
                SupremacyRequiredCount = null,
                WondrousOwnerEmpireIndex = -1
            };
            view.Economy.Resources = new List<EmpireResourceStateDto> { ambergris, obsidian };

            // Live 0.6.17 frame with WorldTotalDepositsCount=0 must remain valid at PlayerViewBoundary.
            PlayerViewBoundary.Check(view, 1, view.Meta.GameId);

            // WorldAccess reports native 0, while Required returns null (never clamps Max(1, 0) = 1).
            Assert(ResourceLedger.WorldAccess(view, ambergris) == 0 &&
                   ResourceLedger.Required(view, ambergris) == null &&
                   ResourceLedger.WorldAccess(view, obsidian) == 0 &&
                   ResourceLedger.Required(view, obsidian) == null,
                $"Zero-world-access luxury must preserve WorldAccess==0 and return Required==null. Got WA={ResourceLedger.WorldAccess(view, ambergris)}, Req={ResourceLedger.Required(view, ambergris)}.");

            string panel = EnginePanelInspector.InspectPanel(view, "economy", null);
            string[] lines = panel.Split('\n');
            string amberLine = lines.Single(l => l.Contains("ResourceId=`Luxury29`", StringComparison.Ordinal));
            string obsLine = lines.Single(l => l.Contains("ResourceId=`Luxury17`", StringComparison.Ordinal));

            foreach (string zeroLine in new[] { amberLine, obsLine })
            {
                Assert(zeroLine.Contains("No map deposits (0 world access)", StringComparison.Ordinal) &&
                       !zeroLine.Contains("Supremacy=`0/1`", StringComparison.Ordinal) &&
                       !zeroLine.Contains("Supremacy=", StringComparison.Ordinal) &&
                       !zeroLine.Contains("SupremacyMet=`False`", StringComparison.Ordinal) &&
                       !zeroLine.Contains("world access units=`0`", StringComparison.Ordinal) &&
                       !zeroLine.Contains("Required share=", StringComparison.Ordinal),
                    $"Zero-world-access map luxury must show concise No map deposits (0 world access) without fake Supremacy=0/1 or Required share:\n{zeroLine}");
            }

            // FoW guard: if any major empire is unmet on a live 0.6.17 frame, WorldAccess stays null and must NOT reveal 0 world deposits.
            view.Meta.KnownFameStandings.RemoveAll(s => s.EmpireIndex == 3);
            Assert(ResourceLedger.WorldAccess(view, ambergris) == null &&
                   ResourceLedger.Required(view, ambergris) == null,
                "Incomplete contact set must hide world deposit count (WorldAccess==null).");
            string fowPanel = EnginePanelInspector.InspectPanel(view, "economy", null);
            Assert(!fowPanel.Contains("No map deposits (0 world access)", StringComparison.Ordinal),
                $"Incomplete FoW contact set must never reveal zero world deposits:\n{fowPanel}");

            // Legacy archive with WorldTotalDepositsCount=0 and bogus SupremacyRequiredCount=1 must still yield Required==null.
            var legacyView = MakeBaseView(empireIndex: 1, turn: 356);
            legacyView.Meta.BridgeVersion = "0.6.10";
            var legacyZero = new EmpireResourceStateDto
            {
                Name = "Luxury29", MapResourceName = "Resource29", LocalizedName = "Ambergris",
                IsStrategic = false, HasAppeared = true, IsDiscovered = true, HaveGodAccess = false,
                ProducedAccessCount = 0m, WorldTotalDepositsCount = 0, SupremacyRequiredCount = 1,
                ResourceDepositSupremacyRatioExact = 0.5m, HasResourceSupremacy = false, WondrousTechnologyResearched = true
            };
            Assert(ResourceLedger.WorldAccess(legacyView, legacyZero) == 0 &&
                   ResourceLedger.Required(legacyView, legacyZero) == null,
                "Legacy zero-deposit row must also yield Required==null.");
        });

        runTest("DeepR11D-2: Already-owned manufactories (OWNED BY YOU / Owned by E2) omit redundant Required share=50% while unbuilt worldAccess>0, Luxury31, and Luxury32..34 remain intact", () =>
        {
            var view = MakeBaseView(empireIndex: 1, turn: 356);
            var ownedByYou = new EmpireResourceStateDto
            {
                Name = "Luxury25", MapResourceName = "Resource25", LocalizedName = "Gold",
                IsStrategic = false, HasAppeared = true, IsDiscovered = true, HaveGodAccess = false,
                IsExtractionUnlocked = true,
                TotalAccessCount = 4f, TotalAccessCountExact = 4m, ProducedAccessCount = 3m,
                WondrousDefinitionName = "Extension_Wondrous_Resource25",
                WondrousOwnerEmpireIndex = 1, IsWondrous = true,
                ResourceDepositSupremacyRatio = 0.5f, ResourceDepositSupremacyRatioExact = 0.5m
            };
            var ownedByPeer = new EmpireResourceStateDto
            {
                Name = "Luxury13", MapResourceName = "Resource13", LocalizedName = "Coffee",
                IsStrategic = false, HasAppeared = true, IsDiscovered = true, HaveGodAccess = false,
                IsExtractionUnlocked = true,
                TotalAccessCount = 1f, TotalAccessCountExact = 1m, ProducedAccessCount = 0m,
                WondrousDefinitionName = "Extension_Wondrous_Resource13",
                WondrousOwnerEmpireIndex = 2, IsWondrous = false,
                ResourceDepositSupremacyRatio = 0.5f, ResourceDepositSupremacyRatioExact = 0.5m
            };
            var unbuiltActive = new EmpireResourceStateDto
            {
                Name = "Luxury19", MapResourceName = "Resource07", LocalizedName = "Saffron",
                IsStrategic = false, HasAppeared = true, IsDiscovered = true, HaveGodAccess = false,
                IsExtractionUnlocked = true,
                TotalAccessCount = 2f, TotalAccessCountExact = 2m, ProducedAccessCount = 2m,
                WondrousDefinitionName = "Extension_Wondrous_Resource07",
                WondrousTechnologyName = "Technology_Era5_Patronage",
                WondrousTechnologyKnown = true, WondrousTechnologyResearched = true,
                ResourceDepositSupremacyRatio = 0.5f, ResourceDepositSupremacyRatioExact = 0.5m,
                HasResourceSupremacy = false, WorldTotalDepositsCount = 7,
                SupremacyConstructionMinimum = 4m, SupremacyRequiredCount = null
            };
            var weapons = new EmpireResourceStateDto
            {
                Name = "Luxury31", MapResourceName = "Resource31", LocalizedName = "Weapons",
                IsStrategic = false, HasAppeared = true, IsDiscovered = true, HaveGodAccess = false,
                IsExtractionUnlocked = true,
                TotalAccessCount = 5f, TotalAccessCountExact = 5m, ProducedAccessCount = 5m,
                WondrousDefinitionName = "Extension_Wondrous_Resource31",
                WondrousTechnologyName = "Technology_Era5_Patronage",
                WondrousTechnologyKnown = true, WondrousTechnologyResearched = true,
                ResourceDepositSupremacyRatio = 0.5f, ResourceDepositSupremacyRatioExact = 0.5m,
                HasResourceSupremacy = true, WorldTotalDepositsCount = null
            };
            var pharma = new EmpireResourceStateDto
            {
                Name = "Luxury32", MapResourceName = "Resource32", LocalizedName = "Pharmaceuticals",
                IsStrategic = false, HasAppeared = true, IsDiscovered = true, HaveGodAccess = false,
                IsExtractionUnlocked = true,
                TotalAccessCount = 2f, TotalAccessCountExact = 2m, ProducedAccessCount = 2m,
                WondrousDefinitionName = ""
            };
            view.Economy.Resources = new List<EmpireResourceStateDto> { ownedByYou, ownedByPeer, unbuiltActive, weapons, pharma };

            Assert(ResourceLedger.Required(view, unbuiltActive) == 4m,
                $"Expected unbuilt Saffron Required==4, got {ResourceLedger.Required(view, unbuiltActive)}.");

            string panel = EnginePanelInspector.InspectPanel(view, "economy", null);
            string[] lines = panel.Split('\n');
            string youLine = lines.Single(l => l.Contains("ResourceId=`Luxury25`", StringComparison.Ordinal));
            string peerLine = lines.Single(l => l.Contains("ResourceId=`Luxury13`", StringComparison.Ordinal));
            string saffronLine = lines.Single(l => l.Contains("ResourceId=`Luxury19`", StringComparison.Ordinal));
            string weaponsLine = lines.Single(l => l.Contains("ResourceId=`Luxury31`", StringComparison.Ordinal));
            string pharmaLine = lines.Single(l => l.Contains("ResourceId=`Luxury32`", StringComparison.Ordinal));

            Assert(youLine.Contains("WondrousManufactory=`OWNED BY YOU` (`Extension_Wondrous_Resource25`)", StringComparison.Ordinal) &&
                   !youLine.Contains("Required share=", StringComparison.Ordinal),
                $"Already-owned (you) manufactory must omit redundant Required share:\n{youLine}");
            Assert(peerLine.Contains("WondrousManufactory=`Owned by E2` (`Extension_Wondrous_Resource13`)", StringComparison.Ordinal) &&
                   !peerLine.Contains("Required share=", StringComparison.Ordinal),
                $"Already-owned (E2) manufactory must omit redundant Required share:\n{peerLine}");
            Assert(saffronLine.Contains("Supremacy=`2/4` (construction minimum, world access units=`7`)", StringComparison.Ordinal) &&
                   saffronLine.Contains("SupremacyMet=`False`", StringComparison.Ordinal) &&
                   saffronLine.Contains("Required share=50%", StringComparison.Ordinal),
                $"Unbuilt map luxury with worldAccess>0 must keep Supremacy and Required share=50%:\n{saffronLine}");
            Assert(weaponsLine.Contains("Supremacy=`5`", StringComparison.Ordinal) &&
                   weaponsLine.Contains("SupremacyMet=`True`", StringComparison.Ordinal) &&
                   weaponsLine.Contains("Required share=50%", StringComparison.Ordinal),
                $"Luxury31 with SupremacyMet=True must stay intact:\n{weaponsLine}");
            Assert(pharmaLine.Contains("No Wondrous Manufactory", StringComparison.Ordinal) &&
                   !pharmaLine.Contains("Required share=", StringComparison.Ordinal),
                $"Luxury32 without WondrousDefinitionName must keep No Wondrous Manufactory:\n{pharmaLine}");
        });

        runTest("DeepR11D-3: EconomyAndTradePanels collapses Pollution Disabled in this match to 1 clean line while preserving enabled pollution verbatim", () =>
        {
            var view = MakeBaseView(empireIndex: 1, turn: 356);
            view.Diplomacy.MajorRelations = new List<MajorDiplomaticRelationDto>
            {
                new() { OtherEmpireIndex = 0, OtherEmpireName = "Swedes", OtherIsAlive = true },
                new() { OtherEmpireIndex = 2, OtherEmpireName = "Persians", OtherIsAlive = true }
            };
            for (int c = 1; c <= 10; c++)
            {
                view.Settlements.Add(new SettlementCompleteState
                {
                    SettlementGuid = (ulong)(7000 + c),
                    Name = $"City{c}",
                    Status = "City",
                    Yields = new FimsDto { Pollution = c * 2f }
                });
            }
            view.Economy.PollutionEnabled = false;
            view.Economy.EmpirePollutionStock = 0f;
            view.Economy.EmpirePollutionNet = 0f;
            view.Economy.GlobalPollutionStock = 0f;
            view.Economy.GlobalPollutionNet = 0f;
            view.Economy.GlobalLowPollutionThreshold = 15000f;
            view.Economy.GlobalEndGamePollutionThreshold = 3200f;
            view.Economy.TopPolluterEmpireIndex = 0;
            view.Economy.GlobalPollutionParticipants = new List<GlobalPollutionParticipantDto>
            {
                new() { EmpireIndex = 0, PollutionStock = 0f, PollutionNet = 0f, IsTopPolluter = true },
                new() { EmpireIndex = 1, PollutionStock = 0f, PollutionNet = 0f, IsTopPolluter = false }
            };
            view.LateSocietyEconomy = new LateSocietyEconomyTelemetryDto
            {
                ViewerEmpireIndex = 1,
                ClimateAndTimeline = new ClimateAndTimelineDto { IsPollutionDisabled = true }
            };

            string disabledPanel = EnginePanelInspector.InspectPanel(view, "economy", null);
            string[] pollLines = disabledPanel.Split('\n')
                .Where(l => l.Contains("Pollution", StringComparison.OrdinalIgnoreCase))
                .ToArray();
            Assert(pollLines.Length == 1 &&
                   pollLines[0].StartsWith("- **Pollution & Climate**:", StringComparison.Ordinal) &&
                   pollLines[0].Contains("Global=`0/3200` (Pollution Disabled in this match)", StringComparison.Ordinal) &&
                   pollLines[0].Contains("does NOT trigger endgame. WorldNet=0.0/t", StringComparison.Ordinal) &&
                   pollLines[0].Contains("OwnNet=0.0/t", StringComparison.Ordinal) &&
                   !pollLines[0].Contains("no gameplay effect", StringComparison.Ordinal) &&
                   !disabledPanel.Contains("LowThreshold=", StringComparison.Ordinal) &&
                   !disabledPanel.Contains("TopPolluter=", StringComparison.Ordinal) &&
                   !disabledPanel.Contains("*Empire Pollution by City*", StringComparison.Ordinal) &&
                   !disabledPanel.Contains("*Global Polluters", StringComparison.Ordinal) &&
                   !disabledPanel.Contains("*Pollution Mechanics*", StringComparison.Ordinal),
                $"Disabled pollution must collapse into 1 clean line with zero city/polluter/mechanics bloat. Lines={pollLines.Length}:\n{disabledPanel}");

            // Disabled without Global stock/threshold emits concise bold banner.
            view.Economy.GlobalPollutionStock = null;
            view.Economy.GlobalEndGamePollutionThreshold = null;
            string disabledMinimal = EnginePanelInspector.InspectPanel(view, "economy", null);
            Assert(disabledMinimal.Contains("- **Pollution & Climate**: **Pollution Disabled in this match** — does NOT trigger endgame.", StringComparison.Ordinal) &&
                   !disabledMinimal.Contains("*Pollution Mechanics*", StringComparison.Ordinal),
                $"Disabled pollution without global stock/threshold must emit 1 clean bold line:\n{disabledMinimal}");

            // Enabled pollution preserves full Empire, Global, per-city, Global Polluters, and Pollution Mechanics verbatim.
            view.Economy.PollutionEnabled = true;
            view.Economy.EmpirePollutionStock = 900f;
            view.Economy.EmpirePollutionNet = 20f;
            view.Economy.GlobalPollutionStock = 6945f;
            view.Economy.GlobalPollutionNet = 202.7f;
            view.Economy.GlobalEndGamePollutionThreshold = 30000f;
            view.LateSocietyEconomy.ClimateAndTimeline.IsPollutionDisabled = false;
            string enabledPanel = EnginePanelInspector.InspectPanel(view, "economy", null);
            Assert(enabledPanel.Contains("- **Pollution**: Empire=`900` (`+20.0/t`) | Global=`6945/30000` (`+202.7/t`, LowThreshold=`15000`, TopPolluter=`E0 (Swedes)`)", StringComparison.Ordinal) &&
                   enabledPanel.Contains("*Empire Pollution by City*: \"City1\": `+2.0/t`", StringComparison.Ordinal) &&
                   enabledPanel.Contains("*Global Polluters (Native Top-Bar Tooltip)*:", StringComparison.Ordinal) &&
                   !enabledPanel.Contains("*Pollution Mechanics*", StringComparison.Ordinal) &&
                   !enabledPanel.Contains("Pollution Disabled in this match", StringComparison.Ordinal),
                $"Enabled pollution must keep full multi-line telemetry without the removed static Pollution Mechanics essay:\n{enabledPanel}");

            // Patrol #86 parity: per-empire PollutionEnabled=false with active non-zero global/healing pollution (not match-disabled) stays verbatim.
            view.LateSocietyEconomy = null;
            view.Economy.PollutionEnabled = false;
            view.Economy.EmpirePollutionStock = 0f;
            view.Economy.EmpirePollutionNet = -6f;
            view.Economy.GlobalPollutionStock = 9620f;
            view.Economy.GlobalPollutionNet = -2.5f;
            string healingPanel = EnginePanelInspector.InspectPanel(view, "economy", null);
            Assert(healingPanel.Contains("Empire=`0` (`-6.0/t`)", StringComparison.Ordinal) &&
                   !healingPanel.Contains("*Pollution Mechanics*", StringComparison.Ordinal) &&
                   !healingPanel.Contains("Pollution Disabled in this match", StringComparison.Ordinal),
                $"Active non-zero pollution with per-empire PollutionEnabled=false must stay enabled without the removed static Pollution Mechanics essay:\n{healingPanel}");
        });

        runTest("DeepR11D-4: Research 92/92 end-of-tree reports Complete (Science has no further tech sink) and collapses 92 completed tech names by era on default overview", () =>
        {
            var view = MakeFull92ResearchedView();

            string compact = EnginePanelInspector.FormatResearchCompactSummary(view);
            Assert(compact.Contains("All technologies researched (92/92 — end of technology tree; Science has no further tech sink)", StringComparison.Ordinal) &&
                   !compact.Contains("inspect future branches", StringComparison.Ordinal),
                $"FormatResearchCompactSummary at 92/92 must announce end of tree without suggesting future branches:\n{compact}");

            string overview = EnginePanelInspector.InspectPanel(view, "research", null);
            Assert(overview.Contains("- **Active Research Queue**: Complete (all 92 technologies researched — Science has no further tech sink)", StringComparison.Ordinal) &&
                   !overview.Contains("- **Active Research Queue**: EMPTY", StringComparison.Ordinal) &&
                   overview.Contains("All technologies researched (92/92 completed — end of technology tree; Science has no further tech sink)", StringComparison.Ordinal) &&
                   overview.Contains("### Completed Technologies (92)", StringComparison.Ordinal) &&
                   overview.Contains("Completed by Era: Era 1 (12/12), Era 2 (12/12), Era 3 (12/12), Era 4 (16/16), Era 5 (18/18), Era 6 (22/22)", StringComparison.Ordinal) &&
                   overview.Contains("targetId=\"completed\"", StringComparison.Ordinal) &&
                   overview.Contains("targetId=\"Era6\"", StringComparison.Ordinal) &&
                   !overview.Contains("Technology_Era1_01", StringComparison.Ordinal) &&
                   !overview.Contains("Technology_Era6_22", StringComparison.Ordinal) &&
                   overview.Length < 1500,
                $"Default 92/92 research overview must collapse 92 completed tech names and report Complete queue (len={overview.Length}):\n{overview}");

            // Pure forwarding: when QueueObserved==false, never claim queue is Complete (stays unavailable).
            view.Technology.QueueObserved = false;
            string unobservedOverview = EnginePanelInspector.InspectPanel(view, "research", null);
            Assert(unobservedOverview.Contains("- **Active Research Queue** unavailable", StringComparison.Ordinal) &&
                   !unobservedOverview.Contains("- **Active Research Queue**: Complete", StringComparison.Ordinal),
                $"QueueObserved=false must stay unavailable even when all tech nodes are Completed:\n{unobservedOverview}");
        });

        runTest("DeepR11D-5: Research targetId=completed/all/Era6/era:6 expand completed tech names cleanly while partial trees keep EMPTY queue and small completed lists", () =>
        {
            var fullView = MakeFull92ResearchedView();

            string completedView = EnginePanelInspector.InspectPanel(fullView, "research", "completed");
            Assert(completedView.Contains("## Completed Technologies (92/92)", StringComparison.Ordinal) &&
                   completedView.Contains("**Era 1 (12/12)**", StringComparison.Ordinal) &&
                   completedView.Contains("**Era 6 (22/22)**", StringComparison.Ordinal) &&
                   completedView.Contains("Technology_Era1_01", StringComparison.Ordinal) &&
                   completedView.Contains("Technology_Era6_22", StringComparison.Ordinal),
                $"targetId=\"completed\" must expand all 92 completed technologies grouped by era:\n{completedView}");

            string allView = EnginePanelInspector.InspectPanel(fullView, "research", "all");
            Assert(allView.Contains("### Completed Technologies (92)", StringComparison.Ordinal) &&
                   allView.Contains("Technology_Era1_01", StringComparison.Ordinal) &&
                   allView.Contains("Technology_Era6_22", StringComparison.Ordinal) &&
                   !allView.Contains("Completed by Era:", StringComparison.Ordinal),
                $"targetId=\"all\" must expand completed technologies inside the overview panel:\n{allView}");

            string era6Alias = EnginePanelInspector.InspectPanel(fullView, "research", "Era6");
            string era6Colon = EnginePanelInspector.InspectPanel(fullView, "research", "era:6");
            Assert(era6Alias == era6Colon &&
                   era6Alias.Contains("Era status: All technologies researched (22/22 completed).", StringComparison.Ordinal) &&
                   era6Alias.Contains("Technology_Era6_01", StringComparison.Ordinal),
                $"targetId=\"Era6\" must match targetId=\"era:6\" and list Era 6 technologies:\n{era6Alias}");

            // Partial tree: 1 completed + 1 locked + 1 available -> NOT end-of-tree, queue EMPTY, small completed list stays visible.
            var partial = MakeBaseView(empireIndex: 1, turn: 20);
            partial.EraAndCulture.CurrentEraIndex = 1;
            partial.Technology = new TechnologyCompleteState
            {
                CompletedCount = 1,
                AvailableCount = 1,
                QueueObserved = true,
                QueueSource = ResearchVisibility.Department,
                QueueViewerEmpireIndex = 1,
                ResearchStockSource = ResearchVisibility.Department + ".CurrentResourceStock",
                ResearchNet = 30f,
                ResearchNetExact = 30m,
                QueueConstraints = new(),
                AllTechnologies = new List<TechnologyNodeDto>
                {
                    new() { DefinitionName = "Technology_Era1_Calendar", LocalizedName = "Calendar", EraIndex = 1, State = "Completed", IsInQueue = false },
                    new() { DefinitionName = "Technology_Era1_Carpentry", LocalizedName = "Carpentry", EraIndex = 1, State = "Available", IsInQueue = false, Cost = 100f, CostExact = 100m },
                    new() { DefinitionName = "Technology_Era1_Writing", LocalizedName = "Writing", EraIndex = 1, State = "LockedByTechnology", IsInQueue = false, Prerequisites = new() { "Technology_Era1_Carpentry" } }
                }
            };
            string partialOverview = EnginePanelInspector.InspectPanel(partial, "research", null);
            Assert(partialOverview.Contains("- **Active Research Queue**: EMPTY", StringComparison.Ordinal) &&
                   partialOverview.Contains("### Completed Technologies (1)", StringComparison.Ordinal) &&
                   partialOverview.Contains("Technology_Era1_Calendar", StringComparison.Ordinal) &&
                   !partialOverview.Contains("Science has no further tech sink", StringComparison.Ordinal),
                $"Partial tech tree must preserve EMPTY queue and direct listing of <=12 completed techs:\n{partialOverview}");

            // 91/92 with 1 locked tech and 0 available must NOT claim all researched.
            fullView.Technology.AllTechnologies[^1].State = "LockedByTechnology";
            fullView.Technology.CompletedCount = 91;
            string almostDoneCompact = EnginePanelInspector.FormatResearchCompactSummary(fullView);
            string almostDoneOverview = EnginePanelInspector.InspectPanel(fullView, "research", null);
            Assert(almostDoneCompact.Contains("inspect future branches", StringComparison.Ordinal) &&
                   almostDoneOverview.Contains("- **Active Research Queue**: EMPTY", StringComparison.Ordinal) &&
                   !almostDoneOverview.Contains("Science has no further tech sink", StringComparison.Ordinal),
                $"91/92 with 1 locked tech must never claim all technologies researched:\nCompact: {almostDoneCompact}\nOverview: {almostDoneOverview}");
        });

        runTest("DeepR11D-6: Round 11D source hygiene, ComputeSupremacyRequiredCount & ResourceLedger zero-world guards, zero LocalEmpire/EffectMapper, and strict line caps", () =>
        {
            string root = FindRepoRoot();
            string ReadCode(string relPath) => StripCSharpComments(File.ReadAllText(Path.Combine(root, relPath.Replace('/', Path.DirectorySeparatorChar))));

            string tooltipCode = ReadCode("src/HumankindLLMBridge/SandboxTooltipEvaluators.cs");
            Assert(tooltipCode.Contains("dto.WorldTotalDepositsCount<=0", StringComparison.Ordinal) &&
                   !tooltipCode.Contains("decimal.Ceiling(", StringComparison.Ordinal) &&
                   tooltipCode.Contains("if (string.IsNullOrWhiteSpace(dto.WondrousDefinitionName)) return;", StringComparison.Ordinal) &&
                   !tooltipCode.Contains("LocalEmpire", StringComparison.Ordinal) &&
                   !tooltipCode.Contains("EffectMapper", StringComparison.Ordinal),
                "SandboxTooltipEvaluators.cs must guard worldTotalDeposits.Value <= 0, avoid inferred thresholds & WondrousDefinitionName guard, and contain zero LocalEmpire/EffectMapper.");

            string ledgerCode = ReadCode("src/PlayerScope/PlayerRules/ResourceLedger.cs");
            Assert(ledgerCode.Contains("world<=0", StringComparison.Ordinal) &&
                   !ledgerCode.Contains("LocalEmpire", StringComparison.Ordinal) &&
                   !ledgerCode.Contains("EffectMapper", StringComparison.Ordinal),
                "ResourceLedger.cs must guard world<=0 in Required() and contain zero LocalEmpire/EffectMapper.");

            (string RelPath, int Cap)[] owned =
            {
                ("src/HumankindLLMBridge/SandboxTooltipEvaluators.cs", 980),
                ("src/PlayerScope/PlayerRules/ResourceLedger.cs", 200),
                ("src/HumankindArena.CliHost/Panels/EconomyAndTradePanels.cs", 980),
                ("src/HumankindArena.CliHost/Panels/ProgressionAndSocietyPanels.cs", 980),
                ("src/HumankindArena.CliHost/Panels/ResearchTreePanel.cs", 980),
                ("src/HumankindArena.Orchestrator/Tests/DeepRound11DLuxurySupremacyPollutionAndResearch92Tests.cs", 980)
            };
            foreach (var (relPath, cap) in owned)
            {
                string full = Path.Combine(root, relPath.Replace('/', Path.DirectorySeparatorChar));
                Assert(File.Exists(full), $"Missing Round 11D owned file: {relPath}");
                int lines = File.ReadAllLines(full).Length;
                Assert(lines > 0 && lines <= cap, $"{relPath} has {lines} lines (cap {cap}).");
                if (!relPath.EndsWith("Tests.cs", StringComparison.Ordinal))
                {
                    string code = ReadCode(relPath);
                    Assert(!code.Contains("LocalEmpire", StringComparison.Ordinal) &&
                           !code.Contains("EffectMapper", StringComparison.Ordinal),
                        $"{relPath} executable code must contain ZERO LocalEmpire or EffectMapper references.");
                }
            }
        });
    }

    private static EmpireCompleteHumanView MakeFull92ResearchedView()
    {
        var view = MakeBaseView(empireIndex: 1, turn: 356);
        view.EraAndCulture.CurrentEraIndex = 6;
        int[] countsPerEra = { 12, 12, 12, 16, 18, 22 }; // sum = 92
        var techs = new List<TechnologyNodeDto>(92);
        for (int eraIdx = 1; eraIdx <= countsPerEra.Length; eraIdx++)
        {
            for (int n = 1; n <= countsPerEra[eraIdx - 1]; n++)
            {
                techs.Add(new TechnologyNodeDto
                {
                    DefinitionName = $"Technology_Era{eraIdx}_{n:D2}",
                    LocalizedName = $"Era{eraIdx} Tech {n:D2}",
                    EraIndex = eraIdx,
                    State = "Completed",
                    IsInQueue = false,
                    Cost = eraIdx * 1000f,
                    CostExact = eraIdx * 1000m,
                    InvestedScience = eraIdx * 1000f,
                    InvestedScienceExact = eraIdx * 1000m
                });
            }
        }
        view.Technology = new TechnologyCompleteState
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
            AllTechnologies = techs
        };
        return view;
    }

    private static EmpireCompleteHumanView MakeBaseView(int empireIndex = 1, int turn = 356) => new()
    {
        Meta = new TurnMetaAndVictoryState
        {
            Turn = turn,
            GameId = "t356-r11d",
            LoadId = "load-r11d",
            BridgeVersion = "0.6.17",
            WorldWidth = 76,
            WorldHeight = 43,
            WorldWrap = true,
            EmpireIndex = empireIndex,
            NumberOfMajorEmpires = 4,
            EmpireName = "Venetians",
            IsAlive = true,
            FameLeaderboardEnabled = true,
            KnownFameStandings = new List<FameStandingDto>
            {
                new() { EmpireIndex = 0, IsSelf = false, IsAlive = true },
                new() { EmpireIndex = empireIndex, IsSelf = true, IsAlive = true },
                new() { EmpireIndex = 2, IsSelf = false, IsAlive = true },
                new() { EmpireIndex = 3, IsSelf = false, IsAlive = true }
            }
        },
        Map = new() { HexTilesIncluded = true },
        EraAndCulture = new EraAndCultureState
        {
            CurrentEraIndex = 5,
            CurrentFactionName = "Civilization_Era4_Venetians",
            CurrentFactionLocalizedName = "Venetians"
        },
        Economy = new EconomyAndResourcesState
        {
            MoneyStock = 5000f,
            MoneyStockExact = 5000m,
            MoneyNet = 100f,
            MoneyNetExact = 100m,
            InfluenceStock = 500f,
            InfluenceStockExact = 500m,
            InfluenceNet = 50f,
            ResearchNet = 400f,
            CityCap = 10,
            CityCountingTowardCap = 2
        }
    };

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
                Directory.Exists(Path.Combine(dir.FullName, "src")) &&
                Directory.Exists(Path.Combine(dir.FullName, "manuals")))
            {
                return dir.FullName;
            }
        }
        throw new DirectoryNotFoundException("Run unit-test from a build inside its source checkout.");
    }

    private static string StripCSharpComments(string source)
    {
        var sb = new StringBuilder(source.Length);
        int i = 0;
        while (i < source.Length)
        {
            char c = source[i];
            if (c == '@' && i + 1 < source.Length && source[i + 1] == '"')
            {
                sb.Append(c).Append('"');
                i += 2;
                while (i < source.Length)
                {
                    sb.Append(source[i]);
                    if (source[i] == '"')
                    {
                        if (i + 1 < source.Length && source[i + 1] == '"')
                        {
                            sb.Append('"');
                            i += 2;
                            continue;
                        }
                        i++;
                        break;
                    }
                    i++;
                }
                continue;
            }
            if (c == '"' || c == '\'')
            {
                char quote = c;
                sb.Append(c);
                i++;
                while (i < source.Length)
                {
                    sb.Append(source[i]);
                    if (source[i] == '\\' && i + 1 < source.Length)
                    {
                        sb.Append(source[i + 1]);
                        i += 2;
                        continue;
                    }
                    if (source[i] == quote)
                    {
                        i++;
                        break;
                    }
                    i++;
                }
                continue;
            }
            if (c == '/' && i + 1 < source.Length && source[i + 1] == '/')
            {
                i += 2;
                while (i < source.Length && source[i] != '\n') i++;
                continue;
            }
            if (c == '/' && i + 1 < source.Length && source[i + 1] == '*')
            {
                i += 2;
                while (i + 1 < source.Length && !(source[i] == '*' && source[i + 1] == '/')) i++;
                i = Math.Min(source.Length, i + 2);
                continue;
            }
            sb.Append(c);
            i++;
        }
        return sb.ToString();
    }
}
