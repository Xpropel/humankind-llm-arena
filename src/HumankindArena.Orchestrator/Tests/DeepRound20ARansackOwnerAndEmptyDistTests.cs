using System;
using System.Collections.Generic;
using System.IO;
using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator;

public static class DeepRound20ARansackOwnerAndEmptyDistTests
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

    private static EmpireCompleteHumanView BuildBaseView(int seat = 0, int majorCount = 4, int worldWidth = 80, int worldHeight = 40)
    {
        return new EmpireCompleteHumanView
        {
            Meta = new TurnMetaAndVictoryState
            {
                BridgeVersion = "0.6.17",
                GameId = "game-r20a",
                LoadId = "load-r20a",
                SandboxFrame = 2001,
                Turn = 366,
                WorldWidth = worldWidth,
                WorldHeight = worldHeight,
                WorldWrap = true,
                EmpireIndex = seat,
                EmpireName = $"Empire{seat}",
                NumberOfMajorEmpires = majorCount,
                IsAlive = true,
                KnownFameStandings = new List<FameStandingDto>
                {
                    new() { EmpireIndex = 0, EmpireName = "Empire0", IsSelf = seat == 0, IsAlive = true },
                    new() { EmpireIndex = 1, EmpireName = "Empire1", IsSelf = seat == 1, IsAlive = true },
                    new() { EmpireIndex = 2, EmpireName = "Empire2", IsSelf = seat == 2, IsAlive = true },
                    new() { EmpireIndex = 3, EmpireName = "Empire3", IsSelf = seat == 3, IsAlive = true }
                }
            },
            EraAndCulture = new EraAndCultureState
            {
                CurrentEraIndex = 6,
                CurrentEraName = "Contemporary",
                CurrentFactionName = "Civilization_Era6_Americans",
                CurrentFactionLocalizedName = "Americans"
            },
            Diplomacy = new DiplomacyCompleteState
            {
                ExpansionActive = false,
                LiegeEmpireIndex = -1,
                VassalEmpireIndices = new List<int>(),
                KnownMinorFactions = new List<MinorFactionRelationDto>()
            }
        };
    }

    private static ArmyCompleteState MakeOwnArmy(ulong guid, int seat, int col, int row, ulong unitGuid, int worldWidth = 80)
    {
        return new ArmyCompleteState
        {
            ArmyGuid = guid,
            OwnerEmpireIndex = seat,
            Column = col,
            Row = row,
            TileIndex = row * worldWidth + col,
            TerritoryIndex = 1,
            MovementSpeed = 4f,
            CombatStrength = 50f,
            CombatStrengthExact = 50m,
            HealthRatio = 1f,
            Upkeep = 4f,
            UpkeepExact = 4m,
            CanMoveOnWater = false,
            IsAutoExplore = false,
            GoToDestinationTileIndex = -1,
            IsLocked = false,
            Units = new List<UnitCompleteState>
            {
                new()
                {
                    UnitGuid = unitGuid,
                    DefinitionName = "LandUnit_Era6_Common_Riflemen",
                    LocalizedName = "Riflemen",
                    CombatStrength = 50f,
                    CombatStrengthExact = 50m,
                    HealthRatio = 1f,
                    MovementRatio = 1f,
                    MovementRatioExact = 1m,
                    LandSpeed = 4f,
                    NavalSpeed = 4f,
                    Upkeep = 4f,
                    UpkeepExact = 4m
                }
            }
        };
    }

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
        runTest("DeepR20A-1: Active Ransacks renders neutral/unclaimed TargetEmpireIndex=-1 with empty DistrictDefinitionName cleanly (Unclaimed/Neutral RoundHouse, zero E-1, zero empty backticks) in both full and compact military panels", () =>
        {
            var view = BuildBaseView(seat: 1, majorCount: 4, worldWidth: 80, worldHeight: 40);
            int w = view.Meta.WorldWidth;

            // Exact live T366 reproduction: neutral/unclaimed trade node RoundHouse with empty DistrictDefinitionName.
            view.Military.ActiveRansacks.Add(new ActiveRansackDto
            {
                ArmyGuid = 33417UL,
                ArmyEmpireIndex = 1,
                TargetEmpireIndex = -1,
                TileIndex = 16 * w + 61,
                Column = 61,
                Row = 16,
                TargetType = "RoundHouse",
                DistrictDefinitionName = string.Empty,
                RemainingTurns = 2,
                InitialDuration = 3,
                MoneyRewardEstimated = new RewardsRangePreviewDto { MinExact = 80m, MaxExact = 120m },
                AffectedTradeRouteCount = 2
            });

            // Edge case: whitespace DistrictDefinitionName and empty TargetType on neutral target.
            view.Military.ActiveRansacks.Add(new ActiveRansackDto
            {
                ArmyGuid = 33418UL,
                ArmyEmpireIndex = 1,
                TargetEmpireIndex = -1,
                TileIndex = 16 * w + 62,
                Column = 62,
                Row = 16,
                TargetType = string.Empty,
                DistrictDefinitionName = "   ",
                RemainingTurns = 1,
                InitialDuration = 2
            });

            // Edge case: unknown/negative ArmyEmpireIndex never emits (E-1).
            view.Military.ActiveRansacks.Add(new ActiveRansackDto
            {
                ArmyGuid = 33419UL,
                ArmyEmpireIndex = -1,
                TargetEmpireIndex = -1,
                TileIndex = 16 * w + 63,
                Column = 63,
                Row = 16,
                TargetType = "RoundHouse",
                DistrictDefinitionName = string.Empty,
                RemainingTurns = 1,
                InitialDuration = 3
            });

            string fullPanel = EnginePanelInspector.InspectPanel(view, "military", null);
            Assert(fullPanel.Contains("### Active Ransacks", StringComparison.Ordinal) &&
                   fullPanel.Contains("- Army `33417` (E1) ransacking Unclaimed/Neutral RoundHouse @ (61,16) — `2/3` turns left | EstRewards=[Money=80-120] | SeveredTradeRoutes=2", StringComparison.Ordinal) &&
                   fullPanel.Contains("- Army `33418` (E1) ransacking Unclaimed/Neutral @ (62,16) — `1/2` turns left", StringComparison.Ordinal) &&
                   fullPanel.Contains("- Army `33419` (unknown) ransacking Unclaimed/Neutral RoundHouse @ (63,16) — `1/3` turns left", StringComparison.Ordinal) &&
                   !fullPanel.Contains("E-1", StringComparison.Ordinal) &&
                   !fullPanel[fullPanel.IndexOf("### Active Ransacks", StringComparison.Ordinal)..].Contains("``", StringComparison.Ordinal) &&
                   !fullPanel.Contains("()", StringComparison.Ordinal) &&
                   !fullPanel.Contains("Unclaimed/Neutral  @", StringComparison.Ordinal),
                $"Full military panel must render neutral/empty-district Active Ransacks cleanly with zero E-1 or empty backticks:\n{fullPanel}");

            // Compact military overview (>=6 own armies) must render the exact same clean Active Ransacks lines.
            for (int i = 0; i < 6; i++)
                view.Military.OwnArmies.Add(MakeOwnArmy(4001UL + (ulong)i, seat: 1, col: 10 + i, row: 10, unitGuid: 5001UL + (ulong)i, worldWidth: w));

            string compactPanel = EnginePanelInspector.InspectPanel(view, "military", null);
            Assert(compactPanel.Contains("- Army `33417` (E1) ransacking Unclaimed/Neutral RoundHouse @ (61,16) — `2/3` turns left | EstRewards=[Money=80-120] | SeveredTradeRoutes=2", StringComparison.Ordinal) &&
                   !compactPanel.Contains("E-1", StringComparison.Ordinal) &&
                   !compactPanel[compactPanel.IndexOf("### Active Ransacks", StringComparison.Ordinal)..].Contains("``", StringComparison.Ordinal),
                $"Compact military panel must preserve clean Active Ransacks formatting with zero E-1 or empty backticks:\n{compactPanel}");

            // Sibling subpanel military/ransack must also suppress E-1, duplicate RoundHouse (RoundHouse), and phantom [AdminCenter] on neutral RoundHouse.
            view.Military.ActiveRansacks[0].IsAdministrativeCenter = true;
            string ransackSubPanel = EnginePanelInspector.InspectPanel(view, "military", "ransack");
            Assert(ransackSubPanel.Contains("- Army `33417` (E1) -> Unclaimed/Neutral RoundHouse @ (61,16) | TurnsLeft=`2/3`", StringComparison.Ordinal) &&
                   !ransackSubPanel.Contains("E-1", StringComparison.Ordinal) &&
                   !ransackSubPanel.Contains("[AdminCenter]", StringComparison.Ordinal) &&
                   !ransackSubPanel.Contains("RoundHouse (RoundHouse)", StringComparison.Ordinal),
                $"military/ransack subpanel must suppress E-1, duplicate RoundHouse, and phantom [AdminCenter]:\n{ransackSubPanel}");
        });

        runTest("DeepR20A-2: Active Ransacks renders major target E2 with localized/raw district label and Minor#4 target/initiator (unmet, unnamed, named, multi-word) without E4", () =>
        {
            var view = BuildBaseView(seat: 0, majorCount: 4, worldWidth: 80, worldHeight: 40);
            int w = view.Meta.WorldWidth;

            string expectedScienceDist = OfficialEnglishLocalization.FormatDefinitionLabel(null, "Extension_Base_Science");
            string expectedIndustryDist = OfficialEnglishLocalization.FormatDefinitionLabel(null, "Extension_Base_Industry");

            view.Military.ActiveRansacks.Add(new ActiveRansackDto
            {
                ArmyGuid = 501UL,
                ArmyEmpireIndex = 0,
                TargetEmpireIndex = 2,
                TileIndex = 15 * w + 24,
                Column = 24,
                Row = 15,
                TargetType = "District",
                DistrictDefinitionName = "Extension_Base_Science",
                RemainingTurns = 2,
                InitialDuration = 4,
                DiplomaticMoralGainForInitiatorExact = 5m,
                DiplomaticMoralGainForTargetExact = -8m
            });
            view.Military.ActiveRansacks.Add(new ActiveRansackDto
            {
                ArmyGuid = 502UL,
                ArmyEmpireIndex = 0,
                TargetEmpireIndex = 2,
                TileIndex = 15 * w + 25,
                Column = 25,
                Row = 15,
                TargetType = string.Empty,
                DistrictDefinitionName = "Extension_Test_Custom",
                RemainingTurns = 1,
                InitialDuration = 3
            });
            view.Military.ActiveRansacks.Add(new ActiveRansackDto
            {
                ArmyGuid = 601UL,
                ArmyEmpireIndex = 0,
                TargetEmpireIndex = 4,
                TileIndex = 8 * w + 12,
                Column = 12,
                Row = 8,
                TargetType = "District",
                DistrictDefinitionName = "Extension_Base_Industry",
                RemainingTurns = 2,
                InitialDuration = 3
            });
            view.Military.ActiveRansacks.Add(new ActiveRansackDto
            {
                ArmyGuid = 602UL,
                ArmyEmpireIndex = 0,
                TargetEmpireIndex = 4,
                TileIndex = 8 * w + 13,
                Column = 13,
                Row = 8,
                TargetType = "RoundHouse",
                DistrictDefinitionName = string.Empty,
                RemainingTurns = 1,
                InitialDuration = 2
            });
            view.Military.ActiveRansacks.Add(new ActiveRansackDto
            {
                ArmyGuid = 701UL,
                ArmyEmpireIndex = 4,
                TargetEmpireIndex = 2,
                TileIndex = 10 * w + 30,
                Column = 30,
                Row = 10,
                TargetType = "District",
                DistrictDefinitionName = "Extension_Base_Science",
                RemainingTurns = 3,
                InitialDuration = 3
            });

            // (a) Unmet Minor#4 (KnownMinorFactions empty, NumberOfMajorEmpires = 4): renders E2 + localized/raw district and Minor#4, never E4.
            string unmetPanel = EnginePanelInspector.InspectPanel(view, "military", null);
            Assert(unmetPanel.Contains($"- Army `501` (E0) ransacking E2 {expectedScienceDist} (District) @ (24,15) — `2/4` turns left | WarSupport(Init=+5,Tgt=-8)", StringComparison.Ordinal) &&
                   unmetPanel.Contains("`Extension_Base_Science`", StringComparison.Ordinal) &&
                   unmetPanel.Contains("- Army `502` (E0) ransacking E2 `Extension_Test_Custom` @ (25,15) — `1/3` turns left", StringComparison.Ordinal) &&
                   unmetPanel.Contains($"- Army `601` (E0) ransacking Minor#4 {expectedIndustryDist} (District) @ (12,8) — `2/3` turns left", StringComparison.Ordinal) &&
                   unmetPanel.Contains("- Army `602` (E0) ransacking Minor#4 RoundHouse @ (13,8) — `1/2` turns left", StringComparison.Ordinal) &&
                   unmetPanel.Contains($"- Army `701` (Minor#4) ransacking E2 {expectedScienceDist} (District) @ (30,10) — `3/3` turns left", StringComparison.Ordinal) &&
                   !unmetPanel.Contains("E4", StringComparison.Ordinal) &&
                   !unmetPanel.Contains("E-1", StringComparison.Ordinal) &&
                   !unmetPanel[unmetPanel.IndexOf("### Active Ransacks", StringComparison.Ordinal)..].Contains("``", StringComparison.Ordinal) &&
                   !unmetPanel.Contains("()", StringComparison.Ordinal),
                $"Active Ransacks must render E2 + district and unmet Minor#4 cleanly with zero E4/empty markup:\n{unmetPanel}");

            // (b) Known unnamed Minor#4: renders Minor#4, never E4.
            view.Diplomacy.KnownMinorFactions.Add(new MinorFactionRelationDto
            {
                MinorEmpireIndex = 4,
                Name = string.Empty,
                IsPeaceful = false
            });
            string unnamedMinorPanel = EnginePanelInspector.InspectPanel(view, "military", null);
            Assert(unnamedMinorPanel.Contains($"- Army `601` (E0) ransacking Minor#4 {expectedIndustryDist} (District) @ (12,8) — `2/3` turns left", StringComparison.Ordinal) &&
                   unnamedMinorPanel.Contains("- Army `602` (E0) ransacking Minor#4 RoundHouse @ (13,8) — `1/2` turns left", StringComparison.Ordinal) &&
                   unnamedMinorPanel.Contains($"- Army `701` (Minor#4) ransacking E2 {expectedScienceDist} (District) @ (30,10) — `3/3` turns left", StringComparison.Ordinal) &&
                   !unnamedMinorPanel.Contains("E4", StringComparison.Ordinal),
                $"Active Ransacks must render known unnamed Minor#4 as Minor#4 with zero E4:\n{unnamedMinorPanel}");

            // (c) Known named Minor#4 (single-word and multi-word names): renders Minor#4(Ugarit) / Minor#4("Rebels from the Indians"), never E4.
            var namedCases = new (string RawName, string ExpectedLabel)[]
            {
                ("Ugarit", "Minor#4(Ugarit)"),
                ("Rebels from the Indians", "Minor#4(\"Rebels from the Indians\")")
            };
            foreach (var (rawName, expectedMinor) in namedCases)
            {
                view.Diplomacy.KnownMinorFactions[0].Name = rawName;
                string namedPanel = EnginePanelInspector.InspectPanel(view, "military", null);
                Assert(namedPanel.Contains($"- Army `601` (E0) ransacking {expectedMinor} {expectedIndustryDist} (District) @ (12,8) — `2/3` turns left", StringComparison.Ordinal) &&
                       namedPanel.Contains($"- Army `602` (E0) ransacking {expectedMinor} RoundHouse @ (13,8) — `1/2` turns left", StringComparison.Ordinal) &&
                       namedPanel.Contains($"- Army `701` ({expectedMinor}) ransacking E2 {expectedScienceDist} (District) @ (30,10) — `3/3` turns left", StringComparison.Ordinal) &&
                       !namedPanel.Contains("E4", StringComparison.Ordinal) &&
                       !namedPanel[namedPanel.IndexOf("### Active Ransacks", StringComparison.Ordinal)..].Contains("``", StringComparison.Ordinal),
                    $"Active Ransacks must render named Minor#4 as {expectedMinor} with zero E4:\n{namedPanel}");
            }
        });

        runTest("DeepR20A-3: Strict line caps (MilitaryAndDiplomacyPanels <= 975, MilitaryRosterDetail <= 980), helper wiring, and zero LocalEmpire/EffectMapper", () =>
        {
            string root = FindRepoRoot();
            (string RelPath, int MaxLines, bool CheckForbidden)[] owned =
            {
                ("src/HumankindArena.CliHost/Panels/MilitaryAndDiplomacyPanels.cs", 975, true),
                ("src/HumankindArena.CliHost/Panels/MilitaryRosterDetail.cs", 980, true),
                ("src/HumankindArena.Orchestrator/Tests/DeepRound20ARansackOwnerAndEmptyDistTests.cs", 980, false)
            };

            foreach (var (relPath, maxLines, checkForbidden) in owned)
            {
                string fullPath = Path.Combine(root, relPath.Replace('/', Path.DirectorySeparatorChar));
                Assert(File.Exists(fullPath), $"Owned file missing: {relPath}");
                string[] lines = File.ReadAllLines(fullPath);
                Assert(lines.Length > 0 && lines.Length <= maxLines && lines.Length <= 980,
                    $"Owned file {relPath} has {lines.Length} lines (cap <= {maxLines}, hard cap <= 980).");
                if (checkForbidden)
                {
                    string raw = string.Join("\n", lines);
                    Assert(!raw.Contains("LocalEmpire", StringComparison.Ordinal),
                        $"Owned file {relPath} must contain zero LocalEmpire references.");
                    Assert(!raw.Contains("EffectMapper", StringComparison.Ordinal),
                        $"Owned file {relPath} must contain zero EffectMapper references.");
                }
            }

            string panelsSrc = File.ReadAllText(Path.Combine(root, "src", "HumankindArena.CliHost", "Panels", "MilitaryAndDiplomacyPanels.cs"));
            Assert(panelsSrc.Contains("FormatActiveRansackLine(view, rk)", StringComparison.Ordinal) &&
                   !panelsSrc.Contains("ransacking E{rk.TargetEmpireIndex}", StringComparison.Ordinal) &&
                   !panelsSrc.Contains("`{rk.DistrictDefinitionName}`", StringComparison.Ordinal),
                "MilitaryAndDiplomacyPanels.cs must delegate Active Ransacks formatting to FormatActiveRansackLine(view, rk) with zero raw E{TargetEmpireIndex} or empty backtick interpolation.");

            string detailSrc = File.ReadAllText(Path.Combine(root, "src", "HumankindArena.CliHost", "Panels", "MilitaryRosterDetail.cs"));
            Assert(detailSrc.Contains("internal static string FormatActiveRansackLine(EmpireCompleteHumanView view, ActiveRansackDto rk)", StringComparison.Ordinal) &&
                   detailSrc.Contains("V065FollowupRenderFacts.FormatBattleReportActorLabel(view, rk.ArmyEmpireIndex)", StringComparison.Ordinal) &&
                   detailSrc.Contains("V065FollowupRenderFacts.FormatBattleReportActorLabel(view, rk.TargetEmpireIndex)", StringComparison.Ordinal) &&
                   detailSrc.Contains("\"Unclaimed/Neutral\"", StringComparison.Ordinal) &&
                   detailSrc.Contains("OfficialEnglishLocalization.FormatDefinitionLabel(null, rk.DistrictDefinitionName)", StringComparison.Ordinal),
                "MilitaryRosterDetail.cs must define FormatActiveRansackLine using FormatBattleReportActorLabel, Unclaimed/Neutral, and OfficialEnglishLocalization.FormatDefinitionLabel.");
        });
    }
}
