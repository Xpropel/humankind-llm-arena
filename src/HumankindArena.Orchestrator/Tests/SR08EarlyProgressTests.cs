using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator;

/// <summary>
/// SR-08 Era 4->5->6 transition (main_T296_manual.json) and T202 Osmosis/Investor readiness suite:
/// - SR08-1: MetaEraEconomyExtractor runs ReadOwnOrphanedCultureLocks even when NextFactionInfo == null
///   (Era 6 seats / pre-unlock turns), and CultureReadings.Read brackets UnlockedCount inside Bound() with u >= 0.
/// - SR08-2: LiveEraReadout.Transition / FormatCulturePanelWarnings handle Era 5->6 EraLimit Trigger=FactionConfirmation,
///   confirmed transitions, LockedByEra grouping, missing reservation details, and Era 6 orphan warnings.
/// - SR08-3: PowerInvestorDto / InvestmentQuoteDto / InvestorQuotes (SR07 IL) and AffinityChoicePanel readiness
///   for T202 Merchant Power Investor and all six AffinityTargets abilities (incl. ActionNotReady banner amount &amp; unknowns).
/// - SR08-4: Line caps, pure LF, zero UTF-8 BOM, lexical brace balance, and strict-gate purity.
/// </summary>
public static class SR08EarlyProgressTests
{
    public static void Register(Action<string, Action> run)
    {
        run("SR08-1: B5 orphan-lock scan runs when NextFactionInfo == null and UnlockedCount is Bound()-bracketed", () =>
        {
            string metaSrc = ReadRepo("src/HumankindLLMBridge/Extractors/MetaEraEconomyExtractor.cs");
            int lockCallIdx = metaSrc.IndexOf("CultureReadings.ReadCultureLocks(view);", StringComparison.Ordinal);
            int orphanElseIdx = metaSrc.IndexOf("else if (me.EmpireIndex==view.Meta.EmpireIndex)", StringComparison.Ordinal);
            int orphanCallIdx = orphanElseIdx >= 0
                ? metaSrc.IndexOf("CultureReadings.ReadOwnOrphanedCultureLocks(view);", orphanElseIdx, StringComparison.Ordinal)
                : -1;
            Assert(lockCallIdx > 0 && orphanElseIdx > lockCallIdx && orphanCallIdx > orphanElseIdx &&
                   orphanCallIdx - orphanElseIdx < 240,
                "MetaEraEconomyExtractor must invoke ReadOwnOrphanedCultureLocks(view) on the viewer when NextFactionInfo == null.");

            string readingsSrc = ReadRepo("src/HumankindLLMBridge/Extractors/CultureReadings.cs");
            int readStart = readingsSrc.IndexOf("internal static CultureReadings Read(", StringComparison.Ordinal);
            Assert(readStart > 0, "Missing CultureReadings.Read method.");
            string readBody = readingsSrc.Substring(readStart);
            int countIdx = readBody.IndexOf("int? unlockedCount=Count?.Invoke(department,null) is int u && u>=0 ? (int?)u : null;", StringComparison.Ordinal);
            int boundIdx = readBody.IndexOf("if (!Bound() || !ReferenceEquals(empire,SandboxAccess.TryGetSimMajorEmpire(viewer)))", StringComparison.Ordinal);
            int assignIdx = readBody.IndexOf("facts.UnlockedCount=unlockedCount;", StringComparison.Ordinal);
            Assert(countIdx > 0 && boundIdx > countIdx && assignIdx > boundIdx,
                "CultureReadings.Read must guard UnlockedCount >= 0 and validate it inside the before/after Bound() bracket.");
            Assert(readingsSrc.Contains("if (kv.Value != viewer) continue;", StringComparison.Ordinal) &&
                   readingsSrc.Contains("if (kv.Value != viewerEmpireIndex) continue;", StringComparison.Ordinal),
                "CultureReadings must remain strictly viewer-scoped.");
        });

        run("SR08-2: Era 4->5->6 transition readout handles EraLimit, confirmed locks, missing details, and Era 6 orphans", () =>
        {
            var view = BuildBaseView(empireIndex: 0, turn: 296, frame: 1000, eraIndex: 5, faction: "Civilization_Era5_Germany");
            view.EraAndCulture.HasChosenNextFaction = true;
            view.EraAndCulture.NextFactionName = "Civilization_Era6_Brazil";
            view.EraAndCulture.IsNextFactionConfirmed = false;
            view.EraAndCulture.IsNextEraUnlocked = true;
            view.EraAndCulture.NextFactionChoice = new NextFactionChoiceDto
            {
                NextFactionName = "Civilization_Era6_Brazil",
                NextFactionDisplayName = "Brazil",
                IsChosen = true,
                IsConfirmed = false,
                CanConfirm = true,
                CanCancel = true
            };
            view.Meta.EndGame = new EndGameStatusDto
            {
                Conditions = new List<EndGameConditionDto>
                {
                    new()
                    {
                        TypeName = "EraLimit",
                        IsEnabled = true,
                        IsHidden = false,
                        EraLimit = 6,
                        ParameterNotes = new List<string> { "Trigger=FactionConfirmation" }
                    }
                }
            };

            string unconfirmed = LiveEraReadout.Transition(view);
            Assert(unconfirmed.Contains("CurrentEra=5", StringComparison.Ordinal) &&
                   unconfirmed.Contains("SelectedCulture=", StringComparison.Ordinal) &&
                   unconfirmed.Contains("IsConfirmed=False", StringComparison.Ordinal) &&
                   unconfirmed.Contains("Era 5->6", StringComparison.Ordinal) &&
                   unconfirmed.Contains("confirm_culture_change", StringComparison.Ordinal),
                "Unconfirmed Era 5->6 transition missed state or EraLimit confirmation warning:\n" + unconfirmed);

            // Confirmed state must report post-turn recheck and group LockedByEra technologies.
            view.EraAndCulture.IsNextFactionConfirmed = true;
            view.EraAndCulture.NextFactionChoice.IsConfirmed = true;
            view.EraAndCulture.NextFactionChoice.CanConfirm = false;
            view.EraAndCulture.NextFactionChoice.CanCancel = false;
            view.Technology = new TechnologyCompleteState
            {
                AllTechnologies = new List<TechnologyNodeDto>
                {
                    new() { DefinitionName = "Tech_A", EraIndex = 6, State = "LockedByEra" },
                    new() { DefinitionName = "Tech_B", EraIndex = 6, State = "LockedByEra" }
                }
            };
            string confirmed = LiveEraReadout.Transition(view);
            Assert(confirmed.Contains("IsConfirmed=True", StringComparison.Ordinal) &&
                   confirmed.Contains("LockedByEra now in era:6 (2)", StringComparison.Ordinal),
                "Confirmed Era 5->6 transition missed LockedByEra grouping:\n" + confirmed);

            // Mismatched reservation details must fail closed instead of picking one side.
            view.EraAndCulture.NextFactionChoice.NextFactionName = "Civilization_Era6_France";
            string mismatched = LiveEraReadout.Transition(view);
            Assert(mismatched.Contains("Reservation details unavailable", StringComparison.Ordinal),
                "Mismatched NextFactionName fields must fail closed:\n" + mismatched);

            // Era 6 seat with empty NextEraCultureOptions still renders B5 orphaned culture lock warning.
            var era6 = BuildBaseView(empireIndex: 1, turn: 296, frame: 1000, eraIndex: 6, faction: "Civilization_Era6_Japan");
            era6.EraAndCulture.CultureLockLeakWarnings.Add("CultureLockLeak:Civilization_Era5_Siam");
            string warn = LiveEraReadout.FormatCulturePanelWarnings(era6);
            Assert(warn.Contains("CultureLockLeak:Civilization_Era5_Siam", StringComparison.Ordinal) &&
                   !warn.Contains("Era 6->7", StringComparison.Ordinal),
                "Era 6 seat must surface B5 orphan lock warnings without bogus Era 6->7 alert:\n" + warn);
        });

        run("SR08-3: T202 Power Investor (SR07 IL) and AffinityTargets/AffinityChoicePanel readiness", () =>
        {
            string iqSrc = ReadRepo("src/HumankindLLMBridge/Extractors/InvestorQuotes.cs");
            Assert(iqSrc.Contains("!me.MerchantAffinityInfo.IsCurrentlyActive", StringComparison.Ordinal) &&
                   iqSrc.Contains("GetResourceDepositInvestmentCost", StringComparison.Ordinal) &&
                   iqSrc.Contains("failures==AffinityActionFailureFlags.ActionNotReady", StringComparison.Ordinal) &&
                   iqSrc.Contains("directCost!=FixedPoint.MaxValue", StringComparison.Ordinal) &&
                   iqSrc.Contains("cost!=FixedPoint.MaxValue", StringComparison.Ordinal) &&
                   iqSrc.Contains("uses>=0 && uses<=int.MaxValue", StringComparison.Ordinal),
                "InvestorQuotes.cs drifted from SR-07 IL guards.");
            foreach (string outcome in new[]
            {
                "InvestInMyExtractor",
                "InvestInOtherMajorExtractor",
                "BuildExtractorForMinorFaction",
                "InvestInMinorExtractor"
            })
            {
                Assert(iqSrc.Contains(outcome, StringComparison.Ordinal),
                    $"InvestorQuotes.cs missing SR-07 IL outcome branch {outcome}.");
            }

            string atSrc = ReadRepo("src/HumankindLLMBridge/Extractors/AffinityTargets.cs");
            foreach (string ability in new[]
            {
                "AffinityGuard.Cultural",
                "AffinityGuard.Expansionist",
                "AffinityGuard.Farmer",
                "AffinityGuard.Militarist",
                "AffinityGuard.Builder",
                "AffinityGuard.Scientist"
            })
            {
                Assert(atSrc.Contains(ability, StringComparison.Ordinal),
                    $"AffinityTargets.cs missing ability branch {ability}.");
            }

            // Merchant ActionNotReady summary displays banner amount + direct Influence cost without inventing ready deposits.
            var merch = BuildBaseView(empireIndex: 0, turn: 202, frame: 500, eraIndex: 4, faction: "Civilization_Era4_Dutch");
            merch.EraAndCulture.AffinityOrientation = "Merchant";
            merch.Economy.InfluenceStockExact = 80m;
            merch.Economy.InfluenceStock = 80f;
            merch.EraAndCulture.AffinityStatus["FailureFlags"] = "ActionNotReady";
            merch.EraAndCulture.AffinityStatus["InvestmentFailureAmount"] = "3";
            merch.EraAndCulture.PowerInvestor = new PowerInvestorDto
            {
                ViewerEmpireIndex = 0,
                Turn = 202,
                CompletedInvestments = 1,
                StockExact = 7m,
                ThresholdExact = 10m,
                InfluenceCostExact = 120m,
                FailureFlags = "ActionNotReady",
                Deposits = new List<InvestmentQuoteDto>()
            };
            string summary = AffinityChoicePanel.OverviewForPolicy(merch, PromptBudgetPolicy.HighCapacity1M70, 6);
            Assert(summary.Contains("ready=0/0", StringComparison.Ordinal) &&
                   summary.Contains("meter=7/10", StringComparison.Ordinal) &&
                   summary.Contains("uses=1", StringComparison.Ordinal) &&
                   summary.Contains("cost 120 Influence", StringComparison.Ordinal) &&
                   summary.Contains("ActionNotReady (banner amount 3)", StringComparison.Ordinal),
                "Merchant ActionNotReady summary mismatch:\n" + summary);

            // Missing CompletedInvestments & cost stay unknown.
            merch.EraAndCulture.PowerInvestor.CompletedInvestments = null;
            merch.EraAndCulture.PowerInvestor.InfluenceCostExact = null;
            string unknownSummary = InvestmentPanel.Summary(merch);
            Assert(unknownSummary.Contains("uses=unknown", StringComparison.Ordinal) &&
                   unknownSummary.Contains("cost unknown Influence", StringComparison.Ordinal),
                "Missing PowerInvestor counters/costs must remain unknown:\n" + unknownSummary);
        });

        run("SR08-4: Line caps, pure LF, zero UTF-8 BOM, lexical brace balance, and strict-gate purity", () =>
        {
            var caps = new (string Rel, int MaxLines, bool CheckStrict)[]
            {
                ("src/HumankindLLMBridge/Extractors/MetaEraEconomyExtractor.cs", 970, true),
                ("src/HumankindLLMBridge/Extractors/CultureReadings.cs", 400, true),
                ("src/HumankindLLMBridge/Extractors/AffinityTargets.cs", 200, true),
                ("src/HumankindLLMBridge/Extractors/AffinityTargets.CityOrder.cs", 150, true),
                ("src/HumankindLLMBridge/Extractors/AffinityTargets.Farmer.cs", 150, true),
                ("src/HumankindLLMBridge/Extractors/InvestorQuotes.cs", 250, false),
                ("src/HumankindArena.CliHost/Panels/LiveEraReadout.cs", 150, true),
                ("src/HumankindArena.Orchestrator/Tests/SR08EarlyProgressTests.cs", 1000, true)
            };
            string root = FindRepoRoot();
            string secretPrefix = "sk-" + "st-";
            string nullZeroFallback = "??" + " 0";
            string nullMaxFallback = "??" + " int.MaxValue";
            string zeroArgDefault = "GetValueOr" + "Default()";
            var negOneAssign = new Regex(@"(?<![=!<>])=\s*-1\b", RegexOptions.CultureInvariant);
            var emptyCatch = new Regex(@"\bcatch\s*\{\s*\}", RegexOptions.CultureInvariant);

            foreach (var (rel, maxLines, checkStrict) in caps)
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
                if (checkStrict)
                {
                    Assert(!text.Contains(nullZeroFallback, StringComparison.Ordinal) &&
                           !text.Contains(nullMaxFallback, StringComparison.Ordinal) &&
                           !text.Contains(zeroArgDefault, StringComparison.Ordinal) &&
                           !text.Contains(secretPrefix, StringComparison.Ordinal) &&
                           !emptyCatch.IsMatch(text) &&
                           !negOneAssign.IsMatch(text),
                        $"{rel} violated strict purity gate.");
                }
            }
        });
    }

    private static EmpireCompleteHumanView BuildBaseView(int empireIndex, int turn, int frame, int eraIndex, string faction) => new()
    {
        Meta = new TurnMetaAndVictoryState
        {
            GameId = "sr08-game",
            LoadId = "load-1",
            Turn = turn,
            SandboxFrame = frame,
            EmpireIndex = empireIndex,
            BridgeVersion = "0.6.20"
        },
        EraAndCulture = new EraAndCultureState
        {
            CurrentEraIndex = eraIndex,
            CurrentFactionName = faction
        },
        Economy = new EconomyAndResourcesState(),
        Settlements = new List<SettlementCompleteState>(),
        UnavailableSections = new List<string>()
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
            throw new InvalidOperationException("SR08EarlyProgress assertion failed: " + message);
    }
}
