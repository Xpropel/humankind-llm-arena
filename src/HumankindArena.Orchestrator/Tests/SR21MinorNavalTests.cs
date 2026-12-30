using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

/// <summary>
/// SR-21 Live T147 P0 third-party battle reinforcement loan alert &amp; SF-21 guard tests:
/// - <c>ITurnToolHandler.BuildSimultaneousMidTurnAlertIfChanged</c> suppresses false
///   <c>OWN ARMY LOST ALERT</c> on both <c>Lender -&gt; Renter</c> loan-out (e.g. T148 E1 army 3625 -&gt; E3)
///   and post-battle return (E3 -&gt; E1), emitting <c>[3rd-party battle loan]</c> once instead,
///   while still flagging genuine lost armies and ambiguous duplicate contracts.
/// - <c>MapAndSettlementLiveDataHelpers.BuildCollectibleIndexByTile</c> (SF-21) fails closed when
///   <c>AISnapshots.World?.Tiles == null</c> instead of substituting <c>int.MaxValue</c>.
/// </summary>
public static class SR21MinorNavalTests
{
    public static void Register(Action<string, Action> run)
    {
        run("SR21-MN-1: Loan-out of 3rd-party battle reinforcement suppresses false OWN ARMY LOST ALERT (T148 E1 -> E3)", () =>
        {
            var e1Before = BuildView(seat: 1, turn: 148, armyGuid: 3625UL, col: 68, row: 18, str: 248m, unitCount: 7);
            var ctx = new ToolSessionContext(148, 1, new ArenaMatchConfig(), null!, null!, null!);
            ctx.SeedMidTurnAlertBaseline(e1Before);

            // T148 E1 seq 219 -> 224: engine loans army 3625 to ally E3 and records MercenaryInfoDto.
            var e1AfterLoan = BuildView(seat: 1, turn: 148, armyGuid: null, col: 0, row: 0, str: 0m, unitCount: 0);
            e1AfterLoan.Economy.MercenaryInfos.Add(new MercenaryInfoDto
            {
                ArmyGuid = 3625UL, LenderEmpireIndex = 1, RenterEmpireIndex = 3, OriginalLenderEmpireIndex = -1,
                NumberOfTurnRemaining = 1, TurnWhenRentingStarted = 148, BattleThirdPartyReinforcement = true
            });

            string loanAlert = ctx.BuildSimultaneousMidTurnAlertIfChanged(e1AfterLoan);
            Assert(loanAlert.Contains("[3rd-party battle loan]", StringComparison.Ordinal) &&
                   loanAlert.Contains("3625", StringComparison.Ordinal) &&
                   loanAlert.Contains("loaned to E3", StringComparison.Ordinal) &&
                   !loanAlert.Contains("OWN ARMY LOST ALERT", StringComparison.Ordinal),
                $"Expected [3rd-party battle loan] without OWN ARMY LOST ALERT:\n{loanAlert}");

            // Next poll with unchanged state must not re-fire alert spam.
            string repeat = ctx.BuildSimultaneousMidTurnAlertIfChanged(e1AfterLoan);
            Assert(!repeat.Contains("3rd-party battle loan", StringComparison.Ordinal) &&
                   !repeat.Contains("OWN ARMY LOST ALERT", StringComparison.Ordinal),
                $"Loan-out alert re-fired on subsequent poll:\n{repeat}");
        });

        run("SR21-MN-2: Post-battle return of borrowed reinforcement suppresses false OWN ARMY LOST ALERT (T148 E3 -> E1)", () =>
        {
            // E3 holds borrowed 3625 with active MercenaryInfoDto (Renter=3, Lender=1, BattleThirdPartyReinforcement=true).
            var e3Before = BuildView(seat: 3, turn: 148, armyGuid: 3625UL, col: 68, row: 18, str: 241m, unitCount: 7);
            e3Before.Economy.MercenaryInfos.Add(new MercenaryInfoDto
            {
                ArmyGuid = 3625UL, LenderEmpireIndex = 1, RenterEmpireIndex = 3, OriginalLenderEmpireIndex = -1,
                NumberOfTurnRemaining = 1, TurnWhenRentingStarted = 148, BattleThirdPartyReinforcement = true
            });
            var ctxVisible = new ToolSessionContext(148, 3, new ArenaMatchConfig(), null!, null!, null!);
            ctxVisible.SeedMidTurnAlertBaseline(e3Before);

            // Battle ends, MercenaryInfo row removed, 3625 visibly back under E1.
            var e3AfterVisible = BuildView(seat: 3, turn: 148, armyGuid: null, col: 0, row: 0, str: 0m, unitCount: 0);
            e3AfterVisible.Military.VisibleForeignArmies.Add(new ArmyCompleteState
            {
                ArmyGuid = 3625UL, OwnerEmpireIndex = 1, Column = 68, Row = 18
            });
            string visibleReturn = ctxVisible.BuildSimultaneousMidTurnAlertIfChanged(e3AfterVisible);
            Assert(visibleReturn.Contains("[3rd-party battle loan]", StringComparison.Ordinal) &&
                   visibleReturn.Contains("returned to lender E1", StringComparison.Ordinal) &&
                   !visibleReturn.Contains("OWN ARMY LOST ALERT", StringComparison.Ordinal),
                $"Visible post-battle return must emit [3rd-party battle loan] without false loss alert:\n{visibleReturn}");

            // Fogged post-battle return (not in VisibleForeignArmies) stays honest without false destruction alarm.
            var ctxFogged = new ToolSessionContext(148, 3, new ArenaMatchConfig(), null!, null!, null!);
            ctxFogged.SeedMidTurnAlertBaseline(e3Before);
            var e3AfterFogged = BuildView(seat: 3, turn: 148, armyGuid: null, col: 0, row: 0, str: 0m, unitCount: 0);
            string foggedReturn = ctxFogged.BuildSimultaneousMidTurnAlertIfChanged(e3AfterFogged);
            Assert(foggedReturn.Contains("[3rd-party battle loan]", StringComparison.Ordinal) &&
                   foggedReturn.Contains("check battle result to confirm survival", StringComparison.Ordinal) &&
                   !foggedReturn.Contains("OWN ARMY LOST ALERT", StringComparison.Ordinal),
                $"Fogged post-battle return must avoid both false death alarm and overclaiming survival:\n{foggedReturn}");
        });

        run("SR21-MN-3: True own army losses and ambiguous duplicate loan rows still fire OWN ARMY LOST ALERT", () =>
        {
            var e1Before = BuildView(seat: 1, turn: 148, armyGuid: 3625UL, col: 68, row: 18, str: 248m, unitCount: 7);
            e1Before.Military.OwnArmies.Add(new ArmyCompleteState
            {
                ArmyGuid = 9999UL, OwnerEmpireIndex = 1, Column = 10, Row = 10, CombatStrengthExact = 40m,
                Units = new List<UnitCompleteState> { new() { UnitGuid = 1UL } }
            });
            var ctx = new ToolSessionContext(148, 1, new ArenaMatchConfig(), null!, null!, null!);
            ctx.SeedMidTurnAlertBaseline(e1Before);

            var e1After = BuildView(seat: 1, turn: 148, armyGuid: null, col: 0, row: 0, str: 0m, unitCount: 0);
            e1After.Economy.MercenaryInfos.Add(new MercenaryInfoDto
            {
                ArmyGuid = 3625UL, LenderEmpireIndex = 1, RenterEmpireIndex = 3,
                NumberOfTurnRemaining = 1, TurnWhenRentingStarted = 148, BattleThirdPartyReinforcement = true
            });
            string mixed = ctx.BuildSimultaneousMidTurnAlertIfChanged(e1After);
            Assert(mixed.Contains("[3rd-party battle loan]", StringComparison.Ordinal) &&
                   mixed.Contains("3625", StringComparison.Ordinal) &&
                   mixed.Contains("OWN ARMY LOST ALERT", StringComparison.Ordinal) &&
                   mixed.Contains("9999", StringComparison.Ordinal),
                $"Mixed loan-out + real destruction must report both accurately:\n{mixed}");

            // Duplicate MercenaryInfoDto rows for same ArmyGuid must fail closed (never suppress loss alert).
            var dupCtx = new ToolSessionContext(148, 1, new ArenaMatchConfig(), null!, null!, null!);
            dupCtx.SeedMidTurnAlertBaseline(BuildView(seat: 1, turn: 148, armyGuid: 3625UL, col: 68, row: 18, str: 248m, unitCount: 7));
            var dupAfter = BuildView(seat: 1, turn: 148, armyGuid: null, col: 0, row: 0, str: 0m, unitCount: 0);
            dupAfter.Economy.MercenaryInfos.Add(new MercenaryInfoDto { ArmyGuid = 3625UL, LenderEmpireIndex = 1, RenterEmpireIndex = 3, BattleThirdPartyReinforcement = true });
            dupAfter.Economy.MercenaryInfos.Add(new MercenaryInfoDto { ArmyGuid = 3625UL, LenderEmpireIndex = 1, RenterEmpireIndex = 2, BattleThirdPartyReinforcement = true });
            string dupAlert = dupCtx.BuildSimultaneousMidTurnAlertIfChanged(dupAfter);
            Assert(dupAlert.Contains("OWN ARMY LOST ALERT", StringComparison.Ordinal) &&
                   !dupAlert.Contains("[3rd-party battle loan]", StringComparison.Ordinal),
                $"Ambiguous duplicate loan rows must fail closed and keep OWN ARMY LOST ALERT:\n{dupAlert}");
        });

        run("SR21-MN-4: SF-21 BuildCollectibleIndexByTile fails closed when World.Tiles is null + hygiene gate", () =>
        {
            string root = FindRepoRoot();
            string helpers = ReadRepo(root, "src/HumankindLLMBridge/Extractors/MapAndSettlementLiveDataHelpers.cs");
            int start = helpers.IndexOf("private static Dictionary<int, int> BuildCollectibleIndexByTile(", StringComparison.Ordinal);
            int end = helpers.IndexOf("private static void ExtractViewerMercenaryFacts(", StringComparison.Ordinal);
            Assert(start > 0 && end > start, "BuildCollectibleIndexByTile bounds not found.");
            string body = helpers.Substring(start, end - start);
            Assert(body.Contains("if (AISnapshots.World?.Tiles == null) return byTile;", StringComparison.Ordinal) &&
                   !body.Contains(": int.MaxValue;", StringComparison.Ordinal),
                "SF-21: BuildCollectibleIndexByTile must fail closed when AISnapshots.World?.Tiles is null.");

            var files = new (string Rel, int MaxLines)[]
            {
                ("src/HumankindArena.Orchestrator/Tools/ITurnToolHandler.cs", 1000),
                ("src/HumankindLLMBridge/Extractors/MapAndSettlementLiveDataHelpers.cs", 1000),
                ("src/HumankindArena.Orchestrator/Tests/SR21MinorNavalTests.cs", 1000)
            };
            foreach (var f in files)
            {
                string full = Path.Combine(root, f.Rel.Replace('/', Path.DirectorySeparatorChar));
                byte[] bytes = File.ReadAllBytes(full);
                Assert(!(bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF), f.Rel + " has UTF-8 BOM.");
                Assert(!bytes.Contains((byte)'\r'), f.Rel + " contains CR.");
                string text = Encoding.UTF8.GetString(bytes);
                int lines = CountLines(text);
                Assert(lines > 0 && lines <= f.MaxLines, $"{f.Rel} has {lines} lines (cap {f.MaxLines}).");
                string code = StripCommentsAndStrings(text);
                Assert(CountBraces(code) == 0, f.Rel + " has unbalanced braces.");
                Assert(!code.Contains(".GetValueOrDefault(", StringComparison.Ordinal) || f.Rel.EndsWith("ITurnToolHandler.cs", StringComparison.Ordinal),
                    f.Rel + " uses .GetValueOrDefault().");
                Assert(!text.Contains("sk-" + "st-", StringComparison.Ordinal), f.Rel + " contains secret prefix.");
            }
        });
    }

