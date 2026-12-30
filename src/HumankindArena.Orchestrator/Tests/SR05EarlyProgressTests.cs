using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text.RegularExpressions;
using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator;

/// <summary>
/// SR-05 Era 0->6 progression upgrade suite:
/// - SR05-1: EndGameFacts, EndGameRuleText, and CurrentRulesPanel.EndGameWarnings emit zero handwritten
///   commentary notes (EngineQuirk_Q1 / AliveTriggerThreshold removed) while preserving MR24 pins.
/// - SR05-2: CurrentRulesPanel.FormatEndGameConditionWarnings keeps native Q1 line &amp; respects IsHidden
///   with zero synthetic EmpireEliminated note injection.
/// - SR05-3: MetaEraL1Facts exposes ReadFameRankOrNull and eliminates the negative-one rank sentinel while
///   keeping TryReadFameRank compatible.
/// - SR05-4: InvestorQuotes, MetaEraEconomyExtractor, CultureReadings, and AffinityTargets preserve exact
///   IL-verified guards (incl. cost != FixedPoint.MaxValue and uses &gt;= 0) with zero unknown->0 coercions.
/// - SR05-5: Line caps, pure LF, zero UTF-8 BOM, lexical brace balance, and strict-gate purity.
/// </summary>
public static class SR05EarlyProgressTests
{
    public static void Register(Action<string, Action> run)
    {
        run("SR05-1: EndGame extractors and panels emit zero handwritten Q1/AliveTriggerThreshold notes while keeping MR24 pins", () =>
        {
            string q1Key = "EngineQuirk_" + "Q1";
            string aliveKey = "AliveTrigger" + "Threshold";
            foreach (string rel in new[]
            {
                "src/HumankindLLMBridge/Extractors/EndGameFacts.cs",
                "src/HumankindArena.CliHost/Panels/EndGameRuleText.cs",
                "src/HumankindArena.CliHost/Panels/CurrentRulesPanel.EndGameWarnings.cs"
            })
            {
                string src = ReadRepo(rel);
                Assert(!src.Contains(q1Key, StringComparison.Ordinal) && !src.Contains(aliveKey, StringComparison.Ordinal),
                    $"{rel} must not contain handwritten {q1Key} or {aliveKey} commentary.");
            }

            var view = BuildBaseView(empireIndex: 0, turn: 200, frame: 500, eraIndex: 4);
            view.Meta.EndGame = new EndGameStatusDto
            {
                EndGameStatus = "NotEnded",
                Conditions = new List<EndGameConditionDto>
                {
                    new()
                    {
                        TypeName = "EmpireEliminated",
                        DefinitionName = "EndGameCondition_EmpireEliminated",
                        IsEnabled = true,
                        IsHidden = false,
                        ParameterNotes = new List<string> { "OptionalEmpireIndexes=2,3" }
                    },
                    new()
                    {
                        TypeName = "AllEmpireVassalized",
                        DefinitionName = "EndGameCondition_AllPlayerVassalized",
                        IsEnabled = true,
                        IsHidden = false
                    }
                }
            };

            string line = EnginePanelInspector.FormatEndGameStatusLine(view);
            Assert(line.Contains("zero survivors in its scenario group", StringComparison.Ordinal) &&
                   line.Contains("B4: OptionalEmpireIndexes uses .Length only", StringComparison.Ordinal) &&
                   line.Contains("NumberOfConcurentTurnBeforeEnd unused; Q1: TryNotify suppresses approaching alert when aliveCount == 2", StringComparison.Ordinal),
                $"MR24 wording must stay intact:\n{line}");
            Assert(!line.Contains(q1Key, StringComparison.Ordinal) && !line.Contains(aliveKey, StringComparison.Ordinal),
                $"EndGameRuleText must not inject {q1Key}/{aliveKey}:\n{line}");

            view.Meta.EndGame.Conditions[0].ParameterNotes.Clear();
            string unScoped = EnginePanelInspector.FormatEndGameStatusLine(view);
            Assert(unScoped.Contains("at most one living Major, counting vassals as alive", StringComparison.Ordinal) &&
                   !unScoped.Contains(aliveKey, StringComparison.Ordinal),
                $"Unscoped EmpireEliminated wording wrong:\n{unScoped}");
        });

        run("SR05-2: CurrentRulesPanel.FormatEndGameConditionWarnings keeps MR24 Q1 text and emits no handwritten Elim note", () =>
        {
            string q1Key = "EngineQuirk_" + "Q1";
            string aliveKey = "AliveTrigger" + "Threshold";
            var mi = typeof(CurrentRulesPanel).GetMethod("FormatEndGameConditionWarnings", BindingFlags.NonPublic | BindingFlags.Static);
            Assert(mi != null, "Could not locate CurrentRulesPanel.FormatEndGameConditionWarnings.");

            var view = BuildBaseView(empireIndex: 0, turn: 150, frame: 320, eraIndex: 3);
            view.Meta.EndGame = new EndGameStatusDto
            {
                EndGameStatus = "NotEnded",
                Conditions = new List<EndGameConditionDto>
                {
                    new()
                    {
                        TypeName = "AllEmpireVassalized",
                        DefinitionName = "EndGameCondition_AllPlayerVassalized",
                        IsEnabled = true,
                        IsHidden = false,
                        ParameterNotes = new List<string> { q1Key + "=LegacyPayload" }
                    },
                    new()
                    {
                        TypeName = "EmpireEliminated",
                        DefinitionName = "EndGameCondition_EmpireEliminated",
                        IsEnabled = true,
                        IsHidden = false,
                        ParameterNotes = new List<string> { aliveKey + "=<=0", "OptionalEmpireIndexes=1,2" }
                    }
                }
            };

            string vassalWarn = (string)mi!.Invoke(null, new object?[]
            {
                view, null, new EndGameConditionRuleDto { TypeName = "AllEmpireVassalized", DefinitionName = "EndGameCondition_AllPlayerVassalized", IsEnabled = true }
            })!;
            Assert(vassalWarn.Contains("aliveCount == 2", StringComparison.Ordinal) &&
                   !vassalWarn.Contains(q1Key, StringComparison.Ordinal),
                $"Unexpected vassal warning: {vassalWarn}");

            string elimWarn = (string)mi.Invoke(null, new object?[]
            {
                view, null, new EndGameConditionRuleDto { TypeName = "EmpireEliminated", DefinitionName = "EndGameCondition_EmpireEliminated", IsEnabled = true }
            })!;
            Assert(elimWarn.Length == 0 && !elimWarn.Contains(aliveKey, StringComparison.Ordinal),
                $"EmpireEliminated must not emit synthetic {aliveKey} warning: {elimWarn}");

            view.Meta.EndGame.Conditions[0].IsHidden = true;
            string hiddenVassal = (string)mi.Invoke(null, new object?[]
            {
                view, null, new EndGameConditionRuleDto { TypeName = "AllEmpireVassalized", DefinitionName = "EndGameCondition_AllPlayerVassalized", IsEnabled = true }
            })!;
            Assert(hiddenVassal.Length == 0, $"Hidden condition must emit zero warnings: {hiddenVassal}");
        });

        run("SR05-3: MetaEraL1Facts provides nullable ReadFameRankOrNull and eliminates negative-one sentinel", () =>
        {
            string src = ReadRepo("src/HumankindLLMBridge/Extractors/MetaEraL1Facts.cs");
            Assert(src.Contains("internal static int? ReadFameRankOrNull(int empireIndex, int majorCount)", StringComparison.Ordinal) &&
                   src.Contains("internal static bool TryReadFameRank(int empireIndex, int majorCount, out int rank)", StringComparison.Ordinal) &&
                   src.Contains("rank = default(int);", StringComparison.Ordinal),
                "MetaEraL1Facts.cs must expose ReadFameRankOrNull and keep TryReadFameRank compatible via default(int).");
            Assert(!Regex.IsMatch(src, @"(?<![=!<>])=\s*-" + "1" + @"\b", RegexOptions.CultureInvariant),
                "MetaEraL1Facts.cs must contain zero negative-one assignments.");
        });

        run("SR05-4: InvestorQuotes, MetaEraEconomyExtractor, CultureReadings, and AffinityTargets preserve exact IL guards", () =>
        {
            string investor = ReadRepo("src/HumankindLLMBridge/Extractors/InvestorQuotes.cs");
            Assert(investor.Contains("uses>=0 && uses<=int.MaxValue && decimal.Truncate(uses)==uses", StringComparison.Ordinal) &&
                   investor.Contains("failures==0 || failures==AffinityActionFailureFlags.NotEnoughWonderCulturalStock", StringComparison.Ordinal) &&
                   investor.Contains("args[0] is FixedPoint cost && cost!=FixedPoint.MaxValue", StringComparison.Ordinal) &&
                   investor.Contains("GetResourceDepositInvestmentCost", StringComparison.Ordinal) &&
                   investor.Contains("directCost!=FixedPoint.MaxValue", StringComparison.Ordinal) &&
                   investor.Contains("if (!read || info.FailureFlags!=\"None\")return;", StringComparison.Ordinal) &&
                   investor.Contains("InvestorGuard.Observed(view,d)", StringComparison.Ordinal),
                "InvestorQuotes.cs missing expected SR07 IL-verified guards.");

            string meta = ReadRepo("src/HumankindLLMBridge/Extractors/MetaEraEconomyExtractor.cs");
            string culture = ReadRepo("src/HumankindLLMBridge/Extractors/CultureReadings.cs");
            Assert(meta.Contains("MetaEraL1Facts.TryReadFameRank(", StringComparison.Ordinal) &&
                   meta.Contains("if (observed >= 0) ec.NextFactionChoice.FirstObservedPendingTurn = observed;", StringComparison.Ordinal) &&
                   meta.Contains("if (NativeValue.FiniteTurns(value).HasValue)", StringComparison.Ordinal) &&
                   meta.Contains("if (price >= 0)", StringComparison.Ordinal) &&
                   meta.Contains("r.AccessCount>=0 ? NativeValue.Reading(r.AccessCount) : null", StringComparison.Ordinal),
                "MetaEraEconomyExtractor.cs missing expected native null-preserving guards.");
            Assert(culture.Contains("return null;", StringComparison.Ordinal) &&
                   culture.Contains("FindOwnOrphanedCultureLocks(", StringComparison.Ordinal) &&
                   culture.Contains("SocietyVisibility.VisibleCultureLock(", StringComparison.Ordinal),
                "CultureReadings.cs missing expected fail-closed visibility guards.");

            string affinity = ReadRepo("src/HumankindLLMBridge/Extractors/AffinityTargets.cs");
            Assert(affinity.Contains("q.ActiveTurnsRemaining=m.IsToggledOn?Timer(m.RemainingActiveDuration):null;", StringComparison.Ordinal) &&
                   affinity.Contains("q.MinActiveLockTurns=m.IsToggledOn?Timer(m.RemainingMinimumActiveDuration):null;", StringComparison.Ordinal) &&
                   affinity.Contains("q.TerritoryActionTurns=duration;", StringComparison.Ordinal) &&
                   affinity.Contains("q.InfluenceCost=cost;", StringComparison.Ordinal),
                "AffinityTargets.cs missing expected EraAndCulture affinity fields.");
        });

        run("SR05-5: All SR-05 files satisfy line caps, pure LF, zero BOM, lexical brace balance, and strict purity", () =>
        {
            var caps = new (string Rel, int MaxLines)[]
            {
                ("src/HumankindLLMBridge/Extractors/EndGameFacts.cs", 430),
                ("src/HumankindLLMBridge/Extractors/InvestorQuotes.cs", 220),
                ("src/HumankindLLMBridge/Extractors/MetaEraL1Facts.cs", 820),
                ("src/HumankindLLMBridge/Extractors/MetaEraEconomyExtractor.cs", 920),
                ("src/HumankindLLMBridge/Extractors/CultureReadings.cs", 300),
                ("src/HumankindLLMBridge/Extractors/AffinityTargets.cs", 160),
                ("src/HumankindArena.CliHost/Panels/EndGameRuleText.cs", 140),
                ("src/HumankindArena.CliHost/Panels/CurrentRulesPanel.EndGameWarnings.cs", 200),
                ("src/HumankindArena.Orchestrator/Tests/SR04EarlyProgressTests.cs", 1000),
                ("src/HumankindArena.Orchestrator/Tests/SR05EarlyProgressTests.cs", 1000)
            };

            string nullZeroPat = @"\?\?\s*" + "0" + @"\b";
            string nullMaxPat = @"\?\?\s*int\." + "MaxValue" + @"\b";
            string emptyCatchPat = @"catch\s*\{\s*" + @"\}";
            string negOnePat = @"(?<![=!<>])=\s*-" + "1" + @"\b";
            string getValPat = @"GetValueOrDefault\s*\(\s*\)";
            string secretPat = @"\bsk-" + "st-";
            var forbidden = new Regex(nullZeroPat + "|" + nullMaxPat + "|" + emptyCatchPat + "|" + negOnePat + "|" + getValPat + "|" + secretPat, RegexOptions.CultureInvariant);

            string root = FindRepoRoot();
            foreach (var (rel, maxLines) in caps)
            {
                string full = Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar));
                byte[] bytes = File.ReadAllBytes(full);
                Assert(!(bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF),
                    $"{rel} must not contain a UTF-8 BOM.");
                Assert(!bytes.Contains((byte)'\r'), $"{rel} must use pure LF.");
                string text = File.ReadAllText(full);
                int lineCount = text.Split('\n').Length - (text.EndsWith("\n", StringComparison.Ordinal) ? 1 : 0);
                Assert(lineCount <= maxLines, $"{rel} has {lineCount} lines (cap {maxLines}).");
                Assert(CountBracesLexically(text) == 0, $"{rel} has unbalanced braces.");
                Assert(!forbidden.IsMatch(text), $"{rel} triggered strict-gate forbidden pattern check.");
            }
        });
    }

    private static EmpireCompleteHumanView BuildBaseView(int empireIndex, int turn, int frame, int eraIndex)
    {
        return new EmpireCompleteHumanView
        {
            Meta = new TurnMetaAndVictoryState
            {
                EmpireIndex = empireIndex,
                Turn = turn,
                SandboxFrame = frame,
                BridgeVersion = "0.6.20",
                WorldWidth = 80,
                WorldHeight = 40,
                NumberOfMajorEmpires = 4
            },
            EraAndCulture = new EraAndCultureState
            {
                CurrentEraIndex = eraIndex
            }
        };
    }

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
            throw new InvalidOperationException("SR05EarlyProgress assertion failed: " + message);
    }
}
