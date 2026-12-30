using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator;

/// <summary>
/// SR-16 Military &amp; Tactical tests covering the 53 remaining Military fields live-readiness audit:
/// - ArmyActionTime.Display surfaces OvertimeTurnsEstimatedAtStart (remaining/estimated) for Ransacking/Infiltrating.
/// - FormatRansacksAndInfiltrationsPanel and main military panel emit ActiveTradeTheftDto.ArmyGuid and TileIndex.
/// - Main military panel shares FormatNuclearStrikeMetadataSuffix (instigator-only OwnLauncherUnitId, IsFirst, IsFirstCapital, IsCanceled).
/// - Source pins confirm L1 torn-read guards, CutForest/Carrier/Stealth extraction, IsNextFrameOrder hooks, and hygiene/purity.
/// </summary>
public static class SR16MilTacticalTests
{
    public static void Register(Action<string, Action> run)
    {
        run("SR16-1: ArmyActionTime.Display surfaces OvertimeTurnsEstimatedAtStart for Ransacking/Infiltrating and omits when absent or sentinel", () =>
        {
            var view = MakeBaseView(seat: 1, turn: 420);
            var ransack = new ArmyCompleteState
            {
                ArmyGuid = 5001UL, OwnerEmpireIndex = 1, State = "Ransacking",
                OvertimeRemainingTurns = 3, OvertimeTurnsEstimatedAtStart = 5
            };
            Assert(ArmyActionTime.Display(view, ransack) == "3/5t left",
                $"Expected 3/5t left for Ransacking, got {ArmyActionTime.Display(view, ransack)}");

            var infil = new ArmyCompleteState
            {
                ArmyGuid = 5002UL, OwnerEmpireIndex = 1, State = "Infiltrating",
                OvertimeRemainingTurns = 2, OvertimeTurnsEstimatedAtStart = 4
            };
            Assert(ArmyActionTime.Display(view, infil) == "2/4t left",
                $"Expected 2/4t left for Infiltrating, got {ArmyActionTime.Display(view, infil)}");

            ransack.OvertimeTurnsEstimatedAtStart = null;
            Assert(ArmyActionTime.Display(view, ransack) == "3t left",
                "Missing OvertimeTurnsEstimatedAtStart must render remaining turns only.");

            ransack.OvertimeTurnsEstimatedAtStart = int.MaxValue;
            Assert(ArmyActionTime.Display(view, ransack) == "3t left",
                "Sentinel OvertimeTurnsEstimatedAtStart must not render.");
        });

        run("SR16-2: ActiveTradeTheftDto emits ArmyGuid and TileIndex on both dedicated ops panel and main military overview", () =>
        {
            var view = MakeBaseView(seat: 1, turn: 420);
            view.Military.ActiveTradeThefts.Add(new ActiveTradeTheftDto
            {
                AllocationVerified = true, ArmyGuid = 8801UL, StealerEmpireIndex = 1,
                TileIndex = 1445, Column = 5, Row = 12, SetupRemainingTurns = 2, IsStealing = true
            });
            view.Military.ActiveTradeThefts.Add(new ActiveTradeTheftDto
            {
                AllocationVerified = true, ArmyGuid = null, StealerEmpireIndex = 1,
                TileIndex = 1446, Column = 6, Row = 12, SetupRemainingTurns = 1, IsStealing = false
            });

            string ops = EnginePanelInspector.FormatRansacksAndInfiltrationsPanel(view);
            Assert(ops.Contains("Army `8801` Stealer=E1 @ (5,12) [tile 1445]", StringComparison.Ordinal) &&
                   ops.Contains("- Stealer=E1 @ (6,12) [tile 1446]", StringComparison.Ordinal),
                $"Ops panel missing TradeTheft ArmyGuid/TileIndex:\n{ops}");

            string main = EnginePanelInspector.InspectPanel(view, "military", null);
            Assert(main.Contains("Army `8801` Stealer=E1 @ (5,12) [tile 1445]", StringComparison.Ordinal) &&
                   main.Contains("- Stealer=E1 @ (6,12) [tile 1446]", StringComparison.Ordinal),
                $"Main military panel missing TradeTheft ArmyGuid/TileIndex:\n{main}");
        });

        run("SR16-3: Main military panel emits instigator-only NuclearStrike metadata via shared FormatNuclearStrikeMetadataSuffix", () =>
        {
            var instigatorView = MakeBaseView(seat: 1, turn: 420);
            instigatorView.Military.ActiveNuclearStrikes.Add(new NuclearStrikeDto
            {
                InstigatorEmpireIndex = 1, TargetEmpireIndex = 2,
                TargetTileIndex = 758, TargetColumn = 38, TargetRow = 6,
                Radius = 2, TurnLaunched = 420, TurnToTrigger = 421,
                OwnLauncherUnitGuid = 9901UL, IsFirst = true, IsFirstCapital = false, IsCanceled = false
            });
            string ownMain = EnginePanelInspector.InspectPanel(instigatorView, "military", null);
            Assert(ownMain.Contains("OwnLauncherUnitId=`9901`", StringComparison.Ordinal) &&
                   ownMain.Contains("IsFirst=`True`", StringComparison.Ordinal) &&
                   ownMain.Contains("IsFirstCapital=`False`", StringComparison.Ordinal) &&
                   ownMain.Contains("IsCanceled=`False`", StringComparison.Ordinal),
                $"Instigator main military panel dropped nuclear metadata:\n{ownMain}");

            var targetView = MakeBaseView(seat: 2, turn: 420);
            targetView.Military.ActiveNuclearStrikes.Add(new NuclearStrikeDto
            {
                InstigatorEmpireIndex = 1, TargetEmpireIndex = 2,
                TargetTileIndex = 758, TargetColumn = 38, TargetRow = 6,
                Radius = 2, TurnLaunched = 420, TurnToTrigger = 421,
                OwnLauncherUnitGuid = 9901UL, IsFirst = true, IsFirstCapital = false, IsCanceled = false
            });
            string targetMain = EnginePanelInspector.InspectPanel(targetView, "military", null);
            Assert(!targetMain.Contains("OwnLauncherUnitId", StringComparison.Ordinal) &&
                   !targetMain.Contains("9901", StringComparison.Ordinal) &&
                   targetMain.Contains("IsFirst=`True`", StringComparison.Ordinal),
                $"Target main military panel must never leak OwnLauncherUnitGuid:\n{targetMain}");
        });

        run("SR16-4: 53-field live-readiness extractor/action_views pins and touched-file hygiene/purity", () =>
        {
            string root = FindRepoRoot();
            string combatProps = File.ReadAllText(Path.Combine(root, "src", "HumankindLLMBridge", "Extractors", "MilitaryAndCombatExtractor.CombatProps.cs"), Encoding.UTF8);
            Assert(combatProps.Contains("ExtractActiveRansacksAndInfiltrations", StringComparison.Ordinal) &&
                   combatProps.Contains("ExtractOwnTradeThefts", StringComparison.Ordinal) &&
                   combatProps.Contains("PoolAllocator<RansackInfo>", StringComparison.Ordinal) &&
                   combatProps.Contains("PoolAllocator<StealingTradeInfo>", StringComparison.Ordinal) &&
                   combatProps.Contains("pool.Frame == frame", StringComparison.Ordinal),
                "CombatProps must keep L1 torn-read guarded Ransack and TradeTheft extraction.");

            string milExt = File.ReadAllText(Path.Combine(root, "src", "HumankindLLMBridge", "Extractors", "MilitaryAndCombatExtractor.cs"), Encoding.UTF8);
            Assert(milExt.Contains("ExtractActiveNuclearStrikes", StringComparison.Ordinal) &&
                   milExt.Contains("PoolAllocator<Amplitude.Mercury.Interop.NuclearStrikeInfo>", StringComparison.Ordinal) &&
                   milExt.Contains("TryReadOwnCutForestFromSim(viewerEmpire.EmpireIndex, dto);", StringComparison.Ordinal) &&
                   milExt.Contains("sqDto.OwnCarrierArmyGuid = carrier.SimulationEntityGUID;", StringComparison.Ordinal) &&
                   milExt.Contains("OwnTurnsToDepleteStealth = isOwnSq ? NativeValue.FiniteTurns(sq.NumberOfTurnBeforeStealthDepleted) : null", StringComparison.Ordinal),
                "MilitaryAndCombatExtractor must keep L1 Nuclear, CutForest, Carrier, and Stealth extraction.");

            string handler = File.ReadAllText(Path.Combine(root, "src", "HumankindArena.Orchestrator", "Tools", "Simulation", "SimulationOrderToolHandler.cs"), Encoding.UTF8);
            Assert(handler.Contains("IsNextFrameOrder", StringComparison.Ordinal) &&
                   handler.Contains("\"ransack_tile\"", StringComparison.Ordinal) &&
                   handler.Contains("\"cut_forest\"", StringComparison.Ordinal) &&
                   handler.Contains("\"rent_mercenary_army\"", StringComparison.Ordinal) &&
                   handler.Contains("EntityRename.Action", StringComparison.Ordinal) &&
                   handler.Contains("FieldOperationRules.Covered(actionType)", StringComparison.Ordinal),
                "SimulationOrderToolHandler must cover all SR-16 Military field triggers in IsNextFrameOrder.");

            CheckFile(Path.Combine(root, "src", "HumankindArena.CliHost", "Panels", "ArmyActionTime.cs"), 200, expectCrlf: false);
            CheckFile(Path.Combine(root, "src", "HumankindArena.CliHost", "Panels", "MilitaryAndDiplomacyPanels.ArmyActions.cs"), 970, expectCrlf: false);
            CheckFile(Path.Combine(root, "src", "HumankindArena.CliHost", "Panels", "MilitaryAndDiplomacyPanels.Squadron.cs"), 970, expectCrlf: false);
            CheckFile(Path.Combine(root, "src", "HumankindArena.CliHost", "Panels", "MilitaryAndDiplomacyPanels.cs"), 945, expectCrlf: true);
            CheckFile(Path.Combine(root, "src", "HumankindArena.Orchestrator", "Tests", "SR16MilTacticalTests.cs"), 1000, expectCrlf: false);
        });
    }

