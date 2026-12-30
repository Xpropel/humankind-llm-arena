using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;

/// <summary>
/// SR-19 semantic fallback, sentinel, and edge-case hardening across Era/Culture extractors and PlayerScope guards:
/// - SR19-1: AffinityChoices.Ready and Scoped reject int.MaxValue turn-count sentinels across all 7 timer fields
///   (while keeping finite values intact) and AffinityChoicePanel.Describe marks poisoned targets unavailable.
/// - SR19-2: ViewerCultureChoiceTimeline.Observe rejects int.MaxValue turn/era sentinels, preserves turn 0,
///   clears prior state on invalid/sentinel inputs, and matches LiveSocietyReadout.ObservedCultureTurn.
/// - SR19-3: Source-level invariant locks on MetaEraEconomyExtractor.cs, EraStarProgress.cs, CultureReadings.cs
///   (preserving SR08-1 substring pins verbatim), and MetaEraL1Facts.cs (overflow-safe ChangeCapitalRemainingCooldown).
/// - SR19-4: Line caps, pure LF, zero UTF-8 BOM, lexical brace balance, and strict purity.
/// </summary>
public static class SR19EarlyProgressTests
{
    public static void Register(Action<string, Action> run)
    {
        run("SR19-1: AffinityChoices.Ready/Scoped reject int.MaxValue turn sentinels and preserve finite targets", () =>
        {
            var poisonedAnnex = new AffinityChoice
            {
                TargetId = 7001UL,
                FailureFlags = "None",
                Annexing = false,
                CooldownTurns = null,
                TerritoryActionTurns = int.MaxValue
            };
            Assert(!AffinityChoices.Ready(poisonedAnnex),
                "Ready must never treat TerritoryActionTurns=int.MaxValue as actionable.");

            var expView = new EmpireCompleteHumanView
            {
                Meta = new TurnMetaAndVictoryState
                {
                    EmpireIndex = 0,
                    NumberOfMajorEmpires = 4,
                    Turn = 148,
                    SandboxFrame = 100,
                    WorldWidth = 8,
                    WorldHeight = 8,
                    BridgeVersion = "0.6.20"
                },
                EraAndCulture = new EraAndCultureState
                {
                    CurrentEraIndex = 2,
                    AffinityOrientation = "Expansionist",
                    AffinityTargets = new AffinityChoiceSet
                    {
                        ViewerEmpireIndex = 0,
                        Turn = 148,
                        SandboxFrame = 100,
                        Ability = AffinityChoices.Expansionist,
                        Targets = new List<AffinityChoice> { poisonedAnnex }
                    }
                },
                Military = new MilitaryCompleteState
                {
                    OwnArmies = new List<ArmyCompleteState>
                    {
                        new() { ArmyGuid = 7001UL, OwnerEmpireIndex = 0, State = "Idle" }
                    }
                }
            };
            Assert(!AffinityChoices.Scoped(expView),
                "Scoped must reject TerritoryActionTurns=int.MaxValue.");
            Assert(AffinityChoicePanel.Describe(expView, poisonedAnnex) == "current target unavailable",
                "AffinityChoicePanel.Describe must mark int.MaxValue target unavailable.");

            poisonedAnnex.TerritoryActionTurns = 5;
            Assert(AffinityChoices.Scoped(expView) && AffinityChoices.Ready(poisonedAnnex),
                "Finite TerritoryActionTurns=5 must remain valid and ready.");

            var cityCases = new (string Field, Action<AffinityChoice> Poison)[]
            {
                ("CooldownTurns", q => q.CooldownTurns = int.MaxValue),
                ("CooldownDuration", q => q.CooldownDuration = int.MaxValue),
                ("ActiveDurationMinimum", q => q.ActiveDurationMinimum = int.MaxValue),
                ("ActiveDurationMaximum", q => q.ActiveDurationMaximum = int.MaxValue),
                ("MinActiveLockTurns", q => q.MinActiveLockTurns = int.MaxValue),
                ("ActiveTurnsRemaining", q => q.ActiveTurnsRemaining = int.MaxValue)
            };
            foreach (var (field, poison) in cityCases)
            {
                var q = new AffinityChoice
                {
                    TargetId = 8001UL,
                    FailureFlags = "None",
                    ToggledOn = true,
                    CooldownTurns = 0,
                    CooldownDuration = 4,
                    ActiveDurationMinimum = 2,
                    ActiveDurationMaximum = 8,
                    MinActiveLockTurns = 0,
                    ActiveTurnsRemaining = 3
                };
                var cityView = new EmpireCompleteHumanView
                {
                    Meta = expView.Meta,
                    EraAndCulture = new EraAndCultureState
                    {
                        CurrentEraIndex = 3,
                        AffinityOrientation = "Builder",
                        AffinityTargets = new AffinityChoiceSet
                        {
                            ViewerEmpireIndex = 0,
                            Turn = 148,
                            SandboxFrame = 100,
                            Ability = AffinityChoices.Builder,
                            Targets = new List<AffinityChoice> { q }
                        }
                    },
                    Settlements = new List<SettlementCompleteState>
                    {
                        new() { SettlementGuid = 8001UL, Status = "City" }
                    }
                };
                Assert(AffinityChoices.Scoped(cityView) && AffinityChoices.Ready(q),
                    "Baseline Builder target must be scoped and ready before poisoning " + field);
                poison(q);
                Assert(!AffinityChoices.Scoped(cityView),
                    "Scoped must reject " + field + "=int.MaxValue.");
            }
        });

        run("SR19-2: ViewerCultureChoiceTimeline rejects int.MaxValue turn/era sentinels and handles turn 0 cleanly", () =>
        {
            var timeline = new ViewerCultureChoiceTimeline();
            Assert(timeline.Observe("g1", 0, 1, "Culture_A", 0) == 0,
                "Turn 0 pending culture observation must record 0.");
            Assert(timeline.Observe("g1", 0, 1, "Culture_A", 2) == 0,
                "Continuing pending reservation must preserve first-observed turn 0.");
            Assert(timeline.Observe("g1", 0, 1, "Culture_A", int.MaxValue) == -1,
                "Turn=int.MaxValue must return -1 sentinel instead of latching.");
            Assert(timeline.Observe("g1", 0, 1, "Culture_A", 3) == 3,
                "Sentinel turn must clear prior observation so next valid turn restarts cleanly.");
            Assert(timeline.Observe("g1", 0, int.MaxValue, "Culture_A", 4) == -1,
                "Era=int.MaxValue must return -1 sentinel.");
            Assert(timeline.Observe("g1", 0, 1, "Culture_A", 5) == 5,
                "Sentinel era must clear prior observation.");

            var zeroTurnView = new EmpireCompleteHumanView
            {
                Meta = new TurnMetaAndVictoryState { Turn = 0, EmpireIndex = 0 },
                EraAndCulture = new EraAndCultureState
                {
                    NextFactionChoice = new NextFactionChoiceDto { FirstObservedPendingTurn = 0 }
                }
            };
            Assert(LiveSocietyReadout.ObservedCultureTurn(zeroTurnView) == 0,
                "ObservedCultureTurn must accept FirstObservedPendingTurn=0 at Turn=0.");
            zeroTurnView.EraAndCulture.NextFactionChoice.FirstObservedPendingTurn = int.MaxValue;
            Assert(LiveSocietyReadout.ObservedCultureTurn(zeroTurnView) == null,
                "ObservedCultureTurn must reject FirstObservedPendingTurn=int.MaxValue at Turn=0.");
        });

        run("SR19-3: Era/Culture extractor semantic-honesty and overflow guards stay intact", () =>
        {
            string meta = ReadRepo("src/HumankindLLMBridge/Extractors/MetaEraEconomyExtractor.cs");
            Assert(!meta.Contains("?" + "? 0", StringComparison.Ordinal) &&
                   !meta.Contains("int.MaxValue", StringComparison.Ordinal) &&
                   !meta.Contains("GetValue" + "OrDefault", StringComparison.Ordinal) &&
                   meta.Contains("info.Choice != -1", StringComparison.Ordinal) &&
                   meta.Contains("if (observed >= 0) ec.NextFactionChoice.FirstObservedPendingTurn = observed;", StringComparison.Ordinal) &&
                   meta.Contains("TotalAccessCount = r.AccessCount>=0 ? NativeValue.Reading(r.AccessCount) : null,", StringComparison.Ordinal) &&
                   meta.Contains("NativeValue.FiniteTurns(value).HasValue", StringComparison.Ordinal),
                "MetaEraEconomyExtractor.cs drifted on semantic fallback / sentinel guards.");

            string eraStars = ReadRepo("src/HumankindLLMBridge/Extractors/EraStarProgress.cs");
            Assert(eraStars.Contains("s.NumberOfLevels <= 0 || s.NumberOfLevels == int.MaxValue || s.CurrentLevel < 0", StringComparison.Ordinal),
                "EraStarProgress.cs AI fallback must reject NumberOfLevels=int.MaxValue.");

            string readings = ReadRepo("src/HumankindLLMBridge/Extractors/CultureReadings.cs");
            Assert(readings.Contains("int? unlockedCount=Count?.Invoke(department,null) is int u && u>=0 ? (int?)u : null;", StringComparison.Ordinal) &&
                   readings.Contains("if (unlockedCount == int.MaxValue) unlockedCount = null;", StringComparison.Ordinal),
                "CultureReadings.cs must preserve SR08-1 pin and filter UnlockedCount=int.MaxValue.");

            string l1 = ReadRepo("src/HumankindLLMBridge/Extractors/MetaEraL1Facts.cs");
            Assert(l1.Contains("simTurn >= 0 && simTurn < int.MaxValue", StringComparison.Ordinal) &&
                   l1.Contains("lastCapTurn != int.MinValue && lastCapTurn != int.MaxValue", StringComparison.Ordinal) &&
                   l1.Contains("NativeValue.Cost(capCdFp)", StringComparison.Ordinal) &&
                   l1.Contains("long remainingLong = (long)lastCapTurn + (long)(int)capCdFp - (long)simTurn;", StringComparison.Ordinal) &&
                   l1.Contains("if (remainingLong <= int.MaxValue)", StringComparison.Ordinal),
                "MetaEraL1Facts.cs must compute ChangeCapitalRemainingCooldown without signed-int overflow clamping to 0.");
        });

        run("SR19-4: Line caps, pure LF, zero UTF-8 BOM, lexical brace balance, and strict purity", () =>
        {
            var checks = new (string Rel, int MaxLines, bool RequireLf)[]
            {
                ("src/HumankindLLMBridge/Extractors/MetaEraEconomyExtractor.cs", 970, true),
                ("src/HumankindLLMBridge/Extractors/EraStarProgress.cs", 300, true),
                ("src/HumankindLLMBridge/Extractors/CultureReadings.cs", 300, true),
                ("src/HumankindLLMBridge/Extractors/MetaEraL1Facts.cs", 820, true),
                ("src/PlayerScope/BridgeGuard/ViewerCultureChoiceTimeline.cs", 100, true),
                ("src/PlayerScope/PlayerRules/AffinityChoices.cs", 120, true),
                ("src/HumankindArena.Orchestrator/Tests/SR19EarlyProgressTests.cs", 1000, true)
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
                if (rel.EndsWith("SR19EarlyProgressTests.cs", StringComparison.Ordinal) ||
                    rel.EndsWith("MetaEraL1Facts.cs", StringComparison.Ordinal))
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
            throw new InvalidOperationException("SR19EarlyProgress assertion failed: " + message);
    }
}
