using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator;

/// <summary>
/// SR-07 Era 0->2 / rules progression suite (BF#4 / SR-09 IL):
/// - SR07-1: stability_revolution exposes the exact IL-verified TurnEndPass_CollectMoney predicate
///   (GainMoney(MoneyNet) first, then MoneyStock &lt; 0 — NOT MoneyNet &lt; 0 — and reset iff MoneyStock &gt;= 0).
/// - SR07-2: BF#4 positive-net negative-stock scenario surfaces live streak, projected post-income stock,
///   BaseDescriptors["Bankrupt"], and observed city GameEffect_MajorEmpire_Bankrupt gains (including st == null).
/// - SR07-3: Fail-closed edge cases: null/unknown fields, Economy unavailable, cross-seat liveRules isolation,
///   non-City Camp / Guid 0 filtering, non-negative stock states, captured-city tag, null gain, and offline rules == null.
/// - SR07-4: Line caps, pure LF, zero UTF-8 BOM, lexical brace balance, strict-gate purity, and single-section wiring.
/// </summary>
public static class SR07EarlyProgressTests
{
    public static void Register(Action<string, Action> run)
    {
        run("SR07-1: stability_revolution states exact IL-verified MoneyStock < 0 bankruptcy predicate", () =>
        {
            var view = BuildBaseView(empireIndex: 2, turn: 254, frame: 900);
            var rules = BuildBaseRules("sr07-game", "load-1", turn: 254, frame: 900);
            string panel = CurrentRulesPanel.Format(view, rules, null, "stability_revolution");

            Assert(panel.Contains("### Money Deficit & Bankruptcy Predicate", StringComparison.Ordinal),
                "Missing bankruptcy predicate heading.");
            Assert(panel.Contains("DepartmentOfTheTreasury.TurnEndPass_CollectMoney", StringComparison.Ordinal),
                "Missing TurnEndPass_CollectMoney provenance.");
            Assert(panel.Contains("GainMoney(MoneyNet)", StringComparison.Ordinal) &&
                   panel.Contains("MoneyStock < 0", StringComparison.Ordinal) &&
                   panel.Contains("NOT `MoneyNet < 0`", StringComparison.Ordinal),
                "Missing exact post-income MoneyStock < 0 vs MoneyNet < 0 distinction.");
            Assert(panel.Contains("GameEffect_MajorEmpire_Bankrupt", StringComparison.Ordinal) &&
                   panel.Contains("BankrupcyStartedNotificationData", StringComparison.Ordinal) &&
                   panel.Contains("ConsecutiveTurnEndedInMoneyDeficit", StringComparison.Ordinal) &&
                   panel.Contains("MoneyStock >= 0", StringComparison.Ordinal),
                "Missing descriptor, notification, streak counter, or >= 0 reset rule.");
            Assert(!panel.Contains("-1 Stability per", StringComparison.OrdinalIgnoreCase),
                "Must not hardcode an unverified per-turn stability penalty rate.");
        });

        run("SR07-2: BF#4 positive-net negative-stock surfaces live streak, projection, descriptor, and city effects", () =>
        {
            var view = BuildBaseView(empireIndex: 2, turn: 254, frame: 900);
            view.Economy.MoneyStockExact = -15109m;
            view.Economy.MoneyStock = -15109f;
            view.Economy.MoneyNetExact = 478m;
            view.Economy.MoneyNet = 478f;
            view.Economy.ConsecutiveTurnsInMoneyDeficit = 80; // overridden by matching liveRules = 81
            view.Settlements.Add(new SettlementCompleteState
            {
                SettlementGuid = 19181,
                Name = "Brasilia",
                Status = "City",
                StabilityBreakdown = new List<PropertyBreakdownLineDto>
                {
                    new() { DescriptorName = "GameEffect_MajorEmpire_Bankrupt", Label = "Bankrupt", GainExact = -81m }
                }
            });
            view.Settlements.Add(new SettlementCompleteState
            {
                SettlementGuid = 939,
                Name = "Byblos",
                Status = "City",
                StabilityBreakdown = new List<PropertyBreakdownLineDto>
                {
                    new() { Label = "GameEffect_MajorEmpire_Bankrupt", Gain = -81f }
                }
            });
            var rules = BuildBaseRules("sr07-game", "load-1", turn: 254, frame: 900);
            rules.StabilityAndRevolution!.BaseDescriptors["Bankrupt"] = new List<string>
            {
                "GameEffect_MajorEmpire_Bankrupt: Stability scaled by ConsecutiveTurnEndedInMoneyDeficit"
            };
            var live = BuildLiveRules("sr07-game", "load-1", turn: 254, frame: 900, empireIndex: 2, streak: 81m);

            string panel = CurrentRulesPanel.Format(view, rules, live, "stability_revolution");
            Assert(panel.Contains("MoneyStock=-15109.0", StringComparison.Ordinal) &&
                   panel.Contains("MoneyNet=+478.0/t", StringComparison.Ordinal) &&
                   panel.Contains("ProjectedPostIncome=-14631.0", StringComparison.Ordinal) &&
                   panel.Contains("ConsecutiveTurnEndedInMoneyDeficit=81t", StringComparison.Ordinal),
                "Missing live BF#4 stock, net, projection, or overridden liveRules streak:\n" + panel);
            Assert(panel.Contains("streak active; keeps accruing while post-income MoneyStock < 0", StringComparison.Ordinal),
                "Missing active-streak status warning for positive-net negative-stock empire.");
            Assert(panel.Contains("Live descriptor rule: Bankrupt: GameEffect_MajorEmpire_Bankrupt: Stability scaled by ConsecutiveTurnEndedInMoneyDeficit", StringComparison.Ordinal),
                "Missing BaseDescriptors[\"Bankrupt\"] rule line.");
            Assert(panel.Contains("#19181 -81", StringComparison.Ordinal) &&
                   panel.Contains("#939 -81", StringComparison.Ordinal),
                "Missing observed city bankruptcy stability entries:\n" + panel);

            // st == null still emits the bankruptcy predicate and live state.
            rules.StabilityAndRevolution = null;
            string noSt = CurrentRulesPanel.Format(view, rules, live, "stability_revolution");
            Assert(noSt.Contains("Stability & revolution rules unavailable.", StringComparison.Ordinal) &&
                   noSt.Contains("### Money Deficit & Bankruptcy Predicate", StringComparison.Ordinal) &&
                   noSt.Contains("ConsecutiveTurnEndedInMoneyDeficit=81t", StringComparison.Ordinal) &&
                   noSt.Contains("not reported in BaseDescriptors.", StringComparison.Ordinal),
                "st == null path must still emit bankruptcy predicate and mark descriptor unreported.");
        });

        run("SR07-3: Fail-closed unknowns, Economy unavailable, cross-seat isolation, Camp/Guid0 filter, and states", () =>
        {
            var rules = BuildBaseRules("sr07-game", "load-1", turn: 254, frame: 900);

            // Missing values stay unknown (no invented 0 / -1).
            var emptyView = BuildBaseView(empireIndex: 2, turn: 254, frame: 900);
            emptyView.Economy.MoneyStockExact = null;
            emptyView.Economy.MoneyStock = null;
            emptyView.Economy.MoneyNetExact = null;
            emptyView.Economy.MoneyNet = null;
            emptyView.Economy.ConsecutiveTurnsInMoneyDeficit = null;
            string emptyPanel = CurrentRulesPanel.Format(emptyView, rules, null, "stability_revolution");
            Assert(emptyPanel.Contains("MoneyStock=unknown | MoneyNet=unknown/t | ProjectedPostIncome=unknown | ConsecutiveTurnEndedInMoneyDeficit=unknown | Status=unknown", StringComparison.Ordinal),
                "Missing money readings must remain unknown:\n" + emptyPanel);
            Assert(emptyPanel.Contains("not reported in BaseDescriptors.", StringComparison.Ordinal) &&
                   emptyPanel.Contains("no controlled cities to inspect", StringComparison.Ordinal),
                "Missing descriptors/cities must fail closed without inventing defaults.");

            // Cross-seat liveRules must never leak.
            var foreignLive = BuildLiveRules("sr07-game", "load-1", turn: 254, frame: 900, empireIndex: 1, streak: 999m);
            string isolatedPanel = CurrentRulesPanel.Format(emptyView, rules, foreignLive, "stability_revolution");
            Assert(!isolatedPanel.Contains("999", StringComparison.Ordinal) &&
                   isolatedPanel.Contains("ConsecutiveTurnEndedInMoneyDeficit=unknown", StringComparison.Ordinal),
                "Cross-seat liveRules leaked streak into viewer panel:\n" + isolatedPanel);

            // Economy unavailable withholds stale readings.
            var unavailView = BuildBaseView(empireIndex: 2, turn: 254, frame: 900);
            unavailView.Economy.MoneyStockExact = -500m;
            unavailView.Economy.MoneyNetExact = -10m;
            unavailView.Economy.ConsecutiveTurnsInMoneyDeficit = 12;
            unavailView.UnavailableSections.Add("Economy");
            string unavailPanel = CurrentRulesPanel.Format(unavailView, rules, null, "stability_revolution");
            Assert(!unavailPanel.Contains("-500", StringComparison.Ordinal) &&
                   !unavailPanel.Contains("12t", StringComparison.Ordinal) &&
                   unavailPanel.Contains("MoneyStock=unknown", StringComparison.Ordinal),
                "Unavailable Economy section leaked stale money readings.");

            // Camp, Guid 0, captured city, and null breakdown gain handling.
            var filterView = BuildBaseView(empireIndex: 2, turn: 254, frame: 900);
            filterView.Economy.MoneyStockExact = -10m;
            filterView.Economy.MoneyNetExact = 2m;
            filterView.Economy.ConsecutiveTurnsInMoneyDeficit = 0;
            filterView.Settlements.Add(new SettlementCompleteState
            {
                SettlementGuid = 500,
                Name = "OutpostCamp",
                Status = "Camp",
                StabilityBreakdown = new List<PropertyBreakdownLineDto>
                {
                    new() { DescriptorName = "GameEffect_MajorEmpire_Bankrupt", GainExact = -77m }
                }
            });
            filterView.Settlements.Add(new SettlementCompleteState
            {
                SettlementGuid = 0,
                Name = "ZeroGuid",
                Status = "City",
                StabilityBreakdown = new List<PropertyBreakdownLineDto>
                {
                    new() { DescriptorName = "GameEffect_MajorEmpire_Bankrupt", GainExact = -66m }
                }
            });
            filterView.Settlements.Add(new SettlementCompleteState
            {
                SettlementGuid = 701,
                Name = "CapCity",
                Status = "City",
                CityFlags = "Captured",
                StabilityBreakdown = new List<PropertyBreakdownLineDto>
                {
                    new() { DescriptorName = "GameEffect_MajorEmpire_Bankrupt", GainExact = null, Gain = null }
                }
            });
            string filterPanel = CurrentRulesPanel.Format(filterView, rules, null, "stability_revolution");
            Assert(!filterPanel.Contains("-77", StringComparison.Ordinal) &&
                   !filterPanel.Contains("-66", StringComparison.Ordinal) &&
                   filterPanel.Contains("#701 [captured] unknown", StringComparison.Ordinal) &&
                   filterPanel.Contains("next turn-end with MoneyStock < 0 starts GameEffect_MajorEmpire_Bankrupt", StringComparison.Ordinal),
                "Filtering/captured/null-gain/streak-0 behavior mismatch:\n" + filterPanel);

            // Non-negative stock with streak 0 vs streak > 0.
            filterView.Economy.MoneyStockExact = 100m;
            filterView.Economy.ConsecutiveTurnsInMoneyDeficit = 0;
            Assert(CurrentRulesPanel.Format(filterView, rules, null, "stability_revolution")
                       .Contains("non-negative stock (not in money deficit)", StringComparison.Ordinal),
                "Non-negative stock with streak 0 must not claim money deficit.");
            filterView.Economy.ConsecutiveTurnsInMoneyDeficit = 4;
            Assert(CurrentRulesPanel.Format(filterView, rules, null, "stability_revolution")
                       .Contains("non-negative stock (prior deficit streak still recorded until turn-end with MoneyStock >= 0)", StringComparison.Ordinal),
                "Non-negative stock with streak > 0 must explain prior deficit streak.");

            // Offline rules == null preserves UnavailableSectionNotice contract.
            string offline = CurrentRulesPanel.Format(filterView, null, null, "stability_revolution");
            Assert(offline.Contains("Live match rulebook snapshot is unavailable", StringComparison.Ordinal),
                "Offline rules == null must preserve UnavailableSectionNotice.");
        });

        run("SR07-4: Line caps, LF/no-BOM, lexical brace balance, strict-gate purity, and scoped wiring", () =>
        {
            var caps = new (string Rel, int MaxLines)[]
            {
                ("src/HumankindArena.CliHost/Panels/CurrentRulesPanel.cs", 900),
                ("src/HumankindArena.CliHost/Panels/CurrentRulesPanel.Sections.cs", 890),
                ("src/HumankindArena.CliHost/Panels/CurrentRulesPanel.Bankruptcy.cs", 150),
                ("src/HumankindArena.Orchestrator/Tests/SR07EarlyProgressTests.cs", 1000)
            };
            string root = FindRepoRoot();
            string secretPrefix = "sk-" + "st-";
            string nullZeroFallback = "??" + " 0";
            string nullMaxFallback = "??" + " int.MaxValue";
            string zeroArgDefault = "GetValueOr" + "Default()";
            var negOneAssign = new Regex(@"(?<![=!<>])=\s*-1\b", RegexOptions.CultureInvariant);
            var emptyCatch = new Regex(@"\bcatch\s*\{\s*\}", RegexOptions.CultureInvariant);

            foreach (var (rel, maxLines) in caps)
            {
                string full = Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar));
                byte[] bytes = File.ReadAllBytes(full);
                Assert(!(bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF),
                    $"{rel} must not contain a UTF-8 BOM.");
                Assert(Array.IndexOf(bytes, (byte)'\r') < 0, $"{rel} must preserve pure LF line endings.");
                string text = File.ReadAllText(full);
                string[] lines = text.TrimEnd('\n').Split('\n');
                Assert(lines.Length <= maxLines, $"{rel} has {lines.Length} lines (cap {maxLines}).");
                Assert(CountBracesLexically(text) == 0, $"{rel} has unbalanced braces.");
                Assert(!text.Contains(nullZeroFallback, StringComparison.Ordinal) &&
                       !text.Contains(nullMaxFallback, StringComparison.Ordinal) &&
                       !text.Contains(zeroArgDefault, StringComparison.Ordinal) &&
                       !text.Contains(secretPrefix, StringComparison.Ordinal) &&
                       !emptyCatch.IsMatch(text) &&
                       !negOneAssign.IsMatch(text),
                    $"{rel} violated strict purity gate.");
            }

            string sectionsSrc = ReadRepo("src/HumankindArena.CliHost/Panels/CurrentRulesPanel.Sections.cs");
            int callCount = Regex.Matches(sectionsSrc, @"\bAppendBankruptcyRuleSection\(").Count;
            Assert(callCount == 2,
                $"Expected exactly 2 AppendBankruptcyRuleSection calls in CurrentRulesPanel.Sections.cs (st==null + tail of RenderStabilityAndRevolution), got {callCount}.");
        });
    }

    private static EmpireCompleteHumanView BuildBaseView(int empireIndex, int turn, int frame) => new()
    {
        Meta = new TurnMetaAndVictoryState
        {
            GameId = "sr07-game",
            LoadId = "load-1",
            Turn = turn,
            SandboxFrame = frame,
            EmpireIndex = empireIndex,
            BridgeVersion = "0.6.20"
        },
        Economy = new EconomyAndResourcesState(),
        Settlements = new List<SettlementCompleteState>(),
        UnavailableSections = new List<string>()
    };

    private static MatchRulesSnapshotDto BuildBaseRules(string gameId, string loadId, int turn, int frame) => new()
    {
        GameId = gameId,
        LoadId = loadId,
        ExtractedTurn = turn,
        SandboxFrame = frame,
        StabilityAndRevolution = new StabilityAndRevolutionRulesDto()
    };

    private static EmpireLiveRulesDto BuildLiveRules(string gameId, string loadId, int turn, int frame, int empireIndex, decimal streak) => new()
    {
        GameId = gameId,
        LoadId = loadId,
        Turn = turn,
        SandboxFrame = frame,
        EmpireIndex = empireIndex,
        EvaluatedMultipliers = new Dictionary<string, decimal?>
        {
            ["ConsecutiveTurnEndedInMoneyDeficit"] = streak
        }
    };

    private static string ReadRepo(string rel) =>
        File.ReadAllText(Path.Combine(FindRepoRoot(), rel.Replace('/', Path.DirectorySeparatorChar)));

    private static int CountBracesLexically(string s)
    {
        int i = 0;
        int n = s.Length;
        int depth = 0;
        var interpStack = new Stack<(bool Verbatim, int EnterDepth)>();
        void ScanInterpolatedText(bool verbatim)
        {
            while (i < n)
            {
                char ch = s[i];
                if (ch == '{')
                {
                    if (i + 1 < n && s[i + 1] == '{') i += 2;
                    else { interpStack.Push((verbatim, depth)); depth++; i++; return; }
                }
                else if (ch == '}')
                {
                    if (i + 1 < n && s[i + 1] == '}') i += 2;
                    else i++;
                }
                else if (ch == '"')
                {
                    if (verbatim && i + 1 < n && s[i + 1] == '"') i += 2;
                    else { i++; return; }
                }
                else if (!verbatim && ch == '\\') i += 2;
                else i++;
            }
        }
        while (i < n)
        {
            char c = s[i];
            if (c == '/' && i + 1 < n && s[i + 1] == '/') { while (i < n && s[i] != '\n') i++; }
            else if (c == '/' && i + 1 < n && s[i + 1] == '*')
            {
                i += 2;
                while (i + 1 < n && !(s[i] == '*' && s[i + 1] == '/')) i++;
                i += 2;
            }
            else if ((c == '$' && i + 1 < n && s[i + 1] == '"') ||
                     (c == '$' && i + 2 < n && s[i + 1] == '@' && s[i + 2] == '"') ||
                     (c == '@' && i + 2 < n && s[i + 1] == '$' && s[i + 2] == '"'))
            {
                bool verbatim = (i + 1 < n && s[i + 1] == '@') || c == '@';
                i += verbatim ? 3 : 2;
                ScanInterpolatedText(verbatim);
            }
            else if (c == '@' && i + 1 < n && s[i + 1] == '"')
            {
                i += 2;
                while (i < n)
                {
                    if (s[i] == '"') { if (i + 1 < n && s[i + 1] == '"') i += 2; else { i++; break; } }
                    else i++;
                }
            }
            else if (c == '"' || c == '\'')
            {
                char q = c;
                i++;
                while (i < n) { if (s[i] == '\\') i += 2; else if (s[i] == q) { i++; break; } else i++; }
            }
            else if (c == '{') { depth++; i++; }
            else if (c == '}')
            {
                depth--;
                i++;
                if (interpStack.Count > 0 && depth == interpStack.Peek().EnterDepth)
                    ScanInterpolatedText(interpStack.Pop().Verbatim);
            }
            else i++;
        }
        return interpStack.Count == 0 ? depth : depth + interpStack.Count;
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

    private static void Assert(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException("SR07EarlyProgress assertion failed: " + message);
    }
}
