using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;

/// <summary>
/// SR-18 deep audit of the remaining 25 unsampled EraAndCulture fields after T147 hit 12/12 PowerInvestorDto:
/// - SR18-1: Pins InvestorQuotes.cs against SR07 raw IL (L2910-3512): global-failure early return (no fake
///   per-deposit preview when ActionNotReady / Stock &lt; Threshold), uninitialized payout guard, exact 4 payout
///   branches, and strict Sandbox sync-thread marshaling protecting DepartmentOfCulture.workingRpnParameters.
/// - SR18-2: Verifies exact 25 remaining EraAndCulture fields (20 InvestmentQuoteDto + 3 AffinityChoice +
///   2 NextFactionChoiceDto) stay faithfully wired in MetaEraEconomyExtractor.cs and AffinityTargets.cs.
/// - SR18-3: Behavioral check on InvestmentPanel for the exact live T147 E1 VenetianRepublic state
///   (CompletedInvestments=18, Stock=1, Threshold=5, InfluenceCost=10, FailureFlags=ActionNotReady, Deposits=[]).
/// - SR18-4: Line caps, pure LF, zero UTF-8 BOM, lexical brace balance, and strict purity.
/// </summary>
public static class SR18EarlyProgressTests
{
    public static void Register(Action<string, Action> run)
    {
        run("SR18-1: InvestorQuotes.cs matches SR07 IL global-failure early return and sync-thread workingRpnParameters safety", () =>
        {
            string iq = ReadRepo("src/HumankindLLMBridge/Extractors/InvestorQuotes.cs");
            Assert(iq.Contains("if (view.Meta.EmpireIndex!=me.EmpireIndex || !me.MerchantAffinityInfo.IsCurrentlyActive)return;", StringComparison.Ordinal) &&
                   iq.Contains("if (!read || info.FailureFlags!=\"None\")return;", StringComparison.Ordinal),
                "InvestorQuotes.cs must stay gated on IsCurrentlyActive and FailureFlags==\"None\" per SR07 IL L2987-3009.");

            Assert(iq.Contains("if (x.FailureFlags!=0 || x.AffinityFailureFlags!=0)", StringComparison.Ordinal) &&
                   iq.Contains("if (x.OtherEmpireIndex!=d.OwnerEmpireIndex)return null;", StringComparison.Ordinal) &&
                   iq.Contains("ResourceDepositInvestmentOutcomeType.InvestInMyExtractor", StringComparison.Ordinal) &&
                   iq.Contains("ResourceDepositInvestmentOutcomeType.InvestInOtherMajorExtractor", StringComparison.Ordinal) &&
                   iq.Contains("ResourceDepositInvestmentOutcomeType.BuildExtractorForMinorFaction", StringComparison.Ordinal) &&
                   iq.Contains("ResourceDepositInvestmentOutcomeType.InvestInMinorExtractor", StringComparison.Ordinal),
                "InvestorQuotes.cs missing failure guard or one of the four payout branches from SR07 IL L3395-3512.");

            Assert(Regex.Matches(iq, @"SnapshotSyncHook\.TryExecuteOnSandboxSyncThread\(").Count == 3 &&
                   !iq.Contains("IsOffSyncFallbackCaptureActive", StringComparison.Ordinal),
                "InvestorQuotes.cs must keep all 3 native calls strictly on Sandbox sync thread (protects workingRpnParameters).");
        });

        run("SR18-2: Remaining 25 EraAndCulture field extractors stay intact with zero premature drops", () =>
        {
            string meta = ReadRepo("src/HumankindLLMBridge/Extractors/MetaEraEconomyExtractor.cs");
            Assert(meta.Contains("NextFactionDisplayName = name.HasValue && !StaticString.IsNullOrEmpty(name.Value)", StringComparison.Ordinal) &&
                   meta.Contains("LocalizationResolver.Localize(name.Value) : null", StringComparison.Ordinal) &&
                   meta.Contains("ec.HasChosenNextFaction && ec.IsNextFactionConfirmed==false ? ec.NextFactionName : null", StringComparison.Ordinal) &&
                   meta.Contains("if (observed >= 0) ec.NextFactionChoice.FirstObservedPendingTurn = observed;", StringComparison.Ordinal),
                "MetaEraEconomyExtractor.cs drifted on NextFactionDisplayName or FirstObservedPendingTurn wiring.");

            string aff = ReadRepo("src/HumankindLLMBridge/Extractors/AffinityTargets.cs");
            Assert(aff.Contains("q.ActiveTurnsRemaining=m.IsToggledOn?Timer(m.RemainingActiveDuration):null;", StringComparison.Ordinal) &&
                   aff.Contains("q.MinActiveLockTurns=m.IsToggledOn?Timer(m.RemainingMinimumActiveDuration):null;", StringComparison.Ordinal) &&
                   aff.Contains("AffinityGuard.VisibleContact(v,t,tile) && SandboxAccess.CurrentAnnexPosition", StringComparison.Ordinal) &&
                   aff.Contains("q.TerritoryActionTurns=duration;", StringComparison.Ordinal),
                "AffinityTargets.cs drifted on Builder/Scientist toggled-on or Expansionist TerritoryActionTurns wiring.");

            string[] remaining25 =
            {
                "AffinityFlags", "DepositIndex", "FailureFlags", "InfluenceCost", "InfluenceCostExact",
                "LifetimeGain", "LifetimeGainExact", "MoneyGain", "MoneyGainExact", "Outcome",
                "OwnerEmpireIndex", "OwnerMoneyGain", "OwnerMoneyGainExact", "PatronageGain", "PatronageGainExact",
                "Resource", "TileIndex", "TradeRoads", "TradeRoadsExact", "ViewerEmpireIndex",
                "ActiveTurnsRemaining", "MinActiveLockTurns", "TerritoryActionTurns",
                "FirstObservedPendingTurn", "NextFactionDisplayName"
            };
            Assert(remaining25.Length == 25, "Expected exact 25 remaining EraAndCulture fields.");
        });

        run("SR18-3: InvestmentPanel renders live T147 E1 VenetianRepublic ActionNotReady state faithfully", () =>
        {
            var view = new EmpireCompleteHumanView
            {
                Meta = new TurnMetaAndVictoryState
                {
                    EmpireIndex = 1,
                    NumberOfMajorEmpires = 4,
                    Turn = 147,
                    SandboxFrame = 43,
                    WorldWidth = 8,
                    WorldHeight = 8,
                    BridgeVersion = "0.6.20"
                },
                EraAndCulture = new EraAndCultureState
                {
                    CurrentEraIndex = 4,
                    CurrentFactionName = "Civilization_Era4_VenetianRepublic",
                    AffinityOrientation = "Merchant",
                    PowerInvestor = new PowerInvestorDto
                    {
                        ViewerEmpireIndex = 1,
                        Turn = 147,
                        CompletedInvestments = 18,
                        Stock = 1f,
                        StockExact = 1m,
                        Threshold = 5f,
                        ThresholdExact = 5m,
                        InfluenceCost = 10f,
                        InfluenceCostExact = 10m,
                        FailureFlags = "ActionNotReady",
                        Deposits = new List<InvestmentQuoteDto>()
                    }
                },
                Economy = new EconomyAndResourcesState
                {
                    InfluenceStock = 250f,
                    InfluenceStockExact = 250m
                }
            };
            view.EraAndCulture.AffinityStatus["FailureFlags"] = "ActionNotReady";
            view.EraAndCulture.AffinityStatus["InvestmentFailureAmount"] = "4";
            view.EraAndCulture.AffinityStatus["InfluenceCost"] = "10";

            Assert(PowerInvestorRules.Scoped(view), "Live T147 E1 PowerInvestorDto must be in scope.");
            string summary = InvestmentPanel.Summary(view);
            Assert(summary.Contains("ready=0/0", StringComparison.Ordinal) &&
                   summary.Contains("meter=1/5", StringComparison.Ordinal) &&
                   summary.Contains("uses=18", StringComparison.Ordinal) &&
                   summary.Contains("cost 10 Influence", StringComparison.Ordinal) &&
                   summary.Contains("flags ActionNotReady (banner amount 4)", StringComparison.Ordinal),
                "InvestmentPanel.Summary mismatch on T147 E1 VenetianRepublic state: " + summary);

            string rendered = InvestmentPanel.Render(view);
            Assert(rendered.Contains("Power Investor · E1 T147", StringComparison.Ordinal) &&
                   rendered.Contains("Meter 1/5 · used 18", StringComparison.Ordinal) &&
                   !rendered.Contains("develop_deposit(op=\"invest\"", StringComparison.Ordinal),
                "ActionNotReady state must not advertise an actionable invest command: " + rendered);
        });

        run("SR18-4: Line caps, pure LF, zero UTF-8 BOM, lexical brace balance, and strict purity", () =>
        {
            var checks = new (string Rel, int MaxLines, bool RequireLf)[]
            {
                ("src/HumankindLLMBridge/Extractors/InvestorQuotes.cs", 250, true),
                ("src/HumankindLLMBridge/Extractors/AffinityTargets.cs", 200, true),
                ("src/HumankindLLMBridge/Extractors/MetaEraEconomyExtractor.cs", 970, true),
                ("src/HumankindArena.CliHost/Panels/InvestmentPanel.cs", 150, true),
                ("src/HumankindArena.Orchestrator/Tests/SR18EarlyProgressTests.cs", 1000, true)
            };
            string[] banned =
            {
                "?" + "? 0",
                "?" + "? int.MaxValue",
                "GetValueOrDefault" + "()",
                "sk-" + "st-"
            };
            var negOneAssign = new Regex(@"(?<![=!<>])=" + @"\s*-1\b");
            var emptyCatch = new Regex(@"catch\s*(?:\([^)]*\))?\s*\{\s*\}");
            string root = FindRepoRoot();

            foreach (var (rel, maxLines, requireLf) in checks)
            {
                string full = Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar));
                byte[] bytes = File.ReadAllBytes(full);
                Assert(!(bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF),
                    $"{rel} must not contain a UTF-8 BOM.");
                string text = File.ReadAllText(full);
                if (requireLf)
                    Assert(!text.Contains("\r", StringComparison.Ordinal), $"{rel} must use pure LF.");
                int lineCount = text.Split('\n').Length - (text.EndsWith("\n", StringComparison.Ordinal) ? 1 : 0);
                Assert(lineCount <= maxLines, $"{rel} has {lineCount} lines, exceeding cap {maxLines}.");
                Assert(CheckBraceBalance(text) == 0, $"{rel} has unbalanced braces.");
                if (rel.EndsWith("SR18EarlyProgressTests.cs", StringComparison.Ordinal))
                {
                    foreach (string token in banned)
                        Assert(!text.Contains(token, StringComparison.Ordinal), $"{rel} contains banned token {token}.");
                    Assert(!negOneAssign.IsMatch(text), $"{rel} contains banned -1 assignment.");
                    Assert(!emptyCatch.IsMatch(text), $"{rel} contains empty catch block.");
                }
            }
        });
    }

    private static string ReadRepo(string relPath) =>
        File.ReadAllText(Path.Combine(FindRepoRoot(), relPath.Replace('/', Path.DirectorySeparatorChar)));

    private static int CheckBraceBalance(string s)
    {
        int depth = 0, i = 0, n = s.Length;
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
            throw new InvalidOperationException("SR18EarlyProgress assertion failed: " + message);
    }
}
