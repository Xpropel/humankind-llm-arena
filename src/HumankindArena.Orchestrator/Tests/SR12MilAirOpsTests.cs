using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator;

/// <summary>
/// SR-12 High-Capacity (1M / 0.70) battle/report/telemetry truncation audit tests:
/// - V065FollowupRenderFacts.BuildBattleReportPanelLines lifts Report Units from 8 -> all in HighCapacity
/// - BattlePositionAndTelemetry.FormatBattleTelemetryLine/FormatVisibleBattleUnitsTag lift VisibleUnits (8 -> all)
///   and Confirmation EngagedArmies (4 -> all) in HighCapacity while preserving legacy defaults
/// - MilitaryAndDiplomacyPanels + Squadron.cs forward highCapacity directly into AppendActiveBattlesSection
///   (even when compactOverview == true with >= 6 own armies) and CoreAndEconomyPromptSection forwards IsHighCapacity.
/// </summary>
public static class SR12MilAirOpsTests
{
    private const int Seat = 0, Turn = 320, Width = 40, Height = 20;

    public static void Register(Action<string, Action> run)
    {
        run("SR12-MAO-1: BuildBattleReportPanelLines lifts both Report Units (8 -> 12) and Reinforcements (30 -> 35) under HighCapacity", () =>
        {
            var view = BuildBaseView(ownArmyCount: 1);
            var battle = BuildRichBattle(reportUnitCount: 12, visibleUnitCount: 0, reinforcementCount: 35);

            string legacy = string.Join("\n", V065FollowupRenderFacts.BuildBattleReportPanelLines(battle, view, highCapacity: false));
            string hi = string.Join("\n", V065FollowupRenderFacts.BuildBattleReportPanelLines(battle, view, highCapacity: true));

            Assert(legacy.Contains("(+4 more visible unit(s)", StringComparison.Ordinal) &&
                   legacy.Contains("RptUnit7(", StringComparison.Ordinal) &&
                   !legacy.Contains("RptUnit8(", StringComparison.Ordinal),
                "Legacy BuildBattleReportPanelLines must cap Report Units at 8:\n" + legacy);
            Assert(!hi.Contains("more visible unit(s)", StringComparison.Ordinal) &&
                   hi.Contains("RptUnit0(", StringComparison.Ordinal) &&
                   hi.Contains("RptUnit11(", StringComparison.Ordinal),
                "HighCapacity BuildBattleReportPanelLines must emit all 12/12 Report Units:\n" + hi);

            Assert(legacy.Contains("(+5 more)", StringComparison.Ordinal) && !legacy.Contains("5034", StringComparison.Ordinal),
                "Legacy BuildBattleReportPanelLines must cap Reinforcement IDs at 30:\n" + legacy);
            Assert(!hi.Contains("more)", StringComparison.Ordinal) && hi.Contains("5000", StringComparison.Ordinal) && hi.Contains("5034", StringComparison.Ordinal),
                "HighCapacity BuildBattleReportPanelLines must emit all 35/35 Reinforcement IDs:\n" + hi);
        });

        run("SR12-MAO-2: FormatBattleTelemetryLine lifts VisibleUnits (8 -> 12) and Confirmation EngagedArmies (4 -> 7) under HighCapacity", () =>
        {
            var view = BuildBaseView(ownArmyCount: 1);
            var battle = BuildRichBattle(reportUnitCount: 0, visibleUnitCount: 12, reinforcementCount: 0);

            string legacyTag = EnginePanelInspector.FormatVisibleBattleUnitsTag(battle, view, highCapacity: false);
            string hiTag = EnginePanelInspector.FormatVisibleBattleUnitsTag(battle, view, highCapacity: true);
            Assert(legacyTag.Contains("+4 visible units", StringComparison.Ordinal) &&
                   legacyTag.Contains("[bu=7007]", StringComparison.Ordinal) &&
                   !legacyTag.Contains("[bu=7008]", StringComparison.Ordinal),
                "Legacy VisibleUnits must cap at 8:\n" + legacyTag);
            Assert(!hiTag.Contains("visible units", StringComparison.Ordinal) &&
                   hiTag.Contains("[bu=7000]", StringComparison.Ordinal) &&
                   hiTag.Contains("[bu=7011]", StringComparison.Ordinal),
                "HighCapacity VisibleUnits must emit all 12/12:\n" + hiTag);

            string legacyLine = EnginePanelInspector.FormatBattleTelemetryLine(battle, view);
            string hiLine = EnginePanelInspector.FormatBattleTelemetryLine(battle, view, highCapacity: true);
            Assert(legacyLine.Contains("+4 visible units", StringComparison.Ordinal) && !hiLine.Contains("visible units", StringComparison.Ordinal),
                "FormatBattleTelemetryLine must honor highCapacity for VisibleUnits.");

            // Confirmation stage with zero deployed BattleUnits -> EngagedArmies preview (4 -> 7).
            var confirmView = BuildBaseView(ownArmyCount: 1);
            var mainArmy = confirmView.Military.OwnArmies[0];
            mainArmy.ArmyGuid = 8800UL;
            mainArmy.Units.Clear();
            for (int i = 0; i < 7; i++)
            {
                mainArmy.Units.Add(new UnitCompleteState
                {
                    UnitGuid = 8801UL + (ulong)i,
                    DefinitionName = $"ConfUnit{i}",
                    CombatStrength = 20f + i,
                    CombatStrengthExact = 20m + i,
                    HealthRatio = 1f
                });
            }
            var confirmBattle = new BattleCompleteState
            {
                BattleGuid = 9002UL, BattleState = "Confirmation", BattleType = "Land",
                AttackerEmpireIndex = Seat, DefenderEmpireIndex = 1,
                AttackerMainArmyGuid = 8800UL, BattleColumn = 5, BattleRow = 2,
                BattleTileIndex = 2 * Width + 5
            };
            string legacyConfirm = EnginePanelInspector.FormatBattleTelemetryLine(confirmBattle, confirmView);
            string hiConfirm = EnginePanelInspector.FormatBattleTelemetryLine(confirmBattle, confirmView, highCapacity: true);
            Assert(legacyConfirm.Contains(", +3", StringComparison.Ordinal) &&
                   legacyConfirm.Contains("ConfUnit3(", StringComparison.Ordinal) &&
                   !legacyConfirm.Contains("ConfUnit4(", StringComparison.Ordinal),
                "Legacy Confirmation EngagedArmies must cap at 4:\n" + legacyConfirm);
            Assert(!hiConfirm.Contains(", +", StringComparison.Ordinal) &&
                   hiConfirm.Contains("ConfUnit0(", StringComparison.Ordinal) &&
                   hiConfirm.Contains("ConfUnit6(", StringComparison.Ordinal),
                "HighCapacity Confirmation EngagedArmies must emit all 7/7:\n" + hiConfirm);
        });

        run("SR12-MAO-3: Military overview with >=6 own armies (compactOverview=true) forwards HighCapacity cleanly to battle units, reports, and reinforcements", () =>
        {
            var view = BuildBaseView(ownArmyCount: 7);
            view.Military.ActiveBattles.Add(BuildRichBattle(reportUnitCount: 12, visibleUnitCount: 12, reinforcementCount: 35));

            string legacyPanel = EnginePanelInspector.RenderMilitaryPanelForPolicy(view, null, policy: null);
            string hiPanel = EnginePanelInspector.RenderMilitaryPanelForPolicy(view, null, PromptBudgetPolicy.HighCapacity1M70);

            Assert(legacyPanel.Contains("+4 visible units", StringComparison.Ordinal) &&
                   legacyPanel.Contains("(+4 more visible unit(s)", StringComparison.Ordinal) &&
                   legacyPanel.Contains("(+5 more)", StringComparison.Ordinal),
                "Legacy compact military overview must retain legacy caps with explicit omission counts.");
            Assert(!hiPanel.Contains("visible units in", StringComparison.Ordinal) &&
                   !hiPanel.Contains("more visible unit(s)", StringComparison.Ordinal) &&
                   !hiPanel.Contains("(+5 more)", StringComparison.Ordinal) &&
                   hiPanel.Contains("[bu=7011]", StringComparison.Ordinal) &&
                   hiPanel.Contains("RptUnit11(", StringComparison.Ordinal) &&
                   hiPanel.Contains("5034", StringComparison.Ordinal),
                "HighCapacity military overview must emit all 12 visible units, 12 report units, and 35 reinforcements.");
        });

        run("SR12-MAO-4: Modified SR-12 panel/prompt files preserve exact EOL, zero BOM, line caps, balanced delimiters, and strict hygiene", () =>
        {
            string root = FindRepoRoot();
            var checks = new (string Rel, bool AllowCrlf, int MaxLines)[]
            {
                ("src/HumankindArena.CliHost/Panels/V065FollowupRenderFacts.cs", false, 1000),
                ("src/HumankindArena.CliHost/Panels/BattlePositionAndTelemetry.cs", false, 980),
                ("src/HumankindArena.CliHost/Panels/MilitaryAndDiplomacyPanels.Squadron.cs", false, 970),
                ("src/HumankindArena.CliHost/Panels/MilitaryAndDiplomacyPanels.cs", true, 945),
                ("src/HumankindArena.CliHost/Prompts/Sections/CoreAndEconomyPromptSection.cs", true, 1000),
                ("src/HumankindArena.Orchestrator/Tests/SR12MilAirOpsTests.cs", false, 1000)
            };
            foreach (var (rel, allowCrlf, maxLines) in checks)
            {
                byte[] bytes = File.ReadAllBytes(Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar)));
                Assert(!(bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF), rel + " must not have UTF-8 BOM.");
                if (!allowCrlf) Assert(!bytes.Contains((byte)'\r'), rel + " must use pure LF.");
                string raw = Encoding.UTF8.GetString(bytes);
                int lines = raw.Split('\n').Length - (raw.EndsWith("\n", StringComparison.Ordinal) ? 1 : 0);
                Assert(lines <= maxLines, $"{rel} has {lines} lines (>{maxLines}).");
                string code = StripCommentsAndStrings(raw);
                Assert(CountDelta(code, '{', '}') == 0 && CountDelta(code, '(', ')') == 0 && CountDelta(code, '[', ']') == 0,
                    rel + " has unbalanced delimiters.");
                Assert(!Regex.IsMatch(code, @"catch\s*\{\s*\}") &&
                       !Regex.IsMatch(code, @"\?\?\s*0\b") &&
                       !Regex.IsMatch(code, @"\.GetValueOrDefault\s*\(\s*\)") &&
                       !raw.Contains("must" + "Purge", StringComparison.Ordinal),
                    rel + " violates strict hygiene gate.");
            }
            string corePrompt = ReadRepo(root, "src/HumankindArena.CliHost/Prompts/Sections/CoreAndEconomyPromptSection.cs");
            Assert(corePrompt.Contains("FormatBattleTelemetryLine(battle, view, ctx.BudgetPolicy.IsHighCapacity)", StringComparison.Ordinal),
                "CoreAndEconomyPromptSection.cs must forward ctx.BudgetPolicy.IsHighCapacity to FormatBattleTelemetryLine.");
        });
    }

    private static EmpireCompleteHumanView BuildBaseView(int ownArmyCount)
    {
        var view = new EmpireCompleteHumanView
        {
            Meta = new TurnMetaAndVictoryState
            {
                EmpireIndex = Seat, Turn = Turn, SandboxFrame = 900,
                WorldWidth = Width, WorldHeight = Height,
                GameId = "offline-sr12-hc", LoadId = "local", IsAlive = true,
                NumberOfMajorEmpires = 4, BridgeVersion = ArenaRelease.Current
            },
            Map = new MapVisionState { HexTilesIncluded = true, TotalWorldTiles = Width * Height }
        };
        for (int i = 0; i < ownArmyCount; i++)
        {
            view.Military.OwnArmies.Add(new ArmyCompleteState
            {
                ArmyGuid = 3000UL + (ulong)i,
                OwnerEmpireIndex = Seat,
                TileIndex = i, Column = i % Width, Row = i / Width,
                CombatStrength = 30f, CombatStrengthExact = 30m,
                Units = new List<UnitCompleteState>
                {
                    new() { UnitGuid = 3100UL + (ulong)i, DefinitionName = "Unit_LineInfantry", CombatStrength = 30f, HealthRatio = 1f, MovementRatio = 1f }
                }
            });
        }
        return view;
    }

    private static BattleCompleteState BuildRichBattle(int reportUnitCount, int visibleUnitCount, int reinforcementCount)
    {
        var b = new BattleCompleteState
        {
            BattleGuid = 9001UL, BattleState = "ContenderRound", BattleType = "Land",
            AttackerEmpireIndex = Seat, DefenderEmpireIndex = 1,
            BattleColumn = 4, BattleRow = 2, BattleTileIndex = 2 * Width + 4,
            CurrentRound = 2, MaximumRoundCount = 6,
            Report = new BattleReportDto { Available = true, AttackerEmpireIndex = Seat, DefenderEmpireIndex = 1 }
        };
        for (int i = 0; i < reportUnitCount; i++)
        {
            b.Report.Units.Add(new BattleReportUnitDto
            {
                UnitGuid = 6000UL + (ulong)i, EmpireIndex = Seat,
                DefinitionName = $"RptUnit{i}", HealthRatio = 0.8f, IsVisibleToViewer = true
            });
        }
        for (int i = 0; i < visibleUnitCount; i++)
        {
            b.BattleUnits.Add(new BattleUnitDto
            {
                OwnBattleUnitGuid = 7000UL + (ulong)i, EmpireIndex = Seat,
                DefinitionName = $"VisUnit{i}", TileIndex = 2 * Width + i,
                Column = i, Row = 2, State = "Deployed", IsVisibleToViewer = true
            });
        }
        for (int i = 0; i < reinforcementCount; i++)
        {
            b.Reinforcements.Add(new BattleReinforcementDto
            {
                ArmyGuid = 5000UL + (ulong)i, EmpireIndex = Seat,
                IsVisibleToViewer = true, OwnCandidate = true,
                CanJoinHere = false, DestinationTileIndex = 0 - 1,
                DirectJoinFailure = new EngineFlags { EnumType = "BattleReinforcementFailureFlags", MaskHex = "0x1", Names = new[] { "InvalidPosition" } }
            });
        }
        return b;
    }

    private static string ReadRepo(string root, string rel) =>
        File.ReadAllText(Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar)), Encoding.UTF8);

    private static string FindRepoRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "HumankindLLMArena.sln")) &&
                Directory.Exists(Path.Combine(dir.FullName, "src")))
                return dir.FullName;
        }
        throw new DirectoryNotFoundException("Could not locate HumankindLLMArena.sln from " + AppContext.BaseDirectory);
    }

    private static string StripCommentsAndStrings(string source) =>
        Regex.Replace(
            source,
            @"(@""(?:""""|[^""])*""|""(?:\\.|[^""\\])*""|'(?:\\.|[^'\\])*')|//[^\r\n]*|/\*[\s\S]*?\*/",
            m => m.Groups[1].Success ? "\"\"" : string.Empty);

    private static int CountDelta(string code, char open, char close)
    {
        int d = 0;
        foreach (char c in code)
        {
            if (c == open) d++;
            else if (c == close) d--;
        }
        return d;
    }

    private static void Assert(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException("SR12-MilAirOps assertion failed: " + message);
    }
}
