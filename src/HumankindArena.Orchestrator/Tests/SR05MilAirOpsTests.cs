using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;

/// <summary>
/// SR-05 Upgrade Wave (Military Air &amp; Operations):
/// - R09 (airFormatterOnly &amp; battleFormatterOnly): HighCapacity forwards through AirProduction and
///   RenderMilitaryPanelForPolicy / InspectPanel (3/5 -&gt; 5/5 outside airfields &amp; placements; 30/35 -&gt; 35/35 reinforcements).
/// - R08: RenderMilitaryPanel renders unknown (never 0) when VisibleForeignArmies is empty and either foreign count is -1.
/// - Military Part B audit: CompletedRansacks preserves DistrictDefinitionName/IsAdministrativeCenter while passing
///   FieldIdentity.OwnRansackResult, and SquadronMeta/CombatProps keep all pins and strict hygiene.
/// </summary>
public static class SR05MilAirOpsTests
{
    private const int Width = 20, Height = 10, Seat = 0, Turn = 420, Frame = 500;

    public static void Register(Action<string, Action> run)
    {
        run("SR05-MAO-1 (R09 airFormatterOnly): AirProduction and military/air lift failure-line airfields and placements 3/5 -> 5/5 under HighCapacity", () =>
        {
            var view = BuildAirFormatterView();
            int Sites(string s) => Enumerable.Range(15, 5).Count(i => s.Contains("(" + i + ",0)", StringComparison.Ordinal));
            int Placements(string s) => Enumerable.Range(1, 5).Count(i => s.Contains("(" + i + ",2)", StringComparison.Ordinal));
            int OnFailureLine(string s) => Sites(s.Split('\n').FirstOrDefault(l => l.Contains("NoAirSpawnPointAvailable", StringComparison.Ordinal)) ?? string.Empty);

            string helperLegacy = EnginePanelInspector.RenderAirSiteSummaryAndProduction(view, false);
            string helperHi = EnginePanelInspector.RenderAirSiteSummaryAndProduction(view, true);
            Assert(OnFailureLine(helperLegacy) == 3 && helperLegacy.Contains("+2 more", StringComparison.Ordinal) &&
                   Placements(helperLegacy) == 3 && !helperLegacy.Contains("(4,2)", StringComparison.Ordinal) && !helperLegacy.Contains("(5,2)", StringComparison.Ordinal),
                $"Legacy RenderAirSiteSummaryAndProduction(false) must keep 3/5 with +2 more:\n{helperLegacy}");
            Assert(OnFailureLine(helperHi) == 5 && !helperHi.Contains("+2 more", StringComparison.Ordinal) &&
                   Placements(helperHi) == 5 && helperHi.Contains("(4,2)", StringComparison.Ordinal) && helperHi.Contains("(5,2)", StringComparison.Ordinal),
                $"HighCapacity RenderAirSiteSummaryAndProduction(true) must show 5/5 airfields & placements:\n{helperHi}");

            string panelLegacy = EnginePanelInspector.RenderMilitaryPanelForPolicy(view, "air", PromptBudgetPolicy.Legacy80K);
            string panelHi = EnginePanelInspector.RenderMilitaryPanelForPolicy(view, "air", PromptBudgetPolicy.HighCapacity1M70);
            Assert(OnFailureLine(panelLegacy) == 3 && Placements(panelLegacy) == 3 && panelLegacy.Contains("+2 more", StringComparison.Ordinal),
                $"Legacy military/air panel must keep 3/5 with explicit omission:\n{panelLegacy}");
            Assert(OnFailureLine(panelHi) == 5 && Placements(panelHi) == 5 && !panelHi.Contains("+2 more", StringComparison.Ordinal),
                $"HighCapacity military/air panel must show 5/5 airfields & placements:\n{panelHi}");

            string inspectLegacy = EnginePanelInspector.InspectPanel(view, "military", "air", null, null, null, null, highCapacity: false);
            string inspectHi = EnginePanelInspector.InspectPanel(view, "military", "air", null, null, null, null, highCapacity: true);
            Assert(OnFailureLine(inspectLegacy) == 3 && Placements(inspectLegacy) == 3,
                $"InspectPanel(military, air, highCapacity: false) must keep 3/5:\n{inspectLegacy}");
            Assert(OnFailureLine(inspectHi) == 5 && Placements(inspectHi) == 5 && !inspectHi.Contains("+2 more", StringComparison.Ordinal),
                $"InspectPanel(military, air, highCapacity: true) must forward 5/5:\n{inspectHi}");
        });

        run("SR05-MAO-2 (R09 battleFormatterOnly): military battle detail and overview lift reinforcement IDs 30/35 -> 35/35 under HighCapacity", () =>
        {
            var view = BuildBattleFormatterView();
            int CountIds(string s) => Enumerable.Range(3001, 35).Count(id => s.Contains(id.ToString(), StringComparison.Ordinal));

            string detailLegacy = EnginePanelInspector.RenderMilitaryPanelForPolicy(view, "battle:812", PromptBudgetPolicy.Legacy80K);
            string detailHi = EnginePanelInspector.RenderMilitaryPanelForPolicy(view, "battle:812", PromptBudgetPolicy.HighCapacity1M70);
            Assert(CountIds(detailLegacy) == 30 && detailLegacy.Contains("(+5 more)", StringComparison.Ordinal),
                $"Legacy military battle:812 must cap reinforcement IDs at 30/35:\n{detailLegacy}");
            Assert(CountIds(detailHi) == 35 && !detailHi.Contains("(+5 more)", StringComparison.Ordinal),
                $"HighCapacity military battle:812 must show 35/35 reinforcement IDs:\n{detailHi}");

            string ActiveBattlesSlice(string s)
            {
                int start = s.IndexOf("### Active Battles", StringComparison.Ordinal);
                if (start < 0) return string.Empty;
                int end = s.IndexOf("### Own Armies", start, StringComparison.Ordinal);
                return end > start ? s.Substring(start, end - start) : s.Substring(start);
            }

            string overviewLegacy = ActiveBattlesSlice(EnginePanelInspector.RenderMilitaryPanelForPolicy(view, null, PromptBudgetPolicy.Legacy80K));
            string overviewHi = ActiveBattlesSlice(EnginePanelInspector.RenderMilitaryPanelForPolicy(view, null, PromptBudgetPolicy.HighCapacity1M70));
            Assert(CountIds(overviewLegacy) == 30 && overviewLegacy.Contains("(+5 more)", StringComparison.Ordinal),
                $"Legacy military overview must cap active-battle reinforcement IDs at 30/35:\n{overviewLegacy}");
            Assert(CountIds(overviewHi) == 35 && !overviewHi.Contains("(+5 more)", StringComparison.Ordinal),
                $"HighCapacity military overview must lift active-battle reinforcement IDs to 35/35:\n{overviewHi}");
        });

        run("SR05-MAO-3 (R08): military panel renders unknown (never 0) when VisibleForeignArmies is empty and either foreign count is -1", () =>
        {
            var unkTotal = BuildBaseView();
            unkTotal.Military.VisibleForeignArmiesTotalCount = -1;
            unkTotal.Military.VisibleForeignArmyCount = 0;
            string unkTotalText = EnginePanelInspector.RenderMilitaryPanelForPolicy(unkTotal, null, PromptBudgetPolicy.Legacy80K);
            Assert(unkTotalText.Contains("VisibleForeign=`unknown`", StringComparison.Ordinal) &&
                   unkTotalText.Contains("### Visible Foreign / Minor Armies (unknown)", StringComparison.Ordinal) &&
                   unkTotalText.Contains("not confirmed as 0", StringComparison.Ordinal),
                $"VisibleForeignArmiesTotalCount=-1 must render unknown:\n{unkTotalText}");

            var unkCount = BuildBaseView();
            unkCount.Military.VisibleForeignArmiesTotalCount = 0;
            unkCount.Military.VisibleForeignArmyCount = -1;
            string unkCountText = EnginePanelInspector.RenderMilitaryPanelForPolicy(unkCount, null, PromptBudgetPolicy.HighCapacity1M70);
            Assert(unkCountText.Contains("VisibleForeign=`unknown`", StringComparison.Ordinal) &&
                   unkCountText.Contains("### Visible Foreign / Minor Armies (unknown)", StringComparison.Ordinal),
                $"VisibleForeignArmyCount=-1 must render unknown:\n{unkCountText}");

            var trueZero = BuildBaseView();
            trueZero.Military.VisibleForeignArmiesTotalCount = 0;
            trueZero.Military.VisibleForeignArmyCount = 0;
            string zeroText = EnginePanelInspector.RenderMilitaryPanelForPolicy(trueZero, null, PromptBudgetPolicy.Legacy80K);
            Assert(!zeroText.Contains("VisibleForeign=`unknown`", StringComparison.Ordinal) &&
                   !zeroText.Contains("### Visible Foreign / Minor Armies (unknown)", StringComparison.Ordinal),
                $"True zero foreign armies must not render unknown:\n{zeroText}");

            var nonEmpty = BuildBaseView();
            nonEmpty.Map.ExploredHexTiles.Add(new HexTileCompleteState { TileIndex = 25, Column = 5, Row = 1, TerritoryIndex = 3, VisibilityState = "LiveVisible" });
            nonEmpty.Military.VisibleForeignArmiesTotalCount = -1;
            nonEmpty.Military.VisibleForeignArmies.Add(new ArmyCompleteState { ArmyGuid = 777UL, OwnerEmpireIndex = 1, TileIndex = 25, Column = 5, Row = 1, TerritoryIndex = 3 });
            string nonEmptyText = EnginePanelInspector.RenderMilitaryPanelForPolicy(nonEmpty, null, PromptBudgetPolicy.Legacy80K);
            Assert(!nonEmptyText.Contains("### Visible Foreign / Minor Armies (unknown)", StringComparison.Ordinal) &&
                   nonEmptyText.Contains("targetId=777", StringComparison.Ordinal),
                $"Non-empty VisibleForeignArmies must render visible rows without empty unknown header:\n{nonEmptyText}");
        });

        run("SR05-MAO-4: Military Part B extractor invariants, CompletedRansacks metadata, and file/EOL/C#7.3/strict-gate hygiene", () =>
        {
            var view = BuildBaseView();
            view.Map.ExploredHexTiles.Add(new HexTileCompleteState { TileIndex = 25, Column = 5, Row = 1, TerritoryIndex = 3, VisibilityState = "LiveVisible" });
            var completed = new ActiveRansackDto
            {
                ArmyGuid = 401UL, ArmyEmpireIndex = Seat, TileIndex = 25, Column = 5, Row = 1,
                TargetType = "District", DistrictDefinitionName = "Extension_Base_Science", IsAdministrativeCenter = true,
                TurnCompleted = Turn, InitialDuration = 3, RemainingTurns = 0, MoneyRewardReceivedExact = 25m
            };
            Assert(FieldIdentity.OwnRansackResult(view, completed),
                "CompletedRansacks row carrying DistrictDefinitionName and IsAdministrativeCenter must pass FieldIdentity.OwnRansackResult.");

            string root = FindRepoRoot();
            string combatProps = ReadRepo(root, "src/HumankindLLMBridge/Extractors/MilitaryAndCombatExtractor.CombatProps.cs");
            Assert(combatProps.Contains("if (!liveRansacks && uiGameData", StringComparison.Ordinal) &&
                   combatProps.Contains("else if (!liveInfiltrations && uiGameData", StringComparison.Ordinal) &&
                   combatProps.Contains("mil.CompletedRansacks.Add", StringComparison.Ordinal) &&
                   !combatProps.Contains("dto.MoneyRewardReceivedExact =", StringComparison.Ordinal) &&
                   combatProps.Contains("IsAdministrativeCenter=rk.IsAdministrativeCenter", StringComparison.Ordinal),
                "CombatProps.cs must preserve FieldHandoff19 pins and populate completed ransack district metadata.");

            string sqMeta = ReadRepo(root, "src/HumankindLLMBridge/Extractors/MilitaryAndCombatExtractor.SquadronMeta.cs");
            Assert(sqMeta.Contains("GetSquadronType", StringComparison.Ordinal) &&
                   sqMeta.Contains("ComputeCanFlyWholeSquadronNow", StringComparison.Ordinal) &&
                   sqMeta.Contains("HasAnyPatrollingUnit", StringComparison.Ordinal) &&
                   sqMeta.Contains("HasAnyExploredTileInTerritory", StringComparison.Ordinal),
                "SquadronMeta.cs must preserve native squadron metadata and FoW-gated patrol coverage.");

            var checks = new (string Rel, bool ExpectCrlf, bool CheckCs73)[]
            {
                ("src/HumankindArena.CliHost/Panels/AirProduction.cs", false, false),
                ("src/HumankindArena.CliHost/Panels/MilitaryAndDiplomacyPanels.cs", true, false),
                ("src/HumankindLLMBridge/Extractors/MilitaryAndCombatExtractor.SquadronMeta.cs", false, true),
                ("src/HumankindLLMBridge/Extractors/MilitaryAndCombatExtractor.CombatProps.cs", false, true),
                ("src/HumankindArena.Orchestrator/Tests/SR05MilAirOpsTests.cs", false, false)
            };
            foreach (var (rel, expectCrlf, checkCs73) in checks)
            {
                byte[] bytes = File.ReadAllBytes(Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar)));
                Assert(!(bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF), rel + " must not have UTF-8 BOM.");
                bool hasCr = bytes.Contains((byte)'\r');
                Assert(expectCrlf ? hasCr : !hasCr, rel + (expectCrlf ? " must preserve CRLF." : " must use pure LF."));
                string raw = Encoding.UTF8.GetString(bytes);
                int lines = raw.Split('\n').Length - (raw.EndsWith("\n", StringComparison.Ordinal) ? 1 : 0);
                Assert(lines <= 1000, $"{rel} has {lines} lines (>1000).");
                string stripped = StripCommentsAndStrings(raw);
                Assert(CountBraces(stripped) == 0, rel + " has unbalanced braces.");
                Assert(!Regex.IsMatch(stripped, @"catch\s*\{\s*\}"), rel + " must not contain empty catch blocks.");
                Assert(!Regex.IsMatch(stripped, @"\?\?\s*0\b") && !raw.Contains("must" + "Purge", StringComparison.Ordinal) &&
                       !Regex.IsMatch(stripped, @"\.GetValueOrDefault\s*\("),
                    rel + " violates strict hygiene gate.");
                if (checkCs73)
                {
                    Assert(!Regex.IsMatch(stripped, @"\bis\s+not\b") &&
                           !Regex.IsMatch(stripped, @"\bswitch\s*\{") &&
                           !Regex.IsMatch(stripped, @"(?<![A-Za-z0-9_])new\s*\("),
                        rel + " must stay strict C# 7.3 compatible.");
                }
            }
        });
    }

    private static EmpireCompleteHumanView BuildBaseView() => new()
    {
        Meta = new TurnMetaAndVictoryState
        {
            EmpireIndex = Seat, Turn = Turn, SandboxFrame = Frame,
            WorldWidth = Width, WorldHeight = Height,
            GameId = "offline-sr05-mao", LoadId = "local", IsAlive = true, FameLeaderboardEnabled = true
        },
        Map = new MapVisionState { HexTilesIncluded = true, TotalWorldTiles = Width * Height }
    };

    private static EmpireCompleteHumanView BuildAirFormatterView()
    {
        var view = BuildBaseView();
        view.Military.AirportTileIndices = Enumerable.Range(15, 5).ToList();
        var port = new SettlementCompleteState { SettlementGuid = 341UL, Name = "Demo", Status = "City" };
        port.AvailableConstructions.Add(new AvailableConstructionDto
        {
            DefinitionName = "AirUnit_Fighter", Category = "Air", IsAvailable = false, IsPositionable = false,
            FailureFlags = "NoAirSpawnPointAvailable", FullFailureFlags = "NoAirSpawnPointAvailable"
        });
        port.AvailableConstructions.Add(new AvailableConstructionDto
        {
            DefinitionName = "Extension_Base_Airfield", Category = "Air", IsAvailable = true, IsPositionable = true,
            ValidPlacementTilesTotalCount = 5,
            ValidPlacementTiles = Enumerable.Range(1, 5)
                .Select(i => new DistrictPlacementOptionDto { TileIndex = 40 + i, Column = i, Row = 2 })
                .ToList()
        });
        view.Settlements.Add(port);
        return view;
    }

    private static EmpireCompleteHumanView BuildBattleFormatterView()
    {
        var view = BuildBaseView();
        var battle = new BattleCompleteState
        {
            BattleGuid = 812UL, AttackerEmpireIndex = Seat, DefenderEmpireIndex = 1,
            BattleState = "Confirmation", BattleTileIndex = 6, BattleColumn = 6, BattleRow = 0,
            ViewerTurn = new BattleViewerTurnDto
            {
                EmpireIndex = Seat, ViewerRole = "Attacker", OwnGroupRole = "Attacker",
                OwnContenderVerified = true, BattleState = "Confirmation"
            },
            Report = new BattleReportDto { Available = true },
            Reinforcements = new List<BattleReinforcementDto>()
        };
        foreach (int i in Enumerable.Range(1, 35))
        {
            ulong id = (ulong)(3000 + i);
            view.Military.OwnArmies.Add(new ArmyCompleteState { ArmyGuid = id, OwnerEmpireIndex = Seat, TileIndex = i });
            battle.Reinforcements.Add(new BattleReinforcementDto
            {
                ArmyGuid = id, EmpireIndex = Seat, TileIndex = i, OwnCandidate = true,
                CanJoinHere = false, IsVisibleToViewer = true,
                DirectJoinFailure = new EngineFlags { EnumType = "BattleReinforcementFailureFlags", MaskHex = "0x1", Names = new[] { "InvalidPosition" } }
            });
        }
        view.Military.ActiveBattles.Add(battle);
        return view;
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

    private static int CountBraces(string code)
    {
        int depth = 0;
        foreach (char c in code)
        {
            if (c == '{') depth++;
            else if (c == '}') depth--;
        }
        return depth;
    }

    private static void Assert(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException("SR05-MilAirOps assertion failed: " + message);
    }
}