    private static EmpireCompleteHumanView BuildView(int seat, int turn, ulong? armyGuid, int col, int row, decimal str, int unitCount)
    {
        var view = new EmpireCompleteHumanView
        {
            Meta = new TurnMetaAndVictoryState
            {
                BridgeVersion = "0.6.20", GameId = "sr21-mn", LoadId = "sr21-l",
                EmpireIndex = seat, NumberOfMajorEmpires = 4, Turn = turn, SandboxFrame = 100, IsAlive = true
            },
            Economy = new EconomyAndResourcesState { UnitCollectionUpkeep = 0f },
            Military = new()
        };
        if (armyGuid is ulong id)
        {
            var units = new List<UnitCompleteState>();
            for (int i = 0; i < unitCount; i++) units.Add(new UnitCompleteState { UnitGuid = id * 10UL + (ulong)i });
            view.Military.OwnArmies.Add(new ArmyCompleteState
            {
                ArmyGuid = id, OwnerEmpireIndex = seat, Column = col, Row = row,
                CombatStrengthExact = str, Units = units
            });
        }
        return view;
    }

    private static string ReadRepo(string root, string rel) =>
        File.ReadAllText(Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar)), Encoding.UTF8);

    private static int CountLines(string text)
    {
        if (string.IsNullOrEmpty(text)) return 0;
        int count = text.Count(ch => ch == '\n');
        return text.EndsWith('\n') ? count : count + 1;
    }

    private static int CountBraces(string code)
    {
        int depth = 0;
        for (int i = 0; i < code.Length; i++)
        {
            if (code[i] == '{') depth++;
            else if (code[i] == '}') depth--;
        }
        return depth;
    }

    private static string StripCommentsAndStrings(string source) =>
        Regex.Replace(
            source,
            @"//[^\r\n]*|/\*.*?\*/|@""(?:""""|[^""])*""|""(?:\\.|[^""\\])*""|'(?:\\.|[^'\\])*'",
            string.Empty,
            RegexOptions.Singleline);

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

    private static void Assert(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException("SR21-MinorNaval assertion failed: " + message);
    }
}
