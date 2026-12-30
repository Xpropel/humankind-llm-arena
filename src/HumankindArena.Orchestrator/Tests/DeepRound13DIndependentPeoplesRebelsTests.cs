using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator;

public static class DeepRound13DIndependentPeoplesRebelsTests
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

    private static EmpireCompleteHumanView BuildBaseView(int seat = 0, int turn = 356) =>
        new()
        {
            Meta = new TurnMetaAndVictoryState
            {
                BridgeVersion = "0.6.17",
                GameId = "game-r13d",
                LoadId = "load-r13d",
                SandboxFrame = 4560,
                Turn = turn,
                WorldWidth = 50,
                WorldHeight = 40,
                WorldWrap = true,
                EmpireIndex = seat,
                EmpireName = "Turks",
                NumberOfMajorEmpires = 4,
                IsAlive = true,
                KnownFameStandings = new List<FameStandingDto>
                {
                    new() { EmpireIndex = 0, EmpireName = "Turks", IsSelf = seat == 0, IsAlive = true },
                    new() { EmpireIndex = 1, EmpireName = "Indians", IsSelf = seat == 1, IsAlive = true },
                    new() { EmpireIndex = 2, EmpireName = "Brazilians", IsSelf = seat == 2, IsAlive = true },
                    new() { EmpireIndex = 3, EmpireName = "Japanese", IsSelf = seat == 3, IsAlive = true }
                }
            },
            EraAndCulture = new EraAndCultureState
            {
                CurrentEraIndex = 6,
                CurrentFactionName = "Civilization_Era6_Turks",
                CurrentFactionLocalizedName = "Turks"
            },
            Economy = new EconomyAndResourcesState
            {
                InfluenceStock = 8500f,
                InfluenceStockExact = 8500m
            },
            Diplomacy = new DiplomacyCompleteState
            {
                GrievanceViewerEmpireIndex = seat,
                ExpansionActive = false
            }
        };

    private static MinorFactionRelationDto BuildT356CitylessRebel() =>
        new()
        {
            MinorEmpireIndex = 7,
            Name = " Rebels from the Brazilians ",
            Status = "Young",
            EraIndex = 6,
            IsPeaceful = false,
            HomeStatus = "POI",
            CanAttackViewer = true,
            RemainingLifeTurns = 0f,
            RemainingLifeTurnsExact = 0m,
            DeclineThresholdTurns = 10,
            MyPatronageStock = 0f,
            MyPatronageStockExact = 0m,
            MyPatronageNet = 0f,
            MyPatronageNetExact = 0m,
            MyPatronageShare = 0f,
            MyPatronageShareExact = 0m,
            TotalPatronage = 0f,
            TotalPatronageExact = 0m,
            CurrentPermission = "None",
            PatronizeFailures = "NoCity",
            MoneyInvestmentLevel = 0,
            InfluenceInvestmentLevel = 0,
            PatronageLevelApplied = 0,
            PatronageLevelForScore = 0,
            EnactedTreatiesKnown = true,
            EnactedTreatiesCount = 0,
            EnactedTreaties = new List<string>(),
            TerritoryIndices = new List<int>(),
            PatronageGroups = new List<MinorPatronageGroupDto>
            {
                new() { Level = 0, RequiredStock = 0, RequiredShareExact = 0m, Treaties = new List<string> { "OpenContact" } },
                new() { Level = 1, RequiredStock = 45, RequiredShareExact = 0.25m, Treaties = new List<string> { "TradingCharter", "MercenaryCharter" } },
                new() { Level = 2, RequiredStock = 90, RequiredShareExact = 0.35m, Treaties = new List<string> { "ProfitSharing" } },
                new() { Level = 3, RequiredStock = 180, RequiredShareExact = 0.50m, Treaties = new List<string> { "Puppet", "Assimilate" } }
            },
            InvestmentTiers = new List<MinorInvestmentTierDto>
            {
                new() { Currency = "Money", Tier = "Low", Cost = 18f, CostExact = 18m, PatronageGain = 1f, PatronageGainExact = 1m },
                new() { Currency = "Money", Tier = "Medium", Cost = 36f, CostExact = 36m, PatronageGain = 2f, PatronageGainExact = 2m },
                new() { Currency = "Money", Tier = "High", Cost = 72f, CostExact = 72m, PatronageGain = 4f, PatronageGainExact = 4m },
                new() { Currency = "Influence", Tier = "Low", Cost = 12f, CostExact = 12m, PatronageGain = 1f, PatronageGainExact = 1m }
            },
            EnactTreatyFailures = new List<string>
            {
                "OpenContact=NoCity", "TradingCharter=NoCity", "MercenaryCharter=NoCity",
                "ScienceCollaboration=NoCity", "ProfitSharing=NoCity", "PrivilegedContract=NoCity",
                "CulturalExchange=NoCity", "Puppet=NoCity", "Assimilate=NoCity"
            },
            EnactTreatyCosts = new List<float?> { 100f, 200f, 200f, 200f, 400f, 400f, 400f, 800f, 800f },
            KnownPatronLeaderboard = new List<MinorPatronRankDto>
            {
                new() { Rank = 1, EmpireIndex = 0, IsViewer = true, PatronageStockExact = 0m, PatronageNetExact = 0m, PatronageLevelApplied = 0 }
            }
        };

    private static MinorFactionRelationDto BuildT147SettledMinor() =>
        new()
        {
            MinorEmpireIndex = 5,
            Name = "Minoans",
            Status = "Zenith",
            EraIndex = 3,
            IsPeaceful = true,
            HomeStatus = "City",
            CanAttackViewer = false,
            RemainingLifeTurns = 28f,
            RemainingLifeTurnsExact = 28m,
            DeclineThresholdTurns = 10,
            MyPatronageStock = 204f,
            MyPatronageStockExact = 204m,
            MyPatronageNet = 4f,
            MyPatronageNetExact = 4m,
            MyPatronageShare = 0.131f,
            MyPatronageShareExact = 0.131m,
            TotalPatronage = 1554f,
            TotalPatronageExact = 1554m,
            CurrentPermission = "AllowInvestment, TradeResources",
            PatronizeFailures = "None",
            MoneyInvestmentLevel = 1,
            InfluenceInvestmentLevel = 0,
            MoneyInvestmentTurnBegin = 120,
            PatronageLevelApplied = 1,
            PatronageLevelForScore = 1,
            SameReligion = true,
            InInfluenceZone = true,
            EnactedTreatiesKnown = true,
            EnactedTreatiesCount = 2,
            EnactedTreaties = new List<string> { "OpenContact", "TradingCharter" },
            TerritoryIndices = new List<int> { 12 },
            PatronageGroups = new List<MinorPatronageGroupDto>
            {
                new() { Level = 0, RequiredStock = 0, RequiredShareExact = 0m, Treaties = new List<string> { "OpenContact" } },
                new() { Level = 1, RequiredStock = 45, RequiredShareExact = 0.25m, Treaties = new List<string> { "TradingCharter", "MercenaryCharter" } }
            },
            InvestmentTiers = new List<MinorInvestmentTierDto>
            {
                new() { Currency = "Money", Tier = "Low", Cost = 18f, CostExact = 18m, PatronageGain = 1f, PatronageGainExact = 1m },
                new() { Currency = "Influence", Tier = "Low", Cost = 12f, CostExact = 12m, PatronageGain = 1f, PatronageGainExact = 1m }
            },
            EnactTreatyFailures = new List<string>
            {
                "OpenContact=None",
                "TradingCharter=None",
                "Assimilate=MinorPatronizationNotHighEnough"
            },
            EnactTreatyCosts = new List<float?> { 0f, 120f, 960f },
            EnactTreatyCostsExact = new List<decimal?> { 0m, 120m, 960m },
            KnownPatronLeaderboard = new List<MinorPatronRankDto>
            {
                new() { Rank = 1, EmpireIndex = 2, IsViewer = false, PatronageStockExact = 204m, PatronageNetExact = 4m, PatronageLevelApplied = 1 },
                new() { Rank = 2, EmpireIndex = 0, IsViewer = true, PatronageStockExact = 204m, PatronageNetExact = 4m, PatronageLevelApplied = 1 },
                new() { Rank = 3, EmpireIndex = 3, IsViewer = false, PatronageStockExact = 404m, PatronageNetExact = 4m, PatronageLevelApplied = 1 },
                new() { Rank = 4, EmpireIndex = 1, IsViewer = false, PatronageStockExact = 542m, PatronageNetExact = 8m, PatronageLevelApplied = 2 }
            },
            ActiveTreatyYields = new MinorActiveTreatyYieldsDto
            {
                MoneyGainForMajorExact = 8m,
                TradingPatronageBonusExact = 2m
            }
        };

    public static void Run(Action<string, Action> runTest)
    {
        runTest("DeepR13D-1: Live T356 cityless rebel minorId=7 trims name, replaces Young/RemainingLife=0, collapses patronage detail while keeping uniform NoCity treaties, and suppresses phantom #1:YOU row", () =>
        {
            var view = BuildBaseView(seat: 0, turn: 356);
            var rebel = BuildT356CitylessRebel();
            view.Diplomacy.KnownMinorFactions.Add(rebel);

            Assert(EnginePanelInspector.IsCitylessRebelMinor(rebel),
                "T356 minorId=7 (NoCity, POI, Terrs=[]) must be classified as a cityless rebel.");
            Assert(EnginePanelInspector.FormatMinorNameTrimmed(rebel) == "Rebels from the Brazilians",
                $"Minor rebel name must be trimmed cleanly; got '{EnginePanelInspector.FormatMinorNameTrimmed(rebel)}'.");

            string statusDisplay = EnginePanelInspector.FormatMinorStatusDisplay(rebel, includeEra: true);
            Assert(statusDisplay.Contains("Status=`Cityless Rebel (NoCity / HomeStatus=POI — no city lifecycle or decay timer)`", StringComparison.Ordinal) &&
                   !statusDisplay.Contains("Young", StringComparison.Ordinal) &&
                   !statusDisplay.Contains("RemainingLife", StringComparison.Ordinal),
                $"Cityless rebel status must replace Young/RemainingLife=0 cleanly:\n{statusDisplay}");

            string detail = EnginePanelInspector.FormatMinorPatronagePanelDetail(rebel, 8500f, 8500m);
            const string expectedDetail =
                "- **Patronage & Treaties**: Unavailable (`PatronizeFailures=NoCity`; cityless rebel/roaming band — combat-only) | EnactTreaties=[All 9 treaties blocked: flags=`NoCity`]";
            Assert(detail == expectedDetail,
                $"Cityless rebel patronage detail mismatch.\nExpected: {expectedDetail}\nActual:   {detail}");
            Assert(!detail.Contains("Money/Low", StringComparison.Ordinal) &&
                   !detail.Contains("L0 (base)", StringComparison.Ordinal) &&
                   !detail.Contains("L3 (", StringComparison.Ordinal) &&
                   !detail.Contains("MoneyInvestLevel", StringComparison.Ordinal) &&
                   !detail.Contains("Decline lifetime condition", StringComparison.Ordinal) &&
                   !detail.Contains("YourInfluenceStock", StringComparison.Ordinal) &&
                   !detail.Contains("#1:YOU(Stock=0,Net=0/t,L0)", StringComparison.Ordinal) &&
                   !detail.Contains("KnownPatrons=", StringComparison.Ordinal),
                $"Cityless rebel patronage detail must suppress unusable patronage tier/level/pool noise:\n{detail}");

            string minorsPanel = EnginePanelInspector.FormatMinorsOnlyPanel(view);
            Assert(minorsPanel.Contains("- **`minorId=7` Rebels from the Brazilians**", StringComparison.Ordinal) &&
                   !minorsPanel.Contains("`minorId=7`  Rebels", StringComparison.Ordinal) &&
                   !minorsPanel.Contains("Brazilians **", StringComparison.Ordinal) &&
                   minorsPanel.Contains("Status=`Cityless Rebel (NoCity / HomeStatus=POI — no city lifecycle or decay timer)`", StringComparison.Ordinal) &&
                   minorsPanel.Contains(expectedDetail, StringComparison.Ordinal) &&
                   !minorsPanel.Contains("Status=`Young`", StringComparison.Ordinal) &&
                   !minorsPanel.Contains("RemainingLife=`0`", StringComparison.Ordinal) &&
                   !minorsPanel.Contains("Money/Low", StringComparison.Ordinal) &&
                   !minorsPanel.Contains("#1:YOU(Stock=0,Net=0/t,L0)", StringComparison.Ordinal) &&
                   !minorsPanel.Contains("Independent Peoples Lifecycle", StringComparison.Ordinal),
                $"FormatMinorsOnlyPanel on cityless rebel-only view must be clean and concise:\n{minorsPanel}");

            // Guard checks: minors with territories, active treaties, camp requests, or FoW NotVisible are NOT cityless rebels.
            var withTerr = BuildT356CitylessRebel();
            withTerr.TerritoryIndices.Add(14);
            var withTreaty = BuildT356CitylessRebel();
            withTreaty.EnactedTreaties.Add("OpenContact");
            var withCampAsk = BuildT356CitylessRebel();
            withCampAsk.CampRequests.Add(new CampRequestDto { MinorEmpireIndex = 7, ArmyGuid = 900UL });
            var foggedMinor = new MinorFactionRelationDto { MinorEmpireIndex = 8, Name = "Nok", PatronizeFailures = "NotVisible", HomeStatus = "City" };
            Assert(!EnginePanelInspector.IsCitylessRebelMinor(withTerr) &&
                   !EnginePanelInspector.IsCitylessRebelMinor(withTreaty) &&
                   !EnginePanelInspector.IsCitylessRebelMinor(withCampAsk) &&
                   !EnginePanelInspector.IsCitylessRebelMinor(foggedMinor),
                "Minors with territories, enacted treaties, camp requests, or non-NoCity FoW blockers must not be classified as cityless rebels.");
        });

        runTest("DeepR13D-2: Real settled minor factions (T147 style with city, patronage pool > 0, treaties, descending KnownPatrons) remain 100% verbatim", () =>
        {
            var view = BuildBaseView(seat: 0, turn: 147);
            var settled = BuildT147SettledMinor();
            view.Diplomacy.KnownMinorFactions.Add(settled);

            Assert(!EnginePanelInspector.IsCitylessRebelMinor(settled),
                "Settled city-owning minor must not be classified as a cityless rebel.");

            string detail = EnginePanelInspector.FormatMinorPatronagePanelDetail(settled, 500f, 500m);
            Assert(detail.Contains("TotalPatronagePool=`1554`", StringComparison.Ordinal) &&
                   detail.Contains("MoneyInvestLevel=`1` (since T120)", StringComparison.Ordinal) &&
                   detail.Contains("PatronageLevelApplied=`1`", StringComparison.Ordinal) &&
                   detail.Contains("Decline lifetime condition: RemainingLife < 10t at Zenith", StringComparison.Ordinal) &&
                   detail.Contains("L0 (base) [OpenContact]", StringComparison.Ordinal) &&
                   detail.Contains("L1 (MyPatronageStock>=45 & Share>=25%) [TradingCharter, MercenaryCharter]", StringComparison.Ordinal) &&
                   detail.Contains("Money/Low 18 => 1", StringComparison.Ordinal) &&
                   detail.Contains("YourInfluenceStock=`500.0` Inf", StringComparison.Ordinal) &&
                   detail.Contains("OpenContact(cost=`0` Inf, ACTIVE)", StringComparison.Ordinal) &&
                   detail.Contains("Assimilate(cost=`960` Inf, flags=`MinorPatronizationNotHighEnough`)", StringComparison.Ordinal) &&
                   detail.Contains("HomeStatus=`City`", StringComparison.Ordinal) &&
                   detail.Contains("KnownPatrons=[#1:E1(Stock=542), #2:E3(Stock=404), #3:YOU(Stock=204,Net=+4/t,L1), #4:E2(Stock=204)]", StringComparison.Ordinal) &&
                   !detail.Contains("E1(Stock=542,Net=", StringComparison.Ordinal) &&
                   detail.Contains("ActiveTreatyYields=[Money=+8, TradePatronageBonus=+2]", StringComparison.Ordinal) &&
                   !detail.Contains("Cityless Rebel", StringComparison.Ordinal) &&
                   !detail.Contains("combat-only", StringComparison.Ordinal),
                $"Settled minor patronage detail must preserve all live pool/tier/treaty/leaderboard data verbatim:\n{detail}");

            string minorsPanel = EnginePanelInspector.FormatMinorsOnlyPanel(view);
            Assert(minorsPanel.Contains("Independent Peoples Lifecycle", StringComparison.Ordinal) &&
                   minorsPanel.Contains("- **`minorId=5` Minoans**", StringComparison.Ordinal) &&
                   minorsPanel.Contains("Status=`Zenith`, Era=`3`, RemainingLife=`28` turns, Terrs=[12]", StringComparison.Ordinal) &&
                   minorsPanel.Contains("AllEmpiresPool=`1554`", StringComparison.Ordinal),
                $"FormatMinorsOnlyPanel must preserve settled minor lifecycle rule and full telemetry verbatim:\n{minorsPanel}");
        });

        runTest("DeepR13D-3: Empty-pool settled minor suppresses phantom #1:YOU(Stock=0,Net=0/t,L0) and preserves viewer row whenever TotalPatronage > 0 or viewer has active investment/net", () =>
        {
            var settledEmpty = new MinorFactionRelationDto
            {
                MinorEmpireIndex = 9,
                Name = "Olmecs",
                Status = "Young",
                EraIndex = 2,
                IsPeaceful = true,
                HomeStatus = "City",
                TerritoryIndices = new List<int> { 21 },
                PatronizeFailures = "NotInContactWithMinor",
                CurrentPermission = "None",
                TotalPatronage = 0f,
                TotalPatronageExact = 0m,
                MoneyInvestmentLevel = 0,
                InfluenceInvestmentLevel = 0,
                KnownPatronLeaderboard = new List<MinorPatronRankDto>
                {
                    new() { Rank = 1, EmpireIndex = 0, IsViewer = true, PatronageStockExact = 0m, PatronageNetExact = 0m, PatronageLevelApplied = 0 }
                }
            };

            string emptyPart = EnginePanelInspector.FormatKnownPatronsPart(settledEmpty) ?? string.Empty;
            string emptyDetail = EnginePanelInspector.FormatMinorPatronagePanelDetail(settledEmpty, 300f, 300m);
            Assert(emptyPart == "KnownPatrons=none (AllEmpiresPool=0)" &&
                   emptyDetail.Contains("KnownPatrons=none (AllEmpiresPool=0)", StringComparison.Ordinal) &&
                   !emptyDetail.Contains("#1:YOU(Stock=0,Net=0/t,L0)", StringComparison.Ordinal),
                $"Empty-pool settled minor must suppress phantom #1:YOU zero row:\n{emptyDetail}");

            // Unobserved pool (null) with all-zero rows must not fabricate AllEmpiresPool=0.
            settledEmpty.TotalPatronage = null;
            settledEmpty.TotalPatronageExact = null;
            Assert(EnginePanelInspector.FormatKnownPatronsPart(settledEmpty) == "KnownPatrons=none",
                "Unobserved null pool with all-zero rows must report KnownPatrons=none without fabricating AllEmpiresPool=0.");

            // Viewer with positive net on a 0-stock pool keeps viewer row!
            settledEmpty.TotalPatronageExact = 0m;
            settledEmpty.KnownPatronLeaderboard[0].PatronageNetExact = 4m;
            string activeNetPart = EnginePanelInspector.FormatKnownPatronsPart(settledEmpty) ?? string.Empty;
            Assert(activeNetPart == "KnownPatrons=[#1:YOU(Stock=0,Net=+4/t,L0)]",
                $"Viewer with positive Net must remain visible in KnownPatrons: '{activeNetPart}'");

            // Non-zero total pool (e.g. another empire investing) preserves viewer row even when viewer stock/net is 0.
            settledEmpty.KnownPatronLeaderboard[0].PatronageNetExact = 0m;
            settledEmpty.TotalPatronageExact = 120m;
            string nonZeroPoolPart = EnginePanelInspector.FormatKnownPatronsPart(settledEmpty) ?? string.Empty;
            Assert(nonZeroPoolPart == "KnownPatrons=[#1:YOU(Stock=0,Net=0/t,L0)]",
                $"Non-zero TotalPatronage pool must keep viewer leaderboard row: '{nonZeroPoolPart}'");
        });

        runTest("DeepR13D-4: MilitaryAndDiplomacyPromptSection formats cityless rebels cleanly and suppresses dead Leverage tags/tool hints when ExpansionActive == false", () =>
        {
            var view = BuildBaseView(seat: 0, turn: 356);
            view.Diplomacy.ExpansionActive = false;
            var majorRel = new MajorDiplomaticRelationDto
            {
                OtherEmpireIndex = 2,
                OtherEmpireName = "Brazilians",
                OtherFactionName = "Civilization_Era6_Brazilians",
                OtherEraIndex = 6,
                OtherIsAlive = true,
                IsFullyKnown = true,
                DiplomaticState = "Peace",
                IsAtWar = false,
                MyWarSupport = 45f,
                TheirWarSupport = 40f,
                MyLeverageStock = 0f,
                MyLeverageStockExact = 0m,
                ActiveAgreements = "FreeTrade",
                InstantMoraleGainByLeverageActionReduceWar = -10f,
                RenounceGrievanceLeveragePoint = 5f,
                RenounceGrievanceLeveragePointExact = 5m,
                LeverageActions = new List<LeverageActionDto>
                {
                    new() { Name = "LeverageReduceWarScore", FailureFlags = "None", IsAvailable = true, LeveragePointCost = 5f, Value = -10f }
                },
                BribeCosts = new List<BribeCostDto>
                {
                    new() { Index = 0, Name = "EndWar", Cost = 500f, CostExact = 500m }
                }
            };
            view.Diplomacy.MajorRelations.Add(majorRel);
            view.Diplomacy.KnownMinorFactions.Add(BuildT356CitylessRebel());
            view.Diplomacy.KnownMinorFactions.Add(BuildT147SettledMinor());

            static string ExtractL29(string prompt)
            {
                int start = prompt.IndexOf("## [L2.9]", StringComparison.Ordinal);
                Assert(start >= 0, $"Prompt missing ## [L2.9] section:\n{prompt}");
                int end = prompt.IndexOf("<!-- LAYER 3", start, StringComparison.Ordinal);
                if (end < 0) end = prompt.IndexOf("---", start, StringComparison.Ordinal);
                return end > start ? prompt[start..end] : prompt[start..];
            }

            var manuals = new ManualRepository();
            string l29NoExp = ExtractL29(TurnPromptAssembler.Assemble(view, manuals).PromptMarkdown);

            // (a) Cityless rebel prompt line is trimmed & rebel-safe; settled minor stays full.
            Assert(l29NoExp.Contains("`minorId=7` **Rebels from the Brazilians**", StringComparison.Ordinal) &&
                   l29NoExp.Contains("Status=`Cityless Rebel (NoCity / HomeStatus=POI — no city lifecycle or decay timer)`", StringComparison.Ordinal) &&
                   l29NoExp.Contains("PatronizeFlags=`NoCity`", StringComparison.Ordinal) &&
                   !l29NoExp.Contains("Status=`Young`", StringComparison.Ordinal) &&
                   !l29NoExp.Contains("RemainingLife=`0`t", StringComparison.Ordinal) &&
                   !l29NoExp.Contains("TreatyBlocked=[OpenContact=`NoCity`", StringComparison.Ordinal) &&
                   l29NoExp.Contains("`minorId=5` **Minoans**", StringComparison.Ordinal) &&
                   l29NoExp.Contains("Status=`Zenith`, RemainingLife=`28`t", StringComparison.Ordinal) &&
                   l29NoExp.Contains("AllEmpiresPool=`1554`", StringComparison.Ordinal),
                $"L2.9 minor rendering mismatch for rebel vs settled minor:\n{l29NoExp}");

            // (b) ExpansionActive == false suppresses dead Leverage tag & consulate_action(op="leverage"), while preserving Bribes.
            Assert(!l29NoExp.Contains("Leverage=`", StringComparison.Ordinal) &&
                   !l29NoExp.Contains("consulate_action(op=\"leverage\")", StringComparison.Ordinal) &&
                   !l29NoExp.Contains("LeverageActions=", StringComparison.Ordinal) &&
                   !l29NoExp.Contains("RenounceGrievanceLP=", StringComparison.Ordinal) &&
                   !l29NoExp.Contains("ReduceWarMorale=", StringComparison.Ordinal) &&
                   l29NoExp.Contains("**Embassy Bribe / Grievance Options**", StringComparison.Ordinal) &&
                   l29NoExp.Contains("Bribes=[EndWar=500 Money]", StringComparison.Ordinal),
                $"L2.9 with ExpansionActive=false must suppress dead Leverage tags/hints while keeping base Bribes:\n{l29NoExp}");

            // (c) With ExpansionActive == false and no base Bribes/GrievanceOps, the entire Embassy Options line is omitted.
            majorRel.BribeCosts.Clear();
            string l29NoExpNoBribe = ExtractL29(TurnPromptAssembler.Assemble(view, manuals).PromptMarkdown);
            Assert(!l29NoExpNoBribe.Contains("Embassy Bribe", StringComparison.Ordinal) &&
                   !l29NoExpNoBribe.Contains("Embassy Leverage", StringComparison.Ordinal),
                $"L2.9 with ExpansionActive=false and only dead Leverage fields must omit Embassy Options entirely:\n{l29NoExpNoBribe}");

            // (d) Flipping ExpansionActive == true restores Leverage tag & Embassy Leverage prompt line verbatim.
            view.Diplomacy.ExpansionActive = true;
            string l29WithExp = ExtractL29(TurnPromptAssembler.Assemble(view, manuals).PromptMarkdown);
            Assert(l29WithExp.Contains(", Leverage=`0`", StringComparison.Ordinal) &&
                   l29WithExp.Contains("**Embassy Leverage / Bribe / Grievance Options** (`consulate_action(op=\"leverage\")`", StringComparison.Ordinal),
                $"L2.9 with ExpansionActive=true must keep Leverage tag and Embassy Leverage options:\n{l29WithExp}");
        });

        runTest("DeepR13D-5: Bridge DiplomacyAndMinorExtractor.Minors.cs enforces zero LocalEmpire/EffectMapper, trims mDto.Name, and skips phantom zero-pool/NoCity viewer patron rows (net472-safe)", () =>
        {
            string root = FindRepoRoot();
            string minorsPath = Path.Combine(root, "src", "HumankindLLMBridge", "Extractors", "DiplomacyAndMinorExtractor.Minors.cs");
            Assert(File.Exists(minorsPath), $"Bridge extractor missing: {minorsPath}");
            string src = File.ReadAllText(minorsPath);

            Assert(!src.Contains("LocalEmpire", StringComparison.OrdinalIgnoreCase) &&
                   !src.Contains("EffectMapper", StringComparison.OrdinalIgnoreCase),
                "DiplomacyAndMinorExtractor.Minors.cs must contain zero LocalEmpire or EffectMapper references.");
            Assert(src.Contains("mDto.Name = mDto.Name.Trim();", StringComparison.Ordinal),
                "DiplomacyAndMinorExtractor.Minors.cs must trim whitespace on mDto.Name.");
            Assert(src.Contains("IndexOf(\"NoCity\", StringComparison.OrdinalIgnoreCase)", StringComparison.Ordinal) &&
                   src.Contains("viewerTotalPool.HasValue && viewerTotalPool.Value <= 0m", StringComparison.Ordinal) &&
                   src.Contains("if (viewerInactiveZero && (noCity || zeroPool))", StringComparison.Ordinal),
                "DiplomacyAndMinorExtractor.Minors.cs must suppress zero-stock/zero-net/inactive viewer patron rows when noCity || zeroPool while keeping viewer rows when pool > 0 or active investment.");
            Assert(!src.Contains(".Contains(\"NoCity\", StringComparison", StringComparison.Ordinal),
                "DiplomacyAndMinorExtractor.Minors.cs targets net472 and must use IndexOf(..., StringComparison.OrdinalIgnoreCase), not string.Contains(string, StringComparison).");
        });

        runTest("DeepR13D-6: Strict line caps and source hygiene across all Round 13D owned files (MilitaryAndDiplomacyPanels.Minor.cs <= 975, all others <= 980, zero LocalEmpire/EffectMapper)", () =>
        {
            string root = FindRepoRoot();
            var ownedLimits = new (string RelPath, int MaxLines, bool CheckSourceHygiene)[]
            {
                ("src/HumankindLLMBridge/Extractors/DiplomacyAndMinorExtractor.Minors.cs", 980, true),
                ("src/HumankindArena.CliHost/Panels/DiplomacyPanel.Compact.cs", 980, true),
                ("src/HumankindArena.CliHost/Panels/MilitaryAndDiplomacyPanels.Minor.cs", 975, true),
                ("src/HumankindArena.CliHost/Prompts/Sections/MilitaryAndDiplomacyPromptSection.cs", 980, true),
                ("src/HumankindArena.Orchestrator/Tests/DeepRound05CCompactionMinorsReligionTests.cs", 980, false),
                ("src/HumankindArena.Orchestrator/Tests/DeepRound13DIndependentPeoplesRebelsTests.cs", 980, false)
            };

            foreach (var (relPath, maxLines, checkHygiene) in ownedLimits)
            {
                string fullPath = Path.Combine(root, relPath.Replace('/', Path.DirectorySeparatorChar));
                Assert(File.Exists(fullPath), $"Round 13D owned file missing: {relPath}");
                string[] lines = File.ReadAllLines(fullPath);
                Assert(lines.Length > 0 && lines.Length <= maxLines,
                    $"Round 13D owned file {relPath} has {lines.Length} lines (strict limit <= {maxLines}).");
                if (checkHygiene)
                {
                    string raw = string.Join("\n", lines);
                    Assert(!raw.Contains("LocalEmpire", StringComparison.OrdinalIgnoreCase) &&
                           !raw.Contains("EffectMapper", StringComparison.OrdinalIgnoreCase),
                        $"Round 13D production file {relPath} must contain zero LocalEmpire or EffectMapper references.");
                }
            }
        });
    }
}