    private static EmpireCompleteHumanView MakeBaseView(int seat, int turn) => new()
    {
        Meta = new TurnMetaAndVictoryState
        {
            GameId = "sr16-game", LoadId = "sr16-load", EmpireIndex = seat, Turn = turn,
            SandboxFrame = 500, BridgeVersion = ArenaRelease.Current, IsAlive = true,
            WorldWidth = 120, WorldHeight = 60, NumberOfMajorEmpires = 4
        },
        Map = new MapVisionState { HexTilesIncluded = true, TotalWorldTiles = 7200 },
        Military = new MilitaryCompleteState()
    };

    private static void CheckFile(string path, int maxLines, bool expectCrlf)
    {
        byte[] bytes = File.ReadAllBytes(path);
        Assert(!(bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF),
            $"{Path.GetFileName(path)} must not have a UTF-8 BOM.");
        string text = Encoding.UTF8.GetString(bytes);
        int crlf = Regex.Matches(text, "\r\n").Count;
        int lf = Regex.Matches(text, "\n").Count;
        Assert(expectCrlf ? crlf == lf && crlf > 0 : crlf == 0,
            $"{Path.GetFileName(path)} EOL mismatch (crlf={crlf}, lf={lf}, expectCrlf={expectCrlf}).");
        int lineCount = text.Split('\n').Length - (text.EndsWith("\n", StringComparison.Ordinal) ? 1 : 0);
        Assert(lineCount <= maxLines, $"{Path.GetFileName(path)} has {lineCount} lines (cap {maxLines}).");
        string code = StripCommentsAndStrings(text);
        Assert(CountBraces(code) == 0, $"{Path.GetFileName(path)} has unbalanced braces.");
        Assert(!Regex.IsMatch(code, @"\?\?\s*0\b") &&
               !Regex.IsMatch(code, @"\?\?\s*int\.MaxValue\b") &&
               !Regex.IsMatch(code, @"\bcatch\s*\{\s*\}"),
            $"{Path.GetFileName(path)} violates strict fallback purity.");
    }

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
            throw new InvalidOperationException("SR16-MilTactical assertion failed: " + message);
    }
}
