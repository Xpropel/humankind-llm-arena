using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

/// <summary>
/// SR-20 semantic fallback closure suite for city/economy/territory ownership:
/// - SR20-CE-1 (SF-13): TerritoryEvidence fails closed on null/non-empty UnavailableSections, null settlement rows,
///   duplicate GUIDs, and null AttachedTerritoryIndices across both live and pre-0.6.19 paths, while confirming valid attach.
/// - SR20-CE-2 (SF-17): SettlementDynamics.FormatBeingStolenAlert filters -1 and int.MaxValue legacy timers cleanly.
/// - SR20-CE-3 (SF-22/SF-23): CityBuildMenuFormatters, MapCityLens, and EconomyAndTradePanels close B09/global-modifier
///   wording gaps and document the legacy ComputeTotalForeignTradeUpkeep -1f sentinel.
/// - SR20-CE-4: Line caps, EOL integrity, zero BOM, balanced braces, and strict-gate purity across all touched files.
/// </summary>
public static class SR20CityEconTests
{
    public static void Register(Action<string, Action> run)
    {
        run("SR20-CE-1 (SF-13): TerritoryEvidence fails closed on incomplete/corrupt snapshots and confirms valid attach", () =>
        {
            const BindingFlags flags = BindingFlags.Static | BindingFlags.NonPublic;
            var method = typeof(SimulationOrderToolHandler).GetMethod("TerritoryEvidence", flags)!;

            EmpireCompleteHumanView MakeView(int frame, string version, bool attached)
            {
                var settlements = new List<SettlementCompleteState>
                {
                    new SettlementCompleteState
                    {
                        SettlementGuid = 100UL,
                        Status = "City",
                        MainTerritoryIndex = 1,
                        AttachedTerritoryIndices = attached ? new List<int> { 1, 5 } : new List<int> { 1 },
                        StabilityTarget = 75f
                    }
                };
                if (!attached)
                {
                    settlements.Add(new SettlementCompleteState
                    {
                        SettlementGuid = 200UL,
                        Status = "Camp",
                        MainTerritoryIndex = 5,
                        AttachedTerritoryIndices = new List<int> { 5 }
                    });
                }
                return new EmpireCompleteHumanView
                {
                    Meta = new TurnMetaAndVictoryState
                    {
                        EmpireIndex = 0, Turn = 10, SandboxFrame = frame,
                        GameId = "g1", LoadId = "l1", BridgeVersion = version,
                        WorldWidth = 20, WorldHeight = 20
                    },
                    UnavailableSections = new List<string>(),
                    Settlements = settlements
                };
            }

            var cmd = new GameActionCommandDto
            {
                ActionId = "att-1",
                ActionType = "attach_territory_to_city",
                Parameters = new Dictionary<string, string>
                {
                    ["citySettlementGuid"] = "100",
                    ["campSettlementGuid"] = "200",
                    ["territoryIndex"] = "5"
                }
            };
            var ticket = new GameActionResultDto
            {
                ActionId = "att-1",
                ActionType = "attach_territory_to_city",
                OrderType = "OrderAttachTerritoryToCity",
                Succeeded = true,
                OrderResponse = "Valid",
                PostOrderResponse = "Valid"
            };

            (OrderOutcomeKind Outcome, string Feedback)? Invoke(EmpireCompleteHumanView before, EmpireCompleteHumanView after) =>
                ((OrderOutcomeKind Outcome, string Feedback)?)method.Invoke(null, new object[] { "attach_territory_to_city", cmd, ticket, before, after });

            var ok = Invoke(MakeView(1, "0.6.20", attached: false), MakeView(2, "0.6.20", attached: true));
            Assert(ok.HasValue && ok.Value.Outcome == OrderOutcomeKind.Applied, $"Valid attach must confirm Applied, got {ok}.");

            var afterMissing = MakeView(2, "0.6.20", attached: true);
            afterMissing.UnavailableSections = new List<string> { "Settlements" };
            var blockedNonEmpty = Invoke(MakeView(1, "0.6.20", attached: false), afterMissing);
            Assert(blockedNonEmpty.HasValue && blockedNonEmpty.Value.Outcome == OrderOutcomeKind.PendingOrUnverified,
                "Non-empty after.UnavailableSections must stay PendingOrUnverified.");

            var beforeNull = MakeView(1, "0.6.20", attached: false);
            beforeNull.UnavailableSections = null!;
            var blockedBeforeNull = Invoke(beforeNull, MakeView(2, "0.6.20", attached: true));
            Assert(blockedBeforeNull.HasValue && blockedBeforeNull.Value.Outcome == OrderOutcomeKind.PendingOrUnverified,
                "Null before.UnavailableSections must stay PendingOrUnverified.");

            var afterNull = MakeView(2, "0.6.20", attached: true);
            afterNull.UnavailableSections = null!;
            var blockedAfterNull = Invoke(MakeView(1, "0.6.20", attached: false), afterNull);
            Assert(blockedAfterNull.HasValue && blockedAfterNull.Value.Outcome == OrderOutcomeKind.PendingOrUnverified,
                "Null after.UnavailableSections must stay PendingOrUnverified.");

            var afterNullRow = MakeView(2, "0.6.20", attached: true);
            afterNullRow.Settlements.Add(null!);
            var blockedNullRow = Invoke(MakeView(1, "0.6.20", attached: false), afterNullRow);
            Assert(blockedNullRow.HasValue && blockedNullRow.Value.Outcome == OrderOutcomeKind.PendingOrUnverified,
                "Null settlement row in after must stay PendingOrUnverified.");

            var beforeDup = MakeView(1, "0.6.18", attached: false);
            beforeDup.Settlements.Add(new SettlementCompleteState { SettlementGuid = 200UL, Status = "Camp", MainTerritoryIndex = 5 });
            var blockedDup = Invoke(beforeDup, MakeView(2, "0.6.18", attached: true));
            Assert(blockedDup.HasValue && blockedDup.Value.Outcome == OrderOutcomeKind.PendingOrUnverified,
                "Duplicate camp GUID must stay PendingOrUnverified even on pre-0.6.19 protocol.");

            var afterNullTerrs = MakeView(2, "0.6.18", attached: true);
            afterNullTerrs.Settlements[0].AttachedTerritoryIndices = null!;
            var blockedNullTerrs = Invoke(MakeView(1, "0.6.18", attached: false), afterNullTerrs);
            Assert(blockedNullTerrs.HasValue && blockedNullTerrs.Value.Outcome == OrderOutcomeKind.PendingOrUnverified,
                "Null AttachedTerritoryIndices must stay PendingOrUnverified without throwing.");
        });

        run("SR20-CE-2 (SF-17): FormatBeingStolenAlert guards -1 and int.MaxValue legacy steal timers cleanly", () =>
        {
            var neg = new SettlementCompleteState
            {
                SettlementGuid = 10UL, Status = "City", IsActivelyBeingStolen = true,
                ActiveTerritorySteals = new List<ActiveTerritoryStealDto>
                {
                    new ActiveTerritoryStealDto { TerritoryIndex = 4, RemainingTurns = -1, TotalTurns = 5 }
                }
            };
            string negText = EnginePanelInspector.FormatBeingStolenAlert(neg);
            Assert(!negText.Contains("-1", StringComparison.Ordinal) && negText.Contains("remaining turns unknown", StringComparison.Ordinal),
                $"Negative legacy steal timer must not leak -1: {negText}");

            var perm = new SettlementCompleteState
            {
                SettlementGuid = 10UL, Status = "City", IsActivelyBeingStolen = true,
                ActiveTerritorySteals = new List<ActiveTerritoryStealDto>
                {
                    new ActiveTerritoryStealDto { TerritoryIndex = 4, RemainingTurns = int.MaxValue, TotalTurns = int.MaxValue }
                }
            };
            string permText = EnginePanelInspector.FormatBeingStolenAlert(perm);
            Assert(!permText.Contains("2147483647", StringComparison.Ordinal) && permText.Contains("permanent", StringComparison.Ordinal),
                $"int.MaxValue legacy steal timer must render permanent: {permText}");

            var badTotal = new SettlementCompleteState
            {
                SettlementGuid = 10UL, Status = "City", IsActivelyBeingStolen = true,
                ActiveStealRemainingTurns = 3, ActiveStealTotalTurns = int.MaxValue
            };
            string badTotalText = EnginePanelInspector.FormatBeingStolenAlert(badTotal);
            Assert(badTotalText.Contains("3 turns left", StringComparison.Ordinal) && !badTotalText.Contains("2147483647", StringComparison.Ordinal),
                $"int.MaxValue total must be omitted: {badTotalText}");

            var normal = new SettlementCompleteState
            {
                SettlementGuid = 10UL, Status = "City", IsActivelyBeingStolen = true,
                ActiveStealRemainingTurns = 3, ActiveStealTotalTurns = 5
            };
            string normalText = EnginePanelInspector.FormatBeingStolenAlert(normal);
            Assert(normalText.Contains("3/5 turns left", StringComparison.Ordinal),
                $"Normal finite steal timer must remain intact: {normalText}");
        });

        run("SR20-CE-3 (SF-22/SF-23): CityBuildMenuFormatters, MapCityLens, and EconomyAndTradePanels wording pins", () =>
        {
            string root = FindRepoRoot();
            string cbmf = File.ReadAllText(Path.Combine(root, "src/HumankindArena.CliHost/Panels/CityBuildMenuFormatters.cs"));
            string lens = File.ReadAllText(Path.Combine(root, "src/HumankindArena.CliHost/Map/MapCityLens.cs"));
            string econ = File.ReadAllText(Path.Combine(root, "src/HumankindArena.CliHost/Panels/EconomyAndTradePanels.cs"));
            Assert(!cbmf.Contains("for exact `EngineNetDelta`", StringComparison.Ordinal) &&
                   cbmf.Contains("otherwise overlapping component yields only", StringComparison.Ordinal),
                "CityBuildMenuFormatters must qualify EngineNetDelta/NativeNetDelta availability.");
            Assert(lens.Contains("excluding empire-wide/global modifiers", StringComparison.Ordinal),
                "MapCityLens placement rules line must carry the local-vs-global caveat.");
            Assert(econ.Contains("native unknown sentinel, NOT income", StringComparison.Ordinal) &&
                   econ.Contains("ExactTotalTradeUpkeep", StringComparison.Ordinal),
                "EconomyAndTradePanels must document the legacy ComputeTotalForeignTradeUpkeep -1f sentinel.");
        });

        run("SR20-CE-4: Touched SR-20 files pass line-cap, EOL, zero-BOM, brace, and strict-gate purity checks", () =>
        {
            string root = FindRepoRoot();
            var files = new[]
            {
                ("src/HumankindArena.Orchestrator/Tools/Simulation/Diffs/TerritoryEvidence.cs", 1000, 4, true),
                ("src/HumankindArena.CliHost/Panels/SettlementDynamics.cs", 1000, 0, true),
                ("src/HumankindArena.CliHost/Panels/CityBuildMenuFormatters.cs", 1000, 0, true),
                ("src/HumankindArena.CliHost/Map/MapCityLens.cs", 860, 0, true),
                ("src/HumankindArena.CliHost/Panels/EconomyAndTradePanels.cs", 1000, 0, false),
                ("src/HumankindArena.Orchestrator/Tests/SR20CityEconTests.cs", 1000, 0, true)
            };
            foreach (var (rel, cap, maxGvod, requireLf) in files)
            {
                string full = Path.Combine(root, rel);
                byte[] bytes = File.ReadAllBytes(full);
                Assert(!(bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF), $"{rel} must not contain UTF-8 BOM.");
                string raw = File.ReadAllText(full);
                if (requireLf) Assert(!raw.Contains('\r'), $"{rel} must remain pure LF.");
                int count = raw.Split('\n').Length - (raw.EndsWith("\n", StringComparison.Ordinal) ? 1 : 0);
                Assert(count <= cap, $"{rel} exceeded line cap: {count}/{cap}.");
                string code = StripCommentsAndStrings(raw);
                Assert(code.Count(c => c == '{') == code.Count(c => c == '}'), $"{rel} has unbalanced braces.");
                Assert(!Regex.IsMatch(code, @"\?\?\s*0(?:\b|m|f|d|L|UL)", RegexOptions.CultureInvariant), $"{rel} contains forbidden null-coalesce zero.");
                Assert(!Regex.IsMatch(code, @"\bcatch\s*(?:\([^)]*\))?\s*\{\s*\}", RegexOptions.CultureInvariant), $"{rel} contains forbidden empty catch.");
                int gvod = Regex.Matches(code, @"\.GetValueOrDefault\(", RegexOptions.CultureInvariant).Count;
                Assert(gvod <= maxGvod, $"{rel} GetValueOrDefault count regressed: {gvod} > {maxGvod}.");
            }
        });
    }

    private static string StripCommentsAndStrings(string source) =>
        Regex.Replace(
            source,
            @"//[^\r\n]*|/\*.*?\*/|@""(?:""""|[^""])*""|""(?:\\.|[^""\\])*""|'(?:\\.|[^'\\])*'",
            string.Empty,
            RegexOptions.Singleline);

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "HumankindLLMArena.sln")))
                return dir.FullName;
            dir = dir.Parent;
        }
        throw new DirectoryNotFoundException("Could not locate HumankindLLMArena.sln.");
    }

    private static void Assert(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException("SR20CityEconTests assertion failed: " + message);
    }
}
